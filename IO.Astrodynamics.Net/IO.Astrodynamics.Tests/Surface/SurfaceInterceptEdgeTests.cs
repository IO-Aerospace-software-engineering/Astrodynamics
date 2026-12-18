// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Occultation;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Spacecraft = IO.Astrodynamics.Body.Spacecraft.Spacecraft;

namespace IO.Astrodynamics.Tests.Surface;

/// <summary>
/// The surface intercept (#999) where no SPICE reference applies: the closed form of a nadir ray on a propagated
/// spacecraft, the label of a target epoch inside a UTC leap second, the directions of a footprint, the near-point rule of
/// the light-time helper, and the arguments refused.
/// </summary>
public class SurfaceInterceptEdgeTests
{
    private static readonly TimeSystem.Time Epoch = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);

    public SurfaceInterceptEdgeTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private sealed class NoRadiiBody() : CelestialBody(1999001, "IOA_999_NORADII", 1.0e20);

    private static StateVector LeoState(TimeSystem.Time epoch) =>
        new(new Vector3(6800000.0, 1000.0, 300000.0), new Vector3(0.0, 7000.0, 3000.0), PlanetsAndMoons.EarthBody, epoch, Frames.Frame.ICRF);

    private static Spacecraft PropagatedWithNadirAttitude(out Instrument camera)
    {
        var spacecraft = new Spacecraft(-999101, "IOA999NADIR", 1000.0, LeoState(Epoch));
        camera = spacecraft.AddCircularInstrument("CAMERA", 0.1, Spacecraft.Front, Spacecraft.Up);
        spacecraft.SetManeuvers(new NadirAttitude(Epoch, TimeSpan.Zero, PlanetsAndMoons.EarthBody));
        spacecraft.Propagate(new Window(Epoch, Epoch.AddSeconds(600.0)), new PropagationOptions());
        return spacecraft;
    }

    [Fact]
    public void NadirRayOfAPropagatedSpacecraftIsTheInterceptTowardTheCentre()
    {
        // Without correction the nadir ray meets the ellipsoid where surfpt_c's ray toward the centre does (the closed form
        // of SubPointGeometry.Intercept, against surfpt_c in #996), and the boresight of a nadir attitude is that ray
        var spacecraft = PropagatedWithNadirAttitude(out var camera);
        var earth = PlanetsAndMoons.EarthBody;
        foreach (double seconds in new[] { 0.0, 137.5, 300.0, 599.0 })
        {
            var epoch = Epoch.AddSeconds(seconds);
            var state = spacecraft.GetEphemeris(epoch, earth, earth.Frame, Aberration.None);
            var expected = SubPointGeometry.Intercept(state.Position, earth.Radii);
            var toward = earth.Intercept(spacecraft, state.Position.Inverse(), earth.Frame, epoch);
            Assert.True((toward.Position - expected).Magnitude() < 1e-6, $"{(toward.Position - expected).Magnitude()} m");
            var boresight = camera.BoresightIntercept(epoch, earth);
            Assert.True((boresight.Position - expected).Magnitude() < 1e-3, $"{(boresight.Position - expected).Magnitude()} m");
            Assert.True(boresight.TargetEpoch.EqualsExact(epoch));
            // The observer's altitude: the distance to the point along the normal at the near point, close to the range
            Assert.Equal(toward.Range, (state.Position - toward.Position).Magnitude(), 1e-6);
            Assert.InRange(toward.ObserverAltitude, toward.Range - 50.0, toward.Range + 50.0);
        }
    }

    [Fact]
    public void FootprintOfANadirCameraSurroundsTheBoresight()
    {
        var spacecraft = PropagatedWithNadirAttitude(out var camera);
        var earth = PlanetsAndMoons.EarthBody;
        var epoch = Epoch.AddSeconds(300.0);
        var footprint = camera.GetFootprint(epoch, earth, Aberration.LT, boundaryPoints: 16);
        Assert.True(footprint.IsComplete);
        Assert.Equal(16, footprint.Boundary.Count);
        Assert.Same(camera, footprint.Instrument);
        Assert.Same(earth, footprint.Body);
        Assert.True(footprint.Epoch.EqualsExact(epoch));
        // Every boundary point is seen at the half-angle of the field from the boresight intercept
        var centre = footprint.Boresight.ObserverToPoint;
        foreach (var point in footprint.Boundary)
        {
            Assert.Equal(0.1, centre.Angle(point.ObserverToPoint), 1e-9);
        }

        Assert.Equal(footprint.Boresight.Position, camera.BoresightIntercept(epoch, earth, Aberration.LT).Position);
    }

    [Fact]
    public void BoundaryDirectionsOfEachShape()
    {
        var spacecraft = new Spacecraft(-999102, "IOA999SHAPES", 1000.0, LeoState(Epoch));
        var circle = spacecraft.AddCircularInstrument("CIRCLE", 0.2, Vector3.VectorZ, Vector3.VectorX);
        var ellipse = spacecraft.AddEllipticalInstrument("ELLIPSE", 0.3, 0.1, Vector3.VectorZ, Vector3.VectorX);
        var rectangle = spacecraft.AddRectangularInstrument("RECTANGLE", 0.3, 0.1, Vector3.VectorZ, Vector3.VectorX);

        var circleOffsets = circle.BoundaryOffsets(8).ToArray();
        Assert.Equal(8, circleOffsets.Length);
        Assert.Equal((System.Math.Tan(0.2), 0.0), circleOffsets[0]);
        Assert.All(circleOffsets, o => Assert.Equal(System.Math.Tan(0.2), System.Math.Sqrt(o.X * o.X + o.Y * o.Y), 1e-15));

        var ellipseOffsets = ellipse.BoundaryOffsets(4).ToArray();
        Assert.Equal(System.Math.Tan(0.3), ellipseOffsets[0].X);
        Assert.Equal(System.Math.Tan(0.1), ellipseOffsets[1].Y, 1e-16);
        Assert.Equal(-System.Math.Tan(0.3), ellipseOffsets[2].X, 1e-16);

        var rectangleOffsets = rectangle.BoundaryOffsets(8).ToArray();
        double r = System.Math.Tan(0.3), c = System.Math.Tan(0.1);
        Assert.Equal(new (double, double)[] { (r, c), (0.0, c), (-r, c), (-r, 0.0), (-r, -c), (0.0, -c), (r, -c), (r, 0.0) }, rectangleOffsets);
    }

    [Fact]
    public void TargetEpochInsideAUtcLeapSecondIsLabelledInTdb()
    {
        // DSS-13 toward the Moon, LT: the light time, 1.2 s, puts the target epoch of 2017-01-01T00:00:00.6 UTC inside the
        // leap second 2016-12-31T23:59:60, which no UTC label holds (#616, #830)
        var earth = PlanetsAndMoons.EarthBody;
        var moon = PlanetsAndMoons.MoonBody;
        var site = new Site(514, "IOA999SITE", earth, new Planetodetic(-2.0384479342791417, 0.6151790535597941, 1070.4, ReferenceEllipsoid.Wgs84));
        var inLeap = TimeSystem.Time.Parse("2017-01-01T00:00:00.6Z");
        var direction = moon.GetEphemeris(inLeap, site, Frames.Frame.ICRF, Aberration.LT).Position;
        var point = moon.Intercept(site, direction, Frames.Frame.ICRF, inLeap, Aberration.LT);
        Assert.Equal(TimeScale.TDB, point.TargetEpoch.Scale);
        Assert.True(TimeSystem.TimeScaleConversions.IsInLeapSecond(point.TargetEpoch));
        double lightTime = point.Range / IO.Astrodynamics.Constants.SpeedOfLight;
        Assert.Equal(inLeap.ToTdb().TimeSpanFromJ2000().TotalSeconds - lightTime, point.TargetEpoch.TimeSpanFromJ2000().TotalSeconds, 1e-6);
        Assert.True(point.Epoch.EqualsExact(inLeap));

        // Away from a leap second the target epoch keeps the scale of the epoch
        var ordinary = TimeSystem.Time.Parse("2017-01-02T00:00:00.6Z");
        var other = moon.Intercept(site, moon.GetEphemeris(ordinary, site, Frames.Frame.ICRF, Aberration.LT).Position, Frames.Frame.ICRF, ordinary, Aberration.LT);
        Assert.Equal(TimeScale.UTC, other.TargetEpoch.Scale);
        var illumination = moon.GetIllumination(site, point.Position, inLeap, Aberration.LT);
        Assert.Equal(TimeScale.TDB, illumination.TargetEpoch.Scale);
    }

    [Fact]
    public void MissIsNull()
    {
        var spacecraft = new Spacecraft(-999103, "IOA999MISS", 1000.0, LeoState(Epoch));
        var earth = PlanetsAndMoons.EarthBody;
        Assert.Null(earth.Intercept(spacecraft, LeoState(Epoch).Position, Frames.Frame.ICRF, Epoch));
        Assert.Null(earth.Intercept(spacecraft, LeoState(Epoch).Position, Frames.Frame.ICRF, Epoch, Aberration.CN));
        Assert.Null(earth.Intercept(spacecraft, LeoState(Epoch).Position, Frames.Frame.ICRF, Epoch, Aberration.XLT));
    }

    [Fact]
    public void InterceptRefusesItsArguments()
    {
        var spacecraft = new Spacecraft(-999104, "IOA999ARGS", 1000.0, LeoState(Epoch));
        var earth = PlanetsAndMoons.EarthBody;
        var down = LeoState(Epoch).Position.Inverse();
        Assert.Throws<ArgumentNullException>(() => earth.Intercept(null, down, Frames.Frame.ICRF, Epoch));
        Assert.Throws<ArgumentNullException>(() => earth.Intercept(spacecraft, down, null, Epoch));
        Assert.Equal("direction", Assert.Throws<ArgumentException>(() => earth.Intercept(spacecraft, Vector3.Zero, Frames.Frame.ICRF, Epoch)).ParamName);
        Assert.Equal("direction", Assert.Throws<ArgumentException>(() => earth.Intercept(spacecraft, new Vector3(double.NaN, 0, 0), Frames.Frame.ICRF, Epoch)).ParamName);
        Assert.Equal("observer", Assert.Throws<ArgumentException>(() => earth.Intercept(earth, down, Frames.Frame.ICRF, Epoch)).ParamName);
        Assert.Null(Assert.Throws<ArgumentException>(() => new NoRadiiBody().Intercept(spacecraft, down, Frames.Frame.ICRF, Epoch)).ParamName);
        var star = new Star(999, "IOA999STAR", 1e30, "G2V", 5.0, 0.1, Equatorial.FromRightAscensionDeclination(1.0, 0.5, Epoch), 0, 0, 0, 0, 0, 0, Epoch);
        Assert.Throws<ArgumentException>(() => star.Intercept(spacecraft, down, Frames.Frame.ICRF, Epoch));

        // An observer inside the ellipsoid: a site 1 km below WGS84
        var buried = new Site(515, "IOA999BURIED", earth, new Planetodetic(0.3, 0.4, -1000.0, ReferenceEllipsoid.Wgs84));
        Assert.Throws<InvalidOperationException>(() => earth.Intercept(buried, Vector3.VectorZ, Frames.Frame.ICRF, Epoch));

        Assert.Throws<ArgumentNullException>(() => earth.GetIllumination(null, new Vector3(6378137.0, 0, 0), Epoch));
        Assert.Equal("point", Assert.Throws<ArgumentException>(() => earth.GetIllumination(spacecraft, Vector3.Zero, Epoch)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentException>(() => earth.GetIllumination(spacecraft, new Vector3(6378137.0, 0, 0), Epoch, Aberration.None, earth)).ParamName);
    }

    [Fact]
    public void InstrumentMembersRefuseTheirArguments()
    {
        var spacecraft = new Spacecraft(-999105, "IOA999INSTR", 1000.0, LeoState(Epoch));
        var camera = spacecraft.AddRectangularInstrument("CAMERA", 0.1, 0.05, Spacecraft.Front, Spacecraft.Up);
        var earth = PlanetsAndMoons.EarthBody;
        // A managed spacecraft never propagated has no attitude to point with
        Assert.Throws<InvalidOperationException>(() => camera.BoresightIntercept(Epoch, earth));
        Assert.Throws<InvalidOperationException>(() => camera.GetFootprint(Epoch, earth));
        Assert.Throws<ArgumentNullException>(() => camera.BoresightIntercept(Epoch, null));
        Assert.Equal("target", Assert.Throws<ArgumentException>(() => camera.BoresightIntercept(Epoch, new NoRadiiBody())).ParamName);
        Assert.Equal("target", Assert.Throws<ArgumentException>(() => camera.GetFootprint(Epoch, new NoRadiiBody())).ParamName);
        Assert.Equal("boundaryPoints", Assert.Throws<ArgumentOutOfRangeException>(() => camera.GetFootprint(Epoch, earth, boundaryPoints: 0)).ParamName);
        Assert.Equal("boundaryPoints", Assert.Throws<ArgumentOutOfRangeException>(() => camera.GetFootprint(Epoch, earth, boundaryPoints: 6)).ParamName);
    }

    [Fact]
    public void IlluminationOfAStarSourceAndATransmissionCorrection()
    {
        // A star lights without light time (a direction), and the transmission corrections read the source later
        var spacecraft = PropagatedWithNadirAttitude(out var camera);
        var earth = PlanetsAndMoons.EarthBody;
        var epoch = Epoch.AddSeconds(120.0);
        var point = camera.BoresightIntercept(epoch, earth, Aberration.XcnS);
        Assert.NotNull(point);
        var sun = point.GetIllumination();
        var star = new Star(998, "IOA999STARLIGHT", 1e30, "G2V", 5.0, 0.1, Equatorial.FromRightAscensionDeclination(1.0, 0.5, epoch), 0, 0, 0, 0, 0, 0, epoch);
        var byStar = point.GetIllumination(star);
        Assert.InRange(sun.Phase, 0.0, System.Math.PI);
        Assert.InRange(byStar.Incidence, 0.0, System.Math.PI);
        Assert.Equal(sun.Emission, byStar.Emission);
        // The emission of a nadir boresight is near zero: the observer above the point
        Assert.InRange(sun.Emission, 0.0, 1e-2);
    }

    [Fact]
    public void NearPointRuleOfTheLightTimeHelper()
    {
        // The NearPoint rule (#996) on the helper: its point is the near point of the body it read last, its target epoch
        // the epoch minus the light time of that point
        var spacecraft = new Spacecraft(-999106, "IOA999NEAR", 1000.0, LeoState(Epoch));
        var earth = PlanetsAndMoons.EarthBody;
        foreach (var aberration in new[] { Aberration.None, Aberration.LT, Aberration.CN, Aberration.XLT })
        {
            var reader = new ApparentPositionReader(spacecraft, aberration, false, true);
            var model = new OccultationBodyModel(earth, ShapeType.Ellipsoid, null, true);
            var observer = reader.Observer(Epoch);
            StateVector reference = null;
            var centre = reader.Position(earth, Epoch, observer, ref reference, out var orientationEpoch);
            var body = model.ToBody(centre, orientationEpoch);
            var read = SurfaceLightTime.Converge(model, body, Vector3.Zero, reader.SurfaceIterations, SurfacePointRule.NearPoint, lt =>
            {
                var position = reader.PositionAtLightTime(earth, Epoch, observer, ref reference, lt, out var epoch);
                return (position, epoch);
            }, Epoch, reader.LightTimeSign);
            Assert.True(read.Found);
            var observerFixed = read.Body.ToBodyFixed(read.Body.Center * -1.0);
            Assert.True((SubPointGeometry.NearPoint(observerFixed, earth.Radii, out _) - read.Point).Magnitude() < 1e-6);
            Assert.Equal((read.Point - observerFixed).Magnitude(), read.Distance, 1e-6);
            double expected = aberration == Aberration.None ? 0.0 : reader.LightTimeSign * read.Distance / IO.Astrodynamics.Constants.SpeedOfLight;
            Assert.Equal(expected, (read.TargetEpoch - Epoch).TotalSeconds, 1e-7);
            Assert.Equal(aberration == Aberration.None ? 0 : aberration == Aberration.CN ? read.Reads : 1, read.Reads);
        }
    }

    [Fact]
    public void LimbRuleGivesNoPoint()
    {
        var spacecraft = new Spacecraft(-999107, "IOA999LIMB", 1000.0, LeoState(Epoch));
        var earth = PlanetsAndMoons.EarthBody;
        var reader = new ApparentPositionReader(spacecraft, Aberration.LT, false, true);
        var model = new OccultationBodyModel(earth, ShapeType.Ellipsoid, null);
        var observer = reader.Observer(Epoch);
        StateVector reference = null;
        var body = model.ToBody(reader.Position(earth, Epoch, observer, ref reference, out var orientationEpoch), orientationEpoch);
        var read = SurfaceLightTime.Converge(model, body, LeoState(Epoch).Position.Inverse(), reader.SurfaceIterations, SurfacePointRule.Limb,
            lt => (reader.PositionAtLightTime(earth, Epoch, observer, ref reference, lt, out var epoch), epoch));
        Assert.False(read.Found);
        Assert.True(double.IsNaN(read.Point.X));
        Assert.Throws<ArgumentOutOfRangeException>(() => SurfaceLightTime.Converge(model, body, Vector3.VectorX, 1, (SurfacePointRule)7,
            lt => (reader.PositionAtLightTime(earth, Epoch, observer, ref reference, lt, out var epoch), epoch)));
    }
}
