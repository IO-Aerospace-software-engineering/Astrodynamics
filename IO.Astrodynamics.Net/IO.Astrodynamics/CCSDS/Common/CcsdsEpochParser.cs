// Copyright 2023. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The parser of a CCSDS date, the date branch of the NDM/XML <c>epochType</c>
/// (<c>ndmxml-4.0.0-common-4.0.xsd</c>), shared by the CDM, OPM and OMM readers (#490).
/// </summary>
/// <remarks>
/// <para>
/// A year, then <c>-MM-DD</c> (calendar) or <c>-DDD</c> (day of year, 1 to 365, 366 in a leap year), then
/// <c>Thh:mm:ss</c>, an optional fraction of any length and an optional <c>Z</c> or <c>±hh:mm</c>. The result is UTC
/// (<see cref="DateTimeKind.Utc"/>), the offset applied. Up to 7 fraction digits are exact, in 100 ns ticks; a longer
/// fraction is rounded to the tick as <c>DateTime.TryParse</c>
/// rounds it, so a calendar date gives the <see cref="DateTime"/> the readers gave before.
/// </para>
/// <para>
/// A text outside this form is rejected (false), so the readers throw their own parse exception (#619, decided by
/// S. Guillet, 2026-11-17): the two forms of CCSDS 508.0-B-1 §6.3.2.6 and 502.0-B-3 (<c>yyyy-mm-ddThh:mm:ss[.d→d][Z]</c>,
/// <c>yyyy-dddThh:mm:ss[.d→d][Z]</c>, "All fields require leading zeros"), with the <c>±hh:mm</c> offset of
/// <c>epochType</c>. Before, <c>DateTime.TryParse</c> read
/// any text it could: a time alone on the day of the read, a bare number (<c>1.5</c>, <c>1,5</c>) as 5 January of the
/// current year, a date alone, a space for the <c>T</c>, RFC 1123. A day of year out of range is rejected, as CSPICE's
/// <c>str2et</c> rejects it, and so is a field out of range (month, day, hour 24, minute 60, an offset above 14:00).
/// The digits are ASCII; a year 0000, or a text with other decimal digits, is rejected.
/// </para>
/// <para>
/// A second 60 is a UTC leap second (LS2 of #616, decided by S. Guillet, 2026-12-04): read in a UTC date (a CDM date, a
/// <c>CREATION_DATE</c>, a date under <c>TIME_SYSTEM = UTC</c>) when it is 23:59:60 UTC of the eve of a leap second of the
/// library's table, after the offset, as the instant of that leap second (<see cref="CcsdsDate.LeapSecond"/>, in TAI),
/// its reading the second before; refused anywhere else (a day without a leap second, another minute, another time
/// system), as before. A 23:59:59 whose long fraction carries into the next second on such an eve is 23:59:60.0, as
/// CSPICE's <c>str2et</c> reads it (it was 00:00:00 of the next day, 1 s late).
/// </para>
/// </remarks>
internal static class CcsdsEpochParser
{
    /// <summary>
    /// Parses a CCSDS date: the strict branch of the one grammar of the library's time strings
    /// (<see cref="IO.Astrodynamics.TimeSystem.Time.Parse(string)"/>, D3.4 of #668).
    /// </summary>
    /// <param name="value">The text of the date.</param>
    /// <param name="utc">Whether the date is a UTC reading, where a second 60 names a leap second.</param>
    /// <param name="date">The date, when the text is one.</param>
    /// <param name="secondSixty">Whether a refused text holds a second 60, for the reader's message.</param>
    /// <returns>True when the text is a date.</returns>
    internal static bool TryParse(string value, bool utc, out CcsdsDate date, out bool secondSixty)
    {
        bool parsed = TimeSystem.TimeGrammar.TryParseCcsds(value, utc, out var reading, out var leapSecond, out secondSixty);
        date = parsed ? new CcsdsDate(reading, leapSecond) : default;
        return parsed;
    }

    /// <summary>Parses a UTC CCSDS date (<see cref="TryParse(string, bool, out CcsdsDate, out bool)"/>).</summary>
    internal static bool TryParse(string value, out CcsdsDate date) => TryParse(value, true, out date, out _);

    /// <summary>
    /// The message of a reader for a date it refuses: the field and its text, and, for a second 60, why it is no leap second
    /// of the date.
    /// </summary>
    internal static string RefusalMessage(string value, string fieldName, bool secondSixty, bool utc) =>
        $"Failed to parse datetime value '{value}' for field '{fieldName}'." + (!secondSixty
            ? string.Empty
            : utc
                ? " A second 60 is read only as a UTC leap second of the library's table, 23:59:60 UTC of its eve (the last 2016-12-31T23:59:60)."
                : " A second 60 is a UTC leap second: it is read only under TIME_SYSTEM = UTC.");
}
