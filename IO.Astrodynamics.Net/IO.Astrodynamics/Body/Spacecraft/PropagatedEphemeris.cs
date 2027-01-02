// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Body.Spacecraft;

/// <summary>
/// The tables of states a caller gave a spacecraft without a solution (<see cref="Spacecraft.AddPropagatedStates"/>), in
/// ICRF relative to their central body, one arc per window (decisions 83 to 89 of #668, #792): the trajectory of an
/// ephemeris given by the caller (#955, C5, decided by S. Guillet, 2026-12-11), read by Lagrange interpolation. A spacecraft
/// propagated numerically reads its solution instead (<see cref="SolutionTrajectory"/>), and the tables are refused on it.
/// </summary>
/// <remarks>
/// <para>
/// The arcs are immutable arrays in epoch order, replaced as a whole under a lock of the writers, so that the reads take
/// no lock and never sort (#522). A read interpolates the 8 states of its arc nearest to its epoch, found by a binary
/// search (<see cref="Lagrange.InterpolateSorted"/>). Of two states nearer each other than
/// <see cref="StencilSpacingFraction"/> of the mean spacing of those 8, the one farther from the epoch is left out of the
/// read (#742). A read inside an arc whose stencil amplifies the errors of its states by more than
/// <see cref="StencilLebesgueBound"/> takes a balanced stencil, 4 states on each side spaced as their distance to the
/// epoch (#861): beside a window of a much shorter step, the 8 nearest lie on one side of the read; a read at a stored
/// epoch or within the light-time margin outside an arc is unchanged.
/// </para>
/// <para>
/// Before 12.0.0 the tables also held the output states of a propagation, split into arcs at its impulses (#540); those
/// arcs serve the SPK alone since #955 (<see cref="SpkArcs"/>), and the arcs of the tables never touch.
/// </para>
/// </remarks>
internal sealed class PropagatedEphemeris : IPropagatedTrajectory
{
    /// <summary>
    /// The smallest distance of two nodes of a read, as a fraction of the mean spacing of the 8 states of the arc nearest to
    /// its epoch (<see cref="Lagrange.InterpolateSorted"/>, #742): of two states nearer each other than that, the one farther
    /// from the epoch is left out of the read and the next state outwards taken in its place; the stored states stay as
    /// given. Two nodes δ apart make Lagrange basis polynomials of the order of h/δ, which amplify the error of each state,
    /// the rounding of the epoch of an SGP4 state for instance (about 0.77 mm per tick at 7.7 km/s).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The ceiling: no state of the grid of a propagation may be left out (its SPK, <see cref="SpkArcs"/>). They are
    /// at least a tenth of the step from an impulse (<see cref="SpkArcs.DropFraction"/>) and from the window end (a
    /// closer arc of 3 states is filled), and the mean spacing of 8 of them is at most about 1.1 step, so a fraction of
    /// 0.05 leaves their reads unchanged, to the bit, with a margin of about 2; a tenth would leave none.
    /// </para>
    /// <para>
    /// Measured on the SGP4 states of the ISS and of a GTO (CZ-3C DEB, 39348) every h, 10 to 300 s, with one more state δ
    /// after a state at the end, in the middle or at the start (Linux x64, 2026-11-30), the reads against SGP4 over 2 h
    /// around it: at 60 s, a pair 11 ticks apart read 5.1e3 m off, 100 µs apart 10 m. Where the rounding of the states
    /// limits the grid (10 to 120 s, 8.7e-4 m at worst without the extra state), keeping the extra state reads at worst
    /// 8.8e-2 m at δ = 0.003 h, 1.8e-2 m at 0.01 h, 1.2e-2 m at 0.02 h, 8.0e-3 m at 0.03 h, then 1.0e-3 to 4.2e-3 m from
    /// 0.045 h to 0.1 h, not decreasing with δ (2.8e-3 m at 0.045 h, the ISS at 60 s in the middle). A twentieth of the
    /// mean spacing, 0.043 h for one pair among 8 states, leaves out the states that cost centimetres. A read that leaves
    /// one out has the accuracy of the states without it: where the truncation of the grid dominates (the ISS at 300 s,
    /// 26 m at the end), the state left out would have helped (1.6 m with it).
    /// </para>
    /// </remarks>
    internal const double StencilSpacingFraction = 0.05;

