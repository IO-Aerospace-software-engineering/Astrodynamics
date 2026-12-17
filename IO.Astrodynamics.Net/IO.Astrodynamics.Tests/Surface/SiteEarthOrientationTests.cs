// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Surface;

/// <summary>
/// The sites under the Earth orientation parameters of the process (#994, choices D and G of design PR #1007, decided by
/// S. Guillet, 2026-12-17): a site from the kernels keeps the frame of the body's data (ITRF93), bit for bit; a site from
/// coordinates follows the Earth's frame, the ITRS; the frame kernel and the SPK the library writes for a site name ITRF93,
/// a frame SPICE knows, with the ITRS numbers unchanged. The parameters are <see cref="EarthOrientation.From2025"/>, which
/// do not cover 2000: a site whose construction read the Earth's orientation at J2000 TDB would throw.
/// </summary>
[Collection(nameof(EarthOrientationCollection))]
public class SiteEarthOrientationTests
{
    private readonly ITestOutputHelper _output;

    // Inside the parameters (2025-01 to 2027-12) and the data of the binary PCK of Data/SolarSystem (to 2026-02-12, its
    // predictions after, 3.9 m from the ITRS at 2026-03-31)
    private static readonly TimeSystem.Time Epoch = new(2025, 10, 15, 12, 0, 0, TimeScale.TDB);
    private static readonly Window Day = new(new TimeSystem.Time(2025, 10, 15, 0, 0, 0, TimeScale.TDB), new TimeSystem.Time(2025, 10, 16, 0, 0, 0, TimeScale.TDB));

    public SiteEarthOrientationTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static double RotationAngle(Quaternion q) => 2.0 * System.Math.Atan2(q.VectorPart.Magnitude(), System.Math.Abs(q.W));

    private static double AngleBetween(Vector3 a, Vector3 b) => System.Math.Atan2(a.Cross(b).Magnitude(), a.Dot(b));

    /// <summary>
    /// The parameters do not cover J2000, so that a read of the Earth's orientation at J2000 TDB under them throws: the
    /// constructions of the tests below would fail had they read it.
    /// </summary>
    [Fact]
    public void TheParametersDoNotCoverJ2000()
    {
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var earth = PlanetsAndMoons.EarthBody;
        Assert.IsType<ItrsFrame>(earth.Frame);
        Assert.Throws<InvalidOperationException>(() => earth.Frame.ToFrame(Frames.Frame.ICRF, TimeSystem.Time.J2000Tdb));
    }

    /// <summary>
    /// DSS-13, a site from the kernels, keeps the frame of the body's data under the parameters (#994, D): its coordinates,
    /// its initial state, its kernel frame, its state, its illumination incidence and its day windows bit for bit those
    /// without them.
    /// </summary>
    [Fact]
    public void AKernelSiteKeepsTheFrameOfTheBodysData()
    {
        var earth = PlanetsAndMoons.EarthBody;
        var reference = new Site(13, "DSS-13", earth);
        var referenceOrientation = reference.Frame.ToFrame(Frames.Frame.ICRF, Epoch);
        var referenceState = reference.GetEphemeris(Epoch, earth, Frames.Frame.ICRF, Aberration.None);
        var referenceIncidence = reference.IlluminationIncidence(Epoch, Stars.SunBody, Aberration.LtS);
        var referenceDays = reference.FindDayWindows(Day, 0.0);

        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var site = new Site(13, "DSS-13", earth);

        Assert.True(site.IsSpiceBacked);
        Assert.Equal(reference.Planetodetic.Longitude, site.Planetodetic.Longitude);
        Assert.Equal(reference.Planetodetic.Latitude, site.Planetodetic.Latitude);
        Assert.Equal(reference.Planetodetic.Altitude, site.Planetodetic.Altitude);
        var initial = site.InitialOrbitalParameters.ToStateVector();
        Assert.Equal("ITRF93", initial.Frame.Name);
        Assert.Equal(reference.InitialOrbitalParameters.ToStateVector().Position, initial.Position);
        Assert.Equal(reference.InitialOrbitalParameters.ToStateVector().Velocity, initial.Velocity);
        Assert.Same(earth.DataFrame, site.BodyFixedFrame);

        var orientation = site.Frame.ToFrame(Frames.Frame.ICRF, Epoch);
        Assert.Equal(0.0, RotationAngle(referenceOrientation.Rotation.Conjugate() * orientation.Rotation));
        Assert.Equal(referenceOrientation.AngularVelocity, orientation.AngularVelocity);
        var state = site.GetEphemeris(Epoch, earth, Frames.Frame.ICRF, Aberration.None);
        Assert.Equal(referenceState.Position, state.Position);
        Assert.Equal(referenceState.Velocity, state.Velocity);
        Assert.Equal(referenceIncidence, site.IlluminationIncidence(Epoch, Stars.SunBody, Aberration.LtS));

        var days = site.FindDayWindows(Day, 0.0);
        Assert.Equal(referenceDays.Count, days.Count);
        Assert.NotEmpty(days);
        for (int i = 0; i < days.Count; i++)
        {
            Assert.True(referenceDays[i].StartDate.EqualsExact(days[i].StartDate), $"{referenceDays[i]} {days[i]}");
            Assert.True(referenceDays[i].EndDate.EqualsExact(days[i].EndDate), $"{referenceDays[i]} {days[i]}");
        }
    }

