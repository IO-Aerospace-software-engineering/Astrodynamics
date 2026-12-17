using System.Globalization;
using System.Text.RegularExpressions;

namespace SubdailyEopReference;

/// <summary>
/// The rows of the DATA statements of one Fortran subroutine: the six integer multipliers of (GMST + π, l, l', F, D, Ω)
/// and the real columns, each as gfortran stores it (a literal without a D exponent is a default REAL, rounded to single
/// precision and then widened; a REAL*4 array rounds again to single), and as the decimal text reads.
/// </summary>
internal sealed class FortranTable
{
    public required string Routine { get; init; }
    public required int[][] Multipliers { get; init; }
    public required Dictionary<string, double[]> Columns { get; init; }
    public required Dictionary<string, double[]> DecimalColumns { get; init; }
    public int Count => Multipliers.Length;
    public double[] this[string column] => Columns[column];
}

/// <summary>
/// Reads the coefficient tables of the IERS routines from their DATA statements (fixed-form Fortran 77): no value is typed
/// by hand. Each statement is checked: the values fill rows × columns exactly, the integers are integers, the rows cover the
/// range of the implied DO loop.
/// </summary>
internal static class FortranDataTables
{
    private static readonly Regex Subroutine = new(@"^\s+SUBROUTINE\s+(\w+)", RegexOptions.IgnoreCase);
    private static readonly Regex ArrayRef = new(@"([A-Za-z]\w*)\s*\(([^()]*)\)");
    private static readonly Regex Loop = new(@",\s*([A-Za-z]\w*)\s*=\s*(\w+)\s*,\s*(\w+)\s*\)");
    private static readonly Regex IntegerLiteral = new(@"^[+-]?\d+$");

    public static FortranTable Read(string path, string routine, string multiplierArray)
    {
        var statements = Statements(path, routine);
        var parameters = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var single = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var integer = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in statements)
        {
            foreach (Match m in Regex.Matches(s, @"PARAMETER\s*\(\s*(\w+)\s*=\s*(\d+)\s*\)", RegexOptions.IgnoreCase))
                parameters[m.Groups[1].Value] = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            var declared = Regex.Match(s, @"^(REAL\*4|INTEGER)\s+(.*)$", RegexOptions.IgnoreCase);
            if (declared.Success)
            {
                var names = Regex.Replace(declared.Groups[2].Value, @"\([^()]*\)", "").Split(',').Select(n => n.Trim());
                (declared.Groups[1].Value.StartsWith("REAL", StringComparison.OrdinalIgnoreCase) ? single : integer).UnionWith(names);
            }
        }

        var rows = new SortedDictionary<int, (int[] mult, Dictionary<string, (double gf, double dec)> values)>();
        string[]? columnOrder = null;
        foreach (var s in statements.Where(s => s.StartsWith("DATA", StringComparison.OrdinalIgnoreCase)))
        {
            int first = s.IndexOf('/'), last = s.LastIndexOf('/');
            string list = s[4..first];
            if (!list.Contains(multiplierArray, StringComparison.OrdinalIgnoreCase))
                continue;
            var loops = Loop.Matches(list).Select(m => (var: m.Groups[1].Value, lo: Bound(m.Groups[2].Value, parameters), hi: Bound(m.Groups[3].Value, parameters))).ToList();
            var outer = loops[^1];
            var inner = loops.Take(loops.Count - 1).ToList();
            var columns = new List<string>();
            foreach (Match m in ArrayRef.Matches(list))
            {
                string name = m.Groups[1].Value.ToUpperInvariant();
                var subscripts = m.Groups[2].Value.Split(',').Select(x => x.Trim()).ToArray();
                var innerLoop = inner.FirstOrDefault(l => subscripts.Any(x => x.Equals(l.var, StringComparison.OrdinalIgnoreCase)));
                if (innerLoop.var != null)
                    for (int k = innerLoop.lo; k <= innerLoop.hi; k++) columns.Add(name);
                else
                    columns.Add(name);
            }

            var values = s[(first + 1)..last].Split(',').Select(v => v.Trim()).ToArray();
            int count = outer.hi - outer.lo + 1;
            if (values.Length != count * columns.Count)
                throw new InvalidDataException($"{routine}: {values.Length} values for {count} rows of {columns.Count} columns");
            var order = columns.Where(c => !c.Equals(multiplierArray, StringComparison.OrdinalIgnoreCase)).ToArray();
            columnOrder ??= order;
            if (!columnOrder.SequenceEqual(order))
                throw new InvalidDataException($"{routine}: the DATA statements list different columns");
            for (int r = 0; r < count; r++)
            {
                var mult = new List<int>();
                var dict = new Dictionary<string, (double, double)>();
                for (int c = 0; c < columns.Count; c++)
                {
                    string token = values[r * columns.Count + c];
                    string name = columns[c];
                    if (name.Equals(multiplierArray, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!IntegerLiteral.IsMatch(token) || !integer.Contains(name))
                            throw new InvalidDataException($"{routine}: multiplier '{token}' is not an integer");
                        mult.Add(int.Parse(token, CultureInfo.InvariantCulture));
                        continue;
                    }

                    dict[name] = Real(token, single.Contains(name));
                }

                if (mult.Count != 6)
                    throw new InvalidDataException($"{routine}: {mult.Count} multipliers in a row");
                if (!rows.TryAdd(outer.lo + r, (mult.ToArray(), dict)))
                    throw new InvalidDataException($"{routine}: row {outer.lo + r} given twice");
            }
        }

