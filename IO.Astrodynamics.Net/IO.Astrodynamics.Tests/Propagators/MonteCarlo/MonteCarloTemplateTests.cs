// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.MonteCarlo;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Propagators.MonteCarlo;

/// <summary>
/// The spacecraft of a Monte Carlo run is the template's physical model (#795): its total mass (dry, fuel, payloads and
/// child, the mass drag and SRP act on), its area and coefficients, its body axes, hard-body radius and COSPAR id. A run
/// from the nominal state is the template propagated from that state, bit for bit, under both integrators. Before the
/// fix the run took the dry mass alone: 49.42 m apart after 3 h with drag, a template of 1000 kg dry and 1000 kg of fuel
/// (the probe of #795, Linux, RK7(8)). The NAIF ids of the class: -8950 to -8960.
/// </summary>
public class MonteCarloTemplateTests
{
    // A block of NAIF ids no other test of the project uses: -8950 to -8960
    private const int FirstId = -8950;
    private const string CosparId = "2024-001A";
    private const double HardBodyRadius = 3.0;

    private static readonly TimeSystem.Time Epoch = TimeSystem.Time.J2000Tdb;
    private static readonly Window ThreeHours = new(Epoch, Epoch.AddHours(3.0));

    // A right-handed body frame other than the default one: +X front, −Y right, +Z up
    private static readonly Vector3 Front = Vector3.VectorX;
    private static readonly Vector3 Right = Vector3.VectorY.Inverse();
    private static readonly Vector3 Up = Vector3.VectorZ;

    public MonteCarloTemplateTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    // r0 = 6800 km in ICRF about the Earth, 1.01 times the circular speed: the perigee at the start (the orbit of #795)
    private static StateVector Orbit(CelestialBody earth, Matrix? covariance)
    {
        double r0 = 6800000.0;
        return new StateVector(new Vector3(r0, 0.0, 0.0), new Vector3(0.0, 1.01 * System.Math.Sqrt(earth.GM / r0), 0.0),
            earth, Epoch, Frames.Frame.ICRF, covariance);
    }

    /// <summary>
    /// A template of 1000 kg dry, two tanks of 600 and 400 kg, an engine, a payload of 200 kg and, when asked, a child of
    /// 300 kg dry with a tank of 50 kg; its maximum operating mass, 1500 kg, below its total mass (informational, checked
    /// against the dry mass only); 10 m², 25 m² for the radiation, Cd 2.2, Cr 1.5, its own body axes, a hard-body radius and a COSPAR id.
    /// </summary>
    private static Spacecraft Template(int id, bool withChild, out Engine engine)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var template = new Spacecraft(id, $"MCT{-id}", 1000.0,
            Orbit(earth, Matrix.Diagonal(100.0, 100.0, 100.0, 1e-2, 1e-2, 1e-2)), 1500.0,
            new Clock($"mctclk{-id}", 65536), sectionalArea: 10.0, dragCoefficient: 2.2, cosparId: CosparId,
            solarRadiationCoefficient: 1.5, bodyFront: Front, bodyRight: Right, bodyUp: Up, hardBodyRadius: HardBodyRadius,
            solarRadiationArea: 25.0);
        var tank = template.AddFuelTank(new FuelTank($"mctft{-id}a", 600.0, 600.0));
        template.AddFuelTank(new FuelTank($"mctft{-id}b", 400.0, 400.0));
        engine = template.AddEngine(new Engine($"mcteng{-id}", 300.0, 10.0, tank));
        template.AddPayload(new Payload($"mctpl{-id}", 200.0));
        if (withChild)
        {
            var child = new Spacecraft(id - 1, $"MCT{-(id - 1)}", 300.0, Orbit(earth, null));
            child.AddFuelTank(new FuelTank($"mctft{-(id - 1)}", 50.0, 50.0));
            template.SetChild(child);
        }

