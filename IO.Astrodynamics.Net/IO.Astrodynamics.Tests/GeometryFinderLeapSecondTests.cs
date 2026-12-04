// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests;

/// <summary>
/// The managed threshold search on a UTC search window across the leap second 2016-12-31T23:59:60 UTC (#830). The
/// quantities are closed forms of the elapsed seconds (through TAI) from an instant t0, so the exact crossing or extreme
/// is t0, and no kernel is read. An end inside the leap second, which no UTC label holds, is labelled TDB (IC-8 of R15
/// of #668, the rule of the other searches); every other end is a UTC label.
/// </summary>
/// <remarks>Before #830 the search sampled and solved on the UTC calendar, so the leap second was a jump of the quantity at
/// 00:00:00 in its offsets: such a crossing labelled up to 1 s off, an <see cref="RelationalOperator.Equal"/> crossing at a
/// 1 s step lost, an extreme within a step over 8 moved up to 0.5 s (24 of these rows failed); it now searches on TAI
/// offsets for a UTC start.</remarks>
public class GeometryFinderLeapSecondTests
{
    // The convergence tolerance of the search, 1 µs, and half the 100 ns of a Time: the closed forms are linear or
    // quadratic in the elapsed seconds, so Brent's root and the zero of the rate reach the tolerance of the search; on a
    // TDB window (the control) the probe of #830 measures 0 on every row
    private const double RootTolerance = 1.0e-6 + 0.5e-7;

    private static readonly Window UtcWindow = new(TimeSystem.Time.Parse("2016-12-31T23:00:00Z"), TimeSystem.Time.Parse("2017-01-01T01:00:00Z"));

    // 2017-01-01T00:00:36 TAI is 23:59:60.000 UTC: the leap second spans TAI 36 s to 37 s
    private static readonly TimeSystem.Time LeapSecond = TimeSystem.Time.Parse("2017-01-01T00:00:36 TAI");

    private static Func<TimeSystem.Time, double> Elapsed(TimeSystem.Time t0) => t => (t - t0).TotalSeconds;

    private static Func<TimeSystem.Time, double> Parabola(TimeSystem.Time t0) => t =>
    {
        double x = (t - t0).TotalSeconds / 600.0;
        return x * x;
    };

    private static void AssertAt(TimeSystem.Time expected, TimeSystem.Time actual, double tolerance)
    {
        Assert.InRange((actual - expected).TotalSeconds, -tolerance, tolerance);
        // IC-8: a UTC label where one holds the instant found, TDB inside the leap second
        bool inLeapSecond = (actual - LeapSecond).TotalSeconds is >= 0.0 and < 1.0;
        Assert.Equal(inLeapSecond ? TimeScale.TDB : TimeScale.UTC, actual.Scale);
    }

    [Theory]
    [InlineData(0.0, 60.0)]
    [InlineData(0.25, 60.0)]
    [InlineData(0.5, 60.0)]
    [InlineData(0.999, 60.0)]
    [InlineData(0.5, 10.0)]
    [InlineData(0.25, 1.0)]
    [InlineData(0.5, 1.0)]
    public void CrossingInsideTheLeapSecond_AtItsInstant_LabelledTdb(double secondsIntoTheLeapSecond, double stepSeconds)
    {
        // Main: the crossing is labelled at the jump, 00:00:00Z or the tick before, up to 1 s from its instant (0.5 s at
        // 23:59:60.5), and an Equal crossing at a 1 s step is taken for a branch cut and dropped
        var t0 = LeapSecond.AddSeconds(secondsIntoTheLeapSecond);
        var options = new WindowSearchOptions { Step = TimeSpan.FromSeconds(stepSeconds) };

        var greater = GeometryFinder.FindWindows(UtcWindow, Elapsed(t0), RelationalOperator.GreaterThan, 0.0, options);
        var window = Assert.Single(greater);
        AssertAt(t0, window.StartDate, RootTolerance);
        LabelAssert.Equal(UtcWindow.EndDate, window.EndDate);

        var equal = GeometryFinder.FindWindows(UtcWindow, Elapsed(t0), RelationalOperator.Equal, 0.0, options);
        var crossing = Assert.Single(equal);
        AssertAt(t0, crossing.StartDate, RootTolerance);
        Assert.Equal(TimeSpan.Zero, crossing.Length);
    }

