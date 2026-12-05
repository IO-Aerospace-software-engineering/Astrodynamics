// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// The SPK of L3 (393) that the tests of <see cref="LagrangePointCoverageTests"/> read: test states about the Earth
/// barycentre (3) in J2000 every 600 s from 2023-01-01 00:00 to 2023-01-10 00:00 TDB only, so not at J2000 TDB, written by
/// <see cref="SpiceApi.WriteEphemeris"/>, loaded for the class and unloaded and deleted in <see cref="Dispose"/>. The states
/// are those of L1 (391, <c>L1_de431.bsp</c>) moved along the J2000 z axis by <see cref="DriftSpeed"/> times the time from
/// <see cref="Middle"/>, a smooth motion that crosses the Earth's disc as seen from the Sun about the middle of the
/// coverage; the reference of every test is SPICE reading this kernel, not the states. No kernel of
/// <c>Data/SolarSystem</c> holds 393 (it has no L3 SPK), which <see cref="KernelShadowing"/> checks.
/// </summary>
public sealed class L3Kernel : IDisposable
{
    internal const int L3Id = 393;

    internal static readonly TimeSystem.Time Start = new(2023, 1, 1, 0, 0, 0, TimeScale.TDB);
    internal static readonly TimeSystem.Time End = new(2023, 1, 10, 0, 0, 0, TimeScale.TDB);
    internal static readonly TimeSystem.Time Middle = new(2023, 1, 5, 12, 0, 0, TimeScale.TDB);

    // 1e8 m over the nine days of the coverage, along the J2000 z axis
    internal const double DriftSpeed = 1.0e8 / (9.0 * 86400.0);

    private readonly DirectoryInfo _directory;
    internal FileInfo Spk { get; }

    public L3Kernel()
    {
        TestKernels.EnsureSolarSystem();
        _directory = Directory.CreateTempSubdirectory("l3862-");
        Spk = new FileInfo(Path.Combine(_directory.FullName, "l3862.bsp"));
        var states = new Window(Start, End).Sample(TimeSpan.FromSeconds(600.0)).Select(t =>
        {
            var l1 = SpiceApi.Instance.ReadEphemeris(t, 3, 391, Frames.Frame.ICRF, Aberration.None);
            double dt = (t - Middle).TotalSeconds;
            return new StateVector(l1.Position + new Vector3(0.0, 0.0, DriftSpeed * dt), l1.Velocity + new Vector3(0.0, 0.0, DriftSpeed),
                l1.Observer, t, Frames.Frame.ICRF);
        }).ToArray();
        LabelAssert.Equal(End, states[^1].Epoch);
        SpiceApi.Instance.WriteEphemeris(Spk, L3Id, states);
        Assert.Empty(KernelShadowing.Find([Spk], KernelShadowing.SolarSystem));
        SpiceApi.Instance.LoadKernels(Spk);
    }

    public void Dispose()
    {
        SpiceApi.Instance.UnloadKernels(Spk);
        _directory.Delete(true);
    }
}

/// <summary>
/// #862: <see cref="CelestialItem.Create"/> of a Lagrange point (391 to 395) built a <see cref="LagrangePoint"/> with the
/// public constructor, which reads its state at J2000 TDB, so that an SPK that does not cover J2000 failed the reads by
/// identifier with SPICE's error naming 2000 JAN 01 (<see cref="SpiceApi.ReadEphemeris(TimeSystem.Time, int, int, Frames.Frame, Aberration)"/>
/// with the point as observer, the occultation search with the point as front body given by its identifier), although
/// they read at other epochs. The point is now built with <c>InitialOrbitalParameters</c> null when the state at J2000 is
/// missing (decided by S. Guillet, 2026-12-05), as a planet the kernels do not chain to its barycentre, and a read at an
/// epoch no kernel covers throws SPICE's error naming that epoch. The epochs read outside the coverage of
/// <see cref="L3Kernel"/> are in 2030, which no kernel of 393 covers.
/// </summary>
public class LagrangePointCoverageTests : IClassFixture<L3Kernel>
{
    private readonly ITestOutputHelper _output;

    // The library's occultation search with the front body given by its identifier against gfoclt_c on the same kernels,
    // both at their 1e-6 s convergence tolerance, the worst end of the window: 5.000e-7 s on Linux x64 (the MEASURE line,
    // 2026-12-05). Provisional: twice the Linux x64 value, to be confirmed from the CI logs of Linux x64, Windows x64 and
    // macOS arm64
    private const double OccultationThreshold = 1.0e-6;

