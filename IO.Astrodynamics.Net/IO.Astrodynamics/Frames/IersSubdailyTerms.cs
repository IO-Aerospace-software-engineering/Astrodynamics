// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;

namespace IO.Astrodynamics.Frames;

/// <summary>
/// The sub-daily corrections of the polar motion and of UT1 (#993, choice D of design PR #1011), added to the daily EOP
/// after their interpolation as the IERS Conventions (2010) ask (§5.5.1.1, §5.5.3.1): the ocean tides of Tables 8.2a/b
/// (x_p, y_p) and 8.3a/b (UT1), the 71 terms of <c>PMUT1_OCEANS</c> of the IERS program <c>interp.f</c>; the diurnal
/// libration of the pole of Table 5.1a, the 10 terms of <c>PM_GRAVI</c> of <c>interp.f</c>; and the semi-diurnal libration
/// of UT1 of Table 5.1b, the 11 terms of the Conventions' <c>UTLIBR</c>, which <c>interp.f</c> does not call. This is a
/// derived work of those routines, neither IERS Conventions software nor distributed or endorsed by the IERS Conventions
/// Center; the coefficients are theirs (<see cref="IersSubdailyTermsData"/>), the evaluation is the library's.
/// </summary>
/// <remarks>
/// <para>
/// <b>How it differs from the routines.</b> The three sums are one loop over the 71 arguments of <c>PMUT1_OCEANS</c>, each
/// a combination (−3 to 3) of GMST + π and the five Delaunay arguments: the coefficients of <c>PM_GRAVI</c> are added to
/// the x_p, y_p coefficients of their argument, and the terms of <c>UTLIBR</c> are evaluated with the ocean term of their
/// argument (every libration argument is an ocean argument). The sine and cosine of each argument are the product of the powers of
/// e^{i·arg} of the six fundamental arguments ("by products"), 6 <see cref="System.Math.SinCos"/> per epoch instead of 71.
/// </para>
/// <para>
/// <b>The arguments.</b> Those of <c>PMUT1_OCEANS</c> (interp.f's polynomials, Ω with −6962890.2665″/cy) for the ocean and
/// <c>PM_GRAVI</c> terms; <c>PM_GRAVI</c>'s own l′, whose T³ term has the opposite sign, is not computed: its ten terms have
/// no l′ (a multiplier of 0), and <c>PM_GRAVI</c> on the ocean arguments is <c>PM_GRAVI</c> bit for bit. <c>UTLIBR</c>
/// takes FUNDARG's arguments (Ω with −6962890.5431″/cy, corrected in 2009) and its own GMST: evaluated on interp.f's
/// arguments it would differ from <c>UTLIBR</c> by up to 3.7e-6 µs (1.7e-9 m, 1990 to 2040), so each of its terms is
/// turned by the difference δ of its own argument from interp.f's (0.28″ per century of Ω times its multiplier, 1.1e-6 rad
/// at most from 1990 to 2040), the sine and cosine of δ by their Taylor series to the third order (an error of δ⁴/24,
/// below 1e-16 for |δ| below 1e-4 rad, about 35 centuries from J2000).
/// </para>
/// <para>
/// Against gfortran on 100000 epochs from 1990 to 2040 (tools/subdaily_eop_reference, mode library): within 1.8e-12 µas
/// in x_p, y_p and 1.4e-13 µs in UT1, about 0.9 µs per call on Linux x64, nothing allocated.
/// </para>
/// <para>
/// <b>The time argument.</b> Every term takes the MJD of UTC, as <c>interp.f</c> gives its series' MJD (UTC for finals2000A
/// and C04) to <c>PMUT1_OCEANS</c> and <c>PM_GRAVI</c>, and <c>UTLIBR</c> the same MJD. The Conventions' strict scales (GMST
/// from UT1, the Delaunay arguments from TT) differ from it by at most 0.26 µas and 0.025 µs from 1990 to 2040
/// (tools/subdaily_eop_reference).
/// </para>
/// <para>
/// Agreement with the gfortran-compiled routines (<c>PMUT1_OCEANS</c> + <c>PM_GRAVI</c>, <c>PMUT1_OCEANS</c> + <c>UTLIBR</c>)
/// at the rounding of the sums: see <c>IersSubdailyTermsTests</c>. Thread-safe and allocation-free: the tables are read
/// only, the work arrays are on the stack.
/// </para>
/// </remarks>
internal static class IersSubdailyTerms
{
    // The constants of interp.f: secrad = 2 halfpi / (180 · 3600), halfpi = 1.5707963267948966
    private const double HalfPi = 1.5707963267948966;
    private const double SecRad = 2.0 * HalfPi / (180.0 * 3600.0);

