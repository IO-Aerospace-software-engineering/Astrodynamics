// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using IO.Astrodynamics.ConformanceRunner.Comparison;
using IO.Astrodynamics.ConformanceRunner.Utilities;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using YamlDotNet.Serialization;

namespace IO.Astrodynamics.ConformanceRunner.Tests;

/// <summary>
/// The four readers of time strings of the runner, read by <see cref="Time.Parse(string)"/> since #660, against the
/// <see cref="DateTime.ParseExact(string, string[], IFormatProvider, DateTimeStyles)"/> readers they replace (copied
/// below as they were on <c>main</c> e74bfa2): every time string of the suite reads as before, the same calendar to the
/// tick and the same scale, and every string the former readers refused is refused.
/// </summary>
public class TimeStringReadersTests
{
    private static readonly string[] Lots = { "Fixture/Lot1", "Fixture/Lot2", "Fixture/Lot3", "Fixture/Lot4", "Fixture/Lot5", "Fixture/Lot6" };

    /// <summary>
    /// The time strings of the cases of the suite that no fixture holds (pointing_triad 001, eclipse 001, geosynchronous,
    /// propagator 001 to 005, tracking_data 001), read from conformance-tests 33286d2.
    /// </summary>
    private static readonly string[] OutsideTheFixtures =
    {
        "2021-01-01T00:00:00.000 TDB", "2023-12-15T00:25:00 UTC", "2023-12-15T01:36:00 UTC", "2023-12-15T02:22:00 UTC",
        "2023-12-15T03:33:00 UTC", "2023-12-15T04:19:00 UTC", "2023-12-15T05:30:00 UTC", "2023-12-15T06:16:00 UTC",
        "2023-12-15T07:27:00 UTC", "2023-12-15T08:13:00 UTC", "2023-12-15T09:24:00 UTC", "2023-12-15T10:10:00 UTC",
        "2023-12-15T11:21:00 UTC", "2023-12-15T12:00:00.000 UTC", "2025-06-01T10:30:00.000 UTC", "2025-06-02T10:30:00.000 UTC",
        "2025-06-15T00:00:00.000 UTC", "2025-06-15T23:56:04.0998101 UTC", "2025-08-25T11:55:44.000 UTC",
        "2025-08-26T11:55:44.000 UTC", "2026-01-15T12:00:00.000 TDB", "2026-02-09T10:22:58.958 UTC",
        "2026-02-10T10:22:58.958 UTC"
    };

    // A string that looks like a time: a date and a time of day, then a fraction, a tag or Z
    private static readonly Regex TimeLike = new(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}", RegexOptions.CultureInvariant);

