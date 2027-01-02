// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.Tests.Propagators.Variational;
using Xunit;
using Xunit.Abstractions;
using Matrix = IO.Astrodynamics.Math.Matrix;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The pair of #447, the geometry of <c>ConjunctionCovarianceBenchmarks</c>: two participants on a 700 km sun-synchronous
/// orbit in the force model of R2 (EGM2008 10×10, Sun, Moon, NRLMSISE-00 drag) crossing in the two-body problem 23 h after
/// the start, each propagated over one day in RK7(8) at 1e-11 with outputs every 60 s, the analysis over 2 h from 22 h,
/// on the kernels of the tests (the benchmark reads those of the performance project, whose GM differ: its TCA is 1.8 µs
/// off). The pair meets three times in the window, each pass more than 370 km apart, since the perturbations move the
/// crossing of the two-body problem over 23 h.
/// </summary>
public sealed class ConjunctionAllocationPair
{
    internal static readonly TimeSystem.Time Epoch = new(2021, 3, 20, 12, 0, 0, TimeSystem.TimeScale.TDB);

    public ConjunctionAllocationPair()
    {
        TestKernels.EnsureSolarSystem();
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch,
            GeopotentialModelParameters.Egm2008(10).WithoutTides(),
            new Nrlmsise00Model(SpaceWeather.Nominal), gravitationalParameter: TestHelpers.EarthKernelGm);
        var bodies = new CelestialItem[]
            { earth, new CelestialBody(Stars.Sun), new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, Epoch) };
        var (protectedOrbit, secondaryOrbit) = ConjunctionCovarianceCase.Pair(earth, Epoch, Epoch.AddHours(23.0));
        var sigma = new[] { 100.0, 100.0, 100.0, 0.1, 0.1, 0.1 };
        Protected = ReferenceCase.NewSpacecraft(-4471, ConjunctionCovarianceCase.WithRtnCovariance(protectedOrbit, sigma));
        Secondary = ReferenceCase.NewSpacecraft(-4472, ConjunctionCovarianceCase.WithRtnCovariance(secondaryOrbit, sigma));
        var propagation = new TimeSystem.Window(Epoch, Epoch.AddDays(1.0));
        var options = new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 },
            ThirdBodies = bodies,
            AtmosphericDrag = true,
            CovariancePropagation = CovariancePropagationOptions.None
        };
        ProtectedTrajectory = Protected.Propagate(propagation, options);
        SecondaryTrajectory = Secondary.Propagate(propagation, options);
        Window = new TimeSystem.Window(Epoch.AddHours(22.0), Epoch.AddHours(24.0));
    }

    internal Spacecraft Protected { get; }

    internal Spacecraft Secondary { get; }

    internal PropagationSolution ProtectedTrajectory { get; }

    internal PropagationSolution SecondaryTrajectory { get; }

    internal TimeSystem.Window Window { get; }
}

