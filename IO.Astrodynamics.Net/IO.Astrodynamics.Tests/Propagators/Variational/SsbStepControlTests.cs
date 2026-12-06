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
/// Φ in the step control (<see cref="CovariancePropagationOptions.IncludeInStepControl"/>) where a third body dominates
/// the motion (#389): the LEO of #544 in SSB mode, about the Sun with the Earth, the Moon and the Sun as bodies, and a
/// 100 km lunar orbit propagated about the Earth. Before #389 the forces read the dominant body at the stage epochs
/// rounded to the tick, a relative jitter of its gravity gradient of about 6e-10 between the stages, which held the error
/// of Φ_vr above the tolerance whatever the step: in SSB mode 299 and 11 112 steps for the hour at 1e-9 and 1e-10, the
/// collapse guard of #420 at 1e-11 and 1e-12; the lunar orbit about the Earth stopped at 1e-11 and 1e-12. Since #904
/// (design PR #919, decided by S. Guillet, 2026-12-05) the error of a state the Earth (or the Moon) dominates is measured
/// relative to it, and each entry of Φ against its 3×3 block, which removed the floors of #389's figures.
/// </summary>
public class SsbStepControlTests
{
    private static readonly TimeSystem.Time Start = new(new DateTime(2024, 3, 1, 12, 0, 0), TimeScale.TDB);
    private static readonly Window Window = new(Start, Start.AddSeconds(3600.0));
    private readonly ITestOutputHelper _output;

    public SsbStepControlTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static CelestialItem[] Bodies() =>
        new CelestialItem[] { new CelestialBody(399), new CelestialBody(301), new CelestialBody(10) };

    private static StateVector Ssb()
    {
        var earth = new CelestialBody(399);
        var geocentric = new KeplerianElements(6778137.0, 0.001, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.3, 0.7,
            1.1, earth, Start, Frames.Frame.ICRF).ToStateVector();
        return geocentric.RelativeTo(Barycenters.SolarSystemBarycenter, Aberration.None).ToStateVector();
    }

    private static StateVector LunarAboutEarth()
    {
        var moon = new CelestialBody(301);
        return new KeplerianElements(1837400.0, 0.001, 1.5, 0.3, 0.7, 1.1, moon, Start, Frames.Frame.ICRF)
            .ToStateVector().RelativeTo(new CelestialBody(399), Aberration.None).ToStateVector();
    }

    private static PropagationSolution Run(StateVector orbit, int naifId, double tolerance, bool inStepControl) =>
        new Spacecraft(naifId, "SSBSC" + -naifId, 1000.0, orbit, 3000.0, new Clock("ssbsc" + -naifId, 65536))
            .Propagate(Window, new PropagationOptions
            {
                Integrator = new RK78IntegratorOptions { AbsoluteTolerance = tolerance, RelativeTolerance = tolerance },
                OutputStep = TimeSpan.FromSeconds(600.0), ThirdBodies = Bodies(),
                CovariancePropagation = new CovariancePropagationOptions
                {
                    Mode = CovariancePropagationMode.StateTransitionOnly, IncludeInStepControl = inStepControl
                }
            });

    private static int Steps(PropagationSolution solution) => solution.Segments.Sum(s => s.Steps.Count);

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

