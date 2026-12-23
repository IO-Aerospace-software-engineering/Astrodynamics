// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// A maneuver of an OPM in SI units, its ignition a <see cref="Time"/> and its delta-V on axes the library names, as
/// <see cref="Opm.GetManeuvers"/> reads an <see cref="OpmManeuverParameters"/>.
/// </summary>
public sealed record OpmManeuver
{
    private const double KilometersToMeters = 1000.0;

    private OpmManeuver(Time ignition, TimeSpan duration, double massChange, Vector3 deltaV, DeltaVAxes axes, string frameName)
    {
        Ignition = ignition;
        Duration = duration;
        MassChange = massChange;
        DeltaV = deltaV;
        Axes = axes;
        FrameName = frameName;
    }

    /// <summary>
    /// <c>MAN_EPOCH_IGNITION</c>, labelled in the scale of the <c>TIME_SYSTEM</c> of the message; a UTC date inside a leap
    /// second (23:59:60.f) is its instant in TAI, as <see cref="Opm.GetEpoch"/> gives an <c>EPOCH</c> (#616).
    /// </summary>
    public Time Ignition { get; }

    /// <summary>
    /// <c>MAN_DURATION</c>, to the nearest tick (100 ns); zero for an impulse, <see cref="OpmManeuverParameters.IsImpulsive"/>.
    /// </summary>
    public TimeSpan Duration { get; }

    /// <summary><c>MAN_DELTA_MASS</c>, in kg: zero, or negative for the mass expelled.</summary>
    public double MassChange { get; }

    /// <summary>
    /// The delta-V in m/s, its components on <see cref="Axes"/>: turned to the ICRF at the ignition when the message gives
    /// them in an inertial frame, as the message gives them otherwise.
    /// </summary>
    public Vector3 DeltaV { get; }

    /// <summary>The axes of <see cref="DeltaV"/>.</summary>
    public DeltaVAxes Axes { get; }

    /// <summary>
    /// <c>MAN_REF_FRAME</c>, trimmed: the frame of the message, <c>TEME</c> for example when <see cref="Axes"/> is
    /// <see cref="DeltaVAxes.Icrf"/> and <see cref="DeltaV"/> has been turned.
    /// </summary>
    public string FrameName { get; }

    /// <summary>
    /// The delta-V in the frame of a state, in m/s: the vector to add to the inertial velocity of the spacecraft at the
    /// burn, on the axes of that frame.
    /// </summary>
    /// <param name="state">The state of the spacecraft at the burn, about the centre of its orbit. The local axes
    /// (<see cref="DeltaVAxes.Rtn"/>, <see cref="DeltaVAxes.Tnw"/>) are those of its inertial position and velocity,
    /// whatever its frame.</param>
    /// <returns>The components of the delta-V on the axes of the frame of <paramref name="state"/>, at its epoch.</returns>
    /// <remarks>
    /// The epoch of <paramref name="state"/> is not compared with <see cref="Ignition"/>: a finite burn may be taken as an
    /// impulse at another instant than its ignition.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is null.</exception>
    /// <exception cref="ArgumentException">The library does not know the frame of <paramref name="state"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <see cref="Axes"/> is <see cref="DeltaVAxes.Other"/>: the library does not turn the axes of <see cref="FrameName"/>.
    /// Or the axes are local and the state, rectilinear (r × v = 0) or not finite, defines none. Or the data do not give the
    /// orientation of the frame of the state at its epoch.
    /// </exception>
    public Vector3 DeltaVIn(StateVector state)
    {
        ArgumentNullException.ThrowIfNull(state);
        switch (Axes)
        {
            case DeltaVAxes.Icrf:
                return Turn(DeltaV, Frame.ICRF, state);
            case DeltaVAxes.Rtn:
            {
                var inertial = state.OnInertialAxes();
                return Turn(inertial.CreateRtnRotation().Transpose() * DeltaV, inertial.Frame, state);
            }
            case DeltaVAxes.Tnw:
            {
                var inertial = state.OnInertialAxes();
                return Turn(inertial.CreateTnwRotation().Transpose() * DeltaV, inertial.Frame, state);
            }
            default:
                throw new InvalidOperationException(
                    $"The delta-V is given in MAN_REF_FRAME '{FrameName}', whose axes the library does not turn: DeltaV holds the components of the message.");
        }
    }

    // A difference of velocities at one instant turns as a vector: the rotation alone, without the rate of the frame
    private static Vector3 Turn(Vector3 vector, Frame from, StateVector state) =>
        from == state.Frame ? vector : vector.Rotate(from.ToFrame(state.Frame, state.Epoch).Rotation);

    /// <summary>
    /// Reads a maneuver block of a message.
    /// </summary>
    /// <param name="maneuver">The block.</param>
    /// <param name="scale">The scale of the <c>TIME_SYSTEM</c> of the message.</param>
    /// <returns>The maneuver in SI units.</returns>
    /// <exception cref="InvalidOperationException">The duration does not fit in a <see cref="TimeSpan"/>, or a component of
    /// the delta-V is beyond the range of a double in m/s.</exception>
    internal static OpmManeuver Read(OpmManeuverParameters maneuver, TimeScale scale)
    {
        if (!(maneuver.ManDurationSeconds < Time.MaximumSpanSeconds))
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"MAN_DURATION {maneuver.ManDurationSeconds:R} s is outside the range of a TimeSpan."));
        }

        var deltaV = new Vector3(maneuver.ManDv1 * KilometersToMeters, maneuver.ManDv2 * KilometersToMeters,
            maneuver.ManDv3 * KilometersToMeters);
        if (!double.IsFinite(deltaV.X) || !double.IsFinite(deltaV.Y) || !double.IsFinite(deltaV.Z))
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"MAN_DV_1, MAN_DV_2, MAN_DV_3 ({maneuver.ManDv1:R}, {maneuver.ManDv2:R}, {maneuver.ManDv3:R}) km/s are beyond the range of a double in m/s."));
        }

        var ignition = maneuver.ManEpochIgnitionDate.ToTime(scale);
        var frameName = maneuver.ManRefFrame.Trim();
        var axes = DeltaVAxes.Other;
        if (CcsdsFrameNames.IsRtn(frameName))
        {
            axes = DeltaVAxes.Rtn;
        }
        else if (CcsdsFrameNames.IsTnw(frameName))
        {
            axes = DeltaVAxes.Tnw;
        }
        else if (InertialRotationToIcrf(frameName, ignition) is { } rotation)
        {
            axes = DeltaVAxes.Icrf;
            deltaV = rotation == Quaternion.Identity ? deltaV : deltaV.Rotate(rotation);
        }

        return new OpmManeuver(ignition, Time.SecondsToSpan(maneuver.ManDurationSeconds), maneuver.ManDeltaMass, deltaV, axes, frameName);
    }

    // The rotation to the ICRF of a frame that does not rotate relative to it, null for a rotating frame, one the library does
    // not know, or one whose orientation the loaded data do not give, whose components stay as written
    private static Quaternion? InertialRotationToIcrf(string frameName, in Time epoch)
    {
        // No orientation read for a terrestrial frame, which rotates whatever the data loaded
        var parsed = CcsdsFrameNames.Parse(frameName);
        if (parsed is { } known && CcsdsFrameNames.IsItrf(known))
        {
            return null;
        }

        try
        {
            var orientation = CcsdsFrameNames.ToFrame(parsed, frameName).GetStateOrientationToIcrf(epoch);
            return orientation.AngularVelocity == Vector3.Zero ? orientation.Rotation : null;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
