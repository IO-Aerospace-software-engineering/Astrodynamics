// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Propagator;

/// <summary>
/// Complete propagation trajectory spanning multiple segments.
/// At maneuver boundaries, returns the post-maneuver state for epochs at or after the event.
/// </summary>
/// <remarks>
/// <para>
/// Built by the propagators of the library only: its constructor and mutators are internal, and its collections
/// (<see cref="Segments"/>, <see cref="Maneuvers"/>, and the steps of each segment) are read-only views, so a published
/// solution cannot be changed (decision 55 of #668, decided by S. Guillet, 2026-11-23, #796: before 11.0.0 a caller could
/// add a segment or a step, extending its window, or replace an output state). An <see cref="IPropagator"/> implemented
/// outside the library subclasses <see cref="PropagatorBase"/>, or returns the solution of a library propagator it
/// delegates to.
/// </para>
/// <para>
/// The solution is the one source of a propagated trajectory (#955, decided by S. Guillet, 2026-12-11): a propagation
/// stores its accepted steps and nothing else, the spacecraft reads its solution at the epoch asked
/// (<c>GetEphemeris</c>, the window searches, the conjunction analysis, the OPM), and a grid of states is an explicit
/// request, <see cref="Sample"/>. The output states of 11.x (<c>StateVectors</c>, every <c>PropagationOptions.OutputStep</c>)
/// are removed: their states were those of <see cref="GetStateVector"/> at their epochs, bit for bit.
/// </para>
/// </remarks>
public sealed class PropagationSolution
{
    private readonly List<PropagationSegment> _segments = new();
    private readonly ReadOnlyCollection<PropagationSegment> _segmentsView;

    /// <summary>A solution of no segment, filled by the propagator that builds it.</summary>
    internal PropagationSolution()
    {
        _segmentsView = _segments.AsReadOnly();
    }

    /// <summary>
    /// Ordered propagation segments, a read-only view.
    /// </summary>
    public IReadOnlyList<PropagationSegment> Segments => _segmentsView;

    /// <summary>
    /// The maneuvers the run executed, one record each in execution order, attitudes included (decision 57 of #668,
    /// decided by S. Guillet, 2026-11-23): the values of this run, which a later run does not change, unlike those of the
    /// definitions (decision 52). Empty for a run that executed none, a <see cref="TlePropagator"/> solution and a
    /// solution built otherwise.
    /// </summary>
    public IReadOnlyList<ExecutedManeuver> Maneuvers { get; internal set; } = Array.AsReadOnly(Array.Empty<ExecutedManeuver>());

    /// <summary>
    /// The dynamics of the propagation, kept in RK7(8) for the evaluations of the variational equations after it; null
    /// for another integrator.
    /// </summary>
    /// <remarks>
    /// Those of the run that executed the plan: a segment computed by another run, the past of
    /// <see cref="PropagationOptions.CarryInitialState"/>, carries its own (<see cref="DynamicsOf"/>), of the same forces and
    /// settings.
    /// </remarks>
    internal PropagationDynamics Dynamics { get; set; }

    /// <summary>
    /// The dynamics that computed <paramref name="segment"/>, a segment of this solution, null for an integrator that keeps
    /// none.
    /// </summary>
    internal PropagationDynamics DynamicsOf(PropagationSegment segment) => segment.Dynamics ?? Dynamics;

    /// <summary>
    /// The epoch of the state the propagation started from, a TDB label, from which Φ, Ψ and Q count, when it is not the
    /// start of the window: that of the initial orbital parameters with
    /// <see cref="PropagationOptions.CarryInitialState"/>, and for a solution carried back in time; null otherwise.
    /// </summary>
    internal Time? StateEpoch { get; set; }

    /// <summary>
    /// With <see cref="PropagationOptions.CarryInitialState"/>, the segment that carried the state, without the plan, from
    /// its epoch to the start of the run that executed it, when they differ; null otherwise. It is no part of the
    /// trajectory: the plan takes its place there. The replay of the variational equations by the conjunction analysis
    /// starts with it.
    /// </summary>
    internal PropagationSegment Carry { get; set; }

    /// <summary>
    /// The spacecraft the propagation propagated (the instance the propagator was given), set by
    /// <see cref="PropagatorBase"/> and <see cref="TlePropagator"/>; null for a solution built by hand. The conjunction
    /// analysis refuses a solution passed for another spacecraft (#683).
    /// </summary>
    internal Body.Spacecraft.Spacecraft Owner { get; init; }

    /// <summary>
    /// The force model of the propagation, kept without the steps by RK7(8) and Velocity-Verlet, for the avoidance
    /// options of the conjunction assessment (#402) and the steps of Velocity-Verlet beyond the ends of the solution
    /// (<see cref="StateWithin"/>, #955); null for another integrator.
    /// </summary>
    internal PropagationForceModel ForceModel { get; set; }

    /// <summary>
    /// The impulses of the propagation, in epoch order, each with the state of the integrator at its event before the
    /// maneuver executes and the state the maneuver gives, in the frame of the propagation (#540): the arcs of the SPK of
    /// the spacecraft (<c>Spacecraft.WriteEphemeris</c>, the #579 group of impulses within 2 µs) and the impulses of its
    /// trajectory (the occultation step, decision 106 of #668). Empty for a solution built otherwise.
    /// </summary>
    internal IReadOnlyList<ImpulseBoundary> Impulses { get; set; } = Array.Empty<ImpulseBoundary>();

    /// <summary>
    /// The attitude timeline of the run, frozen on its solution (#539, #955 C9): the attitude of the spacecraft at every
    /// epoch of the solution, its law evaluated on the state there; null for a solution of <see cref="TlePropagator"/> or
    /// one built by hand.
    /// </summary>
    internal AttitudeTimeline Attitude { get; set; }

    /// <summary>
    /// The rotation from the frame of the propagation to ICRF, constant for an inertial frame, read once by the run at the
    /// start of its window; null when the propagation runs in ICRF. The reads of the spacecraft take it (#535), so that a
    /// read at an epoch is bit for bit the state the former output there stored.
    /// </summary>
    internal Quaternion? ToIcrfRotation { get; set; }

    /// <summary>
    /// The time argument of the propagation, which maps an epoch to the seconds of its segments (#501): TT about the
    /// Earth, TDB about any other central body; TDB for a solution built by hand.
    /// </summary>
    internal PropagationTimeArgument TimeArgument { get; set; } = PropagationTimeArgument.Tdb;

    /// <summary>
    /// The label of the end of the window, set by every numerical propagation (#955: before, only when its output grid
    /// did not end there, #741); null for a solution of <see cref="TlePropagator"/> or one built by hand, whose end is that
    /// of its last segment.
    /// </summary>
    internal Time? WindowEnd { get; set; }

    /// <summary>
    /// The epoch of the end of the propagation: the end of its window when it ends there
    /// (<see cref="WindowEnd"/>), otherwise the end of the last segment as the time argument maps it,
    /// <c>BaseEpoch.AddSeconds(Duration)</c> in TDB.
    /// </summary>
    internal Time End
    {
        get
        {
            var last = LastSegment;
            return WindowEnd ?? TimeArgument.EpochAt(last.BaseEpoch, last.DurationSeconds);
        }
    }

    /// <summary>
    /// The propagated window, to one tick: from the base of the first segment, the TDB label of the start of the
    /// propagation, to the end of the propagation (the end of its window, one tick off at most when the window was not
    /// given in TDB), in TDB labels. The reads of the solution (<see cref="GetStateVector"/>,
    /// <see cref="GetStateTransitionMatrix"/>, <see cref="GetParameterSensitivity"/>, <see cref="GetCovariance"/>,
    /// <see cref="GetExtendedCovariance"/>) accept an epoch of any scale within it, as the seconds of the time argument
    /// read it, one tick allowed at each end, and throw <see cref="ArgumentOutOfRangeException"/> naming it outside
    /// (decision 53 of #668, decided by S. Guillet, 2026-11-23; choice 8 of the re-baseline of #668).
    /// </summary>
    /// <exception cref="InvalidOperationException">The solution holds no segment.</exception>
    public Window Window => new(_segments.Count > 0
        ? _segments[0].BaseEpoch
        : throw new InvalidOperationException("Solution contains no segments."), End.ToTdb());

