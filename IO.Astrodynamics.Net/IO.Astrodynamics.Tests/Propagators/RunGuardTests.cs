// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.MonteCarlo;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using static IO.Astrodynamics.Tests.Propagators.RunIntegrityFixtures;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// One run at a time per spacecraft (#793, decisions 43 and 96 of #668, step 3 of #850, decided by S. Guillet,
/// 2026-11-30): every path that runs a spacecraft takes its run guard, and a second run on it, by any other path, or a
/// <see cref="Spacecraft.SetManeuvers"/> while a run holds it, throws <see cref="InvalidOperationException"/> before
/// anything changes. The guard is taken inside the lock of the propagator instance (O1 (b)), so the calls of one instance
/// still serialize (decision 28 of lot L4); <see cref="Scenario.Simulate"/> and <see cref="BatchPropagator"/> take the
/// guards of all their spacecraft at their start, all or none (O3 (a)).
/// </summary>
/// <remarks>
/// The held run is held at a known epoch by an atmospheric model (<see cref="RunIntegrityFixtures.HoldingAtmosphere"/>),
/// and released once the second call has returned: no test depends on the timing of the threads, but
/// <see cref="TwoConcurrentRuns_NeverChargeABurnTwice"/>, which repeats the probe of #793.
/// </remarks>
public class RunGuardTests
{
    private const string OneRunAtATime = "one run at a time";
    private const string PlanDuringARun = "cannot change during a run on it";

    private readonly ITestOutputHelper _output;

    public RunGuardTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    // A spacecraft with the apogee raise of #793's probe
    private static Spacecraft WithApogeeRaise(CelestialBody earth)
    {
        var (spacecraft, engine) = NewSpacecraft(earth);
        spacecraft.SetManeuvers(ApogeeRaise(earth, engine));
        return spacecraft;
    }

    // The run of a twin spacecraft alone, the reference of a held run
    private static (PropagationSolution Solution, double Fuel) RunAlone(CelestialBody earth, string kind, double hours = 3.0) =>
        RunAloneWithTwin(earth, kind, hours) is var (solution, fuel, _) ? (solution, fuel) : default;

    private static (PropagationSolution Solution, double Fuel, Spacecraft Twin) RunAloneWithTwin(CelestialBody earth,
        string kind, double hours = 3.0)
    {
        var twin = WithApogeeRaise(earth);
        var solution = twin.Propagate(Hours(hours), RunOptions(kind));
        return (solution, Fuel(twin), twin);
    }

    // Starts a run on another thread, held at 30 min until its atmosphere is released
    private static (Task<PropagationSolution> Run, HoldingAtmosphere Hold) StartHeld(string kind,
        Func<PropagationOptions, PropagationSolution> run)
    {
        var hold = new HoldingAtmosphere(Epoch.AddMinutes(30.0));
        var task = Task.Run(() => run(RunOptions(kind, hold)));
        hold.WaitHeld();
        return (task, hold);
    }

    private static PropagationSolution Finish(Task<PropagationSolution> run, HoldingAtmosphere hold)
    {
        hold.Release.Set();
        Assert.True(run.Wait(HookTimeout), "The held run never ended.");
        return run.Result;
    }

    private void AssertRefused(Exception exception, Spacecraft spacecraft)
    {
        var refused = Assert.IsType<InvalidOperationException>(exception);
        _output.WriteLine(refused.Message);
        Assert.Contains(OneRunAtATime, refused.Message);
        Assert.Contains(spacecraft.Name, refused.Message);
        Assert.Contains("decision 43 of #668", refused.Message);
    }

