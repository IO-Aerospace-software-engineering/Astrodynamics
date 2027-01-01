// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The 53 real encounters that NASA publishes to compare the methods of a probability of collision (CARA Analysis Tools, commit 43f0160f):
/// Hubble, Terra, Aqua, the NOAA satellites, ICESat-2 and others, with debris and satellites, from 2020 to 2023. Each goes the way of a user,
/// from the text of a message to the probability, and is compared with what NASA computed: the 2D probability, the expected number of collisions,
/// and a Monte Carlo of the two orbits, which needs none of their assumptions.
/// </summary>
/// <remarks>
/// <c>Data/NasaEncounters</c> has the numbers, <c>tools/nasa_encounters</c> writes them; the messages are written here around these numbers. The
/// figures are in <c>docs/guides/validation.md</c>, "Against Real Encounters Of NASA".
/// </remarks>
public class NasaEncountersTests
{
    private static int _nextId = -530_000;
    private readonly ITestOutputHelper _output;

    public NasaEncountersTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    private static readonly IReadOnlyList<NasaEncounter> Rows = NasaEncounter.Read("encounters.csv");

    /// <summary>The encounter at the date of the message, as <see cref="Cdm.ToEncounter"/> gives it: the distance, the speed, and the 2D
    /// probability of NASA by the 2D formula.</summary>
    /// <remarks>
    /// The distance and the speed are those of the numbers of the message, to their rounding. The 2D probability is NASA's <c>Pc2D</c>, once its
    /// states are moved to the closest approach (by 0.3 ms at most): the distance in the plane of the encounter does not move with them.
    /// </remarks>
    [Fact]
    public void FromTheMessage_TheTwoDimensionalProbabilityOfNasa()
    {
        double distance = 0.0, speed = 0.0, probability = 0.0;
        foreach (var row in Rows)
        {
            var encounter = Cdm.Parse(row.Message()).ToEncounter(row["HBR_m"]);

            distance = Largest(distance, encounter.MissDistanceMeters, row["MissDist_m"]);
            speed = Largest(speed, encounter.RelativeSpeedMetersPerSecond, row["Vrel_mps"]);
            probability = Largest(probability, TwoDimensionalProbability.Of(encounter), row["Pc2D"]);
        }

        Write($"largest relative gaps: distance {distance:E2}, relative speed {speed:E2}, 2D probability {probability:E2}");
        Assert.Equal(53, Rows.Count);
        Assert.True(distance <= 1e-10, $"distance {distance}");
        Assert.True(speed <= 1e-11, $"relative speed {speed}");
        Assert.True(probability <= 3.6e-8, $"probability {probability}");
    }

    /// <summary>
    /// The 53 encounters searched by the library from the two states, over the two minutes around the date of the message: one closest approach, at
    /// the millisecond of the message, and its probability, the expected number of collisions, that of NASA's most complete method (<c>Nc3D</c>) and
    /// of its Monte Carlo, which integrates it on the two orbits without a method.
    /// </summary>
    [Fact]
    public void EveryEncounter_TheExpectedCollisionsAndTheMonteCarloOfNasa()
    {
        double nasa = 0.0, monteCarlo = 0.0, offset = 0.0;
        int within = 0;
        foreach (var row in Rows)
        {
            var encounter = Search(row, out var seconds);
            var probability = encounter.ProbabilityOfCollision!.Value;
            offset = System.Math.Max(offset, System.Math.Abs(seconds));
            nasa = Largest(nasa, probability, row["Nc3D"]);
            bool inside = probability >= row["PcSDMCLo"] && probability <= row["PcSDMCHi"];
            within += inside ? 1 : 0;

            // The distance to the Monte Carlo in the half widths of its 95 % interval
            double half = probability > row["PcSDMC"] ? row["PcSDMCHi"] - row["PcSDMC"] : row["PcSDMC"] - row["PcSDMCLo"];
            double widths = System.Math.Abs(probability - row["PcSDMC"]) / half;
            monteCarlo = System.Math.Max(monteCarlo, widths);
            Write($"{row.Id[..28]} {row["Vrel_mps"],9:F2} m/s, 2D {TwoDimensionalProbability.Of(encounter):E3}, expected {probability:E4}, Nc3D {row["Nc3D"]:E4}, Monte Carlo {row["PcSDMC"]:E3}, {widths:F2} half widths, {encounter.EncounterState.QualityFlags}");
        }

        Write($"{within} in the 95 % interval of the Monte Carlo, farthest at {monteCarlo:F2} half widths; largest relative gap with Nc3D {nasa:E2}; largest offset of the date {offset * 1000.0:F3} ms");
        Assert.True(offset <= 0.5e-3 + 1e-6, $"offset {offset} s");
        Assert.True(nasa <= 1e-3, $"gap {nasa}");
        Assert.True(within >= 51, $"{within} in the interval");
        Assert.True(monteCarlo <= 1.3, $"{monteCarlo} half widths");
    }

