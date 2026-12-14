// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Surface;
using Xunit;
using StateVector = IO.Astrodynamics.OrbitalParameters.StateVector;
using Window = IO.Astrodynamics.TimeSystem.Window;

namespace IO.Astrodynamics.Tests;

/// <summary>
/// The observer of the reads by identifiers, <see cref="SpiceApi.ReadEphemeris(TimeSystem.Time, int, int, Frames.Frame, Aberration)"/>
/// and its window overload, kept per identifier while the kernel pool does not change (#975, decided by S. Guillet,
/// 2026-12-14): before, every read built it (<see cref="CelestialItem.Create"/>, 100 to 180 µs for the Moon, 40 times the
/// window read per state). The reference is the read whose observer is built for it (<see cref="SpiceApi.BuildObserver"/>,
/// the build of every read before #975, then <see cref="SpiceApi.ReadEphemerisRaw"/>, the same native read): the states and
/// the observer's data bit for bit, its instance shared within one generation of the kernel pool and new after a load.
/// The provider other than SPICE, which builds at every read, is checked in a child process
/// (<c>MemoryProviderChild.CheckReadByIdentifiersBuildsItsObserver</c>, mode <c>memory-provider</c>, run by
/// <see cref="DataProvider.MemoryDataProviderBodyTests"/>), since no test of this process sets the global provider (#631).
/// </summary>
public class SpiceApiEpochReadObserverTests : IDisposable
{
    // The frame id of the kernel the generation test loads: not defined by Data/SolarSystem (KernelShadowing), nor by the
    // other test kernels (1999989 to 1999999 are KernelLoadingTests')
    private const int GenerationFrameId = 1999988;

    private static readonly TimeSystem.Time Epoch = new(2024, 3, 1, 12, 0, 0, TimeSystem.TimeScale.TDB);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("epoch-read-observer-");

    public SpiceApiEpochReadObserverTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    public void Dispose()
    {
        foreach (var kernel in SpiceApi.Instance.GetLoadedKernels().Where(k => SpiceApi.IsSameOrInside(k.FullName, _root.FullName)))
        {
            SpiceApi.Instance.UnloadKernels(kernel);
        }

        if (_root.Exists)
        {
            _root.Delete(true);
        }
    }

    // The observers of every kind the reads build: barycentres (the SSB and the Earth's), the Sun, the Moon and the Earth, the
    // Lagrange points L1 and L2 (of their own kernels), and the site DSS-13 of the kernels
    private static readonly int[] Observers = [0, 3, 10, 301, 399, 391, 392, 399013];

    public static TheoryData<int> ObserverIds => new(Observers);

    public static TheoryData<string, Aberration> FramesAndCorrections()
    {
        var data = new TheoryData<string, Aberration>();
        foreach (var frame in new[] { "J2000", "ECLIPJ2000", "TIRS", "IAU_EARTH" })
        {
            foreach (var aberration in new[] { Aberration.None, Aberration.LT, Aberration.CnS, Aberration.XLT })
            {
                data.Add(frame, aberration);
            }
        }

        return data;
    }

    private static Frames.Frame FrameOf(string name) => name switch
    {
        "J2000" => Frames.Frame.ICRF,
        "TIRS" => Frames.Frame.TIRS,
        _ => new Frames.Frame(name)
    };