        return template;
    }

    private static MonteCarloConfiguration Configuration(Spacecraft template, string integrator) => new()
    {
        StatisticsStep = TimeSpan.FromSeconds(60.0),
        RunCount = 2, Seed = 795, TemplateSpacecraft = template, Window = ThreeHours,
        BaseNaifId = template.NaifId - 100000,
        Propagation = new PropagationOptions
        {
            Integrator = integrator == "RK"
                ? RK78IntegratorOptions.Default
                : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10.0) },
            ThirdBodies = [Stars.SunBody, PlanetsAndMoons.MoonBody],
            AtmosphericDrag = true,
            SolarRadiationPressure = true,
            CovariancePropagation = CovariancePropagationOptions.None
        }
    };

    // The run of the campaign from the nominal state of the template
    private static PropagationResult RunFromTheNominalState(MonteCarloConfiguration config)
    {
        var nominal = config.TemplateSpacecraft.InitialOrbitalParameters.ToStateVector();
        var run = MonteCarloPropagator.PropagateRuns(config, nominal, [nominal], 0).Results.Single();
        Assert.True(run.Succeeded, run.Error?.ToString());
        return run;
    }

    // The two solutions every 60 s over the window (PropagationSolution.Sample, #955), bit for bit
    private static void AssertSameStates(PropagationSolution expected, PropagationSolution actual)
    {
        var step = TimeSpan.FromSeconds(60.0);
        var expectedStates = expected.Sample(expected.Window, step);
        var actualStates = actual.Sample(expected.Window, step);
        Assert.Equal(expectedStates.Count, actualStates.Count);
        for (int i = 0; i < expectedStates.Count; i++)
        {
            LabelAssert.Equal(expectedStates[i].Epoch, actualStates[i].Epoch);
            Assert.Equal(expectedStates[i].Position, actualStates[i].Position);
            Assert.Equal(expectedStates[i].Velocity, actualStates[i].Velocity);
        }
    }

    /// <summary>
    /// The probe of #795 as a test: a run from the nominal state, with drag and SRP, against the template propagated from
    /// that state with the same settings, a template with tanks, a payload and a child.
    /// </summary>
    [Theory]
    [InlineData("RK", FirstId)]
    [InlineData("VV", FirstId - 2)]
    public void ARunFromTheNominalState_IsTheTemplatePropagated(string integrator, int id)
    {
        // Arrange
        var config = Configuration(Template(id, withChild: true, out _), integrator);

        // Act
        var run = RunFromTheNominalState(config);
        var template = config.TemplateSpacecraft.Propagate(ThreeHours, config.Propagation);

        // Assert: every state every 60 s, bit for bit
        AssertSameStates(template, run.Solution);
    }

    /// <summary>
    /// A template whose plan burnt fuel before it was cleared, with a child whose own plan burnt fuel too: the template's
    /// next propagation refuels its own tanks, not the child's, so the run takes the mass of the template's full tanks
    /// and of the child as it is, which is the mass the template is propagated with.
    /// </summary>
    [Theory]
    [InlineData("RK", FirstId - 4)]
    [InlineData("VV", FirstId - 6)]
    public void ATemplateWhoseTanksABurnDrew_RunsWithItsOwnTanksFull(string integrator, int id)
    {
        // Arrange: an apogee raise at the next perigee, 1.6 h after the start, for the template and for its child, then
        // both plans cleared
        var template = Template(id, withChild: true, out var engine);
        var child = template.Child;
        var childEngine = child.AddEngine(new Engine($"mcteng{-(id - 1)}", 300.0, 10.0, child.FuelTanks.Single()));
        var config = Configuration(template, integrator);
        template.SetManeuvers(new ApogeeHeightManeuver(8378137.0, engine, Epoch.AddMinutes(10.0), TimeSpan.Zero));
        template.Propagate(ThreeHours, config.Propagation);
        child.SetManeuvers(new ApogeeHeightManeuver(8378137.0, childEngine, Epoch.AddMinutes(10.0), TimeSpan.Zero));
        child.Propagate(ThreeHours, config.Propagation);
        Assert.Single(template.ExecutedManeuvers);
        Assert.Single(child.ExecutedManeuvers);
        Assert.True(template.FuelTanks.Sum(t => t.Quantity) < 1000.0);
        double childMass = child.GetTotalMass();
        Assert.True(childMass < 350.0, $"{childMass}");
        template.SetManeuvers();
        child.SetManeuvers();

        // Act
        var run = RunFromTheNominalState(config);
        var reference = template.Propagate(ThreeHours, config.Propagation);

        // Assert: the tanks of the template full again, the child as it was, the run of their mass
        Assert.Equal(2200.0 + childMass, template.GetTotalMass());
        Assert.Equal(template.GetTotalMass(), run.Spacecraft.GetTotalMass());
        AssertSameStates(reference, run.Solution);
    }

    /// <summary>
    /// The spacecraft of a run: the template's total mass as its dry mass, without tanks, engines, payloads, child or plan;
    /// the template's area, coefficients, body axes, hard-body radius, COSPAR id and clock resolution; a maximum operating
    /// mass that holds the mass.
    /// </summary>
    [Fact]
    public void TheSpacecraftOfARun_IsTheTemplatesPhysicalModel()
    {
        // Arrange
        var template = Template(FirstId - 8, withChild: true, out _);
        var config = Configuration(template, "VV");

        // Act
        var spacecraft = RunFromTheNominalState(config).Spacecraft;

        // Assert: 1000 + 600 + 400 + 200 + (300 + 50) kg
        Assert.Equal(2550.0, template.GetTotalMass());
        Assert.Equal(template.GetTotalMass(), spacecraft.GetTotalMass());
        Assert.Equal(template.GetTotalMass(), spacecraft.DryOperatingMass);
        Assert.Equal(template.GetTotalMass(), spacecraft.MaxOperatingMass);
        Assert.Empty(spacecraft.FuelTanks);
        Assert.Empty(spacecraft.Engines);
        Assert.Empty(spacecraft.Payloads);
        Assert.Empty(spacecraft.Instruments);
        Assert.Empty(spacecraft.Maneuvers);
        Assert.Null(spacecraft.Child);
        Assert.Equal(template.SectionalArea, spacecraft.SectionalArea);
        Assert.Equal(25.0, spacecraft.SolarRadiationArea);
        Assert.Equal(template.DragCoefficient, spacecraft.DragCoefficient);
        Assert.Equal(template.SolarRadiationCoefficient, spacecraft.SolarRadiationCoefficient);
        Assert.Equal(Front, spacecraft.BodyFront);
        Assert.Equal(Right, spacecraft.BodyRight);
        Assert.Equal(Up, spacecraft.BodyUp);
        Assert.Equal(HardBodyRadius, spacecraft.HardBodyRadius);
        Assert.Equal(CosparId, spacecraft.CosparId);
        Assert.Equal(template.Clock.Resolution, spacecraft.Clock.Resolution);
        Assert.Equal(config.BaseNaifId, spacecraft.NaifId);
    }

    /// <summary>
    /// Control: a template of a maximum operating mass above its total mass keeps it.
    /// </summary>
    [Fact]
    public void ATemplateOfAMaximumMassAboveItsTotalMass_KeepsIt()
    {
        // Arrange
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var template = new Spacecraft(FirstId - 10, $"MCT{-(FirstId - 10)}", 100.0,
            Orbit(earth, Matrix.Diagonal(100.0, 100.0, 100.0, 1e-2, 1e-2, 1e-2)), 10000.0);
        template.AddFuelTank(new FuelTank($"mctft{-(FirstId - 10)}", 50.0, 50.0));
        var config = Configuration(template, "VV");

        // Act
        var spacecraft = RunFromTheNominalState(config).Spacecraft;

        // Assert
        Assert.Equal(150.0, spacecraft.GetTotalMass());
        Assert.Equal(10000.0, spacecraft.MaxOperatingMass);
    }
}
