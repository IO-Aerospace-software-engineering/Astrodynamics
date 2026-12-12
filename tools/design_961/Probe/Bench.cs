// Design probe of #961, removed before the merge.

using System;
using System.Diagnostics;
using System.Linq;
using IO.Astrodynamics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Performance;
using IO.Astrodynamics.TimeSystem;

namespace Design961;

/// <summary>The benchmarks of the issue, timed in this process: median of 5 runs after 2 warm-ups.</summary>
internal static class Bench
{
    internal static void Run(string only)
    {
        if (only is null or "conjunction") Conjunction();
        if (only is null or "rk78") Rk78();
        if (only is null or "search") Search();
        if (only is null or "covariance") Covariance();
    }

    private static void Time(string label, Action setup, Action run, int warmups = 2, int runs = 5)
    {
        var times = new double[runs];
        for (int i = 0; i < warmups + runs; i++)
        {
            setup?.Invoke();
            var sw = Stopwatch.StartNew();
            run();
            if (i >= warmups) times[i - warmups] = sw.Elapsed.TotalMilliseconds;
        }

        Console.WriteLine($"{label,-72} {Cost.Median(times),10:F2} ms");
    }

    private static void Conjunction()
    {
        var b = new ConjunctionCovarianceBenchmarks();
        b.GlobalSetup();
        Time("Conjunction: Analyze, covariance held in RTN", null, () => b.HeldInRtn());
        Time("Conjunction: Analyze, covariance propagated to TCA", null, () => b.Propagated());
        Time("Conjunction: AnalyzeAll, covariance propagated to TCA", null, () => b.AnalyzeAll());
        Time("Conjunction: Analyze on the two propagations", null, () => b.PropagatedOnTrajectories());
        Time("Conjunction: AnalyzeAll on the two propagations", null, () => b.AnalyzeAllOnTrajectories());
        Time("Conjunction: Analyze, non-linearity index", null, () => b.WithNonlinearityIndex(), 1, 3);
        Time("Conjunction: EvaluateAvoidance, options propagated with the covariance", null, () => b.Avoidance(), 1, 3);
    }

    private static void Rk78()
    {
        foreach (var reads in Enum.GetValues<RK78Benchmarks.ReadLoad>())
        {
            var b = new RK78Benchmarks { Reads = reads };
            b.GlobalSetup();
            Time($"RK78 LEO 1 orbit EGM10 Moon+Sun, {reads}", b.IterationSetup, () => b.LeoOneOrbit_EGM10_SunMoon());
            Time($"RK78 LEO 1 orbit drag+SRP, {reads}", b.IterationSetup, () => b.LeoOneOrbit_EGM10_SunMoon_DragSrp());
            Time($"RK78 LEO 1 orbit NRLMSISE-00 drag, {reads}", b.IterationSetup,
                () => b.LeoOneOrbit_EGM10_SunMoon_NrlmsiseDrag());
            Time($"RK78 GEO 1 orbit all planets, {reads}", b.IterationSetup, () => b.GeoOneOrbit_EGM10_AllPlanets());
        }
    }

    // M4 of #957: a distance search over the day at a 60 s step on a propagated spacecraft
    private static void Search()
    {
        foreach (var (name, threshold) in new[] { ("LEO", 7078.0e3), ("LEO drag+SRP", 6778.0e3) })
        {
            var (sc, solution, window) = Cases.Propagate(name, 1e-9);
            var earth = (CelestialItem)sc.InitialOrbitalParameters.Observer;
            int count = 0;
            Time($"M4 distance search {name}, 24 h, 60 s step (propagated once)", null, () =>
            {
                // Lazy: the extensions cleared before each run, so the first read of each step counts; eager: those
                // the propagation computed
                if (IO.Astrodynamics.Propagator.Integrators.RK78ContinuousExtension.Mode !=
                    IO.Astrodynamics.Propagator.Integrators.DenseOutputMode.Eager)
                    foreach (var s in solution.Segments) s.Dense = null;
                count = earth.FindDistanceWindows(window, sc, RelationalOperator.GreaterThan, threshold,
                    new WindowSearchOptions { Step = TimeSpan.FromSeconds(60.0) }).Count;
            });
            Console.WriteLine($"    windows found: {count}");
        }
    }

    private static void Covariance()
    {
        foreach (var caseName in new[] { "R2", "R4" })
        foreach (var mode in Enum.GetValues<VariationalMode>())
        foreach (var sample in new[] { 3600, 60 })
        {
            var b = new CovariancePropagationBenchmarks { Case = caseName, Mode = mode, SampleStepSeconds = sample };
            b.GlobalSetup();
            Time($"Covariance {caseName} {mode} sample {sample} s", b.IterationSetup, () => b.Propagate(), 1, 3);
        }
    }
}
