// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using System.Xml.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.SolarSystemObjects;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS;

/// <summary>
/// <c>TIME_SYSTEM</c>, <c>REF_FRAME</c> and <c>MEAN_ELEMENT_THEORY</c> of an OPM and an OMM read trimmed and in any letter
/// case, #679's rule for the keyword values of the metadata (#749), the text kept as read for the writer. The NDM/XML 4.0.0
/// schemas type them as <c>xsd:string</c>, so a padded value passes the schema. Before, <c>' UTC '</c> was an unknown time
/// system: <c>TimeSystemEnum</c> null, the epoch conversions throwing <c>InvalidOperationException</c> "TIME_SYSTEM ' UTC '
/// cannot be converted to an epoch" and the validator warning (measured on a060003 with <c>iss_minimal.xml</c>).
/// </summary>
public class CcsdsPaddedKeywordsTests
{
    public CcsdsPaddedKeywordsTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private const string OpmXml = """
        <?xml version="1.0" encoding="UTF-8"?>
        <opm id="CCSDS_OPM_VERS" version="3.0">
          <header>
            <CREATION_DATE>2024-01-15T12:00:00.000</CREATION_DATE>
            <ORIGINATOR>IO.Astrodynamics</ORIGINATOR>
          </header>
          <body>
            <segment>
              <metadata>
                <OBJECT_NAME>ISS (ZARYA)</OBJECT_NAME>
                <OBJECT_ID>1998-067A</OBJECT_ID>
                <CENTER_NAME>EARTH</CENTER_NAME>
                <REF_FRAME>{0}</REF_FRAME>
                <TIME_SYSTEM>{1}</TIME_SYSTEM>
              </metadata>
              <data>
                <stateVector>
                  <EPOCH>2024-01-15T12:00:00.000</EPOCH>
                  <X units="km">6778.137</X>
                  <Y units="km">0.0</Y>
                  <Z units="km">0.0</Z>
                  <X_DOT units="km/s">0.0</X_DOT>
                  <Y_DOT units="km/s">7.5</Y_DOT>
                  <Z_DOT units="km/s">0.0</Z_DOT>
                </stateVector>
                <covarianceMatrix>
                  <COV_REF_FRAME>{2}</COV_REF_FRAME>
                  <CX_X>1.0e-6</CX_X><CY_X>0</CY_X><CY_Y>1.0e-6</CY_Y><CZ_X>0</CZ_X><CZ_Y>0</CZ_Y><CZ_Z>1.0e-6</CZ_Z>
                  <CX_DOT_X>0</CX_DOT_X><CX_DOT_Y>0</CX_DOT_Y><CX_DOT_Z>0</CX_DOT_Z><CX_DOT_X_DOT>1.0e-9</CX_DOT_X_DOT>
                  <CY_DOT_X>0</CY_DOT_X><CY_DOT_Y>0</CY_DOT_Y><CY_DOT_Z>0</CY_DOT_Z><CY_DOT_X_DOT>0</CY_DOT_X_DOT><CY_DOT_Y_DOT>1.0e-9</CY_DOT_Y_DOT>
                  <CZ_DOT_X>0</CZ_DOT_X><CZ_DOT_Y>0</CZ_DOT_Y><CZ_DOT_Z>0</CZ_DOT_Z><CZ_DOT_X_DOT>0</CZ_DOT_X_DOT><CZ_DOT_Y_DOT>0</CZ_DOT_Y_DOT><CZ_DOT_Z_DOT>1.0e-9</CZ_DOT_Z_DOT>
                </covarianceMatrix>
              </data>
            </segment>
          </body>
        </opm>
        """;

    // The text of the element, line feeds as XML reads them (a writer may write a line feed as CR LF)
    private static string Text(string xml, string keyword) =>
        XDocument.Parse(xml).Descendants().Single(e => e.Name.LocalName == keyword).Value;

    private static string OpmText(string referenceFrame, string timeSystem, string covarianceFrame = "EME2000") =>
        string.Format(OpmXml, referenceFrame, timeSystem, covarianceFrame);

    [Theory]
    [InlineData(" EME2000 ", " UTC ")]
    [InlineData("eme2000", "utc")]
    [InlineData("\tEME2000\n", "\n UTC\t")]
    [InlineData("EME2000", " TDB ")]
    public void Opm_PaddedTimeSystemAndReferenceFrame_ReadAsTheirTrimmedValues(string referenceFrame, string timeSystem)
    {
        var padded = Opm.Parse(OpmText(referenceFrame, timeSystem));
        var plain = Opm.Parse(OpmText("EME2000", timeSystem.Trim().ToUpperInvariant()));

        Assert.Equal(plain.Metadata.TimeSystemEnum, padded.Metadata.TimeSystemEnum);
        Assert.Equal(CcsdsReferenceFrame.EME2000, padded.Metadata.ReferenceFrameEnum);
        Assert.Equal(referenceFrame, padded.Metadata.ReferenceFrame);
        Assert.Equal(timeSystem, padded.Metadata.TimeSystem);

        // The epoch and the state of the trimmed values
        Assert.True(plain.GetEpoch().EqualsExact(padded.GetEpoch()));
        var earth = PlanetsAndMoons.EarthBody;
        var expected = plain.ToStateVector(earth);
        var actual = padded.ToStateVector(earth);
        Assert.True(expected.Epoch.EqualsExact(actual.Epoch));
        Assert.Equal(expected.Frame, actual.Frame);
        Assert.Equal(expected.Position, actual.Position);
        Assert.Equal(expected.Velocity, actual.Velocity);

        // No message on the two keywords, and the covariance frame, EME2000, consistent with the padded REF_FRAME
        var validation = padded.Validate();
        Assert.DoesNotContain(validation.Warnings, w => w.Path is "Metadata.TimeSystem" or "Metadata.ReferenceFrame");
        Assert.DoesNotContain(validation.Warnings, w => w.Path == "Data.Covariance.ReferenceFrame");
        Assert.True(padded.CovarianceReferenceFrameConsistent);

        // The text written as read
        var xml = padded.ToXml();
        Assert.Equal(referenceFrame, Text(xml, "REF_FRAME"));
        Assert.Equal(timeSystem, Text(xml, "TIME_SYSTEM"));
    }

