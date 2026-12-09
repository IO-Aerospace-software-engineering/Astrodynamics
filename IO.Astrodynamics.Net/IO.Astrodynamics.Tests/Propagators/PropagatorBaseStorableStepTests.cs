// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Events;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// The refusal of a fixed step whose segment no array can hold (fixed-mode RK7(8) since #768, Velocity-Verlet since #864)
/// for a <see cref="PropagatorBase"/> subclass other than <see cref="CentralBodyPropagator"/> (#924): the check lived in
/// the constructors of <see cref="CentralBodyPropagator"/> only, so a subclass met the refusal of its first segment, by
/// <see cref="IIntegrator.IntegrateSegment"/>, after the run had re-armed the spacecraft (its stored states, attitude
/// record and executed maneuvers dropped, not <see cref="Spacecraft.IsPropagated"/>). <see cref="PropagatorBase.Propagate"/>
/// now refuses it before the re-arm, the last of the run's checks, with an <see cref="ArgumentException"/> naming
/// <c>integrator</c>, so nothing changes. And <see cref="RK78Integrator"/> resets
/// <see cref="Integrator.AcceptedSeconds"/> before its capacity check, as <see cref="VVIntegrator"/> since #864, so a
/// refused segment has reached its base, the point a run that throws there reports (#794).
/// </summary>
public class PropagatorBaseStorableStepTests
{
    // In TDB, the time argument of a PropagatorBase subclass: a window of a day is 86 400 s of its argument
    private static readonly TimeSystem.Time Start = new(2024, 6, 21, 12, 0, 0, TimeScale.TDB);
    private static readonly Window TenMinutes = new(Start, Start.AddSeconds(600.0));
    private static readonly Window OneDay = new(Start, Start.AddDays(1.0));
    private static readonly TimeSpan OutputStep = TimeSpan.FromSeconds(60.0);
    private static int _nextId = -924000;
    private readonly ITestOutputHelper _output;

    public PropagatorBaseStorableStepTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    // A point-mass LEO with a plan of one attitude, which a run executes at 60 s
    private static Spacecraft NewSpacecraft(double mass = 500.0)
    {
        int id = Interlocked.Decrement(ref _nextId);
        var orbit = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7700.0, 1000.0),
            PlanetsAndMoons.EarthBody, Start, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(id, $"SST{-id}", mass, orbit, 3000.0, new Clock($"sst{-id}", 65536));
        spacecraft.SetManeuvers(new ProgradeAttitude(Start.AddSeconds(60.0)));
        return spacecraft;
    }

    // The integrator of a case, with the gravity of the Earth: a step whose segment of a day no array can hold (one tick
    // for Velocity-Verlet, 8.64e11 steps; 1e-5 s for the fixed-step RK7(8), 8.64e9 steps), or one that fits (10 s)
    private static Integrator NewIntegrator(string integrator, bool storable)
    {
        Integrator result = integrator switch
        {
            "VV" => new VVIntegrator(storable ? TimeSpan.FromSeconds(10.0) : TimeSpan.FromTicks(1)),
            "FixedRk78" => new RK78Integrator(storable ? 10.0 : 1e-5),
            _ => throw new ArgumentOutOfRangeException(nameof(integrator))
        };
        result.AddForce(new GravitationalAcceleration(PlanetsAndMoons.EarthBody));
        return result;
    }

    // A PropagatorBase subclass outside the library, which sets InitialState in its constructor and stores its outputs
    // as a propagated spacecraft does
    private sealed class UserPropagator : PropagatorBase
    {
        internal UserPropagator(in Window window, Spacecraft spacecraft, IIntegrator integrator)
            : base(window, spacecraft, integrator, OutputStep)
        {
            InitialState = spacecraft.InitialOrbitalParameters.ToStateVector();
        }

        protected override void StorePropagatedStates(StateVector[] outputStates)
        {
            Spacecraft.AddPropagatedStates(outputStates);
        }
    }

    /// <summary>
    /// A subclass given a step whose segment no array can hold is refused by <see cref="PropagatorBase.Propagate"/> before
    /// the re-arm, naming <c>integrator</c>, with the message of the rule: the spacecraft keeps the stored states, attitude
    /// record, executed maneuvers and plan of its former run, and stays propagated. The constructor of the subclass,
    /// which does not check, accepts it.
    /// </summary>
    [Theory]
    [InlineData("VV", "The step of 1E-07 s divides the segment of 86400 s into 864000000000 steps", "Take a longer step.")]
    [InlineData("FixedRk78", "The fixed step of 1E-05 s divides the segment of 86400 s into 8640000000 steps",
        "Take a longer fixed step or the adaptive mode.")]
    public void ASubclass_GivenAStepThatCannotBeStored_IsRefusedBeforeTheReArm(string integrator, string rule,
        string advice)
    {
        // Arrange: a spacecraft run once, its attitude executed
        var spacecraft = NewSpacecraft();
        spacecraft.Propagate(TenMinutes, new PropagationOptions { OutputStep = OutputStep });
        var plan = spacecraft.Maneuvers.ToArray();
        var executed = spacecraft.ExecutedManeuvers;
        var stored = spacecraft.PropagatedStates.ToArray();
        var attitudes = spacecraft.Frame.GetStateOrientationsToIcrf().ToArray();
        Assert.Single(executed);
        Assert.True(spacecraft.IsPropagated);
        var propagator = new UserPropagator(OneDay, spacecraft, NewIntegrator(integrator, false));

        // Act
        var exception = Assert.Throws<ArgumentException>(() => propagator.Propagate());

        // Assert: the rule of #768 and #864 on the 86 400 TDB seconds of the window, the step count ⌈86 400 / step⌉
        _output.WriteLine(exception.Message);
        Assert.Equal("integrator", exception.ParamName);
        Assert.StartsWith(rule + $"; at most {Array.MaxLength} steps of a segment can be stored. {advice}",
            exception.Message);

        // Nothing changed: not re-armed (the re-arm swaps in a new, empty list of executed maneuvers and drops the stored
        // states and the attitude record), the plan kept, still propagated
        Assert.Same(executed, spacecraft.ExecutedManeuvers);
        Assert.True(spacecraft.IsPropagated);
        Assert.Equal(plan, spacecraft.Maneuvers);
        var keptStates = spacecraft.PropagatedStates.ToArray();
        Assert.Equal(stored.Length, keptStates.Length);
        Assert.True(stored.Zip(keptStates).All(pair => ReferenceEquals(pair.First, pair.Second)));
        // The record returns its entries by value: the same rotations at the same labels
        var keptAttitudes = spacecraft.Frame.GetStateOrientationsToIcrf().ToArray();
        Assert.NotEmpty(attitudes);
        Assert.Equal(attitudes.Length, keptAttitudes.Length);
        Assert.True(attitudes.Zip(keptAttitudes).All(pair =>
            pair.First.Epoch.EqualsExact(pair.Second.Epoch) && pair.First == pair.Second));
    }

    /// <summary>
    /// The refusal holds the run guard of the spacecraft only for the call: a run of a storable step on the same
    /// spacecraft afterwards completes, bit for bit the run of a fresh spacecraft by a fresh propagator (its outputs, its
    /// stored states and its executed maneuvers). A guard, green before the fix too: the refusal after the re-arm released
    /// the guard as well, and the next run's re-arm erased what it left.
    /// </summary>
    [Theory]
    [InlineData("VV")]
    [InlineData("FixedRk78")]
    public void ASubclass_RunAfterARefusal_IsTheFreshRun(string integrator)
    {
        // Arrange: the reference, a fresh spacecraft run by a fresh subclass
        var fresh = NewSpacecraft();
        var expected = new UserPropagator(TenMinutes, fresh, NewIntegrator(integrator, true)).Propagate();
        var spacecraft = NewSpacecraft();
        Assert.Throws<ArgumentException>(() =>
            new UserPropagator(OneDay, spacecraft, NewIntegrator(integrator, false)).Propagate());

        // Act
        var solution = new UserPropagator(TenMinutes, spacecraft, NewIntegrator(integrator, true)).Propagate();

        // Assert
        Assert.Equal(expected.StateVectors.Count, solution.StateVectors.Count);
        foreach (var (e, a) in expected.StateVectors.Zip(solution.StateVectors))
        {
            Assert.True(e.Epoch.EqualsExact(a.Epoch));
            Assert.Equal(e.Position, a.Position);
            Assert.Equal(e.Velocity, a.Velocity);
        }

        var expectedStates = fresh.PropagatedStates.ToArray();
        var states = spacecraft.PropagatedStates.ToArray();
        Assert.Equal(expectedStates.Length, states.Length);
        Assert.True(expectedStates.Zip(states).All(pair =>
            pair.First.Epoch.EqualsExact(pair.Second.Epoch) && pair.First.Position == pair.Second.Position &&
            pair.First.Velocity == pair.Second.Velocity));
        Assert.Single(spacecraft.ExecutedManeuvers);
        Assert.True(spacecraft.IsPropagated);
    }

    /// <summary>
    /// The place of the check among the run's checks: after the mass of #813 (a spacecraft of mass 0 with drag is refused
    /// with <see cref="InvalidOperationException"/> first) and before the token (a token already cancelled gives the
    /// refusal of the step, not <see cref="OperationCanceledException"/>); nothing changes either way.
    /// </summary>
    [Theory]
    [InlineData("VV")]
    [InlineData("FixedRk78")]
    public void TheCheck_ComesAfterTheMassAndBeforeTheToken(string integrator)
    {
        // A mass of 0 with drag: the mass first
        var weightless = NewSpacecraft(0.0);
        var withDrag = NewIntegrator(integrator, false);
        withDrag.AddForce(new AtmosphericDrag(weightless, PlanetsAndMoons.EarthBody));
        var mass = Assert.Throws<InvalidOperationException>(() =>
            new UserPropagator(OneDay, weightless, withDrag).Propagate());
        Assert.Contains("total mass of 0 kg", mass.Message);
        Assert.False(weightless.IsPropagated);

        // A token already cancelled: the step first
        var spacecraft = NewSpacecraft();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var step = Assert.Throws<ArgumentException>(() =>
            new UserPropagator(OneDay, spacecraft, NewIntegrator(integrator, false)).Propagate(cancelled.Token));
        Assert.Equal("integrator", step.ParamName);
        Assert.False(spacecraft.IsPropagated);
        Assert.Empty(spacecraft.ExecutedManeuvers);
    }

    /// <summary>
    /// A fixed-step RK7(8) with the variational equations: the run counts their doubles per step, as the segment does. A
    /// step of 1e-3 s over a day, 8.64e7 steps, which an array holds alone, is refused with Φ (36 doubles per step, at most
    /// <see cref="Array.MaxLength"/> / 36 steps) before the re-arm, naming <c>integrator</c>.
    /// </summary>
    [Fact]
    public void AFixedRk78WithThePhi_IsRefusedOnTheDoublesOfItsVariationalEquations()
    {
        // Arrange
        var spacecraft = NewSpacecraft();
        var rk78 = new RK78Integrator(1e-3);
        rk78.AddForce(new GravitationalAcceleration(PlanetsAndMoons.EarthBody));
        var propagator = new UserPropagator(OneDay, spacecraft, rk78);
        Assert.True(86400.0 / 1e-3 <= Array.MaxLength);
        Assert.True(86400.0 / 1e-3 > Array.MaxLength / 36);
        propagator.EnableCovariancePropagation(new CovariancePropagationOptions
        {
            Mode = CovariancePropagationMode.StateTransitionOnly
        });

        // Act
        var exception = Assert.Throws<ArgumentException>(() => propagator.Propagate());

        // Assert
        _output.WriteLine(exception.Message);
        Assert.Equal("integrator", exception.ParamName);
        Assert.StartsWith("The fixed step of 0.001 s divides the segment of 86400 s into 86400000 steps; at most " +
                          $"{Array.MaxLength / 36} steps of a segment can be stored with the variational equations " +
                          "(36 doubles per step).", exception.Message);
        Assert.False(spacecraft.IsPropagated);
        Assert.Empty(spacecraft.ExecutedManeuvers);
    }

    // An IIntegrator implemented outside the library
    private sealed class Bare(IIntegrator inner) : IIntegrator
    {
        public void Initialize(StateVector initialState) => inner.Initialize(initialState);

        public IntegrationResult IntegrateSegment(Vector3 startPosition, Vector3 startVelocity, TimeSystem.Time baseEpoch,
            double durationSeconds, IReadOnlyList<IEventDetector> eventDetectors = null) =>
            inner.IntegrateSegment(startPosition, startVelocity, baseEpoch, durationSeconds, eventDetectors);
    }

    /// <summary>
    /// The check refuses nothing in adaptive mode, whose capacity is bounded whatever its initial step (#768), nor for an
    /// <see cref="IIntegrator"/> outside the library, whose storage the library does not know; a subclass of an adaptive
    /// RK7(8) of an initial step of 1e-5 s runs.
    /// </summary>
    [Fact]
    public void TheCheck_RefusesNoAdaptiveRk78AndNoIntegratorOutsideTheLibrary()
    {
        // The rule itself, on a duration whose steps no array could hold at a fixed step
        PropagatorBase.RequireStorableSteps(new RK78Integrator(1e-9, 1e-9, 1e-300), 1e300, "integrator");
        PropagatorBase.RequireStorableSteps(new Bare(new VVIntegrator(TimeSpan.FromTicks(1))), 1e300, "integrator");

        // A run
        var spacecraft = NewSpacecraft();
        var adaptive = new RK78Integrator(1e-9, 1e-9, 1e-5);
        adaptive.AddForce(new GravitationalAcceleration(PlanetsAndMoons.EarthBody));
        var solution = new UserPropagator(TenMinutes, spacecraft, adaptive).Propagate();
        Assert.True(solution.StateVectors[^1].Epoch.EqualsExact(TenMinutes.EndDate));
        Assert.True(spacecraft.IsPropagated);
    }

    /// <summary>
    /// A segment refused by its capacity check after a segment that accepted steps (a later segment) has accepted no
    /// step: <see cref="Integrator.AcceptedSeconds"/>, which a run that throws inside a segment adds to the base of the
    /// segment to tell the point it reached (internal <c>PropagatorBase.ReachedTau</c>, #794), is 0, not the end of the
    /// previous segment's last step (#924: RK7(8) checked its capacity before the reset, so the point reached was the base
    /// of the refused segment plus the whole of the previous one). Velocity-Verlet resets first since #864. Since #924 a
    /// run checks its first segment, the longest, before its re-arm, so no segment of a run of the library's integrators
    /// is refused; the integrators are driven here as a run drives them.
    /// </summary>
    [Theory]
    [InlineData("VV")]
    [InlineData("FixedRk78")]
    public void ARefusedLaterSegment_HasAcceptedNoStep(string integrator)
    {
        // Arrange: a first segment of 600 s, 60 steps of 10 s
        var integration = NewIntegrator(integrator, true);
        var state = NewSpacecraft().InitialOrbitalParameters.ToStateVector();
        integration.Initialize(state);
        var first = integration.IntegrateSegment(state.Position, state.Velocity, Start, 600.0);
        Assert.Equal(60, first.Segment.Steps.Count);
        Assert.Equal(600.0, integration.AcceptedSeconds);
        var end = first.Segment.Steps[^1];

        // Act: a later segment of 1e11 s, 1e10 steps of 10 s, more than an array holds
        var exception = Assert.Throws<ArgumentException>(() =>
            integration.IntegrateSegment(end.EndPosition, end.EndVelocity, Start.AddSeconds(600.0), 1e11));

        // Assert
        Assert.Equal("durationSeconds", exception.ParamName);
        Assert.Equal(0.0, integration.AcceptedSeconds);
    }
}
