// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Occultation;

/// <summary>
/// The point of a body's surface whose light time a read of the body follows (#999, contract 3.5 of #993 to #1001).
/// </summary>
internal enum SurfacePointRule
{
    /// <summary>
    /// CSPICE's <c>gfoclt</c> against a point (#828), the occultation searches, bit for bit their reads before #999: LT
    /// and XLT one step at the light time of the point where the ray enters the ellipsoid, on a miss first at that of the
    /// point of the ray nearest the centre in the space where the ellipsoid is the unit sphere; CN and XCN iterated on that
    /// closest approach, which converges to the limb, the edges of <c>gfoclt</c>.
    /// </summary>
    Limb,

    /// <summary>
    /// CSPICE's <c>sincpt</c> (<c>zzsfxcor</c>): the point where the ray enters the ellipsoid, iterated for CN and XCN; where
    /// the first estimate misses, one more read at the light time of the ray's closest approach (in the space of the unit
    /// sphere), then the intercept there; where an iteration misses, that closest approach (#999, rules R1 to R3, R7).
    /// </summary>
    Intercept,

    /// <summary>
    /// CSPICE's <c>subpnt</c>, method <c>NEAR POINT/ELLIPSOID</c> (#996): the point of the ellipsoid nearest the observer
    /// (<see cref="SubPointGeometry.NearPoint"/>, <c>nearpt</c>).
    /// </summary>
    NearPoint,

    /// <summary>
    /// CSPICE's <c>subpnt</c>, method <c>INTERCEPT/ELLIPSOID</c> (#996): the point where the line from the observer to the
    /// centre of the body read meets the ellipsoid (<see cref="SubPointGeometry.Intercept"/>), the line taken again at each
    /// read, as the centre moves between reads; a fixed ray (<see cref="Intercept"/>) is some 60 m off from a LEO.
    /// </summary>
    CentreIntercept
}

/// <summary>
/// A body read at the light time of a point of its surface: the body as read last, the point in its body-fixed frame
/// (NaN components on a miss of <see cref="SurfacePointRule.Intercept"/>, and for <see cref="SurfacePointRule.Limb"/>),
/// the distance from the observer to the point (NaN likewise), the target epoch and the number of reads after the
/// centre's.
/// </summary>
/// <param name="Body">The body as read last.</param>
/// <param name="Point">The surface point in the body-fixed frame of the last read, m.</param>
/// <param name="Distance">The distance from the observer to the point, m.</param>
/// <param name="TargetEpoch">The epoch ∓ <paramref name="Distance"/> / c, <c>sincpt</c>'s <c>trgepc</c> (rule R5 of
/// #999: not the epoch of the last read); the epoch given without light time or without a point.</param>
/// <param name="Reads">The reads of the body after the read at the light time of its centre.</param>
internal readonly record struct SurfaceRead(OccultationBody Body, Vector3 Point, double Distance, Time TargetEpoch, int Reads)
{
    /// <summary>Whether the rule found a point.</summary>
    internal bool Found => !double.IsNaN(Distance);
}

/// <summary>
/// The light time of a point of a body's surface, as CSPICE N0067 reads a body for <c>sincpt</c>, <c>subpnt</c> and
/// <c>gfoclt</c> (<c>zzsfxcor</c>, read from its source): the body first at the light time of its centre, then at the
/// light time of the surface point of that read, once for LT and XLT, iterated for CN and XCN until the light time changes
/// by no more than 1e-17 of itself, ten iterations at most; each frame at the epoch of its read. Extracted from
/// <c>OccultationEvaluator.AtSurfaceLightTime</c> (#828) by #999, and shared by the occultation searches
/// (<see cref="SurfacePointRule.Limb"/>), the surface intercept (<see cref="SurfacePointRule.Intercept"/>) and the
/// near point of #996 (<see cref="SurfacePointRule.NearPoint"/>).
/// </summary>
internal static class SurfaceLightTime
{
    // ZZSFXCOR's convergence of the light time of a surface point, relative to the light time
    private const double ConvergenceThreshold = 1e-17;

