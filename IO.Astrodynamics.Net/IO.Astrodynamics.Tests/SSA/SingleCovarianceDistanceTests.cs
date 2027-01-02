// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The distance beyond which the greatest probability of a single covariance is not asked for
/// (<see cref="ConjunctionAnalysisOptions.SingleCovarianceMaximumDistanceMeters"/>), on the pair of <see cref="ConjunctionCovarianceCase"/>,
/// which passes at 200 m, and on its burns.
/// </summary>
public class SingleCovarianceDistanceTests : IClassFixture<ConjunctionCovarianceCase>
{
    private static readonly CovariancePropagationOptions Covariance = new() { Mode = CovariancePropagationMode.Covariance };

    private readonly ConjunctionCovarianceCase _case;
    private readonly ITestOutputHelper _output;

    public SingleCovarianceDistanceTests(ConjunctionCovarianceCase @case, ITestOutputHelper output)
    {
        _case = @case;
        _output = output;
    }

    // An object of the pair propagated, its uncertainty known or not
    private Spacecraft Propagated(int naifId, StateVector start, bool known)
    {
        var spacecraft = ConjunctionCovarianceCase.NewSpacecraft(naifId,
            known ? start : new StateVector(start.Position, start.Velocity, start.Observer, start.Epoch, start.Frame));
        _case.Propagate(spacecraft, known ? Covariance : null);
        return spacecraft;
    }

    private static ConjunctionAnalysisOptions Within(double distance) => new() { SingleCovarianceMaximumDistanceMeters = distance };

    private static EncounterCase Analyze(Spacecraft first, ILocalizable second, ConjunctionAnalysisOptions options = null) =>
        ConjunctionAssessment.Analyze(first, second, ConjunctionCovarianceCase.AnalysisWindow, options);