    // The constants of UTLIBR.F and FUNDARG.F
    private const double TwoPi = 6.283185307179586476925287;
    private const double Pi = 3.141592653589793238462643;
    private const double Das2R = 4.848136811095359935899141e-6;
    private const double TurnAs = 1296000.0;
    private const double Rad2Sec = 86400.0 / TwoPi;

    // gfortran's default REAL literal -0.0000062 of the GMST cubic term of UTLIBR.F, single precision widened
    private static readonly double GmstCubicSingle = (double)-0.0000062f;

    /// <summary>One arcsecond in radians, the conversion of the x_p, y_p of the routines.</summary>
    private const double ArcsecondToRadian = System.Math.PI / 648000.0;

    private const int ArgumentCount = 6;

    /// <summary>The highest |multiplier| of an argument in the tables, checked by the generator of the data.</summary>
    private const int MaximumMultiplier = 3;

    private const int PowerCount = 2 * MaximumMultiplier + 1;

    private static readonly int TermCount = IersSubdailyTermsData.OceanTermCount;

    // Per term, the six multipliers of (GMST + π, l, l', F, D, Ω), offset by MaximumMultiplier into the power tables
    private static readonly int[] PowerIndex;

    // Per term: x_p sin, x_p cos, y_p sin, y_p cos (µas: ocean + pole libration), UT1 sin, UT1 cos (µs: ocean)
    private static readonly double[] Coefficients;

    // Per term, the row of UTLIBR of its argument, -1 for none; per row of UTLIBR, UT1 sin, UT1 cos (µs)
    private static readonly int[] Ut1LibrationRow;
    private static readonly double[] Ut1LibrationCoefficients;

    static IersSubdailyTerms()
    {
        var oceanMultipliers = IersSubdailyTermsData.OceanMultipliers;
        var ocean = IersSubdailyTermsData.OceanCoefficients;
        PowerIndex = new int[TermCount * ArgumentCount];
        Coefficients = new double[TermCount * 6];
        for (int j = 0; j < TermCount; j++)
        {
            for (int k = 0; k < ArgumentCount; k++)
                PowerIndex[j * ArgumentCount + k] = k * PowerCount + MaximumMultiplier + oceanMultipliers[j * ArgumentCount + k];
            for (int c = 0; c < 6; c++)
                Coefficients[j * 6 + c] = ocean[j * 6 + c];
        }

        var pole = IersSubdailyTermsData.PoleLibrationCoefficients;
        var poleMultipliers = IersSubdailyTermsData.PoleLibrationMultipliers;
        for (int j = 0; j < IersSubdailyTermsData.PoleLibrationTermCount; j++)
        {
            int k = OceanTermOf(poleMultipliers.Slice(j * ArgumentCount, ArgumentCount));
            for (int c = 0; c < 4; c++)
                Coefficients[k * 6 + c] += pole[j * 4 + c];
        }

        var ut1 = IersSubdailyTermsData.Ut1LibrationCoefficients;
        var ut1Multipliers = IersSubdailyTermsData.Ut1LibrationMultipliers;
        Ut1LibrationRow = new int[TermCount];
        Array.Fill(Ut1LibrationRow, -1);
        Ut1LibrationCoefficients = new double[2 * IersSubdailyTermsData.Ut1LibrationTermCount];
        for (int j = 0; j < IersSubdailyTermsData.Ut1LibrationTermCount; j++)
        {
            int k = OceanTermOf(ut1Multipliers.Slice(j * ArgumentCount, ArgumentCount));
            if (Ut1LibrationRow[k] >= 0)
                throw new InvalidOperationException("Two rows of the UT1 libration share an argument.");
            Ut1LibrationRow[k] = j;
            Ut1LibrationCoefficients[2 * j] = ut1[2 * j];
            Ut1LibrationCoefficients[2 * j + 1] = ut1[2 * j + 1];
        }
    }

