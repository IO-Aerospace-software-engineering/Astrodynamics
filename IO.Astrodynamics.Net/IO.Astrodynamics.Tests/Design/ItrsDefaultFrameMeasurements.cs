// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Occultation;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Window = IO.Astrodynamics.TimeSystem.Window;

namespace IO.Astrodynamics.Tests.Design;

/// <summary>A fact of the design of #994, run only when <c>IO_ASTRODYNAMICS_DESIGN_994</c> is 1: a measurement, no assertion.</summary>
public sealed class Design994FactAttribute : FactAttribute
{
    public Design994FactAttribute()
    {
        Skip = Environment.GetEnvironmentVariable("IO_ASTRODYNAMICS_DESIGN_994") == "1"
            ? null
            : "Design of #994: set IO_ASTRODYNAMICS_DESIGN_994=1 to run the measurements.";
    }
}

/// <summary>
/// The measurements of the design of #994 (the ITRS as the default Earth-fixed frame): the cost of the managed ITRS
/// against SPICE's ITRF93 on the orientation grid of a propagation and on a LEO day with EGM2008 and NRLMSISE-00, the
/// difference of the trajectories, and the cost and the windows of the CSPICE searches that would move to the managed ones.
/// Not an implementation: the Earth is given an <see cref="ItrsFrame"/> by reflection, as a default would give it. The EOP
/// file is <c>IO_ASTRODYNAMICS_EOP_FILE</c> (a whole <c>finals2000A.all</c>) or the committed excerpt from 2025-01.
/// </summary>
[Trait("Category", "Design")]
public class ItrsDefaultFrameMeasurements
{
    private readonly ITestOutputHelper _output;

