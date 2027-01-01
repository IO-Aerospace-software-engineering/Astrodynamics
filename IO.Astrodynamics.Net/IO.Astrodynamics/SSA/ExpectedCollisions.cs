// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Math;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// The expected number of collisions of two objects over one approach, which is their probability of collision as long as a
/// pair that has separated does not meet again in the same approach (D. T. Hall, 2021): the integral over time of
/// <see cref="CollisionRate"/>.
/// </summary>
/// <remarks>
/// Nothing is assumed of the encounter: neither a straight motion, nor a fixed uncertainty, nor a meeting near the closest
/// approach of the mean orbits. The whole approach is scanned for the dates where the two may meet, which can be several
/// when they stay together, and minutes away from the closest approach when the uncertainty bends with the orbit. The
/// integral is then cut around each, and its panels halved until it settles.
/// </remarks>
internal sealed class ExpectedCollisions
{
    /// <summary>The relative error asked of the integral over time.</summary>
    private const double Tolerance = 1.0e-5;

    /// <summary>The relative error beyond which there is no value.</summary>
    private const double LargestError = 1.0e-3;

    // The same two when a search only compares its values
    private const double ToleranceOfASurvey = 1.0e-2;
    private const double LargestErrorOfASurvey = 0.2;

    private const int MaximumPanels = 400;

    // The scan: its first step and the longest one, as shares of the period, and its growth
    private const double FirstStep = 1.0 / 2000.0;
    private const double LongestStep = 1.0 / 72.0;
    private const double Growth = 1.35;

    // A density this far below the greatest, in units of −2 ln, adds nothing
    private const double Negligible = 60.0;

    // The half-width of the first panels around a meeting, in sigmas of the density in time
    private const double Reach = 5.0;

    // The least sigma of a density in time, as a share of the dates around it: the panels around a meeting always end
    private const double ShortestWidth = 1.0e-9;

    private readonly CollisionRate _rate;
    private readonly double _period;
    private readonly double _before;
    private readonly double _after;
    private readonly double _tolerance;
    private readonly double _largestError;
    private bool _unsettled;

    private ExpectedCollisions(CollisionRate rate, double period, double before, double after, bool survey)
    {
        (_tolerance, _largestError) = survey ? (ToleranceOfASurvey, LargestErrorOfASurvey) : (Tolerance, LargestError);
        _rate = rate;
        _period = period;
        _before = before;
        _after = after;
    }

    /// <summary>The expected number of collisions, at most 1; null when it could not be computed.</summary>
    internal double? Value { get; private set; }

    /// <summary>The seconds from the closest approach to the date of the greatest rate, where the two would most probably
    /// meet; null without a value, or when no meeting is possible.</summary>
    internal double? Meeting { get; private set; }

    /// <summary>The number of dates read, which is the cost.</summary>
    internal int Dates => _rate.Dates;

    /// <summary>
    /// The expected number of collisions over the approach around the closest one.
    /// </summary>
    /// <param name="first">The first object at the closest approach.</param>
    /// <param name="second">The second object.</param>
    /// <param name="radius">The sum of the two radii, in m.</param>
    /// <param name="before">The seconds before the closest approach that the two-body motion holds for, a burn for instance.</param>
    /// <param name="after">The seconds after it.</param>
    internal static ExpectedCollisions Of(OrbitUncertainty first, OrbitUncertainty second, double radius,
        double before = double.PositiveInfinity, double after = double.PositiveInfinity)
    {
        var collisions = Prepare(first, second, radius, before, after);
        collisions.Integrate();
        return collisions;
    }

    /// <summary>
    /// The same to about 1 % and several times cheaper, for a search that compares its values; null when it could not be computed.
    /// </summary>
    internal static double? Survey(OrbitUncertainty first, OrbitUncertainty second, double radius, double before, double after)
    {
        var collisions = Prepare(first, second, radius, before, after, true);
        collisions.Integrate();
        return collisions.Value;
    }

