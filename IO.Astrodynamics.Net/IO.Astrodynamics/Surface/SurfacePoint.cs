// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Surface;

/// <summary>
/// A point of the surface of a body as an observer finds it at an epoch: the intercept of a ray
/// (<see cref="CelestialBody.Intercept"/>, CSPICE's <c>sincpt_c</c>, #999) or a sub-observer point (#996). The point lies
/// on the shape of the body, the ellipsoid of its radii; its geodetic coordinates are on a datum, which
/// <see cref="Planetodetic"/> carries (#995): on WGS84, the default datum of the Earth, a point of the Earth's shape has
/// an altitude of −0.400 m at the equator to −0.414 m at the poles.
/// </summary>
/// <remarks>
/// A result of the library, built by it only. Values in SI units: metres, radians. The vectors are in
/// <see cref="Frame"/>, the body-fixed frame of the body, read at <see cref="TargetEpoch"/>.
/// </remarks>
public sealed record SurfacePoint
{
    internal SurfacePoint(CelestialBody body, ILocalizable observer, in Time epoch, Aberration aberration, in Time targetEpoch,
        in Vector3 position, in Vector3 observerToPoint, ReferenceEllipsoid datum, Vector3? observerPosition = null)
    {
        Body = body ?? throw new ArgumentNullException(nameof(body));
        Observer = observer ?? throw new ArgumentNullException(nameof(observer));
        ArgumentNullException.ThrowIfNull(datum);
        Frame = body.Frame;
        Epoch = epoch;
        Aberration = aberration;
        TargetEpoch = targetEpoch;
        Position = position;
        ObserverToPoint = observerToPoint;
        Range = observerToPoint.Magnitude();
        Planetodetic = datum.ToPlanetodetic(position);
        Planetocentric = Planetocentric.FromBodyFixed(position);
        ObserverAltitude = datum.ToPlanetodetic(observerPosition ?? position - observerToPoint).Altitude;
    }

    /// <summary>The body whose surface holds the point.</summary>
    public CelestialBody Body { get; }

    /// <summary>The body-fixed frame of the point, <see cref="CelestialBody.Frame"/> of <see cref="Body"/>.</summary>
    public Frame Frame { get; }

    /// <summary>The observer.</summary>
    public ILocalizable Observer { get; }

    /// <summary>The observer's epoch.</summary>
    public Time Epoch { get; }

    /// <summary>The aberration correction the point was found with.</summary>
    public Aberration Aberration { get; }

    /// <summary>
    /// The epoch at which the body is read: <see cref="Epoch"/> minus the light time from the point to the observer (plus
    /// it for a transmission correction), <c>sincpt_c</c>'s <c>trgepc</c>; <see cref="Epoch"/> without correction. In the
    /// scale of <see cref="Epoch"/>, but inside a UTC leap second, where no UTC label holds an instant: there TDB (the
    /// leap-second label rule, #616, #830).
    /// </summary>
    public Time TargetEpoch { get; }

    /// <summary>The point in <see cref="Frame"/> at <see cref="TargetEpoch"/>, m, on the ellipsoid of the body's radii.</summary>
    public Vector3 Position { get; }

    /// <summary>
    /// The vector from the observer to the point in <see cref="Frame"/> at <see cref="TargetEpoch"/>, m:
    /// <c>sincpt_c</c>'s <c>srfvec</c>, corrected as the point is. Under a "+S" correction it is the apparent vector, along
    /// the direction the observer sees, which the stellar aberration turns from the geometric one (2.5 km for a GEO):
    /// <see cref="Position"/> − <see cref="ObserverToPoint"/> is then not the observer's position.
    /// </summary>
    public Vector3 ObserverToPoint { get; }

    /// <summary>The distance from the observer to the point, the magnitude of <see cref="ObserverToPoint"/>, m.</summary>
    public double Range { get; }

    /// <summary>
    /// The geodetic coordinates of <see cref="Position"/> on the datum they carry (<see cref="Planetodetic.Datum"/>; #995):
    /// the datum given to the call, or <see cref="CelestialBody.GeodeticDatum"/> of the body. The altitude is not zero
    /// where the datum is not the shape: −0.400 to −0.414 m on WGS84 for the Earth.
    /// </summary>
    public Planetodetic Planetodetic { get; }

    /// <summary>The planetocentric coordinates of <see cref="Position"/>, CSPICE's <c>reclat_c</c>: its longitude,
    /// latitude and distance to the centre of the body.</summary>
    public Planetocentric Planetocentric { get; }

    /// <summary>
    /// The geodetic altitude of the observer on the datum of <see cref="Planetodetic"/>, m (#996): of the observer's
    /// position relative to the body in the body-fixed frame at <see cref="TargetEpoch"/>, the light time corrected but not
    /// the stellar aberration.
    /// </summary>
    public double ObserverAltitude { get; }

    /// <summary>
    /// The illumination angles at this point, seen by <see cref="Observer"/> at <see cref="Epoch"/> with
    /// <see cref="Aberration"/>, lit by <paramref name="source"/>: <see cref="CelestialBody.GetIllumination"/> of
    /// <see cref="Body"/> at <see cref="Position"/>, as CSPICE's <c>ilumin_c</c> (#999).
    /// </summary>
    /// <param name="source">The source of illumination; null for the Sun.</param>
    /// <returns>The angles.</returns>
    /// <exception cref="ArgumentException"><paramref name="source"/> is <see cref="Body"/>.</exception>
    /// <exception cref="InvalidOperationException">The data give no state or orientation at an epoch read.</exception>
    public SurfaceIllumination GetIllumination(ILocalizable source = null)
    {
        return Body.GetIllumination(Observer, Position, Epoch, Aberration, source);
    }
}
