// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using IO.Astrodynamics.Math;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// The values written in the comments of a CDM: a name in any case, its words separated by blanks or underscores, a colon, an equals
/// sign or a blank, one number or three separated by blanks or commas, and an optional unit in brackets. A comment of another form is not a value, never an error.
/// </summary>
internal static class CdmCommentReader
{
    private static readonly char[] Separators = [' ', '\t', ','];

    /// <summary>A radius in m, null when it is absent or not above 0.</summary>
    internal static double? Radius(IReadOnlyList<string> comments, params string[] names) =>
        Values(comments, 1, "m", names).Where(values => values[0] > 0.0).Select(values => (double?)values[0]).FirstOrDefault();

    /// <summary>A number, null when it is absent.</summary>
    internal static double? Number(IReadOnlyList<string> comments, string? unit, params string[] names) =>
        Values(comments, 1, unit, names).Select(values => (double?)values[0]).FirstOrDefault();

    /// <summary>A vector, null when it is absent.</summary>
    internal static Vector3? Vector(IReadOnlyList<string> comments, string unit, params string[] names) =>
        Values(comments, 3, unit, names).Select(values => (Vector3?)new Vector3(values[0], values[1], values[2])).FirstOrDefault();

    // Every readable value, by the order of the names, then of the comments
    private static IEnumerable<double[]> Values(IReadOnlyList<string> comments, int count, string? unit, string[] names) =>
        from name in names
        from comment in comments
        let values = Read(comment, name, count, unit)
        where values != null
        select values;

    private static double[]? Read(string comment, string name, int count, string? unit)
    {
        var text = comment.AsSpan().Trim();
        if (!StartsWithName(text, name))
        {
            return null;
        }

        text = text[name.Length..];
        var rest = text.TrimStart();
        if (rest.IsEmpty || (rest.Length == text.Length && rest[0] is not (':' or '=')))
        {
            // The name of another value that begins with this one
            return null;
        }

        var value = (rest[0] is ':' or '=' ? rest[1..] : rest).Trim().ToString();
        if (value.EndsWith(']'))
        {
            int open = value.LastIndexOf('[');
            if (open < 0 || !IsUnit(value[(open + 1)..^1].Trim(), unit))
            {
                return null;
            }

            value = value[..open];
        }

        var words = value.Split(Separators, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count == count + 1 && IsUnit(words[count], unit))
        {
            words.RemoveAt(count);
        }

        if (words.Count != count)
        {
            return null;
        }

        var numbers = new double[count];
        for (int i = 0; i < count; i++)
        {
            if (!double.TryParse(words[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]) || !double.IsFinite(numbers[i]))
            {
                return null;
            }
        }

        return numbers;
    }

    // The service writes "Exclusion Volume Radius", NASA "EXCLUSION_VOLUME_RADIUS"
    private static bool StartsWithName(ReadOnlySpan<char> text, string name) =>
        text.Length >= name.Length && text[..name.Length].ToString().Replace('_', ' ').Equals(name, StringComparison.OrdinalIgnoreCase);

    // The service writes m/sec
    private static bool IsUnit(string text, string? unit) =>
        string.Equals(text, unit, StringComparison.OrdinalIgnoreCase) ||
        (unit == "m/s" && string.Equals(text, "m/sec", StringComparison.OrdinalIgnoreCase));
}
