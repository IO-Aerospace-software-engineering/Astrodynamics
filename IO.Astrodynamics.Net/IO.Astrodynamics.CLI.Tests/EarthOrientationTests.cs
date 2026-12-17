// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System.Globalization;
using System.Text.Json;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.CLI.Cli;
using IO.Astrodynamics.CLI.Commands;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Tests;
using IO.Astrodynamics.TimeSystem;
using Xunit.Abstractions;

namespace IO.Astrodynamics.CLI.Tests;

/// <summary>
/// The tests that give the tool Earth orientation parameters (#994): the parameters of the process, set by a run and
/// cleared at its end, and the environment variable <c>ASTRO_EOP</c>, so they run alone, no other test of the process
/// beside them.
/// </summary>
[CollectionDefinition(nameof(EarthOrientationCollection), DisableParallelization = true)]
public class EarthOrientationCollection;

/// <summary>
/// <c>--eop &lt;file&gt;</c>, and the file of <c>ASTRO_EOP</c> by default (#994, choice H of the design PR #1007): the Earth's
/// body-fixed frame of <c>celestial-body-info</c>, <c>sub-point</c>, <c>orientation</c> and <c>propagate</c> is the ITRS of
/// the IERS file instead of SPICE's ITRF93; a frame named on the command line keeps its name's meaning (<c>--frame ITRF93</c>
/// SPICE's, <c>ITRS</c> refused); a file missing or not of the format is an input error (exit code 2); without either the
/// output is byte for byte that of before. The references: SPICE's states, turned by the library's
/// <see cref="ItrsFrame"/> of the same file, the frozen excerpt of <c>IO.Astrodynamics.Tests/Data/Eop</c> (2016-12-01 to
/// 2017-01-31), at an epoch the binary PCK of <c>Data</c> covers too (to 2023-05-12), away from the leap second of
/// 2016-12-31.
/// </summary>
[Collection(nameof(EarthOrientationCollection))]
public class EarthOrientationTests
{
    private const string EopFile = "Eop/finals2000A_2016-12_2017-01.all";

    private static readonly Time At = new(2017, 1, 15, 0, 0, 0, TimeScale.TDB);

    private readonly ITestOutputHelper _output;

    public EarthOrientationTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static ItrsFrame Itrs() => new(IersEarthOrientationParameters.Load(EopFile));

    private static void AssertNoSetting() => Assert.Null(IO.Astrodynamics.Configuration.Instance.EarthOrientationParameters);

    /// <summary>
    /// celestial-body-info 399 names the ITRS as the fixed frame with --eop, in text and json, every other line as without
    /// it; the Moon's information does not change; the next run without the option is that of before, the setting cleared.
    /// </summary>
    [Fact]
    public void CelestialBodyInfo_WithEop_NamesTheItrs()
    {
        using (Configuration.Lock())
        {
            var without = CliRun.Ok("celestial-body-info", "399", "-K", "Data");
            var with = CliRun.Ok("celestial-body-info", "399", "-K", "Data", "--eop", EopFile);
            AssertNoSetting();

            Assert.Equal("ITRF93", ToStringLines.Value(without, "Fixed frame :"));
            Assert.Equal("ITRS", ToStringLines.Value(with, "Fixed frame :"));
            var withoutLines = without.Split(Environment.NewLine);
            var withLines = with.Split(Environment.NewLine);
            Assert.Equal(withoutLines.Length, withLines.Length);
            for (int i = 0; i < withLines.Length; i++)
            {
                Assert.Equal(withoutLines[i].Replace("ITRF93", "ITRS  ", StringComparison.Ordinal), withLines[i]);
            }

            var json = JsonDocument.Parse(CliRun.Ok("celestial-body-info", "EARTH", "-K", "Data", "--format", "json", "--eop", EopFile)).RootElement;
            Assert.Equal("ITRS", json.GetProperty("fixed_frame").GetString());

            Assert.Equal(CliRun.Ok("celestial-body-info", "MOON", "-K", "Data"), CliRun.Ok("celestial-body-info", "MOON", "-K", "Data", "--eop", EopFile));
            Assert.Equal(without, CliRun.Ok("celestial-body-info", "399", "-K", "Data"));
            AssertNoSetting();
        }
    }

