using System;
using System.Globalization;
using System.Threading.Tasks;
using Cocona;
using IO.Astrodynamics.CLI.Cli;
using IO.Astrodynamics.CLI.Commands.Parameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.CLI.Commands;

[CliHelp.HideCatchAllArgument]
public class TimeConverterCommand
{
    public TimeConverterCommand()
    {
    }

    /// <summary>
    /// Converts an epoch to a time scale and writes it in a form (D3.7 of #668, decided by S. Guillet, 2026-11-19):
    /// <c>--to tdb|tt|tai|utc|gps|local</c> and <c>--as iso|jd|seconds</c> (<c>--format iso|jd|seconds</c> before 14.0.0,
    /// #1041), TDB and ISO by default; <c>-t</c>, <c>-u</c>, <c>-l</c>, <c>-j</c>, <c>-e</c> and <c>-d</c> are aliases of
    /// <c>--to tdb</c>, <c>--to utc</c>, <c>--to local</c>, <c>--as jd</c>, <c>--as seconds</c> and <c>--as iso</c>. Local is
    /// the calendar of the machine's zone, written in ISO only. A Julian date is written <c>n JD TAG</c> and seconds
    /// <c>s TAG</c>, the tag of the target scale, so that the command reads its output back as the same instant.
    /// </summary>
    /// <remarks>
    /// <c>--format text|csv|json</c> is the output format of every command (#1041, choice C8 of the design of the machine
    /// output, decided by S. Guillet, 2026-12-20): text the form of <c>--as</c>; csv and json the record of the scale and
    /// every form whatever <c>--as</c> (<see cref="CliOutput.Conversion"/>), the Julian date and the seconds as numbers in
    /// the scale, null where they cannot state the instant (a local time, an instant inside a UTC leap second, and the ISO
    /// label too of a local time inside a UTC leap second). A form given to <c>--format</c> is an input error naming
    /// <c>--as</c>, no forwarder.
    /// </remarks>
    /// <remarks>
    /// Before 11.0.0 one of <c>-t</c>, <c>-u</c>, <c>-l</c> and one of <c>-j</c>, <c>-e</c>, <c>-d</c> were required, an
    /// exclusive or that three flags also passed, and TT, TAI and GPS could not be asked for.
    /// </remarks>
    /// <remarks>An unknown scale or form, two of them, local time in text with another form than ISO, or an argument after
    /// the epoch (an unquoted tag, which the epoch would otherwise lose) is an input error, exit code 2 (R29 of #668).</remarks>
    /// <remarks>An epoch inside a UTC leap second (read from <c>2016-12-31T23:59:60.5Z</c>, or given in another scale) is
    /// written <c>2016-12-31T23:59:60.5000000Z</c> with <c>--to utc</c> in ISO, and refused in text, exit code 2, in a UTC
    /// Julian date, in UTC seconds and in local time, which cannot state it (#616).</remarks>
    [Command("time-converter", Description = "Converts an epoch to a time scale (tdb, tt, tai, utc, gps or local) and a form (iso, jd or seconds from J2000)")]
    public int TimeConverter(
        [Argument("epoch", Description = "Epoch: " + EpochOptions.Forms + "; an epoch with a space is quoted")]
        string epoch,
        VerboseOptions verbose,
        [Option('t', Description = "Convert to TDB (alias of --to tdb)")]
        bool toTDB = false,
        [Option('u', Description = "Convert to UTC (alias of --to utc)")]
        bool toUTC = false,
        [Option('l', Description = "Convert to the local time of the machine, ISO only (alias of --to local)")]
        bool toLocal = false,
        [Option('j', Description = "Write the Julian date (alias of --as jd)")]
        bool toJulian = false,
        [Option('e', Description = "Write the seconds from J2000 of the target scale (alias of --as seconds)")]
        bool toSecondsFromJ2000 = false,
        [Option('d', Description = "Write the ISO 8601 calendar (alias of --as iso)")]
        bool toDateTime = false,
        [Option("to", ValueName = "tdb|tt|tai|utc|gps|local", Description = "Target scale: tdb, tt, tai, utc, gps or local (tdb by default)")]
        string to = null,
        [Option("as", ValueName = "iso|jd|seconds", Description = "Form of the epoch written in text: iso, jd or seconds from J2000 (iso by default); csv and json write every form")]
        string @as = null,
        [Option("format", ValueName = CliOutput.FormatValues, Description = FormatDescriptions.Epoch)]
        string format = null,
        [Argument(CliValues.Unexpected, Description = "Nothing: an epoch with a space is quoted (\"2024-01-01T00:00:00 TAI\")")]
        string[] unexpected = null)
    {
        return CliContext.Execute(verbose.Verbose, () => Convert(epoch, toTDB, toUTC, toLocal, toJulian, toSecondsFromJ2000, toDateTime, to, @as, format, unexpected));
    }

    /// <summary>
    /// The explanation of a form given to <c>--format</c>, which took iso, jd or seconds before 14.0.0 (#1041): the option
    /// that takes it now; null for any other value.
    /// </summary>
    internal static string FormerFormat(string value) =>
        value is "iso" or "jd" or "seconds"
            ? $"'{value}' is a form of the epoch, given with --as since 14.0.0 (--as {value}); --format takes text, csv or json."
            : null;

