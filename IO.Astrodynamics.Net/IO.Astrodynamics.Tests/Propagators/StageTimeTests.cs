// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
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
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// The exact time of a stage (internal <c>StageTime</c>, #389): the propagation caches read a body or an orientation at
/// the time of the state being evaluated, not at its label, the nearest tick (100 ns).
/// </summary>
public class StageTimeTests
{
    private static readonly TimeSystem.Time Epoch = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
    private readonly ITestOutputHelper _output;

    public StageTimeTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    // A state at label + offset seconds of TDB, the label its nearest tick, made current as an integrator makes it
    private static StageTime.Scope EnterAt(TimeSystem.Time label, double offset)
    {
        var state = new StateVector(Vector3.Zero, Vector3.Zero, Stars.SunBody, label, Frames.Frame.ICRF);
        state.UpdateEpoch(label, new StageTime(label, label.DateTime.Ticks, offset));
        return StageTime.Enter(state);
    }

    /// <summary>
    /// Ten reads 10 ns apart within one tick: before #389 they read the label, the same position; they now follow the
    /// body at its velocity. The reference is the cache's own velocity at the label (the derivative of its interpolation):
    /// the Moon about the Earth moves 1e-5 m in 10 ns, which its position, an ulp of 6e-8 m, resolves to 6e-3.
    /// </summary>
    [Fact]
    public void EphemerisCache_ReadsAtTheExactTimeOfTheCurrentState()
    {
        // Arrange
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch);
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, Epoch);
        var label = Epoch.AddSeconds(1234.5);
        var cache = new PropagationEphemerisCache(new Window(Epoch, Epoch.AddHours(1.0)),
            new (CelestialItem, Aberration)[] { (moon, Aberration.None) }, earth, TimeSpan.FromSeconds(60));
        var (atLabel, velocity) = cache.GetState(PlanetsAndMoons.Moon.NaifId, Aberration.None, label);

        // Act: least-squares slope of the positions read 10 ns apart around the label
        const int reads = 11;
        const double spacing = 1e-8;
        var sum = Vector3.Zero;
        double weights = 0.0;
        for (int k = 0; k < reads; k++)
        {
            double offset = (k - reads / 2) * spacing;
            Vector3 position;
            using (EnterAt(label, offset))
            {
                position = cache.GetPosition(PlanetsAndMoons.Moon.NaifId, Aberration.None, label);
            }

            sum += (position - atLabel) * offset;
            weights += offset * offset;
        }

        var slope = sum * (1.0 / weights);

        // Assert
        double relative = (slope - velocity).Magnitude() / velocity.Magnitude();
        _output.WriteLine($"MEASURE slope of the reads within a tick against the velocity: {relative:E3} relative");
        Assert.True(relative < 1e-2, $"{relative:E3}");

        // A read at another epoch than the label of the current state takes that epoch
        using (EnterAt(label, 5e-8))
        {
            var other = label.AddSeconds(1.0);
            Assert.Equal(cache.GetPosition(PlanetsAndMoons.Moon.NaifId, Aberration.None, other),
                ReadOutside(cache, other));
        }
    }

    private static Vector3 ReadOutside(PropagationEphemerisCache cache, TimeSystem.Time epoch) =>
        cache.GetPosition(PlanetsAndMoons.Moon.NaifId, Aberration.None, epoch);

    /// <summary>
    /// The orientation cache too: the Earth turns by ω δ between two reads δ apart within one tick (7.3e-12 rad in
    /// 100 ns), which the quaternion resolves to its ulp (2.2e-16 rad, 3e-5 of it).
    /// </summary>
    [Fact]
    public void OrientationCache_ReadsAtTheExactTimeOfTheCurrentState()
    {
        // Arrange
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch);
        var label = Epoch.AddSeconds(1234.5);
        var cache = new PropagationFrameOrientationCache(new Window(Epoch, Epoch.AddHours(1.0)), earth.Frame,
            TimeSpan.FromSeconds(60));
        var atLabel = cache.GetOrientation(label);

        // Act
        const double offset = 4e-8;
        IO.Astrodynamics.Math.Quaternion later;
        using (EnterAt(label, offset))
        {
            later = cache.GetRotation(label);
        }

        // Assert: the angle between the two against ω δ
        double angle = 2.0 * System.Math.Asin(System.Math.Min(1.0, (atLabel.Rotation.Conjugate() * later).VectorPart.Magnitude()));
        double expected = atLabel.AngularVelocity.Magnitude() * offset;
        _output.WriteLine($"MEASURE orientation read 40 ns from its label: {angle:E4} rad, ω δ {expected:E4} rad");
        Assert.True(System.Math.Abs(angle - expected) < 1e-2 * expected, $"{angle:E4} against {expected:E4}");
    }

    /// <summary>
    /// The variational equations do not change the trajectory, in SSB mode as about the Earth: the stage time is on the
    /// state, whichever path evaluates the forces (invariant 1 of the design of #389).
    /// </summary>
    [Fact]
    public void SsbMode_TheVariationalEquationsLeaveTheTrajectoryBitForBit()
    {
        // Arrange
        var earth = new CelestialBody(399);
        var geocentric = new KeplerianElements(6778137.0, 0.001, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.3, 0.7,
            1.1, earth, Epoch, Frames.Frame.ICRF).ToStateVector();
        var ssb = geocentric.RelativeTo(Barycenters.SolarSystemBarycenter, Aberration.None).ToStateVector();
        var window = new Window(Epoch, Epoch.AddSeconds(3600.0));
        PropagationSolution Run(int id, CovariancePropagationOptions covariance) =>
            new Spacecraft(id, "STAGETIME" + -id, 1000.0, ssb, 3000.0, new Clock("stagetime" + -id, 65536))
                .Propagate(window, new PropagationOptions
                {
                    Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 },
                    OutputStep = TimeSpan.FromSeconds(600.0),
                    ThirdBodies = new CelestialItem[] { new CelestialBody(399), new CelestialBody(301), new CelestialBody(10) },
                    CovariancePropagation = covariance
                });

        // Act
        var without = Run(-38951, CovariancePropagationOptions.None);
        var with = Run(-38952, new CovariancePropagationOptions { Mode = CovariancePropagationMode.StateTransitionOnly });

        // Assert
        var a = without.Segments.SelectMany(s => s.Steps).ToArray();
        var b = with.Segments.SelectMany(s => s.Steps).ToArray();
        Assert.Equal(a.Length, b.Length);
        for (int i = 0; i < a.Length; i++)
        {
            Assert.Equal(a[i].EndPosition, b[i].EndPosition);
            Assert.Equal(a[i].EndVelocity, b[i].EndVelocity);
        }
    }
}
