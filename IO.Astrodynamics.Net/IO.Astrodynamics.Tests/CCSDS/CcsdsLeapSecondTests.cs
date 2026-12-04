// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS;

/// <summary>
/// A CCSDS date inside a leap second (#616, decided by S. Guillet, 2026-12-04): 2016-12-31T23:59:60.5 UTC, which CSPICE's
/// <c>str2et</c> reads as 2017-01-01T00:00:36.5 TAI (ET 536500868.683930 s, <c>tools/leap_second_reference</c>). The
/// readers read it (it threw the parse exception, the whole message lost), the <see cref="TimeSystem.Time"/> accessors
/// and the conversions give that instant in TAI, the <see cref="DateTime"/> properties the second before, 23:59:59.5,
/// and the writers write it <c>23:59:60.5000000</c>, read back to the tick.
/// </summary>
public class CcsdsLeapSecondTests
{
    private const string LeapText = "2016-12-31T23:59:60.500";
    private const string LeapWritten = "2016-12-31T23:59:60.5000000";

    // The instant of the reference (LeapSecondReference: 2016-12-31T23:59:60.5)
    private static readonly TimeSystem.Time Instant = new(new DateTime(2017, 1, 1, 0, 0, 36, 500), TimeScale.TAI);

    // Its reading: the UTC label of the instant, the second before
    private static readonly DateTime Reading = new(2016, 12, 31, 23, 59, 59, 500, DateTimeKind.Utc);

    private static readonly CcsdsReadOptions NoChecks = new() { ValidateSchema = false, ValidateContent = false };
    private static readonly CcsdsReadOptions SchemaOnly = new() { ValidateContent = false };

    // The ET of the library's instant (its one-term TDB - TT) and str2et's differ by up to 1.24 µs (#455), 6.3e-4 m of the
    // rotation at 7000 km at most; measured 9.1e-5 m at this instant (Linux x64, the one platform of the Validation category; the model
    // difference, not integration noise), twice that
    private const double PositionToleranceMeters = 2e-4;

    private static readonly string CcsdsTests = Path.Combine("..", "..", "..", "CCSDS");

    public CcsdsLeapSecondTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static void AssertInstant(TimeSystem.Time? time)
    {
        Assert.NotNull(time);
        Assert.True(time.Value.EqualsExact(Instant), time.Value.ToString());
    }

    private static string Replace(string xml, string keyword, string value) =>
        Regex.Replace(xml, $"(<(?:ndm:)?{keyword}>)[^<]*(<)", m => m.Groups[1].Value + value + m.Groups[2].Value);

    #region CDM

    private static readonly DateTime Tca = new(2016, 12, 31, 23, 0, 0, DateTimeKind.Utc);

