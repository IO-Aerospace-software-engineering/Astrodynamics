// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using CelestialBody = IO.Astrodynamics.Body.CelestialBody;
using Spacecraft = IO.Astrodynamics.Body.Spacecraft.Spacecraft;
using StateVector = IO.Astrodynamics.OrbitalParameters.StateVector;
using Window = IO.Astrodynamics.TimeSystem.Window;

namespace IO.Astrodynamics.Tests.Propagators;

public class PropagatorTests
{
    private readonly ITestOutputHelper _output;

    public PropagatorTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    #region Infrastructure Tests

    [Fact]
    public void SpecificEnergyIsConserved_OnAPointMass()
    {
        // The specific energy of a point-mass orbit is constant.
        // Use a GEO orbit around Earth with no perturbations to isolate integrator behavior.
        Clock clk = new Clock("My clock", 256);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var orbit = new KeplerianElements(42164000.0, 0, 0, 0, 0, 0, earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        Spacecraft spc = new Spacecraft(-1001, "MySpacecraft", 100.0, orbit, 10000.0, clk);
        var propagator = new Propagator.CentralBodyPropagator(new Window(TimeSystem.Time.J2000Tdb, TimeSystem.Time.J2000Tdb.AddDays(1)), spc, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, ThirdBodies = System.Array.Empty<CelestialItem>() });
        var solution = propagator.Propagate();
        var energy = solution.Sample(propagator.Window, TimeSpan.FromSeconds(10.0))
            .Select(x => x.RelativeTo(earth, Aberration.None).ToStateVector().SpecificOrbitalEnergy())
            .ToArray();
        var min = energy.Min();
        var max = energy.Max();
        var diff = max - min;
        Assert.True(diff < 1e-4, $"Energy variation {diff:E3} exceeds limit 1E-4");
    }

    [Fact]
    public void CheckInitialStep()
    {
        Clock clk = new Clock("My clock", 256);
        var orbit = new StateVector(new Vector3(6800000.0, 0, 0), new Vector3(0, 7500.0, 0), new CelestialBody(PlanetsAndMoons.Earth), TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        Spacecraft spc = new Spacecraft(-1001, "MySpacecraft", 100.0, orbit, 10000.0, clk);
        var propagator = new Propagator.CentralBodyPropagator(new Window(TimeSystem.Time.J2000Tdb, TimeSystem.Time.J2000Tdb.AddHours(2)), spc, new PropagationOptions { Integrator = RK78IntegratorOptions.Default, ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody] });
        var solution = propagator.Propagate();
        var orbitalParams = solution.GetStateVector(solution.Window.StartDate).RelativeTo(PlanetsAndMoons.EarthBody, Aberration.None) as StateVector;
        Assert.Equal(orbit, orbitalParams, TestHelpers.StateVectorComparer);
    }

