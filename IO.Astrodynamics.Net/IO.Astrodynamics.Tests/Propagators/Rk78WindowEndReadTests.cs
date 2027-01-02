// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The read at the end of an RK7(8) propagation about the Earth on a window not given in TDB (#980, design PR #986, D1 (d),
/// decided by S. Guillet, 2026-12-15). The run starts at the TDB label of the start of its window and lasts the TT seconds
/// of the window as given, so the label of its end (<see cref="PropagationSolution.Window"/>) and its end as given land
/// within a tick of the end of the run: before it, on the start of these tests, 2.63e-8 s before. On 1a2b464's base,
/// ef3ba7e, a read there computed the continuous extension of the last step (#961: 20 evaluations of the forces, 8
/// Jacobians more for a variational read); since #980 it is the instant asked from the stored end of the last step: the
/// state by its Taylor expansion of order 2, Φ, Ψ, Q, P and the extended covariance by their first-order kinematic step,
/// without evaluating the forces. The reference is the extension at the same instant, through the internal
/// <see cref="PropagationDynamics"/>, which the rule does not reach.
/// </summary>
/// <remarks>
/// Thresholds: twice the worst over Linux x64, Windows x64 and macOS arm64 (the MEASURE lines, CI run 49495055912), rounded
/// up at the second significant digit; the position and the velocity, 0 on the three for these cases, from the 16 starts
/// of the design's probe.
/// </remarks>
public class Rk78WindowEndReadTests
{
    /// <summary>The position of the read against the extension at the same instant, m (one ulp of a LEO position is
    /// 9.3e-10 m). The cases of this class measure 0 m on Linux x64, Windows x64 and macOS arm64 (CI run 49495055912,
    /// 2026-12-15); over the 16 starts of the probe of design PR #986 (M2) the worst was 1.455e-10 m, on Linux x64; twice
    /// that, rounded up.</summary>
    internal const double PositionAgainstExtension = 3.0e-10;

    /// <summary>The velocity of the read against the extension, m/s: 0 on the three platforms for the cases of this
    /// class (CI run 49495055912), 1.137e-13 m/s over the 16 starts of M2 on Linux x64; twice that, rounded up.</summary>
    internal const double VelocityAgainstExtension = 2.3e-13;

    /// <summary>Φ, Ψ, Q, P and the extended covariance of the read against the extension, relative to the largest term
    /// of each. Worst 5.559e-14 (P in covariance mode, without an impulse) on Linux x64, Windows x64 and macOS arm64
    /// alike, the MEASURE lines of CI run 49495055912, 2026-12-15; twice that, rounded up.</summary>
    internal const double VariationalAgainstExtension = 1.2e-13;

    // 2025-08-25 11:55:44 UTC and 5581.5723786 s (#980's probe, the case of RK78Benchmarks): the end lands 2.63e-8 s before
    // the end of the run in UTC, TT, TAI and GPS alike
    private static readonly Time UtcStart = new(2025, 8, 25, 11, 55, 44, TimeScale.UTC);
    private const double LengthSeconds = 5581.5723786;

    private readonly ITestOutputHelper _output;

    public Rk78WindowEndReadTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    public static TheoryData<TimeScale, bool, bool> NonTdbCases()
    {
        var data = new TheoryData<TimeScale, bool, bool>();
        foreach (var scale in new[] { TimeScale.UTC, TimeScale.TT, TimeScale.TAI, TimeScale.GPS })
        foreach (bool covariance in new[] { false, true })
        foreach (bool impulse in new[] { false, true })
            data.Add(scale, covariance, impulse);
        return data;
    }

