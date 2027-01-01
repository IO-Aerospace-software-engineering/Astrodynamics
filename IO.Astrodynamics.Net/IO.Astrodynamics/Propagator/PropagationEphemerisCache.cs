using System;
using System.Collections.Generic;
using System.Runtime.Intrinsics;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Propagator;

/// <summary>
/// Pre-computed ephemeris cache for celestial body positions during propagation.
/// Stores positions at a regular time grid and uses 8-point Lagrange interpolation
/// for sub-grid queries. This avoids repeated SPICE calls during integration sub-steps.
/// </summary>
/// <remarks>
/// The grid points lie at whole ticks from its origin and a read is in seconds from that origin, at the exact time of the
/// state an integrator evaluates its forces at when the epoch asked is the label of that state (<see cref="StageTime"/>),
/// at the epoch asked otherwise. Before #389 a read was at the label, the nearest tick, in TDB seconds from J2000 as a
/// double (an ulp of 1.2e-7 s near 2024): millimetres of the Earth's motion about the Sun between the stages of a step,
/// a floor of the step control in SSB mode.
/// </remarks>
internal sealed class PropagationEphemerisCache
{
    /// <summary>
    /// Lightweight value type for cached ephemeris data (48 bytes vs 350+ for StateVector), its epoch in seconds from the
    /// origin of the grid.
    /// </summary>
    public readonly record struct EphemerisPoint(Vector3 Position, Vector3 Velocity, double EpochSeconds);

    // The points of each body, with the body for a read outside the grid (#626)
    private readonly Dictionary<(int naifId, Aberration aberration), BodyPoints> _bodies;
    private readonly ILocalizable _observer;
    private readonly double _gridStepSeconds;

    // The origin of the grid, ticks of the calendar of the window start, the grid points i steps of whole ticks after it,
    // and the reads in seconds from it (#389)
    private readonly long _originTicks;
    private readonly int _gridSize;

    private const int InterpolationOrder = 8;
    private const int BufferPoints = 4;

    // The identifier of the cache, the key of the weights of a thread (Weights): a number, not a reference, so that the
    // weights of a thread keep no cache alive (#956)
    private static long _lastId;
    private readonly long _id = Interlocked.Increment(ref _lastId);

    // The last Lagrange weights of the thread, those of the time of bits _weightsTimeBits on the grid of the cache of
    // identifier _weightsCacheId (0 for none: the identifiers start at 1), the first point of their stencil
    // _weightsStartIdx (#956)
    [ThreadStatic] private static double[] _weights;
    [ThreadStatic] private static long _weightsCacheId;
    [ThreadStatic] private static long _weightsTimeBits;
    [ThreadStatic] private static int _weightsStartIdx;

    /// <summary>
    /// The frame of the cached positions and velocities.
    /// </summary>
    public Frame Frame { get; }

    /// <summary>
    /// The cache that serves the reads before the first point of this one, of the same bodies, observer and frame; null for
    /// none, those reads then going to the data provider. With <see cref="PropagationOptions.CarryInitialState"/>, the
    /// forces of the run that executed the plan evaluate an avoidance option whose burn is in the past of the solution.
    /// </summary>
    internal PropagationEphemerisCache Earlier { get; init; }

    /// <summary>The origin of the positions of the cache.</summary>
    internal ILocalizable Observer => _observer;

    /// <summary>
    /// Create a propagation ephemeris cache for the given bodies over the specified time window, in ICRF.
    /// </summary>
    /// <param name="window">Propagation time window (TDB).</param>
    /// <param name="entries">Bodies and aberration modes to cache.</param>
    /// <param name="observer">Observer for all cached ephemeris (central body or SSB).</param>
    /// <param name="gridStep">Time between grid points (default: 60 seconds).</param>
    public PropagationEphemerisCache(
        Window window,
        IEnumerable<(CelestialItem body, Aberration aberration)> entries,
        ILocalizable observer,
        TimeSpan gridStep)
        : this(window, entries, observer, Frame.ICRF, gridStep)
    {
    }

