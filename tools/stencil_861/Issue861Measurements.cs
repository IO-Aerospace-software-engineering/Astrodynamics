// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
// The measurements of the design of #861. Run with PROTO861=1 (otherwise each fact returns at once):
//   PROTO861=1 dotnet test IO.Astrodynamics.Tests -c Release --filter "FullyQualifiedName~Issue861Measurements"
// The results are written to $PROTO861_OUT (a directory) and to the test output.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Tests.Body;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Prototypes;

using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

public class Issue861Measurements
{
    private readonly ITestOutputHelper _output;
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("PROTO861") == "1";
    private static readonly string OutDir = Environment.GetEnvironmentVariable("PROTO861_OUT") ?? Path.GetTempPath();

    public Issue861Measurements(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private void Log(string file, string line)
    {
        _output.WriteLine(line);
        lock (OutDir) File.AppendAllText(Path.Combine(OutDir, file), line + Environment.NewLine);
    }

    // ---------------------------------------------------------------- references

    private static readonly Tle Iss = new("ISS", "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
        "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

    private static readonly Time Start = Iss.Epoch.ToTdb();

    private static StateVector Sgp4(Time epoch) => Iss.ToStateVector(epoch).ToFrame(Frame.ICRF).ToStateVector();

    private static readonly CelestialBody Earth = new(PlanetsAndMoons.Earth, Frame.ICRF, Start);

    // A GTO from its perigee (a = 24 400 km, e = 0.73): the two-body closed form, where the truncation of the grid dominates
    private static readonly KeplerianElements Gto = new(24.4e6, 0.73, 0.1, 0.4, 1.1, 0.0, Earth, Start, Frame.ICRF);

    private static StateVector TwoBody(Time epoch) => Gto.AtEpoch(epoch).ToStateVector();

    // ---------------------------------------------------------------- variants

    internal static readonly Variant V0 = new("11.2.0", Trigger.Current);

    internal static readonly Variant[] Variants =
    [
        V0,
        new("triage m3 b0.25", Trigger.SidesBeforeThinning, 3, 0.25),
        new("after m3 b0.25 in", Trigger.SidesAfterThinning, 3, 0.25, InsideOnly: true),
        new("leb32 b0.125 in", Trigger.Lebesgue, Beta: 0.125, LebesgueBound: 32, InsideOnly: true),
        new("leb32 b0.25 in", Trigger.Lebesgue, Beta: 0.25, LebesgueBound: 32, InsideOnly: true),
        new("leb32 b0.33 in", Trigger.Lebesgue, Beta: 1.0 / 3.0, LebesgueBound: 32, InsideOnly: true),
        new("leb16 b0.25 in", Trigger.Lebesgue, Beta: 0.25, LebesgueBound: 16, InsideOnly: true),
        new("leb64 b0.25 in", Trigger.Lebesgue, Beta: 0.25, LebesgueBound: 64, InsideOnly: true),
        new("adapt32 in", Trigger.LebesgueAdaptive, LebesgueBound: 32, InsideOnly: true),
        new("adapt16 in", Trigger.LebesgueAdaptive, LebesgueBound: 16, InsideOnly: true),
        new("adapt64 in", Trigger.LebesgueAdaptive, LebesgueBound: 64, InsideOnly: true),
    ];

    // ---------------------------------------------------------------- arcs

    private static Time At(double seconds, long ticks = 0) => Start.AddSeconds(seconds).Add(TimeSpan.FromTicks(ticks));

    private static IEnumerable<Time> Grid(double from, double to, double step)
    {
        int n = (int)System.Math.Round((to - from) / step);
        for (int i = 0; i <= n; i++) yield return At(from + i * step);
    }

    private static IEnumerable<Time> Cluster(double at, int states) => Enumerable.Range(1, states - 1).Select(i => At(at, i));

    private static StateVector[] Arc(IEnumerable<Time> epochs, Func<Time, StateVector> motion) =>
        epochs.Distinct(Time.ExactComparer).OrderBy(x => x).Select(e => motion(e)).ToArray();

    // The reads of an arc: every second, the quarters of every interval between consecutive states, a microsecond on each
    // side of each state and every state
    private static List<Time> Reads(StateVector[] arc, double every = 1.0)
    {
        var reads = new List<Time>();
        double span = (arc[^1].Epoch - arc[0].Epoch).TotalSeconds;
        for (double s = 0.0; s <= span; s += every) reads.Add(arc[0].Epoch.AddSeconds(s));
        for (int i = 0; i < arc.Length; i++)
        {
            reads.Add(arc[i].Epoch);
            if (i > 0) reads.Add(arc[i].Epoch.AddSeconds(-1e-6));
            if (i + 1 < arc.Length)
            {
                reads.Add(arc[i].Epoch.AddSeconds(1e-6));
                var gap = arc[i + 1].Epoch - arc[i].Epoch;
                reads.Add(arc[i].Epoch + gap / 4);
                reads.Add(arc[i].Epoch + gap / 2);
                reads.Add(arc[i + 1].Epoch - gap / 4);
            }
        }

        return reads;
    }

    // ---------------------------------------------------------------- accuracy

    private sealed record Accuracy(string Scenario, string Variant, double Position, double Velocity, string WorstAt, int Triggered, int Changed, double MaxLebesgue,
        double MaxLebesgueCurrent, int Reads);

    private static Accuracy Measure(string scenario, StateVector[] arc, List<Time> reads, StateVector[] references, Variant v)
    {
        double position = 0, velocity = 0, maxL = 0, maxLc = 0;
        int triggered = 0, changed = 0;
        string worst = "";
        for (int r = 0; r < reads.Count; r++)
        {
            var read = Stencil861.Interpolate(arc, reads[r], v);
            if (v.Trigger == Trigger.Current)
            {
                var library = Lagrange.InterpolateSorted(arc, reads[r], 8, PropagatedEphemeris.StencilSpacingFraction);
                if (!Stencil861.SameBits(library, read.State)) throw new InvalidOperationException($"V0 is not the library at {reads[r]}");
            }

            if (read.Triggered) triggered++;
            if (read.Changed) changed++;
            if (!double.IsNaN(read.Lebesgue)) maxL = System.Math.Max(maxL, read.Lebesgue);
            if (!double.IsNaN(read.LebesgueCurrent)) maxLc = System.Math.Max(maxLc, read.LebesgueCurrent);
            double p = (read.State.Position - references[r].Position).Magnitude();
            double q = (read.State.Velocity - references[r].Velocity).Magnitude();
            if (p > position)
            {
                position = p;
                worst = (reads[r] - Start).TotalSeconds.ToString("F7", CultureInfo.InvariantCulture);
            }

            velocity = System.Math.Max(velocity, q);
        }

        return new Accuracy(scenario, v.Name, position, velocity, worst, triggered, changed, maxL, maxLc, reads.Count);
    }

    private void Report(string file, string scenario, StateVector[] arc, List<Time> reads, Func<Time, StateVector> motion)
    {
        var references = reads.Select(motion).ToArray();
        foreach (var v in Variants)
        {
            var a = Measure(scenario, arc, reads, references, v);
            Log(file, string.Join(";", a.Scenario, a.Variant, a.Position.ToString("E3", CultureInfo.InvariantCulture),
                a.Velocity.ToString("E3", CultureInfo.InvariantCulture), a.WorstAt, a.Triggered, a.Changed,
                a.MaxLebesgue.ToString("E2", CultureInfo.InvariantCulture), a.MaxLebesgueCurrent.ToString("E2", CultureInfo.InvariantCulture), a.Reads, arc.Length));
        }
    }

    // The configurations of the issue and the adversarial ones, against SGP4 (ISS) and the two-body closed form (GTO)
    public static IEnumerable<object[]> Configurations()
    {
        var all = new List<object[]>();
        foreach (double d in new[] { 2.0, 1.0, 0.5, 0.1 })
        {
            string s = d.ToString(CultureInfo.InvariantCulture);
            all.Add(["dense " + s, d]);
            all.Add(["dense " + s + " +cluster3 at 3540", d]);
            all.Add(["dense " + s + " +cluster3 at 3720", d]);
            all.Add(["dense " + s + " +cluster3 at 3600", d]);
            all.Add(["dense " + s + " +cluster2 at 3540", d]);
            all.Add(["dense " + s + " +cluster4 at 3540", d]);
            all.Add(["dense " + s + " at end", d]);
            all.Add(["dense " + s + " at end +cluster3 at 7080", d]);
            all.Add(["dense " + s + " at start", d]);
            all.Add(["nested 2/" + s, d]);
        }

        all.Add(["staircase 60/10/1/0.1", 0.0]);
        all.Add(["alternating 60/15/60/5/60/1", 0.0]);
        all.Add(["60 and 30", 0.0]);
        all.Add(["60 and 15", 0.0]);
        all.Add(["60 and 10", 0.0]);
        all.Add(["60 and 5", 0.0]);
        all.Add(["half-grid dense 0.5 at 3630", 0.0]);
        all.Add(["random steps 0.5-10", 0.0]);
        foreach (double extra in new[] { 1.0, 2.0, 3.5, 5.0, 10.0, 20.0, 30.0 })
            all.Add(["extra state " + extra.ToString(CultureInfo.InvariantCulture) + " s after 1800", extra]);
        all.Add(["short window of three states at 0.1 s at 3600", 0.1]);
        all.Add(["short window of eight states at 0.5 s at 3600", 0.5]);
        all.Add(["random steps 1-60", 0.0]);
        return all;
    }

    internal static IEnumerable<Time> Epochs(string name, double d)
    {
        var e = Grid(0, 7200, 60).ToList();
        if (name.StartsWith("dense"))
        {
            if (name.Contains("at end")) e.AddRange(Grid(7140, 7200, d));
            else if (name.Contains("at start")) e.AddRange(Grid(0, 60, d));
            else e.AddRange(Grid(3600, 3660, d));
            foreach (var at in new[] { 3540.0, 3720.0, 3600.0, 7080.0 })
            foreach (int k in new[] { 2, 3, 4 })
            {
                if (name.Contains($"+cluster{k} at {at.ToString(CultureInfo.InvariantCulture)}")) e.AddRange(Cluster(at, k));
            }
        }
        else if (name.StartsWith("nested"))
        {
            e.AddRange(Grid(3600, 3660, 2));
            e.AddRange(Grid(3620, 3630, d));
        }
        else if (name.StartsWith("staircase"))
        {
            e = Grid(0, 3600, 60).Concat(Grid(3600, 3700, 10)).Concat(Grid(3700, 3720, 1)).Concat(Grid(3720, 3725, 0.1)).Concat(Grid(3780, 7200, 60)).ToList();
        }
        else if (name.StartsWith("alternating"))
        {
            e.AddRange(Grid(1200, 1500, 15));
            e.AddRange(Grid(3000, 3300, 5));
            e.AddRange(Grid(4800, 5100, 1));
        }
        else if (name.StartsWith("60 and"))
        {
            double step = double.Parse(name.Split(' ')[2], CultureInfo.InvariantCulture);
            e.AddRange(Grid(3600, 4200, step));
        }
        else if (name.StartsWith("extra state"))
        {
            e.Add(At(1800 + d));
        }
        else if (name.Contains("three states") || name.Contains("eight states"))
        {
            int k = name.Contains("three") ? 3 : 8;
            e.AddRange(Enumerable.Range(0, k).Select(i => At(3600 + d * i)));
        }
        else if (name.StartsWith("random steps"))
        {
            // The steps of RandomSteps_ReadBitForBit (#742), 0.5 to 10 s, and 1 to 60 s, over 2 h
            var random = new Random(742);
            bool wide = name.EndsWith("1-60");
            e = new List<Time>();
            double t = 0.0;
            while (t < 7200)
            {
                e.Add(At(t));
                t += wide ? 1.0 + 59.0 * random.NextDouble() : 0.5 + 9.5 * random.NextDouble();
            }
        }
        else if (name.StartsWith("half-grid"))
        {
            e.AddRange(Grid(3630, 3690, 0.5));
        }

        return e;
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    public void Accuracy_Iss(string name, double d)
    {
        if (!Enabled) return;
        var arc = Arc(Epochs(name, d), Sgp4);
        Report("accuracy-iss.csv", name, arc, Reads(arc), Sgp4);
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    public void Accuracy_Gto(string name, double d)
    {
        if (!Enabled) return;
        var arc = Arc(Epochs(name, d), TwoBody);
        Report("accuracy-gto.csv", name, arc, Reads(arc), TwoBody);
    }

    // Random configurations: a grid of 30 to 120 s over 2 h, one to three dense windows of a step h/10^U(0.5, 3) and of 5
    // to 120 s, zero to three clusters of 2 to 4 states 1 to 11 ticks apart at random states, the reads at random epochs
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Accuracy_Random(int block)
    {
        if (!Enabled) return;
        for (int c = 0; c < 40; c++)
        {
            int seed = 861000 + 40 * block + c;
            var random = new Random(seed);
            double h = new[] { 30.0, 60.0, 120.0 }[random.Next(3)];
            var e = Grid(0, 7200, h).ToList();
            int windows = 1 + random.Next(3);
            for (int w = 0; w < windows; w++)
            {
                double step = h / System.Math.Pow(10, 0.5 + 2.5 * random.NextDouble());
                step = System.Math.Round(step * 1e4) / 1e4;
                if (step <= 0) step = 1e-4;
                double length = System.Math.Min(5 + 115 * random.NextDouble(), 400 * step);
                double from = System.Math.Round(random.NextDouble() * (7200 - length) * 10) / 10;
                e.AddRange(Grid(from, from + length, step));
            }

            var sorted = e.Distinct(Time.ExactComparer).OrderBy(x => x).ToList();
            int clusters = random.Next(4);
            for (int k = 0; k < clusters; k++)
            {
                var at = sorted[random.Next(sorted.Count)];
                int states = 2 + random.Next(3);
                long spacing = 1 + random.Next(11);
                for (int i = 1; i < states; i++) e.Add(at.Add(TimeSpan.FromTicks(spacing * i)));
            }

            var arc = Arc(e, Sgp4);
            var reads = new List<Time>();
            double span = (arc[^1].Epoch - arc[0].Epoch).TotalSeconds;
            for (int r = 0; r < 3000; r++) reads.Add(arc[0].Epoch.AddSeconds(random.NextDouble() * span));
            Report("accuracy-random.csv", $"random {seed} h{h} w{windows} c{clusters}", arc, reads, Sgp4);
        }
    }

    /// <summary>Truncation-dominated grids: the GTO from its perigee every 120, 300 or 600 s, a dense window of 0.1 to 10 s
    /// over 60 s at 0 to 1800 s.</summary>
    [Theory]
    [InlineData(120.0)]
    [InlineData(300.0)]
    [InlineData(600.0)]
    public void Accuracy_GtoSparse(double h)
    {
        if (!Enabled) return;
        foreach (double d in new[] { 0.1, 1.0, 10.0 })
        foreach (double at in new[] { 0.0, 300.0, 900.0, 1800.0 })
        {
            var arc = Arc(Grid(0, 7200, h).Concat(Grid(at, at + 60, d)), TwoBody);
            Report("accuracy-gto-sparse.csv", $"gto h{h} dense {d} at {at}", arc, Reads(arc, 2.0), TwoBody);
        }
    }

    // ---------------------------------------------------------------- bit for bit

    private sealed class Tally
    {
        public long Reads;
        public readonly Dictionary<string, long> Triggered = new();
        public readonly Dictionary<string, long> Changed = new();
        public double MaxLebesgue;
        public string MaxLebesgueAt = "";
        public double MaxLebesgueInside;
        public string MaxLebesgueInsideAt = "";
        public readonly Dictionary<string, long> Detail = new();
    }

    private static void Sweep(Tally tally, StateVector[] arc, IEnumerable<Time> reads, string what)
    {
        var s1 = new int[8];
        var s0 = new int[8];
        foreach (var t in reads)
        {
            tally.Reads++;
            var library = Lagrange.InterpolateSorted(arc, t, 8, PropagatedEphemeris.StencilSpacingFraction);
            foreach (var v in Variants)
            {
                var read = Stencil861.Interpolate(arc, t, v);
                if (v == V0)
                {
                    if (!Stencil861.SameBits(library, read.State)) throw new InvalidOperationException($"V0 is not the library at {t}, {what}");
                    int n = Stencil861.Current(arc, t, 8, 0.05, s1, s0, out _, out _, out _, out _, out _);
                    double l = Stencil861.Lebesgue(arc, s1.AsSpan(0, n), t);
                    if (l > tally.MaxLebesgue)
                    {
                        tally.MaxLebesgue = l;
                        tally.MaxLebesgueAt = what + " at " + t;
                    }

                    if (l > tally.MaxLebesgueInside && arc[0].Epoch < t && t < arc[^1].Epoch)
                    {
                        tally.MaxLebesgueInside = l;
                        tally.MaxLebesgueInsideAt = what + " at " + t;
                    }

                    continue;
                }

                if (read.Triggered) tally.Triggered[v.Name] = tally.Triggered.GetValueOrDefault(v.Name) + 1;
                if (!Stencil861.SameBits(library, read.State))
                {
                    tally.Changed[v.Name] = tally.Changed.GetValueOrDefault(v.Name) + 1;
                    string where = arc[0].Epoch < t && t < arc[^1].Epoch ? "inside" : "outside";
                    string key = $"{what}|{v.Name}|{where}";
                    tally.Detail[key] = tally.Detail.GetValueOrDefault(key) + 1;
                }
            }
        }
    }

    // The reads of the sweeps: those of AssertUnchanged (StoredStateStencilTests), every 0.37 s, and outside the arc
    // within the light-time margins of a LEO (0.0234 s), the Moon (1.28 s) and 1e-3 s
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

        double span = (arc[^1].Epoch - arc[0].Epoch).TotalSeconds;
        for (double s = 0.0; s < span; s += 0.37) yield return arc[0].Epoch.AddSeconds(s);
        foreach (double m in new[] { 1e-3, 0.0234, 1.28 })
        {
            yield return arc[0].Epoch.AddSeconds(-m);
            yield return arc[^1].Epoch.AddSeconds(m);
        }
    }

    private void ReportTally(string file, string what, Tally tally)
    {
        Log(file, $"{what}: {tally.Reads} reads, max Lebesgue of the 11.2.0 stencil {tally.MaxLebesgue:E3} ({tally.MaxLebesgueAt}), inside the arcs {tally.MaxLebesgueInside:E3} ({tally.MaxLebesgueInsideAt})");
        foreach (var d in tally.Detail.OrderBy(x => x.Key)) Log(file, $"DETAIL {d.Key}: {d.Value}");
        foreach (var v in Variants.Skip(1))
            Log(file, $"{what};{v.Name};triggered {tally.Triggered.GetValueOrDefault(v.Name)};changed {tally.Changed.GetValueOrDefault(v.Name)}");
    }

    private static StateVector Cubic(double t) =>
        new(new Vector3(7.0e6 + 100.0 * t + 1e-3 * t * t * t, -3.0e5 + 2.0 * t * t, 5.0 * t), new Vector3(100.0 + 3e-3 * t * t, 4.0 * t, 5.0), Earth,
            Start.AddSeconds(t), Frame.ICRF);

    /// <summary>Uniform grids of 1 to 300 s whose first and last steps are 0.1 to 1.05 step (window ends, impulses).</summary>
    [Fact]
    public void BitForBit_SyntheticGrids()
    {
        if (!Enabled) return;
        var tally = new Tally();
        foreach (double h in new[] { 1.0, 7.0, 10.0, 60.0, 300.0 })
        foreach (double first in new[] { 0.1, 0.25, 0.5, 1.0 })
        foreach (double last in new[] { 0.1, 0.2, 0.5, 0.95, 1.0, 1.05 })
        foreach (int n in new[] { 3, 8, 12, 40 })
        {
            var t = new List<double> { 0.0 };
            t.Add(first * h);
            for (int i = 1; i < n; i++) t.Add(t[^1] + h);
            t.Add(t[^1] + last * h);
            var arc = t.Select(Cubic).ToArray();
            Sweep(tally, arc, SweepReads(arc), $"h {h} first {first} last {last} n {n}");
        }

        // The filled arcs of 16 states, 15 µs to 1 s long
        foreach (double span in new[] { 15e-6, 1e-3, 1.0, 59.0 })
        {
            var arc = Enumerable.Range(0, 16).Select(i => Cubic(1000.0 + span * i / 15)).ToArray();
            Sweep(tally, arc, SweepReads(arc), $"filled {span}");
        }

        ReportTally("bitforbit.txt", "synthetic grids", tally);
    }

    /// <summary>The #742 configurations (StoredStateStencilTests) and the random steps of 0.5 to 10 s.</summary>
    [Fact]
    public void BitForBit_742()
    {
        if (!Enabled) return;
        var tally = new Tally();
        var grid = Enumerable.Range(0, 61).Select(i => Sgp4(Start.AddSeconds(60.0 * i))).ToArray();
        foreach (double delta in new[] { 1.1e-6, 1e-4, 1.0, 5.0 })
        {
            var arc = grid.Append(Sgp4(Start.AddSeconds(3600 + delta))).ToArray();
            Sweep(tally, arc, SweepReads(arc), $"pair at the end {delta}");
        }

        foreach (double at in new[] { 1800.0, 0.0 })
        {
            var arc = grid.Append(Sgp4(Start.AddSeconds(at + 1.1e-6))).OrderBy(x => x.Epoch).ToArray();
            Sweep(tally, arc, SweepReads(arc), $"pair at {at}");
        }

        {
            var last = grid[^1].Epoch;
            var arc = grid.Concat([Sgp4(last.Add(TimeSpan.FromTicks(1))), Sgp4(last.Add(TimeSpan.FromTicks(2)))]).ToArray();
            Sweep(tally, arc, SweepReads(arc), "cluster at the end");
        }

        {
            var cubic = Enumerable.Range(0, 20).Select(i => Cubic(10.0 * i)).Append(Cubic(100.0 + 1e-4)).OrderBy(x => x.Epoch).ToArray();
            Sweep(tally, cubic, SweepReads(cubic), "farther state of the pair");
        }

        {
            var random = new Random(742);
            double t = 0.0;
            var states = new List<StateVector>();
            for (int i = 0; i < 300; i++)
            {
                t += 0.5 + 9.5 * random.NextDouble();
                states.Add(Cubic(t));
            }

            Sweep(tally, states.ToArray(), SweepReads(states.ToArray()), "random steps");
        }

        ReportTally("bitforbit.txt", "#742 configurations", tally);
    }

    /// <summary>The 60 s and 15 s windows of SamplesOutputsAndAddedWindows_ReadBitForBit, and the samples and outputs.</summary>
    [Fact]
    public void BitForBit_SamplesOutputsAndAddedWindows()
    {
        if (!Enabled) return;
        var tally = new Tally();
        var added = Enumerable.Range(0, 11).Select(i => Start.AddSeconds(60.0 * i)).Concat(Enumerable.Range(0, 11).Select(i => Start.AddSeconds(1200.0 + 60.0 * i)))
            .Concat(Enumerable.Range(0, 41).Select(i => Start.AddSeconds(600.0 + 15.0 * i)));
        var arc = Arc(added, Sgp4);
        var mixed = new Tally();
        Sweep(mixed, arc, SweepReads(arc), "60 s and 15 s added windows");
        ReportTally("bitforbit.txt", "60 s and 15 s added windows", mixed);

        var step = TimeSpan.FromSeconds(60.0);
        int id = -8610;
        foreach (double length in new[] { 606.0, 663.0, 3600.0 })
        {
            var window = new Window(Start, Start.AddSeconds(length));
            var sampled = new Spacecraft(id--, $"P861TLE{length}", 1000.0, Iss);
            new TlePropagator(window, sampled, step).Propagate();
            foreach (var a in sampled.PropagatedArcs) Sweep(tally, a, SweepReads(a), $"TlePropagator {length}");
            var orbit = new KeplerianElements(6778137.0, 0.001, 0.9, 0.4, 1.1, 0.3, Earth, Start, Frame.ICRF).ToStateVector();
            var rk = new Spacecraft(id--, $"P861RK{length}", 1000.0, orbit);
            rk.Propagate(window, new PropagationOptions { OutputStep = step, ThirdBodies = [Earth] });
            foreach (var a in rk.PropagatedArcs) Sweep(tally, a, SweepReads(a), $"RK78 {length}");
            var vv = new Spacecraft(id--, $"P861VV{length}", 1000.0, orbit);
            vv.Propagate(window, new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(7.0) }, OutputStep = step, ThirdBodies = [Earth] });
            foreach (var a in vv.PropagatedArcs) Sweep(tally, a, SweepReads(a), $"VV {length}");
        }

        ReportTally("bitforbit.txt", "samples and outputs", tally);
    }

    /// <summary>Every arc of every case of PropagatedArcsTests (impulses, filled arcs, arcs of one state, SSB, the Moon).</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void BitForBit_PropagatedArcs(int block)
    {
        if (!Enabled) return;
        var tally = new Tally();
        int arcs = 0, single = 0;
        var cases = PropagatedArcsTests.AllCases;
        for (int c = block; c < cases.Length; c += 4)
        {
            using var run = PropagatedArcsTests.ArcRun.Run(-(8700 + c), cases[c], false);
            foreach (var arc in run.Spacecraft.PropagatedArcs)
            {
                arcs++;
                if (arc.Length == 1) single++;
                Sweep(tally, arc, SweepReads(arc), cases[c]);
            }
        }

        ReportTally("bitforbit.txt", $"propagated arcs block {block} ({arcs} arcs, {single} of one state)", tally);
    }

    // ---------------------------------------------------------------- margin

    /// <summary>Reads outside the arc within a light-time margin: 11.2.0 against the rule applied there too.</summary>
    [Fact]
    public void Margin()
    {
        if (!Enabled) return;
        var everywhere = new Variant("leb32 b0.25 everywhere", Trigger.Lebesgue, Beta: 0.25, LebesgueBound: 32);
        var inside = Variants.First(v => v.Name == "leb32 b0.25 in");
        var arcs = new (string, StateVector[])[]
        {
            ("60 s grid", Arc(Grid(0, 7200, 60), Sgp4)),
            ("10 s grid", Arc(Grid(0, 1200, 10), Sgp4)),
            ("1 s grid", Arc(Grid(0, 600, 1), Sgp4)),
            ("dense 0.1 at end", Arc(Epochs("dense 0.1 at end", 0.1), Sgp4)),
            ("dense 0.5 at end", Arc(Epochs("dense 0.5 at end", 0.5), Sgp4)),
            ("dense 2 at end", Arc(Epochs("dense 2 at end", 2), Sgp4)),
        };
        foreach (var (name, arc) in arcs)
        foreach (double m in new[] { 0.0234, 0.1, 0.5, 1.28 })
        {
            var t = arc[^1].Epoch.AddSeconds(m);
            var reference = Sgp4(t);
            double e0 = (Stencil861.Interpolate(arc, t, V0).State.Position - reference.Position).Magnitude();
            var r = Stencil861.Interpolate(arc, t, everywhere);
            double e1 = (r.State.Position - reference.Position).Magnitude();
            double e2 = (Stencil861.Interpolate(arc, t, inside).State.Position - reference.Position).Magnitude();
            Log("margin.txt", $"{name};{m};11.2.0 {e0:E3};everywhere {e1:E3} (triggered {r.Triggered}, Lebesgue {r.LebesgueCurrent:E2} -> {r.Lebesgue:E2});inside only {e2:E3}");
        }
    }

    // ---------------------------------------------------------------- cost

    [Fact]
    public void Cost()
    {
        if (!Enabled) return;
        var plain = Arc(Grid(0, 7200, 60), Sgp4);
        var dense = Arc(Epochs("dense 0.1", 0.1), Sgp4);
        var readsPlain = Enumerable.Range(0, 200000).Select(i => Start.AddSeconds(7200.0 * i / 200000 + 1e-3)).ToArray();
        var readsBeside = Enumerable.Range(0, 200000).Select(i => Start.AddSeconds(3480 + 119.0 * i / 200000 + 1e-3)).ToArray();
        // Every read beside the dense window triggers; check that the fused shape is the measured variant
        var vl = Variants.First(v => v.Name == "leb32 b0.25 in");
        foreach (var t in readsBeside.Take(2000).Concat(readsPlain.Take(2000)))
        {
            var arc = t < Start.AddSeconds(3480) ? plain : dense;
            if (!Stencil861.SameBits(Stencil861.Interpolate(arc, t, vl).State, Stencil861.Fused(arc, t, 32, 0.25))) throw new InvalidOperationException($"fused {t}");
        }

        foreach (var (name, arc, reads) in new[] { ("60 s grid, no trigger", plain, readsPlain), ("119 s before a 0.1 s window, every read triggered", dense, readsBeside) })
        {
            double library = double.MaxValue, fused = double.MaxValue;
            for (int round = 0; round < 7; round++)
            {
                library = System.Math.Min(library, Clock(() =>
                {
                    foreach (var t in reads) Lagrange.InterpolateSorted(arc, t, 8, 0.05);
                }));
                fused = System.Math.Min(fused, Clock(() =>
                {
                    foreach (var t in reads) Stencil861.Fused(arc, t, 32, 0.25);
                }));
            }

            int triggered = reads.Count(t => Stencil861.Interpolate(arc, t, vl).Triggered);
            Log("cost.txt", $"{name}: library {library / reads.Length * 1e9:F0} ns, rule {fused / reads.Length * 1e9:F0} ns per read (best of 7 rounds of {reads.Length}, {triggered} triggered)");
        }

        static double Clock(Action a)
        {
            var sw = Stopwatch.StartNew();
            a();
            return sw.Elapsed.TotalSeconds;
        }
    }
}
