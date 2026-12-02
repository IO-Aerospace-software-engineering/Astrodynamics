using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Occultation;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Occultation;

/// <summary>
/// The managed occultation search (#277, decision 18 (b) of #457) against CSPICE's <c>gfoclt</c>, on trajectories
/// that CSPICE reads: the two-body SPKs of <c>tools/occultation_reference</c> (eclipse 001, the start of a GEO eclipse
/// season, grazing LEO eclipses), the reconstructed LRO trajectory (the Moon occulting the Sun), the solar eclipse of
/// 2001-12-14 seen from the Earth's center and that of 2005-10-03 seen from DSS-13 and from DSS-65 (annular); and
/// eclipse 001 of a propagated spacecraft against the decided golden, GMAT R2026a's EclipseLocator.
/// </summary>
/// <remarks>
/// <para>
/// Two references. The windows of <c>gfoclt</c> converged to 1e-9 s (<c>gfstol_c</c>), written by the harness of
/// <c>tools/occultation_reference</c> (<c>occultation_reference.json</c>), finer than what they measure: the managed
/// search converged to 100 ns, the resolution of a <see cref="TimeSystem.Time"/>. And <c>gfoclt</c> run in the test
/// process on the same kernels through <see cref="SpiceApi"/>, at its default tolerance of 1e-6 s, against the managed
/// search at its own default, 1e-6 s: whether the two paths of the library agree.
/// </para>
/// <para>
/// The managed search runs on the kernel-backed observers through <see cref="OccultationSearch.Managed"/> (the public
/// methods send them to <c>gfoclt</c>): it reads their states from the kernels, so both searches see the same
/// trajectory, and the difference is that of the geometry and of the root finding. The thresholds are twice the worst
/// value over Linux x64, Windows x64 and macOS arm64 (CI run 43773937161, 2026-11-15), rounded up at the second
/// significant digit.
/// </para>
/// </remarks>
public class OccultationSearchValidationTests
{
    private static readonly DirectoryInfo ReferencePath = new("Data/OccultationReference");

    // Thresholds, twice the worst value over the scenarios on Linux x64, Windows x64 and macOS arm64 (CI run 43773937161,
    // 2026-11-15, the same figures on the three), rounded up at the second digit. Geometric: 1.192e-7 s against the
    // reference at 1e-9 s, the managed search at 100 ns (the tick, and the 119 ns ulp of an ET of 8e8 s); 6.000e-7 s
    // against gfoclt at 1e-6 s, the managed search at 1e-6 s (multiples of 1e-7 s, the tick of the windows' Time). With
    // the light time, both gfoclt and the managed search read the Earth at its corrected epoch, an ET
    // in double whose rounding (up to 60 ns, half the ulp) moves the Earth by up to 1.8 mm; seen from 7000 km, the contacts
    // of eclipse 001 move by about 1 µs: 1.311e-6 s against the reference, 1.500e-6 s against gfoclt, the noise of the
    // reference itself
    private const double ReferenceThreshold = 2.4e-7;
    private const double GfocltThreshold = 1.2e-6;
    private const double LightTimeReferenceThreshold = 2.7e-6;
    private const double LightTimeGfocltThreshold = 3.0e-6;

    // A point behind an ellipsoid (#828), geometric and with the light time: twice the worst of LRO from the Earth and
    // from DSS-13 and of the Moon from eclipse 001, the same figures on Linux x64, Windows x64 and macOS arm64 (CI run
    // 46894854663, 2026-12-02), rounded up at the second digit: 4.530e-6 s against the reference at 1e-9 s, 4.200e-6 s
    // against gfoclt at 1e-6 s, both the Moon from eclipse 001 with XCN (1.6e-6 s at most elsewhere)
    private const double PointReferenceThreshold = 9.1e-6;
    private const double PointGfocltThreshold = 8.4e-6;

    private static readonly TimeSpan FineTolerance = TimeSpan.FromTicks(1);

    private static readonly Lazy<Dictionary<string, double[][]>> Reference = new(() =>
        JsonSerializer.Deserialize<Dictionary<string, double[][]>>(File.ReadAllText(Path.Combine(ReferencePath.FullName, "occultation_reference.json"))));

