namespace IO.Astrodynamics.CLI.Tests;

/// <summary>
/// <c>time-converter &lt;epoch&gt; --to tdb|tt|tai|utc|gps|local --as iso|jd|seconds</c> (D3.7 of #668, decided by
/// S. Guillet, 2026-11-19; <c>--as</c> was <c>--format</c> before 13.1.0, #1041), TDB and ISO by default,
/// <c>-t -u -l -j -e -d</c> their aliases, and <c>--format text|csv|json</c>, the output format of every command (#1041). The expected values are
/// the definitions of the scales: 2017-01-01T00:00:00Z is TAI 00:00:37 (TAI − UTC = 37 s), TT = TAI + 32.184 s,
/// GPS = TAI − 19 s; J2000 is 2000-01-01T12:00:00 and JD 2451545.0 of each scale.
/// </summary>
public class TimeConverterOptionsTests
{
    [Theory]
    [InlineData("tai", "2017-01-01T00:00:37.0000000 TAI")]
    [InlineData("TT", "2017-01-01T00:01:09.1840000 TT")]
    [InlineData("gps", "2017-01-01T00:00:18.0000000 GPS")]
    [InlineData("utc", "2017-01-01T00:00:00.0000000Z")]
    public void To_ConvertsToEachScale(string to, string expected)
    {
        Assert.Equal($"{expected}{Environment.NewLine}", Run("2017-01-01T00:00:00Z", to: to));
    }

    [Fact]
    public void WithoutAnOption_TheOutputIsTdbInIso()
    {
        // Before 11.0.0 a target scale and a format were required; TDB and ISO are the defaults since D3.7
        Assert.Equal($"2000-01-01T12:00:00.0000000 TDB{Environment.NewLine}", Run("0.0 TDB"));
    }

    [Fact]
    public void As_WritesSecondsAndJulianDatesOfTheTargetScale()
    {
        Assert.Equal($"0 TAI{Environment.NewLine}", Run("2000-01-01T12:00:00 TAI", to: "tai", format: "seconds"));
        Assert.Equal($"2451545 JD GPS{Environment.NewLine}", Run("2000-01-01T12:00:00 GPS", to: "gps", format: "JD"));
        // The aliases give the same outputs
        Assert.Equal(Run("0.0 TDB", to: "utc", format: "seconds"), Run("0.0 TDB", toUtc: true, toSeconds: true));
    }

