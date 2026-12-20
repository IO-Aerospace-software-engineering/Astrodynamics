using System.Text;

namespace IO.Astrodynamics.CLI.Tests;

/// <summary>
/// The calendar epochs of the command line (#509): one tagged UTC, in any case and with or without a space, is a UTC
/// calendar, as one ending in Z. It used to be read as TDB, the frame of an untagged epoch, 69.18 s early in 2020. Since
/// #1040 a calendar, a day of year or a Julian date that names no scale is refused, exit code 2; bare seconds from J2000
/// stay TDB.
/// </summary>
public class EpochInputTests
{
    // 2020-01-01T12:00:00 UTC in TDB seconds from J2000, the value of TimeTests.DateToSecondsFromJ2000 for the Z form:
    // 7305 days of calendar, plus TAI − UTC (37 s), TT − TAI (32.184 s) and TDB − TT, its nearest tick since #625
    // (tools/seconds_to_ticks/time_conversion_reference.py; .1839218 when it was truncated)
    private const string UtcNoonInTdbSeconds = "631152069.1839217";

    [Theory]
    [InlineData("2020-01-01T12:00:00Z")]
    [InlineData("2020-01-01T12:00:00 UTC")]
    [InlineData("2020-01-01T12:00:00UTC")]
    [InlineData("2020-01-01T12:00:00 utc")]
    [InlineData("2020-01-01T12:00:00 Utc")]
    [InlineData("  2020-01-01T12:00:00   UTC  ")]
    [InlineData("2020-01-01 12:00:00 UTC")]
    public void ACalendarEpochTaggedUtc_IsUtc(string epoch)
    {
        Assert.Equal($"{UtcNoonInTdbSeconds} TDB{Environment.NewLine}", SecondsFromJ2000InTdb(epoch));
    }

    [Theory]
    [InlineData("2020-01-01T12:00:00 UTC", "2020-01-01T12:00:00.0000000Z")]
    [InlineData("2020-01-01T12:00:00utc", "2020-01-01T12:00:00.0000000Z")]
    public void ACalendarEpochTaggedUtc_ConvertedToUtc_IsItself(string epoch, string expected)
    {
        using (Configuration.Lock())
        {
            Assert.Equal($"{expected}{Environment.NewLine}", CliRun.Ok("time-converter", epoch, "-u", "-d"));
        }
    }

    [Theory]
    [InlineData("2020-01-01T12:00:00 TDB")]
    [InlineData("2020-01-01T12:00:00tdb")]
    [InlineData("2020-01-01 12:00 TDB")]
    public void ACalendarEpochTaggedTdb_IsTdb(string epoch)
    {
        // The calendar difference of 2020-01-01T12:00:00 and 2000-01-01T12:00:00, 7305 days
        Assert.Equal($"{7305 * 86400.0} TDB{Environment.NewLine}", SecondsFromJ2000InTdb(epoch));
    }

    [Fact]
    public void SecondsTaggedUtc_AreUtc()
    {
        // Unchanged by #509: the numeric form already read its tag, in any case
        Assert.Equal(SecondsFromJ2000InTdb("631152000.0 UTC"), SecondsFromJ2000InTdb("631152000.0 utc"));
        Assert.NotEqual(SecondsFromJ2000InTdb("631152000.0 UTC"), SecondsFromJ2000InTdb("631152000.0"));
    }

    [Theory]
    [InlineData("2458850.0 JD UTC")]
    [InlineData("2458850.0 jd utc")]
    public void AJulianDateTaggedUtc_IsUtc(string epoch)
    {
        // Unchanged by #509: JD 2458850.0 is 2020-01-01T12:00:00, 7305 days after JD 2451545.0
        Assert.Equal($"{UtcNoonInTdbSeconds} TDB{Environment.NewLine}", SecondsFromJ2000InTdb(epoch));
    }

    [Fact]
    public void AJulianDateTaggedTdb_IsTdb()
    {
        Assert.Equal($"{7305 * 86400.0} TDB{Environment.NewLine}", SecondsFromJ2000InTdb("2458850.0 JD TDB"));
    }

