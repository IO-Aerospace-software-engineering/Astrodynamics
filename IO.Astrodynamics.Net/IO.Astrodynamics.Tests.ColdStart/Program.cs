// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.DataProvider;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Tests.ColdStart;

/// <summary>
/// The child process of <c>ColdStartTests</c> (#623): in a fresh process, thread A calls a method of the library that
/// takes the SpiceApi lock while thread B reads, for the first time in the process, a static object of
/// <see cref="PlanetsAndMoons"/> or <see cref="Barycenters"/> and its GM. Before #623, thread A held the lock while it
/// waited for the type initializer of that class, which read SPICE and waited for the lock: the process hung, with no
/// exception. Since the second round of #668 the initializers read nothing, and the GM is read from the provider at its
/// first read, outside any lock of the library.
/// The process exits 0 when both threads have ended.
/// </summary>
/// <remarks>
/// <para>
/// Arguments: the kernel directory, the mode and the schedule, then, for the schedule <c>held</c>, the hold in
/// milliseconds. The modes, thread A then thread B:
/// <list type="bullet">
/// <item><c>direct</c>: <see cref="SpiceApi.ConvertTleToStateVector(string, string, string, Time)"/>; the first read of
/// <see cref="PlanetsAndMoons.EarthBody"/> and its GM.</item>
/// <item><c>tle</c>: <see cref="Tle.ToStateVector(Time)"/>, the TLE built before the threads start; the same read.</item>
/// <item><c>lagrange</c>: <see cref="SpiceApi.ReadEphemeris(Time, int, int, Frame, Aberration)"/> from L1 (391), whose
/// observer is a <see cref="LagrangePoint"/>, which reads <see cref="Barycenters.EarthBarycenter"/>; the first read of
/// <see cref="Barycenters.EarthBarycenter"/> and its GM.</item>
/// <item><c>lagrange-window</c>: <see cref="SpiceApi.ReadEphemeris(Window, int, int, Frame, Aberration, TimeSpan)"/> from
/// L1 over 60 s every 30 s; the same read.</item>
/// <item><c>noto</c> (#762): <see cref="SpiceApi.ReadEphemeris(Time, int, int, Frame, Aberration)"/> of the Earth from
/// NOTO (398989), whose observer is an object of the kernels built before the lock (#750); the first read of
/// <see cref="Barycenters.EarthBarycenter"/> and its GM. The kernels hold no SPK of NOTO, so thread A ends with SPICE's
/// missing-data error, a <see cref="IO.Astrodynamics.Exceptions.SpiceException"/>, which this mode alone takes as its
/// outcome: the check is that both threads end.</item>
/// </list>
/// The mode <c>memory-provider</c> (#680) takes the kernel directory alone and has no thread nor schedule: the library on a
/// <see cref="MemoryDataProvider"/> set as the global provider, see <see cref="MemoryProviderChild"/>.
/// The modes <c>static-bodies-memory</c>, <c>static-bodies-spice</c>, <c>static-bodies-switch</c> and
/// <c>static-bodies-before-kernels</c> take the kernel directory alone: the static objects resolve their data at first read,
/// see <see cref="StaticBodiesChild"/>.
/// The modes <c>two-body-first-propagate</c> and <c>two-body-first-conic</c> take no schedule and load no kernel: the two-body
/// call is the first native call of the process, see <see cref="CheckTwoBodyAsFirstNativeCall"/> (#714).
/// The mode <c>static-frames-provider</c> takes the kernel directory, unused: the providers a frame reads, see
/// <see cref="FrameProviderChild"/> (R25 of #668).
/// </para>
/// <para>
/// The mode <c>frame-decision-lock</c> takes the kernel directory and a duration in milliseconds: the reads in the frame of a
/// site from the kernels while another thread unloads its frame kernel, see <see cref="FrameDecisionLockChild"/> (#983).
/// The mode <c>read-replicas</c> takes the kernel directory and a duration in milliseconds: the read replicas of CSPICE,
/// see <see cref="ReadReplicasChild"/> (#966).
/// The mode <c>frame-memory</c> takes the kernel directory alone: the memory a frame retains after its reads, see
/// <see cref="FrameMemoryChild"/> (#541).
/// The mode <c>conversions-lock</c> (#664) takes the kernel directory alone: the element conversions and the two-body
/// propagation of <see cref="SpiceApi"/> on a probe provider, see <see cref="ConversionsLockChild"/>.
/// The mode <c>ccsds-local-time</c> takes the path of a CDM and loads no kernel: the CCSDS writers in the time zone the
/// parent gives through <c>TZ</c>, see <see cref="CcsdsLocalTimeChild"/> (#617).
/// The mode <c>tle-text</c> takes no schedule and loads no kernel: each malformed TLE must throw the error of its text,
/// and nothing may be written on the standard output (#675).
/// The mode <c>geomagnetic-without-kernels</c> takes the path of an IGRF table and loads no kernel: the field of a
/// geomagnetic model reads no data provider, its frame does (#1001).
/// </para>
/// <para>
/// The schedules: <c>race</c> starts the two threads behind a <see cref="Barrier"/>, the reproduction of #623;
/// <c>held</c> places thread B inside its first read of the provider before thread A starts: a data provider that
/// delegates to <see cref="SpiceDataProvider"/> holds thread B, at its first read of a body information (before it takes
/// the lock; inside the type initializer before the second round of #668, inside the first read of the GM since), for
/// the given time, and thread A starts once thread B is held. Thread A then takes the lock while thread B is inside
/// that read, which a deadlock needed, whatever the timing of the machine, as long as thread A reaches the static class
/// within the hold.
/// </para>
/// <para>
/// Exit codes: 0 both threads ended; 1 a thread threw (its exception on the standard error); 2 wrong arguments; 3 with
/// the schedule <c>held</c>, thread B did not enter its first read of the provider within 20 s (the object was read
/// before, so the process does not test what it should). The 20 s are a third of the time <c>ColdStartTests</c> gives a child,
/// so that this exit reaches the test rather than being taken for a deadlock.
/// </para>
/// </remarks>
internal static class Program
{
    private const string Name = "ISS";
    private const string Line1 = "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054";
    private const string Line2 = "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703";
    // Thread B enters the initializer within a few milliseconds of its start (a whole child takes 0.11 to 0.53 s); a third of
    // the 60 s ColdStartTests gives a child, so that exit 3 reaches the test before it kills the child
    private static readonly TimeSpan EnterTimeout = TimeSpan.FromSeconds(20);