    /// <summary>
    /// Create a propagation ephemeris cache for the given bodies over the specified time window, in
    /// <paramref name="frame"/>.
    /// </summary>
    /// <remarks>
    /// The forces combine the cached vectors with the propagated state, so the cache must be in the frame of that
    /// state: <see cref="CentralBodyPropagator"/> builds it in the frame of the initial state.
    /// </remarks>
    /// <param name="window">Propagation time window (TDB).</param>
    /// <param name="entries">Bodies and aberration modes to cache.</param>
    /// <param name="observer">Observer for all cached ephemeris (central body or SSB).</param>
    /// <param name="frame">Frame of the cached positions and velocities, the frame of the propagated state.</param>
    /// <param name="gridStep">Time between grid points (default: 60 seconds).</param>
    /// <exception cref="ArgumentNullException"><paramref name="frame"/> is null.</exception>
    public PropagationEphemerisCache(
        Window window,
        IEnumerable<(CelestialItem body, Aberration aberration)> entries,
        ILocalizable observer,
        Frame frame,
        TimeSpan gridStep)
    {
        Frame = frame ?? throw new ArgumentNullException(nameof(frame));
        long stepTicks = gridStep.Ticks;
        if (stepTicks <= 0)
            throw new ArgumentOutOfRangeException(nameof(gridStep), "Grid step must be positive.");

        _gridStepSeconds = stepTicks / (double)TimeSpan.TicksPerSecond;

        // Add buffer points before and after for Lagrange edge effects; the grid in whole ticks from its origin, so that
        // each point is read at the epoch its seconds stand for (#389: a point read at the nearest tick of a double of
        // seconds from J2000 stood up to half a tick from its seconds)
        _originTicks = window.StartDate.DateTime.Ticks - BufferPoints * stepTicks;
        long endTicks = window.EndDate.DateTime.Ticks + BufferPoints * stepTicks;
        _gridSize = (int)((endTicks - _originTicks + stepTicks - 1) / stepTicks) + 1;

        _bodies = new Dictionary<(int, Aberration), BodyPoints>();
        _observer = observer;

        // De-duplicate entries
        var seen = new HashSet<(int, Aberration)>();
        foreach (var (body, aberration) in entries)
        {
            var key = (body.NaifId, aberration);
            if (!seen.Add(key))
                continue;

            _bodies[key] = new BodyPoints(this, body, aberration, ReadGrid(body, aberration, observer, frame, stepTicks));
        }
    }

    /// <summary>
    /// The points of <paramref name="body"/> on the grid, each read at its epoch as
    /// <see cref="CelestialItem.GetEphemeris(in Time, ILocalizable, Frame, Aberration)"/> reads it: where that read is
    /// SPICE's read of one epoch (<see cref="CelestialItem.ReadsEphemerisFromSpice"/>), the grid in one read of chunks
    /// (<see cref="SpiceApi.TryReadEphemerisPoints"/>, the same doubles; #956: before, one lock and one managed read per
    /// epoch); otherwise, or where SPICE fails at an epoch, epoch by epoch, whose read throws as it did.
    /// </summary>
    private EphemerisPoint[] ReadGrid(CelestialItem body, Aberration aberration, ILocalizable observer, Frame frame,
        long stepTicks)
    {
        var epochs = new Time[_gridSize];
        for (int i = 0; i < _gridSize; i++)
        {
            epochs[i] = new Time(new DateTime(_originTicks + i * stepTicks), TimeScale.TDB);
        }

        var points = new EphemerisPoint[_gridSize];
        if (body.ReadsEphemerisFromSpice(observer))
        {
            var positions = new Vector3[_gridSize];
            var velocities = new Vector3[_gridSize];
            if (SpiceApi.Instance.TryReadEphemerisPoints(epochs, observer.NaifId, body.NaifId, frame, aberration,
                    positions, velocities, onReplica: true))
            {
                for (int i = 0; i < _gridSize; i++)
                {
                    points[i] = new EphemerisPoint(positions[i], velocities[i], i * _gridStepSeconds);
                }

                return points;
            }
        }

        for (int i = 0; i < _gridSize; i++)
        {
            var sv = body.GetEphemeris(epochs[i], observer, frame, aberration);
            points[i] = new EphemerisPoint(sv.Position, sv.Velocity, i * _gridStepSeconds);
        }

        return points;
    }

    /// <summary>
    /// Get interpolated position of a cached body at the given epoch.
    /// </summary>
    /// <remarks>
    /// Outside the grid (before its first point or after its last) the body's ephemeris is read at the epoch from the
    /// data provider. Before 11.0.0 the 8-point polynomial of the last points was extrapolated there: a propagation whose
    /// output step rounded its window up ran up to half a step past it, past the grid the propagator built over the
    /// window (25 m off for the Moon 1 680 s past the grid, #626); the propagator builds it over the span it integrates,
    /// which since 11.0.0 ends at the window end (choice 6 of #668).
    /// </remarks>
    /// <exception cref="KeyNotFoundException">The cache does not hold the body with that aberration.</exception>
    public Vector3 GetPosition(int bodyNaifId, Aberration aberration, in Time epoch) =>
        GetPosition(_bodies[(bodyNaifId, aberration)], epoch);

