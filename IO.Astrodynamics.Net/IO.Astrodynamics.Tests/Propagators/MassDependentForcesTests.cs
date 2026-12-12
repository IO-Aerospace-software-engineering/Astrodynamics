// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.MonteCarlo;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// A spacecraft of total mass 0 at the start of its run, propagated with a force that divides by its mass (drag, solar,
/// albedo or thermal radiation pressure), is refused with <see cref="InvalidOperationException"/> before anything changes,
/// on every run path (#813, step 10 of #850). Before, the area over a mass of 0 made the acceleration infinite: an RK7(8)
/// run failed in its integration with an <see cref="ArgumentOutOfRangeException"/> naming <c>seconds</c>, after the
/// re-arm, and a Velocity-Verlet run ran to its end and stored NaN states from its first step on (measured on main
/// 0f2b682 with drag and with solar radiation pressure). A mass of 0 stays legal without those forces.
/// </summary>
public class MassDependentForcesTests
{
    private static readonly TimeSystem.Time Start = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
    private static readonly Window Window = new(Start, Start.AddSeconds(120.0));
    private static readonly TimeSpan Output = TimeSpan.FromSeconds(60.0);

    private static int _nextId = -813000;

    public MassDependentForcesTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    // An Earth of its own with an atmosphere, an albedo and thermal properties, so that each force can be built about it
    private static CelestialBody NewEarth() => new(PlanetsAndMoons.Earth, atmosphericModel: new EarthStandardAtmosphere(),
        albedo: 0.3, thermalEffectiveTemperature: 254.0, thermalEmissivity: 0.95);

    private static Spacecraft NewSpacecraft(CelestialItem observer, double mass, Vector3? offset = null,
        Vector3? velocityOffset = null)
    {
        int id = System.Threading.Interlocked.Decrement(ref _nextId);
        var orbit = new StateVector((offset ?? Vector3.Zero) + new Vector3(6778137.0, 0.0, 0.0),
            (velocityOffset ?? Vector3.Zero) + new Vector3(0.0, 7668.0, 0.0), observer, Start, Frames.Frame.ICRF);
        return new Spacecraft(id, "MASS" + -id, mass, orbit, 3000.0, new Clock("mass" + -id, 65536), 10.0);
    }

