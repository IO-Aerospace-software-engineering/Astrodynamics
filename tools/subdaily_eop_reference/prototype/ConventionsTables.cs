using System.Globalization;
using System.Text.RegularExpressions;

namespace SubdailyEopReference;

/// <summary>
/// The rows of Tables 5.1a, 5.1b (chapter 5) and 8.2a, 8.2b, 8.3a, 8.3b (chapter 8) of the IERS Conventions (2010), read
/// from the text <c>pdftotext -layout</c> makes of icc5.pdf and icc8.pdf: the six multipliers, the Doodson number, the
/// period in days and the four coefficients (sin and cos of the two quantities).
/// </summary>
internal sealed record ConventionsRow(string Table, int[] Multipliers, double Period, double[] Values)
{
    public string Key => string.Join(',', Multipliers);
}

internal static class ConventionsTables
{
    private static readonly Regex TableHeading = new(@"^\s*Table (\d\.\d[ab]):");
    private static readonly Regex Doodson = new(@"^\d{3}\.\d{3}$");

    public static List<ConventionsRow> Read(string path)
    {
        var rows = new List<ConventionsRow>();
        string? table = null;
        foreach (string raw in File.ReadLines(path))
        {
            var heading = TableHeading.Match(raw);
            if (heading.Success)
            {
                table = heading.Groups[1].Value;
                continue;
            }

            if (table == null || table is "8.1" or "8.4")
                continue;
            var tokens = raw.Replace('\u2212', '-').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int d = Array.FindIndex(tokens, t => Doodson.IsMatch(t));
            if (d < 6 || tokens.Length != d + 6)
                continue;
            var mult = new int[6];
            bool ok = true;
            for (int i = 0; i < 6; i++)
                ok &= int.TryParse(tokens[d - 6 + i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out mult[i]);
            if (!ok)
                continue;
            var period = double.Parse(tokens[d + 1], CultureInfo.InvariantCulture);
            var values = tokens[(d + 2)..].Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray();
            rows.Add(new ConventionsRow(table, mult, period, values));
        }

        return rows;
    }
}
