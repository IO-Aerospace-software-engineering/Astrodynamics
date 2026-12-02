// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Occultation;

/// <summary>
/// The geometry of an occultation at any epoch: reads the states of the observer and of the two bodies and the
/// orientation of their body-fixed frames, and builds the <see cref="OccultationGeometry"/> of the instant. Immutable:
/// it keeps no state between evaluations, so one evaluator may serve concurrent calls.
/// </summary>
/// <remarks>
/// <para>
/// The data are read, never written: the states through <see cref="ILocalizable.GetGeometricStateRelativeTo"/> (the
/// propagated states of a spacecraft, the position of a site, the kernels of a body through the data provider, which
/// serializes the calls to CSPICE) and the orientations through <see cref="Frame"/>. The positions and the light time
/// are those of <see cref="ApparentPositionReader"/> (CSPICE's <c>spkltc</c>, relative to the reference body of the
/// observer). As in <c>zzgfocu</c>, each body's frame is read at its own light-time corrected epoch (<c>zzcorepc</c>) and
/// stellar aberration is ignored, since it does not improve the determination of an occultation; an ellipsoid against a
/// point is read at the light time of the point where the ray of the point meets it (<see cref="AtSurfaceLightTime"/>,
/// #828), two ellipsoids each at the light time of its center.
/// </para>
/// </remarks>
internal sealed class OccultationEvaluator
{
    // ZZSFXCOR's convergence of the light time of a surface point, relative to the light time
    private const double SurfaceConvergenceThreshold = 1e-17;

    private readonly ApparentPositionReader _reader;
    private readonly OccultationBodyModel _front;
    private readonly OccultationBodyModel _back;

    /// <summary>
    /// The evaluator of the occultation of <paramref name="back"/> by <paramref name="front"/> as
    /// <paramref name="observer"/> sees them.
    /// </summary>
    /// <param name="observer">The observer.</param>
    /// <param name="back">The occulted body.</param>
    /// <param name="backShape">Its shape.</param>
    /// <param name="backFrame">The body-fixed frame of its ellipsoid, or null for its own frame.</param>
    /// <param name="front">The occulting body.</param>
    /// <param name="frontShape">Its shape.</param>
    /// <param name="frontFrame">The body-fixed frame of its ellipsoid, or null for its own frame.</param>
    /// <param name="aberration">The aberration correction: none, or the light time (LT, CN, XLT, XCN; the stellar
    /// aberration of the "+S" corrections is ignored, as <c>gfoclt</c> does).</param>
    /// <param name="sphereEpoch">The epoch at which the body of larger apparent size is chosen to be mapped to the unit
    /// sphere, for every evaluation.</param>
    /// <exception cref="ArgumentException">Both bodies are points, a body modeled as an ellipsoid has no radii, or a body
    /// is the observer.</exception>
    internal OccultationEvaluator(ILocalizable observer, ILocalizable back, ShapeType backShape, Frame backFrame,
        ILocalizable front, ShapeType frontShape, Frame frontFrame, Aberration aberration, in Time sphereEpoch)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(back);
        ArgumentNullException.ThrowIfNull(front);
        if (backShape == ShapeType.Point && frontShape == ShapeType.Point)
        {
            throw new ArgumentException("The front and back bodies cannot both be points.");
        }

        if (back.NaifId == front.NaifId || back.NaifId == observer.NaifId || front.NaifId == observer.NaifId)
        {
            throw new ArgumentException("The observer, the front body and the back body must be distinct.");
        }

        // A star is a direction, read at the epoch, as the field-of-view search reads it (#517): its light time would read
        // it, and the reference body of the observer, years before the epoch (#533)
        _reader = new ApparentPositionReader(observer, aberration, false, true);
        _front = new OccultationBodyModel(front, frontShape, frontFrame);
        _back = new OccultationBodyModel(back, backShape, backFrame);

