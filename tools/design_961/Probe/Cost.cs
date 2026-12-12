// Design probe of #961, removed before the merge.

using System;
using System.Diagnostics;
using System.Linq;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;

namespace Design961;

internal static class Cost
{
    // The end state, the number of steps and the force evaluations of the extensions of each case, to compare the
    // modes bit for bit
    internal static void Bits()
    {
        foreach (var tolerance in new[] { 1e-9, 1e-11 })
        foreach (var name in Cases.Names)
        {
            long before = RK78ContinuousExtension.Evaluations;
            var (_, solution, window) = Cases.Propagate(name, tolerance);
            int steps = solution.Segments.Sum(s => s.Steps.Count);
            var last = solution.Segments[^1].Steps[^1];
            Console.WriteLine($"{name,-14} {tolerance:E0} steps {steps,6} extension evaluations " +
                              $"{RK78ContinuousExtension.Evaluations - before,7} end " +
                              $"{BitConverter.DoubleToInt64Bits(last.EndPosition.X):X16} " +
                              $"{BitConverter.DoubleToInt64Bits(last.EndPosition.Y):X16} " +
                              $"{BitConverter.DoubleToInt64Bits(last.EndVelocity.Z):X16} " +
                              $"hash {Hash(solution):X16}");
        }
    }

    private static long Hash(PropagationSolution solution)
    {
        long h = 17;
        foreach (var segment in solution.Segments)
        foreach (var step in segment.Steps)
        {
            h = h * 31 + BitConverter.DoubleToInt64Bits(step.EndPosition.X);
            h = h * 31 + BitConverter.DoubleToInt64Bits(step.EndVelocity.Y);
            h = h * 31 + BitConverter.DoubleToInt64Bits(step.StartAcceleration.Z);
        }

        return h;
    }

    internal static void Run()
    {
        foreach (var tolerance in new[] { 1e-9, 1e-11 })
        foreach (var name in new[] { "LEO", "LEO drag+SRP", "GEO", "HEO e=0.74" })
        {
            // Propagation, median of 5 after 2 warm-ups
            var times = new double[7];
            PropagationSolution solution = null;
            Window window = default;
            for (int i = 0; i < 7; i++)
            {
                var sc = Cases.Build(name, out var earth, out var drag, out var srp);
                window = new Window(Cases.Epoch, TimeSpan.FromHours(24.0));
                var sw = Stopwatch.StartNew();
                solution = sc.Propagate(window, Cases.Options(tolerance, earth, drag, srp));
                times[i] = sw.Elapsed.TotalMilliseconds;
            }

            double propagate = Median(times.Skip(2).ToArray());
            int steps = solution.Segments.Sum(s => s.Steps.Count);

            // Reads: one per step at mid-step on a fresh solution (the first read of each step), then the same reads
            // again (every later read)
            var epochs = solution.Segments.SelectMany(s => s.Steps.Where(x => x.StepSizeSeconds > 0).Select(x =>
                    solution.TimeArgument.EpochAt(s.BaseEpoch, x.CumulativeTime + 0.5 * x.StepSizeSeconds)))
                .ToArray();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            var sw2 = Stopwatch.StartNew();
            foreach (var e in epochs) solution.GetStateVector(e);
            double first = sw2.Elapsed.TotalMilliseconds * 1000.0 / epochs.Length;
            long firstBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            var reads = new double[5];
            for (int r = 0; r < 5; r++)
            {
                sw2.Restart();
                foreach (var e in epochs) solution.GetStateVector(e);
                reads[r] = sw2.Elapsed.TotalMilliseconds * 1000.0 / epochs.Length;
            }

            Console.WriteLine($"{name,-14} {tolerance:E0} steps {steps,6} propagate {propagate,8:F1} ms | read: first " +
                              $"in its step {first,7:F2} µs, later {Median(reads),7:F2} µs | allocated by the first reads " +
                              $"{(double)firstBytes / epochs.Length,6:F0} B per step");
        }
    }

    internal static double Median(double[] values)
    {
        var sorted = values.OrderBy(x => x).ToArray();
        return sorted[sorted.Length / 2];
    }
}
