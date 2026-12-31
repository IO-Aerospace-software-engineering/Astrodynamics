// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// Writes the trajectory of a spacecraft in the blocks of an OEM: the arcs of its SPK, in the frame asked, each state at the UTC
/// date written, with its covariance in RTN.
/// </summary>
/// <param name="spacecraft">The spacecraft.</param>
/// <param name="solution">Its solution, null for a spacecraft of tables, which holds no covariance.</param>
/// <param name="options">The options of the message.</param>
internal sealed class OemExporter(Spacecraft spacecraft, PropagationSolution? solution, OemExportOptions options)
{
    private const string TimeSystem = "UTC";
    private const string CovarianceFrame = "RTN";

    // HERMITE of degree 7 takes 4 states, 2n - 1 for a block of n states below
    private const int Degree = 7;

    /// <summary>Refuses a frame in which no OEM is written.</summary>
    /// <exception cref="ArgumentException">The frame is none of ICRF, GCRF, EME2000 and the names of the ITRF.</exception>
    internal static void CheckFrame(CcsdsReferenceFrame? frame)
    {
        if (frame is { } asked and not (CcsdsReferenceFrame.ICRF or CcsdsReferenceFrame.GCRF or CcsdsReferenceFrame.EME2000) && !CcsdsFrameNames.IsItrf(asked))
        {
            throw new ArgumentException($"An OEM is written in ICRF, GCRF, EME2000 or an ITRF, not in {frame}.", nameof(options));
        }
    }

    /// <summary>The message over a window, checked by the caller.</summary>
    internal Oem Export(in Window window, TimeSpan step)
    {
        // The grid in TAI: its points are UTC dates to the tick, and a leap second is one second of it
        var span = new Window(window.StartDate.ToTai(), window.EndDate.ToTai());
        if (options.MillisecondDates)
        {
            span = InMilliseconds(span);
        }

        var arcs = spacecraft.KernelArcs(span, step);
        var segments = new List<OemSegment>(arcs.Count);
        foreach (var arc in arcs)
        {
            // The state after a maneuver at the end of the window is alone: no block of one state is interpolated
            if (arc.Length > 1)
            {
                var nodes = Spacecraft.SpkNodes(arc);
                if (options.MillisecondDates)
                {
                    nodes = AtMilliseconds(nodes);
                }

                if (nodes.Length > 1)
                {
                    segments.Add(Segment(nodes));
                }
            }
        }

        return new Oem(CcsdsHeader.Create(options.Originator), segments);
    }

    // The whole milliseconds inside a window in TAI, whose dates are those of UTC: the two differ by whole seconds
    private static Window InMilliseconds(in Window span)
    {
        var start = Millisecond(span.StartDate, up: true);
        var end = Millisecond(span.EndDate, up: false);
        return end > start
            ? new Window(start, end)
            : throw new ArgumentException($"The window {span} holds fewer than two whole milliseconds, the dates asked.", "window");
    }

    private static Time Millisecond(in Time tai, bool up)
    {
        long below = tai.DateTime.Ticks % TimeSpan.TicksPerMillisecond;
        return below == 0 ? tai : new Time(tai.DateTime.AddTicks(up ? TimeSpan.TicksPerMillisecond - below : -below), TimeScale.TAI);
    }

    // The states of a block at whole milliseconds: one already there is kept, the state on its side of a maneuver included; another
    // is read again at the millisecond after it for the first of the block, before it for the last one and nearest for the others
    private StateVector[] AtMilliseconds(StateVector[] arc)
    {
        var nodes = new List<StateVector>(arc.Length);
        var last = Millisecond(arc[^1].Epoch.ToTai(), up: false);
        for (int i = 0; i < arc.Length; i++)
        {
            // The maneuvers that are one date for the blocks are all before the first state of the block
            var from = i == 0 && solution != null ? LastImpulseAt(arc[i].Epoch) : arc[i].Epoch;
            var date = arc[i].Epoch.ToTai();
            long below = date.DateTime.Ticks % TimeSpan.TicksPerMillisecond;
            if (below != 0 || !from.EqualsExact(arc[i].Epoch))
            {
                date = Millisecond(from.ToTai(), i == 0 || (i < arc.Length - 1 && below >= TimeSpan.TicksPerMillisecond / 2));
            }

            if ((nodes.Count > 0 && date <= nodes[^1].Epoch.ToTai()) || (i < arc.Length - 1 && date >= last))
            {
                continue;
            }

            nodes.Add(below == 0 && from.EqualsExact(arc[i].Epoch)
                ? arc[i]
                : spacecraft.GetGeometricStateRelativeTo(date, (CelestialItem)arc[i].Observer).ToStateVector());
        }

        return nodes.ToArray();
    }

