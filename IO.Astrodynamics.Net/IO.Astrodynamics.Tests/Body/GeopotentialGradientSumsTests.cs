// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Physics;
using Xunit;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// The sums of the gradient of the geopotential in one pass (<c>GeodesyLegendreRecursion.ComputeGradientSums</c>,
/// #956) pinned to the Legendre table and the sums over it, the path of the near-pole latitudes, bit for bit for every
/// degree from 2 to 70: the two implementations of the recursion must stay the same doubles.
/// </summary>
public class GeopotentialGradientSumsTests
{
    /// <summary>The (sin φ, cos φ) pairs of the comparison.</summary>
    private static IEnumerable<(double Sin, double Cos)> Latitudes()
    {
        // |cos φ| just below the threshold (the table on both paths), at it and just above (the one pass)
        foreach (double cos in new[]
                 {
                     System.Math.BitDecrement(1.0e-15), 1.0e-15, System.Math.BitIncrement(1.0e-15), 1.0e-12
                 })
        {
            yield return (System.Math.Sqrt(1.0 - cos * cos), cos);
            yield return (-System.Math.Sqrt(1.0 - cos * cos), cos);
        }

        // The equator
        yield return (0.0, 1.0);

        // Random latitudes, seeded, as the field forms them
        var random = new Random(9560);
        for (int i = 0; i < 12; i++)
        {
            double phi = (random.NextDouble() - 0.5) * System.Math.PI;
            yield return (System.Math.Sin(phi), System.Math.Cos(phi));
        }
    }

    [Fact]
    public void OnePass_IsTheTableAndItsSums_BitForBit_ForEveryDegreeFrom2To70()
    {
        // Arrange: one reader of EGM2008 for the 69 fields, random longitudes and Re/r of a LEO, a GEO and the surface
        var reader = new GeopotentialModelReader(new StreamReader(GeopotentialTestModels.To70Path));
        var random = new Random(956);
        var latitudes = Latitudes().ToArray();
        var longitudes = Enumerable.Range(0, 4).Select(_ => (random.NextDouble() * 2.0 - 1.0) * System.Math.PI)
            .Append(0.0).ToArray();
        var reOverRs = new[] { 6378136.3 / 6778000.0, 6378136.3 / 42164000.0, 1.0 };

        for (int degree = 2; degree <= 70; degree++)
        {
            var field = new GeopotentialGravitationalField(reader, degree, null, null, 1.0, null,
                GeopotentialCentralTerm.BodyGravitationalParameter);
            foreach (var (sin, cos) in latitudes)
            {
                foreach (double lambda in longitudes)
                {
                    foreach (double reOverR in reOverRs)
                    {
                        // Act: the path of the acceleration, then the table and its sums
                        field.GradientSums(sin, cos, System.Math.Cos(lambda), System.Math.Sin(lambda), reOverR,
                            tablePath: false, out double dVdr, out double dVdPhi, out double dVdLambda);
                        field.GradientSums(sin, cos, System.Math.Cos(lambda), System.Math.Sin(lambda), reOverR,
                            tablePath: true, out double tableDVdr, out double tableDVdPhi, out double tableDVdLambda);

                        // Assert
                        string at = $"degree {degree}, sin φ = {sin:R}, cos φ = {cos:R}, λ = {lambda:R}, Re/r = {reOverR:R}";
                        AssertSameBits(tableDVdr, dVdr, "dV/dr", at);
                        AssertSameBits(tableDVdPhi, dVdPhi, "dV/dφ", at);
                        AssertSameBits(tableDVdLambda, dVdLambda, "dV/dλ", at);
                    }
                }
            }
        }
    }

    [Fact]
    public void TablePath_IsTheTableOfLegendreFunctions_AndTheSumsOverIt()
    {
        // Arrange: the sums written over LegendreFunctions.ComputeGeodesyNormalizedLegendreTable and the jagged table of
        // the coefficients, as the field summed before #956, at degree 70, at a pole, near it and away from it
        const int degree = 70;
        var reader = new GeopotentialModelReader(new StreamReader(GeopotentialTestModels.To70Path));
        var field = new GeopotentialGravitationalField(reader, degree, null, null, 1.0, null,
            GeopotentialCentralTerm.BodyGravitationalParameter);
        var (p, dP) = LegendreFunctions.AllocateLegendreTable(degree);
        const double lambda = 1.2345;
        const double reOverR = 0.94;

        foreach (var (sin, cos) in new[] { (1.0, 0.0), (-1.0, 5.0e-16), (0.6, 0.8) })
        {
            // Act
            field.GradientSums(sin, cos, System.Math.Cos(lambda), System.Math.Sin(lambda), reOverR, tablePath: true,
                out double dVdr, out double dVdPhi, out double dVdLambda);

            LegendreFunctions.ComputeGeodesyNormalizedLegendreTable(degree, sin, cos, p, dP);
            double cosLambda = System.Math.Cos(lambda);
            var cosM = new double[degree + 1];
            var sinM = new double[degree + 1];
            cosM[0] = 1.0;
            cosM[1] = cosLambda;
            sinM[1] = System.Math.Sin(lambda);
            for (int m = 2; m <= degree; m++)
            {
                cosM[m] = 2.0 * cosLambda * cosM[m - 1] - cosM[m - 2];
                sinM[m] = 2.0 * cosLambda * sinM[m - 1] - sinM[m - 2];
            }

            double expectedDVdr = 0.0, expectedDVdPhi = 0.0, expectedDVdLambda = 0.0;
            for (int n = 2; n <= degree; n++)
            {
                double reOverRn = System.Math.Pow(reOverR, n);
                for (int m = 0; m <= n; m++)
                {
                    var coefficient = reader.ReadCoefficient((ushort)n, (ushort)m);
                    double cs = coefficient.C * cosM[m] + coefficient.S * sinM[m];
                    double sc = coefficient.S * cosM[m] - coefficient.C * sinM[m];
                    expectedDVdr += (n + 1) * reOverRn * p[n][m] * cs;
                    expectedDVdPhi += reOverRn * dP[n][m] * cs;
                    expectedDVdLambda += m * reOverRn * p[n][m] * sc;
                }
            }

            // Assert
            string at = $"sin φ = {sin:R}, cos φ = {cos:R}";
            AssertSameBits(expectedDVdr, dVdr, "dV/dr", at);
            AssertSameBits(expectedDVdPhi, dVdPhi, "dV/dφ", at);
            AssertSameBits(expectedDVdLambda, dVdLambda, "dV/dλ", at);
        }
    }

    private static void AssertSameBits(double expected, double actual, string sum, string at)
    {
        if (BitConverter.DoubleToInt64Bits(expected) != BitConverter.DoubleToInt64Bits(actual))
        {
            Assert.Fail($"{sum} at {at}: expected {expected:R}, got {actual:R}");
        }
    }
}
