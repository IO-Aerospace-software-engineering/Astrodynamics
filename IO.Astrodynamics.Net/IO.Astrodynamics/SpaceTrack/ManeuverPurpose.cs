// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// Why a maneuver is made, <c>USER_DEFINED_MAN_PURPOSE</c> of a maneuver notification: the 17 values of the Spaceflight Safety
/// Handbook of space-track.org (version 1.7, April 2023). <see cref="SpaceTrackCodes"/> gives the code of each.
/// </summary>
public enum ManeuverPurpose
{
    /// <summary><c>AEROBRAKE</c>: braking in the atmosphere.</summary>
    Aerobraking,

    /// <summary><c>ATT_ADJUST</c>: an attitude adjustment.</summary>
    AttitudeAdjustment,

    /// <summary><c>COLA</c>: a collision avoidance, whose notification gives the date of the encounter avoided.</summary>
    CollisionAvoidance,

    /// <summary><c>DEORBIT</c>: a deorbit.</summary>
    Deorbit,

    /// <summary><c>DISPOSAL</c>: the move to a disposal orbit.</summary>
    Disposal,

    /// <summary><c>FLYBY_TARG</c>: the targeting of a flyby.</summary>
    FlybyTargeting,

    /// <summary><c>LEOP</c>: the launch and early orbit phase.</summary>
    LaunchAndEarlyOrbit,

    /// <summary><c>MNVR_CLEANUP</c>: the correction of a previous maneuver.</summary>
    ManeuverCleanup,

    /// <summary><c>MASS_ADJUST</c>: a mass adjustment.</summary>
    MassAdjustment,

    /// <summary><c>TRIM</c>: a trim.</summary>
    Trim,

    /// <summary><c>OTHER</c>: another purpose.</summary>
    Other,

    /// <summary><c>PER_RED</c>: a period reduction.</summary>
    PeriodReduction,

    /// <summary><c>RELOCATION</c>: the move to another station.</summary>
    Relocation,

    /// <summary><c>SCI_OBJ</c>: a scientific objective.</summary>
    ScienceObjective,

    /// <summary><c>SPIN_RATE_ADJUST</c>: a spin rate adjustment.</summary>
    SpinRateAdjustment,

    /// <summary><c>SK</c>: station keeping.</summary>
    StationKeeping,

    /// <summary><c>TRAJ_CORR</c>: a trajectory correction.</summary>
    TrajectoryCorrection
}