    /// <summary>
    /// Get interpolated position and velocity of a cached body at the given epoch.
    /// </summary>
    /// <remarks>Outside the grid, the body's state read at the epoch from the data provider (#626), as
    /// <see cref="GetPosition(int, Aberration, in Time)"/>.</remarks>
    /// <exception cref="KeyNotFoundException">The cache does not hold the body with that aberration.</exception>
    public (Vector3 position, Vector3 velocity) GetState(int bodyNaifId, Aberration aberration, in Time epoch) =>
        GetState(_bodies[(bodyNaifId, aberration)], epoch);

    /// <summary>
    /// The points of the body of <paramref name="bodyNaifId"/> read with <paramref name="aberration"/>, in one lookup:
    /// false when the cache does not hold it. A force resolves them once per cache and reads through them (#956).
    /// </summary>
    internal bool TryGetBody(int bodyNaifId, Aberration aberration, out BodyPoints body) =>
        _bodies.TryGetValue((bodyNaifId, aberration), out body);

    /// <summary>
    /// Check whether this cache contains data for the given body and aberration mode.
    /// </summary>
    public bool Contains(int bodyNaifId, Aberration aberration) => _bodies.ContainsKey((bodyNaifId, aberration));

    // The interpolated position of a body of this cache, the data provider's outside the grid (#626)
    private Vector3 GetPosition(BodyPoints body, in Time epoch)
    {
        var points = body.Points;
        double t = SecondsOf(epoch);
        if (OutsideTheGrid(points, t))
        {
            if (t < 0.0 && Earlier != null && Earlier.TryGetBody(body.Body.NaifId, body.Aberration, out var earlier))
            {
                return Earlier.GetPosition(earlier, epoch);
            }

            return ReadAt(body, epoch).Position;
        }

        var weights = Weights(points, t, out int startIdx);
        double px = 0, py = 0, pz = 0;
        for (int i = 0; i < InterpolationOrder; i++)
        {
            double Li = weights[i];
            var p = points[startIdx + i];
            px += p.Position.X * Li;
            py += p.Position.Y * Li;
            pz += p.Position.Z * Li;
        }

        return new Vector3(px, py, pz);
    }

    /// <summary>
    /// The seconds of <paramref name="epoch"/> from the origin of the grid: those of the exact time of the state being
    /// evaluated when the epoch is its label, those of the label otherwise (#389).
    /// </summary>
    internal double SecondsOf(in Time epoch) => StageTime.SecondsFrom(epoch, _originTicks);

    /// <summary>The identifier of this cache, a number that keeps nothing alive.</summary>
    internal long Id => _id;

    /// <summary>
    /// The interpolated positions of two bodies of this cache at <paramref name="t"/>, the <see cref="SecondsOf"/> of
    /// <paramref name="epoch"/>, in one pass: those of <see cref="BodyPoints.GetPosition"/>, with the
    /// <paramref name="gm"/> given.
    /// </summary>
    internal TideRaiserPair GetPositions(BodyPoints first, BodyPoints second, Vector128<double> gm, in Time epoch, double t)
    {
        if (OutsideTheGrid(first.Points, t))
        {
            return new TideRaiserPair(GetPosition(first, epoch), GetPosition(second, epoch), gm);
        }

        var weights = Weights(first.Points, t, out int startIdx);
        var firstPoints = first.Points.AsSpan(startIdx, InterpolationOrder);
        var secondPoints = second.Points.AsSpan(startIdx, InterpolationOrder);
        var x = Vector128<double>.Zero;
        var y = Vector128<double>.Zero;
        var z = Vector128<double>.Zero;
        for (int i = 0; i < InterpolationOrder; i++)
        {
            double weight = weights[i];
            ref readonly var a = ref firstPoints[i];
            ref readonly var b = ref secondPoints[i];
            x += Vector128.Create(a.Position.X, b.Position.X) * weight;
            y += Vector128.Create(a.Position.Y, b.Position.Y) * weight;
            z += Vector128.Create(a.Position.Z, b.Position.Z) * weight;
        }

        return new TideRaiserPair(x, y, z, gm);
    }

    // The interpolated state of a body of this cache, the data provider's outside the grid (#626)
    private (Vector3 position, Vector3 velocity) GetState(BodyPoints body, in Time epoch)
    {
        var points = body.Points;
        // The exact time of the state being evaluated when the epoch is its label, the label otherwise (#389)
        double t = StageTime.SecondsFrom(epoch, _originTicks);
        if (OutsideTheGrid(points, t))
        {
            if (t < 0.0 && Earlier != null && Earlier.TryGetBody(body.Body.NaifId, body.Aberration, out var earlier))
            {
                return Earlier.GetState(earlier, epoch);
            }

            var read = ReadAt(body, epoch);
            return (read.Position, read.Velocity);
        }

        var weights = Weights(points, t, out int startIdx);
        double px = 0, py = 0, pz = 0;
        double vx = 0, vy = 0, vz = 0;
        for (int i = 0; i < InterpolationOrder; i++)
        {
            double Li = weights[i];
            var p = points[startIdx + i];
            px += p.Position.X * Li;
            py += p.Position.Y * Li;
            pz += p.Position.Z * Li;
            vx += p.Velocity.X * Li;
            vy += p.Velocity.Y * Li;
            vz += p.Velocity.Z * Li;
        }

        return (new Vector3(px, py, pz), new Vector3(vx, vy, vz));
    }

