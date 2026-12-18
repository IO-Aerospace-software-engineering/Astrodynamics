// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Surface;

/// <summary>
/// The sub-observer point and the ground track (#996) beyond the CSPICE references of
/// <see cref="SubObserverPointReferenceTests"/>: a spacecraft whose trajectory the library holds (the tables of
/// <c>AddPropagatedStates</c>, read on the reference-body path) against <c>subpnt_c</c>; a site from coordinates at the
/// poles, on the equator and below the surface, whose near point is the closed form of its coordinates; the datum; the
/// ground track's epochs and points; and the exceptions.
/// </summary>
[Collection(nameof(SubPointReferenceCollection))]
public class SurfacePointsTests
{
    private static readonly TimeSystem.Time Start = TimeSystem.Time.Parse("2024-01-10T00:00:00 TDB");
    private readonly SubPointReferenceKernels _reference;
    private readonly ITestOutputHelper _output;
    private readonly CelestialBody _earth = new(PlanetsAndMoons.Earth);
    private readonly CelestialBody _moon = new(PlanetsAndMoons.Moon);

    public SurfacePointsTests(SubPointReferenceKernels reference, ITestOutputHelper output)
    {
        _reference = reference;
        _output = output;
    }

    private static Aberration ParseAberration(string text) => text switch
    {
        "NONE" => Aberration.None, "LT" => Aberration.LT, "LT+S" => Aberration.LtS, "CN" => Aberration.CN,
        "CN+S" => Aberration.CnS, "XLT" => Aberration.XLT, "XLT+S" => Aberration.XltS, "XCN" => Aberration.XCN,
        "XCN+S" => Aberration.XcnS, _ => throw new ArgumentException(text)
    };

    // The LEO of the reference SPK given to a managed spacecraft as tables, every 10 s, read from the SPK
    private Spacecraft ManagedLeo()
    {
        var kernel = new Spacecraft(-990001, "SUBPOINT990001", Start, 1000.0, 3000.0, new Clock("SUBPOINT990001_CLK", 65536));
        double start = _reference.Root.GetProperty("start").GetDouble();
        double end = _reference.Root.GetProperty("end").GetDouble();
        var states = Enumerable.Range(0, (int)((end - start + 7200.0) / 10.0) + 1)
            .Select(i => kernel.GetGeometricStateRelativeTo(TimeSystem.Time.CreateTdb(start - 3600.0 + 10.0 * i), _earth)).ToArray();
        var managed = new Spacecraft(-990101, "MANAGED_LEO", 1000.0, states[0]);
        managed.AddPropagatedStates(states);
        return managed;
    }

    /// <summary>
    /// A spacecraft whose trajectory the library holds reads its sub-observer point on the reference-body path, the
    /// target read as <c>spkltc</c> reads it relative to the Earth: against <c>subpnt_c</c> of the same orbit, every
    /// correction, within the thresholds of the kernel path (the tables at 10 s interpolate the orbit within 1e-7 m).
    /// </summary>
    [Fact]
    public void ManagedSpacecraft_IsSubpntNearPoint()
    {
        var managed = ManagedLeo();
        double worstPoint = 0.0, worstStellar = 0.0;
        foreach (var c in _reference.Root.GetProperty("cases").EnumerateArray()
                     .Where(c => c.GetProperty("observer").GetString() == "-990001" && c.GetProperty("method").GetString() == "NEAR POINT/ELLIPSOID"))
        {
            var abc = c.GetProperty("aberration").GetString();
            foreach (var row in c.GetProperty("points").EnumerateArray())
            {
                var v = row.EnumerateArray().Select(e => e.GetDouble()).ToArray();
                var p = managed.SubObserverPoint(_earth, TimeSystem.Time.CreateTdb(v[0]), SubPointMethod.NearPoint, ParseAberration(abc));
                double error = (p.Position - new Vector3(v[1], v[2], v[3])).Magnitude();
                if (abc.Contains("+S"))
                {
                    worstStellar = System.Math.Max(worstStellar, error);
                }
                else
                {
                    worstPoint = System.Math.Max(worstPoint, error);
                }
            }
        }

        _output.WriteLine($"managed LEO: point {worstPoint:E3} m without +S, {worstStellar:E3} m with +S");
        Assert.True(worstPoint <= 6.0e-3, $"{worstPoint:E3}");
        Assert.True(worstStellar <= 3.2e-2, $"{worstStellar:E3}");
    }