        if (frontShape == ShapeType.Point)
        {
            SphereIsFront = false;
        }
        else if (backShape == ShapeType.Point)
        {
            SphereIsFront = true;
        }
        else
        {
            // The body of larger apparent size becomes the unit sphere (zzocced's choice), fixed for the search
            Bodies(sphereEpoch, out var frontBody, out var backBody);
            SphereIsFront = OccultationGeometry.SphereIsFront(frontBody, backBody);
        }
    }

    /// <summary>Whether the front body is the one mapped to the unit sphere.</summary>
    internal bool SphereIsFront { get; }

    /// <summary>Whether the front body is a point.</summary>
    internal bool FrontIsPoint => _front.IsPoint;

    /// <summary>Whether the back body is a point.</summary>
    internal bool BackIsPoint => _back.IsPoint;

    /// <summary>The margins and, if asked, the order of the bodies at an epoch.</summary>
    internal OccultationState Evaluate(in Time epoch, OccultationMargin margins, bool order)
    {
        Bodies(epoch, out var front, out var back);
        return OccultationGeometry.Evaluate(front, back, SphereIsFront, margins, order);
    }

    /// <summary>The two bodies as the observer sees them at an epoch.</summary>
    internal void Bodies(in Time epoch, out OccultationBody front, out OccultationBody back)
    {
        var observer = _reader.Observer(epoch);
        // The state of the reference body from the solar system barycenter at the epoch, for the light time only
        StateVector referenceAtEpoch = null;
        front = Body(_front, epoch, observer, ref referenceAtEpoch);
        back = Body(_back, epoch, observer, ref referenceAtEpoch);
        if (!_reader.CorrectsLightTime || front.IsPoint == back.IsPoint)
        {
            return;
        }

        // A point against an ellipsoid: the ellipsoid at the light time of the point where the ray of the point meets it
        // (#828, gfoclt's sincpt)
        var reader = _reader;
        var at = epoch;
        var reference = referenceAtEpoch;
        if (back.IsPoint)
        {
            front = AtSurfaceLightTime(_front, front, back.Center, reader.SurfaceIterations, ReadAt(_front));
        }
        else
        {
            back = AtSurfaceLightTime(_back, back, front.Center, reader.SurfaceIterations, ReadAt(_back));
        }

        Func<double, (Vector3 Position, Time OrientationEpoch)> ReadAt(OccultationBodyModel model) => lightTime =>
        {
            var position = reader.PositionAtLightTime(model.Item, at, observer, ref reference, lightTime, out var orientationEpoch);
            return (position, orientationEpoch);
        };
    }

    /// <summary>
    /// The ellipsoid <paramref name="body"/>, read at the light time of the point of the ray toward
    /// <paramref name="ray"/> nearest it, as CSPICE's <c>gfoclt</c> reads the extended body against a point (#828).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>zzgfocu</c> (CSPICE N0067, read from its source) decides a point occultation, or a point transit, by
    /// <c>sincpt</c> on the ray toward the point: its <c>zzsfxcor</c> reads the ellipsoid at the light time of the
    /// point where the ray meets it, from the ellipsoid at the light time of its center, once for LT and XLT, up to ten
    /// times for CN and XCN until the light time changes by no more than 1e-17 of itself. The photon from the point
    /// passes the limb of the ellipsoid then: before #828 the managed search read the ellipsoid at the light time of its
    /// center, 0.12 ms off for LRO behind the Moon seen from the Earth (CN), 0.14 s for the Moon behind the Earth seen
    /// from a LEO.
    /// </para>
    /// <para>
    /// With LT and XLT the ellipsoid is read as <c>zzsfxcor</c> reads it in one step: at the light time of the point where
    /// the ray enters the ellipsoid at the light time of its center (<see cref="OccultationBody.RayEntry"/>); where the
    /// ray misses that one, at the light time of the point of the ray nearest it, then, where the ray enters the
    /// ellipsoid read there, at the light time of that intercept. A single step is not the light time of the limb: from a
    /// LEO, the Earth at the light time of its center lies some 400 m off, the ray enters it some 70 km before its limb,
    /// and the entries of an occultation of the Moon come 2.4 ms after those of CN, the exits not, in <c>gfoclt</c> as
    /// here.
    /// </para>
    /// <para>
    /// With CN and XCN, from that first estimate (the intercept, or the point of the ray nearest the ellipsoid), the
    /// iterations take the point of the ray nearest the center in the space where the ellipsoid is the unit sphere
    /// (<see cref="OccultationBody.RayClosestApproach"/>, not before the observer), the point of contact at a contact,
    /// where they converge to the light time of the limb, the edges of <c>gfoclt</c>; the intercept, whose distance varies
    /// as the square root of the depth of the ray, would move faster than the iterations converge within a few
    /// centimeters of a contact.
    /// </para>
    /// </remarks>
    /// <param name="model">The model of the ellipsoid.</param>
    /// <param name="body">The ellipsoid at the light time of its center.</param>
    /// <param name="ray">The position of the point body from the observer.</param>
    /// <param name="iterations">The iterations, <see cref="ApparentPositionReader.SurfaceIterations"/>.</param>
    /// <param name="read">The position of the ellipsoid's center from the observer at a light time, and the epoch of its
    /// orientation.</param>
    internal static OccultationBody AtSurfaceLightTime(OccultationBodyModel model, OccultationBody body, in Vector3 ray, int iterations,
        Func<double, (Vector3 Position, Time OrientationEpoch)> read)
    {
        if (model.Item is Star)
        {
            // A star is read without light time (#533)
            return body;
        }

        var direction = ray.NormalizeOrZero();
        double entry = body.RayEntry(direction);
        if (iterations == 1)
        {
            // LT and XLT, zzsfxcor's single step: where the ray misses the ellipsoid at the light time of its center, the
            // ellipsoid at the light time of the point of the ray nearest it, then, where the ray meets that one, at the
            // light time of the intercept
            if (double.IsNaN(entry))
            {
                body = Read(model, read, SurfaceLightTime(body, direction));
                entry = body.RayEntry(direction);
                if (double.IsNaN(entry))
                {
                    return body;
                }
            }

            return Read(model, read, entry / Constants.SpeedOfLight);
        }

        // CN and XCN: from sincpt's first estimate, the intercept or the point nearest the ray, to the point of contact
        double lightTime = double.IsNaN(entry) ? SurfaceLightTime(body, direction) : entry / Constants.SpeedOfLight;
        for (int i = 0; i < iterations; i++)
        {
            body = Read(model, read, lightTime);
            double next = SurfaceLightTime(body, direction);
            if (System.Math.Abs(next - lightTime) <= SurfaceConvergenceThreshold * System.Math.Abs(next))
            {
                break;
            }

            lightTime = next;
        }

        return body;
    }

    private static OccultationBody Read(OccultationBodyModel model, Func<double, (Vector3 Position, Time OrientationEpoch)> read, double lightTime)
    {
        var (position, orientationEpoch) = read(lightTime);
        return model.ToBody(position, orientationEpoch);
    }

    private static double SurfaceLightTime(in OccultationBody body, in Vector3 direction)
    {
        return System.Math.Max(body.RayClosestApproach(direction), 0.0) / Constants.SpeedOfLight;
    }

    private OccultationBody Body(OccultationBodyModel model, in Time epoch, StateVector observer, ref StateVector referenceAtEpoch)
    {
        var position = _reader.Position(model.Item, epoch, observer, ref referenceAtEpoch, out var orientationEpoch);
        return model.ToBody(position, orientationEpoch);
    }
}
