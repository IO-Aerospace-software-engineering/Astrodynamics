// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Maneuver;

/// <summary>
/// An attitude law of the maneuver chain: a rotation from the spacecraft frame to ICRF computed on the state
/// (<see cref="ComputeOrientation"/>).
/// </summary>
/// <remarks>
/// In a propagation, the law is in force from its activation, at its <see cref="Maneuver.MinEpoch"/> or at the end of
/// the window of the previous maneuver of the chain, whichever is later, to the next activation of the chain, and its
/// hold delays the next maneuver (#539, docs/reference/attitudes.md). The attitude of the propagated spacecraft over that
/// interval is the law evaluated on the solution at each epoch read (#955, C9). An attitude that would activate after the
/// end of the propagation is not executed.
/// </remarks>
public abstract class Attitude : Maneuver
{
    /// <summary>
    /// An attitude law activated at or after <paramref name="minEpoch"/>, held for <paramref name="holdDuration"/>, about
    /// <paramref name="maneuverCenter"/>.
    /// </summary>
    /// <param name="minEpoch">The earliest epoch of its activation; default(Time) for none.</param>
    /// <param name="holdDuration">Its hold, zero or positive; zero by default.</param>
    /// <param name="maneuverCenter">The centre the law reads; null for the centre the run infers (decision 61 of #668),
    /// required in SSB mode, where it cannot be inferred: a user law reads it, as far as the library knows (decision 99 of
    /// #668, decided by S. Guillet, 2026-11-24).</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="holdDuration"/> is negative.</exception>
    /// <remarks>
    /// An attitude takes no engine since lot L5b (decisions 48 and 93 of #668, decided by S. Guillet, 2026-11-23): it
    /// burns nothing, and orients the spacecraft whose plan holds it (<see cref="Spacecraft.SetManeuvers"/>), whose axes
    /// <see cref="Maneuver.GetBodyAxis"/> reads; before, a satellite without a thruster needed a tank and an engine for
    /// it. Its parameters follow D1 rule 8 (the targets of a law, then the optional <c>minEpoch</c>,
    /// <c>holdDuration</c> and <c>maneuverCenter</c>); before 11.0.0 <c>(maneuverCenter, minimumEpoch,
    /// maneuverHoldDuration, engine)</c>.
    /// </remarks>
    public Attitude(Time minEpoch = default, TimeSpan holdDuration = default, CelestialItem maneuverCenter = null) : base(maneuverCenter, minEpoch, holdDuration)
    {
    }

    /// <summary>
    /// The attitude of the law at <paramref name="stateVector"/>: the rotation from the spacecraft frame to the frame of the
    /// state (ICRF in a propagation), the body axes those of the spacecraft whose plan holds the law
    /// (<see cref="Maneuver.GetBodyAxis"/>).
    /// </summary>
    /// <param name="stateVector">The state of the spacecraft, about the centre of the law, in ICRF in a propagation.</param>
    /// <returns>The rotation from the spacecraft frame to the frame of the state.</returns>
    /// <remarks>
    /// The attitude of a propagated spacecraft evaluates its law on the solution at each epoch read (#955, C9, decided by
    /// S. Guillet, 2026-12-11): this method is called after the run, any number of times, from any thread, on the states of
    /// the solution, with the centre and the body axes of the run. A law must therefore be a function of its state alone,
    /// as the laws of the library are (decision 50 of #668): it keeps no state between calls and is safe to call
    /// concurrently. It is evaluated with no lock of the library held.
    /// </remarks>
    public abstract Quaternion ComputeOrientation(StateVector stateVector);

    /// <summary>
    /// The attitude of the law at <paramref name="stateVector"/>: the rotation from the spacecraft frame to ICRF, without
    /// executing the attitude (decision 50 of #668, decided by S. Guillet, 2026-11-23).
    /// </summary>
    /// <param name="stateVector">The state, in any frame and about any observer: it is taken about the centre the maneuver
    /// was given, as the execution takes it, or about its own observer when it was given none, never about the centre a
    /// run resolved (<see cref="Maneuver.ManeuverCenter"/> after a run), then rotated to ICRF when it is in another
    /// frame.</param>
    /// <returns>The rotation from the spacecraft frame to ICRF (<see cref="ComputeOrientation"/> on that state in ICRF), at
    /// the epoch of the state, with a zero angular velocity, labelled ICRF.</returns>
    /// <remarks>
    /// Pure: it sets no window and moves no chain, so it is the same before and after a run. At the same state it is the
    /// orientation of the execution: for a maneuver given its centre, whatever the observer of the state; for an inferred
    /// centre, at a state about the centre the run resolves, as the states of its solution are (IC-6 of lot L5b of #668). Before 11.0.0 the preview was the public
    /// <c>TryExecute</c>, which set the windows of the attitude, could move the standby chain of a finished run, and kept
    /// its result in <c>StateOrientation</c>, which no re-arm cleared (#802); the attitude of a propagated spacecraft at any
    /// epoch is this rotation on the state of its solution there (<see cref="SpacecraftFrame.GetStateOrientationToIcrf"/>,
    /// #955, C9).
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="stateVector"/> is null.</exception>
    public StateOrientation ComputeStateOrientation(StateVector stateVector)
    {
        ArgumentNullException.ThrowIfNull(stateVector);
        var local = PreviewState(stateVector);
        if (local.Frame != Frames.Frame.ICRF)
        {
            local = local.ToFrame(Frames.Frame.ICRF).ToStateVector();
        }

        return new StateOrientation(ComputeOrientation(local), Vector3.Zero, stateVector.Epoch, Frames.Frame.ICRF);
    }
}
