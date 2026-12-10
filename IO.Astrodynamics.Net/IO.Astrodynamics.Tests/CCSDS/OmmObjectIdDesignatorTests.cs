// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS;

/// <summary>
/// The syntax of an <c>OBJECT_ID</c> (#938, #939): one rule for <see cref="Omm.ToTle"/> and the validator (internal
/// <c>OmmMetadata.TryReadInternationalDesignator</c>). <see cref="Omm.ToTle"/> writes a YYYY-NNNP (four ASCII digits, a
/// hyphen, three ASCII digits, one to three capital letters A-Z, trimmed) of a launch year from 1957 to 2056 as YYNNNP, a
/// designator already in TLE form (YYNNN and one to three capital letters) as it is, the spellings YYYYNNNP, YY-NNNP and
/// YYYY-NNN-P of a launch year of the range as YYNNNP, as before (decided by S. Guillet, 2026-12-08; internal
/// <c>OmmMetadata.TryReadOtherDesignatorSpelling</c>), and refuses any other text with an
/// <see cref="InvalidOperationException"/> naming <c>OBJECT_ID</c> (#945; the <see cref="ArgumentException"/> of
/// <see cref="Tle.Create"/> naming <c>cosparId</c> before 11.4.0), never writing it as another
/// designator; the validator takes the YYYY-NNNP <see cref="Omm.ToTle"/> writes and reports, with its information message,
/// every text <see cref="Omm.ToTle"/> refuses. Before, the conversion removed every hyphen and stripped the first two
/// digits of a text of 7 characters or more beginning with a year of the range: 2020-1A was written 20201A (2020-201A),
/// 1956-1A 19561A (2019-561A), 2057-1A 20571A (2020-571A), and 20001AB (2020-001AB) became 001AB, refused; the validator
/// took any letter for the piece and a launch number with a sign or blanks (current culture), which ToTle refuses.
/// </summary>
public class OmmObjectIdDesignatorTests
{
    public OmmObjectIdDesignatorTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static readonly DateTime Epoch = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static Omm TleOmm(string objectId)
    {
        var meanElements = MeanElements.CreateWithMeanMotion(Epoch, 15.5, 0.001, 51.6, 10.0, 20.0, 30.0);
        var tleParameters = TleParameters.CreateWithBStarAndDDot(1e-4, 0.0, 0.0, noradCatalogId: 12345, elementSetNumber: 1,
            revolutionNumberAtEpoch: 10);
        return new Omm(CcsdsHeader.Create("TEST"), new OmmMetadata("SAT", objectId, "EARTH", "TEME", "UTC", "SGP4"),
            OmmData.CreateForTle(meanElements, tleParameters));
    }

    private static Tle Iss(string cosparId)
    {
        var iss = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
        return Tle.Create(iss.ToMeanKeplerianElements(), iss.Name, iss.NoradCatalogId, cosparId, iss.RevolutionNumberAtEpoch,
            TleClassification.Unclassified, iss.BStar, iss.MeanMotionDot, iss.MeanMotionDDot, iss.ElementSetNumber);
    }

    private static bool ReportsObjectId(Omm omm) =>
        omm.Validate().Infos.Any(i => i.Path == "Metadata.ObjectId");

    // Texts ToTle refuses: a launch number that is not three ASCII digits (#938's shapes first, of which the first, third
    // and fourth were written as another launch), a piece that is not one to three capital letters A-Z, a sign or a blank
    // in the launch number (#939), a launch year outside the range (#917), other digits than ASCII's, and the other
    // spellings YYYYNNNP, YY-NNNP and YYYY-NNN-P outside the range or with another placement of hyphens
    public static TheoryData<string> Refused => new()
    {
        "2020-1A", // written 20201A, 2020-201A, before
        "2020-01A",
        "1956-1A", // written 19561A, 2019-561A, before
        "2057-1A", // written 20571A, 2020-571A, before
        "2020-0001A",
        "1998-067",
        "1998-067ABCD",
        "1998-067a",
        "1998-067é",
        "1998-067Ａ",
        "1998-+67A",
        "1998- 67A",
        "1998-67 A",
        "+998-067A",
        "1998-٠٦٧A",
        "١٩٩٨-067A",
        "2057-001A",
        "2057001A", // the three other spellings outside the range or misspelt
        "1956001A",
        "2057-001-A",
        "1956-001-A",
        "٩٨-067A",
        "1998-٠٦٧-A",
        "1998-067-a",
        "98-67A",
        "98-067-A",
        "1998--067A",
        "1998067-A",
        "20001ab",
        "9806A",
        " 2020-1A ",
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void ToTle_NeitherYyyyNnnpOfTheRangeNorTleForm_ThrowsNamingObjectId(string objectId)
    {
        var omm = TleOmm(objectId);

        Assert.True(omm.IsTleCompatible);
        // InvalidOperationException naming the keyword, as the other keywords of ToTle (#945)
        var ex = Assert.Throws<InvalidOperationException>(() => omm.ToTle());
        // The OBJECT_ID as written, trimmed, not a designator made from it
        Assert.StartsWith($"OBJECT_ID '{objectId.Trim()}' cannot be represented in a TLE", ex.Message);
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public void TrackedObjectFromOmm_NeitherYyyyNnnpOfTheRangeNorTleForm_ThrowsNamingObjectId(string objectId)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => TrackedObject.FromOmm(TleOmm(objectId)));
        Assert.StartsWith($"OBJECT_ID '{objectId.Trim()}' cannot be represented in a TLE", ex.Message);
    }

