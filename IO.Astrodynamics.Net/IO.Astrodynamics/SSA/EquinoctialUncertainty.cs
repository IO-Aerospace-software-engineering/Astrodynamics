// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using MathNet.Numerics.LinearAlgebra;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// The uncertainty of a closed orbit in equinoctial elements, where it stays Gaussian along the orbit while that of the
/// positions bends with it (D. T. Hall, 2021).
/// </summary>
/// <remarks>
/// The six elements are the mean motion n, k = e cos(ω + IΩ), h = e sin(ω + IΩ), q = tan^I(i/2) cos Ω, p = tan^I(i/2) sin Ω
/// and the mean longitude. I = −1 for an inclination above 135° only, so that no orbit is singular: a polar or a
/// sun-synchronous one keeps the elements of NASA's programs, which give the same probability to a few parts in 1e5.
/// </remarks>
internal sealed class EquinoctialUncertainty : OrbitUncertainty
{
    // An orbit this close to a parabola has no mean longitude worth the name
    private const double LargestSquaredEccentricity = 0.98;

    // The direct elements are singular at 180°, the retrograde ones at 0°
    private const double CosineOfTheChange = -0.70710678118654752;

    private readonly int _sense;

    private EquinoctialUncertainty(double gm, int sense, double[] elements, double[] root, double[] common) : base(gm, elements, root, common)
    {
        _sense = sense;
    }

    /// <inheritdoc />
    internal override double Period => TwoPi / Elements[0];

    /// <summary>
    /// The uncertainty of a state given by the square root of its covariance; null when its orbit is not closed.
    /// </summary>
    internal static EquinoctialUncertainty Of(double[] position, double[] velocity, double[] stateRoot, double gm, double[] common = null)
    {
        if (!(gm > 0.0))
        {
            return null;
        }

        double[] momentum =
        [
            position[1] * velocity[2] - position[2] * velocity[1], position[2] * velocity[0] - position[0] * velocity[2],
            position[0] * velocity[1] - position[1] * velocity[0]
        ];
        int sense = momentum[2] >= CosineOfTheChange * Norm(momentum) ? 1 : -1;
        var elements = ToElements(position, velocity, gm, sense);
        if (!IsClosed(elements))
        {
            return null;
        }

        var orbit = new EquinoctialUncertainty(gm, sense, elements, new double[Dimension * Dimension], common is null ? null : new double[Dimension]);
        var derivatives = new double[Dimension * Dimension];
        orbit.Evaluate(elements, 0.0, new double[Dimension], derivatives);
        return orbit.SetRoot(derivatives, stateRoot, common) ? orbit : null;
    }

    private protected override OrbitUncertainty With(double[] root, double[] common = null) =>
        new EquinoctialUncertainty(GM, _sense, Elements, root, common);

    /// <inheritdoc />
    internal override bool IsValid(double[] elements) => IsClosed(elements);

    private static bool IsClosed(double[] elements) =>
        elements[0] > 0.0 && elements[1] * elements[1] + elements[2] * elements[2] < LargestSquaredEccentricity &&
        double.IsFinite(elements[3] + elements[4] + elements[5]);

    private protected override double[] DifferenceTo(double[] position, double[] velocity, double seconds)
    {
        var difference = ToElements(position, velocity, GM, _sense);
        if (!IsClosed(difference))
        {
            return null;
        }

        for (int i = 0; i < Dimension; i++)
        {
            difference[i] -= Elements[i];
        }

        // The mean longitudes at the date, then both brought back to the closest approach
        double turn = System.Math.IEEERemainder(difference[5] - System.Math.IEEERemainder(Elements[0] * seconds, TwoPi), TwoPi);
        difference[5] = turn - difference[0] * seconds;
        return difference;
    }

