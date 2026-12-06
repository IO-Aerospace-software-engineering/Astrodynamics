// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// A LEO propagated in SSB mode, about the Sun with the Earth and the Moon as third bodies (#576, #544, #389): Battin's
/// 1 + q put a noise of about 1e-6 m/s² on the Earth's attraction, so RK7(8)'s step control followed the noise (tens of
/// thousands of steps for an hour), its step sequence changed with the last bits of its inputs, it did not finish at
/// 1e-12, and a start from ECLIPJ2000 or GALACTIC ended decimetres from its ICRF twin. The case of #544: a = 6 778 km,
/// e = 0.001, i = 51.6°, 2024-03-01 12:00 TDB, 1 h, outputs every 10 s. With the direct difference the steps still met
/// a floor below 1e-10 (49, 523 and 5 210 steps at 1e-10, 1e-11 and 1e-12): the forces read the Earth at the stage epochs
/// rounded to the tick (100 ns) and the caches interpolated in TDB seconds from J2000 as a double (ulp 1.2e-7 s),
/// millimetres of the Earth's motion about the Sun between the stages of a step. Since #389 they read it at the exact
/// time of the stage (internal <c>StageTime</c>): 20 and 136 steps at 1e-10 and 1e-12 for this orbit and epoch. Since #904
/// the error of the state is measured relative to the Earth, which dominates it, so the floor of a heliocentric component
/// near zero is gone too (an equatorial LEO; <c>SsbErrorNormTests</c>).
/// </summary>
public class SsbModeThirdBodyTests
{
    private static readonly TimeSystem.Time Start = new(new DateTime(2024, 3, 1, 12, 0, 0), TimeScale.TDB);
    private static readonly Window Window = new(Start, Start.AddSeconds(3600.0));
    private static readonly TimeSpan Output = TimeSpan.FromSeconds(10.0);
    private readonly ITestOutputHelper _output;

    public SsbModeThirdBodyTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static CelestialItem[] Bodies() =>
        new CelestialItem[] { new CelestialBody(399), new CelestialBody(301), new CelestialBody(10) };

    // The geocentric LEO of #544, relative to the solar system barycentre, in the given frame
    private static StateVector SsbState(Frames.Frame frame)
    {
        var earth = new CelestialBody(399);
        var geocentric = new KeplerianElements(6778137.0, 0.001, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.3, 0.7,
            1.1, earth, Start, Frames.Frame.ICRF).ToStateVector();
        var ssb = geocentric.RelativeTo(Barycenters.SolarSystemBarycenter, Aberration.None).ToStateVector();
        return frame == Frames.Frame.ICRF ? ssb : ssb.ToFrame(frame).ToStateVector();
    }

    private static Spacecraft NewSpacecraft(StateVector orbit, int naifId) =>
        new(naifId, "SSBTB" + -naifId, 1000.0, orbit, 3000.0, new Clock("ssbtb" + -naifId, 65536));

    // The final position relative to the Sun in ICRF
    private static IO.Astrodynamics.Math.Vector3 FinalPosition(PropagationSolution solution, Frames.Frame frame)
    {
        var (position, velocity) = solution.InterpolateAt(Window.EndDate);
        var state = new StateVector(position, velocity, Stars.SunBody, Window.EndDate, frame);
        return frame == Frames.Frame.ICRF ? position : state.ToFrame(Frames.Frame.ICRF).ToStateVector().Position;
    }

    private static int Steps(PropagationSolution solution) => solution.Segments.Sum(s => s.Steps.Count);

