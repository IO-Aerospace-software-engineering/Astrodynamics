// Profile of #961, removed before the merge: where the milliseconds of "Analyze, covariance held in RTN" go, built
// against main with the prototype (main/) and against bee2639 (bee/, the symbol BEE), both with a read hook on
// Spacecraft.GetEphemeris and GetGeometricStateRelativeTo.
// Usage: ./IO.Astrodynamics.ConformanceRunner rtn | chain [rounds]

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using IO.Astrodynamics;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Performance;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;

namespace Profile961;

internal static class Program
{
    private static int Main(string[] args)
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
#if BEE
        Console.WriteLine("tree bee2639");
#else
        Console.WriteLine($"tree main + prototype, mode {RK78ContinuousExtension.Mode}");
#endif
        switch (args.Length > 0 ? args[0] : "rtn")
        {
            case "rtn":
                Rtn();
                break;
            case "chain":
                Chain(args.Length > 1 ? int.Parse(args[1]) : 5);
                break;
        }

        return 0;
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(x => x).ToArray();
        return sorted[sorted.Length / 2];
    }

    // Median over `runs` of one pass of `action`, in ms
    private static double Time(Action action, int runs = 15, int warmups = 3)
    {
        var times = new List<double>();
        for (int i = 0; i < warmups + runs; i++)
        {
            var sw = Stopwatch.StartNew();
            action();
            if (i >= warmups) times.Add(sw.Elapsed.TotalMilliseconds);
        }

        return Median(times);
    }

    private static void Rtn()
    {
        var b = new ConjunctionCovarianceBenchmarks();
        b.GlobalSetup();
        for (int i = 0; i < 3; i++) b.HeldInRtn();

        var reads = new List<(Spacecraft Spacecraft, Time Epoch, string Kind)>();
        Spacecraft.ReadHook = (s, e, k) => reads.Add((s, e, k));
        var encounter = b.HeldInRtn();
        Spacecraft.ReadHook = null;
        Console.WriteLine($"TCA {encounter.Tca} miss {encounter.MissDistanceMeters:R} m");

        double total = Time(() => b.HeldInRtn(), 21);
        Console.WriteLine($"HeldInRtn, later calls: {total:F3} ms");
        foreach (var g in reads.GroupBy(r => (r.Spacecraft.Name, r.Kind)).OrderBy(g => g.Key.Name))
            Console.WriteLine($"  reads of {g.Key.Name,-10} {g.Key.Kind,-12} {g.Count(),6}, distinct epochs " +
                              $"{g.Select(r => r.Epoch).Distinct().Count()}");

        var top = reads.Where(r => r.Kind == "GetEphemeris").ToArray();
        var earth = (ILocalizable)top[0].Spacecraft.InitialOrbitalParameters.Observer;
        const int repeat = 20;
        double l1 = Time(() =>
        {
            for (int k = 0; k < repeat; k++)
                foreach (var r in top) r.Spacecraft.GetEphemeris(r.Epoch, earth, Frame.ICRF, Aberration.None);
        }, 7, 2) / repeat;
        double perRead = l1 * 1000.0 / top.Length;
        long hash = 17;
        foreach (var r in top)
        {
            var st = r.Spacecraft.GetEphemeris(r.Epoch, earth, Frame.ICRF, Aberration.None);
            hash = hash * 31 + BitConverter.DoubleToInt64Bits(st.Position.X) ^ BitConverter.DoubleToInt64Bits(st.Velocity.Z);
        }

        Console.WriteLine($"  hash of the {top.Length} reads {hash:X16}");
        Console.WriteLine($"  replay of the {top.Length} GetEphemeris reads: {l1:F3} ms, {perRead:F3} µs a read; " +
                          $"the rest of the analysis {total - l1:F3} ms");

#if !BEE
        Layers(top, earth, repeat);
        FirstCall(b, top);
#endif
    }

