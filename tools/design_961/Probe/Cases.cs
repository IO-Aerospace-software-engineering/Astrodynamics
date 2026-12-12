// Design probe of #961, removed before the merge.

using System;
using IO.Astrodynamics;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

namespace Design961;

/// <summary>The cases of M2 of the design of #955: 24 h, EGM2008 10×10, Moon and Sun, RK7(8).</summary>
internal static class Cases
{
    internal static readonly Time Epoch = new(2025, 8, 25, 11, 55, 44, TimeScale.UTC);
    private static int _naif = -1100;

    internal static readonly string[] Names = { "LEO", "LEO drag+SRP", "GEO", "HEO e=0.74", "LEO impulse" };

    /// <summary>The fixed step of the case "LEO drag+SRP fixed", whose steps can hold a shadow contact.</summary>
    internal static readonly TimeSpan FixedStep = TimeSpan.FromSeconds(60.0);

    internal static Spacecraft Build(string name, out CelestialBody earth, out bool drag, out bool srp)
    {
        drag = false;
        srp = false;
        var geo = new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10);
        earth = name.StartsWith("LEO drag+SRP")
            ? new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch, geo, new Nrlmsise00Model(SpaceWeather.Nominal))
            : new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch, geo);
        const double deg = System.Math.PI / 180.0;
        double re = 6378137.0;
        KeplerianElements kep = name switch
        {
            "LEO" or "LEO impulse" => new KeplerianElements(re + 700e3, 0.001, 51.6 * deg, 30 * deg, 40 * deg, 10 * deg,
                earth, Epoch, Frame.ICRF),
            "LEO drag+SRP" or "LEO drag+SRP fixed" => new KeplerianElements(re + 400e3, 0.001, 51.6 * deg, 30 * deg, 40 * deg, 10 * deg, earth,
                Epoch, Frame.ICRF),
            "GEO" => new KeplerianElements(42164137.0, 0.0003, 0.1 * deg, 70 * deg, 20 * deg, 10 * deg, earth, Epoch,
                Frame.ICRF),
            "HEO e=0.74" => new KeplerianElements(26600e3, 0.74, 63.4 * deg, 30 * deg, 270 * deg, 0.0, earth, Epoch,
                Frame.ICRF),
            _ => throw new ArgumentException(name)
        };
        if (name.StartsWith("LEO drag+SRP"))
        {
            drag = true;
            srp = true;
        }

        var sc = new Spacecraft(_naif--, "P" + (-_naif), 100.0, kep.ToStateVector(), clock: null, sectionalArea: 10.0,
            dragCoefficient: 2.2, solarRadiationCoefficient: 1.5);
        if (name == "LEO impulse")
        {
            var tank = sc.AddFuelTank(new FuelTank("T", 100.0, 50.0));
            var engine = sc.AddEngine(new Engine("E", 300.0, 0.5, tank));
            sc.SetManeuvers(new ApogeeHeightManeuver(re + 900e3, engine, Epoch.AddHours(6.0)));
        }

        return sc;
    }

    internal static PropagationOptions Options(double tolerance, CelestialBody earth, bool drag, bool srp,
        bool fixedStep = false) => new()
    {
        Integrator = fixedStep
            ? new RK78IntegratorOptions { FixedStep = FixedStep }
            : new RK78IntegratorOptions { AbsoluteTolerance = tolerance, RelativeTolerance = tolerance },
        ThirdBodies = new CelestialItem[] { earth, PlanetsAndMoons.MoonBody, Stars.SunBody },
        AtmosphericDrag = drag,
        SolarRadiationPressure = srp,
        CovariancePropagation = CovariancePropagationOptions.None
    };

    internal static (Spacecraft Spacecraft, PropagationSolution Solution, Window Window) Propagate(string name,
        double tolerance, double hours = 24.0)
    {
        var sc = Build(name, out var earth, out var drag, out var srp);
        var window = new Window(Epoch, TimeSpan.FromHours(hours));
        var solution = sc.Propagate(window, Options(tolerance, earth, drag, srp, name.EndsWith("fixed")));
        return (sc, solution, window);
    }
}
