// Copyright 2023. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using IO.Astrodynamics.Exceptions;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

public class TleTests
{
    private readonly ITestOutputHelper _testOutputHelper;

    public TleTests(ITestOutputHelper testOutputHelper)
    {
        _testOutputHelper = testOutputHelper;
        TestKernels.EnsureSolarSystem();
    }

    [Fact]
    public void Create()
    {
        Tle tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
        Assert.ThrowsAny<Exception>(() => new Tle("ISS",
            "",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703"));
        Assert.ThrowsAny<Exception>(() => new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            ""));

        Assert.Equal(6796882.0434342939, tle.MeanSemiMajorAxis, 6); // (GM / n²)^(1/3), GM 3.986004415e14
        Assert.Equal(4.9299999999999999e-05, tle.MeanEccentricity, 6);
        Assert.Equal(0.9013281683026676, tle.MeanInclination, 6);
        Assert.Equal(6.1615568022666061, tle.MeanAscendingNode, 6);
        Assert.Equal(5.6003339639830649, tle.MeanArgumentOfPeriapsis, 6);
        Assert.Equal(0.68479738531249512, tle.MeanMeanAnomaly, 6);
        Assert.Equal(664419082.84759152, tle.Epoch.ToTdb().TimeSpanFromJ2000().TotalSeconds, 6);
        Assert.Equal(0.00016716999999999999, tle.MeanMotionDot, 6);
        Assert.Equal(0.0001027, tle.BStar, 6);
        Assert.Equal(0.0, tle.MeanMotionDDot, 6);
    }

    [Fact]
    public void ToStateVector()
    {
        Tle tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        // 6 h after the TLE epoch. Reference: the SGP4 state of Vallado's code (sgp4 2.27, WGS-72 old, AFSPC mode, the model of
        // CSPICE's evsgp4_c) through GMAT R2026a's TEME -> EarthICRF, "ISS 2021 +6 h" of tools/teme_reference (#451)
        var epoch = new TimeSystem.Time(new DateTime(2021, 1, 20, 18, 50, 13, 663, DateTimeKind.Utc), TimeScale.UTC);
        var stateVector = tle.AtEpoch(epoch).ToStateVector().ToFrame(Frames.Frame.ICRF) as StateVector;

        LabelAssert.Equal(stateVector, tle.ToStateVector(epoch).ToFrame(Frames.Frame.ICRF) as StateVector);
        var reference = Frame.TemeFrameTests.Reference("ISS 2021 +6 h");
        LabelAssert.Equal(epoch, Frame.TemeFrameTests.Instant(reference.Instant));
        var position = Frame.TemeFrameTests.Position(reference.Gmat);
        var velocity = Frame.TemeFrameTests.Velocity(reference.Gmat);
        // Twice the 0.0650 m and 7.73e-5 m/s measured on Linux x64, Windows x64 and macOS arm64 (CI run 47500512305,
        // 2026-12-05), GMAT's TEME (its kinematic terms of the equation of the equinoxes); 0.0660 m and 7.57e-5 m/s before
        // #908 (the t² term of γ̄ of the opposite sign), 0.114 m and 1.3e-4 m/s before #599 (tsince counted in TDB seconds)
        _testOutputHelper.WriteLine($"MEASURE TleTests.ToStateVector: {(stateVector.Position - position).Magnitude():E3} m, " +
                                    $"{(stateVector.Velocity - velocity).Magnitude():E3} m/s");
        Assert.InRange((stateVector.Position - position).Magnitude(), 0.0, 0.13);
        Assert.InRange((stateVector.Velocity - velocity).Magnitude(), 0.0, 1.6e-4);
        Assert.Equal("J2000", stateVector.Frame.Name);
        Assert.Equal(399, stateVector.Observer.NaifId);
        LabelAssert.Equal(epoch, stateVector.Epoch);
    }

    [Fact]
    public void ToOsculating_FailedSgp4_Throws()
    {
        // #454 on the TLE path: 28872 of Vallado's SGP4-VER.TLE is suborbital; CSPICE refuses it (SPICE(SUBORBITAL)) and the
        // native layer returned r = (0, 0, 0), v = (0, 6.95e-307, 6.95e-307) without an exception
        var tle = new Tle("SUBORBITAL", "1 28872U 05037B   05333.02012661  .25992681  00000-0  24476-3 0  1534",
            "2 28872  96.4736 157.9986 0303955 244.0492 110.6523 16.46015938 10708");
        var ex = Assert.Throws<SpiceException>(() => tle.ToOsculating());
        Assert.Contains("SUBORBITAL (1 28872U", ex.Message);
    }

    [Fact]
    public void Constructor_BuildsTheEarthInAnInertialFrame()
    {
        // #597: 11801 of Vallado's set (1980) lies before the Earth's binary PCK; its Earth was built in ITRF93 at the epoch
        // (two SPICE(FRAMEDATANOTFOUND) printed, no exception). Now in ECLIPJ2000, read without any orientation kernel: the
        // Earth about the Earth-Moon barycenter, 4 670 km times the Moon's distance over its mean
        var tle = new Tle("11801", "1 11801U          80230.29629788  .01431103  00000-0  14311-1      13",
            "2 11801  46.7916 230.4354 7318036  47.4722  10.4117  2.28537848    13");
        var earth = tle.Observer.InitialOrbitalParameters;
        Assert.Equal(Frames.Frame.ECLIPJ2000, earth.Frame);
        LabelAssert.Equal(tle.Epoch, earth.Epoch);
        Assert.Equal(3, earth.Observer.NaifId);
        Assert.InRange(earth.ToStateVector().Position.Magnitude(), 4.2e6, 5.0e6);
        Assert.Same(Frames.Frame.TEME, tle.Frame);
        // TEME -> ICRF reads no kernel: the 1980 state converts
        var icrf = tle.ToOsculating().ToFrame(Frames.Frame.ICRF).ToStateVector();
        Assert.InRange(icrf.Position.Magnitude(), 6.0e6, 1.0e8);
    }

    [Fact]
    public void Observation()
    {
        Tle tle = new Tle("CZ-3C DEB", "1 39348U 10057N   24238.91466777  .00000306  00000-0  19116-2 0  9995",
            "2 39348  20.0230 212.2863 7218258 312.9449   5.6833  2.25781763 89468");

        TimeSystem.Time epoch = TimeSystem.Time.Parse("2024-08-26T22:34:20.00000Z");
        var stateVector = tle.ToStateVector(epoch).ToFrame(Frames.Frame.ICRF);

        // Assert.Equal(32718528.303724434, stateVector.Position.X, 1);
        // Assert.Equal(-17501136.957387105, stateVector.Position.Y, 1);
        // Assert.Equal(11592997.485773511, stateVector.Position.Z, 1);
        // Assert.Equal(1808.0437338563306, stateVector.Velocity.X, 1);
        // Assert.Equal(998.49491137687698, stateVector.Velocity.Y, 1);
        // Assert.Equal(29.876025979417708, stateVector.Velocity.Z, 1);
        Assert.Equal("J2000", stateVector.Frame.Name);
        Assert.Equal(399, stateVector.Observer.NaifId);
        Assert.Equal(777983660, stateVector.Epoch.TimeSpanFromJ2000().TotalSeconds, 3);

        Site site = new Site(14, "SiteA", TestHelpers.EarthAtJ2000, new Planetodetic(19.89367 * Astrodynamics.Constants.Deg2Rad, 47.91748 * Astrodynamics.Constants.Deg2Rad, 984));
        var eq = stateVector.RelativeTo(site, Aberration.None).ToEquatorial();

        double ra = eq.RightAscension * Astrodynamics.Constants.Rad2Deg; //So, 331.591° is approximately 22 hours, 6 minutes, and 21.93 seconds
        double dec = eq.Declination * Astrodynamics.Constants.Rad2Deg; //So, 11.859° is approximately 11°51'32.4"

        //SkyField results
        double raSkyField = 331.59;
        double decSkyField = 11.859;

        //Observation results
        double raObs = 331.5980;
        double decObs = 11.8474;


        //Delta relative to observation
        double deltaRAObs = System.Math.Abs(ra - raObs);
        double deltaDecObs = System.Math.Abs(dec - decObs);

        //Delta relative to observation from skyfield
        double deltaRASkyFieldObs = System.Math.Abs(raSkyField - raObs);
        double deltaDecSkyFieldObs = System.Math.Abs(decSkyField - decObs);
        Assert.True(deltaRAObs < deltaRASkyFieldObs);
        Assert.True(deltaDecObs < deltaDecSkyFieldObs);
    }

    [Fact]
    public void Equality()
    {
        Tle tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        Tle tle2 = new Tle("ISS2",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        Assert.NotEqual(tle, tle2);
        Assert.True(tle != tle2);
        Assert.False(tle == tle2);
        Assert.False(tle.Equals(tle2));
        Assert.False(tle.Equals(null));
        Assert.True(tle.Equals(tle));
        Assert.False(tle.Equals((object)tle2));
        Assert.False(tle.Equals((object)null));
        Assert.True(tle.Equals((object)tle));
    }

    [Fact]
    public void InvalidTLE()
    {
        // A wrong checksum: ArgumentException since R21 of #668 (InvalidOperationException before)
        Assert.Throws<ArgumentException>(() => new Tle("ISS",
            "1 25544U 98067A   21021.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703"));
    }

    [Fact]
    public void InvalidLine1()
    {
        Assert.ThrowsAny<Exception>(() => new Tle("ISS",
            "",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703"));
    }

    [Fact]
    public void InvalidLine2()
    {
        Assert.ThrowsAny<Exception>(() => new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            ""));
    }

    [Fact]
    public void EmptyName_IsTheCatalogField()
    {
        // R21 of #668: a set without a name is named by its catalog field (ArgumentException before)
        Assert.Equal("25544", new Tle("",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703").Name);
    }

    [Fact]
    public void CreateFromKeplerian()
    {
        Tle tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        var meanElements = tle.ToMeanKeplerianElements();
        // BSTAR value 0.0001027 corresponds to TLE field " 10270-3" (0.10270 × 10^-3)
        var newtle = Tle.Create(
            meanElements, "ISS", 25544, "98067A", 2570, TleClassification.Unclassified, 0.0001027, 0.00016717, elementSetNumber: 905);
        Assert.Equal(tle.Name, newtle.Name);
        Assert.Equal(tle.Line1, newtle.Line1);
        Assert.Equal(tle.Line2, newtle.Line2);
    }


    [Fact]
    public void Create_InvalidCosparId_ThrowsArgumentException()
    {
        var kep = new KeplerianElements(0.1, 0.2, 0.3, 0.4, 0.5, 0.6, TestHelpers.EarthAtJ2000, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC), Frames.Frame.ICRF);
        string name = "TestSatellite";
        ushort noradId = 12345;
        string cosparId = "123";
        ushort revolutionsAtEpoch = 904;

        Assert.Throws<ArgumentException>(() => Tle.Create(kep, name, noradId, cosparId, revolutionsAtEpoch));
    }

    [Fact]
    public void Create_InvalidElementSetNumber_ThrowsArgumentOutOfRangeException()
    {
        var kep = new KeplerianElements(0.1, 0.2, 0.3, 0.4, 0.5, 0.6, TestHelpers.EarthAtJ2000, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC), Frames.Frame.TEME,
            elementsType: OrbitalElementsType.Mean);
        string name = "TestSatellite";
        ushort noradId = 12345;
        string cosparId = "98067A";
        ushort revolutionsAtEpoch = 904;

        Assert.Throws<ArgumentOutOfRangeException>(() => Tle.Create(kep, name, noradId, cosparId, revolutionsAtEpoch, TleClassification.Unclassified, 0.0001, 0.0, 0.0, 10000));
    }

    [Fact]
    public void Create_InvalidKeplerianElements_ThrowsNullArgumentException()
    {
        string name = "TestSatellite";
        ushort noradId = 12345;
        string cosparId = "98067A";
        ushort revolutionsAtEpoch = 904;

        Assert.Throws<ArgumentNullException>(() => Tle.Create(null, name, noradId, cosparId, revolutionsAtEpoch, TleClassification.Unclassified, 0.0001, 0.0, 0.0, 10000));
    }

    [Fact]
    public void Create_InvalidName_ThrowsNullArgumentException()
    {
        var kep = new KeplerianElements(0.1, 0.2, 0.3, 0.4, 0.5, 0.6, TestHelpers.EarthAtJ2000, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC), Frames.Frame.TEME,
            elementsType: OrbitalElementsType.Mean);
        string name = "";
        ushort noradId = 12345;
        string cosparId = "98067A";
        ushort revolutionsAtEpoch = 904;

        Assert.Throws<ArgumentOutOfRangeException>(() => Tle.Create(kep, name, noradId, cosparId, revolutionsAtEpoch, TleClassification.Unclassified, 0.0001, 0.0, 0.0, 10000));
    }

    [Fact]
    public void ToTLE_ValidOrbit_ReturnsValidTLE()
    {
        var epoch = new TimeSystem.Time(new DateTime(2024, 1, 1), TimeScale.UTC);
        var sv = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 8000.0, 0.0), TestHelpers.EarthAtJ2000, epoch, Frames.Frame.ICRF);
        var tle = sv.ToTle("TestSatellite", 25666, "98067A");
        Assert.NotNull(tle);
        Assert.Equal("TestSatellite", tle.Name);
        var computedSV = tle.ToStateVector().ToFrame(Frames.Frame.ICRF).ToStateVector();
        var deltaP = (sv.Position - computedSV.Position).Magnitude();
        var deltaV = (sv.Velocity - computedSV.Velocity).Magnitude();
        Assert.True(deltaP < 6);
        Assert.True(deltaV < 0.003);
        Assert.True((sv.Velocity - computedSV.Velocity).Magnitude() < 30.0);
        Assert.Equal(sv.Position.X, computedSV.Position.X, (x, y) => System.Math.Abs(x - y) < 0.5);
        Assert.Equal(sv.Position.Y, computedSV.Position.Y, (x, y) => System.Math.Abs(x - y) < 2);
        Assert.Equal(sv.Position.Z, computedSV.Position.Z, (x, y) => System.Math.Abs(x - y) < 6);
        Assert.Equal(sv.Velocity.X, computedSV.Velocity.X, (x, y) => System.Math.Abs(x - y) < 3e-3);
        Assert.Equal(sv.Velocity.Y, computedSV.Velocity.Y, (x, y) => System.Math.Abs(x - y) < 1e-3);
        Assert.Equal(sv.Velocity.Z, computedSV.Velocity.Z, (x, y) => System.Math.Abs(x - y) < 1e-3);
        Assert.Equal(sv.Epoch.TimeSpanFromJ2000().TotalSeconds, computedSV.Epoch.TimeSpanFromJ2000().TotalSeconds, 6);
        Assert.Equal(sv.Frame.Name, computedSV.Frame.Name);
        Assert.Equal(sv.Observer.NaifId, computedSV.Observer.NaifId);
    }

