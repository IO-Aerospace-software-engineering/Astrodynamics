// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Performance;

/// <summary>
/// What a <see cref="SpaceWeatherTable"/> costs: a day of a LEO at 420 km with NRLMSISE-00 drag, across 0 h UTC, with a fixed
/// space weather and with a table that holds the same values every day, so the densities and the steps are the same and the
/// difference is the reading of the table.
/// </summary>
[MarkdownExporterAttribute.GitHub]
[MemoryDiagnoser]
[SteadyStateJob(RunStrategy.Throughput, launchCount: 2, iterationCount: 15)]
public class SpaceWeatherTableBenchmarks
{
    private static readonly Time Start = new(2025, 8, 25, 12, 0, 0, TimeScale.UTC);

    private CelestialBody _earth = null!;
    private Nrlmsise00Model _fixed = null!;
    private Nrlmsise00Model _table = null!;
    private CentralBodyPropagator _fixedPropagator = null!;
    private CentralBodyPropagator _tablePropagator = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data/SolarSystem"));
        _earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start, new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10));
        _fixed = new Nrlmsise00Model(new SpaceWeather { F107 = 150.0, F107A = 150.0, Ap = 4.0, ApArray = new ApArray { A = [4, 4, 4, 4, 4, 4, 4] } });
        var first = new DateOnly(2025, 6, 1);
        _table = new Nrlmsise00Model(new SpaceWeatherTable(Enumerable.Range(0, 120).Select(day => new SpaceWeatherDay(first.AddDays(day), 150.0, 4.0))));
    }

    [IterationSetup]
    public void IterationSetup()
    {
        _fixedPropagator = Build(_fixed);
        _tablePropagator = Build(_table);
    }

    /// <summary>The day with a fixed space weather.</summary>
    [Benchmark(Baseline = true, Description = "LEO 1 day NRLMSISE-00 drag, fixed space weather")]
    public object FixedSpaceWeather() => _fixedPropagator.Propagate();

    /// <summary>The day with a table of the same values.</summary>
    [Benchmark(Description = "LEO 1 day NRLMSISE-00 drag, space weather of each day")]
    public object SpaceWeatherOfEachDay() => _tablePropagator.Propagate();

    private CentralBodyPropagator Build(IAtmosphericModel atmosphere)
    {
        var orbit = new KeplerianElements(6798e3, 0.001, 0.9, 0.3, 0.2, 0.1, _earth, Start, Frame.ICRF);
        var spacecraft = new Spacecraft(-1006, "TABLE_Bench", 1000.0, orbit, sectionalArea: 10.0);
        return new CentralBodyPropagator(new Window(Start, TimeSpan.FromDays(1)), spacecraft, new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 },
            ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody],
            AtmosphericDrag = true,
            Atmosphere = atmosphere,
            CovariancePropagation = CovariancePropagationOptions.None
        });
    }
}
