using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using IO.Astrodynamics.Exceptions;
using Xunit;
using Xunit.Abstractions;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using Spacecraft = IO.Astrodynamics.Body.Spacecraft.Spacecraft;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// The kernels a propagated spacecraft gives CSPICE (choice 9 (b) of #515): its clock, its frame, the frames and kernels of
/// its instruments, its SPK and its CK, and the SPKs of its spacecraft and site targets, written by the library before
/// any search (a search adds orientations to the spacecraft's frame, #523), then loaded, and unloaded by the caller in
/// <c>finally</c> or <c>Dispose</c> (#944). The SPK and the CK of a propagated spacecraft or target cover its solution at
/// the step given (#955, C10: before 12.0.0, at the output step of its propagation).
/// </summary>
internal static class FieldOfViewKernels
{
    /// <summary>Writes and loads the kernels of <paramref name="spacecraft"/> and of its targets in <paramref name="directory"/>.</summary>
    /// <returns>The kernels loaded, in the order of their loads, for <see cref="Unload"/>; on an exception, those loaded so far
    /// are unloaded before it propagates.</returns>
    internal static IReadOnlyList<FileInfo> WriteAndLoad(string directory, Spacecraft spacecraft, IEnumerable<Spacecraft> spacecraftTargets, IEnumerable<Site> siteTargets,
        Window siteWindow, TimeSpan kernelStep, Action<FileInfo> writeEphemeris = null, IEnumerable<StateOrientation> orientations = null)
    {
        // Relative paths, as the kernels of the other tests: the native writers take a bounded file name
        Directory.CreateDirectory(directory);
        FileInfo File(string name)
        {
            var file = new FileInfo(Path.Combine(directory, name));
            // Deleted by path: a FileInfo keeps the state it first read, and LoadKernels skips a kernel whose FileInfo read
            // it as missing
            System.IO.File.Delete(file.FullName);
            return new FileInfo(file.FullName);
        }

        var loaded = new List<FileInfo>();
        void Load(FileInfo file)
        {
            SpiceApi.Instance.LoadKernels(file);
            loaded.Add(file);
        }

        try
        {
            string stem = spacecraft.Name.ToLowerInvariant();
            var clock = File(stem + ".tsc");
            spacecraft.Clock.Write(clock);
            var frame = File(stem + ".tf");
            spacecraft.Frame.Write(frame);
            var texts = new List<FileInfo> { clock, frame };
            foreach (var instrument in spacecraft.Instruments)
            {
                var instrumentFrame = File($"{stem}_{instrument.Name.ToLowerInvariant()}.tf");
                instrument.WriteFrame(instrumentFrame);
                var kernel = File($"{stem}_{instrument.Name.ToLowerInvariant()}.ti");
                instrument.WriteKernel(kernel);
                texts.Add(instrumentFrame);
                texts.Add(kernel);
            }

            foreach (var file in texts)
            {
                Load(file);
            }

            var spk = File(stem + ".bsp");
            (writeEphemeris ?? (file => spacecraft.WriteEphemeris(file, KernelWindow(spacecraft), kernelStep)))(spk);
            Load(spk);
            var ck = File(stem + ".bc");
            if (orientations != null)
            {
                SpiceApi.Instance.WriteOrientation(ck, spacecraft.NaifId, orientations.ToArray());
            }
            else
            {
                spacecraft.WriteOrientation(ck, KernelWindow(spacecraft), kernelStep);
            }

            Load(ck);
            foreach (var target in spacecraftTargets)
            {
                var targetSpk = File(target.Name.ToLowerInvariant() + ".bsp");
                target.WriteEphemeris(targetSpk, KernelWindow(target), kernelStep);
                Load(targetSpk);
            }

            foreach (var site in siteTargets)
            {
                var siteSpk = File(site.Name.ToLowerInvariant() + ".bsp");
                site.WriteEphemeris(siteWindow, siteSpk);
                Load(siteSpk);
            }
        }
        catch
        {
            Unload(loaded);
            throw;
        }

        return loaded;
    }

    /// <summary>
    /// The window of the kernels of a propagated spacecraft: its solution, in the scale of the time argument of its
    /// propagation (TT about the Earth, TDB otherwise), so that the grid of its kernels is that of the former output
    /// states, uniform in that argument (#501).
    /// </summary>
    internal static Window KernelWindow(Spacecraft spacecraft)
    {
        var coverage = spacecraft.TrajectoryCoverage!.Value;
        return spacecraft.LastPropagation?.TimeArgument == IO.Astrodynamics.Propagator.PropagationTimeArgument.Tt
            ? new Window(coverage.StartDate.ToTT(), coverage.EndDate.ToTT())
            : coverage;
    }

    /// <summary>Unloads <paramref name="kernels"/>, the last loaded first.</summary>
    internal static void Unload(IReadOnlyList<FileInfo> kernels)
    {
        for (int i = kernels.Count - 1; i >= 0; i--)
        {
            SpiceApi.Instance.UnloadKernels(kernels[i]);
        }
    }

    /// <summary>The largest difference between the edges of two lists of windows, in seconds; they must pair, both in TDB.</summary>
    internal static double WorstEdge(IReadOnlyList<Window> actual, IReadOnlyList<Window> expected)
    {
        Assert.Equal(expected.Count, actual.Count);
        double worst = 0.0;
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.Equal(TimeScale.TDB, actual[i].StartDate.Scale);
            Assert.Equal(TimeScale.TDB, actual[i].EndDate.Scale);
            worst = System.Math.Max(worst, System.Math.Abs((actual[i].StartDate - expected[i].StartDate).TotalSeconds));
            worst = System.Math.Max(worst, System.Math.Abs((actual[i].EndDate - expected[i].EndDate).TotalSeconds));
        }

        return worst;
    }

    internal static string Format(IEnumerable<Window> windows) =>
        string.Join(" ", windows.Select(x => $"[{x.StartDate.TimeSpanFromJ2000().TotalSeconds:F7}, {x.EndDate.TimeSpanFromJ2000().TotalSeconds:F7}]"));
}

/// <summary>
/// The trajectory of <c>InstrumentTests.FindWindowInFieldOfView</c> (a 6 800 km circular equatorial LEO from
/// 676555199.9846829 TDB, 6 448 s, ICRF, constant attitude), propagated once for the class with
/// the 22 instruments of the design of #515 (§10), two crossed by the Lagrange point L1 and two by a star, and a spacecraft
/// target on a 7 000 km orbit, their kernels written by the library and loaded, and the same trajectories as kernel-backed
/// spacecraft read from those kernels. The star, at 1 pc without proper motion, has its SPK too (Star.WriteEphemeris), over
/// the light time before and after the window: gftfov reads it at its light-time corrected epoch, where it has not moved,
/// so that its windows with LT, CN and their "+S" and transmission forms are those of the direction the library reads,
/// with stelab's stellar aberration (choice 13).
/// </summary>
public sealed class PropagatedFieldOfViewCase : IDisposable
{
    internal const int ObserverId = -5151;
    internal const int TargetId = -5152;
    private const string KernelDirectory = "Data/User/FieldOfViewSearch515";

