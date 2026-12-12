// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Propagator;

/// <summary>
/// The attitude timeline of a propagation (#539): the activations of its maneuver chain in epoch order, each in force from
/// its epoch to the next one, laid by the run, then frozen on its solution (<see cref="PropagationSolution.Attitude"/>),
/// which the spacecraft reads (#955, C9, decided by S. Guillet, 2026-12-11). An attitude law (<see cref="Attitude"/>) is
/// evaluated on the state of the solution at the epoch read; the attitude of an impulse (its front along ΔV) is discrete,
/// held over its interval.
/// </summary>
/// <remarks>
/// <para>
/// The epochs come from the maneuver chain: an attitude activates at its <see cref="Maneuver.Maneuver.MinEpoch"/> or at the
/// end of the previous maneuver's <see cref="Maneuver.Maneuver.ManeuverWindow"/>, whichever is later; the attitude of an
/// impulse at the opening of its thrust window, no earlier than the start of the propagation or the last activation; after
/// the <see cref="Maneuver.Maneuver.ManeuverWindow"/> of an impulse, the law in force before it resumes, unless an attitude
/// chained after the impulse activates there, later in the chain, at the same epoch.
/// </para>
/// <para>
/// Frozen, it holds what a read needs whatever happens after the run: the activations, the discrete orientations of the
/// impulses, the centre each law was resolved to (<see cref="Maneuver.Maneuver.ManeuverCenter"/>, which the next re-arm
/// restores to the one given), the spacecraft of the run, whose body axes the laws read (<see cref="Maneuver.Maneuver.UseBodyAxesOf"/>:
/// a later plan of the maneuver on another spacecraft does not change them) and the solution, whose rotation to ICRF the
/// states take. Before 12.0.0 each law was sampled at the outputs of the run into the attitude record of the spacecraft,
/// which interpolated them: a residual against the law that grew as the square of the output step (#592).
/// </para>
/// </remarks>
internal sealed class AttitudeTimeline
{
    /// <summary>
    /// The half span of the central difference that gives the angular velocity of a law (<see cref="OrientationWithin"/>),
    /// 0.5 s: the law is evaluated at t − δ and t + δ, inside the interval of its activation (#955, C9).
    /// </summary>
    /// <remarks>Measured against the exact rate of the LVLH frame of a two-body orbit, h / r² about h
    /// (<c>ExactAttitudeTests.RateAgainstTheLvlhRate</c>), docs/reference/attitudes.md, "The attitude of a propagated
    /// spacecraft".</remarks>
    internal const double RateHalfSpanSeconds = 0.5;

    // An activation of the run: an attitude law and the centre it was resolved to, or a discrete rotation to ICRF
    private readonly record struct Activation(Time Epoch, Attitude Law, CelestialItem Center, Quaternion Rotation);

    // An interval of the frozen timeline: from Start to the start of the next, a law about its centre or a held rotation
    private readonly record struct Interval(Time Start, Attitude Law, CelestialItem Center, Quaternion Rotation);

    private readonly List<Activation> _activations = new();
    private Interval[] _intervals;
    private PropagationSolution _solution;
    private Spacecraft _spacecraft;

    /// <summary>The attitude law activated last, null before any.</summary>
    internal Attitude CurrentLaw { get; private set; }

    /// <summary>The epoch of the last activation, null before any.</summary>
    internal Time? LastEpoch => _activations.Count > 0 ? _activations[^1].Epoch : null;

    /// <summary>Activates <paramref name="law"/> at <paramref name="epoch"/>, about the centre the run resolved for it.</summary>
    internal void ActivateLaw(in Time epoch, Attitude law)
    {
        _activations.Add(new Activation(epoch, law, law.ManeuverCenter, Quaternion.Identity));
        CurrentLaw = law;
    }

    /// <summary>Activates the discrete attitude <paramref name="orientation"/>, a rotation to ICRF, at
    /// <paramref name="epoch"/>; the current law is kept, to resume after it.</summary>
    internal void ActivateDiscrete(in Time epoch, StateOrientation orientation)
    {
        _activations.Add(new Activation(epoch, null, null, orientation.Rotation));
    }

