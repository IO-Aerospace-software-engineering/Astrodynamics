using System;
using System.Linq;
using System.Reflection;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Frame;

public class FrameTests
{
    // Reference for the angular velocity of the DSS-13 site frame: the SPICE frame DSS-13_TOPO (earth_topo_201023.tf).
    // Its axes differ by 5.5e-7 rad from the frame built from the site coordinates, which moves the angular velocity
    // by 4e-11 rad/s, well within the 1e-9 rad/s of VelocityVectorComparer.
    private static Frames.Frame SpiceDss13TopocentricFrame => new("DSS-13_TOPO");

    private readonly ITestOutputHelper _output;

    public FrameTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    // #690: the frame of a site from the kernels against SPICE's frame of its id, DSS-13_TOPO (1399013), and against the
    // closed form of TKFRAME_1399013_ANGLES. Measured: 0 against SPICE on the three platforms; against the closed form
    // 2.978e-16 rad (2000-01-02) and 1.262e-16 rad (2024-03-01) on Linux x64 and Windows x64, 3.043e-16 and 3.126e-16 rad
    // on macOS arm64 (CI run 43745883709, 2026-11-15); threshold twice the worst, rounded up at the second significant digit
    private const double KernelSiteFrameThreshold = 6.3e-16;

    // The rotation angle of a rotation matrix, from its axis vector and its trace, precise at small angles
    private static double RotationAngle(double[,] r)
    {
        double x = r[2, 1] - r[1, 2], y = r[0, 2] - r[2, 0], z = r[1, 0] - r[0, 1];
        return System.Math.Atan2(0.5 * System.Math.Sqrt(x * x + y * y + z * z), 0.5 * (r[0, 0] + r[1, 1] + r[2, 2] - 1.0));
    }

    // The angle between two rotations given as the images of the axes e1, e2, e3 (rows of a and b)
    private static double AngleBetween(Vector3[] a, Vector3[] b)
    {
        var r = new double[3, 3];
        for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
        {
            // r = Aᵀ B with the columns of A and B the images of the axes
            r[i, j] = a[i].Dot(b[j]);
        }

        return RotationAngle(r);
    }

    private static Vector3[] AxesInIcrf(StateOrientation toIcrf) =>
        [Vector3.VectorX.Rotate(toIcrf.Rotation), Vector3.VectorY.Rotate(toIcrf.Rotation), Vector3.VectorZ.Rotate(toIcrf.Rotation)];

    // The frame rotation [θ]_axis of SPICE (rotate.c): the matrix that takes the components of a vector to a frame turned
    // by θ about the axis
    private static double[,] FrameRotation(double angle, int axis)
    {
        double c = System.Math.Cos(angle), s = System.Math.Sin(angle);
        return axis switch
        {
            2 => new[,] { { c, 0.0, -s }, { 0.0, 1.0, 0.0 }, { s, 0.0, c } },
            3 => new[,] { { c, s, 0.0 }, { -s, c, 0.0 }, { 0.0, 0.0, 1.0 } },
            _ => throw new ArgumentOutOfRangeException(nameof(axis))
        };
    }

    private static double[,] Multiply(double[,] a, double[,] b)
    {
        var r = new double[3, 3];
        for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
        for (int k = 0; k < 3; k++)
            r[i, j] += a[i, k] * b[k, j];
        return r;
    }