    private static Cdm Message()
    {
        CdmSegment Segment(CdmObjectRole role, string designator, Vector3 position, Vector3 velocity) => new()
        {
            Metadata = new CdmParticipantMetadata
            {
                Object = role, ObjectDesignator = designator, CatalogName = "SATCAT", ObjectName = "OBJECT " + designator,
                InternationalDesignator = "2000-00" + designator + "A", ReferenceFrame = CdmReferenceFrame.Eme2000,
                CovarianceMethod = CdmCovarianceMethod.Calculated, Maneuverable = CdmManeuverable.No
            },
            Data = new CdmData
            {
                StateVector = new CdmStateVector { PositionMeters = position, VelocityMetersPerSecond = velocity },
                CovarianceMatrix = CdmCovarianceMatrix.FromRtnCovariance(Matrix.Diagonal(100.0, 100.0, 100.0, 0.01, 0.01, 0.01)),
                OdParameters = new CdmOdParameters { TimeLastObservationStartUtc = Tca.AddDays(-2.0), TimeLastObservationEndUtc = Tca.AddDays(-1.0) }
            }
        };

        return new Cdm(new CdmHeader { CreationDateUtc = Tca.AddHours(-6.0), Originator = "TEST", MessageId = "LEAP" },
            new CdmRelativeMetadataData
            {
                TcaUtc = Tca, MissDistanceMeters = 10.0,
                StartScreenPeriodUtc = Tca.AddDays(-1.0), StopScreenPeriodUtc = Tca.AddDays(1.0),
                ScreenEntryTimeUtc = Tca.AddSeconds(-30.0), ScreenExitTimeUtc = Tca.AddSeconds(30.0)
            },
            new List<CdmSegment>
            {
                Segment(CdmObjectRole.Object1, "1", new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0)),
                Segment(CdmObjectRole.Object2, "2", new Vector3(7.0e6, 10.0, 0.0), new Vector3(0.0, -7500.0, 0.0))
            });
    }

    // Each date of a CDM: its keyword, its Time accessor and its DateTime accessor
    public static IEnumerable<object[]> CdmDates() => CdmAccessors.Keys.Select(k => new object[] { k });

    private static readonly Dictionary<string, (Func<Cdm, TimeSystem.Time?> Time, Func<Cdm, DateTime?> Reading)> CdmAccessors = new()
    {
        ["CREATION_DATE"] = (c => c.Header.CreationDate, c => c.Header.CreationDateUtc),
        ["TCA"] = (c => c.RelativeMetadataData.Tca, c => c.RelativeMetadataData.TcaUtc),
        ["START_SCREEN_PERIOD"] = (c => c.RelativeMetadataData.StartScreenPeriod, c => c.RelativeMetadataData.StartScreenPeriodUtc),
        ["STOP_SCREEN_PERIOD"] = (c => c.RelativeMetadataData.StopScreenPeriod, c => c.RelativeMetadataData.StopScreenPeriodUtc),
        ["SCREEN_ENTRY_TIME"] = (c => c.RelativeMetadataData.ScreenEntryTime, c => c.RelativeMetadataData.ScreenEntryTimeUtc),
        ["SCREEN_EXIT_TIME"] = (c => c.RelativeMetadataData.ScreenExitTime, c => c.RelativeMetadataData.ScreenExitTimeUtc),
        ["TIME_LASTOB_START"] = (c => c.Segments[0].Data!.OdParameters!.TimeLastObservationStart, c => c.Segments[0].Data!.OdParameters!.TimeLastObservationStartUtc),
        ["TIME_LASTOB_END"] = (c => c.Segments[0].Data!.OdParameters!.TimeLastObservationEnd, c => c.Segments[0].Data!.OdParameters!.TimeLastObservationEndUtc)
    };

    [Theory]
    [MemberData(nameof(CdmDates))]
    public void ACdmDate_InALeapSecond_IsReadAsItsInstant_AndWrittenBack(string keyword)
    {
        // The TIME_LASTOB of the first segment only
        string xml = Message().ToXml(new CcsdsWriteOptions { ValidateContent = false });
        string leap = keyword == "TIME_LASTOB_START" || keyword == "TIME_LASTOB_END"
            ? new Regex($"(<ndm:{keyword}>)[^<]*(<)").Replace(xml, m => m.Groups[1].Value + LeapText + "Z" + m.Groups[2].Value, 1)
            : Replace(xml, keyword, LeapText + "Z");

        foreach (var options in new[] { NoChecks, SchemaOnly })
        {
            var cdm = Cdm.Parse(leap, options);
            AssertInstant(CdmAccessors[keyword].Time(cdm));
            Assert.Equal(Reading, CdmAccessors[keyword].Reading(cdm));

            // Written 23:59:60.5000000Z, read back to the tick
            string written = cdm.ToXml(new CcsdsWriteOptions { ValidateContent = false });
            Assert.Contains($"<ndm:{keyword}>{LeapWritten}Z</ndm:{keyword}>", written);
            AssertInstant(CdmAccessors[keyword].Time(Cdm.Parse(written, NoChecks)));
        }
    }

    [Fact]
    public void ACdmRecord_SetThroughItsDateTime_HoldsNoInstant()
    {
        var read = Cdm.Parse(Replace(Message().ToXml(new CcsdsWriteOptions { ValidateContent = false }), "TCA", LeapText + "Z"), NoChecks).RelativeMetadataData;

        // Another member set: the instant kept
        AssertInstant((read with { MissDistanceMeters = 20.0 }).Tca);
        // Its DateTime set again: the reading alone, the second before (documented)
        var reset = read with { TcaUtc = read.TcaUtc };
        Assert.True(reset.Tca.EqualsExact(new TimeSystem.Time(Reading, TimeScale.UTC)));
        Assert.Equal(TimeSpan.FromSeconds(1.0), Instant - reset.Tca);
    }

    [Fact]
    public void ACdmAtALeapSecondTca_GivesItsStatesAtTheInstant_AndItsEncounterWritesItBack()
    {
        var cdm = Cdm.Parse(Replace(Message().ToXml(new CcsdsWriteOptions { ValidateContent = false }), "TCA", LeapText + "Z"), NoChecks);

        // The epoch of the states is the instant; its ET is str2et's of 2016-12-31T23:59:60.5 (the reference script)
        var state = cdm.ToStateVector(CdmObjectRole.Object1);
        Assert.Equal(Instant, state.Epoch);
        Assert.Equal(536500868.683930, state.Epoch.ToTdb().TimeSpanFromJ2000().TotalSeconds, 6);

        // The encounter at that TCA, exported: TCA 23:59:60.5 (ToCdm wrote 23:59:59.5 before #616, 1 s early)
        var exported = cdm.ToEncounter(10.0).ToCdm(new CdmExportOptions { CreationDateUtc = Tca });
        AssertInstant(exported.RelativeMetadataData.Tca);
        Assert.Contains($"<ndm:TCA>{LeapWritten}Z</ndm:TCA>", exported.ToXml(new CcsdsWriteOptions { ValidateContent = false }));
    }

    // CspiceDirect reads CSPICE's own symbols, which the Windows DLL does not export: the Validation category, Linux only
    [Fact]
    [Trait("Category", "Validation")]
    public void AnItrfCdmAtALeapSecondTca_IsRotatedAtTheInstant()
    {
        var xml = Replace(Message().ToXml(new CcsdsWriteOptions { ValidateContent = false }), "TCA", LeapText + "Z");
        var cdm = Cdm.Parse(Replace(xml, "REF_FRAME", "ITRF"), NoChecks);

        // The state in ITRF93 at the instant, rotated to ICRF; the reference is SPICE's sxform_c at str2et's ET of
        // 2016-12-31T23:59:60.5 (536500868.683930 s). A label 1 s early would rotate it 510 m off (7.29e-5 rad/s x 7000 km)
        var icrf = cdm.ToStateVector(CdmObjectRole.Object1).ToFrame(Frames.Frame.ICRF);
        var m = Body.CspiceDirect.Sxform("ITRF93", "J2000", 536500868.683930);
        double[] itrf = [7.0e6, 0.0, 0.0, 0.0, 7500.0, 0.0];
        var expected = new double[3];
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                expected[i] += m[6 * i + j] * itrf[j];
            }
        }

        Assert.True((icrf.Position - new Vector3(expected[0], expected[1], expected[2])).Magnitude() < PositionToleranceMeters,
            (icrf.Position - new Vector3(expected[0], expected[1], expected[2])).Magnitude().ToString("R"));
    }

    [Theory]
    [InlineData("2015-12-31T23:59:60.500")]
    [InlineData("2016-12-31T12:30:60.500")]
    public void ACdmDate_AtASecondSixtyOfNoLeapSecond_IsRefused(string text)
    {
        var exception = Assert.Throws<CdmParseException>(() => Cdm.Parse(Replace(Message().ToXml(new CcsdsWriteOptions { ValidateContent = false }), "TCA", text), NoChecks));
        Assert.Contains("leap second", exception.Message);
    }

    #endregion

    #region OPM

    private static string OpmXml(string timeSystem = "UTC")
    {
        var xml = File.ReadAllText(Path.Combine(CcsdsTests, "OPM", "satellite_complete.xml"));
        return Replace(xml, "TIME_SYSTEM", timeSystem);
    }

    private static string WithReferenceFrameEpoch(string xml, string value) =>
        Regex.Replace(xml, "(<REF_FRAME>[^<]*</REF_FRAME>)", m => m.Groups[1].Value + $"<REF_FRAME_EPOCH>{value}</REF_FRAME_EPOCH>");

    [Fact]
    public void AnOpmDate_InALeapSecond_IsReadAsItsInstant_AndWrittenBack()
    {
        string xml = WithReferenceFrameEpoch(OpmXml(), LeapText);
        foreach (var keyword in new[] { "CREATION_DATE", "EPOCH" })
        {
            xml = Replace(xml, keyword, LeapText);
        }

        xml = new Regex("(<MAN_EPOCH_IGNITION>)[^<]*(<)").Replace(xml, m => m.Groups[1].Value + LeapText + m.Groups[2].Value, 1);

        var opm = Opm.Parse(xml, NoChecks);
        AssertInstant(opm.GetEpoch());
        Assert.Equal(Reading, opm.Epoch);
        Assert.Equal(Reading, opm.Header.CreationDate);
        Assert.Equal(Reading, opm.Metadata.ReferenceFrameEpoch);
        Assert.Equal(Reading, opm.Data.Maneuvers[0].ManEpochIgnition);
        Assert.Equal(Instant, opm.ToStateVector().Epoch);

        string written = opm.ToXml(new CcsdsWriteOptions { ValidateContent = false });
        foreach (var keyword in new[] { "CREATION_DATE", "REF_FRAME_EPOCH", "EPOCH", "MAN_EPOCH_IGNITION" })
        {
            Assert.Contains($"<{keyword}>{LeapWritten}</{keyword}>", written);
        }

        // The writer's output passes the schema check and reads back to the tick
        var again = Opm.Parse(written, SchemaOnly);
        AssertInstant(again.GetEpoch());
        Assert.Equal(Reading, again.Data.Maneuvers[0].ManEpochIgnition);
    }

    [Theory]
    [InlineData("EPOCH")]
    [InlineData("MAN_EPOCH_IGNITION")]
    [InlineData("REF_FRAME_EPOCH")]
    public void AnOpmDateInTheTimeSystem_ASecondSixtyOutsideUtc_IsRefused(string keyword)
    {
        string xml = OpmXml("TAI");
        xml = keyword == "REF_FRAME_EPOCH"
            ? WithReferenceFrameEpoch(xml, LeapText)
            : new Regex($"(<{keyword}>)[^<]*(<)").Replace(xml, m => m.Groups[1].Value + LeapText + m.Groups[2].Value, 1);

        var exception = Assert.Throws<OpmParseException>(() => Opm.Parse(xml, NoChecks));
        Assert.Contains(keyword, exception.Message);
        Assert.Contains("TIME_SYSTEM = UTC", exception.Message);
    }

    [Fact]
    public void AnOpm_OfAStateAtALeapSecond_WritesItsEpoch_AndRefusesAnotherTimeSystem()
    {
        var state = new StateVector(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), TestHelpers.EarthAtJ2000,
            Instant, Frames.Frame.ICRF);

        var opm = Opm.CreateFromStateVector("SAT", "2000-001A", state);
        Assert.Contains($"<EPOCH>{LeapWritten}</EPOCH>", opm.ToXml(new CcsdsWriteOptions { ValidateContent = false }));
        AssertInstant(opm.GetEpoch());
        Assert.Equal(Instant, OpmStateVector.FromStateVector(state).ToStateVector(TestHelpers.EarthAtJ2000, Frames.Frame.ICRF).Epoch);

        // Its data under TIME_SYSTEM = TAI: no TAI calendar holds 23:59:60
        var tai = Opm.Parse(OpmXml("TAI"), NoChecks).Metadata;
        Assert.Throws<ArgumentException>("data", () => new Opm(opm.Header, tai, opm.Data));
    }

    #endregion

    #region OMM and TLE

    private static string OmmXml(string epoch, string timeSystem = "UTC")
    {
        var xml = File.ReadAllText(Path.Combine(CcsdsTests, "iss.omm"));
        return Replace(Replace(xml, "EPOCH", epoch), "TIME_SYSTEM", timeSystem);
    }

    [Fact]
    public void AnOmmEpoch_InALeapSecond_IsReadAsItsInstant_AndWrittenBack()
    {
        foreach (var options in new[] { NoChecks, SchemaOnly })
        {
            var omm = Omm.Parse(OmmXml(LeapText), options);
            AssertInstant(omm.GetEpoch());
            Assert.Equal(Reading, omm.Epoch);
            Assert.Equal(Instant, omm.ToMeanElements().Epoch);

            string written = omm.ToXml(new CcsdsWriteOptions { ValidateContent = false });
            Assert.Contains($"<EPOCH>{LeapWritten}</EPOCH>", written);
            AssertInstant(Omm.Parse(written, NoChecks).GetEpoch());
        }

        Assert.Throws<OmmParseException>(() => Omm.Parse(OmmXml(LeapText, "TAI"), NoChecks));
    }

    [Fact]
    public void TheOtherOmmDates_InALeapSecond_AreWrittenBack_AndRefusedOutsideUtc()
    {
        string xml = Regex.Replace(Replace(OmmXml("2026-01-13T05:00:55.752768"), "CREATION_DATE", LeapText),
            "(<REF_FRAME>[^<]*</REF_FRAME>)", m => m.Groups[1].Value + $"<REF_FRAME_EPOCH>{LeapText}</REF_FRAME_EPOCH>");

        var omm = Omm.Parse(xml, NoChecks);
        Assert.Equal(Reading, omm.Header.CreationDate);
        Assert.Equal(Reading, omm.Metadata.ReferenceFrameEpoch);
        string written = omm.ToXml(new CcsdsWriteOptions { ValidateContent = false });
        Assert.Contains($"<CREATION_DATE>{LeapWritten}</CREATION_DATE>", written);
        Assert.Contains($"<REF_FRAME_EPOCH>{LeapWritten}</REF_FRAME_EPOCH>", written);

        // REF_FRAME_EPOCH is in TIME_SYSTEM, CREATION_DATE in UTC whatever it
        var exception = Assert.Throws<OmmParseException>(() => Omm.Parse(Replace(xml, "TIME_SYSTEM", "TAI"), NoChecks));
        Assert.Contains("REF_FRAME_EPOCH", exception.Message);
        var leapEpoch = Omm.Parse(OmmXml(LeapText), NoChecks);
        var tai = Omm.Parse(OmmXml("2026-01-13T05:00:55.752768", "TAI"), NoChecks);
        Assert.Throws<ArgumentException>("data", () => new Omm(leapEpoch.Header, tai.Metadata, leapEpoch.Data));
    }

    [Fact]
    public void AManeuverIgnitedInALeapSecond_IsWrittenAt23_59_60()
    {
        var engine = new IO.Astrodynamics.Body.Spacecraft.Engine("engine", 350.0, 50.0, new IO.Astrodynamics.Body.Spacecraft.FuelTank("tank", 4000.0, 3000.0, "model", "sn"), "model", "sn");
        var maneuver = new IO.Astrodynamics.Maneuver.ApogeeHeightManeuver(7000000.0, engine, TimeSystem.Time.J2000Tdb, TimeSpan.Zero, TestHelpers.EarthAtJ2000);
        maneuver.ThrustWindow = new Window(Instant, TimeSpan.FromSeconds(10.0));

        // Written the second before, 1 s early, before #616
        var parameters = maneuver.ToOpmManeuverParameters("ICRF");
        Assert.Equal(Reading, parameters.ManEpochIgnition);
        var state = new StateVector(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), TestHelpers.EarthAtJ2000,
            Instant, Frames.Frame.ICRF);
        var opm = new Opm(new CcsdsHeader(Tca, "TEST"), Opm.CreateFromStateVector("SAT", "2000-001A", state).Metadata,
            new OpmData(OpmStateVector.FromStateVector(state), maneuvers: [parameters]));
        Assert.Contains($"<MAN_EPOCH_IGNITION>{LeapWritten}</MAN_EPOCH_IGNITION>", opm.ToXml(new CcsdsWriteOptions { ValidateContent = false }));
    }

    [Theory]
    // EPOCH 23:59:60.5 UTC, and the same instant under TIME_SYSTEM = TAI
    [InlineData("2016-12-31T23:59:60.500", "UTC")]
    [InlineData("2017-01-01T00:00:36.500", "TAI")]
    public void AnOmmEpochInALeapSecond_GivesNoTle(string epoch, string timeSystem)
    {
        var omm = Omm.Parse(OmmXml(epoch, timeSystem), NoChecks);

        // A TLE epoch holds no leap second: before #616 the TLE was written 1 s early
        var exception = Assert.Throws<InvalidOperationException>(() => omm.ToTle());
        Assert.Contains("EPOCH", exception.Message);
    }

    [Fact]
    public void MeanElementsOfAnEpochInALeapSecond_GiveNoTle()
    {
        foreach (var epoch in new[] { Instant, Instant.ToTdb() })
        {
            var elements = new KeplerianElements(6_796_882.0, 0.0000493, 0.9, 6.1, 5.6, 0.7, TestHelpers.EarthAtJ2000, epoch,
                Frames.Frame.TEME, elementsType: OrbitalElementsType.Mean);
            Assert.Throws<ArgumentException>("meanElements", () => Tle.Create(elements, "SAT", 25544, "98067A", 100));
        }

        // The fit of an osculating state refuses it before fitting
        var state = new StateVector(new Vector3(6.8e6, 0.0, 0.0), new Vector3(0.0, 7650.0, 0.0), TestHelpers.EarthAtJ2000, Instant,
            Frames.Frame.ICRF);
        Assert.Throws<InvalidOperationException>(() => state.ToTle("SAT", 25544, "98067A"));
    }

    #endregion
}
