using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Tests.Propagators;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Spacecraft = IO.Astrodynamics.Body.Spacecraft.Spacecraft;

namespace IO.Astrodynamics.Tests.Body;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The attitude and the states of a propagated spacecraft as the library reads them (the managed path) and as it writes them
/// (its CK and SPK), against CSPICE in the process on the kernels the library writes and against the closed forms of the
/// attitude laws (#523, #524, #529, #534, #535; choice 14 of the design of #537). Never a quaternion the library wrote and
/// read back, never a snapshot.
/// </summary>
/// <remarks>
/// <para>
/// <b>The readers.</b> The CK and the SPK are read by CSPICE through a kernel-backed spacecraft built on the written kernels:
/// its frame is <c>sxform(SC, J2000)</c> (<see cref="SpiceApi.TransformFrame(Time, Frame, Frame)"/>: the rotation of
/// <c>pxform</c> and the angular velocity of <c>xf2rav</c>, ICRF relative to the spacecraft in its axes), its positions
/// <c>spkezr</c>. The instruments are read by <c>pxform(instrument, J2000)</c> on the frame kernels the library writes.
/// </para>
/// <para>
/// <b>The closed forms</b>, written in the test: nadir, the minimal rotation (Rodrigues) taking the front +Y to -r;
/// prograde, to v; TRIAD, the rotation taking the triad of the body vectors to that of the directions; the instrument
/// pointing, the minimal rotation taking the boresight in the spacecraft frame (<c>pxform(instrument, SC)</c>) to the Moon;
/// the impulse, the front along the delta-V rotated to ICRF by <c>pxform</c>. The state they take: the solution of the
/// propagation, rotated from its frame to ICRF by <c>pxform</c>, never the SPK the library wrote. In SSB mode the solution
/// is relative to the Sun: less the Earth's state of <c>spkezr</c> on the planetary ephemeris. The positions are measured
/// across the impulses too, the stored states being split into arcs at each impulse (#540).
/// The Velocity-Verlet path of <c>Scenario.Simulate</c> keeps no solution: that of a twin propagated by
/// <c>Spacecraft.Propagate</c> with the scenario's bodies, whose stored states equal the scenario's to the bit. The
/// directions of the Sun and the Moon: <c>spkezr</c> from the Earth, geometric, as the attitudes read them
/// (<c>Aberration.None</c>, which the instrument pointing is given here: its light-time direction, its default since #549,
/// is checked against <c>spkcvo_c</c> in <see cref="Maneuvers.InstrumentPointingAttitudeTests"/>). The angular velocity of a law: the
/// rotation of its closed form over 0.1 s.
/// </para>
/// <para>
/// <b>The case</b> of the prototype probe: an inclined LEO (a = 6 778 137 m, e = 0.001, i = 51.6°) from 2024-03-01 12:00
/// TDB, one hour, its SPK and CK every 10 s (the output step before #955, C10, their window in the time argument of
/// the propagation), the Earth, the Moon and the Sun; Velocity-Verlet at that step or RK7(8) at 1e-12;
/// the six inertial initial frames F; the paths of <c>Spacecraft.Propagate</c> and <c>Scenario.Simulate</c>; SSB mode;
/// an epoch after 2025-01-19, where the spacing of the encoded SCLK doubles. Each spacecraft carries three instruments,
/// their Euler angles (0.3, 0.5, 0.2), (0, π/2, 0) and (-0.7, 1.1, 2.3).
/// </para>
/// <para>
/// <b>The leads.</b> The CK repeats the earlier attitude 1 µs before each discrete change and ramps over that microsecond
/// (choice 2): the comparisons of the managed path with the CK leave out [change - 1.5 µs, change + 0.3 µs], the lead
/// and the rounding of the encoded SCLK of its records.
/// </para>
/// <para>
/// <b>The exact attitude</b> (#955, C9, decided by S. Guillet, 2026-12-11): the managed attitude is the law on the solution
/// at every epoch, compared with the closed form of the law at every epoch read; with the CK at its nodes (the entries,
/// <c>SpacecraftFrame.AttitudeNodes</c>) and over a discrete attitude, where the CK holds it; the CK between its nodes
/// against the law, the SLERP residual of its grid. Before, the managed attitude was the SLERP of the samples the CK holds.
/// </para>
/// <para>
/// <b>Limits.</b> Twice the worst over Linux, Windows and macOS arm64 (CI run 41522747911, 2026-11-02), rounded up at
/// the second significant digit. The cases at the worst of each limit run in every CI job; the rest of the grid is in the
/// Validation category (Linux).
/// </para>
/// </remarks>
public class AttitudeRecordTests
{
    // The limits of the attitude against the CK, its rate, the instruments and the spacecraft frame are set by #955 (C9),
    // their figures in their summaries; the others: twice the worst over Linux, Windows and macOS arm64 (CI run
    // 41522747911, 2026-11-02, MEASURE lines), rounded up at
    // the second significant digit: the 162 cases of the grid on Linux, the 13 worst cases (WorstCases, run by
    // WorstCase_MatchesSpice in this class and AttitudeRecordGridPart1Tests to Part3Tests) on Windows and macOS arm64,
    // and the chains of NearEpochChain (managed - CK and its rate); every worst below is the same on the three,
    // L / W / M equal to the printed digit, and the case of each worst is in WorstCases. The occultation against its
    // twin, measured 0 on the three, keeps its one tick. Where twice the printed worst falls on a rounding boundary, the Linux worst is read at
    // six digits from the same 162 cases with only the format of the MEASURE line changed (Linux x64, 2026-11-02, every
    // row equal to CI Linux at the printed digits)

    /// <summary>The managed rotation against the CK (<c>pxform</c>) at its nodes and over a discrete attitude, off the leads,
    /// in 2024 and 2026: since #955 (C9) the CK holds the law there, which the managed attitude evaluates, the spacing of
    /// the encoded SCLK no longer entering (6.14e-10 rad and 1.29e-9 rad from 2025-01-19 before, the SLERP of the same
    /// samples read between them). Worst 1.03e-15 rad on Linux x64, Windows x64 and macOS arm64 (Nadir, RK7(8), ECLIPJ2000,
    /// Scenario; CI run 48950695632, 2026-12-12).</summary>
    internal const double ManagedAgainstCk = 2.1e-15;

    /// <summary>The managed angular velocity against <c>xf2rav(sxform(SC, J2000))</c> on the CK at its nodes and over a
    /// discrete attitude, off the leads, rad/s: the rate written with the node. Worst 2.27e-18 rad/s on the three platforms (InstrumentTriad,
    /// VV, FK4; CI run 48950695632, 2026-12-12; 9.86e-13 rad/s before #955, the rate of the interpolation read between the
    /// nodes).</summary>
    internal const double RateAgainstCk = 4.6e-18;

    /// <summary>The CK at the entries of a continuous law (its samples) against the closed form of the law on the solution
    /// of the propagation, about the Earth. Worst 1.26e-15 rad (InstrumentTriad, VV, ECLIPJ2000).</summary>
    internal const double LawAtEntries = 2.6e-15;

    /// <summary>The CK between the samples of a continuous law against its closed form: the residual of the SLERP between
    /// samples 10 s apart, a property of the step (choice 1). Worst 5.73e-5 rad (InstrumentTriad, RK7(8), B1950) on the
    /// three platforms; since #539, 5.93e-5 rad (ImpulseTriad and NadirImpulseTriad, the TRIAD after an impulse, now a
    /// sampled law; Linux, 2026-11-05), twice which, 1.19e-4 rad, the limit still holds.</summary>
    internal const double LawBetweenEntries = 1.2e-4;

    /// <summary>The CK of a discrete attitude (the identity, an impulse's, a TRIAD held from its change) against its closed
    /// form, off the leads. Worst 4.83e-16 rad (ImpulseTriad, RK7(8), ICRF, Scenario).</summary>
    internal const double DiscreteLaw = 9.7e-16;

    /// <summary>The boresight and the reference vector of an instrument in ICRF against <c>pxform(instrument, J2000)</c> at the
    /// nodes of the CK and over a discrete attitude. Worst 1.21e-15 rad (LvlhAxes, VV, ECLIPJ2000, a TRIAD factory of #677,
    /// Linux x64; 1.04e-15 rad on Windows x64 and macOS arm64; CI run 48950695632, 2026-12-12; 6.13e-10 rad and 1.29e-9 rad from 2025-01-19 before #955).</summary>
    internal const double InstrumentAgainstFrameKernel = 2.5e-15;

    /// <summary>The managed positions against <c>spkezr</c> on the SPK, m: the agreement of the library's Lagrange
    /// interpolation with the SPK's, between the 10 s outputs, both of the same stored states (not an accuracy: the
    /// positions are compared with the solution in <see cref="PositionAgainstSolution"/>). Worst 7.37e-4 m (every frame
    /// alike).</summary>
    internal const double PositionAgainstSpk = 1.5e-3;

    /// <summary>The same in SSB mode, m: since 11.0.0 the SPK is of type 9 there too (#540; the native writer's type 8
    /// assumed equal steps, 2.26e-2 m before). Twice the worst over Linux, Windows and macOS arm64 (CI run 41651463194, 2026-11-03), rounded
    /// up at the second significant digit: 1.80e-3 m on the three (InstrumentTriad and Nadir, RK7(8), GALACTIC; 1.797036e-3 m on
    /// Linux at six digits); twice the printed worst falls on 3.6e-3, the step above for the unprinted digits of Windows and
    /// macOS arm64, whose RK7(8) step sequences in SSB mode differ from Linux's. Unchanged with RK7(8) at
    /// <see cref="SsbRk78Tolerance"/> = 1e-10 (#752): 1.81e-3 m on the three (InstrumentTriad, RK7(8), GALACTIC; CI run
    /// 46982366452, 2026-12-02, the Validation rows included), 1.81e-3 m over the step sequences of the tolerance moved by
    /// 1 to 13 ulps (Linux x64).</summary>
    internal const double PositionAgainstSpkSsb = 3.7e-3;

    /// <summary>The same in SSB mode for the cases with an impulse, m. Since RK7(8) runs at <see cref="SsbRk78Tolerance"/>
    /// = 1e-10 (#752), twice the worst over Linux x64, Windows x64 and macOS arm64, the Validation rows included (CI run
    /// 46982366452, 2026-12-02), 1.80e-3 m on the three (LvlhImpulseAxes, VV, ICRF, of the TRIAD factories of #677), and
    /// over the RK7(8) step sequences of the tolerance moved by 1 to 13 ulps (Linux x64, 2026-12-02), 1.99e-3 m
    /// (LvlhImpulseAxes, RK7(8), ECLIPJ2000), rounded up: an agreement of two interpolations, which the tolerance does not
    /// move (2.56e-3 m on Linux at 1e-9 with the noise of #576, CI run 41651463194, whence 5.2e-3 m).</summary>
    internal const double PositionAgainstSpkSsbAcrossImpulses = 4.0e-3;

    /// <summary>The same for the cases with an impulse, whose stored states are split into arcs at the impulse (#540, choice 18
    /// of #554): near the ends of an arc both interpolations are one-sided, and the SPK's epochs, doubles of 1.2e-7 s
    /// resolution, weigh more there. These rows were excluded before. Twice the worst (CI run 41651463194, 2026-11-03): 7.78e-4 m on Linux
    /// (NadirImpulseTriad, RK7(8), ECLIPJ2000, 2026, a row of the Validation category, Linux only; 1.64e-3 m before the review
    /// of PR 1 of #554 dropped the output within a tenth of the step of the impulse), 5.67e-4 m on Windows and macOS arm64
    /// (ImpulseTriad, RK7(8), ICRF, the row with an impulse of <c>WorstCases</c>, which run in every CI job).</summary>
    internal const double PositionAgainstSpkAcrossImpulses = 1.6e-3;

    /// <summary>The managed angular velocity against the rate of the law (a difference of its closed form over 0.1 s), rad/s:
    /// the central difference of the law over ±0.5 s (#955, C9), one-sided within 0.5 s of an end of its interval, whose
    /// first-order error, the angular acceleration of the law times a quarter of a second, is the worst. Worst 1.04e-6 rad/s
    /// on the three platforms (InstrumentTriad, RK7(8), ICRF, SSB; CI run 48950695632, 2026-12-12; 2.28e-5 rad/s before, the model of the
    /// CK, the mean of the SLERP rates of the intervals at the samples, linear between them).</summary>
    internal const double RateAgainstLaw = 2.1e-6;

    /// <summary>The CK's angular velocity against the rate of the law, rad/s: the rates of the law at its nodes (#955, C9),
    /// interpolated linearly between them by the CK. Worst 1.04e-6 rad/s on the three platforms (InstrumentTriad, RK7(8),
    /// ICRF, SSB; CI run 48950695632, 2026-12-12).</summary>
    internal const double RateCkAgainstLaw = 2.1e-6;

    /// <summary>The managed attitude against the closed form of its law at every epoch read, between the nodes of the CK
    /// included (#955, C9: the law on the solution), rad, SSB mode included. Worst 7.54e-16 rad on macOS arm64, 7.20e-16 rad on
    /// Linux x64 and Windows x64 (InstrumentTriad, RK7(8), B1950; 7.10e-16 rad in SSB mode, LvlhImpulseAxes, RK7(8),
    /// ECLIPJ2000; CI run 48950695632, 2026-12-12).</summary>
    internal const double ManagedAgainstLaw = 1.6e-15;

    /// <summary>The CK at the entries of a continuous law against its closed form in SSB mode: the solution is relative to
    /// the Sun, the reference state relative to the Earth is its difference with the Earth's of <c>spkezr</c>, two vectors
    /// of 1.5e11 m whose rounding (1e-5 m) is 2e-12 rad of the direction of a LEO; the library makes the same difference
    /// with its own roundings. Worst 3.51e-12 rad (Nadir, RK7(8), GALACTIC); 3.51e-12 rad on the three platforms with RK7(8)
    /// at <see cref="SsbRk78Tolerance"/> = 1e-10 (Nadir, VV, GALACTIC; CI run 46982366452, 2026-12-02, #752), whatever the
    /// tolerance.</summary>
    internal const double LawAtEntriesSsb = 7.1e-12;

    /// <summary>The same for a discrete attitude in SSB mode. Worst 3.48e-12 rad (ImpulseTriad, VV, GALACTIC) when it was
    /// set, whence 7.0e-12 rad; since the TRIAD after an impulse is a sampled law (#539) the discrete attitudes are the
    /// identity and the impulse's, whose reference takes no difference of heliocentric states: twice the worst over Linux
    /// x64, Windows x64 and macOS arm64, the Validation rows included (CI run 46982366452, 2026-12-02; 4.02e-16 rad on the
    /// three, LvlhImpulseAxes, VV, ICRF), and over the RK7(8) step sequences of <see cref="SsbRk78Tolerance"/> moved by 1
    /// to 13 ulps (Linux x64, 2026-12-02; 4.83e-16 rad), rounded up: the limit about the Earth, <see cref="DiscreteLaw"/>
    /// (#752).</summary>
    internal const double DiscreteLawSsb = 9.7e-16;

    /// <summary>The managed positions between the outputs against the solution of an RK7(8) propagation rotated to ICRF by
    /// <c>pxform</c> (its dense output, the integrator's accuracy), m: the library's Lagrange interpolation of the stored
    /// states. Worst 1.28e-8 m (InstrumentPointing, RK7(8), GALACTIC). The dense output of Velocity-Verlet, a cubic
    /// Hermite, is 0.15 m off between the outputs and does not resolve it: the Velocity-Verlet cases are compared at the
    /// outputs only.</summary>
    internal const double PositionAgainstSolution = 2.6e-8;

