// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using IO.Astrodynamics.OrbitalParameters;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// The uncertainty of an open orbit, a flyby for instance, or of one close to a parabola: Gaussian in the position and the
/// velocity at the closest approach, which go along the orbit in universal variables, or straight on without a known gravity.
/// </summary>
/// <remarks>
/// The derivatives are those of R. H. Battin, <i>An Introduction to the Mathematics and Methods of Astrodynamics</i>, revised
/// edition, 1999, section 9.7, to be verified by S. Guillet; the tests compare them with differences of the motion.
/// </remarks>
internal sealed class CartesianUncertainty : OrbitUncertainty
{
    private const int MaximumIterations = 60;

    // Without gravity nothing brings two objects back: the encounter is read over a day
    private const double PeriodWithoutGravity = 86400.0;

    private CartesianUncertainty(double gm, double[] elements, double[] root) : base(gm, elements, root)
    {
    }

    /// <inheritdoc />
    internal override double Period
    {
        get
        {
            double distance = Norm(Elements);
            return GM == 0.0 ? PeriodWithoutGravity : TwoPi * distance * System.Math.Sqrt(distance / GM);
        }
    }

    /// <summary>
    /// The uncertainty of a state given by the square root of its covariance; null for a state not finite, or at a center with
    /// gravity.
    /// </summary>
    internal static CartesianUncertainty Of(double[] position, double[] velocity, double[] stateRoot, double gm)
    {
        double[] elements = [..position, ..velocity];
        return IsState(elements, gm) && Array.TrueForAll(stateRoot, double.IsFinite) ? new CartesianUncertainty(gm, elements, stateRoot) : null;
    }

    private protected override OrbitUncertainty With(double[] root) => new CartesianUncertainty(GM, Elements, root);

    /// <inheritdoc />
    internal override bool IsValid(double[] elements) => IsState(elements, GM);

    private static bool IsState(double[] elements, double gm) => (gm == 0.0 || Norm(elements) > 0.0) && Array.TrueForAll(elements, double.IsFinite);

    private protected override double[] DifferenceTo(double[] position, double[] velocity, double seconds)
    {
        var difference = new double[Dimension];
        Evaluate([..position, ..velocity], -seconds, difference, new double[Dimension * Dimension]);
        for (int i = 0; i < Dimension; i++)
        {
            difference[i] -= Elements[i];
        }

        return difference;
    }

    /// <inheritdoc />
    internal override void Evaluate(double[] elements, double seconds, double[] state, double[] derivatives)
    {
        if (GM == 0.0)
        {
            Array.Clear(derivatives);
            for (int i = 0; i < 3; i++)
            {
                state[i] = elements[i] + seconds * elements[i + 3];
                state[i + 3] = elements[i + 3];
                derivatives[Dimension * i + i] = derivatives[Dimension * (i + 3) + i + 3] = 1.0;
                derivatives[Dimension * i + i + 3] = seconds;
            }

            return;
        }

        ReadOnlySpan<double> r0 = elements.AsSpan(0, 3), v0 = elements.AsSpan(3, 3);
        double root = System.Math.Sqrt(GM), from = Norm(elements);
        double sigma = (r0[0] * v0[0] + r0[1] * v0[1] + r0[2] * v0[2]) / root;
        double alpha = 2.0 / from - (v0[0] * v0[0] + v0[1] * v0[1] + v0[2] * v0[2]) / GM;
        var (u1, u2, u3, u4, u5, chi) = Solve(root * seconds, from, sigma, alpha);

        double to = from + sigma * u1 + (1.0 - alpha * from) * u2;
        double f = 1.0 - u2 / from, g = (from * u1 + sigma * u2) / root;
        double fRate = -root * u1 / (to * from), gRate = 1.0 - u2 / to;
        double c = (3.0 * u5 - chi * u4) / root - seconds * u2;
        for (int i = 0; i < 3; i++)
        {
            state[i] = f * r0[i] + g * v0[i];
            state[i + 3] = fRate * r0[i] + gRate * v0[i];
        }

        double to3 = to * to * to, from3 = from * from * from;
        double radial = state[0] * state[3] + state[1] * state[4] + state[2] * state[5];
        for (int i = 0; i < 3; i++)
        {
            double r = state[i], v = state[i + 3], dv = v - v0[i], dr = r - r0[i];
            double turned = r * radial - v * to * to;
            for (int j = 0; j < 3; j++)
            {
                double unit = i == j ? 1.0 : 0.0, dvJ = state[j + 3] - v0[j];
                derivatives[Dimension * i + j] = to / GM * dv * dvJ + (u2 * r * r0[j] + c * v * r0[j]) / from3 + f * unit;
                derivatives[Dimension * i + j + 3] = u2 / GM * (dr * v0[j] - dv * r0[j]) + c / GM * v * v0[j] + g * unit;
                derivatives[Dimension * (i + 3) + j] = -dv * r0[j] / (from * from) - r * dvJ / (to * to) +
                                                       fRate * (unit - r * state[j] / (to * to) + turned * dvJ / (GM * to)) - GM * c / (to3 * from3) * r * r0[j];
                derivatives[Dimension * (i + 3) + j + 3] = from / GM * dv * dvJ + (u2 * r * r0[j] - c * r * v0[j]) / to3 + gRate * unit;
            }
        }
    }

    // The universal anomaly χ of a time, from r0 U1 + σ0 U2 + U3 = √μ t by Newton's method kept in a bracket, its derivative
    // being the distance, and the universal functions there
    private static (double U1, double U2, double U3, double U4, double U5, double Chi) Solve(double target, double from, double sigma, double alpha)
    {
        double chi = target / from, low = double.NegativeInfinity, high = double.PositiveInfinity;
        for (int i = 0;; i++)
        {
            double z = alpha * chi * chi;
            var (c, s, sineFactor, _) = UniversalKepler.Stumpff(z);
            double u1 = chi * sineFactor, u2 = chi * chi * c, u3 = chi * chi * chi * s;
            double residual = from * u1 + sigma * u2 + u3 - target;
            double distance = from + sigma * u1 + (1.0 - alpha * from) * u2;
            low = residual < 0.0 ? chi : low;
            high = residual > 0.0 ? chi : high;
            double next = chi - residual / distance;
            if (i == MaximumIterations || System.Math.Abs(next - chi) <= 1.0e-15 * System.Math.Abs(chi) || residual == 0.0)
            {
                var (c4, c5) = HigherStumpff(z, c, s);
                double chi4 = chi * chi * chi * chi;
                return (u1, u2, u3, chi4 * c4, chi4 * chi * c5, chi);
            }

            chi = next > low && next < high ? next
                : double.IsFinite(low) && double.IsFinite(high) ? 0.5 * (low + high)
                : 2.0 * chi;
        }
    }

    // (1/2 − C)/z and (1/6 − S)/z, by their series near 0
    private static (double C4, double C5) HigherStumpff(double z, double c, double s)
    {
        if (System.Math.Abs(z) > 1.0)
        {
            return ((0.5 - c) / z, (1.0 / 6.0 - s) / z);
        }

        double c4 = 0.0, c5 = 0.0, term = 1.0 / 24.0;
        for (int k = 0; k < 10; k++)
        {
            c4 += term;
            c5 += term / (2 * k + 5);
            term *= -z / ((2 * k + 5) * (2 * k + 6));
        }

        return (c4, c5);
    }
}
