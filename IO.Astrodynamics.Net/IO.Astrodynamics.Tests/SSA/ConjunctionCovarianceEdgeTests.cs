// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.Tests.Propagators.Variational;
using Xunit;
using Xunit.Abstractions;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.TimeSystem;
using Matrix = IO.Astrodynamics.Math.Matrix;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The edges of the propagated covariance in the conjunction analysis (step 10): the checks of the initial cross
/// covariance, an initial covariance remediated by the analysis or beforehand (#405), the last propagation kept by a spacecraft in RK7(8) only, another inertial frame of the propagation, a last encounter past the propagation, the index of a
/// propagation with maneuvers, and the names of the force model of the CDM.
/// </summary>
public class ConjunctionCovarianceEdgeTests : IClassFixture<ConjunctionCovarianceCase>, IClassFixture<ReferenceCases>
{
    private static readonly CovariancePropagationOptions Covariance = new() { Mode = CovariancePropagationMode.Covariance };

    // Twice the worst of TemeInitialCovariance_EqualsItsIcrfTwin, the covariance held in RTN from a TEME state against its
    // ICRF twin (relative Frobenius norm), over Linux x64, Windows and macOS arm64 (CI run 43591654097, 2026-11-14), rounded up at the second
    // significant digit: 3.09e-16, 3.09e-16 and 3.09e-16
    private const double HeldInRtnRelative = 6.2e-16;

    // Twice the worst of TemeInitialCovarianceThePropagationRejects_IsRotatedThenRemediated, the covariance at TCA from a TEME
    // P0 rotated then remediated against the independent clipping of its ICRF twin propagated in covariance mode (relative
    // Frobenius norm), over Linux x64, Windows and macOS arm64 (CI run 43591654097, 2026-11-14), rounded up at the second
    // significant digit: 1.80e-16, 1.68e-16 and 1.87e-16
    private const double RotatedThenRemediatedRelative = 3.8e-16;

    private readonly ConjunctionCovarianceCase _case;
    private readonly ReferenceCases _cases;
    private readonly ITestOutputHelper _output;

    public ConjunctionCovarianceEdgeTests(ConjunctionCovarianceCase @case, ReferenceCases cases, ITestOutputHelper output)
    {
        _case = @case;
        _cases = cases;
        _output = output;
    }

