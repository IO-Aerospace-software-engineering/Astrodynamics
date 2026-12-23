// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.CCSDS.OPM;

/// <summary>
/// The axes of an OPM (design PR #1056): the covariance of <see cref="Opm.ToStateVector"/> in the frame of the state whatever
/// its <c>COV_REF_FRAME</c>, <see cref="CovarianceMatrix.ToStateCovariance"/>, the state of a TEME of another date, and the
/// maneuvers of <see cref="Opm.GetManeuvers"/>. The expected values are those of <c>tools/opm_axes_reference</c> (50 digits,
/// and IAU SOFA for the TEME), of SPICE's <c>sxform_c</c> or of a closed form.
/// </summary>
/// <remarks>In the collection of the Earth orientation parameters: the ITRF names read the setting of the process.</remarks>
[Collection(nameof(EarthOrientationCollection))]
public class OpmAxesTests
{
    // Relative to the standard deviations of each term, sqrt(Cii Cjj). Measured on Linux x64, 2026-12-23: 8.9e-15 at worst
    private const double RotationTolerance = 1.0e-13;

    private static readonly DateTime Epoch = new(2026, 3, 8, 12, 0, 0, DateTimeKind.Unspecified);

    private readonly ITestOutputHelper _output;

    public OpmAxesTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    #region References

    private sealed record Case(string Name, Vector3 Position, Vector3 Velocity, Matrix Covariance, Dictionary<string, Matrix> Turned,
        Vector3 Components, Dictionary<string, Vector3> DeltaV);

    private static double[] Doubles(JsonElement e) => e.EnumerateArray().Select(x => x.GetDouble()).ToArray();
    private static Vector3 Vector(JsonElement e) => Doubles(e) is var d ? new Vector3(d[0], d[1], d[2]) : default;

    private static Matrix Matrix6(JsonElement e)
    {
        var rows = e.EnumerateArray().Select(Doubles).ToArray();
        return Matrix.Create(6, 6, (i, j) => rows[i][j]);
    }

    private static readonly Lazy<Dictionary<string, Case>> Cases = new(() =>
    {
        using var document = JsonDocument.Parse(File.ReadAllText("Data/OpmAxesReference/opm_axes_reference.json"));
        string[] axes = ["RTN", "TNW", "ECLIPJ2000"];
        return document.RootElement.GetProperty("cases").EnumerateArray().Select(e => new Case(e.GetProperty("name").GetString()!,
            Vector(e.GetProperty("position")), Vector(e.GetProperty("velocity")), Matrix6(e.GetProperty("covariance")),
            axes.Concat(["RSW_ROTATING", "TNW_ROTATING"]).ToDictionary(a => a, a => Matrix6(e.GetProperty("covariance_" + a.ToLowerInvariant()))),
            Vector(e.GetProperty("delta_v_components")),
            axes.ToDictionary(a => a, a => Vector(e.GetProperty("delta_v_from_" + a.ToLowerInvariant()))))).ToDictionary(c => c.Name);
    });

