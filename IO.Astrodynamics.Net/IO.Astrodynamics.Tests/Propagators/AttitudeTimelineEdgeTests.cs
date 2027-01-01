// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Propagator.Events;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Tests.Body;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Spacecraft = IO.Astrodynamics.Body.Spacecraft.Spacecraft;

namespace IO.Astrodynamics.Tests.Propagators;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;
using OrbitalParams = IO.Astrodynamics.OrbitalParameters.OrbitalParameters;

/// <summary>
/// The edges of the attitude timeline (#539, #547, #570; design of #554): the two clips of the impulse's attitude (choice
/// 6), <c>ManeuverEventDetector.HandleEvent</c> executing the impulse only (choice 10), no sentinel (choice 7), no
/// activation past the end (choice 8), the bookkeeping of the executed maneuvers (#570), an impulse whose attitude is
/// none, a gate the timeline puts at S where g is exactly 0 (R5 of the plan), and the CK the library writes on these
/// chains.
/// </summary>
/// <remarks>
/// <para>
/// The case and the references are those of <see cref="AttitudeTimelineTests"/>: the rules of <see cref="TimelineRules"/>
/// and the closed forms of the laws on the solution, the burns against <see cref="KeplerClosedForm"/>. The CK: written by
/// the library with its clock and frame kernels, read by <c>pxform</c> through a kernel-backed spacecraft, against the
/// managed attitude within <see cref="AttitudeRecordTests.ManagedAgainstCk"/> off the leads (the 1 µs before each discrete
/// change and the rounding of its encoded SCLK, [change − 1.5 µs, change + 0.3 µs]).
/// </para>
/// <para>
/// No limit of its own: the existing ones, and <see cref="TimelineRules.RuleBound"/>.
/// </para>
/// </remarks>
public class AttitudeTimelineEdgeTests
{
    private static readonly Time S = MinimumEpochGateTests.S;
    private const double MoonRadius = MinimumEpochGateTests.MoonRadius;
    private readonly ITestOutputHelper _output;

    public AttitudeTimelineEdgeTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    // The class's own range (#944: -9301 on, the ids, clocks and CK frames of WriteKernelsTests and TextKernelReplaceTests,
    // which load kernels of the same epochs in parallel); the frame of a spacecraft is its NAIF identifier times 1 000,
    // which the CK writer needs in an int, and the twin of a scenario run takes the identifier minus 100 000
    private static int _nextId = -944000;
    private static int NextId() => System.Threading.Interlocked.Decrement(ref _nextId);

    private AttitudeTimelineTests.Measures Verified(string key, AttitudeTimelineTests.TimelineRun run)
    {
        var m = AttitudeTimelineTests.Verify(run);
        _output.WriteLine($"MEASURE #539 timeline edge {key.Replace('|', ' ')}: windows - rules {m.Windows:E2} s, gates - rules {m.Gates:E2} s, " +
                          $"law at entries {m.AtEntries:E2} rad, between {m.Between:E2} rad, discrete {m.Discrete:E2} rad ({m.Checks} reads); " +
                          $"burns (s) [{string.Join(", ", run.Burns.Select(b => run.Seconds(b).ToString("F7")))}], - closed form [{string.Join(", ", m.BurnErrors.Select(x => x.ToString("E2")))}]; " +
                          $"activations [{string.Join(", ", m.Expected.Activations.Select(a => $"{a.Kind} {run.Seconds(a.Epoch):F7}"))}]");
        return m;
    }

    // The epochs of the library's discrete changes: the second record of each pair of CK records 1 µs apart
    private static Time[] DiscreteChanges(AttitudeTimelineTests.TimelineRun run)
    {
        var records = run.Spacecraft.Frame.CkRecords(run.Window, run.KernelGridStep);
        return records.Skip(1).Where((x, i) => (x.Epoch - records[i].Epoch).TotalSeconds <= 1.5e-6).Select(x => x.Epoch).ToArray();
    }

