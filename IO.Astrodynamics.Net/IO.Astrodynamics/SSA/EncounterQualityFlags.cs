// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// Flags that describe data quality issues or applicability warnings attached to an encounter.
/// </summary>
[Flags]
public enum EncounterQualityFlags
{
    /// <summary>
    /// No quality issue was detected.
    /// </summary>
    None = 0,

    /// <summary>
    /// The protected object covariance was unavailable at analysis time.
    /// </summary>
    MissingProtectedCovariance = 1 << 0,

    /// <summary>
    /// The secondary object covariance was unavailable at analysis time.
    /// </summary>
    MissingSecondaryCovariance = 1 << 1,

    /// <summary>
    /// No collision-probability covariance product could be constructed.
    /// </summary>
    CovarianceUnavailable = 1 << 2,

    /// <summary>
    /// The encounter-plane covariance required numerical remediation before risk evaluation, or the initial covariance of
    /// a participant, not positive semi-definite (as from rounded values), was remediated by eigenvalue clipping before
    /// its propagation to the encounter.
    /// </summary>
    CovarianceRemediated = 1 << 3,

    /// <summary>
    /// A participant had no covariance at the encounter epoch, and the covariance of its initial state, used
    /// instead, is older than <see cref="ConjunctionAnalysisOptions.StaleCovarianceThreshold"/> (60 s by default).
    /// That covariance is not propagated: it is held fixed in the RTN frame. See the <see cref="ParticipantCovariance.Age"/>
    /// of <see cref="EncounterState.ProtectedCovariance"/> and <see cref="EncounterState.SecondaryCovariance"/>.
    /// </summary>
    StaleCovarianceUsed = 1 << 4,

    /// <summary>
    /// A slow or a long encounter, that a straight relative motion does not describe: the relative speed is below
    /// <see cref="ConjunctionAnalysisOptions.LowRelativeSpeedThresholdMetersPerSecond"/>, or the encounter arc
    /// θ = n (R + 3 σ_v) / v_rel is at or above <see cref="ConjunctionAnalysisOptions.EncounterArcThresholdRadians"/>
    /// (#403). The probability takes the real motion since 13.11.0 (#1137) and is right there too: this flag describes the
    /// encounter, and says nothing against its probability. It is removed in 14.0.0.
    /// </summary>
    LowRelativeVelocityEncounter = 1 << 5,

    /// <summary>
    /// The covariance of one participant alone is known, so the probability is the greatest one that an uncertainty of the
    /// other along a line can give (<see cref="CollisionProbability.FrisbeeMax"/>).
    /// </summary>
    SingleCovarianceMaximumPcUsed = 1 << 6,

    /// <summary>
    /// The covariance of a participant was propagated to the encounter epoch (<see cref="CovarianceSource.Propagated"/>)
    /// past the domain where the positions stay Gaussian: its non-linearity index
    /// (<see cref="ParticipantCovariance.NonlinearityIndex"/>) exceeds
    /// <see cref="ConjunctionAnalysisOptions.NonlinearityIndexThreshold"/>. The probability takes the uncertainty in orbital
    /// elements, which follows that bend (since 13.11.0, #1137); the sigmas and the covariance at the encounter do not.
    /// </summary>
    NonlinearCovariancePropagation = 1 << 7,

    /// <summary>
    /// The window holds no close approach (no zero of the range rate from negative to positive that the search finds), and
    /// <c>Analyze</c> and <c>Screen</c> return the closest window end, the
    /// absolute minimum of the distance over the window (CSPICE's <c>ABSMIN</c>), where the range rate is in general not
    /// zero: the objects are still closing at the end or receding from the start, and their closest approach lies outside
    /// the window. Widen the window to find it. <c>AnalyzeAll</c> lists no such encounter. Before 11.0.0 the sampled path
    /// returned the window midpoint unflagged, and the search on two propagations the end where the distance grows into the
    /// window (#621, decided by S. Guillet, 2026-11-17). Not raised for a close approach the search finds on an end: the
    /// sampled path returns the tick nearer the range-rate zero (#624), a window end for a zero in the half-tick next to it
    /// or exactly on it, an encounter the window holds, unflagged and listed by <c>AnalyzeAll</c> (a TCA equal to a window
    /// end was flagged in the previews of 11.0.0, adversarial review of #621). Raised too on the
    /// <see cref="AvoidanceOption.MitigatedEncounter"/> of an avoidance option whose burn carries its TCA past an end of the
    /// window, whatever the other approaches of the window (#1093).
    /// </summary>
    TcaAtWindowEnd = 1 << 8
}
