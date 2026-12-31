// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using IO.Astrodynamics.Ccsds;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS.OPM;

/// <summary>
/// The text form (KVN) of the OPM (CCSDS 502.0-B-3, section 3): its keywords are those of the NDM/XML 4.0.0 schema, a message says
/// the same in both forms, and what the standard does not allow is refused with its line.
/// </summary>
public class OpmKvnTests
{
    public OpmKvnTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static readonly CcsdsWriteOptions Kvn = new() { Format = CcsdsFormat.Kvn };

    // Every block of the message, its values invented (the line ends of a checkout on Windows are those of the file)
    internal static readonly string Text = """
        CCSDS_OPM_VERS = 3.0
        COMMENT A comment of the header
        CREATION_DATE = 2026-02-28T09:15:00.000
        ORIGINATOR = SUITE
        MESSAGE_ID = SUITE_001

        COMMENT A comment of the metadata
        OBJECT_NAME = SYNTHETIC
        OBJECT_ID = 2026-001A
        CENTER_NAME = EARTH
        REF_FRAME = EME2000
        TIME_SYSTEM = UTC

        COMMENT The state
        EPOCH = 2026-060T12:00:00.25
        X = 6655.9942 [km]
        Y = -218.5751 [km]
        Z = -82.9177 [km]
        X_DOT = 0.11548208 [km/s]
        Y_DOT = 7.47042605 [km/s]
        Z_DOT = -0.00101495 [km/s]

        COMMENT The elements
        SEMI_MAJOR_AXIS = 6399.5123 [km]
        ECCENTRICITY = 0.020842611
        INCLINATION = 0.117746 [deg]
        RA_OF_ASC_NODE = 17.604721 [deg]
        ARG_OF_PERICENTER = 218.242943 [deg]
        TRUE_ANOMALY = 41.922339 [deg]
        GM = 398600.4415 [km**3/s**2]

        COMMENT The spacecraft
        MASS = 1913.0 [kg]
        SOLAR_RAD_AREA = 10.0 [m**2]
        SOLAR_RAD_COEFF = 1.3
        DRAG_AREA = 11.0 [m**2]
        DRAG_COEFF = 2.3

        COMMENT The covariance
        COV_REF_FRAME = RTN
        CX_X = 0.0003 [km**2]
        CY_X = 4.0E-05 [km**2]
        CY_Y = 0.0006 [km**2]
        CZ_X = -3.0E-05 [km**2]
        CZ_Y = -4.0E-05 [km**2]
        CZ_Z = 0.0005 [km**2]
        CX_DOT_X = -3.0E-08 [km**2/s]
        CX_DOT_Y = -4.0E-08 [km**2/s]
        CX_DOT_Z = 2.0E-08 [km**2/s]
        CX_DOT_X_DOT = 4.0E-10 [km**2/s**2]
        CY_DOT_X = -2.0E-08 [km**2/s]
        CY_DOT_Y = -2.5E-08 [km**2/s]
        CY_DOT_Z = 1.0E-08 [km**2/s]
        CY_DOT_X_DOT = 2.0E-11 [km**2/s**2]
        CY_DOT_Y_DOT = 1.5E-10 [km**2/s**2]
        CZ_DOT_X = -3.5E-08 [km**2/s]
        CZ_DOT_Y = -4.5E-08 [km**2/s]
        CZ_DOT_Z = 3.25E-08 [km**2/s]
        CZ_DOT_X_DOT = 1.25E-11 [km**2/s**2]
        CZ_DOT_Y_DOT = 1.75E-11 [km**2/s**2]
        CZ_DOT_Z_DOT = 6.0E-10 [km**2/s**2]

        COMMENT The first maneuver
        MAN_EPOCH_IGNITION = 2026-03-01T13:00:00.1
        MAN_DURATION = 132.6 [s]
        MAN_DELTA_MASS = -18.418 [kg]
        MAN_REF_FRAME = EME2000
        MAN_DV_1 = -0.023257 [km/s]
        MAN_DV_2 = 0.0168316 [km/s]
        MAN_DV_3 = -0.00893444 [km/s]

        COMMENT The second maneuver
        MAN_EPOCH_IGNITION = 2026-03-02T18:59:21.0
        MAN_DURATION = 0.0 [s]
        MAN_DELTA_MASS = -1.469 [kg]
        MAN_REF_FRAME = RTN
        MAN_DV_1 = 0.001015 [km/s]
        MAN_DV_2 = -0.001873 [km/s]
        MAN_DV_3 = 0.0 [km/s]

        COMMENT The user's parameters
        USER_DEFINED_EARTH_MODEL = WGS-84
        USER_DEFINED_OPERATOR = A = B [1]
        """.ReplaceLineEndings("\n") + "\n";

