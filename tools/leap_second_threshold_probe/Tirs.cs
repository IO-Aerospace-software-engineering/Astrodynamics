// Probe of #830, the review's point 3: a quantity of Frame.TIRS, whose Earth rotation angle takes UT1 = UTC (no EOP),
// across the leap second. Inside it the UTC of the instant is the second before (ConvertTo(UTC)), so the angle steps back
// one second of rotation at TAI 36 s and is continuous again at 37 s. The quantity: the TIRS longitude of the ICRF x axis,
// rad. Main never evaluates inside the leap second; option B (TAI offsets, emulated) does.
using System;
using System.Linq;
using IO.Astrodynamics;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;

internal static class Tirs
{
    public static void Run()
    {
        var utc = new Window(Time.Parse("2016-12-31T23:00:00Z"), Time.Parse("2017-01-01T01:00:00Z"));
        var tai = new Window(utc.StartDate.ConvertTo(TimeScale.TAI), utc.EndDate.ConvertTo(TimeScale.TAI));
        double Longitude(Time t)
        {
            var q = Frame.TIRS.GetStateOrientationToIcrf(t).Rotation; // TIRS -> ICRF
            var x = Vector3.VectorX.Rotate(q.Conjugate());             // the ICRF x axis in TIRS
            return System.Math.Atan2(x.Y, x.X);
        }

        var leap = Time.Parse("2017-01-01T00:00:36 TAI");
        Console.WriteLine($"step of the quantity at TAI 36 s: {Longitude(leap) - Longitude(leap.AddTicks(-1)):0.000e+0} rad (one second of rotation is {7.2921150e-5:0.000e+0} rad)");
        var end = leap.AddSeconds(1.0);
        Console.WriteLine($"step of the quantity at TAI 37 s: {Longitude(end) - Longitude(end.AddTicks(-1)):0.000e+0} rad (NullEop: UT1 = UTC steps back there, as iauUtcut1 with dut1 = 0)");
        Console.WriteLine("| threshold: the longitude at | main: windows, first start | option B: windows, first start |");
        Console.WriteLine("|---|---|---|");
        foreach (var d in new[] { -2.0, -0.5, 0.5, 1.5, 3.0 })
        {
            var t0 = leap.AddSeconds(d);
            double v = Longitude(t0);
            var o = new WindowSearchOptions { Step = TimeSpan.FromSeconds(10.0) };
            // GreaterThan over 2 minutes around the leap second, where the longitude increases (away from its branch cut)
            var wu = new Window(leap.AddSeconds(-60).ToUtc(), leap.AddSeconds(61).ToUtc());
            var wt = new Window(wu.StartDate.ConvertTo(TimeScale.TAI), wu.EndDate.ConvertTo(TimeScale.TAI));
            var a = GeometryFinder.FindWindows(wu, Longitude, RelationalOperator.GreaterThan, v, o);
            var b = GeometryFinder.FindWindows(wt, Longitude, RelationalOperator.GreaterThan, v, o);
            string S(System.Collections.Generic.IReadOnlyList<Window> w) => string.Join("; ", w.Select(x => $"{x.StartDate.ConvertTo(TimeScale.TAI)}..{x.EndDate.ConvertTo(TimeScale.TAI)}"));
            Console.WriteLine($"| {t0.ConvertTo(TimeScale.TAI)} | {a.Count}: {S(a)} | {b.Count}: {S(b)} |");
        }
    }
}