    [Fact]
    public void EveryTimeStringOfTheSuite_ReadsAsBefore()
    {
        // Arrange: the time strings of the fixtures' inputs and goldens, and those of the cases outside the fixtures
        var strings = new SortedSet<string>(OutsideTheFixtures, StringComparer.Ordinal);
        foreach (var lot in Lots)
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(lot, "cases"), "inputs.yaml", SearchOption.AllDirectories))
            {
                Collect(new DeserializerBuilder().Build().Deserialize<object>(File.ReadAllText(file)), strings);
            }

            foreach (var file in Directory.EnumerateFiles(Path.Combine(lot, "cases"), "expected-result.json", SearchOption.AllDirectories))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(file));
                Collect(document.RootElement, strings);
            }
        }

        // Act and assert: each reader gives what its former reader gave, or refuses what it refused; 417 strings of the
        // suite at 33286d2, of eight forms
        Assert.True(strings.Count >= 417, $"{strings.Count} time strings");
        int read = 0;
        foreach (var text in strings)
        {
            read += SameOutcome(text, EpochParser.Parse, Legacy.Parse);
            read += SameOutcome(text, EpochParser.ParseWindowEnd, Legacy.ParseWindowEnd);
            read += SameOutcome(text, EpochParser.ParseInstant, Legacy.ParseInstant);
            read += SameOutcome(text, s => Calendar(InputParser.ParseOmmEpoch(s)), s => Calendar(Legacy.ParseOmmEpoch(s)));
            read += SameOutcome(text, s => Calendar(OutputComparer.ParseCalendarInstant(s)), s => Calendar(Legacy.ParseCalendarInstant(s)));
        }

        // Every string is read by at least one reader
        Assert.True(read >= strings.Count, $"{read} reads of {strings.Count} strings");
    }

    [Theory]
    [InlineData("2026-03-20T00:18:37.494Z")]
    [InlineData("2026-03-20T00:18:37Z")]
    [InlineData("2026-03-20T00:18:37.1234567Z")]
    [InlineData("2026-03-20T00:18:37.12345678Z")] // eight decimals
    [InlineData("2026-02-30T00:18:37Z")] // 30 February
    [InlineData("2026-03-20T00:18:60Z")] // second 60
    [InlineData("2026-03-20 00:18:37Z")]
    [InlineData("2026-03-20T00:18:37z")]
    public void AZuluInstant_ReadsAsBefore(string instant)
    {
        SameOutcome(instant, EpochParser.ParseInstant, Legacy.ParseInstant);
    }

    [Fact]
    public void AZuluInstantWithADecimalPointAndNoDecimal_IsRefused()
    {
        // The one string a former reader read that the new one refuses: ParseExact's optional fraction (FFFFFFF) took a
        // point without a digit. No golden writes it, and ISO 8601 takes no empty fraction
        Assert.Equal(new DateTime(2026, 3, 20, 0, 18, 37), Legacy.ParseInstant("2026-03-20T00:18:37.Z").DateTime);
        Assert.Throws<FormatException>(() => EpochParser.ParseInstant("2026-03-20T00:18:37.Z"));
    }

    [Theory]
    // The strings Time.Parse reads and the former readers refused (#660's measurement): the patterns still refuse them
    [InlineData("2026-03-20T00:00:00.0001 UTC")]
    [InlineData("2026-03-20T00:00:00 utc")]
    [InlineData("2026-03-20T00:00:00UTC")]
    [InlineData("2026-03-20T00:00:00 GPS")]
    [InlineData("2026-03-20T00:00:00 TDT")]
    [InlineData("2026-03-20 00:00:00 UTC")]
    [InlineData("2026-03-20T00:00:00")]
    // And those both refuse
    [InlineData("2021-02-30T12:00:00.000 TDB")]
    [InlineData("2021-03-20T12:00:60.000 TDB")]
    [InlineData("2026-11-07T04:59:16.885123")]
    [InlineData("2026-11-07T04:59:16.885123 UTC")]
    [InlineData("2026-11-07T04:59:16.8851234 UTC")]
    [InlineData("2026-02-30T04:59:16.885123 UTC")]
    [InlineData("2026-02-30T04:59:16.885123")]
    [InlineData("2026-11-07T04:59:60.885123")]
    [InlineData("2026-11-07T04:59:16.1234567")]
    [InlineData("")]
    public void AStringOutsideTheSchema_HasTheOutcomeOfTheFormerReaders(string text)
    {
        SameOutcome(text, EpochParser.Parse, Legacy.Parse);
        SameOutcome(text, EpochParser.ParseWindowEnd, Legacy.ParseWindowEnd);
        SameOutcome(text, EpochParser.ParseInstant, Legacy.ParseInstant);
        SameOutcome(text, s => Calendar(InputParser.ParseOmmEpoch(s)), s => Calendar(Legacy.ParseOmmEpoch(s)));
        SameOutcome(text, s => Calendar(OutputComparer.ParseCalendarInstant(s)), s => Calendar(Legacy.ParseCalendarInstant(s)));
    }

    [Fact]
    public void ADateNoCalendarHolds_NamesTheEpoch()
    {
        var exception = Assert.Throws<FormatException>(() => EpochParser.Parse("2021-02-30T12:00:00.000 TDB"));

        Assert.Contains("2021-02-30", exception.Message);
        Assert.Contains("not a date of the calendar", exception.Message);
    }

    // 1 when both readers read the string, the same calendar to the tick in the same scale; 0 when both refuse it with a
    // FormatException
    private static int SameOutcome(string text, Func<string, Time> reader, Func<string, Time> former)
    {
        var expected = Record(text, former);
        var actual = Record(text, reader);
        if (expected.Error != null)
        {
            Assert.True(actual.Error is FormatException, $"'{text}': refused before ({expected.Error.GetType().Name}), now {actual.Error?.GetType().Name ?? actual.Time.ToString()}");
            return 0;
        }

        Assert.True(actual.Error == null, $"'{text}': read before, now {actual.Error?.Message}");
        Assert.Equal(expected.Time.DateTime.Ticks, actual.Time.DateTime.Ticks);
        Assert.Equal(expected.Time.Scale, actual.Time.Scale);
        return 1;
    }

    private static (Time Time, Exception Error) Record(string text, Func<string, Time> reader)
    {
        try
        {
            return (reader(text), null);
        }
        catch (Exception ex)
        {
            return (default, ex);
        }
    }

    // A calendar the OMM and TLE readers return, compared by its ticks: their scale is TIME_SYSTEM's or UTC, the caller's
    private static Time Calendar(DateTime dateTime) => new(DateTime.SpecifyKind(dateTime, DateTimeKind.Unspecified), TimeScale.TDB);

    private static void Collect(object node, ISet<string> strings)
    {
        switch (node)
        {
            case Dictionary<object, object> map:
                foreach (var value in map.Values) Collect(value, strings);
                break;
            case List<object> list:
                foreach (var value in list) Collect(value, strings);
                break;
            case string text when TimeLike.IsMatch(text):
                strings.Add(text);
                break;
        }
    }

    private static void Collect(JsonElement element, ISet<string> strings)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject()) Collect(property.Value, strings);
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) Collect(item, strings);
                break;
            case JsonValueKind.String when TimeLike.IsMatch(element.GetString()!):
                strings.Add(element.GetString());
                break;
        }
    }

    /// <summary>The four readers before #660, as they were on <c>main</c> e74bfa2.</summary>
    private static class Legacy
    {
        private static readonly Regex Expression = new(EpochParser.Pattern, RegexOptions.CultureInvariant);
        private static readonly Regex WindowEndExpression = new(EpochParser.WindowEndPattern, RegexOptions.CultureInvariant);

        private static readonly string[] Formats =
        {
            "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss'.'f", "yyyy-MM-dd'T'HH:mm:ss'.'ff", "yyyy-MM-dd'T'HH:mm:ss'.'fff",
            "yyyy-MM-dd'T'HH:mm:ss'.'ffff", "yyyy-MM-dd'T'HH:mm:ss'.'fffff", "yyyy-MM-dd'T'HH:mm:ss'.'ffffff",
            "yyyy-MM-dd'T'HH:mm:ss'.'fffffff"
        };

        private static readonly string[] ZuluFormats = { "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss'.'FFFFFFF" };

        private static readonly Regex OmmEpochPattern =
            new(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,6})?$", RegexOptions.CultureInvariant);

        private static readonly string[] OmmEpochFormats =
        {
            "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss'.'f", "yyyy-MM-dd'T'HH:mm:ss'.'ff", "yyyy-MM-dd'T'HH:mm:ss'.'fff",
            "yyyy-MM-dd'T'HH:mm:ss'.'ffff", "yyyy-MM-dd'T'HH:mm:ss'.'fffff", "yyyy-MM-dd'T'HH:mm:ss'.'ffffff"
        };

        private static readonly Regex CalendarInstantPattern =
            new(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{6} UTC$", RegexOptions.CultureInvariant);

        public static Time Parse(string epoch) => Read(epoch, Expression);

        public static Time ParseWindowEnd(string epoch) => Read(epoch, WindowEndExpression);

        public static Time ParseInstant(string instant)
        {
            if (instant != null && instant.EndsWith('Z'))
            {
                var dateTime = DateTime.ParseExact(instant[..^1], ZuluFormats, CultureInfo.InvariantCulture, DateTimeStyles.None);
                return new Time(dateTime, TimeScale.UTC);
            }

            return Parse(instant);
        }

        public static DateTime ParseOmmEpoch(string epoch)
        {
            var match = epoch == null ? Match.Empty : OmmEpochPattern.Match(epoch);
            if (!match.Success || match.Length != epoch.Length)
            {
                throw new FormatException(epoch);
            }

            return DateTime.ParseExact(epoch, OmmEpochFormats, CultureInfo.InvariantCulture, DateTimeStyles.None);
        }

        public static DateTime ParseCalendarInstant(string instant)
        {
            var match = instant == null ? Match.Empty : CalendarInstantPattern.Match(instant);
            if (!match.Success || match.Length != instant.Length)
            {
                throw new FormatException(instant);
            }

            return DateTime.ParseExact(instant[..^4], "yyyy-MM-dd'T'HH:mm:ss'.'ffffff", CultureInfo.InvariantCulture, DateTimeStyles.None);
        }

        private static Time Read(string epoch, Regex expression)
        {
            var match = epoch == null ? Match.Empty : expression.Match(epoch);
            if (!match.Success || match.Length != epoch.Length)
            {
                throw new FormatException(epoch);
            }

            int space = epoch.IndexOf(' ');
            var dateTime = DateTime.ParseExact(epoch[..space], Formats, CultureInfo.InvariantCulture, DateTimeStyles.None);
            var scale = epoch[(space + 1)..] switch
            {
                "UTC" => TimeScale.UTC,
                "TAI" => TimeScale.TAI,
                "TT" => TimeScale.TT,
                _ => TimeScale.TDB
            };
            return new Time(dateTime, scale);
        }
    }
}
