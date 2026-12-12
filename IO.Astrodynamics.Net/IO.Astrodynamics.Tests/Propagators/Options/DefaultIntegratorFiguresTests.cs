// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators.Options;

/// <summary>
/// The figures of R07 of #668 (structuring choice 5, D4.1) measured again in lot L4 and printed as MEASURE lines, so that
/// Linux, Windows and macOS arm64 are read from the CI logs (decision 12 of lot L4, decided by S. Guillet, 2026-11-22):
/// the distance to the Keplerian closed form after a point-mass LEO day (Velocity-Verlet at 60 s, 10 s and 1 s, RK7(8) at
/// 1e-9 and 1e-12), the Hohmann transfer to GEO against its closed form, the cost of the SSB mode at 1e-9 and 1e-12, the
/// cost of the covariance under Auto, and the memory a spacecraft keeps with its last propagation. The docs publish them;
/// each test asserts only what the mathematics fixes (the order of the errors, the closed-form Δv to the accuracy of the
/// integrator, an unchanged trajectory), no threshold on any figure. The class runs alone, after the test classes that
/// run in parallel (<see cref="DefaultIntegratorFiguresCollection"/>, decision 30 of lot L4, decided by S. Guillet,
/// 2026-11-23): beside them its timings and its GC.GetTotalMemory readings counted their work too (CI of #789 at
/// 84c38667: covariance Auto 0.96 to 6.7 times, memory 0.87 to 5.0 MB). Measured alone in the CI of #789 at aefd6c2b on
/// Linux x64, Windows x64 and macOS arm64: covariance Auto 1.4 to 1.5 times about the point-mass Earth, 7.4 to 8.7 times
/// with EGM2008 10×10 and drag, 1.4 to 1.5 times in SSB mode; the published ranges since #956 and #955, measured alone in
/// CI run 48975625243: 1.5 to 1.8 times, 5.2 times and 1.2 times; the memory kept per LEO day is
/// measured by the protocol of #790 (<see cref="LastPropagation_Memory"/>); the SSB mode about 1 ms per propagated hour at 1e-9,
/// 64 to 76 ms at 1e-12, 0.6 to 0.9 ms for Velocity-Verlet.
/// </summary>
[Collection(nameof(DefaultIntegratorFiguresCollection))]
public class DefaultIntegratorFiguresTests
{
    private static readonly TimeSystem.Time Start = new(2024, 6, 21, 12, 0, 0, TimeScale.TDB);
    private readonly ITestOutputHelper _output;

    public DefaultIntegratorFiguresTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    private static int _nextId = -1794000;

    private static Spacecraft NewSpacecraft(IO.Astrodynamics.OrbitalParameters.OrbitalParameters orbit, double dryMass = 500.0,
        double maximumMass = 3000.0)
    {
        int id = System.Threading.Interlocked.Decrement(ref _nextId);
        return new Spacecraft(id, $"FIG{-id}", dryMass, orbit, maximumMass, new Clock($"fig{-id}", 65536));
    }

