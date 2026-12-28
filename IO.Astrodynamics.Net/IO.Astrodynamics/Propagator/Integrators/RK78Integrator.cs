// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Events;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Propagator.Integrators;

/// <summary>
/// Prince-Dormand 7(8) Runge-Kutta integrator with adaptive or fixed step-size control.
/// 13-stage, 8th-order accurate with embedded 7th-order error estimate.
/// Implements the PI step-size controller from Hairer, Norsett, Wanner §II.4
/// and a mixed absolute/relative error norm per component (Montenbruck &amp; Gill §4.4).
/// Produces a PropagationSegment with AcceptedSteps for dense output interpolation.
/// </summary>
public sealed class RK78Integrator : Integrator
{
    /// <summary>
    /// The consecutive rejections of a step after which the adaptive step fails. With the variational equations in the
    /// step control and a minimum step size below 10 ms, a step whose retry would repeat it (at the minimum step size, or
    /// the time remaining below it) is accepted when its state meets its tolerance, whatever the error of Y (#468), so
    /// there the guard stops a state that misses its tolerance only. The message names Y when the state met its
    /// tolerance at the last rejection, the error of Y alone rejecting the step.
    /// </summary>
    private const int MaxRejections = 100;

    /// <summary>
    /// With the variational equations in the step control, the number of consecutive accepted steps that must cover at
    /// least <see cref="CollapseFlightTime"/> of flight, or the step is taken as collapsed (#420).
    /// </summary>
    /// <remarks>
    /// Set by measurement (#420): over the test suite with the option, the smallest mean step over 10 000 consecutive
    /// steps is 0.595 s (an eclipsing LEO with SRP at 1e-13 over a day, at its shadow crossings), and no other
    /// propagation reaches 10 000 steps in a segment; the collapses of the step in dense air before #420 had a mean step
    /// of 2e-4 s to 2e-6 s. The threshold, a mean step of 10 ms, is 60 times below the first and 50 times above the
    /// mildest of the second. With no step across a shadow contact (#445) that propagation, R3 at 1e-13, takes 2 578
    /// steps over its day (2 964 before #445), so no block of 10 000 steps: the margin is unchanged or larger. The steps are counted in disjoint blocks from the start of the segment, so a collapse that
    /// begins within a block is caught at the end of the next one, after 10 000 to 20 000 steps. The message names the
    /// error, of Y or of the state, that held the last step.
    /// </remarks>
    internal const int CollapseStepCount = 10000;

    /// <summary>The flight time, in s, that <see cref="CollapseStepCount"/> consecutive accepted steps must cover.</summary>
    internal const double CollapseFlightTime = 100.0;
    private const double LandingTolerance = 1e-12;

    /// <summary>
    /// The margin, in s, within which a zero of a switching function at either end of a computed step does not cut it
    /// (#445): a contact on the end of a step, which the next step starts from.
    /// </summary>
    internal const double ContactMarginSeconds = 1e-3;

    // The tolerance, in s, of the bisection of a switching function on the cubic Hermite of a computed step (#445)
    private const double ContactRootTolerance = 1e-6;

    // The switching functions of the forces (#445): their values at the start and at the end of the computed step, and
    // the force and the index in it of each (#956: a probe of the root search reads its function alone); null when no
    // force has one or in fixed-step mode
    private double[] _switchStart;
    private double[] _switchEnd;
    private int[] _switchForce;
    private int[] _switchIndex;
    private StateVector _switchState;

    /// <summary>Absolute error tolerance (meters for position, m/s for velocity).</summary>
    public double AbsoluteTolerance { get; }

    /// <summary>Relative error tolerance (dimensionless).</summary>
    public double RelativeTolerance { get; }

    /// <summary>Whether the integrator uses adaptive step-size control.</summary>
    public bool AdaptiveMode { get; }

    // Step controller (null in fixed mode)
    private readonly RK78StepController _controller;

    // Whether the collapse guard can stop a run of steps at the minimum step size: CollapseStepCount of them cover less
    // than CollapseFlightTime, a minimum step size below 10 ms (#468)
    private bool CollapseGuardCoversTheMinimumStep =>
        _controller.MinStepSize * CollapseStepCount < CollapseFlightTime;

    // Initial step size for reset at segment boundaries
    private readonly double _initialH;

    // Current internal step size (seconds, always positive)
    private double _currentH;

    // The 13 stages of a step, with their reusable stage states (avoids per-step allocations)
    private readonly RK78Stepper _stepper;

    // Variational equations, null when off; Y and Q relative to the segment start, at the start and end of a step
    private VariationalEquations _variational;
    private bool _variationalInStepControl;
    private double[] _variationalY0;
    private double[] _variationalY1;
    private double[] _variationalQ0;
    private double[] _variationalQ1;
    private double[] _variationalScales;
    private double[] _variationalJacobians;

    // The bodies that can dominate a state of the run, from its forces (#904): read at the first step after Initialize,
    // null when no third-body force has an ephemeris cache
    private DominantBody _dominantBody;
    private bool _dominantBodyRead;

    // The next segment, set by BeginVariationalSegment
    private bool _variationalSegmentPending;
    private ForceEvaluationContext _variationalContext;
    private double[] _variationalEntryY;
    private double[] _variationalEntryQ;
    private ManeuverRecord? _variationalEntryManeuver;

    /// <summary>
    /// Create an adaptive RK7(8) integrator.
    /// Forces are added externally via <see cref="Integrator.AddForce"/>;
    /// a <see cref="CentralBodyPropagator"/> calls <see cref="Initialize"/> with its initial state; call it yourself only
    /// to integrate without a propagator.
    /// </summary>
    public RK78Integrator(
        double absoluteTolerance = 1e-9,
        double relativeTolerance = 1e-9,
        double initialStepSizeSeconds = 60.0,
        double minStepSizeSeconds = 1e-6,
        double maxStepSizeSeconds = 86400.0,
        double safetyFactor = 0.9,
        double minFactor = 0.2,
        double maxFactor = 5.0)
    {
        if (absoluteTolerance <= 0) throw new ArgumentOutOfRangeException(nameof(absoluteTolerance), "Must be positive.");
        if (relativeTolerance <= 0) throw new ArgumentOutOfRangeException(nameof(relativeTolerance), "Must be positive.");
        if (initialStepSizeSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(initialStepSizeSeconds), "Must be positive.");

        AbsoluteTolerance = absoluteTolerance;
        RelativeTolerance = relativeTolerance;
        AdaptiveMode = true;

        _controller = new RK78StepController(safetyFactor, minFactor, maxFactor, minStepSizeSeconds, maxStepSizeSeconds);
        _initialH = initialStepSizeSeconds;
        _currentH = initialStepSizeSeconds;

        _stepper = new RK78Stepper(ForceList);
    }

