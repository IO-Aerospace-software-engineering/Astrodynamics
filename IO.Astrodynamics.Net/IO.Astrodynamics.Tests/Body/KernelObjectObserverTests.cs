// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using IO.Astrodynamics.Exceptions;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// The SPK of NOTO (398989, a built-in name of SPICE whose identifier has the form of a site of 398, a body SPICE does
/// not name) that the tests of <see cref="KernelObjectObserverTests"/> read: a station fixed on the Earth at 14.989° E,
/// 36.876° N, 100 m (about NOTO's place in Sicily; any fixed point would do), its states relative to the Earth in J2000
/// those of a <see cref="Site"/> built from the same coordinates, every 60 s over a day about 2024-01-01 12:00 TDB, written
/// by <see cref="SpiceApi.WriteEphemeris"/> and loaded for the class, unloaded in <see cref="Dispose"/>. No kernel of
/// <c>Data/SolarSystem</c> holds 398989 (its SPKs hold 1 to 10, 199, 299, 301, 399, 391 to 395 and the 17 DSN stations of
/// <c>earthstns_itrf93_201023.bsp</c>, spiceypy 8.4.0 <c>spkobj</c>, 2026-11-18), which <see cref="KernelShadowing"/>
/// checks.
/// </summary>
public sealed class NotoKernel : IDisposable
{
    internal const int NotoId = 398989;
    internal static readonly TimeSystem.Time Epoch = TimeSystem.Time.CreateTdb(757425600.0); // 2024-01-01 12:00:00 TDB

    internal static Planetodetic Coordinates => new(14.989 * IO.Astrodynamics.Constants.Deg2Rad, 36.876 * IO.Astrodynamics.Constants.Deg2Rad, 100.0);

    private readonly DirectoryInfo _directory;
    internal FileInfo Spk { get; }