    public static TheoryData<string, string> CasesAndAxes
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var name in new[] { "leo", "near-circular", "eccentric", "equatorial", "equatorial retrograde", "hyperbolic", "circular" })
            {
                foreach (var frame in new[] { "RTN", "RSW", " rtn ", "rsw", "TNW", "tnw ", "ECLIPJ2000", "RSW_INERTIAL", " tnw_inertial", "RSW_ROTATING", " rsw_rotating ", "TNW_ROTATING", "tnw_rotating" })
                {
                    data.Add(name, frame);
                }
            }

            return data;
        }
    }

    private static string ReferenceOf(string frame) => frame.Trim().ToUpperInvariant() switch
    {
        "RSW" or "RSW_INERTIAL" => "RTN",
        "TNW_INERTIAL" => "TNW",
        var name => name
    };

    // A delta-V is the same vector on the axes, whether they turn or not
    private static string DeltaVReferenceOf(string frame) => ReferenceOf(frame) switch
    {
        "RSW_ROTATING" => "RTN",
        "TNW_ROTATING" => "TNW",
        var name => name
    };

    private static TimeSystem.Time Utc(DateTime epoch) => new(epoch, TimeScale.UTC);
    private static CelestialBody Earth() => new(PlanetsAndMoons.Earth);

    private static StateVector State(Vector3 position, Vector3 velocity, Frames.Frame? frame = null, TimeSystem.Time? epoch = null) =>
        new(position, velocity, Earth(), epoch ?? Utc(Epoch), frame ?? Frames.Frame.ICRF);

    /// <summary>The largest difference of two covariances, relative to the standard deviations of each term.</summary>
    private static double Difference(Matrix expected, Matrix actual)
    {
        double worst = 0.0;
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                worst = System.Math.Max(worst, System.Math.Abs(actual[i, j] - expected[i, j]) / System.Math.Sqrt(expected[i, i] * expected[j, j]));
            }
        }

        return double.IsNaN(worst) ? double.PositiveInfinity : worst;
    }

    // The covariance of a state is symmetric to the bit; one RotateCovarianceToRtn turns back need not be
    private void AssertClose(Matrix expected, Matrix actual, string what, double tolerance = RotationTolerance, bool symmetric = true)
    {
        double difference = Difference(expected, actual);
        _output.WriteLine($"MEASURE OpmAxes {what}: {difference:E2}");
        Assert.True(difference <= tolerance, $"{what}: {difference:R}");
        for (int i = 0; symmetric && i < 6; i++)
        {
            for (int j = 0; j < i; j++)
            {
                Assert.Equal(actual[i, j], actual[j, i]);
            }
        }
    }

    private static Matrix Diagonal(double[] variances) => Matrix.Create(6, 6, (i, j) => i == j ? variances[i] : 0.0);
    private static readonly double[] Variances = [1.0e4, 2.5e5, 4.0e4, 1.0e-2, 4.0e-2, 9.0e-2];

    private static Opm Message(Vector3 position, Vector3 velocity, string frame = "EME2000", Matrix? covariance = null, string? covarianceFrame = null,
        string timeSystem = "UTC", DateTime? frameEpoch = null, params OpmManeuverParameters[] maneuvers) =>
        new(new CcsdsHeader(Epoch, "TEST"),
            new OpmMetadata("SAT", "2020-001A", "EARTH", frame, timeSystem, frameEpoch),
            new OpmData(new OpmStateVector(Epoch, position.X * 1e-3, position.Y * 1e-3, position.Z * 1e-3, velocity.X * 1e-3, velocity.Y * 1e-3, velocity.Z * 1e-3),
                covariance: covariance is { } c ? CovarianceMatrix.FromMatrixWithUnitConversion(c, covarianceFrame) : null, maneuvers: maneuvers));

    private static OpmManeuverParameters Maneuver(string frame, Vector3 deltaV, DateTime? ignition = null) =>
        new(ignition ?? Epoch, 12.5, -3.25, frame, deltaV.X * 1e-3, deltaV.Y * 1e-3, deltaV.Z * 1e-3);

    #endregion

    #region The covariance (choices A, B and C)

    [Theory]
    [MemberData(nameof(CasesAndAxes))]
    public void ToStateCovariance_FromLocalOrInertialAxes_IsTheReference(string name, string frame)
    {
        var reference = Cases.Value[name];
        var state = State(reference.Position, reference.Velocity);
        var covariance = CovarianceMatrix.FromMatrixWithUnitConversion(reference.Turned[ReferenceOf(frame)], frame);

        AssertClose(reference.Covariance, covariance.ToStateCovariance(state), $"{name}, {frame}");

        // The same through the message, whose units and decimals round the state
        var opm = Message(reference.Position, reference.Velocity, covariance: reference.Turned[ReferenceOf(frame)], covarianceFrame: frame);
        var read = opm.ToStateVector();
        AssertClose(reference.Covariance, read.Covariance!.Value, $"{name}, {frame}, Opm.ToStateVector");
        Assert.Equal(Frames.Frame.ICRF, read.Frame);
        Assert.Equal(opm.Data.StateVector.ToStateVector(Earth(), Frames.Frame.ICRF).Position, read.Position);
        Assert.False(opm.CovarianceReferenceFrameConsistent); // a fact about the message, unchanged
    }

    [Theory]
    [InlineData("EME2000", null)]
    [InlineData("EME2000", "")]
    [InlineData("EME2000", "  ")]
    [InlineData("EME2000", " eme2000 ")]
    [InlineData("EME2000", "ICRF")]
    [InlineData("EME2000", "GCRF")]
    [InlineData("ICRF", "J2000")]
    [InlineData("TEME", null)]
    [InlineData("TEME", "teme")]
    [InlineData("ITRF2000", null)]
    [InlineData("ITRF2000", "ITRF93")]
    [InlineData("ITRS", null)] // a name no frame has: as before, the message is read and nothing is turned
    [InlineData("ITRS", "itrs")]
    public void ToStateVector_ACovarianceInTheFrameOfTheState_IsAsGiven_BitForBit(string stateFrame, string? covarianceFrame)
    {
        var reference = Cases.Value["leo"];
        var opm = Message(reference.Position, reference.Velocity, stateFrame, reference.Covariance, covarianceFrame);
        var state = opm.ToStateVector();
        Assert.Equal(opm.Data.Covariance.ToMatrixWithUnitConversion(), state.Covariance!.Value);
        Assert.Equal(opm.Data.StateVector.X * 1000.0, state.Position.X);
        Assert.Equal(opm.Data.StateVector.ZDot * 1000.0, state.Velocity.Z);
        LabelAssert.Equal(Utc(Epoch), state.Epoch);
    }

    [Fact]
    public void ToStateVector_ALocalCovariance_IsTheRotationOfTheCdm_MadeSymmetric()
    {
        // The one rotation of the library from RTN, StateVector.RotateCovarianceFromRtn, that of Cdm.ToStateVector
        var reference = Cases.Value["leo"];
        var opm = Message(reference.Position, reference.Velocity, covariance: reference.Turned["RTN"], covarianceFrame: "RTN");
        var state = opm.ToStateVector();
        var cdm = state.RotateCovarianceFromRtn(opm.Data.Covariance.ToMatrixWithUnitConversion());
        Assert.Equal(Matrix.Create(6, 6, (i, j) => 0.5 * (cdm[i, j] + cdm[j, i])), state.Covariance!.Value);

        // And back: the covariance of the message
        AssertClose(reference.Turned["RTN"], state.RotateCovarianceToRtn(state.Covariance.Value), "round trip", symmetric: false);
    }

    [Theory]
    [InlineData("RSW", "RSW_INERTIAL")]
    [InlineData("RTN", " rsw_inertial ")]
    [InlineData("TNW", "TNW_INERTIAL")]
    [InlineData("TNW", " tnw_inertial ")]
    public void ToStateCovariance_AnInertialVersion_IsTheBareName_BitForBit(string bare, string inertial)
    {
        foreach (var reference in Cases.Value.Values)
        {
            var state = State(reference.Position, reference.Velocity);
            Assert.Equal(CovarianceMatrix.FromMatrixWithUnitConversion(reference.Covariance, bare).ToStateCovariance(state),
                CovarianceMatrix.FromMatrixWithUnitConversion(reference.Covariance, inertial).ToStateCovariance(state));
        }
    }

    [Fact]
    public void ToStateCovariance_TheRotatingVersionsOfACircularOrbit_AreOneAfterExchangingTheAxes()
    {
        // On a circular orbit T is S, N is -R, W is W, and the two sets of axes turn at the mean motion; on an eccentric one
        // they do not point the same way, nor turn at the same rate
        var circular = Cases.Value["circular"];
        int[] source = [1, 0, 2, 4, 3, 5];
        double[] sign = [1.0, -1.0, 1.0, 1.0, -1.0, 1.0];
        double Between(Case reference)
        {
            var state = State(reference.Position, reference.Velocity);
            var rsw = reference.Turned["RSW_ROTATING"];
            var tnw = Matrix.Create(6, 6, (i, j) => sign[i] * sign[j] * rsw[source[i], source[j]]);
            return Difference(CovarianceMatrix.FromMatrixWithUnitConversion(rsw, "RSW_ROTATING").ToStateCovariance(state),
                CovarianceMatrix.FromMatrixWithUnitConversion(tnw, "TNW_ROTATING").ToStateCovariance(state));
        }

        double difference = Between(circular);
        _output.WriteLine($"MEASURE OpmAxes circular, RSW_ROTATING against TNW_ROTATING: {difference:E2}");
        Assert.True(difference <= RotationTolerance, difference.ToString("R"));
        Assert.True(Between(Cases.Value["eccentric"]) > 0.1);
    }

    [Fact]
    public void ToStateCovariance_TnwRotatingAboutACentreWithoutGm_ThrowsNamingIt_TheOthersNeedNone()
    {
        var reference = Cases.Value["leo"];
        var state = new StateVector(reference.Position, reference.Velocity, new LagrangePoint(LagrangePoints.L1), Utc(Epoch), Frames.Frame.ICRF);
        var exception = Assert.Throws<InvalidOperationException>(() =>
            CovarianceMatrix.FromMatrixWithUnitConversion(reference.Turned["TNW_ROTATING"], "TNW_ROTATING").ToStateCovariance(state));
        Assert.Contains("391", exception.Message);
        Assert.Contains("GM", exception.Message);
        foreach (var frame in new[] { "RSW_ROTATING", "RTN", "TNW", "TNW_INERTIAL" })
        {
            AssertClose(reference.Covariance, CovarianceMatrix.FromMatrixWithUnitConversion(reference.Turned[ReferenceOf(frame)], frame).ToStateCovariance(state),
                $"about L1, {frame}");
        }

        // The solar system barycenter, a CENTER_NAME read without an observer
        Opm AboutTheBarycenter(string frame) => new(new CcsdsHeader(Epoch, "TEST"),
            new OpmMetadata("SAT", "2020-001A", "SOLAR SYSTEM BARYCENTER", "EME2000", "UTC"),
            new OpmData(new OpmStateVector(Epoch, 1.0e8, 1.0e8, 0.0, -20.0, 20.0, 1.0),
                covariance: CovarianceMatrix.FromMatrixWithUnitConversion(reference.Covariance, frame)));
        Assert.Contains("GM", Assert.Throws<InvalidOperationException>(() => AboutTheBarycenter("TNW_ROTATING").ToStateVector()).Message);
        Assert.NotNull(AboutTheBarycenter("RSW_ROTATING").ToStateVector().Covariance);
    }

    [Theory]
    [InlineData("RTN")]
    [InlineData("TNW")]
    [InlineData("RSW_ROTATING")]
    [InlineData("TNW_ROTATING")]
    [InlineData("ICRF")]
    public void ToStateVector_AStateInTeme_ItsCovarianceIsInTeme(string covarianceFrame)
    {
        // Local axes are the same physical directions in the two inertial frames: turned to ICRF by the reference rotation of
        // SOFA (the columns of which are the images of the TEME axes), the covariance is that of the ICRF state
        var reference = Cases.Value["leo"];
        var given = covarianceFrame == "ICRF" ? reference.Covariance : reference.Turned[covarianceFrame];
        var state = Message(reference.Position, reference.Velocity, "TEME", given, covarianceFrame).ToStateVector();
        Assert.Equal(Frames.Frame.TEME, state.Frame);
        if (covarianceFrame != "ICRF")
        {
            // In the frame of the state, an inertial one: the reference as is
            AssertClose(reference.Covariance, state.Covariance!.Value, covarianceFrame);
            return;
        }

        AssertClose(reference.Covariance, state.ToFrame(Frames.Frame.ICRF).Covariance!.Value, "back to ICRF");
        Assert.True(Difference(reference.Covariance, state.Covariance!.Value) > 1.0e-4); // it did turn
    }

    // CspiceDirect reads CSPICE's own symbols, which the Windows DLL does not export: the Validation category, Linux only
    [Theory]
    [InlineData("RTN")]
    [InlineData("TNW")]
    [InlineData("EME2000")]
    [Trait("Category", "Validation")]
    public void ToStateVector_AStateInItrf_ItsCovarianceIsCarriedFromTheInertialState(string covarianceFrame)
    {
        // An Earth-fixed state: SPICE's sxform_c gives the inertial state; the axes are built on it here, by hand
        var position = new Vector3(6_778_137.0, 1000.0, -2000.0);
        var velocity = new Vector3(10.0, 6_000.0, 4_300.0);
        var given = Cases.Value["leo"].Turned["RTN"];
        var state = Message(position, velocity, "ITRF2000", given, covarianceFrame).ToStateVector();
        Assert.Equal(Frames.Frame.ITRF93, state.Frame);
        Assert.Equal(position.X, state.Position.X, 6);

        double et = state.Epoch.ToTdb().TimeSpanFromJ2000().TotalSeconds;
        double[] toFixed = Body.CspiceDirect.Sxform("J2000", "ITRF93", et), toInertial = Body.CspiceDirect.Sxform("ITRF93", "J2000", et);
        double[] itrf = [state.Position.X, state.Position.Y, state.Position.Z, state.Velocity.X, state.Velocity.Y, state.Velocity.Z];
        var j2000 = Enumerable.Range(0, 6).Select(i => Enumerable.Range(0, 6).Sum(j => toInertial[6 * i + j] * itrf[j])).ToArray();
        Vector3 r = new(j2000[0], j2000[1], j2000[2]), v = new(j2000[3], j2000[4], j2000[5]);
        var w = r.Cross(v).Normalize();
        Vector3[] rows = covarianceFrame switch
        {
            "RTN" => [r.Normalize(), w.Cross(r.Normalize()), w],
            "TNW" => [v.Normalize(), w.Cross(v.Normalize()), w],
            _ => [Vector3.VectorX, Vector3.VectorY, Vector3.VectorZ]
        };
        double Row(int i, int k) => k == 0 ? rows[i].X : k == 1 ? rows[i].Y : rows[i].Z;
        var axes = Matrix.Create(6, 6, (i, j) => i / 3 == j / 3 ? Row(i % 3, j % 3) : 0.0);
        var m = Matrix.Create(6, 6, (i, j) => toFixed[6 * i + j]) * axes.Transpose();
        AssertClose(m * given * m.Transpose(), state.Covariance!.Value, covarianceFrame);
    }

    [Fact]
    [Trait("Category", "Validation")]
    public void ToStateVector_ACovarianceInItrf_OfAnInertialState_TakesTheJacobianOfTheRotatingFrame()
    {
        var reference = Cases.Value["leo"];
        var state = Message(reference.Position, reference.Velocity, covariance: reference.Covariance, covarianceFrame: "itrf-93").ToStateVector();
        var sxform = Body.CspiceDirect.Sxform("ITRF93", "J2000", state.Epoch.ToTdb().TimeSpanFromJ2000().TotalSeconds);
        var m = Matrix.Create(6, 6, (i, j) => sxform[6 * i + j]);
        AssertClose(m * reference.Covariance * m.Transpose(), state.Covariance!.Value, "ITRF93 to ICRF");
    }

    [Fact]
    public void ToStateVector_InTheItrsOfTheEarthOrientationParameters_ItsLocalCovarianceIsThatOfTheInertialState()
    {
        var reference = Cases.Value["leo"];
        using (EarthOrientation.Set(EarthOrientation.From2025.Value))
        {
            // The same state and covariance given in ICRF, carried to the ITRS by hand
            var inertial = State(reference.Position, reference.Velocity);
            var itrs = Earth().Frame;
            Assert.IsType<Frames.ItrsFrame>(itrs);
            var fixedState = inertial.ToFrame(itrs);
            foreach (var axes in new[] { "RTN", "TNW", "RSW_ROTATING", "TNW_ROTATING" })
            {
                var state = Message(fixedState.Position, fixedState.Velocity, "ITRF2020", reference.Turned[axes], axes).ToStateVector();
                Assert.IsType<Frames.ItrsFrame>(state.Frame);
                AssertClose(reference.Covariance, state.ToFrame(Frames.Frame.ICRF).Covariance!.Value, axes, 1.0e-11);
            }
        }
    }

    [Theory]
    [InlineData("RTN_ROTATING")] // SANA lists RSW_ROTATING and RSW_INERTIAL, no version of the name RTN
    [InlineData("RTN_INERTIAL")]
    [InlineData("LVLH_ROTATING")]
    [InlineData("TVN")]
    [InlineData("EME2000", "ITRS")] // the frame of the state unknown, its covariance to turn
    [InlineData("RTN", "ITRS")]
    public void ToStateVector_AFrameTheLibraryDoesNotKnow_ThrowsNamingIt_AndTheStateIsReadWithoutItsCovariance(string covarianceFrame, string stateFrame = "EME2000")
    {
        var reference = Cases.Value["leo"];
        var opm = Message(reference.Position, reference.Velocity, stateFrame, reference.Covariance, covarianceFrame);
        var exception = Assert.Throws<InvalidOperationException>(() => opm.ToStateVector());
        Assert.Contains($"COV_REF_FRAME '{covarianceFrame}'", exception.Message);
        Assert.IsAssignableFrom<ArgumentException>(exception.InnerException);
        Assert.Throws<InvalidOperationException>(() => opm.ToSpacecraft(-1001));

        // The way out of the documentation: the state without its covariance
        var alone = new Opm(opm.Header, opm.Metadata, new OpmData(opm.Data.StateVector)).ToStateVector();
        Assert.Null(alone.Covariance);
        Assert.Equal(opm.Data.StateVector.X * 1000.0, alone.Position.X);
    }

    [Fact]
    public void ToStateVector_AKnownFrameOutsideItsData_KeepsSpicesException()
    {
        // ITRF93 in 2090, past the Earth's binary PCK: the frame is known, its orientation is not
        var state = State(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), epoch: Utc(new DateTime(2090, 1, 1)));
        var covariance = CovarianceMatrix.FromMatrixWithUnitConversion(Diagonal(Variances), "ITRF2000");
        Assert.Throws<SpiceException>(() => covariance.ToStateCovariance(state));
    }

    [Theory]
    [InlineData("RTN", "RTN")]
    [InlineData("TNW", "TNW")]
    [InlineData("RSW_ROTATING", "RTN")]
    [InlineData("TNW_ROTATING", "TNW")]
    public void ToStateCovariance_LocalAxesOfARectilinearState_Throw(string frame, string named)
    {
        var state = State(new Vector3(7.0e6, 0.0, 0.0), new Vector3(1000.0, 0.0, 0.0));
        var covariance = CovarianceMatrix.FromMatrixWithUnitConversion(Diagonal(Variances), frame);
        Assert.Contains(named, Assert.Throws<InvalidOperationException>(() => covariance.ToStateCovariance(state)).Message);

        // Another frame needs no axes of the state
        var inertial = CovarianceMatrix.FromMatrixWithUnitConversion(Diagonal(Variances), "ICRF");
        Assert.Equal(inertial.ToMatrixWithUnitConversion(), inertial.ToStateCovariance(state));
        Assert.Equal("state", Assert.Throws<ArgumentNullException>(() => covariance.ToStateCovariance(null!)).ParamName);
    }

    [Fact]
    public void ToStateCovariance_ServesAnOmm()
    {
        // The covariance of an OMM, in RTN, on the SGP4 state of its elements (TEME): a diagonal in RTN gives back its sigmas
        var tle = new Tle("ISS", "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
        var state = tle.ToOsculating().ToStateVector();
        var covariance = CovarianceMatrix.FromMatrixWithUnitConversion(Diagonal(Variances), "RTN").ToStateCovariance(state);
        var with = new StateVector(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame, covariance);
        var back = with.RotateCovarianceToRtn(covariance);
        for (int i = 0; i < 6; i++)
        {
            Assert.Equal(1.0, back[i, i] / Variances[i], 11);
        }
    }

    [Theory]
    [InlineData("RTN", 4309.2, 34875.1, 86.2, 46.1532, 0.5999, 0.1170)]
    [InlineData("RSW_ROTATING", 6760.9, 55075.3, 86.2, 72.9236, 0.2079, 0.1170)]
    public void ToSpacecraft_ACovarianceInLocalAxes_PropagatesAsTheTurnedOne(string frame, params double[] expected)
    {
        // The covariance of the example, 100 m, 500 m and 100 m, 0.1 m/s, in RTN or read as RSW_ROTATING: after one day, the
        // sigmas in RTN of tools/opm_axes_reference/opm_axes_probe_output.txt, the covariance turned by the caller in 13.0.0
        double[] variances = [1.0e4, 2.5e5, 1.0e4, 1.0e-2, 1.0e-2, 1.0e-2];
        var reference = Cases.Value["leo"];
        var source = Message(reference.Position, reference.Velocity, covariance: Diagonal(variances), covarianceFrame: frame);
        var epoch = new DateTime(2026, 12, 23, 12, 0, 18);
        var s = source.Data.StateVector;
        var opm = new Opm(source.Header, new OpmMetadata("SAT", "2020-001A", "EARTH", "EME2000", "GPS"),
            new OpmData(new OpmStateVector(epoch, s.X, s.Y, s.Z, s.XDot, s.YDot, s.ZDot), mass: 500.0, covariance: source.Data.Covariance));
        var spacecraft = opm.ToSpacecraft(-1001);
        var window = new Window(opm.GetEpoch(), TimeSpan.FromDays(1));
        var solution = spacecraft.Propagate(window, new PropagationOptions());
        var rtn = solution.GetStateVector(window.EndDate).RotateCovarianceToRtn(solution.GetCovariance(window.EndDate));
        var sigmas = Enumerable.Range(0, 6).Select(i => System.Math.Sqrt(rtn[i, i])).ToArray();
        _output.WriteLine($"MEASURE OpmAxes {frame}, sigmas after 1 day: " + string.Join(" ", sigmas.Select(x => x.ToString("F4"))));
        for (int i = 0; i < 6; i++)
        {
            Assert.Equal(expected[i], sigmas[i], i < 3 ? 1 : 4);
        }
    }

    [Fact]
    public void Validate_ACovarianceInAnotherFrame_StaysAWarning()
    {
        var result = Message(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), covariance: Diagonal(Variances), covarianceFrame: "RTN").Validate();
        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w => w.Path == "Data.Covariance.ReferenceFrame" &&
                                              w.Message.Contains("ToStateVector turns the covariance") && w.Message.Contains("or throws"));

        // A blank frame is none, as ToStateVector reads it: no warning, a consistent message
        var blank = Message(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), covariance: Diagonal(Variances), covarianceFrame: "  ");
        Assert.True(blank.CovarianceReferenceFrameConsistent);
        Assert.DoesNotContain(blank.Validate().Warnings, w => w.Message.Contains("differs from state vector frame"));
    }

    #endregion

    #region A TEME of another date (choice E)

    private sealed record TemeDate(string Utc, Vector3 Position, Vector3 Velocity, double[] Covariance);

    private static readonly Lazy<(Vector3 Position, Vector3 Velocity, double[] Variances, Dictionary<string, TemeDate> Dates)> Teme = new(() =>
    {
        using var document = JsonDocument.Parse(File.ReadAllText("Data/OpmAxesReference/teme_of_date_reference.json"));
        var root = document.RootElement;
        return (Vector(root.GetProperty("position")), Vector(root.GetProperty("velocity")), Doubles(root.GetProperty("variances")),
            root.GetProperty("dates").EnumerateArray().Select(e => new TemeDate(e.GetProperty("utc").GetString()!, Vector(e.GetProperty("position")),
                Vector(e.GetProperty("velocity")), Doubles(e.GetProperty("covariance")))).ToDictionary(d => d.Utc));
    });

    // The managed TEME against SOFA's at 7000 km: 2.7e-4 m, 4.5e-7 m/s (TemeFrameTests, three platforms); the
    // covariance, relative to the standard deviations, twice 6.8e-11 on Linux x64, 2026-12-23
    private const double TemePosition = 2.7e-4, TemeVelocity = 4.5e-7, TemeCovariance = 1.4e-10;

    [Theory]
    [InlineData("2026-03-01T12:00:00", 28.7)]
    [InlineData("2025-03-08T12:00:00", 1685.7)]
    [InlineData("2000-01-01T12:00:00", 43551.4)]
    public void ToStateVector_ATemeOfAnotherDate_IsTheStateInIcrf(string date, double shift)
    {
        var (position, velocity, variances, dates) = Teme.Value;
        var expected = dates[date];
        var opm = Message(position, velocity, "TEME", Diagonal(variances), frameEpoch: DateTime.Parse(date));
        foreach (var covarianceFrame in new[] { null, "TEME" })
        {
            var state = Message(position, velocity, "TEME", Diagonal(variances), covarianceFrame, frameEpoch: DateTime.Parse(date)).ToStateVector();
            Assert.Equal(Frames.Frame.ICRF, state.Frame);
            LabelAssert.Equal(Utc(Epoch), state.Epoch);
            double dr = (state.Position - expected.Position).Magnitude(), dv = (state.Velocity - expected.Velocity).Magnitude();
            _output.WriteLine($"MEASURE OpmAxes TEME of {date}: {dr:E2} m, {dv:E2} m/s");
            Assert.True(dr < TemePosition, dr.ToString("R"));
            Assert.True(dv < TemeVelocity, dv.ToString("R"));
            var covariance = Matrix.Create(6, 6, (i, j) => i / 3 == j / 3 ? expected.Covariance[9 * (i / 3) + 3 * (i % 3) + j % 3] : 0.0);
            AssertClose(covariance, state.Covariance!.Value, "covariance", TemeCovariance);
        }

        // What reading it in the TEME of its epoch, as before 13.1.0, was off by
        var ofEpoch = Message(position, velocity, "TEME").ToStateVector().ToFrame(Frames.Frame.ICRF);
        Assert.Equal(shift, (opm.ToStateVector().Position - ofEpoch.Position).Magnitude(), 0.06);
    }

    [Theory]
    [InlineData("RTN")]
    [InlineData("TNW")]
    [InlineData("EME2000")]
    public void ToStateVector_ATemeOfAnotherDate_ItsCovarianceInOtherAxes_IsTurnedOnTheIcrfState(string covarianceFrame)
    {
        // RTN and TNW of the state on the axes of its frame, then the rotation of SOFA's reference: the ICRF covariance is that
        // of the reference state; in EME2000 it is as given
        var reference = Cases.Value["leo"];
        var given = covarianceFrame == "EME2000" ? reference.Covariance : reference.Turned[covarianceFrame];
        var state = Message(reference.Position, reference.Velocity, "TEME", given, covarianceFrame, frameEpoch: new DateTime(2000, 1, 1, 12, 0, 0)).ToStateVector();
        var covariance = state.Covariance!.Value;
        if (covarianceFrame == "EME2000")
        {
            Assert.True(Difference(given, covariance) <= 1.0e-15);
            return;
        }

        var back = covarianceFrame == "RTN" ? state.RotateCovarianceToRtn(covariance) : null as Matrix?;
        if (back is { } rtn)
        {
            AssertClose(given, rtn, covarianceFrame, symmetric: false);
        }
        else
        {
            // Off RTN, the sigma along the velocity is the first of TNW
            var t = state.Velocity.Normalize();
            double[] unit = [t.X, t.Y, t.Z];
            double along = Enumerable.Range(0, 3).Sum(i => Enumerable.Range(0, 3).Sum(j => unit[i] * covariance[i, j] * unit[j]));
            Assert.Equal(1.0, along / given[0, 0], 11);
        }
    }

    [Theory]
    [InlineData("RTN")]
    [InlineData("TNW")]
    [InlineData("RSW_ROTATING")]
    [InlineData("TNW_ROTATING")]
    public void ToStateVector_ATemeOfAnotherDate_ItsCovarianceInLocalAxes_IsThatGivenOnTheAxesOfTheDate(string covarianceFrame)
    {
        // The same covariance given on the axes of the state, which the reference of SOFA checks above
        var reference = Cases.Value["leo"];
        var date = new DateTime(2000, 1, 1, 12, 0, 0);
        var expected = Message(reference.Position, reference.Velocity, "TEME", reference.Covariance, "TEME", frameEpoch: date).ToStateVector();
        var actual = Message(reference.Position, reference.Velocity, "TEME", reference.Turned[covarianceFrame], covarianceFrame, frameEpoch: date).ToStateVector();
        Assert.Equal(Frames.Frame.ICRF, actual.Frame);
        AssertClose(expected.Covariance!.Value, actual.Covariance!.Value, $"TEME of another date, {covarianceFrame}");
    }

    [Theory]
    [InlineData("TEME", "2026-03-08T12:00:00")] // the epoch itself
    [InlineData("EME2000", "2000-01-01T12:00:00")] // read for the TEME only
    public void ToStateVector_ARefFrameEpochThatChangesNothing_IsBitForBitTheStateWithoutIt(string frame, string date)
    {
        var reference = Cases.Value["leo"];
        var with = Message(reference.Position, reference.Velocity, frame, reference.Covariance, frameEpoch: DateTime.Parse(date)).ToStateVector();
        var without = Message(reference.Position, reference.Velocity, frame, reference.Covariance).ToStateVector();
        Assert.Equal(without.Frame, with.Frame);
        Assert.Equal(without.Position, with.Position);
        Assert.Equal(without.Velocity, with.Velocity);
        Assert.Equal(without.Covariance, with.Covariance);
        LabelAssert.Equal(without.Epoch, with.Epoch);
    }

    [Fact]
    public void ToStateVector_ATemeOfALeapSecond_ReadsItsInstant()
    {
        // REF_FRAME_EPOCH 2016-12-31T23:59:60.5, through the document: the reader keeps its instant
        const string leap = "2016-12-31T23:59:60.5";
        var (position, velocity, _, dates) = Teme.Value;
        var xml = Message(position, velocity, "TEME", frameEpoch: new DateTime(2016, 12, 31, 12, 0, 0)).ToXml()
            .Replace("2016-12-31T12:00:00.0000000", leap);
        Assert.Contains($"<REF_FRAME_EPOCH>{leap}<", xml);
        var state = Opm.Parse(xml).ToStateVector();
        Assert.True((state.Position - dates[leap].Position).Magnitude() < TemePosition, (state.Position - dates[leap].Position).Magnitude().ToString("R"));

        // An EPOCH at the same instant: the TEME of the epoch, and the state in it
        var same = Opm.Parse(xml.Replace("<EPOCH>2026-03-08T12:00:00.0000000<", $"<EPOCH>{leap}<")).ToStateVector();
        Assert.Equal(Frames.Frame.TEME, same.Frame);
    }

    #endregion

    #region The maneuvers (choice D)

    [Fact]
    public void GetManeuvers_InSiUnits_OnTheAxesOfTheMessage()
    {
        var deltaV = new Vector3(0.5, -12.25, 3.75);
        var opm = Message(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), maneuvers:
        [
            Maneuver("RTN", deltaV), Maneuver(" rsw ", deltaV), Maneuver("TNW", deltaV), Maneuver("eme2000", deltaV),
            Maneuver("ITRF2000", deltaV), Maneuver("EFG", deltaV), Maneuver("IAU_EARTH", deltaV), Maneuver("RSW_INERTIAL", deltaV),
            Maneuver("rsw_rotating", deltaV), Maneuver("TNW_INERTIAL", deltaV), Maneuver(" TNW_ROTATING ", deltaV), Maneuver("RTN_ROTATING", deltaV)
        ]);
        var maneuvers = opm.GetManeuvers();
        Assert.Equal([DeltaVAxes.Rtn, DeltaVAxes.Rtn, DeltaVAxes.Tnw, DeltaVAxes.Icrf, DeltaVAxes.Other, DeltaVAxes.Other, DeltaVAxes.Other,
                DeltaVAxes.Rtn, DeltaVAxes.Rtn, DeltaVAxes.Tnw, DeltaVAxes.Tnw, DeltaVAxes.Other],
            maneuvers.Select(m => m.Axes));
        Assert.Equal(["RTN", "rsw", "TNW", "eme2000", "ITRF2000", "EFG", "IAU_EARTH", "RSW_INERTIAL", "rsw_rotating", "TNW_INERTIAL", "TNW_ROTATING",
            "RTN_ROTATING"], maneuvers.Select(m => m.FrameName));
        foreach (var maneuver in maneuvers)
        {
            Assert.Equal(0.0, (maneuver.DeltaV - deltaV).Magnitude(), 1.0e-14);
            Assert.Equal(TimeSpan.FromSeconds(12.5), maneuver.Duration);
            Assert.Equal(-3.25, maneuver.MassChange);
            LabelAssert.Equal(Utc(Epoch), maneuver.Ignition);
        }

        // A list the caller cannot change, and none without maneuvers, whatever the time system
        Assert.Throws<NotSupportedException>(() => ((IList<OpmManeuver>)maneuvers).Clear());
        Assert.Empty(Message(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), timeSystem: "MRT").GetManeuvers());
        Assert.Throws<InvalidOperationException>(() => Message(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), timeSystem: "MRT",
            maneuvers: Maneuver("RTN", deltaV)).GetManeuvers());
    }

    [Fact]
    public void GetManeuvers_AnInertialFrame_IsTurnedToTheIcrfAtTheIgnition()
    {
        // The ecliptic of J2000: the closed form of the reference. The TEME: SOFA's rotation at the ignition, not at the epoch of
        // the state nor at REF_FRAME_EPOCH, the unit vectors of the reference state
        var reference = Cases.Value["leo"];
        var ecliptic = Message(reference.Position, reference.Velocity, maneuvers: Maneuver("ECLIPJ2000", reference.Components)).GetManeuvers()[0];
        Assert.Equal(DeltaVAxes.Icrf, ecliptic.Axes);
        Assert.Equal("ECLIPJ2000", ecliptic.FrameName);
        Assert.Equal(0.0, (ecliptic.DeltaV - reference.DeltaV["ECLIPJ2000"]).Magnitude(), 1.0e-13);

        var (_, velocity, _, dates) = Teme.Value;
        var teme = Message(reference.Position, reference.Velocity, "TEME", frameEpoch: new DateTime(2000, 1, 1, 12, 0, 0),
            maneuvers: Maneuver("TEME", velocity, DateTime.Parse("2025-03-08T12:00:00"))).GetManeuvers()[0];
        Assert.Equal(DeltaVAxes.Icrf, teme.Axes);
        Assert.Equal(0.0, (teme.DeltaV - dates["2025-03-08T12:00:00"].Velocity).Magnitude(), TemeVelocity);
    }

    [Theory]
    [InlineData("UTC", TimeScale.UTC)]
    [InlineData("TAI", TimeScale.TAI)]
    [InlineData("TT", TimeScale.TT)]
    [InlineData("TDB", TimeScale.TDB)]
    [InlineData(" gps ", TimeScale.GPS)]
    public void GetManeuvers_TheIgnitionIsReadInTheTimeSystem(string timeSystem, TimeScale scale)
    {
        var opm = Message(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), timeSystem: timeSystem, maneuvers: Maneuver("RTN", Vector3.VectorX));
        LabelAssert.Equal(new TimeSystem.Time(Epoch, scale), opm.GetManeuvers()[0].Ignition);
    }

    [Fact]
    public void GetManeuvers_AnIgnitionInALeapSecond_IsItsInstant()
    {
        const string leap = "2016-12-31T23:59:60.5";
        var xml = Message(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), maneuvers: Maneuver("TNW", Vector3.VectorX, new DateTime(2016, 12, 31, 12, 0, 0)))
            .ToXml().Replace("2016-12-31T12:00:00.0000000", leap);
        var maneuver = Opm.Parse(xml).GetManeuvers()[0];

        // 23:59:60.5 UTC is 00:00:36.5 TAI (TAI - UTC = 36 s before the leap second)
        LabelAssert.Equal(new TimeSystem.Time(new DateTime(2017, 1, 1, 0, 0, 36, 500), TimeScale.TAI), maneuver.Ignition);
    }

    [Theory]
    [MemberData(nameof(CasesAndAxes))]
    public void DeltaVIn_IsTheReference_InTheFrameOfTheState(string name, string frame)
    {
        var reference = Cases.Value[name];
        var state = State(reference.Position, reference.Velocity);
        var maneuver = Message(reference.Position, reference.Velocity, maneuvers: Maneuver(frame, reference.Components)).GetManeuvers()[0];
        double magnitude = reference.Components.Magnitude();
        double difference = (maneuver.DeltaVIn(state) - reference.DeltaV[DeltaVReferenceOf(frame)]).Magnitude();
        _output.WriteLine($"MEASURE OpmAxes delta-V {name}, {frame}: {difference:E2} m/s");
        Assert.True(difference < 1.0e-14 * magnitude, difference.ToString("R"));

        // The state in another frame, inertial or Earth-fixed: the same vector on the axes of that frame
        foreach (var other in new[] { Frames.Frame.TEME, Frames.Frame.ITRF93, new Frames.Frame("ECLIPJ2000") })
        {
            var expected = reference.DeltaV[DeltaVReferenceOf(frame)].Rotate(Frames.Frame.ICRF.ToFrame(other, state.Epoch).Rotation);
            Assert.Equal(0.0, (maneuver.DeltaVIn(state.ToFrame(other)) - expected).Magnitude(), 1.0e-13 * magnitude);
        }
    }

    [Fact]
    public void DeltaVIn_WhatItCannotGive_Throws()
    {
        var state = State(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0));
        var rectilinear = State(new Vector3(7.0e6, 0.0, 0.0), new Vector3(1000.0, 0.0, 0.0));
        var maneuvers = Message(state.Position, state.Velocity, maneuvers:
            [Maneuver("ITRF2000", Vector3.VectorX), Maneuver("RTN", Vector3.VectorX), Maneuver("TNW", Vector3.VectorX), Maneuver("ICRF", Vector3.VectorX)]).GetManeuvers();
        Assert.Contains("ITRF2000", Assert.Throws<InvalidOperationException>(() => maneuvers[0].DeltaVIn(state)).Message);
        Assert.Contains("RTN", Assert.Throws<InvalidOperationException>(() => maneuvers[1].DeltaVIn(rectilinear)).Message);
        Assert.Contains("TNW", Assert.Throws<InvalidOperationException>(() => maneuvers[2].DeltaVIn(rectilinear)).Message);
        Assert.Equal(Vector3.VectorX, maneuvers[3].DeltaVIn(rectilinear));
        Assert.Equal("state", Assert.Throws<ArgumentNullException>(() => maneuvers[1].DeltaVIn(null!)).ParamName);
    }

    [Fact]
    public void GetManeuvers_WhatSiUnitsCannotHold_ThrowsNamingTheKeyword()
    {
        Vector3 r = new(7.0e6, 0.0, 0.0), v = new(0.0, 7500.0, 0.0);
        var longBurn = Message(r, v, maneuvers: new OpmManeuverParameters(Epoch, 1.0e12, 0.0, "RTN", 0.0, 0.0, 0.0));
        Assert.Contains("MAN_DURATION", Assert.Throws<InvalidOperationException>(() => longBurn.GetManeuvers()).Message);
        var fast = Message(r, v, maneuvers: new OpmManeuverParameters(Epoch, 0.0, 0.0, "RTN", 1.0e306, 0.0, 0.0));
        Assert.Contains("MAN_DV_1", Assert.Throws<InvalidOperationException>(() => fast.GetManeuvers()).Message);
    }

    [Fact]
    public void GetManeuvers_AFrameWithoutItsData_KeepsTheComponents()
    {
        // A rotating frame of the kernels, in 2090, past the Earth's binary PCK: read, not refused
        var maneuver = Message(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0),
            maneuvers: Maneuver("EARTH_FIXED", Vector3.VectorY, new DateTime(2090, 1, 1))).GetManeuvers()[0];
        Assert.Equal(DeltaVAxes.Other, maneuver.Axes);
        Assert.Equal(1.0, maneuver.DeltaV.Y, 1.0e-15);
    }

    #endregion
}
