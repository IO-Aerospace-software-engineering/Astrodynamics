// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS.OEM;

/// <summary>
/// The two forms of the OEM (CCSDS 502.0-B-3, section 5): the examples of the standard are read, a message says the same as a text
/// and in XML, and what the standard does not allow is refused with its line.
/// </summary>
public class OemKvnTests
{
    public OemKvnTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    // Every keyword and every part of the message, its values invented: two blocks which share the date of a maneuver
    // (the line ends of a checkout on Windows are those of the file)
    internal static readonly string Text = """
        CCSDS_OEM_VERS = 3.0
        COMMENT A comment of the header
        CLASSIFICATION = MADE UP
        CREATION_DATE = 2026-02-28T09:15:00
        ORIGINATOR = SUITE
        MESSAGE_ID = SUITE_001
        META_START
        COMMENT A comment of the metadata
        OBJECT_NAME = SYNTHETIC 1
        OBJECT_ID = 2026-001A
        CENTER_NAME = EARTH
        REF_FRAME = TOD
        REF_FRAME_EPOCH = 2026-01-01T00:00:00
        TIME_SYSTEM = UTC
        START_TIME = 2026-03-01T12:00:00
        USEABLE_START_TIME = 2026-03-01T12:01:00
        USEABLE_STOP_TIME = 2026-060T12:02:00.5
        STOP_TIME = 2026-03-01T12:03:00
        INTERPOLATION = HERMITE
        INTERPOLATION_DEGREE = 3
        META_STOP
        COMMENT A comment of the data
        2026-03-01T12:00:00 7000.5 -0.25 1.0E-3 0.0 7.5 0.125 0.001 0.002 -0.003
        2026-03-01T12:01:00 6990 450 7.5 -0.5 7.4 0.125
        2026-060T12:02:00.5 6960.0 900.0 15.0 -1.0 7.3 0.125
        2026-03-01T12:03:00	6910.0   1340.0 22.5	-1.5 7.2 0.125
        COVARIANCE_START
        COMMENT A comment of the covariances
        EPOCH = 2026-03-01T12:01:00
        COV_REF_FRAME = RTN
        1.25
        2.25 3.25
        4.25 5.25 6.25
        7.25 8.25 9.25 10.25
        11.25 12.25 13.25 14.25 15.25
        16.25 17.25 18.25 19.25 20.25 21.25
        EPOCH = 2026-03-01T12:02:00
        1.5
        2.5 3.5
        4.5 5.5 6.5
        7.5 8.5 9.5 10.5
        11.5 12.5 13.5 14.5 15.5
        16.5 17.5 18.5 19.5 20.5 21.5E+00
        COVARIANCE_STOP
        META_START
        OBJECT_NAME = SYNTHETIC 1
        OBJECT_ID = 2026-001A
        CENTER_NAME = EARTH
        REF_FRAME = EME2000
        TIME_SYSTEM = UTC
        START_TIME = 2026-03-01T12:02:00.5
        STOP_TIME = 2026-03-01T12:04:00
        META_STOP
        2026-03-01T12:02:00.5 6960.0 900.0 15.0 -1.0 7.31 0.125
        2026-03-01T12:04:00.0 6850.0 1770.0 30.0 -2.0 7.11 0.125
        """.ReplaceLineEndings("\n") + "\n";

    // The number of the line of a text
    private static int LineOf(string line) => Array.IndexOf(Text.Split('\n'), line) + 1;