    public NotoKernel()
    {
        TestKernels.EnsureSolarSystem();
        _directory = Directory.CreateTempSubdirectory("noto750-");
        Spk = new FileInfo(Path.Combine(_directory.FullName, "noto750.bsp"));
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var site = new Site(989, "N750", earth, Coordinates);
        var states = site.GetEphemeris(new Window(Epoch.AddHours(-12.0), Epoch.AddHours(12.0)), earth, Frames.Frame.ICRF, Aberration.None,
            TimeSpan.FromSeconds(60.0)).Select(s => s.ToStateVector()).ToArray();
        SpiceApi.Instance.WriteEphemeris(Spk, NotoId, states);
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
/// #750: SPICE's built-in NOTO (398989) and NEW NORCIA (398990) as observers. Their identifiers have the form of a site of
/// 398 (<see cref="SpiceApi.IsSiteId"/>), a body SPICE does not name (<see cref="SpiceApi.IsSiteOfNamedBody"/>), so they
/// are objects of the kernels read by their identifier (internal <see cref="KernelObject"/>): the read is
/// <c>spkezr_c</c>'s, the state with their SPK loaded and SPICE's missing-data error otherwise. Before the fix the reads by
/// identifiers built them as a site of the body 398 and threw <see cref="ArgumentException"/> "The NAIF identifier 398 has
/// no name in SPICE" (measured on f70ee32), and a frame centred on NOTO threw the same.
/// </summary>
public class KernelObjectObserverTests : IClassFixture<NotoKernel>
{
    private const int NewNorciaId = 398990;
    private readonly ITestOutputHelper _output;

    private static readonly Aberration[] Flags =
    [
        Aberration.None, Aberration.LT, Aberration.LtS, Aberration.CN, Aberration.CnS, Aberration.XLT, Aberration.XltS,
        Aberration.XCN, Aberration.XcnS
    ];

    // The NOTO SPK against the site it was written from, the interpolation of the native writer's segment between its 60 s
    // states: 8.872e-9 m on the three and 6.483e-13 m/s on Linux x64 (6.105e-13 m/s on Windows x64 and macOS arm64; the
    // MEASURE lines, CI run 44395076184, 2026-11-18), twice the worst rounded up at two digits
    private const double SpkPositionTolerance = 1.8e-8;
    private const double SpkVelocityTolerance = 1.3e-12;

    // A frame centred on NOTO against its closed form, the same arithmetic as the library's (the light time of NOTO from the
    // site, its rate and the rotation of the frame at its epoch): 0 on Linux x64, Windows x64 and macOS arm64 (CI run
    // 44395076184, 2026-11-18), as the frame by name centred on LRO of LightTimeCorrectionTests
    private const double FramePositionTolerance = 0.0;
    private const double FrameVelocityTolerance = 0.0;

    public KernelObjectObserverTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static TimeSystem.Time[] Epochs => [NotoKernel.Epoch, NotoKernel.Epoch.AddSeconds(7000.0), NotoKernel.Epoch.AddSeconds(-31000.0)];

    [Fact]
    public void ReadEphemeris_FromNoto_IsTheReadOfItsIdentifier()
    {
        foreach (var epoch in Epochs)
        {
            // Act
            var fromNoto = SpiceApi.Instance.ReadEphemeris(epoch, NotoKernel.NotoId, 399, Frames.Frame.ICRF, Aberration.None);
            var toNoto = SpiceApi.Instance.ReadEphemeris(epoch, 399, NotoKernel.NotoId, Frames.Frame.ICRF, Aberration.None);

            // Assert: the observer is NOTO, read by its identifier; the geometric state is the negation of NOTO from the Earth
            Assert.IsType<KernelObject>(fromNoto.Observer);
            Assert.Equal(NotoKernel.NotoId, fromNoto.Observer.NaifId);
            Assert.Equal("NOTO", fromNoto.Observer.Name);
            Assert.True(fromNoto.Observer.IsSpiceBacked);
            Assert.Equal(toNoto.Position.Inverse(), fromNoto.Position);
            Assert.Equal(toNoto.Velocity.Inverse(), fromNoto.Velocity);
        }
    }

    /// <summary>NOTO as target, the control: its SPK holds the states of the site it was written from.</summary>
    [Fact]
    public void ReadEphemeris_OfNoto_IsTheSiteItWasWrittenFrom()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var site = new Site(989, "N750", earth, NotoKernel.Coordinates);
        double worstPosition = 0.0, worstVelocity = 0.0;
        for (int k = 0; k <= 48; k++)
        {
            var epoch = NotoKernel.Epoch.AddSeconds(-11.0 * 3600.0 + 1650.5 * k);
            var read = SpiceApi.Instance.ReadEphemeris(epoch, 399, NotoKernel.NotoId, Frames.Frame.ICRF, Aberration.None);
            var expected = site.GetGeometricStateRelativeTo(epoch, earth);
            worstPosition = System.Math.Max(worstPosition, (read.Position - expected.Position).Magnitude());
            worstVelocity = System.Math.Max(worstVelocity, (read.Velocity - expected.Velocity).Magnitude());
        }

        _output.WriteLine($"MEASURE #750 NOTO SPK against its site: position {worstPosition:E3} m, velocity {worstVelocity:E3} m/s");
        Assert.True(worstPosition <= SpkPositionTolerance, $"{worstPosition:E3} m");
        Assert.True(worstVelocity <= SpkVelocityTolerance, $"{worstVelocity:E3} m/s");
    }

    [Fact]
    public void ReadEphemeris_WindowFromNoto_IsTheReadOfEachEpoch()
    {
        // Act
        var window = new Window(NotoKernel.Epoch, NotoKernel.Epoch.AddSeconds(600.0));
        var states = SpiceApi.Instance.ReadEphemeris(window, NotoKernel.NotoId, 301, Frames.Frame.ICRF, Aberration.LT, TimeSpan.FromSeconds(120.0))
            .Select(s => s.ToStateVector()).ToArray();

        // Assert
        Assert.Equal(6, states.Length);
        foreach (var state in states)
        {
            var single = SpiceApi.Instance.ReadEphemeris(state.Epoch, NotoKernel.NotoId, 301, Frames.Frame.ICRF, Aberration.LT);
            Assert.Equal(NotoKernel.NotoId, state.Observer.NaifId);
            Assert.Equal(single.Position, state.Position);
            Assert.Equal(single.Velocity, state.Velocity);
        }
    }

    /// <summary>NEW NORCIA without its SPK: SPICE's missing-data error, an <see cref="InvalidOperationException"/> that names
    /// it, where the read threw <see cref="ArgumentException"/> for the body 398 the caller never gave.</summary>
    [Fact]
    public void ReadEphemeris_FromNewNorciaWithoutItsSpk_IsSpicesMissingData()
    {
        var exception = Assert.Throws<SpiceException>(() =>
            SpiceApi.Instance.ReadEphemeris(NotoKernel.Epoch, NewNorciaId, 399, Frames.Frame.ICRF, Aberration.None));
        Assert.Contains("398990", exception.Message);
        Assert.DoesNotContain("398 has no name", exception.Message);
        var window = new Window(NotoKernel.Epoch, NotoKernel.Epoch.AddSeconds(60.0));
        Assert.Throws<SpiceException>(() =>
            SpiceApi.Instance.ReadEphemeris(window, NewNorciaId, 399, Frames.Frame.ICRF, Aberration.None, TimeSpan.FromSeconds(60.0)));
    }

    /// <summary>
    /// NOTO as observer against CSPICE's <c>spkezr_c</c> with "NOTO" as observer, the nine corrections, the Moon in J2000 and
    /// in ITRF93: the same read.
    /// </summary>
    [Fact]
    [Trait("Category", "Validation")]
    public void ReadEphemeris_FromNoto_IsSpkezrs()
    {
        double worstPosition = 0.0, worstVelocity = 0.0;
        foreach (var frame in new[] { Frames.Frame.ICRF, new Frames.Frame("ITRF93") })
        {
            foreach (var flag in Flags)
            {
                foreach (var epoch in Epochs)
                {
                    var read = SpiceApi.Instance.ReadEphemeris(epoch, NotoKernel.NotoId, 301, frame, flag);
                    var expected = CspiceDirect.Spkezr("MOON", epoch.TimeSpanFromJ2000().TotalSeconds, frame == Frames.Frame.ICRF ? "J2000" : "ITRF93",
                        flag.GetDescription(), "NOTO");
                    worstPosition = System.Math.Max(worstPosition, (read.Position - new Vector3(expected[0], expected[1], expected[2]) * 1000.0).Magnitude());
                    worstVelocity = System.Math.Max(worstVelocity, (read.Velocity - new Vector3(expected[3], expected[4], expected[5]) * 1000.0).Magnitude());
                }
            }
        }

        _output.WriteLine($"MEASURE #750 NOTO observer against spkezr_c: position {worstPosition:E3} m, velocity {worstVelocity:E3} m/s");
        Assert.Equal(0.0, worstPosition);
        Assert.Equal(0.0, worstVelocity);
    }

    /// <summary>
    /// A frame centred on NOTO, a TK frame of ITRF93 the test loads, on the reference-body path: the Moon from a site built
    /// from coordinates in it is the ICRF read rotated by ITRF93 at t ∓ lt_c, lt_c the light time of NOTO from the site
    /// (|p|/c and its rate p̂·ṗ/c, the identity of <c>spkltc</c>, from the read of NOTO from the site), the derivative of the
    /// rotation scaled by 1 ∓ dlt_c/dt, as <c>spkezr_c</c> evaluates it (#593). Before the fix the frame centre was built
    /// as a site of 398 and every corrected read threw <see cref="ArgumentException"/>.
    /// </summary>
    [Fact]
    public void FrameCentredOnNoto_RotatesAtTheEpochOfNoto()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        var site = new Site(750, "G750", earth, new Planetodetic(-117.0 * IO.Astrodynamics.Constants.Deg2Rad, 34.0 * IO.Astrodynamics.Constants.Deg2Rad, 1000.0));
        var noto = SpiceApi.CreateKernelObject(NotoKernel.NotoId);
        var itrf93 = new Frames.Frame("ITRF93");
        var directory = Directory.CreateTempSubdirectory("noto750tk-");
        var frameKernel = new FileInfo(Path.Combine(directory.FullName, "noto750.tf"));
        File.WriteAllText(frameKernel.FullName, "KPL/FK\n\\begindata\nFRAME_NOTO750_TK = 1750989\nFRAME_1750989_NAME = 'NOTO750_TK'\n" +
                                               "FRAME_1750989_CLASS = 4\nFRAME_1750989_CLASS_ID = 1750989\nFRAME_1750989_CENTER = 398989\n" +
                                               "TKFRAME_1750989_SPEC = 'MATRIX'\nTKFRAME_1750989_RELATIVE = 'ITRF93'\n" +
                                               "TKFRAME_1750989_MATRIX = (1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0)\n\\begintext\n");
        Assert.Empty(KernelShadowing.Find([frameKernel], KernelShadowing.SolarSystem));
        SpiceApi.Instance.LoadKernels(frameKernel);
        try
        {
            var frame = new Frames.Frame("NOTO750_TK");
            Assert.Equal(NotoKernel.NotoId, SpiceApi.NonInertialFrameCenter(frame));
            double worstPosition = 0.0, worstVelocity = 0.0;
            foreach (var flag in new[] { Aberration.LT, Aberration.CN, Aberration.XLT, Aberration.XcnS })
            {
                foreach (var t in Epochs)
                {
                    var read = moon.GetEphemeris(t, site, frame, flag);
                    var icrf = moon.GetEphemeris(t, site, Frames.Frame.ICRF, flag);
                    var lightTimeOnly = flag == Aberration.XcnS ? Aberration.XCN : flag;
                    var center = noto.GetEphemeris(t, site, Frames.Frame.ICRF, lightTimeOnly);
                    double sign = flag is Aberration.LT or Aberration.CN ? -1.0 : 1.0;
                    var expected = LightTimeCorrectionTests.RotatedAtTheCentreEpoch(icrf, center, itrf93, sign);
                    worstPosition = System.Math.Max(worstPosition, (read.Position - expected.Position).Magnitude());
                    worstVelocity = System.Math.Max(worstVelocity, (read.Velocity - expected.Velocity).Magnitude());
                }
            }

            _output.WriteLine($"MEASURE #750 frame centred on NOTO: position {worstPosition:E3} m, velocity {worstVelocity:E3} m/s");
            Assert.True(worstPosition <= FramePositionTolerance, $"{worstPosition:E3} m");
            Assert.True(worstVelocity <= FrameVelocityTolerance, $"{worstVelocity:E3} m/s");
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(frameKernel);
            directory.Delete(true);
        }
    }

