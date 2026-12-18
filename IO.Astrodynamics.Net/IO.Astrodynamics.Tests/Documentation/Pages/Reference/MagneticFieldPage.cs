// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

// The C# examples of docs/reference/magnetic-field.md, compiled (#705). Each csharp block of the page is the region
// "docs/reference/magnetic-field.md:<n>" of one method, n its rank among the page's csharp blocks; the parameters of a method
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

/// <summary>The C# examples of docs/reference/magnetic-field.md, one method per block (#705).</summary>
internal static class MagneticFieldPage
{
    // docs/reference/magnetic-field.md, the opening example
    internal static void Block01(Spacecraft spacecraft, Time epoch, Window window, string path)
    {
        #region docs/reference/magnetic-field.md:1
        // Inputs: spacecraft (Spacecraft), epoch (Time), window (Window), path (string)
        // The coefficient table of the IGRF generation you choose, as IAGA and NCEI publish it (igrf14coeffs.txt)
        var igrf = GeomagneticModel.Load(path);

        // The field at the spacecraft: in the Earth's frame, north, east and down, and in the spacecraft's frame (a magnetometer)
        MagneticField b = spacecraft.GetMagneticField(epoch, igrf);
        Console.WriteLine($"|B| = {b.Magnitude * 1e9:F1} nT, D = {b.Declination * Constants.Rad2Deg:F2}°, I = {b.Inclination * Constants.Rad2Deg:F2}°");
        Vector3 inIcrf = b.ToFrame(Frame.ICRF);

        // The South Atlantic Anomaly as the windows below 23 µT, at a step of 60 s
        var saa = spacecraft.FindMagneticFieldWindows(window, RelationalOperator.LessThan, 23e-6, igrf,
            new WindowSearchOptions { Step = TimeSpan.FromSeconds(60.0) });

        // The field at geodetic coordinates on WGS84 (Paris, 35 m above the ellipsoid)
        MagneticField paris = igrf.GetField(new Planetodetic(0.0409, 0.8527, 35.0, ReferenceEllipsoid.Wgs84), epoch);
        #endregion
    }
}
