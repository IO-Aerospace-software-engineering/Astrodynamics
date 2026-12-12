// Copyright 2025. Sylvain Guillet (sylvain.guillet@tutamail.com)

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
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Tle = IO.Astrodynamics.OrbitalParameters.Tle;

namespace IO.Astrodynamics.Performance;

/// <summary>
/// Benchmarks for the RK78 adaptive integrator via CentralBodyPropagator.
/// The LEO and SSO scenarios use the orbits and force models of conformance cases 001 and 003; the GEO
/// scenario uses the orbit of case 002 with a lighter geopotential (degree 10 instead of 70).
/// </summary>
/// <remarks>
/// Each scenario is measured with three loads of reads (#955, C14, decided by S. Guillet, 2026-12-11; <see cref="Reads"/>):
/// the propagation alone, the propagation then its states every 10 s (<see cref="PropagationSolution.Sample"/>, the load
/// of the output states every 10 s that 11.x computed inside the run), and the propagation then one read at the end of
/// the window. Before 12.0.0 the propagation computed its outputs every 10 s, so the 11.x figures compare with the second.
/// </remarks>
[MarkdownExporterAttribute.GitHub]
[MemoryDiagnoser(true)]
[SkewnessColumn]
[KurtosisColumn]
[StatisticalTestColumn]
[SteadyStateJob(RunStrategy.Throughput, launchCount: 2, iterationCount: 15)]
public class RK78Benchmarks
{
    // Epochs from conformance test cases
    private static readonly Time LeoEpoch = new(2025, 8, 25, 11, 55, 44, TimeScale.UTC);
    private static readonly Time SsoEpoch = new(2025, 6, 1, 10, 30, 0, TimeScale.UTC);

    // Shared celestial bodies — created once in GlobalSetup, safe for sequential reuse.
    // GeopotentialGravitationalField is NOT thread-safe but sequential benchmark
    // iterations never overlap, so sharing is correct here.
    private CelestialBody _earthLeo = null!;      // EGM2008 deg-10, no atmosphere
    private CelestialBody _earthSso = null!;      // EGM2008 deg-10, no atmosphere
    private CelestialBody _earthGeo = null!;      // EGM2008 deg-70, no atmosphere
    private CelestialBody _earthLeoAtm = null!;   // EGM2008 deg-10, with atmosphere
    private CelestialBody _earthLeoNrlmsise = null!; // EGM2008 deg-10, NRLMSISE-00 at nominal space weather
    private Time _geoTleEpoch;

    // Propagators — recreated before each measured iteration (IterationSetup is
    // excluded from timing), so each Propagate() call starts from a clean state.
    private CentralBodyPropagator _leoPropagator = null!;
    private CentralBodyPropagator _ssoPropagator = null!;
    private CentralBodyPropagator _geoPropagator = null!;
    private CentralBodyPropagator _leoDragSrpPropagator = null!;
    private CentralBodyPropagator _leoNrlmsiseDragPropagator = null!;

    /// <summary>The reads after the propagation.</summary>
    public enum ReadLoad
    {
        /// <summary>None: the propagation alone.</summary>
        None,

        /// <summary>The states every 10 s over the window, <see cref="PropagationSolution.Sample"/>.</summary>
        Sample10s,

        /// <summary>One read at the end of the window, <see cref="PropagationSolution.GetStateVector"/>.</summary>
        WindowEnd
    }

    /// <summary>The reads of each measurement after its propagation.</summary>
    [Params(ReadLoad.None, ReadLoad.Sample10s, ReadLoad.WindowEnd)]
    public ReadLoad Reads { get; set; }

    private static readonly TimeSpan SampleStep = TimeSpan.FromSeconds(10.0);

    // The propagation, then the reads of the measurement; the result returned, so that no read is elided
    private object Run(CentralBodyPropagator propagator)
    {
        var solution = propagator.Propagate();
        return Reads switch
        {
            ReadLoad.Sample10s => solution.Sample(propagator.Window, SampleStep),
            ReadLoad.WindowEnd => solution.GetStateVector(propagator.Window.EndDate),
            _ => solution
        };
    }

