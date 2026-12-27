// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Linq;
using IO.Astrodynamics.Ccsds;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS.OEM;

/// <summary>The rules of CCSDS 502.0-B-3, 5.2, which the schema does not hold, and what the data model refuses.</summary>
public class OemValidatorTests
{
    // The message of OemKvnTests, whose frame TOD is outside the names the library knows, in one it knows
    private static readonly string Text = OemKvnTests.Text.Replace("REF_FRAME = TOD", "REF_FRAME = ICRF");

    private static readonly CcsdsReadOptions WithoutContent = new() { ValidateContent = false };

    [Fact]
    public void ACorrectMessage_HasNoIssue()
    {
        var result = Oem.Parse(Text).Validate();
        Assert.True(result.IsValid, result.ToString());
        Assert.Empty(result.Issues);
    }

    // The text of OemKvnTests with one change, in the second block when it is there too
    [Theory]
    [InlineData("OBJECT_ID = 2026-001A", "OBJECT_ID = 2026-002A", true, "OEM003", "Segments[1].Metadata.ObjectId")]
    [InlineData("TIME_SYSTEM = UTC", "TIME_SYSTEM = TAI", true, "OEM003", "Segments[1].Metadata.TimeSystem")]
    [InlineData("STOP_TIME = 2026-03-01T12:03:00", "STOP_TIME = 2026-03-01T11:03:00", true, "OEM001", "Segments[0].Metadata.StopTime")]
    [InlineData("USEABLE_START_TIME = 2026-03-01T12:01:00", "USEABLE_START_TIME = 2026-03-01T12:02:30", true, "OEM001", "Segments[0].Metadata.UseableStopTime")]
    [InlineData("2026-03-01T12:03:00\t", "2026-03-01T12:01:30\t", true, "OEM003", "Segments[0].States[3]")]
    [InlineData("2.25 3.25", "2.25 -3.25", true, "OEM001", "Segments[0].Covariances[0]")]
    [InlineData("REF_FRAME = EME2000", "REF_FRAME = MINE", false, "OEM002", "Segments[1].Metadata.ReferenceFrame")]
    [InlineData("INTERPOLATION = HERMITE", "INTERPOLATION = SPLINE", false, "OEM002", "Segments[0].Metadata.Interpolation")]
    [InlineData("INTERPOLATION = HERMITE\nINTERPOLATION_DEGREE = 3", "INTERPOLATION = LAGRANGE\nINTERPOLATION_DEGREE = 4", false, "OEM003", "Segments[0].States")]
    [InlineData("INTERPOLATION_DEGREE = 3", "INTERPOLATION_DEGREE = 9", false, "OEM003", "Segments[0].States")]
    [InlineData("USEABLE_START_TIME = 2026-03-01T12:01:00", "USEABLE_START_TIME = 2026-03-01T11:01:00", false, "OEM003", "Segments[0].Metadata.UseableStartTime")]
    [InlineData("STOP_TIME = 2026-03-01T12:04:00", "STOP_TIME = 2026-03-01T12:05:00", false, "OEM003", "Segments[1].States")]
    [InlineData("STOP_TIME = 2026-03-01T12:04:00", "STOP_TIME = 2026-03-01T12:03:00", false, "OEM003", "Segments[1].States")]
    [InlineData("USEABLE_STOP_TIME = 2026-060T12:02:00.5", "USEABLE_STOP_TIME = 2026-060T12:02:30", false, "OEM003", "Segments[1]")]
    [InlineData("EPOCH = 2026-03-01T12:02:00", "EPOCH = 2026-03-01T12:00:30", false, "OEM003", "Segments[0].Covariances")]
    [InlineData("EPOCH = 2026-03-01T12:02:00", "EPOCH = 2026-03-01T13:00:30", false, "OEM003", "Segments[0].Covariances")]
    public void ABrokenRule_IsReportedWhereItIs(string line, string by, bool error, string code, string path)
    {
        int at = Text.LastIndexOf(line, StringComparison.Ordinal);
        Assert.True(at >= 0);
        var text = Text.Remove(at, line.Length).Insert(at, by);
        var oem = Oem.Parse(text, WithoutContent);
        var result = oem.Validate();
        var issue = Assert.Single(result.Issues, i => i.Path == path);
        Assert.Equal((code, error ? OemValidationSeverity.Error : OemValidationSeverity.Warning), (issue.Code, issue.Severity));
        Assert.Equal(!error, result.IsValid);
        Assert.Equal(!error, oem.IsValid());
        if (error)
        {
            Assert.Contains(issue.Message, Assert.Throws<OemValidationException>(() => Oem.Parse(text)).ValidationResult!.Errors.Select(e => e.Message));
            Assert.Throws<OemValidationException>(() => oem.ToKvn());
            Assert.NotEmpty(oem.ToKvn(new CcsdsWriteOptions { ValidateContent = false }));
        }
        else
        {
            Assert.Equal(oem.ToXml(), Oem.Parse(text).ToXml());
        }
    }