    private readonly ITestOutputHelper _output;

    public OccultationSearchValidationTests(ITestOutputHelper output)
    {
        _output = output;
        // Data/OccultationReference and Data/LRO, loaded once per process (#668, second round)
        TestKernels.EnsureOccultationReference();
        TestKernels.EnsureLro();
    }

    private static readonly Frames.Frame IauEarth = new("IAU_EARTH");

    private static Window Eclipse001Window => new(TimeSystem.Time.Parse("2026-03-20T00:00:00.0000000 TDB"), TimeSystem.Time.Parse("2026-03-20T12:00:00.0000000 TDB"));

    private static Window GeoSeasonWindow => new(TimeSystem.Time.Parse("2026-02-20T00:00:00.0000000 TDB"), TimeSystem.Time.Parse("2026-03-08T00:00:00.0000000 TDB"));

    private static Window LeoGrazingWindow => new(TimeSystem.Time.Parse("2026-06-10T00:00:00.0000000 TDB"), TimeSystem.Time.Parse("2026-06-11T00:00:00.0000000 TDB"));

    private static Window LroWindow => new(new TimeSystem.Time(2023, 12, 15, 0, 5, 0, TimeScale.UTC), new TimeSystem.Time(2023, 12, 15, 12, 0, 0, TimeScale.UTC));

    private static Window Eclipse2005Window => new(TimeSystem.Time.Parse("2005-10-03 00:00:00", TimeScale.TDB), TimeSystem.Time.Parse("2005-10-04 00:00:00", TimeScale.TDB));

    private static Window Eclipse2001Window => new(TimeSystem.Time.CreateTdb(61473664.183390938), TimeSystem.Time.CreateTdb(61646464.183445148));

    /// <summary>The largest difference between the edges of two lists of windows, in seconds; they must pair.</summary>
    private static double WorstEdge(IReadOnlyList<Window> actual, IReadOnlyList<Window> expected)
    {
        Assert.Equal(expected.Count, actual.Count);
        double worst = 0.0;
        for (int i = 0; i < expected.Count; i++)
        {
            worst = System.Math.Max(worst, System.Math.Abs((actual[i].StartDate - expected[i].StartDate).TotalSeconds));
            worst = System.Math.Max(worst, System.Math.Abs((actual[i].EndDate - expected[i].EndDate).TotalSeconds));
        }

        return worst;
    }

    /// <summary>The largest difference between the edges of windows and those of the reference, in seconds.</summary>
    private static double WorstEdge(IReadOnlyList<Window> actual, double[][] reference)
    {
        Assert.Equal(reference.Length, actual.Count);
        double worst = 0.0;
        for (int i = 0; i < reference.Length; i++)
        {
            worst = System.Math.Max(worst, System.Math.Abs(actual[i].StartDate.ToTdb().TimeSpanFromJ2000().TotalSeconds - reference[i][0]));
            worst = System.Math.Max(worst, System.Math.Abs(actual[i].EndDate.ToTdb().TimeSpanFromJ2000().TotalSeconds - reference[i][1]));
        }

        return worst;
    }

    private static string CspiceName(OccultationType type) => type.ToString().ToUpperInvariant();

    private static string CspiceName(Aberration aberration) => aberration switch
    {
        Aberration.None => "NONE",
        Aberration.LT or Aberration.LtS => "LT",
        Aberration.CN or Aberration.CnS => "CN",
        Aberration.XLT or Aberration.XltS => "XLT",
        _ => "XCN"
    };

