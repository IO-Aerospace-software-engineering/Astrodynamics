// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Propagator;
using Xunit;
using Xunit.Abstractions;
using static IO.Astrodynamics.Tests.Propagators.RunIntegrityFixtures;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// The cost of the run guard of a spacecraft (#793, step 3 of #850), published with no threshold, in a collection that
/// runs alone so that the timing is not shared with other classes.
/// </summary>
[Collection(nameof(RunGuardCostCollection))]
public class RunGuardCostTests
{
    private readonly ITestOutputHelper _output;

    public RunGuardCostTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    /// <summary>
    /// The cost of the guard, published with no threshold: a take and a return of the guard (<c>EnterRun</c>,
    /// <c>ExitRun</c>), 250 000 pairs on one spacecraft alone and on four threads at once, each on its own spacecraft, so
    /// the four contend for the static plan lock of <see cref="Spacecraft"/>; and, as the scale of a run, the time of a
    /// parallel batch of 16 point-mass LEO hours, which takes the guards of its spacecraft once at its start, its runs
    /// taking none of their own, so its time does not measure the guard per run.
    /// </summary>
    [Fact]
    public void TheCostOfTheGuard_IsMeasured()
    {
        var earth = NewEarth();
        var spacecraft = Enumerable.Range(0, 4).Select(_ => NewSpacecraft(earth).Spacecraft).ToArray();
        const int pairs = 250_000;
        var holder = new object();

        double alone = BestOf(3, () =>
        {
            for (int i = 0; i < pairs; i++)
            {
                spacecraft[0].EnterRun(holder);
                spacecraft[0].ExitRun(holder);
            }
        }) / pairs;
        double contended = BestOf(3, () => Parallel.For(0, 4, k =>
        {
            for (int i = 0; i < pairs; i++)
            {
                spacecraft[k].EnterRun(holder);
                spacecraft[k].ExitRun(holder);
            }
        })) / (4.0 * pairs);

        var options = RunOptions("RK") with { AtmosphericDrag = false, Atmosphere = null };
        double batch = BestOf(3, () =>
        {
            var tasks = Enumerable.Range(0, 16).Select(_ => new PropagationTask(NewSpacecraft(earth).Spacecraft, Hours(1.0), options)).ToArray();
            Assert.All(BatchPropagator.Propagate(tasks).Results, task => Assert.Null(task.Error));
        });

        _output.WriteLine($"MEASURE guard: {alone * 1e9:F1} ns per enter and exit alone, {contended * 1e9:F1} ns on 4 threads; " +
                          $"a parallel batch of 16 point-mass LEO hours in RK7(8): {batch * 1e3:F1} ms (best of 3)");
    }

    private static double BestOf(int count, Action action)
    {
        double best = double.MaxValue;
        for (int i = 0; i < count; i++)
        {
            var watch = Stopwatch.StartNew();
            action();
            best = System.Math.Min(best, watch.Elapsed.TotalSeconds);
        }

        return best;
    }

}

[CollectionDefinition(nameof(RunGuardCostCollection), DisableParallelization = true)]
public class RunGuardCostCollection;
