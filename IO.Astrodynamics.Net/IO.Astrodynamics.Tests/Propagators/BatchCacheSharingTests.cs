// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.MonteCarlo;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// The tasks of one call of <see cref="BatchPropagator"/>, and so the runs of a Monte Carlo campaign, share the ephemeris
/// and orientation caches they build from the same instances over the same window (#956): their states, steps and reads
/// are bit for bit those of the tasks run alone, and tasks of other windows, frames or bodies build their own.
/// </summary>
public class BatchCacheSharingTests
{
    private static readonly TimeSystem.Time Start = new(2021, 3, 20, 12, 0, 0, TimeScale.TDB);
    private static readonly Window Window = new(Start, Start.AddHours(3.0));

    private readonly ITestOutputHelper _output;
    private readonly CelestialBody _earth;
    private readonly CelestialItem[] _bodies;

    public BatchCacheSharingTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
        _earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start, GeopotentialModelParameters.Egm2008(10).WithoutTides());
        _bodies = new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody };
    }

    private PropagationOptions Options(CelestialItem[] bodies) => new()
    {
        Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-9, RelativeTolerance = 1e-9 },
        ThirdBodies = bodies,
        CovariancePropagation = CovariancePropagationOptions.None
    };

    private StateVector Orbit(double semiMajorAxis, double inclination, Frames.Frame frame = null) =>
        new KeplerianElements(semiMajorAxis, 0.001, inclination, 0.3, 0.5, 0.7, _earth, Start, Frames.Frame.ICRF)
            .ToStateVector().ToFrame(frame ?? Frames.Frame.ICRF);

    private static Spacecraft NewSpacecraft(int naifId, StateVector orbit) =>
        new(naifId, "SHARE" + -naifId, 1000.0, orbit, 10000.0, new Clock("share" + -naifId, 65536));

    /// <summary>
    /// LEO and GEO tasks of one window and one set of bodies share one ephemeris cache and one orientation cache, at
    /// parallelism 1 and 4, and each gives the states, steps and reads of the same task run alone.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void IdenticalTasks_ShareTheirCaches_AndAreTheTasksRunAlone(int parallelism)
    {
        // Arrange
        var orbits = new[] { Orbit(6778137.0, 0.9), Orbit(6878137.0, 1.7), Orbit(7078137.0, 0.1), Orbit(42164137.0, 0.01) };
        int id = -9600 - 10 * parallelism;
        var tasks = orbits.Select((orbit, i) => new PropagationTask(NewSpacecraft(id - i, orbit), Window, Options(_bodies)))
            .ToArray();

        // Act
        var batch = BatchPropagator.Propagate(tasks, new BatchOptions { MaxDegreeOfParallelism = parallelism });

        // Assert
        Assert.True(batch.AllSucceeded);
        var solutions = batch.Results.Select(result => result.Solution).ToArray();
        foreach (var solution in solutions.Skip(1))
        {
            Assert.Same(OrientationCache(solutions[0]), OrientationCache(solution));
            Assert.Same(EphemerisCache(solutions[0]), EphemerisCache(solution));
        }

        Assert.True(OrientationCache(solutions[0]).IsBuilt);
        for (int i = 0; i < orbits.Length; i++)
        {
            var alone = NewSpacecraft(id - 5 - i, orbits[i]).Propagate(Window, Options(_bodies));
            Assert.NotSame(OrientationCache(solutions[i]), OrientationCache(alone));
            Assert.NotSame(EphemerisCache(solutions[i]), EphemerisCache(alone));
            AssertSameRun(alone, solutions[i]);
        }
    }

    /// <summary>
    /// Tasks of another window, of other bodies (other instances of the same bodies included) or of an initial state in
    /// another frame build their own ephemeris cache, and those of another window their own orientation cache; each gives
    /// the run of the task alone.
    /// </summary>
    [Fact]
    public void TasksOfOtherWindowsFramesOrBodies_DoNotShare()
    {
        // Arrange
        var orbit = Orbit(6778137.0, 0.9);
        var otherWindow = new Window(Start.AddSeconds(60.0), Start.AddHours(3.0));
        var otherBodies = new CelestialItem[] { PlanetsAndMoons.MoonBody };
        var twinBodies = new CelestialItem[] { new CelestialBody(PlanetsAndMoons.Moon), new CelestialBody(Stars.Sun) };
        var ecliptic = Orbit(6778137.0, 0.9, Frames.Frame.ECLIPJ2000);
        var specs = new (StateVector Orbit, Window Window, CelestialItem[] Bodies)[]
        {
            (orbit, Window, _bodies), (orbit, otherWindow, _bodies), (orbit, Window, otherBodies),
            (orbit, Window, twinBodies), (ecliptic, Window, _bodies)
        };
        var tasks = specs.Select((spec, i) =>
            new PropagationTask(NewSpacecraft(-9650 - i, spec.Orbit), spec.Window, Options(spec.Bodies))).ToArray();

        // Act
        var batch = BatchPropagator.Propagate(tasks, new BatchOptions { MaxDegreeOfParallelism = 4 });

        // Assert
        Assert.True(batch.AllSucceeded);
        var solutions = batch.Results.Select(result => result.Solution).ToArray();
        var ephemerisCaches = solutions.Select(EphemerisCache).ToArray();
        Assert.Equal(ephemerisCaches.Length, ephemerisCaches.Distinct(ReferenceEqualityComparer.Instance).Count());
        Assert.NotSame(OrientationCache(solutions[0]), OrientationCache(solutions[1]));
        Assert.Same(OrientationCache(solutions[0]), OrientationCache(solutions[2]));
        Assert.Same(OrientationCache(solutions[0]), OrientationCache(solutions[3]));
        Assert.Same(OrientationCache(solutions[0]), OrientationCache(solutions[4]));
        for (int i = 0; i < specs.Length; i++)
        {
            var alone = NewSpacecraft(-9660 - i, specs[i].Orbit).Propagate(specs[i].Window, Options(specs[i].Bodies));
            AssertSameRun(alone, solutions[i]);
        }
    }

    /// <summary>
    /// The runs of a Monte Carlo campaign share their caches and are, bit for bit, the runs of their spacecraft alone.
    /// </summary>
    [Fact]
    public void MonteCarloRuns_ShareTheirCaches_AndAreTheRunsAlone()
    {
        // Arrange
        var nominal = Orbit(6778137.0, 0.9);
        var template = NewSpacecraft(-9670, nominal);
        var config = new MonteCarloConfiguration
        {
            StatisticsStep = TimeSpan.FromSeconds(60.0),
            RunCount = 6, Seed = 3, TemplateSpacecraft = template, Window = Window, Propagation = Options(_bodies),
            BaseNaifId = -9680, BatchOptions = new BatchOptions { MaxDegreeOfParallelism = 4 }
        };
        var initialStates = Enumerable.Range(0, config.RunCount).Select(i => new StateVector(
            nominal.Position + new Vector3(10.0 * i, -7.0 * i, 3.0 * i), nominal.Velocity + new Vector3(0.01 * i, 0.0, 0.0),
            nominal.Observer, nominal.Epoch, nominal.Frame)).ToArray();

        // Act
        var batch = MonteCarloPropagator.PropagateRuns(config, nominal, initialStates, 0);

        // Assert
        Assert.True(batch.AllSucceeded);
        var solutions = batch.Results.Select(result => result.Solution).ToArray();
        foreach (var solution in solutions.Skip(1))
        {
            Assert.Same(OrientationCache(solutions[0]), OrientationCache(solution));
            Assert.Same(EphemerisCache(solutions[0]), EphemerisCache(solution));
        }

        foreach (var result in batch.Results)
        {
            AssertSameRun(result.Spacecraft.Propagate(config.Window, config.Propagation), result.Solution);
        }
    }

    /// <summary>
    /// Four threads that ask a scope for one cache at once get one instance, and four threads that read a shared
    /// orientation cache for the first time at once (its grid read and published once, the first published kept) read
    /// the orientations of a cache read on one thread, bit for bit; the ephemeris cache the scope gives reads the points of
    /// a cache built alone.
    /// </summary>
    [Fact]
    public void ConcurrentFirstReads_OfSharedCaches_AreThoseOfOneThread()
    {
        // Arrange
        var scope = new PropagationCacheScope();
        var tdbWindow = new Window(Start, Start.AddHours(6.0));
        var step = TimeSpan.FromSeconds(60.0);
        var entries = new List<(CelestialItem, Aberration)>
            { (PlanetsAndMoons.MoonBody, Aberration.None), (Stars.SunBody, Aberration.None) };
        var epochs = Enumerable.Range(0, 400).Select(i => Start.AddSeconds(i * 53.7)).ToArray();
        var reference = new PropagationFrameOrientationCache(tdbWindow, _earth.Frame, step);
        var expected = epochs.Select(epoch => reference.GetOrientation(epoch)).ToArray();
        var referencePoints = new PropagationEphemerisCache(tdbWindow, entries, _earth, Frames.Frame.ICRF, step);
        const int threads = 4;
        var barrier = new Barrier(threads);
        var orientationCaches = new PropagationFrameOrientationCache[threads];
        var ephemerisCaches = new PropagationEphemerisCache[threads];
        var reads = new StateOrientation[threads][];

        // Act
        Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, t =>
        {
            barrier.SignalAndWait();
            orientationCaches[t] = scope.OrientationCache(tdbWindow, _earth.Frame, step);
            ephemerisCaches[t] = scope.EphemerisCache(tdbWindow, entries, _earth, Frames.Frame.ICRF, step);
            barrier.SignalAndWait();
            reads[t] = epochs.Select(epoch => orientationCaches[t].GetOrientation(epoch)).ToArray();
        });

        // Assert
        Assert.All(orientationCaches, cache => Assert.Same(orientationCaches[0], cache));
        Assert.All(ephemerisCaches, cache => Assert.Same(ephemerisCaches[0], cache));
        for (int t = 0; t < threads; t++)
        {
            for (int i = 0; i < epochs.Length; i++)
            {
                AssertBits(expected[i].Rotation.W, reads[t][i].Rotation.W);
                AssertBits(expected[i].Rotation.VectorPart, reads[t][i].Rotation.VectorPart);
                AssertBits(expected[i].AngularVelocity, reads[t][i].AngularVelocity);
            }
        }

        foreach (var epoch in epochs)
        {
            foreach (var body in new[] { PlanetsAndMoons.MoonBody.NaifId, Stars.SunBody.NaifId })
            {
                var (position, velocity) = ephemerisCaches[0].GetState(body, Aberration.None, epoch);
                var (expectedPosition, expectedVelocity) = referencePoints.GetState(body, Aberration.None, epoch);
                AssertBits(expectedPosition, position);
                AssertBits(expectedVelocity, velocity);
            }
        }
    }

    private static PropagationFrameOrientationCache OrientationCache(PropagationSolution solution) =>
        solution.Dynamics.OrientationCache;

    private static PropagationEphemerisCache EphemerisCache(PropagationSolution solution) =>
        solution.Dynamics.Forces.Select(force => force.EphemerisCache).First(cache => cache != null);

    // The states every 60 s (PropagationSolution.Sample), every accepted step and the states read between them, bit for bit
    private void AssertSameRun(PropagationSolution expected, PropagationSolution actual)
    {
        var expectedGrid = expected.Sample(expected.Window, TimeSpan.FromSeconds(60.0));
        var actualGrid = actual.Sample(actual.Window, TimeSpan.FromSeconds(60.0));
        Assert.Equal(expectedGrid.Count, actualGrid.Count);
        for (int i = 0; i < expectedGrid.Count; i++)
        {
            Assert.True(expectedGrid[i].Epoch.EqualsExact(actualGrid[i].Epoch));
            AssertBits(expectedGrid[i].Position, actualGrid[i].Position);
            AssertBits(expectedGrid[i].Velocity, actualGrid[i].Velocity);
        }

        Assert.Equal(expected.Segments.Count, actual.Segments.Count);
        int steps = 0;
        for (int s = 0; s < expected.Segments.Count; s++)
        {
            Assert.Equal(expected.Segments[s].Steps.Count, actual.Segments[s].Steps.Count);
            for (int k = 0; k < expected.Segments[s].Steps.Count; k++)
            {
                var expectedStep = expected.Segments[s].Steps[k];
                var actualStep = actual.Segments[s].Steps[k];
                AssertBits(expectedStep.StepSizeSeconds, actualStep.StepSizeSeconds);
                AssertBits(expectedStep.EndPosition, actualStep.EndPosition);
                AssertBits(expectedStep.EndVelocity, actualStep.EndVelocity);
                AssertBits(expectedStep.EndAcceleration, actualStep.EndAcceleration);
                steps++;
            }
        }

        var window = expected.Window;
        for (double t = 17.3; t < window.Length.TotalSeconds; t += 611.0)
        {
            var epoch = window.StartDate.AddSeconds(t);
            var expectedState = expected.GetStateVector(epoch);
            var actualState = actual.GetStateVector(epoch);
            AssertBits(expectedState.Position, actualState.Position);
            AssertBits(expectedState.Velocity, actualState.Velocity);
        }

        _output.WriteLine($"{expectedGrid.Count} states of the grid, {steps} steps bit for bit");
    }

    private static void AssertBits(double expected, double actual) =>
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));

    private static void AssertBits(in Vector3 expected, in Vector3 actual)
    {
        AssertBits(expected.X, actual.X);
        AssertBits(expected.Y, actual.Y);
        AssertBits(expected.Z, actual.Z);
    }
}
