// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Math;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// The search of the greatest expected number of collisions when the uncertainty of each object is reduced by itself: its
/// covariance multiplied by w = s², s from 1 down to 1/K (#1094).
/// </summary>
/// <remarks>
/// <para>
/// Nothing says that there is one maximum only, so the whole square of w1 and w2 is first read on a grid in ln s1 and ln s2,
/// on an estimate a hundred times cheaper: at each date where the two may meet, the encounter as a straight one
/// (<see cref="StraightEncounter"/>), times what the real motion makes the meeting last longer. Its local maxima are climbed
/// on that estimate, then the best ones on the expected number of collisions itself, which alone gives the value.
/// </para>
/// <para>
/// Two objects that stay together for a part of an orbit are not a few straight encounters, and the estimate can then be far
/// from the truth, or 0. It is compared with the expected number of collisions where it was asked; when it is not
/// trusted the square is read again, more coarsely, on that number.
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
    private const double GridStep = 0.35;

    // The local maxima climbed on the estimate, then on the expected number of collisions, the greatest first
    private const int ApproximateClimbs = 6;
    private const int ExactClimbs = 2;

    // The spacing in ln s of the grid read when the estimate cannot be trusted: when it is this many times away from a value
    // that counts
    private const double SurveyStep = 1.0;
    private const double LargestMisjudgment = 1.5;
    private const double Nothing = 1.0e-15;

    // Two starts this close are on one ridge; the error of a survey
    private const double SameMaximum = 1.0e-3;
    private const double SurveyError = 1.0e-2;

    // A start is at most this share below the top it leads to, a maximum being wider than the spacing of the grids
    private const double LeastStart = 0.5;

    // The relative change of the covariance in the finite differences: their truncation moves the maximum to the second
    // order only
    private const double DifferenceStep = 0.05;

    // A climb ends when Newton's step promises less than this relative gain, ten times more when the two stay together, whose
    // values cost fifty times more
    private const double SmallestGain = 1.0e-4;
    private const double SmallestGainTogether = 1.0e-3;
    private const int MaximumSteps = 30;

    // A collision this sure leaves less than that gain to find
    private const double Certain = 1.0 - SmallestGain;
    private const double LongestLogarithmicStep = 2.0;
    private const int MaximumHalvings = 8;

    private readonly OrbitUncertainty _first;
    private readonly OrbitUncertainty _second;
    private readonly double _radius;
    private readonly double _before;
    private readonly double _after;
    private readonly CancellationToken _cancellation;
    private readonly ApproximateCollisions _approximation;
    private double _smallestGain = SmallestGain;
    private bool _unread;

    /// <summary>
    /// Prepares the search for two objects at their closest approach.
    /// </summary>
    /// <param name="first">The first object.</param>
    /// <param name="second">The second object.</param>
    /// <param name="radius">The sum of the two radii, in m.</param>
    /// <param name="before">The seconds before the closest approach that the two-body motion holds for.</param>
    /// <param name="after">The seconds after it.</param>
    /// <param name="cancellation">Stops the search.</param>
    internal ScaledMaximumSearch(OrbitUncertainty first, OrbitUncertainty second, double radius,
        double before = double.PositiveInfinity, double after = double.PositiveInfinity, CancellationToken cancellation = default)
    {
        _first = first;
        _second = second;
        _radius = radius;
        _before = before;
        _after = after;
        _cancellation = cancellation;
        _approximation = new ApproximateCollisions(radius, before, after, cancellation);
    }

    /// <summary>Gets the number of values integrated, at the end of the search.</summary>
    internal int Integrals { get; private set; }

    /// <summary>Gets the number of values surveyed, which are most of its cost.</summary>
    internal int Surveys { get; private set; }

    /// <summary>Gets the number of estimates.</summary>
    internal int Estimates { get; private set; }

    /// <summary>
    /// The greatest value when the sigmas of each object are divided by 1 to <paramref name="maximumReduction"/>;
    /// 0 when no covariance of the square gives one, null when one of those read could not be computed.
    /// </summary>
    internal double? Run(double maximumReduction)
    {
        double logarithm = System.Math.Log(maximumReduction);
        int intervals = (int)System.Math.Ceiling(logarithm / GridStep);
        if (intervals == 0)
        {
            return 0.0;
        }

        // The dates where the two may meet, over the whole square
        foreach (double power1 in new[] { 0.0, 1.0, 2.0 })
        {
            foreach (double power2 in new[] { 0.0, 1.0, 2.0 })
            {
                _approximation.Learn(_first.Scaled(System.Math.Exp(-0.5 * power1 * logarithm)), _second.Scaled(System.Math.Exp(-0.5 * power2 * logarithm)));
            }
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
                grid[i, j] = Estimate(shares[i], shares[j]).Value;
            }
        }

        var starts = LocalMaxima(grid).Take(ApproximateClimbs)
            .Select(node => Climb((w1, w2) => Estimate(w1, w2).Value, shares[node.Row], shares[node.Column], lowest))
            .OrderByDescending(top => top.Value).Select(top => (top.W1, top.W2, Value: Survey(top.W1, top.W2), Estimate: top.Value)).ToList();

        // The estimate leads to the maximum when it tells the truth where it was asked. It does not when the two stay together:
        // the square is then read on the expected number of collisions itself, whose features are as wide as this coarser grid
        double here = Estimate(1.0, 1.0).Value;
        if (starts.Count == 0 || !IsTrusted(here, Survey(1.0, 1.0)) || starts.Exists(start => !IsTrusted(start.Estimate, start.Value)))
        {
            _smallestGain = SmallestGainTogether;
            intervals = (int)System.Math.Ceiling(logarithm / SurveyStep);
            shares = Enumerable.Range(0, intervals + 1).Select(i => i == intervals ? lowest : System.Math.Exp(-2.0 * logarithm * i / intervals)).ToArray();
            grid = new double[intervals + 1, intervals + 1];
            for (int i = 0; i <= intervals; i++)
            {
                for (int j = 0; j <= intervals; j++)
                {
                    grid[i, j] = Survey(shares[i], shares[j]);
                }
            }

            starts.AddRange(LocalMaxima(grid).Take(ExactClimbs).Select(node => (shares[node.Row], shares[node.Column], grid[node.Row, node.Column], 0.0)));
        }

        var tops = new List<(double Value, double W1, double W2)>();
        foreach (var start in starts.Where(start => start.Value > 0.0).OrderByDescending(start => start.Value))
        {
            // The nodes of one ridge reach the same maximum, and a start far below a top climbs to less
            if (tops.Count < ExactClimbs && !tops.Exists(top => top.Value >= Certain || start.Value < LeastStart * top.Value ||
                                                                System.Math.Abs(start.Value / top.Value - 1.0) < SameMaximum))
            {
                tops.Add(Climb(Survey, start.W1, start.W2, lowest));
            }
        }

        // The value itself, at the highest point; none when a part of the square could not be read
        double? best = _unread ? null : 0.0;
        foreach (var top in tops.Where(top => top.Value >= (1.0 - SurveyError) * tops.Max(other => other.Value)))
        {
            Integrals++;
            best = ExpectedCollisions.Of(_first.Scaled(System.Math.Sqrt(top.W1)), _second.Scaled(System.Math.Sqrt(top.W2)), _radius, _before, _after, _cancellation).Value is { } value
                ? System.Math.Max(best ?? value, value)
                : null;
        }

        return _unread ? null : best;
    }

    private static bool IsTrusted(double estimate, double value) =>
        System.Math.Max(estimate, value) < Nothing || estimate > value / LargestMisjudgment && estimate < value * LargestMisjudgment;

    // The expected number of collisions, surveyed
    private double Survey(double w1, double w2)
    {
        Surveys++;
        double? value = ExpectedCollisions.Survey(_first.Scaled(System.Math.Sqrt(w1)), _second.Scaled(System.Math.Sqrt(w2)), _radius, _before, _after, _cancellation);
        _unread |= value is null;
        return value ?? 0.0;
    }

    private (double Value, double Share1, double Share2) Estimate(double w1, double w2)
    {
        Estimates++;
        var (value, main) = _approximation.Of(_first.Scaled(System.Math.Sqrt(w1)), _second.Scaled(System.Math.Sqrt(w2)));
        return (value, main.Share1 / w1, main.Share2 / w2);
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
    /// which may leave the square a little, but never below a covariance of zero: they are then taken beside the point. Each principal curvature is taken as negative, so that a step always climbs; it
    /// stops at the edge of the square and is halved until the function is higher.
    /// </remarks>
    private (double Value, double W1, double W2) Climb(Func<double, double, double> function, double w1, double w2, double lowest)
    {
        const double h = DifferenceStep;
        double best = function(w1, w2);
        for (int step = 0; step < MaximumSteps && best < Certain; step++)
        {
            // At most the length of the interval, for a covariance too small to count, or null
            var (_, share1, share2) = Estimate(w1, w2);
            double unit1 = System.Math.Min(1.0 / share1, 1.0);
            double unit2 = System.Math.Min(1.0 / share2, 1.0);
            double center1 = System.Math.Max(w1, h * unit1), center2 = System.Math.Max(w2, h * unit2);
            double center = System.Math.Log(center1 > w1 || center2 > w2 ? function(center1, center2) : best);
            double Difference(double k1, double k2) =>
                System.Math.Log(function(center1 + k1 * h * unit1, center2 + k2 * h * unit2)) - center;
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
            double gain = System.Math.Max(linear.Gain, logarithmic.Gain);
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

            // A step that promises almost nothing is the last one, and a single integral gives what is left
            if (!(gain > _smallestGain))
            {
                if (linear.Gain >= logarithmic.Gain)
                {
                    Try(from1 + linear.Move1 * unit1, from2 + linear.Move2 * unit2);
                }
                else
                {
                    Try(from1 * System.Math.Exp(logarithmic.Move1), from2 * System.Math.Exp(logarithmic.Move2));
                }

                break;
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
