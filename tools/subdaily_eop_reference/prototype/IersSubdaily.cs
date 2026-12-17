namespace SubdailyEopReference;

/// <summary>
/// C# ports of the sub-daily EOP routines of the IERS, each with the arithmetic of its Fortran (the order of the operations,
/// its own argument polynomials, gfortran's single-precision literals), and a merged form a library would use. The
/// coefficients come from <see cref="FortranDataTables"/>, read from the Fortran files. Every routine takes an MJD, as its
/// Fortran does, and returns what its Fortran returns.
/// </summary>
internal sealed class IersSubdaily
{
    private const double HalfPi = 1.5707963267948966;
    private const double SecRad = 2.0 * HalfPi / (180.0 * 3600.0);
    private const double TwoPi = 6.283185307179586476925287;
    private const double Pi = 3.141592653589793238462643;
    private const double Das2R = 4.848136811095359935899141e-6;
    private const double TurnAs = 1296000.0;
    private const double Rad2Sec = 86400.0 / TwoPi;

    // gfortran's default REAL literal -0.0000062 of the GMST cubic term of PMSDNUT2.F and UTLIBR.F
    private static readonly double GmstCubicSingle = (double)-0.0000062f;

    private readonly FortranTable _oceans, _gravi, _pmsdnut2, _utlibr;
    private readonly double[] _oXc, _oXs, _oYc, _oYs, _oUc, _oUs, _gXc, _gXs, _gYc, _gYs;
    private readonly double[] _pXs, _pXc, _pYs, _pYc, _uS, _uC;

    // The merged form: one set of arguments, the 71 terms of PMUT1_OCEANS with the libration of PM_GRAVI (x, y) and of
    // UTLIBR (UT1) added to the coefficients of their argument
    private readonly int[][] _mMult;
    private readonly double[] _mXs, _mXc, _mYs, _mYc, _mUs, _mUc, _mUsLib, _mUcLib;

    public IersSubdaily(FortranTable oceans, FortranTable gravi, FortranTable pmsdnut2, FortranTable utlibr)
    {
        (_oceans, _gravi, _pmsdnut2, _utlibr) = (oceans, gravi, pmsdnut2, utlibr);
        (_oXc, _oXs, _oYc, _oYs, _oUc, _oUs) = (oceans["XCOS"], oceans["XSIN"], oceans["YCOS"], oceans["YSIN"], oceans["UTCOS"], oceans["UTSIN"]);
        (_gXc, _gXs, _gYc, _gYs) = (gravi["XCOS"], gravi["XSIN"], gravi["YCOS"], gravi["YSIN"]);
        (_pXs, _pXc, _pYs, _pYc) = (pmsdnut2["XS"], pmsdnut2["XC"], pmsdnut2["YS"], pmsdnut2["YC"]);
        (_uS, _uC) = (utlibr["DUT1S"], utlibr["DUT1C"]);

        int n = oceans.Count;
        _mMult = oceans.Multipliers;
        _mXs = (double[])_oXs.Clone(); _mXc = (double[])_oXc.Clone();
        _mYs = (double[])_oYs.Clone(); _mYc = (double[])_oYc.Clone();
        _mUs = (double[])_oUs.Clone(); _mUc = (double[])_oUc.Clone();
        _mUsLib = new double[n]; _mUcLib = new double[n];
        for (int j = 0; j < gravi.Count; j++)
        {
            int k = IndexOf(gravi.Multipliers[j]);
            _mXs[k] += _gXs[j]; _mXc[k] += _gXc[j]; _mYs[k] += _gYs[j]; _mYc[k] += _gYc[j];
        }

        for (int j = 0; j < utlibr.Count; j++)
        {
            int k = IndexOf(utlibr.Multipliers[j]);
            _mUsLib[k] = _uS[j]; _mUcLib[k] = _uC[j];
        }
    }

    public int IndexOf(int[] multipliers) =>
        Array.FindIndex(_oceans.Multipliers, m => m.AsSpan().SequenceEqual(multipliers)) is var k and >= 0
            ? k
            : throw new InvalidDataException($"argument {string.Join(',', multipliers)} is not one of PMUT1_OCEANS");

