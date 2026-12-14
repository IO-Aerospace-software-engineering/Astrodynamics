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

            // The variants: 12.0.0 (the shortened step), (a) the extension computed from the stage states again, (c) the
            // extension from the stage Jacobians the run kept
            string[] variants = { "12.0.0", "(a)", "(c)" };
            var propagate = variants.ToDictionary(v => v, _ => new List<double>());
            var keptBytes = 0L;
            foreach (var (loadName, read) in loads)
            {
                var times = variants.ToDictionary(v => v, _ => new List<double>());
                var jacobians = new Dictionary<string, long>();
                var bytes = new Dictionary<string, long>();
                var results = new Dictionary<string, string>();
                for (int r = 0; r < rounds + 2; r++)
                {
                    foreach (var variant in variants)
                    {
                        Switch.Extend(variant != "12.0.0");
                        Switch.Keep(variant == "(c)");
                        var (solution, tp) = Profile.Propagate(c, mode);
                        Switch.Keep(false);
                        if (r >= 2) propagate[variant].Add(tp);
                        if (variant == "(c)") keptBytes = Switch.KeptBytes(solution);
                        long j0 = solution.Dynamics.StageJacobianEvaluations;
                        long b0 = GC.GetAllocatedBytesForCurrentThread();
                        var sw = Stopwatch.StartNew();
                        var value = read(solution);
                        sw.Stop();
                        bytes[variant] = GC.GetAllocatedBytesForCurrentThread() - b0;
                        jacobians[variant] = solution.Dynamics.StageJacobianEvaluations - j0;
                        if (r >= 2) times[variant].Add(sw.Elapsed.TotalMilliseconds);
                        if (r == 0) results[variant] = Digest(value);
                    }
                }

                Switch.Extend(true);
                double off = Profile.Median(times["12.0.0"]);
                Console.WriteLine($"{name} {mode,-20} {loadName,-15} 12.0.0 {off,8:F2} ms | (a) {Profile.Median(times["(a)"]),8:F2} ms ({Profile.Median(times["(a)"]) / off,5:F3}) | " +
                                  $"(c) {Profile.Median(times["(c)"]),8:F2} ms ({Profile.Median(times["(c)"]) / off,5:F3}) | Jacobians {jacobians["12.0.0"]} / {jacobians["(a)"]} / {jacobians["(c)"]} | " +
                                  $"allocated {bytes["12.0.0"] / 1024.0:F0} / {bytes["(a)"] / 1024.0:F0} / {bytes["(c)"] / 1024.0:F0} KB | (a) = (c) bit for bit: {results["(a)"] == results["(c)"]}");
            }

            Console.WriteLine($"{name} {mode,-20} propagation 12.0.0 {Profile.Median(propagate["12.0.0"]):F2} ms, (a) {Profile.Median(propagate["(a)"]):F2} ms, " +
                              $"(c) {Profile.Median(propagate["(c)"]):F2} ms, the stage Jacobians kept by (c) {keptBytes / 1024.0:F1} KB");
        }
    }

    // A hash of what a load read: the states and covariances of Sample, or the matrices of the epochs
    private static string Digest(object value)
    {
        var doubles = new List<double>();
        switch (value)
        {
            case IReadOnlyList<IO.Astrodynamics.OrbitalParameters.StateVector> states:
                foreach (var s in states)
                {
                    doubles.AddRange(new[] { s.Position.X, s.Position.Y, s.Position.Z, s.Velocity.X, s.Velocity.Y, s.Velocity.Z });
                    if (s.Covariance is { } p)
                        for (int i = 0; i < 6; i++)
                        for (int j = 0; j < 6; j++)
                            doubles.Add(p[i, j]);
                }

                break;
            case List<IO.Astrodynamics.Math.Matrix> matrices:
                foreach (var m in matrices)
                    for (int i = 0; i < m.Rows; i++)
                    for (int j = 0; j < m.Columns; j++)
                        doubles.Add(m[i, j]);
                break;
        }

        var bytes = new byte[doubles.Count * 8];
        Buffer.BlockCopy(doubles.ToArray(), 0, bytes, 0, bytes.Length);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
    }

    private static List<IO.Astrodynamics.Math.Matrix> Each(Window window, TimeSpan step, Func<Time, IO.Astrodynamics.Math.Matrix> read)
    {
        var matrices = new List<IO.Astrodynamics.Math.Matrix>();
        foreach (var epoch in window.Sample(step, includeEnd: true))
        {
            matrices.Add(read(epoch));
        }

        return matrices;
    }
}
#endif
