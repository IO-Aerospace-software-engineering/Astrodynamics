// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

// The C# examples of docs/reference/conjunction-assessment.md, compiled (#705). Each csharp block of the page is the region
// "docs/reference/conjunction-assessment.md:<n>" of one method, n its rank among the page's csharp blocks; the parameters of a method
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

/// <summary>The C# examples of docs/reference/conjunction-assessment.md, one method per block (#705).</summary>
internal static class ConjunctionAssessmentPage
{
    // docs/reference/conjunction-assessment.md, "Catalogue objects"
    internal static void Block01(Spacecraft protectedSpacecraft, Tle tle, Window window)
    {
        #region docs/reference/conjunction-assessment.md:1
        // Inputs: protectedSpacecraft (Spacecraft), tle (TLE of a debris), window (Window)
        var debris = TrackedObject.FromTle(tle, hardBodyRadiusMeters: 1.0, objectType: ObjectType.Debris);
        var encounter = ConjunctionAssessment.Analyze(protectedSpacecraft, debris, window);
        Console.WriteLine(encounter.EncounterState.SecondaryTrajectory); // Sgp4
        #endregion
    }

    // docs/reference/conjunction-assessment.md, "The probability a better knowledge could reach"
    internal static void Block02(EncounterCase encounter)
    {
        #region docs/reference/conjunction-assessment.md:2
        // Inputs: encounter (EncounterCase)
        double? now = encounter.ProbabilityOfCollision;
        double? couldReach = CollisionProbability.ScaledMax(encounter);
        Console.WriteLine($"Pc {now:E2}, up to {couldReach:E2} if the orbits were better known");
        #endregion
    }

    // docs/reference/conjunction-assessment.md, "The probability with another size"
    internal static void Block03(EncounterCase encounter)
    {
        #region docs/reference/conjunction-assessment.md:3
        // Inputs: encounter (EncounterCase)
        double assumed = encounter.CollisionRisk.CombinedHardBodyRadiusMeters;
        foreach (double radius in new[] { assumed / 2.0, assumed, 2.0 * assumed })
        {
            Console.WriteLine($"{radius:F1} m: {CollisionProbability.WithRadius(encounter, radius):E2}");
        }
        #endregion
    }

    // docs/reference/conjunction-assessment.md, "Stop an analysis"
    internal static void Block04(Spacecraft protectedSpacecraft, Spacecraft secondarySpacecraft, Window window)
    {
        #region docs/reference/conjunction-assessment.md:4
        // Inputs: protectedSpacecraft and secondarySpacecraft (Spacecraft), window (Window)
        var options = ConjunctionAnalysisOptions.Default with { SingleCovarianceMaximumDistanceMeters = 25_000.0 };
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var encounter = ConjunctionAssessment.Analyze(protectedSpacecraft, secondarySpacecraft, window, options, limit.Token);
            var study = ConjunctionAssessment.EvaluateAvoidance(encounter, cancellationToken: limit.Token);
            Console.WriteLine($"{encounter}: {study.Options.Count} burns");
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("Stopped after 30 s");
        }
        #endregion
    }

    // docs/reference/conjunction-assessment.md, "Example"
    internal static void Block05(Spacecraft protectedSpacecraft, Spacecraft secondarySpacecraft, Time epoch)
    {
        #region docs/reference/conjunction-assessment.md:5
        // Inputs: protectedSpacecraft and secondarySpacecraft (Spacecraft), epoch (Time)
        var encounter = ConjunctionAssessment.Analyze(
            protectedSpacecraft,
            secondarySpacecraft,
            new Window(epoch, epoch.AddMinutes(10.0)));

        Console.WriteLine($"Miss distance: {encounter.EncounterState.MissDistanceMeters:F1} m");
        Console.WriteLine($"Pc: {encounter.CollisionRisk.ProbabilityOfCollision:E3}");
        #endregion
    }
}
