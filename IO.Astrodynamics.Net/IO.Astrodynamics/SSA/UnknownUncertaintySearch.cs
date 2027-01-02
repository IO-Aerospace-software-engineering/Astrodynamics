// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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
/// approach gives its own line, from one mean position to the other, and its own number of collisions: the search is that of a date
/// and of a length along its line.
/// </para>
/// <para>
/// The expected number of collisions itself is read on a grid of the whole approach, surveyed to some thousandths, and its highest
/// places are climbed. <see cref="ApproximateCollisions"/>, which costs a hundred times less, is asked at every date of the scan too: a
/// maximum can be narrower than the grid. That estimate only says where to look, for an uncertainty that bends with the orbit makes
/// it far too high at some dates and far too low at others.
/// </para>
/// <para>The value is that of the highest place, integrated as any other, and never below that of an other object known exactly.</para>
/// </remarks>
internal sealed class UnknownUncertaintySearch
{
    // The places climbed from the grid, and from the estimate: first on the estimate, then the best of them on the surveys
    private const int ClimbsFromTheGrid = 4;
    private const int ClimbsOnTheEstimate = 3;
    private const int ClimbsFromTheEstimate = 2;

    // The dates of the grid, evenly spread: all of them over the first and the last quarters of the approach, where the two are the
    // farthest from each other and the line turns the fastest, one out of some between
    private const int Intervals = 48;
    private const int IntervalsOfAnEnd = Intervals / 4;
    private const int StepBetweenTheEnds = 4;

    // Around the closest approach of two objects that fly past each other the line turns in a moment, which the dates of the scan follow:
    // one out of two of them then, once the distance has grown by this much over half of an interval of a coarse grid
    private const double CoarseInterval = 1.0 / 24.0;
    private const double FliesPast = 1.2;
    private const int StepAroundTheClosest = 2;

    // The lengths of the grid, in ln of the distance of the two means: that distance at each date, the two others where it gives more
    // than this share of the greatest
    private const double StepOfTheLengths = 1.1;
    private const double ShareOfTheLengths = 0.5;

    // A place under this share of the greatest does not lead higher than it
    private const double SmallestShare = 0.8;

    // How much higher than its grid at the distances alone an approach can be: 1.7 times at most over the encounters of NASA, each
    // object unknown in turn (UnknownUncertaintySearchTests), with room, for the approaches given up are orders of magnitude below
    private const double HighestAboveTheDistances = 10.0;

    // A climb: its first steps in ln of the length, from the grid and from a place that the estimate has found, its rounds, each with
    // steps half as long, the last one being that which gains less than this, and the gain that makes a parabola worth a value
    private const double StepFromTheGrid = 0.6;
    private const double StepFromTheEstimate = 0.3;
    private const int Rounds = 3;
    private const double SmallestGain = 1.0e-2;
    private const double SmallestGainOfAParabola = 1.0e-4;
    private const int LongestWalk = 3;

    // What a survey is known to
    private const double SurveyError = 3.0e-3;

    // How far the length of the uncertainty is searched, in ln, around the distance of the two means
    private const double LongestLogarithm = 1.5;

    // The climbs on the estimate: their rounds, the gain that ends them, how many times further than a round went its direction is
    // followed, and the errors of a maximum, in ln, as a share of the interval of its date and of that stride
    private const int RoundsOnTheEstimate = 4;
    private const double SmallestGainOnTheEstimate = 1.0e-3;
    private const double LongestStride = 4.0;
    private const double LogarithmTolerance = 0.02;
    private const double DateTolerance = 1.0e-3;
    private const double StrideTolerance = 0.05;

    private readonly OrbitUncertainty _known;
    private readonly OrbitUncertainty _unknown;
    private readonly double _radius;
    private readonly double _before;
    private readonly double _after;
    private readonly ApproximateCollisions _approximation;
    private readonly CancellationToken _cancellation;
    private readonly double[] _state = new double[OrbitUncertainty.Dimension];
    private readonly double[] _other = new double[OrbitUncertainty.Dimension];
    private readonly double[] _derivatives = new double[OrbitUncertainty.Dimension * OrbitUncertainty.Dimension];

    // That of the two mean orbits, the same for every uncertainty compared
    private ApproachSpan _approach;

