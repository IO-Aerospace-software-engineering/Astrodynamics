// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Mission;

/// <summary>
/// <see cref="Scenario.Simulate"/> refuses a spacecraft whose central body has a GM that is not finite and above 0 before
/// anything runs (#946, decided by S. Guillet, 2026-12-09), in the order of that spacecraft's propagator: after the
/// settings of the integrator and the frame and the orbit of its initial orbital parameters, before the steps of #923,
/// the third bodies of #940 and the mass of #813, with the <see cref="ArgumentException"/> (<c>spacecraft</c>) of
/// that spacecraft's own run, which its propagator throws before its steps. Before, with
/// <see cref="PropagationOptions.ThirdBodies"/> null, the stars and the spacecraft before it ran first. The central body
/// is ELARA (507), which SPICE names and <c>gm_de440.tpc</c> gives no <c>BODY507_GM</c>, so its GM is 0.
/// </summary>
public class ScenarioCentralBodyTests
{
    private static readonly TimeSystem.Time Start = new(2024, 6, 21, 12, 0, 0, TimeScale.TDB);
    private static readonly Window OneHour = new(Start, Start.AddSeconds(3600.0));
    private static int _nextId = -946000;

    public ScenarioCentralBodyTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static Spacecraft NewSpacecraft(CelestialItem centre, double mass = 500.0)
    {
        int id = Interlocked.Decrement(ref _nextId);
        var orbit = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7700.0, 1000.0), centre, Start,
            Frames.Frame.ICRF);
        return new Spacecraft(id, $"SCB{-id}", mass, orbit, 3000.0, new Clock($"scb{-id}", 65536));
    }

    private static Star NewStar(string name) =>
        new(946, name, 1e30, "spec", 2, 0.3792, Equatorial.FromRightAscensionDeclination(1.0, 1.0, Start), 0.1, 0.1, 0,
            0, 0, 0, Start);

    private static void AssertNothingRan(Scenario scenario, Star star, params Spacecraft[] spacecrafts)
    {
        Assert.False(star.IsPropagated);
        Assert.False(scenario.IsSimulated);
        foreach (var spacecraft in spacecrafts)
        {
            Assert.False(spacecraft.IsPropagated);
            Assert.Empty(spacecraft.PropagatedStates);
        }
    }

    /// <summary>
    /// A scenario of a star, a spacecraft about the Earth and, after it, a spacecraft about ELARA is refused before
    /// anything runs, with the exception of the second spacecraft's run (type, parameter and message), with
    /// <see cref="PropagationOptions.ThirdBodies"/> null (the bodies of the scenario) and given.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACentralBodyWithoutGm_IsRefusedBeforeAnythingRuns(bool thirdBodiesGiven)
    {
        // Arrange
        var elara = new CelestialBody(507);
        Assert.Equal(0.0, elara.GM);
        var scenario = new Scenario($"scb946{thirdBodiesGiven}", new IO.Astrodynamics.Mission.Mission("scb946"), OneHour);
        var star = NewStar($"SCB946{thirdBodiesGiven}");
        scenario.AddStar(star);
        scenario.AddCelestialItem(PlanetsAndMoons.MoonBody);
        var first = NewSpacecraft(PlanetsAndMoons.EarthBody);
        var second = NewSpacecraft(elara);
        scenario.AddSpacecraft(first);
        scenario.AddSpacecraft(second);
        var options = thirdBodiesGiven
            ? new PropagationOptions { ThirdBodies = [PlanetsAndMoons.MoonBody] }
            : PropagationOptions.Default;

        // Act
        var exception = Record.Exception(() => scenario.Simulate(options));

        // Assert
        var refused = Assert.IsType<ArgumentException>(exception);
        Assert.Equal("spacecraft", refused.ParamName);
        Assert.Contains("BODY507_GM", refused.Message);
        AssertNothingRan(scenario, star, first, second);
        var run = Assert.IsType<ArgumentException>(Record.Exception(() => second.Propagate(OneHour, options)));
        Assert.Equal(run.Message, refused.Message);
        Assert.False(second.IsPropagated);
    }

    /// <summary>
    /// The central body is checked first: a spacecraft about ELARA whose step no array can hold (#923) and whose mass is 0
    /// with drag (#813) is refused for its central body, as its own run refuses it.
    /// </summary>
    [Fact]
    public void TheCentralBody_IsCheckedBeforeTheStepsAndTheMass()
    {
        // Arrange
        var scenario = new Scenario("scb946order", new IO.Astrodynamics.Mission.Mission("scb946order"), OneHour);
        var star = NewStar("SCB946ORDER");
        scenario.AddStar(star);
        var spacecraft = NewSpacecraft(new CelestialBody(507), mass: 0.0);
        scenario.AddSpacecraft(spacecraft);
        var options = new PropagationOptions
        {
            Integrator = new VVIntegratorOptions { Step = TimeSpan.FromTicks(1) },
            AtmosphericDrag = true
        };

        // Act
        var exception = Record.Exception(() => scenario.Simulate(options));

        // Assert
        var refused = Assert.IsType<ArgumentException>(exception);
        Assert.Equal("spacecraft", refused.ParamName);
        Assert.Contains("BODY507_GM", refused.Message);
        AssertNothingRan(scenario, star, spacecraft);
        var run = Assert.IsType<ArgumentException>(Record.Exception(() => spacecraft.Propagate(OneHour, options)));
        Assert.Equal(run.Message, refused.Message);
    }

    /// <summary>
    /// The checks the run's propagator makes before the central body come first in <see cref="Scenario.Simulate"/> too,
    /// so a spacecraft about ELARA is refused as its own run refuses it (type, parameter and message): RK7(8) settings
    /// that contradict each other (<c>options</c>), mean initial elements other than a TLE and a frame that is not
    /// inertial (<c>spacecraft</c>).
    /// </summary>
    [Theory]
    [InlineData("integrator", "options")]
    [InlineData("mean", "spacecraft")]
    [InlineData("frame", "spacecraft")]
    public void TheChecksBeforeTheCentralBody_ComeFirst_AsInTheRun(string fault, string paramName)
    {
        // Arrange
        var elara = new CelestialBody(507);
        int id = Interlocked.Decrement(ref _nextId);
        global::IO.Astrodynamics.OrbitalParameters.OrbitalParameters orbit = fault switch
        {
            "mean" => new KeplerianElements(7000000.0, 0.01, 0.5, 0.1, 0.2, 0.3, elara, Start, Frames.Frame.ICRF,
                OrbitalElementsType.Mean),
            "frame" => new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7700.0, 1000.0), elara, Start,
                Frames.Frame.ITRF93),
            _ => new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7700.0, 1000.0), elara, Start,
                Frames.Frame.ICRF)
        };
        var spacecraft = new Spacecraft(id, $"SCB{-id}", 500.0, orbit, 3000.0, new Clock($"scb{-id}", 65536));
        var scenario = new Scenario($"scb946{fault}", new IO.Astrodynamics.Mission.Mission("scb946first"), OneHour);
        var star = NewStar($"SCB946{fault.ToUpperInvariant()}");
        scenario.AddStar(star);
        scenario.AddSpacecraft(spacecraft);
        var options = fault == "integrator"
            ? new PropagationOptions
            {
                Integrator = new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(10.0), AbsoluteTolerance = 1e-12 }
            }
            : PropagationOptions.Default;

        // Act
        var exception = Record.Exception(() => scenario.Simulate(options));

        // Assert
        var refused = Assert.IsType<ArgumentException>(exception);
        Assert.Equal(paramName, refused.ParamName);
        Assert.DoesNotContain("BODY507_GM", refused.Message);
        AssertNothingRan(scenario, star, spacecraft);
        var run = Assert.IsType<ArgumentException>(Record.Exception(() => spacecraft.Propagate(OneHour, options)));
        Assert.Equal(run.ParamName, refused.ParamName);
        Assert.Equal(run.Message, refused.Message);
    }
}
