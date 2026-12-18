// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Occultation;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Tests.Body;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Spacecraft = IO.Astrodynamics.Body.Spacecraft.Spacecraft;

namespace IO.Astrodynamics.Tests.Frame;

/// <summary>
/// The routing of the searches with the Earth orientation parameters (#994, choice C, decided by S. Guillet, 2026-12-17):
/// with the setting, the Earth's ellipsoid is oriented by the ITRS, which only the library computes, so the occultation and
/// field-of-view searches of two kernel objects take the library's search where an ellipsoid's frame is the library's, and
/// the coordinate search in the Earth's frame is the library's. Each is compared with CSPICE's windows in ITRF93, the same
/// search before the setting, on the kernels of <c>tools/fov_reference</c> (FOVLEO, -470101, an inclined LEO about the Earth
/// whose attitude turns, 2026-03-31, inside the EOP excerpt of 2025 and the binary PCK). Without the setting, the public
/// searches are CSPICE's calls bit for bit, and a frame of the library given in the options runs the library's search.
/// </summary>
[Collection(nameof(EarthOrientationCollection))]
public class EarthOrientationSearchTests : IClassFixture<FieldOfViewReferenceKernels>
{
    // Twice the worst over Linux x64, Windows x64 and macOS arm64 (CI run 50106474510, 2026-12-17), the same on the three: occultation 5.0e-7 s (Any; Full and Partial 2.0e-7 s),
    // field of view 1.4e-6 s (LT; NONE 2.0e-7 s), at the 1 µs convergence of both searches; the geodetic latitude 7.4e-5 s,
    // the ITRS 0.27 m from ITRF93 (about 4e-8 rad of the pole) over a latitude rate of about 1e-3 rad/s
    private const double OccultationLimit = 1.0e-6;
    private const double FieldOfViewLimit = 2.8e-6;
    private const double CoordinateLimit = 1.5e-4;

    private const int FovLeoId = -470101;
    private const int CircleId = -470101001;

    private static readonly TimeSpan Step = TimeSpan.FromSeconds(60.0);

    private readonly ITestOutputHelper _output;
    private readonly JsonElement _root;

    public EarthOrientationSearchTests(FieldOfViewReferenceKernels kernels, ITestOutputHelper output)
    {
        _output = output;
        _root = kernels.Root;
    }

    private TimeSystem.Time Epoch => TimeSystem.Time.CreateTdb(_root.GetProperty("epoch").GetDouble());

    private Window SearchWindow
    {
        get
        {
            var window = _root.GetProperty("window");
            return new Window(TimeSystem.Time.CreateTdb(window[0].GetDouble()), TimeSystem.Time.CreateTdb(window[1].GetDouble()));
        }
    }

    // FOVLEO from its kernels, with the circle of 0.4 rad of its instrument kernel (the definition the harness wrote)
    private Spacecraft FovLeo()
    {
        var spacecraft = new Spacecraft(FovLeoId, "FOVLEO", Epoch, 1000.0, 3000.0, new Clock("FOVLEO_CLK", 65536));
        var instrument = _root.GetProperty("instruments").EnumerateArray().First(x => x.GetProperty("id").GetInt32() == CircleId);
        Assert.Equal("CIRCLE", instrument.GetProperty("shape").GetString());
        spacecraft.AddCircularInstrument(instrument.GetProperty("name").GetString(), instrument.GetProperty("refAngle").GetDouble(),
            Vector(instrument.GetProperty("boresight")), Vector(instrument.GetProperty("refVector")), Vector(instrument.GetProperty("orientation")),
            naifId: CircleId, model: "fov_reference");
        return spacecraft;
    }

    private static Vector3 Vector(JsonElement element) => new(element[0].GetDouble(), element[1].GetDouble(), element[2].GetDouble());

    private static IReadOnlyList<Window> Timed(Func<IReadOnlyList<Window>> search, out double milliseconds)
    {
        var watch = Stopwatch.StartNew();
        var windows = search();
        watch.Stop();
        milliseconds = watch.Elapsed.TotalMilliseconds;
        return windows;
    }

