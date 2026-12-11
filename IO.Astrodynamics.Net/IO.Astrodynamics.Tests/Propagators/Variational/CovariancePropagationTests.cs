// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using IO.Astrodynamics.Tests.Propagators.Variational;
using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Tests.Propagators.Integrators.Forces.Partials;
using MathNet.Numerics.LinearAlgebra;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators.Variational;

/// <summary>
/// The propagated covariance (C2 to C6) in a propagation: the checks of P0, P at any epoch against the Keplerian STM,
/// the RTN process noise, the consider parameters, and the execution error of a maneuver.
/// </summary>
public class CovariancePropagationTests : IClassFixture<PartialsTestCases>, IClassFixture<ReferenceCases>
{
    private readonly PartialsTestCases _cases;
    private readonly ReferenceCases _referenceCases;
    private readonly ITestOutputHelper _output;

    public CovariancePropagationTests(PartialsTestCases cases, ReferenceCases referenceCases, ITestOutputHelper output)
    {
        _cases = cases;
        _referenceCases = referenceCases;
        _output = output;
    }

    private static TimeSystem.Time Start => PartialsTestCases.Epoch;

    private StateVector Leo => PartialsTestCases.State(PartialsTestCases.Leo400, _cases.Earth);

    private CelestialItem[] Bodies => new CelestialItem[] { _cases.Earth, _cases.Moon, _cases.Sun };

    private static VariationalOptions Covariance => new(PropagateCovariance: true);

    [Fact]
    public void WithoutAnInitialCovariance_Throws()
    {
        // Arrange
        var propagator = Propagator(PartialsTestCases.Spacecraft(Leo), Start, Start.AddHours(1.0));

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() =>
            propagator.EnableVariationalEquations(Covariance));