    [Fact]
    public void Parse_GivesTheValuesOfTheText()
    {
        var oem = Oem.Parse(Text);
        Assert.Equal("SYNTHETIC 1", oem.ObjectName);
        Assert.Equal("2026-001A", oem.ObjectId);
        Assert.Equal(["A comment of the header"], oem.Header.Comments);
        Assert.Equal(("MADE UP", "SUITE", "SUITE_001"), (oem.Header.Classification, oem.Header.Originator, oem.Header.MessageId));
        Assert.Equal(2, oem.Segments.Count);

        var (block, metadata) = (oem.Segments[0], oem.Segments[0].Metadata);
        Assert.Equal(["A comment of the metadata"], metadata.Comments);
        Assert.Equal(["A comment of the data"], block.Comments);
        Assert.Equal(("EARTH", "TOD", "UTC", "HERMITE", 3), (metadata.CenterName, metadata.ReferenceFrame, metadata.TimeSystem, metadata.Interpolation, metadata.InterpolationDegree));
        Assert.Equal((OemInterpolation.Hermite, CcsdsTimeSystem.UTC), (metadata.InterpolationEnum, metadata.TimeSystemEnum));
        Assert.Equal(new DateTime(2026, 1, 1), metadata.ReferenceFrameEpoch);
        Assert.Equal(new DateTime(2026, 3, 1, 12, 0, 0), metadata.StartTime);
        Assert.Equal(new DateTime(2026, 3, 1, 12, 1, 0), metadata.UseableStartTime);
        Assert.Equal(new DateTime(2026, 3, 1, 12, 2, 0, 500), metadata.UseableStopTime);
        Assert.Equal(new DateTime(2026, 3, 1, 12, 3, 0), metadata.StopTime);

        Assert.Equal(4, block.States.Count);
        var state = block.States[0];
        Assert.Equal((7000.5, -0.25, 1e-3, 0.0, 7.5, 0.125), (state.X, state.Y, state.Z, state.XDot, state.YDot, state.ZDot));
        Assert.Equal(new Vector3(0.001, 0.002, -0.003), state.Acceleration);
        Assert.Null(block.States[1].Acceleration);
        Assert.Equal(new DateTime(2026, 3, 1, 12, 2, 0, 500), block.States[2].Epoch);

        Assert.Equal(2, block.Covariances.Count);
        Assert.Equal(("RTN", null), (block.Covariances[0].Matrix.ReferenceFrame, block.Covariances[1].Matrix.ReferenceFrame));
        Assert.Equal(new DateTime(2026, 3, 1, 12, 1, 0), block.Covariances[0].Epoch);
        Assert.Equal(Enumerable.Range(1, 21).Select(i => i + 0.25), block.Covariances[0].Matrix.ToLowerTriangularArray());
        Assert.Equal(Enumerable.Range(1, 21).Select(i => i + 0.5), block.Covariances[1].Matrix.ToLowerTriangularArray());
        Assert.Equal(["A comment of the covariances"], block.Covariances[0].Matrix.Comments);

        Assert.Empty(oem.Segments[1].Covariances);
        Assert.Null(oem.Segments[1].Metadata.Interpolation);
        Assert.Null(oem.Segments[1].Metadata.InterpolationDegree);
    }

    [Fact]
    public void BothFormsSayTheSame()
    {
        var oem = Oem.Parse(Text);
        Assert.Equal(oem.ToXml(), Oem.Parse(oem.ToXml()).ToXml());
        Assert.Equal(oem.ToXml(), Oem.Parse(oem.ToKvn()).ToXml());
        Assert.Equal(oem.ToKvn(), Oem.Parse(oem.ToXml()).ToKvn());
        Assert.Equal(oem.ToXml(), Oem.Parse(oem.ToXml(new CcsdsWriteOptions { WrapInNdmContainer = false, Indent = false })).ToXml());

        // The words of the text, line by line, the numbers and the dates by their value
        Assert.Equal(Text.Split('\n').Where(l => l.Length > 0).Select(Words), oem.ToKvn().Split('\n').Where(l => l.Length > 0).Select(Words));

        static string Words(string line) => string.Join(' ', line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(word =>
            double.TryParse(word, System.Globalization.CultureInfo.InvariantCulture, out double number) ? $"{number:R}"
            : word is "2026-060T12:02:00.5" ? "2026-03-01T12:02:00.5000000"
            : DateTime.TryParse(word, System.Globalization.CultureInfo.InvariantCulture, out var date) ? $"{date:yyyy-MM-ddTHH:mm:ss.fffffff}" : word));
    }