    /// <summary>
    /// Prepares the search for two objects at their closest approach.
    /// </summary>
    /// <param name="known">The object whose uncertainty is known.</param>
    /// <param name="unknown">The other, whose uncertainty is not read.</param>
    /// <param name="radius">The sum of the two radii, in m.</param>
    /// <param name="before">The seconds before the closest approach that the two-body motion holds for.</param>
    /// <param name="after">The seconds after it.</param>
    /// <param name="cancellation">Stops the search.</param>
    internal UnknownUncertaintySearch(OrbitUncertainty known, OrbitUncertainty unknown, double radius,
        double before = double.PositiveInfinity, double after = double.PositiveInfinity, CancellationToken cancellation = default)
    {
        _known = known;
        _unknown = unknown.Scaled(0.0);
        _radius = radius;
        _before = before;
        _after = after;
        _cancellation = cancellation;
        _approximation = new ApproximateCollisions(radius, before, after, cancellation);
    }

    /// <summary>Gets the number of estimates of the search.</summary>
    internal int Estimates { get; private set; }

    /// <summary>Gets the number of values surveyed.</summary>
    internal int Surveys { get; private set; }

    /// <summary>
    /// The greatest expected number of collisions, its date; null when that of the other object known exactly has none.
    /// </summary>
    /// <param name="floor">A number of collisions already found elsewhere, for a caller that only looks for a greater one: the search is
    /// given up, and a lower value returned, as soon as it is sure to stay below. 0 for the value whatever it is.</param>
    internal ExpectedCollisions Run(double floor = 0.0)
    {
        // The other object known exactly, before the searches
        double? exactly = ExpectedCollisions.Survey(_known, _unknown, _radius, _before, _after, _cancellation);
        var best = exactly is null ? KnownExactly() : null;
        if (best is { Value: null })
        {
            return best;
        }

        var dates = ExpectedCollisions.DatesOf(_known, _unknown, _radius, _before, _after, _cancellation);
        _approach = new ApproachSpan(dates[0], dates[^1]);
        if (TopsOfTheGrid(dates, floor) is not { } tops)
        {
            return best ?? KnownExactly();
        }

        tops.AddRange(TopsOfTheEstimate(dates, tops));

        // The value itself, of those that the error of a survey does not tell apart
        double highest = tops.Max(top => top.Value), least = (1.0 - SurveyError) * highest;
        if (exactly >= least)
        {
            best ??= KnownExactly();
        }

        foreach (var top in tops.Where(top => top.Value > 0.0 && top.Value >= least))
        {
            if (With(top.Seconds, top.Logarithm) is { } unknown &&
                ExpectedCollisions.Of(_known, unknown, _radius, _approach, _cancellation) is { Value: { } value } collisions && !(value <= best?.Value))
            {
                best = collisions;
            }
        }

        return best ?? KnownExactly();
    }

    private ExpectedCollisions KnownExactly() => ExpectedCollisions.Of(_known, _unknown, _radius, _before, _after, _cancellation);

    // A date, the length of the uncertainty along its line in ln of the distance of the two means, and the number of collisions
    private readonly record struct Line(double Value, double Seconds, double Logarithm);

    // The dates of the grid
    private List<double> DatesOfTheGrid(IReadOnlyList<double> scan)
    {
        var (from, to) = _approach;
        var dates = new List<double>();
        for (int i = 0; i < Intervals; i++)
        {
            if (i < IntervalsOfAnEnd || i >= Intervals - IntervalsOfAnEnd || (i - IntervalsOfAnEnd) % StepBetweenTheEnds == 0)
            {
                dates.Add(from + (to - from) * i / Intervals);
            }
        }

        dates.Add(to);
        double near = CoarseInterval * (to - from);
        var around = scan.Where(seconds => System.Math.Abs(seconds) < near).ToList();
        if (around.Count > StepAroundTheClosest && dates.Count(seconds => System.Math.Abs(seconds) < near) < around.Count &&
            System.Math.Max(Distance(-0.5 * near), Distance(0.5 * near)) > FliesPast * Distance(0.0))
        {
            dates.RemoveAll(seconds => System.Math.Abs(seconds) < 0.5 * near);
            dates.AddRange(around.Where((_, i) => i % StepAroundTheClosest == StepAroundTheClosest / 2));
        }

        return dates.Distinct().Order().ToList();
    }

