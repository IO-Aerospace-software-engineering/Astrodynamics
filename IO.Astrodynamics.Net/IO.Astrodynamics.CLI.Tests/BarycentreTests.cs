using System.Globalization;
using IO.Astrodynamics.TimeSystem;
using Xunit.Abstractions;

namespace IO.Astrodynamics.CLI.Tests;

/// <summary>
/// #842: the objects of <c>ephemeris</c>, <c>angular-separation</c> and <c>sub-point</c> are built by identifier as
/// <see cref="SpiceApi.ReadEphemeris(Time, int, int, Frames.Frame, Aberration)"/> builds its observer, through
/// <see cref="Body.CelestialItem.Create"/>: a barycentre (0 to 9) and a Lagrange point (391 to 395) are read where they
/// failed (a barycentre with the library's <see cref="ArgumentException"/> since #818, exit code 2; a Lagrange point
/// built as a body that SPICE does not name, exit code 2). The commands that need a celestial body (the body of
/// <c>celestial-body-info</c>, <c>orientation</c> and <c>sub-point</c>, <c>--body</c> and <c>--center</c>) refuse them
/// with an input error that names what was given, where the library's message named library calls.
/// </summary>
public class BarycentreTests
{
    private readonly ITestOutputHelper _output;

    private static readonly Time Begin = new(2023, 01, 01, 1, 0, 0, TimeScale.TDB);

    public BarycentreTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static string[] Ephemeris(string target, string observer, string aberration) =>
    [
        "ephemeris", target, observer, "-K", "Data", "--begin", Begin.ToString(), "--end", Begin.AddSeconds(120.0).ToString(), "--step", "1min",
        "--aberration", aberration, "--format", "csv"
    ];

    /// <summary>
    /// The states of <c>ephemeris</c> with a barycentre or a Lagrange point as target or observer, by identifier or by
    /// name, are those of <c>spkezr_c</c> (<see cref="SpiceApi.ReadEphemeris(Time, int, int, Frames.Frame, Aberration)"/>
    /// by identifiers) at each epoch, bit for bit: the csv writes each real in its shortest round-trip form.
    /// </summary>
    [Theory]
    [InlineData("3", 3, "10", 10, "NONE")]
    [InlineData("399", 399, "3", 3, "NONE")]
    [InlineData("3", 3, "10", 10, "LT")]
    [InlineData("399", 399, "3", 3, "LT+S")]
    [InlineData("301", 301, "3", 3, "CN")]
    [InlineData("0", 0, "399", 399, "NONE")]
    [InlineData("399", 399, "0", 0, "XLT")]
    [InlineData("5", 5, "SOLAR SYSTEM BARYCENTER", 0, "NONE")]
    [InlineData("EARTH BARYCENTER", 3, "sun", 10, "LT+S")]
    [InlineData("391", 391, "399", 399, "NONE")]
    [InlineData("399", 399, "392", 392, "LT")]
    public void Ephemeris_OfABarycentreOrALagrangePoint_IsSpkezr(string target, int targetId, string observer, int observerId, string aberration)
    {
        using (Configuration.Lock())
        {
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var csv = CliRun.Ok(Ephemeris(target, observer, aberration)).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal("epoch,frame,x_m,y_m,z_m,vx_m_s,vy_m_s,vz_m_s", csv[0]);
            Assert.Equal(4, csv.Length);
            var correction = Enum.GetValues<Aberration>().Single(x => x.GetDescription() == aberration);
            for (var i = 0; i < 3; i++)
            {
                var epoch = Begin.AddSeconds(60.0 * i);
                var expected = SpiceApi.Instance.ReadEphemeris(epoch, observerId, targetId, Frames.Frame.ICRF, correction);
                var row = csv[i + 1].Split(',');
                Assert.Equal(epoch.ToString(), row[0]);
                Assert.Equal("J2000", row[1]);
                var position = new Math.Vector3(Real(row[2]), Real(row[3]), Real(row[4]));
                var velocity = new Math.Vector3(Real(row[5]), Real(row[6]), Real(row[7]));
                _output.WriteLine($"MEASURE #842 ephemeris {target} {observer} {aberration} at {epoch}: " +
                                  $"{(position - expected.Position).Magnitude():E3} m, {(velocity - expected.Velocity).Magnitude():E3} m/s");
                Assert.Equal(expected.Position, position);
                Assert.Equal(expected.Velocity, velocity);
            }
        }
    }

