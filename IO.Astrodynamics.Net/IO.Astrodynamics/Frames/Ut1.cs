// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Frames;

/// <summary>
/// UT1 of an instant, as the days of a two-part Julian date from J2000, for the Earth rotation angle and the sidereal
/// time of <see cref="TirsFrame"/> and <see cref="TemeFrame"/>.
/// </summary>
internal static class Ut1
{
    /// <summary>
    /// The days of UT1 from J2000 at <paramref name="date"/>: the UTC of the instant plus UT1 − UTC from the provider at
    /// that UTC, as IAU SOFA <c>iauUtcut1</c> (release 2023-10-11): UT1 = TAI + (UT1 − UTC) − (TAI − UTC of the UTC day).
    /// Inside a leap second, whose UTC 23:59:60.f no label holds, the UTC of the instant is the label of the second
    /// before plus one second, and UT1 − UTC is read at that label, the day of the leap second (#830; before, UT1 was
    /// the label of the second before, one second of Earth rotation early). With UT1 − UTC from the leap seconds of
    /// IERS (a step of +1 s at each), UT1 is continuous through the leap second; with none (<see cref="NullEop"/>,
    /// UT1 = UTC) it runs into 00:00:00.f and steps back one second at its end, as SOFA's.
    /// </summary>
    /// <param name="date">The instant, in any time scale.</param>
    /// <param name="eop">The provider of UT1 − UTC.</param>
    internal static double DaysFromJ2000(in Time date, IEarthOrientationParameters eop) =>
        DaysFromJ2000(date, eop.GetDeltaUT1(date.ConvertTo(TimeScale.UTC)));

    /// <summary>
    /// <see cref="DaysFromJ2000(in Time, IEarthOrientationParameters)"/> with UT1 − UTC already read at the UTC of
    /// <paramref name="date"/>, as the frames that read every parameter of an epoch at once give it (#993).
    /// </summary>
    internal static double DaysFromJ2000(in Time date, double deltaUt1)
    {
        var utc = date.ConvertTo(TimeScale.UTC);
        // Inside a leap second the UTC label is the second before (LS1)
        var continuous = TimeScaleConversions.IsInLeapSecond(date) ? utc.AddTicks(TimeSpan.TicksPerSecond) : utc;
        return continuous.DaysFromJ2000() + deltaUt1 / 86400.0;
    }
}
