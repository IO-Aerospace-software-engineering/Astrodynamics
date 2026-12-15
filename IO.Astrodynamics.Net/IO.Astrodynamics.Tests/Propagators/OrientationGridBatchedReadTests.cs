// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// The orientation grid of a propagation read in one native read per chunk of epochs (#966): each point the frame's own read
/// of one epoch, <see cref="Frames.Frame.ReadStateOrientationToICRF"/>, bit for bit, and the point-by-point read wherever the
/// batched read does not apply or fails.
/// </summary>
public class OrientationGridBatchedReadTests
{
    // The coverage of earth_latest_high_prec.bpc in TDB seconds past J2000 (PropagationFrameOrientationCacheTests)
    private const double CoverageEnd = 831729669.1853374;

    public OrientationGridBatchedReadTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    public static TheoryData<string, double, double> Frames => new()
    {
        // The Earth over 7 days (10085 points, 21 chunks of 500 and their last one), the Moon, IAU_EARTH from the text PCK,
        // ECLIPJ2000 (a constant rotation), and a window across the UTC leap second of 2016-12-31
        { "ITRF93", 809394913.0, 7.0 * 86400.0 },
        { "MOON_ME", 809394913.0, 86400.0 },
        { "IAU_EARTH", 809394913.0, 86400.0 },
        { "ECLIPJ2000", 809394913.0, 3600.0 },
        { "ITRF93", 536500000.0, 86400.0 }
    };

    [Theory]
    [MemberData(nameof(Frames))]
    public void EveryPoint_IsTheFramesReadOfItsEpoch_BitForBit(string frameName, double startSeconds, double lengthSeconds)
    {
        var frame = new Frames.Frame(frameName);
        var start = TimeSystem.Time.CreateTdb(startSeconds);
        var cache = new PropagationFrameOrientationCache(new Window(start, start.AddSeconds(lengthSeconds)), frame,
            TimeSpan.FromSeconds(60));
        cache.ReadGrid();

        Assert.True(cache.ReadInBatch);
        for (int i = 0; i < cache.GridSize; i++)
        {
            var point = cache.GridPoint(i);
            var single = frame.ReadStateOrientationToICRF(cache.GridEpoch(i));
            Assert.False(point.Unavailable);
            AssertBits(single.Rotation, point.Rotation, i);
            AssertBits(single.AngularVelocity, point.AngularVelocity, i);
        }
    }

    [Fact]
    public void TheCentralBodyFrameOfAPropagation_IsReadInBatch()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var start = TimeSystem.Time.CreateTdb(809394913.0);
        var cache = new PropagationFrameOrientationCache(new Window(start, start.AddSeconds(5580.0)), earth.Frame,
            TimeSpan.FromSeconds(60));

        Assert.True(cache.ReadInBatch);
        for (int i = 0; i < cache.GridSize; i++)
        {
            var single = earth.Frame.ReadStateOrientationToICRF(cache.GridEpoch(i));
            AssertBits(single.Rotation, cache.GridPoint(i).Rotation, i);
        }
    }

    [Fact]
    public void AGridAcrossTheEndOfTheCoverage_IsReadPointByPoint_ItsPointsPastTheEndUnavailable()
    {
        var frame = new Frames.Frame("ITRF93");
        var end = TimeSystem.Time.CreateTdb(CoverageEnd - 100.0);
        var cache = new PropagationFrameOrientationCache(new Window(end.AddSeconds(-3600.0), end), frame,
            TimeSpan.FromSeconds(60));

        Assert.False(cache.ReadInBatch);
        Assert.True(cache.GridPoint(cache.GridSize - 1).Unavailable);
        Assert.False(cache.GridPoint(0).Unavailable);
        AssertBits(frame.ReadStateOrientationToICRF(cache.GridEpoch(0)).Rotation, cache.GridPoint(0).Rotation, 0);
    }

    [Fact]
    public void AFrameSpiceDoesNotKnow_ThrowsAsBefore()
    {
        var frame = new Frames.Frame("NOT_A_FRAME_966");
        var start = TimeSystem.Time.CreateTdb(809394913.0);
        var cache = new PropagationFrameOrientationCache(new Window(start, start.AddSeconds(600.0)), frame,
            TimeSpan.FromSeconds(60));

        var exception = Assert.Throws<ArgumentException>(() => cache.ReadGrid());
        Assert.Contains("NOT_A_FRAME_966", exception.Message);
        Assert.False(cache.IsBuilt);
    }

    [Theory]
    [InlineData("TEME")]
    [InlineData("tirs")]
    public void AFrameRoutedToAManagedOne_IsReadPointByPoint(string name)
    {
        var frame = new Frames.Frame(name);
        var start = TimeSystem.Time.CreateTdb(809394913.0);
        var cache = new PropagationFrameOrientationCache(new Window(start, start.AddSeconds(600.0)), frame,
            TimeSpan.FromSeconds(60));

        Assert.False(cache.ReadInBatch);
        for (int i = 0; i < cache.GridSize; i++)
        {
            AssertBits(frame.ReadStateOrientationToICRF(cache.GridEpoch(i)).Rotation, cache.GridPoint(i).Rotation, i);
        }
    }

    [Fact]
    public void Icrf_IsNotReadInBatch()
    {
        var start = TimeSystem.Time.CreateTdb(809394913.0);
        var cache = new PropagationFrameOrientationCache(new Window(start, start.AddSeconds(600.0)), Astrodynamics.Frames.Frame.ICRF,
            TimeSpan.FromSeconds(60));

        Assert.False(cache.ReadInBatch);
        Assert.Equal(Quaternion.Identity, cache.GridPoint(0).Rotation);
    }

    private static void AssertBits(Quaternion expected, Quaternion actual, int index)
    {
        Assert.True(expected.W.Equals(actual.W) && expected.VectorPart.X.Equals(actual.VectorPart.X) &&
                    expected.VectorPart.Y.Equals(actual.VectorPart.Y) && expected.VectorPart.Z.Equals(actual.VectorPart.Z),
            $"point {index}: {expected} != {actual}");
    }

    private static void AssertBits(Vector3 expected, Vector3 actual, int index)
    {
        Assert.True(expected.X.Equals(actual.X) && expected.Y.Equals(actual.Y) && expected.Z.Equals(actual.Z),
            $"point {index}: {expected} != {actual}");
    }
}
