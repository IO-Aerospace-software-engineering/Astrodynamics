// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Propagator;

/// <remarks>
/// <see cref="PropagationOptions.CarryInitialState"/>: the propagation of a state given at another date than the start of
/// its window. The state is carried from its epoch to the pivot, where the plan of the spacecraft starts to act; the past,
/// back from the pivot to the start of the window, and the run that executes the plan, from the pivot to the end, start from
/// that one state, so they join there to the bit.
/// </remarks>
public partial class CentralBodyPropagator
{
    private readonly ForceModelPlan _forcePlan;

    // What carries the state to the run; null when the state is given at the start of the window, or moved there by two-body
    // motion (PropagationOptions.CarryInitialState false)
    private readonly CarriedState _carry;

    /// <summary>
    /// A state given at another date than the start of the window, the date the run that executes the plan starts at, the
    /// pivot, and the runs before it.
    /// </summary>
    private sealed class CarriedState
    {
        // One minute, the part left to the plan when its first maneuver opens at the very end of the window
        private static readonly TimeSpan LastPart = TimeSpan.FromMinutes(1.0);

        private readonly Window _window;
        private readonly Time _givenEpoch;
        private readonly PropagationOptions _options;
        private readonly CelestialItem[] _scenarioBodies;
        private readonly PropagationCacheScope _caches;

        private CarriedState(in Window window, in Time givenEpoch, PropagationOptions options,
            IEnumerable<CelestialItem> scenarioBodies, PropagationCacheScope caches)
        {
            _window = window;
            _givenEpoch = givenEpoch;
            StateEpoch = givenEpoch.ToTdb();
            _options = options;
            _scenarioBodies = scenarioBodies?.ToArray();
            _caches = caches;
        }

        /// <summary>
        /// The carried state of a run of <paramref name="options"/> over <paramref name="window"/>, or null when its initial
        /// state is used as in a run without the option: the option is off, the orbit is a TLE, which SGP4 gives at any date,
        /// or the state is given at the start of the window.
        /// </summary>
        /// <exception cref="NotSupportedException">The state is after the start of the window, so a part of the propagation
        /// goes back in time, and the integrator is not RK7(8).</exception>
        /// <exception cref="ArgumentException">The same, with a process noise, naming <c>options</c>.</exception>
        internal static CarriedState For(in Window window, Spacecraft spacecraft, PropagationOptions options,
            IEnumerable<CelestialItem> scenarioBodies, PropagationCacheScope caches)
        {
            var orbit = spacecraft.InitialOrbitalParameters;
            if (!options.CarryInitialState || orbit is Tle)
            {
                return null;
            }

            var epoch = orbit.Epoch.ToTdb();
            var start = window.StartDate.ToTdb();
            if (epoch == start)
            {
                return null;
            }

            if (epoch > start)
            {
                RequireBackwardIntegrator(options);
                RequireNoProcessNoise(options);
            }

            return new CarriedState(window, orbit.Epoch, options, scenarioBodies, caches);
        }

        /// <summary>The epoch of the state given, a TDB label.</summary>
        internal Time StateEpoch { get; }

        /// <summary>The window as given, in its scales.</summary>
        internal Window GivenWindow => _window;

        /// <summary>The date the run that executes the plan starts at, in the scale it was given in.</summary>
        internal Time Pivot { get; private set; }

        /// <summary>The run from the epoch of the state to the pivot; null when they are one.</summary>
        internal PlanlessRun ToPivot { get; private set; }

        /// <summary>The run from the pivot back to the start of the window; null when they are one.</summary>
        internal PlanlessRun Past { get; private set; }

        /// <summary>
        /// The pivot of the plan <paramref name="spacecraft"/> has now: the epoch of the state, brought inside the window, or
        /// the date the first maneuver of the plan can act from when it is earlier: the date of a burn at a date, the minimum
        /// epoch of any other, the start of the window for one that has none. From there on the plan decides the trajectory,
        /// and before it nothing does but the forces.
        /// </summary>
        internal Time PivotOf(Spacecraft spacecraft)
        {
            var pivot = _givenEpoch < _window.EndDate ? _givenEpoch : _window.EndDate;
            if (spacecraft.PlanHead is { } first)
            {
                var opening = (first as ImpulseManeuver)?.EventDate ?? first.GivenMinEpoch;
                if (opening == default)
                {
                    return _window.StartDate;
                }

                if (opening < pivot)
                {
                    pivot = opening;
                }
                else if (pivot == _window.EndDate && opening <= _window.EndDate + TimeSpan.FromTicks(1))
                {
                    // A maneuver at the very end of the window, before which the state is not known: a run of zero length would
                    // not execute it
                    pivot = _window.EndDate - LastPart;
                }
            }

            return pivot < _window.StartDate ? _window.StartDate : pivot;
        }