    #region A second run, by every path

    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void ASecondSpacecraftPropagate_IsRefused_AndTheHeldRunIsARunAlone(string kind)
    {
        var earth = NewEarth();
        var (expected, expectedFuel, twin) = RunAloneWithTwin(earth, kind);
        var spacecraft = WithApogeeRaise(earth);
        var (run, hold) = StartHeld(kind, options => spacecraft.Propagate(Hours(3.0), options));

        var exception = Record.Exception(() => spacecraft.Propagate(Hours(3.0), RunOptions(kind)));

        var solution = Finish(run, hold);
        AssertRefused(exception, spacecraft);
        AssertSameStates(Grid(expected), Grid(solution));
        AssertSameStates(twin.KernelArcs(Hours(3.0), Output).SelectMany(arc => arc).ToArray(),
            spacecraft.KernelArcs(Hours(3.0), Output).SelectMany(arc => arc).ToArray());
        Assert.Equal(expectedFuel, Fuel(spacecraft));
        Assert.Single(spacecraft.ExecutedManeuvers);
    }

    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void ARunOfAnotherPropagatorInstance_IsRefused_BothWays(string kind)
    {
        var earth = NewEarth();
        var (expected, expectedFuel) = RunAlone(earth, kind);

        // A propagator built directly held, Spacecraft.Propagate refused
        var first = WithApogeeRaise(earth);
        var (run, hold) = StartHeld(kind, options => new CentralBodyPropagator(Hours(3.0), first, options).Propagate());
        var exception = Record.Exception(() => first.Propagate(Hours(3.0), RunOptions(kind)));
        AssertSameStates(Grid(expected), Grid(Finish(run, hold)));
        AssertRefused(exception, first);
        Assert.Equal(expectedFuel, Fuel(first));

        // Spacecraft.Propagate held, a propagator built during the run refused at its Propagate (its constructor changes
        // nothing and takes no guard)
        var second = WithApogeeRaise(earth);
        (run, hold) = StartHeld(kind, options => second.Propagate(Hours(3.0), options));
        var propagator = new CentralBodyPropagator(Hours(3.0), second, RunOptions(kind));
        exception = Record.Exception(() => propagator.Propagate());
        AssertSameStates(Grid(expected), Grid(Finish(run, hold)));
        AssertRefused(exception, second);
        Assert.Equal(expectedFuel, Fuel(second));
    }

    /// <summary>
    /// Two concurrent calls on one propagator instance serialize, as decision 28 of lot L4 of #668 decided (O1 (b)): the
    /// second waits for the lock of the instance and takes the guard once the first has returned it, each run a run alone.
    /// </summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void TwoCallsOnOneInstance_Serialize(string kind)
    {
        var earth = NewEarth();
        var (expected, expectedFuel) = RunAlone(earth, kind);
        var spacecraft = WithApogeeRaise(earth);
        var hold = new HoldingAtmosphere(Epoch.AddMinutes(30.0));
        var propagator = new CentralBodyPropagator(Hours(3.0), spacecraft, RunOptions(kind, hold));
        var first = Task.Run(() => propagator.Propagate());
        hold.WaitHeld();

        var second = Task.Run(() => propagator.Propagate());
        Assert.False(second.Wait(TimeSpan.FromMilliseconds(300.0)), "The second call did not wait for the first.");

        hold.Release.Set();
        Assert.True(Task.WaitAll([first, second], HookTimeout));
        AssertSameStates(Grid(expected), Grid(first.Result));
        AssertSameStates(Grid(expected), Grid(second.Result));
        Assert.Equal(expectedFuel, Fuel(spacecraft));
    }

    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void ATlePropagatorAndANumericalRun_RefuseEachOther(string kind)
    {
        // A numerical run of a TLE spacecraft held, the TlePropagator refused
        var tle = new HoldingTle();
        int id = NextId();
        var spacecraft = new Spacecraft(id, $"RI{-id}", 100.0, tle, 10000.0, new Clock($"riclk{-id}", 65536));
        var window = new Window(tle.Epoch, tle.Epoch.AddHours(1.0));
        var sampler = new TlePropagator(window, spacecraft, Output);
        var hold = new HoldingAtmosphere(tle.Epoch.AddMinutes(30.0));
        var run = Task.Run(() => spacecraft.Propagate(window, RunOptions(kind, hold)));
        hold.WaitHeld();
        var exception = Record.Exception(() => sampler.Propagate());
        Finish(run, hold);
        AssertRefused(exception, spacecraft);
        Assert.True(spacecraft.IsPropagated);

        // The TlePropagator held in its sampling, the numerical run refused, the sampling then completed; it stores nothing
        // on the spacecraft (#955, C4), whose numerical solution its re-arm dropped
        tle.HoldAt(10);
        var sampling = Task.Run(() => sampler.Propagate());
        Assert.True(tle.Reached.Wait(HookTimeout));
        exception = Record.Exception(() => spacecraft.Propagate(window, RunOptions(kind)));
        tle.Release.Set();
        Assert.True(sampling.Wait(HookTimeout));
        AssertRefused(exception, spacecraft);
        Assert.Equal(60, Assert.Single(sampling.Result.Segments).Steps.Count);
        Assert.Null(spacecraft.LastPropagation);
        Assert.Empty(spacecraft.PropagatedStates);
    }