    /// <summary>
    /// Every reader at the label of the end, and at the end as given, computes no extension of the last step, in state
    /// and in covariance mode, with an impulse or not; a read two ticks earlier still does; and each value is the
    /// extension at the same instant within the thresholds.
    /// </summary>
    [Theory]
    [MemberData(nameof(NonTdbCases))]
    public void TheReadAtTheEnd_IsTheInstantFromTheStoredEnd(TimeScale scale, bool covariance, bool impulse)
    {
        // Arrange
        var window = new Window(UtcStart.ConvertTo(scale), TimeSpan.FromSeconds(LengthSeconds));
        var solution = Propagate(window, covariance, impulse);
        var last = solution.Segments[^1];
        double tLabel = solution.TimeArgument.SecondsBetween(last.BaseEpoch, solution.Window.EndDate);
        double tGiven = solution.TimeArgument.SecondsBetween(last.BaseEpoch, window.EndDate);
        Assert.InRange(tLabel - last.DurationSeconds, -PropagationSolution.EpochTick, -1e-12);
        Assert.InRange(tGiven - last.DurationSeconds, -PropagationSolution.EpochTick, -1e-12);
        Assert.Equal(impulse ? 2 : 1, solution.Segments.Count);

        // Act
        var atLabel = solution.GetStateVector(solution.Window.EndDate);
        var atGiven = solution.GetStateVector(window.EndDate);
        var sampled = solution.Sample(window, TimeSpan.FromSeconds(600.0))[^1];
        var phi = solution.GetStateTransitionMatrix(solution.Window.EndDate);
        var psi = solution.GetParameterSensitivity(solution.Window.EndDate);
        IO.Astrodynamics.Math.Matrix? p = covariance ? solution.GetCovariance(window.EndDate) : null;
        IO.Astrodynamics.Math.Matrix? extended = covariance ? solution.GetExtendedCovariance(solution.Window.EndDate) : null;
        bool lastStepExtended = last.ExtensionAt(last.Steps.Count - 1) != null;
        solution.GetStateVector(solution.Window.EndDate.AddSeconds(-2e-7));
        bool lastStepExtendedTwoTicksBefore = last.ExtensionAt(last.Steps.Count - 1) != null;

        // Assert: no extension of the last step at the end (Sample extends the steps of its other epochs), its extension
        // two ticks before it
        Assert.False(lastStepExtended);
        Assert.True(lastStepExtendedTwoTicksBefore);
        Assert.Equal(atGiven.Position, sampled.Position);
        Assert.Equal(atGiven.Velocity, sampled.Velocity);

        // Assert: against the extension at the same instant
        var dynamics = solution.Dynamics;
        double position = 0.0, velocity = 0.0, variational = 0.0;
        foreach (var (read, t) in new[] { (atLabel, tLabel), (atGiven, tGiven) })
        {
            var (r, v) = dynamics.StateAt(last, t);
            position = System.Math.Max(position, (read.Position - r).Magnitude());
            velocity = System.Math.Max(velocity, (read.Velocity - v).Magnitude());
        }

        int columns = dynamics.ColumnCount;
        var y = new double[VariationalEquations.StateDimension * columns];
        var q = new double[dynamics.CarriedCovarianceLength];
        dynamics.Evaluate(last, tLabel, y, q);
        variational = System.Math.Max(variational, RelativeDifference(phi, y, columns, 0, VariationalEquations.StateDimension));
        variational = System.Math.Max(variational,
            RelativeDifference(psi, y, columns, VariationalEquations.StateDimension, columns - VariationalEquations.StateDimension));
        if (q.Length > 0)
        {
            var qRead = new double[q.Length];
            solution.EvaluateVariational(solution.Window.EndDate, new double[y.Length], qRead);
            variational = System.Math.Max(variational, RelativeDifference(qRead, q));
        }

        if (covariance)
        {
            var reference = new double[36];
            dynamics.EvaluateCovariance(last, tGiven, reference, false);
            variational = System.Math.Max(variational, RelativeDifference(p.Value, reference));
            variational = System.Math.Max(variational, RelativeDifference(atGiven.Covariance.Value, reference));
            int m = extended.Value.Rows;
            var extendedReference = new double[m * m];
            dynamics.EvaluateCovariance(last, tLabel, extendedReference, true);
            variational = System.Math.Max(variational, RelativeDifference(extended.Value, extendedReference));
        }

        _output.WriteLine($"MEASURE #980 {scale} covariance={covariance} impulse={impulse}: position {position:E3} m, " +
                          $"velocity {velocity:E3} m/s, variational {variational:E3} relative");
        Assert.True(position <= PositionAgainstExtension, $"position {position:E3} m");
        Assert.True(velocity <= VelocityAgainstExtension, $"velocity {velocity:E3} m/s");
        Assert.True(variational <= VariationalAgainstExtension, $"variational {variational:E3}");
    }

    /// <summary>
    /// A window given in TDB lands on the end of the run, which reads the stored end bit for bit, and a solution of an
    /// integrator outside the library keeps the cubic Hermite of its last step at the end of a UTC window, bit for bit.
    /// </summary>
    [Fact]
    public void TdbWindowAndAnOutsideIntegrator_AreUnchanged()
    {
        // TDB window, RK7(8)
        var tdbWindow = new Window(UtcStart.ToTdb(), TimeSpan.FromSeconds(LengthSeconds));
        var tdb = Propagate(tdbWindow, covariance: false, impulse: false);
        var tdbLast = tdb.Segments[^1];
        var tdbRead = tdb.GetStateVector(tdb.Window.EndDate);
        Assert.Equal(tdbLast.DurationSeconds, tdb.TimeArgument.SecondsBetween(tdbLast.BaseEpoch, tdb.Window.EndDate));
        Assert.Equal(tdbLast.Steps[^1].EndPosition, tdbRead.Position);
        Assert.Equal(tdbLast.Steps[^1].EndVelocity, tdbRead.Velocity);
        Assert.Null(tdbLast.ExtensionAt(tdbLast.Steps.Count - 1));

        // UTC window, an integrator outside the library: the Hermite of the last step at the instant of the label
        var utcWindow = new Window(UtcStart, TimeSpan.FromSeconds(LengthSeconds));
        var outside = PropagateOutside(utcWindow);
        var outsideLast = outside.Segments[^1];
        double t = outside.TimeArgument.SecondsBetween(outsideLast.BaseEpoch, outside.Window.EndDate);
        Assert.True(t < outsideLast.DurationSeconds);
        var (hermitePosition, hermiteVelocity) = outsideLast.InterpolateAt(t);
        var outsideRead = outside.GetStateVector(outside.Window.EndDate);
        Assert.Equal(hermitePosition, outsideRead.Position);
        Assert.Equal(hermiteVelocity, outsideRead.Velocity);
    }

