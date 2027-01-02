// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators.Integrators;

public class IntegratorTests
{
    public IntegratorTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    [Fact]
    public void IntegrateWithPerturbations()
    {
        var sun = TestHelpers.Sun;
        var moon = TestHelpers.MoonAtJ2000;
        var earth = TestHelpers.EarthWithAtmAndGeoAtJ2000;
        Clock clk = new Clock("My clock", 256);
        Spacecraft spc = new Spacecraft(-1001, "MySpacecraft", 100.0, new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF), 10000.0,
            clk);

        List<ForceBase> forces = new List<ForceBase>();
        forces.Add(new GravitationalAcceleration(sun));
        forces.Add(new GravitationalAcceleration(moon));
        forces.Add(new GravitationalAcceleration(earth));
        forces.Add(new AtmosphericDrag(spc, earth));
        forces.Add(new SolarRadiationPressure(spc,[earth]));
        var initialState = spc.InitialOrbitalParameters.ToStateVector();
        var integrator = new RK78Integrator(1.0);
        foreach (var force in forces)
            integrator.AddForce(force);
        integrator.Initialize(initialState);

        // Integrate one step (1 second)
        var result = integrator.IntegrateSegment(
            initialState.Position, initialState.Velocity,
            initialState.Epoch, 1.0);

        var (pos, vel) = result.Segment.InterpolateAt(1.0);

        // The reference: the classical fourth-order Runge-Kutta method written here, 16 steps of the same forces, whose own
        // error over 1 s, (ωh)⁵ of the radius a step, is far below the rounding of the position
        const int steps = 16;
        const double h = 1.0 / steps;
        var (r, v) = (initialState.Position, initialState.Velocity);
        Vector3 Acceleration(Vector3 position, Vector3 velocity, double t)
        {
            var state = new StateVector(position, velocity, earth, initialState.Epoch.AddSeconds(t), Frames.Frame.ICRF);
            return forces.Aggregate(Vector3.Zero, (sum, force) => sum + force.Apply(state));
        }

        for (int k = 0; k < steps; k++)
        {
            double t = k * h;
            var a1 = Acceleration(r, v, t);
            var (v2, a2) = (v + a1 * (h / 2), Acceleration(r + v * (h / 2), v + a1 * (h / 2), t + h / 2));
            var (v3, a3) = (v + a2 * (h / 2), Acceleration(r + v2 * (h / 2), v + a2 * (h / 2), t + h / 2));
            var (v4, a4) = (v + a3 * h, Acceleration(r + v3 * h, v + a3 * h, t + h));
            r += (v + v2 * 2.0 + v3 * 2.0 + v4) * (h / 6.0);
            v += (a1 + a2 * 2.0 + a3 * 2.0 + a4) * (h / 6.0);
        }

        Assert.True((pos - r).Magnitude() < 1e-7, $"position {(pos - r).Magnitude():E3} m from the reference");
        Assert.True((vel - v).Magnitude() < 1e-9, $"velocity {(vel - v).Magnitude():E3} m/s from the reference");
    }
}