    /// <summary>
    /// The frame of a site from the kernels is the frame the loaded kernels define for its id, 1000000 + NaifId (#690):
    /// DSS-13_TOPO of earth_topo_201023.tf, built on the coordinates of the station at 2020-10-23 on the WGS84 spheroid,
    /// where the library built it from the coordinates of the station at J2000 TDB on the ellipsoid of pck00011, 7.76e-8 rad
    /// away (0.41 m of plate motion between J2000 and 2020-10-23, and the spheroid). Against SPICE's transformation of
    /// DSS-13_TOPO by name and against the closed form of its TK definition, TKFRAME_1399013_ANGLES (-243.2055372852376°,
    /// -54.7528364565405°, 180°) about the axes (3, 2, 3) relative to EARTH_FIXED (ITRF93): DSS-13_TOPO to ITRF93 is
    /// [a1]_3 [a2]_2 [a3]_3, SPICE's eul2m_c of the angles in their order (checked against pxform_c, 0 rad); its angular
    /// velocity is that of sxform_c.
    /// </summary>
    [Theory]
    [InlineData("2000-01-02T00:00:00")]
    [InlineData("2024-03-01T00:00:00")]
    public void KernelSiteFrameIsTheKernelFrame(string date)
    {
        // Arrange
        var epoch = TimeSystem.Time.Parse(date + " TDB");
        var site = new Site(13, "DSS-13", PlanetsAndMoons.EarthBody);
        var spice = SpiceApi.Instance.TransformFrame(epoch, new Frames.Frame("DSS-13_TOPO"), Frames.Frame.ICRF);
        var itrf93 = SpiceApi.Instance.TransformFrame(epoch, new Frames.Frame("ITRF93"), Frames.Frame.ICRF);
        var topoToItrf93 = Multiply(Multiply(FrameRotation(-243.2055372852376 * IO.Astrodynamics.Constants.Deg2Rad, 3),
            FrameRotation(-54.7528364565405 * IO.Astrodynamics.Constants.Deg2Rad, 2)), FrameRotation(System.Math.PI, 3));
        var closedForm = new Vector3[3];
        for (int i = 0; i < 3; i++)
        {
            closedForm[i] = new Vector3(topoToItrf93[0, i], topoToItrf93[1, i], topoToItrf93[2, i]).Rotate(itrf93.Rotation);
        }

        // Act
        var actual = site.Frame.GetStateOrientationToIcrf(epoch);

        // Assert
        double againstSpice = AngleBetween(AxesInIcrf(spice), AxesInIcrf(actual));
        double againstClosedForm = AngleBetween(closedForm, AxesInIcrf(actual));
        double angularVelocity = (actual.AngularVelocity - spice.AngularVelocity).Magnitude();
        _output.WriteLine($"MEASURE kernel site frame {date}: against SPICE {againstSpice:E3} rad, against the closed form " +
                          $"{againstClosedForm:E3} rad, angular velocity {angularVelocity:E3} rad/s");
        Assert.True(againstSpice <= KernelSiteFrameThreshold, $"against SPICE {againstSpice:E3} rad");
        Assert.True(againstClosedForm <= KernelSiteFrameThreshold, $"against the closed form {againstClosedForm:E3} rad");
        Assert.True(angularVelocity < 1e-16, $"Angular velocity difference {angularVelocity:E3} rad/s");
    }

    /// <summary>
    /// A site from the kernels whose name is not that of its kernel frame reads the frame of its id (#690): Site(13,
    /// "GOLDSTONE") is DSS-13 (399013), whose frame the kernels name DSS-13_TOPO; it was handed to SPICE as GOLDSTONE_TOPO,
    /// which SPICE does not know (InvalidOperationException). The Moon seen from it in its frame, against spkezr_c in
    /// DSS-13_TOPO by name.
    /// </summary>
    [Fact]
    public void KernelSiteNamedOtherwise_ReadsItsKernelFrame()
    {
        // Arrange
        var epoch = TimeSystem.Time.Parse("2024-03-01T00:00:00 TDB");
        var site = new Site(13, "GOLDSTONE", PlanetsAndMoons.EarthBody);
        var expected = SpiceApi.Instance.ReadEphemeris(epoch, 399013, 301, new Frames.Frame("DSS-13_TOPO"), Aberration.None);

        // Act
        var byName = PlanetsAndMoons.MoonBody.GetEphemeris(epoch, site, site.Frame, Aberration.None);
        var rotated = PlanetsAndMoons.MoonBody.GetEphemeris(epoch, site, Frames.Frame.ICRF, Aberration.None).ToFrame(site.Frame).ToStateVector();

        // Assert: the direction to 1e-15 rad, the position to 1e-12 relative
        foreach (var actual in new[] { byName, rotated })
        {
            double angle = System.Math.Atan2(actual.Position.Cross(expected.Position).Magnitude(), actual.Position.Dot(expected.Position));
            _output.WriteLine($"MEASURE GOLDSTONE: direction {angle:E3} rad");
            Assert.True(angle < 1e-15, $"direction {angle:E3} rad");
            Assert.True((actual.Position - expected.Position).Magnitude() < 1e-12 * expected.Position.Magnitude());
        }
    }

