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
/// is read by <c>spkez_c</c>.
/// </summary>
public sealed class ShortArcSpkTests : IDisposable
{
    /// <summary>The SPK against <c>prop2b_c</c>, m: the resolution of the epochs of the file, a double of 1.2e-7 s at
    /// 8.3e8 s, 0.9 mm at 7.6 km/s, and that of the labels, 1e-7 s, 0.8 mm. Worst 1.20e-3 m on Linux x64 (before the fix
    /// 4.14 m at 4 states every 60 s, 0.21 m at 5, 1.1e-2 m at 6); twice the worst.</summary>
    internal const double SpkAgainstProp2b = 2.4e-3;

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
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start);
        double radius = 7.0e6, speed = System.Math.Sqrt(earth.GM / radius);
        var initial = new StateVector(new Vector3(radius, 0.0, 0.0), new Vector3(0.0, 0.6 * speed, 0.8 * speed), earth, Start, Frame.ICRF);
        int naifId = -(7100 + 10 * (int)step + states);
        var spacecraft = new Spacecraft(naifId, $"SHORT{-naifId}", 800.0, initial);
        spacecraft.AddEngine(new Engine("engine", 300.0, 50.0, spacecraft.AddFuelTank(new FuelTank("tank", 300.0, 200.0))));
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
            bases[k + 1] = new StateVector(before.Position, before.Velocity + deltaV[k], earth, before.Epoch, Frame.ICRF);
        }

        Assert.Equal(Enumerable.Repeat(states < 8 ? SpkArcs.FilledArcStates : states, 3), spacecraft.KernelArcs(window, TimeSpan.FromSeconds(step)).Select(x => x.Length));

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

            _output.WriteLine($"MEASURE #1088 SPK - prop2b, step {step} s, arcs of {states} states: before {worst[0]:E2} m, between {worst[1]:E2} m, after {worst[2]:E2} m");
            Assert.True(worst.Max() <= SpkAgainstProp2b, $"SPK - prop2b {worst[0]:E2}, {worst[1]:E2}, {worst[2]:E2} m");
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
