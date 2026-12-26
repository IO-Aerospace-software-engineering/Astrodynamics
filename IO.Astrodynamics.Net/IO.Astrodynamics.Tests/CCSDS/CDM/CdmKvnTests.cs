// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS.CDM;

/// <summary>
/// The text form (KVN) of the CDM (CCSDS 508.0-B-1 Cor. 2): its keywords are those of the NDM/XML 4.0.0 schema, a message says
/// the same in both forms, and what the standard does not allow is refused with its line.
/// </summary>
public class CdmKvnTests
{
    public CdmKvnTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    // Every keyword of the message, its values invented (the line ends of a checkout on Windows are those of the file)
    internal static readonly string Text = """
        CCSDS_CDM_VERS = 1.0
        COMMENT A comment of the header
        CREATION_DATE = 2026-02-28T09:15:00.000
        ORIGINATOR = SUITE
        MESSAGE_FOR = SAT A
        MESSAGE_ID = SUITE_001

        COMMENT A comment of the encounter
        TCA = 2026-060T12:00:00.25
        MISS_DISTANCE = 118.1 [m]
        RELATIVE_SPEED = 11000.5 [m/s]
        RELATIVE_POSITION_R = 10.5 [m]
        RELATIVE_POSITION_T = -70.25 [m]
        RELATIVE_POSITION_N = 94.5 [m]
        RELATIVE_VELOCITY_R = 1.5 [m/s]
        RELATIVE_VELOCITY_T = -9000.0 [m/s]
        RELATIVE_VELOCITY_N = 6325.0 [m/s]
        START_SCREEN_PERIOD = 2026-02-28T00:00:00
        STOP_SCREEN_PERIOD = 2026-03-07T00:00:00
        SCREEN_VOLUME_FRAME = RTN
        SCREEN_VOLUME_SHAPE = ELLIPSOID
        SCREEN_VOLUME_X = 200.0 [m]
        SCREEN_VOLUME_Y = 1000.0 [m]
        SCREEN_VOLUME_Z = 1000.0 [m]
        SCREEN_ENTRY_TIME = 2026-03-01T11:59:59.9
        SCREEN_EXIT_TIME = 2026-03-01T12:00:00.6
        COLLISION_PROBABILITY = 4.835E-05
        COLLISION_PROBABILITY_METHOD = FOSTER-1992
        """.ReplaceLineEndings("\n") + "\n" + Object(1) + Object(2);

    private static string Object(int number)
    {
        var text = new StringBuilder($"""
            COMMENT Object {number}
            OBJECT = OBJECT{number}
            OBJECT_DESIGNATOR = 9000{number}
            CATALOG_NAME = SATCAT
            OBJECT_NAME = SYNTHETIC [{number}]
            INTERNATIONAL_DESIGNATOR = 2026-001A
            OBJECT_TYPE = PAYLOAD
            OPERATOR_CONTACT_POSITION = DESK
            OPERATOR_ORGANIZATION = SUITE = TEST
            OPERATOR_PHONE = +00 000
            OPERATOR_EMAIL = desk@example.org
            EPHEMERIS_NAME = NONE
            COVARIANCE_METHOD = CALCULATED
            MANEUVERABLE = YES
            ORBIT_CENTER = EARTH
            REF_FRAME = EME2000
            GRAVITY_MODEL = EGM-96: 36D 36O
            ATMOSPHERIC_MODEL = JACCHIA 70 DCA
            N_BODY_PERTURBATIONS = MOON, SUN
            SOLAR_RAD_PRESSURE = NO
            EARTH_TIDES = NO
            INTRACK_THRUST = NO
            COMMENT The orbit determination
            TIME_LASTOB_START = 2026-02-27T00:00:00
            TIME_LASTOB_END = 2026-02-28T00:00:00
            RECOMMENDED_OD_SPAN = 7.88 [d]
            ACTUAL_OD_SPAN = 5.5 [d]
            OBS_AVAILABLE = 592
            OBS_USED = 579
            TRACKS_AVAILABLE = 123
            TRACKS_USED = 119
            RESIDUALS_ACCEPTED = 97.8 [%]
            WEIGHTED_RMS = 0.864
            AREA_PC = 5.2 [m**2]
            AREA_DRG = 5.3 [m**2]
            AREA_SRP = 5.4 [m**2]
            MASS = 251.6 [kg]
            CD_AREA_OVER_MASS = 0.045663 [m**2/kg]
            CR_AREA_OVER_MASS = 0.000000 [m**2/kg]
            THRUST_ACCELERATION = 0.0 [m/s**2]
            SEDR = 4.54570E-05 [W/kg]
            COMMENT The state
            X = 2570.097065 [km]
            Y = 2244.654904 [km]
            Z = 6281.497978 [km]
            X_DOT = 4.418769571 [km/s]
            Y_DOT = 4.833547743 [km/s]
            Z_DOT = -3.526774282 [km/s]

            """);
        int value = 0;
        foreach (var keyword in CdmKvn.Keywords.Where(k => k.Block.EndsWith("covarianceMatrix", StringComparison.Ordinal)))
        {
            text.Append(CultureInfo.InvariantCulture, $"{keyword.Name} = {++value * (value % 3 == 0 ? -1 : 1)}.25 [{keyword.Unit}]\n");
        }

        return text.ToString().ReplaceLineEndings("\n");
    }