        if (columnOrder == null || rows.Count == 0)
            throw new InvalidDataException($"{routine}: no DATA statement of {multiplierArray}");
        if (rows.Keys.First() != 1 || rows.Keys.Last() != rows.Count)
            throw new InvalidDataException($"{routine}: rows 1 to {rows.Count} not all given");
        return new FortranTable
        {
            Routine = routine,
            Multipliers = rows.Values.Select(v => v.mult).ToArray(),
            Columns = columnOrder.ToDictionary(c => c, c => rows.Values.Select(v => v.values[c].gf).ToArray()),
            DecimalColumns = columnOrder.ToDictionary(c => c, c => rows.Values.Select(v => v.values[c].dec).ToArray()),
        };
    }

    private static int Bound(string text, Dictionary<string, int> parameters) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : parameters[text];

    // gfortran's value of a literal: a D exponent is DOUBLE PRECISION; any other real literal is a default REAL (single),
    // widened when stored in a DOUBLE PRECISION array (checked against gfortran 13, README.md); a REAL*4 array is single
    private static (double gf, double dec) Real(string token, bool singleArray)
    {
        if (IntegerLiteral.IsMatch(token))
            throw new InvalidDataException($"integer literal '{token}' in a real column");
        bool isDouble = token.Contains('D') || token.Contains('d');
        string text = token.Replace('D', 'E').Replace('d', 'E');
        double dec = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        double gf = isDouble ? dec : (double)float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (singleArray)
            gf = (float)gf;
        return (gf, dec);
    }

    // The statements of a subroutine, continuation lines joined; comment lines and trailing ! comments removed
    private static List<string> Statements(string path, string routine)
    {
        var statements = new List<string>();
        bool inside = false;
        foreach (string raw in File.ReadLines(path))
        {
            if (raw.Length == 0 || "Cc*!".Contains(raw[0]))
                continue;
            var sub = Subroutine.Match(raw);
            if (sub.Success)
                inside = sub.Groups[1].Value.Equals(routine, StringComparison.OrdinalIgnoreCase);
            if (!inside)
                continue;
            string line = raw;
            int bang = line.IndexOf('!');
            if (bang >= 0 && !line.Contains('\''))
                line = line[..bang];
            bool continuation = line.Length > 5 && !line.StartsWith('\t') && line[..5].Trim().Length == 0 && line[5] != ' ' && line[5] != '0';
            string body = line.StartsWith('\t') ? line.Trim() : (line.Length > 6 ? line[6..] : string.Empty);
            if (continuation && statements.Count > 0)
                statements[^1] += body.Trim();
            else if (body.Trim().Length > 0)
                statements.Add(body.Trim());
        }

        if (statements.Count == 0)
            throw new InvalidDataException($"{routine} not found in {path}");
        return statements;
    }
}
