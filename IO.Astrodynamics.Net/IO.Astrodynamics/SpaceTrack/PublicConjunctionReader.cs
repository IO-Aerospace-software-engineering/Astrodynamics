// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Helpers;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>The rows of the public list of space-track.org, in JSON or in CSV, then the encounter of each.</summary>
internal static partial class PublicConjunctionReader
{
    private const string NotAList = "The text is not the public list of encounters of space-track.org in JSON or in CSV: ";

    private const string Distance = "MIN_RNG";
    private const string Tca = "TCA";

    // The fields without which a row is no encounter
    private static readonly string[] Needed = [Tca, Distance, "SAT1_ID", "SAT2_ID"];

    /// <summary>A date and a time of the calendar, a blank or a T between them, which the service writes in UTC without saying it.</summary>
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}:\d{2}(\.\d*)?Z?$", RegexOptions.CultureInvariant)]
    private static partial Regex Date();

    /// <summary>The fields of each row by their names, null for one that is no object; false for a text that is not a list.</summary>
    internal static bool TryReadRows(string text, out IReadOnlyList<Dictionary<string, string>?> rows, out string error)
    {
        rows = [];
        var trimmed = text.AsSpan().TrimStart('\uFEFF').Trim();
        if (trimmed.IsEmpty)
        {
            error = NotAList + "it is empty.";
            return false;
        }

        if (trimmed[0] is '[' or '{')
        {
            try
            {
                using var document = JsonDocument.Parse(trimmed.ToString());
                rows = document.RootElement.ValueKind == JsonValueKind.Array
                    ? document.RootElement.EnumerateArray().Select(FieldsOf).ToArray()
                    : [FieldsOf(document.RootElement)];
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException) // The second for half a surrogate pair
            {
                error = UntrustedXml.Shorten(NotAList + exception.Message);
                return false;
            }
        }
        else
        {
            var lines = Cells(trimmed);
            var names = lines.Count == 0 ? [] : lines[0].Select(NameOf).ToArray();
            rows = Array.TrueForAll(Needed, names.Contains)
                ? lines.Skip(1).Select(cells => (Dictionary<string, string>?)FieldsOf(names.Zip(cells))).ToArray()
                : [[]];
        }

        error = NotAList + $"no row has the fields {string.Join(", ", Needed)}.";
        return rows.Count == 0 || rows.Any(row => row != null && Array.TrueForAll(Needed, row.ContainsKey));
    }

    /// <summary>The encounters of the rows, and those that hold none.</summary>
    internal static PublicConjunctionList Read(IReadOnlyList<Dictionary<string, string>?> rows)
    {
        var read = new List<PublicConjunction>(rows.Count);
        var unread = new List<UnreadRow>();
        for (int i = 0; i < rows.Count; i++)
        {
            try
            {
                read.Add(ConjunctionOf(rows[i] ?? throw new FormatException("It is not an object of JSON.")));
            }
            catch (FormatException exception)
            {
                unread.Add(new UnreadRow(i + 1, UntrustedXml.Shorten(exception.Message)));
            }
        }

        return new PublicConjunctionList(read.AsReadOnly(), unread.AsReadOnly());
    }

    private static PublicConjunction ConjunctionOf(Dictionary<string, string> row)
    {
        var (first, second) = (ObjectOf(row, "SAT1"), ObjectOf(row, "SAT2"));
        if (first.NoradCatalogId == second.NoradCatalogId)
        {
            throw new FormatException($"Its two objects have the same number, {first.NoradCatalogId}.");
        }

        var tca = DateOf(row, Tca) ?? throw Wrong(row, Tca, "a date and a time");
        var distance = NumberOf(row, Distance) is { } value and >= 0.0 ? value : throw Wrong(row, Distance, "a distance in m");
        return new PublicConjunction(tca, distance, first, second)
        {
            Id = TextOf(row, "CDM_ID"),
            CreationDate = DateOf(row, "CREATED"),
            CollisionProbability = NumberOf(row, "PC") is { } probability and >= 0.0 and <= 1.0 ? probability : null,
            IsEmergencyReportable = string.Equals(TextOf(row, "EMERGENCY_REPORTABLE"), "Y", StringComparison.OrdinalIgnoreCase)
        };
    }

    private static PublicConjunctionObject ObjectOf(Dictionary<string, string> row, string side)
    {
        var key = side + "_ID";
        var text = TextOf(row, key);

        // Nine digits at most, which an int holds, or the five characters of a TLE
        int number = 0;
        bool isNumber = text is { Length: <= 9 } &&
                        (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number) || NoradCatalogNumber.TryParse(text, out number));
        return isNumber && number > 0
            ? new PublicConjunctionObject(number)
            {
                Name = TextOf(row, side + "_NAME"),
                ObjectType = TextOf(row, side + "_OBJECT_TYPE")?.ToUpperInvariant() switch
                {
                    "PAYLOAD" => ObjectType.Payload,
                    "ROCKET BODY" => ObjectType.RocketBody,
                    "DEBRIS" => ObjectType.Debris,
                    "UNKNOWN" => ObjectType.Unknown,
                    "OTHER" => ObjectType.Other,
                    _ => null
                },
                RadarSize = TextOf(row, side + "_RCS")?.ToUpperInvariant() switch
                {
                    "SMALL" => RadarSize.Small,
                    "MEDIUM" => RadarSize.Medium,
                    "LARGE" => RadarSize.Large,
                    _ => null
                },
                ServiceRadiusMeters = NumberOf(row, side + "_EXCL_VOL") is { } radius and > 0.0 ? radius : null
            }
            : throw Wrong(row, key, "a catalogue number");
    }

    private static FormatException Wrong(Dictionary<string, string> row, string name, string wanted) =>
        new(TextOf(row, name) is { } text ? $"Its {name} is not {wanted}: '{text}'." : $"It has no {name}.");

    private static string? TextOf(Dictionary<string, string> row, string name) =>
        row.TryGetValue(name, out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;

    private static double? NumberOf(Dictionary<string, string> row, string name) =>
        double.TryParse(TextOf(row, name), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : null;

    private static Time? DateOf(Dictionary<string, string> row, string name) =>
        TextOf(row, name) is { } text && Date().IsMatch(text) && Time.TryParse(text, TimeScale.UTC, out var date) ? date : null;

    // The service writes SAT_1_ID and SAT1_OBJECT_TYPE
    private static string NameOf(string name)
    {
        var upper = name.Trim().ToUpperInvariant();
        return upper.StartsWith("SAT_", StringComparison.Ordinal) ? "SAT" + upper[4..] : upper;
    }

    private static Dictionary<string, string>? FieldsOf(JsonElement row) => row.ValueKind != JsonValueKind.Object
        ? null
        : FieldsOf(row.EnumerateObject().Select(field => (NameOf(field.Name), field.Value.ValueKind switch
        {
            JsonValueKind.String => field.Value.GetString()!,
            JsonValueKind.Number => field.Value.GetRawText(),
            _ => ""
        })));

    // Of a name given twice, the last value
    private static Dictionary<string, string> FieldsOf(IEnumerable<(string Name, string Value)> fields)
    {
        var row = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in fields)
        {
            row[name] = value;
        }

        return row;
    }

    /// <summary>The cells of CSV (RFC 4180): a quoted cell holds commas, line ends and doubled quotes; a blank line is passed over.</summary>
    private static List<List<string>> Cells(ReadOnlySpan<char> text)
    {
        var lines = new List<List<string>>();
        var line = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i <= text.Length; i++)
        {
            char c = i < text.Length ? text[i] : '\n';
            if (quoted && i < text.Length)
            {
                if (c != '"')
                {
                    cell.Append(c);
                }
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append(c);
                    i++;
                }
                else
                {
                    quoted = false;
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c is ',' or '\n' or '\r')
            {
                line.Add(cell.ToString());
                cell.Clear();
                if (c != ',')
                {
                    if (line.Count > 1 || line[0].Trim().Length > 0)
                    {
                        lines.Add(line);
                    }

                    line = [];
                }
            }
            else
            {
                cell.Append(c);
            }
        }

        return lines;
    }
}
