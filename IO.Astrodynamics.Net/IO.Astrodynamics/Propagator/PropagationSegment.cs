// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Propagator;

/// <summary>
/// One continuous propagation arc (no discontinuities): the accepted integration steps from its base epoch.
/// </summary>
/// <remarks>
/// Immutable from outside the library (decision 55 of #668, decided by S. Guillet, 2026-11-23, #796): an
/// <see cref="Integrators.IIntegrator"/> implemented outside it collects its <see cref="AcceptedStep"/> values and builds
/// its segment once, with <see cref="PropagationSegment(Time, IEnumerable{AcceptedStep})"/>; <see cref="Steps"/> is a
/// read-only view. Before 11.0.0 <c>AddStep</c> was public, so the steps of a published solution could be extended.
/// </remarks>
public sealed class PropagationSegment
{
    private readonly List<AcceptedStep> _steps;
    private readonly ReadOnlyCollection<AcceptedStep> _stepsView;

    // The extension of each step (#961, D3), allocated at the first read inside the segment, each slot written once
    private Integrators.RK78StepExtension[] _extensions;

    /// <summary>
    /// Absolute start time of this segment, a TDB label.
    /// </summary>
    public Time BaseEpoch { get; }

    /// <summary>
    /// Ordered accepted steps in this segment, a read-only view (a cast cannot write it).
    /// </summary>
    public IReadOnlyList<AcceptedStep> Steps => _stepsView;

    /// <summary>
    /// Total elapsed time from BaseEpoch to the end of the last step, in seconds of the time argument of the propagation:
    /// TT seconds about the Earth, TDB seconds about any other central body (#501).
    /// </summary>
    public double DurationSeconds => _steps.Count > 0
        ? _steps[^1].CumulativeTime + _steps[^1].StepSizeSeconds
        : 0.0;

    /// <summary>
    /// The mass and coefficients of the spacecraft during the segment, set by the propagator in RK7(8); null otherwise.
    /// The mass is constant within a segment: fuel burns only at the impulsive maneuvers between segments.
    /// </summary>
    internal ForceEvaluationContext? Context { get; set; }

    /// <summary>
    /// The dynamics that computed the segment when they are not those of its solution (<see cref="PropagationSolution.DynamicsOf"/>):
    /// the past of <see cref="PropagationOptions.CarryInitialState"/>, integrated back in time; null otherwise.
    /// </summary>
    internal PropagationDynamics Dynamics { get; set; }

    /// <summary>
    /// The variational data of the segment, when the propagation integrates the variational equations; null otherwise.
    /// </summary>
    internal VariationalSegmentData Variational { get; set; }

    /// <summary>
    /// The impulsive maneuver that starts the segment, set by the propagator in RK7(8) with or without the variational
    /// equations; null for the first segment and after an event without a maneuver. The replay of the variational
    /// equations by the conjunction analysis adds its execution error there (C5).
    /// </summary>
    internal ManeuverRecord? EntryManeuver { get; set; }

    /// <summary>
    /// The time of the event that ends the segment, in seconds of the time argument from <see cref="BaseEpoch"/>, as the
    /// propagator handled it, set in RK7(8); null when no event ends it. The replay evaluates the variational values
    /// there, as the propagation did, so that the next segment starts from the same doubles.
    /// </summary>
    internal double? EventTime { get; set; }

    /// <summary>
    /// The state at <see cref="EventTime"/> from which the propagator restarted, before the maneuver (#961, D7): a read of
    /// the solution at the event time takes it, so that the jump of the reads across an impulse is its ΔV. Set with
    /// <see cref="EventTime"/>, in RK7(8).
    /// </summary>
    internal (Vector3 Position, Vector3 Velocity)? EventState { get; set; }

    /// <summary>
    /// The extension of step <paramref name="index"/>, or null when it was not computed yet (#961, D2 to D4): a read
    /// without a lock of a slot that is written once, after the extension is computed in full.
    /// </summary>
    internal Integrators.RK78StepExtension ExtensionAt(int index)
    {
        var extensions = System.Threading.Volatile.Read(ref _extensions);
        return extensions == null ? null : System.Threading.Volatile.Read(ref extensions[index]);
    }

    /// <summary>
    /// Publish the extension of step <paramref name="index"/>; under the lock of the dynamics of the solution, which
    /// serializes the writers.
    /// </summary>
    internal void PublishExtension(int index, Integrators.RK78StepExtension extension)
    {
        var extensions = _extensions;
        if (extensions == null)
        {
            extensions = new Integrators.RK78StepExtension[_steps.Count];
            System.Threading.Volatile.Write(ref _extensions, extensions);
        }

        System.Threading.Volatile.Write(ref extensions[index], extension);
    }

    /// <summary>
    /// The segment as a run back in time integrated it (<see cref="Body.Spacecraft.Spacecraft.PropagateBackward"/>), null for
    /// a run forwards: its base the end of this one, its steps in the order they were computed, their times the positive
    /// seconds before that base. The reads inside a step evaluate it
    /// (<see cref="PropagationDynamics"/>), so that they repeat the step that was computed, in its direction; this segment
    /// shows the same steps in the order of time.
    /// </summary>
    internal PropagationSegment Backward { get; private init; }