    /// <summary>
    /// ASTRO_EOP gives the file when --eop does not; --eop wins over it (a missing file of the variable is not read); a
    /// blank variable gives none; a missing file of the variable is the input error naming ASTRO_EOP.
    /// </summary>
    [Fact]
    public void AstroEop_IsTheDefaultOfEop()
    {
        using (Configuration.Lock())
        {
            var previous = Environment.GetEnvironmentVariable(CliEarthOrientation.EnvironmentVariable);
            var missing = Path.GetFullPath("missing-finals2000A.all");
            try
            {
                Environment.SetEnvironmentVariable(CliEarthOrientation.EnvironmentVariable, EopFile);
                Assert.Equal("ITRS", ToStringLines.Value(CliRun.Ok("celestial-body-info", "399", "-K", "Data"), "Fixed frame :"));
                Assert.Equal((EopFile, "ASTRO_EOP"), CliEarthOrientation.File(null));

                Environment.SetEnvironmentVariable(CliEarthOrientation.EnvironmentVariable, missing);
                Assert.Equal("ITRS", ToStringLines.Value(CliRun.Ok("celestial-body-info", "399", "-K", "Data", "--eop", EopFile), "Fixed frame :"));
                Assert.Equal(
                    $"Error: ASTRO_EOP: the Earth orientation parameters file {missing} does not exist.{Environment.NewLine}",
                    CliRun.Fails(2, "celestial-body-info", "399", "-K", "Data"));

                Environment.SetEnvironmentVariable(CliEarthOrientation.EnvironmentVariable, "  ");
                Assert.Equal("ITRF93", ToStringLines.Value(CliRun.Ok("celestial-body-info", "399", "-K", "Data"), "Fixed frame :"));
                Assert.Null(CliEarthOrientation.File(" ").Path);
            }
            finally
            {
                Environment.SetEnvironmentVariable(CliEarthOrientation.EnvironmentVariable, previous);
            }

            AssertNoSetting();
        }
    }

    /// <summary>
    /// A file that does not exist and a file that does not hold a series of the format (the library's
    /// <see cref="FormatException"/>, which <see cref="IersEarthOrientationParameters.TryLoad"/> answers false) are input
    /// errors of every command that takes --eop, exit code 2, one line naming --eop and the file, checked before the
    /// kernels are loaded.
    /// </summary>
    [Theory]
    [InlineData("celestial-body-info", "399")]
    [InlineData("sub-point", "301", "399", "--epoch", "0.0")]
    [InlineData("orientation", "399", "--begin", "0.0", "--end", "60.0", "--step", "60s")]
    [InlineData("propagate", "EOP994", "--output", "EOP994", "--from", "state", "--orbit", "6800000.0 0.0 0.0 0.0 8000.0 0.0", "--center", "399",
        "--epoch", "0.0", "--frame", "ICRF", "--begin", "0.0", "--end", "60.0")]
    public void AMissingOrMalformedFile_IsAnInputError(params string[] command)
    {
        using (Configuration.Lock())
        {
            var missing = Path.GetFullPath("missing-finals2000A.all");
            Assert.Equal($"Error: --eop: the Earth orientation parameters file {missing} does not exist.{Environment.NewLine}",
                CliRun.Fails(2, [.. command, "-K", "Data", "--eop", missing]));

            var malformed = Path.Combine(Directory.CreateTempSubdirectory("eop994-").FullName, "finals2000A.all");
            try
            {
                File.WriteAllText(malformed, "Not a series of Earth orientation parameters\n");
                Assert.False(IersEarthOrientationParameters.TryLoad(malformed, out _));
                var fromLibrary = Assert.Throws<FormatException>(() => IersEarthOrientationParameters.Load(malformed));
                Assert.Equal(
                    $"Error: --eop: {malformed} is not an IERS finals2000A file of Earth orientation parameters: {CliContext.OneLine(fromLibrary.Message)}{Environment.NewLine}",
                    CliRun.Fails(2, [.. command, "-K", "Data", "--eop", malformed]));
                Assert.False(Directory.Exists("EOP994"));

                // A file that exists but cannot be read, held without sharing: an input error too, not exit code 1
                File.Copy(EopFile, malformed, overwrite: true);
                using (new FileStream(malformed, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    var error = CliRun.Fails(2, [.. command, "-K", "Data", "--eop", malformed]);
                    Assert.StartsWith($"Error: --eop: the Earth orientation parameters file {malformed} cannot be read: ", error);
                }
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(malformed)!, true);
            }

            AssertNoSetting();
        }
    }

