// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Propagator;

public partial class CentralBodyPropagator
{
    // The state of the initial orbit at its own epoch, as given, about the central body of the propagation, in its frame
    private static StateVector GivenState(Spacecraft spacecraft, in Time epoch) =>
        StartState(InertialInitialOrbit(spacecraft.InitialOrbitalParameters, epoch), epoch)
            .RelativeTo(ResolveCentralBody(spacecraft), Aberration.None).ToStateVector();

    /// <summary>
    /// A run of the forces of some options from one epoch to another, forwards or back in time, that executes no plan and
    /// writes nothing on the spacecraft: the way back of <see cref="Body.Spacecraft.Spacecraft.PropagateBackward"/>, and the
    /// parts of a propagation with <see cref="PropagationOptions.CarryInitialState"/> that come before its plan.
    /// </summary>
    /// <remarks>
    /// Its forces, caches, time argument and variational equations are those of a run forwards with the same options. Its
    /// mass is that of the start of a run, the tanks full, given to the forces through their context, as an avoidance option
    /// does. Back in time, RK7(8) runs with <see cref="RK78Integrator.Direction"/> -1, and the segment is shown in the order
    /// of time (<see cref="PropagationSegment.InOrderOfTime"/>).
    /// </remarks>
    private sealed class PlanlessRun
    {
        private readonly Spacecraft _spacecraft;
        private readonly VariationalOptions _variationalOptions;
        private readonly CovarianceModel _covariance;
        private readonly ForceEvaluationContext _context;
        private readonly double _duration;
        private readonly Time _end;

        private PlanlessRun(Spacecraft spacecraft, OptionsPlan plan, in Time epoch, in Time from, in Time to,
            CelestialItem centralBody, Frame frame, PropagationFrameOrientationCache sameFrameAs)
        {
            _spacecraft = spacecraft;
            Plan = plan;
            Base = from.ToTdb();
            _end = to.ToTdb();
            bool backward = to < from;
            var window = backward ? new Window(_end, Base) : new Window(Base, _end);
            TimeArgument = PropagationTimeArgument.For(spacecraft.InitialOrbitalParameters.Observer);
            _duration = TimeArgument.Length(backward ? new Window(to, from) : new Window(from, to), window);

            var integrator = plan.Integrator;
            integrator.TimeArgument = TimeArgument;
            var rk78 = integrator as RK78Integrator;
            if (backward)
            {
                rk78!.Direction = -1.0;
            }

            var forces = plan.Forces;
            EphemerisCache = InjectEphemerisCache(window, forces.Forces, forces.Bodies, centralBody, frame, forces.Caches, null);
            OrientationCache = CreateFrameOrientationCache(window, centralBody, forces.Forces, forces.Caches, null,
                sameFrameAs);
            foreach (var force in forces.Forces)
            {
                integrator.AddForce(force);
            }

            if (plan.CovariancePropagation is { } requested)
            {
                // The options of a covariance are refused with Velocity-Verlet by the run that executes the plan, built first
                _variationalOptions = requested.ToVariationalOptions(rk78!.ForceList);
                _covariance = CreateCovarianceModel(spacecraft, epoch, _variationalOptions);
                EnableVariationalEquations(rk78, _variationalOptions);
            }

            _context = new ForceEvaluationContext(spacecraft.GetMassAtRunStart(), spacecraft.DragCoefficient,
                spacecraft.SolarRadiationCoefficient);
        }

        /// <summary>
        /// The run of <paramref name="options"/> from <paramref name="from"/> to <paramref name="to"/>, epochs in the scales
        /// they were given, of the state given at <paramref name="stateEpoch"/>, from which its covariance counts.
        /// </summary>
        /// <param name="spacecraft">The spacecraft.</param>
        /// <param name="options">The options.</param>
        /// <param name="scenarioBodies">The bodies of a scenario when the options list none; null for none.</param>
        /// <param name="caches">The caches of a batch; null for caches of its own.</param>
        /// <param name="stateEpoch">The epoch of the initial orbital parameters.</param>
        /// <param name="from">The start of the run.</param>
        /// <param name="to">Its end, before its start for a run back in time.</param>
        /// <param name="sameFrameAs">The orientation cache whose Earth's frame the run takes, that of the propagation it is
        /// a part of; null for that of the process.</param>
        internal static PlanlessRun Build(Spacecraft spacecraft, PropagationOptions options,
            IEnumerable<CelestialItem> scenarioBodies, PropagationCacheScope caches, in Time stateEpoch, in Time from,
            in Time to, PropagationFrameOrientationCache sameFrameAs = null)
        {
            // The window the settings are resolved for only says where the state is, the epoch its covariance counts from
            var epoch = stateEpoch.ToTdb();
            var plan = PlanOptions(new Window(epoch, TimeSpan.FromDays(1)), spacecraft, options, scenarioBodies, caches);
            return new PlanlessRun(spacecraft, plan, epoch, from, to, ResolveCentralBody(spacecraft),
                PropagationFrame(spacecraft.InitialOrbitalParameters), sameFrameAs);
        }

        /// <summary>The start of the run, a TDB label: the later end for a run back in time.</summary>
        internal Time Base { get; }

        internal OptionsPlan Plan { get; }

        internal PropagationTimeArgument TimeArgument { get; }

        internal PropagationEphemerisCache EphemerisCache { get; }

        internal PropagationFrameOrientationCache OrientationCache { get; }

        /// <summary>The checks of a run before it changes anything: the mass its forces divide by, and steps an array can
        /// hold.</summary>
        internal void RequireCanRun(string paramName)
        {
            RequirePositiveMass(_spacecraft, _context.TotalMass, Plan.Integrator.ForceList
                .Where(force => force.MassDivisor != null).Select(force => force.GetType().Name).Distinct().ToArray());
            RequireStorableSteps(paramName);
        }

