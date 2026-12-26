// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS;

/// <summary>
/// The messages in EME2000 read in the ICRF, 23 mas away (choice E of the design of #1097, decided by S. Guillet,
/// 2026-12-26): the state, the covariance and the maneuvers of an OPM, the mean elements of an OMM, the states of a CDM.
/// </summary>
/// <remarks>
/// The rotation and the turned states are SOFA's (<c>tools/sofa_reference/eme2000_ref.c</c>, <c>iauBp06</c>). Orekit 13.1.9.1
/// gives the same states within 4.6e-5 m and 1e-8 m/s (its EME2000 to its GCRF).
/// </remarks>
public class CcsdsEme2000Tests
{
    private static readonly DateTime Epoch = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    // GCRS -> EME2000, iauBp06 at J2000
    private static readonly double[,] Bias =
    {
        { 9.99999999999994116e-01, -7.07836896097155613e-08, 8.05621397761318608e-08 },
        { 7.07836869463767627e-08, 9.99999999999996891e-01, 3.30594373543213749e-08 },
        { -8.05621421162005748e-08, -3.30594316921839493e-08, 9.99999999999996225e-01 }
    };

    // The rounding of a rotation: a few units in the last place of the magnitude (1.9e-9 m at 7 000 km, 1.5e-8 m in GEO)
    private const double Rounding = 1.0e-15;

    public CcsdsEme2000Tests()
    {
        TestKernels.EnsureSolarSystem();
    }

    /// <summary>A state in EME2000, then in the ICRF by SOFA, then how far the position moves (m).</summary>
    public static TheoryData<double[], double[], double> States => new()
    {
        { Leo, LeoIcrf, 0.3055 },
        {
            [42164000.0, 1250.5, -830.25, -0.0913, 3074.66, 1.25],
            [42164000.000155151, 1247.5155039588851, -826.85313659764961, -0.091082464931770565, 3074.6599999651285, 1.2501016391743278], 4.522
        }
    };

    private static readonly double[] Leo = [-3812441.7, 5190331.25, 2201004.5, -5211.0037, -4602.1145, 1842.0091];

    private static readonly double[] LeoIcrf =
        [-3812441.5099268327, 5190331.4470947161, 2201004.3644509614, -5211.0041741508003, -4602.1141920416912, 1842.0085280470685];

    private static Vector3 Position(double[] state) => new(state[0], state[1], state[2]);
    private static Vector3 Velocity(double[] state) => new(state[3], state[4], state[5]);

    private static Vector3 ToIcrf(Vector3 v) => new(
        Bias[0, 0] * v.X + Bias[1, 0] * v.Y + Bias[2, 0] * v.Z,
        Bias[0, 1] * v.X + Bias[1, 1] * v.Y + Bias[2, 1] * v.Z,
        Bias[0, 2] * v.X + Bias[1, 2] * v.Y + Bias[2, 2] * v.Z);

    // The covariance turned by the rotation of the frames, the same on the position and on the velocity
    private static Matrix ToIcrf(Matrix covariance)
    {
        var turn = Matrix.Create(6, 6, (i, j) => i / 3 == j / 3 ? Bias[j % 3, i % 3] : 0.0);
        return turn.Multiply(covariance).Multiply(turn.Transpose());
    }

    private static void AssertClose(Vector3 expected, Vector3 actual) =>
        Assert.InRange((expected - actual).Magnitude(), 0.0, Rounding * expected.Magnitude());