    /// <summary>
    /// sub-point with --eop: the Moon's sub-point on the Earth is SPICE's position of the Moon turned into the ITRS by the
    /// library's <see cref="ItrsFrame"/> of the file, in planetocentric (CSPICE <c>reclat_c</c>'s,
    /// <see cref="ReclatReference"/>) and planetodetic coordinates; it moves from the ITRF93 sub-point of the run without the
    /// option by the angle the ITRS and SPICE's ITRF93 make on that direction (about 4e-8 rad, 27 cm at most on the ground,
    /// M1 of the design), and the run without the option is the ITRF93 one, as before.
    /// </summary>
    [Fact]
    public void SubPoint_WithEop_IsInTheItrs()
    {
        using (Configuration.Lock())
        {
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var earth = new CelestialBody(399);
            var epoch = At.ToString();
            var inIcrf = SpiceApi.Instance.ReadEphemeris(At, 399, 301, Frames.Frame.ICRF, Aberration.None);
            var inItrs = inIcrf.ToFrame(Itrs()).Position;
            var inItrf93 = SpiceApi.Instance.ReadEphemeris(At, 399, 301, Frames.Frame.ITRF93, Aberration.None).Position;

            Planetocentric Read(params string[] options)
            {
                var json = JsonDocument.Parse(CliRun.Ok(["sub-point", "301", "399", "-K", "Data", "--epoch", epoch, "--format", "json", .. options])).RootElement;
                return new Planetocentric(json.GetProperty("longitude_rad").GetDouble(), json.GetProperty("latitude_rad").GetDouble(),
                    json.GetProperty("radius_m").GetDouble());
            }

            var itrs = Read("--eop", EopFile);
            var itrf93 = Read();
            AssertNoSetting();

            // The ITRS sub-point against the library's ITRS of the file
            var expected = ReclatReference.Of(inItrs);
            var angle = Angle(itrs.ToCartesianCoordinates(), expected.ToCartesianCoordinates());
            var radius = System.Math.Abs(itrs.Radius - expected.Radius) / expected.Radius;
            _output.WriteLine($"MEASURE #994 SubPoint_WithEop_IsInTheItrs: CLI ITRS sub-point to the library's ITRS {angle:E2} rad, radius {radius:E2} relative");
            // The same computation, 0 measured on Linux: 1e-15 a bound meanwhile, to be set from the three platforms (twice the worst)
            Assert.True(angle <= 1e-15, $"{angle:E2} rad");
            Assert.True(radius <= 1e-15, $"{radius:E2} relative");

            // The ITRF93 sub-point of the run without the option against SPICE's ITRF93 position: the same as before
            var itrf93Expected = ReclatReference.Of(inItrf93);
            var itrf93Angle = Angle(itrf93.ToCartesianCoordinates(), itrf93Expected.ToCartesianCoordinates());
            _output.WriteLine($"MEASURE #994 SubPoint_WithEop_IsInTheItrs: CLI ITRF93 sub-point to SPICE's ITRF93 {itrf93Angle:E2} rad");
            Assert.True(itrf93Angle <= 1e-15, $"{itrf93Angle:E2} rad");

            // The move between the two runs is the angle the two frames make on the direction of the Moon
            var move = Angle(itrs.ToCartesianCoordinates(), itrf93.ToCartesianCoordinates());
            var frames = Angle(inItrs, inItrf93);
            _output.WriteLine(
                $"MEASURE #994 SubPoint_WithEop_IsInTheItrs: move of the sub-point {move:E3} rad ({move * earth.EquatorialRadius:E3} m at the equatorial radius), angle of the frames on the direction {frames:E3} rad, difference {System.Math.Abs(move - frames):E2} rad");
            Assert.InRange(move * earth.EquatorialRadius, 0.01, 0.30);
            // 9.05e-17 rad on Linux, the rounding of the planetocentric round trip: 1e-15 a bound meanwhile, to be set from
            // the three platforms (twice the worst)
            Assert.True(System.Math.Abs(move - frames) <= 1e-15, $"{System.Math.Abs(move - frames):E2} rad");

            // The geodetic coordinates: those of the library's ITRS sub-point on the Earth's ellipsoid
            var json = JsonDocument.Parse(CliRun.Ok("sub-point", "301", "399", "-K", "Data", "--epoch", epoch, "--format", "json", "--as", "planetodetic",
                "--eop", EopFile)).RootElement;
            var geodetic = expected.ToPlanetodetic(earth);
            var dLongitude = System.Math.Abs(json.GetProperty("longitude_rad").GetDouble() - geodetic.Longitude);
            var dLatitude = System.Math.Abs(json.GetProperty("latitude_rad").GetDouble() - geodetic.Latitude);
            var dAltitude = System.Math.Abs(json.GetProperty("altitude_m").GetDouble() - geodetic.Altitude);
            _output.WriteLine(
                $"MEASURE #994 SubPoint_WithEop_IsInTheItrs: CLI ITRS planetodetic to the library's: longitude {dLongitude:E2} rad, latitude {dLatitude:E2} rad, altitude {dAltitude:E2} m");
            // The same computation, 0 measured on Linux: bounds meanwhile, to be set from the three platforms (twice the worst)
            Assert.True(dLongitude <= 1e-15, $"{dLongitude:E2} rad");
            Assert.True(dLatitude <= 1e-15, $"{dLatitude:E2} rad");
            Assert.True(dAltitude <= 1e-6, $"{dAltitude:E2} m");

            // Without the option: the output of before, bit for bit SPICE's ITRF93 read by the run that preceded
            Assert.Equal(CliRun.Ok("sub-point", "301", "399", "-K", "Data", "--epoch", epoch), $"{itrf93}{Environment.NewLine}");
            AssertNoSetting();
        }
    }

