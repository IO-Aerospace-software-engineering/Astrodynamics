// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.SolarSystemObjects;
using Xunit;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// #936 (decided by S. Guillet, 2026-12-07): both <see cref="Star"/> constructors refuse a catalog number outside 0 to
/// 1147483647 (<c>int.MaxValue</c> − 1000000000), the range whose identifier, 1000000000 plus the catalog number, is a
/// star's (<see cref="CelestialItem.IsStar"/> since #931), with <see cref="ArgumentOutOfRangeException"/> naming
/// <c>catalogNumber</c>, first, before anything is built or read. Before, a negative catalog number gave an identifier
/// below 1000000000 (from -999998999 to -1 an asteroid's, SPICE-backed, or a site's; below, the Sun's, a planet's, a
/// moon's, a barycentre's, a Lagrange point's or a spacecraft's) and
/// one above 1147483647 overflowed to a negative identifier, a spacecraft's, the star keeping its catalog number.
/// </summary>
/// <remarks>
/// The references are the identifier rules of <see cref="CelestialItem"/> (<see cref="StarIdentifierRangeTests"/>): the
/// bounds 0 and 1147483647 give 1000000000 and <c>int.MaxValue</c>, both stars; -1 and 1147483648 the first values outside,
/// <c>int.MinValue</c> and <c>int.MaxValue</c> the ends of the type.
/// </remarks>
public class StarCatalogNumberRangeTests
{
    public StarCatalogNumberRangeTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static readonly TimeSystem.Time Epoch = TimeSystem.Time.J2000Tdb;

    // The name of the star of a catalog number, unique to this class, so that a search of the observers' satellites finds
    // only what this class built
    private static string NameOf(int catalogNumber) => "IOA_936_STAR_" + catalogNumber;

    // Both constructors, the second with a radial velocity that is not 0 (#723), of valid parameters but the ones given
    private static Star Build(bool withRadialVelocity, int catalogNumber, string name = null, double mass = 1.0e30, double parallax = 0.3792,
        string spectralType = "G2V", double radialVelocity = 1000.0)
    {
        name ??= NameOf(catalogNumber);
        var coordinates = Equatorial.FromRightAscensionDeclination(1.0, 0.5, Epoch);
        return withRadialVelocity
            ? new Star(catalogNumber, name, mass, spectralType, 2.0, parallax, coordinates, 1.0e-6, 1.0e-6, 0.0, 0.0, 0.0, 0.0, Epoch, radialVelocity)
            : new Star(catalogNumber, name, mass, spectralType, 2.0, parallax, coordinates, 1.0e-6, 1.0e-6, 0.0, 0.0, 0.0, 0.0, Epoch);
    }

    public static TheoryData<bool, int> RefusedCatalogNumbers => new()
    {
        { false, -1 }, { false, 1147483648 }, { false, int.MinValue }, { false, int.MaxValue },
        { true, -1 }, { true, 1147483648 }, { true, int.MinValue }, { true, int.MaxValue }
    };

    public static TheoryData<bool, int> AcceptedCatalogNumbers => new()
    {
        { false, 0 }, { false, 1147483647 },
        { true, 0 }, { true, 1147483647 }
    };