    /// <summary>
    /// The dates where the two may meet, as <see cref="Of"/> finds them before it integrates.
    /// </summary>
    internal static IReadOnlyList<double> MeetingsOf(OrbitUncertainty first, OrbitUncertainty second, double radius, double before, double after)
    {
        var collisions = Prepare(first, second, radius, before, after);
        return collisions.Meetings(collisions.Scan()).ConvertAll(meeting => meeting.Seconds);
    }

    /// <summary>
    /// The dates read over the approach to look for the meetings.
    /// </summary>
    internal static IReadOnlyList<double> DatesOf(OrbitUncertainty first, OrbitUncertainty second, double radius, double before, double after) =>
        Prepare(first, second, radius, before, after).Scan().ConvertAll(sample => sample.Seconds);

    private static ExpectedCollisions Prepare(OrbitUncertainty first, OrbitUncertainty second, double radius, double before, double after,
        bool survey = false)
    {
        var rate = new CollisionRate(first, second, radius, survey);
        var (farthestBefore, farthestAfter) = Approach(first, second, rate.StraightMeeting());
        return new ExpectedCollisions(rate, System.Math.Min(first.Period, second.Period), -System.Math.Min(farthestBefore, System.Math.Max(before, 0.0)),
            System.Math.Min(farthestAfter, System.Math.Max(after, 0.0)), survey);
    }

    /// <summary>
    /// The seconds from the closest approach back to the farthest point before it, and on to the farthest after it, half an
    /// orbit at most on each side: beyond them is another approach.
    /// </summary>
    /// <param name="first">One object.</param>
    /// <param name="second">The other.</param>
    /// <param name="straight">The seconds from the closest approach to the most probable meeting of a straight motion, which
    /// is in the approach whatever the distance does: two objects that stay together come and go by little, and may well
    /// meet after they have begun to close again.</param>
    private static (double Before, double After) Approach(OrbitUncertainty first, OrbitUncertainty second, double straight)
    {
        const int samples = 120;
        double half = 0.5 * System.Math.Min(first.Period, second.Period);
        var state1 = new double[OrbitUncertainty.Dimension];
        var state2 = new double[OrbitUncertainty.Dimension];
        var derivatives = new double[OrbitUncertainty.Dimension * OrbitUncertainty.Dimension];

        double Farthest(int side)
        {
            bool opens = false;
            for (int k = 1; k <= samples; k++)
            {
                double seconds = half * k / samples;
                if (seconds < side * straight)
                {
                    continue;
                }

                // Whether the distance grows, away from the closest approach
                first.Evaluate(first.Elements, side * seconds, state1, derivatives);
                second.Evaluate(second.Elements, side * seconds, state2, derivatives);
                double opening = 0.0;
                for (int i = 0; i < 3; i++)
                {
                    opening += side * (state2[i] - state1[i]) * (state2[i + 3] - state1[i + 3]);
                }

                if (opens && opening <= 0.0)
                {
                    return seconds;
                }

                opens |= opening > 0.0;
            }

            return half;
        }

        return (Farthest(-1), Farthest(1));
    }