    private static void AssertClose(Matrix expected, Matrix actual)
    {
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                double scale = System.Math.Sqrt(expected[i, i] * expected[j, j]);
                Assert.InRange(System.Math.Abs(expected[i, j] - actual[i, j]) / scale, 0.0, 10.0 * Rounding);
            }
        }
    }

    // A full covariance, in m², m²/s and m²/s²: a diagonal and a coupling of every term
    private static readonly Matrix Covariance = Matrix.Create(6, 6, (i, j) =>
    {
        double[] sigma = [100.0, 500.0, 200.0, 0.1, 0.2, 0.3];
        return sigma[i] * sigma[j] * (i == j ? 1.0 : 0.3 / (1.0 + System.Math.Abs(i - j)));
    });

    private static Opm OpmOf(string frame, double[] state, string? covarianceFrame = null, bool covariance = false, params OpmManeuverParameters[] maneuvers) =>
        new(new CcsdsHeader(Epoch, "TEST"), new OpmMetadata("SAT", "2026-001A", "EARTH", frame, "UTC"),
            new OpmData(new OpmStateVector(Epoch, state[0] / 1000.0, state[1] / 1000.0, state[2] / 1000.0, state[3] / 1000.0, state[4] / 1000.0, state[5] / 1000.0),
                covariance: covariance ? CovarianceMatrix.FromMatrixWithUnitConversion(Covariance, covarianceFrame) : null, maneuvers: maneuvers));

    #region OPM

    [Theory]
    [MemberData(nameof(States))]
    public void Opm_ItsState_IsTurnedToTheIcrf(double[] given, double[] expected, double moved)
    {
        // Act
        var state = OpmOf("EME2000", given).ToStateVector();

        // Assert: the state of SOFA, in ICRF
        Assert.Same(Frames.Frame.ICRF, state.Frame);
        AssertClose(Position(expected), state.Position);
        AssertClose(Velocity(expected), state.Velocity);
        Assert.Equal(moved, (state.Position - Position(given)).Magnitude(), 3);
        LabelAssert.Equal(new TimeSystem.Time(Epoch, TimeScale.UTC), state.Epoch);

        // ICRF and GCRF as given, and the spacecraft of the message on the turned state
        Assert.Equal(given[0] / 1000.0 * 1000.0, OpmOf("ICRF", given).ToStateVector().Position.X);
        Assert.Equal(given[1] / 1000.0 * 1000.0, OpmOf("GCRF", given).ToStateVector().Position.Y);
        var message = OpmOf("EME2000", given);
        var spacecraft = new Opm(message.Header, message.Metadata, new OpmData(message.Data.StateVector, mass: 500.0)).ToSpacecraft(-1001);
        Assert.Equal(state.Position, spacecraft.InitialOrbitalParameters.ToStateVector().Position);
    }

    [Theory]
    [InlineData("EME2000", null, true)]
    [InlineData("EME2000", " eme2000 ", true)]
    [InlineData("EME2000", "ICRF", false)]
    [InlineData("ICRF", "EME2000", true)]
    [InlineData("ICRF", null, false)]
    public void Opm_ItsCovariance_IsInTheIcrf_WhateverTheTwoFrames(string frame, string? covarianceFrame, bool turned)
    {
        // Act
        var covariance = OpmOf(frame, Leo, covarianceFrame, covariance: true).ToStateVector().Covariance!.Value;

        // Assert: given in EME2000 it is turned, given in the ICRF it is kept
        AssertClose(turned ? ToIcrf(Covariance) : Covariance, covariance);
    }

    [Theory]
    [InlineData("RTN")]
    [InlineData("TNW")]
    public void Opm_ALocalCovariance_IsOnTheAxesOfTheTurnedState(string covarianceFrame)
    {
        // The local axes do not depend on the inertial frame: the covariance of the ICRF message of the same orbit
        AssertClose(OpmOf("ICRF", LeoIcrf, covarianceFrame, covariance: true).ToStateVector().Covariance!.Value,
            OpmOf("EME2000", Leo, covarianceFrame, covariance: true).ToStateVector().Covariance!.Value);
    }

    [Fact]
    public void Opm_ItsManeuvers_AreTurnedToTheIcrf()
    {
        // Arrange
        var deltaV = new Vector3(0.5, -12.25, 3.75);
        OpmManeuverParameters Burn(string frame) => new(Epoch, 10.0, -1.0, frame, deltaV.X / 1000.0, deltaV.Y / 1000.0, deltaV.Z / 1000.0);

        // Act
        var maneuvers = OpmOf("ICRF", Leo, maneuvers: [Burn("EME2000"), Burn("ICRF"), Burn("RTN")]).GetManeuvers();

        // Assert
        Assert.Equal([DeltaVAxes.Icrf, DeltaVAxes.Icrf, DeltaVAxes.Rtn], maneuvers.Select(m => m.Axes));
        Assert.Equal("EME2000", maneuvers[0].FrameName);
        AssertClose(ToIcrf(deltaV), maneuvers[0].DeltaV);
        AssertClose(deltaV, maneuvers[1].DeltaV);
        AssertClose(deltaV, maneuvers[2].DeltaV);
    }

    #endregion

    #region OMM

    /// <summary>Eccentricity, inclination, node, argument of pericenter: usual, then where an angle is singular.</summary>
    public static TheoryData<double, double, double, double> Elements => new()
    {
        { 0.001, 51.6, 120.0, 90.0 }, { 0.72, 63.4, 359.9999999, 270.0 }, { 0.01, 98.2, 0.0, 0.0 }, { 0.1, 0.0, 0.0, 45.0 }, { 0.1, 180.0, 30.0, 45.0 },
        { 0.3, 1.0e-6, 10.0, 350.0 }
    };

    [Theory]
    [MemberData(nameof(Elements))]
    public void Omm_ItsMeanElements_AreThoseOfTheSameOrbitInTheIcrf(double e, double inclination, double node, double pericenter)
    {
        foreach (bool meanMotion in new[] { true, false })
        {
            // Act
            var mean = meanMotion
                ? MeanElements.CreateWithMeanMotion(Epoch, 7.5, e, inclination, node, pericenter, 30.0)
                : MeanElements.CreateWithSemiMajorAxis(Epoch, 11000.0, e, inclination, node, pericenter, 30.0);
            KeplerianElements Read(string frame) => Omm.CreateMinimal("SAT", "2026-001A", "EARTH", frame, "UTC", "DSST", mean, "TEST").ToMeanElements();
            var eme2000 = Read("EME2000");
            var icrf = Read("ICRF");

            // Assert: mean elements in the ICRF of the size, the shape and the anomaly given
            Assert.Same(Frames.Frame.ICRF, eme2000.Frame);
            Assert.Equal(OrbitalElementsType.Mean, eme2000.ElementsType);
            Assert.Equal(icrf.SemiMajorAxis(), eme2000.SemiMajorAxis());
            Assert.Equal(icrf.Eccentricity(), eme2000.Eccentricity());
            Assert.Equal(icrf.MeanAnomaly(), eme2000.MeanAnomaly());

            // The normal and the direction of the pericenter are those given, turned by SOFA's rotation
            Assert.InRange((ToIcrf(Normal(icrf)) - Normal(eme2000)).Magnitude(), 0.0, 3.0e-15);
            Assert.InRange((ToIcrf(Pericenter(icrf)) - Pericenter(eme2000)).Magnitude(), 0.0, 3.0e-15);
        }
    }

    private static Vector3 Normal(KeplerianElements k) =>
        new(System.Math.Sin(k.AscendingNode()) * System.Math.Sin(k.Inclination()), -System.Math.Cos(k.AscendingNode()) * System.Math.Sin(k.Inclination()), System.Math.Cos(k.Inclination()));

    private static Vector3 Pericenter(KeplerianElements k) => new(
        System.Math.Cos(k.AscendingNode()) * System.Math.Cos(k.ArgumentOfPeriapsis()) - System.Math.Sin(k.AscendingNode()) * System.Math.Sin(k.ArgumentOfPeriapsis()) * System.Math.Cos(k.Inclination()),
        System.Math.Sin(k.AscendingNode()) * System.Math.Cos(k.ArgumentOfPeriapsis()) + System.Math.Cos(k.AscendingNode()) * System.Math.Sin(k.ArgumentOfPeriapsis()) * System.Math.Cos(k.Inclination()),
        System.Math.Sin(k.ArgumentOfPeriapsis()) * System.Math.Sin(k.Inclination()));

    #endregion

    #region CDM

    private static CdmSegment Segment(CdmObjectRole role, CdmReferenceFrame frame, double[] state) => new()
    {
        Metadata = new CdmParticipantMetadata { Object = role, ReferenceFrame = frame },
        Data = new CdmData
        {
            StateVector = new CdmStateVector { PositionMeters = Position(state), VelocityMetersPerSecond = Velocity(state) },
            CovarianceMatrix = CdmCovarianceMatrix.FromRtnCovariance(Covariance)
        }
    };

    private static Cdm CdmOf(params CdmSegment[] segments) => new(
        new CdmHeader { CreationDateUtc = Epoch, Originator = "TEST", MessageId = "EME2000" }, new CdmRelativeMetadataData { TcaUtc = Epoch },
        new List<CdmSegment>(segments));

    [Theory]
    [MemberData(nameof(States))]
    public void Cdm_ItsStates_AreTurnedToTheIcrf_TheirCovarianceOnThem(double[] given, double[] expected, double moved)
    {
        // Act: an object in EME2000 and the same one in GCRF, as SOFA turns it
        var cdm = CdmOf(Segment(CdmObjectRole.Object1, CdmReferenceFrame.Eme2000, given), Segment(CdmObjectRole.Object2, CdmReferenceFrame.Gcrf, expected));
        var eme2000 = cdm.ToStateVector(CdmObjectRole.Object1);
        var gcrf = cdm.ToStateVector(CdmObjectRole.Object2);

        // Assert
        Assert.Same(Frames.Frame.ICRF, eme2000.Frame);
        AssertClose(Position(expected), eme2000.Position);
        AssertClose(Velocity(expected), eme2000.Velocity);
        Assert.Equal(moved, (eme2000.Position - Position(given)).Magnitude(), 3);
        AssertClose(gcrf.Covariance!.Value, eme2000.Covariance!.Value);
        Assert.Equal(gcrf.Position, Position(expected));

        // The two are one object: no distance between them, where 13.3.0 found what the frames are apart
        Assert.InRange(cdm.ToEncounter(10.0).MissDistanceMeters, 0.0, Rounding * Position(expected).Magnitude());
    }

    #endregion
}