/// <summary>
/// The results of the conjunction analysis on the pair of #447 before and after the removal of the allocations per read
/// (step 19 of #850, a change of performance only): every encounter of <c>Analyze</c> and <c>AnalyzeAll</c>, on the stored
/// states and on the two propagations, with the covariance held in RTN and propagated to TCA, is that of main 11bdce8 bit
/// for bit. The expected values are those main gave on Linux x64 (the bit patterns of the TCA's label, the miss distance,
/// the relative speed, the Pc, the states, the covariances and the encounter-plane sigmas, hashed), a regression check of
/// that change and not a reference of accuracy; in the Validation category, which the CI runs on Linux only (the
/// integration noise differs between platforms). On this pair the reads of the stored states move every result; the
/// polynomial seeds of the search on the two propagations do not (the TCA is refined on the range rate of the states),
/// so the loops of its polynomial helpers are checked against the LINQ they replace by
/// <see cref="ConjunctionPolynomialHelperTests"/>. Recaptured with #389 (the bodies read at the exact time of the stage):
/// the first TCA unchanged, its miss distance 374456.2156229433 → 374456.21515758487 m on the stored states and
/// 374456.2156215554 → 374456.21515619324 m on the propagations (0.47 mm, the rounding level of D10 of #850), Linux x64.
/// Recaptured with lot 2 of #956 (the geopotential's (Re/r)^n by a running product applied once per degree, the third
/// body's (1 + q)^(3/2) as (1 + q)·√(1 + q)): the TCAs unchanged, the miss distances 16.5 µm, 18.9 µm and 19.3 µm
/// longer (374456.21515758487 → 374456.21517407906 m on the stored states, 374456.21515619324 → 374456.21517268894 m on
/// the propagations), below the integration error of the trajectories, Linux x64. Recaptured with #955 (the reads of a
/// propagated spacecraft are its solution, decided by S. Guillet, 2026-12-11): the analysis on the spacecraft reads the
/// solutions the analysis on the two propagations reads, so its TCAs, miss distances (374456.21517407906 →
/// 374456.21517268894 m, 1.4 µm, the error of the Lagrange read of the outputs) and Pcs are those of the propagations, bit
/// for bit; its hashes differ from theirs by the search that ran (sampled on the spacecraft, the polynomial search on the
/// propagations), Linux x64. Recaptured with #961 (the reads inside an RK7(8) step are the continuous extension of the
/// step, decided by S. Guillet, 2026-12-12): the TCAs unchanged, the miss distances 27 nm, 42 nm and 24 nm longer
/// (374456.21517268894 → 374456.2151727162 m, 383682.198165611 → 383682.19816565246 m, 399427.596192209 →
/// 399427.596192233 m), the Pcs 7.0e-9, 4.4e-9 and 4.4e-9 relative, Linux x64. Recaptured for #970 (the covariance read
/// inside an RK7(8) step is the continuous extension of the variational equations of the step, decided by S. Guillet,
/// 2026-12-14): the TCAs and the miss distances unchanged, the Pcs of the covariance propagated to TCA 1.7e-10, 3.0e-10
/// and 3.9e-11 relative (6.720440070123784e-47 → 6.7204400712469755e-47, 1.0242806513528785e-36 →
/// 1.0242806516582205e-36, 6.493483984996168e-45 → 6.493483984741711e-45), those of the covariance held in RTN
/// unchanged, Linux x64. Recaptured for #1137 (the probability is the expected number of collisions, decided by
/// S. Guillet, 2027-01-01): the Pcs alone, 6.7e-47 → 7.9e-48, 1.02e-36 → 1.22e-36 and 6.5e-45 → 6.3e-46, tails at more
/// than 12 sigma that the 2D formula took from a straight motion, Linux x64. Each case with a probability above 0 holds two
/// fingerprints since then, that of the development container (glibc 2.39) and that of the CI runner (Ubuntu 26.04, run
/// 53207477469): the three Pcs differ by 8.8e-11, 1.6e-11 and 1.0e-10 relative, for probabilities
/// of e^-83 to e^-109 whose rounding each system does its own way (which operation is not isolated), and every other value
/// is the same bit for bit, compared value by value with the log of the run. Recaptured with the faster search of the greatest
/// probabilities (#1137, decided by S. Guillet, 2027-01-02), whose rate of collisions adds the same terms in another order: the three
/// Pcs alone, 1.3e-10, 1.6e-11 and 1.9e-11 relative, in the development container.
/// </summary>
[Trait("Category", "Validation")]
public class ConjunctionAllocationPairTests : IClassFixture<ConjunctionAllocationPair>
{
    private static readonly ConjunctionAnalysisOptions HeldInRtn = new() { CovariancePropagation = CovariancePropagationOptions.None };

    private readonly ConjunctionAllocationPair _pair;
    private readonly ITestOutputHelper _output;

    public ConjunctionAllocationPairTests(ConjunctionAllocationPair pair, ITestOutputHelper output)
    {
        _pair = pair;
        _output = output;
    }

