using System.Text.RegularExpressions;
using IO.Astrodynamics.CLI.Cli;

namespace IO.Astrodynamics.CLI.Tests;

/// <summary>
/// The options of each command, read from its Cocona attributes (#1034): an option the command does not take is an input
/// error named as typed, with the closest options; a flag takes no value; the help hides the catch-all argument (#1042).
/// </summary>
public class CliOptionTests
{
    private static readonly string[] Window = ["--begin", "2024-01-01T00:00:00Z", "--end", "2024-01-01T00:01:00Z", "--step", "60s"];

    private static string Line(string message) => $"Error: {message}{Environment.NewLine}";

    /// <summary>
    /// An option the command does not take, given with its value, joined to it, before another option or last, is named as
    /// typed with the option it is near (before #1034: <c>Unknown option 'begn=2024-01-01T00:00:00Z'</c>, and a misspelled
    /// flag took the next option as its value, or, last, "requires a value").
    /// </summary>
    [Theory]
    [InlineData("Unknown option '--begn' for ephemeris; did you mean '--begin'? See 'astro ephemeris --help'.", "--begn", "2024-01-01T00:00:00Z")]
    [InlineData("Unknown option '--begn' for ephemeris; did you mean '--begin'? See 'astro ephemeris --help'.", "--begn=2024-01-01T00:00:00Z")]
    [InlineData("Unknown option '--frmae' for ephemeris; did you mean '--frame'? See 'astro ephemeris --help'.", "--frmae", "ICRF")]
    [InlineData("Unknown option '--form' for ephemeris; did you mean '--format'? See 'astro ephemeris --help'.", "--form", "csv")]
    [InlineData("Unknown option '--verbos' for ephemeris; did you mean '--verbose'? See 'astro ephemeris --help'.", "--verbos")]
    [InlineData("Unknown option '--output' for ephemeris. See 'astro ephemeris --help'.", "--output", "out")]
    [InlineData("Unknown option '--bogus' for ephemeris. See 'astro ephemeris --help'.", "--bogus", "3")]
    [InlineData("Unknown option '-k' for ephemeris; did you mean '-K'? See 'astro ephemeris --help'.", "-k", "Data")]
    [InlineData("Unknown option '-x' for ephemeris. See 'astro ephemeris --help'.", "-x")]
    [InlineData("Unknown option '-begin' for ephemeris; did you mean '--begin'? See 'astro ephemeris --help'.", "-begin", "0")]
    [InlineData("Unknown option '--version' for ephemeris. See 'astro ephemeris --help'.", "--version")]
    public void AnOptionTheCommandDoesNotTake_IsNamedAsTyped_WithTheClosestOption(string message, params string[] option)
    {
        using (Configuration.Lock())
        {
            // Before the other options, and last
            Assert.Equal(Line(message), CliRun.Fails(2, ["ephemeris", "399", "10", .. option, "-K", "Data", .. Window]));
            Assert.Equal(Line(message), CliRun.Fails(2, ["ephemeris", "399", "10", "-K", "Data", .. Window, .. option]));
        }
    }

    /// <summary>Two options at the same distance are both named, in the order of the command's parameters.</summary>
    [Fact]
    public void TwoOptionsAsNear_AreBothNamed()
    {
        using (Configuration.Lock())
        {
            Assert.Equal(Line("Unknown option '--eod' for propagate; did you mean '--eop' or '--end'? See 'astro propagate --help'."),
                CliRun.Fails(2, "propagate", "S", "--eod", "60"));
        }
    }

    /// <summary>
    /// The short flags bundle behind one minus sign, and a bundle with a letter the command does not take is named whole; a
    /// short option is near the short option of its letter in the other case.
    /// </summary>
    [Fact]
    public void ShortOptions()
    {
        using (Configuration.Lock())
        {
            Assert.Equal(CliRun.Ok("time-converter", "0", "-u", "-j"), CliRun.Ok("time-converter", "0", "-uj"));
            Assert.Equal(Line("Unknown option '-tx' for time-converter. See 'astro time-converter --help'."),
                CliRun.Fails(2, "time-converter", "0", "-tx"));
            Assert.Equal(Line("Unknown option '-x' for time-converter. See 'astro time-converter --help'."),
                CliRun.Fails(2, "time-converter", "0", "-x"));
            Assert.Equal(Line("Unknown option '-T' for time-converter; did you mean '-t'? See 'astro time-converter --help'."),
                CliRun.Fails(2, "time-converter", "0", "-T"));
        }
    }

    /// <summary>The root of the tool takes --help and --version, nothing else.</summary>
    [Fact]
    public void TheRoot_TakesHelpAndVersion()
    {
        using (Configuration.Lock())
        {
            Assert.Equal(Line("Unknown option '--bogus'. See 'astro --help'."), CliRun.Fails(2, "--bogus"));
            Assert.Equal(Line("Unknown option '--verison'; did you mean '--version'? See 'astro --help'."), CliRun.Fails(2, "--verison"));
        }
    }

    /// <summary>"requires a value" is written for an option the command takes with a value only.</summary>
    [Theory]
    [InlineData("--format requires a value.", "--format")]
    [InlineData("-K requires a value.", "-K")]
    [InlineData("--frame requires a value.", "--frame")]
    public void AValueOptionGivenLast_RequiresAValue(string message, string option)
    {
        using (Configuration.Lock())
        {
            Assert.Equal(Line(message), CliRun.Fails(2, ["ephemeris", "399", "10", "-K", "Data", .. Window, option]));
        }
    }

