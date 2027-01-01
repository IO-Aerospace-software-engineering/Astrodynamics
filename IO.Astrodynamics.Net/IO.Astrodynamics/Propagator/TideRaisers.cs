// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Propagator;

/// <summary>
/// The Moon and the Sun, which raise the tides of the Earth, in the ephemeris cache of a propagation: their points and their
/// GM, resolved once per cache and immutable, as <see cref="PropagationEphemerisCache.BodyPoints"/>.
/// </summary>
internal sealed class TideRaisers
{
    private readonly PropagationEphemerisCache.BodyPoints _moon;
    private readonly PropagationEphemerisCache.BodyPoints _sun;

    // The Earth, where the cache is about another origin (the barycentre of the solar system); null about the Earth
    private readonly PropagationEphemerisCache.BodyPoints _earth;

    /// <param name="cache">The cache.</param>
    /// <param name="earth">The body whose tides they raise.</param>
    internal TideRaisers(PropagationEphemerisCache cache, CelestialItem earth)
    {
        Cache = cache;
        bool held = cache.TryGetBody(PlanetsAndMoons.Moon.NaifId, Aberration.None, out _moon);
        held &= cache.TryGetBody(Stars.Sun.NaifId, Aberration.None, out _sun);
        held &= cache.Observer.NaifId == earth.NaifId || cache.TryGetBody(earth.NaifId, Aberration.None, out _earth);
        AreHeld = held;
        if (held)
        {
            MoonGM = PlanetsAndMoons.MoonBody.EphemerisGM;
            SunGM = Stars.SunBody.EphemerisGM;
        }
    }

    /// <summary>The cache they are read from.</summary>
    internal PropagationEphemerisCache Cache { get; }

    /// <summary>Whether the cache holds them; otherwise they are read from the data provider.</summary>
    internal bool AreHeld { get; }

    /// <summary>The GM of the Moon as an attracting body, in m³/s².</summary>
    internal double MoonGM { get; }

    /// <summary>The GM of the Sun, likewise.</summary>
    internal double SunGM { get; }

    /// <summary>
    /// Their positions from the centre of the Earth, in the frame of the cache, at a time of
    /// <see cref="PropagationEphemerisCache.SecondsOf"/>.
    /// </summary>
    internal TideRaiserPositions Read(in Time epoch, double seconds)
    {
        var positions = Cache.GetPositions(_moon, _sun, epoch, seconds);
        return _earth == null ? positions : positions - Cache.GetPositions(_earth, _earth, epoch, seconds);
    }
}