    /// <summary>
    /// A site from coordinates, without correction: its near point is the point of the same longitude and latitude at
    /// altitude 0 on the shape, and its altitude above it the site's, at the poles (on the polar axis), on the equator, at
    /// 45° and below the surface; on the target's own ellipsoid as datum, the coordinates of the point those of the site.
    /// </summary>
    [Theory]
    [InlineData(0.3, System.Math.PI / 2.0, 150.0)]
    [InlineData(-2.0, -System.Math.PI / 2.0, 150.0)]
    [InlineData(1.0, 0.0, 150.0)]
    [InlineData(-3.0, System.Math.PI / 4.0, 2500.0)]
    [InlineData(2.5, -0.7, -1000.0)]
    public void Site_NearPoint_IsTheClosedFormOfItsCoordinates(double longitude, double latitude, double altitude)
    {
        var shape = ReferenceEllipsoid.Of(_earth);
        var site = new Site(991, "SUBPOINT_CLOSED", _earth, new Planetodetic(longitude, latitude, altitude, shape));
        var point = site.SubObserverPoint(_earth, Start, SubPointMethod.NearPoint, Aberration.None, shape);

        var expected = shape.ToCartesianCoordinates(new Planetodetic(longitude, latitude, 0.0, shape));
        _output.WriteLine($"{latitude}: {(point.Position - expected).Magnitude():E3} m, altitude {point.ObserverAltitude - altitude:E3} m");
        Assert.True((point.Position - expected).Magnitude() <= 2e-8, $"{(point.Position - expected).Magnitude():E3}");
        Assert.Equal(altitude, point.ObserverAltitude, 1e-7);
        Assert.Equal(System.Math.Abs(altitude), point.Range, 1e-7);
        Assert.Equal(latitude, point.Planetodetic.Latitude, 1e-14);
        Assert.Equal(0.0, point.Planetodetic.Altitude, 1e-8);
        if (System.Math.Abs(latitude) < System.Math.PI / 2.0)
        {
            Assert.Equal(longitude, point.Planetodetic.Longitude, 1e-14);
        }

        LabelAssert.Equal(Start, point.Epoch);
        LabelAssert.Equal(Start, point.TargetEpoch);
        Assert.Same(_earth, point.Body);
        Assert.Same(site, point.Observer);
        Assert.Equal(_earth.Frame, point.Frame);
        Assert.Equal(Aberration.None, point.Aberration);
    }

    /// <summary>
    /// The intercept of the line to the centre: the site scaled onto the shape, k = 1 / √(x²/a² + y²/b² + z²/c²), on the
    /// near side from outside and, from inside, on the far side, as <c>surfpt_c</c> and <c>subpnt_c</c> INTERCEPT give it.
    /// </summary>
    [Theory]
    [InlineData(0.3, System.Math.PI / 2.0, 150.0)]
    [InlineData(1.0, 0.0, 150.0)]
    [InlineData(-3.0, System.Math.PI / 4.0, 2500.0)]
    [InlineData(2.5, -0.7, -1000.0)]
    public void Site_Intercept_IsTheSiteScaledOntoTheShape(double longitude, double latitude, double altitude)
    {
        var shape = ReferenceEllipsoid.Of(_earth);
        var site = new Site(992, "SUBPOINT_INTERCEPT", _earth, new Planetodetic(longitude, latitude, altitude, shape));
        var point = site.SubObserverPoint(_earth, Start, SubPointMethod.Intercept, Aberration.None, shape);

        var position = shape.ToCartesianCoordinates(new Planetodetic(longitude, latitude, altitude, shape));
        var radii = _earth.Radii;
        var k = 1.0 / System.Math.Sqrt(System.Math.Pow(position.X / radii.X, 2) + System.Math.Pow(position.Y / radii.Y, 2) +
                                       System.Math.Pow(position.Z / radii.Z, 2));
        var expected = (altitude >= 0.0 ? k : -k) * position;
        _output.WriteLine($"{latitude}: {(point.Position - expected).Magnitude():E3} m");
        Assert.True((point.Position - expected).Magnitude() <= 2e-8, $"{(point.Position - expected).Magnitude():E3}");
        Assert.Equal((point.Position - position).Magnitude(), point.Range, 1e-7);
    }