    [Fact]
    public void BooleanInsideTheLeapSecond_AtItsInstant_LabelledTdb()
    {
        // Main: 23:59:59.9999996Z, 0.5 s before the instant
        var t0 = LeapSecond.AddSeconds(0.5);
        var windows = GeometryFinder.FindWindows(UtcWindow, t => (t - t0).TotalSeconds >= 0.0, RelationalOperator.Equal, true,
            new WindowSearchOptions { Step = TimeSpan.FromSeconds(60.0) });
        AssertAt(t0, Assert.Single(windows).StartDate, RootTolerance);
    }

    [Theory]
    [InlineData(-7.25, 60.0)]
    [InlineData(-1.0, 60.0)]
    [InlineData(0.5, 60.0)]
    [InlineData(2.0, 60.0)]
    [InlineData(8.25, 60.0)]
    [InlineData(-1.0, 10.0)]
    [InlineData(0.5, 10.0)]
    [InlineData(2.0, 10.0)]
    [InlineData(0.25, 1.0)]
    [InlineData(0.75, 1.0)]
    public void ExtremeNearTheLeapSecond_AtItsInstant(double secondsFromTheLeapSecond, double stepSeconds)
    {
        // Main: an extreme within about a step over 8 of the leap second (the five-point rate spans it) is moved up to
        // 0.5 s, or lost at the shorter steps
        var t0 = LeapSecond.AddSeconds(secondsFromTheLeapSecond);
        var minima = GeometryFinder.FindWindows(UtcWindow, Parabola(t0), RelationalOperator.LocalMin, 0.0,
            new WindowSearchOptions { Step = TimeSpan.FromSeconds(stepSeconds) });
        AssertAt(t0, Assert.Single(minima).StartDate, RootTolerance);
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(0.5)]
    [InlineData(0.75)]
    public void OtherRelations_InsideTheLeapSecond_AtItsInstant(double secondsIntoTheLeapSecond)
    {
        var t0 = LeapSecond.AddSeconds(secondsIntoTheLeapSecond);
        var options = new WindowSearchOptions { Step = TimeSpan.FromSeconds(60.0) };

        // LessThan: a window from the start to the crossing
        var less = Assert.Single(GeometryFinder.FindWindows(UtcWindow, Elapsed(t0), RelationalOperator.LessThan, 0.0, options));
        AssertAt(t0, less.EndDate, RootTolerance);

        // GreaterThanOrEqual: the bisection of the relation
        var orEqual = Assert.Single(GeometryFinder.FindWindows(UtcWindow, Elapsed(t0), RelationalOperator.GreaterThanOrEqual, 0.0, options));
        AssertAt(t0, orEqual.StartDate, RootTolerance);

        // NotEqual: the search window less the crossing
        var notEqual = GeometryFinder.FindWindows(UtcWindow, Elapsed(t0), RelationalOperator.NotEqual, 0.0, options);
        Assert.Equal(2, notEqual.Count);
        AssertAt(t0, notEqual[0].EndDate, RootTolerance);
        AssertAt(t0, notEqual[1].StartDate, RootTolerance);

        // LocalMax: the parabola upside down
        var maximum = Assert.Single(GeometryFinder.FindWindows(UtcWindow, t => -Parabola(t0)(t), RelationalOperator.LocalMax, 0.0, options));
        AssertAt(t0, maximum.StartDate, RootTolerance);

        // AbsoluteMin with an adjustment: the window within 0.0025 of the minimum, 30 s each side of its centre, starts at t0
        var centre = t0.AddSeconds(30.0);
        var adjusted = Assert.Single(GeometryFinder.FindWindows(UtcWindow, Parabola(centre), RelationalOperator.AbsoluteMin, 0.0,
            new WindowSearchOptions { Step = TimeSpan.FromSeconds(60.0), AdjustValue = 0.0025 }));
        AssertAt(t0, adjusted.StartDate, RootTolerance);
    }

