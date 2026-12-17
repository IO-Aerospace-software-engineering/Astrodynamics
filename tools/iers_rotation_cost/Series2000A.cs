using IO.Astrodynamics.Frames;

namespace IersRotationCost;

/// <summary>
/// The IAU 2000A nutation of SOFA iauNut00a (678 luni-solar + 687 planetary terms) with the P03 adjustments of iauNut06a,
/// the series of route R1. Three evaluations of the same series:
/// <list type="bullet">
/// <item><see cref="Nut00a"/>: SOFA's operations in SOFA's order, a Sin and a Cos per term (expected bit for bit iauNut00a);</item>
/// <item><see cref="Nut00aSinCos"/>: the same, with one <see cref="Math.SinCos"/> per term;</item>
/// <item><see cref="Nut00aTable"/>: the cos and sin of each term from <see cref="HarmonicTable"/>, no reduction of the
/// argument, no Sin or Cos per term.</item>
/// </list>
/// </summary>
internal sealed class Nutation2000A
{
    private const double U2R = SofaArguments.DAS2R / 1e7;

    private static readonly int[] LsM = Nutation2000AData.LuniSolarMultipliers;
    private static readonly double[] LsA = Nutation2000AData.LuniSolarAmplitudes;
    private static readonly int[] PlM = Nutation2000AData.PlanetaryMultipliers;
    private static readonly double[] PlA = Nutation2000AData.PlanetaryAmplitudes;
    private static readonly int Nls = LsM.Length / 5;
    private static readonly int Npl = PlM.Length / 13;

    private readonly HarmonicTable _luniSolar = new(LsM, 5);
    private readonly HarmonicTable _planetary = new(PlM, 13);

    internal HarmonicTable LuniSolarTable => _luniSolar;
    internal HarmonicTable PlanetaryTable => _planetary;

    /// <summary>iauNut00a, operation for operation.</summary>
    internal static (double dpsi, double deps) Nut00a(double t)
    {
        Span<double> a = stackalloc double[13];
        SofaArguments.Nut00aLuniSolar(t, a);
        double el = a[0], elp = a[1], f = a[2], d = a[3], om = a[4];
        double dp = 0.0, de = 0.0;
        for (int i = Nls - 1; i >= 0; i--)
        {
            int m = 5 * i, c = 6 * i;
            double arg = ((double)LsM[m] * el + (double)LsM[m + 1] * elp + (double)LsM[m + 2] * f + (double)LsM[m + 3] * d
                          + (double)LsM[m + 4] * om) % SofaArguments.D2PI;
            double sarg = Math.Sin(arg), carg = Math.Cos(arg);
            dp += (LsA[c] + LsA[c + 1] * t) * sarg + LsA[c + 2] * carg;
            de += (LsA[c + 3] + LsA[c + 4] * t) * carg + LsA[c + 5] * sarg;
        }
        double dpsils = dp * U2R, depsls = de * U2R;

        SofaArguments.Nut00aPlanetary(t, a);
        dp = 0.0;
        de = 0.0;
        for (int i = Npl - 1; i >= 0; i--)
        {
            int m = 13 * i, c = 4 * i;
            double arg = ((double)PlM[m] * a[0] + (double)PlM[m + 1] * a[1] + (double)PlM[m + 2] * a[2] + (double)PlM[m + 3] * a[3]
                          + (double)PlM[m + 4] * a[4] + (double)PlM[m + 5] * a[5] + (double)PlM[m + 6] * a[6] + (double)PlM[m + 7] * a[7]
                          + (double)PlM[m + 8] * a[8] + (double)PlM[m + 9] * a[9] + (double)PlM[m + 10] * a[10] + (double)PlM[m + 11] * a[11]
                          + (double)PlM[m + 12] * a[12]) % SofaArguments.D2PI;
            double sarg = Math.Sin(arg), carg = Math.Cos(arg);
            dp += PlA[c] * sarg + PlA[c + 1] * carg;
            de += PlA[c + 2] * sarg + PlA[c + 3] * carg;
        }
        return (dpsils + dp * U2R, depsls + de * U2R);
    }

