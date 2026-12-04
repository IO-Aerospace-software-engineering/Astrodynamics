// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Variational;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators.Variational;

/// <summary>
/// The steps of the central differences of whole propagations (F1), chosen on the plateau of their error.
/// </summary>
/// <remarks>
/// <para>
/// For each reference case, Φ and Ψ by central differences of whole propagations at the tolerance of the reference
/// (<see cref="ReferenceCases.ReferenceTolerance"/>), from the exact state (#398), against Φ and Ψ integrated at
/// <see cref="ReferenceCases.Tolerance"/>, with Φ and Ψ in the step control when the case has SRP (Ψ_Cr is held to F1 on
/// that option, decision of S. Guillet, 2026-10-15; without SRP the option changes nothing that matters here and costs
/// minutes for R2), at the end of the case: the worst 3×3 block
/// of Φ, and the worst of the position and velocity rows of each Ψ column. Position steps from 1 cm to 1 km, the
/// velocity step 1e-3 s⁻¹ times the position step, and the coefficients from 0.1 % to 30 %. On the left the
/// integration noise of the perturbed propagations, which choose their own steps, divided by the step; on the right the
/// truncation of the central difference, of order δ² (<i>Numerical Recipes</i>, 3rd edition, section 5.7). The
/// integrated Φ is checked independently (the Keplerian STM of F2, the partials against Ridders' derivative), so the
/// smallest error of the sweep is where the reference resolves best.
/// </para>
/// <para>
/// The test asserts that the steps of <see cref="ReferenceCases"/> are within a factor of 2 of the smallest error of
/// their sweep (except the sweeps published and not asserted and the coefficients held to a record, below), and that the reference at 1e-14 resolves Φ at least as well as at the 1e-13 of the specification, which
/// justifies its tolerance (decision of S. Guillet, 2026-10-16). Measured (Linux, .NET 10, 2026-10-16), the smallest
/// error of Φ at 1e-14 and at 1e-13: R1 1.7e-8 and 2.3e-8, R2 4.6e-8 and 1.4e-7, R3 1.9e-7 and 1.0e-6, R4 2.8e-8 and
/// 5.6e-8, R5 6.7e-7 and 7.8e-7. Since #411 and #409 both tolerances resolve R5 alike (4.1e-7 to 8.0e-7 at 1e-14,
/// 1.1e-7 to 7.0e-7 at 1e-13 over five starts moved by −2e-9 to 2e-9 m along x), so R5 is held at 1e-14 to a record,
/// twice the worst, instead of the comparison (decision (b) of S. Guillet, 2026-10-20). Chosen steps: 10 m and 1 cm/s for R1 to R4, 1 m and 1 mm/s for R5 (6.7e-7, 8.7e-7 at
/// 10 m); Cd 1 % for R2 (1.2e-7) and 5 % for R5 (5.3e-8); Cr 10 % for R3 (3.8e-6) and R4 (9.7e-10).
/// </para>
/// <para>
/// For Φ every sweep has its minimum between the two sides. For Ψ two do not: the sweep of Ψ_Cr of R3 is not monotone
/// (1.0e-5, 3.8e-6, 1.7e-5, 4.3e-6 at 5 %, 10 %, 20 % and 30 %), and the Ψ errors of the eclipsing case still fall at
/// the edge of the sweep (Cd 1.1e-7, Cr 1.8e-5 at 30 %). There the sweep shows the noise floor of the reference rather
/// than a plateau, and the factor of 2 holds at the edge. Since #434 (2026-10-23) the sweep of Ψ_Cr of R3 is published
/// and not asserted (decision of S. Guillet, 2026-10-23): the shadow fraction without cancellation changed the steps of
/// the reference propagations through the penumbra and reshuffled their noise (lesson 3 of #364), and the sweep became
/// 1.43e-4, 2.42e-4, 2.61e-5, 9.47e-6, 4.44e-6, 4.23e-6 from 0.1 % to 30 % (run 39850296259 of
/// <c>long-validation.yml</c>), the chosen 10 % 2.2 times the smallest; Ψ_Cr of the library is unchanged against GMAT
/// (G5) and, with the option, within 5.5e-10 over the arc of the same propagation at 1e-14 on the three platforms
/// (<c>PenumbraStepControlTests</c>). The factor of 2 still holds
/// for Φ of R3 and for every other sweep. Since #410 (2026-10-23) the sweeps of Ψ_Cr of R4 and of Ψ_Cd of R2 are
/// published and not asserted too (decision of S. Guillet, 2026-10-23): the constants of the geopotential changed the
/// steps of the reference propagations (run 39977618859 of <c>long-validation.yml</c>). Ψ_Cr of R4 became 3.12e-7,
/// 1.51e-8, 5.68e-8, 4.14e-9, 1.65e-9, 1.77e-9 from 0.1 % to 30 % (2.76e-7, 3.56e-8, 1.05e-8, 1.63e-9, 1.28e-9, 9.2e-10
/// before), not monotone, the chosen 10 % 2.5 times the smallest; Ψ_Cd of R2 1.90e-8, 1.24e-7, 3.04e-6, 1.22e-5,
/// 4.87e-5, 1.10e-4 (7.13e-8 at 0.1 % before, the rest within 3 %), the chosen 1 % unchanged and 6.5 times the 0.1 %,
/// whose noise moved. The chosen steps stay (10 % of Cr, 1 % of Cd); the factor of 2 still holds for Φ and for every
/// other sweep. Since #398 (2026-10-17) the sweep of Ψ_Cr of the eclipsing case
/// is published and not asserted (decision of S. Guillet, 2026-10-17): the propagations start from exactly the state
/// given, about 1e-9 m from the start through the Keplerian elements before, and the sweep became 1.4e-3, 7.2e-4,
/// 2.4e-4, 1.1e-5, 1.3e-4, 4.7e-5 from 0.1 % to 30 %; on <c>main</c> before the fix, the start of the reference moved by
/// 2e-9 m along x alone took it from 3.7e-3, 1.8e-4, 2.3e-4, 1.3e-4, 3.4e-5, 1.8e-5 to 2.1e-2, 7.0e-5, 2.4e-5, 8.1e-5,
/// 7.2e-6, 1.5e-5 (H3 review of #399), the noise of the reference, so no step is on a plateau there. Since #413
/// (2026-10-20) Ψ_Cd of the eclipsing case is held at its chosen step to a record instead of the factor of 2 (decision of
/// S. Guillet, 2026-10-20): its references fire the burn of the tested propagation in open loop, whose epoch moves at the
/// level of the noise with the steps of the variational equations, and moving that burn by one tick of 100 ns reshuffles
/// the sweep, its tested Ψ_Cd unchanged to 3e-11. Re-measured with #411 and #409 (2026-10-20), from 5 % to 30 %:
/// 3.4e-7, 2.5e-8, 3.7e-7, 1.3e-8 as tested; 3.0e-7, 7.9e-8, 2.6e-7, 1.0e-7 one tick earlier; 6.7e-7, 1.6e-7, 2.6e-7,
/// 2.1e-7 one tick later; at 30 % over the seven burns from −20 to +20 ticks, 3.2e-8, 1.4e-7, 1.0e-7, 1.3e-8, 2.1e-7,
/// 1.2e-8 and 1.8e-7 (before them: 3.5e-7 at worst, a record of 7.0e-7). The record is twice the worst at 30 % over the
/// seven burns (2.05e-7, one tick later), rounded up at the second significant digit. The study
/// evaluates the end of the arc, while F1 asserts
/// over the arc: <c>StmValidationTests</c> holds Ψ over the arc relative to its largest value, which does not depend on
/// the step of the reference. To write the curves, set <c>IO_ASTRODYNAMICS_STUDY_OUTPUT</c> to a directory: the test writes
/// <c>whole_propagation_step_study_{case}.csv</c> there (quantity, step, error).
/// </para>
/// <para>
/// With the TT time argument of #501 (run 41268727370 of <c>long-validation.yml</c>, 2026-11-01), which moves the steps
/// of the reference propagations about the Earth, the smallest error of Φ at 1e-14 and at 1e-13: R1 1.7e-8 and 2.3e-8
/// (unchanged), R2 3.0e-8 and 2.2e-7, R3 9.5e-8 and 7.2e-7, R4 8.9e-9 and 5.7e-8, R5 2.4e-7 and 8.3e-7, the eclipsing
/// case 5.3e-8 and 1.4e-7; at 1e-14 every chosen step of Φ is the smallest of its sweep (R5 2.4e-7 at 1 m, 8.7e-7 at
/// 10 m). At 1e-13 it is not everywhere: the 100 m step is smaller for R4 (5.65e-8, 1.27e-7 at 10 m) and for the
/// eclipsing case (1.41e-7, 5.09e-7 at 10 m), and the 1 m step for R1 (2.30e-8, 2.31e-8 at 10 m); the figures at 1e-13
/// above are the smallest of each sweep, those of 100 m for R4 and the eclipsing case. Ψ_Cd of R2 at 1 % 1.2e-7
/// (unchanged), of R5 at 5 % 7.7e-8, the smallest of its sweep; Ψ_Cd of the eclipsing case at 30 % 9.5e-8 (9.53e-8),
/// against its record of 4.1e-7, while its sweep is smallest at 20 %, 1.67e-8, 5.7 times below (published, not
/// asserted: the case is held to its record). The sweeps published and not asserted: Ψ_Cr of R3 1.83e-3, 3.67e-4, 3.05e-5,
/// 9.24e-7, 1.30e-5, 8.78e-6 from 0.1 % to 30 %, the chosen 10 % now the smallest; Ψ_Cr of R4 1.58e-7, 1.10e-8,
/// 2.21e-9, 3.71e-9, 9.36e-9, 1.25e-9, the chosen 10 % 3.0 times the smallest; Ψ_Cd of R2 5.38e-8, 1.24e-7, 3.04e-6,
/// 1.22e-5, 4.87e-5, 1.10e-4, the chosen 1 % 2.3 times the 0.1 %; Ψ_Cr of the eclipsing case 2.49e-3, 1.18e-3,
/// 4.39e-4, 2.32e-4, 9.34e-5, 1.22e-5. The chosen steps stay.
/// </para>
/// <para>
/// With the nearest tick of #625 (run 42945251492 of <c>long-validation.yml</c>, 2026-11-11), which moves by one tick about
/// half of the TDB labels at which the forces read the bodies, the orientation and the UTC of the drag (the nearest tick
/// of <c>AddSeconds</c> through <c>TerrestrialTime.EpochAt</c>, and the rounded TDB − TT; R1, whose forces do not read
/// the time, is unchanged bit for bit), the smallest error of Φ at 1e-14 and at 1e-13: R1 1.7e-8 and 2.3e-8 (unchanged,
/// at 1e-13 still smallest at 1 m, 2.30e-8 against 2.31e-8 at 10 m), R2 1.5e-8 and 1.6e-7, R3 1.3e-7 and 9.7e-7, R4
/// 9.6e-9 and 3.6e-8, both at 10 m (at 1e-13 no longer at 100 m, 5.61e-8 there), R5 5.9e-7 and 5.5e-7 (at 1e-13 below
/// 1e-14, which R5 allows as it is held to its record of 1.7e-6), the eclipsing case 3.3e-8 and 1.5e-7 (100 m, 1.62e-7
/// at 10 m). At 1e-14 every chosen step of Φ is the smallest of its sweep. Ψ_Cd of R2 at 1 % 1.1e-7, now the smallest of
/// its sweep; Ψ_Cd of the eclipsing case at 30 % 1.2e-7 (1.23e-7), against its record of 4.1e-7. Ψ_Cd of R5 is 6.37e-6,
/// 2.70e-9, 5.22e-8, 1.86e-7, 8.03e-7, 1.82e-6 from 0.1 % to 30 % (8.24e-6, 2.16e-7, 7.68e-8, 1.87e-7, 8.07e-7, 1.83e-6
/// before): the chosen 5 % is 19 times the 1 %, a cancellation in its reference, while the tested Ψ_Cd moved by 8.6e-10
/// and the references by 2.2e-7 at 1 % and 3.8e-8 at 5 %. Over eleven starts moved by −5 to +5 ticks (Linux, measured in
/// a session the same day), the 1 % is 7.2e-8 to 7.1e-7 except there, and the 5 % 4.6e-8 to 2.04e-7 (three ticks later),
/// the smallest of its sweep in eight of them; under the truncation before #625, five starts moved by −2 to +2 ticks gave
/// at most 2.96e-7 at 5 %. Since then Ψ_Cd of R5 is held at its chosen 5 % to a record, as the eclipsing case since #413:
/// twice the worst at 5 % over the eleven starts, rounded up at the second significant digit, 4.1e-7 (decision 53 of
/// #457, S. Guillet, 2026-11-11). What this gives up: the record no longer checks that 5 % lies on the plateau (10 %,
/// 1.85e-7 to 2.07e-7 over the starts, would pass it too), the trade #413 accepted for the eclipsing case; its sweep is
/// published, not asserted on the plateau. The starts were measured on Linux only, as <c>long-validation.yml</c> runs on
/// <c>ubuntu-latest</c> only. The sweeps published and not asserted: Ψ_Cr of R3 7.83e-4, 6.32e-4, 6.77e-5, 2.19e-6,
/// 7.02e-6, 6.97e-6 from 0.1 % to 30 %, the chosen 10 % the smallest; Ψ_Cr of R4 3.37e-7, 2.46e-8, 1.20e-9, 2.63e-9,
/// 6.57e-9, 2.64e-9, the chosen 10 % 2.2 times the smallest; Ψ_Cd of R2 1.64e-7, 1.14e-7, 3.04e-6, 1.22e-5, 4.87e-5,
/// 1.10e-4; Ψ_Cr of the eclipsing case 8.78e-3, 4.20e-4, 6.40e-4, 2.56e-4, 4.81e-5, 5.45e-6. The chosen steps stay.
/// </para>
/// <para>
/// With no step across a shadow contact (#445; run 47394600784 of <c>long-validation.yml</c>, 2026-12-04), which moves the
/// steps of the reference propagations of the cases with SRP, the smallest error of Φ at 1e-14 and at 1e-13: R3 2.37e-8
/// and 1.84e-8 (1 m at 1e-13, 2.56e-8 at 10 m), R4 7.24e-9 and 3.46e-9, both at 10 m; both tolerances now resolve R3 and
/// R4 alike, the reference better than before (R3 1.3e-7 and 9.7e-7, R4 9.6e-9 and 3.6e-8 since #625), so R3 and R4 are
/// held at 1e-14 to a record, twice the worst of five starts moved by −2e-9 to 2e-9 m along x, rounded up at the second
/// significant digit, instead of the comparison, as R5 (decision (b) of #412 applied to R3 and R4, S. Guillet,
/// 2026-12-04): R3 2.36e-8 to 2.41e-8 at 1e-14 (2.35e-8 to 2.56e-8 at 1e-13 on 10 m and 100 m), a record of 4.9e-8; R4
/// 7.24e-9 at every start, which round to one state at its about 3.65e7 m along x (one ulp 7.5e-9 m), a record of 1.5e-8.
/// The chosen steps stay, 10 m the smallest of the sweeps of Φ of R3 and R4 at 1e-14.
/// </para>
/// <para>
/// In the <c>LongValidation</c> category since 2026-10-22 (decision of S. Guillet): the study checks steps chosen once,
/// and takes about 11 min on 4 cores, R4 alone 8 min.
/// </para>
/// </remarks>
[Trait("Category", "LongValidation")]
public class WholePropagationStepStudyTests : IClassFixture<ReferenceCases>
{
    private const string OutputVariable = "IO_ASTRODYNAMICS_STUDY_OUTPUT";
    private const int NaifId = -1971;

