// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Collections.Generic;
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
/// An avoidance option is judged on the riskiest close approach left after its burn, and gives the encounter to mitigate as
/// the burn leaves it (#1093). Two LEOs on crossing orbits, 200 m apart at the TCA, which meet again at each half revolution
/// (<see cref="ConjunctionCovarianceCase"/>), both covariances propagated; the reference is the spacecraft propagated from the
/// burn with it, and every approach <see cref="ConjunctionAssessment.AnalyzeAll(Spacecraft, ILocalizable, Window, ConjunctionAnalysisOptions)"/>
/// finds.
/// </summary>
public class AvoidanceRemainingApproachesTests : IClassFixture<ConjunctionCovarianceCase>
{
    private readonly ConjunctionCovarianceCase _case;
    private readonly ITestOutputHelper _output;

    private static readonly CovariancePropagationOptions Covariance = new() { Mode = CovariancePropagationMode.Covariance };

    // Six revolutions before the TCA, and one after
    private static readonly Window Screening = new(ConjunctionCovarianceCase.Tca.AddHours(-10.0), ConjunctionCovarianceCase.Tca.AddHours(1.9));

    private static readonly AvoidanceSearchOptions Grid = new()
    {
        LeadTimes = new[] { TimeSpan.FromHours(1.0), TimeSpan.FromHours(3.0), TimeSpan.FromHours(6.0) },
        DeltaVMagnitudesMetersPerSecond = new[] { 0.1, 0.25 },
        MaxReturnedOptions = 100
    };

    public AvoidanceRemainingApproachesTests(ConjunctionCovarianceCase @case, ITestOutputHelper output)
    {
        _case = @case;
        _output = output;
    }

    // The pair propagated, its covariances times scale² (0: none), and its encounter at the TCA
    private EncounterCase Encounter(int naifId, double scale, Window? window = null)
    {
        var craft = new[] { _case.ProtectedStart, _case.SecondaryStart }.Select((start, i) =>
        {
            var state = new StateVector(start.Position, start.Velocity, start.Observer, start.Epoch, start.Frame,
                scale > 0.0 ? Scaled(start.Covariance!.Value, scale * scale) : null);
            var spacecraft = ConjunctionCovarianceCase.NewSpacecraft(naifId - i, state);
            _case.Propagate(spacecraft, scale > 0.0 ? Covariance : null);
            return spacecraft;
        }).ToArray();
        var encounter = ConjunctionAssessment.Analyze(craft[0], craft[1], window ?? Screening);
        // The miss of the pair is not normal to its relative velocity: its range rate is zero 15 ms before
        Assert.Equal(-0.015, (encounter.Tca - ConjunctionCovarianceCase.Tca).TotalSeconds, 3);
        return encounter;
    }

    private static Matrix Scaled(Matrix covariance, double factor)
    {
        var terms = new double[6, 6];
        for (int i = 0; i < 36; i++)
        {
            terms[i / 6, i % 6] = factor * covariance.Get(i / 6, i % 6);
        }

        return new Matrix(terms);
    }