    private static IntegratorOptions IntegratorOptions(string kind) => kind == "RK"
        ? RK78IntegratorOptions.Default
        : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10.0) };

    private static PropagationOptions Options(string kind, string force) => new()
    {
        Integrator = IntegratorOptions(kind),
        AtmosphericDrag = force == "drag",
        SolarRadiationPressure = force == "srp",
        AlbedoRadiationPressure = force == "albedo",
        ThermalRadiationPressure = force == "thermal",
        CovariancePropagation = CovariancePropagationOptions.None
    };

    private static ForceBase Force(string force, Spacecraft spacecraft, CelestialBody earth) => force switch
    {
        "drag" => new AtmosphericDrag(spacecraft, earth),
        "srp" => new SolarRadiationPressure(spacecraft, [earth]),
        "albedo" => new AlbedoRadiationPressure(spacecraft, earth),
        _ => new ThermalRadiationPressure(spacecraft, earth)
    };

    // A state stored by hand before the run: the re-arm drops it, so a run refused before anything changes keeps it
    private static void StoreAState(Spacecraft spacecraft) =>
        spacecraft.AddPropagatedStates(spacecraft.InitialOrbitalParameters.ToStateVector());

    private static void AssertUntouched(Spacecraft spacecraft)
    {
        Assert.Single(spacecraft.PropagatedStates);
        Assert.Null(spacecraft.LastPropagation);
    }

    private static Func<PropagationSolution> Run(string path, string kind, string force, Spacecraft spacecraft,
        CelestialBody earth)
    {
        switch (path)
        {
            case "Spacecraft.Propagate":
                return () => spacecraft.Propagate(Window, Options(kind, force));
            case "CentralBodyPropagator":
            {
                var propagator = new CentralBodyPropagator(Window, spacecraft, Options(kind, force));
                return () => propagator.Propagate();
            }
            default:
            {
                // An integrator that holds its forces, the gravitation of the Earth and the force of the case
                Integrator integrator = kind == "RK" ? new RK78Integrator() : new VVIntegrator(TimeSpan.FromSeconds(10.0));
                integrator.AddForce(new GravitationalAcceleration(earth));
                integrator.AddForce(Force(force, spacecraft, earth));
                var propagator = new CentralBodyPropagator(Window, spacecraft, integrator);
                return () => propagator.Propagate();
            }
        }
    }

    public static IEnumerable<object[]> Cases() =>
        from path in new[] { "Spacecraft.Propagate", "CentralBodyPropagator", "Integrator" }
        from kind in new[] { "RK", "VV" }
        from force in new[] { "drag", "srp", "albedo", "thermal" }
        select new object[] { path, kind, force };

    /// <summary>
    /// A dry mass of 0 without tank or payload: every path, both integrators and each force that divides by the mass
    /// refuse the run with <see cref="InvalidOperationException"/> naming the spacecraft, the mass and the force, before
    /// the re-arm, so that the state stored before the run is still there.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void AMassOf0_WithAForceThatDividesByIt_Throws_BeforeAnythingChanges(string path, string kind, string force)
    {
        // Arrange
        var earth = NewEarth();
        var spacecraft = NewSpacecraft(earth, 0.0);
        var run = Run(path, kind, force, spacecraft, earth);
        StoreAState(spacecraft);

        // Act
        var exception = Record.Exception(() => run());

        // Assert
        var refused = Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains(spacecraft.Name, refused.Message);
        Assert.Contains("mass", refused.Message);
        AssertUntouched(spacecraft);
    }

    /// <summary>
    /// The same in SSB mode, the drag of a listed Earth with an atmosphere on a spacecraft about the solar system
    /// barycentre.
    /// </summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void AMassOf0_InSsbMode_WithDrag_Throws_BeforeAnythingChanges(string kind)
    {
        // Arrange
        var earth = NewEarth();
        var ssb = Barycenters.SolarSystemBarycenter;
        var earthState = earth.GetGeometricStateRelativeTo(Start, ssb);
        var spacecraft = NewSpacecraft(ssb, 0.0, earthState.Position, earthState.Velocity);
        var options = Options(kind, "drag") with { ThirdBodies = [earth] };
        StoreAState(spacecraft);

        // Act
        var exception = Record.Exception(() => spacecraft.Propagate(Window, options));

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        AssertUntouched(spacecraft);
    }

    /// <summary>
    /// An integrator that evaluates its forces with a context (internal <c>EvaluateForcesWith</c>: the propagation of an
    /// avoidance option, of the non-linearity index) is checked against the mass of that context, which its forces read in
    /// the integration, and against the mass of the run's spacecraft, which the RK7(8) solution records for its dense
    /// output (the library's callers give both the same mass): either of them 0 is refused, both above 0 run.
    /// </summary>
    [Theory]
    [InlineData("RK", 0.0, 100.0, false)]
    [InlineData("VV", 0.0, 100.0, false)]
    [InlineData("RK", 100.0, 0.0, false)]
    [InlineData("VV", 100.0, 0.0, false)]
    [InlineData("RK", 100.0, 100.0, true)]
    [InlineData("VV", 100.0, 100.0, true)]
    public void AnIntegratorWithAContext_IsCheckedAgainstTheMassOfItsContext(string kind, double contextMass,
        double spacecraftMass, bool propagated)
    {
        // Arrange
        var earth = NewEarth();
        var spacecraft = NewSpacecraft(earth, spacecraftMass);
        Integrator integrator = kind == "RK" ? new RK78Integrator() : new VVIntegrator(TimeSpan.FromSeconds(10.0));
        integrator.AddForce(new GravitationalAcceleration(earth));
        integrator.AddForce(new AtmosphericDrag(spacecraft, earth));
        integrator.EvaluateForcesWith(new ForceEvaluationContext(contextMass, 2.2, 1.0));
        var propagator = new CentralBodyPropagator(Window, spacecraft, integrator);

        // Act
        var exception = Record.Exception(() => propagator.Propagate());

        // Assert
        if (propagated)
        {
            Assert.Null(exception);
            Assert.All(spacecraft.LastPropagation.Sample(Window, Output), state => Assert.True(double.IsFinite(state.Position.Magnitude())));
        }
        else
        {
            Assert.IsType<InvalidOperationException>(exception);
            Assert.False(spacecraft.IsPropagated);
        }
    }

    /// <summary>A mass of 0 without a force that divides by it is propagated, on both integrators.</summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void AMassOf0_WithoutAForceThatDividesByIt_IsPropagated(string kind)
    {
        // Arrange
        var earth = NewEarth();
        var spacecraft = NewSpacecraft(earth, 0.0);

        // Act
        var solution = spacecraft.Propagate(Window, Options(kind, "none"));

        // Assert
        Assert.NotNull(solution);
        Assert.True(spacecraft.IsPropagated);
        Assert.All(spacecraft.LastPropagation.Sample(Window, Output), state => Assert.True(double.IsFinite(state.Position.Magnitude())));
    }

    /// <summary>
    /// The mass is the mass the run starts with: a dry mass of 0 with a tank of fuel or a payload is propagated with drag;
    /// a tank that starts empty leaves the mass at 0 and is refused.
    /// </summary>
    [Theory]
    [InlineData("RK", "tank", true)]
    [InlineData("VV", "tank", true)]
    [InlineData("RK", "payload", true)]
    [InlineData("VV", "payload", true)]
    [InlineData("RK", "empty tank", false)]
    [InlineData("VV", "empty tank", false)]
    public void TheMassAtTheStartOfTheRun_IsChecked(string kind, string component, bool propagated)
    {
        // Arrange
        var earth = NewEarth();
        var spacecraft = NewSpacecraft(earth, 0.0);
        switch (component)
        {
            case "tank":
                spacecraft.AddFuelTank(new FuelTank("ft" + spacecraft.NaifId, 100.0, 50.0));
                break;
            case "payload":
                spacecraft.AddPayload(new Payload("pl" + spacecraft.NaifId, 50.0));
                break;
            default:
                spacecraft.AddFuelTank(new FuelTank("ft" + spacecraft.NaifId, 100.0, 0.0));
                break;
        }

        // Act
        var exception = Record.Exception(() => spacecraft.Propagate(Window, Options(kind, "drag")));

        // Assert
        if (propagated)
        {
            Assert.Null(exception);
            Assert.True(spacecraft.IsPropagated);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(exception);
            Assert.False(spacecraft.IsPropagated);
        }
    }

    /// <summary>
    /// <see cref="Scenario.Simulate"/> refuses before anything runs: its star and its first spacecraft, of a mass above 0,
    /// are not propagated, and the scenario is not simulated.
    /// </summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void Scenario_ASpacecraftOfMass0_WithDrag_Throws_BeforeAnythingRuns(string kind)
    {
        // Arrange
        var earth = NewEarth();
        var scenario = new Scenario("mass813" + kind, new IO.Astrodynamics.Mission.Mission("mass813" + kind), Window);
        var star = new Star(5, "MASSSTAR" + kind, 1e30, "spec", 2, 0.3792,
            IO.Astrodynamics.Coordinates.Equatorial.FromRightAscensionDeclination(1.0, 1.0, Start), 0.1, 0.1, 0, 0, 0, 0,
            Start);
        scenario.AddStar(star);
        var heavy = NewSpacecraft(earth, 100.0);
        var empty = NewSpacecraft(earth, 0.0);
        scenario.AddSpacecraft(heavy);
        scenario.AddSpacecraft(empty);

        // Act
        var exception = Record.Exception(() => scenario.Simulate(Options(kind, "drag")));

        // Assert
        var refused = Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains(empty.Name, refused.Message);
        Assert.False(star.IsPropagated);
        Assert.False(heavy.IsPropagated);
        Assert.False(empty.IsPropagated);
        Assert.False(scenario.IsSimulated);
    }

    /// <summary>
    /// A kernel-backed spacecraft, of mass 0 by default, takes no run: <see cref="Scenario.Simulate"/> leaves it to its own
    /// refusal, "Cannot propagate a kernel-backed spacecraft.", not the mass check, whose advice would only lead to it.
    /// </summary>
    [Fact]
    public void Scenario_AKernelBackedSpacecraft_KeepsItsOwnRefusal()
    {
        // Arrange
        TestKernels.EnsureLro();
        // An epoch the LRO kernels cover (that of WindowSearchAngleGuardTests)
        var epoch = TimeSystem.Time.CreateTdb(755870700.0);
        var window = new Window(epoch, epoch.AddSeconds(120.0));
        var scenario = new Scenario("mass813lro", new IO.Astrodynamics.Mission.Mission("mass813lro"), window);
        var lro = new Spacecraft(-85, "LRO", epoch: epoch);
        scenario.AddSpacecraft(lro);

        // Act
        var exception = Record.Exception(() => scenario.Simulate(Options("RK", "drag")));

        // Assert
        Assert.Equal(0.0, lro.GetTotalMass());
        var refused = Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("kernel-backed", refused.Message);
        Assert.False(scenario.IsSimulated);
    }

    /// <summary>
    /// A batch reports the refusal as the error of the task of mass 0, its spacecraft untouched; its other task is
    /// propagated.
    /// </summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void Batch_TheTaskOfMass0_FailsAlone(string kind)
    {
        // Arrange
        var earth = NewEarth();
        var heavy = NewSpacecraft(earth, 100.0);
        var empty = NewSpacecraft(earth, 0.0);
        StoreAState(empty);

        // Act
        var batch = BatchPropagator.Propagate(new[]
        {
            new PropagationTask(heavy, Window, Options(kind, "srp")), new PropagationTask(empty, Window, Options(kind, "srp"))
        });

        // Assert
        Assert.True(batch.Results[0].Succeeded);
        Assert.IsType<InvalidOperationException>(batch.Results[1].Error);
        AssertUntouched(empty);
    }

    /// <summary>
    /// A Monte Carlo campaign whose template has a mass of 0 at the start of its run, with drag, throws before anything is
    /// sampled: before, each run failed inside the batch and the campaign returned no statistics and no reason.
    /// </summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void MonteCarlo_ATemplateOfMass0_WithDrag_Throws_BeforeAnythingIsSampled(string kind)
    {
        // Arrange
        var earth = NewEarth();
        int id = System.Threading.Interlocked.Decrement(ref _nextId);
        var orbit = new StateVector(new Vector3(6778137.0, 0.0, 0.0), new Vector3(0.0, 7668.0, 0.0), earth, Start,
            Frames.Frame.ICRF, IO.Astrodynamics.Math.Matrix.Diagonal(100.0, 100.0, 100.0, 1e-4, 1e-4, 1e-4));
        var template = new Spacecraft(id, "MASS" + -id, 0.0, orbit, 3000.0, new Clock("mass" + -id, 65536), 10.0);
        var config = new MonteCarloConfiguration
        {
            StatisticsStep = TimeSpan.FromSeconds(60.0),
            RunCount = 3, Seed = 1, TemplateSpacecraft = template, Window = Window, BaseNaifId = id - 100000,
            Propagation = Options(kind, "drag")
        };
        var reports = new List<BatchProgress>();

        // Act
        var exception = Record.Exception(() =>
            MonteCarloPropagator.Propagate(config, new Progress<BatchProgress>(reports.Add)));

        // Assert
        var refused = Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains(template.Name, refused.Message);
        Assert.Empty(reports);
    }
}
