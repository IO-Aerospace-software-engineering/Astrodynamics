// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.DataProvider;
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
/// The balanced stencil of a read of the stored states (#861, decided by S. Guillet, 2026-12-05): a read strictly inside an
/// arc whose stencil amplifies the errors of its states by more than <see cref="PropagatedEphemeris.StencilLebesgueBound"/>
/// (its Lebesgue function, Σ|ℓᵢ|) reads 4 states on each side of its epoch, spaced as their distance to it. The reference is
/// SGP4 (CSPICE <c>evsgp4_c</c>) at the instant read, the states given to <c>Spacecraft.AddPropagatedStates</c> its own
/// states, as in the measurement of the issue, or the two-body closed form (<see cref="KeplerianElements"/>) of a GTO from
/// its perigee; the reads the rule leaves as they were are compared bit for bit with the read without it
/// (<see cref="Lagrange.InterpolateSorted"/> without a bound, the read of #859), and the rule itself with an independent
/// implementation of its statement (<see cref="Reference"/>).
/// </summary>
public class StoredStateBalanceTests
{
    private readonly ITestOutputHelper _output;

    public StoredStateBalanceTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    // The ISS of #742: its SGP4 states from the TDB epoch of the TLE
    private static readonly Tle Iss = new("ISS", "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
        "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

    private static readonly Time Start = Iss.Epoch.ToTdb();

    private static StateVector Sgp4(Time epoch) => Iss.ToStateVector(epoch).ToFrame(Frame.ICRF).ToStateVector();

    // A GTO from its perigee (a = 24 400 km, e = 0.73), where the truncation of a 60 s grid dominates near the perigee
    private static readonly CelestialBody Earth = new(PlanetsAndMoons.Earth, Frame.ICRF, Start);
    private static readonly KeplerianElements Gto = new(24.4e6, 0.73, 0.1, 0.4, 1.1, 0.0, Earth, Start, Frame.ICRF);

    private static StateVector TwoBody(Time epoch) => Gto.AtEpoch(epoch).ToStateVector();

    private const double F = PropagatedEphemeris.StencilSpacingFraction;
    private const double Bound = PropagatedEphemeris.StencilLebesgueBound;

    // The thresholds: twice the worst of the reads of each test against its reference over Linux x64, Windows x64 and
    // macOS arm64, rounded up, the three alike to four digits (CI run 47630878195, 2026-12-06): the windows every 0.1 s
    // and their clusters 8.083e-3 m and 9.101e-6 m/s (the MemoryDataProvider 8.047e-3 m), the mixed steps 9.200e-3 m and
    // 1.038e-5 m/s, the 20 random configurations 1.948e-2 m and 3.935e-5 m/s. The windows every 2, 1 and 0.5 s read the
    // floor of the 60 s grid, 8.646e-4 m and 9.749e-7 m/s, within the bounds of #742 for that grid (StoredStateStencilTests:
    // twice 8.674e-4 m and 1.007e-6 m/s over the three platforms, 1.8e-3 m and 2.1e-6 m/s)
    private const double FloorPosition = 1.8e-3;
    private const double FloorVelocity = 2.1e-6;
    private const double DensePosition = 1.7e-2;
    private const double DenseVelocity = 1.9e-5;
    private const double MixedPosition = 1.9e-2;
    private const double MixedVelocity = 2.1e-5;
    private const double RandomPosition = 3.9e-2;
    private const double RandomVelocity = 7.9e-5;

    // ------------------------------------------------------------------------------------------------ arcs

    private static Time At(double seconds, long ticks = 0) => Start.AddSeconds(seconds).Add(TimeSpan.FromTicks(ticks));

    private static IEnumerable<Time> Grid(double from, double to, double step)
    {
        int n = (int)System.Math.Round((to - from) / step);
        for (int i = 0; i <= n; i++) yield return At(from + i * step);
    }

    private static StateVector[] Arc(IEnumerable<Time> epochs, Func<Time, StateVector> motion) =>
        epochs.Distinct(Time.ExactComparer).OrderBy(x => x).Select(motion).ToArray();

    // The ISS every 60 s over 2 h plus a window over [from, from + 60] s at the given step
    private static IEnumerable<Time> DenseWindow(double step, double from = 3600.0) => Grid(0, 7200, 60).Concat(Grid(from, from + 60, step));

    // A spacecraft that stores the given states, one window, one arc
    private static Spacecraft Storing(int naifId, StateVector[] states)
    {
        var sc = new Spacecraft(naifId, $"BALANCE{-naifId}", 1000.0, states[0]);
        sc.AddPropagatedStates(states);
        Assert.Single(sc.PropagatedArcs);
        return sc;
    }

    private static StateVector Read(Spacecraft sc, in Time epoch) =>
        sc.GetEphemeris(epoch, sc.PropagatedStates[0].Observer, Frame.ICRF, Aberration.None);

    // The reads of an arc: every second, the quarters of every interval and a microsecond on each side of each state
    private static List<Time> Reads(StateVector[] arc)
    {
        var reads = new List<Time>();
        double span = (arc[^1].Epoch - arc[0].Epoch).TotalSeconds;
        for (double s = 0.0; s <= span; s += 1.0) reads.Add(arc[0].Epoch.AddSeconds(s));
        for (int i = 0; i + 1 < arc.Length; i++)
        {
            var gap = arc[i + 1].Epoch - arc[i].Epoch;
            reads.Add(arc[i].Epoch.AddSeconds(1e-6));
            reads.Add(arc[i + 1].Epoch.AddSeconds(-1e-6));
            reads.Add(arc[i].Epoch + gap / 4);
            reads.Add(arc[i].Epoch + gap / 2);
            reads.Add(arc[i + 1].Epoch - gap / 4);
        }

        return reads;
    }

    private static void AssertSameState(StateVector expected, StateVector actual, string what)
    {
        Assert.True(expected.Position == actual.Position && expected.Velocity == actual.Velocity,
            $"{what}: {(actual.Position - expected.Position).Magnitude():E3} m, {(actual.Velocity - expected.Velocity).Magnitude():E3} m/s");
    }

    // The worst reads of the spacecraft against the reference, and of the read without the rule; the reads that changed
    private (double Position, double Velocity, double Before, int Changed) Measure(Spacecraft sc, StateVector[] arc, IEnumerable<Time> reads,
        Func<Time, StateVector> motion)
    {
        double position = 0.0, velocity = 0.0, before = 0.0;
        int changed = 0;
        foreach (var epoch in reads)
        {
            var read = Read(sc, epoch);
            var former = Lagrange.InterpolateSorted(arc, epoch, 8, F);
            if (read.Position != former.Position || read.Velocity != former.Velocity) changed++;
            var reference = motion(epoch);
            position = System.Math.Max(position, (read.Position - reference.Position).Magnitude());
            velocity = System.Math.Max(velocity, (read.Velocity - reference.Velocity).Magnitude());
            before = System.Math.Max(before, (former.Position - reference.Position).Magnitude());
        }

        return (position, velocity, before, changed);
    }

    // ------------------------------------------------------------------------------------------------ accuracy

    /// <summary>
    /// The case of the issue: the ISS's SGP4 states every 60 s over 2 h, plus a window over [3600, 3660] s every 2, 1, 0.5
    /// or 0.1 s, given to <c>AddPropagatedStates</c> (one arc). Read every second and at the quarters of every interval:
    /// within the floor of the 60 s grid at 2, 1 and 0.5 s, within <see cref="DensePosition"/> at 0.1 s. Before #861,
    /// 0.444 m, 12.5 m, 4.83e3 m and 5.07e11 m (Linux x64, 2026-12-05).
    /// </summary>
    [Theory]
    [InlineData(-86111, 2.0)]
    [InlineData(-86112, 1.0)]
    [InlineData(-86113, 0.5)]
    [InlineData(-86114, 0.1)]
    public void ReadBesideADenseWindow_ReadsSgp4(int naifId, double step)
    {
        var arc = Arc(DenseWindow(step), Sgp4);
        var sc = Storing(naifId, arc);

        var (position, velocity, before, changed) = Measure(sc, arc, Reads(arc), Sgp4);

        _output.WriteLine($"MEASURE #861 window every {step} s: {position:E3} m, {velocity:E3} m/s ({before:E3} m without the rule, {changed} reads changed)");
        Assert.True(changed > 0, "the rule did not fire");
        bool floor = step >= 0.5;
        Assert.True(position <= (floor ? FloorPosition : DensePosition), $"{position:E3} m");
        Assert.True(velocity <= (floor ? FloorVelocity : DenseVelocity), $"{velocity:E3} m/s");
    }

    /// <summary>
    /// The hole of the triage's rule: states 1 tick apart beside the dense window, which #742 thins to one node, on either
    /// side of it, at its first state and at the end of the arc with the window there. Within <see cref="DensePosition"/>
    /// of SGP4; before #861 up to 5.07e11 m, and 1.38e3 m with a count of the sides of the 8 nearest.
    /// </summary>
    [Theory]
    [InlineData(-86121, 0.1, 3540.0, 3, false)]
    [InlineData(-86122, 0.1, 3540.0, 2, false)]
    [InlineData(-86123, 0.1, 3540.0, 4, false)]
    [InlineData(-86124, 0.1, 3600.0, 3, false)]
    [InlineData(-86125, 0.1, 3720.0, 3, false)]
    [InlineData(-86126, 0.5, 3540.0, 3, false)]
    [InlineData(-86127, 0.1, 7080.0, 3, true)]
    public void ClustersBesideADenseWindow_ReadSgp4(int naifId, double step, double clusterAt, int states, bool windowAtTheEnd)
    {
        var epochs = DenseWindow(step, windowAtTheEnd ? 7140.0 : 3600.0).Concat(Enumerable.Range(1, states - 1).Select(i => At(clusterAt, i)));
        var arc = Arc(epochs, Sgp4);
        var sc = Storing(naifId, arc);

        var (position, velocity, before, _) = Measure(sc, arc, Reads(arc), Sgp4);

        _output.WriteLine($"MEASURE #861 {states} states 1 tick apart at {clusterAt} s, window every {step} s: {position:E3} m, {velocity:E3} m/s ({before:E3} m without the rule)");
        Assert.True(position <= DensePosition, $"{position:E3} m");
        Assert.True(velocity <= DenseVelocity, $"{velocity:E3} m/s");
    }

    public static IEnumerable<object[]> MixedStepCases() => new[]
    {
        new object[] { -86131, "nested" }, new object[] { -86132, "staircase" }, new object[] { -86133, "alternating" },
        new object[] { -86134, "random 0.5 to 10 s" }, new object[] { -86135, "random 1 to 60 s" }
    };

    private static IEnumerable<Time> MixedSteps(string name)
    {
        switch (name)
        {
            case "nested":
                return Grid(0, 7200, 60).Concat(Grid(3600, 3660, 2)).Concat(Grid(3620, 3630, 0.1));
            case "staircase":
                return Grid(0, 3600, 60).Concat(Grid(3600, 3700, 10)).Concat(Grid(3700, 3720, 1)).Concat(Grid(3720, 3725, 0.1)).Concat(Grid(3780, 7200, 60));
            case "alternating":
                return Grid(0, 7200, 60).Concat(Grid(1200, 1500, 15)).Concat(Grid(3000, 3300, 5)).Concat(Grid(4800, 5100, 1));
            default:
            {
                // The steps of RandomSteps_ReadBitForBit (#742's seed): 0.5 to 10 s, or 1 to 60 s, over 2 h
                var random = new Random(742);
                bool wide = name.Contains("60");
                var epochs = new List<Time>();
                for (double t = 0.0; t < 7200.0; t += wide ? 1.0 + 59.0 * random.NextDouble() : 0.5 + 9.5 * random.NextDouble())
                    epochs.Add(At(t));
                return epochs;
            }
        }
    }

    /// <summary>
    /// Arcs of mixed steps: a 0.1 s window nested in a 2 s window in the 60 s grid, a staircase of 60, 10, 1 and 0.1 s, windows
    /// of 15, 5 and 1 s apart, and random steps of 0.5 to 10 s and of 1 to 60 s. Within <see cref="MixedPosition"/> of SGP4;
    /// before #861 60.7 m, 3.12e11 m, 14.2 m, 8.03e-2 m and 0.498 m.
    /// </summary>
    [Theory]
    [MemberData(nameof(MixedStepCases))]
    public void MixedSteps_ReadSgp4(int naifId, string name)
    {
        var arc = Arc(MixedSteps(name), Sgp4);
        var sc = Storing(naifId, arc);

        var (position, velocity, before, changed) = Measure(sc, arc, Reads(arc), Sgp4);

        _output.WriteLine($"MEASURE #861 {name}: {position:E3} m, {velocity:E3} m/s ({before:E3} m without the rule, {changed} reads changed)");
        Assert.True(position <= MixedPosition, $"{position:E3} m");
        Assert.True(velocity <= MixedVelocity, $"{velocity:E3} m/s");
        Assert.True(position <= before, $"{position:E3} m against {before:E3} m without the rule");
    }

    /// <summary>
    /// Random configurations: a grid of 30, 60 or 120 s over 2 h, one to three windows of a step h/10^0.5 to h/10^3 and of 5
    /// to 120 s, zero to three clusters of 2 to 4 states 1 to 11 ticks apart, read at 3000 random epochs (20 of the 160
    /// configurations of the design, whose worst read 2.11e-2 m and 3.94e-5 m/s on Linux; before #861, 5.03e12 m). Within
    /// <see cref="RandomPosition"/> of SGP4, never worse than the read without the rule.
    /// </summary>
    [Fact]
    public void RandomConfigurations_ReadSgp4()
    {
        double worstPosition = 0.0, worstVelocity = 0.0;
        for (int c = 0; c < 20; c++)
        {
            int seed = 861000 + 8 * c;
            var random = new Random(seed);
            double h = new[] { 30.0, 60.0, 120.0 }[random.Next(3)];
            var epochs = Grid(0, 7200, h).ToList();
            int windows = 1 + random.Next(3);
            for (int w = 0; w < windows; w++)
            {
                double step = System.Math.Max(1e-4, System.Math.Round(h / System.Math.Pow(10, 0.5 + 2.5 * random.NextDouble()) * 1e4) / 1e4);
                double length = System.Math.Min(5 + 115 * random.NextDouble(), 400 * step);
                double from = System.Math.Round(random.NextDouble() * (7200 - length) * 10) / 10;
                epochs.AddRange(Grid(from, from + length, step));
            }

            var sorted = epochs.Distinct(Time.ExactComparer).OrderBy(x => x).ToList();
            int clusters = random.Next(4);
            for (int k = 0; k < clusters; k++)
            {
                var at = sorted[random.Next(sorted.Count)];
                int states = 2 + random.Next(3);
                long spacing = 1 + random.Next(11);
                for (int i = 1; i < states; i++) epochs.Add(at.Add(TimeSpan.FromTicks(spacing * i)));
            }

            var arc = Arc(epochs, Sgp4);
            var sc = Storing(-86140 - c, arc);
            double span = (arc[^1].Epoch - arc[0].Epoch).TotalSeconds;
            var reads = Enumerable.Range(0, 3000).Select(_ => arc[0].Epoch.AddSeconds(random.NextDouble() * span)).ToArray();

            var (position, velocity, before, _) = Measure(sc, arc, reads, Sgp4);

            _output.WriteLine($"MEASURE #861 random configuration {seed} (h {h} s, {windows} windows, {clusters} clusters): {position:E3} m, {velocity:E3} m/s ({before:E3} m without the rule)");
            Assert.True(position <= before, $"{seed}: {position:E3} m against {before:E3} m without the rule");
            worstPosition = System.Math.Max(worstPosition, position);
            worstVelocity = System.Math.Max(worstVelocity, velocity);
        }

        _output.WriteLine($"MEASURE #861 random configurations: {worstPosition:E3} m, {worstVelocity:E3} m/s");
        Assert.True(worstPosition <= RandomPosition, $"{worstPosition:E3} m");
        Assert.True(worstVelocity <= RandomVelocity, $"{worstVelocity:E3} m/s");
    }

    /// <summary>
    /// The GTO every 60 s from its perigee, where the truncation of the grid dominates (6.7e-2 m), with the dense windows of
    /// the issue at 3600 s, at the start (the perigee) and at the end, nested and in a staircase: each configuration's worst
    /// read against the two-body closed form is at most that of the read without the rule (the design's 58 configurations:
    /// none worse).
    /// </summary>
    [Theory]
    [InlineData(-86161, 0.1, 3600.0)]
    [InlineData(-86162, 0.5, 3600.0)]
    [InlineData(-86163, 2.0, 3600.0)]
    [InlineData(-86164, 0.1, 0.0)]
    [InlineData(-86165, 1.0, 0.0)]
    [InlineData(-86166, 2.0, 0.0)]
    [InlineData(-86167, 0.5, 7140.0)]
    public void TwoBody_NeverWorseThanWithoutTheRule(int naifId, double step, double from)
    {
        var arc = Arc(DenseWindow(step, from), TwoBody);
        var sc = Storing(naifId, arc);

        var (position, _, before, _) = Measure(sc, arc, Reads(arc), TwoBody);

        _output.WriteLine($"MEASURE #861 GTO window every {step} s at {from} s: {position:E3} m ({before:E3} m without the rule)");
        Assert.True(position <= before, $"{position:E3} m against {before:E3} m without the rule");
    }

    /// <summary>
    /// A <see cref="MemoryDataProvider"/> holding the states of the issue's 0.1 s case reads as the spacecraft that stores
    /// them, bit for bit (#859's read, with the rule of #861).
    /// </summary>
    [Fact]
    public void MemoryDataProvider_ReadsAsTheSpacecraft()
    {
        var arc = Arc(DenseWindow(0.1), Sgp4);
        var sc = Storing(-86170, arc);
        var provider = new MemoryDataProvider();
        foreach (var state in arc) provider.AddStateVector(-86170, state.Epoch, state);
        var barycenter = new Barycenter(0);
        double position = 0.0;
        foreach (var epoch in Reads(arc).Where(x => x > At(3300) && x < At(3960)))
        {
            var read = provider.GetEphemeris(epoch, sc, barycenter, Frame.ICRF, Aberration.None);
            AssertSameState(Read(sc, epoch), read, $"{epoch}");
            position = System.Math.Max(position, (read.Position - Sgp4(epoch).Position).Magnitude());
        }

        _output.WriteLine($"MEASURE #861 MemoryDataProvider, window every 0.1 s: {position:E3} m");
        Assert.True(position <= DensePosition, $"{position:E3} m");
    }

    // ------------------------------------------------------------------------------------------------ bit for bit

    // The reads of the sweeps: every state, a microsecond on each side, the middle and the thirds of every interval
    private static IEnumerable<Time> SweepReads(StateVector[] arc)
    {
        for (int i = 0; i < arc.Length; i++)
        {
            yield return arc[i].Epoch;
            yield return arc[i].Epoch.AddSeconds(1e-6);
            yield return arc[i].Epoch.AddSeconds(-1e-6);
            if (i + 1 < arc.Length)
            {
                var gap = arc[i + 1].Epoch - arc[i].Epoch;
                yield return arc[i].Epoch + gap / 2;
                yield return arc[i].Epoch + gap / 3;
                yield return arc[i + 1].Epoch - gap / 3;
            }
        }
    }

    // Every read of the arc the same with half the bound as without the rule, and so with the bound: the rule does not fire
    // there, with a margin of 2
    private static int AssertUnchangedAtHalfTheBound(StateVector[] arc, string what)
    {
        int reads = 0;
        foreach (var epoch in SweepReads(arc))
        {
            AssertSameState(Lagrange.InterpolateSorted(arc, epoch, 8, F), Lagrange.InterpolateSorted(arc, epoch, 8, F, Bound / 2), $"{what} at {epoch}");
            reads++;
        }

        return reads;
    }

    /// <summary>
    /// The arcs of propagations with impulses (the cases of <see cref="StoredStateStencilTests.ArcCases"/>: outputs 0.1 to 1 s
    /// from an impulse, filled arcs, the chain of four on both paths, SSB mode, a lunar orbit, another frame), the samples
    /// of <c>TlePropagator</c> and the outputs of RK7(8) and Velocity-Verlet over windows whose last step is the shortest and
    /// the longest: every read with half the bound is the read without the rule, bit for bit. Their stencils amplify the
    /// errors of their states by 8.55 at most (the design's sweep of 6.1e6 reads), a quarter of the bound.
    /// </summary>
    [Theory]
    [MemberData(nameof(StoredStateStencilTests.ArcCases), MemberType = typeof(StoredStateStencilTests))]
    public void PropagatedArcs_Unchanged(string key)
    {
        int index = Array.IndexOf(PropagatedArcsTests.AllCases, key);
        Assert.True(index >= 0, key);
        using var run = PropagatedArcsTests.ArcRun.Run(-(86200 + index), key, false);
        int reads = 0;
        foreach (var arc in run.Spacecraft.PropagatedArcs) reads += AssertUnchangedAtHalfTheBound(arc, key);
        _output.WriteLine($"{key}: {run.Spacecraft.PropagatedArcs.Count} arcs, {reads} reads");
    }

    /// <summary>The samples of <c>TlePropagator</c> and the outputs of RK7(8) and Velocity-Verlet, as above.</summary>
    [Fact]
    public void SamplesAndOutputs_Unchanged()
    {
        var step = TimeSpan.FromSeconds(60.0);
        int id = -86300;
        foreach (double length in new[] { 606.0, 663.0, 3600.0 })
        {
            var window = new Window(Start, Start.AddSeconds(length));
            // The samples of TlePropagator, which it stores nothing of since #955, given as tables
            var sampled = new Spacecraft(id--, $"BALANCETLE{length}", 1000.0, Iss);
            var samples = new TlePropagator(window, sampled, step).Propagate();
            var segment = samples.Segments[0];
            sampled.AddPropagatedStates(segment.Steps
                .Select(s => new StateVector(s.StartPosition, s.StartVelocity, samples.Observer, segment.BaseEpoch.AddSeconds(s.CumulativeTime), samples.Frame))
                .Append(new StateVector(segment.Steps[^1].EndPosition, segment.Steps[^1].EndVelocity, samples.Observer, window.EndDate.ToTdb(), samples.Frame))
                .ToArray());
            AssertUnchangedAtHalfTheBound(Assert.Single(sampled.PropagatedArcs), $"TlePropagator {length} s");

            var orbit = new KeplerianElements(6778137.0, 0.001, 0.9, 0.4, 1.1, 0.3, Earth, Start, Frame.ICRF).ToStateVector();
            var propagated = new Spacecraft(id--, $"BALANCERK{length}", 1000.0, orbit);
            propagated.Propagate(window, new PropagationOptions { OutputStep = step, ThirdBodies = [Earth] });
            AssertUnchangedAtHalfTheBound(Assert.Single(propagated.PropagatedArcs), $"RK7(8) {length} s");
            var vv = new Spacecraft(id--, $"BALANCEVV{length}", 1000.0, orbit);
            vv.Propagate(window, new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(7.0) }, OutputStep = step, ThirdBodies = [Earth] });
            AssertUnchangedAtHalfTheBound(Assert.Single(vv.PropagatedArcs), $"Velocity-Verlet {length} s");
        }
    }

    /// <summary>
    /// The configurations of #742 (a state 11 ticks, 100 µs, 1 s and 5 s after the last of the ISS every 60 s, 11 ticks after
    /// the states at +1800 s and +0 s, three states a tick apart at the end): every read with half the bound is the read
    /// without the rule.
    /// </summary>
    [Fact]
    public void NearPairsOf742_Unchanged()
    {
        var grid = Grid(0, 3600, 60).Select(Sgp4).ToArray();
        var last = grid[^1].Epoch;
        var arcs = new List<(StateVector[], string)>();
        foreach (double delta in new[] { 1.1e-6, 1e-4, 1.0, 5.0 })
            arcs.Add((grid.Append(Sgp4(At(3600 + delta))).ToArray(), $"a state {delta} s after the last"));
        foreach (double at in new[] { 1800.0, 0.0 })
            arcs.Add((grid.Append(Sgp4(At(at + 1.1e-6))).OrderBy(x => x.Epoch).ToArray(), $"a state 11 ticks after +{at} s"));
        arcs.Add((grid.Concat([Sgp4(last.Add(TimeSpan.FromTicks(1))), Sgp4(last.Add(TimeSpan.FromTicks(2)))]).ToArray(), "three states a tick apart"));
        foreach (var (arc, what) in arcs) AssertUnchangedAtHalfTheBound(arc, what);
    }

    /// <summary>
    /// Outside the arc the rule does not apply (decision 4 of the design, decision 85 of #668 kept): a read of the 0.1 s
    /// window at the end of the arc, in the light-time margin past it, extrapolates the states nearest to it as before
    /// (1.02e3 m off SGP4 at 1.28 s, a known limitation); a read at a stored epoch returns that state, and an arc of one
    /// state reads its own epoch.
    /// </summary>
    [Fact]
    public void OutsideTheArcAndAtTheStates_Unchanged()
    {
        var arc = Arc(DenseWindow(0.1, 7140.0), Sgp4);
        var sc = Storing(-86310, arc);
        var observer = (CelestialItem)sc.PropagatedStates[0].Observer;
        foreach (double margin in new[] { 0.0234, 0.5, 1.28 })
        {
            var epoch = arc[^1].Epoch.AddSeconds(margin);
            var read = sc.GetGeometricStateRelativeTo(epoch, observer, margin);
            AssertSameState(Lagrange.InterpolateSorted(arc, epoch, 8, F), read, $"{margin} s past the end");
            _output.WriteLine($"MEASURE #861 {margin} s past a 0.1 s window at the end: {(read.Position - Sgp4(epoch).Position).Magnitude():E3} m");
        }

        foreach (var state in arc.Where(x => x.Epoch > At(7080)))
            Assert.Same(state, Lagrange.InterpolateSorted(arc, state.Epoch, 8, F, Bound));

        var one = new[] { arc[0] };
        Assert.Same(arc[0], Lagrange.InterpolateSorted(one, arc[0].Epoch, 8, F, Bound));
    }

    // ------------------------------------------------------------------------------------------------ the rule as stated

    // An arc of states of random values (their stencil is told by the bits of a read), at the epochs given
    private static StateVector[] RandomStates(IEnumerable<double> seconds, int seed)
    {
        var random = new Random(seed);
        return seconds.Select(t => At(t)).Distinct(Time.ExactComparer).OrderBy(x => x).Select(t => new StateVector(
            new Vector3(7e6 * (random.NextDouble() - 0.5), 7e6 * (random.NextDouble() - 0.5), 7e6 * (random.NextDouble() - 0.5)),
            new Vector3(7.5e3 * (random.NextDouble() - 0.5), 7.5e3 * (random.NextDouble() - 0.5), 7.5e3 * (random.NextDouble() - 0.5)),
            Earth, t, Frame.ICRF)).ToArray();
    }

    /// <summary>
    /// A read 10 s before a window of 8 states 0.1 s apart in a 60 s grid, worked by hand: the 8 nearest are the window's,
    /// on one side; the balanced stencil at β = 1/8 takes 300, 360, 420, 480 after the read and 240, 180, 120, 60 before
    /// it (the window's other states nearer 300 than an eighth of their distance), whose Lebesgue function is within the
    /// bound: the read is the polynomial of those 8 states, in the order of their distance, bit for bit.
    /// </summary>
    [Fact]
    public void ReadBesideAWindow_IsThePolynomialOfTheBalancedStencil()
    {
        var arc = RandomStates(Enumerable.Range(0, 11).Select(i => 60.0 * i).Concat(Enumerable.Range(0, 8).Select(i => 300.0 + 0.1 * i)), 861);
        var epoch = At(290.0);
        var expected = arc.Where(x => new[] { 60.0, 120.0, 180.0, 240.0, 300.0, 360.0, 420.0, 480.0 }.Contains(System.Math.Round((x.Epoch - Start).TotalSeconds, 6)))
            .ToArray();
        Assert.Equal(8, expected.Length);

        AssertSameState(Lagrange.Interpolate(expected, epoch), Lagrange.InterpolateSorted(arc, epoch, 8, F, Bound), "the balanced read");
        AssertSameState(Lagrange.Interpolate(arc, epoch), Lagrange.InterpolateSorted(arc, epoch, 8, F), "the read without the rule, the 8 nearest");
    }

    /// <summary>
    /// The rule as stated, implemented again here by linear scans and an explicit Lebesgue function
    /// (<see cref="Reference"/>), against the library on random arcs of mixed steps, clusters and near pairs: every read
    /// bit for bit, the reads where the rule fires included.
    /// </summary>
    [Fact]
    public void EveryRead_IsTheRuleAsStated()
    {
        int reads = 0, fired = 0;
        for (int seed = 0; seed < 40; seed++)
        {
            var random = new Random(8610 + seed);
            var seconds = new List<double>();
            double h = 10.0 + 110.0 * random.NextDouble();
            for (double t = 0.0; t <= 40 * h; t += h) seconds.Add(t);
            int windows = 1 + random.Next(3);
            for (int w = 0; w < windows; w++)
            {
                double step = h / System.Math.Pow(10, 0.3 + 2.5 * random.NextDouble());
                double from = 40 * h * random.NextDouble();
                int states = 4 + random.Next(60);
                for (int i = 0; i < states; i++) seconds.Add(from + i * step);
            }

            int clusters = random.Next(3);
            for (int c = 0; c < clusters; c++)
            {
                double at = seconds[random.Next(seconds.Count)];
                int states = 2 + random.Next(3);
                double spacing = 1e-7 * (1 + random.Next(11));
                for (int i = 1; i < states; i++) seconds.Add(at + i * spacing);
            }

            var arc = RandomStates(seconds, seed);
            for (int r = 0; r < 400; r++)
            {
                var epoch = arc[0].Epoch.AddSeconds((random.NextDouble() * 1.02 - 0.01) * (arc[^1].Epoch - arc[0].Epoch).TotalSeconds);
                var expected = Reference.Interpolate(arc, epoch, out bool rule);
                AssertSameState(expected, Lagrange.InterpolateSorted(arc, epoch, 8, F, Bound), $"seed {seed} at {epoch}");
                reads++;
                if (rule) fired++;
            }
        }

        _output.WriteLine($"{reads} reads, {fired} by a balanced stencil");
        Assert.True(fired > 1000, $"{fired} reads by a balanced stencil");
    }

    /// <summary>A read where the rule fires allocates its result only, as every read since #447.</summary>
    [Fact]
    public void ABalancedRead_AllocatesItsResultOnly()
    {
        var arc = RandomStates(Enumerable.Range(0, 11).Select(i => 60.0 * i).Concat(Enumerable.Range(0, 8).Select(i => 300.0 + 0.1 * i)), 8611);
        var epoch = At(290.0);
        var first = arc[0];
        StateVector Result() => new(first.Position, first.Velocity, first.Observer, epoch, first.Frame);
        for (int i = 0; i < 100; i++)
        {
            Lagrange.InterpolateSorted(arc, epoch, 8, F, Bound);
            Result();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        Result();
        long state = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        Lagrange.InterpolateSorted(arc, epoch, 8, F, Bound);
        long read = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(state, read);
    }

    /// <summary>
    /// The rule of #861 as its decision states it, written apart from the library: the 8 nearest states, #742's thinning,
    /// the Lebesgue function as the sum of the absolute values of the coefficients; strictly inside the states and above the
    /// bound, for β of 1/8, 1/4, 1/2, the nodes of each side by a linear scan outwards, 4 per side, the other side filling,
    /// ordered by distance; the smallest β within the bound, else the least Lebesgue function, the 8 nearest when they have
    /// it. The polynomial in the arithmetic of the read (the times from the first node of the stencil).
    /// </summary>
    private static class Reference
    {
        private static double Seconds(in Time a, in Time b) => (b - a).TotalSeconds;

        internal static StateVector Interpolate(StateVector[] arc, Time date, out bool rule)
        {
            rule = false;
            var stencil = Nearest(arc, date, out double minimum);
            var (coefficients, lebesgue, node) = Coefficients(arc, stencil, date);
            if (node >= 0) return arc[stencil[node]];
            if (lebesgue > Bound && arc[0].Epoch < date && date < arc[^1].Epoch)
            {
                List<int> best = null;
                double[] bestCoefficients = null;
                double least = lebesgue;
                foreach (double beta in new[] { 0.125, 0.25, 0.5 })
                {
                    var balanced = Balanced(arc, date, beta, minimum);
                    var (c, l, _) = Coefficients(arc, balanced, date);
                    if (l < least)
                    {
                        least = l;
                        best = balanced;
                        bestCoefficients = c;
                    }

                    if (l <= Bound) break;
                }

                if (best != null)
                {
                    rule = true;
                    return Combine(arc, best, bestCoefficients, date);
                }
            }

            return Combine(arc, stencil, coefficients, date);
        }

        // The k nearest in the order of their distance, the earlier first at equal distances, then #742's thinning
        private static List<int> Nearest(StateVector[] arc, Time date, out double minimum)
        {
            var byDistance = Enumerable.Range(0, arc.Length).OrderBy(i => System.Math.Abs(Seconds(arc[i].Epoch, date))).ToList();
            var nearest = byDistance.Take(8).ToList();
            minimum = 0.0;
            if (nearest.Count <= 2) return nearest;
            double least = F * Seconds(arc[nearest.Min()].Epoch, arc[nearest.Max()].Epoch) / (nearest.Count - 1);
            minimum = least;
            var sorted = nearest.OrderBy(i => i).ToList();
            bool near = false;
            for (int i = 0; i + 1 < sorted.Count; i++)
                if (System.Math.Abs(Seconds(arc[sorted[i]].Epoch, arc[sorted[i + 1]].Epoch)) < least)
                    near = true;
            if (!near) return nearest;
            var spaced = new List<int>();
            foreach (int candidate in byDistance)
            {
                if (spaced.Count == 8) break;
                if (spaced.All(j => System.Math.Abs(Seconds(arc[j].Epoch, arc[candidate].Epoch)) >= least)) spaced.Add(candidate);
            }

            return spaced;
        }

        private static List<int> Balanced(StateVector[] arc, Time date, double beta, double minimum)
        {
            int lo = Array.FindIndex(arc, x => x.Epoch >= date);
            if (lo < 0) lo = arc.Length;
            var before = new List<int>();
            var after = new List<int>();
            bool beforeNearer = lo >= 1 && (lo >= arc.Length || System.Math.Abs(Seconds(arc[lo - 1].Epoch, date)) <= System.Math.Abs(Seconds(arc[lo].Epoch, date)));
            if (beforeNearer)
            {
                Walk(arc, date, lo - 1, -1, beta, minimum, -1, before);
                Walk(arc, date, lo, 1, beta, minimum, before.Count > 0 ? before[0] : -1, after);
            }
            else
            {
                Walk(arc, date, lo, 1, beta, minimum, -1, after);
                Walk(arc, date, lo - 1, -1, beta, minimum, after.Count > 0 ? after[0] : -1, before);
            }

            int b = System.Math.Min(before.Count, 4), a = System.Math.Min(after.Count, 4);
            int more = System.Math.Min(before.Count - b, 8 - a - b);
            b += more;
            a += System.Math.Min(after.Count - a, 8 - a - b);
            return before.Take(b).Concat(after.Take(a))
                .OrderBy(i => System.Math.Abs(Seconds(arc[i].Epoch, date))).ThenBy(i => i).ToList();
        }

        // Each node of the side the first state outwards at least max(minimum, beta d) from the one before it, the first at
        // least minimum from other when there is one
        private static void Walk(StateVector[] arc, Time date, int start, int direction, double beta, double minimum, int other, List<int> nodes)
        {
            for (int j = start; j >= 0 && j < arc.Length && nodes.Count < 8; j += direction)
            {
                int previous = nodes.Count > 0 ? nodes[^1] : other;
                if (previous < 0)
                {
                    nodes.Add(j);
                    continue;
                }

                double fraction = nodes.Count > 0 ? beta : 0.0;
                double gap = System.Math.Abs(Seconds(arc[previous].Epoch, arc[j].Epoch));
                if (gap >= System.Math.Max(minimum, fraction * System.Math.Abs(Seconds(arc[j].Epoch, date)))) nodes.Add(j);
            }
        }

        private static (double[] Coefficients, double Lebesgue, int Node) Coefficients(StateVector[] arc, List<int> stencil, Time date)
        {
            var first = arc[stencil[0]].Epoch;
            var t = stencil.Select(i => Seconds(first, arc[i].Epoch)).ToArray();
            double target = Seconds(first, date);
            for (int i = 0; i < t.Length; i++)
                if (System.Math.Abs(t[i] - target) < 1e-9)
                    return (null, 1.0, i);
            var L = new double[t.Length];
            double lebesgue = 0.0;
            for (int i = 0; i < t.Length; i++)
            {
                L[i] = 1.0;
                for (int j = 0; j < t.Length; j++)
                    if (i != j && System.Math.Abs(t[i] - t[j]) > 1e-10)
                        L[i] *= (target - t[j]) / (t[i] - t[j]);
                lebesgue += System.Math.Abs(L[i]);
            }

            return (L, lebesgue, -1);
        }

        private static StateVector Combine(StateVector[] arc, List<int> stencil, double[] L, Time date)
        {
            var position = new Vector3(0, 0, 0);
            var velocity = new Vector3(0, 0, 0);
            for (int i = 0; i < stencil.Count; i++)
            {
                position += arc[stencil[i]].Position * L[i];
                velocity += arc[stencil[i]].Velocity * L[i];
            }

            var first = arc[stencil[0]];
            return new StateVector(position, velocity, first.Observer, date, first.Frame);
        }
    }
}
