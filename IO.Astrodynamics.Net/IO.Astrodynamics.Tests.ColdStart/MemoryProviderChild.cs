// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.DataProvider;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Maneuver.Lambert;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using BodyInfo = IO.Astrodynamics.DataProvider.CelestialBodyInfo;

namespace IO.Astrodynamics.Tests.ColdStart;

/// <summary>
/// The mode <c>memory-provider</c> of the child process (#680): the library on a <see cref="MemoryDataProvider"/> set as
/// the global provider, which the test process never does (#631: an object another test class builds during the swap, and a
/// static frame first built during it, keep the provider for the whole process).
/// </summary>
/// <remarks>
/// <para>
/// The provider's missing data throw <see cref="InvalidOperationException"/>, as SPICE's do (#668, C10), and the library's
/// handlers of missing data catch that type: a body whose barycentre's data the provider lacks builds without an orbit and
/// with an infinite sphere of influence, as the Earth built on SPICE outside de440s, and the orientation cache of a
/// propagation over a memory frame whose entries do not reach its buffer points keeps those points unavailable. Before
/// #680 the provider threw <see cref="KeyNotFoundException"/> and <see cref="ArgumentException"/>, which nothing caught.
/// The information of an unknown identifier is a bad argument, not missing data (#680, decided by S. Guillet, 2026-11-14):
/// <see cref="MemoryDataProvider.GetCelestialBodyInfo"/>, <c>new CelestialBody(id)</c> and
/// <see cref="CelestialItem.Create"/> of an identifier the provider has no information on throw the
/// <see cref="ArgumentException"/> naming <c>naifId</c> that the SPICE provider throws for the same identifiers, checked
/// against SPICE, the reference, before the swap; a body whose barycentre's information the provider lacks still builds
/// without an orbit, as on SPICE, which names every barycentre. A Lagrange point (391 to 395) is no unknown identifier for
/// <see cref="CelestialItem.Create"/>, which reads its state at J2000 TDB and not its information: the point builds on both
/// providers, without an orbit where that state is missing, as SPICE's L3, whose state its kernels lack, and a read of it at
/// an epoch without its state throws <see cref="InvalidOperationException"/> (#862, decided by S. Guillet, 2026-12-05:
/// before, <see cref="CelestialItem.Create"/> threw for the missing state at J2000).
/// </para>
/// <para>
/// The kernels are loaded and the static frames built under SPICE first, the reference: the Earth built at 1500-01-01,
/// outside de440s, has a null orbit and an infinite sphere of influence. Exit 0 when every check holds, 1 with the failed
/// check or the exception on the standard error. The measured figures are written to the standard output as
/// <c>MEASURE</c> lines, which the test writes to its output.
/// </para>
/// </remarks>
internal static class MemoryProviderChild
{
    // The angle between the cache's orientation and the closed form at t0 + 1830 s, between two grid points: 1.149e-16 rad,
    // the same on Linux x64, Windows x64 and macOS arm64 (#680, CI run 43595573884, 2026-11-14); twice the worst, rounded
    // up at the second significant digit
    private const double CacheTolerance = 2.3e-16;

    private static readonly Time T0 = new(2024, 6, 21, 12, 0, 0, TimeScale.TDB);

    private static readonly BodyInfo EarthInfo = new(399, "EARTH", 10, 3, new Vector3(6378137.0, 6378137.0, 6356752.0), 3.986004418e14, "ITRF93",
        13000, 1.08e-3, 0.0, 0.0);

    private static readonly BodyInfo EarthBarycenterInfo = new(3, "EARTH BARYCENTER", 0, 0, new Vector3(0.0, 0.0, 0.0), 4.0350323550225975e14, "",
        0, 0.0, 0.0, 0.0);

    private static readonly BodyInfo SsbInfo = new(0, "SOLAR SYSTEM BARYCENTER", 0, 0, new Vector3(0.0, 0.0, 0.0), 1.3289e20, "", 0, 0.0, 0.0, 0.0);

    private static readonly BodyInfo SunInfo = new(10, "SUN", 0, 0, new Vector3(696000000.0, 696000000.0, 696000000.0), 1.32712440041e20, "IAU_SUN",
        10010, 0.0, 0.0, 0.0);

    private static readonly BodyInfo MoonInfo = new(301, "MOON", 399, 3, new Vector3(1737400.0, 1737400.0, 1737400.0), 4.9e12, "IAU_MOON", 31001,
        0.0, 0.0, 0.0);

