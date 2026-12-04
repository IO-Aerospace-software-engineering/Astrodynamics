using System;
using System.Linq;

namespace IO.Astrodynamics.TimeSystem;

/// <summary>
/// The conversions between the <see cref="TimeScale"/>s, through TAI, tick for tick those of the <c>TimeFrame</c> classes
/// of 10.x they replace (D3 of #668): TAI − UTC from the leap second table, TT = TAI + 32.184 s, GPS = TAI − 19 s and
/// TDB − TT by the one-term series of <see cref="TdbMinusTt"/>, rounded to the nearest tick (#625).
/// </summary>
internal static class TimeScaleConversions
{
    /// <summary>
    /// TAI − UTC before 1972, 9 s.
    /// </summary>
    private const double PreviousOffset = 9.0;

    /// <summary>
    /// The first UTC instant of each offset TAI − UTC from 1972, 10 s on 1972-01-01 to 37 s from 2017-01-01.
    /// </summary>
    internal static readonly DateTime[] LeapSeconds =
    [
        new DateTime(1972, 1, 1),
        new DateTime(1972, 7, 1),
        new DateTime(1973, 1, 1),
        new DateTime(1974, 1, 1),
        new DateTime(1975, 1, 1),
        new DateTime(1976, 1, 1),
        new DateTime(1977, 1, 1),
        new DateTime(1978, 1, 1),
        new DateTime(1979, 1, 1),
        new DateTime(1980, 1, 1),
        new DateTime(1981, 7, 1),
        new DateTime(1982, 7, 1),
        new DateTime(1983, 7, 1),
        new DateTime(1985, 7, 1),
        new DateTime(1988, 1, 1),
        new DateTime(1990, 1, 1),
        new DateTime(1991, 1, 1),
        new DateTime(1992, 7, 1),
        new DateTime(1993, 7, 1),
        new DateTime(1994, 7, 1),
        new DateTime(1996, 1, 1),
        new DateTime(1997, 7, 1),
        new DateTime(1999, 1, 1),
        new DateTime(2006, 1, 1),
        new DateTime(2009, 1, 1),
        new DateTime(2012, 7, 1),
        new DateTime(2015, 7, 1),
        new DateTime(2017, 1, 1)
    ];

    /// <summary>
    /// The TAI ticks at which each leap second of <see cref="LeapSeconds"/> starts: the one inserted before entry i, UTC
    /// 23:59:60 of its eve, from the TAI instant of the entry's date plus the offset before it (9 + i s) for one second.
    /// </summary>
    private static readonly long[] LeapSecondStartTaiTicks =
        LeapSeconds.Select((date, i) => date.Ticks + (long)(PreviousOffset + i) * TimeSpan.TicksPerSecond).ToArray();

    /// <summary>
    /// TT − TAI, 32.184 s, in ticks.
    /// </summary>
    internal static readonly long TtMinusTaiTicks = TimeSpan.FromSeconds(32.184).Ticks;

    /// <summary>
    /// TAI − GPS, 19 s, in ticks.
    /// </summary>
    internal static readonly long TaiMinusGpsTicks = TimeSpan.FromSeconds(19.0).Ticks;

    // The terms of the series of TDB − TT
    private const double T1 = 357.528;
    private const double T2 = 35999.05;
    private const double T3 = 0.0167;

    /// <summary>
    /// TAI − UTC at the given UTC instant.
    /// </summary>
    /// <remarks>
    /// Each entry of the leap second table is the first UTC instant of the new offset (00:00:00 UTC), so it counts from
    /// that instant onward: 2017-01-01T00:00:00 UTC already has TAI − UTC = 37 s.
    /// </remarks>
    internal static TimeSpan LeapSecondsAtUtc(DateTime utc)
    {
        return TimeSpan.FromSeconds(PreviousOffset + LeapSeconds.Count(x => x <= utc));
    }

