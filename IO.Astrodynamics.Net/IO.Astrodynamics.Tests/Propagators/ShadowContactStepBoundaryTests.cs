// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// The adaptive RK7(8) ends a step at each shadow contact (#445): the zeros of the switching functions of the solar
/// radiation pressure, c − (a + b) and c − |a − b| per occulting body, so that no step holds a contact, where the shadow
/// fraction grows as δ^{3/2} and the error estimate of a step across it misses its error.
/// </summary>
/// <remarks>
/// The case is the LEO of the golden <c>rk78_leo_drag_srp</c> (400 km, 51.6°, EGM2008 10×10, the Moon, NRLMSISE-00
/// nominal, A/m 0.1 m²/kg, Cr 1.5, 3 h from 2021-03-20 12:00 TDB, two passages of the Earth's shadow, eight contacts).
/// Before #445 its error at 1e-11 against 1e-14 ranged from 0.26 to 40 mm over the 12 initial steps of
/// <see cref="InitialSteps"/>, which change the step placement and nothing else (Linux, 2026-12-04; PR #899).
/// </remarks>
public class ShadowContactStepBoundaryTests
{
    private static readonly TimeSystem.Time Start = new(2021, 3, 20, 12, 0, 0, TimeScale.TDB);
    private static readonly Window Window = new(Start, Start.AddHours(3.0));
    private static readonly double[] InitialSteps = [60.0, 20.0, 30.0, 37.0, 45.0, 53.0, 67.0, 75.0, 90.0, 105.0, 120.0, 150.0];

    private readonly ITestOutputHelper _output;

    public ShadowContactStepBoundaryTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static (Spacecraft Spacecraft, CelestialItem[] Bodies) NewLeo(int naifId)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10),
            new Nrlmsise00Model(SpaceWeather.Nominal));
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, Start);
        var orbit = new StateVector(new Vector3(6778137.0, 0.0, 0.0), new Vector3(0.0, 4751.0, 5993.0), earth, Start,
            Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(naifId, "SHADOW" + -naifId, 100.0, orbit, 1000.0,
            new Clock("shadow" + -naifId, 65536), 10.0, 2.2, null, 1.5);
        return (spacecraft, new CelestialItem[] { earth, moon });
    }

    private static PropagationSolution PropagateLeo(double tolerance, double initialStep, int naifId = -4451,
        TimeSpan? minStep = null)
    {
        var (spacecraft, bodies) = NewLeo(naifId);
        var integrator = new RK78IntegratorOptions
        {
            AbsoluteTolerance = tolerance, RelativeTolerance = tolerance,
            InitialStep = TimeSpan.FromTicks((long)System.Math.Round(initialStep * TimeSpan.TicksPerSecond))
        };
        if (minStep.HasValue)
            integrator = integrator with { MinStep = minStep.Value };

        return spacecraft.Propagate(Window, new PropagationOptions
        {
            Integrator = integrator, OutputStep = TimeSpan.FromSeconds(60.0), ThirdBodies = bodies,
            AtmosphericDrag = true, SolarRadiationPressure = true, CovariancePropagation = CovariancePropagationOptions.None
        });
    }

    private static double WorstPosition(PropagationSolution reference, PropagationSolution solution)
    {
        double worst = 0.0;
        for (int i = 0; i <= 180; i++)
        {
            var epoch = Start.AddSeconds(60.0 * i);
            worst = System.Math.Max(worst,
                (reference.GetStateVector(epoch).Position - solution.GetStateVector(epoch).Position).Magnitude());
        }

        return worst;
    }

    /// <summary>
    /// The error over the 12 step placements against 1e-14 is the tolerance's, whatever the placement: the worst within
    /// its bound and the worst within a small ratio of the best.
    /// </summary>
    /// <remarks>
    /// Bounds at twice the worst over Linux x64, Windows x64 and macOS arm64 (CI run 47344141327, 9db6f8f, 2026-12-04):
    /// at 1e-11 from 0.175 to 0.219 mm, 0.181 to 0.234 mm and 0.182 to 0.219 mm, ratios 1.25, 1.29 and 1.21 (before #445
    /// 0.26 to 40 mm on Linux, ratio 154); at 1e-9 from 1.48 to 1.98 cm, 1.48 to 2.00 cm and 1.48 to 2.06 cm, ratios 1.34,
    /// 1.35 and 1.39 (before, 3.0 cm to 0.72 m). The
    /// placements of the emulated boundary of the design, a restart at each contact, gave 0.14 to 0.25 mm and 1.2 to
    /// 2.6 cm. Bounds at 1e-11 and 1e-9 only, where SRP dominates; below, the drag's NRLMSISE-00 cutoffs (#413) leave a
    /// spread of their own of a few 1e-5 m.
    /// </remarks>
    [Theory]
    [InlineData(1e-11, 4.7e-4, 2.6)]
    [InlineData(1e-9, 4.2e-2, 2.8)]
    public void ErrorAcrossTheShadow_IsTheTolerancesWhateverTheStepPlacement(double tolerance, double worstBound,
        double ratioBound)
    {
        // Arrange
        var reference = PropagateLeo(1e-14, 60.0);

        // Act
        var errors = InitialSteps.Select(h0 => WorstPosition(reference, PropagateLeo(tolerance, h0))).ToArray();

        // Assert
        double worst = errors.Max();
        double best = errors.Min();
        _output.WriteLine(
            $"MEASURE #445 LEO 3 h, drag and SRP, {tolerance:E0} against 1e-14 over 12 placements: {best:E3} to {worst:E3} m, ratio {worst / best:F2}");
        Assert.True(worst <= worstBound, $"worst {worst:E3} m, bound {worstBound:E3} m");
        Assert.True(worst / best <= ratioBound, $"ratio {worst / best:F2}, bound {ratioBound}");
    }

    /// <summary>
    /// No accepted step holds a contact: the switching functions keep their sign over every step, from 1 ms after its
    /// start to 1 ms before its end (<see cref="RK78Integrator.ContactMarginSeconds"/>), at its ends and at nine points of
    /// its cubic Hermite; and each of the eight contacts of the window lies at an end of a step.
    /// </summary>
    [Theory]
    [InlineData(1e-9, 60.0)]
    [InlineData(1e-11, 60.0)]
    [InlineData(1e-11, 150.0)]
    [InlineData(1e-13, 37.0)]
    public void NoStepHoldsAContact(double tolerance, double initialStep)
    {
        // Arrange
        var (spacecraft, bodies) = NewLeo(-4452);
        var srp = new SolarRadiationPressure(spacecraft, bodies.OfType<CelestialBody>());

        // Act
        var solution = PropagateLeo(tolerance, initialStep);

        // Assert
        int contactEnds = CheckSteps(solution, srp, PropagationTimeArgument.Tt);
        _output.WriteLine($"MEASURE #445 {tolerance:E0}, initial step {initialStep} s: {solution.Segments.Sum(s => s.Steps.Count)} steps, {contactEnds} contacts at a step end");
        Assert.Equal(8, contactEnds);
    }

    /// <summary>
    /// In SSB mode (a LEO about the Sun with the Earth and the Moon listed, integrated over TDB seconds) the Earth's
    /// shadow ends the steps too.
    /// </summary>
    [Fact]
    public void SsbMode_NoStepHoldsAContact()
    {
        // Arrange
        var earth = new CelestialBody(399);
        var moon = new CelestialBody(301);
        var bodies = new CelestialItem[] { earth, moon, new CelestialBody(10) };
        var geocentric = new StateVector(new Vector3(6778137.0, 0.0, 0.0), new Vector3(0.0, 4751.0, 5993.0), earth,
            Start, Frames.Frame.ICRF);
        var ssb = geocentric.RelativeTo(Barycenters.SolarSystemBarycenter, Aberration.None).ToStateVector();
        var spacecraft = new Spacecraft(-4453, "SHADOWSSB", 100.0, ssb, 1000.0, new Clock("shadowssb", 65536), 10.0,
            2.2, null, 1.5);
        var srp = new SolarRadiationPressure(spacecraft, new[] { earth, moon });

        // Act
        var solution = spacecraft.Propagate(Window, new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10 },
            OutputStep = TimeSpan.FromSeconds(600.0), ThirdBodies = bodies, SolarRadiationPressure = true,
            CovariancePropagation = CovariancePropagationOptions.None
        });

        // Assert
        int contactEnds = CheckSteps(solution, srp, PropagationTimeArgument.Tdb);
        _output.WriteLine($"MEASURE #445 SSB mode, 1e-10: {solution.Segments.Sum(s => s.Steps.Count)} steps, {contactEnds} contacts at a step end");
        Assert.Equal(8, contactEnds);
    }

    // Checks that no step holds a zero of the switching functions away from its ends, and counts the contacts at the
    // ends of the steps: the switching functions whose sign differs between the two ends of a step (a step can end at
    // two contacts, one at each end: in SSB mode since #904 the umbra exit and the penumbra exit bound one 8 s step)
    private static int CheckSteps(PropagationSolution solution, ForceBase srp, PropagationTimeArgument timeArgument)
    {
        int count = srp.SwitchingFunctionCount;
        var state = new StateVector(Vector3.Zero, Vector3.Zero, solution.Observer, Start, solution.Frame);
        var values = new double[count];
        int contactEnds = 0;

        bool[] Signs(PropagationSegment segment, AcceptedStep step, double t)
        {
            var (position, _) = PropagationSegment.HermiteInterpolate(step, t);
            Propagator.Integrators.Integrator.UpdateStateVector(state, position, Vector3.Zero,
                timeArgument.EpochAt(segment.BaseEpoch, t));
            srp.EvaluateSwitchingFunctions(state, values);
            return values.Select(v => v > 0.0).ToArray();
        }

        foreach (var segment in solution.Segments)
        {
            foreach (var step in segment.Steps.Where(s => s.StepSizeSeconds > 2.0 * RK78Integrator.ContactMarginSeconds))
            {
                double t0 = step.CumulativeTime;
                double t1 = t0 + step.StepSizeSeconds;
                var inner = Signs(segment, step, t0 + RK78Integrator.ContactMarginSeconds);
                var samples = new List<double> { t1 - RK78Integrator.ContactMarginSeconds };
                for (int k = 1; k <= 9; k++)
                    samples.Add(t0 + step.StepSizeSeconds * k / 10.0);

                foreach (double t in samples)
                    Assert.Equal(inner, Signs(segment, step, t));

                var start = Signs(segment, step, t0);
                var end = Signs(segment, step, t1);
                contactEnds += start.Zip(end).Count(pair => pair.First != pair.Second);
            }
        }

        return contactEnds;
    }

    /// <summary>
    /// The fixed-step RK7(8) takes its fixed step across the shadow, as before #445.
    /// </summary>
    [Fact]
    public void FixedStep_IsNotCut()
    {
        // Arrange
        var (spacecraft, bodies) = NewLeo(-4454);

        // Act
        var solution = spacecraft.Propagate(Window, new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(30.0) },
            OutputStep = TimeSpan.FromSeconds(60.0), ThirdBodies = bodies, AtmosphericDrag = true,
            SolarRadiationPressure = true, CovariancePropagation = CovariancePropagationOptions.None
        });

        // Assert
        var steps = solution.Segments.SelectMany(s => s.Steps).ToArray();
        // Assert: 30 s each, the last the rest of the window's TT seconds
        Assert.Equal(360, steps.Length);
        Assert.All(steps.Take(359), step => Assert.Equal(30.0, step.StepSizeSeconds));
    }

    /// <summary>
    /// No cut makes a step shorter than the minimum step size: a contact nearer the start than it stays inside the step.
    /// </summary>
    [Fact]
    public void ACut_IsNeverShorterThanTheMinimumStep()
    {
        // Act
        var solution = PropagateLeo(1e-11, 60.0, -4455, TimeSpan.FromSeconds(5.0));

        // Assert: every step but the last at least 5 s
        var steps = solution.Segments.SelectMany(s => s.Steps).ToArray();
        Assert.All(steps.Take(steps.Length - 1), step => Assert.True(step.StepSizeSeconds >= 5.0 - 1e-9,
            $"a step of {step.StepSizeSeconds} s at {step.CumulativeTime} s"));
    }
}
