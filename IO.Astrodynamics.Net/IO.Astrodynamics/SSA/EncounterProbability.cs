// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Collections.Generic;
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
    private readonly OrbitUncertainty _orbit1;
    private readonly OrbitUncertainty _orbit2;

    /// <summary>
    /// Prepares the probabilities of an encounter.
    /// </summary>
    /// <param name="state1">The state of object 1 at the closest approach.</param>
    /// <param name="covariance1">Its covariance, null when it is unknown; that of the state is not read.</param>
    /// <param name="state2">The state of object 2.</param>
    /// <param name="covariance2">Its covariance, null when it is unknown.</param>
    /// <param name="radius">The sum of the two radii, in m.</param>
    /// <param name="burns">The dates of the burns of either object, in any order; null for none.</param>
    internal EncounterProbability(StateVector state1, in Matrix? covariance1, StateVector state2, in Matrix? covariance2, double radius,
        IEnumerable<Time> burns = null)
    {
        (_epoch, _radius) = (state1.Epoch, radius);
        HasFirst = covariance1.HasValue;
        HasSecond = covariance2.HasValue;
        bool remediated1 = false, remediated2 = false;
        _orbit1 = covariance1 is { } known1 ? OrbitUncertainty.FromState(state1, known1, out remediated1) : OrbitUncertainty.FromState(state1);
        _orbit2 = covariance2 is { } known2 ? OrbitUncertainty.FromState(state2, known2, out remediated2) : OrbitUncertainty.FromState(state2);
        Remediated = remediated1 || remediated2;

        // The two-body motion holds up to the nearest burn on each side
        _before = _after = double.PositiveInfinity;
        foreach (var burn in burns ?? [])
        {
            double seconds = (burn - state1.Epoch).TotalSeconds;
            _after = seconds > 0.0 ? System.Math.Min(_after, seconds) : _after;
            _before = seconds <= 0.0 ? System.Math.Min(_before, -seconds) : _before;
        }
    }

    private bool HasFirst { get; }

    private bool HasSecond { get; }

    /// <summary>Whether the covariance of object 1 alone, or that of object 2 alone, is known.</summary>
    internal bool IsSingle => HasFirst ^ HasSecond;

    /// <summary>Whether a covariance that the rounding of its terms had made negative was clipped.</summary>
    internal bool Remediated { get; }

    /// <summary>
    /// The probability and the date of the most probable meeting: the expected number of collisions when both covariances
    /// are known, the greatest that any uncertainty of the other object along a line can give when one alone is; no
    /// probability without any, or when it could not be computed.
    /// </summary>
    internal (double? Probability, Time? MostProbableMeeting) Compute()
    {
        if (!HasFirst && !HasSecond || _orbit1 is null || _orbit2 is null || !double.IsFinite(_radius))
        {
            return (null, null);
        }

        if (_radius <= 0.0)
        {
            return (0.0, null);
        }

        var collisions = HasFirst && HasSecond ? ExpectedCollisions.Of(_orbit1, _orbit2, _radius, _before, _after)
            : HasFirst ? new UnknownUncertaintySearch(_orbit1, _orbit2, _radius, _before, _after).Run()
            : new UnknownUncertaintySearch(_orbit2, _orbit1, _radius, _before, _after).Run();
        return (collisions.Value, collisions.Meeting is { } seconds ? Shifted(_epoch, seconds) : null);
    }

    /// <summary>
    /// The greatest expected number of collisions when the sigmas of each object are divided, by a factor of its own, by up
    /// to a reduction; never below the probability, null when it is null, when a covariance is unknown or when the search could
    /// not read a part of what it compares.
    /// </summary>
    internal double? ScaledMaximum(double maximumReduction)
    {
        if (!HasFirst || !HasSecond || Compute().Probability is not { } probability)
        {
            return null;
        }

        if (probability >= 1.0 || _radius <= 0.0)
        {
            return probability;
        }

        return new ScaledMaximumSearch(_orbit1, _orbit2, _radius, _before, _after).Run(maximumReduction) is { } greatest
            ? System.Math.Max(probability, greatest)
            : null;
    }

    // Elapsed seconds after an epoch, in its scale, across a leap second too
    private static Time Shifted(in Time epoch, double seconds) =>
        ConjunctionAssessment.LeapSecondLabel(epoch.ConvertTo(TimeScale.TAI).AddSeconds(seconds), epoch.Scale);
}