    // The largest difference between the ends of two lists of windows of the same count, in TDB seconds
    private static double WorstEdge(IReadOnlyList<Window> actual, IReadOnlyList<Window> expected)
    {
        Assert.Equal(expected.Count, actual.Count);
        double worst = 0.0;
        for (int i = 0; i < expected.Count; i++)
        {
            worst = System.Math.Max(worst, System.Math.Abs((actual[i].StartDate.ToTdb() - expected[i].StartDate.ToTdb()).TotalSeconds));
            worst = System.Math.Max(worst, System.Math.Abs((actual[i].EndDate.ToTdb() - expected[i].EndDate.ToTdb()).TotalSeconds));
        }

        return worst;
    }

    private static void AssertExact(IReadOnlyList<Window> expected, IReadOnlyList<Window> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            LabelAssert.Equal(expected[i], actual[i]);
        }
    }

    [Theory]
    [InlineData(OccultationType.Any)]
    [InlineData(OccultationType.Full)]
    [InlineData(OccultationType.Partial)]
    public void Occultation_OfTheSunByTheEarth_IsTheLibrarysSearchInTheItrs(OccultationType type)
    {
        var observer = FovLeo();
        var sun = new CelestialBody(Stars.Sun);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        // The partial phases last seconds in LEO: gfoclt finds the windows longer than its step
        var step = type == OccultationType.Partial ? TimeSpan.FromSeconds(2.0) : Step;
        var options = new OccultationSearchOptions { Step = step, OccultationType = type };

        // CSPICE's gfoclt in ITRF93, the search before the setting
        var cspice = Timed(() => observer.FindOccultationWindows(SearchWindow, sun, earth, options), out double cspiceMs);
        Assert.NotEmpty(cspice);
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        Assert.IsType<ItrsFrame>(earth.Frame);
        var managed = Timed(() => observer.FindOccultationWindows(SearchWindow, sun, earth, options), out double managedMs);

        // The library's search: the windows of its managed search, bit for bit
        AssertExact(OccultationSearch.Managed(SearchWindow, observer, sun, ShapeType.Ellipsoid, earth, ShapeType.Ellipsoid, type, Aberration.None, step, options),
            managed);
        double worst = WorstEdge(managed, cspice);
        _output.WriteLine($"MEASURE #994 occultation {type} of the Sun by the Earth from FOVLEO, {cspice.Count} windows: |managed in the ITRS - gfoclt in ITRF93| " +
                          $"{worst:E2} s; cost gfoclt {cspiceMs:F1} ms, managed {managedMs:F1} ms");
        Assert.True(worst < OccultationLimit, $"{worst:E2} s");
    }

    [Theory]
    [InlineData(Aberration.None)]
    [InlineData(Aberration.LT)]
    public void FieldOfView_OfTheEarthsEllipsoid_IsTheLibrarysSearchInTheItrs(Aberration aberration)
    {
        var instrument = FovLeo().Instruments.Single();
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var options = new FieldOfViewSearchOptions { Step = Step, Aberration = aberration, TargetShape = ShapeType.Ellipsoid };

        // CSPICE's gftfov in ITRF93, the search before the setting
        var cspice = Timed(() => instrument.FindFieldOfViewWindows(SearchWindow, earth, options), out double cspiceMs);
        Assert.NotEmpty(cspice);
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var managed = Timed(() => instrument.FindFieldOfViewWindows(SearchWindow, earth, options), out double managedMs);

        AssertExact(FieldOfViewSearch.Managed(instrument, SearchWindow, earth, ShapeType.Ellipsoid, earth.Frame, aberration, Step), managed);
        double worst = WorstEdge(managed, cspice);
        _output.WriteLine($"MEASURE #994 field of view {CircleId} on the Earth's ellipsoid {aberration}, {cspice.Count} windows: |managed in the ITRS - gftfov in ITRF93| " +
                          $"{worst:E2} s; cost gftfov {cspiceMs:F1} ms, managed {managedMs:F1} ms");
        Assert.True(worst < FieldOfViewLimit, $"{worst:E2} s");
    }

    [Fact]
    public void FieldOfView_OfTheEarthAsAPoint_StaysCspicesWithTheSetting()
    {
        var instrument = FovLeo().Instruments.Single();
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var options = new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Point };

        // A point target reads no frame: gftfov, handed the frame of the search as before
        var windows = instrument.FindFieldOfViewWindows(SearchWindow, earth, options);
        Assert.NotEmpty(windows);
        AssertExact(SpiceApi.Instance.FindWindowsInFieldOfViewConstraint(SearchWindow, FovLeoId, CircleId, earth.NaifId, earth.Frame, ShapeType.Point,
            Aberration.LT, Step), windows);
        // A convergence tolerance is still refused there, as on every CSPICE search
        Assert.Throws<ArgumentException>(() => instrument.FindFieldOfViewWindows(SearchWindow, earth, options with { ConvergenceTolerance = TimeSpan.FromTicks(10) }));
    }

    [Fact]
    public void GeodeticLatitude_InTheEarthsFrame_IsTheLibrarysSearchInTheItrs()
    {
        var observer = new CelestialBody(PlanetsAndMoons.Earth);
        var target = FovLeo();
        // On the shape of the Earth, the radii gfposc reads: the Earth's default datum, WGS84 since #995, CSPICE cannot take
        var options = new WindowSearchOptions { Step = Step, Datum = ReferenceEllipsoid.Of(observer) };

        // CSPICE's gfposc in ITRF93, the search before the setting
        var cspice = Timed(() => observer.FindCoordinateWindows(SearchWindow, target, observer.Frame, CoordinateSystem.Geodetic, Coordinate.Latitude,
            RelationalOperator.GreaterThan, 0.3, options), out double cspiceMs);
        Assert.NotEmpty(cspice);
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var managed = Timed(() => observer.FindCoordinateWindows(SearchWindow, target, observer.Frame, CoordinateSystem.Geodetic, Coordinate.Latitude,
            RelationalOperator.GreaterThan, 0.3, options), out double managedMs);

        // The library's search, which a convergence tolerance does not refuse
        AssertExact(managed, observer.FindCoordinateWindows(SearchWindow, target, observer.Frame, CoordinateSystem.Geodetic, Coordinate.Latitude,
            RelationalOperator.GreaterThan, 0.3, options with { ConvergenceTolerance = TimeSpan.FromTicks(10) }));
        double worst = WorstEdge(managed, cspice);
        _output.WriteLine($"MEASURE #994 geodetic latitude > 0.3 rad of FOVLEO from the Earth, {cspice.Count} windows: |managed in the ITRS - gfposc in ITRF93| " +
                          $"{worst:E2} s; cost gfposc {cspiceMs:F1} ms, managed {managedMs:F1} ms");
        Assert.True(worst < CoordinateLimit, $"{worst:E2} s");
    }

    [Fact]
    public void WithoutTheSetting_TheSearchesAreCspicesCallsBitForBit()
    {
        Assert.Null(Configuration.Instance.EarthOrientationParameters);
        var observer = FovLeo();
        var instrument = observer.Instruments.Single();
        var sun = new CelestialBody(Stars.Sun);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        Assert.Equal("ITRF93", earth.Frame.Name);

        AssertExact(SpiceApi.Instance.FindWindowsOnOccultationConstraint(SearchWindow, FovLeoId, sun.NaifId, ShapeType.Ellipsoid, earth.NaifId,
                ShapeType.Ellipsoid, OccultationType.Any, Aberration.None, Step),
            observer.FindOccultationWindows(SearchWindow, sun, earth, new OccultationSearchOptions { Step = Step }));
        AssertExact(SpiceApi.Instance.FindWindowsInFieldOfViewConstraint(SearchWindow, FovLeoId, CircleId, earth.NaifId, earth.Frame, ShapeType.Ellipsoid,
                Aberration.LT, Step),
            instrument.FindFieldOfViewWindows(SearchWindow, earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT }));
        AssertExact(SpiceApi.Instance.FindWindowsOnCoordinateConstraint(SearchWindow, earth.NaifId, FovLeoId, earth.Frame, CoordinateSystem.Geodetic,
                Coordinate.Latitude, RelationalOperator.GreaterThan, 0.3, 0.0, Aberration.None, Step),
            earth.FindCoordinateWindows(SearchWindow, observer, earth.Frame, CoordinateSystem.Geodetic, Coordinate.Latitude, RelationalOperator.GreaterThan,
                0.3, new WindowSearchOptions { Step = Step, Datum = ReferenceEllipsoid.Of(earth) }));

        // CSPICE's checks of its path are unchanged: a convergence tolerance and a missing step throw
        Assert.Throws<ArgumentException>(() => observer.FindOccultationWindows(SearchWindow, sun, earth,
            new OccultationSearchOptions { Step = Step, ConvergenceTolerance = TimeSpan.FromTicks(10) }));
        Assert.Throws<ArgumentException>(() => observer.FindOccultationWindows(SearchWindow, sun, earth, new OccultationSearchOptions()));
        Assert.Throws<ArgumentException>(() => instrument.FindFieldOfViewWindows(SearchWindow, earth,
            new FieldOfViewSearchOptions { Step = Step, ConvergenceTolerance = TimeSpan.FromTicks(10) }));
    }

    [Fact]
    public void WithoutTheSetting_AnItrsFrameOfTheOptions_RunsTheLibrarysSearch()
    {
        Assert.Null(Configuration.Instance.EarthOrientationParameters);
        var observer = FovLeo();
        var instrument = observer.Instruments.Single();
        var sun = new CelestialBody(Stars.Sun);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var itrs = new ItrsFrame(EarthOrientation.From2025.Value);

        // The front body's ellipsoid in the ITRS (ArgumentException (options) from gfoclt before #994)
        var front = new OccultationSearchOptions { Step = Step, FrontFrame = itrs };
        var frontWindows = observer.FindOccultationWindows(SearchWindow, sun, earth, front);
        Assert.NotEmpty(frontWindows);
        AssertExact(OccultationSearch.Managed(SearchWindow, observer, sun, ShapeType.Ellipsoid, earth, ShapeType.Ellipsoid, OccultationType.Any,
            Aberration.None, Step, front), frontWindows);
        // The same windows as with the setting, whose Earth is oriented by the ITRS of the same parameters
        using (EarthOrientation.Set(EarthOrientation.From2025.Value))
        {
            AssertExact(frontWindows, observer.FindOccultationWindows(SearchWindow, sun, earth, new OccultationSearchOptions { Step = Step }));
        }

        // The target's ellipsoid in the ITRS: the Earth behind the Moon, which a step is still required for on the library's search
        var back = new OccultationSearchOptions { Step = TimeSpan.FromMinutes(10.0), TargetFrame = itrs, OccultationType = OccultationType.None };
        AssertExact(OccultationSearch.Managed(SearchWindow, observer, earth, ShapeType.Ellipsoid, moon, ShapeType.Ellipsoid, OccultationType.None,
            Aberration.None, back.Step!.Value, back), observer.FindOccultationWindows(SearchWindow, earth, moon, back));
        Assert.Throws<ArgumentException>(() => observer.FindOccultationWindows(SearchWindow, earth, moon, back with { Step = null }));

        // The field of view on the Earth's ellipsoid in the ITRS (ArgumentException (options) from gftfov before #994)
        var fov = new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetFrame = itrs };
        var fovWindows = instrument.FindFieldOfViewWindows(SearchWindow, earth, fov);
        Assert.NotEmpty(fovWindows);
        AssertExact(FieldOfViewSearch.Managed(instrument, SearchWindow, earth, ShapeType.Ellipsoid, itrs, Aberration.LT, Step), fovWindows);
        // which takes a convergence tolerance, as the library's search does
        AssertExact(fovWindows, instrument.FindFieldOfViewWindows(SearchWindow, earth, fov with { ConvergenceTolerance = TimeSpan.FromTicks(10) }));
    }
}