    /// <summary>
    /// What works keeps working: an option before the command, the =value form, -K repeated, a long alias of
    /// time-converter, and a misspelled command, which Cocona reports with its similar commands whatever its options.
    /// </summary>
    [Fact]
    public void WhatWorked_StillWorks()
    {
        using (Configuration.Lock())
        {
            var expected = CliRun.Ok(["ephemeris", "399", "10", "-K", "Data", .. Window]);
            Assert.Equal(expected, CliRun.Ok(["-K", "Data", "ephemeris", "399", "10", .. Window]));
            Assert.Equal(expected, CliRun.Ok(["ephemeris", "399", "10", "--kernels=Data", "-K", "Data", "--begin=2024-01-01T00:00:00Z",
                "--end=2024-01-01T00:01:00Z", "--step=60s"]));
            Assert.Equal(CliRun.Ok("time-converter", "0", "-u", "-j"), CliRun.Ok("time-converter", "0", "--to-utc", "--to-julian"));

            var command = CliRun.Run("ephemris", "399", "10", "--begn", "0");
            Assert.Equal(2, command.ExitCode);
            Assert.StartsWith("Error: 'ephemris' is not a command.", command.Error);
            Assert.Contains($"Similar commands:{Environment.NewLine}  ephemeris", command.Error);
        }
    }

    /// <summary>
    /// The options of each command are those its help lists, with their short names, a flag without a value and an array
    /// repeatable (<c>...</c>): the table of the parser and Cocona read the same attributes.
    /// </summary>
    [Fact]
    public void TheOptionsOfEachCommand_AreThoseOfItsHelp()
    {
        using (Configuration.Lock())
        {
            var root = CliRun.Ok("--help");
            var commands = root.ReplaceLineEndings("\n").Split('\n').SkipWhile(x => x != "Commands:").Skip(1)
                .TakeWhile(x => x.StartsWith("  ", StringComparison.Ordinal)).Select(x => x.Trim().Split(' ')[0]).ToArray();
            Assert.Equal(commands.Order(), Program.CommandOptions.Keys.Order());
            var row = new Regex(@"^  (?:-(?<short>\w), )?--(?<name>[a-z0-9-]+)(?: <[^>]+>(?<array>\.\.\.)?)?", RegexOptions.Compiled);
            foreach (var command in commands)
            {
                var help = CliRun.Ok(command, "--help").ReplaceLineEndings("\n").Split('\n');
                var listed = help.SkipWhile(x => x != "Options:").Skip(1).TakeWhile(x => x.Length > 0).Select(x => row.Match(x)).ToArray();
                Assert.All(listed, x => Assert.True(x.Success, command));
                Assert.Equal(
                    listed.Select(x => (x.Groups["name"].Value, x.Groups["short"].Value, !x.Value.Contains('<'), x.Groups["array"].Success)),
                    Program.CommandOptions[command].Options.Select(x => (x.Name, string.Concat(x.ShortNames), x.IsFlag, x.IsRepeatable)));
            }
        }
    }

    /// <summary>
    /// The occurrences of each option, as given (the place of the refusal of a single-valued option given twice, #1033):
    /// the values of a repeated option in order, a short option under its option, the flags without a value.
    /// </summary>
    [Fact]
    public void TheOccurrencesOfEachOption_AreThoseGiven()
    {
        var line = Program.Parse(["orbital-parameters-converter", "-K", "a", "--center", "EARTH", "--kernels=b", "--center", "MOON", "--verbose"]);
        var occurrences = line.OccurrencesByOption().ToDictionary(x => x.Key.Name, x => x.Value);
        Assert.Equal(["kernels", "center", "verbose"], occurrences.Keys);
        Assert.Equal(["-K a", "--kernels b"], occurrences["kernels"].Select(x => $"{x.Typed} {x.Value}"));
        Assert.Equal(["EARTH", "MOON"], occurrences["center"].Select(x => x.Value));
        Assert.True(occurrences["kernels"][0].Option.IsRepeatable);
        Assert.False(occurrences["center"][0].Option.IsRepeatable);
        Assert.Null(Assert.Single(occurrences["verbose"]).Value);
    }

    /// <summary>
    /// No help of the tool shows the catch-all argument of the stray positional arguments (#1042: before, every command
    /// ended its usage line with <c>unexpected0 ... unexpectedN</c> and listed it under its arguments), which still refuses
    /// them.
    /// </summary>
    [Fact]
    public void NoHelp_ShowsTheCatchAllArgument()
    {
        using (Configuration.Lock())
        {
            Assert.DoesNotContain(CliValues.Unexpected, CliRun.Ok("--help"));
            foreach (var command in Program.CommandOptions.Keys)
            {
                var help = CliRun.Ok(command, "--help");
                Assert.DoesNotContain(CliValues.Unexpected, help);
                Assert.StartsWith($"Usage: astro {command} [", help);
            }

            // orbital-parameters-converter takes no argument but the catch-all: no section of arguments
            Assert.DoesNotContain("Arguments:", CliRun.Ok("orbital-parameters-converter", "--help"));
            Assert.Equal(Line("Unexpected argument(s) 'extra': quote a value that holds spaces, and give everything but the objects of the command as options."),
                CliRun.Fails(2, ["ephemeris", "399", "10", "extra", "-K", "Data", .. Window]));
        }
    }
}