    /// <summary>
    /// Freezes the timeline on the solution of its run: the identity of ICRF from the start of the solution, then each
    /// activation, a chain of activations each within <see cref="SpacecraftFrame.SameEpochTolerance"/> of the one before
    /// it one interval from the first of them, in force as the last (the activation later in the chain holds, as the
    /// attitude record kept it). An activation the run accepted within the slack of the end of the chain, one tick past the
    /// end of the solution, starts at that end, where the solution has a state.
    /// </summary>
    internal void Freeze(PropagationSolution solution, Spacecraft spacecraft)
    {
        _solution = solution;
        _spacecraft = spacecraft;
        var intervals = new List<Interval>(_activations.Count + 1)
        {
            new(solution.Window.StartDate, null, null, Quaternion.Identity)
        };
        var lastMember = intervals[0].Start;
        var end = solution.Window.EndDate;
        foreach (var activation in _activations)
        {
            var epoch = Earlier(activation.Epoch, end);
            var interval = new Interval(epoch, activation.Law, activation.Center, activation.Rotation);
            if ((epoch - lastMember).TotalSeconds < SpacecraftFrame.SameEpochTolerance)
            {
                intervals[^1] = interval with { Start = intervals[^1].Start };
            }
            else
            {
                intervals.Add(interval);
            }

            lastMember = epoch;
        }

        _intervals = intervals.ToArray();
    }

    /// <summary>
    /// The rotation from the spacecraft frame to ICRF at <paramref name="epoch"/>, and with <paramref name="withRate"/> the
    /// angular velocity of the spacecraft relative to ICRF, in ICRF: the interval in force there (the last at or before the
    /// epoch, the first before it), its held rotation, or its law evaluated on the state of the solution at the epoch, in
    /// ICRF and about the centre of the law, with the body axes of the spacecraft of the run; the rate of a law the central
    /// difference of its rotation over ±<see cref="RateHalfSpanSeconds"/>, one-sided within
    /// <see cref="RateHalfSpanSeconds"/> of an end of its interval, zero for a held rotation. Null outside the solution
    /// widened by <paramref name="margin"/> seconds, the light time of a corrected read (#527), the coverage of its states.
    /// </summary>
    /// <remarks>Each state is read from the solution, whose lock is released before the law is evaluated (#955, C8): a law
    /// that reads another propagated spacecraft never holds two locks of propagators.</remarks>
    internal (Quaternion Rotation, Vector3 Rate)? OrientationWithin(in Time epoch, double margin, bool withRate)
    {
        if (!_solution.Within(epoch, margin))
        {
            return null;
        }

        int index = IndexAt(epoch);
        var interval = _intervals[index];
        if (interval.Law == null)
        {
            return (interval.Rotation, Vector3.Zero);
        }

        var rotation = LawAt(interval, epoch, margin);
        if (!withRate)
        {
            return (rotation, Vector3.Zero);
        }

        // The difference inside the interval of the law: its start (the epoch, before the first) to the next start (the end
        // of the solution, or the epoch after it), so that no other attitude enters it
        var start = index == 0 && epoch < interval.Start ? epoch : interval.Start;
        var end = index + 1 < _intervals.Length ? _intervals[index + 1].Start : Later(_solution.Window.EndDate, epoch);
        var before = Later(start, epoch.AddSeconds(-RateHalfSpanSeconds));
        var after = Earlier(end, epoch.AddSeconds(RateHalfSpanSeconds));
        double span = (after - before).TotalSeconds;
        if (!(span > 0.0))
        {
            return (rotation, Vector3.Zero);
        }

        var (axis, angle) = Quaternion.RelativeAxisAngle(LawAt(interval, before, margin), LawAt(interval, after, margin));
        return (rotation, axis * (angle / span));
    }

