// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Tests.Propagators.Variational;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators.Integrators;

/// <summary>
/// The buffers of an RK7(8) segment, sized whatever the initial step (#768): the accepted steps and, with the variational
/// equations, Y and Q. In adaptive mode the initial capacity was the duration of the segment over the initial step, an
/// estimate unrelated to the steps the controller takes: 9.6 GB of steps at 1e-5 s over 600 s, an
/// <see cref="OverflowException"/> of Y (60 000 015 × 36 wraps to a negative size) at 1e-5 s with Φ, an
/// <see cref="OutOfMemoryException"/> at 2e-4 s, and over a day at 1e-5 s an <see cref="ArgumentOutOfRangeException"/> of
/// the list before any step. The capacity is now at most <see cref="RK78Integrator.AdaptiveCapacityLimit"/> + 16 steps in
/// adaptive mode, and a fixed step whose segment cannot be stored is refused with an <see cref="ArgumentException"/>
/// naming the step and the duration. Velocity-Verlet (#864, decided by S. Guillet, 2026-12-05) keeps its exact
/// reservation, the step count of the segment plus 2, now computed in double, and is refused the same way: a step of one
/// tick over a day, 8.64e11 steps, saturated the <c>int</c> and wrapped to a negative capacity, an
/// <see cref="ArgumentOutOfRangeException"/> of the list after the re-arm.
/// </summary>
public class SegmentBufferTests
{
    // In TT: about the Earth a propagation integrates over the TT seconds of its window (#501), so a TT window gives its
    // segment a duration of exactly 600 s or a day
    private static readonly TimeSystem.Time Start = new(2024, 6, 21, 12, 0, 0, TimeScale.TT);
    private static readonly Window TenMinutes = new(Start, Start.AddSeconds(600.0));
    private const double Tolerance = 1e-11;
    private readonly ITestOutputHelper _output;
    private static int _nextId = -768000;

