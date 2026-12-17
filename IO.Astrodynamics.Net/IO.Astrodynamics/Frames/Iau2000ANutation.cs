// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;

namespace IO.Astrodynamics.Frames;

/// <summary>
/// The IAU 2000A nutation (Mathews, Herring and Buffett 2002; IERS Conventions 2010, §5.5.4, Tables 5.3a and 5.3b) of
/// SOFA <c>iauNut00a</c>: 678 luni-solar and 687 planetary terms of <see cref="Iau2000ANutationData"/>, with
/// <c>iauNut00a</c>'s own arguments (the IERS 2003 l, F, Ω and the MHB2000 l', D for the luni-solar part; the linear
/// MHB2000 l, F, D, Ω and Neptune, the IERS 2003 Mercury to Uranus and pA for the planetary part), evaluated by table
/// (<see cref="HarmonicTable"/>): one SinCos per fundamental argument, 5 + 13, instead of one Sin and one Cos per term
/// (#993, choice A of the design: about 8.7e-19 rad from the term-by-term sum in X and Y).
/// </summary>
/// <remarks>
/// Thread-safe and allocation-free: the tables are immutable statics, the cos and sin of an epoch stack allocated.
/// </remarks>
internal static class Iau2000ANutation
{
    // SOFA's constants (sofam.h), so that the arguments are those of iauNut00a to the bit
    private const double Das2R = 4.848136811095359935899141e-6;
    private const double D2Pi = 6.283185307179586476925287;
    private const double TurnAs = 1296000.0;

    // 0.1 microarcsecond to radians, as iauNut00a's U2R
    private const double U2R = Das2R / 1e7;

    private static readonly double[] LuniSolarAmplitudes = Iau2000ANutationData.LuniSolarAmplitudes;
    private static readonly double[] PlanetaryAmplitudes = Iau2000ANutationData.PlanetaryAmplitudes;
    private static readonly HarmonicTable LuniSolar = new(Iau2000ANutationData.LuniSolarMultipliers, 5);
    private static readonly HarmonicTable Planetary = new(Iau2000ANutationData.PlanetaryMultipliers, 13);

    /// <summary>
    /// The IAU 2000A nutation of <c>iauNut00a</c>, without the P03 adjustments, in radians.
    /// </summary>
    /// <param name="t">Julian centuries TT since J2000.0.</param>
    internal static (double dpsi, double deps) Nut00a(double t)
    {
        Span<double> arguments = stackalloc double[13];

        // Luni-solar part
        arguments[0] = (485868.249036 + t * (1717915923.2178 + t * (31.8792 + t * (0.051635 + t * -0.00024470)))) % TurnAs * Das2R;
        arguments[1] = (1287104.79305 + t * (129596581.0481 + t * (-0.5532 + t * (0.000136 + t * -0.00001149)))) % TurnAs * Das2R;
        arguments[2] = (335779.526232 + t * (1739527262.8478 + t * (-12.7512 + t * (-0.001037 + t * 0.00000417)))) % TurnAs * Das2R;
        arguments[3] = (1072260.70369 + t * (1602961601.2090 + t * (-6.3706 + t * (0.006593 + t * -0.00003169)))) % TurnAs * Das2R;
        arguments[4] = (450160.398036 + t * (-6962890.5431 + t * (7.4722 + t * (0.007702 + t * -0.00005939)))) % TurnAs * Das2R;

        Span<double> harmonics = stackalloc double[LuniSolar.EntryCount];
        LuniSolar.Fill(arguments[..5], harmonics);
        double[] a = LuniSolarAmplitudes;
        double dp = 0.0, de = 0.0;
        for (int i = LuniSolar.TermCount - 1; i >= 0; i--)
        {
            int c = 6 * i;
            var (carg, sarg) = LuniSolar.Term(i, harmonics);
            dp += (a[c] + a[c + 1] * t) * sarg + a[c + 2] * carg;
            de += (a[c + 3] + a[c + 4] * t) * carg + a[c + 5] * sarg;
        }

        double dpsiLuniSolar = dp * U2R, depsLuniSolar = de * U2R;

        // Planetary part
        arguments[0] = (2.35555598 + 8328.6914269554 * t) % D2Pi;
        arguments[1] = (1.627905234 + 8433.466158131 * t) % D2Pi;
        arguments[2] = (5.198466741 + 7771.3771468121 * t) % D2Pi;
        arguments[3] = (2.18243920 - 33.757045 * t) % D2Pi;
        arguments[4] = (4.402608842 + 2608.7903141574 * t) % D2Pi;
        arguments[5] = (3.176146697 + 1021.3285546211 * t) % D2Pi;
        arguments[6] = (1.753470314 + 628.3075849991 * t) % D2Pi;
        arguments[7] = (6.203480913 + 334.0612426700 * t) % D2Pi;
        arguments[8] = (0.599546497 + 52.9690962641 * t) % D2Pi;
        arguments[9] = (0.874016757 + 21.3299104960 * t) % D2Pi;
        arguments[10] = (5.481293872 + 7.4781598567 * t) % D2Pi;
        arguments[11] = (5.321159000 + 3.8127774000 * t) % D2Pi;
        arguments[12] = (0.024381750 + 0.00000538691 * t) * t;

        Span<double> planetaryHarmonics = stackalloc double[Planetary.EntryCount];
        Planetary.Fill(arguments, planetaryHarmonics);
        double[] p = PlanetaryAmplitudes;
        dp = 0.0;
        de = 0.0;
        for (int i = Planetary.TermCount - 1; i >= 0; i--)
        {
            int c = 4 * i;
            var (carg, sarg) = Planetary.Term(i, planetaryHarmonics);
            dp += p[c] * sarg + p[c + 1] * carg;
            de += p[c + 2] * sarg + p[c + 3] * carg;
        }

        return (dpsiLuniSolar + dp * U2R, depsLuniSolar + de * U2R);
    }

    /// <summary>
    /// The IAU 2000A nutation with the P03 adjustments of <c>iauNut06a</c>, in radians:
    /// dpsi (1 + 0.4697e-6 + fj2), deps (1 + fj2), fj2 = −2.7774e-6 t.
    /// </summary>
    /// <param name="t">Julian centuries TT since J2000.0.</param>
    internal static (double dpsi, double deps) Nut06a(double t)
    {
        double fj2 = -2.7774e-6 * t;
        var (dp, de) = Nut00a(t);
        return (dp + dp * (0.4697e-6 + fj2), de + de * fj2);
    }
}