    private static readonly double[] PositionSteps = { 0.01, 0.1, 1.0, 10.0, 100.0, 1000.0 };
    private static readonly double[] CoefficientSteps = { 0.001, 0.01, 0.05, 0.1, 0.2, 0.3 };

    private readonly ReferenceCases _cases;
    private readonly ITestOutputHelper _output;

    public WholePropagationStepStudyTests(ReferenceCases cases, ITestOutputHelper output)
    {
        _cases = cases;
        _output = output;
    }

    [LongValidationTheory]
    [InlineData("R1")]
    [InlineData("R2")]
    [InlineData("R3")]
    [InlineData("R4")]
    [InlineData("R5")]
    public void ChosenSteps_LieOnThePlateau(string name)
    {
        // Arrange
        var referenceCase = _cases[name];
        var solution = referenceCase.Propagate(NaifId, ReferenceCases.Tolerance,
            new VariationalOptions(referenceCase.Parameters, IncludeInStepControl: referenceCase.SolarRadiationPressure));

        // Act and assert
        // The sweeps of Ψ_Cr of R3 and R4 and of Ψ_Cd of R2 are published, not asserted: the noise floor of their
        // reference (decisions of S. Guillet, 2026-10-23, below). Ψ_Cd of R5 is held at its chosen step to a record,
        // its sweep published (decision 53 of #457, S. Guillet, 2026-11-11)
        Study(referenceCase, solution, (start, cd, cr, tolerance) =>
            referenceCase.PropagateReference(NaifId - 1, start, cd, cr, tolerance),
            assertPsiCr: name != "R3" && name != "R4", assertPsiCd: name != "R2",
            psiCdRecord: name == "R5" ? R5PsiCdRecord : null,
            referenceResolutionRecord: name switch
            {
                "R3" => R3ReferenceResolutionRecord,
                "R4" => R4ReferenceResolutionRecord,
                "R5" => R5ReferenceResolutionRecord,
                _ => null
            });
    }

