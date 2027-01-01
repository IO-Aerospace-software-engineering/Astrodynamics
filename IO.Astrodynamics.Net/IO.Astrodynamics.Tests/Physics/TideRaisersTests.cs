// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Runtime.Intrinsics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Physics;

/// <summary>The Moon and the Sun of the tides, read and turned together: the doubles of the reads and rotations of one body.</summary>
public class TideRaisersTests
{
    private static readonly TimeSystem.Time Start = new(new DateTime(2025, 3, 5), TimeScale.TDB);

    private static readonly CelestialItem[] MoonAndSun = [PlanetsAndMoons.MoonBody, Stars.SunBody];

    public TideRaisersTests() => TestKernels.EnsureSolarSystem();

    private static PropagationEphemerisCache Cache(ILocalizable observer, params CelestialItem[] bodies) =>
        new(new Window(Start, TimeSpan.FromHours(4.0)), Array.ConvertAll(bodies, body => (body, Aberration.None)), observer,
            Frames.Frame.ICRF, TimeSpan.FromSeconds(60.0));

    [Fact]
    public void TheRotation_IsThatOfAVector_BitForBit()
    {
        // Arrange
        var random = new Random(20270101);
        var gm = Vector128.Create(4.9e12, 1.3e20);
        double Next() => random.NextDouble() - 0.5;
        for (int i = 0; i < 500; i++)
        {
            var moon = new Vector3(Next(), Next(), Next()) * 8e8;
            var sun = new Vector3(Next(), Next(), Next()) * 3e11;
            var rotation = new Quaternion(Next(), Next(), Next(), Next()).Normalize();

            // Act
            var turned = new TideRaiserPair(moon, sun, gm).Rotate(rotation);

            // Assert
            AssertAre(moon.Rotate(rotation), sun.Rotate(rotation), turned);
        }
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(5025.3)]
    [InlineData(14400.0)]
    // Past the grid, the data provider
    [InlineData(20000.0)]
    public void TheRead_IsThatOfEachBody_BitForBit(double seconds)
    {
        // Arrange
        var cache = Cache(PlanetsAndMoons.EarthBody, PlanetsAndMoons.MoonBody, Stars.SunBody);
        var raisers = new TideRaisers(cache, PlanetsAndMoons.EarthBody, MoonAndSun);
        var epoch = Start.AddSeconds(seconds);

        // Act
        var read = new TideRaiserPair[1];
        raisers.Read(epoch, cache.SecondsOf(epoch), read);
        var positions = read[0];

        // Assert
        Assert.True(raisers.AreHeld);
        AssertAre(cache.GetPosition(PlanetsAndMoons.Moon.NaifId, Aberration.None, epoch),
            cache.GetPosition(Stars.Sun.NaifId, Aberration.None, epoch), positions);
    }

    /// <summary>A cache about the barycentre of the solar system gives them from the Earth, when it holds the Earth.</summary>
    [Fact]
    public void AboutTheBarycentre_TheyAreReadFromTheEarth()
    {
        // Arrange
        var barycentre = Barycenters.SolarSystemBarycenter;
        var cache = Cache(barycentre, PlanetsAndMoons.MoonBody, Stars.SunBody, PlanetsAndMoons.EarthBody);
        var raisers = new TideRaisers(cache, PlanetsAndMoons.EarthBody, MoonAndSun);
        var epoch = Start.AddSeconds(5025.3);

        // Act
        var read = new TideRaiserPair[1];
        raisers.Read(epoch, cache.SecondsOf(epoch), read);
        var positions = read[0];

        // Assert: the centimetre on 4e8 m and on 1.5e11 m, where the tide needs 1e-6
        var moon = PlanetsAndMoons.MoonBody.GetEphemeris(epoch, PlanetsAndMoons.EarthBody).Position;
        var sun = Stars.SunBody.GetEphemeris(epoch, PlanetsAndMoons.EarthBody).Position;
        Assert.InRange((new Vector3(positions.X[0], positions.Y[0], positions.Z[0]) - moon).Magnitude(), 0.0, 1e-2);
        Assert.InRange((new Vector3(positions.X[1], positions.Y[1], positions.Z[1]) - sun).Magnitude(), 0.0, 1e-2);
        Assert.False(new TideRaisers(Cache(barycentre, PlanetsAndMoons.MoonBody, Stars.SunBody), PlanetsAndMoons.EarthBody, MoonAndSun).AreHeld);
        Assert.False(new TideRaisers(Cache(PlanetsAndMoons.EarthBody, PlanetsAndMoons.MoonBody), PlanetsAndMoons.EarthBody, MoonAndSun).AreHeld);
    }

    /// <summary>
    /// The tide kept from the last evaluation serves the same time only: a force evaluated at several times, back and forth,
    /// with its partials, with and without its cache, gives at each the doubles of a force that evaluates nothing else.
    /// </summary>
    [Fact]
    public void TheTideKept_ServesTheSameTimeOnly()
    {
        // Arrange
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start, GeopotentialModelParameters.Egm2008(6));
        var caches = new[]
        {
            Cache(PlanetsAndMoons.EarthBody, PlanetsAndMoons.MoonBody, Stars.SunBody),
            Cache(PlanetsAndMoons.EarthBody, PlanetsAndMoons.MoonBody, Stars.SunBody),
            null
        };
        var force = new GravitationalAcceleration(earth, earth.CreatePropagationField());

        foreach (var (hours, cache) in new[] { (1.0, 0), (1.0, 0), (3.5, 0), (1.0, 0), (1.0, 1), (3.5, 2), (1.0, 0), (1.0, 2), (3.5, 2), (3.5, 1) })
        {
            var state = new StateVector(new Vector3(6.9e6, 1e5, -2e5), new Vector3(0.0, 5e3, 5.6e3), earth, Start.AddHours(hours), Frames.Frame.ICRF);
            var alone = new GravitationalAcceleration(earth, earth.CreatePropagationField()) { EphemerisCache = caches[cache] };
            force.EphemerisCache = caches[cache];

            // Act & Assert
            Assert.Equal(alone.Apply(state), force.Apply(state));
            Assert.Equal(Partials(alone, state), Partials(force, state));
        }

        static double[] Partials(GravitationalAcceleration force, StateVector state)
        {
            var dadr = new double[9];
            force.AccumulateStatePartials(state, default, dadr, new double[9]);
            return dadr;
        }
    }

    private static void AssertAre(in Vector3 moon, in Vector3 sun, in TideRaiserPair positions)
    {
        Assert.Equal(moon, new Vector3(positions.X[0], positions.Y[0], positions.Z[0]));
        Assert.Equal(sun, new Vector3(positions.X[1], positions.Y[1], positions.Z[1]));
    }
}