    /// <summary>
    /// orientation 399 with --eop is the rotation from ICRF to the library's ITRS of the file, about 4e-8 rad from SPICE's
    /// ITRF93 of the run without it; --frame ITRF93 stays SPICE's ITRF93 with --eop, byte for byte, and --frame ITRS stays
    /// refused, a name carrying no parameters.
    /// </summary>
    [Fact]
    public void Orientation_WithEop_IsTheItrs_AndFrameNamesKeepTheirMeaning()
    {
        using (Configuration.Lock())
        {
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            string[] Orientation(string body, params string[] options) =>
                ["orientation", body, "-K", "Data", "--begin", At.ToString(), "--end", At.AddSeconds(120.0).ToString(), "--step", "60s", .. options];

            var itrs = Rows(CliRun.Ok(Orientation("399", "--format", "csv", "--eop", EopFile)));
            var itrf93 = Rows(CliRun.Ok(Orientation("399", "--format", "csv")));
            AssertNoSetting();
            Assert.Equal(3, itrs.Count);
            var frame = Itrs();
            for (int i = 0; i < itrs.Count; i++)
            {
                var expected = Frames.Frame.ICRF.ToFrame(frame, At.AddSeconds(60.0 * i));
                var angle = RotationAngle(expected.Rotation, itrs[i].Rotation);
                var rate = (itrs[i].AngularVelocity - expected.AngularVelocity).Magnitude();
                var fromItrf93 = RotationAngle(itrf93[i].Rotation, itrs[i].Rotation);
                _output.WriteLine(
                    $"MEASURE #994 Orientation_WithEop: epoch {i}: CLI ITRS to the library's ITRS {angle:E2} rad, angular velocity {rate:E2} rad/s; ITRS to the ITRF93 of the run without --eop {fromItrf93:E3} rad");
                // The same computation, 0 measured on Linux: 1e-15 a bound meanwhile, to be set from the three platforms (twice the worst)
                Assert.True(angle <= 1e-15, $"{angle:E2} rad");
                Assert.True(rate <= 1e-18, $"{rate:E2} rad/s");
                Assert.InRange(fromItrf93, 1e-9, 4.3e-8);
            }

            // The Earth's frame against the frame named ITRF93, SPICE's: the identity without --eop, the library's rotation
            // from SPICE's ITRF93 to the ITRS with it
            var named = Rows(CliRun.Ok(Orientation("399", "--frame", "ITRF93", "--format", "csv", "--eop", EopFile)));
            Assert.All(Rows(CliRun.Ok(Orientation("399", "--frame", "ITRF93", "--format", "csv"))),
                x => Assert.Equal(0.0, RotationAngle(Quaternion.Identity, x.Rotation), 1e-15));
            for (int i = 0; i < named.Count; i++)
            {
                var expected = Frames.Frame.ITRF93.ToFrame(frame, At.AddSeconds(60.0 * i));
                var angle = RotationAngle(expected.Rotation, named[i].Rotation);
                var fromIdentity = RotationAngle(Quaternion.Identity, named[i].Rotation);
                _output.WriteLine(
                    $"MEASURE #994 Orientation_WithEop: epoch {i}: --frame ITRF93, CLI to the library's ITRF93 to ITRS {angle:E2} rad, rotation {fromIdentity:E3} rad");
                // The same computation, 0 measured on Linux: 1e-15 a bound meanwhile, to be set from the three platforms (twice the worst)
                Assert.True(angle <= 1e-15, $"{angle:E2} rad");
                Assert.InRange(fromIdentity, 1e-9, 4.3e-8);
            }

            Assert.Equal(CliRun.Ok(Orientation("301", "--frame", "ITRF93")), CliRun.Ok(Orientation("301", "--frame", "ITRF93", "--eop", EopFile)));
            Assert.Equal($"Error: --frame: 'ITRS' is not a frame of the library or of the loaded kernels.{Environment.NewLine}",
                CliRun.Fails(2, Orientation("301", "--frame", "ITRS", "--eop", EopFile)));
            AssertNoSetting();
        }
    }