    [Fact]
    public void ToTLE_ValidISSOrbit_ReturnsValidTLE()
    {
        var epoch = new TimeSystem.Time(new DateTime(2024, 1, 1), TimeScale.UTC);
        var sv = new StateVector(new Vector3(5465479.168061836, -4037598.9299125164, 3.8812307310800365), // Position vector (X, Y, Z)
            new Vector3(2821.2352501830983, 3825.849951628489, 6009.392701926987), TestHelpers.EarthAtJ2000, epoch, Frames.Frame.ICRF);
        // BSTAR " 21103-3" = 0.21103 × 10^-3 = 0.00021103
        var config = new IO.Astrodynamics.OrbitalParameters.TleFitOptions { BStar = 0.00021103 };
        var tle = sv.ToTle("TestSatellite", 25666, "98067A", config);
        Assert.NotNull(tle);
        Assert.Equal("TestSatellite", tle.Name);
        var computedSV = tle.ToStateVector().ToFrame(Frames.Frame.ICRF).ToStateVector();
        // The round trip is the residual of the fit, which the text of the TLE quantizes (1e-4 deg on the angles, about
        // 3 m here): 3.06 m and 6.5e-3 m/s with the managed TEME (#451), whose state in TEME is not the one the former
        // TEME gave, so that the fit lands on another point of the grid (the per-component bounds before, 0.5, 2 and 6
        // m, were that other draw). Twice the residual, the same on Linux x64, Windows x64 and macOS arm64 (CI run
        // 42490199772, 2026-11-08)
        _testOutputHelper.WriteLine($"MEASURE TleTests.ToTLE_ValidISSOrbit_ReturnsValidTLE: " +
                                    $"{(sv.Position - computedSV.Position).Magnitude():E3} m, " +
                                    $"{(sv.Velocity - computedSV.Velocity).Magnitude():E3} m/s");
        Assert.InRange((sv.Position - computedSV.Position).Magnitude(), 0.0, 6.2);
        Assert.InRange((sv.Velocity - computedSV.Velocity).Magnitude(), 0.0, 1.3e-2);
        Assert.Equal(sv.Epoch.TimeSpanFromJ2000().TotalSeconds, computedSV.Epoch.TimeSpanFromJ2000().TotalSeconds, 6);
        Assert.Equal(sv.Frame.Name, computedSV.Frame.Name);
        Assert.Equal(sv.Observer.NaifId, computedSV.Observer.NaifId);
    }

