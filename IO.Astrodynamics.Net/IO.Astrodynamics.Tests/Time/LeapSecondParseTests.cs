// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Time;

/// <summary>
/// The reading of a UTC leap second (LS2 of #616, decided by S. Guillet, 2026-12-04) by <see cref="TimeSystem.Time.Parse(string)"/>
/// and the strict CCSDS branch of the same grammar: 23:59:60.f UTC on the eve of a leap second of the table is the TAI
/// instant of CSPICE's <c>str2et</c> (<see cref="LeapSecondReference"/>), a <see cref="TimeSystem.Time"/> in TAI (LS1), the
/// CCSDS reading the second before; anywhere else a second 60 is refused.
/// </summary>
public class LeapSecondParseTests
{
    private static void AssertTai(long taiTicks, TimeSystem.Time time, string text)
    {
        Assert.Equal(TimeScale.TAI, time.Scale);
        Assert.Equal(taiTicks, time.DateTime.Ticks);
        Assert.True(TimeScaleConversions.IsInLeapSecond(time), text);
    }

    [Theory]
    [MemberData(nameof(LeapSecondReference.RowData), MemberType = typeof(LeapSecondReference))]
    public void Parse_OfAUtcLeapSecond_IsItsTaiInstant(string text, long taiTicks)
    {
        AssertTai(taiTicks, TimeSystem.Time.Parse(text + "Z"), text);
        AssertTai(taiTicks, TimeSystem.Time.Parse(text + " UTC"), text);
        AssertTai(taiTicks, TimeSystem.Time.Parse(text, TimeScale.UTC), text);
        Assert.True(TimeSystem.Time.TryParse(text + "Z", out var parsed));
        AssertTai(taiTicks, parsed, text);
    }

    [Theory]
    [MemberData(nameof(LeapSecondReference.RowData), MemberType = typeof(LeapSecondReference))]
    public void TheCcsdsBranch_ReadsTheInstant_ItsReadingTheSecondBefore(string text, long taiTicks)
    {
        Assert.True(CcsdsEpochParser.TryParse(text, out CcsdsDate date), text);
        AssertTai(taiTicks, date.LeapSecond!.Value, text);
        Assert.Equal(DateTimeKind.Utc, date.Reading.Kind);
        // 23:59:59.f, the UTC label of the instant
        Assert.Equal(date.LeapSecond.Value.ToUtc().DateTime, date.Reading);
        Assert.Equal(59, date.Reading.Second);

        // The writer's text: the same date, to the tick
        Assert.Equal(text.PadRight(27, '0'), TimeScaleConversions.LeapSecondText(date.LeapSecond.Value, ".fffffff"));
    }

    [Theory]
    [InlineData("2016-366T23:59:60.5")]
    [InlineData("1971-12-31T23:59:60.5")]
    [InlineData("2017-01-01T00:59:60.5+01:00")]
    // CSPICE's str2et carries the fraction on the day of 86401 s: 23:59:59.99999999 is 23:59:60.0 (it was 00:00:00 UTC of the
    // next day before #616, 1 s late)
    [InlineData("2016-12-31T23:59:59.99999999")]
    public void TheExtras_AreTheInstantsOfTheReference(string text)
    {
        long taiTicks = LeapSecondReference.ExtraTaiTicks(text);
        string utc = text.Contains('+') ? text : text + "Z";

        AssertTai(taiTicks, TimeSystem.Time.Parse(utc), text);
        Assert.True(CcsdsEpochParser.TryParse(text, out CcsdsDate date));
        AssertTai(taiTicks, date.LeapSecond!.Value, text);
    }

    [Fact]
    public void ASecondSixtyWhoseFractionCarries_IsTheNextDay_InUtc()
    {
        // 23:59:60.99999999 rounds to 23:59:61, 00:00:00 UTC of the next day, outside the leap second (str2et)
        long taiTicks = LeapSecondReference.ExtraTaiTicks("2016-12-31T23:59:60.99999999");
        var time = TimeSystem.Time.Parse("2016-12-31T23:59:60.99999999Z");

        Assert.Equal(TimeScale.UTC, time.Scale);
        Assert.Equal(new DateTime(2017, 1, 1), time.DateTime);
        Assert.Equal(taiTicks, time.ToTai().DateTime.Ticks);
        Assert.True(CcsdsEpochParser.TryParse("2016-12-31T23:59:60.99999999", out CcsdsDate date));
        Assert.Null(date.LeapSecond);
        Assert.Equal(new DateTime(2017, 1, 1), date.Reading);
    }

