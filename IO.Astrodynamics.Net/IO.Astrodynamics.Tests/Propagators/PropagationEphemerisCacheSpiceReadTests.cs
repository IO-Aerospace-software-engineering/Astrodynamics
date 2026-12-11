// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// The grid of <see cref="PropagationEphemerisCache"/> read in chunks through the native window proxy where the read of
/// one epoch is SPICE's alone (#956, <see cref="CelestialItem.ReadsEphemerisFromSpice"/>,
/// <see cref="SpiceApi.TryReadEphemerisPoints"/>): every point bit for bit the read of its epoch by
/// <see cref="CelestialItem.GetEphemeris(in TimeSystem.Time, ILocalizable, Frames.Frame, Aberration)"/>, the reference,
/// on the bodies of the benchmarks about the Earth and about the solar system barycentre, in ICRF, GCRF and ECLIPJ2000;
/// a grid past the coverage of the SPK throwing the exception of that read; and the items whose read is not SPICE's alone
/// read epoch by epoch. The <see cref="DataProvider.MemoryDataProvider"/> case runs in the child process of
/// <c>MemoryDataProviderBodyTests</c>, which alone may set the global provider.
/// </summary>
public class PropagationEphemerisCacheSpiceReadTests
{
    private static readonly TimeSystem.Time Start = new(2026, 2, 9, 10, 22, 58, TimeScale.TDB);
    private static readonly TimeSpan GridStep = TimeSpan.FromSeconds(60.0);

    public PropagationEphemerisCacheSpiceReadTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    // The ten bodies of the GEO benchmark, read once so that the static objects have read their data (#623)
    private static CelestialItem[] GeoBodies()
    {
        var bodies = new CelestialItem[]
        {
            PlanetsAndMoons.MoonBody, Stars.SunBody, Barycenters.MercuryBarycenter, Barycenters.VenusBarycenter,
            Barycenters.MarsBarycenter, Barycenters.JupiterBarycenter, Barycenters.SaturnBarycenter,
            Barycenters.UranusBarycenter, Barycenters.NeptuneBarycenter, Barycenters.PlutoBarycenter
        };
        Assert.All(bodies, body => Assert.True(body.GM > 0.0));
        return bodies;
    }

    // A window whose start is not a whole second, about a GEO period
    private static Window GeoDay => new(Start.AddSeconds(0.1234567), Start.AddSeconds(0.1234567 + 86164.0));

    // The epochs of the grid of a cache over the window: from four steps before its start to four after its end, in
    // whole ticks of TDB, as the cache builds them (#389)
    private static TimeSystem.Time[] GridEpochs(Window window)
    {
        long step = GridStep.Ticks;
        long origin = window.StartDate.DateTime.Ticks - 4 * step;
        long end = window.EndDate.DateTime.Ticks + 4 * step;
        int size = (int)((end - origin + step - 1) / step) + 1;
        return Enumerable.Range(0, size).Select(i => new TimeSystem.Time(new DateTime(origin + i * step), TimeScale.TDB))
            .ToArray();
    }

    private static void AssertBits(in Vector3 expected, in Vector3 actual, string what)
    {
        Assert.True(BitConverter.DoubleToInt64Bits(expected.X) == BitConverter.DoubleToInt64Bits(actual.X)
                    && BitConverter.DoubleToInt64Bits(expected.Y) == BitConverter.DoubleToInt64Bits(actual.Y)
                    && BitConverter.DoubleToInt64Bits(expected.Z) == BitConverter.DoubleToInt64Bits(actual.Z),
            $"{what}: {actual} instead of {expected}");
    }

