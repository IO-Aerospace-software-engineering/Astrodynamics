// The measurements behind the design of the OEM: how well a trajectory is read between two lines of the document, whatever
// the step and the interpolation, and what a document of seven days with a covariance per state weighs.
//   dotnet run -c Release --project tools/oem_reference/probe -- accuracy <kernels> <output directory>
//   dotnet run -c Release --project tools/oem_reference/probe -- size <kernels>

using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using IO.Astrodynamics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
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
PropagationSolution Propagate(string orbit, double days, bool covariance)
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
    return spacecraft.Propagate(new Window(start, start.AddDays(days)), new PropagationOptions
    {
        Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 },
        ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody],
        AtmosphericDrag = orbit == "LEO"
    });
}

// The document of each orbit, frame and step, one block between two burns, and the worst distance to the solution at the
// middle of every interval of every block. The documents and the states of the solution there are kept for orekit_read.py.
void Accuracy(string output)
{
    Directory.CreateDirectory(output);
    Console.WriteLine("worst position error at the middle of two lines (m); states per block");
    Console.WriteLine("orbit frame  step   LAGRANGE 7   HERMITE 7   HERMITE on 8 states   blocks");
    foreach (var (orbit, steps) in new[] { ("LEO", new[] { 30, 60, 120, 180, 300 }), ("GEO", [60, 300, 600, 900]), ("HEO", [30, 60, 120, 300]) })
    {
        var solution = Propagate(orbit, 1, false);
        var trajectory = new SolutionTrajectory(solution);
        foreach (string frame in orbit == "LEO" ? new[] { "ICRF", "ITRF" } : ["ICRF"])
        {
            StateVector InFrame(StateVector state) => frame == "ICRF" ? state : state.ToFrame(Frame.ITRF93).ToStateVector();
            foreach (int step in steps)
            {
                var blocks = trajectory.KernelArcs(new Window(start, start.AddDays(1)), TimeSpan.FromSeconds(step)).Select(b => b.Select(InFrame).ToArray()).ToArray();
                var worst = new double[3];
                var document = new StringBuilder("CCSDS_OEM_VERS = 3.0\nCREATION_DATE = 2024-06-01T00:00:00\nORIGINATOR = TEST\n");
                var reference = new StringBuilder();
                for (int b = 0; b < blocks.Length; b++)
                {
                    var block = blocks[b];
                    var utc = block.Select(s => s.Epoch.ToUtc()).ToArray();
                    var nodes = block.Select(s => new Node((s.Epoch.ToTai() - block[0].Epoch.ToTai()).TotalSeconds, s.Position, s.Velocity)).ToArray();
                    document.Append($"META_START\nOBJECT_NAME = SAT\nOBJECT_ID = 2024-001A\nCENTER_NAME = EARTH\nREF_FRAME = {(frame == "ICRF" ? "ICRF" : "ITRF2000")}\nTIME_SYSTEM = UTC\n");
                    document.Append($"START_TIME = {utc[0].DateTime.ToString(DateFormat)}\nSTOP_TIME = {utc[^1].DateTime.ToString(DateFormat)}\nINTERPOLATION = HERMITE\nINTERPOLATION_DEGREE = 7\nMETA_STOP\n");
                    for (int k = 0; k < block.Length; k++)
                    {
                        document.Append($"{utc[k].DateTime.ToString(DateFormat)} {Line(block[k], 1e-3)}\n");
                    }

                    for (int k = 0; k + 1 < block.Length; k++)
                    {
                        var middle = utc[k].AddSeconds((nodes[k + 1].T - nodes[k].T) / 2);
                        double t = (middle.ToTai() - block[0].Epoch.ToTai()).TotalSeconds;
                        var expected = InFrame(solution.GetStateVector(middle));
                        worst[0] = System.Math.Max(worst[0], (Interpolate(nodes, t, 8, false) - expected.Position).Magnitude());
                        worst[1] = System.Math.Max(worst[1], (Interpolate(nodes, t, 4, true) - expected.Position).Magnitude());
                        worst[2] = System.Math.Max(worst[2], (Interpolate(nodes, t, 8, true) - expected.Position).Magnitude());
                        reference.Append($"{b} {middle.DateTime.ToString(DateFormat)} {Line(expected, 1.0)}\n");
                    }
                }

                string name = Path.Combine(output, $"{orbit}_{frame}_{step:000}");
                File.WriteAllText(name + ".oem", document.ToString());
                File.WriteAllText(name + ".ref", reference.ToString());
                Console.WriteLine($"{orbit}   {frame}  {step,4}   {worst[0],10:E2}   {worst[1],9:E2}   {worst[2],19:E2}   {string.Join("/", blocks.Select(b => b.Length))}");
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

// Seven days of a LEO every 60 s with a covariance per state in RTN: time, size in both forms, the digits of the numbers
void Size()
{
    var clock = Stopwatch.StartNew();
    var solution = Propagate("LEO", 7, true);
    Console.WriteLine($"propagation of 7 days with its covariance: {clock.ElapsedMilliseconds} ms");
    clock.Restart();
    var states = solution.Sample(new Window(start, start.AddDays(7)), TimeSpan.FromSeconds(60));
    Console.WriteLine($"{states.Count} states with their covariance: {clock.ElapsedMilliseconds} ms");
    clock.Restart();
    var covariances = states.Select(s => s.RotateCovarianceToRtn(s.Covariance.Value)).ToArray();
    Console.WriteLine($"covariances turned to RTN: {clock.ElapsedMilliseconds} ms");

    clock.Restart();
    var text = new StringBuilder();
    foreach (var state in states)
    {
        text.Append($"{state.Epoch.ToUtc().DateTime.ToString(DateFormat)} {Line(state, 1e-3)}\n");
    }

    int withoutCovariance = text.Length;
    for (int s = 0; s < states.Count; s++)
    {
        text.Append($"EPOCH = {states[s].Epoch.ToUtc().DateTime.ToString(DateFormat)}\nCOV_REF_FRAME = RTN\n");
        for (int i = 0; i < 6; i++)
        {
            text.Append(string.Join(' ', Enumerable.Range(0, i + 1).Select(j => (covariances[s][i, j] * 1e-6).ToString("R")))).Append('\n');
        }
    }

    Console.WriteLine($"KVN: {withoutCovariance / 1e6:F2} MB without covariance, {text.Length / 1e6:F2} MB with, {clock.ElapsedMilliseconds} ms");
    using (var packed = new MemoryStream())
    {
        using (var gzip = new GZipStream(packed, CompressionLevel.Optimal, true))
        {
            gzip.Write(Encoding.ASCII.GetBytes(text.ToString()));
        }

        Console.WriteLine($"KVN with covariance, gzip: {packed.Length / 1e6:F2} MB");
    }

    long before = GC.GetTotalMemory(true);
    clock.Restart();
    string[] names = ["X", "Y", "Z", "X_DOT", "Y_DOT", "Z_DOT"];
    var data = new XElement("data");
    foreach (var state in states)
    {
        var values = Line(state, 1e-3).Split(' ');
        data.Add(new XElement("stateVector", new XElement("EPOCH", state.Epoch.ToUtc().DateTime.ToString(DateFormat)), names.Select((n, i) => new XElement(n, values[i]))));
    }

    for (int s = 0; s < states.Count; s++)
    {
        var matrix = new XElement("covarianceMatrix", new XElement("EPOCH", states[s].Epoch.ToUtc().DateTime.ToString(DateFormat)), new XElement("COV_REF_FRAME", "RTN"));
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j <= i; j++)
            {
                matrix.Add(new XElement($"C{names[i]}_{names[j]}", (covariances[s][i, j] * 1e-6).ToString("R")));
            }
        }

        data.Add(matrix);
    }

    int xml = data.ToString().Length;
    long elapsed = clock.ElapsedMilliseconds;
    Console.WriteLine($"XML with covariance: {xml / 1e6:F1} MB, {elapsed} ms, its tree in memory {(GC.GetTotalMemory(true) - before) / 1e6:F0} MB");
    GC.KeepAlive(data);

    // The standard allows 16 digits; the shortest form that gives a double back can have 17
    var coordinates = states.SelectMany(s => new[] { s.Position.X, s.Position.Y, s.Position.Z }).ToArray();
    var long17 = coordinates.Where(c => (c / 1e3).ToString("R").Count(char.IsDigit) > 16).ToArray();
    Console.WriteLine($"coordinates of 17 digits: {long17.Length} of {coordinates.Length}; written with 16, worst error {long17.Max(c => System.Math.Abs(double.Parse((c / 1e3).ToString("G16")) * 1e3 - c)):E1} m");
}

static string Line(StateVector s, double scale) =>
    string.Join(' ', new[] { s.Position.X, s.Position.Y, s.Position.Z, s.Velocity.X, s.Velocity.Y, s.Velocity.Z }.Select(v => (v * scale).ToString("R")));

internal readonly record struct Node(double T, Vector3 Position, Vector3 Velocity);
