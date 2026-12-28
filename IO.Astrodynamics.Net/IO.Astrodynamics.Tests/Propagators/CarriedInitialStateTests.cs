// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.MonteCarlo;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using static IO.Astrodynamics.Tests.Propagators.RunIntegrityFixtures;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// <see cref="PropagationOptions.CarryInitialState"/>: a state given at another date than the start of the window, carried
/// with every force to the date its plan starts to act from, the past and the future in one solution. Each part is compared
/// to the bit with the runs it is made of, <see cref="Spacecraft.PropagateBackward"/> and <see cref="Spacecraft.Propagate"/>,
/// which have their own references. GMAT and Orekit: <c>CarriedInitialStateReferenceTests</c>.
/// </summary>
public class CarriedInitialStateTests
{
    private readonly ITestOutputHelper _output;

    public CarriedInitialStateTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    // The date of the state, T
    private static readonly TimeSystem.Time T = Epoch;
    private static readonly Vector3 DeltaV = new(0.05, 0.4, -0.1);

    private static StateVector Leo(TimeSystem.Time epoch, Matrix? covariance = null) =>
        new(new Vector3(6800000.0, 300000.0, -200000.0), new Vector3(-200.0, 5000.0, 6000.0),
            new CelestialBody(PlanetsAndMoons.Earth), epoch, Frames.Frame.ICRF, covariance);

    private static Matrix P0(double scale = 1.0) =>
        Matrix.Diagonal(400.0 * scale, 900.0 * scale, 100.0 * scale, 4e-4 * scale, 1e-4 * scale, 9e-4 * scale);

    private static Spacecraft Craft(IO.Astrodynamics.OrbitalParameters.OrbitalParameters orbit)
    {
        int id = NextId();
        var spacecraft = new Spacecraft(id, $"CI{-id}", 900.0, orbit, sectionalArea: 10.0, dragCoefficient: 2.2,
            cosparId: "2026-001A", solarRadiationCoefficient: 1.3, hardBodyRadius: 10.0);
        var tank = new FuelTank($"ft{-id}", 200.0, 100.0);
        spacecraft.AddFuelTank(tank);
        spacecraft.AddEngine(new Engine($"eng{-id}", 300.0, 1.0, tank));
        return spacecraft;
    }

    private static DeltaVManeuver Burn(TimeSystem.Time date) => new(date, DeltaV, DeltaVAxes.Rtn);

    private static PropagationOptions EveryForce(double tolerance = 1e-10) => new()
    {
        Integrator = new RK78IntegratorOptions { AbsoluteTolerance = tolerance, RelativeTolerance = tolerance },
        Geopotential = GeopotentialModelParameters.Egm2008(8),
        ThirdBodies = [new CelestialBody(PlanetsAndMoons.Moon), new CelestialBody(Stars.Sun)],
        AtmosphericDrag = true, SolarRadiationPressure = true
    };

    private static PropagationOptions Carried(double tolerance = 1e-10) => EveryForce(tolerance) with { CarryInitialState = true };

    private static double Distance(StateVector a, StateVector b) => (a.Position - b.Position).Magnitude();

    private static void AssertSameBits(StateVector expected, StateVector actual)
    {
        Assert.Equal(expected.Position, actual.Position);
        Assert.Equal(expected.Velocity, actual.Velocity);
    }

    private static void AssertSameBits(PropagationSolution expected, PropagationSolution actual, TimeSystem.Time from,
        TimeSystem.Time to)
    {
        for (var epoch = from; epoch < to; epoch = epoch.AddSeconds(617.3))
        {
            AssertSameBits(expected.GetStateVector(epoch), actual.GetStateVector(epoch));
        }
    }

    // --- The trajectory ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Without a plan, one propagation is the way back then the run forwards of the same state, to the bit, joined at the
    /// state itself, over the whole window.
    /// </summary>
    [Theory]
    [InlineData(TimeScale.TDB)]
    [InlineData(TimeScale.UTC)]
    [InlineData(TimeScale.TT)]
    public void WithoutAPlan_ItIsTheWayBackThenTheRunForwards_ToTheBit(TimeScale scale)
    {
        // Arrange
        var epoch = T.ConvertTo(scale).AddSeconds(0.1234567);
        var state = Leo(epoch, P0());
        var (start, end) = (epoch.AddHours(-5.0), epoch.AddHours(4.0));

        // Act
        var joined = Craft(state).Propagate(new Window(start, end), Carried());
        var back = Craft(state).PropagateBackward(start, EveryForce());
        var forwards = Craft(state).Propagate(new Window(epoch, end), EveryForce());

        // Assert
        AssertSameBits(back, joined, start, epoch);
        AssertSameBits(forwards, joined, epoch, end);
        foreach (var other in new[] { TimeScale.TDB, TimeScale.TT, TimeScale.UTC, TimeScale.TAI })
        {
            AssertSameBits(state, joined.GetStateVector(epoch.ConvertTo(other)));
        }

        Assert.Equal(start, joined.Window.StartDate);
        Assert.Equal(end, joined.Window.EndDate);
        Assert.Equal(2, joined.Segments.Count);
        // Φ is the identity and the covariance the one given at the date of the state, and those of both runs beside it
        Assert.Equal(Matrix.Identity(6), joined.GetStateTransitionMatrix(epoch));
        Assert.Equal(P0(), joined.GetCovariance(epoch));
        foreach (var (reference, read) in new[] { (back, epoch.AddHours(-3.7)), (back, start), (forwards, epoch.AddHours(2.9)), (forwards, end) })
        {
            Assert.Equal(reference.GetStateTransitionMatrix(read), joined.GetStateTransitionMatrix(read));
            Assert.Equal(reference.GetCovariance(read), joined.GetCovariance(read));
        }
    }

