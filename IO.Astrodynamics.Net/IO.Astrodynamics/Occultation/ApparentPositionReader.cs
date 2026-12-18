// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Occultation;

/// <summary>
/// The position of a body as an observer sees it, with the light time of CSPICE's <c>spkltc</c> and, when asked, the
/// stellar aberration of <c>stelab</c>: the reading shared by the occultation and the field-of-view evaluators. Immutable:
/// it keeps no state between readings, so one reader may serve concurrent calls.
/// </summary>
/// <remarks>
/// <para>
/// The light time is that of CSPICE's <c>spkltc</c> (N0067, read from its source): from the geometric distance at the
/// epoch t, one iteration for LT, up to five until the light time changes by less than 1e-17 of the epoch for CN; the
/// position is the target's at t − lt (t + lt for the transmission cases) minus the observer's at t, the light time is
/// the distance of that position over c. The positions are taken relative to the reference body of the observer (the
/// central body of a spacecraft, the body of a site, the solar system barycenter otherwise), plus the motion of that body
/// during the light time.
/// </para>
/// <para>
/// The stellar aberration is that of CSPICE's <c>stelab</c> and <c>stlabx</c> (N0067, read from their sources), applied
/// after the light time as <c>spkapo</c> does: the position is rotated by asin(|u × v/c|) about u × v/c, u its direction
/// and v the observer's velocity relative to the solar system barycenter, −v for the transmission cases.
/// </para>
/// <para>
/// A star may be read as a direction: without light time, the stellar aberration applied, as CSPICE's <c>gfrfov</c>
/// reads a ray. Its light time would read it, and the reference body of the observer, years before the epoch.
/// </para>
/// </remarks>
internal sealed class ApparentPositionReader
{
    // SPKLTC's iterations for the converged Newtonian light time, and its convergence threshold relative to the epoch
    private const int ConvergedIterations = 5;
    private const double ConvergenceThreshold = 1e-17;

    // ZZSFXCOR's iterations for the converged Newtonian light time of a surface point
    private const int SurfaceConvergedIterations = 10;

    private readonly ILocalizable _observer;
    private readonly int _iterations;
    private readonly double _lightTimeSign;
    private readonly bool _stellar;
    private readonly bool _starsAsDirections;

    /// <summary>The reader of the positions seen by <paramref name="observer"/>.</summary>
    /// <param name="observer">The observer.</param>
    /// <param name="aberration">The aberration correction.</param>
    /// <param name="stellar">Whether the stellar aberration of the "+S" corrections is applied; it is ignored otherwise,
    /// as <c>gfoclt</c> ignores it.</param>
    /// <param name="starsAsDirections">Whether a <see cref="Star"/> is read without light time.</param>
    internal ApparentPositionReader(ILocalizable observer, Aberration aberration, bool stellar, bool starsAsDirections)
    {
        _observer = observer ?? throw new ArgumentNullException(nameof(observer));
        Reference = CelestialItem.GetReferenceBodyFor(observer);
        (_iterations, _lightTimeSign) = aberration switch
        {
            Aberration.None => (0, 0.0),
            Aberration.LT or Aberration.LtS => (1, -1.0),
            Aberration.CN or Aberration.CnS => (ConvergedIterations, -1.0),
            Aberration.XLT or Aberration.XltS => (1, 1.0),
            Aberration.XCN or Aberration.XcnS => (ConvergedIterations, 1.0),
            _ => throw new ArgumentOutOfRangeException(nameof(aberration))
        };
        _stellar = stellar && aberration is Aberration.LtS or Aberration.CnS or Aberration.XltS or Aberration.XcnS;
        _starsAsDirections = starsAsDirections;
    }

    /// <summary>The reference body of the observer.</summary>
    internal CelestialItem Reference { get; }

    /// <summary>The observer's geometric state relative to <see cref="Reference"/> at an epoch.</summary>
    internal StateVector Observer(in Time epoch)
    {
        return _observer.GetGeometricStateRelativeTo(epoch, Reference);
    }

