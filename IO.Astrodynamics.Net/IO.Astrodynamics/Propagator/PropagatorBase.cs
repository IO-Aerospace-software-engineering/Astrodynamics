// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Events;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.TimeSystem;
using Quaternion = IO.Astrodynamics.Math.Quaternion;
using Vector3 = IO.Astrodynamics.Math.Vector3;
using Matrix = IO.Astrodynamics.Math.Matrix;

namespace IO.Astrodynamics.Propagator;

public abstract class PropagatorBase : IPropagator
{
    protected readonly CelestialItem OriginalObserver;

    // The initial orbital parameters the propagator was built from, by reference (#783, decision 37 of #668): a run
    // refuses a spacecraft that holds another
    private readonly OrbitalParameters.OrbitalParameters _initialOrbit;

    public Window Window { get; }
    public Spacecraft Spacecraft { get; }
    public IIntegrator Integrator { get; }
    public TimeSpan DeltaT { get; }

    /// <summary>
    /// The initial state of the propagation, about its central body in its inertial frame at the start of the window. A
    /// subclass sets it in its constructor, before <see cref="Propagate"/>: the base initializes the integrator with it at
    /// the start of every run (#782, decision 23 of lot L4 of #668).
    /// </summary>
    protected StateVector InitialState { get; set; }

    // The attitude timeline of the propagation (#539): the activations of its maneuver chain, sampled on the solution once
    // the integration is done
    private AttitudeTimeline _timeline;

    // The length of the propagation, in seconds of the time argument from the start of the window: an activation after it
    // is not executed (#539)
    private double _propagationDuration;

    // The impulses of the last propagation, in epoch order, their states on either side for the arcs of the stored states
    private readonly List<ImpulseBoundary> _impulses = new();

    // The records of the maneuvers the current run executed, in execution order, a list of each run's own that its solution
    // keeps (decision 57 of #668)
    private List<ExecutedManeuver> _executed = new();

    // The attitudes the run scheduled, in the order of their activations, with what they changed: the attitudes a run that
    // ends without a solution did not reach are withdrawn from them (#794, step 3 of #850)
    private readonly List<ScheduledAttitude> _scheduledAttitudes = new();

    /// <summary>
    /// The holder of the run guard of the spacecraft when a scenario or a batch took it for this propagator's run (O3 of
    /// step 3 of #850: they take the guards of all their spacecraft at their start); null, the run takes it itself.
    /// </summary>
    internal object HeldRun { get; init; }

    // The point the run reached, in seconds of the time argument from the start of the window: the base of the segment in
    // progress and whether a segment is in progress, or the end of the last segment (its event, or the end of the
    // propagation once the segment loop has ended) (#794)
    private double _reachedTau;
    private double _segmentBaseTau;
    private bool _inSegment;

    // An attitude the run scheduled: its activation in seconds of the time argument, its windows and the gate of the next
    // maneuver before the run scheduled it
    private readonly record struct ScheduledAttitude(Attitude Attitude, double ActivationTau, Window? ThrustWindow,
        Window? ManeuverWindow, Maneuver.Maneuver Next, Time? NextGate);

    // The maneuver detectors the current run built, a list of each run's own, disarmed when the run ends, completed,
    // stopped or thrown (decision 95 of #668, #802)
    private List<ManeuverEventDetector> _runDetectors = new();

    /// <summary>
    /// The impulses of the propagation, in epoch order, each with the state of the integrator at its event before the
    /// maneuver executes and the state the maneuver gives, in the frame of the propagation, with their covariance in
    /// covariance mode (#540). For <see cref="StorePropagatedStates"/>.
    /// </summary>
    private protected IReadOnlyList<ImpulseBoundary> Impulses => _impulses;

    /// <summary>The solution of the propagation, during <see cref="StorePropagatedStates"/> only; null otherwise.</summary>
    private protected PropagationSolution CurrentSolution { get; private set; }

    // Options of the variational equations, null when they are off (internal until the public API of step 8)
    private VariationalOptions _variationalOptions;

    // The propagated covariance, null when it is off
    private CovarianceModel _covarianceModel;

    // The public options of the variational equations, null when they are off or enabled through the internal options
    private CovariancePropagationOptions _covariancePropagation;

    /// <summary>
    /// The resolved settings of a propagator built from <see cref="PropagationOptions"/>, reported by
    /// <see cref="PropagationSolution.Options"/>; null for the other constructors.
    /// </summary>
    private protected PropagationOptions ResolvedOptions { get; set; }

    /// <summary>
    /// Why the covariance is not propagated, for the message of <see cref="PropagationSolution.GetCovariance"/>; null when
    /// it is, or on a path that does not say (R06 of #668).
    /// </summary>
    private protected string CovarianceAbsence { get; set; }

    /// <summary>
    /// The lock of the forces of this propagator (#782, decision 25 of lot L4 of #668, decided by S. Guillet,
    /// 2026-11-22): one per instance, kept across its runs, held by each run for the whole run (decision 28) and taken by
    /// the evaluations of the solutions of all its runs (the dynamics of an RK7(8) solution, the force model of an RK7(8)
    /// or Velocity-Verlet one), so they serialize; the lock of another propagation whose forces this one shares (an avoidance option, a perturbed
    /// propagation of the non-linearity index), set by its constructor. Before 11.0.0 each run took a new lock.
    /// </summary>
    private protected object DynamicsSyncRoot { get; set; } = new();

    // The propagator each integrator was given to (#782, decision 24 of lot L4 of #668): an integrator belongs to one
    // propagator. Held weakly by the integrator, as the propagator holds it
    private static readonly ConditionalWeakTable<IIntegrator, PropagatorBase> IntegratorOwners = new();

    /// <summary>
    /// The time argument of the propagation (#501): TT about the Earth and TDB about any other central body for a
    /// <see cref="CentralBodyPropagator"/>, TDB for a propagator derived from this class by a user. Every epoch it
    /// produces is a TDB label.
    /// </summary>
    internal PropagationTimeArgument TimeArgument { get; }

    // The length of the window in seconds of the time argument, between its ends as the caller tagged them
    private readonly double _windowLength;

    /// <summary>
    /// The span a propagation integrates (#626): its output count, its length in seconds of the time argument and the TDB
    /// label of its end, the end of the window since 11.0.0 (choice 6 of #668; before, up to half an output step past it
    /// when the step rounded the window up), and whether its last output is labelled with the end of the window (a grid
    /// that does not reach the window end exactly, #741 and choice 6, or, in TT, one that misses its end by the drift
    /// between TT and the labels).
    /// </summary>
    internal readonly record struct PropagationSpan(uint OutputCount, double Duration, Time End, bool EndsAtWindowEnd)
    {
        /// <summary>
        /// The window of the caches of the forces: from the start of <paramref name="tdbWindow"/> to the later of its end
        /// and the end of the span, so that they hold every epoch the propagation reads (#626: they ended with the window,
        /// and past it the orientation of the central body was held at its last grid point and the bodies
        /// extrapolated).
        /// </summary>
        internal Window CacheWindow(in Window tdbWindow) =>
            new(tdbWindow.StartDate, End > tdbWindow.EndDate ? End : tdbWindow.EndDate);
    }

    /// <summary>
    /// The span of a propagation over <paramref name="tdbWindow"/>, of <paramref name="windowLength"/> seconds of
    /// <paramref name="timeArgument"/>, with an output every <paramref name="deltaT"/>: start + i·ΔT inside the window,
    /// then the window end, in place of the last grid point when that lies within ΔT/10 of the end (the rule of #598 and
    /// #540, so that no two outputs are near-coincident), the propagation running to the window end. A grid that ends
    /// before the window gained its end in #741 (decided by S. Guillet, 2026-11-18); a grid that rounds the window up,
    /// round(L/ΔT)·ΔT past it, ends at the window end since 11.0.0 too (R11 of #668, structuring choice 6, decided by
    /// S. Guillet, 2026-11-19: before, the propagation ran to that last output, up to ΔT/2 past the window, #626), the
    /// rule of <see cref="TlePropagator"/>. In both cases the outputs are the floor(L/ΔT) + 1 grid
    /// points inside the window, plus the window end unless it replaces the last of them, a grid point within ΔT/10 of it. Against a grid that rounds the window up, the last output moves in RK7(8), every other
    /// output bit for bit; in Velocity-Verlet, or an integrator without dynamics, the outputs inside the last integration
    /// step move too when the step does not divide ΔT (67 m at one output, step 100 s, about the Earth; decision 8 of lot
    /// L4 of #668). In TT, a grid that
    /// misses the end of the window by the drift between TT and the labels ends at the window, its last output labelled
    /// with the end of the window.
    /// </summary>
    internal static PropagationSpan SpanOf(PropagationTimeArgument timeArgument, double windowLength,
        in Window tdbWindow, TimeSpan deltaT)
    {
        double step = deltaT.TotalSeconds;
        uint gridCount = (uint)System.Math.Round(windowLength / step, MidpointRounding.AwayFromZero) + 1;
        double gridDuration = (gridCount - 1) * step;
        if (timeArgument.EndsAtWindowEnd(windowLength, gridDuration))
        {
            return new PropagationSpan(gridCount, windowLength, tdbWindow.EndDate, true);
        }

        if (gridDuration == windowLength)
        {
            return new PropagationSpan(gridCount, gridDuration, timeArgument.EpochAt(tdbWindow.StartDate, gridDuration),
                false);
        }

        if (gridDuration > windowLength)
        {
            // The grid rounds the window up (choice 6 of #668): its last point, at least ΔT/2 past the end of the
            // window, becomes the window end, the points before it, at least ΔT/2 before the end, kept
            return new PropagationSpan(gridCount, windowLength, tdbWindow.EndDate, true);
        }

        // The grid ends before the window (#741): the window end replaces its last point within ΔT/10 of it, never the
        // start, and is added otherwise
        bool replaceLast = gridCount > 1 && (windowLength - gridDuration) * 10.0 < step;
        return new PropagationSpan(replaceLast ? gridCount : gridCount + 1, windowLength, tdbWindow.EndDate, true);
    }

    /// <summary>
    /// The span of a propagation over <paramref name="window"/> as the caller tagged it, before a propagator exists: the
    /// span <see cref="Span"/> of the propagator built from the same inputs.
    /// </summary>
    internal static PropagationSpan SpanOf(PropagationTimeArgument timeArgument, in Window window, TimeSpan deltaT)
    {
        var tdbWindow = new Window(window.StartDate.ToTdb(), window.EndDate.ToTdb());
        return SpanOf(timeArgument, timeArgument.Length(window, tdbWindow), tdbWindow, deltaT);
    }

    /// <summary>The span this propagation integrates (#626).</summary>
    private protected PropagationSpan Span => SpanOf(TimeArgument, _windowLength, Window, DeltaT);

    /// <summary>
    /// A propagator over TDB seconds, with output states every <paramref name="deltaT"/>.
    /// </summary>
    /// <remarks>
    /// The subclass sets <see cref="InitialState"/> in its constructor: <see cref="Propagate"/> initializes
    /// <paramref name="integrator"/> with it at the start of every run, replacing any initialization by the subclass or
    /// the caller (#782, decision 23 of lot L4 of #668, decided by S. Guillet, 2026-11-22). The integrator belongs to this
    /// propagator (decision 24): it is claimed once the checks of the window, the spacecraft and its maneuvers pass, before
    /// anything changes it, and the claim is never released, so a subclass constructor that throws after the base
    /// constructor leaves it claimed, and the caller builds a new one (decision 27).
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="deltaT"/> is not positive.</exception>
    /// <exception cref="ArgumentException">The integrator was already given to a propagator, or to a propagator
    /// constructor that threw after claiming it, naming <c>integrator</c>.</exception>
    protected PropagatorBase(in Window window, Spacecraft spacecraft, IIntegrator integrator, TimeSpan deltaT)
        : this(window, spacecraft, integrator, RequirePositiveStep(deltaT, nameof(deltaT)), PropagationTimeArgument.Tdb)
    {
    }

    /// <summary>
    /// Checks that <paramref name="window"/>, the window of a numerical propagation, has a length (decision 7 of lot L4 of
    /// #668, decided by S. Guillet, 2026-11-22: before 11.0.0 a window of zero length ran, re-armed the spacecraft and threw
    /// <see cref="InvalidOperationException"/> "Solution contains no segments").
    /// </summary>
    /// <exception cref="ArgumentException">The window has zero length, naming <c>window</c>.</exception>
    internal static void RequireWindowLength(in Window window)
    {
        if (window.Length == TimeSpan.Zero)
        {
            throw new ArgumentException(
                $"The window of the propagation, from {window.StartDate} to {window.EndDate}, has zero length: give an end " +
                "after its start.", nameof(window));
        }
    }