    // The highest places of the approach on the expected number of collisions itself, each climbed from the highest of its surroundings;
    // null when none can reach the floor
    private List<Line> TopsOfTheGrid(IReadOnlyList<double> scan, double floor)
    {
        // The distance at each date, then the other lengths where it counts
        const int lengths = 3, middle = 1;
        var dates = DatesOfTheGrid(scan);
        var grid = new Line[lengths, dates.Count];
        for (int i = 0; i < dates.Count; i++)
        {
            grid[middle, i] = At(dates[i], 0.0);
        }

        double greatest = grid.Cast<Line>().Max(line => line.Value), least = ShareOfTheLengths * greatest;
        if (floor > HighestAboveTheDistances * greatest)
        {
            return null;
        }

        for (int i = 0; i < dates.Count; i++)
        {
            foreach (int length in grid[middle, i].Value > least ? new[] { middle + 1, middle - 1 } : [])
            {
                grid[length, i] = At(dates[i], (length - middle) * StepOfTheLengths);
            }
        }

        greatest = grid.Cast<Line>().Max(line => line.Value);

        // A place no neighbour of which is above; an equal neighbour before it wins the tie
        bool IsTop(int length, int i)
        {
            double value = grid[length, i].Value;
            for (int row = System.Math.Max(length - 1, 0); row <= System.Math.Min(length + 1, lengths - 1); row++)
            {
                for (int column = System.Math.Max(i - 1, 0); column <= System.Math.Min(i + 1, dates.Count - 1); column++)
                {
                    double neighbour = grid[row, column].Value;
                    if (neighbour > value || neighbour == value && column < i)
                    {
                        return false;
                    }
                }
            }

            return value > SmallestShare * greatest;
        }

        var tops = new List<Line>();
        double highest = 0.0;
        var starts = Enumerable.Range(0, lengths * dates.Count).Select(k => (Length: k / dates.Count, Date: k % dates.Count))
            .Where(place => IsTop(place.Length, place.Date)).OrderByDescending(place => grid[place.Length, place.Date].Value);
        foreach (var (length, i) in starts.Take(ClimbsFromTheGrid))
        {
            var top = Climb(grid[length, i], 0.5 * IntervalAround(dates, dates[i]), StepFromTheGrid, highest);
            highest = System.Math.Max(highest, top.Value);
            tops.Add(top);
        }

        return tops;
    }

    // The places where the estimate leads, those that count climbed on the surveys too
    private List<Line> TopsOfTheEstimate(IReadOnlyList<double> dates, List<Line> others)
    {
        var estimates = dates.Select(seconds => new Line(Estimate(seconds, 0.0), seconds, 0.0)).ToList();
        var tops = Enumerable.Range(0, dates.Count)
            .Where(i => estimates[i].Value > 0.0 && (i == 0 || estimates[i - 1].Value <= estimates[i].Value) &&
                        (i + 1 == dates.Count || estimates[i + 1].Value < estimates[i].Value))
            .OrderByDescending(i => estimates[i].Value).Take(ClimbsOnTheEstimate)
            .Select(i => ClimbOnTheEstimate(estimates[i], dates[System.Math.Max(i - 1, 0)], dates[System.Math.Min(i + 1, dates.Count - 1)])).ToList();

        // The line at the closest approach too: the estimate can be far too high at a date when the two are far apart
        double logarithm = Brent.Minimize(x => -Estimate(0.0, x), -LongestLogarithm, LongestLogarithm, LogarithmTolerance, out _);
        tops.Add(new Line(0.0, 0.0, logarithm));

        tops = tops.ConvertAll(top => At(top.Seconds, top.Logarithm));
        double highest = tops.Concat(others).Max(top => top.Value);
        tops.AddRange(tops.Where(top => top.Value > SmallestShare * highest).OrderByDescending(top => top.Value).Take(ClimbsFromTheEstimate)
            .Select(top => Climb(top, IntervalAround(dates, top.Seconds), StepFromTheEstimate, 0.0)).ToList());
        return tops;
    }

    // The mean interval of the dates on both sides of one; the whole one at an end
    private static double IntervalAround(IReadOnlyList<double> dates, double seconds)
    {
        double? before = dates.Where(date => date < seconds).Select(date => (double?)date).LastOrDefault();
        double? after = dates.Where(date => date > seconds).Select(date => (double?)date).FirstOrDefault();
        return before is { } low && after is { } high ? 0.5 * (high - low) : (after ?? seconds) - (before ?? seconds);
    }

    // The top reached from a line on the surveys: the length, the date, then both together in the direction that the two took
    private Line Climb(Line top, double seconds, double logarithm, double highest)
    {
        for (int round = 0; round < Rounds; round++)
        {
            var start = top;
            top = ClimbAlong(top, x => Within(start.Seconds, start.Logarithm + x * logarithm));
            var longer = top;
            top = ClimbAlong(top, x => Within(longer.Seconds + x * seconds, longer.Logarithm));
            if (round == 0 && top.Value < SmallestShare * highest || !(top.Value > (1.0 + SmallestGain) * start.Value))
            {
                break;
            }

            var after = top;
            if (round > 0 || after.Seconds != start.Seconds && after.Logarithm != start.Logarithm)
            {
                top = ClimbAlong(top, x => Within(after.Seconds + x * (after.Seconds - start.Seconds), after.Logarithm + x * (after.Logarithm - start.Logarithm)), true);
            }

            seconds *= 0.5;
            logarithm *= 0.5;
        }

        return top;
    }

