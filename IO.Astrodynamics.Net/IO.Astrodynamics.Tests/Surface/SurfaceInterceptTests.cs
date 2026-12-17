// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.Tests.Body;
using Xunit;
using Xunit.Abstractions;
using Spacecraft = IO.Astrodynamics.Body.Spacecraft.Spacecraft;

namespace IO.Astrodynamics.Tests.Surface;

/// <summary>
/// The surface intercept (#999) against CSPICE N0067's <c>sincpt_c</c> (method ELLIPSOID) and <c>ilumin_c</c>, on the
/// values <c>tools/intercept_reference/intercept_tests.c</c> wrote (<c>Data/InterceptReference</c>): a LEO with a CK and
/// instruments (FOVLEO of <c>tools/fov_reference</c>), a GEO, LRO over the Moon and DSS-13 toward the Moon; rays from nadir
/// to beyond the limb, the nine corrections, rays given in ITRF93 (a non-inertial frame not centred on the observer), the
/// boresights and boundary vectors of five instruments in their own frames.
/// </summary>
/// <remarks>
/// The thresholds are twice the worst over Linux, Windows and macOS arm64, read from the MEASURE lines of the CI logs
/// (CLAUDE.md, "Validation and Thresholds"). The measurement harness, <c>tools/intercept_reference/intercept_ref.c</c>,
/// re-implements the light-time path in C and agrees with <c>sincpt_c</c> to 2.3e-6 m over 315 cases: the rules R1 to R8
/// of the design, which the managed path follows.
/// </remarks>
[Collection(nameof(FieldOfViewReferenceCollection))]
public class SurfaceInterceptTests
{
    // Twice the worst over Linux, Windows and macOS arm64, rounded up at the second significant digit, read from the
    // MEASURE lines (provisional: Linux x64 of the development container, 2026-12-17, until the CI of the three platforms).
    // The floor is the epoch of each read: the light-time corrected epoch reaches SPICE as a double ET, whose ulp at 8e8 s
    // is 1.2e-7 s, during which the Earth and the Moon move 3.6 mm about the Sun (the trace of choice 10 of #515, the
    // field-of-view search); without correction the managed intercept is within 1e-5 m of sincpt_c. sincpt_c's own
    // target epoch is a double ET too.
    // Rays from nadir to 90 % of the limb: 3.35e-3 m (LRO 90 % of the limb, CN)
    private const double BodyRayPointLimit = 6.8e-3;
    // Within 1e-4 rad of the limb, where the intercept moves as the square root of the depth of the ray: 0.633 m (FOVLEO,
    // 1e-6 rad inside the limb, CN+S)
    private const double NearLimbPointLimit = 1.3;
    // The target epoch: 1.19e-7 s, one ulp of an ET of 8e8 s
    private const double TargetEpochLimit = 2.4e-7;
    // ilumin_c's angles: 1.4e-8 rad (LRO nadir, XLT, emission: the millimetres above seen from 50 km)
    private const double IlluminationLimit = 2.8e-8;
    // The boresights and boundary vectors of the FOVLEO instruments in their frames: 6.96e-3 m (a boundary vector)
    private const double InstrumentPointLimit = 1.4e-2;