    // The expected order, units and blocks are read in the schema of the standard, not in the table of the library
    [Fact]
    public void TheKeywordsAreThoseOfTheSchema()
    {
        XNamespace xsd = "http://www.w3.org/2001/XMLSchema";
        var types = new[] { CcsdsSchemaLoader.SchemaFiles.Cdm, CcsdsSchemaLoader.SchemaFiles.Common }
            .SelectMany(f => XDocument.Parse(CcsdsSchemaLoader.GetSchemaContent(f)).Root!.Elements())
            .Where(e => e.Attribute("name") != null)
            .GroupBy(e => (Kind: e.Name.LocalName, Name: e.Attribute("name")!.Value)).ToDictionary(g => g.Key, g => g.First());
        var expected = new List<(string Name, string Block, string? Unit)>();
        Walk("cdmType", "");
        Assert.Equal(expected, CdmKvn.Keywords.Select(k => (k.Name, k.Block, k.Unit)));
        Assert.Equal("OBJECT", Assert.Single(CdmKvn.Keywords, k => k.Opens != null).Name);

        void Walk(string type, string path)
        {
            foreach (var element in types[("complexType", type)].Descendants(xsd + "element"))
            {
                var name = element.Attribute("name")!.Value;
                var of = element.Attribute("type")!.Value.Split(':')[1];
                if (char.IsLower(name[0]))
                {
                    Walk(of, path.Length == 0 ? name : $"{path}/{name}");
                }
                else if (name != "COMMENT")
                {
                    var units = types.TryGetValue(("complexType", of), out var definition)
                        ? definition.Descendants(xsd + "attribute").Single(a => a.Attribute("name")!.Value == "units").Attribute("type")!.Value.Split(':')[1]
                        : null;
                    expected.Add((name, path, units == null ? null : types[("simpleType", units)].Descendants(xsd + "enumeration").Single().Attribute("value")!.Value));
                }
            }
        }
    }

