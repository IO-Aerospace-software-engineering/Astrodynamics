// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

// The C# examples of docs/reference/propagators.md, compiled (#705). Each csharp block of the page is the region
// "docs/reference/propagators.md:<n>" of one method, n its rank among the page's csharp blocks; the parameters of a method
// give the inputs of a block that continues an earlier one, as the comment opening the block names them
// ("// Inputs: ..."). DocumentationPagesExamplesTests checks that each block equals its region (the block's using
// directives aside, which are this file's) and runs the blocks that need only Data/SolarSystem. The namespace is
// outside IO.Astrodynamics, as an application's; the file imports every namespace of the library, so
// DocumentationPagesExamplesTests also compiles every block of a page that declares using directives, whether the block
// declares them or not, with its own, the earlier blocks' and a console application's implicit ones alone, as a reader
// who copies it does (#716). Do not edit a region alone: change the page and copy the block.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IO.Astrodynamics;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Converters;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Cosmographia;
using IO.Astrodynamics.Cosmographia.Model;
using IO.Astrodynamics.DataProvider;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Helpers;
using IO.Astrodynamics.Kernels;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Maneuver.Lambert;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.Occultation;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Events;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.MonteCarlo;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Tle = IO.Astrodynamics.OrbitalParameters.Tle;

namespace DocumentationPageSamples.Reference;