    /// <summary>
    /// #760: <see cref="CelestialItem.Create"/> of NOTO and NEW NORCIA is the object of the kernels that the reads by
    /// identifiers build as their observer (<see cref="KernelObject"/>), SPICE's built-in name (<c>bodc2n_c</c> without
    /// kernels: 398989 NOTO, 398990 NEW NORCIA, spiceypy 8.4.0, CSPICE N0067), the centre and barycentre of an identifier
    /// above 1000 (#651: 10 and 0) and no orbit. Before the fix it built a <see cref="CelestialBody"/>, which threw
    /// <see cref="InvalidOperationException"/> "Celestial celestialItem frame can't be defined".
    /// </summary>
    [Theory]
    [InlineData(NotoKernel.NotoId, "NOTO")]
    [InlineData(NewNorciaId, "NEW NORCIA")]
    public void Create_OfNotoAndNewNorcia_IsTheObjectOfTheKernels(int naifId, string name)
    {
        // Act
        var item = CelestialItem.Create(naifId);

        // Assert
        Assert.IsType<KernelObject>(item);
        Assert.Equal(naifId, item.NaifId);
        Assert.Equal(name, item.Name);
        Assert.True(item.IsSpiceBacked);
        Assert.Equal(10, item.CenterOfMotionId);
        Assert.Equal(0, item.BarycenterOfMotionId);
        Assert.Null(item.InitialOrbitalParameters);
        if (naifId == NotoKernel.NotoId)
        {
            var observer = SpiceApi.Instance.ReadEphemeris(NotoKernel.Epoch, naifId, 399, Frames.Frame.ICRF, Aberration.None).Observer;
            Assert.IsType(observer.GetType(), item);
        }
    }

