// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// An estimate of the expected number of collisions a hundred times cheaper, for the searches of a maximum: at each date
/// where the two may meet, the encounter as a straight one (<see cref="StraightEncounter"/>), times what the real motion
/// makes the meeting last longer. <see cref="ExpectedCollisions"/> alone gives a value.
/// </summary>
internal sealed class ApproximateCollisions
{
    // The steps to a most probable meeting, and the part of its width it is found to
    private const int MaximumSteps = 15;
    private const double Tolerance = 1.0e-5;

    // The estimate of a meeting that lasts longer than this many times a straight one is no better than that
    private const double LongestMeeting = 10.0;

    private readonly double _radius;
    private readonly double _before;
    private readonly double _after;
    private readonly CancellationToken _cancellation;
    private readonly List<double> _starts = [];

    /// <summary>
    /// Prepares the estimates of an approach.
    /// </summary>
    /// <param name="radius">The sum of the two radii, in m.</param>
    /// <param name="before">The seconds before the closest approach that the two-body motion holds for.</param>
    /// <param name="after">The seconds after it.</param>
    /// <param name="cancellation">Stops an estimate.</param>
    internal ApproximateCollisions(double radius, double before, double after, CancellationToken cancellation = default)
    {
        _radius = radius;
        _before = before;
        _after = after;
        _cancellation = cancellation;
    }

    /// <summary>
    /// Scans the approach for the meetings of a pair, and keeps the dates of those that the known dates do not lead to.
    /// </summary>
    internal void Learn(OrbitUncertainty first, OrbitUncertainty second)
    {
        var known = Meetings(new CollisionRate(first, second, _radius), _starts).ToList();
        foreach (double meeting in ExpectedCollisions.MeetingsOf(first, second, _radius, _before, _after, _cancellation))
        {
            if (!known.Exists(other => System.Math.Abs(other.Seconds - meeting) < other.Width))
            {
                _starts.Add(meeting);
            }
        }
    }

    /// <summary>The estimate from the dates learnt: the sum over the meetings, and the greatest of them.</summary>
    internal (double Value, StraightEncounter Main) Of(OrbitUncertainty first, OrbitUncertainty second) => Of(first, second, _starts);

    /// <summary>The estimate from the dates given.</summary>
    internal (double Value, StraightEncounter Main) Of(OrbitUncertainty first, OrbitUncertainty second, IReadOnlyList<double> starts)
    {
        double sum = 0.0, greatest = 0.0;
        StraightEncounter main = default;
        foreach (var (_, width, encounter) in Meetings(new CollisionRate(first, second, _radius), starts))
        {
            double value = encounter.Probability(_radius) * width * System.Math.Sqrt(encounter.Stiffness);
            sum += value;
            if (value >= greatest)
            {
                (greatest, main) = (value, encounter);
            }
        }

        return (sum, main);
    }

    // The most probable meetings from each start, by Newton's method on the slope of the distance, each found once
    private IEnumerable<(double Seconds, double Width, StraightEncounter Encounter)> Meetings(CollisionRate rate, IReadOnlyList<double> starts)
    {
        var found = new List<(double Seconds, double Width)>();
        foreach (double start in starts)
        {
            _cancellation.ThrowIfCancellationRequested();
            double seconds = start, previousSeconds = double.NaN, previousSlope = double.NaN;
            StraightEncounter? settled = null;
            rate.Restart();
            for (int i = 0; i < MaximumSteps; i++)
            {
                rate.Read(seconds);
                settled = rate.Straight();
                if (settled is not { } encounter)
                {
                    break;
                }

                double curvature = (encounter.Slope - previousSlope) / (seconds - previousSeconds);
                double move = -encounter.Slope / (curvature > 0.1 * encounter.Stiffness ? curvature : encounter.Stiffness);
                double next = System.Math.Clamp(seconds + move, -_before, _after);
                if (!(System.Math.Abs(next - seconds) * System.Math.Sqrt(encounter.Stiffness) > Tolerance))
                {
                    break;
                }

                (previousSeconds, previousSlope, seconds) = (seconds, encounter.Slope, next);
            }

            if (settled is not { Stiffness: > 0.0 } meeting || found.Exists(other => System.Math.Abs(other.Seconds - seconds) < 0.5 * other.Width))
            {
                continue;
            }

            // How long the meeting lasts, from the slope beside it
            double straight = 1.0 / System.Math.Sqrt(meeting.Stiffness);
            rate.Read(seconds + 0.5 * straight);
            double rise = rate.Straight() is { } beside ? (beside.Slope - meeting.Slope) / (0.5 * straight) : meeting.Stiffness;
            double width = System.Math.Min(rise > 0.0 ? 1.0 / System.Math.Sqrt(rise) : double.PositiveInfinity, LongestMeeting * straight);
            found.Add((seconds, width));
            yield return (seconds, width, meeting);
        }
    }
}