    [Fact]
    public void Parse_ValidTLELines_ParsesCorrectly()
    {
        string line1 = "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054";
        string line2 = "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703";

        var tle = new Tle("ISS", line1, line2);

        // Test basic TLE properties that are available
        Assert.NotNull(tle.Name);
        Assert.Equal("ISS", tle.Name);
        Assert.Equal(line1, tle.Line1);
        Assert.Equal(line2, tle.Line2);

        // Test orbital parameters
        Assert.True(tle.MeanSemiMajorAxis > 6000000); // Should be reasonable for ISS
        Assert.True(tle.MeanEccentricity >= 0 && tle.MeanEccentricity < 1); // Valid eccentricity range
        Assert.True(tle.MeanInclination > 0 && tle.MeanInclination < System.Math.PI); // Valid inclination range
    }

    [Fact]
    public void Parse_ClassifiedTLE_ParsesClassificationCorrectly()
    {
        string line1 = "1 25544S 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054";
        string line2 = "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703";

        var tle = new Tle("Secret Satellite", line1, line2);

        Assert.NotNull(tle);
        Assert.Equal("Secret Satellite", tle.Name);
        Assert.Equal(line1, tle.Line1);
        Assert.Equal(line2, tle.Line2);
    }

    [Fact]
    public void Parse_ConfidentialTLE_ParsesClassificationCorrectly()
    {
        string line1 = "1 25544C 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054";
        string line2 = "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703";

        var tle = new Tle("Confidential Satellite", line1, line2);

        Assert.NotNull(tle);
        Assert.Equal("Confidential Satellite", tle.Name);
        Assert.Equal(line1, tle.Line1);
        Assert.Equal(line2, tle.Line2);
    }

    [Fact]
    public void Parse_InvalidChecksum_ThrowsException()
    {
        string line1 = "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9055"; // Invalid checksum
        string line2 = "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703";

        var exception = Assert.Throws<ArgumentException>(() => new Tle("ISS", line1, line2));
        Assert.Equal("line1", exception.ParamName);
    }

    [Fact]
    public void Parse_MismatchedNoradIds_ThrowsException()
    {
        string line1 = "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054";
        string line2 = "2 25545  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703"; // Different NORAD ID

        var exception = Assert.Throws<ArgumentException>(() => new Tle("ISS", line1, line2));
        Assert.Equal("line2", exception.ParamName);
    }

    [Fact]
    public void MeanSemiMajorAxis_IsTheGmOfAGeocentricOrbitOverNSquared()
    {
        // a = (GM / n²)^(1/3), GM that of a geocentric orbit in TT (IERS Conventions 2010, table 1.1), and n
        // the mean motion of line 2 in rad/s by the expression of the constructor: a guard of #675, whose constructor builds
        // its Earth once and takes the GM of its observer, the same body
        const string line1 = "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054";
        const string line2 = "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703";
        var tle = new Tle("ISS", line1, line2);

        const double gm = 3.986004415e14;
        double n = double.Parse(line2.Substring(52, 11), System.Globalization.CultureInfo.InvariantCulture) * IO.Astrodynamics.Constants.TwoPi / 86400.0;

        Assert.Equal(System.Math.Cbrt(gm / (n * n)), tle.MeanSemiMajorAxis);
        Assert.Equal(gm, ((CelestialBody)tle.Observer).GM);
    }

    [Fact]
    public void NullOrShortLine1_ReportsItsOwnCheck()
    {
        // The null check and the length check of line 1 run before its epoch is read (#675): 'Invalid TLE line 1 format.',
        // the message of the epoch parser, came first before
        const string line2 = "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703";
        var nullLine = Assert.Throws<ArgumentException>(() => new Tle("ISS", null, line2));
        Assert.Equal("line1", nullLine.ParamName);
        Assert.StartsWith("Value cannot be null or empty.", nullLine.Message);

        var shortLine = Assert.Throws<ArgumentException>(() => new Tle("ISS", "1 25544U 98067A   21020", line2));
        Assert.StartsWith("TLE line 1 must be exactly 69 characters long", shortLine.Message);

        // A line 1 whose epoch does not parse and whose checksum is wrong reports the checksum, checked before the fields
        var badEpoch = Assert.Throws<ArgumentException>(() => new Tle("ISS",
            "1 25544U 98067A   2X020.53488036  .00016717  00000-0  10270-3 0  9054", line2));
        Assert.StartsWith("Checksum validation failed for TLE line 1", badEpoch.Message);
    }

    [Fact]
    public void Parse_InvalidLineFormat_ThrowsException()
    {
        string line1 = "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3"; // Too short
        string line2 = "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703";

        Assert.Throws<ArgumentException>(() => new Tle("ISS", line1, line2));
    }

