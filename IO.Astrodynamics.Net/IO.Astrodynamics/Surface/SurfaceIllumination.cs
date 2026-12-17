// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Surface;

/// <summary>
/// The illumination angles at a point of a body's surface, as CSPICE's <c>ilumin_c</c> gives them
/// (<see cref="Body.CelestialBody.GetIllumination"/>, <see cref="SurfacePoint.GetIllumination"/>; #999). Radians.
/// </summary>
/// <remarks>A result of the library, built by it only.</remarks>
public sealed record SurfaceIllumination
{
    internal SurfaceIllumination(double phase, double incidence, double emission, in Time targetEpoch, in Vector3 observerToPoint)
    {
        Phase = phase;
        Incidence = incidence;
        Emission = emission;
        TargetEpoch = targetEpoch;
        ObserverToPoint = observerToPoint;
    }

    /// <summary>The angle between the directions of the source and of the observer seen from the point, rad, in [0, π].</summary>
    public double Phase { get; }

    /// <summary>The angle between the outward normal of the ellipsoid at the point and the direction of the source, rad, in
    /// [0, π]: above π/2 on the night side.</summary>
    public double Incidence { get; }

    /// <summary>The angle between the outward normal of the ellipsoid at the point and the direction of the observer, rad,
    /// in [0, π]: above π/2 where the observer is below the local horizon.</summary>
    public double Emission { get; }

    /// <summary>The epoch at which the body is read: the observer's epoch minus the light time from the point (plus it for
    /// a transmission correction), <c>ilumin_c</c>'s <c>trgepc</c>; in the scale of the observer's epoch, TDB inside a UTC
    /// leap second (#616, #830).</summary>
    public Time TargetEpoch { get; }

    /// <summary>The vector from the observer to the point in the body-fixed frame at <see cref="TargetEpoch"/>, m:
    /// <c>ilumin_c</c>'s <c>srfvec</c>, the point fixed on the body read at its own light time.</summary>
    public Vector3 ObserverToPoint { get; }
}
