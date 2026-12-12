// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// A propagation ends at the end of its window whatever its steps (R11 of #668, structuring choice 6, decided by S.
/// Guillet, 2026-11-19, and #955): its last step is clipped there, on every path, and nothing is integrated past it. Before
/// 11.0.0 a propagation ran to the last point of its output grid, round(L/ΔT)·ΔT, up to ΔT/2 past the window (#626); since
/// #955 a propagation has no output grid (<c>PropagationOptions.OutputStep</c> removed), and the grid of 11.x (start + i·ΔT,
/// then the window end in place of a point within ΔT/10 of it, #741), which this class tested, has no object left: a grid
/// is <see cref="PropagationSolution.Sample"/>, the epochs of <c>Window.Sample(step, includeEnd: true)</c>.
/// </summary>
/// <remarks>
/// The references are closed forms and runs of a longer window: the steps sum to the length of the window in seconds of the
/// time argument (TT about the Earth, TDB about the Moon); the reads before the last step of the run, those of the run of a
/// window 10 s longer, bit for bit in RK7(8) (decision 8 of lot L4 of #668: the integrator's steps do not depend on where
/// the propagation ends but for the last one), and in Velocity-Verlet but inside its last step, clipped at the window end.
/// </remarks>
public class WindowEndTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public WindowEndTests(Xunit.Abstractions.ITestOutputHelper output) : this()
    {
        _output = output;
    }

    private static readonly Time Start = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);

    private WindowEndTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static int _nextId = -1791000;

    private static int NextId() => System.Threading.Interlocked.Decrement(ref _nextId);

    private static StateVector Orbit(string central)
    {
        if (central == "Moon")
        {
            var moon = new CelestialBody(PlanetsAndMoons.Moon, Frame.ICRF, Start);
            double r = 1.9e6;
            double v = System.Math.Sqrt(moon.GM / r) * 1.05;
            return new StateVector(new Vector3(r, 0.0, 0.0), new Vector3(0.0, v * 0.8, v * 0.6), moon, Start, Frame.ICRF);
        }

        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start);
        return new StateVector(new Vector3(6878137.0, 0.0, 0.0), new Vector3(0.0, 6200.0, 4500.0), earth, Start,
            Frame.ICRF);
    }

    private static Spacecraft NewSpacecraft(IO.Astrodynamics.OrbitalParameters.OrbitalParameters initial)
    {
        int id = NextId();
        return new Spacecraft(id, "GRID" + -id, 1000.0, initial, 3000.0, new Clock("grid" + -id, 65536));
    }

    private static IntegratorOptions Integrator(string name) => name == "RK"
        ? new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }
        : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(60.0) };

    private static PropagationOptions Options(string integrator) => new()
    {
        Integrator = Integrator(integrator)
    };

    /// <summary>
    /// A window of 3 590 s, which no step of 60 s divides: the steps end at the window end, the solution's window is the
    /// window given, its end is read, and a read one second past it throws; about the Earth (TT seconds) and the Moon (TDB
    /// seconds), in RK7(8) and Velocity-Verlet at 60 s.
    /// </summary>
    [Theory]
    [InlineData("RK", "Earth")]
    [InlineData("RK", "Moon")]
    [InlineData("VV", "Earth")]
    [InlineData("VV", "Moon")]
    public void AStepThatDoesNotDivideTheWindow_EndsTheRunAtTheWindowEnd(string integrator, string central)
    {
        // Arrange
        var initial = Orbit(central);
        var window = new Window(Start, Start.AddSeconds(3590.0));
        var spacecraft = NewSpacecraft(initial);

        // Act
        var solution = spacecraft.Propagate(window, Options(integrator));

        // Assert: nothing past the window
        var argument = PropagationTimeArgument.For(initial.Observer);
        var steps = solution.Segments.SelectMany(s => s.Steps).ToArray();
        Assert.Equal(argument.Length(window, window), steps.Sum(s => s.StepSizeSeconds), 9);
        LabelAssert.Equal(window.EndDate, solution.Window.EndDate);
        LabelAssert.Equal(window.EndDate, solution.GetStateVector(window.EndDate).Epoch);
        _ = spacecraft.GetEphemeris(window.EndDate, (CelestialItem)initial.Observer, Frame.ICRF, Aberration.None);
        Assert.Throws<ArgumentOutOfRangeException>(() => solution.GetStateVector(window.EndDate.AddSeconds(1.0)));
        Assert.Throws<InvalidOperationException>(() =>
            spacecraft.GetEphemeris(window.EndDate.AddSeconds(1.0), (CelestialItem)initial.Observer, Frame.ICRF, Aberration.None));
    }

    /// <summary>
    /// The window end on every numerical path: a <see cref="CentralBodyPropagator"/> of options, one of an integrator that
    /// holds its forces, <see cref="Scenario.Simulate"/>, a batch task (one rule on every path).
    /// </summary>
    [Theory]
    [InlineData("CentralBodyPropagator")]
    [InlineData("IIntegrator")]
    [InlineData("Scenario")]
    [InlineData("Batch")]
    public void EveryPath_EndsAtTheWindowEnd(string path)
    {
        // Arrange
        var window = new Window(Start, Start.AddSeconds(3590.0));
        var initial = Orbit("Earth");
        var spacecraft = NewSpacecraft(initial);

        // Act
        switch (path)
        {
            case "CentralBodyPropagator":
                new CentralBodyPropagator(window, spacecraft, Options("RK")).Propagate();
                break;
            case "IIntegrator":
            {
                var integrator = new RK78Integrator(1e-12, 1e-12);
                integrator.AddForce(new GravitationalAcceleration((CelestialItem)initial.Observer));
                new CentralBodyPropagator(window, spacecraft, integrator).Propagate();
                break;
            }
            case "Scenario":
            {
                var scenario = new Scenario("grid", new IO.Astrodynamics.Mission.Mission("grid"), window);
                scenario.AddSpacecraft(spacecraft);
                scenario.Simulate(Options("RK"));
                break;
            }
            default:
                BatchPropagator.Propagate(new[] { new PropagationTask(spacecraft, window, Options("RK")) });
                break;
        }

        // Assert: the solution the spacecraft reads ends at the window end, its steps in TT seconds about the Earth (#501)
        var solution = spacecraft.LastPropagation;
        LabelAssert.Equal(window.EndDate, solution.Window.EndDate);
        Assert.Equal(PropagationTimeArgument.Tt.Length(window, window),
            solution.Segments.SelectMany(s => s.Steps).Sum(s => s.StepSizeSeconds), 9);
        Assert.Equal(window.EndDate, spacecraft.TrajectoryCoverage!.Value.EndDate);
    }

    /// <summary>
    /// Against the run of a window 10 s longer (decision 8 of lot L4 of #668): in RK7(8), and in Velocity-Verlet at a step
    /// that divides 60 s, the reads every 60 s before the window end are bit for bit; in Velocity-Verlet at 100 s, the read
    /// at 3 540 s, inside the last integrator step (3 500 s to the window end, clipped there, 3 500 s to 3 600 s in the
    /// longer run), moves, every read before it bit for bit.
    /// </summary>
    [Theory]
    [InlineData("RK", 0.0)]
    [InlineData("VV", 60.0)]
    [InlineData("VV", 100.0)]
    public void TheWindowEnd_ClipsTheLastStepOnly(string integrator, double vvStep)
    {
        // Arrange
        var initial = Orbit("Earth");
        IntegratorOptions settings = integrator == "RK"
            ? new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }
            : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(vvStep) };
        var options = new PropagationOptions { Integrator = settings };
        var window = new Window(Start, Start.AddSeconds(3590.0));
        var longer = new Window(Start, Start.AddSeconds(3600.0));
        var step = TimeSpan.FromSeconds(60.0);

        // Act
        var solution = NewSpacecraft(initial).Propagate(window, options);
        var reference = NewSpacecraft(initial).Propagate(longer, options);

        // Assert: the last integrator step starts at the last step boundary before the window end
        var steps = solution.Segments.SelectMany(segment => segment.Steps).ToArray();
        double lastStepStart = steps[^1].CumulativeTime;
        var argument = PropagationTimeArgument.For(initial.Observer);
        var states = solution.Sample(window, step);
        var references = reference.Sample(longer, step);
        int moved = 0;
        for (int i = 0; i < 60; i++)
        {
            var state = states[i];
            var expected = references[i];
            LabelAssert.Equal(expected.Epoch, state.Epoch);
            double t = argument.SecondsBetween(Start, state.Epoch);
            bool same = state.Position == expected.Position && state.Velocity == expected.Velocity;
            if (t <= lastStepStart || integrator == "RK" || 60.0 % vvStep == 0.0)
            {
                Assert.True(same, $"read {i} at {t} s moved by {(state.Position - expected.Position).Magnitude():E3} m");
            }
            else
            {
                Assert.False(same, $"read {i} at {t} s");
                moved++;
                _output.WriteLine(
                    $"MEASURE #668 L4 decision 8, VV {vvStep} s: read {i} at {t} s moved by " +
                    $"{(state.Position - expected.Position).Magnitude():E6} m");
            }
        }

        Assert.Equal(integrator == "VV" && vvStep == 100.0 ? 1 : 0, moved);
        Assert.Equal(61, states.Count);
        LabelAssert.Equal(window.EndDate, states[^1].Epoch);
    }
}