    /// <summary>
    /// A site from the kernels whose frame id no loaded kernel defines (an SPK written by the library, no frame kernel)
    /// keeps the frame of its J2000 coordinates in the frame of the body's data under the parameters (#994, D): its
    /// coordinates and its frame bit for bit, at an epoch the parameters do not cover, and its frame kernel byte for byte.
    /// </summary>
    [Fact]
    public void AKernelSiteWithoutFrameKernelKeepsTheFrameOfTheBodysData()
    {
        var earth = PlanetsAndMoons.EarthBody;
        var spk = IO.Astrodynamics.Tests.Body.FrameKernelFiles.NewFile("site941", ".bsp");
        var withoutFk = IO.Astrodynamics.Tests.Body.FrameKernelFiles.NewFile("site941_without");
        var withFk = IO.Astrodynamics.Tests.Body.FrameKernelFiles.NewFile("site941_with");
        new Site(941, "RV941", earth, new Planetodetic(0.1, 0.6, 100.0))
            .WriteEphemeris(new Window(TimeSystem.Time.J2000Tdb.AddDays(-1.0), TimeSystem.Time.J2000Tdb.AddDays(1.0)), spk);
        Assert.Empty(KernelShadowing.Find([spk], KernelShadowing.SolarSystem));
        SpiceApi.Instance.LoadKernels(spk);
        try
        {
            var epoch = TimeSystem.Time.J2000Tdb.AddHours(12.0);
            var reference = new Site(941, "RV941", earth);
            Assert.True(reference.IsSpiceBacked);
            Assert.False(SpiceApi.KernelDefinesFrame(reference.Frame.Id!.Value));
            var referenceOrientation = reference.Frame.ToFrame(Frames.Frame.ICRF, epoch);
            reference.WriteFrame(withoutFk);

            using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
            var site = new Site(941, "RV941", earth);
            Assert.Equal(reference.Planetodetic.Longitude, site.Planetodetic.Longitude);
            Assert.Equal(reference.Planetodetic.Latitude, site.Planetodetic.Latitude);
            Assert.Equal(reference.Planetodetic.Altitude, site.Planetodetic.Altitude);
            var orientation = site.Frame.ToFrame(Frames.Frame.ICRF, epoch);
            Assert.Equal(0.0, RotationAngle(referenceOrientation.Rotation.Conjugate() * orientation.Rotation));
            Assert.Equal(referenceOrientation.AngularVelocity, orientation.AngularVelocity);
            site.WriteFrame(withFk);
            Assert.Equal(File.ReadAllBytes(withoutFk.FullName), File.ReadAllBytes(withFk.FullName));
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(spk);
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(spk);
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(withoutFk);
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(withFk);
        }
    }

    /// <summary>
    /// The frame kernel of DSS-13 (its kernel frame as a TK matrix relative to the body's frame) is written relative to
    /// ITRF93 under the parameters, byte for byte the file written without them (#994, D and G).
    /// </summary>
    [Fact]
    public void TheFrameKernelOfAKernelSiteIsUnchanged()
    {
        var earth = PlanetsAndMoons.EarthBody;
        var without = IO.Astrodynamics.Tests.Body.FrameKernelFiles.NewFile("dss13_without");
        var with = IO.Astrodynamics.Tests.Body.FrameKernelFiles.NewFile("dss13_with");
        try
        {
            new Site(13, "DSS-13", earth).WriteFrame(without);
            using (EarthOrientation.Set(EarthOrientation.From2025.Value))
            {
                new Site(13, "DSS-13", earth).WriteFrame(with);
            }

            Assert.Contains("RELATIVE  = 'ITRF93'", File.ReadAllText(with.FullName));
            Assert.Equal(File.ReadAllBytes(without.FullName), File.ReadAllBytes(with.FullName));
        }
        finally
        {
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(without);
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(with);
        }
    }

