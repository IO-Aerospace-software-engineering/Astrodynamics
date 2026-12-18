// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Occultation;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Body;

public partial class CelestialBody
{
    // SPKLTC's iterations for the converged Newtonian light time, and its convergence threshold relative to the epoch, as
    // ApparentPositionReader reads a body's centre
    private const int SurfaceConvergedIterations = 5;
    private const double SurfaceConvergenceThreshold = 1e-17;

    /// <summary>
    /// The point where the ray from <paramref name="observer"/> along <paramref name="direction"/> meets the ellipsoid of
    /// this body's radii, as CSPICE's <c>sincpt_c</c> with the method <c>ELLIPSOID</c> (#999): the point in this body's
    /// frame (<see cref="Frame"/>) at the target epoch, its coordinates, and the vector from the observer to it; or null
    /// when the ray misses the body.
    /// </summary>
    /// <remarks>
    /// <para>
    /// With a light-time correction the body is read at the light time of the intercept, as <c>sincpt_c</c> reads it
    /// (<c>zzsfxcor</c>): first at the light time of its centre, then at the light time of the point where the ray meets the
    /// body read there, once for LT and XLT, iterated for CN and XCN; where that first estimate misses, once more at the
    /// light time of the point of the ray nearest the body. The target epoch is the epoch minus the light time of the point
    /// found (plus it for a transmission correction). Measured against <c>sincpt_c</c> by
    /// <c>tools/intercept_reference</c>: within 2.3e-6 m over 315 cases (a LEO, a GEO, LRO over the Moon, DSS-13 toward
    /// the Moon; the nine corrections; rays from nadir to 1e-6 rad of the limb).
    /// </para>
    /// <para>
    /// With a "+S" correction, <paramref name="direction"/> is the apparent direction, as an instrument sees it: the ray is
    /// the direction whose stellar aberration, for the observer's velocity from the solar system barycenter, is that
    /// direction. The body itself is not corrected for the stellar aberration.
    /// </para>
    /// <para>
    /// The ray always meets the shape of the body, the ellipsoid of its radii; <paramref name="datum"/> is the datum of the
    /// geodetic coordinates returned only (#995). On WGS84, the default datum of the Earth, a point of the Earth's shape has
    /// an altitude of −0.400 m at the equator to −0.414 m at the poles.
    /// </para>
    /// </remarks>
    /// <param name="observer">The observer, at the vertex of the ray: a spacecraft, a site, any body.</param>
    /// <param name="direction">The direction of the ray, any length, in <paramref name="directionFrame"/>.</param>
    /// <param name="directionFrame">The frame of <paramref name="direction"/>; a non-inertial frame is read at the epoch
    /// minus the light time from the observer to its centre with a correction (at the epoch for a frame centred on the
    /// observer, the frame of its instrument or of the spacecraft), as <c>sincpt_c</c> reads its <c>dref</c>.</param>
    /// <param name="epoch">The observer's epoch.</param>
    /// <param name="aberration">The aberration correction; none by default.</param>
    /// <param name="datum">The datum of <see cref="SurfacePoint.Planetodetic"/>; null for <see cref="GeodeticDatum"/>.</param>
    /// <returns>The intercept, or null when the ray misses the body.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="observer"/> or <paramref name="directionFrame"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="direction"/> is zero or not finite; or this body is a
    /// <see cref="Star"/>, has no radii (no parameter named: the body is the instance), or is the observer.</exception>
    /// <exception cref="InvalidOperationException">The observer is inside the ellipsoid, as <c>sincpt_c</c> signals (a
    /// site below the shape: the Earth of <c>pck00011</c> lies about 0.4 m above WGS84); the data give no state or
    /// orientation at an epoch read; or the centre of a non-inertial <paramref name="directionFrame"/> is an object the
    /// library cannot read.</exception>
    public SurfacePoint Intercept(ILocalizable observer, in Vector3 direction, Frame directionFrame, in Time epoch,
        Aberration aberration = Aberration.None, ReferenceEllipsoid datum = null)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(directionFrame);
        if (!IsFiniteNonZero(direction))
        {
            throw new ArgumentException($"The direction of the ray must be finite and not zero: {direction}.", nameof(direction));
        }

        CheckSurfaceBody(this, observer, null);
        var computing = epoch.ToTdb();
        var reader = new ApparentPositionReader(observer, aberration, false, true);
        var model = new OccultationBodyModel(this, ShapeType.Ellipsoid, null, true);
        var observerState = reader.Observer(computing);
        StateVector referenceAtEpoch = null;

