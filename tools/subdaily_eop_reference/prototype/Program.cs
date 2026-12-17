using System.Diagnostics;
using System.Globalization;
using SubdailyEopReference;

// Measurements of the sub-daily EOP corrections for the design of #993 (scope item 3); see ../README.md.
//   tables   EOPDIR ICC5TXT ICC8TXT        read the coefficient tables from the Fortran and check them
//   compare  EOPDIR DUMP                   the C# ports against the gfortran outputs of subdaily_ref dump
//   timeargs EOPDIR MJD0 MJD1 STEPMIN      the effect of the time scale of the arguments
//   bench    EOPDIR                        the cost of a call
//   generate EOPDIR DUMP OUT               write IersSubdailyTermsData.cs, once the tables reproduce gfortran on DUMP
//   library  EOPDIR DUMP                   the library's IersSubdailyTerms against gfortran, and its cost (built only
//                                          when the library's IersSubdailyTermsData.cs exists)
const double MicroArcsecond = 4.84813681109535994e-12;
const double EquatorialRadius = 6378137.0;
const double EarthRate = 7.292115e-5;
var inv = CultureInfo.InvariantCulture;

string mode = args.Length > 0 ? args[0] : "";
string eop = args.Length > 1 ? args[1] : "";
FortranTable Read(string file, string routine, string mult) => FortranDataTables.Read(Path.Combine(eop, file), routine, mult);
FortranTable Decimal(FortranTable t) => new() { Routine = t.Routine, Multipliers = t.Multipliers, Columns = t.DecimalColumns, DecimalColumns = t.DecimalColumns };

var oceans = Read("interp.f", "PMUT1_OCEANS", "NARG");
var gravi = Read("interp.f", "PM_GRAVI", "NARG");
var pmsdnut2 = Read("PMSDNUT2.F", "PMSDNUT2", "IARG");
var utlibr = Read("UTLIBR.F", "UTLIBR", "IARG");
var model = new IersSubdaily(oceans, gravi, pmsdnut2, utlibr);
double Ground(double xUas, double yUas, double ut1Us) =>
    EquatorialRadius * Math.Sqrt(Math.Pow(xUas * MicroArcsecond, 2) + Math.Pow(yUas * MicroArcsecond, 2) + Math.Pow(EarthRate * ut1Us * 1e-6, 2));

switch (mode)
{
    case "tables": Tables(args[2], args[3]); break;
    case "compare": Compare(args[2]); break;
    case "timeargs": TimeArguments(double.Parse(args[2], inv), double.Parse(args[3], inv), double.Parse(args[4], inv)); break;
    case "bench": Bench(); break;
    case "generate": Generate(args[2], args[3]); break;
#if LIBRARY_TERMS
    case "library": Library(args[2]); break;
#endif
    default: Console.WriteLine("mode: tables | compare | timeargs | bench | generate | library"); break;
}