    // The seconds of the time argument between the ends of a segment run back in time
    private double _backwardDuration;

    /// <summary>The seconds of the time argument between the ends of a segment run back in time, zero for one run
    /// forwards.</summary>
    internal double BackwardDuration => _backwardDuration;

    /// <summary>The segment as its run integrated it, from the start of that run: <see cref="Backward"/> for a run back in
    /// time, itself for a run forwards.</summary>
    internal PropagationSegment Integrated => Backward ?? this;

    /// <summary>
    /// The seconds before the base of <see cref="Backward"/> of <paramref name="t"/>, seconds after the base of this
    /// segment: zero at its end or after it, and past the last step at its start or before it, so that the two ends read
    /// the stored states.
    /// </summary>
    internal double BackwardTime(double t) => t <= 0.0 ? double.PositiveInfinity
        : t >= DurationSeconds ? 0.0
        : _backwardDuration - t;

    /// <summary>
    /// The segment of a run back in time in the order of time: from <paramref name="start"/>, the end of the run, to the
    /// base of <paramref name="backward"/>, <paramref name="duration"/> seconds of the time argument later
    /// (<see cref="BackwardDuration"/>), each step the one computed with its ends exchanged.
    /// </summary>
    internal static PropagationSegment InOrderOfTime(PropagationSegment backward, in Time start, double duration)
    {
        var steps = new List<AcceptedStep>(backward._steps.Count);
        double from = 0.0;
        for (int i = backward._steps.Count - 1; i >= 0; i--)
        {
            var step = backward._steps[i];
            double to = duration - step.CumulativeTime;
            steps.Add(new AcceptedStep(from, to - from, step.EndPosition, step.EndVelocity, step.StartPosition,
                step.StartVelocity, step.EndAcceleration, step.StartAcceleration));
            from = to;
        }

        return new PropagationSegment(start, steps)
        {
            Backward = backward, _backwardDuration = duration, Context = backward.Context
        };
    }

    /// <summary>The number of steps whose extension was computed, for the tests.</summary>
    internal int ExtendedStepCount
    {
        get
        {
            var extensions = System.Threading.Volatile.Read(ref _extensions);
            if (extensions == null) return 0;
            int count = 0;
            for (int i = 0; i < extensions.Length; i++)
            {
                if (System.Threading.Volatile.Read(ref extensions[i]) != null) count++;
            }

            return count;
        }
    }

    /// <summary>
    /// A segment of no step from <paramref name="baseEpoch"/>: what an integrator returns for a duration of zero.
    /// </summary>
    /// <param name="baseEpoch">The start of the segment, a TDB label.</param>
    public PropagationSegment(Time baseEpoch)
    {
        BaseEpoch = baseEpoch;
        _steps = new List<AcceptedStep>();
        _stepsView = _steps.AsReadOnly();
    }

    /// <summary>
    /// A segment of the given steps from <paramref name="baseEpoch"/>, copied: a later change of
    /// <paramref name="steps"/> does not reach it (decision 55 of #668).
    /// </summary>
    /// <param name="baseEpoch">The start of the segment, a TDB label.</param>
    /// <param name="steps">The accepted steps, in order, their times counted from <paramref name="baseEpoch"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="steps"/> is null.</exception>
    public PropagationSegment(Time baseEpoch, IEnumerable<AcceptedStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        BaseEpoch = baseEpoch;
        _steps = new List<AcceptedStep>(steps);
        _stepsView = _steps.AsReadOnly();
    }

    /// <summary>
    /// An empty segment with room for <paramref name="estimatedStepCount"/> steps, filled by the library's integrators
    /// through <see cref="AddStep"/>; internal since 11.0.0 (decision 55 of #668).
    /// </summary>
    internal PropagationSegment(Time baseEpoch, int estimatedStepCount)
    {
        BaseEpoch = baseEpoch;
        _steps = new List<AcceptedStep>(estimatedStepCount);
        _stepsView = _steps.AsReadOnly();
    }

    /// <summary>
    /// The capacity of the list of accepted steps, in steps: the memory the segment holds for them (#768, #790).
    /// </summary>
    internal int StepCapacity => _steps.Capacity;

    /// <summary>
    /// Releases the capacity reserved beyond the accepted steps, for a segment that an event ended.
    /// </summary>
    internal void TrimExcess() => _steps.TrimExcess();

    /// <summary>
    /// Add an accepted step to this segment; internal since 11.0.0 (decision 55 of #668).
    /// </summary>
    internal void AddStep(in AcceptedStep step)
    {
        _steps.Add(step);
    }

    /// <summary>
    /// Replace the last accepted step: the step of an event that Velocity-Verlet integrates again to the label of the
    /// event (#572).
    /// </summary>
    internal void ReplaceLastStep(in AcceptedStep step)
    {
        _steps[^1] = step;
    }