    /// <summary>
    /// The position of <paramref name="item"/> from the observer at <paramref name="epoch"/>, corrected, in ICRF, and the
    /// epoch at which its body-fixed frame is read (the light-time corrected epoch, as <c>zzcorepc</c>).
    /// </summary>
    /// <param name="item">The body.</param>
    /// <param name="epoch">The epoch.</param>
    /// <param name="observer">The observer's geometric state relative to <see cref="Reference"/> at the epoch
    /// (<see cref="Observer"/>).</param>
    /// <param name="referenceAtEpoch">The state of the reference body from the solar system barycenter at the epoch,
    /// read once, when the light time or the stellar aberration needs it, and shared by the readings of one epoch.</param>
    /// <param name="orientationEpoch">The epoch of the body's orientation.</param>
    internal Vector3 Position(ILocalizable item, in Time epoch, StateVector observer, ref StateVector referenceAtEpoch, out Time orientationEpoch)
    {
        var observerPosition = observer.Position;
        var position = item.GetGeometricStateRelativeTo(epoch, Reference).Position - observerPosition;
        orientationEpoch = epoch;
        if (_iterations > 0 && !(_starsAsDirections && item is Star))
        {
            double epochSeconds = epoch.TimeSpanFromJ2000().TotalSeconds;
            double lightTime = position.Magnitude() / Constants.SpeedOfLight;
            for (int i = 0; i < _iterations; i++)
            {
                // The states are read at the corrected epoch rounded to the 100 ns of a Time, and carried to the exact
                // one by their velocity: a 50 ns error would move the Earth by 1.5 mm, and a grazing contact by 1 µs
                double shift = _lightTimeSign * lightTime;
                position = PositionAtShift(item, epoch, observerPosition, shift, ref referenceAtEpoch);

                double previous = lightTime;
                lightTime = position.Magnitude() / Constants.SpeedOfLight;
                double change = System.Math.Abs(lightTime - previous) / System.Math.Max(1.0, System.Math.Abs(epochSeconds + shift));
                if (change <= ConvergenceThreshold)
                {
                    break;
                }
            }

            orientationEpoch = Shift(epoch, _lightTimeSign * lightTime);
        }

        if (_stellar)
        {
            // The observer's velocity from the solar system barycenter; stlabx (transmission) takes its opposite
            var velocity = observer.Velocity;
            if (Reference.NaifId != 0)
            {
                referenceAtEpoch ??= ReferenceFromBarycenter(epoch);
                velocity += referenceAtEpoch.Velocity;
            }

            position = StellarAberration(position, _lightTimeSign > 0.0 ? velocity.Inverse() : velocity);
        }

        return position;
    }

    /// <summary>−1 for the reception corrections, +1 for the transmission ones, 0 without light time.</summary>
    internal double LightTimeSign => _lightTimeSign;

    /// <summary>Whether the correction is one of the "+S" corrections (whatever this reader applies).</summary>
    internal static bool IsStellar(Aberration aberration) =>
        aberration is Aberration.LtS or Aberration.CnS or Aberration.XltS or Aberration.XcnS;

    /// <summary>
    /// The observer's velocity from the solar system barycenter at the epoch, the velocity of its stellar aberration.
    /// </summary>
    /// <param name="epoch">The epoch.</param>
    /// <param name="observer">The observer's geometric state relative to <see cref="Reference"/> at the epoch.</param>
    /// <param name="referenceAtEpoch">The state of the reference body from the solar system barycenter at the epoch,
    /// read once and shared by the readings of one epoch.</param>
    internal Vector3 ObserverBarycentricVelocity(in Time epoch, StateVector observer, ref StateVector referenceAtEpoch)
    {
        var velocity = observer.Velocity;
        if (Reference.NaifId != 0)
        {
            referenceAtEpoch ??= ReferenceFromBarycenter(epoch);
            velocity += referenceAtEpoch.Velocity;
        }

        return velocity;
    }

    /// <summary>
    /// The direction whose stellar aberration (<see cref="StellarAberration"/>, <c>stelab</c>; with the opposite velocity,
    /// <c>stlabx</c>, for a transmission correction) is <paramref name="apparent"/>: the exact inverse, found by
    /// fixed-point iteration, as <c>sincpt</c> takes its ray (rule R4 of #999, measured against <c>sincpt_c</c>:
    /// <c>stlabx</c> on reception, a first-order inverse, was 69.4 m off near the limb). A unit vector.
    /// </summary>
    /// <param name="apparent">The apparent direction, any length.</param>
    /// <param name="observerVelocity">The observer's velocity from the solar system barycenter.</param>
    /// <param name="transmission">Whether the correction is a transmission one.</param>
    internal static Vector3 RemoveStellarAberration(in Vector3 apparent, in Vector3 observerVelocity, bool transmission)
    {
        var velocity = transmission ? observerVelocity.Inverse() : observerVelocity;
        var u = apparent.NormalizeOrZero();
        var guess = u;
        for (int i = 0; i < 20; i++)
        {
            var aberrated = StellarAberration(guess, velocity).NormalizeOrZero();
            var correction = u - aberrated;
            if (correction.Magnitude() <= 1e-17)
            {
                break;
            }

            guess = (guess + correction).NormalizeOrZero();
        }

        return guess;
    }

    /// <summary>Whether the correction has a light time.</summary>
    internal bool CorrectsLightTime => _iterations > 0;

    /// <summary>
    /// The iterations of <c>zzsfxcor</c> (CSPICE N0067, read from its source) on the light time of the point where a ray
    /// meets a body: one for LT and XLT, up to ten for CN and XCN; 0 without light time.
    /// </summary>
    internal int SurfaceIterations => _iterations == 0 ? 0 : _iterations == 1 ? 1 : SurfaceConvergedIterations;

