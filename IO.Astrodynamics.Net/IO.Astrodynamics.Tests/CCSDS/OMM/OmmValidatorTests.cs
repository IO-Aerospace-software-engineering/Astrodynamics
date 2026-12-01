// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Ccsds;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS.OMM;

public class OmmValidatorTests
{
    private readonly OmmValidator _validator;
    private readonly OmmReader _reader;

    public OmmValidatorTests()
    {
        _validator = new OmmValidator();
        _reader = new OmmReader();
    }

    // A schema-valid document whose value the data model refuses: ValidateFile reports the parse error naming the keyword
    // and its value (before: the data model's message, naming its constructor parameter)
    [Theory]
    [InlineData("MEAN_MOTION", "0")]
    [InlineData("SEMI_MAJOR_AXIS", "-7000")]
    [InlineData("OBJECT_NAME", "")]
    [InlineData("ORIGINATOR", "")]
    public void ValidateFile_SchemaValidKeywordOutOfRange_ReportsKeyword(string keyword, string value)
    {
        var xml = OmmReaderTests.OmmWithKeyword(keyword, value);

        NdmDocuments.WithTempFile(xml, file =>
        {
            var result = _validator.ValidateFile(file);
            Assert.False(result.IsValid);
            var error = Assert.Single(result.Errors);
            Assert.Contains(keyword, error.Message);
            Assert.Contains($"'{value}'", error.Message);
        });
    }

    #region Several messages (#679)

    [Fact]
    public void ValidateFile_NdmWithTwoOmm_IsInvalid()
    {
        NdmDocuments.WithTempFile(NdmDocuments.TwoOmm(), file =>
        {
            var result = _validator.ValidateFile(file);

            Assert.False(result.IsValid);
            var error = Assert.Single(result.Errors);
            Assert.Contains("2 OMM messages", error.Message);
        });
    }

    [Fact]
    public void ValidateFile_OmmWithTwoSegments_IsInvalid()
    {
        NdmDocuments.WithTempFile(NdmDocuments.TwoSegmentOmm(), file =>
        {
            var result = _validator.ValidateFile(file);

            // The schema rejects the second segment (third round of #668: the reader's "2 segment elements" before, reported
            // under the path "Parser" as "Failed to parse OMM: ...", the schema then checking no unqualified file)
            Assert.False(result.IsValid);
            var error = Assert.Single(result.Errors);
            Assert.Equal("OMM007", error.Code);
            Assert.Contains("'segment'", error.Message);
            Assert.DoesNotContain("Failed to parse", error.Message);
            Assert.StartsWith("Line ", error.Path);
        });
    }

    #endregion

    #region Standard forms (third round of #668)

    private static readonly string[] FormNames = { "unqualified-ndm", "unqualified-message", "qualified-ndm", "qualified-message" };

    public static TheoryData<string> Forms() => new(FormNames);

