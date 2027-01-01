// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Matrix = IO.Astrodynamics.Math.Matrix;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The conjunction analysis and the avoidance of objects propagated in inertial frames that differ (#1132): an encounter
/// designed in ICRF, its closest approach known by construction, each object carried 40 min back by CSPICE's
/// <c>prop2b_c</c>, then propagated from ICRF or from ECLIPJ2000.
/// </summary>
public class ConjunctionFrameTests
{
    private const double Miss = 150.0;
    // Under half a revolution, 48 min: the orbits cross there again
    private const double LeadMinutes = 40.0;
    private const double ProtectedRadius = 3.5;
    private const double SecondaryRadius = 1.5;

    private static readonly TimeSystem.Time Tca = new(2026, 3, 1, 12, 0, 0, scale: TimeScale.TDB);
    private static readonly double[] Sigmas = [60.0, 300.0, 40.0, 0.3, 0.06, 0.05];

    private readonly CelestialBody _earth;

    public ConjunctionFrameTests()
    {
        TestKernels.EnsureSolarSystem();
        _earth = new CelestialBody(PlanetsAndMoons.Earth);
    }

    // At the closest approach the separation is radial and the velocities are across it, so the range rate is zero;
    // away from the x axis, which ICRF and ECLIPJ2000 share
    private StateVector ProtectedAtTca => WithCovariance(new StateVector(new Vector3(0.0, 7.0e6, 0.0), new Vector3(-7.5e3, 0.0, 0.0), _earth, Tca, Frames.Frame.ICRF));

    private StateVector SecondaryAtTca => WithCovariance(new StateVector(new Vector3(0.0, 7.0e6 + Miss, 0.0), new Vector3(-1.0e3, 0.0, 7.4e3), _earth, Tca, Frames.Frame.ICRF));

    private static StateVector WithCovariance(StateVector state) => new(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame,
        state.RotateCovarianceFromRtn(Matrix.Diagonal(Sigmas.Select(s => s * s).ToArray())));

    private static Frames.Frame FrameOf(string name) => name == "ICRF" ? Frames.Frame.ICRF : Frames.Frame.ECLIPJ2000;

    private static StateVector Before(StateVector atTca, string frame) =>
        WithCovariance(SpiceApi.Instance.Propagate2Bodies(atTca, TimeSpan.FromMinutes(-LeadMinutes))).ToFrame(FrameOf(frame));

    private sealed record Pair(Spacecraft Protected, PropagationSolution ProtectedRun, Spacecraft Secondary, PropagationSolution SecondaryRun, Window Window)
    {
        internal EncounterCase Analyze(ConjunctionAnalysisOptions options) =>
            Assert.Single(ConjunctionAssessment.AnalyzeAll(Protected, ProtectedRun, Secondary, SecondaryRun, Window, options));
    }

    private Pair Propagate(string protectedFrame, string secondaryFrame)
    {
        var window = new Window(Tca.AddMinutes(-LeadMinutes), Tca.AddMinutes(5.0));
        var protectedSpacecraft = new Spacecraft(-1001, "PROTECTED", 500.0, Before(ProtectedAtTca, protectedFrame), hardBodyRadius: ProtectedRadius);
        var secondary = new Spacecraft(-1002, "SECONDARY", 500.0, Before(SecondaryAtTca, secondaryFrame), hardBodyRadius: SecondaryRadius);
        return new Pair(protectedSpacecraft, protectedSpacecraft.Propagate(window), secondary, secondary.Propagate(window), window);
    }

