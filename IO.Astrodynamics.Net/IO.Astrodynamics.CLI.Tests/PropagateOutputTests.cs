using IO.Astrodynamics.CLI.Cli;
using System.Text.Json;

namespace IO.Astrodynamics.CLI.Tests;

/// <summary>
/// What <c>propagate</c> writes (#1037, choice C6 of the design of the machine output, decided by S. Guillet, 2026-12-20):
/// in text its two lines of 13.0.0, then the spacecraft, the window, the step, each file and the option that loads the
/// export; in csv and json one record of the same fields, every path absolute. The export directory
/// <c>&lt;output&gt;/Mission&lt;name&gt;_Scenario&lt;name&gt;</c> holds one spacecraft, and its SPK covers exactly the window.
/// </summary>
public class PropagateOutputTests
{
    private const string Begin = "2023-01-01T00:00:00Z";
    private const string End = "2023-01-01T02:00:00Z";

    private static readonly string[] Fields =
    [
        "naif_id", "name", "frame", "begin", "end", "step_s", "output", "export_directory", "spk", "ck", "frame_kernel", "clock_kernel",
        "cosmographia_catalog"
    ];

    // A two-hour propagation of a LEO from the start of the window, its kernels every 90 s
    private static string[] Propagate(string name, string output, string naifId, string end, params string[] options) =>
    [
        "propagate", name, "-K", "Data", "--output", output, "--naif-id", naifId, "--from", "keplerian", "--orbit", "7000km 0 51.6deg 0 0 0",
        "--center", "EARTH", "--epoch", Begin, "--frame", "ICRF", "--begin", Begin, "--end", end, "--step", "90s", .. options
    ];

    // The export directory and the files of the spacecraft name in output, from the layout of the export
    private static (string Export, string Spk, string Ck, string Frame, string Clock, string Catalog) Layout(string output, string name)
    {
        var export = Path.Combine(new DirectoryInfo(output).FullName, $"Mission{name}_Scenario{name}");
        var spacecraft = Path.Combine(export, "Spacecrafts", name);
        return (export, Path.Combine(spacecraft, "Ephemeris", $"{name}.spk"), Path.Combine(spacecraft, "Orientation", $"{name}.ck"),
            Path.Combine(spacecraft, "Frames", $"{name}.tf"), Path.Combine(spacecraft, "Clocks", $"{name}.tsc"),
            Path.Combine(export, $"Mission{name}_Scenario{name}.json"));
    }

    // Unloads a directory a run loaded with -K: its frame kernel would name the spacecraft for the next tests
    private static void Unload(string directory)
    {
        if (SpiceApi.Instance.GetLoadedKernels().Any(x => x.FullName == new DirectoryInfo(directory).FullName))
        {
            SpiceApi.Instance.UnloadKernels(directory);
        }
    }