    [Fact]
    public void ADegreeWithoutItsInterpolation_IsAWarning()
    {
        var text = Text.Replace("INTERPOLATION = HERMITE\n", "");
        var issue = Assert.Single(Oem.Parse(text, new CcsdsReadOptions { ValidateSchema = false }).Validate().Issues);
        Assert.Equal((OemValidationSeverity.Warning, "Segments[0].Metadata.InterpolationDegree"), (issue.Severity, issue.Path));
    }

    [Fact]
    public void AnUnknownTimeSystem_IsAWarning()
    {
        var oem = Oem.Parse(Text.Replace("TIME_SYSTEM = UTC", "TIME_SYSTEM = MRT"));
        Assert.All(oem.Validate().Issues, i => Assert.EndsWith("Metadata.TimeSystem", i.Path));
        Assert.Equal(2, oem.Validate().Issues.Count);
    }

    [Fact]
    public void TheModel_RefusesWhatNoMessageHolds()
    {
        var date = new DateTime(2026, 3, 1);
        OemMetadata Metadata(string name = "A", string id = "B", string center = "EARTH", string frame = "ICRF", string system = "UTC", int? degree = null) =>
            new(name, id, center, frame, system, date, date.AddMinutes(1), interpolationDegree: degree);
        Assert.Equal("objectName", Assert.Throws<ArgumentException>(() => Metadata(name: " ")).ParamName);
        Assert.Equal("objectId", Assert.Throws<ArgumentException>(() => Metadata(id: "")).ParamName);
        Assert.Equal("centerName", Assert.Throws<ArgumentException>(() => Metadata(center: null!)).ParamName);
        Assert.Equal("referenceFrame", Assert.Throws<ArgumentException>(() => Metadata(frame: "")).ParamName);
        Assert.Equal("timeSystem", Assert.Throws<ArgumentException>(() => Metadata(system: "")).ParamName);
        Assert.Equal("interpolationDegree", Assert.Throws<ArgumentOutOfRangeException>(() => Metadata(degree: 0)).ParamName);
        Assert.Equal("yDot", Assert.Throws<ArgumentOutOfRangeException>(() => new OemStateVector(date, 1, 2, 3, 4, double.NaN, 6)).ParamName);
        Assert.Equal("acceleration", Assert.Throws<ArgumentOutOfRangeException>(() => new OemStateVector(date, 1, 2, 3, 4, 5, 6, new Astrodynamics.Math.Vector3(0, 0, double.PositiveInfinity))).ParamName);
        Assert.Equal("matrix", Assert.Throws<ArgumentNullException>(() => new OemCovariance(date, null!)).ParamName);
        var state = new OemStateVector(date, 1, 2, 3, 4, 5, 6);
        Assert.Equal("states", Assert.Throws<ArgumentException>(() => new OemSegment(Metadata(), [])).ParamName);
        Assert.Throws<ArgumentNullException>(() => new OemSegment(null!, [state]));
        Assert.Throws<ArgumentNullException>(() => new OemSegment(Metadata(), null!));
        var segment = new OemSegment(Metadata(), [state]);
        Assert.Throws<ArgumentNullException>(() => new Oem(null!, [segment]));
        Assert.Throws<ArgumentNullException>(() => new Oem(CcsdsHeader.CreateDefault(), null!));
        Assert.Throws<ArgumentException>(() => new Oem(CcsdsHeader.CreateDefault(), []));

        // The lists of the caller are copied
        OemStateVector[] states = [state, new OemStateVector(date.AddMinutes(1), 1, 2, 3, 4, 5, 6)];
        var copied = new OemSegment(Metadata(), states);
        states[0] = states[1];
        Assert.Same(state, copied.States[0]);
        var oem = new Oem(CcsdsHeader.CreateDefault(), [copied]);
        Assert.Equal("OEM[A, B, 1 blocks]", oem.ToString());
        Assert.Contains("2 states", copied.ToString());
        Assert.Contains("ICRF", copied.Metadata.ToString());
        Assert.Contains("Pos=", state.ToString());
        Assert.StartsWith("OemCovariance[", new OemCovariance(date, CovarianceMatrix.FromTerms(new double[21], null, null)).ToString());
    }

    // A local time is a UTC instant: another time system cannot state it
    [Fact]
    public void ALocalTime_IsWrittenInUtcOnly()
    {
        var local = DateTime.SpecifyKind(new DateTime(2026, 3, 1), DateTimeKind.Local);
        Oem Message(string system) => new(CcsdsHeader.CreateDefault(), [new OemSegment(new OemMetadata("A", "B", "EARTH", "ICRF", system, local, local.AddMinutes(1)),
            [new OemStateVector(local, 1, 2, 3, 4, 5, 6), new OemStateVector(local.AddMinutes(1), 1, 2, 3, 4, 5, 6)])]);
        Assert.Contains($"\n{local.ToUniversalTime():yyyy-MM-ddTHH:mm:ss.fffffff} 1.0", Message("UTC").ToKvn());
        Assert.Throws<ArgumentException>(() => Message("TAI").ToKvn());
        Assert.Throws<ArgumentException>(() => Message("TAI").ToXml());
    }
}
