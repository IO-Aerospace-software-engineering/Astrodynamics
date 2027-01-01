// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Matrix = IO.Astrodynamics.Math.Matrix;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// The invariant the shortened RK7(8) steps rest on (#956): the <see cref="AcceptedStep.StartAcceleration"/> of every
/// accepted step, computed during the run, is the acceleration the dynamics of the solution evaluates at the start of
/// that step afterwards, in the context of its segment, bit for bit. A state inside a step, the event bisection, the gate
/// evaluations, the covariance outputs and the replay of the variational equations take it as the first stage of their
/// step in place of an evaluation of the forces.
/// </summary>
public class StageZeroAccelerationTests
{
    private static readonly TimeSystem.Time Epoch = new(2025, 8, 25, 11, 55, 44, TimeScale.UTC);

    private readonly ITestOutputHelper _output;

    public StageZeroAccelerationTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    /// <summary>A LEO with degree 10, the Moon and the Sun, adaptive and fixed-step RK7(8), the TT time argument.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AdaptiveAndFixedStep_EveryStartAccelerationIsTheDynamics(bool fixedStep)
    {
        // Arrange
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch, GeopotentialModelParameters.Egm2008(10), gravitationalParameter: TestHelpers.EarthKernelGm);
        var orbit = new StateVector(new Vector3(5442162.5926801835, -4068949.8468206248, -13456.851447751518),
            new Vector3(2858.1975428173836, 3809.7859312745794, 6002.1266931226886), earth, Epoch, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(fixedStep ? -9562 : -9561, "SZA_LEO", 100.0, orbit);

        // Act
        var solution = Propagate(new Window(Epoch, Epoch.AddSeconds(3000.0)), spacecraft,
            Options(new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody }, fixedStep: fixedStep));

