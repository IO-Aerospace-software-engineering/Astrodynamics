// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// A date of a CCSDS message: the <see cref="DateTime"/> reading the model exposes and, for a UTC date inside a leap
/// second, the instant no <see cref="DateTime"/> holds (#616, the leap-second label rule).
/// </summary>
/// <remarks>
/// <para>
/// LS1: no UTC label holds an instant inside a leap second, so a date read as <c>23:59:60.f</c> on the eve of a leap second
/// of the table keeps its instant as a <see cref="Time"/> in TAI (<see cref="LeapSecond"/>), and its <see cref="Reading"/>
/// is the second before, 23:59:59.f, the UTC label <see cref="Time.ToUtc"/> gives that instant. The <see cref="Time"/>
/// accessors and the conversions of the models read the instant; the writers write it <c>23:59:60.fffffff</c> (LS3).
/// </para>
/// <para>
/// A date set through a <see cref="DateTime"/> (a constructor, an <c>init</c> accessor, a <c>with</c>) holds no instant:
/// the reading alone, as before #616.
/// </para>
/// </remarks>
/// <param name="Reading">The reading the model exposes.</param>
/// <param name="LeapSecond">The TAI instant of a UTC date inside a leap second, otherwise null.</param>
internal readonly record struct CcsdsDate(DateTime Reading, Time? LeapSecond)
{
    /// <summary>A date of a reading alone.</summary>
    internal static CcsdsDate FromReading(DateTime reading) => new(reading, null);

    /// <summary>A date of a reading alone, null for none.</summary>
    internal static CcsdsDate? FromReading(DateTime? reading) => reading is { } r ? FromReading(r) : null;

    /// <summary>
    /// The UTC date of <paramref name="instant"/>, the source of a writer (LS3): the reading of its UTC label (of kind
    /// <see cref="DateTimeKind.Utc"/>, as <c>instant.ToUtc().DateTime</c> before #616) and, inside a leap second, the
    /// instant in TAI.
    /// </summary>
    internal static CcsdsDate FromInstant(Time instant)
    {
        var reading = instant.ToUtc().DateTime;
        return TimeScaleConversions.IsInLeapSecond(instant) ? new CcsdsDate(reading, instant.ToTai()) : new CcsdsDate(reading, null);
    }

    /// <summary>The date as a UTC <see cref="Time"/>: the instant of a leap second (in TAI), otherwise the reading in UTC.</summary>
    internal Time ToUtcTime() => LeapSecond ?? CcsdsDates.ToUtcTime(Reading);

    /// <summary>
    /// The date as a <see cref="Time"/> in <paramref name="scale"/>, the scale of the message's <c>TIME_SYSTEM</c>: the
    /// instant of a leap second (in TAI; held only under UTC), otherwise the reading in that scale.
    /// </summary>
    internal Time ToTime(TimeScale scale) => LeapSecond ?? CcsdsTimeSystemMapping.ToTime(Reading, scale);

    /// <summary>
    /// The text a writer writes: <c>yyyy-MM-ddT23:59:60.fffffff</c> for an instant of a leap second (LS3), otherwise the
    /// text of <paramref name="reading"/>, the reading the writer means (<see cref="CcsdsDates.ToUtc"/>,
    /// <see cref="CcsdsDates.InTimeSystem"/>).
    /// </summary>
    internal string Format(Func<DateTime, DateTime> reading) =>
        LeapSecond is { } instant
            ? TimeScaleConversions.LeapSecondText(instant, ".fffffff")
            : CcsdsDates.Format(reading(Reading));
}
