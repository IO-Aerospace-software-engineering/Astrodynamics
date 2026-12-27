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
using IO.Astrodynamics.SolarSystemObjects;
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
    internal static void CheckFrame(CcsdsReferenceFrame frame)
    {
        if (frame is not (CcsdsReferenceFrame.ICRF or CcsdsReferenceFrame.GCRF or CcsdsReferenceFrame.EME2000) && !CcsdsFrameNames.IsItrf(frame))
        {
            throw new ArgumentException($"An OEM is written in ICRF, GCRF, EME2000 or an ITRF, not in {frame}.", nameof(options));
        }
    }

    /// <summary>The message over a window, checked by the caller.</summary>
    internal Oem Export(in Window window, TimeSpan step)
    {
        // The grid in TAI: its points are UTC dates to the tick, and a leap second is one second of it
        var arcs = spacecraft.KernelArcs(new Window(window.StartDate.ToTai(), window.EndDate.ToTai()), step);
        var segments = new List<OemSegment>(arcs.Count);
        foreach (var arc in arcs)
        {
            // The state after a maneuver at the end of the window is alone: no block of one state is interpolated
            if (arc.Length > 1)
            {
                segments.Add(Segment(Spacecraft.SpkNodes(arc)));
            }
        }

        return new Oem(CcsdsHeader.Create(options.Originator), segments);
    }

    private OemSegment Segment(StateVector[] arc)
    {
        var center = arc[0].Observer;
        if (CcsdsFrameNames.IsItrf(options.ReferenceFrame) && center.NaifId != PlanetsAndMoons.Earth.NaifId)
        {
            throw new ArgumentException($"The trajectory of {spacecraft.Name} is about {center.Name}: the ITRF is the frame of the Earth.", nameof(options));
        }

        var name = CcsdsFrameNames.NameOf(options.ReferenceFrame);
        var frame = CcsdsFrameNames.ToFrame(options.ReferenceFrame, name);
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
