// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Kernels;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Body;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The SPK of an arc of mixed steps (#915, decided by S. Guillet, 2026-12-07): <see cref="SpkSegmentation"/> splits an arc
/// whose SPICE windows (the 8 states <c>spkr09</c> takes by index around an epoch) would amplify the errors of its states
/// by more than <see cref="PropagatedEphemeris.StencilLebesgueBound"/> into runs, one segment each, with the states of the
/// neighbouring runs beyond its coverage thinned to its step. The reference is SGP4 (CSPICE <c>evsgp4_c</c>) at the instant
/// read, read by <c>spkezr</c> (<c>SpiceApi.ReadEphemeris</c>) on the file <see cref="Spacecraft.WriteEphemeris"/> writes;
/// the states given to <c>AddPropagatedStates</c> are SGP4's every 60 s over two hours with windows of shorter steps, as in
/// the measurement of the issue (one segment: 2.85e3 m off SGP4 beside a window every 0.1 s inside (3600, 3660) s, 4.29e3 m
/// with a second such window one step after it).
/// </summary>
public sealed class StoredStateSpkSegmentsTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("spk-915-");

    public StoredStateSpkSegmentsTests(ITestOutputHelper output)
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

    private static readonly Tle Iss = new("ISS", "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
        "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

    private static readonly Time Start = Iss.Epoch.ToTdb();

    private static StateVector Sgp4(double seconds) => Iss.ToStateVector(Start.AddSeconds(seconds)).ToFrame(Frame.ICRF).ToStateVector();

    private const double Bound = PropagatedEphemeris.StencilLebesgueBound;

    // The epochs (s from the start) of the cases: the 60 s grid over two hours and windows strictly inside its steps
    private static IEnumerable<double> Steps(double from, double to, double step, bool withEnds = false)
    {
        int count = (int)System.Math.Round((to - from) / step);
        for (int i = withEnds ? 0 : 1; i <= (withEnds ? count : count - 1); i++) yield return from + i * step;
    }

    internal static double[] Case(string key)
    {
        if (key == "graded")
        {
            // 60, 30, 10, 1, 10, 30 and 60 s steps
            return Steps(0, 3000, 60, true).Concat(Steps(3000, 3300, 30)).Concat(Steps(3300, 3500, 10, true)).Concat(Steps(3500, 3700, 1, true))
                .Concat(Steps(3700, 3900, 10, true)).Concat(Steps(3900, 4200, 30, true)).Concat(Steps(4200, 7200, 60, true)).Distinct().OrderBy(x => x).ToArray();
        }

        switch (key)
        {
            // Arcs whose end is one to three steps of 60 s after a denser part (#933): no 8 states of comparable steps exist
            // there, the end a truncation of the sparse steps, not a noise
            case "0.1 s then one step": return Steps(0, 30, 0.1, true).Append(90).ToArray();
            case "0.1 s then two steps": return Steps(0, 30, 0.1, true).Concat(Steps(30, 150, 60)).Append(150).ToArray();
            case "0.1 s then three steps": return Steps(0, 30, 0.1, true).Concat(Steps(30, 210, 60)).Append(210).ToArray();
            case "1 s then two steps": return Steps(0, 30, 1, true).Concat(Steps(30, 150, 60)).Append(150).ToArray();
            case "one step then 0.1 s": return Steps(60, 90, 0.1, true).Prepend(0).ToArray();
            case "two steps then 0.1 s": return Steps(120, 150, 0.1, true).Prepend(60).Prepend(0).ToArray();
            case "0.1 s, one step, 0.1 s": return Steps(0, 30, 0.1, true).Concat(Steps(90, 120, 0.1, true)).ToArray();
        }

        IEnumerable<double> dense = key switch
        {
            "2 s" => Steps(3600, 3660, 2),
            "1 s" => Steps(3600, 3660, 1),
            "0.5 s" => Steps(3600, 3660, 0.5),
            "0.1 s" => Steps(3600, 3660, 0.1),
            "0.1 s at the start" => Steps(0, 60, 0.1),
            "0.1 s at the end" => Steps(7140, 7200, 0.1),
            "0.1 s one step apart" => Steps(3600, 3660, 0.1).Concat(Steps(3720, 3780, 0.1)),
            "several" => Steps(1800, 1860, 0.5).Concat(Steps(3600, 3660, 0.1)).Concat(Steps(3720, 3780, 0.1)).Concat(Steps(5400, 5460, 1)),
            "0.1 s off the grid" => Steps(3630, 3645, 0.1, true),
            "nested" => Steps(3600, 3660, 2).Where(x => x is < 3620 or > 3630).Concat(Steps(3620, 3630, 0.1, true)),
            "a second at 0.1 s" => Steps(3600, 3601, 0.1),
            _ => throw new ArgumentException(key, nameof(key))
        };
        return Steps(0, 7200, 60, true).Concat(dense).Distinct().OrderBy(x => x).ToArray();
    }

    // The epochs read: every 0.25 s within 3 min of the steps shorter than 60 s, the quarters of those steps, every stored
    // epoch, and every 10 s over the two hours
    private static double[] ReadEpochs(double[] epochs)
    {
        var read = new SortedSet<double>();
        for (double s = 0; s <= 7200; s += 10) read.Add(s);
        foreach (var x in epochs) read.Add(x);
        for (int i = 1; i < epochs.Length; i++)
        {
            double h = epochs[i] - epochs[i - 1];
            if (h >= 59) continue;
            for (int k = 1; k < 4; k++) read.Add(epochs[i - 1] + h * k / 4);
            for (double s = System.Math.Max(0, epochs[i] - 180); s <= System.Math.Min(7200, epochs[i] + 180); s += 0.25) read.Add(s);
        }

        return read.Where(x => x >= epochs[0] && x <= epochs[^1]).ToArray();
    }

    private static Spacecraft Storing(int naifId, StateVector[] states)
    {
        var sc = new Spacecraft(naifId, $"SPK{-naifId}", 1000.0, states[0]);
        sc.AddPropagatedStates(states);
        return sc;
    }

    // The worst distances to SGP4 of spkezr's reads of a file, from the Earth in J2000; the file unloaded and deleted
    private static (double Position, double Velocity, double At) Read(FileInfo file, int naifId, double[] epochs, IReadOnlyDictionary<double, StateVector> sgp4)
    {
        SpiceApi.Instance.LoadKernels(file);
        try
        {
            double position = 0.0, velocity = 0.0, at = 0.0;
            foreach (var s in epochs)
            {
                var read = SpiceApi.Instance.ReadEphemeris(Start.AddSeconds(s), 399, naifId, Frame.ICRF, Aberration.None);
                double p = (read.Position - sgp4[s].Position).Magnitude();
                if (p > position) (position, at) = (p, s);
                velocity = System.Math.Max(velocity, (read.Velocity - sgp4[s].Velocity).Magnitude());
            }

            return (position, velocity, at);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(file);
            file.Delete();
        }
    }

    // Thresholds against SGP4 (the lines MEASURE #915), twice the worst of the reads of each kind of case, rounded up, the
    // same to four digits on Linux x64, Windows x64 and macOS arm64 (CI run 47802322252, 2026-12-07). Windows of 0.5 s and more and the graded steps: 7.833e-4 m and 8.852e-7 m/s (8.309e-4 m graded), the
    // floor of the 60 s grid; a window of 0.1 s nested in one of 2 s 1.215e-3 m, at the start of the arc 1.266e-3 m and
    // 1.428e-6 m/s. Windows of 0.1 s inside the arc: 9.074e-3 m and 1.022e-5 m/s, 0.125 s after the state at +3600 s, in
    // the step #858's thinning leaves at the edge of the window (its states 3600.1 to 3600.4 left out), of the order of the
    // managed read's (8.25e-3 m, #861); 3.5e-3 m for a second at 0.1 s and a window off the grid, 5.6e-3 m at the end
    private const double FloorPosition = 2.6e-3;
    private const double FloorVelocity = 2.9e-6;
    private const double DensePosition = 1.9e-2;
    private const double DenseVelocity = 2.1e-5;

    // An arc whose end is one to three 60 s steps after a denser part (#933, decided by S. Guillet, 2026-12-09): no window
    // of 8 states of comparable steps exists there, the end a truncation of the sparse steps, not a noise, so each case has
    // its threshold, twice its Linux x64 measurement rounded up (2026-12-09). With the balanced guards about the middle of
    // the run, then (in parentheses) the guards at a fraction of the run's step halved until 8 states (11.3.1) and the
    // managed read, which picks its stencil per epoch: one step after 30 s every 0.1 s 1.212 m and 1.391e-3 m/s (54.8 m;
    // 69.5 m), two steps 0.1092 m and 1.296e-4 m/s (116.7 m; 4.23 m), three steps 9.570e-3 m and 1.204e-5 m/s (5.16 m;
    // 0.881 m), two steps after 30 s every 1 s 0.1098 m and 1.303e-4 m/s (4.54e-3 m; 4.27 m), one step before 30 s every
    // 0.1 s 1.186 m and 1.361e-3 m/s (72.1 m; 69.5 m), two steps before it 4.455 m and 5.111e-3 m/s (3.09e-3 m; 4.23 m),
    // one step between two such windows 5.513e-3 m and 6.217e-6 m/s (1.24e-2 m; 30.3 m): at most 1.05 times the managed
    // read, where the halved fraction read from 4e-4 to 28 times it
    private static readonly Dictionary<string, (double Position, double Velocity)> End = new()
    {
        ["0.1 s then one step"] = (2.5, 2.8e-3),
        ["0.1 s then two steps"] = (0.22, 2.6e-4),
        ["0.1 s then three steps"] = (2.0e-2, 2.5e-5),
        ["1 s then two steps"] = (0.22, 2.7e-4),
        ["one step then 0.1 s"] = (2.4, 2.8e-3),
        ["two steps then 0.1 s"] = (9.0, 1.1e-2),
        ["0.1 s, one step, 0.1 s"] = (1.2e-2, 1.3e-5),
    };

    /// <summary>
    /// The cases of #915: a window every 2, 1, 0.5 and 0.1 s inside the step (3600, 3660) s, a window of 0.1 s at the start
    /// and at the end of the arc, two windows of 0.1 s one step apart, four windows, a window of 0.1 s off the grid, a
    /// window of 0.1 s nested in one of 2 s, a second at 0.1 s, steps graded from 60 to 1 s and back; and the arcs of #933
    /// whose end is one to three steps of 60 s after a dense part: 30 s of states every 0.1 s (or 1 s) that end one, two
    /// or three steps before the end of the arc, or after its start, and one step between two such windows. The SPK reads
    /// within the thresholds of SGP4, its segments chain over the arc, and every window of their coverage amplifies by at
    /// most the bound; the segments of an end of #933, and only those, hold the balanced guards, and read at most 1.05
    /// times as far off as the managed read (where the guards at a halved fraction of the step read 54.8 m and 116.7 m off
    /// for one and two steps after 0.1 s, the managed read 69.5 m and 4.23 m; 1.21 m and 0.109 m since).
    /// </summary>
    [Theory]
    [InlineData(-915101, "2 s", "floor")]
    [InlineData(-915102, "1 s", "floor")]
    [InlineData(-915103, "0.5 s", "floor")]
    [InlineData(-915104, "0.1 s", "dense")]
    [InlineData(-915105, "0.1 s at the start", "floor")]
    [InlineData(-915106, "0.1 s at the end", "dense")]
    [InlineData(-915107, "0.1 s one step apart", "dense")]
    [InlineData(-915108, "several", "dense")]
    [InlineData(-915109, "0.1 s off the grid", "dense")]
    [InlineData(-915110, "nested", "floor")]
    [InlineData(-915111, "a second at 0.1 s", "dense")]
    [InlineData(-915112, "graded", "floor")]
    [InlineData(-915113, "0.1 s then one step", "end")]
    [InlineData(-915114, "0.1 s then two steps", "end")]
    [InlineData(-915115, "0.1 s then three steps", "end")]
    [InlineData(-915116, "1 s then two steps", "end")]
    [InlineData(-915117, "one step then 0.1 s", "end")]
    [InlineData(-915118, "two steps then 0.1 s", "end")]
    [InlineData(-915119, "0.1 s, one step, 0.1 s", "end")]
    public void MixedSteps_SpkReadsSgp4(int naifId, string key, string kind)
    {
        var epochs = Case(key);
        var states = epochs.Select(Sgp4).ToArray();
        var reads = ReadEpochs(epochs);
        var sgp4 = reads.ToDictionary(x => x, Sgp4);
        var sc = Storing(naifId, states);
        var arc = Assert.Single(sc.PropagatedArcs);
        var nodes = Spacecraft.SpkNodes(arc);
        var segments = SpkSegmentation.Split(nodes, Bound);
        int balanced = CheckSegments(nodes, segments);

        // One segment of the nodes, as before the fix
        var before = new FileInfo(Path.Combine(_root.FullName, $"before{-naifId}.bsp"));
        SpkWriter.Write(before, SpkWriter.BuildType9(naifId, 1, [nodes]));
        var (beforePosition, _, _) = Read(before, naifId, reads, sgp4);

        var file = new FileInfo(Path.Combine(_root.FullName, $"{-naifId}.bsp"));
        sc.WriteEphemeris(file);
        Assert.Equal(SpkWriter.BuildType9(naifId, 1, segments), File.ReadAllBytes(file.FullName));
        var (position, velocity, at) = Read(file, naifId, reads, sgp4);
        var observer = states[0].Observer;
        double managed = reads.Max(x => (sc.GetEphemeris(Start.AddSeconds(x), observer, Frame.ICRF, Aberration.None).Position - sgp4[x].Position).Magnitude());
        _output.WriteLine($"MEASURE #915 SPK against SGP4, {key}: {position:E3} m, {velocity:E3} m/s at +{at} s, {segments.Count} segments " +
                          $"({string.Join(" ", segments.Select(x => $"[{(SpkWriter.Seconds(x.States[x.First]) - SpkWriter.Seconds(nodes[0])):F1}, {(SpkWriter.Seconds(x.States[x.Last]) - SpkWriter.Seconds(nodes[0])):F1}]"))}); " +
                          $"one segment {beforePosition:E3} m, the managed read {managed:E3} m");
        Assert.True(segments.Count > 1, key);
        Assert.Equal(kind == "end", balanced > 0);
        var (maximumPosition, maximumVelocity) = kind switch
        {
            "floor" => (FloorPosition, FloorVelocity),
            "dense" => (DensePosition, DenseVelocity),
            _ => End[key]
        };
        Assert.True(position <= maximumPosition, $"{position:E3} m");
        Assert.True(velocity <= maximumVelocity, $"{velocity:E3} m/s");
    }

    // The segments of an arc: in order, their coverages chained from its first to its last node, each run of consecutive
    // nodes, the guards outside it nodes of the arc in order, each at least the fraction of the run's end step from the one
    // before, and every window of a coverage of more than one interval within the bound
    private static int CheckSegments(StateVector[] nodes, IReadOnlyList<SpkSegment> segments)
    {
        int balancedSegments = 0;
        var index = new Dictionary<StateVector, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < nodes.Length; i++) index[nodes[i]] = i;
        int next = 0;
        foreach (var segment in segments)
        {
            var at = segment.States.Select(x => index[x]).ToArray();
            for (int k = 1; k < at.Length; k++) Assert.True(at[k] > at[k - 1]);
            Assert.Equal(next, at[segment.First]);
            Assert.Equal(segment.Last - segment.First, at[segment.Last] - at[segment.First]);
            next = at[segment.Last];
            var t = segment.States.Select(SpkWriter.Seconds).ToArray();
            double left = t[segment.First + 1] - t[segment.First], right = t[segment.Last] - t[segment.Last - 1];
            // The guards at 0.9 of the run's end steps, with the 8 states of SPICE's window (or the arc); or, at an end of the
            // arc where those leave fewer, the balanced guards of #933, each at least an eighth of its distance to the middle
            // of the run from the one before it
            bool spaced = Enumerable.Range(0, segment.First).All(k => t[k + 1] - t[k] >= SpkSegmentation.GuardSpacingFraction * left)
                          && Enumerable.Range(segment.Last + 1, t.Length - segment.Last - 1).All(k => t[k] - t[k - 1] >= SpkSegmentation.GuardSpacingFraction * right);
            double middle = 0.5 * (t[segment.First] + t[segment.Last]);
            bool balanced = Enumerable.Range(0, segment.First).All(k => t[k + 1] - t[k] >= 0.125 * (middle - t[k]))
                            && Enumerable.Range(segment.Last + 1, t.Length - segment.Last - 1).All(k => t[k] - t[k - 1] >= 0.125 * (t[k] - middle));
            bool atTheFraction = spaced && segment.States.Length >= System.Math.Min(8, nodes.Length);
            Assert.True(atTheFraction || balanced);
            if (!atTheFraction) balancedSegments++;
            if (segment.Last - segment.First > 1)
            {
                for (int j = segment.First + 1; j <= segment.Last; j++)
                {
                    Assert.True(Reference.Lebesgue(t, j) <= Bound * (1 + 1e-12), $"interval {j} of a segment");
                }
            }
        }

        Assert.Equal(nodes.Length - 1, next);
        return balancedSegments;
    }

    /// <summary>
    /// The SPK of a split arc is the file CSPICE's <c>spkw09</c> writes of the same segments, each with its coverage as
    /// <c>first</c> and <c>last</c> and its guards beyond it, byte for byte (fewer than 25 segments), and SPICE reads at the
    /// boundary between two segments the later one, the state they share: within 6e-9 m and 4.1e-12 m/s of it, twice the
    /// 2.945e-9 m and 2.046e-12 m/s measured (Linux x64), the rounding of the read of a node of 6.8e6 m by its Lagrange
    /// polynomial (<c>lgrind</c>), whose coefficients there are not exactly 1 and 0.
    /// </summary>
    [Fact]
    [Trait("Category", "Validation")]
    public void Segments_AreThoseOfSpkw09()
    {
        const int naifId = -915120;
        var states = Case("several").Select(Sgp4).ToArray();
        var sc = Storing(naifId, states);
        var nodes = Spacecraft.SpkNodes(Assert.Single(sc.PropagatedArcs));
        var segments = SpkSegmentation.Split(nodes, Bound);
        Assert.InRange(segments.Count, 2, 24);
        Assert.Contains(segments, x => x.First > 0 && x.Last < x.States.Length - 1);
        var file = new FileInfo(Path.Combine(_root.FullName, "several.bsp"));
        sc.WriteEphemeris(file);
        var reference = new FileInfo(Path.Combine(_root.FullName, "several.spkw09.bsp"));
        CspiceDirect.WriteType9(reference.FullName, naifId, segments.Select((x, k) =>
        {
            var epochs = x.States.Select(SpkWriter.Seconds).ToArray();
            var data = x.States.SelectMany(v => new[] { v.Position.X, v.Position.Y, v.Position.Z, v.Velocity.X, v.Velocity.Y, v.Velocity.Z }.Select(c => c * 1e-3)).ToArray();
            return (399, System.Math.Min(7, x.States.Length - 1), epochs[x.First], epochs[x.Last], epochs, data, $"Seg{k + 1}");
        }).ToList());
        Assert.Equal(File.ReadAllBytes(reference.FullName), File.ReadAllBytes(file.FullName));
        reference.Delete();

        SpiceApi.Instance.LoadKernels(file);
        try
        {
            double position = 0.0, velocity = 0.0;
            foreach (var boundary in segments.Skip(1).Select(x => x.States[x.First]))
            {
                var read = SpiceApi.Instance.ReadEphemeris(boundary.Epoch, 399, naifId, Frame.ICRF, Aberration.None);
                position = System.Math.Max(position, (read.Position - boundary.Position).Magnitude());
                velocity = System.Math.Max(velocity, (read.Velocity - boundary.Velocity).Magnitude());
            }

            _output.WriteLine($"MEASURE #915 SPK at the boundaries of its segments against the state they share: {position:E3} m, {velocity:E3} m/s");
            Assert.True(position <= 6e-9, $"{position:E3} m");
            Assert.True(velocity <= 4.1e-12, $"{velocity:E3} m/s");
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(file);
            file.Delete();
        }
    }

    /// <summary>
    /// Arcs whose SPICE windows keep within the bound are one segment of their own states, the same instance: grids of one
    /// step of 3 to 40 states whose first and last steps are 0.1 to 1.1 step (12.554 at most), and the 60 s grid with one
    /// state 2.6 s after the one at +1800 s (#858's pair beyond the cut). Steps graded by a factor of 3 inside an arc are
    /// too, but not within the 8 states of an end of the arc, where the window cannot be centred (steps of 10, 30, 30, 30,
    /// 60, 60 and 60 s: 60.4 in the last step): that end is a segment of its own.
    /// </summary>
    [Fact]
    public void ArcsWithinTheBound_AreOneSegment()
    {
        double worst = 0.0;
        for (int n = 3; n <= 40; n++)
        {
            for (double first = 0.1; first <= 1.1001; first += 0.1)
            {
                for (double last = 0.1; last <= 1.1001; last += 0.1)
                {
                    var t = new double[n];
                    t[1] = first;
                    for (int i = 2; i < n; i++) t[i] = t[i - 1] + 1.0;
                    t[n - 1] = t[n - 2] + last;
                    var arc = t.Select(x => Linear(60.0 * x)).ToArray();
                    Assert.Same(arc, Assert.Single(SpkSegmentation.Split(arc, Bound)).States);
                    worst = System.Math.Max(worst, Reference.MaxLebesgue(arc.Select(SpkWriter.Seconds).ToArray()));
                }
            }
        }

        _output.WriteLine($"MEASURE #915 the largest Lebesgue function of SPICE's windows on grids of one step: {worst:F3}");
        var graded = new[] { 0.0, 60, 120, 180, 240, 300, 330, 360, 390, 420, 430, 440, 450, 460, 470, 480, 490, 500, 530, 560, 590, 650, 710, 770 };
        var inside = graded.Concat(Steps(770, 1250, 60)).Append(1250).Select(Linear).ToArray();
        Assert.Same(inside, Assert.Single(SpkSegmentation.Split(inside, Bound)).States);
        var atTheEnd = graded.Select(Linear).ToArray();
        var segments = SpkSegmentation.Split(atTheEnd, Bound);
        double end = Reference.Lebesgue(atTheEnd.Select(SpkWriter.Seconds).ToArray(), atTheEnd.Length - 1);
        _output.WriteLine($"MEASURE #915 the last step of steps graded to the end of an arc: {end:F1}, {segments.Count} segments");
        Assert.Equal(2, segments.Count);
        Assert.Equal(atTheEnd.Length - 2, segments[0].Last);
        var pair = Steps(0, 3600, 60, true).Append(1802.6).OrderBy(x => x).Select(Linear).ToArray();
        Assert.Same(pair, Assert.Single(SpkSegmentation.Split(pair, Bound)).States);
        Assert.InRange(worst, 6.9, 12.6);
    }

    // A state moving on a straight line, at a given second from the start: the split reads the epochs only
    private static StateVector Linear(double seconds) =>
        new(new Vector3(7e6 + seconds, 0, 0), new Vector3(1, 0, 0), PlanetsAndMoons.EarthBody, Start.AddSeconds(seconds), Frame.ICRF);

    private const int Arcs = 200;

    /// <summary>
    /// The split against an independent statement of the rule (<see cref="Reference"/>: explicit lists of states, the
    /// Lagrange coefficients of the window computed by their products), on 200 random arcs: grids of 30 to 120 s, one to
    /// three windows of a tenth to a thousandth of the step, clusters of states a few hundredths of a step apart, at the
    /// start, inside and at the end; the same segments, state for state, and the checks of the segments.
    /// </summary>
    [Fact]
    public void Split_FollowsTheReference()
    {
        var random = new Random(915);
        int split = 0, balanced = 0;
        for (int c = 0; c < Arcs; c++)
        {
            double h = 30 + 90 * random.NextDouble();
            var epochs = new SortedSet<double>(Steps(0, 40 * h, h, true));
            for (int w = random.Next(1, 4); w > 0; w--)
            {
                double step = h / System.Math.Pow(10, 1 + 2 * random.NextDouble());
                double from = h * random.Next(0, 40) + (random.Next(2) == 0 ? 0 : h * random.NextDouble() / 2);
                double length = h * (0.2 + 2 * random.NextDouble());
                for (double x = from + step; x < System.Math.Min(from + length, 40 * h); x += step) epochs.Add(x);
            }

            for (int k = random.Next(0, 3); k > 0; k--)
            {
                double at = h * random.Next(1, 39) + h * random.NextDouble();
                for (int i = 0; i < 3; i++) epochs.Add(at + i * h * 0.03);
            }

            var (isSplit, isBalanced) = FollowsTheReference(epochs);
            if (isSplit) split++;
            if (isBalanced) balanced++;
        }

        _output.WriteLine($"MEASURE #915 the split against its reference: {split} of {Arcs} random arcs split, {balanced} with balanced guards (#933)");
        Assert.True(split >= Arcs / 2, $"{split}");
        // Their ends keep the guards at the fraction of the step, as before #933
        Assert.Equal(0, balanced);
    }

    /// <summary>
    /// The split against its reference at the short ends of #933, on 200 random arcs: one to three windows of a tenth to a
    /// thousandth of a step of 30 to 120 s, each followed or preceded by one to three steps of that step, at the start or
    /// the end of the arc, or a single step between two windows; the same segments, state for state, and the checks of the
    /// segments, the balanced guards in most arcs (161 of 200).
    /// </summary>
    [Fact]
    public void Split_FollowsTheReferenceAtShortEnds()
    {
        var random = new Random(933);
        int balanced = 0;
        for (int c = 0; c < Arcs; c++)
        {
            double h = 30 + 90 * random.NextDouble();
            var epochs = new SortedSet<double>();
            double at = 0.0;
            bool sparseFirst = random.Next(2) == 0;
            for (int w = random.Next(1, 4); w > 0; w--)
            {
                double step = h / System.Math.Pow(10, 1 + 2 * random.NextDouble());
                double length = h * (0.2 + 0.8 * random.NextDouble());
                int steps = random.Next(1, 4);
                if (sparseFirst)
                {
                    for (int i = 0; i <= steps; i++) epochs.Add(at + i * h);
                    at += steps * h;
                }

                for (double x = at; x <= at + length; x += step) epochs.Add(x);
                at += length;
                if (!sparseFirst)
                {
                    for (int i = 1; i <= steps; i++) epochs.Add(at + i * h);
                    at += steps * h;
                }
            }

            var (_, isBalanced) = FollowsTheReference(epochs);
            if (isBalanced) balanced++;
        }

        _output.WriteLine($"MEASURE #933 the split against its reference at short ends: {balanced} of {Arcs} random arcs with balanced guards");
        Assert.True(balanced >= Arcs / 2, $"{balanced}");
    }

    // The split of the nodes of the epochs as its reference splits them, and whether it splits and holds balanced guards
    private static (bool Split, bool Balanced) FollowsTheReference(IEnumerable<double> epochs)
    {
        var arc = Spacecraft.SpkNodes(epochs.Select(Linear).ToArray());
        var segments = SpkSegmentation.Split(arc, Bound);
        var expected = Reference.Split(arc, Bound);
        Assert.Equal(expected.Count, segments.Count);
        for (int k = 0; k < expected.Count; k++)
        {
            Assert.Equal(expected[k].First, segments[k].First);
            Assert.Equal(expected[k].Last, segments[k].Last);
            Assert.Equal(expected[k].States, segments[k].States);
        }

        return (segments.Count > 1, CheckSegments(arc, segments) > 0);
    }

    /// <summary>
    /// <see cref="Spacecraft.WriteKernels"/> writes the SPK of <see cref="Spacecraft.WriteEphemeris(FileInfo, Window, TimeSpan)"/>
    /// over its window at its step: the tables read at the grid (#955, C10), its nodes and its segments
    /// (<see cref="Spacecraft.SpkNodes"/>, <see cref="SpkSegmentation"/>); the tables as they are, the split arc, are
    /// <see cref="Spacecraft.WriteEphemeris(FileInfo)"/>'s.
    /// </summary>
    [Fact]
    public void WriteKernels_WritesTheSegments()
    {
        var sc = Storing(-915130, Case("0.1 s").Select(Sgp4).ToArray());
        sc.Frame.AddStateOrientationToIcrf(new StateOrientation(Quaternion.Identity, Vector3.Zero, Start, sc.Frame));
        sc.Frame.AddStateOrientationToIcrf(new StateOrientation(Quaternion.Identity, Vector3.Zero, Start.AddSeconds(7200.0), sc.Frame));
        var window = new Window(Start, Start.AddSeconds(7200.0));
        var step = TimeSpan.FromSeconds(60.0);
        var file = new FileInfo(Path.Combine(_root.FullName, "kernels.bsp"));
        sc.WriteEphemeris(file, window, step);
        var expected = File.ReadAllBytes(file.FullName);
        file.Delete();
        Assert.Equal(SpkWriter.BuildType9(sc.NaifId, 1, SpkSegmentation.Split(Spacecraft.SpkNodes(Assert.Single(sc.KernelArcs(window, step))), Bound)), expected);
        using var kernels = sc.WriteKernels(new DirectoryInfo(Path.Combine(_root.FullName, "kernels")), window, step);
        using var stream = new FileStream(kernels.Ephemeris.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        Assert.Equal(expected, memory.ToArray());
    }

    /// <summary>
    /// The segments a writer may be given: a coverage outside its states, or of a single state, is refused; a coverage of
    /// one TDB second of the file is left out, as an arc of one second.
    /// </summary>
    [Fact]
    public void Writer_ChecksTheCoverage()
    {
        var states = Steps(0, 600, 60, true).Select(Linear).ToArray();
        Assert.Throws<ArgumentException>(() => SpkWriter.BuildType9(-915140, 1, [new SpkSegment(states, 3, 3)]));
        Assert.Throws<ArgumentException>(() => SpkWriter.BuildType9(-915140, 1, [new SpkSegment(states, -1, 3)]));
        Assert.Throws<ArgumentException>(() => SpkWriter.BuildType9(-915140, 1, [new SpkSegment(states, 2, states.Length)]));
        Assert.Throws<ArgumentException>(() => SpkWriter.BuildType9(-915140, 1, [new SpkSegment([states[0]], 0, 1)]));
        Assert.Throws<ArgumentException>(() => SpkWriter.BuildType9(-915140, 1, Array.Empty<SpkSegment>()));
        Assert.Throws<ArgumentException>(() => SpkWriter.BuildType9(-915140, 1, (IReadOnlyList<SpkSegment>)null));
        var tick = new[] { states[0], Linear(1e-8), states[1] };
        Assert.Equal(SpkWriter.BuildType9(-915140, 1, [states]),
            SpkWriter.BuildType9(-915140, 1, [new SpkSegment(tick, 0, 1), new SpkSegment(states, 0, states.Length - 1)]));
    }

    /// <summary>
    /// The rule stated again, independently of <see cref="SpkSegmentation"/>: lists of states built in full, the window of
    /// an interval j the states j - 4 to j + 3 shifted inside the list, and Λ the sum of the absolute values of the
    /// Lagrange coefficients computed as products, at the 7 eighths of each interval.
    /// </summary>
    internal static class Reference
    {
        internal static double Lebesgue(double[] t, int j)
        {
            int n = t.Length, count = System.Math.Min(8, n);
            int lo = n <= 8 ? 0 : System.Math.Clamp(j - 4, 0, n - 8);
            double worst = 0.0;
            for (int m = 1; m <= 7; m++)
            {
                double x = (t[j] - t[j - 1]) * m / 8.0;
                double sum = 0.0;
                for (int i = lo; i < lo + count; i++)
                {
                    double l = 1.0;
                    for (int k = lo; k < lo + count; k++)
                    {
                        if (k != i) l *= (x - (t[k] - t[j - 1])) / (t[i] - t[k]);
                    }

                    sum += System.Math.Abs(l);
                }

                worst = System.Math.Max(worst, sum);
            }

            return worst;
        }

        internal static double MaxLebesgue(double[] t) => Enumerable.Range(1, t.Length - 1).Max(j => Lebesgue(t, j));

        internal static List<SpkSegment> Split(StateVector[] nodes, double bound)
        {
            var t = nodes.Select(SpkWriter.Seconds).ToArray();
            if (nodes.Length <= 2 || MaxLebesgue(t) <= bound) return [new SpkSegment(nodes, 0, nodes.Length - 1)];
            var segments = new List<SpkSegment>();
            int s = 0;
            while (s < nodes.Length - 1)
            {
                int e = s + 1;
                while (e < nodes.Length - 1)
                {
                    var (indices, first, last) = Extended(t, s, e + 1, bound);
                    var times = indices.Select(i => t[i]).ToArray();
                    if (Enumerable.Range(first + 1, last - first).Any(j => Lebesgue(times, j) > bound)) break;
                    e++;
                }

                var (all, f, l) = Extended(t, s, e, bound);
                int count = System.Math.Min(8, all.Count);
                int lo = all.Count <= 8 ? 0 : System.Math.Clamp(f + 1 - 4, 0, all.Count - 8);
                int hi = (all.Count <= 8 ? 0 : System.Math.Clamp(l - 4, 0, all.Count - 8)) + count - 1;
                segments.Add(new SpkSegment(all.GetRange(lo, hi - lo + 1).Select(i => nodes[i]).ToArray(), f - lo, l - lo));
                s = e;
            }

            return segments;
        }

        // The run s..e with every guard (7 on each side at most), its first and last index in the list: at 0.9 of the run's
        // end steps; where the list then holds fewer than 8 states (or than the arc), the balanced guards about the middle
        // of the run, each the nearest state outwards at least beta times its distance to the middle from the one before it,
        // beta the first of 1/8, 1/4 and 1/2 whose windows over the run are within the bound, else of the least Lebesgue
        // function, the first of the least
        private static (List<int> Indices, int First, int Last) Extended(double[] t, int s, int e, double bound)
        {
            var (indices, first, last) = WithGuards(t, s, e,
                (previous, i) => t[previous] - t[i] >= SpkSegmentation.GuardSpacingFraction * (t[s + 1] - t[s]),
                (previous, i) => t[i] - t[previous] >= SpkSegmentation.GuardSpacingFraction * (t[e] - t[e - 1]));
            if (indices.Count >= System.Math.Min(8, t.Length)) return (indices, first, last);
            double middle = 0.5 * (t[s] + t[e]), least = double.PositiveInfinity;
            (List<int>, int, int) best = default;
            foreach (double beta in new[] { 0.125, 0.25, 0.5 })
            {
                var trial = WithGuards(t, s, e, (previous, i) => t[previous] - t[i] >= beta * (middle - t[i]),
                    (previous, i) => t[i] - t[previous] >= beta * (t[i] - middle));
                var times = trial.Indices.Select(i => t[i]).ToArray();
                double lebesgue = Enumerable.Range(trial.First + 1, trial.Last - trial.First).Max(j => Lebesgue(times, j));
                if (lebesgue < least) (least, best) = (lebesgue, trial);
                if (lebesgue <= bound) break;
            }

            return best;
        }

        // The run s..e and the states outwards on each side, 7 at most, each the nearest one the rule accepts after the one
        // before it (the run's end for the first)
        private static (List<int> Indices, int First, int Last) WithGuards(double[] t, int s, int e, Func<int, int, bool> left, Func<int, int, bool> right)
        {
            var indices = new List<int>();
            for (int i = s - 1, previous = s; i >= 0 && indices.Count < 7; i--)
            {
                if (!left(previous, i)) continue;
                indices.Insert(0, i);
                previous = i;
            }

            int first = indices.Count;
            for (int i = s; i <= e; i++) indices.Add(i);
            for (int i = e + 1, previous = e, count = 0; i < t.Length && count < 7; i++)
            {
                if (!right(previous, i)) continue;
                indices.Add(i);
                previous = i;
                count++;
            }

            return (indices, first, first + e - s);
        }
    }
}