    // Measured between the topocentric frame of a site from coordinates and the ITRS turned by the closed-form topocentric
    // matrix: 2.286e-16 rad on Linux x64 and Windows x64, 2.862e-16 rad on macOS arm64 (CI run 50106474510, 2026-12-17). Twice the worst
    private const double TopocentricClosedFormThreshold = 5.8e-16;

    // Measured on Linux x64 (2026-12-17): 8.354e-2 m between a site of DSS-13's coordinates in the ITRS and in ITRF93 at
    // 2025-10-15T12:00 TDB (the rotation between the two frames, 9 mas at most over 2025-01 to 2026-02, ItrsFrameTests).
    // The same on Linux x64, Windows x64 and macOS arm64 (CI run 50106474510, 2026-12-17); twice it
    private const double ItrsAgainstItrf93Threshold = 0.17;

    /// <summary>
    /// A site from coordinates follows the Earth's frame, the ITRS of the parameters (#994, D): its construction reads no
    /// orientation at J2000 (the parameters do not cover it), its initial state is in the ITRS, and its topocentric frame
    /// is the ITRS turned by the topocentric matrix of its coordinates, built here in closed form from the north, west and
    /// zenith directions. The same coordinates in ITRF93 lie within the rotation between the two frames, about 27 cm at most.
    /// </summary>
    [Fact]
    public void ASiteFromCoordinatesFollowsTheItrs()
    {
        var earth = PlanetsAndMoons.EarthBody;
        var coordinates = new Site(13, "DSS-13", earth).Planetodetic;
        var inItrf93 = new Site(942, "S942", earth, coordinates).GetEphemeris(Epoch, earth, Frames.Frame.ICRF, Aberration.None);

        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var site = new Site(942, "S942", earth, coordinates);
        Assert.False(site.IsSpiceBacked);
        Assert.Same(earth.Frame, site.InitialOrbitalParameters.Frame);
        Assert.Same(earth.Frame, site.BodyFixedFrame);

        // The topocentric frame: X north, Y west, Z zenith, in the ITRS
        double lon = coordinates.Longitude, lat = coordinates.Latitude;
        var north = new Vector3(-System.Math.Sin(lat) * System.Math.Cos(lon), -System.Math.Sin(lat) * System.Math.Sin(lon), System.Math.Cos(lat));
        var west = new Vector3(System.Math.Sin(lon), -System.Math.Cos(lon), 0.0);
        var zenith = new Vector3(System.Math.Cos(lat) * System.Math.Cos(lon), System.Math.Cos(lat) * System.Math.Sin(lon), System.Math.Sin(lat));
        var itrsToIcrf = earth.Frame.ToFrame(Frames.Frame.ICRF, Epoch).Rotation;
        var siteToIcrf = site.Frame.ToFrame(Frames.Frame.ICRF, Epoch).Rotation;
        double worst = new[] { (Vector3.VectorX, north), (Vector3.VectorY, west), (Vector3.VectorZ, zenith) }
            .Max(p => AngleBetween(p.Item1.Rotate(siteToIcrf), p.Item2.Rotate(itrsToIcrf)));
        _output.WriteLine($"MEASURE #994 topocentric frame of a site from coordinates against the ITRS and the closed form: {worst:E3} rad");
        Assert.True(worst <= TopocentricClosedFormThreshold, $"{worst:E3} rad");

        var inItrs = site.GetEphemeris(Epoch, earth, Frames.Frame.ICRF, Aberration.None);
        double distance = (inItrs.Position - inItrf93.Position).Magnitude();
        _output.WriteLine($"MEASURE #994 a site of DSS-13's coordinates in the ITRS against ITRF93: {distance:E3} m");
        Assert.True(distance > 0.0);
        Assert.True(distance <= ItrsAgainstItrf93Threshold, $"{distance:E3} m");
    }

    // Measured on Linux x64, Windows x64 and macOS arm64 (CI run 50106474510, 2026-12-17) over 2025-10-15: the frame kernel SPICE reads against the library's ITRS
    // topocentric frame, 3.804e-8 rad at worst (0.243 m at the Earth's equatorial radius), and the site of the SPK against
    // the library's, 8.354e-2 m at worst, the same on the three. Twice them
    private const double WrittenFrameThreshold = 7.7e-8;
    private const double WrittenPositionThreshold = 0.17;