    /// <summary>
    /// The text form of a barycentre's states is the library's <c>ToString</c> of the states <c>spkezr_c</c> gives, its
    /// observer the barycentre: the probe of #842, <c>ephemeris 3 10</c> and <c>ephemeris 399 3</c>, which exited with
    /// code 2.
    /// </summary>
    [Fact]
    public void Ephemeris_OfTheEarthBarycentre_IsTheProbeOf842()
    {
        using (Configuration.Lock())
        {
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            string[] Args(string target, string observer) =>
                ["ephemeris", target, observer, "-K", "Data", "--begin", "2020-01-01T00:00:00Z", "--end", "2020-01-01T00:02:00Z", "--step", "60s"];

            foreach (var (target, observer) in new[] { (3, 10), (399, 3) })
            {
                var lines = CliRun.Ok(Args(target.ToString(CultureInfo.InvariantCulture), observer.ToString(CultureInfo.InvariantCulture)))
                    .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
                Assert.Equal(3, lines.Length);
                for (var i = 0; i < 3; i++)
                {
                    var epoch = new Time(2020, 1, 1, 0, i, 0, TimeScale.UTC);
                    // The state of spkezr_c, labelled in the scale of --begin as the command labels it
                    var read = SpiceApi.Instance.ReadEphemeris(epoch, observer, target, Frames.Frame.ICRF, Aberration.None);
                    var expected = new OrbitalParameters.StateVector(read.Position, read.Velocity, read.Observer, epoch, read.Frame);
                    Assert.Equal(expected.ToString(), lines[i]);
                }
            }
        }
    }

    /// <summary>
    /// <c>sub-point</c> of a barycentre or a Lagrange point on the Earth: the planetocentric coordinates of the object's
    /// position relative to the Earth in its body-fixed frame (ITRF93), read by <c>spkezr_c</c> with the correction given,
    /// as <see cref="Body.CelestialItem.SubObserverPoint(Body.CelestialBody, in Time, Aberration)"/> computes them.
    /// </summary>
    [Theory]
    [InlineData("3", 3, "NONE")]
    [InlineData("3", 3, "LT")]
    [InlineData("EARTH BARYCENTER", 3, "LT+S")]
    [InlineData("0", 0, "NONE")]
    [InlineData("391", 391, "CN")]
    public void SubPoint_OfABarycentreOrALagrangePoint_IsSpkezrInTheBodyFixedFrame(string @object, int objectId, string aberration)
    {
        using (Configuration.Lock())
        {
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var json = System.Text.Json.JsonDocument.Parse(CliRun.Ok("sub-point", @object, "399", "-K", "Data", "--epoch", Begin.ToString(),
                "--aberration", aberration, "--format", "json")).RootElement;
            var correction = Enum.GetValues<Aberration>().Single(x => x.GetDescription() == aberration);
            var earth = new Body.CelestialBody(399);
            Assert.Equal("ITRF93", earth.Frame.Name);
            var position = SpiceApi.Instance.ReadEphemeris(Begin, 399, objectId, earth.Frame, correction).Position;

            Assert.Equal(System.Math.Atan2(position.Y, position.X), json.GetProperty("longitude_rad").GetDouble());
            Assert.Equal(System.Math.Asin(position.Z / position.Magnitude()), json.GetProperty("latitude_rad").GetDouble());
            Assert.Equal(position.Magnitude(), json.GetProperty("radius_m").GetDouble());
        }
    }

