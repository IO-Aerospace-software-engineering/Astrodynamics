using BenchmarkDotNet.Attributes;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;

namespace IersRotationCost;

/// <summary>Sixteen epochs from 1990 to 2040 at varying times of day: each benchmark runs over all of them.</summary>
internal static class Epochs
{
    internal const int Count = 16;
    internal static readonly double[] TtDays = Enumerable.Range(0, Count).Select(k => -3652.5 + k * 1141.3875 + 0.137 * k).ToArray();
    internal static readonly double[] T = TtDays.Select(d => d / 36525.0).ToArray();
    internal static readonly double[] Ut1Days = TtDays.Select(d => d - 65.0 / 86400.0).ToArray();
}

/// <summary>
/// One TIRS orientation (X, Y, s, Q, ERA, the matrix TIRS → ICRF), per route; the time per orientation over the 16 epochs.
/// </summary>
[MemoryDiagnoser]
public class ChainBenchmarks
{
    private readonly Routes _routes = new();
    private readonly TirsFrame _tirs = new();
    private Time[] _times = [];

    [GlobalSetup]
    public void Setup() =>
        _times = Epochs.TtDays.Select(d => Time.Create(d * 86400.0, TimeScale.TDB)).ToArray();

    private static double Sum(Orientation o) => o.TirsToIcrf.M00 + o.S;

    [Benchmark(Baseline = true, OperationsPerInvoke = Epochs.Count, Description = "B: 2000B (library copy)")]
    public double B()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Sum(Routes.B(Epochs.T[k], Epochs.Ut1Days[k]));
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "R1 faithful")]
    public double R1Faithful()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Sum(Routes.R1Faithful(Epochs.T[k], Epochs.Ut1Days[k]));
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "R1 SinCos")]
    public double R1SinCos()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Sum(Routes.R1SinCos(Epochs.T[k], Epochs.Ut1Days[k]));
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "R1 table")]
    public double R1Table()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Sum(_routes.R1Table(Epochs.T[k], Epochs.Ut1Days[k]));
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "R2 faithful")]
    public double R2Faithful()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Sum(Routes.R2Faithful(Epochs.T[k], Epochs.Ut1Days[k]));
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "R2 SinCos")]
    public double R2SinCos()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Sum(Routes.R2SinCos(Epochs.T[k], Epochs.Ut1Days[k]));
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "R2 table, s of CioLocator")]
    public double R2TableLibraryS()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Sum(_routes.R2TableLibraryS(Epochs.T[k], Epochs.Ut1Days[k]));
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "R2 table, s from the table")]
    public double R2Table()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Sum(_routes.R2Table(Epochs.T[k], Epochs.Ut1Days[k]));
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "R2 blocked, s from the table")]
    public double R2Blocked()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Sum(_routes.R2Blocked(Epochs.T[k], Epochs.Ut1Days[k]));
        return sum;
    }

    /// <summary>The library itself: TirsFrame.GetStateOrientationToIcrf (time conversions and the quaternion included).</summary>
    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "Library TirsFrame.GetStateOrientationToIcrf")]
    public double LibraryTirs()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += _tirs.GetStateOrientationToIcrf(_times[k]).Rotation.W;
        return sum;
    }
}

/// <summary>The components of a TIRS orientation, per epoch.</summary>
[MemoryDiagnoser]
public class ComponentBenchmarks
{
    private readonly Nutation2000A _nutation = new();
    private readonly CipXy2006 _xy = new();
    private readonly double[] _x = Epochs.T.Select(t => CipXy2006.Xy06(t).x).ToArray();
    private readonly double[] _y = Epochs.T.Select(t => CipXy2006.Xy06(t).y).ToArray();
    private readonly double[] _s = Epochs.T.Select(t => Baseline2000B.CioLocator(t, CipXy2006.Xy06(t).x, CipXy2006.Xy06(t).y)).ToArray();
    private readonly (double, double)[] _nut = Epochs.T.Select(t => Nutation2000A.P03(t, Nutation2000A.Nut00a(t))).ToArray();

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "Nutation 2000B (77 terms) + P03")]
    public double Nutation2000B()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Baseline2000B.Nutation(Epochs.T[k]).dpsi;
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "Nutation 2000A faithful + P03")]
    public double Nut00aFaithful()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Nutation2000A.P03(Epochs.T[k], Nutation2000A.Nut00a(Epochs.T[k])).dpsi;
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "Nutation 2000A SinCos + P03")]
    public double Nut00aSinCos()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Nutation2000A.P03(Epochs.T[k], Nutation2000A.Nut00aSinCos(Epochs.T[k])).dpsi;
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "Nutation 2000A table + P03")]
    public double Nut00aTable()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Nutation2000A.P03(Epochs.T[k], _nutation.Nut00aTable(Epochs.T[k])).dpsi;
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "FW angles + NPB matrix (R1, nutation given)")]
    public double NpbFromNutation()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++)
        {
            var (gamb, phib, psib, epsa) = Baseline2000B.FukushimaWilliamsAngles(Epochs.T[k]);
            var (dpsi, deps) = _nut[k];
            sum += Baseline2000B.FukushimaWilliams(gamb, phib, psib + dpsi, epsa + deps).M20;
        }
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "X, Y of iauXy06 faithful")]
    public double Xy06Faithful()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += CipXy2006.Xy06(Epochs.T[k]).x;
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "X, Y of iauXy06 SinCos")]
    public double Xy06SinCos()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += CipXy2006.Xy06SinCos(Epochs.T[k]).x;
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "X, Y of iauXy06 table")]
    public double Xy06Table()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += _xy.Xy06Table(Epochs.T[k]).x;
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "X, Y of iauXy06 blocked")]
    public double Xy06Blocked()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += _xy.Xy06Blocked(Epochs.T[k]).x;
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "s: CioLocator (library, 66 terms)")]
    public double CioLocator()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Baseline2000B.CioLocator(Epochs.T[k], _x[k], _y[k]);
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "X, Y and s of iauXy06 + iauS06, one table")]
    public double Xy06AndS06Table()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++)
        {
            var (x, y) = _xy.Xy06Table(Epochs.T[k]);
            sum += _xy.S06Table(Epochs.T[k], x, y);
        }
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "Q(X, Y, s)")]
    public double PrecessionNutation()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Baseline2000B.PrecessionNutation(_x[k], _y[k], _s[k]).M00;
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "ERA")]
    public double Era()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Baseline2000B.EarthRotationAngle(2451545.0, Epochs.Ut1Days[k]);
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Epochs.Count, Description = "Q, ERA and Q^T Z(ERA) (X, Y, s given)")]
    public double TirsFromXys()
    {
        double sum = 0;
        for (int k = 0; k < Epochs.Count; k++) sum += Baseline2000B.TirsToIcrf(_x[k], _y[k], _s[k], Epochs.Ut1Days[k]).M00;
        return sum;
    }
}

