// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Body;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The SPK of a propagated spacecraft whose impulses are a few steps apart, or a few steps from an end of the window
/// (#1088): an arc of 4 to 7 states was written at a degree of 3 to 6, metres off the motion. The reference is CSPICE's
/// <c>prop2b_c</c>, from the initial state, then from its state at each impulse plus the ΔV given to the maneuver; the SPK
/// is read by <c>spkez_c</c>. And the SPK of a window of a few steps without an impulse (#1090), one arc written at the
/// degree of its states less one, up to 3.7 km off at 2 states 60 s apart, 121 m at 3.
/// </summary>
public sealed class ShortArcSpkTests : IDisposable
{
    /// <summary>The SPK against <c>prop2b_c</c>, m: the resolution of the epochs of the file, a double of 1.2e-7 s at
    /// 8.3e8 s, 0.9 mm at 7.6 km/s, and that of the labels, 1e-7 s, 0.8 mm, amplified by the interpolation. Worst 3.03e-3 m on Linux x64, with burns at any date
    /// (1.20e-3 m with burns half a step off the grid, where an arc of 4 states every 60 s was 4.14 m off before the fix,
    /// 0.21 m at 5, 1.1e-2 m at 6); twice the worst.</summary>
    internal const double SpkAgainstProp2b = 6.1e-3;

    private static readonly Time Start = new(2026, 3, 1, 0, 0, 0, TimeScale.TDB);

    private readonly ITestOutputHelper _output;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("spk-1088-");

    public ShortArcSpkTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    public void Dispose()
    {
        try
        {
            _root.Delete(true);
        }
        catch (IOException)
        {
            // A file a failed test left loaded on Windows
        }
    }

    /// <summary>Three arcs of the same number of states on the grid of the file, before, between and after two burns: the
    /// first opens at the start of the window and the last closes at its end. Below 8 states each is filled.</summary>
    [Theory]
    [InlineData(60.0, 3)]
    [InlineData(60.0, 4)]
    [InlineData(60.0, 5)]
    [InlineData(60.0, 6)]
    [InlineData(60.0, 7)]
    [InlineData(60.0, 8)]
    [InlineData(60.0, 9)]
    [InlineData(30.0, 4)]
    [InlineData(30.0, 7)]
    [InlineData(30.0, 8)]
    public void ArcsOfAFewStates_AreTheMotion(double step, int states)
    {
        // Each burn half a step after a state of the grid: the first arc holds states - 1 of them and the state before the
        // burn, the second the states after and before the burns and states - 2 between them, the last the state after the
        // burn and states - 1, the end of the window the last of them
        var ends = new[] { 0.0, states - 1.5, 2.0 * states - 3.5, 3.0 * states - 5.0 }.Select(x => x * step).ToArray();
        Check(-(7100 + 10 * (int)step + states), step, ends, Enumerable.Repeat(states < 8 ? SpkArcs.FilledArcStates : states, 3).ToArray());
    }

    /// <summary>Burns at dates that no tick of the grid nor a double of the file holds exactly, one a little less than a
    /// tenth of a step from a state of the grid, which is dropped: the longest arcs of 4 states.</summary>
    [Theory]
    [InlineData(60.0, 204.1871235, 372.4542342, 780.0)]
    [InlineData(60.0, 185.3712345, 376.1123457, 600.0)]
    [InlineData(30.0, 130.502827, 253.6354499, 390.0)]
    [InlineData(30.0, 92.6871231, 188.0123457, 300.0)]
    [InlineData(120.0, 370.7123457, 752.1987653, 1200.0)]
    public void ArcsBetweenBurnsAtAnyDate_AreTheMotion(double step, double first, double second, double end)
    {
        Check(-(8100 + (int)first), step, [0.0, first, second, end], null);
    }

