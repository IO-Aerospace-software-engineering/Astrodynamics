// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators.Variational;

/// <summary>
/// Probe of the design of #904 (not a test of the implementation): the steps, the time and the accuracy of RK7(8) under
/// the error norms of the design, on the cases of #904, of #389 and on geocentric references. Run on demand:
/// <c>IO_ASTRODYNAMICS_PROBE_904=1</c>, the lines also appended to the file <c>IO_ASTRODYNAMICS_PROBE_904_OUT</c> names.
/// </summary>
/// <remarks>
/// <para>
/// Against the library of the branch, every run takes the norms of main (S0, Y0). With the prototype of the design
/// applied (<c>tools/design_904/error-norm-prototype.patch</c>), the probe selects each norm through the internal
/// <c>ErrorNormPrototype</c> of the library, read by reflection, and reads its counters of the component that drove each
/// accepted step.
/// </para>
/// <para>
/// References: the same physical orbit propagated about the body it orbits (the Earth, the Moon for the lunar orbit) at
/// 1e-13 with the norms of main, its resolution read against 1e-14; for the GMAT conformance cases, GMAT R2026a's
/// reports too (<c>Data/GmatConformancePropagators</c>). Φ is the same whatever the origin of the propagation: the
/// origin's motion does not depend on the initial state.
/// </para>
/// </remarks>
public class ErrorNormProbeTests
{
    private readonly ITestOutputHelper _output;

    public ErrorNormProbeTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static bool Enabled => Environment.GetEnvironmentVariable("IO_ASTRODYNAMICS_PROBE_904") == "1";

    private static readonly Type Prototype = typeof(Spacecraft).Assembly.GetType(
        "IO.Astrodynamics.Propagator.Integrators.ErrorNormPrototype");

    private static readonly double[] Tolerances = { 1e-9, 1e-10, 1e-11, 1e-12 };

    private static IEnumerable<string> Filter(string variable, IEnumerable<string> all)
    {
        var only = Environment.GetEnvironmentVariable(variable);
        return string.IsNullOrEmpty(only) ? all : all.Where(x => only.Split(',').Contains(x));
    }

    // The norms of an option-off run (the state only) and of an option-on run (the state, Y)
    private static readonly string[] OffNorms = { "S0", "S1", "S2", "S3", "S4" };

    private static readonly (string State, string Y)[] OnNorms =
    {
        ("S0", "Y0"), ("S0", "Y1"), ("S0", "Y2"), ("S0", "Y3"), ("S1", "Y2"), ("S2", "Y2"), ("S2", "Y3"), ("S3", "Y2"),
        ("S4", "Y2")
    };

