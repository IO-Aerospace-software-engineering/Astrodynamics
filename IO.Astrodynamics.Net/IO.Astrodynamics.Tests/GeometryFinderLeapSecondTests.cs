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
/// <remarks>Failing on main: the search samples and solves on the UTC calendar, so the leap second is a jump of the
/// quantity at 00:00:00 in its offsets (draft of the design of #830; the implementation makes them pass).</remarks>
public class GeometryFinderLeapSecondTests
{
    // The convergence tolerance of the search, 1 µs, and half the 100 ns of a Time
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
