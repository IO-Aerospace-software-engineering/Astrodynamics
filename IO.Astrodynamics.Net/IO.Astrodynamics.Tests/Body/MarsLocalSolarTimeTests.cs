// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// The true local solar time of Mars against CSPICE <c>et2lst_c</c>'s arithmetic (<c>lst_ref table</c>, the LT+S Sun in
/// IAU_MARS), #1000. <c>de440s.bsp</c> holds the Mars barycentre (4), not Mars (499): the fixture writes an SPK of 499 at
/// the barycentre, zero offset, as the harness does (decision O3 of the design, approved by S. Guillet, 2026-12-17: Mars
/// is within 20 cm of its barycentre, 1e-12 rad on the Sun's direction). Loading it gives every Mars body of the process
/// an orbit about its barycentre, so the class runs alone (<see cref="MarsEphemerisCollection"/>) and unloads it after.
/// </summary>
[Collection(nameof(MarsEphemerisCollection))]
public class MarsLocalSolarTimeTests : IClassFixture<MarsAtBarycentreKernel>
{
    // Twice the worst value over Linux, Windows and macOS arm64 of the MEASURE line (CI logs; 4.9e-8 s and 4.1e-8 s on the
    // three platforms in CI run 50047126216, 2026-12-17), the rounding to the nearest tick (5e-8 s) included
    private const double TrueThresholdSeconds = 1e-7;
    private const double NodeThresholdSeconds = 1e-7; // the harness prints the nanosecond

    private readonly ITestOutputHelper _output;

    public MarsLocalSolarTimeTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static CelestialBody Mars => new(PlanetsAndMoons.Mars);

    [Fact]
    public void TrueLocalSolarTime_IsEt2lstArithmetic()
    {
        var mars = Mars;
        double worst = 0.0;
        int count = 0;
        foreach (var row in LocalSolarTimeTests.Table().Where(r => r.Body == "MARS"))
        {
            var lst = mars.LocalSolarTime(row.Longitude, TimeSystem.Time.Create(row.Et, TimeScale.TDB));
            LocalSolarTimeTests.AssertTimeOfDay(lst);
            worst = System.Math.Max(worst, System.Math.Abs(LocalSolarTimeTests.DayDifference(lst, row.True)));
            count++;
        }

        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"MEASURE true local solar time, Mars, {count} points: {worst:E3} s"));
        Assert.Equal(168, count);
        Assert.True(worst <= TrueThresholdSeconds, $"{worst:E3} s");
    }

    [Fact]
    public void SiteAndOrbitAboutMars()
    {
        var mars = Mars;
        var epoch = new TimeSystem.Time(2021, 2, 18, 20, 55, 0, TimeScale.UTC);
        var jezero = new Site(4001, "LST_JEZERO", mars, new Planetodetic(77.45 * IO.Astrodynamics.Constants.Deg2Rad, 18.44 * IO.Astrodynamics.Constants.Deg2Rad, 0.0));
        Assert.Equal(mars.LocalSolarTime(jezero.Planetodetic.Longitude, epoch), jezero.LocalSolarTime(epoch));

    }

    [Fact]
    public void LocalTimeOfNodes_MatchSpice()
    {
        // lst_ref nodes mars: the node and the LT+S Sun in IAU_MARS, planes of 92.6°, 45°, 150° and 1.5°
        var mars = Mars;
        double worst = 0.0;
        foreach (var f in File.ReadLines(Path.Combine("Data", "LocalSolarTimeReference", "mars_node_local_times.txt"))
                     .Select(line => line.Split(' ').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray()))
        {
            var orbit = new KeplerianElements(3800000.0, 0.0, f[2], f[1], 0.0, 0.0, mars, TimeSystem.Time.Create(f[0], TimeScale.TDB), Frames.Frame.ICRF);
            worst = System.Math.Max(worst, System.Math.Abs(LocalSolarTimeTests.DayDifference(orbit.Ltan(), f[3])));
            worst = System.Math.Max(worst, System.Math.Abs(LocalSolarTimeTests.DayDifference(orbit.Ltdn(), f[3] + 43200.0)));
        }

        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"MEASURE LTAN about Mars, 4 planes: {worst:E3} s"));
        Assert.True(worst <= NodeThresholdSeconds, $"{worst:E3} s");
    }

    [Theory]
    [InlineData(OrbitalNode.Ascending, 15.0)]
    [InlineData(OrbitalNode.Descending, 3.25)]
    public void SunSynchronousOrbit_AboutMars(OrbitalNode node, double hours)
    {
        // BODY499_J2 of the fixture; the inclination of the closed form against the equator of IAU_MARS, the local time back
        var mars = Mars;
        var epoch = new TimeSystem.Time(2021, 2, 18, 0, 0, 0, TimeScale.TDB);
        double a = 3800000.0, e = 0.001;
        var orbit = mars.SunSynchronousOrbit(a, e, epoch, TimeSpan.FromHours(hours), node);
        double n = mars.GetEphemeris(epoch, Stars.SunBody, Frames.Frame.ICRF, Aberration.LT).MeanMotion();
        double expected = System.Math.Acos(2.0 * System.Math.Pow(a, 3.5) * System.Math.Pow(1 - e * e, 2) * n
                                           / (3.0 * System.Math.Sqrt(mars.GM) * -mars.J2 * mars.EquatorialRadius * mars.EquatorialRadius));
        var sv = orbit.ToStateVector();
        var q = Frames.Frame.ICRF.ToFrame(mars.Frame, epoch).Rotation;
        var h = sv.Position.Cross(sv.Velocity).Rotate(q);
        Assert.True(System.Math.Abs(System.Math.Acos(h.Z / h.Magnitude()) - expected) < 1e-12);
        var read = node == OrbitalNode.Ascending ? orbit.Ltan() : orbit.Ltdn();
        Assert.True(System.Math.Abs(LocalSolarTimeTests.DayDifference(read, hours * 3600.0)) <= 1e-7);
        Assert.True(System.Math.Abs(sv.Position.Rotate(q).Z) < 1e-9 * sv.Position.Magnitude());
    }

    [Fact]
    public void SunSynchronousOrbit_PoleAwayFromTheOrbitNormal_Throws()
    {
        // A body whose frame has its pole 90° or more from the angular momentum of its heliocentric orbit: Mars associated
        // with IAU_MARS turned by 180° about its X axis, for this test only (the class runs alone); the Sun moves retrograde
        // on that equator and the overload refuses it. No planet frame of SPICE does this (their north pole is on the north
        // side of the invariable plane)
        var kernel = new FileInfo(Path.Combine(Path.GetTempPath(), $"lst_flipped_mars_{Guid.NewGuid():N}.tf"));
        File.WriteAllText(kernel.FullName, string.Join("\n",
            "KPL/FK", "\\begindata",
            "OBJECT_MARS_FRAME = 'LST_FLIPPED_MARS'",
            "FRAME_LST_FLIPPED_MARS = 1499001", "FRAME_1499001_NAME = 'LST_FLIPPED_MARS'", "FRAME_1499001_CLASS = 4",
            "FRAME_1499001_CLASS_ID = 1499001", "FRAME_1499001_CENTER = 499", "TKFRAME_1499001_RELATIVE = 'IAU_MARS'",
            "TKFRAME_1499001_SPEC = 'ANGLES'", "TKFRAME_1499001_UNITS = 'DEGREES'", "TKFRAME_1499001_AXES = ( 1, 2, 3 )",
            "TKFRAME_1499001_ANGLES = ( 180.0, 0.0, 0.0 )", "\\begintext", ""));
        try
        {
            SpiceApi.Instance.LoadKernels(kernel);
            var flipped = Mars;
            Assert.Equal("LST_FLIPPED_MARS", flipped.Frame.Name);
            var epoch = new TimeSystem.Time(2021, 2, 18, 0, 0, 0, TimeScale.TDB);
            Assert.Throws<InvalidOperationException>(() => flipped.SunSynchronousOrbit(3800000.0, 0.001, epoch, TimeSpan.FromHours(15)));
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(kernel);
            kernel.Delete();
        }

        Assert.Equal("IAU_MARS", Mars.Frame.Name);
    }

    [Fact]
    public void Exceptions()
    {
        var mars = Mars;
        var epoch = new TimeSystem.Time(2021, 1, 1, TimeScale.TDB);
        Assert.Equal("kind", Assert.Throws<ArgumentException>(() => mars.LocalSolarTime(0.0, epoch, SolarTimeKind.Mean)).ParamName);
        var orbit = new KeplerianElements(3800000.0, 0.0, 1.6, 0.7, 0.0, 0.0, mars, epoch, Frames.Frame.ICRF);
        Assert.Equal("kind", Assert.Throws<ArgumentException>(() => orbit.Ltdn(SolarTimeKind.Mean)).ParamName);
        Assert.Equal("kind", Assert.Throws<ArgumentException>(() =>
            mars.SunSynchronousOrbit(3800000.0, 0.0, epoch, TimeSpan.FromHours(15), kind: SolarTimeKind.Mean)).ParamName);
        // No sun-synchronous inclination far from Mars
        Assert.Equal("semiMajorAxis", Assert.Throws<ArgumentOutOfRangeException>(() =>
            mars.SunSynchronousOrbit(30000000.0, 0.0, epoch, TimeSpan.FromHours(15))).ParamName);
    }
}

