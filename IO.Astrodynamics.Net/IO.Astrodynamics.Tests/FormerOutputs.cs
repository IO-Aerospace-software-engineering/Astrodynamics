// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;

namespace IO.Astrodynamics.Tests;

// TEMPORARY (#955, PR 1 migration): the states of a solution at the epochs of the former output grid, bit for bit the
// StateVectors of 11.x. Removed before the PR is ready: each use reads Sample or GetStateVector.
internal static class FormerOutputs
{
    private static readonly ConditionalWeakTable<PropagationSolution, IReadOnlyList<StateVector>> Cache = new();

    internal static IReadOnlyList<StateVector> Outputs(this PropagationSolution solution) =>
        Cache.GetValue(solution, s => s.RecordEpochs.Select(s.GetStateVector).ToArray());
}
