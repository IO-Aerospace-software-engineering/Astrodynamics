// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.DataProvider;
using IO.Astrodynamics.Math;
using Xunit;
using StateOrientation = IO.Astrodynamics.OrbitalParameters.StateOrientation;
using StateVector = IO.Astrodynamics.OrbitalParameters.StateVector;

namespace IO.Astrodynamics.Tests.DataProvider;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The range of a <see cref="MemoryDataProvider"/> read (#922): the first and last keys of the entries of a target or a
/// frame, kept by each add instead of enumerating the keys at each read, and the orientations between two entries read
/// from the entries in the order of their keys, built at the first read after an add instead of a list of the keys built
/// at each read. The reference is the former rule itself: a read inside the least and the greatest key, compared as
/// instants, a read outside them throwing <see cref="InvalidOperationException"/>; a provider holding the same entries
/// added in the order of their keys, read bit for bit; and an orientation between two entries their exact SLERP
/// (<see cref="StateOrientation.Interpolate"/>), the former read. The providers are instances read directly: no test of
/// this process sets the global provider (#631).
/// </summary>
public class MemoryDataProviderBoundsTests
{
    private static readonly Time Start = Time.J2000Tdb;

    private static readonly Frame TestFrame = new("MEMORY_BOUNDS_FRAME");

    public MemoryDataProviderBoundsTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    // A state of the Earth about the barycentre at t seconds from the start, distinct at each epoch
    private static StateVector State(in Time epoch, double t) =>
        new(new Vector3(7.0e6 + 3.0 * t, -2.0 * t, 0.5 * t * t), new Vector3(1.0, 7500.0 - t, 0.25 * t), TestHelpers.SsbAtJ2000,
            epoch, Frame.ICRF);

    private static StateOrientation Orientation(in Time epoch, double t) =>
        new(new Quaternion(new Vector3(0.3, -0.5, 0.81).Normalize(), 1.0e-3 * t), new Vector3(0.0, 0.0, 1.0e-5 * t), epoch,
            TestFrame);

    private static StateVector Read(MemoryDataProvider provider, in Time epoch) =>
        provider.GetEphemeris(epoch, TestHelpers.EarthAtJ2000, TestHelpers.SsbAtJ2000, Frame.ICRF, Aberration.None);

    private static void AssertInside(MemoryDataProvider provider, in Time first, in Time last)
    {
        // The bounds are read, one tick beyond them is not, for the states and the orientations alike
        Read(provider, first);
        Read(provider, last);
        provider.FrameTransformationToIcrf(first, TestFrame);
        provider.FrameTransformationToIcrf(last, TestFrame);
        var before = first.AddTicks(-1);
        var after = last.AddTicks(1);
        Assert.Throws<InvalidOperationException>(() => Read(provider, before));
        Assert.Throws<InvalidOperationException>(() => Read(provider, after));
        Assert.Throws<InvalidOperationException>(() => provider.FrameTransformationToIcrf(before, TestFrame));
        Assert.Throws<InvalidOperationException>(() => provider.FrameTransformationToIcrf(after, TestFrame));
    }

    private static void Add(MemoryDataProvider provider, double t)
    {
        var epoch = Start.AddSeconds(t);
        provider.AddStateVector(TestHelpers.EarthAtJ2000.NaifId, epoch, State(epoch, t));
        provider.AddStateOrientationToIcrf(TestFrame, epoch, Orientation(epoch, t));
    }

    [Fact]
    public void AddsBeforeInsideAndAfterTheRange_MoveItsBounds_AndReadAsAddedInOrder()
    {
        // Arrange: the nodes every 60 s from 0 to 1200 s and five more 30 s after a node, added a middle block first, then
        // before it (in decreasing order), after it, and inside it; the reads between them interleaved with the adds
        var middle = Enumerable.Range(8, 5).Select(i => 60.0 * i).ToArray();
        var before = Enumerable.Range(0, 8).Reverse().Select(i => 60.0 * i).ToArray();
        var after = Enumerable.Range(13, 8).Select(i => 60.0 * i).ToArray();
        var inside = new[] { 30.0, 510.0, 630.0, 750.0, 1170.0 };
        var provider = new MemoryDataProvider();

        // Act and assert: each add moves the bound it passes, and no other
        foreach (var t in middle) Add(provider, t);
        AssertInside(provider, Start.AddSeconds(480.0), Start.AddSeconds(720.0));
        foreach (var t in before)
        {
            Add(provider, t);
            AssertInside(provider, Start.AddSeconds(t), Start.AddSeconds(720.0));
        }

        foreach (var t in after)
        {
            Add(provider, t);
            AssertInside(provider, Start, Start.AddSeconds(t));
        }

        foreach (var t in inside)
        {
            Add(provider, t);
            AssertInside(provider, Start, Start.AddSeconds(1200.0));
        }

        // The reads of a provider holding the same entries added in the order of their keys, bit for bit, at the entries
        // and between them (the interpolation of the states, the exact SLERP of the orientations)
        var ordered = new MemoryDataProvider();
        foreach (var t in middle.Concat(before).Concat(after).Concat(inside).OrderBy(x => x)) Add(ordered, t);
        for (double t = 0.0; t <= 1200.0; t += 7.0)
        {
            var epoch = Start.AddSeconds(t);
            var read = Read(provider, epoch);
            var expected = Read(ordered, epoch);
            Assert.True(read.Position == expected.Position && read.Velocity == expected.Velocity, $"state at {t} s");
            Assert.Equal(ordered.FrameTransformationToIcrf(epoch, TestFrame).Rotation, provider.FrameTransformationToIcrf(epoch, TestFrame).Rotation);
            Assert.Equal(ordered.FrameTransformationToIcrf(epoch, TestFrame).AngularVelocity,
                provider.FrameTransformationToIcrf(epoch, TestFrame).AngularVelocity);
        }
    }

    [Fact]
    public void OrientationBetweenEntries_IsTheSlerpOfTheEntriesAroundIt_AfterEachAdd()
    {
        // The former read: the entries before and after the epoch in the order of their keys, interpolated by
        // StateOrientation.Interpolate; each add, inside the range included, replaces the entries the reads after it take
        var provider = new MemoryDataProvider();
        var entries = new SortedDictionary<Time, StateOrientation>();
        foreach (var t in new[] { 600.0, 0.0, 1200.0, 300.0, 900.0, 450.0, 1050.0 })
        {
            var epoch = Start.AddSeconds(t);
            var orientation = Orientation(epoch, t);
            provider.AddStateOrientationToIcrf(TestFrame, epoch, orientation);
            entries[epoch] = orientation;

            var keys = entries.Keys.ToArray();
            for (int k = 0; k + 1 < keys.Length; k++)
            {
                var between = keys[k].AddSeconds(0.37 * (keys[k + 1] - keys[k]).TotalSeconds);
                var expected = entries[keys[k]].Interpolate(entries[keys[k + 1]], between);
                var read = provider.FrameTransformationToIcrf(between, TestFrame);
                Assert.Equal(expected.Rotation, read.Rotation);
                Assert.Equal(expected.AngularVelocity, read.AngularVelocity);
            }
        }
    }

    [Fact]
    public void OneEntry_IsItsOwnRange()
    {
        // Arrange
        var provider = new MemoryDataProvider();
        Add(provider, 60.0);
        var epoch = Start.AddSeconds(60.0);

        // Act and assert: the entry, at its epoch whatever the scale of the label (#512), and nothing a tick away
        Assert.Equal(State(epoch, 60.0).Position, Read(provider, epoch.ToTai()).Position);
        Assert.Equal(Orientation(epoch, 60.0).Rotation, provider.FrameTransformationToIcrf(epoch.ToTai(), TestFrame).Rotation);
        AssertInside(provider, epoch, epoch);
    }

    [Fact]
    public void EntriesOfOneEpoch_TheLatestAddIsRead_AndTheRangeIsUnchanged()
    {
        // Arrange: two entries, then each added again under the same instants labelled in TAI, with other values
        var provider = new MemoryDataProvider();
        Add(provider, 0.0);
        Add(provider, 600.0);
        foreach (var t in new[] { 0.0, 600.0 })
        {
            var epoch = Start.AddSeconds(t);
            provider.AddStateVector(TestHelpers.EarthAtJ2000.NaifId, epoch.ToTai(), State(epoch, t + 1.0));
            provider.AddStateOrientationToIcrf(TestFrame, epoch.ToTai(), Orientation(epoch, t + 1.0));
        }

        // Act and assert: the latest add of each instant is read, at it and between the entries, and the range is the same
        foreach (var t in new[] { 0.0, 600.0 })
        {
            var epoch = Start.AddSeconds(t);
            Assert.Equal(State(epoch, t + 1.0).Position, Read(provider, epoch).Position);
            Assert.Equal(Orientation(epoch, t + 1.0).Rotation, provider.FrameTransformationToIcrf(epoch, TestFrame).Rotation);
        }

        var middle = Start.AddSeconds(240.0);
        Assert.Equal(Orientation(Start, 1.0).Interpolate(Orientation(Start.AddSeconds(600.0), 601.0), middle).Rotation,
            provider.FrameTransformationToIcrf(middle, TestFrame).Rotation);
        AssertInside(provider, Start, Start.AddSeconds(600.0));
    }

    [Fact]
    public void BoundsAddedInOtherScales_AreComparedAsInstants()
    {
        // Arrange: a middle entry in TDB, then a new first entry labelled in UTC and a new last one labelled in GPS
        var provider = new MemoryDataProvider();
        Add(provider, 300.0);
        var first = Start.ToUtc();
        var last = Start.AddSeconds(600.0).ToGps();
        provider.AddStateVector(TestHelpers.EarthAtJ2000.NaifId, first, State(Start, 0.0));
        provider.AddStateOrientationToIcrf(TestFrame, first, Orientation(Start, 0.0));
        provider.AddStateVector(TestHelpers.EarthAtJ2000.NaifId, last, State(Start.AddSeconds(600.0), 600.0));
        provider.AddStateOrientationToIcrf(TestFrame, last, Orientation(Start.AddSeconds(600.0), 600.0));

        // Act and assert: the bounds are those instants, read and refused a tick beyond them whatever the scale of the read
        AssertInside(provider, first, last);
        AssertInside(provider, first.ToTai(), last.ToTdb());
        AssertInside(provider, first.ToTdb(), last.ToUtc());
    }

    [Fact]
    public void ConcurrentFirstReadsAfterTheAdds_ReadAsOneThread()
    {
        // Arrange: the orientations and states listed by the first read after the adds, which every thread may build at
        // once (the first build published is kept); the reference is a provider read on one thread
        var epochs = Enumerable.Range(0, 64).Select(i => Start.AddSeconds(18.7 * i + 3.0)).ToArray();
        var reference = new MemoryDataProvider();
        for (int i = 0; i <= 20; i++) Add(reference, 60.0 * i);
        var expected = epochs.Select(e => (reference.FrameTransformationToIcrf(e, TestFrame).Rotation, Read(reference, e).Position))
            .ToArray();

        for (int run = 0; run < 20; run++)
        {
            var provider = new MemoryDataProvider();
            for (int i = 20; i >= 0; i--) Add(provider, 60.0 * i);

            // Act
            var read = new (Quaternion Rotation, Vector3 Position)[epochs.Length];
            System.Threading.Tasks.Parallel.For(0, epochs.Length, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 16 },
                k => read[k] = (provider.FrameTransformationToIcrf(epochs[k], TestFrame).Rotation, Read(provider, epochs[k]).Position));

            // Assert
            for (int k = 0; k < epochs.Length; k++)
            {
                Assert.Equal(expected[k].Rotation, read[k].Rotation);
                Assert.Equal(expected[k].Position, read[k].Position);
            }
        }
    }

    [Fact]
    public void StatesStoredUnderOtherEpochsThanTheirOwn_AreBoundedByTheirKeys()
    {
        // Arrange: the bounds are the epochs the states were added under (the keys), not their own epochs, as before #922
        var provider = new MemoryDataProvider();
        var earth = TestHelpers.EarthAtJ2000.NaifId;
        for (int i = 0; i <= 10; i++)
        {
            var key = Start.AddSeconds(60.0 * i);
            var own = i == 10 ? key.AddSeconds(-10.0) : key;
            provider.AddStateVector(earth, key, State(own, 60.0 * i));
        }

        // Act and assert: the last key is read, its state as stored, and a tick beyond it is not, though the last state's own
        // epoch is 10 s before it
        var last = Start.AddSeconds(600.0);
        Assert.Equal(State(last.AddSeconds(-10.0), 600.0).Position, Read(provider, last).Position);
        Read(provider, last.AddSeconds(-5.0));
        Assert.Throws<InvalidOperationException>(() => Read(provider, last.AddTicks(1)));
        Assert.Throws<InvalidOperationException>(() => Read(provider, Start.AddTicks(-1)));
    }
}