        // The body at the light time of its centre: spkezp's position, read at its previous light-time iterate, with the
        // orientation at the light time it returns (rule R8 of #999)
        var centre = reader.Position(this, computing, observerState, ref referenceAtEpoch, out var centreOrientationEpoch);
        var body = model.ToBody(centre, centreOrientationEpoch);

        var ray = RayInIcrf(direction, directionFrame, computing, observer, reader, observerState, ref referenceAtEpoch, centreOrientationEpoch);
        var apparent = ray;
        if (ApparentPositionReader.IsStellar(aberration))
        {
            var velocity = reader.ObserverBarycentricVelocity(computing, observerState, ref referenceAtEpoch);
            ray = ApparentPositionReader.RemoveStellarAberration(ray, velocity, reader.LightTimeSign > 0.0);
        }

        var reference = referenceAtEpoch;
        var read = reader;
        var at = computing;
        var surface = SurfaceLightTime.Converge(model, body, ray, reader.SurfaceIterations, SurfacePointRule.Intercept, lightTime =>
        {
            var position = read.PositionAtLightTime(this, at, observerState, ref reference, lightTime, out var orientationEpoch);
            return (position, orientationEpoch);
        }, computing, reader.LightTimeSign);

        ThrowIfInside(surface.Body, observer);
        if (!surface.Found)
        {
            return null;
        }