    /// <summary>
    /// Create a fixed-step RK7(8) integrator (no error control).
    /// Uses the 8th-order solution unconditionally.
    /// </summary>
    public RK78Integrator(double fixedStepSizeSeconds)
    {
        if (fixedStepSizeSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(fixedStepSizeSeconds), "Must be positive.");

        AbsoluteTolerance = double.MaxValue;
        RelativeTolerance = double.MaxValue;
        AdaptiveMode = false;

        _controller = null;
        _initialH = fixedStepSizeSeconds;
        _currentH = fixedStepSizeSeconds;

        _stepper = new RK78Stepper(ForceList);
    }

    /// <summary>
    /// Initialize the integrator with the initial state.
    /// Sets the observer and frame, allocates the stage pool, and resets the step and the PI controller.
    /// Called by the propagator once the forces are added, at the start of every run and after each event (#782: before
    /// 11.0.0 not at the start of a run, so the first segment of a second run of one propagator started from the last
    /// step and controller history of the first).
    /// </summary>
    public override void Initialize(StateVector initialState)
    {
        if (initialState == null) throw new ArgumentNullException(nameof(initialState));
        base.Initialize(initialState);

        _stepper.Reset(Observer, ReferenceFrame, initialState.Epoch);

        // Reset step size and PI controller at segment boundaries.
        // After a maneuver the velocity is discontinuous, so the previous segment's
        // step size is inappropriate — start conservatively to avoid stepping over
        // nearby events (e.g., a periapsis crossing immediately after a burn).
        _currentH = _initialH;
        _controller?.Reset();
        _dominantBodyRead = false;
    }

    /// <summary>
    /// The settings of this integrator as options (<see cref="RK78IntegratorOptions"/>), the steps rounded to the nearest
    /// tick: the integrator of a propagation reported by <see cref="PropagationSolution.Options"/>.
    /// </summary>
    internal RK78IntegratorOptions Settings => AdaptiveMode
        ? new RK78IntegratorOptions
        {
            AbsoluteTolerance = AbsoluteTolerance, RelativeTolerance = RelativeTolerance,
            InitialStep = Time.SecondsToSpan(_initialH), MinStep = Time.SecondsToSpan(_controller.MinStepSize),
            MaxStep = Time.SecondsToSpan(_controller.MaxStepSize), SafetyFactor = _controller.SafetyFactor,
            MinFactor = _controller.MinFactor, MaxFactor = _controller.MaxFactor
        }
        : new RK78IntegratorOptions { FixedStep = Time.SecondsToSpan(_initialH) };

    /// <summary>
    /// The direction of the runs of this integrator: 1, forwards, or -1, back in time from the base of the segment
    /// (<see cref="Body.Spacecraft.Spacecraft.PropagateBackward"/>). The loop of a segment counts its progress in positive
    /// seconds, those of the accepted steps, whatever the direction; the steps it computes, their epochs and the variational
    /// equations take the sign, so that a run forwards multiplies by 1, which changes no bit. A run back in time has no
    /// event detector.
    /// </summary>
    internal double Direction { get; set; } = 1.0;

    /// <summary>
    /// A new integrator with the settings of this one (tolerances, step sizes and controller, or the fixed step), without
    /// forces or variational equations: the integrator of the propagation of an avoidance option from the state at its
    /// burn (step 10, E4).
    /// </summary>
    internal override Integrator WithSameSettings()
    {
        return AdaptiveMode
            ? new RK78Integrator(AbsoluteTolerance, RelativeTolerance, _initialH, _controller.MinStepSize,
                _controller.MaxStepSize, _controller.SafetyFactor, _controller.MinFactor, _controller.MaxFactor)
            : new RK78Integrator(_initialH);
    }

    /// <inheritdoc />
    internal override void EvaluateForcesWith(in ForceEvaluationContext context)
    {
        base.EvaluateForcesWith(context);
        _stepper.Context = context;
    }

    /// <summary>
    /// The variational equations integrated with the state, null when they are off.
    /// </summary>
    internal VariationalEquations VariationalEquations => _variational;

    /// <summary>
    /// Integrate the variational equations with the state from now on.
    /// </summary>
    /// <param name="options">What to integrate.</param>
    internal void EnableVariationalEquations(VariationalOptions options)
    {
        _variational = new VariationalEquations(options);
        _variationalInStepControl = options.IncludeInStepControl && AdaptiveMode;
        int covarianceLength = _variational.HasProcessNoise ? VariationalEquations.CovarianceLength : 0;
        _variationalY0 = new double[_variational.YLength];
        _variationalY1 = new double[_variational.YLength];
        _variationalQ0 = new double[covarianceLength];
        _variationalQ1 = new double[covarianceLength];
        _variationalScales = new double[_variational.ColumnCount];
        _variationalJacobians = new double[_variational.StageJacobianLength];
    }

    /// <summary>
    /// Prepare the variational data of the next segment: <see cref="IntegrateSegment"/> creates it, attaches it to the
    /// segment and fills it with Y and Q at the end of each accepted step.
    /// </summary>
    /// <param name="context">Mass and coefficients of the segment.</param>
    /// <param name="entryY">Cumulative Y at the segment start.</param>
    /// <param name="entryQ">Cumulative Q at the segment start; empty when Q is not carried (no process noise, no
    /// covariance).</param>
    /// <param name="entryManeuver">The maneuver that starts the segment, if any.</param>
    /// <exception cref="InvalidOperationException">The variational equations are off.</exception>
    internal void BeginVariationalSegment(in ForceEvaluationContext context, double[] entryY, double[] entryQ,
        ManeuverRecord? entryManeuver)
    {
        if (_variational == null)
            throw new InvalidOperationException("The variational equations are not enabled on this integrator.");

        _variationalSegmentPending = true;
        _variationalContext = context;
        _variationalEntryY = entryY;
        _variationalEntryQ = entryQ;
        _variationalEntryManeuver = entryManeuver;
    }