    [Theory]
    [MemberData(nameof(FramesAndCorrections))]
    public void ReadOfOneEpoch_IsTheReadWithAnObserverBuiltForIt_BitForBit(string frameName, Aberration aberration)
    {
        var frame = FrameOf(frameName);
        foreach (var observerId in Observers)
        {
            foreach (var targetId in new[] { 301, 399, 10 }.Where(t => t != observerId))
            {
                for (int k = 0; k < 3; k++)
                {
                    var epoch = Epoch.AddSeconds(26280.0 * k);
                    var read = SpiceApi.Instance.ReadEphemeris(epoch, observerId, targetId, frame, aberration);
                    var reference = SpiceApi.Instance.ReadEphemerisRaw(epoch, SpiceApi.Instance.BuildObserver(observerId), targetId, frame,
                        aberration);
                    AssertSameState(reference, read, $"{observerId} → {targetId}, {frameName}, {aberration}, {epoch}");
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(ObserverIds))]
    public void Observer_HoldsTheDataOfAnObserverBuiltForTheRead(int observerId)
    {
        var observer = SpiceApi.Instance.ReadEphemeris(Epoch, observerId, observerId == 301 ? 399 : 301, Frames.Frame.ICRF, Aberration.None).Observer;
        var built = SpiceApi.Instance.BuildObserver(observerId);

        Assert.NotSame(built, observer);
        AssertSameObserver(built, observer);
    }

    [Fact]
    public void Observer_IsOneInstanceWithinAGeneration_ForBothReads()
    {
        // Under the SPICE lock, so that no other class changes the pool between the reads (the lock is reentrant: the reads
        // take it in this thread)
        lock (SpiceApi.SyncRoot)
        {
            var first = SpiceApi.Instance.ReadEphemeris(Epoch, 301, 399, Frames.Frame.ICRF, Aberration.None);
            var second = SpiceApi.Instance.ReadEphemeris(Epoch.AddSeconds(60.0), 301, 399, Frames.Frame.ICRF, Aberration.LT);
            var window = SpiceApi.Instance.ReadEphemeris(new Window(Epoch, Epoch.AddSeconds(120.0)), 301, 399, Frames.Frame.ICRF,
                Aberration.None, TimeSpan.FromSeconds(60.0)).ToArray();

            Assert.Same(first.Observer, second.Observer);
            Assert.All(window, x => Assert.Same(first.Observer, x.Observer));
        }
    }

    [Fact]
    public void Observer_IsBuiltAgain_AfterTheKernelPoolChanges()
    {
        var kernel = TestKernelWriter.WriteFrameKernel(_root, "generation.tf", GenerationFrameId, "IOA_975_GENERATION", 10.0);
        lock (SpiceApi.SyncRoot)
        {
            var before = SpiceApi.Instance.ReadEphemeris(Epoch, 301, 399, Frames.Frame.ICRF, Aberration.None);
            long generation = SpiceApi.KernelPoolGeneration;

            // Act: a load that hands SPICE a file raises the generation
            SpiceApi.Instance.LoadKernels(kernel);
            Assert.NotEqual(generation, SpiceApi.KernelPoolGeneration);
            var loaded = SpiceApi.Instance.ReadEphemeris(Epoch, 301, 399, Frames.Frame.ICRF, Aberration.None);
            var again = SpiceApi.Instance.ReadEphemeris(Epoch, 301, 399, Frames.Frame.ICRF, Aberration.None);

            // and so does its unload
            SpiceApi.Instance.UnloadKernels(kernel);
            var unloaded = SpiceApi.Instance.ReadEphemeris(Epoch, 301, 399, Frames.Frame.ICRF, Aberration.None);

            // Assert: a new observer per generation, of the same data, the states bit for bit
            Assert.NotSame(before.Observer, loaded.Observer);
            Assert.Same(loaded.Observer, again.Observer);
            Assert.NotSame(loaded.Observer, unloaded.Observer);
            AssertSameObserver((CelestialItem)before.Observer, (CelestialItem)loaded.Observer);
            AssertSameObserver((CelestialItem)before.Observer, (CelestialItem)unloaded.Observer);
            AssertSameState(before, loaded, "after the load");
            AssertSameState(before, unloaded, "after the unload");
        }
    }

    [Fact]
    public void Observer_ThatCannotBeBuilt_ThrowsAtEveryRead()
    {
        // 987654321: an identifier of the asteroid range that neither SPICE nor Data/SolarSystem names, refused by its build (#680)
        var first = Assert.Throws<ArgumentException>(() => SpiceApi.Instance.ReadEphemeris(Epoch, 987654321, 399, Frames.Frame.ICRF, Aberration.None));
        var second = Assert.Throws<ArgumentException>(() => SpiceApi.Instance.ReadEphemeris(Epoch, 987654321, 399, Frames.Frame.ICRF, Aberration.None));
        var built = Assert.Throws<ArgumentException>(() => SpiceApi.Instance.BuildObserver(987654321));

        Assert.Equal(built.Message, first.Message);
        Assert.Equal(built.Message, second.Message);
        Assert.Equal("naifId", first.ParamName);
    }

    [Fact]
    public void Satellites_OfTheSharedObserver_ListTheItemsBuiltAboutItsStates()
    {
        lock (SpiceApi.SyncRoot)
        {
            var first = SpiceApi.Instance.ReadEphemeris(Epoch, 399, 301, Frames.Frame.ICRF, Aberration.None);
            var second = SpiceApi.Instance.ReadEphemeris(Epoch, 399, 301, Frames.Frame.ICRF, Aberration.None);
            var orbit = new StateVector(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7.5e3, 0.0), second.Observer, Epoch, Frames.Frame.ICRF);
            var spacecraft = new IO.Astrodynamics.Body.Spacecraft.Spacecraft(-975, "OBSERVER975", 1000.0, orbit);

            // Listed by the observer of the first read too: one instance (held weakly, #676)
            Assert.Contains(spacecraft, ((CelestialItem)first.Observer).Satellites);
            GC.KeepAlive(spacecraft);
        }
    }

    [Fact]
    public void ReadsFromSeveralThreads_AreTheReadWithAnObserverBuiltForIt_BitForBit()
    {
        var epochs = Enumerable.Range(0, 50).Select(i => Epoch.AddSeconds(600.0 * i)).ToArray();
        int[] observers = [301, 399, 10, 3];
        var references = observers.ToDictionary(o => o, o => epochs.Select(e =>
            SpiceApi.Instance.ReadEphemerisRaw(e, SpiceApi.Instance.BuildObserver(o), o == 301 ? 399 : 301, Frames.Frame.TIRS, Aberration.LT)).ToArray());

        Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 8 }, worker =>
        {
            int observerId = observers[worker % observers.Length];
            for (int i = 0; i < epochs.Length; i++)
            {
                var read = SpiceApi.Instance.ReadEphemeris(epochs[i], observerId, observerId == 301 ? 399 : 301, Frames.Frame.TIRS, Aberration.LT);
                AssertSameState(references[observerId][i], read, $"thread {worker}, {observerId}, {epochs[i]}");
            }
        });
    }

    // The state as a read with an observer built for it gives it: the same doubles, label, frame and observer data
    private static void AssertSameState(StateVector expected, StateVector actual, string what)
    {
        Assert.True(Bits(expected.Position).SequenceEqual(Bits(actual.Position)), $"position, {what}");
        Assert.True(Bits(expected.Velocity).SequenceEqual(Bits(actual.Velocity)), $"velocity, {what}");
        LabelAssert.Equal(expected.Epoch, actual.Epoch);
        Assert.Equal(expected.Frame.Name, actual.Frame.Name);
        Assert.Equal(expected.Observer.GetType(), actual.Observer.GetType());
        Assert.Equal(expected.Observer.NaifId, actual.Observer.NaifId);
    }

    private static IEnumerable<long> Bits(Vector3 v) => [BitConverter.DoubleToInt64Bits(v.X), BitConverter.DoubleToInt64Bits(v.Y), BitConverter.DoubleToInt64Bits(v.Z)];

    // The data of two observers of one identifier, bit for bit
    private static void AssertSameObserver(ILocalizable expected, ILocalizable actual)
    {
        Assert.Equal(expected.GetType(), actual.GetType());
        Assert.Equal(expected.NaifId, actual.NaifId);
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected.GM), BitConverter.DoubleToInt64Bits(actual.GM));
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected.Mass), BitConverter.DoubleToInt64Bits(actual.Mass));
        switch (expected)
        {
            case CelestialBody body:
            {
                var other = (CelestialBody)actual;
                Assert.True(Bits(body.Radii).SequenceEqual(Bits(other.Radii)));
                Assert.Equal(body.Frame.Name, other.Frame.Name);
                Assert.Equal(BitConverter.DoubleToInt64Bits(body.SphereOfInfluence), BitConverter.DoubleToInt64Bits(other.SphereOfInfluence));
                Assert.Equal(BitConverter.DoubleToInt64Bits(body.J2), BitConverter.DoubleToInt64Bits(other.J2));
                break;
            }
            case Site site:
            {
                var other = (Site)actual;
                Assert.Equal(site.CelestialBody.NaifId, other.CelestialBody.NaifId);
                Assert.True(Bits(site.InitialOrbitalParameters.ToStateVector().Position).SequenceEqual(Bits(other.InitialOrbitalParameters.ToStateVector().Position)));
                return;
            }
        }

        var orbit = ((CelestialItem)expected).InitialOrbitalParameters;
        var otherOrbit = ((CelestialItem)actual).InitialOrbitalParameters;
        Assert.Equal(orbit == null, otherOrbit == null);
        if (orbit != null)
        {
            Assert.Equal(orbit, otherOrbit);
        }
    }
}
