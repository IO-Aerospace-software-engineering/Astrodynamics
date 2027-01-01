// The library against the measured orbit of Sentinel-1 (README.md of this directory).
//
//   marks <kernels> <finals2000A.all> <space weather> <dir>    each hour of each week from its own measured state: a maneuver that the
//                                                              files do not mark would show there; writes <dir>/marks.txt
//   run   <kernels> <finals2000A.all> <space weather> <dir>    the propagations of 7 days, one file of errors a week and a case in
//                                                              <dir>/errors, <dir>/factors.txt, and what Orekit reads: <dir>/measured, <dir>/bodies
//   table <kernels> <finals2000A.all> <space weather> <dir>    the same weeks with the space weather day by day of SpaceWeatherTable: known up to
//                                                              the day before the start ("table"), and two days later ("table48")
//   kernel <kernels> <finals2000A.all> <space weather> <dir>   one week out of six with the observed space weather and the GM of the Earth that
//                                                              the library had before 14.0.0 ("kernel"), against "observed"
//   notides <kernels> <finals2000A.all> <space weather> <dir>  the same weeks without the tides of the Earth nor relativity ("notides")
using System.Globalization;
using IO.Astrodynamics;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.TimeSystem;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var root = args[4];
SpiceApi.Instance.LoadKernels(new DirectoryInfo(args[1]));
Configuration.Instance.SetEarthOrientationParameters(IersEarthOrientationParameters.Load(args[2]));
var weather = Weather.Read(args[3]);
// The GM of gm_de440.tpc, a TDB value, taken as it is with TT seconds: what the library did before 14.0.0
var earth = args[0] == "kernel"
    ? new CelestialBody(399, gravitationalParameter: new GravitationalParameter(3.98600435507e14, TimeScale.TT))
    : new CelestialBody(399);
var moon = new CelestialBody(301);
var sun = new CelestialBody(10);
int nextId = -1000;

// The mass and the coefficients that OKAPI:Orbits publishes for Sentinel-1B
const double mass = 2151.964, area = 6.2, cd = 2.2, cr = 1.3;
var weeks = File.ReadAllLines(Path.Combine(root, "weeks.txt")).Select(l => l.Split(' '))
    .Select(q => new Week(q[0], Date(q[1]), Date(q[2]))).ToArray();
foreach (var directory in new[] { "errors", "measured", "bodies" }) Directory.CreateDirectory(Path.Combine(root, directory));
var parallel = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount };

if (args[0] == "marks")
{
    var lines = new string[weeks.Length];
    Parallel.For(0, weeks.Length, parallel, i =>
    {
        var measured = Measured(weeks[i]).Where((_, k) => k % 6 == 0).ToArray();
        var worst = (Error: 0.0, Epoch: default(DateTime));
        for (int k = 0; k + 1 < measured.Length; k++)
        {
            var (_, state) = measured[k];
            var (epoch, next) = measured[k + 1];
            var solution = Propagate(state, next.Epoch, weather.Observed(), cd, 1e-9, 50);
            var error = Rtn(solution.GetStateVector(next.Epoch), next);
            var norm = System.Math.Sqrt(error.R * error.R + error.T * error.T + error.N * error.N);
            if (norm > worst.Error) worst = (norm, epoch);
        }

        lines[i] = $"{weeks[i].Name} largest error of an hour {worst.Error:F2} m at {worst.Epoch:s}";
    });
    File.WriteAllLines(Path.Combine(root, "marks.txt"), lines);
    return;
}

// The library's table: measured up to a day, then its rule. The state is propagated at once, or two days after its date.
if (args[0] == "table")
{
    var table = weather.Table();
    Parallel.ForEach(weeks, parallel, week =>
    {
        var measured = Measured(week);
        foreach (var (name, days) in new[] { ("table", -1), ("table48", 1) })
            Errors(week, name, measured, new Nrlmsise00Model(table.KnownUntil(DateOnly.FromDateTime(week.Start).AddDays(days))), cd);
    });
    return;
}

if (args[0] == "kernel")
{
    Parallel.ForEach(weeks.Where((_, i) => i % 6 == 0), parallel, week => Errors(week, "kernel", Measured(week), weather.Observed(), cd));
    return;
}

if (args[0] == "notides")
{
    Parallel.ForEach(weeks.Where((_, i) => i % 6 == 0), parallel, week => Errors(week, "notides", Measured(week), weather.Observed(), cd));
    return;
}