    // Every point of the cache of each body, and of the chunked read alone, against the read of its epoch
    private static void AssertGridIsTheReadOfEachEpoch(CelestialItem[] bodies, CelestialItem observer, Frames.Frame frame)
    {
        var window = GeoDay;
        var epochs = GridEpochs(window);
        var cache = new PropagationEphemerisCache(window, bodies.Select(body => (body, Aberration.None)), observer, frame,
            GridStep);
        foreach (var body in bodies)
        {
            Assert.True(body.ReadsEphemerisFromSpice(observer), $"{body.Name} is read through the chunks");
            var positions = new Vector3[epochs.Length];
            var velocities = new Vector3[epochs.Length];
            Assert.True(SpiceApi.Instance.TryReadEphemerisPoints(epochs, observer.NaifId, body.NaifId, frame, Aberration.None,
                positions, velocities));
            Assert.True(cache.TryGetBody(body.NaifId, Aberration.None, out var points));
            Assert.Equal(epochs.Length, points.Points.Length);
            for (int i = 0; i < epochs.Length; i++)
            {
                var read = body.GetEphemeris(epochs[i], observer, frame, Aberration.None);
                string what = $"{body.Name} from {observer.Name} in {frame.Name} at {epochs[i]}";
                AssertBits(read.Position, positions[i], what + ", chunked position");
                AssertBits(read.Velocity, velocities[i], what + ", chunked velocity");
                AssertBits(read.Position, points.Points[i].Position, what + ", cache position");
                AssertBits(read.Velocity, points.Points[i].Velocity, what + ", cache velocity");
            }
        }
    }

    [Fact]
    public void Grid_OfTheGeoBodiesAboutTheEarthInIcrf_IsTheReadOfEachEpochBitForBit()
    {
        AssertGridIsTheReadOfEachEpoch(GeoBodies(), PlanetsAndMoons.EarthBody, Frames.Frame.ICRF);
    }

    [Theory]
    [InlineData("GCRF")]
    [InlineData("ECLIPJ2000")]
    public void Grid_OfTheMoonAndTheSunAboutTheEarthInAnotherFrame_IsTheReadOfEachEpochBitForBit(string frame)
    {
        var bodies = GeoBodies().Take(2).ToArray();
        AssertGridIsTheReadOfEachEpoch(bodies, PlanetsAndMoons.EarthBody,
            frame == "GCRF" ? Frames.Frame.GCRF : Frames.Frame.ECLIPJ2000);
    }

    [Fact]
    public void Grid_AboutTheSolarSystemBarycenter_IsTheReadOfEachEpochBitForBit()
    {
        var bodies = new CelestialItem[] { PlanetsAndMoons.EarthBody, PlanetsAndMoons.MoonBody, Stars.SunBody };
        Assert.All(bodies, body => Assert.True(body.GM > 0.0));
        AssertGridIsTheReadOfEachEpoch(bodies, Barycenters.SolarSystemBarycenter, Frames.Frame.ICRF);
    }

    [Fact]
    public void Grid_PastTheCoverageOfTheSpk_ThrowsTheExceptionOfTheReadOfItsFirstEpochOutside()
    {
        // Arrange: de440s ends on 2150-01-22; a window over its end, whose grid starts inside it
        var moon = GeoBodies()[0];
        var window = new Window(new TimeSystem.Time(2150, 1, 21, 0, 0, 0, TimeScale.TDB),
            new TimeSystem.Time(2150, 1, 24, 0, 0, 0, TimeScale.TDB));
        Exception expected = null;
        foreach (var epoch in GridEpochs(window))
        {
            expected = Record.Exception(() => moon.GetEphemeris(epoch, PlanetsAndMoons.EarthBody, Frames.Frame.ICRF,
                Aberration.None));
            if (expected != null)
                break;
        }

        Assert.NotNull(expected);

        // Act
        var thrown = Record.Exception(() => new PropagationEphemerisCache(window, new[] { (moon, Aberration.None) },
            PlanetsAndMoons.EarthBody, GridStep));

        // Assert
        Assert.NotNull(thrown);
        Assert.Equal(expected.GetType(), thrown.GetType());
        Assert.Equal(expected.Message, thrown.Message);
        Assert.Equal(expected.InnerException?.GetType(), thrown.InnerException?.GetType());
        Assert.Equal(expected.InnerException?.Message, thrown.InnerException?.Message);
    }