    /// <summary>
    /// #760: the object <see cref="CelestialItem.Create"/> builds for NOTO, as observer of the Moon, against CSPICE's
    /// <c>spkezr_c</c> with "NOTO" as observer, the nine corrections, in J2000 and in ITRF93: the same read.
    /// </summary>
    [Fact]
    [Trait("Category", "Validation")]
    public void Create_OfNoto_AsObserver_IsSpkezrs()
    {
        var noto = CelestialItem.Create(NotoKernel.NotoId);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        double worstPosition = 0.0, worstVelocity = 0.0;
        foreach (var frame in new[] { Frames.Frame.ICRF, new Frames.Frame("ITRF93") })
        {
            foreach (var flag in Flags)
            {
                foreach (var epoch in Epochs)
                {
                    var read = moon.GetEphemeris(epoch, noto, frame, flag);
                    var expected = CspiceDirect.Spkezr("MOON", epoch.TimeSpanFromJ2000().TotalSeconds, frame == Frames.Frame.ICRF ? "J2000" : "ITRF93",
                        flag.GetDescription(), "NOTO");
                    worstPosition = System.Math.Max(worstPosition, (read.Position - new Vector3(expected[0], expected[1], expected[2]) * 1000.0).Magnitude());
                    worstVelocity = System.Math.Max(worstVelocity, (read.Velocity - new Vector3(expected[3], expected[4], expected[5]) * 1000.0).Magnitude());
                }
            }
        }

        _output.WriteLine($"MEASURE #760 CelestialItem.Create of NOTO as observer against spkezr_c: position {worstPosition:E3} m, velocity {worstVelocity:E3} m/s");
        Assert.Equal(0.0, worstPosition);
        Assert.Equal(0.0, worstVelocity);
    }

