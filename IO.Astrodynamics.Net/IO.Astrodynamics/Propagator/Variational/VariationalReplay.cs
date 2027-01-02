// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Propagator.Variational;

/// <summary>
/// The replay of the variational equations along the accepted steps of an RK7(8) propagation that did not propagate the
/// covariance, without the variational equations or with the state transition matrix only: the conjunction analysis
/// propagates the covariance of a participant this way, without a second propagation (step 10, E2; decisions of
/// 2026-10-06 and 2026-10-07; a propagation with the state transition matrix only, H3 review of step 10, decision of
/// S. Guillet, 2026-10-18).
/// </summary>
/// <remarks>
/// <para>
/// Each stored step is computed again from its stored start state and size, in the context of its segment, by the same
/// <see cref="RK78Stepper"/> and <see cref="VariationalEquations.Step"/> as the integrator. With the step controlled on
/// the state only (A2), a propagation with the variational equations takes the same steps as one without them, so the
/// replayed Y and Q are those of a propagation run with the same options from the start, bit for bit. At an event, the
/// values are evaluated at the event time the propagation handled (<see cref="PropagationSegment.EventTime"/>), and the
/// execution error of a maneuver is added to Q there (<see cref="PropagationSegment.EntryManeuver"/>, C5), as the
/// propagator does.
/// </para>
/// <para>
/// A propagation with the state transition matrix only (<see cref="CovariancePropagationMode.StateTransitionOnly"/>) is
/// replayed in the same way: its stored Φ and Ψ are not read, so the replay applies the options given (the process
/// noise and the consider parameters included) and, with its step controlled on the state only, gives the values of a
/// propagation with the covariance bit for bit. A propagation that already propagated the covariance is read from its
/// solution, never replayed.
/// </para>
/// <para>
/// The runs before the one that executed the plan (<see cref="PropagationOptions.CarryInitialState"/>) are replayed as they
/// were computed, back in time included: the state carried to its start first, whose values start both the past and that run.
/// </para>
/// <para>
/// The result is a separate solution over the steps up to the one that contains the end epoch: the solution replayed is
/// never changed. It shares the forces of that solution and the lock of its dynamics, so its evaluations and those of
/// the solution replayed are serialized.
/// </para>
/// </remarks>
internal static class VariationalReplay
{
    /// <summary>
    /// Replay the variational equations of <paramref name="options"/> along <paramref name="solution"/>, from its start
    /// to the step that contains <paramref name="end"/>, P0 being the covariance of the initial orbital parameters of
    /// <paramref name="participant"/>, the object the solution propagates.
    /// </summary>
    /// <param name="solution">The RK7(8) solution whose steps are replayed.</param>
    /// <param name="participant">The object the solution propagates.</param>
    /// <param name="options">The variational equations to integrate along the steps.</param>
    /// <param name="end">The epoch the replay reaches: it stops at the end of the step that contains it.</param>
    /// <param name="initialCovariance">P0 in place of the covariance of the initial orbital parameters of
    /// <paramref name="participant"/> (a remediated one); null for that covariance.</param>
    /// <param name="cancellation">Stops the replay, at each step.</param>
    /// <returns>A solution over the replayed steps, from which Φ, Ψ and P are read as from a propagation with
    /// <paramref name="options"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="options"/> put Φ and Ψ in the step control, which would change
    /// the steps; or name a consider parameter whose force the propagation lacks.</exception>
    /// <exception cref="InvalidOperationException">The solution is not an RK7(8) propagation, already propagated the
    /// covariance, or does not reach <paramref name="end"/>; or P0 is rejected (<see cref="PropagatorBase.CreateCovarianceModel(ILocalizable, in Time, VariationalOptions, System.Nullable{IO.Astrodynamics.Math.Matrix})"/>).</exception>
    internal static PropagationSolution Replay(PropagationSolution solution, ILocalizable participant,
        CovariancePropagationOptions options, in Time end, Math.Matrix? initialCovariance = null,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(solution);
        ArgumentNullException.ThrowIfNull(participant);
        ArgumentNullException.ThrowIfNull(options);
        var source = solution.Dynamics ?? throw new InvalidOperationException(
            "Only an RK7(8) propagation can be replayed: its solution keeps the dynamics of the propagation.");
        if (source.Options?.PropagateCovariance == true)
            throw new InvalidOperationException(
                "The propagation already propagated the covariance: read it from its solution.");
        if (options.IncludeInStepControl)
            throw new ArgumentException(
                "The replay follows the steps of the propagation, controlled on the state only: Φ and Ψ cannot take part " +
                "in the step control (IncludeInStepControl).", nameof(options));

        var segments = solution.Segments;
        if (segments.Count == 0 || segments.All(segment => segment.Steps.Count == 0))
            throw new InvalidOperationException("The solution holds no steps.");

        if (!solution.Covers(end, PropagationSolution.EpochTick))
            throw new ArgumentOutOfRangeException(nameof(end), end, "The epoch is outside the propagation.");

        // Q accumulates in the direction of time only: the refusal of the propagation (PropagationOptions.CarryInitialState)
        if (options.ProcessNoise != null && (solution.Carry?.Backward ?? segments[0].Backward) != null)
            throw new ArgumentException(
                "A process noise adds uncertainty with time and cannot be propagated back in time, where the initial state is " +
                "after the start of the propagation: give the covariance of the state without it.", nameof(options));

        var run = new Part(solution, source, participant, options, initialCovariance, cancellation);
        var replayed = new PropagationSolution
        {
            TimeArgument = solution.TimeArgument,
            Dynamics = run.Dynamics,
            Observer = solution.Observer,
            Frame = solution.Frame,
            CovariancePropagation = options,
            StateEpoch = solution.StateEpoch
        };

        lock (source.SyncRoot)
        {
            // Y and Q at the start of the run that executed the plan: the identity at the epoch of the state, carried there
            // with the state (CarryInitialState)
            var (entryY, entryQ) = run.Origin();
            if (solution.Carry is { } carry)
            {
                var part = new Part(solution, carry.Dynamics, participant, options, initialCovariance, cancellation);
                replayed.Carry = part.Replay(carry, entryY, entryQ, double.PositiveInfinity);
                (entryY, entryQ) = part.ValuesAt(replayed.Carry.Integrated, double.PositiveInfinity, restart: false);
            }

            for (int s = 0; s < segments.Count; s++)
            {
                var segment = segments[s];
                if (s > 0 && !Reaches(solution.TimeArgument, segment, end))
                    break;

                if (segment.Dynamics is { } pastDynamics)
                {
                    // The past, computed back from the start of the run: its values start from those there too
                    replayed.AddSegment(new Part(solution, pastDynamics, participant, options, initialCovariance, cancellation)
                        .Replay(segment, entryY, entryQ, double.PositiveInfinity));
                    continue;
                }

                if (segment.EntryManeuver?.ExecutionCovariance is { } execution && entryQ.Length > 0)
                {
                    AddExecutionError(execution, entryQ);
                }

                var copy = run.Replay(segment, entryY, entryQ, solution.TimeArgument.SecondsBetween(segment.BaseEpoch, end));
                replayed.AddSegment(copy);

                // The values at the event that ends the segment become the entry values of the next one, evaluated
                // as the propagator did, by a shortened step at the event time
                if (s + 1 < segments.Count && Reaches(solution.TimeArgument, segments[s + 1], end) &&
                    segment.EventTime is { } eventTime)
                {
                    (entryY, entryQ) = run.ValuesAt(copy, eventTime, restart: true);
                }
            }
        }

        return replayed;
    }

