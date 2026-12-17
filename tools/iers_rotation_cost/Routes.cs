namespace IersRotationCost;

/// <summary>One evaluation of a chain: the CIP X, Y, the CIO locator s and TIRS → ICRF (its transpose is GCRS → TIRS).</summary>
internal readonly record struct Orientation(double X, double Y, double S, Rotation3 TirsToIcrf);

/// <summary>
/// The chains measured, each from TT centuries t and UT1 days from J2000 to TIRS → ICRF, every step but the series the
/// library's (Q(X, Y, s) of Baseline2000B.PrecessionNutation, R3(ERA), Qᵀ · Z(ERA)):
/// <list type="bullet">
/// <item>B: the present model, IAU 2000B nutation and the NPB matrix (Baseline2000B, the library bit for bit);</item>
/// <item>R1: IAU 2000A nutation with the P03 adjustments (iauNut06a), the NPB matrix of the library's Fukushima-Williams
/// angles (the route of iauPnm06a and iauXys06a), X = NPB[2][0], Y = NPB[2][1], s of iauS06;</item>
/// <item>R2: the CIP X, Y of the series of iauXy06, s of iauS06.</item>
/// </list>
/// The suffix says how the series is evaluated: Faithful (SOFA's operations), SinCos (one Math.SinCos per term), Table
/// (<see cref="HarmonicTable"/>; R2Table also takes s from the table of X, Y).
/// </summary>
internal sealed class Routes
{
    private readonly Nutation2000A _nutation = new();
    private readonly CipXy2006 _xy = new();

    internal Nutation2000A Nutation => _nutation;
    internal CipXy2006 Xy => _xy;

    internal static Orientation B(double t, double ut1Days)
    {
        var (x, y) = Baseline2000B.CipXY(t);
        double s = Baseline2000B.CioLocator(t, x, y);
        return new Orientation(x, y, s, Baseline2000B.TirsToIcrf(x, y, s, ut1Days));
    }

    private static Orientation FromNutation(double t, double ut1Days, (double dpsi, double deps) nut06a)
    {
        var (gamb, phib, psib, epsa) = Baseline2000B.FukushimaWilliamsAngles(t);
        var npb = Baseline2000B.FukushimaWilliams(gamb, phib, psib + nut06a.dpsi, epsa + nut06a.deps);
        double x = npb.M20, y = npb.M21;
        double s = Baseline2000B.CioLocator(t, x, y);
        return new Orientation(x, y, s, Baseline2000B.TirsToIcrf(x, y, s, ut1Days));
    }

    internal static Orientation R1Faithful(double t, double ut1Days) =>
        FromNutation(t, ut1Days, Nutation2000A.P03(t, Nutation2000A.Nut00a(t)));

    internal static Orientation R1SinCos(double t, double ut1Days) =>
        FromNutation(t, ut1Days, Nutation2000A.P03(t, Nutation2000A.Nut00aSinCos(t)));

    internal Orientation R1Table(double t, double ut1Days) =>
        FromNutation(t, ut1Days, Nutation2000A.P03(t, _nutation.Nut00aTable(t)));

    internal static Orientation R2Faithful(double t, double ut1Days)
    {
        var (x, y) = CipXy2006.Xy06(t);
        double s = Baseline2000B.CioLocator(t, x, y);
        return new Orientation(x, y, s, Baseline2000B.TirsToIcrf(x, y, s, ut1Days));
    }

    internal static Orientation R2SinCos(double t, double ut1Days)
    {
        var (x, y) = CipXy2006.Xy06SinCos(t);
        double s = Baseline2000B.CioLocator(t, x, y);
        return new Orientation(x, y, s, Baseline2000B.TirsToIcrf(x, y, s, ut1Days));
    }

    /// <summary>X, Y from the table, s of the library's CioLocator (its own arguments and its 66 Sin and Cos).</summary>
    internal Orientation R2TableLibraryS(double t, double ut1Days)
    {
        var (x, y) = _xy.Xy06Table(t);
        double s = Baseline2000B.CioLocator(t, x, y);
        return new Orientation(x, y, s, Baseline2000B.TirsToIcrf(x, y, s, ut1Days));
    }

    /// <summary>X, Y of the blocked amplitudes and s from the same table.</summary>
    internal Orientation R2Blocked(double t, double ut1Days)
    {
        var (x, y) = _xy.Xy06Blocked(t);
        double s = _xy.S06Table(t, x, y);
        return new Orientation(x, y, s, Baseline2000B.TirsToIcrf(x, y, s, ut1Days));
    }

    /// <summary>X, Y and s from one table.</summary>
    internal Orientation R2Table(double t, double ut1Days)
    {
        var (x, y) = _xy.Xy06Table(t);
        double s = _xy.S06Table(t, x, y);
        return new Orientation(x, y, s, Baseline2000B.TirsToIcrf(x, y, s, ut1Days));
    }
}
