// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Physics;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The IGRF model (#1001, design PR #1005, decided by S. Guillet, 2026-12-17) against the independent synthesis of
/// <c>tools/igrf_reference/igrf_ref.py</c> (Data/Igrf/igrf14_reference.txt, written by <c>test_values.py</c> from the frozen
/// copy of IGRF-14's <c>igrf14coeffs.txt</c>, Data/Igrf, read 2026-12-16), the 12 published test values of BGS's
/// pyIGRF14 and 22 values of BGS's IGRF-14 calculator.
/// </summary>
public class GeomagneticModelTests
{
    internal const string CoefficientsPath = "Data/Igrf/igrf14coeffs.txt";
    private const string ReferencePath = "Data/Igrf/igrf14_reference.txt";
    private const double NanoTesla = 1e-9;

    // Records of the agreement with the reference, twice the worst over Linux, Windows and macOS arm64 (the worst is
    // printed by each test)
    private const double GeodeticLimit = 2.5e-10; // nT, the components north, east, down: 1.24e-10 on Linux and macOS arm64, 1.16e-10 on Windows (CI run of 65521e5)
    private const double GeocentricLimit = 2.1e-9; // nT, the vector in the body-fixed frame: 1.00e-9 on Linux and Windows, 0.96e-9 on macOS arm64 (CI run of 65521e5)
    private const double DipoleLimit = 1e-11; // nT, g10, g11, h11

    private static readonly Lazy<GeomagneticModel> Igrf14 = new(() => GeomagneticModel.Load(CoefficientsPath));

    private readonly ITestOutputHelper _output;

    public GeomagneticModelTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    internal static GeomagneticModel Model => Igrf14.Value;

    internal static Time Utc(string iso) =>
        new(DateTime.ParseExact(iso, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal), TimeScale.UTC);

    private static double Rad(double degrees) => degrees * System.Math.PI / 180.0;

    private static IEnumerable<string[]> Reference(string kind) =>
        File.ReadLines(ReferencePath).Select(l => l.Split(' ')).Where(f => f[0] == kind);