    // A padded COV_REF_FRAME compared with REF_FRAME trimmed too, and a covariance in another frame still reported
    [Theory]
    [InlineData(" EME2000 ", " eme2000\t", true)]
    [InlineData("EME2000", " ICRF ", false)]
    public void Opm_CovarianceFrame_ComparedTrimmed(string referenceFrame, string covarianceFrame, bool consistent)
    {
        var opm = Opm.Parse(OpmText(referenceFrame, "UTC", covarianceFrame));

        Assert.Equal(consistent, opm.CovarianceReferenceFrameConsistent);
        Assert.Equal(consistent, !opm.Validate().Warnings.Any(w => w.Path == "Data.Covariance.ReferenceFrame"));
    }

    // A REF_FRAME none of the CCSDS frames: the frame of its trimmed name
    [Fact]
    public void Opm_PaddedOtherFrame_TheFrameOfItsTrimmedName()
    {
        var opm = Opm.Parse(OpmText(" IAU_EARTH ", "UTC", "IAU_EARTH"));

        Assert.Null(opm.Metadata.ReferenceFrameEnum);
        Assert.Equal("IAU_EARTH", opm.ToStateVector(PlanetsAndMoons.EarthBody).Frame.Name);
    }

    private static string OmmText(string referenceFrame, string timeSystem, string theory)
    {
        var xml = Omm.CreateForTle("ISS (ZARYA)", "1998-067A", new DateTime(2024, 1, 15, 12, 0, 0, 123, DateTimeKind.Utc),
            15.5, 0.0005, 51.6, 10.0, 20.0, 30.0, 0.0001, 0.00001, 0.0, noradCatalogId: 25544, elementSetNumber: 999,
            revolutionNumber: 1000, originator: "IO.Astrodynamics.Tests").ToXml();
        return Replace(Replace(Replace(xml, "REF_FRAME", "TEME", referenceFrame), "TIME_SYSTEM", "UTC", timeSystem),
            "MEAN_ELEMENT_THEORY", "SGP4", theory);
    }

    private static string Replace(string xml, string keyword, string value, string by)
    {
        string old = $"<{keyword}>{value}</{keyword}>";
        Assert.Contains(old, xml);
        return xml.Replace(old, $"<{keyword}>{by}</{keyword}>");
    }

    [Theory]
    [InlineData(" TEME ", " UTC ", " SGP4 ")]
    [InlineData("teme", "utc", "sgp4")]
    [InlineData("\tTEME\n", "\n UTC\t", "SGP4\t")]
    public void Omm_PaddedKeywords_ReadAsTheirTrimmedValues(string referenceFrame, string timeSystem, string theory)
    {
        var padded = Omm.Parse(OmmText(referenceFrame, timeSystem, theory));
        var plain = Omm.Parse(OmmText("TEME", "UTC", "SGP4"));

        Assert.Equal(CcsdsTimeSystem.UTC, padded.Metadata.TimeSystemEnum);
        Assert.Equal(CcsdsReferenceFrame.TEME, padded.Metadata.ReferenceFrameEnum);
        Assert.Equal(MeanElementTheory.SGP4, padded.Metadata.MeanElementTheoryEnum);
        Assert.Equal(referenceFrame, padded.Metadata.ReferenceFrame);
        Assert.Equal(timeSystem, padded.Metadata.TimeSystem);
        Assert.Equal(theory, padded.Metadata.MeanElementTheory);

        // The epoch, the mean elements and the TLE of the trimmed values
        Assert.True(plain.GetEpoch().EqualsExact(padded.GetEpoch()));
        Assert.Equal(plain.ToMeanElements(), padded.ToMeanElements());
        Assert.True(padded.IsTleCompatible);
        var expected = plain.ToTle();
        var actual = padded.ToTle();
        Assert.Equal(expected.Line1, actual.Line1);
        Assert.Equal(expected.Line2, actual.Line2);

        var validation = padded.Validate();
        Assert.DoesNotContain(validation.Warnings,
            w => w.Path is "Metadata.TimeSystem" or "Metadata.ReferenceFrame" or "Metadata.MeanElementTheory");

        // The text written as read
        var xml = padded.ToXml();
        Assert.Equal(referenceFrame, Text(xml, "REF_FRAME"));
        Assert.Equal(timeSystem, Text(xml, "TIME_SYSTEM"));
        Assert.Equal(theory, Text(xml, "MEAN_ELEMENT_THEORY"));
    }
}
