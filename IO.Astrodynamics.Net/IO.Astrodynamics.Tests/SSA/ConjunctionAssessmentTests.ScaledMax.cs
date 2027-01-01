// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Ssa;
using Xunit;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The probability a better knowledge of the objects could reach (#1094), <see cref="CollisionProbability.ScaledMax(StateVector, StateVector, double, double)"/>,
/// against <c>tools/collision_probability/scaled_maximum_reference.py</c>, which searches the maximum on the integral itself
/// and gives its value at 50 digits. Its encounters are 2D, straight with a covariance that does not change: their objects
/// are about a Lagrange point here, which has no gravity of its own, where the expected number of collisions is the 2D
/// probability (#1137).
/// </summary>
public partial class ConjunctionAssessmentTests
{
    // Measured on Linux: 1.15e-4 under the reference on the flattest ridge (two covariances within 0.01 deg of the same
    // direction), 3.0e-5 at most elsewhere. A climb ends with the step that promises less than 1e-4, since each value is an
    // integral over the encounter, itself to 1e-5
    private const double ScaledMaxBound = 2.3e-4;

    private static readonly Lazy<JsonDocument> ScaledMaximumReference = new(() =>
        JsonDocument.Parse(File.ReadAllText("Data/CollisionProbabilityReference/scaled_maximum_reference.json")));

    [Fact]
    public void ScaledMax_DesignedEncounters_IsTheReferenceMaximum()
    {
        var center = WithoutGravity.Value;
        var tca = TimeSystem.Time.J2000Tdb;
        var designed = CollisionProbabilityReference.Value.RootElement.GetProperty("encounters").EnumerateArray()
            .ToDictionary(e => e.GetProperty("name").GetString()!);
        foreach (var row in ScaledMaximumReference.Value.RootElement.GetProperty("encounters").EnumerateArray())
        {
            // The states in km, as Foster2D_DesignedEncounters
            var (r1, v1, c1, r2, v2, c2, hardBodyRadius) = ReadEncounter(designed[row.GetProperty("name").GetString()!], 1.0);
            var s1 = new StateVector(r1, v1, center, tca, Frames.Frame.ICRF, BuildStateCovarianceFromPosition(c1!.Value));
            var s2 = new StateVector(r2, v2, center, tca, Frames.Frame.ICRF, BuildStateCovarianceFromPosition(c2!.Value));

            AssertScaledMax(row, s1, s2, hardBodyRadius);
        }
    }

    [Fact]
    public void ScaledMax_EncountersInThePlane_IsTheReferenceMaximum()
    {
        foreach (var row in ScaledMaximumReference.Value.RootElement.GetProperty("plane").EnumerateArray())
        {
            var miss = row.GetProperty("miss");
            var (s1, s2) = InThePlane(miss[0].GetDouble(), miss[1].GetDouble(), Plane(row.GetProperty("cov1")), Plane(row.GetProperty("cov2")));

            AssertScaledMax(row, s1, s2, row.GetProperty("hbr").GetDouble());
        }
    }

    private static void AssertScaledMax(JsonElement row, StateVector s1, StateVector s2, double hardBodyRadius)
    {
        var maximum = CollisionProbability.ScaledMax(s1, s2, hardBodyRadius, row.GetProperty("reduction").GetDouble());

        double error = RelativeError(maximum!.Value, row.GetProperty("maximum").GetProperty("pc"));
        Assert.True(error <= ScaledMaxBound, $"{row.GetProperty("name")}, {row.GetProperty("reduction")}: {maximum} {error:E2}");
        Assert.True(maximum >= CollisionProbability.Of(s1, s2, hardBodyRadius));
    }

    [Fact]
    public void ScaledMax_CovariancesOfNearlyTheSameShape_FollowsTheRidgeInAFewSteps()
    {
        // #1121: the search compared neighbours along a nearly flat ridge, 1 to 10 s and up to 1e5 integrals for these rows
        var rows = ScaledMaximumReference.Value.RootElement.GetProperty("plane").EnumerateArray()
            .Where(row => row.GetProperty("name").GetString()!.Contains("same shape")).ToArray();
        Assert.Equal(8, rows.Length);
        foreach (var row in rows)
        {
            var miss = row.GetProperty("miss");
            var search = Search(InThePlane(miss[0].GetDouble(), miss[1].GetDouble(), Plane(row.GetProperty("cov1")), Plane(row.GetProperty("cov2"))),
                row.GetProperty("hbr").GetDouble());

            double maximum = search.Run(row.GetProperty("reduction").GetDouble())!.Value;

            Assert.True(RelativeError(maximum, row.GetProperty("maximum").GetProperty("pc")) <= ScaledMaxBound);
            Assert.InRange(search.Surveys + search.Integrals, 1, 200);
        }
    }

    [Fact]
    public void ScaledMax_ManyPairsOfThinCovariances_StaysShortAndAboveEveryNodeOfTheSquare()
    {
        // Thin covariances of close shapes, whose ridge has any length and slope, and of unrelated ones; the seed is fixed
        var random = new Random(1121);
        double Between(double low, double high) => low * System.Math.Pow(high / low, random.NextDouble());
        Matrix Thin(double major, double minor, double angle)
        {
            var (sin, cos) = System.Math.SinCos(angle);
            var (a, b) = (major * major, minor * minor);
            return new Matrix(new[,] { { a * cos * cos + b * sin * sin, (a - b) * cos * sin }, { (a - b) * cos * sin, a * sin * sin + b * cos * cos } });
        }

        Matrix Times(double factor, Matrix covariance) => Matrix.Diagonal(factor, factor) * covariance;

        for (int i = 0; i < 60; i++)
        {
            double angle = System.Math.PI * random.NextDouble();
            var (major, minor) = (Between(3.0e3, 3.0e4), Between(30.0, 1500.0));
            var cov1 = Thin(major, minor, angle);
            var cov2 = i % 3 == 0
                ? Thin(Between(1.0e3, 3.0e4), Between(20.0, 500.0), System.Math.PI * random.NextDouble())
                : Thin(major * Between(0.02, 1.0), minor * Between(0.02, 1.0), angle + Between(1.0e-6, 0.05));
            double distance = Between(30.0, 5000.0);
            double direction = angle + (random.NextDouble() - 0.5) * Between(0.002, 1.0);
            double[] miss = [distance * System.Math.Cos(direction), distance * System.Math.Sin(direction)];
            var search = Search(InThePlane(miss[0], miss[1], cov1, cov2), 10.0);

            double maximum = search.Run(1000.0)!.Value;

            Assert.InRange(search.Integrals, 0, 300);
            for (int j = 0; j <= 6; j++)
            {
                for (int k = 0; k <= 6; k++)
                {
                    var reduced = Times(System.Math.Pow(10.0, -j), cov1) + Times(System.Math.Pow(10.0, -k), cov2);
                    double node = ConjunctionAssessment.ComputeFosterCollisionProbability(miss, reduced, 10.0) ?? 0.0;
                    Assert.True(node <= maximum * (1.0 + 1.0e-10), $"pair {i}, node {j} {k}: {node:R} above {maximum:R}");
                }
            }
        }
    }

    [Fact]
    public void ScaledMax_SigmasOfTheSizeOfTheDisc_FindsTheGreatestOfTwoMaxima()
    {
        // #1122: the shape of the disc counts, and the search stopped at another maximum, 0.4575. The reference is that of both searches of
        // tools/collision_probability/scaled_maximum_reference.py, at sigmas divided by 2.54 and by 1000
        var (s1, s2) = InThePlane(-9.854, 3.042, new Matrix(new[,] { { 272.0, 33.9 }, { 33.9, 4.23 } }), new Matrix(new[,] { { 265.0, 161.0 }, { 161.0, 97.9 } }));
        var search = Search((s1, s2), 10.0);

        double maximum = search.Run(1000.0)!.Value;

        Assert.InRange(maximum / 0.47662446732575413, 1.0 - 1.0e-6, 1.0 + 1.0e-6);
    }

    [Fact]
    public void ScaledMax_CircularCovariancesAndSmallDisc_IsTheClosedForm()
    {
        // The Pc of a disc small against the miss m and the circular sigma, R²/(2σ²) exp(−m²/(2σ²)), is greatest at σ² = m²/2,
        // R²/(e m²), whatever the shares of the two objects; the next order in (R/m)² is 1e-8 here
        const double miss = 5000.0;
        const double radius = 0.5;
        var (s1, s2) = InThePlane(miss, 0.0, Circular(2.0e4), Circular(3.0e4));

        double expected = radius * radius / (System.Math.E * miss * miss);
        Assert.InRange(CollisionProbability.ScaledMax(s1, s2, radius)!.Value / expected, 1.0 - ScaledMaxBound, 1.0 + 1.0e-5);

        // An object known exactly: the other one alone is reduced, to the same maximum
        var (exact1, exact2) = InThePlane(miss, 0.0, Circular(0.0), Circular(3.0e4));
        Assert.InRange(CollisionProbability.ScaledMax(exact1, exact2, radius)!.Value / expected, 1.0 - ScaledMaxBound, 1.0 + 1.0e-5);

        // Sigmas already below the best ones: nothing to gain by reducing them, and a reduction of 1
        var (known1, known2) = InThePlane(miss, 0.0, Circular(1.0e3), Circular(1.5e3));
        Assert.Equal(1.0, CollisionProbability.ScaledMax(known1, known2, radius)!.Value / CollisionProbability.Of(known1, known2, radius)!.Value, 1.0e-12);
        Assert.Equal(CollisionProbability.Of(s1, s2, radius), CollisionProbability.ScaledMax(s1, s2, radius, 1.0));

        // The more the sigmas may be reduced, the greater
        Assert.True(CollisionProbability.ScaledMax(s1, s2, radius, 2.0) < CollisionProbability.ScaledMax(s1, s2, radius, 4.0));
    }

    [Fact]
    public void ScaledMax_AnEncounter_IsThatOfItsStates_NullWithoutBothCovariances()
    {
        // Arrange: the encounters of the CDMs of the designed encounters, one with a covariance missing
        foreach (var encounter in CollisionProbabilityReference.Value.RootElement.GetProperty("encounters").EnumerateArray())
        {
            double hardBodyRadius = encounter.GetProperty("hbr").GetDouble() * 1000.0;
            var result = DesignedEncounterCdm(encounter).ToEncounter(hardBodyRadius);

            // Act
            var maximum = CollisionProbability.ScaledMax(result);

            // Assert
            Assert.Equal(CollisionProbability.ScaledMax(result.ProtectedState, result.SecondaryState, hardBodyRadius), maximum);
            Assert.Equal(encounter.GetProperty("exact").GetProperty("maximum").GetBoolean(), maximum is null);
            Assert.True(maximum is null || maximum >= result.ProbabilityOfCollision);
        }
    }

    [Fact]
    public void ScaledMax_RefusesItsArgumentsOutsideItsContract()
    {
        var (s1, s2) = InThePlane(100.0, 0.0, Circular(50.0), Circular(60.0));
        var encounter = DesignedEncounterCdm(CollisionProbabilityReference.Value.RootElement.GetProperty("encounters")[0]).ToEncounter(10.0);

        foreach (double reduction in new[] { 0.0, 0.99, 1.1e6, double.NaN, double.PositiveInfinity })
        {
            Assert.Equal("maximumReduction", Assert.Throws<ArgumentOutOfRangeException>(() => CollisionProbability.ScaledMax(s1, s2, 10.0, reduction)).ParamName);
            Assert.Equal("maximumReduction", Assert.Throws<ArgumentOutOfRangeException>(() => CollisionProbability.ScaledMax(encounter, reduction)).ParamName);
        }

        Assert.Equal("combinedHardBodyRadiusMeters", Assert.Throws<ArgumentOutOfRangeException>(() => CollisionProbability.ScaledMax(s1, s2, 0.0)).ParamName);
        Assert.Throws<ArgumentNullException>(() => CollisionProbability.ScaledMax(null, s2, 10.0));
        Assert.Throws<ArgumentNullException>(() => CollisionProbability.ScaledMax((EncounterCase)null));
        var bare = new StateVector(s2.Position, s2.Velocity, s2.Observer, s2.Epoch, s2.Frame);
        Assert.Null(CollisionProbability.ScaledMax(s1, bare, 10.0));
    }

    private static readonly Lazy<IO.Astrodynamics.Body.LagrangePoint> WithoutGravity = new(() => new IO.Astrodynamics.Body.LagrangePoint(SolarSystemObjects.LagrangePoints.L2));

    private static ScaledMaximumSearch Search((StateVector First, StateVector Second) pair, double radius) =>
        new(OrbitUncertainty.FromState(pair.First, pair.First.Covariance!.Value, out _),
            OrbitUncertainty.FromState(pair.Second, pair.Second.Covariance!.Value, out _), radius);

    private static Matrix Circular(double sigma) => new(new[,] { { sigma * sigma, 0.0 }, { 0.0, sigma * sigma } });

    private static Matrix Plane(JsonElement terms) => new(new[,]
        { { terms[0].GetDouble(), terms[1].GetDouble() }, { terms[1].GetDouble(), terms[2].GetDouble() } });

    // Two states whose encounter plane is the (x, y) plane: the relative velocity along z
    private static (StateVector, StateVector) InThePlane(double missX, double missY, Matrix plane1, Matrix plane2)
    {
        StateVector State(double x, double y, double speed, Matrix plane) => new(new Vector3(x, y, 0.0), new Vector3(0.0, 0.0, speed), WithoutGravity.Value,
            TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF, BuildStateCovarianceFromPosition(BuildPositionCovariance(new[,]
                { { plane.Get(0, 0), plane.Get(0, 1), 0.0 }, { plane.Get(1, 0), plane.Get(1, 1), 0.0 }, { 0.0, 0.0, 1.0e4 } })));
        return (State(0.0, 7.0e6, 7.5e3, plane1), State(missX, 7.0e6 + missY, -7.5e3, plane2));
    }
}