    // The expected order, units and blocks are read in the schema of the standard, not in the table of the library
    [Fact]
    public void TheKeywordsAreThoseOfTheSchema()
    {
        XNamespace xsd = "http://www.w3.org/2001/XMLSchema";
        var types = new[] { CcsdsSchemaLoader.SchemaFiles.Opm, CcsdsSchemaLoader.SchemaFiles.Common }
            .SelectMany(f => XDocument.Parse(CcsdsSchemaLoader.GetSchemaContent(f)).Root!.Elements())
            .Where(e => e.Attribute("name") != null)
            .GroupBy(e => (Kind: e.Name.LocalName, Name: e.Attribute("name")!.Value)).ToDictionary(g => g.Key, g => g.First());
        var expected = new List<(string Name, string Block, string? Unit)>();
        Walk("opmType", "");
        Assert.Equal(expected, OpmKvn.Keywords.Select(k => (k.Name, k.Block, k.Unit)));
        Assert.Equal("MAN_EPOCH_IGNITION", Assert.Single(OpmKvn.Keywords, k => k.Opens != null).Name);

        static string Local(XElement element, string attribute) => element.Attribute(attribute)!.Value.Split(':')[1];

        void Walk(string type, string path)
        {
            // The covariance extends a type and refers to a group of elements
            var definitionOf = types[("complexType", type)];
            var elements = definitionOf.Descendants(xsd + "extension").Select(e => types[("complexType", Local(e, "base"))])
                .Concat([definitionOf]).Concat(definitionOf.Descendants(xsd + "group").Select(g => types[("group", Local(g, "ref"))]))
                .SelectMany(d => d.Descendants(xsd + "element"));
            foreach (var element in elements)
            {
                var name = element.Attribute("name")!.Value;
                var of = element.Attribute("type")!.Value.Split(':')[1];
                if (char.IsLower(name[0]))
                {
                    Walk(of, path.Length == 0 ? name : $"{path}/{name}");
                }
                else if (name is not ("COMMENT" or OpmKvn.UserDefinedElement))
                {
                    var units = types.TryGetValue(("complexType", of), out var definition)
                        ? definition.Descendants(xsd + "attribute").SingleOrDefault(a => a.Attribute("name")!.Value == "units")?.Attribute("type")!.Value.Split(':')[1]
                        : null;
                    expected.Add((name, path, units == null ? null : types[("simpleType", units)].Descendants(xsd + "enumeration").First().Attribute("value")!.Value));
                }
            }
        }
    }

