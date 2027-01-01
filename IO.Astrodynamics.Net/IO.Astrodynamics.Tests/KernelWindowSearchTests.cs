// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using IO.Astrodynamics.Exceptions;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests;

/// <summary>
/// The window searches the library hands to CSPICE, on objects of the kernels: the distance of a kernel spacecraft
/// (<c>gfdist_c</c>, #466), its coordinates (<c>gfposc_c</c>) and the illumination of a kernel site or of a point given
/// to <see cref="SpiceApi.FindWindowsOnIlluminationConstraint"/> (<c>gfilum_c</c>, #488), against the CSPICE windows of
/// <c>tools/geometry_reference/kernel_search_reference.py</c> (<c>kernel_search_reference.json</c>, converged to 1e-9 s;
/// the native searches run at CSPICE's default of 1e-6 s), and the managed search on the same geometry. The illumination
/// of a site of the kernels is the managed search since #654, against the incidence from the geodetic normal of
/// <c>tools/geometry_reference/site_illumination_reference.py</c> (<c>site_illumination_reference.json</c>, the keys
/// ending in "geodetic").
/// </summary>
public class KernelWindowSearchTests : IClassFixture<KernelWindowSearchKernels>
{
    // Twice the worst value over Linux x64, Windows x64 and macOS arm64 (4.768e-7 s on each, the distance of LRO from the
    // Moon and from the Earth-Moon barycenter; the planetographic searches 4.000e-7 s; CI run 43745883709, 2026-11-15),
    // rounded up at the second significant digit: the native searches at CSPICE's default tolerance of 1e-6 s against the
    // reference at 1e-9 s, and the 100 ns of a Time
    private const double NativeThreshold = 9.6e-7;

    // The managed search at 1 µs against the reference (GeometryReference.ThresholdCrossing)
    private const double ManagedThreshold = GeometryReference.ThresholdCrossing;

    // Twice the worst value over Linux x64, Windows x64 and macOS arm64 (3.576e-7 s, 3.576e-7 s and 3.576e-7 s, the elevation
    // at a 10 min step; CI run 43595586388, 2026-11-14), rounded up: the managed search at 1 µs on the LEO propagated by
    // RK7(8) at 1e-12 about a point-mass Earth, against the CSPICE windows of its two-body orbit (#678)
    private const double PropagatedThreshold = 7.2e-7;

    // Twice the worst value over Linux x64, Windows x64 and macOS arm64 (3.576e-7 s, 3.576e-7 s and 3.576e-7 s, the range of
    // the site built from DSS-13's coordinates at a 20 min step; CI run 43595586388, 2026-11-14), rounded up: the managed
    // search at 1 µs at steps much longer than its windows (the LEO from DSS-13 and from a site built from its coordinates,
    // the incidence of a point of DSS-13's coordinates), against CSPICE at 1e-9 s (#678)
    private const double ShortWindowThreshold = 7.2e-7;

    private static readonly Lazy<Dictionary<string, double[][]>> Reference = new(() =>
        JsonSerializer.Deserialize<Dictionary<string, double[][]>>(File.ReadAllText("Data/GeometryReference/kernel_search_reference.json"))
            .Concat(JsonSerializer.Deserialize<Dictionary<string, double[][]>>(File.ReadAllText("Data/GeometryReference/site_illumination_reference.json")))
            .ToDictionary(p => p.Key, p => p.Value));

    private static readonly Window DistanceWindow = new(TimeSystem.Time.CreateTdb(755870700.0), TimeSystem.Time.CreateTdb(755913900.0));
    private static readonly Window IlluminationWindow = new(TimeSystem.Time.CreateTdb(755870700.0), TimeSystem.Time.CreateTdb(755957100.0));
    private static readonly Window MoonIlluminationWindow = new(TimeSystem.Time.CreateTdb(755870700.0), TimeSystem.Time.CreateTdb(758462700.0));
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(60.0);
    private const double LroMoonDistance = 1815148.0;

    private readonly ITestOutputHelper _output;

