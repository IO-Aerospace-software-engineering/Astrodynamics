// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Propagator;

/// <summary>
/// The force model of one numerical propagation, kept to propagate another spacecraft with it afterwards: the forces of
/// its integrator with their ephemeris cache, the settings of the integrator, the observer and frame of the integrated
/// state, the orientation cache, the lock under which the forces are evaluated, and the mass and coefficients of each
/// segment. The avoidance options of the conjunction assessment are propagated with it (step 10, E4; #402).
/// </summary>
/// <remarks>
/// Kept by the <see cref="PropagationSolution"/> of an RK7(8) or Velocity-Verlet propagation and by its spacecraft
/// until its next propagation (<see cref="Spacecraft.LastForceModel"/>), without the steps: about 0.38 MB for one day
/// in LEO with EGM2008 10×10, NRLMSISE-00, the Moon and the Sun (measured alone in CI run 48975625243 of #955 on Linux
/// x64, Windows x64 and macOS arm64, <c>DefaultIntegratorFiguresTests</c>; 0.34 MB in the CI of #789, lot L4 of #668). The forces are not reentrant (their buffers and those of
/// the geopotential): every propagation with them runs under <see cref="SyncRoot"/>, the lock of the forces of the
/// propagator instance (<c>PropagatorBase.DynamicsSyncRoot</c>), shared by its runs and by the dynamics of its
/// RK7(8) solutions (#782, decision 25 of lot L4 of #668).
/// </remarks>
internal sealed class PropagationForceModel
{
    private readonly Integrator _integrator;
    private readonly Time[] _segmentEpochs;
    private readonly ForceEvaluationContext[] _segmentContexts;

    private PropagationForceModel(Integrator integrator, ILocalizable observer, Frame frame,
        PropagationFrameOrientationCache orientationCache, object syncRoot, Time[] segmentEpochs,
        ForceEvaluationContext[] segmentContexts, in Time end, string ownerName)
    {
        OwnerName = ownerName;
        _integrator = integrator;
        Observer = observer;
        Frame = frame;
        OrientationCache = orientationCache;
        SyncRoot = syncRoot;
        _segmentEpochs = segmentEpochs;
        _segmentContexts = segmentContexts;
        Start = segmentEpochs[0];
        End = end;
    }

    /// <summary>What the propagation propagated, for the message of <see cref="SolutionEvaluationGuard"/>.</summary>
    internal string OwnerName { get; }

    /// <summary>Observer of the integrated state, the central body of the propagation.</summary>
    internal ILocalizable Observer { get; }

    /// <summary>Frame of the integrated state.</summary>
    internal Frame Frame { get; }

    /// <summary>The orientation cache of the propagation, or null.</summary>
    internal PropagationFrameOrientationCache OrientationCache { get; }

    /// <summary>The lock under which the forces are evaluated.</summary>
    internal object SyncRoot { get; }

    /// <summary>Start of the propagation.</summary>
    internal Time Start { get; }

    /// <summary>End of the propagation, which its ephemeris and orientation caches cover.</summary>
    internal Time End { get; }

    /// <summary>
    /// The force model of a propagation by RK7(8) or Velocity-Verlet, null for another integrator (its settings cannot be
    /// copied) or when no segment was integrated.
    /// </summary>
    /// <param name="integrator">The integrator of the propagation, with its forces.</param>
    /// <param name="solution">Its solution, whose segments carry their mass and coefficients.</param>
    /// <param name="initialState">The integrated initial state: its observer and frame.</param>
    /// <param name="orientationCache">The orientation cache of the propagation, or null.</param>
    /// <param name="syncRoot">The lock of the forces of the propagator instance, <c>PropagatorBase.DynamicsSyncRoot</c>.</param>
    /// <param name="ownerName">What the propagation propagated, for the message of the re-entrance guard.</param>
    internal static PropagationForceModel TryCreate(IIntegrator integrator, PropagationSolution solution,
        StateVector initialState, PropagationFrameOrientationCache orientationCache, object syncRoot, string ownerName)
    {
        if (integrator is not (RK78Integrator or VVIntegrator) || solution.Segments.Count == 0)
            return null;

        var epochs = new Time[solution.Segments.Count];
        var contexts = new ForceEvaluationContext[solution.Segments.Count];
        for (int i = 0; i < epochs.Length; i++)
        {
            // Every segment carries its context (PropagatorBase)
            var segment = solution.Segments[i];
            epochs[i] = segment.BaseEpoch;
            contexts[i] = segment.Context.Value;
        }

        return new PropagationForceModel((Integrator)integrator, initialState.Observer, initialState.Frame, orientationCache,
            syncRoot, epochs, contexts, solution.End, ownerName);
    }

    /// <summary>Whether the propagation covers <paramref name="epoch"/>, its end excluded.</summary>
    internal bool Covers(in Time epoch) => epoch >= Start && epoch < End;

    /// <summary>
    /// The mass and coefficients at <paramref name="epoch"/>: those of the segment that holds it, the segment after a
    /// maneuver at that epoch.
    /// </summary>
    internal ForceEvaluationContext ContextAt(in Time epoch)
    {
        int index = 0;
        for (int i = 1; i < _segmentEpochs.Length && _segmentEpochs[i] <= epoch; i++)
        {
            index = i;
        }

        return _segmentContexts[index];
    }

    /// <summary>
    /// The state <paramref name="seconds"/> of the time argument past the end of <paramref name="segment"/>, the last
    /// segment of a Velocity-Verlet solution (<paramref name="forward"/>), or before the start of the first: steps of the
    /// integrator of the propagation beyond it, with its forces in <paramref name="context"/>, the context of the segment,
    /// under <see cref="SyncRoot"/> (#955, C7). The forces read the data provider past the caches of the propagation.
    /// </summary>
    internal (Math.Vector3 Position, Math.Vector3 Velocity) Extrapolate(PropagationSegment segment, bool forward,
        double seconds, in ForceEvaluationContext context, PropagationTimeArgument timeArgument)
    {
        var step = forward ? segment.Steps[^1] : segment.Steps[0];
        var position = forward ? step.EndPosition : step.StartPosition;
        var velocity = forward ? step.EndVelocity : step.StartVelocity;
        var acceleration = forward ? step.EndAcceleration : step.StartAcceleration;
        double t = forward ? step.CumulativeTime + step.StepSizeSeconds : step.CumulativeTime;
        using (SolutionEvaluationGuard.Enter(OwnerName))
        lock (SyncRoot)
        {
            if (NewIntegrator(context) is not VVIntegrator verlet)
            {
                throw new InvalidOperationException("The dynamics of an RK7(8) propagation are stepped by its solution.");
            }

            verlet.TimeArgument = timeArgument;
            verlet.Initialize(new StateVector(position, velocity, Observer, segment.BaseEpoch, Frame));
            return verlet.StepsFrom(position, velocity, acceleration, segment.BaseEpoch, t, forward ? seconds : -seconds);
        }
    }

    /// <summary>
    /// A new integrator with the settings of the propagation and its forces, which evaluates them with
    /// <paramref name="context"/> (#415). To be used under <see cref="SyncRoot"/>.
    /// </summary>
    internal Integrator NewIntegrator(in ForceEvaluationContext context)
    {
        var integrator = _integrator.WithSameSettings();
        foreach (var force in _integrator.Forces)
        {
            integrator.AddForce(force);
        }

        integrator.EvaluateForcesWith(context);
        return integrator;
    }
}