    private void Integrate()
    {
        var scan = Scan();
        var meetings = Meetings(scan);
        if (_unsettled)
        {
            return;
        }

        var panels = new PriorityQueue<Panel, double>();
        double total = 0.0, error = 0.0;
        void Add(Panel panel)
        {
            total += panel.Value;
            error += panel.Error;
            panels.Enqueue(panel, -panel.Error);
        }

        foreach (var (from, to) in Panels(meetings))
        {
            Add(Read(from, to));
            if (_unsettled)
            {
                return;
            }
        }

        int count = panels.Count;
        while (!_unsettled && error > _tolerance * total && count++ < MaximumPanels)
        {
            var widest = panels.Dequeue();
            total -= widest.Value;
            error -= widest.Error;
            double middle = 0.5 * (widest.From + widest.To);
            Add(Read(widest.From, middle));
            Add(Read(middle, widest.To));
        }

        // The sums again, without the rounding of the differences
        total = panels.UnorderedItems.Sum(item => item.Element.Value);
        error = panels.UnorderedItems.Sum(item => item.Element.Error);
        if (_unsettled || !(error <= _largestError * total) && total > 0.0)
        {
            return;
        }

        Value = System.Math.Min(total, 1.0);
        double greatest = 0.0;
        foreach (var meeting in meetings)
        {
            double rate = Rate(meeting.Seconds);
            if (rate > greatest)
            {
                greatest = rate;
                Meeting = meeting.Seconds;
            }
        }
    }

    // A date of the scan: −2 ln, but a constant, of the density of a meeting of the centers, and of one on the sphere
    private readonly record struct Sample(double Seconds, double AtCenter, double AtSphere);

    // A date where the two may meet, the sigma of the density in time around it, and −2 ln of the density on the sphere
    private readonly record struct Candidate(double Seconds, double Width, double AtSphere);

    private double AtSphere(double seconds) => _rate.Read(seconds) + _rate.SquaredDistanceToSphere - _rate.SquaredDistance;

    // The approach read from the closest one outwards
    private List<Sample> Scan()
    {
        var scan = new List<Sample>();
        void Add(double seconds)
        {
            double center = _rate.Read(seconds);
            _rate.Keep(seconds);
            scan.Add(new Sample(seconds, center, center + _rate.SquaredDistanceToSphere - _rate.SquaredDistance));
        }

        foreach (int side in new[] { -1, 1 })
        {
            double limit = side < 0 ? -_before : _after, step = FirstStep * _period;
            for (double seconds = side < 0 ? 0.0 : step; seconds < limit; seconds += step)
            {
                Add(side * seconds);
                step = System.Math.Min(step * Growth, LongestStep * _period);
            }

            if (limit > 0.0)
            {
                Add(side * limit);
            }
        }

        scan.Sort((a, b) => a.Seconds.CompareTo(b.Seconds));
        return scan;
    }

    // The dates where the two most probably meet: one for each least of the scan, and where the relative orbit goes through
    // the sphere when it is larger than the uncertainty
    private List<Candidate> Meetings(List<Sample> scan)
    {
        var meetings = new List<Candidate>();
        void Least(Func<Sample, double> distance, Func<double, double> read, bool crossings)
        {
            for (int i = 0; i < scan.Count; i++)
            {
                double here = distance(scan[i]);
                if (!double.IsFinite(here) || i > 0 && distance(scan[i - 1]) < here || i + 1 < scan.Count && distance(scan[i + 1]) <= here)
                {
                    continue;
                }

                double low = scan[System.Math.Max(i - 1, 0)].Seconds, high = scan[System.Math.Min(i + 1, scan.Count - 1)].Seconds;
                double seconds = Brent.Minimize(read, low, high, 1.0e-7 * (high - low), out double least);
                if (!(least <= here))
                {
                    (seconds, least) = (scan[i].Seconds, here);
                }

                double width = Width(read, seconds, least, high - low);
                meetings.Add(new Candidate(seconds, width, AtSphere(seconds)));
                if (crossings)
                {
                    Cross(meetings, seconds, width);
                }
            }
        }

        Least(sample => sample.AtCenter, _rate.Read, true);
        if (scan.Exists(sample => sample.AtSphere > sample.AtCenter))
        {
            Least(sample => sample.AtSphere, AtSphere, false);
        }

        if (meetings.Count > 0)
        {
            double least = meetings.Min(meeting => meeting.AtSphere);
            meetings.RemoveAll(meeting => meeting.AtSphere > least + Negligible);

            // One of those found twice
            meetings.Sort((a, b) => a.Seconds.CompareTo(b.Seconds));
            for (int i = meetings.Count - 1; i > 0; i--)
            {
                if (meetings[i].Seconds - meetings[i - 1].Seconds < 0.5 * System.Math.Min(meetings[i].Width, meetings[i - 1].Width))
                {
                    meetings.RemoveAt(meetings[i].AtSphere < meetings[i - 1].AtSphere ? i - 1 : i);
                }
            }

            // A date that could not be read, where the two could have met
            for (int i = 0; i < scan.Count; i++)
            {
                _unsettled |= !double.IsFinite(scan[i].AtSphere) && (i > 0 && scan[i - 1].AtSphere < least + Negligible ||
                                                                     i + 1 < scan.Count && scan[i + 1].AtSphere < least + Negligible);
            }
        }
        else
        {
            _unsettled = scan.Count > 0;
        }

        return meetings;
    }

