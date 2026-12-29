// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Math;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// The search of the greatest probability of collision over the covariances C = w1 C1 + w2 C2 of the encounter plane,
/// w1 = s1² and w2 = s2² in [1/K², 1]: the covariance of each object reduced by itself (#1094).
/// </summary>
/// <remarks>
/// <para>
/// Nothing says that the probability has one maximum only, so the whole square is first read on a grid of about 0.1 in
/// ln s1 and ln s2, on an approximation of four error functions, the square of the area of the disc
/// (<see cref="EncounterPlaneProbability.OverEqualSquare"/>). Its local maxima are climbed on that approximation, then the
/// best ones on the probability itself.
/// </para>
/// <para>
/// Two covariances of nearly the same shape in the encounter plane, the usual case of two orbits known along their tracks
/// to some kilometres, count by their sum almost alone: the probability then has a long and nearly flat ridge, w1 + c w2
/// constant. A search that compares neighbours advances along it by tiny steps (#1121: up to 1e5 integrals, 18 s).
/// The climb is Newton's method, which takes both curvatures into account: in w1 and w2, where that ridge is a straight
/// line, and in ln w1 and ln w2, which cross the orders of magnitude; the higher of the two steps is taken.
/// </para>
/// </remarks>
internal sealed class ScaledMaximumSearch
{
    // The spacing of the grid in ln s
    private const double GridStep = 0.1;

    // The local maxima climbed on the approximation, then on the probability, the greatest first
    private const int ApproximateClimbs = 32;
    private const int ExactClimbs = 4;

    // The relative change of the covariance in the finite differences: their truncation moves the maximum to the second
    // order only, and the noise of the probability, 1e-12, leaves the curvatures to 1e-7
    private const double DifferenceStep = 3.0e-3;

    // A climb ends when Newton's step promises less than this relative gain
    private const double SmallestGain = 1.0e-10;
    private const int MaximumSteps = 50;
    private const double LongestLogarithmicStep = 2.0;
    private const int MaximumHalvings = 12;

    private readonly double[] _miss;
    private readonly double _radius;
    private readonly (double A, double B, double C) _covariance1;
    private readonly (double A, double B, double C) _covariance2;

    /// <summary>
    /// Prepares the search for a miss and two covariances in the encounter plane.
    /// </summary>
    internal ScaledMaximumSearch(double[] miss, Matrix covariance1, Matrix covariance2, double combinedRadius)
    {
        _miss = miss;
        _radius = combinedRadius;
        _covariance1 = Terms(covariance1);
        _covariance2 = Terms(covariance2);
    }

    /// <summary>
    /// Gets the number of probabilities integrated by the search, which is its cost.
    /// </summary>
    internal int Integrals { get; private set; }

    /// <summary>
    /// The greatest probability when the sigmas of each object are divided by 1 to <paramref name="maximumReduction"/>;
    /// 0 when no covariance of the square gives one.
    /// </summary>
    internal double Run(double maximumReduction)
    {
        double logarithm = System.Math.Log(maximumReduction);
        int intervals = (int)System.Math.Ceiling(logarithm / GridStep);
        if (intervals == 0)
        {
            return 0.0;
        }

        double lowest = 1.0 / (maximumReduction * maximumReduction);
        var shares = new double[intervals + 1];
        for (int i = 0; i <= intervals; i++)
        {
            shares[i] = i == intervals ? lowest : System.Math.Exp(-2.0 * logarithm * i / intervals);
        }

        var grid = new double[intervals + 1, intervals + 1];
        for (int i = 0; i <= intervals; i++)
        {
            for (int j = 0; j <= intervals; j++)
            {
                grid[i, j] = Approximation(shares[i], shares[j]);
            }
        }

        var tops = LocalMaxima(grid).Take(ApproximateClimbs)
            .Select(node => Climb(Approximation, shares[node.Row], shares[node.Column], lowest))
            .OrderByDescending(top => top.Value).ToList();
        double best = 0.0;
        for (int i = 0, climbs = 0; i < tops.Count && climbs < ExactClimbs; i++)
        {
            // The nodes of one ridge reach the same maximum
            if (i == 0 || tops[i].Value < tops[i - 1].Value * (1.0 - 1.0e-8))
            {
                best = System.Math.Max(best, Climb(Probability, tops[i].W1, tops[i].W2, lowest).Value);
                climbs++;
            }
        }

        return best;
    }

    private static (double A, double B, double C) Terms(Matrix covariance) =>
        (covariance.Get(0, 0), 0.5 * (covariance.Get(0, 1) + covariance.Get(1, 0)), covariance.Get(1, 1));

