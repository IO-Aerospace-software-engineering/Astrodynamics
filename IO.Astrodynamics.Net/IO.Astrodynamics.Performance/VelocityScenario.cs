// Copyright 2023. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using BenchmarkDotNet.Attributes;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Performance;

/// <summary>
/// One orbit of a LEO at 6800 km in Velocity-Verlet at 1 s: EGM2008 30×30, Moon, Sun, drag (U.S. Standard Atmosphere 1976)
/// and SRP, with two loads of reads (<see cref="Reads"/>): the propagation alone, and the propagation followed by its states
/// every 1 s, <see cref="Propagator.PropagationSolution.Sample"/> (#955, C14: before 12.0.0 the run computed them as its
/// outputs; the variant of the reports before the propagation alone was added). The website shows the propagation alone
/// (decided by S. Guillet, 2026-12-13).
/// </summary>
[MarkdownExporterAttribute.GitHub]
[MemoryDiagnoser]
[SkewnessColumn]
[KurtosisColumn]
[StatisticalTestColumn]
[ShortRunJob]
public class VelocityScenario
{
    /// <summary>The reads after the propagation.</summary>
    public enum ReadLoad
    {
        /// <summary>None: the propagation alone.</summary>
        None,

        /// <summary>The states every 1 s over the window, <see cref="Propagator.PropagationSolution.Sample"/>.</summary>
        Sample1s
    }

    /// <summary>The reads of each measurement after its propagation.</summary>
    [Params(ReadLoad.None, ReadLoad.Sample1s)]
    public ReadLoad Reads { get; set; }

    // An Earth of EGM2008 to degree 70, whose field the gravity benchmark evaluates (the field's StreamReader
    // constructor is internal since 11.0.0, R06 of #668)
    private readonly CelestialBody _geopotential;
    private readonly CelestialBody _earth;
    private readonly CelestialBody _sun;
    private readonly CelestialBody _moon;
    private readonly Propagator.CentralBodyPropagator _spacecraftPropagator;
    // IO.Astrodynamics.Tests.Mission.ScenarioTests _scenario = new IO.Astrodynamics.Tests.Mission.ScenarioTests();

