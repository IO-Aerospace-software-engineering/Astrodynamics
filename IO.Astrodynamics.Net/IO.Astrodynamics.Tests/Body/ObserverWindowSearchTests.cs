// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.Occultation;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// The window searches on the observer (R15 of #668, lot L6, choice 1, decided by S. Guillet, 2026-11-19): each runs on
/// the path of the former search of the target with the observer as argument, removed since (lot L6, §7 of the
/// re-baseline), and equals that path's search bit for bit on every participant (kernel spacecraft, kernel site, site from
/// coordinates, natural bodies): the raw CSPICE search of <see cref="SpiceApi"/> (<c>gfdist_c</c>, <c>gfposc_c</c>,
/// <c>gfoclt_c</c>, <c>gfilum_c</c>) or the library's (<see cref="GeometryFinder"/> on the quantity, the managed
/// occultation search), but the occultation of a site observer, which the library searches (choice 4, IC-10); the
/// horizontal coordinates against <see cref="Site.GetHorizontalCoordinates"/>; and every setting that cannot apply throws
/// before the search.
/// </summary>
public class ObserverWindowSearchTests
{
    private static readonly Window DistanceWindow = new(TimeSystem.Time.CreateTdb(755870700.0), TimeSystem.Time.CreateTdb(755913900.0));
    private static readonly Window DayWindow = new(TimeSystem.Time.CreateTdb(755870700.0), TimeSystem.Time.CreateTdb(755957100.0));
    private static readonly Window Eclipse001Window = new(TimeSystem.Time.Parse("2026-03-20T00:00:00 TDB"), TimeSystem.Time.Parse("2026-03-20T12:00:00 TDB"));
    private static readonly Window Eclipse2005Window = new(TimeSystem.Time.Parse("2005-10-03 00:00:00", TimeScale.TDB), TimeSystem.Time.Parse("2005-10-04 00:00:00", TimeScale.TDB));
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(60.0);
    private static readonly WindowSearchOptions Options = WindowSearchOptions.Default with { Step = Step };
    private static readonly Frames.Frame IauEarth = new("IAU_EARTH");

    public ObserverWindowSearchTests()
    {
        TestKernels.EnsureLro();
        TestKernels.EnsureOccultationReference();
    }

    private static Spacecraft Lro => new(-85, "LRO", epoch: DistanceWindow.StartDate);
    private static CelestialBody Moon => new(PlanetsAndMoons.Moon);
    private static CelestialBody Earth => new(PlanetsAndMoons.Earth);
    private static CelestialBody Sun => new(Stars.Sun);
    private static Site Dss13 => new(13, "DSS-13", Earth);
    private static Site Dss13FromCoordinates => new(98, "DSS13COORDINATES", Earth, Dss13.Planetodetic);

    // The windows bit for bit, labels included; an empty reference would prove nothing
    private static void Same(System.Collections.Generic.IEnumerable<Window> expected, System.Collections.Generic.IEnumerable<Window> actual)
    {
        Assert.NotEmpty(expected);
        LabelAssert.Equal(expected, actual);
    }

    // The distance of the Moon from the Earth in the middle of the day: a threshold the day crosses
    private static double MoonDistanceAtMidday(CelestialBody moon) =>
        moon.GetEphemeris(DayWindow.StartDate + (DayWindow.EndDate - DayWindow.StartDate) / 2, Earth, Frames.Frame.ICRF, Aberration.None).Position.Magnitude();

    // The distance of a target from an observer, the quantity of the library's search
    private static Func<TimeSystem.Time, double> Distance(ILocalizable target, ILocalizable observer, Aberration aberration) =>
        t => target.GetEphemeris(t, observer, Frames.Frame.ICRF, aberration).Position.Magnitude();

