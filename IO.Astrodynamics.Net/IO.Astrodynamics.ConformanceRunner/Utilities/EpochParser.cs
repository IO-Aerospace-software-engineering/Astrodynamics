using System;
using System.Globalization;
using System.Text.RegularExpressions;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.ConformanceRunner.Utilities;

/// <summary>
/// The tagged epoch of spec.md section 3, used by the conversion categories and by the propagation cases:
/// <c>YYYY-MM-DDThh:mm:ss[.fff] TAG</c>, with 0 to 3 decimals (up to 7 at the end of a propagation window), exactly one
/// space and a tag among UTC, TAI, TT and TDB. Second 60 is never written.
/// </summary>
/// <remarks>
/// The epoch is first matched against the pattern of <c>tagged_epoch</c> in <c>schemas/v1/case.schema.json</c>, so that
/// the parser rejects whatever the schema rejects, then read by <see cref="Time.Parse(string)"/>, the library's grammar,
/// which also rejects a date the pattern lets through (30 February). Before #660 the runner read it with
/// <see cref="DateTime.ParseExact(string, string[], IFormatProvider, DateTimeStyles)"/> and a table of its own, from
/// before <c>Time</c> read the tags UTC and TT (#647).
/// </remarks>
public static class EpochParser
{
    /// <summary>
    /// The pattern of <c>tagged_epoch</c> in the case schema, copied as it is; a test compares it with the schema of the
    /// lot-1 fixture.
    /// </summary>
    public const string Pattern =
        @"^[0-9]{4}-(0[1-9]|1[0-2])-(0[1-9]|[12][0-9]|3[01])T([01][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9](\.[0-9]{1,3})? (UTC|TAI|TT|TDB)$";

    /// <summary>
    /// The pattern of the end of a propagation window, which may carry up to 7 decimals (spec.md sections 3 and 12.1:
    /// 004 and 005 end one declared sidereal period after their start); otherwise <see cref="Pattern"/>.
    /// </summary>
    public const string WindowEndPattern =
        @"^[0-9]{4}-(0[1-9]|1[0-2])-(0[1-9]|[12][0-9]|3[01])T([01][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9](\.[0-9]{1,7})? (UTC|TAI|TT|TDB)$";

    private static readonly Regex Expression = new(Pattern, RegexOptions.CultureInvariant);
    private static readonly Regex WindowEndExpression = new(WindowEndPattern, RegexOptions.CultureInvariant);

    // An instant of the older goldens: an ISO 8601 UTC instant ending in Z, with up to 7 decimals
    private static readonly Regex ZuluExpression = new(
        @"^[0-9]{4}-(0[1-9]|1[0-2])-(0[1-9]|[12][0-9]|3[01])T([01][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9](\.[0-9]{1,7})?Z$",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// The instant of a tagged epoch, in the time scale of its tag.
    /// </summary>
    /// <exception cref="FormatException">The epoch is not a tagged epoch of spec.md section 3.</exception>
    public static Time Parse(string epoch)
    {
        return Read(epoch, Expression);
    }

    /// <summary>
    /// The instant of the end of a propagation window (spec.md section 12.1): a tagged epoch with up to 7 decimals.
    /// </summary>
    /// <exception cref="FormatException">The epoch is not a tagged epoch of spec.md section 3 with up to 7
    /// decimals.</exception>
    public static Time ParseWindowEnd(string epoch)
    {
        return Read(epoch, WindowEndExpression);
    }

    private static Time Read(string epoch, Regex expression)
    {
        Split(epoch, expression);
        return Calendar(epoch);
    }

    /// <summary>
    /// An instant of a golden (spec.md section 3): a tagged epoch, or, in the goldens of the earlier categories before
    /// conformance-tests#25, an ISO 8601 UTC instant ending in <c>Z</c> (<c>2026-03-20T00:18:37.494Z</c>), with up to 7
    /// decimals.
    /// </summary>
    /// <exception cref="FormatException">The instant is neither form.</exception>
    public static Time ParseInstant(string instant)
    {
        if (instant != null && instant.EndsWith('Z'))
        {
            var match = ZuluExpression.Match(instant);
            if (!match.Success || match.Length != instant.Length)
            {
                throw new FormatException(
                    $"The instant '{instant}' is not a UTC instant of an older golden: YYYY-MM-DDThh:mm:ss with 0 to 7 decimals, then Z.");
            }

            return Calendar(instant);
        }

        return Parse(instant);
    }

    // A string of one of the runner's patterns, read by the library's grammar: a date the patterns let through but no
    // calendar holds (30 February) is a FormatException naming the string
    internal static Time Calendar(string text, TimeScale? scale = null)
    {
        try
        {
            return scale.HasValue ? Time.Parse(text, scale.Value) : Time.Parse(text);
        }
        catch (FormatException ex)
        {
            throw new FormatException($"The epoch '{text}' is not a date of the calendar: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// The tag of a tagged epoch: UTC, TAI, TT or TDB.
    /// </summary>
    /// <exception cref="FormatException">The epoch is not a tagged epoch of spec.md section 3.</exception>
    public static string Scale(string epoch)
    {
        return Split(epoch, Expression).Scale;
    }

    private static (string Calendar, string Scale) Split(string epoch, Regex expression)
    {
        // In .NET, $ also matches before a final newline, which the schema's ECMA-262 pattern does not: the match must
        // cover the whole string
        var match = epoch == null ? Match.Empty : expression.Match(epoch);
        if (!match.Success || match.Length != epoch.Length)
        {
            string decimals = expression == Expression ? "0 to 3" : "0 to 7";
            throw new FormatException(
                $"The epoch '{epoch}' is not a tagged epoch of spec.md section 3: YYYY-MM-DDThh:mm:ss with {decimals} decimals, one space and UTC, TAI, TT or TDB.");
        }

        int space = epoch.IndexOf(' ');
        return (epoch[..space], epoch[(space + 1)..]);
    }

}