    private static readonly Lazy<JsonElement> Reference = new(() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine("Data", "InterceptReference", "intercept_reference.json"))).RootElement);

    private readonly FieldOfViewReferenceKernels _kernels;
    private readonly ITestOutputHelper _output;

    public SurfaceInterceptTests(FieldOfViewReferenceKernels kernels, ITestOutputHelper output)
    {
        TestKernels.EnsureLro();
        TestKernels.EnsureOccultationReference();
        _kernels = kernels;
        _output = output;
    }

    private static TimeSystem.Time Et(double seconds) => TimeSystem.Time.CreateTdb(seconds);

    private static Vector3 Vector(JsonElement element) => new(element[0].GetDouble(), element[1].GetDouble(), element[2].GetDouble());

    private static Aberration ParseAberration(string text) => text switch
    {
        "NONE" => Aberration.None,
        "LT" => Aberration.LT,
        "LT+S" => Aberration.LtS,
        "CN" => Aberration.CN,
        "CN+S" => Aberration.CnS,
        "XLT" => Aberration.XLT,
        "XLT+S" => Aberration.XltS,
        "XCN" => Aberration.XCN,
        _ => Aberration.XcnS
    };

    private static CelestialBody Target(int naifId) => naifId == 399 ? PlanetsAndMoons.EarthBody : PlanetsAndMoons.MoonBody;

    private ILocalizable Observer(int naifId, double et) => naifId switch
    {
        -470101 => FovLeo(),
        -470002 => new Spacecraft(-470002, "GEOSEASON", Et(et), 1000.0, 3000.0, new Clock("GEOSEASON_CLK", 65536)),
        -85 => new Spacecraft(-85, "LRO", Et(et), 1000.0, 3000.0, new Clock("LRO_CLK", 65536)),
        _ => new Site(GroundStations.Dss13, PlanetsAndMoons.EarthBody)
    };

    // FOVLEO of tools/fov_reference, kernel-backed, with its instruments as fov_reference.json defines them
    private Spacecraft FovLeo()
    {
        var root = _kernels.Root;
        var spacecraft = new Spacecraft(-470101, "FOVLEO", Et(root.GetProperty("epoch").GetDouble()), 1000.0, 3000.0, new Clock("FOVLEO_CLK", 65536));
        foreach (var instrument in root.GetProperty("instruments").EnumerateArray().Where(x => x.GetProperty("spacecraft").GetInt32() == -470101))
        {
            AddInstrument(spacecraft, instrument, instrument.GetProperty("id").GetInt32());
        }

        return spacecraft;
    }

    private static void AddInstrument(Spacecraft spacecraft, JsonElement instrument, int? id)
    {
        string name = instrument.GetProperty("name").GetString();
        double refAngle = instrument.GetProperty("refAngle").GetDouble();
        double crossAngle = instrument.GetProperty("crossAngle").GetDouble();
        var boresight = Vector(instrument.GetProperty("boresight"));
        var refVector = Vector(instrument.GetProperty("refVector"));
        var orientation = Vector(instrument.GetProperty("orientation"));
        switch (instrument.GetProperty("shape").GetString())
        {
            case "CIRCLE":
                spacecraft.AddCircularInstrument(name, refAngle, boresight, refVector, orientation, naifId: id);
                break;
            case "ELLIPSE":
                spacecraft.AddEllipticalInstrument(name, refAngle, crossAngle, boresight, refVector, orientation, naifId: id);
                break;
            default:
                spacecraft.AddRectangularInstrument(name, refAngle, crossAngle, boresight, refVector, orientation, naifId: id);
                break;
        }
    }

    private static bool NearLimb(string label) => label.Contains("limb") && label.Contains("rad");

    [Fact]
    public void InterceptAgreesWithSincpt()
    {
        double worstBody = 0.0, worstLimb = 0.0, worstEpoch = 0.0, worstVector = 0.0;
        string worstBodyCase = null, worstLimbCase = null;
        var observers = new Dictionary<int, ILocalizable>();
        foreach (var c in Reference.Value.GetProperty("sincpt").EnumerateArray())
        {
            int observerId = c.GetProperty("observer").GetInt32();
            double et = c.GetProperty("et").GetDouble();
            if (!observers.TryGetValue(observerId, out var observer))
            {
                observers[observerId] = observer = Observer(observerId, et);
            }

            var target = Target(c.GetProperty("target").GetInt32());
            Assert.Equal(c.GetProperty("frame").GetString(), target.Frame.Name, ignoreCase: true);
            string label = c.GetProperty("label").GetString() + " " + c.GetProperty("aberration").GetString();
            var point = target.Intercept(observer, Vector(c.GetProperty("direction")), Frames.Frame.ICRF, Et(et), ParseAberration(c.GetProperty("aberration").GetString()));
            Assert.True(c.GetProperty("found").GetBoolean() == (point != null), label);
            if (point == null)
            {
                continue;
            }

            double distance = (point.Position - Vector(c.GetProperty("point"))).Magnitude();
            if (NearLimb(label))
            {
                if (distance > worstLimb) (worstLimb, worstLimbCase) = (distance, label);
            }
            else if (distance > worstBody)
            {
                (worstBody, worstBodyCase) = (distance, label);
            }

            worstEpoch = System.Math.Max(worstEpoch, System.Math.Abs(point.TargetEpoch.TimeSpanFromJ2000().TotalSeconds - c.GetProperty("targetEpoch").GetDouble()));
            worstVector = System.Math.Max(worstVector, (point.ObserverToPoint - Vector(c.GetProperty("observerToPoint"))).Magnitude() - distance);
        }

        _output.WriteLine($"MEASURE #999 sincpt_c: body rays {worstBody:E3} m ({worstBodyCase}), near the limb {worstLimb:E3} m ({worstLimbCase}), target epoch {worstEpoch:E3} s");
        Assert.True(worstBody <= BodyRayPointLimit, $"{worstBody} m ({worstBodyCase})");
        Assert.True(worstLimb <= NearLimbPointLimit, $"{worstLimb} m ({worstLimbCase})");
        Assert.True(worstEpoch <= TargetEpochLimit, $"{worstEpoch} s");
    }

    [Fact]
    public void IlluminationAgreesWithIlumin()
    {
        double worst = 0.0, worstVector = 0.0;
        string worstCase = null;
        var observers = new Dictionary<int, ILocalizable>();
        foreach (var c in Reference.Value.GetProperty("sincpt").EnumerateArray().Where(x => x.GetProperty("found").GetBoolean()))
        {
            int observerId = c.GetProperty("observer").GetInt32();
            double et = c.GetProperty("et").GetDouble();
            if (!observers.TryGetValue(observerId, out var observer))
            {
                observers[observerId] = observer = Observer(observerId, et);
            }

            var target = Target(c.GetProperty("target").GetInt32());
            var aberration = ParseAberration(c.GetProperty("aberration").GetString());
            var ilumin = c.GetProperty("ilumin");
            var angles = target.GetIllumination(observer, Vector(c.GetProperty("point")), Et(et), aberration);
            string label = c.GetProperty("label").GetString() + " " + c.GetProperty("aberration").GetString();
            foreach (var (value, name) in new[] { (angles.Phase, "phase"), (angles.Incidence, "incidence"), (angles.Emission, "emission") })
            {
                double difference = System.Math.Abs(value - ilumin.GetProperty(name).GetDouble());
                if (difference > worst) (worst, worstCase) = (difference, label + " " + name);
            }

            worstVector = System.Math.Max(worstVector, (angles.ObserverToPoint - Vector(ilumin.GetProperty("observerToPoint"))).Magnitude());
        }

        _output.WriteLine($"MEASURE #999 ilumin_c: angles {worst:E3} rad ({worstCase}), observer vector {worstVector:E3} m");
        Assert.True(worst <= IlluminationLimit, $"{worst} rad ({worstCase})");
        Assert.True(worstVector <= BodyRayPointLimit, $"{worstVector} m");
    }

    [Fact]
    public void RayInANonInertialFrameIsReadAtTheLightTimeOfItsCentre()
    {
        double worst = 0.0;
        var observer = FovLeo();
        var earth = PlanetsAndMoons.EarthBody;
        foreach (var c in Reference.Value.GetProperty("dref").EnumerateArray())
        {
            Assert.Equal("ITRF93", c.GetProperty("dref").GetString());
            var point = earth.Intercept(observer, Vector(c.GetProperty("direction")), earth.Frame, Et(c.GetProperty("et").GetDouble()),
                ParseAberration(c.GetProperty("aberration").GetString()));
            Assert.True(c.GetProperty("found").GetBoolean() == (point != null));
            if (point != null)
            {
                worst = System.Math.Max(worst, (point.Position - Vector(c.GetProperty("point"))).Magnitude());
            }
        }

        _output.WriteLine($"MEASURE #999 sincpt_c, ray in ITRF93: {worst:E3} m");
        Assert.True(worst <= BodyRayPointLimit, $"{worst} m");
    }

    [Fact]
    public void InstrumentInterceptsAgreeWithSincptInTheInstrumentFrame()
    {
        double worstBoresight = 0.0, worstBoundary = 0.0;
        int incomplete = 0;
        var spacecraft = FovLeo();
        var earth = PlanetsAndMoons.EarthBody;
        foreach (var group in Reference.Value.GetProperty("instruments").EnumerateArray()
                     .GroupBy(c => (Id: int.Parse(c.GetProperty("label").GetString()!.Split(' ')[0]), Et: c.GetProperty("et").GetDouble(), Aberration: c.GetProperty("aberration").GetString())))
        {
            var instrument = spacecraft.Instruments.Single(i => i.NaifId == group.Key.Id);
            var epoch = Et(group.Key.Et);
            var aberration = ParseAberration(group.Key.Aberration);
            var footprint = instrument.GetFootprint(epoch, earth, aberration, boundaryPoints: 8);
            if (!footprint.IsComplete) incomplete++;
            foreach (var c in group)
            {
                bool found = c.GetProperty("found").GetBoolean();
                if (c.GetProperty("label").GetString()!.Contains("boresight"))
                {
                    var boresight = instrument.BoresightIntercept(epoch, earth, aberration);
                    Assert.True(found == (boresight != null));
                    Assert.True(found == (footprint.Boresight != null));
                    if (found)
                    {
                        worstBoresight = System.Math.Max(worstBoresight, (boresight.Position - Vector(c.GetProperty("point"))).Magnitude());
                        Assert.Equal(boresight.Position, footprint.Boresight.Position);
                    }

                    continue;
                }

                if (!found)
                {
                    Assert.False(footprint.IsComplete);
                    continue;
                }

                // getfov_c's boundary vectors are among the directions of a footprint of 8 points
                var expected = Vector(c.GetProperty("point"));
                worstBoundary = System.Math.Max(worstBoundary, footprint.Boundary.Min(p => (p.Position - expected).Magnitude()));
            }
        }

        _output.WriteLine($"MEASURE #999 sincpt_c in the instrument frames: boresights {worstBoresight:E3} m, boundary vectors {worstBoundary:E3} m ({incomplete} incomplete footprints)");
        Assert.True(worstBoresight <= InstrumentPointLimit, $"{worstBoresight} m");
        Assert.True(worstBoundary <= InstrumentPointLimit, $"{worstBoundary} m");
        Assert.True(incomplete > 0, "no footprint crosses the limb");
    }

    [Fact]
    public void ManagedSpacecraftGivenTheKernelStatesAndAttitudeAgreesWithSincpt()
    {
        // A managed spacecraft whose trajectory is the tables of FOVLEO's states and whose attitude is FOVLEO's at the epoch:
        // the managed reads of the observer and of its frame, against sincpt_c on the kernels
        var kernel = FovLeo();
        var earth = PlanetsAndMoons.EarthBody;
        var cases = Reference.Value.GetProperty("instruments").EnumerateArray()
            .Where(c => c.GetProperty("label").GetString()!.EndsWith("boresight -1") && c.GetProperty("found").GetBoolean()).ToArray();
        double worst = 0.0;
        foreach (var epochCases in cases.GroupBy(c => c.GetProperty("et").GetDouble()))
        {
            var epoch = Et(epochCases.Key);
            var states = Enumerable.Range(-6, 13).Select(i => kernel.GetEphemeris(epoch.AddSeconds(10.0 * i), earth, Frames.Frame.ICRF, Aberration.None)).ToArray();
            var managed = new Spacecraft(-470901, "FOVLEOTABLES", 1000.0, states[6]);
            managed.AddPropagatedStates(states);
            var attitude = kernel.Frame.GetStateOrientationToIcrf(epoch);
            ((SpacecraftFrame)managed.Frame).AddStateOrientationToIcrf(new StateOrientation(attitude.Rotation, attitude.AngularVelocity, epoch, managed.Frame));
            foreach (var definition in _kernels.Root.GetProperty("instruments").EnumerateArray().Where(x => x.GetProperty("spacecraft").GetInt32() == -470101))
            {
                AddInstrument(managed, definition, null);
            }

            foreach (var c in epochCases)
            {
                int kernelId = int.Parse(c.GetProperty("label").GetString()!.Split(' ')[0]);
                string name = kernel.Instruments.Single(k => k.NaifId == kernelId).Name;
                var instrument = managed.Instruments.Single(i => i.Name == name);
                var point = instrument.BoresightIntercept(epoch, earth, ParseAberration(c.GetProperty("aberration").GetString()));
                Assert.NotNull(point);
                worst = System.Math.Max(worst, (point.Position - Vector(c.GetProperty("point"))).Magnitude());
            }
        }

        _output.WriteLine($"MEASURE #999 sincpt_c, managed spacecraft of the kernel's states and attitude: {worst:E3} m");
        Assert.True(worst <= InstrumentPointLimit, $"{worst} m");
    }

    [Fact]
    public void SiteFromCoordinatesAgreesWithSincptFromTheStation()
    {
        var site = Reference.Value.GetProperty("site");
        var earth = PlanetsAndMoons.EarthBody;
        var fromCoordinates = new Site(513, "DSS13COORDINATES", earth,
            new Planetodetic(site.GetProperty("longitude").GetDouble(), site.GetProperty("latitude").GetDouble(), site.GetProperty("altitude").GetDouble(),
                ReferenceEllipsoid.Wgs84));
        double worst = 0.0;
        foreach (var c in Reference.Value.GetProperty("sincpt").EnumerateArray()
                     .Where(x => x.GetProperty("observer").GetInt32() == 399013 && x.GetProperty("found").GetBoolean() && !NearLimb(x.GetProperty("label").GetString())))
        {
            var point = PlanetsAndMoons.MoonBody.Intercept(fromCoordinates, Vector(c.GetProperty("direction")), Frames.Frame.ICRF,
                Et(c.GetProperty("et").GetDouble()), ParseAberration(c.GetProperty("aberration").GetString()));
            Assert.NotNull(point);
            worst = System.Math.Max(worst, (point.Position - Vector(c.GetProperty("point"))).Magnitude());
        }

        _output.WriteLine($"MEASURE #999 sincpt_c, site from WGS84 coordinates against the station's SPK: {worst:E3} m");
        Assert.True(worst <= BodyRayPointLimit, $"{worst} m");
    }

    [Fact]
    public void CoordinatesAreOnTheDatum()
    {
        var observer = FovLeo();
        var earth = PlanetsAndMoons.EarthBody;
        foreach (var c in Reference.Value.GetProperty("geodetic").EnumerateArray())
        {
            var epoch = Et(c.GetProperty("et").GetDouble());
            var direction = Vector(c.GetProperty("direction"));
            var onWgs84 = earth.Intercept(observer, direction, Frames.Frame.ICRF, epoch, Aberration.CnS, ReferenceEllipsoid.Wgs84);
            var onShape = earth.Intercept(observer, direction, Frames.Frame.ICRF, epoch, Aberration.CnS, ReferenceEllipsoid.Of(earth));
            var wgs84 = c.GetProperty("wgs84");
            var shape = c.GetProperty("shape");
            Assert.Equal(ReferenceEllipsoid.Wgs84, onWgs84.Planetodetic.Datum);
            // The points within the millimetres of the double ET (InterceptAgreesWithSincpt): 1e-9 rad is 6 mm on the ground
            Assert.Equal(wgs84[0].GetDouble(), onWgs84.Planetodetic.Longitude, 1e-9);
            Assert.Equal(wgs84[1].GetDouble(), onWgs84.Planetodetic.Latitude, 1e-9);
            Assert.Equal(wgs84[2].GetDouble(), onWgs84.Planetodetic.Altitude, 1e-6);
            Assert.InRange(onWgs84.Planetodetic.Altitude, -0.415, -0.399);
            Assert.Equal(shape[1].GetDouble(), onShape.Planetodetic.Latitude, 1e-9);
            Assert.Equal(0.0, onShape.Planetodetic.Altitude, 1e-5);
            // The same point on both datums; the datum is that of the coordinates only
            Assert.Equal(onWgs84.Position, onShape.Position);
            // The observer's altitude on the datum: under "+S" ObserverToPoint is the apparent vector, so the observer's
            // position is not Position - ObserverToPoint; the NONE intercept gives it exactly
            var geometric = earth.Intercept(observer, direction, Frames.Frame.ICRF, epoch, Aberration.None, ReferenceEllipsoid.Wgs84);
            Assert.Equal(ReferenceEllipsoid.Wgs84.ToPlanetodetic(geometric.Position - geometric.ObserverToPoint).Altitude, geometric.ObserverAltitude, 1e-6);
            // With the light time the body is read 1.4 ms earlier, which moves it by its 30 km/s about the Sun: 43 m at most
            Assert.Equal(geometric.ObserverAltitude, onWgs84.ObserverAltitude, 50.0);
            Assert.Equal(Planetocentric.FromBodyFixed(onWgs84.Position), onWgs84.Planetocentric);
            Assert.Equal(onWgs84.ObserverToPoint.Magnitude(), onWgs84.Range);
            Assert.Same(earth, onWgs84.Body);
            Assert.Same(observer, onWgs84.Observer);
            Assert.Equal(earth.Frame, onWgs84.Frame);
            Assert.Equal(Aberration.CnS, onWgs84.Aberration);
            Assert.True(onWgs84.Epoch.EqualsExact(epoch));
        }
    }

    [Fact]
    public void SurfacePointGetIlluminationIsTheBodyCall()
    {
        var observer = FovLeo();
        var earth = PlanetsAndMoons.EarthBody;
        var c = Reference.Value.GetProperty("geodetic")[0];
        var epoch = Et(c.GetProperty("et").GetDouble());
        var point = earth.Intercept(observer, Vector(c.GetProperty("direction")), Frames.Frame.ICRF, epoch, Aberration.LtS);
        var fromPoint = point.GetIllumination();
        var fromBody = earth.GetIllumination(observer, point.Position, epoch, Aberration.LtS);
        Assert.Equal(fromBody.Phase, fromPoint.Phase);
        Assert.Equal(fromBody.Incidence, fromPoint.Incidence);
        Assert.Equal(fromBody.Emission, fromPoint.Emission);
        Assert.Equal(fromBody.ObserverToPoint, fromPoint.ObserverToPoint);
        Assert.True(fromBody.TargetEpoch.EqualsExact(fromPoint.TargetEpoch));

        // Another source: the Moon lights the point from another direction
        var byMoon = point.GetIllumination(PlanetsAndMoons.MoonBody);
        Assert.NotEqual(fromPoint.Incidence, byMoon.Incidence);
        Assert.Equal(fromPoint.Emission, byMoon.Emission);
    }

    [Fact]
    public void DirectionInAFrameCentredOnAThirdObject()
    {
        // sincpt_c reads a non-inertial frame of the ray at the epoch minus the light time from the observer to its centre:
        // the Moon's frame for a ray toward the Earth, a site's frame, another spacecraft's frame
        var observer = FovLeo();
        var earth = PlanetsAndMoons.EarthBody;
        var moon = PlanetsAndMoons.MoonBody;
        var c = Reference.Value.GetProperty("geodetic")[1];
        var epoch = Et(c.GetProperty("et").GetDouble());
        var icrf = Vector(c.GetProperty("direction"));
        var expected = earth.Intercept(observer, icrf, Frames.Frame.ICRF, epoch, Aberration.LT);

        void Check(Frames.Frame frame, ILocalizable centre)
        {
            double lightTime = centre.GetEphemeris(epoch, observer, Frames.Frame.ICRF, Aberration.None).Position.Magnitude() / IO.Astrodynamics.Constants.SpeedOfLight;
            var frameEpoch = epoch.AddSeconds(-lightTime);
            var inFrame = icrf.Rotate(frame.GetRotationToICRF(frameEpoch).Conjugate());
            var point = earth.Intercept(observer, inFrame, frame, epoch, Aberration.LT);
            Assert.True((point.Position - expected.Position).Magnitude() < 1e-3, $"{frame.Name}: {(point.Position - expected.Position).Magnitude()} m");
        }

        Check(moon.Frame, moon);
        var site = new Site(516, "IOA999FRAMESITE", earth, new Planetodetic(0.2, 0.5, 100.0, ReferenceEllipsoid.Wgs84));
        Check(site.Frame, site);
        // A managed spacecraft 10 km from the observer, its frame given one attitude
        var near = observer.GetEphemeris(epoch, earth, Frames.Frame.ICRF, Aberration.None);
        var other = new Spacecraft(-470902, "IOA999OTHER", 1000.0, new StateVector(near.Position + new Vector3(1.0e4, 0.0, 0.0), near.Velocity, earth, epoch, Frames.Frame.ICRF));
        ((SpacecraftFrame)other.Frame).AddStateOrientationToIcrf(new StateOrientation(new Quaternion(0.9, 0.1, 0.3, 0.2).Normalize(), Vector3.Zero, epoch, other.Frame));
        Check(other.Frame, other);

        // A frame SPICE defines about an object the library cannot read as a body, here the CK frame of FOVLEO by name
        Assert.Throws<InvalidOperationException>(() => earth.Intercept(PlanetsAndMoons.MoonBody, icrf, new Frames.Frame("FOVLEO_FRAME"), epoch, Aberration.LT));
    }
}