    [Fact]
    public void InitialCrossCovariance_IsChecked()
    {
        // Arrange: a covariance model with Cd as a consider parameter, and a propagator without the covariance
        var model = new CovarianceModel(Enumerable.Range(0, 36).Select(i => i % 7 == 0 ? 1.0 : 0.0).ToArray(),
            new VariationalOptions(ForceParameters.DragCoefficient, PropagateCovariance: true,
                ConsiderParameters: new ConsiderParameters(0.1)));
        var propagator = new CentralBodyPropagator(ConjunctionCovarianceCase.PropagationWindow, ConjunctionCovarianceCase.NewSpacecraft(-6901, _case.ProtectedStart), new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10 }, ThirdBodies = new CelestialItem[] { _case.Earth }, CovariancePropagation = CovariancePropagationOptions.None });

        // Act, assert: 6 × 1 values, finite; a propagator without the covariance has no consider covariance to set
        Assert.Throws<ArgumentException>(() => model.SetInitialCrossCovariance(new double[5]));
        Assert.Throws<ArgumentException>(() => model.SetInitialCrossCovariance(new[] { 0.0, 0.0, double.NaN, 0.0, 0.0, 0.0 }));
        model.SetInitialCrossCovariance(new double[6]);
        Assert.Throws<InvalidOperationException>(() => propagator.SetInitialCrossCovariance(new double[6]));
    }

    [Fact]
    public void Analyze_InitialCovarianceThePropagationRejects_IsRemediatedThenPropagated()
    {
        // Arrange: the protected object with a T–Ṙ correlation of −1.0001, as from rounded values: not positive
        // semi-definite, rejected by a propagation of the covariance
        var rejected = WithTrCorrelation(_case.ProtectedStart, -1.0001, 1.0);
        Assert.NotNull(PropagatorBase.InitialCovarianceRejection(rejected.Covariance.Value, out _));
        var protectedCraft = ConjunctionCovarianceCase.NewSpacecraft(-6961, rejected);
        var secondaryCraft = ConjunctionCovarianceCase.NewSpacecraft(-6962, _case.SecondaryStart);
        _case.Propagate(protectedCraft);
        _case.Propagate(secondaryCraft);

        // The reference: P0 remediated independently (eigenvalue clipping of the correlation matrix, Hall et al. 2017),
        // propagated with the covariance from the start
        var remediated = ClipCorrelation(rejected.Covariance.Value);
        var reference = ConjunctionCovarianceCase.NewSpacecraft(-6963, new StateVector(rejected.Position, rejected.Velocity,
            rejected.Observer, rejected.Epoch, rejected.Frame, remediated));
        var referenceSolution = _case.Propagate(reference, Covariance);

        // Act
        var encounter = ConjunctionAssessment.Analyze(protectedCraft, secondaryCraft,
            ConjunctionCovarianceCase.AnalysisWindow);

        // Assert: no exception; the covariance of the protected object propagated from the remediated P0, and
        // CovarianceRemediated raised (decision of S. Guillet, 2026-10-18, H3 review of step 10, N2)
        Assert.Equal(CovarianceSource.Propagated, encounter.EncounterState.ProtectedCovariance.Source);
        Assert.True(encounter.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.CovarianceRemediated));
        Assert.True(encounter.ProtectedCovariance.InitialCovarianceRemediated);
        Assert.False(encounter.SecondaryCovariance.InitialCovarianceRemediated);
        var expected = referenceSolution.GetCovariance(encounter.EncounterState.Epoch);
        var actual = encounter.ProtectedCovariance.CovarianceInertial.Value;
        double difference = 0.0, norm = 0.0;
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                difference += (actual.Get(i, j) - expected.Get(i, j)) * (actual.Get(i, j) - expected.Get(i, j));
                norm += expected.Get(i, j) * expected.Get(i, j);
            }
        }

        Assert.True(System.Math.Sqrt(difference / norm) < 1e-10, $"{System.Math.Sqrt(difference / norm):E2}");
    }

    [Fact]
    public void Analyze_StateRemediatedByWithRemediatedCovariance_GivesTheCovarianceTheAnalysisRemediates()
    {
        // Arrange: the same indefinite P0, remediated inside the analysis for one pair, by
        // StateVector.WithRemediatedCovariance beforehand for the other (#405)
        var rejected = WithTrCorrelation(_case.ProtectedStart, -1.0001, 1.0);
        var remediation = rejected.WithRemediatedCovariance();
        Assert.True(remediation.Remediated);
        var inside = ConjunctionCovarianceCase.NewSpacecraft(-6971, rejected);
        var beforehand = ConjunctionCovarianceCase.NewSpacecraft(-6972, remediation.State);
        var secondary = ConjunctionCovarianceCase.NewSpacecraft(-6973, _case.SecondaryStart);
        _case.Propagate(inside);
        _case.Propagate(beforehand);
        _case.Propagate(secondary);

        // Act
        var remediatedInside = ConjunctionAssessment.Analyze(inside, secondary,
            ConjunctionCovarianceCase.AnalysisWindow);
        var remediatedBeforehand = ConjunctionAssessment.Analyze(beforehand, secondary,
            ConjunctionCovarianceCase.AnalysisWindow);

        // Assert: one implementation, the same covariance at TCA bit for bit; the flag raised by the analysis only, the
        // covariance it was given being valid in the second case
        LabelAssert.Equal(remediatedInside.EncounterState.Epoch, remediatedBeforehand.EncounterState.Epoch);
        Assert.Equal(remediatedInside.ProtectedCovariance.CovarianceInertial.Value.ToArray(),
            remediatedBeforehand.ProtectedCovariance.CovarianceInertial.Value.ToArray());
        Assert.True(remediatedInside.ProtectedCovariance.InitialCovarianceRemediated);
        Assert.False(remediatedBeforehand.ProtectedCovariance.InitialCovarianceRemediated);
        Assert.False(remediatedBeforehand.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.CovarianceRemediated));
    }

    [Fact]
    public void Analyze_InitialCovarianceThatRoundingDoesNotExplain_IsHeldInRtn()
    {
        // Arrange: a negative variance, which no remediation of rounding repairs
        var state = _case.ProtectedStart;
        var p0 = state.Covariance.Value;
        var negativeTerms = new double[6, 6];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                negativeTerms[i, j] = i == 4 && j == 4 ? -p0.Get(4, 4) : i == 4 || j == 4 ? 0.0 : p0.Get(i, j);
            }
        }
        var negative = new Matrix(negativeTerms);

        var protectedCraft = ConjunctionCovarianceCase.NewSpacecraft(-6966, new StateVector(state.Position, state.Velocity,
            state.Observer, state.Epoch, state.Frame, negative));
        var secondaryCraft = ConjunctionCovarianceCase.NewSpacecraft(-6967, _case.SecondaryStart);
        _case.Propagate(protectedCraft);
        _case.Propagate(secondaryCraft);

        // Act
        var encounter = ConjunctionAssessment.Analyze(protectedCraft, secondaryCraft,
            ConjunctionCovarianceCase.AnalysisWindow);

        // Assert: no exception, the covariance held in RTN as without the propagation
        Assert.Equal(CovarianceSource.InitialStateHeldInRtn, encounter.EncounterState.ProtectedCovariance.Source);
        Assert.False(encounter.ProtectedCovariance.InitialCovarianceRemediated);
    }

    [Theory]
    [InlineData(-1.0059, true)] // −9.83e-4 of the trace in RTN: within the bound, remediated
    [InlineData(-1.0061, false)] // −1.02e-3: beyond it
    [InlineData(-10.0, false)] // #443: remediated before 11.0.0
    public void Analyze_InitialCovarianceBeyondTheDepthBound_IsHeldInRtn(double rho, bool within)
    {
        // Arrange: the protected object with a T–Ṙ correlation ρ in RTN; the bound of #443 (decided by S. Guillet,
        // 2026-11-17) on the smallest eigenvalue of the correlation matrix, 1 − |ρ| here, over its trace 6
        var given = WithTrCorrelation(_case.ProtectedStart, rho, 1.0);
        var protectedCraft = ConjunctionCovarianceCase.NewSpacecraft(within ? -44301 : rho < -2.0 ? -44302 : -44303, given);
        var secondaryCraft = ConjunctionCovarianceCase.NewSpacecraft(within ? -44304 : rho < -2.0 ? -44305 : -44306,
            _case.SecondaryStart);
        _case.Propagate(protectedCraft);
        _case.Propagate(secondaryCraft);

        // Act
        var encounter = ConjunctionAssessment.Analyze(protectedCraft, secondaryCraft,
            ConjunctionCovarianceCase.AnalysisWindow);

        // Assert: within the bound, remediated and propagated, flagged; beyond it, held in RTN as the other covariances
        // that rounding does not explain, not flagged; the same rule as StateVector.WithRemediatedCovariance
        Assert.Equal(within ? CovarianceSource.Propagated : CovarianceSource.InitialStateHeldInRtn,
            encounter.EncounterState.ProtectedCovariance.Source);
        Assert.Equal(within, encounter.ProtectedCovariance.InitialCovarianceRemediated);
        Assert.Equal(within, encounter.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.CovarianceRemediated));
        if (within)
        {
            Assert.True(given.WithRemediatedCovariance().Remediated);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => given.WithRemediatedCovariance());
        }
    }

    [Fact]
    public void RemediateByEigenvalueClipping_RepairsRoundingOnly()
    {
        // A positive semi-definite matrix comes back as it is, to rounding
        var p0 = _case.ProtectedStart.Covariance.Value;
        var values = Values(p0);
        var same = CovarianceChecks.RemediateByEigenvalueClipping(values, 6);
        for (int i = 0; i < 36; i++)
        {
            Assert.True(System.Math.Abs(same[i] - values[i]) <= 1e-12 * System.Math.Sqrt(values[7 * (i / 6)] * values[7 * (i % 6)]));
        }

        // A correlation beyond −1: remediated, positive semi-definite, close to the input, and that of the test reference
        var rejected = Values(WithTrCorrelation(_case.ProtectedStart, -1.0001, 1.0).Covariance.Value);
        var remediated = CovarianceChecks.RemediateByEigenvalueClipping(rejected, 6);
        Assert.Null(CovarianceChecks.Validate(remediated, 6, "remediated", out _));
        var reference = Values(ClipCorrelation(WithTrCorrelation(_case.ProtectedStart, -1.0001, 1.0).Covariance.Value));
        for (int i = 0; i < 36; i++)
        {
            double scale = System.Math.Sqrt(rejected[7 * (i / 6)] * rejected[7 * (i % 6)]);
            Assert.True(System.Math.Abs(remediated[i] - rejected[i]) < 1e-4 * scale);
            Assert.True(System.Math.Abs(remediated[i] - reference[i]) < 1e-12 * scale);
        }

        // A zero variance: its covariances set to zero
        var zero = (double[])values.Clone();
        zero[0] = 0.0;
        var cleared = CovarianceChecks.RemediateByEigenvalueClipping(zero, 6);
        Assert.All(Enumerable.Range(0, 6), j => Assert.Equal(0.0, cleared[j]));
        Assert.Null(CovarianceChecks.Validate(cleared, 6, "remediated", out _));

        // Not rounding: wrong size, not finite, a negative variance, asymmetric
        Assert.Null(CovarianceChecks.RemediateByEigenvalueClipping(new double[35], 6));
        var nan = (double[])values.Clone();
        nan[1] = double.NaN;
        Assert.Null(CovarianceChecks.RemediateByEigenvalueClipping(nan, 6));
        var negative = (double[])values.Clone();
        negative[14] = -negative[14];
        Assert.Null(CovarianceChecks.RemediateByEigenvalueClipping(negative, 6));
        var asymmetric = (double[])values.Clone();
        asymmetric[1] += 1e-6 * System.Math.Sqrt(values[0] * values[7]);
        Assert.Null(CovarianceChecks.RemediateByEigenvalueClipping(asymmetric, 6));
    }

    // The RTN covariance of the case (σ 50, 200, 30 m and 0.2, 0.05, 0.03 m/s) with a T–Ṙ correlation ρ, scaled by s²
    private static StateVector WithTrCorrelation(StateVector state, double rho, double s)
    {
        var sigma = new[] { 50.0, 200.0, 30.0, 0.2, 0.05, 0.03 };
        var rtnTerms = new double[6, 6];
        for (int i = 0; i < 6; i++)
        {
            rtnTerms[i, i] = sigma[i] * sigma[i] * s * s;
        }

        rtnTerms[1, 3] = rho * sigma[1] * sigma[3] * s * s;
        rtnTerms[3, 1] = rho * sigma[1] * sigma[3] * s * s;
        var rtn = new Matrix(rtnTerms);
        return new StateVector(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame,
            state.RotateCovarianceFromRtn(rtn));
    }

    // Eigenvalue clipping of the correlation matrix, independently of the library (the sum of its rank-one terms λ⁺ v vᵀ)
    internal static Matrix ClipCorrelation(Matrix p)
    {
        var sigma = Enumerable.Range(0, 6).Select(i => System.Math.Sqrt(p.Get(i, i))).ToArray();
        var c = MathNet.Numerics.LinearAlgebra.Matrix<double>.Build.Dense(6, 6,
            (i, j) => 0.5 * (p.Get(i, j) + p.Get(j, i)) / (sigma[i] * sigma[j]));
        var evd = c.Evd(MathNet.Numerics.LinearAlgebra.Symmetricity.Symmetric);
        var clipped = MathNet.Numerics.LinearAlgebra.Matrix<double>.Build.Dense(6, 6);
        for (int k = 0; k < 6; k++)
        {
            double lambda = System.Math.Max(evd.EigenValues[k].Real, 0.0);
            var v = evd.EigenVectors.Column(k);
            clipped += lambda * v.OuterProduct(v);
        }

        var resultTerms = new double[6, 6];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                resultTerms[i, j] = 0.5 * (clipped[i, j] + clipped[j, i]) * sigma[i] * sigma[j];
            }
        }
        var result = new Matrix(resultTerms);

        return result;
    }

    private static double[] Values(Matrix m)
    {
        var values = new double[36];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                values[6 * i + j] = m.Get(i, j);
            }
        }

        return values;
    }

    [Fact]
    public void Spacecraft_KeepsItsLastPropagation_WhateverTheIntegrator()
    {
        // Arrange: one spacecraft propagated in RK7(8), then by Velocity-Verlet (H3 review of step 10, finding B2)
        var spacecraft = ConjunctionCovarianceCase.NewSpacecraft(-6921, _case.ProtectedStart);

        // Act, assert: the RK7(8) solution is kept, for the replay of the conjunction analysis
        var first = PropagateWithRk78(spacecraft);

        // The Velocity-Verlet solution is kept too, the trajectory of the spacecraft (#955, C3: before, none was kept), and
        // the RK7(8) one is released
        var verlet = spacecraft.Propagate(ConjunctionCovarianceCase.PropagationWindow, new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10.0) }, ThirdBodies = new CelestialItem[] { _case.Earth } });
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.Same(verlet, spacecraft.LastPropagation);
        Assert.False(first.IsAlive, "the spacecraft keeps the RK7(8) solution");
        Assert.True(spacecraft.IsPropagated);
    }

    // The RK7(8) propagation of the spacecraft, kept by it; a weak reference to its solution
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private WeakReference PropagateWithRk78(IO.Astrodynamics.Body.Spacecraft.Spacecraft spacecraft)
    {
        var rk78 = _case.Propagate(spacecraft);
        Assert.Same(rk78, spacecraft.LastPropagation);
        return new WeakReference(rk78);
    }

    [Fact]
    public void Resolver_PropagationInAnotherInertialFrame_RotatesTheCovarianceToTheFrameOfTheEncounter()
    {
        // Arrange: the protected participant in ECLIPJ2000, and its encounter state in ICRF
        var ecliptic = _case.ProtectedStart.ToFrame(Frames.Frame.ECLIPJ2000).ToStateVector();
        var spacecraft = ConjunctionCovarianceCase.NewSpacecraft(-6911, ecliptic);
        var solution = _case.Propagate(spacecraft, Covariance);
        var epoch = ConjunctionCovarianceCase.Tca;
        var encounterState = solution.GetStateVector(epoch).ToFrame(Frames.Frame.ICRF).ToStateVector();
        var resolver = new EncounterCovarianceResolver(spacecraft, solution, Covariance, epoch);

        // Act
        var covariance = resolver.Resolve(encounterState);

        // Assert: the covariance of the solution, rotated to ICRF, as ToFrame rotates it
        Assert.Equal(CovarianceSource.Propagated, covariance.Source);
        Assert.Equal(Frames.Frame.ECLIPJ2000, solution.Frame);
        Assert.Equal(encounterState.Covariance.Value.ToArray(), covariance.CovarianceInertial.Value.ToArray());
    }

    [Fact]
    public void TemeInitialCovariance_EqualsItsIcrfTwin()
    {
        // Arrange: the protected participant on an osculating TEME state with P0 (#675: its propagation threw "must be
        // defined in inertial frame"), and its twin rotated by ToFrame(ICRF), P0 through diag(R, R); propagated in RK7(8)
        var teme = _case.ProtectedStart.ToFrame(Frames.Frame.TEME).ToStateVector();
        var icrf = teme.ToFrame(Frames.Frame.ICRF).ToStateVector();
        var fromTeme = ConjunctionCovarianceCase.NewSpacecraft(-6941, teme);
        var twin = ConjunctionCovarianceCase.NewSpacecraft(-6942, icrf);
        var secondary = ConjunctionCovarianceCase.NewSpacecraft(-6943, _case.SecondaryStart);
        var temeSolution = _case.Propagate(fromTeme);
        var twinSolution = _case.Propagate(twin);
        var secondarySolution = _case.Propagate(secondary);
        var options = new ConjunctionAnalysisOptions { ComputeNonlinearityIndex = true };

        // Act: both overload families, the spacecraft and their solutions
        var encounters = new[]
        {
            ConjunctionAssessment.Analyze(fromTeme, secondary, ConjunctionCovarianceCase.AnalysisWindow, options),
            ConjunctionAssessment.Analyze(twin, secondary, ConjunctionCovarianceCase.AnalysisWindow, options),
            ConjunctionAssessment.Analyze(fromTeme, temeSolution, secondary, secondarySolution,
                ConjunctionCovarianceCase.AnalysisWindow, options),
            ConjunctionAssessment.Analyze(twin, twinSolution, secondary, secondarySolution,
                ConjunctionCovarianceCase.AnalysisWindow, options)
        };

        // Assert: the TCA, the propagated covariance at TCA, its source, the Pc and the index of the twin, bit for bit
        for (int k = 0; k < 4; k += 2)
        {
            var (actual, expected) = (encounters[k], encounters[k + 1]);
            Assert.Equal(CovarianceSource.Propagated, actual.EncounterState.ProtectedCovariance.Source);
            LabelAssert.Equal(expected.EncounterState.Epoch, actual.EncounterState.Epoch);
            Assert.Equal(expected.ProtectedCovariance.CovarianceInertial.Value.ToArray(), actual.ProtectedCovariance.CovarianceInertial.Value.ToArray());
            Assert.Equal(expected.CollisionRisk.ProbabilityOfCollision, actual.CollisionRisk.ProbabilityOfCollision);
            Assert.NotNull(actual.EncounterState.ProtectedCovariance.NonlinearityIndex);
            Assert.Equal(expected.EncounterState.ProtectedCovariance.NonlinearityIndex, actual.EncounterState.ProtectedCovariance.NonlinearityIndex);
        }

        // Velocity-Verlet: the covariance held in RTN from the TEME state as given, the RTN basis invariant under the
        // rotation of r and v; equal to the twin's within the rounding of the two rotations
        var temeVv = ConjunctionCovarianceCase.NewSpacecraft(-6944, teme);
        var twinVv = ConjunctionCovarianceCase.NewSpacecraft(-6945, icrf);
        foreach (var spacecraft in new[] { temeVv, twinVv })
        {
            spacecraft.Propagate(ConjunctionCovarianceCase.PropagationWindow, new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(60.0) }, ThirdBodies = new CelestialItem[] { _case.Earth } });
        }

        var held = ConjunctionAssessment.Analyze(temeVv, secondary, ConjunctionCovarianceCase.AnalysisWindow);
        var twinHeld = ConjunctionAssessment.Analyze(twinVv, secondary, ConjunctionCovarianceCase.AnalysisWindow);
        Assert.Equal(CovarianceSource.InitialStateHeldInRtn, held.EncounterState.ProtectedCovariance.Source);
        LabelAssert.Equal(twinHeld.EncounterState.Epoch, held.EncounterState.Epoch);
        var a = held.ProtectedCovariance.CovarianceInertial.Value;
        var b = twinHeld.ProtectedCovariance.CovarianceInertial.Value;
        double difference = 0.0, norm = 0.0;
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                difference += (a.Get(i, j) - b.Get(i, j)) * (a.Get(i, j) - b.Get(i, j));
                norm += b.Get(i, j) * b.Get(i, j);
            }
        }

        _output.WriteLine($"MEASURE ConjunctionCovarianceEdgeTests.TemeInitialCovariance_EqualsItsIcrfTwin: held in RTN, {System.Math.Sqrt(difference / norm):E2} relative");
        Assert.True(System.Math.Sqrt(difference / norm) <= HeldInRtnRelative, $"{System.Math.Sqrt(difference / norm):E2}");
    }

    [Fact]
    public void TemeInitialCovarianceThePropagationRejects_IsRotatedThenRemediated()
    {
        // Arrange: the protected participant on an osculating TEME state whose P0 has a T–Ṙ correlation of −1.0001, as from
        // rounded values (indefinite in any frame: a rotation keeps the eigenvalues), propagated in RK7(8) without the
        // covariance, so that the analysis replays the variational equations from P0 remediated; its twin rotated to ICRF
        // by ToFrame, P0 through diag(R, R), remediated by the analysis too (#675)
        var teme = WithTrCorrelation(_case.ProtectedStart, -1.0001, 1.0).ToFrame(Frames.Frame.TEME).ToStateVector();
        Assert.NotNull(PropagatorBase.InitialCovarianceRejection(teme.Covariance.Value, out _));
        var icrf = teme.ToFrame(Frames.Frame.ICRF).ToStateVector();
        var fromTeme = ConjunctionCovarianceCase.NewSpacecraft(-6946, teme);
        var twin = ConjunctionCovarianceCase.NewSpacecraft(-6947, icrf);
        var secondary = ConjunctionCovarianceCase.NewSpacecraft(-6948, _case.SecondaryStart);
        _case.Propagate(fromTeme);
        _case.Propagate(twin);
        _case.Propagate(secondary);

        // The reference: the ICRF P0 remediated independently (eigenvalue clipping of the correlation matrix, Hall et al.
        // 2017), propagated with the covariance from the start
        var reference = ConjunctionCovarianceCase.NewSpacecraft(-6949, new StateVector(icrf.Position, icrf.Velocity,
            icrf.Observer, icrf.Epoch, icrf.Frame, ClipCorrelation(icrf.Covariance.Value)));
        var referenceSolution = _case.Propagate(reference, Covariance);

        // Act
        var encounter = ConjunctionAssessment.Analyze(fromTeme, secondary,
            ConjunctionCovarianceCase.AnalysisWindow);
        var twinEncounter = ConjunctionAssessment.Analyze(twin, secondary,
            ConjunctionCovarianceCase.AnalysisWindow);

        // Assert: rotated to ICRF, then remediated: the twin's covariance at TCA bit for bit, the reference's within
        // RotatedThenRemediatedRelative
        Assert.Equal(CovarianceSource.Propagated, encounter.EncounterState.ProtectedCovariance.Source);
        Assert.True(encounter.ProtectedCovariance.InitialCovarianceRemediated);
        Assert.True(twinEncounter.ProtectedCovariance.InitialCovarianceRemediated);
        LabelAssert.Equal(twinEncounter.EncounterState.Epoch, encounter.EncounterState.Epoch);
        Assert.Equal(twinEncounter.ProtectedCovariance.CovarianceInertial.Value.ToArray(),
            encounter.ProtectedCovariance.CovarianceInertial.Value.ToArray());
        var expected = referenceSolution.GetCovariance(encounter.EncounterState.Epoch);
        var actual = encounter.ProtectedCovariance.CovarianceInertial.Value;
        double difference = 0.0, norm = 0.0;
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                difference += (actual.Get(i, j) - expected.Get(i, j)) * (actual.Get(i, j) - expected.Get(i, j));
                norm += expected.Get(i, j) * expected.Get(i, j);
            }
        }

        _output.WriteLine($"MEASURE ConjunctionCovarianceEdgeTests.TemeInitialCovarianceThePropagationRejects_IsRotatedThenRemediated: " +
                          $"{System.Math.Sqrt(difference / norm):E2} relative to the reference");
        Assert.True(System.Math.Sqrt(difference / norm) < RotatedThenRemediatedRelative, $"{System.Math.Sqrt(difference / norm):E2}");
    }

    [Fact]
    public void Resolver_LastEncounterPastThePropagation_ReplaysToItsEnd()
    {
        // Arrange
        var spacecraft = ConjunctionCovarianceCase.NewSpacecraft(-6921, _case.ProtectedStart);
        var solution = _case.Propagate(spacecraft);
        var resolver = new EncounterCovarianceResolver(spacecraft, solution, Covariance,
            ConjunctionCovarianceCase.PropagationWindow.EndDate.AddHours(5.0), computeNonlinearityIndex: true);
        var state = solution.GetStateVector(ConjunctionCovarianceCase.Tca);

        // Act
        var covariance = resolver.Resolve(state);

        // Assert: the replay covers the whole propagation; the index is computed up to its end
        Assert.Equal(CovarianceSource.Propagated, covariance.Source);
        Assert.Equal(solution.Segments[0].Steps.Count, resolver.Replayed.Segments[0].Steps.Count);
        Assert.True(covariance.NonlinearityIndex > 0.0);
    }

    [Fact]
    public void NonlinearityIndex_OfAPropagationWithManeuvers_IsNotComputed()
    {
        // Arrange: the eclipsing case and its apogee raise, two segments
        var spacecraft = _cases.EclipsingSpacecraft(-6931, CovariancePropagationTests.WithCovariance(_cases.Eclipsing.InitialState));
        var solution = spacecraft.Propagate(_cases.Eclipsing.Window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10 }, ThirdBodies = _cases.Eclipsing.Bodies, AtmosphericDrag = true, SolarRadiationPressure = true, CovariancePropagation = Covariance });

        // Act, assert
        Assert.Equal(2, solution.Segments.Count);
        Assert.Null(NonlinearityIndex.Create(solution, spacecraft, _cases.Eclipsing.Window.EndDate));
    }

    [Fact]
    public void CdmForceModel_NamesTheModelsOfTheForces()
    {
        // Arrange: a heliocentric gravity among the forces of a geocentric propagation, and three atmospheres
        var epoch = ConjunctionCovarianceCase.Start;
        var sun = new CelestialBody(Stars.Sun);
        var spacecraft = ConjunctionCovarianceCase.NewSpacecraft(-6941, _case.ProtectedStart);
        string NameOf(IAtmosphericModel model)
        {
            var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, epoch, null, model);
            var forces = new ForceBase[]
            {
                new GravitationalAcceleration(earth), new GravitationalAcceleration(sun), new AtmosphericDrag(spacecraft, earth)
            };
            var dynamics = new PropagationDynamics(forces, earth, Frames.Frame.ICRF, epoch, null, null, null, null);
            var model2 = CdmForceModel.From(dynamics);
            Assert.Equal("POINT-MASS: 0D 0O", model2.GravityModel);
            Assert.Equal("SUN", model2.NBodyPerturbations);
            Assert.False(model2.SolarRadiationPressure);
            return model2.AtmosphericModel;
        }

        // Act, assert
        Assert.Equal("US STANDARD ATMOSPHERE 1976", NameOf(new EarthStandardAtmosphere()));
        Assert.Equal("MARS STANDARD ATMOSPHERE", NameOf(new MarsStandardAtmosphere()));
        Assert.Equal("TESTATMOSPHERE", NameOf(new TestAtmosphere()));
    }

    [Fact]
    public void CdmForceModel_NamesEgm2008_OnlyWithItsOwnConstants()
    {
        // Arrange: the Earth's geopotential with the constants of EGM2008, a file with other constants, and a model of
        // the Moon (#410)
        var epoch = ConjunctionCovarianceCase.Start;
        string model = System.IO.Path.Combine(Constants.SolarSystemKernelPath.ToString(), "EGM2008_to70_TideFree");
        string GravityOf(CelestialBody body)
        {
            var dynamics = new PropagationDynamics(new ForceBase[] { new GravitationalAcceleration(body) }, body,
                Frames.Frame.ICRF, epoch, null, null, null, null);
            return CdmForceModel.From(dynamics).GravityModel;
        }

        // Act, assert
        Assert.Equal("EGM2008: 8D 8O", GravityOf(new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, epoch,
            GeopotentialModelParameters.Egm2008(8))));
        Assert.Equal("GEOPOTENTIAL: 8D 8O", GravityOf(new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, epoch,
            Body.GeopotentialTestModels.OfEarth(model, 8, 3.986004418e14, 6378137.0))));
        Assert.Equal("GEOPOTENTIAL: 4D 4O", GravityOf(new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, epoch,
            Body.GeopotentialTestModels.OfMoon(4, TestHelpers.MoonAtJ2000.GM, 1737400.0))));
    }

    /// <summary>EARTH_TIDES says whether the gravity model of the Earth has its tides, NO for another body, whose tide is not that of the Earth.</summary>
    [Fact]
    public void CdmForceModel_SaysWhetherTheTidesWereComputed()
    {
        // Arrange
        var epoch = ConjunctionCovarianceCase.Start;
        bool TidesOf(NaifObject body, GeopotentialModelParameters model)
        {
            var central = new CelestialBody(body, Frames.Frame.ICRF, epoch, model);
            return CdmForceModel.From(new PropagationDynamics(new ForceBase[] { new GravitationalAcceleration(central) }, central,
                Frames.Frame.ICRF, epoch, null, null, null, null)).EarthTides;
        }

        // Act, assert
        Assert.True(TidesOf(PlanetsAndMoons.Earth, GeopotentialModelParameters.Egm2008(8)));
        Assert.False(TidesOf(PlanetsAndMoons.Earth, GeopotentialModelParameters.Egm2008(8).WithoutTides()));
        Assert.False(TidesOf(PlanetsAndMoons.Earth, null));
        Assert.False(TidesOf(PlanetsAndMoons.Moon, Body.GeopotentialTestModels.OfMoon(4, TestHelpers.MoonAtJ2000.GM, 1737400.0)));
        Assert.False(TidesOf(PlanetsAndMoons.Moon, new GeopotentialModelParameters(Body.GeopotentialTestModels.To70Path, 4, PlanetsAndMoons.Moon,
            new Frames.Frame("MOON_PA"), new GravitationalParameter(4.9e12, TimeScale.TDB), 1738000.0,
            SolidTide.FromLoveNumber(0.024, TideSystem.TideFree, PlanetsAndMoons.EarthBody))));
    }

    private sealed class TestAtmosphere : IAtmosphericModel
    {
        public double GetTemperature(IAtmosphericContext context) => 0.0;
        public double GetPressure(IAtmosphericContext context) => 0.0;
        public double GetDensity(IAtmosphericContext context) => 0.0;
        public IO.Astrodynamics.Atmosphere.Atmosphere GetAtmosphere(IAtmosphericContext context) => null;
    }
}
