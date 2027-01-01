// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

// The C# examples of docs/reference/state-vector.md, compiled (#705). Each csharp block of the page is the region
// "docs/reference/state-vector.md:<n>" of one method, n its rank among the page's csharp blocks; the parameters of a method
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

/// <summary>The C# examples of docs/reference/state-vector.md, one method per block (#705).</summary>
internal static class StateVectorPage
{
    // docs/reference/state-vector.md, "Constructor"
    internal static void Block01(CelestialBody earth, Time epoch)
    {
        #region docs/reference/state-vector.md:1
        // Inputs: earth (CelestialBody), epoch (Time)
        var sv = new StateVector(
            new Vector3(6800000.0, 0.0, 0.0),
            new Vector3(0.0, 8000.0, 0.0),
            earth, epoch);
        #endregion
    }

    // docs/reference/state-vector.md, "Constructor"
    internal static void Block02(Vector3 position, Vector3 velocity, CelestialBody earth, Time epoch)
    {
        #region docs/reference/state-vector.md:2
        // Inputs: position and velocity (Vector3), earth (CelestialBody), epoch (Time)
        var inEarthFrame = new StateVector(position, velocity, earth, epoch, Frame.ITRF93);
        #endregion
    }

    // docs/reference/state-vector.md, "Constructor"
    internal static void Block03(Vector3 position, Vector3 velocity, CelestialBody earth, Time epoch, Matrix covarianceMatrix)
    {
        #region docs/reference/state-vector.md:3
        // Inputs: position and velocity (Vector3), earth (CelestialBody), epoch (Time), covarianceMatrix (Matrix)
        var sv = new StateVector(position, velocity, earth, epoch, covarianceMatrix);
        #endregion
    }

    // docs/reference/state-vector.md, "The Error of the Air"
    internal static void Block04(StateVector state, CelestialBody earth)
    {
        #region docs/reference/state-vector.md:4
        // Inputs: state (StateVector, with its covariance), earth (CelestialBody)
        // The density known to 15 %; an air twice as dense would move the object by 130 m down, 42 km along its track and 5 m across it
        var error = new AtmosphereError(earth, relativeDensityError: 0.15,
            positionSensitivityRtn: new Vector3(-130.0, 42000.0, 5.0), velocitySensitivityRtn: new Vector3(-46.0, 0.07, 0.09));
        var known = state.WithAtmosphereError(error);
        Console.WriteLine(known.AtmosphereError.IsNone);
        #endregion
    }
}
