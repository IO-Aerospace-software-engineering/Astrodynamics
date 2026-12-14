// M1: what a read of an RK7(8) solution costs on R2 and R4, by mode and by kind of read, and what a covariance read
// computes: the shortened step of the state, the 13 stage Jacobians of the variational equations, their arithmetic, and
// the extension of the state.

using System.Diagnostics;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.TimeSystem;

namespace Design970;

internal static class Profile
{
    internal static void Run(string name, int rounds)
    {
        var c = Case.Create(name);
        var window = c.Window;
        var step = TimeSpan.FromMinutes(1.0);
        var epochs = window.Sample(step, includeEnd: true).ToArray();
        Console.WriteLine($"# M1 {name}: one day at {c.Tolerance:0e0}, {epochs.Length} reads every 60 s, medians of {rounds} rounds after 2");

        foreach (var mode in new[] { Mode.None, Mode.StateTransitionOnly, Mode.Covariance })
        {
            var propagation = new List<double>();
            var sample = new List<double>();
            var states = new List<double>();
            var phi = new List<double>();
            var covariance = new List<double>();
            int steps = 0;
            for (int r = 0; r < rounds + 2; r++)
            {
                bool keep = r >= 2;
                var (solution, t) = Propagate(c, mode);
                steps = solution.Segments.Sum(s => s.Steps.Count);
                if (keep) propagation.Add(t);
                // Sample, the issue's read, on a fresh solution
                var sw = Stopwatch.StartNew();
                var sampled = solution.Sample(window, step);
                sw.Stop();
                if (keep) sample.Add(sw.Elapsed.TotalMilliseconds);
                GC.KeepAlive(sampled);

                if (mode == Mode.None) continue;

                // Φ at each epoch, on a fresh solution
                (solution, _) = Propagate(c, mode);
                sw.Restart();
                foreach (var epoch in epochs) GC.KeepAlive(solution.GetStateTransitionMatrix(epoch));
                sw.Stop();
                if (keep) phi.Add(sw.Elapsed.TotalMilliseconds);

                if (mode == Mode.Covariance)
                {
                    (solution, _) = Propagate(c, mode);
                    sw.Restart();
                    foreach (var epoch in epochs) GC.KeepAlive(solution.GetCovariance(epoch));
                    sw.Stop();
                    if (keep) covariance.Add(sw.Elapsed.TotalMilliseconds);

                    // The state alone, without P: the extension (InterpolateAt), on a fresh solution
                    (solution, _) = Propagate(c, mode);
                    sw.Restart();
                    foreach (var epoch in epochs) GC.KeepAlive(solution.InterpolateAt(epoch));
                    sw.Stop();
                    if (keep) states.Add(sw.Elapsed.TotalMilliseconds);
                }
            }

            double perRead(List<double> l) => Median(l) * 1000.0 / epochs.Length;
            Console.WriteLine($"{name} {mode,-20} steps {steps,4}  propagate {Median(propagation),8:F2} ms  Sample60s {Median(sample),8:F2} ms ({perRead(sample),7:F1} µs a read)" +
                              (phi.Count > 0 ? $"  Φ {Median(phi),8:F2} ms ({perRead(phi),7:F1} µs)" : "") +
                              (covariance.Count > 0 ? $"  P {Median(covariance),8:F2} ms ({perRead(covariance),7:F1} µs)" : "") +
                              (states.Count > 0 ? $"  state without P {Median(states),7:F2} ms ({perRead(states),6:F1} µs)" : ""));
        }

        Components(c, rounds);
    }