    private static int OceanTermOf(ReadOnlySpan<sbyte> multipliers)
    {
        var ocean = IersSubdailyTermsData.OceanMultipliers;
        for (int j = 0; j < TermCount; j++)
        {
            if (ocean.Slice(j * ArgumentCount, ArgumentCount).SequenceEqual(multipliers))
                return j;
        }

        throw new InvalidOperationException("A libration argument of the sub-daily EOP tables is not one of the ocean arguments.");
    }

    /// <summary>
    /// The sub-daily corrections at an epoch: the ocean tides and the libration of the pole of <c>interp.f</c>
    /// (<c>PMUT1_OCEANS</c> + <c>PM_GRAVI</c>) and the ocean tides of <c>interp.f</c> and the libration of <c>UTLIBR</c> in UT1.
    /// </summary>
    /// <param name="mjdUtc">The epoch as a modified Julian date of UTC (the MJD of the EOP series).</param>
    /// <param name="xp">The correction of x_p, in radians.</param>
    /// <param name="yp">The correction of y_p, in radians.</param>
    /// <param name="ut1">The correction of UT1 (and so of UT1 − UTC), in seconds.</param>
    internal static void Evaluate(double mjdUtc, out double xp, out double yp, out double ut1)
    {
        double t = (mjdUtc - 51544.5) / 36525.0;
        Span<double> arg = stackalloc double[ArgumentCount];
        InterpArguments(t, arg);

        // e^{i p arg_k} for p = -3 .. 3, at k * PowerCount + 3 + p
        Span<double> re = stackalloc double[ArgumentCount * PowerCount];
        Span<double> im = stackalloc double[ArgumentCount * PowerCount];
        for (int k = 0; k < ArgumentCount; k++)
        {
            var (s1, c1) = System.Math.SinCos(arg[k]);
            int b = k * PowerCount + MaximumMultiplier;
            re[b] = 1.0;
            im[b] = 0.0;
            for (int p = 1; p <= MaximumMultiplier; p++)
            {
                re[b + p] = re[b + p - 1] * c1 - im[b + p - 1] * s1;
                im[b + p] = re[b + p - 1] * s1 + im[b + p - 1] * c1;
                re[b - p] = re[b + p];
                im[b - p] = -im[b + p];
            }
        }

        // The arguments of UTLIBR less interp.f's, each reduced to (-π, π]
        Span<double> delta = stackalloc double[ArgumentCount];
        UtlibrArguments(t, delta);
        for (int k = 0; k < ArgumentCount; k++)
        {
            double d = delta[k] - arg[k];
            if (d > Pi)
                d -= TwoPi;
            else if (d < -Pi)
                d += TwoPi;
            delta[k] = d;
        }

        var powerIndex = PowerIndex;
        var coefficients = Coefficients;
        var librationRow = Ut1LibrationRow;
        var libration = Ut1LibrationCoefficients;
        var multipliers = IersSubdailyTermsData.OceanMultipliers;
        double sx = 0.0, sy = 0.0, su = 0.0;
        for (int j = 0; j < TermCount; j++)
        {
            int b = j * ArgumentCount;
            int q = powerIndex[b];
            double c = re[q], s = im[q];
            for (int k = 1; k < ArgumentCount; k++)
            {
                q = powerIndex[b + k];
                double cr = c * re[q] - s * im[q];
                s = c * im[q] + s * re[q];
                c = cr;
            }

            int a = j * 6;
            sx += coefficients[a] * s + coefficients[a + 1] * c;
            sy += coefficients[a + 2] * s + coefficients[a + 3] * c;
            su += coefficients[a + 4] * s + coefficients[a + 5] * c;

            // The libration of UT1 of this argument, on UTLIBR's own argument: turned by the difference of the two
            int l = librationRow[j];
            if (l >= 0)
            {
                double dj = 0.0;
                for (int k = 0; k < ArgumentCount; k++)
                    dj += multipliers[b + k] * delta[k];
                double d2 = dj * dj;
                double cd = 1.0 - 0.5 * d2;
                double sd = dj - dj * d2 / 6.0;
                double cl = c * cd - s * sd;
                double sl = s * cd + c * sd;
                su += libration[2 * l] * sl + libration[2 * l + 1] * cl;
            }
        }

        xp = sx * 1.0e-6 * ArcsecondToRadian;
        yp = sy * 1.0e-6 * ArcsecondToRadian;
        ut1 = su * 1.0e-6;
    }

