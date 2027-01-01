// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Propagator;

/// <summary>
/// The ephemeris and orientation caches shared by the propagations of one call of
/// <see cref="BatchPropagator.Propagate(IReadOnlyList{PropagationTask}, IProgress{BatchProgress}, BatchOptions, System.Threading.CancellationToken)"/>,
/// and so of one Monte Carlo campaign (#956): a propagation of the call takes the cache an earlier one built from the same
/// inputs instead of reading its grid again, never one of another call nor of the process.
/// </summary>
/// <remarks>
/// <para>
/// Two caches are the same when they are built from the same instances (the bodies, in their order, with their
/// aberrations, the observer and the frame, compared by reference), over the same window (its two labels) at the same
/// grid step, with the same earlier cache (<see cref="PropagationEphemerisCache.Earlier"/>): a cache is a function of those, its grid read through those instances and the provider each reads, and its
/// reads outside the grid through the instances of the propagation that built it, which are the same. The points are
/// read only when the cache is built, its orientation grid once, published by compare-exchange, so a cache is read only
/// after it is built and serves any number of threads. The kernel pool is that of the call, as for one propagator reused
/// across runs. The orientation cache is still activated on the thread that propagates or evaluates only
/// (<see cref="Frame.UseOrientationCache"/>).
/// </para>
/// <para>
/// No lock is held across the reads of the data provider: a lock of the scope guards its lists only, a cache is built
/// outside it, and the first published of two built at once is kept, the other dropped (the rule of the orientation grid
/// and of the deferred static bodies, #623).
/// </para>
/// </remarks>
internal sealed class PropagationCacheScope
{
    private readonly object _gate = new();
    private readonly List<EphemerisEntry> _ephemerisCaches = new();
    private readonly List<OrientationEntry> _orientationCaches = new();

    private sealed record EphemerisEntry(Window Window, (CelestialItem Body, Aberration Aberration)[] Bodies,
        ILocalizable Observer, Frame Frame, TimeSpan GridStep, PropagationEphemerisCache Earlier, PropagationEphemerisCache Cache);

    private sealed record OrientationEntry(Window Window, Frame Frame, Frame ModelFrame, TimeSpan GridStep,
        PropagationFrameOrientationCache Earlier, PropagationFrameOrientationCache Cache);

    /// <summary>
    /// The ephemeris cache of these inputs (those of the constructor of <see cref="PropagationEphemerisCache"/>): the one
    /// the scope holds, or a new one, then held.
    /// </summary>
    internal PropagationEphemerisCache EphemerisCache(in Window window,
        IReadOnlyList<(CelestialItem Body, Aberration Aberration)> bodies, ILocalizable observer, Frame frame,
        TimeSpan gridStep, PropagationEphemerisCache earlier = null)
    {
        lock (_gate)
        {
            if (FindEphemerisCache(window, bodies, observer, frame, gridStep, earlier) is { } held)
                return held;
        }

        // Built outside the lock: its grid is read through the data provider, under the SPICE lock alone
        var entries = new (CelestialItem, Aberration)[bodies.Count];
        for (int i = 0; i < entries.Length; i++)
        {
            entries[i] = bodies[i];
        }

        var built = new PropagationEphemerisCache(window, entries, observer, frame, gridStep) { Earlier = earlier };
        lock (_gate)
        {
            if (FindEphemerisCache(window, bodies, observer, frame, gridStep, earlier) is { } published)
                return published;

            _ephemerisCaches.Add(new EphemerisEntry(window, entries, observer, frame, gridStep, earlier, built));
            return built;
        }
    }

    /// <summary>
    /// The orientation cache of <paramref name="frame"/> over <paramref name="window"/> (the inputs of the constructor of
    /// <see cref="PropagationFrameOrientationCache"/>): the one the scope holds, or a new one, then held. Its grid is read at its first read, or by <see cref="PropagationFrameOrientationCache.ReadGrid"/>, once.
    /// </summary>
    internal PropagationFrameOrientationCache OrientationCache(in Window window, Frame frame, TimeSpan gridStep,
        PropagationFrameOrientationCache earlier = null, Frame modelFrame = null)
    {
        lock (_gate)
        {
            foreach (var entry in _orientationCaches)
            {
                if (SameWindow(entry.Window, window) && ReferenceEquals(entry.Frame, frame) && entry.GridStep == gridStep &&
                    ReferenceEquals(entry.Earlier, earlier) && ReferenceEquals(entry.ModelFrame, modelFrame))
                    return entry.Cache;
            }

            // The constructor reads nothing: the grid is read at the first read of the cache
            var cache = new PropagationFrameOrientationCache(window, frame, gridStep)
            {
                Earlier = earlier,
                GravityModel = modelFrame == null ? null : OrientationCache(window, modelFrame, gridStep, earlier?.GravityModel)
            };
            _orientationCaches.Add(new OrientationEntry(window, frame, modelFrame, gridStep, earlier, cache));
            return cache;
        }
    }

    private PropagationEphemerisCache FindEphemerisCache(in Window window,
        IReadOnlyList<(CelestialItem Body, Aberration Aberration)> bodies, ILocalizable observer, Frame frame,
        TimeSpan gridStep, PropagationEphemerisCache earlier)
    {
        foreach (var entry in _ephemerisCaches)
        {
            if (SameWindow(entry.Window, window) && ReferenceEquals(entry.Observer, observer) &&
                ReferenceEquals(entry.Frame, frame) && entry.GridStep == gridStep &&
                ReferenceEquals(entry.Earlier, earlier) && SameBodies(entry.Bodies, bodies))
                return entry.Cache;
        }

        return null;
    }

    // The same labels: the grid starts at the start's ticks and its size follows the end's
    private static bool SameWindow(in Window a, in Window b) =>
        a.StartDate.EqualsExact(b.StartDate) && a.EndDate.EqualsExact(b.EndDate);

    private static bool SameBodies((CelestialItem Body, Aberration Aberration)[] held,
        IReadOnlyList<(CelestialItem Body, Aberration Aberration)> bodies)
    {
        if (held.Length != bodies.Count)
            return false;

        for (int i = 0; i < held.Length; i++)
        {
            if (!ReferenceEquals(held[i].Body, bodies[i].Body) || held[i].Aberration != bodies[i].Aberration)
                return false;
        }

        return true;
    }
}