    /// <summary><see cref="Nut00a"/> with one SinCos per term.</summary>
    internal static (double dpsi, double deps) Nut00aSinCos(double t)
    {
        Span<double> a = stackalloc double[13];
        SofaArguments.Nut00aLuniSolar(t, a);
        double el = a[0], elp = a[1], f = a[2], d = a[3], om = a[4];
        double dp = 0.0, de = 0.0;
        for (int i = Nls - 1; i >= 0; i--)
        {
            int m = 5 * i, c = 6 * i;
            double arg = ((double)LsM[m] * el + (double)LsM[m + 1] * elp + (double)LsM[m + 2] * f + (double)LsM[m + 3] * d
                          + (double)LsM[m + 4] * om) % SofaArguments.D2PI;
            var (sarg, carg) = Math.SinCos(arg);
            dp += (LsA[c] + LsA[c + 1] * t) * sarg + LsA[c + 2] * carg;
            de += (LsA[c + 3] + LsA[c + 4] * t) * carg + LsA[c + 5] * sarg;
        }
        double dpsils = dp * U2R, depsls = de * U2R;

        SofaArguments.Nut00aPlanetary(t, a);
        dp = 0.0;
        de = 0.0;
        for (int i = Npl - 1; i >= 0; i--)
        {
            int m = 13 * i, c = 4 * i;
            double arg = ((double)PlM[m] * a[0] + (double)PlM[m + 1] * a[1] + (double)PlM[m + 2] * a[2] + (double)PlM[m + 3] * a[3]
                          + (double)PlM[m + 4] * a[4] + (double)PlM[m + 5] * a[5] + (double)PlM[m + 6] * a[6] + (double)PlM[m + 7] * a[7]
                          + (double)PlM[m + 8] * a[8] + (double)PlM[m + 9] * a[9] + (double)PlM[m + 10] * a[10] + (double)PlM[m + 11] * a[11]
                          + (double)PlM[m + 12] * a[12]) % SofaArguments.D2PI;
            var (sarg, carg) = Math.SinCos(arg);
            dp += PlA[c] * sarg + PlA[c + 1] * carg;
            de += PlA[c + 2] * sarg + PlA[c + 3] * carg;
        }
        return (dpsils + dp * U2R, depsls + de * U2R);
    }

    /// <summary>The series through <see cref="HarmonicTable"/>: 5 + 13 SinCos per epoch instead of 1365 Sin and Cos pairs.</summary>
    internal (double dpsi, double deps) Nut00aTable(double t)
    {
        Span<double> a = stackalloc double[13];
        SofaArguments.Nut00aLuniSolar(t, a);
        _luniSolar.Fill(a[..5]);
        double dp = 0.0, de = 0.0;
        for (int i = Nls - 1; i >= 0; i--)
        {
            int c = 6 * i;
            var (carg, sarg) = _luniSolar.Term(i);
            dp += (LsA[c] + LsA[c + 1] * t) * sarg + LsA[c + 2] * carg;
            de += (LsA[c + 3] + LsA[c + 4] * t) * carg + LsA[c + 5] * sarg;
        }
        double dpsils = dp * U2R, depsls = de * U2R;

        SofaArguments.Nut00aPlanetary(t, a);
        _planetary.Fill(a);
        dp = 0.0;
        de = 0.0;
        for (int i = Npl - 1; i >= 0; i--)
        {
            int c = 4 * i;
            var (carg, sarg) = _planetary.Term(i);
            dp += PlA[c] * sarg + PlA[c + 1] * carg;
            de += PlA[c + 2] * sarg + PlA[c + 3] * carg;
        }
        return (dpsils + dp * U2R, depsls + de * U2R);
    }

    /// <summary>iauNut06a's P03 adjustments: dpsi + dpsi (0.4697e-6 + fj2), deps + deps fj2.</summary>
    internal static (double dpsi, double deps) P03(double t, (double dpsi, double deps) n)
    {
        double fj2 = -2.7774e-6 * t;
        return (n.dpsi + n.dpsi * (0.4697e-6 + fj2), n.deps + n.deps * fj2);
    }
}

