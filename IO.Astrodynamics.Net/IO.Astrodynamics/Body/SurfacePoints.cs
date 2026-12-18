// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Occultation;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Body;

/// <summary>
/// The surface points of an observer on a body (#996): the sub-observer point as CSPICE's <c>subpnt_c</c> computes it, and
/// the ground track, the sub-observer points over a window. Extensions of <see cref="ILocalizable"/>, as
/// <see cref="WindowSearches"/>, so that a spacecraft (propagated, from a TLE or from the kernels), a site and a celestial
/// item hold them.
/// </summary>
/// <remarks>
/// <para>
/// <b>The point.</b> On the shape of the target, the ellipsoid of its three radii (<see cref="CelestialBody.Radii"/>):
/// <see cref="SubPointMethod.NearPoint"/> the point nearest the observer, below it along the normal (<c>nearpt_c</c>),
/// whose geodetic longitude and latitude are those a map draws; <see cref="SubPointMethod.Intercept"/> the point on the
/// line from the observer to the centre of the target (<c>surfpt_c</c>), whose planetocentric longitude and latitude are
/// those of the observer, the far side from an observer inside the ellipsoid, as <c>subpnt_c</c>.
/// </para>
/// <para>
/// <b>The datum.</b> The geodetic coordinates of the point (<see cref="SurfacePoint.Planetodetic"/>) and the altitude of
/// the observer (<see cref="SurfacePoint.ObserverAltitude"/>) are on the datum given, by default
/// <see cref="CelestialBody.GeodeticDatum"/> of the target (#995): the datum is that of the coordinates returned only,
/// the point always on the shape. On WGS84, the Earth's datum, a point of the <c>pck00011</c> Earth has an altitude of
/// −0.400 m (equator) to −0.414 m (poles), and the observer's altitude is its height above WGS84.
/// </para>
/// <para>
/// <b>The light time.</b> As <c>subpnt_c</c>: the observer at the epoch, the target's position and orientation at the
/// light time of the sub-observer point (CSPICE's <c>zzsfxcor</c>, one update for LT and XLT, converged for CN and XCN;
/// internal <c>SurfaceLightTime</c>, shared with the occultation searches and the surface intercept, #999), the stellar
/// aberration of the "+S" corrections on the line of sight of the point; measured against <c>subpnt_c</c> by
/// <c>tools/subpoint_reference</c>. <see cref="CelestialItem.SubObserverPoint(CelestialBody, in Time, Aberration)"/> and
/// <see cref="Site.SubObserverPoint(CelestialBody, in Time, Aberration)"/> keep reading the observer from the target,
/// another light time: 0.18 to 1.3 km from <c>subpnt_c</c> with a correction, the same point without.
/// </para>
/// </remarks>
public static class SurfacePoints
{
    /// <summary>
    /// The sub-observer point of <paramref name="observer"/> on <paramref name="target"/> at <paramref name="epoch"/>, as
    /// CSPICE's <c>subpnt_c</c> computes it with <paramref name="method"/>.
    /// </summary>
    /// <remarks>
    /// The method is required: given a default, a call <c>SubObserverPoint(target, epoch, aberration)</c> on a
    /// <see cref="CelestialItem"/> or a <see cref="Site"/> would still reach their own overload, the planetocentric
    /// coordinates with the observer read from the target; <see cref="GroundTrack"/>, which no other member names, takes
    /// <see cref="SubPointMethod.NearPoint"/> by default. The point is always on the shape of the target;
    /// <paramref name="datum"/> is the datum of the coordinates returned only.
    /// </remarks>
    /// <param name="observer">The observer: a spacecraft, a site, a celestial item.</param>
    /// <param name="target">The body below the observer, with radii.</param>
    /// <param name="epoch">The observer's epoch.</param>
    /// <param name="method">The point: the near point or the intercept toward the centre.</param>
    /// <param name="aberration">The aberration correction, <see cref="Aberration.None"/> by default.</param>
    /// <param name="datum">The datum of the geodetic coordinates returned; null for <see cref="CelestialBody.GeodeticDatum"/>
    /// of <paramref name="target"/>.</param>
    /// <returns>The point, its coordinates and the observer's altitude.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="observer"/> or <paramref name="target"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="target"/> has no radii (a radius of 0 or not finite), or
    /// <paramref name="observer"/> is the target.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="method"/> or <paramref name="aberration"/> is not a
    /// value of its enumeration.</exception>
    /// <exception cref="InvalidOperationException">The observer is at the centre of the target, where neither point is
    /// defined (<c>subpnt_c</c>'s error), or a read the data cannot give (as <c>GetEphemeris</c>).</exception>
    public static SurfacePoint SubObserverPoint(this ILocalizable observer, CelestialBody target, in Time epoch, SubPointMethod method,
        Aberration aberration = Aberration.None, ReferenceEllipsoid datum = null)
    {
        Check(observer, target, method, aberration);
        return Compute(observer, target, epoch, method, aberration, datum ?? target.GeodeticDatum);
    }