    private static void SetNorms(string state, string y)
    {
        if (Prototype == null)
        {
            if (state != "S0" || y != "Y0") throw new InvalidOperationException("The prototype is not applied");
            return;
        }

        Prototype.GetField("State", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, state);
        Prototype.GetField("Y", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, y);
        Prototype.GetMethod("Reset", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
    }

    private static string Drivers(int columns)
    {
        if (Prototype == null) return "-";
        var state = (long[])Prototype.GetField("StateDrivers", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var y = (long[])Prototype.GetField("YDrivers", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        string[] names = { "x", "y", "z", "vx", "vy", "vz" };
        string[] rows = { "x", "y", "z", "vx", "vy", "vz" };
        string[] cols = { "x", "y", "z", "vx", "vy", "vz", "p1", "p2" };
        var parts = new List<(string, long)>();
        for (int i = 0; i < 6; i++)
            if (state[i] > 0) parts.Add((names[i], state[i]));
        for (int i = 0; i < y.Length; i++)
            if (y[i] > 0) parts.Add(($"Phi_{rows[i / columns]},{cols[i % columns]}", y[i]));
        return string.Join(" ", parts.OrderByDescending(p => p.Item2).Take(3).Select(p => $"{p.Item1}:{p.Item2}"));
    }

    private void Write(string line)
    {
        _output.WriteLine(line);
        var path = Environment.GetEnvironmentVariable("IO_ASTRODYNAMICS_PROBE_904_OUT");
        if (!string.IsNullOrEmpty(path))
        {
            lock (Prototype ?? typeof(ErrorNormProbeTests))
            {
                File.AppendAllText(path, line + Environment.NewLine);
            }
        }
    }

    /// <summary>A case: its orbit, its window, its bodies and models, and the origin of the end state in the SSB.</summary>
    private sealed record Case(string Name, Func<StateVector> Orbit, Window Window, Func<CelestialItem[]> Bodies,
        int Origin, double Mass = 1000.0, double Area = 1.0, bool Drag = false, bool Srp = false,
        Action<Spacecraft> Plan = null, TimeSpan? OutputStep = null, TimeSpan? MaxStep = null);

    private static int _naif = -39040;

    private static TimeSystem.Time At(int year, int month, int day) =>
        new(new DateTime(year, month, day, 12, 0, 0), TimeScale.TDB);

    private static StateVector Equatorial(TimeSystem.Time epoch) =>
        new(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7700.0, 0.0), new CelestialBody(399), epoch,
            Frames.Frame.ICRF);

    private static StateVector Keplerian(TimeSystem.Time epoch, double inclination, double node, double perigee,
        double anomaly) =>
        new KeplerianElements(6778137.0, 0.001, inclination, node, perigee, anomaly, new CelestialBody(399), epoch,
            Frames.Frame.ICRF).ToStateVector();

    private static StateVector Lunar(TimeSystem.Time epoch, int about)
    {
        var moon = new CelestialBody(301);
        var selenocentric = new KeplerianElements(1837400.0, 0.001, 1.5, 0.3, 0.7, 1.1, moon, epoch, Frames.Frame.ICRF)
            .ToStateVector();
        return about == 301 ? selenocentric : selenocentric.RelativeTo(new CelestialBody(399), Aberration.None).ToStateVector();
    }

    private static StateVector Ssb(StateVector geocentric) =>
        geocentric.RelativeTo(Barycenters.SolarSystemBarycenter, Aberration.None).ToStateVector();

    private static CelestialItem[] EarthMoonSun() =>
        new CelestialItem[] { new CelestialBody(399), new CelestialBody(301), new CelestialBody(10) };

    private static Window Hour(TimeSystem.Time start) => new(start, start.AddSeconds(3600.0));

    // The planets of the ephemeris as third bodies besides the Earth, the Moon and the Sun: SSB mode and the propagation
    // about the Earth are then one dynamics, up to what the ephemeris holds beyond them (relativity, asteroids); with the
    // Earth, the Moon and the Sun alone, the Earth's motion about the Sun read from the ephemeris holds the planets that
    // the spacecraft does not feel, 0.78 m of the end state after an hour of the equatorial LEO (measured)
    private static CelestialItem[] Planets() =>
        new CelestialItem[]
        {
            new CelestialBody(399), new CelestialBody(301), new CelestialBody(10), new Barycenter(1), new Barycenter(2),
            new Barycenter(4), new Barycenter(5), new Barycenter(6), new Barycenter(7), new Barycenter(8),
            new Barycenter(9)
        };

    /// <summary>The cases of #904 and of #389, each in SSB mode (or about the Earth for the lunar orbit) and about the
    /// body it orbits, the latter its reference; with the Earth, the Moon and the Sun as bodies (-ems, the cases as
    /// filed, for the steps) and with the planets too (-pl, one dynamics in both modes, for the accuracy).</summary>
    private static IEnumerable<(Case Mode, Case Twin)> SsbCases()
    {
        foreach (var (suffix, bodies) in new (string, Func<CelestialItem[]>)[] { ("-ems", EarthMoonSun) })
        {
            foreach (var (name, date) in new[]
                     {
                         ("equatorial-0301", At(2024, 3, 1)), ("equatorial-0621", At(2024, 6, 21)),
                         ("equatorial-0921", At(2024, 9, 21))
                     })
            {
                yield return (new Case(name + suffix + "-ssb", () => Ssb(Equatorial(date)), Hour(date), bodies, 10),
                    new Case(name + suffix + "-geo", () => Equatorial(date), Hour(date), bodies, 399));
            }

            var march = At(2024, 3, 1);
            yield return (new Case("node0.9-0301" + suffix + "-ssb", () => Ssb(Keplerian(march, 0.9, 0.3, 0.0, 0.0)),
                    Hour(march), bodies, 10),
                new Case("node0.9-0301" + suffix + "-geo", () => Keplerian(march, 0.9, 0.3, 0.0, 0.0), Hour(march),
                    bodies, 399));
            yield return (new Case("leo544-0301" + suffix + "-ssb",
                    () => Ssb(Keplerian(march, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.3, 0.7, 1.1)), Hour(march),
                    bodies, 10),
                new Case("leo544-0301" + suffix + "-geo",
                    () => Keplerian(march, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.3, 0.7, 1.1), Hour(march), bodies,
                    399));
            yield return (new Case("lunar-0301" + suffix + "-earth", () => Lunar(march, 399), Hour(march), bodies, 399),
                new Case("lunar-0301" + suffix + "-moon", () => Lunar(march, 301), Hour(march), bodies, 301));
        }
    }

    private sealed record Run(PropagationSolution Solution, string Failure, double Seconds, string Drivers);

    private static Run Propagate(Case c, double tolerance, bool phi, bool inStepControl, double timeout = 300.0,
        int columns = 6, TimeSpan? fixedStep = null)
    {
        int id = Interlocked.Decrement(ref _naif);
        var spacecraft = new Spacecraft(id, "P904" + -id, c.Mass, c.Orbit(), 3.0 * c.Mass,
            new Clock("p904" + -id, 65536), sectionalArea: c.Area, solarRadiationCoefficient: 1.5);
        c.Plan?.Invoke(spacecraft);
        var integrator = new RK78IntegratorOptions { AbsoluteTolerance = tolerance, RelativeTolerance = tolerance };
        if (c.MaxStep.HasValue)
        {
            integrator = integrator with { MaxStep = c.MaxStep.Value };
        }

        if (fixedStep.HasValue)
        {
            integrator = new RK78IntegratorOptions { FixedStep = fixedStep.Value };
        }

        var options = new PropagationOptions
        {
            Integrator = integrator, OutputStep = c.OutputStep ?? TimeSpan.FromSeconds(600.0), ThirdBodies = c.Bodies(),
            AtmosphericDrag = c.Drag, SolarRadiationPressure = c.Srp,
            CovariancePropagation = phi
                ? new CovariancePropagationOptions
                {
                    Mode = CovariancePropagationMode.StateTransitionOnly, IncludeInStepControl = inStepControl
                }
                : CovariancePropagationOptions.None
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
        var watch = Stopwatch.StartNew();
        try
        {
            var solution = spacecraft.Propagate(c.Window, options, cts.Token);
            return new Run(solution, null, watch.Elapsed.TotalSeconds, Drivers(columns));
        }
        catch (OperationCanceledException)
        {
            return new Run(null, $"no end after {timeout} s", watch.Elapsed.TotalSeconds, Drivers(columns));
        }
        catch (InvalidOperationException e)
        {
            return new Run(null, e.Message, watch.Elapsed.TotalSeconds, Drivers(columns));
        }
    }

    private static int Steps(PropagationSolution s) => s.Segments.Sum(x => x.Steps.Count);

    // The end state relative to the body numbered origin, ICRF: the state of the solution, plus the position of its
    // origin relative to that body when they differ (in SSB coordinates the sum would round at 3e-5 m)
    private static (Vector3 Position, Vector3 Velocity) End(PropagationSolution solution, Case c, int origin)
    {
        var end = c.Window.EndDate;
        var (p, v) = solution.InterpolateAt(end);
        if (c.Origin == origin) return (p, v);
        var o = new CelestialBody(c.Origin).GetEphemeris(end, new CelestialBody(origin), Frames.Frame.ICRF,
            Aberration.None);
        return (p + o.Position, v + o.Velocity);
    }

    // The largest error of Φ against a reference, each block relative to the largest entry of the reference block
    private static string PhiError(Matrix phi, Matrix reference)
    {
        double Block(int r0, int c0)
        {
            double max = 0, err = 0;
            for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                max = System.Math.Max(max, System.Math.Abs(reference[r0 + i, c0 + j]));
                err = System.Math.Max(err, System.Math.Abs(phi[r0 + i, c0 + j] - reference[r0 + i, c0 + j]));
            }

            return err / max;
        }

        return string.Create(CultureInfo.InvariantCulture,
            $"{System.Math.Max(System.Math.Max(Block(0, 0), Block(0, 3)), System.Math.Max(Block(3, 0), Block(3, 3))):E2}");
    }

    // The end states of two solutions, relative to the origin of the second, and their Φ
    private static string Difference(PropagationSolution a, Case ca, PropagationSolution b, Case cb)
    {
        if (a == null || b == null) return "-";
        var (p, v) = End(a, ca, cb.Origin);
        var (q, w) = End(b, cb, cb.Origin);
        return $"{F((p - q).Magnitude())} m {F((v - w).Magnitude())} m/s Φ " +
               PhiError(a.GetStateTransitionMatrix(ca.Window.EndDate), b.GetStateTransitionMatrix(cb.Window.EndDate));
    }

    private static string F(double x) => x.ToString("E2", CultureInfo.InvariantCulture);

    private void Measure(Case c, double tolerance, string state, string y, bool on, Case referenceCase,
        PropagationSolution reference, bool phi)
    {
        SetNorms(state, y);
        var run = Propagate(c, tolerance, phi, on);
        SetNorms("S0", "Y0");
        string label = $"MEASURE|{c.Name}|{tolerance:E0}|{(on ? "on" : "off")}|{state}|{(on ? y : "-")}";
        if (run.Solution == null)
        {
            string failure = run.Failure.Replace('|', '/');
            Write($"{label}|FAILED|{run.Seconds:F2}|-|-|-|{run.Drivers}|{failure[..System.Math.Min(220, failure.Length)]}");
            return;
        }

        var (p, v) = End(run.Solution, c, referenceCase.Origin);
        var (q, w) = End(reference, referenceCase, referenceCase.Origin);
        string phiError = phi
            ? PhiError(run.Solution.GetStateTransitionMatrix(c.Window.EndDate),
                reference.GetStateTransitionMatrix(referenceCase.Window.EndDate))
            : "-";
        Write($"{label}|{Steps(run.Solution)}|{run.Seconds:F2}|{F((p - q).Magnitude())}|{F((v - w).Magnitude())}|" +
              $"{phiError}|{run.Drivers}|");
    }

    /// <summary>
    /// The cases of #904 and #389: every norm at 1e-9 to 1e-12, the option off and on, against the propagation about the
    /// body orbited at 1e-13.
    /// </summary>
    [Fact]
    public void Probe_SsbCases()
    {
        if (!Enabled) return;
        var names = Environment.GetEnvironmentVariable("P904_CASES");
        foreach (var (mode, twin) in SsbCases())
        {
            if (!string.IsNullOrEmpty(names) && !names.Split(',').Any(n => mode.Name.StartsWith(n))) continue;

            SetNorms("S0", "Y0");
            var reference = Propagate(twin, 1e-13, true, true, 900.0);
            var resolution = Propagate(twin, 1e-14, true, true, 900.0);
            Assert.NotNull(reference.Solution);
            Write($"REFERENCE|{twin.Name}|1e-13 option on|{Steps(reference.Solution)} steps|against 1e-14: " +
                  Difference(reference.Solution, twin, resolution.Solution, twin));

            // The reference of the mode: the same dynamics by fixed steps of 30 s, which no error norm controls, its
            // resolution read against 20 s; and its distance to the reference about the body orbited, which holds what
            // the ephemeris holds beyond the force model (measured 6.5 mm with the planets in both modes)
            var modeReference = Propagate(mode, 1e-13, true, false, 900.0, fixedStep: TimeSpan.FromSeconds(30.0));
            var modeResolution = Propagate(mode, 1e-13, true, false, 900.0, fixedStep: TimeSpan.FromSeconds(20.0));
            Assert.NotNull(modeReference.Solution);
            Write($"REFERENCE|{mode.Name}|fixed 30 s|{Steps(modeReference.Solution)} steps|against 20 s: " +
                  Difference(modeReference.Solution, mode, modeResolution.Solution, mode) + "|against " + twin.Name + ": " +
                  Difference(modeReference.Solution, mode, reference.Solution, twin));

            foreach (var c in new[] { mode, twin })
            {
                foreach (double tolerance in Tolerances)
                {
                    var (referenceCase, referenceSolution) = c == mode ? (mode, modeReference.Solution) : (twin, reference.Solution);
                    foreach (var state in Filter("P904_OFF", Prototype == null ? new[] { "S0" } : OffNorms))
                    {
                        Measure(c, tolerance, state, "Y0", false, referenceCase, referenceSolution, false);
                    }

                    foreach (var (state, y) in Prototype == null
                                 ? new[] { ("S0", "Y0") }
                                 : OnNorms.Where(n => Filter("P904_ON", new[] { n.State + n.Y }).Any()))
                    {
                        Measure(c, tolerance, state, y, true, referenceCase, referenceSolution, true);
                    }
                }
            }
        }
    }

    /// <summary>
    /// The mechanism of the floor without the option: the equatorial LEO of #904 in SSB mode at 1e-11 on the 1st and the
    /// 15th of each month of 2024, its steps against the z velocity of the Earth about the Sun (ICRF), the only
    /// heliocentric component of the spacecraft that comes near zero; the same with the option on, the norms of main,
    /// the block norm of Y, and the dominant-body magnitude of the state.
    /// </summary>
    [Fact]
    public void Probe_DateSweep()
    {
        if (!Enabled) return;
        double tolerance = double.Parse(Environment.GetEnvironmentVariable("P904_SWEEP_TOL") ?? "1e-11",
            CultureInfo.InvariantCulture);
        for (int month = 1; month <= 12; month++)
        {
            foreach (int day in new[] { 1, 15 })
            {
                var date = At(2024, month, day);
                var earth = new CelestialBody(399).GetEphemeris(date, new CelestialBody(10), Frames.Frame.ICRF,
                    Aberration.None);
                var c = new Case($"equatorial-{month:D2}{day:D2}-ems-ssb", () => Ssb(Equatorial(date)), Hour(date),
                    EarthMoonSun, 10);
                var line = new List<string>
                {
                    $"SWEEP|{c.Name}|{tolerance:E0}|Earth vz {earth.Velocity.Z:F1} m/s|vx {earth.Velocity.X:F0}|vy {earth.Velocity.Y:F0}"
                };
                foreach (var (state, y, on) in Prototype == null
                             ? new[] { ("S0", "Y0", false), ("S0", "Y0", true) }
                             : new[]
                             {
                                 ("S0", "Y0", false), ("S1", "Y0", false), ("S2", "Y0", false), ("S0", "Y0", true),
                                 ("S0", "Y2", true), ("S1", "Y2", true), ("S2", "Y2", true)
                             })
                {
                    SetNorms(state, y);
                    var run = Propagate(c, tolerance, on, on, 300.0);
                    SetNorms("S0", "Y0");
                    line.Add($"{(on ? "on" : "off")} {state}{(on ? y : "")} " +
                             (run.Solution == null ? "FAILED" : Steps(run.Solution).ToString(CultureInfo.InvariantCulture)) +
                             $" [{run.Drivers}]");
                }

                Write(string.Join("|", line));
            }
        }
    }

    /// <summary>
    /// The resolution of the references: the equatorial LEO of #904 on 2024-03-01 and 2024-06-21, in SSB mode and about the
    /// Earth, by fixed RK7(8) steps of 60 s down to 5 s, each end state against that of 5 s (no error norm involved).
    /// </summary>
    [Fact]
    public void Probe_FixedStepConvergence()
    {
        if (!Enabled) return;
        foreach (var date in new[] { At(2024, 3, 1), At(2024, 6, 21) })
        {
            foreach (var c in new[]
                     {
                         new Case($"equatorial-{date.DateTime:MMdd}-ems-ssb", () => Ssb(Equatorial(date)), Hour(date), EarthMoonSun, 10),
                         new Case($"equatorial-{date.DateTime:MMdd}-ems-geo", () => Equatorial(date), Hour(date), EarthMoonSun, 399)
                     })
            {
                var finest = Propagate(c, 1e-13, false, false, 900.0, fixedStep: TimeSpan.FromSeconds(5.0)).Solution;
                foreach (double step in new[] { 60.0, 40.0, 30.0, 24.0, 20.0, 15.0, 12.0, 10.0, 8.0, 6.0 })
                {
                    var run = Propagate(c, 1e-13, false, false, 900.0, fixedStep: TimeSpan.FromSeconds(step)).Solution;
                    var (p, v) = End(run, c, c.Origin);
                    var (q, w) = End(finest, c, c.Origin);
                    Write($"FIXED|{c.Name}|{step} s|{F((p - q).Magnitude())} m|{F((v - w).Magnitude())} m/s from 5 s");
                }
            }
        }
    }

    /// <summary>
    /// The noise of the positions SSB mode reads: the Earth relative to the Sun, and the Sun relative to the Earth for
    /// the propagation about the Earth, read from the kernels every second over 2 min; the residual of a least-squares
    /// polynomial of degree 8 in time (the motion over 2 min is far smoother), RMS and largest, per component.
    /// </summary>
    [Fact]
    public void Probe_EphemerisNoise()
    {
        if (!Enabled) return;
        foreach (var date in new[] { At(2024, 3, 1), At(2024, 6, 21) })
        {
            foreach (var (target, observer) in new[] { (399, 10), (10, 399), (301, 399), (399, 0) })
            {
                const int n = 121;
                var t = new double[n];
                var x = new double[3, n];
                var first = new CelestialBody(target is 0 or 10 or 399 or 301 ? target : target).GetEphemeris(date,
                    observer == 0 ? Barycenters.SolarSystemBarycenter : new CelestialBody(observer), Frames.Frame.ICRF,
                    Aberration.None).Position;
                for (int k = 0; k < n; k++)
                {
                    var epoch = date.AddSeconds(k);
                    var position = new CelestialBody(target).GetEphemeris(epoch,
                        observer == 0 ? Barycenters.SolarSystemBarycenter : new CelestialBody(observer), Frames.Frame.ICRF,
                        Aberration.None).Position;
                    t[k] = (k - 60) / 60.0;
                    x[0, k] = position.X - first.X;
                    x[1, k] = position.Y - first.Y;
                    x[2, k] = position.Z - first.Z;
                }

                var parts = new List<string>();
                for (int axis = 0; axis < 3; axis++)
                {
                    // least squares in the Legendre-like monomials of the scaled time, degree 8, by normal equations on
                    // Chebyshev polynomials (well conditioned on [-1, 1])
                    const int degree = 8;
                    var a = new double[n, degree + 1];
                    for (int k = 0; k < n; k++)
                    {
                        a[k, 0] = 1.0;
                        a[k, 1] = t[k];
                        for (int j = 2; j <= degree; j++) a[k, j] = 2.0 * t[k] * a[k, j - 1] - a[k, j - 2];
                    }

                    var ata = new double[degree + 1, degree + 1];
                    var atb = new double[degree + 1];
                    for (int i = 0; i <= degree; i++)
                    {
                        for (int j = 0; j <= degree; j++)
                        for (int k = 0; k < n; k++) ata[i, j] += a[k, i] * a[k, j];
                        for (int k = 0; k < n; k++) atb[i] += a[k, i] * x[axis, k];
                    }

                    var c = new Matrix(ata).Inverse().Multiply(atb);
                    double rms = 0.0, max = 0.0;
                    for (int k = 0; k < n; k++)
                    {
                        double fit = 0.0;
                        for (int j = 0; j <= degree; j++) fit += c[j] * a[k, j];
                        double r = x[axis, k] - fit;
                        rms += r * r;
                        max = System.Math.Max(max, System.Math.Abs(r));
                    }

                    parts.Add($"{"xyz"[axis]} rms {F(System.Math.Sqrt(rms / n))} max {F(max)}");
                }

                Write($"NOISE|{date.DateTime:yyyy-MM-dd}|{target} from {observer}|{string.Join("|", parts)}");
            }
        }
    }

    // The geocentric references: the three goldens of PropagationGoldenTests and the GMAT conformance cases 001 to 003
    private static IEnumerable<(Case Case, string GmatReport)> GeocentricCases()
    {
        var start = new TimeSystem.Time(new DateTime(2021, 3, 20, 12, 0, 0), TimeScale.TDB);
        yield return (new Case("golden-leo-drag-srp", () => new StateVector(new Vector3(6778137.0, 0.0, 0.0),
                new Vector3(0.0, 4751.0, 5993.0), GoldenEarth(start, true), start, Frames.Frame.ICRF),
            new Window(start, start.AddHours(3.0)), () => new CelestialItem[] { GoldenEarth(start, true), new CelestialBody(301) },
            399, Mass: 100.0, Area: 10.0, Drag: true, Srp: true, OutputStep: TimeSpan.FromSeconds(60.0)), null);
        yield return (new Case("golden-geo", () => new StateVector(new Vector3(42164137.0, 0.0, 0.0),
                new Vector3(0.0, 3074.66, 10.0), GoldenEarth(start, false), start, Frames.Frame.ICRF),
            new Window(start, start.AddDays(1.0)), () => new CelestialItem[] { GoldenEarth(start, false), new CelestialBody(301), new CelestialBody(10) },
            399, Mass: 2000.0, OutputStep: TimeSpan.FromSeconds(600.0)), null);
        yield return (new Case("golden-leo-maneuver", () => new StateVector(new Vector3(-7378137.0, 0.0, 0.0),
                new Vector3(0.0, -5509.9, -4623.4), GoldenEarth(start, false), start, Frames.Frame.ICRF),
            new Window(start, start.AddHours(4.0)), () => new CelestialItem[] { GoldenEarth(start, false), new CelestialBody(301), new CelestialBody(10) },
            399, Mass: 1000.0, OutputStep: TimeSpan.FromSeconds(60.0), Plan: spacecraft =>
            {
                var tank = new FuelTank("p904tank", 1000.0, 1000.0, "model", "sn1");
                var engine = new Engine("p904engine", 300.0, 10.0, tank, "model", "sn1");
                spacecraft.AddFuelTank(tank);
                spacecraft.AddEngine(engine);
                spacecraft.SetManeuvers(new ApogeeHeightManeuver(8378137.0, engine, start, TimeSpan.Zero,
                    (CelestialBody)spacecraft.InitialOrbitalParameters.Observer));
            }), null);

        foreach (var (name, report, epoch, degree, position, velocity, bodies) in GmatConformance())
        {
            yield return (new Case("gmat-" + name, () => new StateVector(position, velocity, GmatEarth(epoch, degree), epoch,
                    Frames.Frame.ICRF), new Window(epoch, epoch.AddDays(1)), bodies, 399,
                OutputStep: TimeSpan.FromSeconds(600.0), MaxStep: TimeSpan.FromSeconds(300.0)), report);
        }
    }

    private static readonly Dictionary<(bool, int), CelestialBody> Earths = new();

    private static CelestialBody GoldenEarth(TimeSystem.Time start, bool atmosphere)
    {
        lock (Earths)
        {
            if (!Earths.TryGetValue((atmosphere, 10), out var earth))
            {
                earth = atmosphere
                    ? new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, start,
                        new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10),
                        new Nrlmsise00Model(SpaceWeather.Nominal))
                    : new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, start,
                        new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10));
                Earths[(atmosphere, 10)] = earth;
            }