    public PropagatedFieldOfViewCase()
    {
        TestKernels.EnsureSolarSystem();
        Start = TimeSystem.Time.CreateUtc(676555130.80).ToTdb();
        End = Start.AddSeconds(6448.0);
        // The light time of a spacecraft target reads it before the search window: one second inside the propagation
        SearchWindow = new Window(Start.AddSeconds(1.0), End.AddSeconds(-1.0));
        Earth = new CelestialBody(399, Frames.Frame.ICRF, new TimeSystem.Time(2000, 1, 1, 12, 0, 0, TimeScale.TDB), gravitationalParameter: TestHelpers.EarthKernelGm);
        Moon = new CelestialBody(301, Frames.Frame.ICRF, new TimeSystem.Time(2000, 1, 1, 12, 0, 0, TimeScale.TDB));
        Sun = new CelestialBody(10);
        Dss13 = new Site(13, "DSS-13", Earth);
        // A site given by its coordinates (the managed path; its SPK written by Site.WriteEphemeris for gftfov)
        CoordinateSite = new Site(151, "FOVSITE151", Earth, new Planetodetic(-116.8 * IO.Astrodynamics.Constants.Deg2Rad, 10.0 * IO.Astrodynamics.Constants.Deg2Rad, 0.0));
        Barycenter = new Barycenter(3);
        L1 = new LagrangePoint(LagrangePoints.L1);
        Star = new Star(515002, "FOVSTAR5152", 1.989e30, "G2V", 5.0, 1.0, Equatorial.FromRightAscensionDeclination(0.3, 1.2, Start), 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, Start);
        // A light time of 1.03e8 s
        Star.Propagate(new Window(Start.AddSeconds(-1.2e8), End.AddSeconds(1.2e8)), TimeSpan.FromSeconds(1.0e6));

        var scenario = new Scenario("FieldOfView515", new IO.Astrodynamics.Mission.Mission("fov515"), new Window(Start, End));
        scenario.AddCelestialItem(Moon);
        scenario.AddCelestialItem(Earth);
        scenario.AddCelestialItem(Sun);
        var orbit = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), Earth, Start, Frames.Frame.ICRF);
        Propagated = new Spacecraft(ObserverId, "FOV5151", 1000.0, orbit, 3000.0, new Clock("FOV5151_CLK", 65536));
        AddInstruments(Propagated);
        scenario.AddSpacecraft(Propagated);
        var targetOrbit = new StateVector(new Vector3(7000000.0 * System.Math.Cos(-0.6), 7000000.0 * System.Math.Sin(-0.6), 0.0),
            new Vector3(7546.0 * System.Math.Sin(0.6), 7546.0 * System.Math.Cos(-0.6), 0.0), Earth, Start, Frames.Frame.ICRF);
        PropagatedTarget = new Spacecraft(TargetId, "FOV5152", 1000.0, targetOrbit, 3000.0, new Clock("FOV5152_CLK", 65536));
        scenario.AddSpacecraft(PropagatedTarget);
        // Far below what the searches are compared to: the kernels, read between their nodes, follow the solution
        scenario.Simulate(new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-13, RelativeTolerance = 1e-13 } });

        // Loaded for the tests of the class, unloaded by Dispose (#944), and here if the star's SPK fails, which xUnit
        // does not follow with Dispose
        var loaded = new List<FileInfo>(FieldOfViewKernels.WriteAndLoad(KernelDirectory, Propagated, [PropagatedTarget], [CoordinateSite],
            new Window(Start.AddSeconds(-600.0), End.AddSeconds(600.0)), TimeSpan.FromSeconds(1.0)));
        try
        {
            var starSpk = new FileInfo(Path.Combine(KernelDirectory, "fovstar515.bsp"));
            File.Delete(starSpk.FullName);
            Star.WriteEphemeris(new FileInfo(starSpk.FullName));
            var star = new FileInfo(starSpk.FullName);
            SpiceApi.Instance.LoadKernels(star);
            loaded.Add(star);
        }
        catch
        {
            FieldOfViewKernels.Unload(loaded);
            throw;
        }

        _loaded = loaded;
        Kernel = new Spacecraft(ObserverId, "FOV5151", Start, 1000.0, 3000.0, new Clock("FOV5151_CLK", 65536));
        AddInstruments(Kernel);
        KernelTarget = new Spacecraft(TargetId, "FOV5152", Start, 1000.0, 3000.0, new Clock("FOV5152_CLK", 65536));
    }

    private readonly IReadOnlyList<FileInfo> _loaded;

    /// <summary>Unloads the kernels the case loaded, once the tests of the class have run.</summary>
    public void Dispose()
    {
        FieldOfViewKernels.Unload(_loaded);
    }

    internal TimeSystem.Time Start { get; }
    internal TimeSystem.Time End { get; }
    internal Window SearchWindow { get; }
    internal CelestialBody Earth { get; }
    internal CelestialBody Moon { get; }
    internal CelestialBody Sun { get; }
    internal Site Dss13 { get; }
    internal Site CoordinateSite { get; }
    internal Barycenter Barycenter { get; }
    internal LagrangePoint L1 { get; }
    internal Star Star { get; }
    internal Spacecraft Propagated { get; }
    internal Spacecraft PropagatedTarget { get; }
    internal Spacecraft Kernel { get; }
    internal Spacecraft KernelTarget { get; }

    private static Vector3 N(double x, double y, double z) => new Vector3(x, y, z).Normalize();

    /// <summary>
    /// The 22 instruments of the design of #515 (§10), and those of L1 and of the star, numbered n as the spacecraft
    /// identifier times 1000 minus n.
    /// </summary>
    internal static void AddInstruments(Spacecraft spacecraft)
    {
        var m3 = N(0.28117852, 0.87853543, 0.386153); // the apparent Moon at S + 3000 s (LT)
        var s3 = N(0.18922624, 0.90092672, 0.39054383); // the apparent Sun at S + 3000 s (LT)
        var sS = N(0.18971202, 0.90083906, 0.39051035);
        var sE = N(0.18851398, 0.90104487, 0.3906157);
        var e = sE - sS;
        e = (e - s3 * e.Dot(s3)).Normalize(); // the drift of the Sun
        var sEdge = (s3 + e * 0.0048).Normalize(); // the Sun's limb reaches the field near S + 3000 s
        double ten = 10.0 * IO.Astrodynamics.Constants.Deg2Rad;
        var g = new Vector3(System.Math.Sin(ten), 0.0, System.Math.Cos(ten));
        var gRef = new Vector3(System.Math.Cos(ten), 0.0, -System.Math.Sin(ten));
        var y = new Vector3(0.0, IO.Astrodynamics.Constants.HalfPi, 0.0);
        var zero = Vector3.Zero;
        var mX = new Vector3(-1.0, 0.0, 0.0);
        var turned = new Vector3(0.0, System.Math.Cos(System.Math.PI / 6.0), System.Math.Sin(System.Math.PI / 6.0));
        int Id(int n) => spacecraft.NaifId * 1000 - n;
        // The Earth, the boresight along -X of ICRF, as InstrumentTests.FindWindowInFieldOfView
        spacecraft.AddCircularInstrument("CAMERA789", 0.75, Vector3.VectorZ, Vector3.VectorY, y, naifId: Id(789), model: "fov515");
        spacecraft.AddEllipticalInstrument("ELL790", 0.75, 0.3, Vector3.VectorZ, Vector3.VectorY, y, naifId: Id(790), model: "fov515");
        spacecraft.AddRectangularInstrument("REC791", 0.75, 0.3, Vector3.VectorZ, Vector3.VectorY, y, naifId: Id(791), model: "fov515");
        spacecraft.AddEllipticalInstrument("ELL793", 0.3, 0.75, Vector3.VectorZ, Vector3.VectorY, y, naifId: Id(793), model: "fov515");
        spacecraft.AddRectangularInstrument("REC794", 0.3, 0.75, Vector3.VectorZ, Vector3.VectorY, y, naifId: Id(794), model: "fov515");
        spacecraft.AddCircularInstrument("CIR795", 0.75, N(-System.Math.Cos(0.4), 0.0, System.Math.Sin(0.4)), Vector3.VectorZ, zero, naifId: Id(795), model: "fov515");
        spacecraft.AddRectangularInstrument("REC796", 0.75, 0.3, mX, turned, zero, naifId: Id(796), model: "fov515");
        spacecraft.AddEllipticalInstrument("ELL797", 0.75, 0.3, mX, new Vector3(0.5, 1.0, 0.2), zero, naifId: Id(797), model: "fov515");
        spacecraft.AddCircularInstrument("CIR798", 0.05, mX, Vector3.VectorY, zero, naifId: Id(798), model: "fov515");
        spacecraft.AddEllipticalInstrument("ELL799", 0.05, 0.02, mX, Vector3.VectorY, zero, naifId: Id(799), model: "fov515");
        spacecraft.AddRectangularInstrument("REC800", 0.05, 0.02, mX, turned, zero, naifId: Id(800), model: "fov515");
        spacecraft.AddCircularInstrument("CIR801", 0.18038, g, gRef, zero, naifId: Id(801), model: "fov515");
        spacecraft.AddRectangularInstrument("REC802", 0.18038, 0.1, g, gRef, zero, naifId: Id(802), model: "fov515");
        // The Moon, the boresight on its apparent direction at S + 3000 s
        spacecraft.AddCircularInstrument("CIR810", 0.008, m3, Vector3.VectorZ, zero, naifId: Id(810), model: "fov515");
        spacecraft.AddEllipticalInstrument("ELL811", 0.012, 0.004, m3, Vector3.VectorZ, zero, naifId: Id(811), model: "fov515");
        spacecraft.AddRectangularInstrument("REC812", 0.012, 0.004, m3, new Vector3(0.3, 0.0, 1.0), zero, naifId: Id(812), model: "fov515");
        spacecraft.AddCircularInstrument("CIR813", 0.002, m3, Vector3.VectorZ, zero, naifId: Id(813), model: "fov515");
        spacecraft.AddCircularInstrument("CIR814", 0.05, m3, Vector3.VectorZ, zero, naifId: Id(814), model: "fov515");
        // The Sun
        spacecraft.AddCircularInstrument("CIR820", 0.0002, s3, Vector3.VectorZ, zero, naifId: Id(820), model: "fov515");
        spacecraft.AddCircularInstrument("CIR821", 0.0002, sEdge, Vector3.VectorZ, zero, naifId: Id(821), model: "fov515");
        spacecraft.AddEllipticalInstrument("ELL822", 0.0003, 0.0001, sEdge, e, zero, naifId: Id(822), model: "fov515");
        spacecraft.AddRectangularInstrument("REC823", 0.0003, 0.0001, sEdge, e + Vector3.VectorZ * 0.5, zero, naifId: Id(823), model: "fov515");
        // L1, the boresight on its apparent direction at S + 3000 s (LT, spkpos): the parallax of the orbit moves it by up
        // to 8.4e-3 rad, in and out of the fields
        var l1 = N(0.19333405, 0.900347, 0.38986822);
        spacecraft.AddCircularInstrument("CIR824", 0.004, l1, Vector3.VectorZ, zero, naifId: Id(824), model: "fov515");
        spacecraft.AddRectangularInstrument("REC825", 0.004, 0.002, l1, Vector3.VectorZ, zero, naifId: Id(825), model: "fov515");
        // The star: the stellar aberration of the orbital velocity moves its apparent direction by about 2.5e-5 rad about
        // its mean (stelab, spiceypy, over the window); a circle 2.5e-5 rad from the mean "S" direction, and a rectangle
        // 2e-5 rad from the mean "XS" direction (stlabx), each crossed twice; the geometric direction stays outside both
        spacecraft.AddCircularInstrument("CIR830", 2.5e-5, N(0.3462671531, 0.1070470016, 0.9320085827), Vector3.VectorZ, zero, naifId: Id(830), model: "fov515");
        spacecraft.AddRectangularInstrument("REC831", 2.5e-5, 1.5e-5, N(0.3460816294, 0.107124567, 0.9320685774), Vector3.VectorZ, zero, naifId: Id(831), model: "fov515");
    }

    internal Instrument PropagatedInstrument(int number) => Propagated.Instruments.First(x => x.NaifId == ObserverId * 1000 - number);

    internal Instrument KernelInstrument(int number) => Kernel.Instruments.First(x => x.NaifId == ObserverId * 1000 - number);

    /// <summary>
    /// A target by its NAIF identifier in the case keys: 399, 301, 10, 399013, 399151, 3, 391, the star or -5152; the
    /// spacecraft propagated or kernel-backed.
    /// </summary>
    internal ILocalizable Target(string name, bool kernel) => name switch
    {
        "399" => Earth,
        "301" => Moon,
        "10" => Sun,
        "399013" => Dss13,
        "399151" => CoordinateSite,
        "3" => Barycenter,
        "391" => L1,
        "-5152" => kernel ? KernelTarget : PropagatedTarget,
        _ when name == Star.NaifId.ToString() => Star,
        _ => throw new ArgumentException(name)
    };

    internal static Frames.Frame TargetFrame(string name) => name switch
    {
        "399" => new Frames.Frame("ITRF93"),
        "301" => new Frames.Frame("MOON_ME"),
        "10" => new Frames.Frame("IAU_SUN"),
        _ => Frames.Frame.ICRF
    };

    /// <summary>gftfov in the test process at its default tolerance, 1e-6 s, on the kernels written by the library.</summary>
    internal Window[] Gftfov(int number, string target, ShapeType shape, Aberration aberration, TimeSpan step, Window? window = null)
    {
        var frame = shape == ShapeType.Point ? Frames.Frame.ICRF : TargetFrame(target);
        int targetId = Target(target, true).NaifId;
        return SpiceApi.Instance.FindWindowsInFieldOfViewConstraint(window ?? SearchWindow, ObserverId, ObserverId * 1000 - number, targetId, frame, shape, aberration, step)
            .ToArray();
    }
}