        internal void RequireStorableSteps(string paramName) =>
            PropagatorBase.RequireStorableSteps(Plan.Integrator, _duration, paramName);

        /// <summary>
        /// What the run gives: its segment in the order of time, the dynamics that evaluate it (null in Velocity-Verlet), the
        /// position and velocity at its end, and the cumulative variational values there (null without them).
        /// </summary>
        internal readonly record struct Result(PropagationSegment Segment, PropagationDynamics Dynamics, Vector3 Position,
            Vector3 Velocity, double[] Y, double[] Q);

        /// <summary>
        /// Integrates the run from <paramref name="state"/>, at its base.
        /// </summary>
        /// <param name="state">The state, about the central body, in the frame of the propagation.</param>
        /// <param name="entryY">The cumulative Y at the base; null at the epoch of the state given.</param>
        /// <param name="entryQ">The cumulative Q at the base; null at the epoch of the state given.</param>
        /// <param name="syncRoot">The lock of the evaluations of the segment.</param>
        /// <param name="cancellationToken">Stops the run, at each accepted step.</param>
        internal Result Integrate(StateVector state, double[] entryY, double[] entryQ, object syncRoot,
            CancellationToken cancellationToken)
        {
            return IntegrateRun(Plan.Integrator, _context, state, Base, _end, _duration, TimeArgument, OrientationCache,
                _variationalOptions, _covariance, entryY, entryQ, syncRoot, _spacecraft.Name, cancellationToken);
        }
    }

    // One run without events, forwards or back in time as its integrator goes, and the dynamics that evaluate it
    private static PlanlessRun.Result IntegrateRun(Integrator integrator, in ForceEvaluationContext context, StateVector state,
        in Time from, in Time to, double duration, PropagationTimeArgument timeArgument,
        PropagationFrameOrientationCache orientationCache, VariationalOptions variationalOptions, CovarianceModel covariance,
        double[] entryY, double[] entryQ, object syncRoot, string ownerName, CancellationToken cancellationToken)
    {
        var rk78 = integrator as RK78Integrator;
        integrator.EvaluateForcesWith(context);
        integrator.Initialize(state);
        var variational = rk78?.VariationalEquations;
        if (variational != null)
        {
            if (entryY == null)
            {
                entryY = new double[variational.YLength];
                variational.SetIdentity(entryY);
                entryQ = new double[variational.CarriedCovarianceLength];
            }

            rk78.BeginVariationalSegment(context, entryY, entryQ, null);
        }

        PropagationSegment integrated;
        integrator.Cancellation = cancellationToken;
        try
        {
            using (Frame.UseOrientationCache(orientationCache?.Frame, orientationCache))
            {
                integrated = integrator.IntegrateSegment(state.Position, state.Velocity, from, duration).Segment;
                integrated.Context = context;
            }
        }
        finally
        {
            integrator.Cancellation = default;
        }

        var dynamics = rk78 == null
            ? null
            : new PropagationDynamics(rk78.ForceList, state.Observer, state.Frame, from, orientationCache?.Frame,
                orientationCache, variationalOptions, variational, covariance, syncRoot)
            {
                Integrator = rk78, TimeArgument = timeArgument, OwnerName = ownerName
            };
        var last = integrated.Steps[^1];
        double[] endY = null;
        double[] endQ = null;
        if (variational != null)
        {
            // The values stored at the end of the last step
            endY = new double[variational.YLength];
            endQ = new double[variational.CarriedCovarianceLength];
            dynamics.Evaluate(integrated, double.PositiveInfinity, endY, endQ);
        }

        var segment = to < from ? PropagationSegment.InOrderOfTime(integrated, to, duration) : integrated;
        return new PlanlessRun.Result(segment, dynamics, last.EndPosition, last.EndVelocity, endY, endQ);
    }

    /// <summary>
    /// The state transition matrix from <paramref name="state"/> back to <paramref name="start"/>, with the forces, the
    /// caches, the settings and the lock of <paramref name="dynamics"/>: a perturbed propagation of the non-linearity index of
    /// the conjunction analysis, whose encounter is before the epoch of the state. The caller holds the lock.
    /// </summary>
    internal static PropagationSolution PropagateBackward(StateVector state, in Time start, PropagationDynamics dynamics,
        in ForceEvaluationContext context, CovariancePropagationOptions options, CancellationToken cancellationToken)
    {
        var integrator = (RK78Integrator)dynamics.Integrator.WithSameSettings();
        integrator.TimeArgument = dynamics.TimeArgument;
        integrator.Direction = -1.0;
        foreach (var force in dynamics.Forces)
        {
            integrator.AddForce(force);
        }

        var variationalOptions = options.ToVariationalOptions(integrator.ForceList);
        EnableVariationalEquations(integrator, variationalOptions);
        var end = start.ToTdb();
        var result = IntegrateRun(integrator, context, state, state.Epoch, end,
            dynamics.TimeArgument.SecondsBetween(end, state.Epoch), dynamics.TimeArgument, dynamics.OrientationCache,
            variationalOptions, null, null, null, dynamics.SyncRoot, dynamics.OwnerName, cancellationToken);
        return new PropagationSolution
        {
            TimeArgument = dynamics.TimeArgument, Dynamics = result.Dynamics, Observer = state.Observer, Frame = state.Frame,
            CovariancePropagation = options, StateEpoch = state.Epoch, IsBackward = true
        }.With(result.Segment);
    }
}
