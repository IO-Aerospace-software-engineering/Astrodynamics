using System;
using System.Threading;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Propagator;

/// <summary>
/// Pre-computed cache of body-fixed frame orientations on a regular time grid.
/// Uses SLERP interpolation for sub-grid queries, eliminating SPICE calls during integration.
/// </summary>
/// <remarks>
/// <para>
/// The rotation between two grid points is the exact spherical linear interpolation, by the axis and the angle of their
/// relative rotation (that of a type-3 CK, as <see cref="StateOrientation"/> and the CK of a spacecraft
/// interpolate), the angular velocity linear. Before 11.0.0 it was <c>Quaternion.Slerp</c>, whose normalised-Lerp fallback
/// below 0.028 rad took every cell of the 60 s grid of the Earth (4.4e-3 rad): up to 3.4e-10 rad from the exact
/// interpolation of the same points, 140 times its departure from SPICE (#561).
/// </para>
/// <para>
/// A grid point SPICE cannot give (outside the coverage of the frame's orientation data, where
/// <see cref="SpiceApi.TransformFrame(Time, Frame, Frame)"/> throws since #454) is kept as unavailable: a propagation
/// whose forces need no orientation of the central body (a point mass, no drag) still runs there, as it did when the
/// native layer returned the zero rotation.
/// </para>
/// <para>
/// When the coverage ends between the window end and the next grid point, that point is replaced by the orientation read
/// once at the window end, so a read inside the window interpolates over the shortened interval. A read whose interval
/// still has an unavailable point (after a window start inside the coverage, whose previous grid points SPICE cannot
/// give, up to the next grid point), or which lies past the window end so replaced, reads the frame's orientation at its
/// epoch from the data provider, never through this cache: it throws, with SPICE's message, only when SPICE has no
/// orientation at that epoch. Once read, a grid SPICE gives entirely reads nothing and allocates nothing.
/// </para>
/// <para>
/// The grid is read by <see cref="ReadGrid"/>, which the propagator calls when it is built where a force reads the
/// orientation of its central body (a geopotential of degree 2 or more, drag), as it did for every propagation before
/// #595, or else at the first read of the cache: a propagation whose forces read no orientation (a point mass, no drag)
/// reads none (1445 frame reads for a day before #595, 4.9 ms of a 12.4 ms point-mass day in RK7(8)), and a read by
/// anything else (an attitude toward a site of the body, a force of the caller) reads the same grid, the frame's own
/// orientations read with no cache active, from the data provider and the kernel pool of that read (those of the
/// construction unless the caller changed them in between). A frame the provider does not know (an
/// <see cref="ArgumentException"/>, which the grid does not keep as unavailable) throws where the grid is read: from
/// the propagator's constructor where a force reads the orientation, as before #595, inside the run where something
/// else reads it, and nowhere for a propagation that reads none, which ran no further than its constructor before #595.
/// </para>
/// <para>
/// A read before the first grid point or after the last reads the frame's orientation at its epoch the same way. Before
/// 11.0.0 it was held at the nearest end of the grid: a propagation whose output step rounded its window up ran up to
/// half a step past it, and the propagator built its cache over the window, so past window end + 120 s the central body
/// stopped turning (4.4e-3 rad 60 s past the grid, 4.4e-2 rad 600 s past; #626). The propagator builds it over the span it
/// integrates, so that no propagation reads past the grid; since 11.0.0 that span ends at the window end (choice 6 of
/// #668).
/// </para>
/// <para>
/// The grid points lie at whole ticks from its origin and a read is in seconds from that origin, at the exact time of the
/// state an integrator evaluates its forces at when the epoch asked is the label of that state (<see cref="StageTime"/>,
/// #389), at the epoch asked otherwise; before #389 at the label, in TDB seconds from J2000 as a double.
/// </para>
/// <para>
/// The axis and the angle of the relative rotation of each interval, the half of the exact SLERP that does not depend on
/// the read (<see cref="Quaternion.RelativeAxisAngle"/>), are computed once when the grid is read, and a read computes the
/// rest (<see cref="Quaternion.SlerpAboutAxis"/>): bit for bit the SLERP of the two points it computed in full at every read
/// before #956. A read writes nothing: the grid, published once and never replaced, is all the cache writes.
/// </para>
/// </remarks>
internal sealed class PropagationFrameOrientationCache
{
    private readonly record struct OrientationPoint(
        Quaternion Rotation, Vector3 AngularVelocity, double EpochSeconds);