    /// <summary>
    /// The largest amplification of the errors of its states a read inside an arc takes as it is, the Lebesgue function of
    /// its stencil at its epoch, Σ|ℓᵢ| (<see cref="Lagrange.InterpolateSorted"/>, #861, decided by S. Guillet, 2026-12-05):
    /// above it, the read takes a balanced stencil, 4 states on each side of the epoch spaced as their distance to it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The floor: no read of the outputs of a propagation may change. Their stencils reach 8.55 (the 218 arcs of the 93
    /// cases of <c>PropagatedArcsTests</c>, the outputs of <c>TlePropagator</c>, RK7(8) and a fixed-step integrator over windows of
    /// 606, 663 and 3600 s; 6.1e6 reads, Linux x64, 2026-12-05), and those of any grid of one step whose first and last
    /// steps are 0.1 to 1 and 0.1 to 1.05 step 8.39: a bound of 32 leaves them unchanged, to the bit, with a margin of 3.7.
    /// </para>
    /// <para>
    /// The ceiling: beside a window of a much shorter step given to <c>Spacecraft.AddPropagatedStates</c>, the 8 nearest
    /// states lie in the window, on one side of the read, and amplify the errors of the states by 6.4e6 to 4.8e15 (the ISS's
    /// SGP4 states every 60 s with a window over [3600, 3660] s every 2 to 0.1 s: 0.444 m to 5.07e11 m off SGP4). With the
    /// bound of 32 they read 8.65e-4 m (the floor of the 60 s grid) at 2, 1 and 0.5 s and 8.05e-3 m at 0.1 s, the error of
    /// a state, about 0.25 mm, times the bound; 16 is within 2 of the floor, 64 reads 1.7e-2 m at 0.1 s.
    /// </para>
    /// </remarks>
    internal const double StencilLebesgueBound = 32.0;

    private readonly object _writeLock = new();

    // The arcs in time order, each in epoch order, and the first epoch of each
    private sealed class Snapshot
    {
        internal static readonly Snapshot Empty = new(Array.Empty<StateVector[]>());

        internal Snapshot(StateVector[][] arcs)
        {
            Arcs = arcs;
            Starts = new Time[arcs.Length];
            for (int k = 0; k < arcs.Length; k++)
            {
                Starts[k] = arcs[k][0].Epoch;
                Count += arcs[k].Length;
            }
        }

        internal StateVector[][] Arcs { get; }
        internal Time[] Starts { get; }
        internal int Count { get; }

        // The arc of an epoch: the last one that starts at or before it, the first one before every arc
        internal int ArcIndex(in Time epoch)
        {
            int lo = 1, hi = Starts.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (Starts[mid] <= epoch) lo = mid + 1;
                else hi = mid;
            }

