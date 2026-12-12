// Design probe of #961, removed before the merge.

using System;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Performance;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;

namespace Design961;

/// <summary>
/// The cost of the modes in one process, interleaved round by round so that the state of the machine and of the JIT is
/// the same for each: a 24 h propagation, then reads every 60 s over it on the same solution (every step read about
/// once to four times), each median of the rounds after the warm-up rounds.
/// </summary>
internal static class Compare
{
    internal static void Run()
    {
        var modes = new[] { DenseOutputMode.Off, DenseOutputMode.Lazy, DenseOutputMode.Eager };
        foreach (var tolerance in new[] { 1e-9, 1e-11 })
        foreach (var name in new[] { "LEO", "LEO drag+SRP", "GEO", "HEO e=0.74" })
        {
            const int warmups = 3, rounds = 9;
            var propagate = modes.ToDictionary(m => m, _ => new double[rounds]);
            var reads = modes.ToDictionary(m => m, _ => new double[rounds]);
            var evaluations = modes.ToDictionary(m => m, _ => 0L);
            int steps = 0, readCount = 0;
            for (int r = 0; r < warmups + rounds; r++)
            {
                foreach (var mode in modes)
                {
                    RK78ContinuousExtension.Mode = mode;
                    var sc = Cases.Build(name, out var earth, out var drag, out var srp);
                    var window = new Window(Cases.Epoch, TimeSpan.FromHours(24.0));
                    long e0 = RK78ContinuousExtension.Evaluations;
                    var sw = Stopwatch.StartNew();
                    var solution = sc.Propagate(window, Cases.Options(tolerance, earth, drag, srp));
                    double tp = sw.Elapsed.TotalMilliseconds;
                    var epochs = window.Sample(TimeSpan.FromSeconds(60.0)).ToArray();
                    sw.Restart();
                    foreach (var e in epochs) solution.GetStateVector(e);
                    double tr = sw.Elapsed.TotalMilliseconds;
                    if (r >= warmups)
                    {
                        propagate[mode][r - warmups] = tp;
                        reads[mode][r - warmups] = tr;
                        evaluations[mode] = RK78ContinuousExtension.Evaluations - e0;
                    }

                    steps = solution.Segments.Sum(s => s.Steps.Count);
                    readCount = epochs.Length;
                }
            }

            RK78ContinuousExtension.Mode = DenseOutputMode.Off;
            Console.WriteLine($"## {name}, {tolerance:E0}: {steps} steps, {readCount} reads every 60 s");
            foreach (var mode in modes)
            {
                double p = Cost.Median(propagate[mode]), q = Cost.Median(reads[mode]);
                Console.WriteLine($"  {mode,-6} propagate {p,8:F2} ms ({p / Cost.Median(propagate[DenseOutputMode.Off]),5:F2}) " +
                                  $"| reads {q,8:F2} ms ({q / Cost.Median(reads[DenseOutputMode.Off]),5:F3}) " +
                                  $"| propagate + reads {p + q,8:F2} ms ({(p + q) / (Cost.Median(propagate[DenseOutputMode.Off]) + Cost.Median(reads[DenseOutputMode.Off])),5:F2}) " +
                                  $"| extension evaluations {evaluations[mode]}");
            }
        }
    }

    /// <summary>
    /// The conjunction benchmarks with the modes interleaved, the extensions of the two propagations of the setup
    /// cleared before each call: the cost of a first call, where the benchmark's later iterations read the extensions
    /// the first one computed.
    /// </summary>
    internal static void Conjunction()
    {
        var b = new ConjunctionCovarianceBenchmarks();
        b.GlobalSetup();
        var solutions = new List<PropagationSolution>();
        foreach (var f in typeof(ConjunctionCovarianceBenchmarks).GetFields(BindingFlags.NonPublic | BindingFlags.Instance))
        {
            if (f.GetValue(b) is PropagationSolution s) solutions.Add(s);
            if (f.GetValue(b) is Spacecraft c && c.LastPropagation is { } l) solutions.Add(l);
        }

        void Clear()
        {
            foreach (var s in solutions)
            foreach (var segment in s.Segments)
                segment.Dense = null;
        }

        void Materialize()
        {
            foreach (var s in solutions)
            {
                if (s.Dynamics == null) continue;
                lock (s.Dynamics.SyncRoot)
                    foreach (var segment in s.Segments)
                        for (int k = 0; k < segment.Steps.Count; k++)
                            if (segment.Steps[k].StepSizeSeconds > 0) s.Dynamics.DenseStep(segment, k);
            }
        }

        var modes = new[] { DenseOutputMode.Off, DenseOutputMode.Lazy, DenseOutputMode.Eager };
        var cases = new (string Name, Action Run, int Rounds)[]
        {
            ("Analyze, covariance held in RTN", () => b.HeldInRtn(), 7),
            ("Analyze, covariance propagated to TCA", () => b.Propagated(), 7),
            ("AnalyzeAll, covariance propagated to TCA", () => b.AnalyzeAll(), 7),
            ("Analyze on the two propagations", () => b.PropagatedOnTrajectories(), 7),
            ("AnalyzeAll on the two propagations", () => b.AnalyzeAllOnTrajectories(), 7),
            ("Analyze, non-linearity index", () => b.WithNonlinearityIndex(), 3),
            ("EvaluateAvoidance, options propagated with the covariance", () => b.Avoidance(), 3)
        };
        // The setup propagated in Off mode: in Eager mode the extensions of every step are computed before the call, so
        // the eager figures are those of the reads alone, their computation in the run excluded (Compare.Run measures it)
        foreach (var (name, run, rounds) in cases)
        {
            var times = modes.ToDictionary(m => m, _ => new double[rounds]);
            for (int r = 0; r < rounds + 1; r++)
            foreach (var mode in modes)
            {
                RK78ContinuousExtension.Mode = mode;
                Clear();
                if (mode == DenseOutputMode.Eager) Materialize();
                var sw = Stopwatch.StartNew();
                run();
                if (r > 0) times[mode][r - 1] = sw.Elapsed.TotalMilliseconds;
            }

            RK78ContinuousExtension.Mode = DenseOutputMode.Off;
            Console.WriteLine($"{name,-60} " + string.Join(" | ", modes.Select(m => $"{m} {Cost.Median(times[m]),9:F2} ms")));
        }
    }
}