    private static double D(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    [Fact]
    public void Load_ReadsTheGeneration()
    {
        var model = Model;
        Assert.Equal("IGRF-14", model.Name);
        Assert.Equal(13, model.MaximumDegree);
        Assert.Equal(ReferenceEllipsoid.Wgs84, model.Datum);
        LabelAssert.Equal(new Time(1900, 1, 1, TimeScale.UTC), model.Coverage.StartDate);
        LabelAssert.Equal(new Time(2030, 1, 1, TimeScale.UTC), model.Coverage.EndDate);
    }

    /// <summary>The components on the geodetic normal of WGS84, at the poles, 1e-3° from them, the equator, the
    /// antimeridian, from the surface to the geostationary altitude, over the model's coverage.</summary>
    [Fact]
    public void GeodeticPoints_MatchTheReference()
    {
        double worst = 0.0;
        int count = 0;
        foreach (var f in Reference("G"))
        {
            var coordinates = new Planetodetic(Rad(D(f[3])), Rad(D(f[2])), D(f[4]), ReferenceEllipsoid.Wgs84);
            var field = Model.GetField(coordinates, Utc(f[1]));
            worst = System.Math.Max(worst, System.Math.Abs(field.North / NanoTesla - D(f[5])));
            worst = System.Math.Max(worst, System.Math.Abs(field.East / NanoTesla - D(f[6])));
            worst = System.Math.Max(worst, System.Math.Abs(field.Down / NanoTesla - D(f[7])));
            Assert.Equal(ReferenceEllipsoid.Wgs84, field.Coordinates.Datum);
            count++;
        }

        _output.WriteLine($"{count} geodetic points: worst |dX|, |dY|, |dZ| = {worst:R} nT");
        Assert.Equal(1215, count);
        Assert.True(worst <= GeodeticLimit, $"{worst:R} nT");
    }

    /// <summary>The vector at body-fixed positions: on the polar axis (colatitudes 0 and 180), 1e-7° from it, the
    /// equator, from 3500 km to the geostationary radius.</summary>
    [Fact]
    public void Positions_MatchTheReference()
    {
        double worst = 0.0;
        int count = 0;
        foreach (var f in Reference("C"))
        {
            double colatitude = D(f[2]), radius = D(f[4]);
            double theta = Rad(colatitude), phi = Rad(D(f[3]));
            var position = colatitude == 0.0 ? new Vector3(0.0, 0.0, radius)
                : colatitude == 180.0 ? new Vector3(0.0, 0.0, -radius)
                : new Vector3(radius * System.Math.Sin(theta) * System.Math.Cos(phi), radius * System.Math.Sin(theta) * System.Math.Sin(phi),
                    radius * System.Math.Cos(theta));
            var field = Model.GetField(position, Utc(f[1]));
            var expected = new Vector3(D(f[5]), D(f[6]), D(f[7]));
            worst = System.Math.Max(worst, (field.Vector / NanoTesla - expected).Magnitude());
            count++;
        }

        _output.WriteLine($"{count} positions: worst |dB| = {worst:R} nT");
        Assert.Equal(675, count);
        Assert.True(worst <= GeocentricLimit, $"{worst:R} nT");
    }

    [Fact]
    public void Dipole_IsTheClosedFormOfTheDegreeOneTerms()
    {
        foreach (var f in Reference("P"))
        {
            double g10 = D(f[2]), g11 = D(f[3]), h11 = D(f[4]);
            var dipole = Model.GetDipole(Utc(f[1]));
            double b0 = System.Math.Sqrt(g10 * g10 + g11 * g11 + h11 * h11);
            Assert.True(System.Math.Abs(dipole.ReferenceField / NanoTesla - b0) <= DipoleLimit, f[1]);
            Assert.Equal(System.Math.PI / 2.0 - System.Math.Acos(-g10 / b0), dipole.NorthPoleLatitude, 12);
            Assert.Equal(System.Math.Atan2(-h11, -g11), dipole.NorthPoleLongitude, 12);
            Assert.Equal(1e7 * System.Math.Pow(6371200.0, 3) * b0 * NanoTesla, dipole.Moment, 1e9);
            LabelAssert.Equal(Utc(f[1]), dipole.Epoch);
        }

        // 2025.0: the boreal pole at 80.789° N, 72.763° W, the moment 7.6897e22 A m² (measurement M4 of the design)
        var d2025 = Model.GetDipole(new Time(2025, 1, 1, TimeScale.UTC));
        Assert.Equal(80.789, d2025.NorthPoleLatitude * 180.0 / System.Math.PI, 3);
        Assert.Equal(-72.763, d2025.NorthPoleLongitude * 180.0 / System.Math.PI, 3);
        Assert.Equal(7.6897e22, d2025.Moment, 0.0001e22);
    }

    /// <summary>The geomagnetic coordinates of the dipole's own pole and of the geographic poles.</summary>
    [Fact]
    public void GeomagneticCoordinates_FollowTheDipole()
    {
        var epoch = new Time(2025, 1, 1, TimeScale.UTC);
        var dipole = Model.GetDipole(epoch);
        double r = 7000000.0, lat = dipole.NorthPoleLatitude, lon = dipole.NorthPoleLongitude;
        var atPole = Model.GetField(new Vector3(r * System.Math.Cos(lat) * System.Math.Cos(lon), r * System.Math.Cos(lat) * System.Math.Sin(lon),
            r * System.Math.Sin(lat)), epoch);
        Assert.Equal(System.Math.PI / 2.0, atPole.GeomagneticLatitude, 7);

        // The geographic south pole lies on the prime meridian of the dipole coordinates, the north pole on the opposite one
        var south = Model.GetField(new Vector3(0.0, 0.0, -r), epoch);
        Assert.Equal(0.0, south.GeomagneticLongitude, 12);
        Assert.Equal(-(System.Math.PI / 2.0 - (System.Math.PI / 2.0 - lat)), south.GeomagneticLatitude, 12);
        var north = Model.GetField(new Vector3(0.0, 0.0, r), epoch);
        Assert.Equal(System.Math.PI, System.Math.Abs(north.GeomagneticLongitude), 12);
        Assert.Equal(lat, north.GeomagneticLatitude, 12);
    }

    /// <summary>pyIGRF14's published test values (tests/tests_igrf14.py, 2 decimals), geocentric: 0.010 nT at most measured
    /// with the reference, the published resolution and that of the single-precision program they were checked with.</summary>
    [Fact]
    public void PublishedTestValues()
    {
        var values = new (double Year, double Colatitude, double Longitude, double Radius, double X, double Y, double Z)[]
        {
            (1900, 175, -150, 6300, -5072.93, 10620.34, -67233.55), (1915, 155, -120, 6350, 14692.62, 12387.97, -59640.81),
            (1930, 135, -90, 6400, 23925.47, 10358.94, -30640.98), (1945, 115, -60, 6450, 23642.86, -200.29, -7607.92),
            (1960, 95, -30, 6500, 23647.00, -9302.27, -3610.73), (1975, 75, 0, 6550, 30050.59, -3367.82, 6332.69),
            (1990, 55, 30, 6600, 25224.81, 1058.25, 30965.61), (2005, 35, 60, 6650, 14718.37, 2842.99, 46050.88),
            (2010, 170, 0, 6371, 17529.48, -7143.78, -42722.46), (2020, 15, 90, 6700, 3734.07, 1294.17, 50833.13),
            (2025, 56, -3, 6375, 28927.56, 261.98, 30910.08), (2030, 45, -5, 6375, 22959.82, 224.80, 40764.14)
        };
        double worst = 0.0;
        foreach (var v in values)
        {
            double theta = Rad(v.Colatitude), phi = Rad(v.Longitude), r = v.Radius * 1000.0;
            var position = new Vector3(r * System.Math.Sin(theta) * System.Math.Cos(phi), r * System.Math.Sin(theta) * System.Math.Sin(phi),
                r * System.Math.Cos(theta));
            var field = Model.GetField(position, new Time((int)v.Year, 1, 1, TimeScale.UTC));
            // The geocentric north, east, down of the published values
            var rHat = position / r;
            var northC = new Vector3(-System.Math.Cos(theta) * System.Math.Cos(phi), -System.Math.Cos(theta) * System.Math.Sin(phi), System.Math.Sin(theta));
            var east = new Vector3(-System.Math.Sin(phi), System.Math.Cos(phi), 0.0);
            worst = System.Math.Max(worst, System.Math.Abs(field.Vector.Dot(northC) / NanoTesla - v.X));
            worst = System.Math.Max(worst, System.Math.Abs(field.Vector.Dot(east) / NanoTesla - v.Y));
            worst = System.Math.Max(worst, System.Math.Abs(-field.Vector.Dot(rHat) / NanoTesla - v.Z));
        }

        _output.WriteLine($"pyIGRF14: worst {worst:R} nT");
        Assert.True(worst <= 0.011, $"{worst:R} nT");
    }

    /// <summary>BGS's IGRF-14 calculator, read 2026-12-16 (tools/igrf_reference/bgs.txt): 22 points, both poles, the
    /// equator, up to 35 786 km, four mid-year dates, rounded to 1 nT and 0.001°; 0.56 nT at most measured.</summary>
    [Theory]
    [InlineData(90, 0, 0, "2025-01-01T00:00:00", 1731, 441, 56851, 14.301, 88.2)]
    [InlineData(-90, 0, 0, "2025-01-01T00:00:00", 14341, -8782, -51703, -31.482, -71.983)]
    [InlineData(0, 0, 0, "2025-01-01T00:00:00", 27457, -1926, -15997, -4.014, -30.166)]
    [InlineData(0, -60, 0, "2025-01-01T00:00:00", 25341, -7587, 4449, -16.668, 9.548)]
    [InlineData(45, 0, 0, "2025-01-01T00:00:00", 23118, 514, 40936, 1.273, 60.539)]
    [InlineData(-30, -45, 400, "2025-01-01T00:00:00", 13076, -4333, -13978, -18.331, -45.418)]
    [InlineData(-25, -50, 400, "2020-01-01T00:00:00", 14924, -4666, -11372, -17.361, -36.027)]
    [InlineData(60, 100, 1000, "2000-01-01T00:00:00", 9417, 0, 36995, -0.002, 75.718)]
    [InlineData(89.999, 30, 0, "2010-01-01T00:00:00", 1866, 545, 56568, 16.274, 88.032)]
    [InlineData(-89.999, 120, 400, "1990-01-01T00:00:00", -11038, -6341, -45088, -150.125, -74.235)]
    [InlineData(10, 200, 35786, "2015-01-01T00:00:00", 102, 18, 35, 10.006, 18.688)]
    [InlineData(51.5, -0.1, 0, "1950-01-01T00:00:00", 18175, -2913, 43390, -9.105, 67.013)]
    [InlineData(-60, 170, 0, "1900-01-01T00:00:00", 11250, 5144, -66087, 24.574, -79.398)]
    [InlineData(35, 135, 100, "1960-01-01T00:00:00", 29463, -3098, 33463, -6.002, 48.482)]
    [InlineData(70, -150, 400, "2029-01-01T00:00:00", 8063, 1727, 46942, 12.087, 80.038)]
    [InlineData(0, 90, 20000, "1945-01-01T00:00:00", 445, -30, -158, -3.87, -19.522)]
    [InlineData(-45, -100, 0, "2005-01-01T00:00:00", 21128, 9771, -28717, 24.819, -50.972)]
    [InlineData(20, 20, 400, "1980-01-01T00:00:00", 27961, -537, 11846, -1.101, 22.957)]
    public void BgsCalculator(double latitude, double longitude, double altitudeKm, string date, double x, double y, double z,
        double declination, double inclination)
    {
        var field = Model.GetField(new Planetodetic(Rad(longitude), Rad(latitude), altitudeKm * 1000.0, ReferenceEllipsoid.Wgs84), Utc(date));
        Assert.True(System.Math.Abs(field.North / NanoTesla - x) <= 1.0, $"X {field.North / NanoTesla:R}");
        Assert.True(System.Math.Abs(field.East / NanoTesla - y) <= 1.0, $"Y {field.East / NanoTesla:R}");
        Assert.True(System.Math.Abs(field.Down / NanoTesla - z) <= 1.0, $"Z {field.Down / NanoTesla:R}");
        // The declination at the poles, where H is about 1800 nT, to 0.003°; elsewhere 0.001°
        double dLimit = System.Math.Abs(latitude) > 89.0 ? 0.003 : 0.001;
        Assert.True(System.Math.Abs(field.Declination * 180.0 / System.Math.PI - declination) <= dLimit, $"D {field.Declination * 180.0 / System.Math.PI:R}");
        Assert.True(System.Math.Abs(field.Inclination * 180.0 / System.Math.PI - inclination) <= 0.001, $"I {field.Inclination * 180.0 / System.Math.PI:R}");
    }

    /// <summary>The mid-year dates of BGS's calculator, which take the fraction of the year (choice E).</summary>
    [Theory]
    [InlineData(-60, -140, 0, "2024-07-02T00:00:00")]
    [InlineData(60, 100, 0, "2024-07-02T00:00:00")]
    [InlineData(-30, -45, 400, "2027-10-01T00:00:00")]
    [InlineData(70, -150, 0, "2023-04-01T00:00:00")]
    public void BgsCalculator_MidYear(double latitude, double longitude, double altitudeKm, string date)
    {
        var expected = File.ReadLines("Data/Igrf/bgs.txt").Select(l => l.Split(' '))
            .Single(f => D(f[0]) == latitude && D(f[1]) == longitude && D(f[2]) == altitudeKm && f[3] == date[..10]);
        var field = Model.GetField(new Planetodetic(Rad(longitude), Rad(latitude), altitudeKm * 1000.0, ReferenceEllipsoid.Wgs84), Utc(date));
        Assert.True(System.Math.Abs(field.North / NanoTesla - D(expected[4])) <= 1.0);
        Assert.True(System.Math.Abs(field.East / NanoTesla - D(expected[5])) <= 1.0);
        Assert.True(System.Math.Abs(field.Down / NanoTesla - D(expected[6])) <= 1.0);
    }

    [Fact]
    public void Elements_FollowTheComponents()
    {
        var field = Model.GetField(new Planetodetic(Rad(2.35), Rad(48.85), 35.0, ReferenceEllipsoid.Wgs84), new Time(2025, 6, 1, TimeScale.UTC));
        Assert.Equal(System.Math.Sqrt(field.North * field.North + field.East * field.East), field.HorizontalIntensity, 1e-20);
        Assert.Equal(field.Vector.Magnitude(), field.Magnitude);
        Assert.Equal(field.Magnitude, System.Math.Sqrt(field.HorizontalIntensity * field.HorizontalIntensity + field.Down * field.Down), 1e-20);
        Assert.Equal(System.Math.Atan2(field.East, field.North), field.Declination);
        Assert.Equal(System.Math.Atan2(field.Down, field.HorizontalIntensity), field.Inclination);
        // North, east, down are an orthonormal frame: the vector's magnitude is that of its components
        Assert.Equal(field.Magnitude, System.Math.Sqrt(field.North * field.North + field.East * field.East + field.Down * field.Down), 1e-20);
    }

    /// <summary>At a pole, north is the direction of the meridian of the longitude given; the horizontal field is the same.</summary>
    [Fact]
    public void Pole_NorthAlongTheMeridianOfTheLongitude()
    {
        var epoch = new Time(2025, 1, 1, TimeScale.UTC);
        var at0 = Model.GetField(new Planetodetic(0.0, System.Math.PI / 2.0, 0.0, ReferenceEllipsoid.Wgs84), epoch);
        var at90 = Model.GetField(new Planetodetic(System.Math.PI / 2.0, System.Math.PI / 2.0, 0.0, ReferenceEllipsoid.Wgs84), epoch);
        Assert.Equal(at0.North, at90.East, 1e-15);
        Assert.Equal(at0.East, -at90.North, 1e-15);
        Assert.Equal(at0.Down, at90.Down, 1e-15);
        Assert.Equal(at0.HorizontalIntensity, at90.HorizontalIntensity, 1e-15);

        // On the polar axis given as a position, the meridian of longitude 0
        var axis = Model.GetField(new Vector3(0.0, 0.0, 6356752.314245179), epoch);
        Assert.Equal(0.0, axis.Coordinates.Longitude);
        Assert.Equal(System.Math.PI / 2.0, axis.Coordinates.Latitude);
        Assert.Equal(at0.North, axis.North, 1e-15);
        Assert.Equal(at0.East, axis.East, 1e-15);
        Assert.Equal(at0.Down, axis.Down, 1e-15);
    }

    /// <summary>A null datum is the model's, WGS84; another datum moves the components by 0.014 nT at most (M2), not the vector.</summary>
    [Fact]
    public void Datum_OfTheComponents()
    {
        var epoch = new Time(2025, 1, 1, TimeScale.UTC);
        var position = new Vector3(3000000.0, 4000000.0, 4500000.0);
        var byDefault = Model.GetField(position, epoch);
        var wgs84 = Model.GetField(position, epoch, ReferenceEllipsoid.Wgs84);
        Assert.Equal(ReferenceEllipsoid.Wgs84, byDefault.Coordinates.Datum);
        Assert.Equal(wgs84.North, byDefault.North);
        Assert.Equal(wgs84.Down, byDefault.Down);

        var pck = ReferenceEllipsoid.Of(PlanetsAndMoons.EarthBody);
        var onPck = Model.GetField(position, epoch, pck);
        Assert.Equal(pck, onPck.Coordinates.Datum);
        Assert.Equal(wgs84.Vector, onPck.Vector);
        Assert.True(System.Math.Abs(onPck.North - wgs84.North) < 0.02 * NanoTesla);
        Assert.True(System.Math.Abs(onPck.Down - wgs84.Down) < 0.02 * NanoTesla);
        Assert.Equal(wgs84.East, onPck.East, 1e-22);

        // Coordinates without a datum are on the model's
        var coordinates = new Planetodetic(0.3, 0.7, 1000.0);
        var nullDatum = Model.GetField(coordinates, epoch);
        var explicitDatum = Model.GetField(coordinates with { Datum = ReferenceEllipsoid.Wgs84 }, epoch);
        Assert.Equal(explicitDatum.Vector, nullDatum.Vector);
        Assert.Equal(ReferenceEllipsoid.Wgs84, nullDatum.Coordinates.Datum);

        // Coordinates on the shape of the body: the same point as its position read back on that datum
        var onShape = Model.GetField(coordinates with { Datum = pck }, epoch);
        var back = Model.GetField(onShape.Position, epoch, pck);
        Assert.True((onShape.Vector - back.Vector).Magnitude() < 1e-19);
    }

    /// <summary>The coverage, its ends included, and the second of a leap second.</summary>
    [Fact]
    public void Coverage_EndsIncluded_OutsideThrows()
    {
        var position = new Vector3(7000000.0, 0.0, 0.0);
        Model.GetField(position, new Time(1900, 1, 1, TimeScale.UTC));
        Model.GetField(position, new Time(2030, 1, 1, TimeScale.UTC));
        Model.GetDipole(new Time(2030, 1, 1, TimeScale.UTC));
        var before = Assert.Throws<InvalidOperationException>(() => Model.GetField(position, new Time(1899, 12, 31, 23, 59, 59, TimeScale.UTC)));
        Assert.Contains("IGRF-14", before.Message);
        Assert.Throws<InvalidOperationException>(() => Model.GetField(position, new Time(2030, 1, 1, 0, 0, 1, TimeScale.UTC)));
        Assert.Throws<InvalidOperationException>(() => Model.GetDipole(new Time(2031, 1, 1, TimeScale.TDB)));
        Assert.Throws<InvalidOperationException>(() =>
            Model.GetField(new Planetodetic(0.0, 0.0, 0.0), new Time(2040, 1, 1, TimeScale.UTC)));

        // An epoch of another scale is the same instant: its UTC label
        var tdb = new Time(2025, 1, 1, 12, 0, 0, TimeScale.TDB);
        Assert.Equal(Model.GetField(position, tdb.ToUtc()).Vector, Model.GetField(position, tdb).Vector);

        // Inside the leap second of 2016-12-31, the second before (LS1)
        var leap = Time.Parse("2016-12-31T23:59:60.5 UTC");
        var before59 = new Time(new DateTime(2016, 12, 31, 23, 59, 59, 500, DateTimeKind.Utc), TimeScale.UTC);
        Assert.Equal(Model.GetField(position, before59).Vector, Model.GetField(position, leap).Vector);
    }

    [Fact]
    public void Positions_Refused()
    {
        var epoch = new Time(2025, 1, 1, TimeScale.UTC);
        Assert.Equal("position", Assert.Throws<ArgumentException>(() => Model.GetField(new Vector3(double.NaN, 0.0, 0.0), epoch)).ParamName);
        Assert.Equal("position", Assert.Throws<ArgumentException>(() => Model.GetField(new Vector3(double.PositiveInfinity, 0.0, 0.0), epoch)).ParamName);
        Assert.Equal("position", Assert.Throws<ArgumentOutOfRangeException>(() => Model.GetField(new Vector3(3484999.0, 0.0, 0.0), epoch)).ParamName);
        Assert.Equal("position", Assert.Throws<ArgumentOutOfRangeException>(() => Model.GetField(Vector3.Zero, epoch)).ParamName);
        Model.GetField(new Vector3(GeomagneticModel.MinimumRadius, 0.0, 0.0), epoch);

        Assert.Equal("coordinates", Assert.Throws<ArgumentOutOfRangeException>(() => Model.GetField(new Planetodetic(0.0, 2.0, 0.0), epoch)).ParamName);
        Assert.Equal("coordinates", Assert.Throws<ArgumentOutOfRangeException>(() => Model.GetField(new Planetodetic(double.NaN, 0.0, 0.0), epoch)).ParamName);
        Assert.Equal("coordinates", Assert.Throws<ArgumentOutOfRangeException>(() => Model.GetField(new Planetodetic(0.0, 0.0, double.NaN), epoch)).ParamName);
        Assert.Equal("coordinates", Assert.Throws<ArgumentOutOfRangeException>(() => Model.GetField(new Planetodetic(0.0, 0.0, -3000000.0), epoch)).ParamName);
        // Any finite longitude
        Assert.Equal(Model.GetField(new Planetodetic(0.5, 0.2, 0.0), epoch).Vector.X,
            Model.GetField(new Planetodetic(0.5 + 4.0 * System.Math.PI, 0.2, 0.0), epoch).Vector.X, 1e-18);
    }

    [Fact]
    public void ToFrame_RotatesAtTheEpoch()
    {
        var epoch = new Time(2025, 3, 1, 12, 0, 0, TimeScale.TDB);
        var field = Model.GetField(new Vector3(-2000000.0, 5000000.0, 3500000.0), epoch);
        Assert.Equal(PlanetsAndMoons.EarthBody.Frame, field.Frame);

        var inIcrf = field.ToFrame(Frame.ICRF);
        Assert.Equal(field.Magnitude, inIcrf.Magnitude(), 1e-18);
        var expected = field.Vector.Rotate(PlanetsAndMoons.EarthBody.Frame.ToFrame(Frame.ICRF, epoch).Rotation);
        Assert.Equal(expected, inIcrf);
        // Back to the body frame
        var back = new Frame(field.Frame.Name);
        Assert.True((field.ToFrame(back) - field.Vector).Magnitude() < 1e-18);

        Assert.Equal("frame", Assert.Throws<ArgumentNullException>(() => field.ToFrame(null)).ParamName);
        Assert.Equal("frame", Assert.Throws<ArgumentException>(() => field.ToFrame(new Frame("NOT_A_FRAME_1001"))).ParamName);
    }

    /// <summary>
    /// The rotation of ToFrame against SPICE: a field whose vector is the position of DSS-13 in the Earth's frame, read from
    /// its SPK, rotated into ICRF, ECLIPJ2000 and IAU_EARTH, is the position spkezr_c reads in that frame (the station's SPK
    /// read in each frame), to the rounding of the positions.
    /// </summary>
    [Fact]
    public void ToFrame_AgainstSpice()
    {
        var epoch = new Time(2025, 3, 1, 12, 0, 0, TimeScale.TDB);
        var earth = PlanetsAndMoons.EarthBody;
        var dss13 = new IO.Astrodynamics.Surface.Site(GroundStations.Dss13, earth);
        var bodyFixed = dss13.GetEphemeris(epoch, earth, earth.Frame, Aberration.None).Position;
        var probe = new MagneticField(epoch, bodyFixed, bodyFixed, new Planetodetic(0.0, 0.0, 0.0, ReferenceEllipsoid.Wgs84), 0.0, 0.0, 0.0,
            0.0, 0.0);
        foreach (var frame in new[] { Frame.ICRF, Frame.ECLIPJ2000, new Frame("IAU_EARTH") })
        {
            var expected = dss13.GetEphemeris(epoch, earth, frame, Aberration.None).Position;
            double difference = (probe.ToFrame(frame) - expected).Magnitude();
            _output.WriteLine($"{frame.Name}: {difference:R} m");
            // 5.12e-9 m at most, the same on Linux, Windows and macOS arm64 (CI run of 65521e5)
            Assert.True(difference < 1.1e-8, $"{frame.Name}: {difference:R} m");
        }
    }

    [Fact]
    public void Parse_TheReaderAndItsRefusals()
    {
        var text = File.ReadAllText(CoefficientsPath);
        Assert.True(GeomagneticModel.TryParse(text, out var parsed));
        Assert.Equal("IGRF-14", parsed.Name);
        Assert.True(GeomagneticModel.TryParse(new StringReader(text), out _));
        Assert.True(GeomagneticModel.TryLoad(CoefficientsPath, out _));
        Assert.False(GeomagneticModel.TryLoad("Data/Igrf/no_such_file.txt", out var missing));
        Assert.Null(missing);
        Assert.False(GeomagneticModel.TryLoad(null, out _));
        Assert.False(GeomagneticModel.TryParse((string)null, out _));
        Assert.False(GeomagneticModel.TryParse((TextReader)null, out _));
        Assert.Throws<ArgumentNullException>(() => GeomagneticModel.Load(null));
        Assert.Throws<ArgumentNullException>(() => GeomagneticModel.Parse((string)null));
        Assert.Throws<ArgumentNullException>(() => GeomagneticModel.Parse((TextReader)null));
        Assert.Throws<FileNotFoundException>(() => GeomagneticModel.Load("Data/Igrf/no_such_file.txt"));

        // A minimal table of degree 1 without a generation in its header, and the same table refused field by field
        const string header = "# a table\nc/s deg ord IGRF IGRF SV\ng/h n m 2000.0 2005.0 2005-10\n";
        const string rows = "g 1 0 -30000 -29900 10\ng 1 1 -2000 -1900 5\nh 1 1 5000 4900 -5\n";
        var minimal = GeomagneticModel.Parse(header + rows);
        // Blank lines, a byte order mark, CR/LF and trailing blanks read as the same table
        var spaced = GeomagneticModel.Parse("\uFEFF" + (header + "\n   \n" + rows).Replace("\n", "  \r\n"));
        Assert.Equal(minimal.GetDipole(new Time(2003, 1, 1, TimeScale.UTC)).ReferenceField,
            spaced.GetDipole(new Time(2003, 1, 1, TimeScale.UTC)).ReferenceField);
        Assert.Equal("IGRF", minimal.Name);
        Assert.Equal(1, minimal.MaximumDegree);
        LabelAssert.Equal(new Time(2010, 1, 1, TimeScale.UTC), minimal.Coverage.EndDate);
        var dipole = minimal.GetDipole(new Time(2007, 1, 1, TimeScale.UTC));
        double years = 2.0;
        Assert.Equal(System.Math.Sqrt(System.Math.Pow(-29900 + 10 * years, 2) + System.Math.Pow(-1900 + 5 * years, 2) + System.Math.Pow(4900 - 5 * years, 2)) * NanoTesla,
            dipole.ReferenceField, 1e-18);

        AssertRefused("", "no line 'g/h n m'");
        AssertRefused(header, "no coefficient");
        AssertRefused("g/h n m\n" + rows, "no epoch");
        AssertRefused("g/h n m x 2005.0 sv\n" + rows, "'x' is not a number");
        AssertRefused("g/h n m 2000.0 2004.0 sv\n" + rows, "does not follow");
        AssertRefused(header + "g 1 0 -30000 10\n", "fields");
        AssertRefused(header + "k 1 0 -30000 -29900 10\n", "neither g nor h");
        AssertRefused(header + "g 0 0 1 1 1\n", "degree");
        // A degree above 100 is refused before anything is built (the review of #1001: a degree of 46000 ran out of memory
        // in TryParse)
        AssertRefused(header + "g 101 0 1 1 1\n", "from 1 to 100");
        Assert.False(GeomagneticModel.TryParse("g/h n m 2000.0 2005.0 sv\ng 46000 0 1 1 1\n", out _));
        AssertRefused(header + "g 1 2 1 1 1\n", "order");
        AssertRefused(header + "h 1 0 1 1 1\n", "order 1 or more");
        AssertRefused(header + "g 1 0 NaN 1 1\n", "finite");
        AssertRefused(header + "g 1 0 1e400 1 1\n", "finite");
        AssertRefused(header + rows + "g 1 0 1 1 1\n", "twice");
        AssertRefused(header + "g 1 1 -2000 -1900 5\nh 1 1 5000 4900 -5\n", "g of degree 1 and order 0 is missing");
        AssertRefused(header + "g 1 0 -30000 -29900 10\ng 1 1 -2000 -1900 5\n", "h of degree 1 and order 1 is missing");
        Assert.False(GeomagneticModel.TryParse(header, out _));
    }

    private static void AssertRefused(string text, string fragment)
    {
        var e = Assert.Throws<FormatException>(() => GeomagneticModel.Parse(text));
        Assert.Contains(fragment, e.Message);
        Assert.StartsWith("Line ", e.Message);
    }
}
