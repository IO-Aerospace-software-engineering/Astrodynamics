using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Ccsds;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS.Common;

/// <summary>
/// The CCSDS date parser of the CDM, OPM and OMM readers (#490). The reference,
/// <c>Data/CcsdsEpochReference/ccsds_epoch_reference.json</c>, comes from <c>tools/ccsds_epoch_reference</c>: the ticks of
/// each day-of-year date by the proleptic Gregorian ordinal, each checked against CSPICE's <c>str2et</c> (the day-of-year
/// and calendar texts give the same ET, <c>et2utc</c> the same instant), and the days <c>str2et</c> rejects.
/// </summary>
public class CcsdsEpochParserTests
{
    private const string ReferenceFile = "Data/CcsdsEpochReference/ccsds_epoch_reference.json";

    private const DateTimeStyles FallbackStyles = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;

    // The reading of a UTC date, as the parser gave it before #616 (outside a leap second, its whole result)
    private static bool TryParse(string text, out DateTime utc)
    {
        bool parsed = CcsdsEpochParser.TryParse(text, out CcsdsDate date);
        utc = date.Reading;
        return parsed && date.LeapSecond == null;
    }

    private static readonly Lazy<JsonDocument> Reference = new(() => JsonDocument.Parse(File.ReadAllText(ReferenceFile)));

    public static IEnumerable<object[]> DayOfYearRows() => Rows("day_of_year");

    public static IEnumerable<object[]> CalendarRows() => Rows("calendar");

    private static IEnumerable<object[]> Rows(string section)
    {
        return Reference.Value.RootElement.GetProperty(section).EnumerateArray()
            .Select(row => new object[] { row.GetProperty("text").GetString() });
    }

    private static JsonElement Row(string section, string text)
    {
        return Reference.Value.RootElement.GetProperty(section).EnumerateArray()
            .Single(row => row.GetProperty("text").GetString() == text);
    }

    [Theory]
    [MemberData(nameof(DayOfYearRows))]
    public void DayOfYear_IsTheInstantOfStr2et(string text)
    {
        var row = Row("day_of_year", text);
        bool parsed = TryParse(text, out var utc);
        if (!row.GetProperty("valid").GetBoolean())
        {
            // A day out of range (SPICE(BADTIMESTRING)), or the literal DDD the readers loaded as 1 January before
            Assert.False(parsed, text);
            return;
        }

        Assert.True(parsed, text);
        Assert.Equal(DateTimeKind.Utc, utc.Kind);
        Assert.Equal(row.GetProperty("ticks").GetInt64(), utc.Ticks);

        // The same instant as its calendar text, bit for bit
        Assert.True(TryParse(row.GetProperty("calendar").GetString(), out var calendar));
        Assert.Equal(calendar, utc);
    }

    [Theory]
    [MemberData(nameof(CalendarRows))]
    public void Calendar_IsUnchanged(string text)
    {
        Assert.True(TryParse(text, out var utc));
        Assert.Equal(Row("calendar", text).GetProperty("ticks").GetInt64(), utc.Ticks);
        Assert.Equal(DateTimeKind.Utc, utc.Kind);

        // The readers' former fallback gives the same DateTime
        Assert.True(DateTime.TryParse(text, CultureInfo.InvariantCulture, FallbackStyles, out var former));
        Assert.Equal(former, utc);
        Assert.Equal(former.Kind, utc.Kind);
    }