    /// <summary>
    /// A burn before the date of the state: the state is carried back to the burn without it, and the past and the run with
    /// the plan start from there, to the bit.
    /// </summary>
    [Fact]
    public void ABurnBeforeTheState_IsWhereThePastAndThePlanJoin()
    {
        // Arrange
        var (start, burn, end) = (T.AddHours(-6.0), T.AddHours(-2.0), T.AddHours(3.0));
        var spacecraft = Craft(Leo(T, P0()));
        spacecraft.SetManeuvers(Burn(burn));

        // Act
        var joined = spacecraft.Propagate(new Window(start, end), Carried());

        // Assert: the three runs by hand
        var atBurn = Craft(Leo(T, P0())).PropagateBackward(burn, EveryForce()).GetStateVector(burn);
        var before = new StateVector(atBurn.Position, atBurn.Velocity, atBurn.Observer, burn, atBurn.Frame);
        var past = Craft(before).PropagateBackward(start, EveryForce());
        var planned = Craft(before);
        planned.SetManeuvers(Burn(burn));
        var future = planned.Propagate(new Window(burn, end), EveryForce());
        AssertSameBits(past, joined, start, burn);
        AssertSameBits(future, joined, burn, end);

        // The burn is executed once, at its date, with the whole mass, and the reads step by its delta-V there
        var executed = Assert.Single(joined.Maneuvers);
        Assert.Equal(burn, executed.Epoch);
        Assert.Equal(1000.0, executed.MassBefore);
        Assert.Equal(DeltaV.Magnitude(), executed.DeltaV.Magnitude(), 12);
        var after = joined.GetStateVector(burn);
        Assert.Equal(before.Position, after.Position);
        Assert.InRange(((after.Velocity - before.Velocity) - executed.DeltaV).Magnitude(), 0.0, 1e-11);
        // The propagated state at T is no longer the one given
        Assert.InRange(Distance(joined.GetStateVector(T), Leo(T)), 100.0, 20000.0);
        // Φ still counts from the date of the state: the covariance at the burn is that of the way back
        Assert.InRange(Relative(atBurn.Covariance!.Value, joined.GetCovariance(burn)), 0.0, 1e-12);
    }

    /// <summary>A state before the window is carried forwards to its start, and one after its end back into it.</summary>
    [Fact]
    public void AStateOutsideTheWindow_IsCarriedToIt()
    {
        // Arrange
        var state = Leo(T, P0());

        // Act
        var later = new Window(T.AddHours(3.0), T.AddHours(7.0));
        var fromBefore = Craft(state).Propagate(later, Carried());
        var earlier = new Window(T.AddHours(-7.0), T.AddHours(-3.0));
        var fromAfter = Craft(state).Propagate(earlier, Carried());

        // Assert
        var forwards = Craft(state).Propagate(new Window(T, later.EndDate), EveryForce(1e-12));
        var back = Craft(state).PropagateBackward(earlier.StartDate, EveryForce(1e-12));
        foreach (var (reference, solution, window) in new[] { (forwards, fromBefore, later), (back, fromAfter, earlier) })
        {
            Assert.Equal(window.StartDate, solution.Window.StartDate);
            Assert.Equal(window.EndDate, solution.Window.EndDate);
            foreach (var epoch in window.Sample(TimeSpan.FromMinutes(20.0), includeEnd: true))
            {
                double distance = Distance(reference.GetStateVector(epoch), solution.GetStateVector(epoch));
                _output.WriteLine(FormattableString.Invariant($"{epoch}: {distance:E2} m"));
                Assert.InRange(distance, 0.0, 0.05);
                Assert.InRange(Relative(reference.GetCovariance(epoch), solution.GetCovariance(epoch)), 0.0, 1e-6);
            }
        }
    }

    // --- The pivot ---------------------------------------------------------------------------------------------------------

    // The bases of the segments of a solution: the past starts at the start of the window, the run with the plan at the pivot
    private static TimeSystem.Time Pivot(PropagationSolution solution) => solution.Segments[0].Backward == null
        ? solution.Segments[0].BaseEpoch
        : solution.Segments[0].Backward.BaseEpoch;

