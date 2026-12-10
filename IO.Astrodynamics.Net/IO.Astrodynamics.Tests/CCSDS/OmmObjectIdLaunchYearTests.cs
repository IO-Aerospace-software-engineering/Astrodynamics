// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS;

/// <summary>
/// The launch year of an <c>OBJECT_ID</c> (#917, decided by S. Guillet, 2026-12-07): one range, 1957 to 2056, for the
/// conversion of <see cref="Omm.ToTle"/> to the designator of a TLE and for the validator, the years the two-digit year of
/// columns 10-11 holds, which <see cref="Tle.ToOmm"/> reads back (pivot 57, SGP4's <c>getelm_c</c> <c>FRSTYR</c>, the range
/// of #880 for the epoch). Before, the conversion stripped the century of 1957 to 2099, so 2057 to 2099 were written as
/// 1957 to 1999, and the validator accepted 1957 to 2100. A year outside the range keeps the failure of its path: the
/// <see cref="InvalidOperationException"/> naming <c>OBJECT_ID</c> from <see cref="Omm.ToTle"/> (#945; the
/// <see cref="ArgumentException"/> naming <c>cosparId</c> of <see cref="Tle.Create"/> before 11.4.0), the
/// information message of the validator; the reader reads it, and <see cref="Omm.IsTleCompatible"/> does not check it.
/// </summary>
public class OmmObjectIdLaunchYearTests
{
    public OmmObjectIdLaunchYearTests()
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

    // The bounds: 1957 is 57, 2056 is 56, the two ends of the pivot
    [Theory]
    [InlineData("1957-001A", "57001A")]
    [InlineData("2056-001A", "56001A")]
    [InlineData("1998-067A", "98067A")]
    [InlineData("2000-012ABC", "00012ABC")]
    public void ToTle_LaunchYearInRange_WritesItsTwoDigits(string objectId, string designator)
    {
        var omm = TleOmm(objectId);

        Assert.True(omm.IsTleCompatible);
        var tle = omm.ToTle();

        Assert.Equal(designator, tle.CosparId);
        Assert.Equal(designator.PadRight(8), tle.Line1.Substring(9, 8));
        // Read back as the year written
        Assert.Equal(objectId, tle.ToOmm().ObjectId);
    }

    // Outside 1957 to 2056 the two-digit year would read back as another century (2057 as 1957, 2099 as 1999), or holds
    // no century at all (1956, 2100): ToTle refuses the designator naming OBJECT_ID, as its other keywords (#917: 2057 to
    // 2099 were written a century off; #945: before 11.4.0, the ArgumentException of Tle.Create naming cosparId);
    // IsTleCompatible does not check it, as it does not check EPOCH (#880)
    [Theory]
    [InlineData("1956-001A")]
    [InlineData("2057-001A")]
    [InlineData("2099-001A")]
    [InlineData("2100-001A")]
    [InlineData("1900-365ZZZ")]
    public void ToTle_LaunchYearOutsideRange_ThrowsNamingObjectId(string objectId)
    {
        var omm = TleOmm(objectId);

        Assert.True(omm.IsTleCompatible);
        var ex = Assert.Throws<InvalidOperationException>(() => omm.ToTle());
        Assert.StartsWith($"OBJECT_ID '{objectId}' cannot be represented in a TLE: its launch year", ex.Message);
        // The OBJECT_ID as written, not a text made from it (#938: before, the hyphen removed, 2057001A)
        Assert.Contains($"'{objectId}'", ex.Message);
    }

    // The internal conversion: a four-digit year in range loses its century, one outside keeps the text as written, which
    // no TLE designator holds (#938: the hyphen kept, so that no text it gives is a designator in TLE form)
    [Theory]
    [InlineData("1956-001A", "1956-001A")]
    [InlineData("1957-001A", "57001A")]
    [InlineData("2056-001A", "56001A")]
    [InlineData("2057-001A", "2057-001A")]
    [InlineData("2099-001A", "2099-001A")]
    [InlineData("2100-001A", "2100-001A")]
    public void ConvertObjectIdToCosparId_StripsTheCenturyOfTheRangeOnly(string objectId, string expected)
    {
        Assert.Equal(expected, Omm.ConvertObjectIdToCosparId(objectId));
    }

