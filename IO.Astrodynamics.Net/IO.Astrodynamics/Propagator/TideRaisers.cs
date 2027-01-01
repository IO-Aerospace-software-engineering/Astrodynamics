// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Collections.Generic;
using System.Runtime.Intrinsics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Propagator;

/// <summary>
/// The bodies that raise the tide of a body, in the ephemeris cache of a propagation: their points and their GM, resolved once
/// per cache and immutable, as <see cref="PropagationEphemerisCache.BodyPoints"/>.
/// </summary>
internal sealed class TideRaisers
{
    private readonly (PropagationEphemerisCache.BodyPoints First, PropagationEphemerisCache.BodyPoints Second, Vector128<double> GM)[] _pairs;

    // The body itself, where the cache is about another origin (the barycentre of the solar system); null about the body
    private readonly PropagationEphemerisCache.BodyPoints _origin;

    /// <param name="cache">The cache.</param>
    /// <param name="body">The body whose tide they raise.</param>
    /// <param name="raisers">The bodies that raise it.</param>
    internal TideRaisers(PropagationEphemerisCache cache, CelestialItem body, IReadOnlyList<CelestialItem> raisers)
    {
        Cache = cache;
        _pairs = new (PropagationEphemerisCache.BodyPoints, PropagationEphemerisCache.BodyPoints, Vector128<double>)[TideRaiserPair.Count(raisers)];
        bool held = cache.Observer.NaifId == body.NaifId || cache.TryGetBody(body.NaifId, Aberration.None, out _origin);
        for (int i = 0; i < _pairs.Length; i++)
        {
            var (first, second, gm) = TideRaiserPair.Of(raisers, i);
            held &= cache.TryGetBody(first.NaifId, Aberration.None, out var firstPoints);
            held &= cache.TryGetBody(second.NaifId, Aberration.None, out var secondPoints);
            _pairs[i] = (firstPoints, secondPoints, gm);
        }

        AreHeld = held;
    }

    /// <summary>The cache they are read from.</summary>
    internal PropagationEphemerisCache Cache { get; }

    /// <summary>Whether the cache holds them; otherwise they are read from the data provider.</summary>
    internal bool AreHeld { get; }

    /// <summary>
    /// Their positions from the centre of the body, in the frame of the cache, at a time of
    /// <see cref="PropagationEphemerisCache.SecondsOf"/>, in <paramref name="raisers"/>, one place for each pair.
    /// </summary>
    internal void Read(in Time epoch, double seconds, Span<TideRaiserPair> raisers)
    {
        for (int i = 0; i < _pairs.Length; i++)
        {
            ref readonly var pair = ref _pairs[i];
            var positions = Cache.GetPositions(pair.First, pair.Second, pair.GM, epoch, seconds);
            raisers[i] = _origin == null ? positions : positions.From(Cache.GetPositions(_origin, _origin, default, epoch, seconds));
        }
    }
}
