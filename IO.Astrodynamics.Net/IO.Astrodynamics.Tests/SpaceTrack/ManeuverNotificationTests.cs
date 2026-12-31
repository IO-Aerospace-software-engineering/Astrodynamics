// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.SpaceTrack;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.SpaceTrack;

using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The maneuver notification of the Spaceflight Safety Handbook of space-track.org (version 1.7, pages 30 to 36). The files are
/// made up, in the layout of the handbook: those of the service are not copied here.
/// </summary>
public class ManeuverNotificationTests
{
    // The layout approved in the design of the lot, its values invented
    internal static readonly string Text = """
        CCSDS_OPM_VERS = 2.0
        CREATION_DATE = 2027-01-03T08:12:00.000
        ORIGINATOR = EXAMPLE
        USER_DEFINED_RELEASABILITY = PRIVATE
        USER_DEFINED_CLASSIFICATION = UNCLASSIFIED

        OBJECT_NAME = TERN
        USER_DEFINED_NORAD_CAT_ID = 99999
        CENTER_NAME = EARTH
        TIME_SYSTEM = UTC

        MAN_EPOCH_IGNITION = 2027-01-04T11:02:21.800
        MAN_DURATION = 248.400 [s]
        MAN_REF_FRAME = RTN
        MAN_DV_1 = 0.000000000 [km/s]
        MAN_DV_2 = 0.000398330 [km/s]
        MAN_DV_3 = 0.000000000 [km/s]
        USER_DEFINED_MAN_ID = 99999-20270104T1102
        USER_DEFINED_EPHEM = MEME_99999_TERN_0030812_operational_mnvr_unclassified.txt
        USER_DEFINED_MAN_PURPOSE = COLA
        USER_DEFINED_TCA = 2027-01-05T22:30:45.120
        USER_DEFINED_MAN_STATUS = PREDICTED
        """.ReplaceLineEndings("\n") + "\n";

    // A file with everything the handbook allows, without what it wants: a state, a mass change, no catalogue number
    private static readonly string FullText = """
        CCSDS_OPM_VERS = 2.0
        COMMENT A comment of the head
        CREATION_DATE = 2027-01-03T08:12:00.000
        ORIGINATOR = EXAMPLE
        USER_DEFINED_RELEASABILITY = PUBLIC
        USER_DEFINED_CLASSIFICATION = UNCLASSIFIED

        OBJECT_NAME = TERN
        OBJECT_ID = 2020-999A
        CENTER_NAME = EARTH
        REF_FRAME = EME2000
        TIME_SYSTEM = UTC

        EPOCH = 2027-01-03T08:00:00.000
        X = 6655.9942 [km]
        Y = -218.5751 [km]
        Z = -82.9177 [km]
        X_DOT = 0.11548208 [km/s]
        Y_DOT = 7.47042605 [km/s]
        Z_DOT = -0.00101495 [km/s]
        MASS = 1913.0 [kg]
        USER_DEFINED_NOTE = free = text

        COMMENT The first
        MAN_EPOCH_IGNITION = 2027-01-04T11:02:21.800
        MAN_DURATION = 248.400 [s]
        MAN_DELTA_MASS = -1.2 [kg]
        MAN_REF_FRAME = RTN
        MAN_DV_1 = -0.000100000 [km/s]
        MAN_DV_2 = 0.000398330 [km/s]
        MAN_DV_3 = 0.000000001 [km/s]
        USER_DEFINED_MAN_PURPOSE = SK
        USER_DEFINED_MAN_STATUS = DETERMINED
        USER_DEFINED_THRUSTER = B2

        MAN_EPOCH_IGNITION = 2027-01-05T11:02:21.800
        MAN_DURATION = 0.000 [s]
        MAN_REF_FRAME = TNW
        MAN_DV_1 = 0.000100000 [km/s]
        MAN_DV_2 = 0.000000000 [km/s]
        MAN_DV_3 = 0.000000000 [km/s]
        USER_DEFINED_MAN_STATUS = CANCELLED
        """.ReplaceLineEndings("\n") + "\n";

