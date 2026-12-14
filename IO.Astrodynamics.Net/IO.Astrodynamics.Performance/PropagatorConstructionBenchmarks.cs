// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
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
/// The construction of <see cref="CentralBodyPropagator"/>s, 64 per invocation, spread over <see cref="Threads"/> threads
/// (#966): the LEO of conformance case 001 (EGM2008 degree 10, the Moon and the Sun) over one orbit and over one day.
/// </summary>
/// <remarks>
/// The constructor reads the 60 s grids of its caches from the data provider: the ephemeris of the bodies (one native read
/// per 1000 epochs, #956) and the orientation of the central body (one read per epoch). Through the
/// <see cref="DataProvider.SpiceDataProvider"/> both run under the shared SPICE lock, so the time of an invocation at
/// several threads shows how far the construction scales.
/// </remarks>
[MarkdownExporterAttribute.GitHub]
[MemoryDiagnoser]
public class PropagatorConstructionBenchmarks
{
    private const int Propagators = 64;
    private static readonly Time Epoch = new(2025, 8, 25, 11, 55, 44, TimeScale.UTC);

    /// <summary>The threads the 64 constructions of an invocation are spread over.</summary>
    [Params(1, 4, 16)]
    public int Threads { get; set; }

    private CelestialBody _earth = null!;
    private StateVector _orbit = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
        _earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10));
        _orbit = new StateVector(
            new Vector3(5442162.5926801835, -4068949.8468206248, -13456.851447751518),
            new Vector3(2858.1975428173836, 3809.7859312745794, 6002.1266931226886),
            _earth, Epoch, Frame.ICRF);
    }

    /// <summary>64 constructions over one orbit (about 93 min, 99 grid points per body and frame).</summary>
    [Benchmark(Description = "64 constructions, LEO 1 orbit EGM2008/10 Moon+Sun")]
    public int OneOrbit() => Build(_orbit.Period());

    /// <summary>64 constructions over one day (1445 grid points per body and frame).</summary>
    [Benchmark(Description = "64 constructions, LEO 1 day EGM2008/10 Moon+Sun")]
    public int OneDay() => Build(TimeSpan.FromDays(1.0));

    private int Build(TimeSpan length)
    {
        int built = 0;
        Parallel.For(0, Propagators, new ParallelOptions { MaxDegreeOfParallelism = Threads }, i =>
        {
            // One spacecraft per construction: a propagator claims nothing of it, but each request of a service has its own
            var spacecraft = new Spacecraft(-1000 - i, "CONSTRUCTION" + i, 100.0, _orbit);
            var propagator = new CentralBodyPropagator(new Window(Epoch, length), spacecraft, new PropagationOptions
            {
                ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody],
                CovariancePropagation = CovariancePropagationOptions.None
            });
            if (propagator.Window.Length > TimeSpan.Zero)
            {
                System.Threading.Interlocked.Increment(ref built);
            }
        });
        return built;
    }
}
