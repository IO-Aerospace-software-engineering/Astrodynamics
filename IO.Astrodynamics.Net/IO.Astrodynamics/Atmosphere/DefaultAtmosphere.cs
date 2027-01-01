// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.SolarSystemObjects;

namespace IO.Astrodynamics.Atmosphere;

/// <summary>
/// The atmospheres the library knows, which a body built without an atmospheric model takes, in its drag and its getters: the
/// one place that says which body has which. The Earth: NRLMSISE-00 at nominal space weather
/// (<see cref="SpaceWeather.Nominal"/>, standard flags; #674), and for a context that holds the altitude without the geodetic
/// position or the epoch the U.S. Standard Atmosphere 1976, its base atmosphere (decided by S. Guillet, 2026-11-14). Mars:
/// <see cref="MarsStandardAtmosphere"/> with its default solar input (decided by S. Guillet, 2027-01-01). Every other body: none.
/// </summary>
/// <remarks>
/// NRLMSISE-00, one instance per thread: <see cref="Nrlmsise00Model"/> serializes its calls on a lock of its instance, and one shared
/// instance made 4 threads computing 200 000 densities each take 5768 ms, against 910 ms with one per thread (Linux,
/// 2026-11-12). The model is a pure function of its inputs, so every thread's instance gives the values of
/// <c>new Nrlmsise00Model()</c>, bit for bit. It reads no SPICE. The two others have no state that changes: one instance each,
/// shared by every thread without a lock, gives the values of a new one, bit for bit.
/// </remarks>
internal static class DefaultAtmosphere
{
    [ThreadStatic] private static Nrlmsise00Model _nrlmsise00;

    private static readonly EarthStandardAtmosphere Standard1976 = new();
    private static readonly MarsStandardAtmosphere Mars = new();

    /// <summary>The atmosphere of the drag of the body <paramref name="naifId"/>, or null where the library knows none.</summary>
    internal static IAtmosphericModel Of(int naifId) =>
        naifId == PlanetsAndMoons.Earth.NaifId ? _nrlmsise00 ??= new Nrlmsise00Model(SpaceWeather.Nominal)
        : naifId == PlanetsAndMoons.Mars.NaifId ? Mars
        : null;

    /// <summary>
    /// The atmosphere of the body <paramref name="naifId"/> that answers <paramref name="context"/>: that of its drag, or a simpler
    /// one of the same body where the context does not hold what the first needs; null for a null context, which holds no
    /// altitude, and where the library knows none.
    /// </summary>
    internal static IAtmosphericModel Answering(int naifId, IAtmosphericContext context) => context switch
    {
        null => null,
        { GeodeticLatitude: not null, GeodeticLongitude: not null, Epoch: not null } => Of(naifId),
        _ => naifId == PlanetsAndMoons.Earth.NaifId ? Standard1976 : Of(naifId)
    };
}
