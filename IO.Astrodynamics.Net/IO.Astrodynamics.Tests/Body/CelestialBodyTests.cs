using System;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Body;

public class CelestialBodyTests
{
    private readonly ITestOutputHelper _output;

    public CelestialBodyTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    [Fact]
    public void Create()
    {
        CelestialBody earth = PlanetsAndMoons.EarthBody;

        Assert.Equal(399, earth.NaifId);
        Assert.Equal("EARTH", earth.Name);
        Assert.Equal("ITRF93", earth.Frame.Name);
        Assert.Equal(3.9860043550702262E+14, earth.GM);
        Assert.Equal(5.9721683997875828E+24, earth.Mass);
        Assert.Equal(6356751.9, earth.PolarRadius);
        Assert.Equal(6378136.6, earth.EquatorialRadius);
        Assert.Equal(0.0033528131084554157, earth.Flattening);
        Assert.Equal(1, (earth.InitialOrbitalParameters.Observer as Astrodynamics.Body.CelestialItem)?.Satellites.Count);
    }

    [Fact]
    public void Create2()
    {
        CelestialBody earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ECLIPJ2000, TimeSystem.Time.J2000Tdb);

        Assert.Equal(399, earth.NaifId);
        Assert.Equal("EARTH", earth.Name);
        Assert.Equal("ITRF93", earth.Frame.Name);
        Assert.Equal(3.9860043550702262E+14, earth.GM);
        Assert.Equal(5.9721683997875828E+24, earth.Mass);
        Assert.Equal(6356751.9, earth.PolarRadius);
        Assert.Equal(6378136.6, earth.EquatorialRadius);
        Assert.Equal(0.0033528131084554157, earth.Flattening);
        Assert.Equal(1, (earth.InitialOrbitalParameters.Observer as Astrodynamics.Body.CelestialItem)?.Satellites.Count);
    }

    [Fact]
    public void CreateFromNaifObject()
    {
        CelestialBody moon = new CelestialBody(PlanetsAndMoons.Moon);
        Assert.Equal("MOON", moon.Name);
        Assert.Equal(301, moon.NaifId);
        Assert.Equal(0.0, moon.Flattening);
        Assert.Equal(1737400.0, moon.EquatorialRadius);
        Assert.Equal(4902800118457.5488, moon.GM);
        Assert.Equal(1737400.0, moon.PolarRadius);
        Assert.Equal(66482232.215627894, moon.SphereOfInfluence,5);
        Assert.Equal(7.3457892489962231E+22, moon.Mass);
        Assert.NotNull(moon.InitialOrbitalParameters);
        Assert.Equal(3, moon.InitialOrbitalParameters.Observer.NaifId);
        LabelAssert.Equal(TimeSystem.Time.J2000Tdb, moon.InitialOrbitalParameters.Epoch);
        Assert.Equal(new Vector3(-288065172.3454155, -271638576.61683005, 35830480.397877164), moon.InitialOrbitalParameters.ToStateVector().Position, TestHelpers.VectorComparer);
        Assert.Equal(new Vector3(635.7121052811876, -722.1021012684569, -11.36665431333672), moon.InitialOrbitalParameters.ToStateVector().Velocity, TestHelpers.VectorComparer);
        Assert.Equal(Frames.Frame.ECLIPJ2000, moon.InitialOrbitalParameters.Frame);
    }

    [Fact]
    public void FindOccultationsEclipse()
    {
        var moon = TestHelpers.MoonAt20011214;
        var earth = TestHelpers.EarthAtJ2000;
        var sun = TestHelpers.Sun;
        var res = earth.FindOccultationWindows(new Window(TimeSystem.Time.CreateTdb(61473664.183390938), TimeSystem.Time.CreateTdb(61646464.183445148)), sun, moon, new OccultationSearchOptions { Step = TimeSpan.FromMinutes(60.0), TargetShape = ShapeType.Ellipsoid, FrontShape = ShapeType.Ellipsoid }).ToArray();
        Assert.Single(res);

        // CSPICE gfoclt (tools/occultation_reference, converged to 1e-9 s), TDB seconds past J2000
        Assert.Equal(TimeSystem.Time.CreateTdb(61632650.573219478), res[0].StartDate, TestHelpers.TimeComparer);
        Assert.Equal(TimeSystem.Time.CreateTdb(61637793.019317344), res[0].EndDate, TestHelpers.TimeComparer);
    }

    [Fact]
    public void FindWindowsOnDistanceConstraint()
    {
        var res = TestHelpers.MoonAtJ2000.FindDistanceWindows(new Window(TimeSystem.Time.Parse("2000-01-01 12:00:00.0000 TDB"), TimeSystem.Time.Parse("2000-04-01 12:00:00.0000 TDB")), TestHelpers.EarthAtJ2000, RelationalOperator.GreaterThan, 400000000, new WindowSearchOptions { Step = TimeSpan.FromSeconds(86400.0) });
        // CSPICE gfdist (tools/geometry_reference, converged to 1e-9 s); the first window holds at the start of the search
        // window (#461: it started 18.5 h before it)
        var windows = res as Window[] ?? res.ToArray();
        GeometryReference.AssertWindows(null, "earth_moon_distance > 400000 km", windows, GeometryReference.ThresholdCrossing);
        LabelAssert.Equal(TimeSystem.Time.Parse("2000-01-01 12:00:00.0000 TDB"), windows[0].StartDate);
    }

    [Fact]
    public void AngularSize()
    {
        var sun = TestHelpers.Sun;
        var earth = TestHelpers.EarthAtJ2000;
        var res = sun.AngularSize(earth.GetEphemeris(TimeSystem.Time.J2000Tdb, sun, Frames.Frame.ECLIPJ2000, Aberration.None).Position.Magnitude());
        Assert.Equal(0.009459, res, 6);
    }

    [Fact]
    public void GetMass()
    {
        var earth = TestHelpers.EarthAtJ2000;
        Assert.Equal(5.9721683997875828E+24, earth.Mass);
    }

    [Fact]
    public void Pallas_BuildsWithTheKernelGm()
    {
        // A GM in gm_de440.tpc and no RADII in pck00011.tpc: the failed RADII read left GM 0 and the frame unread, so the
        // body could not be built (#672). The GM is the kernel text's, to SPICE's parse; the frame that of cnmfrm_c
        double expected = KernelTextValues.GravitationalParameter(2000002);
        for (int i = 0; i < 3; i++)
        {
            var pallas = new CelestialBody(2000002);
            Assert.Equal("PALLAS", pallas.Name);
            Assert.True(KernelTextValues.UlpDistance(expected, pallas.GM) <= KernelTextValues.SpiceParseUlps,
                $"GM {pallas.GM:R}, the kernel text gives {expected:R}");
            Assert.Equal(pallas.GM / IO.Astrodynamics.Constants.GravitationalConstant, pallas.Mass);
            Assert.Equal("IAU_PALLAS", pallas.Frame.Name);
            Assert.Equal(0.0, pallas.EquatorialRadius);
            Assert.Equal(0.0, pallas.Flattening);
            Assert.Null(pallas.InitialOrbitalParameters);
        }
    }

    [Fact]
    public void Kerberos_WithoutFrame_Throws()
    {
        // KERBEROS has a GM and no body-fixed frame (cnmfrm_c finds none): the body cannot be built, every time (#672)
        for (int i = 0; i < 3; i++)
        {
            var e = Assert.Throws<InvalidOperationException>(() => new CelestialBody(904));
            Assert.Contains("frame", e.Message);
        }
    }

    [Fact]
    public void CelestialBodyToString()
    {
        var earth = TestHelpers.EarthAtJ2000;
        var res = earth.ToString();

        // Every value parses back to its property (#681: Mass, GM and the radii were printed to 7 digits, GM under
        // "m^3.s^2", 8.9e-8 relative off), against the text of the kernels, read independently of CSPICE's pool: GM within
        // 1 ulp of gm_de440.tpc's BODY399_GM times 1e9 (1 ulp measured, CSPICE's parse), the radii exactly pck00011.tpc's
        // BODY399_RADII times 1000; every title right-aligned in its column
        Assert.All(res.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries), line => Assert.Equal(" : ", line.Substring(30, 3)));
        Assert.Equal("Planet", ToStringLines.Value(res, "Type :"));
        Assert.Equal("399", ToStringLines.Value(res, "Identifier :"));
        Assert.Equal("EARTH", ToStringLines.Value(res, "Name :"));
        Assert.Equal("ITRF93", ToStringLines.Value(res, "Fixed frame :"));
        Assert.Equal(earth.Mass, ToStringLines.Number(res, "Mass (kg) :"));
        var gm = ToStringLines.Number(res, "GM (m^3/s^2) :");
        Assert.Equal(earth.GM, gm);
        var gmText = TextKernelReference.Read(Path.Combine(Constants.SolarSystemKernelPath.FullName, "gm_de440.tpc"), "BODY399_GM").Single() * 1e9;
        Assert.True(System.Math.Abs(BitConverter.DoubleToInt64Bits(gm) - BitConverter.DoubleToInt64Bits(gmText)) <= 1, $"GM {gm:R}, kernel text {gmText:R}");
        var radii = TextKernelReference.Read(Path.Combine(Constants.SolarSystemKernelPath.FullName, "pck00011.tpc"), "BODY399_RADII");
        Assert.Equal(radii[0] * 1000.0, ToStringLines.Number(res, "Equatorial radius (m) :"));
        Assert.Equal(radii[2] * 1000.0, ToStringLines.Number(res, "Polar radius (m) :"));
        Assert.Equal(earth.EquatorialRadius, ToStringLines.Number(res, "Equatorial radius (m) :"));
        Assert.Equal(earth.PolarRadius, ToStringLines.Number(res, "Polar radius (m) :"));
        Assert.Equal(earth.Flattening, ToStringLines.Number(res, "Flattening :"));
        Assert.Equal(earth.J2, ToStringLines.Number(res, "J2 :"));
        Assert.Equal(earth.J3, ToStringLines.Number(res, "J3 :"));
        Assert.Equal(earth.J4, ToStringLines.Number(res, "J4 :"));
    }

    [Fact]
    public void Equality()
    {
        var earth1 = PlanetsAndMoons.EarthBody;
        var earth2 = PlanetsAndMoons.EarthBody;
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        Assert.Equal(earth1, earth2);
        Assert.NotEqual(earth1, moon);
        Assert.False(earth1 == null);
        Assert.True(earth1.Equals(earth2));
        Assert.True(earth1.Equals(earth1));
        Assert.True(earth1.Equals((object)earth2));
        Assert.True(earth1.Equals((object)earth1));
        Assert.False(earth1.Equals(null));
        Assert.False(earth1.Equals((object)null));
        Assert.False(earth1.Equals(null));
    }

    [Fact]
    public void GetEphemeris()
    {
        var earth = PlanetsAndMoons.EarthBody;
        var res = earth.GetEphemeris(new Window(TimeSystem.Time.J2000Tdb, TimeSpan.FromDays(1.0)), TestHelpers.Sun, Frames.Frame.ICRF, Aberration.None,
            TimeSpan.FromDays(1.0)).ToArray();
        Assert.Equal(2, res.Length);
        Assert.Equal(
            new StateVector(new Vector3(-29069076368.64741, 132303142494.37561, 57359794320.98976), new Vector3(-29695.854459557304, -5497.347182651619, -2382.9422283991967),
                TestHelpers.Sun, TimeSystem.Time.J2000Tdb + TimeSpan.FromDays(1.0), Frames.Frame.ICRF), res.ElementAt(1).ToStateVector(), TestHelpers.StateVectorComparer);
    }
    
    [Fact]
    public void GetEphemerisUTC()
    {
        var earth = PlanetsAndMoons.EarthBody;
        var res = earth.GetEphemeris(new Window(TimeSystem.Time.J2000Utc, TimeSpan.FromDays(1.0)), TestHelpers.Sun, Frames.Frame.ICRF, Aberration.None,
            TimeSpan.FromDays(1.0)).ToArray();
        Assert.Equal(2, res.Length);
        Assert.Equal(
            new StateVector(new Vector3(-29070982363.61077, 132302789641.47415, 57359641369.38879), new Vector3(-29695.777755257383, -5497.7027267302865, -2383.0961958293515),
                TestHelpers.Sun, TimeSystem.Time.J2000Utc + TimeSpan.FromDays(1.0), Frames.Frame.ICRF), res.ElementAt(1).ToStateVector(), TestHelpers.StateVectorComparer);
    }
    
    [Fact]
    public void GetEphemerisLT()
    {
        var earth = PlanetsAndMoons.MoonBody;
        var res = earth.GetEphemeris(new Window(TimeSystem.Time.J2000Tdb, TimeSpan.FromDays(1.0)), TestHelpers.EarthAtJ2000, Frames.Frame.ICRF, Aberration.LT,
            TimeSpan.FromDays(1.0)).ToArray();
        Assert.Equal(2, res.Length);
        Assert.Equal(
            new StateVector(new Vector3(-291569264.4896507, -266709187.1624887, -76099155.24410456), new Vector3(643.5306148397189, -666.0818144079909, -301.3228320910102),
                TestHelpers.Earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF), res.ElementAt(0).ToStateVector(), TestHelpers.StateVectorComparer);
    }

    [Fact]
    public void AngularSeparation()
    {
        var res = TestHelpers.EarthAtJ2000.AngularSeparation(TimeSystem.Time.J2000Tdb, TestHelpers.MoonAtJ2000, TestHelpers.Sun, Aberration.None);
        Assert.Equal(0.9984998794278185, res,6);
    }

    [Fact]
    public void AngularSeparationFromOrbitalParameters()
    {
        var res = TestHelpers.Sun.AngularSeparation(TimeSystem.Time.J2000Tdb, TestHelpers.MoonAtJ2000, TestHelpers.EarthAtJ2000.InitialOrbitalParameters, Aberration.None);
        Assert.Equal(0.9984998794278185, res, 12);
    }

    // #680: a target at the position of the observer has no direction; the angle is 0 by Vector3.Angle's convention, the
    // zero vector going through the library's lenient helper (the public Normalize throws for it)
    [Fact]
    public void AngularSeparationFromOrbitalParameters_OfACoincidentTarget_IsZero()
    {
        var moonFromEarth = TestHelpers.MoonAtJ2000.GetEphemeris(TimeSystem.Time.J2000Tdb, TestHelpers.EarthAtJ2000, Frames.Frame.ICRF,
            Aberration.None);
        var res = TestHelpers.Sun.AngularSeparation(TimeSystem.Time.J2000Tdb, TestHelpers.MoonAtJ2000, moonFromEarth, Aberration.None);
        Assert.Equal(0.0, res);
    }

    [Fact]
    public void SubObserverPoint()
    {
        var moon = TestHelpers.MoonAtJ2000;
        var res = moon.SubObserverPoint(TestHelpers.EarthAtJ2000, TimeSystem.Time.J2000Tdb, Aberration.None);
        Assert.Equal(-10.898058559403337, res.Latitude * Constants.RAD_DEG, 3);
        Assert.Equal(-57.746601395904747, res.Longitude * Constants.RAD_DEG, 3);
        Assert.Equal(402448639.88732123, res.Radius, 0);
    }

    [Fact]
    public void RadiusFromLatitude()
    {
        var earth = TestHelpers.EarthAtJ2000;
        var res1 = earth.RadiusFromPlanetocentricLatitude(0.0);
        var res2 = earth.RadiusFromPlanetocentricLatitude(Astrodynamics.Constants.HalfPi);
        var res3 = earth.RadiusFromPlanetocentricLatitude(-Astrodynamics.Constants.HalfPi);
        Assert.Equal(earth.EquatorialRadius, res1, 6);
        Assert.Equal(earth.PolarRadius, res2, 6);
        Assert.Equal(earth.PolarRadius, res3, 6);
    }

    [Fact]
    public void GetOrientation()
    {
        var orientation = TestHelpers.EarthAtJ2000.GetOrientation(Frames.Frame.ICRF, TimeSystem.Time.J2000Tdb);
        Assert.Equal(new Vector3(-1.9637713280171745E-09, -2.0389347198634933E-09, 7.29211506433339E-05), orientation.AngularVelocity,TestHelpers.VectorComparer);
        Assert.Equal(new Quaternion(0.7671312120778745, -1.8618836714990174E-05, 8.468840548096465E-07, 0.6414902205868405), orientation.Rotation,TestHelpers.QuaternionComparer);
        LabelAssert.Equal(TimeSystem.Time.J2000Tdb, orientation.Epoch);
        Assert.Equal(Frames.Frame.ICRF, orientation.ReferenceFrame);
    }

    [Fact]
    public void EarthSideralRotationPerdiod()
    {
        var duration = TestHelpers.EarthAtJ2000.SiderealRotationPeriod(TimeSystem.Time.J2000Tdb);
        Assert.Equal(TimeSpan.FromTicks(861640998101), duration);
    }

    [Fact]
    public void MoonSideralRotationPerdiod()
    {
        var duration = TestHelpers.MoonAtJ2000.SiderealRotationPeriod(TimeSystem.Time.J2000Tdb);
        Assert.Equal(TimeSpan.FromTicks(23603596749416), duration);
    }

    [Fact]
    public void GeosynchronousOrbit()
    {
        var orbit = TestHelpers.EarthAtJ2000.GeosynchronousOrbit(0.0, 0.0, new TimeSystem.Time(new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), TimeScale.TDB));
        Assert.Equal(42164171.960633017, orbit.ToStateVector().Position.Magnitude(),3);
        Assert.Equal(3074.6599900324436, orbit.ToStateVector().Velocity.Magnitude(),3);
        Assert.Equal(Frames.Frame.ICRF, orbit.Frame);
    }

    [Fact]
    public void GeosynchronousOrbit2()
    {
        var orbit = TestHelpers.EarthAtJ2000.GeosynchronousOrbit(1.0, 1.0, new TimeSystem.Time(new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), TimeScale.TDB));
        Assert.Equal(42164171.960633025, orbit.ToStateVector().Position.Magnitude(), 3);
        Assert.Equal(3074.6599898500763, orbit.ToStateVector().Velocity.Magnitude(), 3);
        Assert.Equal(Frames.Frame.ICRF, orbit.Frame);
        Assert.Equal(42164171.960633025, orbit.SemiMajorAxis(), 3);
        Assert.Equal(0.0, orbit.Eccentricity());
        Assert.Equal(1.0, orbit.Inclination(), 2);
        Assert.Equal(1.1804318466570587, orbit.AscendingNode(), 2);
        Assert.Equal(1.569, orbit.ArgumentOfPeriapsis(), 2);
        Assert.Equal(0.0, orbit.MeanAnomaly(), 2);
        Assert.Equal(new Vector3(-20992029.305278853, 8679264.324252827, 35522140.60951446), orbit.ToStateVector().Position, TestHelpers.VectorComparer);
        Assert.Equal(new Vector3(-1171.3783810266016, -2842.7805399479103, 2.354430257176734), orbit.ToStateVector().Velocity, TestHelpers.VectorComparer);
    }

    [Fact]
    public void GeosynchronousOrbitOfDeclaredPeriod()
    {
        // Geosynchronous 001 of the conformance suite: (0, 0) at 2021-01-01 00:00:00 TDB, T = 86164.0998101 s.
        var earth = TestHelpers.EarthAtJ2000;
        var epoch = new TimeSystem.Time(new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), TimeScale.TDB);
        var period = TimeSpan.FromTicks(861640998101);
        var orbit = earth.GeosynchronousOrbit(0.0, 0.0, epoch, period);

        // Closed form a = (GM T² / 4π²)^(1/3)
        var a = System.Math.Cbrt(earth.GM * 86164.0998101 * 86164.0998101 / (4.0 * System.Math.PI * System.Math.PI));
        Assert.Equal(a, orbit.SemiMajorAxis(), 1e-15 * a);
        Assert.Equal(0.0, orbit.Eccentricity());
        Assert.Equal(0.0, orbit.MeanAnomaly());
        Assert.Equal(Frames.Frame.ICRF, orbit.Frame);

        // CSPICE N0067 (spiceypy), the method of the geosynchronous study of Astrodynamics#457 with the radius of the
        // declared period, on the kernels of Data/SolarSystem (gm_de440.tpc, earth_latest_high_prec.bpc),
        // computed 2026-10-27: a = 42164.172439443049 km, r and v in J2000 below, i = 0.0020078681590275779 rad,
        // RAAN = 1.5712262609961554 rad. Worst deltas over Linux x64, Windows x64 and macOS arm64 (CI run 43773937161,
        // 2026-11-15): a 2.980e-8 m (Windows; 2.235e-8 on Linux and macOS), position 3.840e-8 m (Windows; 3.332e-8),
        // velocity 2.449e-12 m/s (Windows; 2.274e-12), i 1.258e-17 rad and RAAN 3.553e-15 rad on the three; thresholds
        // twice these, rounded up at the second digit.
        Assert.Equal(42164172.439443049, orbit.SemiMajorAxis(), 6.0e-8);
        var sv = orbit.ToStateVector();
        var position = new Vector3(-7546190.0544189948, 41483396.976059448, 15115.963054568274);
        var velocity = new Vector3(-3025.0109437580854, -550.27796615719915, 6.0743057843516786);
        _output.WriteLine($"MEASURE geosynchronous 001 against CSPICE: a {System.Math.Abs(orbit.SemiMajorAxis() - 42164172.439443049):E3} m, " +
                          $"position {(sv.Position - position).Magnitude():E3} m, velocity {(sv.Velocity - velocity).Magnitude():E3} m/s, " +
                          $"i {System.Math.Abs(orbit.Inclination() - 0.0020078681590275779):E3} rad, RAAN {System.Math.Abs(orbit.AscendingNode() - 1.5712262609961554):E3} rad");
        Assert.True((sv.Position - position).Magnitude() < 7.7e-8, $"position delta {(sv.Position - position).Magnitude()} m");
        Assert.True((sv.Velocity - velocity).Magnitude() < 4.9e-12, $"velocity delta {(sv.Velocity - velocity).Magnitude()} m/s");
        Assert.Equal(0.0020078681590275779, orbit.Inclination(), 2.6e-17);
        Assert.Equal(1.5712262609961554, orbit.AscendingNode(), 7.2e-15);
    }

    [Fact]
    public void GeosynchronousOrbitOfDeclaredPeriodEqualsSiderealPeriodOrbit()
    {
        var earth = TestHelpers.EarthAtJ2000;
        var epoch = new TimeSystem.Time(new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), TimeScale.TDB);
        var expected = earth.GeosynchronousOrbit(1.0, 1.0, epoch);
        var orbit = earth.GeosynchronousOrbit(1.0, 1.0, epoch, earth.SiderealRotationPeriod(epoch));
        Assert.Equal(expected.SemiMajorAxis(), orbit.SemiMajorAxis());
        Assert.Equal(expected.Inclination(), orbit.Inclination());
        Assert.Equal(expected.AscendingNode(), orbit.AscendingNode());
        Assert.Equal(expected.ArgumentOfPeriapsis(), orbit.ArgumentOfPeriapsis());
    }

    [Fact]
    public void GeosynchronousOrbitOfDeclaredPeriodThrowsOnInvalidArguments()
    {
        var earth = TestHelpers.EarthAtJ2000;
        var epoch = new TimeSystem.Time(new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), TimeScale.TDB);
        var period = TimeSpan.FromSeconds(86164.0998101);
        Assert.Throws<ArgumentOutOfRangeException>(() => earth.GeosynchronousOrbit(4.0, 0.0, epoch, period));
        Assert.Throws<ArgumentOutOfRangeException>(() => earth.GeosynchronousOrbit(0.0, -2.0, epoch, period));
        Assert.Throws<ArgumentOutOfRangeException>(() => earth.GeosynchronousOrbit(0.0, 0.0, epoch, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => earth.GeosynchronousOrbit(0.0, 0.0, epoch, TimeSpan.FromSeconds(-1.0)));
    }

    [Fact]
    public void GeosynchronousOrbitThrowsOnInvalidLongitude()
    {
        var epoch = new TimeSystem.Time(new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), TimeScale.TDB);
        Assert.Throws<ArgumentOutOfRangeException>(() => TestHelpers.EarthAtJ2000.GeosynchronousOrbit(4.0, 0.0, epoch));
        Assert.Throws<ArgumentOutOfRangeException>(() => TestHelpers.EarthAtJ2000.GeosynchronousOrbit(-4.0, 0.0, epoch));
    }

    [Fact]
    public void GeosynchronousOrbitThrowsOnInvalidLatitude()
    {
        var epoch = new TimeSystem.Time(new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), TimeScale.TDB);
        Assert.Throws<ArgumentOutOfRangeException>(() => TestHelpers.EarthAtJ2000.GeosynchronousOrbit(0.0, 2.0, epoch));
        Assert.Throws<ArgumentOutOfRangeException>(() => TestHelpers.EarthAtJ2000.GeosynchronousOrbit(0.0, -2.0, epoch));
    }

    [Fact]
    public void TrueSolarDayJan()
    {
        var res1 = TestHelpers.Earth.TrueSolarDay(new TimeSystem.Time(new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), TimeScale.TDB));
        Assert.Equal(86407.306035452566, res1.TotalSeconds, 3);
    }

    [Fact]
    public void TrueSolarDayJMar()
    {
        var res1 = TestHelpers.Earth.TrueSolarDay(new TimeSystem.Time(new DateTime(2021, 3, 26, 0, 0, 0, DateTimeKind.Unspecified), TimeScale.TDB));
        Assert.Equal(86400.359507999994, res1.TotalSeconds, 3);
    }

    [Fact]
    public void TrueSolarDayJul()
    {
        var res1 = TestHelpers.Earth.TrueSolarDay(new TimeSystem.Time(new DateTime(2021, 7, 25, 0, 0, 0, DateTimeKind.Unspecified), TimeScale.TDB));
        Assert.Equal(86392.011764653842, res1.TotalSeconds, 3);
    }

    [Fact]
    public void TrueSolarDayDec()
    {
        var res1 = TestHelpers.Earth.TrueSolarDay(new TimeSystem.Time(new DateTime(2021, 12, 22, 0, 0, 0, DateTimeKind.Unspecified), TimeScale.TDB));
        Assert.Equal(86407.114275442393, res1.TotalSeconds, 3);
    }

    [Fact]
    public void SunSynchronousOrbit()
    {
        var epoch = new TimeSystem.Time(new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), TimeScale.TDB);
        var res = TestHelpers.Earth.SunSynchronousOrbit(7080636.3, 0.0001724, epoch);
        Assert.Equal(7080636.3, res.SemiMajorAxis());
        Assert.Equal(0.0001724, res.Eccentricity(), 6);
        Assert.Equal(98.208156353447507, res.Inclination() * Astrodynamics.Constants.Rad2Deg, 3);
        Assert.Equal(11.457000000000001, res.AscendingNode() * Astrodynamics.Constants.Rad2Deg, 3);
        Assert.Equal(270.0, res.ArgumentOfPeriapsis() * Astrodynamics.Constants.Rad2Deg, 3);
        Assert.Equal(270.0, res.TrueAnomaly() * Astrodynamics.Constants.Rad2Deg, 3);
        Assert.Equal(270.01999999999998, res.MeanAnomaly() * Astrodynamics.Constants.Rad2Deg, 3);
        LabelAssert.Equal(epoch, res.Epoch);
    }

    [Fact]
    public void PhaseHelioSynchronousOrbit()
    {
        var epoch = new TimeSystem.Time(new DateTime(2021, 11, 22, 0, 0, 0, DateTimeKind.Unspecified), TimeScale.TDB);
        var res = TestHelpers.Earth.SunSynchronousOrbit(0.0001724, epoch, 14);
        Assert.Equal(7272221.8764740741, res.SemiMajorAxis(), 3);
        Assert.Equal(0.0001724, res.Eccentricity(), 6);
        Assert.Equal(99.018, res.Inclination() * Astrodynamics.Constants.Rad2Deg, 3);
        Assert.Equal(327.43000000000001, res.AscendingNode() * Astrodynamics.Constants.Rad2Deg, 3);
        Assert.Equal(270.0, res.ArgumentOfPeriapsis() * Astrodynamics.Constants.Rad2Deg, 3);
        Assert.Equal(270.0, res.TrueAnomaly() * Astrodynamics.Constants.Rad2Deg, 3);
        Assert.Equal(270.01999999999998, res.MeanAnomaly() * Astrodynamics.Constants.Rad2Deg, 3);
        LabelAssert.Equal(epoch, res.Epoch);
    }

    [Fact]
    public void GeopotentialModelReader()
    {
        GeopotentialModelReader geopotentialModelReader =
            new GeopotentialModelReader(new StreamReader(new FileStream(Path.Combine(Constants.SolarSystemKernelPath.ToString(), "EGM2008_to70_TideFree"), FileMode.Open, FileAccess.Read, FileShare.Read)));
        Assert.Equal(new GeopotentialCoefficient(4, 1, -0.536157389388867E-06, -0.473567346518086E-06, 0.4568074333E-11, 0.4684043490E-11),
            geopotentialModelReader.ReadCoefficient(4, 1));
    }

    [Fact]
    public void GeopotentialModelReaderException()
    {
        GeopotentialModelReader geopotentialModelReader =
            new GeopotentialModelReader(new StreamReader(new FileStream(Path.Combine(Constants.SolarSystemKernelPath.ToString(), "EGM2008_to70_TideFree"), FileMode.Open, FileAccess.Read, FileShare.Read)));
        Assert.Throws<ArgumentException>(() => geopotentialModelReader.ReadCoefficient(4, 5));
    }

    [Fact]
    public void IsOccultedNone()
    {
        Assert.Equal(OccultationType.None, CelestialItem.IsOcculted(3.0, 2.0, 4.0));
        Assert.Equal(OccultationType.None, CelestialItem.IsOcculted(3.0, 4.0, 2.0));
    }

    [Fact]
    public void IsOccultedPartial()
    {
        Assert.Equal(OccultationType.Partial, CelestialItem.IsOcculted(2.0, 2.0, 4.0));
        Assert.Equal(OccultationType.Partial, CelestialItem.IsOcculted(2.0, 4.0, 2.0));
    }

    [Fact]
    public void IsOccultedFull()
    {
        Assert.Equal(OccultationType.Full, CelestialItem.IsOcculted(1.0, 2.0, 4.0));
    }

    [Fact]
    public void IsOccultedAnnular()
    {
        Assert.Equal(OccultationType.Annular, CelestialItem.IsOcculted(1.0, 4.0, 2.0));
    }

    [Fact]
    public void ShadowFractionNone()
    {
        // No occultation: angular separation larger than sum of radii
        Assert.Equal(0.0, CelestialItem.ShadowFraction(3.0, 2.0, 4.0));
        Assert.Equal(0.0, CelestialItem.ShadowFraction(3.0, 4.0, 2.0));
    }

    [Fact]
    public void ShadowFractionFull()
    {
        // Total eclipse: occluding body completely covers the light source
        Assert.Equal(1.0, CelestialItem.ShadowFraction(0.5, 2.0, 4.0));
    }

    [Fact]
    public void ShadowFractionAnnular()
    {
        // Annular eclipse: occluding body fully inside the sun disc
        // rOcc = 1.0, rSun = 2.0, fraction = (1.0^2)/(2.0^2) = 0.25
        Assert.Equal(0.25, CelestialItem.ShadowFraction(0.5, 4.0, 2.0));
    }

    [Fact]
    public void ShadowFractionPartial()
    {
        // Partial eclipse: between no occultation and full/annular
        var fraction = CelestialItem.ShadowFraction(2.0, 2.0, 4.0);
        Assert.True(fraction > 0.0);
        Assert.True(fraction < 1.0);
    }

    [Fact]
    public void ShadowFractionEdge()
    {
        // Edge case: exactly touching (d = rSun + rOcc)
        // rSun = 1.0, rOcc = 2.0, d = 3.0 -> no occultation
        Assert.Equal(0.0, CelestialItem.ShadowFraction(3.0, 2.0, 4.0));
    }

    // The U.S. Standard Atmosphere 1976, table I (#437): at 0, 12 and 30 km, T = 288.150, 216.650 and 226.509 K, p = 1013.25,
    // 193.99 and 11.970 mb, ρ = 1.2250, 0.31194 and 1.8410e-2 kg/m³
    [Fact]
    public void EarthAirTemperature()
    {
        Assert.Equal(15.0, TestHelpers.EarthWithAtmAndGeoAtJ2000.GetAirTemperature(0.0), 3);
        Assert.Equal(-56.5, TestHelpers.EarthWithAtmAndGeoAtJ2000.GetAirTemperature(12000.0), 3);
        Assert.Equal(226.509 - IO.Astrodynamics.Constants.ZeroCelsiusInKelvin, TestHelpers.EarthWithAtmAndGeoAtJ2000.GetAirTemperature(30000.0), 3);
    }

    [Fact]
    public void EarthAirPressure()
    {
        Assert.Equal(101.325, TestHelpers.EarthWithAtmAndGeoAtJ2000.GetAirPressure(0.0), 9);
        Assert.Equal(1.0, TestHelpers.EarthWithAtmAndGeoAtJ2000.GetAirPressure(12000.0) / 19.399, 4);
        Assert.Equal(1.0, TestHelpers.EarthWithAtmAndGeoAtJ2000.GetAirPressure(30000.0) / 1.1970, 4);
    }

    [Fact]
    public void EarthAirDensity()
    {
        Assert.Equal(1.0, TestHelpers.EarthWithAtmAndGeoAtJ2000.GetAirDensity(0.0) / 1.2250, 4);
        Assert.Equal(1.0, TestHelpers.EarthWithAtmAndGeoAtJ2000.GetAirDensity(12000.0) / 0.31194, 4);
        Assert.Equal(1.0, TestHelpers.EarthWithAtmAndGeoAtJ2000.GetAirDensity(30000.0) / 1.8410e-2, 4);
    }

    [Fact]
    public void MarsAirTemperature()
    {
        MarsStandardAtmosphere model = new MarsStandardAtmosphere();
        Assert.Equal(-31.00, model.GetTemperature(AtmosphericContext.FromAltitude(0.0)), 9);
        Assert.Equal(-90.00, model.GetTemperature(AtmosphericContext.FromAltitude(30000.0)), 9);
    }

    [Fact]
    public void MarsAirPressure()
    {
        MarsStandardAtmosphere model = new MarsStandardAtmosphere();
        Assert.Equal(0.699, model.GetPressure(AtmosphericContext.FromAltitude(0.0)));
        Assert.Equal(0.046976653405085077, model.GetPressure(AtmosphericContext.FromAltitude(30000.0)));
    }

    [Fact]
    public void MarsAirDensity()
    {
        MarsStandardAtmosphere model = new MarsStandardAtmosphere();
        // The published curve fit, ρ = p / [0.1921 (T + 273.1)] (NASA Glenn, "Mars Atmosphere Model - Metric Units", #438)
        Assert.Equal(1.0, model.GetDensity(AtmosphericContext.FromAltitude(0.0)) / (0.699 / (0.1921 * (-31.0 + 273.1))),
            14);
        Assert.Equal(1.0, model.GetDensity(AtmosphericContext.FromAltitude(30000.0)) /
                          (0.699 * System.Math.Exp(-0.00009 * 30000.0) / (0.1921 * (-90.0 + 273.1))), 14);
    }
    
    [Fact]
    public void FindBarycenterOfMotionId_ReturnsZero_ForSun()
    {
        var celestialItem = TestHelpers.Sun;
        Assert.Equal(0, celestialItem.BarycenterOfMotionId);
    }

    [Fact]
    public void FindBarycenterOfMotionId_ReturnsZero_ForBarycenter()
    {
        var celestialItem = new Barycenter(0);
        Assert.Equal(0, celestialItem.BarycenterOfMotionId);
    }

    [Fact]
    public void FindBarycenterOfMotionId_ReturnsZero_ForAsteroid()
    {
        var celestialItem = new CelestialBody(2000001);
        Assert.Equal(0, celestialItem.BarycenterOfMotionId);
    }

    [Fact]
    public void FindBarycenterOfMotionId_ReturnsCorrectValue_ForPlanet()
    {
        var celestialItem = TestHelpers.EarthAtJ2000;
        Assert.Equal(3, celestialItem.BarycenterOfMotionId);
    }

    [Fact]
    public void FindBarycenterOfMotionId_ReturnsCorrectValue_ForMoon()
    {
        var celestialItem = TestHelpers.MoonAtJ2000;
        Assert.Equal(3, celestialItem.BarycenterOfMotionId);
    }

    [Fact]
    public void FindBarycenterOfMotionId_ReturnsCorrectValue_ForLagrangePoint391()
    {
        var celestialItem = new LagrangePoint(LagrangePoints.L1);
        Assert.Equal(3, celestialItem.BarycenterOfMotionId);
    }

    [Fact]
    public void FindBarycenterOfMotionId_ReturnsZero_ForLagrangePoint394()
    {
        // #914: the identifier rule, the solar system barycentre (3 before)
        var celestialItem = new LagrangePoint(LagrangePoints.L4);
        Assert.Equal(0, celestialItem.BarycenterOfMotionId);
    }


