using System.Globalization;
using System.Text.RegularExpressions;
using IO.Astrodynamics.Tests.OrbitalParameters;
using Xunit.Abstractions;

namespace IO.Astrodynamics.CLI.Tests;

public class OrbitalParametersTests
{
    private readonly ITestOutputHelper _output;

    public OrbitalParametersTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private const string SunState = "-26499033677.42509 132757417338.33946 57556718470.53819 -29794.26007 -5018.05231 -2175.39380";

    // The converter of an orbit given by its kind, values, centre and frame at J2000 TDB, to the kind --as
    private static string[] Convert(string from, string values, string center, string @as, params string[] options) =>
    [
        "orbital-parameters-converter", "-K", "Data", "--from", from, "--orbit", values, "--center", center, "--epoch", "0.0", "--frame", "ICRF",
        "--as", @as, .. options
    ];

    // The input of the state vector conversions, relative to the Sun, at J2000 TDB, in ICRF
    private static OrbitalParameters.StateVector InputState()
    {
        return new OrbitalParameters.StateVector(new Math.Vector3(-26499033677.42509, 132757417338.33946, 57556718470.53819),
            new Math.Vector3(-29794.26007, -5018.05231, -2175.39380), new Body.CelestialBody(10), TimeSystem.Time.J2000Tdb,
            Frames.Frame.ICRF);
    }

    [Fact]
    public void SvToSv()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok(Convert("state", SunState, "10", "state", "--target-epoch", "0.0", "--target-frame", "ICRF"));

