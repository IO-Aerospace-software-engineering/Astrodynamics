// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

// The C# examples of docs/reference/oem.md, compiled (#705). Each csharp block of the page is the region
// "docs/reference/oem.md:<n>" of one method, n its rank among the page's csharp blocks; the parameters of a method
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

/// <summary>The C# examples of docs/reference/oem.md, one method per block (#705).</summary>
internal static class OemPage
{
    // docs/reference/oem.md, "The trajectory of a spacecraft"
    internal static Oem Block01(Spacecraft spacecraft, Window window)
    {
        #region docs/reference/oem.md:1
        // Inputs: spacecraft (Spacecraft, propagated over the window), window (Window)
        Oem oem = spacecraft.ToOem(window, TimeSpan.FromSeconds(60), new OemExportOptions
        {
            Originator = "MyOpsCenter",
            ReferenceFrame = CcsdsReferenceFrame.EME2000
        });

        // The text form; without the option, Save writes the XML form
        oem.Save("plan.oem", new CcsdsWriteOptions { Format = CcsdsFormat.Kvn });

        // Either form is read, told by what the document holds
        Oem read = Oem.Load("plan.oem");
        StateVector state = read.GetStateVector(window.StartDate.AddMinutes(10));
        #endregion
        return read;
    }

    // docs/reference/oem.md, "A state at any date"
    internal static void Block02(Oem read)
    {
        #region docs/reference/oem.md:2
        // Inputs: read (Oem)
        foreach (OemSegment block in read.Segments)
        {
            Console.WriteLine($"{block.Metadata.StartTime:O} to {block.Metadata.StopTime:O}, {block.States.Count} states");
            foreach (StateVector tabulated in block.ToStateVectors())
            {
                Console.WriteLine($"{tabulated.Epoch}: {tabulated.Position} m, covariance {(tabulated.Covariance == null ? "absent" : "given")}");
            }
        }
        #endregion
    }

    // docs/reference/oem.md, "Writing a message"
    internal static string Block03()
    {
        #region docs/reference/oem.md:3
        var start = new DateTime(2026, 3, 1, 12, 0, 0);
        var metadata = new OemMetadata("SAT", "2024-001A", "EARTH", "GCRF", "UTC", start, start.AddSeconds(60),
            interpolation: "HERMITE", interpolationDegree: 3);
        OemStateVector[] states =
        [
            new(start, 6778.0, 0.0, 0.0, 0.0, 7.668636, 0.0),
            new(start.AddSeconds(60), 6762.388653, 459.764832, 0.0, -0.520178, 7.650973, 0.0)
        ];
        var built = new Oem(CcsdsHeader.Create("MyOpsCenter"), [new OemSegment(metadata, states)]);
        string text = built.ToKvn();
        #endregion
        return text;
    }
}