/// <summary>
/// The field-of-view search of a propagated spacecraft (#515) against CSPICE's <c>gftfov</c> run in the test process on the
/// kernels the library writes from the same propagation (choice 9 (b)): the public managed path of the propagated
/// spacecraft, the internal managed search of the same trajectory as a kernel-backed spacecraft, and the public SPICE path
/// of that one; every field of the design's grid as a point and as an ellipsoid, the Earth, the Moon, the Sun, DSS-13, a
/// site given by its coordinates, a spacecraft target, the Earth-Moon barycenter, L1 and a star; the grazing and slow edges, the events shorter than the step,
/// the edges of the search window, the time frame of the windows, the argument errors of both paths, the regressions of
/// #518 to #521, and concurrent searches.
/// </summary>
/// <remarks>
/// <c>gftfov</c> converges to 1e-6 s, as the managed search: its bisection is in the limits, as <c>GfocltThreshold</c>
/// in the occultation tests (#495). The managed search is at a step of 60 s; <c>gftfov</c> at 60 s, or 1 s for the fields
/// whose events are shorter than 60 s (801 and 802), as it requires.
/// </remarks>
public class FieldOfViewSearchTests : IClassFixture<PropagatedFieldOfViewCase>
{
    // Twice the worst over Linux, Windows and macOS arm64 (CI run 41365060160, 2026-11-02), rounded up at the second
    // significant digit (#515, choice 9 (b)): gftfov at 1e-6 s in the process against the managed search at 1 µs, off the
    // grazing and slow edges: 1.3e-6 / 1.3e-6 / 1.3e-6 s, propagated, kernel-backed and between the two public paths alike
    // (789 ELLIPSOID XCN+S), every row the same on the three. Rows on Linux (the Validation grid included) / on Windows
    // and macOS: 231 / 45 for PropagatedLimit and 226 / 40 for KernelLimit, which also bound the grazing rows that use
    // them (801 POINT NONE, 801 ELLIPSOID NONE and LT+S, 802 ELLIPSOID NONE, 802 POINT LT; worst 4e-7 s), and 221 / 35
    // for PublicPathsLimit; the times are ticks, 100 ns
    private const double PropagatedLimit = 2.6e-6;
    private const double KernelLimit = 2.6e-6;
    private const double PublicPathsLimit = 2.6e-6;

    // A kernel-backed observer with a propagated spacecraft target, its 9 rows: twice the worst over Linux, Windows and
    // macOS arm64 (CI run 41365060160, 2026-11-02): 5e-7 / 5e-7 / 5e-7 s
    private const double KernelObserverLimit = 1.0e-6;

    // The grazing fields 801 and 802 and the slow edges of 811 POINT LT+S (choice 10): the slope of their margin is
    // 1.2e-6 rad/s (801), 3.1e-5 rad/s (802's gaps) and 3.7e-6 rad/s (811), where the 0.5 to 4 mm by which the apparent
    // Earth of the library and that of gftfov round their light-time corrected epochs to a double ET (half its 119 ns ulp,
    // the Earth's barycentric motion) move the edge by 1e-6 to 1e-3 s; traced in the log of #515, the library's geometry on
    // gftfov's positions within 2.5e-6 s of gftfov's edges, its axes equal to SPICE's. Each row has its own limits, twice
    // its worst edge over Linux, Windows and macOS arm64, propagated and kernel-backed (CI run 41365060160, 2026-11-02,
    // the same edges on the three)

    private static readonly TimeSpan Step = TimeSpan.FromSeconds(60.0);
    private static readonly TimeSpan ShortStep = TimeSpan.FromSeconds(1.0);

    private readonly PropagatedFieldOfViewCase _case;
    private readonly ITestOutputHelper _output;

    // The kernels are loaded once, by the fixture: the reload of the solar system kernels by each row would take most of its time
    public FieldOfViewSearchTests(PropagatedFieldOfViewCase fieldOfViewCase, ITestOutputHelper output)
    {
        _case = fieldOfViewCase;
        _output = output;
    }

    private static readonly int[] EarthFields = [789, 790, 791, 793, 794, 795, 796, 797, 798, 799, 800];
    private static readonly int[] MoonFields = [810, 811, 812, 813, 814];
    private static readonly int[] SunFields = [820, 821, 822, 823];
    private static readonly string[] Three = ["NONE", "LT", "LT+S"];

    /// <summary>The design's grid (§10 of #515), the grazing and slow cases apart: "&lt;n&gt; &lt;target&gt; &lt;POINT|ELLIPSOID&gt; &lt;abcorr&gt;".</summary>
    private static IEnumerable<string> Grid()
    {
        foreach (var (fields, target) in new[] { (EarthFields, "399"), (MoonFields, "301"), (SunFields, "10") })
        {
            foreach (int n in fields)
            {
                foreach (var shape in new[] { "POINT", "ELLIPSOID" })
                {
                    foreach (var aberration in Three)
                    {
                        if (!(n == 811 && shape == "POINT" && aberration == "LT+S"))
                        {
                            yield return $"{n} {target} {shape} {aberration}";
                        }
                    }
                }
            }
        }

        foreach (var (n, target) in new[] { (789, "399"), (821, "10") })
        {
            foreach (var shape in new[] { "POINT", "ELLIPSOID" })
            {
                foreach (var aberration in new[] { "CN", "CN+S", "XLT", "XLT+S", "XCN", "XCN+S" })
                {
                    yield return $"{n} {target} {shape} {aberration}";
                }
            }
        }

        foreach (int n in new[] { 789, 790, 791, 795, 796, 797 })
        {
            foreach (var target in new[] { "399013", "399151", "-5152" })
            {
                foreach (var aberration in Three)
                {
                    yield return $"{n} {target} POINT {aberration}";
                }
            }
        }

        // The Earth-Moon barycenter, in the fields it crosses
        foreach (int n in new[] { 789, 795, 796 })
        {
            foreach (var aberration in Three)
            {
                yield return $"{n} 3 POINT {aberration}";
            }
        }

        foreach (int n in new[] { 824, 825 })
        {
            foreach (var aberration in Three)
            {
                yield return $"{n} 391 POINT {aberration}";
            }
        }

        // The star: "+S" moves it across the fields, the geometric direction stays outside (gftfov on its SPK, choice 13)
        foreach (var aberration in new[] { "NONE", "LT", "LT+S", "CN+S", "XLT+S" })
        {
            yield return $"830 {StarKey} POINT {aberration}";
        }

        foreach (var aberration in new[] { "NONE", "LT+S", "XLT+S", "XCN+S" })
        {
            yield return $"831 {StarKey} POINT {aberration}";
        }
    }

    // The NAIF identifier of the fixture's star
    private const string StarKey = "1000515002";

    // The uncategorized rows: every field shape against both target shapes, each kind of target, each aberration, and the
    // worst row of each limit (Linux, 2026-11-01)
    private static readonly string[] WorstCases =
    [
        "789 399 POINT LT", "789 399 ELLIPSOID LT", "790 399 ELLIPSOID LT", "791 399 POINT LT+S", "791 399 ELLIPSOID NONE",
        "796 399 ELLIPSOID LT", "797 399 POINT LT", "797 399 ELLIPSOID LT+S", "798 399 ELLIPSOID LT", "800 399 POINT LT",
        "811 301 ELLIPSOID LT+S", "812 301 POINT LT", "813 301 ELLIPSOID LT", "814 301 POINT NONE", "821 10 ELLIPSOID LT+S",
        "822 10 POINT LT", "823 10 ELLIPSOID LT", "789 399 ELLIPSOID CN", "789 399 POINT CN+S", "821 10 POINT XLT",
        "789 399 ELLIPSOID XLT+S", "821 10 ELLIPSOID XCN", "789 399 POINT XCN+S", "789 399 ELLIPSOID XCN+S", "813 301 POINT LT+S",
        "797 399 ELLIPSOID LT", "789 399013 POINT LT", "797 399151 POINT LT+S",
        "796 -5152 POINT LT", "789 3 POINT LT", "824 391 POINT LT+S", "825 391 POINT LT", "830 " + StarKey + " POINT LT+S",
        "831 " + StarKey + " POINT XLT+S", "830 " + StarKey + " POINT NONE"
    ];

    public static IEnumerable<object[]> WorstRows() => WorstCases.Select(x => new object[] { x });

    public static IEnumerable<object[]> OtherRows() => Grid().Except(WorstCases).Select(x => new object[] { x }).ToArray();

    private static (int number, string target, ShapeType shape, Aberration aberration) Parse(string key)
    {
        var parts = key.Split(' ');
        return (int.Parse(parts[0]), parts[1], parts[2] == "POINT" ? ShapeType.Point : ShapeType.Ellipsoid, FieldOfViewReferenceTests.ParseAberration(parts[3]));
    }