    // The state of the tutorial (docs/tutorials/numerical-propagation.md): 6 800 km, 7 700 m/s
    private static StateVector TutorialLeo(CelestialBody earth, Matrix? covariance = null) =>
        new(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7700.0, 0.0), earth, Start, Frames.Frame.ICRF, covariance);

    private static PropagationOptions Options(IntegratorOptions integrator) => new()
    {
        Integrator = integrator
    };

    /// <summary>
    /// A point-mass LEO day: the distance of the last state to the Keplerian closed form (<see cref="StateVector.AtEpoch"/>,
    /// TT seconds about the Earth, #508) for Velocity-Verlet at 60 s (the step of the members removed in 11.0.0), 10 s and
    /// 1 s (<see cref="VVIntegratorOptions.Default"/>), RK7(8) at <see cref="RK78IntegratorOptions.Default"/> (1e-9) and at
    /// 1e-12. Velocity-Verlet is second order: its error grows as h², 3 600 times from 1 s to 60 s.
    /// </summary>
    [Fact]
    public void PointMassLeoDay_AgainstKepler()
    {
        // Arrange
        var earth = PlanetsAndMoons.EarthBody;
        var window = new Window(Start, Start.AddDays(1.0));
        var kepler = TutorialLeo(earth).AtEpoch(window.EndDate).ToStateVector();
        var cases = new (string Name, IntegratorOptions Integrator)[]
        {
            ("VV 60 s", new VVIntegratorOptions { Step = TimeSpan.FromSeconds(60.0) }),
            ("VV 10 s", new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10.0) }),
            ("VV 1 s (VVIntegratorOptions.Default)", VVIntegratorOptions.Default),
            ("RK7(8) 1e-9 (RK78IntegratorOptions.Default)", RK78IntegratorOptions.Default),
            ("RK7(8) 1e-12", new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 })
        };

        // Act
        var errors = new double[cases.Length];
        for (int i = 0; i < cases.Length; i++)
        {
            var stopwatch = Stopwatch.StartNew();
            var solution = NewSpacecraft(TutorialLeo(earth)).Propagate(window, Options(cases[i].Integrator));
            stopwatch.Stop();
            errors[i] = (solution.GetStateVector(solution.Window.EndDate).Position - kepler.Position).Magnitude();
            _output.WriteLine($"MEASURE #668 L4 point-mass LEO day, {cases[i].Name}: {errors[i]:E6} m from Kepler, " +
                              $"{stopwatch.Elapsed.TotalMilliseconds:F1} ms");
        }

        // Assert: Velocity-Verlet's error decreases with its step, RK7(8) at its defaults is below Velocity-Verlet at 1 s,
        // and tighter tolerances are closer
        Assert.True(errors[0] > errors[1] && errors[1] > errors[2], string.Join(", ", errors));
        Assert.True(errors[3] < errors[2] && errors[4] < errors[3], string.Join(", ", errors));
    }

    /// <summary>
    /// A Hohmann transfer from a 6 678.137 km circular orbit to 42 164 km (Isp 450 s, 50 kg/s, 1 000 kg dry, 5 000 kg of
    /// fuel): the Δv of each burn, its thrust start and the final eccentricity and semi-major axis, for Velocity-Verlet at
    /// 60 s and RK7(8) at its defaults, against the closed form √(μ/r) of the circular and transfer orbits (vis-viva, the
    /// kernel GM).
    /// </summary>
    [Fact]
    public void HohmannToGeo_AgainstTheClosedForm()
    {
        // Arrange
        var earth = PlanetsAndMoons.EarthBody;
        double r1 = 6678137.0, r2 = 42164000.0, mu = earth.GM;
        double transfer = r1 + r2;
        double dv1 = System.Math.Sqrt(mu * (2.0 / r1 - 2.0 / transfer)) - System.Math.Sqrt(mu / r1);
        double dv2 = System.Math.Sqrt(mu / r2) - System.Math.Sqrt(mu * (2.0 / r2 - 2.0 / transfer));
        _output.WriteLine($"MEASURE #668 L4 Hohmann closed form: dv1 {dv1:F6} m/s, dv2 {dv2:F6} m/s");
        var window = new Window(Start, Start.AddDays(1.0));

        foreach (var (name, integrator) in new (string, IntegratorOptions)[]
                 {
                     ("VV 60 s", new VVIntegratorOptions { Step = TimeSpan.FromSeconds(60.0) }),
                     ("RK7(8) 1e-9", RK78IntegratorOptions.Default)
                 })
        {
            var orbit = new StateVector(new Vector3(r1, 0.0, 0.0), new Vector3(0.0, System.Math.Sqrt(mu / r1), 0.0), earth,
                Start, Frames.Frame.ICRF);
            var spacecraft = NewSpacecraft(orbit, 1000.0, 10000.0);
            var tank = new FuelTank("hohmann", 9000.0, 5000.0, "model", "sn");
            spacecraft.AddFuelTank(tank);
            var engine = new Engine("hohmann", 450.0, 50.0, tank, "model", "sn");
            spacecraft.AddEngine(engine);
            var raise = new ApogeeHeightManeuver(r2, engine, Start, TimeSpan.Zero, earth);
            spacecraft.SetManeuvers(raise, new PerigeeHeightManeuver(r2, engine, Start, TimeSpan.Zero, earth));

            // Act
            var solution = spacecraft.Propagate(window, Options(integrator));

            // Assert
            var burns = spacecraft.ExecutedManeuvers.OfType<ImpulseManeuver>().ToArray();
            Assert.Equal(2, burns.Length);
            var final = solution.GetStateVector(solution.Window.EndDate).ToKeplerianElements();
            _output.WriteLine($"MEASURE #668 L4 Hohmann {name}: burn 1 thrust start {burns[0].ThrustWindow!.Value.StartDate}, " +
                              $"dv {burns[0].DeltaV.Magnitude():F6} m/s; burn 2 thrust start " +
                              $"{burns[1].ThrustWindow!.Value.StartDate}, dv {burns[1].DeltaV.Magnitude():F6} m/s; final e " +
                              $"{final.Eccentricity():E3}, a {final.SemiMajorAxis():F3} m");
            if (integrator is RK78IntegratorOptions)
            {
                // RK7(8) at its defaults gives the closed form to the millimetre per second
                Assert.Equal(dv1, burns[0].DeltaV.Magnitude(), 3);
                Assert.Equal(dv2, burns[1].DeltaV.Magnitude(), 3);
            }
        }
    }

    /// <summary>
    /// The SSB mode about the Earth: a geocentric LEO propagated about the Solar System barycentre with the Earth, the Moon
    /// and the Sun over 6 hours, RK7(8) at 1e-9 and 1e-12 (which completes since #576) and Velocity-Verlet at 10 s and 60 s:
    /// the cost per propagated hour and the accepted steps.
    /// </summary>
    [Fact]
    public void SsbMode_CostPerPropagatedHour()
    {
        // Arrange
        var earth = PlanetsAndMoons.EarthBody;
        var geocentric = TutorialLeo(earth);
        var ssb = geocentric.RelativeTo(Barycenters.SolarSystemBarycenter, Aberration.None).ToStateVector();
        var window = new Window(Start, Start.AddHours(6.0));
        var bodies = new CelestialItem[] { earth, PlanetsAndMoons.MoonBody, Stars.SunBody };

        foreach (var (name, integrator) in new (string, IntegratorOptions)[]
                 {
                     ("RK7(8) 1e-9", RK78IntegratorOptions.Default),
                     ("RK7(8) 1e-12", new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }),
                     ("VV 10 s", new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10.0) }),
                     ("VV 60 s", new VVIntegratorOptions { Step = TimeSpan.FromSeconds(60.0) })
                 })
        {
            // Act: the best of two runs
            double best = double.MaxValue;
            int steps = 0;
            for (int run = 0; run < 2; run++)
            {
                var stopwatch = Stopwatch.StartNew();
                var solution = NewSpacecraft(ssb).Propagate(window, Options(integrator) with { ThirdBodies = bodies });
                stopwatch.Stop();
                best = System.Math.Min(best, stopwatch.Elapsed.TotalMilliseconds);
                steps = solution.Segments.Sum(segment => segment.Steps.Count);
            }

            // Assert
            Assert.True(steps > 0);
            _output.WriteLine($"MEASURE #668 L4 SSB mode {name}: {best / 6.0:F2} ms per propagated hour, {steps} steps");
        }
    }

    /// <summary>
    /// The cost of the covariance under Auto (<see cref="PropagationOptions.CovariancePropagation"/> null, a covariance at
    /// the window start) against <see cref="CovariancePropagationOptions.None"/>, over a LEO day at the RK7(8) defaults:
    /// about the point-mass Earth, with EGM2008 10×10 and drag, and in SSB mode (section F of the design of #668). The
    /// trajectory is the same, bit for bit: the variational equations are not in the step control.
    /// </summary>
    [Fact]
    public void CovarianceAuto_Cost()
    {
        var covariance = Matrix.Diagonal(100.0, 100.0, 100.0, 1e-4, 1e-4, 1e-4);
        var window = new Window(Start, Start.AddDays(1.0));
        var earth = PlanetsAndMoons.EarthBody;
        var geopotentialEarth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start,
            GeopotentialModelParameters.Egm2008(10));
        var barycentric = TutorialLeo(earth).RelativeTo(Barycenters.SolarSystemBarycenter, Aberration.None)
            .ToStateVector();
        var ssb = new StateVector(barycentric.Position, barycentric.Velocity, barycentric.Observer, barycentric.Epoch,
            barycentric.Frame, covariance);
        foreach (var (name, orbit, options) in new (string, StateVector, PropagationOptions)[]
                 {
                     ("point mass", TutorialLeo(earth, covariance), Options(RK78IntegratorOptions.Default)),
                     ("EGM2008 10x10 and drag", TutorialLeo(geopotentialEarth, covariance),
                         Options(RK78IntegratorOptions.Default) with { AtmosphericDrag = true }),
                     ("SSB mode, Earth, Moon and Sun", ssb, Options(RK78IntegratorOptions.Default) with
                     {
                         ThirdBodies = new CelestialItem[] { earth, PlanetsAndMoons.MoonBody, Stars.SunBody }
                     })
                 })
        {
            // Act: the best of five runs of each (two, beside the other test classes, left the point-mass ratio between 1.6
            // and 4.4 over Linux runs of 15 to 70 ms; five, alone, 1.37 to 1.49 in the CI of #789 at aefd6c2b on Linux x64,
            // Windows x64 and macOS arm64)
            double auto = double.MaxValue, none = double.MaxValue;
            PropagationSolution withCovariance = null, without = null;
            for (int run = 0; run < 5; run++)
            {
                var stopwatch = Stopwatch.StartNew();
                withCovariance = NewSpacecraft(orbit).Propagate(window, options);
                auto = System.Math.Min(auto, stopwatch.Elapsed.TotalMilliseconds);
                stopwatch.Restart();
                without = NewSpacecraft(orbit).Propagate(window,
                    options with { CovariancePropagation = CovariancePropagationOptions.None });
                none = System.Math.Min(none, stopwatch.Elapsed.TotalMilliseconds);
            }

            // Assert
            Assert.NotNull(withCovariance.GetStateVector(withCovariance.Window.EndDate).Covariance);
            Assert.Null(without.GetStateVector(without.Window.EndDate).Covariance);
            Assert.True(withCovariance.Sample(window, TimeSpan.FromSeconds(60.0)).Select(s => s.Position)
                .SequenceEqual(without.Sample(window, TimeSpan.FromSeconds(60.0)).Select(s => s.Position)));
            _output.WriteLine($"MEASURE #668 L4 covariance Auto, {name}: {auto:F1} ms against {none:F1} ms with None, " +
                              $"{auto / none:F2} times");
        }
    }

    /// <summary>
    /// The memory a spacecraft keeps with the solution and the force model of its last RK7(8) propagation (the internal
    /// <c>LastPropagation</c> and <c>LastForceModel</c>, read by the conjunction analysis): a LEO day with EGM2008 10×10,
    /// the Moon, the Sun and drag, at 1e-11 and at the defaults, and at the defaults with an initial covariance, which Auto
    /// propagates in the run (decision 17 of lot L4), so that the solution kept carries a covariance per output: the memory
    /// an explicit request always kept, the case of the replay for the conjunction analysis. Published without a threshold
    /// (decision 12 of lot L4); the test asserts only that the solution kept holds at least its arrays of accepted steps.
    /// </summary>
    /// <remarks>
    /// The protocol of #790: each reading is <see cref="RetainedBytes"/>, and each case runs <see cref="MemoryRepetitions"/>
    /// times, the median of each figure kept, which one run off in either direction does not move. Before #790 each figure was the difference of two single
    /// <see cref="GC.GetTotalMemory(bool)"/> readings of the whole process, which counted anything freed or allocated by
    /// another thread between them: macOS arm64 read 1.11 MB at 1e-11 in the CI of #789 (0.77 MB for the solution), in
    /// the first case after the warm-up, against 0.58 MB in the next case of the same process, an excess that no
    /// structure of the solution matches. The memory follows the capacity of the arrays of accepted steps, not the step
    /// count, so both are printed: a day from the 60 s initial step reserves 1456 steps of 160 B, 0.222 MB, for 563 steps
    /// at 1e-9 as for 998 at 1e-11. The first propagation of a process keeps no more (#786, closed: in a fresh process
    /// the first propagation keeps the 0.578 MB of the next ones under these readings, and a heap snapshot taken after both
    /// references are dropped holds no <see cref="PropagationSolution"/>, <see cref="PropagationSegment"/> or array of
    /// <see cref="AcceptedStep"/>), so the warm-up run that came first is removed.
    /// </remarks>
    [Fact]
    public void LastPropagation_Memory()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start,
            GeopotentialModelParameters.Egm2008(10));
        var window = new Window(Start, Start.AddDays(1.0));
        var covariance = Matrix.Diagonal(100.0, 100.0, 100.0, 1e-4, 1e-4, 1e-4);
        foreach (var (name, tolerance, initialCovariance) in new (string, double, Matrix?)[]
                 {
                     ("RK7(8) 1e-11", 1e-11, null), ("RK7(8) 1e-9 (default)", 1e-9, null),
                     ("RK7(8) 1e-9 (default), initial covariance, Auto", 1e-9, covariance)
                 })
        {
            var options = Options(new RK78IntegratorOptions { AbsoluteTolerance = tolerance, RelativeTolerance = tolerance })
                with
                {
                    ThirdBodies = new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody }, AtmosphericDrag = true
                };
            var solutions = new long[MemoryRepetitions];
            var forceModels = new long[MemoryRepetitions];
            (int Steps, int Capacity) steps = default;
            for (int repetition = 0; repetition < MemoryRepetitions; repetition++)
            {
                // Arrange
                var spacecraft = NewSpacecraft(TutorialLeo(earth, initialCovariance));
                steps = PropagateAndCountSteps(spacecraft, window, options);

                // Act: the memory held with the last propagation, then without its solution (its force model held), then
                // without either (#955: the force model is the solution's)
                bool covariancePropagated = spacecraft.LastPropagation.CovariancePropagation.Mode ==
                                            IO.Astrodynamics.Propagator.Variational.CovariancePropagationMode.Covariance;
                long held = RetainedBytes();
                var forceModel = spacecraft.LastForceModel;
                spacecraft.DropTrajectoryAndAttitudes();
                long withoutSolution = RetainedBytes();
                GC.KeepAlive(forceModel);
                forceModel = null;
                long released = RetainedBytes();
                GC.KeepAlive(spacecraft);
                solutions[repetition] = held - withoutSolution;
                forceModels[repetition] = withoutSolution - released;

                Assert.True(steps.Steps > 0);
                Assert.Equal(initialCovariance.HasValue, covariancePropagated);
            }

            // Assert: the solution kept holds at least its arrays of accepted steps, on the median of the runs. The total is
            // the sum of the medians of its two parts, each read by its own drop: on Windows x64 three runs in five read
            // high in one part or the other (CI run 46639683266: totals 0.642, 0.829, 0.579, 0.803 and 0.579 MB), so the
            // median of the totals is not robust where the medians of the parts are
            var totals = solutions.Zip(forceModels, (solution, forceModel) => solution + forceModel).ToArray();
            long stepArrays = (long)steps.Capacity * System.Runtime.CompilerServices.Unsafe.SizeOf<AcceptedStep>();
            _output.WriteLine($"MEASURE #790 memory of the last propagation, LEO day, EGM2008 10x10, Moon, Sun, drag, " +
                              $"{name}: {Megabytes(Median(solutions) + Median(forceModels))} MB, of which LastPropagation " +
                              $"{Megabytes(Median(solutions))} MB and LastForceModel {Megabytes(Median(forceModels))} MB, " +
                              $"the medians of {MemoryRepetitions} runs (totals {string.Join(", ", totals.Select(Megabytes))} MB; " +
                              $"LastPropagation {string.Join(", ", solutions.Select(Megabytes))} MB); {steps.Steps} steps, " +
                              $"a capacity of {steps.Capacity} steps");
            Assert.True(Median(solutions) >= stepArrays,
                $"{name}: the solution kept {Median(solutions)} B, less than its arrays of steps, {stepArrays} B");
        }
    }

    // The repetitions of each case of LastPropagation_Memory, the median kept (#790): a reading can be raised by memory
    // freed between two readings and lowered by memory kept between them (one run in five on Windows x64 and macOS arm64
    // read the solution 25 KB below its own array of steps, CI run 46635926564), so the minimum is not robust either
    private const int MemoryRepetitions = 5;

    private static long Median(long[] values)
    {
        var sorted = values.Order().ToArray();
        return sorted[sorted.Length / 2];
    }

    private static string Megabytes(long bytes) => (bytes / 1048576.0).ToString("F3", CultureInfo.InvariantCulture);

    // The propagation and the reading of its steps, outside the measuring method, so that no reference to the solution or
    // its segments is left in a local, a stack slot or a register of that method, which kept part of the solution alive
    // across the collections: 0.03 MB instead of 0.72 MB released with an initial covariance when the steps were read
    // there, and in a Debug build, whose code keeps the discarded solution that Propagate returns in a stack slot of the
    // caller, 24 B for the solution when Propagate was called there (review of #790)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static (int Steps, int Capacity) PropagateAndCountSteps(Spacecraft spacecraft, Window window,
        PropagationOptions options)
    {
        spacecraft.Propagate(window, options);
        return (spacecraft.LastPropagation.Segments.Sum(segment => segment.Steps.Count),
            spacecraft.LastPropagation.Segments.Sum(segment => segment.StepCapacity));
    }

    /// <summary>
    /// The bytes the process holds once the collector has reclaimed what it can (#790): three blocking, compacting
    /// collections of every generation, each followed by the finalizers it queued, then the heap size, the smallest of
    /// three such readings, so that an object another thread frees or allocates between two readings of a figure, or a
    /// late finalization, is not counted as the memory measured.
    /// </summary>
    private static long RetainedBytes()
    {
        long smallest = long.MaxValue;
        for (int reading = 0; reading < 3; reading++)
        {
            for (int collection = 0; collection < 3; collection++)
            {
                GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
            }

            smallest = System.Math.Min(smallest, GC.GetTotalMemory(true));
        }

        return smallest;
    }
}

/// <summary>
/// The collection of <see cref="DefaultIntegratorFiguresTests"/>, run alone after the test classes that run in parallel, so
/// that its timings and memory readings measure its own propagations only.
/// </summary>
[CollectionDefinition(nameof(DefaultIntegratorFiguresCollection), DisableParallelization = true)]
public class DefaultIntegratorFiguresCollection;