    [Fact]
    public void Distance_RunsOnThePathOfTheTargetsSearch()
    {
        var lro = Lro;
        var moon = Moon;
        var dss13 = Dss13;
        var lt = Options with { Aberration = Aberration.LT };
        // gfdist_c: a body and a kernel spacecraft, both ways; a kernel spacecraft observing a kernel site
        Same(SpiceApi.Instance.FindWindowsOnDistanceConstraint(DistanceWindow, moon.NaifId, lro.NaifId, RelationalOperator.GreaterThan, 1815148.0, Aberration.LT, Step),
            moon.FindDistanceWindows(DistanceWindow, lro, RelationalOperator.GreaterThan, 1815148.0, lt));
        Same(SpiceApi.Instance.FindWindowsOnDistanceConstraint(DistanceWindow, lro.NaifId, moon.NaifId, RelationalOperator.LessThan, 1815148.0, Aberration.None, Step),
            lro.FindDistanceWindows(DistanceWindow, moon, RelationalOperator.LessThan, 1815148.0, Options));
        Same(SpiceApi.Instance.FindWindowsOnDistanceConstraint(DistanceWindow, lro.NaifId, dss13.NaifId, RelationalOperator.GreaterThan, 3.72e8, Aberration.None, Step),
            lro.FindDistanceWindows(DistanceWindow, dss13, RelationalOperator.GreaterThan, 3.72e8, Options));
        // The library's search: a site observing a kernel spacecraft, two natural bodies
        Same(GeometryFinder.FindWindows(DistanceWindow, Distance(lro, dss13, Aberration.LT), RelationalOperator.GreaterThan, 3.72e8, Options),
            dss13.FindDistanceWindows(DistanceWindow, lro, RelationalOperator.GreaterThan, 3.72e8, lt));
        double middle = MoonDistanceAtMidday(moon);
        Same(GeometryFinder.FindWindows(DayWindow, Distance(moon, Earth, Aberration.None), RelationalOperator.GreaterThan, middle, Options),
            Earth.FindDistanceWindows(DayWindow, moon, RelationalOperator.GreaterThan, middle, Options));
        Assert.NotEmpty(dss13.FindDistanceWindows(DistanceWindow, lro, RelationalOperator.GreaterThan, 3.72e8, lt));
    }

    [Fact]
    public void Coordinate_RunsOnThePathOfTheTargetsSearch()
    {
        var lro = Lro;
        var moon = Moon;
        var dss13 = Dss13;
        // gfposc_c, the distances in km for SpiceApi, in m for the search
        Same(SpiceApi.Instance.FindWindowsOnCoordinateConstraint(DistanceWindow, moon.NaifId, lro.NaifId, Frames.Frame.ICRF, CoordinateSystem.Rectangular, Coordinate.Z,
                RelationalOperator.GreaterThan, 500.0, 0.0, Aberration.None, Step),
            moon.FindCoordinateWindows(DistanceWindow, lro, Frames.Frame.ICRF, CoordinateSystem.Rectangular, Coordinate.Z, RelationalOperator.GreaterThan, 500000.0,
                Options));
        Same(SpiceApi.Instance.FindWindowsOnCoordinateConstraint(DistanceWindow, lro.NaifId, dss13.NaifId, Frames.Frame.ICRF, CoordinateSystem.RaDec, Coordinate.Range,
                RelationalOperator.AbsoluteMax, 0.0, 1.0e3, Aberration.None, Step),
            lro.FindCoordinateWindows(DistanceWindow, dss13, Frames.Frame.ICRF, CoordinateSystem.RaDec, Coordinate.Range, RelationalOperator.AbsoluteMax, 0.0,
                Options with { AdjustValue = 1.0e6 }));
        // The library's: a kernel site and a site from coordinates observing LRO, in their frames
        foreach (var site in new[] { dss13, Dss13FromCoordinates })
        {
            Same(GeometryFinder.FindWindows(DistanceWindow, CelestialItem.CoordinateQuantity(lro, site, site.Frame, CoordinateSystem.RaDec, Coordinate.Declination,
                    Aberration.LT, DistanceWindow.StartDate), RelationalOperator.GreaterThan, 0.3, Options),
                site.FindCoordinateWindows(DistanceWindow, lro, site.Frame, CoordinateSystem.RaDec, Coordinate.Declination, RelationalOperator.GreaterThan, 0.3,
                    Options with { Aberration = Aberration.LT }));
        }

        // Two natural bodies, an absolute extreme with its adjustment value
        Same(GeometryFinder.FindWindows(DayWindow, CelestialItem.CoordinateQuantity(moon, Earth, Frames.Frame.ICRF, CoordinateSystem.RaDec, Coordinate.Declination,
                Aberration.None, DayWindow.StartDate), RelationalOperator.AbsoluteMin, 0.0, Options with { AdjustValue = 1e-4 }),
            Earth.FindCoordinateWindows(DayWindow, moon, Frames.Frame.ICRF, CoordinateSystem.RaDec, Coordinate.Declination, RelationalOperator.AbsoluteMin, 0.0,
                Options with { AdjustValue = 1e-4 }));
    }

