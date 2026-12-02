// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Events;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// The state that closes an arc of the stored states, the state before an impulse, at the instant of its label (#638):
/// the label is the nearest tick of the event's instant, and the state was the state at the instant, up to half a tick
/// of motion off its label (3.96e-4 m at 8.6 km/s, measured on 2026-11-10 with Velocity-Verlet).
/// </summary>
/// <remarks>
/// The library's integrators put the event on the tick of its label (Velocity-Verlet since #572, RK7(8) on the grid of
/// its labels), so their offset is exactly 0 and their stored states are bit for bit those before #638 (1 995 events of
/// the propagation, maneuver, spacecraft, conjunction and scenario tests, 2026-12-02). An <see cref="IIntegrator"/>
/// implemented outside the library reports its own event time: here a bare one around an RK7(8) whose time argument is
/// not the propagation's (TDB, the TT of the propagation about the Earth), whose event falls off the tick of its label.
/// The reference is the two-body motion of the initial state at the label, the integrator holding the point-mass
/// gravity of the Earth only.
/// </remarks>
public class ClosingStateLabelTests
{
    private static readonly TimeSystem.Time Epoch = new(2021, 1, 1, 12, 0, 0, TimeScale.TDB);

    // The integration error at the impulse, RK7(8) at 1e-13 over 1.7 h, against the two-body motion: 3.9e-7 m on Linux
    // x64 (MEASURE line); twice the worst over Linux x64, Windows x64 and macOS arm64 (CI, 2026-12-02). The closing state
    // at the instant, before #638, is 3.18e-4 m off: |v| times the offset of 3.97e-8 s
    private const double ClosingStateBound = 8.0e-7;

    private readonly ITestOutputHelper _output;

    public ClosingStateLabelTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    // A bare IIntegrator, whose time argument the propagation does not set; it keeps the time of its first event
    private sealed class BareIntegrator(IIntegrator inner) : IIntegrator
    {
        internal double? FirstEventTime { get; private set; }

        public void Initialize(StateVector initialState) => inner.Initialize(initialState);

        public IntegrationResult IntegrateSegment(Vector3 startPosition, Vector3 startVelocity, TimeSystem.Time baseEpoch,
            double durationSeconds, IReadOnlyList<IEventDetector> eventDetectors = null)
        {
            var result = inner.IntegrateSegment(startPosition, startVelocity, baseEpoch, durationSeconds, eventDetectors);
            if (result.Event.HasValue) FirstEventTime ??= result.Event.Value.EventTime;
            return result;
        }
    }

    [Fact]
    public void TheClosingState_OfACustomIntegratorsEvent_IsAtItsLabel()
    {
        // Arrange: a LEO at its perigee, an apogee raise at the first perigee after +600 s
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch);
        var initial = new StateVector(new Vector3(6700000.0, 0.0, 0.0), new Vector3(0.0, 8000.0, 0.0), earth, Epoch,
            Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-638001, "CS638", 100.0, initial, 10000.0, new Clock("cs638clk", 65536));
        var tank = spacecraft.AddFuelTank(new FuelTank("ft", 1000.0, 1000.0));
        var engine = spacecraft.AddEngine(new Engine("eng", 300.0, 10.0, tank));
        spacecraft.SetManeuvers(new ApogeeHeightManeuver(9000000.0, engine, Epoch.AddSeconds(600.0), TimeSpan.Zero, earth));
        var inner = new RK78Integrator(1e-13, 1e-13);
        inner.AddForce(new GravitationalAcceleration(earth));
        var window = new Window(Epoch, Epoch.AddHours(3.0));

        var bare = new BareIntegrator(inner);

        // Act
        var solution = new CentralBodyPropagator(window, spacecraft, bare, TimeSpan.FromSeconds(60.0)).Propagate();

        // Assert: the event off the tick of its label, the closing state at the label
        var before = solution.Segments[0];
        var label = solution.Segments[1].BaseEpoch;
        double offset = PropagationTimeArgument.Tt.SecondsBetween(before.BaseEpoch, label) - bare.FirstEventTime!.Value;
        var closing = spacecraft.PropagatedArcs[0][^1];
        LabelAssert.Equal(label, closing.Epoch);
        var reference = initial.AtEpoch(label).ToStateVector();
        double error = (closing.Position - reference.Position).Magnitude();
        double atTheInstant = closing.Velocity.Magnitude() * System.Math.Abs(offset);
        _output.WriteLine($"MEASURE #638 closing state: label {offset:E3} s off the event, {error:E3} m from the two-body " +
                          $"state at the label (at the instant, {atTheInstant:E3} m)");
        Assert.NotEqual(0.0, offset);
        Assert.True(atTheInstant > 10.0 * ClosingStateBound, $"{atTheInstant:E3} m");
        Assert.True(error <= ClosingStateBound, $"{error:E3} m");
    }
}
