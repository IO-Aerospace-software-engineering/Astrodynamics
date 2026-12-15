using System;
using IO.Astrodynamics.DataProvider;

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