    private static int Main(string[] args)
    {
        // #680: the library on a MemoryDataProvider set as the global provider, which the test process never swaps (#631)
        if (args.Length == 2 && args[1] == "memory-provider")
        {
            return MemoryProviderChild.Run(args[0]);
        }

        // #664: the element conversions and the two-body propagation read nothing from the provider under the SpiceApi lock
        if (args.Length == 2 && args[1] == "conversions-lock")
        {
            return ConversionsLockChild.Run(args[0]);
        }

        // The static objects of Barycenters, PlanetsAndMoons and Stars resolve their data at first read, retried on failure
        if (args.Length == 2 && args[1] == "static-bodies-memory")
        {
            return StaticBodiesChild.RunMemory();
        }

        if (args.Length == 2 && args[1] == "static-bodies-spice")
        {
            return StaticBodiesChild.RunSpice(args[0]);
        }

        if (args.Length == 2 && args[1] == "static-bodies-switch")
        {
            return StaticBodiesChild.RunSwitch(args[0]);
        }

        if (args.Length == 2 && args[1] == "static-bodies-before-kernels")
        {
            return StaticBodiesChild.RunBeforeKernels(args[0]);
        }

        // The provider a static frame and a frame built by name read, and the unknown frames of a memory provider (R25 of #668)
        if (args.Length == 2 && args[1] == "static-frames-provider")
        {
            return FrameProviderChild.Run();
        }

        // The reads in the frame of a site from the kernels while another thread unloads its frame kernel (#983)
        if (args.Length == 3 && args[1] == "frame-decision-lock" && int.TryParse(args[2], out int frameDecisionMilliseconds))
        {
            return FrameDecisionLockChild.Run(args[0], frameDecisionMilliseconds);
        }

        // The read replicas of CSPICE, alone in the process: their number is a setting of the process (#966)
        if (args.Length == 3 && args[1] == "read-replicas" && int.TryParse(args[2], out int replicaMilliseconds))
        {
            return ReadReplicasChild.Run(args[0], replicaMilliseconds);
        }

        // The memory a frame retains after its reads, alone in the process (#541)
        if (args.Length == 2 && args[1] == "frame-memory")
        {
            return FrameMemoryChild.Run(args[0]);
        }


        // #617: the CCSDS writers in the local time zone the parent sets through TZ
        if (args.Length == 3 && args[1] == "ccsds-local-time")
        {
            return CcsdsLocalTimeChild.Run(args[2]);
        }

        // No kernel loaded: the field of a geomagnetic model reads no data provider, its frame does (#1001)
        if (args.Length == 3 && args[1] == "geomagnetic-without-kernels")
        {
            return GeomagneticWithoutKernels(args[2]);
        }

        // Before the schedule check and before any kernel is loaded: the text of a TLE is checked before any SPICE read
        if (args.Length == 2 && args[1] == "tle-text")
        {
            return CheckTleTextWithoutKernels();
        }

        // No kernel loaded and no native call before: the two-body call is the first native call of the process (#714)
        if (args.Length == 2 && args[1] is "two-body-first-propagate" or "two-body-first-conic")
        {
            return CheckTwoBodyAsFirstNativeCall(args[1] == "two-body-first-propagate");
        }

        // SPICE's errors reach the caller through the exceptions only: nothing on the standard output (#727)
        if (args.Length == 2 && args[1] == "spice-errors-silent")
        {
            return CheckSpiceErrorsSilent(args[0]);
        }

        // Before any kernel is loaded: a TLE read before its kernels throws SPICE's error, and works once they are loaded
        if (args.Length == 2 && args[1] == "tle-before-kernels")
        {
            return CheckTleBeforeKernels(args[0]);
        }

        if (args.Length < 3 || args[2] is not ("race" or "held") || (args[2] == "held") != (args.Length == 4))
        {
            return Usage();
        }

        int holdMilliseconds = 0;
        if (args[2] == "held" && (!int.TryParse(args[3], out holdMilliseconds) || holdMilliseconds < 0))
        {
            return Usage();
        }

        // Before anything reads a body, so that every body of the process reads through it
        var provider = new HoldingDataProvider(holdMilliseconds);
        if (args[2] == "held")
        {
            Configuration.Instance.SetDataProvider(provider);
        }

        SpiceApi.Instance.LoadKernels(new DirectoryInfo(args[0]));
        var epoch = new Time(2021, 1, 20, 18, 0, 0, TimeScale.UTC);

        Action threadA;
        Action threadB;
        switch (args[1])
        {
            case "direct":
                threadA = () => SpiceApi.Instance.ConvertTleToStateVector(Name, Line1, Line2, epoch);
                threadB = ReadEarthBody;
                break;
            case "tle":
                var tle = new Tle(Name, Line1, Line2);
                threadA = () => tle.ToStateVector(epoch);
                threadB = ReadEarthBody;
                break;
            case "lagrange":
                threadA = () => SpiceApi.Instance.ReadEphemeris(epoch, 391, 399, Frame.ICRF, Aberration.None);
                threadB = ReadEarthBarycenter;
                break;
            case "lagrange-window":
                var window = new Window(epoch, epoch.AddSeconds(60.0));
                threadA = () => SpiceApi.Instance.ReadEphemeris(window, 391, 399, Frame.ICRF, Aberration.None, TimeSpan.FromSeconds(30.0));
                threadB = ReadEarthBarycenter;
                break;
            case "noto":
                threadA = () => ExpectMissingData(() => SpiceApi.Instance.ReadEphemeris(epoch, 398989, 399, Frame.ICRF, Aberration.None));
                threadB = ReadEarthBarycenter;
                break;
            default:
                return Usage();
        }

        using var barrier = new Barrier(2);
        bool held = args[2] == "held";
        int exitCode = 0;
        var elapsedA = TimeSpan.Zero;
        var elapsedB = TimeSpan.Zero;
        var total = Stopwatch.StartNew();

        var a = new Thread(() =>
        {
            if (held)
            {
                if (!provider.Entered.Wait(EnterTimeout))
                {
                    Console.Error.WriteLine("Thread B did not enter its first read of the provider: the object was read before.");
                    Interlocked.CompareExchange(ref exitCode, 3, 0);
                    return;
                }
            }
            else
            {
                barrier.SignalAndWait();
            }

            elapsedA = Run("A", threadA, ref exitCode);
        });
        var b = new Thread(() =>
        {
            if (held)
            {
                HoldingDataProvider.HoldsThisThread = true;
            }
            else
            {
                barrier.SignalAndWait();
            }

            elapsedB = Run("B", threadB, ref exitCode);
        });

        a.Start();
        b.Start();
        a.Join();
        b.Join();
        Console.WriteLine(
            $"{args[1]} {args[2]} exit {exitCode} A {elapsedA.TotalMilliseconds:F1} ms B {elapsedB.TotalMilliseconds:F1} ms total {total.Elapsed.TotalMilliseconds:F1} ms");
        return exitCode;
    }