/// <summary>The C# examples of docs/reference/propagators.md, one method per block (#705).</summary>
internal static class PropagatorsPage
{
    // docs/reference/propagators.md, "Propagation Options"
    internal static void Block01(Spacecraft spacecraft, Window window)
    {
        #region docs/reference/propagators.md:1
        // Inputs: spacecraft (Spacecraft), window (Window)
        var rk = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 };
        var options = PropagationOptions.Default with
        {
            Integrator = rk,
            ThirdBodies = new CelestialItem[] { Stars.SunBody, PlanetsAndMoons.MoonBody },
            AtmosphericDrag = true,
            SolarRadiationPressure = true,
            Geopotential = GeopotentialModelParameters.Egm2008(10)
        };
        var solution = spacecraft.Propagate(window, options);
        Console.WriteLine($"{solution.Options.ThirdBodies.Count} third bodies, {solution.Options.Atmosphere.GetType().Name}");
        #endregion
    }

    // docs/reference/propagators.md, "TlePropagator"
    internal static void Block02(Window window, Spacecraft spacecraft, TimeSpan deltaT)
    {
        #region docs/reference/propagators.md:2
        // Inputs: window (Window), spacecraft (Spacecraft), deltaT (TimeSpan)
        var propagator = new TlePropagator(window, spacecraft, deltaT);
        var solution = propagator.Propagate();
        #endregion
    }

    // docs/reference/propagators.md, "BatchPropagator"
    internal static void Block03(Spacecraft spacecraft1, Window window, Spacecraft spacecraft2)
    {
        #region docs/reference/propagators.md:3
        // Inputs: spacecraft1 and spacecraft2 (Spacecraft), window (Window)
        var options = new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions
            {
                AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10, InitialStep = TimeSpan.FromSeconds(30.0)
            },
            ThirdBodies = new CelestialItem[] { Stars.SunBody, PlanetsAndMoons.MoonBody }
        };
        var tasks = new List<PropagationTask>
        {
            new PropagationTask(spacecraft1, window, options),
            new PropagationTask(spacecraft2, window, options)
        };

        var result = BatchPropagator.Propagate(tasks, new BatchOptions
        {
            MaxDegreeOfParallelism = 4
        });

        foreach (var r in result.Results)
        {
            if (r.Succeeded)
                Console.WriteLine($"{r.Spacecraft.Name}: {r.Solution.Sample(r.Solution.Window, TimeSpan.FromMinutes(10.0)).Count} states every 10 min");
            else
                Console.WriteLine($"{r.Spacecraft.Name}: FAILED — {r.Error.Message}");
        }
        #endregion
    }

    // docs/reference/propagators.md, "Example"
    internal static void Block04(Spacecraft spacecraft)
    {
        #region docs/reference/propagators.md:4
        // Inputs: spacecraft (Spacecraft)
        var config = new MonteCarloConfiguration
        {
            StatisticsStep = TimeSpan.FromSeconds(60.0),
            RunCount = 100,
            Seed = 42,
            TemplateSpacecraft = spacecraft,
            Window = new Window(Time.J2000Tdb, Time.J2000Tdb.AddHours(2)),
            Propagation = new PropagationOptions
            {
                Integrator = new RK78IntegratorOptions
                {
                    AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10, InitialStep = TimeSpan.FromSeconds(30.0)
                },
                ThirdBodies = new CelestialItem[] { Stars.SunBody, PlanetsAndMoons.MoonBody }
            }
        };

        var result = MonteCarloPropagator.Propagate(config);

        Console.WriteLine($"Success: {result.SuccessCount}/{result.TotalCount}");
        var last = result.EpochStatistics[^1];
        Console.WriteLine($"Position 95th percentile RSS: {last.RssPositionPercentiles.P95:F1} m");
        #endregion
    }

    // docs/reference/propagators.md, "A state inside the window"
    internal static void Block05(StateVector state)
    {
        #region docs/reference/propagators.md:5
        // Inputs: state (StateVector)
        // The object of an alert, whose state is dated of the closest approach, and an avoidance burn 12 hours before it
        var spacecraft = new Spacecraft(-2003, "OBJECT", 450.0, state, sectionalArea: 4.0, dragCoefficient: 2.2);
        var tank = spacecraft.AddFuelTank(new FuelTank("TANK", 50.0, 50.0));
        var engine = spacecraft.AddEngine(new Engine("ENGINE", 220.0, 0.01, tank));
        spacecraft.SetManeuvers(new DeltaVManeuver(state.Epoch.AddHours(-12.0), new Vector3(0.0, 0.1, 0.0), DeltaVAxes.Rtn, engine));

        // A day before the state and a day after it, in one propagation
        var window = new Window(state.Epoch.AddDays(-1.0), state.Epoch.AddDays(1.0));
        var solution = spacecraft.Propagate(window, new PropagationOptions
        {
            CarryInitialState = true,
            Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10 },
            ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody],
            Geopotential = GeopotentialModelParameters.Egm2008(20),
            AtmosphericDrag = true,
            SolarRadiationPressure = true
        });
        double moved = (solution.GetStateVector(state.Epoch).Position - state.Position).Magnitude();
        Console.WriteLine($"{moved:F0} m away from the state given, by the burn");
        #endregion
    }

    // docs/reference/propagators.md, "Going back in time"
    internal static void Block06(StateVector state)
    {
        #region docs/reference/propagators.md:6
        // Inputs: state (StateVector)
        var options = new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 },
            ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody],
            Geopotential = GeopotentialModelParameters.Egm2008(20),
            AtmosphericDrag = true,
            SolarRadiationPressure = true
        };

        // The object of an alert, whose state is dated of the closest approach: a day earlier
        var known = new Spacecraft(-2001, "OBJECT", 500.0, state, sectionalArea: 4.0, dragCoefficient: 2.2);
        var start = state.Epoch.AddDays(-1.0);
        var back = known.PropagateBackward(start, options);
        var found = back.GetStateVector(start);   // with its covariance when the state has one

        // Then forwards from the state found, over a week
        var spacecraft = new Spacecraft(-2002, "OBJECT FROM START", 500.0, found, sectionalArea: 4.0, dragCoefficient: 2.2);
        var solution = spacecraft.Propagate(new Window(start, start.AddDays(7.0)), options);
        Console.WriteLine($"{(solution.GetStateVector(state.Epoch).Position - state.Position).Magnitude():F3} m from the state given");
        #endregion
    }

    // docs/reference/propagators.md, "Cancellation"
    internal static void Block07(Spacecraft spacecraft, Window window)
    {
        #region docs/reference/propagators.md:7
        // Inputs: spacecraft (Spacecraft), window (Window)
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var solution = spacecraft.Propagate(window, PropagationOptions.Default, cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Not propagated: no stored state, and the next Propagate re-arms the spacecraft
        }

        // A task of the synchronous call, cancelled with the token
        var task = Task.Run(() => spacecraft.Propagate(window, cancellationToken: cts.Token), cts.Token);
        #endregion
    }
}
