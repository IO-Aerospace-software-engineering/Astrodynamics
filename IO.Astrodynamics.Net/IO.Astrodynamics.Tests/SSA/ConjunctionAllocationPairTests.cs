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
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10),
            new Nrlmsise00Model(SpaceWeather.Nominal));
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
            OutputStep = TimeSpan.FromSeconds(60.0),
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
/// <see cref="ConjunctionPolynomialHelperTests"/>.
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
        "2021-03-21T10:14:08.2027497 TDB 374456.2156229433 m 0 #0901C4D1F2D1D02FA7B3EA002E55356B1A753A1F72C27DB0CCEA3D966FFB9892")]
    [InlineData(false, true,
        "2021-03-21T10:14:08.2027497 TDB 374456.2156229433 m 6.720454003128131E-47 #DA16CC03954AE51E38DC36F8565D467047EA1F24E742333B12CDA306776618AE")]
    [InlineData(true, false,
        "2021-03-21T10:14:08.2027497 TDB 374456.2156215554 m 0 #D10D54AD7F86DA3BEF8D79E209210E4440D51E0C88B2C9B048819E39825A508F")]
    [InlineData(true, true,
        "2021-03-21T10:14:08.2027497 TDB 374456.2156215554 m 6.720453821516004E-47 #D62DCEB102CBC44FF2FA132692CD01B6011FA55EB72E29ADCE5205AE7C78A623")]
    public void Analyze_IsThatOfMain_BitForBit(bool onTrajectories, bool propagated, string expected)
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
        "2021-03-21T10:14:08.2027497 TDB 374456.2156229433 m 6.720454003128131E-47; 2021-03-21T11:03:39.6348536 TDB 383682.1986863214 m 1.0242839323944614E-36; 2021-03-21T11:53:10.4479085 TDB 399427.59672239353 m 6.493466972015105E-45 #19CF851F5BF219DEBF83347685B76A076BE1D33E1D206F1A9FF4246C6F97D82B")]
    [InlineData(true,
        "2021-03-21T10:14:08.2027497 TDB 374456.2156215554 m 6.720453821516004E-47; 2021-03-21T11:03:39.6348536 TDB 383682.19868648 m 1.0242837187293503E-36; 2021-03-21T11:53:10.4479085 TDB 399427.59671839705 m 6.493466626521827E-45 #24C5CA2A68D405899A569873EEDE83D256318E9E1F55FF4038B96325DC055AF3")]
    public void AnalyzeAll_IsThatOfMain_BitForBit(bool onTrajectories, string expected)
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
    private void AssertFingerprint(string expected, IReadOnlyList<EncounterCase> encounters)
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
        Assert.Equal(expected, actual);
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
