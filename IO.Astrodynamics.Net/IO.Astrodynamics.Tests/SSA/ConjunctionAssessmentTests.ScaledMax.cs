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
/// and gives its value at 50 digits.
/// </summary>
public partial class ConjunctionAssessmentTests
{
    // Measured on Linux: 1.4e-8 at most, the step of the pattern search, 1e-4, to the second order
    private const double ScaledMaxBound = 1e-7;

    private static readonly Lazy<JsonDocument> ScaledMaximumReference = new(() =>
        JsonDocument.Parse(File.ReadAllText("Data/CollisionProbabilityReference/scaled_maximum_reference.json")));

    [Fact]
    public void ScaledMax_DesignedEncounters_IsTheReferenceMaximum()
    {
        var earth = CreateEarth();
        var tca = TimeSystem.Time.J2000Tdb;
        var designed = CollisionProbabilityReference.Value.RootElement.GetProperty("encounters").EnumerateArray()
            .ToDictionary(e => e.GetProperty("name").GetString()!);
        foreach (var row in ScaledMaximumReference.Value.RootElement.GetProperty("encounters").EnumerateArray())
        {
            // The states in km, as Foster2D_DesignedEncounters
            var (r1, v1, c1, r2, v2, c2, hardBodyRadius) = ReadEncounter(designed[row.GetProperty("name").GetString()!], 1.0);
            var s1 = new StateVector(r1, v1, earth, tca, Frames.Frame.ICRF, BuildStateCovarianceFromPosition(c1!.Value));
            var s2 = new StateVector(r2, v2, earth, tca, Frames.Frame.ICRF, BuildStateCovarianceFromPosition(c2!.Value));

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
        Assert.True(maximum >= CollisionProbability.Foster2D(s1, s2, hardBodyRadius));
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
        Assert.Equal(1.0, CollisionProbability.ScaledMax(s1, s2, radius)!.Value / expected, 7);

        // Sigmas already below the best ones: nothing to gain by reducing them, the Pc bit for bit; and a reduction of 1
        var (known1, known2) = InThePlane(miss, 0.0, Circular(1.0e3), Circular(1.5e3));
        Assert.Equal(CollisionProbability.Foster2D(known1, known2, radius), CollisionProbability.ScaledMax(known1, known2, radius));
        Assert.Equal(CollisionProbability.Foster2D(s1, s2, radius), CollisionProbability.ScaledMax(s1, s2, radius, 1.0));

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

    private static Matrix Circular(double sigma) => new(new[,] { { sigma * sigma, 0.0 }, { 0.0, sigma * sigma } });

    private static Matrix Plane(JsonElement terms) => new(new[,]
        { { terms[0].GetDouble(), terms[1].GetDouble() }, { terms[1].GetDouble(), terms[2].GetDouble() } });

    // Two states whose encounter plane is the (x, y) plane: the relative velocity along z
    private static (StateVector, StateVector) InThePlane(double missX, double missY, Matrix plane1, Matrix plane2)
    {
        var earth = CreateEarth();
        StateVector State(double x, double y, double speed, Matrix plane) => new(new Vector3(x, y, 0.0), new Vector3(0.0, 0.0, speed), earth,
            TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF, BuildStateCovarianceFromPosition(BuildPositionCovariance(new[,]
                { { plane.Get(0, 0), plane.Get(0, 1), 0.0 }, { plane.Get(1, 0), plane.Get(1, 1), 0.0 }, { 0.0, 0.0, 1.0 } })));
        return (State(0.0, 7.0e6, 7.5e3, plane1), State(missX, 7.0e6 + missY, -7.5e3, plane2));
    }
}
