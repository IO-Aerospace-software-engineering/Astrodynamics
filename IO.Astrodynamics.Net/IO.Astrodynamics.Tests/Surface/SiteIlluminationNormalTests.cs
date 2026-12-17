// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Surface;

/// <summary>
/// #654 (D9 of #850, decided by S. Guillet, 2026-12-02): the illumination of a site is measured from the geodetic normal
/// at its planetodetic coordinates, the zenith of a site frame, whatever the site, by the library's search. Before, a site
/// of the kernels went to <c>gfilum_c</c>, which takes the normal of <c>surfnm_c</c> at the point: above the ellipsoid it
/// is tilted from the geodetic normal by atan(k tan φ) − φ, k = (N (1 − e²) + h) / ((1 − e²) (N + h)), and a site's
/// windows depended on how it was built. The references are those of
/// <c>tools/geometry_reference/site_illumination_reference.py</c> (<c>site_illumination_reference.json</c>): the roots of
/// the incidence from the geodetic normal, and <c>gfilum_c</c> at the same points.
/// </summary>
public class SiteIlluminationNormalTests
{
    // The managed search at 1 µs against the reference (GeometryReference.ThresholdCrossing)
    private const double ManagedThreshold = GeometryReference.ThresholdCrossing;

    // The native searches at CSPICE's default tolerance of 1e-6 s against the reference at 1e-9 s (KernelWindowSearchTests)
    private const double NativeThreshold = 9.6e-7;

    private static readonly Lazy<Dictionary<string, double[][]>> Reference = new(() =>
        JsonSerializer.Deserialize<Dictionary<string, double[][]>>(File.ReadAllText("Data/GeometryReference/site_illumination_reference.json")));

    private static readonly Window SearchWindow = new(TimeSystem.Time.CreateTdb(755870700.0), TimeSystem.Time.CreateTdb(755957100.0));
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(60.0);

    private readonly ITestOutputHelper _output;

    public SiteIlluminationNormalTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static CelestialBody Earth => new(PlanetsAndMoons.Earth);
    private static Site Dss13 => new(13, "DSS-13", Earth, IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(Earth));

    // The points of the reference: the longitude of DSS-13, the latitude (NaN: DSS-13's), the altitude and the threshold
    public static IEnumerable<object[]> Points()
    {
        yield return ["dss13 1071 m", double.NaN, 1071.0, 90.0];
        yield return ["dss13 5000 m", double.NaN, 5000.0, 90.0];
        yield return ["lat 0 1071 m", 0.0, 1071.0, 90.0];
        foreach (var latitude in new[] { 35.0, 60.0 })
        foreach (var altitude in new[] { 1071.0, 10000.0, 100000.0 })
        {
            yield return [$"lat {latitude:0} {altitude:0} m", latitude, altitude, 90.0];
        }

        yield return ["lat 89 100000 m", 89.0, 100000.0, 113.27];
    }

    private static Planetodetic PointOf(double latitudeDeg, double altitude)
    {
        var dss13 = Dss13.Planetodetic.ToDatum(IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(Earth));
        double latitude = double.IsNaN(latitudeDeg) ? dss13.Latitude : latitudeDeg * IO.Astrodynamics.Constants.Deg2Rad;
        return new Planetodetic(longitude: dss13.Longitude, latitude: latitude, altitude: altitude, datum: IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(IO.Astrodynamics.SolarSystemObjects.PlanetsAndMoons.EarthBody));
    }

    private static string Key(string label, double thresholdDeg) =>
        $"point_sun_incidence {label} > {(thresholdDeg == 90.0 ? "90" : "113.27")} deg NONE";

    // The ends of the windows inside the search window, TDB seconds from J2000
    private static double[] Edges(IEnumerable<double[]> windows) =>
        windows.SelectMany(w => w).Where(t => t > 755870700.0 + 1e-6 && t < 755957100.0 - 1e-6).ToArray();

    private static double[] Edges(IEnumerable<Window> windows) =>
        Edges(windows.Select(w => new[] { w.StartDate.ToTdb().TimeSpanFromJ2000().TotalSeconds, w.EndDate.ToTdb().TimeSpanFromJ2000().TotalSeconds }));

    private double Worst(string label, double[] expected, double[] actual)
    {
        Assert.NotEmpty(expected);
        Assert.Equal(expected.Length, actual.Length);
        double worst = expected.Zip(actual, (e, a) => System.Math.Abs(a - e)).Max();
        _output.WriteLine($"MEASURE {label}: worst {worst:E3} s over {expected.Length} edges");
        return worst;
    }

