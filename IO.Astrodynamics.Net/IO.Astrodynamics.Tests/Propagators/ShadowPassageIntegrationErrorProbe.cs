// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// Probe of the design of #445: the global error of RK7(8) across the shadow passage of a LEO with SRP, per tolerance,
/// over a spread of step placements (the initial step of the controller, which leaves the dynamics unchanged), against
/// the same propagation at a tighter tolerance. Run only on demand (<see cref="LongValidation"/>): it prints MEASURE
/// lines and asserts nothing.
/// </summary>
[Trait("Category", "LongValidation")]
public class ShadowPassageIntegrationErrorProbe
{
    private static readonly TimeSystem.Time Start = new(2021, 3, 20, 12, 0, 0, TimeScale.TDB);
    private static readonly TimeSpan Length = TimeSpan.FromHours(3.0);
    private static readonly double[] InitialSteps = [60.0, 20.0, 30.0, 37.0, 45.0, 53.0, 67.0, 75.0, 90.0, 105.0, 120.0, 150.0];

    private readonly ITestOutputHelper _output;

    public ShadowPassageIntegrationErrorProbe(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private sealed record Run(PropagationSolution Solution, int Steps);

    private static Run Propagate(bool drag, bool srp, double tolerance, double initialStep, StateVector initial = null,
        TimeSystem.Time? start = null, TimeSystem.Time? end = null, double areaToMass = 0.1)
    {
        var s = start ?? Start;
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start,
            new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10),
            new Nrlmsise00Model(SpaceWeather.Nominal));
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, Start);
        var orbit = initial == null
            ? new StateVector(new Vector3(6778137.0, 0.0, 0.0), new Vector3(0.0, 4751.0, 5993.0), earth, Start, Frames.Frame.ICRF)
            : new StateVector(initial.Position, initial.Velocity, earth, s, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1951, "PROBE445", 100.0, orbit, 1000.0, new Clock("probe445", 65536),
            100.0 * areaToMass, 2.2, null, 1.5);
        var solution = spacecraft.Propagate(new Window(s, end ?? Start + Length),
            new PropagationOptions
            {
                Integrator = new RK78IntegratorOptions
                {
                    AbsoluteTolerance = tolerance, RelativeTolerance = tolerance,
                    InitialStep = TimeSpan.FromTicks((long)System.Math.Round(initialStep * TimeSpan.TicksPerSecond))
                },
                OutputStep = TimeSpan.FromSeconds(60.0), ThirdBodies = new CelestialItem[] { earth, moon },
                AtmosphericDrag = drag, SolarRadiationPressure = srp
            });
        return new Run(solution, solution.Segments.Sum(x => x.Steps.Count));
    }

    private static IEnumerable<TimeSystem.Time> Grid(double seconds = 10800.0)
    {
        for (int i = 0; i <= (int)(seconds / 60.0); i++) yield return Start.AddSeconds(60.0 * i);
    }

    private static double WorstPosition(Func<TimeSystem.Time, StateVector> a, Func<TimeSystem.Time, StateVector> b,
        out double at, double seconds = 10800.0)
    {
        double worst = 0.0;
        at = 0.0;
        foreach (var t in Grid(seconds))
        {
            double d = (a(t).Position - b(t).Position).Magnitude();
            if (d > worst)
            {
                worst = d;
                at = (t - Start).TotalSeconds;
            }
        }

        return worst;
    }

    [LongValidationTheory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void GlobalErrorPerToleranceOverStepPlacements(bool drag, bool srp)
    {
        var reference = Propagate(drag, srp, 1e-14, 60.0);
        var reference2 = Propagate(drag, srp, 1e-14, 37.0);
        var reference13 = Propagate(drag, srp, 1e-13, 60.0);
        _output.WriteLine(
            $"MEASURE #445 drag={drag} srp={srp} reference 1e-14 steps {reference.Steps}; 1e-14 (h0 37 s) against it {WorstPosition(reference.Solution.GetStateVector, reference2.Solution.GetStateVector, out _):E3} m; 1e-13 (h0 60 s) against it {WorstPosition(reference.Solution.GetStateVector, reference13.Solution.GetStateVector, out _):E3} m");
        foreach (var tolerance in new[] { 1e-9, 1e-10, 1e-11, 1e-12, 1e-13 })
        {
            var errors = new List<double>();
            var steps = new List<int>();
            foreach (var h0 in InitialSteps)
            {
                var run = Propagate(drag, srp, tolerance, h0);
                errors.Add(WorstPosition(reference.Solution.GetStateVector, run.Solution.GetStateVector, out _));
                steps.Add(run.Steps);
            }

            var sorted = errors.OrderBy(x => x).ToArray();
            _output.WriteLine(
                $"MEASURE #445 drag={drag} srp={srp} tol {tolerance:E0}: worst position over 3 h min {sorted[0]:E3} median {sorted[sorted.Length / 2]:E3} max {sorted[^1]:E3} m, steps {steps.Min()}-{steps.Max()}; all [{string.Join(", ", errors.Select(e => e.ToString("E2")))}]");
        }
    }

    /// <summary>
    /// The error over time of one draw, with the shadow fraction along the reference: where it builds up.
    /// </summary>
    [LongValidationTheory]
    [InlineData(1e-11, 60.0)]
    [InlineData(1e-11, 37.0)]
    public void ErrorOverTime(double tolerance, double initialStep)
    {
        var reference = Propagate(true, true, 1e-14, 60.0);
        var run = Propagate(true, true, tolerance, initialStep);
        var sun = new CelestialBody(Stars.Sun);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        foreach (var t in Grid())
        {
            var r = reference.Solution.GetStateVector(t);
            double nu = sun.ShadowFraction(earth, r, Aberration.None);
            _output.WriteLine(
                $"MEASURE #445 t {(t - Start).TotalSeconds,6:F0} s error {(run.Solution.GetStateVector(t).Position - r.Position).Magnitude():E3} m shadow {nu:F3}");
        }

        foreach (var step in run.Solution.Segments.SelectMany(x => x.Steps))
        {
            _output.WriteLine($"MEASURE #445 step {step.CumulativeTime,10:F3} h {step.StepSizeSeconds,8:F3}");
        }
    }

    /// <summary>
    /// The shadow contacts along the reference (ν leaving 0 and reaching 1, and back), by bisection to 1 µs.
    /// </summary>
    private static List<TimeSystem.Time> Contacts(PropagationSolution reference, double seconds = 10800.0)
    {
        var sun = new CelestialBody(Stars.Sun);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        int Regime(TimeSystem.Time t)
        {
            double nu = sun.ShadowFraction(earth, reference.GetStateVector(t), Aberration.None);
            return nu <= 0.0 ? 0 : nu >= 1.0 ? 2 : 1;
        }

        var contacts = new List<TimeSystem.Time>();
        var previous = Start;
        int previousRegime = Regime(previous);
        for (double s = 1.0; s <= seconds; s += 1.0)
        {
            var t = Start.AddSeconds(s);
            int regime = Regime(t);
            if (regime != previousRegime)
            {
                var lo = previous;
                var hi = t;
                while ((hi - lo).TotalSeconds > 1e-6)
                {
                    var mid = lo.AddSeconds(0.5 * (hi - lo).TotalSeconds);
                    if (Regime(mid) == previousRegime) lo = mid;
                    else hi = mid;
                }

                contacts.Add(hi);
            }

            previous = t;
            previousRegime = regime;
        }

        return contacts;
    }

    /// <summary>
    /// What a step boundary at each shadow contact would buy, emulated by restarting the propagation at the contacts of
    /// the reference (the restart an event of the integrator makes): the same spread of step placements.
    /// </summary>
    [LongValidationTheory]
    [InlineData(true, 0.0)]
    [InlineData(false, 0.0)]
    [InlineData(true, 0.01)]
    [InlineData(true, 0.1)]
    [InlineData(true, 1.0)]
    public void RestartAtTheContacts(bool drag, double offsetSeconds)
    {
        var reference = Propagate(drag, true, 1e-14, 60.0);
        var contacts = Contacts(reference.Solution).Select((c, i) => c.AddSeconds(i % 2 == 0 ? offsetSeconds : -offsetSeconds)).ToList();
        _output.WriteLine(
            $"MEASURE #445 drag={drag} contacts at {string.Join(", ", contacts.Select(c => (c - Start).TotalSeconds.ToString("F3")))} s");
        var bounds = new List<TimeSystem.Time> { Start };
        bounds.AddRange(contacts);
        bounds.Add(Start + Length);
        foreach (var tolerance in new[] { 1e-9, 1e-10, 1e-11, 1e-12, 1e-13 })
        {
            var errors = new List<double>();
            var stepCounts = new List<int>();
            foreach (var h0 in InitialSteps)
            {
                var pieces = new List<PropagationSolution>();
                StateVector state = null;
                int steps = 0;
                for (int i = 0; i + 1 < bounds.Count; i++)
                {
                    var run = Propagate(drag, true, tolerance, h0, state, bounds[i], bounds[i + 1]);
                    pieces.Add(run.Solution);
                    steps += run.Steps;
                    state = run.Solution.GetStateVector(bounds[i + 1]);
                }

                StateVector Piecewise(TimeSystem.Time t)
                {
                    for (int i = 0; i < pieces.Count; i++)
                    {
                        if (t <= bounds[i + 1]) return pieces[i].GetStateVector(t);
                    }

                    return pieces[^1].GetStateVector(t);
                }

                errors.Add(WorstPosition(reference.Solution.GetStateVector, Piecewise, out _));
                stepCounts.Add(steps);
            }

            var sorted = errors.OrderBy(x => x).ToArray();
            _output.WriteLine(
                $"MEASURE #445 restart drag={drag} offset {offsetSeconds} s tol {tolerance:E0}: worst position over 3 h min {sorted[0]:E3} median {sorted[sorted.Length / 2]:E3} max {sorted[^1]:E3} m, steps {stepCounts.Min()}-{stepCounts.Max()}; all [{string.Join(", ", errors.Select(e => e.ToString("E2")))}]");
        }
    }

    /// <summary>
    /// One day at a given tolerance, propagated straight and restarted at the shadow contacts of the reference: the LEO
    /// of the golden (A/m 0.1 m²/kg) and a GEO in eclipse season (A/m 0.01 m²/kg), SRP without drag.
    /// </summary>
    [LongValidationTheory]
    [InlineData("leo", 1e-9)]
    [InlineData("leo", 1e-11)]
    [InlineData("geo", 1e-9)]
    [InlineData("geo", 1e-11)]
    public void OneDay(string orbitCase, double tolerance)
    {
        const double day = 86400.0;
        var end = Start.AddSeconds(day);
        var initial = orbitCase == "geo"
            ? new StateVector(new Vector3(42164137.0, 0.0, 0.0), new Vector3(0.0, 3074.66, 10.0), PlanetsAndMoons.EarthBody, Start, Frames.Frame.ICRF)
            : null;
        double areaToMass = orbitCase == "geo" ? 0.01 : 0.1;
        var reference = Propagate(false, true, 1e-14, 60.0, initial, Start, end, areaToMass);
        var reference2 = Propagate(false, true, 1e-14, 37.0, initial, Start, end, areaToMass);
        var contacts = Contacts(reference.Solution, day);
        _output.WriteLine(
            $"MEASURE #445 day {orbitCase} reference 1e-14 steps {reference.Steps}, against h0 37 s {WorstPosition(reference.Solution.GetStateVector, reference2.Solution.GetStateVector, out _, day):E3} m, {contacts.Count} contacts");
        var bounds = new List<TimeSystem.Time> { Start };
        bounds.AddRange(contacts);
        bounds.Add(end);
        var straight = new List<double>();
        var restarted = new List<double>();
        var straightSteps = new List<int>();
        var restartedSteps = new List<int>();
        foreach (var h0 in InitialSteps.Take(8))
        {
            var run = Propagate(false, true, tolerance, h0, initial, Start, end, areaToMass);
            straight.Add(WorstPosition(reference.Solution.GetStateVector, run.Solution.GetStateVector, out _, day));
            straightSteps.Add(run.Steps);

            var pieces = new List<PropagationSolution>();
            StateVector state = initial;
            int steps = 0;
            for (int i = 0; i + 1 < bounds.Count; i++)
            {
                var piece = Propagate(false, true, tolerance, h0, state == null ? null : state, bounds[i], bounds[i + 1], areaToMass);
                pieces.Add(piece.Solution);
                steps += piece.Steps;
                state = piece.Solution.GetStateVector(bounds[i + 1]);
            }

            StateVector Piecewise(TimeSystem.Time t)
            {
                for (int i = 0; i < pieces.Count; i++)
                {
                    if (t <= bounds[i + 1]) return pieces[i].GetStateVector(t);
                }

                return pieces[^1].GetStateVector(t);
            }

            restarted.Add(WorstPosition(reference.Solution.GetStateVector, Piecewise, out _, day));
            restartedSteps.Add(steps);
        }

        _output.WriteLine(
            $"MEASURE #445 day {orbitCase} tol {tolerance:E0} straight: min {straight.Min():E3} max {straight.Max():E3} m, steps {straightSteps.Min()}-{straightSteps.Max()} [{string.Join(", ", straight.Select(e => e.ToString("E2")))}]");
        _output.WriteLine(
            $"MEASURE #445 day {orbitCase} tol {tolerance:E0} restarted: min {restarted.Min():E3} max {restarted.Max():E3} m, steps {restartedSteps.Min()}-{restartedSteps.Max()} [{string.Join(", ", restarted.Select(e => e.ToString("E2")))}]");
    }
}
