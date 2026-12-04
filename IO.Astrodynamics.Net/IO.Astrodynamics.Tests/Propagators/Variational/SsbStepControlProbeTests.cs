// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators.Variational;

/// <summary>
/// Probe of the design of #389 (not a test of the implementation), run on demand: <c>IO_ASTRODYNAMICS_PROBE_389=1</c>.
/// <see cref="Probe_StepsAndPhi"/>: the LEO of #544 about the Earth and in SSB mode, 1e-9 to 1e-12, with and without Φ in
/// the step control (<see cref="CovariancePropagationOptions.IncludeInStepControl"/>), its steps, its failure, and its Φ
/// against the geocentric Φ at 1e-13 (Φ maps a deviation of the state, the same about either origin).
/// <see cref="Probe_Origins"/>: the same with the planets' barycentres as third bodies too (the indirect acceleration of
/// the Sun that SSB mode otherwise omits, 0.39 m after 1 h), and a 100 km lunar orbit propagated about the Earth against
/// the same orbit about the Moon.
/// </summary>
public class SsbStepControlProbeTests
{
    private static readonly TimeSystem.Time Start = new(new DateTime(2024, 3, 1, 12, 0, 0), TimeScale.TDB);
    private static readonly Window Window = new(Start, Start.AddSeconds(3600.0));
    private readonly ITestOutputHelper _output;

    public SsbStepControlProbeTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static bool Enabled => Environment.GetEnvironmentVariable("IO_ASTRODYNAMICS_PROBE_389") == "1";

    private static StateVector Geocentric()
    {
        var earth = new CelestialBody(399);
        return new KeplerianElements(6778137.0, 0.001, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.3, 0.7, 1.1, earth,
            Start, Frames.Frame.ICRF).ToStateVector();
    }

    private static StateVector Ssb() =>
        Geocentric().RelativeTo(Barycenters.SolarSystemBarycenter, Aberration.None).ToStateVector();

    private static bool _planets;

    private static CelestialItem[] Bodies() => _planets
        ? new CelestialItem[]
        {
            new CelestialBody(399), new CelestialBody(301), new CelestialBody(10), new Barycenter(1), new Barycenter(2),
            new Barycenter(4), new Barycenter(5), new Barycenter(6), new Barycenter(7), new Barycenter(8)
        }
        : new CelestialItem[] { new CelestialBody(399), new CelestialBody(301), new CelestialBody(10) };

    // A low lunar orbit, 100 km, given relative to the Earth: the Moon dominates, the Earth is the central body
    private static StateVector LunarAboutEarth()
    {
        var moon = new CelestialBody(301);
        var selenocentric = new KeplerianElements(1837400.0, 0.001, 1.5, 0.3, 0.7, 1.1, moon, Start, Frames.Frame.ICRF)
            .ToStateVector();
        return selenocentric.RelativeTo(new CelestialBody(399), Aberration.None).ToStateVector();
    }

    private static StateVector LunarAboutMoon()
    {
        var moon = new CelestialBody(301);
        return new KeplerianElements(1837400.0, 0.001, 1.5, 0.3, 0.7, 1.1, moon, Start, Frames.Frame.ICRF)
            .ToStateVector();
    }

    private static int _naif = -38900;

    private (PropagationSolution solution, string failure, double seconds) Run(StateVector orbit, double tolerance,
        bool inStepControl, double timeoutSeconds = 120.0)
    {
        int id = Interlocked.Decrement(ref _naif);
        var spacecraft = new Spacecraft(id, "P389" + -id, 1000.0, orbit, 3000.0, new Clock("p389" + -id, 65536));
        var options = new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { AbsoluteTolerance = tolerance, RelativeTolerance = tolerance },
            OutputStep = TimeSpan.FromSeconds(600.0), ThirdBodies = Bodies(),
            CovariancePropagation = new CovariancePropagationOptions
            {
                Mode = CovariancePropagationMode.StateTransitionOnly, IncludeInStepControl = inStepControl
            }
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        var watch = Stopwatch.StartNew();
        try
        {
            var solution = spacecraft.Propagate(Window, options, cts.Token);
            return (solution, null, watch.Elapsed.TotalSeconds);
        }
        catch (OperationCanceledException)
        {
            return (null, $"no end after {timeoutSeconds} s", watch.Elapsed.TotalSeconds);
        }
        catch (InvalidOperationException e)
        {
            return (null, e.Message, watch.Elapsed.TotalSeconds);
        }
    }

    private static int Steps(PropagationSolution s) => s.Segments.Sum(x => x.Steps.Count);

    // The largest error of Φ against a reference, each block relative to the largest entry of the reference block
    private static (double rr, double rv, double vr, double vv) PhiError(IO.Astrodynamics.Math.Matrix phi, IO.Astrodynamics.Math.Matrix reference)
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