    /// <summary>
    /// The position of <paramref name="item"/> at the epoch minus <paramref name="lightTime"/> (plus it for the
    /// transmission cases) from the observer at <paramref name="epoch"/>, in ICRF, read as <see cref="Position"/> reads
    /// each iteration, and the epoch of its body-fixed frame, that corrected epoch.
    /// </summary>
    /// <param name="item">The body.</param>
    /// <param name="epoch">The epoch.</param>
    /// <param name="observer">The observer's geometric state relative to <see cref="Reference"/> at the epoch.</param>
    /// <param name="referenceAtEpoch">The state of the reference body from the solar system barycenter at the epoch,
    /// read once and shared by the readings of one epoch.</param>
    /// <param name="lightTime">The light time, s, not negative.</param>
    /// <param name="orientationEpoch">The epoch of the body's orientation.</param>
    internal Vector3 PositionAtLightTime(ILocalizable item, in Time epoch, StateVector observer, ref StateVector referenceAtEpoch, double lightTime,
        out Time orientationEpoch)
    {
        double shift = _lightTimeSign * lightTime;
        orientationEpoch = Shift(epoch, shift);
        return PositionAtShift(item, epoch, observer.Position, shift, ref referenceAtEpoch);
    }

    // The target at the epoch plus shift minus the observer at the epoch: the states are read at the corrected epoch
    // rounded to the 100 ns of a Time, and carried to the exact one by their velocity
    private Vector3 PositionAtShift(ILocalizable item, in Time epoch, in Vector3 observerPosition, double shift, ref StateVector referenceAtEpoch)
    {
        var corrected = Shift(epoch, shift, out double residual);
        var target = StateAtCorrectedEpoch(item, corrected, Reference, shift);
        var position = target.Position + target.Velocity * residual - observerPosition;
        if (Reference.NaifId != 0)
        {
            referenceAtEpoch ??= ReferenceFromBarycenter(epoch);
            var reference = Reference.GetGeometricStateFromICRF(corrected).ToStateVector();
            position += reference.Position + reference.Velocity * residual - referenceAtEpoch.Position;
        }

        return position;
    }

    /// <summary>
    /// The geometric state of <paramref name="target"/> relative to <paramref name="reference"/> at the light-time
    /// corrected epoch: a propagated spacecraft is read up to the light time <paramref name="shift"/> outside its
    /// propagated states, the observation epoch being within them (#527, decided by S. Guillet, 2026-11-17); any other
    /// target as at any epoch. Shared by the corrections of <see cref="CelestialItem.GetEphemeris(in IO.Astrodynamics.TimeSystem.Window, IO.Astrodynamics.Body.ILocalizable, IO.Astrodynamics.Frames.Frame, in System.TimeSpan, IO.Astrodynamics.Aberration)"/> and of this reader.
    /// </summary>
    internal static StateVector StateAtCorrectedEpoch(ILocalizable target, in Time corrected, CelestialItem reference, double shift)
    {
        return target is Body.Spacecraft.Spacecraft spacecraft
            ? spacecraft.GetGeometricStateRelativeTo(corrected, reference, System.Math.Abs(shift))
            : target.GetGeometricStateRelativeTo(corrected, reference);
    }

    /// <summary>
    /// CSPICE's <c>stelab</c> (N0067): <paramref name="position"/> rotated by asin(|u × v/c|) about u × v/c, u its
    /// direction and v <paramref name="observerVelocity"/>, the observer's velocity from the solar system barycenter.
    /// </summary>
    internal static Vector3 StellarAberration(in Vector3 position, in Vector3 observerVelocity)
    {
        var u = position.NormalizeOrZero();
        var h = u.Cross(observerVelocity / Constants.SpeedOfLight);
        double sinPhi = h.Magnitude();
        if (sinPhi == 0.0)
        {
            return position;
        }

        // vrotv: Rodrigues' rotation of the position about h by phi
        double phi = System.Math.Asin(sinPhi);
        var axis = h / sinPhi;
        double cos = System.Math.Cos(phi);
        double sin = System.Math.Sin(phi);
        return position * cos + axis.Cross(position) * sin + axis * (axis.Dot(position) * (1.0 - cos));
    }

    private StateVector ReferenceFromBarycenter(in Time epoch)
    {
        return Reference.GetGeometricStateFromICRF(epoch).ToStateVector();
    }

    /// <summary>
    /// The epoch <paramref name="seconds"/> later, rounded to the 100 ns of a <see cref="Time"/>, and what the rounding
    /// left out, in seconds.
    /// </summary>
    internal static Time Shift(in Time epoch, double seconds, out double residual)
    {
        long ticks = (long)System.Math.Round(seconds * TimeSpan.TicksPerSecond);
        residual = seconds - ticks / (double)TimeSpan.TicksPerSecond;
        return epoch.AddTicks(ticks);
    }

    /// <summary>The epoch <paramref name="seconds"/> later, to the 100 ns of a <see cref="Time"/>.</summary>
    internal static Time Shift(in Time epoch, double seconds)
    {
        return epoch.AddTicks((long)System.Math.Round(seconds * TimeSpan.TicksPerSecond));
    }
}