    /// <summary>
    /// Interpolate position and velocity at time t (seconds from BaseEpoch)
    /// using cubic Hermite interpolation within the appropriate step.
    /// </summary>
    /// <remarks>
    /// The interpolation is exact at the step boundaries only. Between them its error grows as the fourth power of the
    /// step size: about 100 m in LEO for the steps of an RK7(8) integration at its default tolerance. For an RK7(8)
    /// propagation, <see cref="PropagationSolution.InterpolateAt"/> computes the state at the accuracy of the
    /// integrator instead. Internal since 11.0.0 (decision 55 of #668): the reader of a solution is
    /// <see cref="PropagationSolution.GetStateVector"/>.
    /// </remarks>
    internal (Vector3 position, Vector3 velocity) InterpolateAt(double t) => InterpolateAt(t, -1);

    /// <summary>
    /// <see cref="InterpolateAt(double)"/> with the index of the step that holds <paramref name="t"/> when the caller
    /// located it (<see cref="FindStepIndex(double, int)"/> of <c>Math.Min(t, DurationSeconds)</c>), or -1 to locate it
    /// here: the reads of an ordered grid (#962), bit for bit.
    /// </summary>
    internal (Vector3 position, Vector3 velocity) InterpolateAt(double t, int stepIndex)
    {
        if (_steps.Count == 0)
            throw new InvalidOperationException("Segment contains no steps.");

        if (t <= 0.0)
            return (_steps[0].StartPosition, _steps[0].StartVelocity);

        double duration = DurationSeconds;
        if (t >= duration)
            return (_steps[^1].EndPosition, _steps[^1].EndVelocity);

        // Binary search for the step containing time t
        int idx = stepIndex >= 0 ? stepIndex : FindStepIndex(t);
        return HermiteInterpolate(in CollectionsMarshal.AsSpan(_steps)[idx], t);
    }

    /// <summary>
    /// Find the index of the step containing time t using binary search. At the boundary between two steps, the
    /// earlier one.
    /// </summary>
    internal int FindStepIndex(double t) => BinarySearch(CollectionsMarshal.AsSpan(_steps), t, 0, _steps.Count - 1);

    /// <summary>
    /// <see cref="FindStepIndex(double)"/>, searched forward from step <paramref name="from"/>: the reads of an ordered
    /// grid, whose step is at or after the step of the read before (#962). The same index: the first step whose end is at
    /// or after <paramref name="t"/>, the last one when none is, so the search starts at <paramref name="from"/> only when
    /// <paramref name="t"/> is after the end of the step before it, from the first step otherwise; it doubles its stride
    /// from there, then bisects as <see cref="FindStepIndex(double)"/> does.
    /// </summary>
    internal int FindStepIndex(double t, int from)
    {
        var steps = CollectionsMarshal.AsSpan(_steps);
        int last = steps.Length - 1;
        if (from <= 0 || from > last || !(t > End(steps[from - 1])))
            return FindStepIndex(t);

        // t is after the end of step from - 1: the step is in [from, last]; gallop to a step whose end is at or after t
        int lo = from;
        int hi = from;
        int stride = 1;
        while (hi < last && t > End(steps[hi]))
        {
            lo = hi + 1;
            hi = System.Math.Min(hi + stride, last);
            stride *= 2;
        }

        return BinarySearch(steps, t, lo, hi);
    }

    private static double End(in AcceptedStep step) => step.CumulativeTime + step.StepSizeSeconds;

    // The first step of [lo, hi] whose end is at or after t, hi when none is
    private static int BinarySearch(ReadOnlySpan<AcceptedStep> steps, double t, int lo, int hi)
    {
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            double stepEnd = steps[mid].CumulativeTime + steps[mid].StepSizeSeconds;

            if (t > stepEnd)
                lo = mid + 1;
            else
                hi = mid;
        }

        return lo;
    }

    /// <summary>
    /// Cubic Hermite interpolation within an accepted step; internal since 11.0.0 (decision 55 of #668).
    /// </summary>
    internal static (Vector3 position, Vector3 velocity) HermiteInterpolate(in AcceptedStep step, double t)
    {
        double localT = t - step.CumulativeTime;
        double theta = localT / step.StepSizeSeconds;
        double h = step.StepSizeSeconds;

        double t2 = theta * theta;
        double t3 = t2 * theta;

        // Hermite basis functions
        double h00 = 2.0 * t3 - 3.0 * t2 + 1.0;
        double h10 = t3 - 2.0 * t2 + theta;
        double h01 = -2.0 * t3 + 3.0 * t2;
        double h11 = t3 - t2;

        // Position: H00*r0 + H10*h*v0 + H01*r1 + H11*h*v1
        var pos = step.StartPosition * h00 + step.StartVelocity * (h10 * h)
                  + step.EndPosition * h01 + step.EndVelocity * (h11 * h);

        // Velocity: H00*v0 + H10*h*a0 + H01*v1 + H11*h*a1
        var vel = step.StartVelocity * h00 + step.StartAcceleration * (h10 * h)
                  + step.EndVelocity * h01 + step.EndAcceleration * (h11 * h);

        return (pos, vel);
    }
}