    [Fact]
    public void CheckNonFittingStepSize()
    {
        Clock clk = new Clock("My clock", 256);
        var orbit = new KeplerianElements(150000000000.0, 0, 0, 0, 0, 0, Barycenters.SolarSystemBarycenter, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        Spacecraft spc = new Spacecraft(-1001, "MySpacecraft", 100.0, orbit, 10000.0, clk);
        var propagator = new Propagator.CentralBodyPropagator(new Window(TimeSystem.Time.J2000Tdb, TimeSystem.Time.J2000Tdb.AddSeconds(5)), spc, new PropagationOptions { Integrator = RK78IntegratorOptions.Default, ThirdBodies = [Barycenters.SolarSystemBarycenter] });

        var solution = propagator.Propagate();
        // A grid of 2 s over 5 s: 0, 2, 4 s, then the end
        var states = solution.Sample(propagator.Window, TimeSpan.FromSeconds(2.0));
        Assert.Equal(4, states.Count);
        LabelAssert.Equal(propagator.Window.EndDate, states[3].Epoch);
    }

    [Theory]
    [InlineData(3600, 1.0)]    // 1 hour, step 1s — evenly divides
    [InlineData(7200, 1.0)]    // 2 hours, step 1s — evenly divides
    [InlineData(5, 2.0)]       // 5s window, step 2s — non-fitting
    [InlineData(10, 3.0)]      // 10s window, step 3s — non-fitting
    [InlineData(100, 7.0)]     // 100s window, step 7s — non-fitting
    [InlineData(86400, 100.0)] // 24h, step 100s — evenly divides
    public void CacheSizeAndTimeSpanAreConsistent(double windowSeconds, double stepSeconds)
    {
        Clock clk = new Clock("My clock", 256);
        var orbit = new KeplerianElements(150000000000.0, 0, 0, 0, 0, 0, Barycenters.SolarSystemBarycenter, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        Spacecraft spc = new Spacecraft(-1001, "MySpacecraft", 100.0, orbit, 10000.0, clk);

        var windowStart = TimeSystem.Time.J2000Tdb;
        var windowEnd = windowStart.AddSeconds(windowSeconds);
        var window = new Window(windowStart, windowEnd);
        var deltaT = TimeSpan.FromSeconds(stepSeconds);

        var propagator = new Propagator.CentralBodyPropagator(window, spc, new PropagationOptions { Integrator = RK78IntegratorOptions.Default, ThirdBodies = [Barycenters.SolarSystemBarycenter] });

        var solution = propagator.Propagate();

        var stateVectors = solution.Sample(window, deltaT).ToArray();
        // The grid of Window.Sample(ΔT, includeEnd: true): ⌊L/ΔT⌋ + 1 points, then the window end when the grid does not
        // end there (10 s at 3 s, a grid to 9 s, then 10 s; 100 s at 7 s, to 98 s, then 100 s; 5 s at 2 s, to 4 s, then
        // 5 s; #955, the output grid of 11.x rounded the window instead, #741 and choice 6 of #668)
        var gridCount = (int)System.Math.Floor(windowSeconds / stepSeconds) + 1;
        bool endsBefore = (gridCount - 1) * stepSeconds < windowSeconds;
        var expectedCount = endsBefore ? gridCount + 1 : gridCount;

        Assert.Equal(expectedCount, stateVectors.Length);

        var firstEpoch = stateVectors.First().Epoch;
        var lastEpoch = stateVectors.Last().Epoch;

        Assert.Equal(window.StartDate.TimeSpanFromJ2000().TotalSeconds, firstEpoch.TimeSpanFromJ2000().TotalSeconds, 6);
        Assert.Equal(windowSeconds, (lastEpoch - firstEpoch).TotalSeconds, 6);
        LabelAssert.Equal(window.EndDate, lastEpoch);

        // Every interval a step, but the last, which ends at the window end
        for (int i = 1; i < stateVectors.Length - 1; i++)
        {
            var dt = (stateVectors[i].Epoch - stateVectors[i - 1].Epoch).TotalSeconds;
            Assert.Equal(stepSeconds, dt, 6);
        }
    }

    [Fact]
    public void CheckInitialStepWithUTCEpoch()
    {
        Clock clk = new Clock("My clock", 256);

        var utcEpoch = new Astrodynamics.TimeSystem.Time(2025, 8, 25, 11, 55, 44, TimeScale.UTC);
        var orbit = new StateVector(
            new Vector3(5442162.5926801835, -4068949.8468206248, -13456.851447751518),
            new Vector3(2858.1975428173836, 3809.7859312745794, 6002.1266931226886),
            new CelestialBody(PlanetsAndMoons.Earth),
            utcEpoch,
            Frames.Frame.ICRF);

        Spacecraft spc = new Spacecraft(-1001, "MySpacecraft", 100.0, orbit, 10000.0, clk);

        var endEpoch = utcEpoch.AddHours(2);
        var propWindow = new Window(utcEpoch, endEpoch);

        var propagator = new Propagator.CentralBodyPropagator(propWindow, spc, new PropagationOptions { Integrator = RK78IntegratorOptions.Default, ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody] });

        var solution = propagator.Propagate();

        var firstEphemeris = solution.GetStateVector(solution.Window.StartDate)
            .RelativeTo(PlanetsAndMoons.EarthBody, Aberration.None) as StateVector;

        var posDiff = (firstEphemeris.Position - orbit.Position).Magnitude();
        var velDiff = (firstEphemeris.Velocity - orbit.Velocity).Magnitude();

        Assert.True(posDiff < 1.0, $"Position difference is {posDiff} meters, expected < 1 meter");
        Assert.True(velDiff < 0.001, $"Velocity difference is {velDiff} m/s, expected < 0.001 m/s");
    }

    [Fact]
    public void PropagateWithInjectedIntegratorMatchesConvenienceConstructor()
    {
        Clock clk1 = new Clock("My clock", 256);
        Clock clk2 = new Clock("My clock", 256);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var orbit1 = new StateVector(new Vector3(6800000.0, 0, 0), new Vector3(0, 7500.0, 0), earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        var orbit2 = new StateVector(new Vector3(6800000.0, 0, 0), new Vector3(0, 7500.0, 0), earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        Spacecraft spc1 = new Spacecraft(-1001, "MySpacecraft1", 100.0, orbit1, 10000.0, clk1);
        Spacecraft spc2 = new Spacecraft(-1002, "MySpacecraft2", 100.0, orbit2, 10000.0, clk2);

        var window = new Window(TimeSystem.Time.J2000Tdb, TimeSystem.Time.J2000Tdb.AddHours(2));
        var deltaT = TimeSpan.FromSeconds(1.0);
        CelestialItem[] bodies = [PlanetsAndMoons.EarthBody, PlanetsAndMoons.MoonBody, Stars.SunBody];

        var propagator1 = new Propagator.CentralBodyPropagator(window, spc1, new PropagationOptions { Integrator = RK78IntegratorOptions.Default, ThirdBodies = bodies });

        var forces = new List<ForceBase>();
        forces.Add(new GravitationalAcceleration(earth));
        foreach (var body in bodies.Where(b => !b.Equals(earth)))
        {
            forces.Add(new ThirdBodyPerturbation(body, earth));
        }

        var integrator = new RK78Integrator();
        foreach (var force in forces) integrator.AddForce(force);
        var propagator2 = new Propagator.CentralBodyPropagator(window, spc2, integrator);

        var solution1 = propagator1.Propagate();
        var solution2 = propagator2.Propagate();

        var results1 = solution1.Sample(window, deltaT);
        var results2 = solution2.Sample(window, deltaT);

        Assert.Equal(results1.Count, results2.Count);
        for (int i = 0; i < results1.Count; i++)
        {
            Assert.Equal(results1[i].Position.X, results2[i].Position.X, 6);
            Assert.Equal(results1[i].Position.Y, results2[i].Position.Y, 6);
            Assert.Equal(results1[i].Position.Z, results2[i].Position.Z, 6);
            Assert.Equal(results1[i].Velocity.X, results2[i].Velocity.X, 6);
            Assert.Equal(results1[i].Velocity.Y, results2[i].Velocity.Y, 6);
            Assert.Equal(results1[i].Velocity.Z, results2[i].Velocity.Z, 6);
        }
    }

    [Fact]
    public void CentralBodyModeInitialStateMatchesInput()
    {
        Clock clk = new Clock("My clock", 256);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var orbit = new StateVector(new Vector3(6800000.0, 0, 0), new Vector3(0, 7500.0, 0),
            earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        Spacecraft spc = new Spacecraft(-1001, "MySpacecraft", 100.0, orbit, 10000.0, clk);

        var propagator = new Propagator.CentralBodyPropagator(new Window(TimeSystem.Time.J2000Tdb, TimeSystem.Time.J2000Tdb.AddHours(2)), spc, new PropagationOptions { Integrator = RK78IntegratorOptions.Default, ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody] });

        var solution = propagator.Propagate();

        var firstEphemeris = solution.GetStateVector(solution.Window.StartDate)
            .RelativeTo(earth, Aberration.None) as StateVector;

        var posDiff = (firstEphemeris!.Position - orbit.Position).Magnitude();
        var velDiff = (firstEphemeris.Velocity - orbit.Velocity).Magnitude();

        Assert.True(posDiff < 1.0, $"Position difference is {posDiff} meters, expected < 1 meter");
        Assert.True(velDiff < 0.001, $"Velocity difference is {velDiff} m/s, expected < 0.001 m/s");
    }

    #endregion

    // The conformance cases 001 to 003 against GMAT: GmatConformancePropagatorTests and RK78IntegratorTests
}