    public ItrsDefaultFrameMeasurements(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static IersEarthOrientationParameters Eop => IersEarthOrientationParameters.Load(
        Environment.GetEnvironmentVariable("IO_ASTRODYNAMICS_EOP_FILE") is { Length: > 0 } path ? path : "Data/Eop/finals2000A_2025-01_end.all");

    // 2025-06-01 TDB: inside the committed EOP excerpt and the committed earth_latest_high_prec.bpc (to 2026-05-11)
    private static readonly TimeSystem.Time LeoEpoch = new(2025, 6, 1, 0, 0, 0, TimeScale.TDB);

    private static void SetFrame(CelestialBody body, Frames.Frame frame) =>
        typeof(CelestialBody).GetField("_frame", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(body, frame);

    private void Write(string line) => _output.WriteLine("MEASURE " + line);

    private static double Angle(IO.Astrodynamics.Math.Quaternion a, IO.Astrodynamics.Math.Quaternion b)
    {
        var d = a * b.Conjugate();
        // 2 asin |v|: acos of a scalar part near 1 resolves no better than 4e-8 rad
        double v = System.Math.Sqrt(d.VectorPart.X * d.VectorPart.X + d.VectorPart.Y * d.VectorPart.Y + d.VectorPart.Z * d.VectorPart.Z);
        return 2.0 * System.Math.Asin(System.Math.Min(1.0, v));
    }

    [Design994Fact]
    public void OrientationGrid_ItrsAgainstItrf93()
    {
        // The 1441 points of the 60 s grid of a day, as the orientation cache of a propagation reads them
        var eop = Eop;
        var itrs = new ItrsFrame(eop);
        var epochs = Enumerable.Range(0, 1441).Select(i => LeoEpoch.AddSeconds(60.0 * i)).ToArray();
        var rotations = new IO.Astrodynamics.Math.Quaternion[epochs.Length];
        var rates = new IO.Astrodynamics.Math.Vector3[epochs.Length];

        double Best(Action a)
        {
            double best = double.MaxValue;
            for (int k = 0; k < 7; k++)
            {
                var sw = Stopwatch.StartNew();
                a();
                best = System.Math.Min(best, sw.Elapsed.TotalMilliseconds);
            }

            return best;
        }

        double batched = Best(() => Assert.True(SpiceApi.Instance.TryReadOrientationPoints(epochs, Frames.Frame.ITRF93, rotations, rates)));
        double pointwiseSpice = Best(() =>
        {
            foreach (var e in epochs) Frames.Frame.ITRF93.GetStateOrientationToIcrf(e);
        });
        StateOrientation[] managed = null;
        double pointwiseItrs = Best(() => managed = epochs.Select(e => itrs.GetStateOrientationToIcrf(e)).ToArray());
        double tirs = Best(() =>
        {
            var t = new TirsFrame(eop);
            foreach (var e in epochs) t.GetStateOrientationToIcrf(e);
        });

        double maxAngle = 0.0, maxRate = 0.0, minAngle = double.MaxValue;
        for (int i = 0; i < epochs.Length; i++)
        {
            minAngle = System.Math.Min(minAngle, Angle(managed[i].Rotation, rotations[i]));
            maxAngle = System.Math.Max(maxAngle, Angle(managed[i].Rotation, rotations[i]));
            maxRate = System.Math.Max(maxRate, (managed[i].AngularVelocity - rates[i]).Magnitude());
        }

        // The ITRS against ITRF93 over the span of the bpc's data, every 6 h 17 min (all times of day), with the EOP given
        double sweepMax = 0.0;
        var sweepStart = new TimeSystem.Time(2016, 12, 2, 0, 0, 0, TimeScale.UTC);
        var sweepEnd = new TimeSystem.Time(2026, 2, 10, 0, 0, 0, TimeScale.UTC);
        int count = 0;
        if (eop.Coverage.StartDate <= sweepStart)
        {
            for (var t = sweepStart; t < sweepEnd; t = t.AddSeconds(22620.0))
            {
                var a = itrs.GetStateOrientationToIcrf(t).Rotation;
                var b = Frames.Frame.ITRF93.GetStateOrientationToIcrf(t).Rotation;
                sweepMax = System.Math.Max(sweepMax, Angle(a, b));
                count++;
            }

            Write($"sweep 2016-12-02 to 2026-02-10, {count} epochs every 6 h 17 min: ITRS vs ITRF93 at most {sweepMax * 6378137.0:F3} m at the equator");
        }

        Write($"grid 1441 points: ITRF93 batched {batched:F2} ms ({1000 * batched / 1441:F2} us/pt), ITRF93 per point {pointwiseSpice:F2} ms, " +
              $"ITRS per point {pointwiseItrs:F2} ms ({1000 * pointwiseItrs / 1441:F2} us/pt), TIRS(eop) {tirs:F2} ms");
        Write($"grid ITRS vs ITRF93 over the day: angle {minAngle * 6378137.0:F3} to {maxAngle * 6378137.0:F3} m at the equator, max |dw| {maxRate:E3} rad/s");
    }

    private (StateVector end, double buildMs, double runMs, PropagationSolution solution) PropagateLeoDay(Frames.Frame earthFrame, int degree)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, LeoEpoch,
            GeopotentialModelParameters.Egm2008(degree), new Nrlmsise00Model(SpaceWeather.Nominal));
        if (earthFrame != null) SetFrame(earth, earthFrame);
        double r0 = 6778137.0;
        double v0 = System.Math.Sqrt(earth.GM / r0);
        var orbit = new StateVector(new IO.Astrodynamics.Math.Vector3(r0, 0.0, 0.0), new IO.Astrodynamics.Math.Vector3(0.0, v0 * System.Math.Cos(0.9), v0 * System.Math.Sin(0.9)),
            earth, LeoEpoch, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-994, "LEO994", 100.0, orbit, sectionalArea: 10.0, dragCoefficient: 2.2);
        var window = new Window(LeoEpoch, TimeSpan.FromDays(1.0));
        var options = new PropagationOptions
        {
            ThirdBodies = [earth, PlanetsAndMoons.MoonBody, Stars.SunBody],
            AtmosphericDrag = true,
            CovariancePropagation = CovariancePropagationOptions.None
        };
        var sw = Stopwatch.StartNew();
        var propagator = new CentralBodyPropagator(window, spacecraft, options);
        double build = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        var solution = propagator.Propagate();
        double run = sw.Elapsed.TotalMilliseconds;
        return (solution.GetStateVector(window.EndDate), build, run, solution);
    }