    [Fact]
    public void Parse_GivesTheValuesOfTheText()
    {
        var cdm = Cdm.Parse(Text);
        Assert.Equal("SAT A", cdm.Header.MessageFor);
        Assert.Equal(["A comment of the header"], cdm.Header.Comments);
        Assert.Equal(new TimeSystem.Time(new DateTime(2026, 3, 1, 12, 0, 0, 250), TimeScale.UTC), cdm.RelativeMetadataData.Tca);
        Assert.Equal(118.1, cdm.RelativeMetadataData.MissDistanceMeters);
        Assert.Equal(-9000.0, cdm.RelativeMetadataData.RelativeStateVector!.RelativeVelocityRtnMetersPerSecond.Y);
        Assert.Equal(4.835e-5, cdm.RelativeMetadataData.CollisionProbability);
        for (int i = 0; i < 2; i++)
        {
            var (metadata, data) = (cdm.Segments[i].Metadata!, cdm.Segments[i].Data!);
            Assert.Equal([$"Object {i + 1}"], metadata.Comments);
            Assert.Equal($"9000{i + 1}", metadata.ObjectDesignator);
            Assert.Equal($"SYNTHETIC [{i + 1}]", metadata.ObjectName);
            Assert.Equal("SUITE = TEST", metadata.OperatorOrganization);
            Assert.Equal(["The orbit determination"], data.OdParameters!.Comments);
            Assert.Equal(97.8, data.OdParameters.ResidualsAcceptedPercent);
            Assert.Equal(251.6, data.AdditionalParameters!.MassKilograms);
            Assert.Equal(["The state"], data.StateVector!.Comments);
            Assert.Equal(2570097.065, data.StateVector.PositionMeters.X, 6);
            Assert.Equal(-3526.774282, data.StateVector.VelocityMetersPerSecond.Z, 9);
            // CR_R 1.25, CN_T 5.25, CNDOT_NDOT the 21st, CTHR_THR the 45th
            Assert.Equal(1.25, data.CovarianceMatrix!.StateCovarianceRtn[0, 0]);
            Assert.Equal(5.25, data.CovarianceMatrix.StateCovarianceRtn[1, 2]);
            Assert.Equal(-21.25, data.CovarianceMatrix.StateCovarianceRtn[5, 5]);
            Assert.Equal(-45.25, data.CovarianceMatrix.CthrThr);
        }
    }

    [Fact]
    public void BothFormsSayTheSame()
    {
        var cdm = Cdm.Parse(Text);
        var fromXml = Cdm.Parse(cdm.ToXml());
        var fromText = Cdm.Parse(cdm.ToKvn());
        Assert.Equal(cdm.ToXml(), fromXml.ToXml());
        Assert.Equal(cdm.ToXml(), fromText.ToXml());
        Assert.Equal(fromXml.ToKvn(), fromText.ToKvn());

        // The keywords of the text, in its order, each with its unit
        Assert.Equal(Text.Split('\n').Where(l => l.Contains('=')).Select(KeywordAndUnit), cdm.ToKvn().Split('\n').Where(l => l.Contains('=')).Select(KeywordAndUnit));

        static string KeywordAndUnit(string line) => Regex.Replace(line, @"\s*=\s*.*?(\s\[[^\]\d]+[^\]]*\])?\s*$", "$1");
    }

    // The rules of CCSDS 502.0-B-3, 7.3 and 7.5, which the real values of the CDM share
    [Theory]
    [InlineData(0.0, "0.0")]
    [InlineData(-118.0, "-118.0")]
    [InlineData(6902.172228099, "6902.172228099")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(0.00001, "1.0E-05")]
    [InlineData(4.835e-123, "4.835E-123")]
    [InlineData(1e16, "1.0E+16")]
    [InlineData(double.MaxValue, "1.797693134862316E+308")]
    [InlineData(1234567.123456789, "1234567.123456789")]
    [InlineData(0.30000000000000004, "3.0E-01")]
    [InlineData(0.012345678901234567, "1.234567890123457E-02")]
    [InlineData(6878.1366012345678, "6878.136601234568")]
    [InlineData(42164.171234567891, "42164.17123456789")]
    [InlineData(-0.12345678901234568, "-1.234567890123457E-01")]
    [InlineData(1.2345678901234567, "1.234567890123457")]
    public void AReal_HasSixteenDigitsAtMostAndAPoint(double value, string expected)
    {
        var text = KvnWriter.Real(value);
        Assert.Equal(expected, text);
        Assert.InRange(text.Split('E')[0].Count(char.IsAsciiDigit), 2, 16);
        Assert.Matches(@"^-?(\d+\.\d+|\d\.\d+E[+-]\d+)$", text);
    }

    [Fact]
    public void AReal_IsReadBackWithinItsSixteenthDigit()
    {
        var random = new Random(20261226);
        for (int i = 0; i < 100_000; i++)
        {
            double value = (random.NextDouble() - 0.5) * System.Math.Pow(10, random.Next(-30, 30));
            // Half a unit of the 16th digit, 5e-16 for a mantissa of 1, and the rounding of the two divisions to a double
            Assert.InRange(System.Math.Abs(double.Parse(KvnWriter.Real(value), CultureInfo.InvariantCulture) / value - 1.0), 0, 7.3e-16);
        }
    }