    [Theory]
    [MemberData(nameof(RefusedCatalogNumbers))]
    public void Constructor_CatalogNumberOutsideTheRange_ThrowsArgumentOutOfRangeNamingCatalogNumber(bool withRadialVelocity, int catalogNumber)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => Build(withRadialVelocity, catalogNumber));

        Assert.Equal("catalogNumber", exception.ParamName);
        Assert.Equal(catalogNumber, (int)exception.ActualValue);
        Assert.Contains("from 0 to 1147483647", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(AcceptedCatalogNumbers))]
    public void Constructor_CatalogNumberAtABound_IsAStarOfItsIdentifier(bool withRadialVelocity, int catalogNumber)
    {
        var star = Build(withRadialVelocity, catalogNumber);

        Assert.Equal(catalogNumber, star.CatalogNumber);
        Assert.Equal(1000000000 + catalogNumber, star.NaifId);
        Assert.True(star.IsStar);
        Assert.False(star.IsAsteroid);
        Assert.False(star.IsSpacecraft);
        Assert.False(star.IsSpiceBacked);
    }

    [Fact]
    public void MaximumCatalogNumber_IsIntMaxValueLessTheFirstStarIdentifier()
    {
        Assert.Equal(1147483647, Star.MaximumCatalogNumber);
        Assert.Equal(int.MaxValue, CelestialItem.FirstStarNaifId + Star.MaximumCatalogNumber);
    }

    [Theory]
    [MemberData(nameof(RefusedCatalogNumbers))]
    public void Constructor_CatalogNumberOutsideTheRange_IsCheckedFirst(bool withRadialVelocity, int catalogNumber)
    {
        // Every other argument the constructors check is refused too: the catalog number is named, checked before the name
        // and the mass (the base constructor's checks), the parallax, the spectral type and the radial velocity
        Assert.Equal("catalogNumber", Assert.Throws<ArgumentOutOfRangeException>(() => Build(withRadialVelocity, catalogNumber, name: "", mass: double.NaN,
            parallax: 0.0, spectralType: null, radialVelocity: double.NaN)).ParamName);
        Assert.Equal("catalogNumber", Assert.Throws<ArgumentOutOfRangeException>(() => Build(withRadialVelocity, catalogNumber, name: "")).ParamName);
        Assert.Equal("catalogNumber", Assert.Throws<ArgumentOutOfRangeException>(() => Build(withRadialVelocity, catalogNumber, mass: -1.0)).ParamName);
        Assert.Equal("catalogNumber", Assert.Throws<ArgumentOutOfRangeException>(() => Build(withRadialVelocity, catalogNumber, parallax: 0.0)).ParamName);
        Assert.Equal("catalogNumber", Assert.Throws<ArgumentOutOfRangeException>(() => Build(withRadialVelocity, catalogNumber, spectralType: null)).ParamName);
        // The radial velocity is read by the second constructor only (the first gives it 0)
        Assert.Equal("catalogNumber", Assert.Throws<ArgumentOutOfRangeException>(() => Build(true, catalogNumber, radialVelocity: double.NaN)).ParamName);
        Assert.Equal("catalogNumber", Assert.Throws<ArgumentOutOfRangeException>(() => Build(true, catalogNumber, radialVelocity: 2.0e8)).ParamName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Constructor_CatalogNumberInTheRange_KeepsTheOtherChecks(bool withRadialVelocity)
    {
        // The order of the other checks is unchanged: the name, then the mass, then the parallax
        Assert.Throws<ArgumentException>(() => Build(withRadialVelocity, 936, name: "", mass: double.NaN));
        Assert.Equal("mass", Assert.Throws<ArgumentOutOfRangeException>(() => Build(withRadialVelocity, 936, mass: double.NaN, parallax: 0.0)).ParamName);
        Assert.Equal("parallax", Assert.Throws<ArgumentOutOfRangeException>(() => Build(withRadialVelocity, 936, parallax: 0.0)).ParamName);
    }

    [Theory]
    [MemberData(nameof(RefusedCatalogNumbers))]
    public void Constructor_CatalogNumberOutsideTheRange_LeavesNothingRegistered(bool withRadialVelocity, int catalogNumber)
    {
        // A refused star is not built: the check is the argument of the base constructor, which registers the item last
        // (RegisterWithObserver). The search of the observers below holds by construction whatever the check, since a star
        // has no initial orbit and so registers with no observer (the next test): it states that the refusal keeps that
        // rule, and only the Assert.Throws above detects a missing check. The observers are those a star could be read
        // about, and those of the identifiers the overflow or a negative catalog number gave (the Earth for a spacecraft,
        // the Sun for an asteroid)
        Assert.Throws<ArgumentOutOfRangeException>(() => Build(withRadialVelocity, catalogNumber));

        var name = NameOf(catalogNumber);
        CelestialItem[] observers = [Stars.SunBody, Barycenters.SolarSystemBarycenter, PlanetsAndMoons.EarthBody];
        foreach (var observer in observers)
        {
            Assert.DoesNotContain(observer.Satellites, item => item.Name == name);
        }
    }

    [Fact]
    public void Constructor_CatalogNumberAtABound_RegistersWithNoObserver()
    {
        // The rule the refusal keeps: a star built is listed by no observer either
        var star = Build(false, Star.MaximumCatalogNumber, name: "IOA_936_STAR_REGISTRATION");

        Assert.Null(star.InitialOrbitalParameters);
        CelestialItem[] observers = [Stars.SunBody, Barycenters.SolarSystemBarycenter, PlanetsAndMoons.EarthBody];
        Assert.All(observers, observer => Assert.DoesNotContain(star, observer.Satellites.ToArray()));
    }
}
