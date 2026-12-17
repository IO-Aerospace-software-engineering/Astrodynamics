namespace IersRotationCost;

/// <summary>
/// Lagrange interpolation on a uniform grid of direct evaluations, the option of #994: n nodes (n = 4 or 8) centred on the
/// interval of the epoch, nodes i − n/2 + 1 to i + n/2 for an epoch in [t_i, t_i+1).
/// </summary>
internal sealed class LagrangeGrid
{
    private readonly int _n;
    private readonly double[] _denominators;

    internal LagrangeGrid(int n)
    {
        _n = n;
        _denominators = new double[n];
        for (int k = 0; k < n; k++)
        {
            double d = 1.0;
            for (int m = 0; m < n; m++)
                if (m != k) d *= k - m;
            _denominators[k] = d;
        }
    }

    internal int Order => _n;

    /// <summary>The weights at u, the position of the epoch in steps from the first node (u in [n/2 − 1, n/2)).</summary>
    internal void Weights(double u, Span<double> w)
    {
        for (int k = 0; k < _n; k++)
        {
            double p = 1.0;
            for (int m = 0; m < _n; m++)
                if (m != k) p *= u - m;
            w[k] = p / _denominators[k];
        }
    }
}

internal static class Interpolation
{
    internal static readonly (string Name, double Days)[] Steps =
        [("1 h", 1.0 / 24.0), ("3 h", 3.0 / 24.0), ("6 h", 0.25), ("12 h", 0.5), ("1 day", 1.0)];

    internal static readonly int[] Orders = [4, 8];

    /// <summary>
    /// For every step and order, 20000 epochs drawn uniformly from 1990-01-01 to 2040-01-01 TT (seeded): X, Y, s of R2
    /// (table) and dpsi, deps of IAU 2000A + P03 (R1, table) interpolated from their grid of the step, against the direct
    /// evaluation at the epoch; the angle of Q(X, Y, s) interpolated against Q direct (ERA cancels).
    /// </summary>
    internal static void Run()
    {
        const int samples = 20000;
        var routes = new Routes();
        var xy = routes.Xy;
        var nutation = routes.Nutation;
        const double start = -3652.5, end = 14610.0; // TT days from J2000

        (double x, double y, double s, double dpsi, double deps) Direct(double days)
        {
            double t = days / 36525.0;
            var (x, y) = xy.Xy06Table(t);
            double s = xy.S06Table(t, x, y);
            var n = Nutation2000A.P03(t, nutation.Nut00aTable(t));
            return (x, y, s, n.dpsi, n.deps);
        }

        Console.WriteLine($"Interpolation of the grid against the direct evaluation, {samples} epochs per row, 1990-2040 TT, 1 µas = {Agreement.Uas:E6} rad.");
        Console.WriteLine("| Step | Nodes | max |ΔX| rad (µas) | max |ΔY| rad (µas) | max |Δs| rad (µas) | max angle of Q rad (at 6378137 m) | RMS angle of Q | max |Δdpsi| µas | max |Δdeps| µas |");
        Console.WriteLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var (name, h) in Steps)
            foreach (int n in Orders)
            {
                var grid = new LagrangeGrid(n);
                var rng = new Random(993);
                Stat dx = new(), dy = new(), ds = new(), angle = new(), ddp = new(), dde = new();
                Span<double> w = stackalloc double[n];
                for (int k = 0; k < samples; k++)
                {
                    double days = start + rng.NextDouble() * (end - start);
                    // The grid of step h from J2000 (any origin: the epochs are uniform in the interval).
                    double i = Math.Floor(days / h);
                    double first = i - (n / 2 - 1);
                    double u = (days - first * h) / h;
                    grid.Weights(u, w);
                    double x = 0, y = 0, s = 0, dp = 0, de = 0;
                    for (int j = 0; j < n; j++)
                    {
                        var v = Direct((first + j) * h);
                        x += w[j] * v.x;
                        y += w[j] * v.y;
                        s += w[j] * v.s;
                        dp += w[j] * v.dpsi;
                        de += w[j] * v.deps;
                    }
                    var truth = Direct(days);
                    dx.Add(x - truth.x);
                    dy.Add(y - truth.y);
                    ds.Add(s - truth.s);
                    ddp.Add(dp - truth.dpsi);
                    dde.Add(de - truth.deps);
                    angle.Add(Baseline2000B.PrecessionNutation(x, y, s).AngleTo(Baseline2000B.PrecessionNutation(truth.x, truth.y, truth.s)));
                }
                Console.WriteLine($"| {name} | {n} | {dx.Max:E2} ({dx.Max / Agreement.Uas:G4}) | {dy.Max:E2} ({dy.Max / Agreement.Uas:G4}) | "
                                  + $"{ds.Max:E2} ({ds.Max / Agreement.Uas:G4}) | {angle.Max:E2} ({angle.Max * Agreement.EarthRadius * 1e3:G4} mm) | "
                                  + $"{angle.Rms * Agreement.EarthRadius * 1e3:G4} mm | {ddp.Max / Agreement.Uas:G4} | {dde.Max / Agreement.Uas:G4} |");
            }
    }
}
