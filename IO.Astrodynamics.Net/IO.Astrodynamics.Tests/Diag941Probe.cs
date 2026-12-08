// TEMPORARY (#941 diagnosis, approved by S. Guillet, 2026-12-08): active on GitHub Actions on Linux only, removed before
// the merge. It reads, every 250 ms, the Moon and the Lagrange points from the Earth (de440s and the L-point SPKs of
// Data/SolarSystem) and, every 2 s and after each step of the #916 test BesideACorruptOrTruncatedSpk, the first summary
// of every binary kernel KEEPER holds (dafbfs_, daffna_, the reads that fail in #941). At the first reads that fail or
// differ from the reference, it dumps KEEPER, the DAF handle -> file table, /proc/self/fd with targets and flags, and any
// fort.* file in the working and base directories. Diag941ProbeReport, in ColdStartCollection (run after the parallel
// classes), writes the log to its test output.
#pragma warning disable CA2255

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using IO.Astrodynamics.Tests.Body;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests;

internal static class Diag941Probe
{
    internal static readonly bool Active =
        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" && OperatingSystem.IsLinux();

    private static readonly object Gate = new();
    private static readonly List<string> Log = new();
    private static readonly Queue<string> Recent = new();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly string[] Targets = { "301", "391", "392", "394", "395" };
    private static Dictionary<string, double[]> _reference;
    private static HashSet<(string File, int Handle)> _lastKeeper = new();
    private static int _checks, _problems, _dumps;
    private static long _lastDumpMs = -100000;
    private static string _lastLoopError;

    [ModuleInitializer]
    internal static void Start()
    {
        if (!Active) return;
        new Thread(Loop) { IsBackground = true, Name = "diag941" }.Start();
    }

    internal static IReadOnlyList<string> Snapshot()
    {
        lock (Gate)
        {
            var lines = new List<string>
            {
                $"DIAG941 probe active={Active}, reference={(_reference != null)}, checks={_checks}, problems={_problems}, dumps={_dumps}"
            };
            lines.AddRange(Log);
            return lines;
        }
    }

    /// <summary>A step of the #916 test, logged, then a full check.</summary>
    internal static void Step(string step)
    {
        if (!Active) return;
        Record($"STEP {step}", persist: true);
        try
        {
            var problem = Check(fullScan: true);
            bool referenced;
            lock (Gate) referenced = _reference != null;
            Record($"CHECK after '{step}': {problem ?? (referenced ? "ok" : "ok (full scan only, no reference read yet)")}", persist: true);
            if (problem != null) Dump(problem);
        }
        catch (Exception e)
        {
            Record($"CHECK after '{step}' threw {e.GetType().Name}: {e.Message}", persist: true);
        }
    }

    private static void Loop()
    {
        long tick = 0;
        while (true)
        {
            Thread.Sleep(250);
            tick++;
            try
            {
                var keeper = CspiceDirect.ProbeKeeper();
                TrackKeeper(keeper);
                if (_reference == null)
                {
                    if (!keeper.Any(k => k.File.EndsWith("de440s.bsp", StringComparison.Ordinal)) ||
                        !keeper.Any(k => k.File.EndsWith("L1_de431.bsp", StringComparison.Ordinal)) ||
                        !keeper.Any(k => k.File.EndsWith("L5_de431.bsp", StringComparison.Ordinal)))
                    {
                        continue;
                    }

                    var reference = new Dictionary<string, double[]>();
                    foreach (var target in Targets)
                    {
                        var (state, error) = CspiceDirect.ProbeSpkezr(target);
                        if (error != null)
                        {
                            Record($"REFERENCE read of {target} failed: {error}", persist: true);
                            reference = null;
                            break;
                        }

                        reference[target] = state;
                    }

                    if (reference == null) continue;
                    lock (Gate) _reference = reference;
                    Record($"REFERENCE taken; KEEPER {string.Join(", ", keeper.Select(k => $"{k.Type} h={k.Handle} {Path.GetFileName(k.File)}"))}", persist: true);
                    continue;
                }

                var problem = Check(fullScan: tick % 8 == 0);
                if (problem != null) Dump(problem);
            }
            catch (Exception e)
            {
                var message = $"probe loop threw {e.GetType().Name}: {e.Message}";
                if (message != _lastLoopError) Record(message, persist: false);
                _lastLoopError = message;
            }
        }
    }