    public VelocityScenario()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
        _earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, TimeSystem.Time.J2000Tdb,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 30), new EarthStandardAtmosphere());
        _moon = new CelestialBody(PlanetsAndMoons.Moon);
        _sun = new CelestialBody(Stars.Sun);
        _geopotential = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, TimeSystem.Time.J2000Tdb,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 70));
        Clock clk = new Clock("My clock", 256);
        Spacecraft spc = new Spacecraft(-1001, "MySpacecraft", 100.0, new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), _earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF), 10000.0,
            clk);
        // _srp = new SolarRadiationPressure(spc, [_earth]);
        // _atm = new AtmosphericDrag(spc, _earth);
        // List<ForceBase> forces = new List<ForceBase>();
        // forces.Add(new GravitationalAcceleration(_sun));
        // forces.Add(new GravitationalAcceleration(_moon));
        // forces.Add(new GravitationalAcceleration(_earth));
        // forces.Add(_atm);
        // forces.Add(_srp);
        // _integrator = new VVIntegrator(forces, TimeSpan.FromSeconds(1.0), new StateVector(new Vector3(6800000.0 - Random.Shared.NextDouble(), 0.0, 0.0),
        //     new Vector3(0.0, 8000.0 - Random.Shared.NextDouble(), 0.0), _earth,
        //     TimeSystem.Time.J2000Tdb, Frame.ICRF));
        _spacecraftPropagator = new Propagator.CentralBodyPropagator(new Window(TimeSystem.Time.J2000Tdb, TimeSystem.Time.J2000Tdb + spc.InitialOrbitalParameters.Period()), spc,
            new Propagator.PropagationOptions
            {
                Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) },
                ThirdBodies = new[] { _moon, _earth, _sun },
                AtmosphericDrag = true,
                SolarRadiationPressure = true
            });
    }

    // [Benchmark(Description = "Spacecraft spacecraftPropagator C++")]
    public void Propagate()
    {
        // _scenario.PropagateWithoutManeuver();
    }

    // [Benchmark(Description = "Compute gravitational acceleration")]
    public void Gravity()
    {
        var sv = new StateVector(new Vector3(6800000.0 - Random.Shared.NextDouble(), 0.0, 0.0), new Vector3(0.0, 8000.0 - Random.Shared.NextDouble(), 0.0), _earth,
            TimeSystem.Time.J2000Tdb, Frame.ICRF);
        var res = _geopotential.EvaluateGravitationalAcceleration(sv);
    }

    // [Benchmark(Description = "Solar radiation pressure")]
    // public void SRP()
    // {
    //     var sv = new StateVector(new Vector3(6800000.0 - Random.Shared.NextDouble(), 0.0, 0.0), new Vector3(0.0, 8000.0 - Random.Shared.NextDouble(), 0.0), _earth,
    //         TimeSystem.Time.J2000Tdb, Frame.ICRF);
    //     var res = _srp.Apply(sv);
    // }

    // [Benchmark(Description = "Atmospheric drag")]
    // public void AtmosphericDrag()
    // {
    //     var sv = new StateVector(new Vector3(6800000.0 - Random.Shared.NextDouble(), 0.0, 0.0), new Vector3(0.0, 8000.0 - Random.Shared.NextDouble(), 0.0), _earth,
    //         TimeSystem.Time.J2000Tdb, Frame.ICRF);
    //     var res = _atm.Apply(sv);
    // }


    // [Benchmark(Description = "VV integrator")]
    public void VVIntegration()
    {
        var sv = new StateVector(new Vector3(6800000.0 - Random.Shared.NextDouble(), 0.0, 0.0), new Vector3(0.0, 8000.0 - Random.Shared.NextDouble(), 0.0), _earth,
            TimeSystem.Time.J2000Tdb, Frame.ICRF);
        // var res = _integrator.Integrate(sv);
    }

    /// <summary>
    /// One orbit in Velocity-Verlet at 1 s, then the reads of <see cref="Reads"/> (the states every 1 s, the outputs 11.x
    /// computed inside the run, #955, C14); the result returned, so that no read is elided (the solution for the
    /// propagation alone). The propagator is built once and run again at each iteration, each run a fresh one (#782).
    /// </summary>
    [Benchmark(Description = "SpacecraftPropagator per orbit (GeoPotentials // Moon and sun perturbation // Atmospheric drag // Solar radiation) ")]
    public object Propagator()
    {
        var solution = _spacecraftPropagator.Propagate();
        return Reads switch
        {
            ReadLoad.Sample1s => solution.Sample(_spacecraftPropagator.Window, TimeSpan.FromSeconds(1.0)),
            _ => solution
        };
    }

    // [Benchmark(Description = "IO Vector", Baseline = true)]
    public void Vector()
    {
        Vector3 vectorA = new Vector3(1.0, 2.0, 3.0);
        Vector3 vectorB = new Vector3(10.0, 20.0, 30.0);
        var res = vectorA.Dot(vectorB);
        var dif = vectorA - vectorB;
        var add = vectorA + vectorB + vectorA - vectorB;
        var d = vectorA * 9.24;
        var tot = dif * res + add + d;
        var mag = tot.Magnitude();
        res = vectorA.Dot(vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = tot.Magnitude();
        res = vectorA.Dot(vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = tot.Magnitude();
        res = vectorA.Dot(vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = tot.Magnitude();
        res = vectorA.Dot(vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = tot.Magnitude();
        res = vectorA.Dot(vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = tot.Magnitude();
        res = vectorA.Dot(vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = tot.Magnitude();
        res = vectorA.Dot(vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = tot.Magnitude();
        res = vectorA.Dot(vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = tot.Magnitude();
        res = vectorA.Dot(vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = tot.Magnitude();
    }

    // [Benchmark(Description = "Numerics Vector")]
    public void VectorNumerics()
    {
        var vectorA = new Vector<double>([0.0, 1.0, 2.0, 3.0]);
        var vectorB = new Vector<double>([0.0, 10.0, 20.0, 30.0]);
        var res = System.Numerics.Vector.Dot(vectorA, vectorB);
        var dif = vectorA - vectorB;
        var add = vectorA + vectorB + vectorA - vectorB;
        var d = vectorA * 9.24;
        var tot = dif * res + add + d;
        var mag = System.Math.Sqrt(System.Numerics.Vector.Sum(tot * tot));
        res = System.Numerics.Vector.Dot(vectorA, vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = System.Math.Sqrt(System.Numerics.Vector.Sum(tot * tot));
        res = System.Numerics.Vector.Dot(vectorA, vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = System.Math.Sqrt(System.Numerics.Vector.Sum(tot * tot));
        res = System.Numerics.Vector.Dot(vectorA, vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = System.Math.Sqrt(System.Numerics.Vector.Sum(tot * tot));
        res = System.Numerics.Vector.Dot(vectorA, vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = System.Math.Sqrt(System.Numerics.Vector.Sum(tot * tot));
        res = System.Numerics.Vector.Dot(vectorA, vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = System.Math.Sqrt(System.Numerics.Vector.Sum(tot * tot));
        res = System.Numerics.Vector.Dot(vectorA, vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = System.Math.Sqrt(System.Numerics.Vector.Sum(tot * tot));
        res = System.Numerics.Vector.Dot(vectorA, vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = System.Math.Sqrt(System.Numerics.Vector.Sum(tot * tot));
        res = System.Numerics.Vector.Dot(vectorA, vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = System.Math.Sqrt(System.Numerics.Vector.Sum(tot * tot));
        res = System.Numerics.Vector.Dot(vectorA, vectorB);
        dif = vectorA - vectorB;
        add = vectorA + vectorB + vectorA - vectorB;
        d = vectorA * 9.24;
        tot = dif * res + add + d;
        mag = System.Math.Sqrt(System.Numerics.Vector.Sum(tot * tot));
    }
}