    private static bool IsBeyond(EncounterCase encounter) =>
        encounter.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.BeyondSingleCovarianceMaximumDistance);

    [Theory]
    [InlineData(true, -9400)]
    [InlineData(false, -9410)]
    public void BeyondTheDistance_ASingleCovarianceGivesNoProbability(bool firstIsKnown, int naifId)
    {
        var (first, second) = (Propagated(naifId, _case.ProtectedStart, firstIsKnown), Propagated(naifId - 1, _case.SecondaryStart, !firstIsKnown));

        var always = Analyze(first, second);
        double miss = always.MissDistanceMeters;
        var within = Analyze(first, second, Within(miss));
        var beyond = Analyze(first, second, Within(0.999 * miss));

        // The distance itself is still within, and the probability that of an analysis without a distance
        Assert.Equal(double.PositiveInfinity, ConjunctionAnalysisOptions.Default.SingleCovarianceMaximumDistanceMeters);
        Assert.NotNull(always.ProbabilityOfCollision);
        Assert.Equal(always.ProbabilityOfCollision, within.ProbabilityOfCollision);
        Assert.Equal(always.EncounterState.QualityFlags, within.EncounterState.QualityFlags);
        Assert.True(always.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.SingleCovarianceMaximumPcUsed));

        // Everything but the probability beyond
        Assert.Null(beyond.ProbabilityOfCollision);
        Assert.Null(beyond.CollisionRisk.MostProbableMeeting);
        Assert.True(IsBeyond(beyond));
        Assert.False(beyond.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.SingleCovarianceMaximumPcUsed));
        Assert.Equal(always.EncounterState.QualityFlags & ~EncounterQualityFlags.SingleCovarianceMaximumPcUsed,
            beyond.EncounterState.QualityFlags & ~EncounterQualityFlags.BeyondSingleCovarianceMaximumDistance);
        LabelAssert.Equal(always.Tca, beyond.Tca);
        Assert.Equal(miss, beyond.MissDistanceMeters);
        Assert.Equal(always.CollisionRisk.InTrackSigmaMeters, beyond.CollisionRisk.InTrackSigmaMeters);
    }

    [Fact]
    public void TheDistance_DoesNotCountWithTheTwoCovariances_NorWithNone()
    {
        var (first, second) = (Propagated(-9420, _case.ProtectedStart, true), Propagated(-9421, _case.SecondaryStart, true));
        var (bare1, bare2) = (Propagated(-9422, _case.ProtectedStart, false), Propagated(-9423, _case.SecondaryStart, false));

        var (always, limited) = (Analyze(first, second), Analyze(first, second, Within(1.0)));
        var none = Analyze(bare1, bare2, Within(1.0));

        Assert.NotNull(always.ProbabilityOfCollision);
        Assert.Equal(always.ProbabilityOfCollision, limited.ProbabilityOfCollision);
        Assert.Equal(always.EncounterState.QualityFlags, limited.EncounterState.QualityFlags);
        Assert.Null(none.ProbabilityOfCollision);
        Assert.False(IsBeyond(none));
        Assert.True(none.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.CovarianceUnavailable));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.NegativeInfinity)]
    public void ADistanceNotAboveZero_IsRefused(double distance) =>
        Assert.Equal(nameof(ConjunctionAnalysisOptions.SingleCovarianceMaximumDistanceMeters),
            Assert.Throws<ArgumentOutOfRangeException>(() => Within(distance)).ParamName);

    [Fact]
    public void TheScreening_RanksAnEncounterBeyondTheDistanceBelowEveryProbability()
    {
        // Arrange: the other object as it is, 200 m away, unknown, and the same one known, whose probability is lower
        var first = Propagated(-9430, _case.ProtectedStart, true);
        var (unknown, known) = (Propagated(-9431, _case.SecondaryStart, false), Propagated(-9432, _case.SecondaryStart, true));
        ScreeningOptions With(double distance) => new() { Analysis = ConjunctionAnalysisOptions.Default with { SingleCovarianceMaximumDistanceMeters = distance } };

        // Act
        var always = ConjunctionAssessment.Screen(first, [unknown, known], ConjunctionCovarianceCase.AnalysisWindow, With(double.PositiveInfinity));
        var limited = ConjunctionAssessment.Screen(first, [known, unknown], ConjunctionCovarianceCase.AnalysisWindow, With(100.0));

        // Assert
        Assert.Equal(new ILocalizable[] { unknown, known }, always.Select(encounter => encounter.SecondaryObject));
        Assert.Equal(new ILocalizable[] { known, unknown }, limited.Select(encounter => encounter.SecondaryObject));
        Assert.Equal([false, true], limited.Select(IsBeyond));
    }

    /// <summary>
    /// An encounter whose probability cannot be computed is not known to be safe: the screening gives it first, where it gives last the ones
    /// that have no uncertainty at all.
    /// </summary>
    [Fact]
    public void TheScreening_RanksAnEncounterWithoutAProbabilityFirst()
    {
        // Arrange: the same object known, without an uncertainty, and with one that no error can have, a correlation of 2
        var first = Propagated(-9435, _case.ProtectedStart, true);
        var known = Propagated(-9436, _case.SecondaryStart, true);
        var broken = new double[6, 6];
        for (int i = 0; i < 6; i++)
        {
            broken[i, i] = i < 3 ? 1.0e4 : 1.0e-2;
        }

        broken[0, 1] = broken[1, 0] = 2.0e4;
        StateVector Start(Matrix? covariance) => new(_case.SecondaryStart.Position, _case.SecondaryStart.Velocity, _case.SecondaryStart.Observer,
            _case.SecondaryStart.Epoch, _case.SecondaryStart.Frame, covariance);
        var impossible = TrackedObject.FromState(Start(new Matrix(broken)), "IMPOSSIBLE", 5.0, -9437);
        var bareFirst = Propagated(-9438, _case.ProtectedStart, false);
        var bare = TrackedObject.FromState(Start(null), "BARE", 5.0, -9439);

        // Act
        var ranked = ConjunctionAssessment.Screen(first, [known, impossible], ConjunctionCovarianceCase.AnalysisWindow);
        var kept = ConjunctionAssessment.Screen(first, [known, impossible], ConjunctionCovarianceCase.AnalysisWindow, new ScreeningOptions { MaxResults = 1 });
        var unknown = ConjunctionAssessment.Screen(bareFirst, [bare, known], ConjunctionCovarianceCase.AnalysisWindow);

        // Assert
        Assert.Equal(new ILocalizable[] { impossible, known }, ranked.Select(encounter => encounter.SecondaryObject));
        Assert.Null(ranked[0].ProbabilityOfCollision);
        Assert.Same(impossible, Assert.Single(kept).SecondaryObject);
        Assert.Equal(new ILocalizable[] { known, bare }, unknown.Select(encounter => encounter.SecondaryObject));
        Assert.True(unknown[1].EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.CovarianceUnavailable));
    }

    /// <summary>
    /// A burn that sends the two farther than the distance at every approach left is safe; one that does not is judged as without a distance.
    /// </summary>
    [Fact]
    public void ABurn_ThatSendsTheTwoBeyondTheDistance_IsSafe()
    {
        // Arrange: 2 km, which a part of the burns reaches
        const double distance = 2000.0;
        var (first, second) = (Propagated(-9440, _case.ProtectedStart, true), Propagated(-9441, _case.SecondaryStart, false));
        var grid = new AvoidanceSearchOptions
        {
            LeadTimes = [TimeSpan.FromMinutes(25.0), TimeSpan.FromHours(3.0)], DeltaVMagnitudesMetersPerSecond = [0.1, 0.5], MaxReturnedOptions = 100, PcThreshold = 1.0e-7,
            ApproachWindow = new Window(ConjunctionCovarianceCase.Tca.AddMinutes(-10.0), ConjunctionCovarianceCase.Tca.AddMinutes(60.0))
        };
        var window = new Window(ConjunctionCovarianceCase.Tca.AddHours(-4.0), ConjunctionCovarianceCase.Tca.AddHours(1.0));
        var always = ConjunctionAssessment.Analyze(first, second, window);
        var limited = ConjunctionAssessment.Analyze(first, second, window, Within(distance));

        // Act
        var all = ConjunctionAssessment.EvaluateAvoidance(always, grid).Options;
        var options = ConjunctionAssessment.EvaluateAvoidance(limited, grid).Options;

        // Assert
        Assert.Equal(24, options.Count);
        int safe = 0;
        foreach (var option in options)
        {
            var same = all.Single(o => o.BurnEpoch == option.BurnEpoch && o.DeltaVInertial == option.DeltaVInertial);
            Assert.Equal(same.MitigatedEncounter.MissDistanceMeters, option.MitigatedEncounter.MissDistanceMeters);
            Assert.Equal(option.MitigatedEncounter.MissDistanceMeters > distance, IsBeyond(option.MitigatedEncounter));
            if (IsBeyond(option.PostManeuverEncounter))
            {
                safe++;
                Assert.Null(option.PostManeuverEncounter.ProbabilityOfCollision);
                Assert.True(option.PostManeuverEncounter.MissDistanceMeters > distance);
                Assert.Equal(option.DeltaVInertial.Magnitude(), option.RankingScore, 9);
            }
            else
            {
                Assert.True(option.PostManeuverEncounter.MissDistanceMeters <= distance);
                double judged = option.PostManeuverEncounter.ProbabilityOfCollision <= grid.PcThreshold ? 0.0 : 1e9;
                Assert.Equal(judged + option.DeltaVInertial.Magnitude(), option.RankingScore, 6);
                if (same.PostManeuverEncounter.Tca == option.PostManeuverEncounter.Tca)
                {
                    Assert.Equal(same.PostManeuverEncounter.ProbabilityOfCollision, option.PostManeuverEncounter.ProbabilityOfCollision);
                }
            }
        }

        // Without a distance fewer are, for the unknown object may always be badly known enough
        int safeWithout = all.Count(option => option.RankingScore < 1e9);
        _output.WriteLine($"{safe} of {options.Count} burns send the two beyond {distance} m; {options.Count(o => o.RankingScore < 1e9)} are safe, {safeWithout} without a distance");
        Assert.InRange(safe, 1, options.Count - 1);
        Assert.All(all, option => Assert.NotNull(option.PostManeuverEncounter.ProbabilityOfCollision));
        Assert.True(options.Count(option => option.RankingScore < 1e9) > safeWithout);
    }
}