    /// <summary>
    /// The managed search on a scenario against both references: <c>gfoclt</c> at 1e-9 s (the harness) with the managed
    /// search at 100 ns, and <c>gfoclt</c> in the process at 1e-6 s with the managed search at its default.
    /// </summary>
    private void Compare(string scenario, string referenceFrame, Window window, ILocalizable observer, CelestialBody target, CelestialBody front, OccultationType type,
        Aberration aberration, TimeSpan step, TimeSpan gfocltStep, Frames.Frame frontFrame, int count, bool publicPath = false)
    {
        bool lightTime = aberration != Aberration.None;
        var (worstReference, worstGfoclt) = Measure(scenario, referenceFrame, window, observer, target, ShapeType.Ellipsoid, front, type, aberration, step,
            gfocltStep, frontFrame, count, publicPath);
        Assert.True(worstReference < (lightTime ? LightTimeReferenceThreshold : ReferenceThreshold), $"{worstReference:E2} s");
        Assert.True(worstGfoclt < (lightTime ? LightTimeGfocltThreshold : GfocltThreshold), $"{worstGfoclt:E2} s");
    }

    /// <summary>
    /// The worst edges of the managed search against both references, <c>gfoclt</c> at 1e-9 s with the managed search at
    /// 100 ns, and <c>gfoclt</c> in the process at 1e-6 s with the managed search at its default; the front body an
    /// ellipsoid, the target an ellipsoid or a point.
    /// </summary>
    private (double Reference, double Gfoclt) Measure(string scenario, string referenceFrame, Window window, ILocalizable observer, ILocalizable target,
        ShapeType targetShape, ILocalizable front, OccultationType type, Aberration aberration, TimeSpan step, TimeSpan gfocltStep, Frames.Frame frontFrame,
        int count, bool publicPath = false)
    {
        var reference = Reference.Value[$"{scenario} {CspiceName(type)} {CspiceName(aberration)} {referenceFrame}"];
        Assert.Equal(count, reference.Length);

        IReadOnlyList<Window> Search(TimeSpan tolerance)
        {
            var options = new OccultationSearchOptions { FrontFrame = frontFrame, ConvergenceTolerance = tolerance };
            if (!publicPath)
            {
                return OccultationSearch.Managed(window, observer, target, targetShape, front, ShapeType.Ellipsoid, type, aberration, step, options);
            }

            return (observer is Site site
                ? site.FindOccultationWindows(window, target, front, options with { Step = step, Aberration = aberration, TargetShape = targetShape, FrontShape = ShapeType.Ellipsoid, OccultationType = type })
                : observer.FindOccultationWindows(window, target, front, options with { Step = step, Aberration = aberration, TargetShape = targetShape, FrontShape = ShapeType.Ellipsoid, OccultationType = type })).ToArray();
        }

        double worstReference = WorstEdge(Search(FineTolerance), reference);
        var gfoclt = SpiceApi.Instance.FindWindowsOnOccultationConstraint(window, observer.NaifId, target.NaifId, targetShape, front.NaifId, ShapeType.Ellipsoid,
            targetShape == ShapeType.Point ? OccultationType.Any : type, aberration, gfocltStep, frontFrame, null).ToArray();
        double worstGfoclt = WorstEdge(Search(OccultationSearchOptions.DefaultConvergenceTolerance), gfoclt);
        _output.WriteLine($"MEASURE #277 {scenario}, {type}, {aberration}, {referenceFrame}, step {step.TotalSeconds} s, {count} windows: " +
                          $"worst |managed (100 ns) - gfoclt (1e-9 s)| {worstReference:E3} s, |managed (1 us) - gfoclt (1 us)| {worstGfoclt:E3} s");
        return (worstReference, worstGfoclt);
    }

    private void CompareEarthSun(string scenario, int naifId, Window window, OccultationType type, Aberration aberration, TimeSpan step, TimeSpan gfocltStep,
        string frontFrame, int count)
    {
        var spacecraft = new Spacecraft(naifId, scenario, epoch: window.StartDate);
        Compare(scenario, frontFrame, window, spacecraft, new CelestialBody(Stars.Sun), new CelestialBody(PlanetsAndMoons.Earth), type, aberration, step, gfocltStep,
            new Frames.Frame(frontFrame), count);
    }