    /// <inheritdoc />
    internal override void Evaluate(double[] elements, double seconds, double[] state, double[] derivatives)
    {
        double n = elements[0], k = elements[1], h = elements[2], q = elements[3], p = elements[4];
        double longitude = System.Math.IEEERemainder(elements[5] + System.Math.IEEERemainder(n * seconds, TwoPi), TwoPi);
        var (sin, cos) = EccentricLongitude(longitude, k, h);

        double eta = System.Math.Sqrt(1.0 - h * h - k * k);
        double b = 1.0 / (1.0 + eta), bH = b * b * h / eta, bK = b * b * k / eta;
        double alpha = 1.0 - h * h * b, beta = h * k * b, gamma = 1.0 - k * k * b;
        double alphaH = -2.0 * h * b - h * h * bH, alphaK = -h * h * bK;
        double betaH = k * b + h * k * bH, betaK = h * b + h * k * bK;
        double gammaH = -k * k * bH, gammaK = -2.0 * k * b - k * k * bK;

        // The distance over the semi-major axis, and the eccentric longitude by h and k at a mean longitude held
        double rho = 1.0 - h * sin - k * cos;
        double fH = -cos / rho, fK = sin / rho;
        double rhoF = k * sin - h * cos;
        double rhoH = -sin + rhoF * fH, rhoK = -cos + rhoF * fK;

        // The position and the velocity in the plane of the orbit, over a and n a
        double x = alpha * cos + beta * sin - k, y = gamma * sin + beta * cos - h;
        double u = beta * cos - alpha * sin, w = gamma * cos - beta * sin;
        double xH = alphaH * cos + betaH * sin + u * fH, xK = alphaK * cos + betaK * sin - 1.0 + u * fK;
        double yH = gammaH * sin + betaH * cos - 1.0 + w * fH, yK = gammaK * sin + betaK * cos + w * fK;
        double uF = -beta * sin - alpha * cos, wF = -gamma * sin - beta * cos;
        double uH = betaH * cos - alphaH * sin + uF * fH, uK = betaK * cos - alphaK * sin + uF * fK;
        double wH = gammaH * cos - betaH * sin + wF * fH, wK = gammaK * cos - betaK * sin + wF * fK;
        u /= rho;
        w /= rho;
        uH = (uH - u * rhoH) / rho;
        uK = (uK - u * rhoK) / rho;
        wH = (wH - w * rhoH) / rho;
        wK = (wK - w * rhoK) / rho;

        double a = System.Math.Cbrt(GM / (n * n)), speed = n * a, radius = a * rho;
        double pull = -GM / (radius * radius * radius);
        double scale = 1.0 / (1.0 + p * p + q * q);
        ReadOnlySpan<double> f = [(1.0 - p * p + q * q) * scale, 2.0 * p * q * scale, -2.0 * _sense * p * scale];
        ReadOnlySpan<double> g = [2.0 * _sense * p * q * scale, (1.0 + p * p - q * q) * _sense * scale, 2.0 * q * scale];
        ReadOnlySpan<double> fP = [-2.0 * p * scale, 2.0 * q * scale, -2.0 * _sense * scale];
        ReadOnlySpan<double> fQ = [2.0 * q * scale, 2.0 * p * scale, 0.0];
        ReadOnlySpan<double> gP = [2.0 * _sense * q * scale, 2.0 * _sense * p * scale, 0.0];
        ReadOnlySpan<double> gQ = [2.0 * _sense * p * scale, -2.0 * _sense * q * scale, 2.0 * scale];
        for (int i = 0; i < 3; i++)
        {
            double position = a * (x * f[i] + y * g[i]), velocity = speed * (u * f[i] + w * g[i]);
            state[i] = position;
            state[i + 3] = velocity;
            int row = Dimension * i, rate = Dimension * (i + 3);
            derivatives[row] = (-2.0 / 3.0 * position + seconds * velocity) / n;
            derivatives[row + 1] = a * (xK * f[i] + yK * g[i]);
            derivatives[row + 2] = a * (xH * f[i] + yH * g[i]);
            derivatives[row + 3] = a * (x * fQ[i] + y * gQ[i]) - 2.0 * q * scale * position;
            derivatives[row + 4] = a * (x * fP[i] + y * gP[i]) - 2.0 * p * scale * position;
            derivatives[row + 5] = velocity / n;
            derivatives[rate] = (velocity / 3.0 + seconds * pull * position) / n;
            derivatives[rate + 1] = speed * (uK * f[i] + wK * g[i]);
            derivatives[rate + 2] = speed * (uH * f[i] + wH * g[i]);
            derivatives[rate + 3] = speed * (u * fQ[i] + w * gQ[i]) - 2.0 * q * scale * velocity;
            derivatives[rate + 4] = speed * (u * fP[i] + w * gP[i]) - 2.0 * p * scale * velocity;
            derivatives[rate + 5] = pull * position / n;
        }
    }

