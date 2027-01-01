// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// Model files built from EGM2008_to70_TideFree for the tests of the degree check of the geopotential (#689): the file
/// with explicit zero rows beyond degree 70, or with rows removed.
/// </summary>
internal static class GeopotentialTestModels
{
    /// <summary>The path of EGM2008_to70_TideFree in the test data.</summary>
    internal const string To70Path = "Data/SolarSystem/EGM2008_to70_TideFree";

    /// <summary>The GM of EGM2008, in the TT seconds of its publication.</summary>
    internal static readonly GravitationalParameter Egm2008Gm = new(3.986004415e14, TimeScale.TT);

    /// <summary>A file read as a gravity model of the Earth without its tides, with the constants of EGM2008 unless others are given.</summary>
    internal static GeopotentialModelParameters OfEarth(string path, int degree, double? gm = null, double radius = 6378136.3) =>
        new(path, degree, PlanetsAndMoons.Earth, Frames.Frame.ITRF93,
            gm.HasValue ? new GravitationalParameter(gm.Value, TimeScale.TT) : Egm2008Gm, radius, SolidTide.None);

    /// <summary>A stream read as a gravity model of the Earth without its tides, with the constants of EGM2008 unless others are given.</summary>
    internal static GeopotentialModelParameters OfEarth(Stream stream, int degree, double? gm = null, double radius = 6378136.3) =>
        new(stream, degree, PlanetsAndMoons.Earth, Frames.Frame.ITRF93,
            gm.HasValue ? new GravitationalParameter(gm.Value, TimeScale.TT) : Egm2008Gm, radius, SolidTide.None);

    /// <summary>
    /// The coefficients of EGM2008 given to the Moon, in the frame of its body, with a GM in TDB and a radius: a field of
    /// known departure from the sphere, not a model of the Moon.
    /// </summary>
    internal static GeopotentialModelParameters OfMoon(int degree, double gm, double radius) =>
        new(To70Path, degree, PlanetsAndMoons.Moon, PlanetsAndMoons.MoonBody.Frame, new GravitationalParameter(gm, TimeScale.TDB), radius,
            SolidTide.None);

    /// <summary>The highest degree of EGM2008_to70_TideFree.</summary>
    internal const int To70Degree = 70;

    /// <summary>
    /// EGM2008_to70_TideFree followed by explicit zero rows for every (n, m) with 70 &lt; n ≤ <paramref name="degree"/>:
    /// a complete model file of that degree whose harmonics beyond 70 are zeros.
    /// </summary>
    internal static MemoryStream PaddedTo(int degree)
    {
        var text = new StringBuilder(File.ReadAllText(To70Path));
        if (text.Length > 0 && text[^1] != '\n')
        {
            text.Append('\n');
        }

        for (int n = To70Degree + 1; n <= degree; n++)
        {
            for (int m = 0; m <= n; m++)
            {
                text.Append(string.Format(CultureInfo.InvariantCulture,
                    "{0,5}{1,5}    0.000000000000000D+00    0.000000000000000D+00    0.0000000000D+00    0.0000000000D+00\n",
                    n, m));
            }
        }

        return new MemoryStream(Encoding.ASCII.GetBytes(text.ToString()));
    }

    /// <summary>EGM2008_to70_TideFree without the rows of the given (n, m) pairs.</summary>
    internal static MemoryStream Without(params (int n, int m)[] removed)
    {
        var lines = File.ReadAllLines(To70Path).Where(line =>
        {
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return fields.Length < 2 || !removed.Contains((int.Parse(fields[0], CultureInfo.InvariantCulture),
                int.Parse(fields[1], CultureInfo.InvariantCulture)));
        });
        return new MemoryStream(Encoding.ASCII.GetBytes(string.Join("\n", lines) + "\n"));
    }
}
