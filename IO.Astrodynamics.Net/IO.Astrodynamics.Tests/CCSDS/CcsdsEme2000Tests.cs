// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.CCSDS;

/// <summary>
/// The messages in EME2000 read in the ICRF, 23 mas away (choice E of the design of #1097, decided by S. Guillet,
/// 2026-12-26): the state, the covariance and the maneuvers of an OPM, the mean elements of an OMM, the states of an OEM and of a
/// CDM. <c>J2000</c> is another name of EME2000 in an OPM, an OMM and an OEM (#1104, decided by S. Guillet, 2026-12-27), and never
/// the name the library writes for its own ICRF, which SPICE names so.
/// </summary>
/// <remarks>
/// The rotation and the turned states are SOFA's (<c>tools/sofa_reference/eme2000_ref.c</c>, <c>iauBp06</c>). Orekit 13.1.9.1
/// gives the same states within 4.6e-5 m and 1e-8 m/s (its EME2000 to its GCRF), and reads an OPM in J2000 as the same one in EME2000, bit for bit.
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

    private readonly ITestOutputHelper _output;

    public CcsdsEme2000Tests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    /// <summary>A state in EME2000, then in the ICRF by SOFA, then how far the position moves (m).</summary>
    public static TheoryData<double[], double[], double> States => new()
    {
        { Leo, LeoIcrf, 0.3055 },
        { Geo, GeoIcrf, 4.522 }
    };

    /// <summary>The names of the frame in a message, trimmed and in any letter case.</summary>
    public static TheoryData<string> Names => ["EME2000", "J2000", " j2000 "];

    /// <summary><see cref="States"/> under each of <see cref="Names"/>.</summary>
    public static TheoryData<string, double[], double[], double> NamedStates
    {
        get
        {
            var data = new TheoryData<string, double[], double[], double>();
            foreach (var name in (string[])["EME2000", "J2000", " j2000 "])
            {
                data.Add(name, Leo, LeoIcrf, 0.3055);
                data.Add(name, Geo, GeoIcrf, 4.522);
            }

            return data;
        }
    }

    private static readonly double[] Leo = [-3812441.7, 5190331.25, 2201004.5, -5211.0037, -4602.1145, 1842.0091];

    private static readonly double[] LeoIcrf =
        [-3812441.5099268327, 5190331.4470947161, 2201004.3644509614, -5211.0041741508003, -4602.1141920416912, 1842.0085280470685];

    private static readonly double[] Geo = [42164000.0, 1250.5, -830.25, -0.0913, 3074.66, 1.25];

    private static readonly double[] GeoIcrf =
        [42164000.000155151, 1247.5155039588851, -826.85313659764961, -0.091082464931770565, 3074.6599999651285, 1.2501016391743278];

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
    [MemberData(nameof(NamedStates))]
    public void Opm_ItsState_IsTurnedToTheIcrf(string frame, double[] given, double[] expected, double moved)
    {
        // Act
        var state = OpmOf(frame, given).ToStateVector();

        // Assert: the state of SOFA, in ICRF
        Assert.Same(Frames.Frame.ICRF, state.Frame);
        AssertClose(Position(expected), state.Position);
        AssertClose(Velocity(expected), state.Velocity);
        Assert.Equal(moved, (state.Position - Position(given)).Magnitude(), 3);
        LabelAssert.Equal(new TimeSystem.Time(Epoch, TimeScale.UTC), state.Epoch);

        // ICRF and GCRF as given, and the spacecraft of the message on the turned state
        Assert.Equal(given[0] / 1000.0 * 1000.0, OpmOf("ICRF", given).ToStateVector().Position.X);
        Assert.Equal(given[1] / 1000.0 * 1000.0, OpmOf("GCRF", given).ToStateVector().Position.Y);
        var message = OpmOf(frame, given);
        var spacecraft = new Opm(message.Header, message.Metadata, new OpmData(message.Data.StateVector, mass: 500.0)).ToSpacecraft(-1001);
        Assert.Equal(state.Position, spacecraft.InitialOrbitalParameters.ToStateVector().Position);
    }

    [Theory]
    [InlineData("EME2000", null, true)]
    [InlineData("EME2000", " eme2000 ", true)]
    [InlineData("EME2000", "ICRF", false)]
    [InlineData("ICRF", "EME2000", true)]
    [InlineData("ICRF", null, false)]
    [InlineData("J2000", null, true)]
    [InlineData("J2000", "J2000", true)]
    [InlineData("J2000", " j2000 ", true)]
    [InlineData("J2000", "EME2000", true)]
    [InlineData("EME2000", "J2000", true)]
    [InlineData("J2000", "ICRF", false)]
    [InlineData("J2000", "GCRF", false)]
    [InlineData("ICRF", "J2000", true)]
    [InlineData("GCRF", " j2000 ", true)]
    public void Opm_ItsCovariance_IsInTheIcrf_WhateverTheTwoFrames(string frame, string? covarianceFrame, bool turned)
    {
        // Act
        var covariance = OpmOf(frame, Leo, covarianceFrame, covariance: true).ToStateVector().Covariance!.Value;

        // Assert: given in EME2000 it is turned, given in the ICRF it is kept
        AssertClose(turned ? ToIcrf(Covariance) : Covariance, covariance);
    }

    [Theory]
    [InlineData("EME2000", "RTN")]
    [InlineData("EME2000", "TNW")]
    [InlineData("J2000", "RTN")]
    [InlineData("J2000", "TNW")]
    public void Opm_ALocalCovariance_IsOnTheAxesOfTheTurnedState(string frame, string covarianceFrame)
    {
        // The local axes do not depend on the inertial frame: the covariance of the ICRF message of the same orbit
        AssertClose(OpmOf("ICRF", LeoIcrf, covarianceFrame, covariance: true).ToStateVector().Covariance!.Value,
            OpmOf(frame, Leo, covarianceFrame, covariance: true).ToStateVector().Covariance!.Value);
    }

    [Fact]
    public void Opm_ItsManeuvers_AreTurnedToTheIcrf()
    {
        // Arrange
        var deltaV = new Vector3(0.5, -12.25, 3.75);
        OpmManeuverParameters Burn(string frame) => new(Epoch, 10.0, -1.0, frame, deltaV.X / 1000.0, deltaV.Y / 1000.0, deltaV.Z / 1000.0);

        // Act
        var maneuvers = OpmOf("ICRF", Leo, maneuvers: [Burn("EME2000"), Burn("ICRF"), Burn("RTN"), Burn("J2000"), Burn(" j2000 ")]).GetManeuvers();

        // Assert
        Assert.Equal([DeltaVAxes.Icrf, DeltaVAxes.Icrf, DeltaVAxes.Rtn, DeltaVAxes.Icrf, DeltaVAxes.Icrf], maneuvers.Select(m => m.Axes));
        Assert.Equal(["EME2000", "ICRF", "RTN", "J2000", "j2000"], maneuvers.Select(m => m.FrameName));
        AssertClose(ToIcrf(deltaV), maneuvers[0].DeltaV);
        AssertClose(deltaV, maneuvers[1].DeltaV);
        AssertClose(deltaV, maneuvers[2].DeltaV);
        AssertClose(ToIcrf(deltaV), maneuvers[3].DeltaV);
        AssertClose(ToIcrf(deltaV), maneuvers[4].DeltaV);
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
        foreach (var (frame, meanMotion) in from f in (string[])["EME2000", "J2000", " j2000 "] from m in (bool[])[true, false] select (f, m))
        {
            // Act
            var mean = meanMotion
                ? MeanElements.CreateWithMeanMotion(Epoch, 7.5, e, inclination, node, pericenter, 30.0)
                : MeanElements.CreateWithSemiMajorAxis(Epoch, 11000.0, e, inclination, node, pericenter, 30.0);
            KeplerianElements Read(string name) => Omm.CreateMinimal("SAT", "2026-001A", "EARTH", name, "UTC", "DSST", mean, "TEST").ToMeanElements();
            var eme2000 = Read(frame);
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

    [Theory]
    [MemberData(nameof(Names))]
    public void Omm_ItsCovariance_IsTurnedFromItsFrame(string frame)
    {
        // Arrange: ToStateCovariance is what gives the covariance of an OMM
        var read = Omm.Parse(OmmOf(frame, frame).ToXml());
        var state = new StateVector(Position(LeoIcrf), Velocity(LeoIcrf), new CelestialBody(PlanetsAndMoons.Earth), new TimeSystem.Time(Epoch, TimeScale.UTC), Frames.Frame.ICRF);

        // Act, Assert
        AssertClose(ToIcrf(Covariance), read.Data.CovarianceMatrix.ToStateCovariance(state));
    }

    private static Omm OmmOf(string frame, string? covarianceFrame = null)
    {
        var minimal = Omm.CreateMinimal("SAT", "2026-001A", "EARTH", frame, "UTC", "DSST",
            MeanElements.CreateWithSemiMajorAxis(Epoch, 11000.0, 0.1, 51.6, 120.0, 90.0, 30.0), "TEST");
        return covarianceFrame == null
            ? minimal
            : new Omm(minimal.Header, minimal.Metadata, new OmmData(minimal.Data.MeanElements,
                covarianceMatrix: CovarianceMatrix.FromMatrixWithUnitConversion(Covariance, covarianceFrame)));
    }

    private static Vector3 Normal(KeplerianElements k) =>
        new(System.Math.Sin(k.AscendingNode()) * System.Math.Sin(k.Inclination()), -System.Math.Cos(k.AscendingNode()) * System.Math.Sin(k.Inclination()), System.Math.Cos(k.Inclination()));

    private static Vector3 Pericenter(KeplerianElements k) => new(
        System.Math.Cos(k.AscendingNode()) * System.Math.Cos(k.ArgumentOfPeriapsis()) - System.Math.Sin(k.AscendingNode()) * System.Math.Sin(k.ArgumentOfPeriapsis()) * System.Math.Cos(k.Inclination()),
        System.Math.Sin(k.AscendingNode()) * System.Math.Cos(k.ArgumentOfPeriapsis()) + System.Math.Cos(k.AscendingNode()) * System.Math.Sin(k.ArgumentOfPeriapsis()) * System.Math.Cos(k.Inclination()),
        System.Math.Sin(k.ArgumentOfPeriapsis()) * System.Math.Sin(k.Inclination()));

    #endregion

    #region OEM

    // A straight line at constant speed from the state given, a line every 60 s, which every method interpolates exactly: its
    // states and those between them are the two vectors of SOFA, r0 + v0 t
    private static Oem OemOf(string frame, double[] state, string interpolation = "HERMITE", string? covarianceFrame = null)
    {
        var states = Enumerable.Range(0, 10).Select(i => new OemStateVector(Epoch.AddSeconds(60.0 * i),
            (state[0] + 60.0 * i * state[3]) / 1000.0, (state[1] + 60.0 * i * state[4]) / 1000.0, (state[2] + 60.0 * i * state[5]) / 1000.0,
            state[3] / 1000.0, state[4] / 1000.0, state[5] / 1000.0)).ToArray();
        var metadata = new OemMetadata("SAT", "2026-001A", "EARTH", frame, "UTC", Epoch, Epoch.AddSeconds(540.0), interpolation: interpolation,
            interpolationDegree: interpolation == "LINEAR" ? 1 : 7);
        return new Oem(new CcsdsHeader(Epoch, "TEST"),
            [new OemSegment(metadata, states, states.Select(s => new OemCovariance(s.Epoch, CovarianceMatrix.FromMatrixWithUnitConversion(Covariance, covarianceFrame))).ToArray())]);
    }

    // The message as it is, then read from each of its two forms
    private static IEnumerable<Oem> Forms(Oem oem) => [oem, Oem.Parse(oem.ToXml()), Oem.Parse(oem.ToKvn())];

    // How far a state is from the line, in units of the position (the rounding of the rotation, the kilometres of the file and the
    // polynomial) and in m/s (the rounding of a position over the interval between two states)
    private static (double Position, double Velocity) FromTheLine(double[] expected, double seconds, StateVector actual)
    {
        Assert.Same(Frames.Frame.ICRF, actual.Frame);
        var position = Position(expected) + Velocity(expected) * seconds;
        return ((position - actual.Position).Magnitude() / position.Magnitude(), (Velocity(expected) - actual.Velocity).Magnitude());
    }

    // Worst 3.9e-16 of the position and 1.8e-10 m/s (GEO) on Linux x64: a little over twice the worst
    private const double OemPosition = 1.0e-15;
    private const double OemVelocity = 4.0e-10;

    [Theory]
    [MemberData(nameof(NamedStates))]
    public void Oem_ItsStates_AreTurnedToTheIcrf_ThoseBetweenThemToo(string frame, double[] given, double[] expected, double moved)
    {
        var measured = new List<(double Position, double Velocity)>();
        foreach (var interpolation in (string[])["HERMITE", "LAGRANGE", "LINEAR"])
        {
            foreach (var oem in Forms(OemOf(frame, given, interpolation)))
            {
                // The states of the block
                var states = oem.Segments[0].ToStateVectors();
                Assert.Equal(10, states.Count);
                for (int i = 0; i < states.Count; i++)
                {
                    measured.Add(FromTheLine(expected, 60.0 * i, states[i]));
                }

                Assert.Equal(moved, (states[0].Position - Position(given)).Magnitude(), 3);

                // A state between two of them, by the message and by its block
                var epoch = new TimeSystem.Time(Epoch.AddSeconds(277.25), TimeScale.UTC);
                measured.Add(FromTheLine(expected, 277.25, oem.GetStateVector(epoch)));
                measured.Add(FromTheLine(expected, 277.25, oem.Segments[0].GetStateVector(epoch)));
            }
        }

        var (position, velocity) = (measured.Max(m => m.Position), measured.Max(m => m.Velocity));
        _output.WriteLine($"MEASURE oem-eme2000 moved={moved} position={position:E2} velocity={velocity:E2}");
        Assert.InRange(position, 0.0, OemPosition);
        Assert.InRange(velocity, 0.0, OemVelocity);
    }

    [Theory]
    [InlineData("EME2000", null, true)]
    [InlineData("J2000", null, true)]
    [InlineData("J2000", "J2000", true)]
    [InlineData(" j2000 ", "EME2000", true)]
    [InlineData("J2000", "ICRF", false)]
    [InlineData("ICRF", "J2000", true)]
    [InlineData("GCRF", " j2000 ", true)]
    [InlineData("ICRF", null, false)]
    public void Oem_ItsCovariances_AreInTheIcrf_WhateverTheTwoFrames(string frame, string? covarianceFrame, bool turned)
    {
        foreach (var oem in Forms(OemOf(frame, Leo, covarianceFrame: covarianceFrame)))
        {
            Assert.All(oem.Segments[0].ToStateVectors(), state => AssertClose(turned ? ToIcrf(Covariance) : Covariance, state.Covariance!.Value));
        }
    }

    [Fact]
    public void Oem_ALocalCovariance_IsOnTheAxesOfTheTurnedState()
    {
        AssertClose(OemOf("ICRF", LeoIcrf, covarianceFrame: "RTN").Segments[0].ToStateVectors()[0].Covariance!.Value,
            OemOf("J2000", Leo, covarianceFrame: "RTN").Segments[0].ToStateVectors()[0].Covariance!.Value);
    }

    #endregion

    #region The name J2000

    [Theory]
    [InlineData("J2000")]
    [InlineData(" j2000 ")]
    public void J2000_IsEme2000_ItsTextKeptAndWrittenBack(string name)
    {
        // Arrange
        var burn = new OpmManeuverParameters(Epoch, 10.0, -1.0, name, 0.001, 0.002, 0.003);
        var opm = Opm.Parse(OpmOf(name, Leo, name, covariance: true, burn).ToXml());
        var omm = Omm.Parse(OmmOf(name, name).ToXml());
        var oem = Oem.Parse(OemOf(name, Leo, covarianceFrame: name).ToXml());

        // Assert: the frame, and the text of the message
        Assert.Equal((CcsdsReferenceFrame.EME2000, name), (opm.Metadata.ReferenceFrameEnum, opm.Metadata.ReferenceFrame));
        Assert.Equal((CcsdsReferenceFrame.EME2000, name), (omm.Metadata.ReferenceFrameEnum, omm.Metadata.ReferenceFrame));
        Assert.Equal((CcsdsReferenceFrame.EME2000, name), (oem.Segments[0].Metadata.ReferenceFrameEnum, oem.Segments[0].Metadata.ReferenceFrame));
        AssertClose(Position(LeoIcrf), opm.ToStateVector().Position);

        // Written as read
        foreach (var (xml, keywords) in ((string, string[])[])[(opm.ToXml(), ["REF_FRAME", "COV_REF_FRAME", "MAN_REF_FRAME"]),
                     (omm.ToXml(), ["REF_FRAME", "COV_REF_FRAME"]), (oem.ToXml(), ["REF_FRAME", "COV_REF_FRAME"])])
        {
            Assert.All(keywords, keyword => Assert.Contains($"<{keyword}>{name}</{keyword}>", xml));
        }

        // The text form has no blanks around a value
        Assert.Equal(2, Regex.Count(oem.ToKvn(), $"^(COV_)?REF_FRAME += {name.Trim()}$", RegexOptions.Multiline) - (oem.Segments[0].Covariances.Count - 1));
        Assert.Equal(name.Trim(), Oem.Parse(oem.ToKvn()).Segments[0].Metadata.ReferenceFrame);
    }

    [Fact]
    public void J2000_IsAWarningOfTheValidators_TheMessageRead()
    {
        // Arrange: files, as Load takes them, which checks the schema and the content
        var folder = Directory.CreateTempSubdirectory("j2000-");
        try
        {
            string File(string name) => Path.Combine(folder.FullName, name);
            foreach (var (frame, warned) in ((string, bool)[])[("J2000", true), (" j2000 ", true), ("EME2000", false), ("ICRF", false), ("GCRF", false)])
            {
                OpmOf(frame, Leo).Save(File("message.opm"));
                OmmOf(frame).Save(File("message.omm"));
                OemOf(frame, Leo).Save(File("message.oem"));
                OemOf(frame, Leo).Save(File("message.kvn"), new CcsdsWriteOptions { Format = CcsdsFormat.Kvn });

                // Act: no exception, the warning is not an error
                var opm = Opm.Load(File("message.opm")).Validate();
                var omm = Omm.Load(File("message.omm")).Validate();
                var oem = Oem.Load(File("message.oem")).Validate();
                var kvn = Oem.Load(File("message.kvn")).Validate();
                Assert.True(opm.IsValid && omm.IsValid && oem.IsValid && kvn.IsValid);

                // Assert: one warning on the frame, that says how it is read and what to write for the ICRF
                string[][] warnings =
                [
                    opm.Warnings.Where(w => w.Path == "Metadata.ReferenceFrame").Select(w => w.Message).ToArray(),
                    omm.Warnings.Where(w => w.Path == "Metadata.ReferenceFrame").Select(w => w.Message).ToArray(),
                    oem.Warnings.Where(w => w.Path == "Segments[0].Metadata.ReferenceFrame").Select(w => w.Message).ToArray(),
                    kvn.Warnings.Where(w => w.Path == "Segments[0].Metadata.ReferenceFrame").Select(w => w.Message).ToArray()
                ];
                foreach (var messages in warnings)
                {
                    if (!warned)
                    {
                        Assert.Empty(messages);
                        continue;
                    }

                    var message = Assert.Single(messages);
                    Assert.All((string[])["J2000", "EME2000", "23 mas", "before 11.0.0", "GCRF or ICRF", "each MAN_REF_FRAME"], text => Assert.Contains(text, message));
                }
            }
        }
        finally
        {
            folder.Delete(true);
        }
    }

    // J2000 and EME2000 are one frame for the check of COV_REF_FRAME; ICRF is not theirs
    [Theory]
    [InlineData("J2000", "EME2000", true)]
    [InlineData("EME2000", " j2000 ", true)]
    [InlineData("J2000", "J2000", true)]
    [InlineData("J2000", "ICRF", false)]
    [InlineData("ICRF", "J2000", false)]
    [InlineData("ICRF", "GCRF", false)]
    public void Opm_TheFrameOfItsCovariance_IsComparedAsAFrame(string frame, string covarianceFrame, bool consistent)
    {
        var opm = OpmOf(frame, Leo, covarianceFrame, covariance: true);

        Assert.Equal(consistent, opm.CovarianceReferenceFrameConsistent);
        Assert.Equal(consistent, opm.Validate().Warnings.All(w => w.Path != "Data.Covariance.ReferenceFrame"));
    }

    // The SPICE name of the ICRF is J2000: a state of the library in it is never written under this name, so never moved
    [Theory]
    [InlineData("J2000")]
    [InlineData("j2000")]
    [InlineData(" J2000 ")]
    public void AStateOfTheLibraryInTheIcrf_IsNotMistakenForEme2000(string spiceName)
    {
        // Arrange: a frame built by the SPICE name of Frame.ICRF, as SPICE and the CLI know it
        var frame = new Frames.Frame(spiceName);
        var epoch = new TimeSystem.Time(Epoch, TimeScale.UTC);
        Assert.Equal(Quaternion.Identity, frame.ToFrame(Frames.Frame.ICRF, epoch).Rotation);
        var state = new StateVector(Position(Leo), Velocity(Leo), new CelestialBody(PlanetsAndMoons.Earth), epoch, frame, Covariance);
        var spacecraft = new Astrodynamics.Body.Spacecraft.Spacecraft(-1001, "SAT", 500.0, state, cosparId: "2026-001A");

        // Act, Assert: named GCRF about the Earth, and read back where it was
        foreach (var opm in (Opm[])[Opm.CreateFromStateVector("SAT", "2026-001A", state), spacecraft.ToOpm("TEST"),
                     spacecraft.ToOpm("TEST", options: new OpmExportOptions { ReferenceFrame = CcsdsReferenceFrame.ICRF })])
        {
            var written = Opm.Parse(opm.ToXml());
            Assert.Contains(written.Metadata.ReferenceFrameEnum, (CcsdsReferenceFrame?[])[CcsdsReferenceFrame.GCRF, CcsdsReferenceFrame.ICRF]);
            var read = written.ToStateVector();
            AssertClose(Position(Leo), read.Position);
            AssertClose(Velocity(Leo), read.Velocity);
            AssertClose(Covariance, read.Covariance!.Value);
        }
    }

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
