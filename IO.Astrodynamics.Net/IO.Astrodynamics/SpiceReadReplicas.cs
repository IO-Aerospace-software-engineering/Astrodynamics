// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using IO.Astrodynamics.DTO;

namespace IO.Astrodynamics;

/// <summary>
/// The read replicas of CSPICE (#966, option C of design PR #982, decided by S. Guillet, 2026-12-15): copies of the native
/// library loaded at their own paths, each with its own CSPICE state, its own kernel pool and its own lock, that serve the
/// batched grid reads of the caches of a propagation (<see cref="SpiceApi.TryReadEphemerisPoints"/>,
/// <see cref="SpiceApi.TryReadOrientationPoints"/>) outside the SPICE lock, so that the constructors of propagators on
/// several threads read their grids in parallel. Off by default (<see cref="Configuration.SetSpiceReadReplicas"/>).
/// </summary>
/// <remarks>
/// <para>
/// A replica is the same native code reading the same kernel files in the same order as the main instance, so it gives the
/// same doubles. Its kernels are those of the main instance at a version of the kernel set
/// (<see cref="SpiceApi.KernelSetVersion"/>, raised after every native call that can change what SPICE holds): a replica
/// whose version is stale is emptied (<c>kclear_c</c>) and loaded again with each file the main instance holds by its own
/// name, in the order of its list (KEEPER, <c>kdata_c</c>; a meta-kernel loads its files again), then its list is compared
/// with the main instance's, file, kind and source; a file it cannot load (one deleted while the main instance holds it
/// open, a relative name of a meta-kernel) or a list that differs disables it for that version, and the main instance
/// serves the read under the SPICE lock, as without replicas.
/// </para>
/// <para>
/// No thread holds the SPICE lock and the lock of a replica together: the version and the list of the main instance are read
/// under the SPICE lock, which is released before the replica is taken. A replica serves one thread at a time, taken
/// without waiting: a read that finds none free is served by the main instance.
/// </para>
/// </remarks>
internal static unsafe class SpiceReadReplicas
{
    /// <summary>The most replicas a process may ask for.</summary>
    internal const int MaximumCount = 64;

    private static readonly object CreationGate = new();
    private static readonly List<Replica> Pool = new();
    private static Replica[] _replicas = Array.Empty<Replica>();
    private static int _count;
    private static string _directory;
    private static bool _unavailable;

    /// <summary>The number of replicas the process asked for, 0 when they are off.</summary>
    internal static int Count => Volatile.Read(ref _count);

    /// <summary>The replicas built so far (for the tests and the measurements).</summary>
    internal static int Built => Volatile.Read(ref _replicas).Length;

    /// <summary>The reads the replicas served, and those the main instance served while replicas were on.</summary>
    internal static long ServedReads => Interlocked.Read(ref _servedReads);

    internal static long FallbackReads => Interlocked.Read(ref _fallbackReads);

    private static long _servedReads;
    private static long _fallbackReads;