    public SegmentBufferTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    // A point-mass LEO, the state of the tutorial (6 800 km, 7 700 m/s), with a covariance for the covariance mode
    private static Spacecraft NewSpacecraft(bool withCovariance)
    {
        int id = System.Threading.Interlocked.Decrement(ref _nextId);
        var covariance = withCovariance ? Matrix.Diagonal(100.0, 100.0, 100.0, 1e-4, 1e-4, 1e-4) : (Matrix?)null;
        var orbit = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7700.0, 0.0),
            PlanetsAndMoons.EarthBody, Start, Frames.Frame.ICRF, covariance);
        return new Spacecraft(id, $"BUF{-id}", 500.0, orbit, 3000.0, new Clock($"buf{-id}", 65536));
    }

    // The variational settings of a case: Φ alone, or the covariance with process noise (Q stored at each step), both with
    // the variational equations in the step control (the setting of #768's measurement), or none
    private static CovariancePropagationOptions Variational(string mode) => mode switch
    {
        "STM" => new CovariancePropagationOptions
        {
            Mode = CovariancePropagationMode.StateTransitionOnly, IncludeInStepControl = true
        },
        "Covariance" => new CovariancePropagationOptions
        {
            Mode = CovariancePropagationMode.Covariance, ProcessNoise = new RtnProcessNoise(1e-9, 1e-9, 1e-9),
            IncludeInStepControl = true
        },
        _ => CovariancePropagationOptions.None
    };

    private static PropagationSolution Propagate(Window window, IntegratorOptions integrator, string mode)
    {
        return NewSpacecraft(mode == "Covariance").Propagate(window, new PropagationOptions
        {
            Integrator = integrator, OutputStep = TimeSpan.FromSeconds(60.0), CovariancePropagation = Variational(mode)
        });
    }

    private static RK78IntegratorOptions Adaptive(double initialStep) => new()
    {
        AbsoluteTolerance = Tolerance, RelativeTolerance = Tolerance, InitialStep = TimeSpan.FromSeconds(initialStep)
    };

    /// <summary>
    /// 600 s with the variational equations in the step control from initial steps of 1e-5 s (formerly an
    /// <see cref="OverflowException"/>) and 2e-4 s (formerly an <see cref="OutOfMemoryException"/>), Φ alone and with the
    /// covariance and its process noise: the propagation reaches the end of its window with buffers of at most
    /// 4096 + 16 steps, and its state and Φ at the end agree with the run from the default initial step to the accuracy
    /// of the integrator.
    /// </summary>
    [Theory]
    [InlineData(1e-5, "STM")]
    [InlineData(2e-4, "STM")]
    [InlineData(1e-5, "Covariance")]
    [InlineData(2e-4, "Covariance")]
    public void TinyInitialStep_WithVariationalEquations_Completes(double initialStep, string mode)
    {
        // Act
        var solution = Propagate(TenMinutes, Adaptive(initialStep), mode);
        var reference = Propagate(TenMinutes, Adaptive(60.0), mode);

        // Assert
        WindowEndAssert.ReachesTheEndOf(TenMinutes, solution);
        AssertBuffersBounded(solution);
        var end = TenMinutes.EndDate;
        double distance = (solution.GetStateVector(end).Position - reference.GetStateVector(end).Position).Magnitude();
        double phi = StmMeasures.WorstBlockError(StmMeasures.Elements(solution.GetStateTransitionMatrix(end)),
            StmMeasures.Elements(reference.GetStateTransitionMatrix(end)));
        int steps = solution.Segments.Sum(s => s.Steps.Count);
        _output.WriteLine($"MEASURE #768 initial step {initialStep:E0} s, {mode}, 600 s at {Tolerance:E0}: {steps} steps " +
                          $"(capacity {solution.Segments.Sum(s => s.StepCapacity)}), against the default initial step " +
                          $"{distance:E2} m, Φ {phi:E2}");
        // Twice the worst over Linux x64, Windows x64 and macOS arm64, rounded up at the second significant digit (CI run
        // 47631111926 at 1a65dff): 1.58e-8 m and 5.06e-14 at 1e-5 s, 1.91e-8 m and 6.55e-14 at 2e-4 s, on every platform
        // (before #904, which measures
        // each entry of Φ against its 3×3 block and so takes fewer steps, 23 to 27 here: 7.51e-9 m and 3.07e-15, 3.84e-9 m
        // and 1.23e-15, CI run 46611949377)
        Assert.True(distance < 3.9e-8, $"{distance:E2} m");
        Assert.True(phi < 1.4e-13, $"Φ {phi:E2}");
        if (mode == "Covariance")
        {
            var covariance = solution.GetCovariance(end);
            Assert.True(Enumerable.Range(0, 36).All(i => double.IsFinite(covariance[i / 6, i % 6])));
        }
    }

    /// <summary>
    /// Without the variational equations, 600 s and a day from an initial step of 1e-5 s: formerly 9.6 GB of accepted
    /// steps over 600 s, and over a day an <see cref="ArgumentOutOfRangeException"/> of the list before any step
    /// (8.64e9 steps saturated to <see cref="int.MaxValue"/>, plus 16 wrapped).
    /// </summary>
    // The thresholds: twice the worst over Linux x64, Windows x64 and macOS arm64, rounded up at the second significant
    // digit (CI run 46611949377 at 03fd44e: 5.47e-7 m over 600 s on every platform; over a day 7.55e-5 m on Linux x64,
    // 7.25e-5 m on Windows x64, 7.15e-5 m on macOS arm64)
    [Theory]
    [InlineData(600.0, 1.1e-6)]
    [InlineData(86400.0, 1.6e-4)]
    public void TinyInitialStep_WithoutVariationalEquations_Completes(double seconds, double threshold)
    {
        // Arrange
        var window = new Window(Start, Start.AddSeconds(seconds));

        // Act
        var solution = Propagate(window, Adaptive(1e-5), null);
        var reference = Propagate(window, Adaptive(60.0), null);

        // Assert
        WindowEndAssert.ReachesTheEndOf(window, solution);
        AssertBuffersBounded(solution);
        double distance = (solution.GetStateVector(window.EndDate).Position -
                           reference.GetStateVector(window.EndDate).Position).Magnitude();
        _output.WriteLine($"MEASURE #768 initial step 1E-05 s, no variational equations, {seconds} s at {Tolerance:E0}: " +
                          $"{solution.Segments.Sum(s => s.Steps.Count)} steps, against the default initial step " +
                          $"{distance:E2} m");
        Assert.True(distance < threshold, $"{distance:E2} m");
    }

    // The buffers of each segment hold at most the bounded estimate, or the steps taken when the segment outgrew it
    private static void AssertBuffersBounded(PropagationSolution solution)
    {
        foreach (var segment in solution.Segments)
        {
            int bound = System.Math.Max(RK78Integrator.AdaptiveCapacityLimit + 16, 2 * segment.Steps.Count);
            Assert.InRange(segment.StepCapacity, segment.Steps.Count, bound);
            if (segment.Variational != null)
            {
                Assert.InRange(segment.Variational.StepCapacity, segment.Variational.StepCount, bound);
            }
        }
    }

    /// <summary>
    /// A fixed step whose segment holds more steps than an array can store is refused when the propagator is built, before
    /// the run re-arms the spacecraft, with an <see cref="ArgumentException"/> naming the options, the step and the
    /// duration: 1e-5 s over a day (8.64e9 steps, more than an <c>int</c>), and with Φ over 600 s (6e7 steps × 36 doubles
    /// of Y). The states a former propagation stored are kept.
    /// </summary>
    [Theory]
    [InlineData(86400.0, null, "8640000000")]
    [InlineData(600.0, "STM", "60000000")]
    [InlineData(600.0, "Covariance", "60000000")]
    public void FixedStep_ThatCannotBeStored_Throws(double seconds, string mode, string count)
    {
        // Arrange: a spacecraft propagated once
        var spacecraft = NewSpacecraft(mode == "Covariance");
        spacecraft.Propagate(TenMinutes, new PropagationOptions { CovariancePropagation = CovariancePropagationOptions.None });
        var stored = spacecraft.PropagatedStates.ToArray();
        var window = new Window(Start, Start.AddSeconds(seconds));
        var options = new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(1e-5) },
            OutputStep = TimeSpan.FromSeconds(60.0), CovariancePropagation = Variational(mode)
        };

        // Act
        var exception = Assert.Throws<ArgumentException>(() => spacecraft.Propagate(window, options));

        // Assert
        _output.WriteLine(exception.Message);
        Assert.Equal("options", exception.ParamName);
        Assert.Contains("fixed step of 1E-05 s", exception.Message);
        // The duration is the TT seconds of the window between its TDB labels, within a tick of its length
        Assert.Contains($"into {count} steps", exception.Message);
        var kept = spacecraft.PropagatedStates.ToArray();
        Assert.Equal(stored.Length, kept.Length);
        Assert.True(stored.Zip(kept).All(pair => ReferenceEquals(pair.First, pair.Second)));
    }

    /// <summary>
    /// The constructor of an integrator instance refuses the same fixed step, naming the integrator.
    /// </summary>
    [Fact]
    public void FixedStep_ThatCannotBeStored_ThroughAnIntegratorInstance_Throws()
    {
        var spacecraft = NewSpacecraft(false);
        var integrator = new RK78Integrator(1e-5);
        var exception = Assert.Throws<ArgumentException>(() =>
            new CentralBodyPropagator(new Window(Start, Start.AddDays(1.0)), spacecraft, integrator,
                TimeSpan.FromSeconds(60.0)));
        Assert.Equal("integrator", exception.ParamName);
    }

    /// <summary>
    /// A fixed step whose segment fits keeps the step count of the segment as its capacity, as before #768 (up to
    /// <see cref="RK78Integrator.FixedCapacityLimit"/>), and with the variational equations runs as before.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("STM")]
    public void FixedStep_ThatFits_KeepsTheStepCountAsCapacity(string mode)
    {
        // Act
        var solution = Propagate(TenMinutes, new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(10.0) }, mode);

        // Assert: 60 steps, a capacity of 60 + 2
        var segment = Assert.Single(solution.Segments);
        Assert.Equal(60, segment.Steps.Count);
        Assert.Equal(62, segment.StepCapacity);
        if (mode != null)
        {
            Assert.Equal(62, segment.Variational.StepCapacity);
        }
    }

    [Theory]
    // Adaptive: the duration over the step plus 16, as before #768, up to 4096 + 16
    [InlineData(true, 86400.0, 60.0, 36, 1456)]
    [InlineData(true, 600.0, 60.0, 36, 26)]
    [InlineData(true, 4096.0, 1.0, 0, 4112)]
    [InlineData(true, 4097.0, 1.0, 0, 4112)]
    [InlineData(true, 600.0, 1e-5, 36, 4112)]
    [InlineData(true, 86400.0, 1e-5, 0, 4112)]
    [InlineData(true, 1e300, 1e-300, 36, 4112)]
    [InlineData(true, 0.0, 60.0, 36, 16)]
    [InlineData(true, double.NaN, 60.0, 0, 16)]
    // Fixed: the step count plus 2, as before #768, up to 65536
    [InlineData(false, 600.0, 10.0, 36, 62)]
    [InlineData(false, 600.0, 7.0, 0, 87)]
    [InlineData(false, 0.0, 10.0, 0, 2)]
    [InlineData(false, 65534.0, 1.0, 36, 65536)]
    [InlineData(false, 1e6, 1.0, 36, 65536)]
    public void InitialStepCapacity_IsTheBoundedEstimate(bool adaptive, double duration, double step, int doubles,
        int expected)
    {
        Assert.Equal(expected, RK78Integrator.InitialStepCapacity(adaptive, duration, step, doubles));
    }

    [Theory]
    [InlineData(86400.0, 1e-5, 0)]
    [InlineData(600.0, 1e-5, 36)]
    [InlineData(1e300, 1e-300, 0)]
    public void InitialStepCapacity_Fixed_RefusesASegmentThatCannotBeStored(double duration, double step, int doubles)
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            RK78Integrator.InitialStepCapacity(false, duration, step, doubles));
        Assert.Equal("durationSeconds", exception.ParamName);
    }

    [Fact]
    public void InitialStepCapacity_Fixed_TheLargestStorableSegment_IsAccepted()
    {
        // Array.MaxLength / 36 steps, ⌈duration / step⌉: the last step shortened
        long storable = Array.MaxLength / 36;
        Assert.Equal(RK78Integrator.FixedCapacityLimit, RK78Integrator.InitialStepCapacity(false, storable, 1.0, 36));
        Assert.Equal(RK78Integrator.FixedCapacityLimit,
            RK78Integrator.InitialStepCapacity(false, storable - 0.5, 1.0, 36));
        Assert.Throws<ArgumentException>(() => RK78Integrator.InitialStepCapacity(false, storable + 0.5, 1.0, 36));
    }

    /// <summary>
    /// A Velocity-Verlet step whose segment holds more steps than an array can store (#864): one tick over a day, 8.64e11
    /// steps, is refused when the propagator is built, by the options constructor and by <see cref="Spacecraft.Propagate(Window, PropagationOptions, System.Threading.CancellationToken)"/>,
    /// before the run re-arms the spacecraft, with an <see cref="ArgumentException"/> naming the options, the step, the
    /// duration and the count. The states a former propagation stored are kept.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VelocityVerlet_StepThatCannotBeStored_Throws(bool throughTheSpacecraft)
    {
        // Arrange: a spacecraft propagated once
        var spacecraft = NewSpacecraft(false);
        spacecraft.Propagate(TenMinutes, new PropagationOptions { CovariancePropagation = CovariancePropagationOptions.None });
        var stored = spacecraft.PropagatedStates.ToArray();
        var window = new Window(Start, Start.AddSeconds(86400.0));
        var options = new PropagationOptions
        {
            Integrator = new VVIntegratorOptions { Step = TimeSpan.FromTicks(1) },
            OutputStep = TimeSpan.FromSeconds(60.0), CovariancePropagation = CovariancePropagationOptions.None
        };

        // Act
        var exception = Assert.Throws<ArgumentException>(() =>
        {
            if (throughTheSpacecraft)
            {
                spacecraft.Propagate(window, options);
            }
            else
            {
                _ = new CentralBodyPropagator(window, spacecraft, options);
            }
        });

        // Assert: the duration is the TT seconds of the window between its TDB labels, within a tick of its length, and
        // the count ⌈duration / step⌉ in double, the arithmetic of the rule
        _output.WriteLine(exception.Message);
        Assert.Equal("options", exception.ParamName);
        double duration = PropagationTimeArgument.Tt.SecondsBetween(window.StartDate.ToTdb(), window.EndDate.ToTdb());
        Assert.Contains(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"The step of 1E-07 s divides the segment of {duration:R} s into {System.Math.Ceiling(duration / 1e-7):R} steps; " +
            $"at most {Array.MaxLength} steps of a segment can be stored. Take a longer step."), exception.Message);
        var kept = spacecraft.PropagatedStates.ToArray();
        Assert.Equal(stored.Length, kept.Length);
        Assert.True(stored.Zip(kept).All(pair => ReferenceEquals(pair.First, pair.Second)));
    }

    /// <summary>
    /// The constructor of a Velocity-Verlet instance refuses the same step, naming the integrator (#864).
    /// </summary>
    [Fact]
    public void VelocityVerlet_StepThatCannotBeStored_ThroughAnIntegratorInstance_Throws()
    {
        var spacecraft = NewSpacecraft(false);
        var integrator = new VVIntegrator(TimeSpan.FromTicks(1));
        var exception = Assert.Throws<ArgumentException>(() =>
            new CentralBodyPropagator(new Window(Start, Start.AddDays(1.0)), spacecraft, integrator,
                TimeSpan.FromSeconds(60.0)));
        Assert.Equal("integrator", exception.ParamName);
        Assert.Contains("Take a longer step.", exception.Message);
    }

    /// <summary>
    /// <see cref="VVIntegrator.IntegrateSegment"/> called directly (a custom propagator) refuses a segment whose
    /// ⌈duration / step⌉ steps exceed <see cref="Array.MaxLength"/> before anything is allocated, naming its duration
    /// (#864).
    /// </summary>
    [Theory]
    [InlineData(86400.0)]
    [InlineData(214748359.2)]
    public void VelocityVerlet_IntegrateSegment_RefusesASegmentThatCannotBeStored(double duration)
    {
        // 0.1 s: 214 748 359.2 s is ⌈2 147 483 592⌉ steps, Array.MaxLength + 1 (the quotient in double, as the rule)
        var step = duration == 86400.0 ? TimeSpan.FromTicks(1) : TimeSpan.FromSeconds(0.1);
        Assert.True(System.Math.Ceiling(duration / step.TotalSeconds) > Array.MaxLength);
        var integrator = new VVIntegrator(step);
        var exception = Assert.Throws<ArgumentException>(() =>
            integrator.IntegrateSegment(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7700.0, 0.0), Start, duration));
        Assert.Equal("durationSeconds", exception.ParamName);
    }

    /// <summary>
    /// The capacity of a Velocity-Verlet segment is the exact reservation ⌊duration / step⌋ + 2 (#864, choice (b) of
    /// S. Guillet, 2026-12-05), as before for every count an <c>int</c> holds, computed in double: no bound, and up to
    /// <see cref="Array.MaxLength"/> steps; one more refused. A duration of zero, negative or NaN reserves 2.
    /// </summary>
    [Theory]
    [InlineData(0.0, 1.0, 2)]
    [InlineData(-5.0, 1.0, 2)]
    [InlineData(double.NaN, 1.0, 2)]
    [InlineData(65534.0, 1.0, 65536)]
    [InlineData(65535.0, 1.0, 65537)]
    [InlineData(65535.5, 1.0, 65537)]
    [InlineData(86400.0, 1.0, 86402)]
    [InlineData(600.0, 7.0, 87)]
    [InlineData(2147483591.0, 1.0, 2147483593)]
    [InlineData(2147483590.5, 1.0, 2147483592)]
    public void VelocityVerlet_InitialStepCapacity_IsTheExactReservation(double duration, double step, int expected)
    {
        Assert.Equal(2147483591, Array.MaxLength);
        Assert.Equal(expected, VVIntegrator.InitialStepCapacity(duration, step));
    }

    [Theory]
    [InlineData(2147483592.0, 1.0)]
    [InlineData(2147483591.5, 1.0)]
    [InlineData(86400.0, 1e-7)]
    [InlineData(1e300, 1e-300)]
    public void VelocityVerlet_InitialStepCapacity_RefusesASegmentThatCannotBeStored(double duration, double step)
    {
        var exception = Assert.Throws<ArgumentException>(() => VVIntegrator.InitialStepCapacity(duration, step));
        Assert.Equal("durationSeconds", exception.ParamName);
        Assert.Contains("Take a longer step.", exception.Message);
        Assert.DoesNotContain("variational", exception.Message);
    }

    /// <summary>
    /// A Velocity-Verlet segment of 70 000 steps (0.01 s over 700 s, a point-mass LEO) reserves its exact count and takes
    /// it, and its end state agrees with the two-body closed form of <see cref="KeplerClosedForm"/> to the truncation and
    /// rounding of the integrator: the capacity does not enter the arithmetic (#864).
    /// </summary>
    [Fact]
    public void VelocityVerlet_SegmentOf70000Steps_TakesItsExactReservation()
    {
        // Arrange
        var earth = PlanetsAndMoons.EarthBody;
        var position = new Vector3(6800000.0, 0.0, 0.0);
        var velocity = new Vector3(0.0, 7700.0, 0.0);
        var initialState = new StateVector(position, velocity, earth, Start, Frames.Frame.ICRF);
        var integrator = new VVIntegrator(TimeSpan.FromSeconds(0.01));
        integrator.AddForce(new GravitationalAcceleration(earth));
        integrator.Initialize(initialState);
        const double duration = 700.0;

        // Act
        var segment = integrator.IntegrateSegment(position, velocity, Start, duration).Segment;

        // Assert: the reservation ⌊q⌋ + 2 in double, which the steps fit without growing it: ⌈q⌉, and one step more when
        // the sum of the steps falls short of the duration by its rounding (70 001 here)
        double quotient = duration / 0.01;
        int reservation = (int)(System.Math.Floor(quotient) + 2.0);
        Assert.Equal(70002, reservation);
        Assert.InRange(segment.Steps.Count, (int)System.Math.Ceiling(quotient), reservation);
        Assert.Equal(reservation, segment.StepCapacity);
        var (endPosition, endVelocity) = segment.InterpolateAt(duration);
        var (expectedPosition, expectedVelocity) = new KeplerClosedForm(earth.GM, position, velocity, 0.0).StateAt(duration);
        double distance = (endPosition - expectedPosition).Magnitude();
        double speed = (endVelocity - expectedVelocity).Magnitude();
        _output.WriteLine($"MEASURE #864 Velocity-Verlet 0.01 s over 700 s, point mass, against Kepler: {distance:E2} m, " +
                          $"{speed:E2} m/s ({segment.Steps.Count} steps, capacity {segment.StepCapacity})");
        Assert.True(distance < DistanceThreshold, $"{distance:E2} m");
        Assert.True(speed < SpeedThreshold, $"{speed:E2} m/s");
    }

    // Thresholds of the Velocity-Verlet segment against Kepler (#864): twice the worst over Linux x64, Windows x64 and
    // macOS arm64, the same on the three (1.05e-4 m, 1.07e-7 m/s; CI run 47551949473, 2026-12-05), rounded up at the second significant digit
    private const double DistanceThreshold = 2.1e-4;
    private const double SpeedThreshold = 2.2e-7;

    /// <summary>
    /// The arrays of the variational data are sized in <c>long</c>: a capacity whose product with the length of Y exceeds
    /// the largest array throws an <see cref="InvalidOperationException"/> naming the steps, where the <c>int</c> product
    /// wrapped to a negative size (an <see cref="OverflowException"/>), and the doubling keeps every value appended.
    /// </summary>
    [Fact]
    public void VariationalSegmentData_SizedInLong()
    {
        // Arrange
        var entryY = new double[36];

        // Act and assert: 60 000 015 × 36 = 2 160 000 540, beyond an int
        var exception = Assert.Throws<InvalidOperationException>(() =>
            new VariationalSegmentData(36, false, 60000015, entryY, ReadOnlySpan<double>.Empty, null));
        Assert.Contains("60000015 steps", exception.Message);

        // The largest array: Array.MaxLength / 36 steps of 36 values fit, one step more does not
        long storable = Array.MaxLength / 36;
        Assert.Equal((int)(storable * 36), VariationalSegmentData.ArrayLength(storable, 36));
        Assert.Throws<InvalidOperationException>(() => VariationalSegmentData.ArrayLength(storable + 1, 36));

        // The doubling: from one step to five, every step kept
        var data = new VariationalSegmentData(36, true, 1, entryY, new double[21], null);
        for (int k = 0; k < 5; k++)
        {
            data.Append(Enumerable.Repeat((double)k, 36).ToArray(), Enumerable.Repeat(-(double)k, 21).ToArray());
        }

        Assert.Equal(8, data.StepCapacity);
        for (int k = 0; k < 5; k++)
        {
            Assert.All(data.StepEndY(k).ToArray(), value => Assert.Equal(k, value));
            Assert.All(data.StepEndQ(k).ToArray(), value => Assert.Equal(-k, value));
        }
    }
}