    [Fact]
    public void Create()
    {
        Frames.Frame frame = new Frames.Frame("ECLIPJ2000");
        Assert.Equal("ECLIPJ2000", frame.Name);
        Assert.Throws<ArgumentException>(() => new Frames.Frame(""));
    }

    [Fact]
    public void ToInertialFrame()
    {
        var so = Frames.Frame.ICRF.ToFrame(Frames.Frame.ECLIPJ2000, TimeSystem.Time.J2000Tdb);
        LabelAssert.Equal(
            new StateOrientation(new Quaternion(0.9791532214288993, new Vector3(-0.20312303898231013, 0.0, 0.0)), Vector3.Zero, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF), so);
    }

    [Fact]
    public void ToNonInertialFrame()
    {
        var epoch = TimeSystem.Time.J2000Tdb;
        var moonFrame = new Frames.Frame("IAU_MOON");
        var earthFrame = new Frames.Frame("ITRF93");
        var q = moonFrame.ToFrame(earthFrame, epoch);

        LabelAssert.Equal(epoch, q.Epoch);
        Assert.Equal(moonFrame, q.ReferenceFrame);
        Assert.Equal(new Quaternion(0.5044792585297516, 0.20093165566257334, 0.06427003630843892, 0.8372553433086475).VectorPart, q.Rotation.VectorPart,
            TestHelpers.VectorComparer);
        Assert.Equal(new Quaternion(0.5044792585297516, 0.20093165566257334, 0.06427003630843892, 0.8372553433086475).W, q.Rotation.W, 9);

        Assert.Equal(new Vector3(1.9805391781278783E-05, 2.2632012449750882E-05, 6.376864584934008E-05), q.AngularVelocity,TestHelpers.VectorComparer);
        Assert.Equal(7.0504622008732038E-05, q.AngularVelocity.Magnitude(),6);
    }

    [Fact]
    public void SiteFrame()
    {
        var site = new Site(339, "TestSite", TestHelpers.EarthAtJ2000, new Planetodetic(-2.0384478466737517, 0.61517960506340708, 1073.2434632601216));
        var res = site.Frame.ToFrame(Frames.Frame.ICRF, Astrodynamics.TimeSystem.Time.J2000Tdb);
        Assert.Equal(new Quaternion(0.8786982934817295, -0.06636828545847888, -0.4550266984882364, -0.12820009118754105), res.Rotation, TestHelpers.QuaternionComparer);
        Assert.Equal(SpiceDss13TopocentricFrame.ToFrame(Frames.Frame.ICRF, Astrodynamics.TimeSystem.Time.J2000Tdb).AngularVelocity, res.AngularVelocity,
            TestHelpers.VelocityVectorComparer);
    }
    
    [Fact]
    public void SiteFrameRelativeToMoon()
    {
        var site = new Site(339, "TestSite", TestHelpers.EarthAtJ2000, new Planetodetic(-2.0384478466737517, 0.61517960506340708, 1073.2434632601216));
        var res = site.Frame.ToFrame(TestHelpers.MoonAtJ2000.Frame, Astrodynamics.TimeSystem.Time.J2000Tdb);
        Assert.Equal(new Quaternion(0.7944038930635089, -0.3881980140265745, -0.3544407946772864, -0.30429669676139814), res.Rotation, TestHelpers.QuaternionComparer);
        Assert.Equal(SpiceDss13TopocentricFrame.ToFrame(TestHelpers.MoonAtJ2000.Frame, Astrodynamics.TimeSystem.Time.J2000Tdb).AngularVelocity,
            res.AngularVelocity, TestHelpers.VelocityVectorComparer);
    }
    
