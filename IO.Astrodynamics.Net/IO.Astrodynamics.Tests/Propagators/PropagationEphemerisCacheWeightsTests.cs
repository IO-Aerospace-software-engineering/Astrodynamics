// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// The reads of <see cref="PropagationEphemerisCache"/> with the Lagrange weights shared by the bodies of a cache and
/// kept per thread (#956), against the double loop each read ran before, copied here as the reference, bit for bit; the
/// points of a body resolved once per cache by the forces; and a cache that the weights of a thread do not keep alive.
/// </summary>
public class PropagationEphemerisCacheWeightsTests
{
    private static readonly TimeSystem.Time Epoch = new TimeSystem.Time(2024, 3, 20, 12, 0, 0, TimeScale.TDB).AddSeconds(0.1234567);

    // Read with any aberration: every read of these tests is in the grid or at its ends
    private static readonly CelestialItem[] Bodies =
    {
        PlanetsAndMoons.MoonBody, Stars.SunBody, Barycenters.JupiterBarycenter, Barycenters.VenusBarycenter
    };

    public PropagationEphemerisCacheWeightsTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static Window TwoHours => new(Epoch.ToTdb(), Epoch.ToTdb().AddHours(2.0));

    private static PropagationEphemerisCache Cache(Window window, TimeSpan step) =>
        new(window, Bodies.Select(body => (body, Aberration.None)), PlanetsAndMoons.EarthBody, step);

    // The epochs of the reads: on the grid points, between them, near the ends of the grid
    private static TimeSystem.Time[] Epochs(Window window) =>
        new[] { 0.0, 0.1234567, 30.0, 59.9999999, 60.0, 1234.5678901, 3600.0, 7199.9999999, 7200.0, -239.9, 7439.99 }
            .Select(seconds => window.StartDate.AddSeconds(seconds)).ToArray();

    /// <summary>
    /// The former read, the weights computed by the double loop at each read, from the points the cache holds: the code
    /// of <c>GetPosition</c> and <c>GetState</c> before #956, its origin and grid as the constructor computes them.
    /// </summary>
    private static (Vector3 Position, Vector3 Velocity) FormerRead(PropagationEphemerisCache.EphemerisPoint[] points,
        Window window, TimeSpan gridStep, in TimeSystem.Time epoch)
    {
        const int interpolationOrder = 8;
        long originTicks = window.StartDate.DateTime.Ticks - 4 * gridStep.Ticks;
        double gridStepSeconds = gridStep.Ticks / (double)TimeSpan.TicksPerSecond;
        double t = (epoch.DateTime.Ticks - originTicks) / (double)TimeSpan.TicksPerSecond;
        int centerIdx = (int)(t / gridStepSeconds);
        int startIdx = System.Math.Clamp(centerIdx - (interpolationOrder / 2 - 1), 0, points.Length - interpolationOrder);

        double px = 0, py = 0, pz = 0;
        double vx = 0, vy = 0, vz = 0;
        for (int i = 0; i < interpolationOrder; i++)
        {
            double ti = points[startIdx + i].EpochSeconds;
            double Li = 1.0;
            for (int j = 0; j < interpolationOrder; j++)
            {
                if (j != i)
                {
                    double tj = points[startIdx + j].EpochSeconds;
                    Li *= (t - tj) / (ti - tj);
                }
            }

            var p = points[startIdx + i];
            px += p.Position.X * Li;
            py += p.Position.Y * Li;
            pz += p.Position.Z * Li;
            vx += p.Velocity.X * Li;
            vy += p.Velocity.Y * Li;
            vz += p.Velocity.Z * Li;
        }

        return (new Vector3(px, py, pz), new Vector3(vx, vy, vz));
    }

    private static PropagationEphemerisCache.EphemerisPoint[] PointsOf(PropagationEphemerisCache cache, CelestialItem body)
    {
        Assert.True(cache.TryGetBody(body.NaifId, Aberration.None, out var points));
        return points.Points;
    }

    private static void AssertBits(in Vector3 expected, in Vector3 actual, string what)
    {
        Assert.True(BitConverter.DoubleToInt64Bits(expected.X) == BitConverter.DoubleToInt64Bits(actual.X)
                    && BitConverter.DoubleToInt64Bits(expected.Y) == BitConverter.DoubleToInt64Bits(actual.Y)
                    && BitConverter.DoubleToInt64Bits(expected.Z) == BitConverter.DoubleToInt64Bits(actual.Z),
            $"{what}: {actual} instead of {expected}");
    }