    private static readonly TimeSystem.Time NoData = new(2030, 1, 1, 0, 0, 0, TimeScale.TDB);

    public LagrangePointCoverageTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static TimeSystem.Time[] CoveredEpochs =>
        [L3Kernel.Start, L3Kernel.Start.AddSeconds(300.0), new TimeSystem.Time(2023, 1, 5, 3, 17, 20, 500, TimeScale.TDB), L3Kernel.End];

    [Fact]
    public void Create_OfAPointWhoseSpkMissesJ2000_HasNoOrbit()
    {
        var point = Assert.IsType<LagrangePoint>(CelestialItem.Create(L3Kernel.L3Id));
        Assert.Equal(L3Kernel.L3Id, point.NaifId);
        Assert.Equal("L3", point.Name);
        Assert.Null(point.InitialOrbitalParameters);
        Assert.Empty(point.GetCentersOfMotion());

        // The public constructor at J2000, the caller's epoch, still reports the missing state at J2000
        var e = Assert.Throws<SpiceException>(() => new LagrangePoint(new NaifObject(L3Kernel.L3Id, "L3")));
        Assert.Contains("2000 JAN 01", e.Message);

        // At an epoch the SPK covers, the public constructor has the orbit of spkezr_c about the Earth barycentre
        var epoch = new TimeSystem.Time(2023, 1, 5, 3, 17, 20, 500, TimeScale.TDB);
        var atEpoch = new LagrangePoint(new NaifObject(L3Kernel.L3Id, "L3"), epoch).InitialOrbitalParameters.ToStateVector();
        var expected = SpiceApi.Instance.ReadEphemeris(epoch, 3, L3Kernel.L3Id, Frames.Frame.ECLIPJ2000, Aberration.None);
        Assert.Equal(expected.Position, atEpoch.Position);
        Assert.Equal(expected.Velocity, atEpoch.Velocity);
    }

    /// <summary>
    /// L3 as observer, which threw SPICE's error at J2000 before, is the exact negation of L3 read from the Earth, the rule of
    /// <see cref="NativeAbortGuardTests.ReadEphemeris_FromAnUnnamedLagrangePoint_IsALagrangePoint"/> (<c>spkezr_c</c>
    /// subtracts the same two states from the solar system barycentre), inside and at both ends of the coverage, on both
    /// overloads.
    /// </summary>
    [Fact]
    public void ReadEphemeris_FromAPointWhoseSpkMissesJ2000_IsTheNegationOfItsRead()
    {
        var reads = CoveredEpochs.Select(t => SpiceApi.Instance.ReadEphemeris(t, L3Kernel.L3Id, 399, Frames.Frame.ICRF, Aberration.None))
            .Concat(SpiceApi.Instance.ReadEphemeris(new Window(L3Kernel.Start, L3Kernel.Start.AddSeconds(1800.0)), L3Kernel.L3Id, 399,
                Frames.Frame.ICRF, Aberration.None, TimeSpan.FromSeconds(600.0)))
            .Concat(SpiceApi.Instance.ReadEphemeris(new Window(L3Kernel.End.AddSeconds(-1800.0), L3Kernel.End), L3Kernel.L3Id, 399,
                Frames.Frame.ICRF, Aberration.None, TimeSpan.FromSeconds(600.0)))
            .ToArray();
        Assert.Equal(CoveredEpochs.Length + 8, reads.Length);
        LabelAssert.Equal(L3Kernel.End, reads[^1].Epoch);
        foreach (var read in reads)
        {
            var observer = Assert.IsType<LagrangePoint>(read.Observer);
            Assert.Equal(L3Kernel.L3Id, observer.NaifId);
            Assert.Equal("L3", observer.Name);
            Assert.Null(observer.InitialOrbitalParameters);
            var reversed = SpiceApi.Instance.ReadEphemeris(read.Epoch, 399, L3Kernel.L3Id, Frames.Frame.ICRF, Aberration.None);
            // L3's test states are about 1.5e9 m from the Earth: the reference is a state, not the zeros of a refused read
            Assert.True(reversed.Position.Magnitude() > 1.0e9);
            double dr = (read.Position + reversed.Position).Magnitude();
            double dv = (read.Velocity + reversed.Velocity).Magnitude();
            _output.WriteLine($"MEASURE #862 L3 observer at {read.Epoch} |dr| m: {dr:E3}, |dv| m/s: {dv:E3}");
            Assert.Equal(0.0, dr);
            Assert.Equal(0.0, dv);
        }

        // The point built by Create reads its state at the epoch asked, spkezr_c's
        var point = CelestialItem.Create(L3Kernel.L3Id);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        foreach (var epoch in CoveredEpochs)
        {
            var state = point.GetEphemeris(epoch, earth, Frames.Frame.ICRF, Aberration.None);
            var expected = SpiceApi.Instance.ReadEphemeris(epoch, 399, L3Kernel.L3Id, Frames.Frame.ICRF, Aberration.None);
            Assert.Equal(expected.Position, state.Position);
            Assert.Equal(expected.Velocity, state.Velocity);
        }
    }