    [Design994Fact]
    public void LeoDay_Egm2008_Nrlmsise_ItrsAgainstItrf93()
    {
        var eop = Eop;
        foreach (int degree in new[] { 10, 70 })
        {
            // warm-up of both paths, then best of 3
            PropagateLeoDay(null, degree);
            PropagateLeoDay(new ItrsFrame(eop), degree);
            var spice = Enumerable.Range(0, 5).Select(_ => PropagateLeoDay(null, degree)).ToArray();
            var itrs = Enumerable.Range(0, 5).Select(_ => PropagateLeoDay(new ItrsFrame(eop), degree)).ToArray();
            Write($"LEO day EGM2008 {degree}x{degree} + NRLMSISE-00 + Moon/Sun, RK7(8) 1e-9: ITRF93 build {spice.Min(x => x.buildMs):F1} ms run {spice.Min(x => x.runMs):F1} ms; " +
                  $"ITRS build {itrs.Min(x => x.buildMs):F1} ms run {itrs.Min(x => x.runMs):F1} ms; steps {spice[0].solution.Segments.Sum(s => s.Steps.Count)} / {itrs[0].solution.Segments.Sum(s => s.Steps.Count)}");
            double dr = (spice[0].end.Position - itrs[0].end.Position).Magnitude();
            double maxDr = 0.0;
            var w = new Window(LeoEpoch, TimeSpan.FromDays(1.0));
            foreach (var t in w.Sample(TimeSpan.FromMinutes(10.0), includeEnd: true))
            {
                maxDr = System.Math.Max(maxDr, (spice[0].solution.GetStateVector(t).Position - itrs[0].solution.GetStateVector(t).Position).Magnitude());
            }

            Write($"LEO day EGM2008 {degree}x{degree}: |r_ITRF93 - r_ITRS| at the end {dr:F4} m, largest every 10 min {maxDr:F4} m");
        }
    }

    // The two-body LEO of KernelWindowSearchTests (kernel_search_leo.bsp, -67801), 2024-03-01 TDB, a day
    private static readonly FileInfo LeoSpkPath = new("Data/GeometryReference/kernel_search_leo.bsp");
    private static readonly Window LeoWindow = new(TimeSystem.Time.CreateTdb(762523200.0), TimeSystem.Time.CreateTdb(762609600.0));

    private static (IReadOnlyList<Window> windows, double ms) Timed(Func<IReadOnlyList<Window>> search)
    {
        search();
        double best = double.MaxValue;
        IReadOnlyList<Window> result = null;
        for (int k = 0; k < 3; k++)
        {
            var sw = Stopwatch.StartNew();
            result = search();
            best = System.Math.Min(best, sw.Elapsed.TotalMilliseconds);
        }

        return (result, best);
    }

    private void Compare(string label, (IReadOnlyList<Window> windows, double ms) spice, (IReadOnlyList<Window> windows, double ms) managed)
    {
        double worst = 0.0;
        int n = System.Math.Min(spice.windows.Count, managed.windows.Count);
        for (int i = 0; i < n; i++)
        {
            worst = System.Math.Max(worst, System.Math.Abs((spice.windows[i].StartDate - managed.windows[i].StartDate).TotalSeconds));
            worst = System.Math.Max(worst, System.Math.Abs((spice.windows[i].EndDate - managed.windows[i].EndDate).TotalSeconds));
        }

        Write($"{label}: CSPICE ITRF93 {spice.windows.Count} windows {spice.ms:F1} ms; managed ITRS {managed.windows.Count} windows {managed.ms:F1} ms " +
              $"({managed.ms / spice.ms:F1}x); largest end difference {worst:E3} s");
    }

