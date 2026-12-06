// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators.Variational;

/// <summary>
/// The error norms of RK7(8) where a third body dominates the motion (#904, design PR #919, decided by S. Guillet,
/// 2026-12-05): an hour of LEO in SSB mode whose state sits near a coordinate plane, the equatorial LEO of #904 (6 800 km
/// along x, 7 700 m/s along y about the Earth) on three dates and an orbit of 0.9 rad starting at its node, with the
/// Earth, the Moon and the Sun as bodies.
/// </summary>
/// <remarks>
/// <para>
/// Without <see cref="CovariancePropagationOptions.IncludeInStepControl"/>, the per-component norm of the state measured a
/// heliocentric velocity component near zero (vz near a solstice, vx near an equinox) against atol alone, while its error
/// estimate carried the rounding of the heliocentric coordinates through the Earth's gravity gradient: 157, 1 686 and
/// 17 097 steps at 1e-10 to 1e-12 on 2024-06-21. The state's error is now measured by the magnitudes of its position and
/// velocity relative to the Earth, the body that dominates it. With the option, an entry of Φ the geometry held at zero
/// at a segment start (Φ_vz,x of an equatorial orbit) was measured against atol alone and collapsed the step; each entry
/// is now measured against its 3×3 block.
/// </para>
/// <para>
/// The reference is the same SSB dynamics by fixed RK7(8) steps of 30 s, which no error norm controls. In SSB mode a
/// trajectory does not converge below a few millimetres per hour (fixed steps from 60 s to 6 s scatter by 0.6 to 6.7 mm
/// against about 1e-7 m about the Earth, the rounding of the heliocentric state, measured for the design): the bound of
/// the end state is at that floor, not at the tolerance. Φ is compared with the fixed-step Φ, itself resolved to about
/// 1e-10 to 6e-10 (printed against 20 s). The geocentric twin is no reference: its dynamics differ from SSB mode's by the
/// planets the Earth's ephemeris holds and the spacecraft does not feel (0.14 to 0.88 m after the hour).
/// </para>
/// </remarks>
public class SsbErrorNormTests
{
    private readonly ITestOutputHelper _output;

    public SsbErrorNormTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static readonly double[] Tolerances = { 1e-9, 1e-10, 1e-11, 1e-12 };

    private static TimeSystem.Time At(int month, int day) =>
        new(new DateTime(2024, month, day, 12, 0, 0), TimeScale.TDB);

    private static StateVector Geocentric(string name, TimeSystem.Time epoch) => name.StartsWith("node")
        ? new KeplerianElements(6778137.0, 0.001, 0.9, 0.3, 0.0, 0.0, new CelestialBody(399), epoch, Frames.Frame.ICRF)
            .ToStateVector()
        : new StateVector(new IO.Astrodynamics.Math.Vector3(6800000.0, 0.0, 0.0), new IO.Astrodynamics.Math.Vector3(0.0, 7700.0, 0.0), new CelestialBody(399),
            epoch, Frames.Frame.ICRF);

    // The cases, each an hour from its epoch
    public static TheoryData<string> Cases => new() { "equatorial-0301", "equatorial-0621", "equatorial-0921", "node-0301" };

    private static TimeSystem.Time Epoch(string name) => name switch
    {
        "equatorial-0301" or "node-0301" => At(3, 1),
        "equatorial-0621" => At(6, 21),
        _ => At(9, 21)
    };

    private static int _naif = -39100;

    private static PropagationSolution Run(string name, IntegratorOptions integrator, bool phi, bool inStepControl)
    {
        var epoch = Epoch(name);
        var orbit = Geocentric(name, epoch).RelativeTo(Barycenters.SolarSystemBarycenter, Aberration.None).ToStateVector();
        int id = System.Threading.Interlocked.Decrement(ref _naif);
        return new Spacecraft(id, "SSBEN" + -id, 1000.0, orbit, 3000.0, new Clock("ssben" + -id, 65536))
            .Propagate(new Window(epoch, epoch.AddSeconds(3600.0)), new PropagationOptions
            {
                Integrator = integrator, OutputStep = TimeSpan.FromSeconds(600.0),
                ThirdBodies = new CelestialItem[] { new CelestialBody(399), new CelestialBody(301), new CelestialBody(10) },
                CovariancePropagation = phi
                    ? new CovariancePropagationOptions
                    {
                        Mode = CovariancePropagationMode.StateTransitionOnly, IncludeInStepControl = inStepControl
                    }
                    : CovariancePropagationOptions.None
            });
    }

    private static RK78IntegratorOptions Adaptive(double tolerance) =>
        new() { AbsoluteTolerance = tolerance, RelativeTolerance = tolerance };

