#if !MAIN
// M2: the error of the variational values read inside a step, Y = [Φ | Ψ] and Q, by the extension (D) and by the
// shortened step of 12.0.0 (S), against the same dynamics from the start of the step in 32 RK7(8) sub-steps (R), with
// the error of the step's own end, |Y₁ − R(h)|, as the yardstick (the method of M2 of #964).
//
// Two measures, both of the 1-σ perturbations of the benchmark (100 m, 0.1 m/s on each axis, 0.1 on the coefficient):
// - the position error of the propagated 1-σ perturbations, max over the columns c of |ΔY[0..2, c]| σ_c, in metres;
// - the error of P = Y diag(σ²) Yᵀ + Q relative to its scale, max over i, j of |ΔP_ij| / √(P_ii P_jj).

using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Math;

namespace Design970;

internal static class Accuracy
{
    private static readonly double[] Thetas = { 0.05, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 0.95 };

    internal static void Run(string name, double tolerance, bool noise, int subSteps)
    {
        var c = Case.Create(name, tolerance);
        var propagator = c.Propagator(Mode.Covariance, noise ? new RtnProcessNoise(1e-9, 1e-9, 1e-9) : null);
        var solution = propagator.Propagate();
        var dynamics = solution.Dynamics;
        var segment = solution.Segments[0];
        var data = segment.Variational;
        int n = dynamics.ColumnCount;
        int yLength = 6 * n;
        int qLength = data.CovarianceLength;
        var sigma = new double[n];
        for (int i = 0; i < 3; i++)
        {
            sigma[i] = 100.0;
            sigma[i + 3] = 0.1;
        }

        for (int i = 6; i < n; i++) sigma[i] = 0.1;

        var yD = new double[yLength];
        var yS = new double[yLength];
        var qD = new double[dynamics.CarriedCovarianceLength];
        var qS = new double[dynamics.CarriedCovarianceLength];
        var yR = new double[yLength];
        var qR = new double[qLength];
        var yR2 = new double[yLength];
        var qR2 = new double[qLength];

        double endY = 0, endP = 0, dY = 0, dP = 0, sY = 0, sP = 0, dsY = 0, floorY = 0, joinY = 0;
        double sumD = 0, sumS = 0;
        int count = 0, steps = segment.Steps.Count, recomputedMismatch = 0;
        var reference = new Reference(dynamics, segment, solution);
        for (int k = 0; k < steps; k++)
        {
            var step = segment.Steps[k];
            var y0 = k == 0 ? Identity(n) : data.StepEndY(k - 1).ToArray();
            var q0 = k == 0 ? new double[qLength] : data.StepEndQ(k - 1).ToArray();

            // The step's own end against R(h)
            reference.Run(k, y0, q0, step.StepSizeSeconds, subSteps, yR, qR);
            endY = System.Math.Max(endY, PositionError(data.StepEndY(k), yR, sigma, n));
            endP = System.Math.Max(endP, CovarianceError(data.StepEndY(k), data.StepEndQ(k), yR, qR, sigma, n));

            foreach (double theta in Thetas)
            {
                double tau = theta * step.StepSizeSeconds;
                double t = step.CumulativeTime + tau;
                Switch.Extend(true);
                dynamics.Evaluate(segment, t, yD, Cumulative(qD, dynamics));
                Switch.Extend(false);
                dynamics.Evaluate(segment, t, yS, Cumulative(qS, dynamics));
                Switch.Extend(true);
                reference.Run(k, y0, q0, tau, subSteps, yR, qR);
                if (k % 10 == 0 && theta == 0.5)
                {
                    reference.Run(k, y0, q0, tau, 2 * subSteps, yR2, qR2);
                    floorY = System.Math.Max(floorY, PositionError(yR2, yR, sigma, n));
                }

                double eD = PositionError(yD, yR, sigma, n);
                double eS = PositionError(yS, yR, sigma, n);
                dY = System.Math.Max(dY, eD);
                sY = System.Math.Max(sY, eS);
                sumD += eD * eD;
                sumS += eS * eS;
                count++;
                dsY = System.Math.Max(dsY, PositionError(yD, yS, sigma, n));
                dP = System.Math.Max(dP, CovarianceError(yD, qD, yR, qR, sigma, n));
                sP = System.Math.Max(sP, CovarianceError(yS, qS, yR, qR, sigma, n));
            }

            // The join with the next step: the polynomial at θ = 1 against the stored end (a read there returns the stored
            // end), computed by the reads above
            var extension = data.ExtensionAt(k);
            extension.EvaluateY(1.0, y0, data.StepEndY(k), yD);
            joinY = System.Math.Max(joinY, PositionError(yD, data.StepEndY(k), sigma, n));
        }

        Console.WriteLine($"{name}{(noise ? "+Q" : "")} {tolerance:0e0} steps {steps,4} (mean h {segment.DurationSeconds / steps,6:F0} s) | " +
                          $"1-σ position error, m: end of step {endY:E2}, D {dY:E2} (rms {System.Math.Sqrt(sumD / count):E1}), S {sY:E2} (rms {System.Math.Sqrt(sumS / count):E1}), |D−S| {dsY:E2}, reference floor {floorY:E1}, join {joinY:E1} | " +
                          $"P relative: end {endP:E2}, D {dP:E2}, S {sP:E2}");
    }

