// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using IO.Astrodynamics.Body;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.SolarSystemObjects;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators.Integrators.Forces.Partials;

/// <summary>
/// Analytic partials of a field with the tides of the solid Earth and of the relativistic correction, against Ridders'
/// reference.
/// </summary>
public class TidesAndRelativityPartialsTests : IClassFixture<PartialsTestCases>
{
    private static readonly ForceEvaluationContext Context = new(100.0, 2.2, 1.5);

    private readonly PartialsTestCases _cases;
    private readonly ITestOutputHelper _output;

    public TidesAndRelativityPartialsTests(PartialsTestCases cases, ITestOutputHelper output)
    {
        _cases = cases;
        _output = output;
    }

    public static TheoryData<string> States()
    {
        var data = new TheoryData<string>();
        foreach (var state in PartialsTestCases.StateNames)
        {
            data.Add(state);
        }

        return data;
    }

    /// <summary>
    /// The harmonics of a field of degree 2, whose tide reaches degree 4: the partials less those of the static field are the
    /// derivative of the tide alone.
    /// </summary>
    [Theory]
    [MemberData(nameof(States))]
    public void Tides_AnalyticPartials_MatchRidders(string stateName)
    {
        // Arrange
        var model = GeopotentialModelParameters.Egm2008(2);
        var earth = new CelestialBody(PlanetsAndMoons.Earth, model);
        var still = new CelestialBody(PlanetsAndMoons.Earth, model.WithoutTides());
        var state = PartialsTestCases.State(stateName, earth);
        var tide = new Difference(new GravitationalAcceleration(earth), new GravitationalAcceleration(still));
        var dadr = new double[9];
        var dadv = new double[9];
        var staticDadr = new double[9];

        // Act
        new GravitationalAcceleration(earth).AccumulateStatePartials(state, Context, dadr, dadv);
        new GravitationalAcceleration(still).AccumulateStatePartials(state, Context, staticDadr, dadv);
        for (int i = 0; i < 9; i++)
        {
            dadr[i] -= staticDadr[i];
        }

        // Assert
        var reference = RiddersDerivative.StatePartials(tide, state, Context, 1e-2 * state.Position.Magnitude(), 1.0);
        double error = RiddersDerivative.RelativeFrobeniusError(dadr, reference.Dadr);
        _output.WriteLine($"{stateName}: relative error {error:E2}, reference {reference.DadrError:E2}");
        Assert.True(error < 1e-4, $"relative error {error:E2}");
        Assert.All(dadv, x => Assert.Equal(0.0, x));
    }

    [Theory]
    [MemberData(nameof(States))]
    public void Relativity_AnalyticPartials_MatchRidders(string stateName)
    {
        // Arrange
        var state = PartialsTestCases.State(stateName, _cases.Earth);
        var force = new RelativisticCorrection(_cases.Earth);
        var dadr = new double[9];
        var dadv = new double[9];

        // Act
        force.AccumulateStatePartials(state, Context, dadr, dadv);

        // Assert
        var reference = RiddersDerivative.StatePartials(force, state, Context, 1e-3 * state.Position.Magnitude(), 1e-2 * state.Velocity.Magnitude());
        double position = RiddersDerivative.RelativeFrobeniusError(dadr, reference.Dadr);
        double velocity = RiddersDerivative.RelativeFrobeniusError(dadv, reference.Dadv);
        _output.WriteLine($"{stateName}: relative errors {position:E2} and {velocity:E2}, reference {reference.DadrError:E2} and {reference.DadvError:E2}");
        Assert.True(position < 1e-8 && velocity < 1e-8, $"relative errors {position:E2} and {velocity:E2}");
    }

    // The acceleration of one force less that of another
    private sealed class Difference(ForceBase with, ForceBase without) : ForceBase
    {
        public override IO.Astrodynamics.Math.Vector3 Apply(IO.Astrodynamics.OrbitalParameters.StateVector stateVector) => with.Apply(stateVector) - without.Apply(stateVector);
    }
}