    [Theory]
    [InlineData(OccultationType.Any, 8)]
    [InlineData(OccultationType.Full, 8)]
    [InlineData(OccultationType.Partial, 15)]
    [InlineData(OccultationType.Annular, 0)]
    public void Eclipse001_MatchesCspice(OccultationType type, int count)
    {
        CompareEarthSun("eclipse_001", -470001, Eclipse001Window, type, Aberration.None, TimeSpan.FromSeconds(60.0), TimeSpan.FromSeconds(1.0), "IAU_EARTH", count);
    }

    [Theory]
    [InlineData(Aberration.LT)]
    [InlineData(Aberration.CN)]
    [InlineData(Aberration.XLT)]
    [InlineData(Aberration.XCN)]
    [InlineData(Aberration.LtS)]
    public void Eclipse001_LightTime_MatchesCspice(Aberration aberration)
    {
        // LT+S is LT: gfoclt ignores the stellar aberration, and so does the managed search
        CompareEarthSun("eclipse_001", -470001, Eclipse001Window, OccultationType.Any, aberration, TimeSpan.FromSeconds(60.0), TimeSpan.FromSeconds(1.0), "IAU_EARTH", 8);
    }

    [Theory]
    [InlineData(OccultationType.Any)]
    [InlineData(OccultationType.Full)]
    public void Eclipse001_Itrf93_MatchesCspice(OccultationType type)
    {
        CompareEarthSun("eclipse_001", -470001, Eclipse001Window, type, Aberration.None, TimeSpan.FromSeconds(60.0), TimeSpan.FromSeconds(1.0), "ITRF93", 8);
    }

    [Theory]
    [InlineData(OccultationType.Any, 10)]
    [InlineData(OccultationType.Full, 9)]
    [InlineData(OccultationType.Partial, 19)]
    public void GeoEclipseSeason_StepLongerThanTheEclipses_MatchesCspice(OccultationType type, int count)
    {
        // A one-hour step, longer than the first eclipses of the season (845 s, penumbral only, the Sun grazing the
        // limb): the extremes between the samples find them
        CompareEarthSun("geo_season", -470002, GeoSeasonWindow, type, Aberration.None, TimeSpan.FromHours(1.0), TimeSpan.FromSeconds(60.0), "IAU_EARTH", count);
    }

    [Theory]
    [InlineData(OccultationType.Any, 10)]
    [InlineData(OccultationType.Full, 2)]
    [InlineData(OccultationType.Partial, 12)]
    public void LeoGrazingEclipses_StepLongerThanTheEclipses_MatchesCspice(OccultationType type, int count)
    {
        // A 1200 s step, a quarter of the period: the grazing eclipses last 390 s down to 67 s
        CompareEarthSun("leo_grazing", -470003, LeoGrazingWindow, type, Aberration.None, TimeSpan.FromSeconds(1200.0), TimeSpan.FromSeconds(1.0), "IAU_EARTH", count);
    }

    [Theory]
    [InlineData(OccultationType.Any, 6)]
    [InlineData(OccultationType.Full, 6)]
    [InlineData(OccultationType.Partial, 12)]
    public void LunarOccultationOfTheSunSeenFromLro_MatchesCspice(OccultationType type, int count)
    {
        // The Moon hides the Sun from LRO once per orbit (about 2 h); the Moon of pck00011 is a sphere
        var lro = new Spacecraft(-85, "LRO", epoch: LroWindow.StartDate);
        Compare("lro", "IAU_MOON", LroWindow, lro, new CelestialBody(Stars.Sun), new CelestialBody(PlanetsAndMoons.Moon), type, Aberration.None,
            TimeSpan.FromSeconds(600.0), TimeSpan.FromSeconds(1.0), null, count);
    }

    [Theory]
    [InlineData(OccultationType.Any, 1)]
    [InlineData(OccultationType.Annular, 0)]
    [InlineData(OccultationType.Partial, 1)]
    [InlineData(OccultationType.Full, 0)]
    public void SolarEclipseSeenFromTheEarthCenter_MatchesCspice(OccultationType type, int count)
    {
        // The annular eclipse of 2001-12-14, partial from the Earth's center; the public method of a body searches in
        // managed code, the observer being no spacecraft
        Compare("earth_center_2001", "IAU_MOON", Eclipse2001Window, TestHelpers.EarthAtJ2000, TestHelpers.Sun, TestHelpers.MoonAt20011214, type, Aberration.None,
            TimeSpan.FromHours(1.0), TimeSpan.FromSeconds(60.0), null, count, true);
    }

