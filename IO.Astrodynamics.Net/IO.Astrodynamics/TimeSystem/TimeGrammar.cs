using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace IO.Astrodynamics.TimeSystem;

/// <summary>
/// The one grammar of the time strings of the library (D3.4 of #668): <see cref="Time.Parse(string)"/>,
/// <see cref="Time.TryParse(string, out Time)"/> and their overloads, the CLI's epochs, and, through its strict branch
/// <see cref="TryParseCcsds"/>, the CCSDS dates of the CDM, OPM and OMM readers (the core of <c>CcsdsEpochParser</c>,
/// moved here, bit for bit).
/// </summary>
/// <remarks>
/// The digits are ASCII: .NET's \d matches every Unicode decimal digit, which int.Parse does not read. \z, not $, which
/// also matches before a final line feed (#619).
/// </remarks>
internal static class TimeGrammar
{
    private const string Tags = "UTC|TT|TDT|TDB|TAI|GPS";

    // The CCSDS epochType date (CCSDS 508.0-B-1 §6.3.2.6, 502.0-B-3): yyyy-mm-ddThh:mm:ss[.d→d][Z|±hh:mm] or
    // yyyy-dddThh:mm:ss[.d→d][Z|±hh:mm], all fields with their leading zeros
    private static readonly Regex CcsdsPattern = new(
        @"^(?<year>[0-9]{4})-(?:(?<month>[0-9]{2})-(?<day>[0-9]{2})|(?<doy>[0-9]{3}))T(?<hour>[0-9]{2}):(?<minute>[0-9]{2}):(?<second>[0-9]{2})(?:\.(?<fraction>[0-9]+))?(?<zone>Z|[+-][0-9]{2}:[0-9]{2})?\z",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // The calendar of Time.Parse: the CCSDS date with a T or a space, hh:mm or hh:mm:ss[.f…] optional, then a Z, an offset
    // or a tag, in any case, the space before the tag optional; blanks around the whole
    private static readonly Regex CalendarPattern = new(
        $@"^\s*(?<year>[0-9]{{4}})-(?:(?<month>[0-9]{{2}})-(?<day>[0-9]{{2}})|(?<doy>[0-9]{{3}}))(?:[Tt ](?<hour>[0-9]{{2}}):(?<minute>[0-9]{{2}})(?::(?<second>[0-9]{{2}})(?:\.(?<fraction>[0-9]+))?)?)?(?:(?<zone>[Zz]|[+-][0-9]{{2}}:[0-9]{{2}})|\s*(?<tag>{Tags}))?\s*\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // A Julian date: JD n or n JD, then a tag, in any case, blanks optional between them
    private static readonly Regex JulianDatePattern = new(
        $@"^\s*(?:JD\s*(?<jd>[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+))|(?<jd>[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+))\s*JD)(?:\s*(?<tag>{Tags}))?\s*\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // The base of the rounding of a fraction longer than 7 digits
    private static readonly DateTime FractionBase = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    // A bound beyond the Julian dates of every Time, below which the ticks from J2000 fit a decimal
    private const decimal MaximumJulianDate = 100_000_000m;

    private const DateTimeStyles FractionStyles = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;

    private const string Grammar =
        "a time is yyyy-MM-dd or yyyy-DDD, optionally followed by T (or a space) and hh:mm[:ss[.f]], then Z, ±hh:mm or a scale tag (UTC, TT, TDT, TDB, TAI, GPS), or a Julian date 'JD n TAG' or 'n JD TAG'";

    /// <summary>
    /// Parses a CCSDS date, the strict branch of the grammar: the UTC reading (<see cref="DateTimeKind.Utc"/>), the offset
    /// applied, or the clock reading of another time system; false for a text outside the two CCSDS forms or a field out
    /// of range (#619), a year 0000 or a day of year outside the year included.
    /// </summary>
    /// <param name="value">The text.</param>
    /// <param name="utc">Whether the date is a UTC reading (a CDM date, a <c>CREATION_DATE</c>, a date under
    /// <c>TIME_SYSTEM = UTC</c>), where a second 60 names a leap second (LS2 of #616); in any other time system a second
    /// 60 is refused.</param>
    /// <param name="reading">The reading: for an instant inside a leap second, the second before (23:59:59.f, the UTC
    /// label <see cref="TimeScaleConversions.FromTai"/> gives it, LS1).</param>
    /// <param name="leapSecond">The TAI instant when the date is inside a leap second, otherwise null.</param>
    /// <param name="secondSixty">Whether a refused text holds a second 60, for the message of the caller.</param>
    internal static bool TryParseCcsds(string value, bool utc, out DateTime reading, out Time? leapSecond, out bool secondSixty)
    {
        reading = default;
        leapSecond = null;
        secondSixty = false;
        if (value == null)
        {
            return false;
        }

        var match = CcsdsPattern.Match(value);
        if (!match.Success)
        {
            return false;
        }

        if (!TryCalendarTicks(match, utc, out long ticks, out long? leapTaiTicks, out secondSixty))
        {
            return false;
        }

        if (leapTaiTicks is { } tai)
        {
            leapSecond = new Time(new DateTime(tai), TimeScale.TAI);
        }

        reading = new DateTime(ticks, DateTimeKind.Utc);
        return true;
    }

    /// <summary>
    /// Parses a time string of the grammar of <see cref="Time.Parse(string)"/>; <paramref name="untaggedScale"/> the scale
    /// of a string without a tag, Z or offset, null to refuse it.
    /// </summary>
    internal static bool TryParse(ReadOnlySpan<char> text, TimeScale? untaggedScale, out Time result, out string error)
    {
        result = default;
        string value = text.ToString();
        var match = CalendarPattern.Match(value);
        if (match.Success)
        {
            return TryCalendar(match, untaggedScale, out result, out error);
        }

        match = JulianDatePattern.Match(value);
        if (match.Success)
        {
            return TryJulianDate(match, untaggedScale, out result, out error);
        }

        error = $"'{value}' is not a time: {Grammar}.";
        return false;
    }

    private static bool TryCalendar(Match match, TimeScale? untaggedScale, out Time result, out string error)
    {
        result = default;
        string value = match.Value;
        TimeScale? named = match.Groups["zone"].Success
            // Z or an offset: the UTC instant, never the machine's local time
            ? TimeScale.UTC
            : match.Groups["tag"].Success
                ? ScaleOfTag(match.Groups["tag"].Value)
                : null;

        // A second 60 names a leap second in UTC only (LS2 of #616); the scale is checked after the fields, as before, so a
        // string that names none is read as UTC here and refused by TryScale
        var prospective = named ?? untaggedScale;
        if (!TryCalendarTicks(match, prospective is null or TimeScale.UTC, out long ticks, out long? leapTaiTicks, out bool secondSixty))
        {
            error = !secondSixty
                ? $"'{value}' holds a field out of its range."
                : prospective is null or TimeScale.UTC
                    ? $"'{value}' holds a second 60 that is no leap second of the library's table: a UTC leap second is 23:59:60 UTC of the eve of one (the last 2016-12-31T23:59:60Z)."
                    : $"'{value}' holds a second 60 in {prospective.Value}, a uniform scale, which has no leap second (a UTC leap second is 23:59:60 UTC).";
            return false;
        }

        if (!TryScale(value, named, untaggedScale, "end it with Z, an offset or a tag (UTC, TT, TDB, TAI, GPS)", out var scale,
                out error))
        {
            return false;
        }

        // An instant inside a leap second, which no UTC label holds, is a TAI time (LS1 of #616)
        result = leapTaiTicks is { } tai ? new Time(new DateTime(tai), TimeScale.TAI) : new Time(new DateTime(ticks), scale);
        return true;
    }

    // The scale of a string: the one it names, which must agree with the scale given for an untagged string (D3.4 of #668:
    // a contradicting tag throws), or the scale given; false when the string names none and none is given
    private static bool TryScale(string value, TimeScale? named, TimeScale? untaggedScale, string howToName, out TimeScale scale,
        out string error)
    {
        scale = default;
        if (named.HasValue && untaggedScale.HasValue && named.Value != untaggedScale.Value)
        {
            error = $"'{value}' names the scale {named.Value}, which contradicts the scale {untaggedScale.Value} given for an untagged string: drop the tag, or call Parse(s) to read the scale the string names.";
            return false;
        }

        if (!(named ?? untaggedScale).HasValue)
        {
            error = $"'{value}' names no time scale: {howToName}, or give the scale to Parse(s, scale).";
            return false;
        }

        scale = (named ?? untaggedScale).Value;
        error = null;
        return true;
    }

    private static bool TryJulianDate(Match match, TimeScale? untaggedScale, out Time result, out string error)
    {
        result = default;
        string value = match.Value;
        TimeScale? named = match.Groups["tag"].Success ? ScaleOfTag(match.Groups["tag"].Value) : null;
        if (!TryScale(value, named, untaggedScale, "follow the Julian date with a tag (UTC, TT, TDB, TAI, GPS)", out var scale,
                out error))
        {
            return false;
        }

        // The digits read exactly (decimal holds 28 significant digits), the days from J2000 to the nearest tick, ties to
        // even. A Julian date beyond ±1e8 days is outside every Time (JD 1721425.5 to 5373484.5) and is refused before the
        // product with the ticks of a day, which overflows a decimal from about 9.2e16 days (an OverflowException before)
        if (!decimal.TryParse(match.Groups["jd"].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out decimal julianDate) || julianDate is < -MaximumJulianDate or > MaximumJulianDate)
        {
            error = $"'{value}' is outside the range of a Time.";
            return false;
        }

        decimal ticks = decimal.Round((julianDate - (decimal)Time.JulianDateJ2000) * TimeSpan.TicksPerDay,
            MidpointRounding.ToEven);
        decimal j2000 = Time.J2000Calendar.Ticks;
        if (ticks < -j2000 || ticks > DateTime.MaxValue.Ticks - j2000)
        {
            error = $"'{value}' is outside the range of a Time.";
            return false;
        }

        result = new Time(new DateTime((long)(j2000 + ticks)), scale);
        error = null;
        return true;
    }

    private static TimeScale ScaleOfTag(string tag) => tag.ToUpperInvariant() switch
    {
        "TDB" => TimeScale.TDB,
        "TT" or "TDT" => TimeScale.TT,
        "TAI" => TimeScale.TAI,
        "GPS" => TimeScale.GPS,
        _ => TimeScale.UTC
    };

    // The ticks of the calendar of a match, the offset of its zone applied; false for a field out of range. For a UTC
    // reading (utc), a second 60 on the eve of a leap second of the table, and a 23:59:59 there whose fraction carries
    // into the next second, are the instant of that leap second (LS2 of #616): its TAI ticks, the ticks the UTC label of
    // that instant, the second before (FromTai); a second 60 anywhere else, or not in UTC, is out of range (secondSixty)
    private static bool TryCalendarTicks(Match match, bool utc, out long ticks, out long? leapTaiTicks, out bool secondSixty)
    {
        ticks = 0;
        leapTaiTicks = null;
        secondSixty = false;
        int year = Int(match, "year");
        if (year < 1)
        {
            // Year 0000 matches the pattern but no DateTime holds it
            return false;
        }

        int month, day;
        if (match.Groups["doy"].Success)
        {
            int dayOfYear = Int(match, "doy");
            if (dayOfYear < 1 || dayOfYear > (DateTime.IsLeapYear(year) ? 366 : 365))
            {
                return false;
            }

            var date = new DateTime(year, 1, 1).AddDays(dayOfYear - 1);
            month = date.Month;
            day = date.Day;
        }
        else
        {
            month = Int(match, "month");
            day = Int(match, "day");
        }

        int hour = match.Groups["hour"].Success ? Int(match, "hour") : 0;
        int minute = match.Groups["minute"].Success ? Int(match, "minute") : 0;
        int second = match.Groups["second"].Success ? Int(match, "second") : 0;

        // A second 60 is read as the second after a 59, whose start must be 23:59:59 UTC of an eve
        bool sixty = second == 60;
        secondSixty = sixty;
        if (month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || hour > 23 || minute > 59 ||
            second > 60)
        {
            return false;
        }

        ticks = new DateTime(year, month, day, hour, minute, sixty ? 59 : second).Ticks;
        long fraction = match.Groups["fraction"].Success ? FractionTicks(match.Groups["fraction"].Value) : 0L;

        var zone = match.Groups["zone"];
        if (zone.Success && zone.Length > 1)
        {
            int offsetHours = int.Parse(zone.Value.AsSpan(1, 2), NumberStyles.None, CultureInfo.InvariantCulture);
            int offsetMinutes = int.Parse(zone.Value.AsSpan(4, 2), NumberStyles.None, CultureInfo.InvariantCulture);
            long offset = new TimeSpan(offsetHours, offsetMinutes, 0).Ticks;
            if (offsetMinutes > 59 || offset > TimeSpan.FromHours(14).Ticks)
            {
                return false;
            }

            // Local time minus its offset from UTC
            ticks -= zone.Value[0] == '+' ? offset : -offset;
        }

        // ticks is now the UTC start of the second named (of the 59 before it for a second 60)
        if (sixty || (utc && fraction == TimeSpan.TicksPerSecond))
        {
            if (utc && TimeScaleConversions.TryLeapSecondAfter(ticks, out long leapStart))
            {
                // The leap second: 23:59:60 + f, or 23:59:59 + a fraction that carries (CSPICE's str2et: 23:59:59.99999999
                // is 23:59:60.0); a second 60 whose fraction carries is 00:00:00 UTC of the next day, outside it
                long tai = leapStart + (sixty ? fraction : 0L);
                if (tai < leapStart + TimeSpan.TicksPerSecond)
                {
                    leapTaiTicks = tai;
                    ticks = TimeScaleConversions.FromTai(new DateTime(tai), TimeScale.UTC).Ticks;
                    return true;
                }

                // 23:59:59 + 1 s in the UTC calendar, which has no second 60: 00:00:00 of the next day
                ticks += TimeSpan.TicksPerSecond;
                return true;
            }

            if (sixty)
            {
                return false;
            }
        }

        secondSixty = false;
        ticks += fraction;
        return ticks >= DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks;
    }

    // Up to 7 digits, the exact ticks; more, the ticks DateTime parsing rounds them to (CCSDS's former fallback and
    // Time(string)'s), a carry into the next second included
    private static long FractionTicks(string digits)
    {
        if (digits.Length <= 7)
        {
            return long.Parse(digits.PadRight(7, '0'), NumberStyles.None, CultureInfo.InvariantCulture);
        }

        return DateTime.Parse("2000-01-01T00:00:00." + digits, CultureInfo.InvariantCulture, FractionStyles).Ticks -
               FractionBase.Ticks;
    }

    private static int Int(Match match, string group)
    {
        return int.Parse(match.Groups[group].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
    }
}