void Tables(string icc5, string icc8)
{
    Console.WriteLine($"PMUT1_OCEANS {oceans.Count} rows, PM_GRAVI {gravi.Count}, PMSDNUT2 {pmsdnut2.Count}, UTLIBR {utlibr.Count}");
    Require(oceans.Count == 71 && gravi.Count == 10 && pmsdnut2.Count == 25 && utlibr.Count == 11, "row counts 71, 10, 25, 11");
    Require(oceans.Multipliers.Select(m => string.Join(',', m)).Distinct().Count() == 71, "the 71 arguments of PMUT1_OCEANS are distinct");
    foreach (var m in gravi.Multipliers.Concat(pmsdnut2.Multipliers.Skip(15)).Concat(utlibr.Multipliers))
        model.IndexOf(m);
    Console.WriteLine("every argument of PM_GRAVI, of the diurnal PMSDNUT2 and of UTLIBR is one of PMUT1_OCEANS");
    Require(gravi.Multipliers.Zip(pmsdnut2.Multipliers.Skip(15)).All(p => p.First.SequenceEqual(p.Second)), "PM_GRAVI and PMSDNUT2 rows 16-25: same arguments, same order");

    // The periods: the rates of (GMST + pi, l, l', F, D, Omega) at J2000, in rad/day (linear terms)
    double[] rate = [(8640184.812866 + 3155760000.0) * 15.0, 1717915923.2178, 129596581.0481, 1739527262.8478, 1602961601.2090, -6962890.5431];
    double Period(int[] m) => 2.0 * Math.PI / Math.Abs(m.Select((k, i) => k * rate[i] * Math.PI / 648000.0 / 36525.0).Sum());
    double worstPer = 0.0;
    foreach (var t in new[] { pmsdnut2, utlibr })
        for (int j = 0; j < t.Count; j++)
            if (t.Multipliers[j][0] != 0 || t.Multipliers[j].Skip(1).Any(k => k != 0))
                worstPer = Math.Max(worstPer, Math.Abs(Period(t.Multipliers[j]) / t["PER"][j] - 1.0));
    Console.WriteLine($"PER of PMSDNUT2 and UTLIBR against the period of the arguments: largest relative difference {worstPer:E2}");
    Require(worstPer < 2e-6, "periods of the PER column");

    var conventions = ConventionsTables.Read(icc5).Concat(ConventionsTables.Read(icc8)).ToList();
    foreach (var g in conventions.GroupBy(r => r.Table).OrderBy(g => g.Key))
        Console.WriteLine($"Conventions Table {g.Key}: {g.Count()} rows");
    double worstTablePer = conventions.Max(r => Math.Abs(Period(r.Multipliers) / r.Period - 1.0));
    Console.WriteLine($"Conventions periods against the period of the arguments: largest relative difference {worstTablePer:E2}");

    // Each coefficient of a routine against the printed table: the largest |difference| and the rows beyond the rounding
    void Against(string tables, FortranTable t, string[] columns, int[] tableColumns, double rounding, int skip = 0)
    {
        var rows = conventions.Where(r => tables.Contains(r.Table)).ToDictionary(r => r.Key);
        Require(rows.Count == t.Count - skip, $"{t.Routine} has {t.Count - skip} rows and Tables {tables} {rows.Count}");
        double worst = 0.0;
        for (int j = skip; j < t.Count; j++)
        {
            var row = rows[string.Join(',', t.Multipliers[j])];
            for (int c = 0; c < columns.Length; c++)
            {
                double d = Math.Abs(t.DecimalColumns[columns[c]][j] - row.Values[tableColumns[c]]);
                worst = Math.Max(worst, d);
                if (d > rounding + 1e-9)
                    Console.WriteLine($"   {t.Routine} row {j + 1} ({row.Key}) {columns[c]} = {t.DecimalColumns[columns[c]][j]} against Table {row.Table} {row.Values[tableColumns[c]]}");
            }
        }

        Console.WriteLine($"{t.Routine} {string.Join('/', columns)} against Tables {tables}: largest |difference| {worst:F3} (rounding of the table {rounding})");
    }

    Against("8.2a 8.2b", oceans, ["XSIN", "XCOS", "YSIN", "YCOS"], [0, 1, 2, 3], 0.05);
    Against("8.3a 8.3b", oceans, ["UTSIN", "UTCOS"], [0, 1], 0.005);
    Against("5.1a", pmsdnut2, ["XS", "XC", "YS", "YC"], [0, 1, 2, 3], 0.0);
    Against("5.1b", utlibr, ["DUT1S", "DUT1C", "DLODS", "DLODC"], [0, 1, 2, 3], 0.0);
    var diurnal = conventions.Where(r => r.Table == "5.1a" && r.Multipliers[0] == 1).ToDictionary(r => r.Key);
    double worstGravi = 0.0;
    for (int j = 0; j < gravi.Count; j++)
    {
        var row = diurnal[string.Join(',', gravi.Multipliers[j])];
        string[] cols = ["XSIN", "XCOS", "YSIN", "YCOS"];
        for (int c = 0; c < 4; c++)
            worstGravi = Math.Max(worstGravi, Math.Abs(gravi.DecimalColumns[cols[c]][j] - row.Values[c]));
    }

    Console.WriteLine($"PM_GRAVI against the 10 diurnal rows of Table 5.1a: largest |difference| {worstGravi:F3} (rounding of the table 0.05)");

    // What gfortran stores: single-precision values widened
    double widen = 0.0;
    foreach (var t in new[] { oceans, gravi, pmsdnut2, utlibr })
        foreach (var (name, col) in t.Columns.Where(c => c.Key != "PER"))
            for (int j = 0; j < col.Length; j++)
                widen = Math.Max(widen, Math.Abs(col[j] - t.DecimalColumns[name][j]));
    Console.WriteLine($"gfortran's stored coefficients against their decimal text: largest |difference| {widen:E2} µas or µs (single precision; PER, unused, left out)");
}

