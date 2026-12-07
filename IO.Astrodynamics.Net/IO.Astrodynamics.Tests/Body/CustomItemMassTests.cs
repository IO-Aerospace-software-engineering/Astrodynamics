// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Body;

using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// #929 (decided by S. Guillet, 2026-12-07): every public path that builds a celestial item from a custom mass refuses a
/// mass that is NaN, ±Infinity or negative with <see cref="ArgumentOutOfRangeException"/> naming <c>mass</c>, before
/// anything is built or read; a mass of 0 stays accepted (its GM of 0 is refused where a GM is needed, #863 and #913),
/// and a valid mass gives the item of before, its GM the mass times <see cref="IO.Astrodynamics.Constants.GravitationalConstant"/>. The
/// paths: the protected constructor of <see cref="CelestialItem"/> from custom parameters, the protected custom
/// constructor of <see cref="CelestialBody"/>, the two public constructors of <see cref="Star"/>, and the two
/// <see cref="Spacecraft"/> constructors, whose own check of #800 comes first (the kernel-backed one before it reads the
/// kernels, a mass of 0 accepted there by <c>InputRangeTests</c>). Before, the base refused only a negative
/// mass, with <see cref="ArgumentException"/> naming no parameter, and accepted NaN and +Infinity, a NaN or infinite GM
/// with them.
/// </summary>
public class CustomItemMassTests
{
    public CustomItemMassTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static readonly Time Epoch = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);

    // The protected constructor of CelestialItem from custom parameters
    private sealed class CustomItem(double mass, IO.Astrodynamics.OrbitalParameters.OrbitalParameters orbit = null)
        : CelestialItem(-929001, "IOA_929_ITEM", mass, orbit);

    // The protected custom constructor of CelestialBody
    private sealed class CustomBody(double mass, IO.Astrodynamics.OrbitalParameters.OrbitalParameters orbit = null)
        : CelestialBody(929002, "IOA_929_BODY", mass, 1000.0, 1000.0, orbit);

    private static Star NewStar(double mass) =>
        new(929, "IOA_929_STAR", mass, "G2V", 2.0, 0.3792, Equatorial.FromRightAscensionDeclination(1.0, 0.5, Epoch),
            1.0e-6, 1.0e-6, 0.0, 0.0, 0.0, 0.0, Epoch);

    private static Star NewStarWithRadialVelocity(double mass) =>
        new(929, "IOA_929_STAR", mass, "G2V", 2.0, 0.3792, Equatorial.FromRightAscensionDeclination(1.0, 0.5, Epoch),
            1.0e-6, 1.0e-6, 0.0, 0.0, 0.0, 0.0, Epoch, 1000.0);

    private static Spacecraft NewSpacecraft(double mass) =>
        new(-929, "IOA_929_SC", mass, OrbitAbout(new CelestialBody(PlanetsAndMoons.Earth)));

    private static StateVector OrbitAbout(CelestialItem observer) =>
        new(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7.5e3, 0.0), observer, Epoch, Frame.ICRF);

    private static CelestialItem Build(string path, double mass) => path switch
    {
        "CelestialItem" => new CustomItem(mass),
        "CelestialBody" => new CustomBody(mass),
        "Star" => NewStar(mass),
        "Star with radial velocity" => NewStarWithRadialVelocity(mass),
        _ => NewSpacecraft(mass)
    };

    public static TheoryData<string, double> RefusedMasses
    {
        get
        {
            var data = new TheoryData<string, double>();
            foreach (var path in Paths)
            {
                foreach (var mass in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1.0, -double.Epsilon, double.MinValue })
                {
                    data.Add(path, mass);
                }
            }

            return data;
        }
    }

    private static readonly string[] Paths = ["CelestialItem", "CelestialBody", "Star", "Star with radial velocity", "Spacecraft"];

    public static TheoryData<string> AllPaths
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var path in Paths)
            {
                data.Add(path);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(RefusedMasses))]
    public void Constructor_MassNotFiniteOrNegative_ThrowsArgumentOutOfRangeNamingMass(string path, double mass)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => Build(path, mass));
        Assert.Equal("mass", exception.ParamName);
        Assert.Equal(mass, (double)exception.ActualValue);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(-1.0)]
    public void KernelBackedSpacecraft_MassNotFiniteOrNegative_ThrowsNamingMassBeforeTheKernels(double mass)
    {
        // No kernel holds the id -929929: the mass is refused before the kernels are read (#800)
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => new Spacecraft(-929929, "IOA_929_KSC", mass: mass));
        Assert.Equal("mass", exception.ParamName);
    }

    [Theory]
    [MemberData(nameof(AllPaths))]
    public void Constructor_MassZero_IsAccepted_WithAGmOfZero(string path)
    {
        var item = Build(path, 0.0);
        Assert.Equal(0.0, item.Mass);
        Assert.Equal(0.0, item.GM);
    }

    [Theory]
    [MemberData(nameof(AllPaths))]
    public void Constructor_ValidMass_GivesTheMassAndItsGm(string path)
    {
        // The GM of an item from custom parameters is its mass times G (CelestialItem), bit for bit
        foreach (var mass in new[] { double.Epsilon, 1.0, 420000.0, 1.989e30, double.MaxValue })
        {
            var item = Build(path, mass);
            Assert.Equal(mass, item.Mass);
            Assert.Equal(mass * IO.Astrodynamics.Constants.GravitationalConstant, item.GM);
            Assert.True(double.IsFinite(item.GM));
        }
    }

    [Fact]
    public void Constructor_NegativeZeroMass_IsAcceptedAsBefore()
    {
        // -0 is not negative: accepted before #929, as by the spacecraft check of #800
        var item = new CustomItem(-0.0);
        Assert.Equal(0.0, item.Mass);
        Assert.Equal(0.0, item.GM);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-1.0)]
    public void Constructor_RefusedMass_ListsNothingWithTheObserver(double mass)
    {
        // Before anything is built: a refused item about an observer is not among its satellites
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        Assert.Throws<ArgumentOutOfRangeException>(() => new CustomBody(mass, OrbitAbout(earth)));
        Assert.Empty(earth.Satellites);

        var body = new CustomBody(1.0e20, OrbitAbout(earth));
        Assert.Same(body, Assert.Single(earth.Satellites));
    }

    [Fact]
    public void Constructor_NullNameAndRefusedMass_ThrowsForTheNameFirst()
    {
        // The name is checked first, as before #929
        var exception = Assert.Throws<ArgumentException>(() => new CustomNameItem(null, double.NaN));
        Assert.IsNotType<ArgumentOutOfRangeException>(exception);
    }

    private sealed class CustomNameItem(string name, double mass) : CelestialItem(-929003, name, mass, null);
}