    [Fact]
    public void Parse_GivesTheValuesOfTheText()
    {
        var opm = Opm.Parse(Text);
        Assert.Equal(["A comment of the header"], opm.Header.Comments);
        Assert.Equal("SUITE_001", opm.Header.MessageId);
        Assert.Equal(["A comment of the metadata"], opm.Metadata.Comments);
        Assert.Equal("EME2000", opm.Metadata.ReferenceFrame);
        Assert.Equal(["The state"], opm.Data.StateVector.Comments);
        Assert.Equal(new DateTime(2026, 3, 1, 12, 0, 0, 250), opm.Data.StateVector.Epoch);
        Assert.Equal(-218.5751, opm.Data.StateVector.Y);
        Assert.Equal(-0.00101495, opm.Data.StateVector.ZDot);
        Assert.Equal(["The elements"], opm.Data.KeplerianElements.Comments);
        Assert.Equal(41.922339, opm.Data.KeplerianElements.TrueAnomaly);
        Assert.Equal(1913.0, opm.Data.Mass);
        Assert.Equal(11.0, opm.Data.DragArea);
        Assert.Equal(1.3, opm.Data.SolarRadiationCoefficient);
        Assert.Equal(["The covariance"], opm.Data.Covariance.Comments);
        Assert.Equal("RTN", opm.Data.Covariance.ReferenceFrame);
        Assert.Equal(1.75e-11, opm.Data.Covariance.CzDotYDot);
        Assert.Equal(2, opm.Data.Maneuvers.Count);
        Assert.Equal(["The first maneuver"], opm.Data.Maneuvers[0].Comments);
        Assert.Equal(-18.418, opm.Data.Maneuvers[0].ManDeltaMass);
        Assert.Equal("RTN", opm.Data.Maneuvers[1].ManRefFrame);
        Assert.Equal(-0.001873, opm.Data.Maneuvers[1].ManDv2);
        Assert.Equal(["The user's parameters"], opm.Data.UserDefinedParameters.Comments);
        Assert.Equal([("EARTH_MODEL", "WGS-84"), ("OPERATOR", "A = B [1]")], opm.Data.UserDefinedParameters.Parameters.Select(p => (p.Key, p.Value)));
    }

    [Fact]
    public void BothFormsSayTheSame()
    {
        var opm = Opm.Parse(Text);
        var fromXml = Opm.Parse(opm.ToXml());
        var fromText = Opm.Parse(opm.ToKvn());
        Assert.Equal(opm.ToXml(), fromXml.ToXml());
        Assert.Equal(opm.ToXml(), fromText.ToXml());
        Assert.Equal(fromXml.ToKvn(), fromText.ToKvn());

        // Every line of the text, in its order, but the dates, written with the digits of the tick
        Assert.Equal(Lines(Text), Lines(opm.ToKvn()));

        static IEnumerable<string> Lines(string text) => text.Split('\n').Where(l => l.Length > 0 && !l.Contains("26-0")).Select(l => Regex.Replace(l, @"\s+", " "));
    }

    [Fact]
    public void TheFilesOfTheXmlTests_SayTheSameInText()
    {
        foreach (var file in new[] { "iss_minimal.xml", "satellite_complete.xml" })
        {
            var opm = Opm.Load(Path.Combine("CCSDS", "OPM", file), new CcsdsReadOptions { ValidateSchema = false });
            var text = opm.ToKvn();
            Assert.All(text.Split('\n'), line => Assert.InRange(line.Length, 0, 254));
            var back = Opm.Parse(text);
            Assert.Equal(text.Replace("\n\n", "\n"), back.ToKvn().Replace("\n\n", "\n"));

            // The comments of the data section go to its first block, as the text form has no place for them
            Assert.Equal(Values(opm), Values(back));
        }

        static IEnumerable<(string, string)> Values(Opm opm) =>
            XDocument.Parse(opm.ToXml()).Descendants().Where(e => !e.HasElements).Select(e => (e.Name.LocalName, e.Value));
    }

    // The examples G-1 to G-4 of CCSDS 502.0-B-3 hold values without a unit, exponents in lowercase and comments before a block
    [Fact]
    public void TheHabitsOfTheExamplesOfTheStandard_AreRead()
    {
        var text = Text.Replace(" [km]", "").Replace(" [km/s]", "").Replace("E-", "e-").Replace("CREATION_DATE = 2026-02-28T09:15:00.000", "CREATION_DATE   =   2026-02-28T09:15:00");
        Assert.Equal(Opm.Parse(Text).ToXml(), Opm.Parse(text).ToXml());
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData("2.0")]
    public void TheVersionsBefore_AreReadAsTheThird(string version) =>
        Assert.Equal(Opm.Parse(Text).ToXml(), Opm.Parse(Text.Replace("CCSDS_OPM_VERS = 3.0", $"CCSDS_OPM_VERS = {version}")).ToXml());