    [Fact]
    public void ChunkedRead_InAFrameTheLibraryReads_ReturnsFalse_AndTheCacheReadsEachEpoch()
    {
        // Arrange: TEME, a frame whose reads are the library's (read in J2000 and rotated)
        var moon = GeoBodies()[0];
        var window = new Window(Start, Start.AddHours(1.0));
        var epochs = GridEpochs(window);

        // Act
        bool read = SpiceApi.Instance.TryReadEphemerisPoints(epochs, PlanetsAndMoons.Earth.NaifId, moon.NaifId,
            Frames.Frame.TEME, Aberration.None, new Vector3[epochs.Length], new Vector3[epochs.Length]);
        var cache = new PropagationEphemerisCache(window, new[] { (moon, Aberration.None) }, PlanetsAndMoons.EarthBody,
            Frames.Frame.TEME, GridStep);

        // Assert
        Assert.False(read);
        Assert.True(cache.TryGetBody(moon.NaifId, Aberration.None, out var points));
        for (int i = 0; i < epochs.Length; i++)
        {
            var state = moon.GetEphemeris(epochs[i], PlanetsAndMoons.EarthBody, Frames.Frame.TEME, Aberration.None);
            AssertBits(state.Position, points.Points[i].Position, $"TEME at {epochs[i]}");
            AssertBits(state.Velocity, points.Points[i].Velocity, $"TEME velocity at {epochs[i]}");
        }
    }

    // A body whose read of one epoch is its own: the Moon 1 km off along x
    private sealed class ShiftedMoon() : CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, Start)
    {
        public override StateVector GetEphemeris(in TimeSystem.Time epoch, ILocalizable observer, Frames.Frame frame,
            Aberration aberration)
        {
            var read = base.GetEphemeris(epoch, observer, frame, aberration);
            return new StateVector(read.Position + new Vector3(1000.0, 0.0, 0.0), read.Velocity, observer, epoch, frame);
        }
    }

    // A subclass that leaves the read of one epoch to CelestialItem
    private sealed class PlainMoon() : CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, Start);

    [Fact]
    public void Eligibility_FollowsTheReadOfTheRuntimeTypeAndTheObserver()
    {
        var earth = PlanetsAndMoons.EarthBody;
        Assert.True(earth.GM > 0.0);
        var star = new Star(4472832, "R956Star", 2.9e29, "M4V", 9.5, 0.5469759,
            Equatorial.FromRightAscensionDeclination(4.7028, 0.0819, Start), 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, Start);
        var spacecraft = new Spacecraft(-956101, "ELIGIBLE956", 100.0,
            new StateVector(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), earth, Start, Frames.Frame.ICRF));

        Assert.True(new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, Start).ReadsEphemerisFromSpice(earth));
        Assert.True(new PlainMoon().ReadsEphemerisFromSpice(earth));
        Assert.True(new Barycenter(5, Start).ReadsEphemerisFromSpice(Barycenters.SolarSystemBarycenter));
        Assert.False(new ShiftedMoon().ReadsEphemerisFromSpice(earth));
        Assert.False(star.ReadsEphemerisFromSpice(earth));
        Assert.False(spacecraft.ReadsEphemerisFromSpice(earth));
        Assert.False(new LagrangePoint(LagrangePoints.L1).ReadsEphemerisFromSpice(earth));
        Assert.False(PlanetsAndMoons.MoonBody.ReadsEphemerisFromSpice(spacecraft));
    }

    [Fact]
    public void Grid_OfAnOverrideOrAStar_IsTheirReadOfEachEpoch()
    {
        // Arrange: the Moon of an override of the read, and a star, as third bodies about the Earth
        var earth = PlanetsAndMoons.EarthBody;
        var shifted = new ShiftedMoon();
        var star = new Star(4472832, "R956Star", 2.9e29, "M4V", 9.5, 0.5469759,
            Equatorial.FromRightAscensionDeclination(4.7028, 0.0819, Start), 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, Start);
        var window = new Window(Start, Start.AddHours(2.0));
        var epochs = GridEpochs(window);

        // Act
        var cache = new PropagationEphemerisCache(window,
            new (CelestialItem, Aberration)[] { (shifted, Aberration.None), (star, Aberration.None) }, earth, GridStep);

        // Assert: each point the item's own read of its epoch
        foreach (var item in new CelestialItem[] { shifted, star })
        {
            Assert.True(cache.TryGetBody(item.NaifId, Aberration.None, out var points));
            for (int i = 0; i < epochs.Length; i++)
            {
                var read = item.GetEphemeris(epochs[i], earth, Frames.Frame.ICRF, Aberration.None);
                AssertBits(read.Position, points.Points[i].Position, $"{item.Name} at {epochs[i]}");
                AssertBits(read.Velocity, points.Points[i].Velocity, $"{item.Name} velocity at {epochs[i]}");
            }
        }
    }
}
