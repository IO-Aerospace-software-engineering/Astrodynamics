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
    // Twice the worst value over Linux, Windows and macOS arm64 of the MEASURE line (CI logs), the rounding to the nearest
    // tick (5e-8 s) included
    private const double TrueThresholdSeconds = 1e-7;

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

        // A node of an orbit about Mars: the true local time at the longitude of its node in IAU_MARS
        var orbit = new KeplerianElements(3800000.0, 0.0, 1.6, 0.7, 0.0, 0.0, mars, epoch, Frames.Frame.ICRF);
        var sv = orbit.ToStateVector();
        var h = sv.Position.Cross(sv.Velocity).Rotate(Frames.Frame.ICRF.ToFrame(mars.Frame, epoch).Rotation);
        var node = Vector3.VectorZ.Cross(h);
        Assert.Equal(mars.LocalSolarTime(System.Math.Atan2(node.Y, node.X), epoch), orbit.Ltan());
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
        // No BODY499_J2 in the kernels of the tests
        Assert.Throws<InvalidOperationException>(() => mars.SunSynchronousOrbit(3800000.0, 0.0, epoch, TimeSpan.FromHours(15)));
    }
}

/// <summary>An SPK of Mars (499) at its barycentre (4), zero offset, from 1999 to 2051, loaded for one class.</summary>
public sealed class MarsAtBarycentreKernel : IDisposable
{
    private readonly FileInfo _file;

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
    }

    public void Dispose()
    {
        SpiceApi.Instance.UnloadKernels(_file);
        _file.Delete();
    }
}

[CollectionDefinition(nameof(MarsEphemerisCollection), DisableParallelization = true)]
public class MarsEphemerisCollection;
