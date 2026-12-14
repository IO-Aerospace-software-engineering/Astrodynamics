// M4: what must not move, as hashes to compare between a build of main and the prototype: the steps of the run and
// their stored Y and Q, the states of the reads (the state extension), the variational values at step ends, and, with
// the extension off, the variational values inside steps (the shortened step of 12.0.0).

using System.Security.Cryptography;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;

namespace Design970;

internal static class Fingerprint
{
    internal static void Run(string name, bool noise)
    {
        var c = Case.Create(name);
        foreach (var mode in noise ? new[] { Mode.Covariance } : new[] { Mode.StateTransitionOnly, Mode.Covariance })
        {
            var solution = c.Propagator(mode, noise ? new RtnProcessNoise(1e-9, 1e-9, 1e-9) : null).Propagate();
            var segment = solution.Segments[0];
            var data = segment.Variational;
            var run = new List<double>();
            for (int k = 0; k < segment.Steps.Count; k++)
            {
                var s = segment.Steps[k];
                run.AddRange(new[] { s.CumulativeTime, s.StepSizeSeconds, s.EndPosition.X, s.EndPosition.Y, s.EndPosition.Z,
                    s.EndVelocity.X, s.EndVelocity.Y, s.EndVelocity.Z, s.StartAcceleration.X, s.StartAcceleration.Y,
                    s.StartAcceleration.Z });
                run.AddRange(data.StepEndY(k).ToArray());
                run.AddRange(data.StepEndQ(k).ToArray());
            }

            // The states of the 60 s grid; the variational values at the step ends and, extension off, inside the steps
            var states = new List<double>();
            var boundaries = new List<double>();
            var inside = new List<double>();
            var y = new double[6 * solution.Dynamics.ColumnCount];
            var q = new double[solution.Dynamics.CarriedCovarianceLength];
            foreach (var epoch in c.Window.Sample(TimeSpan.FromMinutes(1.0), includeEnd: true))
            {
                var (p, v) = solution.InterpolateAt(epoch);
                states.AddRange(new[] { p.X, p.Y, p.Z, v.X, v.Y, v.Z });
            }

            for (int k = 0; k < segment.Steps.Count; k++)
            {
                var s = segment.Steps[k];
                solution.Dynamics.Evaluate(segment, s.CumulativeTime + s.StepSizeSeconds, y, q);
                boundaries.AddRange(y);
                boundaries.AddRange(q);
            }

            Switch.Extend(false);
            foreach (var epoch in c.Window.Sample(TimeSpan.FromMinutes(7.0), includeEnd: true))
            {
                solution.EvaluateVariational(epoch, y, q);
                inside.AddRange(y);
                inside.AddRange(q);
                if (mode == Mode.Covariance)
                {
                    var p = solution.GetCovariance(epoch);
                    for (int i = 0; i < 6; i++)
                    for (int j = 0; j < 6; j++)
                        inside.Add(p[i, j]);
                }
            }

            Switch.Extend(true);
            Console.WriteLine($"{name}{(noise ? "+Q" : "")} {mode,-20} run {Hash(run)} states {Hash(states)} step ends {Hash(boundaries)} shortened inside {Hash(inside)}");
        }
    }

    private static string Hash(List<double> values)
    {
        var bytes = new byte[values.Count * 8];
        Buffer.BlockCopy(values.ToArray(), 0, bytes, 0, bytes.Length);
        return Convert.ToHexString(SHA256.HashData(bytes))[..16];
    }
}
