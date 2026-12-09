using System;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Body;

/// <summary>
/// Represents a Lagrange point in a celestial system.
/// </summary>
/// <remarks>
/// Its <c>InitialOrbitalParameters</c> are its state about the Earth barycentre in the ecliptic J2000 at the epoch of its
/// constructor, read from the data provider, whose missing data the public constructors throw. The point that
/// <see cref="CelestialItem.Create"/> builds for 391 to 395 has them at J2000 TDB, or null when the provider lacks that
/// state, no kernel loaded yet included (#862, decided by S. Guillet, 2026-12-05), as a planet the kernels do not chain
/// to its barycentre: its reads at other epochs need no state at J2000, and a read at an epoch the provider lacks throws
/// its error for that epoch.
/// Its <see cref="CelestialItem.CenterOfMotionId"/> and <see cref="CelestialItem.BarycenterOfMotionId"/> are those of the
/// identifier rules of every <see cref="CelestialItem"/>: 3 and 3 for L1 (391) and L2 (392), about the Earth barycentre;
/// 10 and 0 for L3 (393), L4 (394) and L5 (395), about the Sun and the solar system barycentre (#914: before, 10 and 3 for
/// all five).
/// </remarks>
public class LagrangePoint : CelestialItem
{
    /// <summary>
    /// Initializes a new instance of the <see cref="LagrangePoint"/> class with the specified system object and a default epoch of J2000Tdb.
    /// </summary>
    /// <param name="systemObject">The NAIF object representing the celestial system.</param>
    /// <exception cref="InvalidOperationException">The data provider lacks the state of the point at J2000 TDB.</exception>
    /// <exception cref="ArgumentException"><paramref name="systemObject"/> has an identifier of no category of the
    /// identifier rules of <see cref="CelestialItem"/> (a negative identifier, 11 to 100, 1000, or 1e9 or more), whose
    /// centre and barycentre of motion are undefined (#914).</exception>
    public LagrangePoint(NaifObject systemObject) : this(systemObject, TimeSystem.Time.J2000Tdb)
    {

    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LagrangePoint"/> class with the specified system object and epoch.
    /// </summary>
    /// <param name="systemObject">The NAIF object representing the celestial system.</param>
    /// <param name="epoch">The epoch time for the Lagrange point.</param>
    /// <exception cref="InvalidOperationException">The data provider lacks the state of the point at
    /// <paramref name="epoch"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="systemObject"/> has an identifier of no category of the
    /// identifier rules of <see cref="CelestialItem"/> (a negative identifier, 11 to 100, 1000, or 1e9 or more), whose
    /// centre and barycentre of motion are undefined (#914).</exception>
    public LagrangePoint(NaifObject systemObject, Time epoch) : this(systemObject, epoch, false)
    {
    }

    // The orbit about the Earth barycentre in ECLIPJ2000 at the epoch; with withoutOrbitOnMissingState, null when the
    // provider lacks that state (its InvalidOperationException: SPICE's, or a memory provider's), the rule of
    // ReadStateAboutBarycenter for a planet the kernels do not chain (#862). A bad argument (ArgumentException) propagates
    private LagrangePoint(NaifObject systemObject, in Time epoch, bool withoutOrbitOnMissingState) : base(systemObject.NaifId,
        systemObject.Name, 0.0, null)
    {
        // The identifier rules, as for every natural item (#914: before, 10 and 3 whatever the point)
        BarycenterOfMotionId = FindBarycenterOfMotionId(this);
        CenterOfMotionId = FindCenterOfMotionId(this);

        try
        {
            this.InitialOrbitalParameters = GetEphemeris(epoch, Barycenters.EarthBarycenter, Frame.ECLIPJ2000, Aberration.None);
        }
        catch (InvalidOperationException) when (withoutOrbitOnMissingState)
        {
            this.InitialOrbitalParameters = null;
        }
    }

    /// <summary>
    /// The point of <see cref="CelestialItem.Create"/> (391 to 395): its orbit at J2000 TDB, as the one-argument
    /// constructor reads it (the same read, bit for bit), or null when the data provider lacks that state, no kernel loaded yet included (#862: before,
    /// <see cref="InvalidOperationException"/> naming J2000, although no read by identifier needs it).
    /// </summary>
    /// <param name="systemObject">The NAIF object of the point.</param>
    internal static LagrangePoint FromProvider(NaifObject systemObject) =>
        new(systemObject, TimeSystem.Time.J2000Tdb, true);
}