    private (double managed, double kernel, double paths, int count) Compare(string key, TimeSpan spiceStep)
    {
        var (number, target, shape, aberration) = Parse(key);
        var frame = PropagatedFieldOfViewCase.TargetFrame(target);
        var expected = _case.Gftfov(number, target, shape, aberration, spiceStep);

        // The public path of the propagated spacecraft: the managed search
        var instrument = _case.PropagatedInstrument(number);
        var managed = instrument.FindFieldOfViewWindows(_case.SearchWindow, _case.Target(target, false), new FieldOfViewSearchOptions { Step = Step, Aberration = aberration, TargetShape = shape, TargetFrame = frame }).ToArray();

        // The same trajectory read from its kernels: the managed search, and the public path (SPICE for a kernel target)
        var kernelInstrument = _case.KernelInstrument(number);
        var kernelTarget = _case.Target(target, true);
        var kernel = FieldOfViewSearch.Managed(kernelInstrument, _case.SearchWindow, kernelTarget, shape, frame, aberration, Step);
        var kernelPublic = kernelInstrument.FindFieldOfViewWindows(_case.SearchWindow, kernelTarget, new FieldOfViewSearchOptions { Step = spiceStep, Aberration = aberration, TargetShape = shape, TargetFrame = frame }).ToArray();

        double worstManaged = FieldOfViewKernels.WorstEdge(managed, expected);
        double worstKernel = FieldOfViewKernels.WorstEdge(kernel, expected);
        double worstPaths = FieldOfViewKernels.WorstEdge(managed, kernelPublic);
        _output.WriteLine($"MEASURE #515 propagated {key}, {expected.Length} windows: |managed propagated - gftfov (1e-6 s, step {spiceStep.TotalSeconds} s)| {worstManaged:E2} s, " +
                          $"|managed kernel-backed - gftfov| {worstKernel:E2} s, |public managed (propagated) - public SPICE path (kernel-backed)| {worstPaths:E2} s");
        _output.WriteLine($"  gftfov {FieldOfViewKernels.Format(expected)}; managed {FieldOfViewKernels.Format(managed)}; kernel-backed managed {FieldOfViewKernels.Format(kernel)}");
        return (worstManaged, worstKernel, worstPaths, expected.Length);
    }

    /// <summary>The comparison of a row, its edges within the limits; returns the number of windows of gftfov.</summary>
    private int AssertWithin(string key, double propagatedLimit, double kernelLimit, double pathsLimit, TimeSpan spiceStep)
    {
        var (managed, kernel, paths, count) = Compare(key, spiceStep);
        Assert.True(managed < propagatedLimit, $"propagated {managed:E2} s");
        Assert.True(kernel < kernelLimit, $"kernel-backed {kernel:E2} s");
        Assert.True(paths < pathsLimit, $"public paths {paths:E2} s");
        return count;
    }

    [Theory]
    [MemberData(nameof(WorstRows))]
    public void Propagated_MatchesGftfov(string key)
    {
        AssertWithin(key, PropagatedLimit, KernelLimit, PublicPathsLimit, Step);
    }

    [Theory]
    [Trait("Category", "Validation")]
    [MemberData(nameof(OtherRows))]
    public void Propagated_MatchesGftfov_Grid(string key)
    {
        AssertWithin(key, PropagatedLimit, KernelLimit, PublicPathsLimit, Step);
    }

    /// <summary>
    /// The grazing fields (801 grazes the Earth's limb, 802's side grazes it) against gftfov at a step of 1 s, which their
    /// events of 10.8 s and gaps of 24.8 s and 3.2 s require, and the slow edges of 811 POINT LT+S (a gap that exists by
    /// 2 % of the field): their own limits (choice 10), twice the worst edge of each row over Linux, Windows and macOS
    /// arm64, propagated and kernel-backed (CI run 41365060160, 2026-11-02), those at the level of the other rows under
    /// their limits; their window counts exact. Measured, propagated / kernel-backed, the same on the three: 801 ELLIPSOID LT 2.17e-4 / 2.52e-4 s; 802 ELLIPSOID NONE 3e-7 /
    /// 4e-7 s, LT 2.2e-6 / 3.0e-6 s, LT+S 4.16e-5 / 1.75e-4 s; 811 POINT LT+S 1.6e-6 / 4.4e-6 s; the other rows have no
    /// window. The two public paths differ as the propagated spacecraft does from gftfov, which the SPICE path is.
    /// Measured again with #625 (the same on the three platforms, CI run 42940000708; the labels of the propagation take the nearest tick, so the
    /// trajectory and the kernels the library writes move by up to a millimetre): 801 ELLIPSOID LT 1.86e-4 / 1.20e-3 s,
    /// 802 ELLIPSOID LT 6.7e-6 / 2.2e-6 s, LT+S 8.84e-5 / 4.01e-5 s, the other rows as before. The end of 801's window is
    /// ill-conditioned: gftfov moved by 1.2e-6 s, the managed search on the propagated spacecraft by 3.7e-5 s, the same
    /// search on its kernels by 9.4e-4 s, the two managed results (the same code on states a fraction of a millimetre
    /// apart) 9.6e-4 s from each other (7.1e-5 s before). The rows past their limits take twice the new figure.
    /// Measured again with #955 (C10, CI run 48975625243, the same on the three platforms): the kernels are written over the
    /// solution in the scale of the time argument, TT, so the nodes of the SPK are TT ticks where they were the TDB ticks of
    /// the former output labels, 2692 of 6449 nodes one double of ET (1.2e-7 s) apart, each the state at its own epoch
    /// (0.76 mm at most, the velocity times that tick); gftfov on the new kernels does not move at 1e-7 s, the managed
    /// search on them moves at the grazing end of 802 ELLIPSOID LT from 2.2e-6 s to 6.70e-6 s (the same search on an SPK at
    /// a 60 s step, millimetres off, moves its start by 9e-6 s and leaves its end), so that row takes twice the new figure.
    /// Measured again in 14.0.0 (Linux x64), the trajectory that of RK7(8) at 1e-13 where it was that of Velocity-Verlet at
    /// 1 s, 10 m from it: 801 ELLIPSOID LT, now 13.4 s long where it was 10.8 s, 2.89e-4 / 6.77e-4 s, 802 ELLIPSOID LT
    /// 9.2e-6 / 7.6e-6 s, LT+S 2.36e-4 / 2.37e-4 s. The same search on the kernels that gftfov reads is as far from it: one
    /// double of ET (1.2e-7 s), 0.9 mm along the orbit, is what these grazing edges amount to. LT+S takes twice the new figure.
    /// </summary>
    [Theory]
    [InlineData("801 399 POINT NONE", 0, PropagatedLimit, KernelLimit)]
    [InlineData("801 399 ELLIPSOID NONE", 0, PropagatedLimit, KernelLimit)]
    [InlineData("801 399 ELLIPSOID LT", 1, 4.4e-4, 2.4e-3)]
    [InlineData("801 399 ELLIPSOID LT+S", 0, PropagatedLimit, KernelLimit)]
    [InlineData("802 399 ELLIPSOID NONE", 2, PropagatedLimit, KernelLimit)]
    [InlineData("802 399 ELLIPSOID LT", 1, 1.4e-5, 1.4e-5)]
    [InlineData("802 399 ELLIPSOID LT+S", 2, 4.8e-4, 4.8e-4)]
    [InlineData("802 399 POINT LT", 0, PropagatedLimit, KernelLimit)]
    public void Grazing_MatchesGftfov(string key, int count, double propagatedLimit, double kernelLimit)
    {
        Assert.Equal(count, AssertWithin(key, propagatedLimit, kernelLimit, propagatedLimit, ShortStep));
    }

    [Fact]
    public void SlowEdges_MatchGftfov()
    {
        Assert.Equal(2, AssertWithin("811 301 POINT LT+S", 3.2e-6, 8.8e-6, 3.2e-6, Step));
    }

    /// <summary>
    /// Events shorter than the step (choice 12), on purpose: at 60 s the managed search finds 801's window of 13.4 s and
    /// 802's gap of 24.8 s, which gftfov finds at 1 s only; the two public paths differ with this step, as documented. The
    /// limits are those of the rows of <see cref="Grazing_MatchesGftfov"/>.
    /// </summary>
    [Fact]
    public void ShortEvents_FoundByTheManagedSearch_MissedByGftfovAtTheSameStep()
    {
        var earth = _case.Earth;
        var itrf = PropagatedFieldOfViewCase.TargetFrame("399");
        var grazing = _case.PropagatedInstrument(801).FindFieldOfViewWindows(_case.SearchWindow, earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Ellipsoid, TargetFrame = itrf })
            .ToArray();
        Assert.Empty(_case.Gftfov(801, "399", ShapeType.Ellipsoid, Aberration.LT, Step));
        var fine = _case.Gftfov(801, "399", ShapeType.Ellipsoid, Aberration.LT, ShortStep);
        Assert.Single(fine);
        Assert.InRange((fine[0].EndDate - fine[0].StartDate).TotalSeconds, 13.0, 14.0);
        Assert.True(FieldOfViewKernels.WorstEdge(grazing, fine) < 4.4e-4);