    private PropagationSegment LastSegment =>
        _segments.Count > 0 ? _segments[^1] : throw new InvalidOperationException("Solution contains no segments.");

    /// <summary>
    /// The state at <paramref name="t"/> seconds of the time argument from the start of the propagation, without going
    /// through a <see cref="Time"/> label, which holds TT₀ + t to the tick only (up to 7.5e-4 m in LEO): the reads of the
    /// references at an exact elapsed time. The segment is the last one whose base is at or before t, as
    /// <see cref="InterpolateAt"/> picks it.
    /// </summary>
    internal (Vector3 position, Vector3 velocity) InterpolateAtElapsed(double t)
    {
        var segment = SegmentAtElapsed(t, out double local);
        return DynamicsOf(segment) is { } dynamics ? dynamics.StateAt(segment, local) : segment.InterpolateAt(local);
    }

    /// <summary>
    /// <see cref="EvaluateVariational"/> at <paramref name="t"/> seconds of the time argument from the start of the
    /// propagation, as <see cref="InterpolateAtElapsed"/> reads the state: the reads of the references at an exact
    /// elapsed time (Φ to 1e-12 against GMAT, where a label leaves 1e-10).
    /// </summary>
    internal void EvaluateVariationalAtElapsed(double t, Span<double> y, Span<double> q)
    {
        var segment = VariationalSegmentAtElapsed(t, out double local);
        DynamicsOf(segment).Evaluate(segment, local, y, q);
    }

    /// <summary><see cref="EvaluateCovariance"/> at <paramref name="t"/> seconds of the time argument from the start of
    /// the propagation.</summary>
    internal void EvaluateCovarianceAtElapsed(double t, Span<double> covariance)
    {
        var segment = VariationalSegmentAtElapsed(t, out double local);
        DynamicsOf(segment).EvaluateCovariance(segment, local, covariance, false);
    }

    private PropagationSegment VariationalSegmentAtElapsed(double t, out double local)
    {
        var segment = SegmentAtElapsed(t, out local);
        local = System.Math.Min(local, segment.DurationSeconds);
        if (Dynamics == null)
            throw new InvalidOperationException(
                "The solution holds no variational data: the propagation did not integrate the variational equations.");

        return segment;
    }

    // The segment that holds t seconds of the time argument from the start, the later one at a boundary as SegmentAt
    // picks it, and the seconds from its base; a segment base is SecondsBetween(start, base) from the start, which the
    // event time carried to the tick grid (OnEpochGrid) makes the event time to the rounding
    private PropagationSegment SegmentAtElapsed(double t, out double local)
    {
        if (_segments.Count == 0)
            throw new InvalidOperationException("Solution contains no segments.");

        var start = _segments[0].BaseEpoch;
        for (int i = _segments.Count - 1; i > 0; i--)
        {
            double offset = TimeArgument.SecondsBetween(start, _segments[i].BaseEpoch);
            if (t - offset >= 0.0)
            {
                local = t - offset;
                return _segments[i];
            }
        }

        local = System.Math.Max(t, 0.0);
        return _segments[0];
    }

    /// <summary>
    /// The observer of the states of the solution, its central body (the Sun when the initial orbital parameters are
    /// relative to a star or a barycenter), set by the propagator: the TLE's Earth for a <see cref="TlePropagator"/>
    /// solution; null for a solution built by hand (decision 53 of #668, decided by S. Guillet, 2026-11-23; internal
    /// before 11.0.0).
    /// </summary>
    public ILocalizable Observer { get; internal set; }

    /// <summary>
    /// The frame of the states of the solution, the inertial frame of the propagation, set by the propagator:
    /// <see cref="Frames.Frame.TEME"/> for a <see cref="TlePropagator"/> solution; null for a solution built by hand
    /// (decision 53 of #668, decided by S. Guillet, 2026-11-23; internal before 11.0.0).
    /// </summary>
    public Frame Frame { get; internal set; }

    /// <summary>
    /// The system of the propagation, that of its central body (<see cref="Observer"/>): the centre, the inertial axes, the
    /// time scale and the gravitational parameter that the run took together; null for a solution built by hand.
    /// </summary>
    public ReferenceSystem ReferenceSystem => (Observer as CelestialBody)?.ReferenceSystem;

    /// <summary>
    /// The options of the propagation of the state transition matrix and of the covariance;
    /// <see cref="CovariancePropagationOptions.None"/> when the propagation did not integrate them, a
    /// <see cref="TlePropagator"/> solution and a solution built otherwise included (decision 56 of #668, decided by S.
    /// Guillet, 2026-11-23: null before 11.0.0, so a test <c>== null</c> is now always false).
    /// </summary>
    public CovariancePropagationOptions CovariancePropagation { get; internal set; } = CovariancePropagationOptions.None;

    /// <summary>
    /// The resolved settings of a propagation built from <see cref="PropagationOptions"/> (R06 of #668, D1 rule 10), with
    /// no null left where a value applies: the integrator, the output step, the third bodies of the run (the central body
    /// aside), the forces, the geopotential of the central body (null for a point mass), the atmosphere of its drag (its
    /// model, the one the library knows for a body without one, or null;
    /// <see cref="Body.CelestialBody.Atmosphere"/>), and the covariance options it ran with
    /// (<see cref="CovariancePropagationOptions.None"/> when it propagated none). Passed back to the same entry point,
    /// they repeat the run. Null for a propagation built otherwise (the constructors that take an integrator, the
    /// builder, <see cref="TlePropagator"/>).
    /// </summary>
    public PropagationOptions Options { get; internal set; }

    /// <summary>Why the propagation did not propagate the covariance, for the message of <see cref="GetCovariance"/>.</summary>
    internal string CovarianceAbsence { get; set; }

    // The InvalidOperationException of a covariance read on a solution that holds none, saying why (R06 of #668)
    private void RequireCovariance()
    {
        if (Dynamics?.Covariance == null)
        {
            throw new InvalidOperationException(
                "The solution holds no covariance: the propagation did not propagate the covariance, " +
                (CovarianceAbsence != null
                    ? "because " + CovarianceAbsence
                    : "which needs the RK7(8) integrator, CovariancePropagationOptions in Covariance mode (or, through " +
                      "PropagationOptions, Auto) and a covariance on the initial orbital parameters at the start of the " +
                      "window."));
        }
    }

    /// <summary>
    /// The force parameters of the columns of the sensitivity Ψ (<see cref="GetParameterSensitivity"/>), in their order:
    /// Cd with atmospheric drag, then Cr with a radiation force. Empty when the propagation did not integrate the
    /// variational equations, or has none of these forces.
    /// </summary>
    public IReadOnlyList<ForceParameter> SensitivityParameters =>
        ParametersOf(Dynamics?.Options?.Parameters ?? ForceParameters.None);

    /// <summary>
    /// The consider parameters, in the order of the rows and columns 7 and after of the extended covariance
    /// (<see cref="GetExtendedCovariance"/>): Cd, Cr, then the density of the air. Empty without the covariance or without consider parameters.
    /// </summary>
    public IReadOnlyList<ForceParameter> ExtendedCovarianceParameters =>
        Dynamics?.Covariance != null && Dynamics.Options.ConsiderParameters is { } consider ? consider.Ordered : [];

    /// <summary>
    /// Add a completed segment to the solution; internal since 11.0.0 (decision 55 of #668).
    /// </summary>
    internal void AddSegment(PropagationSegment segment)
    {
        if (segment == null) throw new ArgumentNullException(nameof(segment));
        _segments.Add(segment);
    }

