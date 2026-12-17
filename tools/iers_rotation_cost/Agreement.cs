using System.Globalization;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;

namespace IersRotationCost;

/// <summary>One row of sofa_reference.csv (tools/sofa_reference/iers_rotation_ref.c).</summary>
internal sealed record SofaRow(
    double TtDays, double Ut1Days,
    double Xy06X, double Xy06Y, double S06,
    double Xys06aX, double Xys06aY, double Xys06aS,
    double Nut06aDpsi, double Nut06aDeps, double Era,
    Rotation3 Series, Rotation3 Matrix, Rotation3 C2t06a)
{
    internal double T => TtDays / 36525.0;

    internal static List<SofaRow> Load(string path)
    {
        var rows = new List<SofaRow>();
        foreach (var line in File.ReadLines(path).Skip(1))
        {
            var v = line.Split(',').Select(f => double.Parse(f, CultureInfo.InvariantCulture)).ToArray();
            Rotation3 M(int o) => new(v[o], v[o + 1], v[o + 2], v[o + 3], v[o + 4], v[o + 5], v[o + 6], v[o + 7], v[o + 8]);
            rows.Add(new SofaRow(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], M(11), M(20), M(29)));
        }
        return rows;
    }
}

/// <summary>Largest and RMS of a set of differences.</summary>
internal sealed class Stat
{
    private double _max, _sumSquares;
    private int _count;

    internal void Add(double value)
    {
        double a = Math.Abs(value);
        if (a > _max || double.IsNaN(a)) _max = a;
        _sumSquares += a * a;
        _count++;
    }

    internal double Max => _max;
    internal double Rms => _count == 0 ? 0.0 : Math.Sqrt(_sumSquares / _count);
}

internal static class Agreement
{
    internal const double Uas = Math.PI / (180.0 * 3600.0 * 1e6); // one microarcsecond, rad
    internal const double EarthRadius = 6378137.0;

    /// <summary>Checks the copies against the library and SOFA, to the bit where they must be; throws otherwise.</summary>
    internal static void Check(List<SofaRow> rows)
    {
        int bitsLibrary = 0, bitsNut = 0, bitsXy = 0;
        foreach (var r in rows)
        {
            double t = r.T;
            // Baseline2000B against the library's public Iau2006Model, to the bit.
            var (lx, ly) = Iau2006Model.CipXY(t);
            var (bx, by) = Baseline2000B.CipXY(t);
            double ls = Iau2006Model.CioLocator(t, lx, ly);
            double bs = Baseline2000B.CioLocator(t, bx, by);
            double era = Iau2006Model.EarthRotationAngle(2451545.0, r.Ut1Days);
            Matrix lib = Iau2006Model.PrecessionNutationMatrix(lx, ly, ls).Transpose().Multiply(Matrix.CreateRotationMatrixZ(era));
            var copy = Baseline2000B.TirsToIcrf(bx, by, bs, r.Ut1Days);
            bool same = lx.Equals(bx) && ly.Equals(by) && ls.Equals(bs);
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    same &= lib[i, j].Equals(copy[i, j]);
            if (!same) throw new InvalidOperationException($"Baseline2000B differs from the library at t = {t:R}");
            bitsLibrary++;

            // The parsed series against SOFA, to the bit.
            var n = Nutation2000A.P03(t, Nutation2000A.Nut00a(t));
            if (!n.dpsi.Equals(r.Nut06aDpsi) || !n.deps.Equals(r.Nut06aDeps))
                throw new InvalidOperationException($"Nut00a + P03 differs from iauNut06a at t = {t:R}: {n.dpsi - r.Nut06aDpsi:E3}, {n.deps - r.Nut06aDeps:E3}");
            bitsNut++;
            var (x, y) = CipXy2006.Xy06(t);
            if (!x.Equals(r.Xy06X) || !y.Equals(r.Xy06Y))
                throw new InvalidOperationException($"Xy06 differs from iauXy06 at t = {t:R}: {x - r.Xy06X:E3}, {y - r.Xy06Y:E3}");
            bitsXy++;
        }
        Console.WriteLine($"Check: Baseline2000B is the library's Iau2006Model bit for bit (X, Y, s, TIRS -> ICRF) on {bitsLibrary} epochs;");
        Console.WriteLine($"       Nut00a + P03 is iauNut06a bit for bit on {bitsNut} epochs; Xy06 is iauXy06 bit for bit on {bitsXy} epochs.");
    }

    private static string Row(string name, Stat dx, Stat dy, Stat ds, Stat angle) =>
        $"| {name} | {dx.Max:E2} ({dx.Max / Uas:F4}) | {dx.Rms / Uas:F4} | {dy.Max:E2} ({dy.Max / Uas:F4}) | {dy.Rms / Uas:F4} | "
        + $"{ds.Max:E2} ({ds.Max / Uas:F4}) | {angle.Max:E2} ({angle.Max * EarthRadius * 1e3:F4} mm) | {angle.Rms * EarthRadius * 1e3:F4} mm |";

    private const string Header =
        "| Comparison | max |ΔX| rad (µas) | RMS ΔX µas | max |ΔY| rad (µas) | RMS ΔY µas | max |Δs| rad (µas) | max angle rad (at 6378137 m) | RMS angle |\n"
        + "|---|---|---|---|---|---|---|---|";

