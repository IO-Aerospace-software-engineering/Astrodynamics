// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Events;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.MonteCarlo;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Maneuvers;

/// <summary>
/// The exception of a burn at a date that can no longer be executed (#1079): what it gives in each case, about the Earth
/// (whose runs count TT seconds) and the Moon (TDB seconds), with both integrators, through a scenario, a batch and a Monte
/// Carlo campaign. The expected windows come from the rocket equation, the messages are those of 13.1.0 but two.
/// </summary>
public class MissedManeuverExceptionTests
{
    private const double Isp = 300.0, FuelFlow = 0.5, DeltaV = 5.0;

    private static readonly TimeSystem.Time Start = new(2026, 3, 1, 0, 0, 0, scale: TimeScale.UTC);
    private static readonly Window TwoHours = new(Start, TimeSpan.FromHours(2.0));

    public MissedManeuverExceptionTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    public static IEnumerable<object[]> Runs() => from body in new[] { 399, 301 } from verlet in new[] { false, true } select new object[] { body, verlet };

    private static PropagationOptions Options(bool verlet) => verlet
        ? new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) } }
        : new PropagationOptions();

    private static Spacecraft Craft(int naifId, int body = 399)
    {
        var center = new CelestialBody(body);
        double radius = body == 399 ? 7.0e6 : 1.9e6;
        double speed = System.Math.Sqrt(center.GM / radius);
        var state = new StateVector(new Vector3(radius, 0.0, 0.0), new Vector3(0.0, 0.7 * speed, System.Math.Sqrt(0.51) * speed), center, Start, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(naifId, $"MISSED{-naifId}", 800.0, state);
        spacecraft.AddEngine(new Engine("Engine", Isp, FuelFlow, spacecraft.AddFuelTank(new FuelTank("Tank", 300.0, 200.0))));
        return spacecraft;
    }

    private static TimeSystem.Time At(double seconds) => Start + TimeSpan.FromSeconds(seconds);

    private static DeltaVManeuver Burn(double seconds, double holdSeconds = 0.0) =>
        new(At(seconds), new Vector3(0.0, DeltaV, 0.0), DeltaVAxes.Rtn, holdDuration: TimeSpan.FromSeconds(holdSeconds));

    // The start of the thrust of the first burn before its date: f dt of the equivalent constant thrust, by the rocket equation
    private static double Lead()
    {
        double burned = 1.0 - System.Math.Exp(-DeltaV / (Isp * 9.80665));
        double duration = 1000.0 * burned / FuelFlow;
        return duration * (1.0 / burned + 1.0 / System.Math.Log(1.0 - burned));
    }

    private static MissedManeuverException Missed(Spacecraft spacecraft, PropagationOptions options, params Maneuver.Maneuver[] plan)
    {
        spacecraft.SetManeuvers(plan);
        var error = Assert.Throws<MissedManeuverException>(() => spacecraft.Propagate(TwoHours, options));
        Assert.Same(plan[^1], error.Maneuver);
        Assert.Same(error.Maneuver, spacecraft.Maneuvers[plan.Length - 1]);
        Assert.True(((DeltaVManeuver)plan[^1]).Epoch.EqualsExact(error.Epoch));
        Assert.StartsWith($"The DeltaVManeuver of {error.Epoch} of {spacecraft.Name} ({spacecraft.NaifId}) ", error.Message);
        return error;
    }

    [Theory]
    [MemberData(nameof(Runs))]
    public void ADateBeforeTheStart(int body, bool verlet)
    {
        var error = Missed(Craft(-77101, body), Options(verlet), Burn(-10.0));
        Assert.Equal(MissedManeuverReason.DateBeforeStart, error.Reason);
        Assert.Null(error.BlockingManeuver);
        Assert.Null(error.BlockingWindowEnd);
        Assert.EndsWith($"can no longer be executed: its date is before {Start}, where the propagation starts to search for it. " +
                        "Start the propagation at or before the date, or take the maneuver out of the plan.", error.Message);
    }

    [Theory]
    [MemberData(nameof(Runs))]
    public void ADateInsideTheWindowOfTheManeuverBefore(int body, bool verlet)
    {
        // The hold of an attitude; that of the attitude right before it, whatever stands before
        var nadir = new NadirAttitude(Start, TimeSpan.FromHours(1.0));
        Covered(Missed(Craft(-77102, body), Options(verlet), nadir, Burn(600.0)), nadir, 3600.0);
        var second = new ZenithAttitude(At(400.0), TimeSpan.FromSeconds(300.0));
        Covered(Missed(Craft(-77102, body), Options(verlet), new NadirAttitude(Start), second, Burn(600.0)), second, 700.0);

        // The hold of a burn, counted from the start of its thrust, and a plan out of order. Velocity-Verlet burns at the end of
        // a step, here on the date
        var burn = Burn(600.0, 300.0);
        Covered(Missed(Craft(-77102, body), Options(verlet), burn, Burn(700.0)), burn, 900.0 - Lead());
        burn = Burn(1200.0, 300.0);
        Covered(Missed(Craft(-77102, body), Options(verlet), burn, Burn(600.0)), burn, 1500.0 - Lead());
        return;

        void Covered(MissedManeuverException error, Maneuver.Maneuver blocking, double end)
        {
            Assert.Equal(MissedManeuverReason.PrecedingWindowEndsAfterDate, error.Reason);
            Assert.Same(blocking, error.BlockingManeuver);
            // The label in the scale of the date; TDB - TT moves by 1e-7 s at most over these windows, Velocity-Verlet a step late
            Assert.Equal(TimeScale.UTC, error.BlockingWindowEnd!.Value.Scale);
            Assert.InRange((error.BlockingWindowEnd.Value - At(end)).TotalSeconds, -2e-6, verlet && blocking is DeltaVManeuver ? 1.0 + 2e-6 : 2e-6);
            // True whether the date is inside that window or before it, as in a plan out of order
            Assert.EndsWith($"can no longer be executed: the window of the {blocking.GetType().Name} before it in the plan ends after its date, at " +
                            $"{error.BlockingWindowEnd}. Shorten the hold or the burn of that maneuver, order the plan by date, or move the date.", error.Message);
        }
    }

    [Theory]
    [MemberData(nameof(Runs))]
    public void ADateBeforeTheApsisBurnBeforeIt_IsNotSaidInsideItsWindow(int body, bool verlet)
    {
        // A plan out of order whose first maneuver has no date: the burn of an apogee, half a period after the perigee of the
        // start, long after the date of the second
        var center = new CelestialBody(body);
        double perigee = body == 399 ? 7.0e6 : 1.9e6;
        const double e = 0.1;
        double speed = System.Math.Sqrt(center.GM * (1.0 + e) / perigee);
        double halfPeriod = System.Math.PI * System.Math.Sqrt(System.Math.Pow(perigee / (1.0 - e), 3.0) / center.GM);
        var spacecraft = Craft(-77106, body);
        spacecraft.SetInitialOrbitalParameters(new StateVector(new Vector3(perigee, 0.0, 0.0),
            new Vector3(0.0, 0.7 * speed, System.Math.Sqrt(0.51) * speed), center, Start, Frames.Frame.ICRF));
        var apsis = new PerigeeHeightManeuver(perigee + 2.0e4);
        var error = Missed(spacecraft, Options(verlet), apsis, Burn(600.0));
        Assert.Equal(MissedManeuverReason.PrecedingWindowEndsAfterDate, error.Reason);
        Assert.Same(apsis, error.BlockingManeuver);
        // The rest of a burn of a few m/s, at 0.5 kg/s
        Assert.InRange((error.BlockingWindowEnd!.Value - Start).TotalSeconds, halfPeriod, halfPeriod + 30.0);
        Assert.Contains($"can no longer be executed: the window of the PerigeeHeightManeuver before it in the plan ends after its date, at {error.BlockingWindowEnd}. ", error.Message);
        Assert.DoesNotContain("inside", error.Message);
        Assert.Equal(200.0, spacecraft.GetRemainingFuel());
    }

    [Theory]
    [MemberData(nameof(Runs))]
    public void ADateBehindAManeuverThatWasNotExecuted(int body, bool verlet)
    {
        // The first maneuver that was not executed, not the one right before the burn
        var late = new NadirAttitude(At(3.0 * 3600.0));
        Waited(Missed(Craft(-77103, body), Options(verlet), late, new ZenithAttitude(Start), Burn(600.0)), late);
        double radius = body == 399 ? 6.9e6 : 1.85e6;
        var perigee = new PerigeeHeightManeuver(radius, minEpoch: At(7190.0));
        Waited(Missed(Craft(-77103, body), Options(verlet), perigee, Burn(600.0)), perigee);
        return;

        void Waited(MissedManeuverException error, Maneuver.Maneuver blocking)
        {
            Assert.Equal(MissedManeuverReason.PrecedingManeuverNotExecuted, error.Reason);
            Assert.Same(blocking, error.BlockingManeuver);
            Assert.Null(error.BlockingWindowEnd);
            Assert.Contains("was not executed, and its date is inside the propagated window, which ends at ", error.Message);
            Assert.EndsWith($": it waited for the {blocking.GetType().Name} before it in the plan, which was not executed. " +
                            "Order the plan by date, or take that maneuver out of it.", error.Message);
        }
    }

    [Theory]
    [MemberData(nameof(Runs))]
    public void ASecondBurnAtTheEnd_NamesTheFirstOne(int body, bool verlet)
    {
        // Burns of a few milliseconds, within the 4 ms a date accepts: the first leaves no time to search for the second, and
        // the message named the integrator (review of #1080). A hold that ends at the end does not prevent a burn (#1085).
        // Where the label of the first burn is the tick before the end, there is time for both, and both are executed
        var end = TwoHours.EndDate;
        DeltaVManeuver Short() => new(end, new Vector3(0.0, 0.005, 0.0), DeltaVAxes.Rtn);
        DeltaVManeuver first = Short(), second = Short();
        var spacecraft = Craft(-77110, body);
        spacecraft.SetManeuvers(first, second);
        MissedManeuverException error;
        try
        {
            var solution = spacecraft.Propagate(TwoHours, Options(verlet));
            Assert.Equal([first, second], solution.Maneuvers.Select(x => x.Definition));
            Assert.All(solution.Maneuvers, x => Assert.Equal(0.005, x.DeltaV.Magnitude(), 1e-12));
            return;
        }
        catch (MissedManeuverException missed)
        {
            error = missed;
        }

        Assert.Same(second, error.Maneuver);
        Assert.Equal(MissedManeuverReason.PrecedingWindowEndsAfterDate, error.Reason);
        Assert.Same(first, error.BlockingManeuver);
        Assert.InRange((error.BlockingWindowEnd!.Value - end).TotalSeconds, 1e-4, 4e-3);
        Assert.Contains("the window of the DeltaVManeuver before it in the plan ends at", error.Message);
        Assert.DoesNotContain("integrator", error.Message);
    }

    [Fact]
    public void AnIntegratorOutsideTheLibrary_ThatGoesPastTheDate()
    {
        // It knows no gate: the gate of the second burn opens at 630 s less the lead and its step ends at 660 s, after the date
        var spacecraft = Craft(-77104);
        var error = Run(Burn(600.0, 30.0), Burn(640.0));
        Assert.Contains("where the propagation starts to search for it", error.Message);

        // It ends its last step before the date
        error = Run(Burn(7200.0));
        Assert.Contains("the integrator ended before it. End the window after the date.", error.Message);

        // A date before the start is one with this integrator too
        spacecraft.SetManeuvers(Burn(-10.0));
        Assert.Equal(MissedManeuverReason.DateBeforeStart, Assert.Throws<MissedManeuverException>(() => Propagator().Propagate()).Reason);
        return;

        CentralBodyPropagator Propagator()
        {
            var inner = new VVIntegrator(TimeSpan.FromSeconds(60.0));
            inner.AddForce(new GravitationalAcceleration((CelestialItem)spacecraft.InitialOrbitalParameters.Observer));
            return new CentralBodyPropagator(TwoHours, spacecraft, new Gateless(inner));
        }

        MissedManeuverException Run(params Maneuver.Maneuver[] plan)
        {
            spacecraft.SetManeuvers(plan);
            var missed = Assert.Throws<MissedManeuverException>(() => Propagator().Propagate());
            Assert.Equal(MissedManeuverReason.IntegratorMissedDate, missed.Reason);
            Assert.Same(plan[^1], missed.Maneuver);
            Assert.Null(missed.BlockingManeuver);
            Assert.Null(missed.BlockingWindowEnd);
            return missed;
        }
    }

    [Fact]
    public void AScenario_ThrowsItAsItIs_AndTheInstanceTellsTheSpacecraft()
    {
        var scenario = new Scenario("Missed", new Astrodynamics.Mission.Mission("Missed"), TwoHours);
        var good = Craft(-77105);
        good.SetManeuvers(Burn(600.0));
        var bad = Craft(-77106);
        bad.SetManeuvers(Burn(600.0), Burn(300.0));
        scenario.AddSpacecraft(good);
        scenario.AddSpacecraft(bad);

        var error = Assert.Throws<MissedManeuverException>(() => scenario.Simulate(new PropagationOptions()));
        Assert.Same(bad, new[] { good, bad }.Single(x => x.Maneuvers.Contains(error.Maneuver)));
        Assert.Same(bad.Maneuvers[0], error.BlockingManeuver);
        Assert.False(scenario.IsSimulated);
    }

    [Fact]
    public void ABatch_ReportsItOnItsTask_NotWrapped()
    {
        var good = Craft(-77107);
        good.SetManeuvers(Burn(600.0));
        var bad = Craft(-77108);
        bad.SetManeuvers(Burn(-10.0));
        var result = BatchPropagator.Propagate([new PropagationTask(good, TwoHours, new PropagationOptions()), new PropagationTask(bad, TwoHours, new PropagationOptions())]);

        Assert.True(result.Results[0].Succeeded);
        var error = Assert.IsType<MissedManeuverException>(Assert.Single(result.Failed).Error);
        Assert.Same(bad.Maneuvers[0], error.Maneuver);
        Assert.Equal(MissedManeuverReason.DateBeforeStart, error.Reason);
    }

    [Fact]
    public void AMonteCarloCampaign_RefusesThePlanBeforeAnyRun()
    {
        var spacecraft = Craft(-77109);
        spacecraft.SetManeuvers(Burn(-10.0));
        Assert.Equal("config", Assert.Throws<ArgumentException>(() => MonteCarloPropagator.Propagate(new MonteCarloConfiguration
        {
            TemplateSpacecraft = spacecraft, Window = TwoHours, RunCount = 2, Seed = 1, StatisticsStep = TimeSpan.FromMinutes(10.0), Propagation = new PropagationOptions()
        })).ParamName);
    }

    [Fact]
    public void TheType_IsCaughtAsBefore_AndBuiltByTheLibraryOnly()
    {
        Assert.Equal(typeof(InvalidOperationException), typeof(MissedManeuverException).BaseType);
        Assert.True(typeof(MissedManeuverException).IsSealed);
        Assert.Empty(typeof(MissedManeuverException).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
    }

    // An integrator that reads the detectors as IEventDetector alone, as one outside the library does
    private sealed class Gateless(IIntegrator inner) : IIntegrator
    {
        public void Initialize(StateVector initialState) => inner.Initialize(initialState);

        public IntegrationResult IntegrateSegment(Vector3 startPosition, Vector3 startVelocity, TimeSystem.Time baseEpoch, double durationSeconds,
            IReadOnlyList<IEventDetector> eventDetectors = null) => inner.IntegrateSegment(startPosition, startVelocity, baseEpoch, durationSeconds,
            eventDetectors?.Select(IEventDetector (x) => new Plain(x)).ToList());

        private sealed class Plain(IEventDetector detector) : IEventDetector
        {
            public double Evaluate(StateVector state) => detector.Evaluate(state);
            public CrossingDirection Direction => detector.Direction;
            public bool IsActive => detector.IsActive;
            public EventResult HandleEvent(StateVector state, Spacecraft craft) => detector.HandleEvent(state, craft);
        }
    }
}
