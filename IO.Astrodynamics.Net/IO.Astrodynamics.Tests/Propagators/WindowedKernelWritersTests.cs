// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Cosmographia;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The kernels of a spacecraft over a window at a step (#955, C10, decided by S. Guillet, 2026-12-11):
/// <see cref="Spacecraft.WriteEphemeris(FileInfo, Window, TimeSpan)"/>, <see cref="Spacecraft.WriteOrientation(FileInfo, Window, TimeSpan)"/>,
/// <see cref="Spacecraft.WriteKernels(DirectoryInfo, Window, TimeSpan)"/> and
/// <see cref="CosmographiaExporter.ExportAsync(Scenario, DirectoryInfo, TimeSpan)"/>. The references are the solution
/// (<see cref="PropagationSolution.GetStateVector"/>), the states of the integrator at an impulse and the law of the
/// attitude on the solution (<see cref="SpacecraftFrame.GetStateOrientationToIcrf"/>), never a former file: the files of
/// 12.0.0 are not those of 11.x (the grid in the scale of the window, its end appended however close).
/// </summary>
public sealed class WindowedKernelWritersTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("kernels-955-");

    private static readonly Time Start = new(2024, 3, 1, 0, 0, 0, TimeScale.TDB);

    public WindowedKernelWritersTests(ITestOutputHelper output)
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

    // A LEO about the point-mass Earth, a = 6 800 km, e = 0.001, i = 51.6°
    private static Spacecraft NewLeo(int naifId, params Maneuver.Maneuver[] plan)
    {
        var earth = PlanetsAndMoons.EarthBody;
        var orbit = new KeplerianElements(6800000.0, 0.001, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.3, 0.2, 0.1, earth,
            Start, Frame.ICRF);
        var spacecraft = new Spacecraft(naifId, $"WIN{-naifId}", 1000.0, orbit, clock: new Clock($"WIN{-naifId}_CLK", 65536));
        if (plan.Length > 0)
        {
            var tank = new FuelTank("tank", 1000.0, 1000.0);
            spacecraft.AddFuelTank(tank);
            spacecraft.AddEngine(new Engine("engine", 300.0, 10.0, tank));
            spacecraft.SetManeuvers(plan);
        }

        return spacecraft;
    }

    private static readonly PropagationOptions Rk78 = new()
        { CovariancePropagation = Propagator.Variational.CovariancePropagationOptions.None };

    // The SPK of the call read by SPICE (spkezr, SpiceApi.ReadEphemeris) every 7.3 s over the window against the solution,
    // in ICRF about the Earth: the largest position and velocity differences
    private (double Position, double Velocity) SpkAgainstSolution(Spacecraft spacecraft, PropagationSolution solution,
        Window window, TimeSpan step, string name)
    {
        var file = new FileInfo(Path.Combine(_root.FullName, name + ".bsp"));
        spacecraft.WriteEphemeris(file, window, step);
        SpiceApi.Instance.LoadKernels(file);
        try
        {
            double position = 0.0, velocity = 0.0;
            foreach (var epoch in window.Sample(TimeSpan.FromSeconds(7.3)))
            {
                var read = SpiceApi.Instance.ReadEphemeris(epoch, PlanetsAndMoons.EarthBody.NaifId, spacecraft.NaifId,
                    Frame.ICRF, Aberration.None);
                var reference = solution.GetStateVector(epoch);
                position = System.Math.Max(position, (read.Position - reference.Position).Magnitude());
                velocity = System.Math.Max(velocity, (read.Velocity - reference.Velocity).Magnitude());
            }

            return (position, velocity);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(file);
        }
    }

    [Fact]
    public void WriteEphemeris_ReadsTheSolutionAtTheGridOfTheWindow_FirstAndLastStatesAtItsEnds()
    {
        var spacecraft = NewLeo(-955001);
        var window = new Window(Start, Start.AddHours(3.0));
        var solution = spacecraft.Propagate(window, Rk78);

        // A window inside the propagation, in UTC, of a length that the step does not divide: its grid is that of the window
        var inner = new Window(Start.AddMinutes(7.0).ToUtc(), Start.AddMinutes(97.5).ToUtc());
        var step = TimeSpan.FromSeconds(60.0);
        var arcs = spacecraft.KernelArcs(inner, step);
        var states = Assert.Single(arcs);
        var grid = inner.Sample(step, includeEnd: true).ToArray();
        Assert.Equal(grid.Length, states.Length);
        for (int i = 0; i < grid.Length; i++)
        {
            LabelAssert.Equal(grid[i], states[i].Epoch);
            var reference = solution.GetStateVector(grid[i]);
            Assert.Equal(reference.Position, states[i].Position);
            Assert.Equal(reference.Velocity, states[i].Velocity);
        }

        LabelAssert.Equal(inner.EndDate, states[^1].Epoch);
        Assert.Equal(TimeScale.UTC, states[1].Epoch.Scale);
    }

    // The error of the SPK against the solution at 60 s and 300 s in LEO, the rows of M3 of the design of #955 (1.2 mm and
    // 20 m over a day with EGM2008 10×10, the Moon and the Sun; here three hours about a point-mass Earth). Thresholds:
    // twice the worst over Linux x64, Windows x64 and macOS arm64, rounded up at the second digit: 3.777e-4 m and
    // 4.350e-7 m/s at 60 s, 18.61 m and 2.215e-2 m/s at 300 s, the same on the three (CI run 48975625243)
    [Fact]
    public void WriteEphemeris_ItsErrorAgainstTheSolution_IsThatOfItsStep()
    {
        var spacecraft = NewLeo(-955002);
        var window = new Window(Start, Start.AddHours(3.0));
        var solution = spacecraft.Propagate(window, Rk78);

        var (p60, v60) = SpkAgainstSolution(spacecraft, solution, window, TimeSpan.FromSeconds(60.0), "step60");
        var (p300, v300) = SpkAgainstSolution(spacecraft, solution, window, TimeSpan.FromSeconds(300.0), "step300");
        _output.WriteLine($"MEASURE #955 SPK against the solution, LEO 60 s: {p60:E3} m, {v60:E3} m/s");
        _output.WriteLine($"MEASURE #955 SPK against the solution, LEO 300 s: {p300:E3} m, {v300:E3} m/s");
        Assert.True(p60 < SpkLeo60Position, $"{p60:E3} m at 60 s");
        Assert.True(v60 < SpkLeo60Velocity, $"{v60:E3} m/s at 60 s");
        Assert.True(p300 > 100.0 * p60, $"{p300:E3} m at 300 s against {p60:E3} m at 60 s");
    }

    private const double SpkLeo60Position = 7.6e-4;
    private const double SpkLeo60Velocity = 8.7e-7;

    // The velocity SPICE reads 1 µs before an impulse and at it, against the solution: 3.938e-7 m/s and 9.095e-13 m/s on
    // the three platforms (CI run 48975625243), twice that, rounded up at the second digit
    private const double SpkBeforeImpulseVelocity = 7.9e-7;
    private const double SpkAtImpulseVelocity = 1.9e-12;

    // The SPK of WriteKernels at its nodes against the solution, 2.871e-9 m on the three platforms (CI run 48975625243),
    // twice that, rounded up at the second digit
    private const double WriteKernelsNodePosition = 5.8e-9;

    [Fact]
    public void WriteEphemeris_AnImpulseInsideTheWindow_SplitsTheArcsWithTheStatesOfTheIntegrator()
    {
        var spacecraft = NewLeo(-955003, new ApogeeHeightManeuver(7300000.0, minEpoch: Start.AddMinutes(20.0)));
        var window = new Window(Start, Start.AddHours(3.0));
        var solution = spacecraft.Propagate(window, Rk78);
        var impulse = Assert.Single(solution.Maneuvers);
        var tc = impulse.Epoch;

        // A step of 7 min that does not fall on the impulse
        var step = TimeSpan.FromMinutes(7.0);
        var arcs = spacecraft.KernelArcs(window, step);
        Assert.Equal(2, arcs.Count);
        LabelAssert.Equal(tc, arcs[0][^1].Epoch);
        LabelAssert.Equal(tc, arcs[1][0].Epoch);
        var after = solution.GetStateVector(tc);
        Assert.Equal(after.Position, arcs[1][0].Position);
        Assert.Equal(after.Velocity, arcs[1][0].Velocity);
        double jump = (arcs[1][0].Velocity - arcs[0][^1].Velocity).Magnitude();
        Assert.Equal(impulse.DeltaV.Magnitude(), jump, 1e-6);

        // SPICE reads the state before the impulse 1 µs before it and the state after it at its epoch
        var file = new FileInfo(Path.Combine(_root.FullName, "impulse.bsp"));
        spacecraft.WriteEphemeris(file, window, step);
        SpiceApi.Instance.LoadKernels(file);
        try
        {
            var before = SpiceApi.Instance.ReadEphemeris(tc.AddSeconds(-1e-6), PlanetsAndMoons.EarthBody.NaifId,
                spacecraft.NaifId, Frame.ICRF, Aberration.None);
            var at = SpiceApi.Instance.ReadEphemeris(tc, PlanetsAndMoons.EarthBody.NaifId, spacecraft.NaifId, Frame.ICRF,
                Aberration.None);
            double beforeError = (before.Velocity - solution.GetStateVector(tc.AddSeconds(-1e-6)).Velocity).Magnitude();
            double atError = (at.Velocity - after.Velocity).Magnitude();
            _output.WriteLine($"MEASURE #955 SPK across an impulse at a 7 min step: before {beforeError:E3} m/s, at {atError:E3} m/s");
            Assert.True(beforeError < SpkBeforeImpulseVelocity, $"{beforeError:E3} m/s before the impulse");
            Assert.True(atError < SpkAtImpulseVelocity, $"{atError:E3} m/s at the impulse");
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(file);
        }
    }

    [Fact]
    public void WriteOrientation_TheNodesAreTheLawAtTheGrid_TheAttitudeInForceAtTheStartAndTheEnd()
    {
        var earth = PlanetsAndMoons.EarthBody;
        var spacecraft = NewLeo(-955004, new NadirAttitude(Start.AddMinutes(10.0), TimeSpan.Zero, earth));
        var window = new Window(Start, Start.AddHours(1.0));
        spacecraft.Propagate(window, Rk78);

        // A window that starts before the activation: the identity, then the law from its activation
        var inner = new Window(Start.AddMinutes(5.0), Start.AddMinutes(25.5));
        var step = TimeSpan.FromSeconds(60.0);
        var frame = (SpacecraftFrame)spacecraft.Frame;
        var nodes = frame.AttitudeNodes(inner, step);
        LabelAssert.Equal(inner.StartDate, nodes[0].Epoch);
        Assert.Equal(Quaternion.Identity, nodes[0].Rotation);
        LabelAssert.Equal(inner.EndDate, nodes[^1].Epoch);
        Assert.Contains(nodes, n => n.Epoch == Start.AddMinutes(10.0));
        foreach (var node in nodes.Where(n => n.Epoch >= Start.AddMinutes(10.0)))
        {
            var law = frame.GetStateOrientationToIcrf(node.Epoch);
            Assert.Equal(law.Rotation, node.Rotation);
        }

        // Every epoch of the grid inside the interval of the law is a node
        foreach (var epoch in inner.Sample(step, includeEnd: true).Where(e => (e - Start.AddMinutes(10.0)).TotalSeconds > 2e-6))
        {
            Assert.Contains(nodes, n => n.Epoch == epoch);
        }
    }

    // An activation within 2 µs before the end of the window is one epoch with that end: the CK ends at the end of the window
    // with the law then in force (review of #955 PR 3: its node was the activation, the end left out, the CK up to 2 µs short)
    [Theory]
    [InlineData(0.5e-6)]
    [InlineData(1.0e-6)]
    [InlineData(1.9e-6)]
    public void WriteOrientation_AnActivationJustBeforeTheEndOfTheWindow_TheLastNodeIsTheEnd(double after)
    {
        var earth = PlanetsAndMoons.EarthBody;
        var activation = Start.AddMinutes(10.0);
        var spacecraft = NewLeo(-955012, new NadirAttitude(activation, TimeSpan.Zero, earth));
        spacecraft.Propagate(new Window(Start, Start.AddMinutes(20.0)), Rk78);
        var frame = (SpacecraftFrame)spacecraft.Frame;
        var window = new Window(Start, activation.AddSeconds(after));
        var nodes = frame.AttitudeNodes(window, TimeSpan.FromSeconds(60.0));
        LabelAssert.Equal(window.EndDate, nodes[^1].Epoch);
        Assert.Equal(frame.GetStateOrientationToIcrf(window.EndDate).Rotation, nodes[^1].Rotation);
        for (int i = 1; i < nodes.Count; i++)
        {
            Assert.True((nodes[i].Epoch - nodes[i - 1].Epoch).TotalSeconds >= SpacecraftFrame.DiscreteChangeLead, $"nodes {i - 1} and {i}");
        }

        var ck = new FileInfo(Path.Combine(_root.FullName, $"end{after:E0}.bc"));
        SpiceApi.Instance.LoadKernels(WriteClock(spacecraft));
        try
        {
            spacecraft.WriteOrientation(ck, window, TimeSpan.FromSeconds(60.0));
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(ClockFile(spacecraft));
        }

        Assert.True(ck.Exists);
    }

    private FileInfo ClockFile(Spacecraft spacecraft) => new(Path.Combine(_root.FullName, spacecraft.Name + ".tsc"));

    private FileInfo WriteClock(Spacecraft spacecraft)
    {
        var file = ClockFile(spacecraft);
        spacecraft.Clock.Write(file);
        return file;
    }

    [Fact]
    public void Scenario_AWindowOfFewerThan500Ticks_PropagatesItsStarsAtOneTick()
    {
        var window = new Window(Start, Start.AddTicks(300));
        var scenario = new Scenario("Win955s", new IO.Astrodynamics.Mission.Mission("Win955s"), window);
        var star = new Star(955, "star955", 1E+30, "spec", 2, 0.3792, IO.Astrodynamics.Coordinates.Equatorial.FromRightAscensionDeclination(1, 1, Start),
            0.1, 0.1, 0, 0, 0, 0, Start);
        scenario.AddStar(star);
        scenario.Simulate();
        Assert.True(scenario.IsSimulated);
        Assert.True(star.IsPropagated);
    }

    [Fact]
    public void WriteKernels_ThroughSpice_TheSpkAndTheCkOfTheWindow()
    {
        var earth = PlanetsAndMoons.EarthBody;
        var spacecraft = NewLeo(-955005, new NadirAttitude(Start, TimeSpan.Zero, earth));
        var window = new Window(Start, Start.AddHours(1.0));
        var solution = spacecraft.Propagate(window, Rk78);
        var inner = new Window(Start.AddMinutes(10.0), Start.AddMinutes(40.0));
        var directory = _root.CreateSubdirectory("set");
        using (var kernels = spacecraft.WriteKernels(directory, inner, TimeSpan.FromSeconds(30.0)))
        {
            var spacecraftFrame = new Frame(spacecraft.Frame.Name);
            double position = 0.0, angle = 0.0;
            foreach (var epoch in inner.Sample(TimeSpan.FromSeconds(30.0), includeEnd: true))
            {
                var read = SpiceApi.Instance.ReadEphemeris(epoch, earth.NaifId, spacecraft.NaifId, Frame.ICRF, Aberration.None);
                position = System.Math.Max(position, (read.Position - solution.GetStateVector(epoch).Position).Magnitude());
                var ck = spacecraftFrame.GetStateOrientationToIcrf(epoch).Rotation;
                var law = spacecraft.Frame.GetStateOrientationToIcrf(epoch).Rotation;
                angle = System.Math.Max(angle, Body.AttitudeRecordTests.RotationAngle(ck, law));
            }

            _output.WriteLine($"MEASURE #955 WriteKernels at its nodes: SPK {position:E3} m, CK {angle:E3} rad");
            Assert.True(position < WriteKernelsNodePosition, $"{position:E3} m");
            Assert.True(angle <= Body.AttitudeRecordTests.ManagedAgainstCk, $"{angle:E3} rad");
        }
    }

    [Fact]
    public void TheWindowedWriters_RefuseAStepAWindowOutsideAndAWindowOfZeroLength_BeforeAnythingIsWritten()
    {
        var spacecraft = NewLeo(-955006);
        var window = new Window(Start, Start.AddHours(1.0));
        spacecraft.Propagate(window, Rk78);
        var file = new FileInfo(Path.Combine(_root.FullName, "refused.bsp"));
        var ck = new FileInfo(Path.Combine(_root.FullName, "refused.bc"));
        var directory = new DirectoryInfo(Path.Combine(_root.FullName, "refused"));

        Assert.Equal("step", Assert.Throws<ArgumentOutOfRangeException>(() => spacecraft.WriteEphemeris(file, window, TimeSpan.Zero)).ParamName);
        Assert.Equal("step", Assert.Throws<ArgumentOutOfRangeException>(() => spacecraft.WriteOrientation(ck, window, TimeSpan.FromSeconds(-1))).ParamName);
        Assert.Equal("step", Assert.Throws<ArgumentOutOfRangeException>(() => spacecraft.WriteKernels(directory, window, TimeSpan.FromTicks(1))).ParamName);

        var outside = new Window(Start.AddMinutes(30.0), Start.AddHours(2.0));
        Assert.Equal("window", Assert.Throws<ArgumentOutOfRangeException>(() => spacecraft.WriteEphemeris(file, outside, TimeSpan.FromSeconds(60))).ParamName);
        Assert.Equal("window", Assert.Throws<ArgumentOutOfRangeException>(() => spacecraft.WriteOrientation(ck, outside, TimeSpan.FromSeconds(60))).ParamName);
        Assert.Equal("window", Assert.Throws<ArgumentOutOfRangeException>(() => spacecraft.WriteKernels(directory, outside, TimeSpan.FromSeconds(60))).ParamName);

        // A window shorter than 2 µs, the same-epoch tolerance the CK keeps between its records (review of #955 PR 3: a
        // window of 1 µs gave two records of one epoch)
        var empty = new Window(Start.AddMinutes(30.0), Start.AddMinutes(30.0));
        Assert.Equal("window", Assert.Throws<ArgumentException>(() => spacecraft.WriteEphemeris(file, empty, TimeSpan.FromSeconds(60))).ParamName);
        var oneMicrosecond = new Window(Start.AddMinutes(30.0), Start.AddMinutes(30.0).AddSeconds(1e-6));
        Assert.Equal("window", Assert.Throws<ArgumentException>(() => spacecraft.WriteOrientation(ck, oneMicrosecond, TimeSpan.FromSeconds(60))).ParamName);

        Assert.False(file.Exists);
        Assert.False(ck.Exists);
        Assert.False(directory.Exists);
    }

    [Fact]
    public void TheOverloadsWithoutAWindow_OnASpacecraftWithASolution_ThrowNamingTheWindowedOverload()
    {
        var spacecraft = NewLeo(-955007);
        spacecraft.Propagate(new Window(Start, Start.AddHours(1.0)), Rk78);
        var spk = Assert.Throws<InvalidOperationException>(() => spacecraft.WriteEphemeris(new FileInfo(Path.Combine(_root.FullName, "a.bsp"))));
        Assert.Contains("WriteEphemeris(FileInfo, Window, TimeSpan)", spk.Message);
        var ck = Assert.Throws<InvalidOperationException>(() => spacecraft.WriteOrientation(new FileInfo(Path.Combine(_root.FullName, "a.bc"))));
        Assert.Contains("WriteOrientation(FileInfo, Window, TimeSpan)", ck.Message);
    }

    [Fact]
    public void TheWindowedWriters_OfASpacecraftWithoutATrajectory_Throw()
    {
        var spacecraft = NewLeo(-955008);
        var window = new Window(Start, Start.AddHours(1.0));
        Assert.Throws<InvalidOperationException>(() => spacecraft.WriteEphemeris(new FileInfo(Path.Combine(_root.FullName, "b.bsp")), window, TimeSpan.FromSeconds(60)));
        Assert.Throws<InvalidOperationException>(() => spacecraft.WriteOrientation(new FileInfo(Path.Combine(_root.FullName, "b.bc")), window, TimeSpan.FromSeconds(60)));
    }

    [Fact]
    public void Tables_AreReadAtTheGridOfTheWindow_AndAWindowOverAGapIsRefused()
    {
        var source = NewLeo(-955009);
        var solution = source.Propagate(new Window(Start, Start.AddHours(3.0)), Rk78);
        var first = solution.Sample(new Window(Start, Start.AddHours(1.0)), TimeSpan.FromSeconds(30.0));
        var second = solution.Sample(new Window(Start.AddHours(2.0), Start.AddHours(3.0)), TimeSpan.FromSeconds(30.0));
        var tables = new Spacecraft(-955010, "WIN955010", 1000.0, first[0]);
        tables.AddPropagatedStates(first.ToArray());
        tables.AddPropagatedStates(second.ToArray());

        // Within one window of the tables: the tables at the grid of the window, a state of the tables at its own epoch
        var inner = new Window(Start.AddMinutes(10.0), Start.AddMinutes(50.0));
        var states = Assert.Single(tables.KernelArcs(inner, TimeSpan.FromSeconds(60.0)));
        Assert.Equal(inner.Sample(TimeSpan.FromSeconds(60.0), includeEnd: true).Count(), states.Length);
        var onANode = first.Single(s => s.Epoch == Start.AddMinutes(10.0));
        Assert.Equal(onANode.Position, states[0].Position);

        // Over the gap between the windows of the tables: refused, naming the window
        var file = new FileInfo(Path.Combine(_root.FullName, "tables.bsp"));
        Assert.Equal("window", Assert.Throws<ArgumentOutOfRangeException>(() =>
            tables.WriteEphemeris(file, new Window(Start.AddMinutes(30.0), Start.AddHours(2.5)), TimeSpan.FromSeconds(60.0))).ParamName);

        // The overload without a window writes the tables as they are
        tables.WriteEphemeris(file);
        Assert.True(file.Exists);
    }

    [Fact]
    public async Task ExportAsync_RefusesAStepOfZero_BeforeAnythingIsWritten()
    {
        var spacecraft = NewLeo(-955011);
        var window = new Window(Start, Start.AddMinutes(30.0));
        var scenario = new Scenario("Win955", new IO.Astrodynamics.Mission.Mission("Win955"), window);
        scenario.AddCelestialItem(PlanetsAndMoons.EarthBody);
        scenario.AddSpacecraft(spacecraft);
        scenario.Simulate(Rk78);
        var output = _root.CreateSubdirectory("export");
        var e = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            new CosmographiaExporter().ExportAsync(scenario, output, TimeSpan.Zero));
        Assert.Equal("step", e.ParamName);
        Assert.Empty(output.EnumerateFileSystemInfos());
    }
}