    internal static void Run(List<SofaRow> rows)
    {
        var routes = new Routes();
        var chains = new (string Name, Func<double, double, Orientation> Evaluate)[]
        {
            ("B (2000B, the library)", Routes.B),
            ("R1 faithful", Routes.R1Faithful),
            ("R1 SinCos", Routes.R1SinCos),
            ("R1 table", routes.R1Table),
            ("R2 faithful", Routes.R2Faithful),
            ("R2 SinCos", Routes.R2SinCos),
            ("R2 table, s of CioLocator", routes.R2TableLibraryS),
            ("R2 table, s from the table", routes.R2Table),
            ("R2 blocked, s from the table", routes.R2Blocked),
        };
        var results = chains.Select(c => rows.Select(r => c.Evaluate(r.T, r.Ut1Days)).ToArray()).ToArray();

        Console.WriteLine($"\nAgreement on {rows.Count} epochs, 1990-01-01 to 2040-01-01 UTC (UT1 = UTC), 1 µas = {Uas:E6} rad.");
        Console.WriteLine("References: S = the series route of SOFA (iauXy06, iauS06, iauC2tcio(iauC2ixys, ERA, I)); "
                          + "M = the matrix route of SOFA (iauXys06a, the same GCRS -> TIRS); C = iauC2t06a with xp = yp = 0 (R3(s') kept).");
        foreach (var (refName, refX, refY, refS, refM) in new (string, Func<SofaRow, double>, Func<SofaRow, double>, Func<SofaRow, double>, Func<SofaRow, Rotation3>)[]
                 {
                     ("S (iauXy06 + iauS06)", r => r.Xy06X, r => r.Xy06Y, r => r.S06, r => r.Series),
                     ("M (iauXys06a)", r => r.Xys06aX, r => r.Xys06aY, r => r.Xys06aS, r => r.Matrix),
                 })
        {
            Console.WriteLine($"\nAgainst {refName}:\n{Header}");
            for (int c = 0; c < chains.Length; c++)
            {
                Stat dx = new(), dy = new(), ds = new(), angle = new();
                for (int k = 0; k < rows.Count; k++)
                {
                    var o = results[c][k];
                    dx.Add(o.X - refX(rows[k]));
                    dy.Add(o.Y - refY(rows[k]));
                    ds.Add(o.S - refS(rows[k]));
                    angle.Add(o.TirsToIcrf.Transpose().AngleTo(refM(rows[k])));
                }
                Console.WriteLine(Row(chains[c].Name, dx, dy, ds, angle));
            }
        }

        // SOFA's own routes against each other, and the s' that iauC2t06a keeps.
        Console.WriteLine($"\nSOFA against itself:\n{Header}");
        {
            Stat dx = new(), dy = new(), ds = new(), angle = new();
            foreach (var r in rows)
            {
                dx.Add(r.Xys06aX - r.Xy06X);
                dy.Add(r.Xys06aY - r.Xy06Y);
                ds.Add(r.Xys06aS - r.S06);
                angle.Add(r.Matrix.AngleTo(r.Series));
            }
            Console.WriteLine(Row("M - S (iauXys06a - iauXy06)", dx, dy, ds, angle));
            Stat none = new(), a2 = new(), a3 = new();
            foreach (var r in rows)
            {
                a2.Add(r.C2t06a.AngleTo(r.Matrix));
                a3.Add(r.C2t06a.AngleTo(r.Series));
            }
            Console.WriteLine(Row("C - M (iauC2t06a: s' only)", none, none, none, a2));
            Console.WriteLine(Row("C - S", none, none, none, a3));

            Console.WriteLine("\nM - S by decade (TT):\n| Years | max |ΔX| µas | max |ΔY| µas | max angle mm |\n|---|---|---|---|");
            for (int decade = 1990; decade < 2040; decade += 10)
            {
                double lo = (decade - 2000) * 365.25, hi = (decade + 10 - 2000) * 365.25;
                Stat bx = new(), by = new(), ba = new();
                foreach (var r in rows.Where(r => r.TtDays >= lo && r.TtDays < hi))
                {
                    bx.Add(r.Xys06aX - r.Xy06X);
                    by.Add(r.Xys06aY - r.Xy06Y);
                    ba.Add(r.Matrix.AngleTo(r.Series));
                }
                Console.WriteLine($"| {decade}-{decade + 10} | {bx.Max / Uas:F4} | {by.Max / Uas:F4} | {ba.Max * EarthRadius * 1e3:F4} |");
            }
        }

        Console.WriteLine($"\nThe routes against each other:\n{Header}");
        void Pair(int a, int b)
        {
            Stat dx = new(), dy = new(), ds = new(), angle = new();
            for (int k = 0; k < rows.Count; k++)
            {
                var p = results[a][k];
                var q = results[b][k];
                dx.Add(p.X - q.X);
                dy.Add(p.Y - q.Y);
                ds.Add(p.S - q.S);
                angle.Add(p.TirsToIcrf.AngleTo(q.TirsToIcrf));
            }
            Console.WriteLine(Row($"{chains[a].Name} - {chains[b].Name}", dx, dy, ds, angle));
        }
        Pair(1, 4); // R1 - R2 faithful
        Pair(3, 7); // R1 table - R2 table
        Pair(2, 1); // SinCos - faithful
        Pair(3, 1); // table - faithful
        Pair(5, 4);
        Pair(6, 4);
        Pair(7, 4);
        Pair(8, 4);
        Pair(3, 8); // R1 table - R2 blocked
        Pair(1, 0); // R1 - B
        Pair(4, 0); // R2 - B
    }
}