[Fact]
    public void FindCenterOfMotionId_ReturnsZero_ForBarycenter()
    {
        var celestialItem = new Barycenter(0);
        Assert.Equal(0, celestialItem.CenterOfMotionId);
    }

    [Fact]
    public void FindCenterOfMotionId_ReturnsTen_ForSun()
    {
        var celestialItem = TestHelpers.Sun;
        Assert.Equal(10, celestialItem.CenterOfMotionId);
    }

    [Fact]
    public void FindCenterOfMotionId_ReturnsTen_ForPlanet()
    {
        var celestialItem = TestHelpers.EarthAtJ2000;
        Assert.Equal(10, celestialItem.CenterOfMotionId);
    }

    [Fact]
    public void FindCenterOfMotionId_ReturnsTen_ForAsteroid()
    {
        var celestialItem = new CelestialBody(2000001);
        Assert.Equal(10, celestialItem.CenterOfMotionId);
    }

    [Fact]
    public void FindCenterOfMotionId_ReturnsCorrectValue_ForMoon()
    {
        var celestialItem = TestHelpers.MoonAtJ2000;
        Assert.Equal(399, celestialItem.CenterOfMotionId);
    }

    [Fact]
    public void FindCenterOfMotionId_ReturnsCorrectValue_ForLagrangePoint391()
    {
        // #914: the identifier rule, the Earth barycentre (10 before)
        var celestialItem = new LagrangePoint(LagrangePoints.L1);
        Assert.Equal(3, celestialItem.CenterOfMotionId);
    }

    [Fact]
    public void FindCenterOfMotionId_ReturnsTen_ForLagrangePoint394()
    {
        var celestialItem = new LagrangePoint(LagrangePoints.L4);
        Assert.Equal(10, celestialItem.CenterOfMotionId);
    }
    
    [Fact]
    public void Create_ReturnsBarycenter_ForNaifIdLessThan10()
    {
        var result = CelestialItem.Create(5);
        Assert.IsType<Barycenter>(result);
    }

    [Fact]
    public void Create_ReturnsLagrangePoint_ForNaifIdBetweenL1AndL5()
    {
        var result = CelestialItem.Create(391);
        Assert.IsType<LagrangePoint>(result);
    }

    [Fact]
    public void Create_ReturnsCelestialBody_ForNaifIdGreaterThan10AndNotLagrangePoint()
    {
        var result = CelestialItem.Create(199);
        Assert.IsType<CelestialBody>(result);
    }

    [Fact]
    public void Create_ReturnsLagrangePoint_WithCorrectName()
    {
        var result = (LagrangePoint)CelestialItem.Create(392);
        Assert.Equal("L2", result.Name);
    }

    /// <summary>
    /// #682: the window of the leap second of 2016-12-31 (latest_leapseconds.tls: DELTA_AT 36 s to 37 s at 2017-JAN-1)
    /// holds 121 calendar seconds from 23:59:00 to 00:01:00, 23:59:60 not being a <see cref="TimeSystem.Time"/>, and 122
    /// elapsed seconds, which its <see cref="Window.Length"/> counts; the samples are placed in the calendar, so their
    /// count is bounded by the window's end, as <c>Site.GetEphemeris(window)</c> bounds it.
    /// </summary>
    [Fact]
    public void GetEphemerisOverWindow_AcrossLeapSecond_StaysInTheWindow()
    {
        var start = new TimeSystem.Time(new DateTime(2016, 12, 31, 23, 59, 0), TimeScale.UTC);
        var end = new TimeSystem.Time(new DateTime(2017, 1, 1, 0, 1, 0), TimeScale.UTC);
        var window = new Window(start, end);
        Assert.Equal(TimeSpan.FromSeconds(121.0), window.Length);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var spacecraft = new Astrodynamics.Body.Spacecraft.Spacecraft(-682, "SC682", 1000.0, new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), earth, start, Frames.Frame.ICRF), 3000.0,
            new Astrodynamics.Body.Spacecraft.Clock("SC682_CLK", 65536));
        foreach (var (item, observer) in new (Astrodynamics.Body.CelestialItem, ILocalizable)[] { (earth, TestHelpers.Sun), (spacecraft, earth) })
        {
            foreach (var (step, count) in new[] { (1.0, 121), (30.0, 5), (121.0, 1) })
            {
                var states = item.GetEphemeris(window, observer, Frames.Frame.ICRF, Aberration.None, TimeSpan.FromSeconds(step)).ToArray();
                Assert.Equal(count, states.Length);
                LabelAssert.Equal(start, states[0].Epoch);
                Assert.All(states, s => Assert.True(s.Epoch <= end, $"{item.Name} at {step} s: {s.Epoch} after {end}"));
                if (step == 1.0)
                {
                    LabelAssert.Equal(end, states[^1].Epoch);
                }
            }
        }
    }

    /// <summary>
    /// The windows without a leap second keep their grid: floor(Length / step) + 1 samples, sample i at Start + i·step, each
    /// the state of <c>GetEphemeris(epoch)</c> to the bit; a TDB window, and a UTC window across 2017-12-31 (no leap second).
    /// </summary>
    [Fact]
    public void GetEphemerisOverWindow_WithoutLeapSecond_Unchanged()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var sun = TestHelpers.Sun;
        var windows = new[]
        {
            (new Window(TimeSystem.Time.CreateTdb(762480000.0), TimeSystem.Time.CreateTdb(762483600.0)), TimeSpan.FromMinutes(7.0)),
            (new Window(new TimeSystem.Time(new DateTime(2017, 12, 31, 23, 59, 0), TimeScale.UTC),
                new TimeSystem.Time(new DateTime(2018, 1, 1, 0, 1, 0), TimeScale.UTC)), TimeSpan.FromSeconds(1.0))
        };
        foreach (var (window, step) in windows)
        {
            var states = earth.GetEphemeris(window, sun, Frames.Frame.ICRF, Aberration.None, step).Select(x => x.ToStateVector()).ToArray();
            Assert.Equal((int)(window.Length / step) + 1, states.Length);
            for (int i = 0; i < states.Length; i++)
            {
                var epoch = window.StartDate + step * i;
                var single = earth.GetEphemeris(epoch, sun, Frames.Frame.ICRF, Aberration.None);
                LabelAssert.Equal(epoch, states[i].Epoch);
                Assert.Equal(single.Position, states[i].Position);
                Assert.Equal(single.Velocity, states[i].Velocity);
            }
        }
    }
}
