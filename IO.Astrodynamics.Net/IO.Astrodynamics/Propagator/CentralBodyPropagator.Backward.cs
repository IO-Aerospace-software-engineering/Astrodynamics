// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Propagator;

public partial class CentralBodyPropagator
{
    /// <summary>
    /// The run of <see cref="Body.Spacecraft.Spacecraft.PropagateBackward"/>: the initial orbit of
    /// <paramref name="spacecraft"/> carried back from its epoch to <paramref name="start"/>, with the forces, the caches,
    /// the time argument and the variational equations of a run forwards with the same options, in one segment.
    /// </summary>
    /// <remarks>
    /// Nothing is written on the spacecraft: its mass is that of the start of a run, its tanks full, given to the forces
    /// through their context, as an avoidance option does. RK7(8) runs with <see cref="RK78Integrator.Direction"/> -1, and
    /// the solution shows its segment in the order of time (<see cref="PropagationSegment.InOrderOfTime"/>).
    /// </remarks>
    internal static PropagationSolution PropagateBackward(Spacecraft spacecraft, in Time start, PropagationOptions options,
        CancellationToken cancellationToken)
    {
        options ??= PropagationOptions.Default;
        RequireBackward(spacecraft, start, options);

        // The settings and the inputs, by the rules of a run forwards; the window it is given only says where the state is,
        // the epoch the covariance is propagated from
        var orbit = spacecraft.InitialOrbitalParameters;
        var epoch = orbit.Epoch.ToTdb();
        var plan = PlanOptions(new Window(epoch, TimeSpan.FromDays(1)), spacecraft, options, null, null);
        var rk78 = (RK78Integrator)plan.Integrator;
        rk78.Direction = -1.0;

        var window = new Window(start.ToTdb(), epoch);
        var timeArgument = PropagationTimeArgument.For(orbit.Observer);
        double duration = timeArgument.Length(new Window(start, orbit.Epoch), window);
        rk78.TimeArgument = timeArgument;

        var centralBody = ResolveCentralBody(spacecraft);
        var state = StartState(InertialInitialOrbit(orbit, epoch), epoch).RelativeTo(centralBody, Aberration.None).ToStateVector();
        InjectEphemerisCache(window, plan.Forces.Forces, plan.Forces.Bodies, centralBody, state.Frame, null);
        var orientationCache = CreateFrameOrientationCache(window, centralBody, plan.Forces.Forces, null);
        foreach (var force in plan.Forces.Forces)
        {
            rk78.AddForce(force);
        }

        VariationalOptions variationalOptions = null;
        CovarianceModel covariance = null;
        if (plan.CovariancePropagation is { } requested)
        {
            variationalOptions = requested.ToVariationalOptions(rk78.ForceList);
            covariance = CreateCovarianceModel(spacecraft, epoch, variationalOptions);
            EnableVariationalEquations(rk78, variationalOptions);
        }

        var context = new ForceEvaluationContext(spacecraft.GetMassAtRunStart(), spacecraft.DragCoefficient,
            spacecraft.SolarRadiationCoefficient);
        RequirePositiveMass(spacecraft, context.TotalMass, rk78.ForceList.Where(force => force.MassDivisor != null)
            .Select(force => force.GetType().Name).Distinct().ToArray());
        RequireStorableSteps(rk78, duration, nameof(options));
        cancellationToken.ThrowIfCancellationRequested();

        rk78.EvaluateForcesWith(context);
        rk78.Initialize(state);
        var integrated = IntegrateBackward(rk78, state, duration, context, orientationCache, cancellationToken);

        var solution = new PropagationSolution { TimeArgument = timeArgument, Owner = spacecraft };
        solution.AddSegment(PropagationSegment.InOrderOfTime(integrated, window.StartDate, duration));
        solution.WindowEnd = window.EndDate;
        solution.Dynamics = new PropagationDynamics(rk78.ForceList, state.Observer, state.Frame, epoch,
            orientationCache?.Frame, orientationCache, variationalOptions, rk78.VariationalEquations, covariance)
        {
            Integrator = rk78, TimeArgument = timeArgument, OwnerName = spacecraft.Name
        };
        solution.Observer = state.Observer;
        solution.Frame = state.Frame;
        solution.CovariancePropagation = plan.CovariancePropagation ?? CovariancePropagationOptions.None;
        solution.Options = plan.Resolved;
        solution.CovarianceAbsence = plan.CovarianceAbsence;
        return solution;
    }

    // The segment of the run, from the state at its base to duration seconds before it
    private static PropagationSegment IntegrateBackward(RK78Integrator rk78, StateVector state, double duration,
        in ForceEvaluationContext context, PropagationFrameOrientationCache orientationCache,
        CancellationToken cancellationToken)
    {
        if (rk78.VariationalEquations is { } variational)
        {
            var identity = new double[variational.YLength];
            variational.SetIdentity(identity);
            rk78.BeginVariationalSegment(context, identity, new double[variational.CarriedCovarianceLength], null);
        }

        rk78.Cancellation = cancellationToken;
        try
        {
            using (Frame.UseOrientationCache(orientationCache?.Frame, orientationCache))
            {
                var segment = rk78.IntegrateSegment(state.Position, state.Velocity, state.Epoch, duration).Segment;
                segment.Context = context;
                return segment;
            }
        }
        finally
        {
            rk78.Cancellation = default;
        }
    }

    // What a run back in time refuses, and why, before anything is built
    private static void RequireBackward(Spacecraft spacecraft, in Time start, PropagationOptions options)
    {
        if (spacecraft.PlanHead != null)
        {
            throw new InvalidOperationException(
                $"{spacecraft.Name} has a plan of maneuvers, which does not go back in time: a burn is decided from the state " +
                "before it, the state sought here. Carry back a spacecraft without a plan, then give the plan to the " +
                "spacecraft built from the state found, and propagate it forwards.");
        }

        if (options.Integrator is not RK78IntegratorOptions)
        {
            throw new NotSupportedException(
                "A state is carried back in time by the RK7(8) integrator (RK78IntegratorOptions) only; the options give " +
                $"{options.Integrator.GetType().Name}.");
        }

        if (options.CovariancePropagation?.ProcessNoise != null)
        {
            throw new ArgumentException(
                "options.CovariancePropagation has a process noise, which does not go back in time: it adds uncertainty as " +
                "time passes, so going back it would have to remove some, and the result would no longer be a covariance. " +
                "Carry the covariance back without it.", nameof(options));
        }

        // As instants, then as the TDB labels the run integrates between, which can be one tick for two instants
        var epoch = spacecraft.InitialOrbitalParameters.Epoch;
        if (start >= epoch || start.ToTdb().DateTime >= epoch.ToTdb().DateTime)
        {
            throw new ArgumentException(
                $"The start, {start}, is not before the epoch of the state of {spacecraft.Name}, {epoch}: a state goes back " +
                $"to an earlier date. {nameof(Spacecraft.Propagate)} takes it to a later one.", nameof(start));
        }
    }
}