    /// <summary>
    /// <paramref name="step"/>, a step of a propagation, when it is positive (#674).
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="paramName">The name of the step as the caller passed it.</param>
    /// <exception cref="ArgumentOutOfRangeException">The step is zero or negative.</exception>
    internal static TimeSpan RequirePositiveStep(TimeSpan step, string paramName)
    {
        if (step <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(paramName, step, "The step of a propagation must be positive.");
        }

        return step;
    }

    /// <summary>
    /// A propagator whose integration variable counts the seconds of <paramref name="timeArgument"/> (#501). The window
    /// keeps the TDB labels of its ends (<see cref="Window"/>, the start of the propagation and the caches); its length is
    /// that of the time argument between the ends as the caller tagged them.
    /// </summary>
    private protected PropagatorBase(in Window window, Spacecraft spacecraft, IIntegrator integrator, TimeSpan deltaT,
        PropagationTimeArgument timeArgument)
    {
        RequireWindowLength(window);
        Spacecraft = spacecraft ?? throw new ArgumentNullException(nameof(spacecraft));
        Integrator = integrator ?? throw new ArgumentNullException(nameof(integrator));
        ValidateInertialFrame(spacecraft);
        ValidateOsculatingInitialOrbit(spacecraft);
        // A cycle in the maneuver chain would never end the walks of the chain: rejected before anything runs (#585)
        var initialChain = Maneuver.Maneuver.Chain(spacecraft.PlanHead);
        var standbyChain = Maneuver.Maneuver.Chain(spacecraft.StandbyManeuver);
        if (TargetOrbitFrameError(spacecraft, initialChain.Concat(standbyChain), PropagationFrame(spacecraft.InitialOrbitalParameters))
            is { } frameError)
        {
            throw new ArgumentException(frameError, nameof(spacecraft));
        }

        // Each maneuver draws on a tank of the spacecraft (#676, #586), checked before anything runs: before the reset of
        // Spacecraft.Propagate, which leaves the previous propagation as it was; and the engine and centre of each are
        // resolved, written by the run only (decisions 61, 63 and 64 of #668)
        spacecraft.CheckManeuverEngines();

        _initialOrbit = spacecraft.InitialOrbitalParameters;
        OriginalObserver = spacecraft.InitialOrbitalParameters.Observer as CelestialItem;
        Window = new Window(window.StartDate.ToTdb(), window.EndDate.ToTdb());
        DeltaT = deltaT;
        TimeArgument = timeArgument ?? throw new ArgumentNullException(nameof(timeArgument));
        _windowLength = TimeArgument.Length(window, Window);

        // The integrator is this propagator's, before anything changes it (#782, decision 24 of lot L4 of #668)
        ClaimIntegrator(integrator);
        if (integrator is Integrator integratorWithForces)
        {
            integratorWithForces.TimeArgument = TimeArgument;
        }
    }

    /// <summary>
    /// Takes <paramref name="integrator"/> for this propagator, atomically: an integrator belongs to one propagator (#782,
    /// decision 24 of lot L4 of #668, decided by S. Guillet, 2026-11-22), which initializes it at construction, at the
    /// start of every run and after each event, and sets its time argument and its variational equations. Before 11.0.0
    /// one integrator could be given to several propagators, the last one built setting its observer, frame, time
    /// argument and variational equations for all. The claim is never released, as
    /// <see cref="Integrators.Integrator.ClaimForForces"/>: a constructor rejected by a later check (the GM of the central
    /// body, the covariance options) leaves the integrator claimed (decision 27 of lot L4 of #668, decided by S. Guillet,
    /// 2026-11-22).
    /// </summary>
    /// <exception cref="ArgumentException">The integrator was already given to a propagator, or to a propagator
    /// constructor that threw after claiming it (decision 29 of lot L4 of #668, decided by S. Guillet, 2026-11-22: the
    /// message names both cases), naming <c>integrator</c>.</exception>
    private void ClaimIntegrator(IIntegrator integrator)
    {
        if (!IntegratorOwners.TryAdd(integrator, this))
        {
            throw new ArgumentException(
                "The integrator was already given to another propagator, or to a propagator constructor that threw after " +
                "claiming it; in both cases the claim is never released, so build a new integrator for this propagator " +
                "(for example new RK78Integrator(...) with its forces).", nameof(integrator));
        }
    }

    /// <summary>
    /// Integrate the variational equations with the state: the state transition matrix, the sensitivity to the force
    /// parameters and the process-noise covariance of <paramref name="options"/>, read afterwards with
    /// <see cref="PropagationSolution.EvaluateVariational"/>.
    /// </summary>
    /// <param name="options">What to integrate.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <remarks>
    /// With <see cref="VariationalOptions.PropagateCovariance"/>, P0 is the covariance of
    /// <see cref="ILocalizable.InitialOrbitalParameters"/> of the spacecraft, as a state vector, which must be given at the start of the
    /// window: the propagator does not carry a covariance from another epoch. It is in the frame of the propagation,
    /// which is that of the initial orbital parameters, and relative to their observer; moving the origin to the central
    /// body is a translation by a known ephemeris, of Jacobian I, which leaves P0 unchanged.
    /// </remarks>
    /// <exception cref="NotSupportedException">The integrator is not an <see cref="RK78Integrator"/>.</exception>
    /// <exception cref="ArgumentException">The options name consider parameters without the covariance, or a consider
    /// parameter without its column of Ψ.</exception>
    /// <exception cref="InvalidOperationException">The covariance is asked for, and the initial orbital parameters carry
    /// none, or carry it at another epoch than the start of the window, or carry one that is not symmetric and positive
    /// semi-definite.</exception>
    internal void EnableVariationalEquations(VariationalOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var rk78 = RequireRK78();

        if (options.GeopotentialPartialsDegree < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(options),
                "The degree of the geopotential partials must be at least 2, not " +
                $"{options.GeopotentialPartialsDegree}.");
        }

        var covarianceModel = CreateCovarianceModel(options);

        var gravities = rk78.ForceList.OfType<GravitationalAcceleration>().ToArray();
        foreach (var gravity in gravities)
        {
            gravity.ValidatePartialsDegree(options.GeopotentialPartialsDegree);
        }

        foreach (var gravity in gravities)
        {
            gravity.PartialsDegree = options.GeopotentialPartialsDegree;
        }