    /// <summary>
    /// SSB mode with the option completes at every tolerance for the inclined LEO of #544: 21, 28, 137 and 2 002 to 2 071
    /// steps from 1e-9 to 1e-12 over the three platforms (before #904 27, 55, 2 287 to 2 647 and 33 908 to 34 106; 27 and
    /// 34 about the Earth at 1e-9 and 1e-10); at 1e-12 the step control of Φ still follows the rounding of the
    /// heliocentric position (an ulp of 3.05e-5 m). Φ is checked against Φ of the same SSB propagation without the option
    /// at 1e-12, the same dynamics, which resolves Φ to 4.5e-10 to 1.1e-9 only over the three platforms (against 1e-13,
    /// itself 1 921 to 1 988 steps, printed): a bound below that
    /// resolution would measure the reference, so the bounds are not below twice it, and check that Φ agrees within it,
    /// not the integration error of Φ. The geocentric Φ is no reference here, SSB mode omitting the Sun's acceleration by
    /// the unlisted planets (the two runs end 0.39 m apart after the hour, their Φ 5e-8 apart). The equatorial orbits and
    /// the node of #904, which collapsed, are <see cref="SsbErrorNormTests"/>.
    /// </summary>
    [Fact]
    public void SsbMode_WithTheOption_CompletesAndGivesPhi()
    {
        // Arrange
        var reference = Run(Ssb(), -38961, 1e-12, false).GetStateTransitionMatrix(Window.EndDate);
        var tighter = Run(Ssb(), -38960, 1e-13, false);
        _output.WriteLine($"MEASURE reference: Φ at 1e-12 against 1e-13 without the option {PhiDifference(reference, tighter.GetStateTransitionMatrix(Window.EndDate)):E3} ({Steps(tighter)} steps at 1e-13)");

        foreach (var (tolerance, budget, phiBound, id) in new[]
                 {
                     (1e-9, SsbSteps9, SsbPhi9, -38962), (1e-10, SsbSteps10, SsbPhi10, -38963),
                     (1e-11, SsbSteps11, SsbPhi11, -38964), (1e-12, SsbSteps12, SsbPhi12, -38965)
                 })
        {
            // Act
            var solution = Run(Ssb(), id, tolerance, true);

            // Assert
            int steps = Steps(solution);
            double phi = PhiDifference(solution.GetStateTransitionMatrix(Window.EndDate), reference);
            _output.WriteLine($"MEASURE SSB mode with the option, {tolerance:E0}: {steps} steps, Φ {phi:E3} from Φ at 1e-12 without it");
            Assert.True(steps <= budget, $"{steps} steps at {tolerance:E0}");
            Assert.True(phi < phiBound, $"Φ {phi:E3} at {tolerance:E0}");
        }
    }

    // Twice the worst over Linux x64, Windows x64 and macOS arm64 (CI run 47631111926 at 1a65dff, 2026-12-06): 21, 28, 137
    // steps on the three, and 2 033 (Linux), 2 002 (Windows), 2 071 (macOS) at 1e-12
    private const int SsbSteps9 = 42;
    private const int SsbSteps10 = 56;
    private const int SsbSteps11 = 274;
    private const int SsbSteps12 = 4142;

    // Φ against Φ at 1e-12 without the option, relative per 3×3 block: twice the worst over the three platforms, and not
    // below twice the worst resolution of that reference, 1.09e-9 on Windows x64 (the floor of 1e-9 to 1e-11; CI run
    // 47631111926): Linux x64 4.0e-10, 1.3e-10, 9.2e-11, 2.8e-9 (reference 8.6e-10); Windows x64 4.0e-10, 1.3e-10,
    // 9.2e-11, 2.6e-9 (1.09e-9); macOS arm64 1.4e-10, 3.8e-10, 4.3e-10, 3.7e-9 (4.5e-10). The bounds of #902 at 1e-9 and
    // 1e-10, 3.0e-10 and 3.7e-10, lay below that resolution
    private const double SsbPhi9 = 2.2e-9;
    private const double SsbPhi10 = 2.2e-9;
    private const double SsbPhi11 = 2.2e-9;
    private const double SsbPhi12 = 7.5e-9;

    /// <summary>
    /// The lunar orbit propagated about the Earth with the option completes, its error measured relative to the Moon,
    /// which dominates it (#904): 17, 22, 27 and 36 steps from 1e-9 to 1e-12 on the three platforms; before #904 22, 28,
    /// 37 and 309 to 357
    /// (part of it the scale |r0| of the columns of Y about the Earth, which the design of #389 keeps, an entry of Y now
    /// measured against its block), and 22, 28, 37 and 48 for the same orbit propagated about the Moon.
    /// </summary>
    [Fact]
    public void LunarOrbitAboutTheEarth_WithTheOption_Completes()
    {
        foreach (var (tolerance, budget, id) in new[]
                 {
                     (1e-9, LunarSteps9, -38971), (1e-10, LunarSteps10, -38972), (1e-11, LunarSteps11, -38973),
                     (1e-12, LunarSteps12, -38974)
                 })
        {
            // Act
            int steps = Steps(Run(LunarAboutEarth(), id, tolerance, true));

            // Assert
            _output.WriteLine($"MEASURE lunar orbit about the Earth with the option, {tolerance:E0}: {steps} steps");
            Assert.True(steps <= budget, $"{steps} steps at {tolerance:E0}");
        }
    }

    // Twice the worst over the three platforms (CI run 47631111926): 17, 22, 27 and 36 steps on each
    private const int LunarSteps9 = 34;
    private const int LunarSteps10 = 44;
    private const int LunarSteps11 = 54;
    private const int LunarSteps12 = 72;
}
