// Copyright 2023. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Text;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS.OMM
{
    public class OmmTests
    {
        private readonly DateTime _testEpoch = new DateTime(2024, 1, 15, 12, 0, 0, DateTimeKind.Utc);

        public OmmTests()
        {
            TestKernels.EnsureSolarSystem();
        }

        [Fact]
        public void Constructor_Succeeds()
        {
            var header = CcsdsHeader.CreateDefault();
            var metadata = OmmMetadata.CreateForSgp4("ISS", "1998-067A");
            var meanElements = MeanElements.CreateWithMeanMotion(
                _testEpoch, 15.5, 0.0001, 51.6, 120.0, 90.0, 45.0);
            var data = OmmData.CreateMinimal(meanElements);

            var omm = new Omm(header, metadata, data);

            Assert.Equal(header, omm.Header);
            Assert.Equal(metadata, omm.Metadata);
            Assert.Equal(data, omm.Data);
        }

        [Fact]
        public void Constructor_NullHeader_ThrowsArgumentNullException()
        {
            var metadata = OmmMetadata.CreateForSgp4("ISS", "1998-067A");
            var data = OmmData.CreateMinimal(MeanElements.CreateWithMeanMotion(
                _testEpoch, 15.5, 0.0001, 51.6, 120.0, 90.0, 45.0));

            Assert.Throws<ArgumentNullException>(() => new Omm(null, metadata, data));
        }

        [Fact]
        public void Constructor_NullMetadata_ThrowsArgumentNullException()
        {
            var header = CcsdsHeader.CreateDefault();
            var data = OmmData.CreateMinimal(MeanElements.CreateWithMeanMotion(
                _testEpoch, 15.5, 0.0001, 51.6, 120.0, 90.0, 45.0));

            Assert.Throws<ArgumentNullException>(() => new Omm(header, null, data));
        }

        [Fact]
        public void Constructor_NullData_ThrowsArgumentNullException()
        {
            var header = CcsdsHeader.CreateDefault();
            var metadata = OmmMetadata.CreateForSgp4("ISS", "1998-067A");

            Assert.Throws<ArgumentNullException>(() => new Omm(header, metadata, null));
        }

        [Fact]
        public void Version_IsCorrect()
        {
            Assert.Equal("3.0", Omm.Version);
        }

        [Fact]
        public void FormatId_IsCorrect()
        {
            Assert.Equal("CCSDS_OMM_VERS", Omm.FormatId);
        }

        [Fact]
        public void ObjectName_ReturnsMetadataObjectName()
        {
            var omm = CreateMinimalOmm("ISS (ZARYA)", "1998-067A");

            Assert.Equal("ISS (ZARYA)", omm.ObjectName);
        }

        [Fact]
        public void ObjectId_ReturnsMetadataObjectId()
        {
            var omm = CreateMinimalOmm("ISS", "1998-067A");

            Assert.Equal("1998-067A", omm.ObjectId);
        }

        [Fact]
        public void Epoch_ReturnsDataEpoch()
        {
            var omm = CreateMinimalOmm("ISS", "1998-067A");

            Assert.Equal(_testEpoch, omm.Epoch);
        }

        [Fact]
        public void IsTleCompatible_WithTleParameters_ReturnsTrue()
        {
            var omm = Omm.CreateForTle(
                "ISS", "1998-067A", _testEpoch,
                meanMotion: 15.5,
                eccentricity: 0.0001,
                inclination: 51.6,
                raan: 120.0,
                argOfPericenter: 90.0,
                meanAnomaly: 45.0,
                bStar: 0.0001,
                meanMotionDot: 0.00001,
                meanMotionDDot: 0.000001);

            Assert.True(omm.IsTleCompatible);
        }

        [Fact]
        public void IsTleCompatible_WithoutTleParameters_ReturnsFalse()
        {
            var omm = CreateMinimalOmm("ISS", "1998-067A");

            Assert.False(omm.IsTleCompatible);
        }

        [Fact]
        public void HasCovariance_WithCovariance_ReturnsTrue()
        {
            var header = CcsdsHeader.CreateDefault();
            var metadata = OmmMetadata.CreateForSgp4("ISS", "1998-067A");
            var meanElements = MeanElements.CreateWithMeanMotion(
                _testEpoch, 15.5, 0.0001, 51.6, 120.0, 90.0, 45.0);
            var covariance = CreateDiagonalCovariance();
            var data = new OmmData(meanElements, covarianceMatrix: covariance);

            var omm = new Omm(header, metadata, data);

            Assert.True(omm.HasCovariance);
        }

        [Fact]
        public void HasCovariance_WithoutCovariance_ReturnsFalse()
        {
            var omm = CreateMinimalOmm("ISS", "1998-067A");

            Assert.False(omm.HasCovariance);
        }

        [Fact]
        public void CreateForTle_FactoryMethod_CreatesValidOmm()
        {
            var omm = Omm.CreateForTle(
                objectName: "ISS (ZARYA)",
                objectId: "1998-067A",
                epoch: _testEpoch,
                meanMotion: 15.49309423,
                eccentricity: 0.0000493,
                inclination: 51.6423,
                raan: 353.0312,
                argOfPericenter: 320.8755,
                meanAnomaly: 39.2360,
                bStar: 0.0001027,
                meanMotionDot: 0.00016717,
                meanMotionDDot: 0.0,
                noradCatalogId: 25544,
                elementSetNumber: 999,
                revolutionNumber: 25703,
                originator: "USSPACECOM");

            Assert.Equal("ISS (ZARYA)", omm.ObjectName);
            Assert.Equal("1998-067A", omm.ObjectId);
            Assert.Equal(_testEpoch, omm.Epoch);
            Assert.True(omm.IsTleCompatible);
            Assert.Equal("USSPACECOM", omm.Header.Originator);
            Assert.Equal("TEME", omm.Metadata.ReferenceFrame);
            Assert.Equal("SGP4", omm.Metadata.MeanElementTheory);

            Assert.Equal(15.49309423, omm.Data.MeanElements.MeanMotion);
            Assert.Equal(0.0000493, omm.Data.MeanElements.Eccentricity);
            Assert.Equal(0.0001027, omm.Data.TleParameters.BStar);
            Assert.Equal(25544, omm.Data.TleParameters.NoradCatalogId);
        }

        [Fact]
        public void CreateForTle_WithNullOriginator_UsesDefaultHeader()
        {
            var omm = Omm.CreateForTle(
                "ISS", "1998-067A", _testEpoch,
                15.5, 0.0001, 51.6, 120.0, 90.0, 45.0,
                0.0001, 0.00001, 0.0);

            Assert.Equal("IO.Astrodynamics", omm.Header.Originator);
        }

        [Fact]
        public void CreateMinimal_FactoryMethod_CreatesValidOmm()
        {
            var meanElements = MeanElements.CreateWithSemiMajorAxis(
                _testEpoch, 7000.0, 0.001, 51.6, 120.0, 90.0, 45.0);

            var omm = Omm.CreateMinimal(
                objectName: "TEST SAT",
                objectId: "2024-001A",
                centerName: "EARTH",
                referenceFrame: "ICRF",
                timeSystem: "TDB",
                meanElementTheory: "DSST",
                meanElements: meanElements,
                originator: "TEST ORG");

            Assert.Equal("TEST SAT", omm.ObjectName);
            Assert.Equal("2024-001A", omm.ObjectId);
            Assert.Equal(_testEpoch, omm.Epoch);
            Assert.False(omm.IsTleCompatible);
            Assert.Equal("TEST ORG", omm.Header.Originator);
            Assert.Equal("ICRF", omm.Metadata.ReferenceFrame);
            Assert.Equal("DSST", omm.Metadata.MeanElementTheory);
            Assert.Equal(7000.0, omm.Data.MeanElements.SemiMajorAxis);
        }

        [Fact]
        public void ToString_ContainsRelevantInfo()
        {
            var omm = CreateMinimalOmm("ISS (ZARYA)", "1998-067A");
            var result = omm.ToString();

            Assert.Contains("OMM", result);
            Assert.Contains("ISS", result);
            Assert.Contains("1998-067A", result);
        }

        [Fact]
        public void ToString_WithTle_ContainsTleMarker()
        {
            var omm = Omm.CreateForTle(
                "ISS", "1998-067A", _testEpoch,
                15.5, 0.0001, 51.6, 120.0, 90.0, 45.0,
                0.0001, 0.00001, 0.0);

            var result = omm.ToString();

            Assert.Contains("TLE", result);
        }

        private Omm CreateMinimalOmm(string objectName, string objectId)
        {
            var header = CcsdsHeader.CreateDefault();
            var metadata = OmmMetadata.CreateForSgp4(objectName, objectId);
            var meanElements = MeanElements.CreateWithMeanMotion(
                _testEpoch, 15.5, 0.0001, 51.6, 120.0, 90.0, 45.0);
            var data = OmmData.CreateMinimal(meanElements);
            return new Omm(header, metadata, data);
        }

        private static CovarianceMatrix CreateDiagonalCovariance()
        {
            return new CovarianceMatrix(
                cxX: 1.0,
                cyX: 0.0, cyY: 1.0,
                czX: 0.0, czY: 0.0, czZ: 1.0,
                cxDotX: 0.0, cxDotY: 0.0, cxDotZ: 0.0, cxDotXDot: 0.001,
                cyDotX: 0.0, cyDotY: 0.0, cyDotZ: 0.0, cyDotXDot: 0.0, cyDotYDot: 0.001,
                czDotX: 0.0, czDotY: 0.0, czDotZ: 0.0, czDotXDot: 0.0, czDotYDot: 0.0, czDotZDot: 0.001);
        }

        #region Factory Methods (Load) Tests

        private const string IssOmmPath = "CCSDS/iss.omm";

        [Fact]
        public void LoadFromFile_ValidOmm_ReturnsOmm()
        {
            var omm = Omm.Load(IssOmmPath, new CcsdsReadOptions { ValidateSchema = false });

            Assert.NotNull(omm);
            Assert.Equal("ISS (ZARYA)", omm.ObjectName);
            Assert.Equal("1998-067A", omm.ObjectId);
            Assert.Equal("EARTH", omm.Metadata.CenterName);
            Assert.Equal("TEME", omm.Metadata.ReferenceFrame);
            Assert.Equal("SGP4", omm.Metadata.MeanElementTheory);
            Assert.True(omm.IsTleCompatible);
        }

        [Fact]
        public void LoadFromFile_ValidOmm_ParsesMeanElements()
        {
            var omm = Omm.Load(IssOmmPath, new CcsdsReadOptions { ValidateSchema = false });

            Assert.Equal(15.49269250, omm.Data.MeanElements.MeanMotion.Value, 6);
            Assert.Equal(0.00077414, omm.Data.MeanElements.Eccentricity, 8);
            Assert.Equal(51.6330, omm.Data.MeanElements.Inclination, 4);
            Assert.Equal(346.6801, omm.Data.MeanElements.RightAscensionOfAscendingNode, 4);
            Assert.Equal(12.6584, omm.Data.MeanElements.ArgumentOfPericenter, 4);
            Assert.Equal(347.4598, omm.Data.MeanElements.MeanAnomaly, 4);
        }

        [Fact]
        public void LoadFromFile_ValidOmm_ParsesTleParameters()
        {
            var omm = Omm.Load(IssOmmPath, new CcsdsReadOptions { ValidateSchema = false });

            Assert.NotNull(omm.Data.TleParameters);
            Assert.Equal(25544, omm.Data.TleParameters.NoradCatalogId);
            Assert.Equal(999, omm.Data.TleParameters.ElementSetNumber);
            Assert.Equal(54773, omm.Data.TleParameters.RevolutionNumberAtEpoch);
            Assert.Equal(0.00016698581, omm.Data.TleParameters.BStar.Value, 10);
            Assert.Equal(0.00008852, omm.Data.TleParameters.MeanMotionDot, 8);
            Assert.Equal("U", omm.Data.TleParameters.ClassificationType);
        }

        [Fact]
        public void LoadFromString_ValidXml_ReturnsOmm()
        {
            var xml = File.ReadAllText(IssOmmPath);
            var omm = Omm.Parse(xml, new CcsdsReadOptions { ValidateSchema = false });

            Assert.NotNull(omm);
            Assert.Equal("ISS (ZARYA)", omm.ObjectName);
            Assert.Equal("1998-067A", omm.ObjectId);
        }

        [Fact]
        public void LoadFromString_NullXml_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => Omm.Parse((string)null));
        }

        [Fact]
        public void Parse_EmptyXml_ThrowsParseException()
        {
            // Before 11.0.0 ArgumentNullException: a blank text is a text that holds no OMM (R22 of #668)
            Assert.Throws<OmmParseException>(() => Omm.Parse(""));
        }

        [Fact]
        public void LoadFromString_InvalidXml_ThrowsException()
        {
            // XML with wrong root element - fails during parsing
            var invalidXml = @"<?xml version=""1.0"" encoding=""UTF-8""?>
<wrong xmlns=""urn:ccsds:schema:ndmxml"">
  <header><CREATION_DATE>2024-01-15T12:00:00</CREATION_DATE></header>
</wrong>";

            // Should throw either OmmValidationException (schema validation) or InvalidOperationException (parsing)
            Assert.ThrowsAny<Exception>(() =>
                Omm.Parse(invalidXml));
        }

        [Fact]
        public void LoadFromString_MalformedXml_ThrowsException()
        {
            // Malformed XML that will fail parsing
            var malformedXml = @"<?xml version=""1.0""?><omm><unclosed>";

            Assert.ThrowsAny<Exception>(() =>
                Omm.Parse(malformedXml, new CcsdsReadOptions { ValidateSchema = false }));
        }

        [Fact]
        public void LoadFromString_SkipSchemaValidation_Succeeds()
        {
            var xml = File.ReadAllText(IssOmmPath);
            var omm = Omm.Parse(xml, new CcsdsReadOptions { ValidateSchema = false });

            Assert.NotNull(omm);
            Assert.Equal("ISS (ZARYA)", omm.ObjectName);
        }

        [Fact]
        public void LoadFromString_SkipContentValidation_Succeeds()
        {
            var xml = File.ReadAllText(IssOmmPath);
            var omm = Omm.Parse(xml, new CcsdsReadOptions { ValidateSchema = false, ValidateContent = false });

            Assert.NotNull(omm);
        }

        [Fact]
        public void LoadFromStream_ValidStream_ReturnsOmm()
        {
            using var stream = File.OpenRead(IssOmmPath);
            var omm = Omm.Parse(new StreamReader(stream), new CcsdsReadOptions { ValidateSchema = false });

            Assert.NotNull(omm);
            Assert.Equal("ISS (ZARYA)", omm.ObjectName);
        }

        [Fact]
        public void LoadFromStream_NullStream_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => Omm.Parse((TextReader)null));
        }

        [Fact]
        public void LoadFromFile_FileNotFound_ThrowsFileNotFoundException()
        {
            Assert.Throws<FileNotFoundException>(() =>
                Omm.Load("/nonexistent/path/omm.xml"));
        }

        [Fact]
        public void LoadFromFile_NullPath_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => Omm.Load(null));
        }

        [Fact]
        public void TryLoadFromFile_FileNotFound_ReturnsFalse()
        {
            var result = Omm.TryLoad("/nonexistent/path/omm.xml", out var omm);

            Assert.False(result);
            Assert.Null(omm);
        }

        [Fact]
        public void TryLoadFromFile_ValidFile_ReturnsTrue()
        {
            var result = Omm.TryLoad(IssOmmPath, out var omm, new CcsdsReadOptions { ValidateSchema = false });

            Assert.True(result);
            Assert.NotNull(omm);
            Assert.Equal("ISS (ZARYA)", omm.ObjectName);
        }

        [Fact]
        public void LoadFromFile_RealOmm_ValidatesSuccessfully()
        {
            var omm = Omm.Load(IssOmmPath, new CcsdsReadOptions { ValidateSchema = false });

            Assert.True(omm.IsValid());
            Assert.True(omm.Validate().IsStrictlyValid);
        }

        #endregion

        #region Instance Methods (Save/Validate) Tests

        [Fact]
        public void ToXml_ReturnsValidXml()
        {
            var omm = CreateMinimalOmm("ISS", "1998-067A");

            var xml = omm.ToXml();

            Assert.NotNull(xml);
            Assert.Contains("<OBJECT_NAME>ISS</OBJECT_NAME>", xml);
            Assert.Contains("<OBJECT_ID>1998-067A</OBJECT_ID>", xml);
            Assert.Contains("CCSDS_OMM_VERS", xml);
        }

        [Fact]
        public void Validate_ValidOmm_ReturnsSuccessResult()
        {
            var omm = CreateMinimalOmm("ISS", "1998-067A");

            var result = omm.Validate();

            Assert.True(result.IsValid);
        }

        [Fact]
        public void IsValid_ValidOmm_ReturnsTrue()
        {
            var omm = CreateMinimalOmm("ISS", "1998-067A");

            Assert.True(omm.IsValid());
        }

        [Fact]
        public void SaveToStream_ValidOmm_WritesXml()
        {
            var omm = CreateMinimalOmm("ISS", "1998-067A");
            using var stream = new MemoryStream();

            omm.Save(stream);

            stream.Position = 0;
            using var reader = new StreamReader(stream);
            var xml = reader.ReadToEnd();

            Assert.Contains("<OBJECT_NAME>ISS</OBJECT_NAME>", xml);
        }

        [Fact]
        public void SaveToStream_NullStream_ThrowsArgumentNullException()
        {
            var omm = CreateMinimalOmm("ISS", "1998-067A");

            Assert.Throws<ArgumentNullException>(() => omm.Save((Stream)null));
        }

        [Fact]
        public void SaveToFile_NullPath_ThrowsArgumentNullException()
        {
            var omm = CreateMinimalOmm("ISS", "1998-067A");

            Assert.Throws<ArgumentNullException>(() => omm.Save((string)null));
        }

        [Fact]
        public void RoundTrip_CreateAndLoad_PreservesData()
        {
            var original = Omm.CreateForTle(
                objectName: "ISS (ZARYA)",
                objectId: "1998-067A",
                epoch: _testEpoch,
                meanMotion: 15.49309423,
                eccentricity: 0.0000493,
                inclination: 51.6423,
                raan: 353.0312,
                argOfPericenter: 320.8755,
                meanAnomaly: 39.2360,
                bStar: 0.0001027,
                meanMotionDot: 0.00016717,
                meanMotionDDot: 0.0,
                noradCatalogId: 25544);

            var xml = original.ToXml();
            // Skip schema validation - schema validator has encoding issues with string content
            var loaded = Omm.Parse(xml, new CcsdsReadOptions { ValidateSchema = false });

            Assert.Equal(original.ObjectName, loaded.ObjectName);
            Assert.Equal(original.ObjectId, loaded.ObjectId);
            Assert.Equal(original.Data.MeanElements.MeanMotion.Value, loaded.Data.MeanElements.MeanMotion.Value, 6);
            Assert.Equal(original.Data.MeanElements.Eccentricity, loaded.Data.MeanElements.Eccentricity, 7);
            Assert.Equal(original.Data.MeanElements.Inclination, loaded.Data.MeanElements.Inclination, 4);
        }

        [Fact]
        public void RoundTrip_LoadFileAndRewrite_PreservesData()
        {
            // Load real OMM file
            var original = Omm.Load(IssOmmPath, new CcsdsReadOptions { ValidateSchema = false });

            // Convert to XML and reload
            var xml = original.ToXml();
            var reloaded = Omm.Parse(xml, new CcsdsReadOptions { ValidateSchema = false });

            // Verify key data preserved
            Assert.Equal(original.ObjectName, reloaded.ObjectName);
            Assert.Equal(original.ObjectId, reloaded.ObjectId);
            Assert.Equal(original.Data.MeanElements.MeanMotion.Value, reloaded.Data.MeanElements.MeanMotion.Value, 6);
            Assert.Equal(original.Data.MeanElements.Eccentricity, reloaded.Data.MeanElements.Eccentricity, 8);
            Assert.Equal(original.Data.TleParameters.NoradCatalogId, reloaded.Data.TleParameters.NoradCatalogId);
            Assert.Equal(original.Data.TleParameters.BStar.Value, reloaded.Data.TleParameters.BStar.Value, 10);
        }

        #endregion

        #region OmmValidationException Tests

        [Fact]
        public void OmmValidationException_ContainsValidationResult()
        {
            var result = new OmmValidationResult();
            result.AddError("TEST_ERROR", "Test error message", "Test.Path");

            var ex = new OmmValidationException("Validation failed", result);

            Assert.NotNull(ex.ValidationResult);
            Assert.Same(result, ex.ValidationResult);
            Assert.Contains("Validation failed", ex.Message);
            Assert.Contains("Test error message", ex.Message);
        }

        [Fact]
        public void OmmValidationException_MultipleErrors_ShowsFirstFew()
        {
            var result = new OmmValidationResult();
            result.AddError("ERR1", "Error 1", "Path1");
            result.AddError("ERR2", "Error 2", "Path2");
            result.AddError("ERR3", "Error 3", "Path3");
            result.AddError("ERR4", "Error 4", "Path4");

            var ex = new OmmValidationException("Failed", result);

            Assert.Contains("4 error(s)", ex.Message);
            Assert.Contains("Error 1", ex.Message);
            Assert.Contains("Error 2", ex.Message);
            Assert.Contains("Error 3", ex.Message);
            Assert.Contains("more error(s)", ex.Message);
        }

        #endregion

        #region Framework Integration Tests

        [Fact]
        public void ToTle_ValidOmm_ConvertsTle()
        {
            // Load OMM from file
            var omm = Omm.Load(IssOmmPath, new CcsdsReadOptions { ValidateSchema = false });

            // Convert to TLE
            var tle = omm.ToTle();

            // Verify TLE properties
            Assert.NotNull(tle);
            Assert.Equal("ISS (ZARYA)", tle.Name);
            Assert.Equal(OrbitalElementsType.Mean, tle.ElementsType);

            // Verify orbital elements are preserved (within tolerance for unit conversions)
            const double Deg2Rad = System.Math.PI / 180.0;
            Assert.Equal(omm.Data.MeanElements.Eccentricity, tle.MeanEccentricity, 7);
            Assert.Equal(omm.Data.MeanElements.Inclination * Deg2Rad, tle.MeanInclination, 6);
            Assert.Equal(omm.Data.MeanElements.RightAscensionOfAscendingNode * Deg2Rad, tle.MeanAscendingNode, 6);
            Assert.Equal(omm.Data.MeanElements.ArgumentOfPericenter * Deg2Rad, tle.MeanArgumentOfPeriapsis, 6);
            Assert.Equal(omm.Data.MeanElements.MeanAnomaly * Deg2Rad, tle.MeanMeanAnomaly, 6);

            // Verify TLE parameters (TLE format has limited precision for these values)
            Assert.Equal(omm.Data.TleParameters.BStar.Value, tle.BStar, 6);
            Assert.Equal(omm.Data.TleParameters.MeanMotionDot, tle.MeanMotionDot, 6);
        }

        [Fact]
        public void ToTle_WithoutTleParameters_ThrowsInvalidOperationException()
        {
            var omm = CreateMinimalOmm("TEST SAT", "2024-001A");

            Assert.Throws<InvalidOperationException>(() => omm.ToTle());
        }

        [Fact]
        public void ToTle_WithoutNoradCatalogId_ThrowsInvalidOperationException()
        {
            var omm = Omm.CreateForTle(
                "TEST SAT", "2024-001A", _testEpoch,
                15.5, 0.0001, 51.6, 120.0, 90.0, 45.0,
                0.0001, 0.00001, 0.0,
                noradCatalogId: null);  // No NORAD ID

            Assert.Throws<InvalidOperationException>(() => omm.ToTle());
        }

        [Fact]
        public void ToTle_TleLinesHaveCorrectFormat()
        {
            var omm = Omm.Load(IssOmmPath, new CcsdsReadOptions { ValidateSchema = false });

            var tle = omm.ToTle();

            // Verify TLE line format
            Assert.Equal(69, tle.Line1.Length);
            Assert.Equal(69, tle.Line2.Length);
            Assert.Equal('1', tle.Line1[0]);
            Assert.Equal('2', tle.Line2[0]);
        }

        [Fact]
        public void ToTle_RoundTrip_OmmToTleToOmm_PreservesData()
        {
            // Load OMM
            var originalOmm = Omm.Load(IssOmmPath, new CcsdsReadOptions { ValidateSchema = false });

            // Convert to TLE
            var tle = originalOmm.ToTle();

            // Convert back to OMM
            var reconvertedOmm = tle.ToOmm();

            // Verify key data preserved
            Assert.Equal(originalOmm.ObjectName, reconvertedOmm.ObjectName);
            Assert.Equal(originalOmm.ObjectId, reconvertedOmm.ObjectId);

            // Verify mean elements (precision limited to 4 decimal places by TLE format)
            // TLE line 2 allocates 8 chars per angle field (e.g., " 51.6330"), allowing only 4 decimals
            Assert.Equal(originalOmm.Data.MeanElements.Eccentricity, reconvertedOmm.Data.MeanElements.Eccentricity, 7);
            Assert.Equal(originalOmm.Data.MeanElements.Inclination, reconvertedOmm.Data.MeanElements.Inclination, 4);
            Assert.Equal(originalOmm.Data.MeanElements.RightAscensionOfAscendingNode,
                reconvertedOmm.Data.MeanElements.RightAscensionOfAscendingNode, 4);
            Assert.Equal(originalOmm.Data.MeanElements.ArgumentOfPericenter,
                reconvertedOmm.Data.MeanElements.ArgumentOfPericenter, 4);
            Assert.Equal(originalOmm.Data.MeanElements.MeanAnomaly,
                reconvertedOmm.Data.MeanElements.MeanAnomaly, 4);

            // Verify TLE parameters (TLE format has limited precision)
            Assert.Equal(originalOmm.Data.TleParameters.NoradCatalogId, reconvertedOmm.Data.TleParameters.NoradCatalogId);
            Assert.Equal(originalOmm.Data.TleParameters.BStar.Value, reconvertedOmm.Data.TleParameters.BStar.Value, 6);
            Assert.Equal(originalOmm.Data.TleParameters.ClassificationType, reconvertedOmm.Data.TleParameters.ClassificationType);
        }

        [Fact]
        public void ToTle_FullRoundTrip_SaveAndReloadProducesSameTle()
        {
            // This test validates the complete chain:
            // iss.omm → OMM → TLE → OMM → save to file → load from file → TLE
            // The final TLE should match the intermediate TLE (proving serialization works)

            // Step 1: Load original OMM and convert to TLE
            var originalOmm = Omm.Load(IssOmmPath, new CcsdsReadOptions { ValidateSchema = false });
            var tle1 = originalOmm.ToTle();

            // Step 2: Convert TLE back to OMM
            var reconvertedOmm = tle1.ToOmm();

            // Step 3: Save reconverted OMM to a temp file
            var tempFile = Path.GetTempFileName();
            try
            {
                reconvertedOmm.Save(tempFile, new CcsdsWriteOptions { ValidateContent = false });

                // Step 4: Load the saved file
                var reloadedOmm = Omm.Load(tempFile, new CcsdsReadOptions { ValidateSchema = false, ValidateContent = false });

                // Step 5: Convert reloaded OMM to TLE
                var tle2 = reloadedOmm.ToTle();

                // Step 6: Compare TLE lines - they should be identical
                // This proves that save/load preserves all data needed for TLE generation
                Assert.Equal(tle1.Line1, tle2.Line1);
                Assert.Equal(tle1.Line2, tle2.Line2);
                Assert.Equal(tle1.Name, tle2.Name);
            }
            finally
            {
                // Cleanup temp file
                if (File.Exists(tempFile))
                    File.Delete(tempFile);
            }
        }

        #endregion

        #region Several messages (#679)

        [Fact]
        public void TryLoadFromFile_NdmWithTwoOmm_ReturnsFalseWithParseError()
        {
            NdmDocuments.WithTempFile(NdmDocuments.TwoOmm(), file =>
            {
                var loaded = Omm.TryLoad(file, out var omm);

                Assert.False(loaded);
                Assert.Null(omm);
                Assert.Contains("2 OMM messages", Assert.Throws<OmmParseException>(() => Omm.Load(file)).Message);
            });
        }

        [Fact]
        public void TryLoadFromFile_OmmWithTwoSegments_ReturnsFalseWithSchemaOrParseError()
        {
            NdmDocuments.WithTempFile(NdmDocuments.TwoSegmentOmm(), file =>
            {
                // The schema rejects the second segment (third round of #668: a PARSE_ERROR of the reader before)
                var loaded = Omm.TryLoad(file, out var omm);

                Assert.False(loaded);
                Assert.Null(omm);
                Assert.Contains(Assert.Throws<OmmValidationException>(() => Omm.Load(file)).ValidationResult.Errors,
                    e => e.Code == "OMM007" && e.Message.Contains("segment"));

                // Without schema validation, the reader rejects it
                var noSchema = new CcsdsReadOptions { ValidateSchema = false };
                loaded = Omm.TryLoad(file, out omm, noSchema);

                Assert.False(loaded);
                Assert.Null(omm);
                Assert.Contains("2 segment elements", Assert.Throws<OmmParseException>(() => Omm.Load(file, noSchema)).Message);
            });
        }

        #endregion

        #region TLE compatibility (#679)

        private static Omm CreateTleOmm(string centerName, string referenceFrame, string theory)
        {
            var meanElements = MeanElements.CreateWithMeanMotion(
                new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), 15.5, 0.001, 51.6, 10.0, 20.0, 30.0);
            var tleParameters = TleParameters.CreateWithBStarAndDDot(1e-4, 0.0, 0.0, noradCatalogId: 12345,
                elementSetNumber: 1, revolutionNumberAtEpoch: 10);
            return new Omm(CcsdsHeader.Create("TEST"),
                new OmmMetadata("SAT", "2020-001A", centerName, referenceFrame, "UTC", theory),
                OmmData.CreateForTle(meanElements, tleParameters));
        }

        // The mean motion field of a TLE, columns 53-63 of line 2, is NN.NNNNNNNN: 11 characters, at most 99.99999999
        // rev/day. A MEAN_MOTION beyond it cannot be represented and is refused naming the keyword, as the NORAD catalog
        // number and the revolution number are (#729: above about 2.86e307 rev/day the conversion to rad/s and back
        // overflowed, and the TLE was written with the text Infinity; between 100 and there, the TLE constructor threw
        // its line-length ArgumentException)
        [Theory]
        [InlineData(100.0)]
        [InlineData(1.0e10)]
        [InlineData(2.8e307)]
        [InlineData(3.0e307)]
        [InlineData(double.MaxValue)]
        public void ToTle_MeanMotionBeyondTheTleField_ThrowsNamingMeanMotion(double meanMotion)
        {
            var omm = CreateTleOmm(meanMotion);

            var ex = Assert.Throws<InvalidOperationException>(() => omm.ToTle());

            Assert.Contains("MEAN_MOTION", ex.Message);
            Assert.Contains(meanMotion.ToString("R", System.Globalization.CultureInfo.InvariantCulture), ex.Message);
        }

        // The largest value the field holds is written as the 11 characters of the format
        [Fact]
        public void ToTle_MeanMotionAtTheTopOfTheTleField_IsWritten()
        {
            var tle = CreateTleOmm(99.99999999).ToTle();

            Assert.Equal("99.99999999", tle.Line2.Substring(52, 11));
        }

        // An OMM is read with an ECCENTRICITY of 1 or more (the schema's nonNegativeDouble, a warning of the validator), but a
        // mean motion defines an ellipse and the eccentricity field of line 2 (columns 27-33, decimal point assumed) holds
        // a value below 1: ToTle refuses it naming the keyword, as it refuses a MEAN_MOTION its field cannot hold (#759:
        // before, the TLE was written with e = 0.9999999, a TLE of another orbit)
        [Theory]
        [InlineData(1.0)]
        [InlineData(1.2)]
        [InlineData(1.5)]
        public void ToTle_EccentricityOfOneOrMore_ThrowsNamingEccentricity(double eccentricity)
        {
            var omm = CreateTleOmm(15.5, eccentricity);
            Assert.True(omm.IsTleCompatible);

            var ex = Assert.Throws<InvalidOperationException>(() => omm.ToTle());

            Assert.Contains("ECCENTRICITY", ex.Message);
            Assert.Contains(eccentricity.ToString("R", System.Globalization.CultureInfo.InvariantCulture), ex.Message);
        }

        // The largest value the eccentricity field holds is written: the check refuses nothing the field holds
        [Fact]
        public void ToTle_EccentricityAtTheTopOfTheTleField_IsWritten()
        {
            var tle = CreateTleOmm(15.5, 0.9999999).ToTle();

            Assert.Equal("9999999", tle.Line2.Substring(26, 7));
        }

        private static Omm CreateTleOmm(double meanMotion, double eccentricity = 0.001)
        {
            var meanElements = MeanElements.CreateWithMeanMotion(
                new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), meanMotion, eccentricity, 51.6, 10.0, 20.0, 30.0);
            var tleParameters = TleParameters.CreateWithBStarAndDDot(1e-4, 0.0, 0.0, noradCatalogId: 12345,
                elementSetNumber: 1, revolutionNumberAtEpoch: 10);
            return new Omm(CcsdsHeader.Create("TEST"),
                new OmmMetadata("SAT", "2020-001A", "EARTH", "TEME", "UTC", "SGP4"),
                OmmData.CreateForTle(meanElements, tleParameters));
        }

        // A TLE holds SGP4 mean elements of an Earth orbit in TEME: the library's SGP4 (CSPICE evsgp4_c, WGS-72) takes
        // nothing else
        [Theory]
        [InlineData("MOON", "TEME", "SGP4", new[] { "CENTER_NAME 'MOON'" })]
        [InlineData("EARTH BARYCENTER", "TEME", "SGP4", new[] { "CENTER_NAME 'EARTH BARYCENTER'" })]
        [InlineData("EARTH", "ICRF", "SGP4", new[] { "REF_FRAME 'ICRF'" })]
        [InlineData("EARTH", "EME2000", "SGP4", new[] { "REF_FRAME 'EME2000'" })]
        [InlineData("EARTH", "TEME", "DSST", new[] { "MEAN_ELEMENT_THEORY 'DSST'" })]
        [InlineData("EARTH", "TEME", "SGP4-XP", new[] { "MEAN_ELEMENT_THEORY 'SGP4-XP'" })]
        [InlineData("MOON", "ICRF", "DSST", new[] { "CENTER_NAME 'MOON'", "REF_FRAME 'ICRF'", "MEAN_ELEMENT_THEORY 'DSST'" })]
        public void IsTleCompatible_MetadataNotSgp4TemeEarth_IsFalse_AndToTleNamesTheKeyword(string centerName,
            string referenceFrame, string theory, string[] keywordsAtFault)
        {
            var omm = CreateTleOmm(centerName, referenceFrame, theory);
            Assert.True(omm.Data.HasTleParameters);

            Assert.False(omm.IsTleCompatible);
            var ex = Assert.Throws<InvalidOperationException>(() => omm.ToTle());
            foreach (var keyword in keywordsAtFault)
            {
                Assert.Contains(keyword, ex.Message);
            }

            Assert.Equal(keywordsAtFault.Length, ex.Message.Split(';').Length);
            Assert.DoesNotContain("(TLE)", omm.ToString());
        }

        [Fact]
        public void ToTle_LoadedMoonOmm_Throws()
        {
            var xml = CreateTleOmm("MOON", "TEME", "SGP4").ToXml();

            var loaded = Omm.Parse(xml);

            Assert.False(loaded.IsTleCompatible);
            var ex = Assert.Throws<InvalidOperationException>(() => loaded.ToTle());
            Assert.Contains("CENTER_NAME 'MOON'", ex.Message);
        }

        [Fact]
        public void IsTleCompatible_CaseAndPaddingInsensitiveSgp4TemeEarth_GivesTheSameTle()
        {
            var reference = CreateTleOmm("EARTH", "TEME", "SGP4").ToTle();
            var lowerCase = CreateTleOmm("earth", "teme", "sgp4");
            var padded = CreateTleOmm(" EARTH ", "TEME", "SGP4");

            Assert.True(lowerCase.IsTleCompatible);
            Assert.True(padded.IsTleCompatible);
            Assert.Contains("(TLE)", padded.ToString());
            Assert.Equal(reference.Line1, lowerCase.ToTle().Line1);
            Assert.Equal(reference.Line2, lowerCase.ToTle().Line2);
            Assert.Equal(reference.Line1, padded.ToTle().Line1);
            Assert.Equal(reference.Line2, padded.ToTle().Line2);
        }

        // REF_FRAME and MEAN_ELEMENT_THEORY are xsd:string and read untrimmed: padded, they name TEME and SGP4 as
        // CENTER_NAME padded names the Earth, and give the TLE of the unpadded OMM (as before 11.0.0)
        [Fact]
        public void IsTleCompatible_PaddedFrameAndTheory_GivesTheSameTle()
        {
            var reference = CreateTleOmm("EARTH", "TEME", "SGP4").ToTle();
            var padded = CreateTleOmm(" EARTH ", " TEME ", "SGP4 ");

            Assert.True(padded.IsTleCompatible);
            Assert.Equal(reference.Line1, padded.ToTle().Line1);
            Assert.Equal(reference.Line2, padded.ToTle().Line2);

            // The same through the reader, from iss.omm
            var iss = File.ReadAllText("CCSDS/iss.omm");
            var issTle = Omm.Parse(iss).ToTle();
            var loaded = Omm.Parse(iss
                .Replace("<REF_FRAME>TEME<", "<REF_FRAME> TEME <")
                .Replace("<MEAN_ELEMENT_THEORY>SGP4<", "<MEAN_ELEMENT_THEORY>SGP4 <"));
            Assert.Equal(" TEME ", loaded.Metadata.ReferenceFrame);
            Assert.Equal("SGP4 ", loaded.Metadata.MeanElementTheory);
            Assert.True(loaded.IsTleCompatible);
            Assert.Equal(issTle.Line1, loaded.ToTle().Line1);
            Assert.Equal(issTle.Line2, loaded.ToTle().Line2);

            // A padded theory that is not SGP4 is still not compatible
            var paddedXp = CreateTleOmm("EARTH", "TEME", " SGP4-XP ");
            Assert.False(paddedXp.IsTleCompatible);
            Assert.Contains("MEAN_ELEMENT_THEORY ' SGP4-XP '", Assert.Throws<InvalidOperationException>(() => paddedXp.ToTle()).Message);
        }

        #endregion

        #region Keywords out of their range

        // Rows of OmmReaderTests.OmmKeywordsOutOfRange: one the schema rejects, and those it accepts though the data model
        // refuses them (revType and distanceType xsd:double, OBJECT_NAME and ORIGINATOR xsd:string)
        [Theory]
        [InlineData("ECCENTRICITY", "-0.5", true)]
        [InlineData("MEAN_MOTION", "0", false)]
        [InlineData("SEMI_MAJOR_AXIS", "-7000", false)]
        [InlineData("OBJECT_NAME", "", false)]
        [InlineData("ORIGINATOR", "", false)]
        public void LoadFromString_StreamAndFile_KeywordOutOfRange_ThrowsOmmParseException_WithAndWithoutSchema(
            string keyword, string value, bool schemaRejects)
        {
            var xml = OmmReaderTests.OmmWithKeyword(keyword, value);

            // Without the schema: every entry point throws the reader's exception (before: ArgumentException of the model)
            OmmReaderTests.AssertNamesKeyword(Assert.Throws<OmmParseException>(() =>
                Omm.Parse(xml, new CcsdsReadOptions { ValidateSchema = false })), keyword, value);
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml)))
            {
                OmmReaderTests.AssertNamesKeyword(Assert.Throws<OmmParseException>(() =>
                    Omm.Parse(new StreamReader(stream), new CcsdsReadOptions { ValidateSchema = false })), keyword, value);
            }

            NdmDocuments.WithTempFile(xml, file =>
            {
                OmmReaderTests.AssertNamesKeyword(Assert.Throws<OmmParseException>(() =>
                    Omm.Load(file, new CcsdsReadOptions { ValidateSchema = false })), keyword, value);

                // With the default validation: the schema's exception where it has a facet, the reader's otherwise
                if (schemaRejects)
                {
                    Assert.Throws<OmmValidationException>(() => Omm.Parse(xml));
                    Assert.Throws<OmmValidationException>(() => Omm.Load(file));
                }
                else
                {
                    OmmReaderTests.AssertNamesKeyword(Assert.Throws<OmmParseException>(() => Omm.Parse(xml)), keyword, value);
                    OmmReaderTests.AssertNamesKeyword(Assert.Throws<OmmParseException>(() => Omm.Load(file)), keyword, value);
                }

                // TryLoad: false (before: the constructor's parameter)
                foreach (var validateSchema in schemaRejects ? new[] { false } : new[] { false, true })
                {
                    Assert.False(Omm.TryLoad(file, out var omm, new CcsdsReadOptions { ValidateSchema = validateSchema }));
                    Assert.Null(omm);
                }
            });
        }

        #endregion

        #region Non-finite values (#708)

        [Theory]
        [MemberData(nameof(OmmReaderTests.OmmNonFiniteValues), MemberType = typeof(OmmReaderTests))]
        public void LoadFromString_NonFiniteValue_DoesNotLoad_WithDefaultValidation(string keyword, string value)
        {
            var xml = OmmReaderTests.OmmWithKeyword(keyword, value);

            // .NET's schema validator accepts NaN against the bound facets and Infinity or 1e400 as xsd:double, so the
            // schema step stops only some rows (INCLINATION Infinity, above its maxInclusive 180); the reader stops the others
            bool schemaRejects = !new OmmValidator().ValidateSchemaFromXml(xml).IsValid;

            // Before: every row loaded with the defaults, the keyword NaN or ±Infinity
            NdmDocuments.WithTempFile(xml, file =>
            {
                if (schemaRejects)
                {
                    Assert.Throws<OmmValidationException>(() => Omm.Parse(xml));
                    Assert.Throws<OmmValidationException>(() => Omm.Load(file));
                }
                else
                {
                    OmmReaderTests.AssertNamesNonFiniteKeyword(Assert.Throws<OmmParseException>(() => Omm.Parse(xml)), keyword, value);
                    OmmReaderTests.AssertNamesNonFiniteKeyword(Assert.Throws<OmmParseException>(() => Omm.Load(file)), keyword, value);
                    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
                    OmmReaderTests.AssertNamesNonFiniteKeyword(Assert.Throws<OmmParseException>(() => Omm.Parse(new StreamReader(stream))), keyword, value);
                }

                // Without the schema, and without the content validation: the reader's exception
                OmmReaderTests.AssertNamesNonFiniteKeyword(Assert.Throws<OmmParseException>(() =>
                    Omm.Parse(xml, new CcsdsReadOptions { ValidateSchema = false, ValidateContent = false })), keyword, value);

                // TryLoad: false
                foreach (var validateSchema in schemaRejects ? new[] { false } : new[] { false, true })
                {
                    Assert.False(Omm.TryLoad(file, out var omm, new CcsdsReadOptions { ValidateSchema = validateSchema }));
                    Assert.Null(omm);
                }

                // ValidateFile: invalid (before: valid), the parser's error naming the keyword where the schema passes
                var validation = new OmmValidator().ValidateFile(file);
                Assert.False(validation.IsValid);
                if (!schemaRejects)
                {
                    OmmReaderTests.AssertNamesNonFiniteKeyword(new Exception(Assert.Single(validation.Errors).Message), keyword, value);
                }
            });
        }

        #endregion
    }
}
