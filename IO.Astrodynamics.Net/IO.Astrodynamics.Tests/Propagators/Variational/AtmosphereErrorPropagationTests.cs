// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Tests.Propagators.Integrators.Forces.Partials;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators.Variational;

/// <summary>
/// The error of the density of the air that a propagation gives (<see cref="StateVector.AtmosphereError"/>, PR #1142), against
/// whole propagations in an air whose density is changed: the drag is the product of the density and of Cd, so an air denser by ε
/// is a Cd greater by ε.
/// </summary>
public class AtmosphereErrorPropagationTests : IClassFixture<PartialsTestCases>
{
    private const double Sigma = 0.2;

    // The change of the density of the reference: the error of a central difference is its square
    private const double Step = 0.01;

    private readonly PartialsTestCases _cases;
    private readonly ITestOutputHelper _output;

    public AtmosphereErrorPropagationTests(PartialsTestCases cases, ITestOutputHelper output)
    {
        _cases = cases;
        _output = output;
    }

    private static Matrix Covariance { get; } = Matrix.Diagonal(1e4, 1e4, 1e4, 1e-2, 1e-2, 1e-2);

    private StateVector Leo
    {
        get
        {
            var state = PartialsTestCases.State(PartialsTestCases.Leo400, _cases.Earth);
            return new StateVector(state.Position, state.Velocity, _cases.Earth, state.Epoch, state.Frame, Covariance);
        }
    }

    private static StateVector Mars
    {
        get
        {
            var mars = new CelestialBody(PlanetsAndMoons.Mars, Frames.Frame.ICRF, PartialsTestCases.Epoch,
                atmosphericModel: new MarsStandardAtmosphere());
            var state = new KeplerianElements(mars.EquatorialRadius + 150e3, 0.001, 1.2, 0.4, 0.3, 0.0, mars, PartialsTestCases.Epoch,
                Frames.Frame.ICRF).ToStateVector();
            return new StateVector(state.Position, state.Velocity, mars, state.Epoch, state.Frame, Covariance);
        }
    }

    private static Spacecraft Satellite(StateVector state, double density = 1.0, TimeSystem.Time? burn = null)
    {
        var spacecraft = new Spacecraft(-1961, "AIR", 100.0, state, sectionalArea: 1.0, dragCoefficient: 2.2 * density);
        var tank = spacecraft.AddFuelTank(new FuelTank("Tank", 50.0, 20.0));
        var engine = spacecraft.AddEngine(new Engine("Engine", 300.0, 0.5, tank));
        if (burn is { } date)
        {
            // A velocity change in ICRF: one along the axes of the satellite turns with the state that the air moved, which the
            // covariance across a burn does not count (2.7e-4 to 5.9e-4 of the displacement here)
            spacecraft.SetManeuvers(new DeltaVManeuver(date, new Vector3(0.5, 2.0, -1.0), DeltaVAxes.Icrf, engine));
        }

        return spacecraft;
    }