    /// <summary>
    /// The date the plan starts to act from: the date of a burn, the minimum epoch of a maneuver that waits for an event, the
    /// start of the window without one, and the date of the state when they are later; inside the window.
    /// </summary>
    [Theory]
    [InlineData("burn", -2.0, -2.0)]
    [InlineData("burn", 0.0, 0.0)]
    [InlineData("burn", 1.5, 0.0)]
    [InlineData("burn", -6.0, -6.0)]
    [InlineData("burn", 9.0, 0.0)]
    [InlineData("waiting", -3.0, -3.0)]
    [InlineData("waiting", -30.0, -6.0)]
    [InlineData("waiting", 2.0, 0.0)]
    [InlineData("anywhere", 0.0, -6.0)]
    [InlineData("attitude", -1.0, -1.0)]
    [InlineData("attitude", 1.0, 0.0)]
    public void ThePivot_IsWhereThePlanStartsToAct(string kind, double hours, double expected)
    {
        // Arrange
        var window = new Window(T.AddHours(-6.0), T.AddHours(4.0));
        var spacecraft = Craft(Leo(T));
        var date = T.AddHours(hours);
        spacecraft.SetManeuvers(kind switch
        {
            "burn" => Burn(date),
            "waiting" => new ApogeeHeightManeuver(7200000.0, minEpoch: date),
            "anywhere" => new ApogeeHeightManeuver(7200000.0),
            _ => new ProgradeAttitude(date, TimeSpan.FromMinutes(5.0))
        });

        // Act
        var solution = spacecraft.Propagate(window, Carried(1e-9));

        // Assert
        Assert.Equal(T.AddHours(expected), Pivot(solution));
        Assert.Equal(window.StartDate, solution.Window.StartDate);
        Assert.Equal(window.EndDate, solution.Window.EndDate);
        Assert.Equal(hours > 4.0 ? 0 : 1, solution.Maneuvers.Count);
        // The state given is that of the object without its plan: the trajectory passes through it when the plan acts later
        if (expected == 0.0 && kind != "waiting" && hours != 0.0)
        {
            AssertSameBits(Leo(T), solution.GetStateVector(T));
        }
    }

    /// <summary>
    /// A burn at the date of the state: the reads there give the state after it, the position the one given to the bit.
    /// </summary>
    [Fact]
    public void ABurnAtTheDateOfTheState_StartsFromTheStateGiven()
    {
        var spacecraft = Craft(Leo(T, P0()));
        spacecraft.SetManeuvers(Burn(T));

        var solution = spacecraft.Propagate(new Window(T.AddHours(-2.0), T.AddHours(2.0)), Carried());

        var executed = Assert.Single(solution.Maneuvers);
        Assert.Equal(T, executed.Epoch);
        Assert.Equal(Leo(T).Position, solution.GetStateVector(T).Position);
        Assert.Equal(Leo(T).Velocity + executed.DeltaV, solution.GetStateVector(T).Velocity);
        Assert.Equal(P0(), solution.GetCovariance(T));
        AssertSameBits(Craft(Leo(T)).PropagateBackward(T.AddHours(-2.0), EveryForce()).GetStateVector(T.AddSeconds(-1.0)),
            solution.GetStateVector(T.AddSeconds(-1.0)));
    }

    /// <summary>
    /// Several burns, before and after the date of the state: the run with the plan starts at the first one and executes them
    /// all, that of the end of the window included, the state being given before the window, inside it or after it.
    /// </summary>
    [Theory]
    [InlineData(-4.0)]
    [InlineData(1.0)]
    [InlineData(9.0)]
    public void SeveralBurns_AreExecutedOnce_WhereverTheStateIs(double stateHours)
    {
        // Arrange
        var window = new Window(T, T.AddHours(4.0));
        var state = Craft(Leo(T)).Propagate(new Window(T.AddHours(-4.0), T.AddHours(9.0)), Carried(1e-12)).GetStateVector(T.AddHours(stateHours));
        TimeSystem.Time[] dates = [T.AddHours(0.5), T.AddHours(2.0), window.EndDate];
        Spacecraft Planned(StateVector orbit)
        {
            var spacecraft = Craft(orbit);
            spacecraft.SetManeuvers(dates.Select(date => (Maneuver.Maneuver)Burn(date)).ToArray());
            return spacecraft;
        }

        // Act
        var solution = Planned(state).Propagate(window, Carried(1e-11));

        // Assert: the same plan from the state at the start of the window
        var expected = Planned(Craft(Leo(T)).Propagate(window, EveryForce(1e-12)).GetStateVector(T)).Propagate(window, EveryForce(1e-11));
        Assert.Equal(dates, solution.Maneuvers.Select(maneuver => maneuver.Epoch));
        Assert.Equal(expected.Maneuvers.Sum(maneuver => maneuver.FuelBurned), solution.Maneuvers.Sum(maneuver => maneuver.FuelBurned), 1e-9);
        foreach (var epoch in window.Sample(TimeSpan.FromMinutes(17.0), includeEnd: true))
        {
            double distance = Distance(expected.GetStateVector(epoch), solution.GetStateVector(epoch));
            _output.WriteLine(FormattableString.Invariant($"{epoch}: {distance:E2} m"));
            Assert.InRange(distance, 0.0, 0.02);
        }
    }