    private static Span<double> Cumulative(double[] q, PropagationDynamics dynamics) =>
        dynamics.CarriedCovarianceLength == 0 ? Span<double>.Empty : q.AsSpan();

    private static double[] Identity(int n)
    {
        var y = new double[6 * n];
        for (int i = 0; i < 6; i++) y[i * n + i] = 1.0;
        return y;
    }

    private static double PositionError(ReadOnlySpan<double> a, ReadOnlySpan<double> b, double[] sigma, int n)
    {
        double worst = 0.0;
        for (int c = 0; c < n; c++)
        {
            double sum = 0.0;
            for (int i = 0; i < 3; i++)
            {
                double d = (a[i * n + c] - b[i * n + c]) * sigma[c];
                sum += d * d;
            }

            worst = System.Math.Max(worst, System.Math.Sqrt(sum));
        }

        return worst;
    }

    private static double[] Covariance(ReadOnlySpan<double> y, ReadOnlySpan<double> q, double[] sigma, int n)
    {
        var p = new double[36];
        for (int i = 0; i < 6; i++)
        for (int j = 0; j < 6; j++)
        {
            double sum = 0.0;
            for (int c = 0; c < n; c++) sum += y[i * n + c] * sigma[c] * sigma[c] * y[j * n + c];
            if (q.Length > 0) sum += q[VariationalEquations.CovarianceIndex(System.Math.Min(i, j), System.Math.Max(i, j))];
            p[6 * i + j] = sum;
        }

        return p;
    }

    private static double CovarianceError(ReadOnlySpan<double> ya, ReadOnlySpan<double> qa, ReadOnlySpan<double> yb,
        ReadOnlySpan<double> qb, double[] sigma, int n)
    {
        var a = Covariance(ya, qa, sigma, n);
        var b = Covariance(yb, qb, sigma, n);
        double worst = 0.0;
        for (int i = 0; i < 6; i++)
        for (int j = 0; j < 6; j++)
            worst = System.Math.Max(worst, System.Math.Abs(a[6 * i + j] - b[6 * i + j]) / System.Math.Sqrt(b[7 * i] * b[7 * j]));
        return worst;
    }

    // The same dynamics from the start of step k, in sub-steps of RK7(8) with the variational equations
    private sealed class Reference
    {
        private readonly PropagationDynamics _dynamics;
        private readonly PropagationSegment _segment;
        private readonly RK78Stepper _stepper;
        private readonly VariationalEquations _equations;

        internal Reference(PropagationDynamics dynamics, PropagationSegment segment, PropagationSolution solution)
        {
            _dynamics = dynamics;
            _segment = segment;
            _stepper = new RK78Stepper(dynamics.Forces) { Context = segment.Context, TimeArgument = dynamics.TimeArgument };
            _stepper.Reset(solution.Observer, solution.Frame, segment.BaseEpoch);
            _equations = new VariationalEquations(dynamics.Options);
        }

        internal void Run(int k, double[] y0, double[] q0, double tau, int subSteps, double[] y, double[] q)
        {
            var step = _segment.Steps[k];
            var position = step.StartPosition;
            var velocity = step.StartVelocity;
            var yCurrent = (double[])y0.Clone();
            var qCurrent = (double[])q0.Clone();
            var yNext = new double[y0.Length];
            var qNext = new double[q0.Length];
            double h = tau / subSteps;
            using (Frame.UseOrientationCache(_dynamics.OrientationCacheFrame, _dynamics.OrientationCache))
            {
                for (int i = 0; i < subSteps; i++)
                {
                    _stepper.Step(position, velocity, _segment.BaseEpoch, step.CumulativeTime + i * h, h,
                        out var p1, out var v1, out _, out _);
                    _equations.Step(_stepper.StageStates, _dynamics.Forces, _segment.Context.Value, h, yCurrent,
                        qCurrent, yNext, qNext);
                    position = p1;
                    velocity = v1;
                    (yCurrent, yNext) = (yNext, yCurrent);
                    (qCurrent, qNext) = (qNext, qCurrent);
                }
            }

            yCurrent.CopyTo(y, 0);
            qCurrent.CopyTo(q, 0);
        }
    }
}
#endif