void Compare(string dump)
{
    var dec = new IersSubdaily(Decimal(oceans), Decimal(gravi), Decimal(pmsdnut2), Decimal(utlibr));
    var lines = File.ReadAllLines(dump);
    // columns: mjd, PMUT1 x y ut1, PM_GRAVI x y, PMSDNUT2 x y, UTLIBR, ORTHO_EOP x y ut1
    string[] names = ["PMUT1_OCEANS x", "PMUT1_OCEANS y", "PMUT1_OCEANS UT1", "PM_GRAVI x", "PM_GRAVI y", "PMSDNUT2 x", "PMSDNUT2 y", "UTLIBR UT1",
        "merged interp.f set x", "merged interp.f set y", "merged interp.f set UT1", "merged + UTLIBR UT1",
        "merged, interp.f args, x", "merged, interp.f args, y", "merged, interp.f args, UT1",
        "by products - merged x", "by products - merged y", "by products - merged UT1"];
    var worst = new double[names.Length];
    var exact = new int[names.Length];
    var worstDec = new double[8];
    double worstGround = 0.0;
    double minMjd = double.MaxValue, maxMjd = double.MinValue;
    foreach (string line in lines)
    {
        var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, inv)).ToArray();
        double mjd = f[0];
        minMjd = Math.Min(minMjd, mjd); maxMjd = Math.Max(maxMjd, mjd);
        var mine = Evaluate(model, mjd);
        var mineDec = Evaluate(dec, mjd);
        model.Merged(mjd, mjd, false, out double mx, out double my, out double mu);
        model.Merged(mjd, mjd, true, out _, out _, out double mul);
        model.Merged(mjd, mjd, false, out double ix, out double iy, out double iu, interpArguments: true);
        model.MergedByProducts(mjd, mjd, true, out double px, out double py, out double pu);
        double[] reference = [f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8], f[1] + f[4], f[2] + f[5], f[3], f[3] + f[8], f[1] + f[4], f[2] + f[5], f[3], mx, my, mul];
        double[] values = [.. mine, mx, my, mu, mul, ix, iy, iu, px, py, pu];
        for (int k = 0; k < names.Length; k++)
        {
            double d = Math.Abs(values[k] - reference[k]);
            worst[k] = Math.Max(worst[k], d);
            if (d == 0.0) exact[k]++;
        }

        for (int k = 0; k < 8; k++)
            worstDec[k] = Math.Max(worstDec[k], Math.Abs(mineDec[k] - reference[k]));
        worstGround = Math.Max(worstGround, Ground(mx - reference[8], my - reference[9], mul - reference[11]));
    }

    Console.WriteLine($"{lines.Length} epochs, MJD {minMjd:F3} to {maxMjd:F3}");
    Console.WriteLine($"{"quantity",-26}{"max |C# - gfortran|",22}{"bit for bit",14}{"decimal coefficients",24}");
    for (int k = 0; k < names.Length; k++)
        Console.WriteLine($"{names[k],-26}{worst[k],22:E3}{exact[k],14}{(k < 8 ? worstDec[k].ToString("E3", inv) : ""),24}");
    Console.WriteLine($"merged form (x, y of interp.f, UT1 of interp.f + UTLIBR) on the ground: largest {worstGround:E3} m");
}