    // Where the relative orbit goes into the sphere and out of it, around its nearest point
    private void Cross(List<Candidate> meetings, double center, double width)
    {
        _rate.Read(center);
        double radius = _rate.Radius;
        if (!_rate.IsSettled || Norm(_rate.Mean[..3]) >= radius)
        {
            return;
        }

        foreach (int side in new[] { -1, 1 })
        {
            _rate.Read(center);
            double inside = center, outside = double.NaN;
            double reach = radius / System.Math.Max(Norm(_rate.Mean[3..]), 1.0e-12), seconds = center + side * reach;
            for (int i = 0; i < 60; i++)
            {
                seconds = System.Math.Clamp(seconds, _before, _after);
                _rate.Read(seconds);
                if (!_rate.IsSettled)
                {
                    break;
                }

                if (Norm(_rate.Mean[..3]) >= radius)
                {
                    outside = seconds;
                }
                else
                {
                    inside = seconds;
                    if (seconds == (side < 0 ? _before : _after))
                    {
                        break;
                    }
                }

                if (!double.IsNaN(outside) && System.Math.Abs(outside - inside) < 0.1 * width)
                {
                    break;
                }

                seconds = double.IsNaN(outside) ? center + 2.0 * (seconds - center) : 0.5 * (inside + outside);
            }

            if (System.Math.Abs(inside - center) > width)
            {
                meetings.Add(new Candidate(inside, width, AtSphere(inside)));
            }
        }
    }

    private static double Norm(ReadOnlySpan<double> vector) =>
        System.Math.Sqrt(vector[0] * vector[0] + vector[1] * vector[1] + vector[2] * vector[2]);

    // The sigma of a density in time: where −2 ln of it is 1 above its least
    private double Width(Func<double, double> read, double seconds, double least, double longest)
    {
        double step = 1.0e-3 * longest, shortest = ShortestWidth * longest;
        for (int i = 0; i < 40; i++)
        {
            double rise = 0.5 * (read(System.Math.Min(seconds + step, _after)) + read(System.Math.Max(seconds - step, _before))) - least;
            if (!(rise <= 4.0))
            {
                step /= double.IsFinite(rise) ? System.Math.Sqrt(rise) : 8.0;
            }
            else if (rise < 0.01)
            {
                if (step >= longest)
                {
                    return longest;
                }

                step = System.Math.Min(step * (rise > 1.0e-6 ? System.Math.Sqrt(1.0 / rise) : 8.0), longest);
            }
            else
            {
                return System.Math.Max(step / System.Math.Sqrt(rise), shortest);
            }

            if (!(step > shortest))
            {
                break;
            }
        }

        return System.Math.Max(step, shortest);
    }

