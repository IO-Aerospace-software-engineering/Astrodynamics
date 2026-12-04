// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The encounter arc θ = n (R + 3 σ_v) / v_rel (#403): <see cref="EncounterQualityFlags.LowRelativeVelocityEncounter"/>
/// raised at θ ≥ <see cref="ConjunctionAnalysisOptions.EncounterArcThresholdRadians"/> whatever the relative speed, the
/// threshold set against a Monte Carlo of the probability (<c>FosterMonteCarloValidationTests</c>).
/// </summary>
public partial class ConjunctionAssessmentTests
{
    [Fact]
    public void EncounterArc_CircularOrbitDiagonalCovariance_IsTheClosedForm()
    {
        // Arrange: a circular orbit of radius r and speed v (n = v / r), the relative velocity along z, a combined
        // covariance whose position variance along z is σ²
        var earth = CreateEarth();
        const double radius = 7_000_000.0, speed = 7_546.0, relativeSpeed = 3.0, sigma = 1_500.0, hardBody = 13.0;
        var state = new StateVector(new Vector3(radius, 0.0, 0.0), new Vector3(0.0, speed, 0.0), earth,
            TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        var covariance = Matrix.Diagonal(new[] { 4.0e6, 9.0e6, sigma * sigma, 1.0, 1.0, 1.0 });

        // Act
        double arc = ConjunctionAssessment.EncounterArc(state, new Vector3(0.0, 0.0, relativeSpeed), covariance, hardBody);
        double withoutCovariance = ConjunctionAssessment.EncounterArc(state, new Vector3(0.0, 0.0, relativeSpeed),
            new Matrix(6, 6), hardBody);
        double atRest = ConjunctionAssessment.EncounterArc(state, Vector3.Zero, covariance, hardBody);

        // Assert: the closed form, σ_v = 0 without a covariance, +∞ at a relative speed of zero
        double expected = speed / radius * (hardBody + 3.0 * sigma) / relativeSpeed;
        Assert.Equal(expected, arc, expected * 1e-12);
        Assert.Equal(speed / radius * hardBody / relativeSpeed, withoutCovariance, 1e-15);
        Assert.True(double.IsPositiveInfinity(atRest));
    }

    [Fact]
    public void EncounterArc_ObliqueRelativeVelocity_ReadsTheVarianceAlongIt()
    {
        // Arrange: a full position block; the variance along the unit vector u of the relative velocity is uᵀ P u
        var earth = CreateEarth();
        var state = new StateVector(new Vector3(7_000_000.0, 0.0, 0.0), new Vector3(0.0, 7_546.0, 0.0), earth,
            TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        var terms = new double[6, 6];
        double[,] position = { { 4.0e6, 1.0e6, -2.0e5 }, { 1.0e6, 2.5e7, 3.0e6 }, { -2.0e5, 3.0e6, 9.0e6 } };
        for (int i = 0; i < 3; i++)
        {
            terms[i + 3, i + 3] = 1.0;
            for (int j = 0; j < 3; j++)
            {
                terms[i, j] = position[i, j];
            }
        }

        var relative = new Vector3(0.5, 2.0, -1.0);

        // Act
        double arc = ConjunctionAssessment.EncounterArc(state, relative, new Matrix(terms), 20.0);

        // Assert
        double norm = relative.Magnitude();
        double[] u = { 0.5 / norm, 2.0 / norm, -1.0 / norm };
        double variance = 0.0;
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                variance += u[i] * position[i, j] * u[j];
            }
        }

        double expected = 7_546.0 / 7_000_000.0 * (20.0 + 3.0 * System.Math.Sqrt(variance)) / norm;
        Assert.Equal(expected, arc, expected * 1e-12);
    }