    /// <summary>
    /// The 8-point Lagrange weights at <paramref name="t"/>, seconds from the origin of the grid, and the index of the
    /// first point of their stencil. Every body of the cache has the same grid (point i at i steps), so the weights depend
    /// on the cache and <paramref name="t"/> only: the bodies read at one stage time share them (#956; before, each body
    /// computed its 56 divisions again). They are the products of the former loop of each read, in its order, so every
    /// read is bit for bit what it was.
    /// </summary>
    /// <remarks>
    /// The last weights of the thread are kept, keyed by the identifier of the cache and the bits of
    /// <paramref name="t"/>, not by a reference to the cache, which would keep its grid alive after its propagator is
    /// dropped, one cache per thread. The array returned is the thread's and is overwritten by the next read of another
    /// time: the caller uses it before any other read.
    /// </remarks>
    private double[] Weights(EphemerisPoint[] points, double t, out int startIdx)
    {
        var weights = _weights ??= new double[InterpolationOrder];
        long timeBits = BitConverter.DoubleToInt64Bits(t);
        if (_weightsCacheId == _id && _weightsTimeBits == timeBits)
        {
            startIdx = _weightsStartIdx;
            return weights;
        }

        // Compute stencil start index for 8-point Lagrange
        int centerIdx = (int)(t / _gridStepSeconds);
        startIdx = System.Math.Clamp(centerIdx - (InterpolationOrder / 2 - 1), 0, _gridSize - InterpolationOrder);
        for (int i = 0; i < InterpolationOrder; i++)
        {
            double ti = points[startIdx + i].EpochSeconds;
            double Li = 1.0;
            for (int j = 0; j < InterpolationOrder; j++)
            {
                if (j != i)
                {
                    double tj = points[startIdx + j].EpochSeconds;
                    Li *= (t - tj) / (ti - tj);
                }
            }

            weights[i] = Li;
        }

        _weightsCacheId = _id;
        _weightsTimeBits = timeBits;
        _weightsStartIdx = startIdx;
        return weights;
    }

    private static bool OutsideTheGrid(EphemerisPoint[] points, double t) =>
        t < points[0].EpochSeconds || t > points[^1].EpochSeconds;

    // The state of the body at the epoch, from the data provider, in the frame of the cache
    private StateVector ReadAt(BodyPoints body, in Time epoch) =>
        body.Body.GetEphemeris(epoch, _observer, Frame, body.Aberration);

    /// <summary>
    /// The points of one body of a cache, with the cache they belong to: immutable, so that a force publishes the pair in
    /// one field and never reads one cache with the points of another (#956: a force added to two integrators, those of
    /// the avoidance options and of the non-linearity index, is given the cache of each).
    /// </summary>
    internal sealed class BodyPoints
    {
        internal BodyPoints(PropagationEphemerisCache cache, CelestialItem body, Aberration aberration,
            EphemerisPoint[] points)
        {
            Cache = cache;
            Body = body;
            Aberration = aberration;
            Points = points;
        }

        /// <summary>The cache of the points.</summary>
        internal PropagationEphemerisCache Cache { get; }

        /// <summary>The body, read from the data provider outside the grid (#626).</summary>
        internal CelestialItem Body { get; }

        /// <summary>The aberration of the points.</summary>
        internal Aberration Aberration { get; }

        /// <summary>The points of the grid.</summary>
        internal EphemerisPoint[] Points { get; }

        /// <summary>The interpolated position at <paramref name="epoch"/>, as
        /// <see cref="PropagationEphemerisCache.GetPosition(int, Aberration, in Time)"/>.</summary>
        internal Vector3 GetPosition(in Time epoch) => Cache.GetPosition(this, epoch);

        /// <summary>The interpolated position and velocity at <paramref name="epoch"/>, as
        /// <see cref="PropagationEphemerisCache.GetState(int, Aberration, in Time)"/>.</summary>
        internal (Vector3 position, Vector3 velocity) GetState(in Time epoch) => Cache.GetState(this, epoch);
    }
}
