using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cocona;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.CLI.Tests;

/// <summary>
/// The output contract of the commands (#1036, #1039, #1035, #1038, #1037, #1041, decided by S. Guillet, 2026-12-20): text, csv
/// and json on every command, written from one list of fields, so that the text labels, the csv header and the json keys
/// name the same fields in the same order and give the same values, each real in its shortest round-trip form; rows as
/// one json array, a record as one json object; an empty search a sentence, a header or <c>[]</c>; an error that leaves
/// the standard output empty, or holding the rows written before it.
/// </summary>
public class OutputContractTests
{
    /// <summary>What a command writes: rows or one record, its text in fields or its own text.</summary>
    public enum Shape
    {
        /// <summary>Rows, one line of fields each in text.</summary>
        Rows,

        /// <summary>Windows: rows, each <c>Window.ToString</c> in text.</summary>
        Windows,

        /// <summary>One record, one line of fields in text.</summary>
        Record,

        /// <summary>
        /// One record, its own text: <c>CelestialBody.ToString</c>, the lines of <c>propagate</c> (#1037), the form of
        /// <c>time-converter</c> (#1041).
        /// </summary>
        OwnText
    }

    private static readonly string[] Search = ["--begin", "2024-03-01T00:00:00 TDB", "--end", "2024-03-21T00:00:00 TDB"];

    /// <summary>One run of each data command and each kind, without <c>--format</c>.</summary>
    private static readonly (string Command, string[] Args, Shape Shape)[] Commands =
    [
        ("ephemeris", ["ephemeris", "301", "399", "-K", "Data", "--begin", "2024-01-01T00:00:00 TDB", "--end", "2024-01-01T01:00:00 TDB", "--step", "30min"],
            Shape.Rows),
        ("ephemeris", ["ephemeris", "301", "399", "-K", "Data", "--begin", "2024-01-01T00:00:00 TDB", "--end", "2024-01-01T01:00:00 TDB", "--step", "30min",
            "--as", "keplerian"], Shape.Rows),
        ("ephemeris", ["ephemeris", "301", "399", "-K", "Data", "--begin", "2024-01-01T00:00:00 TDB", "--end", "2024-01-01T01:00:00 TDB", "--step", "30min",
            "--as", "equinoctial"], Shape.Rows),
        ("orientation", ["orientation", "399", "-K", "Data", "--begin", "2023-01-01T01:00:00 TDB", "--end", "2023-01-01T01:01:00 TDB", "--step", "1min"],
            Shape.Rows),
        ("sub-point", ["sub-point", "301", "399", "-K", "Data", "--epoch", "2023-01-01T00:00:00 TDB"], Shape.Record),
        ("sub-point", ["sub-point", "301", "399", "-K", "Data", "--epoch", "2023-01-01T00:00:00 TDB", "--as", "planetodetic"], Shape.Record),
        ("sub-point", ["sub-point", "301", "399", "-K", "Data", "--epoch", "2023-01-01T00:00:00 TDB", "--as", "cartesian"], Shape.Record),
        ("angular-separation", ["angular-separation", "399", "301", "10", "-K", "Data", "--epoch", "2024-01-01T00:00:00 TDB"], Shape.Record),
        ("frame-converter", ["frame-converter", "ITRF93", "ICRF", "-K", "Data", "--epoch", "2000-01-01T12:00:00Z"], Shape.Record),
        ("celestial-body-info", ["celestial-body-info", "301", "-K", "Data"], Shape.OwnText),
        ("orbital-parameters-converter", ["orbital-parameters-converter", "-K", "Data", "--from", "state", "--orbit", "7000000 0 0 0 7500 1000",
            "--center", "399", "--epoch", "0.0", "--frame", "ICRF", "--as", "keplerian"], Shape.Record),
        ("orbital-parameters-converter", ["orbital-parameters-converter", "-K", "Data", "--from", "keplerian", "--orbit", "7000000 0.01 0.5 1 1 1",
            "--center", "399", "--epoch", "0.0", "--frame", "ICRF", "--as", "state"], Shape.Record),
        ("orbital-parameters-converter", ["orbital-parameters-converter", "-K", "Data", "--from", "keplerian", "--orbit", "7000000 0.01 0.5 1 1 1",
            "--center", "399", "--epoch", "0.0", "--frame", "ICRF", "--as", "equinoctial"], Shape.Record),
        ("find-windows-from-distance-constraint", ["find-windows-from-distance-constraint", "399", "301", "-K", "Data", "--relation", ">",
            "--value", "400000km", .. Search, "--step", "1d"], Shape.Windows),
        ("find-windows-from-coordinate-constraint", ["find-windows-from-coordinate-constraint", "10", "399", "-K", "Data", "--system", "Rectangular",
            "--coordinate", "Z", "--relation", "=", "--value", "0", "--frame", "ECLIPJ2000", "--begin", "2024-03-01T00:00:00 TDB",
            "--end", "2024-05-01T00:00:00 TDB", "--step", "20d"], Shape.Windows),
        ("find-windows-from-occultation-constraint", ["find-windows-from-occultation-constraint", "399", "10", "301", "-K", "Data", "--target-shape",
            "Ellipsoid", "--front-shape", "Ellipsoid", "--occultation", "ANY", "--begin", "61473664.183390938", "--end", "61646464.183445148",
            "--step", "1h", "--aberration", "LT"], Shape.Windows),
        ("find-windows-from-fov-constraint", ["find-windows-from-fov-constraint", "-172", "-172600", "399", "-K", "Data", "--target-frame", "ITRF93",
            "--target-shape", "Ellipsoid", "--begin", "676555200.0", "--end", "676561647.0", "--step", "1h", "--aberration", "LT"], Shape.Windows),
        ("find-windows-from-illumination-constraint", ["find-windows-from-illumination-constraint", "10", "399", "10", "-K", "Data", "--fixed-frame",
            "ITRF93", "--site", "0.0349 0.8378 0.0", "--angle", "Incidence", "--relation", "<", "--value", "1.5847", "--begin", "674524800.0",
            "--end", "674611200.0", "--step", "4.5h", "--aberration", "CNS"], Shape.Windows),
        ("propagate", ["propagate", "C1037", "-K", "Data", "--output", "ContractExport", "--naif-id", "-1037", "--from", "keplerian", "--orbit",
            "7000km 0 51.6deg 0 0 0", "--center", "EARTH", "--epoch", "2023-01-01T00:00:00Z", "--frame", "ICRF", "--begin", "2023-01-01T00:00:00Z",
            "--end", "2023-01-01T00:10:00Z"], Shape.OwnText),
        ("time-converter", ["time-converter", "2024-01-01T00:00:00Z", "--to", "utc"], Shape.OwnText),
        ("time-converter", ["time-converter", "2016-12-31T23:59:60.5Z", "--to", "utc"], Shape.OwnText)
    ];

