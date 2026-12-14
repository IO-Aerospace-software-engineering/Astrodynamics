// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators.Variational;

/// <summary>
/// The continuous extension of the variational equations of RK7(8) (#970, decided by S. Guillet, 2026-12-14): Φ, Ψ and Q
/// read inside an accepted step are P. Stone's interpolant of order 8 of the step (<see cref="RK78ContinuousExtension"/>,
/// the extension of the state of #961) applied to Y = [Φ | Ψ] and Q, from the 13 stage Jacobians the run kept and the 8
/// of the extra stages.
/// </summary>
/// <remarks>
/// <para>
/// The accuracy is measured as M2 of the design (PR #977): against the same dynamics from the start of the step, with
/// the variational equations, in 32 RK7(8) sub-steps (R), the yardstick the error of the step's own end, |Y₁ − R(h)|. The
/// measure is the position error of the propagated 1-σ perturbations of the benchmarks (100 m, 0.1 m/s, 0.1 on a
/// coefficient), max over the columns c of |ΔY[0..2, c]| σ_c, in metres; Q, with process noise, relative to the scale of
/// the covariance it adds to, max |ΔQ_ij| / √(Q_ii Q_jj).
/// </para>
/// <para>
/// The records are twice the worst value over Linux x64, Windows x64 and macOS arm64, read from the logs of the CI.
/// </para>
/// </remarks>
public class VariationalExtensionTests : IClassFixture<ReferenceCases>
{
    private const int SubSteps = 32;
    private static readonly double[] Thetas = { 0.25, 0.5, 0.75 };
    private static int _naifId = -7300;

    private readonly ReferenceCases _cases;
    private readonly ITestOutputHelper _output;

    public VariationalExtensionTests(ReferenceCases cases, ITestOutputHelper output)
    {
        _cases = cases;
        _output = output;
    }

    // The worst 1-σ position error of the extension inside a step, in metres, per case: twice the worst over Linux x64,
    // Windows x64 and macOS arm64 (CI run 49337105053; the worst in the comment, the error of the step's own end beside
    // it in the output)
    private static readonly Dictionary<string, double> AccuracyRecords = new()
    {
        ["R1 1e-09"] = 6.8e-8, // 3.374e-8, macOS arm64
        ["R1 1e-11"] = 5.0e-10, // 2.471e-10, macOS arm64
        ["R2 1e-09"] = 8.6e-8, // 4.286e-8, Windows x64
        ["R2 1e-11"] = 1.2e-9, // 5.754e-10, Linux x64
        ["R2 1e-11 noise"] = 1.2e-9, // 5.754e-10, Linux x64
        ["R4 1e-11"] = 1.5e-9, // 7.092e-10, macOS arm64
        ["R5 1e-09"] = 6.8e-8, // 3.367e-8, the three platforms
        ["R5 1e-11"] = 4.9e-9, // 2.410e-9, the three platforms
    };

    // The worst error of Q inside a step relative to its scale, with process noise: twice 4.411e-9, the three platforms
    private const double QRecord = 8.9e-9;

    // Within the error of the step's own end where the measurement shows it (M2 of the design: 0.80 to 1.02 of it over the
    // cases of the benchmarks; here 0.19 to 0.61 over the three platforms but on R5 at 1e-11, below); the bound leaves the platforms 10 %
    private const double StepErrorRatio = 1.1;

    // The last argument: whether the case asserts the extension within the error of the step's end. R5 at 1e-11 (the HEO
    // of 300 km perigee with drag) does not: 1.20 of it on Linux x64, Windows x64 and macOS arm64, where the shortened step of 12.0.0 reads its own
    // error beside it; that case is checked by its absolute record alone (decided by S. Guillet, 2026-12-14)
    public static TheoryData<string, double, bool, bool> AccuracyCases => new()
    {
        { "R1", 1e-9, false, true },
        { "R1", 1e-11, false, true },
        { "R2", 1e-9, false, true },
        { "R2", 1e-11, false, true },
        { "R2", 1e-11, true, true },
        { "R4", 1e-11, false, true },
        { "R5", 1e-9, false, true },
        { "R5", 1e-11, false, false },
    };