    /// <summary>
    /// The replay of the segments of one integration, with the forces, the caches and the direction of its dynamics: the run
    /// that executed the plan, and with <see cref="PropagationOptions.CarryInitialState"/> the runs before it.
    /// </summary>
    private sealed class Part
    {
        private readonly PropagationDynamics _source;
        private readonly VariationalOptions _variationalOptions;
        private readonly VariationalEquations _equations;
        private readonly RK78Stepper _stepper;
        private double[] _y0;
        private double[] _y1;
        private double[] _q0;
        private double[] _q1;
        private readonly double[] _jacobians;
        private readonly CancellationToken _cancellation;

        internal Part(PropagationSolution solution, PropagationDynamics source, ILocalizable participant,
            CovariancePropagationOptions options, Math.Matrix? initialCovariance, CancellationToken cancellation)
        {
            _cancellation = cancellation;
            _source = source;
            _variationalOptions = options.ToVariationalOptions(source.Forces);
            var covariance = PropagatorBase.CreateCovarianceModel(participant,
                solution.StateEpoch ?? solution.Segments[0].BaseEpoch, _variationalOptions, initialCovariance);
            foreach (var gravity in source.Forces.OfType<GravitationalAcceleration>())
            {
                gravity.ValidatePartialsDegree(_variationalOptions.GeopotentialPartialsDegree);
            }

            _equations = new VariationalEquations(_variationalOptions);
            Dynamics = new PropagationDynamics(source.Forces, source.Observer, source.Frame, source.Epoch,
                source.OrientationCacheFrame, source.OrientationCache, _variationalOptions, _equations, covariance,
                source.SyncRoot)
            {
                Integrator = source.Integrator, TimeArgument = solution.TimeArgument, OwnerName = source.OwnerName
            };
            _stepper = new RK78Stepper(source.Forces) { TimeArgument = solution.TimeArgument };
            _stepper.Reset(source.Observer, source.Frame, source.Epoch);
            int covarianceLength = _equations.HasProcessNoise ? VariationalEquations.CovarianceLength : 0;
            _y0 = new double[_equations.YLength];
            _y1 = new double[_equations.YLength];
            _q0 = new double[covarianceLength];
            _q1 = new double[covarianceLength];
            _jacobians = new double[_equations.StageJacobianLength];
        }