    /// <summary>
    /// The body <paramref name="body"/>, read at the light time of the point of its surface that <paramref name="rule"/>
    /// names.
    /// </summary>
    /// <param name="model">The model of the ellipsoid.</param>
    /// <param name="body">The ellipsoid at the light time of its centre, relative to the observer, ICRF.</param>
    /// <param name="ray">The direction of the ray from the observer, ICRF, any length; read by
    /// <see cref="SurfacePointRule.Limb"/> and <see cref="SurfacePointRule.Intercept"/>.</param>
    /// <param name="iterations">0 without light time, 1 for LT and XLT, 10 for CN and XCN
    /// (<see cref="ApparentPositionReader.SurfaceIterations"/>).</param>
    /// <param name="rule">The surface point.</param>
    /// <param name="read">The position of the ellipsoid's centre from the observer at a light time, and the epoch of its
    /// orientation.</param>
    /// <param name="epoch">The observer's epoch, for <see cref="SurfaceRead.TargetEpoch"/>.</param>
    /// <param name="lightTimeSign">−1 for the reception corrections, +1 for the transmission ones, 0 without light
    /// time.</param>
    internal static SurfaceRead Converge(OccultationBodyModel model, OccultationBody body, in Vector3 ray, int iterations,
        SurfacePointRule rule, Func<double, (Vector3 Position, Time OrientationEpoch)> read, Time epoch = default,
        double lightTimeSign = 0.0)
    {
        if (model.Item is Star || iterations == 0)
        {
            // A star is read without light time (#533)
            return Final(body, ray, rule, epoch, lightTimeSign, 0);
        }

        return rule switch
        {
            SurfacePointRule.Limb => Limb(model, body, ray, iterations, read),
            SurfacePointRule.Intercept => Intercept(model, body, ray, iterations, read, epoch, lightTimeSign),
            SurfacePointRule.NearPoint or SurfacePointRule.CentreIntercept => ObserverPoint(model, body, ray, iterations, rule, read, epoch, lightTimeSign),
            _ => throw new ArgumentOutOfRangeException(nameof(rule), rule, null)
        };
    }

    // gfoclt's reads (#828), bit for bit OccultationEvaluator.AtSurfaceLightTime before #999
    private static SurfaceRead Limb(OccultationBodyModel model, OccultationBody body, in Vector3 ray, int iterations,
        Func<double, (Vector3 Position, Time OrientationEpoch)> read)
    {
        var direction = ray.NormalizeOrZero();
        double entry = body.RayEntry(direction);
        int reads = 0;
        if (iterations == 1)
        {
            // LT and XLT, zzsfxcor's single step: where the ray misses the ellipsoid at the light time of its center, the
            // ellipsoid at the light time of the point of the ray nearest it, then, where the ray meets that one, at the
            // light time of the intercept
            if (double.IsNaN(entry))
            {
                body = Read(model, read, ClosestApproach(body, direction), ref reads);
                entry = body.RayEntry(direction);
                if (double.IsNaN(entry))
                {
                    return NoPoint(body, reads);
                }
            }

            return NoPoint(Read(model, read, entry / Constants.SpeedOfLight, ref reads), reads);
        }

        // CN and XCN: from sincpt's first estimate, the intercept or the point nearest the ray, to the point of contact
        double lightTime = double.IsNaN(entry) ? ClosestApproach(body, direction) : entry / Constants.SpeedOfLight;
        for (int i = 0; i < iterations; i++)
        {
            body = Read(model, read, lightTime, ref reads);
            double next = ClosestApproach(body, direction);
            if (System.Math.Abs(next - lightTime) <= ConvergenceThreshold * System.Math.Abs(next))
            {
                break;
            }

            lightTime = next;
        }

        return NoPoint(body, reads);
    }

    // sincpt's reads (zzsfxcor): the intercept, measured against sincpt_c by tools/intercept_reference (#999)
    private static SurfaceRead Intercept(OccultationBodyModel model, OccultationBody body, in Vector3 ray, int iterations,
        Func<double, (Vector3 Position, Time OrientationEpoch)> read, in Time epoch, double lightTimeSign)
    {
        var direction = ray.NormalizeOrZero();
        double entry = body.RayEntry(direction);
        int reads = 0;
        if (double.IsNaN(entry))
        {
            // R2: the first estimate misses; one more read at the light time of the ray's closest approach
            body = Read(model, read, ClosestApproach(body, direction), ref reads);
            entry = body.RayEntry(direction);
            if (double.IsNaN(entry))
            {
                body = Read(model, read, ClosestApproach(body, direction), ref reads);
                return Final(body, direction, SurfacePointRule.Intercept, epoch, lightTimeSign, reads);
            }
        }

        double lightTime = entry / Constants.SpeedOfLight;
        if (iterations == 1)
        {
            body = Read(model, read, lightTime, ref reads);
            return Final(body, direction, SurfacePointRule.Intercept, epoch, lightTimeSign, reads);
        }

        for (int i = 0; i < iterations; i++)
        {
            body = Read(model, read, lightTime, ref reads);
            double next = body.RayEntry(direction);
            next = double.IsNaN(next) ? ClosestApproach(body, direction) : next / Constants.SpeedOfLight;
            if (System.Math.Abs(next - lightTime) <= ConvergenceThreshold * System.Math.Abs(next))
            {
                // The read at the converged light time is the last one
                return Final(body, direction, SurfacePointRule.Intercept, epoch, lightTimeSign, reads);
            }

            lightTime = next;
        }

        body = Read(model, read, lightTime, ref reads);
        return Final(body, direction, SurfacePointRule.Intercept, epoch, lightTimeSign, reads);
    }