    /// <summary>The same in SSB mode, m: the stored states relative to the Sun, RK7(8) at <see cref="SsbRk78Tolerance"/>,
    /// 1e-10 since #752, where it is smallest: worst 3.29e-4 m on Linux x64 and Windows x64, 2.44e-4 m on macOS arm64
    /// (ImpulseTriad, RK7(8), GALACTIC; ProgradeSunAxes, RK7(8), ECLIPJ2000; the Validation rows included, CI run
    /// 46982366452, 2026-12-02), and 3.97e-4 m over the step sequences of the tolerance moved by 1 to 13 ulps (ProgradeSunAxes, RK7(8),
    /// ECLIPJ2000; Linux x64, 2026-12-02); twice that, rounded up. At 1e-9 the worst was 6.78e-4 m (LvlhImpulseAxes,
    /// RK7(8), ICRF), at 1e-11 9.18e-4 m and at 1e-12 2.29e-3 m (ECLIPJ2000; Linux x64, 2026-12-02), where the step
    /// control follows the noise floor of SSB mode and the rounding of the heliocentric position accumulates over ten
    /// and a hundred times the steps. The rows with an impulse were a MEASURE line until the direct difference near the
    /// Earth (#576).</summary>
    internal const double PositionAgainstSolutionSsb = 8.0e-4;

    /// <summary>The state of the spacecraft relative to the Earth in its own frame (<c>GetEphemeris</c>) against <c>spkezr</c>
    /// in the spacecraft frame on the written kernels, m and m/s, at the nodes of the CK and over a discrete attitude, where
    /// the CK holds the managed attitude (#955, C9): the agreement of the SPK with the states it writes
    /// (<see cref="PositionAgainstSpk"/>), the floor of the CK no longer entering. Worst (CI run 48950695632,
    /// 2026-12-12, the same on Linux x64, Windows x64 and macOS arm64, the TRIAD factories of #677 included) 5.25e-4 m and 6.11e-7 m/s (ImpulseTriad, VV, FK4, and other
    /// rows alike); 4.57e-4 m and 5.27e-7 m/s from 2025-01-19 (NadirImpulseTriad, RK7(8), ECLIPJ2000, 2026); in SSB mode
    /// 5.86e-5 m (LvlhAxes, VV, ECLIPJ2000) and 1.16e-7 m/s (Nadir, VV, GALACTIC) without an impulse, 1.77e-3 m and
    /// 6.19e-7 m/s with one (LvlhImpulseAxes, RK7(8), ECLIPJ2000). Before #955 every read epoch, the floor of the CK's rotation times the
    /// distance with the SPK's interpolation: 3.93e-3 m and 1.00e-5 m/s, 8.84e-3 m and 2.12e-5 m/s from 2025-01-19, 2.35e-3
    /// m and 5.85e-6 m/s in SSB mode, 3.13e-3 m and 4.03e-6 m/s across an impulse in SSB mode.</summary>
    internal const double FramePosition = 1.1e-3;

    internal const double FrameVelocity = 1.3e-6;
    internal const double FramePositionAfter2025 = 9.2e-4;
    internal const double FrameVelocityAfter2025 = 1.1e-6;
    internal const double FramePositionSsb = 1.2e-4;
    internal const double FrameVelocitySsb = 2.4e-7;
    internal const double FramePositionSsbAcrossImpulses = 3.6e-3;
    internal const double FrameVelocitySsbAcrossImpulses = 1.3e-6;

    /// <summary>The same relative to the Sun, 1.5e11 m away, at the nodes of the CK: the SPK's agreement, the floor of the
    /// CK's rotation times the distance no longer entering (#955, C9; 88.2 m and 0.249 m/s before, 185 m and 0.527 m/s from
    /// 2025-01-19). Worst 1.77e-3 m (LvlhImpulseAxes, RK7(8), ECLIPJ2000, SSB) and 7.56e-7 m/s on macOS arm64
    /// (Prograde, RK7(8), B1950; 6.96e-7 m/s on Linux x64 and Windows x64, Prograde, VV, B1950); 3.86e-4 m and 6.22e-7 m/s
    /// from 2025-01-19 (CI run 48950695632, 2026-12-12).</summary>
    internal const double FramePositionSun = 3.6e-3;

    internal const double FrameVelocitySun = 1.6e-6;
    internal const double FramePositionSunAfter2025 = 7.8e-4;
    internal const double FrameVelocitySunAfter2025 = 1.3e-6;

    /// <summary>The managed occultation from GALACTIC against its ICRF twin, s: measured 0 on the three platforms, below the
    /// resolution of a <see cref="Time"/>, one tick of 100 ns, which is the limit.</summary>
    internal const double OccultationAgainstTwin = 1.0e-7;

    /// <summary>The managed occultation from GALACTIC against <c>gfoclt</c> on the written SPK, s. Worst 4.0e-7 s before
    /// #955, when both read the outputs; since #955 the managed search reads the Velocity-Verlet solution, the cubic
    /// Hermite of its steps of 10 s, and <c>gfoclt</c> the Lagrange of the SPK at that grid, 0.154 m apart in
    /// position: 1.92e-5 s on Linux x64, Windows x64 and macOS arm64 alike (CI run 48881200296, 2026-12-11); twice the worst, rounded
    /// up.</summary>
    internal const double OccultationAgainstGfoclt = 3.9e-5;


    /// <summary>The tolerance of RK7(8) in SSB mode, 1e-10 since #752, where 1e-12 was proposed. Before the direct
    /// difference near the Earth (#576, #544) 1e-12 did not finish in minutes (2 093 091 steps for an hour of LEO; item 7
    /// of §8 of the design) and these tests ran at 1e-9. Since, it finishes, but below 1e-10 the step control of SSB mode
    /// follows a noise floor (#389): the steps grow tenfold per decade of tolerance, an hour of the LEO of
    /// <c>SsbModeThirdBodyTests</c> taking 18, 49, 523 and 5 210 steps at 1e-9, 1e-10, 1e-11 and 1e-12 in ICRF, and 25,
    /// 405, 4 949 and 49 191 in ECLIPJ2000 (19, 398, 4 039 and 40 827 in GALACTIC), whose coordinate of geocentric size
    /// tightens the tolerance of its component (Linux x64, 2026-12-02); and each step rounds the heliocentric position, an
    /// ulp of 3.05e-5 m, which the solution carries between its outputs. So the managed positions between the outputs
    /// against the RK7(8) solution (<see cref="PositionAgainstSolutionSsb"/>), measured on the SSB rows of these tests
    /// (Linux x64, 2026-12-02), are smallest at 1e-10: worst 6.8e-4 m at 1e-9, 3.3e-4 m at 1e-10, 9.2e-4 m at 1e-11 and
    /// 2.3e-3 m at 1e-12 (ECLIPJ2000 and GALACTIC, six rows above the former limit; 2.5e-4 to 2.8e-4 m in ICRF). The other
    /// figures that depend on the tolerance gain little at 1e-10 once the step sequences one ulp apart are counted: the
    /// velocity 1 µs before an impulse against the solution, 5.4e-7 m/s at 1e-9, up to 3.7e-7 m/s at 1e-10 (4.4e-8 m/s on
    /// the three platforms); the burns of the two <c>Propagate</c> commands, up to 2.2e-5 s at 1e-9 and 1.5e-5 s at 1e-10
    /// (5e-7 s on the three). The cost is that of 1e-9: the SSB rows of the six classes took 2.5 min on Linux x64 at each
    /// tolerance from 1e-9 to 1e-12. Since #389 the forces read the Earth at the exact time of the stage, not at its
    /// tick, the floor of the tick gone (the LEO of <c>SsbModeThirdBodyTests</c>: 16, 20, 27 and 136 steps from 1e-9 to
    /// 1e-12 in ICRF; since #904 the floor of a heliocentric component near zero is gone too, an SSB trajectory resolved to a few
    /// millimetres per hour); the tolerance stays at 1e-10 and the
    /// limits below, set there, hold (D10 of #850).</summary>
    internal const double SsbRk78Tolerance = 1e-10;

    private const double Length = 3600.0;
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(10.0);
    private static readonly Time Min = new(DateTime.MinValue, TimeScale.TDB);

    private static readonly Vector3[] InstrumentOrientations = [new(0.3, 0.5, 0.2), new(0.0, System.Math.PI / 2.0, 0.0), new(-0.7, 1.1, 2.3)];

    internal static readonly string[] Frames = ["ICRF", "ECLIPJ2000", "B1950", "FK4", "ECLIPB1950", "GALACTIC"];

    private static readonly string[] Laws = ["None", "Nadir", "Prograde", "ImpulseAlone", "ImpulseTriad", "NadirImpulseTriad", "InstrumentTriad", "InstrumentPointing"];

    private readonly ITestOutputHelper _output;

    public AttitudeRecordTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    internal static Frame FrameOf(string name) => name == "ICRF" ? Frame.ICRF : new Frame(name);

    // Every case of the grid, in a fixed order: its index gives the NAIF identifier of its spacecraft
    private static readonly string[] AllCases = BuildCases();

    private static string[] BuildCases()
    {
        var cases = new List<string>();
        foreach (var law in Laws)
        foreach (var integrator in new[] { "VV", "RK78" })
        foreach (var frame in Frames)
            cases.Add($"{law}|{integrator}|{frame}|Propagate|2024");

        foreach (var law in new[] { "Nadir", "ImpulseTriad" })
        foreach (var integrator in new[] { "VV", "RK78" })
        foreach (var frame in new[] { "ICRF", "ECLIPJ2000", "GALACTIC" })
            cases.Add($"{law}|{integrator}|{frame}|Scenario|2024");

        foreach (var frame in new[] { "ICRF", "ECLIPJ2000", "GALACTIC" })
            cases.Add($"Nadir|VV|{frame}|SSB|2024");

        // An epoch after 2025-01-19 03:13 TDB, where the spacing of the encoded SCLK doubles
        foreach (var (law, integrator) in new[] { ("Nadir", "VV"), ("Prograde", "RK78"), ("NadirImpulseTriad", "RK78") })
            cases.Add($"{law}|{integrator}|ECLIPJ2000|Propagate|2026");

        // Added after the review of the implementation (appended, so that the cases above keep their identifiers): the other
        // laws through Scenario.Simulate, the discrete and instrument laws in SSB mode, and RK7(8) in SSB mode
        foreach (var law in Laws.Where(x => x != "Nadir" && x != "ImpulseTriad"))
        foreach (var integrator in new[] { "VV", "RK78" })
        foreach (var frame in new[] { "ICRF", "ECLIPJ2000", "GALACTIC" })
            cases.Add($"{law}|{integrator}|{frame}|Scenario|2024");

        foreach (var law in new[] { "ImpulseTriad", "InstrumentTriad" })
        foreach (var frame in new[] { "ICRF", "ECLIPJ2000", "GALACTIC" })
            cases.Add($"{law}|VV|{frame}|SSB|2024");

        foreach (var law in new[] { "Nadir", "ImpulseTriad", "InstrumentTriad" })
        foreach (var frame in new[] { "ICRF", "GALACTIC" })
            cases.Add($"{law}|RK78|{frame}|SSB|2024");
        return cases.ToArray();
    }

    // The cases at the worst of each limit (Linux x64, 2026-11-02, after the review of the implementation), which run in
    // every CI job: on Windows and macOS arm64 their worsts are Linux's (CI run 41522747911, 2026-11-02)
    private static readonly string[] WorstCases =
    [
        "Prograde|RK78|B1950|Propagate|2024", // managed - CK, instruments, the states in the spacecraft frame
        "InstrumentTriad|RK78|B1950|Propagate|2024", // rate against the CK and the law, law between entries
        "InstrumentPointing|RK78|B1950|Propagate|2024", // positions against the SPK
        "InstrumentPointing|RK78|GALACTIC|Propagate|2024", // positions against the solution
        "InstrumentTriad|VV|ECLIPJ2000|Propagate|2024", // law at entries
        "ImpulseTriad|RK78|ICRF|Propagate|2024", // discrete law
        "Nadir|VV|GALACTIC|Scenario|2024", // the twin of the scenario's Velocity-Verlet path
        "Nadir|RK78|GALACTIC|SSB|2024", // law at entries in SSB mode
        "ImpulseTriad|VV|GALACTIC|SSB|2024", // discrete law in SSB mode
        "InstrumentTriad|VV|ECLIPJ2000|SSB|2024", // positions against the SPK and in the spacecraft frame in SSB mode
        "InstrumentTriad|RK78|GALACTIC|SSB|2024", // positions against the solution in SSB mode
        "InstrumentTriad|RK78|ICRF|SSB|2024", // velocities in the spacecraft frame in SSB mode
        "Prograde|RK78|ECLIPJ2000|Propagate|2026", // managed - CK, rate, instruments and the spacecraft frame from 2025-01-19
        // The worsts of the exact attitude (#955, C9; Linux x64, 2026-12-12): managed - CK at the nodes, the rate against
        // the CK, the instruments, the spacecraft frame from the Earth and from the Sun, from 2025-01-19 and in SSB mode
        "Nadir|RK78|ECLIPJ2000|Scenario|2024",
        "InstrumentTriad|VV|FK4|Propagate|2024",
        "InstrumentTriad|VV|GALACTIC|Scenario|2024",
        "ImpulseTriad|VV|FK4|Propagate|2024",
        "Prograde|VV|B1950|Propagate|2024",
        "NadirImpulseTriad|RK78|ECLIPJ2000|Propagate|2026",
        "Nadir|VV|GALACTIC|SSB|2024",
        "ImpulseTriad|RK78|GALACTIC|SSB|2024"
    ];

    /// <summary>The parts of the cases: xUnit runs the tests of a class one after the other, so the cases are split over
    /// this class (part 0) and <see cref="AttitudeRecordGridPart1Tests"/> to <see cref="AttitudeRecordGridPart3Tests"/>,
    /// which run in parallel.</summary>
    /// <remarks>On Linux the 162 cases took 727 s of the 739 s this class ran serially, from 21 s to 841 s of the run, the
    /// critical path (CI run 43256478324, 2026-11-12); the 13 of <see cref="WorstCases"/> (<c>WorstCase_MatchesSpice</c>
    /// of the four classes) 173 s on Windows and 82 s on macOS arm64. The part of a case is its index in
    /// <see cref="AllCases"/> modulo 4, which needs no table: 153, 196, 202 and 176 s of the Linux durations of that run;
    /// <see cref="Parts_HoldEveryCaseOnce"/> checks that the parts and their classes hold every case once. Each case keeps its test name, its NAIF identifier (its index), its
    /// kernel folder, its assertions and its limits, and its category (none for the worst cases, Validation for the rest).</remarks>
    internal const int Parts = 4;

    /// <summary>The part of a case: its index in <see cref="AllCases"/> modulo <see cref="Parts"/>; a key missing from
    /// <see cref="AllCases"/> goes to part 0, where <see cref="Check"/> fails on it, as before the split.</summary>
    private static int PartOf(string key) => System.Math.Max(Array.IndexOf(AllCases, key), 0) % Parts;

