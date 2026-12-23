// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Body.Spacecraft;

/// <summary>
/// The arcs of the SPK of a propagated spacecraft (#540): states of its solution on a grid, split at each impulse, so that
/// no segment of the SPK interpolates across the jump of the velocity. Each arc holds the state after the impulse that
/// opens it, the states of the grid strictly inside it and the state before the impulse that closes it, both at the
/// impulse's epoch. A state of the grid closer to an impulse than <see cref="DropFraction"/> of its distance to the next
/// one away from it is dropped, the impulse's state kept: two nodes that close make the interpolation ill-conditioned. The
/// first and the last state of the grid, the ends of the window, are kept, but where an impulse falls on an end: there the
/// state the impulse gives (the start) or the state before it (the end) takes its place. An arc of which the file would
/// hold fewer than <see cref="MinimumArcStates"/> states takes <see cref="FilledArcStates"/> states of the solution, evenly
/// spaced over it, its two ends kept, when they can be <see cref="MinimumFillSpacing"/> apart. An arc of zero length (two
/// impulses at one event), or between two impulses and not longer than <see cref="SameEpochTolerance"/>, is not written;
/// an impulse at the end of the propagation, which the last segment of the solution carries, a segment of zero length
/// (#575), opens a last arc of one state, the state after it, which the SPK leaves out; an impulse that no segment of the
/// solution carries closes the last arc. Impulses each within <see cref="SameEpochTolerance"/> of the one before are one
/// epoch of the SPK (#579, decided by S. Guillet, 2026-11-17): the arc after them opens at the first with the state after
/// them all (the position of the first, its velocity after it plus the jump of each later one).
/// </summary>
/// <remarks>
/// The stored states of 11.x, which every read of the spacecraft interpolated (#540, #575, #579); since #955 the reads take
/// the solution as it is (C6: a read between two impulses within 2 µs gives the state between them), and the grouping and
/// the arcs serve the SPK alone, which cannot hold an arc shorter than 2 µs.
/// </remarks>
internal static class SpkArcs
{
    /// <summary>Two impulses within 2 µs are one epoch of the SPK (the same-epoch rule of the attitude timeline): no arc
    /// between them, the arc after them opening at the first (#579).</summary>
    internal const double SameEpochTolerance = 2.0e-6;

    /// <summary>
    /// An output closer to an impulse than this fraction of its distance to the next output away from the impulse (the
    /// output step) is dropped. Kept beside the impulse's state, such a node makes the Lagrange interpolation of the arc
    /// ill-conditioned, and the SPK more so, its epochs doubles of 1.2e-7 s resolution: an output 3 µs from the impulse put
    /// the SPK 301 m off at 10 s outputs, 1 804 m at 60 s; one 0.1 s from it 5.7e-3 m (review of PR 1 of #554, ARC-1).
    /// Measured on #540's LEO, RK7(8), 1, 10 and 60 s outputs, the output 1e-4 to 0.5 step from the impulse on either side:
    /// below a tenth of the step, dropping it keeps the SPK at its floor, 4e-4 to 1.5e-3 m, where keeping it costs up to
    /// 3.3e-3 m (1 s outputs) and 2.5e-3 m (10 and 60 s outputs) at 0.04 step; above, keeping it is as good or better, the
    /// managed reads at 60 s outputs most (1.6e-4 against 3.8e-4 m at 0.2 step).
    /// </summary>
    internal const double DropFraction = 0.1;

    /// <summary>
    /// The smallest spacing of the states of a filled arc, s: a shorter arc keeps its states (its interpolation over less
    /// than 15 µs is linear within 3e-10 m), so that the states of an arc are distinct epochs of the SPK, doubles of
    /// 1.2e-7 s resolution in 2024, 9.5e-7 s until 2136 (review of PR 1 of #554, spk-F2: 16 states over 2.1 µs collided).
    /// </summary>
    internal const double MinimumFillSpacing = 1.0e-6;

    /// <summary>An arc with fewer states than this in the file is filled from the solution, that of a window without an impulse
    /// included since #1090: the states of a
    /// segment of the full degree, <see cref="Kernels.SpkWriter.MaximumDegree"/>, whose error is that of the step. Below it
    /// the degree fell to the number of states less one, over the whole arc: 4.1 m off in LEO at 4 states every 60 s, 0.21 m
    /// at 5, 1.1e-2 m at 6 (#1088; 4 before 13.2.0).</summary>
    internal const int MinimumArcStates = Kernels.SpkWriter.MaximumDegree + 1;

    /// <summary>The number of states of a filled arc, its ends included.</summary>
    internal const int FilledArcStates = 16;