    /// <summary>
    /// The largest initial capacity, in steps, of the buffers of a segment in adaptive mode, before the 16 steps of margin
    /// (#768): the estimate there, the duration over the current step, has nothing to do with the steps the controller
    /// takes, which grows the step by up to <c>maxFactor</c> per step, and the buffers grow by doubling. 4096 keeps the
    /// estimate of every propagation whose current step divides its segment into 4096 steps or fewer (a day at the 60 s
    /// default initial step: 1440), so their buffers are those of 11.0.0.
    /// </summary>
    internal const int AdaptiveCapacityLimit = 4096;

    /// <summary>
    /// The largest initial capacity, in steps, of the buffers of a segment in fixed mode (#768): the step count of the
    /// segment, which the integrator takes unless an event ends it, up to 65536 steps (10 MB of accepted steps), the
    /// buffers growing by doubling beyond.
    /// </summary>
    internal const int FixedCapacityLimit = 65536;

    // The doubles the variational equations store per accepted step in their widest array: Y, or Q with process noise
    private int VariationalDoublesPerStep =>
        VariationalEquations.StoredDoublesPerStep(_variational.ParameterCount, _variational.HasProcessNoise);

    /// <summary>
    /// The initial capacity, in steps, of the buffers of a segment of <paramref name="durationSeconds"/> from a current
    /// step of <paramref name="stepSeconds"/> (#768): in adaptive mode the duration over the step, at most
    /// <see cref="AdaptiveCapacityLimit"/>, plus 16; in fixed mode the step count of the segment, the duration over the
    /// step plus 2, at most <see cref="FixedCapacityLimit"/>. The estimate is computed in double, so a step far below the
    /// segment neither overflows an <c>int</c> nor reserves memory for steps the integrator does not take. The capacity
    /// does not enter the arithmetic: results do not depend on it.
    /// </summary>
    /// <param name="adaptive">Whether the integrator controls its step.</param>
    /// <param name="durationSeconds">The duration of the segment, in seconds of the time argument.</param>
    /// <param name="stepSeconds">The current step: the initial step after <see cref="Initialize"/>, or the fixed step.</param>
    /// <param name="doublesPerStep">The doubles of the widest variational array per step, 0 without the variational
    /// equations.</param>
    /// <exception cref="ArgumentException">In fixed mode, the steps of the segment cannot be stored: their count, or that
    /// count times <paramref name="doublesPerStep"/>, exceeds the largest array .NET allocates.</exception>
    internal static int InitialStepCapacity(bool adaptive, double durationSeconds, double stepSeconds, int doublesPerStep)
    {
        double quotient = durationSeconds / stepSeconds;
        if (!(quotient > 0.0))
        {
            quotient = 0.0;
        }

        if (adaptive)
        {
            return (int)System.Math.Min(System.Math.Floor(quotient), AdaptiveCapacityLimit) + 16;
        }

        RequireStorableFixedSegment(quotient, durationSeconds, stepSeconds, doublesPerStep, nameof(durationSeconds));
        return (int)System.Math.Min(System.Math.Floor(quotient) + 2.0, FixedCapacityLimit);
    }

    // The steps of a fixed-step segment that an array cannot hold, refused with the message of #768 (the shared rule of
    // the Integrator base, #864)
    private static void RequireStorableFixedSegment(double quotient, double durationSeconds, double stepSeconds,
        int doublesPerStep, string paramName)
    {
        RequireStorableFixedSegment(quotient, durationSeconds, stepSeconds, doublesPerStep, "fixed step",
            "Take a longer fixed step or the adaptive mode.", paramName);
    }

    /// <summary>
    /// In fixed mode, refuses a propagation whose first segment, the whole of its <paramref name="durationSeconds"/>, the
    /// integrator cannot store (#768), as <see cref="InitialStepCapacity"/> would when its first segment starts: checked
    /// by the propagator when it is built and by every run before it re-arms the spacecraft, whatever the subclass of
    /// <see cref="PropagatorBase"/> (#924), with the variational equations it enabled. A segment after an event is
    /// shorter. Nothing in adaptive mode.
    /// </summary>
    /// <exception cref="ArgumentException">The steps of the segment cannot be stored, named
    /// <paramref name="paramName"/>.</exception>
    internal void RequireStorableFixedSteps(double durationSeconds, string paramName)
    {
        if (AdaptiveMode)
        {
            return;
        }

        double quotient = durationSeconds / _initialH;
        RequireStorableFixedSegment(quotient > 0.0 ? quotient : 0.0, durationSeconds, _initialH,
            _variational != null ? VariationalDoublesPerStep : 0, paramName);
    }

    /// <summary>
    /// The rule of <see cref="RequireStorableFixedSteps(double, string)"/> with the doubles per step of the variational
    /// equations a run will enable, given by <paramref name="doublesPerStep"/> (0 without them), for a caller that holds
    /// the integrator a run builds but not its equations (<see cref="IO.Astrodynamics.Mission.Scenario.Simulate"/>, #923). The doubles are
    /// read only where they can decide: in fixed mode, for a segment of more steps than an array holds at the most doubles
    /// of the equations (<see cref="VariationalEquations.MaximumStoredDoublesPerStep"/>, 48: Cd and Cr); below, every count
    /// of doubles stores them; above, the refusal and its message are those of the run.
    /// </summary>
    /// <exception cref="ArgumentException">The steps of the segment cannot be stored, named
    /// <paramref name="paramName"/>.</exception>
    internal void RequireStorableFixedSteps(double durationSeconds, Func<int> doublesPerStep, string paramName)
    {
        if (AdaptiveMode)
        {
            return;
        }

        double quotient = durationSeconds / _initialH;
        quotient = quotient > 0.0 ? quotient : 0.0;
        int doubles = System.Math.Ceiling(quotient) > Array.MaxLength / VariationalEquations.MaximumStoredDoublesPerStep
            ? doublesPerStep()
            : 0;
        RequireStorableFixedSegment(quotient, durationSeconds, _initialH, doubles, paramName);
    }