        // Assert
        Assert.Contains("carry none", exception.Message);
    }

    [Fact]
    public void WithAnInitialCovarianceAtAnotherEpoch_Throws()
    {
        // Arrange: the window starts one minute after the epoch of the initial covariance
        var propagator = Propagator(PartialsTestCases.Spacecraft(WithCovariance(Leo)), Start.AddMinutes(1.0),
            Start.AddHours(1.0));

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() =>
            propagator.EnableVariationalEquations(Covariance));

        // Assert
        Assert.Contains("does not carry a covariance from another epoch", exception.Message);
    }

    [Fact]
    public void WithAnInvalidInitialCovariance_Throws()
    {
        // Arrange: an asymmetric P0, a P0 with a negative eigenvalue, and a P0 of the wrong size
        var initial = InitialCovariance(Leo);
        var asymmetric = initial.With(0, 1, initial[0, 1] + 1.0);
        var indefiniteTerms = new double[6, 6];
        for (int i = 0; i < 6; i++)
        {
            indefiniteTerms[i, i] = 1.0;
        }

        indefiniteTerms[0, 1] = 2.0;
        indefiniteTerms[1, 0] = 2.0;
        var indefinite = new IO.Astrodynamics.Math.Matrix(indefiniteTerms);

        // A negative velocity variance, −1e-9 m²/s², within 1e-12 of the trace (m²) but not a covariance (H3 review of
        // #384)
        var negativeVelocityVariance = InitialCovariance(Leo).With(5, 5, -1e-9);

        // Act and assert
        Assert.Contains("symmetric", EnableWith(asymmetric).Message);
        Assert.Contains("positive semi-definite", EnableWith(indefinite).Message);
        Assert.Contains("positive semi-definite", EnableWith(negativeVelocityVariance).Message);
        Assert.Contains("6×6", EnableWith(new IO.Astrodynamics.Math.Matrix(3, 3)).Message);
    }

    [Fact]
    public void ConsiderParameters_NeedTheCovarianceAndTheirColumnOfPsi()
    {
        // Arrange
        var propagator = Propagator(PartialsTestCases.Spacecraft(WithCovariance(Leo)), Start, Start.AddHours(1.0));

        // Act and assert
        var withoutCovariance = Assert.Throws<ArgumentException>(() => propagator.EnableVariationalEquations(
            new VariationalOptions(ForceParameters.DragCoefficient, ConsiderParameters: new ConsiderParameters(0.1))));
        Assert.Contains("PropagateCovariance", withoutCovariance.Message);
        var withoutColumn = Assert.Throws<ArgumentException>(() => propagator.EnableVariationalEquations(
            new VariationalOptions(PropagateCovariance: true, ConsiderParameters: new ConsiderParameters(0.1))));
        Assert.Contains("column of Ψ", withoutColumn.Message);
    }

    [Fact]
    public void AtTheStart_PIsP0()
    {
        // Arrange
        var state = WithCovariance(Leo);
        var solution = Propagate(state, Start.AddHours(1.0), new VariationalOptions(ForceParameters.DragCoefficient,
            new RtnProcessNoise(1e-12, 1e-11, 1e-12), PropagateCovariance: true,
            ConsiderParameters: new ConsiderParameters(0.1)), true);
        var p = new double[36];
        var extended = new double[49];

        // Act
        solution.EvaluateCovariance(Start, p);
        solution.EvaluateExtendedCovariance(Start, extended);

        // Assert: Φ = I, Ψ = 0 and Q = 0 at the start; P0 symmetrized, as the propagation stores it
        var p0 = Symmetrized(state.Covariance.Value);
        Assert.Equal(p0, p);
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                Assert.Equal(p0[6 * i + j], extended[7 * i + j]);
            }

            Assert.Equal(0.0, extended[7 * i + 6]);
        }

        Assert.Equal(0.01, extended[48], 1e-17);
    }

    [Fact]
    public void TwoBody_PMatchesTheCovarianceThroughTheKeplerianStm()
    {
        // Arrange: point-mass Earth, LEO 400 km, at times inside the steps and at the end. The reference is
        // Φ_kep P0 Φ_kepᵀ, with the closed-form Keplerian STM (universal variables, automatic differentiation).
        var state = WithCovariance(Leo);
        var end = Start.AddHours(6.0);
        var solution = PartialsTestCases.Spacecraft(state).PropagateWithVariational(new TimeSystem.Window(Start, end),
            new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, OutputStep = TimeSpan.FromHours(1.0), ThirdBodies = new CelestialItem[] { _cases.Earth } },
            Covariance);
        var p0 = CovarianceAssert.ToMathNet(Symmetrized(state.Covariance.Value), 6);

        foreach (double seconds in new[] { 1234.5, 7200.0, 15000.25, 21600.0 })
        {
            // Act
            var epoch = Start.AddSeconds(seconds);
            var p = new double[36];
            solution.EvaluateCovariance(epoch, p);

            // Assert: far within what the conjunction analysis needs (a covariance within 1 %); measured 4.5e-13 to
            // 1.2e-11 (Linux, .NET 10, 2026-10-14)
            // over the TT seconds to the epoch, the time argument about the Earth (#501)
            var (_, phi) = KeplerianStm.Propagate(_cases.Earth.GM, state.Position, state.Velocity,
                PropagationTimeArgument.Tt.SecondsBetween(Start, epoch));
            var phiKep = CovarianceAssert.ToMathNet(phi, 6);
            var expected = CovarianceAssert.ToArray(phiKep * p0 * phiKep.Transpose());
            double error = StmMeasures.WorstBlockError(p, expected);
            _output.WriteLine($"{seconds} s: P against Φ_kep P0 Φ_kepᵀ {error:E2} (worst 3×3 block)");
            Assert.True(error < 1e-8, $"{seconds} s: {error:E2}");
            CovarianceAssert.SymmetricPositiveSemiDefinite(p, 6, $"P at {seconds} s");
        }
    }

    [Fact]
    public void WithNoiseAndConsiderParameters_EveryCovarianceIsSymmetricPositiveSemiDefinite()
    {
        // Arrange: drag and SRP, Cd and Cr as consider parameters, RTN noise; C6 on P, on the extended covariance and on Q,
        // at the output epochs and inside the steps
        var options = new VariationalOptions(ForceParameters.DragCoefficient | ForceParameters.ReflectivityCoefficient,
            new RtnProcessNoise(1e-12, 1e-11, 1e-12), PropagateCovariance: true,
            ConsiderParameters: new ConsiderParameters(0.1, 0.05));
        var solution = Propagate(WithCovariance(Leo), Start.AddHours(3.0), options, true);
        var noNoise = Propagate(WithCovariance(Leo), Start.AddHours(3.0),
            options with { ProcessNoise = null, ConsiderParameters = null }, true);

        foreach (double minutes in new[] { 17.3, 60.0, 101.7, 180.0 })
        {
            // Act
            var epoch = Start.AddMinutes(minutes);
            var p = new double[36];
            var extended = new double[64];
            var y = new double[48];
            var q = new double[21];
            var bare = new double[36];
            solution.EvaluateCovariance(epoch, p);
            solution.EvaluateExtendedCovariance(epoch, extended);
            solution.EvaluateVariational(epoch, y, q);
            noNoise.EvaluateCovariance(epoch, bare);

            // Assert: the noise and the consider parameters add covariance, Q + Ψc Pp Ψcᵀ
            CovarianceAssert.SymmetricPositiveSemiDefinite(p, 6, $"P at {minutes} min");
            CovarianceAssert.SymmetricPositiveSemiDefinite(extended, 8, $"extended covariance at {minutes} min");
            CovarianceAssert.SymmetricPositiveSemiDefinite(CovarianceAssert.Full(q), 6, $"Q at {minutes} min");
            var added = p.Zip(bare, (a, b) => a - b).ToArray();
            var symmetricAdded = CovarianceAssert.ToArray(
                (CovarianceAssert.ToMathNet(added, 6) + CovarianceAssert.ToMathNet(added, 6).Transpose()) / 2.0);
            double ratio = CovarianceAssert.SmallestCorrelationEigenvalueOverTrace(symmetricAdded, 6);
            _output.WriteLine($"{minutes} min: smallest eigenvalue of the correlation matrix of P − P(no noise, " +
                              $"no consider) {ratio:E2} of its trace");
            Assert.True(ratio >= -1e-12, $"P − P(no noise, no consider) at {minutes} min: {ratio:E2}");
            Assert.True(added[0] + added[7] + added[14] > 0.0);
        }
    }

    [Fact]
    public void WithoutTheCovariance_TheTrajectoryIsBitIdentical_AndThereIsNoCovarianceToRead()
    {
        // Arrange: an initial state carrying a covariance, propagated without the variational equations, with Φ only,
        // and with the covariance
        var state = WithCovariance(Leo);

        // Act
        var plain = Propagate(state, Start.AddHours(1.0), null, true);
        var stmOnly = Propagate(state, Start.AddHours(1.0), new VariationalOptions(), true);
        var covariance = Propagate(state, Start.AddHours(1.0),
            new VariationalOptions(ProcessNoise: new RtnProcessNoise(1e-12, 1e-11, 1e-12), PropagateCovariance: true),
            true);

        // Assert
        var steps = plain.Segments.Single().Steps;
        foreach (var other in new[] { stmOnly, covariance })
        {
            var otherSteps = other.Segments.Single().Steps;
            Assert.Equal(steps.Count, otherSteps.Count);
            for (int k = 0; k < steps.Count; k++)
            {
                Assert.Equal(steps[k].EndPosition, otherSteps[k].EndPosition);
                Assert.Equal(steps[k].EndVelocity, otherSteps[k].EndVelocity);
            }
        }

        Assert.Contains("did not propagate the covariance", Assert.Throws<InvalidOperationException>(() =>
            stmOnly.EvaluateCovariance(Start.AddMinutes(30.0), new double[36])).Message);
        Assert.Contains("did not propagate the covariance", Assert.Throws<InvalidOperationException>(() =>
            plain.EvaluateCovariance(Start.AddMinutes(30.0), new double[36])).Message);
        Assert.Null(plain.RecordGridStates()[3].Covariance);
    }

    [Fact]
    public void EvaluateCovariance_OutsideThePropagationOrWithAWrongBuffer_Throws()
    {
        // Arrange
        var solution = Propagate(WithCovariance(Leo), Start.AddHours(1.0), Covariance, false);

        // Act and assert
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            solution.EvaluateCovariance(Start.AddSeconds(-1.0), new double[36]));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            solution.EvaluateExtendedCovariance(Start.AddHours(1.0).AddSeconds(1.0), new double[36]));
        Assert.Equal("covariance", Assert.Throws<ArgumentException>(() =>
            solution.EvaluateCovariance(Start.AddMinutes(10.0), new double[35])).ParamName);
        // The parameter of the caller, checked before the evaluation (H3 review of lots A to C; "extended", the parameter
        // of CovarianceModel, before)
        Assert.Equal("covariance", Assert.Throws<ArgumentException>(() =>
            solution.EvaluateExtendedCovariance(Start.AddMinutes(10.0), new double[37])).ParamName);
        Assert.Throws<InvalidOperationException>(() =>
            new PropagationSolution().EvaluateCovariance(Start, new double[36]));
        var q = new double[21];
        solution.EvaluateVariational(Start.AddMinutes(10.0), new double[36], q);
        Assert.All(q, value => Assert.Equal(0.0, value));
        Assert.Equal("q", Assert.Throws<ArgumentException>(() =>
            solution.EvaluateVariational(Start.AddMinutes(10.0), new double[36], Array.Empty<double>())).ParamName);
    }

    [Fact]
    public void EvaluateCovariance_InsideAStep_AllocatesNothing()
    {
        // Arrange: an epoch in the middle of a step, where each evaluation costs a shortened step, the forces and the
        // variational equations included. An epoch reaches the end of a step only at the end of the propagation, since
        // Time.AddSeconds puts it on a tick (the nearest since #625, the one before when it truncated); this test used to
        // take the start of step 3, which the tick put inside step 2 (#429)
        var solution = Propagate(WithCovariance(Leo), Start.AddHours(1.0),
            new VariationalOptions(ForceParameters.DragCoefficient, new RtnProcessNoise(1e-12, 1e-11, 1e-12),
                PropagateCovariance: true, ConsiderParameters: new ConsiderParameters(0.1)), true);
        var step = solution.Segments.Single().Steps[3];
        var epoch = Start.AddSeconds(step.CumulativeTime + 0.5 * step.StepSizeSeconds);
        var p = new double[36];
        var extended = new double[49];
        solution.EvaluateCovariance(epoch, p);
        solution.EvaluateExtendedCovariance(epoch, extended);
        long stageJacobians = solution.Dynamics.StageJacobianEvaluations;

        // Act: the least of three runs. The counter of the thread also counts the one-off work of the runtime on it (the
        // first call of a method that allocates nothing counted 1 992 B, the next ones 0); the test failed once, with
        // 1 848 B, 29.8 s into a run of the CI, and passed on its rerun (#429). An allocation at each evaluation shows in
        // every run
        long allocated = long.MaxValue;
        for (int run = 0; run < 3; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            solution.EvaluateCovariance(epoch, p);
            solution.EvaluateExtendedCovariance(epoch, extended);
            allocated = System.Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        // Assert: nothing allocated, and each evaluation ran a shortened step (13 stage Jacobians)
        Assert.Equal(0, allocated);
        Assert.Equal(3 * 2 * 13, solution.Dynamics.StageJacobianEvaluations - stageJacobians);
    }

    [Fact]
    public void LyapunovStepWithRtnNoise_AllocatesNothing()
    {
        // Arrange: a step of the variational equations with the RTN noise, after a first one
        var forces = new List<ForceBase> { new GravitationalAcceleration(_cases.Earth) };
        var equations = new VariationalEquations(new VariationalOptions(ProcessNoise:
            new RtnProcessNoise(1e-12, 1e-11, 1e-12)));
        var context = new ForceEvaluationContext(100.0, 2.2, 1.5);
        var stepper = new RK78Stepper(forces) { Context = context };
        stepper.Reset(_cases.Earth, Frames.Frame.ICRF, Start);
        stepper.Step(Leo.Position, Leo.Velocity, Start, 0.0, 30.0, out _, out _, out _, out _);
        var y0 = VariationalTestDriver.Identity(equations);
        var q0 = new double[21];
        var y1 = new double[36];
        var q1 = new double[21];
        equations.Step(stepper.StageStates, forces, context, 30.0, y0, q0, y1, q1);

        // Act
        long before = GC.GetAllocatedBytesForCurrentThread();
        equations.Step(stepper.StageStates, forces, context, 30.0, y1, q1, y0, q0);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.Equal(0, allocated);
        Assert.True(q0[VariationalEquations.CovarianceIndex(4, 4)] > 0.0);
    }

    [Fact]
    public void AtAManeuver_TheExecutionErrorIsAddedToTheVelocityBlock()
    {
        // Arrange: the maneuver case, with the covariance and without process noise, so that Q before the burn is zero
        // and the jump is the execution error alone
        var options = new VariationalOptions(PropagateCovariance: true);
        var execution = new ManeuverExecutionError { ResolutionSigma = 0.05, ShutoffSigma = 0.01, AutopilotSigma = 0.02, PointingSigma = 0.005 };
        var (spacecraft, maneuver) = ManeuverCase(execution);

        // Act
        var solution = spacecraft.PropagateWithVariational(new TimeSystem.Window(Start, Start.AddHours(2.0)),
            new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 }, OutputStep = TimeSpan.FromSeconds(600.0), ThirdBodies = new CelestialItem[] { _cases.Earth } },
            options);

        // Assert: P(after) − P(before) = B L_e Bᵀ at the burn (C5), L_e of the executed ΔV
        Assert.Equal(2, solution.Segments.Count);
        var before = solution.Segments[0];
        var after = solution.Segments[1];
        var expected = new double[9];
        execution.Covariance(maneuver.DeltaV, expected);
        Assert.Equal(expected, after.Variational.EntryManeuver.Value.ExecutionCovariance);
        Assert.True(maneuver.DeltaV.Magnitude() > 100.0);

        double te = solution.TimeArgument.OnEpochGrid(before.BaseEpoch, after.BaseEpoch, before.Steps[^1].CumulativeTime,
            before.DurationSeconds);
        var pBefore = new double[36];
        var pAfter = new double[36];
        solution.Dynamics.EvaluateCovariance(before, te, pBefore, false);
        solution.EvaluateCovariance(after.BaseEpoch, pAfter);
        var jump = new double[9];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                if (i < 3 || j < 3)
                {
                    Assert.Equal(pBefore[6 * i + j], pAfter[6 * i + j]);
                }
                else
                {
                    jump[3 * (i - 3) + j - 3] = pAfter[6 * i + j] - pBefore[6 * i + j];
                }
            }
        }

        double error = CovarianceAssert.RelativeError(jump, expected);
        _output.WriteLine($"jump of P at the burn against L_e: {error:E2}");
        Assert.True(error < 1e-12, $"{error:E2}");
    }

    [Fact]
    public void AfterAManeuver_TheExecutionErrorPropagatesThroughPhi()
    {
        // Arrange: the same propagation with and without the execution error; the trajectories are the same, and the
        // covariances differ by Φ(t, te) B L_e Bᵀ Φ(t, te)ᵀ, with Φ(t, te) the Φ of the second segment
        var options = new VariationalOptions(ProcessNoise: new RtnProcessNoise(1e-12, 1e-11, 1e-12),
            PropagateCovariance: true);
        var execution = new ManeuverExecutionError { ResolutionSigma = 0.05, ShutoffSigma = 0.01, AutopilotSigma = 0.02, PointingSigma = 0.005 };
        var window = new TimeSystem.Window(Start, Start.AddHours(2.0));
        var (withError, maneuver) = ManeuverCase(execution);
        var solution = withError.PropagateWithVariational(window,
            new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 }, OutputStep = TimeSpan.FromSeconds(600.0), ThirdBodies = new CelestialItem[] { _cases.Earth } },
            options);
        var (withoutError, _) = ManeuverCase(null, -1963);
        var reference = withoutError.PropagateWithVariational(window,
            new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 }, OutputStep = TimeSpan.FromSeconds(600.0), ThirdBodies = new CelestialItem[] { _cases.Earth } },
            options);
        var after = solution.Segments[1];
        Assert.Equal(after.Steps[^1].EndPosition, reference.Segments[1].Steps[^1].EndPosition);
        var executionCovariance = new double[9];
        execution.Covariance(maneuver.DeltaV, executionCovariance);

        // Act
        var p = new double[36];
        var pReference = new double[36];
        solution.Dynamics.EvaluateCovariance(after, after.DurationSeconds, p, false);
        reference.Dynamics.EvaluateCovariance(reference.Segments[1], reference.Segments[1].DurationSeconds, pReference, false);

        // Assert
        var phiSegment = after.Variational.StepEndY(after.Variational.StepCount - 1).ToArray();
        var phi = CovarianceAssert.ToMathNet(phiSegment, 6);
        var jump = Matrix<double>.Build.Dense(6, 6);
        jump.SetSubMatrix(3, 3, CovarianceAssert.ToMathNet(executionCovariance, 3));
        var expected = CovarianceAssert.ToArray(phi * jump * phi.Transpose());
        var difference = p.Zip(pReference, (a, b) => a - b).ToArray();
        double error = StmMeasures.WorstBlockError(difference, expected);
        _output.WriteLine($"propagated execution error against Φ_seg B L_e Bᵀ Φ_segᵀ: {error:E2} (worst 3×3 block)");
        // The composition across segments of A5, 1e-10 (specification); measured 1.7e-16 (2026-10-14)
        Assert.True(error < 1e-10, $"{error:E2}");
        CovarianceAssert.SymmetricPositiveSemiDefinite(p, 6, "P after the burn");
    }

    [Fact]
    public void WithoutACarriedCovariance_TheExecutionErrorIsRecordedButNotApplied()
    {
        // Arrange: Φ only, so no Q is carried
        var (spacecraft, maneuver) = ManeuverCase(new ManeuverExecutionError { ResolutionSigma = 0.05, ShutoffSigma = 0.01, AutopilotSigma = 0.02, PointingSigma = 0.005 });

        // Act
        var solution = spacecraft.PropagateWithVariational(new TimeSystem.Window(Start, Start.AddHours(2.0)),
            new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 }, OutputStep = TimeSpan.FromSeconds(600.0), ThirdBodies = new CelestialItem[] { _cases.Earth } },
            new VariationalOptions());

        // Assert
        var after = solution.Segments[1].Variational;
        Assert.Empty(after.EntryQ);
        Assert.NotNull(after.EntryManeuver.Value.ExecutionCovariance);
        Assert.Equal(maneuver.DeltaV, after.EntryManeuver.Value.DeltaV);
    }

    [Fact]
    public void AtTheEndOfAWindowThatStopsOneTickShort_TheEvaluationsReadTheValuesAtTheEnd()
    {
        // Arrange: about the Earth the propagation integrates the TT length of its window and ends there (#501); the
        // TDB label of the end of a UTC window maps to that length plus the sub-tick residuals of the labels of its start
        // and of its end, so its last step ends before the label of its end when the start label falls further below
        // its instant. The residual of a label follows the fraction of a tick of TDB − UTC, which turns in about 20 min:
        // the start the second, among 2 000 from 12:00 TDB, whose label falls furthest below it, the end the first second
        // from 21 600.3 s later whose label falls less; the evaluations used to throw past the last step (H3 review of
        // lots A to C, where Time.AddSeconds left a TDB window one tick short)
        double Residual(TimeSystem.Time utc) => PropagationTimeArgument.Tt.SecondsBetween(utc.ToTdb(), utc);
        var start = Enumerable.Range(0, 2000).Select(k => Start.ToUtc().AddSeconds(k)).MaxBy(Residual);
        var end = Enumerable.Range(0, 2000).Select(k => start.AddSeconds(21600.3 + k))
            .First(e => Residual(e) < Residual(start));

        var window = new TimeSystem.Window(start, end);
        var state = Leo;
        var solution = PartialsTestCases.Spacecraft(WithCovariance(new StateVector(state.Position, state.Velocity,
                state.Observer, start.ToTdb(), state.Frame)))
            .PropagateWithVariational(window,
                new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-9, RelativeTolerance = 1e-9 }, OutputStep = TimeSpan.FromSeconds(600.0), ThirdBodies = Bodies, AtmosphericDrag = true, SolarRadiationPressure = true },
                new VariationalOptions(ForceParameters.DragCoefficient, new RtnProcessNoise(1e-12, 1e-11, 1e-12), PropagateCovariance: true, ConsiderParameters: new ConsiderParameters(0.1)));
        var endLabel = window.EndDate.ToTdb();

        // Act and assert: the end label is past the last step, by less than a tick, and reads the values at the end of
        // the window bit for bit, as the end tag does; beyond that tick, the epoch is outside the propagation
        double past = PropagationTimeArgument.Tt.SecondsBetween(solution.Segments[0].BaseEpoch, endLabel) -
                      WindowEndAssert.IntegratedSeconds(solution);
        _output.WriteLine($"end label {past:E3} s past the last step");
        Assert.InRange(past, double.Epsilon, 1e-7);
        Assert.InRange(WindowEndAssert.IntegratedSeconds(solution) - WindowEndAssert.LengthOf(window, solution), -1e-9,
            1e-9);
        AssertTheSameValuesAt(solution, endLabel, window.EndDate, 7);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            solution.EvaluateCovariance(endLabel.AddSeconds(1e-6), new double[36]));
    }

    [Fact]
    public void AtTheEndOfATdbWindow_AboutTheMoon_TheEvaluationsReadTheValuesAtTheEnd()
    {
        // Arrange: about any other body the time argument is TDB (#501). A window of 21 600.3 s stopped one tick (100 ns)
        // before its end while Time.AddSeconds truncated to the tick, and the evaluations threw there (H3 review of lots
        // A to C); since it takes the nearest tick (#625) the last step ends at the window end, and the tick of
        // allowance past it reads the values at the end. A 100 km lunar orbit, the Earth and the Sun as third bodies
        var moon = _cases.Moon;
        var orbit = new KeplerianElements(1837400.0, 0.001, 0.5, 0.2, 0.3, 0.0, moon, Start, Frames.Frame.ICRF)
            .ToStateVector();
        var window = new TimeSystem.Window(Start, Start.AddSeconds(21600.3));
        var solution = PartialsTestCases.Spacecraft(WithCovariance(orbit)).PropagateWithVariational(window,
            new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-9, RelativeTolerance = 1e-9 }, OutputStep = TimeSpan.FromSeconds(600.0), ThirdBodies = new CelestialItem[] { moon, _cases.Earth, _cases.Sun } },
            new VariationalOptions(ForceParameters.None, new RtnProcessNoise(1e-12, 1e-11, 1e-12), PropagateCovariance: true));
        var last = solution.Segments[^1];
        var tickPast = window.EndDate.AddTicks(1);

        // Act and assert: the last step ends at the window end; a tick past it reads its values bit for bit; beyond that
        // tick, the epoch is outside the propagation
        Assert.Same(PropagationTimeArgument.Tdb, solution.TimeArgument);
        Assert.Equal(last.DurationSeconds, (window.EndDate - last.BaseEpoch).TotalSeconds);
        AssertTheSameValuesAt(solution, tickPast, window.EndDate, 6);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            solution.EvaluateCovariance(window.EndDate.AddSeconds(1e-6), new double[36]));
    }

    // P, the extended covariance of m parameters and Y, Q of the solution read at two epochs: the same doubles
    private static void AssertTheSameValuesAt(PropagationSolution solution, TimeSystem.Time epoch,
        TimeSystem.Time other, int extended)
    {
        var at = new double[36];
        var atOther = new double[36];
        var extendedAt = new double[extended * extended];
        var extendedAtOther = new double[extended * extended];
        var y = new double[6 * solution.Dynamics.ColumnCount];
        var yOther = new double[y.Length];
        var q = new double[21];
        var qOther = new double[21];
        solution.EvaluateCovariance(epoch, at);
        solution.EvaluateCovariance(other, atOther);
        solution.EvaluateExtendedCovariance(epoch, extendedAt);
        solution.EvaluateExtendedCovariance(other, extendedAtOther);
        solution.EvaluateVariational(epoch, y, q);
        solution.EvaluateVariational(other, yOther, qOther);
        Assert.Equal(atOther, at);
        Assert.Equal(extendedAtOther, extendedAt);
        Assert.Equal(yOther, y);
        Assert.Equal(qOther, q);
    }

    [Fact]
    public void ABufferOfTheWrongLength_IsRejectedBeforeTheEvaluation()
    {
        // Arrange: an epoch inside a step, where an evaluation costs a shortened step
        var solution = Propagate(WithCovariance(Leo), Start.AddHours(1.0), new VariationalOptions(
            ForceParameters.DragCoefficient, PropagateCovariance: true,
            ConsiderParameters: new ConsiderParameters(0.1)), true);
        var epoch = Start.AddSeconds(1234.567);
        long evaluations = solution.Dynamics.StageJacobianEvaluations;

        // Act
        var covariance = Assert.Throws<ArgumentException>(() => solution.EvaluateCovariance(epoch, new double[49]));
        var extended = Assert.Throws<ArgumentException>(() =>
            solution.EvaluateExtendedCovariance(epoch, new double[36]));

        // Assert: no stage Jacobian was evaluated
        Assert.Contains("36 values (6×6)", covariance.Message);
        Assert.Contains("49 values (7×7)", extended.Message);
        Assert.Equal(evaluations, solution.Dynamics.StageJacobianEvaluations);
    }

    [Theory]
    [Trait("Category", "Validation")]
    [InlineData("J2000")]
    [InlineData("ECLIPJ2000")]
    public void EclipsingLeoWithAManeuver_PsiCrNeedsATighterToleranceOrTheStepControl(string frameName)
    {
        // Arrange: LEO 400 × 1000 km from apogee, in the Earth's shadow at the start, apogee raised at the first perigee
        // (0.82 h), drag and SRP, Cd and Cr, 6 h. The integration error of Ψ, which the step control on the state does
        // not see (A2), against the same propagation at 1e-12 with Φ and Ψ in the step control (H3 review of lots A to
        // C): it comes from the shadow crossings of SRP, and depends on where the steps fall, hence the two frames of the
        // same physics
        var parameters = ForceParameters.DragCoefficient | ForceParameters.ReflectivityCoefficient;
        var frame = frameName == "J2000" ? Frames.Frame.ICRF : Frames.Frame.ECLIPJ2000;

        // Act
        var expected = EclipsingCase(-1963, frame, 1e-12, new VariationalOptions(parameters, IncludeInStepControl: true));
        var y = EclipsingCase(-1964, frame, 1e-12, new VariationalOptions(parameters));
        var tighter = EclipsingCase(-1965, frame, 1e-14, new VariationalOptions(parameters));

        // Assert, at 5.123 h: Φ 7.8e-9 / 2.1e-8 and Ψ_Cd 2.8e-7 / 7.6e-7 at 1e-12, J2000 / ECLIPJ2000 (Linux, .NET 10,
        // 2026-10-21, with the density gradient of #420; below 3.1e-8 and 3.4e-7 on 2026-10-14)
        var atEpoch = Start.AddHours(5.123);
        double phi = ColumnsError(Y(y, atEpoch), Y(expected, atEpoch), 0, 6, 0, 6);
        double psiCd = ColumnsError(Y(y, atEpoch), Y(expected, atEpoch), 6, 7, 0, 6);
        Assert.True(phi < 1e-7, $"Φ {phi:E2}");
        Assert.True(psiCd < 1e-6, $"Ψ_Cd {psiCd:E2}");

        // Assert, over the arc (every 0.05 h): the error of Ψ_Cr relative to the largest Ψ_Cr of the arc, in position and
        // in velocity; relative to the local Ψ_Cr it is larger just after the first shadow exit, where Ψ_Cr is below a
        // millimetre (decision of S. Guillet, H3 review of step 8). Measured at 1e-12, J2000 / ECLIPJ2000: 6.0e-5 / 1.0e-3
        // in position, 7.6e-5 / 1.9e-3 in velocity; at 1e-14, the remedy of A2: 1.5e-5 / 5.2e-6 and 2.6e-5 / 9.3e-6
        // (Linux, .NET 10, 2026-10-15). At 1e-12 Ψ_Cr is above the 1e-4 of F1 in one frame, so it is bounded by a record;
        // at 1e-14 it is held to the 1e-4 of F1. Since #411 and #409 the record is twice the worst of five starts moved by
        // −2e-9 to 2e-9 m along x in both frames, 5.6e-5 to 3.7e-3 at 1e-12 (1.6e-6 to 3.2e-5 at 1e-14), rounded up at the
        // second significant digit (decision (b) of S. Guillet, 2026-10-20). With the TT time argument of #501, J2000 /
        // ECLIPJ2000: 9.6e-4 / 1.3e-3 in position and 1.7e-3 / 2.3e-3 in velocity at 1e-12, 1.4e-5 / 5.8e-6 and 2.5e-5 /
        // 1.0e-5 at 1e-14 (Linux, 2026-11-01). With the nearest tick of #625 (Linux CI job 130260609740, 2026-11-11):
        // 9.6e-4 / 2.0e-3 in position and 1.7e-3 / 3.7e-3 in velocity at 1e-12, 1.25e-5 / 1.43e-6 and 2.25e-5 / 2.50e-6 at
        // 1e-14, below the record (7.4e-3) and F1; at 5.123 h Φ 1.96e-8 / 6.95e-9 and Ψ_Cd 2.20e-7 / 2.68e-7
        var epochs = Enumerable.Range(1, 120).Select(i => Start.AddHours(0.05 * i)).ToArray();
        var psiCr = PsiCrArcError(y, expected, epochs);
        var tighterPsiCr = PsiCrArcError(tighter, expected, epochs);
        _output.WriteLine($"{frameName}, 5.123 h, 1e-12: Φ {phi:E2}, Ψ_Cd {psiCd:E2}; over the arc, Ψ_Cr relative to its " +
                          $"largest value: 1e-12 position {psiCr.Position:E2}, velocity {psiCr.Velocity:E2}; 1e-14 " +
                          $"position {tighterPsiCr.Position:E2}, velocity {tighterPsiCr.Velocity:E2}");
        Assert.True(System.Math.Max(psiCr.Position, psiCr.Velocity) < 7.4e-3, $"Ψ_Cr at 1e-12 {psiCr}");
        Assert.True(System.Math.Max(tighterPsiCr.Position, tighterPsiCr.Velocity) < 1e-4, $"Ψ_Cr at 1e-14 {tighterPsiCr}");

        // Assert, over the arc, relative to the local Ψ_Cr: with Φ and Ψ in the step control, Ψ_Cr at 1e-12 against the
        // same at 1e-13 holds the 1e-4 of F1 everywhere, the first shadow exit included, which a tighter tolerance alone
        // does not (1.6e-4 at 1e-14 in J2000 at 4.45 h, relative to the local Ψ_Cr of 0.28 m; decision of S. Guillet,
        // 2026-10-15). Measured 7.1e-8 (J2000) and 3.4e-8 (ECLIPJ2000) with the density gradient of #420 (Linux, .NET 10,
        // 2026-10-21; 9.6e-8 and 7.1e-8, at 0.35 h, on 2026-10-15; 7.6e-8 and 3.4e-8 with the derivative of the shadow
        // function, #423, 2026-10-22). The reference at 1e-14 with the step control stopped in the penumbra when this test
        // was written (100 rejections at 328 s), hence 1e-13; it completes since #421 and #423 (1 064 steps in J2000).
        // 1.5e-8 and 2.7e-8 with the TT time argument of #501 (Linux, 2026-11-01), 3.2e-8 and 6.5e-9 with the nearest
        // tick of #625 (Linux CI job 130260609740, 2026-11-11)
        var reference = EclipsingCase(-1966, frame, 1e-13, new VariationalOptions(parameters, IncludeInStepControl: true));
        double controlled = 0.0;
        foreach (var epoch in epochs)
        {
            var e = Y(reference, epoch);
            if (e[7] == 0.0 && e[15] == 0.0 && e[23] == 0.0)
            {
                continue; // in the shadow since the start: Ψ_Cr is zero
            }

            var a = Y(expected, epoch);
            controlled = System.Math.Max(controlled,
                System.Math.Max(ColumnsError(a, e, 7, 8, 0, 3), ColumnsError(a, e, 7, 8, 3, 6)));
        }

        _output.WriteLine($"{frameName}, step control at 1e-12 against 1e-13, Ψ_Cr relative to the local value: {controlled:E2}");
        Assert.True(controlled < 1e-4, $"Ψ_Cr with the step control {controlled:E2}");
    }

    // The worst error of the Ψ_Cr column over the epochs, position and velocity rows apart, relative to the largest norm
    // of the expected column over the epochs
    private static (double Position, double Velocity) PsiCrArcError(PropagationSolution actual,
        PropagationSolution expected, TimeSystem.Time[] epochs)
    {
        var e = epochs.Select(t => Y(expected, t)).ToArray();
        var a = epochs.Select(t => Y(actual, t)).ToArray();
        double Worst(int r0)
        {
            double largest = 0.0;
            double worst = 0.0;
            for (int k = 0; k < epochs.Length; k++)
            {
                double norm = 0.0;
                double difference = 0.0;
                for (int i = r0; i < r0 + 3; i++)
                {
                    norm += e[k][8 * i + 7] * e[k][8 * i + 7];
                    difference += (a[k][8 * i + 7] - e[k][8 * i + 7]) * (a[k][8 * i + 7] - e[k][8 * i + 7]);
                }

                largest = System.Math.Max(largest, System.Math.Sqrt(norm));
                worst = System.Math.Max(worst, System.Math.Sqrt(difference));
            }

            return worst / largest;
        }

        return (Worst(0), Worst(3));
    }

    // Y at an epoch, 6 × 8, in the frame of the propagation
    private static double[] Y(PropagationSolution solution, TimeSystem.Time epoch)
    {
        var y = new double[48];
        solution.EvaluateVariational(epoch, y, Array.Empty<double>());
        return y;
    }

    // The eclipsing case of the reference cases, in the frame of propagation
    private PropagationSolution EclipsingCase(int naifId, Frames.Frame frame, double tolerance, VariationalOptions options)
    {
        var eclipsing = _referenceCases.Eclipsing;
        var orbit = (StateVector)eclipsing.InitialState.ToFrame(frame);
        var spacecraft = _referenceCases.EclipsingSpacecraft(naifId, orbit);
        var solution = spacecraft.PropagateWithVariational(new TimeSystem.Window(Start, Start.Add(eclipsing.Duration)),
            new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = tolerance, RelativeTolerance = tolerance }, OutputStep = TimeSpan.FromSeconds(600.0), ThirdBodies = eclipsing.Bodies, AtmosphericDrag = true, SolarRadiationPressure = true },
            options);
        Assert.Equal(2, solution.Segments.Count);
        return solution;
    }

    // Relative Frobenius error of columns [c0, c1) over rows [r0, r1) of two 6 × 8 matrices
    private static double ColumnsError(double[] actual, double[] expected, int c0, int c1, int r0, int r1)
    {
        double difference = 0.0;
        double norm = 0.0;
        for (int i = r0; i < r1; i++)
        {
            for (int c = c0; c < c1; c++)
            {
                double e = expected[8 * i + c];
                difference += (actual[8 * i + c] - e) * (actual[8 * i + c] - e);
                norm += e * e;
            }
        }

        return System.Math.Sqrt(difference / norm);
    }

    // 400 × 1000 km LEO from apogee, apogee raised at the first perigee, with a covariance on the initial state
    private (Spacecraft Spacecraft, ImpulseManeuver Maneuver) ManeuverCase(ManeuverExecutionError execution,
        int naifId = -1962)
    {
        var orbit = WithCovariance(new StateVector(new Vector3(-7378137.0, 0.0, 0.0), new Vector3(0.0, -5509.9, -4623.4),
            _cases.Earth, Start, Frames.Frame.ICRF));
        var spacecraft = new Spacecraft(naifId, "COV", 1000.0, orbit, 3000.0, new Clock("cov", 65536));
        var tank = new FuelTank("covtank", 1000.0, 1000.0, "model", "sn1");
        var engine = new Engine("covengine", 300.0, 10.0, tank, "model", "sn1");
        spacecraft.AddFuelTank(tank);
        spacecraft.AddEngine(engine);
        var maneuver = new ApogeeHeightManeuver(8378137.0, engine, Start, TimeSpan.Zero, _cases.Earth)
        {
            ExecutionError = execution
        };
        spacecraft.SetManeuvers(maneuver);
        return (spacecraft, maneuver);
    }

    private InvalidOperationException EnableWith(IO.Astrodynamics.Math.Matrix covariance)
    {
        var state = new StateVector(Leo.Position, Leo.Velocity, _cases.Earth, Start, Frames.Frame.ICRF, covariance);
        var propagator = Propagator(PartialsTestCases.Spacecraft(state), Start, Start.AddHours(1.0));
        return Assert.Throws<InvalidOperationException>(() => propagator.EnableVariationalEquations(Covariance));
    }

    private CentralBodyPropagator Propagator(Spacecraft spacecraft, TimeSystem.Time start, TimeSystem.Time end)
    {
        return new CentralBodyPropagator(new TimeSystem.Window(start, end), spacecraft, new PropagationOptions { Integrator = RK78IntegratorOptions.Default, OutputStep = TimeSpan.FromSeconds(600.0), ThirdBodies = Bodies, CovariancePropagation = CovariancePropagationOptions.None });
    }

    private PropagationSolution Propagate(StateVector state, TimeSystem.Time end, VariationalOptions options,
        bool dragAndSrp)
    {
        return PartialsTestCases.Spacecraft(state).PropagateWithVariational(new TimeSystem.Window(Start, end),
            new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-9, RelativeTolerance = 1e-9 }, OutputStep = TimeSpan.FromSeconds(600.0), ThirdBodies = Bodies, AtmosphericDrag = dragAndSrp, SolarRadiationPressure = dragAndSrp },
            options);
    }

    /// <summary>
    /// The state with a covariance given in RTN: 50, 200 and 30 m, 0.2, 0.05 and 0.03 m/s, the radial position and
    /// transverse velocity correlated at −0.5 and the transverse position and radial velocity at −0.9.
    /// </summary>
    internal static StateVector WithCovariance(StateVector state)
    {
        return new StateVector(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame,
            InitialCovariance(state));
    }

    private static IO.Astrodynamics.Math.Matrix InitialCovariance(StateVector state)
    {
        double[] sigma = { 50.0, 200.0, 30.0, 0.2, 0.05, 0.03 };
        var rtnTerms = new double[6, 6];
        for (int i = 0; i < 6; i++)
        {
            rtnTerms[i, i] = sigma[i] * sigma[i];
        }

        rtnTerms[0, 4] = -0.5 * sigma[0] * sigma[4];
        rtnTerms[4, 0] = -0.5 * sigma[0] * sigma[4];
        rtnTerms[1, 3] = -0.9 * sigma[1] * sigma[3];
        rtnTerms[3, 1] = -0.9 * sigma[1] * sigma[3];
        var rtn = new IO.Astrodynamics.Math.Matrix(rtnTerms);
        return state.RotateCovarianceFromRtn(rtn);
    }

    private static double[] Symmetrized(IO.Astrodynamics.Math.Matrix matrix)
    {
        var result = new double[36];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                result[6 * i + j] = 0.5 * (matrix.Get(i, j) + matrix.Get(j, i));
            }
        }

        return result;
    }
}