    [Theory]
    [InlineData(OccultationType.Any, 1)]
    [InlineData(OccultationType.Annular, 1)]
    [InlineData(OccultationType.Partial, 2)]
    [InlineData(OccultationType.Full, 0)]
    public void AnnularSolarEclipseSeenFromDss65_StepLongerThanTheAnnularPhase_MatchesCspice(OccultationType type, int count)
    {
        // 2005-10-03 from Madrid, on the central line: the Moon's disc within the Sun's for 243 s, shorter than the 360 s
        // step; a site of the kernels searches in managed code, the target not being a spacecraft
        Compare("dss65_2005", "IAU_MOON", Eclipse2005Window, new Site(65, "DSS-65", TestHelpers.EarthAtJ2000), TestHelpers.Sun, TestHelpers.MoonAtJ2000, type,
            Aberration.None, TimeSpan.FromSeconds(360.0), TimeSpan.FromSeconds(10.0), null, count, true);
    }

    [Theory]
    [InlineData(OccultationType.Any, Aberration.None)]
    [InlineData(OccultationType.Partial, Aberration.None)]
    [InlineData(OccultationType.Any, Aberration.LT)]
    public void SolarEclipseSeenFromDss13_MatchesCspice(OccultationType type, Aberration aberration)
    {
        Compare("dss13_2005", "IAU_MOON", Eclipse2005Window, new Site(13, "DSS-13", TestHelpers.EarthAtJ2000), TestHelpers.Sun, TestHelpers.MoonAtJ2000, type,
            aberration, TimeSpan.FromSeconds(360.0), TimeSpan.FromSeconds(10.0), null, 1, true);
    }

    /// <summary>
    /// A point behind an ellipsoid with the light time (#828): the managed search reads the ellipsoid at the light time
    /// of the point where the ray of the point meets it, as <c>gfoclt</c>'s <c>sincpt</c> does, its limb at the contacts.
    /// LRO behind the Moon seen from the Earth's center (the managed search on a kernel observer) and from DSS-13 (the
    /// public method of a site, always the library's search), 7 windows over 12 h at a 60 s step; the Moon, a point,
    /// behind the Earth seen from eclipse 001, 8 windows at a 60 s step. Before #828 the ellipsoid was read at the light
    /// time of its center: 3.5e-4 s (LT), 1.2e-4 s (CN) and 5.9e-4 s (XLT) off for LRO from the Earth, 3.7e-4 s, 1.2e-4 s
    /// and 6.2e-4 s from DSS-13, 0.14 s for the Moon from eclipse 001.
    /// </summary>
    [Theory]
    [InlineData("lro_point_earth", Aberration.None)]
    [InlineData("lro_point_earth", Aberration.LT)]
    [InlineData("lro_point_earth", Aberration.CN)]
    [InlineData("lro_point_earth", Aberration.XLT)]
    [InlineData("lro_point_earth", Aberration.XCN)]
    [InlineData("lro_point_dss13", Aberration.None)]
    [InlineData("lro_point_dss13", Aberration.LT)]
    [InlineData("lro_point_dss13", Aberration.CN)]
    [InlineData("lro_point_dss13", Aberration.XLT)]
    [InlineData("lro_point_dss13", Aberration.XCN)]
    [InlineData("eclipse_001_moon_point", Aberration.None)]
    [InlineData("eclipse_001_moon_point", Aberration.LT)]
    [InlineData("eclipse_001_moon_point", Aberration.CN)]
    [InlineData("eclipse_001_moon_point", Aberration.XLT)]
    [InlineData("eclipse_001_moon_point", Aberration.XCN)]
    [InlineData("eclipse_001_moon_point", Aberration.LtS)]
    public void PointBehindAnEllipsoid_LightTime_MatchesCspice(string scenario, Aberration aberration)
    {
        bool moonPoint = scenario == "eclipse_001_moon_point";
        ILocalizable observer = scenario switch
        {
            "lro_point_earth" => TestHelpers.EarthAtJ2000,
            "lro_point_dss13" => new Site(13, "DSS-13", TestHelpers.EarthAtJ2000),
            _ => new Spacecraft(-470001, "eclipse_001", epoch: Eclipse001Window.StartDate)
        };
        ILocalizable target = moonPoint ? TestHelpers.MoonAtJ2000 : new Spacecraft(-85, "LRO", epoch: LroWindow.StartDate);
        ILocalizable front = moonPoint ? TestHelpers.EarthAtJ2000 : TestHelpers.MoonAtJ2000;
        var (worstReference, worstGfoclt) = Measure(scenario, moonPoint ? "IAU_EARTH" : "IAU_MOON", moonPoint ? Eclipse001Window : LroWindow, observer, target,
            ShapeType.Point, front, OccultationType.Any, aberration, TimeSpan.FromSeconds(60.0), TimeSpan.FromSeconds(moonPoint ? 10.0 : 60.0),
            moonPoint ? IauEarth : null, moonPoint ? 8 : 7, scenario == "lro_point_dss13");
        Assert.True(worstReference < PointReferenceThreshold, $"{worstReference:E2} s");
        Assert.True(worstGfoclt < PointGfocltThreshold, $"{worstGfoclt:E2} s");
    }