    /// <summary>
    /// The nodes of the CK of the timeline, on the grid of the SPK (<see cref="PropagationSolution.RecordEpochs"/>, the
    /// grid of the former attitude record, until the kernels take a window and a step of their own, #955 C10): each
    /// interval at its start; a law at each epoch of the grid inside its interval, more than
    /// <see cref="SpacecraftFrame.SameEpochTolerance"/> from its ends, and <see cref="SpacecraftFrame.DiscreteChangeLead"/>
    /// before the next interval when it follows its last node by <see cref="SpacecraftFrame.SameEpochTolerance"/> plus that
    /// lead at least; the last rotation held at the end of the solution. Each node of a law carries its rotation and the
    /// rate of <see cref="OrientationWithin"/>, the exact law (#955, C9), where the record carried samples and the rate of
    /// their interpolation.
    /// </summary>
    internal IReadOnlyList<SpacecraftFrame.AttitudeNode> CkNodes()
    {
        var grid = _solution.RecordEpochs;
        var end = _solution.Window.EndDate;
        var nodes = new List<SpacecraftFrame.AttitudeNode>(grid.Count + 2 * _intervals.Length);
        int g = 0;
        for (int i = 0; i < _intervals.Length; i++)
        {
            var interval = _intervals[i];
            Time? next = i + 1 < _intervals.Length ? _intervals[i + 1].Start : null;
            nodes.Add(Node(interval.Start, false, false));
            if (interval.Law == null)
            {
                continue;
            }

            while (g < grid.Count && (grid[g] - interval.Start).TotalSeconds < SpacecraftFrame.SameEpochTolerance) g++;
            for (; g < grid.Count && (next == null || (next.Value - grid[g]).TotalSeconds >= SpacecraftFrame.SameEpochTolerance); g++)
            {
                nodes.Add(Node(grid[g], true, false));
            }

            if (next is { } change && change <= end &&
                (change - nodes[^1].Epoch).TotalSeconds >= SpacecraftFrame.SameEpochTolerance + SpacecraftFrame.DiscreteChangeLead)
            {
                nodes.Add(Node(change.AddSeconds(-SpacecraftFrame.DiscreteChangeLead), true, true));
            }
        }

        if ((end - nodes[^1].Epoch).TotalSeconds >= SpacecraftFrame.SameEpochTolerance)
        {
            // A held rotation, the last interval's: a law's last node is the end of the grid, the end of the solution
            nodes.Add(new SpacecraftFrame.AttitudeNode(end, nodes[^1].Rotation, Vector3.Zero, false, false));
        }

        return nodes;
    }

    // The node of the CK at an epoch of the solution: the rotation and the rate of the interval there
    private SpacecraftFrame.AttitudeNode Node(in Time epoch, bool continues, bool isLead)
    {
        var (rotation, rate) = OrientationWithin(epoch, 0.0, true) ?? throw Outside(epoch);
        return new SpacecraftFrame.AttitudeNode(epoch, rotation, rate, continues, isLead);
    }

    // The law of an interval on the state of the solution at an epoch within the margin: the state in ICRF, about the
    // centre of the law, with the body axes of the spacecraft of the run
    private Quaternion LawAt(in Interval interval, in Time epoch, double margin)
    {
        var (position, velocity) = _solution.IcrfStateWithin(epoch, margin) ?? throw Outside(epoch);
        var local = new StateVector(position, velocity, _solution.Observer, epoch, Frame.ICRF)
            .RelativeTo(interval.Center, Aberration.None).ToStateVector();
        using (Maneuver.Maneuver.UseBodyAxesOf(_spacecraft))
        {
            return interval.Law.ComputeOrientation(local);
        }
    }

    // An epoch outside the states of the solution, which no interval of the frozen timeline reaches
    private InvalidOperationException Outside(in Time epoch) =>
        new($"The attitude of {_spacecraft.Name} at {epoch.ToTdb()} lies outside the solution of its propagation, [{_solution.Window.StartDate.ToTdb()}, {_solution.Window.EndDate.ToTdb()}].");

    // The index of the last interval that starts at or before the epoch, the first for an epoch before it
    private int IndexAt(in Time epoch)
    {
        int lo = 1, hi = _intervals.Length - 1, found = 0;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (_intervals[mid].Start <= epoch)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return found;
    }

    private static Time Later(in Time a, in Time b) => a >= b ? a : b;

    private static Time Earlier(in Time a, in Time b) => a <= b ? a : b;
}
