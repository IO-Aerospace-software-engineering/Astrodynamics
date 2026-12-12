// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators.Integrators;

/// <summary>
/// The continuous extension of RK7(8) (#961, <see cref="RK78ContinuousExtension"/>): its coefficients against the order
/// conditions, the accuracy of the reads inside a step against the solution of the same dynamics converged by sub-steps,
/// and the invariants of the reads (the boundaries, the joins, the order and the threads of the reads, the propagation, the
/// state at an event).
/// </summary>
public class RK78ContinuousExtensionTests
{
    private static readonly TimeSystem.Time Epoch = new(2025, 8, 25, 11, 55, 44, TimeSystem.TimeScale.UTC);
    private static int _naifId = -961000;

    private readonly ITestOutputHelper _output;

    public RK78ContinuousExtensionTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    // ---- The coefficients ----

    // The bound of the residuals of the conditions in double: twice the worst over Linux x64, Windows x64 and macOS arm64,
    // 3.553e-15 on the three (CI run 49034608052 of #964, 2026-12-12)
    private const double OrderConditionBound = 7.2e-15;

    // The ends of the weights in double, the same doubles on every platform: B(1) − b, measured 0 (exact), and B′ at 0
    // and 1, twice the measure (6.9e-17)
    private const double WeightEndBound = 0.0;
    private const double WeightDerivativeEndBound = 1.4e-16;

    // A read 1 µs before an impulse against the state at it carried back, twice the worst over the three platforms (Linux
    // x64 8.179e-8 m, Windows x64 8.093e-8 m, macOS arm64 7.979e-8 m; CI run 49034608052), m
    private const double EventGapBound = 1.7e-7;

    // The joins of two consecutive extensions at their boundary, twice the worst over the three platforms (1.164e-10 m on
    // Linux x64 and macOS arm64, 5.821e-11 m on Windows x64; 1.137e-13 m/s on Linux x64, 5.684e-14 m/s on the others)
    private const double JoinBound = 2.4e-10;
    private const double JoinVelocityBound = 2.3e-13;

    /// <summary>
    /// The 200 conditions of the rooted trees up to order 8, Σᵢ bᵢ(θ) Φᵢ(t) = θ^ρ(t)/γ(t), at five values of θ, with the
    /// tableau of the step (<see cref="RK78ButcherTableau"/>) and the 8 stages of the extension, in double; and the
    /// conditions of order 9 do not hold (the extension is of order 8 exactly). The check at 50 digits is that of the design
    /// of #961 (M1: 3.3e-18).
    /// </summary>
    [Fact]
    public void TheWeights_MeetTheOrderConditionsUpToOrderEight()
    {
        var (a, c) = ExtendedTableau();
        var trees = Trees(9);
        double worst = 0.0, worstNine = 0.0;
        foreach (double theta in new[] { 0.1, 0.25, 0.5, 0.7, 0.9 })
        {
            var b = Weights(theta);
            foreach (var tree in trees)
            {
                var phi = Phi(tree, a);
                double sum = 0.0;
                for (int i = 0; i < b.Length; i++) sum += b[i] * phi[i];
                double residual = System.Math.Abs(sum - System.Math.Pow(theta, Order(tree)) / Gamma(tree));
                if (Order(tree) <= 8) worst = System.Math.Max(worst, residual);
                else worstNine = System.Math.Max(worstNine, residual);
            }
        }

        _output.WriteLine($"MEASURE #961 order conditions: worst residual up to order 8 {worst:E3}, order 9 {worstNine:E3}");
        Assert.Equal(200, trees.Count(t => Order(t) <= 8));
        Assert.InRange(worst, 0.0, OrderConditionBound);
        Assert.True(worstNine > 1e-7, $"order 9 {worstNine:E3}");
    }

