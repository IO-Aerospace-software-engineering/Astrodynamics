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
/// <para>The search goes about on <see cref="ApproximateCollisions"/>, as long as it tells the truth where it leads; an
/// uncertainty that bends with the orbit over the approach makes it far too high away from the closest one, and the search is then done
/// again on the expected number of collisions itself. That number alone gives the value, never below that of an other object known
/// exactly.</para>
/// </remarks>
internal sealed class UnknownUncertaintySearch
{
    // The best dates climbed on the estimate, then on the expected number of collisions
    private const int ApproximateClimbs = 3;
    private const int ExactClimbs = 2;
    private const int ClimbRounds = 4;

    // The estimate is trusted this close to the number itself; a maximum under this share of the greatest is not climbed
    private const double LargestMisjudgment = 0.05;
    private const double SmallestShare = 0.5;
    private const double SurveyError = 1.0e-2;

    // A round of a climb that gains less than this is the last one, on the estimate and on the surveys, which are known to 1 %
    private const double SmallestGain = 1.0e-3;
    private const double SurveyedSmallestGain = 1.0e-2;

    // How many times further than a round went its direction is followed
    private const double LongestStride = 4.0;

    // The intervals of the dates read on the expected number of collisions, when the estimate is not trusted, each halved
    // beside the greatest values, and the lengths read there beside that of the distance, in ln
    private const int SurveyedIntervals = 24;
    private const double SurveyedLogarithm = 0.6;

    // A node of that reading under this share of the greatest, or of the top reached from it, leads to no higher one
    private const double SurveyedShare = 0.7;

    // How far the length of the uncertainty is searched, in ln, around the distance of the two means, and the errors of a
    // maximum, in ln and as a share of the interval of its date: the value moves to their second order only
    private const double LongestLogarithm = 1.5;
    private const double LogarithmTolerance = 0.02;
    private const double DateTolerance = 1.0e-3;
    private const double SurveyedLogarithmTolerance = 0.05;
    private const double SurveyedDateTolerance = 0.03;
    private const double StrideTolerance = 0.05;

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

    /// <summary>Gets the number of values surveyed to about 1 %.</summary>
    internal int Surveys { get; private set; }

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
        var climbed = Tops(dates, Estimate).Take(ApproximateClimbs)
            .Select(top => Climb(Estimate, top, (dates.Where(date => date < top.Seconds).DefaultIfEmpty(top.Seconds).Max(),
                dates.Where(date => date > top.Seconds).DefaultIfEmpty(top.Seconds).Min()), (dates[^1] - dates[0], LongestLogarithm), (DateTolerance, LogarithmTolerance), SmallestGain)).ToList();

        // The line at the closest approach too: the estimate can be far too high at a date when the two are far apart
        climbed.Add(Lengthen(Estimate, (Estimate(0.0, 0.0), 0.0, 0.0), LogarithmTolerance));
        var tops = climbed.Select(top => top with { Value = Survey(top.Seconds, top.Logarithm) }).ToList();
        double estimated = climbed.Max(top => top.Value);
        if (climbed.Zip(tops).Any(pair => pair.First.Value > SmallestShare * estimated &&
                                          System.Math.Abs(pair.First.Value - pair.Second.Value) > LargestMisjudgment * pair.Second.Value))
        {
            tops.AddRange(SurveyedTops(dates[0], dates[^1]).Take(ExactClimbs));
        }

        // The value itself, of those that the error of a survey does not tell apart
        double highest = tops.Max(top => top.Value);
        foreach (var top in tops.Where(top => top.Value > 0.0 && top.Value >= (1.0 - SurveyError) * highest))
        {
            if (With(top.Seconds, top.Logarithm) is { } unknown &&
                ExpectedCollisions.Of(_known, unknown, _radius, _before, _after) is { Value: { } value } collisions)
            {
                best = value > best.Value ? collisions : best;
            }
        }