        rk78.EnableVariationalEquations(options);
        _variationalOptions = options;
        _covarianceModel = covarianceModel;
        _covariancePropagation = null;
    }

    /// <summary>
    /// Propagate the state transition matrix, and the covariance in
    /// <see cref="CovariancePropagationMode.Covariance"/>, with the state: the public activation of the variational
    /// equations (D2). Null and <see cref="CovariancePropagationOptions.None"/> leave them off. Called once the forces of
    /// the integrator are final, since the columns of Ψ
    /// follow them.
    /// </summary>
    /// <param name="options">The options, or null for none.</param>
    /// <exception cref="NotSupportedException">The integrator is not an <see cref="RK78Integrator"/>.</exception>
    /// <exception cref="ArgumentException">Process noise or consider parameters without the covariance, or a consider
    /// parameter without its force.</exception>
    /// <exception cref="InvalidOperationException">The covariance is asked for, and the initial orbital parameters carry
    /// none, carry it at another epoch than the start of the window, or carry one that is not symmetric and positive
    /// semi-definite.</exception>
    internal void EnableCovariancePropagation(CovariancePropagationOptions options)
    {
        if (options is not { IsActive: true })
        {
            return;
        }

        var rk78 = RequireRK78();
        EnableVariationalEquations(options.ToVariationalOptions(rk78.ForceList));
        _covariancePropagation = options;
    }

    /// <summary>
    /// The initial covariance of the state and the consider parameters, C0 = cov(δx0, δp), 6 × the number of consider
    /// parameters, row-major (<see cref="CovarianceModel.SetInitialCrossCovariance"/>): for a propagation from a state
    /// already propagated with the same consider parameters (step 10, E4). Call it after the activation of the
    /// covariance, before <see cref="Propagate"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The covariance is not propagated.</exception>
    internal void SetInitialCrossCovariance(ReadOnlySpan<double> cross)
    {
        if (_covarianceModel == null)
            throw new InvalidOperationException("The covariance is not propagated: there is no consider covariance to set.");

        _covarianceModel.SetInitialCrossCovariance(cross);
    }

    private RK78Integrator RequireRK78()
    {
        if (Integrator is not RK78Integrator rk78)
        {
            throw new NotSupportedException(
                "The state transition matrix is integrated by the RK7(8) integrator (RK78Integrator) only; this " +
                $"propagator uses {Integrator.GetType().Name}.");
        }

        return rk78;
    }

    // The covariance model of the options, after the checks of P0; null without the covariance
    private CovarianceModel CreateCovarianceModel(VariationalOptions options) =>
        CreateCovarianceModel(Spacecraft, Window.StartDate, options);

    /// <summary>
    /// The covariance model of <paramref name="options"/> for a propagation of <paramref name="participant"/> from
    /// <paramref name="start"/>, after the checks of P0, the covariance of its initial orbital parameters; null without
    /// the covariance. Shared with the replay of the variational equations by the conjunction analysis, which gives
    /// <paramref name="initialCovariance"/> when it remediated P0.
    /// </summary>
    /// <param name="participant">The participant.</param>
    /// <param name="start">The start of the propagation.</param>
    /// <param name="options">The options of the variational equations.</param>
    /// <param name="initialCovariance">P0 in place of the covariance of the initial orbital parameters, at their epoch;
    /// null for that covariance.</param>
    /// <exception cref="ArgumentException">Consider parameters without the covariance.</exception>
    /// <exception cref="InvalidOperationException">The initial orbital parameters carry no covariance, carry it at another
    /// epoch than <paramref name="start"/>, or carry one that is not 6×6, symmetric and positive semi-definite.</exception>
    internal static CovarianceModel CreateCovarianceModel(ILocalizable participant, in Time start,
        VariationalOptions options, Math.Matrix? initialCovariance = null)
    {
        if (!options.PropagateCovariance)
        {
            if (options.ConsiderParameters != null)
            {
                throw new ArgumentException(
                    "Consider parameters enter the propagated covariance only: set PropagateCovariance.",
                    nameof(options));
            }

            return null;
        }

        // A TLE or an osculating TEME state is propagated in ICRF, and so is its covariance (#675)
        var initial = InertialInitialOrbit(participant.InitialOrbitalParameters, start);
        var covariance = initial.ToStateVector().Covariance;
        if (!covariance.HasValue)
        {
            throw InitialCovarianceError(participant,
                "The covariance is propagated from that of the initial orbital parameters of the spacecraft, which " +
                "carry none: give the initial state vector a covariance, or propagate the state transition matrix " +
                "only.");
        }

        // Compared as TDB labels, as the message prints them: a UTC epoch and its TDB label differ through TAI by a tick
        // at some instants (#510)
        if (initial.Epoch.ToTdb() != start.ToTdb())
        {
            throw InitialCovarianceError(participant,
                $"The initial covariance is given at {initial.Epoch.ToTdb()}, and the propagation starts at " +
                $"{start}: the propagator does not carry a covariance from another epoch. Start the window " +
                "at the epoch of the initial orbital parameters.");
        }

        var reason = InitialCovarianceRejection(initialCovariance ?? covariance.Value, out var symmetrized);
        if (reason != null)
        {
            throw InitialCovarianceError(participant, reason);
        }

        return new CovarianceModel(symmetrized, options);
    }

    /// <summary>
    /// Why the initial covariance <paramref name="p0"/> is rejected: not 6×6, symmetric and positive semi-definite
    /// (<see cref="CovarianceChecks.Validate(ReadOnlySpan{double}, int, string, out double[])"/>); null when it is
    /// accepted, with its symmetrized values.
    /// </summary>
    internal static string InitialCovarianceRejection(Math.Matrix p0, out double[] symmetrized) =>
        InitialCovarianceRejection(p0, out symmetrized, out _);

    // The same, with the smallest eigenvalue of the correlation matrix (NaN when it is not computed)
    private static string InitialCovarianceRejection(Math.Matrix p0, out double[] symmetrized,
        out double smallestEigenvalue)
    {
        symmetrized = null;
        smallestEigenvalue = double.NaN;
        if (p0.Rows != VariationalEquations.StateDimension || p0.Columns != VariationalEquations.StateDimension)
        {
            return $"The initial covariance must be 6×6; it is {p0.Rows}×{p0.Columns}.";
        }

        var values = new double[36];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                values[6 * i + j] = p0.Get(i, j);
            }
        }

        return CovarianceChecks.Validate(values, 6, "The initial covariance", out symmetrized, out smallestEigenvalue);
    }

    /// <summary>
    /// The initial covariance <paramref name="p0"/> as the propagation takes it, or, when rounding made it indefinite
    /// (the propagation would reject it), remediated by eigenvalue clipping
    /// (<see cref="CovarianceChecks.RemediateByEigenvalueClipping(ReadOnlySpan{double}, int)"/>). The one implementation
    /// of the conjunction analysis and of <see cref="StateVector.WithRemediatedCovariance"/> (#405); the propagation
    /// itself never calls it.
    /// </summary>
    /// <remarks>
    /// The depth of the defect is bounded (#443, decided by S. Guillet, 2026-11-17): the smallest eigenvalue of the
    /// correlation matrix at least −<see cref="CovarianceChecks.RemediationDepthBound"/> of its trace in the frame of the
    /// state, or in the RTN frame of <paramref name="state"/> (the frame of the covariances of a CDM): the bound covers the
    /// rounding of every element to 4 significant digits in the frame it was rounded in, and a rotation to another frame
    /// can deepen that defect without bound in the correlation matrix (a covariance of LEO rounded in RTN and rotated to
    /// ICRF: up to 2.4e-2 of the trace measured for a full-rank covariance, near −1 for a degenerate one). The clipping
    /// is made in a frame where the depth passes: the frame of the state when it passes there, as before; otherwise the
    /// RTN frame, the result rotated back, so that the change stays of the size of the rounding (clipped in the frame of
    /// the state, a covariance rounded in RTN changed by up to 2.9 √(M_ii M_jj), adversarial review of #443).
    /// </remarks>
    /// <param name="p0">The initial covariance.</param>
    /// <param name="state">The state the covariance belongs to, whose RTN frame is the second frame of the bound; null,
    /// or a rectilinear state (no RTN frame), for the frame of the covariance only.</param>
    /// <param name="remediated">The remediated covariance; null when <paramref name="p0"/> is accepted as it is, or
    /// refused.</param>
    /// <param name="smallestEigenvalue">The smallest eigenvalue of the correlation matrix of <paramref name="p0"/>, its
    /// positive variances (zero when none is); NaN when it is refused.</param>
    /// <returns>Null when <paramref name="p0"/> is accepted or remediated; otherwise why it is not one that rounding
    /// explains: not 6×6, not finite, a negative variance, an asymmetry beyond the tolerance, a defect deeper than the
    /// bound in both frames (its depth in the message).</returns>
    internal static string RemediateInitialCovariance(Math.Matrix p0, StateVector state, out Math.Matrix? remediated,
        out double smallestEigenvalue)
    {
        remediated = null;
        var rejection = InitialCovarianceRejection(p0, out _, out smallestEigenvalue);
        if (rejection == null)
            return null;

        if (p0.Rows != VariationalEquations.StateDimension || p0.Columns != VariationalEquations.StateDimension)
            return rejection;

        var values = new double[36];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                values[6 * i + j] = p0.Get(i, j);
            }
        }

        var clipped = CovarianceChecks.RemediateByEigenvalueClipping(values, 6, out var refusal, out smallestEigenvalue);
        if (clipped == null)
            return refusal;

        // The depth of the defect, in the frame of the covariance, then in the RTN frame of its state (#443). The clipping
        // is made in a frame where the depth passes the bound: the frame of the state when it passes there (as before
        // 11.0.0), the RTN frame otherwise, so that the change stays of the size of the rounding the bound explains (a
        // covariance rounded in RTN and rotated can be deep in the frame of the state, where its clipping changed it by up
        // to 2.9 √(M_ii M_jj), adversarial review of #443)
        int positive = Enumerable.Range(0, 6).Count(i => values[6 * i + i] > 0.0);
        double depth = smallestEigenvalue / positive;
        if (depth < -CovarianceChecks.RemediationDepthBound)
        {
            var rtn = RtnCovariance(p0, state, out var r6);
            double rtnDepth = rtn == null ? double.NaN : CovarianceChecks.RelativeDepth(rtn, 6);
            var clippedRtn = rtnDepth >= -CovarianceChecks.RemediationDepthBound
                ? CovarianceChecks.RemediateByEigenvalueClipping(rtn, 6)
                : null;
            clipped = clippedRtn == null ? null : FromRtn(clippedRtn, r6);
            if (clipped == null)
            {
                smallestEigenvalue = double.NaN;
                return "The covariance is not positive semi-definite beyond what rounding explains: the smallest " +
                       $"eigenvalue of its correlation matrix is {depth:E3} of its trace" +
                       (double.IsNaN(rtnDepth) ? "" : $" ({rtnDepth:E3} in the RTN frame of its state)") +
                       $", deeper than the bound of {CovarianceChecks.RemediationDepthBound:E1} that the rounding of its " +
                       "elements to 4 significant digits explains (#443).";
            }
        }

        var matrix = new Math.Matrix(6, 6);
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                matrix.SetTerm(i, j, clipped[6 * i + j]);
            }
        }

        remediated = matrix;
        return null;
    }

    // p0 in the RTN frame of its state, P_RTN = R P Rᵀ, R the block-diagonal rotation of the RTN axes (r6), symmetrized;
    // null without a state or for a rectilinear one (no RTN frame)
    private static double[] RtnCovariance(Math.Matrix p0, StateVector state, out Math.Matrix r6)
    {
        r6 = default;
        double h = state?.Position.Cross(state.Velocity).Magnitude() ?? double.NaN;
        if (!(h > 0.0) || !(state.Position.Magnitude() > 0.0))
            return null;

        var rotation = state.CreateRtnRotation();
        r6 = Math.Matrix.CreateBlockDiagonal(rotation, rotation);
        return Symmetrized(r6 * p0 * r6.Transpose());
    }

    // A covariance clipped in RTN back in the frame of the state, Rᵀ P_RTN R, symmetrized; the rotation of a positive
    // semi-definite matrix is one, but its rounding may leave a zero eigenvalue of the correlation matrix below the
    // tolerance of the check, which a clipping in the frame of the state then repairs at that size
    private static double[] FromRtn(double[] clippedRtn, Math.Matrix r6)
    {
        var rtn = new Math.Matrix(6, 6);
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                rtn.SetTerm(i, j, clippedRtn[6 * i + j]);
            }
        }

        var values = Symmetrized(r6.Transpose() * rtn * r6);
        return CovarianceChecks.Validate(values, 6, "The remediated covariance", out _) == null
            ? values
            : CovarianceChecks.RemediateByEigenvalueClipping(values, 6);
    }

    private static double[] Symmetrized(Math.Matrix m)
    {
        var values = new double[36];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                values[6 * i + j] = 0.5 * (m.Get(i, j) + m.Get(j, i));
            }
        }

        return values;
    }

    // A rejected initial covariance, naming the spacecraft, so that a scenario of several spacecraft says which one
    private static InvalidOperationException InitialCovarianceError(ILocalizable participant, string reason) =>
        new($"The covariance of {(participant is Spacecraft ? "spacecraft" : "object")} '{participant.Name}' cannot be " +
            $"propagated: {reason}");

    /// <summary>
    /// The frame whose orientation cache the propagation uses, and that cache, active on the propagating thread during
    /// the propagation and during the evaluations of its solution after it. None by default.
    /// </summary>
    private protected virtual (Frame Frame, PropagationFrameOrientationCache Cache) OrientationCache => (null, null);

    /// <summary>
    /// Propagates the spacecraft over the window, with its maneuver chain from its head
    /// (the first maneuver of <see cref="Spacecraft.Maneuvers"/>, set by <see cref="Spacecraft.SetManeuvers"/>).
    /// </summary>
    /// <remarks>
    /// Once its checks pass, the propagation re-arms the spacecraft, on every path (#583, decided by S. Guillet,
    /// 2026-11-17): the solution, the stored states and the attitude record of the previous propagation are dropped,
    /// <see cref="Spacecraft.ExecutedManeuvers"/> is a new empty list, which each maneuver the run executes replaces by a
    /// new list that adds it (decision 58 of #668), the tanks are refuelled and the chain is reset and put back
    /// in standby, so that a spacecraft propagated again, through a <see cref="CentralBodyPropagator"/> built directly or
    /// <c>Spacecraft.Propagate</c>, fires its chain as a spacecraft
    /// never propagated; a propagator built and never run, or rejected by its constructor, changes nothing. Before
    /// 11.0.0 only <c>Spacecraft.Propagate</c> re-armed it: a second run through the builder of 10.x or a propagator built
    /// directly fired no burn and started with the fuel left by the first. The spacecraft is then
    /// <see cref="Spacecraft.IsPropagated"/>, whatever the path.
    /// <para>
    /// Every run is a fresh run (#782, decisions 22 to 25 of lot L4 of #668, decided by S. Guillet, 2026-11-22): once the
    /// token is read and before the re-arm, the run initializes the integrator with the initial state of the propagation
    /// (<see cref="IIntegrator.Initialize"/>), so the runs of one instance, after a completed or a stopped run, are bit
    /// for bit those of a fresh propagator, and an <see cref="IIntegrator.Initialize"/> that throws changes nothing.
    /// Before, an adaptive <see cref="RK78Integrator"/> started the first segment of a second run from the last step and
    /// controller history of the first (1.7e-5 m on a 2 h point-mass LEO, 1.5e-4 m in SSB mode, Φ and P off). Each run
    /// holds the lock of the forces of the instance from its start to its end, the forces added by the caller and a bare
    /// <see cref="IIntegrator"/> included, and the evaluations of the solutions of all its runs take it, so the runs of
    /// the instance, two concurrent calls of this method on it and those evaluations serialize (decision 28 of lot L4 of
    /// #668, decided by S. Guillet, 2026-11-22). Code a run calls (a <see cref="ForceBase"/>, a bare
    /// <see cref="IIntegrator"/>) must not evaluate the solution of another propagator that may be running: two reused
    /// instances whose forces evaluate each other's earlier solutions deadlock (the library evaluates no solution under
    /// the SPICE lock or the lock of an attitude record, so it cannot deadlock by itself). An evaluation of an earlier
    /// solution on another thread waits for the end of the run in progress, and a call waiting for the lock reads
    /// <paramref name="cancellationToken"/> once it holds it. A reused instance keeps the initial state, the covariance and
    /// the options of its construction, and refuses to run once the spacecraft holds other initial orbital parameters than
    /// those it was built from, compared by reference, so an equal orbit given anew is another orbit
    /// (<see cref="InvalidOperationException"/>; #783, decision 37 of #668, decided by S. Guillet, 2026-11-23: before
    /// 11.0.0, a later <see cref="Spacecraft.SetInitialOrbitalParameters"/> did not reach it and the run started from the
    /// former orbit); build a new propagator to propagate from another initial orbit. The guard covers the orbit only: the
    /// maneuver chain, the tanks and the coefficients of the spacecraft are read at each run.
    /// </para>
    /// <para>
    /// The re-arm drops the stored states and the attitude record of the spacecraft whatever
    /// <see cref="Spacecraft.IsPropagated"/> says, those added by hand included (decision 38 of #668, decided by S.
    /// Guillet, 2026-11-23: before 11.0.0 a first run kept the attitudes added by
    /// <see cref="SpacecraftFrame.AddStateOrientationToIcrf"/>, a quarter turn off a fresh run over half its window in
    /// the gap analysis of L5), so every run, the first included, is a fresh run.
    /// </para>
    /// <para>
    /// Cancellation (R28 of #668): <paramref name="cancellationToken"/> is read once the checks pass, before the re-arm,
    /// so that a token already cancelled changes nothing; then before each segment, and by <see cref="VVIntegrator"/>
    /// and <see cref="RK78Integrator"/> at each accepted step (never between the rejections of a step, at most 101); an
    /// integrator implemented outside the library is stopped between its segments only. It is not read after the last
    /// segment, so the outputs, the attitude record and the stored states are written as one block. A run stopped leaves
    /// the spacecraft re-armed and partial: no stored state and no attitude record, not
    /// <see cref="Spacecraft.IsPropagated"/>, no solution or force model kept for the conjunction analysis (internal
    /// <c>LastPropagation</c>, <c>LastForceModel</c>; a TLE spacecraft reads SGP4 again, any other its initial orbit), its
    /// fuel, <see cref="Spacecraft.ExecutedManeuvers"/> and standby chain advanced up to the stop; the next propagation
    /// re-arms it (C2 of lot L4). An attitude counts as executed once the run has reached its activation (#794, decision
    /// 44 of #668): the attitudes the run scheduled past the point it reached are withdrawn, out of
    /// <see cref="Spacecraft.ExecutedManeuvers"/>, back in standby, without their windows, the gate they raised on the
    /// next maneuver lowered again. The point reached, in seconds of the time argument: the end of the last step
    /// <see cref="VVIntegrator"/> or <see cref="RK78Integrator"/> accepted, the base of the segment for an integrator
    /// outside the library, the event of an impulse being handled, the end of the propagation once the segment loop has
    /// ended; an activation within <see cref="PropagationSolution.EpochTick"/> past it counts. A run that throws after the
    /// re-arm leaves the spacecraft the same way (step 3 of #850, O2, decided by S. Guillet, 2026-11-30, which extends C2
    /// and decision 44 to a thrown run).
    /// </para>
    /// <para>
    /// A maneuver's detector serves the run that built it only (decision 95 of #668, #802, decided by S. Guillet,
    /// 2026-11-24): the run disarms every detector it built when it ends, completed, stopped by the token or thrown, and a
    /// detector an <see cref="IIntegrator"/> kept past the run then throws <see cref="InvalidOperationException"/> from
    /// <see cref="IEventDetector.Evaluate"/> and <see cref="IEventDetector.HandleEvent"/>, changing nothing (before, it
    /// executed its maneuver outside a run: fuel burned, <see cref="ImpulseManeuver.DeltaV"/> and the windows rewritten).
    /// This holds for the calls that start after the end: a call already in progress when the run ends completes
    /// (decision 98 of #668, decided by S. Guillet, 2026-11-24), which only an integrator that keeps a detector past its
    /// <see cref="IIntegrator.IntegrateSegment"/> call, against its documented contract, meets; no lock is added.
    /// A detector executes its impulse once at most for calls that do not overlap (decision 97 of #668, decided by S. Guillet, 2026-11-24): once its
    /// <see cref="IEventDetector.HandleEvent"/> has executed the impulse, or started to and thrown, it throws within the
    /// run too; the run never calls it again, replacing it with the detector of the next impulse, so a run whose
    /// integrator calls <see cref="IEventDetector.HandleEvent"/> on the event it returns throws
    /// <see cref="InvalidOperationException"/> from the propagation's own call rather than burning twice; an integrator
    /// that executes an event and returns none breaks its contract, and the run returns incomplete, stopped at that
    /// event.
    /// </para>
    /// <para>
    /// One run at a time per spacecraft (#793, decisions 43 and 96 of #668, step 3 of #850, decided by S. Guillet,
    /// 2026-11-30): the run takes the run guard of the spacecraft inside the lock of the instance, before its checks and its
    /// token, and returns it when it ends; a run of the spacecraft through another instance or path, or nested in this run,
    /// throws <see cref="InvalidOperationException"/> before anything changes, and so does
    /// <see cref="Spacecraft.SetManeuvers"/>, since the run reads the plan as it goes; two calls on this instance still
    /// serialize on its lock.
    /// </para>
    /// </remarks>
    /// <param name="cancellationToken">The token that stops the run; none by default, bit for bit the run without it.</param>
    /// <returns>The solution.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled; the exception
    /// carries it.</exception>
    /// <exception cref="InvalidOperationException">A run of another instance or path holds the spacecraft, or this run
    /// is nested in a run on it (#793): nothing changes. Or the run re-checks what <see cref="Spacecraft.SetManeuvers"/> checks
    /// (decision 46 of #668, decided by S. Guillet, 2026-11-23): the maneuver chain of the spacecraft is a cycle, a guard
    /// of its walks (#585); the constructor checks it too. Or an impulse of the chain has its target orbit in another
    /// frame than the frame the propagator integrates in (GCRF and ICRF counting as one, third review of #685), the
    /// spacecraft having been given another initial orbit after its plan was set (#685; the constructor throws
    /// <see cref="ArgumentException"/> for those it sees); or a maneuver draws on a tank that is not the spacecraft's
    /// (#676), or is not in its plan; or the spacecraft holds other initial orbital parameters than those the propagator
    /// was built from (#783); or a force of the integrator that divides by the total mass of a spacecraft (drag, solar,
    /// albedo or thermal radiation pressure) takes part while that mass is 0 at the start of the run (#813, step 10 of
    /// #850: before, the run failed in its integration with an unrelated exception after the re-arm; checked after the
    /// engines and before the token; a custom <see cref="IIntegrator"/>, whose forces the run cannot read, is not
    /// checked). Nothing runs.</exception>
    /// <exception cref="ArgumentException">The integrator, a fixed-step <see cref="RK78Integrator"/> (#768) or a
    /// <see cref="VVIntegrator"/> (#864), divides the propagation into more steps than an array can store, naming
    /// <c>integrator</c>, the parameter of the constructor of <see cref="PropagatorBase"/> that took it (#924): the last
    /// of the run's checks, after the mass of #813 and before the token, so nothing runs (before, a subclass other than
    /// <see cref="CentralBodyPropagator"/>, whose constructors refuse it, met the refusal of the first segment after the
    /// re-arm, the spacecraft left re-armed and partial).</exception>
    /// <exception cref="ArgumentException">A third-body force of the integrator (<see cref="ThirdBodyPerturbation"/>) has a
    /// perturbing body whose GM is NaN, ±Infinity or negative, naming <c>integrator</c> (#940, decided by S. Guillet,
    /// 2026-12-07): checked after the engines and before the mass of #813, so nothing runs (before, NaN and ±Infinity
    /// failed inside the run after the re-arm, and a negative GM repelled the spacecraft); a GM of 0 is accepted. The
    /// constructors of <see cref="CentralBodyPropagator"/> refuse such a body first; a custom <see cref="IIntegrator"/>,
    /// whose forces the run cannot read, is not checked.</exception>
    public PropagationSolution Propagate(CancellationToken cancellationToken = default)
    {
        // The orientation cache is active on this thread only, so concurrent propagations sharing a central body do not
        // see each other's cache, and none is left on the shared frame
        var (cacheFrame, cache) = OrientationCache;
        using (Frame.UseOrientationCache(cacheFrame, cache))
        // The run holds the lock of the forces of the propagator for the whole run, user forces included, so that it
        // serializes with the evaluations of the solutions of its earlier runs, which evaluate the same forces, and with
        // another call on the instance (#782, decisions 25 and 28 of lot L4 of #668)
        lock (DynamicsSyncRoot)
        {
            // One run at a time per spacecraft (#793, decision 43 of #668, step 3 of #850, decided by S. Guillet, 2026-11-30):
            // the run guard of the spacecraft, taken inside the lock of the instance, so that the calls of one instance still
            // serialize (decision 28 of lot L4, O1 (b)), and before the checks and the token, so that the checks and the run
            // read one plan; a run of the spacecraft through another instance or path, or nested in this one, throws here,
            // before anything changes. A scenario or a batch holds it already (HeldRun)
            var heldRun = HeldRun;
            if (heldRun == null)
            {
                Spacecraft.EnterRun(this);
            }

            try
            {
                return PropagateHeld(cacheFrame, cache, cancellationToken);
            }
            finally
            {
                if (heldRun == null)
                {
                    Spacecraft.ExitRun(this);
                }
            }
        }
    }

    // The run, once the guard of the spacecraft is held, under the lock of the instance
    private PropagationSolution PropagateHeld(Frame cacheFrame, PropagationFrameOrientationCache cache,
        CancellationToken cancellationToken)
    {
        // The token of the run, read by the integrators of the library at each accepted step and reset after the run,
        // so that the forces kept by the solution never stop on it (R28 of #668)
        var hooked = Integrator as Integrators.Integrator;
        if (hooked != null)
        {
            hooked.Cancellation = cancellationToken;
        }

        bool reArmed = false;
        // The detectors of this run, which it disarms when it ends; the field is put back when the run ends (decision 95 of
        // #668), a run nested in a run of this instance on its thread being refused by the run guard of the spacecraft since
        // step 3 of #850
        var outerDetectors = _runDetectors;
        var runDetectors = _runDetectors = new List<ManeuverEventDetector>();
        try
        {
            return PropagateWithOrientationCache(cacheFrame, cache, cancellationToken, ref reArmed);
        }
        catch (Exception) when (reArmed)
        {
            // A run that ends without a solution after the re-arm, stopped by its token or thrown, counts as executed
            // only the attitudes it reached (#794, decision 44 of #668, extended to a thrown run by step 3 of #850, O2
            // decided by S. Guillet, 2026-11-30)
            WithdrawUnreachedAttitudes(ReachedTau);

            // and leaves no stored state and no attitude record (C2 of lot L4 of #668, extended to a thrown run by the
            // same decision). The re-arm drops them on every path since decision 38 of #668; this drop covers what code
            // the run called may have added before the end, and a run thrown while it stores its states
            Spacecraft.DropStoredStatesAndAttitudes();
            throw;
        }
        finally
        {
            if (hooked != null)
            {
                hooked.Cancellation = default;
            }

            // A maneuver's detector serves the run that built it only: a caller's integrator receives the detectors
            // within the run, and one kept past it would execute its maneuver outside a run (decision 95 of #668,
            // decided by S. Guillet, 2026-11-24)
            foreach (var detector in runDetectors)
            {
                detector.Disarm();
            }

            _runDetectors = outerDetectors;
        }
    }

    // The forces of the integrator that divide by the total mass of a spacecraft (drag, solar, albedo and thermal radiation
    // pressure), checked against the masses they are evaluated with from the start of the run (#813, step 10 of #850):
    // when the integrator evaluates its forces with a context (EvaluateForcesWith: an avoidance option, the non-linearity
    // index), the mass of that context, which the integration reads, and that of the run's spacecraft, which the RK7(8)
    // solution records for its dense output and its variational replay (the library's callers give both the same mass);
    // otherwise that of the spacecraft each force was built for, the run's spacecraft with its tanks refuelled by the
    // re-arm, another spacecraft as it is now. A custom IIntegrator, whose forces the run cannot read, is not checked
    private void RequireMassForTheForces()
    {
        if (Integrator is not Integrators.Integrator withForces)
        {
            return;
        }

        var massForces = withForces.ForceList.Where(force => force.MassDivisor != null).ToArray();
        if (massForces.Length == 0)
        {
            return;
        }

        if (withForces.ForceContext is { } context)
        {
            RequirePositiveMass(Spacecraft, context.TotalMass, ForceNames(massForces));
            RequirePositiveMass(Spacecraft, Spacecraft.GetMassAtRunStart(), ForceNames(massForces));
            return;
        }

        foreach (var group in massForces.GroupBy(force => force.MassDivisor, ReferenceEqualityComparer.Instance))
        {
            var spacecraft = (Spacecraft)group.Key;
            double mass = ReferenceEquals(spacecraft, Spacecraft) ? spacecraft.GetMassAtRunStart() : spacecraft.GetTotalMass();
            RequirePositiveMass(spacecraft, mass, ForceNames(group));
        }

        static string[] ForceNames(IEnumerable<ForceBase> forces) =>
            forces.Select(force => force.GetType().Name).Distinct().ToArray();
    }

    /// <summary>
    /// Throws <see cref="InvalidOperationException"/> when <paramref name="mass"/>, the total mass of
    /// <paramref name="spacecraft"/> at the start of its run, is not above 0 while <paramref name="forces"/>, forces that
    /// divide by it, take part (#813, step 10 of #850): the acceleration would not be finite, and the run failed in its
    /// integration with an unrelated exception, after the re-arm. A mass of 0 without those forces is legal.
    /// </summary>
    internal static void RequirePositiveMass(Spacecraft spacecraft, double mass, IReadOnlyCollection<string> forces)
    {
        if (forces.Count == 0 || mass > 0.0)
        {
            return;
        }

        throw new InvalidOperationException(
            $"{spacecraft.Name} (NAIF {spacecraft.NaifId}) starts its run with a total mass of " +
            $"{mass.ToString(System.Globalization.CultureInfo.InvariantCulture)} kg, and {string.Join(", ", forces)} " +
            "divide by it: the acceleration would not be finite. Give the spacecraft a mass above 0 (its dry mass, the fuel " +
            "of its tanks, its payloads), or propagate it without these forces.");
    }

    /// <summary>
    /// Whether <paramref name="gm"/> is a GM a third body of a propagation can take: finite and not negative (#940,
    /// decided by S. Guillet, 2026-12-07). A GM of 0, that of a body of the kernels whose <c>BODYnnn_GM</c> the kernel pool
    /// lacks, is accepted: its third-body acceleration is zero (it still takes part as any listed body: an occulter of the
    /// solar radiation pressure, an Earth's atmosphere for drag), and refusing it would break the propagations that list
    /// it.
    /// </summary>
    internal static bool IsThirdBodyGravitationalParameter(double gm) => double.IsFinite(gm) && gm >= 0.0;

    /// <summary>
    /// Throws <see cref="ArgumentException"/> naming <paramref name="paramName"/> when a body of
    /// <paramref name="thirdBodies"/>, the third bodies of a propagation about the central body of NAIF identifier
    /// <paramref name="centralBodyId"/> (a body of that identifier is the central body, not a third body, and is left out),
    /// has a GM that is NaN, ±Infinity or negative (#940, decided by S. Guillet, 2026-12-07): before, NaN and ±Infinity
    /// failed inside the run, after the re-arm, with an exception naming neither the body nor its GM, and a negative GM
    /// repelled the spacecraft, silently. A GM of 0 is accepted (<see cref="IsThirdBodyGravitationalParameter"/>). A natural
    /// body keeps the GM its data provider gives, which its users refuse where they use it (#935); a body built from
    /// custom parameters cannot have such a GM (#929). Null entries are left to the checks that read them.
    /// </summary>
    /// <param name="thirdBodies">The bodies of the propagation; null for none.</param>
    /// <param name="centralBodyId">The NAIF identifier of the central body, the Sun in SSB mode.</param>
    /// <param name="paramName">The parameter that carries the bodies: <c>options</c> for
    /// <see cref="PropagationOptions.ThirdBodies"/> and for the bodies of a scenario, <c>config</c> for a Monte Carlo
    /// campaign, <c>integrator</c> for the third-body forces of an integrator.</param>
    /// <exception cref="ArgumentException">A third body has a GM that is NaN, ±Infinity or negative: the message names it,
    /// its identifier, its GM and its <c>BODYnnn_GM</c>.</exception>
    internal static void RequireThirdBodyGravitationalParameters(IEnumerable<CelestialItem> thirdBodies,
        int centralBodyId, string paramName)
    {
        if (thirdBodies == null)
        {
            return;
        }

        foreach (var body in thirdBodies)
        {
            if (body == null || body.NaifId == centralBodyId || IsThirdBodyGravitationalParameter(body.GM))
            {
                continue;
            }

            throw new ArgumentException(
                $"The third body {body.Name} ({body.NaifId}) has a GM of " +
                $"{body.GM.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} m^3/s^2, where a propagation " +
                "needs the GM of a third body finite and not negative: a natural body keeps the GM its data provider gives, " +
                $"on SPICE BODY{body.NaifId}_GM. Give the provider a GM finite and not negative for it, or propagate without " +
                "this body.", paramName);
        }
    }

    /// <summary>
    /// The check of <see cref="RequireThirdBodyGravitationalParameters(IEnumerable{CelestialItem}, int, string)"/> on the third-body forces of
    /// <paramref name="integrator"/> (<see cref="ThirdBodyPerturbation"/>, their perturbing bodies), naming
    /// <c>integrator</c>: the constructor of <see cref="CentralBodyPropagator"/> that takes an integrator with its forces,
    /// and every run before its re-arm, whatever the subclass (#940). An integrator outside the library, whose forces the
    /// run cannot read, is not checked.
    /// </summary>
    internal static void RequireThirdBodyGravitationalParameters(IIntegrator integrator)
    {
        if (integrator is not Integrators.Integrator withForces)
        {
            return;
        }

        foreach (var force in withForces.ForceList.OfType<ThirdBodyPerturbation>())
        {
            RequireThirdBodyGravitationalParameters([force.PerturbingBody], force.CentralBody.NaifId, "integrator");
        }
    }

    /// <summary>
    /// Throws <see cref="ArgumentException"/> naming <paramref name="paramName"/> when <paramref name="integrator"/>, a
    /// fixed-step <see cref="RK78Integrator"/> (#768) or a <see cref="VVIntegrator"/> (#864), divides a segment of
    /// <paramref name="durationSeconds"/>, in seconds of the time argument, into more steps than an array can store, with
    /// the variational equations it holds: the rule its <see cref="IIntegrator.IntegrateSegment"/> applies when the
    /// segment starts (internal <c>Integrator.RequireStorableFixedSegment</c>). The first segment of a propagation is the
    /// longest, the whole of its span (<see cref="PropagationSpan.Duration"/>), each later one starting after it and
    /// ending at the same end, so a propagation this check accepts for its span stores every segment (the constructors
    /// of <see cref="CentralBodyPropagator"/> check the TT seconds between the TDB labels of the window, within a tick of
    /// the span in TT, the same seconds in TDB). Nothing for an
    /// adaptive RK7(8) or an integrator outside the library. Called by the constructors of
    /// <see cref="CentralBodyPropagator"/> and by <see cref="Propagate"/> before the re-arm, for every subclass (#924). A
    /// caller without a propagator gives it an integrator built as the run builds it: the variational equations counted
    /// are those <paramref name="integrator"/> holds, none for one fresh from its options, unless
    /// <paramref name="doublesPerStep"/> gives the doubles per step of those the run will enable
    /// (<see cref="RK78Integrator.RequireStorableFixedSteps(double, Func{int}, string)"/>; <see cref="CentralBodyPropagator"/>
    /// for <see cref="IO.Astrodynamics.Mission.Scenario.Simulate"/>, #923).
    /// </summary>
    /// <exception cref="ArgumentException">The steps of the segment cannot be stored.</exception>
    internal static void RequireStorableSteps(IIntegrator integrator, double durationSeconds, string paramName,
        Func<int> doublesPerStep = null)
    {
        switch (integrator)
        {
            case RK78Integrator rk78 when doublesPerStep != null:
                rk78.RequireStorableFixedSteps(durationSeconds, doublesPerStep, paramName);
                break;
            case RK78Integrator rk78:
                rk78.RequireStorableFixedSteps(durationSeconds, paramName);
                break;
            case VVIntegrator verlet:
                verlet.RequireStorableSteps(durationSeconds, paramName);
                break;
        }
    }

    /// <summary>
    /// Throws <see cref="InvalidOperationException"/> when <paramref name="spacecraft"/> no longer holds
    /// <paramref name="initialOrbit"/>, the initial orbital parameters a propagator was built from, compared by reference
    /// (#783, decision 37 of #668, decided by S. Guillet, 2026-11-23): a propagator keeps the orbit of its construction,
    /// so a run after <see cref="Spacecraft.SetInitialOrbitalParameters"/> would match no fresh propagator.
    /// </summary>
    internal static void RequireInitialOrbit(Spacecraft spacecraft, OrbitalParameters.OrbitalParameters initialOrbit)
    {
        if (!ReferenceEquals(spacecraft.InitialOrbitalParameters, initialOrbit))
        {
            throw new InvalidOperationException(
                $"The initial orbit of {spacecraft.Name} changed since this propagator was built " +
                "(SetInitialOrbitalParameters): a propagator keeps the initial orbit it was built from. Build a new " +
                "propagator to propagate from the new one.");
        }
    }

    private PropagationSolution PropagateWithOrientationCache(Frame cacheFrame, PropagationFrameOrientationCache cache,
        CancellationToken cancellationToken, ref bool reArmed)
    {
        // 1. The length of the propagation, in seconds of the time argument: that of the window (choice 6 of #668). A
        // grid that does not reach the window end exactly ends with it (#741, choice 6), and in TT a grid that misses the
        // end of the window by the drift between TT and the labels ends at the window: the last output labelled with the
        // end of the window as the caller gave it. The caches of the forces cover the same span (#626)
        var span = Span;
        uint outputCount = span.OutputCount;
        double propagationDuration = span.Duration;
        var propagationEnd = span.End;
        bool endsAtWindowEnd = span.EndsAtWindowEnd;
        _propagationDuration = propagationDuration;

        // 2. The leading attitudes of the chain on the attitude timeline, and the detector of its first impulse (#539),
        // from a chain without a cycle, which the walks of the chain would never end (#585), whose maneuvers draw on the
        // tanks of the spacecraft (#676, #586)
        // and whose target orbits are in the frame of the integration: a maneuver attached after the propagator was built
        // escaped the check of the constructor (#685)
        // The chain run is the one from the head, which the reset puts back in standby (#583)
        // The initial orbit the propagator was built from (#783, decision 37 of #668)
        RequireInitialOrbit(Spacecraft, _initialOrbit);
        var chain = Maneuver.Maneuver.Chain(Spacecraft.PlanHead);
        if (TargetOrbitFrameError(Spacecraft, chain, InitialState.Frame) is { } frameError)
        {
            throw new InvalidOperationException(frameError);
        }

        // The engine and centre each maneuver of the plan runs with, resolved from the values it was given, writing nothing
        // (decisions 61, 63 and 64 of #668)
        var resolved = Spacecraft.CheckManeuverEngines();

        // A third body whose GM is NaN, ±Infinity or negative, the bodies of the third-body forces of the integrator, as
        // the constructors of CentralBodyPropagator refuse them (#940), whatever the subclass; a GM of 0 is accepted
        RequireThirdBodyGravitationalParameters(Integrator);

        // A force that divides by the total mass of a spacecraft of mass 0 at the start of the run (#813)
        RequireMassForTheForces();

        // A fixed step whose segment no array can hold (#768, #864), refused before the re-arm whatever the subclass
        // (#924): the last of the run's checks, as in the constructors of CentralBodyPropagator, on the duration the first
        // segment is given, so that no segment of the run is refused after the re-arm
        RequireStorableSteps(Integrator, propagationDuration, "integrator");

        // Before the re-arm, so that a token already cancelled changes nothing (decision 6 of lot L4 of #668)
        cancellationToken.ThrowIfCancellationRequested();

        // Every run starts its integrator from the initial state of the propagation, so that each run of this instance is
        // a fresh run (#782, decision 22 of lot L4 of #668, decided by S. Guillet, 2026-11-22: an adaptive RK7(8) reset its
        // step and the history of its controller only here); after the token, so that a token already cancelled changes
        // nothing, and before the re-arm, so that an Initialize that throws changes nothing either
        Integrator.Initialize(InitialState);

        // The state of the withdrawal of #794, reset before the re-arm, so that a run that throws right after it never
        // withdraws the attitudes of the run before (the review of step 3 of #850)
        _scheduledAttitudes.Clear();
        _reachedTau = 0.0;
        _inSegment = false;

        // Every check passed: the spacecraft is re-armed, on every path (#583)
        Spacecraft.ResetPropagation();
        reArmed = true;

        // The resolved engine and centre, written right after the re-arm, which restored the given ones (decision 63 of
        // #668, decided by S. Guillet, 2026-11-23): a stopped run keeps them, and the next run's re-arm restores them; a
        // law that reads no centre, given none where none can be inferred, takes the central body of the run (decision 99)
        foreach (var (maneuver, engine, center) in resolved)
        {
            maneuver.ManeuverCenter = center ?? InitialState.Observer as CelestialItem;
            if (maneuver is ImpulseManeuver impulse)
            {
                impulse.Engine = engine;
            }
        }
        _timeline = new AttitudeTimeline();
        _impulses.Clear();
        _executed = new List<ExecutedManeuver>();

        var eventDetectors = BuildEventDetectors();

        // 3. Create solution
        var solution = new PropagationSolution { TimeArgument = TimeArgument, Owner = Spacecraft };

        var currentPos = InitialState.Position;
        var currentVel = InitialState.Velocity;
        var currentEpoch = Window.StartDate;

        // RK7(8): the dynamics, kept by the solution, and the variational equations when they are on
        var rk78 = Integrator as RK78Integrator;
        PropagationDynamics dynamics = null;
        if (rk78 != null)
        {
            dynamics = new PropagationDynamics(rk78.ForceList, InitialState.Observer, InitialState.Frame,
                InitialState.Epoch, cacheFrame, cache, _variationalOptions, rk78.VariationalEquations,
                _covarianceModel, DynamicsSyncRoot) { Integrator = rk78, TimeArgument = TimeArgument };
        }

        var variational = _variationalOptions != null ? rk78.VariationalEquations : null;
        double[] entryY = null;
        double[] entryQ = null;
        ManeuverRecord? entryManeuver = null;

        // In RK7(8), the maneuver that starts each segment, recorded with or without the variational equations for their
        // replay by the conjunction analysis
        ManeuverRecord? segmentManeuver = null;
        if (variational != null)
        {
            entryY = new double[variational.YLength];
            variational.SetIdentity(entryY);
            entryQ = new double[variational.CarriedCovarianceLength];
        }

        // The seconds of the time argument from the start of the window to the base of the current segment, the sum of the
        // event times: the time argument of each event, from which the windows of the chain count their seconds (#547)
        double segmentBaseTau = 0.0;

        // 4. Segment loop. An impulse executed with no time left after it (located at the end of the propagation, which
        // Velocity-Verlet does when the crossing falls in its last step) opens a last segment of zero length, which holds
        // the state after it, so that the solution, its outputs and the stored states end with it (#575)
        bool afterImpulse = false;
        while (true)
        {
            double remaining = TimeArgument.Remaining(Window.StartDate, propagationDuration, propagationEnd, currentEpoch);
            bool lastAfterImpulse = remaining <= 0.0;
            if (lastAfterImpulse && !afterImpulse) break;

            // Before each segment, so between the segments of an integrator that does not read the token, and never after
            // the last one: the outputs, the attitude record and the stored states are written as one block (decision 6
            // of lot L4 of #668)
            cancellationToken.ThrowIfCancellationRequested();

            // a. Integrate segment, with the mass and coefficients of the segment, recorded for the force model of the
            // propagation (#402) and, in RK7(8), for the evaluations of its solution
            var context = ForceEvaluationContext.FromSpacecraft(Spacecraft);
            if (variational != null)
            {
                rk78.BeginVariationalSegment(context, entryY, entryQ, entryManeuver);
            }

            _segmentBaseTau = segmentBaseTau;
            _inSegment = true;
            var result = lastAfterImpulse
                ? Integrator.IntegrateSegment(currentPos, currentVel, currentEpoch, 0.0)
                : Integrator.IntegrateSegment(currentPos, currentVel, currentEpoch, remaining, eventDetectors);
            _inSegment = false;
            _reachedTau = segmentBaseTau + (result.Event is { } reached && !lastAfterImpulse
                ? reached.EventTime
                : System.Math.Max(remaining, 0.0));
            if (lastAfterImpulse && result.Segment.Steps.Count == 0)
            {
                // An integrator implemented outside the library that takes no step for a duration of zero: the step of zero
                // length that holds the state after the impulse, added here (#575)
                result.Segment.AddStep(ZeroLengthStep(solution, currentPos, currentVel, currentEpoch));
            }

            result.Segment.Context = context;
            if (rk78 != null)
            {
                result.Segment.EntryManeuver = segmentManeuver;
            }

            // b. Add segment to solution
            solution.AddSegment(result.Segment);

            // c. Handle event
            if (result.Event.HasValue && !lastAfterImpulse)
            {
                var evt = result.Event.Value;
                var eventEpoch = TimeArgument.EpochAt(currentEpoch, evt.EventTime);
                double eventTau = segmentBaseTau + evt.EventTime;

                // Create StateVector at event epoch
                var eventState = new StateVector(evt.EventPosition, evt.EventVelocity,
                    InitialState.Observer, eventEpoch, InitialState.Frame);

                // Variational values at the event, before the maneuver changes the spacecraft: by a shortened step
                // from the start of the last accepted step
                double[] eventY = null;
                double[] eventQ = null;
                if (variational != null)
                {
                    eventY = new double[variational.YLength];
                    eventQ = new double[entryQ.Length];
                    dynamics.Evaluate(result.Segment, evt.EventTime, eventY, eventQ);
                }

                // The state before the maneuver, for the arcs of the stored states (#540); in covariance mode, with the
                // covariance at the event. The maneuver leaves the state it executes on unchanged (#588)
                var stateBefore = new StateVector(evt.EventPosition, evt.EventVelocity, InitialState.Observer, eventEpoch,
                    InitialState.Frame, _covarianceModel != null ? CovarianceOf(eventY, eventQ) : null);

                // Delegate to the event detector, the mass before it for the record of an impulse
                var detector = eventDetectors[evt.DetectorIndex];
                double massBefore = Spacecraft.GetTotalMass();
                var eventResult = detector.HandleEvent(eventState, Spacecraft);

                // The next segment starts at the event: from the state after the maneuver on StopAndRestart, from the
                // state at the event, unchanged, on Continue (#355: the same segment used to be integrated again, without
                // end)
                bool restart = eventResult.Action == EventAction.StopAndRestart;
                afterImpulse = restart;

                // An executed impulse: its windows in seconds of the time argument, its attitude and the rest of the chain
                // on the timeline, and the detector of the next impulse (#539, #547); the detector executes the impulse
                // only
                if (restart && detector is ManeuverEventDetector executed)
                {
                    eventResult = eventResult with
                    {
                        NextDetector = OnImpulse(executed.Maneuver, eventEpoch, eventTau, eventResult.Orientation, massBefore)
                    };
                }

                var nextState = restart ? eventResult.ModifiedState : eventState;
                currentPos = nextState.Position;
                currentVel = nextState.Velocity;
                currentEpoch = nextState.Epoch;

                // Open loop: the maneuver is fixed in epoch and ΔV, so the variational values are continuous at the
                // event and become the entry values of the next segment; the execution error of the burn, if any, adds
                // to the velocity block of the carried Q (C5)
                if (variational != null)
                {
                    entryY = eventY;
                    entryQ = eventQ;
                    entryManeuver = restart && detector is ManeuverEventDetector maneuverDetector
                        ? ManeuverRecordOf(eventEpoch, maneuverDetector.Maneuver, entryQ)
                        : null;
                    segmentManeuver = entryManeuver;
                }
                else if (rk78 != null)
                {
                    segmentManeuver = restart && detector is ManeuverEventDetector maneuverDetector
                        ? ManeuverRecordOf(eventEpoch, maneuverDetector.Maneuver, Array.Empty<double>())
                        : null;
                }

                if (rk78 != null)
                {
                    result.Segment.EventTime = evt.EventTime;
                }

                // An executed impulse: its states on either side, the state after with the covariance the next segment starts
                // from, the execution error of the burn included (#540)
                if (restart && detector is ManeuverEventDetector)
                {
                    var after = eventResult.ModifiedState;
                    _impulses.Add(new ImpulseBoundary(eventEpoch, stateBefore,
                        new StateVector(after.Position, after.Velocity, after.Observer, after.Epoch, after.Frame,
                            _covarianceModel != null ? CovarianceOf(eventY, eventQ) : null)));
                }

                // Update event detectors for next segment
                eventDetectors = UpdateEventDetectors(eventResult.NextDetector);
                segmentBaseTau = eventTau;

                // Re-initialize integrator for new dynamics
                Integrator.Initialize(new StateVector(currentPos, currentVel, InitialState.Observer, currentEpoch,
                    InitialState.Frame));

                // On Continue, the segment starts at the root just handled, which the detector must not find again: the
                // event time is on the tick grid, possibly just before the root (#572)
                if (!restart)
                {
                    (Integrator as Integrators.Integrator)?.SkipRootOfLastEvent();
                }
            }
            else
            {
                // No event — propagation complete
                break;
            }
        }

        // The segment loop has ended: the run reached the end of the propagation, and every attitude it scheduled, within
        // the slack of the end of the chain, counts as executed whatever follows (#794)
        _reachedTau = propagationDuration;

        // 5. Generate output StateVectors at DeltaT epochs; in RK7(8), from the dynamics of the propagation
        if (endsAtWindowEnd)
        {
            solution.WindowEnd = Window.EndDate;
        }

        solution.Dynamics = dynamics;
        solution.ForceModel = PropagationForceModel.TryCreate(Integrator, solution, InitialState, cache, DynamicsSyncRoot);
        solution.Observer = InitialState.Observer;
        solution.Frame = InitialState.Frame;
        // None when the run propagated neither Φ nor the covariance (decision 56 of #668)
        solution.CovariancePropagation = _covariancePropagation ?? CovariancePropagationOptions.None;
        solution.Options = ResolvedOptions;
        solution.CovarianceAbsence = CovarianceAbsence;
        solution.Maneuvers = _executed.AsReadOnly();
        var outputStates = GenerateOutput(solution, outputCount, endsAtWindowEnd);

        // 5b. The attitude record, from the timeline, on the solution (#539)
        RecordAttitudeTimeline(solution, outputStates);

        // 6. Add final orientation
        Spacecraft.Frame.RecordEnd(Window.EndDate);

        // 7. Store propagated states, split at the impulses, the short arcs filled from the solution (#540)
        CurrentSolution = solution;
        try
        {
            StorePropagatedStates(outputStates);
        }
        finally
        {
            CurrentSolution = null;
        }

        // 8. Attach sampled output to solution
        solution.SetOutputStates(outputStates);

        // 9. In RK7(8), the spacecraft keeps it, for the conjunction analysis that reads its propagated states (step 10,
        // E2); another integrator leaves nothing to replay, so its solution is not kept (H3 review of step 10, B2)
        Spacecraft.LastPropagation = solution.Dynamics != null ? solution : null;

        // With any integrator whose settings can be copied, the spacecraft keeps the force model of the propagation, without
        // its steps, for the avoidance options of the conjunction assessment (#402)
        Spacecraft.LastForceModel = solution.ForceModel;
        Spacecraft.MarkPropagated();

        return solution;
    }

    /// <summary>
    /// The step of zero length that holds the state after an impulse at the end of the propagation, for an integrator that
    /// returns no step for a duration of zero (#575): the integrators of the library return it themselves. Its
    /// accelerations are those of the forces of an <see cref="Integrators.Integrator"/> at that state, and for a bare
    /// <see cref="IIntegrator"/>, whose forces the propagator cannot reach, the end acceleration of the segment before the
    /// impulse; a step of zero length is never interpolated, so they are not read by the solution.
    /// </summary>
    private AcceptedStep ZeroLengthStep(PropagationSolution solution, in Vector3 position, in Vector3 velocity,
        in Time epoch)
    {
        Vector3 acceleration;
        if (Integrator is Integrators.Integrator integrator)
        {
            acceleration = integrator.ComputeAcceleration(new StateVector(position, velocity, InitialState.Observer, epoch,
                InitialState.Frame));
        }
        else
        {
            var previous = solution.Segments[^1];
            acceleration = previous.Steps.Count > 0 ? previous.Steps[^1].EndAcceleration : Vector3.Zero;
        }

        return new AcceptedStep(0.0, 0.0, position, velocity, position, velocity, acceleration, acceleration);
    }

    // The covariance of the state from the cumulative Y and the carried Q, as the outputs of a propagation of the covariance
    // take it (PropagationDynamics.StateAndCovarianceAt)
    private Matrix CovarianceOf(double[] y, double[] q)
    {
        var covariance = new double[VariationalEquations.StateDimension * VariationalEquations.StateDimension];
        _covarianceModel.Covariance(y, q, covariance);
        return new Matrix(VariationalEquations.StateDimension, VariationalEquations.StateDimension, covariance);
    }

    /// <summary>
    /// The record of an executed maneuver; with an execution error and a carried Q, its covariance L_e is added to the
    /// velocity block of <paramref name="q"/>: Q⁺ = Q⁻ + B L_e Bᵀ, B = [0 ; I], the error being independent of the
    /// state before the burn.
    /// </summary>
    private static ManeuverRecord ManeuverRecordOf(in Time epoch, ImpulseManeuver maneuver, double[] q)
    {
        if (maneuver.ExecutionError == null)
        {
            return new ManeuverRecord(epoch, maneuver.DeltaV);
        }

        var covariance = new double[9];
        maneuver.ExecutionError.Covariance(maneuver.DeltaV, covariance);
        if (q.Length > 0)
        {
            for (int i = 0; i < 3; i++)
            {
                for (int j = i; j < 3; j++)
                {
                    q[VariationalEquations.CovarianceIndex(i + 3, j + 3)] += covariance[3 * i + j];
                }
            }
        }

        return new ManeuverRecord(epoch, maneuver.DeltaV, covariance);
    }

    /// <summary>
    /// The leading attitudes of the spacecraft's maneuver chain on the attitude timeline (#539), each at its minimum epoch
    /// or at the end of the previous one's hold, whichever is later, and the detector of the first impulse, whose gate the
    /// last hold raises.
    /// </summary>
    private List<IEventDetector> BuildEventDetectors()
    {
        var detectors = new List<IEventDetector>();
        var impulse = ScheduleAttitudes(Spacecraft.StandbyManeuver, Window.StartDate, 0.0);
        if (impulse != null)
        {
            detectors.Add(NewRunDetector(impulse));
        }

        return detectors;
    }

    // The detector of an impulse of the current run, which the run disarms when it ends (decision 95 of #668)
    private ManeuverEventDetector NewRunDetector(ImpulseManeuver impulse)
    {
        var detector = new ManeuverEventDetector(impulse);
        _runDetectors.Add(detector);
        return detector;
    }

    /// <summary>
    /// Activates the attitudes of the chain from <paramref name="maneuver"/> on, on the attitude timeline: each at its
    /// <see cref="Maneuver.Maneuver.MinEpoch"/> or at the end of the previous maneuver's window
    /// (<paramref name="previousEnd"/>, at <paramref name="previousEndTau"/> seconds of the time argument from the start of
    /// the window), whichever is later, its window its hold counted in seconds of the time argument (#547). Each executed
    /// attitude raises the gate of the next maneuver to the end of its hold, for this propagation only
    /// (<see cref="Spacecraft.ChainStandbyManeuver"/>, #573). An attitude that would activate after the end of the
    /// propagation is not executed, and stops the chain.
    /// </summary>
    /// <returns>The first impulse maneuver after these attitudes, null if the chain ends or stops before one.</returns>
    private ImpulseManeuver ScheduleAttitudes(Maneuver.Maneuver maneuver, Time previousEnd, double previousEndTau)
    {
        while (maneuver is Attitude attitude)
        {
            var start = previousEnd;
            double tau = previousEndTau;
            var minimumEpoch = attitude.MinEpoch;
            double minimumTau = TimeArgument.SecondsBetween(Window.StartDate, minimumEpoch);
            if (minimumTau > tau)
            {
                // Labelled TDB, as every epoch of the propagation (#501, #508), whatever the frame of the minimum epoch
                start = minimumEpoch.ToTdb();
                tau = minimumTau;
            }

            if (tau > _propagationDuration + PropagationSolution.EpochTick)
            {
                return null;
            }

            // What the attitude changes, kept for a run that ends before its activation (#794)
            _scheduledAttitudes.Add(new ScheduledAttitude(attitude, tau, attitude.ThrustWindow, attitude.ManeuverWindow,
                attitude.NextManeuver, attitude.NextManeuver?.PropagationGate));

            double endTau = tau + attitude.HoldDuration.TotalSeconds;
            var end = After(start, endTau, attitude.HoldDuration);
            // About the Earth the end is the epoch of endTau, rounded to the tick: never before the activation, which
            // the minimum epoch gives exactly (a hold of 0)
            if (end < start) end = start;
            attitude.ThrustWindow = new Window(start, TimeSpan.Zero);
            attitude.ManeuverWindow = new Window(start, end);
            _timeline.ActivateLaw(start, attitude);

            // Its record: its activation, no delta-V, no fuel, the mass at its activation, which no impulse changes
            // before it (the next impulse is gated by its end)
            double mass = Spacecraft.GetTotalMass();
            _executed.Add(new ExecutedManeuver(attitude, start, attitude.ThrustWindow.Value, attitude.ManeuverWindow.Value,
                Vector3.Zero, 0.0, mass, mass));

            // The attitude is executed: the next maneuver of the chain may start at the end of its hold, in this
            // propagation only (#573)
            Spacecraft.ChainStandbyManeuver(attitude.NextManeuver, end);
            previousEnd = end;
            previousEndTau = endTau;
            maneuver = attitude.NextManeuver;
        }

        return maneuver as ImpulseManeuver;
    }

    /// <summary>
    /// The point the run reached, in seconds of the time argument from the start of the window (#794, step 3 of #850): inside
    /// a segment, its base plus the end of the last step the integrator accepted (<see cref="Integrators.Integrator.AcceptedSeconds"/>;
    /// the base alone for an integrator outside the library, which the propagator stops between its segments); between
    /// segments, the end of the last one, its event or the end of the propagation; once the segment loop has ended, the end
    /// of the propagation.
    /// </summary>
    private double ReachedTau => _inSegment
        ? _segmentBaseTau + ((Integrator as Integrators.Integrator)?.AcceptedSeconds ?? 0.0)
        : _reachedTau;

    /// <summary>
    /// Withdraws the attitudes the run scheduled whose activation lies past <paramref name="reachedTau"/>, by more than the
    /// tick of an epoch, the slack of the end of the chain (<see cref="ScheduleAttitudes"/>): each goes back in standby, out
    /// of <see cref="Spacecraft.ExecutedManeuvers"/>, with the windows and the gate of the next maneuver it had before the
    /// run scheduled it (#794, decision 44 of #668, decided by S. Guillet, 2026-11-23; extended to a thrown run by step 3 of
    /// #850). The attitudes are scheduled in the order of their activations, so those past the point are the last ones.
    /// </summary>
    private void WithdrawUnreachedAttitudes(double reachedTau)
    {
        var withdrawn = new List<Maneuver.Maneuver>();
        for (int i = _scheduledAttitudes.Count - 1;
             i >= 0 && _scheduledAttitudes[i].ActivationTau > reachedTau + PropagationSolution.EpochTick;
             i--)
        {
            var scheduled = _scheduledAttitudes[i];
            scheduled.Attitude.ThrustWindow = scheduled.ThrustWindow;
            scheduled.Attitude.ManeuverWindow = scheduled.ManeuverWindow;
            scheduled.Next?.RestorePropagationGate(scheduled.NextGate);
            withdrawn.Add(scheduled.Attitude);
        }

        if (withdrawn.Count > 0)
        {
            Spacecraft.WithdrawUnreachedAttitudes(withdrawn, withdrawn[^1]);
        }
    }

    // The epoch at tau seconds of the time argument from the start of the window, span after from: about the Earth the TT
    // seconds of the argument (#547); otherwise from + span, the TDB arithmetic of the maneuvers, bit for bit
    private Time After(in Time from, double tau, TimeSpan span) =>
        TimeArgument == PropagationTimeArgument.Tdb ? from + span : TimeArgument.EpochAt(Window.StartDate, tau);

    /// <summary>
    /// An executed impulse on the timeline: about the Earth, its thrust and maneuver windows in TT seconds from the time
    /// argument of its event, and the gate of the next maneuver set to the end of its maneuver window (#547); its attitude
    /// from the opening of its thrust window (#539); after its maneuver window, the law in force before it, unless an
    /// attitude chained after it activates there; then the attitudes chained after it.
    /// </summary>
    /// <param name="impulse">The impulse its detector executed.</param>
    /// <param name="eventEpoch">The TDB label of its event.</param>
    /// <param name="eventTau">The seconds of the time argument from the start of the window to its event.</param>
    /// <param name="orientation">Its attitude, the front along ΔV; null for none.</param>
    /// <param name="massBefore">The total mass of the spacecraft before the burn.</param>
    /// <returns>The detector of the next impulse, null if none.</returns>
    private IEventDetector OnImpulse(ImpulseManeuver impulse, in Time eventEpoch, double eventTau,
        StateOrientation orientation, double massBefore)
    {
        // The windows ImpulseManeuver.TryExecute set from the event, in TDB seconds; about the Earth, counted in TT seconds
        // from the event's time argument (#547)
        var thrust = impulse.ThrustWindow!.Value;
        double maneuverEndTau;
        if (TimeArgument == PropagationTimeArgument.Tdb)
        {
            maneuverEndTau = TimeArgument.SecondsBetween(Window.StartDate, impulse.ManeuverWindow!.Value.EndDate);
        }
        else
        {
            double dt = thrust.Length.TotalSeconds;
            // The burn's lead before the impulse, the centroid of its acceleration (#335), as TryExecute set it
            double thrustStartTau = eventTau - dt * impulse.ThrustLead;
            var thrustStart = TimeArgument.EpochAt(Window.StartDate, thrustStartTau);
            thrust = new Window(thrustStart, TimeArgument.EpochAt(Window.StartDate, thrustStartTau + dt));
            maneuverEndTau = thrustStartTau + System.Math.Max(impulse.HoldDuration.TotalSeconds, dt);
            impulse.ThrustWindow = thrust;
            impulse.ManeuverWindow = new Window(thrustStart, TimeArgument.EpochAt(Window.StartDate, maneuverEndTau));

            // TryExecute raised the gate of the next maneuver to the TDB end of the window: the TT end replaces it, for
            // this propagation only (#573)
            impulse.NextManeuver?.SetPropagationGate(impulse.ManeuverWindow.Value.EndDate);
        }

        var maneuverEnd = impulse.ManeuverWindow!.Value.EndDate;

        // Its record, the windows in their final form (in TT seconds about the Earth), before the attitudes chained after it
        _executed.Add(new ExecutedManeuver(impulse, eventEpoch, impulse.ThrustWindow!.Value, impulse.ManeuverWindow.Value,
            impulse.DeltaV, impulse.FuelBurned, massBefore, Spacecraft.GetTotalMass()));

        // The impulse's attitude from the opening of its thrust window, no earlier than the window or the last activation
        var start = thrust.StartDate;
        if (start < Window.StartDate) start = Window.StartDate;
        if (_timeline.LastEpoch is { } last && start < last) start = last;
        if (orientation != null)
        {
            _timeline.ActivateDiscrete(start, orientation);
        }

        // After its maneuver window, the law in force before it
        if (_timeline.CurrentLaw != null && maneuverEndTau <= _propagationDuration + PropagationSolution.EpochTick)
        {
            _timeline.ActivateLaw(maneuverEnd, _timeline.CurrentLaw, true);
        }

        var nextImpulse = ScheduleAttitudes(impulse.NextManeuver, maneuverEnd, maneuverEndTau);
        return nextImpulse != null ? NewRunDetector(nextImpulse) : null;
    }

    /// <summary>
    /// Update event detectors after an event (next detector from event result).
    /// </summary>
    private static List<IEventDetector> UpdateEventDetectors(IEventDetector nextDetector)
    {
        var detectors = new List<IEventDetector>();
        if (nextDetector != null)
        {
            detectors.Add(nextDetector);
        }

        return detectors;
    }

    /// <summary>
    /// Generate output StateVectors at DeltaT intervals with <see cref="PropagationSolution.InterpolateAt"/>.
    /// A grid that does not reach the window end exactly ends with it, whether it ends before the window (#741) or
    /// rounds it up (choice 6 of #668; before 11.0.0 up to half a step past the window end)
    /// (<see cref="SpanOf(PropagationTimeArgument, double, in Window, TimeSpan)"/>).
    /// </summary>
    /// <remarks>
    /// The outputs are uniform in the time argument and labelled TDB (<see cref="PropagationTimeArgument.OutputEpoch"/>);
    /// each state is the solution at its label, which in TT holds i·ΔT to the tick only. With
    /// <paramref name="lastAtWindowEnd"/>, the last output is labelled with the end of the window.
    /// </remarks>
    private StateVector[] GenerateOutput(PropagationSolution solution, uint count, bool lastAtWindowEnd)
    {
        var output = new StateVector[count];

        for (int i = 0; i < count; i++)
        {
            var epoch = lastAtWindowEnd && i == count - 1
                ? Window.EndDate
                : TimeArgument.OutputEpoch(Window.StartDate, i, DeltaT);
            if (_covarianceModel != null)
            {
                // The state and its covariance from one shortened step: the state is that of InterpolateAt
                output[i] = solution.StateAndCovarianceAt(epoch);
            }
            else
            {
                var (pos, vel) = solution.InterpolateAt(epoch);
                output[i] = new StateVector(pos, vel, InitialState.Observer, epoch, InitialState.Frame);
            }
        }

        return output;
    }

    // The rotation from the spacecraft frame to ICRF of an attitude law, computed on the state in ICRF
    private Quaternion Sample(Attitude law, StateVector state)
    {
        var localSv = ToIcrf(state).RelativeTo(law.ManeuverCenter, Aberration.None).ToStateVector();
        return law.ComputeOrientation(localSv);
    }

    /// <summary>
    /// The attitude record from the timeline (#539), on the solution: the identity of ICRF at the start, which an attitude
    /// activated there replaces; each activation at its epoch, a law executed on the state of the solution there
    /// (<see cref="Attitude.TryExecute"/>), a resumed law sampled there; each law sampled at every output epoch of its
    /// interval, and once more <see cref="SpacecraftFrame.DiscreteChangeLead"/> before each discrete change that follows
    /// it (#529 part 3, #534). An identity is recorded like any rotation: no sentinel.
    /// </summary>
    private void RecordAttitudeTimeline(PropagationSolution solution, StateVector[] outputs)
    {
        var frame = Spacecraft.Frame;
        var activations = _timeline.Activations;

        // The attitude without an attitude maneuver: the identity of ICRF (#529, #535), as the frame of a spacecraft not
        // propagated
        frame.Record(new StateOrientation(Quaternion.Identity, Vector3.Zero, Window.StartDate, Frame.ICRF), null, false);

        int output = 0;
        var laws = new List<Attitude>();
        for (int i = 0; i < activations.Count; i++)
        {
            var activation = activations[i];
            if (activation.Law == null)
            {
                frame.Record(activation.Discrete, null, true);
                continue;
            }

            var law = activation.Law;
            if (!laws.Contains(law)) laws.Add(law);
            var (position, velocity) = solution.InterpolateAt(activation.Epoch);
            var state = new StateVector(position, velocity, InitialState.Observer, activation.Epoch, InitialState.Frame);
            if (activation.Resumed)
            {
                frame.Record(new StateOrientation(Sample(law, state), Vector3.Zero, activation.Epoch, Frame.ICRF), law, true);
            }
            else
            {
                // The attitude's own execution, on the state at its activation: its StateOrientation, in ICRF
                var (_, so) = law.TryExecute(state);
                frame.Record(so, law, true);
            }

            // Its samples at the outputs of its interval, up to the next activation
            Time? next = i + 1 < activations.Count ? activations[i + 1].Epoch : null;
            while (output < outputs.Length && outputs[output].Epoch <= activation.Epoch) output++;
            for (int o = output; o < outputs.Length && (next == null || outputs[o].Epoch < next.Value); o++)
            {
                frame.Record(new StateOrientation(Sample(law, outputs[o]), Vector3.Zero, outputs[o].Epoch, Frame.ICRF), law, false);
            }
        }

        foreach (var law in laws)
        {
            RecordLeads(solution, law);
        }
    }

    /// <summary>
    /// Samples <paramref name="law"/> once more before each discrete change that follows it (an impulse, another attitude),
    /// on the state of the solution <see cref="SpacecraftFrame.DiscreteChangeLead"/> before the change: the attitude between
    /// the last sample and the change is then the interpolation of the law, and the CK repeats that sample before the
    /// change (#529 part 3, #534).
    /// </summary>
    private void RecordLeads(PropagationSolution solution, Attitude law)
    {
        foreach (var change in Spacecraft.Frame.ChangesAfterSamplesOf(law))
        {
            // A change after the propagation has no state before it to sample
            if (change > solution.End)
            {
                continue;
            }

            var epoch = change.AddSeconds(-SpacecraftFrame.DiscreteChangeLead);
            var (position, velocity) = solution.InterpolateAt(epoch);
            var orientation = Sample(law, new StateVector(position, velocity, InitialState.Observer, epoch, InitialState.Frame));
            Spacecraft.Frame.RecordLead(new StateOrientation(orientation, Vector3.Zero, epoch, Frame.ICRF), law, change);
        }
    }

    /// <summary>
    /// Stores the output states of the propagation in its spacecraft. The impulses of the propagation, with the states on
    /// either side of each (<see cref="Impulses"/>), and its solution (<see cref="CurrentSolution"/>) are available during
    /// the call (#540).
    /// </summary>
    /// <param name="outputStates">The output states, in the frame of the propagation, in epoch order.</param>
    protected abstract void StorePropagatedStates(StateVector[] outputStates);

    private Quaternion? _toIcrf;

    /// <summary>
    /// A state of the propagation in ICRF: the frame of the propagation is inertial (<see cref="ValidateInertialFrame"/>),
    /// its rotation to ICRF constant, read once, so that no static frame keeps an orientation per output epoch.
    /// </summary>
    private protected StateVector ToIcrf(StateVector state)
    {
        if (state.Frame == Frame.ICRF)
        {
            return state;
        }

        var q = _toIcrf ??= state.Frame.ToFrame(Frame.ICRF, Window.StartDate).Rotation;
        Matrix? covariance = null;
        if (state.Covariance.HasValue)
        {
            covariance = Matrix.TransformCovarianceWithJacobian(state.Covariance.Value, Matrix.CreateStateTransformationJacobian(q, Vector3.Zero));
        }

        return new StateVector(state.Position.Rotate(q), state.Velocity.Rotate(q), state.Observer, state.Epoch, Frame.ICRF, covariance);
    }

    /// <summary>
    /// A numerical propagation starts from a state: mean elements have none without the theory they belong to (#463). A
    /// <see cref="OrbitalParameters.Tle"/> is mean and starts from its SGP4 state (#675).
    /// </summary>
    /// <exception cref="ArgumentException">The initial orbit of the spacecraft is a set of mean elements other than a
    /// TLE.</exception>
    internal static void ValidateOsculatingInitialOrbit(Spacecraft spacecraft)
    {
        var initial = spacecraft.InitialOrbitalParameters;
        if (initial is not OrbitalParameters.Tle && initial.ElementsType == OrbitalElementsType.Mean)
        {
            throw new ArgumentException(
                $"The initial orbit of spacecraft {spacecraft.Name} ({spacecraft.NaifId}) is a set of mean elements, which have no " +
                "state without the theory they belong to: a numerical propagation cannot start from them. Propagate a TLE with " +
                "TlePropagator, or start from its osculating state, Tle.ToOsculating().", nameof(spacecraft));
        }
    }

    internal static void ValidateInertialFrame(Spacecraft spacecraft)
    {
        if (!IsInertialPropagationFrame(PropagationFrame(spacecraft.InitialOrbitalParameters)))
        {
            throw new ArgumentException("Spacecraft initial orbital parameters must be defined in inertial frame", nameof(spacecraft));
        }
    }

    // The inertial frames a propagation runs in (ValidateInertialFrame)
    internal static bool IsInertialPropagationFrame(Frame frame) =>
        frame == Frame.ICRF || frame == Frame.GCRF || frame == Frame.B1950 || frame == Frame.FK4
        || frame == Frame.ECLIPJ2000 || frame == Frame.ECLIPB1950 || frame == Frame.GALACTIC;

    /// <summary>
    /// The initial orbit the propagation starts from (#675): a TLE becomes the SGP4 state at the start of the window,
    /// rotated once to ICRF by the managed TEME, on the Earth of the TLE (its observer); an osculating orbit in TEME (a
    /// frame named TEME) its state at its epoch rotated once to ICRF, the covariance through the Jacobian, the observer
    /// kept (TEME is quasi-inertial: v' = R v, P' = diag(R, R) P diag(R, R)ᵀ). Any other orbit, a set of mean elements in
    /// TEME included, is returned as given: the inertial-frame check rejects that set, which has no state without its
    /// theory.
    /// </summary>
    /// <param name="initial">The initial orbital parameters of the spacecraft.</param>
    /// <param name="windowStart">The start of the window, for a TLE.</param>
    internal static OrbitalParameters.OrbitalParameters InertialInitialOrbit(OrbitalParameters.OrbitalParameters initial,
        in Time windowStart)
    {
        if (initial is OrbitalParameters.Tle tle)
        {
            var start = windowStart.ToTdb();
            var icrf = tle.ToStateVector(start).ToFrame(Frame.ICRF).ToStateVector();
            // SGP4 builds a new Earth for its state: the start keeps the observer of the TLE
            return new StateVector(icrf.Position, icrf.Velocity, tle.Observer, start, Frame.ICRF);
        }

        return IsOsculatingTeme(initial) ? initial.ToStateVector().ToFrame(Frame.ICRF).ToStateVector() : initial;
    }

    /// <summary>
    /// The frame a spacecraft whose initial orbit is <paramref name="initial"/> is propagated in: ICRF for a TLE and an
    /// osculating TEME orbit, rotated by <see cref="InertialInitialOrbit"/>, the frame of the orbit otherwise (#675).
    /// </summary>
    internal static Frame PropagationFrame(OrbitalParameters.OrbitalParameters initial) =>
        initial is OrbitalParameters.Tle || IsOsculatingTeme(initial) ? Frame.ICRF : initial.Frame;

    /// <summary>
    /// Whether the components of a state in <paramref name="a"/> are those of the state in <paramref name="b"/>: the same
    /// frame (by name, <see cref="Frame.Equals(Frame)"/>), or ICRF (SPICE <c>J2000</c>) and GCRF, which the library gives
    /// the same axes (<see cref="GcrfFrame"/>, the identity rotation; third review of #685). A frame built by either name,
    /// in any case, counts. No other pair of frames counts, whatever their rotation.
    /// </summary>
    internal static bool SameAxes(Frame a, Frame b) => a == b || (IsIcrfAxes(a) && IsIcrfAxes(b));

    private static bool IsIcrfAxes(Frame frame) => frame == Frame.ICRF || frame == Frame.GCRF;

    private static bool IsOsculatingTeme(OrbitalParameters.OrbitalParameters initial) =>
        initial is not OrbitalParameters.Tle && initial.ElementsType == OrbitalElementsType.Osculating &&
        SpiceApi.IsTeme(initial.Frame);

    /// <summary>
    /// The target orbits of the impulses of a spacecraft are compared with the integrated state, in the frame the
    /// spacecraft is propagated in (<see cref="PropagationFrame"/>), or in GCRF for ICRF and the reverse, which share their
    /// axes (<see cref="SameAxes"/>, third review of #685): a target in any other frame is rejected before anything
    /// runs, on every spacecraft (#685), when the propagator is built (<see cref="ArgumentException"/>) and again when it
    /// propagates, against the frame of its integration (<see cref="InvalidOperationException"/>: a maneuver attached to the
    /// spacecraft after the propagator was built, the state of the spacecraft), and by
    /// <see cref="Spacecraft.SetManeuvers"/> (<see cref="ArgumentException"/>, <c>maneuvers</c>). The constructor of
    /// <see cref="ImpulseManeuver"/> checks it no more since lot L5b (decision 65 of #668, decided by S. Guillet,
    /// 2026-11-23): it compared the target, when the tank of the engine was on a spacecraft, with the initial orbit that
    /// spacecraft had then, a weaker rule; this one covers every spacecraft, a spacecraft given another initial orbit
    /// afterwards and a TLE or TEME start, which is propagated in ICRF (#675).
    /// </summary>
    /// <returns>The message of the first target in another frame than <paramref name="propagationFrame"/>, null when there
    /// is none.</returns>
    internal static string TargetOrbitFrameError(Spacecraft spacecraft, IEnumerable<Maneuver.Maneuver> maneuvers,
        Frame propagationFrame)
    {
        var initial = spacecraft.InitialOrbitalParameters;
        foreach (var maneuver in maneuvers)
        {
            if (maneuver is ImpulseManeuver { TargetOrbit: { } target } && !SameAxes(target.Frame, propagationFrame))
            {
                string start;
                if (propagationFrame != PropagationFrame(initial))
                {
                    // The initial orbit was changed after the propagator was built, which keeps the frame it was built with
                    start = $"is propagated in {propagationFrame.Name} by this propagator";
                }
                else if (propagationFrame == initial.Frame)
                {
                    start = $"whose initial orbit is in {propagationFrame.Name}, is propagated in {propagationFrame.Name}";
                }
                else
                {
                    start = $"whose initial orbit is a TLE or a TEME state, is propagated in {propagationFrame.Name}";
                }

                var fix = propagationFrame == Frame.ICRF ? "Frame.ICRF"
                    : propagationFrame == initial.Frame ? "spacecraft.InitialOrbitalParameters.Frame"
                    : $"new Frame(\"{propagationFrame.Name}\")";
                return $"The target orbit of the {maneuver.GetType().Name} is in {target.Frame.Name}, and {spacecraft.Name}, {start}: " +
                       $"give the target in {propagationFrame.Name} (targetOrbit.ToFrame({fix})).";
            }
        }

        return null;
    }

}
