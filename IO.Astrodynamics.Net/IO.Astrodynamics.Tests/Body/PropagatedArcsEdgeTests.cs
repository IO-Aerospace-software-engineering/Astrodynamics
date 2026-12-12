using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Cosmographia;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Spacecraft = IO.Astrodynamics.Body.Spacecraft.Spacecraft;

namespace IO.Astrodynamics.Tests.Body;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The edges of the stored states across an impulse (#540, §7.2 of the design of #554): an impulse at the end of the
/// propagation, the covariance mode with an execution error, a filled arc, a Velocity-Verlet output at the impulse,
/// <c>AddPropagatedStates</c>, the Cosmographia export, a conjunction with a maneuvering <see cref="ILocalizable"/>, and
/// the managed occultation and field-of-view searches near a burn against <c>gfoclt</c> and <c>gftfov</c>; the managed
/// writer against CSPICE's <c>spkw09</c> and the layout of its file by <c>dafus</c>.
/// </summary>
/// <remarks>
/// Limits: twice the worst over Linux x64, Windows and macOS arm64 (CI run 41651463194, 2026-11-03, MEASURE lines), rounded
/// up at the second significant digit; each summary states the worsts (L / W / M, or the same on the three platforms).
/// Every test of the class runs in every CI job; the comparisons with CSPICE's own DAF routines (<c>dafus</c>) run on Linux
/// only.
/// </remarks>
public class PropagatedArcsEdgeTests
{
    /// <summary>The covariance after an impulse less the covariance before it, velocity block, against the covariance of the
    /// execution error written in the test from the four terms of Gates on the velocity jump of the stored states (of the
    /// solution since #955, the covariance before it carried linearly from 1 and 2 µs before it), relative to the largest element of the latter: the rounding of the jump, a difference of two velocities of 7.8 km/s, in the
    /// σ_s² v vᵀ and σ_p² v vᵀ terms. Worst 6.13e-15, the same on the three platforms (Apogee from ECLIPJ2000, 2.31e-14 against
    /// 3.77 m²/s²; CI run 41651463194).</summary>
    internal const double ExecutionErrorJump = 1.3e-14;

    /// <summary>The managed occultation and field-of-view edges near a burn against <c>gfoclt</c> and <c>gftfov</c> on the
    /// kernels the library writes, s. Worst 4.0e-7 s, four ticks of 100 ns, the same on the three platforms (the field of view
    /// and the occultation in RK7(8); CI run 41651463194).</summary>
    internal const double EdgesAgainstSpice = 8.0e-7;

    /// <summary>The same in Velocity-Verlet since #955: the managed search reads the solution, the cubic Hermite of its
    /// steps, and <c>gfoclt</c> and <c>gftfov</c> the Lagrange of the SPK at the output grid, 0.154 m apart in LEO at a step
    /// of 10 s. 1.93e-5 s on Linux x64, Windows x64 and macOS arm64 alike (the occultation; CI run 48881200296, 2026-12-11); twice the
    /// worst, rounded up.</summary>
    internal const double EdgesAgainstSpiceVv = 3.9e-5;

    /// <summary>The TCA of a conjunction read through the stored states against the same analysis on the RK7(8) solutions:
    /// measured 0 on the three platforms (CI run 41651463194), below the resolution of a <see cref="Time"/>, one tick of 100 ns, which is
    /// the limit.</summary>
    internal const double ConjunctionTca = 1.0e-7;

    /// <summary>The miss distance of the same, m. Worst 6.18e-10 / 6.18e-10 / 3.31e-10 m (CI run 41651463194); with #625
    /// 3.12e-9 / 3.13e-9 / 2.46e-9 m (CI run 42940000708), the projection on the miss of the reads of the stored states
    /// against the solutions, 2.80e-9 / 2.80e-9 / 9.40e-10 m and 4.87e-9 / 4.98e-9 / 5.27e-9 m for the two participants
    /// (2.80e-9 m and 6.05e-9 m before on Linux, a few ulps of a LEO position, 9.3e-10 m), whose outputs now sit on other
    /// ticks: twice the worst, rounded up at the second significant digit.</summary>
    internal const double ConjunctionMiss = 6.3e-9;

    /// <summary>The read at a Velocity-Verlet output within 2 µs of an impulse, which is not stored, against that output,
    /// m: the Lagrange of the later arc from the state after the impulse. Worst 7.22e-7 m, the same on the three platforms (the
    /// chain of four, 60 s; CI run 41651463194).</summary>
    internal const double OutputAtTheImpulse = 1.5e-6;

    /// <summary>The read at a Velocity-Verlet output a tick before an impulse against that output, m: the Lagrange of the
    /// earlier arc, whose closing state is at its label (#572; on 2026-11-10, up to half a tick of motion, 3.96e-4 m on
    /// this chain, #638, the test allowing it). Worst 1.50e-8 m on Linux x64 (the chain of four, 10 s), the read of
    /// the interpolation alone: twice the worst over the three platforms (MEASURE lines of the CI, 2026-12-02).</summary>
    internal const double OutputBeforeTheImpulse = 3.0e-8;

    /// <summary>The SPK at the end of a propagation that ends at, or just after, an impulse, against the solution there, m and
    /// m/s, and at the start and the end of a window with an impulse within 2 µs of either. Worst 9.31e-10 m, the same on the
    /// three platforms, and 1.29e-12 / 1.29e-12 / 9.09e-13 m/s (the impulse at the end, RK7(8), 10 s; CI run 41651463194).</summary>
    internal const double SpkAtTheEnd = 1.9e-9;

    internal const double SpkVelocityAtTheEnd = 2.6e-12;

    /// <summary>The SPK at and between two impulses 1, 1.5 and 3 µs apart against the state after both (the managed reads
    /// before #955, within 4.1e-12 m/s of it) or the solution, m/s (#579); the position is
    /// <see cref="PropagatedArcsTests.SpkAgainstManaged"/>'s. Worst 4.978e-7 m/s on Linux x64, Windows x64 and
    /// macOS arm64 alike (CI run 44225490669; 3 µs apart, the epochs of the SPK doubles of 1.2e-7 s resolution). Twice the
    /// worst, rounded up.</summary>
    internal const double CloseImpulsesSpkVelocity = 1.0e-6;

    /// <summary>The SPK of the Cosmographia export at tc - 1 µs, tc and tc + 1 µs against the solution, m and m/s. Worst
    /// 5.88e-4 m and 6.32e-7 m/s, the same on the three platforms (CI run 41651463194).</summary>
    internal const double CosmographiaPosition = 1.2e-3;

    internal const double CosmographiaVelocity = 1.3e-6;

    private readonly ITestOutputHelper _output;

    public PropagatedArcsEdgeTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static readonly Time Start = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);

    private static StateVector Leo(CelestialItem earth) =>
        new(new Vector3(-7378137.0, 0.0, 0.0), new Vector3(0.0, -5509.9, -4623.4), earth, Start, Frame.ICRF);

    private static (Spacecraft, ApogeeHeightManeuver) Apogee(int naifId, StateVector initial, CelestialBody earth, ManeuverExecutionError error = null)
    {
        var spacecraft = new Spacecraft(naifId, $"PE{-naifId}", 1000.0, initial, 3000.0, new Clock($"PE{-naifId}_CLK", 65536));
        var tank = new FuelTank("ft", 1000.0, 1000.0, "model", "sn");
        spacecraft.AddFuelTank(tank);
        var engine = new Engine("eng", 300.0, 10.0, tank, "model", "sn");
        spacecraft.AddEngine(engine);
        var apogee = new ApogeeHeightManeuver(8378137.0, engine, Start, TimeSpan.Zero, earth) { ExecutionError = error };
        spacecraft.SetManeuvers(apogee);
        return (spacecraft, apogee);
    }

    private static FileInfo NewSpk(string name)
    {
        Directory.CreateDirectory("Data/User/PropagatedArcs540");
        return new FileInfo(Path.Combine("Data/User/PropagatedArcs540", name + ".bsp"));
    }

    /// <summary>
    /// An impulse at the end of the propagation (review probe E3): Velocity-Verlet locates the perigee crossing at the end of
    /// its last step, the impulse executes and the solution ends with the state after it, a last segment of zero length
    /// (#575; before, it ended with the state before it, one segment). That segment opens a last arc of one state, the
    /// state after: the managed reads end as the solution does. The SPK cannot hold a segment of one epoch: it ends with the
    /// arc before, the state before the impulse at the end (WriteEphemeris threw on the one-state arc of the prototype of
    /// #540). RK7(8) over 2 970 s locates the impulse 6.8 s before the end: a short arc, filled.
    /// </summary>
    [Theory]
    [InlineData("VVd", 10.0, 2964.0, -5501)]
    [InlineData("VVd", 4.0, 2964.0, -5502)]
    [InlineData("RK78", 10.0, 2970.0, -5503)]
    public void ImpulseAtTheEnd_NoArcOfZeroLength(string integrator, double step, double length, int naifId)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start);
        var (sc, apogee) = Apogee(naifId, Leo(earth), earth);
        var window = new Window(Start, Start.AddSeconds(length));
        var outputStep = TimeSpan.FromSeconds(step);
        var solution = sc.Propagate(window, new PropagationOptions { Integrator = integrator == "VVd" ? new VVIntegratorOptions { Step = outputStep } : new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, ThirdBodies = [earth], CovariancePropagation = CovariancePropagationOptions.None });
        var arcs = sc.KernelArcs(window, outputStep);
        var spk = NewSpk(sc.Name.ToLowerInvariant());
        sc.WriteEphemeris(spk, window, outputStep);
        SpiceApi.Instance.LoadKernels(spk);
        try
        {
            var kernel = new Spacecraft(sc.NaifId, sc.Name, Start, 1000.0, 3000.0, new Clock(sc.Name + "K_CLK", 65536));
            var end = window.EndDate;
            var (position, velocity) = solution.InterpolateAt(end);
            var managed = sc.GetEphemeris(end, earth, Frame.ICRF, Aberration.None);
            var read = kernel.GetGeometricStateRelativeTo(end, earth);
            double managedVelocity = (managed.Velocity - velocity).Magnitude(), spkVelocity = (read.Velocity - velocity).Magnitude();
            double managedPosition = (managed.Position - position).Magnitude(), spkPosition = (read.Position - position).Magnitude();
            _output.WriteLine($"MEASURE #540 impulse at the end {integrator} {step} s over {length} s: {solution.Segments.Count} segments, executed {apogee.ThrustWindow.HasValue} " +
                              $"(dV {apogee.DeltaV.Magnitude():F1} m/s), arcs [{string.Join(",", arcs.Select(a => a.Length))}], at the end managed {managedPosition:E2} m {managedVelocity:E2} m/s, " +
                              $"SPK {spkPosition:E2} m {spkVelocity:E2} m/s, |v| solution {velocity.Magnitude():F2} m/s");
            Assert.True(apogee.ThrustWindow.HasValue);
            Assert.Equal(2, solution.Segments.Count);
            if (solution.Segments[^1].DurationSeconds == 0.0)
            {
                // The impulse at the end: the arc closed by the state before it, then the state after it alone; the SPK
                // ends with the state before it
                Assert.Equal(2, arcs.Count);
                Assert.True(arcs[0].Length >= 2);
                Assert.Single(arcs[1]);
                Assert.Equal(0.0, managedVelocity);
                Assert.Equal(0.0, managedPosition);
                var before = solution.Segments[0].Steps[^1];
                spkVelocity = (read.Velocity - before.EndVelocity).Magnitude();
                spkPosition = (read.Position - before.EndPosition).Magnitude();
                _output.WriteLine($"MEASURE #575 SPK at the end against the state before the impulse: {spkPosition:E2} m {spkVelocity:E2} m/s");
            }
            else
            {
                // Just before the end: the later arc, filled
                Assert.Equal(2, arcs.Count);
                Assert.Equal(SpkArcs.FilledArcStates, arcs[1].Length);
                // The last state of the filled arc is the state of the grid at the end, the solution there
                Assert.Equal(0.0, managedVelocity);
                Assert.Equal(0.0, managedPosition);
            }

            Assert.True(spkVelocity <= SpkVelocityAtTheEnd, $"SPK at the end {spkVelocity:E3} m/s");
            Assert.True(spkPosition <= SpkAtTheEnd, $"SPK at the end {spkPosition:E3} m");
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(spk);
            spk.Delete();
        }
    }

    /// <summary>
    /// An impulse within 2 µs of the start or of the end of the window, located by RK7(8) (a timed impulse of 20 m/s, review
    /// of PR 1 of #554, ARC-2): the solution then has a second segment shorter than 2 µs. The first and the last output are
    /// kept in their own arc with the impulse's state, unfilled: the managed reads and the SPK cover the window, the solution
    /// there to the bit managed and within the resolution of the SPK (before, the arc was dropped with its output: the read
    /// at the boundary off by the whole ΔV, <c>spkezr</c> SPICE(SPKINSUFFDATA)). One tick (1e-7 s) before the end too.
    /// </summary>
    [Theory]
    [InlineData(1.0e-6, -5591)]
    [InlineData(7200.0 - 1.0e-6, -5592)]
    [InlineData(7200.0 - 1.0e-7, -5593)]
    public void ImpulseWithin2MicrosecondsOfTheStartOrTheEnd_TheWindowStaysCovered(double target, int naifId)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start);
        var spacecraft = new Spacecraft(naifId, $"PE{-naifId}", 1000.0, Leo(earth), 3000.0, new Clock($"PE{-naifId}_CLK", 65536));
        var tank = new FuelTank("ft", 1000.0, 1000.0, "model", "sn");
        spacecraft.AddFuelTank(tank);
        var engine = new Engine("eng", 300.0, 10.0, tank, "model", "sn");
        spacecraft.AddEngine(engine);
        spacecraft.SetManeuvers(new TimedImpulse(earth, Start, engine, Start.AddSeconds(target), 20.0));
        var window = new Window(Start, Start.AddHours(2.0));
        var solution = spacecraft.Propagate(window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, ThirdBodies = [earth], CovariancePropagation = CovariancePropagationOptions.None });
        Assert.Equal(2, solution.Segments.Count);
        var tc = solution.Segments[1].BaseEpoch;
        var step = TimeSpan.FromSeconds(10.0);
        var arcs = spacecraft.KernelArcs(window, step);
        Assert.Equal(2, arcs.Count);
        // The arc of the boundary: the state of the grid there and the impulse's state, unfilled
        var boundary = target < 1.0 ? arcs[0] : arcs[1];
        Assert.Equal(2, boundary.Length);
        LabelAssert.Equal(target < 1.0 ? window.StartDate : tc, boundary[0].Epoch);
        LabelAssert.Equal(target < 1.0 ? tc : window.EndDate, boundary[1].Epoch);
        LabelAssert.Equal(window, spacecraft.TrajectoryCoverage);

        var spk = NewSpk(spacecraft.Name.ToLowerInvariant());
        spacecraft.WriteEphemeris(spk, window, step);
        SpiceApi.Instance.LoadKernels(spk);
        try
        {
            double managed = 0.0, managedVelocity = 0.0, spkPosition = 0.0, spkVelocity = 0.0;
            foreach (var t in new[] { window.StartDate, window.EndDate })
            {
                var (position, velocity) = solution.InterpolateAt(t);
                var read = spacecraft.GetEphemeris(t, earth, Frame.ICRF, Aberration.None);
                managed = System.Math.Max(managed, (read.Position - position).Magnitude());
                managedVelocity = System.Math.Max(managedVelocity, (read.Velocity - velocity).Magnitude());
                // The windowed read, which throws on a SPICE error (the single-epoch read does not, spk-O1 of the review)
                var fromSpk = SpiceApi.Instance.ReadEphemeris(new Window(t, t), 399, spacecraft.NaifId, Frame.ICRF, Aberration.None, TimeSpan.FromSeconds(1.0)).First().ToStateVector();
                spkPosition = System.Math.Max(spkPosition, (fromSpk.Position - position).Magnitude());
                spkVelocity = System.Math.Max(spkVelocity, (fromSpk.Velocity - velocity).Magnitude());
            }

            _output.WriteLine($"MEASURE #540 impulse at S + {(tc - Start).TotalSeconds:R} s (target {target:R}): arcs [{string.Join(",", arcs.Select(a => a.Length))}], " +
                              $"at the start and the end managed {managed:E2} m {managedVelocity:E2} m/s, SPK {spkPosition:E2} m {spkVelocity:E2} m/s");
            Assert.Equal(0.0, managed);
            Assert.Equal(0.0, managedVelocity);
            Assert.True(spkPosition <= SpkAtTheEnd, $"SPK {spkPosition:E3} m");
            Assert.True(spkVelocity <= SpkVelocityAtTheEnd, $"SPK {spkVelocity:E3} m/s");
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(spk);
            spk.Delete();
        }
    }

    /// <summary>
    /// Two impulses at one event: an apogee-raising impulse, an LVLH attitude held 0 s, a second apogee-raising impulse that
    /// RK7(8) fires at the same event. Since the attitude timeline (#539) the second impulse is gated by the end of the
    /// first impulse's maneuver window (main's case M, which fired it there, is fixed): the first impulse takes an engine of
    /// 1e12 kg/s, whose burn (2e-10 s) is shorter than a tick, so that its window ends at its event. The arc between them, of zero length, is not stored: the earlier arc ends with the state before both, the later
    /// one starts with the state after both, at one epoch, the jump the sum of the two delta-V; the managed reads within
    /// ±150 s against the solution, at tc the state after both; <c>spkezr</c> on the SPK, two segments, against them.
    /// </summary>
    [Fact]
    public void TwoImpulsesAtOneEvent_OneBoundary()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start);
        var spacecraft = new Spacecraft(-5594, "PE5594", 1000.0, Leo(earth), 3000.0, new Clock("PE5594_CLK", 65536));
        var tank = new FuelTank("ft", 1000.0, 1000.0, "model", "sn");
        spacecraft.AddFuelTank(tank);
        var engine = new Engine("eng", 300.0, 10.0, tank, "model", "sn");
        spacecraft.AddEngine(engine);
        var fast = new Engine("fast", 300.0, 1e12, tank, "model", "sn2");
        spacecraft.AddEngine(fast);
        var first = new ApogeeHeightManeuver(8378137.0, fast, Start, TimeSpan.Zero, earth);
        var lvlh = TriadAttitude.CreateLvlh(Start, TimeSpan.Zero, earth);
        var second = new ApogeeHeightManeuver(9378137.0, engine, Start, TimeSpan.Zero, earth);
        spacecraft.SetManeuvers(first,
            lvlh,
            second);
        var window = new Window(Start, Start.AddHours(2.0));
        var step = TimeSpan.FromSeconds(10.0);
        var solution = spacecraft.Propagate(window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, ThirdBodies = [earth], CovariancePropagation = CovariancePropagationOptions.None });
        var events = solution.Segments.Skip(1).Select(x => x.BaseEpoch).ToArray();
        Assert.Equal(2, events.Length);
        LabelAssert.Equal(events[0], events[1]);
        Assert.True(first.ThrustWindow.HasValue && second.ThrustWindow.HasValue);
        var tc = events[0];
        var arcs = spacecraft.KernelArcs(window, step);
        Assert.Equal(2, arcs.Count);
        LabelAssert.Equal(tc, arcs[0][^1].Epoch);
        LabelAssert.Equal(tc, arcs[1][0].Epoch);
        double boundary = (arcs[1][0].Position - arcs[0][^1].Position).Magnitude();
        double jump = (arcs[1][0].Velocity - arcs[0][^1].Velocity - first.DeltaV - second.DeltaV).Magnitude();

        var spk = NewSpk("pe5594");
        spacecraft.WriteEphemeris(spk, window, step);
        SpiceApi.Instance.LoadKernels(spk);
        try
        {
            var segments = OperatingSystem.IsLinux() ? CspiceDirect.ReadSegments(spk.FullName).Count : 2;
            var kernel = new Spacecraft(-5594, "PE5594", Start, 1000.0, 3000.0, new Clock("PE5594K_CLK", 65536));
            double near = 0.0, spkAgainstManaged = 0.0;
            for (int i = -600; i <= 600; i++)
            {
                var t = tc.AddSeconds(i * 0.25);
                var (position, _) = solution.InterpolateAt(t);
                var managed = spacecraft.GetEphemeris(t, earth, Frame.ICRF, Aberration.None);
                near = System.Math.Max(near, (managed.Position - position).Magnitude());
                spkAgainstManaged = System.Math.Max(spkAgainstManaged, (kernel.GetGeometricStateRelativeTo(t, earth).Position - managed.Position).Magnitude());
            }

            var (_, vAt) = solution.InterpolateAt(tc);
            double atTc = (spacecraft.GetEphemeris(tc, earth, Frame.ICRF, Aberration.None).Velocity - vAt).Magnitude();
            _output.WriteLine($"MEASURE #540 two impulses at one event S + {(tc - Start).TotalSeconds:R} s: arcs [{string.Join(",", arcs.Select(a => a.Length))}], {segments} segments, " +
                              $"boundary positions {boundary:E2} m, jump - dV1 - dV2 {jump:E2} m/s, near managed {near:E2} m, SPK - managed {spkAgainstManaged:E2} m, v at tc {atTc:E2} m/s");
            Assert.Equal(2, segments);
            Assert.Equal(0.0, boundary);
            Assert.True(jump <= PropagatedArcsTests.JumpAgainstDeltaV, $"jump {jump:E3} m/s");
            Assert.Equal(0.0, atTc);
            Assert.True(near <= PropagatedArcsTests.NearRk, $"near {near:E3} m");
            Assert.True(spkAgainstManaged <= PropagatedArcsTests.SpkAgainstManaged, $"SPK - managed {spkAgainstManaged:E3} m");
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(spk);
            spk.Delete();
        }
    }

    /// <summary>
    /// Two chained user impulses less than 2 µs apart (#579, decided by S. Guillet, 2026-11-17): a trim of 1e-5 m/s, then
    /// 50 m/s along the velocity, the second aimed d after the first, on a 10 kg/s engine (the first burn, 6.8e-7 s, gates
    /// the second 2.3e-7 s after the first), RK7(8) at 1e-12 about a point-mass Earth. The managed reads are the solution as
    /// it is at every epoch, at the first impulse the state after it, between them the state between them (#955, C6,
    /// decided by S. Guillet, 2026-12-11: before, the stored states of #579's group gave the state after both); the SPK
    /// keeps #579's group, the impulses within 2 µs one epoch, and gives the state after both at the first impulse,
    /// between them and at the second, against the reference built from the solution,
    /// <see cref="PropagationSolution.InterpolateAt"/> at the first impulse (the state after it) with the second impulse's
    /// ΔV added, carried at that velocity to the epoch read. Before #579 an SPK read between them threw
    /// SPICE(SPKINSUFFDATA). The control, 3 µs apart: two impulses, the SPK the solution.
    /// </summary>
    [Theory]
    [InlineData(1.0e-6, -5795)]
    [InlineData(1.5e-6, -5796)]
    [InlineData(3.0e-6, -5797)]
    public void TwoImpulsesWithin2Microseconds_TheReadsAreTheSolution_TheSpkTheStateAfterBoth(double d, int naifId)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start);
        var spacecraft = new Spacecraft(naifId, $"PE{-naifId}", 1000.0, Leo(earth), 3000.0, new Clock($"PE{-naifId}_CLK", 65536));
        var tank = new FuelTank("ft", 1000.0, 1000.0, "model", "sn");
        spacecraft.AddFuelTank(tank);
        var engine = new Engine("eng", 300.0, 10.0, tank, "model", "sn");
        spacecraft.AddEngine(engine);
        var target = Start.AddSeconds(2000.0);
        var trim = new TimedImpulse(earth, Start, engine, target, 1.0e-5);
        var burn = new TimedImpulse(earth, Start, engine, target.AddSeconds(d), 50.0);
        spacecraft.SetManeuvers(trim, burn);
        var window = new Window(Start, Start.AddHours(2.0));
        var step = TimeSpan.FromSeconds(10.0);
        var solution = spacecraft.Propagate(window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, ThirdBodies = [earth], CovariancePropagation = CovariancePropagationOptions.None });
        var events = solution.Segments.Skip(1).Select(x => x.BaseEpoch).ToArray();
        Assert.Equal(2, events.Length);
        var (t1, t2) = (events[0], events[1]);
        double separation = (t2 - t1).TotalSeconds;
        bool oneEpoch = separation <= SpkArcs.SameEpochTolerance;
        Assert.Equal(d < 2.0e-6, oneEpoch);

        // The reference of the SPK after both at t: the solution after the first impulse at t1, plus the second impulse's
        // ΔV, carried to t by the second-order Taylor of the two-body motion, a = −GM r / |r|³ (the third order, 3e-12 m/s
        // over 2 µs, below the reads); the control: the solution itself
        var (r1, v1) = solution.InterpolateAt(t1);
        var vAfter = v1 + burn.DeltaV;
        var a1 = r1 * (-earth.GM / System.Math.Pow(r1.Magnitude(), 3));
        (Vector3 R, Vector3 V) Reference(Time t)
        {
            if (!oneEpoch) return solution.InterpolateAt(t);
            double tau = (t - t1).TotalSeconds;
            return (r1 + vAfter * tau + a1 * (0.5 * tau * tau), vAfter + a1 * tau);
        }

        var epochs = new[] { t1, t1.AddSeconds(0.5 * separation), t2 };
        var spk = NewSpk(spacecraft.Name.ToLowerInvariant());
        spacecraft.WriteEphemeris(spk, window, step);
        SpiceApi.Instance.LoadKernels(spk);
        try
        {
            double spkR = 0.0, spkV = 0.0;
            foreach (var t in epochs)
            {
                // The managed read: the solution, to the bit
                var (rAt, vAt) = solution.InterpolateAt(t);
                var read = spacecraft.GetEphemeris(t, earth, Frame.ICRF, Aberration.None);
                Assert.Equal(rAt, read.Position);
                Assert.Equal(vAt, read.Velocity);

                // The windowed read, which throws on a SPICE error, against the reference (the SPK's epochs are doubles of
                // 1.2e-7 s resolution in 2024: SpkAgainstManaged)
                var (r, v) = Reference(t);
                var fromSpk = SpiceApi.Instance.ReadEphemeris(new Window(t, t), 399, spacecraft.NaifId, Frame.ICRF, Aberration.None, TimeSpan.FromSeconds(1.0)).First().ToStateVector();
                spkR = System.Math.Max(spkR, (fromSpk.Position - r).Magnitude());
                spkV = System.Math.Max(spkV, (fromSpk.Velocity - v).Magnitude());
            }

            _output.WriteLine($"MEASURE #579 d = {d:R} s: impulses {separation:E3} s apart at S + {(t1 - Start).TotalSeconds:R} s, arcs [{string.Join(",", spacecraft.KernelArcs(window, step).Select(a => a.Length))}], " +
                              $"SPK - {(oneEpoch ? "the state after both" : "the solution")} {spkR:E3} m {spkV:E3} m/s");
            Assert.Equal(oneEpoch ? 2 : 3, spacecraft.KernelArcs(window, step).Count);
            Assert.True(spkR <= PropagatedArcsTests.SpkAgainstManaged, $"SPK {spkR:E3} m");
            Assert.True(spkV <= CloseImpulsesSpkVelocity, $"SPK {spkV:E3} m/s");
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(spk);
            spk.Delete();
        }
    }

    /// <summary>
    /// The covariance mode with an impulse and its execution error (Gates' model): the covariance of the solution jumps at
    /// the impulse, <see cref="PropagationSolution.GetCovariance"/> at the impulse (the later segment) less the covariance
    /// carried to the impulse from 1 and 2 µs before it, velocity block, by the covariance of the execution error, written here from the four terms of Gates (JPL TR 32-504,
    /// 1963, section III) on the velocity jump of the solution: σ_s² v vᵀ + σ_r² u uᵀ + σ_p² (V² I − v vᵀ) + σ_a² (I − u uᵀ),
    /// in the frame of the propagation (the model is invariant under a rotation). The reads of the spacecraft carry no
    /// covariance (#955, C2, decided by S. Guillet, 2026-12-11: before, every stored state carried it, rotated to ICRF),
    /// read from the solution. Through <c>Spacecraft.Propagate</c> and <c>Scenario.Simulate</c>, from ICRF and ECLIPJ2000.
    /// </summary>
    [Theory]
    [InlineData("Apogee", 10.0, "ICRF", "Propagate", -5511)]
    [InlineData("CombinedLate", 60.0, "ICRF", "Propagate", -5512)]
    [InlineData("Apogee", 10.0, "ECLIPJ2000", "Propagate", -5513)]
    [InlineData("Apogee", 10.0, "ICRF", "Scenario", -5514)]
    public void Covariance_JumpsByTheExecutionErrorAtTheImpulse_TheReadsCarryNone(string maneuver, double step, string frameName, string path, int naifId)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start);
        var frame = PropagatedArcsTests.FrameOf(frameName);
        var p0Terms = new double[6, 6];
        for (int i = 0; i < 6; i++) p0Terms[i, i] = i < 3 ? 1.0e4 : 1.0e-2;
        var p0 = new Matrix(p0Terms);
        var leo = maneuver == "CombinedLate" ? PropagatedArcsTests.LeoBeforeApogee(earth, Start) : Leo(earth);
        var inFrame = frame == Frame.ICRF ? leo : leo.ToFrame(frame).ToStateVector();
        var initial = new StateVector(inFrame.Position, inFrame.Velocity, earth, Start, frame, p0);
        var error = new ManeuverExecutionError { ResolutionSigma = 0.05, ShutoffSigma = 0.01, AutopilotSigma = 0.02, PointingSigma = 0.005 };
        var spacecraft = new Spacecraft(naifId, $"PE{-naifId}", 1000.0, initial, 3000.0, new Clock($"PE{-naifId}_CLK", 65536));
        var tank = new FuelTank("ft", 1000.0, 1000.0, "model", "sn");
        spacecraft.AddFuelTank(tank);
        var engine = new Engine("eng", 300.0, 10.0, tank, "model", "sn");
        spacecraft.AddEngine(engine);
        ImpulseManeuver impulse = maneuver == "Apogee"
            ? new ApogeeHeightManeuver(8378137.0, engine, Start, TimeSpan.Zero, earth) { ExecutionError = error }
            : new CombinedManeuver(7078137.0, 45.0 * IO.Astrodynamics.Constants.Deg2Rad, engine, Start, TimeSpan.Zero, earth) { ExecutionError = error };
        spacecraft.SetManeuvers(impulse);
        var window = new Window(Start, Start.AddHours(2.0));
        var options = new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance };
        PropagationSolution solution;
        if (path == "Scenario")
        {
            var scenario = new Scenario($"SPE{-naifId}", new IO.Astrodynamics.Mission.Mission($"mPE{-naifId}"), window);
            scenario.AddCelestialItem(earth);
            scenario.AddSpacecraft(spacecraft);
            scenario.Simulate(new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, CovariancePropagation = options ?? CovariancePropagationOptions.None });
            solution = spacecraft.LastPropagation;
        }
        else
        {
            solution = spacecraft.Propagate(window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, ThirdBodies = [earth], CovariancePropagation = options ?? CovariancePropagationOptions.None });
        }

        // Before the impulse: the integrator's state at the event (the boundary the run kept; the solution at tc reads the
        // later segment, and the stored end of the step that holds the event lies past it, #574), and the covariance carried
        // to the event from 1 and 2 µs before it, linearly (its second derivative over 1 µs, 1e-12 of the jump, below the
        // rounding)
        var tc = solution.Segments[1].BaseEpoch;
        var vBefore = solution.Impulses[0].Before.Velocity;
        var (_, vAfter) = solution.InterpolateAt(tc);
        var p1 = solution.GetCovariance(tc.AddSeconds(-1.0e-6));
        var p2 = solution.GetCovariance(tc.AddSeconds(-2.0e-6));
        var pBefore = Matrix.Create(6, 6, (i, j) => 2.0 * p1.Get(i, j) - p2.Get(i, j));
        var pAfter = solution.GetCovariance(tc);

        // The covariance of the execution error, the four terms of Gates on the velocity jump v of the solution
        var v = vAfter - vBefore;
        double speed = v.Magnitude();
        var u = v / speed;
        double sr2 = error.ResolutionSigma * error.ResolutionSigma, ss2 = error.ShutoffSigma * error.ShutoffSigma;
        double sa2 = error.AutopilotSigma * error.AutopilotSigma, sp2 = error.PointingSigma * error.PointingSigma;
        double[] vc = [v.X, v.Y, v.Z], uc = [u.X, u.Y, u.Z];
        var le = new double[9];
        for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
        {
            double identity = i == j ? 1.0 : 0.0;
            le[3 * i + j] = ss2 * vc[i] * vc[j] + sr2 * uc[i] * uc[j] + sp2 * (speed * speed * identity - vc[i] * vc[j]) + sa2 * (identity - uc[i] * uc[j]);
        }

        double jump = 0.0, leScale = le.Select(System.Math.Abs).Max();
        for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
        {
            double delta = pAfter.Get(i + 3, j + 3) - pBefore.Get(i + 3, j + 3);
            jump = System.Math.Max(jump, System.Math.Abs(delta - le[3 * i + j]));
        }

        // The reads of the spacecraft, at the impulse and on either side of it: no covariance
        var reads = new[] { tc, tc.AddSeconds(-0.5 * step), tc.AddSeconds(0.5 * step), Start, window.EndDate }
            .Select(t => spacecraft.GetEphemeris(t, earth, Frame.ICRF, Aberration.None)).ToArray();

        _output.WriteLine($"MEASURE #540 covariance {maneuver} {step} s {frameName} {path}: velocity jump - L_e of Gates {jump:E2} m2/s2 (L_e {leScale:E2})");
        Assert.All(reads, x => Assert.Null(x.Covariance));
        Assert.True(jump <= ExecutionErrorJump * leScale, $"jump - L_e {jump:E3}");
    }

    /// <summary>
    /// A short arc, an impulse within the first two states of the grid of the SPK (an ungated combined maneuver from 90 s
    /// before its apogee, which fires there, S + 90 s, the SPK at 60 s; choice 13 of the design of #569): the first arc
    /// takes 16 states evenly spaced, its ends the state at the start and the state before the impulse, its others the
    /// solution's (<see cref="PropagationSolution.GetStateVector"/>), to the bit; the states of the grid within it are not
    /// written.
    /// </summary>
    [Theory]
    [InlineData("RK78", -5521)]
    [InlineData("VVd", -5522)]
    public void ShortArc_IsFilledFromTheSolution(string integrator, int naifId)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start);
        var spacecraft = new Spacecraft(naifId, $"PE{-naifId}", 1000.0, PropagatedArcsTests.LeoBeforeApogee(earth, Start), 3000.0, new Clock($"PE{-naifId}_CLK", 65536));
        var tank = new FuelTank("ft", 1000.0, 1000.0, "model", "sn");
        spacecraft.AddFuelTank(tank);
        var engine = new Engine("eng", 300.0, 10.0, tank, "model", "sn");
        spacecraft.AddEngine(engine);
        spacecraft.SetManeuvers(new CombinedManeuver(7078137.0, 45.0 * IO.Astrodynamics.Constants.Deg2Rad, engine, Start, TimeSpan.Zero, earth));
        var step = TimeSpan.FromSeconds(60.0);
        var window = new Window(Start, Start.AddHours(2.0));
        var solution = spacecraft.Propagate(window, new PropagationOptions { Integrator = integrator == "RK78" ? new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 } : new VVIntegratorOptions { Step = step }, ThirdBodies = [earth], CovariancePropagation = CovariancePropagationOptions.None });
        var arc = spacecraft.KernelArcs(window, step)[0];
        var tc = solution.Segments[1].BaseEpoch;
        Assert.Equal(SpkArcs.FilledArcStates, arc.Length);
        LabelAssert.Equal(Start, arc[0].Epoch);
        LabelAssert.Equal(tc, arc[^1].Epoch);
        double span = (tc - Start).TotalSeconds;
        for (int i = 1; i < arc.Length - 1; i++)
        {
            LabelAssert.Equal(Start.AddSeconds(span * i / (SpkArcs.FilledArcStates - 1)), arc[i].Epoch);
            var expected = solution.GetStateVector(arc[i].Epoch);
            Assert.Equal(expected.Position, arc[i].Position);
            Assert.Equal(expected.Velocity, arc[i].Velocity);
        }

        _output.WriteLine($"MEASURE #540 filled arc {integrator}: tc = S + {span:F7} s, arcs [{string.Join(",", spacecraft.KernelArcs(window, step).Select(a => a.Length))}]");
    }

    /// <summary>
    /// Velocity-Verlet puts an output at the impulse or a tick from it (events at the end of a step on the grid, the labels
    /// of the output and of the impulse each the nearest tick of its own seconds since #625; at the impulse or one tick
    /// after it, 1.19e-7 s in the ET double, when they truncated): the output is not stored, the states of the impulse
    /// are; the read at an output at or after the impulse is the state after it, against the output state. An output a
    /// tick before the impulse reads the earlier arc, whose closing state, the state before the impulse at the end of its
    /// segment, carries the label of the impulse; Velocity-Verlet integrates its step to the tick of that label (#572), so
    /// the closing state is at its label and the read is the output to the interpolation (on 2026-11-10 the label was up
    /// to half a tick off the end of the segment, 0.46, 0.08 and 0.03 tick here, the read 3.96e-4 m off at 8.6 km/s, #638;
    /// the label offset measured 0 on 1 995 events of both integrators, 2026-12-02). The grid is that of a TT window, whose
    /// steps are those of Velocity-Verlet about the Earth (#955, C10): its labels are TT labels, rounded to their tick, where
    /// the outputs of 11.x carried the TDB labels of the time argument, so that on the chain of four a grid point the TDB
    /// label put at tc lies a tick before it (at 10 s 1, 0 and 3 at tc, one tick after and one tick before with the TDB
    /// labels, 0, 0 and 4 now; at 60 s 4, 0, 0 and 3, 0, 1), every point within a tick of its impulse as before.
    /// </summary>
    [Theory]
    [InlineData("Apogee|VVd|10|Propagate|ICRF|Earth", 1, 0, 0)]
    [InlineData("Chain4|VVd|10|Propagate|ICRF|Earth", 0, 0, 4)]
    [InlineData("Chain4|VVd|60|Propagate|ICRF|Earth", 3, 0, 1)]
    public void VelocityVerletOutputAtTheImpulse_IsNotStored(string key, int expectedAtTc, int expectedTickAfter, int expectedTickBefore)
    {
        using var run = PropagatedArcsTests.ArcRun.Run(-(5530 + Array.IndexOf(PropagatedArcsTests.AllCases, key)), key, writeKernel: false);
        // The grid of the SPK in TT, the time argument about the Earth, whose steps Velocity-Verlet takes from the start: the
        // instants of the outputs of 11.x (#955, C10)
        var ttWindow = new Window(run.Window.StartDate.ToTT(), run.Window.EndDate.ToTT());
        var stored = run.Spacecraft.KernelArcs(ttWindow, run.Step).SelectMany(arc => arc).ToArray();
        var grid = run.Solution.Sample(ttWindow, run.Step);
        int atImpulses = 0;
        double worst = 0.0, worstBefore = 0.0;
        foreach (var output in grid)
        {
            var tc = run.ImpulseEpochs.FirstOrDefault(x => System.Math.Abs((output.Epoch - x).TotalSeconds) <= SpkArcs.SameEpochTolerance);
            if (tc == default) continue;
            atImpulses++;
            Assert.DoesNotContain(stored, x => x.Epoch == output.Epoch && x.Epoch != tc);
            Assert.True(System.Math.Abs((output.Epoch - tc).Ticks) <= 1, $"an output {(output.Epoch - tc).TotalSeconds:E3} s from the impulse");
            var read = run.Spacecraft.GetEphemeris(output.Epoch, run.ReadCenter, Frame.ICRF, Aberration.None);
            double error = (read.Position - output.Position).Magnitude();
            if (output.Epoch < tc)
                worstBefore = System.Math.Max(worstBefore, error);
            else
                worst = System.Math.Max(worst, error);
        }

        int atTc = grid.Count(o => run.ImpulseEpochs.Contains(o.Epoch));
        int tickAfter = grid.Count(o => run.ImpulseEpochs.Any(tc => o.Epoch == tc.AddTicks(1)));
        int tickBefore = grid.Count(o => run.ImpulseEpochs.Any(tc => o.Epoch == tc.AddTicks(-1)));
        _output.WriteLine($"MEASURE #540 VV outputs at the impulse {key.Replace('|', ' ')}: {atImpulses} of {run.ImpulseEpochs.Length} impulses ({atTc} at tc, {tickAfter} one tick after, {tickBefore} one tick before), read - output {worst:E2} m, before the impulse {worstBefore:E3} m");
        Assert.True(atImpulses > 0);
        Assert.Equal(expectedAtTc, atTc);
        Assert.Equal(expectedTickAfter, tickAfter);
        Assert.Equal(expectedTickBefore, tickBefore);
        // Both states of each impulse are stored at its epoch
        foreach (var tc in run.ImpulseEpochs) Assert.Equal(2, stored.Count(x => x.Epoch == tc));
        Assert.True(worst <= OutputAtTheImpulse, $"read - output {worst:E3} m");
        Assert.True(worstBefore <= OutputBeforeTheImpulse, $"read - output before the impulse {worstBefore:E3} m");
    }

    /// <summary>
    /// <c>AddPropagatedStates</c>: without a propagation the states make one arc, read as before 11.0.0 (the Lagrange
    /// interpolation of the 8 nearest of all, to the bit) and written as one segment; a propagation replaces the states added
    /// before it (they were merged before 11.0.0), and its spacecraft refuses states (#955, C5).
    /// </summary>
    [Fact]
    public void AddPropagatedStates_OneArc_ReplacedByAPropagation_ThenRefused()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start);
        var (source, _) = Apogee(-5541, Leo(earth), earth);
        var window = new Window(Start, Start.AddHours(2.0));
        var step = TimeSpan.FromSeconds(10.0);
        var sourceSolution = source.Propagate(window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, ThirdBodies = [earth], CovariancePropagation = CovariancePropagationOptions.None });
        var outputs = sourceSolution.Sample(window, step).Take(200).ToArray();

        // Without a propagation: one arc, the former read
        var added = new Spacecraft(-5542, "PE5542", 1000.0, Leo(earth), 3000.0, new Clock("PE5542_CLK", 65536));
        Assert.Throws<ArgumentNullException>(() => added.AddPropagatedStates(null));
        added.AddPropagatedStates(outputs.Reverse().ToArray());
        Assert.Single(added.PropagatedArcs);
        LabelAssert.Equal(outputs.Select(x => x.Epoch), added.PropagatedStates.Select(x => x.Epoch));
        for (double s = 1.3; s < 1990.0; s += 37.0)
        {
            var t = Start.AddSeconds(s);
            var former = IO.Astrodynamics.Math.Lagrange.Interpolate(outputs, t);
            var read = added.GetGeometricStateRelativeTo(t, earth);
            Assert.Equal(former.Position, read.Position);
            Assert.Equal(former.Velocity, read.Velocity);
        }

        // A state at an epoch already stored replaces it
        var replacement = new StateVector(outputs[5].Position + new Vector3(1.0, 0.0, 0.0), outputs[5].Velocity, earth, outputs[5].Epoch, Frame.ICRF);
        added.AddPropagatedStates(replacement);
        Assert.Equal(outputs.Length, added.PropagatedStates.Length);
        Assert.Same(replacement, added.PropagatedStates[5]);
        var spk = NewSpk("pe5542");
        added.WriteEphemeris(spk);
        var segments = CspiceDirectOrNull(spk.FullName);
        if (segments != null) Assert.Single(segments);
        spk.Delete();

        // So does a state at the same instant labelled in another time frame: one instant, one state (#512)
        var utcReplacement = new StateVector(outputs[6].Position + new Vector3(1.0, 0.0, 0.0), outputs[6].Velocity, earth,
            outputs[6].Epoch.ToUtc(), Frame.ICRF);
        added.AddPropagatedStates(utcReplacement);
        Assert.Equal(outputs.Length, added.PropagatedStates.Length);
        Assert.Same(utcReplacement, added.PropagatedStates[6]);

        // A propagation replaces the states added before it, and a spacecraft that holds its solution refuses states (#955,
        // C5, decided by S. Guillet, 2026-12-11: before, each state went to the arc of its epoch, the later one at an
        // impulse)
        var (propagated, _) = Apogee(-5543, Leo(earth), earth);
        propagated.AddPropagatedStates(new StateVector(Leo(earth).Position, Leo(earth).Velocity, earth, Start.AddSeconds(3.3), Frame.ICRF));
        var solution = propagated.Propagate(window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, ThirdBodies = [earth], CovariancePropagation = CovariancePropagationOptions.None });
        Assert.Empty(propagated.PropagatedStates);
        var arcs = propagated.KernelArcs(window, step);
        Assert.DoesNotContain(arcs.SelectMany(arc => arc), x => x.Epoch == Start.AddSeconds(3.3));
        Assert.Throws<InvalidOperationException>(() => propagated.AddPropagatedStates(solution.GetStateVector(Start.AddSeconds(3.3))));
        Assert.Equal(arcs.Select(a => a.Length), propagated.KernelArcs(window, step).Select(a => a.Length));
        LabelAssert.Equal(solution.Window, propagated.TrajectoryCoverage!.Value);
    }

    // The segments of an SPK by dafus where the native library is known to export CSPICE (Linux), null elsewhere
    private static List<CspiceDirect.Segment> CspiceDirectOrNull(string path) => OperatingSystem.IsLinux() ? CspiceDirect.ReadSegments(path) : null;

    /// <summary>
    /// The Cosmographia export of a scenario whose spacecraft maneuvers: its SPK, read by <c>spkezr</c> through a
    /// kernel-backed spacecraft, gives the state before the impulse 1 µs before it and the state after at it, against the
    /// RK7(8) solution.
    /// </summary>
    [Fact]
    public async Task CosmographiaExport_SpkAcrossTheImpulse()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start);
        var (sc, _) = Apogee(-5551, Leo(earth), earth);
        var scenario = new Scenario("PA540Cosmo", new IO.Astrodynamics.Mission.Mission("PA540CosmoMission"), new Window(Start, Start.AddHours(2.0)));
        scenario.AddCelestialItem(earth);
        scenario.AddSpacecraft(sc);
        scenario.Simulate(new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, CovariancePropagation = CovariancePropagationOptions.None });
        var solution = sc.LastPropagation;
        var tc = solution.Segments[1].BaseEpoch;
        var directory = new DirectoryInfo("CosmographiaExport540");
        await new CosmographiaExporter().ExportAsync(scenario, directory, TimeSpan.FromSeconds(10.0));
        var spk = directory.GetFiles($"{sc.Name}.spk", SearchOption.AllDirectories).Single();
        SpiceApi.Instance.LoadKernels(spk);
        try
        {
            var kernel = new Spacecraft(sc.NaifId, sc.Name, Start, 1000.0, 3000.0, new Clock(sc.Name + "K_CLK", 65536));
            double worstPosition = 0.0, worstVelocity = 0.0;
            foreach (var t in new[] { tc.AddSeconds(-1e-6), tc, tc.AddSeconds(1e-6) })
            {
                var (position, velocity) = solution.InterpolateAt(t);
                var read = kernel.GetGeometricStateRelativeTo(t, earth);
                worstPosition = System.Math.Max(worstPosition, (read.Position - position).Magnitude());
                worstVelocity = System.Math.Max(worstVelocity, (read.Velocity - velocity).Magnitude());
            }

            _output.WriteLine($"MEASURE #540 Cosmographia SPK at tc - 1 us, tc, tc + 1 us: {worstPosition:E2} m, {worstVelocity:E2} m/s");
            Assert.True(worstPosition <= CosmographiaPosition, $"{worstPosition:E3} m");
            Assert.True(worstVelocity <= CosmographiaVelocity, $"{worstVelocity:E3} m/s");
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(spk);
        }
    }

    /// <summary>
    /// A conjunction whose secondary maneuvers 60 s before the TCA, read as an <see cref="ILocalizable"/> (its stored states)
    /// against the same analysis on the RK7(8) solutions of both participants (<c>InterpolateAt</c>): the TCA and the miss
    /// distance. The protected spacecraft is built to pass 200 m radially from the secondary's position 60 s after its burn,
    /// on a plane 20° away, by <c>prop2b</c> back to the start.
    /// </summary>
    [Fact]
    public void Conjunction_WithAManeuveringSecondary_ReadThroughItsStoredStates()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start);
        var window = new Window(Start, Start.AddHours(2.0));
        var step = TimeSpan.FromSeconds(10.0);
        var (secondary, _) = Apogee(-5561, Leo(earth), earth);
        var secondarySolution = secondary.Propagate(window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, ThirdBodies = [earth], CovariancePropagation = CovariancePropagationOptions.None });
        var tc = secondarySolution.Segments[1].BaseEpoch;
        var tca = tc.AddSeconds(60.0);
        var (r, v) = secondarySolution.InterpolateAt(tca);
        var axis = r.Normalize();
        double angle = 20.0 * IO.Astrodynamics.Constants.Deg2Rad;
        var turned = v * System.Math.Cos(angle) + axis.Cross(v) * System.Math.Sin(angle) + axis * axis.Dot(v) * (1.0 - System.Math.Cos(angle));
        var atTca = new StateVector(r + axis * 200.0, turned, earth, tca, Frame.ICRF);
        double back = -PropagationTimeArgument.Tt.SecondsBetween(Start, tca);
        long ticks = (long)System.Math.Round(back * TimeSpan.TicksPerSecond);
        var initial = SpiceApi.Instance.Propagate2Bodies(atTca, earth.GM, TimeSpan.FromTicks(ticks));
        initial = new StateVector(initial.Position, initial.Velocity, earth, Start, Frame.ICRF);
        var protectedCraft = new Spacecraft(-5562, "PE5562", 1000.0, initial, 3000.0, new Clock("PE5562_CLK", 65536));
        var protectedSolution = protectedCraft.Propagate(window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, ThirdBodies = [earth], CovariancePropagation = CovariancePropagationOptions.None });

        var search = new Window(tc.AddSeconds(-100.0), tc.AddSeconds(300.0));
        var throughStates = ConjunctionAssessment.Analyze(protectedCraft, secondary, search);
        var throughSolutions = ConjunctionAssessment.Analyze(protectedCraft, protectedSolution, secondary, secondarySolution, search);
        double tcaDelta = System.Math.Abs((throughStates.EncounterState.Epoch - throughSolutions.EncounterState.Epoch).TotalSeconds);
        double missDelta = System.Math.Abs(throughStates.EncounterState.MissDistanceMeters - throughSolutions.EncounterState.MissDistanceMeters);
        _output.WriteLine($"MEASURE #540 conjunction with a maneuvering ILocalizable: TCA S + {(throughSolutions.EncounterState.Epoch - Start).TotalSeconds:F6} s (designed {(tca - Start).TotalSeconds:F6} s), " +
                          $"miss {throughSolutions.EncounterState.MissDistanceMeters:F4} m; stored states - solutions: TCA {tcaDelta:E2} s, miss {missDelta:E2} m");
        var at = throughSolutions.EncounterState.Epoch;
        double secondaryRead = (secondary.GetGeometricStateRelativeTo(at, earth).Position - secondarySolution.InterpolateAt(at).position).Magnitude();
        double protectedRead = (protectedCraft.GetGeometricStateRelativeTo(at, earth).Position - protectedSolution.InterpolateAt(at).position).Magnitude();
        _output.WriteLine($"MEASURE #625 stored states - solution at the TCA: secondary {secondaryRead:E2} m, protected {protectedRead:E2} m");
        Assert.True(System.Math.Abs((throughSolutions.EncounterState.Epoch - tca).TotalSeconds) < 1.0);
        Assert.True(tcaDelta <= ConjunctionTca, $"TCA {tcaDelta:E3} s");
        Assert.True(missDelta <= ConjunctionMiss, $"miss {missDelta:E3} m");
    }

    /// <summary>
    /// The managed occultation of the Sun by the Earth seen from a spacecraft whose impulse falls at the edge of the shadow
    /// (#540's orbit turned in its plane), RK7(8) and Velocity-Verlet, against <c>gfoclt</c> on the SPK the library writes
    /// (a kernel-backed spacecraft): every edge within ±150 s of the impulse.
    /// </summary>
    [Theory]
    [InlineData("Apogee|RK78|10|Propagate|ICRF|Eclipse", -5571)]
    [InlineData("Apogee|VVd|10|Propagate|ICRF|Eclipse", -5572)]
    public void ManagedOccultation_NearABurn_IsThatOfGfoclt(string key, int naifId)
    {
        using var run = PropagatedArcsTests.ArcRun.Run(naifId, key);
        var tc = run.ImpulseEpochs[0];
        var sun = new CelestialBody(Stars.Sun, Frame.ICRF, run.Window.StartDate);
        var search = new Window(tc.AddSeconds(-150.0), tc.AddSeconds(150.0));
        Window[] Search(Spacecraft observer, OccultationType type) => observer.FindOccultationWindows(search, sun, run.ReadCenter, new OccultationSearchOptions { Step = TimeSpan.FromSeconds(1.0), TargetShape = ShapeType.Ellipsoid, FrontShape = ShapeType.Ellipsoid, OccultationType = type }).ToArray();
        double worst = 0.0;
        var edges = new List<double>();
        foreach (var type in new[] { OccultationType.Any, OccultationType.Full })
        {
            var managed = Search(run.Spacecraft, type);
            var spice = Search(run.Kernel, type);
            Assert.Equal(spice.Length, managed.Length);
            for (int i = 0; i < managed.Length; i++)
            {
                foreach (var (a, b) in new[] { (managed[i].StartDate, spice[i].StartDate), (managed[i].EndDate, spice[i].EndDate) })
                {
                    if (a <= search.StartDate || a >= search.EndDate) continue;
                    edges.Add((a - tc).TotalSeconds);
                    worst = System.Math.Max(worst, System.Math.Abs((a - b).TotalSeconds));
                }
            }
        }

        _output.WriteLine($"MEASURE #540 occultation near a burn {key.Replace('|', ' ')}: edges at tc + [{string.Join(", ", edges.Select(x => x.ToString("F3")))}] s, managed - gfoclt {worst:E2} s");
        Assert.NotEmpty(edges);
        Assert.True(worst <= (run.Integrator == "RK78" ? EdgesAgainstSpice : EdgesAgainstSpiceVv), $"managed - gfoclt {worst:E3} s");
    }

    /// <summary>
    /// The managed field-of-view search near a burn against <c>gftfov</c> on the kernels the library writes: the centre of the
    /// Earth crosses the circular field of view of two instruments 30 s before and 30 s after the impulse (their boresights
    /// along the direction of the Earth there, from a first propagation: the identity of ICRF before the impulse, the
    /// impulse's attitude after it), RK7(8), the orbit of <c>AttitudeRecordTests</c>.
    /// </summary>
    [Fact]
    public void ManagedFieldOfView_NearABurn_IsThatOfGftfov()
    {
        ApogeeHeightManeuver Chain(Spacecraft sc, Engine engine, CelestialBody earth, Time start)
        {
            var apogee = new ApogeeHeightManeuver(7200000.0, engine, start.AddSeconds(100.0), TimeSpan.Zero, earth);
            sc.SetManeuvers(apogee);
            return apogee;
        }

        // A first propagation: the epoch of the impulse, the attitude after it and the directions of the Earth
        Vector3 before = default, after = default;
        Time tc = default;
        using (var probe = AttitudeRecordTests.PropagatedCase.Run(-5581, "Custom", "RK78", Frame.ICRF, "Propagate", 2024,
                   new AttitudeRecordTests.PropagatedCase.Hooks { Configure = (sc, engine, earth, _, start) => Chain(sc, engine, earth, start), WriteKernels = false }))
        {
            tc = probe.Solution.Segments[1].BaseEpoch;
            before = probe.StateAt(tc.AddSeconds(-30.0)).Position.Inverse().Normalize();
            var q = probe.Spacecraft.Frame.GetStateOrientationToIcrf(tc.AddSeconds(30.0)).Rotation;
            after = probe.StateAt(tc.AddSeconds(30.0)).Position.Inverse().Normalize().Rotate(q.Conjugate());
        }

        static Vector3 Perpendicular(Vector3 b) => (System.Math.Abs(b.X) < 0.9 ? Vector3.VectorX : Vector3.VectorY).Cross(b).Normalize();
        using var run = AttitudeRecordTests.PropagatedCase.Run(-5582, "Custom", "RK78", Frame.ICRF, "Propagate", 2024, new AttitudeRecordTests.PropagatedCase.Hooks
        {
            Configure = (sc, engine, earth, _, start) =>
            {
                sc.AddCircularInstrument("BEFORE", 0.02, before, Perpendicular(before), Vector3.Zero, naifId: -5582901, model: "fov540");
                sc.AddCircularInstrument("AFTER", 0.02, after, Perpendicular(after), Vector3.Zero, naifId: -5582902, model: "fov540");
                Chain(sc, engine, earth, start);
            }
        });
        LabelAssert.Equal(tc, run.Solution.Segments[1].BaseEpoch);
        var search = new Window(tc.AddSeconds(-150.0), tc.AddSeconds(150.0));
        var step = TimeSpan.FromSeconds(5.0);
        double worst = 0.0;
        var edges = new List<double>();
        foreach (var instrument in run.Spacecraft.Instruments.Where(x => x.Name is "BEFORE" or "AFTER"))
        {
            var managed = instrument.FindFieldOfViewWindows(search, run.Earth, new FieldOfViewSearchOptions { Step = step, TargetShape = ShapeType.Point, TargetFrame = run.Earth.Frame }).ToArray();
            var spice = SpiceApi.Instance.FindWindowsInFieldOfViewConstraint(search, run.Spacecraft.NaifId, instrument.NaifId, run.Earth.NaifId, run.Earth.Frame, ShapeType.Point,
                Aberration.None, step).ToArray();
            Assert.Single(managed);
            Assert.Equal(spice.Length, managed.Length);
            foreach (var (a, b) in new[] { (managed[0].StartDate, spice[0].StartDate), (managed[0].EndDate, spice[0].EndDate) })
            {
                edges.Add((a - tc).TotalSeconds);
                worst = System.Math.Max(worst, System.Math.Abs((a - b).TotalSeconds));
            }
        }

        _output.WriteLine($"MEASURE #540 field of view near a burn: edges at tc + [{string.Join(", ", edges.Select(x => x.ToString("F3")))}] s, managed - gftfov {worst:E2} s");
        Assert.Equal(4, edges.Count);
        Assert.True(worst <= EdgesAgainstSpice, $"managed - gftfov {worst:E3} s");
    }
}