    /// <summary>
    /// The ends of the extension: B(1) = b, so y(1) = y₁; B′(0) the first stage and B′(1) stage 14, f(t + h, y₁), so the
    /// extensions of two consecutive steps join in position, velocity and first derivative; and the sums of the weights of
    /// columns 2 to 8, and against c of columns 4 to 8, are zero, which the sums of the extension rely on.
    /// </summary>
    [Fact]
    public void TheWeights_JoinTheSteps_AndTheirColumnsSumToZero()
    {
        var b1 = Weights(1.0);
        var bPrime0 = Derivative(0.0);
        var bPrime1 = Derivative(1.0);
        double worstB = 0.0, worstPrime = 0.0;
        for (int i = 0; i < RK78ContinuousExtension.Stages; i++)
        {
            double b = i < RK78ButcherTableau.Stages ? RK78ButcherTableau.B[i] : 0.0;
            worstB = System.Math.Max(worstB, System.Math.Abs(b1[i] - b));
            worstPrime = System.Math.Max(worstPrime, System.Math.Max(
                System.Math.Abs(bPrime0[i] - (i == 0 ? 1.0 : 0.0)),
                System.Math.Abs(bPrime1[i] - (i == RK78ButcherTableau.Stages ? 1.0 : 0.0))));
        }

        // The rounding of the nearest doubles of the coefficients, up to 1.1e4, through the nesting
        _output.WriteLine($"MEASURE #961 ends of the weights: B(1) − b {worstB:E3}, B′(0) and B′(1) {worstPrime:E3}");
        Assert.InRange(worstB, 0.0, WeightEndBound);
        Assert.InRange(worstPrime, 0.0, WeightDerivativeEndBound);

        var (_, c) = ExtendedTableau();
        for (int m = 1; m < 8; m++)
        {
            double sum = 0.0, sumC = 0.0, scale = 0.0;
            for (int i = 0; i < RK78ContinuousExtension.Stages; i++)
            {
                sum += RK78ContinuousExtension.D[i][m];
                sumC += RK78ContinuousExtension.D[i][m] * c[i];
                scale = System.Math.Max(scale, System.Math.Abs(RK78ContinuousExtension.D[i][m]));
            }

            Assert.InRange(System.Math.Abs(sum), 0.0, 1e-15 * scale);
            if (m >= 3) Assert.InRange(System.Math.Abs(sumC), 0.0, 1e-15 * scale);
        }
    }

    // ---- The accuracy ----

    public static TheoryData<string, double> AccuracyCases => new()
    {
        { "LEO", 1e-9 }, { "LEO drag+SRP", 1e-9 }, { "GEO", 1e-9 }, { "HEO", 1e-9 },
        { "LEO", 1e-11 }, { "LEO drag+SRP", 1e-11 }, { "GEO", 1e-11 }, { "HEO", 1e-11 }
    };

