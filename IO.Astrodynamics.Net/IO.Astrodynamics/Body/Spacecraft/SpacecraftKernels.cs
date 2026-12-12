// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace IO.Astrodynamics.Body.Spacecraft;

/// <summary>
/// The kernels of one instrument that <see cref="Spacecraft.WriteKernels"/> wrote: its frame kernel
/// (<see cref="Instrument.WriteFrame"/>) and its instrument kernel (<see cref="Instrument.WriteKernel"/>).
/// </summary>
/// <param name="Instrument">The instrument.</param>
/// <param name="Frame">Its frame kernel, <c>&lt;spacecraft&gt;_&lt;instrument&gt;.tf</c>.</param>
/// <param name="Kernel">Its instrument kernel, <c>&lt;spacecraft&gt;_&lt;instrument&gt;.ti</c>.</param>
public sealed record InstrumentKernelFiles(Instrument Instrument, FileInfo Frame, FileInfo Kernel);

/// <summary>
/// The kernels of a spacecraft that <see cref="Spacecraft.WriteKernels"/> wrote into one directory and loaded, each file
/// by its own path: <see cref="Dispose"/> unloads exactly what the call loaded, and the files stay on disk (R14 and
/// decisions 79 and 80 of #668, decided by S. Guillet, 2026-11-23).
/// </summary>
/// <remarks>
/// <para>
/// The handle unloads the records of its own load, by reference: a file a user's load of the directory, or of a directory
/// above it, took into its entry of <see cref="SpiceApi.GetLoadedKernels"/> while the handle lived is unloaded at
/// <see cref="Dispose"/> and that entry replaced by its other files, as <see cref="SpiceApi.UnloadKernels(FileSystemInfo)"/>
/// of a file inside it does: a load made while the handle lives furnishes nothing for its files and does not take them
/// over; load them again after <see cref="Dispose"/> to keep them. A file loaded again under the same name after the
/// handle's record left SPICE (a user's unload, a writer that replaced it) is not the handle's and stays.
/// </para>
/// <para>
/// The handle's set defines the body and frame names and codes of its spacecraft and instruments for
/// <see cref="Spacecraft.WriteKernels"/>, which refuses a spacecraft that would define one of the names under another id
/// (#825, step 8 of #850) or one of the codes under another name (#870, step 8b): each while SPICE holds, from the handle's own load, the frame kernel that defines it (the
/// spacecraft's for its body and frame names, an instrument's for its frame name). After <see cref="Dispose"/> the set
/// defines none; a user's unload of one of its frame kernels drops the names and codes of that kernel only.
/// </para>
/// <para>
/// No finalizer: an undisposed handle leaves its kernels loaded for the life of the process, as
/// <see cref="SpiceApi.LoadKernels(FileSystemInfo)"/> does, and never takes the SPICE lock from the finalizer thread.
/// </para>
/// </remarks>
public sealed class SpacecraftKernels : IDisposable
{
    // The handles not yet disposed whose names WriteKernels registered, read and written under the lock of SPICE
    // (SpiceApi.SyncRoot), which WriteKernels holds from its checks to its last load (#825)
    private static readonly List<SpacecraftKernels> NamedSets = new();

    private readonly IReadOnlyList<SpiceApi.KernelFile> _loaded;

    // The names the frame kernels of the set define, each with the record of the frame kernel that defines it (#825)
    private IReadOnlyList<(Kernels.KernelSetNames.Definition Definition, SpiceApi.KernelFile Record)> _names = [];
    private int _disposed;

    internal SpacecraftKernels(FileInfo clock, FileInfo frame, FileInfo ephemeris, FileInfo orientation,
        IReadOnlyList<InstrumentKernelFiles> instruments, IReadOnlyList<SpiceApi.KernelFile> loaded)
    {
        Clock = clock;
        Frame = frame;
        Ephemeris = ephemeris;
        Orientation = orientation;
        Instruments = instruments;
        _loaded = loaded;
    }

    /// <summary>The clock kernel (SCLK), <c>&lt;spacecraft&gt;.tsc</c> (<see cref="IO.Astrodynamics.Body.Spacecraft.Clock.Write"/>).</summary>
    public FileInfo Clock { get; }

    /// <summary>The frame kernel of the spacecraft frame, <c>&lt;spacecraft&gt;.tf</c> (<see cref="SpacecraftFrame.Write"/>).</summary>
    public FileInfo Frame { get; }

    /// <summary>The SPK of the propagated trajectory, <c>&lt;spacecraft&gt;.bsp</c> (<see cref="Spacecraft.WriteEphemeris(FileInfo, TimeSystem.Window, System.TimeSpan)"/>).</summary>
    public FileInfo Ephemeris { get; }

