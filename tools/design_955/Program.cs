using System.Diagnostics;
using IO.Astrodynamics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

// Run from tools/design_955: dotnet run -c Release -- [all|cost|spk|search]
var data = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolarSystem"));
SpiceApi.Instance.LoadKernels(new DirectoryInfo(data));
var mode = args.Length > 0 ? args[0] : "all";
var epoch = new Time(2025, 8, 25, 11, 55, 44, TimeScale.UTC);
var earth = PlanetsAndMoons.EarthBody;
var leo = new StateVector(new Vector3(5442162.5926801835, -4068949.8468206248, -13456.851447751518),
    new Vector3(2858.1975428173836, 3809.7859312745794, 6002.1266931226886), earth, epoch, Frame.ICRF);
var geo = new KeplerianElements(42164000.0, 1e-4, 0.05 * Constants.Deg2Rad, 0.0, 0.0, 0.0, earth, epoch, Frame.ICRF).ToStateVector();
var heo = new KeplerianElements(26600000.0, 0.74, 63.4 * Constants.Deg2Rad, 0.3, 4.71, 0.0, earth, epoch, Frame.ICRF).ToStateVector();
var window = new Window(epoch, TimeSpan.FromHours(24));
CelestialItem[] bodies = [PlanetsAndMoons.MoonBody, Stars.SunBody];
PropagationOptions Opt(TimeSpan step, bool dragSrp = false) => new()
{
    OutputStep = step, Geopotential = GeopotentialModelParameters.Egm2008(10), ThirdBodies = bodies,
    AtmosphericDrag = dragSrp, SolarRadiationPressure = dragSrp
};
var cases = new (string Name, StateVector Orbit, bool DragSrp)[] { ("LEO", leo, false), ("LEO drag+SRP", leo, true), ("GEO", geo, false), ("HEO e=0.74", heo, false) };
int id = -1100;

if (mode is "all" or "cost")
{
    Console.WriteLine("== M1/M2: propagation cost by output step, read cost (median of 5 runs after 2 warm-ups)");
    // A first pass over every case and step warms the process up (the first case measured otherwise carries it)
    foreach (var c in cases)
        foreach (var step in new[] { window.Length, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(10) })
            for (int r = 0; r < 3; r++)
                new Spacecraft(id--, "W" + (-id), 100.0, c.Orbit, sectionalArea: 1.0).Propagate(window, Opt(step, c.DragSrp));
    foreach (var c in cases)
    {
        foreach (var step in new[] { window.Length, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(10) })
        {
            var times = new List<double>();
            PropagationSolution sol = null; Spacecraft sc = null;
            for (int r = 0; r < 7; r++)
            {
                sc = new Spacecraft(id--, "D" + (-id), 100.0, c.Orbit, sectionalArea: 1.0);
                var sw = Stopwatch.StartNew();
                sol = sc.Propagate(window, Opt(step, c.DragSrp));
                if (r >= 2) times.Add(sw.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            Console.WriteLine($"{c.Name,-14} OutputStep {step,-10} propagate {times[2],8:F1} ms  outputs {sol.StateVectors.Count}");
            if (step == TimeSpan.FromSeconds(60))
            {
                const int n = 20000;
                var reads = new List<(double a, double b)>();
                for (int rep = 0; rep < 3; rep++)
                {
                    var sw = Stopwatch.StartNew();
                    for (int i = 0; i < n; i++) sol.GetStateVector(epoch.AddSeconds(7.3 + i * 4.3));
                    var a = sw.Elapsed.TotalMilliseconds / n * 1000;
                    sw.Restart();
                    for (int i = 0; i < n; i++) sc.GetEphemeris(epoch.AddSeconds(7.3 + i * 4.3), earth, Frame.ICRF, Aberration.None);
                    var b = sw.Elapsed.TotalMilliseconds / n * 1000;
                    reads.Add((a, b));
                }
                var last = reads[^1];
                Console.WriteLine($"{"",-14} read: solution {last.a:F2} µs, stored states {last.b:F2} µs");
            }
        }
    }
}

if (mode is "all" or "spk")
{
    Console.WriteLine("== M3: SPK (type 9, degree 7) written at a step, read by SPICE, against GetStateVector (every 7.3 s over the day)");
    var dir = Directory.CreateTempSubdirectory("d955");
    foreach (var c in cases)
    {
        foreach (var s in new[] { 10, 30, 60, 120, 300, 600 })
        {
            var step = TimeSpan.FromSeconds(s);
            var sc = new Spacecraft(id--, "K" + (-id), 100.0, c.Orbit, sectionalArea: 1.0);
            var sol = sc.Propagate(window, Opt(step, c.DragSrp));
            var file = new FileInfo(Path.Combine(dir.FullName, $"k{-id}.bsp"));
            sc.WriteEphemeris(file);
            SpiceApi.Instance.LoadKernels(file);
            double maxP = 0, maxV = 0, maxM = 0;
            for (double t = 3.1; t < window.Length.TotalSeconds; t += 7.3)
            {
                var e = epoch.AddSeconds(t);
                var exact = sol.GetStateVector(e).ToFrame(Frame.ICRF);
                var k = SpiceApi.Instance.ReadEphemeris(e, 399, sc.NaifId, Frame.ICRF, Aberration.None);
                var m = sc.GetEphemeris(e, earth, Frame.ICRF, Aberration.None);
                maxP = Math.Max(maxP, (k.Position - exact.Position).Magnitude());
                maxV = Math.Max(maxV, (k.Velocity - exact.Velocity).Magnitude());
                maxM = Math.Max(maxM, (m.Position - exact.Position).Magnitude());
            }
            SpiceApi.Instance.UnloadKernels(file);
            Console.WriteLine($"{c.Name,-14} step {s,4} s  SPK max |dr| {maxP:E2} m  |dv| {maxV:E2} m/s  stored-state read max |dr| {maxM:E2} m");
        }
    }
    dir.Delete(true);
}

if (mode is "all" or "search")
{
    Console.WriteLine("== M4: distance search r > 6793 km over the day, step 60 s (median of 5 after 2 warm-ups)");
    foreach (var c in cases.Where(c => c.Name.StartsWith("LEO")))
    {
        var sc = new Spacecraft(id--, "S" + (-id), 100.0, c.Orbit, sectionalArea: 1.0);
        var sol = sc.Propagate(window, Opt(TimeSpan.FromSeconds(60), c.DragSrp));
        var o = new WindowSearchOptions { Step = TimeSpan.FromSeconds(60) };
        // The first pass warms the search itself up (measured at 40 to 48 ms on the stored states alone): not printed
        foreach (var (name, f) in new (string, Func<Time, double>)[] {
            ("warm-up", t => sc.GetEphemeris(t, earth, Frame.ICRF, Aberration.None).Position.Magnitude()),
            ("stored states", t => sc.GetEphemeris(t, earth, Frame.ICRF, Aberration.None).Position.Magnitude()),
            ("solution", t => sol.GetStateVector(t).Position.Magnitude()) })
        {
            int calls = 0; var times = new List<double>(); IReadOnlyList<Window> w = null;
            for (int r = 0; r < 7; r++)
            {
                calls = 0; var sw = Stopwatch.StartNew();
                w = GeometryFinder.FindWindows(window, t => { calls++; return f(t); }, RelationalOperator.GreaterThan, 6793000.0, o);
                if (r >= 2) times.Add(sw.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            if (name == "warm-up") continue;
            Console.WriteLine($"{c.Name,-14} {name,-14} {times[2],8:F1} ms  {calls} reads  {w.Count} windows  first {w[0].StartDate}");
        }
    }
}