    // What ToTle refuses gets the validator's information message, an information only (#939)
    [Theory]
    [MemberData(nameof(Refused))]
    public void Validate_NeitherYyyyNnnpOfTheRangeNorTleForm_Reported(string objectId)
    {
        var result = TleOmm(objectId).Validate();

        Assert.True(result.IsValid);
        var info = Assert.Single(result.Infos, i => i.Path == "Metadata.ObjectId");
        Assert.Contains($"'{objectId}'", info.Message);
        Assert.DoesNotContain(result.Warnings, w => w.Path == "Metadata.ObjectId");
        Assert.DoesNotContain(result.Errors, e => e.Path == "Metadata.ObjectId");
    }

    // YYYY-NNNP of the range, trimmed: written YYNNNP, read back by Tle.ToOmm as the designator trimmed, not reported
    [Theory]
    [InlineData("1998-067A", "98067A")]
    [InlineData("1957-001A", "57001A")]
    [InlineData("2056-999ZZZ", "56999ZZZ")]
    [InlineData("2000-012ABC", "00012ABC")]
    [InlineData("2020-001AB", "20001AB")]
    [InlineData(" 1998-067A ", "98067A")]
    [InlineData("\t2020-001AB\n", "20001AB")]
    public void YyyyNnnpOfTheRange_WrittenAndNotReported(string objectId, string designator)
    {
        var omm = TleOmm(objectId);

        var tle = omm.ToTle();
        Assert.Equal(designator, tle.CosparId);
        Assert.Equal(designator.PadRight(8), tle.Line1.Substring(9, 8));
        Assert.Equal(objectId.Trim(), tle.ToOmm().ObjectId);
        Assert.Equal(objectId.Trim(), TrackedObject.FromOmm(omm).CosparId);
        Assert.False(ReportsObjectId(omm));
    }

    // A designator already in TLE form is written as it is (#938: 20001AB, 2020-001AB, was stripped to 001AB and refused),
    // whatever its first four digits; the validator keeps reporting it, as it is not the CCSDS form YYYY-NNNP
    [Theory]
    [InlineData("20001AB", "2020-001AB")]
    [InlineData("20001ABC", "2020-001ABC")]
    [InlineData("19561A", "2019-561A")]
    [InlineData("98067A", "1998-067A")]
    [InlineData("57001A", "1957-001A")]
    [InlineData("56999ZZZ", "2056-999ZZZ")]
    [InlineData(" 98067A ", "1998-067A")]
    public void TleForm_WrittenAsItIs(string objectId, string readBack)
    {
        var omm = TleOmm(objectId);

        var tle = omm.ToTle();
        Assert.Equal(objectId.Trim(), tle.CosparId);
        Assert.Equal(objectId.Trim().PadRight(8), tle.Line1.Substring(9, 8));
        Assert.Equal(readBack, tle.ToOmm().ObjectId);
        Assert.Equal(readBack, TrackedObject.FromOmm(omm).CosparId);

        var result = omm.Validate();
        Assert.True(result.IsValid);
        Assert.Contains(result.Infos, i => i.Path == "Metadata.ObjectId");
    }

    // The three other spellings ToTle wrote before #938 are written as before, YYNNNP (#938, decided by S. Guillet,
    // 2026-12-08): YYYYNNNP, YY-NNNP (any two-digit year, which the pivot reads back) and YYYY-NNN-P of a launch year of the
    // range, trimmed; the validator reports them with its information message, as it did, since they are not the CCSDS form
    [Theory]
    [InlineData("1998067A", "98067A", "1998-067A")]
    [InlineData("1957001ZZZ", "57001ZZZ", "1957-001ZZZ")]
    [InlineData("2056999A", "56999A", "2056-999A")]
    [InlineData("2000123A", "00123A", "2000-123A")]
    [InlineData("98-067A", "98067A", "1998-067A")]
    [InlineData("56-999ABC", "56999ABC", "2056-999ABC")]
    [InlineData("1998-067-A", "98067A", "1998-067A")]
    [InlineData("2020-001-AB", "20001AB", "2020-001AB")]
    [InlineData(" 1998067A\t", "98067A", "1998-067A")]
    public void OtherSpellings_WrittenAsBeforeAndReported(string objectId, string designator, string readBack)
    {
        var omm = TleOmm(objectId);

        var tle = omm.ToTle();
        Assert.Equal(designator, tle.CosparId);
        Assert.Equal(designator.PadRight(8), tle.Line1.Substring(9, 8));
        Assert.Equal(readBack, tle.ToOmm().ObjectId);
        Assert.Equal(readBack, TrackedObject.FromOmm(omm).CosparId);

        var result = omm.Validate();
        Assert.True(result.IsValid);
        Assert.Single(result.Infos, i => i.Path == "Metadata.ObjectId");
        Assert.False(OmmMetadata.IsStandardInternationalDesignator(objectId));
    }