// The drag that fits a week, as a factor of the usual one: the least squares of the along-track error, linear in the drag
var factors = new double[weeks.Length];
Parallel.For(0, weeks.Length, parallel, i =>
{
    var measured = Measured(weeks[i]);
    WriteForOrekit(weeks[i], measured);
    var observed = Errors(weeks[i], "observed", measured, weather.Observed(), cd);
    var none = Errors(weeks[i], "nodrag", measured, null, 0.0);
    Errors(weeks[i], "nominal", measured, new Nrlmsise00Model(), cd);
    Errors(weeks[i], "departure", measured, weather.KnownOn(weeks[i].Start), cd);
    double product = 0.0, square = 0.0;
    for (int k = 0; k < observed.Length; k++)
    {
        var drag = observed[k].T - none[k].T;
        product += none[k].T * drag;
        square += drag * drag;
    }

    factors[i] = -product / square;
});
File.WriteAllLines(Path.Combine(root, "factors.txt"), weeks.Select((w, i) => $"{w.Name} {factors[i]:F3}"));

// The drag of the quiet week before, of the same satellite, and the space weather known at the start: a forecast
Parallel.For(0, weeks.Length, parallel, i =>
{
    if (i > 0 && weeks[i - 1].Satellite == weeks[i].Satellite)
        Errors(weeks[i], "tuned", Measured(weeks[i]), weather.KnownOn(weeks[i].Start), cd * factors[i - 1]);
});

(double R, double T, double N)[] Errors(Week week, string name, (DateTime Epoch, StateVector State)[] measured, IAtmosphericModel atmosphere, double drag)
{
    var solution = Propagate(measured[0].State, measured[^1].State.Epoch, atmosphere, drag, 1e-10, 70);
    var errors = measured.Select(m => Rtn(solution.GetStateVector(m.State.Epoch), m.State)).ToArray();
    File.WriteAllLines(Path.Combine(root, "errors", $"{week.Name}_{name}.txt"),
        errors.Select((e, k) => $"{(measured[k].Epoch - week.Start).TotalDays:F5} {e.R:F3} {e.T:F3} {e.N:F3}"));
    return errors;
}

PropagationSolution Propagate(StateVector start, Time end, IAtmosphericModel atmosphere, double drag, double tolerance, int degree)
{
    var spacecraft = new Spacecraft(Interlocked.Decrement(ref nextId), "SENTINEL-1", mass, start, sectionalArea: area, dragCoefficient: drag,
        solarRadiationCoefficient: cr);
    return spacecraft.Propagate(new Window(start.Epoch, end), new PropagationOptions
    {
        Integrator = new RK78IntegratorOptions { AbsoluteTolerance = tolerance, RelativeTolerance = tolerance },
        Geopotential = args[0] == "notides" ? GeopotentialModelParameters.Egm2008(degree).WithoutTides() : GeopotentialModelParameters.Egm2008(degree),
        RelativisticCorrection = args[0] != "notides",
        ThirdBodies = [moon, sun],
        SolarRadiationPressure = true,
        AtmosphericDrag = atmosphere != null,
        Atmosphere = atmosphere,
        CovariancePropagation = CovariancePropagationOptions.None
    });
}

void WriteForOrekit(Week week, (DateTime Epoch, StateVector State)[] measured)
{
    static string Line(DateTime epoch, StateVector s) =>
        $"{epoch:yyyy-MM-ddTHH:mm:ss.fff} {s.Position.X:R} {s.Position.Y:R} {s.Position.Z:R} {s.Velocity.X:R} {s.Velocity.Y:R} {s.Velocity.Z:R}";

    File.WriteAllLines(Path.Combine(root, "measured", $"{week.Name}.txt"), measured.Select(m => Line(m.Epoch, m.State)));
    foreach (var (name, body) in new[] { ("sun", sun), ("moon", moon) })
    {
        var lines = Enumerable.Range(-2, 350).Select(k => week.Start.AddMinutes(30 * k))
            .Select(t => Line(t, body.GetEphemeris(new Time(t, TimeScale.UTC), earth, Frame.ICRF).ToStateVector()));
        File.WriteAllLines(Path.Combine(root, "bodies", $"{week.Name}_{name}.txt"), lines.Prepend($"{body.GM:R}"));
    }
}

