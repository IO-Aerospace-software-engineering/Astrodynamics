// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

// The C# examples of docs/reference/impulse-maneuvers.md, compiled (#705). Each csharp block of the page is the region
// "docs/reference/impulse-maneuvers.md:<n>" of one method, n its rank among the page's csharp blocks; the parameters of a method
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

/// <summary>The C# examples of docs/reference/impulse-maneuvers.md, one method per block (#705).</summary>
internal static class ImpulseManeuversPage
{
    // docs/reference/impulse-maneuvers.md, "DeltaVManeuver"
    internal static void Block01(Spacecraft spacecraft, Window window)
    {
        #region docs/reference/impulse-maneuvers.md:1
        // Inputs: spacecraft (Spacecraft), with one engine and its fuel, and window (Window)
        // 12 m/s along the track an hour after the start, then 3 m/s along the normal to the orbit at a TT date
        var burn = new DeltaVManeuver(window.StartDate.AddHours(1.0), new Vector3(0.0, 12.0, 0.0), DeltaVAxes.Rtn);
        var correction = new DeltaVManeuver(window.StartDate.ToTT().AddHours(2.0), new Vector3(0.0, 0.0, 3.0), DeltaVAxes.Rtn);
        spacecraft.SetManeuvers(burn, correction);

        var solution = spacecraft.Propagate(window, new PropagationOptions());
        foreach (var executed in solution.Maneuvers)
        {
            var after = solution.GetStateVector(executed.Epoch);
            Console.WriteLine($"{executed.Epoch}: {executed.DeltaV.Magnitude()} m/s, {executed.FuelBurned} kg, then {after.Velocity}");
        }
        #endregion
    }

    // docs/reference/impulse-maneuvers.md, "DeltaVManeuver"
    internal static void Block02(Spacecraft spacecraft, Window window)
    {
        #region docs/reference/impulse-maneuvers.md:2
        // Inputs: spacecraft (Spacecraft), with its plan, and window (Window)
        try
        {
            spacecraft.Propagate(window, new PropagationOptions());
        }
        catch (MissedManeuverException e)
        {
            int place = spacecraft.Maneuvers.ToList().IndexOf(e.Maneuver);
            Console.WriteLine($"Burn {place}, of {e.Epoch}: {e.Reason}, {e.BlockingManeuver?.GetType().Name} until {e.BlockingWindowEnd}");
        }
        #endregion
    }

    // docs/reference/impulse-maneuvers.md, "Example"
    internal static void Block03(CelestialBody earth, Engine engine, Spacecraft spacecraft, Window window, CelestialItem[] perturbingBodies)
    {
        #region docs/reference/impulse-maneuvers.md:3
        // Inputs: earth (CelestialBody), engine (Engine), spacecraft (Spacecraft), window (Window), perturbingBodies
        //   (CelestialItem[])
        // Raise the apogee radius to 42,164 km (meters), at the first perigee after J2000 TDB.
        var maneuver = new ApogeeHeightManeuver(
            42164000.0,
            engine,
            Time.J2000Tdb,
            TimeSpan.Zero,
            earth);

        spacecraft.SetManeuvers(maneuver);
        var solution = spacecraft.Propagate(window, new PropagationOptions { ThirdBodies = perturbingBodies });
        #endregion
    }
}
