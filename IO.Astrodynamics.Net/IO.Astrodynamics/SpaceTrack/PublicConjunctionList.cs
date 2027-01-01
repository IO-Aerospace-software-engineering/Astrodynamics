// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// The public list of encounters of space-track.org (<c>cdm_public</c>), in JSON or in CSV: what an account that operates neither of the
/// two objects is shown of an alert.
/// </summary>
/// <remarks>
/// One row that cannot be read hides none of the others: it is in <see cref="UnreadRows"/>. The names of the fields are read in any
/// letter case, <c>SAT_1_ID</c> as <c>SAT1_ID</c>, a field that the library does not know passed over; the dates are in UTC, as the
/// service writes them.
/// </remarks>
public sealed class PublicConjunctionList
{
    /// <summary>Two rows of the same two objects closer than this are of one encounter: a tenth of a turn in low orbit.</summary>
    private static readonly TimeSpan SameEncounter = TimeSpan.FromMinutes(10);

    internal PublicConjunctionList(IReadOnlyList<PublicConjunction> conjunctions, IReadOnlyList<UnreadRow> unreadRows)
    {
        Conjunctions = conjunctions;
        UnreadRows = unreadRows;
    }

    /// <summary>The encounters, in the order of the file; an encounter that the service announced several times is there each
    /// time.</summary>
    public IReadOnlyList<PublicConjunction> Conjunctions { get; }

    /// <summary>The rows that hold no encounter the library can read, in the order of the file.</summary>
    public IReadOnlyList<UnreadRow> UnreadRows { get; }

    /// <summary>
    /// The most recent row of each encounter, by its date. Two rows are of one encounter when they name the same two objects, in any
    /// order, less than 10 min apart: a tenth of a turn in low orbit.
    /// </summary>
    /// <returns>The encounters, the first to come first, whatever the order of the file.</returns>
    public IReadOnlyList<PublicConjunction> LatestByEncounter()
    {
        var found = new List<PublicConjunction>();
        foreach (var pair in Conjunctions.GroupBy(PairOf))
        {
            var kept = new List<PublicConjunction>();
            foreach (var row in pair.OrderByDescending(row => row.CreationDate.HasValue).ThenByDescending(row => row.CreationDate)
                         .ThenByDescending(row => row.Id, StringComparer.Ordinal).ThenBy(row => row.Tca))
            {
                if (kept.TrueForAll(one => (one.Tca - row.Tca).Duration() >= SameEncounter))
                {
                    kept.Add(row);
                }
            }

            found.AddRange(kept);
        }

        return found.OrderBy(row => row.Tca).ThenBy(PairOf).ToArray();
    }

    private static (int, int) PairOf(PublicConjunction row)
    {
        var (a, b) = (row.Object1.NoradCatalogId, row.Object2.NoradCatalogId);
        return a < b ? (a, b) : (b, a);
    }

    /// <summary>Whether a text is a public list in a form the library reads, with a row at least: told by the names of its fields,
    /// which no complete alert has. Its rows may hold no encounter that can be read.</summary>
    /// <param name="text">The text, or null.</param>
    /// <returns>True for a public list.</returns>
    public static bool IsPublicList(string? text) => text != null && PublicConjunctionReader.TryReadRows(text, out var rows, out _) && rows.Count > 0;

    /// <summary>Reads the list of a file.</summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="FormatException">The file is not a public list in JSON or in CSV.</exception>
    public static PublicConjunctionList Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Parse(File.ReadAllText(path));
    }

    /// <summary>Reads the list of a text.</summary>
    /// <param name="text">The text: an array or an object of JSON, or CSV with the names of the fields on its first line. An empty array
    /// is an empty list.</param>
    /// <returns>The list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="FormatException">The text is not a public list in JSON or in CSV.</exception>
    public static PublicConjunctionList Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return PublicConjunctionReader.TryReadRows(text, out var rows, out var error)
            ? PublicConjunctionReader.Read(rows)
            : throw new FormatException(error);
    }

    /// <summary><see cref="Load"/> without an exception for a file that does not exist or is not a public list.</summary>
    /// <param name="path">The path of the file, or null.</param>
    /// <param name="result">The list, or null.</param>
    /// <returns>Whether the file holds one; an error reading an existing file throws.</returns>
    public static bool TryLoad(string? path, [NotNullWhen(true)] out PublicConjunctionList? result)
    {
        result = null;
        return File.Exists(path) && TryParse(File.ReadAllText(path), out result);
    }

    /// <summary><see cref="Parse"/> without an exception for a text that is not a public list.</summary>
    /// <param name="text">The text, or null.</param>
    /// <param name="result">The list, or null.</param>
    /// <returns>Whether the text holds one.</returns>
    public static bool TryParse(string? text, [NotNullWhen(true)] out PublicConjunctionList? result)
    {
        result = text != null && PublicConjunctionReader.TryReadRows(text, out var rows, out _) ? PublicConjunctionReader.Read(rows) : null;
        return result != null;
    }

    /// <inheritdoc />
    public override string ToString() => $"Public list[{Conjunctions.Count} encounters, {UnreadRows.Count} rows not read]";
}