/// <summary>
/// The CIP X, Y series of SOFA iauXy06 (653 luni-solar + 656 planetary frequencies, 4755 amplitudes), the series of route
/// R2: <see cref="Xy06"/> SOFA's operations in SOFA's order (expected bit for bit iauXy06), <see cref="Xy06SinCos"/> with
/// one SinCos per frequency, <see cref="Xy06Table"/> through <see cref="HarmonicTable"/>, which also gives the CIO
/// locator s from the same table (<see cref="S06Table"/>).
/// </summary>
internal sealed class CipXy2006
{
    private static readonly double[] Xyp = CipXy2006Data.Polynomial;
    private static readonly int[] Jaxy = CipXy2006Data.AmplitudeAxis;
    private static readonly int[] Jasc = CipXy2006Data.AmplitudeCos;
    private static readonly int[] Japt = CipXy2006Data.AmplitudePower;
    private static readonly int[] Mls = CipXy2006Data.LuniSolarMultipliers;
    private static readonly int[] Mpl = CipXy2006Data.PlanetaryMultipliers;
    private static readonly int[] First = CipXy2006Data.FirstAmplitude;
    private static readonly double[] A = CipXy2006Data.Amplitudes;
    private static readonly int Nfls = Mls.Length / 5;
    private static readonly int Nfpl = Mpl.Length / 14;

    // The s06 terms over the 14 arguments of iauXy06 (l, l', F, D, Ω, Ve → 6, Ea → 7, pA → 13), after the X, Y frequencies.
    private static readonly int[] S06Map = [0, 1, 2, 3, 4, 6, 7, 13];
    private static readonly int S06First = Nfls + Nfpl;
    private readonly HarmonicTable _table;

    internal HarmonicTable Table => _table;

    internal CipXy2006()
    {
        var rows = new List<int>();
        for (int i = 0; i < Nfls; i++)
        {
            for (int k = 0; k < 5; k++) rows.Add(Mls[5 * i + k]);
            for (int k = 5; k < 14; k++) rows.Add(0);
        }
        rows.AddRange(Mpl);
        foreach (var order in Iau2006CioLocatorData.Series)
            foreach (var term in order)
            {
                var row = new int[14];
                int[] m = [term.l, term.lp, term.f, term.d, term.om, term.lve, term.le, term.pa];
                for (int k = 0; k < 8; k++) row[S06Map[k]] = m[k];
                rows.AddRange(row);
            }
        _table = new HarmonicTable(rows.ToArray(), 14);
    }

    /// <summary>iauXy06, operation for operation.</summary>
    internal static (double x, double y) Xy06(double t)
    {
        Span<double> pt = stackalloc double[6];
        double w = 1.0;
        for (int j = 0; j <= 5; j++) { pt[j] = w; w *= t; }
        Span<double> fa = stackalloc double[14];
        SofaArguments.Iers2003(t, fa);
        double xpr = 0.0, ypr = 0.0, xls = 0.0, yls = 0.0, xpl = 0.0, ypl = 0.0;
        for (int j = 5; j >= 0; j--) xpr += Xyp[j] * pt[j];
        for (int j = 5; j >= 0; j--) ypr += Xyp[6 + j] * pt[j];
        Span<double> sc = stackalloc double[2];

        for (int ifreq = Nfpl - 1; ifreq >= 0; ifreq--)
        {
            double arg = 0.0;
            for (int i = 0; i < 14; i++)
            {
                int m = Mpl[14 * ifreq + i];
                if (m != 0) arg += (double)m * fa[i];
            }
            sc[0] = Math.Sin(arg);
            sc[1] = Math.Cos(arg);
            int ia = First[Nfls + ifreq];
            for (int i = First[Nfls + ifreq + 1] - 1; i >= ia; i--)
            {
                int j = i - ia;
                double v = A[i] * sc[Jasc[j]] * pt[Japt[j]];
                if (Jaxy[j] == 0) xpl += v; else ypl += v;
            }
        }
        for (int ifreq = Nfls - 1; ifreq >= 0; ifreq--)
        {
            double arg = 0.0;
            for (int i = 0; i < 5; i++)
            {
                int m = Mls[5 * ifreq + i];
                if (m != 0) arg += (double)m * fa[i];
            }
            sc[0] = Math.Sin(arg);
            sc[1] = Math.Cos(arg);
            int ia = First[ifreq];
            for (int i = First[ifreq + 1] - 1; i >= ia; i--)
            {
                int j = i - ia;
                double v = A[i] * sc[Jasc[j]] * pt[Japt[j]];
                if (Jaxy[j] == 0) xls += v; else yls += v;
            }
        }
        return (SofaArguments.DAS2R * (xpr + (xls + xpl) / 1e6), SofaArguments.DAS2R * (ypr + (yls + ypl) / 1e6));
    }