    [Fact]
    public void SiteFrameRelativeToMoonFromSpice()
    {
        Site site = new Site(13, "DSS-13", TestHelpers.EarthAtJ2000);
        var res = site.Frame.ToFrame(TestHelpers.MoonAtJ2000.Frame, Astrodynamics.TimeSystem.Time.J2000Tdb);
        Assert.Equal(new Quaternion(0.7944038930635089, -0.3881980140265745, -0.3544407946772864, -0.30429669676139814), res.Rotation, TestHelpers.QuaternionComparer);
        Assert.Equal(SpiceDss13TopocentricFrame.ToFrame(TestHelpers.MoonAtJ2000.Frame, Astrodynamics.TimeSystem.Time.J2000Tdb).AngularVelocity,
            res.AngularVelocity, TestHelpers.VelocityVectorComparer);
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(2021)]
    public void SiteFrameMatchesSpiceTopocentricFrame(int year)
    {
        // DSS-13_TOPO (earth_topo_201023.tf) is the SPICE topocentric frame of DSS-13, x north, y west, z zenith,
        // fixed in ITRF93 like the site frame of the library. The site is placed at the planetodetic coordinates of the
        // frame kernel, so that both frames have the same axes.
        var epoch = new TimeSystem.Time(year, 1, 1, 12, 0, 0, TimeScale.TDB);
        var site = CreateSiteAtSpiceDss13Coordinates();

        var actual = site.Frame.GetStateOrientationToIcrf(epoch);
        var expected = new Frames.Frame("DSS-13_TOPO").GetStateOrientationToIcrf(epoch);

        var relative = expected.Rotation.Conjugate() * actual.Rotation;
        double angle = 2.0 * System.Math.Atan2(relative.VectorPart.Magnitude(), System.Math.Abs(relative.W));
        Assert.True(angle < 1e-12, $"Rotation difference {angle:E3} rad");
        double difference = (actual.AngularVelocity - expected.AngularVelocity).Magnitude();
        Assert.True(difference < 1e-16, $"Angular velocity difference {difference:E3} rad/s");
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(2021)]
    public void StateInSiteFrameMatchesSpiceTopocentricFrame(int year)
    {
        var epoch = new TimeSystem.Time(year, 1, 1, 12, 0, 0, TimeScale.TDB);
        var earth = PlanetsAndMoons.EarthBody;
        var moon = PlanetsAndMoons.MoonBody;
        var site = CreateSiteAtSpiceDss13Coordinates();
        var inIcrf = moon.GetEphemeris(epoch, earth, Frames.Frame.ICRF, Aberration.None);
        var expected = moon.GetEphemeris(epoch, earth, new Frames.Frame("DSS-13_TOPO"), Aberration.None);

        var actual = inIcrf.ToFrame(site.Frame).ToStateVector();

        double positionError = (actual.Position - expected.Position).Magnitude();
        double velocityError = (actual.Velocity - expected.Velocity).Magnitude();
        Assert.True(positionError < 1e-12 * expected.Position.Magnitude(), $"Position error {positionError:E3} m");
        Assert.True(velocityError < 1e-12 * expected.Velocity.Magnitude(), $"Velocity error {velocityError:E3} m/s");
    }

    [Fact]
    public void SiteFrameDoesNotRotateRelativeToItrf93()
    {
        // The former site frame angular velocity was expressed in the wrong axes: 1.5e-7 rad/s relative to ITRF93 in
        // 2021, 44 m/s on the Moon seen in the site frame.
        var epoch = new TimeSystem.Time(2021, 1, 1, 12, 0, 0, TimeScale.TDB);
        var site = new Site(13, "DSS-13", PlanetsAndMoons.EarthBody);

        var orientation = new Frames.Frame("ITRF93").ToFrame(site.Frame, epoch);

        Assert.True(orientation.AngularVelocity.Magnitude() < 1e-18, $"|w| = {orientation.AngularVelocity.Magnitude():E3} rad/s");
    }

    private static Site CreateSiteAtSpiceDss13Coordinates()
    {
        // Planetodetic coordinates of DSS-13 in earth_topo_201023.tf.
        return new Site(113, "SPICE-DSS-13", PlanetsAndMoons.EarthBody,
            new Planetodetic(-116.7944627147624 * IO.Astrodynamics.Constants.Deg2Rad, 35.2471635434595 * IO.Astrodynamics.Constants.Deg2Rad,
                1070.439519876));
    }