    // Every approach left after the burn of an option: the protected spacecraft propagated from its state after the burn
    private IReadOnlyList<EncounterCase> ApproachesAfter(EncounterCase encounter, AvoidanceOption option, int naifId)
    {
        var atBurn = encounter.ProtectedSpacecraft.LastPropagation.GetStateVector(option.BurnEpoch);
        var covariance = encounter.ProtectedSpacecraft.LastPropagation.CovariancePropagation.IsActive
            ? encounter.ProtectedSpacecraft.LastPropagation.GetCovariance(option.BurnEpoch)
            : (Matrix?)null;
        var burnt = ConjunctionCovarianceCase.NewSpacecraft(naifId, new StateVector(atBurn.Position,
            atBurn.Velocity + option.DeltaVInertial, atBurn.Observer, option.BurnEpoch, atBurn.Frame, covariance));
        var window = new Window(option.BurnEpoch, encounter.ScreeningWindow.EndDate);
        burnt.Propagate(window, new Propagator.PropagationOptions
        {
            Integrator = new Propagator.Integrators.RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 },
            ThirdBodies = new CelestialItem[] { _case.Earth },
            CovariancePropagation = covariance.HasValue ? Covariance : CovariancePropagationOptions.None
        });
        return ConjunctionAssessment.AnalyzeAll(burnt, encounter.SecondaryObject, window);
    }

    [Theory]
    [InlineData(1.0, -9300)]
    [InlineData(0.05, -9310)]
    public void EvaluateAvoidance_JudgesEachOptionOnTheRiskiestApproachLeft(double scale, int naifId)
    {
        // Arrange
        var encounter = Encounter(naifId, scale);

        // Act
        var study = ConjunctionAssessment.EvaluateAvoidance(encounter, Grid);

        // Assert: each option against every approach left after its burn
        Assert.Equal(3 * 2 * 6, study.Options.Count);
        int understated = 0;
        double worst = 0.0;
        foreach (var option in study.Options)
        {
            var approaches = ApproachesAfter(encounter, option, naifId - 5);
            Assert.True(approaches.Count > 1);
            // The closest of those of one probability, 0 for the smaller sigmas
            var riskiest = approaches.OrderByDescending(a => a.ProbabilityOfCollision).ThenBy(a => a.MissDistanceMeters).First();
            var closest = approaches.MinBy(a => a.MissDistanceMeters)!;
            var mitigated = approaches.MinBy(a => (a.Tca - encounter.Tca).Duration())!;
            AssertSameEncounter(riskiest, option.PostManeuverEncounter);
            AssertSameEncounter(mitigated, option.MitigatedEncounter);
            Assert.False(option.MitigatedEncounter.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.TcaAtWindowEnd));

            // The ranking reads the riskiest one
            double expectedScore = (riskiest.ProbabilityOfCollision <= Grid.PcThreshold ? 0.0 : 1e9) + option.DeltaVInertial.Magnitude();
            Assert.Equal(expectedScore, option.RankingScore, 6);

            // What 13.2.0 announced, the probability of the closest approach
            if (closest.ProbabilityOfCollision < 0.5 * riskiest.ProbabilityOfCollision)
            {
                understated++;
                worst = System.Math.Max(worst, riskiest.ProbabilityOfCollision!.Value);
            }
        }

        _output.WriteLine($"sigmas × {scale}: {understated} of {study.Options.Count} options understated by the closest approach, up to Pc {worst:E2}");
        Assert.True(understated > 0, "The case does not hold the defect of #1093.");
    }

    [Fact]
    public void EvaluateAvoidance_NoCovariance_GivesTheClosestApproachLeft()
    {
        var encounter = Encounter(-9320, 0.0);

        var study = ConjunctionAssessment.EvaluateAvoidance(encounter, Grid with { DeltaVMagnitudesMetersPerSecond = new[] { 0.25 } });

        Assert.Equal(18, study.Options.Count);
        foreach (var option in study.Options)
        {
            var approaches = ApproachesAfter(encounter, option, -9325);
            Assert.Null(option.PostManeuverEncounter.ProbabilityOfCollision);
            Assert.Equal(approaches.Min(a => a.MissDistanceMeters), option.PostManeuverEncounter.MissDistanceMeters, 3);
            AssertSameEncounter(approaches.MinBy(a => (a.Tca - encounter.Tca).Duration())!, option.MitigatedEncounter);
        }
    }

    [Fact]
    public void EvaluateAvoidance_TheTcaCarriedPastTheEndOfTheWindow_IsStillTheEncounterToMitigate()
    {
        // Arrange: a window that ends 10 ms after the TCA, which a burn along the orbit moves by more
        var encounter = Encounter(-9330, 1.0, new Window(Screening.StartDate, ConjunctionCovarianceCase.Tca.AddSeconds(0.01)));

        // Act
        var study = ConjunctionAssessment.EvaluateAvoidance(encounter, Grid);

        // Assert: found inside, or analyzed at the end of the window and flagged; never another approach, half a revolution
        // before, and the option judged on it at least
        int carried = 0;
        foreach (var option in study.Options)
        {
            var mitigated = option.MitigatedEncounter;
            Assert.True((mitigated.Tca - encounter.Tca).Duration() < TimeSpan.FromSeconds(30.0), $"{mitigated}");
            Assert.True(option.PostManeuverEncounter.ProbabilityOfCollision >= mitigated.ProbabilityOfCollision);
            if (mitigated.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.TcaAtWindowEnd))
            {
                carried++;
                LabelAssert.Equal(encounter.ScreeningWindow.EndDate, mitigated.Tca);
                // The approach of the same burn in a longer window: the encounter plane at the end is nearly its own
                Assert.True(ApproachesAfterIn(encounter, option).Tca > encounter.ScreeningWindow.EndDate);
            }
        }

        _output.WriteLine($"{carried} of {study.Options.Count} options carry the TCA past the end of the window");
        Assert.InRange(carried, 1, study.Options.Count - 1);
    }

    // The encounter to mitigate after the burn of an option, in a window with a margin after the TCA
    private EncounterCase ApproachesAfterIn(EncounterCase encounter, AvoidanceOption option)
    {
        var wide = ConjunctionAssessment.Analyze(encounter.ProtectedSpacecraft, encounter.SecondaryObject, Screening);
        var same = ConjunctionAssessment.EvaluateAvoidance(wide, Grid with
        {
            LeadTimes = new[] { encounter.Tca - option.BurnEpoch },
            DeltaVMagnitudesMetersPerSecond = new[] { option.DeltaVInertial.Magnitude() }
        }).Options.MinBy(o => (o.DeltaVInertial - option.DeltaVInertial).Magnitude())!;
        return same.MitigatedEncounter;
    }

    [Fact]
    public void EvaluateAvoidance_ApproachWindow_CountsItsApproachesOnly()
    {
        // Arrange: five minutes on each side of the TCA, one approach
        var encounter = Encounter(-9340, 0.05);
        var approachWindow = new Window(encounter.Tca.AddMinutes(-5.0), encounter.Tca.AddMinutes(5.0));

        // Act
        var whole = ConjunctionAssessment.EvaluateAvoidance(encounter, Grid);
        var around = ConjunctionAssessment.EvaluateAvoidance(encounter, Grid with { ApproachWindow = approachWindow });
        var wider = ConjunctionAssessment.EvaluateAvoidance(encounter, Grid with
        {
            ApproachWindow = new Window(encounter.ScreeningWindow.StartDate.AddHours(-1.0), encounter.ScreeningWindow.EndDate.AddHours(1.0))
        });

        // Assert: the burns of the grid all tried, though before the approach window; the encounter to mitigate the only one
        Assert.Empty(around.Skipped);
        Assert.Equal(whole.Options.Count, around.Options.Count);
        foreach (var option in around.Options)
        {
            Assert.Same(option.MitigatedEncounter, option.PostManeuverEncounter);
            Assert.True(approachWindow.Contains(option.MitigatedEncounter.Tca));
            var same = whole.Options.Single(o => o.BurnEpoch == option.BurnEpoch && o.DeltaVInertial == option.DeltaVInertial);
            AssertSameEncounter(same.MitigatedEncounter, option.MitigatedEncounter);
        }

        // A window wider than that of the encounter is that of the encounter
        Assert.Equal(whole.Options.Select(o => o.PostManeuverEncounter.MissDistanceMeters),
            wider.Options.Select(o => o.PostManeuverEncounter.MissDistanceMeters));
    }

    [Fact]
    public void EvaluateAvoidance_TheTcaCarriedBeforeTheApproachWindow_IsStillTheEncounterToMitigate()
    {
        // Arrange: an approach window that starts 10 ms before the TCA
        var encounter = Encounter(-9350, 1.0);
        var start = encounter.Tca.AddSeconds(-0.01);

        // Act
        var study = ConjunctionAssessment.EvaluateAvoidance(encounter, Grid with { ApproachWindow = new Window(start, encounter.Tca.AddMinutes(75.0)) });

        // Assert
        var carried = study.Options.Where(o => o.MitigatedEncounter.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.TcaAtWindowEnd)).ToArray();
        Assert.InRange(carried.Length, 1, study.Options.Count - 1);
        Assert.All(carried, o => LabelAssert.Equal(start, o.MitigatedEncounter.Tca));
        Assert.All(study.Options, o => Assert.True((o.MitigatedEncounter.Tca - encounter.Tca).Duration() < TimeSpan.FromSeconds(30.0)));
    }

    [Fact]
    public void EvaluateAvoidance_PropagatedAfterTheAnalysisUpToBeforeTheApproachWindow_SkipsTheLeadTimes()
    {
        // Arrange: an analysis on two-body orbits, then the protected spacecraft propagated up to 30 min before the TCA, the
        // force model the options take
        var encounter = ConjunctionAssessment.Analyze(ConjunctionCovarianceCase.NewSpacecraft(-9370, _case.ProtectedStart),
            ConjunctionCovarianceCase.NewSpacecraft(-9371, _case.SecondaryStart), Screening);
        encounter.ProtectedSpacecraft.Propagate(new Window(_case.ProtectedStart.Epoch, encounter.Tca.AddMinutes(-30.0)),
            new Propagator.PropagationOptions { CovariancePropagation = CovariancePropagationOptions.None });

        // Act
        var study = ConjunctionAssessment.EvaluateAvoidance(encounter,
            Grid with { ApproachWindow = new Window(encounter.Tca.AddMinutes(-5.0), encounter.Tca.AddMinutes(5.0)) });

        // Assert
        Assert.Empty(study.Options);
        Assert.Equal(Grid.LeadTimes, study.Skipped.Select(s => s.LeadTime));
        Assert.All(study.Skipped, s => Assert.Equal(AvoidanceSkipReason.OutsideTrajectory, s.Reason));
    }

    [Fact]
    public void EvaluateAvoidance_ApproachWindowWithoutTheTcaOrLength_Throws()
    {
        var encounter = Encounter(-9360, 1.0);

        var exception = Assert.Throws<ArgumentException>(() => ConjunctionAssessment.EvaluateAvoidance(encounter,
            Grid with { ApproachWindow = new Window(encounter.Tca.AddMinutes(1.0), encounter.Tca.AddMinutes(5.0)) }));

        Assert.Equal("options", exception.ParamName);
        Assert.Equal("options", Assert.Throws<ArgumentException>(() => ConjunctionAssessment.EvaluateAvoidance(encounter,
            Grid with { ApproachWindow = new Window(encounter.Tca, encounter.Tca) })).ParamName);
        Assert.Null(AvoidanceSearchOptions.Default.ApproachWindow);
    }

    // The option and its reference are two propagations at 1e-12 from the burn, of other step sequences
    private static void AssertSameEncounter(EncounterCase expected, EncounterCase actual)
    {
        Assert.True((expected.Tca - actual.Tca).Duration() < TimeSpan.FromMilliseconds(1.0), $"{expected} against {actual}");
        Assert.True(System.Math.Abs(expected.MissDistanceMeters - actual.MissDistanceMeters) < 0.01, $"{expected} against {actual}");
        if (expected.ProbabilityOfCollision is not { } probability)
        {
            Assert.Null(actual.ProbabilityOfCollision);
            return;
        }

        // Relative, down to a probability without meaning
        Assert.True(System.Math.Abs(probability - actual.ProbabilityOfCollision!.Value) <= 1e-3 * probability + 1e-30, $"{expected} against {actual}");
    }
}