    // subpnt's reads, NEAR POINT/ELLIPSOID and INTERCEPT/ELLIPSOID (#996): the surface point of the observer's position
    // on each body read, its near point or the intercept of the line to the centre
    private static SurfaceRead ObserverPoint(OccultationBodyModel model, OccultationBody body, in Vector3 ray, int iterations,
        SurfacePointRule rule, Func<double, (Vector3 Position, Time OrientationEpoch)> read, in Time epoch, double lightTimeSign)
    {
        int reads = 0;
        double lightTime = ObserverPointDistance(body, rule) / Constants.SpeedOfLight;
        if (iterations == 1)
        {
            body = Read(model, read, lightTime, ref reads);
            return Final(body, ray, rule, epoch, lightTimeSign, reads);
        }

        for (int i = 0; i < iterations; i++)
        {
            body = Read(model, read, lightTime, ref reads);
            double next = ObserverPointDistance(body, rule) / Constants.SpeedOfLight;
            if (System.Math.Abs(next - lightTime) <= ConvergenceThreshold * System.Math.Abs(next))
            {
                return Final(body, ray, rule, epoch, lightTimeSign, reads);
            }

            lightTime = next;
        }

        body = Read(model, read, lightTime, ref reads);
        return Final(body, ray, rule, epoch, lightTimeSign, reads);
    }

    // The point of the rule on the body as read last
    private static SurfaceRead Final(in OccultationBody body, in Vector3 ray, SurfacePointRule rule, in Time epoch, double lightTimeSign, int reads)
    {
        switch (rule)
        {
            case SurfacePointRule.Intercept:
            {
                var direction = ray.NormalizeOrZero();
                double entry = body.RayEntry(direction);
                if (double.IsNaN(entry))
                {
                    return NoPoint(body, reads, epoch);
                }

                var point = body.ToBodyFixed(direction * entry - body.Center);
                return new SurfaceRead(body, point, entry, TargetEpoch(epoch, lightTimeSign, entry), reads);
            }
            case SurfacePointRule.NearPoint:
            case SurfacePointRule.CentreIntercept:
            {
                var observer = body.ToBodyFixed(body.Center * -1.0);
                var point = ObserverSurfacePoint(body, observer, rule);
                double distance = (point - observer).Magnitude();
                return new SurfaceRead(body, point, distance, TargetEpoch(epoch, lightTimeSign, distance), reads);
            }
            default:
                return NoPoint(body, reads, epoch);
        }
    }

    private static SurfaceRead NoPoint(in OccultationBody body, int reads, Time epoch = default)
    {
        return new SurfaceRead(body, new Vector3(double.NaN, double.NaN, double.NaN), double.NaN, epoch, reads);
    }

    // R5: sincpt's trgepc, the epoch minus (plus, for the transmission corrections) the light time of the final point
    private static Time TargetEpoch(in Time epoch, double lightTimeSign, double distance)
    {
        return lightTimeSign == 0.0 ? epoch : ApparentPositionReader.Shift(epoch, lightTimeSign * distance / Constants.SpeedOfLight);
    }

    private static OccultationBody Read(OccultationBodyModel model, Func<double, (Vector3 Position, Time OrientationEpoch)> read,
        double lightTime, ref int reads)
    {
        reads++;
        var (position, orientationEpoch) = read(lightTime);
        return model.ToBody(position, orientationEpoch);
    }

    // The light time of the point of the ray nearest the centre in the space of the unit sphere, not before the observer
    private static double ClosestApproach(in OccultationBody body, in Vector3 direction)
    {
        return System.Math.Max(body.RayClosestApproach(direction), 0.0) / Constants.SpeedOfLight;
    }

    // The distance from the observer to its surface point on the body read
    private static double ObserverPointDistance(in OccultationBody body, SurfacePointRule rule)
    {
        var observer = body.ToBodyFixed(body.Center * -1.0);
        return (ObserverSurfacePoint(body, observer, rule) - observer).Magnitude();
    }

    private static Vector3 ObserverSurfacePoint(in OccultationBody body, in Vector3 observer, SurfacePointRule rule)
    {
        return rule == SurfacePointRule.NearPoint
            ? SubPointGeometry.NearPoint(observer, body.Radii, out _)
            : SubPointGeometry.Intercept(observer, body.Radii);
    }
}