    [Theory]
    [InlineData("MISS_DISTANCE = 118.1 [m]", "MISS_DISTANCE = 118.1 [km]", "the unit of MISS_DISTANCE is [m]")]
    [InlineData("MISS_DISTANCE = 118.1 [m]", "MISS_DISTANCE = 118.1 ]", "the unit of MISS_DISTANCE is [m]")]
    [InlineData("WEIGHTED_RMS = 0.864", "WEIGHTED_RMS = 0.864 [m]", "WEIGHTED_RMS has no unit")]
    [InlineData("MISS_DISTANCE = 118.1 [m]", "MISS_DISTANCES = 118.1 [m]", "MISS_DISTANCES is not a keyword")]
    [InlineData("MISS_DISTANCE = 118.1 [m]", "MISS_DISTANCE 118.1 [m]", "not of the form 'keyword = value'")]
    [InlineData("MISS_DISTANCE = 118.1 [m]", "= 118.1 [m]", "not of the form 'keyword = value'")]
    [InlineData("MISS_DISTANCE = 118.1 [m]", "TCA = 2026-03-01T12:00:00", "TCA is given twice or out of its order")]
    [InlineData("MISS_DISTANCE = 118.1 [m]", "MESSAGE_ID = 2", "MESSAGE_ID is given twice or out of its order")]
    [InlineData("MISS_DISTANCE = 118.1 [m]", "MISS_DISTANCE\u0007 = 118.1 [m]", "U+0007")]
    [InlineData("MISS_DISTANCE = 118.1 [m]", "MISS_DISTANCE = 118.1 [m]\uFFFF", "U+FFFF")]
    public void ALineTheStandardDoesNotAllow_IsRefusedWithItsNumber(string line, string by, string expected)
    {
        var text = Text.Replace(line + "\n", by + "\n");
        int number = Array.IndexOf(Text.Split('\n'), line) + 1;
        foreach (var options in new[] { null, new CcsdsReadOptions { ValidateSchema = false, ValidateContent = false } })
        {
            var refusal = Assert.Throws<CdmParseException>(() => Cdm.Parse(text, options));
            Assert.StartsWith($"Failed to parse CDM KVN. Line {number}: ", refusal.Message);
            Assert.Contains(expected, refusal.Message);
        }

        Assert.False(Cdm.TryParse(text, out _));
    }

    // The checks of the schema and of the content are those of the XML form, their lines those of the text
    [Theory]
    [InlineData("MISS_DISTANCE = 118.1 [m]", "MISS_DISTANCE = 118,1 [m]", 0)]
    [InlineData("MISS_DISTANCE = 118.1 [m]", "MISS_DISTANCE = [m]", 0)]
    [InlineData("SCREEN_VOLUME_FRAME = RTN", "SCREEN_VOLUME_FRAME = ABC", 0)]
    [InlineData("X = 2570.097065 [km]", "X = 2570.097065", 0)]
    [InlineData("X = 2570.097065 [km]", "", 1)]
    [InlineData("TCA = 2026-060T12:00:00.25", "TCA = 2026-060 12:00:00.25", 0)]
    public void AValueTheSchemaRefuses_IsRefusedWithItsLine(string line, string by, int after)
    {
        var refusal = Assert.Throws<CdmValidationException>(() => Cdm.Parse(Text.Replace(line + "\n", by + "\n")));
        Assert.Contains($"(Line {Array.IndexOf(Text.Split('\n'), line) + 1 + after}, ", refusal.Message);
    }

    [Theory]
    [InlineData("CCSDS_OEM_VERS = 3.0", "the first keyword is CCSDS_OEM_VERS, not CCSDS_CDM_VERS")]
    [InlineData("COMMENT only", "the document holds no CCSDS_CDM_VERS")]
    [InlineData("COMMENT before\nTCA = 2026-03-01T12:00:00", "the first keyword is TCA, not CCSDS_CDM_VERS")]
    public void ATextThatIsNotACdm_IsRefused(string text, string expected) =>
        Assert.Contains(expected, Assert.Throws<CdmParseException>(() => Cdm.Parse(text)).Message);