    /// <summary><see cref="Xy06"/> with one SinCos per frequency.</summary>
    internal static (double x, double y) Xy06SinCos(double t)
    {
        Span<double> pt = stackalloc double[6];
        double w = 1.0;
        for (int j = 0; j <= 5; j++) { pt[j] = w; w *= t; }
        Span<double> fa = stackalloc double[14];
        SofaArguments.Iers2003(t, fa);
        double xpr = 0.0, ypr = 0.0, xls = 0.0, yls = 0.0, xpl = 0.0, ypl = 0.0;
        for (int j = 5; j >= 0; j--) xpr += Xyp[j] * pt[j];
        for (int j = 5; j >= 0; j--) ypr += Xyp[6 + j] * pt[j];
        Span<double> sc = stackalloc double[2];

        for (int ifreq = Nfpl - 1; ifreq >= 0; ifreq--)
        {
            double arg = 0.0;
            for (int i = 0; i < 14; i++)
            {
                int m = Mpl[14 * ifreq + i];
                if (m != 0) arg += (double)m * fa[i];
            }
            (sc[0], sc[1]) = Math.SinCos(arg);
            int ia = First[Nfls + ifreq];
            for (int i = First[Nfls + ifreq + 1] - 1; i >= ia; i--)
            {
                int j = i - ia;
                double v = A[i] * sc[Jasc[j]] * pt[Japt[j]];
                if (Jaxy[j] == 0) xpl += v; else ypl += v;
            }
        }
        for (int ifreq = Nfls - 1; ifreq >= 0; ifreq--)
        {
            double arg = 0.0;
            for (int i = 0; i < 5; i++)
            {
                int m = Mls[5 * ifreq + i];
                if (m != 0) arg += (double)m * fa[i];
            }
            (sc[0], sc[1]) = Math.SinCos(arg);
            int ia = First[ifreq];
            for (int i = First[ifreq + 1] - 1; i >= ia; i--)
            {
                int j = i - ia;
                double v = A[i] * sc[Jasc[j]] * pt[Japt[j]];
                if (Jaxy[j] == 0) xls += v; else yls += v;
            }
        }
        return (SofaArguments.DAS2R * (xpr + (xls + xpl) / 1e6), SofaArguments.DAS2R * (ypr + (yls + ypl) / 1e6));
    }

    /// <summary>The series through the harmonic table, which it fills; <see cref="S06Table"/> may then read it.</summary>
    internal (double x, double y) Xy06Table(double t)
    {
        Span<double> pt = stackalloc double[6];
        double w = 1.0;
        for (int j = 0; j <= 5; j++) { pt[j] = w; w *= t; }
        Span<double> fa = stackalloc double[14];
        SofaArguments.Iers2003(t, fa);
        _table.Fill(fa);
        double xpr = 0.0, ypr = 0.0, xls = 0.0, yls = 0.0, xpl = 0.0, ypl = 0.0;
        for (int j = 5; j >= 0; j--) xpr += Xyp[j] * pt[j];
        for (int j = 5; j >= 0; j--) ypr += Xyp[6 + j] * pt[j];
        Span<double> sc = stackalloc double[2];

        for (int ifreq = Nfpl - 1; ifreq >= 0; ifreq--)
        {
            (sc[1], sc[0]) = _table.Term(Nfls + ifreq);
            int ia = First[Nfls + ifreq];
            for (int i = First[Nfls + ifreq + 1] - 1; i >= ia; i--)
            {
                int j = i - ia;
                double v = A[i] * sc[Jasc[j]] * pt[Japt[j]];
                if (Jaxy[j] == 0) xpl += v; else ypl += v;
            }
        }
        for (int ifreq = Nfls - 1; ifreq >= 0; ifreq--)
        {
            (sc[1], sc[0]) = _table.Term(ifreq);
            int ia = First[ifreq];
            for (int i = First[ifreq + 1] - 1; i >= ia; i--)
            {
                int j = i - ia;
                double v = A[i] * sc[Jasc[j]] * pt[Japt[j]];
                if (Jaxy[j] == 0) xls += v; else yls += v;
            }
        }
        return (SofaArguments.DAS2R * (xpr + (xls + xpl) / 1e6), SofaArguments.DAS2R * (ypr + (yls + ypl) / 1e6));
    }