    /// <summary>
    /// Every output names its scale (D3.4 of #668), so the command reads it back as the same instant: an untagged Julian
    /// date or seconds of UTC, TAI or GPS were read as TDB, 69.18 s early for UTC in 2024. 2024-01-01T00:00:00Z is JD
    /// 2460310.5 UTC and 757339200 s of UTC from J2000 (8765.5 days), the definitions of the forms.
    /// </summary>
    [Theory]
    [InlineData("utc", "jd", "2460310.5 JD UTC")]
    [InlineData("utc", "seconds", "757339200 UTC")]
    [InlineData("tai", "jd", null)]
    [InlineData("tai", "seconds", "757339237 TAI")]
    [InlineData("gps", "seconds", "757339218 GPS")]
    [InlineData("tt", "seconds", "757339269.184 TT")]
    [InlineData("tdb", "jd", null)]
    [InlineData("tdb", "seconds", null)]
    public void JulianDatesAndSeconds_NameTheirScale_AndReadBackAsTheSameInstant(string to, string format, string? expected)
    {
        const string epoch = "2024-01-01T00:00:00Z";
        string written = Run(epoch, to: to, format: format).TrimEnd();
        if (expected != null)
        {
            Assert.Equal(expected, written);
        }

        Assert.EndsWith(" " + to.ToUpperInvariant(), written);
        // Read back and written in ISO UTC: the instant given, to the tick a Julian date's double holds (about 40 µs at
        // JD 2.46e6)
        var back = DateTime.Parse(Run(written, to: "utc").TrimEnd().TrimEnd('Z'), System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(System.Math.Abs((back - new DateTime(2024, 1, 1)).TotalSeconds) < 1e-4, $"{written} read back as {back:O}");
    }

    [Fact]
    public void Local_IsTheCalendarOfTheZoneOfTheMachine()
    {
        // A local time is not a scale (D3.1): the UTC instant in the machine's zone, by .NET's rule for that zone
        var expected = new DateTime(2017, 1, 1, 0, 0, 0, DateTimeKind.Utc).ToLocalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal($"{expected}{Environment.NewLine}", Run("2017-01-01T00:00:00Z", to: "local"));
        Assert.Equal(Run("2017-01-01T00:00:00Z", to: "local"), Run("2017-01-01T00:00:37 TAI", to: "local"));
    }

    [Theory]
    [InlineData("tcg", null)]
    [InlineData(null, "csv")]
    [InlineData(null, "json")]
    [InlineData("local", "jd")]
    [InlineData("local", "seconds")]
    public void AnUnknownScaleOrFormat_OrLocalOutsideIso_IsAnInputError(string? to, string? format)
    {
        using (Configuration.Lock())
        {
            Assert.StartsWith("Error: ", CliRun.Fails(2, Args("2017-01-01T00:00:00Z", to, format, false, false, false)));
        }
    }

    [Fact]
    public void AnOptionAndAnAliasThatDisagree_AreAnInputError()
    {
        using (Configuration.Lock())
        {
            Assert.Equal($"Error: Two scales are asked for: utc and tdb. Give one.{Environment.NewLine}",
                CliRun.Fails(2, Args("2017-01-01T00:00:00Z", "utc", null, true, false, false)));
            Assert.Equal($"Error: Two forms are asked for: jd and seconds. Give one.{Environment.NewLine}",
                CliRun.Fails(2, Args("2017-01-01T00:00:00Z", null, "jd", false, false, true)));
        }

        // An alias that agrees with its option is accepted
        Assert.Equal(Run("2017-01-01T00:00:00Z", to: "utc"), Run("2017-01-01T00:00:00Z", to: "utc", toUtc: true));
    }

    [Fact]
    public void AnArgumentAfterTheEpoch_IsAnInputError()
    {
        // An unquoted tag (time-converter 2020-01-01T12:00:00 TAI) reached the command as a second argument, which was
        // dropped, and the epoch read without its tag (D3.7 of #668): as TDB then, refused since #1040 for a calendar
        using (Configuration.Lock())
        {
            var error = CliRun.Fails(2, "time-converter", "2020-01-01T12:00:00", "TAI");
            Assert.Contains("\"2020-01-01T12:00:00 TAI\"", error);
        }
    }

    /// <summary>
    /// A negative number of seconds, bare (R29 of #668: Cocona read "-1000" as the options -1, -0, ...), and an epoch the
    /// grammar refuses, an input error.
    /// </summary>
    [Fact]
    public void NegativeSeconds_AndAnEpochOfNoForm()
    {
        using (Configuration.Lock())
        {
            Assert.Equal($"2000-01-01T11:43:20.0000000 TDB{Environment.NewLine}", CliRun.Ok("time-converter", "-1000"));
            Assert.Equal($"-1000 UTC{Environment.NewLine}", CliRun.Ok("time-converter", "-1000 UTC", "--to", "utc", "--as", "seconds"));
            Assert.Equal(EpochInputTests.NotAnEpoch("epoch", "tomorrow"), CliRun.Fails(2, "time-converter", "tomorrow"));
        }
    }

    /// <summary>
    /// An epoch without a calendar in the target scale, within about 70 s of the limits of a calendar, is an input error
    /// naming the epoch and the scale (#817: before, DateTime's "Ticks must be between DateTime.MinValue.Ticks and
    /// DateTime.MaxValue.Ticks. (Parameter 'ticks')", exit code 1).
    /// </summary>
    [Theory]
    [InlineData("9999-12-31T23:59:59Z", "tdb", "TDB")]
    [InlineData("9999-12-31T23:59:59Z", "tai", "TAI")]
    [InlineData("0001-01-01T00:00:00 TDB", "utc", "UTC")]
    [InlineData("0001-01-01T00:00:00 TDB", "local", "UTC")]
    public void AnEpochWithoutACalendarInTheScale_IsAnInputError(string epoch, string to, string scale)
    {
        using (Configuration.Lock())
        {
            var error = CliRun.Fails(2, "time-converter", epoch, "--to", to);
            Assert.StartsWith("Error: ", error);
            Assert.Contains($"has no calendar in {scale}", error);
            Assert.DoesNotContain("Ticks", error);
        }
    }

    /// <summary>
    /// A UTC leap second (#616): 2016-12-31T23:59:60.5Z is 2017-01-01T00:00:36.5 TAI (CSPICE's str2et, the reference of
    /// <c>tools/leap_second_reference</c>; TAI − UTC = 36 s before the leap second). It is read (exit code 2 before), written
    /// 23:59:60.5000000Z in UTC ISO, and refused in a UTC form that cannot state it, where its label would be the second
    /// before.
    /// </summary>
    [Fact]
    public void ALeapSecond_IsRead_AndWrittenInUtcIso_RefusedWhereNoUtcFormHoldsIt()
    {
        Assert.Equal($"2017-01-01T00:00:36.5000000 TAI{Environment.NewLine}", Run("2016-12-31T23:59:60.5Z", to: "tai"));
        Assert.Equal($"2016-12-31T23:59:60.5000000Z{Environment.NewLine}", Run("2016-12-31T23:59:60.5Z", to: "utc"));
        Assert.Equal($"2016-12-31T23:59:60.5000000Z{Environment.NewLine}", Run("2017-01-01T00:00:36.5 TAI", to: "utc"));
        using (Configuration.Lock())
        {
            foreach (var args in new[]
                     {
                         Args("2016-12-31T23:59:60.5Z", "utc", "jd", false, false, false),
                         Args("2016-12-31T23:59:60.5Z", "utc", "seconds", false, false, false),
                         Args("2016-12-31T23:59:60.5Z", "local", null, false, false, false)
                     })
            {
                Assert.Contains("leap second", CliRun.Fails(2, args));
            }

            // A second 60 of no leap second stays an input error, the command's message of an epoch it cannot read
            Assert.Equal(EpochInputTests.NotAnEpoch("epoch", "2015-12-31T23:59:60.5Z"),
                CliRun.Fails(2, "time-converter", "2015-12-31T23:59:60.5Z"));
        }
    }

    /// <summary>
    /// A form given to <c>--format</c>, which took iso, jd or seconds before 13.1.0, is an input error naming <c>--as</c>
    /// (#1041, decided by S. Guillet, 2026-12-20: no forwarder), in any case; another value the error of every command.
    /// </summary>
    [Theory]
    [InlineData("jd", "jd")]
    [InlineData("seconds", "seconds")]
    [InlineData(" ISO", "iso")]
    public void AFormGivenToFormat_IsAnInputErrorNamingAs(string given, string form)
    {
        using (Configuration.Lock())
        {
            Assert.Equal(
                $"Error: --format: '{form}' is a form of the epoch, given with --as since 13.1.0 (--as {form}); --format takes text, csv or json.{Environment.NewLine}",
                CliRun.Fails(2, "time-converter", "2024-01-01T00:00:00Z", "--format", given));
            Assert.Equal($"Error: --format: 'xml' is not one of text, csv, json.{Environment.NewLine}",
                CliRun.Fails(2, "time-converter", "2024-01-01T00:00:00Z", "--format", "xml"));
            Assert.Equal($"Error: --as: 'json' is not one of iso, jd, seconds.{Environment.NewLine}",
                CliRun.Fails(2, "time-converter", "2024-01-01T00:00:00Z", "--as", "json"));
        }
    }

    /// <summary>
    /// <c>--as</c> and each of its aliases write the same form, and <c>--format text</c> is the text without it.
    /// </summary>
    [Theory]
    [InlineData("iso", "-d", "2024-01-01T00:00:00.0000000Z")]
    [InlineData("jd", "-j", "2460310.5 JD UTC")]
    [InlineData("seconds", "-e", "757339200 UTC")]
    public void As_AndItsAlias_WriteTheSameForm(string form, string alias, string expected)
    {
        using (Configuration.Lock())
        {
            var nl = Environment.NewLine;
            Assert.Equal(expected + nl, CliRun.Ok("time-converter", "2024-01-01T00:00:00Z", "--to", "utc", "--as", form));
            Assert.Equal(expected + nl, CliRun.Ok("time-converter", "2024-01-01T00:00:00Z", "--to", "utc", alias));
            Assert.Equal(expected + nl, CliRun.Ok("time-converter", "2024-01-01T00:00:00Z", "--to", "utc", "--as", form, "--format", "text"));
        }
    }

    /// <summary>
    /// The json record (#1041, C8): the scale, the ISO label, the Julian date and the seconds from J2000 as numbers in that
    /// scale, whatever <c>--as</c>; the label read back as the same instant, the seconds to the tick, the Julian date to the
    /// microseconds its double holds; csv the same fields and values. 2024-01-01T00:00:00Z is JD 2460310.5 UTC and
    /// 757339200 s of UTC from J2000, 37 s more in TAI (JD 2460310.5 + 37/86400), 00:01:09.1839061 TDB the library's TDB of it.
    /// </summary>
    [Theory]
    [InlineData("utc", "UTC", "2024-01-01T00:00:00.0000000Z", "2460310.5", "757339200")]
    [InlineData(null, "TDB", "2024-01-01T00:01:09.1839061 TDB", "2460310.5008007395", "757339269.1839061")]
    [InlineData("tai", "TAI", "2024-01-01T00:00:37.0000000 TAI", "2460310.5004282407", "757339237")]
    public void Json_WritesTheScaleAndEveryForm(string? to, string scale, string iso, string jd, string seconds)
    {
        using (Configuration.Lock())
        {
            string[] args = ["time-converter", "2024-01-01T00:00:00Z", .. to == null ? Array.Empty<string>() : ["--to", to]];
            var text = CliRun.Ok([.. args, "--format", "json"]);
            var nl = Environment.NewLine;
            Assert.Equal($"{{{nl}  \"scale\": \"{scale}\",{nl}  \"iso\": \"{iso}\",{nl}  \"jd\": {jd},{nl}  \"seconds_from_j2000\": {seconds}{nl}}}{nl}", text);
            // Whatever --as
            Assert.Equal(text, CliRun.Ok([.. args, "--format", "json", "--as", "jd"]));
            Assert.Equal(text, CliRun.Ok([.. args, "--format", "json", "-e"]));
            Assert.Equal($"scale,iso,jd,seconds_from_j2000{nl}{scale},{iso},{jd},{seconds}{nl}", CliRun.Ok([.. args, "--format", "csv"]));

            using var json = System.Text.Json.JsonDocument.Parse(text);
            Assert.Equal(System.Text.Json.JsonValueKind.Number, json.RootElement.GetProperty("jd").ValueKind);
            Assert.Equal(System.Text.Json.JsonValueKind.Number, json.RootElement.GetProperty("seconds_from_j2000").ValueKind);
            // The label, the seconds with their tag and the Julian date with its tag read back as the instant given
            var utc = $"2024-01-01T00:00:00.0000000Z{nl}";
            Assert.Equal(utc, CliRun.Ok("time-converter", json.RootElement.GetProperty("iso").GetString()!, "--to", "utc"));
            Assert.Equal(utc, CliRun.Ok("time-converter", $"{json.RootElement.GetProperty("seconds_from_j2000").GetRawText()} {scale}", "--to", "utc"));
            var back = DateTime.Parse(CliRun.Ok("time-converter", $"{json.RootElement.GetProperty("jd").GetRawText()} JD {scale}", "--to", "utc").TrimEnd().TrimEnd('Z'),
                System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(System.Math.Abs((back - new DateTime(2024, 1, 1)).TotalSeconds) < 1e-4, $"{jd} JD {scale} read back as {back:O}");
        }
    }

    /// <summary>
    /// A form that cannot state the instant is null in json and an empty field in csv, where the text refuses it with exit
    /// code 2: the Julian date and the seconds of an instant inside a UTC leap second and of a local time, scale
    /// <c>local</c>, and the ISO label too of a local time inside a UTC leap second.
    /// </summary>
    [Fact]
    public void Json_NullForAFormThatCannotStateTheInstant()
    {
        using (Configuration.Lock())
        {
            var nl = Environment.NewLine;
            Assert.Equal(
                $"{{{nl}  \"scale\": \"UTC\",{nl}  \"iso\": \"2016-12-31T23:59:60.5000000Z\",{nl}  \"jd\": null,{nl}  \"seconds_from_j2000\": null{nl}}}{nl}",
                CliRun.Ok("time-converter", "2016-12-31T23:59:60.5Z", "--to", "utc", "--format", "json", "--as", "jd"));
            Assert.Equal($"scale,iso,jd,seconds_from_j2000{nl}UTC,2016-12-31T23:59:60.5000000Z,,{nl}",
                CliRun.Ok("time-converter", "2016-12-31T23:59:60.5Z", "--to", "utc", "--format", "csv"));

            using var local = System.Text.Json.JsonDocument.Parse(CliRun.Ok("time-converter", "2017-01-01T00:00:00Z", "--to", "local", "--format", "json"));
            Assert.Equal("local", local.RootElement.GetProperty("scale").GetString());
            Assert.Equal(CliRun.Ok("time-converter", "2017-01-01T00:00:00Z", "--to", "local").TrimEnd(), local.RootElement.GetProperty("iso").GetString());
            Assert.Equal(System.Text.Json.JsonValueKind.Null, local.RootElement.GetProperty("jd").ValueKind);
            Assert.Equal(System.Text.Json.JsonValueKind.Null, local.RootElement.GetProperty("seconds_from_j2000").ValueKind);

            // A local time of an instant inside a UTC leap second: the calendar of a zone holds no second 60, so the ISO label
            // is null too, never a UTC label under the scale local; the text refuses it
            Assert.Equal(
                $"{{{nl}  \"scale\": \"local\",{nl}  \"iso\": null,{nl}  \"jd\": null,{nl}  \"seconds_from_j2000\": null{nl}}}{nl}",
                CliRun.Ok("time-converter", "2016-12-31T23:59:60.5Z", "-l", "--format", "json"));
            Assert.Equal($"scale,iso,jd,seconds_from_j2000{nl}local,,,{nl}",
                CliRun.Ok("time-converter", "2016-12-31T23:59:60.5Z", "--to", "local", "--format", "csv"));
            Assert.StartsWith("Error: epoch: ", CliRun.Fails(2, "time-converter", "2016-12-31T23:59:60.5Z", "-l"));
        }
    }

    private static string[] Args(string epoch, string? to, string? format, bool toTdb, bool toUtc, bool toSeconds)
    {
        var args = new List<string> { "time-converter", epoch };
        if (to != null) args.AddRange(["--to", to]);
        if (format != null) args.AddRange(["--as", format]);
        if (toTdb) args.Add("-t");
        if (toUtc) args.Add("-u");
        if (toSeconds) args.Add("-e");
        return args.ToArray();
    }

    private static string Run(string epoch, string? to = null, string? format = null, bool toTdb = false, bool toUtc = false,
        bool toSeconds = false)
    {
        using (Configuration.Lock())
        {
            return CliRun.Ok(Args(epoch, to, format, toTdb, toUtc, toSeconds));
        }
    }
}