    [Fact]
    public void Occultation_RunsOnThePathOfTheTargetsSearch()
    {
        // gfoclt_c: a kernel spacecraft observer, the Sun behind the Earth's ellipsoid in IAU_EARTH (default shapes: both
        // have radii)
        var kernelSpacecraft = new Spacecraft(-470001, "eclipse_001", epoch: Eclipse001Window.StartDate);
        var sun = Sun;
        var earth = Earth;
        var options = OccultationSearchOptions.Default with { Step = Step, FrontFrame = IauEarth };
        foreach (var type in new[] { OccultationType.Any, OccultationType.Full, OccultationType.None })
        {
            Same(OccultationSearch.Spice(Eclipse001Window, kernelSpacecraft.NaifId, sun.NaifId, ShapeType.Ellipsoid, earth.NaifId, ShapeType.Ellipsoid, type,
                    Aberration.None, Step, new OccultationSearchOptions { FrontFrame = IauEarth }),
                kernelSpacecraft.FindOccultationWindows(Eclipse001Window, sun, earth, options with { OccultationType = type }));
        }

        // The library's: a site from the kernels and natural bodies, a point target
        var dss65 = new Site(65, "DSS-65", TestHelpers.EarthAtJ2000);
        Same(OccultationSearch.Managed(Eclipse2005Window, dss65, TestHelpers.Sun, ShapeType.Point, TestHelpers.MoonAtJ2000,
                ShapeType.Ellipsoid, OccultationType.Full, Aberration.LT, TimeSpan.FromSeconds(360.0), OccultationSearchOptions.Default),
            dss65.FindOccultationWindows(Eclipse2005Window, TestHelpers.Sun, TestHelpers.MoonAtJ2000, new OccultationSearchOptions
            {
                Step = TimeSpan.FromSeconds(360.0), TargetShape = ShapeType.Point, OccultationType = OccultationType.Full, Aberration = Aberration.LT
            }));

        // A site observing a kernel spacecraft: the library's search, which the search of the target from the site ran
        // (choice 4, IC-10); the site's former search ran gfoclt_c
        var lro = Lro;
        var dss13 = Dss13;
        var moon = Moon;
        var expected = OccultationSearch.Managed(DistanceWindow, dss13, lro, ShapeType.Point, moon, ShapeType.Ellipsoid, OccultationType.Any,
            Aberration.LT, Step, OccultationSearchOptions.Default);
        Assert.NotEmpty(expected);
        Same(expected,
            dss13.FindOccultationWindows(DistanceWindow, lro, moon, OccultationSearchOptions.Default with { Step = Step, Aberration = Aberration.LT }));
    }

    /// <summary>
    /// The occultation of a kernel site observer (choice 4 and IC-10 of lot L6 of #668): the library's search, where the
    /// former <c>Site.FindWindowsOnOccultationConstraint</c> ran <c>gfoclt_c</c> (the raw search of <see cref="SpiceApi"/>
    /// with the site as observer), LRO behind the Moon from DSS-13: the same windows, each edge within the bound. Before
    /// #828, which reads the Moon at the light time of the point where the ray of LRO meets it, as <c>gfoclt</c>, the edges
    /// moved by up to 6.2e-4 s with light time (measured by the CI of #832 at 222ed4be, 2026-11-26: None 5.00e-7 s, LT
    /// 3.74e-4 s, CN 1.24e-4 s, XLT 6.22e-4 s); since #828 None 5.0e-7 s, LT 1.3e-6 s, CN 9.0e-7 s, XLT 8.0e-7 s, XCN
    /// 1.1e-6 s, the same on Linux x64, Windows x64 and macOS arm64 (CI run 46894854663, 2026-12-02). The bounds are
    /// twice those, rounded up at the second digit.
    /// </summary>
    [Theory]
    [InlineData(Aberration.None, 1.0e-6)]
    [InlineData(Aberration.LT, 2.6e-6)]
    [InlineData(Aberration.CN, 1.8e-6)]
    [InlineData(Aberration.XLT, 1.6e-6)]
    [InlineData(Aberration.XCN, 2.2e-6)]
    public void Occultation_SiteObserver_MatchesGfoclt(Aberration aberration, double bound)
    {
        var lro = Lro;
        var dss13 = Dss13;
        var moon = Moon;
        var gfoclt = SpiceApi.Instance.FindWindowsOnOccultationConstraint(DistanceWindow, dss13.NaifId, lro.NaifId, ShapeType.Point, moon.NaifId,
            ShapeType.Ellipsoid, OccultationType.Any, aberration, Step);
        var managed = dss13.FindOccultationWindows(DistanceWindow, lro, moon,
            new OccultationSearchOptions { Step = Step, Aberration = aberration, TargetShape = ShapeType.Point, FrontShape = ShapeType.Ellipsoid });
        Assert.NotEmpty(gfoclt);
        Assert.Equal(gfoclt.Count, managed.Count);
        double worst = gfoclt.Zip(managed).Max(p => System.Math.Max(System.Math.Abs((p.First.StartDate - p.Second.StartDate).TotalSeconds),
            System.Math.Abs((p.First.EndDate - p.Second.EndDate).TotalSeconds)));
        Console.WriteLine($"MEASURE site occultation {aberration}: {gfoclt.Count} windows, worst edge {worst:E2} s");
        Assert.True(worst <= bound, $"{aberration}: {worst:E2} s");
    }

