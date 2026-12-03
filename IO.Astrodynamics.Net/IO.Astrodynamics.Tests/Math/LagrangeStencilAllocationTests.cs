// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using Xunit;

namespace IO.Astrodynamics.Tests.Math;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The read of the stored states without a heap allocation but its result (#447): <see cref="Lagrange.InterpolateSorted"/>
/// keeps the indices of its stencil, its times and its coefficients on the stack, where it allocated a list of the
/// stencil, a LINQ iterator and two arrays per read. The reference is the former code, kept below as it was on main
/// 11bdce8 (<see cref="Former"/>): every read is the same state bit for bit, the same instance when it returns a stored
/// state, on arcs that take every branch (an epoch on a state, inside, before and after the arc, a near-coincident pair
/// that the spacing fraction leaves out, a stencil wider than the arc, a stencil above the stack's 16 states).
/// </summary>
public class LagrangeStencilAllocationTests
{
    private static readonly Time T0 = new(2021, 3, 20, 12, 0, 0, TimeSystem.TimeScale.TDB);

    public LagrangeStencilAllocationTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    // An arc of n states at irregular epochs (steps of 20 to 100 s and a tick count that is not a whole second), each
    // position and velocity drawn from a fixed seed; with a pair, a state 11 ticks after the state of index n / 2
    private static StateVector[] Arc(int n, bool pair, int seed)
    {
        var random = new Random(seed);
        var earth = PlanetsAndMoons.EarthBody;
        var states = new List<StateVector>();
        var epoch = T0;
        for (int i = 0; i < n; i++)
        {
            states.Add(new StateVector(
                new Vector3(7.0e6 * (random.NextDouble() - 0.5), 7.0e6 * (random.NextDouble() - 0.5), 7.0e6 * (random.NextDouble() - 0.5)),
                new Vector3(7.5e3 * (random.NextDouble() - 0.5), 7.5e3 * (random.NextDouble() - 0.5), 7.5e3 * (random.NextDouble() - 0.5)),
                earth, epoch, Frame.ICRF));
            if (pair && i == n / 2)
            {
                var near = epoch.AddTicks(11);
                states.Add(new StateVector(states[^1].Position + new Vector3(1.0, -2.0, 0.5), states[^1].Velocity,
                    earth, near, Frame.ICRF));
            }

            epoch = epoch.AddTicks(random.NextInt64(200_000_000L, 1_000_000_000L) + 3);
        }

        return states.ToArray();
    }

    // The epochs read: every state, the middle of every interval, a tick on either side of every state, and outside the arc
    private static IEnumerable<Time> Epochs(StateVector[] arc)
    {
        yield return arc[0].Epoch.AddSeconds(-250.0);
        yield return arc[^1].Epoch.AddSeconds(250.0);
        for (int i = 0; i < arc.Length; i++)
        {
            yield return arc[i].Epoch;
            yield return arc[i].Epoch.AddTicks(-1);
            yield return arc[i].Epoch.AddTicks(1);
            if (i + 1 < arc.Length)
                yield return arc[i].Epoch.AddTicks((arc[i + 1].Epoch - arc[i].Epoch).Ticks / 2);
        }
    }

    [Theory]
    [InlineData(1, false, 8, 0.0)]
    [InlineData(2, false, 8, 0.0)]
    [InlineData(3, false, 8, 0.05)]
    [InlineData(40, false, 8, 0.0)]
    [InlineData(40, false, 8, 0.05)]
    [InlineData(40, true, 8, 0.0)]
    [InlineData(40, true, 8, 0.05)]
    [InlineData(40, true, 3, 0.05)]
    [InlineData(40, true, 20, 0.05)]
    [InlineData(10, true, 20, 0.05)]
    public void EveryRead_IsTheFormerRead_BitForBit(int states, bool pair, int k, double fraction)
    {
        // Arrange
        var arc = Arc(states, pair, 447 + states + k);

        foreach (var epoch in Epochs(arc))
        {
            // Act
            var expected = Former.InterpolateSorted(arc, epoch, k, fraction);
            var actual = Lagrange.InterpolateSorted(arc, epoch, k, fraction);

            // Assert: the same state, bit for bit, and the stored instance when the former returned one
            Assert.True(expected.Position == actual.Position && expected.Velocity == actual.Velocity,
                $"{epoch}: {(actual.Position - expected.Position).Magnitude():E3} m");
            Assert.True(expected.Epoch.EqualsExact(actual.Epoch), $"{epoch}: label {actual.Epoch}");
            Assert.Same(expected.Observer, actual.Observer);
            Assert.Same(expected.Frame, actual.Frame);
            if (Array.Exists(arc, s => ReferenceEquals(s, expected))) Assert.Same(expected, actual);
            else Assert.DoesNotContain(arc, s => ReferenceEquals(s, actual));
        }
    }

    [Fact]
    public void TheFormerPublicRead_IsUnchanged_BitForBit()
    {
        // Arrange: the public read of unsorted states, whose stencil is the list of its sort
        var arc = Arc(30, false, 4471);
        var shuffled = arc.OrderBy(s => s.Position.X).ToArray();

        foreach (var epoch in Epochs(arc))
        {
            // Act
            var expected = Former.InterpolateNearest(shuffled.OrderBy(sv => System.Math.Abs((sv.Epoch - epoch).TotalSeconds)).Take(8).ToList(), epoch);
            var actual = Lagrange.Interpolate(shuffled, epoch);

            // Assert
            Assert.True(expected.Position == actual.Position && expected.Velocity == actual.Velocity, $"{epoch}");
        }
    }

    [Fact]
    public void TheFormerPublicRead_OfNoState_ThrowsAsBefore()
    {
        // Arrange
        var arc = Arc(5, false, 4473);

        // Act and assert: the list's ArgumentOutOfRangeException, as the former read of its first state threw it
        Assert.Throws<ArgumentOutOfRangeException>(() => Lagrange.Interpolate(Array.Empty<StateVector>(), T0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Lagrange.Interpolate(arc, T0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Former.InterpolateNearest(new List<StateVector>(), T0));
    }

    [Fact]
    public void ARead_AllocatesItsResultOnly()
    {
        // Arrange: a read between two states, whose result is a new state, and the allocation of that state alone
        var arc = Arc(40, true, 4472);
        var epoch = arc[10].Epoch.AddSeconds(7.0);
        var near = arc[20].Epoch.AddTicks(3);
        var first = arc[0];
        StateVector Result() => new(first.Position, first.Velocity, first.Observer, epoch, first.Frame);
        for (int i = 0; i < 100; i++)
        {
            Lagrange.InterpolateSorted(arc, epoch, 8, 0.05);
            Lagrange.InterpolateSorted(arc, near, 8, 0.05);
            Result();
        }

        // Act
        long before = GC.GetAllocatedBytesForCurrentThread();
        Result();
        long state = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        Lagrange.InterpolateSorted(arc, epoch, 8, 0.05);
        long read = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        Lagrange.InterpolateSorted(arc, near, 8, 0.05);
        long spaced = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert: the state of the result, and nothing more, with or without the near pair in the stencil
        Assert.Equal(state, read);
        Assert.Equal(state, spaced);
    }

    /// <summary>The read of main 11bdce8, before #447, as it was.</summary>
    private static class Former
    {
        internal static StateVector InterpolateSorted(IReadOnlyList<StateVector> sorted, Time date, int k = 8, double spacingFraction = 0.0)
        {
            int count = sorted.Count;
            int lo = 0, hi = count;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (sorted[mid].Epoch < date) lo = mid + 1;
                else hi = mid;
            }

            int left = lo - 1, right = lo;
            var nearest = new List<StateVector>(System.Math.Min(k, count));
            while (nearest.Count < k && (left >= 0 || right < count))
            {
                if (right >= count || (left >= 0 && Distance(sorted[left], date) <= Distance(sorted[right], date)))
                {
                    nearest.Add(sorted[left--]);
                }
                else
                {
                    nearest.Add(sorted[right++]);
                }
            }

            if (spacingFraction > 0.0 && nearest.Count > 2)
            {
                double minimum = spacingFraction * Gap(sorted[left + 1], sorted[right - 1]) / (nearest.Count - 1);
                for (int i = left + 1; i < right - 1; i++)
                {
                    if (Gap(sorted[i], sorted[i + 1]) < minimum)
                    {
                        return InterpolateNearest(SpacedStencil(sorted, date, lo, k, minimum), date);
                    }
                }
            }

            return InterpolateNearest(nearest, date);
        }

        private static List<StateVector> SpacedStencil(IReadOnlyList<StateVector> sorted, in Time date, int lo, int k, double minimum)
        {
            int count = sorted.Count;
            int left = lo - 1, right = lo;
            var stencil = new List<StateVector>(k);
            while (stencil.Count < k && (left >= 0 || right < count))
            {
                StateVector candidate;
                if (right >= count || (left >= 0 && Distance(sorted[left], date) <= Distance(sorted[right], date)))
                {
                    candidate = sorted[left--];
                }
                else
                {
                    candidate = sorted[right++];
                }

                bool spaced = true;
                foreach (var node in stencil)
                {
                    if (Gap(node, candidate) < minimum)
                    {
                        spaced = false;
                        break;
                    }
                }

                if (spaced) stencil.Add(candidate);
            }

            return stencil;
        }

        private static double Gap(StateVector a, StateVector b) => System.Math.Abs((b.Epoch - a.Epoch).TotalSeconds);

        private static double Distance(StateVector sv, in Time date) => System.Math.Abs((sv.Epoch - date).TotalSeconds);

        internal static StateVector InterpolateNearest(List<StateVector> nearestStateVectors, Time date)
        {
            double[] t = nearestStateVectors.Select(sv => (sv.Epoch - nearestStateVectors[0].Epoch).TotalSeconds).ToArray();
            double tTarget = (date - nearestStateVectors[0].Epoch).TotalSeconds;

            int n = nearestStateVectors.Count;
            for (int i = 0; i < n; i++)
            {
                if (System.Math.Abs(t[i] - tTarget) < 1e-9)
                {
                    return nearestStateVectors[i];
                }
            }

            double[] L = new double[n];
            for (int i = 0; i < n; i++)
            {
                L[i] = 1.0;
                for (int j = 0; j < n; j++)
                {
                    if (i != j)
                    {
                        double denominator = t[i] - t[j];
                        if (System.Math.Abs(denominator) > 1e-10)
                        {
                            L[i] *= (tTarget - t[j]) / denominator;
                        }
                    }
                }
            }

            Vector3 interpolatedPosition = new Vector3(0, 0, 0);
            Vector3 interpolatedVelocity = new Vector3(0, 0, 0);
            for (int i = 0; i < n; i++)
            {
                interpolatedPosition += nearestStateVectors[i].Position * L[i];
                interpolatedVelocity += nearestStateVectors[i].Velocity * L[i];
            }

            return new StateVector(interpolatedPosition, interpolatedVelocity, nearestStateVectors[0].Observer, date, nearestStateVectors[0].Frame);
        }
    }
}