        return (Block(0, 0), Block(0, 3), Block(3, 0), Block(3, 3));
    }

    private void Compare(string label, PropagationSolution solution, PropagationSolution reference, int originOf,
        int originRef)
    {
        // final positions in a common origin (the SSB)
        var (p, _) = solution.InterpolateAt(Window.EndDate);
        var (q, _) = reference.InterpolateAt(Window.EndDate);
        var o1 = new CelestialBody(originOf).GetEphemeris(Window.EndDate, Barycenters.SolarSystemBarycenter, Frames.Frame.ICRF, Aberration.None).Position;
        var o2 = new CelestialBody(originRef).GetEphemeris(Window.EndDate, Barycenters.SolarSystemBarycenter, Frames.Frame.ICRF, Aberration.None).Position;
        var e = PhiError(solution.GetStateTransitionMatrix(Window.EndDate), reference.GetStateTransitionMatrix(Window.EndDate));
        _output.WriteLine($"MEASURE {label}: {Steps(solution)} steps, end {((p + o1) - (q + o2)).Magnitude():E2} m from the reference, Φ err rr {e.rr:E2} rv {e.rv:E2} vr {e.vr:E2} vv {e.vv:E2}");
    }

    [Fact]
    public void Probe_Origins()
    {
        if (!Enabled) return;
        foreach (bool planets in new[] { false, true })
        {
            _planets = planets;
            var reference = Run(Geocentric(), 1e-13, true, 600.0).solution;
            _output.WriteLine($"planets {planets}: geocentric reference 1e-13, {Steps(reference)} steps");
            foreach (double tolerance in new[] { 1e-9, 1e-10, 1e-11, 1e-12 })
            {
                foreach (bool on in new[] { false, true })
                {
                    var r = Run(Ssb(), tolerance, on);
                    string label = $"SSB planets {planets} {tolerance:E0} option {(on ? "on " : "off")}";
                    if (r.solution == null) { _output.WriteLine($"MEASURE {label}: FAILED {r.failure[..System.Math.Min(160, r.failure.Length)]}"); continue; }
                    Compare(label, r.solution, reference, 10, 399);
                    var g = Run(Geocentric(), tolerance, on);
                    Compare($"geo planets {planets} {tolerance:E0} option {(on ? "on " : "off")}", g.solution, reference, 399, 399);
                }
            }
        }

        _planets = false;
        var lunarRef = Run(LunarAboutMoon(), 1e-13, true, 600.0).solution;
        _output.WriteLine($"lunar reference about the Moon 1e-13: {Steps(lunarRef)} steps");
        foreach (double tolerance in new[] { 1e-9, 1e-10, 1e-11, 1e-12 })
        {
            foreach (bool on in new[] { false, true })
            {
                var r = Run(LunarAboutEarth(), tolerance, on);
                string label = $"lunar about Earth {tolerance:E0} option {(on ? "on " : "off")}";
                if (r.solution == null) { _output.WriteLine($"MEASURE {label}: FAILED {r.failure[..System.Math.Min(160, r.failure.Length)]}"); continue; }
                Compare(label, r.solution, lunarRef, 399, 301);
                var m = Run(LunarAboutMoon(), tolerance, on);
                Compare($"lunar about Moon {tolerance:E0} option {(on ? "on " : "off")}", m.solution, lunarRef, 301, 301);
            }
        }
    }

    /// <summary>The end states of a day of LEO about the Earth and of a lunar orbit about the Moon at 1e-12, printed to
    /// the last digit, to compare two builds (what a change of the epoch of the third bodies moves).</summary>
    [Fact]
    public void Probe_EndStates()
    {
        if (!Enabled) return;
        var day = new Window(Start, Start.AddSeconds(86400.0));
        foreach (var (name, orbit) in new[] { ("LEO about the Earth", Geocentric()), ("LLO about the Moon", LunarAboutMoon()) })
        {
            int id = Interlocked.Decrement(ref _naif);
            var spacecraft = new Spacecraft(id, "P389" + -id, 1000.0, orbit, 3000.0, new Clock("p389" + -id, 65536));
            var solution = spacecraft.Propagate(day, new PropagationOptions
            {
                Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 },
                OutputStep = TimeSpan.FromSeconds(3600.0), ThirdBodies = Bodies(),
                CovariancePropagation = CovariancePropagationOptions.None
            });
            var (p, v) = solution.InterpolateAt(day.EndDate);
            _output.WriteLine($"MEASURE {name}: {Steps(solution)} steps, end {p.X:R} {p.Y:R} {p.Z:R} {v.X:R} {v.Y:R} {v.Z:R}");
        }
    }

    [Fact]
    public void Probe_StepsAndPhi()
    {
        if (!Enabled) return;

        var reference = Run(Geocentric(), 1e-13, true, 600.0);
        Assert.NotNull(reference.solution);
        var phiRef = reference.solution.GetStateTransitionMatrix(Window.EndDate);
        _output.WriteLine($"reference geocentric 1e-13 option on: {Steps(reference.solution)} steps, {reference.seconds:F1} s");

        foreach (double tolerance in new[] { 1e-9, 1e-10, 1e-11, 1e-12 })
        {
            foreach (bool ssb in new[] { false, true })
            {
                foreach (bool on in new[] { false, true })
                {
                    var (solution, failure, seconds) = Run(ssb ? Ssb() : Geocentric(), tolerance, on);
                    string label = $"{(ssb ? "SSB" : "geo")} {tolerance:E0} option {(on ? "on " : "off")}";
                    if (solution == null)
                    {
                        _output.WriteLine($"MEASURE {label}: FAILED after {seconds:F1} s: {failure}");
                        continue;
                    }

                    var e = PhiError(solution.GetStateTransitionMatrix(Window.EndDate), phiRef);
                    _output.WriteLine(
                        $"MEASURE {label}: {Steps(solution)} steps, {seconds:F2} s, Φ err rr {e.rr:E2} rv {e.rv:E2} vr {e.vr:E2} vv {e.vv:E2}");
                }
            }
        }
    }
}