    [Theory]
    [InlineData(false, false,
        "2021-03-21T10:14:08.2027497 TDB 374456.2151727162 m 0 #8F456E5E6C9B748671F60C101A23DFFAA8E23C56399C5F3FF2E12D75983F5A18")]
    [InlineData(false, true,
        "2021-03-21T10:14:08.2027497 TDB 374456.2151727162 m 7.881227663124786E-48 #4922798999A11D55C5A498F9974E39BED4653A7B43A36D6F1BCDB7E8645D6786",
        "2021-03-21T10:14:08.2027497 TDB 374456.2151727162 m 7.881227663437873E-48 #39ECD03AADAF4F825ABB55777D862BB2FC092CBD23563ABD299319469768A07C")]
    [InlineData(true, false,
        "2021-03-21T10:14:08.2027497 TDB 374456.2151727162 m 0 #FF7400BBA3FB0955CEA6CC45BDE31749AF2F5A2E9292681232B777F3F4BAE481")]
    [InlineData(true, true,
        "2021-03-21T10:14:08.2027497 TDB 374456.2151727162 m 7.881227663124786E-48 #0C3C2BDB3BA05B14B8893B8684172FA7AD4EFF30360A3462945AA389D882AA11",
        "2021-03-21T10:14:08.2027497 TDB 374456.2151727162 m 7.881227663437873E-48 #D859E8CB09EEDF296CE39D04C7C31043F7F435659D3F30E5DCE16F42CBCF0D55")]
    public void Analyze_IsThatOfMain_BitForBit(bool onTrajectories, bool propagated, params string[] expected)
    {
        // Act
        var options = propagated ? null : HeldInRtn;
        var encounter = onTrajectories
            ? ConjunctionAssessment.Analyze(_pair.Protected, _pair.ProtectedTrajectory, _pair.Secondary,
                _pair.SecondaryTrajectory, _pair.Window, options)
            : ConjunctionAssessment.Analyze(_pair.Protected, _pair.Secondary, _pair.Window, options);

        // Assert
        AssertFingerprint(expected, new[] { encounter });
    }

    [Theory]
    [InlineData(false,
        "2021-03-21T10:14:08.2027497 TDB 374456.2151727162 m 7.881227663124786E-48; 2021-03-21T11:03:39.6348536 TDB 383682.19816565246 m 1.2248270718834695E-36; 2021-03-21T11:53:10.4479084 TDB 399427.596192233 m 6.307871866104601E-46 #D63DCEB584CB779E546D9F0BE55E651BA7A1906384C526B62C140365C9FE5F93",
        "2021-03-21T10:14:08.2027497 TDB 374456.2151727162 m 7.881227663437873E-48; 2021-03-21T11:03:39.6348536 TDB 383682.19816565246 m 1.2248270718448543E-36; 2021-03-21T11:53:10.4479084 TDB 399427.596192233 m 6.307871865588761E-46 #0BC67E47E63AE74BAB81FF21C390DC68B855CD162CE0C4E2CD5F0FB3745548C2")]
    [InlineData(true,
        "2021-03-21T10:14:08.2027497 TDB 374456.2151727162 m 7.881227663124786E-48; 2021-03-21T11:03:39.6348536 TDB 383682.19816565246 m 1.2248270718834695E-36; 2021-03-21T11:53:10.4479084 TDB 399427.596192233 m 6.307871866104601E-46 #D666C3ED32DD952F250C4DC3CE4B1CC188B9B8B044B51DDACD48DA6F44E61165",
        "2021-03-21T10:14:08.2027497 TDB 374456.2151727162 m 7.881227663437873E-48; 2021-03-21T11:03:39.6348536 TDB 383682.19816565246 m 1.2248270718448543E-36; 2021-03-21T11:53:10.4479084 TDB 399427.596192233 m 6.307871865588761E-46 #989B1AB8C7317A944BA1871FFD60DE77C5F75F24AE20B6997A53A0C14D31D057")]
    public void AnalyzeAll_IsThatOfMain_BitForBit(bool onTrajectories, params string[] expected)
    {
        // Act
        var encounters = onTrajectories
            ? ConjunctionAssessment.AnalyzeAll(_pair.Protected, _pair.ProtectedTrajectory, _pair.Secondary,
                _pair.SecondaryTrajectory, _pair.Window)
            : ConjunctionAssessment.AnalyzeAll(_pair.Protected, _pair.Secondary, _pair.Window);

        // Assert
        AssertFingerprint(expected, encounters);
    }

