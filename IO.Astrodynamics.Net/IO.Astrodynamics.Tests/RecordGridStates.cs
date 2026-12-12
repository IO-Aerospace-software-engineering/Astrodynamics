// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;

namespace IO.Astrodynamics.Tests;

/// <summary>
/// The states of a numerical solution at the grid of its attitude record and SPK (internal
/// <c>PropagationSolution.RecordEpochs</c>: every <c>PropagationOptions.OutputStep</c> from the start in the time argument,
/// then the window end, #741 and choice 6 of #668), each <see cref="PropagationSolution.GetStateVector"/> at its epoch: bit
/// for bit the output states of 11.x (<c>PropagationSolution.StateVectors</c>, removed by #955), the reads of the tests
/// whose references were set at those epochs. The grid goes with <c>OutputStep</c> in PR 3 of #955.
/// </summary>
internal static class RecordGrid
{
    // One array per solution, so that a loop over the states reads each once
    private static readonly ConditionalWeakTable<PropagationSolution, IReadOnlyList<StateVector>> Cache = new();

    internal static IReadOnlyList<StateVector> RecordGridStates(this PropagationSolution solution) =>
        Cache.GetValue(solution, s => s.RecordEpochs.Select(s.GetStateVector).ToArray());
}