    [Fact]
    public void AVersionOtherThanTheStandards_IsRefused() =>
        Assert.Contains("(Line 1, ", Assert.Throws<CdmValidationException>(() => Cdm.Parse(Text.Replace("CCSDS_CDM_VERS = 1.0", "CCSDS_CDM_VERS = 9.0"))).Message);

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void TheLineEndsAndTheBlanksDoNotCount(string end)
    {
        var padded = string.Join(end, Text.Split('\n').Select(l => $" \t{Regex.Replace(l, "^([A-Z0-9_]+) = ", "$1   =\t")}  "));
        Assert.Equal(Cdm.Parse(Text).ToXml(), Cdm.Parse($"\uFEFF{end}{padded}").ToXml());
    }

    [Fact]
    public void ACommentAnywhere_GoesToTheBlockOfTheNextKeyword()
    {
        var text = "COMMENT first\n" + Text.Replace("MISS_DISTANCE = ", "COMMENT\nCOMMENT <a & b>\nMISS_DISTANCE = ") + "COMMENT last";
        var cdm = Cdm.Parse(text);
        Assert.Equal(["first", "A comment of the header"], cdm.Header.Comments);
        Assert.Equal("<a & b>", cdm.RelativeMetadataData.Comments[^1]);
        Assert.Equal(["last"], cdm.Segments[1].Data!.CovarianceMatrix!.Comments);
        Assert.Empty(cdm.Segments[0].Data!.CovarianceMatrix!.Comments);
    }

    [Fact]
    public void TwoMessagesOneAfterTheOther_AreReadTogether()
    {
        var both = Text + Text.Replace("SUITE_001", "SUITE_002");
        Assert.Equal(["SUITE_001", "SUITE_002"], Cdm.ParseAll(both).Select(c => c.Header.MessageId));
        Assert.Throws<CdmParseException>(() => Cdm.Parse(both));
    }