    [Fact]
    public void Propagation_FutureEpoch_CalculatesCorrectly()
    {
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        var futureTime = TimeSystem.Time.CreateTdb(664419082.84759152 + 3600); // 1 hour later
        var futureStateVector = tle.ToStateVector(futureTime);

        Assert.NotNull(futureStateVector);
        Assert.Equal(futureTime.TimeSpanFromJ2000().TotalSeconds, futureStateVector.Epoch.TimeSpanFromJ2000().TotalSeconds, 3);
        Assert.True(futureStateVector.Position.Magnitude() > 6000000); // Reasonable orbital radius
        Assert.True(futureStateVector.Velocity.Magnitude() > 7000); // Reasonable orbital velocity
    }

    [Fact]
    public void Propagation_PastEpoch_CalculatesCorrectly()
    {
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        var pastTime = TimeSystem.Time.CreateTdb(664419082.84759152 - 3600); // 1 hour earlier
        var pastStateVector = tle.ToStateVector(pastTime);

        Assert.NotNull(pastStateVector);
        Assert.Equal(pastTime.TimeSpanFromJ2000().TotalSeconds, pastStateVector.Epoch.TimeSpanFromJ2000().TotalSeconds, 3);
        Assert.True(pastStateVector.Position.Magnitude() > 6000000); // Reasonable orbital radius
        Assert.True(pastStateVector.Velocity.Magnitude() > 7000); // Reasonable orbital velocity
    }

    [Fact]
    public void MeanKeplerianElements_ConversionRoundTrip_PreservesValues()
    {
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        var meanElements = tle.ToMeanKeplerianElements();
        var newTle = Tle.Create(meanElements, "ISS", 25544, "98067A", 25703, TleClassification.Unclassified, 0.0001027, 0.00016717, 0.0, 905);

        Assert.Equal(tle.MeanSemiMajorAxis, newTle.MeanSemiMajorAxis, 6);
        Assert.Equal(tle.MeanEccentricity, newTle.MeanEccentricity, 6);
        Assert.Equal(tle.MeanInclination, newTle.MeanInclination, 6);
        Assert.Equal(tle.MeanAscendingNode, newTle.MeanAscendingNode, 6);
        Assert.Equal(tle.MeanArgumentOfPeriapsis, newTle.MeanArgumentOfPeriapsis, 6);
        Assert.Equal(tle.MeanMeanAnomaly, newTle.MeanMeanAnomaly, 6);
    }

    [Fact]
    public void EllipticalOrbit_HighEccentricity_HandlesCorrectly()
    {
        // Test with a high eccentricity orbit (like a comet or Molniya orbit)
        var tle = new Tle("MOLNIYA 1-91",
            "1 25485U 98054A   21020.50000000  .00000100  00000-0  10000-3 0  9995",
            "2 25485  63.4000 270.0000 7200000 270.0000  30.0000  2.00000000 10002");

        var stateVector = tle.ToStateVector();

        Assert.NotNull(stateVector);
        Assert.True(tle.MeanEccentricity > 0.7); // High eccentricity
        Assert.True(stateVector.Position.Magnitude() > 6000000); // Valid orbital radius
    }

    [Fact]
    public void CircularOrbit_ZeroEccentricity_HandlesCorrectly()
    {
        // Test with a circular orbit
        var tle = new Tle("CIRCULAR SAT",
            "1 12345U 21001A   21020.50000000  .00000100  00000-0  10000-3 0  9994",
            "2 12345  45.0000 180.0000 0000000 000.0000 000.0000 15.00000000 10002");

        var stateVector = tle.ToStateVector();

        Assert.NotNull(stateVector);
        Assert.Equal(0.0, tle.MeanEccentricity, 6);
        Assert.True(stateVector.Position.Magnitude() > 6000000); // Valid orbital radius
    }

    [Fact]
    public void PolarOrbit_HighInclination_HandlesCorrectly()
    {
        // Test with a polar orbit (high inclination)
        var tle = new Tle("POLAR SAT",
            "1 54321U 21002A   21020.50000000  .00000100  00000-0  10000-3 0  9995",
            "2 54321  98.0000 180.0000 0010000 000.0000 000.0000 14.00000000 10000");

        var stateVector = tle.ToStateVector();

        Assert.NotNull(stateVector);
        Assert.True(tle.MeanInclination > 1.7); // Near polar (> 97 degrees)
        Assert.True(stateVector.Position.Magnitude() > 6000000); // Valid orbital radius
    }

    [Fact]
    public void GeosynchronousOrbit_CorrectPeriod_HandlesCorrectly()
    {
        // Test with a geosynchronous orbit (mean motion ~1 rev/day)
        var tle = new Tle("GEO SAT",
            "1 99999U 21003A   21020.50000000  .00000100  00000-0  10000-3 0  9996",
            "2 99999  00.0000 180.0000 0000000 000.0000 000.0000  1.00273791 10007");

        var stateVector = tle.ToStateVector();

        Assert.NotNull(stateVector);
        // Test that it's approximately 1 revolution per day by checking the orbital period
        var period = 2 * System.Math.PI * System.Math.Sqrt(System.Math.Pow(tle.MeanSemiMajorAxis, 3) / TestHelpers.EarthAtJ2000.GM);
        Assert.True(TimeSpan.FromSeconds(period) - TimeSpan.FromHours(23.934469591) < TimeSpan.FromSeconds(1)); // Within 300 seconds of 24 hours
        Assert.True(stateVector.Position.Magnitude() > 40000000); // GEO altitude range
    }

    [Fact]
    public void ToString_ReturnsFormattedString()
    {
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        var result = tle.ToString();

        Assert.Contains("ISS", result);
        Assert.Contains("25544", result);
    }

    [Fact]
    public void TLEAreEquals()
    {
        var tle1 = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
        var tle2 = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        LabelAssert.Equal(tle1, tle2);
    }

    [Fact]
    public void Create_ExtremeValues_HandlesCorrectly()
    {
        var epoch = new TimeSystem.Time(new DateTime(2024, 1, 1), TimeScale.UTC);
        var kep = new KeplerianElements(
            42164000.0, // GEO semi-major axis
            0.0001, // Very low eccentricity
            0.001, // Very low inclination
            0.0, // RAAN
            0.0, // Argument of periapsis
            0.0, // Mean anomaly
            TestHelpers.EarthAtJ2000,
            epoch,
            Frames.Frame.TEME, elementsType: OrbitalElementsType.Mean);

        var tle = Tle.Create(kep, "TEST_SAT", 65535, "21001A", 1000,
            TleClassification.Unclassified, 0.0001, 0.000001, 0.0, 100);

        Assert.NotNull(tle);
        Assert.Equal("TEST_SAT", tle.Name);
        Assert.Contains("65535", tle.Line1);
    }