    // The validator's message is information under WarnOnMissingOptionalFields only, as before
    [Theory]
    [InlineData("2020-1A")]
    [InlineData("1998-067a")]
    [InlineData("1998-+67A")]
    public void Validate_WithoutWarnOnMissingOptionalFields_NotReported(string objectId)
    {
        var omm = TleOmm(objectId);

        var result = new OmmValidator { WarnOnMissingOptionalFields = false }.Validate(omm);
        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Infos, i => i.Path == "Metadata.ObjectId");
        Assert.True(ReportsObjectId(omm));
        Assert.True(Omm.TryParse(omm.ToXml(), out var parsed, new CcsdsReadOptions { WarnOnMissingOptionalFields = false }));
        Assert.Equal(objectId, parsed.ObjectId);
    }

    // The reader reads every OBJECT_ID as written, the checks on by default (an information fails no read); Parse,
    // TryParse and TryLoad
    [Theory]
    [MemberData(nameof(Refused))]
    [InlineData("20001AB")]
    [InlineData(" 1998-067A ")]
    public void Read_EveryObjectId_ReadAsWritten(string objectId)
    {
        var xml = TleOmm(objectId).ToXml();

        Assert.Equal(objectId, Omm.Parse(xml).ObjectId);
        Assert.True(Omm.TryParse(xml, out var parsed));
        Assert.Equal(objectId, parsed.ObjectId);

        var path = Path.Combine(Path.GetTempPath(), $"omm-938-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(path, xml);
            Assert.True(Omm.TryLoad(path, out var loaded));
            Assert.Equal(objectId, loaded.ObjectId);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // TLE → OMM → TLE: every designator a TLE holds comes back, the OMM it gives not reported for a year of the range
    [Theory]
    [InlineData("98067A", "1998-067A")]
    [InlineData("20001AB", "2020-001AB")]
    [InlineData("00012ABC", "2000-012ABC")]
    [InlineData("19561A", "2019-561A")]
    [InlineData("20571A", "2020-571A")]
    public void RoundTrip_TleOmmTle_DesignatorBack(string designator, string objectId)
    {
        var tle = Iss(designator);

        var omm = tle.ToOmm();
        Assert.Equal(objectId, omm.ObjectId);
        Assert.False(ReportsObjectId(omm));

        var back = omm.ToTle();
        Assert.Equal(designator, back.CosparId);
        Assert.Equal(tle.Line1.Substring(9, 8), back.Line1.Substring(9, 8));
    }

    // One rule: over every shape of both issues, a designator the validator takes is written by ToTle and read back as
    // itself, and a text ToTle refuses is reported (#939)
    [Theory]
    [MemberData(nameof(Refused))]
    [InlineData("1998-067A")]
    [InlineData(" 2020-001AB ")]
    [InlineData("20001AB")]
    [InlineData("1998067A")]
    [InlineData("98-067A")]
    [InlineData("1998-067-A")]
    [InlineData("UNKNOWN")]
    public void ValidatorAndToTle_OneRule(string objectId)
    {
        var omm = TleOmm(objectId);
        var reported = ReportsObjectId(omm);
        Tle tle = null;
        var refused = Record.Exception(() => tle = omm.ToTle());

        if (!reported)
        {
            Assert.Null(refused);
            if (tle.CosparId != null)
            {
                Assert.Equal(objectId.Trim(), tle.ToOmm().ObjectId);
            }
        }

        if (refused != null)
        {
            Assert.True(reported);
            Assert.StartsWith("OBJECT_ID ", Assert.IsType<InvalidOperationException>(refused).Message);
        }
    }

    // UNKNOWN is unchanged (#604, #764)
    [Theory]
    [InlineData("UNKNOWN")]
    [InlineData(" Unknown ")]
    public void Unknown_Unchanged(string objectId)
    {
        var omm = TleOmm(objectId);

        Assert.Null(omm.ToTle().CosparId);
        Assert.False(ReportsObjectId(omm));
    }

    // The internal syntax: its year, launch number and piece, ASCII and trimmed
    [Theory]
    [InlineData("1998-067A", 1998, "067A")]
    [InlineData(" 2100-001ZZZ\t", 2100, "001ZZZ")]
    [InlineData("0000-000A", 0, "000A")]
    public void TryReadInternationalDesignator_YyyyNnnp_Read(string objectId, int year, string launchNumberAndPiece)
    {
        Assert.True(OmmMetadata.TryReadInternationalDesignator(objectId, out var readYear, out var readRest));
        Assert.Equal(year, readYear);
        Assert.Equal(launchNumberAndPiece, readRest);
    }

    [Theory]
    [MemberData(nameof(Refused))]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("UNKNOWN")]
    public void IsStandardInternationalDesignator_RefusedShapes_False(string objectId)
    {
        Assert.False(OmmMetadata.IsStandardInternationalDesignator(objectId));
    }
}