    [Fact]
    public void FrameToString()
    {
        Assert.Equal("ICRF", Frames.Frame.ICRF.ToString());
    }

    [Fact]
    public void Equality()
    {
        Assert.Equal(new Frames.Frame("J2000"), Frames.Frame.ICRF);
        Assert.True(new Frames.Frame("J2000") == Frames.Frame.ICRF);
        Assert.True(Frames.Frame.ECLIPJ2000 != Frames.Frame.ICRF);
        Assert.True(Frames.Frame.ECLIPJ2000.Equals(Frames.Frame.ECLIPJ2000));
        Assert.True(Frames.Frame.ECLIPJ2000.Equals((object)Frames.Frame.ECLIPJ2000));
        Assert.False(Frames.Frame.ECLIPJ2000.Equals(null));
        Assert.False(Frames.Frame.ECLIPJ2000.Equals((object)null));
        Assert.False(Frames.Frame.ECLIPJ2000.Equals("null"));
    }

    // #562: the frames of the library and the frames built by name a caller can give (a CCSDS file, the CLI, user code),
    // as SPICE reads them: the name in any case (namfrm_c ignores it)
    public static TheoryData<string, string> SameFramePairs => new()
    {
        { "GCRF", "GCRF" }, { "GCRF", "gcrf" }, { "CIRS", "CIRS" }, { "CIRS", "cirs" }, { "TIRS", "TIRS" }, { "TEME", "TEME" },
        { "TEME", "Teme" }, { "ICRF", "J2000" }, { "ICRF", "j2000" }, { "ICRF", "ICRF" }, { "ICRF", "gcrf" }, { "ECLIPTIC_J2000", "ECLIPJ2000" }
    };