    // CCSDS 502.0-B-3, figures G-11 to G-13, without the lines it omits
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TheExamplesOfTheStandard_AreRead(bool accelerations, bool covariances)
    {
        const string metadata = """
            META_START
            OBJECT_NAME         = MARS GLOBAL SURVEYOR
            OBJECT_ID           = 1996-062A
            CENTER_NAME         = MARS BARYCENTER
            REF_FRAME           = EME2000
            TIME_SYSTEM         = UTC
            START_TIME          = 2019-12-18T12:00:00.331
            USEABLE_START_TIME = 2019-12-18T12:10:00.331
            USEABLE_STOP_TIME   = 2019-12-28T21:23:00.331
            STOP_TIME           = 2019-12-28T21:28:00.331
            INTERPOLATION       = HERMITE
            INTERPOLATION_DEGREE = 7
            META_STOP
            COMMENT This file was produced by M.R. Pigs, OSAR NAV/JPL, 2019NOV 04. It is
            COMMENT to be used for DSN scheduling purposes only.
            """;
        var text = "CCSDS_OEM_VERS = 3.0\n" + (accelerations ? "COMMENT   OEM WITH OPTIONAL ACCELERATIONS\n" : "") + "CREATION_DATE = 2019-11-04T17:22:31\nORIGINATOR = NASA/JPL\n" +
                   metadata + "\n" + (accelerations
                       ? """
                         2019-12-18T12:00:00.331   2789.6 -280.0 -1746.8   4.73 -2.50 -1.04    0.008 0.001 -0.159
                         2019-12-18T12:01:00.331   2783.4 -308.1 -1877.1   5.19 -2.42 -2.00    0.008 0.001 0.001
                         2019-12-18T12:02:00.331   2776.0 -336.9 -2008.7   5.64 -2.34 -1.95    0.008 0.001 0.159
                         2019-12-28T21:28:00.331 -3881.0   564.0 -682.8 -3.29 -3.67   1.64    -0.003 0.000   0.000

                         """
                       : """
                         2019-12-18T12:00:00.331   2789.619 -280.045 -1746.755    4.73372 -2.49586 -1.04195
                         2019-12-18T12:01:00.331   2783.419 -308.143 -1877.071    5.18604 -2.42124 -1.99608
                         2019-12-18T12:02:00.331   2776.033 -336.859 -2008.682    5.63678 -2.33951 -1.94687
                         2019-12-28T21:28:00.331 -3881.024 563.959 -682.773     -3.28827 -3.66735 1.63861

                         """) + (covariances
                       ? """
                         COVARIANCE_START
                         EPOCH = 2019-12-18T12:01:00.331
                         COV_REF_FRAME = EME2000
                          3.3313494e-04
                          4.6189273e-04 6.7824216e-04
                         -3.0700078e-04 -4.2212341e-04 3.2319319e-04
                         -3.3493650e-07 -4.6860842e-07 2.4849495e-07       4.2960228e-10
                         -2.2118325e-07 -2.8641868e-07 1.7980986e-07       2.6088992e-10   1.7675147e-10
                         -3.0413460e-07 -4.9894969e-07 3.5403109e-07       1.8692631e-10   1.0088625e-10   6.2244443e-10
                         EPOCH = 2019-12-29T21:00:00
                         COV_REF_FRAME = EME2000
                          3.4424505e-04
                          4.5078162e-04 6.8935327e-04
                         -3.0600067e-04 -4.1101230e-04   3.3420420e-04
                         -3.2382549e-07 -4.5750731e-07   2.3738384e-07     4.3071339e-10
                         -2.1007214e-07 -2.7530757e-07   1.6870875e-07     2.5077881e-10   1.8786258e-10
                         -3.0302350e-07 -4.8783858e-07   3.4302008e-07     1.7581520e-10   1.0077514e-10   6.2244443e-10
                         COVARIANCE_STOP

                         """
                       : "");
        var oem = Oem.Parse(text);
        var block = Assert.Single(oem.Segments);
        Assert.Equal("MARS BARYCENTER", block.Metadata.CenterName);
        Assert.Equal(["This file was produced by M.R. Pigs, OSAR NAV/JPL, 2019NOV 04. It is", "to be used for DSN scheduling purposes only."], block.Comments);
        Assert.Equal(accelerations ? 2783.4 : 2783.419, block.States[1].X);
        Assert.Equal(accelerations ? new Vector3(-0.003, 0.0, 0.0) : null, block.States[3].Acceleration);
        Assert.Equal(covariances ? 2 : 0, block.Covariances.Count);
        Assert.Equal(oem.ToXml(), Oem.Parse(oem.ToKvn()).ToXml());

        // In SI units, in the ICRF, 23 mas from the EME2000, about the barycentre of Mars, with the covariance of its date
        var states = block.ToStateVectors();
        Assert.Equal(4, states.Count);
        Assert.Equal(Barycenters.MarsBarycenter.NaifId, states[1].Observer.NaifId);
        Assert.Equal(accelerations ? 2783.4e3 : 2783.419e3, states[1].Position.X, 1.0);
        Assert.Equal(covariances, states[1].Covariance != null);
        Assert.Equal(covariances ? 333.13494 : 0.0, states[1].Covariance?[0, 0] ?? 0.0, 1e-3);
        Assert.Null(states[0].Covariance);
    }

