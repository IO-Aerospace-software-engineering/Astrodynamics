// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Physics;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The field at a spacecraft, a site or a body (#1001): the model at the object's geometric position relative to the Earth
/// in the Earth's frame, on every kind of trajectory, and the windows of its magnitude (the South Atlantic Anomaly)
/// against a dense sampling of the same quantity.
/// </summary>
public class MagneticFieldsTests
{
    private static readonly Tle Iss = new("ISS", "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
        "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

    private readonly ITestOutputHelper _output;

    public MagneticFieldsTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static GeomagneticModel Model => GeomagneticModelTests.Model;

    // The field of the model at the position read in the Earth's frame, as the extension reads it
    private static void AssertModelAtPosition(ILocalizable localizable, Time epoch, MagneticField field)
    {
        var earth = PlanetsAndMoons.EarthBody;
        var position = localizable.GetEphemeris(epoch, earth, earth.Frame, Aberration.None).Position;
        var expected = Model.GetField(position, epoch);
        Assert.Equal(expected.Vector, field.Vector);
        Assert.Equal(expected.North, field.North);
        Assert.Equal(expected.Down, field.Down);
        Assert.Equal(position, field.Position);
        LabelAssert.Equal(epoch, field.Epoch);
    }

    [Fact]
    public void Spacecraft_OfEveryTrajectory()
    {
        var start = Iss.Epoch.ToTdb();
        var window = new Window(start, start.AddSeconds(600.0));
        var epoch = start.AddSeconds(321.5);

        // SGP4
        var tle = new Spacecraft(-10011, "MAG10011", 1000.0, Iss);
        AssertModelAtPosition(tle, epoch, tle.GetMagneticField(epoch, Model));

        // RK7(8) and Velocity-Verlet
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, start);
        var orbit = new KeplerianElements(6778137.0, 0.001, 0.9, 0.4, 1.1, 0.3, earth, start, Frame.ICRF).ToStateVector();
        var rk = new Spacecraft(-10012, "MAG10012", 1000.0, orbit);
        rk.Propagate(window, new PropagationOptions());
        AssertModelAtPosition(rk, epoch, rk.GetMagneticField(epoch, Model));
        var vv = new Spacecraft(-10013, "MAG10013", 1000.0, orbit);
        vv.Propagate(window, new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(5.0) } });
        AssertModelAtPosition(vv, epoch, vv.GetMagneticField(epoch, Model));

        // An unpropagated spacecraft of a state in another frame (its two-body motion), read in the Earth's frame
        var twoBody = new Spacecraft(-10014, "MAG10014", 1000.0, orbit.ToFrame(Frame.ECLIPJ2000));
        AssertModelAtPosition(twoBody, epoch, twoBody.GetMagneticField(epoch, Model));

        // A propagated spacecraft outside its trajectory: the read's exception
        Assert.Throws<InvalidOperationException>(() => rk.GetMagneticField(start.AddSeconds(7200.0), Model));
    }

    [Fact]
    public void Sites_FromCoordinatesAndFromTheKernels()
    {
        var epoch = new Time(2025, 6, 1, 12, 0, 0, TimeScale.TDB);
        var earth = PlanetsAndMoons.EarthBody;
        var coordinates = new Planetodetic(0.0409, 0.8527, 35.0, ReferenceEllipsoid.Wgs84);
        var site = new Site(13001, "MAGSITE", earth, coordinates);
        var field = site.GetMagneticField(epoch, Model);
        AssertModelAtPosition(site, epoch, field);

        // The site's position is the point of its coordinates: the field equals the model at those coordinates to the
        // rounding of the conversions
        var atCoordinates = Model.GetField(coordinates, epoch);
        Assert.True((atCoordinates.Vector - field.Vector).Magnitude() < 1e-18, $"{(atCoordinates.Vector - field.Vector).Magnitude():R}");

        var dss13 = new Site(GroundStations.Dss13, earth);
        AssertModelAtPosition(dss13, epoch, dss13.GetMagneticField(epoch, Model));
    }

    [Fact]
    public void Datum_OfTheComponents()
    {
        var epoch = new Time(2025, 6, 1, 12, 0, 0, TimeScale.TDB);
        var spacecraft = new Spacecraft(-10015, "MAG10015", 1000.0, Iss);
        var pck = ReferenceEllipsoid.Of(PlanetsAndMoons.EarthBody);
        var byDefault = spacecraft.GetMagneticField(epoch, Model);
        var onPck = spacecraft.GetMagneticField(epoch, Model, pck);
        Assert.Equal(ReferenceEllipsoid.Wgs84, byDefault.Coordinates.Datum);
        Assert.Equal(pck, onPck.Coordinates.Datum);
        Assert.Equal(byDefault.Vector, onPck.Vector);
    }

    [Fact]
    public void Window_SamplesWithItsEnd()
    {
        var start = Iss.Epoch.ToTdb();
        var window = new Window(start, start.AddSeconds(1000.0));
        var spacecraft = new Spacecraft(-10016, "MAG10016", 1000.0, Iss);
        var step = TimeSpan.FromSeconds(300.0);
        var fields = spacecraft.GetMagneticField(window, step, Model);
        var epochs = window.Sample(step, includeEnd: true).ToArray();
        Assert.Equal(epochs.Length, fields.Count);
        Assert.Equal(5, fields.Count);
        for (int i = 0; i < epochs.Length; i++)
        {
            LabelAssert.Equal(epochs[i], fields[i].Epoch);
            Assert.Equal(spacecraft.GetMagneticField(epochs[i], Model).Vector, fields[i].Vector);
        }

        LabelAssert.Equal(window.EndDate, fields[^1].Epoch);
        Assert.Equal("step", Assert.Throws<ArgumentOutOfRangeException>(() => spacecraft.GetMagneticField(window, TimeSpan.Zero, Model)).ParamName);
        Assert.Equal("model", Assert.Throws<ArgumentNullException>(() => spacecraft.GetMagneticField(window, step, null)).ParamName);
        Assert.Equal("localizable", Assert.Throws<ArgumentNullException>(() => ((ILocalizable)null).GetMagneticField(window, step, Model)).ParamName);
    }

    [Fact]
    public void Refusals()
    {
        var epoch = new Time(2025, 6, 1, 12, 0, 0, TimeScale.TDB);
        var spacecraft = new Spacecraft(-10017, "MAG10017", 1000.0, Iss);
        Assert.Equal("model", Assert.Throws<ArgumentNullException>(() => spacecraft.GetMagneticField(epoch, null)).ParamName);
        Assert.Equal("localizable", Assert.Throws<ArgumentNullException>(() => ((ILocalizable)null).GetMagneticField(epoch, Model)).ParamName);

        // The Earth itself, at the centre, and an epoch outside the coverage
        var centre = Assert.Throws<InvalidOperationException>(() => PlanetsAndMoons.EarthBody.GetMagneticField(epoch, Model));
        Assert.Contains("EARTH", centre.Message);
        Assert.Contains("IGRF-14", Assert.Throws<InvalidOperationException>(() => spacecraft.GetMagneticField(new Time(2031, 1, 1, TimeScale.TDB), Model)).Message);

        // Far from the Earth, the model's field of the internal sources: the Moon, a body of its own
        var atMoon = PlanetsAndMoons.MoonBody.GetMagneticField(epoch, Model);
        // The dipole at 60 Earth radii: B0 (a / r)³ √(1 + 3 sin² λ), 0.14 to 0.28 nT
        Assert.InRange(atMoon.Magnitude, 0.1e-9, 0.3e-9);
    }

    /// <summary>The windows below 23 µT along the ISS over 6 hours, at a step of 60 s, against the transitions of the same
    /// magnitude sampled every second and refined to 1 µs by bisection.</summary>
    [Fact]
    public void SouthAtlanticAnomaly_AgainstADenseSampling()
    {
        var start = Iss.Epoch.ToTdb();
        var window = new Window(start, start.AddHours(6.0));
        var spacecraft = new Spacecraft(-10018, "MAG10018", 1000.0, Iss);
        const double threshold = 23e-6;
        var windows = spacecraft.FindMagneticFieldWindows(window, RelationalOperator.LessThan, threshold, Model,
            new WindowSearchOptions { Step = TimeSpan.FromSeconds(60.0) });

        double F(Time t) => spacecraft.GetMagneticField(t, Model).Magnitude - threshold;
        var transitions = new List<Time>();
        var previous = start;
        double fPrevious = F(previous);
        for (int s = 1; s <= 21600; s++)
        {
            var t = start.AddSeconds(s);
            double f = F(t);
            if (System.Math.Sign(f) != System.Math.Sign(fPrevious))
            {
                Time a = previous, b = t;
                double fa = fPrevious;
                while ((b - a).TotalSeconds > 1e-7)
                {
                    var m = a.AddSeconds((b - a).TotalSeconds / 2.0);
                    double fm = F(m);
                    if (System.Math.Sign(fm) == System.Math.Sign(fa)) { a = m; fa = fm; } else { b = m; }
                }

                transitions.Add(a);
            }

            previous = t;
            fPrevious = f;
        }

        var ends = windows.SelectMany(w => new[] { w.StartDate, w.EndDate }).Where(t => t > start && t < window.EndDate).ToArray();
        _output.WriteLine($"{windows.Count} windows, {transitions.Count} transitions");
        Assert.True(windows.Count >= 2);
        Assert.Equal(transitions.Count, ends.Length);
        double worst = 0.0;
        for (int i = 0; i < ends.Length; i++)
        {
            worst = System.Math.Max(worst, System.Math.Abs((ends[i] - transitions[i]).TotalSeconds));
        }

        _output.WriteLine($"worst difference of a window end: {worst:R} s");
        // Twice the convergence tolerance of the search, 1 µs (2e-7 s measured on Linux)
        Assert.True(worst <= 2e-6, $"{worst:R} s");
        foreach (var w in windows)
        {
            Assert.True(F(w.StartDate.AddSeconds(w.Length.TotalSeconds / 2.0)) < 0.0);
            Assert.Equal(TimeScale.TDB, w.StartDate.Scale);
        }
    }

    /// <summary>The example of docs/reference/magnetic-field.md runs on the frozen IGRF-14 table.</summary>
    [Fact]
    public void DocumentationExample_Runs()
    {
        var start = Iss.Epoch.ToTdb();
        var spacecraft = new Spacecraft(-10020, "MAG10020", 1000.0, Iss);
        DocumentationPageSamples.Reference.MagneticFieldPage.Block01(spacecraft, start.AddSeconds(100.0),
            new Window(start, start.AddHours(2.0)), GeomagneticModelTests.CoefficientsPath);
    }

    [Fact]
    public void Search_Refusals()
    {
        var start = Iss.Epoch.ToTdb();
        var window = new Window(start, start.AddHours(1.0));
        var spacecraft = new Spacecraft(-10019, "MAG10019", 1000.0, Iss);
        var step = TimeSpan.FromSeconds(60.0);
        Assert.Equal("model", Assert.Throws<ArgumentNullException>(() =>
            spacecraft.FindMagneticFieldWindows(window, RelationalOperator.LessThan, 23e-6, null, new WindowSearchOptions { Step = step })).ParamName);
        Assert.Equal("observer", Assert.Throws<ArgumentNullException>(() =>
            ((ILocalizable)null).FindMagneticFieldWindows(window, RelationalOperator.LessThan, 23e-6, Model, new WindowSearchOptions { Step = step })).ParamName);
        Assert.Equal("options", Assert.Throws<ArgumentException>(() =>
            spacecraft.FindMagneticFieldWindows(window, RelationalOperator.LessThan, 23e-6, Model, new WindowSearchOptions { Step = step, Aberration = Aberration.LT })).ParamName);
        Assert.Equal("options", Assert.Throws<ArgumentException>(() =>
            spacecraft.FindMagneticFieldWindows(window, RelationalOperator.LessThan, 23e-6, Model,
                new WindowSearchOptions { Step = step, Datum = ReferenceEllipsoid.Wgs84 })).ParamName);
        Assert.Throws<ArgumentException>(() => spacecraft.FindMagneticFieldWindows(window, RelationalOperator.LessThan, 23e-6, Model));

        // The extremes: the absolute minimum of the hour, a zero-length window, below every sample
        var minimum = Assert.Single(spacecraft.FindMagneticFieldWindows(window, RelationalOperator.AbsoluteMin, 0.0, Model,
            new WindowSearchOptions { Step = step }));
        double atMinimum = spacecraft.GetMagneticField(minimum.StartDate, Model).Magnitude;
        foreach (var t in window.Sample(TimeSpan.FromSeconds(10.0), includeEnd: true))
        {
            Assert.True(atMinimum <= spacecraft.GetMagneticField(t, Model).Magnitude + 1e-15);
        }
    }
}
