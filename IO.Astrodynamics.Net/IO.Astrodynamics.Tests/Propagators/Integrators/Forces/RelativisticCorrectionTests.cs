// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators.Integrators.Forces;

/// <summary>The relativistic correction of the central body against closed forms.</summary>
public class RelativisticCorrectionTests
{
    private const double SpeedOfLight = 299792458.0;
    private static readonly TimeSystem.Time Epoch = new(new DateTime(2026, 3, 5), TimeScale.TDB);
    private readonly ITestOutputHelper _output;

    public RelativisticCorrectionTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    [Fact]
    public void ANullBody_Throws() =>
        Assert.Equal("centralBody", Assert.Throws<ArgumentNullException>(() => new RelativisticCorrection(null)).ParamName);

    /// <summary>On a circular orbit the correction is radial, 3 v²/c² of the attraction, outwards.</summary>
    [Fact]
    public void CircularOrbit_IsThreeTimesTheSquareOfTheSpeedOverThatOfLight()
    {
        // Arrange
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        double r = 7.0e6, v = System.Math.Sqrt(earth.GM / r);
        var state = new StateVector(new Vector3(r, 0.0, 0.0), new Vector3(0.0, v, 0.0), earth, Epoch, Frames.Frame.ICRF);

        // Act
        var acceleration = new RelativisticCorrection(earth).Apply(state);

        // Assert
        double expected = earth.GM / (r * r) * 3.0 * v * v / (SpeedOfLight * SpeedOfLight);
        Assert.InRange(acceleration.X / expected - 1.0, -1e-14, 1e-14);
        Assert.Equal(0.0, acceleration.Y);
        Assert.Equal(0.0, acceleration.Z);
    }

    /// <summary>
    /// The periapsis turns by 6 π GM / (c² a (1 − e²)) a revolution: 43 arcseconds a century for Mercury, here about the Sun
    /// and about the Earth.
    /// </summary>
    [Theory]
    [InlineData(10, 5.7909e10, 0.2056, 20)]
    [InlineData(399, 1.2e7, 0.4, 20)]
    public void ThePeriapsis_TurnsAsEinsteinFound(int bodyId, double a, double e, int revolutions)
    {
        // Arrange
        var body = new CelestialBody(bodyId);
        double period = 2.0 * System.Math.PI * System.Math.Sqrt(a * a * a / body.GM);
        var orbit = new KeplerianElements(a, e, 0.5, 0.3, 0.7, 0.0, body, Epoch, Frames.Frame.ICRF);
        var window = new Window(Epoch, Epoch.AddSeconds(revolutions * period + 10.0));
        Vector3 Eccentricity(bool relativity)
        {
            int id = relativity ? -872001 : -872002;
            var solution = new Spacecraft(id, $"RC{-id}", 1000.0, orbit.ToStateVector()).Propagate(window, new PropagationOptions
            {
                Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-13, RelativeTolerance = 1e-13, MaxStep = TimeSpan.FromSeconds(period / 50.0) },
                RelativisticCorrection = relativity
            });
            return solution.GetStateVector(Epoch.AddSeconds(revolutions * period)).EccentricityVector();
        }

        // Act
        var with = Eccentricity(true);
        var without = Eccentricity(false);

        // Assert
        var normal = orbit.ToStateVector().SpecificAngularMomentum().Normalize();
        double turned = System.Math.Atan2(without.Cross(with).Dot(normal), without.Dot(with));
        double expected = revolutions * 6.0 * System.Math.PI * body.GM / (SpeedOfLight * SpeedOfLight * a * (1.0 - e * e));
        _output.WriteLine(FormattableString.Invariant($"{turned:E6} rad, expected {expected:E6}"));
        Assert.InRange(turned / expected - 1.0, -1e-3, 1e-3);
    }

    [Fact]
    public void AStateFromAnotherOrigin_GivesTheAccelerationFromTheBody()
    {
        // Arrange
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var state = new StateVector(new Vector3(7.0e6, 1.0e6, -2.0e6), new Vector3(1000.0, 7000.0, 500.0), earth, Epoch, Frames.Frame.ICRF);
        var fromTheMoon = state.RelativeTo(new CelestialBody(PlanetsAndMoons.Moon), Aberration.None).ToStateVector();
        var force = new RelativisticCorrection(earth);

        // Act
        var direct = force.Apply(state);
        var carried = force.Apply(fromTheMoon);

        // Assert
        Assert.InRange((carried - direct).Magnitude() / direct.Magnitude(), 0.0, 1e-9);
    }
}