    [Theory]
    [InlineData("OBJECT_ID = 2026-001A", "OBJECT_IDS = 2026-001A", "OBJECT_IDS is not a keyword")]
    [InlineData("OBJECT_ID = 2026-001A", "OBJECT_ID 2026-001A", "not of the form 'keyword = value'")]
    [InlineData("TIME_SYSTEM = UTC", "OBJECT_ID = 2026-001A", "OBJECT_ID is given twice or out of its order")]
    [InlineData("OBJECT_ID = 2026-001A", "ORIGINATOR = A", "ORIGINATOR is not a keyword")]
    [InlineData("OBJECT_ID = 2026-001A", "META_START", "not of the form 'keyword = value'")]
    [InlineData("OBJECT_ID = 2026-001A", "2026-03-01T12:01:00 6990 450 7.5 -0.5 7.4 0.125", "not of the form 'keyword = value'")]
    [InlineData("2026-03-01T12:01:00 6990 450 7.5 -0.5 7.4 0.125", "2026-03-01T12:01:00 6990 450 7.5 -0.5 7.4", "a date and 6 or 9 numbers")]
    [InlineData("2026-03-01T12:01:00 6990 450 7.5 -0.5 7.4 0.125", "2026-03-01T12:01:00 6990 450 7.5 -0.5 7.4 0.125 1.0", "a date and 6 or 9 numbers")]
    [InlineData("2026-03-01T12:01:00 6990 450 7.5 -0.5 7.4 0.125", "OBJECT_ID = 2026-001A", "a date and 6 or 9 numbers")]
    [InlineData("COV_REF_FRAME = RTN", "COV_REF = RTN", "COV_REF is not a keyword of a covariance")]
    [InlineData("COV_REF_FRAME = RTN", "COV_REF_FRAME = RTN\nCOV_REF_FRAME = RTN", "COV_REF_FRAME is not a keyword of a covariance, or is given twice", 1)]
    [InlineData("2.25 3.25", "COV_REF_FRAME = RTN", "COV_REF_FRAME is not a keyword of a covariance, or is given twice")]
    [InlineData("2.25 3.25", "2.25", "the row 2 of a covariance holds 2 numbers")]
    [InlineData("1.25", "1.25 2.25", "the row 1 of a covariance holds 1 number:")]
    [InlineData("16.25 17.25 18.25 19.25 20.25 21.25", "", "the covariance before this line has 5 of its 6 rows", 1)]
    [InlineData("16.5 17.5 18.5 19.5 20.5 21.5E+00", "", "the covariance before this line has 5 of its 6 rows", 1)]
    [InlineData("16.25 17.25 18.25 19.25 20.25 21.25", "16.25 17.25 18.25 19.25 20.25 21.25\n1.0 2.0 3.0 4.0 5.0 6.0 7.0", "a covariance begins with EPOCH and has 6 rows", 1)]
    [InlineData("COVARIANCE_START", "COVARIANCE_START\n1.0", "a covariance begins with EPOCH and has 6 rows", 1)]
    [InlineData("COVARIANCE_STOP", "COVARIANCE_STOP\n2026-03-01T12:03:00 6910.0 1340.0 22.5 -1.5 7.2 0.125", "is after COVARIANCE_STOP", 1)]
    [InlineData("COVARIANCE_STOP", "COVARIANCE_STOP\nCOVARIANCE_START", "is after COVARIANCE_STOP", 1)]
    [InlineData("MESSAGE_ID = SUITE_001", "MESSAGE_ID = SUITE_001\nMETA_STOP", "not of the form 'keyword = value'", 1)]
    [InlineData("INTERPOLATION = HERMITE", "INTERPOLATION = HERMITE\u0007", "U+0007")]
    public void ALineTheStandardDoesNotAllow_IsRefusedWithItsNumber(string line, string by, string expected, int after = 0)
    {
        var text = Text.Remove(Text.IndexOf(line + "\n", StringComparison.Ordinal), line.Length + 1);
        text = text.Insert(Text.IndexOf(line + "\n", StringComparison.Ordinal), by + "\n");
        foreach (var options in new[] { null, new CcsdsReadOptions { ValidateSchema = false, ValidateContent = false } })
        {
            var refusal = Assert.Throws<OemParseException>(() => Oem.Parse(text, options));
            Assert.StartsWith($"Failed to parse OEM KVN. Line {LineOf(line) + after}: ", refusal.Message);
            Assert.Contains(expected, refusal.Message);
        }

        Assert.False(Oem.TryParse(text, out _));
    }