            return earth;
        }
    }

    private static readonly Dictionary<int, CelestialBody> GmatEarths = new();

    private static CelestialBody GmatEarth(TimeSystem.Time epoch, ushort degree)
    {
        lock (GmatEarths)
        {
            int key = degree * 100000 + epoch.DateTime.DayOfYear;
            if (!GmatEarths.TryGetValue(key, out var earth))
            {
                earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, epoch,
                    new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", degree)
                    {
                        CentralTerm = GeopotentialCentralTerm.ModelGravitationalParameter
                    });
                GmatEarths[key] = earth;
            }

            return earth;
        }
    }

    private static IEnumerable<(string, string, TimeSystem.Time, ushort, Vector3, Vector3, Func<CelestialItem[]>)>
        GmatConformance()
    {
        const string directory = "Data/GmatConformancePropagators";
        yield return ("001", Path.Combine(directory, "propagator_001", "propagator_24h_geo10_001_output.txt"),
            new TimeSystem.Time(2025, 8, 25, 11, 55, 44, TimeScale.UTC), 10,
            new Vector3(5442162.5926801835, -4068949.8468206248, -13456.851447751518),
            new Vector3(2858.1975428173836, 3809.7859312745794, 6002.1266931226886),
            () => new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody });
        yield return ("002", Path.Combine(directory, "propagator_002", "propagator_24h_geo70_full_002_output.txt"),
            new TimeSystem.Time(2026, 2, 9, 10, 22, 58, 958, TimeScale.UTC), 70,
            new Vector3(19283848.018390324, 37944390.563573960, -328553.515505210),
            new Vector3(-2727.809889171343, 1386.957738048448, 52.987319351738),
            () => new CelestialItem[]
            {
                PlanetsAndMoons.MoonBody, Stars.SunBody, Barycenters.MercuryBarycenter, Barycenters.VenusBarycenter,
                Barycenters.MarsBarycenter, Barycenters.JupiterBarycenter, Barycenters.SaturnBarycenter,
                Barycenters.UranusBarycenter, Barycenters.NeptuneBarycenter, Barycenters.PlutoBarycenter
            });
        yield return ("003", Path.Combine(directory, "propagator_003", "propagator_24h_sso_003_output.txt"),
            new TimeSystem.Time(2025, 6, 1, 10, 30, 0, TimeScale.UTC), 10,
            new Vector3(972520.62166446251, -260586.11519760552, 6999012.2132351244),
            new Vector3(-1944.1954872554523, -7255.8363382834763, 4.5349106380634854e-13),
            () => new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody });
    }

    // The largest difference of the output states of two solutions of one window, position and velocity
    private static (double Position, double Velocity) LargestOutputDifference(PropagationSolution a, PropagationSolution b)
    {
        double dp = 0.0, dv = 0.0;
        foreach (var (x, y) in a.StateVectors.Zip(b.StateVectors))
        {
            dp = System.Math.Max(dp, (x.Position - y.Position).Magnitude());
            dv = System.Math.Max(dv, (x.Velocity - y.Velocity).Magnitude());
        }

        return (dp, dv);
    }

    /// <summary>
    /// The geocentric references, option off: every state norm at 1e-9 to 1e-12 against the norms of main at 1e-13
    /// (and GMAT's report for the conformance cases), and how far it moves the outputs of the norms of main at the same
    /// tolerance; option on for the LEO cases with the norms of Y.
    /// </summary>
    [Fact]
    public void Probe_GeocentricCases()
    {
        if (!Enabled) return;
        var names = Environment.GetEnvironmentVariable("P904_CASES");
        foreach (var (c, report) in GeocentricCases())
        {
            if (!string.IsNullOrEmpty(names) && !names.Split(',').Any(n => c.Name.StartsWith(n))) continue;

            SetNorms("S0", "Y0");
            var reference = Propagate(c, 1e-13, false, false, 1800.0);
            Assert.NotNull(reference.Solution);
            var resolution = Propagate(c, 1e-14, false, false, 1800.0);
            string resolutionText = resolution.Solution == null
                ? resolution.Failure
                : $"{F((End(reference.Solution, c, c.Origin).Position - End(resolution.Solution, c, c.Origin).Position).Magnitude())} m";
            string gmatText = "-";
            if (report != null)
            {
                var (_, final) = GmatConformancePropagatorTests.ReadReport(report);
                var gmat = new Vector3(final[0], final[1], final[2]);
                var (p, _) = reference.Solution.InterpolateAt(c.Window.EndDate);
                gmatText = $"GMAT {F((p - gmat).Magnitude())} m";
            }

            Write($"REFERENCE|{c.Name}|1e-13|{Steps(reference.Solution)} steps|against 1e-14: {resolutionText}|{gmatText}");

            foreach (double tolerance in Tolerances)
            {
                var states = Prototype == null ? new[] { "S0" } : new[] { "S0", "S1", "S4" };
                PropagationSolution main = null;
                foreach (var state in Filter("P904_OFF", states))
                {
                    SetNorms(state, "Y0");
                    var run = Propagate(c, tolerance, false, false, 1800.0);
                    SetNorms("S0", "Y0");
                    string label = $"MEASURE|{c.Name}|{tolerance:E0}|off|{state}|-";
                    if (run.Solution == null)
                    {
                        Write($"{label}|FAILED|{run.Seconds:F2}|-|-|-|{run.Drivers}|{run.Failure}");
                        continue;
                    }

                    if (state == "S0") main = run.Solution;
                    var (p, v) = End(run.Solution, c, c.Origin);
                    var (q, w) = End(reference.Solution, c, c.Origin);
                    string gmat = "-";
                    if (report != null)
                    {
                        var (_, final) = GmatConformancePropagatorTests.ReadReport(report);
                        gmat = F((run.Solution.InterpolateAt(c.Window.EndDate).position -
                                  new Vector3(final[0], final[1], final[2])).Magnitude());
                    }

                    var move = main == null ? (double.NaN, double.NaN) : LargestOutputDifference(run.Solution, main);
                    Write($"{label}|{Steps(run.Solution)}|{run.Seconds:F2}|{F((p - q).Magnitude())}|" +
                          $"{F((v - w).Magnitude())}|gmat {gmat}|{run.Drivers}|moves main by {F(move.Item1)} m " +
                          $"{F(move.Item2)} m/s");
                }
            }
        }
    }
}