            return lo - 1;
        }
    }

    private volatile Snapshot _snapshot = Snapshot.Empty;

    /// <summary>The number of states of the tables.</summary>
    internal int Count => _snapshot.Count;

    internal void Clear()
    {
        lock (_writeLock)
        {
            _snapshot = Snapshot.Empty;
        }
    }

    /// <inheritdoc />
    public CelestialItem CentralBody
    {
        get
        {
            var arcs = _snapshot.Arcs;
            return arcs.Length > 0 ? (CelestialItem)arcs[0][0].Observer : null;
        }
    }

    /// <inheritdoc />
    public Window Coverage
    {
        get
        {
            var arcs = _snapshot.Arcs;
            if (arcs.Length == 0) throw new InvalidOperationException("No state is stored.");
            return new Window(arcs[0][0].Epoch, arcs[^1][^1].Epoch);
        }
    }

    /// <inheritdoc />
    public IEnumerable<Time> Discontinuities => _snapshot.Arcs.Skip(1).Select(arc => arc[0].Epoch);

    /// <summary>The arcs of the tables, the windows given to <see cref="Spacecraft.AddPropagatedStates"/>, which the SPK
    /// of a spacecraft of tables writes as they are (<see cref="Spacecraft.WriteEphemeris(System.IO.FileInfo)"/>).</summary>
    internal IReadOnlyList<StateVector[]> KernelArcs() => _snapshot.Arcs;

    /// <inheritdoc />
    public bool CoversKernelWindow(in Window window) => Covers(window);

    /// <inheritdoc />
    /// <remarks>The tables read at each epoch of the grid, one arc: a window covered holds no gap, so no discontinuity.
    /// Never filled (#1090): the tables are the states of the caller, the only ones there are.</remarks>
    public IReadOnlyList<StateVector[]> KernelArcs(in Window window, TimeSpan step)
    {
        var states = new List<StateVector>();
        foreach (var epoch in window.Sample(step, includeEnd: true))
        {
            states.Add(StateWithin(epoch, 0.0) ?? throw new InvalidOperationException($"No state is stored at {epoch.ToTdb()}."));
        }

        return [states.ToArray()];
    }

    /// <inheritdoc />
    public string DescribeCoverage() =>
        string.Join(", ", _snapshot.Arcs.Select(arc => $"[{arc[0].Epoch.ToTdb()}, {arc[^1].Epoch.ToTdb()}]"));

    /// <summary>
    /// Adds the states of one window (decisions 83 and 84 of #668, #792, decided by S. Guillet, 2026-11-23): when the hull
    /// of their epochs, closed, meets no stored arc (touching counts as meeting), they make a new arc, inserted in time
    /// order; otherwise the arcs the hull meets are merged, so a window over the gap between two windows joins them, and
    /// each state joins the merged arc, replacing a state at the same epoch. A gap inside the states of one call is not
    /// detected: they are one window.
    /// </summary>
    internal void Add(IEnumerable<StateVector> states)
    {
        ArgumentNullException.ThrowIfNull(states);
        var added = states.ToArray();
        if (added.Length == 0) return;
        lock (_writeLock)
        {
            var arcs = _snapshot.Arcs.Select(a => a.ToList()).ToList();
            var min = added[0].Epoch;
            var max = min;
            foreach (var sv in added)
            {
                if (sv.Epoch < min) min = sv.Epoch;
                if (sv.Epoch > max) max = sv.Epoch;
            }

            // The arcs the hull [min, max] meets, consecutive since the arcs are disjoint and in time order
            int first = -1, last = -1;
            for (int k = 0; k < arcs.Count; k++)
            {
                if (arcs[k][0].Epoch <= max && arcs[k][^1].Epoch >= min)
                {
                    if (first < 0) first = k;
                    last = k;
                }
            }

            List<StateVector> target;
            if (first < 0)
            {
                // A window apart from every arc: an arc of its own, in time order
                target = new List<StateVector>(added.Length);
                int at = 0;
                while (at < arcs.Count && arcs[at][0].Epoch < min) at++;
                arcs.Insert(at, target);
            }
            else
            {
                // The gaps the window covers close
                target = arcs[first];
                for (int k = first + 1; k <= last; k++)
                {
                    target.AddRange(arcs[k]);
                }

                arcs.RemoveRange(first + 1, last - first);
            }

            foreach (var sv in added)
            {
                Insert(target, sv);
            }

            _snapshot = new Snapshot(arcs.Select(a => a.ToArray()).ToArray());
        }
    }

    // Inserts a state in epoch order, replacing a state at the same epoch
    private static void Insert(List<StateVector> arc, StateVector sv)
    {
        int lo = 0, hi = arc.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (arc[mid].Epoch < sv.Epoch) lo = mid + 1;
            else hi = mid;
        }

        if (lo < arc.Count && arc[lo].Epoch == sv.Epoch)
        {
            arc[lo] = sv;
        }
        else
        {
            arc.Insert(lo, sv);
        }
    }

    /// <summary>
    /// Whether one arc of the tables holds <paramref name="window"/>, to the tick of TDB (decision 86 of #668): a window
    /// that meets a gap is not covered.
    /// </summary>
    public bool Covers(in Window window)
    {
        var start = window.StartDate.ToTdb();
        var end = window.EndDate.ToTdb();
        foreach (var arc in _snapshot.Arcs)
        {
            if ((start - arc[0].Epoch.ToTdb()).Ticks >= 0 && (arc[^1].Epoch.ToTdb() - end).Ticks >= 0) return true;
        }

        return false;
    }

    /// <summary>
    /// The ticks a read may lie outside an arc for a margin in seconds, the light time of a corrected read (#527): the
    /// margin rounded up, and one tick more, the resolution of a <see cref="Time"/> a corrected epoch is rounded to.
    /// </summary>
    internal static long Slack(double margin) =>
        (long)System.Math.Ceiling(margin * TimeSpan.TicksPerSecond) + (margin > 0.0 ? 1 : 0);

    /// <summary>
    /// The Lagrange interpolation of the 8 states nearest to <paramref name="epoch"/> in the arc that reads it, null when
    /// none does (decisions 85, 87 and 91 of #668, decided by S. Guillet, 2026-11-23). An epoch inside an arc (from its
    /// first epoch to its last) is read by that arc. Outside every arc, an arc of two states or more reads an epoch within
    /// it widened by <paramref name="margin"/> seconds on each side (<see cref="Slack"/>, 85), and the nearest arc that
    /// reads it does, the later one on a tie (91), so that a corrected read in a gap within the margin of two arcs reads the
    /// nearer. An arc of one state reads its own epoch only (87). A read in a gap outside every widened arc gives null.
    /// </summary>
    public StateVector StateWithin(in Time epoch, double margin)
    {
        var snapshot = _snapshot;
        var arcs = snapshot.Arcs;
        if (arcs.Length == 0) return null;
        var t = epoch.ToTdb();
        int k = snapshot.ArcIndex(epoch);
        if (!Holds(arcs[k], t))
        {
            long slack = Slack(margin);
            k = -1;
            long nearest = long.MaxValue;
            for (int j = 0; j < arcs.Length; j++)
            {
                if (Reads(arcs[j], t, slack, out long distance) && distance <= nearest)
                {
                    k = j;
                    nearest = distance;
                }
            }

            if (k < 0) return null;
        }

        return Lagrange.InterpolateSorted(arcs[k], epoch, 8, StencilSpacingFraction, StencilLebesgueBound);
    }

    // Whether a TDB epoch lies within an arc, its ends included
    private static bool Holds(StateVector[] arc, in Time tdb) =>
        (arc[0].Epoch.ToTdb() - tdb).Ticks <= 0 && (tdb - arc[^1].Epoch.ToTdb()).Ticks <= 0;

    // Whether an arc reads a TDB epoch within slack ticks, and the ticks from its hull: an arc of one state its own epoch
    private static bool Reads(StateVector[] arc, in Time tdb, long slack, out long distance)
    {
        long before = (arc[0].Epoch.ToTdb() - tdb).Ticks;
        long after = (tdb - arc[^1].Epoch.ToTdb()).Ticks;
        distance = System.Math.Max(0L, System.Math.Max(before, after));
        return arc.Length == 1 ? before == 0 && after == 0 : distance <= slack;
    }
}