    /// <summary>
    /// Why the probability is not the 2D one: on the 29 encounters where NASA finds the 2D method unusable, the 2D formula is below the interval of
    /// the Monte Carlo 26 times, by a factor without a bound (WorldView-2 in December 2022: 4e-23 for 1.5e-4), and above it 3 times.
    /// </summary>
    [Fact]
    public void TheTwoDimensionalFormula_IsElsewhereForHalfOfThem()
    {
        int low = 0, high = 0;
        foreach (var row in Rows.Where(r => r["ViolationsPc2D"] != 0.0))
        {
            var probability = TwoDimensionalProbability.Of(Search(row, out _));
            low += probability < row["PcSDMCLo"] ? 1 : 0;
            high += probability > row["PcSDMCHi"] ? 1 : 0;
        }

        Assert.Equal((26, 3), (low, high));
    }

    /// <summary>
    /// A real message can have a negative coefficient of drag, here that of THEMIS A, which the orbit determination fitted and the schema of CCSDS
    /// refuses: it is read, with a warning (#1138).
    /// </summary>
    [Fact]
    public void ANegativeDragCoefficient_IsReadWithAWarning()
    {
        var row = Rows.Single(r => r["CD_AREA_OVER_MASS1"] < 0.0);

        var cdm = Cdm.Parse(row.Message());

        Assert.Equal("THEMIS A", row.Name1);
        Assert.Equal(-0.048677, cdm.Segments[0].Data.AdditionalParameters.CdAreaOverMass);
        Assert.Contains(cdm.Validate().Warnings, warning => warning.Message.StartsWith("CD_AREA_OVER_MASS is -0.048677"));
    }

    /// <summary>
    /// The same 53 encounters with what their messages say of the density of the air, whose error the two objects share: the probability is that of
    /// NASA's program with its correction. Without it the risk is up to 16 times too high, or 2.8 times too low.
    /// Two encounters, of 1.4e-10 and 2.8e-12, stay 4e-3 away: NASA's program looks for the most probable meeting without the shared error and
    /// counts it afterwards, the library counts it in the search (with NASA's search in the library: 3.5e-6 and 3.4e-6).
    /// </summary>
    [Fact]
    public void WithTheErrorOfTheAirThatTheTwoShare_TheExpectedCollisionsOfNasa()
    {
        var densities = NasaEncounter.Read("density.csv").ToDictionary(row => row.Id);
        double largest = 0.0, largestOfTheRarest = 0.0;
        foreach (var row in Rows)
        {
            var density = densities[row.Id];
            var alone = Search(row, out _);
            var shared = Search(row, out _, density);
            Assert.Equal(CommonAtmosphereError.NotKnown, alone.EncounterState.CommonAtmosphereError);
            Assert.Equal(CommonAtmosphereError.Counted, shared.EncounterState.CommonAtmosphereError);
            double expected = density["Nc3D_Shared"], probability = shared.ProbabilityOfCollision!.Value;
            Write($"{row.Name1}, {row.Name2}: {alone.ProbabilityOfCollision:E4} alone, {probability:E4} shared, NASA {expected:E4}, gap {probability / expected - 1.0:E1}");
            if (expected < 1e-9)
            {
                largestOfTheRarest = Largest(largestOfTheRarest, probability, expected);
            }
            else
            {
                largest = Largest(largest, probability, expected);
            }
        }

        Write($"largest relative gap {largest:E2}, {largestOfTheRarest:E2} under 1e-9");
        Assert.True(largest <= 3.5e-4, $"gap {largest}");
        Assert.True(largestOfTheRarest <= 5e-3, $"gap {largestOfTheRarest}");
    }

    /// <summary>
    /// With the error of the air that the two share, the last digit of the states, of the covariances and of that error does not count, each
    /// uncertainty as it is and ten times longer: the error is a part of a covariance that can be a million times longer than it is wide, and
    /// what is left once it is taken away must not be its rounding.
    /// </summary>
    [Fact]
    public void WithTheErrorOfTheAirThatTheTwoShare_TheLastDigitDoesNotCount()
    {
        var gaps = Rows.AsParallel().SelectMany(row => new[] { 1.0, 10.0 }.Select(scale =>
            (row.Id, Scale: scale, Gap: Spread(row, scale, (first, second) => CollisionProbability.Of(first, second, row["HBR_m"]))))).OrderByDescending(gap => gap.Gap).ToList();

        Write($"{gaps.Count} encounters, {gaps[0].Gap:E1} at most between the draws: {gaps[0].Id}, {gaps[0].Scale} times");
        Assert.Equal(2 * Rows.Count, gaps.Count);
        Assert.InRange(gaps[0].Gap, 0.0, 1e-6);
    }