    // The worst error of a read inside a step against the converged solution, twice the worst over Linux x64, Windows x64
    // and macOS arm64 (CI run 49034608052 of #964, 2026-12-12), rounded up to two digits, m. The worst: LEO 8.936e-5 m
    // (macOS arm64), LEO drag+SRP 9.217e-5 m, GEO 4.161e-4 m, HEO 1.360e-4 m at 1e-9; LEO 4.823e-7 m, LEO drag+SRP
    // 5.289e-7 m, GEO 3.329e-6 m (macOS arm64), HEO 8.632e-7 m (Windows x64) at 1e-11
    private static double AccuracyBound(string name, double tolerance) => (name, tolerance) switch
    {
        ("LEO", 1e-9) => 1.8e-4,
        ("LEO drag+SRP", 1e-9) => 1.9e-4,
        ("GEO", 1e-9) => 8.4e-4,
        ("HEO", 1e-9) => 2.8e-4,
        ("LEO", 1e-11) => 9.7e-7,
        ("LEO drag+SRP", 1e-11) => 1.1e-6,
        ("GEO", 1e-11) => 6.7e-6,
        ("HEO", 1e-11) => 1.8e-6,
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    /// <summary>
    /// The reads inside the steps of 12 h of the cases of M2 of the design of #961 (EGM2008 10×10, Moon and Sun; LEO 700 km,
    /// LEO 400 km with NRLMSISE-00 drag and SRP, GEO, HEO e = 0.74), at seven fractions of each step, against the solution
    /// of the same dynamics from the start of the step in 32 RK7(8) sub-steps: within a record of the worst error, and
    /// within the worst error of the step ends against the same reference (0.795 to 0.968 of it over the cases and the
    /// three platforms; over the 24 h of M2 of the design, LEO with drag and SRP at 1e-11 was above it, and so was the
    /// shortened step).
    /// </summary>
    [Theory]
    [MemberData(nameof(AccuracyCases))]
    public void AReadInsideAStep_HasTheAccuracyOfTheIntegrator(string name, double tolerance)
    {
        var solution = Propagate(name, tolerance, 12.0);
        var dynamics = solution.Dynamics;
        var stepper = new RK78Stepper(dynamics.Forces) { TimeArgument = dynamics.TimeArgument };
        stepper.Reset(dynamics.Observer, dynamics.Frame, dynamics.Epoch);
        double worstRead = 0.0, worstEnd = 0.0, worstVelocity = 0.0;
        int steps = 0;
        var thetas = new[] { 0.05, 0.2, 0.35, 0.5, 0.65, 0.8, 0.95 };
        foreach (var segment in solution.Segments)
        {
            stepper.Context = segment.Context;
            for (int k = 0; k < segment.Steps.Count; k++)
            {
                var step = segment.Steps[k];
                if (step.StepSizeSeconds <= 0.0) continue;
                steps++;
                var (endPosition, _) = Converged(stepper, dynamics, segment, step, step.StepSizeSeconds);
                worstEnd = System.Math.Max(worstEnd, (endPosition - step.EndPosition).Magnitude());
                foreach (double theta in thetas)
                {
                    double tau = theta * step.StepSizeSeconds;
                    var (position, velocity) = Converged(stepper, dynamics, segment, step, tau);
                    var (readPosition, readVelocity) = dynamics.StateAt(segment, step.CumulativeTime + tau);
                    worstRead = System.Math.Max(worstRead, (readPosition - position).Magnitude());
                    worstVelocity = System.Math.Max(worstVelocity, (readVelocity - velocity).Magnitude());
                }
            }
        }

        _output.WriteLine($"MEASURE #961 accuracy {name} {tolerance:E0}: {steps} steps, a read {worstRead:E3} m " +
                          $"({worstVelocity:E3} m/s), the step ends {worstEnd:E3} m, ratio {worstRead / worstEnd:F3}");
        Assert.InRange(worstRead, 0.0, AccuracyBound(name, tolerance));
        Assert.True(worstRead <= worstEnd, $"a read {worstRead:E3} m, the step ends {worstEnd:E3} m");
    }

    // ---- The invariants ----

    /// <summary>
    /// At a step boundary a read is the stored state, bit for bit; inside a step, the extension of that step, bit for
    /// bit; and the extensions of two consecutive steps join at their common boundary to the rounding of the state.
    /// </summary>
    [Fact]
    public void TheReads_AreTheStoredStatesAtTheBoundaries_AndJoinAcrossThem()
    {
        var solution = Propagate("LEO", 1e-11, 3.0);
        var segment = solution.Segments.Single();
        var dynamics = solution.Dynamics;
        double worstJoin = 0.0, worstJoinVelocity = 0.0;
        for (int k = 0; k + 1 < segment.Steps.Count; k++)
        {
            var step = segment.Steps[k];
            double end = step.CumulativeTime + step.StepSizeSeconds;
            var (atEnd, atEndVelocity) = dynamics.StateAt(segment, end);
            AssertSameBits(step.EndPosition, atEnd, $"position at the end of step {k}");
            AssertSameBits(step.EndVelocity, atEndVelocity, $"velocity at the end of step {k}");

            double t = step.CumulativeTime + 0.37 * step.StepSizeSeconds;
            var (inside, _) = dynamics.StateAt(segment, t);
            var (extension, _) = RK78ContinuousExtension.Evaluate(step, segment.ExtensionAt(k),
                (t - step.CumulativeTime) / step.StepSizeSeconds);
            AssertSameBits(extension, inside, $"the extension of step {k}");

            // The polynomial of step k at θ = 1 and that of step k + 1 at θ = 0, against the stored state between them
            var (leftPosition, leftVelocity) = RK78ContinuousExtension.Evaluate(step, segment.ExtensionAt(k), 1.0);
            dynamics.StateAt(segment, end + 0.5 * segment.Steps[k + 1].StepSizeSeconds);
            var (rightPosition, rightVelocity) =
                RK78ContinuousExtension.Evaluate(segment.Steps[k + 1], segment.ExtensionAt(k + 1), 0.0);
            worstJoin = System.Math.Max(worstJoin, System.Math.Max((leftPosition - step.EndPosition).Magnitude(),
                (rightPosition - step.EndPosition).Magnitude()));
            worstJoinVelocity = System.Math.Max(worstJoinVelocity, System.Math.Max(
                (leftVelocity - step.EndVelocity).Magnitude(), (rightVelocity - step.EndVelocity).Magnitude()));
        }

        // The rounding of the polynomial at its ends: a few ulps of a LEO state (1.9e-9 m at 7e6 m, 9e-13 m/s at 7.5e3 m/s)
        _output.WriteLine($"MEASURE #961 joins: {worstJoin:E3} m, {worstJoinVelocity:E3} m/s");
        Assert.InRange(worstJoin, 0.0, JoinBound);
        Assert.InRange(worstJoinVelocity, 0.0, JoinVelocityBound);
    }

    /// <summary>
    /// The first read inside a step computes its extension, 19 evaluations of the forces (12 for the step again, 7 for the
    /// extension), 20 for the last step of a segment (f(t + h, y₁) evaluated); a later read of the step none, and a read at
    /// a boundary none.
    /// </summary>
    [Fact]
    public void TheFirstReadOfAStep_ExtendsIt_LaterReadsEvaluateNoForce()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch);
        var initial = new KeplerianElements(6778137.0, 0.001, 0.9, 0.3, 0.2, 0.1, earth, Epoch, Frames.Frame.ICRF)
            .ToStateVector();
        var force = new CountingForce(earth.GM);
        var integrator = new RK78Integrator(1e-9, 1e-9);
        integrator.AddForce(force);
        integrator.Initialize(initial);
        var segment = integrator.IntegrateSegment(initial.Position, initial.Velocity, Epoch, 3600.0).Segment;
        segment.Context = new ForceEvaluationContext(100.0, 2.2, 1.5);
        var dynamics = new PropagationDynamics(integrator.ForceList, earth, Frames.Frame.ICRF, Epoch, null, null, null, null);
        var step = segment.Steps[3];