    [Theory]
    [InlineData("CCSDS_CDM_VERS = 1.0", "the first keyword is not CCSDS_OEM_VERS")]
    [InlineData("COMMENT only", "the document holds no CCSDS_OEM_VERS")]
    [InlineData("COMMENT before\nMETA_START", "the first keyword is not CCSDS_OEM_VERS")]
    [InlineData("CCSDS_OEM_VERS = 9.0", "the versions read are 1.0, 2.0, 3.0")]
    [InlineData("CCSDS_OEM_VERSION = 3.0", "the versions read are 1.0, 2.0, 3.0")]
    public void ATextThatIsNotAnOem_IsRefused(string text, string expected) =>
        Assert.Contains(expected, Assert.Throws<OemParseException>(() => Oem.Parse(text)).Message);

    [Theory]
    [InlineData("INTERPOLATION_DEGREE = 3", "META_STOP")]
    [InlineData("COVARIANCE_START", "COVARIANCE_STOP")]
    public void ATextThatStopsInABlock_IsRefused(string last, string missing)
    {
        var text = Text[..(Text.IndexOf(last + "\n", StringComparison.Ordinal) + last.Length + 1)];
        Assert.Contains($"without {missing}", Assert.Throws<OemParseException>(() => Oem.Parse(text)).Message);
        Assert.Contains($"without {missing}", Assert.Throws<OemParseException>(() => Oem.ParseAll(text + Text)).Message);
    }

    // The checks of the schema are those of the XML form, their lines those of the text
    [Theory]
    [InlineData("CREATION_DATE = 2026-02-28T09:15:00", "CREATION_DATE = yesterday", 0)]
    [InlineData("2026-03-01T12:01:00 6990 450 7.5 -0.5 7.4 0.125", "2026-03-01T12:01:00 6990 450 7,5 -0.5 7.4 0.125", 0)]
    [InlineData("INTERPOLATION_DEGREE = 3", "INTERPOLATION_DEGREE = 0", 0)]
    [InlineData("INTERPOLATION_DEGREE = 3", "INTERPOLATION_DEGREE = 3.5", 0)]
    [InlineData("OBJECT_ID = 2026-001A", "", 1)]
    [InlineData("2.25 3.25", "2.25 A", 0)]
    public void AValueTheSchemaRefuses_IsRefusedWithItsLine(string line, string by, int after)
    {
        int at = Text.IndexOf(line + "\n", StringComparison.Ordinal);
        var refusal = Assert.Throws<OemValidationException>(() => Oem.Parse(Text.Remove(at, line.Length).Insert(at, by)));
        Assert.Contains($"(at Line {LineOf(line) + after}, ", refusal.Message);
    }

