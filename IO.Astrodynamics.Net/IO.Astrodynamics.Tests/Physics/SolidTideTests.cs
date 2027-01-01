// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Tests.Body;
using IO.Astrodynamics.Tests.Frame;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Physics;

/// <summary>The tide of a gravity model, one object and one constructor for every body.</summary>
[Collection(nameof(EarthOrientationCollection))]
public class SolidTideTests
{
    private static readonly TimeSystem.Time Epoch = new(new DateTime(2026, 3, 5), TimeScale.TDB);
    private readonly ITestOutputHelper _output;

    public SolidTideTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static readonly GravitationalParameter MoonGm = new(4.902801056e12, TimeScale.TDB);

    private static GeopotentialModelParameters OfMoon(SolidTide tide, int degree = 8) =>
        new(GeopotentialTestModels.To70Path, degree, PlanetsAndMoons.Moon, new Frames.Frame("MOON_PA"), MoonGm, 1738000.0, tide);

    private static GeopotentialModelParameters OfEarth(SolidTide tide, int degree = 8, Frames.Frame axes = null) =>
        new(GeopotentialTestModels.To70Path, degree, PlanetsAndMoons.Earth, axes ?? Frames.Frame.ITRF93, GeopotentialTestModels.Egm2008Gm, 6378136.3, tide);

    private static SolidTide Love(double loveNumber, params CelestialItem[] bodies) => SolidTide.FromLoveNumber(loveNumber, TideSystem.TideFree, bodies);

    /// <summary>
    /// The force of the tide of degree 2 of Love number k2 written with vectors, without a harmonic: the gradient of
    /// k2 (GM_j / D³) (R⁵ / r³) P2(u·v), u the unit position and v the unit direction of the body that raises it. ∂a/∂r by the fourth-order
    /// central differences of that force, 1 km apart.
    /// </summary>
    private static (Vector3 Acceleration, double[] Partials) Exact(double k2, double radius, CelestialItem centre, StateVector state, CelestialItem[] raisers)
    {
        var bodies = raisers.Select(body => (body.EphemerisGM, Position: body.GetEphemeris(state.Epoch, centre, state.Frame, Aberration.None).ToStateVector().Position)).ToArray();
        Vector3 At(Vector3 position)
        {
            double r = position.Magnitude();
            var u = position / r;
            var sum = Vector3.Zero;
            foreach (var (gm, raiser) in bodies)
            {
                double d = raiser.Magnitude();
                var v = raiser / d;
                double c = u.Dot(v);
                sum += (u * (3.0 - 15.0 * c * c) + v * (6.0 * c)) * (0.5 * k2 * gm / (d * d * d) * System.Math.Pow(radius, 5) / System.Math.Pow(r, 4));
            }

            return sum;
        }

        const double h = 1000.0;
        var partials = new double[9];
        Vector3[] axes = [Vector3.VectorX, Vector3.VectorY, Vector3.VectorZ];
        for (int j = 0; j < 3; j++)
        {
            var column = ((At(state.Position + axes[j] * h) - At(state.Position - axes[j] * h)) * 8.0 -
                          (At(state.Position + axes[j] * (2.0 * h)) - At(state.Position - axes[j] * (2.0 * h)))) / (12.0 * h);
            (partials[j], partials[3 + j], partials[6 + j]) = (column.X, column.Y, column.Z);
        }

        return (At(state.Position), partials);
    }

    public static TheoryData<string, string, double> Cases => new()
    {
        { "Moon", "Earth", 0.02405 },
        { "Moon", "Earth,Sun", 0.02405 },
        { "Moon", "Sun,Jupiter,Earth", 0.02405 },
        { "Earth", "Moon,Sun", 0.3 },
        { "Earth", "Venus,Moon,Jupiter,Sun", 0.3 }
    };

    private static CelestialItem Raiser(string name) => name switch
    {
        "Earth" => PlanetsAndMoons.EarthBody,
        "Moon" => PlanetsAndMoons.MoonBody,
        "Sun" => Stars.SunBody,
        "Venus" => new Barycenter(2),
        _ => new Barycenter(5)
    };