    /// <summary>
    /// The ground track of <paramref name="observer"/> on <paramref name="target"/>: its sub-observer points at the
    /// epochs of <c>window.Sample(step, includeEnd: true)</c>, in the scale of the window's start, the end appended
    /// however close.
    /// </summary>
    /// <remarks>
    /// Each point is <see cref="SubObserverPoint"/> at its epoch. The method defaults to <see cref="SubPointMethod.NearPoint"/>,
    /// the track a map draws: no other member of the name captures a call without it, unlike
    /// <see cref="SubObserverPoint"/>, whose method is required. Its longitudes are in (−π, π], as <c>recgeo_c</c>'s: a map
    /// splits the track where it crosses the antimeridian. The point is always on the shape of the target;
    /// <paramref name="datum"/> is the datum of the coordinates returned only.
    /// </remarks>
    /// <param name="observer">The observer: a spacecraft, a site, a celestial item.</param>
    /// <param name="target">The body below the observer, with radii.</param>
    /// <param name="window">The window of the track.</param>
    /// <param name="step">The step between two points, above zero.</param>
    /// <param name="method">The point, <see cref="SubPointMethod.NearPoint"/> by default.</param>
    /// <param name="aberration">The aberration correction, <see cref="Aberration.None"/> by default.</param>
    /// <param name="datum">The datum of the geodetic coordinates returned; null for <see cref="CelestialBody.GeodeticDatum"/>
    /// of <paramref name="target"/>.</param>
    /// <returns>The points in the order of their epochs.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="observer"/> or <paramref name="target"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="step"/> is zero or less, or <paramref name="method"/>
    /// or <paramref name="aberration"/> is not a value of its enumeration.</exception>
    /// <exception cref="ArgumentException"><paramref name="target"/> has no radii, or <paramref name="observer"/> is the
    /// target.</exception>
    /// <exception cref="InvalidOperationException">The window leaves the trajectory of a propagated spacecraft, or meets a
    /// gap between its tables, before any point (decision 81 of #668); the observer at the centre of the target; a read the
    /// data cannot give.</exception>
    public static IReadOnlyList<SurfacePoint> GroundTrack(this ILocalizable observer, CelestialBody target, in Window window, TimeSpan step,
        SubPointMethod method = SubPointMethod.NearPoint, Aberration aberration = Aberration.None, ReferenceEllipsoid datum = null)
    {
        if (step <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(step), step, "The step of a ground track must be above zero.");
        }

        Check(observer, target, method, aberration);
        if (observer is Spacecraft.Spacecraft spacecraft)
        {
            spacecraft.CheckTrajectoryCovers(window, "window of the ground track");
        }

        var resolved = datum ?? target.GeodeticDatum;
        var points = new List<SurfacePoint>();
        foreach (var epoch in window.Sample(step, includeEnd: true))
        {
            points.Add(Compute(observer, target, epoch, method, aberration, resolved));
        }

