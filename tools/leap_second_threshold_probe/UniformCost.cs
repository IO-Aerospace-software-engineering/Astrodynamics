// Probe of #830, option A's cost: a UTC search window without a leap second searched on TDB offsets (option A) against
// main's UTC calendar. Option B (TAI offsets for UTC) gives main's samples and quantity epochs exactly there, so it
// moves nothing. The quantity is periodic, a LEO-like 5400 s period, so Brent's roots carry its tolerance.
using System;
using System.Linq;
using IO.Astrodynamics;
using IO.Astrodynamics.TimeSystem;

internal static class UniformCost
{
    public static void Run()
    {
        var utc = new Window(Time.Parse("2024-03-01T00:00:00Z"), Time.Parse("2024-03-02T00:00:00Z"));
        var tdb = new Window(utc.StartDate.ToTdb(), utc.EndDate.ToTdb());
        var t0 = utc.StartDate;
        Func<Time, double> q = t => Math.Sin(2.0 * Math.PI * (t - t0).TotalSeconds / 5400.0) + 0.3 * Math.Sin(2.0 * Math.PI * (t - t0).TotalSeconds / 2700.0 + 1.0);
        Console.WriteLine("| relation | step | windows main / option A | identical windows | max abs(option A − main), s |");
        Console.WriteLine("|---|---|---|---|---|");
        foreach (var (rel, op, v) in new[] { ("GreaterThan 0.5", RelationalOperator.GreaterThan, 0.5), ("GreaterThanOrEqual 0.5", RelationalOperator.GreaterThanOrEqual, 0.5), ("LocalMax", RelationalOperator.LocalMax, 0.0) })
        foreach (var step in new[] { 60.0, 300.0 })
        {
            var o = new WindowSearchOptions { Step = TimeSpan.FromSeconds(step) };
            var a = GeometryFinder.FindWindows(utc, q, op, v, o);
            var b = GeometryFinder.FindWindows(tdb, q, op, v, o);
            double max = a.Zip(b).Max(p => Math.Max(Math.Abs((p.First.StartDate - p.Second.StartDate).TotalSeconds), Math.Abs((p.First.EndDate - p.Second.EndDate).TotalSeconds)));
            int same = a.Zip(b).Count(p => p.First.StartDate == p.Second.StartDate && p.First.EndDate == p.Second.EndDate);
            Console.WriteLine($"| {rel} | {step} s | {a.Count} / {b.Count} | {same} | {max:0.0e+0} |");
        }

    }
}