    /// <summary>
    /// #760: the four natural-body constructors of <see cref="CelestialBody"/> refuse NOTO and NEW NORCIA, which are no body
    /// and which the kernels of these tests give no frame, with the rule of #680 for an identifier that is not a body's: an
    /// <see cref="ArgumentException"/> naming <c>naifId</c>, its message pointing to <see cref="CelestialItem.Create"/>. A
    /// site of a named body (DSS-13) still builds, the control. Before the fix they threw
    /// <see cref="InvalidOperationException"/> "frame can't be defined, please check if you have loaded associated kernels".
    /// </summary>
    [Theory]
    [InlineData(NotoKernel.NotoId)]
    [InlineData(NewNorciaId)]
    public void CelestialBody_OfNotoAndNewNorcia_IsAnArgumentError(int naifId)
    {
        var naifObject = naifId == NotoKernel.NotoId ? GroundStations.Noto : GroundStations.Norcia;
        Action[] constructions =
        [
            () => _ = new CelestialBody(naifId),
            () => _ = new CelestialBody(naifId, Frames.Frame.ICRF, TimeSystem.Time.J2000Tdb),
            () => _ = new CelestialBody(naifObject),
            () => _ = new CelestialBody(naifObject, Frames.Frame.ICRF, TimeSystem.Time.J2000Tdb)
        ];
        foreach (var construction in constructions)
        {
            var exception = Assert.Throws<ArgumentException>(construction);
            Assert.Equal("naifId", exception.ParamName);
            Assert.Contains(naifId.ToString(), exception.Message);
            Assert.Contains($"CelestialItem.Create({naifId})", exception.Message);
            Assert.DoesNotContain("frame can't be defined", exception.Message);
        }

        var dss13 = new CelestialBody(399013);
        Assert.Equal(399, dss13.CenterOfMotionId);
    }