    // A designator already in TLE form whose first four digits are not a year of the range is written as it is: 20571AB
    // (2020-571AB) is not read as a launch year 2057, and reads back as 2020 (#917: before, 2057 was stripped, "571AB")
    [Fact]
    public void ToTle_TleFormDesignatorOfFourDigitsOutsideRange_WrittenAsItIs()
    {
        var tle = TleOmm("20571AB").ToTle();

        Assert.Equal("20571AB", tle.CosparId);
        Assert.Equal("2020-571AB", tle.ToOmm().ObjectId);
    }

    // TrackedObject.FromOmm converts through ToTle, and so throws its exception
    [Theory]
    [InlineData("2057-001A")]
    [InlineData("1956-001A")]
    public void TrackedObjectFromOmm_LaunchYearOutsideRange_ThrowsNamingObjectId(string objectId)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => IO.Astrodynamics.Body.TrackedObject.FromOmm(TleOmm(objectId)));
        Assert.StartsWith($"OBJECT_ID '{objectId}' cannot be represented in a TLE", ex.Message);
    }

    // TLE → OMM → TLE at the bounds of the pivot: 57 is 1957, 56 is 2056, and back
    [Theory]
    [InlineData("57001A", "1957-001A")]
    [InlineData("56001A", "2056-001A")]
    [InlineData("57999ZZZ", "1957-999ZZZ")]
    [InlineData("56999ZZZ", "2056-999ZZZ")]
    public void RoundTrip_TleOmmTle_AtTheBounds(string designator, string objectId)
    {
        var tle = Iss(designator);

        var omm = tle.ToOmm();
        Assert.Equal(objectId, omm.ObjectId);
        Assert.False(ReportsObjectId(omm));

        var back = omm.ToTle();
        Assert.Equal(designator, back.CosparId);
        Assert.Equal(tle.Line1.Substring(9, 8), back.Line1.Substring(9, 8));
    }

    // The validator: the same range, an information message outside it (#917: before, 1957 to 2100)
    [Theory]
    [InlineData("1956-001A", true)]
    [InlineData("1957-001A", false)]
    [InlineData("2056-001A", false)]
    [InlineData("2057-001A", true)]
    [InlineData("2099-001A", true)]
    [InlineData("2100-001A", true)]
    public void Validate_LaunchYear_ReportsOutsideTheRange(string objectId, bool reported)
    {
        var omm = TleOmm(objectId);

        var result = omm.Validate();

        Assert.True(result.IsValid);
        Assert.Equal(reported, result.Infos.Any(i => i.Path == "Metadata.ObjectId"));
        Assert.DoesNotContain(result.Warnings, w => w.Path == "Metadata.ObjectId");
        Assert.DoesNotContain(result.Errors, e => e.Path == "Metadata.ObjectId");
        if (reported)
        {
            var info = result.Infos.Single(i => i.Path == "Metadata.ObjectId");
            Assert.Contains(objectId, info.Message);
            Assert.Contains("1957 to 2056", info.Message);
        }
    }

    // The reader reads every year, the validator's message an information that fails no read: Parse, TryParse and
    // TryLoad with the default checks, the schema and the content
    [Theory]
    [InlineData("1956-001A")]
    [InlineData("1957-001A")]
    [InlineData("2056-001A")]
    [InlineData("2057-001A")]
    [InlineData("2099-001A")]
    [InlineData("2100-001A")]
    public void Read_LaunchYear_ReadsEveryYear(string objectId)
    {
        var xml = TleOmm(objectId).ToXml();

        Assert.Equal(objectId, Omm.Parse(xml).ObjectId);
        Assert.True(Omm.TryParse(xml, out var parsed));
        Assert.Equal(objectId, parsed.ObjectId);

        var path = Path.Combine(Path.GetTempPath(), $"omm-917-{Guid.NewGuid():N}.xml");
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

    // UNKNOWN is unchanged (#604, #764): the blank designator, and no information message
    [Theory]
    [InlineData("UNKNOWN")]
    [InlineData(" unknown ")]
    public void UnknownObjectId_Unchanged(string objectId)
    {
        var omm = TleOmm(objectId);

        Assert.Null(omm.ToTle().CosparId);
        Assert.False(ReportsObjectId(omm));
    }
}