    /// <summary>
    /// The datum is that of the coordinates returned only: the point on the shape is the same on every datum, its
    /// coordinates and the observer's altitude on the datum given (the target's geodetic datum by default, stamped); on
    /// WGS84 the point of the pck00011 Earth is 0.400 m (equator) to 0.414 m (poles) below the datum.
    /// </summary>
    [Fact]
    public void Datum_IsTheDatumOfTheCoordinatesOnly()
    {
        var leo = new Spacecraft(-990001, "SUBPOINT990001", Start, 1000.0, 3000.0, new Clock("SUBPOINT990001_CLK", 65536));
        var onDefault = leo.SubObserverPoint(_earth, Start, SubPointMethod.NearPoint);
        var onShape = leo.SubObserverPoint(_earth, Start, SubPointMethod.NearPoint, Aberration.None, ReferenceEllipsoid.Of(_earth));
        var onWgs84 = leo.SubObserverPoint(_earth, Start, SubPointMethod.NearPoint, Aberration.None, ReferenceEllipsoid.Wgs84);

        Assert.Equal(onShape.Position, onWgs84.Position);
        Assert.Equal(onShape.ObserverToPoint, onWgs84.ObserverToPoint);
        Assert.Equal(_earth.GeodeticDatum, onDefault.Planetodetic.Datum);
        Assert.Equal(ReferenceEllipsoid.Wgs84, onWgs84.Planetodetic.Datum);
        Assert.Equal(0.0, onShape.Planetodetic.Altitude, 1e-8);
        Assert.InRange(onWgs84.Planetodetic.Altitude, -0.415, -0.399);
        Assert.Equal(onShape.Range, onShape.ObserverAltitude, 1e-7);
        Assert.Equal(onWgs84.Range + onWgs84.Planetodetic.Altitude, onWgs84.ObserverAltitude, 1e-7);
    }

    /// <summary>
    /// The ground track is the sub-observer point at each epoch of <c>window.Sample(step, includeEnd: true)</c>, in the
    /// scale of the window's start, the end appended, bit for bit; across a UTC leap second its epochs are those of the
    /// window's sample; the near point by default.
    /// </summary>
    [Theory]
    [InlineData("2024-01-10T00:00:00 TDB", "2024-01-10T01:00:00 TDB", 70.0)]
    [InlineData("2016-12-31T23:58:00Z", "2017-01-01T00:02:00Z", 30.0)]
    public void GroundTrack_IsTheSubObserverPointAtEachEpochOfTheSample(string begin, string end, double stepSeconds)
    {
        var observer = new Site(13, "DSS-13", _earth);
        var window = new Window(TimeSystem.Time.Parse(begin), TimeSystem.Time.Parse(end));
        var step = TimeSpan.FromSeconds(stepSeconds);
        var track = observer.GroundTrack(_moon, window, step, aberration: Aberration.LT);
        var epochs = window.Sample(step, includeEnd: true).ToArray();

        Assert.Equal(epochs.Length, track.Count);
        for (int i = 0; i < epochs.Length; i++)
        {
            LabelAssert.Equal(epochs[i], track[i].Epoch);
            var single = observer.SubObserverPoint(_moon, epochs[i], SubPointMethod.NearPoint, Aberration.LT);
            Assert.Equal(single.Position, track[i].Position);
            Assert.Equal(single.ObserverToPoint, track[i].ObserverToPoint);
            LabelAssert.Equal(single.TargetEpoch, track[i].TargetEpoch);
        }
    }

    /// <summary>
    /// The ground track of a spacecraft whose trajectory the library holds, over a window inside it: at each epoch of the
    /// sample, <c>subpnt_c</c> (NEAR POINT/ELLIPSOID, LT and CN) of the same orbit, every hour over 2024-01-10, within the
    /// threshold of <see cref="ManagedSpacecraft_IsSubpntNearPoint"/>.
    /// </summary>
    [Theory]
    [InlineData("LT")]
    [InlineData("CN")]
    public void GroundTrack_OfAManagedSpacecraft_IsSubpntAtEachEpoch(string abc)
    {
        var managed = ManagedLeo();
        var reference = _reference.Root.GetProperty("cases").EnumerateArray()
            .Single(c => c.GetProperty("observer").GetString() == "-990001" && c.GetProperty("method").GetString() == "NEAR POINT/ELLIPSOID" &&
                         c.GetProperty("aberration").GetString() == abc)
            .GetProperty("points").EnumerateArray().Select(r => r.EnumerateArray().Select(e => e.GetDouble()).ToArray()).ToArray();
        var window = new Window(TimeSystem.Time.CreateTdb(reference[0][0]), TimeSystem.Time.CreateTdb(reference[^1][0]));
        var track = managed.GroundTrack(_earth, window, TimeSpan.FromHours(1.0), aberration: ParseAberration(abc));

        Assert.Equal(reference.Length, track.Count);
        double worst = 0.0;
        for (int i = 0; i < reference.Length; i++)
        {
            LabelAssert.Equal(TimeSystem.Time.CreateTdb(reference[i][0]), track[i].Epoch);
            worst = System.Math.Max(worst, (track[i].Position - new Vector3(reference[i][1], reference[i][2], reference[i][3])).Magnitude());
        }

        _output.WriteLine($"managed LEO ground track {abc}: {worst:E3} m");
        Assert.True(worst <= 6.0e-3, $"{worst:E3}");
    }