    // A LEO about a point-mass Earth, by an integrator outside the library
    private static PropagationSolution PropagateOutside(Window window)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, window.StartDate);
        double r = 6778e3, v = 1.02 * System.Math.Sqrt(earth.GM / r);
        var orbit = new StateVector(new Vector3(r, 0, 0), new Vector3(0, v * 0.8, v * 0.6), earth, window.StartDate, Frame.ICRF);
        return new CentralBodyPropagator(window, new Spacecraft(-1981, "WINDOW_END_OUT", 1000.0, orbit, 10000.0), OutsideIntegrator.PointMass(earth, 10.0)).Propagate();
    }

    // A LEO with EGM2008/10, drag and the Moon and Sun; in covariance mode Cd as a consider parameter and process noise;
    // with an impulse at apogee, about 2 900 s in
    private static PropagationSolution Propagate(Window window, bool covariance, bool impulse)
    {
        var start = window.StartDate;
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, start,
            GeopotentialModelParameters.Egm2008(10));
        double r = 6778e3, v = 1.02 * System.Math.Sqrt(earth.GM / r);
        var orbit = new StateVector(new Vector3(r, 0, 0), new Vector3(0, v * 0.8, v * 0.6), earth, start, Frame.ICRF,
            IO.Astrodynamics.Math.Matrix.Diagonal(new[] { 100.0, 100.0, 100.0, 1e-2, 1e-2, 1e-2 }));
        var spacecraft = new Spacecraft(-1980, "WINDOW_END_980", 1000.0, orbit, 10000.0);
        if (impulse)
        {
            var tank = new FuelTank("ft", 1000.0, 1000.0);
            spacecraft.AddFuelTank(tank);
            var engine = new Engine("eng", 300.0, 10.0, tank);
            spacecraft.AddEngine(engine);
            spacecraft.SetManeuvers(new PerigeeHeightManeuver(r + 20e3, engine, start, TimeSpan.Zero, earth));
        }

        var solution = spacecraft.Propagate(window, new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 },
            ThirdBodies = new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody },
            AtmosphericDrag = true,
            CovariancePropagation = new CovariancePropagationOptions
                {
                    Mode = covariance ? CovariancePropagationMode.Covariance : CovariancePropagationMode.StateTransitionOnly,
                    ProcessNoise = covariance ? new RtnProcessNoise(1e-12, 1e-11, 1e-12) : null,
                    ConsiderParameters = covariance ? new ConsiderParameters(dragCoefficientSigma: 0.1) : null
                }
        });
        return solution;
    }

    // The largest difference of a block of a matrix and of the same block of row-major Y, relative to its largest term
    private static double RelativeDifference(IO.Astrodynamics.Math.Matrix read, double[] y, int columns, int firstColumn,
        int count)
    {
        double difference = 0.0, scale = 0.0;
        for (int i = 0; i < read.Rows; i++)
        for (int j = 0; j < count; j++)
        {
            double reference = y[i * columns + firstColumn + j];
            difference = System.Math.Max(difference, System.Math.Abs(read[i, j] - reference));
            scale = System.Math.Max(scale, System.Math.Abs(reference));
        }

        return scale > 0.0 ? difference / scale : difference;
    }

    private static double RelativeDifference(IO.Astrodynamics.Math.Matrix read, double[] reference)
    {
        var values = new double[read.Rows * read.Columns];
        for (int i = 0; i < read.Rows; i++)
        for (int j = 0; j < read.Columns; j++)
            values[i * read.Columns + j] = read[i, j];
        return RelativeDifference(values, reference);
    }

    private static double RelativeDifference(double[] read, double[] reference)
    {
        double difference = 0.0, scale = 0.0;
        for (int i = 0; i < read.Length; i++)
        {
            difference = System.Math.Max(difference, System.Math.Abs(read[i] - reference[i]));
            scale = System.Math.Max(scale, System.Math.Abs(reference[i]));
        }

        return scale > 0.0 ? difference / scale : difference;
    }
}
