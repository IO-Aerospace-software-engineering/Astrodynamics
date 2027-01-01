// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Atmosphere;

/// <summary>The atmosphere of a body built without a model: one rule for every body, and how far an atmosphere slows.</summary>
public class DefaultAtmosphereTests
{
    private static readonly TimeSystem.Time Epoch = new(new DateTime(2024, 3, 5), TimeScale.TDB);

    public DefaultAtmosphereTests() => TestKernels.EnsureSolarSystem();

    private static StateVector About(CelestialItem body, double radius) =>
        new(new Vector3(radius, 0.0, 0.0), new Vector3(0.0, System.Math.Sqrt(body.GM / radius), 0.0), body, Epoch, Frames.Frame.ICRF);

    private static Spacecraft Probe(int id, StateVector state) => new(id, $"DA{-id}", 100.0, state) { };

    [Fact]
    public void Mars_WithoutAModel_HasMarsStandardAtmosphere_AndTheMoonNone()
    {
        // Arrange
        var mars = new CelestialBody(PlanetsAndMoons.Mars);
        var given = new CelestialBody(PlanetsAndMoons.Mars, atmosphericModel: new MarsStandardAtmosphere());

        // Act & Assert
        Assert.False(mars.HasAtmosphericModel);
        Assert.IsType<MarsStandardAtmosphere>(mars.Atmosphere);
        Assert.Same(mars.Atmosphere, new CelestialBody(PlanetsAndMoons.Mars).Atmosphere);
        Assert.IsType<Nrlmsise00Model>(new CelestialBody(PlanetsAndMoons.Earth).Atmosphere);
        Assert.Null(new CelestialBody(PlanetsAndMoons.Moon).Atmosphere);
        foreach (double altitude in new[] { 0.0, 50e3, 150e3, 400e3 })
        {
            Assert.True(mars.GetAirDensity(altitude) > 0.0);
            Assert.Equal(given.GetAirDensity(altitude), mars.GetAirDensity(altitude));
            Assert.Equal(given.GetAirPressure(altitude), mars.GetAirPressure(altitude));
            Assert.Equal(given.GetAirTemperature(altitude), mars.GetAirTemperature(altitude));
            Assert.Equal(given.GetAtmosphere(altitude).Density, mars.GetAtmosphere(altitude).Density);
        }

        Assert.Equal(0.0, mars.GetAirDensity((IAtmosphericContext)null));
    }

    [Fact]
    public void ThePropagationAboutMars_TakesItsAtmosphere_BitForBitThatOfTheModelGiven()
    {
        // Arrange
        var window = new Window(Epoch, TimeSpan.FromHours(2.0));
        PropagationSolution Run(int id, CelestialBody mars, bool drag) =>
            Probe(id, About(mars, 3396190.0 + 200e3)).Propagate(window, new PropagationOptions { AtmosphericDrag = drag });

        // Act
        var byDefault = Run(-875001, new CelestialBody(PlanetsAndMoons.Mars), true);
        var byModel = Run(-875002, new CelestialBody(PlanetsAndMoons.Mars, atmosphericModel: new MarsStandardAtmosphere()), true);
        var without = Run(-875003, new CelestialBody(PlanetsAndMoons.Mars), false);

        // Assert
        Assert.Equal(byModel.GetStateVector(window.EndDate).Position, byDefault.GetStateVector(window.EndDate).Position);
        Assert.NotEqual(without.GetStateVector(window.EndDate).Position, byDefault.GetStateVector(window.EndDate).Position);
        Assert.IsType<MarsStandardAtmosphere>(byDefault.Options.Atmosphere);
        var refused = Assert.Throws<InvalidOperationException>(() => Probe(-875004, About(new CelestialBody(PlanetsAndMoons.Moon), 1.9e6))
            .Propagate(window, new PropagationOptions { AtmosphericDrag = true }));
        Assert.Contains("MOON", refused.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// An atmosphere slows within the sphere of influence of its body: beyond, where the density of a model no longer falls and the
    /// air that turns with the body would go at thousands of km/s, neither a force nor its partials.
    /// </summary>
    [Fact]
    public void AnAtmosphere_SlowsNothingBeyondTheSphereOfInfluence()
    {
        // Arrange
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        double reach = earth.SphereOfInfluence;
        var inside = About(earth, 0.999 * reach);
        var outside = About(earth, 1.001 * reach);
        var drag = new AtmosphericDrag(Probe(-875010, inside), earth);

        // Act & Assert
        Assert.True(drag.Apply(inside).Magnitude() > 0.0);
        Assert.Equal(Vector3.Zero, drag.Apply(outside));
        Assert.Contains(Partials(inside), value => value != 0.0);
        Assert.All(Partials(outside), value => Assert.Equal(0.0, value));

        double[] Partials(StateVector state)
        {
            var dadr = new double[9];
            var dadv = new double[9];
            var context = ForceEvaluationContext.FromSpacecraft(Probe(-875011, state));
            drag.AccumulateStatePartials(state, context, dadr, dadv);
            return [.. dadr, .. dadv];
        }
    }

    /// <summary>A far body with an atmosphere listed in a propagation changes its gravity only.</summary>
    [Fact]
    public void AFarBodyWithAnAtmosphere_AddsNoDrag()
    {
        // Arrange: the Earth listed about the Sun, 1 au away on the other side
        var window = new Window(Epoch, TimeSpan.FromDays(1.0));
        var sun = new CelestialBody(Stars.Sun);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var direction = earth.GetEphemeris(Epoch, sun).ToStateVector().Position * -1.0;
        PropagationSolution Run(int id, bool drag) => new Spacecraft(id, $"DA{-id}", 100.0, new StateVector(direction, new Vector3(0.0, 0.0, 2.5e4), sun, Epoch,
            Frames.Frame.ICRF)).Propagate(window, new PropagationOptions { AtmosphericDrag = drag, ThirdBodies = [earth] });

        // Act & Assert
        Assert.Equal(Run(-875020, false).GetStateVector(window.EndDate).Position, Run(-875021, true).GetStateVector(window.EndDate).Position);
    }
}