    /// <summary>This solution, once <paramref name="segment"/> is added to it.</summary>
    internal PropagationSolution With(PropagationSegment segment)
    {
        AddSegment(segment);
        return this;
    }

    /// <summary>
    /// Position and velocity at the given epoch, in the frame of the propagation and relative to its central body.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For an RK7(8) propagation, the state is the continuous extension of order 8 of the accepted step that contains the
    /// epoch (#961, <see cref="Integrators.RK78ContinuousExtension"/>), so it has the accuracy of the integrator; at a step
    /// boundary, the stored state is returned, and at the event that ends a segment the state the propagation restarted
    /// from. The first read inside a step computes its extension, 19 evaluations of the forces (20 for the last step of a
    /// segment), under the lock of the forces of the propagator, one per instance, shared by the solutions of all its runs
    /// and held by each run (#782); a later read of the step is the polynomial, without the lock.
    /// </para>
    /// <para>
    /// For another integrator, the state is the cubic Hermite interpolation of the accepted step
    /// (<see cref="PropagationSegment.InterpolateAt(double)"/>).
    /// </para>
    /// <para>
    /// Within one tick before the end of an RK7(8) run, where the end of a window not given in TDB lands, the state at
    /// the instant asked from the stored end of the last step, without its extension (#980, <see cref="InEndBand"/>).
    /// </para>
    /// <para>
    /// At a maneuver, the state after the maneuver is returned for epochs at or after it, the epoch of the maneuver in any
    /// time scale included (#1053). Before the solution, its first state; after it, its last state.
    /// </para>
    /// <para>
    /// The epoch may be in any time scale: an epoch and its conversion to another frame read the same instant, to the
    /// tick of their labels, and so do the other readers of the solution (#507).
    /// </para>
    /// <para>
    /// Internal since 11.0.0 (decision 54 of #668, decided by S. Guillet, 2026-11-23): the library's readers that rely on
    /// its clamp (the reads of the spacecraft, the SPK, the conjunction analysis); the public reader is
    /// <see cref="GetStateVector"/>, which names the frame and the observer and throws outside <see cref="Window"/>.
    /// </para>
    /// </remarks>
    internal (Vector3 position, Vector3 velocity) InterpolateAt(Time epoch)
    {
        var segment = SegmentAt(epoch, out double t);
        if (InEndBand(segment, t, out double d))
            return TaylorFromEnd(segment, d);

        return DynamicsOf(segment) is { } dynamics ? dynamics.StateAt(segment, t) : segment.InterpolateAt(t);
    }

    /// <summary>
    /// Whether <paramref name="t"/>, seconds of the time argument from the base of <paramref name="segment"/>, lies within
    /// one tick (<see cref="EpochTick"/>) before the end of an RK7(8) run, its distance <paramref name="d"/> to the end,
    /// negative (#980, D1 (d), decided by S. Guillet, 2026-12-15). About the Earth a run starts at the TDB label of the
    /// start of its window and lasts the TT seconds of the window as given, so on a window not given in TDB the label of
    /// its end, and its end as given, land within a tick of the end of the run, before or after it by the sub-tick
    /// roundings of the labels; with several segments, within an ulp of it on any window. A read there is the instant it
    /// names, from the stored end of the last step, without the continuous extension of that step (20 evaluations of the
    /// forces, #961): the state by <see cref="TaylorFromEnd"/>, the variational values by their first-order kinematic step
    /// (<see cref="KinematicRows"/>, <see cref="KinematicCovariance"/>), within an ulp of the extension at the same instant.
    /// The tick after the end keeps its clamp to the end (D2 (i)); a segment ended by an event (an impulse at the end of
    /// the window, #575) and the restart reads (#961 D5, #970 D3) keep their rules; Velocity-Verlet keeps its Hermite.
    /// </summary>
    private bool InEndBand(PropagationSegment segment, double t, out double d)
    {
        d = 0.0;
        if (Dynamics == null || WindowEnd == null || _segments.Count == 0 || !ReferenceEquals(segment, _segments[^1]) ||
            segment.Steps.Count == 0 || segment.EventTime != null)
            return false;

        d = t - segment.DurationSeconds;
        return d < 0.0 && d >= -EpochTick;
    }

    /// <summary>
    /// The state <paramref name="d"/> seconds from the end of the last step of <paramref name="segment"/>, |d| at most a
    /// tick: its Taylor expansion of order 2 from the stored end, r + v d + a d²/2 and v + a d, a the acceleration the step
    /// stored at its end (its 13th stage, the first stage of the steps beyond the end too, #955 C7). The truncation is
    /// about the jerk d³/6, 2e-24 m in LEO, and the difference of a from the acceleration at the end enters through
    /// d²/2; measured within an ulp of the position of the extension at the same instant (#980, M2).
    /// </summary>
    private static (Vector3 Position, Vector3 Velocity) TaylorFromEnd(PropagationSegment segment, double d)
    {
        var step = segment.Steps[^1];
        return (step.EndPosition + step.EndVelocity * d + step.EndAcceleration * (0.5 * d * d),
            step.EndVelocity + step.EndAcceleration * d);
    }

    /// <summary>
    /// The first-order step of Y = [Φ | Ψ] over <paramref name="d"/> seconds from its value at the end: the derivative of
    /// its position rows is its velocity rows, whatever the forces, so they move by d times the velocity rows; the velocity
    /// rows, whose derivative needs the Jacobian of the forces, move by about |∂a/∂r| d relative (1e-13 in LEO), and are
    /// held. Within 3.4e-14 of the largest term of the extension at the same instant (#980, M2).
    /// </summary>
    private static void KinematicRows(Span<double> y, int columns, double d)
    {
        for (int i = 0; i < 3; i++)
        for (int j = 0; j < columns; j++)
            y[i * columns + j] += d * y[(i + 3) * columns + j];
    }

    /// <summary>
    /// The first-order step of an m×m covariance whose first six rows and columns are the state, over
    /// <paramref name="d"/> seconds from its value at the end: C + d (E C + C Eᵀ), E moving the velocity rows onto the
    /// position rows, the kinematic part of Ċ = A C + C Aᵀ (+ Q̇, whose process noise enters the velocity rows), as
    /// <see cref="KinematicRows"/>.
    /// </summary>
    private static void KinematicCovariance(Span<double> c, int m, double d)
    {
        Span<double> copy = stackalloc double[c.Length];
        c.CopyTo(copy);
        for (int i = 0; i < m; i++)
        for (int j = 0; j < m; j++)
        {
            double delta = 0.0;
            if (i < 3) delta += copy[(i + 3) * m + j];
            if (j < 3) delta += copy[i * m + j + 3];
            c[i * m + j] = copy[i * m + j] + d * delta;
        }
    }

    /// <summary>The step of <see cref="KinematicCovariance"/> on Q, its upper triangle of 21 values
    /// (<see cref="VariationalEquations.CovarianceIndex"/>).</summary>
    private static void KinematicPackedCovariance(Span<double> q, double d)
    {
        if (q.IsEmpty)
            return;

        const int n = VariationalEquations.StateDimension;
        Span<double> full = stackalloc double[n * n];
        for (int i = 0; i < n; i++)
        for (int j = i; j < n; j++)
            full[i * n + j] = full[j * n + i] = q[VariationalEquations.CovarianceIndex(i, j)];

        KinematicCovariance(full, n, d);
        for (int i = 0; i < n; i++)
        for (int j = i; j < n; j++)
            q[VariationalEquations.CovarianceIndex(i, j)] = full[i * n + j];
    }