    /// <summary>
    /// The frame kernel and the SPK of a site from coordinates under the parameters name ITRF93, which SPICE loads, with
    /// the numbers of the ITRS unchanged (#994, G): byte for byte the files written without the parameters, and SPICE reads
    /// them within the rotation between ITRF93 and the ITRS of the library's site, about 27 cm at most. The frame kernel is
    /// loaded with its frame and body renamed (1399943, S943_TOPO, 399943), so that the site keeps its own frame.
    /// </summary>
    [Fact]
    public void TheKernelsOfASiteFromCoordinatesNameItrf93()
    {
        var earth = PlanetsAndMoons.EarthBody;
        var coordinates = new Site(13, "DSS-13", earth).Planetodetic;
        var fkWithout = IO.Astrodynamics.Tests.Body.FrameKernelFiles.NewFile("site942_without");
        var fkWith = IO.Astrodynamics.Tests.Body.FrameKernelFiles.NewFile("site942_with");
        var renamed = IO.Astrodynamics.Tests.Body.FrameKernelFiles.NewFile("site942_renamed");
        var spkWithout = IO.Astrodynamics.Tests.Body.FrameKernelFiles.NewFile("site942_without", ".bsp");
        var spkWith = IO.Astrodynamics.Tests.Body.FrameKernelFiles.NewFile("site942_with", ".bsp");
        try
        {
            var withoutSetting = new Site(942, "S942", earth, coordinates);
            withoutSetting.WriteFrame(fkWithout);
            withoutSetting.WriteEphemeris(Day, spkWithout);

            using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
            var site = new Site(942, "S942", earth, coordinates);
            site.WriteFrame(fkWith);
            site.WriteEphemeris(Day, spkWith);

            var text = File.ReadAllText(fkWith.FullName);
            Assert.Contains("TKFRAME_1399942_RELATIVE  = 'ITRF93'", text);
            Assert.Equal(File.ReadAllBytes(fkWithout.FullName), File.ReadAllBytes(fkWith.FullName));
            Assert.Equal(File.ReadAllBytes(spkWithout.FullName), File.ReadAllBytes(spkWith.FullName));

            File.WriteAllText(renamed.FullName, text.Replace("1399942", "1399943").Replace("399942", "399943")
                .Replace("S942_TOPO", "S943_TOPO").Replace("'S942'", "'S943'"));
            Assert.Empty(KernelShadowing.Find([renamed, spkWith], KernelShadowing.SolarSystem));
            SpiceApi.Instance.LoadKernels(renamed);
            SpiceApi.Instance.LoadKernels(spkWith);
            try
            {
                foreach (var epoch in new[] { Day.StartDate, Epoch, Day.EndDate })
                {
                    var spiceFrame = SpiceApi.Instance.TransformFrame(epoch, new Frames.Frame("S943_TOPO"), Frames.Frame.ICRF).Rotation;
                    var library = site.Frame.ToFrame(Frames.Frame.ICRF, epoch).Rotation;
                    double angle = RotationAngle(spiceFrame.Conjugate() * library);
                    var spicePosition = SpiceApi.Instance.ReadEphemeris(epoch, 399, site.NaifId, Frames.Frame.ICRF, Aberration.None).Position;
                    var libraryPosition = site.GetEphemeris(epoch, earth, Frames.Frame.ICRF, Aberration.None).Position;
                    double distance = (spicePosition - libraryPosition).Magnitude();
                    _output.WriteLine($"MEASURE #994 written frame kernel of a site from coordinates against its ITRS frame at {epoch}: {angle:E3} rad " +
                                      $"({angle * earth.EquatorialRadius:E3} m at the equatorial radius); its SPK read by SPICE against the site: {distance:E3} m");
                    Assert.True(angle <= WrittenFrameThreshold, $"{angle:E3} rad");
                    Assert.True(distance <= WrittenPositionThreshold, $"{distance:E3} m");
                }
            }
            finally
            {
                SpiceApi.Instance.UnloadKernels(spkWith);
                SpiceApi.Instance.UnloadKernels(renamed);
            }
        }
        finally
        {
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(fkWithout);
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(fkWith);
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(renamed);
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(spkWithout);
            IO.Astrodynamics.Tests.Body.FrameKernelFiles.Delete(spkWith);
        }
    }
}
