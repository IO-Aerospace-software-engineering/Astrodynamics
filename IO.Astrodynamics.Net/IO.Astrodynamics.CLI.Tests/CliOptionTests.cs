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

    /// <summary>
    /// A line of options and their values alone names no command: it is read against the options of the root, each option
    /// named as typed (before: joined to its value without its dashes, <c>Unknown option 'begn=2024-01-01'</c>).
    /// </summary>
    [Theory]
    [InlineData("Unknown option '--begn'. See 'astro --help'.", "--begn", "2024-01-01")]
    [InlineData("Unknown option '-K'. See 'astro --help'.", "-K", "Data")]
    [InlineData("Unknown option '--center'. See 'astro --help'.", "--center", "EARTH", "--center", "MOON")]
    [InlineData("Unknown option '-K'. See 'astro --help'.", "-K", "Data", "--help")]
    public void OptionsWithoutACommand_AreReadAgainstTheRoot(string message, params string[] options)
    {
        using (Configuration.Lock())
        {
            Assert.Equal(Line(message), CliRun.Fails(2, options));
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
    /// <summary>
    /// The long flags of time-converter are flags: before the table of options, every one of them took the next argument as
    /// its value, so <c>--to-utc --to-seconds-from-j2000</c> wrote the TDB label in ISO with exit code 0, and
    /// <c>--to-julian</c> given last required a value.
    /// </summary>
    [Fact]
    public void TheLongFlagsOfTimeConverter_AreFlags()
    {
        Assert.Equal("757339200 UTC" + Environment.NewLine,
            CliRun.Ok("time-converter", "2024-01-01T00:00:00Z", "--to-utc", "--to-seconds-from-j2000"));
        Assert.Equal(CliRun.Ok("time-converter", "2024-01-01T00:00:00Z", "-u", "-e"),
            CliRun.Ok("time-converter", "2024-01-01T00:00:00Z", "--to-utc", "--to-seconds-from-j2000"));
        Assert.Equal(CliRun.Ok("time-converter", "2024-01-01T00:00:00Z", "-j"),
            CliRun.Ok("time-converter", "2024-01-01T00:00:00Z", "--to-julian"));
        Assert.Equal("Error: Local time is written in ISO only: give --as iso." + Environment.NewLine,
            CliRun.Fails(2, "time-converter", "2024-01-01T00:00:00Z", "--to-local", "--to-julian"));
    }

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
        var line = Program.Parse(["orbital-parameters-converter", "-K", "a", "--center", "EARTH", "--kernels=b", "--orbit", "l1", "--orbit=l2", "--verbose"]);
        var occurrences = line.OccurrencesByOption().ToDictionary(x => x.Key.Name, x => x.Value);
        Assert.Equal(["kernels", "center", "orbit", "verbose"], occurrences.Keys);
        Assert.Equal(["-K a", "--kernels b"], occurrences["kernels"].Select(x => $"{x.Typed} {x.Value}"));
        Assert.Equal(["l1", "l2"], occurrences["orbit"].Select(x => x.Value));
        Assert.Equal(["EARTH"], occurrences["center"].Select(x => x.Value));
        Assert.True(occurrences["kernels"][0].Option.IsRepeatable);
        Assert.False(occurrences["center"][0].Option.IsRepeatable);
        Assert.Null(Assert.Single(occurrences["verbose"]).Value);
    }

    /// <summary>
    /// An option that takes one value is given once (#1033, decided by S. Guillet, 2026-12-20): given twice or more, even
    /// with equal values, in its long form or its =value form, it is an input error naming it and its values (before, the
    /// last value won silently: <c>--center EARTH --center MOON</c> converted about the Moon).
    /// </summary>
    [Fact]
    public void ASingleValuedOptionGivenTwice_IsRefused()
    {
        using (Configuration.Lock())
        {
            string[] orbit = ["orbital-parameters-converter", "-K", "Data", "--from", "keplerian", "--orbit", "6800km 0.001 51.6deg 0 0 0", "--epoch", "0",
                "--frame", "ICRF", "--as", "state", "--format", "json"];
            Assert.Equal(Line("--center is given twice (EARTH, MOON): give it once."), CliRun.Fails(2, [.. orbit, "--center", "EARTH", "--center", "MOON"]));
            Assert.Equal(Line("--center is given twice (EARTH, EARTH): give it once."), CliRun.Fails(2, [.. orbit, "--center", "EARTH", "--center=EARTH"]));
            Assert.Equal(Line("--center is given 3 times (EARTH, 399, EARTH): give it once."),
                CliRun.Fails(2, [.. orbit, "--center=EARTH", "--center", "399", "--center", "EARTH"]));
            CliRun.Ok([.. orbit, "--center", "EARTH"]);

            // An option of a parameter set (the window), and the format
            Assert.Equal(Line("--begin is given twice (2023-01-01T00:00:00Z, 2024-01-01T00:00:00Z): give it once."),
                CliRun.Fails(2, ["ephemeris", "399", "10", "-K", "Data", "--begin", "2023-01-01T00:00:00Z", .. Window]));
            Assert.Equal(Line("--format is given twice (json, csv): give it once."),
                CliRun.Fails(2, ["ephemeris", "399", "10", "-K", "Data", .. Window, "--format", "json", "--format", "csv"]));
        }
    }

    /// <summary>
    /// time-converter: <c>--to</c>, <c>--as</c> or <c>--format</c> given twice is refused by the rule of every option (#1033: before,
    /// the last value won), and an option with one of its aliases keeps its own message.
    /// </summary>
    [Fact]
    public void TimeConverter_ToAsOrFormatGivenTwice_IsRefused()
    {
        using (Configuration.Lock())
        {
            Assert.Equal(Line("--to is given twice (utc, tai): give it once."), CliRun.Fails(2, "time-converter", "2024-01-01T00:00:00Z", "--to", "utc", "--to", "tai"));
            Assert.Equal(Line("--to is given twice (utc, utc): give it once."), CliRun.Fails(2, "time-converter", "2024-01-01T00:00:00Z", "--to", "utc", "--to=utc"));
            Assert.Equal(Line("--as is given twice (jd, seconds): give it once."),
                CliRun.Fails(2, "time-converter", "2024-01-01T00:00:00Z", "--as", "jd", "--as", "seconds"));
            Assert.Equal(Line("--format is given twice (json, csv): give it once."),
                CliRun.Fails(2, "time-converter", "2024-01-01T00:00:00Z", "--format", "json", "--format", "csv"));
            Assert.Equal(Line("Two scales are asked for: utc and tdb. Give one."), CliRun.Fails(2, "time-converter", "2024-01-01T00:00:00Z", "--to", "utc", "-t"));
        }
    }

    /// <summary>
    /// A flag given again loses nothing and is accepted, and the arrays are repeatable: -K and --kernels, the two lines of
    /// a TLE in --orbit, the bodies of propagate. A flag given more than once with a value (<c>--to-utc=false</c>, which
    /// Cocona honours, the last winning) is a value given more than once, a bare occurrence read as true.
    /// </summary>
    [Fact]
    public void ARepeatedFlagOrArray_IsAccepted()
    {
        using (Configuration.Lock())
        {
            var expected = CliRun.Ok("time-converter", "0", "-u");
            Assert.Equal(expected, CliRun.Ok("time-converter", "0", "-u", "-u", "--to-utc", "--verbose", "--verbose"));
            Assert.Equal(expected, CliRun.Ok("time-converter", "0", "-uu"));
            Assert.Equal(CliRun.Ok("time-converter", "0"), CliRun.Ok("time-converter", "0", "--to-utc=false"));
            Assert.Equal(Line("--to-utc is given twice (true, false): give it once."), CliRun.Fails(2, "time-converter", "0", "--to-utc=true", "--to-utc=false"));
            Assert.Equal(Line("--to-utc is given twice (true, true): give it once."), CliRun.Fails(2, "time-converter", "0", "-u", "--to-utc=true"));
            Assert.Equal(Line("--to-utc is given 3 times (true, true, false): give it once."),
                CliRun.Fails(2, "time-converter", "0", "--to-utc", "-u", "--to-utc=false"));

            var ephemeris = CliRun.Ok(["ephemeris", "399", "10", "-K", "Data", .. Window]);
            Assert.Equal(ephemeris, CliRun.Ok(["ephemeris", "399", "10", "-K", "Data", "-K", "Data", "--kernels", "Data", .. Window]));

            const string line1 = "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054";
            const string line2 = "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703";
            Assert.StartsWith("Epoch : 2021-01-20T13:00:00.0000000Z ", CliRun.Ok("orbital-parameters-converter", "-K", "Data", "--from", "tle", "--orbit", line1,
                "--orbit", line2, "--as", "state", "--target-epoch", "2021-01-20T13:00:00Z"));

            var bodies = Program.Parse(["propagate", "S", "--body", "10", "--body", "301"]).OccurrencesByOption().Single(x => x.Key.Name == "body");
            Assert.Equal(["10", "301"], bodies.Value.Select(x => x.Value));
        }
    }

    /// <summary>A bundle of short flags that holds -h is the help, as -h alone: exit code 0, nothing on the standard error.</summary>
    [Fact]
    public void ABundleThatHoldsH_IsTheHelp()
    {
        using (Configuration.Lock())
        {
            var help = CliRun.Ok("time-converter", "0", "-h");
            Assert.StartsWith("Usage: astro time-converter ", help);
            Assert.Equal(help, CliRun.Ok("time-converter", "0", "-th"));
            Assert.Equal(help, CliRun.Ok("time-converter", "0", "-ht"));
            Assert.Equal(help, CliRun.Ok("time-converter", "0", "-t", "-h"));
        }
    }

    /// <summary>
    /// A command the tool does not know is reported by Cocona with its similar commands, whatever options follow it: a
    /// misspelled option or an option that takes a value given last without one, an option given twice.
    /// </summary>
    [Theory]
    [InlineData("--begn")]
    [InlineData("--format")]
    [InlineData("-K")]
    [InlineData("--begn", "0")]
    [InlineData("--center", "EARTH", "--center", "MOON")]
    public void AnUnknownCommand_IsReportedWithItsSimilarCommands_WhateverItsOptions(params string[] options)
    {
        using (Configuration.Lock())
        {
            var command = CliRun.Run(["ephemris", "399", "10", .. options]);
            Assert.Equal(2, command.ExitCode);
            Assert.StartsWith("Error: 'ephemris' is not a command.", command.Error);
            Assert.Contains($"Similar commands:{Environment.NewLine}  ephemeris", command.Error);
        }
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
