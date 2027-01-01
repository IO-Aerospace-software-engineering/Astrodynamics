// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

// The C# examples of docs/reference/space-track.md, compiled (#705). Each csharp block of the page is the region
// "docs/reference/space-track.md:<n>" of one method, n its rank among the page's csharp blocks; the parameters of a method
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
using IO.Astrodynamics.SpaceTrack;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Tle = IO.Astrodynamics.OrbitalParameters.Tle;

namespace DocumentationPageSamples.Reference;

/// <summary>The C# examples of docs/reference/space-track.md, one method per block (#705).</summary>
internal static class SpaceTrackPage
{
    // docs/reference/space-track.md, "The two files"
    internal static (string Trajectory, string Notification) Block01(Spacecraft spacecraft, PropagationSolution solution, Window window, Time encounter)
    {
        #region docs/reference/space-track.md:1
        // Inputs: spacecraft (Spacecraft, with one DeltaVManeuver in RTN in its plan), solution (PropagationSolution, of its
        // propagation over the window), window (Window), encounter (Time), the date of the encounter that the maneuver avoids
        const string account = "EXAMPLE"; // The name of the operator's account on space-track.org
        const int number = 99999; // The catalogue number of the satellite

        // The trajectory, with the maneuver in it
        Oem trajectory = spacecraft.ToOem(window, TimeSpan.FromSeconds(60), new OemExportOptions
        {
            Originator = account,
            ReferenceFrame = CcsdsReferenceFrame.EME2000,
            MillisecondDates = true
        });
        string trajectoryFile = SpaceTrackFileNames.ForEphemeris(number, spacecraft.Name, window.StartDate, SpaceTrackEphemerisKind.Special, "mnvr");
        trajectory.Save(trajectoryFile, new CcsdsWriteOptions { Format = CcsdsFormat.Kvn, NumberFormat = CcsdsNumberFormat.FixedDecimals });

        // The notification of the maneuver
        ExecutedManeuver executed = solution.Maneuvers.Single();
        var burn = (DeltaVManeuver)executed.Definition;
        var maneuver = new NotifiedManeuver(executed.ThrustWindow.StartDate, executed.ThrustWindow.Length, burn.Components,
            ManeuverPurpose.CollisionAvoidance, ManeuverStatus.Predicted)
        {
            Id = "COLA-1",
            Tca = encounter,
            EphemerisFileName = trajectoryFile
        };
        var notification = new ManeuverNotification(account, spacecraft.Name, number, window.StartDate, [maneuver]);
        notification.Save(SpaceTrackFileNames.ForNotification(notification));
        #endregion
        return (trajectoryFile, SpaceTrackFileNames.ForNotification(notification));
    }

    // docs/reference/space-track.md, "What an alert says in its comments"
    internal static CdmNotes Block02(Cdm cdm)
    {
        #region docs/reference/space-track.md:2
        // Inputs: cdm (Cdm)
        CdmNotes notes = CdmNotes.Read(cdm);
        CdmObjectNotes other = notes.Object2;
        if (other.HardBodyRadiusMeters is { } radius)
        {
            Console.WriteLine($"Radius {radius} m, from {other.HardBodyRadiusSource}{(other.IsUsualServiceRadius ? ", a usual value" : "")}");
        }

        if (other.TrackingIssues != TrackingIssues.None)
        {
            Console.WriteLine($"Look at the observations: {other.TrackingIssues}");
            Console.WriteLine($"Last one {other.LastObservationAge?.TotalDays:F1} days before the encounter, weighted residual up to {other.MaximumWeightedRms}");
        }
        #endregion
        return notes;
    }

    // docs/reference/space-track.md, "The public list"
    internal static PublicConjunctionList Block03(string path)
    {
        #region docs/reference/space-track.md:3
        // Inputs: path (string), the file downloaded from the site
        PublicConjunctionList list = PublicConjunctionList.Load(path);
        foreach (PublicConjunction encounter in list.LatestByEncounter())
        {
            Console.WriteLine($"{encounter.Object1.Name} and {encounter.Object2.Name}, {encounter.Tca}: {encounter.MissDistanceMeters} m, probability {encounter.CollisionProbability}");
        }

        foreach (UnreadRow row in list.UnreadRows)
        {
            Console.WriteLine($"Row {row.Row} not read. {row.Reason}");
        }
        #endregion
        return list;
    }
}
