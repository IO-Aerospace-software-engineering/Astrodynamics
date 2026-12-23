// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Events;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Maneuver;

/// <summary>
/// A burn of a given delta-V at a given date: a burn already decided, such as one of an operations plan or of an OPM
/// (<see cref="Ccsds.Opm.GetManeuvers"/>).
/// </summary>
/// <remarks>
/// <para>
/// The date is that of the impulse, at which the state takes the whole delta-V: the centroid of the thrust, not its start
/// (<see cref="ImpulseManeuver.ThrustLeadFraction"/>). The burn of duration dt it stands for starts f dt before, f close
/// to 1/2; <c>MAN_EPOCH_IGNITION</c> of an OPM is that start.
/// </para>
/// <para>
/// An <see cref="Propagator.Integrators.RK78Integrator"/> burns at the date, its label the date
/// (#1081); a
/// <see cref="Propagator.Integrators.VVIntegrator"/> at the first end of a step at or after it, as for every maneuver, so up
/// to a step late: give it a date on its steps.
/// </para>
/// <para>
/// A date inside the propagated window is never lost in silence. The run throws a <see cref="MissedManeuverException"/>
/// that gives the maneuver and the reason when the date is before the start of the window, is before the end of the window of the maneuver
/// before it in the plan, or is reached while a maneuver before it has not been executed. A date after the end of the window is not
/// reached: the maneuver stays in the plan, not executed, as every other. A maneuver before it that ends up to 4 ms after
/// the date delays the burn to that end: a hold counts TT seconds about the Earth and TDB seconds elsewhere, and TDB − TT
/// varies by less than that.
/// </para>
/// </remarks>
public sealed class DeltaVManeuver : ImpulseManeuver
{
    // More than TDB - TT can change between two dates (1.66 ms either side of its mean, and its smaller terms)
    private const long LateToleranceTicks = 4 * TimeSpan.TicksPerMillisecond;

    // The label of a step end and the date, each rounded to the tick from its own scale, are up to one tick apart: the
    // integrators then place the burn at the date (EventDate, #1081)
    private const long LabelToleranceTicks = 1;

    private readonly long _tdbTicks;
    private bool _searchStarted;

    /// <summary>The date of the impulse, in the scale it was given in.</summary>
    public Time Epoch { get; }

    /// <summary>The components of the delta-V on <see cref="Axes"/>, in m/s, as given.
    /// <see cref="ImpulseManeuver.DeltaV"/> holds the vector of the last run, in the frame of the propagation.</summary>
    public Vector3 Components { get; }

    /// <summary>The axes of <see cref="Components"/>.</summary>
    public DeltaVAxes Axes { get; }

    /// <summary>
    /// Creates the burn of <paramref name="deltaV"/> at <paramref name="epoch"/>.
    /// </summary>
    /// <param name="epoch">The date of the impulse, in any scale.</param>
    /// <param name="deltaV">The delta-V in m/s, its components on <paramref name="axes"/>.</param>
    /// <param name="axes">The axes of <paramref name="deltaV"/>: the ICRF, or the local axes of the state at the burn about
    /// the maneuver centre.</param>
    /// <param name="engine">The engine; null for the only engine of the spacecraft, which the run infers.</param>
    /// <param name="holdDuration">Duration to hold after the maneuver; zero by default.</param>
    /// <param name="maneuverCenter">The body the local axes are about; null for the centre the run infers, the observer of
    /// the initial orbit (required in SSB mode for local axes, not read for <see cref="DeltaVAxes.Icrf"/>).</param>
    /// <exception cref="ArgumentException"><paramref name="deltaV"/> has a component that is not finite, or
    /// <paramref name="axes"/> is <see cref="DeltaVAxes.Other"/>, axes the library does not turn.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="axes"/> is not a value of the enumeration, or
    /// <paramref name="holdDuration"/> is negative.</exception>
    public DeltaVManeuver(Time epoch, Vector3 deltaV, DeltaVAxes axes, Engine engine = null, TimeSpan holdDuration = default,
        CelestialItem maneuverCenter = null) : base(engine, default, holdDuration, maneuverCenter)
    {
        if (!double.IsFinite(deltaV.X) || !double.IsFinite(deltaV.Y) || !double.IsFinite(deltaV.Z))
        {
            throw new ArgumentException($"The components of the delta-V must be finite: {deltaV}.", nameof(deltaV));
        }

        if (!Enum.IsDefined(axes))
        {
            throw new ArgumentOutOfRangeException(nameof(axes), axes, "Unknown axes of a delta-V.");
        }

        if (axes == DeltaVAxes.Other)
        {
            throw new ArgumentException("The library does not turn the axes DeltaVAxes.Other: turn the delta-V to the ICRF at its date first.",
                nameof(axes));
        }

        Epoch = epoch;
        Components = deltaV;
        Axes = axes;
        _tdbTicks = epoch.ToTdb().DateTime.Ticks;
    }

    /// <summary>
    /// The seconds from <see cref="Epoch"/> to the epoch of the state, in TDB: zero at the date of the burn.
    /// </summary>
    /// <param name="localState">The state, of which the epoch alone is read.</param>
    public override double ComputeEventValue(StateVector localState) => (double)TicksSinceEpoch(localState.Epoch) / TimeSpan.TicksPerSecond;

    /// <inheritdoc />
    public override CrossingDirection EventCrossingDirection => CrossingDirection.NegativeToPositive;

    /// <inheritdoc />
    internal override Time? EventDate => Epoch;