/// <summary>
/// An SPK of Mars (499) at its barycentre (4), zero offset, from 1999 to 2051, and a text kernel of BODY499_J2, which no
/// kernel of Data/SolarSystem defines (1.9566e-3, Konopliv et al. 2016's C20 unnormalized, a test input), loaded for one
/// class.
/// </summary>
public sealed class MarsAtBarycentreKernel : IDisposable
{
    private readonly FileInfo _file;
    private readonly FileInfo _j2;

    public MarsAtBarycentreKernel()
    {
        TestKernels.EnsureSolarSystem();
        _file = new FileInfo(Path.Combine(Path.GetTempPath(), $"mars_at_barycentre_{Guid.NewGuid():N}.bsp"));
        var first = new TimeSystem.Time(1999, 1, 1, TimeScale.TDB);
        var last = new TimeSystem.Time(2051, 1, 1, TimeScale.TDB);
        var states = Enumerable.Range(0, 8)
            .Select(i => first + (last - first) * (i / 7.0))
            .Select(epoch => new StateVector(Vector3.Zero, Vector3.Zero, Barycenters.MarsBarycenter, epoch, Frames.Frame.ICRF))
            .ToArray();
        SpiceApi.Instance.WriteEphemeris(_file, 499, states);
        SpiceApi.Instance.LoadKernels(_file);
        _j2 = new FileInfo(Path.Combine(Path.GetTempPath(), $"mars_j2_{Guid.NewGuid():N}.tpc"));
        File.WriteAllText(_j2.FullName, "KPL/PCK\n\\begindata\nBODY499_J2 = ( 1.9566D-3 )\n\\begintext\n");
        SpiceApi.Instance.LoadKernels(_j2);
    }

    public void Dispose()
    {
        SpiceApi.Instance.UnloadKernels(_j2);
        _j2.Delete();
        SpiceApi.Instance.UnloadKernels(_file);
        _file.Delete();
    }
}

[CollectionDefinition(nameof(MarsEphemerisCollection), DisableParallelization = true)]
public class MarsEphemerisCollection;