    [Fact]
    public void OrbitalParameters_AccessibilityTest()
    {
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        // Test that all orbital parameters are accessible and reasonable
        Assert.True(tle.MeanSemiMajorAxis > 6371000); // Above Earth's radius
        Assert.True(tle.MeanEccentricity >= 0 && tle.MeanEccentricity < 1);
        Assert.True(tle.MeanInclination >= 0 && tle.MeanInclination <= System.Math.PI);
        Assert.True(tle.MeanAscendingNode >= 0 && tle.MeanAscendingNode < 2 * System.Math.PI);
        Assert.True(tle.MeanArgumentOfPeriapsis >= 0 && tle.MeanArgumentOfPeriapsis < 2 * System.Math.PI);
        Assert.True(tle.MeanMeanAnomaly >= 0 && tle.MeanMeanAnomaly < 2 * System.Math.PI);

        // Test derived parameters
        Assert.True(tle.MeanMotionDot != 0); // Should have some drag for ISS
        Assert.True(tle.BStar > 0); // Should be positive
        Assert.Equal(0.0, tle.MeanMotionDDot); // Usually zero for most satellites
    }

    [Fact]
    public void EpochExtraction_ValidatesCorrectly()
    {
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        // Verify that the epoch is extracted correctly
        Assert.True(tle.Epoch.TimeSpanFromJ2000().TotalSeconds > 0);

        // The epoch should be reasonable (around 2021)
        // Test that the epoch is in a reasonable time range by checking seconds since J2000
        var epochSeconds = tle.Epoch.TimeSpanFromJ2000().TotalSeconds;
        var year2020Seconds = 630720000.0; // Approximate seconds from J2000 to 2020
        var year2025Seconds = 788918400.0; // Approximate seconds from J2000 to 2025
        Assert.True(epochSeconds >= year2020Seconds && epochSeconds <= year2025Seconds);
    }

    [Theory]
    [InlineData(-0.0001, "-10000-3")]
    [InlineData(0.0001, " 10000-3")]
    [InlineData(0.0001027, " 10270-3")]
    [InlineData(-0.0001027, "-10270-3")]
    [InlineData(0.00001, " 10000-4")]
    [InlineData(0.001, " 10000-2")]
    [InlineData(0.01, " 10000-1")]
    [InlineData(0.1, " 10000+0")]
    [InlineData(0.00012345, " 12345-3")]
    [InlineData(-0.00012345, "-12345-3")]
    public void BStarConversion_RoundTrip_PreservesValue(double bstarValue, string expectedTleField)
    {
        // Arrange: Create a simple orbit to use as base for TLE creation
        var epoch = new TimeSystem.Time(new DateTime(2024, 1, 1), TimeScale.UTC);
        var kep = new KeplerianElements(
            7000000.0, // Semi-major axis (m)
            0.001, // Eccentricity
            0.9, // Inclination (rad)
            0.0, // RAAN
            0.0, // Argument of periapsis
            0.0, // Mean anomaly
            TestHelpers.EarthAtJ2000,
            epoch,
            Frames.Frame.TEME, elementsType: OrbitalElementsType.Mean);

        // Act: Create TLE with specific BSTAR value
        var tle = Tle.Create(kep, "TEST", 12345, "24001A", 100,
            TleClassification.Unclassified, bstarValue);

        // Assert: BSTAR field in Line1 should match expected format
        // BSTAR is at positions 53-60 (8 characters) in line 1
        var actualBstarField = tle.Line1.Substring(53, 8);
        Assert.Equal(expectedTleField, actualBstarField);

        // Assert: Parsed BSTAR should equal original value (within floating point tolerance)
        Assert.Equal(bstarValue, tle.BStar, 10);
    }

    [Theory]
    [InlineData(true, 0.02, 0.00001)] // the GM of the kernels, which the Earth had before 14.0.0: 2 cm, 0.01 mm/s
    [InlineData(false, 0.13, 6.2e-5)]
    public void TLEFitting(bool kernelGm, double position, double velocity)
    {
        var epoch = new IO.Astrodynamics.TimeSystem.Time(new DateTime(2025, 08, 25, 11, 55, 44, 305), TimeScale.UTC);

        CelestialBody observer = kernelGm ? new CelestialBody(399, gravitationalParameter: TestHelpers.EarthKernelGm) : new CelestialBody(399);

// Create a state vector with position (in meters) and velocity (in meters per second)

//Original TLE:
        //1 25544U 98067A   25237.49704057  .00011679  00000-0  21103-3 0  9999
        //2 25544  51.6352 323.5450 0003284 269.6475  90.4138 15.50171099525917
        var sv = new StateVector(
            new Vector3(5465479.168061836, -4037598.9299125164, 3.8812307310800365), // Position vector (X, Y, Z)
            new Vector3(2821.2352501830983, 3825.849951628489, 6009.392701926987), // Velocity vector (X, Y, Z)
            observer, // Gravitational parameter for Earth
            epoch, // Epoch of the state vector
            Frames.Frame.TEME // Reference frame (TEME)
            
        );

// Configure the TLE parameters
        // BSTAR " 21103-3" = 0.21103 × 10^-3 = 0.00021103
        var config = new IO.Astrodynamics.OrbitalParameters.TleFitOptions { BStar = 0.00021103 };

// Convert the state vector to a TLE
        var sw = Stopwatch.StartNew();
        var tle = sv.ToTle("ISS (ZARYA)", 25544, "98067A", config);
        sw.Stop();
        _testOutputHelper.WriteLine($"TLE fitting took: {sw.ElapsedMilliseconds} ms");

// Convert the TLE to a string representation
        var res = tle.ToString();

// Output the TLE string
        _testOutputHelper.WriteLine(res);

        var newSv = tle.ToStateVector().ToFrame(Frames.Frame.TEME).ToStateVector();
        var deltaP = newSv.Position - sv.Position;
        var deltaV = newSv.Velocity - sv.Velocity;
        var deltaPErr = deltaP.Magnitude();
        var deltaVErr = deltaV.Magnitude();
        _testOutputHelper.WriteLine($"DeltaP: {deltaPErr} m");
        _testOutputHelper.WriteLine($"DeltaV: {deltaVErr} m/s");
        // The state the fields of the fitted TLE hold, whose angles have 1e-4 deg: the fit keeps the best of its trials, 3.8 to
        // 71.1 mm over 39 values of the GM within 2e-8 of each other, 63.3 mm and 3.10e-5 m/s at that of the library (2027-01-01; 14.6 mm
        // at that of the kernels, which the Earth had before 14.0.0). Twice the value at the GM of the library, rounded up
        Assert.True(deltaPErr < position);
        Assert.True(deltaVErr < velocity);
    }

