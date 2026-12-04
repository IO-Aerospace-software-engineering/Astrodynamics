// Probe of #830: the reach of the leap second on the local extremes of main's UTC search: for an extreme at t0, from
// 60 s before to 60 s after the leap second, the error of the minimum found, at steps of 60 s, 10 s and 1 s, for two
// curvatures of the quantity ((Δt/τ)², τ = 60 s and 600 s).
using System;
using System.Linq;
using IO.Astrodynamics;
using IO.Astrodynamics.TimeSystem;

internal static class ExtremeReach
{
    public static void Run()
    {
        var utc = new Window(Time.Parse("2016-12-31T23:00:00Z"), Time.Parse("2017-01-01T01:00:00Z"));
        var leapStart = Time.Parse("2017-01-01T00:00:36 TAI");
        Console.WriteLine("| step | τ | extremes moved by more than 1 ms (offset from 23:59:60 UTC, s) | worst error, s | lost |");
        Console.WriteLine("|---|---|---|---|---|");
        foreach (var step in new[] { 60.0, 10.0, 1.0 })
        foreach (var tau in new[] { 60.0, 600.0 })
        {
            var o = new WindowSearchOptions { Step = TimeSpan.FromSeconds(step) };
            double lo = double.MaxValue, hi = double.MinValue, worst = 0; int lost = 0;
            for (double d = -60.0; d <= 60.0; d += 0.25)
            {
                var t0 = leapStart.AddSeconds(d);
                var w = GeometryFinder.FindWindows(utc, t => { double x = (t - t0).TotalSeconds / tau; return x * x; }, RelationalOperator.LocalMin, 0.0, o);
                double e = w.Count == 1 ? Math.Abs((w[0].StartDate - t0).TotalSeconds) : double.PositiveInfinity;
                if (w.Count != 1) lost++;
                if (e > 1e-3) { lo = Math.Min(lo, d); hi = Math.Max(hi, d); if (!double.IsInfinity(e)) worst = Math.Max(worst, e); }
            }
            Console.WriteLine($"| {step} s | {tau} s | {(lo == double.MaxValue ? "none" : $"{lo} to {hi}")} | {worst:0.000} | {lost}/481 |");
        }

    }
}
