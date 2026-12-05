// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.CLI.Tests;

/// <summary>
/// The planetocentric coordinates of a position of #777, written out: CSPICE <c>reclat_c</c>'s latitude, that of the
/// components divided by the largest of their magnitudes (NAIF, reclat.f; bit for bit <c>reclat_c</c>'s on glibc), the
/// correctly rounded longitude atan2(y, x), 0 on the polar axis, and the radius; the expected values of the sub-points
/// the tool prints.
/// </summary>
internal static class ReclatReference
{
    internal static Coordinates.Planetocentric Of(Vector3 p)
    {
        double big = System.Math.Max(System.Math.Abs(p.X), System.Math.Max(System.Math.Abs(p.Y), System.Math.Abs(p.Z)));
        if (big == 0.0)
        {
            return new Coordinates.Planetocentric(0.0, 0.0, 0.0);
        }

        double x = p.X / big, y = p.Y / big, z = p.Z / big;
        double longitude = p.X == 0.0 && p.Y == 0.0 ? 0.0 : System.Math.Atan2(p.Y, p.X);
        return new Coordinates.Planetocentric(longitude, System.Math.Atan2(z, System.Math.Sqrt(x * x + y * y)), p.Magnitude());
    }
}