    // The covariance w1 C1 + w2 C2, clipped as every other
    private EncounterPlaneGaussian? Covariance(double w1, double w2) =>
        EncounterPlaneGaussian.FromCovariance(w1 * _covariance1.A + w2 * _covariance2.A, w1 * _covariance1.B + w2 * _covariance2.B,
            w1 * _covariance1.C + w2 * _covariance2.C) is { } gaussian
            ? ConjunctionAssessment.ClipEncounterPlaneCovariance(gaussian, _radius, out _)
            : null;

    private double Approximation(double w1, double w2)
    {
        if (Covariance(w1, w2) is not { } gaussian)
        {
            return 0.0;
        }

        var (x, y) = gaussian.ToPrincipal(_miss[0], _miss[1]);
        return EncounterPlaneProbability.OverEqualSquare(x, y, gaussian.MajorVariance, gaussian.MinorVariance, _radius);
    }

    private double Probability(double w1, double w2)
    {
        Integrals++;
        return Covariance(w1, w2) is { } gaussian
            ? ConjunctionAssessment.ComputeFosterCollisionProbabilityCore(_miss, gaussian, _radius) ?? 0.0
            : 0.0;
    }

    // The nodes of a grid no neighbour of which is above, above 0, the greatest first; a flat top gives its first node only
    private static IEnumerable<(int Row, int Column)> LocalMaxima(double[,] grid)
    {
        int size = grid.GetLength(0);
        var maxima = new List<(int Row, int Column)>();
        for (int i = 0; i < size; i++)
        {
            for (int j = 0; j < size; j++)
            {
                double value = grid[i, j];
                bool isMaximum = value > 0.0;
                for (int k = 0; isMaximum && k < 9; k++)
                {
                    int row = i + k / 3 - 1;
                    int column = j + k % 3 - 1;
                    if (k == 4 || row < 0 || column < 0 || row >= size || column >= size)
                    {
                        continue;
                    }

                    // An equal neighbour read before wins the tie
                    isMaximum = k < 4 ? value > grid[row, column] : value >= grid[row, column];
                }

                if (isMaximum)
                {
                    maxima.Add((i, j));
                }
            }
        }

        return maxima.OrderByDescending(node => grid[node.Row, node.Column]);
    }

    /// <summary>
    /// The maximum a function reaches from a point of the square [<paramref name="lowest"/>, 1]², by Newton's method on its
    /// logarithm.
    /// </summary>
    /// <remarks>
    /// Each variable is counted in units of the change of w that changes the covariance by its own size at most, so that a
    /// share too small to count is still moved enough to be felt. The gradient and the Hessian are central differences,
    /// which may leave the square a little. Each principal curvature is taken as negative, so that a step always climbs; it
    /// stops at the edge of the square and is halved until the function is higher.
    /// </remarks>
    private (double Value, double W1, double W2) Climb(Func<double, double, double> function, double w1, double w2, double lowest)
    {
        const double h = DifferenceStep;
        double best = function(w1, w2);
        for (int step = 0; step < MaximumSteps && Covariance(w1, w2) is { } gaussian; step++)
        {
            // At most the length of the interval, for a covariance too small to count, or null
            double unit1 = System.Math.Min(1.0 / Share(gaussian, _covariance1), 1.0);
            double unit2 = System.Math.Min(1.0 / Share(gaussian, _covariance2), 1.0);
            double center = System.Math.Log(best);
            double Difference(double k1, double k2) => System.Math.Log(function(w1 + k1 * h * unit1, w2 + k2 * h * unit2)) - center;
            double up1 = Difference(1.0, 0.0), down1 = Difference(-1.0, 0.0), up2 = Difference(0.0, 1.0), down2 = Difference(0.0, -1.0);
            double gradient1 = (up1 - down1) / (2.0 * h);
            double gradient2 = (up2 - down2) / (2.0 * h);
            double curvature11 = (up1 + down1) / (h * h);
            double curvature22 = (up2 + down2) / (h * h);
            double curvature12 = (Difference(1.0, 1.0) + Difference(-1.0, -1.0) - Difference(1.0, -1.0) - Difference(-1.0, 1.0)) / (4.0 * h * h);
            if (!double.IsFinite(gradient1 + gradient2 + curvature11 + curvature22 + curvature12))
            {
                break; // The function is 0 beside the point, or a covariance is null
            }

            // The step in w, straight along a ridge of constant sum, and the step in ln w, which crosses the orders of
            // magnitude: the higher of the two, both halved until one climbs
            double per1 = w1 / unit1;
            double per2 = w2 / unit2;
            var linear = Step((gradient1, gradient2), (curvature11, curvature12, curvature22),
                ((lowest - w1) / unit1, (1.0 - w1) / unit1), ((lowest - w2) / unit2, (1.0 - w2) / unit2));
            var logarithmic = Step((gradient1 * per1, gradient2 * per2),
                ((curvature11 * per1 + gradient1) * per1, curvature12 * per1 * per2, (curvature22 * per2 + gradient2) * per2),
                LogarithmicRoom(w1, lowest), LogarithmicRoom(w2, lowest));
            if (!(System.Math.Max(linear.Gain, logarithmic.Gain) > SmallestGain))
            {
                break;
            }

            var (from1, from2, before) = (w1, w2, best);
            void Try(double next1, double next2)
            {
                next1 = System.Math.Clamp(next1, lowest, 1.0);
                next2 = System.Math.Clamp(next2, lowest, 1.0);
                double value = function(next1, next2);
                if (value > best)
                {
                    (best, w1, w2) = (value, next1, next2);
                }
            }

            double fraction = 1.0;
            for (int k = 0; k <= MaximumHalvings && !(best > before); k++, fraction *= 0.5)
            {
                Try(from1 + fraction * linear.Move1 * unit1, from2 + fraction * linear.Move2 * unit2);
                Try(from1 * System.Math.Exp(fraction * logarithmic.Move1), from2 * System.Math.Exp(fraction * logarithmic.Move2));
            }

            if (!(best > before))
            {
                break;
            }
        }

        return (best, w1, w2);
    }

