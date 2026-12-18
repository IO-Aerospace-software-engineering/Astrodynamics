// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

// The C# examples of docs/reference/sites.md, compiled (#705). Each csharp block of the page is the region
// "docs/reference/sites.md:<n>" of one method, n its rank among the page's csharp blocks; the parameters of a method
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

/// <summary>The C# examples of docs/reference/sites.md, one method per block (#705).</summary>
internal static class SitesPage
{
    // docs/reference/sites.md, "Illumination"
    internal static void Block01(Window window, TimeSpan step, Site site, CelestialBody moon)
    {
        #region docs/reference/sites.md:1
        // Inputs: window (Window), step (TimeSpan), site (Site), moon (CelestialBody)
        var windows = GeometryFinder.FindWindows(window,
            t => site.IlluminationEmission(t, moon, Aberration.None), RelationalOperator.LessThan, Constants.HalfPi, new WindowSearchOptions { Step = step });
        #endregion
    }

    // docs/reference/sites.md, "Example"
    internal static void Block02(CelestialBody earth, Time epoch, CelestialBody moon)
    {
        #region docs/reference/sites.md:2
        // Inputs: earth and moon (CelestialBody), epoch (Time)
        var goldstone = new Site(13, "DSS-13", earth);
        var mySite = new Site(100, "MySite", earth,
            new Planetodetic(-117.0 * Constants.Deg2Rad, 34.0 * Constants.Deg2Rad, 1000.0));
        var horizontal = mySite.GetHorizontalCoordinates(epoch, moon, Aberration.LT);

        // The windows of the site within 400000 km of the Moon, the observer, with LT: one window, 2024-01-01 09:42:24.997 to
        // 14:20:43.029 TDB, as CSPICE's spkcpt_c corrects the site (#489)
        var windows = moon.FindDistanceWindows(
            new Window(new Time(2024, 1, 1, TimeScale.TDB), new Time(2024, 1, 2, TimeScale.TDB)),
            mySite, RelationalOperator.LessThan, 400000000,
            new WindowSearchOptions { Step = TimeSpan.FromMinutes(10), Aberration = Aberration.LT });
        #endregion
    }

    // docs/reference/sites.md, "Topocentric states" (#997)
    internal static (TopocentricState Enu, TopocentricState Ned, double RangeRate, IReadOnlyList<Window> Closest, IReadOnlyList<Window> Slow) Block03(
        Site site, ILocalizable spacecraft, Time epoch, Window window)
    {
        #region docs/reference/sites.md:3
        // Inputs: site (Site), spacecraft (ILocalizable), epoch (Time), window (Window)
        // The state of the spacecraft in East-North-Up, geometric: its position (m), velocity (m/s), range and range rate
        var enu = site.GetTopocentricState(epoch, spacecraft);
        var ned = site.GetTopocentricState(epoch, spacecraft, Aberration.LT, TopocentricAxes.NorthEastDown);

        // The azimuth, the elevation, the range and the range rate of one read
        var (azimuth, elevation, range, rangeRate, _) = site.GetHorizontalCoordinates(epoch, spacecraft, Aberration.LT);

        // The closest points of the passes: the local minima of the range
        var closest = site.FindHorizontalWindows(window, spacecraft, HorizontalCoordinate.Range, RelationalOperator.LocalMin, 0.0,
            new WindowSearchOptions { Step = TimeSpan.FromSeconds(30), Aberration = Aberration.LT });

        // The windows where the target approaches or recedes slower than 1 km/s: the correction in the quantity, not in the
        // options, which GeometryFinder.FindWindows refuses
        var slow = GeometryFinder.FindWindows(window,
            t => System.Math.Abs(site.GetHorizontalCoordinates(t, spacecraft, Aberration.LT).RangeRate),
            RelationalOperator.LessThan, 1000.0, new WindowSearchOptions { Step = TimeSpan.FromSeconds(30) });
        #endregion
        return (enu, ned, rangeRate, closest, slow);
    }

    // docs/reference/sites.md, "The datum of the coordinates"
    internal static void Block04(CelestialBody earth, StateVector state)
    {
        #region docs/reference/sites.md:4
        // Inputs: earth (CelestialBody), state (StateVector about the Earth)
        // A launch pad from its GPS coordinates
        var pad = new Site(1, "PAD", earth,
            new Planetodetic(-80.6 * Constants.Deg2Rad, 28.6 * Constants.Deg2Rad, 3.0, ReferenceEllipsoid.Wgs84));
        // The coordinates of a spacecraft as a GPS receiver gives them: WGS84, the Earth's geodetic datum
        Planetodetic gps = state.ToPlanetodetic();
        // On the PCK ellipsoid of the Earth, its shape
        Planetodetic onShape = state.ToPlanetodetic(ReferenceEllipsoid.Of(earth));
        // The same point, about 0.4 m higher above the PCK ellipsoid than above WGS84
        Planetodetic converted = gps.ToDatum(ReferenceEllipsoid.Of(earth));
        #endregion
    }
}
