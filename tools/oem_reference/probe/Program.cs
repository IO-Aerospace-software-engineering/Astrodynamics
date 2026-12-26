// The measurements of the OEM: how well a trajectory is read between two lines of a document that Spacecraft.ToOem wrote,
// whatever the step and the interpolation, and what a document of seven days with a covariance per state weighs.
//   dotnet run -c Release --project tools/oem_reference/probe -- accuracy <kernels> <output directory>
//   dotnet run -c Release --project tools/oem_reference/probe -- size <kernels>

using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using IO.Astrodynamics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Matrix = IO.Astrodynamics.Math.Matrix;
using Vector3 = IO.Astrodynamics.Math.Vector3;
using Window = IO.Astrodynamics.TimeSystem.Window;

const string DateFormat = "yyyy-MM-ddTHH:mm:ss.fffffff";
string kernels = args[1];
SpiceApi.Instance.LoadKernels(new DirectoryInfo(kernels));
var start = Time.Parse("2024-06-01T00:00:00Z");

if (args[0] == "accuracy")
{
    Accuracy(args[2]);
}
else
{
    Size();
}

return;

// Three orbits about an Earth with EGM2008 10x10, the Moon and the Sun, and drag in low orbit: LEO (400 km), GEO, HEO
// (e = 0.74). The plan has a burn between two states of the grid, a second one 130 s later and a third on a state of the grid.
(Spacecraft, PropagationSolution) Propagate(string orbit, double days, bool covariance)
{
    var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, start, new GeopotentialModelParameters(Path.Combine(kernels, "EGM2008_to70_TideFree"), 10));
    var (a, e, i) = orbit switch { "LEO" => (6778e3, 0.001, 0.9), "GEO" => (42164e3, 0.001, 0.001), _ => (26600e3, 0.74, 1.1) };
    var initial = new KeplerianElements(a, e, i, 0.3, 4.7, 0.2, earth, start, Frame.ICRF).ToStateVector();
    if (covariance)
    {
        double[] sigmas = [50, 200, 50, 0.2, 0.05, 0.05];
        var rtn = new double[6, 6];
        for (int k = 0; k < 6; k++)
        {
            rtn[k, k] = sigmas[k] * sigmas[k];
        }

        initial = new StateVector(initial.Position, initial.Velocity, earth, start, Frame.ICRF, initial.RotateCovarianceFromRtn(new Matrix(rtn)));
    }

    var spacecraft = new Spacecraft(-1001, "SAT", 500, initial);
    var tank = spacecraft.AddFuelTank(new FuelTank("Tank", 300, 200));
    spacecraft.AddEngine(new Engine("Engine", 300, 50, tank));
    spacecraft.SetManeuvers(
        new DeltaVManeuver(start.AddSeconds(20000.3712345), new Vector3(0, 3, 0), DeltaVAxes.Rtn),
        new DeltaVManeuver(start.AddSeconds(20130.77), new Vector3(0, 0, 2), DeltaVAxes.Rtn),
        new DeltaVManeuver(start.AddSeconds(50000), new Vector3(0, -3, 0), DeltaVAxes.Rtn));
    return (spacecraft, spacecraft.Propagate(new Window(start, start.AddDays(days)), new PropagationOptions
    {
        Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 },
        ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody],
        AtmosphericDrag = orbit == "LEO"
    }));
}

