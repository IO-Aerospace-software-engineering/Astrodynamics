// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The probability of an encounter with another radius (<see cref="CollisionProbability.WithRadius"/>): that of the analysis with this radius,
/// bit for bit, whatever the covariances come from.
/// </summary>
public class EncounterRadiusTests : IClassFixture<ConjunctionCovarianceCase>
{
    // The protected object has none of its own, so the combined radius is that of the other
    private const double Radius = 20.0;
    private const double Other = 3.0;

    private static readonly CovariancePropagationOptions Covariance = new() { Mode = CovariancePropagationMode.Covariance };

    private readonly ConjunctionCovarianceCase _case;

    public EncounterRadiusTests(ConjunctionCovarianceCase @case) => _case = @case;

    private Spacecraft Propagated(int naifId, StateVector start, bool known = true)
    {
        var spacecraft = ConjunctionCovarianceCase.NewSpacecraft(naifId,
            known ? start : new StateVector(start.Position, start.Velocity, start.Observer, start.Epoch, start.Frame));
        _case.Propagate(spacecraft, known ? Covariance : null);
        return spacecraft;
    }

    private static void AssertAsAnAnalysis(EncounterCase encounter, EncounterCase other)
    {
        Assert.Equal(Radius, encounter.CollisionRisk.CombinedHardBodyRadiusMeters);
        Assert.Equal(Other, other.CollisionRisk.CombinedHardBodyRadiusMeters);
        Assert.True(other.ProbabilityOfCollision < encounter.ProbabilityOfCollision);
        Assert.Equal(encounter.ProbabilityOfCollision, CollisionProbability.WithRadius(encounter, Radius));
        Assert.Equal(other.ProbabilityOfCollision, CollisionProbability.WithRadius(encounter, Other));
        Assert.Equal(encounter.ProbabilityOfCollision, CollisionProbability.WithRadius(other, Radius));
    }

    [Theory]
    [InlineData(true, true, true, -9500)]
    [InlineData(false, true, true, -9510)] // both held in RTN: not on the states of the encounter
    [InlineData(true, true, false, -9520)]
    [InlineData(true, false, true, -9530)]
    public void AnotherRadius_IsTheAnalysisWithIt(bool propagated, bool firstIsKnown, bool secondIsKnown, int naifId)
    {
        var (first, second) = (Propagated(naifId, _case.ProtectedStart, firstIsKnown), Propagated(naifId - 1, _case.SecondaryStart, secondIsKnown));
        EncounterCase With(double radius) => ConjunctionAssessment.Analyze(first, second, ConjunctionCovarianceCase.AnalysisWindow,
            new ConjunctionAnalysisOptions
            {
                SecondaryHardBodyRadiusMeters = radius,
                CovariancePropagation = propagated ? ConjunctionAnalysisOptions.Default.CovariancePropagation : CovariancePropagationOptions.None
            });

        var encounter = With(Radius);

        AssertAsAnAnalysis(encounter, With(Other));
        if (!propagated)
        {
            // What the two states alone do not hold
            Assert.Null(encounter.ProtectedState.Covariance);
        }
    }

    [Fact]
    public void ABurn_StillEndsTheApproach()
    {
        // Arrange: burns one minute before the encounter, less than the approach that is read without them
        var (first, second) = (Propagated(-9540, _case.ProtectedStart), Propagated(-9541, _case.SecondaryStart));
        var window = ConjunctionCovarianceCase.AnalysisWindow;
        var grid = new AvoidanceSearchOptions { LeadTimes = [TimeSpan.FromMinutes(1.0)], DeltaVMagnitudesMetersPerSecond = [0.1], MaxReturnedOptions = 6 };
        AvoidanceOption[] With(double radius) => ConjunctionAssessment.EvaluateAvoidance(ConjunctionAssessment.Analyze(first, second, window,
            new ConjunctionAnalysisOptions { SecondaryHardBodyRadiusMeters = radius }), grid).Options.ToArray();

        // Act
        var (options, others) = (With(Radius), With(Other));

        // Assert
        Assert.Equal(6, options.Length);
        foreach (var option in options)
        {
            AssertAsAnAnalysis(option.MitigatedEncounter, others.Single(o => o.DeltaVInertial == option.DeltaVInertial).MitigatedEncounter);
        }
    }

    [Fact]
    public void AnEncounterOfNasa_FromItsMessage_IsThatOfTheMessageWithThisRadius()
    {
        foreach (var row in NasaEncounter.Read("encounters.csv").Take(5))
        {
            var cdm = Cdm.Parse(row.Message());
            double radius = row["HBR_m"];

            var encounter = cdm.ToEncounter(radius);

            Assert.Equal(encounter.ProbabilityOfCollision, CollisionProbability.WithRadius(encounter, radius));
            Assert.Equal(cdm.ToEncounter(0.3 * radius).ProbabilityOfCollision, CollisionProbability.WithRadius(encounter, 0.3 * radius));
        }
    }

    [Fact]
    public void WhereTheAnalysisGivesNone_ThereIsNone_AndTheArgumentsAreChecked()
    {
        var (first, second) = (Propagated(-9550, _case.ProtectedStart), Propagated(-9551, _case.SecondaryStart, false));
        var bare = Propagated(-9552, _case.ProtectedStart, false);
        var beyond = ConjunctionAssessment.Analyze(first, second, ConjunctionCovarianceCase.AnalysisWindow,
            new ConjunctionAnalysisOptions { SingleCovarianceMaximumDistanceMeters = 100.0 });
        var none = ConjunctionAssessment.Analyze(bare, second, ConjunctionCovarianceCase.AnalysisWindow);

        Assert.Null(CollisionProbability.WithRadius(beyond, Radius));
        Assert.Null(CollisionProbability.WithRadius(none, Radius));
        Assert.Equal("encounter", Assert.Throws<ArgumentNullException>(() => CollisionProbability.WithRadius(null, Radius)).ParamName);
        foreach (double radius in new[] { 0.0, -1.0, double.NaN, double.PositiveInfinity })
        {
            Assert.Equal("combinedHardBodyRadiusMeters",
                Assert.Throws<ArgumentOutOfRangeException>(() => CollisionProbability.WithRadius(beyond, radius)).ParamName);
        }
    }
}