        force.Count = 0;
        dynamics.StateAt(segment, step.CumulativeTime + step.StepSizeSeconds);
        Assert.Equal(0, force.Count);
        dynamics.StateAt(segment, step.CumulativeTime + 0.5 * step.StepSizeSeconds);
        Assert.Equal(RK78ButcherTableau.Stages - 1 + RK78ContinuousExtension.ExtraStages - 1, force.Count);
        force.Count = 0;
        dynamics.StateAt(segment, step.CumulativeTime + 0.25 * step.StepSizeSeconds);
        dynamics.StateAt(segment, step.CumulativeTime + 0.75 * step.StepSizeSeconds);
        Assert.Equal(0, force.Count);
        Assert.Equal(1, segment.ExtendedStepCount);

        var last = segment.Steps[^1];
        force.Count = 0;
        dynamics.StateAt(segment, last.CumulativeTime + 0.5 * last.StepSizeSeconds);
        Assert.Equal(RK78ButcherTableau.Stages - 1 + RK78ContinuousExtension.ExtraStages, force.Count);
        Assert.Equal(2, segment.ExtendedStepCount);
    }

    /// <summary>
    /// A read is a function of its step alone: two propagations of one spacecraft, bit for bit the same steps, read at the
    /// same epochs, one in order on one thread, the other in reverse order from eight threads at once, give the same
    /// doubles; and a propagation that follows reads is bit for bit the propagation without them.
    /// </summary>
    [Fact]
    public void TheReads_DoNotDependOnTheirOrderOrThreads_NorChangeThePropagation()
    {
        var first = Propagate("LEO drag+SRP", 1e-9, 3.0);
        var second = Propagate("LEO drag+SRP", 1e-9, 3.0);
        AssertSameSteps(first, second);
        var window = first.Window;
        var epochs = window.Sample(TimeSpan.FromSeconds(7.3)).ToArray();

        var inOrder = epochs.Select(e => first.GetStateVector(e)).ToArray();
        var parallel = new StateVector[epochs.Length];
        Parallel.For(0, epochs.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 },
            i => parallel[epochs.Length - 1 - i] = second.GetStateVector(epochs[epochs.Length - 1 - i]));
        for (int i = 0; i < epochs.Length; i++)
        {
            AssertSameBits(inOrder[i].Position, parallel[i].Position, $"position at {epochs[i]}");
            AssertSameBits(inOrder[i].Velocity, parallel[i].Velocity, $"velocity at {epochs[i]}");
        }

        // Every step read inside is extended once, whichever solution, order or thread read it
        foreach (var solution in new[] { first, second })
        {
            foreach (var segment in solution.Segments)
            {
                foreach (var step in segment.Steps)
                {
                    solution.Dynamics.StateAt(segment, step.CumulativeTime + 0.5 * step.StepSizeSeconds);
                }

                Assert.Equal(segment.Steps.Count, segment.ExtendedStepCount);
            }
        }

        // A propagation after reads, and one without, bit for bit
        var third = Propagate("LEO drag+SRP", 1e-9, 3.0);
        AssertSameSteps(first, third);
    }

    /// <summary>
    /// At the event that ends a segment a read takes the state the propagator restarted from (#961, D7), so the jump of the
    /// reads across an impulse is its ΔV, exactly; a read just before the event takes the extension of its step.
    /// </summary>
    [Fact]
    public void AtAnImpulse_TheReadIsTheStateTheRunRestartedFrom()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10));
        var orbit = new KeplerianElements(7078137.0, 0.001, 0.9, 0.5, 0.7, 0.2, earth, Epoch, Frames.Frame.ICRF).ToStateVector();
        var spacecraft = new Spacecraft(NextId(), "IMPULSE961", 100.0, orbit, sectionalArea: 10.0);
        var tank = spacecraft.AddFuelTank(new FuelTank("T961", 100.0, 50.0));
        var engine = spacecraft.AddEngine(new Engine("E961", 300.0, 0.5, tank));
        var maneuver = new ApogeeHeightManeuver(7378137.0, engine, Epoch.AddHours(1.0));
        spacecraft.SetManeuvers(maneuver);
        var solution = spacecraft.Propagate(new TimeSystem.Window(Epoch, Epoch.AddHours(4.0)), Options(earth, 1e-11, false));

        Assert.Equal(2, solution.Segments.Count);
        var before = solution.Segments[0];
        var after = solution.Segments[1];
        var (eventPosition, eventVelocity) = before.EventState!.Value;
        var (atEvent, atEventVelocity) = solution.Dynamics.StateAt(before, before.EventTime!.Value);
        AssertSameBits(eventPosition, atEvent, "position at the event");
        AssertSameBits(eventVelocity, atEventVelocity, "velocity at the event");
        AssertSameBits(eventPosition, after.Steps[0].StartPosition, "position after the impulse");
        double jump = (after.Steps[0].StartVelocity - eventVelocity - maneuver.DeltaV).Magnitude();
        Assert.InRange(jump, 0.0, 1e-12 * maneuver.DeltaV.Magnitude() + 1e-12);

        // Just before the event, the extension of its step: the state at the event carried back 1 µs (its velocity times
        // 1 µs; the acceleration term a δt²/2 is 4e-12 m), within the error of the integrator
        var (justBefore, _) = solution.Dynamics.StateAt(before, before.EventTime!.Value - 1e-6);
        double gap = (justBefore - (eventPosition - 1e-6 * eventVelocity)).Magnitude();
        _output.WriteLine($"MEASURE #961 event: the extension 1 µs before the event against the state at it {gap:E3} m");
        Assert.InRange(gap, 0.0, EventGapBound);
    }

    // ---- Helpers ----

    private static int NextId() => System.Threading.Interlocked.Decrement(ref _naifId);

    private static PropagationOptions Options(CelestialBody earth, double tolerance, bool dragAndSrp) => new()
    {
        Integrator = new RK78IntegratorOptions { AbsoluteTolerance = tolerance, RelativeTolerance = tolerance },
        ThirdBodies = new CelestialItem[] { earth, PlanetsAndMoons.MoonBody, Stars.SunBody },
        AtmosphericDrag = dragAndSrp,
        SolarRadiationPressure = dragAndSrp,
        CovariancePropagation = CovariancePropagationOptions.None
    };

    // The cases of M2 of the design of #961 over `hours`
    private static PropagationSolution Propagate(string name, double tolerance, double hours)
    {
        var geopotential = new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10);
        bool dragAndSrp = name == "LEO drag+SRP";
        var earth = dragAndSrp
            ? new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch, geopotential,
                new Nrlmsise00Model(SpaceWeather.Nominal))
            : new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch, geopotential);
        const double deg = System.Math.PI / 180.0;
        const double re = 6378137.0;
        var elements = name switch
        {
            "LEO" => new KeplerianElements(re + 700e3, 0.001, 51.6 * deg, 30 * deg, 40 * deg, 10 * deg, earth, Epoch, Frames.Frame.ICRF),
            "LEO drag+SRP" => new KeplerianElements(re + 400e3, 0.001, 51.6 * deg, 30 * deg, 40 * deg, 10 * deg, earth, Epoch, Frames.Frame.ICRF),
            "GEO" => new KeplerianElements(42164137.0, 0.0003, 0.1 * deg, 70 * deg, 20 * deg, 10 * deg, earth, Epoch, Frames.Frame.ICRF),
            "HEO" => new KeplerianElements(26600e3, 0.74, 63.4 * deg, 30 * deg, 270 * deg, 0.0, earth, Epoch, Frames.Frame.ICRF),
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
        var spacecraft = new Spacecraft(NextId(), "EXT961", 100.0, elements.ToStateVector(), sectionalArea: 10.0,
            dragCoefficient: 2.2, solarRadiationCoefficient: 1.5);
        return spacecraft.Propagate(new TimeSystem.Window(Epoch, TimeSpan.FromHours(hours)), Options(earth, tolerance, dragAndSrp));
    }

    // The solution of the dynamics from the start of the step, tau seconds of the time argument on, in 32 sub-steps
    private static (Vector3 Position, Vector3 Velocity) Converged(RK78Stepper stepper, PropagationDynamics dynamics,
        PropagationSegment segment, in AcceptedStep step, double tau)
    {
        var position = step.StartPosition;
        var velocity = step.StartVelocity;
        double t = step.CumulativeTime, dt = tau / 32.0;
        lock (dynamics.SyncRoot)
        using (Frames.Frame.UseOrientationCache(dynamics.OrientationCacheFrame, dynamics.OrientationCache))
        {
            for (int i = 0; i < 32; i++)
            {
                Vector3 p, v;
                if (i == 0)
                    stepper.StepFromStartAcceleration(position, velocity, step.StartAcceleration, segment.BaseEpoch, t, dt,
                        out p, out v, out _, out _);
                else
                    stepper.Step(position, velocity, segment.BaseEpoch, t, dt, out p, out v, out _, out _);
                position = p;
                velocity = v;
                t += dt;
            }
        }

        return (position, velocity);
    }

    private static void AssertSameSteps(PropagationSolution expected, PropagationSolution actual)
    {
        Assert.Equal(expected.Segments.Count, actual.Segments.Count);
        for (int s = 0; s < expected.Segments.Count; s++)
        {
            var e = expected.Segments[s].Steps;
            var a = actual.Segments[s].Steps;
            Assert.Equal(e.Count, a.Count);
            for (int k = 0; k < e.Count; k++)
            {
                AssertSameBits(e[k].EndPosition, a[k].EndPosition, $"end of step {k}");
                AssertSameBits(e[k].EndVelocity, a[k].EndVelocity, $"end velocity of step {k}");
                AssertSameBits(e[k].StartAcceleration, a[k].StartAcceleration, $"start acceleration of step {k}");
            }
        }
    }

    private static void AssertSameBits(Vector3 expected, Vector3 actual, string what)
    {
        Assert.True(BitConverter.DoubleToInt64Bits(expected.X) == BitConverter.DoubleToInt64Bits(actual.X) &&
                    BitConverter.DoubleToInt64Bits(expected.Y) == BitConverter.DoubleToInt64Bits(actual.Y) &&
                    BitConverter.DoubleToInt64Bits(expected.Z) == BitConverter.DoubleToInt64Bits(actual.Z),
            $"{what}: expected {expected}, got {actual}");
    }

    // The 21 stages: the tableau of the step, stage 14 (row b, c = 1), stages 15 to 21
    private static (double[][] A, double[] C) ExtendedTableau()
    {
        int s0 = RK78ButcherTableau.Stages, s = RK78ContinuousExtension.Stages;
        var a = new double[s][];
        var c = new double[s];
        for (int i = 0; i < s; i++) a[i] = new double[s];
        for (int i = 0; i < s0; i++)
        {
            c[i] = RK78ButcherTableau.C[i];
            for (int j = 0; j < i; j++) a[i][j] = RK78ButcherTableau.A[i][j];
        }

        c[s0] = 1.0;
        for (int j = 0; j < s0; j++) a[s0][j] = RK78ButcherTableau.B[j];
        for (int i = s0 + 1; i < s; i++)
        {
            c[i] = RK78ContinuousExtension.C[i - s0 - 1];
            for (int j = 0; j < i; j++) a[i][j] = RK78ContinuousExtension.A[i - s0 - 1][j];
        }

        return (a, c);
    }

    // The weights bᵢ(θ) of the DOPRI form: θ(d1 + θ̄(d2 + θ(d3 + θ̄(d4 + θ(d5 + θ̄(d6 + θ(d7 + θ̄ d8)))))))
    private static double[] Weights(double theta)
    {
        double rest = 1.0 - theta;
        var w = new double[RK78ContinuousExtension.Stages];
        for (int i = 0; i < w.Length; i++)
        {
            var d = RK78ContinuousExtension.D[i];
            double x = d[6] + rest * d[7];
            x = d[5] + theta * x;
            x = d[4] + rest * x;
            x = d[3] + theta * x;
            x = d[2] + rest * x;
            x = d[1] + theta * x;
            x = d[0] + rest * x;
            w[i] = theta * x;
        }

        return w;
    }

    // The derivatives b′ᵢ(θ) of the weights, by the product rule through the nesting of Weights
    private static double[] Derivative(double theta)
    {
        double rest = 1.0 - theta;
        var w = new double[RK78ContinuousExtension.Stages];
        for (int i = 0; i < w.Length; i++)
        {
            var d = RK78ContinuousExtension.D[i];
            double x = d[6] + rest * d[7], dx = -d[7];
            (x, dx) = (d[5] + theta * x, x + theta * dx);
            (x, dx) = (d[4] + rest * x, -x + rest * dx);
            (x, dx) = (d[3] + theta * x, x + theta * dx);
            (x, dx) = (d[2] + rest * x, -x + rest * dx);
            (x, dx) = (d[1] + theta * x, x + theta * dx);
            (x, dx) = (d[0] + rest * x, -x + rest * dx);
            w[i] = x + theta * dx;
        }

        return w;
    }

    // Rooted trees as the sorted lists of their subtrees, up to `maxOrder`
    private static List<Tree> Trees(int maxOrder)
    {
        var byOrder = new List<List<Tree>> { new(), new() { new Tree(Array.Empty<Tree>()) } };
        for (int n = 2; n <= maxOrder; n++)
        {
            var set = new Dictionary<string, Tree>();
            foreach (var children in Forests(n - 1, byOrder, null))
            {
                var tree = new Tree(children.OrderBy(t => t.Key, StringComparer.Ordinal).ToArray());
                set[tree.Key] = tree;
            }

            byOrder.Add(set.Values.ToList());
        }

        return byOrder.SelectMany(x => x).ToList();
    }

    // The multisets of trees of total order `total`, in non-increasing order of their keys (each forest once)
    private static IEnumerable<Tree[]> Forests(int total, List<List<Tree>> byOrder, string maxKey)
    {
        if (total == 0)
        {
            yield return Array.Empty<Tree>();
            yield break;
        }

        for (int k = 1; k <= total; k++)
        {
            foreach (var tree in byOrder[k])
            {
                string key = $"{k:D2}{tree.Key}";
                if (maxKey != null && string.CompareOrdinal(key, maxKey) > 0) continue;
                foreach (var rest in Forests(total - k, byOrder, key))
                    yield return new[] { tree }.Concat(rest).ToArray();
            }
        }
    }

    private sealed class Tree
    {
        internal Tree(Tree[] children)
        {
            Children = children;
            Key = "[" + string.Concat(children.Select(c => c.Key)) + "]";
            Order = 1 + children.Sum(c => c.Order);
        }

        internal Tree[] Children { get; }
        internal string Key { get; }
        internal int Order { get; }
    }

    private static int Order(Tree tree) => tree.Order;

    private static double Gamma(Tree tree) => tree.Children.Aggregate((double)tree.Order, (g, c) => g * Gamma(c));

    private static double[] Phi(Tree tree, double[][] a)
    {
        int s = a.Length;
        var phi = Enumerable.Repeat(1.0, s).ToArray();
        foreach (var child in tree.Children)
        {
            var phiChild = Phi(child, a);
            for (int i = 0; i < s; i++)
            {
                double sum = 0.0;
                for (int j = 0; j < s; j++) sum += a[i][j] * phiChild[j];
                phi[i] *= sum;
            }
        }

        return phi;
    }

    /// <summary>Point-mass gravity that counts its evaluations.</summary>
    private sealed class CountingForce : IO.Astrodynamics.Propagator.Forces.ForceBase
    {
        private readonly double _mu;

        internal CountingForce(double mu)
        {
            _mu = mu;
        }

        internal int Count { get; set; }

        public override Vector3 Apply(StateVector stateVector)
        {
            Count++;
            double r = stateVector.Position.Magnitude();
            return stateVector.Position * (-_mu / (r * r * r));
        }
    }
}