    // The grid read from the data provider: its points, which of them SPICE could not give (null when it gave all), the
    // end of the span it interpolates when the point after the window end was read there (KR-1 of lot 6, #457), and the
    // axis and the angle of the relative rotation of each interval, points i to i + 1 (#956). Filled by Build before it is
    // published, never changed after
    private sealed class Grid
    {
        internal OrientationPoint[] Points;
        internal bool[] Unavailable;
        internal double InterpolatedToSeconds = double.PositiveInfinity;
        internal Vector3[] Axes;
        internal double[] Angles;
        internal bool ReadInBatch;
    }

    // Built at the first read (#595): a propagation whose forces read no orientation of its central body reads none
    private Grid _grid;
    private readonly double _gridStepSeconds;
    private readonly long _gridStepTicks;

    // The origin of the grid, ticks of the calendar of the window start, the grid points i steps of whole ticks after it,
    // the window end and the reads in seconds from it (#389)
    private readonly long _originTicks;
    private readonly Time _windowEnd;
    private readonly double _windowEndSeconds;
    private readonly int _gridSize;
    private readonly Frame _frame;

    /// <summary>
    /// The ITRS of the Earth orientation parameters of the process when the propagator built this cache, null without
    /// them (#994): the body-fixed frame of every Earth wherever this cache is active on the thread, the run and every
    /// evaluation of its solution, so that a propagation is one Earth frame whatever the setting does after its build
    /// (<see cref="Body.CelestialBody.Frame"/>).
    /// </summary>
    internal Frames.ItrsFrame EarthFixedFrame { get; init; }

    /// <summary>
    /// The cache of the same frame that serves the reads before the first point of this one; null for none
    /// (<see cref="PropagationEphemerisCache.Earlier"/>).
    /// </summary>
    internal PropagationFrameOrientationCache Earlier { get; init; }

    /// <summary>
    /// The cache of the axes of the gravity model of the central body, where they are not the frame of the body (a model of
    /// the Moon in <c>MOON_PA</c>, the body in <c>MOON_ME</c>); null otherwise. Active with this cache.
    /// </summary>
    internal PropagationFrameOrientationCache GravityModel { get; init; }

    /// <summary>The body-fixed frame of this cache, the frame it was built on.</summary>
    internal Frame Frame => _frame;

    private const int BufferPoints = 2;

    /// <summary>
    /// Create a frame orientation cache for the given body-fixed frame over the specified time window; its grid is read at
    /// the first read of the cache (#595).
    /// </summary>
    /// <param name="window">Propagation time window (TDB).</param>
    /// <param name="bodyFixedFrame">The body-fixed frame to cache orientations for.</param>
    /// <param name="gridStep">Time between grid points (default: 60 seconds).</param>
    public PropagationFrameOrientationCache(
        Window window, Frame bodyFixedFrame, TimeSpan gridStep)
    {
        _frame = bodyFixedFrame ?? throw new ArgumentNullException(nameof(bodyFixedFrame));
        EarthFixedFrame = Configuration.Instance.EarthFixedFrame;
        _gridStepTicks = gridStep.Ticks;
        if (_gridStepTicks <= 0)
            throw new ArgumentOutOfRangeException(nameof(gridStep), "Grid step must be positive.");

        _gridStepSeconds = _gridStepTicks / (double)TimeSpan.TicksPerSecond;
        _originTicks = window.StartDate.DateTime.Ticks - BufferPoints * _gridStepTicks;
        _windowEnd = new Time(new DateTime(window.EndDate.DateTime.Ticks), TimeScale.TDB);
        _windowEndSeconds = (window.EndDate.DateTime.Ticks - _originTicks) / (double)TimeSpan.TicksPerSecond;
        long endTicks = window.EndDate.DateTime.Ticks + BufferPoints * _gridStepTicks;
        _gridSize = (int)((endTicks - _originTicks + _gridStepTicks - 1) / _gridStepTicks) + 1;
    }