    public static TheoryData<string, string, string> FormsAndMutations()
    {
        // The mutation and a fragment of the error that names its element. The verdicts are those of lxml 6.1.3 against the
        // SANA NDM/XML 4.0.0 schemas (sanaregistry.org/files/ndmxml_unqualified/ for the unqualified forms, the qualified set
        // IO embeds for the qualified ones), which reject each mutation in each form
        var mutations = new (string Mutation, string Names)[]
        {
            ("ECCENTRICITY=-0.5", "ECCENTRICITY"), // nonNegativeDouble, ndmxml-4.0.0-omm-3.0.xsd
            ("remove OBJECT_NAME", "OBJECT_NAME"), // required in ommMetadata
            ("EPOCH=2026-DDDT05:00:55", "EPOCH"), // epochType pattern, ndmxml-4.0.0-common-4.0.xsd
            ("INCLINATION units=rad", "units"), // angleUnits: deg only
            ("FOO", "FOO"), // undeclared
            ("segment twice", "segment"), // ommBody holds one segment
            ("root foo", "foo") // no global declaration
        };
        var data = new TheoryData<string, string, string>();
        foreach (var form in FormNames)
        {
            foreach (var (mutation, names) in mutations)
            {
                data.Add(form, mutation, names);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(FormsAndMutations))]
    public void ValidateSchema_StandardFormRejectedBySana_IsInvalid(string form, string mutation, string names)
    {
        var xml = NdmDocuments.Mutated(NdmDocuments.InForm(System.IO.File.ReadAllText(NdmDocuments.IssOmmPath), "omm", form),
            "omm", mutation);

        var result = _validator.ValidateSchemaFromXml(xml);

        // Before: valid, with a warning per element (no declaration matched an unqualified root)
        Assert.False(result.IsValid, $"{form}, {mutation}: reported valid");
        Assert.Contains(result.Errors, e => e.Message.Contains(names, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void ValidateSchema_SpaceTrackOmmInStandardForm_IsValidWithoutWarning(string form)
    {
        foreach (var path in new[] { NdmDocuments.IssOmmPath, "CCSDS/H2ADEB.omm" })
        {
            var result = _validator.ValidateSchemaFromXml(NdmDocuments.InForm(System.IO.File.ReadAllText(path), "omm", form));

            // No warning: the schema ran on every element (before: valid, with a warning per element)
            Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
            Assert.Empty(result.Warnings);
        }
    }

    [Fact]
    public void ValidateSchema_SpaceTrackFiles_AreValidWithoutWarning()
    {
        foreach (var path in new[] { NdmDocuments.IssOmmPath, "CCSDS/H2ADEB.omm" })
        {
            var result = _validator.ValidateSchema(path);

            Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
            Assert.Empty(result.Warnings);
        }
    }

    [Fact]
    public void ValidateSchema_RootInAnotherNamespace_IsInvalid()
    {
        var xml = NdmDocuments.InForm(System.IO.File.ReadAllText(NdmDocuments.IssOmmPath), "omm", "unqualified-message")
            .Replace("<omm ", "<omm xmlns=\"urn:example:other\" ");

        var result = _validator.ValidateSchemaFromXml(xml);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Message.Contains("urn:example:other", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidateSchema_QualifiedRootOmm_KeepsItsVerdict()
    {
        // IO's form of a bare message, every element in the namespace: valid, its two-segment copy invalid, as before
        var valid = _validator.ValidateSchemaFromXml(NdmDocuments.QualifiedMessage(System.IO.File.ReadAllText(NdmDocuments.IssOmmPath), "omm"));
        Assert.True(valid.IsValid, string.Join("; ", valid.Errors.Select(e => e.Message)));
        var invalid = _validator.ValidateSchemaFromXml(NdmDocuments.QualifiedMessage(NdmDocuments.TwoSegmentOmm(), "omm"));
        Assert.False(invalid.IsValid);
    }

    [Fact]
    public void LoadFromString_StandardFormRejectedBySana_ThrowsValidationException()
    {
        // ECCENTRICITY -0.5 threw ArgumentOutOfRangeException from MeanElements, INCLINATION in rad loaded
        var issOmm = System.IO.File.ReadAllText(NdmDocuments.IssOmmPath);
        foreach (var mutation in new[] { "ECCENTRICITY=-0.5", "INCLINATION units=rad", "FOO", "root foo" })
        {
            var xml = NdmDocuments.Mutated(issOmm, "omm", mutation);

            var ex = Assert.Throws<OmmValidationException>(() => IO.Astrodynamics.Ccsds.Omm.Parse(xml));
            Assert.False(ex.ValidationResult.IsValid);
        }
    }

    // An <ndm> that the NDM/XML 4.0.0 master accepts but that holds no OMM: empty, or holding only an OPM (lxml 6.1.3 with
    // SANA's unqualified set accepts both). The reader finds no OMM in it, so it is not an OMM document (third round of #668:
    // valid with no issue before, Omm.LoadFromString throwing OmmParseException)
    [Theory]
    [InlineData(null)]
    [InlineData("unqualified-ndm")]
    [InlineData("qualified-ndm")]
    public void ValidateSchema_NdmWithoutOmm_IsInvalid(string? opmForm)
    {
        var xml = opmForm == null ? "<ndm/>" : NdmDocuments.InForm(OPM.OpmReaderTests.FullOpm().ToXml(), "opm", opmForm);
        var parse = Assert.Throws<OmmParseException>(() => _reader.ReadFromString(xml));
        Assert.Equal("Could not find OMM element in document.", parse.Message);

        var result = _validator.ValidateSchemaFromXml(xml);

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal("OMM007", error.Code);
        Assert.Contains("<omm>", error.Message);
        Assert.Empty(result.Warnings);
        var ex = Assert.Throws<OmmValidationException>(() => Omm.Parse(xml));
        Assert.Equal(error.Message, Assert.Single(ex.ValidationResult.Errors).Message);
        NdmDocuments.WithTempFile(xml, file => Assert.Contains(_validator.ValidateFile(file).Errors, e => e.Message == error.Message));
    }

    #endregion

    #region Valid OMM Tests

    [Fact]
    public void Validate_ValidH2ADEB_ReturnsValid()
    {
        var omm = _reader.ReadFromFile("CCSDS/H2ADEB.omm");

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.Equal(0, result.ErrorCount);
    }

    [Fact]
    public void Validate_ValidMinimalOMM_ReturnsValid()
    {
        var omm = CreateValidMinimalOmm();

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.Equal(0, result.ErrorCount);
    }

    [Fact]
    public void Validate_ValidTleOMM_ReturnsValid()
    {
        var omm = CreateValidTleOmm();

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.Equal(0, result.ErrorCount);
    }

    #endregion

    #region Physical Constraints Tests

    [Fact]
    public void Validate_HighEccentricity_ReturnsInfo()
    {
        // High eccentricity (0.95) is valid but worth noting
        var omm = CreateOmmWithMeanElements(eccentricity: 0.95);

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.Contains(result.Infos, i => i.Path == "Data.MeanElements.Eccentricity");
    }

    [Fact]
    public void Validate_PhysicalConstraintsDisabled_SkipsInfoMessages()
    {
        var validator = new OmmValidator { ValidatePhysicalConstraints = false };
        var omm = CreateOmmWithMeanElements(eccentricity: 0.95);

        var result = validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Infos, i => i.Path == "Data.MeanElements.Eccentricity");
    }

    #endregion

    #region Spacecraft Parameters Tests

    [Fact]
    public void Validate_UnusualDragCoefficient_ReturnsInfo()
    {
        var omm = CreateOmmWithSpacecraftParameters(dragCoeff: 5.0);

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.Contains(result.Infos, i => i.Path == "Data.SpacecraftParameters.DragCoeff");
    }

    [Fact]
    public void Validate_UnusualSolarRadCoeff_ReturnsInfo()
    {
        var omm = CreateOmmWithSpacecraftParameters(solarRadCoeff: 0.3);

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.Contains(result.Infos, i => i.Path == "Data.SpacecraftParameters.SolarRadCoeff");
    }

    [Fact]
    public void Validate_NormalSpacecraftParameters_NoInfo()
    {
        var omm = CreateOmmWithSpacecraftParameters(dragCoeff: 2.2, solarRadCoeff: 1.5);

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Infos, i => i.Path.Contains("SpacecraftParameters"));
    }

    #endregion

    #region Covariance Matrix Tests

    [Fact]
    public void Validate_MissingCovarianceRefFrame_ReturnsWarning()
    {
        var omm = CreateOmmWithCovariance(referenceFrame: null);

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w => w.Path == "Data.CovarianceMatrix.ReferenceFrame");
    }

    [Fact]
    public void Validate_CovarianceWithRefFrame_NoWarning()
    {
        var omm = CreateOmmWithCovariance(referenceFrame: "RTN");

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Warnings, w => w.Path == "Data.CovarianceMatrix.ReferenceFrame");
    }

    #endregion

    #region TLE Parameters Tests

    [Fact]
    public void Validate_UnusualBStar_ReturnsInfo()
    {
        var omm = CreateOmmWithTleParameters(bStar: 5.0);

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.Contains(result.Infos, i => i.Path == "Data.TleParameters.BStar");
    }

    [Fact]
    public void Validate_NormalBStar_NoInfo()
    {
        var omm = CreateOmmWithTleParameters(bStar: 0.0001);

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Infos, i => i.Path == "Data.TleParameters.BStar");
    }

    [Fact]
    public void Validate_TleRequirementsDisabled_SkipsTleValidation()
    {
        var validator = new OmmValidator { ValidateTleRequirements = false };
        var omm = CreateOmmWithTleParameters(bStar: 10.0); // unusual value

        var result = validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Infos, i => i.Path.Contains("TleParameters"));
    }

