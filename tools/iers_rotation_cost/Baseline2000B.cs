using IO.Astrodynamics.Frames;

namespace IersRotationCost;

/// <summary>
/// A copy of the library's present chain (IO.Astrodynamics/Frames/Iau2006Model.cs, Iau2006FundamentalArguments.cs and
/// TirsFrame.ComputeOrientation, 2026-12-16): IAU 2006 precession (Fukushima-Williams angles), IAU 2000B nutation (77
/// terms) with the P03 adjustments, the CIP X, Y from the NPB matrix, the CIO locator s of iauS06, Q(X, Y, s) and R3(ERA).
/// The coefficient tables are the library's files themselves (linked in the project). <see cref="Program"/> checks that
/// this copy is the library bit for bit before it measures anything.
/// </summary>
internal static class Baseline2000B
{
    internal const double DAS2R = Math.PI / (180.0 * 3600.0);
    internal const double TwoPi = 2.0 * Math.PI;

    internal static (double gamb, double phib, double psib, double epsa) FukushimaWilliamsAngles(double t)
    {
        double gamb = ((-0.052928 + (10.556378 + (0.4932044 + (-0.00031238 + (-0.000002788 + 0.0000000260 * t) * t) * t) * t) * t)) * DAS2R;
        double phib = (84381.412819 + (-46.811016 + (0.0511268 + (0.00053289 + (-0.000000440 - 0.0000000176 * t) * t) * t) * t) * t) * DAS2R;
        double psib = (-0.041775 + (5038.481484 + (1.5584175 + (-0.00018522 + (-0.000026452 - 0.0000000148 * t) * t) * t) * t) * t) * DAS2R;
        double epsa = (84381.406 + (-46.836769 + (-0.0001831 + (0.00200340 + (-0.000000576 - 0.0000000434 * t) * t) * t) * t) * t) * DAS2R;
        return (gamb, phib, psib, epsa);
    }

    internal static Rotation3 FukushimaWilliams(double gamb, double phib, double psi, double eps) =>
        Rotation3.X(eps)
            .Multiply(Rotation3.Z(psi))
            .Multiply(Rotation3.X(-phib))
            .Multiply(Rotation3.Z(-gamb));

    internal static (double dpsi, double deps) Nutation(double t)
    {
        double l = SimonArgument(485868.249036, 1717915923.2178, t);
        double lp = SimonArgument(1287104.79305, 129596581.0481, t);
        double f = SimonArgument(335779.526232, 1739527262.8478, t);
        double d = SimonArgument(1072260.70369, 1602961601.2090, t);
        double om = SimonArgument(450160.398036, -6962890.5431, t);

        double dpsi = 0.0;
        double deps = 0.0;
        for (int i = Iau2006NutationData.LuniSolarTerms.Length - 1; i >= 0; i--)
        {
            var term = Iau2006NutationData.LuniSolarTerms[i];
            double arg = (term.nl * l + term.nlp * lp + term.nf * f + term.nd * d + term.nom * om) % TwoPi;
            double sinArg = Math.Sin(arg);
            double cosArg = Math.Cos(arg);
            dpsi += (term.sp + term.spt * t) * sinArg + term.cp * cosArg;
            deps += (term.ce + term.cet * t) * cosArg + term.se * sinArg;
        }

        dpsi = dpsi * Iau2006NutationData.U + Iau2006NutationData.DpsiPlanetaryBias * DAS2R * 1e-6;
        deps = deps * Iau2006NutationData.U + Iau2006NutationData.DepsPlanetaryBias * DAS2R * 1e-6;
        return P03(t, dpsi, deps);
    }

    /// <summary>The P03 adjustments of iauNut06a, written as the library writes them.</summary>
    internal static (double dpsi, double deps) P03(double t, double dpsi, double deps)
    {
        double fj2 = -2.7774e-6 * t;
        dpsi += dpsi * (0.4697e-6 + fj2);
        deps += deps * fj2;
        return (dpsi, deps);
    }

    private static double SimonArgument(double constantArcsec, double rateArcsecPerCentury, double t)
    {
        const double turnArcsec = 1296000.0;
        return (constantArcsec + rateArcsecPerCentury * t) % turnArcsec * DAS2R;
    }

    internal static Rotation3 Npb(double t)
    {
        var (gamb, phib, psib, epsa) = FukushimaWilliamsAngles(t);
        var (dpsi, deps) = Nutation(t);
        return FukushimaWilliams(gamb, phib, psib + dpsi, epsa + deps);
    }

    internal static (double X, double Y) CipXY(double t)
    {
        var npb = Npb(t);
        return (npb.M20, npb.M21);
    }