        return points;
    }

    private static void Check(ILocalizable observer, CelestialBody target, SubPointMethod method, Aberration aberration)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(target);
        if (!Enum.IsDefined(method))
        {
            throw new ArgumentOutOfRangeException(nameof(method), method, "Not a sub-observer point method.");
        }

        if (!Enum.IsDefined(aberration))
        {
            throw new ArgumentOutOfRangeException(nameof(aberration), aberration, "Not an aberration correction.");
        }

        var radii = target.Radii;
        if (!(double.IsFinite(radii.X) && radii.X > 0.0 && double.IsFinite(radii.Y) && radii.Y > 0.0 && double.IsFinite(radii.Z) && radii.Z > 0.0))
        {
            throw new ArgumentException($"{target.Name} ({target.NaifId}) has no radii: it has no sub-observer point.", nameof(target));
        }

        if (observer is CelestialBody body && body.NaifId == target.NaifId)
        {
            throw new ArgumentException($"The observer is the target {target.Name} ({target.NaifId}): it has no sub-observer point.",
                nameof(observer));
        }
    }

    private static SurfacePoint Compute(ILocalizable observer, CelestialBody target, in Time epoch, SubPointMethod method,
        Aberration aberration, ReferenceEllipsoid datum)
    {
        bool stellar = aberration is Aberration.LtS or Aberration.CnS or Aberration.XltS or Aberration.XcnS;
        double sign = aberration switch
        {
            Aberration.None => 0.0,
            Aberration.XLT or Aberration.XltS or Aberration.XCN or Aberration.XcnS => 1.0,
            _ => -1.0
        };

        // The target at the light time of its centre, then at that of the surface point (zzsfxcor), the stellar aberration
        // left out of the reads and applied to the line of sight of the point below
        var reader = new ApparentPositionReader(observer, aberration, false, false);
        var at = epoch;
        var observerState = reader.Observer(at);
        StateVector reference = null;
        var model = new OccultationBodyModel(target, ShapeType.Ellipsoid, null, oriented: true);
        var centre = reader.Position(target, at, observerState, ref reference, out var orientationEpoch);
        if (centre.X == 0.0 && centre.Y == 0.0 && centre.Z == 0.0)
        {
            throw new InvalidOperationException(
                $"The observer {observer.Name} is at the centre of {target.Name} at {epoch}: it has no sub-observer point.");
        }

        var body = model.ToBody(centre, orientationEpoch);
        var rule = method == SubPointMethod.NearPoint ? SurfacePointRule.NearPoint : SurfacePointRule.CentreIntercept;
        var read = SurfaceLightTime.Converge(model, body, centre, reader.SurfaceIterations, rule, ReadAt, at, sign);

        var last = read.Body;
        var observerFixed = last.ToBodyFixed(last.Center * -1.0);
        var point = read.Point;
        var observerPosition = observerFixed;
        if (stellar)
        {
            // stelab_c (stlabx_c in transmission) of the vector from the observer to the point, from the observer's velocity
            // relative to the solar system barycenter, applied as a shift of the target (M1 of the design of #996)
            var velocity = observerState.Velocity;
            if (reader.Reference.NaifId != 0)
            {
                velocity += reader.Reference.GetGeometricStateFromICRF(at).ToStateVector().Velocity;
            }

            var lineOfSight = FromBodyFixed(last, point - observerFixed);
            var corrected = ApparentPositionReader.StellarAberration(lineOfSight, sign > 0.0 ? velocity.Inverse() : velocity);
            observerFixed -= last.ToBodyFixed(corrected - lineOfSight);
            point = SurfacePointOf(method, observerFixed, last.Radii);
        }

        // ObserverToPoint is subpnt_c's srfvec, the apparent vector under +S; the observer's altitude is that of its geometric
        // position
        return new SurfacePoint(target, observer, epoch, aberration, read.TargetEpoch, point, point - observerFixed, datum, observerPosition);

        (Vector3 Position, Time OrientationEpoch) ReadAt(double lightTime)
        {
            var position = reader.PositionAtLightTime(target, at, observerState, ref reference, lightTime, out var orientation);
            return (position, orientation);
        }
    }

    /// <summary>
    /// The vector of ICRF whose body-fixed coordinates are <paramref name="x"/>: the transpose of the rotation of
    /// <see cref="OccultationBody.ToBodyFixed"/>, whose columns are the images of the axes of ICRF.
    /// </summary>
    private static Vector3 FromBodyFixed(in OccultationBody body, in Vector3 x)
    {
        return new Vector3(body.ToBodyFixed(Vector3.VectorX).Dot(x), body.ToBodyFixed(Vector3.VectorY).Dot(x),
            body.ToBodyFixed(Vector3.VectorZ).Dot(x));
    }

    private static Vector3 SurfacePointOf(SubPointMethod method, in Vector3 observerFixed, in Vector3 radii)
    {
        return method == SubPointMethod.NearPoint
            ? SubPointGeometry.NearPoint(observerFixed, radii, out _)
            : SubPointGeometry.Intercept(observerFixed, radii);
    }
}
