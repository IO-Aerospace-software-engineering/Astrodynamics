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
        // the coefficients, with the arithmetic of lot 2 of #956 ((Re/r)^n by a running product, applied once per degree
        // to its m sums), at degree 70, at a pole, near it and away from it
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
            double reOverRn = reOverR;
            for (int n = 2; n <= degree; n++)
            {
                reOverRn *= reOverR;
                double sr = 0.0, sp = 0.0, sl = 0.0;
                for (int m = 0; m <= n; m++)
                {
                    var coefficient = reader.ReadCoefficient((ushort)n, (ushort)m);
                    double cs = coefficient.C * cosM[m] + coefficient.S * sinM[m];
                    double sc = coefficient.S * cosM[m] - coefficient.C * sinM[m];
                    sr += p[n][m] * cs;
                    sp += dP[n][m] * cs;
                    sl += m * p[n][m] * sc;
                }

                expectedDVdr += (n + 1) * reOverRn * sr;
                expectedDVdPhi += reOverRn * sp;
                expectedDVdLambda += reOverRn * sl;
            }

            // Assert
            string at = $"sin φ = {sin:R}, cos φ = {cos:R}";
            AssertSameBits(expectedDVdr, dVdr, "dV/dr", at);
            AssertSameBits(expectedDVdPhi, dVdPhi, "dV/dφ", at);
            AssertSameBits(expectedDVdLambda, dVdLambda, "dV/dλ", at);
        }
    }

    [Theory]
    [InlineData(10)]
    [InlineData(70)]
    public void Sums_AreAtLeastAsCloseToAnExtendedPrecisionReference_AsThePowerPerTermWas(int degree)
    {
        // Arrange: the table, the coefficients and the cos(mλ), sin(mλ) of the field at random points from 200 km above
        // the surface to the GEO radius; the reference sums of these doubles in double-double arithmetic (about 32
        // digits), (Re/r)^n included; the error of a sum relative to the sum of the magnitudes of its terms
        var reader = new GeopotentialModelReader(new StreamReader(GeopotentialTestModels.To70Path));
        var field = new GeopotentialGravitationalField(reader, degree, null, null, 1.0, null,
            GeopotentialCentralTerm.BodyGravitationalParameter);
        var (p, dP) = LegendreFunctions.AllocateLegendreTable(degree);
        var random = new Random(9561);
        double worstNew = 0.0, worstFormer = 0.0;

        for (int point = 0; point < 400; point++)
        {
            double phi = (random.NextDouble() - 0.5) * System.Math.PI;
            double lambda = (random.NextDouble() * 2.0 - 1.0) * System.Math.PI;
            double reOverR = 6378136.3 / (6578136.3 + random.NextDouble() * 35786000.0);
            double sin = System.Math.Sin(phi), cos = System.Math.Cos(phi);

            // Act: the sums of the field (lot 2), and the former arithmetic, Math.Pow per degree inside every term
            field.GradientSums(sin, cos, System.Math.Cos(lambda), System.Math.Sin(lambda), reOverR, tablePath: false,
                out double dVdr, out double dVdPhi, out double dVdLambda);

            LegendreFunctions.ComputeGeodesyNormalizedLegendreTable(degree, sin, cos, p, dP);
            var (cosM, sinM) = MultipleAngles(lambda, degree);
            double formerDVdr = 0.0, formerDVdPhi = 0.0, formerDVdLambda = 0.0;
            DoubleDouble refDVdr = default, refDVdPhi = default, refDVdLambda = default;
            double magnitudeDVdr = 0.0, magnitudeDVdPhi = 0.0, magnitudeDVdLambda = 0.0;
            var reOverRn = new DoubleDouble(reOverR);
            for (int n = 2; n <= degree; n++)
            {
                double powered = System.Math.Pow(reOverR, n);
                reOverRn *= reOverR;
                for (int m = 0; m <= n; m++)
                {
                    var coefficient = reader.ReadCoefficient((ushort)n, (ushort)m);
                    double cs = coefficient.C * cosM[m] + coefficient.S * sinM[m];
                    double sc = coefficient.S * cosM[m] - coefficient.C * sinM[m];
                    formerDVdr += (n + 1) * powered * p[n][m] * cs;
                    formerDVdPhi += powered * dP[n][m] * cs;
                    formerDVdLambda += m * powered * p[n][m] * sc;

                    var csExact = new DoubleDouble(coefficient.C) * cosM[m] + new DoubleDouble(coefficient.S) * sinM[m];
                    var scExact = new DoubleDouble(coefficient.S) * cosM[m] - new DoubleDouble(coefficient.C) * sinM[m];
                    var radial = reOverRn * (n + 1) * p[n][m] * csExact;
                    var latitude = reOverRn * dP[n][m] * csExact;
                    var longitude = reOverRn * m * p[n][m] * scExact;
                    refDVdr += radial;
                    refDVdPhi += latitude;
                    refDVdLambda += longitude;
                    magnitudeDVdr += System.Math.Abs(radial.Value);
                    magnitudeDVdPhi += System.Math.Abs(latitude.Value);
                    magnitudeDVdLambda += System.Math.Abs(longitude.Value);
                }
            }

            worstNew = System.Math.Max(worstNew, System.Math.Max(
                RelativeError(dVdr, refDVdr, magnitudeDVdr), System.Math.Max(
                    RelativeError(dVdPhi, refDVdPhi, magnitudeDVdPhi),
                    RelativeError(dVdLambda, refDVdLambda, magnitudeDVdLambda))));
            worstFormer = System.Math.Max(worstFormer, System.Math.Max(
                RelativeError(formerDVdr, refDVdr, magnitudeDVdr), System.Math.Max(
                    RelativeError(formerDVdPhi, refDVdPhi, magnitudeDVdPhi),
                    RelativeError(formerDVdLambda, refDVdLambda, magnitudeDVdLambda))));
        }

        // Assert: within a few ε of the sum of the magnitudes, no further from the reference than the former arithmetic
        Assert.True(worstNew <= worstFormer, $"degree {degree}: {worstNew:E2} against {worstFormer:E2} before");
        Assert.True(worstNew < 1e-14, $"degree {degree}: {worstNew:E2}");
    }

    private static double RelativeError(double value, DoubleDouble reference, double magnitude) =>
        System.Math.Abs((new DoubleDouble(value) - reference).Value) / magnitude;

    // cos(mλ) and sin(mλ) by the recurrence of the field
    private static (double[] Cos, double[] Sin) MultipleAngles(double lambda, int degree)
    {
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

        return (cosM, sinM);
    }

    /// <summary>A double-double number (Dekker, Knuth): the unevaluated sum of two doubles, about 32 digits.</summary>
    private readonly record struct DoubleDouble(double Value, double Low = 0.0)
    {
        public static DoubleDouble operator +(DoubleDouble a, DoubleDouble b)
        {
            var (s, e) = TwoSum(a.Value, b.Value);
            return Normalize(s, e + a.Low + b.Low);
        }

        public static DoubleDouble operator -(DoubleDouble a, DoubleDouble b) => a + new DoubleDouble(-b.Value, -b.Low);

        public static DoubleDouble operator *(DoubleDouble a, DoubleDouble b)
        {
            double product = a.Value * b.Value;
            double error = System.Math.FusedMultiplyAdd(a.Value, b.Value, -product);
            return Normalize(product, error + a.Value * b.Low + a.Low * b.Value);
        }

        public static DoubleDouble operator *(DoubleDouble a, double b) => a * new DoubleDouble(b);

        private static (double Sum, double Error) TwoSum(double a, double b)
        {
            double s = a + b;
            double bb = s - a;
            return (s, (a - (s - bb)) + (b - bb));
        }

        private static DoubleDouble Normalize(double high, double low)
        {
            double s = high + low;
            return new DoubleDouble(s, low - (s - high));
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