    internal static int Run(string kernels)
    {
        try
        {
            SpiceApi.Instance.LoadKernels(new DirectoryInfo(kernels));
            // The static frames capture the provider when they are built: built here, under SPICE
            GC.KeepAlive(Frame.ICRF);
            GC.KeepAlive(Frame.ECLIPJ2000);

            // The reference: SPICE outside de440s
            var early = new Time(1500, 1, 1, 0, 0, 0, TimeScale.TDB);
            CheckWithoutOrbit("SPICE, the Earth at 1500", new CelestialBody(399, Frame.ICRF, early));
            // The reference of the unknown ids: what SPICE throws for each, through each public path
            var spiceUnknownIds = ThrownByUnknownIds(new SpiceDataProvider());
            // The reference of the Lagrange points, which CelestialItem.Create builds without reading their information
            var spiceLagrangeIds = ThrownByIds(new SpiceDataProvider(), LagrangeIds);
            var spiceLagrangePoints = BuiltLagrangePoints();

            // The Earth's info only; then with its barycentre's and the SSB's, no state
            CheckWithoutOrbit("memory, the Earth's info only", Build(399, T0, EarthInfo));
            CheckWithoutOrbit("memory, the Earth's barycentre's info", Build(399, T0, EarthInfo, EarthBarycenterInfo));
            CheckWithoutOrbit("memory, three infos, no state", Build(399, T0, EarthInfo, EarthBarycenterInfo, SsbInfo));

            // States of the Earth, its barycentre and the Sun over one hour: built a day earlier, without an orbit; within the hour, with
            // one (the data path works, so the null orbit comes from the missing data)
            var provider = Provider(EarthInfo, EarthBarycenterInfo, SsbInfo, SunInfo);
            foreach (var t in new[] { T0, T0.AddSeconds(3600.0) })
            {
                provider.AddStateVector(3, t, new StateVector(new Vector3(1.5e11, 0.0, 0.0), new Vector3(0.0, 3.0e4, 0.0),
                    new Barycenter(0, t), t, Frame.ICRF));
                provider.AddStateVector(10, t, new StateVector(Vector3.Zero, Vector3.Zero, new Barycenter(0, t), t, Frame.ICRF));
                provider.AddStateVector(399, t, new StateVector(new Vector3(1.5e11 + 4.6e6, 0.0, 0.0), new Vector3(0.0, 3.0e4 + 12.0, 0.0),
                    new Barycenter(0, t), t, Frame.ICRF));
            }

            Configuration.Instance.SetDataProvider(provider);
            CheckWithoutOrbit("memory, a day before the stored states", new CelestialBody(399, Frame.ICRF, T0.AddDays(-1.0)));
            var within = new CelestialBody(399, Frame.ICRF, T0);
            Check("memory, at a stored state, the orbit", within.InitialOrbitalParameters != null);
            Check("memory, at a stored state, a finite sphere of influence", double.IsFinite(within.SphereOfInfluence));
            Check("memory, at a stored state, the position about the barycentre",
                within.InitialOrbitalParameters.ToStateVector().Position == new Vector3(4.6e6, 0.0, 0.0));
            CheckPropagationWithoutOrientations(within);
            CheckEphemerisCacheReadsEachEpoch(within);
            CheckReadByIdentifiersBuildsItsObserver();

            // The Moon with its own info only
            CheckWithoutOrbit("memory, the Moon's info only", Build(301, T0, MoonInfo));

            CheckUnknownIds(spiceUnknownIds);
            CheckLagrangeIds(spiceLagrangeIds, spiceLagrangePoints);
            CheckOrientationCache();
            CheckUsersOfAGmThatIsNotAboveZero();
            CheckTopocentricState();
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"memory-provider threw: {e}");
            return 1;
        }
    }

    private static MemoryDataProvider Provider(params BodyInfo[] infos)
    {
        var provider = new MemoryDataProvider();
        provider.AddCelestialBodyInfo(infos);
        return provider;
    }

    private static CelestialBody Build(int naifId, Time epoch, params BodyInfo[] infos)
    {
        Configuration.Instance.SetDataProvider(Provider(infos));
        return new CelestialBody(naifId, Frame.ICRF, epoch);
    }

    private static void CheckWithoutOrbit(string label, CelestialBody body)
    {
        Check($"{label}, no orbit", body.InitialOrbitalParameters == null);
        Check($"{label}, infinite sphere of influence", double.IsPositiveInfinity(body.SphereOfInfluence));
    }

    // The ids neither provider has information on, the list of MemoryDataProviderTests.UnknownIdValues: celestial ids SPICE
    // does not name (#672), then a spacecraft's, an id from 11 to 100, and 1000
    private static readonly int[] UnknownIds = [398, 12345678, 2000003, 99999999, -12345, 50, 1000];

    // The public paths through which an id reaches the body information: the read of the provider, the global one's when it
    // is set, and the constructors that read the global provider
    private static readonly (string Path, Func<IDataProvider, int, object> Read)[] UnknownIdPaths =
    [
        ("GetCelestialBodyInfo", (provider, id) => provider.GetCelestialBodyInfo(id)),
        ("new CelestialBody", (_, id) => new CelestialBody(id)),
        ("CelestialItem.Create", (_, id) => CelestialItem.Create(id))
    ];

    // The Lagrange points L1 to L5: SPICE names none of them (Data/SolarSystem), and its kernels hold the states of all but
    // L3 (no L3_de431.bsp)
    private static readonly int[] LagrangeIds = [391, 392, 393, 394, 395];

    private const int L3 = 393;

    // Under the global provider, whether the point CelestialItem.Create builds for each Lagrange id has an orbit, and the
    // exception of its read from the solar system barycentre at T0, null for none
    private static Dictionary<int, (bool HasOrbit, Exception Read)> BuiltLagrangePoints()
    {
        var points = new Dictionary<int, (bool HasOrbit, Exception Read)>();
        foreach (int id in LagrangeIds)
        {
            var point = CelestialItem.Create(id);
            Exception read = null;
            try
            {
                point.GetEphemeris(T0, new Barycenter(0), Frame.ICRF, Aberration.None);
            }
            catch (Exception e)
            {
                read = e;
            }

            points[id] = (point.InitialOrbitalParameters != null, read);
        }

        return points;
    }

    private static Dictionary<(int Id, string Path), Exception> ThrownByUnknownIds(IDataProvider provider) =>
        ThrownByIds(provider, UnknownIds);

    // The exception each path throws for each id, null for none; the global provider is the one given
    private static Dictionary<(int Id, string Path), Exception> ThrownByIds(IDataProvider provider, int[] ids)
    {
        var thrown = new Dictionary<(int Id, string Path), Exception>();
        foreach (int id in ids)
        {
            foreach (var (path, read) in UnknownIdPaths)
            {
                try
                {
                    read(provider, id);
                    thrown[(id, path)] = null;
                }
                catch (Exception e)
                {
                    thrown[(id, path)] = e;
                }
            }
        }

        return thrown;
    }

    private static string Describe(Exception e) => e switch
    {
        null => "no exception",
        ArgumentException argument => $"{e.GetType().Name} ({argument.ParamName})",
        _ => $"{e.GetType().Name}: {e.Message}"
    };

    // #680, decided by S. Guillet, 2026-11-14: a bad argument gives ArgumentException. On a memory provider holding the
    // Earth's, its barycentre's, the SSB's and the Sun's information, each unknown id throws through each path the
    // exception type and the parameter name SPICE throws, the reference: ArgumentException naming naifId (#672)
    private static void CheckUnknownIds(Dictionary<(int Id, string Path), Exception> spice)
    {
        var provider = Provider(EarthInfo, EarthBarycenterInfo, SsbInfo, SunInfo);
        Configuration.Instance.SetDataProvider(provider);
        var memory = ThrownByUnknownIds(provider);
        foreach (var (key, reference) in spice)
        {
            var thrown = memory[key];
            Check($"unknown id {key.Id}, {key.Path}: SPICE {Describe(reference)}",
                reference?.GetType() == typeof(ArgumentException) && ((ArgumentException)reference).ParamName == "naifId");
            Check($"unknown id {key.Id}, {key.Path}: memory {Describe(thrown)}, SPICE {Describe(reference)}",
                thrown?.GetType() == reference.GetType() && ((ArgumentException)thrown).ParamName == ((ArgumentException)reference).ParamName);
        }
    }

    // A Lagrange point is no unknown id for CelestialItem.Create, which builds a LagrangePoint from the Earth barycentre and
    // the point's state at J2000 TDB without reading the point's information: its missing state is missing data.
    // GetCelestialBodyInfo and new CelestialBody of an id SPICE does not name throw ArgumentException naming naifId on both
    // providers; Create builds every point on both providers (#862, decided by S. Guillet, 2026-12-05: before, it threw
    // InvalidOperationException where the state at J2000 was missing, #680 review, 2026-11-14), with its orbit on SPICE
    // where its kernels hold its state, without one where they do not (L3) and for every point on a memory provider without
    // their states, as a planet the kernels do not chain to its barycentre; a read of the point at an epoch without its state
    // throws InvalidOperationException on both, SPICE's for L3. The static barycentres were built under SPICE by the
    // reference
    private static void CheckLagrangeIds(Dictionary<(int Id, string Path), Exception> spice,
        Dictionary<int, (bool HasOrbit, Exception Read)> spicePoints)
    {
        var provider = Provider(EarthInfo, EarthBarycenterInfo, SsbInfo, SunInfo);
        Configuration.Instance.SetDataProvider(provider);
        var memory = ThrownByIds(provider, LagrangeIds);
        var memoryPoints = BuiltLagrangePoints();
        foreach (var (key, reference) in spice)
        {
            var thrown = memory[key];
            if (key.Path == "CelestialItem.Create")
            {
                var (spiceOrbit, spiceRead) = spicePoints[key.Id];
                var (memoryOrbit, memoryRead) = memoryPoints[key.Id];
                Check($"Lagrange id {key.Id}, {key.Path}: SPICE {Describe(reference)}", reference == null);
                Check($"Lagrange id {key.Id}, {key.Path}: memory without its state {Describe(thrown)}", thrown == null);
                Check($"Lagrange id {key.Id}, {key.Path}: SPICE {(spiceOrbit ? "with" : "without")} an orbit", spiceOrbit == (key.Id != L3));
                Check($"Lagrange id {key.Id}, {key.Path}: memory without its state, without an orbit", !memoryOrbit);
                // SPICE's missing state is a SpiceException, an InvalidOperationException (R03 of #668)
                Check($"Lagrange id {key.Id}, read at {T0}: SPICE {Describe(spiceRead)}",
                    spiceRead?.GetType() == (key.Id == L3 ? typeof(SpiceException) : null));
                Check($"Lagrange id {key.Id}, read at {T0}: memory without its state {Describe(memoryRead)}, SPICE without L3's state " +
                      $"{Describe(spicePoints[L3].Read)}",
                    memoryRead?.GetType() == typeof(InvalidOperationException) && spicePoints[L3].Read is InvalidOperationException);
                continue;
            }

            Check($"Lagrange id {key.Id}, {key.Path}: SPICE {Describe(reference)}",
                reference?.GetType() == typeof(ArgumentException) && ((ArgumentException)reference).ParamName == "naifId");
            Check($"Lagrange id {key.Id}, {key.Path}: memory {Describe(thrown)}, SPICE {Describe(reference)}",
                thrown?.GetType() == reference.GetType() && ((ArgumentException)thrown).ParamName == ((ArgumentException)reference).ParamName);
        }
    }

    // Two orientations of a frame an hour apart, rotations of 0.1 and 0.7 rad about one fixed axis: the cache over that hour
    // reads its buffer points (two grid steps before the start and after the end) outside the entries; at t0 + 1830 s,
    // between two grid points, its orientation is the rotation of 0.1 + 0.6 · 1830 / 3600 rad about the axis (the exact SLERP
    // of the provider, #548), the closed form
    private static void CheckOrientationCache()
    {
        var provider = new MemoryDataProvider();
        Configuration.Instance.SetDataProvider(provider);
        var frame = new Frame("MEMORY_CACHE_FRAME");
        var axis = new Vector3(0.3, -0.2, 0.9) / new Vector3(0.3, -0.2, 0.9).Magnitude();
        var end = T0.AddSeconds(3600.0);
        provider.AddStateOrientationToIcrf(frame, T0, new StateOrientation(new Quaternion(axis, 0.1), Vector3.Zero, T0, frame));
        provider.AddStateOrientationToIcrf(frame, end, new StateOrientation(new Quaternion(axis, 0.7), Vector3.Zero, end, frame));

        var cache = new PropagationFrameOrientationCache(new Window(T0, end), frame, TimeSpan.FromSeconds(60.0));

        var rotation = cache.GetOrientation(T0.AddSeconds(1830.0)).Rotation;
        var expected = new Quaternion(axis, 0.1 + 0.6 * 1830.0 / 3600.0);
        var delta = rotation * expected.Conjugate();
        double angle = 2.0 * System.Math.Atan2(delta.VectorPart.Magnitude(), System.Math.Abs(delta.W));
        Console.WriteLine($"MEASURE #680 orientation cache over a memory frame at t0 + 1830 s: {angle:E3} rad");
        Check($"the cache's orientation within {CacheTolerance:E1} rad of the closed form ({angle:E3} rad)", angle <= CacheTolerance);
    }

    // A propagation about an Earth whose frame, ITRF93, has no orientation in the provider (#595): a point mass reads no
    // orientation and runs; drag reads it and its propagator throws the provider's ArgumentException when it is built, as
    // every propagator did before #595, which read the grid when it was built whatever its forces
    private static void CheckPropagationWithoutOrientations(CelestialBody earth)
    {
        var window = new Window(T0, T0.AddSeconds(1800.0));
        Spacecraft NewSpacecraft(int naifId) => new(naifId, $"MEM{-naifId}", 100.0,
            new StateVector(new Vector3(6878137.0, 0.0, 0.0), new Vector3(0.0, 7612.6, 0.0), earth, T0, Frame.ICRF));
        var options = new PropagationOptions
        {
            CovariancePropagation = IO.Astrodynamics.Propagator.Variational.CovariancePropagationOptions.None
        };

        var pointMass = new CentralBodyPropagator(window, NewSpacecraft(-595901), options);
        var solution = pointMass.Propagate();
        double radius = solution.GetStateVector(window.EndDate).Position.Magnitude();
        Check($"#595 memory, a point mass about a frame without orientations runs, reading none ({radius:F0} m)",
            !pointMass.FrameOrientationCache.IsBuilt && radius > 6.0e6 && radius < 8.0e6);

        try
        {
            _ = new CentralBodyPropagator(window, NewSpacecraft(-595902), options with { AtmosphericDrag = true });
            Check("#595 memory, drag about a frame without orientations throws when its propagator is built", false);
        }
        catch (ArgumentException e)
        {
            Check($"#595 memory, drag about a frame without orientations throws ArgumentException when its propagator is built ({e.Message.Split('\n')[0]})",
                e.Message.Contains("ITRF93"));
        }
    }

    // #956: the grid of the ephemeris cache of a propagation is read in chunks through SPICE only where the read of one epoch
    // is SPICE's alone; a body of a memory provider is read epoch by epoch, each point bit for bit the read of its epoch
    private static void CheckEphemerisCacheReadsEachEpoch(CelestialBody earth)
    {
        var sun = new CelestialBody(10, Frame.ICRF, T0);
        var window = new Window(T0.AddSeconds(300.0), T0.AddSeconds(3300.0));
        var cache = new PropagationEphemerisCache(window, new (CelestialItem, Aberration)[] { (sun, Aberration.None) }, earth,
            TimeSpan.FromSeconds(60.0));
        bool same = cache.TryGetBody(10, Aberration.None, out var points);
        long origin = window.StartDate.DateTime.Ticks - 4 * TimeSpan.FromSeconds(60.0).Ticks;
        for (int i = 0; same && i < points.Points.Length; i++)
        {
            var epoch = new Time(new DateTime(origin + i * TimeSpan.FromSeconds(60.0).Ticks), TimeScale.TDB);
            var read = sun.GetEphemeris(epoch, earth, Frame.ICRF, Aberration.None);
            same = SameBits(read.Position, points.Points[i].Position) && SameBits(read.Velocity, points.Points[i].Velocity);
        }

        Check("#956 memory, the Sun is not read through SPICE's chunks", !sun.ReadsEphemerisFromSpice(earth));
        Check("#956 memory, every point of the ephemeris cache is the read of its epoch", same);
    }

    private static bool SameBits(Vector3 a, Vector3 b) =>
        BitConverter.DoubleToInt64Bits(a.X) == BitConverter.DoubleToInt64Bits(b.X) &&
        BitConverter.DoubleToInt64Bits(a.Y) == BitConverter.DoubleToInt64Bits(b.Y) &&
        BitConverter.DoubleToInt64Bits(a.Z) == BitConverter.DoubleToInt64Bits(b.Z);

    // #935, decided by S. Guillet, 2026-12-07: a natural body keeps the GM its data provider gives, as it keeps a GM of 0,
    // and that GM is refused where it is used, each user "not finite and above 0". A body whose information gives a GM of
    // NaN, +Infinity, -Infinity or a negative value (a body built from custom parameters can no longer have one since #929,
    // which refuses its mass) builds with that GM and its mass GM / G; the conversions and the two-body motion about it
    // (#863), the Lambert solver and Gauss's method (#913) refuse it with the InvalidOperationException of the conversions,
    // naming the centre, its id and its BODYnnn_GM, before any state or observation is read (the states and the observer are
    // about the centre itself, whose state the provider does not hold); a propagation about it with the ArgumentException
    // (spacecraft) of its central body, and an impulse given it as maneuverCenter with the InvalidOperationException of the
    // maneuver checks, when the propagator is built (#863)
    private static void CheckUsersOfAGmThatIsNotAboveZero()
    {
        foreach (double gm in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -3.986004418e14 })
        {
            var centre = Build(399, T0, EarthInfo with { GM = gm }, EarthBarycenterInfo);
            string label = $"#935 memory, a centre of GM {gm.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}";
            Check($"{label}, its GM kept", centre.GM.Equals(gm));
            Check($"{label}, its mass GM / G", centre.Mass.Equals(gm / Constants.GravitationalConstant));
            var start = new StateVector(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7.5e3, 0.0), centre, T0, Frame.ICRF);
            var end = new StateVector(new Vector3(0.0, 7.0e6, 0.0), new Vector3(-7.5e3, 0.0, 0.0), centre, T0.AddSeconds(3000.0), Frame.ICRF);
            var elements = new KeplerianElements(7.0e6, 0.01, 0.5, 0.0, 0.0, 0.0, centre, T0, Frame.ICRF);
            CheckGravitationalParameterError($"{label}, a state's Keplerian elements", centre, "the elements of a state", () => start.ToKeplerianElements());
            CheckGravitationalParameterError($"{label}, a state's equinoctial elements", centre, "the equinoctial elements", () => start.ToEquinoctial());
            CheckGravitationalParameterError($"{label}, the state of elements", centre, "the state of the elements", () => elements.ToStateVector());
            CheckGravitationalParameterError($"{label}, the two-body motion of a state", centre, "the two-body motion", () => start.AtEpoch(T0.AddSeconds(600.0)));
            // An ellipse moves at its mean motion, which reads the GM
            CheckGravitationalParameterError($"{label}, the two-body motion of elements", centre, "the mean motion", () => elements.AtEpoch(T0.AddSeconds(600.0)));
            CheckGravitationalParameterError($"{label}, the period", centre, "the period", () => elements.Period());
            CheckGravitationalParameterError($"{label}, the mean motion", centre, "the mean motion", () => elements.MeanMotion());
            CheckGravitationalParameterError($"{label}, the Lambert solver", centre, "the Lambert solver",
                () => new LambertSolver().Solve(false, start, end, centre, 0));
            CheckGravitationalParameterError($"{label}, Gauss's method", centre, "Gauss's method",
                () => InitialOrbitDetermination.CreateFromGaussMethod(Equatorial.FromRightAscensionDeclination(0.1, 0.2, T0),
                    Equatorial.FromRightAscensionDeclination(0.15, 0.22, T0.AddSeconds(120.0)),
                    Equatorial.FromRightAscensionDeclination(0.2, 0.24, T0.AddSeconds(240.0)), centre, centre, 4.2e7));

            var window = new Window(T0, T0.AddSeconds(1800.0));
            var options = new PropagationOptions
            {
                CovariancePropagation = IO.Astrodynamics.Propagator.Variational.CovariancePropagationOptions.None
            };
            try
            {
                _ = new CentralBodyPropagator(window, new Spacecraft(-935001, "GM935A", 100.0, start), options);
                Check($"{label}, a propagation about it throws", false);
            }
            catch (ArgumentException e) when (e.GetType() == typeof(ArgumentException))
            {
                Check($"{label}, a propagation about it: ArgumentException (spacecraft) naming the centre and its GM",
                    e.ParamName == "spacecraft" && e.Message.Contains($"{centre.Name} ({centre.NaifId}) has a GM of") &&
                    e.Message.Contains($"BODY{centre.NaifId}_GM"));
            }

            // An impulse about a centre of the right GM, given this centre as maneuverCenter: the Moon of that GM
            var earth = Build(399, T0, EarthInfo, EarthBarycenterInfo, MoonInfo with { GM = gm });
            var moon = new CelestialBody(301, Frame.ICRF, T0);
            Check($"{label}, the Moon of that GM", moon.GM.Equals(gm));
            var spacecraft = new Spacecraft(-935002, "GM935B", 1000.0,
                new StateVector(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7.5e3, 0.0), earth, T0, Frame.ICRF));
            var tank = spacecraft.AddFuelTank(new FuelTank("tank", 1000.0, 1000.0));
            spacecraft.AddEngine(new Engine("engine", 300.0, 10.0, tank));
            spacecraft.SetManeuvers(new IO.Astrodynamics.Maneuver.ApogeeHeightManeuver(8.0e6, null, T0, TimeSpan.Zero, moon));
            try
            {
                _ = new CentralBodyPropagator(window, spacecraft, options);
                Check($"{label}, an impulse given it as maneuverCenter throws", false);
            }
            catch (InvalidOperationException e) when (e.GetType() == typeof(InvalidOperationException))
            {
                Check($"{label}, an impulse given it as maneuverCenter: InvalidOperationException naming the centre and its BODY301_GM",
                    e.Message.Contains("ApogeeHeightManeuver") && e.Message.Contains($"{moon.Name} (301)") && e.Message.Contains("BODY301_GM"));
            }
        }

        CheckThirdBodiesOfAGmThatIsNotAboveZero();
    }

    // The integrators of the third-body checks: RK7(8) at its defaults and at a fixed step of 10 s
    private static readonly (string Name, IO.Astrodynamics.Propagator.Integrators.RK78IntegratorOptions Options)[] ThirdBodyIntegrators =
    [
        ("RK7(8)", IO.Astrodynamics.Propagator.Integrators.RK78IntegratorOptions.Default),
        ("fixed-step RK7(8)", new IO.Astrodynamics.Propagator.Integrators.RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(10.0) })
    ];

    // The states of the third-body checks, about the solar system barycentre every 300 s from T0 - 1800 s to T0 + 5400 s:
    // the Earth and its barycentre on straight lines, the Sun at rest, the Moon on a circle of 384400 km about the Earth; set
    // as the global provider, which the barycentre of the states reads
    private static void SetThirdBodyProvider(double moonGm)
    {
        var provider = Provider(EarthInfo, EarthBarycenterInfo, SsbInfo, SunInfo, MoonInfo with { GM = moonGm });
        Configuration.Instance.SetDataProvider(provider);
        const double omega = 2.6617e-6;
        const double moonRadius = 3.844e8;
        for (double dt = -1800.0; dt <= 5400.0; dt += 300.0)
        {
            var t = T0.AddSeconds(dt);
            var ssb = new Barycenter(0, t);
            var earthPosition = new Vector3(1.5e11, 3.0e4 * dt, 0.0);
            var earthVelocity = new Vector3(0.0, 3.0e4, 0.0);
            provider.AddStateVector(3, t, new StateVector(earthPosition + new Vector3(-4.6e6, 0.0, 0.0), earthVelocity, ssb, t, Frame.ICRF));
            provider.AddStateVector(10, t, new StateVector(Vector3.Zero, Vector3.Zero, ssb, t, Frame.ICRF));
            provider.AddStateVector(399, t, new StateVector(earthPosition, earthVelocity, ssb, t, Frame.ICRF));
            double angle = omega * dt;
            provider.AddStateVector(301, t, new StateVector(
                earthPosition + new Vector3(moonRadius * System.Math.Cos(angle), moonRadius * System.Math.Sin(angle), 0.0),
                earthVelocity + new Vector3(-moonRadius * omega * System.Math.Sin(angle), moonRadius * omega * System.Math.Cos(angle), 0.0),
                ssb, t, Frame.ICRF));
        }
    }

    // #940, decided by S. Guillet, 2026-12-07: a third body whose GM is NaN, +Infinity, -Infinity or negative is refused at the
    // start of the run, before its re-arm, with an ArgumentException naming the parameter that carries the bodies (options for
    // PropagationOptions.ThirdBodies and the bodies of a scenario, config for a Monte Carlo campaign, integrator for the
    // third-body forces of an integrator), the message naming the body, its id, its GM and its BODYnnn_GM; on every path, both
    // integrators, SSB mode included, nothing changed. A third body of GM 0 is accepted, its run bit for bit the run without it
    private static void CheckThirdBodiesOfAGmThatIsNotAboveZero()
    {
        var window = new Window(T0, T0.AddSeconds(1800.0));
        foreach (double gm in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -4.9e12 })
        {
            string label = $"#940 memory, a third body of GM {gm.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}";
            SetThirdBodyProvider(gm);
            var earth = new CelestialBody(399, Frame.ICRF, T0);
            var moon = new CelestialBody(301, Frame.ICRF, T0);
            Check($"{label}, the Moon of that GM", moon.GM.Equals(gm));
            foreach (var (integratorName, integratorOptions) in ThirdBodyIntegrators)
            {
                string run = $"{label}, {integratorName}";
                var options = new PropagationOptions
                {
                    Integrator = integratorOptions,
                    CovariancePropagation = IO.Astrodynamics.Propagator.Variational.CovariancePropagationOptions.None
                };
                var withMoon = options with { ThirdBodies = [moon] };

                // A spacecraft propagated once without the Moon: a refused run leaves it as that run left it
                var spacecraft = new Spacecraft(-940001, "TB940A", 100.0,
                    new StateVector(new Vector3(6878137.0, 0.0, 0.0), new Vector3(0.0, 7612.6, 0.0), earth, T0, Frame.ICRF));
                // (the re-arm drops the solution, which a refused run keeps by instance)
                var published = spacecraft.Propagate(window, options);
                void Unchanged(string path) => Check($"{run}, {path}: the spacecraft not re-armed",
                    spacecraft.IsPropagated && ReferenceEquals(spacecraft.LastPropagation, published));

                ExpectThirdBodyError($"{run}, CentralBodyPropagator of options", moon, "options",
                    () => new CentralBodyPropagator(window, spacecraft, withMoon));
                Unchanged("CentralBodyPropagator of options");
                ExpectThirdBodyError($"{run}, Spacecraft.Propagate", moon, "options", () => spacecraft.Propagate(window, withMoon));
                Unchanged("Spacecraft.Propagate");

                // A batch records the refusal of its task, the spacecraft unchanged
                var batch = BatchPropagator.Propagate([new PropagationTask(spacecraft, window, withMoon)]);
                ExpectThirdBodyError($"{run}, PropagationTask in a batch", moon, "options",
                    () => throw batch.Results[0].Error ?? new InvalidOperationException("no error"));
                Unchanged("PropagationTask in a batch");

                // The integrator with its forces: its constructor, then a run whose integrator was given the force after it
                var integrator = integratorOptions.CreateIntegrator();
                integrator.AddForce(new IO.Astrodynamics.Propagator.Forces.GravitationalAcceleration(earth));
                integrator.AddForce(new IO.Astrodynamics.Propagator.Forces.ThirdBodyPerturbation(moon, earth));
                ExpectThirdBodyError($"{run}, CentralBodyPropagator of an integrator", moon, "integrator",
                    () => new CentralBodyPropagator(window, spacecraft, integrator));
                Unchanged("CentralBodyPropagator of an integrator");
                var later = integratorOptions.CreateIntegrator();
                later.AddForce(new IO.Astrodynamics.Propagator.Forces.GravitationalAcceleration(earth));
                var propagator = new CentralBodyPropagator(window, spacecraft, later);
                later.AddForce(new IO.Astrodynamics.Propagator.Forces.ThirdBodyPerturbation(moon, earth));
                ExpectThirdBodyError($"{run}, PropagatorBase.Propagate", moon, "integrator", () => propagator.Propagate());
                Unchanged("PropagatorBase.Propagate");

                // A scenario: its bodies, or PropagationOptions.ThirdBodies, before anything runs, its star included
                foreach (bool listedInOptions in new[] { false, true })
                {
                    string path = listedInOptions ? "Scenario.Simulate of ThirdBodies" : "Scenario.Simulate of its bodies";
                    var scenario = new IO.Astrodynamics.Mission.Scenario("TB940", new IO.Astrodynamics.Mission.Mission("TB940"), window);
                    var star = new Star(940, "STAR940", 1e30, "spec", 2, 0.3792, Equatorial.FromRightAscensionDeclination(1, 1, T0),
                        0.1, 0.1, 0, 0, 0, 0, T0);
                    scenario.AddStar(star);
                    scenario.AddSpacecraft(spacecraft);
                    if (!listedInOptions)
                    {
                        scenario.AddCelestialItem(moon);
                    }

                    ExpectThirdBodyError($"{run}, {path}", moon, "options",
                        () => scenario.Simulate(listedInOptions ? withMoon : options));
                    Check($"{run}, {path}: not simulated, no star propagated", !scenario.IsSimulated && !star.IsPropagated);
                    Unchanged(path);
                }

                // A Monte Carlo campaign, before it samples (the template carries no covariance, which it reads after)
                ExpectThirdBodyError($"{run}, MonteCarloPropagator", moon, "config",
                    () => IO.Astrodynamics.Propagator.MonteCarlo.MonteCarloPropagator.Propagate(
                        new IO.Astrodynamics.Propagator.MonteCarlo.MonteCarloConfiguration
                        {
                            RunCount = 2, Seed = 940, TemplateSpacecraft = spacecraft, Window = window,
                            StatisticsStep = TimeSpan.FromSeconds(60.0), Propagation = withMoon
                        }));
                Unchanged("MonteCarloPropagator");

                // SSB mode: the bodies listed about the Sun
                var heliocentric = new Spacecraft(-940002, "TB940B", 100.0,
                    new StateVector(new Vector3(1.5e11, 1.0e9, 0.0), new Vector3(0.0, 2.9e4, 0.0), new Barycenter(0, T0), T0, Frame.ICRF));
                ExpectThirdBodyError($"{run}, SSB mode", moon, "options", () => heliocentric.Propagate(window, withMoon));
                Check($"{run}, SSB mode: the spacecraft not propagated", !heliocentric.IsPropagated);
            }
        }

        // A third body of GM 0, a body of the kernels without BODYnnn_GM, or of -0: accepted, a point-mass run with it bit for
        // bit the run without it, about the Earth and in SSB mode, under RK7(8), through the options, an integrator
        // with its forces and a scenario
        foreach (double zero in new[] { 0.0, -0.0 })
        {
            SetThirdBodyProvider(zero);
            string value = zero.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            var earthOfZero = new CelestialBody(399, Frame.ICRF, T0);
            var moonOfZero = new CelestialBody(301, Frame.ICRF, T0);
            foreach (var (integratorName, integratorOptions) in ThirdBodyIntegrators)
            {
                var options = new PropagationOptions
                {
                    Integrator = integratorOptions,
                    CovariancePropagation = IO.Astrodynamics.Propagator.Variational.CovariancePropagationOptions.None
                };
                foreach (var (mode, initial) in new (string, Func<StateVector>)[]
                         {
                             ("about the Earth", () => new StateVector(new Vector3(6878137.0, 0.0, 0.0), new Vector3(0.0, 7612.6, 0.0), earthOfZero, T0,
                                 Frame.ICRF)),
                             ("SSB mode", () => new StateVector(new Vector3(1.5e11, 1.0e9, 0.0), new Vector3(0.0, 2.9e4, 0.0), new Barycenter(0, T0), T0,
                                 Frame.ICRF))
                         })
                {
                    string label = $"#940 memory, a third body of GM {value}, {integratorName}, {mode}";
                    var without = new Spacecraft(-940003, "TB940C", 100.0, initial()).Propagate(window, options);
                    var with = new Spacecraft(-940004, "TB940D", 100.0, initial()).Propagate(window, options with { ThirdBodies = [moonOfZero] });
                    Check($"{label}: the Moon of GM {value} is a third body of the run",
                        with.Options.ThirdBodies.Count == 1 && with.Options.ThirdBodies[0].NaifId == 301);
                    Check($"{label}: accepted, bit for bit the run without it ({without.Segments[0].Steps.Count} steps)", SameRun(without, with));
                }

                // An integrator with its forces, the Moon's force given or not
                PropagationSolution IntegratorRun(int naifId, bool withMoon)
                {
                    var integrator = integratorOptions.CreateIntegrator();
                    integrator.AddForce(new IO.Astrodynamics.Propagator.Forces.GravitationalAcceleration(earthOfZero));
                    if (withMoon)
                    {
                        integrator.AddForce(new IO.Astrodynamics.Propagator.Forces.ThirdBodyPerturbation(moonOfZero, earthOfZero));
                    }

                    var spacecraft = new Spacecraft(naifId, $"TB{-naifId}", 100.0,
                        new StateVector(new Vector3(6878137.0, 0.0, 0.0), new Vector3(0.0, 7612.6, 0.0), earthOfZero, T0, Frame.ICRF));
                    return new CentralBodyPropagator(window, spacecraft, integrator).Propagate();
                }

                Check($"#940 memory, a third body of GM {value}, {integratorName}, an integrator with its forces: accepted, bit for bit the run without it",
                    SameRun(IntegratorRun(-940005, false), IntegratorRun(-940006, true)));

                // A scenario of the Moon: simulated, its spacecraft bit for bit the run without the Moon
                var scenario = new IO.Astrodynamics.Mission.Scenario("TB940Z", new IO.Astrodynamics.Mission.Mission("TB940Z"), window);
                var scenarioSpacecraft = new Spacecraft(-940007, "TB940E", 100.0,
                    new StateVector(new Vector3(6878137.0, 0.0, 0.0), new Vector3(0.0, 7612.6, 0.0), earthOfZero, T0, Frame.ICRF));
                scenario.AddSpacecraft(scenarioSpacecraft);
                scenario.AddCelestialItem(moonOfZero);
                scenario.Simulate(options);
                var alone = new Spacecraft(-940008, "TB940F", 100.0,
                    new StateVector(new Vector3(6878137.0, 0.0, 0.0), new Vector3(0.0, 7612.6, 0.0), earthOfZero, T0, Frame.ICRF));
                alone.Propagate(window, options);
                // The same read of both: the stored states of each spacecraft, at outputs and between them
                bool sameStates = true;
                foreach (double dt in new[] { 0.0, 437.25, 600.0, 1111.0, 1800.0 })
                {
                    var epoch = T0.AddSeconds(dt);
                    var read = scenarioSpacecraft.GetGeometricStateRelativeTo(epoch, earthOfZero).ToStateVector();
                    var reference = alone.GetGeometricStateRelativeTo(epoch, earthOfZero).ToStateVector();
                    sameStates &= read.Position == reference.Position && read.Velocity == reference.Velocity;
                }

                Check($"#940 memory, a third body of GM {value}, {integratorName}, a scenario: simulated ({scenario.IsSimulated}), bit for bit the run without it ({sameStates})",
                    scenario.IsSimulated && sameStates);
            }
        }
    }

    // Whether two solutions have the same accepted steps and the same states at epochs between them, bit for bit
    private static bool SameRun(PropagationSolution without, PropagationSolution with)
    {
        var a = without.Segments.SelectMany(segment => segment.Steps).ToArray();
        var b = with.Segments.SelectMany(segment => segment.Steps).ToArray();
        bool same = a.Length == b.Length;
        for (int i = 0; same && i < a.Length; i++)
        {
            same = a[i].EndPosition == b[i].EndPosition && a[i].EndVelocity == b[i].EndVelocity;
        }

        foreach (double dt in new[] { 0.0, 437.25, 1111.0, 1800.0 })
        {
            var epoch = T0.AddSeconds(dt);
            same &= without.GetStateVector(epoch).Position == with.GetStateVector(epoch).Position &&
                    without.GetStateVector(epoch).Velocity == with.GetStateVector(epoch).Velocity;
        }

        return same;
    }

    private static void ExpectThirdBodyError(string label, CelestialItem body, string paramName, Func<object> call)
    {
        try
        {
            call();
        }
        catch (ArgumentException e) when (e.GetType() == typeof(ArgumentException))
        {
            Check($"{label}: ArgumentException ({paramName}) naming the third body, its GM and its BODY{body.NaifId}_GM ({e.ParamName})",
                e.ParamName == paramName &&
                e.Message.Contains($"The third body {body.Name} ({body.NaifId}) has a GM of " +
                                   $"{body.GM.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} m^3/s^2") &&
                e.Message.Contains($"BODY{body.NaifId}_GM"));
            return;
        }

        throw new InvalidOperationException($"Failed: {label}, no ArgumentException");
    }

    private static void CheckGravitationalParameterError(string label, CelestialItem centre, string need, Action call)
    {
        try
        {
            call();
        }
        catch (InvalidOperationException e) when (e.GetType() == typeof(InvalidOperationException))
        {
            Check($"{label}, InvalidOperationException naming the centre, its BODY399_GM and its need",
                e.Message.Contains($"{centre.Name} ({centre.NaifId})") && e.Message.Contains($"BODY{centre.NaifId}_GM") &&
                e.Message.Contains($"where {need} needs one finite and above 0"));
            return;
        }

        throw new InvalidOperationException($"Failed: {label}, no InvalidOperationException");
    }

    /// <summary>
    /// A read by identifiers on a provider other than <see cref="SpiceDataProvider"/> builds its observer at every read
    /// (#975, decided by S. Guillet, 2026-12-14): the provider's data can change without a change of the kernel pool, so the
    /// observer of the SPICE provider, kept per generation of the pool, is not kept here. SPICE reads the state; the observer
    /// is the provider's Earth.
    /// </summary>
    private static void CheckReadByIdentifiersBuildsItsObserver()
    {
        var first = SpiceApi.Instance.ReadEphemeris(T0, 399, 301, Frame.ICRF, Aberration.None);
        var second = SpiceApi.Instance.ReadEphemeris(T0, 399, 301, Frame.ICRF, Aberration.None);
        Check("memory, a read by identifiers builds its observer at each read", !ReferenceEquals(first.Observer, second.Observer));
        Check("memory, the observer of a read by identifiers is the provider's",
            first.Observer is CelestialBody earth && earth.EquatorialRadius == EarthInfo.Radii.X && earth.GM == EarthInfo.GM);
        Check("memory, the reads by identifiers bit for bit", first.Position == second.Position && first.Velocity == second.Velocity);
    }

    // The topocentric state of a site from coordinates on a memory provider (#997): the geometric read is the state in the
    // site frame permuted, with the range and range rate of the horizontal coordinates, bit for bit, and so is a read with a
    // light-time correction, which the library computes from the provider's geometric states. The Earth's ITRF93 is a constant rotation of 0.4 rad about
    // Z, stored at J2000 TDB (where a site reads its body) and over the hour of the states
    private static void CheckTopocentricState()
    {
        var provider = Provider(EarthInfo, EarthBarycenterInfo, SsbInfo, SunInfo);
        var itrf93 = new Frame("ITRF93");
        foreach (var t in new[] { Time.J2000Tdb, T0, T0.AddSeconds(3600.0) })
        {
            provider.AddStateOrientationToIcrf(itrf93, t, new StateOrientation(new Quaternion(Vector3.VectorZ, 0.4), Vector3.Zero, t, itrf93));
        }

        foreach (var t in new[] { T0, T0.AddSeconds(3600.0) })
        {
            provider.AddStateVector(3, t, new StateVector(new Vector3(1.5e11, 0.0, 0.0), new Vector3(0.0, 3.0e4, 0.0), new Barycenter(0, t), t, Frame.ICRF));
            provider.AddStateVector(10, t, new StateVector(Vector3.Zero, Vector3.Zero, new Barycenter(0, t), t, Frame.ICRF));
            provider.AddStateVector(399, t, new StateVector(new Vector3(1.5e11 + 4.6e6, 0.0, 0.0), new Vector3(0.0, 3.0e4 + 12.0, 0.0),
                new Barycenter(0, t), t, Frame.ICRF));
        }

        Configuration.Instance.SetDataProvider(provider);
        var earth = new CelestialBody(399, Frame.ICRF, T0);
        var sun = new CelestialBody(10, Frame.ICRF, T0);
        var site = new Site(997, "M997", earth, new Planetodetic(0.5, 0.6, 100.0));
        var epoch = T0.AddSeconds(1800.0);
        var state = sun.GetEphemeris(epoch, site, site.Frame, Aberration.None);
        var (p, v) = (state.Position, state.Velocity);
        var enu = site.GetTopocentricState(epoch, sun);
        var ned = site.GetTopocentricState(epoch, sun, Aberration.None, TopocentricAxes.NorthEastDown);
        var horizontal = site.GetHorizontalCoordinates(epoch, sun, Aberration.None);
        Console.WriteLine($"MEASURE #997 memory, the Sun from a site: range {horizontal.Range:R} m, range rate {horizontal.RangeRate:R} m/s");
        Check("#997 memory, East-North-Up the state in the site frame permuted",
            enu.Position == new Vector3(-p.Y, p.X, p.Z) && enu.Velocity == new Vector3(-v.Y, v.X, v.Z));
        Check("#997 memory, North-East-Down the state in the site frame permuted",
            ned.Position == new Vector3(p.X, -p.Y, -p.Z) && ned.Velocity == new Vector3(v.X, -v.Y, -v.Z));
        Check("#997 memory, the range and range rate of the horizontal coordinates",
            enu.Range.Equals(horizontal.Range) && enu.RangeRate.Equals(horizontal.RangeRate) && ned.RangeRate.Equals(horizontal.RangeRate)
            && double.IsFinite(horizontal.RangeRate));
        // A light-time correction: the reference-body path of a site from coordinates corrects in the library from the
        // provider's geometric states (as spkcpo_c, #489), so it reads no corrected state from the provider and works
        var corrected = sun.GetEphemeris(epoch, site, site.Frame, Aberration.LT);
        var correctedEnu = site.GetTopocentricState(epoch, sun, Aberration.LT);
        Check("#997 memory, with LT East-North-Up the corrected state in the site frame permuted",
            correctedEnu.Position == new Vector3(-corrected.Position.Y, corrected.Position.X, corrected.Position.Z)
            && correctedEnu.Velocity == new Vector3(-corrected.Velocity.Y, corrected.Velocity.X, corrected.Velocity.Z));
    }

    private static void Check(string label, bool condition)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Failed: {label}");
        }

        Console.WriteLine($"OK {label}");
    }
}
