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
/// Built by the propagators of the library only: its constructor and mutators are internal, and its collections
/// (<see cref="Segments"/>, <see cref="StateVectors"/>, <see cref="Maneuvers"/>, and the steps of each segment) are
/// read-only views, so a published solution cannot be changed (decision 55 of #668, decided by S. Guillet, 2026-11-23,
/// #796: before 11.0.0 a caller could add a segment or a step, extending its window, or replace an output state). An
/// <see cref="IPropagator"/> implemented outside the library subclasses <see cref="PropagatorBase"/>, or returns the
/// solution of a library propagator it delegates to.
/// </remarks>
public sealed class PropagationSolution
{
    private readonly List<PropagationSegment> _segments = new();
    private readonly ReadOnlyCollection<PropagationSegment> _segmentsView;
    private ReadOnlyCollection<StateVector> _stateVectors = Array.AsReadOnly(Array.Empty<StateVector>());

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
    /// The output states, every output step from the start and at the end of the window, a read-only view.
    /// </summary>
    public IReadOnlyList<StateVector> StateVectors => _stateVectors;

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
    internal PropagationDynamics Dynamics { get; set; }

    /// <summary>
    /// The spacecraft the propagation propagated (the instance the propagator was given), set by
    /// <see cref="PropagatorBase"/> and <see cref="TlePropagator"/>; null for a solution built by hand. The conjunction
    /// analysis refuses a solution passed for another spacecraft (#683).
    /// </summary>
    internal Body.Spacecraft.Spacecraft Owner { get; init; }

    /// <summary>
    /// The force model of the propagation, kept without the steps by RK7(8) and Velocity-Verlet, for the avoidance
    /// options of the conjunction assessment (#402); null for another integrator.
    /// </summary>
    internal PropagationForceModel ForceModel { get; set; }

    /// <summary>
    /// The time argument of the propagation, which maps an epoch to the seconds of its segments (#501): TT about the
    /// Earth, TDB about any other central body; TDB for a solution built by hand.
    /// </summary>
    internal PropagationTimeArgument TimeArgument { get; set; } = PropagationTimeArgument.Tdb;