    /// <summary>
    /// Φ and Ψ read inside a step, and Q with process noise, have the accuracy of the integrator: within the error of the
    /// step's own end against the same dynamics converged by sub-steps (M2 of the design).
    /// </summary>
    [Theory]
    [MemberData(nameof(AccuracyCases))]
    public void InsideAStep_TheExtension_IsWithinTheErrorOfTheIntegrator(string name, double tolerance, bool noise,
        bool withinTheStepError)
    {
        // Arrange: six hours of the case
        var referenceCase = _cases[name] with { Duration = TimeSpan.FromHours(6.0) };
        var options = new VariationalOptions(referenceCase.Parameters,
            noise ? new RtnProcessNoise(1e-9, 1e-9, 1e-9) : null);
        var solution = referenceCase.Propagate(_naifId--, tolerance, options);
        var segment = solution.Segments.Single();
        var data = segment.Variational;
        var sigma = Sigma(solution.Dynamics.ColumnCount);
        var reference = new SubStepReference(solution, segment);
        int yLength = data.YLength;
        var y = new double[yLength];
        var q = new double[solution.Dynamics.CarriedCovarianceLength];
        var yR = new double[yLength];
        var qR = new double[data.CovarianceLength];

        // Act
        double end = 0.0, extension = 0.0, shortened = 0.0, qError = 0.0;
        for (int k = 0; k < segment.Steps.Count; k++)
        {
            var step = segment.Steps[k];
            var y0 = k == 0 ? Identity(solution.Dynamics.ColumnCount) : data.StepEndY(k - 1).ToArray();
            var q0 = k == 0 ? new double[data.CovarianceLength] : data.StepEndQ(k - 1).ToArray();
            reference.Run(k, y0, q0, step.StepSizeSeconds, yR, qR);
            end = System.Math.Max(end, PositionError(data.StepEndY(k), yR, sigma));
            foreach (double theta in Thetas)
            {
                double tau = theta * step.StepSizeSeconds;
                solution.Dynamics.Evaluate(segment, step.CumulativeTime + tau, y, q);
                reference.Run(k, y0, q0, tau, yR, qR);
                extension = System.Math.Max(extension, PositionError(y, yR, sigma));
                solution.Dynamics.Evaluate(segment, step.CumulativeTime + tau, y, q, restart: true);
                shortened = System.Math.Max(shortened, PositionError(y, yR, sigma));
                solution.Dynamics.Evaluate(segment, step.CumulativeTime + tau, y, q);
                if (noise)
                {
                    qError = System.Math.Max(qError, CovarianceError(q, qR));
                }
            }
        }

        // Assert
        string key = $"{name} {tolerance:0e-00}{(noise ? " noise" : "")}";
        _output.WriteLine($"{key}: {segment.Steps.Count} steps; 1-σ position error, end of step {end:E3} m, extension " +
                          $"{extension:E3} m ({extension / end:F3} of it), shortened step of 12.0.0 {shortened:E3} m" +
                          $"{(noise ? $"; Q {qError:E3}" : "")}");
        Assert.True(extension <= AccuracyRecords[key], $"{key}: {extension:E3} m");
        if (withinTheStepError)
        {
            Assert.True(extension <= StepErrorRatio * end,
                $"{key}: {extension:E3} m against {end:E3} m at the step's end");
        }
        if (noise)
        {
            Assert.True(qError <= QRecord, $"Q: {qError:E3}");
        }
    }

    /// <summary>
    /// At θ = 1 the polynomial is the stored end of the step, to the rounding of its sums: a read at the end of a step
    /// returns the stored values, and the extensions of consecutive steps join there.
    /// </summary>
    [Fact]
    public void AtTheEndOfAStep_TheExtension_IsTheStoredEnd()
    {
        // Arrange
        var referenceCase = _cases.R2 with { Duration = TimeSpan.FromHours(2.0) };
        var solution = referenceCase.Propagate(_naifId--, 1e-11, new VariationalOptions(referenceCase.Parameters));
        var segment = solution.Segments.Single();
        var data = segment.Variational;
        var sigma = Sigma(solution.Dynamics.ColumnCount);
        var y = new double[data.YLength];
        var q = Array.Empty<double>();

        // Act
        double worst = 0.0;
        for (int k = 0; k < segment.Steps.Count; k++)
        {
            var step = segment.Steps[k];
            solution.Dynamics.Evaluate(segment, step.CumulativeTime + 0.5 * step.StepSizeSeconds, y, q);
            var y0 = k == 0 ? Identity(solution.Dynamics.ColumnCount) : data.StepEndY(k - 1).ToArray();
            data.ExtensionAt(k).EvaluateY(1.0, y0, data.StepEndY(k), y);
            worst = System.Math.Max(worst, PositionError(y, data.StepEndY(k), sigma));
        }

        // Assert
        _output.WriteLine($"the extension at θ = 1 against the stored end: {worst:E3} m");
        // Twice the worst over the three platforms, 4.441e-14 m on Windows x64 (CI run 49337105053)
        Assert.True(worst <= 8.9e-14, $"{worst:E3} m");
    }