    [Fact]
    public void Analyze_LongEncounterAboveTheSpeedThreshold_IsFlaggedByTheArc()
    {
        // Arrange: a cross-track pass at 2 m/s (above the 1 m/s threshold), 10 m radial, at the middle of a 1 min window;
        // σ 10 km in position on each participant, so that θ ≈ n (R + 3 σ_v) / v_rel ≈ 25 rad
        var earth = CreateEarth();
        var covariance = BuildCovariance(positionVariance: 1.0e8, velocityVariance: 1.0e-2);
        var protectedSpacecraft = CreateSpacecraft(-3311, "P", earth,
            new Vector3(6_800_000.0, 0.0, 0.0), new Vector3(0.0, 7_656.2204182967143, 0.0), covariance);
        var secondary = CreateSpacecraft(-3312, "S", earth,
            new Vector3(6_800_010.0, 0.0, -60.0), new Vector3(0.0, 7_656.2204182967143, 2.0), covariance);
        var window = new Window(TimeSystem.Time.J2000Tdb, TimeSystem.Time.J2000Tdb.AddMinutes(1.0));

        // Act: the default threshold, the criterion off, and a threshold above the arc
        var flagged = ConjunctionAssessment.Analyze(protectedSpacecraft, secondary, window);
        var off = ConjunctionAssessment.Analyze(protectedSpacecraft, secondary, window,
            new ConjunctionAnalysisOptions { EncounterArcThresholdRadians = double.PositiveInfinity });
        var above = ConjunctionAssessment.Analyze(protectedSpacecraft, secondary, window,
            new ConjunctionAnalysisOptions { EncounterArcThresholdRadians = 1.0e6 });

        // Assert: raised by the arc alone, the probability unchanged
        Assert.True(flagged.RelativeSpeedMetersPerSecond > 1.0);
        Assert.False(flagged.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.TcaAtWindowEnd));
        Assert.True(flagged.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.LowRelativeVelocityEncounter));
        Assert.False(off.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.LowRelativeVelocityEncounter));
        Assert.False(above.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.LowRelativeVelocityEncounter));
        Assert.Equal(off.ProbabilityOfCollision, flagged.ProbabilityOfCollision);
        Assert.Equal(EncounterQualityFlags.None,
            off.EncounterState.QualityFlags ^ (flagged.EncounterState.QualityFlags & ~EncounterQualityFlags.LowRelativeVelocityEncounter));
    }

    [Fact]
    public void Analyze_ArcAroundTheThreshold_IsFlaggedAboveIt()
    {
        // Arrange: the encounter above, its arc computed from the states and the combined covariance the analysis used
        var earth = CreateEarth();
        var covariance = BuildCovariance(positionVariance: 1.0e8, velocityVariance: 1.0e-2);
        var protectedSpacecraft = CreateSpacecraft(-3313, "P", earth,
            new Vector3(6_800_000.0, 0.0, 0.0), new Vector3(0.0, 7_656.2204182967143, 0.0), covariance);
        var secondary = CreateSpacecraft(-3314, "S", earth,
            new Vector3(6_800_010.0, 0.0, -60.0), new Vector3(0.0, 7_656.2204182967143, 2.0), covariance);
        var window = new Window(TimeSystem.Time.J2000Tdb, TimeSystem.Time.J2000Tdb.AddMinutes(1.0));
        var off = ConjunctionAssessment.Analyze(protectedSpacecraft, secondary, window,
            new ConjunctionAnalysisOptions { EncounterArcThresholdRadians = double.PositiveInfinity });
        // θ does not depend on the frame of u and P: read in the RTN frame of the encounter state
        var relative = off.EncounterState.RelativeState;
        double arc = ConjunctionAssessment.EncounterArc(off.ProtectedState, relative.RelativeVelocityRtn,
            off.EncounterState.CombinedCovarianceRtn, off.CollisionRisk.CombinedHardBodyRadiusMeters);
        double inertial = ConjunctionAssessment.EncounterArc(off.ProtectedState, relative.RelativeVelocityInertial,
            off.ProtectedState.RotateCovarianceFromRtn(off.EncounterState.CombinedCovarianceRtn),
            off.CollisionRisk.CombinedHardBodyRadiusMeters);
        Assert.Equal(inertial, arc, arc * 1e-12);
        Assert.InRange(arc, 10.0, 100.0);

        // Act: the threshold just below the arc (the rotation to RTN and back moves it by a few ulps), then above it
        var at = ConjunctionAssessment.Analyze(protectedSpacecraft, secondary, window,
            new ConjunctionAnalysisOptions { EncounterArcThresholdRadians = arc * (1.0 - 1e-9) });
        var next = ConjunctionAssessment.Analyze(protectedSpacecraft, secondary, window,
            new ConjunctionAnalysisOptions { EncounterArcThresholdRadians = arc * (1.0 + 1e-9) });

        // Assert: raised at θ ≥ θmax, not below
        Assert.True(at.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.LowRelativeVelocityEncounter));
        Assert.False(next.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.LowRelativeVelocityEncounter));
        Assert.Equal(ConjunctionAnalysisOptions.DefaultEncounterArcThresholdRadians,
            ConjunctionAnalysisOptions.Default.EncounterArcThresholdRadians);
    }
}