    /// <summary>
    /// The state transition matrix Φ(t, t0) at <paramref name="epoch"/>, t0 the start of the propagation, or the epoch of
    /// the state given with <see cref="PropagationOptions.CarryInitialState"/> and for a solution carried back in time: the
    /// derivative of the state at t with respect to the initial state, 6×6, rows and columns ordered x, y, z, vx, vy, vz.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Units: the position-position and velocity-velocity blocks are dimensionless, the position-velocity block (∂r/∂v0)
    /// is in s, the velocity-position block (∂v/∂r0) in 1/s. Inertial frame of the propagation, relative to its central
    /// body.
    /// </para>
    /// <para>
    /// Inside an integration step, the value is the continuous extension of the variational equations of that step, at
    /// the accuracy of the integrator: the interpolant of the state's extension (#961) applied to Φ, Ψ and Q (#970), so Φ
    /// is the Jacobian of the state <see cref="GetStateVector"/> returns there. The first read inside a step computes the
    /// extension, under the lock of the forces of the propagator, one per instance, shared by the solutions of all its runs
    /// and held by each run (#782): the step again (12 evaluations of the forces), the 7 extra stages of the state and 8
    /// stage Jacobians, from the 13 the run kept. A later read of the step is a polynomial, without the lock. At a step
    /// boundary, the stored value. At a maneuver, the value after it: the maneuver is open loop, so Φ is continuous there.
    /// Within one tick before the end of the propagation, where the end of a window not given in TDB lands, the stored end
    /// values carried to the instant asked by their first-order kinematic step, without evaluating the forces (#980).
    /// </para>
    /// </remarks>
    /// <param name="epoch">The epoch, within the propagation; up to one tick of <see cref="Time"/> (100 ns) after its
    /// end, which reads the values at the end.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="epoch"/> is outside the propagation (<see cref="Window"/>).</exception>
    /// <exception cref="InvalidOperationException">The propagation did not integrate the state transition matrix
    /// (<see cref="CovariancePropagationOptions"/>).</exception>
    public Matrix GetStateTransitionMatrix(Time epoch)
    {
        var y = EvaluateY(epoch, out int columns);
        var phi = new Matrix(VariationalEquations.StateDimension, VariationalEquations.StateDimension);
        for (int i = 0; i < VariationalEquations.StateDimension; i++)
        {
            for (int j = 0; j < VariationalEquations.StateDimension; j++)
            {
                phi.SetTerm(i, j, y[i * columns + j]);
            }
        }

        return phi;
    }

    /// <summary>
    /// The sensitivity Ψ(t) of the state at <paramref name="epoch"/> to the force parameters, 6×p, one column per
    /// parameter in the order of <see cref="SensitivityParameters"/>: the derivative of the state with respect to Cd and
    /// Cr, the initial state held, counted from the epoch <see cref="GetStateTransitionMatrix"/> counts from.
    /// </summary>
    /// <remarks>
    /// Units: the position rows in m, the velocity rows in m/s, per unit of the dimensionless coefficient. Evaluated as
    /// <see cref="GetStateTransitionMatrix"/>.
    /// </remarks>
    /// <param name="epoch">The epoch, within the propagation; up to one tick of <see cref="Time"/> (100 ns) after its
    /// end, which reads the values at the end.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="epoch"/> is outside the propagation (<see cref="Window"/>).</exception>
    /// <exception cref="InvalidOperationException">The propagation did not integrate the state transition matrix, or
    /// has no force with a parameter (no drag, no radiation force).</exception>
    public Matrix GetParameterSensitivity(Time epoch)
    {
        CheckWithin(epoch);
        if (Dynamics?.Options != null && Dynamics.ColumnCount == VariationalEquations.StateDimension)
            throw new InvalidOperationException(
                "The propagation has no force parameter: Ψ has a column for Cd with atmospheric drag and for Cr with a " +
                "radiation force.");

        var y = EvaluateY(epoch, out int columns);
        int p = columns - VariationalEquations.StateDimension;
        var psi = new Matrix(VariationalEquations.StateDimension, p);
        for (int i = 0; i < VariationalEquations.StateDimension; i++)
        {
            for (int j = 0; j < p; j++)
            {
                psi.SetTerm(i, j, y[i * columns + VariationalEquations.StateDimension + j]);
            }
        }

        return psi;
    }

    /// <summary>
    /// The propagated covariance P(t) = Φ P0 Φᵀ + Ψc Pp Ψcᵀ + Q(t) at <paramref name="epoch"/>, symmetrized, 6×6, rows and
    /// columns ordered x, y, z, vx, vy, vz, P0 the covariance at the epoch <see cref="GetStateTransitionMatrix"/> counts from.
    /// </summary>
    /// <remarks>
    /// Units: m², m²/s, m²/s². In the frame of the initial orbital parameters, which is the inertial frame of the
    /// propagation, ICRF or another, relative to its central body. At a maneuver, the value after it, its execution error
    /// included. Evaluated as <see cref="GetStateTransitionMatrix"/>.
    /// </remarks>
    /// <param name="epoch">The epoch, within the propagation; up to one tick of <see cref="Time"/> (100 ns) after its
    /// end, which reads the values at the end.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="epoch"/> is outside the propagation (<see cref="Window"/>).</exception>
    /// <exception cref="InvalidOperationException">The propagation did not propagate the covariance
    /// (<see cref="CovariancePropagationMode.Covariance"/>).</exception>
    public Matrix GetCovariance(Time epoch)
    {
        CheckWithin(epoch);
        RequireCovariance();
        var covariance = new double[VariationalEquations.StateDimension * VariationalEquations.StateDimension];
        EvaluateCovariance(epoch, covariance);
        return new Matrix(VariationalEquations.StateDimension, VariationalEquations.StateDimension, covariance);
    }

    /// <summary>
    /// The extended covariance of the state and of the consider parameters at <paramref name="epoch"/>,
    /// [[P, Ψc Pp], [Pp Ψcᵀ, Pp]], (6 + c)×(6 + c), the consider parameters in the order of
    /// <see cref="ExtendedCovarianceParameters"/>, constant.
    /// </summary>
    /// <remarks>
    /// Units: P in m², m²/s, m²/s²; the state-parameter blocks in m and m/s; the parameter block dimensionless.
    /// Evaluated as <see cref="GetStateTransitionMatrix"/>.
    /// </remarks>
    /// <param name="epoch">The epoch, within the propagation; up to one tick of <see cref="Time"/> (100 ns) after its
    /// end, which reads the values at the end.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="epoch"/> is outside the propagation (<see cref="Window"/>).</exception>
    /// <exception cref="InvalidOperationException">The propagation did not propagate the covariance, or has no consider
    /// parameter.</exception>
    public Matrix GetExtendedCovariance(Time epoch)
    {
        CheckWithin(epoch);
        RequireCovariance();
        var model = Dynamics?.Covariance;
        if (model != null && model.ConsiderCount == 0)
            throw new InvalidOperationException(
                "The propagation has no consider parameter: the extended covariance is P itself (GetCovariance).");

        int m = model?.ExtendedDimension ?? 0;
        var covariance = new double[m * m];
        EvaluateExtendedCovariance(epoch, covariance);
        return new Matrix(m, m, covariance);
    }

    /// <summary>
    /// The state at <paramref name="epoch"/>, as <see cref="InterpolateAt"/> computes it, in the frame of the propagation
    /// and relative to its central body (the Sun when the initial orbital parameters are relative to a star or a
    /// barycenter, not their observer); with its covariance (<see cref="GetCovariance"/>) when the propagation propagated
    /// it, without otherwise.
    /// </summary>
    /// <remarks>
    /// Inside an integration step, the state is the continuous extension of the step (#961): 19 evaluations of the forces at
    /// the first read inside the step, none after. In covariance mode the covariance is that of the extension of the
    /// variational equations of the step (#970): 8 stage Jacobians more at the first read inside the step, from the 13 the
    /// run kept, a polynomial after; <see cref="Sample"/> reads every state of its grid that way. Within one tick before the
    /// end of the propagation, where the end of a window not given in TDB lands (its TDB label, or its end as given), the
    /// state and the covariance at the instant asked come from the values stored at the end, without evaluating the forces
    /// (#980).
    /// </remarks>
    /// <param name="epoch">The epoch, within the propagation; up to one tick of <see cref="Time"/> (100 ns) after its
    /// end, which reads the values at the end.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="epoch"/> is outside the propagation (<see cref="Window"/>).</exception>
    /// <exception cref="InvalidOperationException">The solution was not built by a propagator: it has no observer and
    /// frame (a <see cref="TlePropagator"/> solution has them since 11.0.0, decision 53 of #668).</exception>
    public StateVector GetStateVector(Time epoch)
    {
        CheckWithin(epoch);
        if (Observer == null || Frame == null)
            throw new InvalidOperationException(
                "The solution was not built by a propagator: the observer and frame of its states are unknown.");

        if (Dynamics?.Covariance != null)
            return StateAndCovarianceAt(epoch);

        var (position, velocity) = InterpolateAt(epoch);
        return new StateVector(position, velocity, Observer, epoch, Frame);
    }