    /// <summary>The tide by a Love number is the exact force, and its partials, whatever the body and the number of those that raise it.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void TheTideOfALoveNumber_IsTheExactForce(string centre, string bodies, double loveNumber)
    {
        // Arrange
        var raisers = bodies.Split(',').Select(Raiser).ToArray();
        bool moon = centre == "Moon";
        var tide = Love(loveNumber, raisers);
        var model = moon ? OfMoon(tide) : OfEarth(tide);
        var body = new CelestialBody(moon ? PlanetsAndMoons.Moon : PlanetsAndMoons.Earth, model);
        var still = new CelestialBody(moon ? PlanetsAndMoons.Moon : PlanetsAndMoons.Earth, model.WithoutTides());
        double radius = moon ? 1738000.0 : 6378136.3;
        foreach (var direction in new[] { new Vector3(1.0, 0.2, -0.4), new Vector3(-0.3, -1.0, 0.9), new Vector3(0.05, 0.1, 1.0) })
        {
            StateVector Of(CelestialBody about) => new(direction.Normalize() * (1.06 * radius), new Vector3(100.0, 200.0, 1500.0), about, Epoch, Frames.Frame.ICRF);
            var (expected, expectedPartials) = Exact(loveNumber, radius, body, Of(body), raisers);

            // Act
            var gravity = still.EvaluateGravitationalAcceleration(Of(still));
            var actual = body.EvaluateGravitationalAcceleration(Of(body)) - gravity;
            var partials = Partials(body, Of(body)).Zip(Partials(still, Of(still)), (a, b) => a - b).ToArray();

            // Assert: the tide is the difference of two gravities, a million times larger, whose rounding it carries
            double error = (actual - expected).Magnitude();
            double scale = expectedPartials.Max(System.Math.Abs);
            double partialError = partials.Zip(expectedPartials, (a, b) => System.Math.Abs(a - b)).Max();
            _output.WriteLine(FormattableString.Invariant(
                $"MEASURE tide {centre} {bodies}: {expected.Magnitude():E3} m/s2, error {error / gravity.Magnitude():E2} of the gravity, {error / expected.Magnitude():E2} of the tide; partials {partialError / scale:E2}"));
            Assert.InRange(error / gravity.Magnitude(), 0.0, 1e-15);
            Assert.InRange(partialError / scale, 0.0, 5e-9);
        }

        static double[] Partials(CelestialBody about, StateVector state)
        {
            var dadr = new double[9];
            new GravitationalAcceleration(about, about.CreatePropagationField()).AccumulateStatePartials(state, default, dadr, new double[9]);
            return dadr;
        }
    }

    [Fact]
    public void ALoveNumber_IsRefusedWhereItCannotBeUsed()
    {
        // Arrange
        var earth = PlanetsAndMoons.EarthBody;
        var spacecraft = new Spacecraft(-874101, "RAISER", 100.0, new StateVector(new Vector3(7e6, 0.0, 0.0), new Vector3(0.0, 7.5e3, 0.0),
            earth, Epoch, Frames.Frame.ICRF));

        // Act & Assert
        foreach (double number in new[] { 0.0, -0.1, 1.51, double.NaN, double.PositiveInfinity })
        {
            Assert.Equal("loveNumber", Assert.Throws<ArgumentOutOfRangeException>(() => Love(number, earth)).ParamName);
        }

        foreach (var system in new[] { TideSystem.ZeroTide, TideSystem.MeanTide })
        {
            Assert.Equal("tideSystem", Assert.Throws<ArgumentException>(() => SolidTide.FromLoveNumber(0.02, system, earth)).ParamName);
        }

        Assert.Equal("tideSystem", Assert.Throws<ArgumentOutOfRangeException>(() => SolidTide.FromLoveNumber(0.02, (TideSystem)9, earth)).ParamName);
        Assert.Throws<ArgumentNullException>(() => Love(0.02, null));
        foreach (var bodies in new[] { [], [null], [earth, new CelestialBody(PlanetsAndMoons.Earth)], new CelestialItem[] { earth, spacecraft } })
        {
            Assert.Equal("bodies", Assert.Throws<ArgumentException>(() => Love(0.02, bodies)).ParamName);
        }
    }

