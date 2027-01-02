// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Collections.Generic;
using System.Threading;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// Two objects at their closest approach and what is known of their orbits: what the probabilities of an encounter are
/// computed from, whichever entry point asks for them.
/// </summary>
/// <remarks>
/// The two states are at one instant, in one inertial frame and about one center, each covariance in that frame. Around the
/// encounter each object moves on its two-body orbit, and not across a burn.
/// </remarks>
internal sealed class EncounterProbability
{
    private readonly Time _epoch;
    private readonly double _radius;
    private readonly double _before;
    private readonly double _after;
    private readonly double _miss;
    private readonly double _farthestSingle;
    private readonly OrbitUncertainty _orbit1;
    private readonly OrbitUncertainty _orbit2;

    /// <summary>
    /// Prepares the probabilities of an encounter.
    /// </summary>
    /// <param name="pair">The states of the two objects at the closest approach, and their uncertainty.</param>
    /// <param name="radius">The sum of the two radii, in m.</param>
    /// <param name="burns">The dates of the burns of either object, in any order; null for none.</param>
    /// <param name="farthestSingle">The distance of the two, in m, beyond which the greatest probability that one covariance alone
    /// allows is not computed (<see cref="ConjunctionAnalysisOptions.SingleCovarianceMaximumDistanceMeters"/>).</param>
    internal EncounterProbability(PairUncertainty pair, double radius, IEnumerable<Time> burns = null,
        double farthestSingle = double.PositiveInfinity)
    {
        (_epoch, _radius) = (pair.State1.Epoch, radius);
        (_miss, _farthestSingle) = ((pair.State2.Position - pair.State1.Position).Magnitude(), farthestSingle);
        HasFirst = pair.Covariance1.HasValue;
        HasSecond = pair.Covariance2.HasValue;
        bool remediated1 = false, remediated2 = false;
        _orbit1 = pair.Covariance1 is { } known1
            ? OrbitUncertainty.FromState(pair.State1, known1, out remediated1, pair.Shared1)
            : OrbitUncertainty.FromState(pair.State1);
        _orbit2 = pair.Covariance2 is { } known2
            ? OrbitUncertainty.FromState(pair.State2, known2, out remediated2, pair.Shared2)
            : OrbitUncertainty.FromState(pair.State2);
        Remediated = remediated1 || remediated2;

        // The two-body motion holds up to the nearest burn on each side
        _before = _after = double.PositiveInfinity;
        foreach (var burn in burns ?? [])
        {
            double seconds = (burn - pair.State1.Epoch).TotalSeconds;
            _after = seconds > 0.0 ? System.Math.Min(_after, seconds) : _after;
            _before = seconds <= 0.0 ? System.Math.Min(_before, -seconds) : _before;
        }
    }

    // The same encounter, with another radius
    private EncounterProbability(EncounterProbability encounter, double radius)
    {
        (_epoch, _radius, _before, _after) = (encounter._epoch, radius, encounter._before, encounter._after);
        (_miss, _farthestSingle) = (encounter._miss, encounter._farthestSingle);
        (_orbit1, _orbit2) = (encounter._orbit1, encounter._orbit2);
        (HasFirst, HasSecond, Remediated) = (encounter.HasFirst, encounter.HasSecond, encounter.Remediated);
    }

    private bool HasFirst { get; }

    private bool HasSecond { get; }

    /// <summary>Whether the covariance of object 1 alone, or that of object 2 alone, is known.</summary>
    internal bool IsSingle => HasFirst ^ HasSecond;

    /// <summary>Whether one covariance alone is known and the two pass farther from each other than its greatest probability is
    /// asked for: there is no probability then.</summary>
    internal bool IsBeyondSingleDistance => IsSingle && _miss > _farthestSingle;

    /// <summary>Whether a covariance that the rounding of its terms had made negative was clipped.</summary>
    internal bool Remediated { get; }

    /// <summary>
    /// The probability and the date of the most probable meeting: the expected number of collisions when both covariances
    /// are known, the greatest that any uncertainty of the other object along a line can give when one alone is; no
    /// probability without any, beyond the distance of a single covariance, or when it could not be computed.
    /// </summary>
    /// <param name="floor">A probability already found elsewhere, for a caller that only looks for a greater one: the search of a single
    /// covariance is given up, and a lower value returned, when it is far below. 0 for the value whatever it is.</param>
    /// <param name="cancellation">Stops the computation.</param>
    internal (double? Probability, Time? MostProbableMeeting) Compute(double floor = 0.0, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!HasFirst && !HasSecond || IsBeyondSingleDistance || _orbit1 is null || _orbit2 is null || !double.IsFinite(_radius))
        {
            return (null, null);
        }

        if (_radius <= 0.0)
        {
            return (0.0, null);
        }

        var collisions = HasFirst && HasSecond ? ExpectedCollisions.Of(_orbit1, _orbit2, _radius, _before, _after, cancellation)
            : HasFirst ? new UnknownUncertaintySearch(_orbit1.Alone(), _orbit2, _radius, _before, _after, cancellation).Run(floor)
            : new UnknownUncertaintySearch(_orbit2.Alone(), _orbit1, _radius, _before, _after, cancellation).Run(floor);
        return (collisions.Value, collisions.Meeting is { } seconds ? Shifted(_epoch, seconds) : null);
    }

    /// <summary>The same encounter when the sum of the two radii is another one, in m.</summary>
    internal EncounterProbability WithRadius(double radius) => new(this, radius);

    /// <summary>
    /// The greatest expected number of collisions when the sigmas of each object are divided, by a factor of its own, by up
    /// to a reduction; never below the probability, null when it is null, when a covariance is unknown or when the search could
    /// not read a part of what it compares.
    /// </summary>
    internal double? ScaledMaximum(double maximumReduction, CancellationToken cancellation = default)
    {
        if (!HasFirst || !HasSecond || Compute(cancellation: cancellation).Probability is not { } probability)
        {
            return null;
        }

        if (probability >= 1.0 || _radius <= 0.0)
        {
            return probability;
        }

        return new ScaledMaximumSearch(_orbit1, _orbit2, _radius, _before, _after, cancellation).Run(maximumReduction) is { } greatest
            ? System.Math.Max(probability, greatest)
            : null;
    }

    // Elapsed seconds after an epoch, in its scale, across a leap second too
    private static Time Shifted(in Time epoch, double seconds) =>
        ConjunctionAssessment.LeapSecondLabel(epoch.ConvertTo(TimeScale.TAI).AddSeconds(seconds), epoch.Scale);
}
