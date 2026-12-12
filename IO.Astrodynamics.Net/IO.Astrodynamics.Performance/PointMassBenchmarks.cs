// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Performance;

/// <summary>
/// A point-mass LEO propagation, built and run in each iteration, the LEO of <see cref="RK78Benchmarks"/> about an Earth
/// without a geopotential, no third body, no drag: its forces read no orientation of the Earth, so since #595 its
/// propagator reads none (before, it read the 60 s orientation grid of its window when it was built, 1445 frame reads
/// for a day). The propagation is followed by its states every 60 s, <see cref="PropagationSolution.Sample"/>, the outputs
/// at the default output step that 11.x computed inside the run (#955, C14).
/// </summary>
[MarkdownExporterAttribute.GitHub]
[MemoryDiagnoser(true)]
[SteadyStateJob(RunStrategy.Throughput, launchCount: 2, iterationCount: 15)]
public class PointMassBenchmarks
{
    private static readonly Time LeoEpoch = new(2025, 8, 25, 11, 55, 44, TimeScale.UTC);
    private CelestialBody _earth = null!;

    /// <summary>RK7(8) at <see cref="RK78IntegratorOptions.Default"/>, or Velocity-Verlet at 10 s.</summary>
    [Params("RK78", "VV10s")]
    public string Integrator { get; set; } = "RK78";

    /// <summary>The length of the window.</summary>
    [Params(1.0, 24.0)]
    public double Hours { get; set; }

    [GlobalSetup]
    public void GlobalSetup()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
        _earth = new CelestialBody(PlanetsAndMoons.Earth);
    }

    /// <summary>Builds the propagator, runs it and samples its solution every 60 s.</summary>
    [Benchmark(Description = "LEO point mass, build and propagate")]
    public IReadOnlyList<StateVector> LeoPointMass()
    {
        var orbit = new StateVector(new Vector3(5442162.5926801835, -4068949.8468206248, -13456.851447751518),
            new Vector3(2858.1975428173836, 3809.7859312745794, 6002.1266931226886), _earth, LeoEpoch, Frame.ICRF);
        var spc = new Spacecraft(-1001, "LEO_PM", 100.0, orbit);
        var options = new PropagationOptions
        {
            Integrator = Integrator == "RK78"
                ? RK78IntegratorOptions.Default
                : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10) },
            CovariancePropagation = CovariancePropagationOptions.None
        };
        var window = new Window(LeoEpoch, TimeSpan.FromHours(Hours));
        return new CentralBodyPropagator(window, spc, options).Propagate().Sample(window, TimeSpan.FromSeconds(60.0));
    }
}
