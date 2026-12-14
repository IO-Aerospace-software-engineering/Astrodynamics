// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Tests.ColdStart;

/// <summary>
/// The mode <c>frame-decision-lock</c> (#983): the reads in the frame of a site from the kernels while another thread unloads
/// and loads again the frame kernel that defines it, <c>earth_topo_201023.tf</c>, which no test process may unload
/// (<c>Data/SolarSystem</c>). Whether a loaded kernel defines the frame decides the read: SPICE's by the kernel name when one
/// does, the library's, the frame of the site's J2000 coordinates, when none does (#690). The decision and the read must
/// see the same kernel pool, so every read gives, bit for bit, one of the two results of a read alone in the process, before
/// and after the unload.
/// </summary>
/// <remarks>
/// <para>
/// Three reads of DSS-13's frame (<c>DSS-13_TOPO</c> when <c>earth_topo_201023.tf</c> is loaded): the transform
/// <see cref="SpiceApi.TransformFrame(Time, Frame, Frame)"/> to ICRF, the ephemeris read of the Moon from the Earth
/// <see cref="SpiceApi.ReadEphemeris(Time, int, int, Frame, Aberration)"/> in it, and the coordinate search
/// <see cref="WindowSearches.FindCoordinateWindows"/> of the Moon's declination from the site in it. Before #983,
/// <see cref="SpiceApi.TransformFrame(Time, Frame, Frame)"/> decided under one lock and read under another, so an unload
/// between them threw the <see cref="ArgumentException"/> of an unknown frame; the ephemeris read decided the frame
/// managed under its lock and asked the kernel pool again for the rotation, which a load in between turned into the kernel
/// frame (neither result); and the coordinate search decided on CSPICE under one lock and refused under the next the frame
/// it no longer knew (<see cref="ArgumentException"/>).
/// </para>
/// <para>
/// Arguments: the kernel directory and the mode, then the duration of each read's run in milliseconds. Prints one MEASURE
/// line per read: the reads, how many gave each result, the unloads. Exit 0 when every read gave one of its two results,
/// 1 with the first other outcome on the standard error.
/// </para>
/// </remarks>
internal static class FrameDecisionLockChild
{
    private const string TopoKernel = "earth_topo_201023.tf";
    private const int UnloaderPauseMilliseconds = 2;

    internal static int Run(string kernels, int durationMilliseconds)
    {
        try
        {
            var directory = new DirectoryInfo(kernels);
            SpiceApi.Instance.LoadKernels(directory);
            var topo = new FileInfo(Path.Combine(directory.FullName, TopoKernel));
            var earth = new CelestialBody(PlanetsAndMoons.Earth);
            var moon = new CelestialBody(PlanetsAndMoons.Moon);
            var site = new Site(13, "DSS-13", earth);
            var frame = site.Frame;
            var epoch = new Time(2021, 6, 1, 12, 0, 0, TimeScale.TDB);
            var window = new Window(epoch, epoch.AddHours(12.0));
            var options = new WindowSearchOptions { Step = TimeSpan.FromHours(1.0) };

            // The managed coordinate search reads the frame at each of its samples, each read deciding on the pool of its time:
            // a search that spans an unload mixes the two frames, which is not this check-then-read split, so only its
            // outcome is checked: no exception
            var reads = new (string Label, Func<string> Read, bool Exact)[]
            {
                ("TransformFrame", () => Text(SpiceApi.Instance.TransformFrame(epoch, frame, Frame.ICRF)), true),
                ("ReadEphemeris", () => Text(SpiceApi.Instance.ReadEphemeris(epoch, 399, 301, frame, Aberration.None)), true),
                ("FindCoordinateWindows", () => Text(site.FindCoordinateWindows(window, moon, frame, CoordinateSystem.RaDec,
                    Coordinate.Declination, RelationalOperator.GreaterThan, 0.0, options)), false)
            };

            foreach (var (label, read, exact) in reads)
            {
                // The two results of a read alone: the kernel frame, then the frame of the coordinates
                string kernelFrame = read();
                SpiceApi.Instance.UnloadKernels(topo);
                string coordinatesFrame = read();
                SpiceApi.Instance.LoadKernels(topo);
                Check($"{label}: the two frames give two results", kernelFrame != coordinatesFrame);
                Check($"{label}: the kernel frame again once loaded", read() == kernelFrame);

                if (!Race(label, read, exact, topo, kernelFrame, coordinatesFrame, durationMilliseconds))
                {
                    return 1;
                }
            }

            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 1;
        }
    }