    // The smallest error of Φ of R3 and R4 over five starts moved by −2e-9 to 2e-9 m along x, at 1e-14 and at 1e-13, on
    // the steps of 10 m and 100 m (where every sweep of R3 and R4 has had its smallest error): the measurement of their
    // records under decision (b) of #412, as for R5 (decision of S. Guillet, 2026-12-04, #445). Published, not asserted.
    // For R4 (GEO, x about 3.65e7 m, one ulp 7.5e-9 m) the five starts round to the same state
    [LongValidationTheory]
    [InlineData("R3", -2e-9)]
    [InlineData("R3", -1e-9)]
    [InlineData("R3", 0.0)]
    [InlineData("R3", 1e-9)]
    [InlineData("R3", 2e-9)]
    [InlineData("R4", -2e-9)]
    [InlineData("R4", -1e-9)]
    [InlineData("R4", 0.0)]
    [InlineData("R4", 1e-9)]
    [InlineData("R4", 2e-9)]
    public void Phi_ReferenceResolution_OverMovedStarts(string name, double offset)
    {
        // Arrange: the case from its start moved along x
        var nominal = _cases[name];
        var start = nominal.InitialState;
        var referenceCase = nominal with
        {
            InitialState = new StateVector(start.Position + new IO.Astrodynamics.Math.Vector3(offset, 0.0, 0.0), start.Velocity,
                start.Observer, start.Epoch, start.Frame)
        };
        var solution = referenceCase.Propagate(NaifId, ReferenceCases.Tolerance,
            new VariationalOptions(referenceCase.Parameters, IncludeInStepControl: referenceCase.SolarRadiationPressure));
        var phi = StmMeasures.Phi(StmMeasures.Y(solution, referenceCase.Window.EndDate));

        // Act
        foreach (double tolerance in new[] { ReferenceCases.ReferenceTolerance, 1e-13 })
        {
            double smallest = double.PositiveInfinity;
            foreach (double step in new[] { 10.0, 100.0 })
            {
                var expected = WholePropagationDifferences.Phi(
                    s => referenceCase.PropagateReference(NaifId - 1, s, ReferenceCases.DragCoefficient,
                        ReferenceCases.ReflectivityCoefficient, tolerance),
                    referenceCase.InitialState, step, 1e-3 * step);
                double error = StmMeasures.WorstBlockError(phi, expected);
                smallest = System.Math.Min(smallest, error);
                _output.WriteLine($"MEASURE {name} dx {offset:G2} Phi tolerance {tolerance:G2} step {step:G3}: {error:E2}");
            }

            // Assert: published
            _output.WriteLine($"MEASURE {name} dx {offset:G2} Phi tolerance {tolerance:G2} smallest: {smallest:E2}");
            Assert.True(double.IsFinite(smallest));
        }
    }

