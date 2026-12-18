using System.Globalization;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.TimeSystem;
using Xunit.Abstractions;

namespace IO.Astrodynamics.CLI.Tests;

public class EphemerisTests
{
    private readonly ITestOutputHelper _output;

    private static readonly string Begin = new Time(new DateTime(2023, 01, 01, 1, 0, 0), TimeScale.TDB).ToString();
    private static readonly string End = new Time(new DateTime(2023, 01, 01, 1, 1, 0), TimeScale.TDB).ToString();

    public EphemerisTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static string[] Ephemeris(string target, string observer, params string[] options) =>
        ["ephemeris", target, observer, "-K", "Data", "--begin", Begin, "--end", End, "--step", "1min", .. options];

    [Fact]
    public void CallWithAllOptions()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok(Ephemeris("399", "10", "--frame", "ICRF", "--aberration", "LT", "--as", "keplerian"));

            OutputAssert.EqualApprox(
                $"Epoch : 2023-01-01T01:00:00.0000000 TDB A : 149548023692.8589, Ecc. : 0.016383768660595866, Inc. : 0.4090475386632512, AN : 6.283111166910646, AOP : 1.8230020944251075, M : 6.208211132464601, Frame : J2000{Environment.NewLine}Epoch : 2023-01-01T01:01:00.0000000 TDB A : 149548005605.26834, Ecc. : 0.016383648084550295, Inc. : 0.4090475387953283, AN : 6.283111165029856, AOP : 1.8230010654683242, M : 6.20822406354363, Frame : J2000{Environment.NewLine}"
                , res);
        }
    }

    [Fact]
    public void CallWithoutOptions()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok(Ephemeris("399", "10"));
            Assert.Equal(
                $"Epoch : 2023-01-01T01:00:00.0000000 TDB Position : X : -25577262731.326492 Y : 132913320450.42278 Z: 57617007553.115654 Velocity : X : -29812.532391293124 Y : -4864.249418137372 Z: -2109.60702632249 Frame : J2000{
                    Environment.NewLine
                }Epoch : 2023-01-01T01:01:00.0000000 TDB Position : X : -25579051481.302353 Y : 132913028585.51353 Z: 57616880972.382614 Velocity : X : -29812.466803377927 Y : -4864.580889886812 Z: -2109.7507418164614 Frame : J2000{
                    Environment.NewLine}"
                , res);
        }
    }

    /// <summary>
    /// Objects by name (choice 12 of #668, <c>bodn2c_c</c>): EARTH and SUN read as 399 and 10, in any case, the states bit
    /// for bit those of their identifiers; a name SPICE does not know is an input error.
    /// </summary>
    [Fact]
    public void ObjectsByName_AreTheirIdentifiers()
    {
        using (Configuration.Lock())
        {
            Assert.Equal(CliRun.Ok(Ephemeris("399", "10")), CliRun.Ok(Ephemeris("EARTH", "sun")));
            Assert.Equal(CliRun.Ok(Ephemeris("301", "399013")), CliRun.Ok(Ephemeris("Moon", "DSS-13")));

            var error = CliRun.Fails(2, Ephemeris("NOT A BODY", "10"));
            Assert.Equal($"Error: target: 'NOT A BODY' is neither a NAIF identifier nor a name SPICE knows, built in or given by the loaded kernels.{Environment.NewLine}", error);
        }
    }

    /// <summary>
    /// The aberration by its SPICE name (<c>LT+S</c>, which Enum.Parse refused before 11.0.0) or its member name, the state
    /// that of the library's read with that correction; an unknown correction lists the names.
    /// </summary>
    [Fact]
    public void Aberration_ByItsSpiceName()
    {
        using (Configuration.Lock())
        {
            var bySpiceName = CliRun.Ok(Ephemeris("301", "399", "--aberration", "lt+s"));
            Assert.Equal(bySpiceName, CliRun.Ok(Ephemeris("301", "399", "--aberration", "LTS")));
            Assert.NotEqual(bySpiceName, CliRun.Ok(Ephemeris("301", "399", "--aberration", "LT")));

            var error = CliRun.Fails(2, Ephemeris("301", "399", "--aberration", "LT+X"));
            Assert.StartsWith("Error: Unknown --aberration 'LT+X': the command reads NONE, LT, LT+S, CN, CN+S, XLT, XLT+S, XCN, XCN+S", error);
        }
    }

    [Theory]
    [InlineData("GCRF")]
    [InlineData("gcrf")]
    public void CallInGcrf(string frame)
    {
        // GCRF has the axes of J2000 (#543): the command builds a frame from the name, which reads SPICE in J2000. The
        // reference is the command in ICRF, SPICE's spkezr in J2000 (CallWithoutOptions); in GCRF the same states, labelled
        // with the frame given
        using (Configuration.Lock())
        {
            var icrf = CliRun.Ok(Ephemeris("399", "10", "--frame", "ICRF"));
            Assert.Contains("Position : X : -25577262731.326492 Y : 132913320450.42278 Z: 57617007553.115654", icrf);
            Assert.Equal(icrf.Replace("Frame : J2000", $"Frame : {frame}"), CliRun.Ok(Ephemeris("399", "10", "--frame", frame)));
        }
    }

    /// <summary>
    /// A positional argument the command does not take (a frame and an aberration in the positions of 10.x, an unquoted
    /// value) is an input error: Cocona would drop it (review of L8).
    /// </summary>
    [Fact]
    public void AnUnexpectedPositionalArgument_IsAnInputError()
    {
        using (Configuration.Lock())
        {
            var error = CliRun.Fails(2, ["ephemeris", "301", "399", "IAU_EARTH", "LT", "-K", "Data", "--begin", "0", "--end", "60", "--step", "60s"]);
            Assert.Equal($"Error: Unexpected argument(s) 'IAU_EARTH LT': quote a value that holds spaces, and give everything but the objects of the command as options.{Environment.NewLine}", error);
            Assert.StartsWith("Error: Unexpected argument(s) '301'", CliRun.Fails(2, "celestial-body-info", "399", "-K", "Data", "--", "301"));
        }
    }

    /// <summary>An identifier the library does not know as a body is the object of the input: exit code 2 (review of L8).</summary>
    [Fact]
    public void AnUnknownIdentifier_IsAnInputError()
    {
        using (Configuration.Lock())
        {
            Assert.Contains("12345", CliRun.Fails(2, "celestial-body-info", "12345", "-K", "Data"));
            Assert.Contains("12345", CliRun.Fails(2, Ephemeris("12345", "399")));
        }
    }

    [Fact]
    public void AnUnknownFrame_IsAnInputError()
    {
        using (Configuration.Lock())
        {
            var error = CliRun.Fails(2, Ephemeris("399", "10", "--frame", "NOT_A_FRAME"));
            Assert.Equal($"Error: --frame: 'NOT_A_FRAME' is not a frame of the library or of the loaded kernels.{Environment.NewLine}", error);
        }
    }

    [Theory]
    [InlineData("ICRF")]
    [InlineData("icrf")]
    [InlineData("J2000")]
    [InlineData("j2000")]
    public void IcrfIsLabelledJ2000_OnTheSpiceAndTheSitePaths(string frame)
    {
        // #657: one rule for the frame argument of every command (Helpers.ResolveFrame): ICRF or J2000, in any case, is
        // Frame.ICRF, whose name is J2000; the numbers are the same
        using (Configuration.Lock())
        {
            foreach (var observer in new[] { "10", "399013" })
            {
                var lines = CliRun.Ok(Ephemeris(observer == "10" ? "399" : "301", observer, "--frame", frame))
                    .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
                Assert.Equal(2, lines.Length);
                Assert.All(lines, line => Assert.EndsWith("Frame : J2000", line));
            }

            var orientation = CliRun.Ok("orientation", "399", "-K", "Data", "--begin", new Time(2023, 01, 01, 1, 0, 0, TimeScale.TDB).ToString(),
                "--end", new Time(2023, 01, 01, 1, 1, 0, TimeScale.TDB).ToString(), "--step", "00:01:00", "--frame", frame);
            Assert.All(orientation.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries), line => Assert.EndsWith("Frame : J2000", line));
        }
    }

    [Fact]
    public void CallFromASite()
    {
        // A site is given by its NAIF identifier, here 399013, DSS-13 on the Earth; the expected states are SPICE's
        // spkezr("301", et, "J2000", "NONE", "399013") on the kernels of Data/SolarSystem (spiceypy, CSPICE N0067)
        using (Configuration.Lock())
        {
            var res = CliRun.Ok(Ephemeris("301", "399013"));

            OutputAssert.EqualApprox(
                $"Epoch : 2023-01-01T01:00:00.0000000 TDB Position : X : 318432518.66904956 Y : 201167633.45658574 Z: 78470616.8558369 Velocity : X : -525.6735216135344 Y : 374.6728331151655 Z: 423.04259903334116 Frame : J2000{
                    Environment.NewLine
                }Epoch : 2023-01-01T01:01:00.0000000 TDB Position : X : 318401024.1503668 Y : 201190109.75510025 Z: 78495998.30144708 Velocity : X : -524.1437266303659 Y : 374.538327456151 Z: 423.00558627606205 Frame : J2000{
                    Environment.NewLine}"
                , res);
        }
    }

    /// <summary>
    /// The printed epochs are in the scale of the input (R29 of #668, decided by S. Guillet, 2026-11-19), <c>--time-scale</c>
    /// another: a UTC window prints UTC labels, read on the grid of the UTC window, and in TDB the same states labelled with
    /// the nearest TDB tick of each instant.
    /// </summary>
    [Fact]
    public void Epochs_AreInTheScaleOfTheInput_OrOfTimeScale()
    {
        using (Configuration.Lock())
        {
            string[] Utc(params string[] options) =>
                ["ephemeris", "301", "399", "-K", "Data", "--begin", "2023-01-01T01:00:00Z", "--end", "2023-01-01T01:01:00Z", "--step", "60s", .. options];

            var utc = CliRun.Ok(Utc()).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.StartsWith("Epoch : 2023-01-01T01:00:00.0000000Z ", utc[0]);
            Assert.StartsWith("Epoch : 2023-01-01T01:01:00.0000000Z ", utc[1]);

            var tdb = CliRun.Ok(Utc("--time-scale", "TDB")).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            var start = Time.Parse("2023-01-01T01:00:00Z").ToTdb();
            Assert.StartsWith($"Epoch : {start} ", tdb[0]);
            Assert.Equal(utc[0][utc[0].IndexOf(" Position", StringComparison.Ordinal)..], tdb[0][tdb[0].IndexOf(" Position", StringComparison.Ordinal)..]);

            Assert.StartsWith("Error: --time-scale: 'TCG' is not one of tdb, tt, tai, utc, gps.", CliRun.Fails(2, Utc("--time-scale", "TCG")));
        }
    }

    /// <summary>
    /// csv: a header of field names with their unit, then one row per state, every real in its shortest round-trip form,
    /// read back bit for bit; the elements of <c>--as</c> likewise.
    /// </summary>
    [Fact]
    public void Csv_ReadsBackBitForBit()
    {
        using (Configuration.Lock())
        {
            var csv = CliRun.Ok(Ephemeris("399", "10", "--format", "csv")).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal("epoch,frame,x_m,y_m,z_m,vx_m_s,vy_m_s,vz_m_s", csv[0]);
            Assert.Equal(3, csv.Length);
            var row = csv[1].Split(',');
            Assert.Equal("2023-01-01T01:00:00.0000000 TDB", row[0]);
            Assert.Equal("J2000", row[1]);
            Assert.Equal(-25577262731.326492, double.Parse(row[2], CultureInfo.InvariantCulture));
            Assert.Equal(-2109.60702632249, double.Parse(row[7], CultureInfo.InvariantCulture));

            var keplerian = CliRun.Ok(Ephemeris("399", "10", "--format", "csv", "--as", "keplerian", "--aberration", "LT"))
                .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal("epoch,frame,a_m,e,i_rad,raan_rad,aop_rad,m_rad", keplerian[0]);
            var text = CliRun.Ok(Ephemeris("399", "10", "--as", "keplerian", "--aberration", "LT")).Split(Environment.NewLine)[0];
            Assert.Contains($"A : {keplerian[1].Split(',')[2]},", text);

            Assert.Equal("epoch,frame,p_m,f,g,h,k,l0_rad",
                CliRun.Ok(Ephemeris("399", "10", "--format", "csv", "--as", "equinoctial")).Split(Environment.NewLine)[0]);
            Assert.StartsWith("Error: --format: this command writes text or csv, not json.", CliRun.Fails(2, Ephemeris("399", "10", "--format", "json")));
        }
    }

    /// <summary>
    /// An observer identifier from 100001 to 999998 is read as <see cref="SpiceApi.ReadEphemeris(Time, int, int, Frames.Frame, Aberration)"/>
    /// reads it (cli-site-rule of #668's second round): a site by the library's rule built from the kernels under its SPICE
    /// name, anything else a celestial item, its error the library's, exit code 1.
    /// </summary>
    [Theory]
    [InlineData(391013)]
    [InlineData(399000)]
    [InlineData(100500)]
    [InlineData(301001)]
    [InlineData(395013)]
    public void Ephemeris_FromAnIdentifierThatIsNotASite_FailsAsTheLibrary(int observerId)
    {
        using (Configuration.Lock())
        {
            var begin = new Time(new DateTime(2023, 01, 01, 1, 0, 0), TimeScale.TDB);
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var fromLibrary = Record.Exception(() => SpiceApi.Instance.ReadEphemeris(begin, observerId, 301, Frames.Frame.ICRF, Aberration.None));
            Assert.NotNull(fromLibrary);
            var fromCli = CliRun.Fails(CliRun.ExitCodeOf(fromLibrary), "ephemeris", "301", observerId.ToString(CultureInfo.InvariantCulture), "-K", "Data",
                "--begin", begin.ToString(), "--end", begin.AddSeconds(60.0).ToString(), "--step", "1min");

            Assert.Equal(observerId == 301001, SpiceApi.IsSiteId(observerId));
            Assert.NotNull(fromLibrary);
            Assert.Equal(CliRun.ErrorLine(fromLibrary), fromCli);
        }
    }

    /// <summary>
    /// A site observer is named by its SPICE name, as <see cref="SpiceApi.ReadEphemeris(Time, int, int, Frames.Frame, Aberration)"/>
    /// names it (DSS-13 for 399013), and its states do not move: <see cref="CallFromASite"/>.
    /// </summary>
    [Fact]
    public void ASiteObserver_IsTheSiteOfTheLibrary()
    {
        using (Configuration.Lock())
        {
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var begin = new Time(new DateTime(2023, 01, 01, 1, 0, 0), TimeScale.TDB);

            var site = Assert.IsType<Surface.Site>(Helpers.CreateLocalizable(399013, "399013", "target", begin));
            var fromLibrary = SpiceApi.Instance.ReadEphemeris(begin, 399013, 301, Frames.Frame.ICRF, Aberration.None);

            Assert.Equal("DSS-13", site.Name);
            Assert.Equal(399013, site.NaifId);
            var librarySite = Assert.IsType<Surface.Site>(fromLibrary.Observer);
            Assert.Equal(librarySite.Name, site.Name);
            Assert.Equal(librarySite.NaifId, site.NaifId);
        }
    }

    /// <summary>
    /// A site whose SPK is loaded without a kernel that names it fails as
    /// <see cref="SpiceApi.ReadEphemeris(Time, int, int, Frames.Frame, Aberration)"/> fails, "has no name in SPICE"; with
    /// the kernel that names it loaded, its frame kernel, the CLI reads it under that name, by its identifier or its name.
    /// </summary>
    [Fact]
    public void Ephemeris_FromASiteTheKernelsDoNotName_FailsAsTheLibrary_AndReadsOnceNamed()
    {
        using (Configuration.Lock())
        {
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var begin = Time.J2000Tdb;
            var directory = Directory.CreateTempSubdirectory("clisite-");
            var spk = new FileInfo(Path.Combine(directory.FullName, "site777.bsp"));
            var frameKernel = new FileInfo(Path.Combine(directory.FullName, "site777.tf"));
            var site = new Surface.Site(777, "CLISITE", new Body.CelestialBody(399), new Coordinates.Planetodetic(0.1, 0.6, 100.0));
            site.WriteEphemeris(new Window(begin.AddDays(-1.0), begin.AddDays(1.0)), spk);
            site.WriteFrame(frameKernel);
            string[] Args(string observer) =>
                ["ephemeris", "301", observer, "-K", "Data", "--begin", begin.ToString(), "--end", begin.AddSeconds(60.0).ToString(), "--step", "1min"];
            SpiceApi.Instance.LoadKernels(spk);
            try
            {
                // Without the kernel that names it
                var fromLibrary = Record.Exception(() => SpiceApi.Instance.ReadEphemeris(begin, 399777, 301, Frames.Frame.ICRF, Aberration.None));
                Assert.NotNull(fromLibrary);
                var fromCli = CliRun.Fails(CliRun.ExitCodeOf(fromLibrary), Args("399777"));
                Assert.Equal(CliRun.ErrorLine(fromLibrary), fromCli);
                Assert.Contains("399777 has no name in SPICE", fromCli);
                Assert.Contains("'CLISITE' is neither a NAIF identifier nor a name SPICE knows", CliRun.Fails(2, Args("CLISITE")));

                // With it, by its identifier and by its name
                SpiceApi.Instance.LoadKernels(frameKernel);
                try
                {
                    var res = CliRun.Ok(Args("399777"));
                    Assert.Equal(res, CliRun.Ok(Args("clisite")));
                    var expected = SpiceApi.Instance.ReadEphemeris(begin, 399777, 301, Frames.Frame.ICRF, Aberration.None);
                    Assert.Equal("CLISITE", expected.Observer.Name);
                    // The command reads through GetEphemeris: the position of the library's read to its last digit (5.960e-8 m
                    // in X, 1.487e-16 relative, the same on Linux x64, Windows x64 and macOS arm64, CI run 43773937161,
                    // 2026-11-15); threshold twice that, rounded up at the second digit
                    var line = res.Split(Environment.NewLine)[0];
                    Assert.StartsWith($"Epoch : {begin} Position : ", line);
                    var printed = Position(line);
                    _output.WriteLine($"MEASURE CLI site ephemeris against SpiceApi.ReadEphemeris: X {System.Math.Abs(printed.X - expected.Position.X):E3} m, " +
                                      $"relative {(printed - expected.Position).Magnitude() / expected.Position.Magnitude():E3}");
                    Assert.True((printed - expected.Position).Magnitude() < 3.0e-16 * expected.Position.Magnitude(),
                        $"{printed} against {expected.Position}");
                }
                finally
                {
                    SpiceApi.Instance.UnloadKernels(frameKernel);
                }
            }
            finally
            {
                SpiceApi.Instance.UnloadKernels(spk);
                directory.Delete(true);
            }
        }
    }

    private static Math.Vector3 Position(string line)
    {
        var xyz = System.Text.RegularExpressions.Regex.Matches(line, @"(?<=X : |Y : |Z: )-?[0-9.E+-]+").Take(3)
            .Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
        return new Math.Vector3(xyz[0], xyz[1], xyz[2]);
    }

    /// <summary>
    /// #750: NOTO (398989), SPICE's built-in ESA station whose identifier has the form of a site of 398, a body SPICE does
    /// not name, as observer of <c>ephemeris</c> and as object of <c>sub-point</c>, by its identifier and by its name: the
    /// states of <see cref="SpiceApi.ReadEphemeris(Time, int, int, Frames.Frame, Aberration)"/> from NOTO, and the
    /// sub-point of the library's read of NOTO from the Earth in its body-fixed frame.
    /// </summary>
    [Fact]
    public void Ephemeris_FromNoto_AndItsSubPoint_AreTheLibrarysReads()
    {
        using (Configuration.Lock())
        {
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var begin = new Time(new DateTime(2023, 01, 01, 1, 0, 0), TimeScale.TDB);
            var directory = Directory.CreateTempSubdirectory("clinoto-");
            var spk = new FileInfo(Path.Combine(directory.FullName, "noto750.bsp"));
            var earth = new Body.CelestialBody(399);
            var site = new Surface.Site(989, "N750", earth, new Coordinates.Planetodetic(0.2616, 0.6436, 100.0));
            var states = site.GetEphemeris(new Window(begin.AddHours(-1.0), begin.AddHours(1.0)), earth, Frames.Frame.ICRF, TimeSpan.FromSeconds(60.0),
                Aberration.None).Select(x => x.ToStateVector()).ToArray();
            SpiceApi.Instance.WriteEphemeris(spk, 398989, states);
            SpiceApi.Instance.LoadKernels(spk);
            try
            {
                var res = CliRun.Ok("ephemeris", "301", "398989", "-K", "Data", "--begin", begin.ToString(), "--end", begin.AddSeconds(60.0).ToString(),
                    "--step", "1min");
                Assert.Equal(res, CliRun.Ok("ephemeris", "301", "NOTO", "-K", "Data", "--begin", begin.ToString(), "--end", begin.AddSeconds(60.0).ToString(),
                    "--step", "1min"));
                var expected = SpiceApi.Instance.ReadEphemeris(begin, 398989, 301, Frames.Frame.ICRF, Aberration.None);
                Assert.Equal("NOTO", expected.Observer.Name);
                var line = res.Split(Environment.NewLine)[0];
                Assert.StartsWith($"Epoch : {begin} Position : ", line);
                var printed = Position(line);
                _output.WriteLine($"MEASURE #750 CLI NOTO ephemeris against SpiceApi.ReadEphemeris: {(printed - expected.Position).Magnitude():E3} m");
                // The printed digits of the state, its shortest round trip (the same read)
                Assert.Equal(expected.Position, printed);

                var subPoint = CliRun.Ok("sub-point", "398989", "399", "-K", "Data", "--epoch", begin.ToString());
                var fixedPosition = SpiceApi.Instance.ReadEphemeris(begin, 399, 398989, earth.Frame, Aberration.None).Position;
                // reclat_c of the read (#777; asin(z / r) before)
                var planetocentric = ReclatReference.Of(fixedPosition);
                Assert.Equal($"{planetocentric}{Environment.NewLine}", subPoint);
            }
            finally
            {
                SpiceApi.Instance.UnloadKernels(spk);
                directory.Delete(true);
            }
        }
    }

    /// <summary>
    /// sub-point takes an identifier that is not a site by the library's rule for a celestial item, as
    /// <see cref="Body.CelestialItem.Create"/> does: it does not call 391013, 399000 or 100500 a site, and fails as it.
    /// </summary>
    [Theory]
    [InlineData(391013)]
    [InlineData(399000)]
    [InlineData(100500)]
    public void SubPoint_OfAnIdentifierThatIsNotASite_IsACelestialItem(int objectId)
    {
        using (Configuration.Lock())
        {
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var fromLibrary = Record.Exception(() => Body.CelestialItem.Create(objectId));
            Assert.NotNull(fromLibrary);
            var fromCli = CliRun.Fails(CliRun.ExitCodeOf(fromLibrary), "sub-point", objectId.ToString(CultureInfo.InvariantCulture), "399", "-K", "Data", "--epoch", "0.0");

            Assert.DoesNotContain("is a site", fromCli);
            Assert.Equal(CliRun.ErrorLine(fromLibrary), fromCli);
        }
    }

    [Fact]
    public void SubPoint()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok("sub-point", "301", "399", "-K", "Data", "--epoch", "0.0");
            Assert.Equal($"Planetocentric {{ Longitude = -1.0078683256327345, Latitude = -0.19020700391621248, Radius = 402448639.8873273 }}{Environment.NewLine}"
                , res);

            var json = System.Text.Json.JsonDocument.Parse(CliRun.Ok("sub-point", "MOON", "EARTH", "-K", "Data", "--epoch", "0.0", "--format", "json")).RootElement;
            Assert.Equal(-1.0078683256327345, json.GetProperty("longitude_rad").GetDouble());
            Assert.Equal(-0.19020700391621248, json.GetProperty("latitude_rad").GetDouble());
            Assert.Equal(402448639.8873273, json.GetProperty("radius_m").GetDouble());
            Assert.StartsWith("Error: --format: this command writes text or json, not csv.", CliRun.Fails(2, "sub-point", "301", "399", "-K", "Data", "--epoch", "0", "--format", "csv"));
        }
    }

    /// <summary>
    /// A site's identifier (its body's times 1000 plus its own, 399013 DSS-13 on the Earth) names no sub-observer point: an
    /// input error naming the kinds sub-point accepts (#681: before, a NullReferenceException).
    /// </summary>
    [Fact]
    public void SubPoint_OfASite_IsAnInputError()
    {
        using (Configuration.Lock())
        {
            var error = CliRun.Fails(2, "sub-point", "399013", "399", "-K", "Data", "--epoch", "0.0");
            Assert.Equal($"Error: object: sub-point projects a celestial body or a spacecraft; 399013 is a site.{Environment.NewLine}", error);
            Assert.Contains("DSS-13 is a site", CliRun.Fails(2, "sub-point", "DSS-13", "399", "-K", "Data", "--epoch", "0.0"));
        }
    }

    [Fact]
    public void SubPointCartesian()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok("sub-point", "301", "399", "-K", "Data", "--epoch", "0.0", "--as", "cartesian");
            Assert.Equal($"X : 3341996.8388491296 Y : -5296048.281834691 Z: -1205719.1237167474{Environment.NewLine}"
                , res);
        }
    }

    [Fact]
    public void SubPointNearPointPlanetodetic()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok("sub-point", "301", "399", "-K", "Data", "--epoch", "0.0", "--as", "planetodetic", "--datum", "shape", "--method", "near-point");

            // The near point of the Moon on the Earth without correction, on the shape (--datum shape: the Earth's default
            // datum is WGS84 since #995): the longitude and latitude of SPICE recgeo_c of
            // the Moon relative to the Earth in ITRF93 at J2000 TDB on the ellipsoid of pck00011 (tools/geodetic_reference/
            // test_values_ref.c, the values of SubPointPlanetodetic), the point on the ellipsoid, its altitude 0 (#996)
            var match = System.Text.RegularExpressions.Regex.Match(res,
                @"^Planetodetic \{ Longitude = (?<lon>[^,]+), Latitude = (?<lat>[^,]+), Altitude = (?<alt>[^,]+), Datum = [^ ]+ \}\r?\n$");
            Assert.True(match.Success, res);
            // The longitude of the point, atan2 of its own components, 1.2e-14 rad from that of the Moon (measured on Linux)
            Assert.InRange(double.Parse(match.Groups["lon"].Value, CultureInfo.InvariantCulture) - -1.0078683256327345, -2.4e-14, 2.4e-14);
            Assert.Equal(-0.19022670497171018, double.Parse(match.Groups["lat"].Value, CultureInfo.InvariantCulture), 14);
            Assert.Equal(0.0, double.Parse(match.Groups["alt"].Value, CultureInfo.InvariantCulture), 6);
        }
    }

    [Fact]
    public void SubPoint_UnknownMethod_IsAnInputError()
    {
        using (Configuration.Lock())
        {
            var error = CliRun.Fails(2, "sub-point", "301", "399", "-K", "Data", "--epoch", "0.0", "--method", "nadir");
            Assert.Contains("--method", error);
        }
    }

    [Fact]
    public void SubPointPlanetodetic()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok("sub-point", "301", "399", "-K", "Data", "--epoch", "0.0", "--as", "planetodetic", "--datum", "shape");

            // SPICE recgeo_c of the Moon relative to the Earth in ITRF93 at J2000 TDB, on the ellipsoid of pck00011
            // (tools/geodetic_reference/test_values_ref.c). Before #411: latitude −0.1914579069599901 rad and altitude
            // 396 166 994.97 m, the latitude relation of the surface applied 396 000 km above it
            var match = System.Text.RegularExpressions.Regex.Match(res,
                @"^Planetodetic \{ Longitude = (?<lon>[^,]+), Latitude = (?<lat>[^,]+), Altitude = (?<alt>[^,]+), Datum = EARTH \}\r?\n$");
            Assert.True(match.Success, res);
            Assert.Equal(-1.0078683256327345, double.Parse(match.Groups["lon"].Value, CultureInfo.InvariantCulture), 15);
            Assert.Equal(-0.19022670497171018, double.Parse(match.Groups["lat"].Value, CultureInfo.InvariantCulture), 15);
            Assert.Equal(396071266.51515061, double.Parse(match.Groups["alt"].Value, CultureInfo.InvariantCulture), 6);
        }
    }

    [Fact]
    public void SubPointPlanetodetic_OnTheDatumAsked()
    {
        using (Configuration.Lock())
        {
            // The same point as on the Earth's shape, read on WGS84 (#995): the coordinates of SubPointPlanetodetic put on
            // WGS84 by georec_c on the pck00011 ellipsoid then recgeo_c on WGS84, 0.40 m lower above the larger ellipsoid;
            // WGS84, the Earth's geodetic datum, by default
            var onBody = Parse(CliRun.Ok("sub-point", "301", "399", "-K", "Data", "--epoch", "0.0", "--as", "planetodetic", "--datum", "shape"), "EARTH");
            var wgs84 = Parse(CliRun.Ok("sub-point", "301", "399", "-K", "Data", "--epoch", "0.0", "--as", "planetodetic", "--datum", "WGS84"), "WGS84");
            Assert.Equal(wgs84, Parse(CliRun.Ok("sub-point", "301", "399", "-K", "Data", "--epoch", "0.0", "--as", "planetodetic"), "WGS84"));
            var grs80 = Parse(CliRun.Ok("sub-point", "301", "399", "-K", "Data", "--epoch", "0.0", "--as", "planetodetic", "--datum", "grs80"), "GRS80");
            var earth = new IO.Astrodynamics.Body.CelestialBody(399);
            var expected = new Planetodetic(onBody.lon, onBody.lat, onBody.alt, ReferenceEllipsoid.Of(earth)).ToDatum(ReferenceEllipsoid.Wgs84);
            Assert.Equal(expected.Longitude, wgs84.lon, 15);
            Assert.Equal(expected.Latitude, wgs84.lat, 15);
            Assert.Equal(expected.Altitude, wgs84.alt, 6);
            Assert.InRange(onBody.alt - wgs84.alt, 0.40, 0.415);
            Assert.InRange(System.Math.Abs(grs80.alt - wgs84.alt), 0.0, 1.3e-4);
            Assert.Equal(wgs84, Parse(CliRun.Ok("sub-point", "301", "399", "-K", "Data", "--epoch", "0.0", "--as", "planetodetic", "--datum", "body"), "WGS84"));
            // Another body's geodetic datum is its shape
            Assert.Equal(Parse(CliRun.Ok("sub-point", "399", "301", "-K", "Data", "--epoch", "0.0", "--as", "planetodetic", "--datum", "shape"), "MOON"),
                Parse(CliRun.Ok("sub-point", "399", "301", "-K", "Data", "--epoch", "0.0", "--as", "planetodetic"), "MOON"));
            var json = System.Text.Json.JsonDocument.Parse(CliRun.Ok("sub-point", "301", "399", "-K", "Data", "--epoch", "0.0", "--as", "planetodetic",
                "--datum", "wgs84", "--format", "json"));
            Assert.Equal("WGS84", json.RootElement.GetProperty("datum").GetString());
            Assert.Equal(wgs84.alt, json.RootElement.GetProperty("altitude_m").GetDouble());

            var error = CliRun.Run("sub-point", "301", "399", "-K", "Data", "--epoch", "0.0", "--datum", "wgs84");
            Assert.Equal(2, error.ExitCode);
            Assert.Contains("--datum", error.Error);
            var unknown = CliRun.Run("sub-point", "301", "399", "-K", "Data", "--epoch", "0.0", "--as", "planetodetic", "--datum", "nad27");
            Assert.Equal(2, unknown.ExitCode);
            Assert.Contains("--datum", unknown.Error);
        }
    }

    private static (double lon, double lat, double alt) Parse(string text, string datum)
    {
        var match = System.Text.RegularExpressions.Regex.Match(text,
            @"^Planetodetic \{ Longitude = (?<lon>[^,]+), Latitude = (?<lat>[^,]+), Altitude = (?<alt>[^,]+), Datum = (?<datum>[^ ]+) \}\r?\n$");
        Assert.True(match.Success, text);
        Assert.Equal(datum, match.Groups["datum"].Value);
        return (double.Parse(match.Groups["lon"].Value, CultureInfo.InvariantCulture), double.Parse(match.Groups["lat"].Value, CultureInfo.InvariantCulture),
            double.Parse(match.Groups["alt"].Value, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void AngularSeparation()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok("angular-separation", "399", "301", "10", "-K", "Data", "--epoch", "0.0");
            Assert.Equal(0.9984998794278305, double.Parse(res, CultureInfo.InvariantCulture), 12);

            var json = System.Text.Json.JsonDocument.Parse(CliRun.Ok("angular-separation", "EARTH", "MOON", "SUN", "-K", "Data", "--epoch", "0.0", "--format", "json"));
            Assert.Equal(double.Parse(res, CultureInfo.InvariantCulture), json.RootElement.GetProperty("angle_rad").GetDouble());
        }
    }

    /// <summary>
    /// The elements of states relative to an observer whose GM is not finite and above 0, a Lagrange point (391), are an
    /// input error under <c>--as</c> (exit code 2; #863, decided by S. Guillet, 2026-12-05): before, the eccentricity error
    /// of <c>--as keplerian</c> and the NaN f of <c>--as equinoctial</c> (exit code 1). The states themselves need no GM and
    /// are written.
    /// </summary>
    [Theory]
    [InlineData("keplerian")]
    [InlineData("equinoctial")]
    public void Elements_RelativeToALagrangePoint_AreAnInputError(string kind)
    {
        using (Configuration.Lock())
        {
            var error = CliRun.Fails(2, Ephemeris("301", "391", "--as", kind));
            _output.WriteLine(error.TrimEnd());
            Assert.StartsWith($"Error: --as {kind}: ", error);
            Assert.Contains("391", error);
            Assert.Contains("BODY391_GM", error);
            Assert.Contains("a Lagrange point or a site has none", error);
            Assert.Single(error.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));

            Assert.NotEmpty(CliRun.Ok(Ephemeris("301", "391", "--as", "state")));
        }
    }
}
