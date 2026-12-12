// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// The epochs of the output states of 11.x, which the goldens and the fingerprints of the propagations were captured at
/// (the internal <c>PropagatorBase.RecordGrid</c>, removed with <c>PropagationOptions.OutputStep</c> by PR 3 of #955):
/// every step from the start of the window in the time argument of the propagation (TT about the Earth, TDB otherwise),
/// labelled TDB, then the end of the window, in place of the last point when that lies within step/10 of the end (#741)
/// or past it (choice 6 of #668), and in TT in place of a last point that misses the end by the drift between TT and the
/// labels alone. The states there are those of <see cref="PropagationSolution.GetStateVector"/>, bit for bit the former
/// outputs: a reference grid of the tests, so that a golden keeps its epochs; a grid of the library is
/// <see cref="PropagationSolution.Sample"/>.
/// </summary>
internal static class FormerOutputGrid
{
    // Three times the largest rate of TDB − TT, the drift of the former rule (PropagationTimeArgument.DriftBound)
    private const double DriftBound = 1e-9;

    /// <summary>The former output epochs of a propagation of <paramref name="solution"/> over <paramref name="window"/>,
    /// as the caller tagged it, every <paramref name="step"/>.</summary>
    internal static TimeSystem.Time[] Epochs(PropagationSolution solution, in Window window, TimeSpan step)
    {
        var timeArgument = solution.TimeArgument;
        bool tt = timeArgument == PropagationTimeArgument.Tt;
        var tdbWindow = new Window(window.StartDate.ToTdb(), window.EndDate.ToTdb());
        double windowLength = timeArgument.Length(window, tdbWindow);
        double stepSeconds = step.TotalSeconds;
        long gridCount = (long)System.Math.Round(windowLength / stepSeconds, MidpointRounding.AwayFromZero) + 1;
        double gridDuration = (gridCount - 1) * stepSeconds;
        long count;
        bool lastAtWindowEnd;
        if (tt && System.Math.Abs(gridDuration - windowLength) <= DriftBound * windowLength || gridDuration > windowLength)
        {
            count = gridCount;
            lastAtWindowEnd = true;
        }
        else if (gridDuration == windowLength)
        {
            count = gridCount;
            lastAtWindowEnd = false;
        }
        else
        {
            bool replaceLast = gridCount > 1 && (windowLength - gridDuration) * 10.0 < stepSeconds;
            count = replaceLast ? gridCount : gridCount + 1;
            lastAtWindowEnd = true;
        }

        var epochs = new TimeSystem.Time[count];
        for (int i = 0; i < count; i++)
        {
            epochs[i] = lastAtWindowEnd && i == count - 1
                ? tdbWindow.EndDate
                : tt
                    ? timeArgument.EpochAt(tdbWindow.StartDate, (i * step).TotalSeconds)
                    : tdbWindow.StartDate + i * step;
        }

        return epochs;
    }

    /// <summary>The states of <paramref name="solution"/> at the former output epochs (<see cref="Epochs"/>).</summary>
    internal static IReadOnlyList<StateVector> States(PropagationSolution solution, in Window window, TimeSpan step) =>
        Epochs(solution, window, step).Select(solution.GetStateVector).ToArray();
}
