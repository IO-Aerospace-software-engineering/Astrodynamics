// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.CCSDS;

/// <summary>
/// The ITRF names of the CCSDS messages and the Earth's body-fixed frame of the process (#994, choice E): every ITRF name
/// of <c>REF_FRAME</c> is read as the Earth's frame, the ITRS of the Earth orientation parameters when they are set,
/// SPICE's ITRF93 otherwise, bit for bit as before; a state in the ITRS is written <c>ITRF2000</c> in an OPM or OMM and
/// <c>ITRF</c> in a CDM.
/// </summary>
[Collection(nameof(EarthOrientationCollection))]
public class CcsdsEarthFixedFrameTests
{
    private readonly ITestOutputHelper _output;

    // Inside the EOP excerpt of 2025 to 2027 and the coverage of earth_latest_high_prec.bpc (to 2026-05-11)
    private static readonly DateTime EpochUtc = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Vector3 Position = new(6_778_137.0, 1000.0, -2000.0);
    private static readonly Vector3 Velocity = new(10.0, 6_000.0, 4_300.0);

    public CcsdsEarthFixedFrameTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    /// <summary>Every ITRF name, as written and in other letter cases and blanks (#749).</summary>
    public static TheoryData<string> ItrfNames => new()
    {
        "ITRF93", "ITRF", "ITRF-93", "ITRF-97", "ITRF2000", "ITRF2005", "ITRF2008", "ITRF2014", "ITRF2020", " itrf2020 ",
        "Itrf-93"
    };