    [Theory]
    [InlineData("2021-03-20T12:00:00.12345674")]
    [InlineData("2021-03-20T12:00:00.12345675")]
    [InlineData("2021-03-20T12:00:00.12345665Z")]
    [InlineData("2026-01-13T05:00:55.752768123")]
    [InlineData("2021-03-20T23:59:59.99999996")]
    [InlineData("2021-03-20T12:00:00.123456789+05:30")]
    public void LongFraction_RoundsAsBefore(string calendar)
    {
        // Calendar: the DateTime of the former fallback, bit for bit
        Assert.True(TryParse(calendar, out var utc));
        Assert.True(DateTime.TryParse(calendar, CultureInfo.InvariantCulture, FallbackStyles, out var former));
        Assert.Equal(former, utc);

        // Day of year: the same rounding
        var date = DateTime.ParseExact(calendar[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var dayOfYear = $"{date.Year:D4}-{date.DayOfYear:D3}{calendar[10..]}";
        Assert.True(TryParse(dayOfYear, out var fromDayOfYear));
        Assert.Equal(utc, fromDayOfYear);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2021-DDDT12:00:00Z")]
    [InlineData("2015-12-31T23:59:60")]
    [InlineData("2016-12-31T12:30:60")]
    [InlineData("2021-079T24:00:00")]
    [InlineData("2021-079T12:60:00")]
    [InlineData("2021-079T12:00:00+15:00")]
    [InlineData("2021-079T12:00:00+05:60")]
    [InlineData("2026-02-30T05:00:55")]
    [InlineData("2021-079T12:00:00.")]
    [InlineData("0001-001T00:00:00+01:00")]
    [InlineData("9999-365T23:59:59.9999999-01:00")]
    [InlineData("0000-01-01T00:00:00")]
    [InlineData("0000-001T00:00:00")]
    [InlineData("0000-12-31T00:00:00Z")]
    [InlineData("\u0662\u0660\u0661\u0660-03-13T22:37:52")]
    [InlineData("\uFF12\uFF10\uFF11\uFF10-03-13T22:37:52")]
    [InlineData("2010-03-13T22:37:52.\u0661")]
    [InlineData("\u0662\u0660\u0661\u0660-072T22:37:52")]
    public void NotADate_IsRejected(string text)
    {
        Assert.False(TryParse(text, out _));
    }

    /// <summary>
    /// Texts outside the two forms of CCSDS 508.0-B-1 §6.3.2.6 and 502.0-B-3 (<c>yyyy-mm-ddThh:mm:ss[.d→d][Z]</c>,
    /// <c>yyyy-dddThh:mm:ss[.d→d][Z]</c>, "All fields require leading zeros"), which the readers' fallback,
    /// <see cref="DateTime.TryParse(string, IFormatProvider, DateTimeStyles, out DateTime)"/>, read before #619 (the
    /// instant it gave in the comment, on 2026-11-17). lxml 6.1.3 with the repository's <c>ndmxml-4.0.0-common-4.0.xsd</c>
    /// rejects each of them as an <c>epochType</c> (facet 'pattern'), but <c>1.5</c>, its bare-number branch, which the
    /// standards do not allow in a date field.
    /// </summary>
    [Theory]
    [InlineData("13 March 2010 22:37:52.618")] // 2010-03-13T22:37:52.618
    [InlineData("03/13/2010 22:37:52.618")] // 2010-03-13T22:37:52.618
    [InlineData("2010-03-13 22:37:52.618")] // 2010-03-13T22:37:52.618, a space for the T
    [InlineData("2010-3-13T22:37:52.618")] // 2010-03-13T22:37:52.618, no leading zero
    [InlineData("Sat, 13 Mar 2010 22:37:52 GMT")] // 2010-03-13T22:37:52 (RFC 1123)
    [InlineData("2010-03-13")] // 2010-03-13T00:00:00, a date alone
    [InlineData("22:37:52.618")] // the day of the run, 22:37:52.618
    [InlineData("1,5")] // 5 January of the year of the run
    [InlineData("1.5")] // 5 January of the year of the run
    [InlineData("2010-03-13t22:37:52.618")] // 2010-03-13T22:37:52.618, a lowercase t
    [InlineData("2010-03-13T22:37:52.618z")] // 2010-03-13T22:37:52.618, a lowercase z
    [InlineData(" 2010-03-13T22:37:52.618")] // 2010-03-13T22:37:52.618 (epochType is an xsd:string: no blank collapsed)
    [InlineData("2010-03-13T22:37:52.618 ")] // 2010-03-13T22:37:52.618
    [InlineData("2010-03-13T22:37:52.618\n")] // 2010-03-13T22:37:52.618 (and the pattern's $ matched before the line feed)
    [InlineData("2010-03-13T22:37:52,618")] // 2010-03-13T22:37:52.618, a decimal comma
    [InlineData("2010-03-13T22:37")] // 2010-03-13T22:37:00, no seconds
    [InlineData("2010-03-13T22:37:52.618+0100")] // 2010-03-13T21:37:52.618
    [InlineData("2010-03-13T22:37:52.618+01")] // 2010-03-13T21:37:52.618
    public void TextOutsideTheTwoForms_IsRejected(string text)
    {
        // #619: before, the fallback gave a date, today's for a time alone or a bare number
        Assert.False(TryParse(text, out _), text);
    }

    [Theory]
    [InlineData("22:37:52.618")]
    [InlineData("1.5")]
    [InlineData("1,5")]
    [InlineData("2010-03-13")]
    [InlineData("03/13/2010 22:37:52.618")]
    public void Readers_RejectTextOutsideTheTwoForms(string text)
    {
        // #619: the OPM EPOCH and CREATION_DATE, the OPM MAN_EPOCH_IGNITION and the OMM EPOCH throw the reader's parse
        // exception naming the field and the text (CDM: CdmTests.ReadFromString_DateOutsideTheTwoForms_ThrowsCdmParseException)
        var ex = Assert.Throws<OpmParseException>(() => new OpmReader().ReadFromString(OpmXml("2024-01-15T12:00:00", text)));
        Assert.Contains($"'{text}'", ex.Message);
        Assert.Contains("EPOCH", ex.Message);
        ex = Assert.Throws<OpmParseException>(() => new OpmReader().ReadFromString(OpmXml(text, "2024-01-15T12:00:00")));
        Assert.Contains("CREATION_DATE", ex.Message);
        ex = Assert.Throws<OpmParseException>(() => new OpmReader().ReadFromString(OpmXml("2024-01-15T12:00:00", "2024-01-15T12:00:00", text)));
        Assert.Contains("MAN_EPOCH_IGNITION", ex.Message);

        var ommXml = File.ReadAllText(Path.Combine("CCSDS", "iss.omm"))
            .Replace("<EPOCH>2026-01-13T05:00:55.752768</EPOCH>", $"<EPOCH>{text}</EPOCH>");
        var ommEx = Assert.Throws<OmmParseException>(() => new OmmReader().ReadFromString(ommXml));
        Assert.Contains($"'{text}'", ommEx.Message);
        Assert.Contains("EPOCH", ommEx.Message);

        // The same documents with the dates as written read
        Assert.NotNull(new OpmReader().ReadFromString(OpmXml("2024-01-15T12:00:00", "2024-01-15T12:00:00", "2024-01-15T13:00:00")));
    }

    [Fact]
    public void Readers_ReadDayOfYearDates()
    {
        var expected = new DateTime(Row("day_of_year", "2026-013T05:00:55.752768").GetProperty("ticks").GetInt64(), DateTimeKind.Utc);
        var creation = new DateTime(Row("day_of_year", "2014-021T17:42:47.000").GetProperty("ticks").GetInt64(), DateTimeKind.Utc);

        // OMM: EPOCH and CREATION_DATE
        var ommXml = File.ReadAllText(Path.Combine("CCSDS", "iss.omm"))
            .Replace("<CREATION_DATE>2026-01-13T10:18:41</CREATION_DATE>", "<CREATION_DATE>2014-021T17:42:47.000</CREATION_DATE>")
            .Replace("<EPOCH>2026-01-13T05:00:55.752768</EPOCH>", "<EPOCH>2026-013T05:00:55.752768</EPOCH>");
        var omm = new OmmReader().ReadFromString(ommXml);
        Assert.Equal(expected, omm.Data.MeanElements.Epoch);
        Assert.Equal(creation, omm.Header.CreationDate);

        // OPM: EPOCH and CREATION_DATE
        var opm = new OpmReader().ReadFromString(OpmXml("2014-021T17:42:47.000", "2026-013T05:00:55.752768"));
        Assert.Equal(expected, opm.Data.StateVector.Epoch);
        Assert.Equal(creation, opm.Header.CreationDate);

        // CDM: CdmTests.ReadFromString_DayOfYearDates
    }

    [Fact]
    public void Readers_RejectTheLiteralDdd()
    {
        Assert.Throws<OpmParseException>(() => new OpmReader().ReadFromString(OpmXml("2021-DDDT12:00:00", "2026-013T05:00:55")));
        var ommXml = File.ReadAllText(Path.Combine("CCSDS", "iss.omm"))
            .Replace("<EPOCH>2026-01-13T05:00:55.752768</EPOCH>", "<EPOCH>2026-DDDT05:00:55.752768</EPOCH>");
        Assert.Throws<OmmParseException>(() => new OmmReader().ReadFromString(ommXml));
    }

    [Theory]
    [InlineData("0000-01-15T12:00:00.000")]
    [InlineData("0000-015T12:00:00.000")]
    [InlineData("\u0662\u0660\u0662\u0664-01-15T12:00:00.000")]
    [InlineData("\uFF12\uFF10\uFF12\uFF14-01-15T12:00:00.000")]
    public void Readers_RejectAYearZeroOrNonAsciiDigits(string text)
    {
        // The readers' own parse exception, not an exception of DateTime or int.Parse
        Assert.Throws<OpmParseException>(() => new OpmReader().ReadFromString(OpmXml("2024-01-15T12:00:00", text)));
        Assert.Throws<OpmParseException>(() => new OpmReader().ReadFromString(OpmXml(text, "2024-01-15T12:00:00")));
        var ommXml = File.ReadAllText(Path.Combine("CCSDS", "iss.omm"))
            .Replace("<EPOCH>2026-01-13T05:00:55.752768</EPOCH>", $"<EPOCH>{text}</EPOCH>");
        Assert.Throws<OmmParseException>(() => new OmmReader().ReadFromString(ommXml));

        // CDM: CdmTests.ReadFromString_YearZeroOrNonAsciiDigits
    }

    private static string OpmXml(string creationDate, string epoch, string maneuverEpoch = null)
    {
        var maneuver = maneuverEpoch == null
            ? string.Empty
            : $@"
                <maneuverParameters>
                    <MAN_EPOCH_IGNITION>{maneuverEpoch}</MAN_EPOCH_IGNITION>
                    <MAN_DURATION>0</MAN_DURATION>
                    <MAN_DELTA_MASS>0</MAN_DELTA_MASS>
                    <MAN_REF_FRAME>RTN</MAN_REF_FRAME>
                    <MAN_DV_1>0.001</MAN_DV_1>
                    <MAN_DV_2>0</MAN_DV_2>
                    <MAN_DV_3>0</MAN_DV_3>
                </maneuverParameters>";
        return $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<opm id=""CCSDS_OPM_VERS"" version=""3.0"">
    <header>
        <CREATION_DATE>{creationDate}</CREATION_DATE>
        <ORIGINATOR>TestOrg</ORIGINATOR>
    </header>
    <body>
        <segment>
            <metadata>
                <OBJECT_NAME>TestSat</OBJECT_NAME>
                <OBJECT_ID>2024-001A</OBJECT_ID>
                <CENTER_NAME>EARTH</CENTER_NAME>
                <REF_FRAME>ICRF</REF_FRAME>
                <TIME_SYSTEM>UTC</TIME_SYSTEM>
            </metadata>
            <data>
                <stateVector>
                    <EPOCH>{epoch}</EPOCH>
                    <X>6800</X>
                    <Y>0</Y>
                    <Z>0</Z>
                    <X_DOT>0</X_DOT>
                    <Y_DOT>7.5</Y_DOT>
                    <Z_DOT>0</Z_DOT>
                </stateVector>{maneuver}
            </data>
        </segment>
    </body>
</opm>";
    }
}