    // The trace of C⁻¹ Ci: C changed by dw Ci changes by at most dw times this in any direction
    private static double Share(EncounterPlaneGaussian gaussian, (double A, double B, double C) covariance)
    {
        double cos = gaussian.CosAngle;
        double sin = gaussian.SinAngle;
        double major = covariance.A * cos * cos + 2.0 * covariance.B * cos * sin + covariance.C * sin * sin;
        double minor = covariance.A * sin * sin - 2.0 * covariance.B * cos * sin + covariance.C * cos * cos;
        return major / gaussian.MajorVariance + minor / gaussian.MinorVariance;
    }

    // How far ln w may move down and up, at most by LongestLogarithmicStep
    private static (double Down, double Up) LogarithmicRoom(double w, double lowest) =>
        (System.Math.Max(System.Math.Log(lowest / w), -LongestLogarithmicStep), System.Math.Min(-System.Math.Log(w), LongestLogarithmicStep));

    // Newton's step of the two variables or of one alone, the other held, shortened to the room each has: the one that
    // promises the greatest gain, to the first order. A variable at the end of its room that the step of both would leave
    // makes that step null, and the other one moves alone.
    private static (double Move1, double Move2, double Gain) Step((double D1, double D2) gradient, (double D11, double D12, double D22) curvature,
        (double Down, double Up) room1, (double Down, double Up) room2)
    {
        static double Fraction(double move, (double Down, double Up) room) =>
            move > room.Up ? System.Math.Max(room.Up, 0.0) / move : move < room.Down ? System.Math.Min(room.Down, 0.0) / move : 1.0;

        (double Move1, double Move2, double Gain) best = (0.0, 0.0, 0.0);
        foreach (var (move1, move2) in new[]
                 {
                     AscentStep(gradient.D1, gradient.D2, curvature.D11, curvature.D12, curvature.D22),
                     (AscentStep(gradient.D1, curvature.D11), 0.0),
                     (0.0, AscentStep(gradient.D2, curvature.D22))
                 })
        {
            double fraction = System.Math.Min(Fraction(move1, room1), Fraction(move2, room2));
            double gain = fraction * (gradient.D1 * move1 + gradient.D2 * move2);
            if (gain > best.Gain)
            {
                best = (fraction * move1, fraction * move2, gain);
            }
        }

        return best;
    }

    // Newton's step toward a maximum, the curvature taken as negative
    private static double AscentStep(double gradient, double curvature) => gradient / System.Math.Max(System.Math.Abs(curvature), 1.0e-9);

    // The same along the two principal curvatures of a symmetric Hessian
    private static (double Move1, double Move2) AscentStep(double gradient1, double gradient2, double curvature11, double curvature12, double curvature22)
    {
        double angle = 0.5 * System.Math.Atan2(2.0 * curvature12, curvature11 - curvature22);
        double cos = System.Math.Cos(angle);
        double sin = System.Math.Sin(angle);
        double cross = 2.0 * curvature12 * cos * sin;
        double along = AscentStep(gradient1 * cos + gradient2 * sin, curvature11 * cos * cos + cross + curvature22 * sin * sin);
        double across = AscentStep(gradient2 * cos - gradient1 * sin, curvature11 * sin * sin - cross + curvature22 * cos * cos);
        return (along * cos - across * sin, along * sin + across * cos);
    }
}