    // ---- interp.f: PMUT1_OCEANS (x, y in arcseconds, UT1 in seconds) -------------------------------------------------
    public void Pmut1Oceans(double rjd, out double corX, out double corY, out double corUt1)
    {
        Span<double> arg = stackalloc double[6];
        InterpArguments(rjd, arg, gravi: false);
        corX = 0.0; corY = 0.0; corUt1 = 0.0;
        var narg = _oceans.Multipliers;
        for (int j = 0; j < narg.Length; j++)
        {
            double ag = 0.0;
            for (int i = 0; i < 6; i++)
                ag = ag + narg[j][i] * arg[i];
            ag = ag % (4.0 * HalfPi);
            double c = Math.Cos(ag), s = Math.Sin(ag);
            corX = corX + _oXc[j] * c + _oXs[j] * s;
            corY = corY + _oYc[j] * c + _oYs[j] * s;
            corUt1 = corUt1 + _oUc[j] * c + _oUs[j] * s;
        }

        corX = corX * 1.0e-6;
        corY = corY * 1.0e-6;
        corUt1 = corUt1 * 1.0e-6;
    }

    // ---- interp.f: PM_GRAVI (arcseconds) -----------------------------------------------------------------------------
    public void PmGravi(double rjd, out double corX, out double corY)
    {
        Span<double> arg = stackalloc double[6];
        InterpArguments(rjd, arg, gravi: true);
        corX = 0.0; corY = 0.0;
        var narg = _gravi.Multipliers;
        for (int j = 0; j < narg.Length; j++)
        {
            double ag = 0.0;
            for (int i = 0; i < 6; i++)
                ag = ag + narg[j][i] * arg[i];
            ag = ag % (4.0 * HalfPi);
            double c = Math.Cos(ag), s = Math.Sin(ag);
            corX = corX + _gXc[j] * c + _gXs[j] * s;
            corY = corY + _gYc[j] * c + _gYs[j] * s;
        }

        corX = corX * 1.0e-6;
        corY = corY * 1.0e-6;
    }

    // The arguments of PMUT1_OCEANS and PM_GRAVI (Simon et al. with interp.f's constants: Ω's -6962890.2665, and the sign
    // of the T³ term of l' flipped in PM_GRAVI), T**n of gfortran as products (T**4 = T² · T²)
    private static void InterpArguments(double rjd, Span<double> arg, bool gravi)
    {
        double t = (rjd - 51544.5) / 36525.0;
        double t2 = t * t, t3 = t2 * t, t4 = t2 * t2;
        arg[0] = (67310.54841 + (876600.0 * 3600.0 + 8640184.812866) * t + 0.093104 * t2 - 6.2e-6 * t3) * 15.0 + 648000.0;
        arg[0] = arg[0] % 1296000.0 * SecRad;
        arg[1] = (-0.00024470 * t4 + 0.051635 * t3 + 31.8792 * t2 + 1717915923.2178 * t + 485868.249036) % 1296000.0 * SecRad;
        arg[2] = gravi
            ? (-0.00001149 * t4 - 0.000136 * t3 - 0.5532 * t2 + 129596581.0481 * t + 1287104.79305) % 1296000.0 * SecRad
            : (-0.00001149 * t4 + 0.000136 * t3 - 0.5532 * t2 + 129596581.0481 * t + 1287104.79305) % 1296000.0 * SecRad;
        arg[3] = (0.00000417 * t4 - 0.001037 * t3 - 12.7512 * t2 + 1739527262.8478 * t + 335779.526232) % 1296000.0 * SecRad;
        arg[4] = (-0.00003169 * t4 + 0.006593 * t3 - 6.3706 * t2 + 1602961601.2090 * t + 1072260.70369) % 1296000.0 * SecRad;
        arg[5] = (-0.00005939 * t4 + 0.007702 * t3 + 7.4722 * t2 - 6962890.2665 * t + 450160.398036) % 1296000.0 * SecRad;
    }

    // ---- PMSDNUT2.F (IBAND = 1: the 10 diurnal terms, rows 16 to 25; microarcseconds) --------------------------------
    public void Pmsdnut2(double rmjd, out double x, out double y)
    {
        Span<double> arg = stackalloc double[6];
        ConventionsArguments(rmjd, rmjd, arg);
        x = 0.0; y = 0.0;
        var iarg = _pmsdnut2.Multipliers;
        for (int j = 15; j < 25; j++)
        {
            double angle = 0.0;
            for (int i = 0; i < 6; i++)
                angle = angle + iarg[j][i] * arg[i];
            angle = angle % TwoPi;
            x = x + _pXs[j] * Math.Sin(angle) + _pXc[j] * Math.Cos(angle);
            y = y + _pYs[j] * Math.Sin(angle) + _pYc[j] * Math.Cos(angle);
        }
    }