// PMUT1_OCEANS x, y (µas), UT1 (µs); PM_GRAVI x, y (µas); PMSDNUT2 x, y (µas); UTLIBR (µs): the units of the driver
double[] Evaluate(IersSubdaily m, double mjd)
{
    m.Pmut1Oceans(mjd, out double ox, out double oy, out double ou);
    m.PmGravi(mjd, out double gx, out double gy);
    m.Pmsdnut2(mjd, out double px, out double py);
    return [ox * 1e6, oy * 1e6, ou * 1e6, gx * 1e6, gy * 1e6, px, py, m.Utlibr(mjd)];
}

void TimeArguments(double mjd0, double mjd1, double stepMinutes)
{
    // TT - UTC = 69.184 s (from 2017); UT1 - UTC within 0.9 s is left out (its effect: README.md)
    const double ttMinusUtc = 69.184 / 86400.0;
    var cases = new (string name, Func<double, (double gmst, double del)> map)[]
    {
        ("GMST of UTC, Delaunay of TT (the Conventions' scales, UT1 ~ UTC)", m => (m, m + ttMinusUtc)),
        ("GMST and Delaunay of TT (an MJD TT given to interp.f)", m => (m + ttMinusUtc, m + ttMinusUtc)),
    };
    foreach (var (name, map) in cases)
    {
        double wx = 0, wy = 0, wu = 0, wg = 0, sx = 0, sy = 0, su = 0;
        long n = 0;
        for (double mjd = mjd0; mjd <= mjd1; mjd += stepMinutes / 1440.0, n++)
        {
            model.Merged(mjd, mjd, true, out double x0, out double y0, out double u0);
            var (g, d) = map(mjd);
            model.Merged(g, d, true, out double x1, out double y1, out double u1);
            double dx = x1 - x0, dy = y1 - y0, du = u1 - u0;
            wx = Math.Max(wx, Math.Abs(dx)); wy = Math.Max(wy, Math.Abs(dy)); wu = Math.Max(wu, Math.Abs(du));
            wg = Math.Max(wg, Ground(dx, dy, du));
            sx += dx * dx; sy += dy * dy; su += du * du;
        }

        Console.WriteLine($"{name}, against all of UTC (interp.f), {n} epochs:");
        Console.WriteLine($"   x max {wx:F4} uas rms {Math.Sqrt(sx / n):F4}; y max {wy:F4} rms {Math.Sqrt(sy / n):F4}; UT1 max {wu:F5} us rms {Math.Sqrt(su / n):F5}; ground max {wg * 1e3:F4} mm");
    }
}