    /// <summary>
    /// <see cref="CelestialItem.IsOcculted(CelestialItem, OrbitalParameters.OrbitalParameters, Aberration)"/> reads the
    /// geometry of the search (#828): LRO from the Earth's center changes state 20 µs on either side of each contact of
    /// <c>gfoclt</c> (1e-9 s) inside the window, the stellar aberration of the "+S" corrections ignored as the search and
    /// <c>gfoclt</c> ignore it. With the Moon at the light time of its center, the contacts were 1.2e-4 s (CN) to 5.9e-4 s
    /// (XLT) away, beyond those 20 µs; with the ray stellar-aberrated and not the Moon, 10 s.
    /// </summary>
    [Theory]
    [InlineData(Aberration.LT)]
    [InlineData(Aberration.CN)]
    [InlineData(Aberration.XLT)]
    [InlineData(Aberration.XCN)]
    [InlineData(Aberration.LtS)]
    [InlineData(Aberration.CnS)]
    [InlineData(Aberration.XltS)]
    [InlineData(Aberration.XcnS)]
    public void IsOcculted_PointBehindAnEllipsoid_ChangesAtTheContactsOfGfoclt(Aberration aberration)
    {
        var lro = new Spacecraft(-85, "LRO", epoch: LroWindow.StartDate);
        var moon = TestHelpers.MoonAtJ2000;
        var earth = TestHelpers.EarthAtJ2000;
        var reference = Reference.Value[$"lro_point_earth ANY {CspiceName(aberration)} IAU_MOON"];
        Assert.Equal(7, reference.Length);

        OccultationType? Type(double seconds) =>
            lro.IsOcculted(moon, new StateVector(IO.Astrodynamics.Math.Vector3.Zero, IO.Astrodynamics.Math.Vector3.Zero, earth, TimeSystem.Time.CreateTdb(seconds), Frames.Frame.ICRF), aberration);

        for (int i = 0; i < reference.Length; i++)
        {
            if (i > 0)
            {
                Assert.Equal(OccultationType.None, Type(reference[i][0] - 2.0e-5));
                Assert.Equal(OccultationType.Full, Type(reference[i][0] + 2.0e-5));
            }

            if (i < reference.Length - 1)
            {
                Assert.Equal(OccultationType.Full, Type(reference[i][1] - 2.0e-5));
                Assert.Equal(OccultationType.None, Type(reference[i][1] + 2.0e-5));
            }
        }
    }