    [LongValidationFact]
    public void Eclipsing_ChosenSteps_LieOnThePlateau()
    {
        // Arrange: the reference fires the burn of the integrated trajectory in open loop, the model of Φ
        var eclipsing = _cases.Eclipsing;
        var (solution, maneuver) = _cases.PropagateEclipsing(NaifId, ReferenceCases.Tolerance,
            new VariationalOptions(eclipsing.Parameters, IncludeInStepControl: true));
        var openLoop = _cases.OpenLoop(solution.Segments[1].BaseEpoch, maneuver.DeltaV);

        // Act and assert
        Study(eclipsing, solution, (start, cd, cr, tolerance) =>
            _cases.PropagateEclipsingReference(NaifId - 1, start, openLoop, cd, cr, tolerance), assertPsiCr: false,
            psiCdRecord: EclipsingPsiCdRecord);
    }

    // The smallest error of Φ of R5 with the reference at 1e-14: twice the worst of five starts moved by −2e-9 to 2e-9 m
    // along x (4.1e-7 to 8.0e-7; at 1e-13 1.1e-7 to 7.0e-7, so neither tolerance resolves R5 better), rounded up at the
    // second significant digit, in place of the comparison with 1e-13 (decision (b) of S. Guillet, 2026-10-20, #412)
    private const double R5ReferenceResolutionRecord = 1.7e-6;

