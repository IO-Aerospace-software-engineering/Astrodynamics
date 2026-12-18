// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

// The C# examples of docs/reference/geoid.md, compiled (#705). Each csharp block of the page is the region
// "docs/reference/geoid.md:<n>" of one method, n its rank among the page's csharp blocks; the parameters of a method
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

/// <summary>The C# examples of docs/reference/geoid.md, one method per block (#705).</summary>
internal static class GeoidPage
{
    // docs/reference/geoid.md, "Example"
    internal static void Block01(Site site, double longitude, double latitude)
    {
        #region docs/reference/geoid.md:1
        // Inputs: site (Site), longitude (double), latitude (double)
        var egm2008 = GeoidModel.Load("egm2008_2.5min.isg");          // NGA's EGM2008 grid, converted (below)
        double msl = egm2008.GetHeightAboveGeoid(site.Planetodetic);   // the site's altitude above mean sea level, m
        double n = egm2008.GetUndulation(longitude, latitude);         // N on the model's datum (WGS84), NGA's value, m

        // The coordinates of a launch pad given by a map: WGS84 longitude and latitude, 12 m above mean sea level
        var pad = egm2008.ToPlanetodetic(longitude, latitude, 12.0);   // h = H + N, carrying WGS84
        #endregion
    }

    // docs/reference/geoid.md, "Example": a regional model
    internal static void Block02(Planetodetic point)
    {
        #region docs/reference/geoid.md:2
        // Inputs: point (Planetodetic)
        // A national hybrid model (a height datum of levelling), regional: Covers says where it holds a value
        var national = GeoidModel.Load("national-model.isg");
        if (national.Covers(point.Longitude, point.Latitude, point.Datum))
        {
            double height = national.GetHeightAboveGeoid(point);       // a height of national.HeightDatum
        }
        #endregion
    }
}