    // Kepler's equation in the longitudes, λ = F + h cos F − k sin F, by Newton's method, its steps bounded
    private static (double Sin, double Cos) EccentricLongitude(double longitude, double k, double h)
    {
        var (sin, cos) = System.Math.SinCos(longitude);
        double eccentric = longitude + k * sin - h * cos;
        for (int i = 0; i < 50; i++)
        {
            (sin, cos) = System.Math.SinCos(eccentric);
            double step = (eccentric + h * cos - k * sin - longitude) / (1.0 - h * sin - k * cos);
            eccentric -= System.Math.Clamp(step, -1.0, 1.0);
            if (System.Math.Abs(step) < 1.0e-9)
            {
                // The step taken without the trigonometry again: its error is below the rounding
                return (sin - step * cos - 0.5 * step * step * sin, cos + step * sin - 0.5 * step * step * cos);
            }
        }

        return System.Math.SinCos(eccentric);
    }

    private static double[] ToElements(double[] r, double[] v, double gm, int sense)
    {
        double distance = Norm(r);
        var momentum = Cross(r, v);
        double size = Norm(momentum);
        double semiMajorAxis = 1.0 / (2.0 / distance - Dot(v, v) / gm);
        double p = momentum[0] / (size + sense * momentum[2]), q = -momentum[1] / (size + sense * momentum[2]);
        double scale = 1.0 / (1.0 + p * p + q * q);
        double[] f = [(1.0 - p * p + q * q) * scale, 2.0 * p * q * scale, -2.0 * sense * p * scale];
        double[] g = [2.0 * sense * p * q * scale, (1.0 + p * p - q * q) * sense * scale, 2.0 * q * scale];
        var eccentricity = Cross(v, momentum);
        for (int i = 0; i < 3; i++)
        {
            eccentricity[i] = eccentricity[i] / gm - r[i] / distance;
        }

        double k = Dot(eccentricity, f), h = Dot(eccentricity, g), x = Dot(r, f), y = Dot(r, g);
        double eta = System.Math.Sqrt(1.0 - h * h - k * k), b = 1.0 / (1.0 + eta), c = semiMajorAxis * eta;
        double cos = k + ((1.0 - k * k * b) * x - h * k * b * y) / c, sin = h + ((1.0 - h * h * b) * y - h * k * b * x) / c;
        return [System.Math.Sqrt(gm / semiMajorAxis) / semiMajorAxis, k, h, q, p, System.Math.Atan2(sin, cos) + h * cos - k * sin];
    }

    // The square root of the covariance of the elements, J⁻¹ S, and what the error shared moves of them, J⁻¹ g: false when the derivatives cannot be inverted
    private bool SetRoot(double[] derivatives, double[] stateRoot, double[] common)
    {
        // Every unknown and every equation near 1: lengths in semi-major axes, speeds in n a, the mean motion in n
        double n = Elements[0], a = System.Math.Cbrt(GM / (n * n));
        var scaled = Matrix<double>.Build.Dense(Dimension, Dimension,
            (i, j) => derivatives[Dimension * i + j] / (i < 3 ? a : n * a) * (j == 0 ? n : 1.0));
        var right = Matrix<double>.Build.Dense(Dimension, Dimension, (i, j) => stateRoot[Dimension * i + j] / (i < 3 ? a : n * a));
        var solution = scaled.Solve(right);
        for (int i = 0; i < Dimension; i++)
        {
            for (int j = 0; j < Dimension; j++)
            {
                Root[Dimension * i + j] = solution[i, j] * (i == 0 ? n : 1.0);
            }
        }

        if (common is not null)
        {
            var moved = scaled.Solve(Vector<double>.Build.Dense(Dimension, i => common[i] / (i < 3 ? a : n * a)));
            for (int i = 0; i < Dimension; i++)
            {
                Common[i] = moved[i] * (i == 0 ? n : 1.0);
            }
        }

        return Array.TrueForAll(Root, double.IsFinite) && (Common is null || Array.TrueForAll(Common, double.IsFinite));
    }
}