void Bench()
{
    const int n = 1 << 18;
    var rng = new Random(993);
    var mjds = Enumerable.Range(0, n).Select(_ => 47892.0 + 18262.0 * rng.NextDouble()).ToArray();
    var cases = new (string name, Func<double, double> f)[]
    {
        ("PMUT1_OCEANS port (71 terms, 71 sin + 71 cos)", m => { model.Pmut1Oceans(m, out var x, out var y, out var u); return x + y + u; }),
        ("PM_GRAVI port (10 terms, 10 sin + 10 cos)", m => { model.PmGravi(m, out var x, out var y); return x + y; }),
        ("PMSDNUT2 port (10 terms, 20 sin + 20 cos)", m => { model.Pmsdnut2(m, out var x, out var y); return x + y; }),
        ("UTLIBR port (11 terms, 11 sin + 11 cos)", m => model.Utlibr(m)),
        ("the four ports (interp.f + UTLIBR)", m =>
        {
            model.Pmut1Oceans(m, out var x, out var y, out var u); model.PmGravi(m, out var gx, out var gy);
            return x + y + u + gx + gy + model.Utlibr(m);
        }),
        ("merged, 71 terms, 71 SinCos, UTLIBR folded in", m => { model.Merged(m, m, true, out var x, out var y, out var u); return x + y + u; }),
        ("merged, without UTLIBR", m => { model.Merged(m, m, false, out var x, out var y, out var u); return x + y + u; }),
        ("merged by products, 6 SinCos, UTLIBR folded in", m => { model.MergedByProducts(m, m, true, out var x, out var y, out var u); return x + y + u; }),
    };
    Console.WriteLine($"{n} calls per run, 9 runs after 3 warm-up runs; ns per call (min / median), .NET {Environment.Version}, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}, {Environment.ProcessorCount} CPUs");
    foreach (var (name, f) in cases)
    {
        double sink = 0.0;
        var times = new List<double>();
        for (int r = 0; r < 12; r++)
        {
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
                sink += f(mjds[i]);
            sw.Stop();
            if (r >= 3) times.Add(sw.Elapsed.TotalNanoseconds / n);
        }

        times.Sort();
        Console.WriteLine($"   {name,-50} {times[0],8:F1} / {times[times.Count / 2],8:F1}   (sink {sink:E2})");
    }
}

// The gfortran outputs of subdaily_ref dump: mjd, PMUT1 x y ut1, PM_GRAVI x y, PMSDNUT2 x y, UTLIBR, ORTHO_EOP x y ut1
List<double[]> ReadDump(string dump) =>
    File.ReadLines(dump).Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, inv)).ToArray()).ToList();