    /// <summary>
    /// The text: the identifier and the output first, as in 13.0.0, then one line per field, the window in the scale of
    /// <c>--begin</c>, and the export directory to load.
    /// </summary>
    [Fact]
    public async Task Text_NamesEveryFileWritten_AfterTheLinesOf13()
    {
        var root = Directory.CreateTempSubdirectory("propagate-1037-");
        try
        {
            var output = Path.Combine(root.FullName, "out");
            string text;
            using (await Configuration.LockAsync())
            {
                text = CliRun.Ok(Propagate("Sat", output, "-1000", End));
            }

            var files = Layout(output, "Sat");
            var nl = Environment.NewLine;
            Assert.Equal(
                $"NAIF id : -1000{nl}Output : {new DirectoryInfo(output).FullName}{nl}Name : Sat{nl}Frame : SAT_FRAME{nl}" +
                $"Window : 2023-01-01T00:00:00.0000000Z to 2023-01-01T02:00:00.0000000Z{nl}Step (s) : 90{nl}SPK : {files.Spk}{nl}CK : {files.Ck}{nl}" +
                $"Frame kernel : {files.Frame}{nl}Clock kernel : {files.Clock}{nl}Cosmographia catalog : {files.Catalog}{nl}Load with : -K {CliOutput.ShellArgument(files.Export, OperatingSystem.IsWindows())}{nl}",
                text);
            Assert.StartsWith(PropagateTests.Written(output), text);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// The option that loads the export is pasted into a shell as it is: an export directory whose path holds a space is
    /// quoted, in single quotes on Linux and macOS and in double quotes on Windows; the json path stays the bare path.
    /// </summary>
    [Fact]
    public async Task Text_QuotesTheExportDirectory_ThatHoldsASpace()
    {
        var root = Directory.CreateTempSubdirectory("propagate-1037-");
        try
        {
            var output = Path.Combine(root.FullName, "a b");
            string text;
            string json;
            using (await Configuration.LockAsync())
            {
                text = CliRun.Ok(Propagate("Sat", output, "-1000", End));
                json = CliRun.Ok(Propagate("Sat", Path.Combine(root.FullName, "c d"), "-1000", End, "--format", "json"));
            }

            var export = Layout(output, "Sat").Export;
            var quoted = OperatingSystem.IsWindows() ? $"\"{export}\"" : $"'{export}'";
            Assert.EndsWith($"{Environment.NewLine}Load with : -K {quoted}{Environment.NewLine}", text);
            using var record = JsonDocument.Parse(json);
            Assert.Equal(Layout(Path.Combine(root.FullName, "c d"), "Sat").Export, record.RootElement.GetProperty("export_directory").GetString());
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// A path written as one argument of a shell: as it is when no shell would split or read it, quoted otherwise, a single
    /// quote of a Linux or macOS path closed, escaped and reopened.
    /// </summary>
    [Theory]
    [InlineData("/work/out/MissionSat_ScenarioSat", false, "/work/out/MissionSat_ScenarioSat")]
    [InlineData("/Users/x/My Runs/MissionSat_ScenarioSat", false, "'/Users/x/My Runs/MissionSat_ScenarioSat'")]
    [InlineData("/work/it's/MissionSat_ScenarioSat", false, "'/work/it'\\''s/MissionSat_ScenarioSat'")]
    [InlineData("/work/$HOME/a;b", false, "'/work/$HOME/a;b'")]
    [InlineData("C:\\work\\out\\MissionSat_ScenarioSat", true, "C:\\work\\out\\MissionSat_ScenarioSat")]
    [InlineData("C:\\Users\\John Doe\\out\\MissionSat_ScenarioSat", true, "\"C:\\Users\\John Doe\\out\\MissionSat_ScenarioSat\"")]
    public void ShellArgument_QuotesWhatAShellWouldSplit(string path, bool windows, string expected)
    {
        Assert.Equal(expected, CliOutput.ShellArgument(path, windows));
    }

    /// <summary>
    /// The json record: its fields in order, every path absolute and existing, the window in the scale of <c>--begin</c>
    /// (an end given in TDB written in UTC); the csv the same fields and values; the export directory read by
    /// <c>ephemeris</c> at both ends of the window, and refused one step past its end, which the SPK does not cover.
    /// </summary>
    [Fact]
    public async Task Json_NamesEveryFile_AndTheWindowTheKernelsCover()
    {
        var root = Directory.CreateTempSubdirectory("propagate-1037-");
        try
        {
            var output = Path.Combine(root.FullName, "out");
            var files = Layout(output, "Sat");
            using (await Configuration.LockAsync())
            {
                // The end given in TDB, 2023-01-01T02:00:00 TDB, is 2023-01-01T01:58:50.8160840Z, the scale of --begin
                using var json = JsonDocument.Parse(CliRun.Ok(Propagate("Sat", output, "-1000", "2023-01-01T02:00:00 TDB", "--format", "json")));
                var record = json.RootElement;
                Assert.Equal(Fields, record.EnumerateObject().Select(x => x.Name).ToArray());
                Assert.Equal(-1000, record.GetProperty("naif_id").GetInt32());
                Assert.Equal("Sat", record.GetProperty("name").GetString());
                Assert.Equal("SAT_FRAME", record.GetProperty("frame").GetString());
                Assert.Equal("2023-01-01T00:00:00.0000000Z", record.GetProperty("begin").GetString());
                Assert.Equal("2023-01-01T01:58:50.8160840Z", record.GetProperty("end").GetString());
                Assert.Equal("90", record.GetProperty("step_s").GetRawText());
                Assert.Equal(new DirectoryInfo(output).FullName, record.GetProperty("output").GetString());
                Assert.Equal(files.Export, record.GetProperty("export_directory").GetString());
                Assert.Equal(files.Spk, record.GetProperty("spk").GetString());
                Assert.Equal(files.Ck, record.GetProperty("ck").GetString());
                Assert.Equal(files.Frame, record.GetProperty("frame_kernel").GetString());
                Assert.Equal(files.Clock, record.GetProperty("clock_kernel").GetString());
                Assert.Equal(files.Catalog, record.GetProperty("cosmographia_catalog").GetString());
                foreach (var path in Fields.Skip(6).Select(x => record.GetProperty(x).GetString()!))
                {
                    Assert.True(Path.IsPathRooted(path), path);
                    Assert.True(File.Exists(path) || Directory.Exists(path), path);
                }

                var csv = CliText.Lines(CliRun.Ok(Propagate("Sat", output, "-1000", "2023-01-01T02:00:00 TDB", "--format", "csv")));
                Assert.Equal(2, csv.Length);
                Assert.Equal(string.Join(",", Fields), csv[0]);
                Assert.Equal(string.Join(",", record.EnumerateObject().Select(x => x.Value.ValueKind == JsonValueKind.String ? x.Value.GetString() : x.Value.GetRawText())),
                    csv[1]);

                try
                {
                    string[] Read(string epoch) =>
                        ["ephemeris", "SAT", "EARTH", "-K", "Data", "-K", files.Export, "--begin", epoch, "--end", epoch, "--step", "60s", "--format", "json"];
                    using var begin = JsonDocument.Parse(CliRun.Ok(Read(record.GetProperty("begin").GetString()!)));
                    Assert.Equal(1, begin.RootElement.GetArrayLength());
                    using var end = JsonDocument.Parse(CliRun.Ok(Read(record.GetProperty("end").GetString()!)));
                    Assert.Equal(1, end.RootElement.GetArrayLength());
                    // One step of the kernels past the end of the window
                    var past = CliRun.Fails(1, Read("2023-01-01T02:01:30 TDB"));
                    Assert.StartsWith("Error: Insufficient ephemeris data has been loaded to compute the state of -1000 (SAT) relative to 399 (EARTH)", past);
                }
                finally
                {
                    Unload(files.Export);
                }
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// Two spacecraft written to one <c>--output</c> each name their own export directory, the path to load: <c>--output</c>
    /// holds both, and loading it gives SPICE both frame kernels (the design of #1037 measured a wrong answer there).
    /// </summary>
    [Fact]
    public async Task TwoRunsIntoOneOutput_EachNameItsOwnExportDirectory()
    {
        var root = Directory.CreateTempSubdirectory("propagate-1037-");
        try
        {
            var output = Path.Combine(root.FullName, "out");
            using (await Configuration.LockAsync())
            {
                using var sat = JsonDocument.Parse(CliRun.Ok(Propagate("Sat", output, "-1000", End, "--format", "json")));
                using var bee = JsonDocument.Parse(CliRun.Ok(Propagate("Bee", output, "-1001", End, "--format", "json")));
                Assert.Equal(sat.RootElement.GetProperty("output").GetString(), bee.RootElement.GetProperty("output").GetString());
                Assert.Equal(Layout(output, "Sat").Export, sat.RootElement.GetProperty("export_directory").GetString());
                Assert.Equal(Layout(output, "Bee").Export, bee.RootElement.GetProperty("export_directory").GetString());
                Assert.Equal(["Sat"], Directory.GetDirectories(Path.Combine(Layout(output, "Sat").Export, "Spacecrafts")).Select(Path.GetFileName));
                Assert.Equal(["Bee"], Directory.GetDirectories(Path.Combine(Layout(output, "Bee").Export, "Spacecrafts")).Select(Path.GetFileName));
            }
        }
        finally
        {
            root.Delete(true);
        }
    }
}