    /// <summary>The CK of the attitude, <c>&lt;spacecraft&gt;.bc</c> (<see cref="Spacecraft.WriteOrientation(FileInfo, TimeSystem.Window, System.TimeSpan)"/>).</summary>
    public FileInfo Orientation { get; }

    /// <summary>The frame and instrument kernels of each instrument, in the order of <see cref="Spacecraft.Instruments"/>.</summary>
    public IReadOnlyList<InstrumentKernelFiles> Instruments { get; }

    /// <summary>
    /// The files in the order <see cref="Spacecraft.WriteKernels"/> loads them: the clock, the frame, each instrument's
    /// frame and instrument kernels, the SPK and the CK.
    /// </summary>
    internal IEnumerable<FileInfo> Files => new[] { Clock, Frame }.Concat(Instruments.SelectMany(x => new[] { x.Frame, x.Kernel }))
        .Concat(new[] { Ephemeris, Orientation });

    /// <summary>
    /// True until <see cref="Dispose"/>: the handle has not unloaded its files. A user's <see cref="SpiceApi.UnloadKernels(FileSystemInfo)"/>
    /// or <see cref="SpiceApi.ClearKernels"/> of them is not tracked.
    /// </summary>
    public bool IsLoaded => Volatile.Read(ref _disposed) == 0;

    /// <summary>
    /// Registers the names the frame kernels of the set define (<see cref="Kernels.KernelSetNames"/>), each counted while
    /// SPICE holds the record of the handle's own load of its frame kernel: <paramref name="definitions"/> of the
    /// spacecraft by <see cref="Frame"/>, those of an instrument by its frame kernel. Called by
    /// <see cref="Spacecraft.WriteKernels"/> under the lock of SPICE, once the set is loaded.
    /// </summary>
    internal void RegisterNames(IEnumerable<Kernels.KernelSetNames.Definition> definitions)
    {
        SpiceApi.KernelFile RecordOf(FileInfo file) => _loaded.FirstOrDefault(x => string.Equals(x.Name, file.FullName, StringComparison.Ordinal));
        var names = new List<(Kernels.KernelSetNames.Definition, SpiceApi.KernelFile)>();
        foreach (var definition in definitions)
        {
            var file = definition.Source is Instrument instrument ? Instruments.First(x => ReferenceEquals(x.Instrument, instrument)).Frame : Frame;
            var record = RecordOf(file);
            if (record != null)
            {
                names.Add((definition, record));
            }
        }

        lock (SpiceApi.SyncRoot)
        {
            _names = names;
            NamedSets.Add(this);
        }
    }

    /// <summary>
    /// Throws when a name of <paramref name="definitions"/> is defined under another code, or a code under another name,
    /// by a set of <see cref="Spacecraft.WriteKernels"/> while SPICE holds, from the set's own load, the frame kernel that
    /// defines it (#825, step 8 of #850; #870, step 8b): both loaded, SPICE would read whichever frame kernel it loaded
    /// last. The same name under the same code (the same spacecraft written again) is one definition. Called under the
    /// lock of SPICE, before anything is written.
    /// </summary>
    /// <exception cref="InvalidOperationException">A name is defined under another code, or a code under another name, by
    /// a loaded set.</exception>
    internal static void ThrowIfDefinedByLoadedSets(IReadOnlyCollection<Kernels.KernelSetNames.Definition> definitions, string owner)
    {
        lock (SpiceApi.SyncRoot)
        {
            // A set whose frame kernels SPICE no longer holds from its load (a user's unload) defines nothing any more
            NamedSets.RemoveAll(x => !x._names.Any(n => SpiceApi.Instance.HoldsRecord(n.Record)));
            foreach (var set in NamedSets)
            {
                foreach (var (loaded, record) in set._names)
                {
                    var definition = definitions.FirstOrDefault(x => Kernels.KernelSetNames.Conflict(loaded, x));
                    if (definition != null && SpiceApi.Instance.HoldsRecord(record))
                    {
                        throw new InvalidOperationException(
                            $"The kernels of {owner} cannot be written: {Kernels.KernelSetNames.Describe(loaded, definition)}, loaded by the SpacecraftKernels of {record.Name}. Dispose that handle (or unload {record.Name}) first, or {Kernels.KernelSetNames.Remedy(loaded, definition)}.");
                    }
                }
            }
        }
    }

    /// <summary>
    /// Unloads the files the call loaded, those SPICE still holds from it, in one pass, and leaves them on disk. A second
    /// call does nothing.
    /// </summary>
    /// <exception cref="IO.Astrodynamics.Exceptions.SpiceException">SPICE failed to unload a file and no later unload of the call repaired it (a text
    /// kernel of the pool deleted since its load); every file of the handle is unloaded before the exception, and the
    /// handle is disposed.</exception>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        lock (SpiceApi.SyncRoot)
        {
            NamedSets.Remove(this);
            SpiceApi.Instance.UnloadKernelFilesScoped(_loaded);
        }
    }
}