    // The approach cut at each meeting and around it, without what is too far from all of them to add anything: between two
    // cuts the density has no greatest, so that of the ends bounds it
    private List<(double From, double To)> Panels(List<Candidate> meetings)
    {
        if (meetings.Count == 0)
        {
            return [];
        }

        double least = meetings.Min(meeting => meeting.AtSphere);
        var cuts = new SortedDictionary<double, bool>();
        void Cut(double seconds)
        {
            double distance = AtSphere(seconds);
            cuts[seconds] = !double.IsFinite(distance) || distance < least + Negligible;
        }

        Cut(_before);
        foreach (var (seconds, width, _) in meetings)
        {
            cuts[seconds] = true;
            foreach (int side in new[] { -1, 1 })
            {
                for (double offset = Reach * width;; offset *= 3.0)
                {
                    double cut = seconds + side * offset;
                    if (cut <= _before || cut >= _after)
                    {
                        break;
                    }

                    Cut(cut);
                    if (!cuts[cut])
                    {
                        break;
                    }
                }
            }
        }

        Cut(_after);
        var panels = new List<(double From, double To)>();
        (double Seconds, bool Counts) from = (double.NaN, false);
        foreach (var (to, counts) in cuts)
        {
            if ((from.Counts || counts) && to > from.Seconds)
            {
                panels.Add((from.Seconds, to));
            }

            from = (to, counts);
        }

        return panels;
    }

    private readonly record struct Panel(double From, double To, double Value, double Error);

    // The integral over a panel by the 21 points of Gauss and Kronrod, its error from the 10 of Gauss within them
    private Panel Read(double from, double to)
    {
        double half = 0.5 * (to - from), middle = 0.5 * (to + from), kronrod = 0.0, gauss = 0.0;
        Span<double> values = stackalloc double[21];
        for (int i = 0; i < 21; i++)
        {
            int k = i <= 10 ? i : 20 - i;
            double abscissa = i <= 10 ? -KronrodAbscissas[k] : KronrodAbscissas[k];
            values[i] = Rate(middle + half * abscissa);
            kronrod += KronrodWeights[k] * values[i];
            if (k % 2 == 1)
            {
                gauss += GaussWeights[k / 2] * values[i];
            }
        }

        double mean = 0.5 * kronrod, spread = 0.0;
        for (int i = 0; i < 21; i++)
        {
            spread += KronrodWeights[i <= 10 ? i : 20 - i] * System.Math.Abs(values[i] - mean);
        }

        double difference = System.Math.Abs(kronrod - gauss);
        double error = spread > 0.0 ? spread * System.Math.Min(1.0, System.Math.Pow(200.0 * difference / spread, 1.5)) : difference;
        return new Panel(from, to, half * kronrod, half * error);
    }

    private double Rate(double seconds)
    {
        _rate.Read(seconds);
        _unsettled |= !_rate.IsSettled;
        return _rate.IsSettled && _rate.SquaredDistanceToSphere < 1400.0 ? _rate.Flow() : 0.0;
    }

    private static readonly double[] KronrodAbscissas =
    [
        0.995657163025808080735527280689003, 0.973906528517171720077964012084452, 0.930157491355708226001207180059508,
        0.865063366688984510732096688423493, 0.780817726586416897063717578345042, 0.679409568299024406234327365114874,
        0.562757134668604683339000099272694, 0.433395394129247190799265943165784, 0.294392862701460198131126603103866,
        0.148874338981631210884826001129720, 0.0
    ];

    private static readonly double[] KronrodWeights =
    [
        0.011694638867371874278064396062192, 0.032558162307964727478818972459390, 0.054755896574351996031381300244580,
        0.075039674810919952767043140916190, 0.093125454583697605535065465083366, 0.109387158802297641899210590325805,
        0.123491976262065851077958109585166, 0.134709217311473325928054001771707, 0.142775938577060080797094273138717,
        0.147739104901338491374841515972068, 0.149445554002916905664936468389821
    ];

    private static readonly double[] GaussWeights =
    [
        0.066671344308688137593568809893332, 0.149451349150580593145871339694481, 0.219086362515982043995534934228163,
        0.269266719309996355091226921569469, 0.295524224714752870173815619188769
    ];
}
