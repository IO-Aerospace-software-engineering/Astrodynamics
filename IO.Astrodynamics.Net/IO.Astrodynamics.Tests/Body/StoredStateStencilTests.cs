// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Body;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The stencil of a read of the stored states (#742): of two states nearer each other than
/// <see cref="PropagatedEphemeris.StencilSpacingFraction"/> of the mean spacing of the 8 nearest, the one farther from the
/// epoch is left out of the read, the stored states staying as given. The reference is SGP4 (CSPICE <c>evsgp4_c</c>) at the
/// instant read, the states given to <c>Spacecraft.AddPropagatedStates</c> its own states, as in the measurement of the
/// issue; the reads without a near pair are compared bit for bit with the read of every state
/// (<see cref="Lagrange.InterpolateSorted"/> with a fraction of 0, the read before #742).
/// </summary>
public class StoredStateStencilTests
{
    private readonly ITestOutputHelper _output;

    public StoredStateStencilTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    // The ISS of #742: its SGP4 states every 60 s over one hour from the TDB epoch of the TLE
    private static readonly Tle Iss = new("ISS", "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
        "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

    private static readonly Time Start = Iss.Epoch.ToTdb();

    private static StateVector Sgp4(in Time epoch) => Iss.ToStateVector(epoch).ToFrame(Frame.ICRF).ToStateVector();

    private static StateVector[] Grid() => Enumerable.Range(0, 61).Select(i => Sgp4(Start.AddSeconds(60.0 * i))).ToArray();

    // A spacecraft that stores the given states, one window
    private static Spacecraft Storing(int naifId, IEnumerable<StateVector> states)
    {
        var all = states.OrderBy(x => x.Epoch).ToArray();
        var sc = new Spacecraft(naifId, $"STENCIL{-naifId}", 1000.0, all[0]);
        sc.AddPropagatedStates(all);
        return sc;
    }

    private static StateVector Read(Spacecraft sc, in Time epoch) =>
        sc.GetEphemeris(epoch, sc.PropagatedStates[0].Observer, Frame.ICRF, Aberration.None);

    private static void AssertSameState(StateVector expected, StateVector actual, string what)
    {
        Assert.True(expected.Position == actual.Position && expected.Velocity == actual.Velocity,
            $"{what}: {(actual.Position - expected.Position).Magnitude():E3} m, {(actual.Velocity - expected.Velocity).Magnitude():E3} m/s");
    }

    // Twice the worst of the reads against SGP4 of this class over Linux x64, Windows x64 and macOS arm64 alike (CI run
    // 46534531126, 2026-11-30), rounded up: 8.674e-4 m and 1.007e-6 m/s, the pair at the end, the read of the states
    // without the extra one; the interpolation of the 60 s grid and the rounding of the epochs of SGP4. Before #742,
    // 5.12e3 m with the extra state 11 ticks after the last, 1.01e1 m 100 µs after
    private const double EndPosition = 1.8e-3;
    private const double EndVelocity = 2.1e-6;

    /// <summary>
    /// The measured case of #742: the ISS's SGP4 states every 60 s over one hour, plus one 11 ticks, 100 µs or 1 s after the
    /// last. The extra state and the last one are nearer each other than a twentieth of the mean spacing: a read up to the
    /// last state leaves the extra one out, bit for bit the read of the states without it, within
    /// <see cref="EndPosition"/> of SGP4; a read between them extrapolates the 60 s grid over 1 s at most; a read at either
    /// returns that state.
    /// </summary>
    [Theory]
    [InlineData(-7421, 0.00000110)]
    [InlineData(-7422, 0.0001)]
    [InlineData(-7423, 1.0)]
    public void NearPairAtTheEnd_ReadsSgp4(int naifId, double delta)
    {
        var grid = Grid();
        var extra = Sgp4(Start.AddSeconds(3600.0 + delta));
        var sc = Storing(naifId, grid.Append(extra));
        var without = Storing(naifId - 10, grid);
        var arc = Assert.Single(sc.PropagatedArcs);
        Assert.Equal(62, arc.Length);

        double position = 0.0, velocity = 0.0;
        for (int s = 3510; s <= 3600; s++)
        {
            var epoch = Start.AddSeconds(s);
            var read = Read(sc, epoch);
            AssertSameState(Read(without, epoch), read, $"+{s} s");
            var sgp4 = Sgp4(epoch);
            position = System.Math.Max(position, (read.Position - sgp4.Position).Magnitude());
            velocity = System.Math.Max(velocity, (read.Velocity - sgp4.Velocity).Magnitude());
        }

        // Between the two states and at the extra one
        foreach (double q in new[] { 0.25, 0.5, 0.75 })
        {
            var epoch = grid[^1].Epoch.AddSeconds(q * delta);
            if (epoch == grid[^1].Epoch || epoch == extra.Epoch) continue;
            var read = Read(sc, epoch);
            var sgp4 = Sgp4(epoch);
            position = System.Math.Max(position, (read.Position - sgp4.Position).Magnitude());
            velocity = System.Math.Max(velocity, (read.Velocity - sgp4.Velocity).Magnitude());
        }

        AssertSameState(extra, Read(sc, extra.Epoch), "the extra state");
        AssertSameState(grid[^1], Read(sc, grid[^1].Epoch), "the last state of the grid");
        _output.WriteLine($"MEASURE #742 near pair at the end, {delta:E2} s: {position:E3} m, {velocity:E3} m/s");
        Assert.True(position <= EndPosition, $"{position:E3} m");
        Assert.True(velocity <= EndVelocity, $"{velocity:E3} m/s");
    }

    /// <summary>
    /// A state 5 s after the last, beyond a twentieth of the mean spacing (2.6 s): kept, as before #742, and the reads take it.
    /// </summary>
    [Fact]
    public void PairBeyondTheFraction_IsKept()
    {
        var grid = Grid();
        var extra = Sgp4(Start.AddSeconds(3605.0));
        var states = grid.Append(extra).ToArray();
        var sc = Storing(-7424, states);
        var arc = Assert.Single(sc.PropagatedArcs);
        double position = 0.0;
        for (int s = 3510; s <= 3605; s++)
        {
            var epoch = Start.AddSeconds(s);
            var read = Read(sc, epoch);
            AssertSameState(Lagrange.InterpolateSorted(arc, epoch), read, $"+{s} s");
            position = System.Math.Max(position, (read.Position - Sgp4(epoch).Position).Magnitude());
        }

        _output.WriteLine($"MEASURE #742 a state 5 s after the last, kept: {position:E3} m");
        Assert.True(position <= EndPosition, $"{position:E3} m");
    }

    /// <summary>
    /// A state 11 ticks after a state in the middle and after the first: the reads before the pair are those of the states
    /// without the extra one, the reads after it those of the states with the extra one in place of its pair, bit for bit; a
    /// read at either returns that state. Without the rule, 3.87e3
    /// and 1.51e3 m off SGP4 (Linux x64, 2026-11-30).
    /// </summary>
    [Theory]
    [InlineData(-7425, 1800.0)]
    [InlineData(-7426, 0.0)]
    public void NearPairInsideAndAtTheStart_ReadsSgp4(int naifId, double at)
    {
        var grid = Grid();
        var extra = Sgp4(Start.AddSeconds(at + 1.1e-6));
        var paired = grid.Single(x => x.Epoch == Start.AddSeconds(at));
        var sc = Storing(naifId, grid.Append(extra));
        var without = Storing(naifId - 10, grid);
        var instead = Storing(naifId - 20, grid.Where(x => x != paired).Append(extra));
        double position = 0.0;
        for (double s = System.Math.Max(0.0, at - 120.0); s <= at + 120.0; s += 1.0)
        {
            // Before the pair its first state is the nearer, after it the extra one
            var epoch = Start.AddSeconds(s);
            var read = Read(sc, epoch);
            AssertSameState(Read(s <= at ? without : instead, epoch), read, $"+{s} s");
            position = System.Math.Max(position, (read.Position - Sgp4(epoch).Position).Magnitude());
        }

        AssertSameState(extra, Read(sc, extra.Epoch), "the extra state");
        AssertSameState(paired, Read(sc, paired.Epoch), "its pair");
        var between = paired.Epoch.AddSeconds(5e-7);
        position = System.Math.Max(position, (Read(sc, between).Position - Sgp4(between).Position).Magnitude());
        _output.WriteLine($"MEASURE #742 near pair at +{at} s: {position:E3} m");
        Assert.True(position <= EndPosition, $"{position:E3} m");
    }

    /// <summary>Three states 1 tick apart at the end: both later ones left out of the reads before them.</summary>
    [Fact]
    public void Cluster_IsLeftOut()
    {
        var grid = Grid();
        var last = grid[^1].Epoch;
        var cluster = new[] { Sgp4(last.Add(TimeSpan.FromTicks(1))), Sgp4(last.Add(TimeSpan.FromTicks(2))) };
        var sc = Storing(-7427, grid.Concat(cluster));
        var without = Storing(-7437, grid);
        for (int s = 3510; s <= 3600; s++)
        {
            var epoch = Start.AddSeconds(s);
            AssertSameState(Read(without, epoch), Read(sc, epoch), $"+{s} s");
        }

        foreach (var state in cluster.Append(grid[^1]))
            AssertSameState(state, Read(sc, state.Epoch), $"the state at {state.Epoch}");
    }

    // A motion whose states are exact for an interpolating polynomial of degree 7 or less, and a marked copy of one of them
    private static readonly Time T0 = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
    private static readonly CelestialBody Earth = new(PlanetsAndMoons.Earth, Frame.ICRF, T0);

    private static StateVector Cubic(double t, double mark = 0.0) =>
        new(new Vector3(7.0e6 + 100.0 * t + 1e-3 * t * t * t + mark, -3.0e5 + 2.0 * t * t, 5.0 * t), new Vector3(100.0 + 3e-3 * t * t, 4.0 * t, 5.0),
            Earth, T0.AddSeconds(t), Frame.ICRF);

    /// <summary>
    /// Of a near pair the state farther from the epoch is left out, the nearer one read: a mark of 1 km on the later state
    /// of a pair 100 µs apart leaves the reads before the middle of the pair as without it, bit for bit, the reads after it as
    /// without its pair, and the read at the marked state returns it; on a tie of the distances
    /// the earlier state is taken, as the former sort took it. An arc that the skipped states leave with fewer than 8
    /// states reads the ones left.
    /// </summary>
    [Fact]
    public void FartherStateOfThePair_IsLeftOut()
    {
        var grid = Enumerable.Range(0, 20).Select(i => Cubic(10.0 * i)).ToList();
        var marked = Cubic(100.0 + 1e-4, 1000.0);
        var arc = grid.Append(marked).OrderBy(x => x.Epoch).ToArray();
        var without = grid.ToArray();
        double f = PropagatedEphemeris.StencilSpacingFraction;
        var withoutPair = grid.Where(x => x.Epoch != T0.AddSeconds(100.0)).Append(marked).OrderBy(x => x.Epoch).ToArray();
        foreach (double s in new[] { 80.0, 95.0, 99.9, 100.0, 100.00004, 100.00006, 105.0, 130.0, 199.0, 205.0 })
        {
            // Before the middle of the pair the marked state is the farther one, after it the nearer
            var epoch = T0.AddSeconds(s);
            var expected = s < 100.00005 ? without : withoutPair;
            AssertSameState(Lagrange.InterpolateSorted(expected, epoch, 8, f), Lagrange.InterpolateSorted(arc, epoch, 8, f), $"+{s} s");
        }

        AssertSameState(marked, Lagrange.InterpolateSorted(arc, marked.Epoch, 8, f), "the marked state");

        // Halfway between the pair the distances tie: the earlier taken, the marked one left out
        var halfway = T0.AddSeconds(100.0).Add(TimeSpan.FromTicks(500));
        AssertSameState(Lagrange.InterpolateSorted(without, halfway, 8, f), Lagrange.InterpolateSorted(arc, halfway, 8, f), "halfway");

        // The marked state nearer the epoch than its pair: it is read, its pair left out
        var nearMarked = marked.Epoch.Add(TimeSpan.FromTicks(1));
        AssertSameState(Lagrange.InterpolateSorted(withoutPair, nearMarked, 8, f), Lagrange.InterpolateSorted(arc, nearMarked, 8, f), "beside the marked state");

        // Three states, two of them a tick apart: the read of the two others, linear
        var three = new[] { Cubic(0.0), Cubic(10.0), Cubic(10.0000001, 1000.0) };
        var read = Lagrange.InterpolateSorted(three, T0.AddSeconds(5.0), 8, f);
        AssertSameState(Lagrange.InterpolateSorted(three.Take(2).ToArray(), T0.AddSeconds(5.0)), read, "three states");

        // With a fraction of 0, every state read, as before #742
        var all = Lagrange.InterpolateSorted(arc, T0.AddSeconds(95.0), 8, 0.0);
        Assert.True((all.Position - Lagrange.InterpolateSorted(arc, T0.AddSeconds(95.0), 8, f).Position).Magnitude() > 1.0);
    }

    // Reads of an arc whose consecutive states are never nearer than the fraction allows: the epochs of the states, the
    // midpoints, a microsecond and a third of the gap on each side of each state, and half a second outside the arc
    private static int AssertUnchanged(StateVector[] arc, string what)
    {
        var epochs = new List<Time>();
        for (int i = 0; i < arc.Length; i++)
        {
            epochs.Add(arc[i].Epoch);
            epochs.Add(arc[i].Epoch.AddSeconds(1e-6));
            epochs.Add(arc[i].Epoch.AddSeconds(-1e-6));
            if (i + 1 < arc.Length)
            {
                var gap = arc[i + 1].Epoch - arc[i].Epoch;
                epochs.Add(arc[i].Epoch + gap / 2);
                epochs.Add(arc[i].Epoch + gap / 3);
                epochs.Add(arc[i + 1].Epoch - gap / 3);
            }
        }

        epochs.Add(arc[0].Epoch.AddSeconds(-0.5));
        epochs.Add(arc[^1].Epoch.AddSeconds(0.5));
        foreach (var epoch in epochs)
        {
            AssertSameState(Lagrange.InterpolateSorted(arc, epoch), Lagrange.InterpolateSorted(arc, epoch, 8, PropagatedEphemeris.StencilSpacingFraction),
                $"{what} at {epoch}");
        }

        return epochs.Count;
    }

    // The ArcRun cases whose outputs come nearest to an impulse or to each other: an impulse 1 s from an output at 10 s
    // outputs (kept, a tenth of the step), 0.1 s from one (dropped), filled arcs, the chain of four on both paths, SSB mode
    // and a lunar orbit
    public static IEnumerable<object[]> ArcCases() => new[]
    {
        "Timed-1|RK78|10|Propagate|ICRF|Earth", "Timed+1|RK78|10|Propagate|ICRF|Earth", "Timed-0.1|RK78|10|Propagate|ICRF|Earth",
        "Timed+0.000003|RK78|60|Propagate|ICRF|Earth", "CombinedLate|RK78|60|Propagate|ICRF|Earth", "CombinedLate|VVd|60|Propagate|ICRF|Earth",
        "Chain4|RK78|60|Propagate|ICRF|Earth", "Chain4|VVd|10|Scenario|ICRF|Earth", "Apogee|VV|10|Propagate|ICRF|SSB",
        "Apogee|RK78|10|Propagate|ICRF|Moon", "Apogee|VVd|10|Propagate|ECLIPJ2000|2026"
    }.Select(x => new object[] { x });

    /// <summary>
    /// The arcs of propagations with impulses, on every path of <see cref="PropagatedArcsTests"/> that puts states nearest
    /// to each other: every read bit for bit the read of every state.
    /// </summary>
    [Theory]
    [MemberData(nameof(ArcCases))]
    public void PropagatedArcs_ReadBitForBit(string key)
    {
        int index = Array.IndexOf(PropagatedArcsTests.AllCases, key);
        Assert.True(index >= 0, key);
        using var run = PropagatedArcsTests.ArcRun.Run(-(7500 + index), key, false);
        int reads = 0;
        foreach (var arc in run.Spacecraft.PropagatedArcs) reads += AssertUnchanged(arc, key);
        Assert.True(run.Spacecraft.PropagatedArcs.Count >= 2, key);
        _output.WriteLine($"{key}: {run.Spacecraft.PropagatedArcs.Count} arcs, {reads} reads");
    }

    /// <summary>
    /// The samples of <c>TlePropagator</c> and the outputs of a propagation whose window ends a tenth of the step after a grid
    /// point (the shortest last step) or 1.05 step after the one before (the longest), and two windows given to
    /// <c>AddPropagatedStates</c> that a third one joins: every read bit for bit the read of every state.
    /// </summary>
    [Fact]
    public void SamplesOutputsAndAddedWindows_ReadBitForBit()
    {
        var step = TimeSpan.FromSeconds(60.0);
        int id = -7600;
        foreach (double length in new[] { 606.0, 663.0, 3600.0 })
        {
            var window = new Window(Start, Start.AddSeconds(length));
            var sampled = new Spacecraft(id--, $"STENCILTLE{length}", 1000.0, Iss);
            // The samples of TlePropagator, which it stores nothing of since #955, given as tables
            var propagator = new TlePropagator(window, sampled, step);
            var samples = propagator.Propagate();
            sampled.AddPropagatedStates(propagator.SampleEpochs.Select(epoch => samples.GetStateVector(epoch)).ToArray());
            AssertUnchanged(Assert.Single(sampled.PropagatedArcs), $"TlePropagator {length} s");

            var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start);
            var orbit = new KeplerianElements(6778137.0, 0.001, 0.9, 0.4, 1.1, 0.3, earth, Start, Frame.ICRF).ToStateVector();
            var propagated = new Spacecraft(id--, $"STENCILRK{length}", 1000.0, orbit);
            propagated.Propagate(window, new PropagationOptions { OutputStep = step, ThirdBodies = [earth] });
            AssertUnchanged(Assert.Single(propagated.PropagatedArcs), $"RK7(8) {length} s");
            var vv = new Spacecraft(id--, $"STENCILVV{length}", 1000.0, orbit);
            vv.Propagate(window, new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(7.0) }, OutputStep = step, ThirdBodies = [earth] });
            AssertUnchanged(Assert.Single(vv.PropagatedArcs), $"Velocity-Verlet {length} s");
        }

        // Two windows apart, then a third over the gap with a step of 15 s, which merges them into one arc: 60 s states beside
        // 15 s states, a fourth of the spacing, not near
        var added = new Spacecraft(id, "STENCILADDED", 1000.0, Sgp4(Start));
        added.AddPropagatedStates(Enumerable.Range(0, 11).Select(i => Sgp4(Start.AddSeconds(60.0 * i))).ToArray());
        added.AddPropagatedStates(Enumerable.Range(0, 11).Select(i => Sgp4(Start.AddSeconds(1200.0 + 60.0 * i))).ToArray());
        Assert.Equal(2, added.PropagatedArcs.Count);
        foreach (var arc in added.PropagatedArcs) AssertUnchanged(arc, "an added window");
        added.AddPropagatedStates(Enumerable.Range(0, 41).Select(i => Sgp4(Start.AddSeconds(600.0 + 15.0 * i))).ToArray());
        AssertUnchanged(Assert.Single(added.PropagatedArcs), "the added windows merged");
    }

    /// <summary>
    /// States at random steps of 0.5 to 10 s (those of <c>PropagatedEphemerisTests.InterpolateSorted_IsTheFormerSortToTheBit</c>),
    /// never nearer than a twentieth of the mean spacing of 8 of them: every read bit for bit the read of every state.
    /// </summary>
    [Fact]
    public void RandomSteps_ReadBitForBit()
    {
        var random = new Random(742);
        double t = 0.0;
        var states = new List<StateVector>();
        for (int i = 0; i < 300; i++)
        {
            t += 0.5 + 9.5 * random.NextDouble();
            states.Add(Cubic(t));
        }

        AssertUnchanged(states.ToArray(), "random steps");
    }
}
