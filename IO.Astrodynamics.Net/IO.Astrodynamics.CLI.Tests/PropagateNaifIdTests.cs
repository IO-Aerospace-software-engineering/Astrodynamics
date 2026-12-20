// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.CLI.Tests;

/// <summary>
/// The NAIF identifier of the spacecraft of <c>propagate</c> (#1031): <c>--naif-id</c>, required (decided by S. Guillet,
/// 2026-12-20), and the refusal of a spacecraft that the loaded kernels would confuse with another object. Before, every
/// run wrote -1000, and two outputs loaded together read the SPK loaded last under both names, with exit code 0.
/// </summary>
public class PropagateNaifIdTests
{
    private const string Leo = "7000km 0.001 51.6deg 0 0 0";
    private const string Geo = "42164km 0 0 0 0 0";

    // The arguments of a two-hour propagation from the Keplerian orbit given, --naif-id given when naifId is not null
    private static string[] Propagate(string name, string output, string orbit, string? naifId, params string[] options) =>
    [
        "propagate", name, "-K", "Data", "--output", output, .. naifId == null ? Array.Empty<string>() : ["--naif-id", naifId], "--from", "keplerian",
        "--orbit", orbit, "--center", "399", "--epoch", "0.0", "--frame", "ICRF", "--begin", "0.0", "--end", "7200.0", .. options
    ];

    private static string Written(int naifId, string output) =>
        $"NAIF id : {naifId}{Environment.NewLine}Output : {new DirectoryInfo(output).FullName}{Environment.NewLine}";

    // The state of an object an hour after the start, read by the tool with the kernels given after Data
    private static string Read(string target, params string[] kernels) =>
        CliRun.Ok(["ephemeris", target, "EARTH", "-K", "Data", .. kernels.SelectMany(x => new[] { "-K", x }), "--begin", "3600.0", "--end", "3600.0", "--step", "60s"]);

    // Unloads the outputs a run loaded with -K: their frame kernels would name the spacecraft for the next tests
    private static void Unload(params string[] outputs)
    {
        foreach (var output in outputs)
        {
            if (SpiceApi.Instance.GetLoadedKernels().Any(x => x.FullName == new DirectoryInfo(output).FullName))
            {
                SpiceApi.Instance.UnloadKernels(output);
            }
        }
    }