    [Fact]
    public void Illumination_RunsOnThePathOfTheFormerSiteSearch()
    {
        // The library's search on the incidence for every site, of the kernels or from coordinates (#654; gfilum_c for a site
        // of the kernels before, the normal of surfnm at its point)
        var dss13 = Dss13;
        var lts = Options with { Aberration = Aberration.LtS };
        Same(GeometryFinder.FindWindows(DayWindow, t => dss13.IlluminationIncidence(t, Sun, Aberration.LtS), RelationalOperator.LessThan, 1.5, Options),
            dss13.FindIlluminationWindows(DayWindow, IlluminationAngle.Incidence, RelationalOperator.LessThan, 1.5, Sun, lts));
        var fromCoordinates = Dss13FromCoordinates;
        Same(GeometryFinder.FindWindows(DayWindow, t => fromCoordinates.IlluminationIncidence(t, Sun, Aberration.LtS), RelationalOperator.LessThan, 1.5, Options),
            fromCoordinates.FindIlluminationWindows(DayWindow, IlluminationAngle.Incidence, RelationalOperator.LessThan, 1.5, Sun, lts));

        Assert.Throws<ArgumentException>(() => Dss13FromCoordinates.FindIlluminationWindows(DayWindow, IlluminationAngle.Emission, RelationalOperator.LessThan,
            1.5, Sun, Options));
        Assert.Throws<ArgumentOutOfRangeException>(() => Dss13FromCoordinates.FindIlluminationWindows(DayWindow, IlluminationAngle.Incidence,
            RelationalOperator.LessThan, 85.0, Sun, Options));
    }

    [Fact]
    public void Horizontal_ElevationAndRange_EqualTheDeclinationAndRangeInTheSiteFrame()
    {
        var lro = Lro;
        var dss13 = Dss13;
        var o = Options with { Aberration = Aberration.LT };
        Same(dss13.FindCoordinateWindows(DistanceWindow, lro, dss13.Frame, CoordinateSystem.RaDec, Coordinate.Declination, RelationalOperator.GreaterThan, 0.2, o),
            dss13.FindHorizontalWindows(DistanceWindow, lro, HorizontalCoordinate.Elevation, RelationalOperator.GreaterThan, 0.2, o));
        Same(dss13.FindCoordinateWindows(DistanceWindow, lro, dss13.Frame, CoordinateSystem.RaDec, Coordinate.Range, RelationalOperator.LessThan, 3.7e8, o),
            dss13.FindHorizontalWindows(DistanceWindow, lro, HorizontalCoordinate.Range, RelationalOperator.LessThan, 3.7e8, o));
        Assert.Throws<ArgumentOutOfRangeException>(() => dss13.FindHorizontalWindows(DistanceWindow, lro, HorizontalCoordinate.Elevation,
            RelationalOperator.GreaterThan, 10.0, o));
        Assert.Throws<ArgumentOutOfRangeException>(() => dss13.FindHorizontalWindows(DistanceWindow, lro, HorizontalCoordinate.Azimuth,
            RelationalOperator.GreaterThan, -0.1, o));
    }

