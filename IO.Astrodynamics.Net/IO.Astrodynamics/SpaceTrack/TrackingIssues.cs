// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// What makes the orbit of an object of a CDM doubtful, by the limits of the NASA Conjunction Assessment and Collision Avoidance
/// Best Practices Handbook, revision 2, volume 2, appendix P.
/// </summary>
[Flags]
public enum TrackingIssues
{
    /// <summary>No limit is passed, among the values the CDM holds.</summary>
    None = 0,

    /// <summary>The encounter is later after the last observation than the time span of the observations used
    /// (<c>ACTUAL_OD_SPAN</c>): the CDM is not a basis for a maneuver.</summary>
    LastObservationTooOld = 1,

    /// <summary>Fewer than 80 % of the residuals were accepted (<c>RESIDUALS_ACCEPTED</c>): to be looked at.</summary>
    FewResidualsAccepted = 2,

    /// <summary>The weighted residual (<c>WEIGHTED_RMS</c>) is above 1.5 for a payload, 2 for a rocket body, 5 for a debris or an
    /// object of another type or without one: to be looked at.</summary>
    HighWeightedRms = 4
}