    /// <summary>
    /// The arcs of the states of a propagation, split at its impulses.
    /// </summary>
    /// <param name="outputs">The states of the grid, in ICRF, in epoch order.</param>
    /// <param name="impulses">The impulses, their states in ICRF, in epoch order; the state after the last one null when no
    /// segment of the solution carries it: the states end with the state before it. An impulse at the end of the
    /// propagation is carried by a last segment of zero length (#575).</param>
    /// <param name="fill">The state of the solution at an epoch inside an arc, in ICRF, for the short arcs; null for no
    /// fill.</param>
    internal static StateVector[][] Build(IReadOnlyList<StateVector> outputs, IReadOnlyList<ImpulseBoundary> impulses,
        Func<Time, StateVector> fill)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        ArgumentNullException.ThrowIfNull(impulses);
        var arcs = new List<StateVector[]>(impulses.Count + 1);
        int o = 0;
        // The first impulse of a group within the same-epoch tolerance whose arcs between were not stored (#579)
        int groupStart = -1;
        for (int k = 0; k <= impulses.Count; k++)
        {
            // An impulse that the solution does not carry ends it: no arc after it
            if (k > 0 && impulses[k - 1].After == null) break;
            bool opened = k > 0, closed = k < impulses.Count;
            var arc = new List<StateVector>();
            if (opened) arc.Add(impulses[k - 1].After);
            for (; o < outputs.Count; o++)
            {
                // An output at or after the closing impulse belongs to the next arc
                if (closed && outputs[o].Epoch >= impulses[k].Epoch) break;
                if (opened && IsTooNear(outputs, o, impulses[k - 1].Epoch, true)) continue;
                if (closed && IsTooNear(outputs, o, impulses[k].Epoch, false)) continue;
                arc.Add(outputs[o]);
            }

            if (closed) arc.Add(impulses[k].Before);
            if (arc.Count == 0) continue;

            // An arc of zero length holds no motion (two impulses at one event), and one between impulses shorter than the
            // same-epoch tolerance is one epoch; at the ends of the window the first and the last output keep their arc
            bool bounded = opened || closed;
            double span = (arc[^1].Epoch - arc[0].Epoch).TotalSeconds;
            if (opened && !closed && span <= 0.0)
            {
                // An impulse at the end of the propagation (#575): the last arc is its state after alone (the last output,
                // at the same epoch, is the same state), so that the reads at the end give the state the solution ends with;
                // after a group of impulses within the same-epoch tolerance, the state after them all at the first (#579)
                arcs.Add([groupStart >= 0 ? AfterGroup(impulses, groupStart, k - 1) : arc[0]]);
                groupStart = -1;
                continue;
            }

            if (bounded && (span <= 0.0 || opened && closed && span <= SameEpochTolerance))
            {
                // Impulses at one event keep the state after the last, at their epoch, as before
                if (opened && closed && span > 0.0 && groupStart < 0) groupStart = k - 1;
                continue;
            }

            if (IsShort(arc) && fill != null && span >= (FilledArcStates - 1) * MinimumFillSpacing)
            {
                arc = Fill(arc[0], arc[^1], fill);
            }

            // The arc after a group of impulses opens at the first of them with the state after them all (#579)
            if (opened && groupStart >= 0)
            {
                arc[0] = AfterGroup(impulses, groupStart, k - 1);
            }

            groupStart = -1;
            arcs.Add(arc.ToArray());
        }

        return arcs.ToArray();
    }

    // The state after the impulses first..last, one epoch, at the epoch of the first: its position, and its velocity after
    // it plus the jump of each later one (the state after the last, at a velocity that differs by that jump over at most the
    // tolerance of each, a few 1e-5 m/s in LEO)
    private static StateVector AfterGroup(IReadOnlyList<ImpulseBoundary> impulses, int first, int last)
    {
        var opening = impulses[first].After;
        var velocity = opening.Velocity;
        for (int j = first + 1; j <= last; j++)
        {
            velocity += impulses[j].After.Velocity - impulses[j].Before.Velocity;
        }

        return new StateVector(opening.Position, velocity, opening.Observer, opening.Epoch, opening.Frame);
    }

    // An output closer to the impulse than DropFraction of its distance to the next output away from it; the first and the
    // last output, which have none, are kept
    private static bool IsTooNear(IReadOnlyList<StateVector> outputs, int o, in Time impulse, bool opening)
    {
        int neighbour = opening ? o + 1 : o - 1;
        if (neighbour < 0 || neighbour >= outputs.Count) return false;
        var epoch = outputs[o].Epoch;
        double distance = System.Math.Abs((epoch - impulse).TotalSeconds);
        double step = System.Math.Abs((outputs[neighbour].Epoch - epoch).TotalSeconds);
        return distance < DropFraction * step;
    }

    // Fewer states than MinimumArcStates in the file, which leaves out a state too near another (Spacecraft.SpkNodes, #858):
    // the end of the window is appended however close to the last state of the grid, so a window a little longer than 6
    // steps holds 8 states and the file 7 (review of #1090: 81 mm off in LEO at 120 s). An arc of FilledArcStates states or
    // more, a grid with at most its ends too near, keeps enough of them
    private static bool IsShort(List<StateVector> arc) =>
        arc.Count < MinimumArcStates || arc.Count < FilledArcStates && Spacecraft.SpkNodes(arc.ToArray()).Length < MinimumArcStates;

    // FilledArcStates states evenly spaced over an arc, its two end states kept, stepped in TAI from a UTC epoch: a UTC
    // calendar skips the leap seconds, so the states after one came 1 s late, the last of them past the impulse (#1088)
    private static List<StateVector> Fill(StateVector first, StateVector last, Func<Time, StateVector> fill)
    {
        var filled = new List<StateVector>(FilledArcStates) { first };
        double span = (last.Epoch - first.Epoch).TotalSeconds;
        var start = first.Epoch.Scale == TimeScale.UTC ? first.Epoch.ConvertTo(TimeScale.TAI) : first.Epoch;
        for (int i = 1; i < FilledArcStates - 1; i++)
        {
            filled.Add(fill(start.AddSeconds(span * i / (FilledArcStates - 1))));
        }

        filled.Add(last);
        return filled;
    }
}