    [Fact]
    public void WindowEndingAtTheLeapSecond_CrossingInsideIt_AtItsInstant()
    {
        // A UTC day window: its end, 2017-01-01T00:00:00Z, follows the leap second (main: 00:00:00Z, 0.5 s off)
        var window = new Window(TimeSystem.Time.Parse("2016-12-31T00:00:00Z"), TimeSystem.Time.Parse("2017-01-01T00:00:00Z"));
        var t0 = LeapSecond.AddSeconds(0.5);
        var found = Assert.Single(GeometryFinder.FindWindows(window, Elapsed(t0), RelationalOperator.GreaterThan, 0.0,
            new WindowSearchOptions { Step = TimeSpan.FromSeconds(600.0) }));
        AssertAt(t0, found.StartDate, RootTolerance);
        LabelAssert.Equal(window.EndDate, found.EndDate);
        Assert.Equal(86401.0, window.Length.TotalSeconds);
    }

    [Fact]
    public void UtcStartTdbEndInsideTheLeapSecond_CrossingInsideIt_AtItsInstant()
    {
        // The end, 23:59:60.9, given in TDB: main took the length from its UTC label, 23:59:59.9 (main: 0.4 s off)
        var end = LeapSecond.AddSeconds(0.9).ToTdb();
        var window = new Window(TimeSystem.Time.Parse("2016-12-31T23:00:00Z"), end);
        var t0 = LeapSecond.AddSeconds(0.5);
        var found = Assert.Single(GeometryFinder.FindWindows(window, Elapsed(t0), RelationalOperator.GreaterThan, 0.0,
            new WindowSearchOptions { Step = TimeSpan.FromSeconds(60.0) }));
        AssertAt(t0, found.StartDate, RootTolerance);
        LabelAssert.Equal(end, found.EndDate);
    }

    [Theory]
    [InlineData("2015-07-01T00:00:35.5 TAI")]
    [InlineData("2017-01-01T00:00:36.5 TAI")]
    [InlineData("2017-01-01T00:30:37 TAI")]
    public void TwoLeapSeconds_EachCrossing_AtItsInstant(string instant)
    {
        // From 2015-06-30T23:00Z to 2017-01-01T01:00Z: the leap seconds of 2015-06-30 and 2016-12-31 (main: 0.5 s off for
        // the first two)
        var window = new Window(TimeSystem.Time.Parse("2015-06-30T23:00:00Z"), TimeSystem.Time.Parse("2017-01-01T01:00:00Z"));
        var t0 = TimeSystem.Time.Parse(instant);
        var found = Assert.Single(GeometryFinder.FindWindows(window, Elapsed(t0), RelationalOperator.GreaterThan, 0.0,
            new WindowSearchOptions { Step = TimeSpan.FromSeconds(3600.0) }));
        Assert.InRange((found.StartDate - t0).TotalSeconds, -RootTolerance, RootTolerance);
        bool inALeapSecond = found.StartDate.ConvertTo(TimeScale.UTC) != found.StartDate;
        Assert.Equal(inALeapSecond ? TimeScale.TDB : TimeScale.UTC, found.StartDate.Scale);
    }