    /// <summary>
    /// The probe of #842, <c>sub-point 3 399</c>, which exited with code 2: the text of the planetocentric coordinates.
    /// </summary>
    [Fact]
    public void SubPoint_OfTheEarthBarycentre_IsTheProbeOf842()
    {
        using (Configuration.Lock())
        {
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var res = CliRun.Ok("sub-point", "3", "399", "-K", "Data", "--epoch", "0.0");
            var position = SpiceApi.Instance.ReadEphemeris(Time.J2000Tdb, 399, 3, new Body.CelestialBody(399).Frame, Aberration.None).Position;
            var expected = new Coordinates.Planetocentric(System.Math.Atan2(position.Y, position.X), System.Math.Asin(position.Z / position.Magnitude()),
                position.Magnitude());
            Assert.Equal($"{expected}{Environment.NewLine}", res);
        }
    }

    /// <summary>
    /// <c>angular-separation</c> with a barycentre as observer or object: the angle between the positions <c>spkezr_c</c>
    /// gives of the two objects from the observer in ICRF, with the correction given.
    /// </summary>
    [Theory]
    [InlineData("399", 399, "3", 3, "10", 10, "NONE")]
    [InlineData("3", 3, "301", 301, "10", 10, "LT+S")]
    [InlineData("0", 0, "5", 5, "391", 391, "LT")]
    public void AngularSeparation_WithABarycentre_IsTheAngleOfTheSpkezrPositions(string observer, int observerId, string first, int firstId,
        string second, int secondId, string aberration)
    {
        using (Configuration.Lock())
        {
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var json = System.Text.Json.JsonDocument.Parse(CliRun.Ok("angular-separation", observer, first, second, "-K", "Data",
                "--epoch", Begin.ToString(), "--aberration", aberration, "--format", "json")).RootElement;
            var correction = Enum.GetValues<Aberration>().Single(x => x.GetDescription() == aberration);
            var firstPosition = SpiceApi.Instance.ReadEphemeris(Begin, observerId, firstId, Frames.Frame.ICRF, correction).Position;
            var secondPosition = SpiceApi.Instance.ReadEphemeris(Begin, observerId, secondId, Frames.Frame.ICRF, correction).Position;

            Assert.Equal(firstPosition.Angle(secondPosition), json.GetProperty("angle_rad").GetDouble());
        }
    }

