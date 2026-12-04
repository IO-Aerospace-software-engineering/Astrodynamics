// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// One day of RK7(8) with SRP across the shadow passages (#445): the error against the same propagation at 1e-14 over
/// 8 step placements (the initial step of the controller), for the LEO of <see cref="ShadowContactStepBoundaryTests"/>
/// (SRP without drag, 64 contacts) and a GEO in eclipse season (the orbit of the golden <c>rk78_geo_moon_sun</c>, A/m
/// 0.01 m²/kg, 4 contacts). The figures of <c>docs/reference/integrators.md</c>.
/// </summary>
/// <remarks>
/// Before #445 (Linux x64, 2026-12-04, PR #899): LEO 1.9 to 8.6 m at 1e-9 and 1.2 cm to 0.85 m at 1e-11, GEO 2.7 to
/// 21.5 cm and 0.09 to 6.7 mm. Two 1e-14 references at different placements agree to 0.13 mm (LEO) and 1.2 µm (GEO).
/// Bounds at twice the worst measured on Linux, the CI's Validation platform.
/// </remarks>
[Trait("Category", "Validation")]
public class ShadowPassageOneDayTests
{
    private static readonly TimeSystem.Time Start = new(2021, 3, 20, 12, 0, 0, TimeScale.TDB);
    private static readonly Window Day = new(Start, Start.AddDays(1.0));
    private static readonly double[] InitialSteps = [60.0, 20.0, 30.0, 37.0, 45.0, 53.0, 67.0, 75.0];

    private readonly ITestOutputHelper _output;

    public ShadowPassageOneDayTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static PropagationSolution Propagate(bool geo, double tolerance, double initialStep)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10),
            new Nrlmsise00Model(SpaceWeather.Nominal));
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, Start);
        var orbit = geo
            ? new StateVector(new Vector3(42164137.0, 0.0, 0.0), new Vector3(0.0, 3074.66, 10.0), earth, Start, Frames.Frame.ICRF)
            : new StateVector(new Vector3(6778137.0, 0.0, 0.0), new Vector3(0.0, 4751.0, 5993.0), earth, Start, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-4456, "SHADOWDAY", 100.0, orbit, 1000.0, new Clock("shadowday", 65536),
            geo ? 1.0 : 10.0, 2.2, null, 1.5);
        return spacecraft.Propagate(Day, new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions
            {
                AbsoluteTolerance = tolerance, RelativeTolerance = tolerance,
                InitialStep = TimeSpan.FromTicks((long)System.Math.Round(initialStep * TimeSpan.TicksPerSecond))
            },
            OutputStep = TimeSpan.FromSeconds(60.0), ThirdBodies = new CelestialItem[] { earth, moon },
            SolarRadiationPressure = true, CovariancePropagation = CovariancePropagationOptions.None
        });
    }

    private static double WorstPosition(PropagationSolution reference, PropagationSolution solution)
    {
        double worst = 0.0;
        for (int i = 0; i <= 1440; i++)
        {
            var epoch = Start.AddSeconds(60.0 * i);
            worst = System.Math.Max(worst,
                (reference.GetStateVector(epoch).Position - solution.GetStateVector(epoch).Position).Magnitude());
        }

        return worst;
    }

    [Theory]
    [InlineData(false, 1e-9, BoundLeo9)]
    [InlineData(false, 1e-11, BoundLeo11)]
    [InlineData(true, 1e-9, BoundGeo9)]
    [InlineData(true, 1e-11, BoundGeo11)]
    public void OneDayAcrossTheShadow_IsTheTolerancesWhateverTheStepPlacement(bool geo, double tolerance, double bound)
    {
        // Arrange
        var reference = Propagate(geo, 1e-14, 60.0);

        // Act
        var runs = InitialSteps.Select(h0 => Propagate(geo, tolerance, h0)).ToArray();
        var errors = runs.Select(run => WorstPosition(reference, run)).ToArray();

        // Assert
        var steps = runs.Select(run => run.Segments.Sum(s => s.Steps.Count)).ToArray();
        _output.WriteLine(
            $"MEASURE #445 {(geo ? "GEO" : "LEO")} one day, SRP, {tolerance:E0} against 1e-14 over 8 placements: {errors.Min():E3} to {errors.Max():E3} m, {steps.Min()} to {steps.Max()} steps");
        Assert.True(errors.Max() <= bound, $"worst {errors.Max():E3} m, bound {bound:E3} m");
    }

    // Twice the worst over the placements (Linux x64, Release, 2026-12-04): LEO 1.12 to 1.17 m at 1e-9 (444 to 445 steps,
    // 401 to 407 before #445) and 1.32 to 1.34 cm at 1e-11 (715 to 720 steps, 801 to 822 before); GEO 2.05 to 2.26 cm
    // (32 to 34 steps) and 0.28 to 0.29 mm (48 to 51 steps, 58 to 63 before)
    private const double BoundLeo9 = 2.4;
    private const double BoundLeo11 = 2.7e-2;
    private const double BoundGeo9 = 4.6e-2;
    private const double BoundGeo11 = 5.9e-4;
}
