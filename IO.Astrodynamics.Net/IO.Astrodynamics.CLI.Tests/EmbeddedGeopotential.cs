// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using IO.Astrodynamics.Body;
using IO.Astrodynamics.CLI.Commands;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.CLI.Tests;

/// <summary>The gravity model of the Earth the CLI embeds, built here with the constants of EGM2008 written out.</summary>
internal static class EmbeddedGeopotential
{
    internal static GeopotentialModelParameters OfDegree(int degree)
    {
        using var stream = typeof(PropagateCommand).Assembly.GetManifestResourceStream("IO.Astrodynamics.CLI.Data.EGM2008_to100_TideFree.txt")!;
        return new GeopotentialModelParameters(stream, degree, IO.Astrodynamics.SolarSystemObjects.PlanetsAndMoons.Earth,
            IO.Astrodynamics.Frames.Frame.ITRF93, new GravitationalParameter(3.986004415e14, TimeScale.TT), 6378136.3,
            IO.Astrodynamics.Physics.SolidTide.Iers2010(IO.Astrodynamics.Physics.TideSystem.TideFree));
    }
}