    /// <summary>
    /// One <see cref="TlePropagator"/> run twice at once: it has no instance lock, so the second call is refused by the run
    /// guard of the spacecraft, and the first gives the solution of a run alone, storing nothing on the spacecraft (#955, C4).
    /// </summary>
    [Fact]
    public void ATlePropagatorRunTwiceAtOnce_RefusesTheSecondCall()
    {
        var tle = new HoldingTle();
        int id = NextId();
        var spacecraft = new Spacecraft(id, $"RI{-id}", 100.0, tle, 10000.0, new Clock($"riclk{-id}", 65536));
        var window = new Window(tle.Epoch, tle.Epoch.AddHours(1.0));
        var sampler = new TlePropagator(window, spacecraft, Output);
        var alone = new TlePropagator(window, spacecraft, Output).Propagate();
        Assert.Empty(spacecraft.PropagatedStates);
        tle.HoldAt(10);
        var first = Task.Run(() => sampler.Propagate());
        Assert.True(tle.Reached.Wait(HookTimeout));

        var exception = Record.Exception(() => sampler.Propagate());

        tle.Release.Set();
        Assert.True(first.Wait(HookTimeout));
        AssertRefused(exception, spacecraft);
        AssertSameStates(Grid(alone), Grid(first.Result));
        Assert.Empty(spacecraft.PropagatedStates);
    }

    // A TLE whose SGP4 call of a given rank holds until released, once armed: the seam of a held TlePropagator run
    private sealed class HoldingTle() : Tle("ISS",
        "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
        "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703")
    {
        private int _rank;
        private int _calls;

        internal ManualResetEventSlim Reached { get; } = new(false);
        internal ManualResetEventSlim Release { get; } = new(false);

        internal void HoldAt(int rank)
        {
            _calls = 0;
            Volatile.Write(ref _rank, rank);
        }

        public override StateVector ToStateVector(TimeSystem.Time date)
        {
            var state = base.ToStateVector(date);
            if (Volatile.Read(ref _rank) > 0 && Interlocked.Increment(ref _calls) == _rank)
            {
                Reached.Set();
                Assert.True(Release.Wait(HookTimeout));
            }

            return state;
        }
    }

    [Fact]
    public void ARunNestedOnItsThread_FromAForceOfTheRun_IsRefused()
    {
        var earth = NewEarth();
        var (expected, expectedFuel) = RunAlone(earth, "RK");
        var spacecraft = WithApogeeRaise(earth);
        Exception nested = null;
        var hook = new HoldingAtmosphere(Epoch.AddMinutes(30.0))
        {
            OnHold = () => nested = Record.Exception(() => spacecraft.Propagate(Hours(3.0), RunOptions("RK")))
        };

        var solution = spacecraft.Propagate(Hours(3.0), RunOptions("RK", hook));

        AssertRefused(nested, spacecraft);
        AssertSameStates(Grid(expected), Grid(solution));
        Assert.Equal(expectedFuel, Fuel(spacecraft));
    }

