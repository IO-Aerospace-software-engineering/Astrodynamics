// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.DataProvider;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using Xunit;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// #931 (decided by S. Guillet, 2026-12-07): one rule on both layers for the identifiers of 1000000000 and above, the stars
/// of the library (a <see cref="Star"/> is 1000000000 plus its catalog number). <see cref="CelestialItem.IsStar"/> holds
/// from 1000000000 inclusive and <see cref="CelestialItem.IsAsteroid"/> below it, as the native <c>CelestialBody::IsAsteroid</c>
/// now; <see cref="SpiceApi.GetCelestialBodyInfo"/>, <see cref="SpiceDataProvider"/> and the natural-body constructors
/// (<c>new CelestialBody(id)</c>, <see cref="CelestialItem.Create"/>) refuse the range with
/// <see cref="ArgumentException"/> naming <c>naifId</c> before any read. Before, 1000000000 was neither a star nor an
/// asteroid (a <see cref="Star"/> of catalog number 0 not <see cref="CelestialItem.IsStar"/>, so read from SPICE as an
/// observer, which threw), and the native record of an identifier of the range a kernel names gave the Sun and 0, after
/// which the natural-body constructors threw "Invalid Naif Id" naming no parameter.
/// </summary>
/// <remarks>
/// The bound is checked on both sides, 999999999, 1000000000 and 1000000001; the references are the identifier rules of
/// <see cref="CelestialItem"/> (a custom body of each identifier, no kernel read) and the record SPICE gives for
/// 999999999, an asteroid about the Sun and the solar system barycentre. The tests that need a kernel naming the range are
/// in <see cref="StarIdentifierKernelTests"/>.
/// </remarks>
public class StarIdentifierRangeTests
{
    public StarIdentifierRangeTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    // A body from custom parameters, of the identifier given: no kernel read
    private sealed class CustomBody(int naifId) : CelestialBody(naifId, "IOA_931_" + naifId, 1.0e20, 1000.0, 1000.0);

    // A star of the catalog number given, of the parameters of StarTests.Create
    internal static Star CreateStar(int catalogNumber) => new(catalogNumber, "IOA_931_STAR_" + catalogNumber, 1E+30, "spec", 2, 0.3792,
        Equatorial.FromRightAscensionDeclination(20, 10, TimeSystem.Time.J2000Tdb), 4, 5, 6, 7, 8, 9, TimeSystem.Time.J2000Tdb);