    // The epochs of the record strictly increase, and the activations of the rules never decrease
    private static void AssertMonotone(AttitudeTimelineTests.TimelineRun run, AttitudeTimelineTests.Measures m)
    {
        var record = run.Nodes();
        Assert.True(record.Zip(record.Skip(1), (x, y) => y.Epoch > x.Epoch).All(x => x), "the record is not monotone");
        var activations = m.Expected.Activations;
        Assert.True(activations.Zip(activations.Skip(1), (x, y) => y.Epoch >= x.Epoch).All(x => x), "the activations decrease");
        Assert.True(record[^1].Epoch <= run.Window.EndDate, "the record goes past the window");
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The two clips of choice 6
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The impulse's attitude clipped to S: the apogee raise at the perigee 2 s after S, whose thrust window opens f dt
    /// (about 8 s, f the lead of the centroid of the burn, #335) before, before S; with and without a leading nadir held 0
    /// s, which the impulse's attitude replaces at S (the same epoch, later in the chain). The windows of the impulse stay
    /// [tc − f dt, …]: only its attitude is
    /// clipped. The CK is written and is the managed attitude.
    /// </summary>
    [Theory]
    [InlineData("ClipS|RK|Propagate|ICRF|10")]
    [InlineData("ClipS|VV1|Propagate|ICRF|10")]
    [InlineData("ClipSLaw|RK|Propagate|ICRF|10")]
    [InlineData("ClipSLaw|VV1|Propagate|ICRF|10")]
    public void ImpulseAttitude_ClippedToTheStart(string key)
    {
        var run = AttitudeTimelineTests.TimelineRun.Run(NextId(), key);
        var m = Verified(key, run);
        var impulse = run.Chain.OfType<ImpulseManeuver>().Single();
        Assert.True(impulse.ThrustWindow!.Value.StartDate < S, "the thrust window opens after S");
        var discrete = m.Expected.Activations.Single(a => a.Kind == "discrete");
        LabelAssert.Equal(S, discrete.Epoch);
        AssertMonotone(run, m);
        AttitudeTimelineTests.AssertMeasures(run, m);
        AssertCk(run, m);
    }

    /// <summary>
    /// The impulse's attitude clipped to the previous activation (#577 choice 12): a perigee raise at the apogee after
    /// S + 3 500 held until 5 s before the next perigee, then an apogee raise there, whose thrust window opens 10.7 s before
    /// its burn, before the end of the first one's window. With a leading nadir (ClipLastLaw), the nadir resumes at that
    /// end, the last activation: the second impulse's attitude is clipped to it and replaces it there (a law of zero length,
    /// the same epoch, later in the chain). Without it (ClipLast) the last activation is the first impulse's attitude, at
    /// its own thrust start: nothing is clipped, the second impulse's attitude opens at its thrust start, inside the first
    /// one's maneuver window. The library's discrete change (the CK's pair of records 1 µs apart) against the library's
    /// windows.
    /// </summary>
    [Theory]
    [InlineData("ClipLast|RK|Propagate|ICRF|10")]
    [InlineData("ClipLast|VV1|Propagate|ICRF|10")]
    [InlineData("ClipLastLaw|RK|Propagate|ICRF|10")]
    [InlineData("ClipLastLaw|VV1|Propagate|ICRF|10")]
    public void ImpulseAttitude_ClippedToThePreviousActivation(string key)
    {
        var run = AttitudeTimelineTests.TimelineRun.Run(NextId(), key);
        var m = Verified(key, run);
        var impulses = run.Chain.OfType<ImpulseManeuver>().ToArray();
        Assert.Equal(2, run.Burns.Count);
        Assert.True(impulses[1].ThrustWindow!.Value.StartDate < impulses[0].ManeuverWindow!.Value.EndDate, "no clip: the second thrust window opens after the first window");
        // The library's change to the second impulse's attitude: the first discrete change after the first one's
        var first = impulses[0].ThrustWindow!.Value.StartDate;
        var change = DiscreteChanges(run).First(c => (c - first).TotalSeconds > 1e-3);
        var clip = key.StartsWith("ClipLastLaw") ? impulses[0].ManeuverWindow!.Value.EndDate : impulses[1].ThrustWindow.Value.StartDate;
        double fromClip = (change - clip).TotalSeconds;
        double fromThrust = (change - impulses[1].ThrustWindow.Value.StartDate).TotalSeconds;
        _output.WriteLine($"MEASURE #539 timeline edge {key.Replace('|', ' ')}: the second impulse's attitude - {(key.StartsWith("ClipLastLaw") ? "the end of the first window" : "its thrust start")} " +
                          $"{fromClip:E2} s, - its thrust start {fromThrust:E2} s");
        Assert.True(System.Math.Abs(fromClip) <= TimelineRules.RuleBound, $"the change {fromClip:E3} s from the clip");
        if (key.StartsWith("ClipLastLaw"))
        {
            // Clipped: after its thrust start, by the 3.8 s of the overlap
            Assert.True(fromThrust > 1.0, $"not clipped: {fromThrust:E3} s from its thrust start");
        }

        AssertMonotone(run, m);
        AttitudeTimelineTests.AssertMeasures(run, m);
        AssertCk(run, m);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Choice 10: HandleEvent executes the impulse only
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>ManeuverEventDetector.HandleEvent</c> (internal since decision 88 of #668) on an impulse → attitude → impulse chain: it executes the impulse
    /// (its ΔV added to the state, its windows set, the fuel burned, the attitude the front along ΔV) and nothing else: the
    /// attitude chained after it is neither executed nor recorded, and no next detector is returned (#539, choice 10).
    /// </summary>
    [Fact]
    public void HandleEvent_ExecutesTheImpulseOnly()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, S, gravitationalParameter: TestHelpers.EarthKernelGm);
        var (spacecraft, chain, _, _) = AttitudeTimelineTests.Build(NextId(), "M0", MinimumEpochGateTests.Orbit(earth, 0.0), earth);
        var impulse = (ImpulseManeuver)chain[0];
        var detector = new ManeuverEventDetector(impulse);
        var state = spacecraft.InitialOrbitalParameters.ToStateVector();
        var velocity = state.Velocity;
        int records = spacecraft.Frame.AttitudeNodes().Count();

        var result = detector.HandleEvent(state, spacecraft);

        Assert.Equal(EventAction.StopAndRestart, result.Action);
        Assert.Null(result.NextDetector);
        Assert.Equal(velocity + impulse.DeltaV, result.ModifiedState.Velocity);
        Assert.True(impulse.DeltaV.Magnitude() > 100.0);
        Assert.NotNull(result.Orientation);
        Assert.True(AttitudeRecordTests.RotationAngle(AttitudeRecordTests.MinimalRotation(Spacecraft.Front, impulse.DeltaV), v => v.Rotate(result.Orientation.Rotation)) < 1e-15);
        Assert.True(impulse.ThrustWindow.HasValue && impulse.ManeuverWindow.HasValue);
        Assert.True(impulse.FuelBurned > 0.0);
        Assert.Null(chain[1].ManeuverWindow);
        Assert.Null(chain[1].ThrustWindow);
        Assert.Null(chain[2].ManeuverWindow);
        Assert.Equal(new[] { impulse }, spacecraft.ExecutedManeuvers.ToArray());
        Assert.Same(chain[1], spacecraft.StandbyManeuver);
        Assert.Equal(records, spacecraft.Frame.AttitudeNodes().Count());
    }

    /// <summary>When the preconditions of the impulse fail, <c>HandleEvent</c> continues with the same detector and changes
    /// nothing, as before #539.</summary>
    [Fact]
    public void HandleEvent_PreconditionsFail_Continues()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, S, gravitationalParameter: TestHelpers.EarthKernelGm);
        var spacecraft = new Spacecraft(NextId(), "TLEDGEPRE", 1000.0, MinimumEpochGateTests.Orbit(earth, 0.0), 3000.0, new Clock("TLEDGEPRE_CLK", 65536));
        var tank = new FuelTank("ft", 1000.0, 1000.0, "model", "sn");
        spacecraft.AddFuelTank(tank);
        var engine = new Engine("eng", 300.0, 10.0, tank, "model", "sn");
        spacecraft.AddEngine(engine);
        var impulse = new NeverReadyImpulse(earth, S, engine);
        spacecraft.SetManeuvers(impulse, new NadirAttitude(S, TimeSpan.Zero, earth));
        var detector = new ManeuverEventDetector(impulse);
        var state = spacecraft.InitialOrbitalParameters.ToStateVector();