    [Fact]
    public void Validate_NonTemeFrameWithSgp4_ReturnsWarning()
    {
        var metadata = new OmmMetadata(
            objectName: "TEST SAT",
            objectId: "2020-001A",
            centerName: "EARTH",
            referenceFrame: "ICRF",
            timeSystem: "UTC",
            meanElementTheory: "SGP4");

        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.5,
            eccentricity: 0.001,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        var omm = new Omm(CcsdsHeader.CreateDefault(), metadata, new OmmData(meanElements));

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w => w.Path == "Metadata.ReferenceFrame");
    }

    [Fact]
    public void Validate_TemeFrameWithSgp4_NoWarning()
    {
        var metadata = new OmmMetadata(
            objectName: "TEST SAT",
            objectId: "2020-001A",
            centerName: "EARTH",
            referenceFrame: "TEME",
            timeSystem: "UTC",
            meanElementTheory: "SGP4");

        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.5,
            eccentricity: 0.001,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        var omm = new Omm(CcsdsHeader.CreateDefault(), metadata, new OmmData(meanElements));

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Warnings, w => w.Path == "Metadata.ReferenceFrame");
    }

    [Fact]
    public void Validate_NonUtcTimeSystemWithSgp4_ReturnsWarning()
    {
        var metadata = new OmmMetadata(
            objectName: "TEST SAT",
            objectId: "2020-001A",
            centerName: "EARTH",
            referenceFrame: "TEME",
            timeSystem: "TAI",  // Should be UTC for SGP4
            meanElementTheory: "SGP4");

        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.5,
            eccentricity: 0.001,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        var omm = new Omm(CcsdsHeader.CreateDefault(), metadata, new OmmData(meanElements));

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w => w.Path == "Metadata.TimeSystem");
    }

    [Fact]
    public void Validate_UtcTimeSystemWithSgp4_NoWarning()
    {
        var metadata = new OmmMetadata(
            objectName: "TEST SAT",
            objectId: "2020-001A",
            centerName: "EARTH",
            referenceFrame: "TEME",
            timeSystem: "UTC",
            meanElementTheory: "SGP4");

        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.5,
            eccentricity: 0.001,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        var omm = new Omm(CcsdsHeader.CreateDefault(), metadata, new OmmData(meanElements));

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Warnings, w => w.Path == "Metadata.TimeSystem");
    }

    [Fact]
    public void Validate_UnsupportedReferenceFrame_ReturnsWarning()
    {
        var metadata = new OmmMetadata(
            objectName: "TEST SAT",
            objectId: "2020-001A",
            centerName: "EARTH",
            referenceFrame: "RTN",  // Not supported by framework
            timeSystem: "UTC",
            meanElementTheory: "SGP4");

        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.5,
            eccentricity: 0.001,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        var omm = new Omm(CcsdsHeader.CreateDefault(), metadata, new OmmData(meanElements));

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);  // Warning, not error
        Assert.Contains(result.Warnings, w =>
            w.Path == "Metadata.ReferenceFrame" &&
            w.Message.Contains("not supported"));
    }

    [Fact]
    public void Validate_UnsupportedTimeSystem_ReturnsWarning()
    {
        var metadata = new OmmMetadata(
            objectName: "TEST SAT",
            objectId: "2020-001A",
            centerName: "EARTH",
            referenceFrame: "TEME",
            timeSystem: "UT1",  // Not supported by framework
            meanElementTheory: "SGP4");

        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.5,
            eccentricity: 0.001,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        var omm = new Omm(CcsdsHeader.CreateDefault(), metadata, new OmmData(meanElements));

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);  // Warning, not error
        Assert.Contains(result.Warnings, w =>
            w.Path == "Metadata.TimeSystem" &&
            w.Message.Contains("not supported"));
    }

    [Fact]
    public void Validate_UnsupportedMeanElementTheory_ReturnsWarning()
    {
        var metadata = new OmmMetadata(
            objectName: "TEST SAT",
            objectId: "2020-001A",
            centerName: "EARTH",
            referenceFrame: "TEME",
            timeSystem: "UTC",
            meanElementTheory: "DSST");  // Not supported by framework

        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.5,
            eccentricity: 0.001,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        var omm = new Omm(CcsdsHeader.CreateDefault(), metadata, new OmmData(meanElements));

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);  // Warning, not error
        Assert.Contains(result.Warnings, w =>
            w.Path == "Metadata.MeanElementTheory" &&
            w.Message.Contains("not supported"));
    }

    #endregion

    #region Header Validation Tests

    [Fact]
    public void Validate_ValidHeader_NoWarnings()
    {
        var header = new CcsdsHeader(DateTime.UtcNow, "TEST");
        var metadata = OmmMetadata.CreateForSgp4("TEST SAT", "2020-001A");
        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.5,
            eccentricity: 0.001,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        var omm = new Omm(header, metadata, new OmmData(meanElements));

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Warnings, w => w.Path == "Header.Originator");
        Assert.DoesNotContain(result.Warnings, w => w.Path == "Header.CreationDate");
    }

    [Fact]
    public void Validate_WarnOnMissingOptionalFieldsDisabled_SkipsWarnings()
    {
        var validator = new OmmValidator { WarnOnMissingOptionalFields = false };
        var omm = CreateOmmWithCovariance(referenceFrame: null); // Would normally warn

        var result = validator.Validate(omm);

        Assert.True(result.IsStrictlyValid);
        Assert.Empty(result.Warnings);
    }

    #endregion

    #region International Designator Tests

    [Fact]
    public void Validate_ValidInternationalDesignator_NoInfo()
    {
        var omm = CreateValidMinimalOmm();

        var result = _validator.Validate(omm);

        Assert.DoesNotContain(result.Infos, i => i.Path == "Metadata.ObjectId");
    }

    [Fact]
    public void Validate_InvalidInternationalDesignator_ReturnsInfo()
    {
        var metadata = OmmMetadata.CreateForSgp4("TEST SAT", "INVALID-ID");
        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.5,
            eccentricity: 0.001,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        var omm = new Omm(new CcsdsHeader(DateTime.UtcNow, "TEST"),
            metadata, new OmmData(meanElements));

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.Contains(result.Infos, i => i.Path == "Metadata.ObjectId");
    }

    // UNKNOWN, trimmed and in any letter case, is CCSDS's value for an unknown designator, which Tle.ToOmm writes for blank
    // columns 10-17 (#604) and Omm.ToTle reads back as them: no information message (#764; before, "does not match
    // standard international designator format")
    [Theory]
    [InlineData("UNKNOWN")]
    [InlineData("unknown")]
    [InlineData(" Unknown\t")]
    public void Validate_UnknownObjectId_NoInfo(string objectId)
    {
        var metadata = OmmMetadata.CreateForSgp4("TEST SAT", objectId);
        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: new DateTime(2024, 1, 15, 12, 0, 0, DateTimeKind.Utc),
            meanMotion: 15.5,
            eccentricity: 0.001,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);
        var omm = new Omm(new CcsdsHeader(DateTime.UtcNow, "TEST"), metadata, new OmmData(meanElements));

        var result = _validator.Validate(omm);

        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Infos, i => i.Path == "Metadata.ObjectId");
    }

    // A value that merely contains UNKNOWN is still reported
    [Theory]
    [InlineData("UNKNOWN-1")]
    [InlineData("NOT UNKNOWN")]
    public void Validate_ObjectIdOtherThanUnknown_ReturnsInfo(string objectId)
    {
        var metadata = OmmMetadata.CreateForSgp4("TEST SAT", objectId);
        var meanElements = MeanElements.CreateWithMeanMotion(new DateTime(2024, 1, 15, 12, 0, 0, DateTimeKind.Utc), 15.5,
            0.001, 51.6, 100.0, 200.0, 50.0);
        var omm = new Omm(new CcsdsHeader(DateTime.UtcNow, "TEST"), metadata, new OmmData(meanElements));

        Assert.Contains(_validator.Validate(omm).Infos, i => i.Path == "Metadata.ObjectId");
    }

    #endregion

    #region XSD Schema Validation Tests

    [Fact]
    public void ValidateSchema_ValidH2ADEB_ReturnsValid()
    {
        var result = _validator.ValidateSchema("CCSDS/H2ADEB.omm");

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(0, result.ErrorCount);
    }

    [Fact]
    public void ValidateFile_ValidH2ADEB_ReturnsValid()
    {
        var result = _validator.ValidateFile("CCSDS/H2ADEB.omm");

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    [Fact]
    public void ValidateSchema_NonExistentFile_ReturnsError()
    {
        var result = _validator.ValidateSchema("nonexistent.omm");

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Message.Contains("not found"));
    }

    [Fact]
    public void ValidateSchemaFromXml_InvalidXml_ReturnsError()
    {
        var invalidXml = "<invalid>not valid xml</invalid";

        var result = _validator.ValidateSchemaFromXml(invalidXml);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void ValidateSchemaFromXml_ValidOmmStructure_Validates()
    {
        // Read H2ADEB.omm as a string and validate
        var xmlContent = System.IO.File.ReadAllText("CCSDS/H2ADEB.omm");

        var result = _validator.ValidateSchemaFromXml(xmlContent);

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    [Fact]
    public void ValidateSchemaFromXml_MissingRequiredElement_ReturnsError()
    {
        // OMM without required OBJECT_NAME element
        var invalidOmm = @"<?xml version=""1.0"" encoding=""UTF-8""?>
<omm xmlns=""urn:ccsds:schema:ndmxml"" id=""CCSDS_OMM_VERS"" version=""3.0"">
    <header>
        <CREATION_DATE>2024-01-01T00:00:00Z</CREATION_DATE>
        <ORIGINATOR>TEST</ORIGINATOR>
    </header>
    <body>
        <segment>
            <metadata>
                <OBJECT_ID>2020-001A</OBJECT_ID>
                <CENTER_NAME>EARTH</CENTER_NAME>
                <REF_FRAME>TEME</REF_FRAME>
                <TIME_SYSTEM>UTC</TIME_SYSTEM>
                <MEAN_ELEMENT_THEORY>SGP4</MEAN_ELEMENT_THEORY>
            </metadata>
            <data>
                <meanElements>
                    <EPOCH>2024-01-01T00:00:00Z</EPOCH>
                    <MEAN_MOTION units=""rev/day"">15.5</MEAN_MOTION>
                    <ECCENTRICITY>0.001</ECCENTRICITY>
                    <INCLINATION units=""deg"">51.6</INCLINATION>
                    <RA_OF_ASC_NODE units=""deg"">100.0</RA_OF_ASC_NODE>
                    <ARG_OF_PERICENTER units=""deg"">200.0</ARG_OF_PERICENTER>
                    <MEAN_ANOMALY units=""deg"">50.0</MEAN_ANOMALY>
                </meanElements>
            </data>
        </segment>
    </body>
</omm>";

        var result = _validator.ValidateSchemaFromXml(invalidOmm);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Message.Contains("OBJECT_NAME"));
    }

    #endregion

    #region Result Class Tests

    [Fact]
    public void OmmValidationResult_Success_ReturnsEmptyResult()
    {
        var result = OmmValidationResult.Success();

        Assert.True(result.IsValid);
        Assert.True(result.IsStrictlyValid);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void OmmValidationResult_Failure_ReturnsResultWithError()
    {
        var result = OmmValidationResult.Failure("CODE", "Message", "Path");

        Assert.False(result.IsValid);
        Assert.Single(result.Errors);
        Assert.Equal("CODE", result.Errors.First().Code);
    }

    [Fact]
    public void OmmValidationError_ToString_FormatsCorrectly()
    {
        var error = OmmValidationError.Error("OMM001", "Test message", "Test.Path");

        var str = error.ToString();

        Assert.Contains("Error", str);
        Assert.Contains("OMM001", str);
        Assert.Contains("Test message", str);
        Assert.Contains("Test.Path", str);
    }

    [Fact]
    public void OmmValidationResult_ToString_ReportsStatus()
    {
        var result = new OmmValidationResult();
        Assert.Contains("passed", result.ToString());

        result.AddWarning("W1", "Warning", "Path");
        Assert.Contains("warning", result.ToString());

        result.AddError("E1", "Error", "Path");
        Assert.Contains("failed", result.ToString());
    }

    [Fact]
    public void OmmValidationResult_IsStrictlyValid_FalseWithWarnings()
    {
        var result = new OmmValidationResult();
        Assert.True(result.IsStrictlyValid);

        result.AddWarning("W1", "Warning", "Path");
        Assert.True(result.IsValid);
        Assert.False(result.IsStrictlyValid);
    }

    [Fact]
    public void OmmValidationError_FactoryMethods_CreateCorrectSeverity()
    {
        var error = OmmValidationError.Error("E1", "Error", "Path");
        Assert.Equal(OmmValidationSeverity.Error, error.Severity);

        var warning = OmmValidationError.Warning("W1", "Warning", "Path");
        Assert.Equal(OmmValidationSeverity.Warning, warning.Severity);

        var info = OmmValidationError.Info("I1", "Info", "Path");
        Assert.Equal(OmmValidationSeverity.Info, info.Severity);
    }

    #endregion

    #region Helper Methods

    private static Omm CreateValidMinimalOmm()
    {
        var header = new CcsdsHeader(DateTime.UtcNow, "TEST");
        var metadata = OmmMetadata.CreateForSgp4("TEST SAT", "2020-001A");
        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.5,
            eccentricity: 0.001,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        return new Omm(header, metadata, new OmmData(meanElements));
    }

    private static Omm CreateValidTleOmm()
    {
        var header = new CcsdsHeader(DateTime.UtcNow, "18 SPCS");
        var metadata = OmmMetadata.CreateForSgp4("ISS (ZARYA)", "1998-067A");
        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.49,
            eccentricity: 0.0007,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        var tleParams = TleParameters.CreateWithBStarAndDDot(
            bStar: 0.0001,
            meanMotionDot: 0.00001,
            meanMotionDDot: 0.0,
            ephemerisType: 0,
            classificationType: "U",
            noradCatalogId: 25544,
            elementSetNumber: 999,
            revolutionNumberAtEpoch: 50000);

        return new Omm(header, metadata, new OmmData(meanElements, tleParameters: tleParams));
    }

    private static Omm CreateOmmWithMeanElements(double eccentricity = 0.001)
    {
        var header = new CcsdsHeader(DateTime.UtcNow, "TEST");
        var metadata = OmmMetadata.CreateForSgp4("TEST SAT", "2020-001A");
        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.5,
            eccentricity: eccentricity,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        return new Omm(header, metadata, new OmmData(meanElements));
    }

    private static Omm CreateOmmWithSpacecraftParameters(
        double? mass = 1000,
        double? solarRadArea = 10,
        double? solarRadCoeff = 1.5,
        double? dragArea = 10,
        double? dragCoeff = 2.2)
    {
        var header = new CcsdsHeader(DateTime.UtcNow, "TEST");
        var metadata = OmmMetadata.CreateForSgp4("TEST SAT", "2020-001A");
        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.5,
            eccentricity: 0.001,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        var spacecraft = new SpacecraftParameters(mass, solarRadArea, solarRadCoeff, dragArea, dragCoeff);

        return new Omm(header, metadata, new OmmData(meanElements, spacecraftParameters: spacecraft));
    }

    private static Omm CreateOmmWithCovariance(string referenceFrame = null, double cxX = 1.0)
    {
        var header = new CcsdsHeader(DateTime.UtcNow, "TEST");
        var metadata = OmmMetadata.CreateForSgp4("TEST SAT", "2020-001A");
        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.5,
            eccentricity: 0.001,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        var covariance = new CovarianceMatrix(
            referenceFrame: referenceFrame,
            cxX: cxX, cyX: 0, cyY: 1.0,
            czX: 0, czY: 0, czZ: 1.0,
            cxDotX: 0, cxDotY: 0, cxDotZ: 0, cxDotXDot: 0.001,
            cyDotX: 0, cyDotY: 0, cyDotZ: 0, cyDotXDot: 0, cyDotYDot: 0.001,
            czDotX: 0, czDotY: 0, czDotZ: 0, czDotXDot: 0, czDotYDot: 0, czDotZDot: 0.001);

        return new Omm(header, metadata, new OmmData(meanElements, covarianceMatrix: covariance));
    }

    private static Omm CreateOmmWithTleParameters(double bStar = 0.0001)
    {
        var header = new CcsdsHeader(DateTime.UtcNow, "TEST");
        var metadata = OmmMetadata.CreateForSgp4("TEST SAT", "2020-001A");
        var meanElements = MeanElements.CreateWithMeanMotion(
            epoch: DateTime.UtcNow,
            meanMotion: 15.5,
            eccentricity: 0.001,
            inclination: 51.6,
            raan: 100.0,
            argOfPericenter: 200.0,
            meanAnomaly: 50.0);

        var tleParams = TleParameters.CreateWithBStarAndDDot(
            bStar: bStar,
            meanMotionDot: 0.00001,
            meanMotionDDot: 0.0,
            ephemerisType: 0,
            classificationType: "U",
            noradCatalogId: 25544,
            elementSetNumber: 999,
            revolutionNumberAtEpoch: 50000);

        return new Omm(header, metadata, new OmmData(meanElements, tleParameters: tleParams));
    }

    #endregion

    #region Ranges of NDM/XML 4.0.0 and non-finite values (#708)

    private static CovarianceMatrix CovarianceWithVariance(string term, double value)
    {
        double V(string name) => name == term ? value : 1.0e-6;
        return new CovarianceMatrix(
            V("CX_X"), 0, V("CY_Y"),
            0, 0, V("CZ_Z"),
            0, 0, 0, V("CX_DOT_X_DOT"),
            0, 0, 0, 0, V("CY_DOT_Y_DOT"),
            0, 0, 0, 0, 0, V("CZ_DOT_Z_DOT"), "TEME");
    }

    [Theory]
    [InlineData("CX_X", "CxX")]
    [InlineData("CY_Y", "CyY")]
    [InlineData("CZ_Z", "CzZ")]
    [InlineData("CX_DOT_X_DOT", "CxDotXDot")]
    [InlineData("CY_DOT_Y_DOT", "CyDotYDot")]
    [InlineData("CZ_DOT_Z_DOT", "CzDotZDot")]
    public void Validate_NegativeVariance_ReportsError(string keyword, string property)
    {
        // A variance is non-negative. The covariance constructors refuse a non-finite term (#717; a NaN variance, reported
        // invalid since #708, no longer builds) but take a negative one, so the validator is the check of its sign
        var read = _reader.ReadFromString(OmmReaderTests.KeywordBaseOmm());
        var data = read.Data;
        var omm = new Omm(read.Header, read.Metadata, new OmmData(data.MeanElements, data.SpacecraftParameters,
            data.TleParameters, CovarianceWithVariance(keyword, -1.0e-6), data.UserDefinedParameters, data.Comments));

        var error = Assert.Single(_validator.Validate(omm).Errors);
        Assert.Equal("OMM002", error.Code);
        Assert.Equal($"Data.CovarianceMatrix.{property}", error.Path);
        Assert.Contains(keyword, error.Message);

        // A finite non-negative variance is still valid
        var finite = new Omm(read.Header, read.Metadata, new OmmData(data.MeanElements, data.SpacecraftParameters,
            data.TleParameters, CovarianceWithVariance(keyword, 0.0), data.UserDefinedParameters, data.Comments));
        Assert.Empty(_validator.Validate(finite).Errors);
    }

    [Theory]
    [InlineData("RA_OF_ASC_NODE", "-360")]
    [InlineData("RA_OF_ASC_NODE", "-10")]
    [InlineData("RA_OF_ASC_NODE", "-0")]
    [InlineData("ARG_OF_PERICENTER", "-360")]
    [InlineData("ARG_OF_PERICENTER", "-10")]
    [InlineData("ARG_OF_PERICENTER", "-0")]
    [InlineData("MEAN_ANOMALY", "-360")]
    [InlineData("MEAN_ANOMALY", "-10")]
    [InlineData("MEAN_ANOMALY", "-0")]
    public void Validate_NegativeAngleInSchemaRange_NoError(string keyword, string value)
    {
        // angleRange of ndmxml-4.0.0-common-4.0.xsd is [-360, 360) (minInclusive -360.0, maxExclusive 360.0), the range of
        // MeanElements too; the schema, the oracle, accepts the document. Before: the default content validation refused
        // [-360, 0) ("must be 0-360 degrees"), so the default LoadFromString threw OmmValidationException
        var xml = OmmReaderTests.OmmWithKeyword(keyword, value);
        Assert.True(_validator.ValidateSchemaFromXml(xml).IsValid);

        var omm = Omm.Parse(xml);
        double expected = double.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        double actual = keyword switch
        {
            "RA_OF_ASC_NODE" => omm.Data.MeanElements.RightAscensionOfAscendingNode,
            "ARG_OF_PERICENTER" => omm.Data.MeanElements.ArgumentOfPericenter,
            _ => omm.Data.MeanElements.MeanAnomaly
        };
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));
        Assert.Empty(_validator.Validate(omm).Errors);
        NdmDocuments.WithTempFile(xml, file => Assert.True(_validator.ValidateFile(file).IsValid));
    }

    [Fact]
    public void Validate_MassZero_NoError()
    {
        // massType of ndmxml-4.0.0-common-4.0.xsd extends nonNegativeDouble (minInclusive 0.0), and SpacecraftParameters
        // accepts 0; the schema, the oracle, accepts the document. Before: the default content validation refused it
        // ("MASS must be positive"), so the default LoadFromString threw OmmValidationException
        var xml = OmmReaderTests.OmmWithKeyword("MASS", "0");
        Assert.True(_validator.ValidateSchemaFromXml(xml).IsValid);

        var omm = Omm.Parse(xml);
        Assert.Equal(0.0, omm.Data.SpacecraftParameters.Mass);
        Assert.Empty(_validator.Validate(omm).Errors);
        NdmDocuments.WithTempFile(xml, file => Assert.True(_validator.ValidateFile(file).IsValid));
    }

    [Fact]
    public void Validate_NegativeMass_StillReportsError()
    {
        // A negative mass cannot reach the validator through SpacecraftParameters; its check stays for a mass below 0,
        // which the reader of a document refuses first (the schema rejects it)
        var xml = OmmReaderTests.OmmWithKeyword("MASS", "-1");
        Assert.False(_validator.ValidateSchemaFromXml(xml).IsValid);
        Assert.Throws<OmmValidationException>(() => Omm.Parse(xml));
    }

    #endregion
}