    /// <summary>
    /// Integrate a full segment from the given start state.
    /// The integrator runs free with adaptive (or fixed) step control.
    /// Each accepted step is stored as an AcceptedStep for dense output.
    /// Event detectors are checked after each accepted step.
    /// </summary>
    /// <exception cref="ArgumentException">In fixed mode, the steps of the segment cannot be stored (#768), named
    /// <paramref name="durationSeconds"/>, before anything is allocated; <see cref="Integrator.AcceptedSeconds"/> is 0
    /// then, the segment having accepted no step (#924).</exception>
    public override IntegrationResult IntegrateSegment(
        Vector3 startPosition, Vector3 startVelocity,
        Time baseEpoch, double durationSeconds,
        IReadOnlyList<IEventDetector> eventDetectors = null)
    {
        // Before the capacity check, as Velocity-Verlet since #864: a segment refused has accepted no step, so a run that
        // throws there has reached the base of the segment, not the end of the previous segment's last step (#924)
        AcceptedSeconds = 0.0;
        int estimatedSteps = InitialStepCapacity(AdaptiveMode, durationSeconds, _currentH,
            _variationalSegmentPending ? VariationalDoublesPerStep : 0);
        var segment = new PropagationSegment(baseEpoch, estimatedSteps);
        var variational = StartVariationalSegment(segment, estimatedSteps, startPosition, startVelocity);

        var pos = startPosition;
        var vel = startVelocity;
        double t = 0.0;
        double h = System.Math.Min(_currentH, durationSeconds);
        int rejections = 0;

        // The guard against a collapse of the step held by the variational equations (#420): the accepted steps since
        // the last check and the time they started at
        int collapseSteps = 0;
        double collapseStart = 0.0;

        // Initialize event detector g-values: a gated detector open at the base from the start of its search (#581), the
        // detector of the event just handled from its g-value past that root
        double[] prevG = null;
        double[] currG = null;
        int[] crossed = null;
        IEventDetector justHandled = null;
        if (eventDetectors != null && eventDetectors.Count > 0)
        {
            UpdateEvalState(pos, vel, baseEpoch);
            (prevG, justHandled) = EventValuesAtBase(eventDetectors, EvalState);
            currG = new double[eventDetectors.Count];
            crossed = new int[eventDetectors.Count];
        }
        else
        {
            SkipRoot = false;
        }

        // The gates still closed at the base (#569), but that of the detector of the event just handled, which it decided
        var gates = EventGates.Create(eventDetectors, baseEpoch, prevG, justHandled);

        // The switching functions of the forces at the base (#445), adaptive mode only, and the end of the step attempted
        // before a cut at a zero of one of them (NaN when no cut is pending)
        bool switching = AdaptiveMode && StartSwitchingFunctions(pos, baseEpoch);
        double attemptedEnd = double.NaN;

        while (true)
        {
            double remaining = durationSeconds - t;

            if (remaining <= LandingTolerance * System.Math.Max(1.0, durationSeconds))
                break;

            if (h > remaining)
                h = remaining;

            // Compute one RK78 step
            var (posNew, velNew, err) = ComputeRK78Step(pos, vel, baseEpoch, Direction * t, Direction * h);

            // A step never crosses a zero of a switching function (#445): one that does is computed again up to the
            // earliest zero, before the controller judges it, without counting a rejection or changing its history
            if (switching && CutAtContact(pos, vel, posNew, velNew, baseEpoch, t, h, out double hContact))
            {
                if (double.IsNaN(attemptedEnd))
                    attemptedEnd = t + h;

                h = hContact;
                continue;
            }

            double stateError = err;
            double variationalError = 0.0;
            if (variational != null && _variationalInStepControl)
            {
                AdvanceVariational(Direction * h);
                variationalError = _variational.ScaledError(_variationalY0, _variationalY1, _variationalScales,
                    AbsoluteTolerance, RelativeTolerance);
                err = System.Math.Max(err, variationalError);
            }

            if (AdaptiveMode)
            {
                var (accepted, hNew) = _controller.Evaluate(h, err);

                // When the retry would repeat this very step (h at the minimum step size, or the time remaining below it),
                // a rejection on the error of Y alone would repeat it with the same error until the guard below throws:
                // that error is the rounding noise of the stage Jacobians, which no smaller step lowers (#468). The step
                // is accepted on the error of the state, which meets its tolerance, where the collapse guard can still
                // stop a Y that stays noisy, a minimum step size below 10 ms (decided by S. Guillet, 2026-10-26). Every
                // other rejection is the one it was before #468, so a propagation that completed takes the same steps
                if (!accepted && variationalError > 1.0 && stateError <= 1.0 && System.Math.Min(hNew, remaining) == h &&
                    CollapseGuardCoversTheMinimumStep)
                {
                    (accepted, hNew) = _controller.Evaluate(h, stateError);
                }

                if (!accepted)
                {
                    rejections++;
                    if (rejections > MaxRejections)
                        throw new InvalidOperationException(
                            $"RK78 adaptive step failed: {MaxRejections} consecutive rejections at t={t:F6}s. " +
                            $"Error={err:E3}, h={h:E6}s. Consider relaxing tolerances or checking force model." +
                            (stateError <= 1.0
                                ? " The error of the variational equations (IncludeInStepControl) drove the rejections."
                                : string.Empty));

                    h = hNew;
                    continue;
                }

                rejections = 0;

                // Store accepted step
                segment.AddStep(new AcceptedStep(t, h, pos, vel, posNew, velNew, _stepper.StartAcceleration,
                    _stepper.EndAcceleration));
                if (variational != null)
                {
                    if (!_variationalInStepControl)
                    {
                        AdvanceVariational(Direction * h);
                    }

                    CommitVariational(variational);
                }

                // The token of the run, at each accepted step, never between rejections (R28 of #668, C1 of lot L4)
                AcceptedSeconds = t + h;
                Cancellation.ThrowIfCancellationRequested();

                t += h;
                pos = posNew;
                vel = velNew;
                if (switching)
                {
                    (_switchStart, _switchEnd) = (_switchEnd, _switchStart);
                }

                if (_variationalInStepControl && ++collapseSteps == CollapseStepCount)
                {
                    if (t - collapseStart < CollapseFlightTime)
                    {
                        throw new InvalidOperationException(CollapseMessage(t - collapseStart, t, h,
                            variationalError, stateError));
                    }

                    collapseSteps = 0;
                    collapseStart = t;
                }

                // Check event detectors
                if (eventDetectors != null && eventDetectors.Count > 0)
                {
                    var endEpoch = TimeArgument.EpochAt(baseEpoch, t);
                    gates?.AfterStep(segment.Steps[^1], baseEpoch, endEpoch, prevG, this);
                    UpdateEvalState(pos, vel, endEpoch);
                    int count = CrossingsInStep(eventDetectors, EvalState, prevG, currG, gates, crossed);

                    if (count > 0)
                    {
                        _currentH = hNew;
                        return new IntegrationResult(segment,
                            LocateEarliestEvent(segment, eventDetectors, crossed, count, prevG, currG, gates));
                    }

                    (prevG, currG) = (currG, prevG);
                }

                // Continue with new step size; after a cut at a contact, at least the rest of the step attempted before it
                // (#445): the controller's proposal from a cut of a few milliseconds would grow back from there
                if (!double.IsNaN(attemptedEnd))
                {
                    hNew = System.Math.Min(System.Math.Max(hNew, attemptedEnd - t), _controller.MaxStepSize);
                    attemptedEnd = double.NaN;
                }

                double newRemaining = durationSeconds - t;
                h = System.Math.Min(hNew, newRemaining);
                _currentH = hNew;
            }
            else
            {
                // Fixed step — always accepted
                segment.AddStep(new AcceptedStep(t, h, pos, vel, posNew, velNew, _stepper.StartAcceleration,
                    _stepper.EndAcceleration));
                if (variational != null)
                {
                    AdvanceVariational(Direction * h);
                    CommitVariational(variational);
                }

                // The token of the run, at each accepted step (R28 of #668)
                AcceptedSeconds = t + h;
                Cancellation.ThrowIfCancellationRequested();

                t += h;
                pos = posNew;
                vel = velNew;

                // Check event detectors
                if (eventDetectors != null && eventDetectors.Count > 0)
                {
                    var endEpoch = TimeArgument.EpochAt(baseEpoch, t);
                    gates?.AfterStep(segment.Steps[^1], baseEpoch, endEpoch, prevG, this);
                    UpdateEvalState(pos, vel, endEpoch);
                    int count = CrossingsInStep(eventDetectors, EvalState, prevG, currG, gates, crossed);

                    if (count > 0)
                    {
                        return new IntegrationResult(segment,
                            LocateEarliestEvent(segment, eventDetectors, crossed, count, prevG, currG, gates));
                    }

                    (prevG, currG) = (currG, prevG);
                }
            }
        }

        // A segment of no duration (the state after an impulse at the end of the propagation, #575), or shorter than the
        // landing tolerance: one step of zero length, which holds the state
        if (segment.Steps.Count == 0)
        {
            var (posZero, velZero, _) = ComputeRK78Step(pos, vel, baseEpoch, 0.0, 0.0);
            segment.AddStep(new AcceptedStep(0.0, 0.0, pos, vel, posZero, velZero, _stepper.StartAcceleration,
                _stepper.EndAcceleration));
            if (variational != null)
            {
                AdvanceVariational(0.0);
                CommitVariational(variational);
            }
        }

        return new IntegrationResult(segment, null);
    }

