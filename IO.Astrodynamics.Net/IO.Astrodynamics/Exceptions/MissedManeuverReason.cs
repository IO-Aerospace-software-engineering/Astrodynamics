// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using IO.Astrodynamics.Maneuver;

namespace IO.Astrodynamics.Exceptions;

/// <summary>
/// Why a maneuver at a given date, a <see cref="DeltaVManeuver"/>, can no longer be executed
/// (<see cref="MissedManeuverException.Reason"/>): the first reason the run meets.
/// </summary>
public enum MissedManeuverReason
{
    /// <summary>The date is before the start of the propagated window.</summary>
    DateBeforeStart,

    /// <summary>
    /// The window of the maneuver right before it in the plan (<see cref="MissedManeuverException.BlockingManeuver"/>), its
    /// thrust and its hold, ends after the date (<see cref="MissedManeuverException.BlockingWindowEnd"/>); a plan out of order
    /// included, and a burn at the end of the propagated window, for a second burn there.
    /// </summary>
    PrecedingWindowEndsAfterDate,

    /// <summary>
    /// The run ended after the date without executing a maneuver before it in the plan
    /// (<see cref="MissedManeuverException.BlockingManeuver"/>): an apsis never reached, an attitude after the end.
    /// </summary>
    PrecedingManeuverNotExecuted,

    /// <summary>
    /// An <see cref="Propagator.Integrators.IIntegrator"/> outside the library went past the date without evaluating the
    /// maneuver before it, or ended before a date at the very end of the window. The integrators of the library go past no date,
    /// and end before one only when it is a tick after the end of the window, by the rounding of the labels, or at that end behind
    /// a burn of zero delta-V there.
    /// </summary>
    IntegratorMissedDate
}