    /// <summary>
    /// The arguments that need a celestial body refuse a barycentre, a Lagrange point and NOTO with an input error (exit
    /// code 2) that names the argument and what was given, by identifier or by name, and names no library call; the
    /// library's error is the inner exception (<c>--verbose</c>).
    /// </summary>
    [Theory]
    [InlineData("3", "3 is a barycentre")]
    [InlineData("EARTH BARYCENTER", "'EARTH BARYCENTER' (3) is a barycentre")]
    [InlineData("0", "0 is a barycentre")]
    [InlineData("391", "391 is a Lagrange point")]
    [InlineData("398989", "398989 is a station of the kernels without a frame")]
    [InlineData("NOTO", "'NOTO' (398989) is a station of the kernels without a frame")]
    public void AnArgumentThatNeedsABody_RefusesABarycentreALagrangePointAndNoto(string given, string what)
    {
        using (Configuration.Lock())
        {
            var begin = Begin.ToString();
            var end = Begin.AddSeconds(60.0).ToString();
            var output = Path.Combine(Path.GetTempPath(), $"cli842-{Guid.NewGuid():N}");
            (string Argument, string[] Args)[] cases =
            [
                ("body", ["celestial-body-info", given, "-K", "Data"]),
                ("object", ["orientation", given, "-K", "Data", "--begin", begin, "--end", end, "--step", "1min"]),
                ("body", ["sub-point", "301", given, "-K", "Data", "--epoch", begin]),
                ("--body", PropagateTests.Propagate("P842", output, "state", "6800000.0 0.0 0.0 0.0 7656.2 0.0", "ICRF", "0.0", "60.0", "--body", given)),
                ("--center", ["orbital-parameters-converter", "-K", "Data", "--from", "state", "--orbit", "6800000.0 0.0 0.0 0.0 7656.2 0.0",
                    "--center", given, "--epoch", "0.0", "--frame", "ICRF", "--as", "keplerian"]),
                ("--center", ["propagate", "P842", "-K", "Data", "--output", output, "--from", "state", "--orbit", "6800000.0 0.0 0.0 0.0 7656.2 0.0",
                    "--center", given, "--epoch", "0.0", "--frame", "ICRF", "--begin", "0.0", "--end", "60.0"])
            ];

            foreach (var (argument, args) in cases)
            {
                var error = CliRun.Fails(2, args);
                _output.WriteLine($"{args[0]}: {error.TrimEnd()}");
                Assert.StartsWith($"Error: {argument}: {what}, not a celestial body", error);
                Assert.DoesNotContain("CelestialItem.Create", error);
                Assert.DoesNotContain("new Barycenter", error);
                Assert.DoesNotContain("SpiceApi", error);
                Assert.EndsWith(Environment.NewLine, error);
                Assert.Single(error.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
            }

            Assert.False(Directory.Exists(output));
        }
    }

    /// <summary>
    /// The refusal of NOTO as a body follows the library (#760): with a frame kernel that gives NOTO a frame
    /// (<c>OBJECT_398989_FRAME</c>, the kernel of <c>KernelObjectObserverTests</c>), <c>celestial-body-info NOTO</c> is the
    /// body of that frame, <c>new CelestialBody(398989)</c>; once the kernel is unloaded it is refused again. An identifier
    /// of the form of a site that SPICE does not name (101001) keeps the library's error, "has no name in SPICE".
    /// </summary>
    [Fact]
    public void Noto_IsABody_WhenAKernelGivesItAFrame_AndAnUnnamedIdentifierKeepsTheLibrarysError()
    {
        using (Configuration.Lock())
        {
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var directory = Directory.CreateTempSubdirectory("cli842tk-");
            var frameKernel = new FileInfo(Path.Combine(directory.FullName, "noto842.tf"));
            File.WriteAllText(frameKernel.FullName, "KPL/FK\n\\begindata\nFRAME_NOTO842_TOPO = 1842989\nFRAME_1842989_NAME = 'NOTO842_TOPO'\n" +
                                                   "FRAME_1842989_CLASS = 4\nFRAME_1842989_CLASS_ID = 1842989\nFRAME_1842989_CENTER = 398989\n" +
                                                   "TKFRAME_1842989_SPEC = 'MATRIX'\nTKFRAME_1842989_RELATIVE = 'ITRF93'\n" +
                                                   "TKFRAME_1842989_MATRIX = (1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0)\n" +
                                                   "OBJECT_398989_FRAME = 'NOTO842_TOPO'\n\\begintext\n");
            SpiceApi.Instance.LoadKernels(frameKernel);
            try
            {
                var json = System.Text.Json.JsonDocument.Parse(CliRun.Ok("celestial-body-info", "NOTO", "-K", "Data", "--format", "json")).RootElement;
                Assert.Equal(398989, json.GetProperty("naif_id").GetInt32());
                Assert.Equal("NOTO842_TOPO", json.GetProperty("fixed_frame").GetString());
            }
            finally
            {
                SpiceApi.Instance.UnloadKernels(frameKernel);
                directory.Delete(true);
            }

            Assert.StartsWith("Error: body: 'NOTO' (398989) is a station of the kernels without a frame, not a celestial body",
                CliRun.Fails(2, "celestial-body-info", "NOTO", "-K", "Data"));

            var fromLibrary = Assert.Throws<ArgumentException>(() => new Body.CelestialBody(101001));
            Assert.Equal(CliRun.ErrorLine(fromLibrary), CliRun.Fails(2, "celestial-body-info", "101001", "-K", "Data"));
            Assert.Contains("has no name in SPICE", fromLibrary.Message);
        }
    }

    private static double Real(string text) => double.Parse(text, CultureInfo.InvariantCulture);
}