    /// <summary>Reads the grid now, when it has not been read: the propagator reads it when it is built where a force
    /// reads the orientation, as before #595.</summary>
    internal void ReadGrid() => _ = CurrentGrid;

    /// <summary>Whether the grid has been read (<see cref="ReadGrid"/>, or the first read of the cache).</summary>
    internal bool IsBuilt => Volatile.Read(ref _grid) != null;

    /// <summary>Whether the grid, once read, was read in one native read per chunk (#966), not point by point.</summary>
    internal bool ReadInBatch => CurrentGrid.ReadInBatch;

    /// <summary>The number of points of the grid.</summary>
    internal int GridSize => _gridSize;

    /// <summary>The epoch of grid point <paramref name="index"/>, in TDB.</summary>
    internal Time GridEpoch(int index) => new(new DateTime(_originTicks + index * _gridStepTicks), TimeScale.TDB);

    /// <summary>The rotation and the angular velocity of grid point <paramref name="index"/> as read, and whether SPICE
    /// could not give it (#966: the tests compare them with the frame's own read).</summary>
    internal (Quaternion Rotation, Vector3 AngularVelocity, bool Unavailable) GridPoint(int index)
    {
        var grid = CurrentGrid;
        var point = grid.Points[index];
        return (point.Rotation, point.AngularVelocity, grid.Unavailable?[index] == true);
    }

    // The grid, read at the first call. Two threads reading a cache for the first time at once (the library serializes
    // the reads of one cache on the lock of its propagation) both read it, and the first published is kept: no lock is
    // held across the data provider's reads. The only write of _grid, so a grid once published is never replaced
    private Grid CurrentGrid
    {
        get
        {
            var grid = Volatile.Read(ref _grid);
            if (grid != null)
            {
                return grid;
            }

            var built = Build();
            return Interlocked.CompareExchange(ref _grid, built, null) ?? built;
        }
    }

    private Grid Build()
    {
        var grid = new Grid { Points = new OrientationPoint[_gridSize] };
        var points = grid.Points;
        // The frame's own read, as when the propagator read the grid at its construction, outside any cache: the first
        // read of the cache comes inside its scope, where the frame's read would come back here
        using var noCache = Frame.SuspendOrientationCache();
        if (_frame.ReadsOrientationFromSpiceByName && TryReadBatched(points))
        {
            grid.ReadInBatch = true;
            PrepareIntervals(grid);
            return grid;
        }

        for (int i = 0; i < _gridSize; i++)
        {
            double epochSec = i * _gridStepSeconds;
            var epoch = new Time(new DateTime(_originTicks + i * _gridStepTicks), TimeScale.TDB);
            StateOrientation so;
            try
            {
                so = _frame.GetStateOrientationToIcrf(epoch);
            }
            catch (InvalidOperationException)
            {
                grid.Unavailable ??= new bool[_gridSize];
                grid.Unavailable[i] = true;
                points[i] = new OrientationPoint(Quaternion.Identity, Vector3.Zero, epochSec);
                continue;
            }

            points[i] = new OrientationPoint(so.Rotation, so.AngularVelocity, epochSec);
        }

        if (grid.Unavailable != null)
        {
            // The grid starts two steps before the window start, so a grid point lies on the window start: a start inside
            // the coverage needs no boundary read (the points before it are unavailable, and a read there goes to the data
            // provider). The coverage ends between the window end and the first grid point after it: that point becomes
            // the orientation at the window end
            int after = LastPointAtOrBefore(points, _windowEndSeconds) + 1;
            if (after < _gridSize && grid.Unavailable[after] && TryReadBoundary(grid, after))
            {
                grid.InterpolatedToSeconds = _windowEndSeconds;
            }
        }

        PrepareIntervals(grid);
        return grid;
    }