    [GlobalSetup]
    public void GlobalSetup()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));

        _earthLeo = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, LeoEpoch,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10));

        _earthSso = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, SsoEpoch,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10));

        var geoTle = new Tle("INTELSAT 901",
            "1 26824U 01024A   26040.43262683 -.00000207  00000-0  00000+0 0  9994",
            "2 26824   0.9230  86.6125 0002726 324.4840  12.2632  0.98820941 21659");
        _geoTleEpoch = geoTle.Epoch;

        _earthGeo = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, _geoTleEpoch,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10));

        _earthLeoAtm = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, LeoEpoch,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10),
            new EarthStandardAtmosphere());

        _earthLeoNrlmsise = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, LeoEpoch,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10),
            new Nrlmsise00Model(SpaceWeather.Nominal));
    }

    [IterationSetup]
    public void IterationSetup()
    {
        _leoPropagator = BuildLeoPropagator();
        _ssoPropagator = BuildSsoPropagator();
        _geoPropagator = BuildGeoPropagator();
        _leoDragSrpPropagator = BuildLeoDragSrpPropagator();
        _leoNrlmsiseDragPropagator = BuildLeoNrlmsiseDragPropagator();
    }

    /// <summary>
    /// LEO 1 orbit (~93 min) — EGM2008 degree-10, Moon + Sun (conformance case 001).
    /// </summary>
    [Benchmark(Description = "LEO 1 orbit EGM2008/10 Moon+Sun")]
    public object LeoOneOrbit_EGM10_SunMoon()
    {
        return Run(_leoPropagator);
    }

    /// <summary>
    /// SSO 1 orbit (~100 min) — EGM2008 degree-10, Moon + Sun (conformance case 003).
    /// </summary>
    [Benchmark(Description = "SSO 1 orbit EGM2008/10 Moon+Sun")]
    public object SsoOneOrbit_EGM10_SunMoon()
    {
        return Run(_ssoPropagator);
    }

    /// <summary>
    /// GEO 1 orbit (~24 h) — EGM2008 degree-10, all planets. Orbit of conformance case 002, whose geopotential
    /// is degree 70.
    /// </summary>
    [Benchmark(Description = "GEO 1 orbit EGM2008/10 all planets")]
    public object GeoOneOrbit_EGM10_AllPlanets()
    {
        return Run(_geoPropagator);
    }

    /// <summary>
    /// LEO 1 orbit (~93 min) — EGM2008 degree-10, Moon + Sun, atmospheric drag + SRP.
    /// Full force model; quantifies the extra cost of drag and SRP evaluations.
    /// </summary>
    [Benchmark(Description = "LEO 1 orbit EGM2008/10 Moon+Sun drag+SRP")]
    public object LeoOneOrbit_EGM10_SunMoon_DragSrp()
    {
        return Run(_leoDragSrpPropagator);
    }

    /// <summary>
    /// LEO 1 orbit (~93 min) — EGM2008 degree-10, Moon + Sun, NRLMSISE-00 drag (the default atmosphere of the Earth),
    /// without covariance: the cost of the NRLMSISE-00 densities, which <see cref="LeoOneOrbit_EGM10_SunMoon_DragSrp"/>
    /// (U.S. Standard Atmosphere 1976) does not show (#956).
    /// </summary>
    [Benchmark(Description = "LEO 1 orbit EGM2008/10 Moon+Sun NRLMSISE-00 drag")]
    public object LeoOneOrbit_EGM10_SunMoon_NrlmsiseDrag()
    {
        return Run(_leoNrlmsiseDragPropagator);
    }

    // -------------------------------------------------------------------------
    // Builder helpers
    // -------------------------------------------------------------------------

    private CentralBodyPropagator BuildLeoPropagator()
    {
        var clk = new Clock("BenchClock", 256);
        var orbit = new StateVector(
            new Vector3(5442162.5926801835, -4068949.8468206248, -13456.851447751518),
            new Vector3(2858.1975428173836, 3809.7859312745794, 6002.1266931226886),
            _earthLeo, LeoEpoch, Frame.ICRF);
        var spc = new Spacecraft(-1001, "LEO_Bench", 100.0, orbit, 10000.0, clk);
        var window = new Window(LeoEpoch, orbit.Period());
        return new CentralBodyPropagator(window, spc, Options(
            new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody },
            false, false));
    }

    // RK7(8) at 1e-11, steps from 1 ms to 300 s, without covariance
    private static PropagationOptions Options(CelestialItem[] thirdBodies, bool atmosphericDrag,
        bool solarRadiationPressure) => new()
    {
        Integrator = new RK78IntegratorOptions
        {
            AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11, InitialStep = TimeSpan.FromSeconds(60.0),
            MinStep = TimeSpan.FromMilliseconds(1.0), MaxStep = TimeSpan.FromSeconds(300.0)
        },
        ThirdBodies = thirdBodies,
        AtmosphericDrag = atmosphericDrag,
        SolarRadiationPressure = solarRadiationPressure,
        CovariancePropagation = CovariancePropagationOptions.None
    };

    private CentralBodyPropagator BuildSsoPropagator()
    {
        var clk = new Clock("BenchClock", 256);
        var keplerianOrbit = new KeplerianElements(
            7078137.0, 0.001,
            98.186 * System.Math.PI / 180.0,
            75.0 * System.Math.PI / 180.0,
            90.0 * System.Math.PI / 180.0,
            0.0,
            _earthSso, SsoEpoch, Frame.ICRF);
        var orbit = keplerianOrbit.ToStateVector();
        var spc = new Spacecraft(-1002, "SSO_Bench", 100.0, orbit, 1000.0, clk);
        var window = new Window(SsoEpoch, keplerianOrbit.Period());
        return new CentralBodyPropagator(window, spc, Options(
            new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody },
            false, false));
    }

    private CentralBodyPropagator BuildGeoPropagator()
    {
        var clk = new Clock("BenchClock", 256);
        var tle = new Tle("INTELSAT 901",
            "1 26824U 01024A   26040.43262683 -.00000207  00000-0  00000+0 0  9994",
            "2 26824   0.9230  86.6125 0002726 324.4840  12.2632  0.98820941 21659");
        var osculatingIcrf = tle.ToStateVector().ToFrame(Frame.ICRF).ToStateVector();
        var orbit = new StateVector(osculatingIcrf.Position, osculatingIcrf.Velocity,
            _earthGeo, osculatingIcrf.Epoch, Frame.ICRF);
        var spc = new Spacecraft(-1003, "GEO_Bench", 3000.0, orbit, 5000.0, clk,
            sectionalArea: 50.0, dragCoefficient: 2.2, solarRadiationCoefficient: 1.5);
        var window = new Window(_geoTleEpoch, orbit.Period());
        return new CentralBodyPropagator(window, spc, Options(
            new CelestialItem[]
            {
                PlanetsAndMoons.MoonBody,
                Stars.SunBody,
                Barycenters.MercuryBarycenter,
                Barycenters.VenusBarycenter,
                Barycenters.MarsBarycenter,
                Barycenters.JupiterBarycenter,
                Barycenters.SaturnBarycenter,
                Barycenters.UranusBarycenter,
                Barycenters.NeptuneBarycenter,
                Barycenters.PlutoBarycenter
            },
            false, false));
    }

    private CentralBodyPropagator BuildLeoNrlmsiseDragPropagator()
    {
        var clk = new Clock("BenchClock", 256);
        var r0 = 6778137.0;
        var v0 = System.Math.Sqrt(_earthLeoNrlmsise.GM / r0);
        var orbit = new StateVector(
            new Vector3(r0, 0.0, 0.0), new Vector3(0.0, v0 * System.Math.Cos(0.9), v0 * System.Math.Sin(0.9)),
            _earthLeoNrlmsise, LeoEpoch, Frame.ICRF);
        var spc = new Spacecraft(-1005, "LEO_Nrlmsise_Bench", 100.0, orbit, 10000.0, clk,
            sectionalArea: 10.0, dragCoefficient: 2.2);
        var window = new Window(LeoEpoch, orbit.Period());
        return new CentralBodyPropagator(window, spc, Options(
            new CelestialItem[] { _earthLeoNrlmsise, PlanetsAndMoons.MoonBody, Stars.SunBody },
            atmosphericDrag: true, solarRadiationPressure: false));
    }

    private CentralBodyPropagator BuildLeoDragSrpPropagator()
    {
        var clk = new Clock("BenchClock", 256);
        var r0 = 6800000.0;
        var v0 = System.Math.Sqrt(_earthLeoAtm.GM / r0);
        var orbit = new StateVector(
            new Vector3(r0, 0.0, 0.0), new Vector3(0.0, v0, 0.0),
            _earthLeoAtm, LeoEpoch, Frame.ICRF);
        var spc = new Spacecraft(-1004, "LEO_Full_Bench", 100.0, orbit, 10000.0, clk,
            sectionalArea: 10.0, dragCoefficient: 2.2, solarRadiationCoefficient: 1.5);
        var window = new Window(LeoEpoch, orbit.Period());
        return new CentralBodyPropagator(window, spc, Options(
            new CelestialItem[] { _earthLeoAtm, PlanetsAndMoons.MoonBody, Stars.SunBody },
            atmosphericDrag: true, solarRadiationPressure: true));
    }
}
