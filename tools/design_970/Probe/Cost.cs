#if !MAIN
// M3: the cost of the reads with the extension of the variational equations (on) and with the shortened step of 12.0.0
// (off), interleaved round by round in one process, on fresh solutions; the stage Jacobians, the steps extended and the
// bytes allocated by the reads.

using System.Diagnostics;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.TimeSystem;

namespace Design970;

internal static class Cost
{
    internal static void Run(string name, int rounds)
    {
        var c = Case.Create(name);
        var window = c.Window;
        Console.WriteLine($"# M3 {name}: one day at {c.Tolerance:0e0}, medians of {rounds} rounds after 2, off and on interleaved");
        foreach (var mode in new[] { Mode.StateTransitionOnly, Mode.Covariance })
        {
            var loads = new List<(string Name, Func<PropagationSolution, object> Read)>
            {
                ("Sample 60 s", s => s.Sample(window, TimeSpan.FromMinutes(1.0))),
                ("Sample 3600 s", s => s.Sample(window, TimeSpan.FromHours(1.0))),
                ("Φ every 60 s", s => Each(window, TimeSpan.FromMinutes(1.0), e => s.GetStateTransitionMatrix(e))),
                ("Φ every 3600 s", s => Each(window, TimeSpan.FromHours(1.0), e => s.GetStateTransitionMatrix(e))),
            };
            if (mode == Mode.Covariance)
            {
                loads.Add(("P every 60 s", s => Each(window, TimeSpan.FromMinutes(1.0), e => s.GetCovariance(e))));
                loads.Add(("P every 600 s", s => Each(window, TimeSpan.FromMinutes(10.0), e => s.GetCovariance(e))));
            }

            var propagate = new Dictionary<bool, List<double>> { [false] = new(), [true] = new() };
            foreach (var (loadName, read) in loads)
            {
                var times = new Dictionary<bool, List<double>> { [false] = new(), [true] = new() };
                var jacobians = new Dictionary<bool, long>();
                var bytes = new Dictionary<bool, long>();
                int extended = 0, steps = 0;
                for (int r = 0; r < rounds + 2; r++)
                {
                    foreach (bool on in new[] { false, true })
                    {
                        Switch.Extend(on);
                        var (solution, tp) = Profile.Propagate(c, mode);
                        if (r >= 2) propagate[on].Add(tp);
                        long j0 = solution.Dynamics.StageJacobianEvaluations;
                        long b0 = GC.GetAllocatedBytesForCurrentThread();
                        var sw = Stopwatch.StartNew();
                        GC.KeepAlive(read(solution));
                        sw.Stop();
                        bytes[on] = GC.GetAllocatedBytesForCurrentThread() - b0;
                        jacobians[on] = solution.Dynamics.StageJacobianEvaluations - j0;
                        if (r >= 2) times[on].Add(sw.Elapsed.TotalMilliseconds);
                        var segment = solution.Segments[0];
                        steps = segment.Steps.Count;
                        if (on)
                            extended = Enumerable.Range(0, steps).Count(k => segment.Variational.ExtensionAt(k) != null);
                    }
                }

                Switch.Extend(true);
                double off = Profile.Median(times[false]), on2 = Profile.Median(times[true]);
                Console.WriteLine($"{name} {mode,-20} {loadName,-15} off {off,9:F2} ms  on {on2,9:F2} ms  on/off {on2 / off,5:F3}  " +
                                  $"Jacobians {jacobians[false],6} → {jacobians[true],6}  steps extended {extended}/{steps}  " +
                                  $"allocated {bytes[false] / 1024.0,8:F1} → {bytes[true] / 1024.0,8:F1} KB");
            }

            Console.WriteLine($"{name} {mode,-20} propagation off {Profile.Median(propagate[false]):F2} ms, on {Profile.Median(propagate[true]):F2} ms");
        }
    }

    private static int Each(Window window, TimeSpan step, Func<Time, object> read)
    {
        int count = 0;
        foreach (var epoch in window.Sample(step, includeEnd: true))
        {
            GC.KeepAlive(read(epoch));
            count++;
        }

        return count;
    }
}
#endif