    // Data/LRO, loaded once per process, and the orbiter SPK, loaded by the class fixture (#668, second round)
    public KernelWindowSearchTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureLro();
    }

    private static Spacecraft Lro => new(-85, "LRO", epoch: DistanceWindow.StartDate);
    private static Spacecraft Orbiter => new(-85901, "ORBITER", epoch: DistanceWindow.StartDate);
    private static CelestialBody Moon => new(PlanetsAndMoons.Moon);
    private static CelestialBody Earth => new(PlanetsAndMoons.Earth, gravitationalParameter: TestHelpers.EarthKernelGm);
    private static Site Dss13 => new(13, "DSS-13", Earth, IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(Earth));

    private void AssertWindows(string label, IEnumerable<Window> actual, double threshold, string path)
    {
        var expected = Reference.Value[label];
        var windows = actual.ToArray();
        Assert.Equal(expected.Length, windows.Length);
        double worst = 0.0;
        for (int i = 0; i < expected.Length; i++)
        {
            worst = System.Math.Max(worst, System.Math.Abs(windows[i].StartDate.ToTdb().TimeSpanFromJ2000().TotalSeconds - expected[i][0]));
            worst = System.Math.Max(worst, System.Math.Abs(windows[i].EndDate.ToTdb().TimeSpanFromJ2000().TotalSeconds - expected[i][1]));
        }

        _output.WriteLine($"MEASURE {label} ({path}): worst |library - CSPICE| {worst:E3} s");
        Assert.True(worst <= threshold, $"{label} ({path}): {worst:E3} s");
    }

    [Theory]
    [InlineData(RelationalOperator.GreaterThan, ">")]
    [InlineData(RelationalOperator.LessThan, "<")]
    [InlineData(RelationalOperator.Equal, "=")]
    public void Distance_SpacecraftAndBody_BothReceivers(RelationalOperator relation, string label)
    {
        // #466: 1 window, 0 and 0 before, gfdist at 1.815148 km
        string key = $"lro_moon_distance {label} 1815.148 km";
        AssertWindows(key, Moon.FindDistanceWindows(DistanceWindow, Lro, relation, LroMoonDistance, new WindowSearchOptions { Step = Step }), NativeThreshold,
            "spacecraft, body observer");
        AssertWindows(key, Lro.FindDistanceWindows(DistanceWindow, Moon, relation, LroMoonDistance, new WindowSearchOptions { Step = Step }), NativeThreshold,
            "body, spacecraft observer");
    }

    [Fact]
    public void Distance_SpacecraftAndBarycenter()
    {
        var emb = new Barycenter(3);
        AssertWindows("lro_emb_distance > 364500 km", emb.FindDistanceWindows(DistanceWindow, Lro, RelationalOperator.GreaterThan, 364500000.0, new WindowSearchOptions { Step = Step }), NativeThreshold, "spacecraft, barycenter observer");
        AssertWindows("lro_emb_distance > 364500 km", Lro.FindDistanceWindows(DistanceWindow, emb, RelationalOperator.GreaterThan, 364500000.0, new WindowSearchOptions { Step = Step }), NativeThreshold, "barycenter, spacecraft observer");
    }

    [Fact]
    public void Distance_TwoSpacecraft()
    {
        AssertWindows("lro_orbiter_distance < 3000 km", Orbiter.FindDistanceWindows(DistanceWindow, Lro, RelationalOperator.LessThan, 3000000.0, new WindowSearchOptions { Step = Step }), NativeThreshold, "LRO, orbiter observer");
        AssertWindows("lro_orbiter_distance < 3000 km", Lro.FindDistanceWindows(DistanceWindow, Orbiter, RelationalOperator.LessThan, 3000000.0, new WindowSearchOptions { Step = Step }), NativeThreshold, "orbiter, LRO observer");
    }

    [Fact]
    public void Distance_KernelSiteAndSpacecraft_BothBranches()
    {
        // The site's search goes to gfdist (#466: 1 window before, gfdist at 372 km); the spacecraft's, with a site
        // observer, is the managed search
        AssertWindows("lro_dss13_distance > 372000 km", Lro.FindDistanceWindows(DistanceWindow, Dss13, RelationalOperator.GreaterThan, 3.72e8, new WindowSearchOptions { Step = Step }), NativeThreshold, "kernel site, spacecraft observer");
        AssertWindows("lro_dss13_distance > 372000 km", Dss13.FindDistanceWindows(DistanceWindow, Lro, RelationalOperator.GreaterThan, 3.72e8, new WindowSearchOptions { Step = Step }), ManagedThreshold, "spacecraft, site observer, managed");
    }

    [Fact]
    public void Distance_SpiceApi_TakesMetres()
    {
        AssertWindows("lro_moon_distance > 1815.148 km", SpiceApi.Instance.FindWindowsOnDistanceConstraint(DistanceWindow, 301, -85, RelationalOperator.GreaterThan,
            LroMoonDistance, Aberration.None, Step), NativeThreshold, "SpiceApi");
    }

    [Fact]
    public void Coordinates_KernelSpacecraft_DistancesInKm()
    {
        // The coordinate branch converts its distances to km for gfposc, which takes them as they are: the same windows
        // as the distance search at the same threshold
        AssertWindows("lro_moon_z > 500 km", Moon.FindCoordinateWindows(DistanceWindow, Lro, Frames.Frame.ICRF, CoordinateSystem.Rectangular, Coordinate.Z, RelationalOperator.GreaterThan, 500000.0, new WindowSearchOptions { Step = Step }), NativeThreshold, "spacecraft Z");
        AssertWindows("lro_moon_range > 1815.148 km", Moon.FindCoordinateWindows(DistanceWindow, Lro, Frames.Frame.ICRF, CoordinateSystem.RaDec, Coordinate.Range, RelationalOperator.GreaterThan, LroMoonDistance, new WindowSearchOptions { Step = Step }), NativeThreshold, "spacecraft range");
        AssertWindows("lro_dss13_range > 372000 km", Lro.FindCoordinateWindows(DistanceWindow, Dss13, Frames.Frame.ICRF, CoordinateSystem.RaDec, Coordinate.Range, RelationalOperator.GreaterThan, 3.72e8, new WindowSearchOptions { Step = Step }), NativeThreshold, "kernel site range");
        Assert.Equal(Reference.Value["lro_moon_range > 1815.148 km"], Reference.Value["lro_moon_distance > 1815.148 km"]);
    }

    public static IEnumerable<object[]> KernelSiteIlluminations()
    {
        double halfPi = IO.Astrodynamics.Constants.HalfPi;
        double deg = IO.Astrodynamics.Constants.Deg2Rad;
        yield return ["dss13_sun_incidence > 90 deg NONE", RelationalOperator.GreaterThan, halfPi, Aberration.None];
        yield return ["dss13_sun_incidence < 90.8 deg LT+S", RelationalOperator.LessThan, halfPi + 0.8 * deg, Aberration.LtS];
        yield return ["dss13_sun_incidence < 96 deg LT+S", RelationalOperator.LessThan, halfPi + 6.0 * deg, Aberration.LtS];
        yield return ["dss13_sun_incidence > 60 deg CN+S", RelationalOperator.GreaterThan, 60.0 * deg, Aberration.CnS];
    }

    [Theory]
    [MemberData(nameof(KernelSiteIlluminations))]
    public void Illumination_KernelSite(string label, RelationalOperator relation, double angle, Aberration aberration)
    {
        // #654: the managed search, the incidence from the geodetic normal at its planetodetic coordinates, as a site from
        // coordinates; before, gfilum at the point of those coordinates, whose normal is surfnm's there, 4.8e-3 to 3.4e-2 s
        // off at 1070.85 m (#488 before it: the point 1070.85 km above DSS-13, 3.1 to 29.6 s off)
        AssertWindows(label + " geodetic", Dss13.FindIlluminationWindows(IlluminationWindow, IlluminationAngle.Incidence, relation, angle, TestHelpers.Sun, new WindowSearchOptions { Step = Step, Aberration = aberration }), ManagedThreshold, "kernel site");
    }

    [Theory]
    [InlineData(0.8, "dss13_sun_incidence < 90.8 deg LT+S")]
    [InlineData(6.0, "dss13_sun_incidence < 96 deg LT+S")]
    public void DayWindows_KernelSite(double twilight, string label)
    {
        AssertWindows(label + " geodetic", Dss13.FindDayWindows(IlluminationWindow, twilight * IO.Astrodynamics.Constants.Deg2Rad), ManagedThreshold, "FindDayWindows");
    }

    [Theory]
    [MemberData(nameof(KernelSiteIlluminations))]
    public void Illumination_SiteFromTheCoordinatesOfAKernelSite_SameReference(string label, RelationalOperator relation, double angle, Aberration aberration)
    {
        // #654: the site from the coordinates of the kernel site takes the same search, the same normal and so the same
        // windows; before, 4.8e-3 to 3.4e-2 s from the kernel site's, gfilum's (the normal of surfnm at a point above the
        // ellipsoid). The Sun is read from the kernel site's SPK (0.467 m from its coordinates at J2000 by 2024): 4e-12 rad
        var fromCoordinates = new Site(99, "DSS13GEO", Earth, Dss13.Planetodetic.ToDatum(IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(Earth)));
        AssertWindows(label + " geodetic", fromCoordinates.FindIlluminationWindows(IlluminationWindow, IlluminationAngle.Incidence, relation, angle, TestHelpers.Sun, new WindowSearchOptions { Step = Step, Aberration = aberration }), ManagedThreshold, "site from coordinates");
    }

    [Fact]
    public void CspiceSearches_SpiceCannotRun_ThrowSpiceError()
    {
        // The public searches that go to CSPICE throw SPICE's error where SPICE cannot search (#668, fourth round): before,
        // the native proxies dropped it and the searches returned no window. The reference is SPICE's error signal: a frame
        // name it does not know, a window past LRO's SPK (2023-349 to 2024-075), a window past de440s and the Earth's PCK.
        // The unknown name is a bad argument since R25 of #668 (review of L1), SPICE's error its inner exception
        var unknownFrame = Assert.Throws<ArgumentException>(() => Moon.FindCoordinateWindows(DistanceWindow, Lro, new Frames.Frame("NOT_A_FRAME_668"), CoordinateSystem.Rectangular, Coordinate.Z, RelationalOperator.GreaterThan, 500000.0, new WindowSearchOptions { Step = Step }).ToArray());
        Assert.Equal("frame", unknownFrame.ParamName);
        Assert.Contains("NOT_A_FRAME_668", Assert.IsType<SpiceException>(unknownFrame.InnerException).Message);

        var pastTheSpk = new Window(new TimeSystem.Time(2024, 6, 1, TimeScale.TDB), new TimeSystem.Time(2024, 6, 2, TimeScale.TDB));
        var noState = Assert.Throws<SpiceException>(() => Moon.FindDistanceWindows(pastTheSpk, Lro, RelationalOperator.GreaterThan, LroMoonDistance, new WindowSearchOptions { Step = Step }).ToArray());
        Assert.Contains("Insufficient ephemeris data", noState.Message);
        Assert.Contains("-85", noState.Message);

        // The occultation search of a kernel spacecraft observer, a kernel target and a kernel front body goes to gfoclt_c,
        // and so does its complement (OccultationType.None); that of a kernel site observing a kernel spacecraft is the
        // library's since lot L6 (choice 4 and IC-10 of #668; gfoclt_c before), whose read of the spacecraft throws SPICE's
        // error too
        foreach (var occultation in new[] { OccultationType.Any, OccultationType.None })
        {
            var noObserver = Assert.Throws<SpiceException>(() => Lro.FindOccultationWindows(pastTheSpk, TestHelpers.Sun, Moon, new OccultationSearchOptions { Step = Step, TargetShape = ShapeType.Ellipsoid, FrontShape = ShapeType.Ellipsoid, OccultationType = occultation }).ToArray());
            Assert.Contains("Insufficient ephemeris data", noObserver.Message);
            Assert.Contains("-85", noObserver.Message);
            var noTarget = Assert.Throws<SpiceException>(() => Dss13.FindOccultationWindows(pastTheSpk, Lro, Moon, new OccultationSearchOptions { Step = Step, TargetShape = ShapeType.Point, FrontShape = ShapeType.Ellipsoid, OccultationType = occultation }).ToArray());
            Assert.Contains("Insufficient ephemeris data", noTarget.Message);
            Assert.Contains("-85", noTarget.Message);
        }

        var past = new Window(new TimeSystem.Time(2160, 3, 1, TimeScale.TDB), new TimeSystem.Time(2160, 3, 2, TimeScale.TDB));
        var noPck = Assert.Throws<SpiceException>(() => Dss13.FindIlluminationWindows(past, IlluminationAngle.Incidence, RelationalOperator.GreaterThan, IO.Astrodynamics.Constants.HalfPi, TestHelpers.Sun, new WindowSearchOptions { Step = Step }).ToArray());
        Assert.Contains("2160", noPck.Message);
        Assert.Throws<SpiceException>(() => Dss13.FindDayWindows(past, 0.8 * IO.Astrodynamics.Constants.Deg2Rad).ToArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LaunchWindows_KernelRecoverySite(bool byDay)
    {
        // #488 through Launch: the day windows of a recovery site from the kernels (FindDayWindows, civil twilight) are
        // those of the geodetic normal (#654; gfilum's before); each launch window of the day, or of the night, is the one of every window (launchByDay null) that the
        // day windows of both sites hold, or that neither holds; the launch site from the coordinates of DSS-13
        var dss13 = Dss13;
        var launchSite = new LaunchSite(98, "DSS13LAUNCH", Earth, dss13.Planetodetic, new AzimuthRange(0.0, IO.Astrodynamics.Constants.TwoPi));
        var target = new KeplerianElements(6.8e6, 0.0, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 1.0, 0.0, 0.0, Earth, IlluminationWindow.StartDate,
            Frames.Frame.ICRF);
        var all = new Maneuver.Launch(launchSite, dss13, target, IO.Astrodynamics.Constants.CivilTwilight, null).FindLaunchWindows(IlluminationWindow).ToArray();
        var recoveryDays = Reference.Value["dss13_sun_incidence < 96 deg LT+S geodetic"]
            .Select(w => new Window(TimeSystem.Time.CreateTdb(w[0]), TimeSystem.Time.CreateTdb(w[1]))).ToArray();
        var launchDays = launchSite.FindDayWindows(IlluminationWindow, IO.Astrodynamics.Constants.CivilTwilight).ToArray();
        var expected = all.Where(w =>
        {
            bool launchDay = launchDays.Any(d => d.Intersects(w.Window));
            bool recoveryDay = recoveryDays.Any(d => d.Intersects(w.Window));
            return byDay ? launchDay && recoveryDay : !(launchDay || recoveryDay);
        }).Select(w => w.Window).ToArray();

        var actual = new Maneuver.Launch(launchSite, dss13, target, IO.Astrodynamics.Constants.CivilTwilight, byDay).FindLaunchWindows(IlluminationWindow)
            .Select(w => w.Window).ToArray();
        _output.WriteLine($"MEASURE launch by day {byDay}: {actual.Length} of {all.Length} windows");
        Assert.NotEmpty(actual);
        LabelAssert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("point_sun_incidence dss13 0 m > 90 deg NONE", double.NaN, 0.0)]
    [InlineData("point_sun_incidence dss13 1071 m > 90 deg NONE", double.NaN, 1071.0)]
    [InlineData("point_sun_incidence dss13 5000 m > 90 deg NONE", double.NaN, 5000.0)]
    [InlineData("point_sun_incidence lat 0 1071 m > 90 deg NONE", 0.0, 1071.0)]
    [InlineData("point_sun_incidence lat 60 1071 m > 90 deg NONE", 60.0, 1071.0)]
    public void Illumination_SpiceApi_AltitudeInMetres(string label, double latitudeDeg, double altitude)
    {
        // #488: 1071 m read as 1071 km, 4.4 s off at the latitude of DSS-13
        var dss13 = Dss13.Planetodetic.ToDatum(IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(Earth));
        double latitude = double.IsNaN(latitudeDeg) ? dss13.Latitude : latitudeDeg * IO.Astrodynamics.Constants.Deg2Rad;
        var earth = Earth;
        AssertWindows(label, SpiceApi.Instance.FindWindowsOnIlluminationConstraint(IlluminationWindow, 399013, 399, earth.Frame,
            new Planetodetic(dss13.Longitude, latitude, altitude, IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(IO.Astrodynamics.SolarSystemObjects.PlanetsAndMoons.EarthBody)), IlluminationAngle.Incidence, RelationalOperator.GreaterThan, IO.Astrodynamics.Constants.HalfPi, 0.0,
            Aberration.None, Step, 10), NativeThreshold, "SpiceApi");
    }

    // #678: a two-body LEO over 2024-03-01 TDB (a = 6800 km, e = 1e-4, i = 51.6 deg, the Earth's GM of the kernels), the
    // CSPICE windows of the same orbit written as kernel_search_leo.bsp (-67801), each state at the TT seconds from the epoch
    private static readonly FileInfo LeoSpkPath = new("Data/GeometryReference/kernel_search_leo.bsp");
    private static readonly Window LeoWindow = new(TimeSystem.Time.CreateTdb(762523200.0), TimeSystem.Time.CreateTdb(762609600.0));
    // The elevation in DSS-13_TOPO, the frame of the kernels of DSS-13, which the managed searches of the kernel site take
    // (#690): before, the frame the library built from the planetodetic coordinates of DSS-13 at J2000 on pck00011,
    // 7.6e-8 rad away in longitude, 1.07e-5 s on these crossings, compared with a reference of its own
    private const string LeoElevation = "leo_dss13_elevation > 30 deg";
    private const string LeoRange = "leo_dss13_distance < 1000 km";
    private static readonly double ThirtyDegrees = 30.0 * IO.Astrodynamics.Constants.Deg2Rad;

    private static KeplerianElements LeoOrbit => new(6800000.0, 1.0e-4, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.0, 0.0, 0.0, Earth, LeoWindow.StartDate,
        Frames.Frame.ICRF);

    private static Spacecraft ManagedLeo => new(-678, "LEO678", 100.0, LeoOrbit, 10000.0, new Clock("LEO678CLK", 65536));

    private void AssertShortPasses(Spacecraft leo, TimeSpan step, string path, double threshold)
    {
        var dss13 = Dss13;
        AssertWindows(LeoElevation, dss13.FindCoordinateWindows(LeoWindow, leo, dss13.Frame, CoordinateSystem.RaDec, Coordinate.Declination, RelationalOperator.GreaterThan, ThirtyDegrees, new WindowSearchOptions { Step = step }), threshold, path);
        AssertWindows(LeoRange, dss13.FindDistanceWindows(LeoWindow, leo, RelationalOperator.LessThan, 1.0e6, new WindowSearchOptions { Step = step }), threshold, path);
    }

    [Theory]
    [InlineData(5.0)]
    [InlineData(10.0)]
    [InlineData(20.0)]
    public void ShortPasses_ManagedAgainstGfposcAndGfdist(double stepMinutes)
    {
        // #678: 1, 0 and 0 of the 2 passes of about 3 min above 30 deg, 2, 0 and 0 of the 3 windows below 1000 km
        AssertShortPasses(ManagedLeo, TimeSpan.FromMinutes(stepMinutes), $"two-body, managed, step {stepMinutes} min", ShortWindowThreshold);
    }

    [Theory]
    [InlineData(5.0)]
    [InlineData(10.0)]
    [InlineData(20.0)]
    public void ShortPasses_SiteFromCoordinates_AgainstGfposcAndGfdist(double stepMinutes)
    {
        // #678: the searches of a site built from DSS-13's planetodetic coordinates, the site seen from the LEO in its
        // topocentric frame (declination below -30 deg) and its range, against gfposc and gfdist on the fixed point of these
        // coordinates (a site from coordinates keeps its J2000 position, 9.2e-5 s from the kernel station's crossings)
        var site = new Site(98, "DSS13COORDINATES", Earth, Dss13.Planetodetic.ToDatum(IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(Earth)));
        var step = TimeSpan.FromMinutes(stepMinutes);
        string path = $"site from coordinates, managed, step {stepMinutes} min";
        AssertWindows("dss13_coordinates_from_leo_declination < -30 deg", ManagedLeo.FindCoordinateWindows(LeoWindow, site, site.Frame, CoordinateSystem.RaDec, Coordinate.Declination, RelationalOperator.LessThan, -ThirtyDegrees, new WindowSearchOptions { Step = step }), ShortWindowThreshold, path);
        AssertWindows("dss13_coordinates_leo_distance < 1000 km", ManagedLeo.FindDistanceWindows(LeoWindow, site, RelationalOperator.LessThan, 1.0e6, new WindowSearchOptions { Step = step }), ShortWindowThreshold, path);
    }

    [Theory]
    [InlineData(5.0)]
    [InlineData(10.0)]
    [InlineData(20.0)]
    public void ShortPasses_CspiceAtTheSameSteps(double stepMinutes)
    {
        // The same windows from CSPICE at these steps (gfposc on DSS-13 seen from the LEO, below -30 deg, and gfdist): its
        // searches find the extremes of the quantity before its crossings
        SpiceApi.Instance.LoadKernels(LeoSpkPath);
        try
        {
            var leo = new Spacecraft(-67801, "LEO678SPK", epoch: LeoWindow.StartDate);
            var dss13 = Dss13;
            var step = TimeSpan.FromMinutes(stepMinutes);
            AssertWindows(LeoElevation, leo.FindCoordinateWindows(LeoWindow, dss13, dss13.Frame, CoordinateSystem.RaDec, Coordinate.Declination, RelationalOperator.LessThan, -ThirtyDegrees, new WindowSearchOptions { Step = step }), NativeThreshold, $"kernel site, gfposc, step {stepMinutes} min");
            AssertWindows(LeoRange, leo.FindDistanceWindows(LeoWindow, dss13, RelationalOperator.LessThan, 1.0e6, new WindowSearchOptions { Step = step }),
                NativeThreshold, $"kernel site, gfdist, step {stepMinutes} min");
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(LeoSpkPath);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShortPasses_PropagatedSpacecraft(bool rk78)
    {
        // #678: no pass and no range window at a 10 min step. The LEO propagated about a point-mass Earth over exactly the
        // search window (no state read past it, #527); RK7(8) at 1e-12 within its integration error, Velocity-Verlet the count
        var leo = ManagedLeo;
        IntegratorOptions integrator = rk78 ? new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 } : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) };
        leo.Propagate(LeoWindow, new PropagationOptions { Integrator = integrator, ThirdBodies = [Earth], CovariancePropagation = CovariancePropagationOptions.None });
        var step = TimeSpan.FromMinutes(10.0);
        if (rk78)
        {
            AssertShortPasses(leo, step, "RK7(8), managed, step 10 min", PropagatedThreshold);
            return;
        }

        var dss13 = Dss13;
        var passes = dss13.FindCoordinateWindows(LeoWindow, leo, dss13.Frame, CoordinateSystem.RaDec, Coordinate.Declination, RelationalOperator.GreaterThan, ThirtyDegrees, new WindowSearchOptions { Step = step }).ToArray();
        var ranges = dss13.FindDistanceWindows(LeoWindow, leo, RelationalOperator.LessThan, 1.0e6, new WindowSearchOptions { Step = step }).ToArray();
        _output.WriteLine($"MEASURE Velocity-Verlet: {passes.Length} passes, {ranges.Length} range windows");
        Assert.Equal(Reference.Value[LeoElevation].Length, passes.Length);
        Assert.Equal(Reference.Value[LeoRange].Length, ranges.Length);
    }

    [Theory]
    [InlineData(5.5)]
    [InlineData(6.0)]
    public void Illumination_SiteFromCoordinates_ShortWindowsAtACoarseStep(double stepHours)
    {
        // #678: 1 and 0 of the 3 windows. A site at the longitude and latitude of DSS-13 on the ellipsoid, where the geodetic
        // normal is gfilum's (#654); the Sun's incidence below 58.83 deg, its minimum over the 3 days plus 0.3 deg
        var site = new Site(97, "DSS13GROUND", Earth, new Planetodetic(Dss13.Planetodetic.ToDatum(IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(Earth)).Longitude, Dss13.Planetodetic.ToDatum(IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(Earth)).Latitude, 0.0, IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(IO.Astrodynamics.SolarSystemObjects.PlanetsAndMoons.EarthBody)));
        var window = new Window(IlluminationWindow.StartDate, IlluminationWindow.StartDate.AddSeconds(3.0 * 86400.0));
        AssertWindows("point_sun_incidence dss13 0 m < 58.83 deg NONE 3 days", site.FindIlluminationWindows(window, IlluminationAngle.Incidence, RelationalOperator.LessThan, 58.83 * IO.Astrodynamics.Constants.Deg2Rad, TestHelpers.Sun, new WindowSearchOptions { Step = TimeSpan.FromHours(stepHours) }),
            ShortWindowThreshold, $"site from coordinates, managed, step {stepHours} h");
    }

    [Fact]
    public void Illumination_SpiceApi_Moon()
    {
        var moon = Moon;
        Assert.Equal("MOON_ME", moon.Frame.Name);
        AssertWindows("moon_point_sun_incidence 1071 m > 90 deg NONE", SpiceApi.Instance.FindWindowsOnIlluminationConstraint(MoonIlluminationWindow, 399, 301,
            moon.Frame, new Planetodetic(0.5, 0.3, 1071.0), IlluminationAngle.Incidence, RelationalOperator.GreaterThan, IO.Astrodynamics.Constants.HalfPi, 0.0,
            Aberration.None, TimeSpan.FromHours(1.0), 10), NativeThreshold, "SpiceApi Moon");
    }

    /// <summary>
    /// #682 (guard): the spellings of ELLIPSOID that <c>gfilum_c</c> accepts ("Neither case nor whitespaces are significant
    /// in `method'", Detailed_Input <c>method</c>; measured on N0067 for these) give the windows of the default method on
    /// <see cref="SpiceApi.FindWindowsOnIlluminationConstraint"/>, to the tick, within <see cref="NativeThreshold"/> of the
    /// reference (the site's search takes no method, and is the library's since #654).
    /// </summary>
    [Fact]
    public void Illumination_MethodCaseAndBlanks_SameWindows()
    {
        const string label = "dss13_sun_incidence < 90.8 deg LT+S";
        double angle = IO.Astrodynamics.Constants.HalfPi + 0.8 * IO.Astrodynamics.Constants.Deg2Rad;
        var dss13 = Dss13;
        var earth = Earth;
        IReadOnlyList<Window> Search(string method) => SpiceApi.Instance.FindWindowsOnIlluminationConstraint(IlluminationWindow, dss13.NaifId, earth.NaifId,
            earth.Frame, dss13.Planetodetic, IlluminationAngle.Incidence, RelationalOperator.LessThan, angle, 0.0, Aberration.LtS, Step, 10, method);
        var expected = Search("ELLIPSOID");
        foreach (var method in new[] { "ellipsoid", " Ellipsoid ", "eLLipsoid  " })
        {
            LabelAssert.Equal(expected, Search(method));
        }

        AssertWindows(label, expected, NativeThreshold, "SpiceApi, method ELLIPSOID");
    }

    [Theory]
    [MemberData(nameof(KernelSiteIlluminations))]
    public void Illumination_SpiceApi_ThePointOfAKernelSite(string label, RelationalOperator relation, double angle, Aberration aberration)
    {
        // gfilum_c at the point of the kernel site, its normal surfnm's there (#654), which the site searched before #654,
        // with each correction: the references of #488, observer the kernel site
        var dss13 = Dss13;
        var earth = Earth;
        AssertWindows(label, SpiceApi.Instance.FindWindowsOnIlluminationConstraint(IlluminationWindow, dss13.NaifId, earth.NaifId, earth.Frame, dss13.Planetodetic,
            IlluminationAngle.Incidence, relation, angle, 0.0, aberration, Step, 10), NativeThreshold, "SpiceApi, point of the kernel site");
    }

    // The planetographic longitude east of the prime meridian of the body-fixed frame of the observer's body, in (−π, π]:
    // the angle between a window's edge and the 0/2π cut of the planetographic longitude, whatever its sense
    private static double EastLongitude(ILocalizable target, CelestialBody observer, TimeSystem.Time epoch)
    {
        var position = target.GetEphemeris(epoch, observer, observer.Frame, Aberration.None).Position;
        return System.Math.Atan2(position.Y, position.X);
    }

    /// <summary>
    /// The managed windows against those of <c>gfposc_c</c> PLANETOGRAPHIC: the same count; an edge on the threshold within
    /// <see cref="NativeThreshold"/>; for a longitude (<paramref name="cutAngle"/> given), an edge at the 0/2π cut (where it
    /// jumps) within <paramref name="cutAngle"/> of the cut, as an angle, on both, and as a time within the time that angle gives at the rate of the longitude (#682,
    /// the Sun from Mercury moves 7e-8 rad/s).
    /// </summary>
    private void AssertPlanetographic(string label, Window[] managed, Window[] gfposc, Window window, ILocalizable target, CelestialBody observer, double? cutAngle)
    {
        Assert.NotEmpty(gfposc);
        Assert.Equal(gfposc.Length, managed.Length);
        double worstThreshold = 0.0, worstCut = 0.0, worstGfposcCut = 0.0;
        for (int i = 0; i < gfposc.Length; i++)
        {
            foreach (var (m, g) in new[] { (managed[i].StartDate, gfposc[i].StartDate), (managed[i].EndDate, gfposc[i].EndDate) })
            {
                double dt = System.Math.Abs((m - g).TotalSeconds);
                double east = EastLongitude(target, observer, g);
                if (cutAngle.HasValue && g > window.StartDate && g < window.EndDate && System.Math.Abs(east) < 1e-3)
                {
                    // At the cut
                    double managedAngle = System.Math.Abs(EastLongitude(target, observer, m));
                    double rate = System.Math.Abs(EastLongitude(target, observer, g.AddSeconds(1.0)) - EastLongitude(target, observer, g.AddSeconds(-1.0))) / 2.0;
                    worstCut = System.Math.Max(worstCut, managedAngle);
                    worstGfposcCut = System.Math.Max(worstGfposcCut, System.Math.Abs(east));
                    Assert.True(managedAngle <= cutAngle, $"{label}: the managed edge {m} is {managedAngle:E3} rad from the cut");
                    Assert.True(System.Math.Abs(east) <= cutAngle, $"{label}: the gfposc edge {g} is {System.Math.Abs(east):E3} rad from the cut");
                    Assert.True(dt <= (managedAngle + System.Math.Abs(east)) / rate + NativeThreshold, $"{label}: {dt:E3} s at the cut, rate {rate:E3} rad/s");
                }
                else
                {
                    worstThreshold = System.Math.Max(worstThreshold, dt);
                }
            }
        }

        _output.WriteLine($"MEASURE #682 planetographic {label}: {gfposc.Length} windows, worst |managed - gfposc| {worstThreshold:E3} s on the threshold, worst managed edge {worstCut:E3} rad from the cut, worst gfposc edge {worstGfposcCut:E3} rad from the cut");
        Assert.True(worstThreshold <= NativeThreshold, $"{label}: {worstThreshold:E3} s");
    }

    // #682. Twice the larger of the two edges it bounds, rounded up. The managed edge: 6.557e-11 rad on each of Linux,
    // Windows and macOS arm64 (CI run 43591652055, 2026-11-14; the Moon from the Earth above 4 rad), the 1 µs of the
    // searches and the 100 ns of a Time at the rate of the longitude, 7.3e-5 rad/s for the Moon in ITRF93. The gfposc
    // edge: 1.799e-11 rad on each of Linux, Windows and macOS arm64 (CI run 43604617106, 2026-11-14; the Moon from the
    // Earth above 4 rad)
    private const double CutAngle = 1.4e-10;

    private static readonly Window MoonPlanetographicWindow = new(new TimeSystem.Time(2024, 3, 1, TimeScale.TDB), new TimeSystem.Time(2024, 3, 11, TimeScale.TDB));

    /// <summary>
    /// #682: the managed <see cref="CoordinateSystem.Planetographic"/> longitude is CSPICE's (<c>gfposc_c</c> Detailed_Input
    /// <c>coord</c>: PLANETOGRAPHIC LONGITUDE in [0, 2π), the sense of <c>recpgr_c</c>), the Moon from the Earth in ITRF93,
    /// a frame centred on the observer's body; before, it was the planetocentric (−π, π] (10 windows against 11 above 1 rad,
    /// 0 against 10 above 4 rad).
    /// </summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(4.0)]
    public void PlanetographicLongitude_ManagedEqualsGfposc(double longitude)
    {
        var earth = Earth;
        var moon = Moon;
        var step = TimeSpan.FromHours(1.0);
        var managed = earth.FindCoordinateWindows(MoonPlanetographicWindow, moon, earth.Frame, CoordinateSystem.Planetographic, Coordinate.Longitude, RelationalOperator.GreaterThan, longitude, new WindowSearchOptions { Step = step }).ToArray();
        var gfposc = SpiceApi.Instance.FindWindowsOnCoordinateConstraint(MoonPlanetographicWindow, 399, 301, earth.Frame, CoordinateSystem.Planetographic,
            Coordinate.Longitude, RelationalOperator.GreaterThan, longitude, 0.0, Aberration.None, step).ToArray();
        AssertPlanetographic($"Moon from the Earth, longitude > {longitude} rad", managed, gfposc, MoonPlanetographicWindow, moon, earth, CutAngle);
    }

    public static IEnumerable<object[]> PositiveWestAndRetrograde()
    {
        // Mercury, prograde: positive west; Venus, retrograde: positive east (recpgr_c Particulars)
        yield return [199, 10, 2024, 1, TimeSpan.FromDays(1.0), 3.0];
        yield return [199, 399, 2024, 1, TimeSpan.FromDays(1.0), 3.0];
        yield return [199, 399, 2024, 1, TimeSpan.FromHours(6.0), 0.5];
        yield return [299, 399, 2024, 2, TimeSpan.FromDays(2.0), 3.0];
    }

    /// <summary>
    /// #682: the sense of the planetographic longitude (<c>recpgr_c</c> Particulars: positive west for a prograde body,
    /// positive east for a retrograde one, the Earth, the Moon and the Sun east), the Earth and the Sun from Mercury, the Earth
    /// from Venus, in their IAU frames, against <c>gfposc_c</c>; and on the site's path, DSS-13 from Mercury.
    /// </summary>
    [Theory]
    [MemberData(nameof(PositiveWestAndRetrograde))]
    public void PlanetographicLongitude_PositiveWestAndRetrograde_ManagedEqualsGfposc(int observerId, int targetId, int year, int months, TimeSpan step, double longitude)
    {
        var observer = new CelestialBody(observerId);
        CelestialItem target = targetId == 10 ? TestHelpers.Sun : new CelestialBody(targetId);
        var start = new TimeSystem.Time(year, 1, 1, TimeScale.TDB);
        var window = new Window(start, months == 1 ? new TimeSystem.Time(year, 7, 1, TimeScale.TDB) : new TimeSystem.Time(year + 1, 1, 1, TimeScale.TDB));
        var managed = observer.FindCoordinateWindows(window, target, observer.Frame, CoordinateSystem.Planetographic, Coordinate.Longitude, RelationalOperator.GreaterThan, longitude, new WindowSearchOptions { Step = step }).ToArray();
        var gfposc = SpiceApi.Instance.FindWindowsOnCoordinateConstraint(window, observerId, targetId, observer.Frame, CoordinateSystem.Planetographic,
            Coordinate.Longitude, RelationalOperator.GreaterThan, longitude, 0.0, Aberration.None, step).ToArray();
        AssertPlanetographic($"{target.Name} from {observer.Name} in {observer.Frame.Name}, longitude > {longitude} rad, step {step}", managed, gfposc, window,
            target, observer, CutAngle);

        if (observerId == 199 && targetId == 399 && step == TimeSpan.FromDays(1.0))
        {
            var dss13 = Dss13;
            var site = observer.FindCoordinateWindows(window, dss13, observer.Frame, CoordinateSystem.Planetographic, Coordinate.Longitude, RelationalOperator.GreaterThan, longitude, new WindowSearchOptions { Step = step }).ToArray();
            var siteGfposc = SpiceApi.Instance.FindWindowsOnCoordinateConstraint(window, observerId, dss13.NaifId, observer.Frame, CoordinateSystem.Planetographic,
                Coordinate.Longitude, RelationalOperator.GreaterThan, longitude, 0.0, Aberration.None, step).ToArray();
            AssertPlanetographic($"DSS-13 from {observer.Name}, longitude > {longitude} rad", site, siteGfposc, window, dss13, observer, CutAngle);
        }
    }

    /// <summary>
    /// #682: the managed planetographic latitude and altitude are CSPICE's (<c>recpgr_c</c> Detailed_Output: the latitude of
    /// the normal to the spheroid, the altitude above it), the Moon from the Earth in ITRF93; before, the planetocentric
    /// latitude (edges 51.5 s and 47.5 s off) and no altitude (it threw). On the site's path, DSS-13 from the Moon in its
    /// body frame (a sphere: the latitude did not move there, the altitude threw).
    /// </summary>
    [Fact]
    public void PlanetographicLatitudeAndAltitude_ManagedEqualsGfposc()
    {
        var earth = Earth;
        var moon = Moon;
        var dss13 = Dss13;
        var step = TimeSpan.FromHours(1.0);
        var window = MoonPlanetographicWindow;
        foreach (var (coordinate, value) in new[] { (Coordinate.Latitude, -0.4), (Coordinate.Altitude, 3.9e8) })
        {
            double spiceValue = coordinate == Coordinate.Altitude ? value / 1000.0 : value;
            var managed = earth.FindCoordinateWindows(window, moon, earth.Frame, CoordinateSystem.Planetographic, coordinate, RelationalOperator.GreaterThan, value, new WindowSearchOptions { Step = step }).ToArray();
            var gfposc = SpiceApi.Instance.FindWindowsOnCoordinateConstraint(window, 399, 301, earth.Frame, CoordinateSystem.Planetographic, coordinate,
                RelationalOperator.GreaterThan, spiceValue, 0.0, Aberration.None, step).ToArray();
            AssertPlanetographic($"Moon from the Earth, {coordinate} > {value}", managed, gfposc, window, moon, earth, null);
        }

        // A month: the latitude of the Earth in the Moon's frame, its libration, has a period of 27.2 days
        var siteWindow = new Window(window.StartDate, window.StartDate.AddDays(30.0));
        foreach (var (coordinate, value) in new[] { (Coordinate.Latitude, 0.0), (Coordinate.Altitude, 3.9e8) })
        {
            double spiceValue = coordinate == Coordinate.Altitude ? value / 1000.0 : value;
            var managed = moon.FindCoordinateWindows(siteWindow, dss13, moon.Frame, CoordinateSystem.Planetographic, coordinate, RelationalOperator.GreaterThan, value, new WindowSearchOptions { Step = step }).ToArray();
            var gfposc = SpiceApi.Instance.FindWindowsOnCoordinateConstraint(siteWindow, 301, dss13.NaifId, moon.Frame, CoordinateSystem.Planetographic, coordinate,
                RelationalOperator.GreaterThan, spiceValue, 0.0, Aberration.None, step).ToArray();
            AssertPlanetographic($"DSS-13 from the Moon in {moon.Frame.Name}, {coordinate} > {value}", managed, gfposc, siteWindow, dss13, moon, null);
        }
    }

    /// <summary>
    /// #682: the frame of a site built from coordinates, read from LRO, a kernel spacecraft (this class loads its SPK): it
    /// reached <c>spkezr_c</c> by name (SPICE(UNKNOWNFRAME)) and is read in J2000 and rotated by the managed frame, with and
    /// without light time (with LT at the epoch of the site, the target and the frame's centre, #593), as from the Moon and
    /// the Sun in <see cref="Surface.SiteTests"/>.
    /// </summary>
    [Fact]
    public void CustomSite_FromLro_InItsOwnFrame_EqualsTheIcrfReadRotated()
    {
        var site = new Site(682, "F07CUSTOM", Earth, new Planetodetic(-117.0 * IO.Astrodynamics.Constants.Deg2Rad, 34.0 * IO.Astrodynamics.Constants.Deg2Rad, 1000.0, IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(IO.Astrodynamics.SolarSystemObjects.PlanetsAndMoons.EarthBody)));
        var lro = Lro;
        var start = new TimeSystem.Time(2024, 3, 1, TimeScale.TDB);
        foreach (var aberration in new[] { Aberration.None, Aberration.LT })
        {
            for (int k = 0; k < 3; k++)
            {
                var t = start.AddSeconds(7.0 * 3600.0 * k);
                var read = site.GetEphemeris(t, lro, site.Frame, aberration);
                var expected = aberration == Aberration.None
                    ? site.GetEphemeris(t, lro, Frames.Frame.ICRF, aberration).ToFrame(site.Frame).ToStateVector()
                    : Surface.SiteTests.RotatedAtTheTargetEpoch(e => site.GetEphemeris(e, lro, Frames.Frame.ICRF, aberration), t, site.Frame);
                Assert.Same(site.Frame, read.Frame);
                Assert.InRange((read.Position - expected.Position).Magnitude(), 0.0, 1e-6);
                Assert.InRange((read.Velocity - expected.Velocity).Magnitude(), 0.0, 1e-9);
            }
        }
    }

    // Third review of #690: the worst |library - gfposc| of the coordinate searches in the frame of a site that SPICE does
    // not know, 5.000e-7 s on each of Linux x64, Windows x64 and macOS arm64 (the site from the LEO; 3.000e-7 s the LEO
    // from the Earth; CI run 43745883709, 2026-11-15): the managed search at 1 µs against gfposc at its default tolerance
    // of 1e-6 s in the test's NAIF topocentric frame on the same coordinates, both within their convergence tolerance.
    // Twice it
    private const double ManagedFrameSearchThreshold = 1.0e-6;

    private void AssertSameWindows(string label, Window[] expected, Window[] actual, double threshold)
    {
        Assert.NotEmpty(expected);
        Assert.Equal(expected.Length, actual.Length);
        double worst = 0.0;
        for (int i = 0; i < expected.Length; i++)
        {
            worst = System.Math.Max(worst, System.Math.Abs((actual[i].StartDate.ToTdb() - expected[i].StartDate.ToTdb()).TotalSeconds));
            worst = System.Math.Max(worst, System.Math.Abs((actual[i].EndDate.ToTdb() - expected[i].EndDate.ToTdb()).TotalSeconds));
        }

        _output.WriteLine($"MEASURE {label}: {expected.Length} windows, worst |library - gfposc| {worst:E3} s");
        Assert.True(worst <= threshold, $"{label}: {worst:E3} s");
    }

    // The SPKs of a site from the kernels at DSS-13's coordinates, written by the library: over the LEO's window, and about
    // J2000 TDB, where a site from the kernels reads its planetodetic coordinates
    private static (FileInfo, FileInfo) KernelSiteSpks(int id, string name)
    {
        var site = new Site(id, name, Earth, Dss13.Planetodetic.ToDatum(IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(Earth)));
        var spk = IO.Astrodynamics.Tests.Body.FrameKernelFiles.NewFile($"site{id}", ".bsp");
        var spkAtJ2000 = IO.Astrodynamics.Tests.Body.FrameKernelFiles.NewFile($"site{id}_j2000", ".bsp");
        site.WriteEphemeris(new Window(LeoWindow.StartDate.AddHours(-1.0), LeoWindow.EndDate.AddHours(1.0)), spk);
        site.WriteEphemeris(new Window(TimeSystem.Time.J2000Tdb.AddHours(-1.0), TimeSystem.Time.J2000Tdb.AddHours(1.0)), spkAtJ2000);
        return (spk, spkAtJ2000);
    }

    /// <summary>
    /// A coordinate search in the frame of a site that SPICE does not know, with a kernel spacecraft taking part (third
    /// review of #690): the frame of a site from the kernels whose frame id no loaded kernel defines, and the frame of a
    /// site built from coordinates (#558, #682). CSPICE's <c>gfposc_c</c> got the site's own name, which SPICE does not
    /// know, and its proxy dropped the error, so the search returned no window, while a read in the frame is the
    /// library's. The search is the managed one in those frames, on the search of the LEO observing the site
    /// (<see cref="WindowSearches.FindCoordinateWindows"/>) and on that of the Earth observing the LEO, and <see cref="SpiceApi.FindWindowsOnCoordinateConstraint"/>,
    /// which can only hand the frame to CSPICE, throws. The reference is <c>gfposc_c</c> in a frame kernel written by the
    /// test in NAIF's topocentric convention on the site's <see cref="Site.Planetodetic"/>, under another id and name
    /// (1399890, RV890_TOPO).
    /// </summary>
    [Fact]
    public void CoordinateSearch_InTheFrameOfASiteSpiceDoesNotKnow_IsTheManagedSearch()
    {
        // Arrange: the SPK of site 790 at DSS-13's coordinates, no frame kernel of its id; the LEO of the kernels
        var earth = Earth;
        var (spk, spkAtJ2000) = KernelSiteSpks(790, "RV790");
        var reference = IO.Astrodynamics.Tests.Body.FrameKernelFiles.NewFile("site790_reference");
        SpiceApi.Instance.LoadKernels(spk);
        SpiceApi.Instance.LoadKernels(spkAtJ2000);
        SpiceApi.Instance.LoadKernels(LeoSpkPath);
        try
        {
            var site = new Site(790, "RV790", earth);
            Assert.True(site.IsSpiceBacked);
            Assert.False(SpiceApi.KernelDefinesFrame(site.Frame.Id!.Value));
            var coordinatesSite = new Site(791, "RV791", earth, site.Planetodetic);
            File.WriteAllText(reference.FullName, Surface.SiteTests.TopocentricFrameKernel(1399890, "RV890_TOPO", site.NaifId, site.Planetodetic));
            Assert.Empty(KernelShadowing.Find([spk, spkAtJ2000, reference], KernelShadowing.SolarSystem));
            SpiceApi.Instance.LoadKernels(reference);
            try
            {
                var leo = new Spacecraft(-67801, "LEO678SPK", epoch: LeoWindow.StartDate);
                var referenceFrame = new Frames.Frame("RV890_TOPO");
                var step = TimeSpan.FromMinutes(5.0);
                double sixtyDegrees = 60.0 * IO.Astrodynamics.Constants.Deg2Rad;

                // Act and assert: the site seen from the LEO, in the frame of the kernel site (the passes, and their complement)
                foreach (var (relation, value, label) in new[]
                         {
                             (RelationalOperator.LessThan, -ThirtyDegrees, "declination < -30 deg"), (RelationalOperator.GreaterThan, ThirtyDegrees, "declination > 30 deg")
                         })
                {
                    var expected = SpiceApi.Instance.FindWindowsOnCoordinateConstraint(LeoWindow, leo.NaifId, site.NaifId, referenceFrame, CoordinateSystem.RaDec,
                        Coordinate.Declination, relation, value, 0.0, Aberration.None, step).ToArray();
                    var actual = leo.FindCoordinateWindows(LeoWindow, site, site.Frame, CoordinateSystem.RaDec, Coordinate.Declination, relation, value, new WindowSearchOptions { Step = step }).ToArray();
                    AssertSameWindows($"kernel site without frame kernel seen from the LEO, {label}", expected, actual, ManagedFrameSearchThreshold);
                }

                // The LEO from the Earth, in the frame of the kernel site and of the site built from the same coordinates
                var fromEarth = SpiceApi.Instance.FindWindowsOnCoordinateConstraint(LeoWindow, earth.NaifId, leo.NaifId, referenceFrame, CoordinateSystem.RaDec,
                    Coordinate.Declination, RelationalOperator.GreaterThan, sixtyDegrees, 0.0, Aberration.None, step).ToArray();
                foreach (var (frame, label) in new[] { (site.Frame, "kernel site without frame kernel"), (coordinatesSite.Frame, "site from coordinates") })
                {
                    var actual = earth.FindCoordinateWindows(LeoWindow, leo, frame, CoordinateSystem.RaDec, Coordinate.Declination, RelationalOperator.GreaterThan, sixtyDegrees, new WindowSearchOptions { Step = step }).ToArray();
                    AssertSameWindows($"the LEO from the Earth in the frame of the {label}, declination > 60 deg", fromEarth, actual, ManagedFrameSearchThreshold);
                }

                // SpiceApi hands the frame to CSPICE: a frame SPICE does not know, or does not read as the library does, throws
                foreach (var frame in new Frames.Frame[] { site.Frame, coordinatesSite.Frame, Frames.Frame.TEME, new Frames.Frame("teme") })
                {
                    var exception = Assert.Throws<ArgumentException>(() => SpiceApi.Instance.FindWindowsOnCoordinateConstraint(LeoWindow, earth.NaifId, leo.NaifId,
                        frame, CoordinateSystem.RaDec, Coordinate.Declination, RelationalOperator.GreaterThan, sixtyDegrees, 0.0, Aberration.None, step));
                    Assert.Equal("frame", exception.ParamName);
                }
            }
            finally
            {
                SpiceApi.Instance.UnloadKernels(reference);
            }
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(LeoSpkPath);
            SpiceApi.Instance.UnloadKernels(spkAtJ2000);
            SpiceApi.Instance.UnloadKernels(spk);
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(spk);
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(spkAtJ2000);
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(reference);
        }
    }

    /// <summary>
    /// Once a frame kernel defines the frame id of a site from the kernels, a coordinate search in its frame with a kernel
    /// spacecraft taking part is CSPICE's in that kernel frame (third review of #690): the choice is made at each search, as
    /// for a read. The frame kernel is the test's NAIF topocentric frame on the site's coordinates under the site's id,
    /// 1399792, named RV792K_TOPO, and the reference <c>gfposc_c</c> in it by that name, bit for bit.
    /// </summary>
    [Fact]
    public void CoordinateSearch_InTheFrameOfAKernelSite_FrameKernelLoaded_IsCspiceInTheKernelFrame()
    {
        var earth = Earth;
        var (spk, spkAtJ2000) = KernelSiteSpks(792, "RV792");
        var frameKernel = IO.Astrodynamics.Tests.Body.FrameKernelFiles.NewFile("site792_kernel");
        SpiceApi.Instance.LoadKernels(spk);
        SpiceApi.Instance.LoadKernels(spkAtJ2000);
        SpiceApi.Instance.LoadKernels(LeoSpkPath);
        try
        {
            var site = new Site(792, "RV792", earth);
            File.WriteAllText(frameKernel.FullName, Surface.SiteTests.TopocentricFrameKernel(1399792, "RV792K_TOPO", site.NaifId, site.Planetodetic));
            Assert.Empty(KernelShadowing.Find([spk, spkAtJ2000, frameKernel], KernelShadowing.SolarSystem));
            SpiceApi.Instance.LoadKernels(frameKernel);
            try
            {
                var leo = new Spacecraft(-67801, "LEO678SPK", epoch: LeoWindow.StartDate);
                var step = TimeSpan.FromMinutes(5.0);
                var expected = SpiceApi.Instance.FindWindowsOnCoordinateConstraint(LeoWindow, leo.NaifId, site.NaifId, new Frames.Frame("RV792K_TOPO"),
                    CoordinateSystem.RaDec, Coordinate.Declination, RelationalOperator.LessThan, -ThirtyDegrees, 0.0, Aberration.None, step).ToArray();
                var actual = leo.FindCoordinateWindows(LeoWindow, site, site.Frame, CoordinateSystem.RaDec, Coordinate.Declination, RelationalOperator.LessThan, -ThirtyDegrees, new WindowSearchOptions { Step = step }).ToArray();
                Assert.NotEmpty(expected);
                LabelAssert.Equal(expected, actual);
            }
            finally
            {
                SpiceApi.Instance.UnloadKernels(frameKernel);
            }
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(LeoSpkPath);
            SpiceApi.Instance.UnloadKernels(spkAtJ2000);
            SpiceApi.Instance.UnloadKernels(spk);
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(spk);
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(spkAtJ2000);
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(frameKernel);
        }
    }
}

/// <summary>
/// The orbiter SPK of <see cref="KernelWindowSearchTests"/> (<c>Data/GeometryReference/kernel_search_orbiter.bsp</c>, -85901),
/// which no other class reads: loaded once for the class and unloaded after it (#668, second round). Before, the class
/// loaded it in its constructor, so each test reloaded it, and never unloaded it.
/// </summary>
public sealed class KernelWindowSearchKernels : IDisposable
{
    internal static readonly FileInfo OrbiterSpkPath = new("Data/GeometryReference/kernel_search_orbiter.bsp");

    public KernelWindowSearchKernels()
    {
        TestKernels.EnsureSolarSystem();
        SpiceApi.Instance.LoadKernels(OrbiterSpkPath);
    }

    public void Dispose()
    {
        SpiceApi.Instance.UnloadKernels(OrbiterSpkPath);
    }
}