            // The same epoch and frame: the input itself, to rounding (the Keplerian round trip moved it by 0.72 m, #368)
            OutputAssert.EqualApprox(
                $"{InputState()}{Environment.NewLine}",
                res, 1e-14);
        }
    }
    
    [Fact]
    public void SvToSvToDifferentFrame()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok(Convert("state", SunState, "10", "state", "--target-epoch", "0.0", "--target-frame", "ECLIPJ2000"));

            // The input rotated to the ecliptic, without the Keplerian round trip. Per number, relative: the rounding of
            // the round trip, 1e-15 of the 1.4e11 m vector, is 6e-12 of its small ecliptic z (6e5 m); SvToSv checks the
            // round trip itself at 1e-14
            OutputAssert.EqualApprox(
                $"{InputState().ToFrame(new Frames.Frame("ECLIPJ2000")).ToStateVector()}{Environment.NewLine}",
                res, 1e-10);
        }
    }

    [Fact]
    public void SvToKeplerian()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok(Convert("state", SunState, "SUN", "keplerian"));

            // Against SPICE OSCELT
            OutputAssert.EqualApprox(
                $"{SpiceApi.Instance.ConvertStateVectorToConicOrbitalElement(InputState())}{Environment.NewLine}",
                res, 1e-14);
        }
    }

    [Fact]
    public void KeplerianToEquinocial()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok(Convert("keplerian", "13560000.0 0.5 0.17453292519943295 0.26179938779914941 0.52359877559829882 0.78539816339744828", "399", "equinoctial"));
            // Numbers compared within tolerance so the same expected value holds across
            // architectures (last-digit round-trip formatting differs on x64 vs arm64).
            OutputAssert.EqualApprox(
                $"Epoch : 2000-01-01T12:00:00.0000000 TDB P : 10170000 F : 0.3535533905932738 G : 0.35355339059327373 H : 0.08450755960720442 K 0.022643732351075387 L0 : 2.589226534411255 Frame : J2000{Environment.NewLine}",
                res);
        }
    }

    [Fact]
    public void KeplerianToSv()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok(Convert("keplerian", "6800803.5449581668 0.001353139738203394 0.90267066832323262 0.56855938608714662 1.8545420365902201 0.7925932793200029", "399", "state"));

            // Numbers compared within tolerance so the same expected value holds across
            // architectures (last-digit round-trip formatting differs on x64 vs arm64).
            OutputAssert.EqualApprox(
                $"Epoch : 2000-01-01T12:00:00.0000000 TDB Position : X : -6116559.469556894 Y : -1546174.6986767196 Z: 2521950.1574303135 Velocity : X : -807.8383054672163 Y : -5477.64627908088 Z: -5297.633404926932 Frame : J2000{Environment.NewLine}",
                res);
        }
    }

    [Fact]
    public void KeplerianToKeplerian()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok(Convert("keplerian", "6800803.5449581668 0.001353139738203394 0.90267066832323262 0.56855938608714662 1.8545420365902201 0.7925932793200029", "EARTH", "keplerian", "--target-epoch", "3600.0"));

            // M + n Δt, Δt the TT seconds of the hour of TDB labels, the time of a two-body motion about the Earth (#501,
            // #508): 1.21e-6 s short of 3600 s from J2000, 1.36e-9 rad of M (4.845168091449668 over 3600 s)
            var elements = new IO.Astrodynamics.OrbitalParameters.KeplerianElements(6800803.5449581668,
                0.001353139738203394, 0.90267066832323262, 0.56855938608714662, 1.8545420365902201, 0.7925932793200029,
                new Body.CelestialBody(399), TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            double dt = Propagator.PropagationTimeArgument.Tt.SecondsBetween(TimeSystem.Time.J2000Tdb,
                TimeSystem.Time.J2000Tdb.AddSeconds(3600.0));
            double m = IO.Astrodynamics.Math.SpecialFunctions.NormalizeAngle(elements.MeanAnomaly() + dt * elements.MeanMotion());
            Assert.Equal(
                $"Epoch : 2000-01-01T13:00:00.0000000 TDB A : 6800803.544958167, Ecc. : 0.001353139738203394, Inc. : 0.9026706683232326, AN : 0.5685593860871466, AOP : 1.85454203659022, M : {m}, Frame : J2000{Environment.NewLine}",
                res);
        }
    }

    public static TheoryData<string, double> EquinoctialInputs => new()
    {
        { "circular, i 30, node 40 (suite 155)", 0.0 }, { "circular, i 30, node 40 (suite 155)", 600.0 },
        { "equatorial, e 0.05, lop 120 (suite 156)", 0.0 }, { "equatorial, e 0.05, lop 120 (suite 156)", 600.0 },
        { "suite 151, generic", 0.0 }, { "suite 151, generic", 600.0 }
    };

    [Theory]
    [MemberData(nameof(EquinoctialInputs))]
    public void EquinoctialToSv_CircularAndEquatorial(string name, double dt)
    {
        using (Configuration.Lock())
        {
            // Arrange: --from-equinoctial with the elements of the conformance cases 155 (circular), 156 (equatorial)
            // and 151, at J2000 TDB. Before #452, the state of 155 was 4.79e6 m off, that of 156 1.32e7 m
            var reference = EquinoctialReference.Load();
            var c = reference.Cli.Single(x => x.Name == name);
            // Act: to a state vector at the epoch of the elements and 600 s later, through AtEpoch (K)
            var res = CliRun.Ok(Convert("equinoctial", c.CliValues, "399", "state", "--target-epoch", dt.ToString("R", CultureInfo.InvariantCulture),
                "--target-frame", "ICRF"));

            // Assert against the 60-digit state, with the GM of the kernels of these tests (gm_de431)
            var earth = new Body.CelestialBody(399);
            Assert.Equal(reference.Gm["gm_de431"], earth.GM);
            Assert.Contains("Frame : J2000", res);
            var epoch = TimeSystem.Time.J2000Tdb.AddSeconds(dt);
            var state = ParseState(res, earth, epoch);
            // The reference at the TT seconds to the epoch, the time of a two-body motion about the Earth (#501, #508)
            double elapsed = Propagator.PropagationTimeArgument.Tt.SecondsBetween(TimeSystem.Time.J2000Tdb, epoch);
            var (position, velocity) = c.At(dt).MovedBy(elapsed - dt, earth.GM).RelativeError(state);
            _output.WriteLine($"MEASURE #452 EquinoctialToSv_CircularAndEquatorial, {name}, dt {dt} s: position " +
                              $"{position:E2}, velocity {velocity:E2} (relative)");
            Assert.True(position < EquinoctialPosition, $"position {position:E2}");
            Assert.True(velocity < EquinoctialVelocity, $"velocity {velocity:E2}");
        }
    }

    // The bounds of EquinoctialToSv_CircularAndEquatorial, relative, through AtEpoch (K): measured again on the Kepler
    // solver of #453; twice the worst over Linux, Windows and macOS arm64 (CI run 40413920226, 2026-10-26), suite 151
    // at 600 s: 6.48e-16 (macOS arm64; 5.56e-16 on Linux) and 7.36e-16. They rose by rounding with the solver of #453,
    // from 8.8e-16 and 8.2e-16, twice the worst over Linux, Windows and macOS arm64 (CI run 40280932636, 2026-10-26):
    // 4.37e-16 and 4.09e-16 (suite 156, 600 s), suite 151 at 600 s giving 7.45e-17 and 1.64e-16. There the solver of
    // #453 puts E 0.54 ulp above the 50-digit root, the former stop at 1e-6 0.46 ulp below: one ulp, on the other side
    // of the root. The test passed with the former bounds: a re-measurement after an intended change of results, not
    // a relaxation
    private const double EquinoctialPosition = 1.3e-15;
    private const double EquinoctialVelocity = 1.5e-15;

    private static readonly Regex StateRx = new(
        @"Position : X : (\S+) Y : (\S+) Z: (\S+) Velocity : X : (\S+) Y : (\S+) Z: (\S+) Frame");

    /// <summary>The state vector that the converter prints, every number written to round trip.</summary>
    private static OrbitalParameters.StateVector ParseState(string output, Body.CelestialBody observer,
        TimeSystem.Time epoch)
    {
        var match = StateRx.Match(output);
        Assert.True(match.Success, output);
        double Number(int group) => double.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
        return new OrbitalParameters.StateVector(new Math.Vector3(Number(1), Number(2), Number(3)),
            new Math.Vector3(Number(4), Number(5), Number(6)), observer, epoch, Frames.Frame.ICRF);
    }

    private static readonly Regex SemiLatusRectumRx = new(@" P : (\S+) F : ");

    [Fact]
    public void NearParabolicSvToEquinoctial_PrintsAFiniteSemiLatusRectum()
    {
        using (Configuration.Lock())
        {
            // Arrange: r = (7000 km, 0, 0), v = (0, 10671.729487052813, 0) m/s about the Earth, e − 1 about −5e-7, in the
            // band |e − 1| < 1e-6 (#462: the converter printed P : Infinity)
            // Act
            var res = CliRun.Ok(Convert("state", "7000000.0 0.0 0.0 0.0 10671.729487052813 0.0", "399", "equinoctial"));

            // Assert: P = h²/μ of the state, with the GM of the kernels of these tests (gm_de431)
            var match = SemiLatusRectumRx.Match(res);
            Assert.True(match.Success, res);
            double p = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            double h = 7000000.0 * 10671.729487052813;
            double expected = h * h / new Body.CelestialBody(399).GM;
            _output.WriteLine($"MEASURE #462 CLI P relative error: {(p - expected) / expected:E3}");
            Assert.True(double.IsFinite(p), res);
            // Measured 0 on Linux x64, Windows x64 and macOS arm64 (CI run 44225490669: the printed double is h²/μ to its
            // last bit); the bound is a stated allowance of two ulps for the round trip through the text, not a record
            Assert.InRange((p - expected) / expected, -4.5e-16, 4.5e-16);
        }
    }

    [Fact]
    public void ParabolicEquinoctialWithoutPerigeeRadiusToSv_PrintsItsState()
    {
        using (Configuration.Lock())
        {
            // Arrange: --from-equinoctial passes no perigee radius: case 1 of #477, P = 14 000 km, F = 1, G = 0, H = 0.1,
            // K = 0.05, L0 = 0.5 rad, a parabola with q = P / 2 (before: ArgumentException from AtEpoch)
            // Act
            var res = CliRun.Ok(Convert("equinoctial", "14000000.0 1.0 0.0 0.1 0.05 0.5", "399", "state", "--target-epoch", "0.0", "--target-frame", "ICRF"));

            // Assert: the position of the elements at their epoch, the 60-digit closed form (its geometry does not read
            // the GM; tools/near_parabolic/near_parabolic_reference.py)
            var state = ParseState(res, new Body.CelestialBody(399), TimeSystem.Time.J2000Tdb);
            var expected = new Math.Vector3(6546595.968654342, 3568802.005525925, 59848.915685823675);
            double error = (state.Position - expected).Magnitude() / expected.Magnitude();
            _output.WriteLine($"MEASURE #477 CLI --from-equinoctial parabola, |Δr| / |r|: {error:E3}");
            // Worst 2.9e-16 on Linux x64 and macOS arm64, 1.3e-16 on Windows x64 (CI run 44225490669); twice the worst
            Assert.InRange(error, 0.0, 5.8e-16);
        }
    }

    [Fact]
    public void EquinoctialWithANegativeSemiLatusRectum_IsRefused()
    {
        // --from equinoctial with P = −7000 km: no conic has p ≤ 0 (#481: before, a mirrored position with a NaN velocity
        // through ToStateVector, NaN states through AtEpoch); a value no orbit has is an input error
        using (Configuration.Lock())
        {
            var error = CliRun.Fails(2, Convert("equinoctial", "-7000000.0 0.1 0.05 0.2 0.1 1.0", "399", "state"));
            Assert.StartsWith("Error: --orbit: ", error);
            Assert.Contains("semi-latus rectum P must be finite and above 0", error);
        }
    }

    /// <summary>
    /// The kinds and the values of an orbit (R29 of #668): an unknown kind, a missing --from, --as or --orbit, the wrong
    /// number of values, a unit of another dimension, a TLE given a centre, and a number in another culture (#814: "6800000,0"
    /// was 68000000 m) are input errors, before any conversion.
    /// </summary>
    [Theory]
    [InlineData("--from", "orbit", "Error: --from: 'orbit' is not one of state, keplerian, equinoctial, tle.")]
    [InlineData("--as", "tle", "Error: --as: 'tle' is not one of state, keplerian, equinoctial.")]
    [InlineData("--orbit", "6800000.0 0.0 0.0 0.0 7000.0", "Error: --orbit: 6 values are expected, 5 were given.")]
    [InlineData("--orbit", "6800000,0 0.0 0.0 0.0 7000.0 0.0", "Error: --orbit: '6800000,0' is not a number, in m or km (m without unit); a number is written in invariant culture, a dot as decimal separator and no thousands separator.")]
    [InlineData("--orbit", "6800000.0 0.0 0.0 0.0 7000.0 0.0,5", "Error: --orbit: '0.0,5' is not a number, in m/s or km/s (m/s without unit); a number is written in invariant culture, a dot as decimal separator and no thousands separator.")]
    [InlineData("--orbit", "6800000.0 0.0 0.0 0.0 7deg 0.0", "Error: --orbit: 'deg' is not a unit of this value, in m/s or km/s (m/s without unit).")]
    [InlineData("--frame", "NOT_A_FRAME", "Error: --frame: 'NOT_A_FRAME' is not a frame of the library or of the loaded kernels.")]
    [InlineData("--center", "NOT A BODY", "Error: --center: 'NOT A BODY' is neither a NAIF identifier nor a name SPICE knows, built in or given by the loaded kernels.")]
    public void AnOrbitTheCommandCannotRead_IsAnInputError(string option, string value, string expected)
    {
        using (Configuration.Lock())
        {
            var args = Convert("state", "6800000.0 0.0 0.0 0.0 7000.0 0.0", "399", "keplerian");
            args[Array.IndexOf(args, option) + 1] = value;
            Assert.Equal(expected + Environment.NewLine, CliRun.Fails(2, args));
        }
    }

    /// <summary>The values of an orbit in km, km/s and degrees, the same orbit as in m, m/s and rad.</summary>
    [Fact]
    public void Units_AreConvertedToSi()
    {
        using (Configuration.Lock())
        {
            Assert.Equal(CliRun.Ok(Convert("state", "6800000 0 0 0 7500 0", "399", "keplerian")),
                CliRun.Ok(Convert("state", "6800km 0 0 0 7.5km/s 0", "399", "keplerian")));
            Assert.Equal(CliRun.Ok(Convert("keplerian", "7000000 0.001 0.5235987755982988 0 0 0", "399", "state")),
                CliRun.Ok(Convert("keplerian", "7000km 0.001 30deg 0 0 0", "399", "state")));
        }
    }

    /// <summary>
    /// A TLE carries its centre, its epoch and its frame (R29 of #668): given with --center, --epoch or --frame, an input
    /// error; without, its state at its epoch, or at --target-epoch, SGP4's, labelled in the scale of that epoch.
    /// </summary>
    [Fact]
    public void Tle_HasNoCenterEpochOrFrame()
    {
        using (Configuration.Lock())
        {
            const string line1 = "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054";
            const string line2 = "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703";
            var error = CliRun.Fails(2, "orbital-parameters-converter", "-K", "Data", "--from", "tle", "--orbit", line1, "--orbit", line2, "--center", "399",
                "--as", "state");
            Assert.Equal($"Error: --from tle: a TLE carries its centre (the Earth), its epoch and its frame (TEME); leave out --center, --epoch and --frame.{Environment.NewLine}", error);
            Assert.StartsWith("Error: --orbit: a TLE is two lines", CliRun.Fails(2, "orbital-parameters-converter", "-K", "Data", "--from", "tle", "--orbit", line1, "--as", "state"));

            var res = CliRun.Ok("orbital-parameters-converter", "-K", "Data", "--from", "tle", "--orbit", line1, "--orbit", line2, "--as", "state",
                "--target-epoch", "2021-01-20T13:00:00Z");
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var tle = new OrbitalParameters.Tle("body", line1, line2);
            var expected = tle.AtEpoch(TimeSystem.Time.Parse("2021-01-20T13:00:00Z")).ToFrame(Frames.Frame.ICRF).ToStateVector();
            Assert.Equal($"{expected}{Environment.NewLine}", res);
            Assert.StartsWith("Epoch : 2021-01-20T13:00:00.0000000Z ", res);
        }
    }

    [Fact]
    public void Json_ReadsBackBitForBit()
    {
        using (Configuration.Lock())
        {
            var text = CliRun.Ok(Convert("state", SunState, "10", "keplerian"));
            var json = System.Text.Json.JsonDocument.Parse(CliRun.Ok(Convert("state", SunState, "10", "keplerian", "--format", "json"))).RootElement;
            Assert.Equal("2000-01-01T12:00:00.0000000 TDB", json.GetProperty("epoch").GetString());
            Assert.Contains($"A : {json.GetProperty("a_m").GetDouble().ToString("R", CultureInfo.InvariantCulture)},", text);
            Assert.Contains($"Ecc. : {json.GetProperty("e").GetDouble().ToString("R", CultureInfo.InvariantCulture)},", text);
        }
    }

    /// <summary>
    /// A conversion about a centre whose GM is not finite and above 0 is an input error under <c>--center</c> (exit code 2),
    /// as #842 reports a centre that is not a celestial body (#863, decided by S. Guillet, 2026-12-05): ELARA (507), which
    /// SPICE names and the GM kernel of the tests gives no <c>BODY507_GM</c>. Before, Keplerian elements about it converted
    /// to a state of zero velocity with success, and a state to the eccentricity error (exit code 1). SPICE refuses such a
    /// GM too: <c>conics</c> with <c>SPICE(BADGM)</c>, <c>oscelt</c> with <c>SPICE(NONPOSITIVEMASS)</c>.
    /// </summary>
    [Theory]
    [InlineData("keplerian", "1e7 0.1 0.5 1 1 1", "state")]
    [InlineData("keplerian", "1e7 0.1 0.5 1 1 1", "equinoctial")]
    [InlineData("state", "1e7 2e6 3e5 100 2000 300", "keplerian")]
    [InlineData("state", "1e7 2e6 3e5 100 2000 300", "state")]
    [InlineData("equinoctial", "1e7 0.01 0.0 0.1 0.0 0.5", "state")]
    public void Converter_AboutACentreWithoutGm_IsAnInputError(string from, string values, string @as)
    {
        using (Configuration.Lock())
        {
            var error = CliRun.Fails(2, Convert(from, values, "507", @as));
            _output.WriteLine(error.TrimEnd());
            Assert.StartsWith("Error: --center: ", error);
            Assert.Contains("ELARA", error);
            Assert.Contains("507", error);
            Assert.Contains("BODY507_GM", error);
            Assert.Single(error.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        }
    }

    // A centre with a GM keeps its conversion, bit for bit the library's: a test of the CLI wrapper only, its expected value
    // the library's own chain; that the library's result about a centre with a GM is unchanged is carried by the goldens of
    // the conversions, the GM checked being the same Observer.GM value (#863)
    [Fact]
    public void Converter_AboutACentreWithGm_IsUnchanged()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok(Convert("keplerian", "1e7 0.1 0.5 1 1 1", "399", "state"));
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var expected = new OrbitalParameters.KeplerianElements(1e7, 0.1, 0.5, 1.0, 1.0, 1.0, new Body.CelestialBody(399), TimeSystem.Time.J2000Tdb,
                Frames.Frame.ICRF).AtEpoch(TimeSystem.Time.J2000Tdb).ToFrame(Frames.Frame.ICRF).ToStateVector();
            Assert.Equal($"{expected}{Environment.NewLine}", res);
        }
    }
}