    [Fact]
    public void TheTideOfTheConventions_IsRefusedOffTheEarth_AndInAMeanTideModel()
    {
        // Act
        var onTheMoon = Assert.Throws<ArgumentException>(() => OfMoon(SolidTide.Iers2010(TideSystem.TideFree)));

        // Assert
        Assert.Equal("tide", onTheMoon.ParamName);
        Assert.Contains("FromLoveNumber", onTheMoon.Message, StringComparison.Ordinal);
        Assert.Equal("tideSystem", Assert.Throws<ArgumentException>(() => SolidTide.Iers2010(TideSystem.MeanTide)).ParamName);
        Assert.Equal("tideSystem", Assert.Throws<ArgumentOutOfRangeException>(() => SolidTide.Iers2010((TideSystem)9)).ParamName);
    }

    [Fact]
    public void AModel_RefusesAMissingTide_AndABodyThatRaisesItsOwn()
    {
        Assert.Equal("tide", Assert.Throws<ArgumentNullException>(() => OfMoon(null)).ParamName);
        Assert.Equal("tide", Assert.Throws<ArgumentException>(() => OfMoon(Love(0.02, PlanetsAndMoons.EarthBody, PlanetsAndMoons.MoonBody))).ParamName);
        // The barycentre of the Earth and the Moon lies inside the Earth
        Assert.Equal("tide", Assert.Throws<ArgumentException>(() => OfEarth(Love(0.3, new Barycenter(3)))).ParamName);
    }