    /// <summary>
    /// TAI − UTC at the given TAI instant.
    /// </summary>
    /// <remarks>
    /// The leap second inserted before a table entry D starts at the TAI instant D + (previous offset): from there on the
    /// new offset applies. During the inserted second, UTC 23:59:60, which <see cref="DateTime"/> cannot represent, reads
    /// as 23:59:59 a second time; D 00:00:00 UTC is reached one second later, as it should be.
    /// </remarks>
    internal static TimeSpan LeapSecondsAtTai(DateTime tai)
    {
        int count = 0;
        for (int i = 0; i < LeapSeconds.Length; i++)
        {
            if (tai >= LeapSeconds[i].AddSeconds(PreviousOffset + i))
            {
                count++;
            }
        }

        return TimeSpan.FromSeconds(PreviousOffset + count);
    }

    /// <summary>
    /// Whether a UTC window holds a leap second (#830): its start is UTC and its UTC calendar length differs from its elapsed
    /// time, a leap second inside it, at its end (an end at 00:00:00 that follows one) or holding an end given in another
    /// scale. Every other window, a window of another scale included, is false, so a search that takes a uniform calendar
    /// only for such a window searches every other one as before, bit for bit.
    /// </summary>
    internal static bool HoldsLeapSecond(in Time start, in Time end)
    {
        return start.Scale == TimeScale.UTC &&
               end.ConvertTo(TimeScale.UTC).DateTime - start.DateTime != end - start;
    }

