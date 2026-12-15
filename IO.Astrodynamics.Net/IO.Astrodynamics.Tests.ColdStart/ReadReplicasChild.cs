// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Tests.ColdStart;

/// <summary>
/// The mode <c>read-replicas</c> (#966, option C of design PR #982): the read replicas of CSPICE, alone in a process, since
/// their number is a setting of the process (<see cref="Configuration.SetSpiceReadReplicas"/>). Every grid a replica reads is
/// the grid the main instance reads, bit for bit, through changes of the kernel set; the propagations of several threads on
/// replicas are those of one thread without them; and the throughput of the constructions on 1 and 4 threads, with and
/// without replicas, is printed for the CI logs of the three platforms.
/// </summary>
/// <remarks>
/// Arguments: the kernel directory and the mode, then the duration of each throughput run in milliseconds. Prints the
/// MEASURE lines, exits 0 when every check holds, 1 otherwise.
/// </remarks>
internal static class ReadReplicasChild
{
    private static readonly Time Epoch = new(2025, 8, 25, 11, 55, 44, TimeScale.UTC);

    internal static int Run(string kernels, int milliseconds)
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo(kernels));
        var data = Directory.GetParent(Path.GetFullPath(kernels))!.FullName;
        // The static bodies read their data first: an item whose data are not yet read reads its grid epoch by epoch, not in
        // the batched read the replicas serve (CelestialItem.ReadsEphemerisFromSpice)
        _ = PlanetsAndMoons.EarthBody.GM + PlanetsAndMoons.MoonBody.GM + Stars.SunBody.GM + Barycenters.MarsBarycenter.GM;

        Configuration.Instance.SetSpiceReadReplicas(2);
        var probe = Grids();
        bool available = SpiceReadReplicas.Built > 0 && SpiceReadReplicas.ServedReads > 0;
        Console.WriteLine($"MEASURE #966 replicas available {available}, built {SpiceReadReplicas.Built}, served " +
                          $"{SpiceReadReplicas.ServedReads}, fallback {SpiceReadReplicas.FallbackReads}");
        Check(available || !OperatingSystem.IsLinux(), "the replicas serve the grids on Linux");
        Check(!available || SpiceReadReplicas.ServedReads == 9, "the replicas serve the 9 grids of the probe (3 bodies in 2 frames, 3 orientations)");

        // The grids with and without replicas, through changes of the kernel set: the initial set, a kernel loaded (the LRO
        // SPK), a CK loaded (orientations then read by the main instance), and both unloaded
        CompareGrids("initial set", probe);
        var lro = new FileInfo(Path.Combine(data, "LRO", "lro-reconstructed-2023349_2024075_v01_little_endian.bsp"));
        SpiceApi.Instance.LoadKernels(lro);
        CompareGrids("LRO SPK loaded", Grids());
        CompareLro("LRO SPK loaded", lro);
        var ck = new DirectoryInfo(Path.Combine(data, "CkPriorityReference"));
        SpiceApi.Instance.LoadKernels(ck);
        long servedBefore = SpiceReadReplicas.ServedReads;
        CompareGrids("CK loaded", Grids());
        Console.WriteLine($"MEASURE #966 with a CK loaded, replica reads {SpiceReadReplicas.ServedReads - servedBefore} " +
                          "(the ephemerides; the orientations read by the main instance)");
        Check(!available || SpiceReadReplicas.ServedReads - servedBefore == 6, "with a CK loaded, the replicas read the 6 ephemeris grids only");
        SpiceApi.Instance.UnloadKernels(ck);
        SpiceApi.Instance.UnloadKernels(lro);
        CompareGrids("CK and LRO SPK unloaded", Grids());
        CompareLro("LRO SPK unloaded", lro);

        // The propagations of 4 threads on 2 replicas, each bit for bit the propagation of one thread without replicas
        Configuration.Instance.SetSpiceReadReplicas(0);
        var reference = Fingerprint(Build(TimeSpan.FromDays(1), 0).Propagate());
        Configuration.Instance.SetSpiceReadReplicas(2);
        var fingerprints = new string[8];
        Parallel.For(0, fingerprints.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 },
            i => fingerprints[i] = Fingerprint(Build(TimeSpan.FromDays(1), i + 1).Propagate()));
        Check(fingerprints.All(x => x == reference), "8 propagations of 4 threads on replicas are the one-thread propagation");

        // The throughput of the constructions, with and without replicas
        var orbit = Orbit().Period();
        foreach (var (label, length) in new[] { ("1 orbit", orbit), ("1 day", TimeSpan.FromDays(1)) })
        {
            foreach (int replicas in new[] { 0, 4 })
            {
                Configuration.Instance.SetSpiceReadReplicas(replicas);
                foreach (int threads in new[] { 1, 4 })
                {
                    double rate = Throughput(length, threads, milliseconds);
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"MEASURE #966 constructions LEO {label} EGM2008/10 Moon+Sun, {replicas} replicas, {threads} threads: {rate:F1} /s"));
                }
            }
        }

        Console.WriteLine($"MEASURE #966 environment {Environment.ProcessorCount} processors, {RuntimeName()}");
        return _failures == 0 ? 0 : 1;
    }

    private static int _failures;

    private static void Check(bool condition, string what)
    {
        if (!condition)
        {
            _failures++;
            Console.Error.WriteLine($"FAIL #966 {what}");
        }
    }

    private static string RuntimeName() => System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;

    // The grids of the caches of a propagation: the Moon, the Sun and the Mars barycentre from the Earth in ICRF and in
    // ECLIPJ2000, and the orientations of ITRF93, IAU_EARTH (the text PCK) and MOON_ME (a TK frame on a binary PCK) over a day
    private static (Vector3[] Ephemerides, (Quaternion, Vector3, bool)[] Orientations) Grids()
    {
        var window = new Window(Epoch, TimeSpan.FromDays(1));
        var earth = PlanetsAndMoons.EarthBody;
        var positions = new List<Vector3>();
        foreach (var frame in new[] { Frame.ICRF, Frame.ECLIPJ2000 })
        {
            var cache = new PropagationEphemerisCache(window,
                new (CelestialItem, Aberration)[]
                {
                    (PlanetsAndMoons.MoonBody, Aberration.None), (Stars.SunBody, Aberration.None),
                    (Barycenters.MarsBarycenter, Aberration.None)
                }, earth, frame, TimeSpan.FromSeconds(60));
            for (double t = 0; t <= 86400.0; t += 37.0)
            {
                foreach (var id in new[] { 301, 10, 4 })
                {
                    var (position, velocity) = cache.GetState(id, Aberration.None, Epoch.ToTdb().AddSeconds(t));
                    positions.Add(position);
                    positions.Add(velocity);
                }
            }
        }

        var orientations = new List<(Quaternion, Vector3, bool)>();
        foreach (var name in new[] { "ITRF93", "IAU_EARTH", "MOON_ME" })
        {
            var cache = new PropagationFrameOrientationCache(window, new Frame(name), TimeSpan.FromSeconds(60));
            cache.ReadGrid();
            for (int i = 0; i < cache.GridSize; i++)
            {
                orientations.Add(cache.GridPoint(i));
            }
        }

        return (positions.ToArray(), orientations.ToArray());
    }

    // The grids read with replicas (given) and by the main instance alone, compared bit for bit
    private static void CompareGrids(string label, (Vector3[] Ephemerides, (Quaternion, Vector3, bool)[] Orientations) withReplicas)
    {
        int count = SpiceReadReplicas.Count;
        Configuration.Instance.SetSpiceReadReplicas(0);
        var main = Grids();
        Configuration.Instance.SetSpiceReadReplicas(count);
        int differ = withReplicas.Ephemerides.Where((x, i) => !Same(x, main.Ephemerides[i])).Count() +
                     withReplicas.Orientations.Where((x, i) => !Same(x, main.Orientations[i])).Count();
        Console.WriteLine($"MEASURE #966 {label}: {withReplicas.Ephemerides.Length + withReplicas.Orientations.Length} " +
                          $"values, {differ} differ");
        Check(differ == 0, $"{label}: the grids of the replicas are those of the main instance");
    }

    // The grid of LRO from the Moon, through a replica and the main instance: the same states while its SPK is loaded, and
    // none from either once it is unloaded
    private static void CompareLro(string label, FileInfo lro)
    {
        var window = new Window(new Time(2023, 12, 16, 0, 0, 0, TimeScale.TDB), TimeSpan.FromHours(6));
        var epochs = window.Sample(TimeSpan.FromSeconds(60), includeEnd: true).ToArray();
        var replicaPositions = new Vector3[epochs.Length];
        var replicaVelocities = new Vector3[epochs.Length];
        var mainPositions = new Vector3[epochs.Length];
        var mainVelocities = new Vector3[epochs.Length];
        bool onReplica = SpiceApi.Instance.TryReadEphemerisPoints(epochs, 301, -85, Frame.ICRF, Aberration.None,
            replicaPositions, replicaVelocities, onReplica: true);
        bool onMain = SpiceApi.Instance.TryReadEphemerisPoints(epochs, 301, -85, Frame.ICRF, Aberration.None, mainPositions,
            mainVelocities);
        bool same = onReplica == onMain && (!onMain || replicaPositions.Zip(mainPositions).All(x => Same(x.First, x.Second)));
        Console.WriteLine($"MEASURE #966 LRO from the Moon, {label}: read {onMain}, same {same}");
        Check(same, $"LRO from the Moon, {label}");
    }

    private static bool Same(Vector3 a, Vector3 b) => a.X.Equals(b.X) && a.Y.Equals(b.Y) && a.Z.Equals(b.Z);

    private static bool Same((Quaternion, Vector3, bool) a, (Quaternion, Vector3, bool) b) =>
        a.Item1.W.Equals(b.Item1.W) && Same(a.Item1.VectorPart, b.Item1.VectorPart) && Same(a.Item2, b.Item2) && a.Item3 == b.Item3;

    private static CelestialBody _earth;

    private static StateVector Orbit()
    {
        _earth ??= new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch, GeopotentialModelParameters.Egm2008(10));
        return new StateVector(new Vector3(5442162.5926801835, -4068949.8468206248, -13456.851447751518),
            new Vector3(2858.1975428173836, 3809.7859312745794, 6002.1266931226886), _earth, Epoch, Frame.ICRF);
    }

    private static CentralBodyPropagator Build(TimeSpan length, int index)
    {
        var spacecraft = new Spacecraft(-1000 - index, "REPLICA" + index, 100.0, Orbit());
        return new CentralBodyPropagator(new Window(Epoch, length), spacecraft, new PropagationOptions
        {
            ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody],
            CovariancePropagation = CovariancePropagationOptions.None
        });
    }

    private static string Fingerprint(PropagationSolution solution)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var state in solution.Sample(solution.Window, TimeSpan.FromSeconds(97)))
        {
            builder.Append(BitConverter.DoubleToInt64Bits(state.Position.X)).Append(' ')
                .Append(BitConverter.DoubleToInt64Bits(state.Position.Y)).Append(' ')
                .Append(BitConverter.DoubleToInt64Bits(state.Position.Z)).Append(' ')
                .Append(BitConverter.DoubleToInt64Bits(state.Velocity.X)).Append('\n');
        }

        return builder.ToString();
    }

    // Constructions per second over the duration, on the threads, after a warm-up of each thread
    private static double Throughput(TimeSpan length, int threads, int milliseconds)
    {
        long count = 0;
        int next = 100;
        var start = new Barrier(threads + 1);
        var workers = Enumerable.Range(0, threads).Select(_ => new Thread(() =>
        {
            for (int i = 0; i < 3; i++)
            {
                Build(length, Interlocked.Increment(ref next) % 900000);
            }

            start.SignalAndWait();
            var watch = Stopwatch.StartNew();
            long built = 0;
            while (watch.ElapsedMilliseconds < milliseconds)
            {
                Build(length, Interlocked.Increment(ref next) % 900000);
                built++;
            }

            Interlocked.Add(ref count, built);
        })).ToList();
        workers.ForEach(x => x.Start());
        start.SignalAndWait();
        workers.ForEach(x => x.Join());
        return count * 1000.0 / milliseconds;
    }
}