    /// <summary>
    /// A calendar, a day of year or a Julian date without Z, an offset or a tag is refused, exit code 2, by every option
    /// that takes an epoch and by the argument of <c>time-converter</c>, the message naming the option and giving the
    /// epoch with Z and with a TDB tag (#1040, decided by S. Guillet, 2026-12-20): it was read as TDB, 69.18 s from the
    /// UTC instant in 2024, with exit code 0 and nothing on the standard error. A second 60, which only UTC holds, gets
    /// the Z form alone; a fraction that rounds up into a leap second gets the leap second with Z and its TDB reading,
    /// the next day with a TDB tag.
    /// </summary>
    [Theory]
    [InlineData("2024-01-01", "add Z for UTC (2024-01-01T00:00:00Z) or a tag (2024-01-01T00:00:00 TDB).")]
    [InlineData("2024-01-01T12:30", "add Z for UTC (2024-01-01T12:30:00Z) or a tag (2024-01-01T12:30:00 TDB).")]
    [InlineData("2024-01-01 12:30:15.25", "add Z for UTC (2024-01-01T12:30:15.25Z) or a tag (2024-01-01T12:30:15.25 TDB).")]
    [InlineData("2024-001", "add Z for UTC (2024-01-01T00:00:00Z) or a tag (2024-01-01T00:00:00 TDB).")]
    [InlineData("2024-172T12:00:00", "add Z for UTC (2024-06-20T12:00:00Z) or a tag (2024-06-20T12:00:00 TDB).")]
    [InlineData("2460310.5 JD", "add a tag, UTC (2460310.5 JD UTC) or TDB (2460310.5 JD TDB).")]
    [InlineData("JD 2460310.5", "add a tag, UTC (JD 2460310.5 UTC) or TDB (JD 2460310.5 TDB).")]
    [InlineData("2016-12-31T23:59:60.5", "add Z for UTC (2016-12-31T23:59:60.5Z), the one scale whose second 60 is a leap second.")]
    [InlineData("2016-12-31T23:59:59.99999999", "add Z for UTC (2016-12-31T23:59:60Z) or a tag (2017-01-01T00:00:00 TDB).")]
    public void AnEpochThatNamesNoScale_IsRefusedByEveryEpochArgument(string epoch, string howToName)
    {
        using (Configuration.Lock())
        {
            var output = Path.Combine(Path.GetTempPath(), $"cli1040-{Guid.NewGuid():N}");
            const string tagged = "2024-01-01T00:00:00 TDB";
            const string orbit = "6800000.0 0.0 0.0 0.0 7656.2 0.0";
            (string Argument, string[] Args)[] cases =
            [
                ("epoch", ["time-converter", epoch, "--to", "utc"]),
                ("--begin", ["ephemeris", "399", "10", "-K", "Data", "--begin", epoch, "--end", tagged, "--step", "60s"]),
                ("--end", ["ephemeris", "399", "10", "-K", "Data", "--begin", tagged, "--end", epoch, "--step", "60s"]),
                ("--begin", ["orientation", "399", "-K", "Data", "--begin", epoch, "--end", tagged, "--step", "60s"]),
                ("--begin", ["find-windows-from-distance-constraint", "399", "301", "-K", "Data", "--relation", ">", "--value", "400000km",
                    "--begin", epoch, "--end", tagged, "--step", "1d"]),
                ("--epoch", ["sub-point", "301", "399", "-K", "Data", "--epoch", epoch]),
                ("--epoch", ["angular-separation", "399", "301", "10", "-K", "Data", "--epoch", epoch]),
                ("--epoch", ["frame-converter", "ITRF93", "ICRF", "-K", "Data", "--epoch", epoch]),
                ("--epoch", ["orbital-parameters-converter", "-K", "Data", "--from", "state", "--orbit", orbit, "--center", "399",
                    "--epoch", epoch, "--frame", "ICRF", "--as", "keplerian"]),
                ("--target-epoch", ["orbital-parameters-converter", "-K", "Data", "--from", "state", "--orbit", orbit, "--center", "399",
                    "--epoch", tagged, "--frame", "ICRF", "--as", "keplerian", "--target-epoch", epoch]),
                ("--epoch", ["propagate", "P1040", "-K", "Data", "--output", output, "--naif-id", PropagateTests.NaifId, "--from", "state", "--orbit", orbit, "--center", "399",
                    "--epoch", epoch, "--frame", "ICRF", "--begin", "0.0", "--end", "60.0"]),
                ("--begin", PropagateTests.Propagate("P1040", output, "state", orbit, "ICRF", epoch, tagged))
            ];

            try
            {
                foreach (var (argument, args) in cases)
                {
                    Assert.Equal($"Error: {argument}: '{epoch}' names no time scale: {howToName}{Environment.NewLine}", CliRun.Fails(2, args));
                }

                // Each form the message gives is an epoch the tool reads
                var forms = System.Text.RegularExpressions.Regex.Matches(howToName, @"\(([^)]+)\)").Select(x => x.Groups[1].Value).ToArray();
                Assert.NotEmpty(forms);
                foreach (var form in forms)
                {
                    CliRun.Ok("time-converter", form, "--to", "tai");
                }
            }
            finally
            {
                if (Directory.Exists(output)) Directory.Delete(output, true);
            }
        }
    }

    /// <summary>
    /// Bare seconds from J2000 stay TDB, SPICE's ephemeris time (#1040): the same window as the TDB calendar of the same
    /// instant, 757 339 200 s being 2024-01-01T00:00:00 TDB.
    /// </summary>
    [Fact]
    public void BareSeconds_StayTdb()
    {
        using (Configuration.Lock())
        {
            Assert.Equal(
                CliRun.Ok("ephemeris", "399", "10", "-K", "Data", "--begin", "2024-01-01T00:00:00 TDB", "--end", "2024-01-01T00:01:00 TDB",
                    "--step", "60s", "--format", "csv"),
                CliRun.Ok("ephemeris", "399", "10", "-K", "Data", "--begin", "757339200", "--end", "757339260", "--step", "60s", "--format", "csv"));
            Assert.Equal($"2024-01-01T00:00:00.0000000 TDB{Environment.NewLine}", CliRun.Ok("time-converter", "757339200", "--to", "tdb"));
        }
    }