    // The grid in one native read per chunk of epochs, one lock each, where the frame's own read is SPICE's by its name (#966:
    // one read and two locks per point before, 2890 acquisitions for a day, which made the constructors of propagators on
    // several threads wait on each other): the same doubles, the native body of each epoch that of the read of one epoch.
    // False where any epoch fails or the frame is not read by name: the grid is then read point by point, which keeps a
    // point SPICE cannot give as unavailable and throws for a frame SPICE does not know, as before. It leaves no
    // orientation of the frame's last epoch (Frame.LastOrientation, #541), which a later read at that epoch reads again
    private bool TryReadBatched(OrientationPoint[] points)
    {
        var epochs = new Time[_gridSize];
        for (int i = 0; i < _gridSize; i++)
        {
            epochs[i] = new Time(new DateTime(_originTicks + i * _gridStepTicks), TimeScale.TDB);
        }

        var rotations = new Quaternion[_gridSize];
        var angularVelocities = new Vector3[_gridSize];
        if (!SpiceApi.Instance.TryReadOrientationPoints(epochs, _frame, rotations, angularVelocities, onReplica: true))
        {
            return false;
        }

        for (int i = 0; i < _gridSize; i++)
        {
            points[i] = new OrientationPoint(rotations[i], angularVelocities[i], i * _gridStepSeconds);
        }

        return true;
    }

    // The axis and the angle of each interval (#956), after the boundary read, so that the interval ending at the window
    // end is prepared from the orientation read there. An interval with an unavailable end (its placeholder the identity)
    // or past the boundary point is never interpolated (Locate refuses it), so its values are never read
    private static void PrepareIntervals(Grid grid)
    {
        var points = grid.Points;
        grid.Axes = new Vector3[points.Length - 1];
        grid.Angles = new double[points.Length - 1];
        for (int i = 0; i < points.Length - 1; i++)
        {
            (grid.Axes[i], grid.Angles[i]) = Quaternion.RelativeAxisAngle(points[i].Rotation, points[i + 1].Rotation);
        }
    }

    // The index of the last grid point at or before the epoch, -1 when there is none
    private int LastPointAtOrBefore(OrientationPoint[] points, double epochSeconds)
    {
        int index = -1;
        while (index + 1 < _gridSize && points[index + 1].EpochSeconds <= epochSeconds)
        {
            index++;
        }

        return index;
    }