    /// <summary>The CIO locator s (iauS06), as the library's Iau2006Model.CioLocator.</summary>
    internal static double CioLocator(double t, double x, double y)
    {
        Span<double> fa = stackalloc double[8];
        fa[0] = LibraryArguments.MoonMeanAnomaly(t);
        fa[1] = LibraryArguments.SunMeanAnomaly(t);
        fa[2] = LibraryArguments.MoonMeanArgumentOfLatitude(t);
        fa[3] = LibraryArguments.MeanElongation(t);
        fa[4] = LibraryArguments.MoonAscendingNodeLongitude(t);
        fa[5] = LibraryArguments.LambdaVenus(t);
        fa[6] = LibraryArguments.LambdaEarth(t);
        fa[7] = LibraryArguments.GeneralPrecession(t);

        Span<double> w = stackalloc double[6];
        Iau2006CioLocatorData.Polynomial.CopyTo(w);
        for (int k = 0; k < Iau2006CioLocatorData.Series.Length; k++)
        {
            var terms = Iau2006CioLocatorData.Series[k];
            for (int i = terms.Length - 1; i >= 0; i--)
            {
                var term = terms[i];
                double a = term.l * fa[0] + term.lp * fa[1] + term.f * fa[2] + term.d * fa[3]
                           + term.om * fa[4] + term.lve * fa[5] + term.le * fa[6] + term.pa * fa[7];
                w[k] += term.s * Math.Sin(a) + term.c * Math.Cos(a);
            }
        }

        double sPlusHalfXy = w[0] + (w[1] + (w[2] + (w[3] + (w[4] + w[5] * t) * t) * t) * t) * t;
        return sPlusHalfXy * DAS2R * 1e-6 - x * y / 2.0;
    }

    /// <summary>Q(X, Y, s), GCRS → CIRS (iauC2ixys), as the library's Iau2006Model.PrecessionNutation.</summary>
    internal static Rotation3 PrecessionNutation(double x, double y, double s)
    {
        double r2 = x * x + y * y;
        double e = (r2 > 0.0) ? Math.Atan2(y, x) : 0.0;
        double d = Math.Atan(Math.Sqrt(r2 / (1.0 - r2)));
        return Rotation3.Z(e + s)
            .Multiply(Rotation3.Y(-d))
            .Multiply(Rotation3.Z(-e));
    }

    internal static double EarthRotationAngle(double jdUt1High, double jdUt1Low)
    {
        double du = (jdUt1High - 2451545.0) + jdUt1Low;
        double f = (jdUt1High % 1.0) + (jdUt1Low % 1.0);
        double era = TwoPi * (f + 0.7790572732640 + 0.00273781191135448 * du);
        era %= TwoPi;
        if (era < 0.0) era += TwoPi;
        return era;
    }

    /// <summary>
    /// TIRS → ICRF of X, Y, s and UT1 as TirsFrame.ComputeOrientation forms it (before its quaternion): Qᵀ · Z(ERA).
    /// Its transpose is GCRS → TIRS, SOFA's iauC2tcio(iauC2ixys(X, Y, s), ERA, I).
    /// </summary>
    internal static Rotation3 TirsToIcrf(double x, double y, double s, double ut1DaysFromJ2000)
    {
        var qt = PrecessionNutation(x, y, s);
        double era = EarthRotationAngle(2451545.0, ut1DaysFromJ2000);
        return qt.Transpose().Multiply(Rotation3.Z(era));
    }

    /// <summary>One TIRS orientation of the present model at TT centuries t and UT1 days from J2000.</summary>
    internal static Rotation3 Tirs(double t, double ut1DaysFromJ2000)
    {
        var (x, y) = CipXY(t);
        double s = CioLocator(t, x, y);
        return TirsToIcrf(x, y, s, ut1DaysFromJ2000);
    }
}

/// <summary>A copy of the library's Iau2006FundamentalArguments (IERS 2003, each reduced to [0, 2π)).</summary>
internal static class LibraryArguments
{
    private const double Arcsec2Rad = Math.PI / (180.0 * 3600.0);
    private const double TwoPi = 2.0 * Math.PI;

    private static double Normalize(double angle)
    {
        angle %= TwoPi;
        if (angle < 0) angle += TwoPi;
        return angle;
    }

    internal static double MoonMeanAnomaly(double t) =>
        Normalize((485868.249036 + t * (1717915923.2178 + t * (31.8792 + t * (0.051635 + t * -0.00024470)))) * Arcsec2Rad);

    internal static double SunMeanAnomaly(double t) =>
        Normalize((1287104.793048 + t * (129596581.0481 + t * (-0.5532 + t * (0.000136 + t * -0.00001149)))) * Arcsec2Rad);

    internal static double MoonMeanArgumentOfLatitude(double t) =>
        Normalize((335779.526232 + t * (1739527262.8478 + t * (-12.7512 + t * (-0.001037 + t * 0.00000417)))) * Arcsec2Rad);

    internal static double MeanElongation(double t) =>
        Normalize((1072260.703692 + t * (1602961601.2090 + t * (-6.3706 + t * (0.006593 + t * -0.00003169)))) * Arcsec2Rad);

    internal static double MoonAscendingNodeLongitude(double t) =>
        Normalize((450160.398036 + t * (-6962890.5431 + t * (7.4722 + t * (0.007702 + t * -0.00005939)))) * Arcsec2Rad);

    internal static double LambdaVenus(double t) => Normalize(3.176146697 + 1021.3285546211 * t);

    internal static double LambdaEarth(double t) => Normalize(1.753470314 + 628.3075849991 * t);

    internal static double GeneralPrecession(double t) => 0.024381750 * t + 0.00000538691 * t * t;
}