void Generate(string dump, string output)
{
    // The values written, read back: each coefficient the double gfortran holds, to the bit
    string Literal(double v)
    {
        string text = v.ToString("R", inv);
        Require(double.Parse(text, inv) == v && BitConverter.DoubleToInt64Bits(double.Parse(text, inv)) == BitConverter.DoubleToInt64Bits(v), $"round trip of {text}");
        return text.Contains('.') || text.Contains('E') ? text : text + ".0";
    }

    foreach (var t in new[] { oceans, gravi, utlibr })
        foreach (var m in t.Multipliers)
            Require(m.Length == 6 && m.All(k => k is >= -3 and <= 3), $"{t.Routine}: multipliers within -3 to 3");
    Require(oceans.Count == 71 && gravi.Count == 10 && utlibr.Count == 11, "row counts 71, 10, 11");
    Require(oceans.Multipliers.Select(m => string.Join(',', m)).Distinct().Count() == 71, "the 71 ocean arguments distinct");
    Require(utlibr.Multipliers.Select(m => string.Join(',', m)).Distinct().Count() == 11, "the 11 UTLIBR arguments distinct");
    foreach (var m in gravi.Multipliers.Concat(utlibr.Multipliers))
        model.IndexOf(m);

    // The tables reproduce the gfortran routines on every epoch of the dump, bit for bit, through the ports
    var rows = ReadDump(dump);
    Require(rows.Count >= 10000, "a dump of 10000 epochs or more");
    foreach (var f in rows)
    {
        double mjd = f[0];
        model.Pmut1Oceans(mjd, out double ox, out double oy, out double ou);
        model.PmGravi(mjd, out double gx, out double gy);
        double u = model.Utlibr(mjd);
        Require(ox * 1e6 == f[1] && oy * 1e6 == f[2] && ou * 1e6 == f[3], $"PMUT1_OCEANS at MJD {mjd:R}");
        Require(gx * 1e6 == f[4] && gy * 1e6 == f[5], $"PM_GRAVI at MJD {mjd:R}");
        Require(u == f[8], $"UTLIBR at MJD {mjd:R}");
    }

    Console.WriteLine($"PMUT1_OCEANS, PM_GRAVI and UTLIBR reproduce gfortran bit for bit on {rows.Count} epochs");

    // What the merged form would lose by evaluating PM_GRAVI on the ocean arguments and UTLIBR on interp.f's arguments
    double gw = 0.0, uw = 0.0;
    foreach (var f in rows)
    {
        model.PmGravi(f[0], out double gx, out double gy);
        model.PmGraviOnOceanArguments(f[0], out double hx, out double hy);
        gw = Math.Max(gw, Math.Max(Math.Abs(hx - gx), Math.Abs(hy - gy)) * 1e6);
        uw = Math.Max(uw, Math.Abs(model.UtlibrOnInterpArguments(f[0]) - f[8]));
    }

    Console.WriteLine($"PM_GRAVI on the ocean arguments (l' T^3 sign) against PM_GRAVI: {gw:E3} uas");
    Console.WriteLine($"UTLIBR on interp.f's arguments against UTLIBR: {uw:E3} us ({uw * 1e-6 * EarthRate * EquatorialRadius:E3} m)");

    var w = new System.Text.StringBuilder();
    w.Append("""
// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
// <auto-generated>
// Written by tools/subdaily_eop_reference/prototype (mode generate) from the DATA statements of interp.f and UTLIBR.F,
// after its tables reproduced the gfortran-compiled PMUT1_OCEANS, PM_GRAVI and UTLIBR bit for bit. Do not edit by hand:
// regenerate (tools/subdaily_eop_reference/README.md).
// </auto-generated>
using System;

namespace IO.Astrodynamics.Frames;

/// <summary>
/// The coefficients of the sub-daily EOP corrections of <see cref="IersSubdailyTerms"/> (#993): the IERS Conventions (2010)
/// Tables 8.2a/b and 8.3a/b (ocean tides in x_p, y_p and UT1, Ray et al. 1994 as fitted by the IERS) and Table 5.1a
/// (diurnal libration of the pole), as carried by the routines PMUT1_OCEANS and PM_GRAVI of the IERS program interp.f
/// (Ch. Bizouard, Observatoire de Paris, 2002, corrected September 2007), and Table 5.1b (libration of UT1) as carried by
/// UTLIBR.F (IERS Conventions Center, A. Brzezinski). Their use, the coefficients carried as numbers in code, was confirmed
/// by S. Guillet, 2026-12-17. This is a derived work: neither IERS Conventions software nor distributed or endorsed by the
/// IERS Conventions Center; the original routines are not reproduced, only their coefficients, and the evaluation of
/// <see cref="IersSubdailyTerms"/> differs from theirs (one merged loop, its own arithmetic; see its remarks).
/// </summary>
/// <remarks>
/// Each coefficient is the double gfortran holds: interp.f declares its arrays REAL*4 and UTLIBR.F gives its DOUBLE
/// PRECISION arrays default-REAL literals, so each decimal value of the source is rounded to single precision and widened,
/// up to 6.1e-6 µas or µs from its text. Each row's multipliers are those of (GMST + π, l, l', F, D, Ω).
/// </remarks>
internal static class IersSubdailyTermsData
{

""");
    void Table(string name, string summary, FortranTable t, string[] columns, string columnSummary)
    {
        w.Append($"    /// <summary>The number of rows of {summary}.</summary>\n");
        w.Append($"    internal const int {name}TermCount = {t.Count};\n\n");
        w.Append($"    /// <summary>The multipliers of the rows of {summary}, six per row.</summary>\n");
        w.Append($"    internal static ReadOnlySpan<sbyte> {name}Multipliers => new sbyte[]\n    {{\n");
        foreach (var m in t.Multipliers)
            w.Append("        ").Append(string.Join(", ", m.Select(k => k.ToString(inv)))).Append(",\n");
        w.Append("    };\n\n");
        w.Append($"    /// <summary>The coefficients of {summary}, per row {columnSummary}.</summary>\n");
        w.Append($"    internal static ReadOnlySpan<double> {name}Coefficients => new double[]\n    {{\n");
        for (int j = 0; j < t.Count; j++)
            w.Append("        ").Append(string.Join(", ", columns.Select(c => Literal(t[c][j])))).Append(",\n");
        w.Append("    };\n");
    }

    Table("Ocean", "PMUT1_OCEANS (Tables 8.2a/b, 8.3a/b)", oceans, ["XSIN", "XCOS", "YSIN", "YCOS", "UTSIN", "UTCOS"],
        "x_p sin, x_p cos, y_p sin, y_p cos (µas), UT1 sin, UT1 cos (µs)");
    w.Append('\n');
    Table("PoleLibration", "PM_GRAVI (Table 5.1a, diurnal)", gravi, ["XSIN", "XCOS", "YSIN", "YCOS"],
        "x_p sin, x_p cos, y_p sin, y_p cos (µas)");
    w.Append('\n');
    Table("Ut1Libration", "UTLIBR (Table 5.1b)", utlibr, ["DUT1S", "DUT1C"], "UT1 sin, UT1 cos (µs)");
    w.Append("}\n");
    File.WriteAllText(output, w.ToString().Replace("\r\n", "\n"));
    Console.WriteLine($"written {output}");
}

