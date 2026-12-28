// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Threading;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Propagator;

public partial class CentralBodyPropagator
{
    /// <summary>
    /// The run of <see cref="Body.Spacecraft.Spacecraft.PropagateBackward"/>: the initial orbit of
    /// <paramref name="spacecraft"/> carried back from its epoch to <paramref name="start"/> (<see cref="PlanlessRun"/>).
    /// </summary>
    internal static PropagationSolution PropagateBackward(Spacecraft spacecraft, in Time start, PropagationOptions options,
        CancellationToken cancellationToken)
    {
        options ??= PropagationOptions.Default;
        RequireBackward(spacecraft, start, options);

        // The settings and the inputs, by the rules of a run forwards
        var orbit = spacecraft.InitialOrbitalParameters;
        var run = PlanlessRun.Build(spacecraft, options, null, null, orbit.Epoch, orbit.Epoch, start);
        run.RequireCanRun(nameof(options));
        cancellationToken.ThrowIfCancellationRequested();

        var state = GivenState(spacecraft, run.Base);
        var result = run.Integrate(state, null, null, new object(), cancellationToken);
        return new PropagationSolution
        {
            TimeArgument = run.TimeArgument,
            Owner = spacecraft,
            IsBackward = true,
            StateEpoch = run.Base,
            WindowEnd = run.Base,
            Dynamics = result.Dynamics,
            Observer = state.Observer,
            Frame = state.Frame,
            CovariancePropagation = run.Plan.CovariancePropagation ?? CovariancePropagationOptions.None,
            Options = run.Plan.Resolved,
            CovarianceAbsence = run.Plan.CovarianceAbsence
        }.With(result.Segment);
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

        RequireBackwardIntegrator(options);
        RequireNoProcessNoise(options);

        // As instants, then as the TDB labels the run integrates between, which can be one tick for two instants
        var epoch = spacecraft.InitialOrbitalParameters.Epoch;
        if (start >= epoch || start.ToTdb().DateTime >= epoch.ToTdb().DateTime)
        {
            throw new ArgumentException(
                $"The start, {start}, is not before the epoch of the state of {spacecraft.Name}, {epoch}: a state goes back " +
                $"to an earlier date. {nameof(Spacecraft.Propagate)} takes it to a later one.", nameof(start));
        }
    }

    // Of the integrators of the library, RK7(8) alone goes back in time
    private static void RequireBackwardIntegrator(PropagationOptions options)
    {
        if (options.Integrator is not RK78IntegratorOptions)
        {
            throw new NotSupportedException(
                "A state is carried back in time by the RK7(8) integrator (RK78IntegratorOptions) only; the options give " +
                $"{options.Integrator.GetType().Name}.");
        }
    }

    private static void RequireNoProcessNoise(PropagationOptions options)
    {
        if (options.CovariancePropagation?.ProcessNoise != null)
        {
            throw new ArgumentException(
                "options.CovariancePropagation has a process noise, which does not go back in time: it adds uncertainty as " +
                "time passes, so going back it would have to remove some, and the result would no longer be a covariance. " +
                "Carry the covariance back without it.", nameof(options));
        }
    }
}