    // Every body read at t through both reads, the position then the state, and through the resolved points
    private static void AssertEveryBodyAt(PropagationEphemerisCache cache, Window window, TimeSpan step,
        in TimeSystem.Time epoch)
    {
        foreach (var body in Bodies)
        {
            var expected = FormerRead(PointsOf(cache, body), window, step, epoch);
            AssertBits(expected.Position, cache.GetPosition(body.NaifId, Aberration.None, epoch), $"{body.Name} position at {epoch}");
            var (position, velocity) = cache.GetState(body.NaifId, Aberration.None, epoch);
            AssertBits(expected.Position, position, $"{body.Name} state position at {epoch}");
            AssertBits(expected.Velocity, velocity, $"{body.Name} state velocity at {epoch}");
            Assert.True(cache.TryGetBody(body.NaifId, Aberration.None, out var points));
            AssertBits(expected.Position, points.GetPosition(epoch), $"{body.Name} resolved position at {epoch}");
            AssertBits(expected.Velocity, points.GetState(epoch).velocity, $"{body.Name} resolved velocity at {epoch}");
        }
    }

    [Fact]
    public void Reads_SeveralBodiesAtOneTime_AreTheFormerReadBitForBit()
    {
        // Arrange
        var window = TwoHours;
        var step = TimeSpan.FromSeconds(60.0);
        var cache = Cache(window, step);

        // Act & Assert: the bodies of one time share the weights of its first read
        foreach (var epoch in Epochs(window))
        {
            AssertEveryBodyAt(cache, window, step, epoch);
        }
    }

    [Fact]
    public void Reads_BodiesAtAlternatingTimes_AreTheFormerReadBitForBit()
    {
        // Arrange
        var window = TwoHours;
        var step = TimeSpan.FromSeconds(60.0);
        var cache = Cache(window, step);
        var epochs = Epochs(window);

        // Act & Assert: each read at another time than the read before it, so that the weights of the thread change
        for (int k = 0; k < 4 * epochs.Length; k++)
        {
            var body = Bodies[k % Bodies.Length];
            var epoch = epochs[(7 * k) % epochs.Length];
            var expected = FormerRead(PointsOf(cache, body), window, step, epoch);
            AssertBits(expected.Position, cache.GetPosition(body.NaifId, Aberration.None, epoch), $"{body.Name} at {epoch}");
            AssertBits(expected.Velocity, cache.GetState(body.NaifId, Aberration.None, epoch).velocity,
                $"{body.Name} velocity at {epoch}");
        }
    }

    [Fact]
    public void Reads_TwoCachesInterleavedOnOneThread_AreTheFormerReadBitForBit()
    {
        // Arrange: one origin, grids of 60 s and 45 s, so that one epoch is the same seconds from the origin of both
        // grids and different weights; a key of the weights by the time alone would read one with the weights of the other
        var window = TwoHours;
        var step60 = TimeSpan.FromSeconds(60.0);
        var step45 = TimeSpan.FromSeconds(45.0);
        var cache60 = Cache(window, step60);
        var cache45 = Cache(new Window(window.StartDate.AddSeconds(4 * 45.0 - 4 * 60.0), window.EndDate), step45);
        var window45 = new Window(window.StartDate.AddSeconds(4 * 45.0 - 4 * 60.0), window.EndDate);

        // Act & Assert
        foreach (var epoch in Epochs(window).Where(epoch => epoch <= window.EndDate))
        {
            foreach (var body in Bodies)
            {
                var expected60 = FormerRead(PointsOf(cache60, body), window, step60, epoch);
                var expected45 = FormerRead(PointsOf(cache45, body), window45, step45, epoch);
                AssertBits(expected60.Position, cache60.GetPosition(body.NaifId, Aberration.None, epoch), $"60 s {body.Name} at {epoch}");
                AssertBits(expected45.Position, cache45.GetPosition(body.NaifId, Aberration.None, epoch), $"45 s {body.Name} at {epoch}");
                AssertBits(expected60.Velocity, cache60.GetState(body.NaifId, Aberration.None, epoch).velocity, $"60 s {body.Name} at {epoch}");
                AssertBits(expected45.Velocity, cache45.GetState(body.NaifId, Aberration.None, epoch).velocity, $"45 s {body.Name} at {epoch}");
            }
        }
    }