    private static TimeSpan Run(string thread, Action action, ref int exitCode)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            action();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Thread {thread} threw: {e}");
            Interlocked.CompareExchange(ref exitCode, 1, 0);
        }

        return watch.Elapsed;
    }

    // The outcome of thread A in the mode noto (#762): the kernels hold no SPK of NOTO, so the read ends with SPICE's
    // missing-data error (SPKINSUFFDATA, a SpiceException); a read that returns or throws anything else is a failure
    private static void ExpectMissingData(Action read)
    {
        try
        {
            read();
        }
        catch (IO.Astrodynamics.Exceptions.SpiceException e) when (e.ShortMessage == "SPICE(SPKINSUFFDATA)")
        {
            return;
        }

        throw new InvalidOperationException("The read from NOTO returned: the kernels of the child hold no SPK of NOTO.");
    }

    private static int Usage()
    {
        Console.Error.WriteLine("Usage: <kernel directory> <direct|tle|lagrange|lagrange-window|noto> <race|held> [hold in ms, for held], " +
                                "or <kernel directory> memory-provider|conversions-lock|static-bodies-memory|static-bodies-spice|tle-text|two-body-first-propagate|two-body-first-conic");
        return 2;
    }

    /// <summary>
    /// The mode <c>tle-text</c> (#675): with no kernel loaded, each malformed TLE throws the error of its text, which the
    /// constructor checks before it builds its Earth. Writes nothing on the standard output, where CSPICE prints the
    /// banner of a failed read; a mismatch is written on the standard error and exits 1.
    /// </summary>
    // The bound of the instants of Sgp4ReferenceTests (InstantPosition, m per component: twice the worst over Linux x64,
    // Windows x64 and macOS arm64, CI run 42490199772)
    private const double InstantPosition = 7.2e-4;

    // #711. A TLE read before the kernels are loaded: the native Earth's GM read fails (BODY399_GM), and before the fix the
    // state read threw "SGP4 failed ... zero state" while the epoch read returned the epoch getelm_c never wrote, which the
    // TLE cached for its life, so that the same instance kept throwing once the kernels were loaded (measured on 46e6975).
    // Now the read throws SPICE's message, nothing is cached, and once the kernels are loaded the same instance gives the
    // state of tools/sgp4_reference (Vallado's SGP4, sgp4 2.27) at a sample of Data/Sgp4Reference within the bound of
    // Sgp4ReferenceTests, bit for bit the state of a fresh instance
    private static int CheckTleBeforeKernels(string kernels)
    {
        var reference = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(kernels, "..", "Sgp4Reference", "sgp4_reference.json")))
            .RootElement.GetProperty("instants")[1];
        string line1 = reference.GetProperty("line1").GetString(), line2 = reference.GetProperty("line2").GetString();
        var sample = reference.GetProperty("samples")[24];
        var epoch = new Time(DateTime.ParseExact(sample.GetProperty("utc").GetString(), "yyyy-MM-ddTHH:mm:ss.fffffff",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal), TimeScale.UTC);
        var tle = new Tle(Name, line1, line2);

        // R21 of #668: the TLE reads no kernel when it is built, its fields, MeanMeanMotion (the field in rad/s, decision 111)
        // and ToOmm (MEAN_MOTION the field) read none, and MeanSemiMajorAxis throws naming BODY399_GM, keeping nothing
        int failures = CheckTleFieldsWithoutKernels(tle, line1, line2);
        failures += Expect<InvalidOperationException>("mean semi-major axis before the kernels", () => tle.MeanSemiMajorAxis,
            e => e.Message.Contains("BODY399_GM", StringComparison.Ordinal));

        failures += Expect<SpiceException>("state before the kernels", () =>
            {
                tle.ToStateVector(epoch);
                return tle;
            },
            e => e.Message.Contains("BODY399_GM", StringComparison.Ordinal));

        SpiceApi.Instance.LoadKernels(new DirectoryInfo(kernels));
        var reused = tle.ToStateVector(epoch).ToStateVector();
        var fresh = new Tle(Name, line1, line2).ToStateVector(epoch).ToStateVector();
        var r = sample.GetProperty("r_km");
        var expected = new IO.Astrodynamics.Math.Vector3(r[0].GetDouble(), r[1].GetDouble(), r[2].GetDouble()) * 1e3;
        var delta = reused.Position - expected;
        double worst = System.Math.Max(System.Math.Abs(delta.X), System.Math.Max(System.Math.Abs(delta.Y), System.Math.Abs(delta.Z)));
        Console.WriteLine($"MEASURE #711 TLE read before its kernels, then after: largest position component from sgp4 2.27 {worst:E3} m");
        if (!(worst <= InstantPosition))
        {
            Console.Error.WriteLine($"the reused TLE is {worst:E3} m from the reference");
            failures++;
        }

        if (reused.Position != fresh.Position || reused.Velocity != fresh.Velocity)
        {
            Console.Error.WriteLine($"the reused TLE differs from a fresh one ({reused.Position} against {fresh.Position})");
            failures++;
        }

        // The same instance once the kernels are loaded: a = ∛(GM/n²) of the kernel GM, bit for bit a fresh TLE's
        double n = tle.MeanMeanMotion;
        double expectedAxis = System.Math.Cbrt(new CelestialBody(399).GM / (n * n));
        if (BitConverter.DoubleToInt64Bits(tle.MeanSemiMajorAxis) != BitConverter.DoubleToInt64Bits(expectedAxis)
            || BitConverter.DoubleToInt64Bits(new Tle(Name, line1, line2).MeanSemiMajorAxis) != BitConverter.DoubleToInt64Bits(expectedAxis))
        {
            Console.Error.WriteLine($"the mean semi-major axis after the kernels is {tle.MeanSemiMajorAxis:R}, expected {expectedAxis:R}");
            failures++;
        }

        if (!tle.ToString().Contains("Mean Semi-Major Axis", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("ToString after the kernels does not print the mean semi-major axis");
            failures++;
        }

        return failures == 0 ? 0 : 1;
    }

    // The members of a TLE that read no kernel, checked before any is loaded: the catalog number, the mean motion of the
    // field in rad/s, ToOmm with the field's MEAN_MOTION, and ToString without the semi-major axis
    private static int CheckTleFieldsWithoutKernels(Tle tle, string line1, string line2)
    {
        int failures = 0;
        var field = double.Parse(line2.Substring(52, 11), System.Globalization.CultureInfo.InvariantCulture);
        if (tle.NoradCatalogId != NoradCatalogNumber.Parse(line1.Substring(2, 5)))
        {
            Console.Error.WriteLine($"NoradCatalogId {tle.NoradCatalogId} before the kernels");
            failures++;
        }

        if (BitConverter.DoubleToInt64Bits(tle.MeanMeanMotion) != BitConverter.DoubleToInt64Bits(field * Constants.TwoPi / 86400.0))
        {
            Console.Error.WriteLine($"MeanMeanMotion {tle.MeanMeanMotion:R} before the kernels");
            failures++;
        }

        try
        {
            var meanMotion = tle.ToOmm().Data.MeanElements.MeanMotion;
            if (meanMotion != field)
            {
                Console.Error.WriteLine($"ToOmm MEAN_MOTION {meanMotion:R} before the kernels, expected {field:R}");
                failures++;
            }

            if (tle.ToString().Contains("Semi-Major", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("ToString before the kernels prints a semi-major axis");
                failures++;
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"ToOmm or ToString before the kernels: {e.GetType().Name}: {e.Message}");
            failures++;
        }

        return failures;
    }

    // The field at a position, at coordinates and the dipole without kernels; the Earth's frame then throws the provider's
    // error (#1001)
    private static int GeomagneticWithoutKernels(string table)
    {
        var model = IO.Astrodynamics.Physics.GeomagneticModel.Load(table);
        var epoch = new IO.Astrodynamics.TimeSystem.Time(2025, 1, 1, IO.Astrodynamics.TimeSystem.TimeScale.UTC);
        var atPosition = model.GetField(new IO.Astrodynamics.Math.Vector3(7000000.0, 0.0, 0.0), epoch);
        var atCoordinates = model.GetField(new IO.Astrodynamics.Coordinates.Planetodetic(0.1, 0.8, 100.0), epoch);
        var dipole = model.GetDipole(epoch);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"MEASURE #1001 without kernels: |B| {atPosition.Magnitude:R} T, {atCoordinates.Magnitude:R} T, B0 {dipole.ReferenceField:R} T"));
        try
        {
            _ = atPosition.Frame;
            Console.Error.WriteLine("The Earth's frame was read without kernels.");
            return 1;
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    private static int CheckTleTextWithoutKernels()
    {
        // The checksum of line 1 is 4; 0 here
        string badChecksum = Line1.Substring(0, 68) + "0";
        string shortLine1 = Line1.Substring(0, 68);
        // Another catalog number in line 2, its checksum corrected (the digit 4 replaced by 5 adds 1)
        string otherNorad = "2 25545" + Line2.Substring(7, 61) + (char)('0' + (Line2[68] - '0' + 1) % 10);

        // ArgumentException naming the line, with the TleFormatException of the text (R21 of #668)
        int failures = 0;
        failures += Expect<ArgumentException>("checksum", () => new Tle(Name, badChecksum, Line2),
            e => e.Message.StartsWith("Checksum validation failed for TLE line 1", StringComparison.Ordinal)
                 && e.ParamName == "line1" && e.InnerException is TleFormatException { Line: 1, Column: 69 });
        failures += Expect<ArgumentException>("length", () => new Tle(Name, shortLine1, Line2),
            e => e.Message.StartsWith("TLE line 1 must be exactly 69 characters", StringComparison.Ordinal)
                 && e.ParamName == "line1" && e.InnerException is TleFormatException { Line: 1, Column: 69 });
        failures += Expect<ArgumentException>("catalog number", () => new Tle(Name, Line1, otherNorad),
            e => e.Message.StartsWith("NORAD catalog numbers differ", StringComparison.Ordinal)
                 && e.ParamName == "line2" && e.InnerException is TleFormatException { Line: 2, Column: 3 });
        failures += Expect<ArgumentException>("epoch", () => new Tle(Name, "1 25544U 98067A   21400.53488036  .00016717  00000-0  10270-3 0  9056", Line2),
            e => e.ParamName == "line1" && e.InnerException is TleFormatException { Line: 1, Column: 19 });
        failures += Expect<ArgumentException>("null line 1", () => new Tle(Name, null, Line2),
            e => e.ParamName == "line1");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// The modes <c>two-body-first-propagate</c> and <c>two-body-first-conic</c> (#714): with no kernel loaded, about a body
    /// built from custom parameters (no SPICE read), <see cref="SpiceApi.Propagate2Bodies(StateVector, double, TimeSpan)"/> or
    /// <see cref="SpiceApi.ConvertStateVectorToConicOrbitalElement(StateVector, double)"/> of a zero velocity is the first
    /// native call of the process. It throws SPICE's error (prop2b.c: SPICE(ZEROVELOCITY), with no long message; oscelt.c:
    /// "Zero vector for input velocity vector."). Before, the proxy activated no error management: SPICE's default action,
    /// ABORT, printed the error and ended the process with exit code 1.
    /// </summary>
    private static int CheckTwoBodyAsFirstNativeCall(bool propagate)
    {
        var sv = new StateVector(new IO.Astrodynamics.Math.Vector3(7.0e6, 0.0, 0.0), IO.Astrodynamics.Math.Vector3.Zero, new CustomEarth(),
            Time.J2000Tdb, Frame.ICRF);
        const double gm = 3.986004418e14;
        return propagate
            ? Expect<SpiceException>("Propagate2Bodies", () => SpiceApi.Instance.Propagate2Bodies(sv, gm, TimeSpan.FromSeconds(60.0)),
                e => e.Message.EndsWith(": SPICE(ZEROVELOCITY)", StringComparison.Ordinal))
            : Expect<SpiceException>("ConvertStateVectorToConicOrbitalElement",
                () => SpiceApi.Instance.ConvertStateVectorToConicOrbitalElement(sv, gm),
                e => e.Message.EndsWith(": Zero vector for input velocity vector.", StringComparison.Ordinal));
    }

    // A body from custom parameters, which reads nothing from SPICE
    private sealed class CustomEarth() : CelestialBody(399, "IOA_714_EARTH", 5.972e24);

    /// <summary>
    /// The mode <c>spice-errors-silent</c> (#727): with the kernels loaded, three calls that SPICE fails, each throwing
    /// <see cref="InvalidOperationException"/> with SPICE's message (checked here): a read past de440s, a CSPICE window search
    /// past it, and an orientation read without a CK. The test checks that the standard output is empty: before, the native
    /// layer left SPICE's error output on (<c>errprt_c</c> not set), so that SPICE printed the banner of each error there,
    /// besides the message the exception carries.
    /// </summary>
    private static int CheckSpiceErrorsSilent(string kernels)
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo(kernels));
        var past = new Time(2160, 3, 1, 0, 0, 0, TimeScale.TDB);
        int failures = 0;
        failures += Expect<SpiceException>("ReadEphemeris", () => SpiceApi.Instance.ReadEphemeris(past, 399, 301, Frame.ICRF, Aberration.None),
            e => e.Message.Contains("Insufficient ephemeris data", StringComparison.Ordinal));
        failures += Expect<SpiceException>("FindWindowsOnDistanceConstraint", () => SpiceApi.Instance.FindWindowsOnDistanceConstraint(
                new Window(past, past.AddDays(9.0)), 399, 301, RelationalOperator.GreaterThan, 4.0e8, Aberration.None, TimeSpan.FromDays(1.0)),
            e => e.Message.Contains("Insufficient ephemeris data", StringComparison.Ordinal));
        failures += Expect<SpiceException>("ReadOrientation", () => SpiceApi.Instance.ReadOrientation(
                new Window(Time.J2000Tdb, Time.J2000Tdb.AddSeconds(10.0)), -727, TimeSpan.Zero, Frame.ICRF, TimeSpan.FromSeconds(1.0)),
            e => e.Message.Length > 0);
        return failures == 0 ? 0 : 1;
    }

    private static int Expect<TException>(string label, Func<object> create, Func<TException, bool> matches)
        where TException : Exception
    {
        try
        {
            create();
            Console.Error.WriteLine($"{label}: no exception");
            return 1;
        }
        catch (Exception e) when (e.GetType() == typeof(TException) && matches((TException)e))
        {
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"{label}: {e.GetType().Name}: {e.Message}");
            return 1;
        }
    }

    // The first reads of the static classes, each in a method of its own, compiled when thread B calls it. Their objects
    // read the provider at the first read of a provider-backed member (second round of #668), so thread B reads one: the
    // GM, through the provider, as the type initializer read it before
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadEarthBody() => GC.KeepAlive(PlanetsAndMoons.EarthBody.GM);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadEarthBarycenter() => GC.KeepAlive(Barycenters.EarthBarycenter.GM);

    /// <summary>
    /// <see cref="SpiceDataProvider"/>, which holds the thread that set <see cref="HoldsThisThread"/> at its first read of
    /// a body, once, after it has set <see cref="Entered"/>.
    /// </summary>
    private sealed class HoldingDataProvider(int holdMilliseconds) : IDataProvider
    {
        private readonly IDataProvider _inner = new SpiceDataProvider();

        [ThreadStatic] internal static bool HoldsThisThread;

        internal ManualResetEventSlim Entered { get; } = new(false);

        public StateOrientation FrameTransformationToIcrf(in Time date, Frame source) =>
            _inner.FrameTransformationToIcrf(date, source);

        public StateVector GetEphemeris(in Time date, ILocalizable target, ILocalizable observer, Frame frame,
            Aberration aberration) => _inner.GetEphemeris(date, target, observer, frame, aberration);

        public CelestialBodyInfo GetCelestialBodyInfo(int naifId)
        {
            if (HoldsThisThread && !Entered.IsSet)
            {
                Entered.Set();
                Thread.Sleep(holdMilliseconds);
            }

            return _inner.GetCelestialBodyInfo(naifId);
        }
    }
}