    /// <summary>
    /// RK7(8) at 1e-10 takes steps of the order of those relative to the Earth (23 there), not tens of thousands, and
    /// about as many when the tolerance moves by one ulp: the step control no longer follows Battin's noise of 1e-6 m/s².
    /// </summary>
    /// <remarks>Measured on a85098d (Linux x64, Release, 2026-11-17): 21 363 steps, 21 317 one ulp looser, the final
    /// positions 8.8e-2 m apart. With the direct difference of #576 (CI run 44225490669): 49 and 47 steps, 5.632e-3 m
    /// apart, on Linux x64 and Windows x64; 46 and 41 steps, 2.636e-3 m apart, on macOS arm64; the step control still met
    /// a floor of about 1e-8 m/s² on the Earth's attraction, the epoch at which the third bodies were read rounded to the
    /// tick (100 ns) and to the double of TDB seconds from J2000 (1.2e-7 s near 7.6e8 s), millimetres of the Earth's
    /// position at 30 km/s, and draws one ulp apart took 38 to 62 steps, two consecutive draws up to 20 steps apart. With
    /// the bodies read at the exact time of the stage (#389): 20 and 20 steps, 3.243e-4 m apart, on Linux x64; draws one
    /// ulp apart on Linux x64 (the tolerance moved by 1 to 30 ulps, or the start by 1 to 30 ulps) take 20 to 21 steps, two
    /// consecutive draws at most 1 step apart. Thresholds twice the worst of the three platforms (CI of #389).</remarks>
    [Fact]
    public void Rk78_StepsFollowTheDynamics_NotTheRounding()
    {
        // Arrange
        var bodies = Bodies();
        const double tolerance = 1e-10;

        // Act
        var first = NewSpacecraft(SsbState(Frames.Frame.ICRF), -5761)
            .Propagate(Window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = tolerance, RelativeTolerance = tolerance }, OutputStep = Output, ThirdBodies = bodies, CovariancePropagation = CovariancePropagationOptions.None });
        double nudged = System.Math.BitIncrement(tolerance);
        var second = NewSpacecraft(SsbState(Frames.Frame.ICRF), -5762)
            .Propagate(Window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = nudged, RelativeTolerance = nudged }, OutputStep = Output, ThirdBodies = bodies, CovariancePropagation = CovariancePropagationOptions.None });

        // Assert
        int steps = Steps(first);
        int stepsNudged = Steps(second);
        double apart = (FinalPosition(first, Frames.Frame.ICRF) - FinalPosition(second, Frames.Frame.ICRF)).Magnitude();
        _output.WriteLine($"MEASURE RK7(8) 1e-10 in SSB mode: {steps} steps, {stepsNudged} one ulp looser, final positions {apart:E3} m apart");
        Assert.True(steps <= Rk78StepBudget, $"{steps} steps");
        Assert.True(System.Math.Abs(steps - stepsNudged) <= NudgedStepDifference, $"{steps} and {stepsNudged} steps");
        Assert.True(apart < NudgedApart, $"{apart:E3} m");
    }

    /// <summary>Twice the worst count, 20 on Linux x64, Windows x64 and macOS arm64 (CI of #902); 49 before #389 (CI run 44225490669).</summary>
    private const int Rk78StepBudget = 40;

    /// <summary>Twice the worst difference of two consecutive draws one ulp apart, 0 steps on the three platforms (CI of #902), the budget kept at 2; 20
    /// before #389, the floor of the tick (decided by S. Guillet, 2026-11-18, for that floor).</summary>
    private const int NudgedStepDifference = 2;

    /// <summary>Twice the worst distance, 3.243e-4 m on Linux x64 and Windows x64 (0 on macOS arm64; CI of #902), rounded up; 5.632e-3 m before #389 (CI
    /// run 44225490669).</summary>
    private const double NudgedApart = 6.5e-4;

    /// <summary>
    /// RK7(8) at 1e-12 in SSB mode finishes (#389, #544: it did not finish in minutes in the attitude tests, hence their
    /// tolerance of 1e-9 in SSB mode, 1e-10 since #752, below which the steps follow a noise floor, tenfold per decade);
    /// measured on a85098d (Linux x64, Release, 2026-11-17): 2 093 091 steps for the hour; with the direct difference 5 210
    /// on Linux x64, 5 216 on Windows x64 and 5 172 on macOS arm64 (CI run 44225490669); with the bodies read at the exact
    /// time of the stage (#389) 136 on Linux x64.
    /// </summary>
    [Fact]
    public void Rk78_AtOneEMinus12_Finishes()
    {
        // Act
        var solution = NewSpacecraft(SsbState(Frames.Frame.ICRF), -5771)
            .Propagate(Window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, OutputStep = Output, ThirdBodies = Bodies(), CovariancePropagation = CovariancePropagationOptions.None });

        // Assert
        int steps = Steps(solution);
        _output.WriteLine($"MEASURE RK7(8) 1e-12 in SSB mode: {steps} steps");
        Assert.True(steps <= Rk78StepBudgetAt1e12, $"{steps} steps");
    }

    /// <summary>Twice the worst count, 136 on Linux x64 and Windows x64, 127 on macOS arm64 (CI of #902); 5 216 on Windows x64 before #389.</summary>
    private const int Rk78StepBudgetAt1e12 = 272;

    /// <summary>
    /// The same state given in ECLIPJ2000 and in GALACTIC ends where its ICRF twin ends, to the integration error:
    /// 0.07 to 0.56 m apart after 1 h before the fix (#544), the noise of the Earth's attraction depending on the rounding
    /// of the coordinates.
    /// </summary>
    [Theory]
    [InlineData("ECLIPJ2000", "VV")]
    [InlineData("GALACTIC", "VV")]
    [InlineData("ECLIPJ2000", "RK")]
    [InlineData("GALACTIC", "RK")]
    public void FrameTwins_EndTogether(string frameName, string integrator)
    {
        // Arrange
        var frame = frameName == "ECLIPJ2000" ? Frames.Frame.ECLIPJ2000 : Frames.Frame.GALACTIC;
        int id = frameName == "ECLIPJ2000" ? -5763 : -5765;
        if (integrator == "RK") id -= 10;

        PropagationSolution Propagate(Frames.Frame f, int naifId) => integrator == "VV"
            ? NewSpacecraft(SsbState(f), naifId).Propagate(Window, new PropagationOptions { Integrator = new VVIntegratorOptions { Step = Output }, OutputStep = Output, ThirdBodies = Bodies() })
            : NewSpacecraft(SsbState(f), naifId).Propagate(Window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10 }, OutputStep = Output, ThirdBodies = Bodies(), CovariancePropagation = CovariancePropagationOptions.None });

        // Act
        var twin = Propagate(frame, id);
        var reference = Propagate(Frames.Frame.ICRF, id - 1);

        // Assert
        double apart = (FinalPosition(twin, frame) - FinalPosition(reference, Frames.Frame.ICRF)).Magnitude();
        _output.WriteLine($"MEASURE {frameName} {integrator}: {apart:E3} m from the ICRF twin after 1 h ({Steps(twin)} and {Steps(reference)} steps)");
        Assert.True(apart < (integrator == "VV" ? TwinApartVelocityVerlet : TwinApartRk78), $"{apart:E3} m");
    }

    /// <summary>Twice the worst with the fix, 6.187e-4 m (GALACTIC) on Linux x64, Windows x64 and macOS arm64 alike (CI run
    /// 44225490669; 1.14 m on a85098d), rounded up.</summary>
    private const double TwinApartVelocityVerlet = 1.3e-3;

    /// <summary>Twice the worst, 1.779e-3 m on macOS arm64 (ECLIPJ2000, 24 and 20 steps; 1.419e-3 m, 23 and 20 steps, on Linux x64 and
    /// Windows x64; CI of #902), rounded up: the
    /// integration error at 1e-10 of two step sequences. Before #389, 2.029e-2 m on macOS arm64 (421 and 46 steps; CI run
    /// 44225490669), the ecliptic twin's z, of geocentric size, tightening the relative error control onto the floor of the
    /// tick.</summary>
    private const double TwinApartRk78 = 3.6e-3;
}