        // sincpt_c's srfvec: the distance of the point along the apparent direction (the given one under "+S"); the
        // observer's geometric position in the body-fixed frame, for its altitude
        var observerToPoint = surface.Body.ToBodyFixed(apparent.NormalizeOrZero() * surface.Distance);
        var observerPosition = surface.Body.ToBodyFixed(surface.Body.Center * -1.0);
        return new SurfacePoint(this, observer, epoch, aberration, InScaleOf(surface.TargetEpoch, epoch), surface.Point, observerToPoint,
            datum ?? GeodeticDatum, observerPosition);
    }

    /// <summary>
    /// The phase, incidence and emission angles at a point of this body's surface, as CSPICE's <c>ilumin_c</c> and
    /// <c>illumg_c</c> with the method <c>ELLIPSOID</c> (#999): the normal of the ellipsoid of the body's radii at the
    /// point, the observer read from the point with its light time to the point (a point fixed on the body), and the source
    /// read from the point at the target epoch with the correction.
    /// </summary>
    /// <remarks>
    /// Measured against <c>ilumin_c</c> by <c>tools/intercept_reference</c>: the source read from the surface point, as
    /// here, gives its angles exactly, the source read from the centre of the body 7.0e-7 rad off. The point need not be on
    /// the ellipsoid; the normal is that of the ellipsoid through the point's direction, <c>surfnm_c</c>'s formula. For
    /// the angles at a site's geodetic normal, the quantity of its searches, see
    /// <see cref="Site.IlluminationIncidence"/>.
    /// </remarks>
    /// <param name="observer">The observer.</param>
    /// <param name="point">The point in this body's frame, m: <see cref="SurfacePoint.Position"/>.</param>
    /// <param name="epoch">The observer's epoch.</param>
    /// <param name="aberration">The aberration correction; none by default.</param>
    /// <param name="source">The source of illumination; null for the Sun.</param>
    /// <returns>The angles.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="observer"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="point"/> is zero or not finite; or this body is a
    /// <see cref="Star"/>, has no radii, or is the observer or the source.</exception>
    /// <exception cref="InvalidOperationException">The data give no state or orientation at an epoch read.</exception>
    public SurfaceIllumination GetIllumination(ILocalizable observer, in Vector3 point, in Time epoch, Aberration aberration = Aberration.None,
        ILocalizable source = null)
    {
        ArgumentNullException.ThrowIfNull(observer);
        if (!IsFiniteNonZero(point))
        {
            throw new ArgumentException($"The point must be finite and not zero: {point}.", nameof(point));
        }

        CheckSurfaceBody(this, observer, null);
        source ??= Stars.SunBody;
        if (source.NaifId == NaifId)
        {
            throw new ArgumentException($"{Name} cannot light itself.", nameof(source));
        }

        var computing = epoch.ToTdb();
        var reader = new ApparentPositionReader(observer, aberration, false, true);
        var observerState = reader.Observer(computing);
        StateVector referenceAtEpoch = null;

        // The observer side, spkcpt_c's: the point fixed on the body, its light time from the observer
        var toPoint = PointFromObserver(reader, point, computing, observerState, ref referenceAtEpoch);
        var targetEpoch = ApparentPositionReader.Shift(computing, reader.LightTimeSign * toPoint.Magnitude() / Constants.SpeedOfLight);
        if (reader.LightTimeSign == 0.0)
        {
            targetEpoch = computing;
        }

        if (ApparentPositionReader.IsStellar(aberration))
        {
            var velocity = reader.ObserverBarycentricVelocity(computing, observerState, ref referenceAtEpoch);
            toPoint = ApparentPositionReader.StellarAberration(toPoint, reader.LightTimeSign > 0.0 ? velocity.Inverse() : velocity);
        }

        // The source side, spkcpo_c's with the observer at the point: the point at the target epoch, the source at its light
        // time from it
        var orientation = Frame.GetStateOrientationToIcrf(targetEpoch);
        var toSource = SourceFromPoint(source, point, orientation, targetEpoch, aberration, reader.LightTimeSign);

        var normal = SurfaceNormal(point).Rotate(orientation.Rotation);
        var toObserver = toPoint.Inverse();
        return new SurfaceIllumination(toSource.Angle(toObserver), normal.Angle(toSource), normal.Angle(toObserver),
            InScaleOf(targetEpoch, epoch), toPoint.Rotate(orientation.Rotation.Conjugate()));
    }

    // The point fixed on the body from the observer at the epoch, light time corrected as spkcpt_c reads it: the geometric
    // distance first, then one update for LT and XLT, iterated for CN and XCN (spkltc); ICRF
    private Vector3 PointFromObserver(ApparentPositionReader reader, in Vector3 point, in Time epoch, StateVector observerState,
        ref StateVector referenceAtEpoch)
    {
        var vector = PointAt(reader, point, epoch, observerState, ref referenceAtEpoch, 0.0);
        if (reader.LightTimeSign == 0.0)
        {
            return vector;
        }

        int iterations = reader.SurfaceIterations == 1 ? 1 : SurfaceConvergedIterations;
        double epochSeconds = epoch.TimeSpanFromJ2000().TotalSeconds;
        double lightTime = vector.Magnitude() / Constants.SpeedOfLight;
        for (int i = 0; i < iterations; i++)
        {
            vector = PointAt(reader, point, epoch, observerState, ref referenceAtEpoch, lightTime);
            double previous = lightTime;
            lightTime = vector.Magnitude() / Constants.SpeedOfLight;
            double change = System.Math.Abs(lightTime - previous) /
                            System.Math.Max(1.0, System.Math.Abs(epochSeconds + reader.LightTimeSign * lightTime));
            if (change <= SurfaceConvergenceThreshold)
            {
                break;
            }
        }

        return vector;
    }

    // The point fixed on the body, read at a light time, from the observer at the epoch; ICRF
    private Vector3 PointAt(ApparentPositionReader reader, in Vector3 point, in Time epoch, StateVector observerState,
        ref StateVector referenceAtEpoch, double lightTime)
    {
        var centre = reader.PositionAtLightTime(this, epoch, observerState, ref referenceAtEpoch, lightTime, out var orientationEpoch);
        return centre + point.Rotate(Frame.GetRotationToICRF(orientationEpoch));
    }

    // The source from the point at the target epoch, corrected as spkcpo_c with the point as observer: its light time from
    // the point, and for "+S" the stellar aberration of the point's velocity from the solar system barycenter; ICRF
    private Vector3 SourceFromPoint(ILocalizable source, in Vector3 point, StateOrientation orientation, in Time targetEpoch,
        Aberration aberration, double lightTimeSign)
    {
        var barycenter = Barycenters.SolarSystemBarycenter;
        var bodyState = GetGeometricStateRelativeTo(targetEpoch, barycenter);
        var pointInIcrf = point.Rotate(orientation.Rotation);
        // AngularVelocity is ICRF relative to the body frame, in the body frame (xf2rav_c): the body turns at its opposite
        var pointVelocity = orientation.AngularVelocity.Inverse().Cross(point).Rotate(orientation.Rotation);
        var pointPosition = bodyState.Position + pointInIcrf;

        var sourcePosition = source.GetGeometricStateRelativeTo(targetEpoch, barycenter).Position - pointPosition;
        if (lightTimeSign != 0.0 && !(source is Star))
        {
            int iterations = aberration is Aberration.LT or Aberration.LtS or Aberration.XLT or Aberration.XltS ? 1 : SurfaceConvergedIterations;
            double epochSeconds = targetEpoch.TimeSpanFromJ2000().TotalSeconds;
            double lightTime = sourcePosition.Magnitude() / Constants.SpeedOfLight;
            for (int i = 0; i < iterations; i++)
            {
                double shift = lightTimeSign * lightTime;
                var corrected = ApparentPositionReader.Shift(targetEpoch, shift, out double residual);
                var sourceState = ApparentPositionReader.StateAtCorrectedEpoch(source, corrected, barycenter, shift);
                sourcePosition = sourceState.Position + sourceState.Velocity * residual - pointPosition;
                double previous = lightTime;
                lightTime = sourcePosition.Magnitude() / Constants.SpeedOfLight;
                double change = System.Math.Abs(lightTime - previous) / System.Math.Max(1.0, System.Math.Abs(epochSeconds + shift));
                if (change <= SurfaceConvergenceThreshold)
                {
                    break;
                }
            }
        }

        if (ApparentPositionReader.IsStellar(aberration))
        {
            var velocity = bodyState.Velocity + pointVelocity;
            sourcePosition = ApparentPositionReader.StellarAberration(sourcePosition, lightTimeSign > 0.0 ? velocity.Inverse() : velocity);
        }

        return sourcePosition;
    }

    // surfnm_c: the outward normal of the ellipsoid of the radii at a point of it, unit, body-fixed
    private Vector3 SurfaceNormal(in Vector3 point)
    {
        var radii = Radii;
        return new Vector3(point.X / (radii.X * radii.X), point.Y / (radii.Y * radii.Y), point.Z / (radii.Z * radii.Z)).NormalizeOrZero();
    }

    // The ray in ICRF: an inertial frame at the epoch; a non-inertial one at the epoch minus the light time from the observer
    // to its centre, as sincpt_c reads its dref (the epoch for a frame centred on the observer)
    private Vector3 RayInIcrf(in Vector3 direction, Frame frame, in Time epoch, ILocalizable observer, ApparentPositionReader reader,
        StateVector observerState, ref StateVector referenceAtEpoch, in Time centreOrientationEpoch)
    {
        var frameEpoch = epoch;
        if (reader.CorrectsLightTime)
        {
            int? centre = SpiceApi.NonInertialFrameCenter(frame);
            if (centre.HasValue && centre.Value != observer.NaifId)
            {
                if (centre.Value == NaifId)
                {
                    // This body: the light time of its centre, already read
                    frameEpoch = centreOrientationEpoch;
                }
                else
                {
                    ILocalizable centreItem = frame switch
                    {
                        Surface.SiteFrame { Site: var site } when site.NaifId == centre.Value => site,
                        Spacecraft.SpacecraftFrame { Spacecraft: var spacecraft } when spacecraft.NaifId == centre.Value => spacecraft,
                        _ when centre.Value > 0 => Create(centre.Value),
                        _ => throw new InvalidOperationException(
                            $"The centre {centre.Value} of the frame {frame.Name} of the ray is an object the library cannot read: give the direction in an inertial frame or in a frame of the observer.")
                    };
                    reader.Position(centreItem, epoch, observerState, ref referenceAtEpoch, out frameEpoch);
                }
            }
        }

        return direction.Rotate(frame.GetRotationToICRF(frameEpoch));
    }

    // A body whose surface the library reads: not a star, with radii, not the observer
    internal static void CheckSurfaceBody(CelestialBody body, ILocalizable observer, string parameterName)
    {
        if (body is Star)
        {
            throw new ArgumentException($"{body.Name} is a star: it has no surface the library reads.", parameterName);
        }

        if (!OccultationBodyModel.HasRadii(body))
        {
            throw new ArgumentException($"{body.Name} has no radii: it has no surface.", parameterName);
        }

        if (observer.NaifId == body.NaifId)
        {
            throw new ArgumentException($"The observer is {body.Name} itself.", nameof(observer));
        }
    }

    private static void ThrowIfInside(in OccultationBody body, ILocalizable observer)
    {
        var observerInSphere = body.ToUnitSphere(body.Center * -1.0);
        if (observerInSphere.MagnitudeSquared() < 1.0)
        {
            throw new InvalidOperationException($"The observer {observer.Name} is inside the ellipsoid of the body, as sincpt_c refuses it.");
        }
    }

    private static bool IsFiniteNonZero(in Vector3 v) =>
        double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z) && (v.X != 0.0 || v.Y != 0.0 || v.Z != 0.0);

    // A computed epoch labelled in the scale of the epoch given, TDB inside a UTC leap second, where no UTC label holds
    // an instant (the leap-second label rule, #616, #830)
    private static Time InScaleOf(in Time computed, in Time given)
    {
        var label = computed.ConvertTo(given.Scale);
        return label == computed ? label : computed;
    }
}