    // The smallest error of Φ of R3 and R4 with the reference at 1e-14, since #445 (no step across a shadow contact):
    // twice the worst of the five starts of Phi_ReferenceResolution_OverMovedStarts (run 47394600784 of
    // long-validation.yml, 2026-12-04), rounded up at the second significant digit, in place of the comparison with
    // 1e-13, which both tolerances now resolve alike (decision (b) of #412 applied to R3 and R4, S. Guillet, 2026-12-04).
    // R3: 2.36e-8 to 2.41e-8 at 1e-14, 2.35e-8 to 2.56e-8 at 1e-13 (10 m); R4: 7.24e-9 at 1e-14, 3.46e-9 at 1e-13 (10 m),
    // its five starts one state (below one ulp of its x)
    private const double R3ReferenceResolutionRecord = 4.9e-8;

    private const double R4ReferenceResolutionRecord = 1.5e-8;

    // Ψ_Cd of the eclipsing case at its chosen step: twice the worst of seven open-loop burns moved by −20 to +20 ticks,
    // rounded up at the second significant digit (decision of S. Guillet, 2026-10-20; remarks of the class), re-measured
    // with #411 and #409
    private const double EclipsingPsiCdRecord = 4.1e-7;

    // Ψ_Cd of R5 at its chosen step, 5 %: twice the worst of eleven starts moved by −5 to +5 ticks (2.04e-7, three ticks
    // later), rounded up at the second significant digit (decision 53 of #457, S. Guillet, 2026-11-11; remarks of the
    // class), in place of the factor of 2, which a cancellation at 1 % broke with the nearest tick of #625
    private const double R5PsiCdRecord = 4.1e-7;