/// <summary>
/// The option of #994: the orientations of one day of propagation at 60 s (1441 epochs, both ends) from a grid of direct
/// evaluations of X, Y, s at the step, Lagrange of the nodes, then Q, ERA and the matrix at each epoch; the time per
/// orientation, the grid (the day plus the nodes beyond its ends) included. Direct: every epoch evaluated.
/// </summary>
[MemoryDiagnoser]
public class GridBenchmarks
{
    private const int Points = 1441;
    private const double DayStart = 9131.25; // 2025-01-01 TT, days from J2000

    private readonly Routes _routes = new();

    [Params("R1 table", "R2 blocked")]
    public string Source { get; set; } = "R2 blocked";

    [Params(1, 3, 6, 12, 24)]
    public int StepHours { get; set; }

    [Params(4, 8)]
    public int Nodes { get; set; }

    private (double x, double y, double s) Evaluate(double days)
    {
        var o = Source == "R1 table" ? _routes.R1Table(days / 36525.0, days) : _routes.R2Blocked(days / 36525.0, days);
        return (o.X, o.Y, o.S);
    }

    [Benchmark(OperationsPerInvoke = Points)]
    public double Grid()
    {
        double h = StepHours / 24.0;
        int n = Nodes;
        int intervals = (int)Math.Ceiling(1.0 / h);
        int first = -(n / 2 - 1);
        int count = intervals + n; // nodes first .. intervals + n/2
        Span<double> gx = stackalloc double[count], gy = stackalloc double[count], gs = stackalloc double[count];
        for (int j = 0; j < count; j++) (gx[j], gy[j], gs[j]) = Evaluate(DayStart + (first + j) * h);

        var grid = new LagrangeGrid(n);
        Span<double> w = stackalloc double[n];
        double sum = 0;
        for (int p = 0; p < Points; p++)
        {
            double days = p / 1440.0;
            int i = Math.Min((int)Math.Floor(days / h), intervals - 1);
            int start = i + first - first; // index of node i - n/2 + 1 in the arrays
            double u = (days - (i + first) * h) / h;
            grid.Weights(u, w);
            double x = 0, y = 0, s = 0;
            for (int j = 0; j < n; j++)
            {
                x += w[j] * gx[start + j];
                y += w[j] * gy[start + j];
                s += w[j] * gs[start + j];
            }
            sum += Baseline2000B.TirsToIcrf(x, y, s, DayStart + days).M00;
        }
        return sum;
    }
}

/// <summary>The same day of 1441 orientations, each evaluated directly.</summary>
[MemoryDiagnoser]
public class DayBenchmarks
{
    private const int Points = 1441;
    private const double DayStart = 9131.25;
    private readonly Routes _routes = new();

    [Benchmark(Baseline = true, OperationsPerInvoke = Points, Description = "Day, direct B (2000B)")]
    public double DirectB()
    {
        double sum = 0;
        for (int p = 0; p < Points; p++)
        {
            double days = DayStart + p / 1440.0;
            sum += Routes.B(days / 36525.0, days).TirsToIcrf.M00;
        }
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Points, Description = "Day, direct R1 table")]
    public double DirectR1Table()
    {
        double sum = 0;
        for (int p = 0; p < Points; p++)
        {
            double days = DayStart + p / 1440.0;
            sum += _routes.R1Table(days / 36525.0, days).TirsToIcrf.M00;
        }
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Points, Description = "Day, direct R2 table")]
    public double DirectR2Table()
    {
        double sum = 0;
        for (int p = 0; p < Points; p++)
        {
            double days = DayStart + p / 1440.0;
            sum += _routes.R2Table(days / 36525.0, days).TirsToIcrf.M00;
        }
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Points, Description = "Day, direct R2 blocked")]
    public double DirectR2Blocked()
    {
        double sum = 0;
        for (int p = 0; p < Points; p++)
        {
            double days = DayStart + p / 1440.0;
            sum += _routes.R2Blocked(days / 36525.0, days).TirsToIcrf.M00;
        }
        return sum;
    }
}