        var result = detector.HandleEvent(state, spacecraft);

        Assert.Equal(EventAction.Continue, result.Action);
        Assert.Same(detector, result.NextDetector);
        Assert.Same(state, result.ModifiedState);
        Assert.Null(result.Orientation);
        Assert.Null(impulse.ThrustWindow);
        Assert.Empty(spacecraft.ExecutedManeuvers);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Choice 7: no sentinel; choice 8: no activation past the end
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// D: a leading nadir that is exactly the identity at S (−r̂ along the front, +Y) is recorded like any rotation (no
    /// sentinel, choice 7): the attitude is it at S and the nadir after; the CK the library writes is read by
    /// <c>pxform</c> from S on (before #539: not recorded, the first entry at S + 60 s, <c>pxform</c> failed before it).
    /// </summary>
    [Theory]
    [InlineData("D|VV1|Propagate|ICRF|60")]
    [InlineData("D|RK|Propagate|ICRF|60")]
    public void LeadingAttitude_TheIdentityAtTheStart_IsRecorded(string key)
    {
        var run = AttitudeTimelineTests.TimelineRun.Run(NextId(), key);
        var m = Verified(key, run);
        var first = run.Nodes().First();
        LabelAssert.Equal(S, first.Epoch);
        Assert.True(AttitudeRecordTests.RotationAngle(v => v, v => v.Rotate(first.Rotation)) < 1e-15);
        AttitudeTimelineTests.AssertMeasures(run, m);
        // The CK from S on, at its nodes, where it holds the law (#955, C9: the attitude between them is the law, which the
        // CK interpolates): S and every 60 s
        var nodes = run.Nodes().Select(x => x.Epoch).Where(t => t <= S.AddSeconds(240.0)).ToArray();
        var reads = AssertCk(run, m, nodes);
        Assert.Equal(5, reads);
    }