    /// <summary>
    /// The reproduction of #1031: a second run of the default identifier with the first output loaded is refused, naming
    /// --naif-id and suggesting a free identifier; under another identifier it runs, and with both outputs loaded each name
    /// (and each identifier) reads its own spacecraft, the LEO and the GEO states of the outputs loaded alone.
    /// </summary>
    [Fact]
    public async Task SecondOutputOfOneIdentifier_IsRefused_AnotherIdentifierReadsEach()
    {
        var root = Directory.CreateTempSubdirectory("propagate-naif-");
        var outA = Path.Combine(root.FullName, "outA");
        var outB = Path.Combine(root.FullName, "outB");
        try
        {
            using (await Configuration.LockAsync())
            {
                try
                {
                    Assert.StartsWith(Written(-1000, outA), CliRun.Ok(Propagate("Sat", outA, Leo, "-1000")));

                    var error = CliRun.Fails(2, Propagate("Sat2", outB, Geo, "-1000", "-K", outA));
                    Assert.Equal(
                        "Error: --naif-id: the loaded kernels give the NAIF identifier -1000 to another spacecraft (its frame -1000000 is SAT_FRAME, not SAT2_FRAME), " +
                        $"and two outputs of one identifier cannot be loaded together; give another --naif-id, -1001 for instance.{Environment.NewLine}", error);
                    Assert.False(Directory.Exists(outB));

                    Assert.StartsWith(Written(-1001, outB), CliRun.Ok(Propagate("Sat2", outB, Geo, "-1001", "-K", outA)));
                }
                finally
                {
                    Unload(outA);
                }

                try
                {
                    var leo = Read("Sat", outA);
                    var geo = Read("Sat2", outB);
                    Assert.NotEqual(leo, geo);
                    Assert.Equal(leo, Read("Sat", outA, outB));
                    Assert.Equal(geo, Read("Sat2", outA, outB));
                    Assert.Equal(leo, Read("Sat", outB, outA));
                    Assert.Equal(geo, Read("Sat2", outB, outA));
                    Assert.Equal(leo, Read("-1000", outA, outB));
                    Assert.Equal(geo, Read("-1001", outA, outB));
                }
                finally
                {
                    Unload(outA, outB);
                }
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// The same name with the same identifier, a spacecraft written again to another directory with its earlier output
    /// loaded, runs (in place, the export refuses to replace the directory SPICE holds, exit code 1); its name under another
    /// identifier is refused, naming the name and the identifier the kernels give it, which the remedy suggests.
    /// </summary>
    [Fact]
    public async Task NameOfAnOutputLoaded_RunsUnderItsIdentifierOnly()
    {
        var root = Directory.CreateTempSubdirectory("propagate-naif-");
        var outA = Path.Combine(root.FullName, "outA");
        var again = Path.Combine(root.FullName, "again");
        var other = Path.Combine(root.FullName, "other");
        try
        {
            using (await Configuration.LockAsync())
            {
                try
                {
                    Assert.StartsWith(Written(-1000, outA), CliRun.Ok(Propagate("Sat", outA, Leo, "-1000")));
                    Assert.StartsWith(Written(-1000, again), CliRun.Ok(Propagate("Sat", again, Leo, "-1000", "-K", outA)));
                    Assert.StartsWith(Written(-1000, again), CliRun.Ok(Propagate("sat", again, Leo, "-1000", "-K", outA)));

                    // In place, the identity passes and the export refuses the directory SPICE holds
                    var inPlace = CliRun.Fails(1, Propagate("Sat", outA, Leo, "-1000", "-K", outA));
                    Assert.Equal(
                        $"Error: The Cosmographia export cannot replace {Path.Combine(outA, "MissionSat_ScenarioSat")}: the loaded kernel path {outA} " +
                        $"holds it or lies inside it, and SPICE would go on reading the files it deletes. Unload {outA} first.{Environment.NewLine}", inPlace);

                    var error = CliRun.Fails(2, Propagate("Sat", other, Leo, "-1001", "-K", outA));
                    Assert.Equal(
                        "Error: name: SPICE gives the name 'SAT' to the NAIF identifier -1000, not -1001: the kernels written would give it to both; " +
                        $"give --naif-id -1000 to write that spacecraft again to another --output, or another name.{Environment.NewLine}", error);
                    Assert.False(Directory.Exists(other));
                }
                finally
                {
                    Unload(outA);
                }
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// A name SPICE gives built in, to a body or to a spacecraft of the spacecraft range (CASSINI, -82), is refused: the frame
    /// kernel written would give it to the spacecraft; the remedy is another name, never the identifier of a spacecraft the
    /// user did not write.
    /// </summary>
    [Theory]
    [InlineData("Earth", "EARTH", 399)]
    [InlineData("Cassini", "CASSINI", -82)]
    public async Task BuiltInName_IsRefused(string name, string spiceName, int namedId)
    {
        using (await Configuration.LockAsync())
        {
            var output = Path.Combine(Path.GetTempPath(), "propagate-naif-builtin-" + Guid.NewGuid().ToString("N"));
            var error = CliRun.Fails(2, Propagate(name, output, Leo, "-1000"));
            Assert.Equal(
                $"Error: name: SPICE gives the name '{spiceName}' to the NAIF identifier {namedId}, not -1000: the kernels written would give it to both; " +
                $"give the spacecraft another name.{Environment.NewLine}", error);
            Assert.False(Directory.Exists(output));
        }
    }

    /// <summary>
    /// An identifier SPICE names built in (GEOTAIL, -1; CASSINI, -82), given to a spacecraft of another name, is refused
    /// naming --naif-id and suggesting the nearest identifier SPICE does not name: the kernels written would give it to both
    /// names, and the built-in name would read the spacecraft written (#1031, review). Nothing is written.
    /// </summary>
    [Theory]
    [InlineData("-1", "-2")]
    [InlineData("-82", "-83")]
    public async Task BuiltInIdentifier_IsRefused(string naifId, string suggested)
    {
        using (await Configuration.LockAsync())
        {
            var output = Path.Combine(Path.GetTempPath(), "propagate-naif-builtin-id-" + Guid.NewGuid().ToString("N"));
            var error = CliRun.Fails(2, Propagate("Mine", output, Leo, naifId));
            Assert.Equal(
                $"Error: --naif-id: SPICE already gives the NAIF identifier {naifId} a name, built in or by the loaded kernels, not 'MINE': " +
                $"the kernels written would give it to both; give another --naif-id, {suggested} for instance.{Environment.NewLine}", error);
            Assert.False(Directory.Exists(output));
        }
    }

    /// <summary>
    /// A built-in name with its own built-in identifier (CASSINI, -82) runs: the name is mapped to the identifier already,
    /// and the spacecraft written is read by both.
    /// </summary>
    [Fact]
    public async Task BuiltInNameWithItsIdentifier_Runs()
    {
        var root = Directory.CreateTempSubdirectory("propagate-naif-");
        var output = Path.Combine(root.FullName, "out");
        try
        {
            using (await Configuration.LockAsync())
            {
                Assert.StartsWith(Written(-82, output), CliRun.Ok(Propagate("Cassini", output, Leo, "-82")));
                try
                {
                    Assert.Equal(Read("-82", output), Read("CASSINI", output));
                }
                finally
                {
                    Unload(output);
                }
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// --naif-id is required (decided by S. Guillet, 2026-12-20: no default identifier): a run without it is an input error
    /// naming it, exit code 2, before anything is loaded or written; its help marks it required.
    /// </summary>
    [Fact]
    public async Task WithoutTheIdentifier_IsAnInputError()
    {
        using (await Configuration.LockAsync())
        {
            var output = Path.Combine(Path.GetTempPath(), "propagate-naif-missing-" + Guid.NewGuid().ToString("N"));
            Assert.Equal($"Error: Option '--naif-id' is required. See '--help' for usage.{Environment.NewLine}",
                CliRun.Fails(2, Propagate("R1031", output, Leo, null)));
            Assert.False(Directory.Exists(output));

            var help = CliRun.Ok("propagate", "--help");
            Assert.Contains("[--naif-id <id>]", help);
            Assert.Matches(@"\n  --naif-id <id> +NAIF identifier of the spacecraft[^\n]*\(Required\)\r?\n", help);
            Assert.DoesNotContain("Default: -1000", help);
        }
    }

    /// <summary>An identifier outside the library's range of a spacecraft, [-2147483, -1], or not an integer: exit code 2.</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("1000")]
    [InlineData("-2147484")]
    [InlineData("-2147483648")]
    [InlineData("2147483648")]
    [InlineData("-1000.5")]
    [InlineData("abc")]
    public async Task IdentifierOutOfRange_IsAnInputError(string naifId)
    {
        using (await Configuration.LockAsync())
        {
            var output = Path.Combine(Path.GetTempPath(), "propagate-naif-range-" + Guid.NewGuid().ToString("N"));
            var error = CliRun.Fails(2, Propagate("R1031", output, Leo, naifId));
            Assert.Equal(
                $"Error: --naif-id: the NAIF identifier of a spacecraft is an integer from -2147483 to -1; '{naifId}' was given.{Environment.NewLine}",
                error);
            Assert.False(Directory.Exists(output));
        }
    }

    /// <summary>
    /// Identifiers of the range SPICE does not name run, its lower end included (its upper end, -1, is SPICE's GEOTAIL), the
    /// SPK written under the identifier given, read by the name as by the identifier.
    /// </summary>
    [Theory]
    [InlineData("-1000", -1000)]
    [InlineData("-2", -2)]
    [InlineData("-2147483", -2147483)]
    [InlineData(" -1234 ", -1234)]
    public async Task IdentifierGiven_NamesTheSpacecraftWritten(string naifId, int expected)
    {
        var root = Directory.CreateTempSubdirectory("propagate-naif-");
        var output = Path.Combine(root.FullName, "out");
        try
        {
            using (await Configuration.LockAsync())
            {
                Assert.StartsWith(Written(expected, output), CliRun.Ok(Propagate("R1031", output, Leo, naifId)));
                try
                {
                    Assert.Equal(Read(expected.ToString(System.Globalization.CultureInfo.InvariantCulture), output), Read("R1031", output));
                }
                finally
                {
                    Unload(output);
                }
            }
        }
        finally
        {
            root.Delete(true);
        }
    }
}
