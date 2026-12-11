// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Forces;
using Xunit;

namespace IO.Astrodynamics.Tests.Propagators.Integrators.Forces.Partials;

/// <summary>
/// The state and parameter partials of a force in one call (#956): the doubles, the count and the checks of the two calls
/// in turn, for drag, whose ∂a/∂Cd takes the density and the relative velocity of its state partials, and for the forces
/// that keep the two calls.
/// </summary>
public class CombinedPartialsTests : IClassFixture<PartialsTestCases>
{
    private readonly PartialsTestCases _cases;

    public CombinedPartialsTests(PartialsTestCases cases)
    {
        _cases = cases;
    }

    public static TheoryData<string> States => PartialsTestCases.States;

    [Theory]
    [MemberData(nameof(States))]
    public void CombinedPartials_AreTheTwoCallsInTurn_BitForBit(string stateName)
    {
        // Arrange
        var state = PartialsTestCases.State(stateName, _cases.Earth);
        var spacecraft = PartialsTestCases.Spacecraft(state);
        foreach (var force in Forces(spacecraft))
        {
            // Contexts in turn on one force: the spacecraft's, a lighter one (fuel burnt between two segments), Cd 0
            foreach (var context in Contexts(spacecraft))
            {
                // Act and assert
                AssertCombinedIsTheTwoCalls(force, state, context);
            }
        }
    }

    [Fact]
    public void Drag_AtZeroRelativeVelocity_TakesTheParameterPartialsOfApply()
    {
        // Arrange: a state at rest relative to the atmosphere, v = ω × r, so that v_rel is exactly zero
        var leo = PartialsTestCases.State(PartialsTestCases.Leo400, _cases.Earth);
        var spacecraft = PartialsTestCases.Spacecraft(leo);
        var drag = new AtmosphericDrag(spacecraft, _cases.Earth);
        var relative = drag.GetRelativeState(leo);
        var atRest = new StateVector(leo.Position, relative.AngularVelocity.Cross(relative.Position), _cases.Earth,
            leo.Epoch, Frames.Frame.ICRF);
        Assert.Equal(0.0, drag.GetRelativeState(atRest).AtmosphereRelativeVelocity.Magnitude());

        // Act and assert: nothing added to the blocks, the Cd column of Apply at Cd = 1, a zero vector
        foreach (var context in Contexts(spacecraft))
        {
            AssertCombinedIsTheTwoCalls(drag, atRest, context);
        }
    }

    [Fact]
    public void CombinedPartials_CheckTheirBuffers()
    {
        // Arrange
        var state = PartialsTestCases.State(PartialsTestCases.Leo400, _cases.Earth);
        var spacecraft = PartialsTestCases.Spacecraft(state);
        var drag = new AtmosphericDrag(spacecraft, _cases.Earth);
        var context = ForceEvaluationContext.FromSpacecraft(spacecraft);

        // Act and assert
        Assert.Equal("dadr", Assert.Throws<ArgumentException>(() =>
            drag.AccumulatePartials(state, context, new double[8], new double[9], new double[3], new double[3])).ParamName);
        Assert.Equal("dadv", Assert.Throws<ArgumentException>(() =>
            drag.AccumulatePartials(state, context, new double[9], new double[10], new double[3], new double[3])).ParamName);
        Assert.Equal("dadCd", Assert.Throws<ArgumentException>(() =>
            drag.AccumulatePartials(state, context, new double[9], new double[9], new double[2], new double[3])).ParamName);
        Assert.Equal("dadCr", Assert.Throws<ArgumentException>(() =>
            drag.AccumulatePartials(state, context, new double[9], new double[9], new double[3], new double[4])).ParamName);
        Assert.Equal(0, drag.PartialsEvaluations);
    }

    private IEnumerable<ForceBase> Forces(Spacecraft spacecraft)
    {
        // Drag on NRLMSISE-00 (finite differences of the density) and on the U.S. Standard Atmosphere 1976 (dρ/dh in
        // closed form), the radiation pressures (Cr), a third body and the geopotential (no coefficient)
        var standardEarth = new CelestialBody(SolarSystemObjects.PlanetsAndMoons.Earth, Frames.Frame.ICRF,
            PartialsTestCases.Epoch, null, new EarthStandardAtmosphere());
        yield return new AtmosphericDrag(spacecraft, _cases.Earth);
        yield return new AtmosphericDrag(spacecraft, standardEarth);
        yield return new SolarRadiationPressure(spacecraft, new CelestialBody[] { _cases.Earth, _cases.Moon });
        yield return new AlbedoRadiationPressure(spacecraft, _cases.Earth);
        yield return new ThermalRadiationPressure(spacecraft, _cases.Earth);
        yield return new ThirdBodyPerturbation(_cases.Moon, _cases.Earth);
        yield return new GravitationalAcceleration(_cases.EarthWithGeopotential);
    }

    private static IEnumerable<ForceEvaluationContext> Contexts(Spacecraft spacecraft)
    {
        var context = ForceEvaluationContext.FromSpacecraft(spacecraft);
        yield return context;
        yield return context with { TotalMass = 37.5 };
        yield return context with { DragCoefficient = 0.0, ReflectivityCoefficient = 0.0 };
        yield return context;
    }

    // The combined call against the state partials then the parameter partials, on buffers that start with the same
    // values, signed zeros among them, so that the order of every sum shows in its bits
    private static void AssertCombinedIsTheTwoCalls(ForceBase force, StateVector state, in ForceEvaluationContext context)
    {
        var expected = Buffers();
        var actual = Buffers();
        long before = force.PartialsEvaluations;
        force.AccumulateStatePartials(state, context, expected[0], expected[1]);
        force.AccumulateParameterPartials(state, context, expected[2], expected[3]);
        long counted = force.PartialsEvaluations - before;

        before = force.PartialsEvaluations;
        force.AccumulatePartials(state, context, actual[0], actual[1], actual[2], actual[3]);

        Assert.Equal(counted, force.PartialsEvaluations - before);
        for (int b = 0; b < expected.Length; b++)
        {
            for (int i = 0; i < expected[b].Length; i++)
            {
                Assert.Equal(BitConverter.DoubleToInt64Bits(expected[b][i]), BitConverter.DoubleToInt64Bits(actual[b][i]));
            }
        }
    }

    private static double[][] Buffers()
    {
        return new[]
        {
            new[] { -0.0, 1e-7, 0.0, -3e-6, -0.0, 2.5e-9, 0.0, -0.0, 4e-8 },
            new[] { 0.0, -0.0, 1e-4, -0.0, 0.0, -2e-5, 3e-6, 0.0, -0.0 },
            new[] { -0.0, 1e-9, 0.0 },
            new[] { 0.0, -0.0, -2e-10 }
        };
    }
}
