// Probe of #830: GeometryFinder.FindWindows on a search window across the leap second 2016-12-31T23:59:60 UTC.
// The quantities are closed forms of the elapsed seconds (through TAI) from an instant t0, so the exact crossing or
// extreme is t0; no kernel is read. The error is the elapsed time from t0 to the label found (Time - Time, through TAI).
// Four searches of the same instants: on the UTC window as main does it, on the same window in TDB (the control), option A
// emulated (the TDB window, its windows relabelled by IC-8 as InScaleOf does) and option B emulated (the TAI window, the
// offsets B gives a UTC start, its windows relabelled by IC-8; B gives the quantity IC-8 labels, the emulation TAI times,
// the same instants to the tick). The error found − t0 goes through TaiTicks as the quantity does, so it shows no label
// error of one tick; the scales of the labels are listed apart.
using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics;
using IO.Astrodynamics.TimeSystem;

internal static class Labels
{
    public static void Run()
    {
        var utc = new Window(Time.Parse("2016-12-31T23:00:00Z"), Time.Parse("2017-01-01T01:00:00Z"));
        var tdb = new Window(utc.StartDate.ToTdb(), utc.EndDate.ToTdb());
        var tai = new Window(utc.StartDate.ConvertTo(TimeScale.TAI), utc.EndDate.ConvertTo(TimeScale.TAI));
        // TAI 2017-01-01T00:00:36 is 23:59:60.000 UTC: the leap second spans TAI 36 to 37
        var leapStart = Time.Parse("2017-01-01T00:00:36 TAI");

        // The instants t0: inside the leap second, and from 20 s before to 20 s after it
        var inside = new[] { 0.0, 0.25, 0.5, 0.75, 0.999 }.Select(d => leapStart.AddSeconds(d)).ToArray();
        var around = Enumerable.Range(-40, 82).Select(k => leapStart.AddSeconds(k * 0.5)).Where(t => !inside.Contains(t) && (t - leapStart).TotalSeconds is < 0 or >= 1).ToArray();

        // IC-8's rule: the same instant in the scale of the start, unless no label of that scale holds it (a leap second)
        Time Label(Time t, Time start) { var l = t.ConvertTo(start.Scale); return l == t ? l : t; }

        IReadOnlyList<Window> Run(string path, Func<Time, double> q, RelationalOperator op, WindowSearchOptions o) => path switch
        {
            "main UTC" => GeometryFinder.FindWindows(utc, q, op, 0.0, o),
            "TDB control" => GeometryFinder.FindWindows(tdb, q, op, 0.0, o),
            "option A: TDB + IC-8" => GeometryFinder.FindWindows(tdb, q, op, 0.0, o).Select(w => new Window(Label(w.StartDate, utc.StartDate), Label(w.EndDate, utc.StartDate))).ToArray(),
            _ => GeometryFinder.FindWindows(tai, q, op, 0.0, o).Select(w => new Window(Label(w.StartDate, utc.StartDate), Label(w.EndDate, utc.StartDate))).ToArray(),
        };

        Console.WriteLine("| relation | instants t0 | step | path | max abs(found − t0), s | lost | labels of the leap-second ends |");
        Console.WriteLine("|---|---|---|---|---|---|---|");
        foreach (var (relation, op, shape) in new (string, RelationalOperator, int)[]
                 {
                     ("GreaterThan", RelationalOperator.GreaterThan, 0), ("Equal", RelationalOperator.Equal, 0),
                     ("LocalMin", RelationalOperator.LocalMin, 1)
                 })
        foreach (var (set, instants) in new[] { ("in the leap second", inside), ("±20 s around it", around) })
        foreach (var step in new[] { 60.0, 10.0, 1.0 })
        foreach (var path in new[] { "main UTC", "TDB control", "option A: TDB + IC-8", "option B: TAI + IC-8" })
        {
            var options = new WindowSearchOptions { Step = TimeSpan.FromSeconds(step) };
            double max = 0.0; int lost = 0; var scales = new SortedSet<string>();
            foreach (var t0 in instants)
            {
                Func<Time, double> q = shape == 0 ? t => (t - t0).TotalSeconds : t => { double x = (t - t0).TotalSeconds / 600.0; return x * x; };
                var w = Run(path, q, op, options);
                if (w.Count != 1) { lost++; continue; }
                var found = w[0].StartDate;
                max = Math.Max(max, Math.Abs((found - t0).TotalSeconds));
                if (set == "in the leap second") scales.Add(found.Scale.ToString());
            }
            Console.WriteLine($"| {relation} | {set} | {step} s | {path} | {max:0.000e+0} | {lost}/{instants.Length} | {string.Join(", ", scales)} |");
        }

        // A boolean quantity, true from a t0 inside the leap second
        {
            var t0 = leapStart.AddSeconds(0.5);
            var o = new WindowSearchOptions { Step = TimeSpan.FromSeconds(60.0) };
            foreach (var (path, w) in new[] { ("main UTC", utc), ("TDB control", tdb) })
            {
                var b = GeometryFinder.FindWindows(w, t => (t - t0).TotalSeconds >= 0.0, RelationalOperator.Equal, true, o);
                Console.WriteLine($"bool, t0 = 23:59:60.5 UTC, 60 s, {path}: start {b[0].StartDate}, found − t0 = {(b[0].StartDate - t0).TotalSeconds:0.000000} s");
            }
        }


        // The windows of the review: an end at the leap second, a UTC start with a TDB end inside it, two leap seconds
        Console.WriteLine();
        Console.WriteLine("| search window | t0 | main: found − t0, s, scale | option B: found − t0, s, scale |");
        Console.WriteLine("|---|---|---|---|");
        var leap2015 = Time.Parse("2015-07-01T00:00:35 TAI");
        var cases = new (string Name, Window W, Time T0)[]
        {
            ("2016-12-31T23:00Z to 2017-01-01T00:00Z (ends at the leap second)", new Window(Time.Parse("2016-12-31T23:00:00Z"), Time.Parse("2017-01-01T00:00:00Z")), leapStart.AddSeconds(0.5)),
            ("2016-12-31T23:00Z to 23:59:60.9 given in TDB", new Window(Time.Parse("2016-12-31T23:00:00Z"), leapStart.AddSeconds(0.9).ToTdb()), leapStart.AddSeconds(0.5)),
            ("2015-06-30T23:00Z to 2017-01-01T01:00Z, t0 in 2015's leap second", new Window(Time.Parse("2015-06-30T23:00:00Z"), Time.Parse("2017-01-01T01:00:00Z")), leap2015.AddSeconds(0.5)),
            ("2015-06-30T23:00Z to 2017-01-01T01:00Z, t0 in 2016's leap second", new Window(Time.Parse("2015-06-30T23:00:00Z"), Time.Parse("2017-01-01T01:00:00Z")), leapStart.AddSeconds(0.5)),
            ("2015-06-30T23:00Z to 2017-01-01T01:00Z, t0 = 2017-01-01T00:30Z", new Window(Time.Parse("2015-06-30T23:00:00Z"), Time.Parse("2017-01-01T01:00:00Z")), Time.Parse("2017-01-01T00:30:00Z")),
        };
        foreach (var (name, w, t0) in cases)
        {
            var o = new WindowSearchOptions { Step = TimeSpan.FromSeconds(w.Length.TotalSeconds > 86400 ? 3600.0 : 60.0) };
            Func<Time, double> q = t => (t - t0).TotalSeconds;
            var main = GeometryFinder.FindWindows(w, q, RelationalOperator.GreaterThan, 0.0, o);
            var taiW = new Window(w.StartDate.ConvertTo(TimeScale.TAI), w.EndDate.ConvertTo(TimeScale.TAI));
            var b = GeometryFinder.FindWindows(taiW, q, RelationalOperator.GreaterThan, 0.0, o).Select(x => Label(x.StartDate, w.StartDate)).ToArray();
            string M(Time f) => $"{(f - t0).TotalSeconds:+0.000000;-0.000000} {f.Scale}";
            Console.WriteLine($"| {name} | {t0.ConvertTo(TimeScale.TAI)} | {(main.Count == 1 ? M(main[0].StartDate) : $"{main.Count} windows")} | {(b.Length == 1 ? M(b[0]) : $"{b.Length} windows")} |");
        }
    }
}