    // The first failure or difference of the reads, null when every read is as the reference
    private static string Check(bool fullScan)
    {
        Dictionary<string, double[]> reference;
        lock (Gate)
        {
            reference = _reference;
            _checks++;
        }

        if (reference == null) return null;
        var problems = new List<string>();
        foreach (var target in Targets)
        {
            var (state, error) = CspiceDirect.ProbeSpkezr(target);
            if (error != null) problems.Add($"spkezr {target}: {error}");
            else if (!state.SequenceEqual(reference[target])) problems.Add($"spkezr {target}: [{string.Join(", ", state)}] instead of [{string.Join(", ", reference[target])}]");
        }

        if (fullScan)
        {
            // KEEPER and the reads under one hold of the lock, so that no unload runs between them
            lock (SpiceApi.SyncRoot)
            {
                foreach (var (file, type, handle) in CspiceDirect.ProbeKeeper())
                {
                    // a deleted file is left alone: the tests that delete a kernel SPICE holds (#925) read its errors
                    if (handle == 0 || type is not ("SPK" or "CK" or "PCK") || !File.Exists(file)) continue;
                    var error = CspiceDirect.ProbeFirstSummary(handle);
                    if (error != null) problems.Add($"dafbfs/daffna {type} h={handle} {file}: {error}");
                }
            }
        }

        if (problems.Count == 0) return null;
        lock (Gate) _problems++;
        return string.Join(" | ", problems);
    }

    private static void TrackKeeper(List<(string File, string Type, int Handle)> keeper)
    {
        var now = keeper.Select(k => (k.File, k.Handle)).ToHashSet();
        foreach (var gone in _lastKeeper.Except(now)) Record($"KEEPER - h={gone.Handle} {gone.File}", persist: false);
        foreach (var added in now.Except(_lastKeeper)) Record($"KEEPER + h={added.Handle} {added.File}", persist: false);
        _lastKeeper = now;
    }

    private static void Record(string line, bool persist)
    {
        var stamped = $"{DateTime.UtcNow:HH:mm:ss.fff} [{Environment.CurrentManagedThreadId}] {line}";
        lock (Gate)
        {
            Recent.Enqueue(stamped);
            while (Recent.Count > 300) Recent.Dequeue();
            if (persist && Log.Count < 20000) Log.Add(stamped);
        }
    }