        var gap = _case.PropagatedInstrument(802).FindFieldOfViewWindows(_case.SearchWindow, earth, new FieldOfViewSearchOptions { Step = Step, TargetShape = ShapeType.Ellipsoid, TargetFrame = itrf })
            .ToArray();
        Assert.Single(_case.Gftfov(802, "399", ShapeType.Ellipsoid, Aberration.None, Step));
        var fineGap = _case.Gftfov(802, "399", ShapeType.Ellipsoid, Aberration.None, ShortStep);
        Assert.Equal(2, fineGap.Length);
        Assert.InRange((fineGap[1].StartDate - fineGap[0].EndDate).TotalSeconds, 24.0, 26.0);
        Assert.True(FieldOfViewKernels.WorstEdge(gap, fineGap) < PropagatedLimit);
    }

    /// <summary>
    /// A kernel-backed observer with a propagated spacecraft target: the public method takes the managed path (the target
    /// is not in the kernels), against gftfov on the target's SPK.
    /// </summary>
    [Theory]
    [InlineData(789)]
    [InlineData(796)]
    [InlineData(797)]
    public void KernelObserver_PropagatedTarget_MatchesGftfov(int number)
    {
        foreach (var aberration in new[] { Aberration.None, Aberration.LT, Aberration.LtS })
        {
            var actual = _case.KernelInstrument(number).FindFieldOfViewWindows(_case.SearchWindow, _case.PropagatedTarget, new FieldOfViewSearchOptions { Step = Step, Aberration = aberration, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF }).ToArray();
            var expected = _case.Gftfov(number, "-5152", ShapeType.Point, aberration, Step);
            double worst = FieldOfViewKernels.WorstEdge(actual, expected);
            _output.WriteLine($"MEASURE #515 kernel observer, propagated target {number} {aberration}, {expected.Length} windows: |managed - gftfov (1e-6 s)| {worst:E2} s");
            Assert.NotEmpty(expected);
            Assert.True(worst < KernelObserverLimit, $"{worst:E2} s");
        }
    }

    /// <summary>
    /// The edges of the search window: a field in view at the start starts there (the managed path looked one step before
    /// it, #461 for this path, and its bisection returned the earlier end of a 1 s bracket, #521), and one in view at the
    /// end ends there; a search window inside a window is returned whole, on both paths.
    /// </summary>
    [Fact]
    public void WindowEdges_StartAndEndAtTheSearchWindow()
    {
        var instrument = _case.PropagatedInstrument(789);
        var earth = _case.Earth;
        var itrf = PropagatedFieldOfViewCase.TargetFrame("399");
        var point = instrument.FindFieldOfViewWindows(_case.SearchWindow, earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = itrf }).ToArray();
        LabelAssert.Equal(_case.SearchWindow.StartDate, point[0].StartDate);
        var ellipsoid = instrument.FindFieldOfViewWindows(_case.SearchWindow, earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Ellipsoid, TargetFrame = itrf }).ToArray();
        Assert.Equal(2, ellipsoid.Length);
        LabelAssert.Equal(_case.SearchWindow.StartDate, ellipsoid[0].StartDate);
        LabelAssert.Equal(_case.SearchWindow.EndDate, ellipsoid[1].EndDate);

        var inside = new Window(_case.Start.AddSeconds(100.0), _case.Start.AddSeconds(200.0));
        var managed = instrument.FindFieldOfViewWindows(inside, earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Ellipsoid, TargetFrame = itrf }).ToArray();
        var spice = _case.KernelInstrument(789).FindFieldOfViewWindows(inside, earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Ellipsoid, TargetFrame = itrf }).ToArray();
        Assert.Single(managed);
        LabelAssert.Equal(inside.StartDate, managed[0].StartDate);
        LabelAssert.Equal(inside.EndDate, managed[0].EndDate);
        Assert.True(FieldOfViewKernels.WorstEdge(managed, spice) < PublicPathsLimit);
    }

    /// <summary>
    /// <see cref="Instrument.FindFieldOfViewWindows"/> (R15 of #668, lot L6) equals the former search on both paths, bit for
    /// bit (the library's internal search and the raw <c>gftfov_c</c> of <see cref="SpiceApi"/>, which keep its TDB labels): the target's shape an ellipsoid when it has radii, its own frame when none is given; a convergence tolerance
    /// applies to the library's search and throws on <c>gftfov</c>'s, and so does a frame SPICE does not know, with the
    /// options as parameter.
    /// </summary>
    [Fact]
    public void FindFieldOfViewWindows_EqualsTheFormerSearch()
    {
        var earth = _case.Earth;
        var itrf = PropagatedFieldOfViewCase.TargetFrame("399");
        var options = FieldOfViewSearchOptions.Default with { Step = Step, Aberration = Aberration.LT, TargetFrame = itrf };
        // The former windows from the paths that keep them: the library's search (internal) and the raw gftfov_c of SpiceApi
        var propagated = _case.PropagatedInstrument(789);
        var kernel = _case.KernelInstrument(789);
        foreach (var (instrument, spice) in new[] { (propagated, false), (kernel, true) })
        {
            IReadOnlyList<Window> Former(Frames.Frame frame, ShapeType shape, Aberration aberration) => spice
                ? SpiceApi.Instance.FindWindowsInFieldOfViewConstraint(_case.SearchWindow, _case.Kernel.NaifId, kernel.NaifId, earth.NaifId, frame, shape, aberration,
                    Step)
                : FieldOfViewSearch.Managed(propagated, _case.SearchWindow, earth, shape, frame, aberration, Step);
            var expected = Former(itrf, ShapeType.Ellipsoid, Aberration.LT);
            Assert.NotEmpty(expected);
            LabelAssert.Equal(expected, instrument.FindFieldOfViewWindows(_case.SearchWindow, earth, options));
            LabelAssert.Equal(Former(earth.Frame, ShapeType.Ellipsoid, Aberration.None),
                instrument.FindFieldOfViewWindows(_case.SearchWindow, earth, new FieldOfViewSearchOptions { Step = Step }));
            LabelAssert.Equal(Former(itrf, ShapeType.Point, Aberration.LT),
                instrument.FindFieldOfViewWindows(_case.SearchWindow, earth, options with { TargetShape = ShapeType.Point }));
        }

        var step = Assert.Throws<ArgumentException>(() => _case.PropagatedInstrument(789).FindFieldOfViewWindows(_case.SearchWindow, earth));
        Assert.Equal("options", step.ParamName);
        Assert.Contains("FieldOfViewSearchOptions.Step", step.Message);
        var tolerance = Assert.Throws<ArgumentException>(() => _case.KernelInstrument(789).FindFieldOfViewWindows(_case.SearchWindow, earth,
            options with { ConvergenceTolerance = TimeSpan.FromTicks(5) }));
        Assert.Equal("options", tolerance.ParamName);
        Assert.Contains("ConvergenceTolerance", tolerance.Message);
        var coarse = _case.PropagatedInstrument(789).FindFieldOfViewWindows(_case.SearchWindow, earth, options with { ConvergenceTolerance = TimeSpan.FromSeconds(0.1) });
        var fine = _case.PropagatedInstrument(789).FindFieldOfViewWindows(_case.SearchWindow, earth, options);
        Assert.True(FieldOfViewKernels.WorstEdge(coarse.ToArray(), fine.ToArray()) <= 0.1);
        var unknown = Assert.Throws<ArgumentException>(() => _case.KernelInstrument(789).FindFieldOfViewWindows(_case.SearchWindow, earth,
            options with { TargetFrame = new Frames.Frame("NOT_A_FRAME_668") }));
        Assert.Equal("options", unknown.ParamName);
        Assert.Contains("TargetFrame", unknown.Message);
        Assert.IsType<IO.Astrodynamics.Exceptions.SpiceException>(unknown.InnerException);
    }

    /// <summary>
    /// A search window tagged UTC: on both paths the windows of the TDB search window, the same instants, labelled UTC, the
    /// scale of the search window's start (R15 of #668, lot L6; TDB before).
    /// </summary>
    [Fact]
    public void UtcSearchWindow_ReturnsTheSameInstantsLabelledUtc_OnBothPaths()
    {
        var utc = new Window(_case.SearchWindow.StartDate.ToUtc(), _case.SearchWindow.EndDate.ToUtc());
        var earth = _case.Earth;
        var itrf = PropagatedFieldOfViewCase.TargetFrame("399");
        var managedUtc = _case.PropagatedInstrument(790).FindFieldOfViewWindows(utc, earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Ellipsoid, TargetFrame = itrf })
            .ToArray();
        var managedTdb = _case.PropagatedInstrument(790).FindFieldOfViewWindows(_case.SearchWindow, earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Ellipsoid, TargetFrame = itrf }).ToArray();
        var spiceUtc = _case.KernelInstrument(790).FindFieldOfViewWindows(utc, earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Ellipsoid, TargetFrame = itrf }).ToArray();
        Assert.All(managedUtc.Concat(spiceUtc), w => Assert.True(w.StartDate.Scale == TimeScale.UTC && w.EndDate.Scale == TimeScale.UTC));
        Window[] InTdb(Window[] windows) => windows.Select(w => new Window(w.StartDate.ToTdb(), w.EndDate.ToTdb())).ToArray();
        Assert.Equal(0.0, FieldOfViewKernels.WorstEdge(InTdb(managedUtc), managedTdb));
        Assert.True(FieldOfViewKernels.WorstEdge(InTdb(managedUtc), InTdb(spiceUtc)) < PublicPathsLimit);
    }

    /// <summary>
    /// #518: the ellipse's half-angles were swapped against the IK (FOV_REF_ANGLE applied across the reference plane), up
    /// to 400 s at every edge. 790 and 793 swap REF and CROSS: each equals gftfov, and they differ by hundreds of seconds.
    /// </summary>
    [Fact]
    public void Ellipse_RefAngleInTheReferencePlane_518()
    {
        var earth = _case.Earth;
        var e790 = _case.PropagatedInstrument(790).FindFieldOfViewWindows(_case.SearchWindow, earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF }).ToArray();
        var e793 = _case.PropagatedInstrument(793).FindFieldOfViewWindows(_case.SearchWindow, earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF }).ToArray();
        Assert.True(FieldOfViewKernels.WorstEdge(e790, _case.Gftfov(790, "399", ShapeType.Point, Aberration.LT, Step)) < PropagatedLimit);
        Assert.True(FieldOfViewKernels.WorstEdge(e793, _case.Gftfov(793, "399", ShapeType.Point, Aberration.LT, Step)) < PropagatedLimit);
        Assert.Equal(e790.Length, e793.Length);
        Assert.True(System.Math.Abs((e790[0].EndDate - e793[0].EndDate).TotalSeconds) > 300.0);
    }

    /// <summary>
    /// #519: the rectangle was tested on the ICRF components of the direction, and found no window where gftfov finds two;
    /// the rectangles 791 (along the reference vector) and 796 (turned 30° about the boresight) now equal gftfov.
    /// </summary>
    [Fact]
    public void Rectangle_OnTheInstrumentAxes_519()
    {
        foreach (int n in new[] { 791, 796 })
        {
            var actual = _case.PropagatedInstrument(n).FindFieldOfViewWindows(_case.SearchWindow, _case.Earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF }).ToArray();
            var expected = _case.Gftfov(n, "399", ShapeType.Point, Aberration.LT, Step);
            Assert.Equal(2, expected.Length);
            Assert.True(FieldOfViewKernels.WorstEdge(actual, expected) < PropagatedLimit);
        }
    }

    /// <summary>
    /// #520: the reference vector was not made perpendicular to the boresight (193 s on the Earth and 198 s on the spacecraft
    /// target with the half-angles of #518 corrected, 756 s with them); the ellipse 797, whose reference vector is 63° from
    /// its boresight, now equals gftfov on the Earth and on the spacecraft target.
    /// </summary>
    [Fact]
    public void ReferenceVector_MadePerpendicular_520()
    {
        foreach (var target in new[] { "399", "-5152" })
        {
            var actual = _case.PropagatedInstrument(797).FindFieldOfViewWindows(_case.SearchWindow, _case.Target(target, false), new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF }).ToArray();
            var expected = _case.Gftfov(797, target, ShapeType.Point, Aberration.LT, Step);
            Assert.NotEmpty(expected);
            Assert.True(FieldOfViewKernels.WorstEdge(actual, expected) < PropagatedLimit);
        }
    }

    /// <summary>
    /// #521: the edges were bisected to 1 s, each up to 1 s before gftfov's, and a window open at the start was looked
    /// for one step before it. The edges of the circle now equal gftfov's within the limit, the first start included.
    /// </summary>
    [Fact]
    public void Edges_ToTheMicrosecond_521()
    {
        var actual = _case.PropagatedInstrument(789).FindFieldOfViewWindows(_case.SearchWindow, _case.Earth, new FieldOfViewSearchOptions { Step = TimeSpan.FromSeconds(360.0), Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF }).ToArray();
        var expected = _case.Gftfov(789, "399", ShapeType.Point, Aberration.LT, TimeSpan.FromSeconds(360.0));
        Assert.Equal(2, expected.Length);
        LabelAssert.Equal(expected[0].StartDate, actual[0].StartDate);
        Assert.True(FieldOfViewKernels.WorstEdge(actual, expected) < PropagatedLimit);
    }

    /// <summary>The argument errors of choices 7 and 14, the same exception on both paths for the same call.</summary>
    [Fact]
    public void Errors_SameExceptionOnBothPaths()
    {
        var earth = _case.Earth;
        var window = _case.SearchWindow;
        var star = new Star(515001, "FOVSTAR515", 1.989e30, "G2V", 5.0, 1.0e-6, Equatorial.FromRightAscensionDeclination(1.2, 0.3, _case.Start), 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, _case.Start);

        // A propagated spacecraft (the managed path) and the same trajectory read from its kernels (the SPICE path with a
        // kernel target): a step not positive, the instrument's spacecraft as the target, an ellipsoid without radii
        foreach (var (spacecraft, other) in new[] { (_case.Propagated, _case.PropagatedTarget), (_case.Kernel, _case.KernelTarget) })
        {
            var instrument = spacecraft.Instruments.First();
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                instrument.FindFieldOfViewWindows(window, earth, new FieldOfViewSearchOptions { Step = TimeSpan.Zero, Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF }));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                instrument.FindFieldOfViewWindows(window, earth, new FieldOfViewSearchOptions { Step = TimeSpan.FromSeconds(-60.0), Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF }));
            Assert.Throws<ArgumentException>(() =>
                instrument.FindFieldOfViewWindows(window, spacecraft, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF }));
            // A search window that ends before it starts, which the constructor from a length allowed before 11.0.0: it
            // throws there now (R11 of #668), before any search
            Assert.Throws<ArgumentOutOfRangeException>(() => new Window(window.EndDate, TimeSpan.FromSeconds(-60.0)));
            foreach (ILocalizable target in new ILocalizable[] { _case.Dss13, _case.CoordinateSite, other, new Barycenter(3), new LagrangePoint(LagrangePoints.L1), star })
            {
                Assert.Throws<ArgumentException>(() =>
                    instrument.FindFieldOfViewWindows(window, target, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Ellipsoid, TargetFrame = Frames.Frame.ICRF }));
            }

            Assert.Throws<ArgumentNullException>(() =>
                instrument.FindFieldOfViewWindows(window, null, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF }));
        }

        // A field CSPICE rejects, on an unpropagated spacecraft (the managed path) and on a kernel-backed one (the SPICE
        // path; the checks come first, so the instruments need no kernel)
        var unpropagated = new Spacecraft(-5153, "FOV5153", 1000.0, new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), earth, _case.Start, Frames.Frame.ICRF), 3000.0,
            new Clock("FOV5153_CLK", 65536));
        // The attitude it is searched with, given by hand: without one the search throws (#682)
        unpropagated.Frame.AddStateOrientationToIcrf(new StateOrientation(Quaternion.Identity, Vector3.Zero, _case.Start, unpropagated.Frame));
        var kernel = new Spacecraft(PropagatedFieldOfViewCase.ObserverId, "FOV5151", _case.Start, 1000.0, 3000.0, new Clock("FOV5151_CLK", 65536));
        foreach (var spacecraft in new[] { unpropagated, kernel })
        {
            int id = spacecraft.NaifId * 1000;
            // A zero boresight and a reference vector parallel to it are rejected when the instrument is added (#707)
            Assert.Equal("boresight", Assert.Throws<ArgumentException>(() =>
                spacecraft.AddCircularInstrument("ZERO", 0.3, Vector3.Zero, Vector3.VectorY, Vector3.Zero, naifId: id - 901, model: "fov515")).ParamName);
            Assert.Equal("refVector", Assert.Throws<ArgumentException>(() =>
                spacecraft.AddCircularInstrument("PARALLEL", 0.3, Vector3.VectorZ, Vector3.VectorZ * 2.0, Vector3.Zero, naifId: id - 902, model: "fov515")).ParamName);
            // and so is a cross angle of 0 (#715; before, the search threw)
            Assert.Equal("crossAngle", Assert.Throws<ArgumentOutOfRangeException>(() =>
                spacecraft.AddEllipticalInstrument("NOCROSSE", 0.3, 0.0, Vector3.VectorZ, Vector3.VectorY, Vector3.Zero, naifId: id - 903, model: "fov515")).ParamName);
            Assert.Equal("crossAngle", Assert.Throws<ArgumentOutOfRangeException>(() =>
                spacecraft.AddRectangularInstrument("NOCROSSR", 0.3, 0.0, Vector3.VectorZ, Vector3.VectorY, Vector3.Zero, naifId: id - 904, model: "fov515")).ParamName);
            spacecraft.AddCircularInstrument("WIDEC", IO.Astrodynamics.Constants.HalfPi - 1e-7, Vector3.VectorZ, Vector3.VectorY, Vector3.Zero, naifId: id - 905, model: "fov515");
            spacecraft.AddRectangularInstrument("WIDER", IO.Astrodynamics.Constants.HalfPi - 1e-7, 0.1, Vector3.VectorZ, Vector3.VectorY, Vector3.Zero, naifId: id - 906, model: "fov515");
            spacecraft.AddRectangularInstrument("HALFPI", 0.1, IO.Astrodynamics.Constants.HalfPi, Vector3.VectorZ, Vector3.VectorY, Vector3.Zero, naifId: id - 907, model: "fov515");
            spacecraft.AddEllipticalInstrument("WIDEE", 0.1, IO.Astrodynamics.Constants.HalfPi - 1e-7, Vector3.VectorZ, Vector3.VectorY, Vector3.Zero, naifId: id - 908, model: "fov515");
            foreach (var instrument in spacecraft.Instruments.Where(x => -x.NaifId % 1000 > 900))
            {
                Assert.Throws<InvalidOperationException>(() =>
                    instrument.FindFieldOfViewWindows(window, earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF }));
                Assert.Throws<InvalidOperationException>(() => instrument.IsInFov(window.StartDate, earth, Aberration.LT));
            }
        }

        // The coverage of the propagated states (choice 14): the observer's, and a spacecraft target's for a kernel-backed observer;
        // a window argument that leaves a body's stored states is the state of the body, InvalidOperationException (decisions 81
        // and 86 of #668, lot L6; ArgumentException before 11.0.0)
        var before = new Window(_case.Start.AddSeconds(-10.0), _case.End);
        var after = new Window(_case.Start.AddSeconds(1.0), _case.End.AddSeconds(10.0));
        Assert.Contains("leaves the propagated trajectory", Assert.Throws<InvalidOperationException>(() => _case.PropagatedInstrument(789)
            .FindFieldOfViewWindows(before, earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF })).Message);
        Assert.Contains("leaves the propagated trajectory", Assert.Throws<InvalidOperationException>(() => _case.PropagatedInstrument(789)
            .FindFieldOfViewWindows(after, earth, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF })).Message);
        Assert.Contains("leaves the propagated trajectory", Assert.Throws<InvalidOperationException>(() => _case.KernelInstrument(789)
            .FindFieldOfViewWindows(after, _case.PropagatedTarget, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF })).Message);
        Assert.Contains("leaves the propagated trajectory", Assert.Throws<InvalidOperationException>(() => _case.KernelInstrument(789)
            .FindFieldOfViewWindows(before, _case.PropagatedTarget, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF })).Message);

        // An observer inside the target's ellipsoid, on the managed path only (zzocced's rule)
        var inside = new Spacecraft(-5155, "FOV5155", 1000.0, new StateVector(new Vector3(1000000.0, 0.0, 0.0), new Vector3(0.0, 100.0, 0.0), earth, _case.Start, Frames.Frame.ICRF), 3000.0,
            new Clock("FOV5155_CLK", 65536));
        inside.Frame.AddStateOrientationToIcrf(new StateOrientation(Quaternion.Identity, Vector3.Zero, _case.Start, inside.Frame));
        inside.AddCircularInstrument("INSIDE", 0.3, Vector3.VectorZ, Vector3.VectorY, Vector3.Zero, naifId: -5155001, model: "fov515");
        inside.AddRectangularInstrument("INSIDER", 0.3, 0.2, Vector3.VectorZ, Vector3.VectorY, Vector3.Zero, naifId: -5155002, model: "fov515");
        foreach (var instrument in inside.Instruments)
        {
            var exception = Assert.Throws<InvalidOperationException>(() => instrument.FindFieldOfViewWindows(new Window(_case.Start, _case.Start.AddSeconds(60.0)), earth, new FieldOfViewSearchOptions { Step = Step, TargetShape = ShapeType.Ellipsoid, TargetFrame = PropagatedFieldOfViewCase.TargetFrame("399") }));
            Assert.DoesNotContain("no attitude", exception.Message);
        }
    }

    // A LEO spacecraft never propagated (a = 6800 km, i = 51.6°), with a circular camera of 30° along +Y (#682)
    private Spacecraft Unpropagated(int id, TimeSystem.Time epoch)
    {
        var orbit = new KeplerianElements(6800000.0, 0.0001, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.0, 0.0, 0.0, _case.Earth, epoch, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(id, $"FOV{-id}", 100.0, orbit, 10000.0, new Clock($"FOV{-id}_CLK", 65536));
        spacecraft.AddCircularInstrument("CAMERA", 30.0 * IO.Astrodynamics.Constants.Deg2Rad, Vector3.VectorY, Vector3.VectorX, Vector3.Zero, naifId: id * 1000 - 1, model: "fov682");
        return spacecraft;
    }

    /// <summary>
    /// #682: a managed spacecraft with an empty attitude record, never propagated (from a state, or from a TLE that reads
    /// SGP4 at each epoch) or propagated by <see cref="IO.Astrodynamics.Propagator.TlePropagator"/>, has no attitude to
    /// search with: the search and <see cref="Instrument.IsInFov"/> throw, as <c>WriteOrientation</c> refuses to write its
    /// CK; before, the identity of ICRF was searched (5 windows of the Earth over 6 h for this camera). A field CSPICE
    /// rejects still throws its own error first. An attitude added to its frame lifts the refusal.
    /// </summary>
    [Fact]
    public void ManagedSpacecraftWithoutAttitude_Throws()
    {
        var earth = _case.Earth;
        var moon = _case.Moon;
        var epoch = new TimeSystem.Time(2024, 3, 1, TimeScale.TDB);
        var tle = new Tle("ISS", "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
        var fromTle = new Spacecraft(-6822, "FOV6822", 1000.0, tle, 3000.0, new Clock("FOV6822_CLK", 65536));
        fromTle.AddCircularInstrument("CAMERA", 30.0 * IO.Astrodynamics.Constants.Deg2Rad, Vector3.VectorY, Vector3.VectorX, Vector3.Zero, naifId: -6822001, model: "fov682");
        // Propagated by TlePropagator, which records no attitude (#546) and stores nothing (#955)
        var byTlePropagator = new Spacecraft(-6823, "FOV6823", 1000.0, tle, 3000.0, new Clock("FOV6823_CLK", 65536));
        byTlePropagator.AddCircularInstrument("CAMERA", 30.0 * IO.Astrodynamics.Constants.Deg2Rad, Vector3.VectorY, Vector3.VectorX, Vector3.Zero, naifId: -6823001, model: "fov682");
        var tleStart = tle.Epoch.ToTdb();
        var tlePropagator = new IO.Astrodynamics.Propagator.TlePropagator(new Window(tleStart, tleStart.AddSeconds(6.0 * 3600.0)), byTlePropagator,
            TimeSpan.FromMinutes(10.0));
        // 37 samples, every 10 min and the end, the nodes of its 36 steps
        var tleSolution = tlePropagator.Propagate();
        Assert.Equal(36, tleSolution.Segments.Sum(segment => segment.Steps.Count));
        foreach (var (spacecraft, start) in new[] { (Unpropagated(-6821, epoch), epoch), (fromTle, tleStart), (byTlePropagator, tleStart) })
        {
            var window = new Window(start, start.AddSeconds(6.0 * 3600.0));
            var camera = spacecraft.Instruments.First();
            Assert.False(spacecraft.Frame.HasAttitude);
            void AssertNoAttitude(Action search)
            {
                var exception = Assert.Throws<InvalidOperationException>(search);
                Assert.Contains(spacecraft.Name, exception.Message);
                Assert.Contains("no attitude", exception.Message);
            }

            AssertNoAttitude(() => camera.FindFieldOfViewWindows(window, earth, new FieldOfViewSearchOptions { Step = TimeSpan.FromMinutes(1.0), Aberration = Aberration.LT, TargetShape = ShapeType.Ellipsoid, TargetFrame = earth.Frame }));
            AssertNoAttitude(() => camera.FindFieldOfViewWindows(window, earth, new FieldOfViewSearchOptions { Step = TimeSpan.FromMinutes(1.0), Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = earth.Frame }));
            AssertNoAttitude(() => camera.FindFieldOfViewWindows(window, moon, new FieldOfViewSearchOptions { Step = TimeSpan.FromMinutes(1.0), Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = moon.Frame }));
            AssertNoAttitude(() => camera.IsInFov(start.AddSeconds(3000.0), earth, Aberration.LT));
            // The getters keep the documented identity before any attitude
            Assert.Equal(Vector3.VectorY, camera.GetBoresightInIcrfFrame(start));

            // A field error first: a field wider than gftfov's bound (a zero boresight and a cross angle of 0 are rejected when
            // the instrument is added, #707, #715)
            spacecraft.AddEllipticalInstrument("WIDE", 0.3, IO.Astrodynamics.Constants.HalfPi - 1e-7, Vector3.VectorY,
                Vector3.VectorX, Vector3.Zero, naifId: spacecraft.NaifId * 1000 - 2, model: "fov682");
            var wide = spacecraft.Instruments.First(x => x.Name == "WIDE");
            var fieldError = Assert.Throws<InvalidOperationException>(() =>
                wide.FindFieldOfViewWindows(window, earth, new FieldOfViewSearchOptions { Step = TimeSpan.FromMinutes(1.0), Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = earth.Frame }));
            Assert.Contains("angular radius", fieldError.Message);
            Assert.Contains("angular radius", Assert.Throws<InvalidOperationException>(() => wide.IsInFov(start, earth, Aberration.LT)).Message);
            // and an argument error before it: the instrument's spacecraft as the target
            Assert.Throws<ArgumentException>(() =>
                camera.FindFieldOfViewWindows(window, spacecraft, new FieldOfViewSearchOptions { Step = TimeSpan.FromMinutes(1.0), Aberration = Aberration.LT, TargetShape = ShapeType.Point, TargetFrame = earth.Frame }));

            // An attitude added to its frame lifts the refusal: the identity searched as before 11.0.0
            spacecraft.Frame.AddStateOrientationToIcrf(new StateOrientation(Quaternion.Identity, Vector3.Zero, start, spacecraft.Frame));
            Assert.NotEmpty(camera.FindFieldOfViewWindows(window, earth, new FieldOfViewSearchOptions { Step = TimeSpan.FromMinutes(1.0), Aberration = Aberration.LT, TargetShape = ShapeType.Ellipsoid, TargetFrame = earth.Frame }));
            camera.IsInFov(start.AddSeconds(3000.0), earth, Aberration.LT);
        }
    }

    /// <summary>
    /// #682: an attitude given by hand (<see cref="SpacecraftFrame.AddStateOrientationToIcrf"/>), the identity and
    /// rotations of ±90° about Z, is the one searched: <see cref="Instrument.IsInFov"/> equals the closed form of a circular
    /// field, the angle between the rotated boresight and the direction of the Earth's centre at most the half-angle, at 60
    /// epochs over 6 h; at the edges of the windows of the search that angle is the half-angle.
    /// </summary>
    [Fact]
    public void AttitudeAddedByHand_IsTheOneSearched()
    {
        var earth = _case.Earth;
        var epoch = new TimeSystem.Time(2024, 3, 1, TimeScale.TDB);
        var window = new Window(epoch, epoch.AddSeconds(6.0 * 3600.0));
        double halfAngle = 30.0 * IO.Astrodynamics.Constants.Deg2Rad;
        double worst = 0.0;
        int id = -6823;
        // The identity keeps the boresight +Y 51.6° from the orbit's plane, the Earth's centre never within the 30° of the
        // field; a rotation of ±90° about Z brings it to ∓X, in the plane, swept once per orbit
        foreach (var q in new[] { Quaternion.Identity, new Quaternion(Vector3.VectorZ, IO.Astrodynamics.Constants.HalfPi), new Quaternion(Vector3.VectorZ, -IO.Astrodynamics.Constants.HalfPi) })
        {
            var spacecraft = Unpropagated(id--, epoch);
            spacecraft.Frame.AddStateOrientationToIcrf(new StateOrientation(q, Vector3.Zero, epoch, spacecraft.Frame));
            var camera = spacecraft.Instruments.First();
            var boresight = Vector3.VectorY.Rotate(q);
            double Angle(TimeSystem.Time t) => boresight.Angle(earth.GetEphemeris(t, spacecraft, Frames.Frame.ICRF, Aberration.None).Position);
            int inView = 0;
            for (int k = 0; k < 60; k++)
            {
                var t = epoch.AddSeconds(360.0 * k);
                bool expected = Angle(t) <= halfAngle;
                inView += expected ? 1 : 0;
                Assert.Equal(expected, camera.IsInFov(t, earth, Aberration.None));
            }

            var windows = camera.FindFieldOfViewWindows(window, earth, new FieldOfViewSearchOptions { Step = TimeSpan.FromMinutes(1.0), TargetShape = ShapeType.Point, TargetFrame = Frames.Frame.ICRF }).ToArray();
            if (q == Quaternion.Identity)
            {
                Assert.Equal(0, inView);
                Assert.Empty(windows);
                continue;
            }

            Assert.InRange(inView, 1, 59);
            Assert.NotEmpty(windows);
            foreach (var edge in windows.SelectMany(w => new[] { w.StartDate, w.EndDate }).Where(x => x > window.StartDate && x < window.EndDate))
            {
                worst = System.Math.Max(worst, System.Math.Abs(Angle(edge) - halfAngle));
            }
        }

        _output.WriteLine($"MEASURE #682 attitude by hand: worst |angle at an edge - half-angle| {worst:E3} rad");
        Assert.True(worst < AttitudeByHandEdgeLimit, $"{worst:E3} rad");
    }

    // #682. Twice the worst over Linux, Windows and macOS arm64 rounded up (CI run 43591652055, 2026-11-14): 9.689e-11 rad
    // on each of the three: the edges of the search to 1 µs and the 100 ns of a Time, at the 1.1e-3 rad/s
    // of the Earth's direction in LEO, within the 1.1e-9 rad they allow
    private const double AttitudeByHandEdgeLimit = 2.0e-10;

    /// <summary>
    /// Twelve searches in parallel, each on a fresh spacecraft (six propagated, three of them with a nadir attitude, and six
    /// kernel-backed; circles, ellipses and rectangles), equal the same searches run one after the other on other fresh
    /// spacecraft, to the tick; the CK of a propagated one is still written after its search (the search reads nothing
    /// before the search window, #523). The spacecraft searched one after the other are then read from 12 threads
    /// (orientations and <c>IsInFov</c> at epochs off the grid of their kernels) and searched again in parallel: the windows equal
    /// their first ones to the tick and the nodes of their CKs are unchanged, since a read stores nothing (#523; the rule
    /// docs/guides/thread-safety.md states, corrected by #668: it said a spacecraft's frame stored every orientation read).
    /// </summary>
    [Fact]
    public void ConcurrentSearches_EqualSequentialSearches()
    {
        var window = new Window(_case.Start.AddSeconds(1.0), _case.Start.AddSeconds(2000.0));
        var propagation = new Window(_case.Start, _case.Start.AddSeconds(2001.0));
        var bodies = new CelestialItem[] { _case.Earth, _case.Moon, _case.Sun };
        var earth = _case.Earth;
        var itrf = PropagatedFieldOfViewCase.TargetFrame("399");

        (Spacecraft spacecraft, Func<IReadOnlyList<Window>> search) Fresh(int i, int generation)
        {
            int number = new[] { 789, 790, 791 }[i % 3];
            var shape = i % 2 == 0 ? ShapeType.Ellipsoid : ShapeType.Point;
            if (i >= 6)
            {
                var kernel = new Spacecraft(PropagatedFieldOfViewCase.ObserverId, "FOV5151", _case.Start, 1000.0, 3000.0, new Clock("FOV5151_CLK", 65536));
                PropagatedFieldOfViewCase.AddInstruments(kernel);
                var instrument = kernel.Instruments.First(x => x.NaifId == PropagatedFieldOfViewCase.ObserverId * 1000 - number);
                return (kernel, () => FieldOfViewSearch.Managed(instrument, window, earth, shape, itrf, Aberration.LT, Step));
            }

            // Identifiers no other test class loads kernels for (FieldOfViewDynamicsTests: -5171 to -5177)
            int id = -5180 - 10 * generation - i;
            var orbit = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), earth, _case.Start, Frames.Frame.ICRF);
            var spacecraft = new Spacecraft(id, $"FOV{-id}", 1000.0, orbit, 3000.0, new Clock($"FOV{-id}_CLK", 65536));
            PropagatedFieldOfViewCase.AddInstruments(spacecraft);
            ILocalizable target = earth;
            var targetShape = shape;
            if (i >= 3)
            {
                // Nadir: the Earth stays in place in the frame, the Sun turns about the orbit's normal
                var tank = new FuelTank("ft515", 1000.0, 1000.0, "model", "sn515");
                spacecraft.AddFuelTank(tank);
                var engine = new Engine("eng515", 300.0, 10.0, tank, "model", "sn515");
                spacecraft.AddEngine(engine);
                spacecraft.SetManeuvers(new NadirAttitude(new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB), TimeSpan.Zero, earth));
                target = _case.Sun;
                targetShape = ShapeType.Point;
                number = 795;
            }

            spacecraft.Propagate(propagation, new PropagationOptions { Integrator = RK78IntegratorOptions.Default, ThirdBodies = bodies });
            var inst = spacecraft.Instruments.First(x => x.NaifId == id * 1000 - number);
            return (spacecraft, () => inst.FindFieldOfViewWindows(window, target, new FieldOfViewSearchOptions { Step = Step, Aberration = Aberration.LtS, TargetShape = targetShape, TargetFrame = itrf }).ToArray());
        }

        var first = Enumerable.Range(0, 12).Select(i => Fresh(i, 0)).ToArray();
        var sequential = first.Select(x => x.search()).ToArray();
        var fresh = Enumerable.Range(0, 12).Select(i => Fresh(i, 1)).ToArray();
        var concurrent = new IReadOnlyList<Window>[12];
        Parallel.For(0, 12, new ParallelOptions { MaxDegreeOfParallelism = 12 }, i => concurrent[i] = fresh[i].search());
        for (int i = 0; i < 12; i++)
        {
            Assert.Equal(sequential[i].Count, concurrent[i].Count);
            for (int k = 0; k < sequential[i].Count; k++)
            {
                Assert.Equal(sequential[i][k].StartDate.TimeSpanFromJ2000().Ticks, concurrent[i][k].StartDate.TimeSpanFromJ2000().Ticks);
                Assert.Equal(sequential[i][k].EndDate.TimeSpanFromJ2000().Ticks, concurrent[i][k].EndDate.TimeSpanFromJ2000().Ticks);
            }
        }

        Assert.True(sequential.Sum(x => x.Count) > 6);

        // The same instances, read from 12 threads at epochs off the grid of their kernels, then searched again in parallel:
        // a read stores nothing (#523), so the windows and the nodes of the CK of the propagated ones do not move
        static SpacecraftFrame.AttitudeNode[] Nodes(Spacecraft spacecraft) => spacecraft.TrajectoryCoverage is { } coverage
            ? spacecraft.Frame.AttitudeNodes(coverage, TimeSpan.FromSeconds(1.0)).ToArray()
            : spacecraft.Frame.AttitudeNodes().ToArray();
        var records = first.Select(x => Nodes(x.spacecraft)).ToArray();
        Assert.All(records.Take(6), r => Assert.NotEmpty(r));
        Parallel.For(0, 12, new ParallelOptions { MaxDegreeOfParallelism = 12 }, i =>
        {
            var (spacecraft, _) = first[i];
            for (int k = 0; k < 40; k++)
            {
                var epoch = window.StartDate.AddSeconds(0.37 + 49.3 * k + 0.011 * i);
                spacecraft.GetOrientation(Frames.Frame.ICRF, epoch);
                foreach (var instrument in spacecraft.Instruments)
                {
                    instrument.IsInFov(epoch, earth, Aberration.LT);
                }
            }
        });
        var again = new IReadOnlyList<Window>[12];
        Parallel.For(0, 12, new ParallelOptions { MaxDegreeOfParallelism = 12 }, i => again[i] = first[i].search());
        for (int i = 0; i < 12; i++)
        {
            Assert.Equal(sequential[i].Count, again[i].Count);
            for (int k = 0; k < sequential[i].Count; k++)
            {
                Assert.Equal(sequential[i][k].StartDate.TimeSpanFromJ2000().Ticks, again[i][k].StartDate.TimeSpanFromJ2000().Ticks);
                Assert.Equal(sequential[i][k].EndDate.TimeSpanFromJ2000().Ticks, again[i][k].EndDate.TimeSpanFromJ2000().Ticks);
            }

            Assert.Equal(records[i], Nodes(first[i].spacecraft));
        }

        // The CK is written in the ticks of the spacecraft's clock, whose kernel is loaded first
        var clock = new FileInfo("Data/User/FieldOfViewSearch515/concurrent.tsc");
        File.Delete(clock.FullName);
        fresh[0].spacecraft.Clock.Write(new FileInfo(clock.FullName));
        SpiceApi.Instance.LoadKernels(new FileInfo(clock.FullName));
        try
        {
            var ck = new FileInfo("Data/User/FieldOfViewSearch515/concurrent.bc");
            File.Delete(ck.FullName);
            fresh[0].spacecraft.WriteOrientation(new FileInfo(ck.FullName), fresh[0].spacecraft.TrajectoryCoverage!.Value, TimeSpan.FromSeconds(1.0));
            Assert.True(new FileInfo(ck.FullName).Exists);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(new FileInfo(clock.FullName));
        }
    }

    /// <summary>
    /// The internal checks the public paths cannot reach: a convergence tolerance not positive, an aberration out of the
    /// enumeration, and the stellar aberration of a position along the observer's velocity (no rotation, as stelab).
    /// </summary>
    [Fact]
    public void InternalChecks()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => IO.Astrodynamics.Occultation.OccultationFinder.CheckStep(Step, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new IO.Astrodynamics.Occultation.ApparentPositionReader(_case.Propagated, (Aberration)99, true, true));
        // Along an axis, so that the position and the velocity are parallel to the last bit: u × v / c is exactly zero
        var position = new Vector3(1.0e11, 0.0, 0.0);
        Assert.Equal(position, IO.Astrodynamics.Occultation.ApparentPositionReader.StellarAberration(position, new Vector3(-3.0e4, 0.0, 0.0)));
        Assert.Empty(IO.Astrodynamics.Occultation.OccultationFinder.PositiveWindows([0.0], [-1.0], _ => -1.0, 1e-6));
    }
}