    // Reads in a loop while another thread unloads and loads the frame kernel; false, with the outcome on the standard error,
    // when a read gives neither result
    private static bool Race(string label, Func<string> read, bool exact, FileInfo topo, string kernelFrame, string coordinatesFrame, int durationMilliseconds)
    {
        int unloads = 0;
        bool stop = false;
        Exception unloader = null;
        var thread = new Thread(() =>
        {
            try
            {
                while (!Volatile.Read(ref stop))
                {
                    // A pause in each state, so that the reads are not starved of the lock
                    SpiceApi.Instance.UnloadKernels(topo);
                    Thread.Sleep(UnloaderPauseMilliseconds);
                    SpiceApi.Instance.LoadKernels(topo);
                    Thread.Sleep(UnloaderPauseMilliseconds);
                    unloads++;
                }
            }
            catch (Exception e)
            {
                unloader = e;
            }
        });

        var counts = new Dictionary<string, int> { ["kernel frame"] = 0, ["coordinates frame"] = 0, ["mixed"] = 0 };
        string failure = null;
        var clock = Stopwatch.StartNew();
        thread.Start();
        try
        {
            while (clock.ElapsedMilliseconds < durationMilliseconds && failure == null)
            {
                string result;
                try
                {
                    result = read();
                }
                catch (Exception e)
                {
                    failure = $"{label} threw: {e}";
                    break;
                }

                if (result == kernelFrame) counts["kernel frame"]++;
                else if (result == coordinatesFrame) counts["coordinates frame"]++;
                else if (!exact) counts["mixed"]++;
                else failure = $"{label} gave neither result: {result}, kernel frame {kernelFrame}, coordinates frame {coordinatesFrame}";
            }
        }
        finally
        {
            Volatile.Write(ref stop, true);
            thread.Join();
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"MEASURE #983 {label}: {counts.Values.Sum()} reads, {counts["kernel frame"]} kernel frame, {counts["coordinates frame"]} coordinates frame, {counts["mixed"]} mixed, {unloads} unloads"));
        if (unloader != null)
        {
            Console.Error.WriteLine($"The unloads threw: {unloader}");
            return false;
        }

        if (failure != null)
        {
            Console.Error.WriteLine(failure);
            return false;
        }

        return true;
    }

    // The doubles of a result, round trip, so that two results are equal when they are bit for bit
    private static string Text(StateOrientation orientation) => string.Join(" ", new[]
    {
        orientation.Rotation.W, orientation.Rotation.VectorPart.X, orientation.Rotation.VectorPart.Y, orientation.Rotation.VectorPart.Z,
        orientation.AngularVelocity.X, orientation.AngularVelocity.Y, orientation.AngularVelocity.Z
    }.Select(R));

    private static string Text(StateVector state) => string.Join(" ", new[]
    {
        state.Position.X, state.Position.Y, state.Position.Z, state.Velocity.X, state.Velocity.Y, state.Velocity.Z
    }.Select(R));

    private static string Text(IReadOnlyList<Window> windows) =>
        string.Join(" ", windows.Select(w => $"[{w.StartDate.ToTdb()} {w.EndDate.ToTdb()}]"));

    private static string R(double x) => x.ToString("R", CultureInfo.InvariantCulture);

    private static void Check(string what, bool holds)
    {
        if (!holds)
        {
            throw new InvalidOperationException($"Check failed: {what}");
        }
    }
}