    private static PropagationOptions Options(ConsiderParameters consider, double tolerance = 1e-12) => new()
    {
        Integrator = new RK78IntegratorOptions { RelativeTolerance = tolerance, AbsoluteTolerance = tolerance },
        AtmosphericDrag = true,
        CovariancePropagation = consider == null
            ? CovariancePropagationOptions.None
            : new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance, ConsiderParameters = consider }
    };

    private static ConsiderParameters Density => new(relativeDensitySigma: Sigma);

    // What an air denser by one unit does to the state, by central difference, along the RTN axes of the state
    private static (Vector3 Position, Vector3 Velocity) Reference(StateVector at, StateVector denser, StateVector lighter) =>
        (at.ToRtn((denser.Position - lighter.Position) * (0.5 / Step)), at.ToRtn((denser.Velocity - lighter.Velocity) * (0.5 / Step)));

    private double Gap(string name, StateVector state, StateVector denser, StateVector lighter)
    {
        var (position, velocity) = Reference(state, denser, lighter);
        var error = state.AtmosphereError;
        Assert.NotNull(error);
        Assert.Equal(Sigma, error.RelativeDensityError);
        Assert.Equal(state.Observer.NaifId, error.Body.NaifId);
        double gap = System.Math.Max((error.PositionSensitivityRtn - position).Magnitude() / position.Magnitude(),
            (error.VelocitySensitivityRtn - velocity).Magnitude() / velocity.Magnitude());
        _output.WriteLine($"{name}: G = {error.PositionSensitivityRtn} m, H = {error.VelocitySensitivityRtn} m/s, relative gap {gap:E2}");
        return gap;
    }

    [Theory]
    [InlineData("Earth", false)]
    [InlineData("Earth", true)]
    [InlineData("Mars", false)]
    [InlineData("Mars", true)]
    public void AtmosphereError_IsWhatADenserAirDoes(string body, bool burns)
    {
        // Arrange
        var state = body == "Earth" ? Leo : Mars;
        var window = new TimeSystem.Window(state.Epoch, state.Epoch.AddHours(6.0));
        TimeSystem.Time? burn = burns ? state.Epoch.AddHours(3.0) : null;

        // Act
        var solution = Satellite(state, 1.0, burn).Propagate(window, Options(Density));
        var denser = Satellite(state, 1.0 + Step, burn).Propagate(window, Options(null));
        var lighter = Satellite(state, 1.0 - Step, burn).Propagate(window, Options(null));

        // Assert: before, at and after the burn, and at the end
        foreach (double hours in new[] { 1.37, 3.0, 4.71, 6.0 })
        {
            var epoch = state.Epoch.AddHours(hours);
            Assert.InRange(Gap($"{body}, {hours} h", solution.GetStateVector(epoch), denser.GetStateVector(epoch), lighter.GetStateVector(epoch)),
                0.0, 3e-7);
        }

        Assert.True(solution.GetStateVector(state.Epoch).AtmosphereError.IsNone);
    }

    [Fact]
    public void AtmosphereError_BackInTime_IsWhatADenserAirDoes()
    {
        var state = Leo;
        var start = state.Epoch.AddHours(-6.0);
        var solution = Satellite(state).PropagateBackward(start, Options(Density));
        var denser = Satellite(state, 1.0 + Step).PropagateBackward(start, Options(null));
        var lighter = Satellite(state, 1.0 - Step).PropagateBackward(start, Options(null));
        foreach (double hours in new[] { -6.0, -2.3 })
        {
            var epoch = state.Epoch.AddHours(hours);
            Assert.InRange(Gap($"{hours} h", solution.GetStateVector(epoch), denser.GetStateVector(epoch), lighter.GetStateVector(epoch)),
                0.0, 3e-7);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AtmosphereError_TheStateHolds_IsOneErrorWithThatOfThePropagation(bool burns)
    {
        // Arrange: an air denser by ε moved the initial state too
        var given = new AtmosphereError(_cases.Earth, 0.15, new Vector3(20.0, -300.0, 5.0), new Vector3(0.3, -0.02, 0.01));
        var leo = Leo;
        var state = leo.WithAtmosphereError(given);
        var window = new TimeSystem.Window(state.Epoch, state.Epoch.AddHours(6.0));
        TimeSystem.Time? burn = burns ? state.Epoch.AddHours(3.0) : null;

        // One standard deviation of the air: 0.15 of the density for the state given, 0.2 for the propagation
        StateVector Moved(double sign) => new(
            state.Position + state.FromRtn(given.PositionSensitivityRtn) * (sign * Step * 0.15 / Sigma),
            state.Velocity + state.FromRtn(given.VelocitySensitivityRtn) * (sign * Step * 0.15 / Sigma), state.Observer, state.Epoch, state.Frame);

        // Act
        var solution = Satellite(state, 1.0, burn).Propagate(window, Options(Density));
        var denser = Satellite(Moved(1.0), 1.0 + Step, burn).Propagate(window, Options(null));
        var lighter = Satellite(Moved(-1.0), 1.0 - Step, burn).Propagate(window, Options(null));

        // Assert
        foreach (double hours in new[] { 0.0, 1.37, 4.71, 6.0 })
        {
            var epoch = state.Epoch.AddHours(hours);
            Assert.InRange(Gap($"{hours} h", solution.GetStateVector(epoch), denser.GetStateVector(epoch), lighter.GetStateVector(epoch)),
                0.0, 3e-7);
        }
    }

    [Fact]
    public void AtmosphereError_TheStateHolds_WithoutThatOfThePropagation_IsCarriedByTheMotion()
    {
        var given = new AtmosphereError(_cases.Earth, 0.15, new Vector3(20.0, -300.0, 5.0), new Vector3(0.3, -0.02, 0.01));
        var state = Leo.WithAtmosphereError(given);
        var window = new TimeSystem.Window(state.Epoch, state.Epoch.AddHours(6.0));
        var solution = Satellite(state).Propagate(window, Options(new ConsiderParameters()));
        var end = solution.GetStateVector(window.EndDate);
        var moved = solution.GetStateTransitionMatrix(window.EndDate).Multiply(given.DisplacementOf(state));
        var displacement = end.AtmosphereError.DisplacementOf(end);
        Assert.Equal(0.15, end.AtmosphereError.RelativeDensityError);
        for (int i = 0; i < 6; i++)
        {
            Assert.Equal(moved[i], displacement[i], 1e-12 * System.Math.Abs(moved[i]));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Covariance_IsThatOfTheOtherErrorsPlusThatOfTheAir(bool given)
    {
        // Arrange: P = (what is left without the air) + γγᵀ at every date, whatever the error that the state already holds
        var state = given
            ? Leo.WithAtmosphereError(new AtmosphereError(_cases.Earth, 0.15, new Vector3(20.0, -300.0, 5.0), new Vector3(0.3, -0.02, 0.01)))
            : Leo;
        var others = Covariance;
        if (given)
        {
            others = Less(others, state.AtmosphereError.DisplacementOf(state));
        }

        var without = new StateVector(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame, others);
        var window = new TimeSystem.Window(state.Epoch, state.Epoch.AddHours(6.0));
        TimeSystem.Time? burn = state.Epoch.AddHours(3.0);

        // Act
        var solution = Satellite(state, 1.0, burn).Propagate(window, Options(new ConsiderParameters(0.1, null, Sigma)));
        var reference = Satellite(without, 1.0, burn).Propagate(window, Options(new ConsiderParameters(0.1, null)));

        // Assert
        foreach (double hours in new[] { 1.37, 4.71, 6.0 })
        {
            var epoch = state.Epoch.AddHours(hours);
            var end = solution.GetStateVector(epoch);
            var left = Less(end.Covariance!.Value, end.AtmosphereError.DisplacementOf(end));
            var expected = reference.GetStateVector(epoch).Covariance!.Value;
            for (int i = 0; i < 6; i++)
            {
                for (int j = 0; j < 6; j++)
                {
                    double scale = System.Math.Sqrt(end.Covariance.Value[i, i] * end.Covariance.Value[j, j]);
                    Assert.InRange(System.Math.Abs(left[i, j] - expected[i, j]) / scale, 0.0, 1e-9);
                }
            }
        }
    }

    private static Matrix Less(Matrix covariance, double[] displacement)
    {
        var terms = new double[6, 6];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                terms[i, j] = covariance[i, j] - displacement[i] * displacement[j];
            }
        }

        return new Matrix(terms);
    }

    [Fact]
    public void WithoutTheErrorOfTheDensity_NothingIsSaidOfIt()
    {
        var window = new TimeSystem.Window(Leo.Epoch, Leo.Epoch.AddHours(1.0));
        var solution = Satellite(Leo).Propagate(window, Options(new ConsiderParameters(0.1, null)));
        Assert.NotNull(solution.GetStateVector(window.EndDate).Covariance);
        Assert.Null(solution.GetStateVector(window.EndDate).AtmosphereError);
    }

    [Fact]
    public void TheErrorOfTheDensity_WithoutDrag_IsRefused()
    {
        var options = Options(Density) with { AtmosphericDrag = false };
        var exception = Assert.Throws<ArgumentException>(() => Satellite(Leo).Propagate(new TimeSystem.Window(Leo.Epoch, Leo.Epoch.AddHours(1.0)), options));
        _output.WriteLine(exception.Message);
    }

    [Fact]
    public void AnErrorOfAnotherAir_IsRefused()
    {
        var state = Leo.WithAtmosphereError(new AtmosphereError(Mars.Observer as CelestialBody, 0.1, new Vector3(0.0, 10.0, 0.0), Vector3.Zero));
        var exception = Assert.ThrowsAny<ArgumentException>(() =>
            Satellite(state).Propagate(new TimeSystem.Window(state.Epoch, state.Epoch.AddHours(1.0)), Options(Density)));
        _output.WriteLine(exception.Message);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void ARelativeDensitySigmaOutOfRange_IsRefused(double sigma)
    {
        Assert.Throws<ArgumentOutOfRangeException>("relativeDensitySigma", () => new ConsiderParameters(relativeDensitySigma: sigma));
    }
}