    [Theory]
    [InlineData(RelationalOperator.LessThan, 1.0)]
    [InlineData(RelationalOperator.GreaterThan, 5.0)]
    [InlineData(RelationalOperator.GreaterThan, 1.0)]
    public void Horizontal_Azimuth_AgainstGetHorizontalCoordinates_AcrossTheNorth(RelationalOperator relation, double azimuth)
    {
        // The Moon from a site over a day: its azimuth turns once, through the north, where it jumps from 2π to 0
        var site = Dss13FromCoordinates;
        var moon = Moon;
        var windows = site.FindHorizontalWindows(DayWindow, moon, HorizontalCoordinate.Azimuth, relation, azimuth, Options);
        Assert.NotEmpty(windows);
        double Azimuth(TimeSystem.Time t) => site.GetHorizontalCoordinates(t, moon, Aberration.None).Azimuth;
        bool Holds(TimeSystem.Time t) => relation == RelationalOperator.LessThan ? Azimuth(t) < azimuth : Azimuth(t) > azimuth;
        bool north = false;
        foreach (var w in windows)
        {
            Assert.True(Holds(w.StartDate + (w.EndDate - w.StartDate) / 2));
            foreach (var edge in new[] { w.StartDate, w.EndDate }.Where(e => e > DayWindow.StartDate && e < DayWindow.EndDate))
            {
                double before = Azimuth(edge.AddSeconds(-1.0));
                double after = Azimuth(edge.AddSeconds(1.0));
                if (System.Math.Abs(before - after) > System.Math.PI)
                {
                    // The crossing of the north, a jump of the azimuth from 2π to 0 within the second
                    north = true;
                }
                else
                {
                    Assert.Equal(azimuth, Azimuth(edge), 1e-6);
                }
            }
        }

        // Each gap between two windows fails the relation
        for (int i = 1; i < windows.Count; i++)
        {
            Assert.False(Holds(windows[i - 1].EndDate + (windows[i].StartDate - windows[i - 1].EndDate) / 2));
        }

        // Below a threshold a window opens at the north, above one it closes there
        Assert.True(north);
    }

    [Fact]
    public void ConvergenceTolerance_AppliesToTheLibrarysSearch()
    {
        // A crossing of a closed form, sin(2π t / 1 h) > 0.3 over a day: located to the tolerance given
        Func<TimeSystem.Time, double> f = t => System.Math.Sin(IO.Astrodynamics.Constants.TwoPi * (t - DayWindow.StartDate).TotalSeconds / 3600.0);
        double exact = System.Math.Asin(0.3) / IO.Astrodynamics.Constants.TwoPi * 3600.0;
        var fine = GeometryFinder.FindWindows(DayWindow, f, RelationalOperator.GreaterThan, 0.3, Options);
        var coarse = GeometryFinder.FindWindows(DayWindow, f, RelationalOperator.GreaterThan, 0.3, Options with { ConvergenceTolerance = TimeSpan.FromSeconds(1.0) });
        Assert.Equal(fine.Count, coarse.Count);
        double fineError = System.Math.Abs((fine[0].StartDate - DayWindow.StartDate).TotalSeconds - exact);
        double coarseError = System.Math.Abs((coarse[0].StartDate - DayWindow.StartDate).TotalSeconds - exact);
        Assert.True(fineError < 1e-6, $"{fineError}");
        Assert.True(coarseError < 1.0, $"{coarseError}");
        Assert.NotEqual(fine[0].StartDate, coarse[0].StartDate);

        // The managed occultation search too: within the tolerance of the default
        var dss65 = new Site(65, "DSS-65", TestHelpers.EarthAtJ2000);
        var o = new OccultationSearchOptions { Step = TimeSpan.FromSeconds(360.0) };
        var occFine = dss65.FindOccultationWindows(Eclipse2005Window, TestHelpers.Sun, TestHelpers.MoonAtJ2000, o);
        var occCoarse = dss65.FindOccultationWindows(Eclipse2005Window, TestHelpers.Sun, TestHelpers.MoonAtJ2000, o with { ConvergenceTolerance = TimeSpan.FromSeconds(0.1) });
        Assert.Equal(occFine.Count, occCoarse.Count);
        Assert.All(occFine.Zip(occCoarse), p => Assert.True(System.Math.Abs((p.First.StartDate - p.Second.StartDate).TotalSeconds) <= 0.1));
    }