#if LIBRARY_TERMS
// The library's IersSubdailyTerms (compiled into this tool from IO.Astrodynamics/Frames) against the gfortran outputs of the
// dump (PMUT1_OCEANS + PM_GRAVI in x_p, y_p, PMUT1_OCEANS + UTLIBR in UT1), and its cost
void Library(string dump)
{
    var rows = ReadDump(dump);
    double wx = 0, wy = 0, wu = 0;
    int ex = 0, ey = 0, eu = 0;
    const double arcsec = Math.PI / 648000.0;
    foreach (var f in rows)
    {
        IO.Astrodynamics.Frames.IersSubdailyTerms.Evaluate(f[0], out double x, out double y, out double u);
        double rx = (f[1] + f[4]) * 1e-6 * arcsec, ry = (f[2] + f[5]) * 1e-6 * arcsec, ru = (f[3] + f[8]) * 1e-6;
        double dx = Math.Abs(x - rx) / MicroArcsecond, dy = Math.Abs(y - ry) / MicroArcsecond, du = Math.Abs(u - ru) * 1e6;
        wx = Math.Max(wx, dx); wy = Math.Max(wy, dy); wu = Math.Max(wu, du);
        if (dx == 0) ex++;
        if (dy == 0) ey++;
        if (du == 0) eu++;
    }

    Console.WriteLine($"library against gfortran on {rows.Count} epochs: x_p {wx:E3} uas ({ex} equal), y_p {wy:E3} uas ({ey}), UT1 {wu:E3} us ({eu})");

    const int n = 1 << 18;
    var rng = new Random(993);
    var mjds = Enumerable.Range(0, n).Select(_ => 47892.0 + 18262.0 * rng.NextDouble()).ToArray();
    var times = new List<double>();
    double sink = 0.0;
    for (int r = 0; r < 12; r++)
    {
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < n; i++)
        {
            IO.Astrodynamics.Frames.IersSubdailyTerms.Evaluate(mjds[i], out double x, out double y, out double u);
            sink += x + y + u;
        }

        sw.Stop();
        if (r >= 3) times.Add(sw.Elapsed.TotalNanoseconds / n);
    }

    times.Sort();
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 1000; i++)
        IO.Astrodynamics.Frames.IersSubdailyTerms.Evaluate(mjds[i], out _, out _, out _);
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
    Console.WriteLine($"IersSubdailyTerms.Evaluate: {times[0]:F1} / {times[times.Count / 2]:F1} ns per call (min / median of 9 runs of {n}), {allocated} B allocated by 1000 calls, .NET {Environment.Version}, {System.Runtime.InteropServices.RuntimeInformation.OSDescription} (sink {sink:E2})");
}
#endif

static void Require(bool condition, string what)
{
    if (!condition) throw new InvalidDataException("check failed: " + what);
}