    /// <summary>
    /// The label of the end of the window, set by the propagator when the propagation ends there rather than on its
    /// output grid: a grid that ends before the window (#741), or in TT one that misses its end by the drift
    /// (<see cref="PropagationTimeArgument.EndsAtWindowEnd"/>); null otherwise.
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
        return Dynamics != null ? Dynamics.StateAt(segment, local) : segment.InterpolateAt(local);
    }

    /// <summary>
    /// <see cref="EvaluateVariational"/> at <paramref name="t"/> seconds of the time argument from the start of the
    /// propagation, as <see cref="InterpolateAtElapsed"/> reads the state: the reads of the references at an exact
    /// elapsed time (Φ to 1e-12 against GMAT, where a label leaves 1e-10).
    /// </summary>
    internal void EvaluateVariationalAtElapsed(double t, Span<double> y, Span<double> q)
    {
        var segment = VariationalSegmentAtElapsed(t, out double local);
        Dynamics.Evaluate(segment, local, y, q);
    }

    /// <summary><see cref="EvaluateCovariance"/> at <paramref name="t"/> seconds of the time argument from the start of
    /// the propagation.</summary>
    internal void EvaluateCovarianceAtElapsed(double t, Span<double> covariance)
    {
        var segment = VariationalSegmentAtElapsed(t, out double local);
        Dynamics.EvaluateCovariance(segment, local, covariance, false);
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
    /// model, NRLMSISE-00 at nominal space weather for an Earth without one, or null for a body without one;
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
    /// (<see cref="GetExtendedCovariance"/>): Cd, then Cr. Empty without the covariance or without consider parameters.
    /// </summary>
    public IReadOnlyList<ForceParameter> ExtendedCovarianceParameters =>
        ParametersOf(Dynamics?.Covariance != null
            ? Dynamics.Options.ConsiderParameters?.Parameters ?? ForceParameters.None
            : ForceParameters.None);

    /// <summary>
    /// Set the sampled output state vectors, behind a read-only view; internal since 11.0.0 (decision 55 of #668). The
    /// caller hands the array over and no longer writes it.
    /// </summary>
    internal void SetOutputStates(StateVector[] states)
    {
        _stateVectors = Array.AsReadOnly(states ?? throw new ArgumentNullException(nameof(states)));
    }

    /// <summary>
    /// Add a completed segment to the solution; internal since 11.0.0 (decision 55 of #668).
    /// </summary>
    internal void AddSegment(PropagationSegment segment)
    {
        if (segment == null) throw new ArgumentNullException(nameof(segment));
        _segments.Add(segment);
    }

    /// <summary>
    /// Position and velocity at the given epoch, in the frame of the propagation and relative to its central body.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For an RK7(8) propagation, the state is computed by a shortened RK7(8) step from the start of the accepted step
    /// that contains the epoch, so it has the accuracy of the integrator; at a step boundary, the stored state is
    /// returned. Inside a step this costs 12 evaluations of the forces, the first stage the acceleration the accepted
    /// step stored (#956), which run under the lock of the forces of the propagator, one per instance, shared by the
    /// solutions of all its runs and held by each run (#782).
    /// </para>
    /// <para>
    /// For another integrator, the state is the cubic Hermite interpolation of the accepted step
    /// (<see cref="PropagationSegment.InterpolateAt"/>).
    /// </para>
    /// <para>
    /// At a maneuver, the state after the maneuver is returned for epochs at or after it. Before the solution, its
    /// first state; after it, its last state.
    /// </para>
    /// <para>
    /// The epoch may be in any time scale: an epoch and its conversion to another frame read the same instant, to the
    /// tick of their labels, and so do the other readers of the solution (#507).
    /// </para>
    /// <para>
    /// Internal since 11.0.0 (decision 54 of #668, decided by S. Guillet, 2026-11-23): the library's readers that rely on
    /// its clamp (the outputs, the attitude samples, the conjunction analysis); the public reader is
    /// <see cref="GetStateVector"/>, which names the frame and the observer and throws outside <see cref="Window"/>.
    /// </para>
    /// </remarks>
    internal (Vector3 position, Vector3 velocity) InterpolateAt(Time epoch)
    {
        var segment = SegmentAt(epoch, out double t);
        return Dynamics != null ? Dynamics.StateAt(segment, t) : segment.InterpolateAt(t);
    }

    /// <summary>
    /// The state transition matrix Φ(t, t0) at <paramref name="epoch"/>, from the start of the propagation: the
    /// derivative of the state at t with respect to the initial state, 6×6, rows and columns ordered x, y, z, vx, vy, vz.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Units: the position-position and velocity-velocity blocks are dimensionless, the position-velocity block (∂r/∂v0)
    /// is in s, the velocity-position block (∂v/∂r0) in 1/s. Inertial frame of the propagation, relative to its central
    /// body.
    /// </para>
    /// <para>
    /// Inside an integration step, the value comes from a shortened RK7(8) step from the start of that step, at the
    /// accuracy of the integrator; at a step boundary, the stored value. At a maneuver, the value after it: the maneuver is
    /// open loop, so Φ is continuous there. The evaluation evaluates the forces under the lock of the forces of the
    /// propagator, one per instance, shared by the solutions of all its runs and held by each run (#782).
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
    /// Cr, the initial state held.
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
    /// columns ordered x, y, z, vx, vy, vz.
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
    /// In covariance mode, inside an integration step, the state and its covariance cost one shortened RK7(8) step with
    /// the variational equations: 12 evaluations of the forces (the first stage the acceleration the accepted step
    /// stored, #956) and 13 of their partial derivatives. The output states
    /// (<see cref="StateVectors"/>) are computed the same way, so a fine output grid makes a propagation of the
    /// covariance markedly slower than one of the state transition matrix only (see the reference page).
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
    /// The state at <paramref name="epoch"/> with its covariance, from one shortened step: the state is that of
    /// <see cref="InterpolateAt"/>, bit for bit, including its clamping at the ends of the solution, so that the last
    /// output epoch never falls outside by the rounding of the step sizes. The output states of a propagation of the
    /// covariance.
    /// </summary>
    /// <exception cref="InvalidOperationException">The propagation did not propagate the covariance.</exception>
    internal StateVector StateAndCovarianceAt(Time epoch)
    {
        var segment = SegmentAt(epoch, out double t);
        if (Dynamics == null)
            throw new InvalidOperationException(
                "The solution holds no covariance: the propagation did not propagate the covariance.");

        var covariance = new double[VariationalEquations.StateDimension * VariationalEquations.StateDimension];
        var (position, velocity) = Dynamics.StateAndCovarianceAt(segment, t, covariance);
        return new StateVector(position, velocity, Observer, epoch, Frame,
            new Matrix(VariationalEquations.StateDimension, VariationalEquations.StateDimension, covariance));
    }

    /// <summary>
    /// The mass and coefficients of the spacecraft in the segment that holds <paramref name="epoch"/>, the later one at a
    /// maneuver; null outside RK7(8). Read by the CDM export (A/m of the consider parameters).
    /// </summary>
    internal ForceEvaluationContext? ContextAt(in Time epoch) => SegmentAt(epoch, out _).Context;

    // The cumulative Y at an epoch, in a buffer of its size
    private double[] EvaluateY(in Time epoch, out int columns)
    {
        var segment = VariationalSegmentAt(epoch, out double t);
        if (Dynamics.Options == null)
            throw new InvalidOperationException(
                "The solution holds no variational data: the propagation did not integrate the variational equations.");

        columns = Dynamics.ColumnCount;
        var y = new double[VariationalEquations.StateDimension * columns];
        var q = new double[Dynamics.CarriedCovarianceLength];
        Dynamics.Evaluate(segment, t, y, q);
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
        Dynamics.Evaluate(segment, t, y, q);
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
        Dynamics.EvaluateCovariance(segment, t, covariance, false);
    }

    /// <summary>
    /// The extended covariance of the state and the consider parameters at <paramref name="epoch"/>,
    /// [[P, Ψc Pp], [Pp Ψcᵀ, Pp]], m×m with m = 6 + the number of consider parameters (Cd, then Cr).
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
        Dynamics.EvaluateCovariance(segment, t, covariance, true);
    }

    // One tick of Time (100 ns): in TDB the propagation ends at Window.StartDate.AddSeconds(duration), which AddSeconds
    // rounds to the nearest tick (#625; it truncated before), so its last step can end a tick off the end of the window
    // (H3 review of lots A to C);
    // in TT the label of the end of the window maps to its length plus the sub-tick residuals of the labels of the start
    // and of the end, below 1e-7 s (#501)
    internal const double EpochTick = 1e-7;

    /// <summary>
    /// Whether <paramref name="epoch"/>, in any frame, is inside the propagated span as the time argument reads it
    /// (<see cref="PropagationTimeArgument.SecondsBetween"/>, #507): from one tick (<see cref="EpochTick"/>) before the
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

    // The segment containing the epoch, the later one at boundaries (post-maneuver state), and the time from its start
    private PropagationSegment SegmentAt(in Time epoch, out double t)
    {
        if (_segments.Count == 0)
            throw new InvalidOperationException("Solution contains no segments.");

        for (int i = _segments.Count - 1; i >= 0; i--)
        {
            var segment = _segments[i];
            t = TimeArgument.SecondsBetween(segment.BaseEpoch, epoch);

            if (t >= 0.0)
            {
                return segment;
            }
        }

        // Before the first segment: the start of the first segment
        t = 0.0;
        return _segments[0];
    }
}