    private OemSegment Segment(StateVector[] arc)
    {
        var center = arc[0].Observer;
        var referenceFrame = options.ReferenceFrame ?? CcsdsFrameNames.IcrfAxes(center);
        CcsdsFrameNames.CheckCenter(referenceFrame, center, spacecraft.Name);

        var name = CcsdsFrameNames.NameOf(referenceFrame);
        var frame = CcsdsFrameNames.ToFrame(referenceFrame, name);
        var states = new OemStateVector[arc.Length];
        for (int i = 0; i < arc.Length; i++)
        {
            states[i] = State(arc[i], frame);
        }

        var metadata = new OemMetadata(spacecraft.Name, string.IsNullOrWhiteSpace(spacecraft.CosparId) ? OmmMetadata.UnknownObjectId : spacecraft.CosparId,
            center.Name, name, TimeSystem, states[0].EpochDate, states[^1].EpochDate, null, null,
            nameof(OemInterpolation.Hermite).ToUpperInvariant(), System.Math.Min(Degree, 2 * arc.Length - 1), null, null);
        return new OemSegment(metadata, states, Covariances(arc, states));
    }

    // A state in the frame of the message at the UTC date written. A maneuver, and the states that fill a short block, are at a date
    // in TDB, up to half a tick from it, over which the state moves by its velocity (0.4 mm in low orbit); the change of the
    // velocity itself, 0.4 µm/s, is left out
    private OemStateVector State(StateVector state, Frame frame)
    {
        var date = state.Epoch.ToTai();
        if (state.Epoch.Scale != TimeScale.TAI)
        {
            double seconds = PropagationTimeArgument.For(state.Observer).SecondsBetween(state.Epoch, date);
            state = new StateVector(state.Position + state.Velocity * seconds, state.Velocity, state.Observer, date, state.Frame);
        }

        var written = state.ToFrame(frame).ToStateVector();
        const double km = OemStateVector.KilometersToMeters;
        return new OemStateVector(CcsdsDate.FromInstant(date), written.Position.X / km, written.Position.Y / km, written.Position.Z / km,
            written.Velocity.X / km, written.Velocity.Y / km, written.Velocity.Z / km, null);
    }

    // The covariance of each state, in RTN, read from the solution: the last one before the maneuver that ends the block
    private OemCovariance[]? Covariances(StateVector[] arc, OemStateVector[] states)
    {
        if (!options.IncludeCovariance || solution?.Dynamics?.Covariance == null)
        {
            return null;
        }

        var reader = solution.ReadInOrder();
        var covariances = new OemCovariance[arc.Length];
        for (int i = 0; i < arc.Length; i++)
        {
            var epoch = arc[i].Epoch;
            var state = i == arc.Length - 1 && solution.Impulses.Any(impulse => impulse.Epoch.EqualsExact(epoch))
                ? solution.StateBeforeImpulse(epoch)
                : reader.StateVectorAt(i == 0 ? LastImpulseAt(epoch) : epoch);
            covariances[i] = new OemCovariance(states[i].EpochDate,
                CovarianceMatrix.FromMatrixWithUnitConversion(state.RotateCovarianceToRtn(state.Covariance!.Value), CovarianceFrame));
        }

        return covariances;
    }

    // The last maneuver of those that are one date for the blocks, each within 2 µs of the one before (SpkArcs), or the epoch
    // itself without a maneuver there
    private Time LastImpulseAt(Time epoch)
    {
        if (!solution!.Impulses.Any(impulse => impulse.Epoch.EqualsExact(epoch)))
        {
            return epoch;
        }

        foreach (var impulse in solution.Impulses)
        {
            if (impulse.Epoch > epoch && (impulse.Epoch - epoch).TotalSeconds <= SpkArcs.SameEpochTolerance)
            {
                epoch = impulse.Epoch;
            }
        }

        return epoch;
    }
}
