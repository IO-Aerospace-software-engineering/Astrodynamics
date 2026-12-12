// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Body.Spacecraft;

/// <summary>
/// The trajectory of a spacecraft that holds the solution of its last numerical propagation (#955, C2, decided by S.
/// Guillet, 2026-12-11): every read is the solution at the epoch asked (<see cref="PropagationSolution.StateWithin"/>),
/// exact to the integrator, the state after an impulse at its epoch (C6), the dynamics stepped beyond the ends within the
/// light time of a corrected read (C7), rotated to ICRF by the constant rotation the run read at the start of its window,
/// without a covariance. Before 12.0.0 the spacecraft interpolated the output states of the run, one every
/// <c>PropagationOptions.OutputStep</c>, which set the accuracy of every read (#954).
/// </summary>
internal sealed class SolutionTrajectory : IPropagatedTrajectory
{
    internal SolutionTrajectory(PropagationSolution solution)
    {
        Solution = solution;
        CentralBody = (CelestialItem)solution.Observer;
    }

    /// <summary>The solution read.</summary>
    internal PropagationSolution Solution { get; }

    /// <inheritdoc />
    public CelestialItem CentralBody { get; }

    /// <inheritdoc />
    public Window Coverage => Solution.Window;

    /// <inheritdoc />
    public bool Covers(in Window window)
    {
        // Compared as instants, as a read without a margin compares them (StateWithin): a window one tick past the solution
        // is refused here rather than at the read of its end (review of #955)
        var coverage = Solution.Window;
        return window.StartDate >= coverage.StartDate && window.EndDate <= coverage.EndDate;
    }

    /// <inheritdoc />
    public StateVector StateWithin(in Time epoch, double margin)
    {
        var state = Solution.StateWithin(epoch, margin);
        if (state is not { } read)
        {
            return null;
        }

        var (position, velocity) = ToIcrf(read.Position, read.Velocity);
        return new StateVector(position, velocity, CentralBody, epoch, Frame.ICRF);
    }

    /// <inheritdoc />
    public IEnumerable<Time> Discontinuities => Solution.Impulses.Select(impulse => impulse.Epoch);

    /// <summary>
    /// The arcs of the SPK (#540), from the solution at the epochs of the grid of the run
    /// (<see cref="PropagationSolution.RecordEpochs"/>, the former output states, bit for bit), split at each impulse
    /// with the states on either side, the short arcs filled from the solution (<see cref="SpkArcs.Build"/>): the
    /// SPK of 11.x, byte for byte, until the kernels take a window and a step of their own.
    /// </summary>
    public IReadOnlyList<StateVector[]> KernelArcs()
    {
        var grid = Solution.RecordEpochs;
        var outputs = new StateVector[grid.Count];
        for (int i = 0; i < outputs.Length; i++)
        {
            outputs[i] = Read(grid[i]);
        }

        // An impulse at the end of the propagation is carried by a last segment of zero length (#575), which opens a last
        // arc of one state, the state after it; an impulse that no segment carries opens no arc
        var impulses = Solution.Impulses.Select(impulse => new ImpulseBoundary(impulse.Epoch, Icrf(impulse.Before),
                Solution.Segments.Any(segment => segment.BaseEpoch == impulse.Epoch) ? Icrf(impulse.After) : null))
            .ToArray();
        return SpkArcs.Build(outputs, impulses, impulses.Length == 0 ? null : Read);
    }

    /// <inheritdoc />
    public string DescribeCoverage()
    {
        var window = Coverage;
        return $"[{window.StartDate.ToTdb()}, {window.EndDate.ToTdb()}]";
    }

    // The state of the solution at an epoch inside it, in ICRF
    private StateVector Read(Time epoch)
    {
        var (position, velocity) = Solution.InterpolateAt(epoch);
        (position, velocity) = ToIcrf(position, velocity);
        return new StateVector(position, velocity, CentralBody, epoch, Frame.ICRF);
    }

    // A state of the propagation, in ICRF
    private StateVector Icrf(StateVector state)
    {
        var (position, velocity) = ToIcrf(state.Position, state.Velocity);
        return new StateVector(position, velocity, state.Observer, state.Epoch, Frame.ICRF);
    }

    private (Vector3 Position, Vector3 Velocity) ToIcrf(in Vector3 position, in Vector3 velocity) =>
        Solution.ToIcrfRotation is { } q ? (position.Rotate(q), velocity.Rotate(q)) : (position, velocity);
}
