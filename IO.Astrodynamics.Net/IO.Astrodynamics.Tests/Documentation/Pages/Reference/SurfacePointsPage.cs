// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

// The C# examples of docs/reference/surface-points.md, compiled (#705). Each csharp block of the page is the region
// "docs/reference/surface-points.md:<n>" of one method, n its rank among the page's csharp blocks; the parameters of a
// method give the inputs of a block that continues an earlier one, as the comment opening the block names them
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

/// <summary>The C# examples of docs/reference/surface-points.md, one method per block (#705).</summary>
internal static class SurfacePointsPage
{
    // docs/reference/surface-points.md, "Surface points"
    internal static void Block01(Instrument camera, CelestialBody earth, Time epoch)
    {
        #region docs/reference/surface-points.md:1
        // Inputs: camera (Instrument), earth (CelestialBody), epoch (Time)
        // camera: an instrument of a spacecraft that has an attitude (from the kernels, propagated with a plan, or given one)
        var hit = camera.BoresightIntercept(epoch, earth, Aberration.CnS);      // null when the boresight misses the Earth
        if (hit != null)
        {
            var (longitude, latitude, altitude) = hit.Planetodetic;              // on the Earth's geodetic datum
            var light = hit.GetIllumination();                                   // lit by the Sun
            Console.WriteLine($"{longitude} {latitude} {altitude} {light.Incidence} {light.Emission} {light.Phase}");
        }

        var footprint = camera.GetFootprint(epoch, earth, Aberration.CnS);       // 32 points on the boundary of the field
        if (!footprint.IsComplete)
        {
            // the limb crosses the field: the directions that miss the Earth are left out of footprint.Boundary
        }
        #endregion
    }
}