    /// <summary>A window that starts in UTC just before the leap second of 2016 and a burn just after it: the states of the
    /// filled arc are evenly spaced in elapsed time, none past the burn.</summary>
    [Theory]
    [InlineData(1.0, 4.5)]
    [InlineData(2.0, 6.5)]
    public void AcrossALeapSecond_TheFilledArcStopsAtTheBurn(double step, double burn)
    {
        var start = new Time(2016, 12, 31, 23, 59, 59, scale: TimeScale.UTC);
        var spacecraft = Build(-(8900 + (int)burn), start, out _);
        spacecraft.SetManeuvers(new DeltaVManeuver(start.ToTdb().AddSeconds(burn), new Vector3(0.0, 3.0, 4.0), DeltaVAxes.Icrf));
        var window = new Window(start, start.ToTdb().AddSeconds(60.0).ToUtc());
        var solution = spacecraft.Propagate(window, new PropagationOptions());
        var arc = spacecraft.KernelArcs(window, TimeSpan.FromSeconds(step))[0];
        Assert.Equal(SpkArcs.FilledArcStates, arc.Length);
        double span = (arc[^1].Epoch - arc[0].Epoch).TotalSeconds;
        Assert.Equal((solution.Maneuvers[0].Epoch - start).TotalSeconds, span, 6);
        for (int i = 0; i < arc.Length; i++)
        {
            Assert.Equal(span * i / (arc.Length - 1), (arc[i].Epoch - arc[0].Epoch).TotalSeconds, 6);
        }

        var file = new FileInfo(Path.Combine(_root.FullName, "leap.bsp"));
        spacecraft.WriteEphemeris(file, window, TimeSpan.FromSeconds(step));
        SpiceApi.Instance.LoadKernels(file);
        try
        {
            for (int i = 0; i < 200; i++)
            {
                var epoch = start.ToTdb().AddSeconds(span * (i + 0.5) / 200);
                var read = SpiceApi.Instance.ReadEphemeris(epoch, 399, spacecraft.NaifId, Frame.ICRF, Aberration.None);
                var expected = solution.GetStateVector(epoch);
                Assert.True((read.Position - expected.Position).Magnitude() <= SpkAgainstProp2b, $"{epoch}");
                Assert.True((read.Velocity - expected.Velocity).Magnitude() <= 0.01, $"{epoch}: the state of a burn of 5 m/s");
            }
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(file);
        }
    }