    // #680: NaN is not a Julian date; CreateFromJD read it as 0 days from J2000, and the command ran at J2000. Since 11.0.0
    // (D3 of #668) a Julian date is read by Time.Parse's grammar, whose digits are ASCII: NaN is no epoch
    [Theory]
    [InlineData("NaN JD")]
    [InlineData("NaN JD UTC")]
    [InlineData("nan jd tdb")]
    public void NaNJulianDate_IsRejected(string epoch)
    {
        using (Configuration.Lock())
        {
            Assert.Equal(NotAnEpoch("epoch", epoch), CliRun.Fails(2, "time-converter", epoch, "-t", "-e"));
        }
    }

    // D3 of #668: seconds take any scale tag (757339200 TT threw a FormatException before 11.0.0), and the calendar forms
    // are Time.Parse's grammar, the day of year included (it threw before), a Julian date its digits to the nearest tick.
    // 757 339 200 s is 8765.5 days: J2000 (2000-01-01T12:00:00) plus it is 2024-01-01T00:00:00 of the same scale
    [Theory]
    [InlineData("757339200 TT", "tt", "2024-01-01T00:00:00.0000000 TT")]
    [InlineData("757339200tai", "tai", "2024-01-01T00:00:00.0000000 TAI")]
    [InlineData("757339200 GPS", "gps", "2024-01-01T00:00:00.0000000 GPS")]
    [InlineData("  757339200.5   TDT ", "tt", "2024-01-01T00:00:00.5000000 TT")]
    [InlineData("-1.5e3 UTC", "utc", "2000-01-01T11:35:00.0000000Z")]
    [InlineData("757339200", "tdb", "2024-01-01T00:00:00.0000000 TDB")]
    public void SecondsTaggedWithAnyScale_AreSecondsOfThatScale(string epoch, string scale, string expected)
    {
        Assert.Equal($"{expected}{Environment.NewLine}", Convert(epoch, scale, "iso"));
    }

    [Theory]
    [InlineData("2024-001T00:00:00Z", "utc", "2024-01-01T00:00:00.0000000Z")]
    [InlineData("2024-001T00:00:00 TAI", "tai", "2024-01-01T00:00:00.0000000 TAI")]
    [InlineData("2024-001T00:00:00 TDB", "tdb", "2024-01-01T00:00:00.0000000 TDB")]
    [InlineData("2024-01-01T02:00:00+02:00", "utc", "2024-01-01T00:00:00.0000000Z")]
    [InlineData("2460310.5 JD TT", "tt", "2024-01-01T00:00:00.0000000 TT")]
    [InlineData("JD 2460310.75 GPS", "gps", "2024-01-01T06:00:00.0000000 GPS")]
    public void CalendarsDaysOfYearAndJulianDates_AreTheirInstants(string epoch, string scale, string expected)
    {
        Assert.Equal($"{expected}{Environment.NewLine}", Convert(epoch, scale, "iso"));
    }

    [Theory]
    [InlineData("2024-13-01T00:00:00Z")]
    [InlineData("12:00")]
    [InlineData("757339200 TCG")]
    [InlineData("tomorrow")]
    public void AnEpochOfNoForm_IsAnInputErrorListingTheForms(string epoch)
    {
        using (Configuration.Lock())
        {
            Assert.Equal(NotAnEpoch("epoch", epoch), CliRun.Fails(2, "time-converter", epoch, "--to", "tdb", "--format", "iso"));
            Assert.Equal(NotAnEpoch("--begin", epoch),
                CliRun.Fails(2, "ephemeris", "399", "10", "-K", "Data", "--begin", epoch, "--end", "2024-01-01T00:01:00 TDB", "--step", "60s"));
        }
    }

    /// <summary>
    /// The error of an epoch of no form the tool reads, given to <paramref name="argument"/>: the forms it reads, each with
    /// an example, and the scale tags.
    /// </summary>
    internal static string NotAnEpoch(string argument, string epoch) =>
        $"Error: {argument}: '{epoch}' is not an epoch: seconds from J2000 with an optional scale tag, TDB without one (631152000.0 UTC), an ISO 8601 date or a day of year with an optional time then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-172T12:00:00 TT), or a Julian date then a scale tag (2458850.0 JD UTC); the scale tags are UTC, TT, TDT, TDB, TAI and GPS.{Environment.NewLine}";

    private static string Convert(string epoch, string to, string format)
    {
        using (Configuration.Lock())
        {
            return CliRun.Ok("time-converter", epoch, "--to", to, "--format", format);
        }
    }

    private static string SecondsFromJ2000InTdb(string epoch)
    {
        using (Configuration.Lock())
        {
            return CliRun.Ok("time-converter", epoch, "-t", "-e");
        }
    }
}