    /// <summary>Sets the number of replicas; 0 turns them off. Replicas already built beyond the number are kept loaded,
    /// unused.</summary>
    internal static void SetCount(int count)
    {
        if (count < 0 || count > MaximumCount)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count,
                $"The number of read replicas of CSPICE must be from 0 to {MaximumCount}.");
        }

        Volatile.Write(ref _count, count);
    }

    /// <summary>
    /// Takes a free replica without waiting, building one when fewer than <see cref="Count"/> exist; false when the
    /// replicas are off, all busy, or cannot be built on this system.
    /// </summary>
    internal static bool TryTake(out Replica replica)
    {
        replica = null;
        int count = Count;
        if (count == 0)
        {
            return false;
        }

        var replicas = Volatile.Read(ref _replicas);
        for (int i = 0; i < replicas.Length && i < count; i++)
        {
            if (replicas[i].TryTake())
            {
                replica = replicas[i];
                return true;
            }
        }

        if (replicas.Length >= count || Volatile.Read(ref _unavailable))
        {
            Interlocked.Increment(ref _fallbackReads);
            return false;
        }

        lock (CreationGate)
        {
            if (Pool.Count >= Count || _unavailable)
            {
                Interlocked.Increment(ref _fallbackReads);
                return false;
            }

            var created = Replica.Create(Pool.Count);
            if (created == null)
            {
                _unavailable = true;
                Interlocked.Increment(ref _fallbackReads);
                return false;
            }

            created.TryTake();
            Pool.Add(created);
            Volatile.Write(ref _replicas, Pool.ToArray());
            replica = created;
            return true;
        }
    }

    internal static void CountServed() => Interlocked.Increment(ref _servedReads);

    internal static void CountFallback() => Interlocked.Increment(ref _fallbackReads);

    // The directory of the copies of the native library, one per process, its copies of earlier processes that no longer
    // run deleted first (a loaded library cannot be deleted on Windows, so a process leaves its copies)
    private static string ReplicaDirectory()
    {
        if (_directory != null)
        {
            return _directory;
        }

        string root = Path.Combine(Path.GetTempPath(), "IO.Astrodynamics.SpiceReplicas");
        Directory.CreateDirectory(root);
        foreach (var stale in Directory.EnumerateDirectories(root))
        {
            if (int.TryParse(Path.GetFileName(stale).Split('-')[0], out int pid) && !IsRunning(pid))
            {
                try
                {
                    Directory.Delete(stale, true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        _directory = Path.Combine(root, $"{Environment.ProcessId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
        return _directory;
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>One copy of the native library, its CSPICE state its own.</summary>
    internal sealed class Replica
    {
        private readonly IntPtr _library;
        private readonly delegate* unmanaged[Cdecl]<byte*, byte> _load;
        private readonly delegate* unmanaged[Cdecl]<void> _clear;
        private readonly delegate* unmanaged[Cdecl]<int> _kernelCount;
        private readonly delegate* unmanaged[Cdecl]<int, byte*, int, byte*, int, byte*, int, byte> _kernelEntry;
        private readonly delegate* unmanaged[Cdecl]<double*, int, int, int, byte*, byte*, StateVectorData*, byte> _readEphemeris;
        private readonly delegate* unmanaged[Cdecl]<byte*, byte*, double*, int, FrameTransformation*, byte> _transformFrames;

        private int _busy;

        // The version of the kernel set its kernels are, and whether that version could be loaded
        private long _version = -1;
        private bool _versionUsable;

        private Replica(IntPtr library)
        {
            _library = library;
            _load = (delegate* unmanaged[Cdecl]<byte*, byte>)NativeLibrary.GetExport(library, "LoadKernelsProxy");
            _clear = (delegate* unmanaged[Cdecl]<void>)NativeLibrary.GetExport(library, "KClearProxy");
            _kernelCount = (delegate* unmanaged[Cdecl]<int>)NativeLibrary.GetExport(library, "KernelCountProxy");
            _kernelEntry = (delegate* unmanaged[Cdecl]<int, byte*, int, byte*, int, byte*, int, byte>)
                NativeLibrary.GetExport(library, "KernelEntryProxy");
            _readEphemeris = (delegate* unmanaged[Cdecl]<double*, int, int, int, byte*, byte*, StateVectorData*, byte>)
                NativeLibrary.GetExport(library, "ReadEphemerisProxy");
            _transformFrames = (delegate* unmanaged[Cdecl]<byte*, byte*, double*, int, FrameTransformation*, byte>)
                NativeLibrary.GetExport(library, "TransformFramesProxy");
        }

        // A copy of the native library of the process, loaded; null where the system does not give its path, the copy
        // cannot be written or loaded, or a copy shares the state of the main instance (a system that maps a copy onto
        // the library already loaded)
        internal static Replica Create(int index)
        {
            try
            {
                string source = SpiceApi.NativeLibraryPath();
                if (source == null)
                {
                    return null;
                }

                string target = Path.Combine(ReplicaDirectory(), $"replica{index}-{Path.GetFileName(source)}");
                File.Copy(source, target, true);
                var library = NativeLibrary.Load(target);
                var main = NativeLibrary.Load(source);
                // A system that maps the copy onto the image already loaded gives the main instance's functions: no state
                // of its own, so no replica (the copy's own exports are other addresses)
                if (NativeLibrary.GetExport(library, "KernelCountProxy") == NativeLibrary.GetExport(main, "KernelCountProxy"))
                {
                    return null;
                }

                return new Replica(library);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DllNotFoundException
                                                  or BadImageFormatException or EntryPointNotFoundException)
            {
                return null;
            }
        }

        internal bool TryTake() => Interlocked.CompareExchange(ref _busy, 1, 0) == 0;

        /// <summary>Whether this replica's kernels are those of <paramref name="version"/> (loaded or found unusable).</summary>
        internal bool Holds(long version) => _version == version;

        /// <summary>Whether its kernels hold a CK.</summary>
        internal bool HoldsCk { get; private set; }

        internal void Return() => Volatile.Write(ref _busy, 0);

        /// <summary>Whether this replica's kernels are those of <paramref name="version"/>, loading them from
        /// <paramref name="entries"/> (the list of the main instance at that version) when they are not.</summary>
        internal bool Prepare(long version, SpiceApi.KeeperEntry[] entries)
        {
            if (_version == version)
            {
                return _versionUsable;
            }

            if (entries == null)
            {
                return false;
            }

            _version = version;
            _versionUsable = false;
            HoldsCk = false;
            _clear();
            foreach (var entry in entries)
            {
                if (entry.Source.Length != 0)
                {
                    continue;
                }

                if (!Load(entry.File))
                {
                    _clear();
                    return false;
                }
            }

            if (!SameEntries(entries))
            {
                _clear();
                return false;
            }

            foreach (var entry in entries)
            {
                HoldsCk |= entry.Type == "CK";
            }

            _versionUsable = true;
            return true;
        }

        private bool Load(string file)
        {
            var name = Marshal.StringToHGlobalAnsi(file);
            try
            {
                return _load((byte*)name) != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(name);
            }
        }

        private bool SameEntries(SpiceApi.KeeperEntry[] entries)
        {
            int count = _kernelCount();
            if (count != entries.Length)
            {
                return false;
            }

            var file = new byte[SpiceApi.KernelEntryFileLength];
            var type = new byte[SpiceApi.KernelEntryTypeLength];
            var source = new byte[SpiceApi.KernelEntryFileLength];
            for (int i = 0; i < count; i++)
            {
                fixed (byte* f = file)
                fixed (byte* t = type)
                fixed (byte* o = source)
                {
                    if (_kernelEntry(i, f, file.Length, t, type.Length, o, source.Length) == 0)
                    {
                        return false;
                    }
                }

                var entry = new SpiceApi.KeeperEntry(SpiceApi.DecodeAnsi(file), SpiceApi.DecodeAnsi(type),
                    SpiceApi.DecodeAnsi(source));
                if (entry != entries[i])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>The states of <c>ReadEphemerisProxy</c> at <paramref name="seconds"/>; false where SPICE fails.</summary>
        internal bool ReadEphemeris(double[] seconds, int observerId, int targetId, string frame, string aberration,
            StateVectorData[] states)
        {
            var frameName = Marshal.StringToHGlobalAnsi(frame);
            var aberrationName = Marshal.StringToHGlobalAnsi(aberration);
            try
            {
                fixed (double* epochs = seconds)
                fixed (StateVectorData* output = states)
                {
                    return _readEphemeris(epochs, seconds.Length, observerId, targetId, (byte*)frameName,
                        (byte*)aberrationName, output) != 0;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(frameName);
                Marshal.FreeHGlobal(aberrationName);
            }
        }

        /// <summary>The transformations of <c>TransformFramesProxy</c> at <paramref name="seconds"/>; false where SPICE
        /// fails.</summary>
        internal bool TransformFrames(double[] seconds, string fromFrame, string toFrame, FrameTransformation[] transformations)
        {
            var from = Marshal.StringToHGlobalAnsi(fromFrame);
            var to = Marshal.StringToHGlobalAnsi(toFrame);
            try
            {
                fixed (double* epochs = seconds)
                fixed (FrameTransformation* output = transformations)
                {
                    return _transformFrames((byte*)from, (byte*)to, epochs, seconds.Length, output) != 0;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(from);
                Marshal.FreeHGlobal(to);
            }
        }
    }
}
