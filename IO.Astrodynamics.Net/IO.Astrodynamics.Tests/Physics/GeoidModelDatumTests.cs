using System;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.SolarSystemObjects;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Physics;

/// <summary>
/// The datum members of <see cref="GeoidModel"/> (#998, on #995's <see cref="ReferenceEllipsoid"/>): N on another datum
/// against an independent reference, the intersection of the datum's normal with the geoid surface found by iteration,
/// the height above the geoid, the round trip and the arguments.
/// </summary>
public class GeoidModelDatumTests
{
    private const double Deg = IO.Astrodynamics.Constants.Deg2Rad;
    private static readonly ReferenceEllipsoid Sphere = new("sphere", 6371000.0, 0.0);
    private readonly ITestOutputHelper _output;

    public GeoidModelDatumTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static readonly (double Latitude, double Longitude)[] Points =
    [
        (0.0, 0.0), (37.3, -119.4), (-42.1, 147.3), (60.5, 25.0), (-71.2, -60.0), (89.0, 10.0), (-89.5, 100.0),
        (90.0, 0.0), (-90.0, 0.0), (5.0, 179.9), (5.0, -179.9), (28.0, 86.9), (19.5, -155.5)
    ];

    // The geoid point on the normal of D at (λ, φ): the height t above D where the point X(t) = P + t n lies on the geoid,
    // f(t) = h_M(X) − N_M(λ_M(X), φ_M(X)) = 0, by bisection over [−200 km, 200 km] (f grows with t at the rate cos Δ); the
    // model's bicubic on its own ellipsoid gives N_M
    private static double Intersection(GeoidModel model, ReferenceEllipsoid datum, double longitude, double latitude)
    {
        var p = datum.ToCartesianCoordinates(new Planetodetic(longitude, latitude, 0.0, datum));
        var n = new Vector3(System.Math.Cos(latitude) * System.Math.Cos(longitude), System.Math.Cos(latitude) * System.Math.Sin(longitude),
            System.Math.Sin(latitude));

        double F(double t)
        {
            var onModel = model.Datum.ToPlanetodetic(p + n * t);
            return onModel.Altitude - model.GetUndulation(onModel.Longitude, onModel.Latitude);
        }

        double low = -200000.0, high = 200000.0;
        for (int k = 0; k < 200 && high - low > 0.0; k++)
        {
            double middle = 0.5 * (low + high);
            if (middle <= low || middle >= high)
            {
                break;
            }

            if (F(middle) < 0.0)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return 0.5 * (low + high);
    }

    [Fact]
    public void Undulation_OnOtherDatums_AgainstTheIntersectionOfTheNormal()
    {
        var model = GeoidModel.Load(GeoidModelTests.Global2);
        var pck = ReferenceEllipsoid.Of(PlanetsAndMoons.EarthBody);
        var results = new System.Collections.Generic.List<(string, double, double)>();
        foreach (var (name, datum, threshold) in new[]
                 {
                     ("WGS84", ReferenceEllipsoid.Wgs84, GeoidDatumThresholds.NearDatums),
                     ("GRS80", ReferenceEllipsoid.Grs80, GeoidDatumThresholds.NearDatums),
                     ("PCK", pck, GeoidDatumThresholds.NearDatums),
                     ("sphere", Sphere, GeoidDatumThresholds.Sphere)
                 })
        {
            double worst = 0.0;
            foreach (var (latitude, longitude) in Points)
            {
                double n = model.GetUndulation(longitude * Deg, latitude * Deg, datum);
                double reference = Intersection(model, datum, longitude * Deg, latitude * Deg);
                worst = System.Math.Max(worst, System.Math.Abs(n - reference));
            }

            _output.WriteLine($"{name}: worst {worst:E3} m against the intersection of the normal");
            results.Add((name, worst, threshold));
        }

        foreach (var (name, worst, threshold) in results)
        {
            Assert.True(worst <= threshold, $"{name}: {worst}");
        }
    }

    [Fact]
    public void Undulation_WithoutDatum_IsTheModels_AndOnThePckDatum_About40cmAbove()
    {
        var model = GeoidModel.Load(GeoidModelTests.Global2);
        var pck = ReferenceEllipsoid.Of(PlanetsAndMoons.EarthBody);
        foreach (var (latitude, longitude) in Points)
        {
            double n = model.GetUndulation(longitude * Deg, latitude * Deg);
            Assert.Equal(model.UndulationOnModelDatum(longitude * Deg, latitude * Deg), n);
            Assert.Equal(n, model.GetUndulation(longitude * Deg, latitude * Deg, ReferenceEllipsoid.Wgs84));
            double offset = model.GetUndulation(longitude * Deg, latitude * Deg, pck) - n;
            // #995's offset between the two ellipsoids, 0.400 m at the equator to 0.414 m at the poles
            Assert.InRange(offset, 0.399, 0.415);
        }
    }

    [Fact]
    public void HeightAboveGeoid_DoesNotDependOnTheDatumOfThePoint()
    {
        var model = GeoidModel.Load(GeoidModelTests.Global2);
        var pck = ReferenceEllipsoid.Of(PlanetsAndMoons.EarthBody);
        double worst = 0.0;
        foreach (var (latitude, longitude) in Points)
        {
            var wgs = new Planetodetic(longitude * Deg, latitude * Deg, 1234.5, ReferenceEllipsoid.Wgs84);
            double h = model.GetHeightAboveGeoid(wgs);
            Assert.Equal(1234.5 - model.GetUndulation(longitude * Deg, latitude * Deg), h, 9);
            foreach (var datum in new[] { ReferenceEllipsoid.Grs80, pck, Sphere })
            {
                double other = model.GetHeightAboveGeoid(wgs.ToDatum(datum));
                worst = System.Math.Max(worst, System.Math.Abs(other - h));
            }
        }

        _output.WriteLine($"H on other datums: worst {worst:E3} m");
        Assert.True(worst <= GeoidDatumThresholds.HeightAcrossDatums, $"{worst}");
    }

    [Fact]
    public void HeightAboveGeoid_OfAPointWithoutDatum_ReadsTheEarthsGeodeticDatum()
    {
        var model = GeoidModel.Load(GeoidModelTests.Global2);
        var earth = PlanetsAndMoons.EarthBody;
        var bare = new Planetodetic(2.35 * Deg, 48.85 * Deg, 100.0);
        double h = model.GetHeightAboveGeoid(bare);
        Assert.Equal(model.GetHeightAboveGeoid(bare with { Datum = earth.GeodeticDatum }), h);
        // The Earth's geodetic datum is WGS84 (#995), the model's: a point without datum reads as h − GetUndulation(lon, lat)
        Assert.Equal(ReferenceEllipsoid.Wgs84, earth.GeodeticDatum);
        Assert.Equal(100.0 - model.GetUndulation(bare.Longitude, bare.Latitude), h);
        // The same doubles on the PCK ellipsoid, given explicitly, read the point 0.40 m apart
        double offset = 100.0 - model.GetUndulation(bare.Longitude, bare.Latitude)
                        - model.GetHeightAboveGeoid(bare with { Datum = ReferenceEllipsoid.Of(earth) });
        _output.WriteLine($"Paris, the same doubles on the PCK ellipsoid: {offset:F4} m");
        Assert.InRange(offset, 0.399, 0.415);
    }

    [Fact]
    public void ToPlanetodetic_RoundTrips()
    {
        var model = GeoidModel.Load(GeoidModelTests.Global2);
        var pck = ReferenceEllipsoid.Of(PlanetsAndMoons.EarthBody);
        double worst = 0.0;
        foreach (var (latitude, longitude) in Points)
        {
            foreach (var datum in new[] { null, ReferenceEllipsoid.Wgs84, ReferenceEllipsoid.Grs80, pck, Sphere })
            {
                var point = model.ToPlanetodetic(longitude * Deg, latitude * Deg, 12.0, datum);
                Assert.Same(datum ?? model.Datum, point.Datum);
                Assert.Equal(longitude * Deg, point.Longitude);
                Assert.Equal(latitude * Deg, point.Latitude);
                Assert.Equal(12.0 + model.GetUndulation(longitude * Deg, latitude * Deg, datum), point.Altitude);
                worst = System.Math.Max(worst, System.Math.Abs(model.GetHeightAboveGeoid(point) - 12.0));
            }
        }

        _output.WriteLine($"Round trip: worst {worst:E3} m");
        // H (1 − cos Δ): 12 m along D's normal read along M's, Δ up to 3.4e-3 rad between a sphere and WGS84
        Assert.True(worst <= GeoidDatumThresholds.RoundTrip, $"{worst}");
    }

    [Fact]
    public void Covers_AndNoValue()
    {
        var model = GeoidModel.Load(GeoidModelTests.California25);
        Assert.True(model.Covers(-119.0 * Deg, 37.0 * Deg));
        Assert.True(model.Covers(-119.0 * Deg, 37.0 * Deg, ReferenceEllipsoid.Grs80));
        Assert.False(model.Covers(-122.0 * Deg, 37.0 * Deg));
        // the nodes of the edges given on GRS80: the latitude the datum steps find on WGS84 lies within 1e-9° of the edge
        foreach (var (lat, lon) in new[] { (35.0, -121.0), (35.0, -115.0), (39.0, -121.0), (39.0, -115.0), (35.0, -118.0) })
        {
            Assert.True(model.Covers(lon * Deg, lat * Deg, ReferenceEllipsoid.Grs80), $"({lat}, {lon})");
        }

        // given on the PCK ellipsoid, 35° N is 1.2e-7° (1.3 cm) south of the WGS84 35° N of the grid's southern edge: outside
        Assert.False(model.Covers(-118.0 * Deg, 35.0 * Deg, ReferenceEllipsoid.Of(PlanetsAndMoons.EarthBody)));
        Assert.True(model.Covers(-118.0 * Deg, 35.000001 * Deg, ReferenceEllipsoid.Of(PlanetsAndMoons.EarthBody)));

        Assert.False(model.Covers(-119.0 * Deg, 40.0 * Deg, Sphere));
        Assert.Throws<InvalidOperationException>(() => model.GetUndulation(-122.0 * Deg, 37.0 * Deg));
        Assert.Throws<InvalidOperationException>(() => model.ToPlanetodetic(-122.0 * Deg, 37.0 * Deg, 0.0));
        Assert.Throws<InvalidOperationException>(() =>
            model.GetHeightAboveGeoid(new Planetodetic(-122.0 * Deg, 37.0 * Deg, 0.0, ReferenceEllipsoid.Wgs84)));
    }

    [Fact]
    public void Arguments_AreChecked()
    {
        var model = GeoidModel.Load(GeoidModelTests.Global2);
        Assert.Equal("longitude", Assert.Throws<ArgumentOutOfRangeException>(() => model.GetUndulation(double.NaN, 0.0)).ParamName);
        Assert.Equal("latitude", Assert.Throws<ArgumentOutOfRangeException>(() => model.GetUndulation(0.0, 2.0)).ParamName);
        Assert.Equal("latitude", Assert.Throws<ArgumentOutOfRangeException>(() => model.Covers(0.0, double.NaN)).ParamName);
        Assert.Equal("heightAboveGeoid", Assert.Throws<ArgumentOutOfRangeException>(() => model.ToPlanetodetic(0.0, 0.0, double.NaN)).ParamName);
        Assert.Equal("longitude", Assert.Throws<ArgumentOutOfRangeException>(() => model.ToPlanetodetic(double.PositiveInfinity, 0.0, 0.0)).ParamName);
        Assert.Equal("Latitude", Assert.Throws<ArgumentOutOfRangeException>(() =>
            model.GetHeightAboveGeoid(new Planetodetic(0.0, double.NaN, 0.0, ReferenceEllipsoid.Wgs84))).ParamName);
        Assert.Equal("Altitude", Assert.Throws<ArgumentOutOfRangeException>(() =>
            model.GetHeightAboveGeoid(new Planetodetic(0.0, 0.0, double.NaN, ReferenceEllipsoid.Wgs84))).ParamName);
        // any finite longitude, reduced
        Assert.Equal(model.GetUndulation(10.0 * Deg, 5.0 * Deg), model.GetUndulation((10.0 + 3600.0) * Deg, 5.0 * Deg), 9);
    }
}

/// <summary>
/// The thresholds of the datum tests: twice the worst value of Linux x64, Windows x64 and macOS arm64, rounded up (CI run
/// 50047612875, 2026-12-17: against the bisection 2.143e-9 m on WGS84 (macOS arm64; 1.874e-9 m on Linux and Windows),
/// 1.819e-9 m on the sphere, the rounding of the body-fixed coordinates; 4.871e-9 m for H across datums; 6.828e-5 m for
/// the round trip, H (1 − cos Δ) on the sphere).
/// </summary>
internal static class GeoidDatumThresholds
{
    internal const double NearDatums = 4.3e-9;
    internal const double Sphere = 3.7e-9;
    internal const double HeightAcrossDatums = 9.8e-9;
    internal const double RoundTrip = 1.4e-4;
}