        // Assert
        Assert.Same(PropagationTimeArgument.Tt, solution.TimeArgument);
        AssertEveryStartAccelerationIsTheDynamics(solution);
    }

    /// <summary>
    /// Drag and SRP about the Earth, through the shadow: the steps that end at a shadow contact (#445) included. The LEO
    /// of <c>ShadowContactStepBoundaryTests</c>: 400 km, 51.6°, NRLMSISE-00, two passages of the shadow, eight contacts.
    /// </summary>
    [Fact]
    public void DragAndSrpWithContactCuts_EveryStartAccelerationIsTheDynamics()
    {
        // Arrange
        var start = new TimeSystem.Time(2021, 3, 20, 12, 0, 0, TimeScale.TDB);
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, start, GeopotentialModelParameters.Egm2008(10),
            new Nrlmsise00Model(SpaceWeather.Nominal), gravitationalParameter: TestHelpers.EarthKernelGm);
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, start);
        var orbit = new StateVector(new Vector3(6778137.0, 0.0, 0.0), new Vector3(0.0, 4751.0, 5993.0), earth, start,
            Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-9563, "SZA_DRAG_SRP", 100.0, orbit, sectionalArea: 10.0, dragCoefficient: 2.2,
            solarRadiationCoefficient: 1.5);
        var srp = new SolarRadiationPressure(spacecraft, new[] { earth, moon });

        // Act
        var solution = Propagate(new Window(start, start.AddHours(3.0)), spacecraft,
            Options(new CelestialItem[] { earth, moon }, drag: true, srp: true));

        // Assert
        int contacts = ContactsAtStepEnds(solution, srp);
        _output.WriteLine($"shadow contacts at a step end: {contacts}");
        Assert.Equal(8, contacts);
        AssertEveryStartAccelerationIsTheDynamics(solution);
    }

    /// <summary>
    /// Attitudes and impulses in one run: the segments that restart from the state at an event (the event bisection and
    /// the gates of the minimum epochs read states inside the steps before them).
    /// </summary>
    [Fact]
    public void ImpulsesAndAttitudes_EveryStartAccelerationIsTheDynamics()
    {
        // Arrange
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch, GeopotentialModelParameters.Egm2008(10),
            new EarthStandardAtmosphere(), gravitationalParameter: TestHelpers.EarthKernelGm);
        var orbit = new KeplerianElements(6778137.0, 0.002, 0.9, 0.3, 1.1, 0.2, earth, Epoch, Frames.Frame.ICRF)
            .ToStateVector();
        var spacecraft = new Spacecraft(-9564, "SZA_MAN", 1000.0, orbit, sectionalArea: 10.0, dragCoefficient: 2.2,
            solarRadiationCoefficient: 1.5);
        var engine = AddEngine(spacecraft);
        var minimum = new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB);
        spacecraft.SetManeuvers(
            new ProgradeAttitude(Epoch.AddSeconds(600.0), TimeSpan.FromSeconds(300.0), earth),
            new ApogeeHeightManeuver(7178137.0, engine, minimum, TimeSpan.FromSeconds(120.0), earth),
            new NadirAttitude(minimum, TimeSpan.FromSeconds(200.0), earth),
            new PerigeeHeightManeuver(6978137.0, engine, minimum, TimeSpan.Zero, earth));

        // Act
        var solution = Propagate(new Window(Epoch, Epoch.AddHours(4.0)), spacecraft,
            Options(new CelestialItem[] { earth, PlanetsAndMoons.MoonBody, Stars.SunBody }, drag: true, srp: true));

        // Assert
        Assert.Equal(4, spacecraft.ExecutedManeuvers.Count);
        Assert.True(solution.Segments.Count >= 3);
        AssertEveryStartAccelerationIsTheDynamics(solution);
    }

    /// <summary>
    /// An impulse at the end of the window: the last segment of zero length that holds the state after it (#575), its
    /// step of zero length included. A first run finds the burn, the second ends there.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImpulseAtTheWindowEnd_EveryStartAccelerationIsTheDynamics(bool fixedStep)
    {
        // Arrange
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, MinimumEpochGateTests.S, gravitationalParameter: TestHelpers.EarthKernelGm);
        var options = new PropagationOptions
        {
            Integrator = fixedStep
                ? new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(10.0) }
                : new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 },
            ThirdBodies = new CelestialItem[] { earth },
            CovariancePropagation = CovariancePropagationOptions.None
        };
        var probe = new Spacecraft(fixedStep ? -9566 : -9565, "SZA_PROBE", 1000.0,
            MinimumEpochGateTests.Orbit(earth, System.Math.PI));
        probe.SetManeuvers(new ApogeeHeightManeuver(8378137.0, AddEngine(probe), MinimumEpochGateTests.S, TimeSpan.Zero,
            earth));
        var burn = probe.Propagate(new Window(MinimumEpochGateTests.S, MinimumEpochGateTests.GateAtTt(3000.0)), options)
            .Segments[1].BaseEpoch;
        var spacecraft = new Spacecraft(fixedStep ? -9568 : -9567, "SZA_END", 1000.0,
            MinimumEpochGateTests.Orbit(earth, System.Math.PI));
        spacecraft.SetManeuvers(new ApogeeHeightManeuver(8378137.0, AddEngine(spacecraft), MinimumEpochGateTests.S,
            TimeSpan.Zero, earth));

        // Act
        var solution = Propagate(new Window(MinimumEpochGateTests.S, burn), spacecraft, options);

        // Assert
        var last = solution.Segments[^1];
        LabelAssert.Equal(burn, last.BaseEpoch);
        Assert.Equal(0.0, Assert.Single(last.Steps).StepSizeSeconds);
        AssertEveryStartAccelerationIsTheDynamics(solution);
    }

    /// <summary>SSB mode about the Earth, with SRP: the TDB time argument.</summary>
    [Fact]
    public void SsbMode_EveryStartAccelerationIsTheDynamics()
    {
        // Arrange
        var ssb = Barycenters.SolarSystemBarycenter;
        var earthState = PlanetsAndMoons.EarthBody.GetEphemeris(Epoch, ssb, Frames.Frame.ICRF, Aberration.None);
        double r0 = 7000000.0;
        double v0 = System.Math.Sqrt(PlanetsAndMoons.EarthBody.GM / r0);
        var orbit = new StateVector(earthState.Position + new Vector3(r0, 0.0, 0.0),
            earthState.Velocity + new Vector3(0.0, v0, 0.0), ssb, Epoch, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-9569, "SZA_SSB", 100.0, orbit, sectionalArea: 10.0,
            solarRadiationCoefficient: 1.5);

        // Act
        var solution = Propagate(new Window(Epoch, Epoch.AddSeconds(6000.0)), spacecraft,
            Options(new CelestialItem[] { Stars.SunBody, PlanetsAndMoons.EarthBody, PlanetsAndMoons.MoonBody },
                srp: true));

        // Assert
        Assert.Same(PropagationTimeArgument.Tdb, solution.TimeArgument);
        AssertEveryStartAccelerationIsTheDynamics(solution);
    }

    /// <summary>The covariance propagated with Φ and Ψ in the step control, NRLMSISE-00 drag and SRP.</summary>
    [Fact]
    public void CovarianceInTheStepControl_EveryStartAccelerationIsTheDynamics()
    {
        // Arrange
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch, GeopotentialModelParameters.Egm2008(10),
            new Nrlmsise00Model(SpaceWeather.Nominal), gravitationalParameter: TestHelpers.EarthKernelGm);
        double r0 = 6750000.0;
        double v0 = System.Math.Sqrt(earth.GM / r0);
        var orbit = new StateVector(new Vector3(r0, 0.0, 0.0), new Vector3(0.0, 0.01 * v0, v0), earth, Epoch,
            Frames.Frame.ICRF, Matrix.Diagonal(100.0, 100.0, 100.0, 0.01, 0.01, 0.01));
        var spacecraft = new Spacecraft(-9570, "SZA_COV", 100.0, orbit, sectionalArea: 10.0, dragCoefficient: 2.2,
            solarRadiationCoefficient: 1.5);

        // Act
        var solution = Propagate(new Window(Epoch, Epoch.AddSeconds(3000.0)), spacecraft,
            Options(new CelestialItem[] { earth, PlanetsAndMoons.MoonBody, Stars.SunBody }, drag: true, srp: true,
                covariance: new CovariancePropagationOptions
                {
                    Mode = CovariancePropagationMode.Covariance, IncludeInStepControl = true,
                    ConsiderParameters = new ConsiderParameters(dragCoefficientSigma: 0.2,
                        reflectivityCoefficientSigma: 0.1)
                }));

        // Assert
        Assert.NotNull(solution.Dynamics.Covariance);
        AssertEveryStartAccelerationIsTheDynamics(solution);
    }

    /// <summary>
    /// An integrator that evaluates the forces of a propagation with the context of another spacecraft
    /// (<c>EvaluateForcesWith</c>), as an avoidance option (<c>PropagationForceModel.NewIntegrator</c>) and the
    /// perturbed propagations of the non-linearity index (the integrator of the dynamics, with the state transition
    /// matrix) build it: a lighter spacecraft than the one the forces were built for, so that drag and SRP read the mass
    /// of the context.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIntegratorThatEvaluatesTheForcesWithAContext_EveryStartAccelerationIsTheDynamics(bool nonlinearityIndex)
    {
        // Arrange
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch, GeopotentialModelParameters.Egm2008(10),
            new EarthStandardAtmosphere(), gravitationalParameter: TestHelpers.EarthKernelGm);
        double r0 = 6800000.0;
        double v0 = System.Math.Sqrt(earth.GM / r0);
        var orbit = new StateVector(new Vector3(r0, 0.0, 0.0), new Vector3(0.0, v0, 0.0), earth, Epoch, Frames.Frame.ICRF);
        var nominal = new Spacecraft(nonlinearityIndex ? -9572 : -9571, "SZA_NOMINAL", 100.0, orbit, sectionalArea: 10.0,
            dragCoefficient: 2.2, solarRadiationCoefficient: 1.5);
        var nominalSolution = Propagate(new Window(Epoch, Epoch.AddSeconds(6000.0)), nominal,
            Options(new CelestialItem[] { earth, PlanetsAndMoons.MoonBody, Stars.SunBody }, drag: true, srp: true));
        var start = Epoch.AddSeconds(1000.0);
        var state = nominalSolution.GetStateVector(start);
        var trialState = new StateVector(state.Position, state.Velocity + new Vector3(0.0, 0.1, 0.0), state.Observer,
            start, state.Frame);
        var trial = new Spacecraft(nonlinearityIndex ? -9574 : -9573, "SZA_TRIAL", 60.0, trialState, sectionalArea: 10.0,
            dragCoefficient: 2.4, solarRadiationCoefficient: 1.2);
        var window = new Window(start, Epoch.AddSeconds(6000.0));

        // Act
        PropagationSolution solution;
        if (nonlinearityIndex)
        {
            var dynamics = nominalSolution.Dynamics;
            var integrator = dynamics.Integrator.WithSameSettings();
            integrator.EvaluateForcesWith(ForceEvaluationContext.FromSpacecraft(trial));
            foreach (var force in dynamics.Forces)
            {
                integrator.AddForce(force);
            }

            solution = PropagateWith(window, trial, integrator, new CovariancePropagationOptions(),
                dynamics.OrientationCache, dynamics.SyncRoot);
        }
        else
        {
            var forceModel = nominal.LastForceModel;
            lock (forceModel.SyncRoot)
            {
                solution = PropagateWith(window, trial,
                    forceModel.NewIntegrator(ForceEvaluationContext.FromSpacecraft(trial)), null,
                    forceModel.OrientationCache, forceModel.SyncRoot);
            }
        }

        // Assert
        AssertEveryStartAccelerationIsTheDynamics(solution);
    }

    // Every accepted step of every segment: its stored start acceleration against the dynamics' evaluation at its start
    private void AssertEveryStartAccelerationIsTheDynamics(PropagationSolution solution)
    {
        var dynamics = solution.Dynamics;
        Assert.NotNull(dynamics);
        int count = 0;
        foreach (var segment in solution.Segments)
        {
            for (int k = 0; k < segment.Steps.Count; k++)
            {
                var stored = segment.Steps[k].StartAcceleration;
                var evaluated = dynamics.EvaluateStartAcceleration(segment, k);
                Assert.Equal(BitConverter.DoubleToInt64Bits(stored.X), BitConverter.DoubleToInt64Bits(evaluated.X));
                Assert.Equal(BitConverter.DoubleToInt64Bits(stored.Y), BitConverter.DoubleToInt64Bits(evaluated.Y));
                Assert.Equal(BitConverter.DoubleToInt64Bits(stored.Z), BitConverter.DoubleToInt64Bits(evaluated.Z));
                count++;
            }
        }

        _output.WriteLine($"{solution.Segments.Count} segments, {count} accepted steps, each bit for bit");
        Assert.True(count > 0);
    }

    private static PropagationSolution Propagate(in Window window, Spacecraft spacecraft, PropagationOptions options) =>
        new CentralBodyPropagator(window, spacecraft, options).Propagate();

    // The switching functions of the shadow (#445) whose sign differs between the two ends of an accepted step
    private static int ContactsAtStepEnds(PropagationSolution solution, ForceBase srp)
    {
        var values = new double[srp.SwitchingFunctionCount];
        var state = new StateVector(Vector3.Zero, Vector3.Zero, solution.Observer, solution.Segments[0].BaseEpoch,
            solution.Frame);

        bool[] Signs(PropagationSegment segment, in Vector3 position, double t)
        {
            Integrator.UpdateStateVector(state, position, Vector3.Zero,
                solution.TimeArgument.EpochAt(segment.BaseEpoch, t));
            srp.EvaluateSwitchingFunctions(state, values);
            return values.Select(v => v > 0.0).ToArray();
        }

        int contacts = 0;
        foreach (var segment in solution.Segments)
        {
            foreach (var step in segment.Steps)
            {
                var start = Signs(segment, step.StartPosition, step.CumulativeTime);
                var end = Signs(segment, step.EndPosition, step.CumulativeTime + step.StepSizeSeconds);
                contacts += start.Zip(end).Count(pair => pair.First != pair.Second);
            }
        }

        return contacts;
    }

    private static PropagationSolution PropagateWith(in Window window, Spacecraft spacecraft, Integrator integrator,
        CovariancePropagationOptions covariance, PropagationFrameOrientationCache orientationCache, object syncRoot)
    {
        lock (syncRoot)
        {
            return new CentralBodyPropagator(window, spacecraft, integrator, covariance, orientationCache,
                syncRoot).Propagate();
        }
    }

    private static PropagationOptions Options(IReadOnlyList<CelestialItem> thirdBodies, bool drag = false,
        bool srp = false, bool fixedStep = false, CovariancePropagationOptions covariance = null) => new()
    {
        Integrator = fixedStep
            ? new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(30.0) }
            : new RK78IntegratorOptions
            {
                AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11, InitialStep = TimeSpan.FromSeconds(60.0),
                MinStep = TimeSpan.FromMilliseconds(1.0), MaxStep = TimeSpan.FromSeconds(300.0)
            },
        ThirdBodies = thirdBodies,
        AtmosphericDrag = drag,
        SolarRadiationPressure = srp,
        CovariancePropagation = covariance ?? CovariancePropagationOptions.None
    };

    private static Engine AddEngine(Spacecraft spacecraft)
    {
        var tank = spacecraft.AddFuelTank(new FuelTank("ft", 1000.0, 1000.0));
        return spacecraft.AddEngine(new Engine("eng", 300.0, 10.0, tank));
    }
}
