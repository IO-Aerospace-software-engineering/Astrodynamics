// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.SpaceTrack;
using IO.Astrodynamics.Tests.CCSDS.CDM;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.SpaceTrack;

/// <summary>The public list of encounters of space-track.org, on made-up rows that have its 16 fields.</summary>
public class PublicConjunctionListTests
{
    private static Dictionary<string, object?> Row(params (string Name, object? Value)[] changes)
    {
        var row = new Dictionary<string, object?>
        {
            ["CDM_ID"] = "990000001",
            ["CREATED"] = "2027-01-04 05:52:09.000000",
            ["EMERGENCY_REPORTABLE"] = "Y",
            ["TCA"] = "2027-01-06T23:08:51.726000",
            ["MIN_RNG"] = "412",
            ["PC"] = "0.0002317",
            ["SAT_1_ID"] = "90001",
            ["SAT_1_NAME"] = "SWIFT 8",
            ["SAT1_OBJECT_TYPE"] = "PAYLOAD",
            ["SAT1_RCS"] = "LARGE",
            ["SAT_1_EXCL_VOL"] = "5.00",
            ["SAT_2_ID"] = "90777",
            ["SAT_2_NAME"] = "EXERCISE DEB C",
            ["SAT2_OBJECT_TYPE"] = "DEBRIS",
            ["SAT2_RCS"] = "SMALL",
            ["SAT_2_EXCL_VOL"] = "1.00"
        };
        foreach (var (name, value) in changes)
        {
            row[name] = value;
        }

        return row;
    }

    private static string Json(params Dictionary<string, object?>[] rows) => JsonSerializer.Serialize(rows);

    private static PublicConjunction Read(params (string Name, object? Value)[] changes) =>
        Assert.Single(PublicConjunctionList.Parse(Json(Row(changes))).Conjunctions);

    private static void AssertIsTheRow(PublicConjunctionList list)
    {
        Assert.Empty(list.UnreadRows);
        var read = Assert.Single(list.Conjunctions);
        Assert.Equal("990000001", read.Id);
        Assert.Equal(new TimeSystem.Time(new DateTime(2027, 1, 4, 5, 52, 9), TimeScale.UTC), read.CreationDate);
        Assert.Equal(new TimeSystem.Time(new DateTime(2027, 1, 6, 23, 8, 51).AddTicks(7_260_000), TimeScale.UTC), read.Tca);
        Assert.Equal(TimeScale.UTC, read.Tca.Scale);
        Assert.Equal((412.0, 0.0002317, true), (read.MissDistanceMeters, read.CollisionProbability, read.IsEmergencyReportable));
        Assert.Equal((90001, "SWIFT 8", ObjectType.Payload, RadarSize.Large, 5.0),
            (read.Object1.NoradCatalogId, read.Object1.Name, read.Object1.ObjectType, read.Object1.RadarSize, read.Object1.ServiceRadiusMeters));
        Assert.Equal((90777, "EXERCISE DEB C", ObjectType.Debris, RadarSize.Small, 1.0),
            (read.Object2.NoradCatalogId, read.Object2.Name, read.Object2.ObjectType, read.Object2.RadarSize, read.Object2.ServiceRadiusMeters));
    }