    /// <summary>
    /// A read is a function of its step alone: the same doubles whatever the order of the reads and the threads, on three
    /// fresh solutions of one run.
    /// </summary>
    [Fact]
    public void TheReads_AreTheSameDoubles_WhateverTheirOrderAndThreads()
    {
        // Arrange: the covariance with process noise and Cd as a consider parameter, two hours of R2
        var referenceCase = _cases.R2 with { Duration = TimeSpan.FromHours(2.0) };
        var start = CovariancePropagationTests.WithCovariance(referenceCase.InitialState);
        var options = new VariationalOptions(referenceCase.Parameters, new RtnProcessNoise(1e-9, 1e-9, 1e-9),
            PropagateCovariance: true, ConsiderParameters: new ConsiderParameters(0.1));
        var solutions = Enumerable.Range(0, 3).Select(_ => referenceCase with { InitialState = start })
            .Select(c => c.Propagate(_naifId--, 1e-11, options)).ToArray();
        var epochs = referenceCase.Window.Sample(TimeSpan.FromSeconds(97.0)).ToArray();

        // Act
        var forward = epochs.Select(e => Read(solutions[0], e)).ToArray();
        var backward = new double[epochs.Length][];
        for (int i = epochs.Length - 1; i >= 0; i--)
        {
            backward[i] = Read(solutions[1], epochs[i]);
        }

        var parallel = new double[epochs.Length][];
        Parallel.For(0, epochs.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 },
            i => parallel[i] = Read(solutions[2], epochs[i]));