// The document of each orbit, frame and step, one block between two burns, and the worst distance to the solution at the
// middle of every interval of every block. The documents and the states of the solution there are kept for orekit_read.py.
void Accuracy(string output)
{
    Directory.CreateDirectory(output);
    Console.WriteLine("worst position error at the middle of two lines (m); states per block");
    Console.WriteLine("orbit frame    step   LAGRANGE 7   HERMITE 7   HERMITE on 8 states   GetStateVector   blocks");
    foreach (var (orbit, steps) in new[] { ("LEO", new[] { 30, 60, 120, 180, 300 }), ("GEO", [60, 300, 600, 900]), ("HEO", [30, 60, 120, 300]) })
    {
        // A covariance on one of them, for the covariances that orekit_read.py reads
        var (spacecraft, solution) = Propagate(orbit, 1, orbit == "GEO");
        foreach (string frame in orbit == "LEO" ? new[] { "ICRF", "EME2000", "ITRF" } : ["ICRF"])
        {
            StateVector InFrame(StateVector state) => frame == "ITRF" ? state.ToFrame(Frame.ITRF93).ToStateVector() : state;
            foreach (int step in steps)
            {
                string name = Path.Combine(output, $"{orbit}_{frame}_{step:000}");
                var written = spacecraft.ToOem(new Window(start, start.AddDays(1)), TimeSpan.FromSeconds(step), new OemExportOptions { ReferenceFrame = Enum.Parse<CcsdsReferenceFrame>(frame) });
                written.Save(name + ".oem", new CcsdsWriteOptions { Format = CcsdsFormat.Kvn });
                written.Save(name + ".xml", new CcsdsWriteOptions { WrapInNdmContainer = false });
                var oem = Oem.Load(name + ".oem");
                var worst = new double[4];
                var reference = new StringBuilder();
                for (int b = 0; b < oem.Segments.Count; b++)
                {
                    var block = oem.Segments[b].ToStateVectors();
                    var nodes = block.Select(s => new Node((s.Epoch - block[0].Epoch).TotalSeconds, s.Position, s.Velocity)).ToArray();
                    for (int k = 0; k + 1 < nodes.Length; k++)
                    {
                        var middle = block[k].Epoch.AddSeconds((nodes[k + 1].T - nodes[k].T) / 2);
                        double t = (middle - block[0].Epoch).TotalSeconds;
                        var state = solution.GetStateVector(middle);
                        var expected = InFrame(state);
                        worst[0] = System.Math.Max(worst[0], (Interpolate(nodes, t, 8, false) - expected.Position).Magnitude());
                        worst[1] = System.Math.Max(worst[1], (Interpolate(nodes, t, 4, true) - expected.Position).Magnitude());
                        worst[2] = System.Math.Max(worst[2], (Interpolate(nodes, t, 8, true) - expected.Position).Magnitude());
                        worst[3] = System.Math.Max(worst[3], (oem.GetStateVector(middle).Position - expected.Position).Magnitude());
                        reference.Append($"{b} {middle.ToUtc().DateTime.ToString(DateFormat)} {Line(expected)}\n");
                    }
                }

                File.WriteAllText(name + ".ref", reference.ToString());
                Console.WriteLine($"{orbit}   {frame,-7}  {step,4}   {worst[0],10:E2}   {worst[1],9:E2}   {worst[2],19:E2}   {worst[3],15:E2}   {string.Join("/", oem.Segments.Select(b => b.States.Count))}");
            }
        }
    }
}

// Position by Lagrange's polynomial of the positions of n states, or by Hermite's of their positions and velocities
static Vector3 Interpolate(Node[] nodes, double t, int n, bool hermite)
{
    n = System.Math.Min(n, nodes.Length);
    int first = System.Math.Clamp(Array.FindLastIndex(nodes, x => x.T <= t) - n / 2 + 1, 0, nodes.Length - n);
    var used = nodes.AsSpan(first, n);
    var position = new Vector3(0, 0, 0);
    for (int i = 0; i < n; i++)
    {
        double basis = 1.0, slope = 0.0;
        for (int k = 0; k < n; k++)
        {
            if (k != i)
            {
                basis *= (t - used[k].T) / (used[i].T - used[k].T);
                slope += 1.0 / (used[i].T - used[k].T);
            }
        }

        double dt = t - used[i].T;
        position += hermite
            ? used[i].Position * ((1.0 - 2.0 * dt * slope) * basis * basis) + used[i].Velocity * (dt * basis * basis)
            : used[i].Position * basis;
    }

    return position;
}

// Seven days of a LEO every 60 s with a covariance per state in RTN: the time and the size in both forms
void Size()
{
    var clock = Stopwatch.StartNew();
    var (spacecraft, _) = Propagate("LEO", 7, true);
    Console.WriteLine($"propagation of 7 days with its covariance: {clock.ElapsedMilliseconds} ms");
    var window = new Window(start, start.AddDays(7));
    var step = TimeSpan.FromSeconds(60);
    long before = GC.GetTotalMemory(true);
    clock.Restart();
    var oem = spacecraft.ToOem(window, step);
    Console.WriteLine($"ToOem, {oem.Segments.Sum(s => s.States.Count)} states: {clock.ElapsedMilliseconds} ms, {(GC.GetTotalMemory(true) - before) / 1e6:F0} MB in memory");
    string alone = spacecraft.ToOem(window, step, new OemExportOptions { IncludeCovariance = false }).ToKvn();
    foreach (var (form, write) in new (string, Func<string>)[] { ("KVN", () => oem.ToKvn()), ("XML", () => oem.ToXml()) })
    {
        clock.Restart();
        string text = write();
        long written = clock.ElapsedMilliseconds;
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Optimal, true))
        {
            gzip.Write(Encoding.ASCII.GetBytes(text));
        }

        clock.Restart();
        GC.KeepAlive(Oem.Parse(text));
        Console.WriteLine($"{form}: {text.Length / 1e6:F1} MB, {packed.Length / 1e6:F1} MB with gzip; written in {written} ms, read in {clock.ElapsedMilliseconds} ms");
    }

    Console.WriteLine($"KVN without covariance: {alone.Length / 1e6:F1} MB");
}

static string Line(StateVector s) =>
    string.Join(' ', new[] { s.Position.X, s.Position.Y, s.Position.Z, s.Velocity.X, s.Velocity.Y, s.Velocity.Z }.Select(v => v.ToString("R")));

internal readonly record struct Node(double T, Vector3 Position, Vector3 Velocity);