    private static Time Utc(int day, int hour, int minute, double second) => new Time(2027, 1, day, hour, minute, 0, 0, 0, TimeScale.UTC).AddSeconds(second);

    private static NotifiedManeuver Maneuver() =>
        new(Utc(4, 11, 2, 21.8), TimeSpan.FromSeconds(248.4), new Vector3(0, 0.39833, 0), ManeuverPurpose.CollisionAvoidance, ManeuverStatus.Predicted)
        {
            Id = "99999-20270104T1102",
            EphemerisFileName = SpaceTrackFileNames.ForEphemeris(99999, "TERN", Utc(3, 8, 12, 0), SpaceTrackEphemerisKind.Operational, "mnvr"),
            Tca = Utc(5, 22, 30, 45.12)
        };

    private static ManeuverNotification Notification() => new("EXAMPLE", "TERN", 99999, Utc(3, 8, 12, 0), [Maneuver()]);

    [Fact]
    public void ANotification_IsWrittenInTheLayoutApproved()
    {
        Assert.Empty(Notification().GetMissingFields());
        Assert.Equal(Text, Notification().ToKvn());
    }

    [Fact]
    public void Parse_GivesTheValuesOfTheText()
    {
        var read = ManeuverNotification.Parse(Text);
        Assert.Equal(("2.0", "EXAMPLE", "TERN", 99999), (read.Version, read.Originator, read.ObjectName, read.NoradCatalogId));
        Assert.False(read.IsPublic);
        Assert.Equal(ManeuverNotification.Unclassified, read.Classification);
        Assert.Equal(Utc(3, 8, 12, 0), read.CreationDate);
        var maneuver = Assert.Single(read.Maneuvers);
        Assert.Equal(Utc(4, 11, 2, 21.8), maneuver.Ignition);
        Assert.Equal(TimeScale.UTC, maneuver.Ignition.Scale);
        Assert.Equal(TimeSpan.FromSeconds(248.4), maneuver.Duration);
        Assert.Equal(new Vector3(0, 0.39833, 0), maneuver.DeltaV);
        Assert.Equal("RTN", maneuver.ReferenceFrame);
        Assert.Equal(ManeuverPurpose.CollisionAvoidance, maneuver.Purpose);
        Assert.Equal(ManeuverStatus.Predicted, maneuver.Status);
        Assert.Equal("99999-20270104T1102", maneuver.Id);
        Assert.Equal("MEME_99999_TERN_0030812_operational_mnvr_unclassified.txt", maneuver.EphemerisFileName);
        Assert.Equal(Utc(5, 22, 30, 45.12), maneuver.Tca);
        Assert.Empty(read.GetMissingFields());
        Assert.Empty(read.OtherFields);
        Assert.Equal(Text, read.ToKvn());
    }

    // The official examples are of this kind: every field and every value must come back
    [Fact]
    public void AFileWithAStateAndWithoutTheNumber_IsReadAndWrittenAgain()
    {
        var read = ManeuverNotification.Parse(FullText);
        Assert.Null(read.NoradCatalogId);
        Assert.True(read.IsPublic);
        Assert.Equal(["A comment of the head"], read.Comments);
        Assert.Contains(new NotificationField("X", "6655.9942 [km]"), read.OtherFields);
        Assert.Contains(new NotificationField("USER_DEFINED_NOTE", "free = text"), read.OtherFields);
        Assert.Equal(["The first"], read.Maneuvers[0].Comments);
        Assert.Equal([new NotificationField("MAN_DELTA_MASS", "-1.2 [kg]"), new NotificationField("USER_DEFINED_THRUSTER", "B2")], read.Maneuvers[0].OtherFields);
        Assert.Equal(new Vector3(-0.1, 0.39833, 0.000001), read.Maneuvers[0].DeltaV);
        Assert.Equal("TNW", read.Maneuvers[1].ReferenceFrame);
        Assert.Null(read.Maneuvers[1].Purpose);

        Assert.Equal(["USER_DEFINED_NORAD_CAT_ID", "USER_DEFINED_MAN_PURPOSE"], read.GetMissingFields());
        Assert.Contains("USER_DEFINED_NORAD_CAT_ID, USER_DEFINED_MAN_PURPOSE", Assert.Throws<InvalidOperationException>(() => read.ToKvn()).Message);
        Assert.Equal(FullText, read.ToKvn(allowMissingFields: true));
    }