    /// <summary>
    /// Whether <paramref name="time"/> is an instant inside a UTC leap second of the table, UTC 23:59:60 of the eve of an
    /// entry, the second no UTC label holds (LS1 of #616): its TAI ticks (<see cref="TaiTicks"/>) inside [start, start + 1 s)
    /// of a leap second. A UTC time never is (its label reads the second before, <see cref="FromTai"/>).
    /// </summary>
    /// <remarks>
    /// The one predicate of the leap-second label rule: the CCSDS readers and writers, <see cref="Time.Parse(string)"/>,
    /// the TLE epoch and the CLI (#616). It reads the TAI ticks in integer arithmetic and builds no calendar
    /// of another scale, so it never throws, near the limits of a calendar (#817) and for <c>default(Time)</c> included.
    /// </remarks>
    internal static bool IsInLeapSecond(in Time time)
    {
        if (time.Scale == TimeScale.UTC)
        {
            return false;
        }

        long tai = TaiTicks(time);
        foreach (long start in LeapSecondStartTaiTicks)
        {
            if (tai >= start && tai < start + TimeSpan.TicksPerSecond)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The TAI ticks of the UTC reading <paramref name="secondStartUtcTicks"/> + 1 s, when the second that starts there is
    /// 23:59:59 of the eve of a leap second of the table (the next second being 23:59:60): the start of that leap second.
    /// </summary>
    /// <param name="secondStartUtcTicks">The UTC calendar ticks of the start of a second.</param>
    /// <param name="leapSecondStartTaiTicks">The TAI ticks at which the leap second after it starts.</param>
    /// <returns>True when the second is the last before a leap second.</returns>
    internal static bool TryLeapSecondAfter(long secondStartUtcTicks, out long leapSecondStartTaiTicks)
    {
        for (int i = 0; i < LeapSeconds.Length; i++)
        {
            if (secondStartUtcTicks + TimeSpan.TicksPerSecond == LeapSeconds[i].Ticks)
            {
                leapSecondStartTaiTicks = LeapSecondStartTaiTicks[i];
                return true;
            }
        }

        leapSecondStartTaiTicks = 0;
        return false;
    }

    /// <summary>
    /// The UTC text of an instant inside a leap second (<see cref="IsInLeapSecond"/>): its eve and <c>23:59:60</c>, then
    /// <paramref name="fraction"/>, a custom <see cref="DateTime"/> format of the fraction (<c>.fffffff</c>), in the
    /// invariant culture (LS3 of #616).
    /// </summary>
    internal static string LeapSecondText(in Time time, string fraction)
    {
        // The UTC label of the instant is the second before, 23:59:59 and the same fraction
        var reading = FromTai(new DateTime(TaiTicks(time)), TimeScale.UTC);
        return reading.ToString("yyyy-MM-dd'T'23:59:'60'" + fraction, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// TDB − TT in seconds by the series 0.001658 sin(g + 0.0167 sin g), in double: the conversions of <see cref="Time"/>
    /// round it to the nearest 100 ns tick (<see cref="Time.SecondsToTicks"/>, #625; they truncated it toward zero
    /// before), the time argument of the propagation (#501) does not.
    /// </summary>
    /// <param name="centuries">Julian centuries from J2000 at which g is evaluated: those of the TDB time converted to TAI,
    /// those of the TT time converted to TDB.</param>
    internal static double TdbMinusTt(double centuries)
    {
        var g = Constants.TwoPi * (T1 + T2 * centuries) / 360.0;
        return 0.001658 * System.Math.Sin(g + T3 * System.Math.Sin(g));
    }

    /// <summary>
    /// The ticks of <paramref name="time"/> converted to TAI, in integer arithmetic: the key of the order, the equality and
    /// the hash code of times (#512).
    /// </summary>
    /// <remarks>
    /// The TAI ticks of a TDB time are its ticks less TT − TAI and less TDB − TT at its own centuries, rounded to the tick.
    /// Not one to one: where the rounded TDB − TT gains a tick, two consecutive TDB ticks give one TAI tick (about every
    /// 300 s near its steepest), and where it loses one a TAI tick has no TDB tick; since TDB − TT changes by less than
    /// 3.4e-10 s per second, two TDB ticks two or more apart never give one TAI tick nor change their order (#512).
    /// </remarks>
    internal static long TaiTicks(in Time time)
    {
        long ticks = time.DateTime.Ticks;
        return time.Scale switch
        {
            TimeScale.TAI => ticks,
            TimeScale.UTC => ticks + LeapSecondsAtUtc(time.DateTime).Ticks,
            TimeScale.TT => ticks - TtMinusTaiTicks,
            TimeScale.GPS => ticks + TaiMinusGpsTicks,
            TimeScale.TDB => ticks - TtMinusTaiTicks - Time.SecondsToTicks(TdbMinusTt(time.Centuries())),
            _ => throw new ArgumentOutOfRangeException(nameof(time), time.Scale, "Unknown time scale.")
        };
    }

    /// <summary>
    /// The calendar, in <paramref name="scale"/>, of the TAI calendar <paramref name="tai"/>.
    /// </summary>
    internal static DateTime FromTai(DateTime tai, TimeScale scale)
    {
        switch (scale)
        {
            case TimeScale.TAI:
                return tai;
            case TimeScale.UTC:
                return DateTime.SpecifyKind(tai - LeapSecondsAtTai(tai), DateTimeKind.Utc);
            case TimeScale.TT:
                return tai.AddTicks(TtMinusTaiTicks);
            case TimeScale.GPS:
                return tai.AddTicks(-TaiMinusGpsTicks);
            case TimeScale.TDB:
                var tt = new Time(tai.AddTicks(TtMinusTaiTicks), TimeScale.TT);
                return tt.DateTime.AddTicks(Time.SecondsToTicks(TdbMinusTt(tt.Centuries())));
            default:
                throw new ArgumentOutOfRangeException(nameof(scale), scale, "Unknown time scale.");
        }
    }

    /// <summary>
    /// The tag a time string writes after the calendar of <paramref name="scale"/>: " TDB", " TT", " TAI", " GPS", or none
    /// for UTC, whose calendar ends in Z.
    /// </summary>
    internal static string Suffix(TimeScale scale) => scale switch
    {
        TimeScale.TDB => " TDB",
        TimeScale.TT => " TT",
        TimeScale.TAI => " TAI",
        TimeScale.GPS => " GPS",
        _ => string.Empty
    };
}
