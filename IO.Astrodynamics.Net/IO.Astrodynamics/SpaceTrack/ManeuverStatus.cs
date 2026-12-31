// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// Where a maneuver stands, <c>USER_DEFINED_MAN_STATUS</c> of a maneuver notification. <see cref="SpaceTrackCodes"/> gives the
/// code of each.
/// </summary>
public enum ManeuverStatus
{
    /// <summary><c>PREDICTED</c>: planned.</summary>
    Predicted,

    /// <summary><c>DETERMINED</c>: made and confirmed.</summary>
    Determined,

    /// <summary><c>CANCELLED</c>: called off.</summary>
    Cancelled
}
