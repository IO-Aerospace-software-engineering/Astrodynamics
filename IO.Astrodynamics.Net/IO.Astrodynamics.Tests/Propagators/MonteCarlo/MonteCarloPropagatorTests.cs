using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.MonteCarlo;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Propagators.MonteCarlo;

public class MonteCarloPropagatorTests
{
    public MonteCarloPropagatorTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static Spacecraft CreateTemplateSpacecraft()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        double r0 = 6800000.0; // ~430 km altitude
        double v0 = System.Math.Sqrt(earth.GM / r0);

        // Diagonal covariance: 100 m² position, 0.01 m²/s² velocity
        var covTerms = new double[6, 6];
        covTerms[0, 0] = 100.0;
        covTerms[1, 1] = 100.0;
        covTerms[2, 2] = 100.0;
        covTerms[3, 3] = 0.01;
        covTerms[4, 4] = 0.01;
        covTerms[5, 5] = 0.01;
        var cov = new Matrix(covTerms);

        var orbit = new StateVector(
            new Vector3(r0, 0, 0), new Vector3(0, v0, 0),
            earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF, cov);

        return new Spacecraft(-1000, "Template", 100.0, orbit, 10000.0, new Clock("clk", 256));
    }

    private static MonteCarloConfiguration CreateDefaultConfig(int runCount = 5, int seed = 42)
    {
        var template = CreateTemplateSpacecraft();
        return new MonteCarloConfiguration
        {
            StatisticsStep = TimeSpan.FromSeconds(60),
            RunCount = runCount,
            Seed = seed,
            TemplateSpacecraft = template,
            Window = new Window(TimeSystem.Time.J2000Tdb, TimeSystem.Time.J2000Tdb.AddHours(1)),
            Propagation = new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(60) }, OutputStep = TimeSpan.FromSeconds(60), ThirdBodies = [new CelestialBody(PlanetsAndMoons.Earth), Stars.SunBody, PlanetsAndMoons.MoonBody] },
        };
    }

    [Fact]
    public void SameSeedProducesSameResults()
    {
        var config1 = CreateDefaultConfig(runCount: 3, seed: 42);
        var config2 = CreateDefaultConfig(runCount: 3, seed: 42);

        var result1 = MonteCarloPropagator.Propagate(config1);
        var result2 = MonteCarloPropagator.Propagate(config2);

        Assert.Equal(result1.EpochStatistics.Count, result2.EpochStatistics.Count);
        for (int i = 0; i < result1.EpochStatistics.Count; i++)
        {
            Assert.Equal(result1.EpochStatistics[i].MeanPosition.X,
                result2.EpochStatistics[i].MeanPosition.X, 6);
            Assert.Equal(result1.EpochStatistics[i].MeanPosition.Y,
                result2.EpochStatistics[i].MeanPosition.Y, 6);
        }
    }

    [Fact]
    public void DifferentSeedsProduceDifferentResults()
    {
        var config1 = CreateDefaultConfig(runCount: 3, seed: 42);
        var config2 = CreateDefaultConfig(runCount: 3, seed: 99);

        var result1 = MonteCarloPropagator.Propagate(config1);
        var result2 = MonteCarloPropagator.Propagate(config2);

        // At least one epoch should have different mean positions
        bool anyDifferent = false;
        for (int i = 0; i < result1.EpochStatistics.Count && i < result2.EpochStatistics.Count; i++)
        {
            if (System.Math.Abs(result1.EpochStatistics[i].MeanPosition.X - result2.EpochStatistics[i].MeanPosition.X) > 0.001)
            {
                anyDifferent = true;
                break;
            }
        }

        Assert.True(anyDifferent);
    }

    [Fact]
    public void DispersionGrowsWithTime()
    {
        var config = CreateDefaultConfig(runCount: 5, seed: 42);
        var result = MonteCarloPropagator.Propagate(config);

        Assert.True(result.EpochStatistics.Count > 2);

        var firstStd = result.EpochStatistics[0].StandardDeviation.Position;
        var firstStdPos = firstStd.Magnitude();

        var lastIdx = result.EpochStatistics.Count - 1;
        var lastStd = result.EpochStatistics[lastIdx].StandardDeviation.Position;
        var lastStdPos = lastStd.Magnitude();

        Assert.True(lastStdPos > firstStdPos,
            $"Position dispersion should grow: first={firstStdPos:F2}, last={lastStdPos:F2}");
    }

    [Fact]
    public void TwoBodyCircularOrbitDispersion()
    {
        var config = CreateDefaultConfig(runCount: 5, seed: 42);
        var result = MonteCarloPropagator.Propagate(config);

        Assert.True(result.SuccessCount >= 2);
        Assert.True(result.EpochStatistics.Count > 0);

        // Initial position std dev should be on the order of sqrt(100)=10m
        var initialPosStd = result.EpochStatistics[0].StandardDeviation.Position.X;
        Assert.True(initialPosStd > 11.0 && initialPosStd < 12.0,
            $"Initial position X std dev should be ~10m, got {initialPosStd:F2}");
    }

    [Fact]
    public void SuccessAndFailureCountsCorrect()
    {
        var config = CreateDefaultConfig(runCount: 3, seed: 42);
        var result = MonteCarloPropagator.Propagate(config);

        Assert.Equal(3, result.TotalCount);
        Assert.Equal(3, result.SuccessCount);
        Assert.Equal(0, result.FailureCount);
        Assert.Equal(42, result.Seed);
    }

    [Fact]
    public void CancellationStopsMonteCarlo()
    {
        var cts = new CancellationTokenSource();
        cts.Cancel(); // pre-cancel

        var config = CreateDefaultConfig(runCount: 10, seed: 42);

        // The token is a parameter since 11.0.0 (decision 4 of lot L4 of #668), carried by the exception
        var exception = Assert.Throws<OperationCanceledException>(() => MonteCarloPropagator.Propagate(config, cts.Token));
        Assert.Equal(cts.Token, exception.CancellationToken);
    }

    [Fact]
    public void ProgressReporting()
    {
        var reports = new List<BatchProgress>();
        var progress = new SynchronousProgress(reports);

        var config = CreateDefaultConfig(runCount: 3, seed: 42) with
        {
            BatchOptions = new BatchOptions
            {
                MaxDegreeOfParallelism = 1 // sequential for deterministic progress
            }
        };

        // The progress is a parameter since 11.0.0 (decision 4 of lot L4 of #668), reported after each run
        var result = MonteCarloPropagator.Propagate(config, progress);

        Assert.Equal(3, result.SuccessCount);
        Assert.Equal([new BatchProgress(1, 3), new BatchProgress(2, 3), new BatchProgress(3, 3)], reports);
    }

    [Fact]
    public void InvalidConfig_RunCountLessThan2_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            MonteCarloPropagator.Propagate(CreateDefaultConfig(runCount: 1)));
    }

    [Fact]
    public void InvalidConfig_NullSpacecraft_Throws()
    {
        var config = new MonteCarloConfiguration
        {
            StatisticsStep = TimeSpan.FromSeconds(60),
            RunCount = 2,
            Seed = 42,
            TemplateSpacecraft = null,
            Window = new Window(TimeSystem.Time.J2000Tdb, TimeSystem.Time.J2000Tdb.AddHours(1)),
            Propagation = new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(60) }, OutputStep = TimeSpan.FromSeconds(60), ThirdBodies = Array.Empty<CelestialItem>() },
        };

        Assert.Throws<ArgumentNullException>(() => MonteCarloPropagator.Propagate(config));
    }

    [Fact]
    public void InvalidConfig_NoCovarianceOnState_Throws()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        double r0 = 6800000.0;
        double v0 = System.Math.Sqrt(earth.GM / r0);
        var orbit = new StateVector(
            new Vector3(r0, 0, 0), new Vector3(0, v0, 0),
            earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF); // no covariance

        var sc = new Spacecraft(-1000, "NoCov", 100.0, orbit, 10000.0, new Clock("clk", 256));

        var config = new MonteCarloConfiguration
        {
            StatisticsStep = TimeSpan.FromSeconds(60),
            RunCount = 2,
            Seed = 42,
            TemplateSpacecraft = sc,
            Window = new Window(TimeSystem.Time.J2000Tdb, TimeSystem.Time.J2000Tdb.AddHours(1)),
            Propagation = new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(60) }, OutputStep = TimeSpan.FromSeconds(60), ThirdBodies = [earth] },
        };

        Assert.Throws<ArgumentException>(() => MonteCarloPropagator.Propagate(config));
    }

    [Fact]
    public void WithGeopotential_SeparateInstancesWork()
    {
        var template = CreateTemplateSpacecraftWithGeopotential();

        var config = new MonteCarloConfiguration
        {
            StatisticsStep = TimeSpan.FromSeconds(60),
            RunCount = 3,
            Seed = 42,
            TemplateSpacecraft = template,
            Window = new Window(TimeSystem.Time.J2000Tdb, TimeSystem.Time.J2000Tdb.AddMinutes(10)),
            Propagation = new PropagationOptions
            {
                Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(60) }, OutputStep = TimeSpan.FromSeconds(60),
                ThirdBodies =
                [
                    new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, TimeSystem.Time.J2000Tdb,
                        new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10)),
                    Stars.SunBody,
                    PlanetsAndMoons.MoonBody
                ]
            },
        };

        var result = MonteCarloPropagator.Propagate(config);

        Assert.Equal(3, result.SuccessCount);
        Assert.Equal(0, result.FailureCount);
        Assert.True(result.EpochStatistics.Count > 0);
    }

    [Fact]
    public void TemeTemplate_RunsStartFromTheirRotatedSamples()
    {
        // Arrange: a template on an osculating TEME state with its covariance (#675: every run threw "must be defined in
        // inertial frame"); the samples are TEME states, each rotated once to ICRF by the propagation
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        double r0 = 6800000.0;
        double v0 = System.Math.Sqrt(earth.GM / r0);
        var covTerms = new double[6, 6];
        for (int i = 0; i < 3; i++)
        {
            covTerms[i, i] = 100.0;
            covTerms[i + 3, i + 3] = 0.01;
        }
        var cov = new Matrix(covTerms);

        var nominal = new StateVector(new Vector3(r0, 0, 0), new Vector3(0, 0.6 * v0, 0.8 * v0), earth, TimeSystem.Time.J2000Tdb,
            Frames.Frame.TEME, cov);
        var config = new MonteCarloConfiguration
        {
            StatisticsStep = TimeSpan.FromSeconds(60),
            RunCount = 3,
            Seed = 675,
            TemplateSpacecraft = new Spacecraft(-1675, "TemeTemplate", 100.0, nominal, 10000.0, new Clock("clk675", 256)),
            Window = new Window(TimeSystem.Time.J2000Tdb, TimeSystem.Time.J2000Tdb.AddMinutes(10)),
            Propagation = new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(60) }, OutputStep = TimeSpan.FromSeconds(60), ThirdBodies = [new CelestialBody(PlanetsAndMoons.Earth)] },
            BaseNaifId = -1680
        };
        var samples = StateSampler.Sample(nominal, 3, 675);

        // Act
        var runs = MonteCarloPropagator.PropagateRuns(config, nominal, samples, 0);
        var campaign = MonteCarloPropagator.Propagate(config);

        // Assert: each run starts from its TEME sample rotated by ToFrame(ICRF) (the quasi-inertial rotation of the managed
        // TEME), bit for bit, its solution in ICRF; the campaign runs
        for (int k = 0; k < samples.Length; k++)
        {
            Assert.True(runs.Results[k].Succeeded, runs.Results[k].Error?.ToString());
            var solution = runs.Results[k].Solution;
            var rotated = samples[k].ToFrame(Frames.Frame.ICRF).ToStateVector();
            Assert.Equal(Frames.Frame.ICRF, solution.Frame);
            Assert.Equal(Frames.Frame.ICRF, solution.RecordGridStates()[0].Frame);
            Assert.Equal(rotated.Position, solution.RecordGridStates()[0].Position);
            Assert.Equal(rotated.Velocity, solution.RecordGridStates()[0].Velocity);
        }

        Assert.Equal(3, campaign.SuccessCount);
        Assert.Equal(0, campaign.FailureCount);
    }

    private static Spacecraft CreateTemplateSpacecraftWithGeopotential()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, TimeSystem.Time.J2000Tdb,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10));
        double r0 = 6800000.0;
        double v0 = System.Math.Sqrt(earth.GM / r0);

        var covTerms = new double[6, 6];
        covTerms[0, 0] = 100.0;
        covTerms[1, 1] = 100.0;
        covTerms[2, 2] = 100.0;
        covTerms[3, 3] = 0.01;
        covTerms[4, 4] = 0.01;
        covTerms[5, 5] = 0.01;
        var cov = new Matrix(covTerms);

        var orbit = new StateVector(
            new Vector3(r0, 0, 0), new Vector3(0, v0, 0),
            earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF, cov);

        return new Spacecraft(-1000, "Template", 100.0, orbit, 10000.0, new Clock("clk", 256));
    }

    // A progress that records each report on the reporting thread, so that the reports can be asserted
    private sealed class SynchronousProgress(List<BatchProgress> reports) : IProgress<BatchProgress>
    {
        public void Report(BatchProgress value) => reports.Add(value);
    }
}