    /// <summary>
    /// A propagator follows the plan its spacecraft has when it runs, another than at its construction included, and runs
    /// again to the bit.
    /// </summary>
    [Fact]
    public void ThePlanOfTheRun_GivesThePivot()
    {
        // Arrange
        var window = new Window(T.AddHours(-5.0), T.AddHours(2.0));
        var spacecraft = Craft(Leo(T, P0()));
        var propagator = new CentralBodyPropagator(window, spacecraft, Carried());

        // Act
        var without = propagator.Propagate();
        spacecraft.SetManeuvers(Burn(T.AddHours(-3.0)));
        var with = propagator.Propagate();
        var again = propagator.Propagate();

        // Assert
        Assert.Equal(T, Pivot(without));
        Assert.Equal(T.AddHours(-3.0), Pivot(with));
        var fresh = Craft(Leo(T, P0()));
        fresh.SetManeuvers(Burn(T.AddHours(-3.0)));
        var expected = fresh.Propagate(window, Carried());
        AssertSameBits(expected, with, window.StartDate, window.EndDate);
        AssertSameBits(expected, again, window.StartDate, window.EndDate);
        Assert.Equal(expected.GetCovariance(window.StartDate), again.GetCovariance(window.StartDate));
        Assert.Equal(Craft(Leo(T, P0())).Propagate(window, Carried()).GetStateVector(T.AddHours(-4.0)).Position,
            without.GetStateVector(T.AddHours(-4.0)).Position);
    }

    /// <summary>The option changes nothing for a state at the start of the window, in any scale, nor for a TLE.</summary>
    [Fact]
    public void AStateAtTheStart_AndATle_ArePropagatedAsWithoutTheOption()
    {
        var tle = new Tle("ISS", "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
        foreach (var (orbit, start) in new (IO.Astrodynamics.OrbitalParameters.OrbitalParameters, TimeSystem.Time)[]
                 {
                     (Leo(T), T), (Leo(T), T.ToUtc()), (Leo(T.ToUtc()), T), (tle, tle.Epoch.AddHours(3.0))
                 })
        {
            var window = new Window(start, start.AddHours(2.0));
            AssertSameStates(Grid(Craft(orbit).Propagate(window, EveryForce())), Grid(Craft(orbit).Propagate(window, Carried())));
        }
    }

    /// <summary>
    /// Without the option, a state of another date is moved to the start by two-body motion, as before: the bits of a state
    /// at the start built that way.
    /// </summary>
    [Fact]
    public void WithoutTheOption_TheStateIsMovedByTwoBodyMotion()
    {
        var window = new Window(T.AddHours(-1.0), T.AddHours(1.0));
        Assert.False(PropagationOptions.Default.CarryInitialState);

        AssertSameStates(Grid(Craft(Leo(T).ToStateVector(window.StartDate)).Propagate(window, EveryForce())),
            Grid(Craft(Leo(T)).Propagate(window, EveryForce())));
    }

    /// <summary>
    /// Velocity-Verlet carries a state forwards to a window after it, as a run over both.
    /// </summary>
    [Fact]
    public void VelocityVerlet_CarriesAStateForwards()
    {
        var options = EveryForce() with { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) } };
        var window = new Window(T.AddHours(1.0), T.AddHours(2.0));

        var solution = Craft(Leo(T)).Propagate(window, options with { CarryInitialState = true });

        var expected = Craft(Leo(T)).Propagate(new Window(T, window.EndDate), options);
        // The same steps, their times counted from another start: the rounding
        foreach (var epoch in window.Sample(TimeSpan.FromMinutes(7.0), includeEnd: true))
        {
            Assert.InRange(Distance(expected.GetStateVector(epoch), solution.GetStateVector(epoch)), 0.0, 1e-6);
        }