    private static Frames.Frame Static(string name) => name switch
    {
        "GCRF" => Frames.Frame.GCRF,
        "CIRS" => Frames.Frame.CIRS,
        "TIRS" => Frames.Frame.TIRS,
        "TEME" => Frames.Frame.TEME,
        "ICRF" => Frames.Frame.ICRF,
        "ECLIPTIC_J2000" => Frames.Frame.ECLIPJ2000,
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    [Theory]
    [MemberData(nameof(SameFramePairs))]
    public void AFrameBuiltByName_IsTheFrameOfTheLibrary_ForEveryRelation(string library, string name)
    {
        // #562: ==, !=, Equals(Frame), Equals(object), GetHashCode and the collections are one relation, by the name
        // ignoring case; before, == and Equals(object) also compared the type, so new Frame("GCRF") == Frame.GCRF was false
        // while Equals(Frame) and HashSet said true (the issue's table)
        var a = Static(library);
        var b = new Frames.Frame(name);
        Assert.True(a == b);
        Assert.True(b == a);
        Assert.False(a != b);
        Assert.False(b != a);
        Assert.True(a.Equals(b));
        Assert.True(b.Equals(a));
        Assert.True(a.Equals((object)b));
        Assert.True(b.Equals((object)a));
        Assert.True(Equals(a, b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Contains(b, new System.Collections.Generic.HashSet<Frames.Frame> { a });
        Assert.Contains(a, new System.Collections.Generic.HashSet<Frames.Frame> { b });
        Assert.Equal(1, new System.Collections.Generic.Dictionary<Frames.Frame, int> { [a] = 1 }[b]);
        Assert.Equal(a, b);
    }

    [Fact]
    public void FramesOfOtherNames_AreDifferent_ForEveryRelation()
    {
        // Every pair of distinct names among the frames of the library, and a frame built by another name: different for
        // every relation. GCRF is another name of ICRF, EME2000 is not. Null is equal to null only
        Frames.Frame[] frames =
        [
            Frames.Frame.ICRF, Frames.Frame.CIRS, Frames.Frame.TIRS, Frames.Frame.TEME, Frames.Frame.ECLIPJ2000,
            Frames.Frame.ECLIPB1950, Frames.Frame.B1950, Frames.Frame.FK4, Frames.Frame.GALACTIC, new Frames.Frame("ITRF93"),
            new Frames.Frame("EME2000"), new Frames.Frame("TEME_OF_DATE")
        ];
        for (int i = 0; i < frames.Length; i++)
        {
            for (int j = 0; j < frames.Length; j++)
            {
                if (i == j) continue;
                Assert.False(frames[i] == frames[j], $"{frames[i]} == {frames[j]}");
                Assert.True(frames[i] != frames[j]);
                Assert.False(frames[i].Equals(frames[j]));
                Assert.False(frames[i].Equals((object)frames[j]));
            }

            Assert.False(frames[i] == null);
            Assert.False(null == frames[i]);
            Assert.True(frames[i] != null);
            Assert.False(frames[i].Equals((Frames.Frame)null));
        }

        Frames.Frame none = null;
        Assert.True(none == null);
        Assert.False(none != null);
    }

    [Fact]
    public void TheFramesOfASpacecraftAndOfASite_AreTheirNames()
    {
        // The subclasses that are not static frames: a SpacecraftFrame and a SiteFrame are equal to a frame built by their
        // name, in any case, for every relation (they were different for == and Equals(object))
        var spacecraft = new IO.Astrodynamics.Body.Spacecraft.Spacecraft(-1562, "EQ562", 1000.0, new StateVector(new Vector3(6778137.0, 0.0, 0.0), new Vector3(0.0, 7668.6, 0.0), TestHelpers.EarthAtJ2000,
                TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF), 3000.0,
            new IO.Astrodynamics.Body.Spacecraft.Clock("eq562", 65536));
        var site = new Site(339, "EQ562SITE", TestHelpers.EarthAtJ2000, new Planetodetic(-2.0384478466737517, 0.61517960506340708, 1073.2434632601216));
        foreach (var frame in new Frames.Frame[] { spacecraft.Frame, site.Frame })
        {
            foreach (var byName in new[] { new Frames.Frame(frame.Name), new Frames.Frame(frame.Name.ToLowerInvariant()) })
            {
                Assert.True(frame == byName);
                Assert.False(frame != byName);
                Assert.True(frame.Equals((object)byName));
                Assert.True(byName.Equals((object)frame));
                Assert.Equal(frame.GetHashCode(), byName.GetHashCode());
            }

            Assert.False(frame == Frames.Frame.ICRF);
        }
    }

    [Fact]
    public void AStateInAFrameBuiltByName_IsTheStateInTheFrameOfTheLibrary()
    {
        // The library's comparisons with == (#562): StateVector.Equals, and the identity shortcut of ToFrame. A state in
        // Frame.CIRS converted to new Frame("CIRS") is the same state (the identity, the closed form), where it went to SPICE
        // with the name CIRS and came back r = (0, 0, 0)
        var epoch = new TimeSystem.Time(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
        var position = new Vector3(6778137.0, 1234.5, -4321.0);
        var velocity = new Vector3(-1.5, 7668.6, 2.25);
        foreach (var (library, name) in new[] { (Frames.Frame.GCRF, "GCRF"), (Frames.Frame.CIRS, "CIRS"), (Frames.Frame.TIRS, "tirs"), (Frames.Frame.TEME, "TEME") })
        {
            var byName = new Frames.Frame(name);
            var inLibrary = new StateVector(position, velocity, TestHelpers.EarthAtJ2000, epoch, library);
            var inByName = new StateVector(position, velocity, TestHelpers.EarthAtJ2000, epoch, byName);
            Assert.True(inLibrary.Equals(inByName));
            Assert.True(inLibrary == inByName);

            var converted = inLibrary.ToFrame(byName).ToStateVector();
            Assert.Equal(position, converted.Position);
            Assert.Equal(velocity, converted.Velocity);
            var back = inByName.ToFrame(library).ToStateVector();
            Assert.Equal(position, back.Position);
            Assert.Equal(velocity, back.Velocity);

            var transform = library.ToFrame(byName, epoch);
            Assert.Equal(Quaternion.Identity, transform.Rotation);
            Assert.Equal(Vector3.Zero, transform.AngularVelocity);
        }
    }

    [Fact]
    public void AFrame_HoldsNoOrientationStore_TheAttitudeRecordIsTheSpacecraftFrames()
    {
        // #541 (decided by S. Guillet, 2026-11-17): a frame no longer stores the orientations it reads, by epoch, for its
        // life; the attitude record API, which only a spacecraft frame implements, is SpacecraftFrame's. Before, Frame had a
        // protected ConcurrentDictionary keyed by epoch, and the four virtual members of the record; its two list readers,
        // GetStateOrientationsToIcrf and GetLatestStateOrientationToIcrf, removed by #955 (C9)
        string[] recordMembers = ["AddStateOrientationToIcrf", "ClearStateOrientations"];
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var name in recordMembers.Concat(["_stateOrientationsToICRF", "StateOrientationsToICRF", "GetStateOrientationsToIcrf", "GetLatestStateOrientationToIcrf"]))
        {
            Assert.Empty(typeof(Frames.Frame).GetMember(name, all));
        }

        foreach (var name in recordMembers)
        {
            var method = typeof(SpacecraftFrame).GetMethod(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            Assert.NotNull(method);
        }

        // No frame of the library but the spacecraft's holds a collection
        foreach (var type in new[]
                 {
                     typeof(Frames.Frame), typeof(CirsFrame), typeof(TirsFrame), typeof(TemeFrame), typeof(ItrsFrame),
                     typeof(IO.Astrodynamics.Surface.SiteFrame)
                 })
        {
            foreach (var field in type.GetFields(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                Assert.False(field.FieldType != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(field.FieldType),
                    $"{type.Name}.{field.Name} is a collection ({field.FieldType.Name})");
            }
        }
    }

    [Fact]
    public void AFrame_ReadAgainAtItsInstantInAnotherTimeFrame_IsLabelledWithTheEpochAsked()
    {
        // A frame keeps the orientation of its last epoch (#541), and two labels of one instant are equal times (#512): the
        // frame compares the labels, so a read in UTC after a read in TDB of the same instant carries the UTC epoch asked,
        // as each read did when the frame kept one orientation per label
        var tdb = new TimeSystem.Time(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
        var utc = tdb.ToUtc();
        Assert.True(tdb == utc);
        foreach (var frame in new[] { new CirsFrame(), new TirsFrame(), new TemeFrame(), new Frames.Frame("ITRF93") })
        {
            LabelAssert.Equal(tdb, frame.GetStateOrientationToIcrf(tdb).Epoch);
            LabelAssert.Equal(utc, frame.GetStateOrientationToIcrf(utc).Epoch);
            LabelAssert.Equal(tdb, frame.GetStateOrientationToIcrf(tdb).Epoch);
        }
    }

    [Fact]
    public void AManagedFrame_ReadAgainAtAnEarlierEpoch_IsTheOrientationOfThatEpoch()
    {
        // The last epoch a frame keeps (#541) is replaced by each read at another epoch: reads at t1, t2 and t1 again are
        // those of fresh frames, bit for bit
        var t1 = new TimeSystem.Time(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
        var t2 = t1.AddSeconds(3600.0);
        foreach (var (frame, fresh) in new (Frames.Frame, Func<Frames.Frame>)[]
                 {
                     (new CirsFrame(), () => new CirsFrame()), (new TirsFrame(), () => new TirsFrame()), (new TemeFrame(), () => new TemeFrame()),
                     (new Frames.Frame("ITRF93"), () => new Frames.Frame("ITRF93"))
                 })
        {
            var first = frame.GetStateOrientationToIcrf(t1);
            var second = frame.GetStateOrientationToIcrf(t2);
            var again = frame.GetStateOrientationToIcrf(t1);
            Assert.Equal(fresh().GetStateOrientationToIcrf(t1).Rotation, first.Rotation);
            Assert.Equal(fresh().GetStateOrientationToIcrf(t2).Rotation, second.Rotation);
            Assert.Equal(first.Rotation, again.Rotation);
            Assert.Equal(first.AngularVelocity, again.AngularVelocity);
            LabelAssert.Equal(t1, again.Epoch);
            Assert.NotEqual(first.Rotation, second.Rotation);
        }
    }
}
