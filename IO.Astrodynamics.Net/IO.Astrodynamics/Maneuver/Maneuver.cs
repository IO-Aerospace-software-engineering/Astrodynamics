using System;
using System.Collections.Generic;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Maneuver
{
    public abstract class Maneuver
    {
        /// <summary>
        /// The centre of the maneuver: the one it was given (<see cref="GivenCenter"/>), null when it was given none, until
        /// a run resolves it; the centre the last run used, written right after its re-arm (decisions 61 and 63 of #668,
        /// decided by S. Guillet, 2026-11-23): the given one, else the observer of the spacecraft's initial orbit when it
        /// is a celestial body other than a star, else, for the library's <see cref="TriadAttitude"/> or
        /// <see cref="InstrumentPointingToAttitude"/> whose targets are all library <see cref="CelestialAttitudeTarget"/>s,
        /// the central body of the run (decision 99 of #668, decided by
        /// S. Guillet, 2026-11-24). The re-arm of the next run restores the given value, and a stopped run keeps the
        /// resolved one.
        /// </summary>
        /// <remarks>
        /// When the centre cannot be inferred (SSB mode: the observer is a star or a barycentre), a law that reads it (an
        /// impulse, an orbital-direction attitude, a law with an orbital-direction or user target, a user
        /// <see cref="Attitude"/> subclass, a user subclass of <see cref="TriadAttitude"/> or
        /// <see cref="InstrumentPointingToAttitude"/> included) requires it: the propagator constructor and
        /// <c>Propagate</c> throw <see cref="InvalidOperationException"/> (decisions 64 and 99 of #668). Before 11.0.0 the
        /// centre was required by every constructor but the TRIAD forms of a target and
        /// <see cref="InstrumentPointingToAttitude"/>, which took it from the target (or a site's body).
        /// </remarks>
        public CelestialItem ManeuverCenter { get; internal set; }

        /// <summary>
        /// The centre the maneuver was given, null for one the run infers: what every check before a run and every preview
        /// read (<see cref="PreviewState"/>), never <see cref="ManeuverCenter"/>, which a run writes (decision 50 of #668).
        /// </summary>
        internal CelestialItem GivenCenter { get; }

        /// <summary>
        /// Whether the law of this maneuver reads its centre, so that it requires one when the centre cannot be inferred
        /// (decision 99 of #668, decided by S. Guillet, 2026-11-24): true by default, every impulse, orbital-direction
        /// attitude and user <see cref="Attitude"/> subclass (a user subclass of <see cref="TriadAttitude"/> or
        /// <see cref="InstrumentPointingToAttitude"/> included), whose use of the centre the library cannot know; false for
        /// the library's <see cref="TriadAttitude"/> and <see cref="InstrumentPointingToAttitude"/> whose targets are all
        /// library <see cref="CelestialAttitudeTarget"/>s, which take the central body of the run.
        /// </summary>
        internal virtual bool ReadsCenter => true;
        /// <summary>
        /// The thrust window of the last run that executed this maneuver: the last run's value, cleared by the re-arm of the
        /// next run (decision 52 of #668, decided by S. Guillet, 2026-11-23); null before any run, and after the re-arm until
        /// the run executes it. The stable value of a run is its record, <see cref="Propagator.ExecutedManeuver.ThrustWindow"/>.
        /// For an <see cref="ImpulseManeuver"/>, this is the window of the equivalent constant-thrust burn: it lasts the burn
        /// duration dt given by the rocket equation, and the impulse epoch t is the centroid of its acceleration,
        /// <c>[t - f dt, t + (1 - f) dt]</c> with f = 1/x + 1/ln(1 - x) for the mass fraction burned x (1/2 for a small burn,
        /// 0.509 at x = 0.1, 0.557 at 0.5; #335, derived from S. Guillet's remark of 2026-11-18, decided by S. Guillet, 2026-11-18; a fixed 0.666 before 11.0.0). The
        /// propagated state receives the full delta-V at the impulse epoch;
        /// the window is reported, and the end of <see cref="ManeuverWindow"/> sets the earliest epoch of the next maneuver.
        /// In a propagation about the Earth, both windows count TT seconds from the time argument of the event (#547).
        /// The attitude of the impulse, its front along the delta-V, is in force from the start of this window to the end
        /// of <see cref="ManeuverWindow"/> (#539).
        /// For an <see cref="Attitude"/>, the window of its activation, of zero length.
        /// </summary>
        /// <value>
        /// The ThrustWindow instance.
        /// </value>
        public Window? ThrustWindow { get; internal set; }

        /// <summary>
        /// The maneuver window of the last run that executed this maneuver: the last run's value, cleared by the re-arm of
        /// the next run (decision 52 of #668, decided by S. Guillet, 2026-11-23); null before any run, and after the re-arm
        /// until the run executes it. The stable value of a run is its record,
        /// <see cref="Propagator.ExecutedManeuver.ManeuverWindow"/>.
        /// For an <see cref="ImpulseManeuver"/>, from the start of <see cref="ThrustWindow"/> to the later of the end of its
        /// hold and the end of the thrust window; for an <see cref="Attitude"/>, from its activation to the end of its hold.
        /// Its end is the gate of the next maneuver of the chain. In a propagation about the Earth, its hold counts TT
        /// seconds (#547).
        /// </summary>
        /// <value>
        /// The ManeuverWindow object for controlling maneuvering tasks.
        /// </value>
        public Window? ManeuverWindow { get; internal set; }

        /// <summary>
        /// Gets the minimum epoch value.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The minimum epoch value represents the earliest date and time when the maneuver can be executed.
        /// </para>
        /// <para>
        /// For an <see cref="ImpulseManeuver"/>, it is the gate of its <see cref="Propagator.Events.ManeuverEventDetector"/>:
        /// the impulse fires at the first crossing of its g-function in its direction at or after this epoch, searched from
        /// the integrated state there; a crossing before it never counts (#569, docs/reference/impulse-maneuvers.md, "Minimum
        /// Epoch").
        /// </para>
        /// <para>
        /// For an <see cref="Attitude"/>, it is the earliest epoch of its activation: a propagation activates it at this
        /// epoch or at the end of the window of the previous maneuver of the chain, whichever is later (#539,
        /// docs/reference/attitudes.md).
        /// </para>
        /// <para>
        /// It is the later of the minimum epoch the maneuver was given (its constructor's; before 11.0.0
        /// <c>Spacecraft.SetStandbyManeuver(maneuver, minimumEpoch)</c> could raise it, decision 47 of #668) and the gate of
        /// the current propagation, the end
        /// of the window of the previous maneuver of the chain, which the chain sets when that maneuver executes (an impulse
        /// or an attitude, leading or chained: the last leading attitude gates the first impulse). The gate
        /// belongs to one propagation (#573): it holds after the propagation, with the windows of the maneuver, and the next
        /// <c>Spacecraft.Propagate</c> (and <c>Scenario.Simulate</c> and <c>BatchPropagator</c> through it) clears it
        /// before it runs. A spacecraft propagated again, from another state or over another window, then gates its maneuvers
        /// as a spacecraft never propagated.
        /// </para>
        /// </remarks>
        /// <value>
        /// The minimum epoch value. <c>MinimumEpoch</c> before 11.0.0 (D2 choice 10 of #668, in lot L5b with R13,
        /// decided by S. Guillet, 2026-11-23); the constructors take it as the optional <c>minEpoch</c>, default(Time)
        /// for none (D3).
        /// </value>
        public Time MinEpoch => PropagationGate > GivenMinEpoch ? PropagationGate.Value : GivenMinEpoch;

        /// <summary>
        /// The minimum epoch the maneuver was given, that of its constructor. A propagation never changes it, and every
        /// propagation keeps it (#573). Before 11.0.0 <c>Spacecraft.SetStandbyManeuver(maneuver, minimumEpoch)</c> could
        /// raise it; a later minimum epoch is now a new maneuver in a new plan (decision 47 of #668, decided by S. Guillet,
        /// 2026-11-23).
        /// </summary>
        internal Time GivenMinEpoch { get; }

        /// <summary>
        /// The gate of the current propagation: the end of the window of the previous maneuver of the chain, set through
        /// <see cref="Spacecraft.ChainStandbyManeuver"/> when that maneuver executes; null before it, and after
        /// <see cref="Reset"/>, which the next <c>Spacecraft.Propagate</c> calls before it runs (#573).
        /// </summary>
        internal Time? PropagationGate { get; private set; }

        /// <summary>
        /// Gets the duration for which a maneuver should be held.
        /// </summary>
        /// <remarks>
        /// This property represents the duration as a TimeSpan object.
        /// </remarks>
        /// <returns>The maneuver hold duration as a TimeSpan.</returns>
        /// <remarks>
        /// Zero or positive: the constructor and <see cref="PhasingManeuver"/> set it through one check, a negative hold
        /// throwing <see cref="ArgumentOutOfRangeException"/> (R11 and decision 11 of lot L4 of #668, the setter
        /// <c>private protected</c> by decision 16, decided by S. Guillet, 2026-11-22: before 11.0.0 a protected setter
        /// accepted it, and the window it gave the maneuver mid-propagation ended before it started).
        /// A <see cref="PhasingManeuver"/> takes no hold: a run that executes it sets its hold to 0.9 N T₂, the last run's
        /// value, which the re-arm of the next run restores to 0 (decision 51 of #668, decided by S. Guillet, 2026-11-23,
        /// #784). <c>ManeuverHoldDuration</c> before 11.0.0 (R13 of #668, in lot L5b, decided by S. Guillet,
        /// 2026-11-23); the constructors take it as the optional <c>holdDuration</c>, zero by default.
        /// </remarks>
        public TimeSpan HoldDuration
        {
            get => _holdDuration;
            private protected set => _holdDuration = CheckHold(value);
        }

        // The one check of a hold, which the setter and an execution that computes its hold before it writes it take (#807)
        private protected static TimeSpan CheckHold(TimeSpan value)
        {
            if (value < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException("holdDuration", value,
                    "The hold of a maneuver cannot be negative.");
            }

            return value;
        }

        private TimeSpan _holdDuration;

        /// <summary>
        /// The axis <paramref name="axis"/> of the spacecraft body frame, as the law of this maneuver points it: the
        /// instance axis of the spacecraft whose plan last held the maneuver (<see cref="Spacecraft.SetManeuvers"/>), read
        /// at the call (<see cref="Spacecraft.BodyFront"/>, <see cref="Spacecraft.BodyBack"/>,
        /// <see cref="Spacecraft.BodyRight"/>, <see cref="Spacecraft.BodyLeft"/>, <see cref="Spacecraft.BodyUp"/>,
        /// <see cref="Spacecraft.BodyDown"/>), or the static axis (<see cref="Spacecraft.Front"/>, ...) before any plan.
        /// </summary>
        /// <param name="axis">The axis.</param>
        /// <returns>The unit vector of the axis in the spacecraft frame.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="axis"/> is not a value of <see cref="BodyAxis"/>.</exception>
        /// <remarks>
        /// Since 11.0.0 (decisions 48, 69 and 93 of #668, decided by S. Guillet, 2026-11-23), in place of the protected
        /// <c>GetBodyFront()</c>, which read the front axis of the spacecraft of the engine's tank. In a run the plan's
        /// spacecraft is the propagated one, which the run checks (<see cref="Spacecraft.CheckManeuverEngines"/>), so
        /// the run reads the axes it read before; a preview before any plan reads the static axes, where it read the axes
        /// of the engine's spacecraft. The plan's claim is released when its spacecraft sets another plan without the
        /// maneuver, and the axes stay those of the last plan's spacecraft (decision 46 of #668).
        /// </remarks>
        protected Vector3 GetBodyAxis(BodyAxis axis)
        {
            var spacecraft = _bodyAxesOf ?? LastPlanSpacecraft;
            return axis switch
            {
                BodyAxis.Front => spacecraft?.BodyFront ?? Spacecraft.Front,
                BodyAxis.Back => spacecraft?.BodyBack ?? Spacecraft.Back,
                BodyAxis.Right => spacecraft?.BodyRight ?? Spacecraft.Right,
                BodyAxis.Left => spacecraft?.BodyLeft ?? Spacecraft.Left,
                BodyAxis.Up => spacecraft?.BodyUp ?? Spacecraft.Up,
                BodyAxis.Down => spacecraft?.BodyDown ?? Spacecraft.Down,
                _ => throw new ArgumentOutOfRangeException(nameof(axis), axis, "Unknown body axis.")
            };
        }

        /// <summary>
        /// <paramref name="axis"/> when it is a value of <see cref="BodyAxis"/>, or <see cref="ArgumentOutOfRangeException"/>
        /// naming <paramref name="paramName"/> (decision 69 of #668).
        /// </summary>
        private protected static BodyAxis CheckBodyAxis(BodyAxis axis, string paramName)
        {
            if (!Enum.IsDefined(axis))
            {
                throw new ArgumentOutOfRangeException(paramName, axis, "Unknown body axis.");
            }

            return axis;
        }

        // The spacecraft whose axes GetBodyAxis reads on this thread in place of LastPlanSpacecraft, null outside a scope
        [ThreadStatic] private static Spacecraft _bodyAxesOf;

        /// <summary>
        /// Makes <see cref="GetBodyAxis"/> read the axes of <paramref name="spacecraft"/> on the current thread until the
        /// scope is disposed, whatever spacecraft last held the maneuver in its plan: the attitude of a propagated spacecraft
        /// evaluates its laws with the axes of the spacecraft of its run (#955, C9), which a later plan of the maneuver on
        /// another spacecraft would otherwise change. Scopes nest, each restoring the one before it.
        /// </summary>
        internal static BodyAxesScope UseBodyAxesOf(Spacecraft spacecraft)
        {
            var previous = _bodyAxesOf;
            _bodyAxesOf = spacecraft;
            return new BodyAxesScope(previous);
        }

        /// <summary>The scope of <see cref="UseBodyAxesOf"/>, which restores the spacecraft before it.</summary>
        internal readonly struct BodyAxesScope : IDisposable
        {
            private readonly Spacecraft _previous;

            internal BodyAxesScope(Spacecraft previous)
            {
                _previous = previous;
            }

            public void Dispose()
            {
                _bodyAxesOf = _previous;
            }
        }

        /// <summary>
        /// The spacecraft whose plan last held this maneuver, whose instance axes <see cref="GetBodyAxis"/> reads: set when
        /// <see cref="Spacecraft.SetManeuvers"/> claims the maneuver and never cleared, the release of the claim included
        /// (decision 46 of #668: the axes stay those of the last plan's spacecraft); null before any plan.
        /// </summary>
        internal Spacecraft LastPlanSpacecraft { get; set; }

        /// <summary>
        /// The next maneuver of the plan this maneuver is in, null at its end or out of any plan. Set by
        /// <see cref="Spacecraft.SetManeuvers"/> only, the one way to link a plan (decisions 45 and 46 of #668, decided by
        /// S. Guillet, 2026-11-23): before 11.0.0 <c>SetNextManeuver</c> and the protected setter of a subclass linked it
        /// too, outside any plan.
        /// </summary>
        public Maneuver NextManeuver { get; internal set; }

        /// <summary>
        /// The spacecraft whose plan holds this maneuver (<see cref="Spacecraft.SetManeuvers"/>), null out of any plan: a
        /// maneuver is in one plan at a time, and the claim is released when its spacecraft sets another plan without it
        /// (decision 46 of #668, decided by S. Guillet, 2026-11-23).
        /// </summary>
        internal Spacecraft PlanOwner { get; set; }

        /// <summary>
        /// The instruments the law of this maneuver points, none for a maneuver that points no instrument: the plan and the
        /// run check that each is an instrument of the spacecraft propagated (#797, decision 66 of #668, decided by
        /// S. Guillet, 2026-11-23).
        /// </summary>
        internal virtual IEnumerable<Instrument> PointedInstruments => Array.Empty<Instrument>();


        /// <summary>
        /// The fuel the last run that executed this maneuver burned for it, kg: the last run's value, cleared by the re-arm of
        /// the next run (decision 52 of #668, decided by S. Guillet, 2026-11-23); 0 before any run, and after the re-arm until
        /// the run executes it, and 0 for an <see cref="Attitude"/>. The stable value of a run is its record,
        /// <see cref="Propagator.ExecutedManeuver.FuelBurned"/>.
        /// </summary>
        public double FuelBurned { get; internal set; }

        /// <summary>
        /// A maneuver about <paramref name="maneuverCenter"/>, at or after <paramref name="minEpoch"/>, held for
        /// <paramref name="holdDuration"/>.
        /// </summary>
        /// <param name="maneuverCenter">The centre of the maneuver; null for the centre the run infers.</param>
        /// <param name="minEpoch">The earliest epoch of the maneuver.</param>
        /// <param name="holdDuration">The hold, zero or positive.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="holdDuration"/> is negative (R11 of #668:
        /// before 11.0.0 it was accepted, and the window it gave the maneuver mid-propagation ended before it
        /// started).</exception>
        /// <remarks>
        /// <c>private protected</c> (decision 48 of #668, decided by S. Guillet, 2026-11-23): the kinds of maneuver a
        /// propagation knows are <see cref="ImpulseManeuver"/> and <see cref="Attitude"/>, the bases of a user maneuver;
        /// before 11.0.0 a direct subclass of <see cref="Maneuver"/> compiled. The engine is on <see cref="ImpulseManeuver"/> since lot L5b (decisions 48 and 93 of #668): an attitude burns
        /// nothing, and the spacecraft it orients is the one whose plan holds it.
        /// </remarks>
        private protected Maneuver(CelestialItem maneuverCenter, Time minEpoch, TimeSpan holdDuration)
        {
            GivenCenter = ManeuverCenter = maneuverCenter;
            GivenMinEpoch = minEpoch;
            HoldDuration = holdDuration;
        }

        /// <summary>
        /// The state a preview reads (<see cref="ImpulseManeuver.ComputeDeltaV"/>, <see cref="Attitude.ComputeStateOrientation"/>):
        /// <paramref name="stateVector"/> about the centre the maneuver was given (<see cref="GivenCenter"/>), as the
        /// execution takes it, in its own frame, or about its own observer when the maneuver was given none (decision 50 of
        /// #668, decided by S. Guillet, 2026-11-23: the given centre, or the state's observer, never the last run's).
        /// </summary>
        private protected StateVector PreviewState(StateVector stateVector)
        {
            return GivenCenter is null ? stateVector : stateVector.RelativeTo(GivenCenter, Aberration.None).ToStateVector();
        }

        /// <summary>
        /// The maneuvers of the chain from <paramref name="head"/>, in order, each once.
        /// </summary>
        /// <param name="head">The first maneuver; null for none.</param>
        /// <returns>The maneuvers of the chain.</returns>
        /// <exception cref="InvalidOperationException">The chain is a cycle: a maneuver appears in it twice, which
        /// <see cref="Spacecraft.SetManeuvers"/> rejects, kept as a guard of the walks of the chain (#585).</exception>
        internal static List<Maneuver> Chain(Maneuver head)
        {
            var chain = new List<Maneuver>();
            var visited = new HashSet<Maneuver>(ReferenceEqualityComparer.Instance);
            for (var maneuver = head; maneuver != null; maneuver = maneuver.NextManeuver)
            {
                if (!visited.Add(maneuver))
                {
                    throw new InvalidOperationException(
                        $"The maneuver chain is a cycle: the {maneuver.GetType().Name} appears in it twice, and the chain would never end. " +
                        "A maneuver appears in a chain once; a repeated burn is a new maneuver.");
                }

                chain.Add(maneuver);
            }

            return chain;
        }

        /// <summary>
        /// Clears what a propagation set on the maneuvers of the chain from <paramref name="head"/> (<see cref="Reset"/>),
        /// in a loop, so that a long chain does not use the stack (#585).
        /// </summary>
        /// <exception cref="InvalidOperationException">The chain is a cycle (<see cref="Chain"/>); nothing is reset.</exception>
        internal static void ResetChain(Maneuver head)
        {
            foreach (var maneuver in Chain(head))
            {
                maneuver.Reset();
            }
        }

        /// <summary>
        /// Refuses a <paramref name="gate"/> this maneuver can no longer be executed after: the
        /// end of the window of the maneuver before it, in the current propagation. A maneuver that waits for a crossing
        /// takes any; a <see cref="DeltaVManeuver"/> has a date.
        /// </summary>
        /// <param name="gate">The end of that window.</param>
        /// <param name="preceding">The maneuver before this one.</param>
        /// <exception cref="Exceptions.MissedManeuverException">The date of this maneuver is before <paramref name="gate"/>.</exception>
        internal virtual void CheckPropagationGate(in Time gate, Maneuver preceding)
        {
        }

        /// <summary>
        /// Opens the gate of the current propagation before <paramref name="windowEnd"/> when the window of the maneuver before
        /// this one ends there or after and this maneuver still accepts it (<see cref="CheckPropagationGate"/>). A maneuver
        /// that waits for a crossing keeps its gate; a <see cref="DeltaVManeuver"/> has a date.
        /// </summary>
        /// <param name="windowEnd">The end of the propagated window.</param>
        internal virtual void OpenGateBeforeTheEnd(in Time windowEnd)
        {
        }

        /// <summary>
        /// Refuses the end of a propagation, at <paramref name="windowEnd"/>, that leaves this maneuver in standby while its
        /// date is inside the window; any other maneuver may stay in standby.
        /// </summary>
        /// <param name="windowEnd">The end of the propagated window.</param>
        /// <param name="waitedFor">The first maneuver of the plan the propagation did not execute.</param>
        /// <exception cref="Exceptions.MissedManeuverException">The date of this maneuver is inside the window.</exception>
        internal virtual void CheckNotMissed(in Time windowEnd, Maneuver waitedFor)
        {
        }

        /// <summary>
        /// Raises the gate of the current propagation to <paramref name="gate"/> when there is none yet or it is later, never
        /// lowers it; <see cref="Reset"/> clears it (#573).
        /// </summary>
        /// <param name="gate">The end of the window of the previous maneuver of the chain.</param>
        internal void RaisePropagationGate(Time gate)
        {
            gate = OpeningOf(gate);
            if (!PropagationGate.HasValue || gate > PropagationGate.Value)
            {
                PropagationGate = gate;
            }
        }

        /// <summary>
        /// The opening of the gate of this maneuver for the end of the window of the maneuver before it: that end, or the
        /// tick before the date of a <see cref="DeltaVManeuver"/> when the end is at that date or one tick after it (#1081).
        /// </summary>
        internal virtual Time OpeningOf(in Time gate) => gate;

        /// <summary>
        /// Sets the gate of the current propagation to <paramref name="gate"/>, earlier or later than the one it replaces;
        /// <see cref="Reset"/> clears it (#573). About the Earth, the propagation sets it to the end of the window of the
        /// impulse before, counted in TT seconds from its event, which replaces the end in TDB seconds that
        /// <see cref="ImpulseManeuver.TryExecute"/> raised it to (#547). In a chain, the maneuver before is the only one to
        /// set it, so the replacement loses no other gate.
        /// </summary>
        /// <param name="gate">The end of the window of the previous maneuver of the chain, in TT seconds from its event.</param>
        internal void SetPropagationGate(Time gate)
        {
            PropagationGate = OpeningOf(gate);
        }

        /// <summary>
        /// Puts back the gate the maneuver had before an attitude of a run raised it, when the run ends without reaching that
        /// attitude's activation (#794, step 3 of #850).
        /// </summary>
        internal void RestorePropagationGate(Time? gate)
        {
            PropagationGate = gate;
        }

        /// <summary>
        /// Clears what a propagation set on this maneuver: the fuel burned, the windows and the gate of the propagation, so
        /// that <see cref="MinEpoch"/> is again the minimum epoch the maneuver was given (#573), and the centre the run
        /// resolved, so that <see cref="ManeuverCenter"/> is again the one it was given (decision 63 of #668). The next maneuvers of
        /// the chain are reset by <see cref="ResetChain"/>, which <c>Spacecraft.ResetPropagation</c> calls at the start of
        /// every propagation, once the checks of <see cref="Propagator.PropagatorBase.Propagate"/> pass, on every path (#583)
        /// (a loop since #585, no longer a recursion).
        /// </summary>
        internal virtual void Reset()
        {
            FuelBurned = 0.0;
            ManeuverWindow = ThrustWindow = null;
            PropagationGate = null;
            ManeuverCenter = GivenCenter;
        }
    }
}