    /// <summary>
    /// A refused run reads nothing else first: the guard comes before the checks of the run and its token, so a token
    /// already cancelled gives the guard's exception, not <see cref="OperationCanceledException"/>.
    /// </summary>
    [Fact]
    public void ARefusedRun_WithATokenAlreadyCancelled_ThrowsTheGuardsException()
    {
        var earth = NewEarth();
        var spacecraft = WithApogeeRaise(earth);
        var (run, hold) = StartHeld("VV", options => spacecraft.Propagate(Hours(3.0), options));
        using var source = new CancellationTokenSource();
        source.Cancel();

        var exception = Record.Exception(() => spacecraft.Propagate(Hours(3.0), RunOptions("VV"), source.Token));

        Finish(run, hold);
        AssertRefused(exception, spacecraft);
    }

    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void TheGuard_IsReleasedAfterACompletedAStoppedAndAThrownRun(string kind)
    {
        var earth = NewEarth();
        var (expected, expectedFuel) = RunAlone(earth, kind);
        var spacecraft = WithApogeeRaise(earth);

        // Completed
        spacecraft.Propagate(Hours(3.0), RunOptions(kind));

        // Stopped
        using var source = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() =>
            spacecraft.Propagate(Hours(3.0), RunOptions(kind, StoppingAtmosphere(source, Epoch.AddMinutes(30.0))), source.Token));

        // Thrown
        Assert.Throws<ForcedFailure>(() =>
            spacecraft.Propagate(Hours(3.0), RunOptions(kind, ThrowingAtmosphere(Epoch.AddMinutes(30.0)))));