    [Fact]
    public void GroundTrack_StepOfZeroOrLess_Throws()
    {
        var observer = new Site(13, "DSS-13", _earth);
        var window = new Window(Start, Start.AddSeconds(60.0));
        Assert.Equal("step", Assert.Throws<ArgumentOutOfRangeException>(() => observer.GroundTrack(_moon, window, TimeSpan.Zero)).ParamName);
        Assert.Equal("step", Assert.Throws<ArgumentOutOfRangeException>(() => observer.GroundTrack(_moon, window, TimeSpan.FromSeconds(-1.0))).ParamName);
    }

    [Fact]
    public void GroundTrack_WindowOutsideTheTrajectory_Throws()
    {
        var managed = ManagedLeo();
        var window = new Window(Start.AddDays(3.0), Start.AddDays(3.1));
        Assert.Throws<InvalidOperationException>(() => managed.GroundTrack(_earth, window, TimeSpan.FromMinutes(1.0)));
    }

    [Fact]
    public void Arguments_AreChecked()
    {
        var site = new Site(13, "DSS-13", _earth);
        Assert.Equal("observer", Assert.Throws<ArgumentNullException>(() => ((ILocalizable)null).SubObserverPoint(_moon, Start, SubPointMethod.NearPoint)).ParamName);
        Assert.Equal("target", Assert.Throws<ArgumentNullException>(() => site.SubObserverPoint(null, Start, SubPointMethod.NearPoint)).ParamName);
        Assert.Equal("method", Assert.Throws<ArgumentOutOfRangeException>(() => site.SubObserverPoint(_moon, Start, (SubPointMethod)7)).ParamName);
        Assert.Equal("aberration", Assert.Throws<ArgumentOutOfRangeException>(() => site.SubObserverPoint(_moon, Start, SubPointMethod.NearPoint, (Aberration)42)).ParamName);
        Assert.Equal("observer", Assert.Throws<ArgumentException>(() => _earth.SubObserverPoint(new CelestialBody(PlanetsAndMoons.Earth), Start, SubPointMethod.NearPoint)).ParamName);
        Assert.Equal("target", Assert.Throws<ArgumentException>(() => site.SubObserverPoint(new RadiuslessBody(), Start, SubPointMethod.NearPoint)).ParamName);
        Assert.Equal("target", Assert.Throws<ArgumentException>(() => site.GroundTrack(new RadiuslessBody(), new Window(Start, Start.AddSeconds(60.0)), TimeSpan.FromSeconds(10.0))).ParamName);
    }

    /// <summary>An observer at the centre of the target has no sub-observer point, <c>subpnt_c</c>'s error.</summary>
    [Fact]
    public void ObserverAtTheCentre_Throws()
    {
        var atCentre = new Spacecraft(-990102, "AT_CENTRE", 1000.0, new StateVector(new Vector3(7e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), _earth, Start, Frames.Frame.ICRF));
        atCentre.AddPropagatedStates(Enumerable.Range(0, 9).Select(i => new StateVector(Vector3.Zero, Vector3.Zero, _earth, Start.AddSeconds(60.0 * i), Frames.Frame.ICRF)).ToArray());
        Assert.Throws<InvalidOperationException>(() => atCentre.SubObserverPoint(_earth, Start.AddSeconds(120.0), SubPointMethod.NearPoint));
    }

    private sealed class RadiuslessBody : CelestialBody
    {
        public RadiuslessBody() : base(2999999, "RADIUSLESS", 1.0e10)
        {
        }
    }
}
