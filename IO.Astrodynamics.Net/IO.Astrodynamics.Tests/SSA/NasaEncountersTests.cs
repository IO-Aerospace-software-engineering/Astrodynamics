// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The 53 real encounters that NASA publishes to compare the methods of a probability of collision (CARA Analysis Tools, commit 43f0160f):
/// Hubble, Terra, Aqua, the NOAA satellites, ICESat-2 and others, with debris and satellites, from 2020 to 2023. Each goes the way of a user,
/// from the text of a message to the probability, and is compared with what NASA computed: the 2D probability, and a Monte Carlo of the two
/// orbits, which needs none of the assumptions of the 2D method.
/// </summary>
/// <remarks>
/// <c>Data/NasaEncounters</c> has the numbers, <c>tools/nasa_encounters</c> writes them; the messages are written here around these numbers. The
/// figures are in <c>docs/guides/validation.md</c>, "Against 53 Real Encounters of NASA".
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

    private static readonly IReadOnlyList<Row> Rows = Read();

    /// <summary>The encounter at the date of the message, as <see cref="Cdm.ToEncounter"/> gives it: the distance, the speed and the 2D probability of NASA.</summary>
    /// <remarks>
    /// The distance and the speed are those of the numbers of the message, to their rounding. The probability is NASA's <c>Pc2D</c>, once its states
    /// are moved to the closest approach (by 0.3 ms at most): the distance in the plane of the encounter does not move with them.
    /// </remarks>
    [Fact]
    public void FromTheMessage_TheTwoDimensionalProbabilityOfNasa()
    {
        double distance = 0.0, speed = 0.0, probability = 0.0;
        foreach (var row in Rows)
        {
            var encounter = Cdm.Parse(row.Message(), row.Options).ToEncounter(row["HBR_m"]);

            distance = Largest(distance, encounter.MissDistanceMeters, row["MissDist_m"]);
            speed = Largest(speed, encounter.RelativeSpeedMetersPerSecond, row["Vrel_mps"]);
            probability = Largest(probability, encounter.ProbabilityOfCollision!.Value, row["Pc2D"]);
        }

        Write($"largest relative gaps: distance {distance:E2}, relative speed {speed:E2}, probability {probability:E2}");
        Assert.Equal(53, Rows.Count);
        Assert.True(distance <= 1e-10, $"distance {distance}");
        Assert.True(speed <= 1e-11, $"relative speed {speed}");
        Assert.True(probability <= 3.6e-8, $"probability {probability}");
    }

    /// <summary>
    /// The encounter searched by the library from the two states, over the two minutes around the date of the message: one closest approach, at the
    /// millisecond of the message, and for the 24 encounters where NASA finds the 2D method usable, the probability of its Monte Carlo.
    /// </summary>
    [Fact]
    public void WhereTheTwoDimensionalMethodHolds_TheProbabilityOfTheMonteCarloOfNasa()
    {
        double gap = 0.0, offset = 0.0;
        int within = 0, count = 0;
        foreach (var row in Rows.Where(r => r["ViolationsPc2D"] == 0.0))
        {
            var encounter = Search(row, out var seconds);
            var probability = encounter.ProbabilityOfCollision!.Value;
            offset = System.Math.Max(offset, System.Math.Abs(seconds));
            gap = Largest(gap, probability, row["PcSDMC"]);
            within += probability >= row["PcSDMCLo"] && probability <= row["PcSDMCHi"] ? 1 : 0;
            count++;
            Assert.Equal(EncounterQualityFlags.None, encounter.EncounterState.QualityFlags);
        }

        Write($"{count} encounters: {within} in the 95 % interval of the Monte Carlo, largest relative gap {gap:E2}, largest offset of the date {offset * 1000.0:F3} ms");
        Assert.Equal(24, count);
        Assert.True(offset <= 0.5e-3 + 1e-6, $"offset {offset} s");
        Assert.True(gap <= 0.03, $"gap {gap}");
        Assert.True(within >= 22, $"{within} in the interval");
    }

    /// <summary>
    /// The 29 others are beyond the 2D method: the library gives its value, as NASA does, and NASA's Monte Carlo another one. The true probability
    /// is up to 64 times lower, or higher without a bound: that of WorldView-2 in December 2022 was 1.5e-4, and the 2D method gives 4e-23.
    /// </summary>
    /// <remarks>
    /// A probability that is right for these encounters needs another method, which the library does not have; these rows are its reference
    /// (<c>Nc3D</c> and <c>PcSDMC</c>). Nothing is asserted of the warning but for the slowest encounter, since it is missing from the others.
    /// </remarks>
    [Fact]
    public void BeyondTheTwoDimensionalMethod_TheValueOfNasaForThatMethod()
    {
        double gap = 0.0;
        int low = 0, high = 0;
        foreach (var row in Rows.Where(r => r["ViolationsPc2D"] != 0.0))
        {
            var encounter = Search(row, out _);
            var probability = encounter.ProbabilityOfCollision!.Value;
            gap = Largest(gap, probability, row["Pc2D"]);
            low += probability < row["PcSDMCLo"] ? 1 : 0;
            high += probability > row["PcSDMCHi"] ? 1 : 0;
            Write($"{row.Id[..28]} {row["Vrel_mps"],9:F2} m/s, 2D {probability:E2}, Monte Carlo {row["PcSDMC"]:E2}, {encounter.EncounterState.QualityFlags}");
            if (row["Vrel_mps"] < 1.0)
            {
                Assert.True(encounter.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.LowRelativeVelocityEncounter));
            }
        }

        Write($"{low} below the interval of the Monte Carlo, {high} above; largest relative gap with the 2D probability of NASA {gap:E2}");
        Assert.Equal((26, 3), (low, high));
        Assert.True(gap <= 0.03, $"gap {gap}");
    }

    /// <summary>
    /// A real message can have a negative coefficient of drag, here that of THEMIS A, which the orbit determination fitted: the schema of CCSDS
    /// refuses it, and the message is read without that check.
    /// </summary>
    [Fact]
    public void ANegativeDragCoefficient_IsReadWithoutTheSchema()
    {
        var row = Rows.Single(r => r["CD_AREA_OVER_MASS1"] < 0.0);

        var cdm = Cdm.Parse(row.Message(), new CcsdsReadOptions { ValidateSchema = false });

        Assert.Equal("THEMIS A", row.Name1);
        Assert.Equal(-0.048677, cdm.Segments[0].Data.AdditionalParameters.CdAreaOverMass);
    }

    private static EncounterCase Search(Row row, out double secondsFromTheMessage)
    {
        var cdm = Cdm.Parse(row.Message(), row.Options);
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

    private static List<Row> Read()
    {
        var lines = File.ReadAllLines("Data/NasaEncounters/encounters.csv");
        var header = lines[0].Split(',');
        return lines.Skip(1).Select(line => new Row(header.Zip(line.Split(','), (k, v) => (k, v)).ToDictionary(p => p.k, p => p.v))).ToList();
    }

    private sealed class Row(Dictionary<string, string> cells)
    {
        private static readonly string[] State = ["X", "Y", "Z", "X_DOT", "Y_DOT", "Z_DOT"];
        private static readonly string[] Axes = ["R", "T", "N", "RDOT", "TDOT", "NDOT"];

        public string Id => cells["Id"];
        public string Name1 => cells["Name1"];
        public string Name2 => cells["Name2"];
        public double this[string key] => double.Parse(cells[key], CultureInfo.InvariantCulture);

        /// <summary>Every check of the reader, but the schema for the one message that it refuses.</summary>
        public CcsdsReadOptions Options => new() { ValidateSchema = this["CD_AREA_OVER_MASS1"] >= 0.0 };

        /// <summary>A message in the text form, with the numbers of NASA's.</summary>
        public string Message()
        {
            var text = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"""
                CCSDS_CDM_VERS = 1.0
                CREATION_DATE = {cells["TCA"]}
                ORIGINATOR = TEST
                MESSAGE_ID = {Id}
                TCA = {cells["TCA"]}
                MISS_DISTANCE = {cells["MissDist_m"]} [m]
                RELATIVE_SPEED = {cells["Vrel_mps"]} [m/s]

                """));
            foreach (int k in new[] { 1, 2 })
            {
                text.Append(CultureInfo.InvariantCulture, $"""
                    OBJECT = OBJECT{k}
                    OBJECT_DESIGNATOR = {Id.Split('_')[k == 1 ? 0 : 2]}
                    CATALOG_NAME = SATCAT
                    OBJECT_NAME = {cells[$"Name{k}"]}
                    INTERNATIONAL_DESIGNATOR = UNKNOWN
                    EPHEMERIS_NAME = NONE
                    COVARIANCE_METHOD = CALCULATED
                    MANEUVERABLE = N/A
                    REF_FRAME = EME2000
                    CD_AREA_OVER_MASS = {cells[$"CD_AREA_OVER_MASS{k}"]} [m**2/kg]
                    SEDR = {cells[$"SEDR{k}"]} [W/kg]

                    """);
                for (int i = 0; i < 6; i++)
                {
                    text.Append(CultureInfo.InvariantCulture, $"{State[i]} = {cells[$"{State[i]}{k}"]} [{(i < 3 ? "km" : "km/s")}]\n");
                }

                for (int i = 0; i < 6; i++)
                {
                    for (int j = 0; j <= i; j++)
                    {
                        var unit = i < 3 ? "m**2" : j < 3 ? "m**2/s" : "m**2/s**2";
                        text.Append(CultureInfo.InvariantCulture, $"C{Axes[i]}_{Axes[j]} = {cells[$"C{Axes[i]}_{Axes[j]}{k}"]} [{unit}]\n");
                    }
                }
            }

            return text.ToString();
        }
    }
}
