#if !MAIN
// M5: the bytes a propagation allocates, without and with option (c), and the memory of one extended step.

using IO.Astrodynamics.Propagator.Variational;

namespace Design970;

internal static class Allocation
{
    internal static void Run(string name)
    {
        var c = Case.Create(name);
        foreach (var mode in new[] { Mode.StateTransitionOnly, Mode.Covariance })
        {
            foreach (bool keep in new[] { false, true, false, true })
            {
                var propagator = c.Propagator(mode);
                Switch.Keep(keep);
                long before = GC.GetAllocatedBytesForCurrentThread();
                var solution = propagator.Propagate();
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Switch.Keep(false);
                int steps = solution.Segments.Sum(s => s.Steps.Count);
                // One extension of the variational equations: its object and arrays
                long b0 = GC.GetAllocatedBytesForCurrentThread();
                var segment = solution.Segments[0];
                var step = segment.Steps[1];
                solution.Dynamics.Evaluate(segment, step.CumulativeTime + 0.5 * step.StepSizeSeconds,
                    new double[6 * solution.Dynamics.ColumnCount], new double[solution.Dynamics.CarriedCovarianceLength]);
                long first = GC.GetAllocatedBytesForCurrentThread() - b0;
                Console.WriteLine($"{name} {mode,-20} keep {keep,-5} steps {steps} propagation allocated {allocated / 1024.0,8:F1} KB " +
                                  $"({allocated / (double)steps,6:F0} B a step), kept Jacobians {Switch.KeptBytes(solution) / 1024.0:F1} KB; " +
                                  $"the first read of a step allocated {first} B");
            }
        }
    }
}
#endif
