// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Propagator.Variational;

/// <summary>
/// What an RK7(8) propagation needs to evaluate its variational equations again after the fact: its forces, the
/// observer and frame of the integrated state, and the orientation cache it used.
/// </summary>
/// <remarks>
/// <para>
/// Kept by the <see cref="PropagationSolution"/> of every RK7(8) propagation, with or without the variational equations,
/// for the evaluations at any epoch (A3) and for the replay of the conjunction analysis (step 10). It keeps the forces,
/// and through them the ephemeris cache, alive as long as the solution.
/// </para>
/// <para>
/// A read inside a step is the continuous extension of the step, computed once at the first read inside it and published
/// to its segment: of the state (<see cref="StateAt(PropagationSegment, double)"/>, #961), and of the variational values (<see cref="Evaluate"/>,
/// #970), from the stage Jacobians the run kept. The values a run restarts from (an event, the burn of an avoidance
/// option) are a shortened RK7(8) step (#961, D5; #970, D3). Both compute with <see cref="RK78Stepper"/>, the same code
/// as the integrator, in the context of the segment (its mass and coefficients), so a step of the full size reproduces
/// the stored values bit for bit. The orientation cache of the propagation is made active for the central body frame on
/// the evaluating thread only, for the duration of the evaluation (<see cref="Frame.UseOrientationCache"/>): the shared
/// frame is never changed, so evaluations of solutions sharing a central body may run concurrently. The computations of
/// one solution are serialized by its lock: the stepper and the force partials reuse buffers. A read of a step boundary
/// or of a step already extended takes no lock (#961, D4; #970, D4).
/// </para>
/// <para>
/// A solution carried back in time (<see cref="Body.Spacecraft.Spacecraft.PropagateBackward"/>) shows its steps in the order
/// of time and evaluates the ones the run computed, from their start, the later end, with the sign of the run: the reads
/// inside a step keep the accuracy of the integrator, and Φ, Ψ and Q count from the epoch of the state.
/// </para>
/// </remarks>
internal sealed class PropagationDynamics
{
    private readonly object _lock;
    private readonly ForceBase[] _forces;
    private readonly Frame _orientationCacheFrame;
    private readonly PropagationFrameOrientationCache _orientationCache;
    private readonly RK78Stepper _stepper;
    private readonly VariationalEquations _propagationEquations;
    private readonly VariationalEquations _evaluationEquations;
    private readonly double[] _identity;
    private readonly double[] _zeroCovariance;
    private readonly int _carriedCovarianceLength;

    /// <summary>
    /// Record the dynamics of a propagation.
    /// </summary>
    /// <param name="forces">The forces of the integrator, in their order.</param>
    /// <param name="observer">Observer of the integrated state.</param>
    /// <param name="frame">Frame of the integrated state.</param>
    /// <param name="epoch">Initial epoch of the propagation.</param>
    /// <param name="orientationCacheFrame">The frame whose orientation cache the propagation used, or null.</param>
    /// <param name="orientationCache">That cache, or null.</param>
    /// <param name="options">The options of the variational equations, or null when they are off.</param>
    /// <param name="propagationEquations">The equations of the integrator, or null when they are off.</param>
    /// <param name="covariance">The propagated covariance, or null when it is off.</param>
    internal PropagationDynamics(IReadOnlyList<ForceBase> forces, ILocalizable observer, Frame frame, in Time epoch,
        Frame orientationCacheFrame, PropagationFrameOrientationCache orientationCache, VariationalOptions options,
        VariationalEquations propagationEquations, CovarianceModel covariance = null)
        : this(forces, observer, frame, epoch, orientationCacheFrame, orientationCache, options, propagationEquations,
            covariance, new object())
    {
    }

