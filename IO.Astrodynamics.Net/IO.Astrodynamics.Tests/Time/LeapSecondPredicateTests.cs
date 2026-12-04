// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Time;

/// <summary>
/// The one predicate of the leap-second label rule (LS1 of #616, shared with #830):
/// <c>TimeScaleConversions.IsInLeapSecond</c>, true for an instant inside UTC 23:59:60 of the eve of a leap second of the
/// table, whatever the scale of its <see cref="TimeSystem.Time"/>, false for every UTC time, and never throwing. The instants
/// are those of the CSPICE reference (<see cref="LeapSecondReference"/>).
/// </summary>
public class LeapSecondPredicateTests
{
    [Fact]
    public void TheReference_HoldsEveryEntryOfTheTable_SpiceEqualToTheClosedForm()
    {
        Assert.Equal(TimeScaleConversions.LeapSeconds.Length, LeapSecondReference.LeapSeconds);
        Assert.Equal(0L, LeapSecondReference.WorstTicks);
    }

    [Theory]
    [MemberData(nameof(LeapSecondReference.RowData), MemberType = typeof(LeapSecondReference))]
    public void AnInstantOfTheReference_IsInALeapSecond_InEveryUniformScale(string text, long taiTicks)
    {
        var tai = new TimeSystem.Time(new DateTime(taiTicks), TimeScale.TAI);

        Assert.True(TimeScaleConversions.IsInLeapSecond(tai), text);
        Assert.True(TimeScaleConversions.IsInLeapSecond(tai.ToTT()), text);
        Assert.True(TimeScaleConversions.IsInLeapSecond(tai.ConvertTo(TimeScale.GPS)), text);
        // Its UTC label is the second before, another instant, never in a leap second
        Assert.False(TimeScaleConversions.IsInLeapSecond(tai.ToUtc()), text);
        Assert.NotEqual(tai, tai.ToUtc());
    }

    [Fact]
    public void TheBoundsOfALeapSecond_StartIn_EndOut()
    {
        // 2016-12-31T23:59:60.0 UTC is 2017-01-01T00:00:36 TAI; the leap second ends at 00:00:37 TAI, 00:00:00 UTC
        var start = new TimeSystem.Time(2017, 1, 1, 0, 0, 36, TimeScale.TAI);

        Assert.True(TimeScaleConversions.IsInLeapSecond(start));
        Assert.True(TimeScaleConversions.IsInLeapSecond(start.AddTicks(TimeSpan.TicksPerSecond - 1)));
        Assert.False(TimeScaleConversions.IsInLeapSecond(start.AddTicks(-1)));
        Assert.False(TimeScaleConversions.IsInLeapSecond(start.AddTicks(TimeSpan.TicksPerSecond)));

        // The same instants in TDB, as a search computes them (#830)
        Assert.True(TimeScaleConversions.IsInLeapSecond(start.AddSeconds(0.5).ToTdb()));
        Assert.False(TimeScaleConversions.IsInLeapSecond(start.AddSeconds(1.5).ToTdb()));
    }

    [Fact]
    public void AUtcTime_IsNever_InALeapSecond()
    {
        Assert.False(TimeScaleConversions.IsInLeapSecond(new TimeSystem.Time(2016, 12, 31, 23, 59, 59, TimeScale.UTC)));
        Assert.False(TimeScaleConversions.IsInLeapSecond(new TimeSystem.Time(2017, 1, 1, 0, 0, 0, TimeScale.UTC)));
    }

    [Fact]
    public void TheLimitsOfACalendar_DoNotThrow()
    {
        // default(Time) has no calendar in TAI, where ConvertTo throws (#817)
        Assert.False(TimeScaleConversions.IsInLeapSecond(default));
        Assert.False(TimeScaleConversions.IsInLeapSecond(new TimeSystem.Time(DateTime.MaxValue, TimeScale.TDB)));
        Assert.False(TimeScaleConversions.IsInLeapSecond(new TimeSystem.Time(DateTime.MinValue, TimeScale.GPS)));
    }
}
