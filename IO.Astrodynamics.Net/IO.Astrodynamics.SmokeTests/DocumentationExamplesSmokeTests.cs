using System;
using System.IO;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.SmokeTests;

/// <summary>
/// The two examples that #483 corrected, the example of docs/reference/sites.md and the ground station tracking of
/// docs/tutorials/tle-and-omm.md (the Site and TLE tracking examples of DEVELOPER_GUIDE.md before lot L9 of #668), against
/// the packed package. Keep both in step with their pages: a change to one is a change to the other.
/// </summary>
[Collection(KernelCollection.Name)]
public class DocumentationExamplesSmokeTests
{
    private static readonly DirectoryInfo SolarSystemKernelPath = new("Data/SolarSystem");
    private readonly ITestOutputHelper _output;

    public DocumentationExamplesSmokeTests(ITestOutputHelper output)
    {
        _output = output;
        SpiceApi.Instance.LoadKernels(SolarSystemKernelPath);
    }

    /// <summary>
    /// The Moon from the custom site at 2024-01-01T12:00 TDB, LT: 399039485.68693942 m by CSPICE spkcpo (the site's
    /// ITRF93 position on WGS84, the Earth's default datum since #995, the kernels of
    /// IO.Astrodynamics.Tests/Data/SolarSystem; #483, #1028). Linux x64, 2026-12-18: 1.1e-6 m off; the bound is that of
    /// the reference of #483, printed to 1e-6 km. Its window, the site within 400000 km of the Moon with LT:
    /// 757374144.99546504 to 757390843.03004777 s TDB from J2000 by CSPICE spkcpt_c, 60 s samples and a bisection to
    /// adjacent doubles (tools/light_time_reference/site_example_wgs84_ref.c, the "guide_window_lt" of light_time_ref.c
    /// on WGS84; #489: before 11.0.0 about 340 s wider at each end). Before #995 the site was on the pck00011 ellipsoid,
    /// 0.36 m further from the Moon, and its window 1.5e-3 s later at its start.
    /// </summary>
    [Fact]
    public void TheSiteExampleRuns()
    {
        var earth = PlanetsAndMoons.EarthBody;

        // Create site with explicit coordinates
        var mySite = new Site(100, "MySite", earth,
            new Planetodetic(
                longitude: -117.0 * Constants.Deg2Rad,
                latitude: 34.0 * Constants.Deg2Rad,
                altitude: 1000.0  // meters
            ));

        // Get horizontal coordinates to Moon
        var epoch = new Time(2024, 1, 1, 12, 0, 0, TimeScale.TDB);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        var horizontal = mySite.GetHorizontalCoordinates(epoch, moon, Aberration.LT);

        // Find visibility windows
        var windows = moon.FindDistanceWindows(
            new Window(new Time(2024, 1, 1, TimeScale.TDB), new Time(2024, 1, 2, TimeScale.TDB)),
            mySite, RelationalOperator.LessThan, 400000000,
            new WindowSearchOptions { Step = TimeSpan.FromMinutes(10), Aberration = Aberration.LT });

        _output.WriteLine($"Range {horizontal.Range:R} m, {horizontal.Range - 399039485.68693942:E3} m from spkcpo; {string.Join(", ", windows)}");
        Assert.Equal(399039485.68693942, horizontal.Range, RangeBound);
        var window = Assert.Single(windows);
        double start = (window.StartDate - Time.CreateTdb(757374144.99546504)).TotalSeconds;
        double end = (window.EndDate - Time.CreateTdb(757390843.03004777)).TotalSeconds;
        _output.WriteLine($"MEASURE window start {start:E3} s, end {end:E3} s from spkcpt_c");
        Assert.InRange(start, -WindowBound, WindowBound);
        Assert.InRange(end, -WindowBound, WindowBound);
    }

    /// <summary>
    /// The TLE example builds its spacecraft (maximum operating mass 450000 kg, #483) and searches its windows without an
    /// exception; its windows have no independent reference yet, so they are not checked.
    /// </summary>
    [Fact]
    public void TheTleTrackingExampleRuns()
    {
        var earth = PlanetsAndMoons.EarthBody;
        var issTle = new Tle(
            "ISS (ZARYA)",
            "1 25544U 98067A   24153.17509025  .00020162  00000+0  35104-3 0  9990",
            "2 25544  51.6393  34.6631 0005642 260.2910 238.1766 15.50732314456064"
        );

        // Create spacecraft from TLE
        var clock = new Clock("ISSClock", 65536);
        var iss = new Spacecraft(-25544, "ISS", 420000.0, issTle, 450000.0, clock);

        // Track from a ground station
        var goldstone = new Site(13, "DSS-13", earth);

        var trackStart = new Time(2024, 6, 3, TimeScale.TDB);
        var trackEnd = trackStart.AddDays(1);

        var visibilityWindows = iss.FindDistanceWindows(
            new Window(trackStart, trackEnd),
            goldstone,
            RelationalOperator.LessThan,
            2000000,  // Within 2000 km
            new WindowSearchOptions { Step = TimeSpan.FromMinutes(1), Aberration = Aberration.LT }
        );

        _output.WriteLine($"{string.Join(", ", visibilityWindows)}");
        Assert.NotEmpty(visibilityWindows);
    }

    private const double RangeBound = 1e-3;

    // Twice the worst of the library's test of the window (LightTimeCorrectionTests.GuideWindowBound): 1.0e-7 s, one tick,
    // on Linux x64, Windows x64 and macOS arm64 (CI run 44225490669); the smoke tests run in cd.yml alone, so this test's
    // own line is in no CI log of the test job
    private const double WindowBound = 2.0e-7;
}