    /// <summary>
    /// Record dynamics that share the forces, and the lock, of another propagation: those of the replay of its
    /// variational equations (<see cref="VariationalReplay"/>), whose evaluations must not run concurrently with its own,
    /// since the force partials reuse buffers.
    /// </summary>
    /// <param name="forces">The forces of the integrator, in their order.</param>
    /// <param name="observer">Observer of the integrated state.</param>
    /// <param name="frame">Frame of the integrated state.</param>
    /// <param name="epoch">Initial epoch of the propagation.</param>
    /// <param name="orientationCacheFrame">The frame whose orientation cache the propagation used, or null.</param>
    /// <param name="orientationCache">That cache, or null.</param>
    /// <param name="options">The options of the variational equations, or null when they are off.</param>
    /// <param name="propagationEquations">The equations of the integrator, or null when they are off.</param>
    /// <param name="covariance">The propagated covariance, or null when it is off.</param>
    /// <param name="syncRoot">The lock of the dynamics whose forces these share.</param>
    internal PropagationDynamics(IReadOnlyList<ForceBase> forces, ILocalizable observer, Frame frame, in Time epoch,
        Frame orientationCacheFrame, PropagationFrameOrientationCache orientationCache, VariationalOptions options,
        VariationalEquations propagationEquations, CovarianceModel covariance, object syncRoot)
    {
        ArgumentNullException.ThrowIfNull(forces);
        _lock = syncRoot ?? throw new ArgumentNullException(nameof(syncRoot));
        _forces = forces.ToArray();
        Observer = observer ?? throw new ArgumentNullException(nameof(observer));
        Frame = frame ?? throw new ArgumentNullException(nameof(frame));
        Epoch = epoch;
        _orientationCacheFrame = orientationCacheFrame;
        _orientationCache = orientationCache;
        Options = options;
        _propagationEquations = propagationEquations;
        Covariance = covariance;

        _stepper = new RK78Stepper(_forces);
        _stepper.Reset(observer, frame, epoch);
        if (options != null)
        {
            _evaluationEquations = new VariationalEquations(options);
            _identity = new double[_evaluationEquations.YLength];
            _evaluationEquations.SetIdentity(_identity);
            int covarianceLength = _evaluationEquations.HasProcessNoise ? VariationalEquations.CovarianceLength : 0;
            _zeroCovariance = new double[covarianceLength];
            _carriedCovarianceLength = _evaluationEquations.CarriedCovarianceLength;
        }
    }