    [Fact]
    public void MissingStep_Throws()
    {
        var lro = Lro;
        var moon = Moon;
        void AssertStep(Action search, string record)
        {
            var e = Assert.Throws<ArgumentException>(search);
            Assert.Equal("options", e.ParamName);
            Assert.Contains($"{record}.Step", e.Message);
        }

        AssertStep(() => moon.FindDistanceWindows(DistanceWindow, lro, RelationalOperator.GreaterThan, 1.0), "WindowSearchOptions");
        AssertStep(() => moon.FindCoordinateWindows(DistanceWindow, lro, Frames.Frame.ICRF, CoordinateSystem.Rectangular, Coordinate.Z,
            RelationalOperator.GreaterThan, 1.0), "WindowSearchOptions");
        AssertStep(() => Dss13.FindHorizontalWindows(DistanceWindow, lro, HorizontalCoordinate.Elevation, RelationalOperator.GreaterThan, 0.1),
            "WindowSearchOptions");
        AssertStep(() => Dss13.FindIlluminationWindows(DistanceWindow, IlluminationAngle.Incidence, RelationalOperator.GreaterThan, 0.1, Sun),
            "WindowSearchOptions");
        AssertStep(() => GeometryFinder.FindWindows(DistanceWindow, _ => 1.0, RelationalOperator.GreaterThan, 0.0), "WindowSearchOptions");
        AssertStep(() => GeometryFinder.FindWindows(DistanceWindow, _ => true, RelationalOperator.Equal, true), "WindowSearchOptions");
        AssertStep(() => Earth.FindOccultationWindows(DistanceWindow, Sun, moon), "OccultationSearchOptions");
    }

    [Fact]
    public void SettingsThatCannotApply_Throw()
    {
        var lro = Lro;
        var moon = Moon;
        var tolerance = Options with { ConvergenceTolerance = TimeSpan.FromTicks(5) };
        void AssertOptions(Action search, string property)
        {
            var e = Assert.Throws<ArgumentException>(search);
            Assert.Equal("options", e.ParamName);
            Assert.Contains(property, e.Message);
        }

        // A tolerance on a search CSPICE runs
        AssertOptions(() => moon.FindDistanceWindows(DistanceWindow, lro, RelationalOperator.GreaterThan, 1.0, tolerance), "ConvergenceTolerance");
        AssertOptions(() => moon.FindCoordinateWindows(DistanceWindow, lro, Frames.Frame.ICRF, CoordinateSystem.Rectangular, Coordinate.Z,
            RelationalOperator.GreaterThan, 1.0, tolerance), "ConvergenceTolerance");
        // The illumination of a site of the kernels is the library's search since #654, which takes a tolerance (gfilum_c,
        // which threw for it, before)
        var dss13 = Dss13;
        Same(GeometryFinder.FindWindows(DayWindow, t => dss13.IlluminationIncidence(t, Sun, Aberration.None), RelationalOperator.GreaterThan, 1.5, tolerance),
            dss13.FindIlluminationWindows(DayWindow, IlluminationAngle.Incidence, RelationalOperator.GreaterThan, 1.5, Sun, tolerance));
        var kernelSpacecraft = new Spacecraft(-470001, "eclipse_001", epoch: Eclipse001Window.StartDate);
        AssertOptions(() => kernelSpacecraft.FindOccultationWindows(Eclipse001Window, Sun, Earth,
            new OccultationSearchOptions { Step = Step, ConvergenceTolerance = TimeSpan.FromTicks(5) }), "ConvergenceTolerance");

        // An adjustment value off an absolute extreme, on gfdist_c, and on a static search an aberration
        AssertOptions(() => Earth.FindDistanceWindows(DayWindow, moon, RelationalOperator.GreaterThan, 1.0, Options with { AdjustValue = 0.0 }), "AdjustValue");
        AssertOptions(() => moon.FindDistanceWindows(DistanceWindow, lro, RelationalOperator.AbsoluteMin, 0.0, Options with { AdjustValue = 0.0 }),
            "AdjustValue");
        AssertOptions(() => GeometryFinder.FindWindows(DayWindow, _ => true, RelationalOperator.Equal, true, Options with { AdjustValue = 1.0 }),
            "AdjustValue");
        AssertOptions(() => GeometryFinder.FindWindows(DayWindow, _ => 1.0, RelationalOperator.GreaterThan, 0.0, Options with { Aberration = Aberration.LT }),
            "Aberration");

        // A frame SPICE does not know: the options, SPICE's error inside
        var unknown = Assert.Throws<ArgumentException>(() => kernelSpacecraft.FindOccultationWindows(Eclipse001Window, Sun, Earth,
            new OccultationSearchOptions { Step = Step, FrontFrame = new Frames.Frame("NOT_A_FRAME_668") }));
        Assert.Equal("options", unknown.ParamName);
        Assert.Contains("FrontFrame", unknown.Message);
        Assert.IsType<SpiceException>(unknown.InnerException);

        // The managed distance accepts an adjustment value of an absolute extreme
        Assert.Single(Earth.FindDistanceWindows(DayWindow, moon, RelationalOperator.AbsoluteMin, 0.0, Options with { AdjustValue = 0.0 }));
    }
}