    // The fields of the service may come in another order, and those of the message after a maneuver
    [Fact]
    public void TheOrderOfTheFields_DoesNotCount()
    {
        var lines = Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        var norad = lines.Single(l => l.Contains("NORAD"));
        var classification = lines.Single(l => l.Contains("CLASSIFICATION"));
        lines.RemoveAll(l => l == norad || l == classification);
        lines.Reverse(lines.FindIndex(l => l.StartsWith("MAN_DURATION")), 10);
        lines.AddRange([norad, classification]);
        Assert.Equal(Text, ManeuverNotification.Parse(string.Join("\r\n", lines)).ToKvn());
    }

    [Theory]
    [InlineData("MAN_DURATION = 248.400 [s]", "MAN_DURATION = 248.400 [min]", "the unit of MAN_DURATION is [s]")]
    [InlineData("MAN_DURATION = 248.400 [s]", "MAN_DURATION = -1 [s]", "zero or more")]
    [InlineData("MAN_DURATION = 248.400 [s]", "MAN_DURATION = 1e300 [s]", "")]
    [InlineData("MAN_DV_2 = 0.000398330 [km/s]", "MAN_DV_2 = 0.000398330 [m/s]", "the unit of MAN_DV_2 is [km/s]")]
    [InlineData("MAN_DV_2 = 0.000398330 [km/s]", "MAN_DV_2 = NaN", "not a finite number")]
    [InlineData("MAN_DV_2 = 0.000398330 [km/s]", "MAN_DV_1 = 0.0", "MAN_DV_1 is given twice")]
    [InlineData("MAN_DV_2 = 0.000398330 [km/s]", "", "MAN_DV_2 is missing", -4)]
    [InlineData("MAN_DV_2 = 0.000398330 [km/s]", "MASS = 1.0", "MASS is not a field of a maneuver")]
    [InlineData("OBJECT_NAME = TERN", "MAN_DURATION = 1.0", "MAN_DURATION is a field of a maneuver")]
    [InlineData("MAN_DV_2 = 0.000398330 [km/s]", "MAN_SPEED = 1.0", "MAN_SPEED is not a keyword")]
    [InlineData("USER_DEFINED_MAN_PURPOSE = COLA", "USER_DEFINED_MAN_PURPOSE = AVOID", "USER_DEFINED_MAN_PURPOSE is one of AEROBRAKE")]
    [InlineData("USER_DEFINED_MAN_STATUS = PREDICTED", "USER_DEFINED_MAN_STATUS = PLANNED", "USER_DEFINED_MAN_STATUS is one of PREDICTED")]
    [InlineData("USER_DEFINED_RELEASABILITY = PRIVATE", "USER_DEFINED_RELEASABILITY = SECRET", "is PUBLIC or PRIVATE")]
    [InlineData("USER_DEFINED_NORAD_CAT_ID = 99999", "USER_DEFINED_NORAD_CAT_ID = T0001", "a number of 5 or 9 digits")]
    [InlineData("USER_DEFINED_NORAD_CAT_ID = 99999", "USER_DEFINED_NORAD_CAT_ID =", "")]
    [InlineData("CENTER_NAME = EARTH", "CENTER_NAME = MOON", "CENTER_NAME is EARTH")]
    [InlineData("TIME_SYSTEM = UTC", "TIME_SYSTEM = TAI", "TIME_SYSTEM is UTC")]
    [InlineData("USER_DEFINED_TCA = 2027-01-05T22:30:45.120", "USER_DEFINED_TCA = tomorrow", "USER_DEFINED_TCA")]
    [InlineData("USER_DEFINED_MAN_ID = 99999-20270104T1102", "USER_DEFINED_MAN_ID = 1234567890123456789012345678901", "30 at most", -6)]
    [InlineData("ORIGINATOR = EXAMPLE", "ORIGINATOR EXAMPLE", "not of the form 'keyword = value'")]
    [InlineData("CCSDS_OPM_VERS = 2.0", "CCSDS_CDM_VERS = 1.0", "the first keyword is CCSDS_CDM_VERS")]
    public void ALineTheHandbookDoesNotAllow_IsRefusedWithItsNumber(string line, string by, string expected, int from = 0)
    {
        var text = Text.Replace(line + "\n", by + "\n");
        Assert.NotEqual(Text, text);
        var refusal = Assert.Throws<ManeuverNotificationException>(() => ManeuverNotification.Parse(text));
        Assert.Contains(expected, refusal.Message);
        Assert.Contains($"Line {refusal.Line}: ", refusal.Message);
        if (expected.Length > 0 && !expected.StartsWith("zero"))
        {
            Assert.Equal(Array.IndexOf(Text.Split('\n'), line) + 1 + from, refusal.Line);
        }

        Assert.False(ManeuverNotification.TryParse(text, out _));
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("COMMENT only", 1)]
    [InlineData("CCSDS_OPM_VERS = 2.0\nORIGINATOR = A", 2)]
    public void ATextWithoutAManeuver_IsRefused(string text, int line) =>
        Assert.Equal(line, Assert.Throws<ManeuverNotificationException>(() => ManeuverNotification.Parse(text)).Line);