    private static PropagationSolution Fixed(string name, double seconds) =>
        Run(name, new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(seconds) }, true, false);

    private static int Steps(PropagationSolution solution) => solution.Segments.Sum(s => s.Steps.Count);

    private static TimeSystem.Time End(string name) => Epoch(name).AddSeconds(3600.0);

    private static double EndDistance(PropagationSolution a, PropagationSolution b, string name) =>
        (a.InterpolateAt(End(name)).position - b.InterpolateAt(End(name)).position).Magnitude();

    // The largest difference of two Φ, each 3×3 block relative to the largest entry of that block of the reference
    private static double PhiDifference(IO.Astrodynamics.Math.Matrix phi, IO.Astrodynamics.Math.Matrix reference)
    {
        double worst = 0.0;
        for (int r0 = 0; r0 < 6; r0 += 3)
        for (int c0 = 0; c0 < 6; c0 += 3)
        {
            double max = 0.0, error = 0.0;
            for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                max = System.Math.Max(max, System.Math.Abs(reference[r0 + i, c0 + j]));
                error = System.Math.Max(error, System.Math.Abs(phi[r0 + i, c0 + j] - reference[r0 + i, c0 + j]));
            }

            worst = System.Math.Max(worst, error / max);
        }

        return worst;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void WithoutTheOption_TheStateHasNoFloor(string name)
    {
        // Arrange
        var reference = Fixed(name, 30.0);
        _output.WriteLine($"MEASURE #904 {name} reference: fixed 30 s against 20 s, end {EndDistance(reference, Fixed(name, 20.0), name):E3} m");

        for (int i = 0; i < Tolerances.Length; i++)
        {
            // Act
            var solution = Run(name, Adaptive(Tolerances[i]), false, false);

            // Assert
            int steps = Steps(solution);
            double distance = EndDistance(solution, reference, name);
            _output.WriteLine($"MEASURE #904 {name} without the option, {Tolerances[i]:E0}: {steps} steps, end {distance:E3} m from the fixed steps");
            Assert.True(steps <= StepsWithoutTheOption(name)[i], $"{steps} steps at {Tolerances[i]:E0}");
            Assert.True(distance < EndBound, $"{distance:E3} m at {Tolerances[i]:E0}");
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void WithTheOption_TheStepDoesNotCollapse(string name)
    {
        // Arrange
        var reference = Fixed(name, 30.0).GetStateTransitionMatrix(End(name));
        _output.WriteLine($"MEASURE #904 {name} reference: Φ of fixed 30 s against 20 s {PhiDifference(reference, Fixed(name, 20.0).GetStateTransitionMatrix(End(name))):E3}");

        for (int i = 0; i < Tolerances.Length; i++)
        {
            // Act
            var solution = Run(name, Adaptive(Tolerances[i]), true, true);

            // Assert
            int steps = Steps(solution);
            double phi = PhiDifference(solution.GetStateTransitionMatrix(End(name)), reference);
            _output.WriteLine($"MEASURE #904 {name} with the option, {Tolerances[i]:E0}: {steps} steps, Φ {phi:E3} from the fixed steps");
            Assert.True(steps <= StepsWithTheOption(name)[i], $"{steps} steps at {Tolerances[i]:E0}");
            Assert.True(phi < (i < 3 ? PhiBound : PhiBound12), $"Φ {phi:E3} at {Tolerances[i]:E0}");
        }
    }

    // Twice the worst over Linux x64, Windows x64 and macOS arm64 (CI run 47631111926 at 1a65dff, 2026-12-06): equatorial
    // 03-01 16, 20, 32, 193 steps on the three; 06-21 16, 21, 31, 185 (Linux, Windows), 182 at 1e-12 (macOS) (before
    // #904: 28, 157, 1 686, 17 097); 09-21 16, 21, 30, 149 (before: 17, 22, 50, 1 596); node 17, 21, 32, 215 (Linux,
    // macOS), 213 at 1e-12 (Windows)
    private static int[] StepsWithoutTheOption(string name) => name switch
    {
        "equatorial-0301" => new[] { 32, 40, 64, 386 },
        "equatorial-0621" => new[] { 32, 42, 62, 370 },
        "equatorial-0921" => new[] { 32, 42, 60, 298 },
        _ => new[] { 34, 42, 64, 430 }
    };

    // Twice the worst over the three platforms (CI run 47631111926): equatorial 03-01 21, 26, 56 steps on the three, at
    // 1e-12 1 992 (Linux), 1 927 (Windows), 1 965 (macOS); 06-21 21, 27, 55, then 1 389, 1 389, 1 381; 09-21 21, 27, 54,
    // then 574, 574, 578 (before #904 a collapse on the three dates, but 51 110 steps at 1e-9 on 09-21); node 21, 27, then
    // 122, 97, 97 at 1e-11 and 1 897, 1 897, 1 870 at 1e-12 (before: 27, 50, then a collapse)
    private static int[] StepsWithTheOption(string name) => name switch
    {
        "equatorial-0301" => new[] { 42, 52, 112, 3984 },
        "equatorial-0621" => new[] { 42, 54, 110, 2778 },
        "equatorial-0921" => new[] { 42, 54, 108, 1156 },
        _ => new[] { 42, 54, 244, 3794 }
    };

    // The end state against the fixed steps, at the floor of SSB mode: twice the worst over the three platforms (CI run
    // 47631111926); 3.3e-4 to 4.6e-3 m on each (the fixed steps of 30 s against 20 s 2.2e-4 to 2.4e-3 m)
    private const double EndBound = 9.2e-3;

    // Φ against the fixed-step Φ, relative per 3×3 block: twice the worst over the three platforms (CI run 47631111926),
    // and not below the resolution of the fixed-step Φ (30 s against 20 s: 7.5e-11 to 6.4e-10); 9.7e-11 to 7.0e-10 at
    // 1e-9 to 1e-11 on each; at 1e-12, where the step control of Φ follows the rounding of the heliocentric position,
    // 6.0e-10 to 3.9e-9 (Linux), 6.0e-10 to 3.9e-9 (Windows), 5.4e-10 to 9.8e-9 (macOS, 03-01)
    private const double PhiBound = 1.4e-9;
    private const double PhiBound12 = 2.0e-8;
}
