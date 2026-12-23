// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Exceptions;

/// <summary>
/// A maneuver at a given date, a <see cref="DeltaVManeuver"/>, that can no longer be executed while its date is not after the
/// end of the propagated window: the run stops rather than losing it in silence.
/// </summary>
/// <remarks>
/// It derives from <see cref="InvalidOperationException"/>, the type the library threw in 13.1.0, with the same messages but
/// two (a date before the end of the maneuver before it, and a second burn at the end of the window), so that a
/// <c>catch (InvalidOperationException)</c> still catches it. The plan of the spacecraft is unchanged: the place of
/// <see cref="Maneuver"/> in <see cref="Body.Spacecraft.Spacecraft.Maneuvers"/> is found by reference.
/// </remarks>
public sealed class MissedManeuverException : InvalidOperationException
{
    /// <summary>The maneuver that can no longer be executed, the instance of the plan.</summary>
    public Maneuver.Maneuver Maneuver { get; }

    /// <summary>The date of <see cref="Maneuver"/>, in the scale it was given in (<see cref="DeltaVManeuver.Epoch"/>).</summary>
    public Time Epoch { get; }

    /// <summary>Why it can no longer be executed.</summary>
    public MissedManeuverReason Reason { get; }

    /// <summary>
    /// The maneuver of the plan that prevents it, the instance: the one right before it, whose window ends after the date
    /// (<see cref="MissedManeuverReason.PrecedingWindowEndsAfterDate"/>), or the first one the run did not execute
    /// (<see cref="MissedManeuverReason.PrecedingManeuverNotExecuted"/>); null for the other reasons.
    /// </summary>
    public Maneuver.Maneuver BlockingManeuver { get; }

    /// <summary>
    /// The end of the window of <see cref="BlockingManeuver"/>, in the scale of <see cref="Epoch"/>, for
    /// <see cref="MissedManeuverReason.PrecedingWindowEndsAfterDate"/>; null for the other reasons.
    /// </summary>
    public Time? BlockingWindowEnd { get; }

    internal MissedManeuverException(string message, DeltaVManeuver maneuver, MissedManeuverReason reason,
        Maneuver.Maneuver blockingManeuver = null, Time? blockingWindowEnd = null) : base(message)
    {
        Maneuver = maneuver;
        Epoch = maneuver.Epoch;
        Reason = reason;
        BlockingManeuver = blockingManeuver;
        BlockingWindowEnd = blockingWindowEnd;
    }
}