    [Theory]
    [InlineData("MASS = 1913.0 [kg]", "MASS = 1913.0 [g]", "the unit of MASS is [kg]")]
    [InlineData("ECCENTRICITY = 0.020842611", "ECCENTRICITY = 0.020842611 [m]", "ECCENTRICITY has no unit")]
    [InlineData("MASS = 1913.0 [kg]", "MASSE = 1913.0 [kg]", "MASSE is not a keyword")]
    [InlineData("MASS = 1913.0 [kg]", "MASS 1913.0 [kg]", "not of the form 'keyword = value'")]
    [InlineData("DRAG_AREA = 11.0 [m**2]", "MASS = 1.0 [kg]", "MASS is given twice or out of its order")]
    [InlineData("DRAG_AREA = 11.0 [m**2]", "GM = 398600.4415 [km**3/s**2]", "GM is given twice or out of its order")]
    [InlineData("USER_DEFINED_OPERATOR = A = B [1]", "USER_DEFINED_EARTH_MODEL = X", "USER_DEFINED_EARTH_MODEL is given twice")]
    [InlineData("USER_DEFINED_OPERATOR = A = B [1]", "MASS = 1.0 [kg]", "MASS is after the user-defined parameters")]
    [InlineData("USER_DEFINED_OPERATOR = A = B [1]", "USER_DEFINED_ = X", "USER_DEFINED_")]
    public void ALineTheStandardDoesNotAllow_IsRefusedWithItsNumber(string line, string by, string expected)
    {
        var text = Text.Replace(line + "\n", by + "\n");
        int number = Array.IndexOf(Text.Split('\n'), line) + 1;
        foreach (var options in new[] { null, new CcsdsReadOptions { ValidateSchema = false, ValidateContent = false } })
        {
            var refusal = Assert.Throws<OpmParseException>(() => Opm.Parse(text, options));
            Assert.StartsWith($"Failed to parse OPM KVN. Line {number}: ", refusal.Message);
            Assert.Contains(expected, refusal.Message);
        }

        Assert.False(Opm.TryParse(text, out _));
    }

    // A maneuver after the user-defined parameters is out of the order of the standard too
    [Fact]
    public void AManeuverAfterTheUserDefinedParameters_IsRefused()
    {
        var maneuver = Text[Text.IndexOf("MAN_EPOCH_IGNITION = 2026-03-02", StringComparison.Ordinal)..Text.IndexOf("COMMENT The user", StringComparison.Ordinal)];
        Assert.Contains("MAN_EPOCH_IGNITION", Assert.Throws<OpmParseException>(() => Opm.Parse(Text + maneuver)).Message);
    }

    // The checks of the schema and of the content are those of the XML form, their lines those of the text
    [Theory]
    [InlineData("MASS = 1913.0 [kg]", "MASS = 1913,0 [kg]", 0)]
    [InlineData("MAN_DELTA_MASS = -1.469 [kg]", "MAN_DELTA_MASS = 1.469 [kg]", 0)]
    [InlineData("X = 6655.9942 [km]", "", 1)]
    [InlineData("EPOCH = 2026-060T12:00:00.25", "EPOCH = 2026-060 12:00:00.25", 0)]
    public void AValueTheSchemaRefuses_IsRefusedWithItsLine(string line, string by, int after)
    {
        var refusal = Assert.Throws<OpmValidationException>(() => Opm.Parse(Text.Replace(line + "\n", by + "\n")));
        Assert.Contains($"(at Line {Array.IndexOf(Text.Split('\n'), line) + 1 + after}, ", refusal.Message);
    }