    [Theory]
    [InlineData(-240.0001)]
    [InlineData(-600.0)]
    [InlineData(7440.0001)]
    [InlineData(9000.0)]
    public void Reads_OutsideTheGrid_ReadTheProviderAndLeaveTheWeights(double fromTheStart)
    {
        // Arrange: a grid of 60 s from 240 s before the start of the window to 240 s after its end (#626)
        var window = TwoHours;
        var step = TimeSpan.FromSeconds(60.0);
        var cache = Cache(window, step);
        var inside = window.StartDate.AddSeconds(1234.5678901);
        var outside = window.StartDate.AddSeconds(fromTheStart);
        cache.GetPosition(PlanetsAndMoons.Moon.NaifId, Aberration.None, inside);

        // Act & Assert: outside, the provider's read at the epoch; then inside again, the weights of the grid
        foreach (var body in Bodies)
        {
            var read = body.GetEphemeris(outside, PlanetsAndMoons.EarthBody, Frames.Frame.ICRF, Aberration.None);
            AssertBits(read.Position, cache.GetPosition(body.NaifId, Aberration.None, outside), $"{body.Name} outside");
            var (position, velocity) = cache.GetState(body.NaifId, Aberration.None, outside);
            AssertBits(read.Position, position, $"{body.Name} state outside");
            AssertBits(read.Velocity, velocity, $"{body.Name} velocity outside");

            var expected = FormerRead(PointsOf(cache, body), window, step, inside);
            AssertBits(expected.Position, cache.GetPosition(body.NaifId, Aberration.None, inside), $"{body.Name} inside");
        }
    }

    [Fact]
    public void Force_GivenAnotherCache_ReadsThePointsOfThatCache()
    {
        // Arrange: the Moon about the Earth in ICRF and in the ecliptic frame, a force given one cache then the other, as a
        // force added to two integrators (the avoidance options, the non-linearity index)
        var window = TwoHours;
        var entries = new (CelestialItem, Aberration)[] { (PlanetsAndMoons.MoonBody, Aberration.None) };
        var icrf = new PropagationEphemerisCache(window, entries, PlanetsAndMoons.EarthBody, TimeSpan.FromSeconds(60.0));
        var ecliptic = new PropagationEphemerisCache(window, entries, PlanetsAndMoons.EarthBody, Frames.Frame.ECLIPJ2000,
            TimeSpan.FromSeconds(60.0));
        var epoch = window.StartDate.AddSeconds(1234.5);
        var state = new StateVector(new Vector3(7.0e6, 1.0e6, 2.0e5), new Vector3(0.0, 7500.0, 100.0),
            PlanetsAndMoons.EarthBody, epoch, Frames.Frame.ICRF);
        var eclipticState = new StateVector(state.Position, state.Velocity, PlanetsAndMoons.EarthBody, epoch,
            Frames.Frame.ECLIPJ2000);
        var force = new ThirdBodyPerturbation(PlanetsAndMoons.MoonBody, PlanetsAndMoons.EarthBody) { EphemerisCache = icrf };
        var icrfAcceleration = force.Apply(state);

        // Act
        force.EphemerisCache = ecliptic;
        var eclipticAcceleration = force.Apply(eclipticState);
        force.EphemerisCache = icrf;
        var icrfAgain = force.Apply(state);

        // Assert: each the acceleration of a force given that cache alone
        AssertBits(new ThirdBodyPerturbation(PlanetsAndMoons.MoonBody, PlanetsAndMoons.EarthBody) { EphemerisCache = ecliptic }
            .Apply(eclipticState), eclipticAcceleration, "ecliptic");
        AssertBits(icrfAcceleration, icrfAgain, "ICRF again");
        Assert.False(icrfAcceleration == eclipticAcceleration);
    }

    [Fact]
    public void Cache_OfADroppedPropagator_IsCollectedAfterARunOnThisThread()
    {
        // Arrange & Act: a propagation with the Moon and the Sun on this thread, whose weights the thread keeps; the
        // propagator, its spacecraft and its solution dropped by the helper, which returns a weak reference to the cache
        var cache = RunAndDrop();

        // Assert
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(cache.IsAlive, "the ephemeris cache of a dropped propagator is still alive");
    }

    // Not inlined, so that no reference of its locals outlives it in the frame of the test
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RunAndDrop()
    {
        var epoch = Epoch.ToTdb();
        var state = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.0, 1000.0),
            PlanetsAndMoons.EarthBody, epoch, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-956001, "WEIGHTS956", 100.0, state);
        var propagator = new CentralBodyPropagator(new Window(epoch, epoch.AddHours(1.0)), spacecraft,
            new PropagationOptions
            {
                ThirdBodies = new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody },
                CovariancePropagation = Propagator.Variational.CovariancePropagationOptions.None
            });
        propagator.Propagate();
        var cache = ((Propagator.Integrators.Integrator)propagator.Integrator).Forces.OfType<ThirdBodyPerturbation>().First().EphemerisCache;
        Assert.NotNull(cache);
        // A read of this thread at a time of the grid, so that the thread keeps the weights of the cache
        cache.GetPosition(PlanetsAndMoons.Moon.NaifId, Aberration.None, epoch.AddSeconds(30.5));
        return new WeakReference(cache);
    }
}
