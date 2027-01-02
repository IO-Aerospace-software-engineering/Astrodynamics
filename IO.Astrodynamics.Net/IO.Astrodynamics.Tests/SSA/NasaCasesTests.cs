// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The other encounters with which NASA tests its programs (CARA Analysis Tools, commit 43f0160f): eight operational messages from 2008 to 2017, and
/// the twelve encounters of S. Alfano, "Satellite Conjunction Monte Carlo Analysis" (AAS 09-233, 2009), from 2 cm/s on two geosynchronous orbits
/// to 520 m/s, each with a Monte Carlo of 1e8 draws.
/// </summary>
/// <remarks><c>Data/NasaEncounters</c> has the numbers, <c>tools/nasa_encounters/extract_cases.py</c> writes them.</remarks>
public class NasaCasesTests
{
    private readonly ITestOutputHelper _output;

    public NasaCasesTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    public static TheoryData<string> Messages => [.. NasaEncounter.Read("messages.csv").Select(row => row.Id)];

    public static TheoryData<int> AlfanoCases => [.. Enumerable.Range(1, 12)];

    /// <summary>
    /// The eight operational messages, from the text to the two probabilities: METOP-A and a debris of Fengyun 1C in August 2017, whose 2D
    /// probability is 1e-15 of the real one; two satellites that fly together at 1 cm/s, 8 m apart; an encounter at 50 km whose probability is nothing.
    /// </summary>
    /// <remarks>The values are those of the programs of NASA, whose tests accept 1e-3. Ours are 7e-4 to 8.5e-4 below its <c>Pc3D_Hall</c> where
    /// that one integrates a fast encounter, and 5e-6 from it on the slow one.</remarks>
    [Theory]
    [MemberData(nameof(Messages))]
    public void AnOperationalMessage_TheTwoProbabilitiesOfNasa(string id)
    {
        var row = NasaEncounter.Read("messages.csv").Single(r => r.Id == id);

        var encounter = Cdm.Parse(row.Message()).ToEncounter(row["HBR_m"]);

        double flat = TwoDimensionalProbability.Of(encounter), probability = encounter.ProbabilityOfCollision!.Value;
        Write($"{row["Vrel_mps"]} m/s: 2D {flat:E6} for {row["Pc2D"]:E6}, expected {probability:E6} for {row["Nc3D"]:E6}");
        Assert.Equal(row["Pc2D"], flat, 1e-3 * row["Pc2D"]);
        Assert.Equal(row["Nc3D"], probability, 1e-3 * row["Nc3D"]);
    }

    /// <summary>
    /// The twelve of Alfano, over the durations of the Monte Carlo: within 6e-4 of NASA's <c>Pc3D_Hall</c> (the sixth digit for five of them), and in
    /// the 95 % interval of the Monte Carlo of 1e8 draws, but for the last, at 1.91 half widths, where NASA's value is at 1.95.
    /// </summary>
    /// <remarks>The 2D probability of the same states is from 0.4 to 1.1 times these values: here it is the time spent together that it misses.</remarks>
    [Theory]
    [MemberData(nameof(AlfanoCases))]
    public void AnEncounterOfAlfano_TheValueOfNasaAndOfTheMonteCarlo(int number)
    {
        var row = NasaEncounter.Read("alfano.csv")[number - 1];
        var (first, second) = (State(row, 1), State(row, 2));
        double radius = row["HBR_m"], limit = row["Limit_s"];

        // A burn at each end stops the approach there, as the Monte Carlo did
        TimeSystem.Time[] ends = [first.Epoch.AddSeconds(-limit), first.Epoch.AddSeconds(limit)];
        var probability = new EncounterProbability(first, first.Covariance, second, second.Covariance, radius, ends).Compute().Probability!.Value;

        double half = (row["PcSDMCHi"] - row["PcSDMCLo"]) / 2.0;
        double widths = System.Math.Abs(probability - row["PcSDMC"]) / half;
        Write($"{number}: {(second.Velocity - first.Velocity).Magnitude():F3} m/s, 2D {CollisionProbability.Foster2D(first, second, radius):E4}, expected {probability:E6}, gap with Nc3D {probability / row["Nc3D"] - 1.0:E2}, {widths:F2} half widths of the Monte Carlo");
        Assert.Equal(row["Nc3D"], probability, 1e-3 * row["Nc3D"]);
        Assert.True(widths <= (number == 12 ? 2.0 : 1.0), $"{widths} half widths");
    }

    /// <summary>
    /// The greatest probability that a better knowledge of two objects that stay together could give: above every node of a grid of the reduced
    /// covariances, which a search by straight encounters alone gave up on (cases 9, 10 and 12).
    /// </summary>
    [Theory]
    [InlineData(4)]
    [InlineData(7)]
    [InlineData(9)]
    [InlineData(11)]
    [InlineData(12)]
    public void AnEncounterOfAlfano_WhatABetterKnowledgeCouldGive_IsAboveEveryReducedCovariance(int number)
    {
        var row = NasaEncounter.Read("alfano.csv")[number - 1];
        var (first, second) = (State(row, 1), State(row, 2));
        double radius = row["HBR_m"];
        var (orbit1, orbit2) = (OrbitUncertainty.FromState(first, first.Covariance!.Value, out _), OrbitUncertainty.FromState(second, second.Covariance!.Value, out _));
        double greatest = 0.0;
        for (int i = 0; i <= 7; i++)
        {
            for (int j = 0; j <= 7; j++)
            {
                double node = ExpectedCollisions.Survey(orbit1.Scaled(System.Math.Pow(10.0, -3.0 * i / 7.0)), orbit2.Scaled(System.Math.Pow(10.0, -3.0 * j / 7.0)), radius,
                    double.PositiveInfinity, double.PositiveInfinity)!.Value;
                greatest = System.Math.Max(greatest, node);
            }
        }

        double maximum = CollisionProbability.ScaledMax(first, second, radius)!.Value;

        Write($"{number}: {CollisionProbability.Of(first, second, radius):E4}, could reach {maximum:E4}, the grid {greatest:E4}");
        Assert.InRange(maximum / greatest, 1.0 - 1e-3, 1.1);
    }

    internal static StateVector State(NasaEncounter row, int k)
    {
        var covariance = new double[6, 6];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j <= i; j++)
            {
                covariance[i, j] = covariance[j, i] = row[$"P{i + 1}{j + 1}_{k}"];
            }
        }

        double S(int i) => row[$"S{i}_{k}"];
        return new StateVector(new Vector3(S(1), S(2), S(3)), new Vector3(S(4), S(5), S(6)), PlanetsAndMoons.EarthBody,
            TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF, new Matrix(covariance));
    }

    private void Write(FormattableString text) => _output.WriteLine(text.ToString(CultureInfo.InvariantCulture));
}