        Assert.Equal(window.StartDate, solution.Window.StartDate);
    }

    // --- What reads the trajectory ----------------------------------------------------------------------------------------

    /// <summary>
    /// The ephemeris, the SPK, the OEM and the OPM of a spacecraft read the past and the future as one trajectory, across
    /// the burn where they join, and its attitude covers both.
    /// </summary>
    [Fact]
    public void TheReadersOfASpacecraft_ReadThePastAndTheFuture()
    {
        // Arrange
        var window = new Window(T.AddHours(-3.0), T.AddHours(2.0));
        var burn = T.AddHours(-1.0);
        var spacecraft = Craft(Leo(T, P0()));
        spacecraft.SetManeuvers(Burn(burn));
        var solution = spacecraft.Propagate(window, Carried());
        var earth = spacecraft.InitialOrbitalParameters.Observer;
        var epochs = window.Sample(TimeSpan.FromMinutes(7.3), includeEnd: true).Append(burn).ToArray();
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"carried{spacecraft.NaifId}"));

        try
        {
            // Act
            using var kernels = spacecraft.WriteKernels(directory, window, TimeSpan.FromSeconds(30.0));
            var oem = spacecraft.ToOem(window, TimeSpan.FromSeconds(30.0));

            // Assert
            foreach (var epoch in epochs)
            {
                var expected = solution.GetStateVector(epoch);
                AssertSameBits(expected, spacecraft.GetEphemeris(epoch, earth, Frames.Frame.ICRF));
                Assert.InRange(Distance(expected, SpiceApi.Instance.ReadEphemeris(epoch, 399, spacecraft.NaifId, Frames.Frame.ICRF, Aberration.None)), 0.0, 5e-3);
                Assert.InRange(Distance(expected, oem.GetStateVector(epoch)), 0.0, 5e-3);
                Assert.True(double.IsFinite(spacecraft.Frame.GetStateOrientationToIcrf(epoch).Rotation.W));
            }

            Assert.Equal(2, oem.Segments.Count);
            foreach (var epoch in new[] { T.AddHours(-2.0), T.AddHours(1.0) })
            {
                var message = spacecraft.ToOpm("TEST", epoch);
                Assert.InRange(Distance(solution.GetStateVector(epoch), message.ToStateVector()), 0.0, 1e-2);
                Assert.Equal(epoch < burn ? 0 : 1, message.Data.Maneuvers.Count);
                Assert.Equal(epoch < burn ? 1000.0 : solution.Maneuvers[0].MassAfter, message.Data.Mass!.Value, 1e-9);
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>A scenario, a batch and a Monte Carlo campaign take the option, to the bit the run of the spacecraft alone.</summary>
    [Fact]
    public void AScenario_ABatchAndACampaign_TakeTheOption()
    {
        // Arrange
        var window = new Window(T.AddHours(-2.0), T.AddHours(1.0));
        var alone = Grid(Craft(Leo(T, P0())).Propagate(window, Carried()));
        var inScenario = Craft(Leo(T, P0()));
        var scenario = new Scenario($"carried{inScenario.NaifId}", new IO.Astrodynamics.Mission.Mission($"carried{inScenario.NaifId}"), window);
        scenario.AddSpacecraft(inScenario);
        var twins = new[] { Craft(Leo(T, P0())), Craft(Leo(T, P0())) };

        // Act
        scenario.Simulate(Carried());
        var batch = BatchPropagator.Propagate(twins.Select(twin => new PropagationTask(twin, window, Carried())).ToArray());
        var campaign = MonteCarloPropagator.Propagate(new MonteCarloConfiguration
        {
            RunCount = 40, Seed = 3, TemplateSpacecraft = Craft(Leo(T, P0())), Window = window, StatisticsStep = TimeSpan.FromHours(1.0),
            Propagation = Carried(1e-9)
        });

        // Assert
        AssertSameStates(alone, Grid(inScenario.LastPropagation));
        foreach (var twin in twins)
        {
            AssertSameStates(alone, Grid(twin.LastPropagation));
        }

        // The dispersion is that of the covariance at the date of the state, and larger away from it
        var spreads = campaign.EpochStatistics.ToDictionary(s => s.Epoch, s => System.Math.Sqrt(s.SampleCovariance[0, 0] + s.SampleCovariance[1, 1] + s.SampleCovariance[2, 2]));
        Assert.InRange(spreads[T], 25.0, 50.0);
        Assert.True(spreads[window.StartDate] > 2.0 * spreads[T]);
    }

    // --- What is refused, and a run that stops -----------------------------------------------------------------------------

    /// <summary>
    /// What cannot go back in time is refused before anything changes, by every entry point, and taken when the state is only
    /// carried forwards.
    /// </summary>
    [Fact]
    public void WhatCannotGoBackInTime_IsRefused()
    {
        // Arrange
        var window = new Window(T.AddHours(-1.0), T.AddHours(1.0));
        var verlet = Carried() with { Integrator = new VVIntegratorOptions() };
        var noise = Carried() with
        {
            CovariancePropagation = new CovariancePropagationOptions
            {
                Mode = CovariancePropagationMode.Covariance, ProcessNoise = new RtnProcessNoise(1e-12, 1e-11, 1e-12)
            }
        };
        var tooSmall = Carried() with { Integrator = new RK78IntegratorOptions { FixedStep = TimeSpan.FromTicks(1) } };
        var spacecraft = Craft(Leo(T, P0()));
        var before = spacecraft.Propagate(window, Carried());

        foreach (var (options, check) in new (PropagationOptions, Action<Exception>)[]
                 {
                     (verlet, e => Assert.IsType<NotSupportedException>(e)),
                     (noise, e => Assert.Equal("options", Assert.IsType<ArgumentException>(e).ParamName)),
                     (tooSmall, e => Assert.Equal("options", Assert.IsType<ArgumentException>(e).ParamName))
                 })
        {
            // Act
            var scenario = new Scenario($"refused{spacecraft.NaifId}", new IO.Astrodynamics.Mission.Mission($"refused{spacecraft.NaifId}"), window);
            scenario.AddSpacecraft(spacecraft);
            var exceptions = new[]
            {
                Record.Exception(() => spacecraft.Propagate(window, options)),
                Record.Exception(() => new CentralBodyPropagator(window, spacecraft, options)),
                Record.Exception(() => scenario.Simulate(options))
            };

            // Assert
            Assert.All(exceptions, check);
            Assert.Same(before, spacecraft.LastPropagation);
        }

        var later = new Window(T.AddHours(1.0), T.AddHours(2.0));
        Assert.NotNull(Craft(Leo(T, P0())).Propagate(later, noise));
    }

    /// <summary>
    /// A run stopped or thrown while the state is carried, or in the past, changes nothing on the spacecraft; one stopped in
    /// the run with the plan leaves it as any stopped run.
    /// </summary>
    [Theory]
    [InlineData(-1.0, true)]
    [InlineData(-3.0, true)]
    [InlineData(1.0, false)]
    public void AStoppedRun_LeavesTheSpacecraft(double hours, bool unchanged)
    {
        // Arrange: the state at T carried back to the burn at T − 2 h, then the past to T − 4 h, then the plan to T + 2 h
        var window = new Window(T.AddHours(-4.0), T.AddHours(2.0));
        using var source = new CancellationTokenSource();
        var (spacecraft, engine) = NewSpacecraft(NewEarth());
        spacecraft.SetManeuvers(new DeltaVManeuver(T.AddHours(-2.0), DeltaV, DeltaVAxes.Rtn, engine));
        var clean = RunOptions("RK") with { CarryInitialState = true };
        var before = spacecraft.Propagate(window, clean);
        double fuel = Fuel(spacecraft);
        bool Reached(TimeSystem.Time epoch) => hours > 0.0 ? epoch >= T.AddHours(hours) : epoch <= T.AddHours(hours);
        // The run of a state carried back goes from T down: the first density read past the date in its direction
        var stop = new DatedAtmosphere(Reached, source.Cancel);
        var failure = new DatedAtmosphere(Reached, () => throw new ForcedFailure());

        // Act and assert
        Assert.Equal(source.Token, Assert.Throws<OperationCanceledException>(() =>
            spacecraft.Propagate(window, clean with { Atmosphere = stop }, source.Token)).CancellationToken);
        AssertLeft();
        Assert.Throws<ForcedFailure>(() => spacecraft.Propagate(window, clean with { Atmosphere = failure }));
        AssertLeft();
        AssertSameBits(before, spacecraft.Propagate(window, clean), window.StartDate, window.EndDate);
        return;

        void AssertLeft()
        {
            if (unchanged)
            {
                Assert.Same(before, spacecraft.LastPropagation);
                Assert.Equal(fuel, Fuel(spacecraft));
                Assert.Single(spacecraft.ExecutedManeuvers);
            }
            else
            {
                AssertLeftAsAStoppedRun(spacecraft);
            }
        }
    }

    // The U.S. Standard Atmosphere 1976, which acts once at the first density read at an epoch a rule names
    private sealed class DatedAtmosphere(Func<TimeSystem.Time, bool> at, Action act) : IAtmosphericModel
    {
        private readonly EarthStandardAtmosphere _standard = new();
        private int _acted;

        private void Read(IAtmosphericContext context)
        {
            if (context.Epoch is { } epoch && at(epoch) && Interlocked.Exchange(ref _acted, 1) == 0)
            {
                act();
            }
        }

        public IO.Astrodynamics.Atmosphere.Atmosphere GetAtmosphere(IAtmosphericContext context)
        {
            Read(context);
            return _standard.GetAtmosphere(context);
        }

        public double GetTemperature(IAtmosphericContext context) => _standard.GetTemperature(context);

        public double GetPressure(IAtmosphericContext context) => _standard.GetPressure(context);

        public double GetDensity(IAtmosphericContext context)
        {
            Read(context);
            return _standard.GetDensity(context);
        }
    }

    // --- The conjunction analysis ------------------------------------------------------------------------------------------

    // Another object that passes 150 m away at T, as a conjunction data message gives it: its state at the encounter
    private static StateVector Other(Matrix? covariance)
    {
        var state = Leo(T);
        var normal = state.Position.Cross(state.Velocity).Normalize();
        return new StateVector(state.Position + state.Position.Normalize() * 120.0 + normal * 90.0,
            state.Velocity.Magnitude() * (state.Velocity.Normalize() * 0.2 + normal * 0.97).Normalize(), state.Observer, T, state.Frame, covariance);
    }

    /// <summary>
    /// The covariance of a propagation that did not carry it is replayed along its steps, back in time included: the bits of
    /// the propagation that carried it, on each side of the date of the state and across a burn of the plan before it.
    /// </summary>
    [Theory]
    [InlineData(-5.0, 3.0, null)]
    [InlineData(-5.0, 3.0, -2.0)]
    [InlineData(-5.0, 3.0, 1.0)]
    [InlineData(2.0, 5.0, null)]
    [InlineData(2.0, 5.0, 3.0)]
    [InlineData(-6.0, -2.0, null)]
    [InlineData(-6.0, -2.0, -4.0)]
    public void TheReplayedCovariance_IsThePropagatedOne_ToTheBit(double from, double to, double? burn)
    {
        // Arrange
        var window = new Window(T.AddHours(from), T.AddHours(to));
        var consider = new CovariancePropagationOptions
        {
            Mode = CovariancePropagationMode.Covariance,
            ConsiderParameters = new ConsiderParameters(dragCoefficientSigma: 0.3)
        };
        Spacecraft Planned()
        {
            var spacecraft = Craft(Leo(T, P0()));
            if (burn is { } hours)
            {
                spacecraft.SetManeuvers(Burn(T.AddHours(hours)));
            }

            return spacecraft;
        }

        // Act
        var expected = Planned().Propagate(window, Carried() with { CovariancePropagation = consider });
        var participant = Planned();
        var bare = participant.Propagate(window, Carried() with { CovariancePropagation = CovariancePropagationOptions.None });
        var replayed = VariationalReplay.Replay(bare, participant, consider, window.EndDate);

        // Assert: the end of the window aside, which a run reads from its stored state (#980) and a replay, which has no window
        // end, by the extension of its last step, within an ulp
        foreach (var epoch in window.Sample(TimeSpan.FromSeconds(931.7)))
        {
            AssertSameBits(expected.GetStateVector(epoch), bare.GetStateVector(epoch));
            AssertSameBits(expected.GetStateVector(epoch), replayed.GetStateVector(epoch));
            Assert.Equal(expected.GetStateTransitionMatrix(epoch), replayed.GetStateTransitionMatrix(epoch));
            Assert.Equal(expected.GetCovariance(epoch), replayed.GetCovariance(epoch));
            Assert.Equal(expected.GetExtendedCovariance(epoch), replayed.GetExtendedCovariance(epoch));
        }
    }

    /// <summary>
    /// The risk at the date of the states, both objects known there only, is that of the states given: the bits of the
    /// closed evaluation, whether the propagations carried the covariance or the analysis replays it, and the same as from
    /// two runs forwards from the states carried back.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheRiskAtTheDateOfTheStates_IsThatOfTheStatesGiven(bool propagated)
    {
        // Arrange
        var window = new Window(T.AddHours(-6.0), T.AddHours(6.0));
        var options = Carried() with { CovariancePropagation = propagated ? null : CovariancePropagationOptions.None };
        var (one, two) = (Craft(Leo(T, P0())), Craft(Other(P0(4.0))));
        var expected = CollisionProbability.Foster2D(Leo(T, P0()), Other(P0(4.0)), 20.0)!.Value;

        // Act
        var analysis = ConjunctionAnalysisOptions.Default;
        var encounters = ConjunctionAssessment.AnalyzeAll(one, one.Propagate(window, options), two, two.Propagate(window, options), window, analysis);

        // Assert
        var encounter = encounters.MinBy(e => (e.Tca - T).Duration());
        Assert.InRange((encounter.Tca - T).TotalSeconds, -0.02, 0.02);
        Assert.Equal(CovarianceSource.Propagated, encounter.EncounterState.ProtectedCovariance.Source);
        Assert.Equal(expected, encounter.ProbabilityOfCollision!.Value, expected * 1e-3);
        // Its message holds the states and the covariances of that date
        var message = encounter.ToCdm();
        Assert.InRange(Distance(Leo(encounter.Tca), message.ToStateVector(CdmObjectRole.Object1)), 0.0, 0.02 * 8000.0);
        Assert.InRange(Relative(P0(), message.ToStateVector(CdmObjectRole.Object1).Covariance!.Value), 0.0, 1e-3);
        _output.WriteLine(FormattableString.Invariant($"Pc {encounter.ProbabilityOfCollision:E6}, given {expected:E6}, {encounters.Count} encounters"));
    }

    /// <summary>
    /// The non-linearity index counts from the date of the state in both directions: after it, that of a run forwards from
    /// it; before it, the one of twelve ways back.
    /// </summary>
    [Fact]
    public void TheNonlinearityIndex_CountsFromTheDateOfTheState()
    {
        // Arrange
        var options = Carried() with { CovariancePropagation = new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance } };
        var state = Leo(T, P0());
        var participant = Craft(state);
        var joined = participant.Propagate(new Window(T.AddHours(-5.0), T.AddHours(5.0)), options);
        var (before, after) = (T.AddHours(-4.0), T.AddHours(4.0));

        // Act
        var index = NonlinearityIndex.Create(joined, participant, after);
        double backwards = index.At(joined, before);
        double forwards = index.At(joined, after);

        // Assert
        var alone = Craft(state);
        var run = alone.Propagate(new Window(T, T.AddHours(5.0)), options with { CarryInitialState = false });
        Assert.Equal(NonlinearityIndex.Create(run, alone, after).At(run, after), forwards);
        Assert.Equal(WayBackIndex(state, before), backwards, 1e-6 * backwards);

        // A plan that burns has none, as before
        var planned = Craft(state);
        planned.SetManeuvers(Burn(T.AddHours(-2.0)));
        Assert.Null(NonlinearityIndex.Create(planned.Propagate(new Window(T.AddHours(-5.0), T.AddHours(5.0)), options), planned, after));
    }

    // The index from its definition: the central differences of Φ along the square root of P0, diagonal here, and the
    // largest singular value of their matrix over the norm of Φ
    private static double WayBackIndex(StateVector state, TimeSystem.Time epoch)
    {
        var options = EveryForce() with
        {
            CovariancePropagation = new CovariancePropagationOptions { Mode = CovariancePropagationMode.StateTransitionOnly }
        };
        Matrix Phi(double[] offset)
        {
            var moved = new StateVector(state.Position + new Vector3(offset[0], offset[1], offset[2]),
                state.Velocity + new Vector3(offset[3], offset[4], offset[5]), state.Observer, state.Epoch, state.Frame);
            return Craft(moved).PropagateBackward(epoch, options).GetStateTransitionMatrix(epoch);
        }

        var differences = MathNet.Numerics.LinearAlgebra.Matrix<double>.Build.Dense(36, 6);
        for (int k = 0; k < 6; k++)
        {
            var offset = new double[6];
            offset[k] = System.Math.Sqrt(P0()[k, k]);
            var plus = Phi(offset);
            offset[k] = -offset[k];
            var minus = Phi(offset);
            for (int i = 0; i < 36; i++)
            {
                differences[i, k] = 0.5 * (plus[i / 6, i % 6] - minus[i / 6, i % 6]);
            }
        }

        var nominal = Phi(new double[6]);
        double norm = System.Math.Sqrt(Enumerable.Range(0, 36).Sum(i => nominal[i / 6, i % 6] * nominal[i / 6, i % 6]));
        return differences.Svd().S.Maximum() / norm;
    }

    /// <summary>Without its propagation, the covariance is held in RTN from the date of the state, on both sides of it.</summary>
    [Fact]
    public void ACovarianceHeldInRtn_HasTheAgeFromTheDateOfTheState()
    {
        // Arrange
        var window = new Window(T.AddHours(-6.0), T.AddHours(6.0));
        var options = Carried() with { CovariancePropagation = CovariancePropagationOptions.None };
        var (one, two) = (Craft(Leo(T, P0())), Craft(Other(P0())));

        // Act
        var encounters = ConjunctionAssessment.AnalyzeAll(one, one.Propagate(window, options), two, two.Propagate(window, options), window,
            new ConjunctionAnalysisOptions { CovariancePropagation = CovariancePropagationOptions.None });

        // Assert
        Assert.True(encounters.Count > 4);
        Assert.Contains(encounters, e => e.Tca < T.AddHours(-1.0));
        foreach (var encounter in encounters)
        {
            Assert.Equal(CovarianceSource.InitialStateHeldInRtn, encounter.EncounterState.ProtectedCovariance.Source);
            Assert.Equal((encounter.Tca - T).Duration(), encounter.EncounterState.ProtectedCovariance.Age);
        }
    }

    /// <summary>
    /// The avoidance options of burns before the date of the states, in the past of the trajectory: each is the trajectory
    /// with that burn in its plan, whose encounter the analysis of a joined propagation gives.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAvoidanceBurnInThePast_IsTheTrajectoryWithItInItsPlan(bool propagated)
    {
        // Arrange
        var window = new Window(T.AddHours(-6.0), T.AddHours(1.0));
        var analysis = new ConjunctionAnalysisOptions
        {
            
            CovariancePropagation = propagated ? new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance } : CovariancePropagationOptions.None
        };
        var options = Carried() with { CovariancePropagation = propagated ? null : CovariancePropagationOptions.None };
        var (one, two) = (Craft(Leo(T, P0())), Craft(Other(P0(4.0))));
        var (trajectory, other) = (one.Propagate(window, options), two.Propagate(window, options));
        var near = new Window(T.AddMinutes(-10.0), T.AddMinutes(10.0));
        var encounter = ConjunctionAssessment.AnalyzeAll(one, trajectory, two, other, window, analysis).MinBy(e => (e.Tca - T).Duration());
        var lead = TimeSpan.FromHours(3.0);

        // Act
        var study = ConjunctionAssessment.EvaluateAvoidance(encounter, new AvoidanceSearchOptions
        {
            LeadTimes = [lead], DeltaVMagnitudesMetersPerSecond = [0.2]
        });

        // Assert
        Assert.Empty(study.Skipped);
        Assert.NotEmpty(study.Options);
        foreach (var option in study.Options.Take(2))
        {
            var planned = Craft(Leo(T, P0()));
            planned.SetManeuvers(new DeltaVManeuver(encounter.Tca - lead, option.DeltaVInertial, DeltaVAxes.Icrf));
            var expected = ConjunctionAssessment.Analyze(planned, planned.Propagate(window, options), two, other, near, analysis);
            _output.WriteLine(FormattableString.Invariant($"{option.MitigatedEncounter.MissDistanceMeters:F4} m, {option.MitigatedEncounter.ProbabilityOfCollision:E6}; plan {expected.MissDistanceMeters:F4} m, {expected.ProbabilityOfCollision:E6}"));
            Assert.Equal(expected.MissDistanceMeters, option.MitigatedEncounter.MissDistanceMeters, 0.05);
            if (propagated)
            {
                Assert.Equal(expected.ProbabilityOfCollision!.Value, option.MitigatedEncounter.ProbabilityOfCollision!.Value, expected.ProbabilityOfCollision.Value * 1e-2);
            }
        }
    }

    private static double Relative(Matrix expected, Matrix actual)
    {
        double worst = 0.0;
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                worst = System.Math.Max(worst, System.Math.Abs(actual[i, j] - expected[i, j]) /
                                               System.Math.Sqrt(expected[i, i] * expected[j, j]));
            }
        }

        return worst;
    }
}