    private static List<StateOrientation> Rows(string csv)
    {
        var lines = csv.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("epoch,frame,qw,qx,qy,qz,wx_rad_s,wy_rad_s,wz_rad_s", lines[0]);
        return lines.Skip(1).Select(line =>
        {
            var f = line.Split(',');
            double D(int i) => double.Parse(f[i], CultureInfo.InvariantCulture);
            return new StateOrientation(new Quaternion(D(2), D(3), D(4), D(5)), new Vector3(D(6), D(7), D(8)), At, Frames.Frame.ICRF);
        }).ToList();
    }

    // The angle between two vectors, atan2(|a x b|, a . b), exact near zero (an arc cosine resolves 1e-8 rad at best)
    private static double Angle(Vector3 a, Vector3 b) => System.Math.Atan2(a.Cross(b).Magnitude(), a.Dot(b));

    // The angle of the rotation between two orientations, whatever the sign of their quaternions: 2 atan2(|v|, |w|) of
    // q1* q2, exact near zero
    private static double RotationAngle(Quaternion q1, Quaternion q2)
    {
        var d = q1.Conjugate() * q2;
        return 2.0 * System.Math.Atan2(d.VectorPart.Magnitude(), System.Math.Abs(d.W));
    }

    /// <summary>
    /// propagate with --eop about the Earth (EGM2008 of degree 10, which reads the Earth's frame): its SPK at the window end
    /// is the library's run with the same file set, the same computation, to the reading of the type-9 SPK; it moves from
    /// the run without the option by what turning the geopotential from ITRF93 to the ITRS makes of 10 min.
    /// </summary>
    [Fact]
    public void Propagate_WithEop_IsTheLibrarysRunInTheItrs()
    {
        var root = Directory.CreateTempSubdirectory("eop994-propagate-");
        try
        {
            using (Configuration.Lock())
            {
                SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
                var end = At.AddSeconds(600.0);
                var begin = At.TimeSpanFromJ2000().TotalSeconds.ToString("R", CultureInfo.InvariantCulture);
                var stop = end.TimeSpanFromJ2000().TotalSeconds.ToString("R", CultureInfo.InvariantCulture);
                const string orbit = "6800000.0 0.0 0.0 0.0 5413.0 5413.0";

                Vector3 Cli(string name, params string[] options)
                {
                    var output = Path.Combine(root.FullName, name);
                    Assert.Equal(PropagateTests.Written(output), CliRun.Ok([
                        "propagate", name, "-K", "Data", "--output", output, "--from", "state", "--orbit", orbit, "--center", "399", "--epoch", begin,
                        "--frame", "ICRF", "--begin", begin, "--end", stop, .. PropagateTests.Legacy, .. options
                    ]));
                    var spk = new FileInfo(Directory.GetFiles(output, $"{name}.spk", SearchOption.AllDirectories).Single());
                    try
                    {
                        SpiceApi.Instance.LoadKernels(spk);
                        return SpiceApi.Instance.ReadEphemeris(end, 399, -1000, Frames.Frame.ICRF, Aberration.None).Position;
                    }
                    finally
                    {
                        SpiceApi.Instance.UnloadKernels(spk);
                    }
                }

                var withEop = Cli("EOP994A", "--eop", EopFile);
                var withoutEop = Cli("EOP994B");
                AssertNoSetting();

                Vector3 library;
                IO.Astrodynamics.Configuration.Instance.SetEarthOrientationParameters(IersEarthOrientationParameters.Load(EopFile));
                try
                {
                    library = LibraryRunEnd(orbit, end);
                }
                finally
                {
                    IO.Astrodynamics.Configuration.Instance.SetEarthOrientationParameters(null);
                }

                var error = (withEop - library).Magnitude();
                var move = (withEop - withoutEop).Magnitude();
                _output.WriteLine($"MEASURE #994 Propagate_WithEop: CLI SPK with --eop to the library run in the ITRS {error:E2} m; move from the run without --eop {move:E3} m");
                // The reading of the type-9 SPK, 4.66e-10 m on Linux: the bound of PropagateTests, set from the three platforms
                // (twice the Windows worst, 3.8e-9 m); to be confirmed from the CI logs of this test
                Assert.True(error < 3.8e-9, $"{error:E2} m");
                Assert.True(move > 0.0, $"{move:E2} m");
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    // The scenario of the command: the Earth with the embedded EGM2008 of degree 10, Velocity-Verlet at 1 s, no drag or SRP
    private static Vector3 LibraryRunEnd(string orbit, Time end)
    {
        var stream = typeof(PropagateCommand).Assembly.GetManifestResourceStream("IO.Astrodynamics.CLI.Data.EGM2008_to100_TideFree.txt")!;
        var earth = new CelestialBody(399, new GeopotentialModelParameters(stream, 10), new EarthStandardAtmosphere());
        Assert.IsType<ItrsFrame>(earth.Frame);
        var v = orbit.Split(' ').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        var initial = new IO.Astrodynamics.OrbitalParameters.StateVector(new Vector3(v[0], v[1], v[2]), new Vector3(v[3], v[4], v[5]), earth, At,
            Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1000, "Reference", 100.0, initial, 100.0, new Clock("clockReference", 65536), 1.0, 0.3);
        var scenario = new Mission.Scenario("ScenarioReference", new Mission.Mission("MissionReference"), new Window(At, end));
        scenario.AddSpacecraft(spacecraft);
        scenario.AddCelestialItem(earth);
        scenario.Simulate(new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) } });
        return spacecraft.GetEphemeris(end, earth, Frames.Frame.ICRF, Aberration.None).Position;
    }
}