    [Fact]
    public void WhatACollisionAvoidanceLacks_IsSaid()
    {
        var notification = new ManeuverNotification("EXAMPLE", "TERN", 99999, Utc(3, 8, 12, 0), [Maneuver() with { Tca = null }]);
        Assert.Equal(["USER_DEFINED_TCA"], notification.GetMissingFields());
        Assert.Throws<InvalidOperationException>(() => notification.ToKvn());
        Assert.DoesNotContain("TCA", notification.ToKvn(allowMissingFields: true));
    }

    [Fact]
    public void EveryPurposeAndStatus_ComesBack()
    {
        foreach (var purpose in Enum.GetValues<ManeuverPurpose>())
        {
            Assert.True(SpaceTrackCodes.TryParsePurpose(purpose.ToCode().ToLowerInvariant(), out var read));
            Assert.Equal(purpose, read);
        }

        foreach (var status in Enum.GetValues<ManeuverStatus>())
        {
            var maneuver = Maneuver() with { Status = status };
            Assert.Equal(status, ManeuverNotification.Parse(new ManeuverNotification("A", "B", 5, Utc(3, 0, 0, 0), [maneuver]).ToKvn()).Maneuvers[0].Status);
        }

        // The codes of the handbook, page 35
        Assert.Equal("AEROBRAKE ATT_ADJUST COLA DEORBIT DISPOSAL FLYBY_TARG LEOP MNVR_CLEANUP MASS_ADJUST TRIM OTHER PER_RED RELOCATION SCI_OBJ SPIN_RATE_ADJUST SK TRAJ_CORR",
            string.Join(' ', Enum.GetValues<ManeuverPurpose>().Select(p => p.ToCode())));
        Assert.False(SpaceTrackCodes.TryParsePurpose(null, out _));
        Assert.False(SpaceTrackCodes.TryParseStatus("DONE", out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => ((ManeuverPurpose)99).ToCode());
        Assert.Throws<ArgumentOutOfRangeException>(() => ((ManeuverStatus)99).ToCode());
    }

    // The values are those of the file from the start: what is written and read again is equal
    [Fact]
    public void TheValues_AreThoseTheFileHolds()
    {
        var random = new Random(20261231);
        for (int i = 0; i < 2000; i++)
        {
            var maneuver = new NotifiedManeuver(Utc(1, 0, 0, random.NextDouble() * 1e6), TimeSpan.FromSeconds(random.NextDouble() * 5000),
                new Vector3(random.NextDouble() - 0.5, (random.NextDouble() - 0.5) * 100, (random.NextDouble() - 0.5) * 1e-4), ManeuverPurpose.CollisionAvoidance, ManeuverStatus.Predicted)
            {
                Tca = Utc(1, 0, 0, random.NextDouble() * 1e6)
            };
            var read = ManeuverNotification.Parse(new ManeuverNotification("A", "B", 1, Utc(1, 0, 0, random.NextDouble() * 1e5), [maneuver]).ToKvn()).Maneuvers[0];
            Assert.Equal((maneuver.Ignition, maneuver.Duration, maneuver.DeltaV, maneuver.Tca), (read.Ignition, read.Duration, read.DeltaV, read.Tca));
        }
    }

    [Fact]
    public void AnIgnitionInAnyScale_IsWrittenInUtc()
    {
        var tai = Maneuver().Ignition.ToTai();
        var maneuver = new NotifiedManeuver(tai, TimeSpan.Zero, Vector3.Zero, ManeuverPurpose.Trim, ManeuverStatus.Predicted);
        Assert.Contains("MAN_EPOCH_IGNITION = 2027-01-04T11:02:21.800\nMAN_DURATION = 0.000 [s]", new ManeuverNotification("A", "B", 1, tai, [maneuver]).ToKvn());

        // Inside the leap second of the end of 2016, at its beginning and rounded out of it
        var leap = new Time(2017, 1, 1, 0, 0, 36, 0, 0, TimeScale.TAI);
        foreach (var (seconds, expected) in new[] { (0.25, "2016-12-31T23:59:60.250"), (0.9996, "2017-01-01T00:00:00.000"), (-0.0004, "2016-12-31T23:59:60.000") })
        {
            var inside = new NotifiedManeuver(leap.AddSeconds(seconds), TimeSpan.Zero, Vector3.Zero, ManeuverPurpose.Trim, ManeuverStatus.Determined);
            var text = new ManeuverNotification("A", "B", 1, tai, [inside]).ToKvn();
            Assert.Contains($"MAN_EPOCH_IGNITION = {expected}\n", text);
            Assert.Equal(inside.Ignition, ManeuverNotification.Parse(text).Maneuvers[0].Ignition);
        }
    }

    [Fact]
    public void TheTypes_RefuseWhatNoFileHolds()
    {
        var at = Utc(3, 0, 0, 0);
        NotifiedManeuver[] one = [Maneuver()];
        Assert.Equal("originator", Assert.Throws<ArgumentNullException>(() => new ManeuverNotification(null!, "B", 1, at, one)).ParamName);
        Assert.Equal("originator", Assert.Throws<ArgumentException>(() => new ManeuverNotification(" ", "B", 1, at, one)).ParamName);
        Assert.Equal("objectName", Assert.Throws<ArgumentException>(() => new ManeuverNotification("A", "Étoile", 1, at, one)).ParamName);
        Assert.Equal("objectName", Assert.Throws<ArgumentException>(() => new ManeuverNotification("A", new string('B', 201), 1, at, one)).ParamName);
        Assert.Equal("noradCatalogId", Assert.Throws<ArgumentOutOfRangeException>(() => new ManeuverNotification("A", "B", 0, at, one)).ParamName);
        Assert.Equal("noradCatalogId", Assert.Throws<ArgumentOutOfRangeException>(() => new ManeuverNotification("A", "B", 1_000_000_000, at, one)).ParamName);
        Assert.Equal("maneuvers", Assert.Throws<ArgumentException>(() => new ManeuverNotification("A", "B", 1, at, [])).ParamName);
        Assert.Equal("maneuvers", Assert.Throws<ArgumentException>(() => new ManeuverNotification("A", "B", 1, at, [null!])).ParamName);
        Assert.Equal("maneuvers", Assert.Throws<ArgumentNullException>(() => new ManeuverNotification("A", "B", 1, at, null!)).ParamName);
        Assert.Equal("duration", Assert.Throws<ArgumentOutOfRangeException>(() => new NotifiedManeuver(at, TimeSpan.FromTicks(-1), Vector3.Zero, default, default)).ParamName);
        Assert.Equal("deltaV", Assert.Throws<ArgumentOutOfRangeException>(() => new NotifiedManeuver(at, default, new Vector3(double.NaN, 0, 0), default, default)).ParamName);
        Assert.Throws<ArgumentOutOfRangeException>(() => new NotifiedManeuver(at, default, Vector3.Zero, (ManeuverPurpose)99, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => Maneuver() with { Status = (ManeuverStatus)99 });
        Assert.Throws<ArgumentException>(() => Maneuver() with { Id = new string('1', 31) });
        Assert.Throws<ArgumentException>(() => Maneuver() with { EphemerisFileName = "a\nb" });
        Assert.Throws<ArgumentNullException>(() => Maneuver() with { Comments = null! });
        Assert.Throws<InvalidOperationException>(() => new ManeuverNotification("A", "B", 1, at, one) { Comments = ["é"] }.ToKvn());
    }

    [Fact]
    public void Save_WritesTheTextInAsciiAndLoadReadsIt()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.opm");
        try
        {
            Assert.False(ManeuverNotification.TryLoad(path, out _));
            Assert.False(ManeuverNotification.TryLoad(null, out _));
            Assert.Throws<FileNotFoundException>(() => ManeuverNotification.Load(path));
            Notification().Save(path);
            Assert.Equal(Text, Encoding.ASCII.GetString(File.ReadAllBytes(path)));
            Assert.Equal(Text, ManeuverNotification.Load(path).ToKvn());
            Assert.True(ManeuverNotification.TryLoad(path, out var read));
            Assert.Equal("TERN", read.ObjectName);

            // A refusal leaves the file as it was
            Assert.Throws<InvalidOperationException>(() => ManeuverNotification.Parse(FullText).Save(path));
            Assert.Equal(Text, File.ReadAllText(path));
            ManeuverNotification.Parse(FullText).Save(path, allowMissingFields: true);
            Assert.Equal(FullText, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ANotification_IsToldFromAnOpmOfTheStandard()
    {
        Assert.True(ManeuverNotification.IsNotification(Text));
        Assert.True(ManeuverNotification.IsNotification("\uFEFF" + FullText.Replace("\n", "\r\n")));
        Assert.False(ManeuverNotification.IsNotification(CCSDS.OPM.OpmKvnTests.Text));
        Assert.False(ManeuverNotification.IsNotification("USER_DEFINED_MAN_PURPOSE = COLA"));
        Assert.False(ManeuverNotification.IsNotification(null));
        Assert.False(ManeuverNotification.TryParse(CCSDS.OPM.OpmKvnTests.Text, out var _) && false);
        Assert.False(ManeuverNotification.TryParse(null, out _));
        Assert.IsAssignableFrom<CcsdsFormatException>(Record.Exception(() => ManeuverNotification.Parse("A")));
    }

    // Nobody checked the text of a caller: what it costs grows with its size, and what it says of it is bounded
    [Fact]
    public void AHostileText_CostsWhatItsSizeDoes()
    {
        var watch = Stopwatch.StartNew();
        Assert.InRange(Assert.Throws<ManeuverNotificationException>(() => ManeuverNotification.Parse("CCSDS_OPM_VERS = 2.0\n" + new string('A', 20_000_000))).Message.Length, 1, 2200);
        Assert.Throws<ManeuverNotificationException>(() => ManeuverNotification.Parse("CCSDS_OPM_VERS = 2.0" + string.Concat(Enumerable.Repeat("\nMAN_EPOCH_IGNITION = 2026-03-01T13:00:00", 200_000))));
        Assert.Throws<ManeuverNotificationException>(() => ManeuverNotification.Parse("CCSDS_OPM_VERS = 2.0" + string.Concat(Enumerable.Range(0, 200_000).Select(i => $"\nUSER_DEFINED_A{i} = 1"))));
        Assert.False(ManeuverNotification.IsNotification(new string(' ', 5_000_000) + new string('\n', 5_000_000)));
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 60);
    }
}