    // The switching functions of the forces at the start of a segment, into _switchStart; false when no force has one
    private bool StartSwitchingFunctions(in Vector3 position, in Time baseEpoch)
    {
        int count = 0;
        var forces = ForceList;
        for (int i = 0; i < forces.Count; i++)
        {
            count += forces[i].SwitchingFunctionCount;
        }

        if (count == 0)
            return false;

        if (_switchStart == null || _switchStart.Length != count)
        {
            _switchStart = new double[count];
            _switchEnd = new double[count];
            _switchForce = new int[count];
            _switchIndex = new int[count];
        }

        int function = 0;
        for (int i = 0; i < forces.Count; i++)
        {
            for (int j = 0; j < forces[i].SwitchingFunctionCount; j++)
            {
                _switchForce[function] = i;
                _switchIndex[function] = j;
                function++;
            }
        }

        _switchState = new StateVector(position, Vector3.Zero, Observer, baseEpoch, ReferenceFrame);
        EvaluateSwitchingFunctions(position, baseEpoch, _switchStart);
        return true;
    }

    // The switching functions of every force at a position and an epoch
    private void EvaluateSwitchingFunctions(in Vector3 position, in Time epoch, double[] values)
    {
        UpdateStateVector(_switchState, position, Vector3.Zero, epoch);
        var forces = ForceList;
        int offset = 0;
        for (int i = 0; i < forces.Count; i++)
        {
            int count = forces[i].SwitchingFunctionCount;
            if (count == 0)
                continue;

            forces[i].EvaluateSwitchingFunctions(_switchState, values.AsSpan(offset, count));
            offset += count;
        }
    }

    /// <summary>
    /// Whether the step of <paramref name="h"/> s computed from t crosses a zero of a switching function, and then the
    /// step to the earliest one (#445): the zero of each function that changes sign between the start and the end of the
    /// step, by bisection on the cubic Hermite of the step (no force evaluation). A zero within
    /// <see cref="ContactMarginSeconds"/> of the start (or nearer than the minimum step size) is the contact the step
    /// starts from and is skipped, and a zero within the margin of the end does not cut the step.
    /// <see cref="_switchEnd"/> holds the values at the end of the step. Each probe of a bisection reads the function it
    /// bisects alone (<see cref="ForceBase.EvaluateSwitchingFunction"/>), the value the evaluation of every function gives
    /// there (#956).
    /// </summary>
    private bool CutAtContact(in Vector3 pos0, in Vector3 vel0, in Vector3 pos1, in Vector3 vel1, in Time baseEpoch,
        double t, double h, out double hContact)
    {
        hContact = h;
        EvaluateSwitchingFunctions(pos1, TimeArgument.EpochAt(baseEpoch, Direction * (t + h)), _switchEnd);
        var forces = ForceList;
        double earliest = double.PositiveInfinity;
        for (int i = 0; i < _switchEnd.Length; i++)
        {
            bool startSide = _switchStart[i] > 0.0;
            if (startSide == _switchEnd[i] > 0.0)
                continue;

            // Bisection on the Hermite of the step: lo keeps the side of the start
            var force = forces[_switchForce[i]];
            int index = _switchIndex[i];
            double lo = 0.0;
            double hi = h;
            while (hi - lo > ContactRootTolerance)
            {
                double mid = 0.5 * (lo + hi);
                double theta = mid / h;
                var position = HermitePosition(pos0, vel0, pos1, vel1, Direction * h, theta);
                UpdateStateVector(_switchState, position, Vector3.Zero, TimeArgument.EpochAt(baseEpoch, Direction * (t + mid)));
                if (force.EvaluateSwitchingFunction(_switchState, index) > 0.0 == startSide)
                    lo = mid;
                else
                    hi = mid;
            }

            // A zero within the margin of the start is the contact the step starts from
            if (hi >= System.Math.Max(ContactMarginSeconds, _controller.MinStepSize))
                earliest = System.Math.Min(earliest, hi);
        }

        if (double.IsPositiveInfinity(earliest) || h - earliest < ContactMarginSeconds)
            return false;

        hContact = earliest;
        return true;
    }