    /// <summary>
    /// K (choice 8): impulse → LVLH (5 000 s) → prograde whose activation falls after the end of a 2 h window. The prograde
    /// is not executed (null windows, not in <c>ExecutedManeuvers</c>, still the standby maneuver), the record ends at the
    /// end of the window, and the LVLH law is in force to it. Also a leading hold past the end (the impulse never fires),
    /// a leading minimum epoch past the end (nothing is executed), and a resumed law past the end (not activated).
    /// </summary>
    [Theory]
    [InlineData("K|RK|Propagate|ICRF|10")]
    [InlineData("K|VV1|Propagate|ICRF|10")]
    [InlineData("LeadPast|RK|Propagate|ICRF|10")]
    [InlineData("LeadPast|VV1|Propagate|ICRF|10")]
    [InlineData("MinPast|RK|Propagate|ICRF|10")]
    [InlineData("MinPast|VV1|Propagate|ICRF|10")]
    [InlineData("Npast|RK|Propagate|ICRF|10")]
    [InlineData("Npast|VV1|Propagate|ICRF|10")]
    public void ActivationPastTheEnd_IsNotExecuted(string key)
    {
        var run = AttitudeTimelineTests.TimelineRun.Run(NextId(), key);
        var m = Verified(key, run);
        AttitudeTimelineTests.AssertMeasures(run, m);
        AssertMonotone(run, m);
        var notExecuted = run.Chain.Where(x => !m.Expected.Executed.Contains(x)).ToArray();
        switch (run.Letter)
        {
            case "K":
                Assert.Equal(new[] { run.Chain[2] }, notExecuted);
                Assert.Same(run.Chain[2], run.Spacecraft.StandbyManeuver);
                break;
            case "LeadPast":
                Assert.Empty(run.Burns);
                Assert.Equal(new[] { run.Chain[1] }, notExecuted);
                Assert.True(run.Chain[1].MinEpoch > run.Window.EndDate);
                break;
            case "MinPast":
                Assert.Empty(run.Burns);
                Assert.Empty(run.Spacecraft.ExecutedManeuvers);
                Assert.Single(run.Nodes(), x => x.Epoch < run.Window.EndDate);
                break;
            case "Npast":
                Assert.DoesNotContain(m.Expected.Activations, a => a.Kind == "resumed");
                break;
        }

        LabelAssert.Equal(run.Window.EndDate, run.Nodes().Last().Epoch);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // #570: the executed maneuvers
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// #570: <c>ExecutedManeuvers</c> holds every maneuver the chain executed, leading, chained and trailing attitudes and
    /// impulses, once each, in the order of the chain (before #539 a leading attitude was missing, and the first impulse
    /// after it, B, C, E2, F3, L: indices {0, 2}); <c>ToOpm</c> writes the impulses, their ignition the opening of their
    /// thrust window and their mass the fuel of the rocket equation; the summary of a scenario merges their windows and sums
    /// their fuel. Against the chain and the rules, never a recorded value. Both integrators, <c>Spacecraft.Propagate</c> and
    /// <c>Scenario.Simulate</c>.
    /// </summary>
    [Theory]
    [InlineData("E2|RK|Propagate|ICRF|10")]
    [InlineData("E2|VV1|Scenario|ICRF|10")]
    [InlineData("B|RK|Scenario|ICRF|10")]
    [InlineData("B|VV1|Propagate|ICRF|10")]
    [InlineData("C|RK|Propagate|ICRF|10")]
    [InlineData("NPI|RK|Propagate|ICRF|10")]
    [InlineData("NPI|VV1|Scenario|ICRF|10")]
    [InlineData("L|RK|Scenario|ICRF|10")]
    [InlineData("L|VV1|Propagate|ICRF|10")]
    public void ExecutedManeuvers_HoldTheWholeChain(string key)
    {
        var run = AttitudeTimelineTests.TimelineRun.Run(NextId(), key);
        var m = Verified(key, run);
        AttitudeTimelineTests.AssertMeasures(run, m);
        var executed = run.Spacecraft.ExecutedManeuvers.ToArray();
        Assert.Equal(run.Chain.Where(x => m.Expected.Executed.Contains(x)).ToArray(), executed);
        Assert.Equal(executed.Length, executed.Distinct().Count());
        Assert.Contains(run.Chain[0], executed);

        // ToOpm: the impulses
        // At the end of the window, by which every impulse executed: an OPM carries the maneuvers executed by its epoch (#658)
        var opm = run.Spacecraft.ToOpm(epoch: run.Window.EndDate, options: new OpmExportOptions { IncludeKeplerianElements = false }).Data.Maneuvers.ToArray();
        var impulses = executed.OfType<ImpulseManeuver>().ToArray();
        Assert.Equal(impulses.Length, opm.Length);
        double mass = 2000.0;
        for (int k = 0; k < impulses.Length; k++)
        {
            var (thrust, _) = m.Expected.Windows[impulses[k]];
            double fuel = TimelineRules.FuelBurned(mass, impulses[k].DeltaV.Magnitude(), 300.0);
            mass -= fuel;
            Assert.True(System.Math.Abs(fuel + opm[k].ManDeltaMass) <= 1e-9, $"impulse {k}: delta mass {opm[k].ManDeltaMass} against {fuel}");
            if (TimelineRules.Checked)
            {
                // MAN_EPOCH_IGNITION is the UTC of the ignition, the time system of the OPM (#479)
                Assert.True(System.Math.Abs((thrust.StartDate.ToUtc().DateTime - opm[k].ManEpochIgnition).TotalSeconds) <= TimelineRules.RuleBound, $"impulse {k}: ignition");
            }
        }

        // The summary: the merged windows and the fuel of the rules
        var summary = run.Summary;
        var windows = m.Expected.Executed.Select(x => m.Expected.Windows[x].Maneuver).ToArray();
        var start = windows.Min(x => x.StartDate);
        var end = windows.Max(x => x.EndDate);
        _output.WriteLine($"MEASURE #570 {key.Replace('|', ' ')}: executed [{string.Join(",", executed.Select(x => Array.IndexOf(run.Chain, x)))}], " +
                          $"summary window - rules [{(summary.ManeuverWindow!.Value.StartDate - start).TotalSeconds:E2}, {(summary.ManeuverWindow.Value.EndDate - end).TotalSeconds:E2}] s, " +
                          $"fuel - rocket equation {summary.FuelConsumption - m.Expected.Fuel:E2} kg");
        Assert.True(System.Math.Abs(summary.FuelConsumption - m.Expected.Fuel) <= 1e-9);
        if (TimelineRules.Checked)
        {
            Assert.True(System.Math.Abs((summary.ManeuverWindow.Value.StartDate - start).TotalSeconds) <= TimelineRules.RuleBound);
            Assert.True(System.Math.Abs((summary.ManeuverWindow.Value.EndDate - end).TotalSeconds) <= TimelineRules.RuleBound);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // A gate at S where g is zero (an impulse without an attitude is unreachable since TryExecute is internal, decision
    // 48 of #668: its test and NoAttitudeImpulse went)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// R5: a leading nadir held 0 s puts the gate of the impulse after it at S (choice 4), where the orbit given by Keplerian
    /// elements at its apogee has g = r·v exactly 0; by #577's rule of a zero at a gate equal to the base (choice 6) the
    /// perigee raise fires there in RK7(8), at the end of the first step in Velocity-Verlet. Without the leading attitude the
    /// impulse's minimum epoch is before the base, and the zero at S is a crossing there too (#580, GMAT's convention,
    /// decided by S. Guillet, 2026-11-17): the same burn; before 11.0.0 it fired one orbit later.
    /// </summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV1")]
    public void LeadingHoldZero_GateAtTheStartWhereGIsZero_FiresThere(string integrator)
    {
        var withLead = AttitudeTimelineTests.TimelineRun.Run(NextId(), $"R5|{integrator}|Propagate|ICRF|10");
        var alone = AttitudeTimelineTests.TimelineRun.Run(NextId(), $"R5alone|{integrator}|Propagate|ICRF|10");
        var sv = withLead.InitialIcrf.ToStateVector();
        Assert.Equal(0.0, sv.Position.Dot(sv.Velocity));
        double burn = withLead.Seconds(withLead.Burns[0]);
        double later = alone.Seconds(alone.Burns[0]);
        var orbit = new KeplerClosedForm(withLead.Center.GM, sv.Position, sv.Velocity, 0.0);
        LabelAssert.Equal(S, withLead.Chain[1].MinEpoch);
        _output.WriteLine($"MEASURE #539 R5 {integrator}: the burn after a leading nadir held 0 s at S + {burn:R} s, without it at S + {later:R} s (period {orbit.T:F3} s)");
        if (integrator == "RK")
        {
            LabelAssert.Equal(S, withLead.Burns[0]);
        }
        else
        {
            Assert.InRange(burn, 0.0, 1.0 + 1e-6);
        }

        Assert.Equal(burn, later);
        var m = AttitudeTimelineTests.Verify(withLead);
        if (TimelineRules.Checked) Assert.True(m.Windows <= TimelineRules.RuleBound);
        Assert.True(m.Discrete <= AttitudeRecordTests.DiscreteLaw);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // An attitude activated at its own minimum epoch
    // ---------------------------------------------------------------------------------------------------------------------

    // A prograde held hold seconds from its minimum epoch, then a nadir, on #569's orbit from its apogee at start
    private static (Spacecraft, Attitude Prograde, Attitude Nadir) ProgradeThenNadir(CelestialBody center, Time start, Time minimumEpoch,
        double hold, OrbitalParams orbit)
    {
        int id = NextId();
        var spacecraft = new Spacecraft(id, $"TL{-id}", 1000.0, orbit, 3000.0, new Clock($"TL{-id}_CLK", 65536));
        var tank = new FuelTank("ft", 1000.0, 1000.0, "model", "sn");
        spacecraft.AddFuelTank(tank);
        var engine = new Engine("eng", 300.0, 10.0, tank, "model", "sn");
        spacecraft.AddEngine(engine);
        var prograde = new ProgradeAttitude(minimumEpoch, TimeSpan.FromSeconds(hold), center);
        var nadir = new NadirAttitude(start, TimeSpan.Zero, center);
        spacecraft.SetManeuvers(prograde, nadir);
        return (spacecraft, prograde, nadir);
    }

    /// <summary>
    /// A prograde held 0 s from its own minimum epoch, given as a TDB label off the TT grid of the Earth, then a nadir: its
    /// window is [M, M] and the nadir activates at M, never before (the end of the hold, the epoch of its TT seconds
    /// truncated to the tick, fell one tick before M for 21 of these 40 epochs before the clamp: the window swapped its ends
    /// and the nadir activated one tick before the prograde). Since the epoch of a number of seconds is its nearest tick
    /// (#625), the TT seconds of each of the 40 give back M itself, so the clamp is not reached here. The rule: the
    /// activation is the minimum epoch, the end of a hold of 0 is the activation.
    /// </summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV1")]
    public void AttitudeAtItsMinimumEpoch_HoldZero_EndsAtItsActivation(string integrator)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, S, gravitationalParameter: TestHelpers.EarthKernelGm);
        int off = 0;
        for (int k = 0; k < 40; k++)
        {
            var minimum = S.AddSeconds(300.0 + k * 1.3e-8 + 7e-8);
            var (spacecraft, prograde, nadir) = ProgradeThenNadir(earth, S, minimum, 0.0, MinimumEpochGateTests.Orbit(earth, System.Math.PI));
            IntegratorOptions propagator = integrator == "RK" ? new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 } : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) };
            spacecraft.Propagate(new Window(S, S.AddSeconds(600.0)), new PropagationOptions { Integrator = propagator, ThirdBodies = [earth], CovariancePropagation = CovariancePropagationOptions.None });
            // The epoch of its TT seconds from S, the nearest tick: the minimum epoch itself (#625)
            if (PropagationTimeArgument.Tt.EpochAt(S, PropagationTimeArgument.Tt.SecondsBetween(S, minimum)) != minimum) off++;
            LabelAssert.Equal(minimum, prograde.ThrustWindow!.Value.StartDate);
            LabelAssert.Equal(minimum, prograde.ManeuverWindow!.Value.StartDate);
            LabelAssert.Equal(minimum, prograde.ManeuverWindow.Value.EndDate);
            LabelAssert.Equal(minimum, nadir.ThrustWindow!.Value.StartDate);
            LabelAssert.Equal(minimum, nadir.ManeuverWindow!.Value.StartDate);
            LabelAssert.Equal(minimum, nadir.MinEpoch);
            Assert.Equal(new Maneuver.Maneuver[] { prograde, nadir }, spacecraft.ExecutedManeuvers.ToArray());
        }

