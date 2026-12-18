// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Math;

namespace IO.Astrodynamics.Surface;

/// <summary>
/// The two surface points of CSPICE's <c>subpnt_c</c> on a body's ellipsoid, in the body-fixed frame of its radii
/// (#996): the point nearest a position (<c>nearpt_c</c>, <c>NEAR POINT/ELLIPSOID</c>) and the point on the line from a
/// position to the centre (<c>surfpt_c</c> toward the centre, <c>INTERCEPT/ELLIPSOID</c>). Triaxial ellipsoids
/// included; no state.
/// </summary>
/// <remarks>
/// <para>
/// The near point is that of D. Eberly, "Distance from a point to an ellipse, an ellipsoid, or a hyperellipsoid",
/// Geometric Tools (2013, revised 2020), the method of the binary128 reference of <c>tools/geodetic_reference</c>
/// (confirmed by S. Guillet, 2026-10-24): the position reflected into the first octant, the axes sorted, the root of
/// Σ (rᵢ zᵢ / (s + rᵢ))² = 1 bisected to the resolution of a double, the degenerate positions (on a coordinate plane,
/// inside the evolute of a principal section) reduced to the ellipse of that section. A position inside the ellipsoid
/// has its nearest point too (<c>nearpt_c</c>'s); on the equatorial disc inside the evolute, where two points tie, the
/// one of positive z, as Eberly and the geodetic latitude of <c>recgeo_c</c>.
/// </para>
/// </remarks>
internal static class SubPointGeometry
{
    /// <summary>
    /// The point of the ellipsoid of semi-axes <paramref name="radii"/> (along x, y and z) nearest
    /// <paramref name="position"/>, and its signed distance to it (negative inside the ellipsoid), as <c>nearpt_c</c>.
    /// </summary>
    /// <param name="position">The position in the body-fixed frame of the radii, m.</param>
    /// <param name="radii">The semi-axes, m, finite and above 0.</param>
    /// <param name="altitude">The distance from the point to the position, negative inside the ellipsoid, m.</param>
    internal static Vector3 NearPoint(in Vector3 position, in Vector3 radii, out double altitude)
    {
        // Sort the axes in decreasing order, remembering where each came from
        Span<double> e = stackalloc double[3] { radii.X, radii.Y, radii.Z };
        Span<double> p = stackalloc double[3] { position.X, position.Y, position.Z };
        Span<int> order = stackalloc int[3] { 0, 1, 2 };
        Sort(e, order);

        Span<double> y = stackalloc double[3];
        Span<double> x = stackalloc double[3];
        for (int i = 0; i < 3; i++)
        {
            y[i] = System.Math.Abs(p[order[i]]);
        }

        NearPointFirstOctant(e[0], e[1], e[2], y[0], y[1], y[2], x);

        Span<double> result = stackalloc double[3];
        for (int i = 0; i < 3; i++)
        {
            result[order[i]] = CopySign(x[i], p[order[i]]);
        }

        var point = new Vector3(result[0], result[1], result[2]);
        double distance = (position - point).Magnitude();
        altitude = IsInside(position, radii) ? -distance : distance;
        return point;
    }

    /// <summary>
    /// The point of the ellipsoid of semi-axes <paramref name="radii"/> where the ray from <paramref name="position"/>
    /// toward the centre leaves or meets it, as <c>surfpt_c</c> toward the centre, the point of <c>subpnt_c</c>'s
    /// <c>INTERCEPT/ELLIPSOID</c>: the position scaled to the ellipsoid from outside, the opposite point from inside
    /// (the ray crosses the centre first; <c>subpnt_c</c>'s answer, measured, #996). The centre has none.
    /// </summary>
    /// <exception cref="InvalidOperationException">The position is the centre.</exception>
    internal static Vector3 Intercept(in Vector3 position, in Vector3 radii)
    {
        // Scale by the largest component first, so that the squares neither overflow nor underflow
        double scale = System.Math.Max(System.Math.Abs(position.X), System.Math.Max(System.Math.Abs(position.Y), System.Math.Abs(position.Z)));
        if (scale == 0.0)
        {
            throw new InvalidOperationException("The observer is at the centre of the body: it has no sub-observer point.");
        }

        double ux = position.X / scale / radii.X;
        double uy = position.Y / scale / radii.Y;
        double uz = position.Z / scale / radii.Z;
        double norm = System.Math.Sqrt(ux * ux + uy * uy + uz * uz);
        double k = (norm * scale < 1.0 ? -1.0 : 1.0) / (scale * norm);
        return new Vector3(position.X * k, position.Y * k, position.Z * k);
    }

    private static bool IsInside(in Vector3 position, in Vector3 radii)
    {
        double ux = position.X / radii.X;
        double uy = position.Y / radii.Y;
        double uz = position.Z / radii.Z;
        return ux * ux + uy * uy + uz * uz < 1.0;
    }

    private static double CopySign(double magnitude, double sign) => System.Math.CopySign(magnitude, sign);

    // Insertion sort of three axes in decreasing order, carrying their original indices
    private static void Sort(Span<double> e, Span<int> order)
    {
        for (int i = 1; i < 3; i++)
        {
            for (int j = i; j > 0 && e[j] > e[j - 1]; j--)
            {
                (e[j], e[j - 1]) = (e[j - 1], e[j]);
                (order[j], order[j - 1]) = (order[j - 1], order[j]);
            }
        }
    }