    private static void Dump(string problem)
    {
        lock (Gate)
        {
            if (_dumps >= 3 || Clock.ElapsedMilliseconds - _lastDumpMs < 5000)
            {
                if (Log.Count < 20000) Log.Add($"{DateTime.UtcNow:HH:mm:ss.fff} PROBLEM (no dump) {problem}");
                return;
            }

            _dumps++;
            _lastDumpMs = Clock.ElapsedMilliseconds;
        }

        var dump = new List<string> { $"===== DIAG941 DUMP at {DateTime.UtcNow:HH:mm:ss.fff}: {problem}", "--- recent (KEEPER deltas, steps, checks)" };
        lock (Gate) dump.AddRange(Recent);
        Monitor.Enter(SpiceApi.SyncRoot);
        try
        {
            dump.Add("--- KEEPER (type, handle, dafhfn_ file, size, mtime)");
            foreach (var (file, type, handle) in CspiceDirect.ProbeKeeper())
            {
                var open = handle != 0 ? CspiceDirect.OpenDafFile(handle) : null;
                dump.Add($"{type} h={handle} {file} dafhfn={(open == null ? "-" : open == file ? "same" : open)} {Describe(file)}");
            }
        }
        catch (Exception e)
        {
            dump.Add($"KEEPER dump threw {e.Message}");
        }

        dump.Add("--- DAF handles 1..max (dafhfn_), those KEEPER does not hold");
        try
        {
            var held = CspiceDirect.ProbeKeeper().Select(k => k.Handle).ToHashSet();
            var max = held.DefaultIfEmpty(0).Max() + 50;
            for (int h = 1; h <= max; h++)
            {
                if (held.Contains(h)) continue;
                var open = CspiceDirect.OpenDafFile(h);
                if (open != null) dump.Add($"open DAF h={h} {open} {Describe(open)}");
            }
        }
        catch (Exception e)
        {
            dump.Add($"handle scan threw {e.Message}");
        }
        finally
        {
            Monitor.Exit(SpiceApi.SyncRoot);
        }

        dump.Add("--- /proc/self/fd (fd -> target, flags (octal; 02000000 O_CLOEXEC), pos)");
        try
        {
            int others = 0;
            foreach (var fd in Directory.GetFiles("/proc/self/fd").OrderBy(p => int.Parse(Path.GetFileName(p))))
            {
                string target;
                try
                {
                    target = new FileInfo(fd).LinkTarget ?? "?";
                }
                catch (Exception e)
                {
                    target = "? " + e.Message;
                }

                if (target.StartsWith("socket:", StringComparison.Ordinal) || target.StartsWith("anon_inode:", StringComparison.Ordinal) ||
                    target.StartsWith("pipe:", StringComparison.Ordinal) || target.EndsWith(".dll", StringComparison.Ordinal) ||
                    target.EndsWith(".so", StringComparison.Ordinal) || target.Contains(".so.", StringComparison.Ordinal))
                {
                    others++;
                    continue;
                }

                var info = "";
                try
                {
                    info = string.Join(" ", File.ReadAllLines($"/proc/self/fdinfo/{Path.GetFileName(fd)}")
                        .Where(l => l.StartsWith("pos:", StringComparison.Ordinal) || l.StartsWith("flags:", StringComparison.Ordinal))
                        .Select(l => l.Replace("\t", "")));
                }
                catch (Exception)
                {
                    // the descriptor closed meanwhile
                }

                dump.Add($"fd {Path.GetFileName(fd)} -> {target} {info}");
            }

            dump.Add($"({others} sockets, pipes, anonymous inodes and assemblies or shared libraries)");
        }
        catch (Exception e)
        {
            dump.Add($"fd scan threw {e.Message}");
        }

        dump.Add($"--- fort.* in {Directory.GetCurrentDirectory()} and {AppContext.BaseDirectory}");
        foreach (var directory in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory }.Distinct())
        {
            try
            {
                foreach (var fort in Directory.GetFiles(directory, "fort.*")) dump.Add($"{fort} {Describe(fort)}");
            }
            catch (Exception e)
            {
                dump.Add($"{directory}: {e.Message}");
            }
        }

        dump.Add("===== end of dump");
        lock (Gate) Log.AddRange(dump);
        foreach (var line in dump) Console.Error.WriteLine("DIAG941 " + line);
    }

    private static string Describe(string path)
    {
        try
        {
            if (Directory.Exists(path)) return "(a directory)";
            var info = new FileInfo(path);
            if (!info.Exists) return "(missing)";
            return $"size={info.Length} mtime={info.LastWriteTimeUtc:HH:mm:ss.fff}";
        }
        catch (Exception e)
        {
            return "(" + e.Message + ")";
        }
    }
}

/// <summary>TEMPORARY (#941): writes the probe's log, after the parallel classes.</summary>
[Collection(nameof(ColdStartCollection))]
public class Diag941ProbeReport(ITestOutputHelper output)
{
    [Fact]
    public void Report()
    {
        foreach (var line in Diag941Probe.Snapshot()) output.WriteLine(line);
    }
}
