// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Body.Spacecraft;

/// <summary>
/// The trajectory a managed spacecraft reads (#955, C2, decided by S. Guillet, 2026-12-11), of two kinds: the solution of
/// its last numerical propagation (<see cref="SolutionTrajectory"/>), exact to the integrator at every epoch, or the
/// tables of states the caller gave (<see cref="PropagatedEphemeris"/>, <see cref="Spacecraft.AddPropagatedStates"/>),
/// interpolated; never both. Its users are the reads of the spacecraft (<c>GetGeometricStateRelativeTo</c>,
/// <c>GetEphemeris</c>), the coverage checks of the window searches and of the conjunction analysis, the step of the
/// occultation search, the OPM and the SPK.
/// </summary>
/// <remarks>
/// The states are relative to <see cref="CentralBody"/>, in ICRF (#535), without a covariance: the covariance of a
/// propagation is read from its solution (<c>PropagationSolution.GetCovariance</c>).
/// </remarks>
internal interface IPropagatedTrajectory
{
    /// <summary>The central body the states are relative to.</summary>
    CelestialItem CentralBody { get; }

    /// <summary>From the first epoch of the trajectory to the last, TDB labels, the gaps between tables included.</summary>
    Window Coverage { get; }

    /// <summary>
    /// Whether the trajectory holds <paramref name="window"/> without a gap: within the solution, or within one window of
    /// the tables (decision 86 of #668).
    /// </summary>
    bool Covers(in Window window);

    /// <summary>
    /// The state at <paramref name="epoch"/>, in ICRF relative to <see cref="CentralBody"/>, labelled with the epoch asked;
    /// up to <paramref name="margin"/> seconds outside the trajectory, the light time of a corrected read (#527); null
    /// further out, or in a gap between tables.
    /// </summary>
    StateVector StateWithin(in Time epoch, double margin);

    /// <summary>
    /// The epochs inside the trajectory where its motion may jump, in epoch order: the impulses of a propagation, the
    /// starts of the windows of the tables after the first. The occultation search infers its step from the period of the
    /// orbit at each (decision 106 of #668).
    /// </summary>
    IEnumerable<Time> Discontinuities { get; }

    /// <summary>
    /// Whether the kernels of the spacecraft can be written over <paramref name="window"/>
    /// (<see cref="KernelArcs(in Window, TimeSpan)"/>): within the solution as <c>PropagationSolution.Sample</c> reads it,
    /// one tick allowed at each end, or within one window of the tables.
    /// </summary>
    bool CoversKernelWindow(in Window window);

    /// <summary>
    /// The arcs the SPK of the spacecraft writes over <paramref name="window"/>, which the trajectory covers
    /// (<see cref="CoversKernelWindow"/>), in time order, each in epoch order, in ICRF: the trajectory at the epochs of
    /// <c>window.Sample(step, includeEnd: true)</c>, split at each impulse of the window with the states before and after
    /// it (#540, #955 C10).
    /// </summary>
    IReadOnlyList<StateVector[]> KernelArcs(in Window window, TimeSpan step);

    /// <summary>The windows of the trajectory, as [start, end] in TDB separated by commas, for the messages.</summary>
    string DescribeCoverage();
}