        // Assert
        for (int i = 0; i < epochs.Length; i++)
        {
            Assert.Equal(forward[i], backward[i]);
            Assert.Equal(forward[i], parallel[i]);
        }
    }

    /// <summary>
    /// The stage Jacobians the run keeps for each accepted step are those of the step evaluated again from its stored
    /// start, bit for bit: the extension is the one it would be from the Jacobians evaluated again (option (a) of the
    /// design), and the run itself is unchanged.
    /// </summary>
    [Theory]
    [InlineData("R2")]
    [InlineData("R4")]
    public void TheStageJacobiansKept_AreThoseOfTheStepEvaluatedAgain(string name)
    {
        // Arrange
        var referenceCase = _cases[name] with { Duration = TimeSpan.FromHours(2.0) };
        var options = new VariationalOptions(referenceCase.Parameters, new RtnProcessNoise(1e-9, 1e-9, 1e-9));
        var solution = referenceCase.Propagate(_naifId--, 1e-11, options);
        var segment = solution.Segments.Single();
        var data = segment.Variational;
        var dynamics = solution.Dynamics;
        var stepper = new RK78Stepper(dynamics.Forces)
            { Context = segment.Context, TimeArgument = dynamics.TimeArgument };
        stepper.Reset(solution.Observer, solution.Frame, segment.BaseEpoch);
        var equations = new VariationalEquations(options);
        var y1 = new double[equations.YLength];
        var q1 = new double[VariationalEquations.CovarianceLength];
        var jacobians = new double[equations.StageJacobianLength];

        // Act and assert
        using (Frames.Frame.UseOrientationCache(dynamics.OrientationCacheFrame, dynamics.OrientationCache))
        {
            for (int k = 0; k < segment.Steps.Count; k++)
            {
                var step = segment.Steps[k];
                stepper.StepFromStartAcceleration(step.StartPosition, step.StartVelocity, step.StartAcceleration,
                    segment.BaseEpoch, step.CumulativeTime, step.StepSizeSeconds, out _, out _, out _, out _);
                var y0 = k == 0 ? Identity(equations.ColumnCount) : data.StepEndY(k - 1).ToArray();
                var q0 = k == 0 ? new double[VariationalEquations.CovarianceLength] : data.StepEndQ(k - 1).ToArray();
                equations.Step(stepper.StageStates, dynamics.Forces, segment.Context.Value, step.StepSizeSeconds, y0, q0,
                    y1, q1);
                equations.CopyStageJacobians(jacobians);
                Assert.True(jacobians.AsSpan().SequenceEqual(data.StageJacobians(k)), $"step {k}");
                Assert.True(y1.AsSpan().SequenceEqual(data.StepEndY(k)), $"Y, step {k}");
            }
        }
    }

    /// <summary>
    /// Φ read inside a step is the Jacobian of the state the extension of the step gives there with respect to the start
    /// of the step, up to the accuracy of the partials: the same recurrence, differentiated. Checked on the first step,
    /// where Φ is relative to that start, against the central differences of the extension of the state.
    /// </summary>
    [Theory]
    [InlineData("R1")]
    [InlineData("R2")]
    public void Phi_IsTheJacobianOfTheExtendedState(string name)
    {
        // Arrange
        var referenceCase = _cases[name] with { Duration = TimeSpan.FromHours(1.0) };
        var solution = referenceCase.Propagate(_naifId--, 1e-11, new VariationalOptions(referenceCase.Parameters));
        var segment = solution.Segments.Single();
        var step = segment.Steps[0];
        var dynamics = solution.Dynamics;
        const double theta = 0.6;
        var y = new double[dynamics.ColumnCount * 6];
        dynamics.Evaluate(segment, theta * step.StepSizeSeconds, y, Array.Empty<double>());
        var steps = new[] { 1.0, 1.0, 1.0, 1e-3, 1e-3, 1e-3 };

        // Act: the extension of the state from the start of the step perturbed by ± δ along each axis
        double worst = 0.0;
        for (int c = 0; c < 6; c++)
        {
            var plus = ExtendedStateFrom(solution, segment, c, steps[c], theta);
            var minus = ExtendedStateFrom(solution, segment, c, -steps[c], theta);
            double magnitude = 0.0, difference = 0.0;
            for (int i = 0; i < 6; i++)
            {
                double central = (plus[i] - minus[i]) / 2.0;
                double predicted = y[i * dynamics.ColumnCount + c] * steps[c];
                magnitude += central * central;
                difference += (central - predicted) * (central - predicted);
            }

            worst = System.Math.Max(worst, System.Math.Sqrt(difference / magnitude));
        }

        // Assert
        _output.WriteLine($"{name}: Φ against the central differences of the extended state, {worst:E3} relative");
        // Twice the worst over the three platforms (CI run 49337105053): R1 2.655e-8, R2 1.393e-8, the same on all three
        Assert.True(worst <= (name == "R1" ? 5.4e-8 : 2.8e-8), $"{worst:E3}");
    }

    [Fact]
    public void RestartExtendedCovariance_WithoutConsiderParameter_Throws()
    {
        // Arrange: the covariance, without consider parameter
        var referenceCase = _cases.R1 with { Duration = TimeSpan.FromHours(1.0) };
        var start = CovariancePropagationTests.WithCovariance(referenceCase.InitialState);
        var solution = (referenceCase with { InitialState = start }).Propagate(_naifId--, 1e-11,
            new VariationalOptions(PropagateCovariance: true));

        // Act and assert
        Assert.Throws<InvalidOperationException>(() => solution.RestartExtendedCovariance(start.Epoch.AddMinutes(13.0)));
    }

    [Fact]
    public void TheRestartExtendedCovariance_IsThatOfTheShortenedStep_AndTheReadThatOfTheExtension()
    {
        // Arrange: Cd as a consider parameter, two hours of R2
        var referenceCase = _cases.R2 with { Duration = TimeSpan.FromHours(2.0) };
        var start = CovariancePropagationTests.WithCovariance(referenceCase.InitialState);
        var solution = (referenceCase with { InitialState = start }).Propagate(_naifId--, 1e-11,
            new VariationalOptions(referenceCase.Parameters, PropagateCovariance: true,
                ConsiderParameters: new ConsiderParameters(0.1)));
        var epoch = start.Epoch.AddMinutes(13.37);
        var restartState = solution.RestartStateAt(epoch);

        // Act
        var restart = solution.RestartExtendedCovariance(epoch);
        var read = solution.GetExtendedCovariance(epoch);

        // Assert: the P block of the restart is the covariance of the restart state, bit for bit; the read differs from
        // it, within the error of the integrator
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                Assert.Equal(restartState.Covariance!.Value[i, j], restart[i, j]);
                Assert.Equal(restart[i, j], read[i, j], System.Math.Sqrt(restart[i, i] * restart[j, j]) * 1e-6);
            }
        }

        Assert.NotEqual(restart, read);
    }

    [Fact]
    public void SegmentData_KeepsTheStageJacobiansOfEachStep_InBlocks()
    {
        // Arrange: 40 steps, more than two blocks
        const int length = 13 * 18;
        var data = new VariationalSegmentData(36, false, 1, new double[36], ReadOnlySpan<double>.Empty, null, length);
        var y = new double[36];

        // Act
        for (int k = 0; k < 40; k++)
        {
            data.Append(y, ReadOnlySpan<double>.Empty, Enumerable.Repeat((double)k, length).ToArray());
        }

        // Assert
        Assert.Equal(length, data.StageJacobianLength);
        for (int k = 0; k < 40; k++)
        {
            Assert.All(data.StageJacobians(k).ToArray(), value => Assert.Equal(k, value));
        }

        Assert.Throws<ArgumentException>(() => data.Append(y, ReadOnlySpan<double>.Empty, new double[length - 1]));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new VariationalSegmentData(36, false, 1, new double[36], ReadOnlySpan<double>.Empty, null, -1));
        var none = new VariationalSegmentData(36, false, 1, new double[36], ReadOnlySpan<double>.Empty, null);
        none.Append(y, ReadOnlySpan<double>.Empty);
        Assert.True(none.StageJacobians(0).IsEmpty);
    }

    [Fact]
    public void Extend_ChecksItsArguments()
    {
        // Arrange
        var equations = new VariationalEquations(new VariationalOptions());
        var forces = new List<Propagator.Forces.ForceBase>();
        var context = new Propagator.Forces.ForceEvaluationContext(100.0, 2.2, 1.5);
        var y = new double[36];
        var jacobians = new double[equations.StageJacobianLength];
        var eight = Enumerable.Range(0, 8).Select(_ => new StateVector(Vector3.Zero, Vector3.Zero, _cases.R1.InitialState.Observer,
            _cases.R1.InitialState.Epoch, Frames.Frame.ICRF)).ToArray();

        // Act and assert
        Assert.Throws<ArgumentException>(() => equations.Extend(jacobians, eight.Take(7).ToArray(), forces, context,
            1.0, y, ReadOnlySpan<double>.Empty, y, ReadOnlySpan<double>.Empty));
        Assert.Throws<ArgumentException>(() => equations.Extend(new double[1], eight, forces, context, 1.0, y,
            ReadOnlySpan<double>.Empty, y, ReadOnlySpan<double>.Empty));
        Assert.Throws<ArgumentException>(() => equations.Extend(jacobians, eight, forces, context, 1.0, new double[1],
            ReadOnlySpan<double>.Empty, y, ReadOnlySpan<double>.Empty));
        Assert.Throws<ArgumentNullException>(() => equations.Extend(jacobians, null, forces, context, 1.0, y,
            ReadOnlySpan<double>.Empty, y, ReadOnlySpan<double>.Empty));
        Assert.Throws<ArgumentException>(() => equations.CopyStageJacobians(new double[1]));
        var noisy = new VariationalEquations(new VariationalOptions(ProcessNoise: new RtnProcessNoise(1e-9, 1e-9, 1e-9)));
        Assert.Throws<ArgumentException>(() => noisy.Extend(new double[noisy.StageJacobianLength], eight, forces,
            context, 1.0, y, new double[1], y, new double[21]));
    }

    // Φ, Ψ and P at an epoch, in one array
    private static double[] Read(PropagationSolution solution, TimeSystem.Time epoch)
    {
        return solution.GetStateTransitionMatrix(epoch).ToArray().Cast<double>()
            .Concat(solution.GetParameterSensitivity(epoch).ToArray().Cast<double>())
            .Concat(solution.GetCovariance(epoch).ToArray().Cast<double>()).ToArray();
    }

    // The state of the extension at θ of the first step, from its start perturbed by delta along axis c
    private static double[] ExtendedStateFrom(PropagationSolution solution, PropagationSegment segment, int c,
        double delta, double theta)
    {
        var dynamics = solution.Dynamics;
        var step = segment.Steps[0];
        var stepper = new RK78Stepper(dynamics.Forces) { Context = segment.Context, TimeArgument = dynamics.TimeArgument };
        stepper.Reset(solution.Observer, solution.Frame, segment.BaseEpoch);
        var shift = new Vector3(c == 0 ? delta : 0.0, c == 1 ? delta : 0.0, c == 2 ? delta : 0.0);
        var shiftVelocity = new Vector3(c == 3 ? delta : 0.0, c == 4 ? delta : 0.0, c == 5 ? delta : 0.0);
        var position = step.StartPosition + shift;
        var velocity = step.StartVelocity + shiftVelocity;
        using (Frames.Frame.UseOrientationCache(dynamics.OrientationCacheFrame, dynamics.OrientationCache))
        {
            stepper.Step(position, velocity, segment.BaseEpoch, 0.0, step.StepSizeSeconds, out var endPosition,
                out var endVelocity, out _, out _);
            var startAcceleration = stepper.StartAcceleration;
            var extension = stepper.Extend(position, velocity, endPosition, endVelocity, null, segment.BaseEpoch, 0.0,
                step.StepSizeSeconds);
            var (p, v) = RK78ContinuousExtension.Evaluate(new AcceptedStep(0.0, step.StepSizeSeconds, position, velocity,
                endPosition, endVelocity, startAcceleration, Vector3.Zero), extension, theta);
            return new[] { p.X, p.Y, p.Z, v.X, v.Y, v.Z };
        }
    }

    private static double[] Sigma(int columns)
    {
        var sigma = new double[columns];
        for (int i = 0; i < 3; i++)
        {
            sigma[i] = 100.0;
            sigma[i + 3] = 0.1;
        }

        for (int i = 6; i < columns; i++)
        {
            sigma[i] = 0.1;
        }

        return sigma;
    }

    private static double[] Identity(int columns)
    {
        var y = new double[6 * columns];
        for (int i = 0; i < 6; i++)
        {
            y[i * columns + i] = 1.0;
        }

        return y;
    }

    private static double PositionError(ReadOnlySpan<double> actual, ReadOnlySpan<double> expected, double[] sigma)
    {
        int columns = sigma.Length;
        double worst = 0.0;
        for (int c = 0; c < columns; c++)
        {
            double sum = 0.0;
            for (int i = 0; i < 3; i++)
            {
                double d = (actual[i * columns + c] - expected[i * columns + c]) * sigma[c];
                sum += d * d;
            }

            worst = System.Math.Max(worst, System.Math.Sqrt(sum));
        }

        return worst;
    }

    private static double CovarianceError(ReadOnlySpan<double> actual, ReadOnlySpan<double> expected)
    {
        double worst = 0.0;
        for (int i = 0; i < 6; i++)
        {
            for (int j = i; j < 6; j++)
            {
                double scale = System.Math.Sqrt(expected[VariationalEquations.CovarianceIndex(i, i)] *
                                                expected[VariationalEquations.CovarianceIndex(j, j)]);
                int index = VariationalEquations.CovarianceIndex(i, j);
                worst = System.Math.Max(worst, System.Math.Abs(actual[index] - expected[index]) / scale);
            }
        }

        return worst;
    }

    // The same dynamics from the start of a step, in sub-steps of RK7(8) with the variational equations (M2 of the design)
    private sealed class SubStepReference
    {
        private readonly PropagationDynamics _dynamics;
        private readonly PropagationSegment _segment;
        private readonly RK78Stepper _stepper;
        private readonly VariationalEquations _equations;

        internal SubStepReference(PropagationSolution solution, PropagationSegment segment)
        {
            _dynamics = solution.Dynamics;
            _segment = segment;
            _stepper = new RK78Stepper(_dynamics.Forces)
                { Context = segment.Context, TimeArgument = _dynamics.TimeArgument };
            _stepper.Reset(solution.Observer, solution.Frame, segment.BaseEpoch);
            _equations = new VariationalEquations(_dynamics.Options);
        }

        internal void Run(int k, double[] y0, double[] q0, double tau, double[] y, double[] q)
        {
            var step = _segment.Steps[k];
            var position = step.StartPosition;
            var velocity = step.StartVelocity;
            var yCurrent = (double[])y0.Clone();
            var qCurrent = (double[])q0.Clone();
            var yNext = new double[y0.Length];
            var qNext = new double[q0.Length];
            double h = tau / SubSteps;
            using (Frames.Frame.UseOrientationCache(_dynamics.OrientationCacheFrame, _dynamics.OrientationCache))
            {
                for (int i = 0; i < SubSteps; i++)
                {
                    _stepper.Step(position, velocity, _segment.BaseEpoch, step.CumulativeTime + i * h, h,
                        out var nextPosition, out var nextVelocity, out _, out _);
                    _equations.Step(_stepper.StageStates, _dynamics.Forces, _segment.Context.Value, h, yCurrent,
                        qCurrent, yNext, qNext);
                    position = nextPosition;
                    velocity = nextVelocity;
                    (yCurrent, yNext) = (yNext, yCurrent);
                    (qCurrent, qNext) = (qNext, qCurrent);
                }
            }

            yCurrent.CopyTo(y, 0);
            qCurrent.CopyTo(q, 0);
        }
    }
}