    // The amplitudes regrouped for Xy06Blocked: per frequency (in the order luni-solar then planetary), blocks of four
    // coefficients (X sin, X cos, Y sin, Y cos) per power of t, zero where the frequency has no such amplitude.
    private static readonly (int[] Start, int[] Powers, double[] Coefficients) Blocks = BuildBlocks();

    private static (int[] Start, int[] Powers, double[] Coefficients) BuildBlocks()
    {
        int nf = Nfls + Nfpl;
        var start = new int[nf];
        var powers = new int[nf];
        var coefficients = new List<double>();
        for (int f = 0; f < nf; f++)
        {
            int count = First[f + 1] - First[f];
            int blocks = (count + 3) / 4;
            start[f] = coefficients.Count;
            powers[f] = blocks;
            var block = new double[4 * blocks];
            for (int j = 0; j < count; j++)
                block[4 * Japt[j] + 2 * Jaxy[j] + Jasc[j]] = A[First[f] + j];
            coefficients.AddRange(block);
        }
        return (start, powers, coefficients.ToArray());
    }

    /// <summary>
    /// The series through the harmonic table with the amplitudes in dense blocks (no rank lookup per amplitude), each power
    /// of t summed apart and multiplied once at the end. The table is filled, so <see cref="S06Table"/> may then read it.
    /// </summary>
    internal (double x, double y) Xy06Blocked(double t)
    {
        Span<double> fa = stackalloc double[14];
        SofaArguments.Iers2003(t, fa);
        _table.Fill(fa);
        Span<double> sx = stackalloc double[5];
        Span<double> sy = stackalloc double[5];
        sx.Clear();
        sy.Clear();
        var (start, powers, k) = Blocks;
        for (int f = Nfls + Nfpl - 1; f >= 0; f--)
        {
            var (c, s) = _table.Term(f);
            int o = start[f];
            for (int p = 0; p < powers[f]; p++, o += 4)
            {
                sx[p] += k[o] * s + k[o + 1] * c;
                sy[p] += k[o + 2] * s + k[o + 3] * c;
            }
        }
        double xpr = Xyp[0] + (Xyp[1] + (Xyp[2] + (Xyp[3] + (Xyp[4] + Xyp[5] * t) * t) * t) * t) * t;
        double ypr = Xyp[6] + (Xyp[7] + (Xyp[8] + (Xyp[9] + (Xyp[10] + Xyp[11] * t) * t) * t) * t) * t;
        double xp = sx[0] + (sx[1] + (sx[2] + (sx[3] + sx[4] * t) * t) * t) * t;
        double yp = sy[0] + (sy[1] + (sy[2] + (sy[3] + sy[4] * t) * t) * t) * t;
        return (SofaArguments.DAS2R * (xpr + xp / 1e6), SofaArguments.DAS2R * (ypr + yp / 1e6));
    }

    /// <summary>
    /// The CIO locator s of iauS06 from the table <see cref="Xy06Table"/> filled at the same t: no argument and no Sin or
    /// Cos of its own.
    /// </summary>
    internal double S06Table(double t, double x, double y)
    {
        Span<double> w = stackalloc double[6];
        Iau2006CioLocatorData.Polynomial.CopyTo(w);
        int term = S06First;
        // The table holds the terms in the order of the series; sum each order backwards, as iauS06.
        for (int k = 0; k < Iau2006CioLocatorData.Series.Length; k++)
        {
            var terms = Iau2006CioLocatorData.Series[k];
            for (int i = terms.Length - 1; i >= 0; i--)
            {
                var (c, s) = _table.Term(term + i);
                w[k] += terms[i].s * s + terms[i].c * c;
            }
            term += terms.Length;
        }
        double sPlusHalfXy = w[0] + (w[1] + (w[2] + (w[3] + (w[4] + w[5] * t) * t) * t) * t) * t;
        return sPlusHalfXy * Baseline2000B.DAS2R * 1e-6 - x * y / 2.0;
    }
}