#if !BEE
    // A first call: the extensions of both participants cleared before each call
    private static void FirstCall(ConjunctionCovarianceBenchmarks b, (Spacecraft Spacecraft, Time Epoch, string Kind)[] top)
    {
        var solutions = top.Select(r => r.Spacecraft.LastPropagation).Distinct().ToArray();
        var times = new List<double>();
        long evaluations = 0;
        int extended = 0;
        for (int r = 0; r < 12; r++)
        {
            foreach (var s in solutions)
            foreach (var segment in s.Segments)
                segment.Dense = null;
            long e0 = RK78ContinuousExtension.Evaluations;
            var sw = Stopwatch.StartNew();
            b.HeldInRtn();
            if (r >= 3) times.Add(sw.Elapsed.TotalMilliseconds);
            evaluations = RK78ContinuousExtension.Evaluations - e0;
            extended = solutions.Sum(s => s.Segments.Sum(g => g.Dense?.Count(d => d != null) ?? 0));
        }

        Console.WriteLine($"HeldInRtn, first call (extensions cleared): {Median(times):F3} ms, {extended} steps extended, " +
                          $"{evaluations} evaluations of the forces");
    }
#endif

#if !BEE
    // The layers of a read of a propagated spacecraft, each replayed alone over the epochs of the analysis
    private static void Layers((Spacecraft Spacecraft, Time Epoch, string Kind)[] top, ILocalizable earth, int repeat)
    {
        var segmentAt = typeof(PropagationSolution).GetMethod("SegmentAt",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var located = top.Select(r =>
        {
            var solution = r.Spacecraft.LastPropagation;
            var args = new object[] { r.Epoch, 0.0 };
            var segment = (PropagationSegment)segmentAt.Invoke(solution, args);
            double t = (double)args[1];
            int k = segment.FindStepIndex(System.Math.Min(t, segment.DurationSeconds));
            var step = segment.Steps[k];
            bool inside = t > 0 && t < step.CumulativeTime + step.StepSizeSeconds;
            RK78DenseStep dense = null;
            if (inside)
                lock (solution.Dynamics.SyncRoot)
                    dense = solution.Dynamics.DenseStep(segment, k);
            return (r.Spacecraft, r.Epoch, Solution: solution, Segment: segment, T: t, Step: step, Dense: dense,
                Theta: (t - step.CumulativeTime) / step.StepSizeSeconds, Inside: inside,
                Trajectory: r.Spacecraft.Trajectory);
        }).ToArray();
        Console.WriteLine($"  reads inside a step {located.Count(x => x.Inside)} of {located.Length}");

        double Layer(string name, Action<int> read)
        {
            double ms = Time(() =>
            {
                for (int k = 0; k < repeat; k++)
                    for (int i = 0; i < located.Length; i++) read(i);
            }, 7, 2) / repeat;
            Console.WriteLine($"  {name,-72} {ms * 1000.0 / located.Length,8:F3} µs a read");
            return ms;
        }

        var sv = new StateVector[located.Length];
        Layer("L1 Spacecraft.GetEphemeris(epoch, earth, ICRF, None)",
            i => located[i].Spacecraft.GetEphemeris(located[i].Epoch, earth, Frame.ICRF, Aberration.None));
        Layer("L2 Trajectory.StateWithin (SolutionTrajectory: + new StateVector)",
            i => sv[i] = located[i].Trajectory.StateWithin(located[i].Epoch, 0.0));
        Layer("L3 PropagationSolution.IcrfStateWithin (+ rotation to ICRF)",
            i => located[i].Solution.IcrfStateWithin(located[i].Epoch, 0.0));
        Layer("L4 PropagationSolution.StateWithin (+ TryLocate: Window, instants)",
            i => located[i].Solution.StateWithin(located[i].Epoch, 0.0));
        Layer("L5 PropagationSolution.InterpolateAt (+ SegmentAt: time argument)",
            i => located[i].Solution.InterpolateAt(located[i].Epoch));
        Layer("L6 PropagationDynamics.StateAt (+ FindStepIndex, guard, lock, slot)",
            i => located[i].Solution.Dynamics.StateAt(located[i].Segment, located[i].T));
        Layer("L7 the polynomial alone",
            i =>
            {
                if (located[i].Inside)
                    RK78ContinuousExtension.Evaluate(located[i].Step, located[i].Dense, located[i].Theta);
            });
        Layer("   read.ToFrame(Frame.ICRF) of an ICRF state (the end of L1)", i => sv[i].ToFrame(Frame.ICRF));
        Layer("   new StateVector(position, velocity, earth, epoch, ICRF)",
            i => new StateVector(Vector3.Zero, Vector3.Zero, earth, located[i].Epoch, Frame.ICRF));
        Layer("   Window of the solution (two Time from the segments)", i => _ = located[i].Solution.Window);
        Layer("   SolutionEvaluationGuard.Enter and Dispose",
            i =>
            {
                using (SolutionEvaluationGuard.Enter("x"))
                {
                }
            });
        Layer("   TimeArgument.SecondsBetween(base, epoch)",
            i => located[i].Solution.TimeArgument.SecondsBetween(located[i].Segment.BaseEpoch, located[i].Epoch));
        Layer("   epoch comparison with the window (as instants)",
            i => _ = located[i].Epoch >= located[i].Segment.BaseEpoch);
    }
#endif

    // The whole chain: the two participants of ConjunctionCovarianceBenchmarks propagated over the day, then one Analyze
    // with the covariance held in RTN, a first call; new spacecraft each round
    private static void Chain(int rounds)
    {
        var epoch = BenchEpoch;
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, epoch,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10),
            new Nrlmsise00Model(SpaceWeather.Nominal));
        var bodies = new CelestialItem[]
            { earth, new CelestialBody(Stars.Sun), new CelestialBody(PlanetsAndMoons.Moon, Frame.ICRF, epoch) };
        var tca = epoch.AddHours(23.0);
        var (protectedOrbit, secondaryOrbit) = Pair(earth, epoch, tca);
        var propagation = new Window(epoch, epoch.AddDays(1.0));
        var window = new Window(epoch.AddHours(22.0), epoch.AddHours(24.0));
        var p = new List<double>();
        var a = new List<double>();
        int naif = -1300;
        for (int r = 0; r < rounds + 2; r++)
        {
            var craft = new[] { NewSpacecraft(naif--, protectedOrbit), NewSpacecraft(naif--, secondaryOrbit) };
            var sw = Stopwatch.StartNew();
            foreach (var c in craft)
            {
                c.Propagate(propagation, new PropagationOptions
                {
                    Integrator = new RK78IntegratorOptions
                    {
                        AbsoluteTolerance = 1e-11,
                        RelativeTolerance = 1e-11
                    },
#if BEE
                    OutputStep = TimeSpan.FromSeconds(60.0),
#endif
                    ThirdBodies = bodies,
                    AtmosphericDrag = true,
                    CovariancePropagation = CovariancePropagationOptions.None
                });
            }

            double tp = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            ConjunctionAssessment.Analyze(craft[0], craft[1], window,
                new ConjunctionAnalysisOptions { CovariancePropagation = CovariancePropagationOptions.None });
            double ta = sw.Elapsed.TotalMilliseconds;
            if (r >= 2)
            {
                p.Add(tp);
                a.Add(ta);
            }
        }

        Console.WriteLine($"chain: propagate the two participants {Median(p):F1} ms, Analyze (first call) {Median(a):F2} ms, " +
                          $"total {Median(p.Zip(a, (x, y) => x + y)):F1} ms");
    }

    // The constants of CovariancePropagationBenchmarks, internal to its assembly
    private static readonly Time BenchEpoch = new(2021, 3, 20, 12, 0, 0, TimeScale.TDB);

    private static Spacecraft NewSpacecraft(int naifId, StateVector start) =>
        new(naifId, "BENCH" + -naifId, 100.0, start, 1000.0, new Clock("bench" + -naifId, 65536), 10.0, 2.2, null, 1.5);

    private static (StateVector Protected, StateVector Secondary) Pair(CelestialBody earth, Time start, Time tca)
    {
        var protectedOrbit = new KeplerianElements(7078137.0, 0.001, 98.2 * Constants.Deg2Rad, 0.4, 1.1, 0.3, earth,
            start, Frame.ICRF).ToStateVector();
        var protectedAtTca = protectedOrbit.ToStateVector(tca);
        var radial = protectedAtTca.Position.Normalize();
        var normal = protectedAtTca.Position.Cross(protectedAtTca.Velocity).Normalize();
        var position = protectedAtTca.Position + radial * 120.0 + normal * 160.0;
        double angle = 70.0 * Constants.Deg2Rad;
        var v = protectedAtTca.Velocity;
        var velocity = v * System.Math.Cos(angle) + radial.Cross(v) * System.Math.Sin(angle) +
                       radial * radial.Dot(v) * (1.0 - System.Math.Cos(angle));
        return (protectedOrbit, new StateVector(position, velocity, earth, tca, Frame.ICRF).ToStateVector(start));
    }
}