    /// <summary>
    /// The same for the greatest probability with one uncertainty only, without the error of the air, on the encounters whose uncertainty is the
    /// longest for its width: it moves by less than the gain that ends its search, 1e-3.
    /// </summary>
    [Theory]
    [InlineData("000025994_conj_000026980")]
    [InlineData("000032060_conj_000035644")]
    [InlineData("000043613_conj_000050710")]
    public void WithTheErrorOfTheAir_TheLastDigitDoesNotCountInTheGreatestProbability(string encounter)
    {
        var row = Rows.First(candidate => candidate.Id.StartsWith(encounter, StringComparison.Ordinal));
        double first = Spread(row, 1.0, (one, other) => CollisionProbability.FrisbeeMax(one, Alone(other), row["HBR_m"]));
        double second = Spread(row, 1.0, (one, other) => CollisionProbability.FrisbeeMax(Alone(one), other, row["HBR_m"]));

        Write($"{encounter}: {first:E1} and {second:E1} between the draws");
        Assert.InRange(System.Math.Max(first, second), 0.0, 1e-3);
    }

    // How much a probability moves between three draws of the last digits
    private static double Spread(NasaEncounter row, double scale, Func<StateVector, StateVector, double?> probability)
    {
        var cdm = Cdm.Parse(row.Message(NasaEncounter.Read("density.csv").Single(density => density.Id == row.Id)));
        var values = Enumerable.Range(0, 3).Select(seed =>
        {
            var random = new Random(seed);
            return probability(Moved(cdm.ToStateVector(CdmObjectRole.Object1), scale, random), Moved(cdm.ToStateVector(CdmObjectRole.Object2), scale, random))!.Value;
        }).ToList();
        return values.Max() / values.Min() - 1.0;
    }

    private static StateVector Alone(StateVector state) => new(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame);

    // A state, its covariance and the error of the air in it, each number moved by its last digit
    private static StateVector Moved(StateVector state, double scale, Random random)
    {
        double Digit(double value) => value * (1.0 + 1e-15 * (2.0 * random.NextDouble() - 1.0));
        Vector3 Digits(Vector3 value, double factor = 1.0) => new(Digit(factor * value.X), Digit(factor * value.Y), Digit(factor * value.Z));
        var terms = new double[6, 6];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j <= i; j++)
            {
                terms[i, j] = terms[j, i] = Digit(scale * scale * state.Covariance!.Value.Get(i, j));
            }
        }

        var air = state.AtmosphereError;
        return new StateVector(Digits(state.Position), Digits(state.Velocity), state.Observer, state.Epoch, state.Frame, new Matrix(terms))
            .WithAtmosphereError(new AtmosphereError(air.Body, air.RelativeDensityError, Digits(air.PositionSensitivityRtn, scale), Digits(air.VelocitySensitivityRtn, scale)));
    }

    private static EncounterCase Search(NasaEncounter row, out double secondsFromTheMessage, NasaEncounter density = null)
    {
        var cdm = Cdm.Parse(row.Message(density));
        var tca = cdm.ToStateVector(CdmObjectRole.Object1).Epoch;
        var first = new Spacecraft(Interlocked.Decrement(ref _nextId), row.Name1, 500.0, cdm.ToStateVector(CdmObjectRole.Object1));
        var second = TrackedObject.FromState(cdm.ToStateVector(CdmObjectRole.Object2), row.Name2, naifId: Interlocked.Decrement(ref _nextId));

        // The radius of NASA is that of the two objects together
        var encounter = Assert.Single(ConjunctionAssessment.AnalyzeAll(first, second, new Window(tca.AddSeconds(-60.0), tca.AddSeconds(60.0)),
            new ConjunctionAnalysisOptions { SecondaryHardBodyRadiusMeters = row["HBR_m"] }));
        secondsFromTheMessage = (encounter.Tca - tca).TotalSeconds;
        return encounter;
    }

    private static double Largest(double largest, double value, double expected) => System.Math.Max(largest, System.Math.Abs(value / expected - 1.0));

    private void Write(FormattableString text) => _output.WriteLine(text.ToString(CultureInfo.InvariantCulture));
}
