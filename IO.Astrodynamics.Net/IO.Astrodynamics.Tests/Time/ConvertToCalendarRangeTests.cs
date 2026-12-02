// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Time;

/// <summary>
/// A time whose instant has no calendar in the target scale within <see cref="DateTime"/>'s range, 0001-01-01 to
/// 9999-12-31 (within about 70 s of those limits, <c>default(Time)</c> included), throws the library's
/// <see cref="InvalidOperationException"/> naming the time and the scale from <see cref="TimeSystem.Time.ConvertTo"/> and
/// its shortcuts (#817): before, <see cref="DateTime"/>'s own <see cref="ArgumentOutOfRangeException"/> (parameter
/// <c>ticks</c>).
/// </summary>
public class ConvertToCalendarRangeTests
{
    public static TheoryData<TimeSystem.Time, TimeScale> TimesWithoutACalendar => new()
    {
        { new TimeSystem.Time(9999, 12, 31, 23, 59, 59, TimeScale.UTC), TimeScale.TDB },
        { new TimeSystem.Time(9999, 12, 31, 23, 59, 59, TimeScale.UTC), TimeScale.TAI },
        { new TimeSystem.Time(9999, 12, 31, 23, 59, 59, TimeScale.UTC), TimeScale.TT },
        { new TimeSystem.Time(9999, 12, 31, 23, 59, 59, TimeScale.UTC), TimeScale.GPS },
        { new TimeSystem.Time(9999, 12, 31, 23, 59, 30, TimeScale.TAI), TimeScale.TT },
        { new TimeSystem.Time(9999, 12, 31, 23, 59, 30, TimeScale.TAI), TimeScale.TDB },
        { new TimeSystem.Time(9999, 12, 31, 23, 59, 50, TimeScale.GPS), TimeScale.TT },
        { new TimeSystem.Time(1, 1, 1, 0, 0, 0, TimeScale.TDB), TimeScale.UTC },
        { new TimeSystem.Time(1, 1, 1, 0, 0, 0, TimeScale.TDB), TimeScale.TAI },
        { new TimeSystem.Time(1, 1, 1, 0, 0, 30, TimeScale.TT), TimeScale.GPS },
        { new TimeSystem.Time(1, 1, 1, 0, 0, 5, TimeScale.TAI), TimeScale.UTC },
        { new TimeSystem.Time(1, 1, 1, 0, 0, 10, TimeScale.TAI), TimeScale.GPS },
        { default, TimeScale.UTC },
        { default, TimeScale.TAI },
        { default, TimeScale.TT },
        { default, TimeScale.GPS },
    };

    [Theory]
    [MemberData(nameof(TimesWithoutACalendar))]
    public void ConvertTo_WithoutACalendarInTheScale_ThrowsNamingTheTimeAndTheScale(TimeSystem.Time time, TimeScale scale)
    {
        var e = Assert.Throws<InvalidOperationException>(() => time.ConvertTo(scale));
        Assert.Contains(time.ToString(), e.Message);
        Assert.Contains($"in {scale}", e.Message);
        Assert.IsType<ArgumentOutOfRangeException>(e.InnerException);
    }

    [Fact]
    public void Shortcuts_WithoutACalendarInTheScale_Throw()
    {
        var late = new TimeSystem.Time(9999, 12, 31, 23, 59, 59, TimeScale.UTC);
        Assert.Throws<InvalidOperationException>(() => late.ToTdb());
        Assert.Throws<InvalidOperationException>(() => late.ToTT());
        Assert.Throws<InvalidOperationException>(() => late.ToTai());
        Assert.Throws<InvalidOperationException>(() => late.ToGps());
        Assert.Throws<InvalidOperationException>(() => default(TimeSystem.Time).ToUtc());
        Assert.Equal(TimeScale.TDB, default(TimeSystem.Time).ToTdb().Scale);
    }

    [Theory]
    [InlineData(1, 1, 1, 0, 1, 10, TimeScale.TDB, TimeScale.UTC, "0001-01-01T00:00:28.8151202Z")]
    [InlineData(9999, 12, 31, 23, 59, 0, TimeScale.TAI, TimeScale.TT, "9999-12-31T23:59:32.1840000 TT")]
    [InlineData(9999, 12, 31, 23, 59, 0, TimeScale.UTC, TimeScale.TAI, "9999-12-31T23:59:37.0000000 TAI")]
    public void ConvertTo_WithACalendarInTheScale_IsUnchanged(int year, int month, int day, int hour, int minute, int second,
        TimeScale from, TimeScale to, string expected)
    {
        // The two conversions of #817's probe that worked, and one more near the upper limit, as before
        Assert.Equal(expected, new TimeSystem.Time(year, month, day, hour, minute, second, from).ConvertTo(to).ToString());
    }
}
