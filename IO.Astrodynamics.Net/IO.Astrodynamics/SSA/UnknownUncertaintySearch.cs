// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Math;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// The search of the greatest expected number of collisions when the uncertainty of one object alone is known: what Frisbee
/// gives for a straight encounter (J. L. Frisbee, 2015), for the real motion.
/// </summary>
/// <remarks>
/// <para>
/// The collisions are the most when the position of the other object is unknown along one line, which goes through the place
/// where the known one is: in a straight encounter that line is the miss, and the date does not matter. Here each date of the
/// approach gives its own line, from one mean position to the other, and its own number of collisions: the dates are read
/// one after the other, then the length of the uncertainty along the line and the date are searched together.
/// </para>
/// <para>The search goes about on <see cref="ApproximateCollisions"/>; the expected number of collisions gives the value,
/// never below that of an other object known exactly.</para>
/// </remarks>
internal sealed class UnknownUncertaintySearch
{
    // The best dates climbed on the estimate, and those whose expected number of collisions is integrated
    private const int ApproximateClimbs = 3;
    private const int ExactReads = 2;
    private const int ClimbRounds = 2;

    // A maximum of the estimate under this share of the greatest is not integrated, nor one this close to another
    private const double SmallestShare = 0.01;
    private const double SameMaximum = 1.0e-3;

    // How far the length of the uncertainty is searched, in ln, around the distance of the two means
    private const double LongestLogarithm = 1.5;
    private const double LogarithmTolerance = 0.02;

    private readonly OrbitUncertainty _known;
    private readonly OrbitUncertainty _unknown;
    private readonly double _radius;
    private readonly double _before;
    private readonly double _after;
    private readonly ApproximateCollisions _approximation;
    private readonly double[] _state = new double[OrbitUncertainty.Dimension];
    private readonly double[] _derivatives = new double[OrbitUncertainty.Dimension * OrbitUncertainty.Dimension];

    /// <summary>
    /// Prepares the search for two objects at their closest approach.
    /// </summary>
    /// <param name="known">The object whose uncertainty is known.</param>
    /// <param name="unknown">The other, whose uncertainty is not read.</param>
    /// <param name="radius">The sum of the two radii, in m.</param>
    /// <param name="before">The seconds before the closest approach that the two-body motion holds for.</param>
    /// <param name="after">The seconds after it.</param>
    internal UnknownUncertaintySearch(OrbitUncertainty known, OrbitUncertainty unknown, double radius,
        double before = double.PositiveInfinity, double after = double.PositiveInfinity)
    {
        _known = known;
        _unknown = unknown.Scaled(0.0);
        _radius = radius;
        _before = before;
        _after = after;
        _approximation = new ApproximateCollisions(radius, before, after);
    }

    /// <summary>Gets the number of estimates of the search.</summary>
    internal int Estimates { get; private set; }

    /// <summary>
    /// The greatest expected number of collisions, its date; null when that of the other object known exactly has none.
    /// </summary>
    internal ExpectedCollisions Run()
    {
        var best = ExpectedCollisions.Of(_known, _unknown, _radius, _before, _after);
        if (best.Value is null)
        {
            return best;
        }

        var dates = ExpectedCollisions.DatesOf(_known, _unknown, _radius, _before, _after);
        var values = dates.Select(date => Estimate(date, 0.0)).ToList();
        var tops = new List<(double Value, double Seconds, double Logarithm)>();
        for (int i = 0; i < dates.Count; i++)
        {
            if (values[i] > 0.0 && (i == 0 || values[i - 1] <= values[i]) && (i + 1 == dates.Count || values[i + 1] < values[i]))
            {
                tops.Add((values[i], dates[i], 0.0));
            }
        }

        // The line at the closest approach too: the estimate can be far too high at a date when the two are far apart
        var climbed = tops.OrderByDescending(top => top.Value).Take(ApproximateClimbs).Select(top => Climb(top, dates))
            .OrderByDescending(top => top.Value).Take(ExactReads).ToList();
        climbed.Add(Lengthen((Estimate(0.0, 0.0), 0.0, 0.0)));
        double greatest = climbed.Max(top => top.Value);
        for (int i = 0; i < climbed.Count; i++)
        {
            var top = climbed[i];
            if (top.Value > SmallestShare * greatest && !climbed.Take(i).Any(other => System.Math.Abs(other.Value - top.Value) < SameMaximum * top.Value) &&
                With(top.Seconds, top.Logarithm) is { } unknown &&
                ExpectedCollisions.Of(_known, unknown, _radius, _before, _after) is { Value: { } value } collisions)
            {
                best = value > best.Value ? collisions : best;
            }
        }

        return best;
    }

    private (double Value, double Seconds, double Logarithm) Climb((double Value, double Seconds, double Logarithm) top, IReadOnlyList<double> dates)
    {
        double from = dates.Where(date => date < top.Seconds).DefaultIfEmpty(top.Seconds).Max();
        double to = dates.Where(date => date > top.Seconds).DefaultIfEmpty(top.Seconds).Min();
        for (int i = 0; i < ClimbRounds; i++)
        {
            top = Lengthen(top);
            double seconds = Brent.Minimize(x => -Estimate(x, top.Logarithm), from, to, 1.0e-3 * (to - from), out double least);
            top = -least > top.Value ? (-least, seconds, top.Logarithm) : top;
        }

        return top;
    }

    // The length that makes the most of the line of a date
    private (double Value, double Seconds, double Logarithm) Lengthen((double Value, double Seconds, double Logarithm) top)
    {
        double logarithm = Brent.Minimize(x => -Estimate(top.Seconds, x), -LongestLogarithm, LongestLogarithm, LogarithmTolerance, out double least);
        return -least > top.Value ? (-least, top.Seconds, logarithm) : top;
    }

    private double Estimate(double seconds, double logarithm)
    {
        Estimates++;
        return With(seconds, logarithm) is { } unknown ? _approximation.Of(_known, unknown, [seconds]).Value : 0.0;
    }

    // The other object known but along the line to the mean position of the known one at a date
    private OrbitUncertainty With(double seconds, double logarithm)
    {
        _known.Evaluate(_known.Elements, seconds, _state, _derivatives);
        return _unknown.Towards(seconds, _state.AsSpan(0, 3), System.Math.Exp(logarithm));
    }
}