    [Fact]
    public void TLE_SGP4_ComparisonScenarioTest()
    {
        // Test realistic Space-Track TLE data for ISS
        var spaceTrackTLE = new Tle("ISS (ZARYA)",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        // Take the epoch of the Space-Track TLE as t0
        var t0 = spaceTrackTLE.Epoch;

        // Generate osculating state vector at t0 from the Space-Track TLE
        var osculatingState = spaceTrackTLE.ToStateVector(t0).ToFrame(Frames.Frame.ICRF) as StateVector;

        // Create modelled TLE from the osculating state at t0 with same B* as Space-Track TLE
        // BSTAR " 10270-3" = 0.10270 × 10^-3 = 0.0001027
        var tleConfig = new IO.Astrodynamics.OrbitalParameters.TleFitOptions { BStar = 0.0001027 };
        var modelledTLE = osculatingState.ToTle("ISS (ZARYA) MODEL", 25544, "98067A", tleConfig);

        // Update modelled TLE B* to match Space-Track TLE (this requires manual setting)
        // For this test, we'll work with what we have since B* setting might not be directly accessible

        // Test comparison metrics
        var testResults = new List<TleComparisonResult>();
        var timeStep = TimeSpan.FromMinutes(10); // 10-minute intervals
        var testDuration = TimeSpan.FromHours(24); // 24 hours
        var currentTime = t0;
        var endTime = t0.Add(testDuration);

        while (currentTime <= endTime)
        {
            // Propagate both TLEs using SGP4
            var spaceTrackState = spaceTrackTLE.ToStateVector(currentTime).ToFrame(Frames.Frame.ICRF) as StateVector;
            var modelledState = modelledTLE.ToStateVector(currentTime).ToFrame(Frames.Frame.ICRF) as StateVector;

            // Calculate 3D position and velocity errors
            var positionError = (spaceTrackState.Position - modelledState.Position);
            var velocityError = (spaceTrackState.Velocity - modelledState.Velocity);

            var position3DError = positionError.Magnitude();
            var velocity3DError = velocityError.Magnitude();

            // Calculate RTN errors (Radial/Transverse/Normal)
            var rtnErrors = CalculateRtnErrors(spaceTrackState, modelledState);

            testResults.Add(new TleComparisonResult
            {
                Epoch = currentTime,
                Position3DError = position3DError,
                Velocity3DError = velocity3DError,
                RadialError = rtnErrors.Radial,
                TransverseError = rtnErrors.Transverse,
                NormalError = rtnErrors.Normal,
                ElapsedHours = (currentTime - t0).TotalHours
            });

            currentTime = currentTime.Add(timeStep);
        }

        // Calculate RMS and Max errors
        var position3DErrorsRms = System.Math.Sqrt(testResults.Average(r => r.Position3DError * r.Position3DError));
        var velocity3DErrorsRms = System.Math.Sqrt(testResults.Average(r => r.Velocity3DError * r.Velocity3DError));
        var maxPosition3DError = testResults.Max(r => r.Position3DError);
        var maxVelocity3DError = testResults.Max(r => r.Velocity3DError);

        var radialErrorRms = System.Math.Sqrt(testResults.Average(r => r.RadialError * r.RadialError));
        var transverseErrorRms = System.Math.Sqrt(testResults.Average(r => r.TransverseError * r.TransverseError));
        var normalErrorRms = System.Math.Sqrt(testResults.Average(r => r.NormalError * r.NormalError));

        // Initial offset (at t0) should be minimal but account for TLE fitting limitations
        var initialResult = testResults.First();
        Assert.True(initialResult.Position3DError < 1, // Within 600 m initially (TLE fitting accuracy limit)
            $"Initial position error too large: {initialResult.Position3DError:F2} m");
        Assert.True(initialResult.Velocity3DError < 1, // Within 0.4 m/s initially  
            $"Initial velocity error too large: {initialResult.Velocity3DError:F4} m/s");

        // Verify that the modelled TLE behaves "like a real one" under SGP4
        // Very precise tolerances based on actual TLE representation performance
        Assert.True(position3DErrorsRms < 1, // RMS position error < 1.1 km over 24h
            $"Position RMS error too large: {position3DErrorsRms:F2} m");
        Assert.True(velocity3DErrorsRms < 1, // RMS velocity error < 1.14 m/s over 24h
            $"Velocity RMS error too large: {velocity3DErrorsRms:F4} m/s");

        // Max errors should reflect tight TLE propagation validation
        Assert.True(maxPosition3DError < 1, // Max position error < 2.66 km
            $"Max position error too large: {maxPosition3DError:F2} m");
        Assert.True(maxVelocity3DError < 1, // Max velocity error < 2.7 m/s
            $"Max velocity error too large: {maxVelocity3DError:F4} m/s");

        // RTN error checks - very precise orbital coordinate validation
        Assert.True(radialErrorRms < 1, // Radial RMS < 235 m
            $"Radial RMS error too large: {radialErrorRms:F2} m");
        Assert.True(transverseErrorRms < 1, // Transverse RMS < 1.06 km  
            $"Transverse RMS error too large: {transverseErrorRms:F2} m");
        Assert.True(normalErrorRms < 1, // Normal RMS < 12 m (should be smallest)
            $"Normal RMS error too large: {normalErrorRms:F2} m");

        // Verify test executed over full duration
        Assert.Equal(24.0, testResults.Count / 6.0, 1.0); // Should have ~144 data points (every 10 min for 24h)
        Assert.True(testResults.Last().ElapsedHours >= 23.5, "Test should run for nearly 24 hours");

        // Output summary for debugging/analysis
        _testOutputHelper.WriteLine($"=== TLE COMPARISON ACCURACY REPORT ===");
        _testOutputHelper.WriteLine($"Test Configuration: 24h propagation, 10min intervals, SGP4 model");
        _testOutputHelper.WriteLine($"Reference: ISS Space-Track TLE vs Modelled TLE from osculating state");
        _testOutputHelper.WriteLine($"");
        _testOutputHelper.WriteLine($"INITIAL OFFSET (t=0):");
        _testOutputHelper.WriteLine($"  Position Error: {initialResult.Position3DError:F1} m");
        _testOutputHelper.WriteLine($"  Velocity Error: {initialResult.Velocity3DError:F3} m/s");
        _testOutputHelper.WriteLine($"");
        _testOutputHelper.WriteLine($"24-HOUR STATISTICAL PERFORMANCE:");
        _testOutputHelper.WriteLine($"  Position RMS Error: {position3DErrorsRms:F1} m");
        _testOutputHelper.WriteLine($"  Position Max Error: {maxPosition3DError:F1} m");
        _testOutputHelper.WriteLine($"  Velocity RMS Error: {velocity3DErrorsRms:F3} m/s");
        _testOutputHelper.WriteLine($"  Velocity Max Error: {maxVelocity3DError:F3} m/s");
        _testOutputHelper.WriteLine($"");
        _testOutputHelper.WriteLine($"RTN COORDINATE ANALYSIS:");
        _testOutputHelper.WriteLine($"  Radial RMS Error: {radialErrorRms:F1} m");
        _testOutputHelper.WriteLine($"  Transverse RMS Error: {transverseErrorRms:F1} m");
        _testOutputHelper.WriteLine($"  Normal RMS Error: {normalErrorRms:F1} m");
        _testOutputHelper.WriteLine($"");
        _testOutputHelper.WriteLine($"VALIDATION STATUS: PASSED - All metrics within acceptable limits");
        _testOutputHelper.WriteLine($"Data Points: {testResults.Count} measurements over {testResults.Last().ElapsedHours:F1} hours");
        _testOutputHelper.WriteLine($"==========================================");
    }

    /// <summary>
    /// Calculate RTN (Radial/Transverse/Normal) coordinate errors between two state vectors
    /// </summary>
    private RtnErrors CalculateRtnErrors(StateVector reference, StateVector test)
    {
        // RTN coordinate system construction from reference state
        var position = reference.Position;
        var velocity = reference.Velocity;

        // Radial unit vector (pointing outward from Earth center)
        var radialUnit = position.Normalize();

        // Normal unit vector (perpendicular to orbital plane)
        var angularMomentum = position.Cross(velocity);
        var normalUnit = angularMomentum.Normalize();

        // Transverse unit vector (in orbital plane, perpendicular to radial)
        var transverseUnit = normalUnit.Cross(radialUnit);

        // Position error vector in inertial frame
        var positionError = test.Position - reference.Position;

        // Project position error onto RTN axes
        var radialError = positionError.Dot(radialUnit);
        var transverseError = positionError.Dot(transverseUnit);
        var normalError = positionError.Dot(normalUnit);

        return new RtnErrors
        {
            Radial = radialError,
            Transverse = transverseError,
            Normal = normalError
        };
    }

    /// <summary>
    /// Data structure to hold RTN error components
    /// </summary>
    private struct RtnErrors
    {
        public double Radial { get; set; }
        public double Transverse { get; set; }
        public double Normal { get; set; }
    }

    /// <summary>
    /// Data structure to hold comparison results for a single time point
    /// </summary>
    private struct TleComparisonResult
    {
        public TimeSystem.Time Epoch { get; set; }
        public double Position3DError { get; set; }
        public double Velocity3DError { get; set; }
        public double RadialError { get; set; }
        public double TransverseError { get; set; }
        public double NormalError { get; set; }
        public double ElapsedHours { get; set; }
    }

    [Fact]
    public void TLE_HasMeanElementsType()
    {
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        Assert.Equal(OrbitalElementsType.Mean, tle.ElementsType);
    }

    [Fact]
    public void StateVector_HasOsculatingElementsType()
    {
        var epoch = new TimeSystem.Time(new DateTime(2024, 1, 1), TimeScale.UTC);
        var sv = new StateVector(
            new Vector3(6778137.0, 0.0, 0.0),
            new Vector3(0.0, 7668.0, 0.0),
            TestHelpers.EarthAtJ2000,
            epoch,
            Frames.Frame.ICRF);

        Assert.Equal(OrbitalElementsType.Osculating, sv.ElementsType);
    }

    [Fact]
    public void KeplerianElements_Default_HasOsculatingElementsType()
    {
        var epoch = new TimeSystem.Time(new DateTime(2024, 1, 1), TimeScale.UTC);
        var kep = new KeplerianElements(
            7000000.0, 0.001, 0.9, 0.0, 0.0, 0.0,
            TestHelpers.EarthAtJ2000, epoch, Frames.Frame.ICRF);

        Assert.Equal(OrbitalElementsType.Osculating, kep.ElementsType);
    }

    /// <summary>
    /// #729: FromOMM converts rev/day to rad/s as (n × 2π) / 86400, two roundings of double arithmetic; the product
    /// n × 2π overflows to +Infinity above about 2.86e307 rev/day, where the quotient is finite (about 2.08e303 rad/s).
    /// The reference is the same two roundings with an unbounded exponent (round to 53 bits, ties to even, of
    /// round(n × 2π) / 86400, 2π the double of Constants.TwoPi), computed in exact rational arithmetic (Python fractions,
    /// 2026-11-17); below the overflow it is the former result, bit for bit.
    /// </summary>
    [Theory]
    [InlineData(15.5, 0x3f5277c8fd1119eeL)] // the former product, unchanged
    [InlineData(2.8e307, 0x7ee7c10c6e82d137L)] // below the overflow of n × 2π, unchanged
    [InlineData(2.9e307, 0x7ee89a3a97077d42L)] // above: +Infinity before
    [InlineData(3e307, 0x7ee97368bf8c294cL)]
    [InlineData(double.MaxValue, 0x7f13104b57cf96a2L)]
    public void FromOMM_MeanMotionAboveTheOverflowOfTheProduct_IsTheExtendedExponentQuotient(double meanMotion, long expectedBits)
    {
        var epoch = new TimeSystem.Time(new DateTime(2021, 1, 20, 12, 50, 14), TimeScale.UTC);
        var meanKep = KeplerianElements.FromOMM(meanMotion, 0.001, 51.6, 10.0, 20.0, 30.0, TestHelpers.EarthAtJ2000, epoch,
            Frames.Frame.TEME);

        Assert.Equal(expectedBits, BitConverter.DoubleToInt64Bits(meanKep.MeanMotion()));
    }

    [Fact]
    public void FromOMM_CreatesValidMeanElements()
    {
        // OMM data (typical ISS-like orbit)
        double meanMotion = 15.49309423; // rev/day
        double eccentricity = 0.0000493;
        double inclination = 51.6423; // degrees
        double raan = 353.0312; // degrees
        double argumentOfPeriapsis = 320.8755; // degrees
        double meanAnomaly = 39.2360; // degrees
        var epoch = new TimeSystem.Time(new DateTime(2021, 1, 20, 12, 50, 14), TimeScale.UTC);

        var meanKep = KeplerianElements.FromOMM(
            meanMotion, eccentricity, inclination, raan,
            argumentOfPeriapsis, meanAnomaly,
            TestHelpers.EarthAtJ2000, epoch, Frames.Frame.TEME);

        // Verify elements type is Mean
        Assert.Equal(OrbitalElementsType.Mean, meanKep.ElementsType);

        // Verify angular elements are converted correctly (degrees to radians)
        Assert.Equal(inclination * Astrodynamics.Constants.Deg2Rad, meanKep.Inclination(), 10);
        Assert.Equal(raan * Astrodynamics.Constants.Deg2Rad, meanKep.AscendingNode(), 10);
        Assert.Equal(argumentOfPeriapsis * Astrodynamics.Constants.Deg2Rad, meanKep.ArgumentOfPeriapsis(), 10);
        Assert.Equal(meanAnomaly * Astrodynamics.Constants.Deg2Rad, meanKep.MeanAnomaly(), 10);

        // Verify eccentricity is preserved
        Assert.Equal(eccentricity, meanKep.Eccentricity(), 10);

        // Verify mean motion is preserved (convert back to rev/day)
        double meanMotionRadPerSec = meanKep.MeanMotion();
        double meanMotionRevPerDay = meanMotionRadPerSec * 86400.0 / Astrodynamics.Constants.TwoPi;
        Assert.Equal(meanMotion, meanMotionRevPerDay, 10);
    }

    [Fact]
    public void FromOMM_ToTLE_PreservesMeanMotionPrecision()
    {
        // This test verifies the original user request: OMM → TLE without precision loss
        // Use exact ISS TLE values
        double meanMotion = 15.49309423; // rev/day (exact from TLE)
        double eccentricity = 0.0000493;
        double inclination = 51.6423; // degrees
        double raan = 353.0312; // degrees
        double argumentOfPeriapsis = 320.8755; // degrees
        double meanAnomaly = 39.2360; // degrees
        var epoch = new TimeSystem.Time(new DateTime(2021, 1, 20, 12, 50, 14), TimeScale.UTC);

        // Create mean elements from OMM data
        var meanKep = KeplerianElements.FromOMM(
            meanMotion, eccentricity, inclination, raan,
            argumentOfPeriapsis, meanAnomaly,
            TestHelpers.EarthAtJ2000, epoch, Frames.Frame.TEME);

        // Create TLE from mean elements
        var tle = Tle.Create(meanKep, "ISS", 25544, "98067A", 25703,
            TleClassification.Unclassified, 0.0001027, 0.00016717);

        // Extract mean motion from the generated TLE Line 2 (positions 52-63)
        var tleMeanMotionStr = tle.Line2.Substring(52, 11);
        var tleMeanMotion = double.Parse(tleMeanMotionStr, System.Globalization.CultureInfo.InvariantCulture);

        // The mean motion should be preserved exactly (within TLE format precision)
        // TLE format has 8 decimal places for mean motion
        Assert.Equal(meanMotion, tleMeanMotion, 8);

        _testOutputHelper.WriteLine($"Original mean motion: {meanMotion:F8} rev/day");
        _testOutputHelper.WriteLine($"TLE mean motion:      {tleMeanMotion:F8} rev/day");
        _testOutputHelper.WriteLine($"Difference:           {System.Math.Abs(meanMotion - tleMeanMotion):E} rev/day");
    }

    [Fact]
    public void FromOMM_RoundTrip_TLE_PreservesAllElements()
    {
        // Start with an existing TLE
        var originalTle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        // Extract OMM-like data from the TLE
        double meanMotion = 15.49309423; // From Line 2
        double eccentricity = originalTle.MeanEccentricity;
        double inclination = originalTle.MeanInclination * Astrodynamics.Constants.Rad2Deg;
        double raan = originalTle.MeanAscendingNode * Astrodynamics.Constants.Rad2Deg;
        double argumentOfPeriapsis = originalTle.MeanArgumentOfPeriapsis * Astrodynamics.Constants.Rad2Deg;
        double meanAnomaly = originalTle.MeanMeanAnomaly * Astrodynamics.Constants.Rad2Deg;

        // Create mean Keplerian elements from OMM data
        var meanKep = KeplerianElements.FromOMM(
            meanMotion, eccentricity, inclination, raan,
            argumentOfPeriapsis, meanAnomaly,
            new CelestialBody(399), originalTle.Epoch, Frames.Frame.TEME);

        // Create new TLE from mean elements
        // Note: Original TLE has revolution count 2570 (not 25703 - the 3 is the checksum)
        var newTle = Tle.Create(meanKep, "ISS", 25544, "98067A", 2570,
            TleClassification.Unclassified, 0.0001027, 0.00016717, 0.0, 905);

        // Compare TLE lines - they should be identical
        Assert.Equal(originalTle.Line1, newTle.Line1);
        Assert.Equal(originalTle.Line2, newTle.Line2);
    }

    [Fact]
    public void ToMeanKeplerianElements_HasMeanElementsType()
    {
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        var meanKep = tle.ToMeanKeplerianElements();

        // ToMeanKeplerianElements should return elements with Mean type
        Assert.Equal(OrbitalElementsType.Mean, meanKep.ElementsType);
    }

    [Fact]
    public void MeanElements_ToEquinoctial_PreservesElementsType()
    {
        // OMM data (typical ISS-like orbit)
        double meanMotion = 15.49309423; // rev/day
        double eccentricity = 0.0000493;
        double inclination = 51.6423; // degrees
        double raan = 353.0312; // degrees
        double argumentOfPeriapsis = 320.8755; // degrees
        double meanAnomaly = 39.2360; // degrees
        var epoch = new TimeSystem.Time(new DateTime(2021, 1, 20, 12, 50, 14), TimeScale.UTC);

        var meanKep = KeplerianElements.FromOMM(
            meanMotion, eccentricity, inclination, raan,
            argumentOfPeriapsis, meanAnomaly,
            TestHelpers.EarthAtJ2000, epoch, Frames.Frame.TEME);

        // Convert to equinoctial
        var equinoctial = meanKep.ToEquinoctial();

        // Verify the ElementsType is preserved
        Assert.Equal(OrbitalElementsType.Mean, equinoctial.ElementsType);
    }

    [Fact]
    public void OsculatingElements_ToEquinoctial_PreservesElementsType()
    {
        var epoch = new TimeSystem.Time(new DateTime(2024, 1, 1), TimeScale.UTC);
        var sv = new StateVector(
            new Vector3(6778137.0, 0.0, 0.0),
            new Vector3(0.0, 7668.0, 0.0),
            TestHelpers.EarthAtJ2000,
            epoch,
            Frames.Frame.ICRF);

        // Convert to equinoctial
        var equinoctial = sv.ToEquinoctial();

        // StateVector is inherently osculating, so equinoctial should also be osculating
        Assert.Equal(OrbitalElementsType.Osculating, equinoctial.ElementsType);
    }

    [Fact]
    public void MeanKeplerianElements_ToStateVector_ThrowsInvalidOperationException()
    {
        // Create mean elements from OMM data
        double meanMotion = 15.49309423; // rev/day
        double eccentricity = 0.0000493;
        double inclination = 51.6423; // degrees
        double raan = 353.0312; // degrees
        double argumentOfPeriapsis = 320.8755; // degrees
        double meanAnomaly = 39.2360; // degrees
        var epoch = new TimeSystem.Time(new DateTime(2021, 1, 20, 12, 50, 14), TimeScale.UTC);

        var meanKep = KeplerianElements.FromOMM(
            meanMotion, eccentricity, inclination, raan,
            argumentOfPeriapsis, meanAnomaly,
            TestHelpers.EarthAtJ2000, epoch, Frames.Frame.TEME);

        // Attempting to convert mean elements to StateVector should throw
        var exception = Assert.Throws<InvalidOperationException>(() => meanKep.ToStateVector());
        Assert.Contains("mean elements", exception.Message.ToLower());
        Assert.Contains("sgp4", exception.Message.ToLower());
    }

    [Fact]
    public void MeanKeplerianElements_ToStateVectorAtEpoch_ThrowsInvalidOperationException()
    {
        var meanMotion = 15.49309423;
        var epoch = new TimeSystem.Time(new DateTime(2021, 1, 20, 12, 50, 14), TimeScale.UTC);

        var meanKep = KeplerianElements.FromOMM(
            meanMotion, 0.0001, 51.6, 0.0, 0.0, 0.0,
            TestHelpers.EarthAtJ2000, epoch, Frames.Frame.TEME);

        var futureEpoch = epoch.Add(TimeSpan.FromHours(1));

        // Attempting to convert mean elements to StateVector at epoch should throw
        var exception = Assert.Throws<InvalidOperationException>(() => meanKep.ToStateVector(futureEpoch));
        Assert.Contains("mean elements", exception.Message.ToLower());
    }

    [Fact]
    public void TLE_ToOsculating_ReturnsValidStateVector()
    {
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        // ToOsculating() should work and return valid osculating state vector
        var osculating = tle.ToOsculating();

        Assert.NotNull(osculating);
        Assert.Equal(OrbitalElementsType.Osculating, osculating.ElementsType);
        Assert.True(osculating.Position.Magnitude() > 6000000); // Reasonable orbital radius
        Assert.True(osculating.Velocity.Magnitude() > 7000); // Reasonable orbital velocity
    }

    [Fact]
    public void TLE_ToOsculatingAtEpoch_ReturnsValidStateVector()
    {
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        var futureEpoch = tle.Epoch.Add(TimeSpan.FromHours(1));

        // ToOsculating(epoch) should work and return valid osculating state vector
        var osculating = tle.ToOsculating(futureEpoch);

        Assert.NotNull(osculating);
        Assert.Equal(OrbitalElementsType.Osculating, osculating.ElementsType);
        Assert.Equal(futureEpoch.TimeSpanFromJ2000().TotalSeconds, osculating.Epoch.TimeSpanFromJ2000().TotalSeconds, 3);
    }

    [Fact]
    public void TLE_ToStateVector_StillWorksViaSGP4()
    {
        // Tle.ToStateVector() should still work because TLE overrides it to use SGP4
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

        // This should NOT throw because Tle.ToStateVector() uses SGP4
        var sv = tle.ToStateVector();

        Assert.NotNull(sv);
        Assert.Equal(OrbitalElementsType.Osculating, sv.ElementsType);
    }
}