    // The position of the cubic Hermite of a step at θ in [0, 1], as PropagationSegment.HermiteInterpolate
    private static Vector3 HermitePosition(in Vector3 pos0, in Vector3 vel0, in Vector3 pos1, in Vector3 vel1, double h,
        double theta)
    {
        double t2 = theta * theta;
        double t3 = t2 * theta;
        return pos0 * (2.0 * t3 - 3.0 * t2 + 1.0) + vel0 * ((t3 - 2.0 * t2 + theta) * h)
               + pos1 * (-2.0 * t3 + 3.0 * t2) + vel1 * ((t3 - t2) * h);
    }

    // The message of the guard against a collapse of the step held by the variational equations (#420)
    private static string CollapseMessage(double flightTime, double t, double h, double variationalError,
        double stateError)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        return "RK7(8) with the variational equations in the step control (IncludeInStepControl): " +
               CollapseStepCount.ToString(culture) + " consecutive steps over " + flightTime.ToString("F3", culture) +
               " s of flight at t = " + t.ToString("F3", culture) + " s (mean step " +
               (flightTime / CollapseStepCount).ToString("E2", culture) + " s, last " + h.ToString("E2", culture) +
               " s, error of Y " + variationalError.ToString("E2", culture) + ", of the state " +
               stateError.ToString("E2", culture) + "). " + (variationalError > stateError
                   ? "The error of Φ and Ψ keeps the step small: a partial derivative of a force is not smooth enough " +
                     "at this tolerance (finite differences, a shadow boundary or a discontinuity of the force model). " +
                     "Relax the tolerance, or set IncludeInStepControl to false."
                   : "The error of the state keeps the step small, not that of Φ and Ψ: a force is not smooth enough " +
                     "at this tolerance (a discontinuity of the force model or noise in it). Relax the tolerance.");
    }

    // The variational data of the segment, when BeginVariationalSegment prepared it; Y and Q restart at [I | 0] and 0
    private VariationalSegmentData StartVariationalSegment(PropagationSegment segment, int estimatedSteps,
        in Vector3 startPosition, in Vector3 startVelocity)
    {
        if (!_variationalSegmentPending)
            return null;

        _variationalSegmentPending = false;
        var data = new VariationalSegmentData(_variational.YLength, _variational.HasProcessNoise, estimatedSteps,
            _variationalEntryY, _variationalEntryQ, _variationalEntryManeuver, _variational.StageJacobianLength);
        segment.Variational = data;
        _variational.SetIdentity(_variationalY0);
        Array.Clear(_variationalQ0);
        if (_variationalInStepControl)
        {
            _variational.ColumnScales(startPosition, startVelocity, _variationalContext, _variationalScales);
        }

        return data;
    }

    // Y and Q at the end of the step just computed, from the stage states of that step
    private void AdvanceVariational(double h)
    {
        _variational.Step(_stepper.StageStates, ForceList, _variationalContext, h, _variationalY0, _variationalQ0,
            _variationalY1, _variationalQ1);
    }

    // The step is accepted: store its end values, which become the start values of the next step, and the stage
    // Jacobians of the step, from which a read extends it (#970, D2)
    private void CommitVariational(VariationalSegmentData data)
    {
        _variational.CopyStageJacobians(_variationalJacobians);
        data.Append(_variationalY1, _variationalQ1, _variationalJacobians);
        (_variationalY0, _variationalY1) = (_variationalY1, _variationalY0);
        (_variationalQ0, _variationalQ1) = (_variationalQ1, _variationalQ0);
    }

    /// <summary>
    /// The time of the event of <paramref name="detector"/> detected in the last accepted step of
    /// <paramref name="segment"/>, in seconds of the time argument from its base.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every state comes from a shortened RK7(8) step from the start of the last accepted step, so the event is located
    /// on the integrated trajectory, and the propagation restarts from a state at the accuracy of the integrator (#363).
    /// The step is the one <see cref="PropagationDynamics"/> computes for the variational values at the event, so both
    /// are the same doubles.
    /// </para>
    /// <para>
    /// In the step that holds the gate of the detector (#569, <see cref="EventGates"/>), the bisection runs over
    /// [gate, step end] on the g-function whatever the epoch, from its value at the gate, and the event is never before the
    /// gate; a g-value exactly zero at the gate is the event there. The event is labelled at the first tick that does not
    /// compare before the gate, also for a UTC gate whose TDB label compares before it.
    /// </para>
    /// <para>
    /// A g-value exactly zero at the step end is the root there, with no bisection (#580).
    /// </para>
    /// <para>
    /// The event time is then moved to the epoch the propagator restarts from, which <see cref="Time"/> holds to
    /// 100 ns, so that the state, the epoch of the next segment and the variational values refer to the same instant.
    /// </para>
    /// </remarks>
    private double EventTime(PropagationSegment segment, IEventDetector detector, int detectorIndex, double gStart,
        double gEnd, EventGates gates)
    {
        var step = segment.Steps[^1];
        double stepEnd = step.CumulativeTime + step.StepSizeSeconds;
        var baseEpoch = segment.BaseEpoch;

        // An event whose date is known is at that date, not at the root of a g-function that is zero over the ticks around it;
        // never before the start of the search, nor more than a tick after the step, whose end can be labelled a tick before
        // the date (#1081)
        if (detector is IGatedEventDetector { Date: { } date } dated)
        {
            double searchStart = gates != null && gates.OpenedInLastStep(detectorIndex, out double openedT, out _)
                ? openedT
                : step.CumulativeTime;
            double dateT = TimeArgument.OnEpochGrid(baseEpoch, date.ToTdb(), searchStart, stepEnd + PropagationSolution.EpochTick);
            return NotBeforeGate(baseEpoch, dateT, stepEnd, dated.Gate);
        }

        double eventT;
        if (gates != null && gates.OpenedInLastStep(detectorIndex, out double gateT, out bool zeroAtGate))
        {
            var gated = (IGatedEventDetector)detector;
            eventT = zeroAtGate
                ? gateT
                : gEnd == 0.0
                    ? stepEnd
                    : System.Math.Max(FindRootInsideStep(step, baseEpoch, gateT, stepEnd, gated.EvaluateOpen, gStart, gEnd), gateT);
            return NotBeforeGate(baseEpoch, OnEpochGrid(baseEpoch, eventT, step.CumulativeTime, stepEnd), stepEnd,
                gated.Gate);
        }

        // A zero at the step end is the root there (#580)
        eventT = gEnd == 0.0
            ? stepEnd
            : FindRootInsideStep(step, baseEpoch, step.CumulativeTime, stepEnd, detector.Evaluate, gStart, gEnd);
        return OnEpochGrid(baseEpoch, eventT, step.CumulativeTime, stepEnd);
    }

    /// <summary>
    /// The earliest of the events detected in the last accepted step of <paramref name="segment"/> (#578): each located
    /// as <see cref="EventTime"/> does, the earliest event time kept, ties in list order; and the state at it.
    /// </summary>
    private IntegrationEvent LocateEarliestEvent(PropagationSegment segment, IReadOnlyList<IEventDetector> detectors,
        int[] crossed, int count, double[] prevG, double[] currG, EventGates gates)
    {
        int index = crossed[0];
        double eventT = EventTime(segment, detectors[index], index, prevG[index], currG[index], gates);
        for (int k = 1; k < count; k++)
        {
            int candidate = crossed[k];
            double t = EventTime(segment, detectors[candidate], candidate, prevG[candidate], currG[candidate], gates);
            if (t < eventT)
            {
                eventT = t;
                index = candidate;
            }
        }

        RecordEvent(detectors[index], currG[index]);
        var (eventPos, eventVel) = StateInsideStep(segment.Steps[^1], segment.BaseEpoch, eventT);
        return new IntegrationEvent(index, eventT, eventPos, eventVel);
    }

    // The root of g between tStart and tEnd inside the accepted step, by bisection on the states of shortened steps
    private double FindRootInsideStep(AcceptedStep step, Time baseEpoch, double tStart, double tEnd,
        Func<StateVector, double> g, double gStart, double gEnd)
    {
        return BisectionEventFinder.FindRoot(tStart, tEnd, t => g(StateInsideAcceptedStep(step, baseEpoch, t)), gStart,
            gEnd);
    }

    // The time of the epoch the propagator restarts from, which Time holds to 100 ns
    private double OnEpochGrid(in Time baseEpoch, double t, double tStart, double tEnd) =>
        TimeArgument.OnEpochGrid(baseEpoch, TimeArgument.EpochAt(baseEpoch, t), tStart, tEnd);

    // The first tick from t on whose epoch does not compare before the gate: a UTC gate whose TDB label compares before it
    // (about 1 in 200 000) leaves a root at the gate's instant labelled one tick before it. The end of the step, where the
    // gate opened, does not compare before it
    private double NotBeforeGate(in Time baseEpoch, double t, double tEnd, in Time gate)
    {
        const int maxTicks = 4;
        for (int i = 0; i < maxTicks && t < tEnd; i++)
        {
            var epoch = TimeArgument.EpochAt(baseEpoch, t);
            if (!(epoch < gate)) break;
            t = TimeArgument.OnEpochGrid(baseEpoch, epoch + TimeSpan.FromTicks(1), t, tEnd);
        }

        return t;
    }

    /// <inheritdoc />
    /// <remarks>A shortened RK7(8) step from the start of the step, the state <see cref="EventTime"/> and
    /// <see cref="LocateEarliestEvent"/> evaluate, at the accuracy of the integrator (#363): 12 force evaluations, its
    /// first stage the stored acceleration at the start of the step (#956).</remarks>
    internal override StateVector StateInsideAcceptedStep(in AcceptedStep step, in Time baseEpoch, double t)
    {
        var (position, velocity) = StateInsideStep(step, baseEpoch, t);
        return StateAt(position, velocity, TimeArgument.EpochAt(baseEpoch, t));
    }

    // The state at t, in seconds from the segment base epoch, by a shortened step from the start of the accepted step,
    // whose first stage is the acceleration the step stored (#956)
    private (Vector3 Position, Vector3 Velocity) StateInsideStep(in AcceptedStep step, in Time baseEpoch, double t)
    {
        _stepper.StepFromStartAcceleration(step.StartPosition, step.StartVelocity, step.StartAcceleration, baseEpoch,
            step.CumulativeTime, t - step.CumulativeTime, out var position, out var velocity, out _, out _);
        return (position, velocity);
    }

    /// <summary>
    /// A time t, in seconds from <paramref name="baseEpoch"/> and within [<paramref name="tStart"/>,
    /// <paramref name="tEnd"/>], that <see cref="Time.AddSeconds"/> carries to <paramref name="epoch"/> from
    /// <paramref name="baseEpoch"/>, as the propagator does with the event time; the time of
    /// <paramref name="epoch"/> clamped to the interval when there is none.
    /// </summary>
    /// <remarks>The TDB time argument; the integrator calls <see cref="PropagationTimeArgument.OnEpochGrid"/> of its
    /// own time argument (#501).</remarks>
    internal static double OnEpochGrid(in Time baseEpoch, in Time epoch, double tStart, double tEnd) =>
        PropagationTimeArgument.Tdb.OnEpochGrid(baseEpoch, epoch, tStart, tEnd);

    /// <inheritdoc />
    internal override PropagationTimeArgument TimeArgument
    {
        get => base.TimeArgument;
        set
        {
            base.TimeArgument = value;
            _stepper.TimeArgument = value;
        }
    }

    /// <summary>
    /// Compute one RK7(8) step from state (pos0, vel0) at time baseEpoch + tOffset,
    /// advancing by step size h seconds.
    /// </summary>
    /// <returns>(posNew, velNew, normalizedError) where the step is accepted when error &lt;= 1.0.</returns>
    internal (Vector3 posNew, Vector3 velNew, double err) ComputeRK78Step(
        in Vector3 pos0, in Vector3 vel0, in Time baseEpoch, double tOffset, double h)
    {
        _stepper.Step(pos0, vel0, baseEpoch, tOffset, h, out var posNew, out var velNew, out var errPos,
            out var errVel);

        // The error of an adaptive step: relative to the dominant body where a third body dominates (#904), the
        // per-component norm otherwise, bit for bit main's; a fixed step or a step of zero length controls nothing
        double err = ComputeErrorNorm(pos0, posNew, vel0, velNew, errPos, errVel);
        if (AdaptiveMode && h != 0.0)
        {
            var dominant = DominantBodyOfTheRun;
            if (dominant != null)
            {
                var start = TimeArgument.EpochAt(baseEpoch, tOffset);
                int index = dominant.Find(pos0, start);
                if (index >= 0)
                {
                    var (d0, w0) = dominant.StateOf(index, start);
                    var (d1, w1) = dominant.StateOf(index, TimeArgument.EpochAt(baseEpoch, tOffset + h));
                    err = MagnitudeErrorNorm(pos0 - d0, posNew - d1, vel0 - w0, velNew - w1, errPos, errVel,
                        AbsoluteTolerance, RelativeTolerance);
                }
            }
        }

        StepAttemptObserver?.Invoke(baseEpoch, tOffset, h, err);
        return (posNew, velNew, err);
    }

    /// <summary>
    /// Called with every step the integrator computes, accepted, rejected or cut at a contact (#445): the base epoch of
    /// its segment, its start in seconds from it, its size and its error norm. Null by default; a test reads the step
    /// sequence of a run through it, which it does not change.
    /// </summary>
    internal Action<Time, double, double, double> StepAttemptObserver { get; set; }

    // The dominant bodies of the forces, read once per Initialize: the propagator gives the forces their ephemeris cache
    // after the integrator is built
    private DominantBody DominantBodyOfTheRun
    {
        get
        {
            if (!_dominantBodyRead)
            {
                _dominantBody = DominantBody.FromForces(ForceList);
                _dominantBodyRead = true;
            }

            return _dominantBody;
        }
    }

    /// <summary>
    /// The error of a step of a state relative to the body that dominates it (#904, decided by S. Guillet, 2026-12-05):
    /// the Euclidean error of the position against atol + rtol max(|r0|, |r1|), and that of the velocity against
    /// atol + rtol max(|v0|, |v1|), the larger of the two; r and v relative to that body.
    /// </summary>
    /// <remarks>
    /// Where a third body dominates, the per-component norm measures a component of the state that sits near zero (the
    /// z velocity of an equatorial orbit about a planet in SSB mode) against atol alone, while its error estimate carries
    /// the rounding of the coordinates far from that body: the step then held a floor (1 686 steps for an hour of an
    /// equatorial LEO at 1e-11 near a solstice, 31 with this norm). The magnitudes give the state the tolerance it has
    /// about the body it orbits.
    /// </remarks>
    internal static double MagnitudeErrorNorm(in Vector3 pos0, in Vector3 posNew, in Vector3 vel0, in Vector3 velNew,
        in Vector3 errPos, in Vector3 errVel, double absoluteTolerance, double relativeTolerance)
    {
        double position = errPos.Magnitude() /
                          (absoluteTolerance + relativeTolerance * System.Math.Max(pos0.Magnitude(), posNew.Magnitude()));
        double velocity = errVel.Magnitude() /
                          (absoluteTolerance + relativeTolerance * System.Math.Max(vel0.Magnitude(), velNew.Magnitude()));
        return System.Math.Max(position, velocity);
    }

    /// <summary>
    /// Compute the normalized error using a mixed absolute/relative tolerance per component, wherever the central body
    /// dominates the state (#904; <see cref="MagnitudeErrorNorm"/> otherwise).
    /// Position and velocity components are scaled independently.
    /// Uses infinity norm (max over all 6 components) — step accepted when result &lt;= 1.0.
    /// Reference: Hairer, Norsett, Wanner §II.4: sc_i = Atol + max(|y0i|, |y1i|) Rtol is Eq. (4.10), and the maximum
    /// norm is the alternative given after the root-mean-square norm of Eq. (4.11); confirmed by S. Guillet (2026-10-12).
    /// </summary>
    private double ComputeErrorNorm(
        in Vector3 pos0, in Vector3 posNew,
        in Vector3 vel0, in Vector3 velNew,
        in Vector3 errPos, in Vector3 errVel)
    {
        double maxErr = 0.0;

        // Position components
        maxErr = System.Math.Max(maxErr, ComponentError(pos0.X, posNew.X, errPos.X));
        maxErr = System.Math.Max(maxErr, ComponentError(pos0.Y, posNew.Y, errPos.Y));
        maxErr = System.Math.Max(maxErr, ComponentError(pos0.Z, posNew.Z, errPos.Z));

        // Velocity components
        maxErr = System.Math.Max(maxErr, ComponentError(vel0.X, velNew.X, errVel.X));
        maxErr = System.Math.Max(maxErr, ComponentError(vel0.Y, velNew.Y, errVel.Y));
        maxErr = System.Math.Max(maxErr, ComponentError(vel0.Z, velNew.Z, errVel.Z));

        return maxErr;
    }

    /// <summary>
    /// Compute the scaled error for a single component.
    /// sc = absTol + relTol * max(|y0|, |y1|)
    /// err = |errComponent| / sc
    /// </summary>
    private double ComponentError(double y0, double y1, double errComponent)
    {
        return ScaledComponentError(y0, y1, errComponent, AbsoluteTolerance, RelativeTolerance);
    }

    /// <summary>
    /// The scaled error of one component with given tolerances: |err| / (absTol + relTol * max(|y0|, |y1|)). Shared with
    /// the error of the variational equations, when it takes part in the step-size control.
    /// </summary>
    internal static double ScaledComponentError(double y0, double y1, double errComponent, double absoluteTolerance,
        double relativeTolerance)
    {
        double sc = absoluteTolerance + relativeTolerance * System.Math.Max(System.Math.Abs(y0), System.Math.Abs(y1));
        return System.Math.Abs(errComponent) / sc;
    }
}