    // A circular LEO of 7000 km with an engine
    private static Spacecraft Build(int naifId, in Time start, out StateVector initial)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, start);
        double radius = 7.0e6, speed = System.Math.Sqrt(earth.GM / radius);
        initial = new StateVector(new Vector3(radius, 0.0, 0.0), new Vector3(0.0, 0.6 * speed, 0.8 * speed), earth, start, Frame.ICRF);
        var spacecraft = new Spacecraft(naifId, $"SHORT{-naifId}", 800.0, initial);
        spacecraft.AddEngine(new Engine("engine", 300.0, 50.0, spacecraft.AddFuelTank(new FuelTank("tank", 300.0, 200.0))));
        return spacecraft;
    }

    // Two burns of 5 m/s at ends[1] and ends[2], the window [ends[0], ends[3]] in seconds from Start: the SPK of each arc
    // against prop2b_c; lengths null when every arc is not of a known number of states
    private void Check(int naifId, double step, double[] ends, int[] lengths)
    {
        var spacecraft = Build(naifId, Start, out var initial);
        var deltaV = new[] { new Vector3(0.0, 3.0, 4.0), new Vector3(5.0, 0.0, 0.0) };
        spacecraft.SetManeuvers(new DeltaVManeuver(Start.AddSeconds(ends[1]), deltaV[0], DeltaVAxes.Icrf),
            new DeltaVManeuver(Start.AddSeconds(ends[2]), deltaV[1], DeltaVAxes.Icrf));
        var window = new Window(Start, Start.AddSeconds(ends[3]));
        var solution = spacecraft.Propagate(window, new PropagationOptions());
        Assert.Equal(2, solution.Maneuvers.Count);

        // The closed-form state at the start and just after each burn
        var bases = new[] { initial, null, null };
        for (int k = 0; k < 2; k++)
        {
            var before = TwoBody(bases[k], solution.Maneuvers[k].Epoch);
            bases[k + 1] = new StateVector(before.Position, before.Velocity + deltaV[k], initial.Observer, before.Epoch, Frame.ICRF);
        }

        var arcs = spacecraft.KernelArcs(window, TimeSpan.FromSeconds(step)).Select(x => x.Length).ToArray();
        if (lengths != null) Assert.Equal(lengths, arcs);
        else Assert.Equal(SpkArcs.FilledArcStates, arcs[1]);

        var file = new FileInfo(Path.Combine(_root.FullName, "short.bsp"));
        spacecraft.WriteEphemeris(file, window, TimeSpan.FromSeconds(step));
        SpiceApi.Instance.LoadKernels(file);
        try
        {
            var worst = new double[3];
            const int samples = 200;
            for (int k = 0; k < 3; k++)
            {
                for (int i = 0; i < samples; i++)
                {
                    var epoch = Start.AddSeconds(ends[k] + (ends[k + 1] - ends[k]) * (i + 0.5) / samples);
                    var read = SpiceApi.Instance.ReadEphemeris(epoch, 399, naifId, Frame.ICRF, Aberration.None);
                    worst[k] = System.Math.Max(worst[k], (read.Position - TwoBody(bases[k], epoch).Position).Magnitude());
                }
            }

            _output.WriteLine($"MEASURE #1088 SPK - prop2b, step {step} s, arcs of {string.Join(", ", arcs)} states, burns at {ends[1]:R} and {ends[2]:R} s: before {worst[0]:E2} m, between {worst[1]:E2} m, after {worst[2]:E2} m");
            Assert.True(worst.Max() <= SpkAgainstProp2b, $"SPK - prop2b {worst[0]:E2}, {worst[1]:E2}, {worst[2]:E2} m");
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(file);
        }
    }

    /// <summary>A window of a few steps without an impulse, inside a longer solution: one arc, filled below 8 states.</summary>
    [Theory]
    [InlineData(60.0, 2)]
    [InlineData(60.0, 3)]
    [InlineData(60.0, 4)]
    [InlineData(60.0, 5)]
    [InlineData(60.0, 6)]
    [InlineData(60.0, 7)]
    [InlineData(60.0, 8)]
    [InlineData(60.0, 9)]
    [InlineData(30.0, 3)]
    [InlineData(30.0, 8)]
    [InlineData(120.0, 3)]
    public void AWindowOfAFewStatesWithoutAnImpulse_IsTheMotion(double step, int states)
    {
        double length = (states - 1) * step;
        var spacecraft = Build(-(8500 + 10 * (int)step + states), Start, out var initial);
        spacecraft.Propagate(new Window(Start, Start.AddSeconds(length + 200.0)), new PropagationOptions());
        CheckWindow(spacecraft, initial, new Window(Start.AddSeconds(100.0), TimeSpan.FromSeconds(length)), step, states < 8 ? SpkArcs.FilledArcStates : states);
    }

    /// <summary>A window a little longer than 6 steps: 8 states, the last two so near that the file leaves one out (#858),
    /// which made it an arc of 7. The first is the window of a solution, in TDB, over a run of 6 steps given in UTC, some
    /// ticks longer than it (review of #1090).</summary>
    [Fact]
    public void AWindowALittleLongerThanSixSteps_IsTheMotion()
    {
        const double step = 120.0;
        var start = new Time(2026, 1, 1, 0, 0, 0, scale: TimeScale.UTC);
        var spacecraft = Build(-9401, start.ToTdb(), out var initial);
        var solution = spacecraft.Propagate(new Window(start, start.AddSeconds(6.0 * step)), new PropagationOptions());
        Assert.Equal(8, solution.Window.Sample(TimeSpan.FromSeconds(step), includeEnd: true).Count());
        CheckWindow(spacecraft, initial, solution.Window, step, SpkArcs.FilledArcStates);

        spacecraft = Build(-9402, Start, out initial);
        spacecraft.Propagate(new Window(Start, Start.AddSeconds(1000.0)), new PropagationOptions());
        CheckWindow(spacecraft, initial, new Window(Start, TimeSpan.FromSeconds(6.02 * step)), step, SpkArcs.FilledArcStates);
    }

    /// <summary>The same after a burn: the state after it, 6 states of the grid and the end of the window 2.4 s later.</summary>
    [Fact]
    public void AnArcWhoseEndIsNearTheGrid_IsTheMotion()
    {
        Check(-9403, 120.0, [0.0, 60.0, 300.0, 962.4], [16, 16, 16]);
    }

    // The SPK of a window without an impulse against prop2b_c from the initial state
    private void CheckWindow(Spacecraft spacecraft, StateVector initial, in Window window, double step, int length)
    {
        int naifId = spacecraft.NaifId;
        var arc = Assert.Single(spacecraft.KernelArcs(window, TimeSpan.FromSeconds(step)));
        Assert.Equal(length, arc.Length);

        var file = new FileInfo(Path.Combine(_root.FullName, "window.bsp"));
        spacecraft.WriteEphemeris(file, window, TimeSpan.FromSeconds(step));
        SpiceApi.Instance.LoadKernels(file);
        try
        {
            double worst = 0.0;
            const int samples = 200;
            for (int i = 0; i <= samples; i++)
            {
                var epoch = window.StartDate.AddSeconds(window.Length.TotalSeconds * i / samples);
                var read = SpiceApi.Instance.ReadEphemeris(epoch, 399, naifId, Frame.ICRF, Aberration.None);
                worst = System.Math.Max(worst, (read.Position - TwoBody(initial, epoch).Position).Magnitude());
            }

            _output.WriteLine($"MEASURE #1090 SPK - prop2b, step {step} s, a window of {window.Length.TotalSeconds:R} s, {length} states: {worst:E2} m");
            Assert.True(worst <= SpkAgainstProp2b, $"SPK - prop2b {worst:E2} m");
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(file);
        }
    }

    private static StateVector TwoBody(StateVector from, in Time epoch)
    {
        double seconds = PropagationTimeArgument.Tt.SecondsBetween(from.Epoch, epoch);
        var state = SpiceApi.Instance.Propagate2Bodies(from, TimeSpan.FromTicks((long)System.Math.Round(seconds * TimeSpan.TicksPerSecond)));
        return new StateVector(state.Position, state.Velocity, from.Observer, epoch, from.Frame);
    }
}
