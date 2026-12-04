// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Propagator;

/// <summary>
/// The exact time of a state an integrator evaluates its forces at: the TDB label of the segment base, as a tick count of
/// its calendar, and the TDB seconds from it, a double, of which the label of the state is the nearest tick (#389).
/// </summary>
/// <remarks>
/// <para>
/// The integrators label each stage or step end with the nearest tick of its time (<see cref="Time"/>, ticks of 100 ns,
/// #625), and the propagation caches interpolated in TDB seconds from J2000, a double whose ulp is 1.2e-7 s near 2024.
/// The state sits at its exact time, so a body read at the label moved by up to its velocity times 1e-7 s from where it
/// was at the state: millimetres for the Earth about the Sun. Where that body dominates the motion (SSB mode about the
/// Earth, an orbit about the Moon propagated about the Earth), the jitter between the stages of a step held the step
/// control of the state at a floor (49, 523 and 5 210 steps for an hour of LEO at 1e-10, 1e-11 and 1e-12) and that of
/// Φ, whose error relative to Φ_vr was about 6e-10 at every step, failed below 1e-9 with
/// <see cref="Variational.CovariancePropagationOptions.IncludeInStepControl"/> (#389).
/// </para>
/// <para>
/// An integrator sets it on the states it evaluates its forces at (<see cref="OrbitalParameters.OrbitalParameters.ExactTime"/>)
/// and makes it current while it evaluates them (<see cref="Enter"/>), so that the ephemeris cache and the frame
/// orientation cache read a body or an orientation at that time when they are asked for the label of the current state,
/// whatever the force asks through (its acceleration, its partials, the work state of its finite differences). Any other
/// read, a read at another epoch (a light-time correction) or outside a propagation, takes the label.
/// </para>
/// </remarks>
internal readonly struct StageTime
{
    [ThreadStatic] private static bool _hasCurrent;
    [ThreadStatic] private static StageTime _current;

    /// <summary>The label of the state, the nearest tick of its time.</summary>
    internal Time Label { get; }

    /// <summary>The ticks of the calendar of the TDB label of the segment base.</summary>
    internal long BaseTicks { get; }

    /// <summary>The TDB seconds of the state from the segment base.</summary>
    internal double Seconds { get; }

    internal StageTime(in Time label, long baseTicks, double seconds)
    {
        Label = label;
        BaseTicks = baseTicks;
        Seconds = seconds;
    }

    /// <summary>
    /// The seconds of this time from <paramref name="originTicks"/>, ticks of the same calendar: the tick difference of
    /// the base, exact as a long, plus the seconds of the state.
    /// </summary>
    internal double SecondsFrom(long originTicks) => (BaseTicks - originTicks) / (double)TimeSpan.TicksPerSecond + Seconds;

    /// <summary>
    /// The seconds of <paramref name="epoch"/> from <paramref name="originTicks"/>, ticks of its calendar: those of the
    /// current state when <paramref name="epoch"/> is its label (<see cref="Time.EqualsExact"/>), those of the label
    /// otherwise.
    /// </summary>
    internal static double SecondsFrom(in Time epoch, long originTicks)
    {
        if (_hasCurrent && _current.Label.EqualsExact(epoch))
            return _current.SecondsFrom(originTicks);

        return (epoch.DateTime.Ticks - originTicks) / (double)TimeSpan.TicksPerSecond;
    }

    /// <summary>
    /// Makes the exact time of <paramref name="state"/> current on this thread until the scope is disposed, none when the
    /// state carries none; the scope restores the time current before it.
    /// </summary>
    internal static Scope Enter(OrbitalParameters.OrbitalParameters state)
    {
        var scope = new Scope(_hasCurrent, _current);
        if (state.ExactTime is { } exact)
        {
            _current = exact;
            _hasCurrent = true;
        }
        else
        {
            _hasCurrent = false;
        }

        return scope;
    }

    /// <summary>The scope of a current time (<see cref="Enter"/>).</summary>
    internal readonly struct Scope : IDisposable
    {
        private readonly bool _hadPrevious;
        private readonly StageTime _previous;

        internal Scope(bool hadPrevious, in StageTime previous)
        {
            _hadPrevious = hadPrevious;
            _previous = previous;
        }

        public void Dispose()
        {
            _current = _previous;
            _hasCurrent = _hadPrevious;
        }
    }
}