    [Theory]
    // A day without a leap second (str2et normalises it; refused: a newer leap second the table lacks would be read 1 s off)
    [InlineData("2015-12-31T23:59:60.5Z")]
    // Another minute (SPICE(BADTIMESTRING))
    [InlineData("2016-12-31T12:30:60.5Z")]
    // 22:59:60.5 UTC, no leap second
    [InlineData("2016-12-31T23:59:60.5+01:00")]
    // A uniform scale (SPICE(BADTIMESTRING) in TDB and TDT)
    [InlineData("2016-12-31T23:59:60.5 TAI")]
    [InlineData("2016-12-31T23:59:60.5 TDB")]
    [InlineData("2016-12-31T23:59:60.5 TT")]
    [InlineData("2016-12-31T23:59:60.5 GPS")]
    public void ASecondSixtyOfNoLeapSecond_IsRefused(string text)
    {
        var exception = Assert.Throws<FormatException>(() => TimeSystem.Time.Parse(text));
        Assert.Contains("second 60", exception.Message);
        Assert.False(TimeSystem.Time.TryParse(text, out _));
    }

    [Fact]
    public void AnUntaggedLeapSecond_ReadsInUtcOnly()
    {
        Assert.Throws<FormatException>(() => TimeSystem.Time.Parse("2016-12-31T23:59:60.5", TimeScale.TDB));
        // No scale: the scale is missing, as for any untagged string
        var exception = Assert.Throws<FormatException>(() => TimeSystem.Time.Parse("2016-12-31T23:59:60.5"));
        Assert.Contains("names no time scale", exception.Message);
        // A Z contradicts a scale given for an untagged string (D3.4 of #668)
        Assert.Throws<FormatException>(() => TimeSystem.Time.Parse("2016-12-31T23:59:60.5Z", TimeScale.TAI));
    }

    [Theory]
    [InlineData("2015-12-31T23:59:60.5", true)]
    [InlineData("2016-12-31T23:59:60.5", false)]
    public void TheCcsdsBranch_RefusesASecondSixtyOfNoLeapSecond_SayingSo(string text, bool utc)
    {
        Assert.False(CcsdsEpochParser.TryParse(text, utc, out _, out bool secondSixty));
        Assert.True(secondSixty);
    }

    [Fact]
    public void ToString_NeverWritesASecondSixty_ParseRoundTrips()
    {
        var instant = TimeSystem.Time.Parse("2016-12-31T23:59:60.5Z");

        Assert.Equal("2017-01-01T00:00:36.5000000 TAI", instant.ToString());
        Assert.True(TimeSystem.Time.Parse(instant.ToString()).EqualsExact(instant));
        // Its UTC label is the second before (LS1), another instant
        Assert.Equal("2016-12-31T23:59:59.5000000Z", instant.ToUtc().ToString());
        Assert.NotEqual(instant, instant.ToUtc());
    }

    [Fact]
    public void ANonLeapDate_IsUnchanged()
    {
        // 23:59:59.99999999 on a day without a leap second carries to 00:00:00 UTC, as before
        Assert.True(TimeSystem.Time.Parse("2015-12-31T23:59:59.99999999Z").EqualsExact(new TimeSystem.Time(2016, 1, 1, 0, 0, 0, TimeScale.UTC)));
        Assert.True(TimeSystem.Time.Parse("2016-12-31T23:59:59.99999999 TAI").EqualsExact(new TimeSystem.Time(2017, 1, 1, 0, 0, 0, TimeScale.TAI)));
        Assert.True(CcsdsEpochParser.TryParse("2016-12-31T23:59:59.99999999", false, out var date, out _));
        Assert.Null(date.LeapSecond);
        Assert.Equal(new DateTime(2017, 1, 1), date.Reading);
    }
}