        return best;
    }

    // The greatest lines of the approach on the expected number of collisions itself, each from the highest of its surroundings
    private IEnumerable<(double Value, double Seconds, double Logarithm)> SurveyedTops(double from, double to)
    {
        // The dates: an even reading, twice closer where the collisions are
        var dates = new SortedDictionary<double, double>();
        void Read(double seconds) => dates[seconds] = Survey(seconds, 0.0);
        foreach (int i in Enumerable.Range(0, SurveyedIntervals + 1))
        {
            Read(from + (to - from) * i / SurveyedIntervals);
        }

        double greatest = dates.Values.Max(), step = 0.5 * (to - from) / SurveyedIntervals;
        foreach (double seconds in dates.Zip(dates.Skip(1)).Where(pair => System.Math.Max(pair.First.Value, pair.Second.Value) > SmallestShare * greatest)
                     .Select(pair => 0.5 * (pair.First.Key + pair.Second.Key)).ToList())
        {
            Read(seconds);
        }

        // The lengths, at the dates that count
        greatest = dates.Values.Max();
        var nodes = dates.Where(date => date.Value > SurveyedShare * greatest).SelectMany(date => new[]
        {
            (Value: Survey(date.Key, -SurveyedLogarithm), Seconds: date.Key, Logarithm: -SurveyedLogarithm), (Value: date.Value, Seconds: date.Key, Logarithm: 0.0),
            (Value: Survey(date.Key, SurveyedLogarithm), Seconds: date.Key, Logarithm: SurveyedLogarithm)
        }).OrderByDescending(node => node.Value).ToList();
        double highest = 0.0;
        for (int i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node.Value > SurveyedShare * highest && !nodes.Take(i).Any(higher => System.Math.Abs(higher.Seconds - node.Seconds) < 2.1 * step &&
                                                                 System.Math.Abs(higher.Logarithm - node.Logarithm) < 1.1 * SurveyedLogarithm))
            {
                var top = Climb(Survey, node, (from, to), (2.0 * step, SurveyedLogarithm), (SurveyedDateTolerance, SurveyedLogarithmTolerance), SurveyedSmallestGain);
                highest = System.Math.Max(highest, top.Value);
                yield return top;
            }
        }
    }

    // The dates whose line gives more than those of their neighbours, the greatest first
    private static IEnumerable<(double Value, double Seconds, double Logarithm)> Tops(IReadOnlyList<double> dates, Func<double, double, double> function)
    {
        var values = dates.Select(date => function(date, 0.0)).ToList();
        return Enumerable.Range(0, dates.Count)
            .Where(i => values[i] > 0.0 && (i == 0 || values[i - 1] <= values[i]) && (i + 1 == dates.Count || values[i + 1] < values[i]))
            .Select(i => (values[i], dates[i], 0.0)).OrderByDescending(top => top.Item1);
    }

    // The top reached from a line, one variable after the other, then both together
    private static (double Value, double Seconds, double Logarithm) Climb(Func<double, double, double> function,
        (double Value, double Seconds, double Logarithm) top, (double From, double To) dates, (double Seconds, double Logarithm) reach,
        (double Seconds, double Logarithm) tolerance, double gain)
    {
        void Try(Func<double, (double Seconds, double Logarithm)> line, double low, double high, double precision)
        {
            double x = Brent.Minimize(y => -function(line(y).Seconds, line(y).Logarithm), low, high, precision, out double least);
            top = -least > top.Value ? (-least, line(x).Seconds, line(x).Logarithm) : top;
        }

        for (int i = 0; i < ClimbRounds; i++)
        {
            var before = top;
            Try(x => (before.Seconds, x), System.Math.Max(before.Logarithm - reach.Logarithm, -LongestLogarithm),
                System.Math.Min(before.Logarithm + reach.Logarithm, LongestLogarithm), tolerance.Logarithm);
            double logarithm = top.Logarithm, from = System.Math.Max(before.Seconds - reach.Seconds, dates.From),
                to = System.Math.Min(before.Seconds + reach.Seconds, dates.To);
            Try(x => (x, logarithm), from, to, tolerance.Seconds * (to - from));
            if (!(top.Value > (1.0 + gain) * before.Value))
            {
                break;
            }

            // The date and the length go together: further in the direction that the two took
            var after = top;
            Try(x => (System.Math.Clamp(before.Seconds + x * (after.Seconds - before.Seconds), dates.From, dates.To),
                    System.Math.Clamp(before.Logarithm + x * (after.Logarithm - before.Logarithm), -LongestLogarithm, LongestLogarithm)),
                0.0, LongestStride, StrideTolerance);
        }

        return top;
    }

    // The length that makes the most of the line of a date
    private static (double Value, double Seconds, double Logarithm) Lengthen(Func<double, double, double> function,
        (double Value, double Seconds, double Logarithm) top, double tolerance)
    {
        double logarithm = Brent.Minimize(x => -function(top.Seconds, x), -LongestLogarithm, LongestLogarithm, tolerance, out double least);
        return -least > top.Value ? (-least, top.Seconds, logarithm) : top;
    }

    private double Estimate(double seconds, double logarithm)
    {
        Estimates++;
        return With(seconds, logarithm) is { } unknown ? _approximation.Of(_known, unknown, [seconds]).Value : 0.0;
    }

    // The expected number of collisions to about 1 %
    private double Survey(double seconds, double logarithm)
    {
        Surveys++;
        return With(seconds, logarithm) is { } unknown ? ExpectedCollisions.Survey(_known, unknown, _radius, _before, _after) ?? 0.0 : 0.0;
    }

    // The other object known but along the line to the mean position of the known one at a date
    private OrbitUncertainty With(double seconds, double logarithm)
    {
        _known.Evaluate(_known.Elements, seconds, _state, _derivatives);
        return _unknown.Towards(seconds, _state.AsSpan(0, 3), System.Math.Exp(logarithm));
    }
}