        _output.WriteLine($"MEASURE #539 attitude at its minimum epoch, hold 0, {integrator}: {off} of 40 epochs whose TT seconds do not give the epoch back");
        Assert.Equal(0, off);
    }

    /// <summary>
    /// A minimum epoch given in UTC: the attitude activates at its TDB label, as every epoch of the propagation (#501,
    /// #508): its windows and the nadir after it are labelled TDB. About the Earth (TT) and about the Moon (TDB) across the
    /// leap second of 2016-12-31, a hold of 60 s ends 60 s of the time argument after the activation, where the nadir
    /// activates (by the calendar of UTC it ended 61 s after it, the leap second counted twice, the TDB path only). The
    /// rules: the activation at <c>ToTdb()</c> of the minimum epoch, its end 60 TT seconds (Earth) or 60 TDB seconds (Moon)
    /// after it.
    /// </summary>
    [Theory]
    [InlineData("Earth", "RK")]
    [InlineData("Earth", "VV1")]
    [InlineData("Moon", "RK")]
    [InlineData("Moon", "VV1")]
    public void AttitudeAtAUtcMinimumEpoch_LabelledTdb_HeldAcrossALeapSecond(string centre, string integrator)
    {
        var minimum = new Time(new DateTime(2016, 12, 31, 23, 59, 30), TimeScale.UTC);
        var start = minimum.ToTdb().AddSeconds(-30.0);
        var body = new CelestialBody(centre == "Moon" ? PlanetsAndMoons.Moon : PlanetsAndMoons.Earth, Frame.ICRF, start);
        double ra = centre == "Moon" ? MoonRadius + 300000.0 : MinimumEpochGateTests.Apogee0;
        double rp = centre == "Moon" ? MoonRadius + 100000.0 : 6778137.0;
        var orbit = new KeplerianElements((ra + rp) / 2.0, (ra - rp) / (ra + rp), 0.9, 0.3, 1.1, System.Math.PI, body, start, Frame.ICRF);
        var (spacecraft, prograde, nadir) = ProgradeThenNadir(body, start, minimum, 60.0, orbit);
        IntegratorOptions propagator = integrator == "RK" ? new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 } : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) };
        var solution = spacecraft.Propagate(new Window(start, start.AddSeconds(600.0)), new PropagationOptions { Integrator = propagator, ThirdBodies = [body], CovariancePropagation = CovariancePropagationOptions.None });

        var activation = prograde.ThrustWindow!.Value.StartDate;
        var end = prograde.ManeuverWindow!.Value.EndDate;
        double hold = TimelineRules.SecondsBetween(activation, end, centre == "Earth");
        _output.WriteLine($"MEASURE #539 attitude at a UTC minimum epoch, {centre} {integrator}: activation {activation.Scale} - minimum " +
                          $"{(activation - minimum).TotalSeconds:E2} s, hold {hold - 60.0:E2} s from 60 s, nadir - end {(nadir.ThrustWindow!.Value.StartDate - end).TotalSeconds:E2} s");
        Assert.Equal(IO.Astrodynamics.TimeSystem.TimeScale.TDB, activation.Scale);
        LabelAssert.Equal(minimum.ToTdb(), activation);
        LabelAssert.Equal(activation, prograde.ManeuverWindow.Value.StartDate);
        Assert.Equal(IO.Astrodynamics.TimeSystem.TimeScale.TDB, prograde.ManeuverWindow.Value.StartDate.Scale);
        Assert.Equal(IO.Astrodynamics.TimeSystem.TimeScale.TDB, end.Scale);
        LabelAssert.Equal(end, nadir.ThrustWindow.Value.StartDate);
        Assert.Equal(IO.Astrodynamics.TimeSystem.TimeScale.TDB, nadir.ThrustWindow.Value.StartDate.Scale);
        Assert.True(System.Math.Abs(hold - 60.0) <= TimelineRules.RuleBound, $"hold {hold:R} s");
        var summary = new SpacecraftSummary(spacecraft, solution.Maneuvers);
        LabelAssert.Equal(activation, summary.ManeuverWindow!.Value.StartDate);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The CK
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Writes the clock, frame and CK kernels of the run, loads them, reads the attitude by <c>pxform</c> through a
    /// kernel-backed spacecraft every second and about each activation, off the leads, against the managed attitude where
    /// the CK holds it: at its nodes and over a discrete attitude (#955, C9).</summary>
    /// <returns>The number of reads.</returns>
    private int AssertCk(AttitudeTimelineTests.TimelineRun run, AttitudeTimelineTests.Measures m, Time[] epochs = null)
    {
        var sc = run.Spacecraft;
        string directory = $"Data/User/AttitudeTimeline539/{sc.Name}";
        Directory.CreateDirectory(directory);
        string stem = sc.Name.ToLowerInvariant();
        // Deleted before the FileInfo is made: FileInfo.Exists, read by LoadKernels, is cached at its first read
        FileInfo NewFile(string name)
        {
            var path = Path.Combine(directory, name);
            File.Delete(path);
            return new FileInfo(path);
        }

        var clock = NewFile(stem + ".tsc");
        var frame = NewFile(stem + ".tf");
        var ck = NewFile(stem + ".bc");
        // The SPK too: the kernel-backed spacecraft reads its initial state, which throws without one since #454
        var spk = NewFile(stem + ".bsp");
        sc.Clock.Write(clock);
        sc.Frame.Write(frame);
        sc.WriteEphemeris(spk, run.Window, run.KernelGridStep);
        // Each kernel unloaded in the finally once loaded, so that a failed load leaves none of the others (#944)
        var loaded = new List<FileInfo>();
        try
        {
            foreach (var file in new[] { clock, frame, spk })
            {
                SpiceApi.Instance.LoadKernels(file);
                loaded.Add(file);
            }

            sc.WriteOrientation(ck, run.Window, run.KernelGridStep);
            SpiceApi.Instance.LoadKernels(ck);
            try
            {
                var kernel = new Spacecraft(sc.NaifId, sc.Name, S, 1000.0, 3000.0, new Clock(sc.Name + "_CLK", 65536));
                // The changes after the start, each with its lead; an activation at the start has none
                var changes = m.Expected.Activations.Select(a => a.Epoch).Where(x => x > S).ToArray();
                var reads = epochs ?? Enumerable.Range(0, (int)(run.Window.EndDate - S).TotalSeconds).Select(i => S.AddSeconds(i))
                    .Concat(changes.SelectMany(c => new[] { c.AddSeconds(-1e-3), c.AddSeconds(2.5e-6), c.AddSeconds(1e-3) }))
                    .Where(t => t >= S && t <= run.Window.EndDate).ToArray();
                double worst = 0.0;
                int count = 0;
                // The CK is the managed attitude at its nodes and over a discrete attitude, which does not turn; between
                // the nodes of a law it interpolates the law the managed attitude evaluates (#955, C9)
                var nodes = new HashSet<Time>(run.Nodes().Select(x => x.Epoch));
                foreach (var t in reads)
                {
                    if (changes.Any(c => (t - c).TotalSeconds >= -1.5e-6 && (t - c).TotalSeconds <= 0.3e-6 + TimelineRules.RuleBound)) continue;
                    var orientation = sc.Frame.GetStateOrientationToIcrf(t);
                    if (!nodes.Contains(t) && orientation.AngularVelocity != Vector3.Zero) continue;
                    var read = kernel.Frame.GetStateOrientationToIcrf(t).Rotation;
                    worst = System.Math.Max(worst, AttitudeRecordTests.RotationAngle(orientation.Rotation, read));
                    count++;
                }

                _output.WriteLine($"MEASURE #539 timeline edge {run.Key.Replace('|', ' ')} CK: managed - pxform {worst:E2} rad over {count} reads");
                Assert.True(worst <= AttitudeRecordTests.ManagedAgainstCk, $"managed - CK {worst:E3} rad");
                return count;
            }
            finally
            {
                SpiceApi.Instance.UnloadKernels(ck);
            }
        }
        finally
        {
            for (int i = loaded.Count - 1; i >= 0; i--)
            {
                SpiceApi.Instance.UnloadKernels(loaded[i]);
            }
        }
    }
}

/// <summary>An impulse whose preconditions never hold.</summary>
internal sealed class NeverReadyImpulse : ImpulseManeuver
{
    internal NeverReadyImpulse(CelestialItem center, Time minimumEpoch, Engine engine) : base(engine, minimumEpoch, TimeSpan.Zero, center)
    {
    }

    public override double ComputeEventValue(StateVector localState) => localState.Position.Dot(localState.Velocity);

    public override CrossingDirection EventCrossingDirection => CrossingDirection.NegativeToPositive;

    public override bool CheckPreconditions(StateVector state) => false;

    protected override Vector3 Execute(StateVector vector) => vector.Velocity.Normalize() * 10.0;
}
