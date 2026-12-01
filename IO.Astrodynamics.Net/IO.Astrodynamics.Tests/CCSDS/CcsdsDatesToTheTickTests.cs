// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using System.Xml.Linq;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Math;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS;

/// <summary>
/// The dates of the OPM and OMM writers to the tick (#748): each keyword written with the seven fraction digits of the
/// 100 ns tick, as the CDM writer, and read back to the tick. Before, the writers wrote six digits and a date read back up
/// to 0.9 µs early (2024-01-15T12:00:00.1234567 written 12:00:00.123456, read 0.7 µs early; measured on a060003).
/// </summary>
public class CcsdsDatesToTheTickTests
{
    // A round date for the keywords a case does not test
    private static readonly DateTime Round = new(2024, 1, 15, 12, 0, 0, DateTimeKind.Utc);

    // The date of the keyword under test: a non-zero seventh fraction digit
    private static readonly DateTime Tick = Round.AddTicks(1234567);

    private const string TickText = "2024-01-15T12:00:00.1234567";

    private static string Text(string xml, string keyword)
    {
        return XDocument.Parse(xml).Descendants().Single(e => e.Name.LocalName == keyword).Value;
    }

    private static DateTime On(string keyword, string tested) => keyword == tested ? Tick : Round;

    private static Opm CreateOpm(string keyword)
    {
        var maneuver = OpmManeuverParameters.CreateImpulsive(On("MAN_EPOCH_IGNITION", keyword), new Vector3(0.001, 0.0, 0.0));
        var data = new OpmData(new OpmStateVector(On("EPOCH", keyword), 6678.0, 0.0, 0.0, 0.0, 7.7, 0.0),
            maneuvers: new[] { maneuver });
        return new Opm(new CcsdsHeader(On("CREATION_DATE", keyword), "IO.Astrodynamics.Tests"),
            new OpmMetadata("SAT", "2010-001A", "EARTH", "ICRF", "UTC", On("REF_FRAME_EPOCH", keyword)), data);
    }

    private static Omm CreateOmm(string keyword)
    {
        var elements = MeanElements.CreateWithMeanMotion(On("EPOCH", keyword), 15.5, 0.0005, 51.6, 10.0, 20.0, 30.0);
        return new Omm(new CcsdsHeader(On("CREATION_DATE", keyword), "IO.Astrodynamics.Tests"),
            new OmmMetadata("SAT", "2010-001A", "EARTH", "TEME", "UTC", "SGP4", On("REF_FRAME_EPOCH", keyword)),
            OmmData.CreateMinimal(elements));
    }

    private static DateTime OpmDate(Opm opm, string keyword) => keyword switch
    {
        "EPOCH" => opm.Data.StateVector.Epoch,
        "REF_FRAME_EPOCH" => opm.Metadata.ReferenceFrameEpoch!.Value,
        "MAN_EPOCH_IGNITION" => opm.Data.Maneuvers[0].ManEpochIgnition,
        _ => opm.Header.CreationDate
    };

    private static DateTime OmmDate(Omm omm, string keyword) => keyword switch
    {
        "EPOCH" => omm.Data.MeanElements.Epoch,
        "REF_FRAME_EPOCH" => omm.Metadata.ReferenceFrameEpoch!.Value,
        _ => omm.Header.CreationDate
    };

    [Theory]
    [InlineData("EPOCH")]
    [InlineData("REF_FRAME_EPOCH")]
    [InlineData("MAN_EPOCH_IGNITION")]
    [InlineData("CREATION_DATE")]
    public void Opm_DateWithASeventhDigit_WrittenToTheTick_AndReadBackToTheTick(string keyword)
    {
        var xml = CreateOpm(keyword).ToXml();

        Assert.Equal(TickText, Text(xml, keyword));
        var read = Opm.Parse(xml);
        Assert.Equal(Tick.Ticks, OpmDate(read, keyword).Ticks);
    }

    [Theory]
    [InlineData("EPOCH")]
    [InlineData("REF_FRAME_EPOCH")]
    [InlineData("CREATION_DATE")]
    public void Omm_DateWithASeventhDigit_WrittenToTheTick_AndReadBackToTheTick(string keyword)
    {
        var xml = CreateOmm(keyword).ToXml();

        Assert.Equal(TickText, Text(xml, keyword));
        var read = Omm.Parse(xml);
        Assert.Equal(Tick.Ticks, OmmDate(read, keyword).Ticks);
    }

    // The seven digits pass the NDM/XML 4.0.0 schema of the message (epochType: (\.\d*)?), in the form the writers write
    // (unqualified) and wrapped in an ndm or not
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Opm_and_Omm_DatesToTheTick_PassTheSchema(bool wrapInNdm)
    {
        var options = new CcsdsWriteOptions { WrapInNdmContainer = wrapInNdm };
        var opmXml = CreateOpm("EPOCH").ToXml(options);
        var ommXml = CreateOmm("EPOCH").ToXml(options);

        var schema = new CcsdsReadOptions { ValidateSchema = true, ValidateContent = false };
        Assert.Equal(Tick.Ticks, Opm.Parse(opmXml, schema).Data.StateVector.Epoch.Ticks);
        Assert.Equal(Tick.Ticks, Omm.Parse(ommXml, schema).Data.MeanElements.Epoch.Ticks);
    }

    // One helper for the three writers: the CDM's text unchanged, the seven digits then Z
    [Fact]
    public void Format_WritesTheSevenDigitsOfTheTick()
    {
        Assert.Equal(TickText, CcsdsDates.Format(Tick));
        Assert.Equal("0001-01-01T00:00:00.0000000", CcsdsDates.Format(DateTime.MinValue));
        Assert.Equal("9999-12-31T23:59:59.9999999", CcsdsDates.Format(DateTime.MaxValue));
    }
}
