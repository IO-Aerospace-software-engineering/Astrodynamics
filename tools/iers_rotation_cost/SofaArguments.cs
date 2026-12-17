namespace IersRotationCost;

/// <summary>
/// The fundamental arguments of the IERS Conventions 2003 as SOFA writes them (iauFa*03: <c>fmod</c> without reduction
/// to [0, 2π), SOFA's own DAS2R and D2PI), and the MHB2000 arguments of iauNut00a, so that the prototypes of the IAU
/// 2000A series reproduce SOFA to the bit.
/// </summary>
internal static class SofaArguments
{
    internal const double DAS2R = 4.848136811095359935899141e-6;
    internal const double D2PI = 6.283185307179586476925287;
    internal const double TURNAS = 1296000.0;

    internal static double Fal03(double t) =>
        (485868.249036 + t * (1717915923.2178 + t * (31.8792 + t * (0.051635 + t * (-0.00024470))))) % TURNAS * DAS2R;

    internal static double Falp03(double t) =>
        (1287104.793048 + t * (129596581.0481 + t * (-0.5532 + t * (0.000136 + t * (-0.00001149))))) % TURNAS * DAS2R;

    internal static double Faf03(double t) =>
        (335779.526232 + t * (1739527262.8478 + t * (-12.7512 + t * (-0.001037 + t * (0.00000417))))) % TURNAS * DAS2R;

    internal static double Fad03(double t) =>
        (1072260.703692 + t * (1602961601.2090 + t * (-6.3706 + t * (0.006593 + t * (-0.00003169))))) % TURNAS * DAS2R;

    internal static double Faom03(double t) =>
        (450160.398036 + t * (-6962890.5431 + t * (7.4722 + t * (0.007702 + t * (-0.00005939))))) % TURNAS * DAS2R;

    internal static double Fame03(double t) => (4.402608842 + 2608.7903141574 * t) % D2PI;
    internal static double Fave03(double t) => (3.176146697 + 1021.3285546211 * t) % D2PI;
    internal static double Fae03(double t) => (1.753470314 + 628.3075849991 * t) % D2PI;
    internal static double Fama03(double t) => (6.203480913 + 334.0612426700 * t) % D2PI;
    internal static double Faju03(double t) => (0.599546497 + 52.9690962641 * t) % D2PI;
    internal static double Fasa03(double t) => (0.874016757 + 21.3299104960 * t) % D2PI;
    internal static double Faur03(double t) => (5.481293872 + 7.4781598567 * t) % D2PI;
    internal static double Fane03(double t) => (5.311886287 + 3.8133035638 * t) % D2PI;
    internal static double Fapa03(double t) => (0.024381750 + 0.00000538691 * t) * t;

    /// <summary>The 14 arguments of iauXy06: l, l', F, D, Ω, Mercury to Neptune, pA.</summary>
    internal static void Iers2003(double t, Span<double> fa)
    {
        fa[0] = Fal03(t);
        fa[1] = Falp03(t);
        fa[2] = Faf03(t);
        fa[3] = Fad03(t);
        fa[4] = Faom03(t);
        fa[5] = Fame03(t);
        fa[6] = Fave03(t);
        fa[7] = Fae03(t);
        fa[8] = Fama03(t);
        fa[9] = Faju03(t);
        fa[10] = Fasa03(t);
        fa[11] = Faur03(t);
        fa[12] = Fane03(t);
        fa[13] = Fapa03(t);
    }

    /// <summary>The luni-solar arguments of iauNut00a: l (IERS 2003), l' (MHB2000), F (IERS 2003), D (MHB2000), Ω (IERS 2003).</summary>
    internal static void Nut00aLuniSolar(double t, Span<double> fa)
    {
        fa[0] = Fal03(t);
        fa[1] = (1287104.79305 + t * (129596581.0481 + t * (-0.5532 + t * (0.000136 + t * (-0.00001149))))) % TURNAS * DAS2R;
        fa[2] = Faf03(t);
        fa[3] = (1072260.70369 + t * (1602961601.2090 + t * (-6.3706 + t * (0.006593 + t * (-0.00003169))))) % TURNAS * DAS2R;
        fa[4] = Faom03(t);
    }

    /// <summary>
    /// The planetary arguments of iauNut00a: l, F, D, Ω of MHB2000 (linear), Mercury to Uranus (IERS 2003), Neptune
    /// (MHB2000), pA (IERS 2003).
    /// </summary>
    internal static void Nut00aPlanetary(double t, Span<double> fa)
    {
        fa[0] = (2.35555598 + 8328.6914269554 * t) % D2PI;
        fa[1] = (1.627905234 + 8433.466158131 * t) % D2PI;
        fa[2] = (5.198466741 + 7771.3771468121 * t) % D2PI;
        fa[3] = (2.18243920 - 33.757045 * t) % D2PI;
        fa[4] = Fame03(t);
        fa[5] = Fave03(t);
        fa[6] = Fae03(t);
        fa[7] = Fama03(t);
        fa[8] = Faju03(t);
        fa[9] = Fasa03(t);
        fa[10] = Faur03(t);
        fa[11] = (5.321159000 + 3.8127774000 * t) % D2PI;
        fa[12] = Fapa03(t);
    }
}