    /// <inheritdoc />
    /// <remarks>
    /// The first evaluation of a run is at the start of the search: the start of the window, or the end of the window of the
    /// maneuver before this one. A date past there has no crossing left: it is refused, or, within the tolerances, taken as
    /// about to come, so that the burn is at the start of the search. A step end one tick from the date is the date.
    /// </remarks>
    internal override double ComputeEventValueInRun(StateVector localState)
    {
        long ticks = TicksSinceEpoch(localState.Epoch);
        if (!_searchStarted)
        {
            if (ticks > LateToleranceTicks)
            {
                throw new MissedManeuverException(
                    $"{Description} can no longer be executed: its date is before {Labelled(localState.Epoch)}, where the propagation starts to search for it. " +
                    "Start the propagation at or before the date, or take the maneuver out of the plan.", this,
                    // An IIntegrator outside the library may evaluate it first after the start, or after its gate
                    RunStart is { } start && TicksSinceEpoch(start) <= LateToleranceTicks
                        ? MissedManeuverReason.IntegratorMissedDate
                        : MissedManeuverReason.DateBeforeStart);
            }

            _searchStarted = true;
            if (ticks >= -LabelToleranceTicks)
            {
                return -1.0 / TimeSpan.TicksPerSecond;
            }
        }

        return System.Math.Abs(ticks) <= LabelToleranceTicks ? 0.0 : (double)ticks / TimeSpan.TicksPerSecond;
    }

    /// <inheritdoc />
    protected override Vector3 Execute(StateVector stateVector) => Axes.ToFrameOf(Components, stateVector);

    /// <inheritdoc />
    /// <remarks>A delta-V on the ICRF is the same about any centre.</remarks>
    internal override bool ReadsCenter => Axes != DeltaVAxes.Icrf;

    /// <inheritdoc />
    internal override void CheckPropagationGate(in Time gate, Maneuver preceding)
    {
        if (TicksSinceEpoch(gate) > LateToleranceTicks)
        {
            throw new MissedManeuverException(
                $"{Description} can no longer be executed: the window of the {preceding.GetType().Name} before it in the plan ends after its date, at {Labelled(gate)}. " +
                "Shorten the hold or the burn of that maneuver, order the plan by date, or move the date.", this,
                MissedManeuverReason.PrecedingWindowEndsAfterDate, preceding, Labelled(gate));
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// A hold up to the end of the window can end a few ticks after it, and one up to a date in another time scale up to
    /// <see cref="LateToleranceTicks"/> after: the run never reached that gate, and refused a date inside the window
    /// (#1085). The last tick of the window, so that its end, whatever the rounding of its label, is after the gate.
    /// </remarks>
    internal override void OpenGateBeforeTheEnd(in Time windowEnd)
    {
        var last = windowEnd.ToTdb().Add(TimeSpan.FromTicks(-1));
        if (PropagationGate is { } gate && gate > last && TicksSinceEpoch(windowEnd) >= -LabelToleranceTicks)
        {
            SetPropagationGate(last);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// A hold up to the date ends at its label or at the tick beside it, and a step of
    /// <see cref="Propagator.Integrators.VVIntegrator"/> on the date too, by the rounding of the labels: the gate opens a
    /// tick before the date, so that the step end finds it open.
    /// </remarks>
    internal override Time OpeningOf(in Time gate) =>
        TicksSinceEpoch(gate) is >= 0 and <= LabelToleranceTicks ? Epoch.ToTdb().Add(TimeSpan.FromTicks(-LabelToleranceTicks)) : gate;

    /// <inheritdoc />
    internal override void CheckNotMissed(in Time windowEnd, Maneuver waitedFor)
    {
        if (TicksSinceEpoch(windowEnd) >= -LabelToleranceTicks)
        {
            bool searched = ReferenceEquals(waitedFor, this);
            // A burn at the very end leaves no time to search for this one, though its window ends within the tolerance of the
            // date: that burn prevents it, not the integrator (review of #1080). A hold no longer does (#1085)
            if (searched && Preceding() is ImpulseManeuver { ManeuverWindow: { } window } burn && window.EndDate > windowEnd)
            {
                throw new MissedManeuverException(
                    $"{Description} was not executed: the window of the {burn.GetType().Name} before it in the plan ends at {Labelled(window.EndDate)}, " +
                    $"after the propagated window, which ends at {Labelled(windowEnd)}. End the window after both, or make them one burn.", this,
                    MissedManeuverReason.PrecedingWindowEndsAfterDate, burn, Labelled(window.EndDate));
            }

            throw new MissedManeuverException(
                $"{Description} was not executed, and its date is inside the propagated window, which ends at {Labelled(windowEnd)}" +
                (searched
                    // An IIntegrator outside the library labels its steps in TDB seconds, whatever the time argument of the run
                    ? ": the integrator ended before it. End the window after the date."
                    : $": it waited for the {waitedFor.GetType().Name} before it in the plan, which was not executed. " +
                      "Order the plan by date, or take that maneuver out of it."), this,
                searched ? MissedManeuverReason.IntegratorMissedDate : MissedManeuverReason.PrecedingManeuverNotExecuted,
                searched ? null : waitedFor);
        }
    }

    /// <inheritdoc />
    internal override void Reset()
    {
        _searchStarted = false;
        base.Reset();
    }

    // The maneuver right before this one in its plan, or null
    private Maneuver Preceding()
    {
        Maneuver previous = null;
        foreach (var maneuver in PlanOwner?.Maneuvers ?? [])
        {
            if (ReferenceEquals(maneuver, this)) return previous;
            previous = maneuver;
        }

        return null;
    }

    private long TicksSinceEpoch(in Time time) => time.ToTdb().DateTime.Ticks - _tdbTicks;

    // An epoch of the run in the scale of the date, for the messages
    private Time Labelled(in Time time) => time.ConvertTo(Epoch.Scale);

    private string Description => $"The DeltaVManeuver of {Epoch}{(PlanOwner is { } owner ? $" of {owner.Name} ({owner.NaifId})" : string.Empty)}";
}