    /// <summary>
    /// The states of the solution on a grid: one at each epoch of <paramref name="window"/> sampled every
    /// <paramref name="step"/>, <c>window.Sample(step, includeEnd: true)</c>, the grid of every window read of the library
    /// (decision 9 of #668), each state <see cref="GetStateVector"/> at its epoch, with its covariance in covariance mode
    /// (#955, decided by S. Guillet, 2026-12-11).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The grid is in the time scale of the start of <paramref name="window"/>: the output states of 11.x about the Earth
    /// were uniform in TT, so a TT window gives that grid, a TDB window drifting from it by up to 29 µs a day. The end of
    /// the window is appended however close it lies to the last point of the grid: no state of the list is interpolated,
    /// so the rule of 11.x that replaced a point within a tenth of the step by the end (#741) does not apply.
    /// </para>
    /// <para>
    /// It replaces <c>StateVectors</c> and <c>PropagationOptions.OutputStep</c>, removed in 12.0.0: a propagation computes
    /// no state on a grid unless one is asked for. Each state of an RK7(8) solution inside an accepted step is the
    /// continuous extension of the step, computed at the first read inside it (see <see cref="GetStateVector"/>).
    /// </para>
    /// </remarks>
    /// <param name="window">The window of the grid, within <see cref="Window"/> (one tick allowed at each end).</param>
    /// <param name="step">The step of the grid, positive.</param>
    /// <returns>The states, in epoch order, in the frame of the propagation and relative to its central body
    /// (<see cref="Observer"/>, <see cref="Frame"/>).</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="step"/> is zero or negative, naming <c>step</c>; or
    /// <paramref name="window"/> leaves <see cref="Window"/>, naming <c>window</c>, the rule of the reads of a solution
    /// (decision 81 of #668).</exception>
    /// <exception cref="InvalidOperationException">The solution holds no segment, or was not built by a propagator (no
    /// observer and frame).</exception>
    public IReadOnlyList<StateVector> Sample(Window window, TimeSpan step)
    {
        if (step <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(step), step, "The step of a sampling must be positive.");
        }

        var span = Window;
        if (!Covers(window.StartDate, EpochTick) || !Covers(window.EndDate, EpochTick))
        {
            throw new ArgumentOutOfRangeException(nameof(window), window,
                $"The window [{window.StartDate}, {window.EndDate}] leaves the window of the solution, [{span.StartDate}, {span.EndDate}].");
        }

        if (Observer == null || Frame == null)
            throw new InvalidOperationException(
                "The solution was not built by a propagator: the observer and frame of its states are unknown.");

        // The epochs of the grid are in order: each read starts from the segment and the step of the read before (#962)
        var reader = ReadInOrder();
        var states = new List<StateVector>();
        foreach (var epoch in window.Sample(step, includeEnd: true))
        {
            states.Add(reader.StateVectorAt(epoch));
        }