    [Theory]
    [InlineData("ICRF", "ICRF")]
    [InlineData("ECLIPJ2000", "ECLIPJ2000")]
    [InlineData("ECLIPJ2000", "ICRF")]
    [InlineData("ICRF", "ECLIPJ2000")]
    public void AnalyzeAll_OfTwoPropagations_IsTheDesignedEncounterInAnyFrames(string protectedFrame, string secondaryFrame)
    {
        // Arrange: the covariances held in RTN, so that those at the encounter are the given ones
        var pair = Propagate(protectedFrame, secondaryFrame);
        var options = new ConjunctionAnalysisOptions { CovariancePropagation = CovariancePropagationOptions.None };
        var expected = CollisionProbability.Foster2D(ProtectedAtTca, SecondaryAtTca, ProtectedRadius + SecondaryRadius);

        // Act
        var encounter = pair.Analyze(options);
        var best = ConjunctionAssessment.Analyze(pair.Protected, pair.ProtectedRun, pair.Secondary, pair.SecondaryRun, pair.Window, options);

        // Assert
        Assert.True((encounter.Tca - Tca).Duration() < TimeSpan.FromMicroseconds(10.0), $"{encounter.Tca}");
        Assert.Equal(Miss, encounter.MissDistanceMeters, 1e-2);
        Assert.Equal((SecondaryAtTca.Velocity - ProtectedAtTca.Velocity).Magnitude(), encounter.RelativeSpeedMetersPerSecond, 1e-4);
        Assert.Equal(1.0, encounter.ProbabilityOfCollision!.Value / expected!.Value, 1e-5);
        Assert.Equal(encounter.MissDistanceMeters, best.MissDistanceMeters);
        Assert.Equal(encounter.ProbabilityOfCollision, best.ProbabilityOfCollision);
    }

    [Theory]
    [InlineData("ECLIPJ2000", "ICRF")]
    [InlineData("ICRF", "ECLIPJ2000")]
    public void AnalyzeAll_WithPropagatedCovariances_IsThatOfTwoPropagationsInIcrf(string protectedFrame, string secondaryFrame)
    {
        // Act
        var reference = Propagate("ICRF", "ICRF").Analyze(ConjunctionAnalysisOptions.Default);
        var encounter = Propagate(protectedFrame, secondaryFrame).Analyze(ConjunctionAnalysisOptions.Default);

        // Assert
        Assert.Equal(CovarianceSource.Propagated, encounter.EncounterState.ProtectedCovariance.Source);
        Assert.Equal(CovarianceSource.Propagated, encounter.EncounterState.SecondaryCovariance.Source);
        Assert.Equal(reference.MissDistanceMeters, encounter.MissDistanceMeters, 1e-2);
        Assert.Equal(1.0, encounter.ProbabilityOfCollision!.Value / reference.ProbabilityOfCollision!.Value, 1e-5);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EvaluateAvoidance_OfASpacecraftPropagatedInAnotherFrame_IsThatOfIcrf(bool propagatedCovariance)
    {
        // Arrange
        var analysis = new ConjunctionAnalysisOptions
        {
            CovariancePropagation = propagatedCovariance ? new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance } : CovariancePropagationOptions.None
        };
        var avoidance = new AvoidanceSearchOptions
        {
            LeadTimes = [TimeSpan.FromMinutes(30.0)], DeltaVMagnitudesMetersPerSecond = [0.1], MaxReturnedOptions = 100
        };

        // Act
        AvoidanceOption[] Options(string frame) => ConjunctionAssessment.EvaluateAvoidance(Propagate(frame, frame).Analyze(analysis), avoidance)
            .Options.OrderBy(option => option.PostManeuverEncounter.MissDistanceMeters).ToArray();
        var expected = Options("ICRF");
        var actual = Options("ECLIPJ2000");

        // Assert: the same options, whatever the frame of the propagation, the ΔV on the axes of that frame
        Assert.NotEmpty(expected);
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].PostManeuverEncounter.MissDistanceMeters, actual[i].PostManeuverEncounter.MissDistanceMeters, 1e-2);
            Assert.Equal(expected[i].PostManeuverEncounter.ProbabilityOfCollision!.Value, actual[i].PostManeuverEncounter.ProbabilityOfCollision!.Value,
                1e-4 * expected[i].PostManeuverEncounter.ProbabilityOfCollision!.Value);
        }
    }
}