    [Theory]
    [MemberData(nameof(Points))]
    public void SiteFromCoordinates_AboveTheEllipsoid_TheGeodeticNormal(string label, double latitudeDeg, double altitude, double thresholdDeg)
    {
        // The library's search, unchanged by #654: the roots of the incidence from the geodetic normal, up to 100 km
        var site = new Site(96, "SITE654", Earth, PointOf(latitudeDeg, altitude));
        var windows = site.FindIlluminationWindows(SearchWindow, IlluminationAngle.Incidence, RelationalOperator.GreaterThan,
            thresholdDeg * IO.Astrodynamics.Constants.Deg2Rad, TestHelpers.Sun, new WindowSearchOptions { Step = Step });
        double worst = Worst(label + ", site from coordinates", Edges(Reference.Value[Key(label, thresholdDeg) + " geodetic"]), Edges(windows));
        Assert.True(worst <= ManagedThreshold, $"{label}: {worst:E3} s");
    }

    // The second order of the linear prediction of a moved edge, relative to the move (twice the worst measured)
    private const double SecondOrder = 1.3e-4;

    [Theory]
    [MemberData(nameof(Points))]
    public void Gfilum_AboveTheEllipsoid_TheNormalOfTheClosedTilt(string label, double latitudeDeg, double altitude, double thresholdDeg)
    {
        // gfilum_c at a point above the ellipsoid (SpiceApi.FindWindowsOnIlluminationConstraint, which keeps it) takes the
        // normal of surfnm_c there: at each of its edges the incidence from the normal of the closed tilt is the threshold,
        // and the edge of the site from the same coordinates is moved from it by the difference of the two incidences over
        // the rate of the incidence, to the second order of the move (6.5e-5 of the 1.597 s at 60 deg and 100 km, measured on
        // Linux x64; twice that). This is the gap #654 removed between a site of the kernels and a site from coordinates
        var earth = Earth;
        var sun = TestHelpers.Sun;
        var point = PointOf(latitudeDeg, altitude);
        double threshold = thresholdDeg * IO.Astrodynamics.Constants.Deg2Rad;
        var gfilum = SpiceApi.Instance.FindWindowsOnIlluminationConstraint(SearchWindow, 399013, 399, earth.Frame, point, IlluminationAngle.Incidence,
            RelationalOperator.GreaterThan, threshold, 0.0, Aberration.None, Step, 10);
        var gfilumEdges = Edges(Reference.Value[Key(label, thresholdDeg) + " gfilum"]);
        Assert.True(Worst(label + ", gfilum", gfilumEdges, Edges(gfilum)) <= NativeThreshold);

        // The normal of surfnm_c at the point, closed form: latitude ψ = atan(k tan φ) in the meridian of the point
        double a = earth.EquatorialRadius;
        double c = earth.PolarRadius;
        double e2 = 1.0 - c * c / (a * a);
        double sinPhi = System.Math.Sin(point.Latitude);
        double n = a / System.Math.Sqrt(1.0 - e2 * sinPhi * sinPhi);
        double k = (n * (1.0 - e2) + point.Altitude) / ((1.0 - e2) * (n + point.Altitude));
        double psi = System.Math.Atan(k * System.Math.Tan(point.Latitude));
        var tilted = new Vector3(System.Math.Cos(psi) * System.Math.Cos(point.Longitude), System.Math.Cos(psi) * System.Math.Sin(point.Longitude), System.Math.Sin(psi));

        var site = new Site(95, "SITE654T", earth, point);
        var managedEdges = Edges(site.FindIlluminationWindows(SearchWindow, IlluminationAngle.Incidence, RelationalOperator.GreaterThan, threshold, sun,
            new WindowSearchOptions { Step = Step }));
        Assert.Equal(gfilumEdges.Length, managedEdges.Length);
        double worstTilt = 0.0, worstMove = 0.0, largestMove = 0.0, worstRatio = 0.0;
        for (int i = 0; i < gfilumEdges.Length; i++)
        {
            var edge = TimeSystem.Time.CreateTdb(gfilumEdges[i]);
            double geodetic = site.IlluminationIncidence(edge, sun, Aberration.None);
            double rate = (site.IlluminationIncidence(edge.AddSeconds(1.0), sun, Aberration.None) - site.IlluminationIncidence(edge.AddSeconds(-1.0), sun, Aberration.None)) / 2.0;
            double ofTheTilt = sun.GetEphemeris(edge, site, earth.Frame, Aberration.None).Position.Angle(tilted);
            worstTilt = System.Math.Max(worstTilt, System.Math.Abs(ofTheTilt - threshold) / System.Math.Abs(rate));
            double predicted = gfilumEdges[i] + (threshold - geodetic) / rate;
            double residual = System.Math.Abs(managedEdges[i] - predicted);
            double move = System.Math.Abs(managedEdges[i] - gfilumEdges[i]);
            worstMove = System.Math.Max(worstMove, residual - (ManagedThreshold + SecondOrder * move));
            worstRatio = System.Math.Max(worstRatio, move > 0.0 ? residual / move : 0.0);
            largestMove = System.Math.Max(largestMove, move);
        }

        _output.WriteLine($"MEASURE {label}: tilt {(psi - point.Latitude) * IO.Astrodynamics.Constants.Rad2Deg * 3600.0:F5}\", gfilum's edges off the closed tilt {worstTilt:E3} s, moved edges off the prediction {worstRatio:E3} of the move, largest move {largestMove:E3} s");
        Assert.True(worstTilt <= NativeThreshold, $"{label}: {worstTilt:E3} s");
        Assert.True(worstMove <= 0.0, $"{label}: {worstMove:E3} s beyond the bound");
    }

