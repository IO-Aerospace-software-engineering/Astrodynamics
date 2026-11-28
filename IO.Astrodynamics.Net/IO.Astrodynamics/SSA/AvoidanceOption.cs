// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// Describes one candidate impulsive avoidance maneuver and the encounter that would result after applying it.
/// </summary>
/// <remarks>
/// A result of the library: <see cref="ConjunctionAssessment.EvaluateAvoidance"/> builds it, its constructors internal (R17 of #668, choice 4, lot L7; public before 11.0.0).
/// </remarks>
public sealed class AvoidanceOption
{
    /// <summary>
    /// Initializes a new avoidance option.
    /// </summary>
    /// <param name="burnEpoch">Epoch at which the maneuver would be executed.</param>
    /// <param name="deltaVInertial">Impulsive maneuver vector in the inertial frame.</param>
    /// <param name="fuelCostEstimateKilograms">Estimated fuel cost associated with the maneuver.</param>
    /// <param name="fuelAvailableKilograms">The fuel of the spacecraft's own tanks at the burn.</param>
    /// <param name="postManeuverEncounter">Encounter produced by reanalyzing the post-maneuver state.</param>
    /// <param name="rankingScore">Internal ranking score used to sort candidate maneuvers. Lower is better.</param>
    internal AvoidanceOption(
        Time burnEpoch,
        Vector3 deltaVInertial,
        double fuelCostEstimateKilograms,
        double fuelAvailableKilograms,
        EncounterCase postManeuverEncounter,
        double rankingScore)
    {
        BurnEpoch = burnEpoch;
        DeltaVInertial = deltaVInertial;
        FuelCostEstimateKilograms = fuelCostEstimateKilograms;
        FuelAvailableKilograms = fuelAvailableKilograms;
        PostManeuverEncounter = postManeuverEncounter ?? throw new ArgumentNullException(nameof(postManeuverEncounter));
        RankingScore = rankingScore;
    }

    /// <summary>
    /// Gets the epoch at which the maneuver would be executed.
    /// </summary>
    public Time BurnEpoch { get; }

    /// <summary>
    /// Gets the inertial impulsive maneuver vector.
    /// </summary>
    public Vector3 DeltaVInertial { get; }

    /// <summary>
    /// Gets the estimated fuel required by the maneuver, in kilograms: m0 (1 − exp(−Δv / (Isp g0))), m0 the mass at the burn
    /// and Isp that of every engine fired together (<see cref="Body.Spacecraft.Spacecraft.GetTotalIsp"/>). 0 for a spacecraft
    /// without an engine: without an engine the fuel is not estimated, and the option is never judged on its fuel
    /// (decision 117 of #668).
    /// </summary>
    public double FuelCostEstimateKilograms { get; }

    /// <summary>
    /// Gets the fuel of the protected spacecraft's own tanks at the burn, in kilograms, summed over its tanks (the child
    /// spacecraft's aside): after the burns of its maneuver plan executed before the burn, none after; the tanks' sum
    /// exactly when no burn of the plan follows the burn. The option is infeasible when
    /// <see cref="FuelCostEstimateKilograms"/> exceeds it: it ranks after every feasible option, and on the propagated
    /// paths its trial spacecraft spends the fuel on board only, never lighter than its mass without fuel (dry, payloads
    /// and child); the two-body trial keeps the dry mass (#838) (#801 part 2, decision 116 of #668, decided by
    /// S. Guillet, 2026-11-28).
    /// </summary>
    public double FuelAvailableKilograms { get; }

    /// <summary>
    /// Gets the encounter that remains after the maneuver is applied and the case is reanalyzed.
    /// </summary>
    public EncounterCase PostManeuverEncounter { get; }

    /// <summary>
    /// Gets the internal ranking score used to sort options. Lower values indicate a better candidate.
    /// </summary>
    public double RankingScore { get; }

    /// <summary>
    /// Gets how the trajectory of the option after its burn was computed: propagated with the force model of the protected
    /// participant, or its two-body orbit when the participant has no numerical propagation. Set by
    /// <see cref="ConjunctionAssessment.EvaluateAvoidance"/>: <see cref="TrajectorySource.Propagated"/> or
    /// <see cref="TrajectorySource.TwoBody"/> (<c>AvoidanceTrajectory</c> before 11.0.0, R17 of #668);
    /// <see cref="TrajectorySource.TwoBody"/> unless set.
    /// </summary>
    public TrajectorySource Trajectory { get; internal init; } = TrajectorySource.TwoBody;
}