        /// <summary>Whether the runs are those of the plan <paramref name="spacecraft"/> has now.</summary>
        internal bool IsPreparedFor(Spacecraft spacecraft) => PivotOf(spacecraft).ToTdb() == Pivot.ToTdb();

        /// <summary>
        /// Builds the runs before that of the plan <paramref name="spacecraft"/> has now.
        /// </summary>
        /// <param name="spacecraft">The spacecraft.</param>
        /// <param name="sameFrameAs">The orientation cache whose Earth's frame the runs take; null for that of the
        /// process.</param>
        internal void Prepare(Spacecraft spacecraft, PropagationFrameOrientationCache sameFrameAs)
        {
            Pivot = PivotOf(spacecraft);
            ToPivot = Pivot.ToTdb() == StateEpoch ? null : Build(_givenEpoch, Pivot);
            Past = Pivot.ToTdb() == _window.StartDate.ToTdb() ? null : Build(Pivot, _window.StartDate);

            PlanlessRun Build(in Time from, in Time to) => PlanlessRun.Build(spacecraft, _options, _scenarioBodies, _caches,
                _givenEpoch, from, to, sameFrameAs);
        }

        internal void RequireStorableSteps()
        {
            ToPivot?.RequireStorableSteps("options");
            Past?.RequireStorableSteps("options");
        }
    }

    // The runs before that of the plan, and the start, the length and the caches of that run
    private void PrepareCarriedRun(PropagationFrameOrientationCache sameFrameAs)
    {
        _carry.Prepare(Spacecraft, sameFrameAs);
        var start = _carry.Pivot.ToTdb();
        var span = new Window(start, Window.EndDate);
        StartRunAt(start, TimeArgument.Length(new Window(_carry.Pivot, _carry.GivenWindow.EndDate), span));

        // The caches of the past serve the forces of this run before its start: an avoidance option whose burn is in the past
        // of the solution is propagated with them
        InjectEphemerisCache(span, _forcePlan.Forces, _forcePlan.Bodies, _centralBody, InitialState.Frame, _forcePlan.Caches,
            _carry.Past?.EphemerisCache);
        _orientationCache = CreateFrameOrientationCache(span, _centralBody, _forcePlan.Forces, _forcePlan.Caches,
            _carry.Past?.OrientationCache, sameFrameAs);
    }

    /// <inheritdoc />
    private protected override void PrepareRun()
    {
        // The plan can change between the construction and the run, and the pivot with it
        if (_carry != null && !_carry.IsPreparedFor(Spacecraft))
        {
            PrepareCarriedRun(_orientationCache);
            _carry.RequireStorableSteps();
        }
    }

    /// <inheritdoc />
    private protected override RunEntry RunBefore(CancellationToken cancellationToken)
    {
        if (_carry == null)
        {
            return null;
        }

        var state = GivenState(Spacecraft, _carry.StateEpoch);
        double[] y = null;
        double[] q = null;
        PropagationSegment toPivot = null;
        if (_carry.ToPivot is { } carrying)
        {
            var carried = carrying.Integrate(state, null, null, DynamicsSyncRoot, cancellationToken);
            (y, q) = (carried.Y, carried.Q);
            state = new StateVector(carried.Position, carried.Velocity, state.Observer, RunStart, state.Frame);
            toPivot = carried.Segment;
            toPivot.Dynamics = carried.Dynamics;
        }

        PropagationSegment past = null;
        if (_carry.Past is { } back)
        {
            var result = back.Integrate(state, y, q, DynamicsSyncRoot, cancellationToken);
            past = result.Segment;
            past.Dynamics = result.Dynamics;
        }

        return new RunEntry(state, y, q, _carry.StateEpoch, toPivot, past);
    }
}