    [Fact]
    public void Save_WritesTheTextAskedAndLoadTellsItByItsContent()
    {
        var cdm = Cdm.Parse(Text);
        var kvn = new CcsdsWriteOptions { Format = CcsdsFormat.Kvn };
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.xml");
        try
        {
            cdm.Save(path, kvn);
            Assert.Equal(Encoding.ASCII.GetBytes(cdm.ToKvn()), File.ReadAllBytes(path));
            Assert.Equal(cdm.ToXml(), Cdm.Load(path).ToXml());
            Assert.True(Cdm.TryLoad(path, out _));
            Assert.Equal(cdm.ToXml(), Assert.Single(Cdm.LoadAll(path)).ToXml());

            // A value the text cannot hold: the file stays as it was
            Assert.Throws<InvalidOperationException>(() => Cdm.Parse(Text.Replace("SAT A", "SAT É")).Save(path, kvn));
            Assert.Equal(Encoding.ASCII.GetBytes(cdm.ToKvn()), File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }

        using var stream = new MemoryStream();
        cdm.Save(stream, kvn);
        Assert.True(stream.CanWrite);
        Assert.Equal(cdm.ToKvn(), Encoding.ASCII.GetString(stream.ToArray()));
        Assert.Equal(cdm.ToXml(), cdm.ToXml(kvn));
        Assert.Throws<ArgumentException>(() => cdm.Save(stream, new CcsdsWriteOptions { Format = (CcsdsFormat)7 }));
    }

    [Fact]
    public void ToKvn_WritesOnlyWhatTheTextHolds()
    {
        // A comment longer than a line is cut between its words; the others are one line each
        var words = string.Join(' ', Enumerable.Range(0, 200).Select(i => $"word{i}"));
        var cdm = Cdm.Parse(Text.Replace("A comment of the header", words));
        var lines = cdm.ToKvn().Split('\n');
        Assert.All(lines, l => Assert.InRange(l.Length, 0, 254));
        Assert.Equal(words, string.Join(' ', Cdm.Parse(cdm.ToKvn()).Header.Comments));
        Assert.Contains(new string('x', 246), Cdm.Parse(Text.Replace("A comment of the header", new string('x', 500))).ToKvn());

        AssertRefused(Text.Replace("A comment of the header", "50 °"), "U+00B0");
        AssertRefused(Text.Replace("CATALOG_NAME = SATCAT", "CATALOG_NAME = é"), "CATALOG_NAME");
        AssertRefused(Text.Replace("CATALOG_NAME = SATCAT", "CATALOG_NAME = " + new string('x', 230)), "254 characters at most");

        static void AssertRefused(string text, string expected) =>
            Assert.Contains(expected, Assert.Throws<InvalidOperationException>(() => Cdm.Parse(text).ToKvn()).Message);
    }

    [Fact]
    public void ToKvn_ValidatesFirstUnlessToldOtherwise()
    {
        var cdm = Cdm.Parse(Text.Replace("MISS_DISTANCE = 118.1", "MISS_DISTANCE = -118.1"), new CcsdsReadOptions { ValidateContent = false });
        Assert.Throws<CdmValidationException>(() => cdm.ToKvn());
        Assert.Contains("= -118.1 [m]", cdm.ToKvn(new CcsdsWriteOptions { ValidateContent = false }));
    }

    // Nobody checked the text of a caller: what it costs grows with its size, and what it says of it is bounded
    [Fact]
    public void AHostileText_CostsWhatItsSizeDoes()
    {
        var watch = Stopwatch.StartNew();
        var refusal = Assert.Throws<CdmParseException>(() => Cdm.Parse("CCSDS_CDM_VERS = 1.0\n" + new string('A', 20_000_000)));
        Assert.InRange(refusal.Message.Length, 1, 2200);
        Assert.InRange(refusal.InnerException!.Message.Length, 1, 2200);
        Assert.Throws<CdmParseException>(() => Cdm.Parse("CCSDS_CDM_VERS = 1.0\nMISS_DISTANCE = 1 " + new string('[', 20_000_000) + "]"));
        Assert.Throws<CdmValidationException>(() => Cdm.Parse("CCSDS_CDM_VERS = 1.0\nCREATION_DATE = 2026-02-28T09:15:00" + string.Concat(Enumerable.Repeat("\nCOMMENT", 500_000))));
        Assert.Throws<CdmValidationException>(() => Cdm.Parse("CCSDS_CDM_VERS = 1.0" + string.Concat(Enumerable.Repeat("\nOBJECT = OBJECT1", 200_000))));
        Assert.Throws<CdmValidationException>(() => Cdm.Parse(string.Concat(Enumerable.Repeat("CCSDS_CDM_VERS = 1.0\n", 200_000))));
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 60);
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("INF")]
    [InlineData("1E999")]
    public void ANumberThatIsNotFinite_IsRefused(string value) =>
        Assert.ThrowsAny<CcsdsFormatException>(() => Cdm.Parse(Text.Replace("MISS_DISTANCE = 118.1", "MISS_DISTANCE = " + value)));

    // The OPM and the OMM have no text form here: neither a refusal of XML nor a file in the other form
    [Fact]
    public void TheMessagesWithoutATextForm_SayIt()
    {
        var kvn = new CcsdsWriteOptions { Format = CcsdsFormat.Kvn };
        var opm = Opm.CreateFromStateVector("SAT", "2026-001A", new StateVector(new Vector3(7e6, 0, 0), new Vector3(0, 7500, 0),
            TestHelpers.EarthAtJ2000, new TimeSystem.Time(2026, 1, 1, 0, 0, 0, TimeScale.UTC), Frames.Frame.ICRF), "TEST");
        Assert.Equal("options", Assert.Throws<ArgumentException>(() => opm.Save(new MemoryStream(), kvn)).ParamName);
        Assert.Equal("options", Assert.Throws<ArgumentException>(() => opm.Save("never.xml", kvn)).ParamName);
        Assert.False(File.Exists("never.xml"));
        var omm = Omm.Load(Path.Combine("CCSDS", "iss.omm"));
        Assert.Equal("options", Assert.Throws<ArgumentException>(() => omm.Save(new MemoryStream(), kvn)).ParamName);
        Assert.Equal("options", Assert.Throws<ArgumentException>(() => omm.Save("never.xml", kvn)).ParamName);
        Assert.Contains("reads the OPM in XML only", Assert.Throws<OpmParseException>(() => Opm.Parse("CCSDS_OPM_VERS = 3.0")).Message);
        Assert.Contains("reads the OMM in XML only", Assert.Throws<OmmParseException>(() => Omm.Parse("CCSDS_OMM_VERS = 3.0")).Message);
    }
}