    private void Study(ReferenceCase referenceCase, PropagationSolution solution,
        Func<StateVector, double, double, double, PropagationSolution> reference, bool assertPsiCr = true,
        double? psiCdRecord = null, double? referenceResolutionRecord = null, bool assertPsiCd = true)
    {
        var y = StmMeasures.Y(solution, referenceCase.Window.EndDate);
        var rows = new List<(string Quantity, double Step, double Error)>();

        // Φ with the reference at its tolerance, and at the 1e-13 of the specification for the comparison
        foreach (var (quantity, tolerance) in new[] { ("Phi", ReferenceCases.ReferenceTolerance), ("Phi_1e-13", 1e-13) })
        {
            foreach (double step in PositionSteps)
            {
                var expected = WholePropagationDifferences.Phi(
                    start => reference(start, ReferenceCases.DragCoefficient, ReferenceCases.ReflectivityCoefficient,
                        tolerance),
                    referenceCase.InitialState, step, 1e-3 * step);
                rows.Add((quantity, step, StmMeasures.WorstBlockError(StmMeasures.Phi(y), expected)));
            }
        }

        int column = 6;
        foreach (var parameter in new[] { ForceParameters.DragCoefficient, ForceParameters.ReflectivityCoefficient })
        {
            if ((referenceCase.Parameters & parameter) == 0)
            {
                continue;
            }

            bool drag = parameter == ForceParameters.DragCoefficient;
            double coefficient = drag ? ReferenceCases.DragCoefficient : ReferenceCases.ReflectivityCoefficient;
            var actual = StmMeasures.Column(y, column++);
            foreach (double relativeStep in CoefficientSteps)
            {
                var expected = WholePropagationDifferences.Psi(
                    c => reference(referenceCase.InitialState, drag ? c : ReferenceCases.DragCoefficient,
                        drag ? ReferenceCases.ReflectivityCoefficient : c, ReferenceCases.ReferenceTolerance),
                    coefficient, relativeStep * coefficient);
                var (position, velocity) = WholePropagationDifferences.PsiError(actual, expected);
                rows.Add((drag ? "Psi_Cd" : "Psi_Cr", relativeStep, System.Math.Max(position, velocity)));
            }
        }

        foreach (var row in rows)
        {
            _output.WriteLine($"{referenceCase.Name} {row.Quantity} step {row.Step:G3}: {row.Error:E2}");
        }

        WriteCsvIfRequested(referenceCase.Name, rows);
        AssertOnThePlateau(rows, "Phi", referenceCase.PositionStep);
        double atReferenceTolerance = rows.Where(r => r.Quantity == "Phi").Min(r => r.Error);
        double atSpecificationTolerance = rows.Where(r => r.Quantity == "Phi_1e-13").Min(r => r.Error);
        if (referenceResolutionRecord.HasValue)
        {
            Assert.True(atReferenceTolerance < referenceResolutionRecord.Value,
                $"the reference at 1e-14 resolves {atReferenceTolerance:E2}");
        }
        else
        {
            Assert.True(atReferenceTolerance <= atSpecificationTolerance,
                $"the reference at 1e-14 resolves {atReferenceTolerance:E2}, at 1e-13 {atSpecificationTolerance:E2}");
        }
        if (psiCdRecord.HasValue)
        {
            double atChosen = rows.Single(r => r.Quantity == "Psi_Cd" && r.Step == referenceCase.DragCoefficientStep).Error;
            Assert.True(atChosen < psiCdRecord.Value, $"Psi_Cd: {atChosen:E2} at the chosen step");
        }
        else if (assertPsiCd)
        {
            AssertOnThePlateau(rows, "Psi_Cd", referenceCase.DragCoefficientStep);
        }

        if (assertPsiCr)
        {
            AssertOnThePlateau(rows, "Psi_Cr", referenceCase.ReflectivityCoefficientStep);
        }
    }

    private static void AssertOnThePlateau(List<(string Quantity, double Step, double Error)> rows, string quantity,
        double chosen)
    {
        var sweep = rows.Where(r => r.Quantity == quantity).ToArray();
        if (sweep.Length == 0)
        {
            return;
        }

        double smallest = sweep.Min(r => r.Error);
        double atChosen = sweep.Single(r => r.Step == chosen).Error;
        Assert.True(atChosen <= 2.0 * smallest,
            $"{quantity}: {atChosen:E2} at the chosen step {chosen:G3}, smallest of the sweep {smallest:E2}");
    }

    private static void WriteCsvIfRequested(string name, List<(string Quantity, double Step, double Error)> rows)
    {
        var directory = Environment.GetEnvironmentVariable(OutputVariable);
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        var lines = new List<string> { "quantity,step,error" };
        lines.AddRange(rows.Select(r => string.Join(",", r.Quantity, r.Step.ToString("R", CultureInfo.InvariantCulture),
            r.Error.ToString("R", CultureInfo.InvariantCulture))));
        File.WriteAllLines(Path.Combine(directory, $"whole_propagation_step_study_{name}.csv"), lines);
    }
}