    // The fingerprint of the encounters: each one's TCA label, miss distance and Pc in clear, then the SHA-256 of every
    // value of the encounters as bit patterns
    private void AssertFingerprint(string[] expected, IReadOnlyList<EncounterCase> encounters)
    {
        var all = new StringBuilder();
        var clear = new List<string>();
        foreach (var encounter in encounters)
        {
            clear.Add(string.Create(CultureInfo.InvariantCulture,
                $"{encounter.Tca} {encounter.MissDistanceMeters:R} m {encounter.ProbabilityOfCollision:R}"));
            Append(all, encounter);
        }

        var actual = string.Join("; ", clear) + " #" + Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(all.ToString())));
        _output.WriteLine(actual);
        _output.WriteLine(all.ToString());
        Assert.Contains(actual, expected);
    }

    private static void Append(StringBuilder text, EncounterCase encounter)
    {
        var state = encounter.EncounterState;
        var risk = encounter.CollisionRisk;
        text.Append(encounter.Tca.ToString()).Append(' ').Append(encounter.Tca.DateTime.Ticks).Append(' ');
        Bits(text, encounter.MissDistanceMeters, encounter.RelativeSpeedMetersPerSecond,
            encounter.ProbabilityOfCollision ?? double.NaN);
        Bits(text, encounter.ProtectedState);
        Bits(text, encounter.SecondaryState);
        Bits(text, state.CombinedCovarianceRtn);
        text.Append(state.QualityFlags).Append(' ').Append(state.ProtectedCovariance.Source).Append(' ')
            .Append(state.SecondaryCovariance.Source).Append(' ').Append(encounter.Search).Append(' ');
        if (risk != null)
        {
            Bits(text, risk.ProjectedCovariance);
            Bits(text, risk.RadialSigmaMeters, risk.InTrackSigmaMeters, risk.CrossTrackSigmaMeters,
                risk.CombinedHardBodyRadiusMeters);
        }

        text.Append('\n');
    }

    private static void Bits(StringBuilder text, StateVector state)
    {
        text.Append(state.Epoch.ToString()).Append(' ');
        Bits(text, state.Position.X, state.Position.Y, state.Position.Z, state.Velocity.X, state.Velocity.Y,
            state.Velocity.Z);
        if (state.Covariance is { } covariance) Bits(text, covariance);
    }

    private static void Bits(StringBuilder text, Matrix matrix)
    {
        for (int i = 0; i < matrix.Rows; i++)
        for (int j = 0; j < matrix.Columns; j++)
            Bits(text, matrix[i, j]);
    }

    private static void Bits(StringBuilder text, params double[] values)
    {
        foreach (var value in values)
            text.Append(BitConverter.DoubleToInt64Bits(value).ToString("X16", CultureInfo.InvariantCulture)).Append(' ');
    }
}

/// <summary>
/// The largest magnitude of the polynomial helpers of the search on two propagations (step 19 of #850), a loop where it
/// was <c>Enumerable.Max</c> of the magnitudes with a delegate: the same value bit for bit, its rule for NaN included (a
/// NaN only when every magnitude is NaN, a leading NaN skipped), on arrays of every sign, of signed zeros, of infinities
/// and of NaN in every position.
/// </summary>
public class ConjunctionPolynomialHelperTests
{
    public static TheoryData<double[]> Coefficients() => new()
    {
        new[] { 3.0 },
        new[] { -0.0 },
        new[] { 0.0, -0.0 },
        new[] { -0.0, 0.0 },
        new[] { 1.0, -2.5, 2.5, 0.1 },
        new[] { -7.0e300, 1.0e-300, 7.0e300 },
        new[] { double.NaN },
        new[] { double.NaN, double.NaN },
        new[] { double.NaN, -4.0, 2.0 },
        new[] { double.NaN, double.NaN, 1.0 },
        new[] { 2.0, double.NaN, -5.0 },
        new[] { 2.0, -5.0, double.NaN },
        new[] { double.NegativeInfinity, 1.0 },
        new[] { double.NaN, double.PositiveInfinity, -3.0 },
        new[] { 1.0e-14, -1.0e-14, 9.9e-15 }
    };

    [Theory]
    [MemberData(nameof(Coefficients))]
    public void LargestMagnitude_IsEnumerableMax_BitForBit(double[] coefficients)
    {
        // Act
        double expected = coefficients.Max(coefficient => System.Math.Abs(coefficient));
        double actual = ConjunctionAssessment.LargestMagnitude(coefficients);

        // Assert
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));
    }

    [Fact]
    public void LargestMagnitude_OfRandomPolynomials_IsEnumerableMax_BitForBit()
    {
        // Arrange: polynomials of 1 to 13 coefficients over 30 orders of magnitude, a NaN in one in eight
        var random = new Random(447);
        for (int trial = 0; trial < 20000; trial++)
        {
            var coefficients = new double[random.Next(1, 14)];
            for (int i = 0; i < coefficients.Length; i++)
            {
                coefficients[i] = random.Next(8) == 0
                    ? double.NaN
                    : (random.NextDouble() - 0.5) * System.Math.Pow(10.0, random.Next(-15, 15));
            }

            // Act and assert
            double expected = coefficients.Max(coefficient => System.Math.Abs(coefficient));
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected),
                BitConverter.DoubleToInt64Bits(ConjunctionAssessment.LargestMagnitude(coefficients)));
        }
    }
}
