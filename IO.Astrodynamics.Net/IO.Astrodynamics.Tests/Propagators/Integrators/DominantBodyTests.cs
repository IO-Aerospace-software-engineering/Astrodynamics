// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Propagators.Integrators;

/// <summary>
/// The body that dominates a state, for the error norm of the state in RK7(8) (#904, decided by S. Guillet, 2026-12-05):
/// the central body, or the third body of the largest point-mass acceleration, read from the ephemeris cache of the
/// third-body forces; and the norm of the magnitudes relative to it.
/// </summary>
public class DominantBodyTests
{
    private static readonly TimeSystem.Time Start = new(new DateTime(2024, 6, 21, 12, 0, 0), TimeScale.TDB);
    private static readonly Window Window = new(Start, Start.AddSeconds(3600.0));

    public DominantBodyTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    // The third-body forces of the given bodies about the central body, each with the ephemeris cache of all of them
    private static ForceBase[] ThirdBodies(CelestialItem central, params CelestialItem[] bodies)
    {
        var entries = Array.ConvertAll(bodies, body => (body, Aberration.None));
        var cache = new PropagationEphemerisCache(Window, entries, central, Frames.Frame.ICRF, TimeSpan.FromSeconds(60));
        return Array.ConvertAll(bodies, body => (ForceBase)new ThirdBodyPerturbation(body, central) { EphemerisCache = cache });
    }

    private static Vector3 Position(int target, int observer) => new CelestialBody(target)
        .GetEphemeris(Start, new CelestialBody(observer), Frames.Frame.ICRF, Aberration.None).Position;

    [Fact]
    public void SsbModeAboutTheEarth_TheEarthDominates()
    {
        // Arrange: about the Sun, a LEO 6 800 km from the Earth, and a point 1e9 m beyond the Earth's orbit
        var sun = new CelestialBody(10);
        var dominant = DominantBody.FromForces(ThirdBodies(sun, new CelestialBody(399), new CelestialBody(301)));
        var earth = Position(399, 10);

        // Act
        int leo = dominant.Find(earth + new Vector3(6.8e6, 0.0, 0.0), Start);
        int far = dominant.Find(earth * 1.01, Start);

        // Assert
        Assert.Equal(0, leo);
        Assert.Equal(-1, far);
        var (position, _) = dominant.StateOf(leo, Start);
        Assert.True((position - earth).Magnitude() < 1e-3, $"{(position - earth).Magnitude():E3} m");
    }

    [Fact]
    public void LunarOrbitAboutTheEarth_TheMoonDominates_ALeoTheEarth()
    {
        // Arrange
        var earth = new CelestialBody(399);
        var dominant = DominantBody.FromForces(ThirdBodies(earth, new CelestialBody(301), new CelestialBody(10)));
        var moon = Position(301, 399);

        // Act, Assert: 1 837 km from the Moon, and a LEO, a GEO
        Assert.Equal(0, dominant.Find(moon + new Vector3(0.0, 1.8374e6, 0.0), Start));
        Assert.Equal(-1, dominant.Find(new Vector3(6.8e6, 0.0, 0.0), Start));
        Assert.Equal(-1, dominant.Find(new Vector3(0.0, 4.2164e7, 0.0), Start));
    }

    [Fact]
    public void ForcesWithoutACachedThirdBody_HaveNoDominantBody()
    {
        var earth = new CelestialBody(399);
        Assert.Null(DominantBody.FromForces(Array.Empty<ForceBase>()));
        Assert.Null(DominantBody.FromForces(new ForceBase[] { new GravitationalAcceleration(earth) }));
        Assert.Null(DominantBody.FromForces(new ForceBase[] { new ThirdBodyPerturbation(new CelestialBody(301), earth) }));
    }

    [Fact]
    public void MagnitudeErrorNorm_IsTheLargerOfThePositionAndVelocityErrors_AgainstTheirMagnitudes()
    {
        // Arrange: |e_r| = 5, |r| up to 2e6; |e_v| = 13, |v| up to 7.5e3
        var r0 = new Vector3(1e6, 0.0, 0.0);
        var r1 = new Vector3(0.0, 2e6, 0.0);
        var v0 = new Vector3(0.0, 7.5e3, 0.0);
        var v1 = new Vector3(-7e3, 0.0, 0.0);
        var errPos = new Vector3(3.0, 4.0, 0.0);
        var errVel = new Vector3(0.0, 5.0, 12.0);
        const double atol = 1e-3, rtol = 1e-6;

        // Act
        double norm = RK78Integrator.MagnitudeErrorNorm(r0, r1, v0, v1, errPos, errVel, atol, rtol);

        // Assert: 5 / (1e-3 + 2) against 13 / (1e-3 + 7.5e-3)
        Assert.Equal(System.Math.Max(5.0 / (atol + rtol * 2e6), 13.0 / (atol + rtol * 7.5e3)), norm);
        Assert.Equal(13.0 / (atol + rtol * 7.5e3), norm);
    }
}