    // Without the schema the reader refuses what it cannot take, naming the keyword
    [Theory]
    [InlineData("CREATION_DATE = 2026-02-28T09:15:00", "CREATION_DATE = yesterday", "CREATION_DATE")]
    [InlineData("START_TIME = 2026-03-01T12:00:00", "START_TIME = noon", "START_TIME")]
    [InlineData("INTERPOLATION_DEGREE = 3", "INTERPOLATION_DEGREE = 0", "INTERPOLATION_DEGREE")]
    [InlineData("2026-03-01T12:01:00 6990 450 7.5 -0.5 7.4 0.125", "20260301 6990 450 7.5 -0.5 7.4 0.125", "'20260301' for field 'EPOCH'")]
    [InlineData("INTERPOLATION_DEGREE = 3", "INTERPOLATION_DEGREE = three", "INTERPOLATION_DEGREE")]
    [InlineData("OBJECT_ID = 2026-001A", "OBJECT_ID =", "OBJECT_ID")]
    [InlineData("OBJECT_ID = 2026-001A", "", "OBJECT_ID")]
    [InlineData("2026-03-01T12:01:00 6990 450 7.5 -0.5 7.4 0.125", "2026-03-01T12:01:00 6990 450 A -0.5 7.4 0.125", "'A' for field 'Z'")]
    [InlineData("2026-03-01T12:01:00 6990 450 7.5 -0.5 7.4 0.125", "2026-03-01T12:01:00 1e999 450 7.5 -0.5 7.4 0.125", "'X'")]
    [InlineData("2026-03-01T12:01:00 6990 450 7.5 -0.5 7.4 0.125", "2026-03-01T12:01:00 1e306 450 7.5 -0.5 7.4 0.125", "X")]
    [InlineData("2026-03-01T12:01:00 6990 450 7.5 -0.5 7.4 0.125", "2026-03-01T12:01:00 6990 450 7.5 -0.5 7.4 0.125 1 1e306 1", "Y_DDOT")]
    [InlineData("2.25 3.25", "2.25 NaN", "CY_Y")]
    [InlineData("TIME_SYSTEM = UTC", "TIME_SYSTEM = TAI", "2026-03-01T12:01:00", "2026-03-01T12:01:60")]
    public void AValueTheReaderCannotTake_IsRefusedWithItsKeyword(string line, string by, string expected, string? second = null)
    {
        int at = Text.IndexOf(line + "\n", StringComparison.Ordinal);
        var text = Text.Remove(at, line.Length).Insert(at, by);
        text = second == null ? text : text.Replace(expected, second);
        var refusal = Assert.Throws<OemParseException>(() => Oem.Parse(text, new CcsdsReadOptions { ValidateSchema = false, ValidateContent = false }));
        Assert.Contains(second ?? expected, refusal.Message);
    }