    [Fact]
    public void AList_IsReadInJsonAndInCsvAlike()
    {
        AssertIsTheRow(PublicConjunctionList.Parse(Json(Row())));
        AssertIsTheRow(PublicConjunctionList.Parse(JsonSerializer.Serialize(Row())));

        // The figures without quotes, the names of the fields in another case
        AssertIsTheRow(PublicConjunctionList.Parse(Json(Row(("MIN_RNG", 412), ("PC", 2.317e-4), ("SAT_1_ID", 90001)))));
        AssertIsTheRow(PublicConjunctionList.Parse(Json(Row().ToDictionary(field => field.Key.ToLowerInvariant().Replace("sat_", "sat"), field => field.Value))));

        var names = Row().Keys.ToArray();
        var cells = Row().Values.Select(value => (string)value!).ToArray();
        AssertIsTheRow(PublicConjunctionList.Parse($"\uFEFF{string.Join(',', names)}\r\n{string.Join(',', cells)}\r\n\r\n"));
        AssertIsTheRow(PublicConjunctionList.Parse($"\"{string.Join("\",\"", names)}\"\n\"{string.Join("\",\"", cells)}\""));
    }

    [Fact]
    public void AQuotedCell_KeepsItsCommasItsQuotesAndItsLines()
    {
        const string name = "DEB \"C\",\r\nOLD";
        var cells = Row(("SAT_2_NAME", name)).Values.Select(value => $"\"{((string)value!).Replace("\"", "\"\"")}\"");
        Assert.Equal(name, Assert.Single(PublicConjunctionList.Parse($"{string.Join(',', Row().Keys)}\n{string.Join(',', cells)}").Conjunctions).Object2.Name);
    }

    [Theory]
    [InlineData("MIN_RNG", null, "It has no MIN_RNG.")]
    [InlineData("MIN_RNG", "far", "Its MIN_RNG is not a distance in m: 'far'.")]
    [InlineData("MIN_RNG", "-1", "Its MIN_RNG is not a distance in m: '-1'.")]
    [InlineData("MIN_RNG", "1e999", "Its MIN_RNG is not a distance in m: '1e999'.")]
    [InlineData("MIN_RNG", "1,000", "Its MIN_RNG is not a distance in m: '1,000'.")]
    [InlineData("TCA", " ", "It has no TCA.")]
    [InlineData("TCA", "2027-02-30T00:00:00", "Its TCA is not a date and a time: '2027-02-30T00:00:00'.")]
    [InlineData("TCA", "2027-01-06", "Its TCA is not a date and a time: '2027-01-06'.")]
    [InlineData("TCA", "2027-01-06T23:08:51 TAI", "Its TCA is not a date and a time: '2027-01-06T23:08:51 TAI'.")]
    [InlineData("SAT_2_ID", "UNKNOWN", "Its SAT2_ID is not a catalogue number: 'UNKNOWN'.")]
    [InlineData("SAT_2_ID", "0", "Its SAT2_ID is not a catalogue number: '0'.")]
    [InlineData("SAT_2_ID", "1234567890", "Its SAT2_ID is not a catalogue number: '1234567890'.")]
    [InlineData("SAT_1_ID", null, "It has no SAT1_ID.")]
    [InlineData("SAT_2_ID", "90001", "Its two objects have the same number, 90001.")]
    public void ARowThatCannotBeRead_IsSaid_AndHidesNoOther(string name, string? value, string reason)
    {
        var list = PublicConjunctionList.Parse(Json(Row(), Row((name, value)), Row()));
        Assert.Equal(2, list.Conjunctions.Count);
        Assert.Equal(new UnreadRow(2, reason), Assert.Single(list.UnreadRows));
        Assert.Equal("Public list[2 encounters, 1 rows not read]", list.ToString());
    }

    [Fact]
    public void AnElementThatIsNoObject_AndACutRow_AreNotRead()
    {
        var list = PublicConjunctionList.Parse($"[3,{JsonSerializer.Serialize(Row())}]");
        Assert.Single(list.Conjunctions);
        Assert.Equal(1, Assert.Single(list.UnreadRows).Row);

        var cut = PublicConjunctionList.Parse($"{string.Join(',', Row().Keys)}\n990000001,2027-01-04 05:52:09.000000\n{string.Join(',', Row().Values)}");
        Assert.Single(cut.Conjunctions);
        Assert.Equal(1, Assert.Single(cut.UnreadRows).Row);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("n/a", null)]
    [InlineData("1.0001", null)]
    [InlineData("-0.1", null)]
    [InlineData("0", 0.0)]
    [InlineData("1", 1.0)]
    [InlineData("4.5E-07", 4.5e-7)]
    public void AProbability_IsFromZeroToOne_OrNotGiven(string? text, double? expected) => Assert.Equal(expected, Read(("PC", text)).CollisionProbability);

    [Fact]
    public void WhatIsNotSaid_IsNull()
    {
        var row = Row().Where(field => field.Key is "TCA" or "MIN_RNG" or "SAT_1_ID" or "SAT_2_ID").ToDictionary(field => field.Key, field => field.Value);
        var read = Assert.Single(PublicConjunctionList.Parse(Json(row)).Conjunctions);
        Assert.Null(read.Id);
        Assert.Null(read.CreationDate);
        Assert.Null(read.CollisionProbability);
        Assert.False(read.IsEmergencyReportable);
        Assert.Equal(((string?)null, (ObjectType?)null, (RadarSize?)null, (double?)null),
            (read.Object1.Name, read.Object1.ObjectType, read.Object1.RadarSize, read.Object1.ServiceRadiusMeters));

        var unknown = Read(("CREATED", "yesterday"), ("SAT1_OBJECT_TYPE", "TBA"), ("SAT1_RCS", "N/A"), ("SAT_1_EXCL_VOL", "0"), ("EMERGENCY_REPORTABLE", "N"));
        Assert.Null(unknown.CreationDate);
        Assert.False(unknown.IsEmergencyReportable);
        Assert.Equal(((ObjectType?)null, (RadarSize?)null, (double?)null),
            (unknown.Object1.ObjectType, unknown.Object1.RadarSize, unknown.Object1.ServiceRadiusMeters));
    }

    [Theory]
    [InlineData("PAYLOAD", ObjectType.Payload)]
    [InlineData("rocket body", ObjectType.RocketBody)]
    [InlineData("DEBRIS", ObjectType.Debris)]
    [InlineData("UNKNOWN", ObjectType.Unknown)]
    [InlineData("OTHER", ObjectType.Other)]
    public void TheType_IsThatOfTheCdm(string text, ObjectType expected) => Assert.Equal(expected, Read(("SAT1_OBJECT_TYPE", text)).Object1.ObjectType);

    [Theory]
    [InlineData("5", 5)]
    [InlineData("270123", 270123)]
    [InlineData("799500123", 799500123)]
    [InlineData("T0123", 270123)]
    public void TheNumber_HasNineDigitsAtMost_OrTheFiveCharactersOfATle(string text, int expected) =>
        Assert.Equal((expected, RadarSize.Medium), (Read(("SAT_1_ID", text), ("SAT1_RCS", "MEDIUM")).Object1.NoradCatalogId, Read(("SAT1_RCS", "MEDIUM")).Object1.RadarSize));

    [Fact]
    public void ADateInALeapSecond_IsItsInstant() =>
        Assert.Equal(new TimeSystem.Time(new DateTime(2017, 1, 1, 0, 0, 36, 500), TimeScale.TAI), Read(("TCA", "2016-12-31T23:59:60.500")).Tca);

    [Theory]
    [InlineData("")]
    [InlineData("  \n ")]
    [InlineData(",\n")]
    [InlineData("\"")]
    [InlineData("<html>MIN_RNG</html>")]
    [InlineData("MIN_RNG,TCA\n1,2")]
    [InlineData("{\"MIN_RNG\": 412")]
    [InlineData("[{\"error\": \"You must be logged in\"}]")]
    [InlineData("[1, 2]")]
    [InlineData("[{\"TCA\": \"\\ud800\"}]")]
    public void ATextThatIsNoList_IsRefused(string text)
    {
        Assert.StartsWith("The text is not the public list of encounters", Assert.Throws<FormatException>(() => PublicConjunctionList.Parse(text)).Message);
        Assert.False(PublicConjunctionList.TryParse(text, out var list));
        Assert.Null(list);
        Assert.False(PublicConjunctionList.IsPublicList(text));
    }

    [Fact]
    public void AnEmptyList_IsOne_ButIsNotRecognised()
    {
        Assert.Empty(PublicConjunctionList.Parse("[]").Conjunctions);
        Assert.False(PublicConjunctionList.IsPublicList("[]"));
        Assert.Empty(PublicConjunctionList.Parse(string.Join(',', Row().Keys)).Conjunctions);
    }

    [Fact]
    public void AList_IsToldFromACompleteAlert()
    {
        Assert.True(PublicConjunctionList.IsPublicList(Json(Row())));
        Assert.True(PublicConjunctionList.IsPublicList(Json(Row(("TCA", null)))));
        Assert.False(PublicConjunctionList.IsPublicList(null));
        Assert.False(PublicConjunctionList.IsPublicList(CdmKvnTests.Text));

        // A complete alert in JSON has MISS_DISTANCE
        Assert.False(PublicConjunctionList.IsPublicList("[{\"TCA\":\"2027-01-06T23:08:51\",\"MISS_DISTANCE\":\"412\",\"SAT1_OBJECT_DESIGNATOR\":\"90001\"}]"));
    }

    [Fact]
    public void AFile_IsLoaded()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, Json(Row()));
            AssertIsTheRow(PublicConjunctionList.Load(path));
            Assert.True(PublicConjunctionList.TryLoad(path, out var list));
            AssertIsTheRow(list);
        }
        finally
        {
            File.Delete(path);
        }

        Assert.False(PublicConjunctionList.TryLoad(path, out _));
        Assert.False(PublicConjunctionList.TryLoad(null, out _));
        Assert.Throws<FileNotFoundException>(() => PublicConjunctionList.Load(path));
        Assert.Throws<ArgumentNullException>(() => PublicConjunctionList.Load(null!));
        Assert.Throws<ArgumentNullException>(() => PublicConjunctionList.Parse(null!));
    }

    [Fact]
    public void AnEncounterAnnouncedSeveralTimes_IsTheMostRecent_WhateverTheOrder()
    {
        (string, object?) id(string value) => ("CDM_ID", value);
        Dictionary<string, object?>[] rows =
        [
            Row(id("old"), ("CREATED", "2027-01-03 05:00:00")),
            Row(id("new"), ("CREATED", "2027-01-05 05:00:00"), ("TCA", "2027-01-06T23:08:55")),
            // The two objects in the other order, then without a date
            Row(id("turned"), ("CREATED", "2027-01-04 05:00:00"), ("SAT_1_ID", "90777"), ("SAT_2_ID", "90001")),
            Row(id("undated"), ("CREATED", null)),
            // Exactly 10 min after the most recent: another encounter; one of another object
            Row(id("later"), ("CREATED", "2027-01-02 05:00:00"), ("TCA", "2027-01-06T23:18:55")),
            Row(id("other"), ("CREATED", "2027-01-02 05:00:00"), ("SAT_2_ID", "90778"), ("TCA", "2027-01-05T00:00:00"))
        ];
        foreach (var order in new[] { rows, rows.Reverse().ToArray() })
        {
            var list = PublicConjunctionList.Parse(Json(order));
            Assert.Equal(6, list.Conjunctions.Count);
            Assert.Equal(["other", "new", "later"], list.LatestByEncounter().Select(row => row.Id!));
        }
    }
}
