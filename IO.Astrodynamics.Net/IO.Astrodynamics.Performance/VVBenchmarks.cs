// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using IO.Astrodynamics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using IO.Astrodynamics.Propagator.Integrators;

namespace IO.Astrodynamics.Performance;

/// <summary>
/// Benchmarks for the fixed-step Velocity-Verlet integrator on the LEO scenario of <see cref="RK78Benchmarks"/>: one orbit
/// of conformance case 001, EGM2008 degree 10, Moon and Sun, with two loads of reads (<see cref="Reads"/>): the propagation
/// alone, and the propagation followed by its states at every step, <see cref="PropagationSolution.Sample"/> (#955, C14:
/// before 12.0.0 the run computed them as its outputs, the output step equal to the integration step; the variant of the
/// reports before the propagation alone was added). The website shows the propagation alone (decided by S. Guillet,
/// 2026-12-13). Compare with RK78Benchmarks.LeoOneOrbit_EGM10_SunMoon of the same load.
/// </summary>
[MarkdownExporterAttribute.GitHub]
[MemoryDiagnoser(true)]
[SteadyStateJob(RunStrategy.Throughput, launchCount: 2, iterationCount: 15)]
public class VVBenchmarks
{
    private static readonly Time LeoEpoch = new(2025, 8, 25, 11, 55, 44, TimeScale.UTC);

    private CelestialBody _earthLeo = null!;
    private CentralBodyPropagator _leoPropagator = null!;

    [Params(0.5, 1.0, 2.0)]
    public double StepSeconds { get; set; }

    /// <summary>The reads after the propagation.</summary>
    public enum ReadLoad
    {
        /// <summary>None: the propagation alone.</summary>
        None,

        /// <summary>The states at every integration step over the window, <see cref="PropagationSolution.Sample"/>.</summary>
        SampleAtStep
    }

    /// <summary>The reads of each measurement after its propagation.</summary>
    [Params(ReadLoad.None, ReadLoad.SampleAtStep)]
    public ReadLoad Reads { get; set; }

    [GlobalSetup]
    public void GlobalSetup()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
        _earthLeo = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, LeoEpoch,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10));
    }

    [IterationSetup]
    public void IterationSetup()
    {
        var clk = new Clock("BenchClock", 256);
        var orbit = new StateVector(
            new Vector3(5442162.5926801835, -4068949.8468206248, -13456.851447751518),
            new Vector3(2858.1975428173836, 3809.7859312745794, 6002.1266931226886),
            _earthLeo, LeoEpoch, Frame.ICRF);
        var spc = new Spacecraft(-1001, "LEO_Bench_VV", 100.0, orbit, 10000.0, clk);
        var window = new Window(LeoEpoch, orbit.Period());
        _leoPropagator = new CentralBodyPropagator(window, spc, new PropagationOptions
        {
            Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(StepSeconds) },
            ThirdBodies = new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody }
        });
    }

    /// <summary>
    /// LEO 1 orbit (~93 min) — EGM2008 degree-10, Moon + Sun, Velocity-Verlet at the given step, then the reads of
    /// <see cref="Reads"/>; the result returned, so that no read is elided (the solution for the propagation alone).
    /// </summary>
    [Benchmark(Description = "LEO 1 orbit EGM2008/10 Moon+Sun, Velocity-Verlet")]
    public object LeoOneOrbit_EGM10_SunMoon()
    {
        var solution = _leoPropagator.Propagate();
        return Reads switch
        {
            ReadLoad.SampleAtStep => solution.Sample(_leoPropagator.Window, TimeSpan.FromSeconds(StepSeconds)),
            _ => solution
        };
    }
}