    private static Opm OpmOf(string referenceFrame, Vector3 position, Vector3 velocity)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var source = Opm.CreateFromStateVector("SAT", "2026-001A",
            new StateVector(position, velocity, earth, new TimeSystem.Time(EpochUtc, TimeScale.UTC), Frames.Frame.ICRF), "TEST");
        return new Opm(source.Header, new OpmMetadata("SAT", "2026-001A", "EARTH", referenceFrame, "UTC"), source.Data);
    }

    private static Omm OmmOf(string referenceFrame) => Omm.CreateMinimal("SAT", "2026-001A", "EARTH", referenceFrame, "UTC", "DSST",
        MeanElements.CreateWithMeanMotion(EpochUtc, 15.5, 0.001, 51.6, 120.0, 90.0, 30.0), "TEST");

    [Theory]
    [MemberData(nameof(ItrfNames))]
    public void EveryItrfName_WithoutTheSetting_IsItrf93AsBefore(string name)
    {
        Assert.Null(Configuration.Instance.EarthOrientationParameters);

        // The OPM and the OMM: SPICE's ITRF93, a plain frame, the Earth's frame without the setting
        var state = OpmOf(name, Position, Velocity).ToStateVector();
        Assert.Equal(typeof(Frames.Frame), state.Frame.GetType());
        Assert.Equal("ITRF93", state.Frame.Name);
        Assert.Equal(new CelestialBody(PlanetsAndMoons.Earth).Frame, state.Frame);
        Assert.Equal(Position, state.Position);
        Assert.Equal(Velocity, state.Velocity);

        var elements = OmmOf(name).ToMeanElements();
        Assert.Equal(typeof(Frames.Frame), elements.Frame.GetType());
        Assert.Equal("ITRF93", elements.Frame.Name);
    }

    [Fact]
    [Trait("Category", "Validation")] // sxform_c of CspiceDirect: the Linux build exports it
    public void Itrf93_WithoutTheSetting_IsSpicesItrf93()
    {
        // The state rotated to ICRF by SPICE's ITRF93, sxform_c at the epoch
        var state = OpmOf("ITRF93", Position, Velocity).ToStateVector();
        var inertial = state.ToFrame(Frames.Frame.ICRF);
        double et = state.Epoch.ToTdb().TimeSpanFromJ2000().TotalSeconds;
        var m = Body.CspiceDirect.Sxform("ITRF93", "J2000", et);
        double[] fixedState = [Position.X, Position.Y, Position.Z, Velocity.X, Velocity.Y, Velocity.Z];
        var expected = new double[6];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
                expected[i] += m[6 * i + j] * fixedState[j];
        }

        Assert.True((inertial.Position - new Vector3(expected[0], expected[1], expected[2])).Magnitude() < 1e-6);
        Assert.True((inertial.Velocity - new Vector3(expected[3], expected[4], expected[5])).Magnitude() < 1e-9);
    }

    [Theory]
    [MemberData(nameof(ItrfNames))]
    public void EveryItrfName_WithTheSetting_IsTheItrsOfTheProcess(string name)
    {
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var itrs = Configuration.Instance.EarthFixedFrame;

        // An explicit ITRF93 too: the Earth's frame of the process, the numbers as given
        var state = OpmOf(name, Position, Velocity).ToStateVector();
        Assert.Same(itrs, state.Frame);
        Assert.Same(new CelestialBody(PlanetsAndMoons.Earth).Frame, state.Frame);
        Assert.Equal(Position, state.Position);
        Assert.Equal(Velocity, state.Velocity);

        Assert.Same(itrs, OmmOf(name).ToMeanElements().Frame);
    }

    [Fact]
    public void OtherNames_KeepTheirFrames_WithTheSetting()
    {
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        Assert.Same(Frames.Frame.ICRF, OpmOf("EME2000", Position, Velocity).ToStateVector().Frame);
        Assert.Same(Frames.Frame.TEME, OpmOf("TEME", Position, Velocity).ToStateVector().Frame);
        Assert.Equal("ECLIPJ2000", OpmOf("ECLIPJ2000", Position, Velocity).ToStateVector().Frame.Name);
        Assert.IsNotType<ItrsFrame>(OpmOf("ITRS", Position, Velocity).ToStateVector().Frame);
    }

    [Fact]
    public void ToCcsdsName_OfTheItrs_IsItrf2000_OtherFramesAsBefore()
    {
        Assert.Equal("ITRF2000", CcsdsFrameNames.ToCcsdsName(new ItrsFrame(EarthOrientation.From2025.Value), CcsdsReferenceFrame.ICRF));
        Assert.Equal("ITRF93", CcsdsFrameNames.ToCcsdsName(Frames.Frame.ITRF93, CcsdsReferenceFrame.ICRF));
        foreach (var frame in new[] { Frames.Frame.ICRF, Frames.Frame.GCRF, new Frames.Frame("j2000") })
        {
            Assert.Equal("ICRF", CcsdsFrameNames.ToCcsdsName(frame, CcsdsReferenceFrame.ICRF));
            Assert.Equal("GCRF", CcsdsFrameNames.ToCcsdsName(frame, CcsdsReferenceFrame.GCRF));
        }

        Assert.Equal("TEME", CcsdsFrameNames.ToCcsdsName(Frames.Frame.TEME, CcsdsReferenceFrame.ICRF));
        // A plain frame named ITRS is not the ITRS of a provider: its own name, as before
        Assert.Equal("ITRS", CcsdsFrameNames.ToCcsdsName(new Frames.Frame("ITRS"), CcsdsReferenceFrame.ICRF));
    }

    [Fact]
    public void AStateInTheItrs_WrittenToAnOpm_IsReadBackInTheItrs_BitForBit()
    {
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var itrs = Configuration.Instance.EarthFixedFrame!;
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var epoch = new TimeSystem.Time(EpochUtc, TimeScale.UTC);
        var state = new StateVector(Position, Velocity, earth, epoch, itrs);

        var opm = Opm.CreateFromStateVector("SAT", "2026-001A", state, "TEST");
        Assert.Equal("ITRF2000", opm.Metadata.ReferenceFrame);
        Assert.Equal(CcsdsReferenceFrame.ITRF2000, opm.Metadata.ReferenceFrameEnum);
        var xml = opm.ToXml();
        Assert.Contains("<REF_FRAME>ITRF2000</REF_FRAME>", xml);

        var read = Opm.Parse(xml).ToStateVector();
        Assert.Same(itrs, read.Frame);
        Assert.Equal(Position, read.Position);
        Assert.Equal(Velocity, read.Velocity);
        LabelAssert.Equal(epoch, read.Epoch);
    }

    [Fact]
    public void AnOmmInTheItrs_IsReadBackInTheItrs_BitForBit()
    {
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var itrs = Configuration.Instance.EarthFixedFrame!;
        var omm = OmmOf(CcsdsFrameNames.ToCcsdsName(itrs, CcsdsReferenceFrame.ICRF));
        var xml = omm.ToXml();
        Assert.Contains("<REF_FRAME>ITRF2000</REF_FRAME>", xml);

        var expected = omm.ToMeanElements();
        var read = Omm.Parse(xml).ToMeanElements();
        Assert.Same(itrs, read.Frame);
        Assert.Equal(expected.MeanMotion(), read.MeanMotion());
        Assert.Equal(expected.Eccentricity(), read.Eccentricity());
        Assert.Equal(expected.Inclination(), read.Inclination());
        Assert.Equal(expected.AscendingNode(), read.AscendingNode());
        Assert.Equal(expected.ArgumentOfPeriapsis(), read.ArgumentOfPeriapsis());
        Assert.Equal(expected.MeanAnomaly(), read.MeanAnomaly());
    }

    public static TheoryData<string> AllItrfNames => new()
    {
        "ITRF93", "ITRF", "ITRF-93", "ITRF-97", "ITRF2000", "ITRF2005", "ITRF2008", "ITRF2014", "ITRF2020"
    };

    [Theory]
    [MemberData(nameof(AllItrfNames))]
    public void Validators_AreSilentForEveryItrfName(string name)
    {
        Assert.DoesNotContain(OpmOf(name, Position, Velocity).Validate().Warnings, w => w.Path == "Metadata.ReferenceFrame");
        Assert.DoesNotContain(OmmOf(name).Validate().Warnings, w => w.Path == "Metadata.ReferenceFrame");
    }

    [Fact]
    public void Validators_StillWarnForItrs()
    {
        Assert.Contains(OpmOf("ITRS", Position, Velocity).Validate().Warnings,
            w => w.Path == "Metadata.ReferenceFrame" && w.Message.Contains("'ITRS'"));
        var omm = Assert.Single(OmmOf("ITRS").Validate().Warnings, w => w.Path == "Metadata.ReferenceFrame");
        Assert.Contains("'ITRS'", omm.Message);
        Assert.Contains("ITRF2020", omm.Message);
    }

    [Fact]
    public void ReferenceFrameEnum_ParsesEveryItrfName_TrimmedInAnyCase()
    {
        var expected = new Dictionary<string, CcsdsReferenceFrame>
        {
            ["ITRF93"] = CcsdsReferenceFrame.ITRF93, ["ITRF"] = CcsdsReferenceFrame.ITRF, ["ITRF-93"] = CcsdsReferenceFrame.Itrf1993,
            ["ITRF-97"] = CcsdsReferenceFrame.Itrf1997, ["ITRF2000"] = CcsdsReferenceFrame.ITRF2000,
            ["ITRF2005"] = CcsdsReferenceFrame.ITRF2005, ["ITRF2008"] = CcsdsReferenceFrame.ITRF2008,
            ["ITRF2014"] = CcsdsReferenceFrame.ITRF2014, ["ITRF2020"] = CcsdsReferenceFrame.ITRF2020
        };
        foreach (var (name, frame) in expected)
        {
            Assert.Equal(frame, OpmOf(" " + name.ToLowerInvariant() + " ", Position, Velocity).Metadata.ReferenceFrameEnum);
            Assert.Equal(frame, OmmOf(name).Metadata.ReferenceFrameEnum);
            Assert.True(CcsdsFrameNames.IsItrf(frame));
        }

        Assert.Equal(9, Enum.GetValues<CcsdsReferenceFrame>().Count(CcsdsFrameNames.IsItrf));
        Assert.False(CcsdsFrameNames.IsItrf(CcsdsReferenceFrame.ICRF));
        Assert.Null(OpmOf("ITRS", Position, Velocity).Metadata.ReferenceFrameEnum);
    }

    private static Cdm CdmOf(CdmReferenceFrame frame, bool covariance)
    {
        CdmSegment Segment(CdmObjectRole role, Vector3 position, Vector3 velocity) => new()
        {
            Metadata = new CdmParticipantMetadata
            {
                Object = role, ObjectDesignator = role == CdmObjectRole.Object1 ? "12345" : "23456", CatalogName = "SATCAT",
                ObjectName = role.ToString(), InternationalDesignator = "2026-001A", EphemerisName = "NONE",
                CovarianceMethod = CdmCovarianceMethod.Calculated, Maneuverable = CdmManeuverable.Yes, ReferenceFrame = frame
            },
            Data = new CdmData
            {
                StateVector = new CdmStateVector { PositionMeters = position, VelocityMetersPerSecond = velocity },
                CovarianceMatrix = covariance
                    ? CdmCovarianceMatrix.FromRtnCovariance(Matrix.Create(6, 6, (i, j) =>
                        i == j ? (i < 3 ? 100.0 * (i + 1) : 1.0e-4 * (i - 2)) : i < 3 && j < 3 ? 20.0 : 0.0))
                    : null
            }
        };

        return new Cdm(new CdmHeader { CreationDateUtc = EpochUtc.AddHours(-6.0), Originator = "TEST", MessageId = "ITRS" },
            new CdmRelativeMetadataData { TcaUtc = EpochUtc, MissDistanceMeters = 500.0 },
            new List<CdmSegment>
            {
                Segment(CdmObjectRole.Object1, Position, Velocity),
                Segment(CdmObjectRole.Object2, Position + new Vector3(500.0, 0.0, 0.0), Velocity)
            });
    }

    [Fact]
    public void CdmReferenceFrame_OfTheItrs_IsItrf_APlainItrsStillRefused()
    {
        Assert.Equal(CdmReferenceFrame.Itrf, CdmExporter.MapReferenceFrame(new ItrsFrame(EarthOrientation.From2025.Value)));
        Assert.Equal(CdmReferenceFrame.Itrf, CdmExporter.MapReferenceFrame(Frames.Frame.ITRF93));
        Assert.Equal(CdmReferenceFrame.Gcrf, CdmExporter.MapReferenceFrame(Frames.Frame.ICRF));
        Assert.Throws<InvalidOperationException>(() => CdmExporter.MapReferenceFrame(new Frames.Frame("ITRS")));
    }

    [Fact]
    public void ACdmInTheItrs_RoundTripsInTheItrs()
    {
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var itrs = Configuration.Instance.EarthFixedFrame!;
        var cdm = CdmOf(CdmExporter.MapReferenceFrame(itrs), covariance: true);
        var xml = cdm.ToXml(new CcsdsWriteOptions { ValidateContent = false });
        Assert.Contains("REF_FRAME>ITRF</", xml);

        var parsed = Cdm.Parse(xml, new CcsdsReadOptions { ValidateSchema = false, ValidateContent = false });
        Assert.Equal(CdmReferenceFrame.Itrf, parsed.Segments[0].Metadata!.ReferenceFrame);
        var read = parsed.ToStateVector(CdmObjectRole.Object1);
        Assert.Same(itrs, read.Frame);
        Assert.Equal(Position, read.Position);
        Assert.Equal(Velocity, read.Velocity);
        // A round trip: the covariance read back is the one of the CDM before it was written (its rotation into the ITRS is
        // checked against the ITRS directly by CdmToStateVector_Itrf_WithTheSetting_IsInTheItrs_RotatedByIt)
        Assert.Equal(cdm.ToStateVector(CdmObjectRole.Object1).Covariance, read.Covariance);
    }

    [Fact]
    [Trait("Category", "Validation")] // sxform_c of CspiceDirect: the Linux build exports it
    public void CdmToStateVector_Itrf_WithTheSetting_IsInTheItrs_RotatedByIt()
    {
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var itrs = Configuration.Instance.EarthFixedFrame!;
        var s1 = CdmOf(CdmReferenceFrame.Itrf, covariance: true).ToStateVector(CdmObjectRole.Object1);
        Assert.Same(itrs, s1.Frame);
        Assert.Equal(Position, s1.Position);
        Assert.Equal(Velocity, s1.Velocity);

        // To ICRF by the ITRS of the parameters (ItrsFrame.ToFrame), not by SPICE's ITRF93
        var epoch = new TimeSystem.Time(EpochUtc, TimeScale.UTC);
        var orientation = itrs.ToFrame(Frames.Frame.ICRF, epoch);
        var omega = orientation.AngularVelocity.Rotate(orientation.Rotation);
        var expectedPosition = Position.Rotate(orientation.Rotation);
        var expectedVelocity = Velocity.Rotate(orientation.Rotation) - omega.Cross(expectedPosition);
        var inertial = s1.ToFrame(Frames.Frame.ICRF);
        Assert.Equal(expectedPosition, inertial.Position);
        Assert.Equal(expectedVelocity, inertial.Velocity);

        // Away from SPICE's ITRF93 by the ITRS − ITRF93 rotation
        double et = epoch.ToTdb().TimeSpanFromJ2000().TotalSeconds;
        var m = Body.CspiceDirect.Sxform("ITRF93", "J2000", et);
        var itrf93 = new Vector3(m[0] * Position.X + m[1] * Position.Y + m[2] * Position.Z,
            m[6] * Position.X + m[7] * Position.Y + m[8] * Position.Z,
            m[12] * Position.X + m[13] * Position.Y + m[14] * Position.Z);
        double offset = (inertial.Position - itrf93).Magnitude();
        _output.WriteLine($"MEASURE CdmToStateVector ITRS - ITRF93 position at 6778 km, 2026-03-01: {offset:R} m");
        Assert.True(offset > 0.0);
        // To be set from Linux, Windows and macOS arm64 (twice the worst); twice the Linux value meanwhile
        Assert.True(offset < 1.4, $"{offset:R} m");

        // The covariance carried into the ITRS: back in ICRF it is the RTN covariance turned on the inertial state
        var rtn = CdmOf(CdmReferenceFrame.Itrf, covariance: true).Segments[0].Data!.CovarianceMatrix!.StateCovarianceRtn;
        var expectedCovariance = new StateVector(inertial.Position, inertial.Velocity, s1.Observer, epoch, Frames.Frame.ICRF)
            .RotateCovarianceFromRtn(rtn);
        var actual = s1.ToFrame(Frames.Frame.ICRF).Covariance!.Value;
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                double scale = System.Math.Sqrt(expectedCovariance[i, i] * expectedCovariance[j, j]);
                Assert.True(System.Math.Abs(actual[i, j] - expectedCovariance[i, j]) <= 1.0e-12 * scale,
                    $"({i}, {j}): {actual[i, j]:R} against {expectedCovariance[i, j]:R}");
            }
        }
    }

    [Fact]
    public void CdmToStateVector_Itrf_WithoutTheSetting_IsItrf93AsBefore()
    {
        Assert.Null(Configuration.Instance.EarthOrientationParameters);
        var s1 = CdmOf(CdmReferenceFrame.Itrf, covariance: true).ToStateVector(CdmObjectRole.Object1);
        Assert.Same(Frames.Frame.ITRF93, s1.Frame);
        Assert.NotNull(s1.Covariance);
        Assert.Same(Frames.Frame.ITRF93, CdmOf(CdmReferenceFrame.Itrf, covariance: false).ToStateVector(CdmObjectRole.Object1).Frame);
    }
}
