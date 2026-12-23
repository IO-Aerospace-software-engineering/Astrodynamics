// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.Maneuver;

/// <summary>
/// The axes the components of a delta-V are given on. The local axes are defined by the inertial position r and velocity v
/// at the burn, about the centre of the orbit.
/// </summary>
public enum DeltaVAxes
{
    /// <summary>The axes of the ICRF, <see cref="Frames.Frame.ICRF"/>.</summary>
    Icrf,

    /// <summary>
    /// Radial, transverse, normal (CCSDS <c>RTN</c>, <c>RSW</c>, <c>RSW_INERTIAL</c> or <c>RSW_ROTATING</c>, one vector whether the
    /// axes turn or not): R = r / |r|, N = (r × v) / |r × v|, T = N × R, the
    /// velocity of a circular orbit.
    /// </summary>
    Rtn,

    /// <summary>
    /// Along the velocity (CCSDS <c>TNW</c>, <c>TNW_INERTIAL</c> or <c>TNW_ROTATING</c>): T = v / |v|, W = (r × v) / |r × v| normal to the orbit, N = W × T in the plane
    /// of the orbit, toward the centre on a circular orbit.
    /// </summary>
    Tnw,

    /// <summary>
    /// Axes the library does not convert: a rotating frame, such as an Earth-fixed one, or one it does not know. The
    /// components are those of the source, unturned.
    /// </summary>
    Other
}