    /// <summary>
    /// #760: the refusal follows the information the data provider reads: a frame kernel that associates a frame with NOTO
    /// (<c>OBJECT_398989_FRAME</c>, as <c>earth_topo_201023.tf</c> associates <c>DSS-13_TOPO</c> with 399013) gives it the
    /// frame <c>cnmfrm_c</c> finds, and <c>new CelestialBody(398989)</c> builds a body of that frame, as on 3db5830. The
    /// kernel, a TK frame of ITRF93 centred on NOTO, defines nothing of <c>Data/SolarSystem</c> (<see cref="KernelShadowing"/>)
    /// and is unloaded in <c>finally</c>; once it is, the constructor refuses NOTO again.
    /// </summary>
    [Fact]
    public void CelestialBody_OfNotoWithAFrameOfTheKernels_IsABody()
    {
        var directory = Directory.CreateTempSubdirectory("noto760tk-");
        var frameKernel = new FileInfo(Path.Combine(directory.FullName, "noto760.tf"));
        File.WriteAllText(frameKernel.FullName, "KPL/FK\n\\begindata\nFRAME_NOTO760_TOPO = 1760989\nFRAME_1760989_NAME = 'NOTO760_TOPO'\n" +
                                               "FRAME_1760989_CLASS = 4\nFRAME_1760989_CLASS_ID = 1760989\nFRAME_1760989_CENTER = 398989\n" +
                                               "TKFRAME_1760989_SPEC = 'MATRIX'\nTKFRAME_1760989_RELATIVE = 'ITRF93'\n" +
                                               "TKFRAME_1760989_MATRIX = (1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0)\n" +
                                               "OBJECT_398989_FRAME = 'NOTO760_TOPO'\n\\begintext\n");
        Assert.Empty(KernelShadowing.Find([frameKernel], KernelShadowing.SolarSystem));
        SpiceApi.Instance.LoadKernels(frameKernel);
        try
        {
            // Act
            var noto = new CelestialBody(NotoKernel.NotoId);

            // Assert
            Assert.Equal(NotoKernel.NotoId, noto.NaifId);
            Assert.Equal("NOTO", noto.Name);
            Assert.Equal("NOTO760_TOPO", noto.Frame.Name);
            // CelestialItem.Create follows the constructor: the body of that frame, as before #760
            var created = Assert.IsType<CelestialBody>(CelestialItem.Create(NotoKernel.NotoId));
            Assert.Equal("NOTO760_TOPO", created.Frame.Name);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(frameKernel);
            directory.Delete(true);
        }

        Assert.Equal("naifId", Assert.Throws<ArgumentException>(() => new CelestialBody(NotoKernel.NotoId)).ParamName);
        Assert.IsNotType<CelestialBody>(CelestialItem.Create(NotoKernel.NotoId));
    }

    /// <summary>
    /// #760: an identifier of the form of a site whose body SPICE does not name and that SPICE does not name either (101001,
    /// the form of a site of 101) keeps the data provider's own <see cref="ArgumentException"/> ("has no name in SPICE",
    /// #672), from <c>new CelestialBody</c> and from <see cref="CelestialItem.Create"/>, which builds it as an object of
    /// the kernels since #760: the provider is read first.
    /// </summary>
    [Fact]
    public void UnnamedIdentifierOfTheFormOfASite_KeepsTheMessageOfTheProvider()
    {
        const int naifId = 101001;
        var fromProvider = Assert.Throws<ArgumentException>(() => Configuration.Instance.DataProvider.GetCelestialBodyInfo(naifId));

        var fromConstructor = Assert.Throws<ArgumentException>(() => new CelestialBody(naifId));
        var fromCreate = Assert.Throws<ArgumentException>(() => CelestialItem.Create(naifId));

        Assert.Equal("naifId", fromProvider.ParamName);
        Assert.Equal(fromProvider.ParamName, fromConstructor.ParamName);
        Assert.Equal(fromProvider.Message, fromConstructor.Message);
        Assert.Equal(fromProvider.ParamName, fromCreate.ParamName);
        Assert.Equal(fromProvider.Message, fromCreate.Message);
    }
}