    public static IEnumerable<object[]> Grid(int part) => AllCases.Where(x => !WorstCases.Contains(x) && PartOf(x) == part).Select(x => new object[] { x });

    public static IEnumerable<object[]> Worst(int part) => WorstCases.Where(x => PartOf(x) == part).Select(x => new object[] { x });

    /// <summary>The parts hold every case once: <see cref="Worst"/> over the parts is <see cref="WorstCases"/>,
    /// <see cref="Grid"/> the rest of <see cref="AllCases"/>, and each part from 1 has its class, whose two theories read
    /// that part.</summary>
    [Fact]
    public void Parts_HoldEveryCaseOnce()
    {
        var parts = Enumerable.Range(0, Parts).ToArray();
        Assert.Equal(WorstCases, parts.SelectMany(Worst).Select(x => (string)x[0]).OrderBy(x => Array.IndexOf(WorstCases, x)));
        Assert.Equal(AllCases.Where(x => !WorstCases.Contains(x)),
            parts.SelectMany(Grid).Select(x => (string)x[0]).OrderBy(x => Array.IndexOf(AllCases, x)));
        Assert.All(WorstCases, x => Assert.Contains(x, AllCases));
        Assert.Equal(AllCases.Length, AllCases.Distinct().Count());
        foreach (var part in parts)
        {
            var type = part == 0 ? typeof(AttitudeRecordTests) : typeof(AttitudeRecordTests).Assembly.GetType($"{typeof(AttitudeRecordTests).Namespace}.AttitudeRecordGridPart{part}Tests");
            Assert.NotNull(type);
            foreach (var (method, member) in new[] { (nameof(WorstCase_MatchesSpice), nameof(Worst)), (nameof(Case_MatchesSpice), nameof(Grid)) })
            {
                var data = Assert.Single(type.GetMethod(method)!.GetCustomAttributes(typeof(MemberDataAttribute), false).Cast<MemberDataAttribute>());
                Assert.Equal(member, data.MemberName);
                Assert.Equal(new object[] { part }, data.Parameters);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Worst), 0)]
    public void WorstCase_MatchesSpice(string key) => Check(key, _output);

    [Theory]
    [Trait("Category", "Validation")]
    [MemberData(nameof(Grid), 0)]
    public void Case_MatchesSpice(string key) => Check(key, _output);

    // The TRIAD factories on a spacecraft whose body axes are not the default ones (#677): LVLH and prograde with Sun
    // tracking, leading or chained after the apogee-raising impulse, and a leading LVLH that the impulse interrupts and the
    // timeline resumes after it, over both integrators, an ICRF and an ECLIPJ2000 start, Spacecraft.Propagate, SSB mode and
    // Scenario.Simulate; their own cases and NAIF identifiers, outside the grid
    private static readonly string[] FactoryAxesCases = BuildFactoryAxesCases();

    private static string[] BuildFactoryAxesCases()
    {
        var cases = new List<string>();
        foreach (var law in new[] { "LvlhAxes", "ProgradeSunAxes", "ImpulseLvlhAxes", "ImpulseProgradeSunAxes", "LvlhImpulseAxes" })
        foreach (var integrator in new[] { "VV", "RK78" })
        foreach (var frame in new[] { "ICRF", "ECLIPJ2000" })
        foreach (var path in new[] { "Propagate", "SSB", "Scenario" })
            cases.Add($"{law}|{integrator}|{frame}|{path}|2024");
        return cases.ToArray();
    }

    // A representative set, run by default: each factory, leading and chained, over both integrators, in ICRF through
    // Spacecraft.Propagate, with one SSB, one Scenario and one ECLIPJ2000 start, and the LVLH resumed after the impulse
    private static readonly string[] FactoryAxesRepresentative =
    [
        "LvlhAxes|VV|ICRF|Propagate|2024", "LvlhAxes|RK78|ICRF|Propagate|2024", "ProgradeSunAxes|VV|ICRF|Propagate|2024",
        "ProgradeSunAxes|RK78|ICRF|Propagate|2024", "ImpulseLvlhAxes|VV|ICRF|Propagate|2024", "ImpulseLvlhAxes|RK78|ICRF|Propagate|2024",
        "ImpulseProgradeSunAxes|VV|ICRF|Propagate|2024", "ImpulseProgradeSunAxes|RK78|ICRF|Propagate|2024", "LvlhAxes|VV|ICRF|SSB|2024",
        "ImpulseProgradeSunAxes|RK78|ICRF|Scenario|2024", "ProgradeSunAxes|VV|ECLIPJ2000|Propagate|2024", "LvlhImpulseAxes|RK78|ICRF|Propagate|2024",
        // The worsts of the exact attitude among the factories (#955, C9): the spacecraft frame in SSB mode, the instruments
        "LvlhImpulseAxes|RK78|ECLIPJ2000|SSB|2024", "LvlhAxes|VV|ECLIPJ2000|SSB|2024", "LvlhAxes|VV|ECLIPJ2000|Propagate|2024"
    ];

    // The part of a factory-axes case, as the grid's (Parts): its index in FactoryAxesCases modulo Parts, so that its cases
    // run in parallel over this class and AttitudeRecordGridPart1Tests to Part3Tests
    private static int FactoryAxesPartOf(string key) => System.Math.Max(Array.IndexOf(FactoryAxesCases, key), 0) % Parts;

    public static IEnumerable<object[]> FactoryAxes(int part) =>
        FactoryAxesRepresentative.Where(x => FactoryAxesPartOf(x) == part).Select(x => new object[] { x });

    public static IEnumerable<object[]> FactoryAxesGrid(int part) =>
        FactoryAxesCases.Where(x => !FactoryAxesRepresentative.Contains(x) && FactoryAxesPartOf(x) == part).Select(x => new object[] { x });

    /// <summary>
    /// The TRIAD factories point the spacecraft's own axes (#677): with the front +Z, the right +X and the up −Y, the managed
    /// record and <c>pxform</c> on the CK the library writes against the closed form of the law on the spacecraft's axes
    /// (LVLH: down to nadir, front toward the velocity; prograde with Sun tracking: front to the velocity, up toward the
    /// Sun), the impulse's attitude its front along the delta-V, a leading LVLH resumed after the impulse; the limits of the
    /// grid. On the static axes the record was 90° off.
    /// </summary>
    [Theory]
    [MemberData(nameof(FactoryAxes), 0)]
    public void TriadFactories_CustomAxes_RecordAndCkMatchClosedForm(string key) => CheckFactoryAxes(key, _output);

    [Theory]
    [Trait("Category", "Validation")]
    [MemberData(nameof(FactoryAxesGrid), 0)]
    public void TriadFactories_CustomAxes_Grid_RecordAndCkMatchClosedForm(string key) => CheckFactoryAxes(key, _output);

    /// <summary>The representative set is in the product, and the two theories of the parts and their classes hold every
    /// case of it once.</summary>
    [Fact]
    public void FactoryAxes_HoldEveryCaseOnce()
    {
        Assert.All(FactoryAxesRepresentative, x => Assert.Contains(x, FactoryAxesCases));
        Assert.Equal(FactoryAxesCases.Length, FactoryAxesCases.Distinct().Count());
        var parts = Enumerable.Range(0, Parts).ToArray();
        Assert.Equal(FactoryAxesCases.OrderBy(x => x),
            parts.SelectMany(FactoryAxes).Concat(parts.SelectMany(FactoryAxesGrid)).Select(x => (string)x[0]).OrderBy(x => x));
        foreach (var part in parts)
        {
            var type = part == 0 ? typeof(AttitudeRecordTests) : typeof(AttitudeRecordTests).Assembly.GetType($"{typeof(AttitudeRecordTests).Namespace}.AttitudeRecordGridPart{part}Tests");
            Assert.NotNull(type);
            foreach (var (method, member) in new[]
                     {
                         (nameof(TriadFactories_CustomAxes_RecordAndCkMatchClosedForm), nameof(FactoryAxes)),
                         (nameof(TriadFactories_CustomAxes_Grid_RecordAndCkMatchClosedForm), nameof(FactoryAxesGrid))
                     })
            {
                var data = Assert.Single(type.GetMethod(method)!.GetCustomAttributes(typeof(MemberDataAttribute), false).Cast<MemberDataAttribute>());
                Assert.Equal(member, data.MemberName);
                Assert.Equal(new object[] { part }, data.Parameters);
            }
        }
    }

    internal static void CheckFactoryAxes(string key, ITestOutputHelper output)
    {
        var parts = key.Split('|');
        string law = parts[0], integrator = parts[1], frame = parts[2], path = parts[3];
        int year = int.Parse(parts[4]);
        int index = Array.IndexOf(FactoryAxesCases, key);
        Assert.True(index >= 0, key);
        using var run = PropagatedCase.Run(-(8700 + index), law, integrator, FrameOf(frame), path, year);
        Assert.Equal(PropagatedCase.CustomFront, run.Spacecraft.BodyFront);
        Assert.Equal(PropagatedCase.CustomUp, run.Spacecraft.BodyUp);
        CheckRun(run, "#677 factory axes", $"{law} {integrator} {frame} {path} {year}", path, year, output);
    }

    internal static void Check(string key, ITestOutputHelper output)
    {
        var parts = key.Split('|');
        string law = parts[0], integrator = parts[1], frame = parts[2], path = parts[3];
        int year = int.Parse(parts[4]);
        int index = Array.IndexOf(AllCases, key);
        Assert.True(index >= 0, key);
        using var run = PropagatedCase.Run(-(8100 + index), law, integrator, FrameOf(frame), path, year);
        CheckRun(run, "#537 attitude", $"{law} {integrator} {frame} {path} {year}", path, year, output);
    }

    /// <summary>The measures of a propagated case against SPICE and the closed form of its law, and their limits.</summary>
    internal static void CheckRun(PropagatedCase run, string tag, string label, string path, int year, ITestOutputHelper output)
    {
        var m = Measure(run);
        output.WriteLine($"MEASURE {tag} {label}: managed - CK {m.ManagedAgainstCk:E2} rad (lead {m.ManagedAgainstCkLead:E2}), managed - law {m.ManagedAgainstLaw:E2} rad, rate managed - CK {m.RateAgainstCk:E2} rad/s, " +
                          $"rate - law managed {m.RateAgainstLaw:E2} CK {m.RateCkAgainstLaw:E2} rad/s, discrete rate {m.DiscreteRate:E2} rad/s, " +
                          $"law at entries {m.LawAtEntries:E2}, between {m.LawBetweenEntries:E2}, discrete {m.DiscreteLaw:E2} rad, instruments {m.Instruments:E2} rad, " +
                          $"positions - SPK {m.PositionsAgainstSpk:E2} m, - solution {m.PositionsAgainstSolution:E2} m, at the outputs {m.StatesAtOutputs:E2} m {m.VelocitiesAtOutputs:E2} m/s, " +
                          $"in the spacecraft frame - spkezr from the Earth {m.FramePositions[0]:E2} m {m.FrameVelocities[0]:E2} m/s (rotation term {m.FrameRotationTerm[0]:E2} m/s), " +
                          $"from the Sun {m.FramePositions[1]:E2} m {m.FrameVelocities[1]:E2} m/s (rotation term {m.FrameRotationTerm[1]:E2} m/s), " +
                          $"twin {m.TwinStates:E2} m, {m.Reads} reads, {m.Entries} entries, changes - rules {m.Rule:E2} s");

        bool after2025 = year >= 2026;
        bool ssb = path == "SSB";
        Assert.True(m.ManagedAgainstCk <= ManagedAgainstCk, $"managed - CK {m.ManagedAgainstCk:E3} rad");
        Assert.True(m.RateAgainstCk <= RateAgainstCk, $"rate managed - CK {m.RateAgainstCk:E3} rad/s");
        Assert.True(m.RateAgainstLaw <= RateAgainstLaw, $"rate managed - law {m.RateAgainstLaw:E3} rad/s");
        Assert.True(m.RateCkAgainstLaw <= RateCkAgainstLaw, $"rate CK - law {m.RateCkAgainstLaw:E3} rad/s");
        Assert.True(m.ManagedAgainstLaw <= ManagedAgainstLaw, $"managed - law {m.ManagedAgainstLaw:E3} rad");
        Assert.Equal(0.0, m.DiscreteRate);
        Assert.True(m.LawAtEntries <= (ssb ? LawAtEntriesSsb : LawAtEntries), $"law at the entries {m.LawAtEntries:E3} rad");
        Assert.True(m.LawBetweenEntries <= LawBetweenEntries, $"law between the entries {m.LawBetweenEntries:E3} rad");
        Assert.True(m.DiscreteLaw <= (ssb ? DiscreteLawSsb : DiscreteLaw), $"discrete law {m.DiscreteLaw:E3} rad");
        Assert.True(m.Instruments <= InstrumentAgainstFrameKernel, $"instruments {m.Instruments:E3} rad");
        bool impulse = run.Law.Contains("Impulse");
        Assert.True(m.PositionsAgainstSpk <= (ssb ? impulse ? PositionAgainstSpkSsbAcrossImpulses : PositionAgainstSpkSsb : impulse ? PositionAgainstSpkAcrossImpulses : PositionAgainstSpk),
            $"positions - SPK {m.PositionsAgainstSpk:E3} m");
        // In SSB mode across an impulse, asserted again since the direct difference near the Earth (#576), whose noise made the
        // step sequence differ per platform
        Assert.True(m.PositionsAgainstSolution <= (ssb ? PositionAgainstSolutionSsb : PositionAgainstSolution), $"positions - solution {m.PositionsAgainstSolution:E3} m");
        // At the outputs the stored states are the solution's rotated by pxform(F, J2000), the rotation of the same doubles
        // as the reference's: measured 0 in every case
        Assert.Equal(0.0, m.StatesAtOutputs);
        Assert.Equal(0.0, m.VelocitiesAtOutputs);
        Assert.True(m.FramePositions[0] <= (ssb ? impulse ? FramePositionSsbAcrossImpulses : FramePositionSsb : after2025 ? FramePositionAfter2025 : FramePosition), $"positions from the Earth in the spacecraft frame {m.FramePositions[0]:E3} m");
        Assert.True(m.FrameVelocities[0] <= (ssb ? impulse ? FrameVelocitySsbAcrossImpulses : FrameVelocitySsb : after2025 ? FrameVelocityAfter2025 : FrameVelocity), $"velocities from the Earth in the spacecraft frame {m.FrameVelocities[0]:E3} m/s");
        Assert.True(m.FramePositions[1] <= (after2025 ? FramePositionSunAfter2025 : FramePositionSun), $"positions from the Sun in the spacecraft frame {m.FramePositions[1]:E3} m");
        Assert.True(m.FrameVelocities[1] <= (after2025 ? FrameVelocitySunAfter2025 : FrameVelocitySun), $"velocities from the Sun in the spacecraft frame {m.FrameVelocities[1]:E3} m/s");
        // The Velocity-Verlet path of the scenario keeps no solution: its reference is the solution of a twin propagated by
        // Spacecraft.Propagate with the scenario's bodies, whose stored states are those of the scenario to the bit
        Assert.Equal(0.0, m.TwinStates);
        Assert.True(m.RecordUnchanged, "a read changed the attitude record (#523)");
        // The law was compared where it applies: every case but the impulse alone samples or holds one
        Assert.True(m.LawChecks > 0);
        // The changes of the attitude timeline at the epochs of its rules (#539, #547), against unitim_c on Linux
        Assert.True(m.RuleCount, "the discrete changes are not those of the rules");
        if (TimelineRules.Checked)
        {
            Assert.True(m.Rule <= TimelineRules.RuleBound, $"changes - rules {m.Rule:E3} s");
        }
    }