    // Eberly's ellipsoid case: e0 ≥ e1 ≥ e2 > 0 and y0, y1, y2 ≥ 0
    private static void NearPointFirstOctant(double e0, double e1, double e2, double y0, double y1, double y2, Span<double> x)
    {
        if (y2 > 0.0)
        {
            if (y1 > 0.0)
            {
                if (y0 > 0.0)
                {
                    double z0 = y0 / e0, z1 = y1 / e1, z2 = y2 / e2;
                    double g = z0 * z0 + z1 * z1 + z2 * z2 - 1.0;
                    if (g != 0.0)
                    {
                        double r0 = e0 / e2 * (e0 / e2), r1 = e1 / e2 * (e1 / e2);
                        double s = RootEllipsoid(r0, r1, z0, z1, z2, g);
                        x[0] = r0 * y0 / (s + r0);
                        x[1] = r1 * y1 / (s + r1);
                        x[2] = y2 / (s + 1.0);
                    }
                    else
                    {
                        x[0] = y0;
                        x[1] = y1;
                        x[2] = y2;
                    }
                }
                else
                {
                    x[0] = 0.0;
                    NearPointEllipse(e1, e2, y1, y2, out x[1], out x[2]);
                }
            }
            else
            {
                x[1] = 0.0;
                if (y0 > 0.0)
                {
                    NearPointEllipse(e0, e2, y0, y2, out x[0], out x[2]);
                }
                else
                {
                    x[0] = 0.0;
                    x[2] = e2;
                }
            }

            return;
        }

        // On the plane z = 0: inside the evolute of the section, the point leaves the plane
        double denom0 = e0 * e0 - e2 * e2;
        double denom1 = e1 * e1 - e2 * e2;
        double numer0 = e0 * y0;
        double numer1 = e1 * y1;
        if (numer0 < denom0 && numer1 < denom1)
        {
            double xde0 = numer0 / denom0;
            double xde1 = numer1 / denom1;
            double discr = 1.0 - xde0 * xde0 - xde1 * xde1;
            if (discr > 0.0)
            {
                x[0] = e0 * xde0;
                x[1] = e1 * xde1;
                x[2] = e2 * System.Math.Sqrt(discr);
                return;
            }
        }

        x[2] = 0.0;
        NearPointEllipse(e0, e1, y0, y1, out x[0], out x[1]);
    }

    // Eberly's ellipse case: e0 ≥ e1 > 0 and y0, y1 ≥ 0
    private static void NearPointEllipse(double e0, double e1, double y0, double y1, out double x0, out double x1)
    {
        if (y1 > 0.0)
        {
            if (y0 > 0.0)
            {
                double z0 = y0 / e0, z1 = y1 / e1;
                double g = z0 * z0 + z1 * z1 - 1.0;
                if (g != 0.0)
                {
                    double r0 = e0 / e1 * (e0 / e1);
                    double s = RootEllipse(r0, z0, z1, g);
                    x0 = r0 * y0 / (s + r0);
                    x1 = y1 / (s + 1.0);
                }
                else
                {
                    x0 = y0;
                    x1 = y1;
                }
            }
            else
            {
                x0 = 0.0;
                x1 = e1;
            }

            return;
        }

        double numer0 = e0 * y0;
        double denom0 = e0 * e0 - e1 * e1;
        if (numer0 < denom0)
        {
            double xde0 = numer0 / denom0;
            x0 = e0 * xde0;
            x1 = e1 * System.Math.Sqrt(1.0 - xde0 * xde0);
        }
        else
        {
            x0 = e0;
            x1 = 0.0;
        }
    }

    private static double RootEllipse(double r0, double z0, double z1, double g)
    {
        double n0 = r0 * z0;
        double s0 = z1 - 1.0;
        double s1 = g < 0.0 ? 0.0 : RobustLength(n0, z1, 0.0) - 1.0;
        return Bisect(s0, s1, s => Square(n0 / (s + r0)) + Square(z1 / (s + 1.0)) - 1.0);
    }

    private static double RootEllipsoid(double r0, double r1, double z0, double z1, double z2, double g)
    {
        double n0 = r0 * z0, n1 = r1 * z1;
        double s0 = z2 - 1.0;
        double s1 = g < 0.0 ? 0.0 : RobustLength(n0, n1, z2) - 1.0;
        return Bisect(s0, s1, s => Square(n0 / (s + r0)) + Square(n1 / (s + r1)) + Square(z2 / (s + 1.0)) - 1.0);
    }

    // The root of a decreasing function on [s0, s1], bisected until the midpoint equals a bound
    private static double Bisect(double s0, double s1, Func<double, double> g)
    {
        double s = s0;
        for (int i = 0; i < 2200; i++)
        {
            s = 0.5 * (s0 + s1);
            if (s == s0 || s == s1)
            {
                break;
            }

            double value = g(s);
            if (value > 0.0)
            {
                s0 = s;
            }
            else if (value < 0.0)
            {
                s1 = s;
            }
            else
            {
                break;
            }
        }

        return s;
    }

    private static double RobustLength(double a, double b, double c)
    {
        double m = System.Math.Max(System.Math.Abs(a), System.Math.Max(System.Math.Abs(b), System.Math.Abs(c)));
        if (m == 0.0)
        {
            return 0.0;
        }

        double u = a / m, v = b / m, w = c / m;
        return m * System.Math.Sqrt(u * u + v * v + w * w);
    }

    private static double Square(double v) => v * v;
}