    // An OPM of the standard has a state: a maneuver notification has not, and its reader is named
    [Fact]
    public void AManeuverNotification_IsRefusedWithTheNameOfItsReader()
    {
        var text = SpaceTrack.ManeuverNotificationTests.Text;
        Assert.Contains("ManeuverNotification reads it", Assert.Throws<OpmParseException>(() => Opm.Parse(text)).Message);
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void TheLineEndsAndTheBlanksDoNotCount(string end)
    {
        var padded = string.Join(end, Text.Split('\n').Select(l => $" \t{Regex.Replace(l, "^([A-Z0-9_]+) = ", "$1   =\t")}  "));
        Assert.Equal(Opm.Parse(Text).ToXml(), Opm.Parse($"\uFEFF{end}{padded}").ToXml());
    }

    [Fact]
    public void TwoMessagesOneAfterTheOther_AreReadTogether()
    {
        var both = Text + Text.Replace("SUITE_001", "SUITE_002");
        Assert.Equal(["SUITE_001", "SUITE_002"], Opm.ParseAll(both).Select(c => c.Header.MessageId));
        Assert.Throws<OpmParseException>(() => Opm.Parse(both));
    }

    [Fact]
    public void Save_WritesTheFormAskedAndLoadTellsItByItsContent()
    {
        var opm = Opm.Parse(Text);
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.opm");
        try
        {
            opm.Save(path, Kvn);
            Assert.Equal(opm.ToKvn(), Encoding.ASCII.GetString(File.ReadAllBytes(path)));
            Assert.Equal(opm.ToXml(), Opm.Load(path).ToXml());
            using var stream = new MemoryStream();
            opm.Save(stream, Kvn);
            Assert.Equal(File.ReadAllBytes(path), stream.ToArray());

            // What the text cannot hold leaves the file as it was
            var accent = Opm.Parse(Text.Replace("ORIGINATOR = SUITE", "ORIGINATOR = Société"));
            Assert.Throws<InvalidOperationException>(() => accent.Save(path, Kvn));
            Assert.Equal(opm.ToKvn(), File.ReadAllText(path));

            opm.Save(path);
            Assert.StartsWith("<?xml", File.ReadAllText(path));
            Assert.Equal(opm.ToKvn(), Opm.Load(path).ToKvn());
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The name of a user-defined parameter is part of a keyword in the text (7.4.4), an attribute in XML
    [Theory]
    [InlineData("Earth model")]
    [InlineData("earth")]
    [InlineData("A=B")]
    public void ToKvn_RefusesAUserDefinedNameThatIsNoKeyword(string name)
    {
        var opm = Opm.Parse(Opm.Parse(Text).ToXml().Replace("\"EARTH_MODEL\"", $"\"{name}\""));
        Assert.Contains($"'{name}'", Assert.Throws<InvalidOperationException>(() => opm.ToKvn()).Message);
        Assert.Equal("options", Assert.Throws<ArgumentException>(() => opm.ToXml(new CcsdsWriteOptions { NumberFormat = CcsdsNumberFormat.FixedDecimals })).ParamName);
    }

    // Nobody checked the text of a caller: what it costs grows with its size
    [Fact]
    public void AHostileText_CostsWhatItsSizeDoes()
    {
        var watch = Stopwatch.StartNew();
        Assert.InRange(Assert.Throws<OpmParseException>(() => Opm.Parse("CCSDS_OPM_VERS = 3.0\n" + new string('A', 20_000_000))).Message.Length, 1, 2200);
        Assert.ThrowsAny<CcsdsFormatException>(() => Opm.Parse("CCSDS_OPM_VERS = 3.0" + string.Concat(Enumerable.Repeat("\nMAN_EPOCH_IGNITION = 2026-03-01T13:00:00", 100_000))));
        Assert.ThrowsAny<CcsdsFormatException>(() => Opm.Parse("CCSDS_OPM_VERS = 3.0" + string.Concat(Enumerable.Range(0, 100_000).Select(i => $"\nUSER_DEFINED_A{i} = 1"))));
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 60);
    }
}