    [Design994Fact]
    public void Searches_CspiceItrf93AgainstManagedItrs()
    {
        var itrs = new ItrsFrame(Eop);
        SpiceApi.Instance.LoadKernels(LeoSpkPath);
        try
        {
            var leo = new Spacecraft(-67801, "LEO994SPK", epoch: LeoWindow.StartDate);
            var earth = new CelestialBody(PlanetsAndMoons.Earth);
            var sun = new CelestialBody(10);
            var step = new WindowSearchOptions { Step = TimeSpan.FromMinutes(5.0) };

            // gfposc: geodetic latitude of the LEO above 45 deg (the ground track), and geodetic longitude in [0, 0.5] rad
            Compare("coordinate GEODETIC latitude > 45 deg, 1 day, step 5 min",
                Timed(() => earth.FindCoordinateWindows(LeoWindow, leo, Frames.Frame.ITRF93, CoordinateSystem.Geodetic, Coordinate.Latitude,
                    RelationalOperator.GreaterThan, 45.0 * IO.Astrodynamics.Constants.Deg2Rad, step)),
                Timed(() => earth.FindCoordinateWindows(LeoWindow, leo, itrs, CoordinateSystem.Geodetic, Coordinate.Latitude,
                    RelationalOperator.GreaterThan, 45.0 * IO.Astrodynamics.Constants.Deg2Rad, step)));
            Compare("coordinate GEODETIC longitude > 0.5 rad, 1 day, step 5 min",
                Timed(() => earth.FindCoordinateWindows(LeoWindow, leo, Frames.Frame.ITRF93, CoordinateSystem.Geodetic, Coordinate.Longitude,
                    RelationalOperator.GreaterThan, 0.5, step)),
                Timed(() => earth.FindCoordinateWindows(LeoWindow, leo, itrs, CoordinateSystem.Geodetic, Coordinate.Longitude,
                    RelationalOperator.GreaterThan, 0.5, step)));
            Compare("coordinate GEODETIC altitude < 422 km, 1 day, step 5 min",
                Timed(() => earth.FindCoordinateWindows(LeoWindow, leo, Frames.Frame.ITRF93, CoordinateSystem.Geodetic, Coordinate.Altitude,
                    RelationalOperator.LessThan, 422000.0, step)),
                Timed(() => earth.FindCoordinateWindows(LeoWindow, leo, itrs, CoordinateSystem.Geodetic, Coordinate.Altitude,
                    RelationalOperator.LessThan, 422000.0, step)));

            // gfoclt: the Sun behind the Earth's ellipsoid seen from the LEO (eclipses), CSPICE in ITRF93, the managed search in the ITRS
            var occultation = new OccultationSearchOptions
            {
                Step = TimeSpan.FromMinutes(1.0), TargetShape = ShapeType.Ellipsoid, FrontShape = ShapeType.Ellipsoid,
                OccultationType = OccultationType.Any, Aberration = Aberration.None
            };
            Compare("occultation Sun by Earth (ellipsoids) from the LEO, ANY, 1 day, step 1 min",
                Timed(() => leo.FindOccultationWindows(LeoWindow, sun, earth, occultation)),
                Timed(() => OccultationSearch.Managed(LeoWindow, leo, sun, ShapeType.Ellipsoid, earth, ShapeType.Ellipsoid, OccultationType.Any,
                    Aberration.None, TimeSpan.FromMinutes(1.0), occultation with { FrontFrame = itrs })));
            Compare("occultation Sun by Earth: CSPICE ITRF93 against managed ITRF93 (the managed search alone)",
                Timed(() => leo.FindOccultationWindows(LeoWindow, sun, earth, occultation)),
                Timed(() => OccultationSearch.Managed(LeoWindow, leo, sun, ShapeType.Ellipsoid, earth, ShapeType.Ellipsoid, OccultationType.Any,
                    Aberration.None, TimeSpan.FromMinutes(1.0), occultation)));
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(LeoSpkPath);
        }
    }

    [Design994Fact]
    public void FieldOfView_CspiceItrf93AgainstManagedItrs()
    {
        // tools/fov_reference: FOVLEO (-470101) and its instruments against the Earth's ellipsoid, 3 h from 828273600 TDB
        var itrs = new ItrsFrame(Eop);
        var path = new DirectoryInfo("Data/FieldOfViewReference");
        SpiceApi.Instance.LoadKernels(path);
        try
        {
            var window = new Window(TimeSystem.Time.CreateTdb(828273600.0), TimeSystem.Time.CreateTdb(828284400.0));
            var spacecraft = new Spacecraft(-470101, "FOVLEO", window.StartDate, 1000.0, 3000.0, new Clock("FOVLEO_CLK", 65536));
            var circle = spacecraft.AddCircularInstrument("CIRCLE1", 0.4, IO.Astrodynamics.Math.Vector3.VectorX, IO.Astrodynamics.Math.Vector3.VectorZ,
                IO.Astrodynamics.Math.Vector3.Zero, naifId: -470101001, model: "fov_reference");
            var narrow = spacecraft.AddEllipticalInstrument("ELLIPSE4", 0.3, 0.003, IO.Astrodynamics.Math.Vector3.VectorX, IO.Astrodynamics.Math.Vector3.VectorZ,
                IO.Astrodynamics.Math.Vector3.Zero, naifId: -470101004, model: "fov_reference");
            var earth = new CelestialBody(PlanetsAndMoons.Earth);
            foreach (var (instrument, aberration) in new (Instrument, Aberration)[] { (circle, Aberration.None), (circle, Aberration.LT), (narrow, Aberration.None) })
            {
                var options = new FieldOfViewSearchOptions
                    { Step = TimeSpan.FromSeconds(60.0), TargetShape = ShapeType.Ellipsoid, TargetFrame = Frames.Frame.ITRF93, Aberration = aberration };
                Compare($"field of view {instrument.Name} on the Earth's ellipsoid, {aberration}, 3 h, step 60 s",
                    Timed(() => instrument.FindFieldOfViewWindows(window, earth, options)),
                    Timed(() => FieldOfViewSearch.Managed(instrument, window, earth, ShapeType.Ellipsoid, itrs, aberration, TimeSpan.FromSeconds(60.0))));
            }
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(path);
        }
    }
}