    /// <summary>What a case measures.</summary>
    internal sealed record Measures
    {
        public double ManagedAgainstCk { get; set; }
        public double ManagedAgainstCkLead { get; set; }
        public double ManagedAgainstLaw { get; set; }
        public double RateAgainstCk { get; set; }
        public double RateAgainstLaw { get; set; }
        public double RateCkAgainstLaw { get; set; }
        public double DiscreteRate { get; set; }
        public double LawAtEntries { get; set; }
        public double LawBetweenEntries { get; set; }
        public double DiscreteLaw { get; set; }
        public double Instruments { get; set; }
        public double PositionsAgainstSpk { get; set; }
        public double PositionsAgainstSolution { get; set; }
        public double StatesAtOutputs { get; set; }
        public double VelocitiesAtOutputs { get; set; }
        // From the Earth [0] and from the Sun [1]
        public double[] FramePositions { get; } = new double[2];
        public double[] FrameVelocities { get; } = new double[2];
        public double[] FrameRotationTerm { get; } = new double[2];
        public double TwinStates { get; set; }
        public bool RecordUnchanged { get; set; }
        public int Reads { get; set; }
        public int Entries { get; set; }
        public int LawChecks { get; set; }
        // The library's discrete changes after the start against the rules (#539, #547), s; whether they are as many
        public double Rule { get; set; }
        public bool RuleCount { get; set; } = true;
    }

    internal static Measures Measure(PropagatedCase run)
    {
        var sc = run.Spacecraft;
        var record = sc.Frame.AttitudeNodes(run.KernelWindow, run.KernelStep).ToArray();
        var entries = new HashSet<Time>(record.Select(x => x.Epoch));
        var outputs = new HashSet<Time>(sc.KernelArcs(run.KernelWindow, run.KernelStep).SelectMany(arc => arc).Select(x => x.Epoch));
        var changes = run.DiscreteChanges();
        var epochs = run.ReadEpochs(record);
        var m = new Measures { Entries = record.Length, Reads = epochs.Count, TwinStates = run.TwinStates };
        var instrumentFrames = sc.Instruments.Select(x => new Frame(sc.Name.ToUpper() + "_" + x.Name.ToUpper())).ToArray();
        // The positions do not depend on the attitude; across an impulse too, the stored states being split into arcs at
        // each impulse (#540)
        bool positions = run.Law != "Custom";

        // The discrete changes of the record against the rules of the timeline: the opening of the impulse's thrust window
        // and the activation of the TRIAD chained after it
        var rules = run.RuleChanges();
        if (rules.Length > 0)
        {
            var after = changes.Where(c => c > run.Start).ToArray();
            m.RuleCount = after.Length == rules.Length;
            for (int i = 0; i < System.Math.Min(after.Length, rules.Length); i++)
            {
                m.Rule = System.Math.Max(m.Rule, System.Math.Abs((after[i] - rules[i]).TotalSeconds));
            }
        }

        var arcs = sc.KernelArcs(run.KernelWindow, run.KernelStep);
        foreach (var t in epochs)
        {
            bool lead = changes.Any(c => (t - c).TotalSeconds >= -1.5e-6 && (t - c).TotalSeconds <= 0.3e-6);
            var managed = sc.Frame.GetStateOrientationToIcrf(t);
            var ck = run.Kernel.Frame.GetStateOrientationToIcrf(t);
            var (law, continuous) = run.LawAt(t);
            // The managed attitude is the law at every epoch (#955, C9); the CK interpolates the law between its nodes, the
            // entries, and holds a discrete attitude: managed and CK are compared at the entries and over a discrete
            // attitude, the CK between its nodes against the law (LawBetweenEntries)
            bool ckIsTheLaw = entries.Contains(t) || (law != null && !continuous);
            if (lead)
            {
                m.ManagedAgainstCkLead = System.Math.Max(m.ManagedAgainstCkLead, RotationAngle(managed.Rotation, ck.Rotation));
                continue;
            }

            if (ckIsTheLaw)
            {
                m.ManagedAgainstCk = System.Math.Max(m.ManagedAgainstCk, RotationAngle(managed.Rotation, ck.Rotation));
                // The agreement of the managed rate with the CK's (xf2rav of sxform on the CK the library wrote with that rate)
                m.RateAgainstCk = System.Math.Max(m.RateAgainstCk, (managed.AngularVelocity - ck.AngularVelocity).Magnitude());

                for (int i = 0; i < instrumentFrames.Length; i++)
                {
                    var instrument = sc.Instruments.ElementAt(i);
                    var q = SpiceApi.Instance.TransformFrame(t, instrumentFrames[i], Frame.ICRF).Rotation;
                    m.Instruments = System.Math.Max(m.Instruments, Angle(instrument.GetBoresightInIcrfFrame(t), instrument.Boresight.Rotate(q)));
                    m.Instruments = System.Math.Max(m.Instruments, Angle(instrument.GetRefVectorInIcrfFrame(t), instrument.RefVector.Rotate(q)));
                }
            }

            if (positions)
            {
                var managedState = sc.GetGeometricStateRelativeTo(t, run.Earth);
                var spk = run.Kernel.GetGeometricStateRelativeTo(t, run.Earth);
                var (position, velocity) = run.StateAt(t);
                // The SPK against the read of its arcs: the agreement of the two interpolations of the states the SPK writes
                // (the spacecraft reads its solution since #955)
                m.PositionsAgainstSpk = System.Math.Max(m.PositionsAgainstSpk, (ArcLagrangeRead.At(arcs, t, run.Earth).Position - spk.Position).Magnitude());
                // The managed reads against the solution of the propagation rotated to ICRF by pxform (#535), between the outputs
                // where its dense output resolves them (RK7(8))
                if (run.Integrator == "RK78")
                {
                    m.PositionsAgainstSolution = System.Math.Max(m.PositionsAgainstSolution, (managedState.Position - position).Magnitude());
                }

                if (outputs.Contains(t))
                {
                    m.StatesAtOutputs = System.Math.Max(m.StatesAtOutputs, (managedState.Position - position).Magnitude());
                    m.VelocitiesAtOutputs = System.Math.Max(m.VelocitiesAtOutputs, (managedState.Velocity - velocity).Magnitude());
                }

                // The states in the spacecraft frame, from the Earth and from the Sun, against spkezr in the spacecraft frame on
                // the written kernels, where the CK is the managed attitude: the velocity takes the rotation of the frame,
                // v' = R v - (R w) x r'. From the Sun, 1.5e11 m away, the floor of the CK's rotation (managed - CK) gives tens of
                // metres: its own limits
                for (int b = 0; b < 2 && ckIsTheLaw; b++)
                {
                    var body = b == 0 ? run.Earth : run.Sun;
                    var inFrame = sc.GetEphemeris(t, body, sc.Frame, Aberration.None);
                    var spice = SpiceApi.Instance.ReadEphemeris(t, body.NaifId, sc.NaifId, run.Kernel.Frame, Aberration.None);
                    var inIcrf = sc.GetEphemeris(t, body, Frame.ICRF, Aberration.None);
                    // The read of the arcs the SPK writes, rotated into the spacecraft frame as the managed read is: the
                    // states the SPK and the CK hold, against spkezr in that frame (#955: the managed read is the solution)
                    var arcInFrame = ArcLagrangeRead.At(arcs, t, body).ToFrame(sc.Frame).ToStateVector();
                    double positionDelta = (arcInFrame.Position - spice.Position).Magnitude();
                    double velocityDelta = (arcInFrame.Velocity - spice.Velocity).Magnitude();
                    double term = (inFrame.Velocity - inIcrf.Velocity.Rotate(managed.Rotation.Conjugate())).Magnitude();
                    m.FramePositions[b] = System.Math.Max(m.FramePositions[b], positionDelta);
                    m.FrameVelocities[b] = System.Math.Max(m.FrameVelocities[b], velocityDelta);
                    m.FrameRotationTerm[b] = System.Math.Max(m.FrameRotationTerm[b], term);
                }
            }

            if (law == null)
            {
                continue;
            }

            m.LawChecks++;
            double fromLaw = RotationAngle(law, v => v.Rotate(ck.Rotation));
            // The managed attitude against the closed form of the law, at every epoch (#955, C9: the record interpolated it
            // between its samples before)
            m.ManagedAgainstLaw = System.Math.Max(m.ManagedAgainstLaw, RotationAngle(law, v => v.Rotate(managed.Rotation)));
            if (!continuous)
            {
                m.DiscreteLaw = System.Math.Max(m.DiscreteLaw, fromLaw);
                // A discrete attitude does not turn: the managed rate and the CK's are zero
                m.DiscreteRate = System.Math.Max(m.DiscreteRate, System.Math.Max(managed.AngularVelocity.Magnitude(), ck.AngularVelocity.Magnitude()));
                continue;
            }

            if (entries.Contains(t))
            {
                m.LawAtEntries = System.Math.Max(m.LawAtEntries, fromLaw);
            }
            else
            {
                m.LawBetweenEntries = System.Math.Max(m.LawBetweenEntries, fromLaw);
            }

            // The rate of the law (a difference of its closed form over 0.1 s), in the convention of the frames, against the
            // managed rate (the central difference of the law over ±0.5 s, #955 C9) and the CK's (those rates at its nodes,
            // interpolated linearly between them)
            var lawRate = run.LawRateAt(t);
            m.RateAgainstLaw = System.Math.Max(m.RateAgainstLaw, (managed.AngularVelocity - lawRate).Magnitude());
            m.RateCkAgainstLaw = System.Math.Max(m.RateCkAgainstLaw, (ck.AngularVelocity - lawRate).Magnitude());
        }

        m.RecordUnchanged = record.SequenceEqual(sc.Frame.AttitudeNodes(run.KernelWindow, run.KernelStep));
        return m;
    }


    #region The additions of the review and the reads of #523

    /// <summary>
    /// Reads before the propagation (an instrument's field of view before the start, which throws without an attitude since
    /// #682, an orientation 100 s in), during it (on
    /// another thread) and after it (every output and 3.3 s after it, a managed field-of-view search, and the reads 10 s
    /// before the start and 3.3 s past the end, which throw since #527) leave the
    /// attitude record and the CK of a twin without reads (#523): on the base, the CK could not be written (ICRF,
    /// SPICE(TIMESOUTOFORDER)) or aborted the process (ECLIPJ2000).
    /// </summary>
    [Theory]
    [InlineData("ECLIPJ2000", -8403)]
    public void Reads_BeforeDuringAfter_LeaveTheRecordAndTheCk(string frame, int naifId) => Reads(frame, naifId);

    [Theory]
    [Trait("Category", "Validation")]
    [InlineData("ICRF", -8401)]
    public void Reads_BeforeDuringAfter_LeaveTheRecordAndTheCk_Icrf(string frame, int naifId) => Reads(frame, naifId);

    private void Reads(string frame, int naifId)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var sun = new CelestialBody(Stars.Sun);
        int during = 0;
        var hooks = new PropagatedCase.Hooks
        {
            Before = sc =>
            {
                var start = sc.InitialOrbitalParameters.Epoch;
                // Before the propagation the spacecraft has no attitude to test the field of view with (#682): the read
                // throws, and leaves the record as the others do
                Assert.Throws<InvalidOperationException>(() => sc.Instruments.First().IsInFov(start.AddSeconds(-10.0), earth, Aberration.None));
                sc.GetOrientation(Frame.ICRF, start.AddSeconds(100.0));
                sc.Frame.GetStateOrientationToIcrf(start.AddSeconds(-10.0));
            },
            During = (sc, token) =>
            {
                var start = sc.InitialOrbitalParameters.Epoch;
                while (!token.IsCancellationRequested)
                {
                    // Inside the window: once the run publishes its solution, a read past its end throws (#527),
                    // and the token is cancelled only after that (#1013)
                    sc.Frame.GetStateOrientationToIcrf(start.AddSeconds(during % Length + 0.37));
                    during++;
                }
            },
            After = sc =>
            {
                var start = sc.InitialOrbitalParameters.Epoch;
                var instrument = sc.Instruments.First();
                // Outside the propagated states the reads throw (#527: they extrapolated the states before 11.0.0), and
                // leave the record as the others do
                Assert.Throws<InvalidOperationException>(() => instrument.IsInFov(start.AddSeconds(-10.0), earth, Aberration.None));
                Assert.Throws<InvalidOperationException>(() => instrument.IsInFov(start.AddSeconds(Length + 3.3), earth, Aberration.None));
                for (int k = 0; k <= 360; k++)
                {
                    instrument.IsInFov(start.AddSeconds(k * 10.0), earth, Aberration.None);
                    if (k < 360) instrument.IsInFov(start.AddSeconds(k * 10.0 + 3.3), earth, Aberration.None);
                }

                // The attitude covers the solution (#955, C9: the last sample was held before)
                Assert.Throws<InvalidOperationException>(() => instrument.GetBoresightInIcrfFrame(start.AddSeconds(Length + 100.0)));
                instrument.FindFieldOfViewWindows(new Window(start.AddSeconds(10.0), start.AddSeconds(Length - 10.0)), sun, new FieldOfViewSearchOptions { Step = TimeSpan.FromSeconds(60.0), TargetShape = ShapeType.Point, TargetFrame = Frame.ICRF }).ToArray();
            }
        };
        using var read = PropagatedCase.Run(naifId, "Nadir", "VV", FrameOf(frame), "Propagate", 2024, hooks);
        using var twin = PropagatedCase.Run(naifId - 1, "Nadir", "VV", FrameOf(frame), "Propagate", 2024);
        _output.WriteLine($"{frame}: {during} reads during the propagation");

        var a = read.Spacecraft.Frame.AttitudeNodes(read.KernelWindow, read.KernelStep).ToArray();
        var b = twin.Spacecraft.Frame.AttitudeNodes(twin.KernelWindow, twin.KernelStep).ToArray();
        Assert.Equal(b.Length, a.Length);
        for (int i = 0; i < a.Length; i++)
        {
            LabelAssert.Equal(b[i].Epoch, a[i].Epoch);
            Assert.Equal(b[i].Rotation, a[i].Rotation);
            Assert.Equal(b[i].Rate, a[i].Rate);
        }

        // The two CKs, read by pxform every 0.1 s: the same attitude, to the bit
        double worst = 0.0;
        for (int k = 0; k <= 36000; k++)
        {
            var t = read.Start.AddSeconds(k * 0.1);
            worst = System.Math.Max(worst, RotationAngle(read.Kernel.Frame.GetStateOrientationToIcrf(t).Rotation, twin.Kernel.Frame.GetStateOrientationToIcrf(t).Rotation));
        }