    /// <summary>
    /// The time argument of the propagation, which maps the offsets of the recomputed steps to the epochs of the forces
    /// (#501); TDB by default.
    /// </summary>
    internal PropagationTimeArgument TimeArgument
    {
        get => _stepper.TimeArgument;
        init => _stepper.TimeArgument = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Observer of the integrated state.</summary>
    internal ILocalizable Observer { get; }

    /// <summary>
    /// What the dynamics propagate, for the message of the re-entrance guard of the evaluations
    /// (<see cref="SolutionEvaluationGuard"/>, #955): the spacecraft of the propagation.
    /// </summary>
    internal string OwnerName { get; init; } = "a propagation";

    /// <summary>Frame of the integrated state.</summary>
    internal Frame Frame { get; }

    /// <summary>Initial epoch of the propagation.</summary>
    internal Time Epoch { get; }

    /// <summary>The forces of the integrator, in their order.</summary>
    internal IReadOnlyList<ForceBase> Forces => _forces;

    /// <summary>The frame whose orientation cache the propagation used, or null.</summary>
    internal Frame OrientationCacheFrame => _orientationCacheFrame;

    /// <summary>That cache, or null.</summary>
    internal PropagationFrameOrientationCache OrientationCache => _orientationCache;

    /// <summary>The lock that serializes the evaluations, shared with the replay of the variational equations.</summary>
    internal object SyncRoot => _lock;

    /// <summary>
    /// The integrator of the propagation, for its settings only (<see cref="RK78Integrator.WithSameSettings"/>); null for
    /// dynamics built without it.
    /// </summary>
    internal RK78Integrator Integrator { get; init; }

    /// <summary>The options of the variational equations, or null when they were off.</summary>
    internal VariationalOptions Options { get; }

    /// <summary>The propagated covariance, or null when it was off.</summary>
    internal CovarianceModel Covariance { get; }

    /// <summary>Number of columns of Y, 6 + p; 0 when the variational equations were off.</summary>
    internal int ColumnCount => _evaluationEquations?.ColumnCount ?? 0;

    /// <summary>Length of the cumulative Q: 21 when Q is carried (process noise or covariance), 0 otherwise.</summary>
    internal int CarriedCovarianceLength => _carriedCovarianceLength;

    /// <summary>
    /// Stage Jacobian evaluations of the propagation (13 per step) and of the evaluations after it: 13 per shortened step,
    /// 8 per extension of a step (#970).
    /// </summary>
    internal long StageJacobianEvaluations =>
        (_propagationEquations?.StageJacobianEvaluations ?? 0) + (_evaluationEquations?.StageJacobianEvaluations ?? 0);

    /// <summary>
    /// The cumulative Y and Q, from the start of the propagation, at <paramref name="t"/> seconds from the base epoch of
    /// <paramref name="segment"/>: the stored values at a step boundary, the continuous extension of the variational
    /// equations of the accepted step that contains <paramref name="t"/> inside it (#970), or, with
    /// <paramref name="restart"/>, the shortened step there.
    /// </summary>
    /// <remarks>
    /// The lock of the dynamics is taken only to compute: a shortened step, or the extension of a step no read extended
    /// yet. A read of a step boundary or of an extended step takes no lock (#970, D4).
    /// </remarks>
    /// <param name="segment">The segment.</param>
    /// <param name="t">Seconds from its base epoch.</param>
    /// <param name="y">Y, 6n values.</param>
    /// <param name="q">Q, 21 values when Q is carried (process noise or covariance), none otherwise.</param>
    /// <param name="restart">True for the values a run restarts from: the shortened step inside a step, as the propagation
    /// evaluates them at an event and the replay at the event that ends a segment (#970, D3).</param>
    /// <exception cref="InvalidOperationException">The segment holds no variational data.</exception>
    /// <exception cref="ArgumentException"><paramref name="y"/> does not hold 6n values, or <paramref name="q"/> does
    /// not hold 21 values when Q is carried (process noise or covariance) and none otherwise.</exception>
    internal void Evaluate(PropagationSegment segment, double t, Span<double> y, Span<double> q, bool restart = false)
    {
        AsIntegrated(ref segment, ref t);
        var data = VariationalData(segment);
        if (y.Length != _evaluationEquations.YLength)
            throw new ArgumentException(
                $"Y holds {_evaluationEquations.YLength} values (6 × {_evaluationEquations.ColumnCount}); got {y.Length}.",
                nameof(y));
        if (q.Length != _carriedCovarianceLength)
            throw new ArgumentException(
                _carriedCovarianceLength == 0
                    ? $"Q must be empty without process noise or covariance; got {q.Length} values."
                    : $"Q holds {_carriedCovarianceLength} values with process noise or covariance; got {q.Length}.",
                nameof(q));

        using (SolutionEvaluationGuard.Enter(OwnerName))
        {
            Cumulative(segment, data, t, y, q, restart);
        }
    }

    /// <summary>
    /// The propagated covariance P = Φ P0 Φᵀ + Ψc Pp Ψcᵀ + Q at <paramref name="t"/> seconds from the base epoch of
    /// <paramref name="segment"/> (<see cref="CovarianceModel.Covariance"/>), or the extended covariance
    /// (<see cref="CovarianceModel.ExtendedCovariance"/>), from the values of <see cref="Evaluate"/>.
    /// </summary>
    /// <param name="segment">The segment.</param>
    /// <param name="t">Seconds from its base epoch.</param>
    /// <param name="covariance">P, 36 values, or the extended covariance, m² values.</param>
    /// <param name="extended">Whether the extended covariance is wanted.</param>
    /// <param name="restart">True for the values a run restarts from (<see cref="Evaluate"/>): the cross covariance of the
    /// burn of an avoidance option, with its state and P (#970, D3).</param>
    /// <exception cref="InvalidOperationException">The propagation did not propagate the covariance.</exception>
    /// <exception cref="ArgumentException"><paramref name="covariance"/> does not hold 36 values, or m² values for the
    /// extended covariance; checked before the evaluation.</exception>
    internal void EvaluateCovariance(PropagationSegment segment, double t, Span<double> covariance, bool extended,
        bool restart = false)
    {
        if (Covariance == null)
            throw new InvalidOperationException(
                "The solution holds no covariance: the propagation did not propagate the covariance.");

        int dimension = extended ? Covariance.ExtendedDimension : VariationalEquations.StateDimension;
        if (covariance.Length != dimension * dimension)
            throw new ArgumentException(
                $"The {(extended ? "extended covariance" : "covariance")} holds {dimension * dimension} values " +
                $"({dimension}×{dimension}); got {covariance.Length}.", nameof(covariance));

        AsIntegrated(ref segment, ref t);
        var data = VariationalData(segment);
        Span<double> y = stackalloc double[_evaluationEquations.YLength];
        Span<double> q = stackalloc double[_carriedCovarianceLength];
        using (SolutionEvaluationGuard.Enter(OwnerName))
        {
            Cumulative(segment, data, t, y, q, restart);
        }

        if (extended)
            Covariance.ExtendedCovariance(y, q, covariance);
        else
            Covariance.Covariance(y, q, covariance);
    }

    /// <summary>
    /// The state at <paramref name="t"/> seconds from the base epoch of <paramref name="segment"/>, <see cref="StateAt(PropagationSegment, double)"/> bit
    /// for bit, and the propagated covariance there: the states <see cref="PropagationSolution.GetStateVector"/> and
    /// <see cref="PropagationSolution.Sample"/> give in covariance mode. Inside a step both come from the extension of the
    /// step, of the state (#961) and of the variational equations (#970).
    /// </summary>
    /// <param name="segment">The segment.</param>
    /// <param name="t">Seconds from its base epoch.</param>
    /// <param name="covariance">P, 36 values.</param>
    /// <param name="restartState">True for the state a run restarts from at <paramref name="t"/>
    /// (<see cref="RestartStateAt"/>) and the covariance of the same shortened step (#961, D5; #970, D3).</param>
    /// <param name="displacement">What one sigma of the density of the air moves of the state
    /// (<see cref="CovarianceModel.AtmosphereDisplacement"/>), 6 values; empty when it is not wanted.</param>
    /// <exception cref="InvalidOperationException">The propagation did not propagate the covariance, or the segment holds
    /// no steps.</exception>
    internal (Vector3 Position, Vector3 Velocity) StateAndCovarianceAt(PropagationSegment segment, double t,
        Span<double> covariance, bool restartState = false, Span<double> displacement = default) =>
        StateAndCovarianceAt(segment, t, -1, covariance, restartState, displacement);

    /// <summary>
    /// <see cref="StateAndCovarianceAt(PropagationSegment, double, Span{double}, bool, Span{double})"/> with the index of the step that
    /// holds <paramref name="t"/> when the caller located it (<see cref="PropagationSegment.FindStepIndex(double, int)"/> of
    /// <c>Math.Min(t, segment.DurationSeconds)</c>), or -1 to locate it here: the reads of an ordered grid (#962).
    /// </summary>
    internal (Vector3 Position, Vector3 Velocity) StateAndCovarianceAt(PropagationSegment segment, double t,
        int stepIndex, Span<double> covariance, bool restartState = false, Span<double> displacement = default)
    {
        if (Covariance == null)
            throw new InvalidOperationException(
                "The solution holds no covariance: the propagation did not propagate the covariance.");

        if (AsIntegrated(ref segment, ref t))
            stepIndex = -1;

        var data = VariationalData(segment);
        if (segment.Steps.Count == 0)
            throw new InvalidOperationException("Segment contains no steps.");

        Span<double> y = stackalloc double[_evaluationEquations.YLength];
        Span<double> q = stackalloc double[_carriedCovarianceLength];
        using (SolutionEvaluationGuard.Enter(OwnerName))
        {
            var shortened = Cumulative(segment, data, t, y, q, restartState, stepIndex);
            Covariance.Covariance(y, q, covariance);
            if (!displacement.IsEmpty)
            {
                Covariance.AtmosphereDisplacement(y, displacement);
            }

            return restartState ? shortened : StateOf(segment, t, stepIndex);
        }
    }

    // The cumulative Y and Q at t, and, with restart, the state of the shortened step there (default otherwise), in
    // buffers of the call, so that a read that computes nothing takes no lock
    private (Vector3 Position, Vector3 Velocity) Cumulative(PropagationSegment segment, VariationalSegmentData data,
        double t, Span<double> y, Span<double> q, bool restart, int stepIndex = -1)
    {
        Span<double> segmentY = stackalloc double[_evaluationEquations.YLength];
        Span<double> segmentQ = stackalloc double[data.CovarianceLength];
        var state = SegmentValues(segment, data, t, segmentY, segmentQ, restart, stepIndex);
        VariationalEquations.Compose(_evaluationEquations.ColumnCount, segmentY, segmentQ, data.EntryY, data.EntryQ,
            y, q);
        return state;
    }

    /// <summary>
    /// The state a run restarts from at <paramref name="t"/> seconds from the base epoch of <paramref name="segment"/>: the
    /// stored state at a step boundary, a shortened step from the start of the accepted step that contains
    /// <paramref name="t"/> otherwise, as the propagation computes the state of an event and restarts after a maneuver
    /// (#961, D5). The burn of an avoidance option restarts from it, so that the option is the propagation with that burn.
    /// </summary>
    /// <exception cref="InvalidOperationException">The segment holds no steps or no context.</exception>
    internal (Vector3 Position, Vector3 Velocity) RestartStateAt(PropagationSegment segment, double t)
    {
        ArgumentNullException.ThrowIfNull(segment);
        AsIntegrated(ref segment, ref t);
        if (segment.Steps.Count == 0)
            throw new InvalidOperationException("Segment contains no steps.");

        if (t <= 0.0)
            return (segment.Steps[0].StartPosition, segment.Steps[0].StartVelocity);

        int k = segment.FindStepIndex(System.Math.Min(t, segment.DurationSeconds));
        var step = segment.Steps[k];
        if (t >= step.CumulativeTime + step.StepSizeSeconds)
            return (step.EndPosition, step.EndVelocity);

        using (SolutionEvaluationGuard.Enter(OwnerName))
        lock (_lock)
        {
            using (Frame.UseOrientationCache(_orientationCacheFrame, _orientationCache))
            {
                return Step(segment, ContextOf(segment), k, t - step.CumulativeTime);
            }
        }
    }

    /// <summary>
    /// A shortened step of <paramref name="tau"/> seconds from the start of accepted step <paramref name="step"/> of
    /// <paramref name="segment"/>: Y and Q relative to the segment start, and the state, at the end of that step.
    /// </summary>
    /// <exception cref="InvalidOperationException">The segment holds no variational data.</exception>
    internal (Vector3 Position, Vector3 Velocity) ShortenedStep(PropagationSegment segment, int step, double tau,
        Span<double> ySegment, Span<double> qSegment)
    {
        var data = VariationalData(segment);
        using (SolutionEvaluationGuard.Enter(OwnerName))
        lock (_lock)
        {
            return ShortenedStepCore(segment, data, step, tau, ySegment, qSegment);
        }
    }

    /// <summary>
    /// The state at <paramref name="t"/> seconds from the base epoch of <paramref name="segment"/>: the stored state at a
    /// step boundary, the continuous extension of the accepted step that contains <paramref name="t"/> otherwise (#961,
    /// <see cref="RK78ContinuousExtension"/>), and at or after the event that ends the segment the state the propagator
    /// restarted from (D7). Before the segment, its first state; after it, its last state.
    /// </summary>
    /// <remarks>
    /// The state has the accuracy of the integrator (the design of #961, M2), unlike the cubic Hermite interpolation of
    /// <see cref="PropagationSegment.InterpolateAt(double)"/>. The first read inside a step computes its extension under the lock of
    /// the dynamics: the full step again from its stored start, 12 evaluations of the forces (its first stage the stored
    /// acceleration, #956), then 7 more (8 for the last step of a segment); a later read of the step is the polynomial, without
    /// the lock and without evaluating the forces (D2, D4). A read is a function of the step alone, whatever the reads before
    /// it and the threads. The guard of the evaluations is entered by every read inside a step, extended or not.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The segment holds no steps or no context.</exception>
    internal (Vector3 Position, Vector3 Velocity) StateAt(PropagationSegment segment, double t) => StateAt(segment, t, -1);

    /// <summary>
    /// <see cref="StateAt(PropagationSegment, double)"/> with the index of the step that holds <paramref name="t"/> when the
    /// caller located it (<see cref="PropagationSegment.FindStepIndex(double, int)"/> of
    /// <c>Math.Min(t, segment.DurationSeconds)</c>), or -1 to locate it here: the reads of an ordered grid (#962), bit for
    /// bit.
    /// </summary>
    internal (Vector3 Position, Vector3 Velocity) StateAt(PropagationSegment segment, double t, int stepIndex)
    {
        ArgumentNullException.ThrowIfNull(segment);
        if (AsIntegrated(ref segment, ref t))
            stepIndex = -1;

        if (segment.Steps.Count == 0)
            throw new InvalidOperationException("Segment contains no steps.");

        if (t <= 0.0)
            return (segment.Steps[0].StartPosition, segment.Steps[0].StartVelocity);

        if (segment.EventTime is { } eventTime && t >= eventTime && segment.EventState is { } eventState)
            return eventState;

        int k = stepIndex >= 0 ? stepIndex : segment.FindStepIndex(System.Math.Min(t, segment.DurationSeconds));
        var step = segment.Steps[k];
        if (t >= step.CumulativeTime + step.StepSizeSeconds)
            return (step.EndPosition, step.EndVelocity);

        using (SolutionEvaluationGuard.Enter(OwnerName))
        {
            return RK78ContinuousExtension.Evaluate(Signed(step), ExtensionOf(segment, k),
                (t - step.CumulativeTime) / step.StepSizeSeconds);
        }
    }

    // StateAt without the guard, for a caller that holds it and the lock
    private (Vector3 Position, Vector3 Velocity) StateOf(PropagationSegment segment, double t, int stepIndex)
    {
        if (segment.Steps.Count == 0 || t <= 0.0)
            return segment.Steps.Count == 0 ? default : (segment.Steps[0].StartPosition, segment.Steps[0].StartVelocity);

        if (segment.EventTime is { } eventTime && t >= eventTime && segment.EventState is { } eventState)
            return eventState;

        int k = stepIndex >= 0 ? stepIndex : segment.FindStepIndex(System.Math.Min(t, segment.DurationSeconds));
        var step = segment.Steps[k];
        if (t >= step.CumulativeTime + step.StepSizeSeconds)
            return (step.EndPosition, step.EndVelocity);

        return RK78ContinuousExtension.Evaluate(Signed(step), ExtensionOf(segment, k),
            (t - step.CumulativeTime) / step.StepSizeSeconds);
    }

    // The extension of step k: published by an earlier read, or computed under the lock and published (#961, D2 to D4)
    private RK78StepExtension ExtensionOf(PropagationSegment segment, int k)
    {
        var extension = segment.ExtensionAt(k);
        if (extension != null)
            return extension;

        lock (_lock)
        {
            extension = segment.ExtensionAt(k);
            if (extension != null)
                return extension;

            var step = segment.Steps[k];
            var context = ContextOf(segment);
            using (Frame.UseOrientationCache(_orientationCacheFrame, _orientationCache))
            {
                // The full step again, bit for bit the accepted step, its 13 stages in the stepper; f(t + h, y1) the start
                // acceleration of the next step of the segment, evaluated for the last one
                Step(segment, context, k, step.StepSizeSeconds);
                Vector3? endAcceleration = k + 1 < segment.Steps.Count ? segment.Steps[k + 1].StartAcceleration : null;
                extension = _stepper.Extend(step.StartPosition, step.StartVelocity, step.EndPosition, step.EndVelocity,
                    endAcceleration, segment.BaseEpoch, Direction * step.CumulativeTime,
                    Direction * step.StepSizeSeconds);
            }

            segment.PublishExtension(k, extension);
            return extension;
        }
    }

    private VariationalSegmentData VariationalData(PropagationSegment segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        if (_evaluationEquations == null || segment.Variational == null)
        {
            throw new InvalidOperationException(
                "The segment holds no variational data: the propagation did not integrate the variational equations.");
        }

        return segment.Variational;
    }

    // Y and Q relative to the segment start at t: the stored values at a step boundary; inside a step the extension of
    // its variational equations (#970), or with restart, and at or after the event that ends the segment, the shortened
    // step from which the propagation restarted, and its state (default for the extension)
    private (Vector3 Position, Vector3 Velocity) SegmentValues(PropagationSegment segment, VariationalSegmentData data,
        double t, Span<double> y, Span<double> q, bool restart, int stepIndex)
    {
        if (segment.Steps.Count == 0 || t <= 0.0)
        {
            _identity.AsSpan().CopyTo(y);
            _zeroCovariance.AsSpan().CopyTo(q);
            return segment.Steps.Count == 0
                ? default
                : (segment.Steps[0].StartPosition, segment.Steps[0].StartVelocity);
        }

        // The end of a step as the integrator computes it (t_k + h_k), so that its exact boundary reads the stored values
        int k = stepIndex >= 0 ? stepIndex : segment.FindStepIndex(System.Math.Min(t, segment.DurationSeconds));
        var step = segment.Steps[k];
        if (t >= step.CumulativeTime + step.StepSizeSeconds)
        {
            data.StepEndY(k).CopyTo(y);
            data.StepEndQ(k).CopyTo(q);
            return (step.EndPosition, step.EndVelocity);
        }

        if (restart || segment.EventTime is { } eventTime && t >= eventTime)
        {
            lock (_lock)
            {
                return ShortenedStepCore(segment, data, k, t - step.CumulativeTime, y, q);
            }
        }

        var extension = VariationalExtensionOf(segment, data, k);
        double theta = (t - step.CumulativeTime) / step.StepSizeSeconds;
        ReadOnlySpan<double> yStart = k == 0 ? _identity : data.StepEndY(k - 1);
        ReadOnlySpan<double> qStart = k == 0 ? _zeroCovariance : data.StepEndQ(k - 1);
        extension.EvaluateY(theta, yStart, data.StepEndY(k), y);
        extension.EvaluateQ(theta, qStart, data.StepEndQ(k), q);
        return default;
    }

    // The extension of the variational equations of step k (#970, D2): published by an earlier read, or computed under
    // the lock and published. The full step again from its stored start (its stage states, bit for bit those of the run),
    // the extension of its state (published too when no read computed it), then that of the variational equations from
    // the stage Jacobians the run kept and the 8 Jacobians of the extra stages
    private VariationalStepExtension VariationalExtensionOf(PropagationSegment segment, VariationalSegmentData data,
        int k)
    {
        var extension = data.ExtensionAt(k);
        if (extension != null)
            return extension;

        lock (_lock)
        {
            extension = data.ExtensionAt(k);
            if (extension != null)
                return extension;

            var step = segment.Steps[k];
            var context = ContextOf(segment);
            using (Frame.UseOrientationCache(_orientationCacheFrame, _orientationCache))
            {
                Step(segment, context, k, step.StepSizeSeconds);
                Vector3? endAcceleration = k + 1 < segment.Steps.Count ? segment.Steps[k + 1].StartAcceleration : null;
                var stateExtension = _stepper.Extend(step.StartPosition, step.StartVelocity, step.EndPosition,
                    step.EndVelocity, endAcceleration, segment.BaseEpoch, Direction * step.CumulativeTime,
                    Direction * step.StepSizeSeconds);
                if (segment.ExtensionAt(k) == null)
                    segment.PublishExtension(k, stateExtension);

                ReadOnlySpan<double> yStart = k == 0 ? _identity : data.StepEndY(k - 1);
                ReadOnlySpan<double> qStart = k == 0 ? _zeroCovariance : data.StepEndQ(k - 1);
                extension = _evaluationEquations.Extend(data.StageJacobians(k), _stepper.ExtraStageStates, _forces,
                    context, Direction * step.StepSizeSeconds, yStart, qStart, data.StepEndY(k), data.StepEndQ(k));
            }

            data.PublishExtension(k, extension);
            return extension;
        }
    }

    private (Vector3 Position, Vector3 Velocity) ShortenedStepCore(PropagationSegment segment,
        VariationalSegmentData data, int k, double tau, Span<double> y, Span<double> q)
    {
        var context = ContextOf(segment);
        ReadOnlySpan<double> yStart = k == 0 ? _identity : data.StepEndY(k - 1);
        ReadOnlySpan<double> qStart = k == 0 ? _zeroCovariance : data.StepEndQ(k - 1);

        using (Frame.UseOrientationCache(_orientationCacheFrame, _orientationCache))
        {
            var state = Step(segment, context, k, tau);
            _evaluationEquations.Step(_stepper.StageStates, _forces, context, Direction * tau, yStart, qStart, y, q);
            return state;
        }
    }

    // The direction of the run (RK78Integrator.Direction), which the steps computed again take: -1 for a run back in time
    private double Direction => Integrator?.Direction ?? 1.0;

    // An accepted step with the sign of the direction, for the polynomial of its extension
    private AcceptedStep Signed(in AcceptedStep step) =>
        Direction < 0.0 ? step with { StepSizeSeconds = -step.StepSizeSeconds } : step;

    // The segment and the seconds a read evaluates: for a segment of a run back in time, shown in the order of time, those
    // of the segment that run integrated (PropagationSegment.Backward), whose steps have other indices; true then
    private static bool AsIntegrated(ref PropagationSegment segment, ref double t)
    {
        if (segment?.Backward is not { } backward)
            return false;

        t = segment.BackwardTime(t);
        segment = backward;
        return true;
    }

    private static ForceEvaluationContext ContextOf(PropagationSegment segment) =>
        segment.Context ?? throw new InvalidOperationException("The segment holds no context.");

    // A step of tau seconds from the start of accepted step k, in the context of the segment, its first stage the
    // acceleration the step stored (#956); its stage states stay in the stepper for the variational step
    private (Vector3 Position, Vector3 Velocity) Step(PropagationSegment segment, in ForceEvaluationContext context,
        int k, double tau)
    {
        var step = segment.Steps[k];
        _stepper.Context = context;
        _stepper.StepFromStartAcceleration(step.StartPosition, step.StartVelocity, step.StartAcceleration,
            segment.BaseEpoch, Direction * step.CumulativeTime, Direction * tau, out var position, out var velocity, out _,
            out _);
        return (position, velocity);
    }

    /// <summary>
    /// The state <paramref name="seconds"/> of the time argument past the end of <paramref name="segment"/>
    /// (<paramref name="forward"/>) or before its start: steps of the dynamics beyond it, each no longer than
    /// <paramref name="maximumStep"/>, the first from the end of its last accepted step with the end acceleration of that
    /// step as its first stage, or back from the start of its first with its start acceleration (#955, C7), in the context
    /// of the segment; the later steps evaluate their first stage. The light-time margin of the reads of a propagated
    /// spacecraft beyond the ends of its solution (#527).
    /// </summary>
    /// <exception cref="InvalidOperationException">The segment holds no steps or no context.</exception>
    internal (Vector3 Position, Vector3 Velocity) Extrapolate(PropagationSegment segment, bool forward, double seconds,
        double maximumStep)
    {
        ArgumentNullException.ThrowIfNull(segment);
        if (segment.Steps.Count == 0)
            throw new InvalidOperationException("Segment contains no steps.");

        var context = ContextOf(segment);
        var step = forward ? segment.Steps[^1] : segment.Steps[0];
        var position = forward ? step.EndPosition : step.StartPosition;
        var velocity = forward ? step.EndVelocity : step.StartVelocity;
        var acceleration = forward ? step.EndAcceleration : step.StartAcceleration;
        double t = forward ? step.CumulativeTime + step.StepSizeSeconds : step.CumulativeTime;
        int count = double.IsFinite(maximumStep) && maximumStep > 0.0
            ? (int)System.Math.Max(1.0, System.Math.Ceiling(seconds / maximumStep))
            : 1;
        double h = (forward ? seconds : -seconds) / count;
        using (SolutionEvaluationGuard.Enter(OwnerName))
        lock (_lock)
        {
            using (Frame.UseOrientationCache(_orientationCacheFrame, _orientationCache))
            {
                _stepper.Context = context;
                for (int i = 0; i < count; i++)
                {
                    Vector3 nextPosition, nextVelocity;
                    if (i == 0)
                    {
                        _stepper.StepFromStartAcceleration(position, velocity, acceleration, segment.BaseEpoch, t, h,
                            out nextPosition, out nextVelocity, out _, out _);
                    }
                    else
                    {
                        _stepper.Step(position, velocity, segment.BaseEpoch, t, h, out nextPosition, out nextVelocity,
                            out _, out _);
                    }

                    position = nextPosition;
                    velocity = nextVelocity;
                    t += h;
                }
            }
        }

        return (position, velocity);
    }

    /// <summary>
    /// The acceleration of the forces at the start of accepted step <paramref name="k"/> of <paramref name="segment"/>,
    /// evaluated in the context of the segment as the first stage of a step from it would be; equal to the
    /// <see cref="AcceptedStep.StartAcceleration"/> the propagation stored, which the shortened steps take in its place
    /// (#956).
    /// </summary>
    /// <exception cref="InvalidOperationException">The segment holds no context.</exception>
    internal Vector3 EvaluateStartAcceleration(PropagationSegment segment, int k)
    {
        ArgumentNullException.ThrowIfNull(segment);
        var context = ContextOf(segment);
        var step = segment.Steps[k];
        using (SolutionEvaluationGuard.Enter(OwnerName))
        lock (_lock)
        {
            using (Frame.UseOrientationCache(_orientationCacheFrame, _orientationCache))
            {
                _stepper.Context = context;
                return _stepper.StartStageAcceleration(step.StartPosition, step.StartVelocity, segment.BaseEpoch,
                    step.CumulativeTime);
            }
        }
    }
}
