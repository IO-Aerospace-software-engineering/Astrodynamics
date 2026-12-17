using System;
using IO.Astrodynamics.DataProvider;
using IO.Astrodynamics.Frames;

namespace IO.Astrodynamics;

public class Configuration
{
    public static Configuration Instance { get; } = new();
    /// <summary>
    /// The data provider of the process: a <see cref="SpiceDataProvider"/> until <see cref="SetDataProvider"/> sets
    /// another.
    /// </summary>
    /// <remarks>
    /// Which objects read it, and when (structuring choice 1 of #668, decided by S. Guillet, 2026-11-19): an object built
    /// by the caller (a <see cref="Body.CelestialBody"/>, a <see cref="Surface.Site"/>) reads the provider set when it is
    /// built; a static object of <see cref="SolarSystemObjects.PlanetsAndMoons"/>, <see cref="SolarSystemObjects.Stars"/>
    /// and <see cref="SolarSystemObjects.Barycenters"/> keeps the provider of its first read; a static
    /// <see cref="Frames.Frame"/> reads this provider at each transform. See the Data Providers guide. Public since
    /// 11.0.0 (R02 of #668), read only: there is no scoped provider.
    /// </remarks>
    public IDataProvider DataProvider { get; private set; }
    
    private Configuration()
    {
        DataProvider = new SpiceDataProvider();
    }
    
    /// <summary>
    /// Set a new data provider
    /// </summary>
    /// <param name="dataProvider"></param>
    /// <exception cref="ArgumentNullException"></exception>
    public void SetDataProvider(IDataProvider dataProvider)
    {
        DataProvider = dataProvider ?? throw new ArgumentNullException(nameof(dataProvider));
    }

    // The parameters and the one ITRS built on them, published together (#994)
    private sealed class EarthOrientationSetting(IEarthOrientationParameters parameters, ItrsFrame frame)
    {
        public IEarthOrientationParameters Parameters { get; } = parameters;
        public ItrsFrame Frame { get; } = frame;
    }

    private volatile EarthOrientationSetting _earthOrientation;

    /// <summary>
    /// The Earth orientation parameters of the process, null (the default) when none are set: the body-fixed frame of the
    /// Earth is then SPICE's ITRF93, as before (#994).
    /// </summary>
    /// <remarks>Read by the <see cref="Body.CelestialBody.Frame"/> of the Earth at each access, and by the mean local solar
    /// time for its UT1 (#1000). See <see cref="SetEarthOrientationParameters"/>.</remarks>
    public IEarthOrientationParameters EarthOrientationParameters => _earthOrientation?.Parameters;

    /// <summary>
    /// The ITRS of the parameters set, the body-fixed frame of the Earth, or null without parameters (#994): one instance
    /// per setting, so that every Earth of the process holds the same frame and the caches of the propagations match it by
    /// reference.
    /// </summary>
    internal ItrsFrame EarthFixedFrame => _earthOrientation?.Frame;

    /// <summary>
    /// Makes the body-fixed frame of the Earth (the <see cref="Body.CelestialBody.Frame"/> of NAIF id 399, whatever the data
    /// provider) the ITRS of these Earth orientation parameters, an <see cref="ItrsFrame"/>, in place of SPICE's ITRF93; null
    /// clears the setting, the frame then ITRF93 again (#994, decided by S. Guillet, 2026-12-17).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every Earth reads the setting at each read of its frame, the static <see cref="SolarSystemObjects.PlanetsAndMoons.EarthBody"/>, the
    /// Earth of a TLE and the observers the library keeps included, so the process has one Earth frame at any time. A
    /// propagation keeps the setting of the build of its propagator, for its run and every later read of its solution
    /// (its orientation cache holds it). Set it once at start-up: a state labelled ITRS under
    /// some parameters is equal by name to the ITRS of others (#562), so changing the setting does not convert it.
    /// </para>
    /// <para>
    /// The parameters are those the application loads and keeps up to date (<see cref="IersEarthOrientationParameters.Load"/>
    /// of an IERS <c>finals2000A</c> file): the library embeds none and reads no network. An epoch outside them throws
    /// <see cref="InvalidOperationException"/> wherever the Earth's orientation is read, as the binary PCK does outside its
    /// coverage. Without the setting every result is the same as before, bit for bit.
    /// </para>
    /// </remarks>
    /// <param name="earthOrientationParameters">The parameters, or null for SPICE's ITRF93.</param>
    /// <exception cref="ArgumentException"><paramref name="earthOrientationParameters"/> is <see cref="NullEop.Instance"/>,
    /// which gives TIRS turned by s' alone, up to 314 m from the ITRS.</exception>
    public void SetEarthOrientationParameters(IEarthOrientationParameters earthOrientationParameters)
    {
        if (earthOrientationParameters is NullEop)
        {
            throw new ArgumentException(
                "NullEop gives no Earth orientation (UT1 = UTC, no polar motion, up to 314 m from the ITRS): give parameters such as " +
                "IersEarthOrientationParameters.Load reads, or null for SPICE's ITRF93.", nameof(earthOrientationParameters));
        }

        var current = _earthOrientation;
        if (ReferenceEquals(current?.Parameters, earthOrientationParameters))
        {
            return;
        }

        _earthOrientation = earthOrientationParameters == null
            ? null
            : new EarthOrientationSetting(earthOrientationParameters, new ItrsFrame(earthOrientationParameters));
    }

    /// <summary>
    /// The number of read replicas of CSPICE the process uses, 0 (the default) when it uses none (#966).
    /// </summary>
    public int SpiceReadReplicas => IO.Astrodynamics.SpiceReadReplicas.Count;

    /// <summary>
    /// Sets the number of read replicas of CSPICE: copies of the native library, each with its own CSPICE state, that read
    /// the grids of the caches of propagations (the ephemerides of the bodies and the orientation of the central body) outside
    /// the SPICE lock, so that propagators built on several threads read them in parallel; 0 turns them off (#966).
    /// </summary>
    /// <remarks>
    /// Every result is the same, bit for bit: a replica is the same native code reading the same kernel files in the same
    /// order as the main instance. Each replica is a copy of the native library in a directory of the system's temporary
    /// directory, one per process, built at its first use; its kernels are those the main instance holds, loaded again
    /// after every load, unload or kernel write, which costs about the time of the first load of those kernels. A read that
    /// finds no free replica, or that a replica cannot serve (a kernel it cannot load, a CK loaded for an orientation, a
    /// system that maps the copy onto the loaded library), is read under the SPICE lock as without replicas.
    /// </remarks>
    /// <param name="count">The number of replicas, from 0 to 64; about the number of threads that build propagators.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is below 0 or above 64.</exception>
    public void SetSpiceReadReplicas(int count)
    {
        IO.Astrodynamics.SpiceReadReplicas.SetCount(count);
    }
    
}