        // A plan set and a run after each, a run alone
        spacecraft.SetManeuvers(spacecraft.Maneuvers.ToArray());
        var solution = spacecraft.Propagate(Hours(3.0), RunOptions(kind));
        AssertSameStates(Grid(expected), Grid(solution));
        Assert.Equal(expectedFuel, Fuel(spacecraft));
    }

    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void TwoConcurrentRuns_NeverChargeABurnTwice(string kind)
    {
        // The probe of #793 on main f7e789e: 12 of 12 trials left the tank at 822.53 kg against 907.36 kg, released
        // together by a barrier (1 of 12 without it, in #793)
        var earth = NewEarth();
        var (_, expectedFuel) = RunAlone(earth, kind);
        int refusals = 0;
        for (int trial = 0; trial < 12; trial++)
        {
            var spacecraft = WithApogeeRaise(earth);
            using var barrier = new Barrier(2);
            var runs = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
            {
                barrier.SignalAndWait();
                return Record.Exception(() => spacecraft.Propagate(Hours(3.0), RunOptions(kind)));
            })).ToArray();
            Assert.True(Task.WaitAll(runs, HookTimeout));
            foreach (var exception in runs.Select(run => run.Result).Where(exception => exception != null))
            {
                Assert.Contains(OneRunAtATime, Assert.IsType<InvalidOperationException>(exception).Message);
                refusals++;
            }

            Assert.Equal(expectedFuel, Fuel(spacecraft));
            Assert.Single(spacecraft.ExecutedManeuvers);
        }

        _output.WriteLine($"MEASURE {kind}: {refusals} second runs refused in 12 trials, no tank charged twice");
    }

    #endregion

    #region The plan during a run (decision 96)

    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void SetManeuvers_DuringARun_FromAnotherThread_IsRefused_ThePlanUnchanged(string kind)
    {
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth);
        var plan = ApogeeRaise(earth, engine);
        spacecraft.SetManeuvers(plan);
        var (run, hold) = StartHeld(kind, options => spacecraft.Propagate(Hours(3.0), options));

        var exception = Record.Exception(() => spacecraft.SetManeuvers());

        Finish(run, hold);
        var refused = Assert.IsType<InvalidOperationException>(exception);
        _output.WriteLine(refused.Message);
        Assert.Contains(PlanDuringARun, refused.Message);
        Assert.Contains("decision 96 of #668", refused.Message);
        Assert.Same(plan, Assert.Single(spacecraft.Maneuvers));
        Assert.Same(plan, Assert.Single(spacecraft.ExecutedManeuvers));

        // Once the run has returned, the plan can be set
        spacecraft.SetManeuvers();
        Assert.Empty(spacecraft.Maneuvers);
    }

    /// <summary>
    /// The case of decision 96 of #668: the plan [m1, m2] set again from code the run calls, after m1 fired, left
    /// <see cref="Spacecraft.ExecutedManeuvers"/> reading m1, m1 in the second review of L5a; it now throws, and the run
    /// executes its plan, m1 then m2.
    /// </summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void SetManeuvers_FromAForceOfTheRun_IsRefused_AndTheRunExecutesItsPlan(string kind)
    {
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth);
        var m1 = ApogeeRaise(earth, engine);
        var m2 = new ApogeeHeightManeuver(10000000.0, engine, Epoch.AddHours(2.0), TimeSpan.Zero, earth);
        spacecraft.SetManeuvers(m1, m2);
        Exception exception = null;
        var hook = new HoldingAtmosphere(Epoch.AddHours(2.5))
        {
            OnHold = () => exception = Record.Exception(() => spacecraft.SetManeuvers(m1, m2))
        };

        var solution = spacecraft.Propagate(Hours(4.0), RunOptions(kind, hook));

        Assert.Contains(PlanDuringARun, Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.Equal(new Maneuver.Maneuver[] { m1, m2 }, spacecraft.ExecutedManeuvers);
        Assert.Equal(new Maneuver.Maneuver[] { m1, m2 }, solution.Maneuvers.Select(record => record.Definition));
    }

    #endregion

    #region Scenario and batch: every guard at the start, all or none (O3)

    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void AScenarioWithABusySpacecraft_IsRefusedBeforeAnythingRuns(string kind)
    {
        var earth = NewEarth();
        var busy = WithApogeeRaise(earth);
        var other = WithApogeeRaise(earth);
        var star = IO.Astrodynamics.Tests.Body.StarTests.NewStar(850301, Epoch);
        var scenario = new Scenario("Guard", new IO.Astrodynamics.Mission.Mission("Guard"), Hours(3.0));
        scenario.AddStar(star);
        scenario.AddSpacecraft(other);
        scenario.AddSpacecraft(busy);
        var (run, hold) = StartHeld(kind, options => busy.Propagate(Hours(3.0), options));

        var exception = Record.Exception(() => scenario.Simulate(RunOptions(kind)));

        Finish(run, hold);
        AssertRefused(exception, busy);
        Assert.False(scenario.IsSimulated);
        Assert.False(star.IsPropagated);
        Assert.False(other.IsPropagated);
        Assert.Empty(other.PropagatedStates);

        // The guards it took are released: the other spacecraft runs, and the scenario once the busy one has returned
        other.Propagate(Hours(3.0), RunOptions(kind));
        scenario.Simulate(RunOptions(kind));
        Assert.True(scenario.IsSimulated);
    }

    [Fact]
    public void AScenario_HoldsTheGuardsOfAllItsSpacecraft_FromItsStart()
    {
        var earth = NewEarth();
        var first = WithApogeeRaise(earth);
        var second = WithApogeeRaise(earth);
        var scenario = new Scenario("Guard", new IO.Astrodynamics.Mission.Mission("Guard"), Hours(3.0));
        scenario.AddSpacecraft(first);
        scenario.AddSpacecraft(second);
        Exception setPlan = null, propagate = null;
        var hook = new HoldingAtmosphere(Epoch.AddMinutes(30.0))
        {
            // In the first spacecraft's run, the second not yet propagated
            OnHold = () =>
            {
                setPlan = Record.Exception(() => second.SetManeuvers());
                propagate = Record.Exception(() => second.Propagate(Hours(3.0), RunOptions("VV")));
            }
        };

        scenario.Simulate(RunOptions("VV", hook));

        Assert.Contains(PlanDuringARun, Assert.IsType<InvalidOperationException>(setPlan).Message);
        AssertRefused(propagate, second);
        Assert.True(scenario.IsSimulated);
        Assert.Single(second.Maneuvers);
        Assert.Single(second.ExecutedManeuvers);
        second.SetManeuvers();
    }

    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void ABatchWithABusySpacecraft_IsRefusedBeforeAnyTaskRuns(string kind)
    {
        var earth = NewEarth();
        var busy = WithApogeeRaise(earth);
        var other = WithApogeeRaise(earth);
        var (run, hold) = StartHeld(kind, options => busy.Propagate(Hours(3.0), options));
        var reports = new List<BatchProgress>();

        var exception = Record.Exception(() => BatchPropagator.Propagate(
            [new PropagationTask(other, Hours(3.0), RunOptions(kind)), new PropagationTask(busy, Hours(3.0), RunOptions(kind))],
            new SynchronousProgress(reports)));

        Finish(run, hold);
        AssertRefused(exception, busy);
        Assert.Empty(reports);
        Assert.False(other.IsPropagated);

        // The guards it took are released
        var result = BatchPropagator.Propagate([new PropagationTask(other, Hours(3.0), RunOptions(kind)),
            new PropagationTask(busy, Hours(3.0), RunOptions(kind))]);
        Assert.All(result.Results, task => Assert.Null(task.Error));
    }

    /// <summary>
    /// A task of no spacecraft fails on its own, the other tasks running, as before the guards of the batch (the review of
    /// step 3 of #850: taking the guards dereferenced it and failed the whole batch).
    /// </summary>
    [Fact]
    public void ABatchTaskOfNoSpacecraft_FailsOnItsOwn()
    {
        var earth = NewEarth();
        var spacecraft = WithApogeeRaise(earth);

        var result = BatchPropagator.Propagate(
            [new PropagationTask(null, Hours(1.0), RunOptions("VV")), new PropagationTask(spacecraft, Hours(1.0), RunOptions("VV"))]);

        Assert.NotNull(result.Results[0].Error);
        Assert.Null(result.Results[1].Error);
        Assert.True(spacecraft.IsPropagated);
        spacecraft.SetManeuvers();
    }

    [Fact]
    public void ABatch_HoldsTheGuardsOfAllItsSpacecraft_ItsTasksRunning()
    {
        var earth = NewEarth();
        var first = WithApogeeRaise(earth);
        var second = WithApogeeRaise(earth);
        Exception setPlan = null, propagate = null;
        var hook = new HoldingAtmosphere(Epoch.AddMinutes(30.0))
        {
            OnHold = () =>
            {
                setPlan = Record.Exception(() => second.SetManeuvers());
                propagate = Record.Exception(() => second.Propagate(Hours(3.0), RunOptions("VV")));
            }
        };

        // One task at a time: the second spacecraft's task has not started when the first one's run holds
        var result = BatchPropagator.Propagate(
            [new PropagationTask(first, Hours(3.0), RunOptions("VV", hook)), new PropagationTask(second, Hours(3.0), RunOptions("VV"))],
            new BatchOptions { MaxDegreeOfParallelism = 1 });

        Assert.Contains(PlanDuringARun, Assert.IsType<InvalidOperationException>(setPlan).Message);
        AssertRefused(propagate, second);
        Assert.All(result.Results, task => Assert.Null(task.Error));
        Assert.True(second.IsPropagated);
    }

    [Fact]
    public void AMonteCarloCampaign_RunsWhileItsTemplateIsInARun()
    {
        // The runs of a campaign propagate spacecraft built from the template, never the template
        var earth = NewEarth();
        var (template, _) = NewSpacecraft(earth, covariance: Matrix.Diagonal(100.0, 100.0, 100.0, 1e-2, 1e-2, 1e-2));
        var config = new MonteCarloConfiguration
        {
            StatisticsStep = TimeSpan.FromSeconds(60.0),
            RunCount = 2, Seed = 42, TemplateSpacecraft = template, Window = Hours(1.0),
            Propagation = RunOptions("RK"), BaseNaifId = NextId() - 100000,
            BatchOptions = new BatchOptions { MaxDegreeOfParallelism = 1 }
        };
        var (run, hold) = StartHeld("RK", options => template.Propagate(Hours(3.0), options));

        var held = Record.Exception(() => MonteCarloPropagator.Propagate(config));

        Finish(run, hold);
        Assert.Null(held);
        var result = MonteCarloPropagator.Propagate(config with { BaseNaifId = NextId() - 100000 });
        Assert.Equal(2, result.SuccessCount);
    }

    private sealed class SynchronousProgress(List<BatchProgress> reports) : IProgress<BatchProgress>
    {
        public void Report(BatchProgress value)
        {
            lock (reports)
            {
                reports.Add(value);
            }
        }
    }

    #endregion
}