    // The decided golden of eclipse 001: GMAT R2026a's EclipseLocator, run "icrf" of the study of conformance-tests (two-body,
    // GMAT's Earth GM 398600.4415 km^3/s^2, pck00011 ellipsoid in IAU_EARTH, geometric), epochs printed to the millisecond in
    // UTC, durations to 1e-7 s
    private static readonly TimeSystem.Time GmatPenumbraEntry = TimeSystem.Time.Parse("2026-03-20T00:18:37.494Z");
    private static readonly TimeSystem.Time GmatUmbraEntry = TimeSystem.Time.Parse("2026-03-20T00:18:46.864Z");
    private static readonly TimeSystem.Time GmatUmbraExit = TimeSystem.Time.Parse("2026-03-20T00:53:10.862Z");
    private static readonly TimeSystem.Time GmatPenumbraExit = TimeSystem.Time.Parse("2026-03-20T00:53:20.204Z");
    private const double GmatPenumbraDuration = 18.7118606991;
    private const double GmatUmbraDuration = 2063.9981917;

    private static Spacecraft PropagatedEclipse001(int naifId, TimeSpan outputStep)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Eclipse001Window.StartDate);
        var orbit = new KeplerianElements(7000000.0, 0.001, 28.5 * IO.Astrodynamics.Constants.Deg2Rad, 45.0 * IO.Astrodynamics.Constants.Deg2Rad, 0.0, 0.0, earth,
            Eclipse001Window.StartDate, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(naifId, "Eclipse001", 100.0, orbit, 1000.0, new Clock("Eclipse001Clk", 65536));
        spacecraft.Propagate(Eclipse001Window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12, InitialStep = TimeSpan.FromSeconds(60.0) }, OutputStep = outputStep, ThirdBodies = [earth], CovariancePropagation = CovariancePropagationOptions.None });
        return spacecraft;
    }

    [Fact]
    public void Eclipse001_PropagatedSpacecraft_MatchesGfocltAndGmat()
    {
        // The public path of a propagated spacecraft: two-body with the kernel GM, searched in IAU_EARTH as decided.
        // gfoclt's trajectory and GMAT's take GMAT's GM, 1.5e-8 of it larger: the eclipses drift by 0.75e-8 of the time
        // from the epoch of the elements, 3.2e-4 s after 12 h; GMAT's epochs are rounded to the millisecond
        var spacecraft = PropagatedEclipse001(-470101, TimeSpan.FromSeconds(10.0));
        var kernelSpacecraft = new Spacecraft(-470001, "eclipse_001", epoch: Eclipse001Window.StartDate);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var sun = new CelestialBody(Stars.Sun);
        var options = new OccultationSearchOptions { FrontFrame = IauEarth };
        var started = DateTime.UtcNow;
        var any = spacecraft.FindOccultationWindows(Eclipse001Window, sun, earth, options with { Step = TimeSpan.FromSeconds(60.0), TargetShape = ShapeType.Ellipsoid, FrontShape = ShapeType.Ellipsoid }).ToArray();
        var elapsed = DateTime.UtcNow - started;
        var full = spacecraft.FindOccultationWindows(Eclipse001Window, sun, earth, options with { Step = TimeSpan.FromSeconds(60.0), TargetShape = ShapeType.Ellipsoid, FrontShape = ShapeType.Ellipsoid, OccultationType = OccultationType.Full }).ToArray();
        var gfocltAny = SpiceApi.Instance.FindWindowsOnOccultationConstraint(Eclipse001Window, kernelSpacecraft.NaifId, sun.NaifId, ShapeType.Ellipsoid, earth.NaifId,
            ShapeType.Ellipsoid, OccultationType.Any, Aberration.None, TimeSpan.FromSeconds(1.0), IauEarth, null).ToArray();
        var gfocltFull = SpiceApi.Instance.FindWindowsOnOccultationConstraint(Eclipse001Window, kernelSpacecraft.NaifId, sun.NaifId, ShapeType.Ellipsoid, earth.NaifId,
            ShapeType.Ellipsoid, OccultationType.Full, Aberration.None, TimeSpan.FromSeconds(1.0), IauEarth, null).ToArray();

        double worstAny = WorstEdge(any, gfocltAny);
        double worstFull = WorstEdge(full, gfocltFull);
        double firstEclipse = new[]
        {
            (any[0].StartDate - gfocltAny[0].StartDate).TotalSeconds, (any[0].EndDate - gfocltAny[0].EndDate).TotalSeconds,
            (full[0].StartDate - gfocltFull[0].StartDate).TotalSeconds, (full[0].EndDate - gfocltFull[0].EndDate).TotalSeconds
        }.Max(System.Math.Abs);
        _output.WriteLine($"MEASURE #277 eclipse_001 propagated (kernel GM, 10 s output) - gfoclt (GMAT GM): first eclipse {firstEclipse:E3} s, " +
                          $"worst over 12 h, Any {worstAny:E3} s, Full {worstFull:E3} s; search of Any over 12 h at 60 s: {elapsed.TotalMilliseconds:F0} ms");

        double[] gmat =
        [
            (any[0].StartDate - GmatPenumbraEntry).TotalSeconds, (full[0].StartDate - GmatUmbraEntry).TotalSeconds,
            (full[0].EndDate - GmatUmbraExit).TotalSeconds, (any[0].EndDate - GmatPenumbraExit).TotalSeconds,
            any[0].Length.TotalSeconds - full[0].Length.TotalSeconds - GmatPenumbraDuration, full[0].Length.TotalSeconds - GmatUmbraDuration
        ];
        _output.WriteLine("MEASURE #277 eclipse_001 propagated - GMAT (penumbra entry, umbra entry, umbra exit, penumbra exit, penumbra duration, " +
                          $"umbra duration): {string.Join(", ", gmat.Select(x => x.ToString("E3")))} s");
        // Twice the worst on Linux x64, Windows x64 and macOS arm64, the same figures on the three (CI run 43773937161,
        // 2026-11-15), rounded up at the second digit: first eclipse 2.470e-5 s, over 12 h 3.194e-4 s, against GMAT 4.832e-4 s
        Assert.True(firstEclipse < 5.0e-5, $"{firstEclipse:E2} s");
        Assert.True(worstAny < 6.4e-4 && worstFull < 6.4e-4, $"{worstAny:E2} s, {worstFull:E2} s");
        Assert.All(gmat, x => Assert.True(System.Math.Abs(x) < 9.7e-4, $"{x:E2} s"));
    }

    [Fact]
    public void ConcurrentSearches_GiveTheResultsOfSequentialOnes()
    {
        // Searches on separate propagations, and on kernel trajectories, in parallel: the managed search keeps no state,
        // so each gives, to the tick, what it gives alone
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var sun = new CelestialBody(Stars.Sun);
        var spacecraft = Enumerable.Range(0, 4).Select(i => (ILocalizable)PropagatedEclipse001(-470110 - i, TimeSpan.FromSeconds(10.0)))
            .Concat([new Spacecraft(-470001, "eclipse_001", epoch: Eclipse001Window.StartDate), new Spacecraft(-470003, "leo_grazing", epoch: LeoGrazingWindow.StartDate)])
            .ToArray();
        var windows = spacecraft.Select(s => s.NaifId == -470003 ? LeoGrazingWindow : Eclipse001Window).ToArray();
        var options = new OccultationSearchOptions { FrontFrame = IauEarth };

        IReadOnlyList<Window> Search(int i) => OccultationSearch.Managed(windows[i], spacecraft[i], sun, ShapeType.Ellipsoid, earth, ShapeType.Ellipsoid,
            OccultationType.Partial, Aberration.LT, TimeSpan.FromSeconds(300.0), options);

        var sequential = Enumerable.Range(0, spacecraft.Length).Select(Search).ToArray();
        var concurrent = new IReadOnlyList<Window>[spacecraft.Length * 2];
        Parallel.For(0, concurrent.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => concurrent[i] = Search(i % spacecraft.Length));

        for (int i = 0; i < concurrent.Length; i++)
        {
            LabelAssert.Equal(sequential[i % spacecraft.Length], concurrent[i]);
        }

        Assert.All(sequential, s => Assert.NotEmpty(s));
    }
}