    // The arguments of PMUT1_OCEANS (interp.f): GMST + π from the IAU 1982 polynomial in arcseconds, the Delaunay arguments
    // of Simon et al. with interp.f's Ω; T**3 and T**4 as gfortran computes them (T² · T, T² · T²)
    private static void InterpArguments(double t, Span<double> arg)
    {
        double t2 = t * t, t3 = t2 * t, t4 = t2 * t2;
        arg[0] = (67310.54841 + (876600.0 * 3600.0 + 8640184.812866) * t + 0.093104 * t2 - 6.2e-6 * t3) * 15.0 + 648000.0;
        arg[0] = arg[0] % 1296000.0 * SecRad;
        arg[1] = (-0.00024470 * t4 + 0.051635 * t3 + 31.8792 * t2 + 1717915923.2178 * t + 485868.249036) % 1296000.0 * SecRad;
        arg[2] = (-0.00001149 * t4 + 0.000136 * t3 - 0.5532 * t2 + 129596581.0481 * t + 1287104.79305) % 1296000.0 * SecRad;
        arg[3] = (0.00000417 * t4 - 0.001037 * t3 - 12.7512 * t2 + 1739527262.8478 * t + 335779.526232) % 1296000.0 * SecRad;
        arg[4] = (-0.00003169 * t4 + 0.006593 * t3 - 6.3706 * t2 + 1602961601.2090 * t + 1072260.70369) % 1296000.0 * SecRad;
        arg[5] = (-0.00005939 * t4 + 0.007702 * t3 + 7.4722 * t2 - 6962890.2665 * t + 450160.398036) % 1296000.0 * SecRad;
    }

    // The arguments of UTLIBR.F: its GMST + π (seconds modulo a day, gfortran's single-precision cubic term) and the
    // Delaunay arguments of FUNDARG.F, in its Horner form
    private static void UtlibrArguments(double t, Span<double> arg)
    {
        double gmst = (67310.54841 + t * ((8640184.812866 + 3155760000.0) + t * (0.093104 + t * GmstCubicSingle))) % 86400.0;
        arg[0] = (gmst / Rad2Sec + Pi) % TwoPi;
        arg[1] = (485868.249036 + t * (1717915923.2178 + t * (31.8792 + t * (0.051635 + t * (-0.00024470))))) % TurnAs * Das2R;
        arg[2] = (1287104.79305 + t * (129596581.0481 + t * (-0.5532 + t * (0.000136 + t * (-0.00001149))))) % TurnAs * Das2R;
        arg[3] = (335779.526232 + t * (1739527262.8478 + t * (-12.7512 + t * (-0.001037 + t * 0.00000417)))) % TurnAs * Das2R;
        arg[4] = (1072260.70369 + t * (1602961601.2090 + t * (-6.3706 + t * (0.006593 + t * (-0.00003169))))) % TurnAs * Das2R;
        arg[5] = (450160.398036 + t * (-6962890.5431 + t * (7.4722 + t * (0.007702 + t * (-0.00005939))))) % TurnAs * Das2R;
    }
}