    // Replaces the unavailable point at index by the orientation at the window end, when SPICE gives it
    private bool TryReadBoundary(Grid grid, int index)
    {
        StateOrientation so;
        try
        {
            so = _frame.ReadStateOrientationToICRF(_windowEnd);
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        grid.Points[index] = new OrientationPoint(so.Rotation, so.AngularVelocity, _windowEndSeconds);
        grid.Unavailable[index] = false;
        return true;
    }

    /// <summary>
    /// Get interpolated orientation at the given epoch using the exact SLERP for rotation (#561)
    /// and linear interpolation for angular velocity.
    /// </summary>
    public StateOrientation GetOrientation(in Time epoch)
    {
        if (!Locate(epoch, out var grid, out int index, out double ratio))
        {
            var read = ReadAt(epoch);
            return new StateOrientation(read.Rotation, read.AngularVelocity, epoch, Frame.ICRF);
        }

        return new StateOrientation(Rotation(grid, index, ratio), AngularVelocity(grid, index, ratio), epoch, Frame.ICRF);
    }

    /// <summary>
    /// The rotation of <see cref="GetOrientation"/>, the same doubles, without allocating.
    /// </summary>
    internal Quaternion GetRotation(in Time epoch)
    {
        if (!Locate(epoch, out var grid, out int index, out double ratio))
        {
            return ReadAt(epoch).Rotation;
        }

        return Rotation(grid, index, ratio);
    }

    /// <summary>
    /// The rotation and the angular velocity of <see cref="GetOrientation"/>, the same doubles, without allocating.
    /// </summary>
    internal void GetRotationAndAngularVelocity(in Time epoch, out Quaternion rotation, out Vector3 angularVelocity)
    {
        if (!Locate(epoch, out var grid, out int index, out double ratio))
        {
            var read = ReadAt(epoch);
            rotation = read.Rotation;
            angularVelocity = read.AngularVelocity;
            return;
        }

        rotation = Rotation(grid, index, ratio);
        angularVelocity = AngularVelocity(grid, index, ratio);
    }

    // The exact SLERP over the interval from its precomputed axis and angle (#956): Quaternion.SlerpByAxisAngle of its two
    // points, bit for bit
    private static Quaternion Rotation(Grid grid, int index, double ratio) =>
        Quaternion.SlerpAboutAxis(grid.Points[index].Rotation, grid.Axes[index], grid.Angles[index], ratio);

    // The angular velocity, linear over the interval
    private static Vector3 AngularVelocity(Grid grid, int index, double ratio) =>
        grid.Points[index].AngularVelocity.LinearInterpolation(grid.Points[index + 1].AngularVelocity, ratio);

    /// <summary>
    /// The grid, the interval that holds <paramref name="epoch"/> (from point <paramref name="index"/> to the next) and its
    /// position in it, in [0, 1]; false when the grid cannot give it (outside the grid, an unavailable point, or past the
    /// boundary point read at the window end).
    /// </summary>
    private bool Locate(in Time epoch, out Grid grid, out int index, out double ratio)
    {
        // The exact time of the state being evaluated when the epoch is its label, the label otherwise (#389)
        double t = StageTime.SecondsFrom(epoch, _originTicks);
        grid = CurrentGrid;
        var points = grid.Points;
        index = 0;
        ratio = 0.0;

        // Outside the grid the frame is read at the epoch, never held at its first or last point (#626)
        if (t < points[0].EpochSeconds || t > points[_gridSize - 1].EpochSeconds)
        {
            return t < points[0].EpochSeconds && Earlier != null && Earlier.Locate(epoch, out grid, out index, out ratio);
        }

        int idx = (int)(t / _gridStepSeconds);
        idx = System.Math.Clamp(idx, 0, _gridSize - 2);

        var unavailable = grid.Unavailable;
        if (unavailable != null && (unavailable[idx] || unavailable[idx + 1] || t > grid.InterpolatedToSeconds))
        {
            return false;
        }

        var p0 = points[idx];
        var p1 = points[idx + 1];
        double dt = p1.EpochSeconds - p0.EpochSeconds;
        index = idx;
        ratio = dt > 0 ? (t - p0.EpochSeconds) / dt : 0.0;
        ratio = System.Math.Clamp(ratio, 0.0, 1.0);
        return true;
    }

    // The orientation at the epoch from the data provider, never through this cache (the frame's own read would come back
    // here while the cache is active): it throws only when SPICE has no orientation at the epoch
    private StateOrientation ReadAt(in Time epoch)
    {
        try
        {
            // Outside the cache of the thread, as the grid is read: the read of a managed frame (an ItrsFrame of the Earth,
            // #994) goes through GetStateOrientationToIcrf, which would come back to this cache without end
            using var noCache = Frame.SuspendOrientationCache();
            return _frame.ReadStateOrientationToICRF(epoch);
        }
        catch (InvalidOperationException exception)
        {
            throw new InvalidOperationException(
                $"The orientation of {_frame.Name} is not available at {epoch}: {exception.Message}", exception);
        }
    }
}