    /// <summary>
    /// A read of L3 at an epoch no kernel covers, as observer or as target, by both overloads, throws SPICE's error naming
    /// that epoch, not J2000 (the error the construction of the observer threw before).
    /// </summary>
    [Fact]
    public void ReadEphemeris_OfAPointAtAnEpochWithoutData_NamesThatEpoch()
    {
        Action[] reads =
        [
            () => SpiceApi.Instance.ReadEphemeris(NoData, L3Kernel.L3Id, 399, Frames.Frame.ICRF, Aberration.None),
            () => SpiceApi.Instance.ReadEphemeris(NoData, 399, L3Kernel.L3Id, Frames.Frame.ICRF, Aberration.None),
            () => SpiceApi.Instance.ReadEphemeris(new Window(NoData, NoData.AddSeconds(600.0)), L3Kernel.L3Id, 399, Frames.Frame.ICRF,
                Aberration.None, TimeSpan.FromSeconds(600.0)).ToArray(),
            () => SpiceApi.Instance.ReadEphemeris(new Window(NoData, NoData.AddSeconds(600.0)), 399, L3Kernel.L3Id, Frames.Frame.ICRF,
                Aberration.None, TimeSpan.FromSeconds(600.0)).ToArray(),
            () => CelestialItem.Create(L3Kernel.L3Id).GetEphemeris(NoData, new CelestialBody(PlanetsAndMoons.Earth), Frames.Frame.ICRF,
                Aberration.None)
        ];
        foreach (var read in reads)
        {
            var e = Assert.Throws<SpiceException>(read);
            _output.WriteLine(e.Message);
            Assert.Contains("2030 JAN 01 00:00:00", e.Message);
            Assert.DoesNotContain("2000 JAN 01", e.Message);
            Assert.Contains("393", e.Message);
        }
    }

    /// <summary>
    /// The occultation search with the front body given by the identifier of L3 (a <see cref="NaifObject"/>, which the
    /// search builds with <see cref="CelestialItem.Create"/>, a point): L3's test states cross the Earth's disc seen from the
    /// Sun, one window, against <c>gfoclt_c</c> on the same kernels (front POINT, back ELLIPSOID, ANY). Before, the search
    /// threw SPICE's error at J2000.
    /// </summary>
    [Fact]
    public void FindOccultationWindows_WithAFrontPointWhoseSpkMissesJ2000_IsGfoclt()
    {
        var window = new Window(new TimeSystem.Time(2023, 1, 2, 0, 0, 0, TimeScale.TDB), new TimeSystem.Time(2023, 1, 9, 0, 0, 0, TimeScale.TDB));
        var step = TimeSpan.FromHours(1.0);
        var expected = SpiceApi.Instance.FindWindowsOnOccultationConstraint(window, 10, 399, ShapeType.Ellipsoid, L3Kernel.L3Id,
            ShapeType.Point, OccultationType.Any, Aberration.None, step).ToArray();
        var windows = TestHelpers.Sun.FindOccultationWindows(window, TestHelpers.EarthAtJ2000, new NaifObject(L3Kernel.L3Id, "L3"),
            new OccultationSearchOptions { Step = step, OccultationType = OccultationType.Any, Aberration = Aberration.None }).ToArray();

        // The reference: one transit, inside the search window
        var transit = Assert.Single(expected);
        Assert.True(transit.StartDate > window.StartDate && transit.EndDate < window.EndDate, transit.ToString());
        Assert.Single(windows);
        double worst = System.Math.Max(System.Math.Abs((windows[0].StartDate - transit.StartDate).TotalSeconds),
            System.Math.Abs((windows[0].EndDate - transit.EndDate).TotalSeconds));
        _output.WriteLine($"MEASURE #862 occultation of the Earth by L3 from the Sun, library - gfoclt: {transit}, worst {worst:E3} s");
        Assert.True(worst <= OccultationThreshold, $"{worst:E3} s");
    }
}
