// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.Math;
using Xunit;

namespace IO.Astrodynamics.Tests.Math;

/// <summary>
/// <c>GeodesyLegendreRecursion</c>, the recursion of the geopotential with its coefficients computed once per degree
/// (#956): the doubles of <see cref="LegendreFunctions.ComputeGeodesyNormalizedLegendreTable"/> bit for bit, at the
/// poles, in the near-pole branch, at its threshold, at the equator and at random latitudes, and one instance per degree.
/// </summary>
public class GeodesyLegendreRecursionTests
{
    /// <summary>The (sin φ, cos φ) pairs of the comparison.</summary>
    private static IEnumerable<(double Sin, double Cos)> Latitudes()
    {
        // The poles, and the near-pole branch (|cos φ| < 1e-15), where sin φ rounds to ±1
        yield return (1.0, 0.0);
        yield return (-1.0, 0.0);
        foreach (double cos in new[] { 1.0e-16, 5.0e-16, -5.0e-16, System.Math.BitDecrement(1.0e-15) })
        {
            yield return (System.Math.Sqrt(1.0 - cos * cos), cos);
            yield return (-System.Math.Sqrt(1.0 - cos * cos), cos);
        }

        // The threshold itself and just above it, outside the near-pole branch
        foreach (double cos in new[] { 1.0e-15, System.Math.BitIncrement(1.0e-15) })
        {
            yield return (System.Math.Sqrt(1.0 - cos * cos), cos);
            yield return (-System.Math.Sqrt(1.0 - cos * cos), cos);
        }

        // The equator
        yield return (0.0, 1.0);

        // Random latitudes, seeded, as the field forms them
        var random = new Random(956);
        for (int i = 0; i < 40; i++)
        {
            double phi = (random.NextDouble() - 0.5) * System.Math.PI;
            yield return (System.Math.Sin(phi), System.Math.Cos(phi));
        }
    }

    [Fact]
    public void Compute_IsTheTableOfLegendreFunctions_BitForBit_ForEveryDegreeTo70()
    {
        var latitudes = Latitudes().ToArray();
        for (int degree = 0; degree <= 70; degree++)
        {
            // Arrange
            var recursion = GeodesyLegendreRecursion.ForDegree(degree);
            var p = new double[recursion.Size];
            var dP = new double[recursion.Size];
            var (expectedP, expectedDP) = LegendreFunctions.AllocateLegendreTable(degree);

            foreach (var (sin, cos) in latitudes)
            {
                // Act: the buffers hold the values of the previous latitude, as the field's do
                LegendreFunctions.ComputeGeodesyNormalizedLegendreTable(degree, sin, cos, expectedP, expectedDP);
                recursion.Compute(sin, cos, p, dP);

                // Assert
                for (int n = 0; n <= degree; n++)
                {
                    for (int m = 0; m <= n; m++)
                    {
                        int i = GeodesyLegendreRecursion.Index(n, m);
                        AssertSameBits(expectedP[n][m], p[i], degree, n, m, sin, cos);
                        AssertSameBits(expectedDP[n][m], dP[i], degree, n, m, sin, cos);
                    }
                }
            }
        }
    }

    [Fact]
    public void ForDegree_IsOneInstancePerDegree_SharedAcrossThreads()
    {
        // Act: the first use of a degree from many threads at once
        var instances = new GeodesyLegendreRecursion[64];
        Parallel.For(0, instances.Length, i => instances[i] = GeodesyLegendreRecursion.ForDegree(67));

        // Assert
        Assert.All(instances, instance => Assert.Same(instances[0], instance));
        Assert.Same(GeodesyLegendreRecursion.ForDegree(10), GeodesyLegendreRecursion.ForDegree(10));
        Assert.NotSame(GeodesyLegendreRecursion.ForDegree(10), GeodesyLegendreRecursion.ForDegree(11));
        Assert.Equal(67, instances[0].MaxDegree);
        Assert.Equal(68 * 69 / 2, instances[0].Size);
    }

    [Fact]
    public void Index_IsTheTriangularIndex()
    {
        Assert.Equal(0, GeodesyLegendreRecursion.Index(0, 0));
        Assert.Equal(1, GeodesyLegendreRecursion.Index(1, 0));
        Assert.Equal(2, GeodesyLegendreRecursion.Index(1, 1));
        Assert.Equal(3, GeodesyLegendreRecursion.Index(2, 0));
        Assert.Equal(70 * 71 / 2 + 70, GeodesyLegendreRecursion.Index(70, 70));
    }

    [Fact]
    public void IsNearPole_IsThePredicateOfTheTable()
    {
        Assert.True(GeodesyLegendreRecursion.IsNearPole(0.0));
        Assert.True(GeodesyLegendreRecursion.IsNearPole(System.Math.BitDecrement(1.0e-15)));
        Assert.True(GeodesyLegendreRecursion.IsNearPole(-5.0e-16));
        Assert.False(GeodesyLegendreRecursion.IsNearPole(1.0e-15));
        Assert.False(GeodesyLegendreRecursion.IsNearPole(-1.0e-15));
        Assert.False(GeodesyLegendreRecursion.IsNearPole(double.NaN));
    }

    private static void AssertSameBits(double expected, double actual, int degree, int n, int m, double sin, double cos)
    {
        if (BitConverter.DoubleToInt64Bits(expected) != BitConverter.DoubleToInt64Bits(actual))
        {
            Assert.Fail($"Degree {degree}, (n, m) = ({n}, {m}), sin φ = {sin:R}, cos φ = {cos:R}: expected {expected:R}, " +
                        $"got {actual:R}");
        }
    }
}