        _output.WriteLine($"MEASURE #523 reads {frame}: CK with reads - CK of the twin {worst:E2} rad");
        Assert.Equal(0.0, worst);
    }

    // Twice the worst over the partial step before the impulse over Linux, Windows and macOS arm64 (CI run 41522747911,
    // 2026-11-02): 1.23e-4 / 1.23e-4 / 1.23e-4 rad, the managed path and the CK alike, the residual of the SLERP between
    // the last output sample (60 s step) and the law's sample 1 µs before the change; held, it was 4.70e-2 rad (the
    // review's probe on the prototype; 7.11e-2 rad on the base). Since #539 the change is the opening of the impulse's thrust
    // window: 9.29e-5 rad over a partial step of 34.306 s (Linux, 2026-11-05); since #335 the window opens at the centroid
    // fraction of the burn: 9.998e-5 rad over a partial step of 35.579 s (Linux x64, 2026-11-18)
    internal const double PartialStepLaw = 2.5e-4;

    /// <summary>
    /// The partial step before a discrete change off the grid of the kernels (RK7(8), a 60 s grid, nadir then an impulse at about
    /// S + 2 739.5 s): the attitude follows the nadir law up to the change, the law's sample 1 µs before it (choice 1), in
    /// the managed path and in the CK, no longer the last output sample held. The change is the opening of the impulse's
    /// thrust window (#539), at the epoch of the rules (<see cref="TimelineRules"/>, compared on Linux).
    /// </summary>
    [Fact]
    public void PartialStepBeforeAnRk78Event_FollowsTheLaw()
    {
        using var run = PropagatedCase.Run(-8411, "NadirImpulseTriad", "RK78", Frame.ICRF, "Propagate", 2024, new PropagatedCase.Hooks { Step = TimeSpan.FromSeconds(60.0) });
        // The discrete change of the record nearest the rule's opening of the thrust window: the library's epoch, within the
        // bound of the rules
        var change = run.DiscreteChanges().OrderBy(x => System.Math.Abs((x - run.Change).TotalSeconds)).First();
        double rule = System.Math.Abs((change - run.Change).TotalSeconds);
        if (TimelineRules.Checked)
        {
            Assert.True(rule <= TimelineRules.RuleBound, $"change - rule {rule:E3} s");
        }

        var record = run.Spacecraft.Frame.AttitudeNodes(run.KernelWindow, run.KernelStep).ToArray();
        // The entry before the lead: the last output sample of the law before the change
        var lead = record.Single(x => x.Epoch == change.AddSeconds(-1e-6));
        var lastSample = record.Last(x => x.Epoch < lead.Epoch);
        double span = (change - lastSample.Epoch).TotalSeconds;
        Assert.InRange(span, 1.0, 59.0);

        double managed = 0.0, ck = 0.0;
        var epochs = Enumerable.Range(0, (int)(span / 0.25)).Select(k => lastSample.Epoch.AddSeconds(k * 0.25)).Append(change.AddSeconds(-1e-3)).Append(change.AddSeconds(-2e-6));
        foreach (var t in epochs.Where(x => x < change.AddSeconds(-1.5e-6)))
        {
            var (law, continuous) = run.LawAt(t);
            Assert.True(continuous);
            managed = System.Math.Max(managed, RotationAngle(law, v => v.Rotate(run.Spacecraft.Frame.GetStateOrientationToIcrf(t).Rotation)));
            ck = System.Math.Max(ck, RotationAngle(law, v => v.Rotate(run.Kernel.Frame.GetStateOrientationToIcrf(t).Rotation)));
        }

        double atLead = RotationAngle(run.LawAt(lead.Epoch).Law, v => v.Rotate(lead.Rotation));
        _output.WriteLine($"MEASURE #529 partial step before the impulse's thrust window at S + {(change - run.Start).TotalSeconds:F6} s ({span:F3} s, the rule {rule:E3} s from it): managed - nadir {managed:E3} rad, CK - nadir {ck:E3} rad, the lead sample - nadir {atLead:E3} rad");
        Assert.True(managed <= PartialStepLaw, $"managed {managed:E3} rad");
        Assert.True(ck <= PartialStepLaw, $"CK {ck:E3} rad");
        Assert.True(atLead <= LawAtEntries, $"lead {atLead:E3} rad");
        var m = Measure(run);
        Assert.True(m.ManagedAgainstCk <= ManagedAgainstCk, $"managed - CK {m.ManagedAgainstCk:E3} rad");
        Assert.True(m.RateAgainstCk <= RateAgainstCk, $"rate {m.RateAgainstCk:E3} rad/s");
    }

    /// <summary>
    /// A chain whose last attitude activates within 2 µs of an output sample (#547): nadir, then an impulse, a TRIAD held
    /// 290, 300 or 600 s, then a prograde attitude whose minimum epoch is S + 3 400 s, a TDB label, Velocity-Verlet at
    /// 10 s. About the Earth the outputs sit on the TT grid (#501), 6e-7 s from that label: the record keeps the activation
    /// at its epoch and drops the sample (choice 3), so the CK is written. The TRIAD activates at the end of the impulse's
    /// maneuver window and holds its hold in TT seconds (#539, #547), the epochs of the rules (<see cref="TimelineRules"/>,
    /// compared on Linux). Before #547 the activation after the TRIAD, at tc + hold counted in TDB seconds, fell 1.2e-7 to
    /// 2.4e-7 s from an output sample.
    /// </summary>
    [Theory]
    [InlineData(290.0, -8421)]
    public void NearEpochChain_WritesItsCk(double hold, int naifId) => NearEpochChain(hold, naifId);

    [Theory]
    [Trait("Category", "Validation")]
    [InlineData(300.0, -8422)]
    [InlineData(600.0, -8423)]
    public void NearEpochChain_OtherHolds_WriteTheirCk(double hold, int naifId) => NearEpochChain(hold, naifId);

    private void NearEpochChain(double hold, int naifId)
    {
        ImpulseManeuver impulse = null;
        TriadAttitude triad = null;
        ProgradeAttitude prograde = null;
        var hooks = new PropagatedCase.Hooks
        {
            Configure = (sc, engine, earth, sun, start) =>
            {
                var nadir = new NadirAttitude(Min, TimeSpan.Zero, earth);
                impulse = new ApogeeHeightManeuver(7200000.0, engine, start.AddSeconds(100.0), TimeSpan.Zero, earth);
                triad = new TriadAttitude(Spacecraft.Front, new CelestialAttitudeTarget(earth), Spacecraft.Up, new CelestialAttitudeTarget(sun), start.AddSeconds(100.0), TimeSpan.FromSeconds(hold));
                prograde = new ProgradeAttitude(start.AddSeconds(3400.0), TimeSpan.Zero, earth);
                sc.SetManeuvers(nadir,
                    impulse,
                    triad,
                    prograde);
            }
        };
        // The impulse of the chain needs the orbit below circular: the grid's impulse orbit
        using var run = PropagatedCase.Run(naifId, "Custom", "VV", Frame.ICRF, "Propagate", 2024, hooks);
        var record = run.Spacecraft.Frame.AttitudeNodes(run.KernelWindow, run.KernelStep).ToArray();
        var gaps = record.Zip(record.Skip(1), (x, y) => (y.Epoch - x.Epoch).TotalSeconds).ToArray();
        double smallest = gaps.Min();
        var activation = run.Start.AddSeconds(3400.0);
        double nearest = record.Min(x => System.Math.Abs((x.Epoch - activation).TotalSeconds));
        // The grid sample the activation replaced: an epoch of the grid of the kernels (a state of the SPK) within 2 µs of
        // it, not in the record
        var output = run.Spacecraft.KernelArcs(run.KernelWindow, run.KernelStep).SelectMany(arc => arc).Select(x => x.Epoch).OrderBy(x => System.Math.Abs((x - activation).TotalSeconds)).First();
        double outputGap = System.Math.Abs((output - activation).TotalSeconds);
        // The rules: the TRIAD from the end of the impulse's maneuver window, tc − f dt + dt in TT seconds, to its hold
        // in TT seconds later; the prograde at its minimum epoch
        double dt = TimelineRules.BurnDuration(2000.0, impulse.DeltaV.Magnitude(), 300.0, 10.0);
        var triadStart = TimelineRules.ManeuverEnd(run.ImpulseEpoch, dt, TimelineRules.ThrustLead(impulse.DeltaV.Magnitude(), 300.0), 0.0, true);
        var triadEnd = TimelineRules.After(triadStart, hold, true);
        double startDelta = (triad.ManeuverWindow!.Value.StartDate - triadStart).TotalSeconds;
        double endDelta = (triad.ManeuverWindow.Value.EndDate - triadEnd).TotalSeconds;
        double heldTt = TimelineRules.SecondsBetween(triad.ManeuverWindow.Value.StartDate, triad.ManeuverWindow.Value.EndDate, true);
        double heldTdb = (triad.ManeuverWindow.Value.EndDate - triad.ManeuverWindow.Value.StartDate).TotalSeconds;
        var m = Measure(run);
        _output.WriteLine($"MEASURE #547 chain held {hold} s: smallest gap {smallest:E3} s, the entry nearest S + 3400 s {nearest:E3} s from it, the output sample {outputGap:E3} s, " +
                          $"TRIAD start - rule {startDelta:E2} s, end - rule {endDelta:E2} s, its hold in TT seconds - hold {heldTt - hold:E2} s (in TDB seconds {heldTdb - hold:E2} s), " +
                          $"managed - CK {m.ManagedAgainstCk:E2} rad, rate {m.RateAgainstCk:E2} rad/s");
        // The lead (1 µs) and the entries at least 2 µs apart
        Assert.True(gaps.All(x => x >= SpacecraftFrame.SameEpochTolerance || System.Math.Abs(x - SpacecraftFrame.DiscreteChangeLead) < 1e-9), $"smallest gap {smallest:E3} s");
        Assert.True(nearest < 1e-6, $"the activation is {nearest:E3} s from the nearest entry");
        LabelAssert.Equal(activation, prograde.ManeuverWindow!.Value.StartDate);
        Assert.InRange(outputGap, 1e-8, SpacecraftFrame.SameEpochTolerance);
        Assert.DoesNotContain(record, x => x.Epoch == output);
        if (TimelineRules.Checked)
        {
            Assert.True(System.Math.Abs(startDelta) <= TimelineRules.RuleBound, $"TRIAD start - rule {startDelta:E3} s");
            Assert.True(System.Math.Abs(endDelta) <= TimelineRules.RuleBound, $"TRIAD end - rule {endDelta:E3} s");
        }

        Assert.True(m.ManagedAgainstCk <= ManagedAgainstCk, $"managed - CK {m.ManagedAgainstCk:E3} rad");
        Assert.True(m.RateAgainstCk <= RateAgainstCk, $"rate {m.RateAgainstCk:E3} rad/s");
        Assert.True(m.RecordUnchanged);
    }

    // Twice the worst over the frames and the attitudes over Linux, Windows and macOS arm64 (CI run 41522747911, 2026-11-02):
    // 6.01e-16 / 6.01e-16 / 6.01e-16 rad, InstrumentPointing from B1950, which runs in every job (the other frames, in the
    // Validation category, on Linux: at most the same 6.01e-16 rad)
    internal const double TryExecuteLaw = 1.3e-15;

    /// <summary>
    /// <c>Attitude.ComputeStateOrientation</c> on a state in each inertial frame (the internal execution, <c>TryExecute</c>, before
    /// #955: the attitude of a run is this rotation on the state of its solution): the rotation from the spacecraft frame to ICRF,
    /// labelled ICRF, that of the closed form of the law on the same orbit in ICRF (#529, #535; choice 6).
    /// </summary>
    [Fact]
    public void AttitudeComputeStateOrientation_FromB1950_IsTheRotationToIcrf() => ComputeStateOrientation("B1950");

    [Theory]
    [Trait("Category", "Validation")]
    [MemberData(nameof(FrameNames))]
    public void AttitudeComputeStateOrientation_FromEachFrame_IsTheRotationToIcrf(string frame) => ComputeStateOrientation(frame);

    private void ComputeStateOrientation(string frame)
    {
        var start = new Time(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, start);
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frame.ICRF, start);
        var sun = new CelestialBody(Stars.Sun, Frame.ICRF, start);
        var leo = new KeplerianElements(6778137.0, 0.001, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.4, 1.1, 0.3, earth, start, Frame.ICRF).ToStateVector();
        var f = FrameOf(frame);
        var inF = f == Frame.ICRF ? leo : leo.ToFrame(f).ToStateVector();
        int id = -(8431 + Array.IndexOf(Frames, frame));
        var sc = new Spacecraft(id, $"TX{-id}", 1000.0, inF, 3000.0, new Clock($"TX{-id}_CLK", 65536));
        var tank = new FuelTank("ft", 1000.0, 1000.0, "model", "sn");
        sc.AddFuelTank(tank);
        var engine = new Engine("eng", 300.0, 10.0, tank, "model", "sn");
        sc.AddEngine(engine);
        sc.AddCircularInstrument("I1", 0.5, Vector3.VectorZ, Vector3.VectorY, InstrumentOrientations[0], naifId: id * 1000 - 1, model: "m");
        var instrument = sc.Instruments.First();
        Vector3 FromEarth(CelestialItem body) => SpiceApi.Instance.ReadEphemeris(start, 399, body.NaifId, Frame.ICRF, Aberration.None).Position;
        var boresight = EulerToSpacecraft(instrument.Orientation, instrument.Boresight);
        var reference = EulerToSpacecraft(instrument.Orientation, instrument.RefVector);
        // The preview takes the centre it is given (a run writes the one it resolves): the centres of before 11.0.0,
        // the Earth, and for the pointing its target, the Moon, so the laws are those of before bit for bit (decision 62 of #668)
        var cases = new (string, Attitude, Func<Vector3, Vector3>)[]
        {
            ("Nadir", new NadirAttitude(Min, TimeSpan.Zero, earth), MinimalRotation(Spacecraft.Front, leo.Position.Inverse())),
            ("Prograde", new ProgradeAttitude(Min, TimeSpan.Zero, earth), MinimalRotation(Spacecraft.Front, leo.Velocity)),
            ("Triad", new TriadAttitude(Spacecraft.Front, new CelestialAttitudeTarget(earth), Spacecraft.Up, new CelestialAttitudeTarget(sun), Min, TimeSpan.Zero, earth),
                Triad(Spacecraft.Front, Spacecraft.Up, leo.Position.Inverse(), FromEarth(sun) - leo.Position)),
            ("InstrumentTriad", new TriadAttitude(instrument, new CelestialAttitudeTarget(earth), new CelestialAttitudeTarget(sun), Min, TimeSpan.Zero, earth),
                Triad(boresight, reference, leo.Position.Inverse(), FromEarth(sun) - leo.Position)),
            ("InstrumentPointing", new InstrumentPointingToAttitude(instrument, new CelestialAttitudeTarget(moon), Min, TimeSpan.Zero, moon), MinimalRotation(boresight, FromEarth(moon) - leo.Position))
        };
        foreach (var (name, attitude, law) in cases)
        {
            var orientation = attitude.ComputeStateOrientation(inF);
            Assert.Equal(Frame.ICRF, orientation.ReferenceFrame);
            LabelAssert.Equal(start, orientation.Epoch);
            double angle = RotationAngle(law, v => v.Rotate(orientation.Rotation));
            _output.WriteLine($"MEASURE #535 TryExecute {name} from {frame}: {angle:E2} rad");
            Assert.True(angle <= TryExecuteLaw, $"{name}: {angle:E3} rad");
        }
    }

    // B1950 holds the worst (Linux x64, 2026-11-02) and runs in every job
    public static IEnumerable<object[]> FrameNames() => Frames.Where(x => x != "B1950").Select(x => new object[] { x });

    // Twice the worst over Linux, Windows and macOS arm64 (CI run 41522747911, 2026-11-02): 3.73e-9 / 3.73e-9 / 3.73e-9 m,
    // 3.28e-12 / 3.28e-12 / 3.31e-12 m/s; the SPK's reproduction of its records, not an accuracy of the conversion
    internal const double TlePosition = 7.5e-9;
    internal const double TleVelocity = 6.7e-12;

    /// <summary>
    /// <c>TlePropagator</c> (public): the SPK of its samples, given as tables since #955, is written in J2000 (on the base, SPICE(INVALIDREFFRAME), TEME), and holds the
    /// states <c>Spacecraft.AddPropagatedStates</c> stored, the SGP4 states converted from TEME to ICRF by the library,
    /// read by <c>spkezr</c> at its records. The expected states take the same conversion: a check of the frame and of the
    /// content of the SPK, not of the conversion, which the TLE tests check. Its CK is left to its own issue, #546 (item
    /// 10 of §8 of the design: its identity attitudes go to a dictionary nothing reads).
    /// </summary>
    [Fact]
    public void TlePropagator_WritesItsSpkInJ2000()
    {
        var tle = new Tle("ISS", "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
        var start = new Time(2021, 1, 20, 12, 0, 0, TimeScale.TDB);
        var sc = new Spacecraft(-8441, "TLE8441", 1000.0, tle, 3000.0, new Clock("TLE8441_CLK", 65536));
        var window = new Window(start, start.AddSeconds(600.0));
        var solution = new TlePropagator(window, sc, TimeSpan.FromSeconds(10.0)).Propagate();
        // TlePropagator stores nothing on the spacecraft (#955, C4): its samples given as tables, the SPK of a TLE spacecraft
        sc.AddPropagatedStates(solution.Sample(window, TimeSpan.FromSeconds(10.0)).ToArray());

        string directory = "Data/User/AttitudeRecord537/TLE8441";
        Directory.CreateDirectory(directory);
        var spk = new FileInfo(Path.Combine(directory, "tle8441.bsp"));
        File.Delete(spk.FullName);
        spk = new FileInfo(spk.FullName);
        sc.WriteEphemeris(spk);
        SpiceApi.Instance.LoadKernels(spk);
        try
        {
            double position = 0.0, velocity = 0.0;
            for (int k = 0; k <= 60; k++)
            {
                var t = start.AddSeconds(k * 10.0);
                var expected = tle.ToStateVector(t).ToFrame(Frame.ICRF).ToStateVector();
                var read = SpiceApi.Instance.ReadEphemeris(t, 399, sc.NaifId, Frame.ICRF, Aberration.None);
                position = System.Math.Max(position, (read.Position - expected.Position).Magnitude());
                velocity = System.Math.Max(velocity, (read.Velocity - expected.Velocity).Magnitude());
            }

            _output.WriteLine($"MEASURE #535 TlePropagator SPK - its stored records (SGP4 converted to ICRF by the library): {position:E2} m, {velocity:E2} m/s");
            Assert.True(position <= TlePosition, $"{position:E3} m");
            Assert.True(velocity <= TleVelocity, $"{velocity:E3} m/s");
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(spk);
        }
    }

    // Twice the worst over Linux, Windows and macOS arm64 (CI run 41522747911, 2026-11-02): the states in m and m/s,
    // 2.44e-9 / 2.44e-9 / 2.44e-9 m (the two-body branch; 0 for the propagated states and the added states)
    internal const double StoredState = 4.9e-9;

    /// <summary>
    /// A spacecraft propagated from ECLIPJ2000 with a covariance (RK7(8), covariance propagation): the states of its SPK and
    /// its reads, at the grid and between it, are those of the solution rotated to ICRF by <c>pxform(ECLIPJ2000, J2000)</c>
    /// (#535), without a covariance (#955, C2, decided by S. Guillet, 2026-12-11: before, the stored states carried R P Rᵀ,
    /// 6.12e-16 relative from it), which the solution gives.
    /// </summary>
    [Fact]
    public void Reads_FromAnotherFrame_AreTheSolutionInIcrf_WithoutCovariance()
    {
        var start = new Time(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, start);
        var f = Frame.ECLIPJ2000;
        var leo = new KeplerianElements(6778137.0, 0.001, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.4, 1.1, 0.3, earth, start, Frame.ICRF).ToStateVector();
        var inF = leo.ToFrame(f).ToStateVector();
        var p0 = new double[36];
        double[] sigma = [100.0, 200.0, 300.0, 0.1, 0.2, 0.3];
        for (int i = 0; i < 6; i++) p0[i * 7] = sigma[i] * sigma[i];
        var sc = new Spacecraft(-8451, "COV8451", 1000.0, new StateVector(inF.Position, inF.Velocity, earth, start, f, new Matrix(6, 6, p0)), 3000.0,
            new Clock("COV8451_CLK", 65536));
        var solution = sc.Propagate(new Window(start, start.AddSeconds(600.0)), new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, ThirdBodies = new CelestialItem[] { earth }, CovariancePropagation = new IO.Astrodynamics.Propagator.Variational.CovariancePropagationOptions { Mode = IO.Astrodynamics.Propagator.Variational.CovariancePropagationMode.Covariance } });
        var q = SpiceApi.Instance.TransformFrame(start, f, Frame.ICRF).Rotation;
        double state = 0.0;
        // The states of its SPK every 60 s (#955, C10: the output states before 12.0.0)
        var stored = sc.KernelArcs(new Window(start, start.AddSeconds(600.0)), TimeSpan.FromSeconds(60.0)).SelectMany(arc => arc).ToArray();
        Assert.Equal(11, stored.Length);
        var reads = stored.Concat(Enumerable.Range(0, 10).Select(i => sc.GetGeometricStateRelativeTo(start.AddSeconds(60.0 * i + 23.7), earth)));
        foreach (var sv in reads)
        {
            Assert.Equal(Frame.ICRF, sv.Frame);
            Assert.Null(sv.Covariance);
            var (position, velocity) = solution.InterpolateAt(sv.Epoch);
            state = System.Math.Max(state, (sv.Position - position.Rotate(q)).Magnitude());
            state = System.Math.Max(state, (sv.Velocity - velocity.Rotate(q)).Magnitude());
        }

        Assert.NotNull(solution.GetStateVector(start.AddSeconds(123.4)).Covariance);
        _output.WriteLine($"MEASURE #535 reads from ECLIPJ2000: state - solution in ICRF {state:E2}");
        Assert.True(state <= StoredState, $"{state:E3}");
    }

    /// <summary>
    /// A spacecraft from ECLIPJ2000 not propagated (the two-body branch), and states added in ECLIPJ2000
    /// (<c>Spacecraft.AddPropagatedStates</c>): the spacecraft reads them in ICRF, rotated by <c>pxform(ECLIPJ2000, J2000)</c>
    /// (#535).
    /// </summary>
    [Fact]
    public void StatesFromAnotherFrame_NotPropagatedOrAdded_AreReadInIcrf()
    {
        var start = new Time(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, start);
        var f = Frame.ECLIPJ2000;
        var leo = new KeplerianElements(6778137.0, 0.001, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.4, 1.1, 0.3, earth, start, Frame.ICRF).ToStateVector();
        var inF = leo.ToFrame(f).ToStateVector();
        var q = SpiceApi.Instance.TransformFrame(start, f, Frame.ICRF).Rotation;

        var twoBody = new Spacecraft(-8461, "TB8461", 1000.0, inF, 3000.0, new Clock("TB8461_CLK", 65536));
        var read = twoBody.GetGeometricStateRelativeTo(start, earth);
        Assert.Equal(Frame.ICRF, read.Frame);
        double twoBodyDelta = (read.Position - inF.Position.Rotate(q)).Magnitude();

        var added = new Spacecraft(-8462, "AD8462", 1000.0, inF, 3000.0, new Clock("AD8462_CLK", 65536));
        var later = new StateVector(inF.Position * 1.001, inF.Velocity, earth, start.AddSeconds(10.0), f);
        added.AddPropagatedStates(inF, later);
        double addedDelta = System.Math.Max((added.GetGeometricStateRelativeTo(start, earth).Position - inF.Position.Rotate(q)).Magnitude(),
            (added.GetGeometricStateRelativeTo(later.Epoch, earth).Position - later.Position.Rotate(q)).Magnitude());
        Assert.All(added.PropagatedStates, x => Assert.Equal(Frame.ICRF, x.Frame));
        _output.WriteLine($"MEASURE #535 from ECLIPJ2000: two-body branch {twoBodyDelta:E2} m, added states {addedDelta:E2} m");
        Assert.True(twoBodyDelta <= StoredState, $"{twoBodyDelta:E3} m");
        Assert.True(addedDelta <= StoredState, $"{addedDelta:E3} m");
    }

    /// <summary>
    /// The managed occultation of the Sun by the Earth, both ellipsoids, seen from a spacecraft propagated from GALACTIC, over
    /// [60, 3 540] s: the windows of its ICRF twin, and those of CSPICE's <c>gfoclt</c> on the SPK the library wrote (a
    /// kernel-backed spacecraft). On the base the search read the states of GALACTIC as ICRF, and its window ended at
    /// 922.37 s instead of 2 071.45 s (§5 of the design, #535).
    /// </summary>
    [Fact]
    public void ManagedOccultation_FromGalactic_IsThatOfItsIcrfTwinAndOfGfoclt()
    {
        using var galactic = PropagatedCase.Run(-8481, "None", "VV", FrameOf("GALACTIC"), "Propagate", 2024);
        using var icrf = PropagatedCase.Run(-8482, "None", "VV", Frame.ICRF, "Propagate", 2024, new PropagatedCase.Hooks { WriteKernels = false });
        var window = new Window(galactic.Start.AddSeconds(60.0), galactic.Start.AddSeconds(3540.0));
        Window[] Search(Spacecraft observer, CelestialBody sun, CelestialBody earth) => observer.FindOccultationWindows(window, sun, earth, new OccultationSearchOptions { Step = TimeSpan.FromSeconds(60.0), TargetShape = ShapeType.Ellipsoid, FrontShape = ShapeType.Ellipsoid }).ToArray();
        var managed = Search(galactic.Spacecraft, galactic.Sun, galactic.Earth);
        var twin = Search(icrf.Spacecraft, icrf.Sun, icrf.Earth);
        // Both the observer and the target in the kernels, the observer a spacecraft: gfoclt
        var spice = Search(galactic.Kernel, galactic.Sun, galactic.Earth);
        Assert.Single(managed);
        Assert.Equal(managed.Length, twin.Length);
        Assert.Equal(managed.Length, spice.Length);
        double Delta(Window[] a, Window[] b) => a.Zip(b, (x, y) => System.Math.Max(System.Math.Abs((x.StartDate - y.StartDate).TotalSeconds), System.Math.Abs((x.EndDate - y.EndDate).TotalSeconds))).Max();
        double toTwin = Delta(managed, twin), toSpice = Delta(managed, spice);
        _output.WriteLine($"MEASURE #535 occultation from GALACTIC: [{(managed[0].StartDate - galactic.Start).TotalSeconds:F6}, {(managed[0].EndDate - galactic.Start).TotalSeconds:F6}] s, " +
                          $"ICRF twin {toTwin:E2} s, gfoclt {toSpice:E2} s");
        Assert.True(toTwin <= OccultationAgainstTwin, $"twin {toTwin:E3} s");
        Assert.True(toSpice <= OccultationAgainstGfoclt, $"gfoclt {toSpice:E3} s");
    }

    /// <summary>The CK of a kernel-backed spacecraft cannot be written: its attitude is that of its kernels.</summary>
    [Fact]
    public void WriteOrientation_KernelBacked_Throws()
    {
        using var run = PropagatedCase.Run(-8471, "Nadir", "VV", Frame.ICRF, "Propagate", 2024);
        var file = new FileInfo("Data/User/AttitudeRecord537/kernelbacked.bc");
        Assert.Throws<InvalidOperationException>(() => run.Kernel.WriteOrientation(file));
        Assert.Throws<InvalidOperationException>(() => run.Kernel.WriteOrientation(file, run.KernelWindow, run.KernelStep));
    }

    #endregion

    #region Closed forms

    /// <summary>The angle between two vectors, by atan2: accurate at any angle.</summary>
    internal static double Angle(in Vector3 a, in Vector3 b) => System.Math.Atan2(a.Cross(b).Magnitude(), a.Dot(b));

    /// <summary>The angle of the rotation from <paramref name="a"/> to <paramref name="b"/>, two rotations as maps of vectors:
    /// E = B Aᵀ, its angle from its antisymmetric part and its trace.</summary>
    internal static double RotationAngle(Func<Vector3, Vector3> a, Func<Vector3, Vector3> b)
    {
        Vector3[] ea = [a(Vector3.VectorX), a(Vector3.VectorY), a(Vector3.VectorZ)];
        Vector3[] eb = [b(Vector3.VectorX), b(Vector3.VectorY), b(Vector3.VectorZ)];
        // E = sum_k eb_k ea_kᵀ
        var e = new double[3, 3];
        for (int k = 0; k < 3; k++)
        {
            double[] bk = [eb[k].X, eb[k].Y, eb[k].Z];
            double[] ak = [ea[k].X, ea[k].Y, ea[k].Z];
            for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                e[i, j] += bk[i] * ak[j];
        }

        double s = System.Math.Sqrt(System.Math.Pow(e[2, 1] - e[1, 2], 2) + System.Math.Pow(e[0, 2] - e[2, 0], 2) + System.Math.Pow(e[1, 0] - e[0, 1], 2)) / 2.0;
        double c = (e[0, 0] + e[1, 1] + e[2, 2] - 1.0) / 2.0;
        return System.Math.Atan2(s, c);
    }

    internal static double RotationAngle(Quaternion a, Quaternion b) => RotationAngle(v => v.Rotate(a), v => v.Rotate(b));

    /// <summary>The inverse of a rotation, a map of vectors, applied to <paramref name="v"/>: Lᵀ v, by the images of the
    /// axes.</summary>
    internal static Vector3 Transpose(Func<Vector3, Vector3> rotation, Vector3 v) =>
        new(rotation(Vector3.VectorX).Dot(v), rotation(Vector3.VectorY).Dot(v), rotation(Vector3.VectorZ).Dot(v));

    /// <summary>The rotation vector (angle times axis) of a rotation, a map of vectors: from the antisymmetric part and the
    /// trace of its matrix.</summary>
    internal static Vector3 RotationVector(Func<Vector3, Vector3> rotation)
    {
        Vector3 ex = rotation(Vector3.VectorX), ey = rotation(Vector3.VectorY), ez = rotation(Vector3.VectorZ);
        // The columns are the images of the axes: m[i, j] = e_j[i]
        var s = new Vector3(ey.Z - ez.Y, ez.X - ex.Z, ex.Y - ey.X) * 0.5;
        double sin = s.Magnitude();
        if (sin == 0.0)
        {
            return Vector3.Zero;
        }

        double cos = (ex.X + ey.Y + ez.Z - 1.0) / 2.0;
        return s * (System.Math.Atan2(sin, cos) / sin);
    }

    /// <summary>The minimal rotation taking the direction of <paramref name="from"/> to that of <paramref name="to"/>
    /// (Rodrigues, about their cross product).</summary>
    internal static Func<Vector3, Vector3> MinimalRotation(Vector3 from, Vector3 to)
    {
        var a = from.Normalize();
        var b = to.Normalize();
        var axis = a.Cross(b);
        double sin = axis.Magnitude();
        double cos = a.Dot(b);
        if (sin == 0.0)
        {
            return v => v;
        }

        var k = axis / sin;
        return v => v * cos + k.Cross(v) * sin + k * (k.Dot(v) * (1.0 - cos));
    }

    /// <summary>The TRIAD rotation: the body triad of (<paramref name="b1"/>, <paramref name="b2"/>) to the reference triad of
    /// (<paramref name="r1"/>, <paramref name="r2"/>): b1 to r1, the plane (b1, b2) to the plane (r1, r2).</summary>
    internal static Func<Vector3, Vector3> Triad(Vector3 b1, Vector3 b2, Vector3 r1, Vector3 r2)
    {
        (Vector3, Vector3, Vector3) Basis(Vector3 u, Vector3 v)
        {
            var t1 = u.Normalize();
            var t2 = u.Cross(v).Normalize();
            return (t1, t2, t1.Cross(t2));
        }

        var (s1, s2, s3) = Basis(b1, b2);
        var (d1, d2, d3) = Basis(r1, r2);
        return v => d1 * s1.Dot(v) + d2 * s2.Dot(v) + d3 * s3.Dot(v);
    }

    /// <summary>Rx(-x) Ry(-y) Rz(-z) acting on a vector: the frame rotations [x]1 [y]2 [z]3 of Frames Required Reading
    /// ("Defining a TK Frame Using Euler Angles", https://naif.jpl.nasa.gov/pub/naif/toolkit_docs/C/req/frames.html: "M =
    /// [angle_1]axis_1 [angle_2]axis_2 [angle_3]axis_3 where the symbol [ A ]i stands for a rotation by the angle A about the
    /// i'th axis", the axes as subscripts; its matrices are the frame rotations, the transposes of the vector rotations),
    /// the instrument frame to the spacecraft frame.</summary>
    internal static Vector3 EulerToSpacecraft(Vector3 orientation, Vector3 v)
    {
        // The vector rotation by angle a about an axis, written per axis
        static Vector3 Rx(double a, Vector3 u) => new(u.X, u.Y * System.Math.Cos(a) - u.Z * System.Math.Sin(a), u.Y * System.Math.Sin(a) + u.Z * System.Math.Cos(a));
        static Vector3 Ry(double a, Vector3 u) => new(u.X * System.Math.Cos(a) + u.Z * System.Math.Sin(a), u.Y, -u.X * System.Math.Sin(a) + u.Z * System.Math.Cos(a));
        static Vector3 Rz(double a, Vector3 u) => new(u.X * System.Math.Cos(a) - u.Y * System.Math.Sin(a), u.X * System.Math.Sin(a) + u.Y * System.Math.Cos(a), u.Z);
        return Rx(-orientation.X, Ry(-orientation.Y, Rz(-orientation.Z, v)));
    }

    #endregion

    /// <summary>A spacecraft of the grid, propagated, its kernels written by the library and loaded, and the kernel-backed
    /// spacecraft that reads them.</summary>
    internal sealed class PropagatedCase : IDisposable
    {
        /// <summary>The body axes of the factory-axes laws (#677): right × front = up.</summary>
        internal static readonly Vector3 CustomFront = Vector3.VectorZ;

        internal static readonly Vector3 CustomRight = Vector3.VectorX;
        internal static readonly Vector3 CustomUp = Vector3.VectorY.Inverse();

        public string Law { get; private init; }
        public string Integrator { get; private init; }
        public Spacecraft Spacecraft { get; private init; }
        public Spacecraft Kernel { get; private set; }
        public PropagationSolution Solution { get; private init; }
        public Frame InitialFrame { get; private init; }
        public bool Ssb { get; private init; }
        public Time Start { get; private init; }
        public CelestialBody Earth { get; private init; }
        public CelestialBody Sun { get; private init; }
        public CelestialBody Moon { get; private init; }
        public ImpulseManeuver Impulse { get; private init; }
        /// <summary>The step of the SPK and the CK the case writes (#955, C10: the output step of its propagation before
        /// 12.0.0).</summary>
        public TimeSpan KernelStep { get; private init; }

        /// <summary>The window of the SPK and the CK the case writes, the propagation window in the scale of the time argument
        /// of the propagation (TT about the Earth, TDB in SSB mode), so that its grid is that of the former output states.</summary>
        public Window KernelWindow { get; private init; }

        /// <summary>The worst difference between the states the scenario's Velocity-Verlet path stored and those of its twin,
        /// whose solution is the reference (0 on the other paths), m and m/s.</summary>
        public double TwinStates { get; private init; }
        // The kernels loaded, in the order of their loads, unloaded by Dispose (#944)
        private readonly List<FileInfo> _kernels = new();

        /// <summary>Hooks of a case outside the grid: an attitude chain of its own (law "Custom"), reads before the
        /// propagation, during it (on another thread) and after it, before the kernels are written.</summary>
        internal sealed record Hooks
        {
            public Action<Spacecraft, Engine, CelestialBody, CelestialBody, Time> Configure { get; init; }
            public Action<Spacecraft> Before { get; init; }
            public Action<Spacecraft, CancellationToken> During { get; init; }
            public Action<Spacecraft> After { get; init; }
            public TimeSpan? Step { get; init; }
            public bool WriteKernels { get; init; } = true;
        }

        internal static PropagatedCase Run(int naifId, string law, string integrator, Frame frame, string path, int year, Hooks hooks = null)
        {
            hooks ??= new Hooks();
            var step = hooks.Step ?? Step;
            var start = new Time(year, 3, 1, 12, 0, 0, TimeScale.TDB);
            var window = new Window(start, start.AddSeconds(Length));
            var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, start);
            var moon = new CelestialBody(PlanetsAndMoons.Moon, Frame.ICRF, start);
            var sun = new CelestialBody(Stars.Sun, Frame.ICRF, start);
            var bodies = new CelestialItem[] { earth, moon, sun };
            bool ssb = path == "SSB";

            // An inclined LEO; just below circular for the impulses, so that the apogee-raising impulse fires at perigee inside
            // the window, at about S + 2 740 s (off the grid of the kernels in RK7(8))
            var leo = new KeplerianElements(6778137.0, 0.001, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.4, 1.1, 0.3, earth, start, Frame.ICRF).ToStateVector();
            var orbit = law.Contains("Impulse") || law == "Custom" ? new StateVector(leo.Position, leo.Velocity * 0.993, earth, start, Frame.ICRF) : leo;
            if (ssb)
            {
                var earthFromSsb = earth.GetGeometricStateRelativeTo(start, Barycenters.SolarSystemBarycenter);
                orbit = new StateVector(earthFromSsb.Position + orbit.Position, earthFromSsb.Velocity + orbit.Velocity, Barycenters.SolarSystemBarycenter, start,
                    Frame.ICRF);
            }

            var initial = frame == Frame.ICRF ? orbit : orbit.ToFrame(frame).ToStateVector();
            ImpulseManeuver impulse = null;

            // The spacecraft of the case, its instruments and its attitude chain
            Spacecraft Build(int id, string name)
            {
                // The laws of the TRIAD factories on custom body axes (#677): the front +Z, the right +X, the up −Y
                var spacecraft = law.EndsWith("Axes")
                    ? new Spacecraft(id, name, 1000.0, initial, 3000.0, new Clock(name + "_CLK", 65536), bodyFront: CustomFront, bodyRight: CustomRight, bodyUp: CustomUp)
                    : new Spacecraft(id, name, 1000.0, initial, 3000.0, new Clock(name + "_CLK", 65536));
                var tank = new FuelTank("ft", 1000.0, 1000.0, "model", "sn");
                spacecraft.AddFuelTank(tank);
                var engine = new Engine("eng", 300.0, 10.0, tank, "model", "sn");
                spacecraft.AddEngine(engine);
                for (int i = 0; i < InstrumentOrientations.Length; i++)
                {
                    spacecraft.AddCircularInstrument($"I{i + 1}", 0.5, Vector3.VectorZ, Vector3.VectorY, InstrumentOrientations[i], naifId: id * 1000 - 1 - i, model: "m");
                }

                ImpulseManeuver Apogee()
                {
                    var apogee = new ApogeeHeightManeuver(7200000.0, engine, start.AddSeconds(100.0), TimeSpan.Zero, earth);
                    impulse ??= apogee;
                    return apogee;
                }

                TriadAttitude TriadAfter() => new(Spacecraft.Front, new CelestialAttitudeTarget(earth), Spacecraft.Up, new CelestialAttitudeTarget(sun), start.AddSeconds(100.0), TimeSpan.Zero);
                switch (law)
                {
                    case "None":
                        break;
                    case "Nadir":
                        spacecraft.SetManeuvers(new NadirAttitude(Min, TimeSpan.Zero, earth));
                        break;
                    case "Prograde":
                        spacecraft.SetManeuvers(new ProgradeAttitude(Min, TimeSpan.Zero, earth));
                        break;
                    case "InstrumentTriad":
                        // The boresight of the instrument at (0.3, 0.5, 0.2) to the Earth, its reference vector toward the Sun
                        spacecraft.SetManeuvers(new TriadAttitude(spacecraft.Instruments.First(), new CelestialAttitudeTarget(earth), new CelestialAttitudeTarget(sun), Min, TimeSpan.Zero));
                        break;
                    case "InstrumentPointing":
                        spacecraft.SetManeuvers(new InstrumentPointingToAttitude(spacecraft.Instruments.First(), new CelestialAttitudeTarget(moon), Min, TimeSpan.Zero));
                        break;
                    case "ImpulseAlone":
                        spacecraft.SetManeuvers(Apogee());
                        break;
                    case "ImpulseTriad":
                    {
                        var apogee = Apogee();
                        spacecraft.SetManeuvers(apogee, TriadAfter());
                        break;
                    }
                    case "NadirImpulseTriad":
                    {
                        var nadir = new NadirAttitude(Min, TimeSpan.Zero, earth);
                        var apogee = Apogee();
                        spacecraft.SetManeuvers(nadir,
                            apogee,
                            TriadAfter());
                        break;
                    }
                    case "LvlhAxes":
                        spacecraft.SetManeuvers(TriadAttitude.CreateLvlh(Min, TimeSpan.Zero, earth));
                        break;
                    case "ProgradeSunAxes":
                        spacecraft.SetManeuvers(TriadAttitude.CreateProgradeWithSunTracking(sun, Min, TimeSpan.Zero, earth));
                        break;
                    case "ImpulseLvlhAxes":
                    case "ImpulseProgradeSunAxes":
                    {
                        // The factory chained after the impulse, as the TRIAD of "ImpulseTriad"
                        var apogee = Apogee();
                        spacecraft.SetManeuvers(apogee,
                            law == "ImpulseLvlhAxes"
                            ? TriadAttitude.CreateLvlh(start.AddSeconds(100.0), TimeSpan.Zero, earth)
                            : TriadAttitude.CreateProgradeWithSunTracking(sun, start.AddSeconds(100.0), TimeSpan.Zero, earth));
                        break;
                    }
                    case "LvlhImpulseAxes":
                    {
                        // The leading LVLH interrupted by the impulse and resumed by the timeline after its maneuver window,
                        // as the nadir of "NadirImpulseTriad" with no attitude chained after the impulse
                        var lvlh = TriadAttitude.CreateLvlh(Min, TimeSpan.Zero, earth);
                        spacecraft.SetManeuvers(lvlh, Apogee());
                        break;
                    }
                    case "Custom":
                        hooks.Configure(spacecraft, engine, earth, sun, start);
                        break;
                    default:
                        throw new ArgumentException(law);
                }

                return spacecraft;
            }

            string name = $"AR{-naifId}";
            var sc = Build(naifId, name);
            // RK7(8) in SSB mode at SsbRk78Tolerance, the tightest tolerance the floor of #389 allows (#752)
            double tolerance = ssb ? SsbRk78Tolerance : 1e-12;

            hooks.Before?.Invoke(sc);
            using var cancel = new CancellationTokenSource();
            // The reads during the propagation start before it
            using var started = new ManualResetEventSlim(hooks.During == null);
            var during = hooks.During == null ? Task.CompletedTask : Task.Run(() =>
            {
                started.Set();
                hooks.During(sc, cancel.Token);
            });
            started.Wait();
            PropagationSolution solution = null;
            double twinStates = 0.0;
            if (path == "Scenario")
            {
                var scenario = new Scenario("S" + name, new IO.Astrodynamics.Mission.Mission("m" + name), window);
                scenario.AddCelestialItem(moon);
                scenario.AddCelestialItem(earth);
                scenario.AddCelestialItem(sun);
                scenario.AddSpacecraft(sc);
                if (integrator == "RK78")
                {
                    scenario.Simulate(new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, CovariancePropagation = CovariancePropagationOptions.None });
                    // The solution the RK7(8) propagation keeps
                    solution = sc.LastPropagation;
                }
                else
                {
                    scenario.Simulate(new PropagationOptions { Integrator = new VVIntegratorOptions { Step = step }});
                    // The reference is the solution of a twin propagated by Spacecraft.Propagate with the scenario's bodies,
                    // in its order, whose states every step are compared with those of the scenario's solution (kept by the
                    // Velocity-Verlet path since #955, C3)
                    var twin = Build(naifId - 100000, name + "T");
                    solution = twin.Propagate(window, new PropagationOptions { Integrator = new VVIntegratorOptions { Step = step }, ThirdBodies = scenario.CelestialBodies.ToArray() });
                    var a = sc.LastPropagation.Sample(window, step);
                    var b = solution.Sample(window, step);
                    twinStates = a.Count == b.Count ? a.Zip(b, (x, y) => x.Epoch == y.Epoch ? (x.Position - y.Position).Magnitude() + (x.Velocity - y.Velocity).Magnitude() : double.PositiveInfinity).Max() : double.PositiveInfinity;
                }
            }
            else if (integrator == "RK78")
            {
                solution = sc.Propagate(window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = tolerance, RelativeTolerance = tolerance }, ThirdBodies = bodies, CovariancePropagation = CovariancePropagationOptions.None });
            }
            else
            {
                solution = sc.Propagate(window, new PropagationOptions { Integrator = new VVIntegratorOptions { Step = step }, ThirdBodies = bodies });
            }

            cancel.Cancel();
            during.GetAwaiter().GetResult();
            hooks.After?.Invoke(sc);

            var run = new PropagatedCase
            {
                Law = law, Integrator = integrator, Spacecraft = sc, Solution = solution, InitialFrame = frame, Ssb = ssb, Start = start, Earth = earth, Sun = sun,
                Moon = moon, Impulse = impulse, TwinStates = twinStates, KernelStep = step,
                KernelWindow = ssb ? window : new Window(window.StartDate.ToTT(), window.EndDate.ToTT())
            };
            if (hooks.WriteKernels)
            {
                run.WriteAndLoadKernels();
            }

            return run;
        }

        private static FileInfo NewFile(string directory, string name)
        {
            var path = Path.Combine(directory, name);
            File.Delete(path);
            return new FileInfo(path);
        }

        private void Load(FileInfo kernel)
        {
            SpiceApi.Instance.LoadKernels(kernel);
            _kernels.Add(kernel);
        }

        /// <summary>The clock, the frames, the instrument kernels, the SPK and the CK, written by the library, then the
        /// kernel-backed spacecraft that reads them; on an exception, the kernels loaded so far are unloaded before it
        /// propagates, the case never reaching its caller's <c>Dispose</c> (#944).</summary>
        internal void WriteAndLoadKernels()
        {
            try
            {
                var sc = Spacecraft;
                // Relative paths, as the kernels of the other tests: the native writers take a bounded file name
                string directory = $"Data/User/AttitudeRecord537/{sc.Name}";
                Directory.CreateDirectory(directory);
                string stem = sc.Name.ToLowerInvariant();
                var clock = NewFile(directory, stem + ".tsc");
                sc.Clock.Write(clock);
                var frame = NewFile(directory, stem + ".tf");
                sc.Frame.Write(frame);
                Load(clock);
                Load(frame);
                foreach (var instrument in sc.Instruments)
                {
                    var instrumentFrame = NewFile(directory, $"{stem}_{instrument.Name.ToLowerInvariant()}.tf");
                    instrument.WriteFrame(instrumentFrame);
                    var kernel = NewFile(directory, $"{stem}_{instrument.Name.ToLowerInvariant()}.ti");
                    instrument.WriteKernel(kernel);
                    Load(instrumentFrame);
                    Load(kernel);
                }

                var spk = NewFile(directory, stem + ".bsp");
                sc.WriteEphemeris(spk, KernelWindow, KernelStep);
                Load(spk);
                var ck = NewFile(directory, stem + ".bc");
                sc.WriteOrientation(ck, KernelWindow, KernelStep);
                Load(ck);
                Kernel = new Spacecraft(sc.NaifId, sc.Name, Start, 1000.0, 3000.0, new Clock(sc.Name + "_CLK", 65536));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>The epochs of the discrete changes: the second record of each pair of CK records 1 µs apart.</summary>
        internal Time[] DiscreteChanges()
        {
            var records = Spacecraft.Frame.CkRecords(KernelWindow, KernelStep);
            var changes = new List<Time>();
            for (int i = 1; i < records.Length; i++)
            {
                if ((records[i].Epoch - records[i - 1].Epoch).TotalSeconds <= 1.5e-6)
                {
                    changes.Add(records[i].Epoch);
                }
            }

            return changes.ToArray();
        }

        /// <summary>Every 2.5 s (the outputs and between them), and about each entry of the record: -1 ms, -2 µs, -0.5 µs,
        /// +0.5 µs, +1 ms, and the entry itself.</summary>
        internal List<Time> ReadEpochs(IReadOnlyList<SpacecraftFrame.AttitudeNode> record)
        {
            // In the scale of the window of the kernels, the labels of the entries: a set of instants keeps the first of two
            // labels of one tick of TAI, which may lie a fraction of a tick from the other
            var start = KernelWindow.StartDate;
            var end = KernelWindow.EndDate;
            var epochs = new SortedSet<Time>();
            // The window of the kernels about the Earth is in TT, whose hour from the TDB start ends a fraction of a
            // microsecond past the TDB end: the reads stop at the end
            for (double s = 0.0; s <= Length; s += 2.5)
            {
                var t = start.AddSeconds(s);
                epochs.Add(t <= end ? t : end);
            }

            foreach (var entry in record)
            {
                foreach (var offset in new[] { -1e-3, -2e-6, -0.5e-6, 0.0, 0.5e-6, 1e-3 })
                {
                    var t = entry.Epoch.AddSeconds(offset);
                    if (t >= start && t <= end)
                    {
                        epochs.Add(t);
                    }
                }
            }

            return epochs.ToList();
        }

        /// <summary>The position and the velocity of the spacecraft relative to the Earth in ICRF: the solution of the
        /// propagation rotated from its frame by <c>pxform</c>; in SSB mode, where the solution is relative to the Sun, less
        /// the state of the Earth relative to the Sun of <c>spkezr</c> on the planetary ephemeris (not the SPK the library
        /// wrote).</summary>
        internal (Vector3 Position, Vector3 Velocity) StateAt(Time t)
        {
            var (position, velocity) = Solution.InterpolateAt(t);
            if (InitialFrame != Frame.ICRF)
            {
                var q = SpiceApi.Instance.TransformFrame(t, InitialFrame, Frame.ICRF).Rotation;
                position = position.Rotate(q);
                velocity = velocity.Rotate(q);
            }

            if (Ssb)
            {
                var earth = SpiceApi.Instance.ReadEphemeris(t, 10, 399, Frame.ICRF, Aberration.None);
                position -= earth.Position;
                velocity -= earth.Velocity;
            }

            return (position, velocity);
        }

        // The geometric position of a body relative to the Earth in ICRF (spkezr)
        private Vector3 FromEarth(CelestialBody body, Time t) => SpiceApi.Instance.ReadEphemeris(t, 399, body.NaifId, Frame.ICRF, Aberration.None).Position;

        /// <summary>The event of the impulse, tc: the base of the segment that follows it in the solution.</summary>
        internal Time ImpulseEpoch => Solution.Segments[1].BaseEpoch;

        /// <summary>The burn duration of the impulse by the rocket equation (<see cref="TimelineRules.BurnDuration"/>): from
        /// the 2 000 kg of the case (1 000 dry, 1 000 of fuel), Isp 300 s, 10 kg/s.</summary>
        internal double BurnDuration => TimelineRules.BurnDuration(2000.0, Impulse.DeltaV.Magnitude(), 300.0, 10.0);

        private Time? _change;

        /// <summary>The lead of the centroid of the impulse's burn, by quadrature (<see cref="TimelineRules.ThrustLead"/>,
        /// #335).</summary>
        internal double ThrustLead => TimelineRules.ThrustLead(Impulse.DeltaV.Magnitude(), 300.0);

        /// <summary>The opening of the impulse's thrust window by the rules (<see cref="TimelineRules"/>), tc − f dt in TT
        /// seconds about the Earth, TDB in SSB mode: the impulse's attitude from there (#539, #547).</summary>
        internal Time Change => _change ??= TimelineRules.ThrustStart(ImpulseEpoch, BurnDuration, ThrustLead, !Ssb);

        private Time? _triadStart;

        /// <summary>The activation of the TRIAD chained after the impulse by the rules, or the resumption of the law before
        /// it when none is chained: the end of the impulse's maneuver window, tc − f dt + max(0, dt).</summary>
        internal Time TriadStart => _triadStart ??= TimelineRules.ManeuverEnd(ImpulseEpoch, BurnDuration, ThrustLead, 0.0, !Ssb);

        /// <summary>The epochs of the changes of the case by the rules, in the order of the record: the opening of the
        /// thrust window, then the TRIAD's activation; none without an impulse.</summary>
        internal Time[] RuleChanges() => Law switch
        {
            "ImpulseAlone" => [Change],
            "ImpulseTriad" or "NadirImpulseTriad" or "ImpulseLvlhAxes" or "ImpulseProgradeSunAxes" or "LvlhImpulseAxes" => [Change, TriadStart],
            _ => []
        };

        // Within the bound of the rules of a change, the attitude is either side of it at the resolution of the rules
        private bool AtRuleChange(Time t) => RuleChanges().Any(c => System.Math.Abs((t - c).TotalSeconds) <= TimelineRules.RuleBound);

        /// <summary>The closed form of the attitude at <paramref name="t"/> (a map of vectors from the spacecraft frame to
        /// ICRF) and whether it is a continuous law, by the attitude timeline of #539: a law in force from its activation to
        /// the next one, the impulse's attitude from the opening of its thrust window to the end of its maneuver window, the
        /// epochs of the rules (<see cref="Change"/>, <see cref="TriadStart"/>); null within
        /// <see cref="TimelineRules.RuleBound"/> of one of them, where the rules do not resolve the side.</summary>
        /// <remarks>The instrument pointing at the Moon is given <c>Aberration.None</c>, its geometric direction (its default
        /// light-time direction, #549, is checked against <c>spkcvo_c</c> in
        /// <see cref="Maneuvers.InstrumentPointingAttitudeTests"/>).</remarks>
        internal (Func<Vector3, Vector3> Law, bool Continuous) LawAt(Time t)
        {
            switch (Law)
            {
                case "Custom":
                    return (null, false);
                case "None":
                    return (v => v, false);
                case "Nadir":
                case "Prograde":
                case "InstrumentTriad":
                case "InstrumentPointing":
                case "LvlhAxes":
                case "ProgradeSunAxes":
                    return (ContinuousLaw(t), true);
                case "ImpulseLvlhAxes":
                case "ImpulseProgradeSunAxes":
                    // As "ImpulseTriad", the impulse's attitude on the spacecraft's own front (Maneuver.GetBodyAxis)
                    if (AtRuleChange(t)) return (null, false);
                    if (t < Change) return (v => v, false);
                    return t < TriadStart ? (MinimalRotation(Spacecraft.BodyFront, ImpulseInIcrf()), false) : (ContinuousLaw(t), true);
                case "LvlhImpulseAxes":
                    // The LVLH on the spacecraft's axes, the impulse's attitude on its own front over the thrust and maneuver
                    // windows, then the LVLH resumed at the end of the maneuver window (TriadStart, the same rule)
                    if (AtRuleChange(t)) return (null, false);
                    if (t < Change) return (ContinuousLaw(t), true);
                    return t < TriadStart ? (MinimalRotation(Spacecraft.BodyFront, ImpulseInIcrf()), false) : (ContinuousLaw(t), true);
                case "ImpulseAlone":
                    if (AtRuleChange(t)) return (null, false);
                    return t < Change ? (v => v, false) : (MinimalRotation(Spacecraft.Front, ImpulseInIcrf()), false);
                case "ImpulseTriad":
                    // The attitude timeline (#539): the identity, the impulse's attitude over its thrust and maneuver
                    // windows, then the TRIAD law, recomputed at every epoch
                    if (AtRuleChange(t)) return (null, false);
                    if (t < Change) return (v => v, false);
                    return t < TriadStart ? (MinimalRotation(Spacecraft.Front, ImpulseInIcrf()), false) : (ContinuousLaw(t), true);
                case "NadirImpulseTriad":
                    if (AtRuleChange(t)) return (null, false);
                    if (t < Change) return (ContinuousLaw(t), true);
                    return t < TriadStart ? (MinimalRotation(Spacecraft.Front, ImpulseInIcrf()), false) : (ContinuousLaw(t), true);
                default:
                    throw new ArgumentException(Law);
            }
        }

        // The closed form of the continuous law of the case at t, null for a case without one
        private Func<Vector3, Vector3> ContinuousLaw(Time t)
        {
            switch (Law)
            {
                case "ImpulseTriad" or "NadirImpulseTriad" when t >= TriadStart:
                {
                    // The TRIAD chained after the impulse: the front to the Earth, the up axis toward the Sun
                    var r = StateAt(t).Position;
                    return Triad(Spacecraft.Front, Spacecraft.Up, r.Inverse(), FromEarth(Sun, t) - r);
                }
                case "LvlhAxes":
                case "LvlhImpulseAxes":
                case "ImpulseLvlhAxes" when t >= TriadStart:
                {
                    // LVLH on the spacecraft's axes: its down axis to nadir, its front toward the velocity
                    var (r, v) = StateAt(t);
                    return Triad(Spacecraft.BodyDown, Spacecraft.BodyFront, r.Inverse(), v);
                }
                case "ProgradeSunAxes":
                case "ImpulseProgradeSunAxes" when t >= TriadStart:
                {
                    // Prograde with Sun tracking on the spacecraft's axes: its front to the velocity, its up axis toward the
                    // geometric Sun
                    var (r, v) = StateAt(t);
                    return Triad(Spacecraft.BodyFront, Spacecraft.BodyUp, v, FromEarth(Sun, t) - r);
                }
                case "Nadir":
                case "NadirImpulseTriad":
                    return MinimalRotation(Spacecraft.Front, StateAt(t).Position.Inverse());
                case "Prograde":
                    return MinimalRotation(Spacecraft.Front, StateAt(t).Velocity);
                case "InstrumentTriad":
                {
                    var r = StateAt(t).Position;
                    var (b1, b2) = InstrumentAxesInSpacecraft();
                    return Triad(b1, b2, r.Inverse(), FromEarth(Sun, t) - r);
                }
                case "InstrumentPointing":
                {
                    // The geometric direction of the Moon, the correction the maneuver is given (above)
                    var (b1, _) = InstrumentAxesInSpacecraft();
                    return MinimalRotation(b1, FromEarth(Moon, t) - StateAt(t).Position);
                }
                default:
                    return null;
            }
        }

        /// <summary>The span of the difference of <see cref="LawRateAt"/>, s.</summary>
        internal const double LawRateSpan = 0.1;

        /// <summary>The angular velocity of the continuous law at <paramref name="t"/> in the convention of the frames (ICRF
        /// relative to the spacecraft, in the spacecraft frame, -Lᵀω): the rotation of its closed form from t - 0.05 s to
        /// t + 0.05 s over that time, the span cut at the window, before the change of a nadir followed by an impulse and
        /// after the activation of the TRIAD chained after the impulse (one-sided there: its error is the angular
        /// acceleration times half the cut, below 1e-7 rad/s).</summary>
        internal Vector3 LawRateAt(Time t)
        {
            double before = System.Math.Min(LawRateSpan / 2.0, (t - Start).TotalSeconds);
            double after = System.Math.Min(LawRateSpan / 2.0, (Start.AddSeconds(Length) - t).TotalSeconds);
            if (Law is "NadirImpulseTriad" or "LvlhImpulseAxes" && t < Change)
            {
                after = System.Math.Min(after, (Change - t).TotalSeconds - 1e-6);
            }

            if (Law is "ImpulseTriad" or "NadirImpulseTriad" or "ImpulseLvlhAxes" or "ImpulseProgradeSunAxes" or "LvlhImpulseAxes" && t >= TriadStart)
            {
                before = System.Math.Min(before, (t - TriadStart).TotalSeconds);
            }

            var t0 = t.AddSeconds(-before);
            var t1 = t.AddSeconds(after);
            var l0 = ContinuousLaw(t0);
            var l1 = ContinuousLaw(t1);
            var l = ContinuousLaw(t);
            // L1 L0ᵀ, the rotation over the span, in ICRF
            var w = RotationVector(v => l1(Transpose(l0, v))) / (t1 - t0).TotalSeconds;
            return Transpose(l, w).Inverse();
        }

        // The delta-V of the impulse, in the frame of the propagation, rotated to ICRF by pxform
        private Vector3 ImpulseInIcrf() =>
            InitialFrame == Frame.ICRF ? Impulse.DeltaV : Impulse.DeltaV.Rotate(SpiceApi.Instance.TransformFrame(Change, InitialFrame, Frame.ICRF).Rotation);

        private (Vector3, Vector3)? _axes;

        // The boresight and the reference vector of the first instrument in the spacecraft frame: pxform(instrument, SC) on
        // the frame kernels the library writes, applied to the vectors of its kernel
        private (Vector3, Vector3) InstrumentAxesInSpacecraft()
        {
            if (_axes == null)
            {
                var instrument = Spacecraft.Instruments.First();
                var q = SpiceApi.Instance.TransformFrame(Start, new Frame(Spacecraft.Name.ToUpper() + "_" + instrument.Name.ToUpper()), Spacecraft.Frame).Rotation;
                _axes = (instrument.Boresight.Rotate(q), instrument.RefVector.Rotate(q));
            }

            return _axes.Value;
        }

        public void Dispose()
        {
            // The last loaded first, each once
            for (int i = _kernels.Count - 1; i >= 0; i--)
            {
                SpiceApi.Instance.UnloadKernels(_kernels[i]);
            }

            _kernels.Clear();
        }
    }
}