    // ---- UTLIBR.F (microseconds) -------------------------------------------------------------------------------------
    public double Utlibr(double rmjd)
    {
        Span<double> arg = stackalloc double[6];
        ConventionsArguments(rmjd, rmjd, arg);
        double dut1 = 0.0;
        var iarg = _utlibr.Multipliers;
        for (int j = 0; j < iarg.Length; j++)
        {
            double angle = 0.0;
            for (int i = 0; i < 6; i++)
                angle = angle + iarg[j][i] * arg[i];
            angle = angle % TwoPi;
            dut1 = dut1 + _uS[j] * Math.Sin(angle) + _uC[j] * Math.Cos(angle);
        }

        return dut1;
    }

    /// <summary>
    /// UTLIBR evaluated on the arguments of PMUT1_OCEANS (interp.f's Ω and GMST) instead of its own: what a merged form
    /// that does not turn the libration terms by the difference of the arguments would give (µs).
    /// </summary>
    public double UtlibrOnInterpArguments(double rmjd)
    {
        Span<double> arg = stackalloc double[6];
        InterpArguments(rmjd, arg, gravi: false);
        double dut1 = 0.0;
        var iarg = _utlibr.Multipliers;
        for (int j = 0; j < iarg.Length; j++)
        {
            double angle = 0.0;
            for (int i = 0; i < 6; i++)
                angle = angle + iarg[j][i] * arg[i];
            angle = angle % TwoPi;
            dut1 = dut1 + _uS[j] * Math.Sin(angle) + _uC[j] * Math.Cos(angle);
        }

        return dut1;
    }

    /// <summary>PM_GRAVI evaluated on the arguments of PMUT1_OCEANS (the sign of its l' T³ term not flipped), arcseconds.</summary>
    public void PmGraviOnOceanArguments(double rjd, out double corX, out double corY)
    {
        Span<double> arg = stackalloc double[6];
        InterpArguments(rjd, arg, gravi: false);
        corX = 0.0; corY = 0.0;
        var narg = _gravi.Multipliers;
        for (int j = 0; j < narg.Length; j++)
        {
            double ag = 0.0;
            for (int i = 0; i < 6; i++)
                ag = ag + narg[j][i] * arg[i];
            ag = ag % (4.0 * HalfPi);
            double c = Math.Cos(ag), s = Math.Sin(ag);
            corX = corX + _gXc[j] * c + _gXs[j] * s;
            corY = corY + _gYc[j] * c + _gYs[j] * s;
        }

        corX = corX * 1.0e-6;
        corY = corY * 1.0e-6;
    }

    // GMST + π as PMSDNUT2.F and UTLIBR.F compute it (from the MJD of GMST), the Delaunay arguments of FUNDARG.F (from
    // the MJD of the Delaunay arguments): one MJD for both in the Fortran
    private static void ConventionsArguments(double mjdGmst, double mjdDelaunay, Span<double> arg)
    {
        double tg = (mjdGmst - 51544.5) / 36525.0;
        double gmst = (67310.54841 + tg * ((8640184.812866 + 3155760000.0) + tg * (0.093104 + tg * GmstCubicSingle))) % 86400.0;
        arg[0] = (gmst / Rad2Sec + Pi) % TwoPi;
        double t = (mjdDelaunay - 51544.5) / 36525.0;
        arg[1] = (485868.249036 + t * (1717915923.2178 + t * (31.8792 + t * (0.051635 + t * (-0.00024470))))) % TurnAs * Das2R;
        arg[2] = (1287104.79305 + t * (129596581.0481 + t * (-0.5532 + t * (0.000136 + t * (-0.00001149))))) % TurnAs * Das2R;
        arg[3] = (335779.526232 + t * (1739527262.8478 + t * (-12.7512 + t * (-0.001037 + t * (0.00000417))))) % TurnAs * Das2R;
        arg[4] = (1072260.70369 + t * (1602961601.2090 + t * (-6.3706 + t * (0.006593 + t * (-0.00003169))))) % TurnAs * Das2R;
        arg[5] = (450160.398036 + t * (-6962890.5431 + t * (7.4722 + t * (0.007702 + t * (-0.00005939))))) % TurnAs * Das2R;
    }

