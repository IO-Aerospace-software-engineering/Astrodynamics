// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Cosmographia;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using SpkWriter = IO.Astrodynamics.Kernels.SpkWriter;

namespace IO.Astrodynamics.Tests.Body;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The SPK of stored states a few ticks apart (#858, decided by S. Guillet, 2026-12-05): <see cref="Spacecraft.SpkNodes"/>
/// leaves out of each segment a state nearer the last state kept than <see cref="PropagatedEphemeris.StencilSpacingFraction"/>
/// of the mean spacing of the 8 states SPICE's type-9 read interpolates around it, and a state of the TDB second of the file
/// of the last one kept, the first and the last state of the arc kept. The reference is SGP4 (CSPICE <c>evsgp4_c</c>) at
/// the instant read, read by <c>spkezr</c> (<c>SpiceApi.ReadEphemeris</c>) on
/// the file <see cref="Spacecraft.WriteEphemeris"/> writes; the states given to <c>AddPropagatedStates</c> are SGP4's, as in
/// the measurement of the issue (before the fix, 6.79e3 m with a state 11 ticks after the last, 72.9 m 100 µs after it,
/// 0.304 m 11 ticks after the state at +1800 s, 2.80 m 11 ticks after the first; a pair 1 tick apart threw).
/// </summary>
public sealed class StoredStateSpkTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("spk-858-");

    public StoredStateSpkTests(ITestOutputHelper output)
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

    // The ISS of #742 and #858: its SGP4 states every 60 s over one hour from the TDB epoch of the TLE
    private static readonly Tle Iss = new("ISS", "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
        "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

    private static readonly Time Start = Iss.Epoch.ToTdb();

    private static StateVector Sgp4(in Time epoch) => Iss.ToStateVector(epoch).ToFrame(Frame.ICRF).ToStateVector();

    private static StateVector[] Grid() => Enumerable.Range(0, 61).Select(i => Sgp4(Start.AddSeconds(60.0 * i))).ToArray();

    private static Spacecraft Storing(int naifId, IEnumerable<StateVector> states)
    {
        var all = states.OrderBy(x => x.Epoch).ToArray();
        var sc = new Spacecraft(naifId, $"SPK{-naifId}", 1000.0, all[0]);
        sc.AddPropagatedStates(all);
        return sc;
    }

    // Thresholds of the SPK of this class against SGP4 (the lines MEASURE #858 SPK against SGP4), twice the worst of its
    // reads over Linux x64, Windows x64 and macOS arm64, the same on the three (CI run 47551949473, 2026-12-05), rounded up: 9.566e-4 m and 1.154e-6 m/s, a state 11 ticks or 100 µs
    // after the last left out, and the two states 1 and 2 ticks after it; the interpolation of the 60 s grid and the
    // rounding of the epochs of SGP4, within the epochs of the file (double TDB seconds), type 9 interpolating the
    // velocities on their own. Above StoredStateStencilTests.EndPosition (1.8e-3 m), the managed read's
    private const double SpkPosition = 1.92e-3;
    private const double SpkVelocity = 2.31e-6;

    // Writes the SPK of the spacecraft, loads it, reads it by spkezr from the Earth in J2000 at each epoch and returns the
    // worst distances to SGP4; the file unloaded and deleted
    private (double Position, double Velocity) SpkAgainstSgp4(Spacecraft sc, IEnumerable<Time> epochs)
    {
        var file = new FileInfo(Path.Combine(_root.FullName, $"{sc.Name}.bsp"));
        sc.WriteEphemeris(file);
        SpiceApi.Instance.LoadKernels(file);
        try
        {
            double position = 0.0, velocity = 0.0;
            foreach (var epoch in epochs)
            {
                var read = SpiceApi.Instance.ReadEphemeris(epoch, 399, sc.NaifId, Frame.ICRF, Aberration.None);
                var sgp4 = Sgp4(epoch);
                position = System.Math.Max(position, (read.Position - sgp4.Position).Magnitude());
                velocity = System.Math.Max(velocity, (read.Velocity - sgp4.Velocity).Magnitude());
            }

            return (position, velocity);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(file);
            file.Delete();
        }
    }

    // Every second (or every step given) over the 120 s on each side of the pair, inside the hour, and the epochs of the pair
    private static IEnumerable<Time> Around(double at, StateVector extra, double step = 1.0)
    {
        for (double s = System.Math.Max(0.0, at - 120.0); s <= System.Math.Min(3600.0, at + 120.0); s += step)
        {
            yield return Start.AddSeconds(s);
        }

        yield return Start.AddSeconds(at);
        yield return extra.Epoch;
    }

    /// <summary>
    /// The cases of #858: the ISS's SGP4 states every 60 s over one hour, plus one 11 ticks, 100 µs or 1 s after the last,
    /// 11 ticks after the state at +1800 s and 11 ticks after the first. The SPK reads within <see cref="SpkPosition"/> and
    /// <see cref="SpkVelocity"/> of SGP4 at every epoch read, the epochs of the pair included (at a stored epoch left out,
    /// SPICE interpolates the others), its segment covers the first and the last stored epochs, and it holds one state
    /// fewer than the stored states, the first and the last among them.
    /// </summary>
    [Theory]
    [InlineData(-858101, 3600.0, 0.0000011)]
    [InlineData(-858102, 3600.0, 0.0001)]
    [InlineData(-858103, 3600.0, 1.0)]
    [InlineData(-858104, 1800.0, 0.0000011)]
    [InlineData(-858105, 0.0, 0.0000011)]
    public void NearPair_SpkReadsSgp4(int naifId, double at, double delta)
    {
        var extra = Sgp4(Start.AddSeconds(at + delta));
        var sc = Storing(naifId, Grid().Append(extra));
        var arc = Assert.Single(sc.PropagatedArcs);
        Assert.Equal(62, arc.Length);

        var nodes = Spacecraft.SpkNodes(arc);
        Assert.Equal(61, nodes.Length);
        Assert.Same(arc[0], nodes[0]);
        Assert.Same(arc[^1], nodes[^1]);

        var (position, velocity) = SpkAgainstSgp4(sc, Around(at, extra));
        _output.WriteLine($"MEASURE #858 SPK against SGP4, a state {delta:E2} s after +{at} s: {position:E3} m, {velocity:E3} m/s");
        Assert.True(position <= SpkPosition, $"{position:E3} m");
        Assert.True(velocity <= SpkVelocity, $"{velocity:E3} m/s");

        // The segment covers the stored states: its summary holds the TDB seconds of the first and the last stored epochs
        var bytes = ReadShared(WrittenFile(sc).FullName);
        var (start, end, count) = Segment(bytes);
        Assert.Equal(SpkWriter.Seconds(arc[0]), start);
        Assert.Equal(SpkWriter.Seconds(arc[^1]), end);
        Assert.Equal(61, count);
    }

    // Thresholds of a pair just beyond the cut (the lines MEASURE #858 SPK against SGP4, a pair beyond the cut), twice the
    // worst of its reads over Linux x64, Windows x64 and macOS arm64, the same on the three (CI run 47551949473, 2026-12-05), rounded up: 5.579e-3 m and 6.289e-6 m/s, 2.6 s after the state
    // at +1800 s (the managed read 1.456e-3 m; 2.186e-3 m in SPICE and 7.594e-4 m managed 2.7 s after the last). The pair is
    // written, as decided, and both reads amplify the error of its states, SPICE's up to about 4 times the managed read's
    private const double BeyondCutPosition = 1.12e-2;
    private const double BeyondCutVelocity = 1.26e-5;

    /// <summary>
    /// A pair just beyond the cut (#858's review): a state 2.6 s after the state at +1800 s and 2.7 s after the last, above
    /// a twentieth of the mean spacing of their 8-state windows (2.571 s and 2.590 s), is written, the segment holding the
    /// 62 states; SPICE then reads it, every 0.5 s over the 120 s on each side of the pair, within
    /// <see cref="BeyondCutPosition"/> and <see cref="BeyondCutVelocity"/> of SGP4, above the error of a pair left out and
    /// of the managed read, which reads its own 8 nearest states.
    /// </summary>
    [Theory]
    [InlineData(-858112, 1800.0, 2.6)]
    [InlineData(-858113, 3600.0, 2.7)]
    public void PairBeyondTheCut_IsWritten(int naifId, double at, double delta)
    {
        var extra = Sgp4(Start.AddSeconds(at + delta));
        var sc = Storing(naifId, Grid().Append(extra));
        var arc = Assert.Single(sc.PropagatedArcs);
        Assert.Same(arc, Spacecraft.SpkNodes(arc));

        var epochs = Around(at, extra, 0.5).ToArray();
        double managed = epochs.Max(epoch => (sc.GetEphemeris(epoch, arc[0].Observer, Frame.ICRF, Aberration.None).Position - Sgp4(epoch).Position).Magnitude());
        var (position, velocity) = SpkAgainstSgp4(sc, epochs);
        _output.WriteLine($"MEASURE #858 SPK against SGP4, a pair beyond the cut, {delta} s after +{at} s: {position:E3} m, {velocity:E3} m/s (managed read {managed:E3} m)");
        Assert.True(position <= BeyondCutPosition, $"{position:E3} m");
        Assert.True(velocity <= BeyondCutVelocity, $"{velocity:E3} m/s");
    }

    /// <summary>
    /// The states without the extra one, the reference of the cases: an SPK of a 60 s grid, written whole (the same
    /// instance), its read against SGP4 within the same thresholds.
    /// </summary>
    [Fact]
    public void GridAlone_IsWrittenWhole()
    {
        var sc = Storing(-858106, Grid());
        var arc = Assert.Single(sc.PropagatedArcs);
        Assert.Same(arc, Spacecraft.SpkNodes(arc));
        var (position, velocity) = SpkAgainstSgp4(sc, Enumerable.Range(3480, 121).Select(s => Start.AddSeconds(s)));
        _output.WriteLine($"MEASURE #858 SPK against SGP4, the grid alone: {position:E3} m, {velocity:E3} m/s");
        Assert.True(position <= SpkPosition, $"{position:E3} m");
        Assert.True(velocity <= SpkVelocity, $"{velocity:E3} m/s");
    }

    /// <summary>
    /// Two states 1 and 2 ticks after the last (a pair of one double of the file, 1.2e-7 s here, which threw
    /// <see cref="ArgumentException"/> "not strictly increasing"): written, the last state at the end of the segment, the
    /// read as that of the grid alone.
    /// </summary>
    [Fact]
    public void ClusterOfTicks_IsWritten()
    {
        var grid = Grid();
        var last = grid[^1].Epoch;
        var cluster = new[] { Sgp4(last.Add(TimeSpan.FromTicks(1))), Sgp4(last.Add(TimeSpan.FromTicks(2))) };
        var sc = Storing(-858107, grid.Concat(cluster));
        var arc = Assert.Single(sc.PropagatedArcs);
        Assert.Equal(63, arc.Length);
        Assert.Throws<ArgumentException>(() => SpkWriter.BuildType9(sc.NaifId, 1, [arc]));

        var nodes = Spacecraft.SpkNodes(arc);
        Assert.Equal(61, nodes.Length);
        Assert.Same(arc[^1], nodes[^1]);
        var (position, velocity) = SpkAgainstSgp4(sc, Around(3600.0, cluster[^1]).Append(cluster[0].Epoch));
        _output.WriteLine($"MEASURE #858 SPK against SGP4, two states 1 and 2 ticks after the last: {position:E3} m, {velocity:E3} m/s");
        Assert.True(position <= SpkPosition, $"{position:E3} m");
        Assert.True(velocity <= SpkVelocity, $"{velocity:E3} m/s");
    }

    /// <summary>
    /// States 1 tick apart at every spacing, which no fraction of the spacing leaves out: those of the TDB second of the file
    /// of the last state kept are merged (8 states over 7 ticks, at most 7 doubles of 1.2e-7 s, so one pair at least), the
    /// segment's epochs strictly increasing, the first and the last state kept; an arc of two states is returned as given.
    /// </summary>
    [Fact]
    public void StatesOfOneDouble_AreMerged()
    {
        var t = Start.AddSeconds(1800.0);
        var arc = Enumerable.Range(0, 8).Select(i => Sgp4(t.Add(TimeSpan.FromTicks(i)))).ToArray();
        Assert.Contains(Enumerable.Range(1, 7), i => SpkWriter.Seconds(arc[i]) == SpkWriter.Seconds(arc[i - 1]));
        Assert.Throws<ArgumentException>(() => SpkWriter.BuildType9(-858108, 1, [arc]));

        var nodes = Spacecraft.SpkNodes(arc);
        Assert.Same(arc[0], nodes[0]);
        Assert.Same(arc[^1], nodes[^1]);
        Assert.True(nodes.Length < arc.Length);
        for (int i = 1; i < nodes.Length; i++)
        {
            Assert.True(SpkWriter.Seconds(nodes[i]) > SpkWriter.Seconds(nodes[i - 1]), $"node {i}");
        }

        var sc = Storing(-858108, arc);
        var file = new FileInfo(Path.Combine(_root.FullName, "ticks.bsp"));
        sc.WriteEphemeris(file);
        var (start, end, count) = Segment(ReadShared(file.FullName));
        Assert.Equal(SpkWriter.Seconds(arc[0]), start);
        Assert.Equal(SpkWriter.Seconds(arc[^1]), end);
        Assert.Equal(nodes.Length, count);
        file.Delete();

        var two = new[] { arc[0], arc[1] };
        Assert.Same(two, Spacecraft.SpkNodes(two));
    }

    /// <summary>
    /// Evenly spaced states, at 1 s and at 60 s, and states at random steps of 0.5 to 10 s, never nearer than a twentieth of
    /// the spacing of 8 of them: returned as given, the same instance, so their file is unchanged.
    /// </summary>
    [Fact]
    public void SpacedStates_AreReturnedAsGiven()
    {
        var oneSecond = Enumerable.Range(0, 200).Select(i => Sgp4(Start.AddSeconds(i))).ToArray();
        Assert.Same(oneSecond, Spacecraft.SpkNodes(oneSecond));
        var grid = Grid();
        Assert.Same(grid, Spacecraft.SpkNodes(grid));
        var random = new Random(858);
        double s = 0.0;
        var steps = new List<StateVector>();
        for (int i = 0; i < 300; i++)
        {
            s += 0.5 + 9.5 * random.NextDouble();
            steps.Add(Sgp4(Start.AddSeconds(s)));
        }

        var stepped = steps.ToArray();
        Assert.Same(stepped, Spacecraft.SpkNodes(stepped));
    }

    /// <summary>
    /// An arc of mixed steps (#858's review): two hours of 60 s states with 59 states at 1 s inside the step after +3600 s.
    /// States at the edges of the dense part, whose 8 states mix both steps, are left out (2 of the 180, the first state at
    /// 1 s and the 60 s state after the last one: the mean spacing of their window is above 20 s), the others kept, and
    /// SPICE reads the SPK within the thresholds over the dense part and the steps around it.
    /// </summary>
    [Fact]
    public void MixedSteps_LoseStatesAtTheEdgesOfTheDensePart()
    {
        var sparse = Enumerable.Range(0, 121).Select(i => Sgp4(Start.AddSeconds(60.0 * i)));
        var dense = Enumerable.Range(1, 59).Select(i => Sgp4(Start.AddSeconds(3600.0 + i)));
        var sc = Storing(-858111, sparse.Concat(dense));
        var arc = Assert.Single(sc.PropagatedArcs);
        Assert.Equal(180, arc.Length);
        var nodes = Spacecraft.SpkNodes(arc);
        var left = arc.Except(nodes).Select(x => (x.Epoch - Start).TotalSeconds).ToArray();
        _output.WriteLine($"Mixed steps: {arc.Length} states, {nodes.Length} written, left out at {string.Join(", ", left.Select(x => $"+{x:F0} s"))}");
        Assert.Equal(178, nodes.Length);
        Assert.All(left, x => Assert.True(x is > 3600.5 and < 3603.5 or > 3656.5 and < 3660.5, $"+{x} s"));

        var (position, velocity) = SpkAgainstSgp4(sc, Enumerable.Range(3480, 301).Select(x => Start.AddSeconds(x)));
        _output.WriteLine($"MEASURE #858 SPK against SGP4, mixed steps: {position:E3} m, {velocity:E3} m/s");
        Assert.True(position <= SpkPosition, $"{position:E3} m");
        Assert.True(velocity <= SpkVelocity, $"{velocity:E3} m/s");
    }

    // The ArcRun cases whose outputs come nearest to an impulse or to each other (those of StoredStateStencilTests)
    public static IEnumerable<object[]> ArcCases() => new[]
    {
        "Timed-1|RK78|10|Propagate|ICRF|Earth", "Timed-0.1|RK78|10|Propagate|ICRF|Earth", "Timed+0.000003|RK78|60|Propagate|ICRF|Earth",
        "Chain4|VVd|10|Scenario|ICRF|Earth", "Apogee|VV|10|Propagate|ICRF|SSB"
    }.Select(x => new object[] { x });

    /// <summary>
    /// Propagations with impulses, on the paths that put outputs nearest to an impulse: every arc returned as given, the
    /// same instance, and the SPK byte for byte the writer's file of the stored arcs (the arc of one state after an impulse
    /// at the end left out, #575), as before #858.
    /// </summary>
    [Theory]
    [MemberData(nameof(ArcCases))]
    public void PropagatedArcs_WriteUnchangedBytes(string key)
    {
        int index = Array.IndexOf(PropagatedArcsTests.AllCases, key);
        Assert.True(index >= 0, key);
        using var run = PropagatedArcsTests.ArcRun.Run(-(858200 + index), key, false);
        var arcs = run.Spacecraft.PropagatedArcs;
        Assert.True(arcs.Count >= 2, key);
        foreach (var arc in arcs) Assert.Same(arc, Spacecraft.SpkNodes(arc));
        var stored = arcs.Where((arc, k) => !(k > 0 && arc.Length == 1 && arc[0].Epoch == arcs[k - 1][^1].Epoch)).ToArray();
        var file = new FileInfo(Path.Combine(_root.FullName, $"run{index}.bsp"));
        run.Spacecraft.WriteEphemeris(file);
        Assert.Equal(SpkWriter.BuildType9(run.Spacecraft.NaifId, 1, stored), ReadShared(file.FullName));
        file.Delete();
    }

    /// <summary>
    /// <see cref="Spacecraft.WriteKernels"/> writes the SPK of <see cref="Spacecraft.WriteEphemeris"/>, the state 11 ticks
    /// after the last left out, and SPICE reads it within the thresholds, position and velocity, through the loaded set.
    /// </summary>
    [Fact]
    public void WriteKernels_LeavesTheNearStateOut()
    {
        var extra = Sgp4(Start.AddSeconds(3600.0 + 1.1e-6));
        var sc = Storing(-858109, Grid().Append(extra));
        sc.Frame.AddStateOrientationToIcrf(new StateOrientation(Quaternion.Identity, Vector3.Zero, Start, sc.Frame));
        sc.Frame.AddStateOrientationToIcrf(new StateOrientation(Quaternion.Identity, Vector3.Zero, Start.AddSeconds(3600.0), sc.Frame));
        var file = new FileInfo(Path.Combine(_root.FullName, "single.bsp"));
        sc.WriteEphemeris(file);
        var expected = ReadShared(file.FullName);
        file.Delete();
        Assert.Equal(61, Segment(expected).Count);

        double position = 0.0, velocity = 0.0;
        using (var kernels = sc.WriteKernels(new DirectoryInfo(Path.Combine(_root.FullName, "kernels"))))
        {
            Assert.Equal(expected, ReadShared(kernels.Ephemeris.FullName));
            foreach (var epoch in Around(3600.0, extra))
            {
                var read = SpiceApi.Instance.ReadEphemeris(epoch, 399, sc.NaifId, Frame.ICRF, Aberration.None);
                var sgp4 = Sgp4(epoch);
                position = System.Math.Max(position, (read.Position - sgp4.Position).Magnitude());
                velocity = System.Math.Max(velocity, (read.Velocity - sgp4.Velocity).Magnitude());
            }
        }

        _output.WriteLine($"MEASURE #858 SPK against SGP4, WriteKernels: {position:E3} m, {velocity:E3} m/s");
        Assert.True(position <= SpkPosition, $"{position:E3} m");
        Assert.True(velocity <= SpkVelocity, $"{velocity:E3} m/s");
    }

    /// <summary>
    /// The Cosmographia export writes the SPK of <see cref="Spacecraft.WriteEphemeris"/>: a simulated spacecraft whose
    /// trajectory is replaced by tables, its solution sampled every 60 s and one more state 11 ticks after the last, which
    /// the export leaves out. A spacecraft that holds a solution refuses tables (#955, C5), so the solution is dropped by
    /// the internal re-arm first, its attitude record given back as it was.
    /// </summary>
    [Fact]
    public async Task Export_LeavesTheNearStateOut()
    {
        var earth = TestHelpers.EarthAtJ2000;
        var start = Time.J2000Tdb.AddYears(21);
        var window = new Window(start, start.AddMinutes(10.0));
        var scenario = new Astrodynamics.Mission.Scenario("Export", new Astrodynamics.Mission.Mission("Spk858"), window);
        scenario.AddCelestialItem(earth);
        var sc = new Spacecraft(-858110, "SC858", 1000.0,
            new KeplerianElements(6800000.0, 0.0, 0.5, 0.0, 0.0, 0.0, earth, Time.J2000Tdb, Frame.ICRF), 2000.0, new Clock("CLK858", 65536));
        scenario.AddSpacecraft(sc);
        scenario.Simulate(new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) }, OutputStep = TimeSpan.FromSeconds(60.0) });
        var states = sc.LastPropagation.Sample(window, TimeSpan.FromSeconds(60.0));
        var attitudes = sc.Frame.AttitudeNodes().ToArray();
        sc.DropTrajectoryAndAttitudes();
        var last = states[^1];
        sc.AddPropagatedStates([.. states, new StateVector(last.Position + last.Velocity * 1.1e-6, last.Velocity, last.Observer, last.Epoch.Add(TimeSpan.FromTicks(11)), last.Frame)]);
        foreach (var attitude in attitudes)
        {
            sc.Frame.AddStateOrientationToIcrf(new StateOrientation(attitude.Rotation, Vector3.Zero, attitude.Epoch, sc.Frame));
        }

        var arc = Assert.Single(sc.PropagatedArcs);
        Assert.Equal(12, arc.Length);

        var file = new FileInfo(Path.Combine(_root.FullName, "sc858.bsp"));
        sc.WriteEphemeris(file);
        var expected = ReadShared(file.FullName);
        file.Delete();
        Assert.Equal(11, Segment(expected).Count);

        var output = Directory.CreateDirectory(Path.Combine(_root.FullName, "export"));
        await new CosmographiaExporter().ExportAsync(scenario, output);
        var exported = Directory.EnumerateFiles(Path.Combine(output.FullName, "Spk858_Export", "Spacecrafts", "SC858", "Ephemeris")).Single();
        Assert.Equal(expected, ReadShared(exported));
    }

    private FileInfo WrittenFile(Spacecraft sc)
    {
        var file = new FileInfo(Path.Combine(_root.FullName, $"{sc.Name}.layout.bsp"));
        sc.WriteEphemeris(file);
        return file;
    }

    // The bytes of a file SPICE may hold: CSPICE opens a binary kernel it loads read-write on Windows, so a read must share
    // writing (FileShare.ReadWrite, as WriteKernelsTests and KernelShadowing), or it fails with a sharing violation
    private static byte[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    // The first segment of a file of the managed writer: its start and end, the TDB seconds of the summary (the second
    // record of the file), and its number of states, the last double of its data
    private static (double Start, double End, int Count) Segment(byte[] bytes)
    {
        Assert.Equal(1.0, BinaryPrimitives.ReadDoubleLittleEndian(bytes.AsSpan(1024 + 16)));
        double start = BinaryPrimitives.ReadDoubleLittleEndian(bytes.AsSpan(1024 + 24));
        double end = BinaryPrimitives.ReadDoubleLittleEndian(bytes.AsSpan(1024 + 32));
        int last = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(1024 + 24 + 36));
        return (start, end, (int)BinaryPrimitives.ReadDoubleLittleEndian(bytes.AsSpan(8 * (last - 1))));
    }
}