    // The schema lets it pass: the standard gives the line 6 or 9 numbers (CCSDS 502.0-B-3, 5.2.4.2)
    [Fact]
    public void AnAccelerationInPart_IsRefused()
    {
        var xml = Oem.Parse(Text).ToXml();
        var refusal = Assert.Throws<OemParseException>(() => Oem.Parse(Regex.Replace(xml, "<Y_DDOT.*</Y_DDOT>", "")));
        Assert.Contains("X_DDOT, Y_DDOT and Z_DDOT in part", refusal.Message);
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData("2.0")]
    public void TheVersionsBefore_AreReadAsTheThird(string version)
    {
        var oem = Oem.Parse(Text.Replace("CCSDS_OEM_VERS = 3.0", $"CCSDS_OEM_VERS = {version}"));
        Assert.Matches("^CCSDS_OEM_VERS += 3\\.0\n", oem.ToKvn());
        Assert.Equal(Oem.Parse(Text).ToXml(), oem.ToXml());
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void TheLineEndsAndTheBlanksDoNotCount(string end)
    {
        var padded = string.Join(end + end, Text.Split('\n').Select(l => $" \t{Regex.Replace(l, "^([A-Z0-9_]+) = ", "$1   =\t")}  "));
        Assert.Equal(Oem.Parse(Text).ToXml(), Oem.Parse($"\uFEFF{end}{padded}").ToXml());
    }

    // A comment among the states, where the standard has none, is one of the data: nothing of the message is lost
    [Fact]
    public void ACommentAnywhere_IsKept()
    {
        var text = "COMMENT first\n" + Text.Replace("2026-060T12:02:00.5 6960.0", "COMMENT <a & b>\n2026-060T12:02:00.5 6960.0") + "COMMENT last";
        var oem = Oem.Parse(text, new CcsdsReadOptions { ValidateSchema = false });
        Assert.Equal(["first", "A comment of the header"], oem.Header.Comments);
        Assert.Equal(["A comment of the data", "<a & b>"], oem.Segments[0].Comments);
        Assert.Equal(["last"], oem.Segments[1].Comments);
        Assert.Equal(oem.ToXml(), Oem.Parse(oem.ToKvn()).ToXml());
    }

    [Fact]
    public void TwoMessagesOneAfterTheOther_AreReadTogether()
    {
        var both = Text + Text.Replace("SUITE_001", "SUITE_002");
        Assert.Equal(["SUITE_001", "SUITE_002"], Oem.ParseAll(both).Select(c => c.Header.MessageId));
        Assert.Throws<OemParseException>(() => Oem.Parse(both));
        using var reader = new StringReader(both);
        Assert.Equal(2, Oem.ParseAll(reader).Count);
        using var one = new StringReader(Text);
        Assert.Equal("SUITE_001", Oem.Parse(one).Header.MessageId);
    }

    [Fact]
    public void Save_WritesTheFormAskedAndLoadTellsItByItsContent()
    {
        var oem = Oem.Parse(Text);
        var kvn = new CcsdsWriteOptions { Format = CcsdsFormat.Kvn };
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.oem");
        try
        {
            oem.Save(path, kvn);
            Assert.Equal(Encoding.ASCII.GetBytes(oem.ToKvn()), File.ReadAllBytes(path));
            Assert.Equal(oem.ToXml(), Oem.Load(path).ToXml());
            Assert.Equal(oem.ToXml(), Assert.Single(Oem.LoadAll(path)).ToXml());
            Assert.Throws<InvalidOperationException>(() => Oem.Parse(Text.Replace("MADE UP", "É")).Save(path, kvn));
            Assert.Equal(Encoding.ASCII.GetBytes(oem.ToKvn()), File.ReadAllBytes(path));

            oem.Save(path);
            Assert.Equal(oem.ToXml(), File.ReadAllText(path));
            Assert.True(Oem.TryLoad(path, out var loaded));
            Assert.Equal(oem.ToKvn(), loaded.ToKvn());
        }
        finally
        {
            File.Delete(path);
        }

        Assert.False(Oem.TryLoad(path, out _));
        Assert.Throws<FileNotFoundException>(() => Oem.Load(path));
        using var stream = new MemoryStream();
        oem.Save(stream, kvn);
        Assert.True(stream.CanWrite);
        Assert.Equal(oem.ToKvn(), Encoding.ASCII.GetString(stream.ToArray()));
        stream.SetLength(0);
        oem.Save(stream);
        Assert.Equal(oem.ToXml(), Encoding.UTF8.GetString(stream.ToArray()));
        Assert.Throws<ArgumentException>(() => oem.Save(stream, new CcsdsWriteOptions { Format = (CcsdsFormat)7 }));
    }

    [Fact]
    public void ASwitchOfAnotherMessage_IsRefused()
    {
        foreach (var options in new[]
                 {
                     new CcsdsReadOptions { ValidatePhysicalConstraints = false }, new CcsdsReadOptions { ValidateTleRequirements = false },
                     new CcsdsReadOptions { WarnOnMissingOptionalFields = false }
                 })
        {
            Assert.Equal("options", Assert.Throws<ArgumentException>(() => Oem.Parse(Text, options)).ParamName);
        }
    }

    // An instant inside the leap second of 2016-12-31: only UTC says it
    [Fact]
    public void ADateInALeapSecond_IsKeptInBothForms()
    {
        var text = Text.Replace("2026-03-01T12:0", "2016-12-31T23:5").Replace("2026-060T12:02:00.5", "2016-12-31T23:59:60.5")
            .Replace("2016-12-31T23:53:00", "2017-01-01T00:01:00").Replace("2016-12-31T23:52:00.5", "2016-12-31T23:59:60.5").Replace("2016-12-31T23:54:00", "2017-01-01T00:02:00");
        var oem = Oem.Parse(text);
        Assert.Contains("\n2016-12-31T23:59:60.5000000 6960.0", oem.ToKvn());
        Assert.Contains("<EPOCH>2016-12-31T23:59:60.5000000</EPOCH>", oem.ToXml());
        Assert.Equal(oem.ToXml(), Oem.Parse(oem.ToKvn()).ToXml());
        Assert.Equal(new DateTime(2016, 12, 31, 23, 59, 59, 500), oem.Segments[1].States[0].Epoch);

        // 36.5 s of TAI - UTC and of the leap second after 23:59:59 UTC
        var tai = new TimeSystem.Time(new DateTime(2017, 1, 1, 0, 0, 36, 500), TimeScale.TAI);
        Assert.Equal(tai, oem.Segments[1].ToStateVectors()[0].Epoch);
        Assert.Equal(6960e3, oem.GetStateVector(tai).Position.X, 1.0);
        Assert.Contains("23:59:60", Assert.Throws<OemParseException>(() => Oem.Parse(text.Replace("= UTC", "= TAI"),
            new CcsdsReadOptions { ValidateSchema = false, ValidateContent = false })).Message);
    }

    // Nobody checked the text of a caller: what it costs grows with its size, and what it says of it is bounded
    [Fact]
    public void AHostileText_CostsWhatItsSizeDoes()
    {
        var watch = Stopwatch.StartNew();
        const string start = "CCSDS_OEM_VERS = 3.0\n";
        var refusal = Assert.Throws<OemParseException>(() => Oem.Parse(start + new string('A', 20_000_000)));
        Assert.InRange(refusal.Message.Length, 1, 2200);
        Assert.InRange(refusal.InnerException!.Message.Length, 1, 2200);
        var head = Text[..(Text.IndexOf("META_STOP\n", StringComparison.Ordinal) + "META_STOP\n".Length)];
        Assert.InRange(Assert.Throws<OemParseException>(() => Oem.Parse(head + string.Concat(Enumerable.Repeat("1 ", 5_000_000)))).Message.Length, 1, 2200);
        Assert.Throws<OemValidationException>(() => Oem.Parse(start + "META_START" + string.Concat(Enumerable.Repeat("\nCOMMENT", 500_000)) + "\nMETA_STOP"));
        Assert.Throws<OemValidationException>(() => Oem.Parse(string.Concat(Enumerable.Repeat(start, 200_000))));
        Assert.Throws<OemValidationException>(() => Oem.Parse(start + string.Concat(Enumerable.Repeat("META_START\nMETA_STOP\n", 100_000))));
        Assert.Throws<OemValidationException>(() => Oem.Parse(head + string.Concat(Enumerable.Repeat("a b c d e f g\n", 100_000))));
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 60);
    }
}