    [Fact]
    public void UtcWindowWithoutALeapSecond_TheSearchOfItsTaiCalendar_ToTheTick()
    {
        // A UTC window that holds no leap second is searched on its calendar, the code of main; and UTC being TAI less whole
        // seconds off the leap seconds, that search equals the search of its TAI calendar relabelled, to the tick
        var utc = new Window(TimeSystem.Time.Parse("2024-03-01T00:00:00Z"), TimeSystem.Time.Parse("2024-03-02T00:00:00Z"));
        var tai = new Window(utc.StartDate.ConvertTo(TimeScale.TAI), utc.EndDate.ConvertTo(TimeScale.TAI));
        var t0 = utc.StartDate;
        Func<TimeSystem.Time, double> q = t =>
        {
            double x = (t - t0).TotalSeconds;
            return System.Math.Sin(2.0 * System.Math.PI * x / 5400.0) + 0.3 * System.Math.Sin(2.0 * System.Math.PI * x / 2700.0 + 1.0);
        };
        var options = new WindowSearchOptions { Step = TimeSpan.FromSeconds(60.0) };
        foreach (var op in new[] { RelationalOperator.GreaterThan, RelationalOperator.GreaterThanOrEqual, RelationalOperator.LocalMax })
        {
            var fromUtc = GeometryFinder.FindWindows(utc, q, op, 0.5, options);
            var fromTai = GeometryFinder.FindWindows(tai, q, op, 0.5, options);
            Assert.Equal(fromTai.Count, fromUtc.Count);
            for (int i = 0; i < fromUtc.Count; i++)
            {
                LabelAssert.Equal(new Window(fromTai[i].StartDate.ConvertTo(TimeScale.UTC), fromTai[i].EndDate.ConvertTo(TimeScale.UTC)), fromUtc[i]);
            }
        }
    }

    [Fact]
    public void UtcWindowAtTheEndOfTheCalendar_SearchedOnItsCalendar()
    {
        // A UTC window that holds no leap second keeps the calendar of its start: in the last 37 s of 9999, where TAI has
        // no calendar, it is searched as before (review of #830: a TAI calendar there threw)
        var window = new Window(TimeSystem.Time.Parse("9999-12-31T23:58:00Z"), TimeSystem.Time.Parse("9999-12-31T23:59:50Z"));
        var t0 = TimeSystem.Time.Parse("9999-12-31T23:59:30Z");
        var found = Assert.Single(GeometryFinder.FindWindows(window, t => (t - t0).TotalSeconds, RelationalOperator.GreaterThan, 0.0,
            new WindowSearchOptions { Step = TimeSpan.FromSeconds(10.0) }));
        LabelAssert.Equal(t0, found.StartDate);
        LabelAssert.Equal(window.EndDate, found.EndDate);
    }

    [Fact]
    public void WholeWindow_ItsBounds_LengthCountsTheLeapSecond()
    {
        // Passes on main too: the bounds are the search window's own, and Length counts TT seconds (#508)
        var windows = GeometryFinder.FindWindows(UtcWindow, _ => 1.0, RelationalOperator.GreaterThan, 0.0,
            new WindowSearchOptions { Step = TimeSpan.FromSeconds(60.0) });
        var window = Assert.Single(windows);
        LabelAssert.Equal(UtcWindow, window);
        Assert.Equal(7201.0, window.Length.TotalSeconds);
    }

    [Fact]
    public void TdbWindow_TheWorkaroundOfMain_AtTheInstants()
    {
        // The known limitation's workaround of 11.0.0: the same search over the window in TDB finds the instants
        var tdb = new Window(UtcWindow.StartDate.ToTdb(), UtcWindow.EndDate.ToTdb());
        var options = new WindowSearchOptions { Step = TimeSpan.FromSeconds(60.0) };
        foreach (var d in new[] { 0.0, 0.25, 0.5, 0.999 })
        {
            var t0 = LeapSecond.AddSeconds(d);
            var start = Assert.Single(GeometryFinder.FindWindows(tdb, Elapsed(t0), RelationalOperator.GreaterThan, 0.0, options)).StartDate;
            Assert.InRange((start - t0).TotalSeconds, -RootTolerance, RootTolerance);
            Assert.Equal(TimeScale.TDB, start.Scale);
        }

        Assert.True(new[] { -7.25, 0.5, 8.25 }.All(d =>
        {
            var t0 = LeapSecond.AddSeconds(d);
            var minimum = GeometryFinder.FindWindows(tdb, Parabola(t0), RelationalOperator.LocalMin, 0.0, options);
            return minimum.Count == 1 && System.Math.Abs((minimum[0].StartDate - t0).TotalSeconds) <= RootTolerance;
        }));
    }
}