    [Fact]
    public void Tides_AreValues()
    {
        // Arrange
        var tide = Love(0.02405, PlanetsAndMoons.EarthBody, Stars.SunBody);
        var same = Love(0.02405, new CelestialBody(Stars.Sun), new CelestialBody(PlanetsAndMoons.Earth));

        // Act & Assert: whatever the order of the bodies, and whatever their instances
        Assert.Equal(tide, same);
        Assert.Equal(tide.GetHashCode(), same.GetHashCode());
        Assert.Equal(OfMoon(tide), OfMoon(same));
        Assert.True(tide.Equals((object)same));
        Assert.NotEqual(tide, Love(0.0241, PlanetsAndMoons.EarthBody, Stars.SunBody));
        Assert.NotEqual(tide, Love(0.02405, PlanetsAndMoons.EarthBody));
        Assert.NotEqual(tide, Love(0.02405, PlanetsAndMoons.EarthBody, new Barycenter(5)));
        Assert.NotEqual(tide, SolidTide.None);
        Assert.False(tide.Equals(null));
        Assert.NotEqual(OfMoon(tide), OfMoon(SolidTide.None));
        Assert.Equal(SolidTide.Iers2010(TideSystem.TideFree), SolidTide.Iers2010(TideSystem.TideFree));
        Assert.Equal(SolidTide.Iers2010(TideSystem.TideFree).GetHashCode(), SolidTide.Iers2010(TideSystem.TideFree).GetHashCode());
        Assert.NotEqual(SolidTide.Iers2010(TideSystem.TideFree), SolidTide.Iers2010(TideSystem.ZeroTide));
        Assert.Equal(SolidTide.None.GetHashCode(), SolidTide.None.GetHashCode());
        Assert.Equal(TideSystem.TideFree, tide.TideSystem);
        Assert.Null(SolidTide.None.TideSystem);
        Assert.Contains("0.02405", OfMoon(tide).Description, StringComparison.Ordinal);
        Assert.Contains("IERS", GeopotentialModelParameters.Egm2008(4).Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// The tide is that of the bodies given, whatever the propagation: its third bodies, its centre (the Sun) and the order of the
    /// bodies change nothing of what the tide adds.
    /// </summary>
    [Fact]
    public void APropagation_ComputesTheTideOfTheBodiesGiven_WhateverItsThirdBodies()
    {
        // Arrange
        var window = new Window(Epoch, Epoch.AddHours(12.0));
        var model = OfMoon(Love(0.02405, PlanetsAndMoons.EarthBody, Stars.SunBody));
        CelestialItem[] both = [new CelestialBody(PlanetsAndMoons.Earth), new CelestialBody(Stars.Sun)];
        PropagationSolution Run(int id, GeopotentialModelParameters field, CelestialItem[] bodies) =>
            new Spacecraft(id, $"TM{-id}", 1000.0, new StateVector(new Vector3(1.85e6, 1e4, 2e4), new Vector3(10.0, 900.0, 1350.0),
                new CelestialBody(PlanetsAndMoons.Moon), Epoch, Frames.Frame.ICRF)).Propagate(window, new PropagationOptions { Geopotential = field, ThirdBodies = bodies });
        double Shift(int id, CelestialItem[] bodies) =>
            (Run(id, model, bodies).GetStateVector(window.EndDate).Position - Run(id - 1, model.WithoutTides(), bodies).GetStateVector(window.EndDate).Position).Magnitude();

        // Act
        double alone = Shift(-874110, []);
        double listed = Shift(-874112, both);

        // Assert
        Assert.InRange(alone, 1.0, 100.0);
        Assert.InRange(alone / listed, 0.98, 1.02);
        Assert.Equal(Run(-874114, model, both).GetStateVector(window.EndDate), Run(-874115, OfMoon(Love(0.02405, Stars.SunBody, PlanetsAndMoons.EarthBody)), both).GetStateVector(window.EndDate) , StateComparer.Instance);
    }

    private sealed class StateComparer : IEqualityComparer<StateVector>
    {
        internal static readonly StateComparer Instance = new();

        public bool Equals(StateVector x, StateVector y) => x!.Position == y!.Position && x.Velocity == y.Velocity;

        public int GetHashCode(StateVector obj) => 0;
    }

    /// <summary>A body without data is refused when the propagation starts, naming the body and the way without the tide.</summary>
    [Fact]
    public void ABodyWithoutPosition_IsRefusedBeforeTheRun()
    {
        // Arrange: the kernels do not hold the centre of Jupiter
        var tide = Love(0.02405, new CelestialBody(PlanetsAndMoons.Jupiter));
        var spacecraft = new Spacecraft(-874120, "NOJUPITER", 1000.0, new StateVector(new Vector3(1.85e6, 1e4, 2e4), new Vector3(10.0, 900.0, 1350.0),
            new CelestialBody(PlanetsAndMoons.Moon), Epoch, Frames.Frame.ICRF));

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() =>
            spacecraft.Propagate(new Window(Epoch, TimeSpan.FromHours(1.0)), new PropagationOptions { Geopotential = OfMoon(tide) }));

        // Assert
        Assert.Contains("JUPITER", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WithoutTides", exception.Message, StringComparison.Ordinal);
        Assert.False(spacecraft.IsPropagated);
    }

    /// <summary>
    /// A model in the axes that the data give its body follows the body-fixed frame of that body: the ITRS of the process once the
    /// Earth orientation parameters are set, as EGM2008. Axes given otherwise are kept.
    /// </summary>
    [Fact]
    public void AModelInTheAxesOfTheData_FollowsTheFrameOfTheBody()
    {
        // Arrange
        var iers = SolidTide.Iers2010(TideSystem.TideFree);
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        Vector3 Gravity(GeopotentialModelParameters model)
        {
            var earth = new CelestialBody(PlanetsAndMoons.Earth, model);
            return earth.EvaluateGravitationalAcceleration(new StateVector(new Vector3(4.1e6, -3.9e6, 3.7e6), new Vector3(5000.0, 5200.0, -300.0),
                earth, Epoch, Frames.Frame.ICRF));
        }

        // Act
        var egm2008 = Gravity(GeopotentialModelParameters.Egm2008(8));

        // Assert
        Assert.Equal(egm2008, Gravity(OfEarth(iers)));
        Assert.Equal(egm2008, Gravity(OfEarth(iers, axes: new Frames.Frame("itrf93"))));
        Assert.NotEqual(egm2008, Gravity(OfEarth(iers, axes: new Frames.Frame("IAU_EARTH"))));
    }
}