    // ---- The merged form -----------------------------------------------------------------------------------------------
    /// <summary>
    /// The sum of PMUT1_OCEANS and PM_GRAVI (x, y in µas) and of PMUT1_OCEANS and, if asked, UTLIBR (UT1 in µs) in one loop
    /// of 71 terms on one set of arguments: GMST + π of the MJD <paramref name="mjdGmst"/> (UT1, or UTC as interp.f) and
    /// the Delaunay arguments of FUNDARG at the MJD <paramref name="mjdDelaunay"/> (TT, or UTC as interp.f); with
    /// <paramref name="interpArguments"/>, the arguments of PMUT1_OCEANS at <paramref name="mjdGmst"/> instead.
    /// </summary>
    public void Merged(double mjdGmst, double mjdDelaunay, bool ut1Libration, out double x, out double y, out double ut1,
        bool interpArguments = false)
    {
        Span<double> arg = stackalloc double[6];
        if (interpArguments)
            InterpArguments(mjdGmst, arg, gravi: false);
        else
            ConventionsArguments(mjdGmst, mjdDelaunay, arg);
        double sx = 0.0, sy = 0.0, su = 0.0;
        var m = _mMult;
        for (int j = 0; j < m.Length; j++)
        {
            var mj = m[j];
            double angle = mj[0] * arg[0] + mj[1] * arg[1] + mj[2] * arg[2] + mj[3] * arg[3] + mj[4] * arg[4] + mj[5] * arg[5];
            var (s, c) = Math.SinCos(angle);
            sx += _mXs[j] * s + _mXc[j] * c;
            sy += _mYs[j] * s + _mYc[j] * c;
            su += _mUs[j] * s + _mUc[j] * c;
            if (ut1Libration)
                su += _mUsLib[j] * s + _mUcLib[j] * c;
        }

        (x, y, ut1) = (sx, sy, su);
    }

    /// <summary>
    /// <see cref="Merged"/> with 6 SinCos instead of 71: the unit complex number of each term the product of the powers of
    /// those of the six arguments (multipliers from -3 to 3), so its rounding differs from <see cref="Merged"/> by a few ulp
    /// of each term.
    /// </summary>
    public void MergedByProducts(double mjdGmst, double mjdDelaunay, bool ut1Libration, out double x, out double y, out double ut1)
    {
        Span<double> arg = stackalloc double[6];
        ConventionsArguments(mjdGmst, mjdDelaunay, arg);
        // powers -3..3 of e^(i arg_k): index 3 + p
        Span<double> re = stackalloc double[42];
        Span<double> im = stackalloc double[42];
        for (int k = 0; k < 6; k++)
        {
            var (s1, c1) = Math.SinCos(arg[k]);
            int b = 7 * k + 3;
            re[b] = 1.0; im[b] = 0.0;
            for (int p = 1; p <= 3; p++)
            {
                re[b + p] = re[b + p - 1] * c1 - im[b + p - 1] * s1;
                im[b + p] = re[b + p - 1] * s1 + im[b + p - 1] * c1;
                re[b - p] = re[b + p];
                im[b - p] = -im[b + p];
            }
        }

        double sx = 0.0, sy = 0.0, su = 0.0;
        var m = _mMult;
        for (int j = 0; j < m.Length; j++)
        {
            var mj = m[j];
            double c = re[3 + mj[0]], s = im[3 + mj[0]];
            for (int k = 1; k < 6; k++)
            {
                int q = 7 * k + 3 + mj[k];
                double cr = c * re[q] - s * im[q];
                s = c * im[q] + s * re[q];
                c = cr;
            }

            sx += _mXs[j] * s + _mXc[j] * c;
            sy += _mYs[j] * s + _mYc[j] * c;
            su += _mUs[j] * s + _mUc[j] * c;
            if (ut1Libration)
                su += _mUsLib[j] * s + _mUcLib[j] * c;
        }

        (x, y, ut1) = (sx, sy, su);
    }
}