    // From a top, a step on each side, or forward only when it comes from behind; then on towards the higher side, and last the top of
    // the parabola of the three logarithms
    private Line ClimbAlong(Line top, Func<double, (double Seconds, double Logarithm)> along, bool forward = false)
    {
        // A step that the edge of the search stops leads nowhere
        Line Step(double x, Line beside)
        {
            var (seconds, logarithm) = along(x);
            return (seconds, logarithm) == (beside.Seconds, beside.Logarithm) ? beside with { Value = 0.0 } : At(seconds, logarithm);
        }

        double center = 0.0;
        var right = Step(1.0, top);
        var left = forward ? top with { Value = 0.0 } : Step(-1.0, top);
        for (int i = 0; i < LongestWalk && System.Math.Max(left.Value, right.Value) > top.Value; i++)
        {
            if (right.Value > left.Value)
            {
                (left, top) = (top, right);
                right = Step(++center + 1.0, top);
            }
            else
            {
                (right, top) = (top, left);
                left = Step(--center - 1.0, top);
            }
        }

        if (left.Value > 0.0 && top.Value > 0.0 && right.Value > 0.0)
        {
            double low = System.Math.Log(left.Value / top.Value), high = System.Math.Log(right.Value / top.Value), curvature = low + high;
            double offset = 0.5 * (low - high) / curvature, gain = -0.125 * (high - low) * (high - low) / curvature;
            if (curvature < 0.0 && System.Math.Abs(offset) < 1.0 && gain > SmallestGainOfAParabola)
            {
                var (seconds, logarithm) = along(center + offset);
                var peak = At(seconds, logarithm);
                top = peak.Value > top.Value ? peak : top;
            }
        }

        return new[] { left, top, right }.MaxBy(line => line.Value);
    }

    private (double Seconds, double Logarithm) Within(double seconds, double logarithm) =>
        (System.Math.Clamp(seconds, _approach.From, _approach.To), System.Math.Clamp(logarithm, -LongestLogarithm, LongestLogarithm));

    // The top reached from a line on the estimate between two dates, one variable after the other, then both together
    private Line ClimbOnTheEstimate(Line top, double from, double to)
    {
        void Try(Func<double, (double Seconds, double Logarithm)> line, double low, double high, double precision)
        {
            double x = Brent.Minimize(y => -Estimate(line(y).Seconds, line(y).Logarithm), low, high, precision, out double least);
            top = -least > top.Value ? new Line(-least, line(x).Seconds, line(x).Logarithm) : top;
        }

        for (int i = 0; i < RoundsOnTheEstimate; i++)
        {
            var before = top;
            Try(x => (before.Seconds, x), -LongestLogarithm, LongestLogarithm, LogarithmTolerance);
            double logarithm = top.Logarithm;
            Try(x => (x, logarithm), from, to, DateTolerance * (to - from));
            if (!(top.Value > (1.0 + SmallestGainOnTheEstimate) * before.Value))
            {
                break;
            }

            // The date and the length go together: further in the direction that the two took
            var after = top;
            Try(x => (System.Math.Clamp(before.Seconds + x * (after.Seconds - before.Seconds), from, to),
                    System.Math.Clamp(before.Logarithm + x * (after.Logarithm - before.Logarithm), -LongestLogarithm, LongestLogarithm)),
                0.0, LongestStride, StrideTolerance);
        }

        return top;
    }

    private double Estimate(double seconds, double logarithm)
    {
        Estimates++;
        return With(seconds, logarithm) is { } unknown ? _approximation.Of(_known, unknown, [seconds]).Value : 0.0;
    }

    // The expected number of collisions of a line, surveyed
    private Line At(double seconds, double logarithm)
    {
        Surveys++;
        double? value = With(seconds, logarithm) is { } unknown
            ? ExpectedCollisions.Survey(_known, unknown, _radius, _approach, _cancellation)
            : null;
        return new Line(value ?? 0.0, seconds, logarithm);
    }

    // The distance of the two means at a date
    private double Distance(double seconds)
    {
        _known.Evaluate(_known.Elements, seconds, _state, _derivatives);
        _unknown.Evaluate(_unknown.Elements, seconds, _other, _derivatives);
        double x = _other[0] - _state[0], y = _other[1] - _state[1], z = _other[2] - _state[2];
        return System.Math.Sqrt(x * x + y * y + z * z);
    }

    // The other object known but along the line to the mean position of the known one at a date
    private OrbitUncertainty With(double seconds, double logarithm)
    {
        _known.Evaluate(_known.Elements, seconds, _state, _derivatives);
        return _unknown.Towards(seconds, _state.AsSpan(0, 3), System.Math.Exp(logarithm));
    }
}
