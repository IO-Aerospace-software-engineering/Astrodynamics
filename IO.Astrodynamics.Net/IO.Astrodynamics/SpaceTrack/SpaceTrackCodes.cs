// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// The codes that a maneuver notification holds for a <see cref="ManeuverPurpose"/> and a <see cref="ManeuverStatus"/>.
/// </summary>
public static class SpaceTrackCodes
{
    private static readonly (ManeuverPurpose Value, string Code)[] Purposes =
    [
        (ManeuverPurpose.Aerobraking, "AEROBRAKE"), (ManeuverPurpose.AttitudeAdjustment, "ATT_ADJUST"),
        (ManeuverPurpose.CollisionAvoidance, "COLA"), (ManeuverPurpose.Deorbit, "DEORBIT"), (ManeuverPurpose.Disposal, "DISPOSAL"),
        (ManeuverPurpose.FlybyTargeting, "FLYBY_TARG"), (ManeuverPurpose.LaunchAndEarlyOrbit, "LEOP"),
        (ManeuverPurpose.ManeuverCleanup, "MNVR_CLEANUP"), (ManeuverPurpose.MassAdjustment, "MASS_ADJUST"),
        (ManeuverPurpose.Trim, "TRIM"), (ManeuverPurpose.Other, "OTHER"), (ManeuverPurpose.PeriodReduction, "PER_RED"),
        (ManeuverPurpose.Relocation, "RELOCATION"), (ManeuverPurpose.ScienceObjective, "SCI_OBJ"),
        (ManeuverPurpose.SpinRateAdjustment, "SPIN_RATE_ADJUST"), (ManeuverPurpose.StationKeeping, "SK"),
        (ManeuverPurpose.TrajectoryCorrection, "TRAJ_CORR")
    ];

    private static readonly (ManeuverStatus Value, string Code)[] Statuses =
    [
        (ManeuverStatus.Predicted, "PREDICTED"), (ManeuverStatus.Determined, "DETERMINED"), (ManeuverStatus.Cancelled, "CANCELLED")
    ];

    /// <summary>The code of a purpose, such as <c>COLA</c>.</summary>
    /// <param name="purpose">The purpose.</param>
    /// <returns>The code.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="purpose"/> is not one of the enumeration.</exception>
    public static string ToCode(this ManeuverPurpose purpose) => CodeOf(Purposes, purpose, nameof(purpose));

    /// <summary>The code of a status, such as <c>PREDICTED</c>.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The code.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="status"/> is not one of the enumeration.</exception>
    public static string ToCode(this ManeuverStatus status) => CodeOf(Statuses, status, nameof(status));

    /// <summary>The purpose of a code, in any letter case.</summary>
    /// <param name="code">The code.</param>
    /// <param name="purpose">The purpose.</param>
    /// <returns>Whether the code is one of the service.</returns>
    public static bool TryParsePurpose(string? code, out ManeuverPurpose purpose) => TryFind(Purposes, code, out purpose);

    /// <summary>The status of a code, in any letter case.</summary>
    /// <param name="code">The code.</param>
    /// <param name="status">The status.</param>
    /// <returns>Whether the code is one of the service.</returns>
    public static bool TryParseStatus(string? code, out ManeuverStatus status) => TryFind(Statuses, code, out status);

    /// <summary>The codes of the purposes, for a message.</summary>
    internal static IEnumerable<string> PurposeCodes => Purposes.Select(p => p.Code);

    /// <summary>The codes of the statuses, for a message.</summary>
    internal static IEnumerable<string> StatusCodes => Statuses.Select(s => s.Code);

    private static string CodeOf<T>((T Value, string Code)[] codes, T value, string parameter) where T : struct, Enum
    {
        foreach (var known in codes)
        {
            if (EqualityComparer<T>.Default.Equals(known.Value, value))
            {
                return known.Code;
            }
        }

        throw new ArgumentOutOfRangeException(parameter, value, "The value is not one of the enumeration.");
    }

    private static bool TryFind<T>((T Value, string Code)[] codes, string? code, out T value) where T : struct, Enum
    {
        foreach (var known in codes)
        {
            if (string.Equals(known.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                value = known.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}