        return states.AsReadOnly();
    }

    /// <summary>
    /// A reader of the solution at epochs read in order (#962): <see cref="OrderedReader.InterpolateAt"/> is
    /// <see cref="InterpolateAt"/> and <see cref="OrderedReader.StateVectorAt"/> the state of <see cref="GetStateVector"/>,
    /// bit for bit, each epoch located from the segment and the step of the read before instead of from the end of the
    /// solution and by a binary search. Not thread-safe: one reader per sequence of reads.
    /// </summary>
    internal OrderedReader ReadInOrder() => new(this);

    /// <summary>
    /// The reads of <see cref="ReadInOrder"/>: the segment and the seconds from its base of <see cref="SegmentAt"/>, and
    /// the step of <see cref="PropagationSegment.FindStepIndex(double)"/> at <c>Math.Min(t, DurationSeconds)</c>, the
    /// values the readers locate, so their states are those of a read located from scratch.
    /// </summary>
    /// <remarks>
    /// Each segment base is converted once to the time argument (<see cref="PropagationTimeArgument.InstantOf"/>) and each
    /// epoch once, the seconds between them the difference of
    /// <see cref="PropagationTimeArgument.SecondsBetween(in Time, in Time)"/>, so they are its seconds bit for bit. The
    /// segment of <see cref="SegmentAt"/> is the last one whose base is at or before the epoch, or is the epoch
    /// (<see cref="IsBase"/>, #1053): the reader moves to the next segment while that holds for it, the bases being in
    /// order. The step is searched forward from
    /// the step of the read before (<see cref="PropagationSegment.FindStepIndex(double, int)"/>, the same index). An epoch
    /// before the segment of the read before, out of order, is located from scratch.
    /// </remarks>
    internal sealed class OrderedReader
    {
        private readonly PropagationSolution _solution;
        private readonly PropagationTimeArgument _argument;
        private readonly ArgumentInstant[] _bases;
        private int _segment;
        private int _step;

        internal OrderedReader(PropagationSolution solution)
        {
            _solution = solution;
            _argument = solution.TimeArgument;
            var segments = solution._segments;
            if (segments.Count == 0)
                throw new InvalidOperationException("Solution contains no segments.");

            _bases = new ArgumentInstant[segments.Count];
            for (int i = 0; i < _bases.Length; i++)
            {
                _bases[i] = _argument.InstantOf(segments[i].BaseEpoch);
            }
        }

        /// <summary><see cref="PropagationSolution.InterpolateAt"/> at <paramref name="epoch"/>, bit for bit.</summary>
        internal (Vector3 Position, Vector3 Velocity) InterpolateAt(in Time epoch)
        {
            var segment = Locate(epoch, out double t, out int k);
            if (_solution.InEndBand(segment, t, out double d))
                return TaylorFromEnd(segment, d);

            var dynamics = _solution.DynamicsOf(segment);
            return dynamics != null ? dynamics.StateAt(segment, t, k) : segment.InterpolateAt(t, k);
        }

        /// <summary>
        /// The state of <see cref="PropagationSolution.GetStateVector"/> at <paramref name="epoch"/>, bit for bit, with its
        /// covariance in covariance mode, for an epoch the caller checked inside <see cref="PropagationSolution.Window"/>
        /// and a solution built by a propagator.
        /// </summary>
        internal StateVector StateVectorAt(in Time epoch)
        {
            if (_solution.Dynamics?.Covariance == null)
            {
                var (position, velocity) = InterpolateAt(epoch);
                return new StateVector(position, velocity, _solution.Observer, epoch, _solution.Frame);
            }

            var segment = Locate(epoch, out double t, out int k);
            var dynamics = _solution.DynamicsOf(segment);
            return _solution.InEndBand(segment, t, out double d)
                ? _solution.EndState(epoch, segment, dynamics, k, d)
                : _solution.StateOf(epoch, segment, dynamics, t, k, false);
        }

        // The segment, the seconds from its base and the step of an epoch, as SegmentAt and FindStepIndex locate them
        private PropagationSegment Locate(in Time epoch, out double t, out int stepIndex)
        {
            var segments = _solution._segments;
            var instant = _argument.InstantOf(epoch);
            int segment = _segment;
            t = _argument.SecondsBetween(_bases[segment], instant);
            if (t < 0.0 && segment > 0)
            {
                // Before the segment of the read before: from scratch
                var found = _solution.SegmentAt(epoch, out t);
                segment = segments.IndexOf(found);
                _step = 0;
            }
            else
            {
                while (segment + 1 < _bases.Length)
                {
                    double next = _argument.SecondsBetween(_bases[segment + 1], instant);
                    if (!(next >= 0.0 || IsBase(segments[segment + 1], epoch, ref next)))
                        break;

                    segment++;
                    t = next;
                    _step = 0;
                }

                // Before the first segment: the start of the first segment
                if (t < 0.0)
                    t = 0.0;
            }

            _segment = segment;
            var current = segments[segment];
            CarryToGivenState(current, epoch, ref t);
            _step = current.FindStepIndex(System.Math.Min(t, current.DurationSeconds), _step);
            stepIndex = _step;
            return current;
        }
    }

    /// <summary>
    /// The state at <paramref name="epoch"/>, in the frame of the propagation and relative to its central body, without
    /// its covariance: the read of a propagated spacecraft (#955). Inside the solution, <see cref="InterpolateAt"/>, the
    /// state of <see cref="GetStateVector"/> bit for bit, the state after an impulse at its epoch (#540, #575); up to
    /// <paramref name="margin"/> seconds before its start or after its end, the light time of a corrected read (#527), the
    /// dynamics stepped beyond the end (<see cref="Extrapolate"/>); null further out.
    /// </summary>
    /// <param name="epoch">The epoch, in any scale.</param>
    /// <param name="margin">The seconds a read may lie outside the solution, zero or positive.</param>
    internal (Vector3 Position, Vector3 Velocity)? StateWithin(in Time epoch, double margin)
    {
        if (!TryLocate(epoch, margin, out bool forward, out double outside))
        {
            return null;
        }

        return outside <= 0.0 ? InterpolateAt(epoch) : Extrapolate(forward, outside);
    }

    /// <summary>
    /// The state of <see cref="StateWithin"/> in ICRF: rotated by <see cref="ToIcrfRotation"/>, the constant rotation the
    /// run read at the start of its window, so that the reads of the spacecraft and of its attitude (#955) take one state.
    /// </summary>
    internal (Vector3 Position, Vector3 Velocity)? IcrfStateWithin(in Time epoch, double margin)
    {
        if (StateWithin(epoch, margin) is not { } state)
        {
            return null;
        }

        return ToIcrfRotation is { } q ? (state.Position.Rotate(q), state.Velocity.Rotate(q)) : state;
    }

    /// <summary>
    /// Whether <see cref="StateWithin"/> gives a state at <paramref name="epoch"/> with <paramref name="margin"/>, without
    /// computing it: inside the solution, or within the margin outside it.
    /// </summary>
    internal bool Within(in Time epoch, double margin) => TryLocate(epoch, margin, out _, out _);

    // Where an epoch lies for StateWithin: inside the window of the solution, compared as instants (a read one tick outside
    // it is outside, #527), with outside 0; or within the margin and one tick of rounding of the light time outside it,
    // outside the seconds of the time argument past the end (forward) or before the start, seconds of zero or less past an
    // end (the label of a TT end, a tick from the seconds of its time argument) read at that end. False further out
    private bool TryLocate(in Time epoch, double margin, out bool forward, out double outside)
    {
        forward = false;
        outside = 0.0;
        if (_segments.Count == 0)
        {
            return false;
        }

        var window = Window;
        if (epoch >= window.StartDate && epoch <= window.EndDate)
        {
            return true;
        }

        if (margin <= 0.0)
        {
            return false;
        }

        double allowance = margin + EpochTick;
        if (epoch < window.StartDate)
        {
            outside = -TimeArgument.SecondsBetween(_segments[0].BaseEpoch, epoch);
            return outside <= allowance;
        }

        var last = _segments[^1];
        forward = true;
        outside = TimeArgument.SecondsBetween(last.BaseEpoch, epoch) - last.DurationSeconds;
        return outside <= allowance;
    }

    /// <summary>
    /// The state <paramref name="seconds"/> of the time argument past the end of the solution (<paramref name="forward"/>)
    /// or before its start, the dynamics of the propagation stepped beyond it (#955, C7, decided by S. Guillet, 2026-12-11;
    /// before, the 8-point Lagrange polynomial of the stored states was extrapolated, 1.02e3 m off 1.28 s past a dense
    /// window): in RK7(8), shortened steps from the end of the last accepted step, its end acceleration their first stage,
    /// and back from the start of the first, its start acceleration their first stage, each sub-step no longer than the
    /// largest of the 8 accepted steps nearest that end (<see cref="AdjacentStepSize"/>); in Velocity-Verlet, steps of the integrator; for an integrator outside the library, the
    /// cubic Hermite of the last or the first step, extrapolated. The forces read past the caches of the propagation read
    /// the data provider.
    /// </summary>
    private (Vector3 Position, Vector3 Velocity) Extrapolate(bool forward, double seconds)
    {
        var segment = forward ? _segments[^1] : _segments[0];
        if (segment.Steps.Count == 0)
        {
            throw new InvalidOperationException("Segment contains no steps.");
        }

        var step = forward ? segment.Steps[^1] : segment.Steps[0];
        double maximumStep = AdjacentStepSize(forward);
        if (DynamicsOf(segment) is { } dynamics)
        {
            return dynamics.Extrapolate(segment, forward, seconds, maximumStep);
        }

        if (ForceModel != null && segment.Context is { } context)
        {
            return ForceModel.Extrapolate(segment, forward, seconds, context, TimeArgument);
        }

        if (!(step.StepSizeSeconds > 0.0))
        {
            // The step of zero length of an impulse at the end of the propagation (#575): its state and acceleration, to
            // second order
            double dt = forward ? seconds : -seconds;
            return (step.EndPosition + step.EndVelocity * dt + step.EndAcceleration * (0.5 * dt * dt),
                step.EndVelocity + step.EndAcceleration * dt);
        }

        double t = forward ? step.CumulativeTime + step.StepSizeSeconds + seconds : step.CumulativeTime - seconds;
        return PropagationSegment.HermiteInterpolate(step, t);
    }

    // The longest sub-step of the dynamics stepped beyond the end (forward) or the start of the solution: the largest of its
    // last (first) AdjacentSteps accepted steps of positive length, across segments, so that the remainder of a step that
    // lands on the window end (down to the landing tolerance, 1e-12 of the duration) or the short segment of a late
    // impulse does not set it (review of #955: a step of 1e-6 s made 1.3e6 sub-steps for the light time from the Moon);
    // the step of zero length of an impulse at the end of the propagation (#575) holds no motion
    private const int AdjacentSteps = 8;

    private double AdjacentStepSize(bool forward)
    {
        double largest = 0.0;
        int found = 0;
        for (int i = 0; i < _segments.Count && found < AdjacentSteps; i++)
        {
            var steps = _segments[forward ? _segments.Count - 1 - i : i].Steps;
            for (int k = 0; k < steps.Count && found < AdjacentSteps; k++)
            {
                double size = steps[forward ? steps.Count - 1 - k : k].StepSizeSeconds;
                if (size > 0.0)
                {
                    largest = System.Math.Max(largest, size);
                    found++;
                }
            }
        }

        return found > 0 ? largest : double.PositiveInfinity;
    }

    /// <summary>
    /// The state at <paramref name="epoch"/> with its covariance, both from the extension of the step (#961, #970): the
    /// state is that of <see cref="InterpolateAt"/>, bit for bit, including its clamping at the ends of the solution, so
    /// that the end of the window never falls outside by the rounding of the step sizes.
    /// </summary>
    /// <exception cref="InvalidOperationException">The propagation did not propagate the covariance.</exception>
    internal StateVector StateAndCovarianceAt(Time epoch) => StateAndCovarianceAt(epoch, false);

    /// <summary>
    /// The state a run restarts from at <paramref name="epoch"/> (<see cref="PropagationDynamics.RestartStateAt"/>): for
    /// RK7(8), a shortened step inside a step, as the propagation restarts after a maneuver (#961, D5), with its covariance
    /// when the propagation propagated it; <see cref="InterpolateAt"/> for another integrator. The burn state of an
    /// avoidance option, so that the option is the propagation with its burn.
    /// </summary>
    internal StateVector RestartStateAt(Time epoch)
    {
        if (Dynamics?.Covariance != null)
            return StateAndCovarianceAt(epoch, true);

        var segment = SegmentAt(epoch, out double t);
        var (position, velocity) = DynamicsOf(segment) is { } dynamics ? dynamics.RestartStateAt(segment, t) : segment.InterpolateAt(t);
        return new StateVector(position, velocity, Observer, epoch, Frame);
    }

    /// <summary>
    /// The state just before the maneuver at <paramref name="epoch"/>, with its covariance, without the execution error of the
    /// maneuver: the end of the segment it ends, that of the first of several maneuvers at one event.
    /// </summary>
    /// <exception cref="InvalidOperationException">The propagation did not propagate the covariance.</exception>
    internal StateVector StateBeforeImpulse(Time epoch)
    {
        RequireCovariance();
        int next = _segments.FindIndex(1, candidate => candidate.BaseEpoch == epoch);
        var segment = _segments[(next < 0 ? _segments.Count : next) - 1];
        // The event, not the end of the last step, which RK7(8) keeps past it
        return StateOf(epoch, segment, DynamicsOf(segment), segment.EventTime ?? segment.DurationSeconds, -1, false);
    }

    private StateVector StateAndCovarianceAt(Time epoch, bool restartState)
    {
        var segment = SegmentAt(epoch, out double t);
        if (Dynamics == null)
            throw new InvalidOperationException(
                "The solution holds no covariance: the propagation did not propagate the covariance.");

        return !restartState && InEndBand(segment, t, out double d)
            ? EndState(epoch, segment, DynamicsOf(segment), -1, d)
            : StateOf(epoch, segment, DynamicsOf(segment), t, -1, restartState);
    }

    // The state, its covariance and its error of the density of the air, at t seconds from the base epoch of a segment
    private StateVector StateOf(in Time epoch, PropagationSegment segment, PropagationDynamics dynamics, double t, int stepIndex, bool restartState)
    {
        var covariance = new double[VariationalEquations.StateDimension * VariationalEquations.StateDimension];
        Span<double> displacement = stackalloc double[dynamics.Covariance?.KnowsAtmosphereError == true ? VariationalEquations.StateDimension : 0];
        var (position, velocity) = dynamics.StateAndCovarianceAt(segment, t, stepIndex, covariance, restartState, displacement);
        return StateOf(epoch, position, velocity, covariance, dynamics, displacement);
    }

    // The same within a tick before the end of the run, d seconds from the values stored there (#980)
    private StateVector EndState(in Time epoch, PropagationSegment segment, PropagationDynamics dynamics, int stepIndex, double d)
    {
        const int n = VariationalEquations.StateDimension;
        var covariance = new double[n * n];
        Span<double> displacement = stackalloc double[dynamics.Covariance?.KnowsAtmosphereError == true ? n : 0];
        dynamics.StateAndCovarianceAt(segment, segment.DurationSeconds, stepIndex, covariance, false, displacement);
        KinematicCovariance(covariance, n, d);
        for (int i = 0; i < displacement.Length / 2; i++)
        {
            displacement[i] += d * displacement[i + n / 2];
        }

        var (position, velocity) = TaylorFromEnd(segment, d);
        return StateOf(epoch, position, velocity, covariance, dynamics, displacement);
    }

    private StateVector StateOf(in Time epoch, in Vector3 position, in Vector3 velocity, double[] covariance, PropagationDynamics dynamics,
        ReadOnlySpan<double> displacement)
    {
        var matrix = new Matrix(VariationalEquations.StateDimension, VariationalEquations.StateDimension, covariance);
        return displacement.IsEmpty
            ? new StateVector(position, velocity, Observer, epoch, Frame, matrix)
            : new StateVector(position, velocity, Observer, epoch, Frame, matrix,
                dynamics.Covariance.AtmosphereErrorOf(new StateVector(position, velocity, Observer, epoch, Frame), displacement));
    }

    /// <summary>
    /// The mass and coefficients of the spacecraft in the segment that holds <paramref name="epoch"/>, the later one at a
    /// maneuver; null for a segment the library's integrators did not fill (a solution of an outside integrator, of
    /// <see cref="TlePropagator"/> or built by hand). Read by the CDM export (A/m of the consider parameters).
    /// </summary>
    internal ForceEvaluationContext? ContextAt(in Time epoch) => SegmentAt(epoch, out _).Context;

    // The cumulative Y at an epoch, in a buffer of its size
    private double[] EvaluateY(in Time epoch, out int columns)
    {
        CheckWithin(epoch);
        if (Dynamics?.Options == null)
            throw new InvalidOperationException(
                "The solution holds no variational data: the propagation did not integrate the variational equations.");

        columns = Dynamics.ColumnCount;
        var y = new double[VariationalEquations.StateDimension * columns];
        var q = new double[Dynamics.CarriedCovarianceLength];
        EvaluateVariational(epoch, y, q);
        return y;
    }

    // The force parameters of a set of flags, Cd first
    private static IReadOnlyList<ForceParameter> ParametersOf(ForceParameters parameters)
    {
        var list = new List<ForceParameter>(2);
        if ((parameters & ForceParameters.DragCoefficient) != 0)
            list.Add(ForceParameter.DragCoefficient);
        if ((parameters & ForceParameters.ReflectivityCoefficient) != 0)
            list.Add(ForceParameter.ReflectivityCoefficient);
        return list.AsReadOnly();
    }

    /// <summary>
    /// The cumulative variational values at <paramref name="epoch"/>, from the start of the propagation: Y = [Φ | Ψ] and
    /// Q (<see cref="VariationalEquations"/>). Picks the segment as <see cref="InterpolateAt"/> does, the later one at a
    /// maneuver.
    /// </summary>
    /// <param name="epoch">The epoch, within the solution; up to one tick of <see cref="Time"/> (100 ns) after its end,
    /// which reads the values at the end.</param>
    /// <param name="y">Y, 6n values.</param>
    /// <param name="q">Q, 21 values when it is carried (process noise or covariance), empty otherwise.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="epoch"/> is outside the solution.</exception>
    /// <exception cref="InvalidOperationException">The propagation did not integrate the variational equations.</exception>
    /// <exception cref="ArgumentException"><paramref name="y"/> or <paramref name="q"/> does not have the length of the
    /// propagation's options.</exception>
    internal void EvaluateVariational(Time epoch, Span<double> y, Span<double> q)
    {
        var segment = VariationalSegmentAt(epoch, out double t);
        if (InEndBand(segment, t, out double d))
        {
            DynamicsOf(segment).Evaluate(segment, segment.DurationSeconds, y, q);
            KinematicRows(y, Dynamics.ColumnCount, d);
            KinematicPackedCovariance(q, d);
            return;
        }

        DynamicsOf(segment).Evaluate(segment, t, y, q);
    }

    /// <summary>
    /// The propagated covariance at <paramref name="epoch"/>, P = Φ P0 Φᵀ + Ψc Pp Ψcᵀ + Q, symmetrized, in the frame of
    /// the propagation (m², m²/s, m²/s²; <see cref="CovarianceModel"/>). Picks the segment as
    /// <see cref="InterpolateAt"/> does: at a maneuver, the covariance after it, its execution error included.
    /// </summary>
    /// <param name="epoch">The epoch, within the solution; up to one tick of <see cref="Time"/> (100 ns) after its end,
    /// which reads the values at the end.</param>
    /// <param name="covariance">P, 6×6 row-major.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="epoch"/> is outside the solution.</exception>
    /// <exception cref="InvalidOperationException">The propagation did not propagate the covariance.</exception>
    /// <exception cref="ArgumentException"><paramref name="covariance"/> does not hold 36 values.</exception>
    internal void EvaluateCovariance(Time epoch, Span<double> covariance)
    {
        var segment = VariationalSegmentAt(epoch, out double t);
        if (InEndBand(segment, t, out double d))
        {
            DynamicsOf(segment).EvaluateCovariance(segment, segment.DurationSeconds, covariance, false);
            KinematicCovariance(covariance, VariationalEquations.StateDimension, d);
            return;
        }

        DynamicsOf(segment).EvaluateCovariance(segment, t, covariance, false);
    }

    /// <summary>
    /// The extended covariance of the state and the consider parameters at <paramref name="epoch"/>,
    /// [[P, Ψc Pp], [Pp Ψcᵀ, Pp]], m×m with m = 6 + the number of consider parameters (Cd, Cr, then the density of the air).
    /// </summary>
    /// <param name="epoch">The epoch, within the solution; up to one tick of <see cref="Time"/> (100 ns) after its end,
    /// which reads the values at the end.</param>
    /// <param name="covariance">The extended covariance, m×m row-major.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="epoch"/> is outside the solution.</exception>
    /// <exception cref="InvalidOperationException">The propagation did not propagate the covariance.</exception>
    /// <exception cref="ArgumentException"><paramref name="covariance"/> does not hold m² values.</exception>
    internal void EvaluateExtendedCovariance(Time epoch, Span<double> covariance)
    {
        var segment = VariationalSegmentAt(epoch, out double t);
        if (InEndBand(segment, t, out double d))
        {
            DynamicsOf(segment).EvaluateCovariance(segment, segment.DurationSeconds, covariance, true);
            KinematicCovariance(covariance, Dynamics.Covariance.ExtendedDimension, d);
            return;
        }

        DynamicsOf(segment).EvaluateCovariance(segment, t, covariance, true);
    }

    /// <summary>
    /// The extended covariance at <paramref name="epoch"/> of the state a run restarts from there
    /// (<see cref="RestartStateAt"/>): inside a step, from the shortened step whose state and P the burn of an avoidance
    /// option takes, so that its cross covariance with the consider parameters comes from the same computation (#970, D3).
    /// </summary>
    /// <exception cref="InvalidOperationException">The propagation did not propagate the covariance, or has no consider
    /// parameter.</exception>
    internal Matrix RestartExtendedCovariance(Time epoch)
    {
        CheckWithin(epoch);
        RequireCovariance();
        var model = Dynamics.Covariance;
        if (model.ConsiderCount == 0)
            throw new InvalidOperationException(
                "The propagation has no consider parameter: the extended covariance is P itself (GetCovariance).");

        int m = model.ExtendedDimension;
        var covariance = new double[m * m];
        var segment = VariationalSegmentAt(epoch, out double t);
        DynamicsOf(segment).EvaluateCovariance(segment, t, covariance, true, restart: true);
        return new Matrix(m, m, covariance);
    }

    // One tick of Time (100 ns): in TDB the propagation ends at Window.StartDate.AddSeconds(duration), which AddSeconds
    // rounds to the nearest tick (#625; it truncated before), so its last step can end a tick off the end of the window
    // (H3 review of lots A to C);
    // in TT the label of the end of the window maps to its length plus the sub-tick residuals of the labels of the start
    // and of the end, below 1e-7 s (#501)
    internal const double EpochTick = 1e-7;

    /// <summary>
    /// Whether <paramref name="epoch"/>, in any frame, is inside the propagated span as the time argument reads it
    /// (<see cref="PropagationTimeArgument.SecondsBetween(in Time, in Time)"/>, #507): from one tick (<see cref="EpochTick"/>) before the
    /// start of the first segment to <paramref name="endAllowance"/> seconds after the end of the last one.
    /// </summary>
    /// <remarks>
    /// The two bounds are read in the seconds of the time argument, never by comparing <see cref="Time"/>s: the start of
    /// the first segment is the TDB label of the start of the window, and a comparison of a UTC epoch with it goes through
    /// TAI, which rounds TDB − TT to the tick a second time, so the UTC start of a UTC window could compare one tick
    /// before its own label. The tick allowed before the start absorbs the rounding of the seconds; an epoch there reads
    /// the start of the propagation.
    /// </remarks>
    internal bool Covers(in Time epoch, double endAllowance)
    {
        if (_segments.Count == 0)
            return false;

        var last = _segments[^1];
        return TimeArgument.SecondsBetween(_segments[0].BaseEpoch, epoch) >= -EpochTick &&
               TimeArgument.SecondsBetween(last.BaseEpoch, epoch) <= last.DurationSeconds + endAllowance;
    }

    // The segment of an epoch inside the solution, for the variational values; an epoch within one tick after the last
    // step reads the values at its end
    private PropagationSegment VariationalSegmentAt(in Time epoch, out double t)
    {
        CheckWithin(epoch);
        var segment = SegmentAt(epoch, out t);
        t = System.Math.Min(t, segment.DurationSeconds);
        if (Dynamics == null)
            throw new InvalidOperationException(
                "The solution holds no variational data: the propagation did not integrate the variational equations.");

        return segment;
    }

    // An epoch inside the propagated span, or within one tick after its end
    private void CheckWithin(in Time epoch)
    {
        if (_segments.Count == 0)
            throw new InvalidOperationException("Solution contains no segments.");

        if (!Covers(epoch, EpochTick))
        {
            var window = Window;
            throw new ArgumentOutOfRangeException(nameof(epoch), epoch,
                $"The epoch is outside the window of the solution, [{window.StartDate}, {window.EndDate}].");
        }
    }

    /// <summary>
    /// Whether <paramref name="epoch"/> is the base of <paramref name="segment"/>, the same instant whatever its scale
    /// (<see cref="Time.Equals(Time)"/>), when its seconds <paramref name="t"/> from that base are below zero, then set to
    /// zero (#1053, approved by S. Guillet, 2026-12-23): the base is the TDB label of an impulse, and the label of the same
    /// instant in UTC, TT, TAI or GPS is rounded to its own tick, so its seconds from the base fall up to a tick before zero
    /// about half of the time. Such an epoch read the segment before, the state before the impulse.
    /// </summary>
    /// <remarks>The seconds are tested first, so that every other epoch costs one comparison and reads as before.</remarks>
    internal static bool IsBase(PropagationSegment segment, in Time epoch, ref double t)
    {
        if (!(t < 0.0 && t > -2.0 * EpochTick) || epoch != segment.BaseEpoch)
            return false;

        t = 0.0;
        return true;
    }

    /// <summary>
    /// Whether the solution is the way back alone of <see cref="Body.Spacecraft.Spacecraft.PropagateBackward"/>, which the
    /// spacecraft does not hold; false for the past of <see cref="PropagationOptions.CarryInitialState"/>, a trajectory of
    /// the spacecraft as any other.
    /// </summary>
    internal bool IsBackward { get; init; }

    // At the epoch of the state a run went back from, in any scale, the seconds of the end of its segment: the state given,
    // to the bit, the rule of IsBase at the other end of the segment
    private static void CarryToGivenState(PropagationSegment segment, in Time epoch, ref double t)
    {
        if (segment.Backward is { } backward && epoch == backward.BaseEpoch)
            t = segment.DurationSeconds;
    }

    // The segment containing the epoch, the later one at boundaries (post-maneuver state), and the time from its start
    private PropagationSegment SegmentAt(in Time epoch, out double t)
    {
        if (_segments.Count == 0)
            throw new InvalidOperationException("Solution contains no segments.");

        for (int i = _segments.Count - 1; i >= 0; i--)
        {
            var segment = _segments[i];
            t = TimeArgument.SecondsBetween(segment.BaseEpoch, epoch);

            if (t >= 0.0 || IsBase(segment, epoch, ref t))
            {
                CarryToGivenState(segment, epoch, ref t);
                return segment;
            }
        }

        // Before the first segment: the start of the first segment
        t = 0.0;
        return _segments[0];
    }
}