        internal PropagationDynamics Dynamics { get; }

        // Y and Q at the epoch of the state
        internal (double[] Y, double[] Q) Origin()
        {
            var y = new double[_equations.YLength];
            _equations.SetIdentity(y);
            return (y, new double[_equations.CarriedCovarianceLength]);
        }

        internal (double[] Y, double[] Q) ValuesAt(PropagationSegment segment, double t, bool restart)
        {
            var y = new double[_equations.YLength];
            var q = new double[_equations.CarriedCovarianceLength];
            Dynamics.Evaluate(segment, t, y, q, restart: restart);
            return (y, q);
        }

        // A copy of a segment with its variational values, from those at the start of its run, up to the step that holds
        // endOffset
        internal PropagationSegment Replay(PropagationSegment segment, double[] entryY, double[] entryQ, double endOffset)
        {
            // The forces carry the degree of their partials, as the propagator sets it before a propagation with them
            foreach (var gravity in _source.Forces.OfType<GravitationalAcceleration>())
            {
                gravity.PartialsDegree = _variationalOptions.GeopotentialPartialsDegree;
            }

            var integrated = segment.Integrated;
            double direction = segment.Backward != null ? -1.0 : 1.0;
            var context = integrated.Context ?? throw new InvalidOperationException("The segment holds no context.");
            var copy = new PropagationSegment(integrated.BaseEpoch, integrated.Steps.Count)
            {
                Context = context,
                EntryManeuver = integrated.EntryManeuver,
                EventTime = integrated.EventTime,
                EventState = integrated.EventState
            };
            var data = new VariationalSegmentData(_equations.YLength, _equations.HasProcessNoise, integrated.Steps.Count,
                entryY, entryQ, integrated.EntryManeuver, _equations.StageJacobianLength);
            copy.Variational = data;

            _equations.SetIdentity(_y0);
            Array.Clear(_q0);
            _stepper.Context = context;
            using (Frame.UseOrientationCache(_source.OrientationCacheFrame, _source.OrientationCache))
            {
                foreach (var step in integrated.Steps)
                {
                    _cancellation.ThrowIfCancellationRequested();
                    copy.AddStep(step);
                    // The stage states of the accepted step, its first stage the acceleration it stored (#956)
                    _stepper.StepFromStartAcceleration(step.StartPosition, step.StartVelocity, step.StartAcceleration,
                        integrated.BaseEpoch, direction * step.CumulativeTime, direction * step.StepSizeSeconds,
                        out _, out _, out _, out _);
                    _equations.Step(_stepper.StageStates, _source.Forces, context, direction * step.StepSizeSeconds, _y0, _q0,
                        _y1, _q1);
                    // The stage Jacobians of the step, from which a read extends it (#970, D2), as the run keeps them
                    _equations.CopyStageJacobians(_jacobians);
                    data.Append(_y1, _q1, _jacobians);
                    (_y0, _y1) = (_y1, _y0);
                    (_q0, _q1) = (_q1, _q0);
                    if (step.CumulativeTime + step.StepSizeSeconds >= endOffset)
                        break;
                }
            }

            if (segment.Backward != null)
            {
                copy = PropagationSegment.InOrderOfTime(copy, segment.BaseEpoch, segment.BackwardDuration);
            }

            // A segment of a run of its own is evaluated by it, those of the run that executed the plan by the solution
            copy.Dynamics = segment.Dynamics == null ? null : Dynamics;
            return copy;
        }
    }

    // Whether the end of the replay is at or after the base of a segment, as the reads of a solution pick it (#1053)
    private static bool Reaches(PropagationTimeArgument timeArgument, PropagationSegment segment, in Time end)
    {
        double t = timeArgument.SecondsBetween(segment.BaseEpoch, end);
        return t >= 0.0 || PropagationSolution.IsBase(segment, end, ref t);
    }

    // Q⁺ = Q⁻ + B L_e Bᵀ, B = [0 ; I]: the execution error of a burn on the velocity block (C5, model of Gates), as the
    // propagator adds it
    private static void AddExecutionError(double[] execution, double[] q)
    {
        for (int i = 0; i < 3; i++)
        {
            for (int j = i; j < 3; j++)
            {
                q[VariationalEquations.CovarianceIndex(i + 3, j + 3)] += execution[3 * i + j];
            }
        }
    }
}