    private static void Convert(string epoch, bool toTDB, bool toUTC, bool toLocal, bool toJulian, bool toSecondsFromJ2000, bool toDateTime,
        string to, string @as, string format, string[] unexpected)
    {
        if (unexpected is { Length: > 0 })
        {
            // An unquoted tag would be read as a second argument and the epoch taken without it (D3.7 of #668): seconds as
            // TDB, a date or a Julian date refused for naming no scale (#1040), neither saying that the tag was lost
            throw new CliInputException(
                $"Unexpected argument(s) '{string.Join(" ", unexpected)}': quote an epoch that holds a space, as \"{epoch} {string.Join(" ", unexpected)}\".");
        }

        var outputFormat = CliOutput.Format(format, FormerFormat);
        string scale = Choose("scale", to, ("tdb", toTDB), ("utc", toUTC), ("local", toLocal)) ?? "tdb";
        string form = Choose("form", @as, ("jd", toJulian), ("seconds", toSecondsFromJ2000), ("iso", toDateTime)) ?? "iso";
        if (form is not ("iso" or "jd" or "seconds"))
        {
            throw new CliInputException($"--as: '{@as}' is not one of iso, jd, seconds.");
        }

        if (scale is not ("tdb" or "tt" or "tai" or "utc" or "gps" or "local"))
        {
            throw new CliInputException($"Unknown scale '{to}': tdb, tt, tai, utc, gps or local.");
        }

        var input = CliValues.Epoch(epoch, "epoch");
        var forms = Forms(input, scale);
        if (outputFormat != OutputFormat.Text)
        {
            // csv and json write the scale and every form, whatever --as, null for a form that cannot state the instant
            CliOutput.WriteRecord(CliContext.Out, outputFormat, CliOutput.Conversion, forms);
            return;
        }

        // An instant inside a UTC leap second has no UTC label (LS1 of #616): written 23:59:60.fffffffZ in ISO, refused in a
        // UTC form that cannot state it (a Julian date, seconds, a local time), where its label would be the second before
        bool leapSecond = (scale is "utc" or "local") && TimeScaleConversions.IsInLeapSecond(input);
        if (leapSecond && (scale == "local" || form != "iso"))
        {
            throw new CliInputException(
                $"epoch: {input} lies inside a UTC leap second (23:59:60), which {(scale == "local" ? "a local time" : "a UTC " + (form == "jd" ? "Julian date" : "count of seconds"))} cannot state: give --to utc --as iso, or another scale.");
        }

        if (scale == "local" && form != "iso")
        {
            throw new CliInputException("Local time is written in ISO only: give --as iso.");
        }

        // Every output names its scale, in a form the command reads back (D3.4 of #668: no implicit scale): n JD TAG and
        // seconds TAG (the names of TimeScale are the tags), the numbers in invariant culture
        CliContext.Out.WriteLine(form switch
        {
            "jd" => $"{forms.JulianDate!.Value.ToString(CultureInfo.InvariantCulture)} JD {forms.Scale}",
            "seconds" => $"{forms.SecondsFromJ2000!.Value.ToString(CultureInfo.InvariantCulture)} {forms.Scale}",
            _ => forms.Iso
        });
    }

    /// <summary>
    /// The forms of <paramref name="input"/> in <paramref name="scale"/>: its ISO label (23:59:60.fffffffZ inside a UTC leap
    /// second, the calendar of the machine's zone for a local time), its Julian date and seconds from J2000 in the scale,
    /// null for a local time and inside a UTC leap second, which they cannot state; a local time of an instant inside a UTC
    /// leap second has every form null, its ISO label included, since the calendar of a zone holds no second 60 and a UTC
    /// label under the scale <c>local</c> would be read as the machine's time.
    /// </summary>
    private static EpochForms Forms(Time input, string scale)
    {
        if ((scale is "utc" or "local") && TimeScaleConversions.IsInLeapSecond(input))
        {
            return scale == "utc"
                ? new EpochForms("UTC", TimeScaleConversions.LeapSecondText(input, ".fffffff") + "Z", null, null)
                : new EpochForms("local", null, null, null);
        }

        if (scale == "local")
        {
            // A local time is not a scale: the UTC instant in the zone of the machine
            return new EpochForms("local", ConvertEpoch(input, TimeScale.UTC).DateTime.ToLocalTime().ToString("O", CultureInfo.InvariantCulture), null, null);
        }

        var converted = ConvertEpoch(input, Helpers.ScaleOfTag(scale));
        return new EpochForms(converted.Scale.ToString(), converted.ToString(), converted.ToJulianDate(), converted.TimeSpanFromJ2000().TotalSeconds);
    }

    // The epoch in the scale; one without a calendar there (within about 70 s of the limits of a calendar) is an error of
    // the input, exit code 2, with the library's message naming the epoch and the scale (#817)
    private static Time ConvertEpoch(Time epoch, TimeScale scale)
    {
        try
        {
            return epoch.ConvertTo(scale);
        }
        catch (InvalidOperationException e)
        {
            throw new CliInputException($"epoch: {e.Message}", e);
        }
    }

    // The value of an option and of its aliases, in lower case: null when none is given, the one given otherwise
    private static string Choose(string what, string option, params (string Value, bool Given)[] aliases)
    {
        string chosen = option?.Trim().ToLowerInvariant();
        foreach (var alias in aliases)
        {
            if (!alias.Given)
            {
                continue;
            }

            if (chosen != null && chosen != alias.Value)
            {
                throw new CliInputException($"Two {what}s are asked for: {chosen} and {alias.Value}. Give one.");
            }

            chosen = alias.Value;
        }

        return chosen;
    }
}