    // The parts of a covariance read, each timed over the reads of the 60 s grid, and the forces one by one
    private static void Components(Case c, int rounds)
    {
        var (solution, _) = Propagate(c, Mode.Covariance);
        var dynamics = solution.Dynamics;
        var reads = new List<(PropagationSegment Segment, int Step, double Tau, double T)>();
        foreach (var epoch in c.Window.Sample(TimeSpan.FromMinutes(1.0)))
        {
            var segment = solution.Segments[0]; // one segment: no maneuver in these cases
            double t = dynamics.TimeArgument.SecondsBetween(segment.BaseEpoch, epoch);
            int k = segment.FindStepIndex(System.Math.Min(t, segment.DurationSeconds));
            var s = segment.Steps[k];
            double tau = t - s.CumulativeTime;
            if (tau > 0.0 && tau < s.StepSizeSeconds) reads.Add((segment, k, tau, t));
        }

        var y = new double[6 * dynamics.ColumnCount];
        var q = new double[dynamics.Covariance != null && dynamics.Options.ProcessNoise != null ? 21 : 0];
        var restart = new List<double>();
        var shortened = new List<double>();
        for (int r = 0; r < rounds + 2; r++)
        {
            var sw = Stopwatch.StartNew();
            foreach (var read in reads) GC.KeepAlive(dynamics.RestartStateAt(read.Segment, read.T));
            sw.Stop();
            if (r >= 2) restart.Add(sw.Elapsed.TotalMilliseconds * 1000.0 / reads.Count);
            sw.Restart();
            foreach (var read in reads) dynamics.ShortenedStep(read.Segment, read.Step, read.Tau, y, q);
            sw.Stop();
            if (r >= 2) shortened.Add(sw.Elapsed.TotalMilliseconds * 1000.0 / reads.Count);
        }

        double f12 = Median(restart);
        double variational = Median(shortened) - f12;
        Console.WriteLine($"{c.Name} parts of a read inside a step ({reads.Count} reads): shortened step of the state (12 F) {f12:F1} µs; " +
                          $"shortened variational step {Median(shortened):F1} µs, of which the 13 stage Jacobians and Y, Q {variational:F1} µs");

        // The forces one by one at the start states of the steps
        var segment0 = solution.Segments[0];
        var context = segment0.Context.Value;
        var sample = segment0.Steps.Where((_, i) => i % System.Math.Max(1, segment0.Steps.Count / 40) == 0).ToArray();
        var states = sample.Select(s => new StateVector(s.StartPosition, s.StartVelocity, solution.Observer,
            segment0.BaseEpoch.AddSeconds(s.CumulativeTime), solution.Frame)).ToArray();
        Span<double> g = stackalloc double[9];
        Span<double> d = stackalloc double[9];
        Span<double> cd = stackalloc double[3];
        Span<double> cr = stackalloc double[3];
        double sumApply = 0.0, sumPartials = 0.0;
        using (Frame.UseOrientationCache(dynamics.OrientationCacheFrame, dynamics.OrientationCache))
        {
            foreach (var force in dynamics.Forces)
            {
                var apply = new List<double>();
                var partials = new List<double>();
                bool parameters = dynamics.ColumnCount > 6;
                for (int r = 0; r < rounds + 2; r++)
                {
                    var sw = Stopwatch.StartNew();
                    for (int rep = 0; rep < 5; rep++)
                        foreach (var state in states) GC.KeepAlive(force.Apply(state, context));
                    sw.Stop();
                    if (r >= 2) apply.Add(sw.Elapsed.TotalMilliseconds * 1000.0 / (5 * states.Length));
                    sw.Restart();
                    for (int rep = 0; rep < 5; rep++)
                        foreach (var state in states)
                        {
                            g.Clear(); d.Clear(); cd.Clear(); cr.Clear();
                            if (parameters) force.AccumulatePartials(state, context, g, d, cd, cr);
                            else force.AccumulateStatePartials(state, context, g, d);
                        }

                    sw.Stop();
                    if (r >= 2) partials.Add(sw.Elapsed.TotalMilliseconds * 1000.0 / (5 * states.Length));
                }

                sumApply += Median(apply);
                sumPartials += Median(partials);
                Console.WriteLine($"{c.Name}   force {Describe(force),-48} acceleration {Median(apply),7:F2} µs  partials {Median(partials),7:F2} µs");
            }
        }

        Console.WriteLine($"{c.Name}   all forces: F {sumApply:F2} µs, J {sumPartials:F2} µs (J/F {sumPartials / sumApply:F2}); " +
                          $"12 F = {12 * sumApply:F1} µs, 13 J = {13 * sumPartials:F1} µs, 19 F = {19 * sumApply:F1} µs, 8 J = {8 * sumPartials:F1} µs");
    }

    private static string Describe(ForceBase force) => force switch
    {
        GravitationalAcceleration gravity => $"{force.GetType().Name} {gravity.CelestialItem.Name}",
        ThirdBodyPerturbation third => $"{force.GetType().Name} {third.PerturbingBody.Name}",
        _ => force.GetType().Name
    };

    internal static (PropagationSolution Solution, double Milliseconds) Propagate(Case c, Mode mode)
    {
        var propagator = c.Propagator(mode);
        var sw = Stopwatch.StartNew();
        var solution = propagator.Propagate();
        sw.Stop();
        return (solution, sw.Elapsed.TotalMilliseconds);
    }

    internal static double Median(List<double> values)
    {
        if (values.Count == 0) return double.NaN;
        var sorted = values.OrderBy(v => v).ToArray();
        int n = sorted.Length;
        return n % 2 == 1 ? sorted[n / 2] : 0.5 * (sorted[n / 2 - 1] + sorted[n / 2]);
    }
}
