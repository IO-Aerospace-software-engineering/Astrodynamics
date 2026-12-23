using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// An impulse at the very end of a propagation is part of it: a read at the end gives the state after the impulse (#575).
/// About the Earth the label of the event, the nearest tick of its TT seconds, could be one tick after that of the end, and
/// a read at the end then gave the state before the impulse: 9 of 100 windows given in UTC or TT, with both
/// integrators (#1068).
/// </summary>
public class ImpulseAtWindowEndTests
{
    private const double Speed = 10.0;

    public ImpulseAtWindowEndTests() => TestKernels.EnsureSolarSystem();

    private static Spacecraft NewSpacecraft(CelestialBody body, TimeSystem.Time start, double fuelFlow = 50.0)
    {
        double a = body.NaifId == 399 ? 7.62e6 : 2.13e6;
        var spacecraft = new Spacecraft(-1068, "End1068", 500.0, new KeplerianElements(a, 0.05, 0.9, 1.0, 0.5, 5.5, body, start, Frames.Frame.ICRF));
        var tank = spacecraft.AddFuelTank(new FuelTank("ft", 1000.0, 1000.0));
        spacecraft.AddEngine(new Engine("eng", 320.0, fuelFlow, tank));
        return spacecraft;
    }

    /// <summary>
    /// A burn dated at the end of the window, over 100 windows whose starts and lengths put the end at every place of a TDB
    /// tick. The expected jump is the delta-V given, 10 m/s, between the reads at the end with and without the maneuver.
    /// </summary>
    [Theory]
    [InlineData("RK78", TimeScale.UTC, 399)]
    [InlineData("RK78", TimeScale.TT, 399)]
    [InlineData("RK78", TimeScale.TDB, 399)]
    [InlineData("RK78", TimeScale.UTC, 301)]
    [InlineData("VV", TimeScale.UTC, 399)]
    [InlineData("VV", TimeScale.TT, 399)]
    [InlineData("VV", TimeScale.TDB, 399)]
    [InlineData("VV", TimeScale.UTC, 301)]
    public void AReadAtTheEnd_SeesTheImpulse(string integrator, TimeScale scale, int center)
    {
        var body = new CelestialBody(center);
        var options = new PropagationOptions
        {
            Integrator = integrator == "RK78" ? RK78IntegratorOptions.Default : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(20.0) }
        };
        for (int k = 0; k < 100; k++)
        {
            var start = (new TimeSystem.Time(new DateTime(2025, 3, 1), TimeScale.TDB) + TimeSpan.FromHours(37.123 * k)).ConvertTo(scale);
            var window = new Window(start, TimeSpan.FromSeconds(600.0 + 7.3 * k));
            var reference = NewSpacecraft(body, start).Propagate(window, options);
            var spacecraft = NewSpacecraft(body, start);
            spacecraft.SetManeuvers(new DeltaVManeuver(window.EndDate, new Vector3(0.0, Speed, 0.0), DeltaVAxes.Rtn));

            var solution = spacecraft.Propagate(window, options);

            var burn = Assert.Single(solution.Maneuvers);
            Assert.True(burn.Epoch.DateTime <= solution.Window.EndDate.DateTime, $"window {k}: the burn is after the end");
            foreach (var end in new[] { window.EndDate, solution.Window.EndDate })
            {
                double jump = (solution.GetStateVector(end).Velocity - reference.GetStateVector(end).Velocity).Magnitude();
                Assert.True(System.Math.Abs(jump - Speed) <= 1e-4, $"window {k}: a jump of {jump} m/s at {end}");
            }

            // The last state of the grid and the spacecraft read the same solution
            var last = solution.Sample(window, TimeSpan.FromMinutes(5.0)).Last();
            Assert.Equal(solution.GetStateVector(window.EndDate).Velocity, last.Velocity);
        }
    }

    /// <summary>
    /// One burn at the start of the window, inside it and at its end, and with RK7(8) two burns chained on the same instant: a
    /// read at the label of the last burn, in the scale of the window, gives the state after them all. The engine burns in less
    /// than a tick, so that the second burn is not delayed by the first. The expected jump is the sum of the delta-Vs given. The
    /// date itself is up to one tick before the label.
    /// </summary>
    [Theory]
    [InlineData("RK78", TimeScale.UTC, 399)]
    [InlineData("RK78", TimeScale.TT, 399)]
    [InlineData("RK78", TimeScale.TDB, 399)]
    [InlineData("RK78", TimeScale.UTC, 301)]
    [InlineData("VV", TimeScale.UTC, 399)]
    [InlineData("VV", TimeScale.TT, 399)]
    [InlineData("VV", TimeScale.TDB, 399)]
    [InlineData("VV", TimeScale.UTC, 301)]
    public void AReadAtTheLabelOfTheLastBurn_SeesThemAll(string integrator, TimeScale scale, int center)
    {
        var body = new CelestialBody(center);
        var options = new PropagationOptions
        {
            Integrator = integrator == "RK78" ? RK78IntegratorOptions.Default : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(20.0) }
        };
        for (int k = 0; k < 40; k++)
        {
            var start = (new TimeSystem.Time(new DateTime(2025, 3, 1), TimeScale.TDB) + TimeSpan.FromHours(37.123 * k)).ConvertTo(scale);
            var window = new Window(start, TimeSpan.FromSeconds(600.0 + 7.3 * k));
            var reference = NewSpacecraft(body, start).Propagate(window, options);
            foreach (var (place, date) in new[] { ("start", window.StartDate), ("inside", window.StartDate + TimeSpan.FromSeconds(200.0)), ("end", window.EndDate) })
            foreach (int burns in integrator == "RK78" && place != "end" ? new[] { 1, 2 } : [1])
            {
                var spacecraft = NewSpacecraft(body, start, 1e12);
                spacecraft.SetManeuvers(Enumerable.Range(0, burns)
                    .Select(Maneuver.Maneuver (_) => new DeltaVManeuver(date, new Vector3(0.0, Speed, 0.0), DeltaVAxes.Rtn)).ToArray());

                var solution = spacecraft.Propagate(window, options);

                Assert.Equal(burns, solution.Maneuvers.Count);
                var label = solution.Maneuvers[^1].Epoch.ConvertTo(scale);
                if (integrator == "RK78") Assert.InRange((label - date).Ticks, -2, 2);
                double jump = (solution.GetStateVector(label).Velocity - reference.GetStateVector(label).Velocity).Magnitude();
                Assert.True(System.Math.Abs(jump - burns * Speed) <= 1e-3, $"window {k}, {burns} burn(s) at the {place}: a jump of {jump} m/s");
            }
        }
    }
}