    [Theory]
    [InlineData(true, 0.0)]
    [InlineData(true, 6.0)]
    [InlineData(false, 0.0)]
    [InlineData(false, 6.0)]
    public void DayWindows_TheElevationWindowsOfTheSun(bool fromKernels, double twilightDeg)
    {
        // FindDayWindows (incidence < 90 deg + twilight, LT+S) and the Sun above −twilight in elevation (FindHorizontalWindows,
        // the declination in the site frame) are one condition for a site from coordinates, whose frame's zenith is the
        // geodetic normal; for DSS-13 of the kernels the elevation is that of DSS-13_TOPO, whose zenith is 7.8e-8 rad from
        // the normal at its coordinates at J2000 (#690). Before #654 DSS-13's day windows were gfilum's, 4.1e-3 to 4.8e-3 s
        // from those of its coordinates
        var site = fromKernels ? Dss13 : new Site(94, "DSS13DAY", Earth, Dss13.Planetodetic.ToDatum(IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(Earth)));
        double twilight = twilightDeg * IO.Astrodynamics.Constants.Deg2Rad;
        var days = Edges(site.FindDayWindows(SearchWindow, twilight));
        var elevation = Edges(site.FindHorizontalWindows(SearchWindow, Stars.SunBody, HorizontalCoordinate.Elevation, RelationalOperator.GreaterThan, -twilight,
            new WindowSearchOptions { Step = Step, Aberration = Aberration.LtS }));
        double worst = Worst($"day windows and elevation, {(fromKernels ? "kernel site" : "site from coordinates")}, twilight {twilightDeg} deg", elevation, days);
        Assert.True(worst <= (fromKernels ? KernelFrameZenithThreshold : ManagedThreshold), $"{worst:E3} s");
    }

    // Twice the worst value, rounded up (1.197e-3 s at twilight 0, 1.169e-3 s at 6 deg, Linux x64): the 7.8e-8 rad between the
    // zenith of DSS-13_TOPO and the geodetic normal at DSS-13's coordinates at J2000, over the rate of the Sun's elevation at
    // DSS-13. gfilum's day windows, before #654, were 5.2 to 6.0 ms from the elevation windows
    private const double KernelFrameZenithThreshold = 2.4e-3;

    [Fact]
    public void LaunchWindowsByDay_TheElevationOfTheSunAtBothSites()
    {
        // Launch keeps the launch windows of the day at both sites (FindDayWindows): those that the windows of the Sun above
        // the civil twilight in elevation at both sites hold, DSS-13 of the kernels the recovery site
        var dss13 = Dss13;
        var earth = Earth;
        var launchSite = new LaunchSite(93, "DSS13LAUNCH", earth, dss13.Planetodetic, new AzimuthRange(0.0, IO.Astrodynamics.Constants.TwoPi));
        var target = new KeplerianElements(6.8e6, 0.0, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 1.0, 0.0, 0.0, earth, SearchWindow.StartDate, Frames.Frame.ICRF);
        var all = new Launch(launchSite, dss13, target, IO.Astrodynamics.Constants.CivilTwilight, null).FindLaunchWindows(SearchWindow).ToArray();
        IReadOnlyList<Window> Above(Site site) => site.FindHorizontalWindows(SearchWindow, Stars.SunBody, HorizontalCoordinate.Elevation, RelationalOperator.GreaterThan,
            -IO.Astrodynamics.Constants.CivilTwilight, new WindowSearchOptions { Step = Step, Aberration = Aberration.LtS });
        var launchDays = Above(launchSite);
        var recoveryDays = Above(dss13);
        var expected = all.Where(w => launchDays.Any(d => d.Intersects(w.Window)) && recoveryDays.Any(d => d.Intersects(w.Window))).Select(w => w.Window).ToArray();
        var actual = new Launch(launchSite, dss13, target, IO.Astrodynamics.Constants.CivilTwilight, true).FindLaunchWindows(SearchWindow).Select(w => w.Window).ToArray();
        _output.WriteLine($"MEASURE launch by day: {actual.Length} of {all.Length} windows");
        Assert.NotEmpty(actual);
        Assert.True(actual.Length < all.Length);
        LabelAssert.Equal(expected, actual);
    }
}