// The measured states of a week, turned from the ITRF to the GCRF
(DateTime Epoch, StateVector State)[] Measured(Week week)
{
    var states = new List<(DateTime, StateVector)>();
    for (var day = week.Start.Date; day <= week.End; day = day.AddDays(1))
    {
        foreach (var line in File.ReadLines(Path.Combine(root, "days", $"{week.Satellite}_{day:yyyy-MM-dd}.txt")).Where(l => l.Length > 0 && l[0] != '#'))
        {
            var q = line.Split(' ');
            var epoch = Date(q[0]);
            if (epoch < week.Start || epoch > week.End) continue;
            var x = q[1..7].Select(double.Parse).ToArray();
            states.Add((epoch, new StateVector(new Vector3(x[0], x[1], x[2]), new Vector3(x[3], x[4], x[5]), earth, new Time(epoch, TimeScale.UTC),
                earth.Frame).ToFrame(Frame.ICRF)));
        }
    }

    return states.ToArray();
}

static DateTime Date(string text) => DateTime.Parse(text, CultureInfo.InvariantCulture);

static (double R, double T, double N) Rtn(StateVector computed, StateVector measured)
{
    var r = measured.Position.Normalize();
    var n = measured.Position.Cross(measured.Velocity).Normalize();
    var t = n.Cross(r);
    var d = computed.Position - measured.Position;
    return (d.Dot(r), d.Dot(t), d.Dot(n));
}

internal sealed record Week(string Satellite, DateTime Start, DateTime End)
{
    public string Name => $"{Satellite}_{Start:yyyy-MM-dd}";
}

/// <summary>The observed space weather of each day (CelesTrak's SW-All.txt: GFZ's Ap, the F10.7 of Penticton).</summary>
internal sealed class Weather
{
    private readonly Dictionary<DateTime, (double Flux, double Centred, double Last, double Ap)> _days = [];

    public static Weather Read(string path)
    {
        var weather = new Weather();
        bool observed = false;
        foreach (var line in File.ReadLines(path))
        {
            if (line.StartsWith("BEGIN OBSERVED", StringComparison.Ordinal)) observed = true;
            else if (line.StartsWith("END OBSERVED", StringComparison.Ordinal)) break;
            else if (observed)
            {
                double Field(int start, int length) => double.Parse(line.AsSpan(start, System.Math.Min(length, line.Length - start)));
                weather._days[new DateTime((int)Field(0, 4), (int)Field(4, 3), (int)Field(7, 3))] = (Field(113, 6), Field(119, 6), Field(125, 6), Field(79, 4));
            }
        }

        return weather;
    }

    /// <summary>What was known at the start: the values of the day before, the mean flux that of the 81 days that end there, held fixed.</summary>
    public Nrlmsise00Model KnownOn(DateTime start)
    {
        var day = _days[start.Date.AddDays(-1)];
        return Model(day.Flux, day.Last, day.Ap);
    }

    /// <summary>The library's table of these days.</summary>
    public SpaceWeatherTable Table() => new(_days.OrderBy(d => d.Key).Select(d => new SpaceWeatherDay(DateOnly.FromDateTime(d.Key), d.Value.Flux, d.Value.Ap)));

    /// <summary>What was observed, day by day: the flux of the day before, the mean flux centred on the day, the Ap of the day.</summary>
    public IAtmosphericModel Observed() => new Daily(this);

    private static Nrlmsise00Model Model(double flux, double mean, double ap) => new(new SpaceWeather { F107 = flux, F107A = mean, Ap = ap, ApArray = ApArray.Default });

    private sealed class Daily(Weather weather) : IAtmosphericModel
    {
        private readonly Dictionary<DateTime, Nrlmsise00Model> _models = [];

        private Nrlmsise00Model On(IAtmosphericContext context)
        {
            var day = context.Epoch!.Value.ToUtc().DateTime.Date;
            if (!_models.TryGetValue(day, out var model))
            {
                var today = weather._days[day];
                _models[day] = model = Model(weather._days[day.AddDays(-1)].Flux, today.Centred, today.Ap);
            }

            return model;
        }

        public Atmosphere GetAtmosphere(IAtmosphericContext context) => On(context).GetAtmosphere(context);
        public double GetTemperature(IAtmosphericContext context) => On(context).GetTemperature(context);
        public double GetPressure(IAtmosphericContext context) => On(context).GetPressure(context);
        public double GetDensity(IAtmosphericContext context) => On(context).GetDensity(context);
    }
}