    public static TheoryData<int, string> Runs()
    {
        var data = new TheoryData<int, string>();
        for (int i = 0; i < Commands.Length; i++)
        {
            data.Add(i, string.Join(' ', Commands[i].Args.Where(x => x != "-K" && x != "Data")));
        }

        return data;
    }

    private static string[] With(string[] args, params string[] options) => [.. args, .. options];

    /// <summary>The fields of a csv line, quoted fields read back.</summary>
    private static string[] CsvFields(string line)
    {
        var fields = new List<string>();
        var field = new System.Text.StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(c);
            }
        }

        fields.Add(field.ToString());
        return fields.ToArray();
    }

    /// <summary>The text of a json value as the csv writes it: a string as it is, a number as written, null empty.</summary>
    private static string CsvText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Null => string.Empty,
        JsonValueKind.Number => value.GetRawText(),
        _ => throw new InvalidOperationException($"{value.ValueKind} is no field value")
    };

    /// <summary>The field name of a text title: <c>X (m)</c> is <c>x_m</c>, <c>Wx (rad/s)</c> <c>wx_rad_s</c>.</summary>
    private static string Unit(string title)
    {
        var open = title.IndexOf(" (", StringComparison.Ordinal);
        return open < 0 ? string.Empty : title[(open + 2)..^1];
    }

    /// <summary>
    /// Every format of every data command: exit code 0, nothing on the standard error; one json document, an array of
    /// objects for rows, an object for a record; a csv header and one line per row of as many fields; the json keys the
    /// csv header, the json values the csv fields, text for text; and, where the text is in fields, as many fields with
    /// the same values, each title naming the unit of its field.
    /// </summary>
    [Theory]
    [MemberData(nameof(Runs))]
    public void EveryFormat_WritesTheSameFields(int run, string description)
    {
        using (Configuration.Lock())
        {
            var (_, args, shape) = Commands[run];
            var text = CliRun.Ok(args);
            Assert.Equal(text, CliRun.Ok(With(args, "--format", "text")));
            var csv = CliRun.Ok(With(args, "--format", "csv"));
            var json = CliRun.Ok(With(args, "--format", "json"));
            Assert.EndsWith(Environment.NewLine, text);
            Assert.EndsWith(Environment.NewLine, csv);
            Assert.EndsWith(Environment.NewLine, json);

            using var document = JsonDocument.Parse(json);
            bool rows = shape is Shape.Rows or Shape.Windows;
            JsonElement[] objects = rows ? document.RootElement.EnumerateArray().ToArray() : [document.RootElement];
            Assert.Equal(rows ? JsonValueKind.Array : JsonValueKind.Object, document.RootElement.ValueKind);
            Assert.NotEmpty(objects);
            if (rows)
            {
                // One compact object per line between the brackets
                var jsonLines = CliText.Lines(json);
                Assert.Equal("[", jsonLines[0]);
                Assert.Equal("]", jsonLines[^1]);
                Assert.Equal(objects.Length, jsonLines.Length - 2);
            }

            var csvLines = CliText.Lines(csv);
            Assert.Equal(objects.Length + 1, csvLines.Length);
            var header = CsvFields(csvLines[0]);
            var textLines = CliText.Lines(text);
            if (shape != Shape.OwnText)
            {
                Assert.Equal(objects.Length, textLines.Length);
            }

            for (int i = 0; i < objects.Length; i++)
            {
                Assert.Equal(JsonValueKind.Object, objects[i].ValueKind);
                var properties = objects[i].EnumerateObject().ToArray();
                Assert.Equal(header, properties.Select(x => x.Name).ToArray());
                var values = CsvFields(csvLines[i + 1]);
                Assert.Equal(properties.Select(x => CsvText(x.Value)).ToArray(), values);

                if (shape is Shape.Rows or Shape.Record)
                {
                    var fields = CliText.Fields(textLines[i]);
                    Assert.Equal(header.Length, fields.Count);
                    for (int j = 0; j < header.Length; j++)
                    {
                        // A title names the unit its field name ends with: X (m) and x_m, Wx (rad/s) and wx_rad_s
                        var unit = Unit(fields[j].Title);
                        Assert.EndsWith(unit.Length == 0 ? string.Empty : "_" + unit.Replace('/', '_'), header[j]);
                        Assert.Equal(values[j], fields[j].Value);
                    }
                }
            }
        }
    }

    /// <summary>
    /// The runs above cover every command of the tool: a command added to the tool fails here until it is under the
    /// contract.
    /// </summary>
    [Fact]
    public void EveryCommand_IsUnderTheContract()
    {
        var commands = typeof(Program).Assembly.GetTypes()
            .SelectMany(x => x.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            .Select(x => x.GetCustomAttribute<CommandAttribute>())
            .Where(x => x != null)
            .Select(x => x!.Name)
            .ToHashSet();
        Assert.Equal(14, commands.Count);
        Assert.Equal(commands.Order(), Commands.Select(x => x.Command).ToHashSet().Order());
    }

    /// <summary>
    /// The json values read back bit for bit those of the library: the states, Keplerian and equinoctial elements of the
    /// Moon from the Earth, the orientation of the Earth.
    /// </summary>
    [Fact]
    public void JsonRows_ReadBackBitForBit()
    {
        using (Configuration.Lock())
        {
            var states = Commands.Where(x => x.Command == "ephemeris").Select(x => x.Args).ToArray();
            var moon = new CelestialBody(301);
            var earth = new CelestialBody(399);
            var begin = new Time(2024, 1, 1, 0, 0, 0, TimeScale.TDB);
            for (int kind = 0; kind < 3; kind++)
            {
                using var json = JsonDocument.Parse(CliRun.Ok(With(states[kind], "--format", "json")));
                var rows = json.RootElement.EnumerateArray().ToArray();
                Assert.Equal(3, rows.Length);
                for (int i = 0; i < rows.Length; i++)
                {
                    var epoch = begin.AddMinutes(30 * i);
                    var sv = moon.GetEphemeris(epoch, earth, Frame.ICRF);
                    Assert.Equal(epoch.ToString(), rows[i].GetProperty("epoch").GetString());
                    Assert.Equal("J2000", rows[i].GetProperty("frame").GetString());
                    double[] expected = kind switch
                    {
                        0 => [sv.Position.X, sv.Position.Y, sv.Position.Z, sv.Velocity.X, sv.Velocity.Y, sv.Velocity.Z],
                        1 => KeplerianValues(sv.ToKeplerianElements()),
                        _ => EquinoctialValues(sv.ToEquinoctial())
                    };
                    var actual = rows[i].EnumerateObject().Skip(2).Select(x => x.Value.GetDouble()).ToArray();
                    Assert.Equal(expected, actual);
                }
            }

            using var orientation = JsonDocument.Parse(CliRun.Ok(With(Commands.Single(x => x.Command == "orientation").Args, "--format", "json")));
            var orientations = orientation.RootElement.EnumerateArray().ToArray();
            Assert.Equal(2, orientations.Length);
            for (int i = 0; i < orientations.Length; i++)
            {
                var so = earth.GetOrientation(Frame.ICRF, new Time(2023, 1, 1, 1, i, 0, TimeScale.TDB));
                double[] expected = [so.Rotation.W, so.Rotation.VectorPart.X, so.Rotation.VectorPart.Y, so.Rotation.VectorPart.Z, so.AngularVelocity.X,
                    so.AngularVelocity.Y, so.AngularVelocity.Z];
                Assert.Equal(expected, orientations[i].EnumerateObject().Skip(2).Select(x => x.Value.GetDouble()).ToArray());
            }
        }
    }

    private static double[] KeplerianValues(OrbitalParameters.KeplerianElements ke) =>
        [ke.SemiMajorAxis(), ke.Eccentricity(), ke.Inclination(), ke.AscendingNode(), ke.ArgumentOfPeriapsis(), ke.MeanAnomaly()];

    private static double[] EquinoctialValues(OrbitalParameters.EquinoctialElements eq) => [eq.P, eq.F, eq.G, eq.H, eq.K, eq.L0];

    public static TheoryData<string, string[], string, string> EmptySearches => new()
    {
        {
            "distance", ["find-windows-from-distance-constraint", "399", "301", "-K", "Data", "--relation", ">", "--value", "500000km", .. Search, "--step", "1d"],
            "2024-03-01T00:00:00.0000000 TDB", "2024-03-21T00:00:00.0000000 TDB"
        },
        {
            "coordinate", ["find-windows-from-coordinate-constraint", "10", "399", "-K", "Data", "--system", "RA/DEC", "--coordinate", "DECLINATION",
                "--relation", ">", "--value", "1.5", "--begin", "2024-03-01T00:00:00 TDB", "--end", "2024-05-01T00:00:00 TDB", "--step", "20d"],
            "2024-03-01T00:00:00.0000000 TDB", "2024-05-01T00:00:00.0000000 TDB"
        },
        {
            "occultation", ["find-windows-from-occultation-constraint", "399", "10", "301", "-K", "Data", "--target-shape", "Ellipsoid", "--front-shape",
                "Ellipsoid", "--occultation", "FULL", "--begin", "61473664.183390938", "--end", "61646464.183445148", "--step", "1h", "--aberration", "LT"],
            "2001-12-13T00:01:04.1833909 TDB", "2001-12-15T00:01:04.1834451 TDB"
        },
        {
            "fov", ["find-windows-from-fov-constraint", "-172", "-172600", "301", "-K", "Data", "--target-frame", "IAU_MOON", "--target-shape", "Ellipsoid",
                "--begin", "676555200.0", "--end", "676561647.0", "--step", "1h", "--aberration", "LT"],
            "2021-06-10T00:00:00.0000000 TDB", "2021-06-10T01:47:27.0000000 TDB"
        },
        {
            "illumination", ["find-windows-from-illumination-constraint", "10", "399", "10", "-K", "Data", "--fixed-frame", "ITRF93", "--site",
                "0.0349 0.8378 0.0", "--angle", "Incidence", "--relation", "<", "--value", "0", "--begin", "674524800.0", "--end", "674611200.0",
                "--step", "4.5h"],
            "2021-05-17T12:00:00.0000000 TDB", "2021-05-18T12:00:00.0000000 TDB"
        }
    };

    /// <summary>
    /// A search that finds no window succeeds (exit code 0): a sentence that names the window searched in text, the
    /// header in csv, an empty array in json (#1035, C5); before, an empty output in text, the header in csv, json refused.
    /// </summary>
    [Theory]
    [MemberData(nameof(EmptySearches))]
    public void AnEmptySearch_SaysSo_InEveryFormat(string search, string[] args, string begin, string end)
    {
        using (Configuration.Lock())
        {
            _ = search;
            var nl = Environment.NewLine;
            Assert.Equal($"No window found from {begin} to {end}.{nl}", CliRun.Ok(args));
            Assert.Equal($"start,end,length_s{nl}", CliRun.Ok(With(args, "--format", "csv")));
            Assert.Equal($"[]{nl}", CliRun.Ok(With(args, "--format", "json")));
        }
    }

    public static TheoryData<string[], int> Errors => new()
    {
        // An input error, kernels the command cannot load, an identifier SPICE does not know, a failed search
        { ["ephemeris", "301", "399", "-K", "Data", "--begin", "2024-01-01T00:00:00 TDB", "--end", "2024-01-01T01:00:00 TDB", "--step", "0s"], 2 },
        { ["ephemeris", "301", "399", "-K", "NoSuchKernels", "--begin", "2024-01-01T00:00:00 TDB", "--end", "2024-01-01T01:00:00 TDB", "--step", "60s"], 3 },
        { ["sub-point", "NOT A BODY", "399", "-K", "Data", "--epoch", "2024-01-01T00:00:00 TDB"], 2 },
        { ["celestial-body-info", "3", "-K", "Data"], 2 },
        { ["frame-converter", "NOT_A_FRAME", "ICRF", "-K", "Data", "--epoch", "2000-01-01T12:00:00Z"], 2 },
        {
            ["find-windows-from-fov-constraint", "-999", "-999123", "399", "-K", "Data", "--target-frame", "ITRF93", "--target-shape", "Ellipsoid",
                "--begin", "676555200.0", "--end", "676561647.0", "--step", "1h", "--aberration", "LT"],
            1
        },
        // A NAIF identifier of no spacecraft given to propagate, an epoch the grammar refuses and a leap second in a UTC
        // Julian date, which the text refuses (the csv and json of that one write null: not an error there)
        {
            ["propagate", "C1037", "-K", "Data", "--output", "ContractExport", "--naif-id", "5", "--from", "keplerian", "--orbit", "7000km 0 0 0 0 0",
                "--center", "EARTH", "--epoch", "2023-01-01T00:00:00Z", "--frame", "ICRF", "--begin", "2023-01-01T00:00:00Z", "--end", "2023-01-01T00:10:00Z"],
            2
        },
        { ["time-converter", "tomorrow"], 2 }
    };

    /// <summary>
    /// An error before the first row or of a record writes nothing on the standard output, in csv and json alike (C3): a
    /// non-zero exit code means that the output is incomplete, here empty, and its message is the same in every format.
    /// </summary>
    [Theory]
    [MemberData(nameof(Errors))]
    public void AnError_WritesNothing_InCsvAndJson(string[] args, int exitCode)
    {
        using (Configuration.Lock())
        {
            var text = CliRun.Fails(exitCode, args);
            Assert.StartsWith("Error: ", text);
            Assert.Equal(text, CliRun.Fails(exitCode, With(args, "--format", "csv")));
            Assert.Equal(text, CliRun.Fails(exitCode, With(args, "--format", "json")));
        }
    }

    /// <summary>
    /// A row command that fails inside its window keeps the rows written before the error, and the json array is left
    /// unterminated, so that no reader takes it for the whole result (C3), its last row ended by a line break: the
    /// orientation of the Earth past the end of the PCK of the tests, 2023-05-12.
    /// </summary>
    [Fact]
    public void AnErrorInsideTheWindow_LeavesTheRowsBeforeIt_AndAnUnterminatedArray()
    {
        using (Configuration.Lock())
        {
            string[] args = ["orientation", "399", "-K", "Data", "--begin", "2023-05-11T23:00:00 TDB", "--end", "2023-05-14T00:00:00 TDB", "--step", "1h"];
            var nl = Environment.NewLine;
            var text = CliRun.Run(args);
            var csv = CliRun.Run(With(args, "--format", "csv"));
            var json = CliRun.Run(With(args, "--format", "json"));
            foreach (var run in new[] { text, csv, json })
            {
                Assert.Equal(1, run.ExitCode);
                Assert.StartsWith("Error: SPICE gives no transformation from ITRF93 to J2000 at 2023-05-12T01:00:00.0000000 TDB: ", run.Error);
            }

            var earth = new CelestialBody(399);
            var first = earth.GetOrientation(Frame.ICRF, new Time(2023, 5, 11, 23, 0, 0, TimeScale.TDB));
            var second = earth.GetOrientation(Frame.ICRF, new Time(2023, 5, 12, 0, 0, 0, TimeScale.TDB));
            Assert.Equal(CliText.Orientation(first) + CliText.Orientation(second), text.Out);
            Assert.Equal(3, CliText.Lines(csv.Out).Length);
            Assert.Equal("epoch,frame,qw,qx,qy,qz,wx_rad_s,wy_rad_s,wz_rad_s", CliText.Lines(csv.Out)[0]);

            Assert.StartsWith($"[{nl}{{\"epoch\":\"2023-05-11T23:00:00.0000000 TDB\",", json.Out);
            // The last row ends its line, so that the error starts its own where the two streams are shown together
            Assert.EndsWith("}" + nl, json.Out);
            Assert.DoesNotContain(nl + nl, json.Out);
            Assert.Equal(3, CliText.Lines(json.Out).Length);
            Assert.ThrowsAny<JsonException>(() => JsonDocument.Parse(json.Out));
            using var terminated = JsonDocument.Parse(json.Out + nl + "]");
            Assert.Equal(2, terminated.RootElement.GetArrayLength());
        }
    }

    public static TheoryData<string, string> BodyTypes => new()
    {
        { "EARTH", "planet" }, { "MOON", "moon" }, { "SUN", "star" }, { "2000001", "asteroid" }, { "DSS-13", "site" }
    };

    /// <summary>
    /// The json and csv of <c>celestial-body-info</c> name the type of the body after its name (#1038, C7), the words of
    /// its text in snake case: planet, moon, asteroid, barycenter, star, lagrange_point, site, unknown.
    /// </summary>
    [Theory]
    [MemberData(nameof(BodyTypes))]
    public void CelestialBodyInfo_NamesTheTypeOfTheBody(string body, string type)
    {
        using (Configuration.Lock())
        {
            using var json = JsonDocument.Parse(CliRun.Ok("celestial-body-info", body, "-K", "Data", "--format", "json"));
            var names = json.RootElement.EnumerateObject().Select(x => x.Name).ToArray();
            Assert.Equal(["naif_id", "name", "type"], names[..3]);
            Assert.Equal(type, json.RootElement.GetProperty("type").GetString());
            var csv = CliText.Lines(CliRun.Ok("celestial-body-info", body, "-K", "Data", "--format", "csv"));
            Assert.Equal(type, CsvFields(csv[1])[2]);
            // The text names the same type, in words
            var text = CliRun.Ok("celestial-body-info", body, "-K", "Data");
            Assert.Contains(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(type.Replace('_', ' ')).Replace("Point", "point"), text);
        }
    }

    private static readonly Regex ClrTypeName = new(@"<(String|Int16|Int32|Int64|UInt32|Double|Single|Decimal|Boolean|TimeSpan|DateTime)(\[\])?>|System\.");

    /// <summary>
    /// No help names an option's value by its CLR type (<c>&lt;String&gt;</c>, <c>System.</c>): every value is named by
    /// what it holds (#1036, #1041), and every command takes <c>--format text|csv|json</c>.
    /// </summary>
    [Fact]
    public void NoHelp_NamesAClrType()
    {
        using (Configuration.Lock())
        {
            var root = CliRun.Ok("--help");
            Assert.DoesNotMatch(ClrTypeName, root);
            foreach (var command in Commands.Select(x => x.Command).Distinct())
            {
                var help = CliRun.Ok(command, "--help");
                Assert.DoesNotMatch(ClrTypeName, help);
                Assert.Contains("--format <text|csv|json>", help);
            }
        }
    }
}