    [Theory]
    [InlineData(999999999, true, false, "Asteroid")]
    [InlineData(1000000000, false, true, "Star")] // neither before #931, its ToString type "Unknown"
    [InlineData(1000000001, false, true, "Star")]
    [InlineData(int.MaxValue, false, true, "Star")]
    public void Categories_StopTheAsteroidsBelowTheStars(int naifId, bool asteroid, bool star, string type)
    {
        // Act
        var body = new CustomBody(naifId);

        // Assert
        Assert.Equal(asteroid, body.IsAsteroid);
        Assert.Equal(star, body.IsStar);
        Assert.Equal(!star, body.IsSpiceBacked);
        Assert.Contains($"Type : {type}", body.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void IdentifierRules_GiveTheSunAndZeroToTheLastAsteroid()
    {
        var body = new CustomBody(999999999);

        Assert.Equal(10, CelestialItem.FindCenterOfMotionId(body));
        Assert.Equal(0, CelestialItem.FindBarycenterOfMotionId(body));
    }

    [Theory]
    [InlineData(1000000000)]
    [InlineData(1000000001)]
    public void IdentifierRules_HoldNoCentreForAStar(int naifId)
    {
        // A star is built from custom parameters, which never search its centre; the natural-body constructors refuse it first
        var body = new CustomBody(naifId);

        Assert.Throws<ArgumentException>(() => CelestialItem.FindCenterOfMotionId(body));
        Assert.Throws<ArgumentException>(() => CelestialItem.FindBarycenterOfMotionId(body));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Star_OfCatalogNumberZero_IsAStar(int catalogNumber)
    {
        // Act
        var star = CreateStar(catalogNumber);

        // Assert
        Assert.Equal(1000000000 + catalogNumber, star.NaifId);
        Assert.True(star.IsStar);
        Assert.False(star.IsAsteroid);
        Assert.False(star.IsSpiceBacked);
    }

    [Fact]
    public void Star_OfCatalogNumberZero_AsObserver_IsReadAsTheStarOfCatalogNumberOne()
    {
        // Arrange: two stars of the same parameters, catalog numbers 0 and 1. Before #931 the star of catalog number 0 was
        // not IsStar, so SPICE-backed, and a read from it went to SPICE, which knows no object 1000000000 and threw
        var star0 = CreateStar(0);
        var star1 = CreateStar(1);
        var epoch = new TimeSystem.Time(2021, 1, 1, 0, 0, 0, TimeSystem.TimeScale.TDB);

        // Act
        var fromStar0 = PlanetsAndMoons.MoonBody.GetEphemeris(epoch, star0, Frames.Frame.ICRF, Aberration.None);
        var fromStar1 = PlanetsAndMoons.MoonBody.GetEphemeris(epoch, star1, Frames.Frame.ICRF, Aberration.None);

        // Assert: the reference-body path of a star, bit for bit the star of catalog number 1, which took it before
        Assert.Equal(fromStar1.Position, fromStar0.Position);
        Assert.Equal(fromStar1.Velocity, fromStar0.Velocity);
        Assert.Same(star0, fromStar0.Observer);
    }

    [Theory]
    [InlineData(1000000000)]
    [InlineData(1000000001)]
    [InlineData(int.MaxValue)]
    public void NaturalBodyReads_RefuseAStarIdentifier_NamingNaifId(int naifId)
    {
        IDataProvider provider = new SpiceDataProvider();
        var epoch = TimeSystem.Time.J2000Tdb;
        Action[] reads =
        [
            () => SpiceApi.Instance.GetCelestialBodyInfo(naifId),
            () => provider.GetCelestialBodyInfo(naifId),
            () => _ = new CelestialBody(naifId),
            () => _ = new CelestialBody(naifId, Frames.Frame.ICRF, epoch),
            () => _ = new CelestialBody(new NaifObject(naifId, "IOA_931"), Frames.Frame.ICRF, epoch),
            () => CelestialItem.Create(naifId),
            () => _ = new Barycenter(naifId),
            // The observer of a read by identifiers, built by CelestialItem.Create
            () => SpiceApi.Instance.ReadEphemeris(epoch, naifId, 399, Frames.Frame.ICRF, Aberration.None)
        ];

        foreach (var read in reads)
        {
            var ex = Assert.Throws<ArgumentException>(read);
            Assert.Equal("naifId", ex.ParamName);
            Assert.Contains($"The NAIF identifier {naifId} is that of a star of the library", ex.Message, StringComparison.Ordinal);
        }
    }

    // A record of the identifier given, of the radii and GM of an asteroid
    private static CelestialBodyInfo Record(int naifId) => new(naifId, "IOA_931_" + naifId, 10, 0, new IO.Astrodynamics.Math.Vector3(1000.0, 1000.0, 1000.0), 1.0e9,
        "IAU_EARTH", 0, double.NaN, double.NaN, double.NaN);

    [Theory]
    [InlineData(1000000000)]
    [InlineData(1000000001)]
    [InlineData(int.MaxValue)]
    public void MemoryDataProvider_RefusesAStarIdentifier_AsTheSpiceProvider(int naifId)
    {
        // A record of the last asteroid stored, so that a star identifier is refused for its range, not for want of a record
        var provider = new MemoryDataProvider();
        provider.AddCelestialBodyInfo(Record(999999999));

        var memory = Assert.Throws<ArgumentException>(() => provider.GetCelestialBodyInfo(naifId));
        var spice = Assert.Throws<ArgumentException>(() => ((IDataProvider)new SpiceDataProvider()).GetCelestialBodyInfo(naifId));

        // The exception, the parameter and the message of the SPICE provider (#931)
        Assert.Equal(typeof(ArgumentException), memory.GetType());
        Assert.Equal("naifId", memory.ParamName);
        Assert.Equal(spice.Message, memory.Message);
    }

    [Theory]
    [InlineData(1000000000)]
    [InlineData(1000000001)]
    [InlineData(int.MaxValue)]
    public void MemoryDataProvider_StoresNoRecordOfAStarIdentifier(int naifId)
    {
        var provider = new MemoryDataProvider();
        var earth = Record(399);

        // A record of the range, alone or after a valid one: refused, naming the array, and nothing stored
        foreach (var records in new[] { new[] { Record(naifId) }, new[] { earth, Record(naifId) } })
        {
            var ex = Assert.Throws<ArgumentException>(() => provider.AddCelestialBodyInfo(records));
            Assert.Equal(typeof(ArgumentException), ex.GetType());
            Assert.Equal("celestialBodyInfos", ex.ParamName);
            Assert.Contains($"the NAIF identifier {naifId}, that of a star of the library", ex.Message, StringComparison.Ordinal);
        }

        var missing = Assert.Throws<ArgumentException>(() => provider.GetCelestialBodyInfo(399));
        Assert.Contains("No celestial body information for the NAIF id 399", missing.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MemoryDataProvider_KeepsTheLastAsteroid()
    {
        var provider = new MemoryDataProvider();
        var asteroid = Record(999999999);
        provider.AddCelestialBodyInfo(asteroid);
        Assert.Same(asteroid, provider.GetCelestialBodyInfo(999999999));
    }

    [Fact]
    public void NaturalBodyReads_OfTheLastAsteroid_KeepTheirRule()
    {
        // No kernel names 999999999: the reads keep SPICE's refusal of an identifier it does not name
        var ex = Assert.Throws<ArgumentException>(() => SpiceApi.Instance.GetCelestialBodyInfo(999999999));
        Assert.Equal("naifId", ex.ParamName);
        Assert.Contains("has no name in SPICE", ex.Message, StringComparison.Ordinal);
        Assert.Equal("naifId", Assert.Throws<ArgumentException>(() => new CelestialBody(999999999)).ParamName);
    }

    [Fact]
    public void RawCallers_RefuseAStarCentre_BeforeSpice()
    {
        // The callers of the identifier rule of the native layer (SpiceApi.IsCelestialBodyId): the centre of the SPK writer, the
        // centre of the element conversions, and an ellipsoid of the occultation search read from the body's information
        var star = CreateStar(0);
        var epoch = TimeSystem.Time.J2000Tdb;
        var states = new StateVector[3];
        for (int i = 0; i < states.Length; i++)
        {
            states[i] = new StateVector(new global::IO.Astrodynamics.Math.Vector3(1.0e9 + i, 0.0, 0.0), new global::IO.Astrodynamics.Math.Vector3(0.0, 1.0, 0.0), star,
                epoch.AddSeconds(60.0 * i), Frames.Frame.ICRF);
        }

        var file = new FileInfo(Path.Combine(Path.GetTempPath(), $"ioa_931_{Guid.NewGuid():N}.bsp"));
        var write = Assert.Throws<ArgumentException>(() => SpiceApi.Instance.WriteEphemeris(file, -931, states));
        Assert.Equal("stateVectors", write.ParamName);
        Assert.Contains("nor a star of the library", write.Message, StringComparison.Ordinal);
        Assert.False(file.Exists);

        var elements = new KeplerianElements(7.0e6, 0.1, 0.5, 0.0, 0.0, 0.0, star, epoch, Frames.Frame.ICRF);
        var convert = Assert.Throws<ArgumentException>(() => SpiceApi.Instance.ConvertConicElementsToStateVector(elements));
        Assert.Equal("keplerianElements", convert.ParamName);
        Assert.Contains("nor a star of the library", convert.Message, StringComparison.Ordinal);

        var search = Assert.Throws<ArgumentException>(() => SpiceApi.Instance.FindWindowsOnOccultationConstraint(
            new TimeSystem.Window(epoch, epoch.AddDays(1.0)), 399, 10, ShapeType.Point, star.NaifId, ShapeType.Ellipsoid,
            OccultationType.Any, Aberration.None, TimeSpan.FromHours(1.0), null, null));
        Assert.Equal("frontBodyId", search.ParamName);
        Assert.Contains("nor a star of the library", search.Message, StringComparison.Ordinal);
    }
}

/// <summary>
/// #931 with a kernel that names the bound: a text kernel of the test names 999999999 (with a frame,
/// <c>OBJECT_IOA_931_ASTEROID_FRAME</c>, so that it builds as a body), 1000000000 and 1000000001. SPICE then names the three
/// (<see cref="SpiceApi.TryGetNaifId"/>); the record and the natural body of 999999999 are those of an asteroid, about the
/// Sun and the solar system barycentre, and every read of 1000000000 and 1000000001 is refused, naming <c>naifId</c>, where
/// before the record gave the Sun and 0 and the constructors threw "Invalid Naif Id" naming no parameter.
/// </summary>
/// <remarks>
/// <c>Data/SolarSystem</c> names none of the three (checked first) and <see cref="KernelShadowing"/> finds no conflict: the
/// kernel redefines nothing. It is loaded and unloaded in <c>finally</c>, its class run alone
/// (<see cref="StarIdentifierNamesCollection"/>), so that no class running in parallel reads those names while they are
/// loaded.
/// </remarks>
[Collection(nameof(StarIdentifierNamesCollection))]
public sealed class StarIdentifierKernelTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("star-identifier-names-");

    public StarIdentifierKernelTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    public void Dispose() => _root.Delete(true);

    [Fact]
    public void KernelNamingTheBound_GivesAnAsteroidBelowAndRefusesTheStars()
    {
        // Arrange
        int[] ids = [999999999, 1000000000, 1000000001];
        string[] names = ["IOA_931_ASTEROID", "IOA_931_STAR_0", "IOA_931_STAR_1"];
        foreach (var name in names)
        {
            Assert.False(SpiceApi.Instance.TryGetNaifId(name, out _));
        }

        var kernel = new FileInfo(Path.Combine(_root.FullName, "ioa_931_names.tk"));
        File.WriteAllText(kernel.FullName,
            "KPL/FK\n\\begindata\n" +
            "   NAIF_BODY_NAME += ( 'IOA_931_ASTEROID', 'IOA_931_STAR_0', 'IOA_931_STAR_1' )\n" +
            "   NAIF_BODY_CODE += ( 999999999, 1000000000, 1000000001 )\n" +
            "   OBJECT_IOA_931_ASTEROID_FRAME = 'ECLIPJ2000'\n" +
            "\\begintext\n");
        Assert.Empty(KernelShadowing.Find([kernel], KernelShadowing.SolarSystem));
        IDataProvider provider = new SpiceDataProvider();

        SpiceApi.Instance.LoadKernels(kernel);
        try
        {
            for (int i = 0; i < ids.Length; i++)
            {
                Assert.True(SpiceApi.Instance.TryGetNaifId(names[i], out int id));
                Assert.Equal(ids[i], id);
            }

            // Act and assert: the last asteroid, as the identifier rules class it
            foreach (var info in new[] { SpiceApi.Instance.GetCelestialBodyInfo(999999999), provider.GetCelestialBodyInfo(999999999) })
            {
                Assert.Equal(999999999, info.NaifId);
                Assert.Equal("IOA_931_ASTEROID", info.Name);
                Assert.Equal(10, info.CenterOfMotionId);
                Assert.Equal(0, info.BarycenterOfMotionId);
                Assert.Equal("ECLIPJ2000", info.FrameName);
            }

            foreach (var body in new[] { new CelestialBody(999999999), CelestialItem.Create(999999999) })
            {
                var asteroid = Assert.IsType<CelestialBody>(body);
                Assert.True(asteroid.IsAsteroid);
                Assert.False(asteroid.IsStar);
                Assert.Equal(10, asteroid.CenterOfMotionId);
                Assert.Equal(0, asteroid.BarycenterOfMotionId);
            }

            // The stars: refused, naming naifId, whatever SPICE names
            foreach (var naifId in new[] { 1000000000, 1000000001 })
            {
                Action[] reads =
                [
                    () => SpiceApi.Instance.GetCelestialBodyInfo(naifId),
                    () => provider.GetCelestialBodyInfo(naifId),
                    () => _ = new CelestialBody(naifId),
                    () => CelestialItem.Create(naifId)
                ];
                foreach (var read in reads)
                {
                    var ex = Assert.Throws<ArgumentException>(read);
                    Assert.Equal("naifId", ex.ParamName);
                    Assert.Contains("is that of a star of the library", ex.Message, StringComparison.Ordinal);
                }

                // An ellipsoid of the occultation search read from the body's information: before, the record of the name
                // gave an empty frame to gfoclt
                var search = Assert.Throws<ArgumentException>(() => SpiceApi.Instance.FindWindowsOnOccultationConstraint(
                    new TimeSystem.Window(TimeSystem.Time.J2000Tdb, TimeSystem.Time.J2000Tdb.AddDays(1.0)), 399, 10,
                    ShapeType.Point, naifId, ShapeType.Ellipsoid, OccultationType.Any, Aberration.None, TimeSpan.FromHours(1.0),
                    null, null));
                Assert.Equal("frontBodyId", search.ParamName);
            }
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(kernel);
        }

        // The names are gone with the kernel
        Assert.False(SpiceApi.Instance.TryGetNaifId("IOA_931_ASTEROID", out _));
        Assert.Throws<ArgumentException>(() => SpiceApi.Instance.GetCelestialBodyInfo(999999999));
    }
}

/// <summary>
/// The collection of <see cref="StarIdentifierKernelTests"/>, run alone after the test classes that run in parallel: no
/// other class reads the names of 999999999, 1000000000 and 1000000001 while its kernel names them (#931).
/// </summary>
[CollectionDefinition(nameof(StarIdentifierNamesCollection), DisableParallelization = true)]
public class StarIdentifierNamesCollection;
