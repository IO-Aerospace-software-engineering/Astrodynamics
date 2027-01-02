---
title: Covariance Propagation
---

# Covariance Propagation

The RK7(8) integrator can propagate, with the state, the state transition matrix Φ, the sensitivity Ψ of the state to the
force parameters Cd and Cr, and the covariance P of the state. The values are read afterwards from the
`PropagationSolution`, at any epoch of the propagation.

**Namespace:** `IO.Astrodynamics.Propagator.Variational`

On the options entry points it is **Auto** by default: the covariance of the initial orbital parameters is propagated
when it is given at the start of the window and the integrator is RK7(8) ([Activation](#activation)).
`CovariancePropagationOptions.None` turns it off: a propagation without it evaluates no partial derivative, and its
results and cost do not change, even when the initial state carries a covariance
([see below](#an-initial-covariance-without-activation)).

!!! warning "The cost of Auto"
    Auto resolves to exactly `new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance }`, the
    options a caller passes to ask for the covariance: its run and its cost are those of that request, the cost the
    covariance propagation always had, not a new one. What changes in 11.0.0 is that a covariance given at the window
    start is propagated without being asked for. Over a LEO day at the RK7(8) defaults it costs 1.5 to 1.8 times the run
    without covariance about a point-mass Earth, 5.2 times with EGM2008 10×10 and drag, and 1.2 times in SSB mode with
    the Earth, the Moon and the Sun (the MEASURE lines of `DefaultIntegratorFiguresTests.CovarianceAuto_Cost`, lot L4 of
    #668, best of five, measured alone in CI run 48975625243 of #955 on Linux x64, Windows x64 and macOS arm64, no
    threshold; 1.4 to 1.5, 7.4 to 8.7 and 1.4 to 1.5 times in the CI of #789 at aefd6c2b, before the RK7(8) work of #956
    and #955 changed both runs; decision 30 of lot L4, decided by S. Guillet, 2026-11-23); the trajectory is the
    same, bit for bit. To propagate the state alone, pass
    `options with { CovariancePropagation = CovariancePropagationOptions.None }`, or give the initial orbital parameters
    no covariance (decision 17 of lot L4, decided by S. Guillet, 2026-11-22).

## Example

```csharp
// Inputs: window (Window), spacecraft (Spacecraft), moon and sun (CelestialBody), tca (Time)
var solution = spacecraft.Propagate(window, new PropagationOptions
{
    Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 },
    ThirdBodies = new CelestialItem[] { moon, sun },   // the central body, the observer of the spacecraft, takes part
    AtmosphericDrag = true,
    CovariancePropagation = new CovariancePropagationOptions
    {
        Mode = CovariancePropagationMode.Covariance,
        ProcessNoise = new RtnProcessNoise(1e-12, 1e-11, 1e-12),
        ConsiderParameters = new ConsiderParameters(dragCoefficientSigma: 0.1)
    }
});

Matrix phi = solution.GetStateTransitionMatrix(tca);  // Φ(tca, t0), 6×6
Matrix p = solution.GetCovariance(tca);               // 6×6, inertial frame of the propagation
```

The initial covariance P0 is that of the initial orbital parameters of the spacecraft (`StateVector.Covariance`), given at
the start of the window. This example runs as a smoke test against the packed NuGet package
(`IO.Astrodynamics.SmokeTests/CovariancePropagationSmokeTests.cs`).

## Activation

| Entry point | Member |
|-------------|--------|
| Options | `PropagationOptions.CovariancePropagation`, on `Spacecraft.Propagate(window, options)`, `CentralBodyPropagator(window, spacecraft, options)`, `Scenario.Simulate(options)`, `PropagationTask(spacecraft, window, options)` and `MonteCarloConfiguration.Propagation`: null for Auto (below) |
| Propagator | `CentralBodyPropagator(window, spacecraft, integrator, options)`, an integrator holding its forces |

The flag members of 10.x that took covariance options (the builder's `WithCovariancePropagation`, the flag constructor
of `CentralBodyPropagator` and overload of `Spacecraft.Propagate`, `PropagationTask.CovariancePropagation`,
`Scenario.SimulateAsync`) were removed in 11.0.0 (R07 of #668): the options take them.

- The integrator must be RK7(8) (`RK78IntegratorOptions`, an `RK78Integrator`). An integrator outside the library
  throws `NotSupportedException` for explicit options; under Auto it propagates no covariance and says why.
- Null options mean "off" in the constructor that takes an integrator holding its forces.
- On the options entry points, a null `PropagationOptions.CovariancePropagation` means **Auto** (R06 of
  [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), structuring choice 3, decided by
  S. Guillet, 2026-11-19): the covariance of the initial orbital parameters is propagated in
  `CovariancePropagationMode.Covariance`, without process noise or consider parameters, when the integrator is RK7(8),
  from the date of the state, whatever it is (since 14.0.0; [A state inside the window](propagators.md#a-state-inside-the-window)).
  With `CarryInitialState` false, a covariance at another epoch than the start of the window is
  not propagated, and `GetCovariance` says why in its message. A covariance that is not symmetric and positive
  semi-definite throws `InvalidOperationException` naming `StateVector.WithRemediatedCovariance()` and
  `CovariancePropagationOptions.None`. Auto resolves to exactly the options of an explicit request,
  `new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance }`, and its run is that request's, bit
  for bit (`PropagationOptionsPathTests`): the trajectory is unchanged (the step control follows the state only), at the
  cost of the variational equations that the covariance propagation always had (the figures in "The cost of Auto" at the
  top of this page; the design's 1.8 times holds about a point-mass Earth, 1.5 to 1.8 times measured, and
  underestimates it with EGM2008 10×10 and drag, 5.2 times (7.4 to 8.7 before #956 and #955); decision 33 of lot L4, decided by S. Guillet,
  2026-11-23). `PropagationSolution.Options.CovariancePropagation` gives the options the run used.
- `CovariancePropagationOptions.None` (mode `CovariancePropagationMode.None`, 11.0.0) turns the propagation off where a
  null value means another rule: Auto here, and in `ConjunctionAnalysisOptions.CovariancePropagation` the covariance of
  the initial state held in RTN (null throws there since 11.0.0). It refuses process noise and consider parameters, and
  the paths of options alone take it as null, off.
- The options are checked at activation (construction, `Propagate`), never during the integration.
- In a `Scenario`, the options apply to every spacecraft. In covariance mode, the states that each spacecraft stores
  carry their covariance; a spacecraft without a valid initial covariance makes the simulation throw, naming it. The
  matrices themselves are read from the `PropagationSolution` of `Spacecraft.Propagate`, since `Simulate` returns a
  summary.

## Options

`CovariancePropagationOptions` is a record; every member has a default.

| Member | Type | Default | Meaning |
|--------|------|---------|---------|
| `Mode` | `CovariancePropagationMode` | `StateTransitionOnly` | `StateTransitionOnly`: Φ and Ψ. `Covariance`: Φ, Ψ and P |
| `ProcessNoise` | `RtnProcessNoise` | `null` | State noise compensation, white acceleration noise in RTN (covariance mode only) |
| `ConsiderParameters` | `ConsiderParameters` | `null` | Standard deviations of Cd, Cr and the density of the air taken as consider parameters (covariance mode only) |
| `IncludeInStepControl` | `bool` | `false` | Whether the error of Φ and Ψ takes part in the step-size control |

- `RtnProcessNoise(radial, transverse, normal)`: the spectral densities `q_R`, `q_T`, `q_N`, in m²/s³, finite and
  non-negative.
- `ConsiderParameters(dragCoefficientSigma, reflectivityCoefficientSigma, relativeDensitySigma)`: standard deviations, dimensionless, finite and
  non-negative; null for one that is not a consider parameter. The third is a share of the density, 0.15 for 15 %
  ([below](#the-density-of-the-air), 14.0.0).
- With `IncludeInStepControl = false`, the steps are controlled on the state only, so the trajectory is the same, bit for
  bit, with and without the variational equations. With `true`, the steps change, and so does the trajectory, within the
  tolerance of the integrator.
- Without `IncludeInStepControl`, Ψ carries an integration error that the control of the state does not see, largest
  for Cr across the shadow crossings of SRP. In an eclipsing LEO 400 × 1000 km over 6 h, with a maneuver, drag and SRP,
  at a tolerance of 1e-12, the error of Ψ_Cr over the arc, relative to the largest Ψ_Cr of the arc, is 1.1e-3 to
  3.5e-3 depending on where the steps fall (position and velocity rows, the same physics in J2000 and in ECLIPJ2000),
  against 1.2e-5 at most at 1e-14 (measured 2026-10-24, `CovariancePropagationTests`); with the TT time argument of
  [#501](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/501), 9.6e-4 to 2.3e-3 at 1e-12 and
  2.5e-5 at most at 1e-14 (Linux, 2026-11-01), another draw of where the steps fall; with the nearest tick of
  [#625](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/625), 9.6e-4 to 3.7e-3 at 1e-12 and
  2.25e-5 at most at 1e-14 (Linux CI job 130260609740, 2026-11-11), another draw again; with no step across a shadow
  contact of [#445](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/445), 4.1e-6 (position)
  and 7.4e-6 (velocity) at 1e-12 and 1.8e-6 and 3.2e-6 at 1e-14, the same in both frames (the Linux job `build-dotnet`
  of CI run 47515556247, 2026-12-05, on the tree of 11.2.0): two to three orders of magnitude below the figures before it at 1e-12.
  Relative to the local Ψ_Cr, it
  reached 1.5e-2 at 1e-12 just after the first shadow exit, where Ψ_Cr is still below a millimetre, but also 1.2e-2 at a
  later crossing (4.45 h), where Ψ_Cr is 0.28 m; at 1e-14, 1.6e-4 at that later crossing (measured 2026-10-15, before
  [#423](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/423) and
  [#434](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/434)). With the option, at 1e-12,
  Ψ_Cr is within 7.7e-8 (J2000) and 1.9e-8 (ECLIPJ2000) of the same propagation at 1e-13, relative to the local Ψ_Cr,
  over the whole arc (1.5e-8 and 2.7e-8 with the TT time argument, 2026-11-01; 3.2e-8 and 6.5e-9 with the nearest tick
  of #625, 2026-11-11; 1.7e-8 in both with #445, 2026-12-05; 7.4e-8 and 6.7e-8 with the block norm of
  [#904](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/904), the Linux job of CI run 47631111926, 2026-12-06). When Ψ_Cr matters (Cr as a consider parameter, in an
  orbit with eclipses), use the option. Before #445 a tighter tolerance reduced the error without it a hundredfold or
  more, not below 1e-4 at every crossing; since #445 that error is 7.4e-6 of the largest Ψ_Cr at 1e-12, and 1e-14
  halves it (3.2e-6). In the same case, Φ and Ψ_Cd stay below 2.1e-8 and 4.4e-7 (at 5.123 h; measured 2026-10-24;
  2.0e-8 and 3.6e-7 on 2026-11-01, 2.0e-8 and 2.7e-7 on 2026-11-11, 1.6e-9 and 1.3e-8 on 2026-12-05 with #445, 1.6e-9 and 1.2e-8 on 2026-12-06 with #904).
- `IncludeInStepControl` has no effect with a fixed-step `RK78Integrator(fixedStepSizeSeconds)`, which controls no step.
- With `IncludeInStepControl`, the embedded error of Y joins the error of the state: each column of Y is scaled by the
  perturbation it stands for (|r0|, |v0|, or |p|, 1 when p = 0), and each entry is measured against atol + rtol times
  the largest scaled entry of its block over the start and the end of the step, the blocks being the four 3×3 blocks
  of Φ and the position and velocity rows of each column of Ψ ([#904](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/904), decided by S. Guillet, 2026-12-05).
  An entry the geometry holds at zero (every entry of Φ_vr and Φ_rv at a segment start, Φ_vz,x of an equatorial orbit)
  gets its error from the noise of the stage Jacobians of its block, so it is measured against its block, not against
  atol alone as the per-entry norm did before 11.3.0, which collapsed the step in SSB mode (below). About the Earth the
  block norm takes 20 % to 28 % fewer steps than the per-entry norm for a Φ 2.4 to 11 times farther from Φ at 1e-13
  (70 to 130 times the tolerance, against 11 to 40), measured on hours of LEO and of a lunar orbit (Linux x64,
  2026-12-05).
- With `IncludeInStepControl`, the step follows the error of Φ and Ψ, so it needs partial derivatives that are smooth
  along the trajectory. The density gradient of the drag partials is taken in geodetic coordinates, without rounding
  noise of its own (dρ/dh in closed form for the US 1976 and Mars atmospheres, the derivatives of NRLMSISE-00 in its
  inputs): in dense air the steps stay ordinary. Over 2 min of flight on a circular orbit with drag alone (A/m =
  0.1 m²/kg): US 1976 at 200 km, 3, 4 and 5 steps at 1e-11, 1e-12 and 1e-13; NRLMSISE-00 at 200 km (on its 200 km
  cutoff), 3, 3 to 4 and 8 to 10; at 400 km, 3 at 1e-13; 2 steps without the option (Linux x64, Windows x64 and macOS
  arm64, CI run 47631111926, 2026-12-06, with the block norm of #904; before it 6, 7 and 12, then 6, 24 to 32 and 321 to 336, and
  11 to 14). Before [#420](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/420) the same cases took 107 290
  steps or did not finish. On a whole propagation (R2: LEO 400 km, EGM2008 10×10, Sun, Moon, NRLMSISE-00 drag, one
  day, with Ψ_Cd; Linux, Release, best of 3, measured 2026-10-21): without the option, the same steps and 15 % (1e-12)
  to 22 % (1e-13) more time than before, for the two more model evaluations of each drag partials call; with the
  option, 1 084 steps in 2.15 s at 1e-12 against 1 247 in 1.95 s before, and 1 681 steps in 3.27 s at 1e-13 against
  38 678 in 60.6 s (before the geopotential constants of
  [#410](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/410); for the cost of the
  variational equations on R2 now, see [Cost](#cost)).
- Through the SRP penumbra, the partials take the analytic derivative of the shadow function, so the steps stay
  ordinary with the option on an eclipsing orbit too
  ([#423](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/423)). R3 (Sun-synchronous 700 km,
  eclipses on every revolution, Cr, one day; Linux, Release, 2026-10-22, with the shadow fraction of
  [#434](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/434), and with the constants of the
  geopotential of [#410](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/410), 2026-10-23)
  takes 1 645, 2 214, 2 970 and 4 639 steps at 1e-11, 1e-12, 1e-13 and 1e-14 with the option (1 652 to 4 615 on Windows,
  1 681 to 4 610 on macOS arm64), against 746, 1 005, 1 331
  and 1 807 without it; R4 (GEO in eclipse season) 256 and 466 at 1e-13 and 1e-14 (1 657 to 4 604 and 258, 464 before
  #410; 1 692 to 4 757, and 252 and 458, before #434). With the TT time argument of
  [#501](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/501) (Linux, Release, 2026-11-01,
  `PenumbraStepControlTests`), another draw of the steps: R3 1 644, 2 197, 2 984 and 4 612 with the option, 758, 1 003,
  1 332 and 1 813 without it; R4 254 and 460 (124 and 170 without it); the Windows and macOS arm64 figures above are those
  before #501. With the nearest tick of
  [#625](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/625) (CI of dceb0487, 2026-11-11),
  another draw: R3 1 653, 2 205, 2 964 and 4 675 with the option, 748, 1 009, 1 345 and 1 820 without it, on Linux
  (1 662 to 4 605 on Windows, 1 647 to 4 564 on macOS arm64); R4 257 and 465 (120 and 170 without it) on Linux, 251 and
  466 on Windows, 252 and 458 on macOS arm64. With no step across a shadow contact
  ([#445](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/445), Linux, Release,
  2026-12-04): R3 1 226, 1 737, 2 578 and 4 269 with the option, 653, 825, 1 093 and 1 451 without it; R4 218 and 315
  (89 and 119 without it); the eclipsing case with a maneuver 453, 645 and 933 at 1e-12, 1e-13 and 1e-14. With the block
  norm of Y of [#904](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/904) (CI run
  47631111926, 2026-12-06, Linux x64, Windows x64 and macOS arm64): R3 884 to 889, 1 247 to 1 259, 1 747 to 1 753 and
  2 556 to 2 583 with the option, the steps without it unchanged; R4 155 to 156 and 231 to 232; the eclipsing case 324
  to 327, 451 to 455 and 640 to 652. Before #423 the central differences of the acceleration carried the
  rounding of the shadow fraction, which the step of the velocity rows of Φ followed: R3 took 1 947, 4 379 and 23 967
  steps, 21 596 of them in its 265 s of penumbra at 1e-13, and stopped on the guard below at 13.3 h at 1e-14 (on 100
  rejections at 15.0 h before [#420](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/420)); R4
  took 2 402 steps at 1e-14. Without the option the trajectory does not change, and Φ and Ψ move only through the steps
  that touch the penumbra (R3 at 1e-13 after one day: Φ by 2.6e-9, Ψ_Cr by 8.7e-9; measured 2026-10-22, before #434 and
  #410).
- At the minimum step size of the integrator (1e-6 s by default), a step that the error of Φ and Ψ alone rejects, the
  state meeting its tolerance, is accepted on the error of the state
  ([#468](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/468), decided by S. Guillet,
  2026-10-26). On the first steps of a segment in dense air, the error estimate of the elements of Φ that start at 0
  (the velocity rows of the position columns) is the rounding noise of the drag Jacobian across the 13 stages, which no
  smaller step lowers: at 1e-13, 22 km above the Earth with A/m = 1e-3 m²/kg (a drag of 400 g), 1 to 13 times the
  tolerance down to the minimum step. RK7(8) rejected that step until it stopped after 100 rejections, at random: for 3
  of 201 initial steps 60 s ± 100 ulp of that case on Linux (measured 2026-10-26), and on macOS arm64 for its start
  moved by 1e-5 m (the CI of [#467](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/467)). Since
  #904 those elements are measured against their 3×3 block, not against atol alone; the rule stays for the noise of a
  block itself, which no smaller step lowers either. The
  state is never accepted above its tolerance: the step accepted is the one Hipparchus, GMAT and another reference tool take, which keep
  Φ out of the step control. Φ of such a start stays within 1.2e-7 of central differences of whole propagations at
  1e-14, the resolution of that reference, and within 1.4e-10 of Φ at 1e-14 on the steps of the state (Linux x64,
  Windows x64 and macOS arm64, CI run 44225490669; starts one ulp apart reach 2.3e-10 on Linux x64, the noise of two
  step sequences).
  - Only a step that its retry would repeat is accepted so: the step at the minimum step size, or the time remaining
    below it. A first step below the minimum step size (`initialStepSizeSeconds`) is retried at the minimum step size, as
    before. So a propagation that completed before takes the same steps, bit for bit (on Linux, 586 of 586 initial
    steps 60 s ± 300 ulp of that case, 294 of 294 maneuvers that split it in dense air, 9 of 9 starts with a first step
    of 9.5e-7 s; the 15, 6 and 391 that stopped now complete).
  - With a minimum step size of 10 ms or more, 10 000 steps at it cover 100 s of flight or more, and the guard below
    could not stop a Y that stays noisy: the step is not accepted, and the 100 rejections stop the propagation as
    before (the noisy atmosphere of the tests ran to the end of its window with errors of Y up to 637 when the steps
    were accepted). Below 10 ms, the start of #468 that stopped at t = 0 takes 13, 32 and 53 such steps with a minimum
    step size of 1e-4, 1e-3 and 9.9e-3 s, Φ within 3.9e-11, 3.7e-11 and 3.8e-11 of Φ at 1e-14 (3.8e-11 at 1e-6 s;
    Linux).
  - A Y that stays noisy at the minimum step is stopped by the guard below, after 10 000 to 20 000 accepted steps (in
    SSB mode at 1e-11 before #389, 1.7 s against 0.1 s for the 100 rejections before #468). A state that misses its tolerance at the
    minimum step is stopped by the 100 rejections, whose message names Φ and Ψ only when the state met its tolerance
    at the last rejection.
- When the step collapses all the same (a force whose partials are not smooth at the tolerance), RK7(8) stops with an
  `InvalidOperationException` after 10 000 consecutive accepted steps within 100 s of flight, a mean step below 10 ms,
  instead of running until the memory is exhausted. The steps are counted in disjoint blocks of 10 000 from the start
  of the segment, so a collapse is caught after 10 000 to 20 000 steps. Its message names the option, the epoch, the
  mean and last step and the errors of Y and of the state, and the remedies for the error that held the step: relax
  the tolerance or set `IncludeInStepControl` to false when it is that of Y, relax the tolerance when it is that of
  the state (a force that is not smooth itself). No legitimate propagation measured takes 10 000 steps with the option
  within 100 s: the guard holds on the mean step, and the longest runs of the option are far above it (SSB mode about
  the Earth at 1e-12, up to 2 071 steps for an hour since #904, a mean of 1.7 s; 33 941 since #389 before it, 0.11 s);
  the closest before [#423](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/423), R3 at 1e-13,
  took 10 000 consecutive steps over 5 947 s at its shadow crossings (a mean of 0.595 s, 60 times the threshold), and
  1 000 over 0.174 s; it now takes 1 753 steps a day on Linux with the block norm of #904 (1 747 to 1 753 over the
  three platforms; 2 566 before it), 2 578 with no step across a shadow contact (#445; 2 964 with
  the nearest tick of #625, 2 984 with the TT time
  argument of #501, 2 970 before it, 2 972 before #410), and at 1e-14 its shortest 1 000 consecutive steps covered 17 666 s before #501 (16 368 s before #434; not
  measured again). The threshold is 50 times above the mildest collapse measured before
  [#420](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/420). Without the option the guard
  does not apply.
- In SSB mode (initial orbital parameters relative to a barycenter or a star, integrated relative to the Sun), and
  wherever a third body dominates the motion (a lunar orbit propagated about the Earth), the error of the state is
  measured by the magnitudes of its position and velocity relative to that body
  ([Integrators](integrators.md#key-features)), and each entry of Φ and Ψ against its 3×3 block (above), since
  [#904](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/904) (design PR [#919](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/919),
  decided by S. Guillet, 2026-12-05). Before, the per-component norms measured a component near zero against atol
  alone, where the rounding of the heliocentric coordinates (an ulp of 3.05e-5 m) dominates its error estimate through
  the planet's gravity gradient. Φ starts at the identity at each segment start (the window start and each impulse), so
  an entry the geometry holds at zero (Φ_vz,x of an equatorial orbit; a segment start near a coordinate plane of the
  frame, a node at any inclination, a burn at a node included) collapsed the step: an hour of an equatorial LEO at every
  tolerance on 2024-03-01 and 2024-06-21, and on 2024-09-21 from 1e-10 (51 110 steps at 1e-9), an orbit of 0.9 rad
  starting at its node at 1e-11. It now takes 21 steps at 1e-9, 26 to 27 at 1e-10 and 54 to 56 at 1e-11 on these three
  dates, 97 to 122 at 1e-11 for the node, and the inclined LEO of #544 21, 28 and 137 steps at 1e-9 to 1e-11 (27, 55 and
  2 287 to 2 647 before) (Linux x64, Windows x64 and macOS arm64, CI run 47631111926). At 1e-12 the step control of Φ still
  follows the rounding of the heliocentric position, the relative jitter of the gravity gradient (about 7e-12) meeting
  rtol: 574 to 2 071 steps for these hours (33 908 to 34 106 for the LEO of #544 before). Without the option the floor of the state is gone as well: the equatorial LEO takes 16 to 31
  steps at 1e-9 to 1e-11 and 149 to 215 at 1e-12 on the three dates (157, 1 686 and 17 097 at 1e-10 to 1e-12 on
  2024-06-21 before), against 17 to 35 about the Earth. In SSB mode about a planet a trajectory does not converge below
  a few millimetres per hour, whatever the integrator: fixed RK7(8) steps from 60 s to 6 s scatter by 0.6 to 6.7 mm
  after an hour of the equatorial LEO, against about 1e-7 m about the Earth, the rounding of the heliocentric state
  (the ephemeris reads are clean to half an ulp), and Φ is resolved to a few 1e-10; the end states of every tolerance
  above lie within 4.6 mm of the fixed steps of 30 s, and a tolerance below 1e-10 buys no accuracy there. Propagate
  about the planet for a trajectory or a Φ better than that.
  Before
  [#389](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/389) the forces read the Earth at
  the stage epochs rounded to the tick, a relative jitter of its gradient of about 6e-10, and the option failed below
  1e-9 (299 and 11 112 steps at 1e-9 and 1e-10, the collapse guard at 1e-11 and 1e-12), with or without drag; the
  bodies and the orientation are now read at the exact time of the stage (internal `StageTime`), and the scale |r0| of
  the columns of Y, relative to the Sun (1.5e11 m), which was not the cause, is kept. An integrator the caller filled
  with its forces and gave to `CentralBodyPropagator(window, spacecraft, integrator, options)` has no
  propagation caches: its forces read SPICE at the tick, the floor before #389 stays on that path, and with no ephemeris
  cache it finds no dominant body, so the state keeps the per-component norm there and its floor of #904.
- The RTN axes of the process noise are those of the state relative to the central body of the propagation. When the
  central body is the Sun (initial orbital parameters relative to a star or a barycenter), they are heliocentric, even
  for a spacecraft near a planet.

### Columns of Ψ

The columns of Ψ follow the forces of the propagation: Cd when atmospheric drag is present, then Cr when a radiation force
is (solar radiation, albedo or thermal radiation pressure, which share Cr). `PropagationSolution.SensitivityParameters`
lists them in order. A consider parameter needs its force.

### The density of the air

`relativeDensitySigma` is the error of the density, the same factor on the whole propagation. The drag is the product of the density and of Cd, so
it moves the state as the same relative error of Cd does, and adds as much to P. What sets it apart is that another object in the same air has the
same error: each state of the solution says how much of its covariance comes from it
([`StateVector.AtmosphereError`](state-vector.md#the-error-of-the-air)), and a probability of collision counts it once
([The error of the air that two objects share](conjunction-assessment.md#the-error-of-the-air-that-two-objects-share)).

- Give the error of Cd of the satellite in `dragCoefficientSigma` and that of the air in `relativeDensitySigma`. Given all in Cd, as before 14.0.0,
  the covariance is the same, but two objects are taken as independent.
- When the initial state already holds an error of the air (a state of an alert), it is one error with that of the propagation, not two: the two
  displacements add, P gets their cross term, and `RelativeDensityError` becomes `relativeDensitySigma`. Without `relativeDensitySigma`,
  the error given is carried by Φ.
- It needs the drag of one body, and an initial error of the same body: `ArgumentException` otherwise.
- It is the last of `ExtendedCovarianceParameters`, `ForceParameter.AtmosphericDensity`, its rows and columns of `GetExtendedCovariance` per
  unit of relative density. It is not a column of Ψ: that of Cd times Cd gives it.

### Exceptions at activation

| Case | Exception |
|------|-----------|
| The integrator is not an `RK78Integrator` | `NotSupportedException` |
| `Mode` is not a defined value | `ArgumentOutOfRangeException` (when the options are built) |
| `ProcessNoise` or `ConsiderParameters` with `StateTransitionOnly` | `ArgumentException`: they act on P only |
| A consider parameter without its force | `ArgumentException` |
| Covariance mode, and the initial orbital parameters carry no covariance, carry it at another epoch than the start of the window, or carry one that is not 6×6, finite, symmetric and positive semi-definite (one that rounding made indefinite: see [below](#an-initial-covariance-indefinite-from-rounding)) | `InvalidOperationException` |

## Results

On `PropagationSolution`:

| Member | Returns | Units |
|--------|---------|-------|
| `CovariancePropagation` | The options of the propagation; `CovariancePropagationOptions.None` when off (null before 11.0.0, decision 56 of #668: a test `== null` is now always false) | — |
| `SensitivityParameters` | The columns of Ψ, in order | — |
| `ExtendedCovarianceParameters` | The consider parameters, in the order of the rows and columns 7 and after of the extended covariance | — |
| `GetStateTransitionMatrix(Time)` | Φ(t, t0), 6×6 | position-position and velocity-velocity blocks dimensionless; ∂r/∂v0 in s; ∂v/∂r0 in 1/s |
| `GetParameterSensitivity(Time)` | Ψ(t), 6×p | m and m/s per unit of the coefficient |
| `GetCovariance(Time)` | P(t), 6×6 | m², m²/s, m²/s² |
| `GetExtendedCovariance(Time)` | (6 + c)×(6 + c) | P as above; state-parameter blocks in m and m/s; parameter block dimensionless |
| `GetStateVector(Time)` | The state at the epoch (the dense output of the solution), with its covariance in covariance mode | m, m/s |

- Rows and columns are ordered x, y, z, vx, vy, vz, in the frame of the initial orbital parameters, which is the
  inertial frame of the propagation (ICRF or another), relative to its central body. Moving the origin from the observer of the initial state to the central body is a translation by a known
  ephemeris, of Jacobian I, which leaves P0 unchanged.
- Inside an integration step, Φ, Ψ, Q and P are the continuous extension of the variational equations of that step,
  at the accuracy of the integrator ([#970](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/970),
  decided by S. Guillet, 2026-12-14; [The extension of the variational equations](integrators.md#the-extension-of-the-variational-equations)):
  the interpolant of the state's extension (#961) applied to Y = [Φ | Ψ] and Q, so Φ is the Jacobian of the state the
  solution returns there; at a step boundary, the stored value. Before #970 they came from a shortened RK7(8) step from
  the start of the step (D6 of #961, reversed by #970).
- At an impulsive maneuver, the value after it, its execution error included.
- In covariance mode, each state of `GetStateVector` and `PropagationSolution.Sample` carries its P in
  `StateVector.Covariance`, P0 symmetrized at the start. The state is that of every read of the solution, the
  continuous extension of the step (#961), the same as without the covariance, bit for bit, and its P that of the
  extension of the variational equations of the same step (#970). The reads of the propagated spacecraft (`GetEphemeris`,
  `GetGeometricStateRelativeTo`) carry none: read P from the solution
  ([#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955), decided by S. Guillet,
  2026-12-11; before 12.0.0 the output states, `StateVectors`, carried their P, and so did a read of the spacecraft at
  the exact epoch of one).

| Case | Exception |
|------|-----------|
| The epoch is outside the propagation (an epoch up to one tick, 100 ns, after its end reads the values at the end) | `ArgumentOutOfRangeException` |
| The propagation did not integrate the matrices (no activation, another integrator, a solution built by hand) | `InvalidOperationException` |
| `GetCovariance` or `GetExtendedCovariance` without the covariance mode | `InvalidOperationException` |
| `GetParameterSensitivity` without drag or radiation force | `InvalidOperationException` |
| `GetExtendedCovariance` without consider parameters | `InvalidOperationException` |
| `GetStateVector` on a solution built by hand | `InvalidOperationException` |

Each call allocates its result. The propagation itself allocates nothing per stage; it keeps the 13 stage Jacobians of
each accepted step for the extension of the variational equations, 13 × (18 + 3p) doubles a step (and 9 × 13 more with
process noise; 2 184 B for one parameter), in blocks of 16 steps (#970). Since 12.0.0 it computes no state on a grid
(#955): the cost of a state or of P at an epoch is paid at the call that asks for it.

### Cost

Inside an integration step, the first read of Φ, Ψ or P (the getters above) extends the step (#970): 19 evaluations of
the forces (the step again from its stored start, its first stage the acceleration the accepted step stored, #956, then
the 7 extra stages of the state's extension, 8 for the last step of a segment) and 8 of their partial derivatives, at
the extra stages, from the 13 the run kept; a later read of the step evaluates neither, a polynomial of degree 8 over
the 6 (6 + p) values of Y and the 21 of Q. A state (`GetStateVector` without the covariance) is the continuous extension
of its step (#961), the same 19 evaluations at the first read inside the step, none after, which a variational read
shares. In covariance mode, every state of `GetStateVector` and `Sample` carries its P, from the same extension; the
reads of the spacecraft, which carry none, the extension of the state alone. Before #970 every variational read inside
a step was a shortened step: 12 evaluations of the forces and 13 of their partial derivatives, 0.34 ms to 0.66 ms a
read on R2 and R4 (the design of #970, PR #977, M1); the reads of R2 and R4 every 60 s now cost 0.033 to 0.38 of that,
and every hour 0.48 to 0.91 (M3 of the design, a shared Linux x64 container, relative figures).

Measured with BenchmarkDotNet (`CovariancePropagationBenchmarks` of `IO.Astrodynamics.Performance`): one cold
propagation over one day per iteration, RK7(8) at 1e-11, P0 of 100 m and 0.1 m/s on each axis, the spacecraft of the
reference cases (100 kg, 10 m², Cd 2.2, Cr 1.5), Cd (R2) or Cr (R4) as consider parameter with a σ of 0.1 in covariance
mode. R2: LEO 400 km, EGM2008 10×10, Sun, Moon, NRLMSISE-00 drag. R4: GEO, EGM2008 70×70, Sun, Moon, the barycentres of
Mercury to Neptune, SRP. Mean ± standard deviation of 10 iterations after 2 warm-up ones, and the memory allocated per
propagation. Intel Xeon 2.10 GHz, 4 cores, Ubuntu 24.04, .NET 10.0.13, Release, library at `deb26b9`, 2026-10-24;
**informative**: a shared container is noisy (the standard deviations reach 20 %), and no test asserts a time. The
propagation then computed its output states every `OutputStep` (the second column); since 12.0.0 it computes none
(#955), and `CovariancePropagationBenchmarks` measures each case and mode with three loads of reads (`Reads`): the
propagation alone (`None`), its variational equations included in their modes, then the propagation followed by
`PropagationSolution.Sample` every hour and every minute (`Sample3600s`, `Sample60s`; `SampleStepSeconds` 3600 and 60
before the propagation alone was added), its states with their covariance in covariance mode, the same load as the
table; the figures of 12.0.0 are measured before the release.

| Case | Outputs every | Without | State transition matrix only | Covariance |
|------|---------------|---------|------------------------------|------------|
| R2 | 3600 s | 76 ± 13 ms, 0.26 MB | 653 ± 78 ms, 0.74 MB | 595 ± 38 ms, 0.76 MB |
| R2 | 60 s | 253 ± 51 ms, 1.4 MB | 762 ± 48 ms, 2.1 MB | 2046 ± 114 ms, 2.9 MB |
| R4 | 3600 s | 71 ± 15 ms, 0.26 MB | 106 ± 15 ms, 0.74 MB | 122 ± 22 ms, 0.76 MB |
| R4 | 60 s | 875 ± 44 ms, 1.4 MB | 965 ± 35 ms, 2.1 MB | 1793 ± 73 ms, 2.8 MB |

- **The dominant cost depended on the force model** in this table of 11.x. In LEO with drag (R2), the partial
  derivatives of the drag along the steps: with hourly outputs, the variational equations made the propagation 8.6
  times longer. In GEO with the 70×70 geopotential (R4), the output states: each one inside a step cost 13 evaluations of
  the 70×70 field, so outputs every minute made the propagation 12 times longer than hourly ones without the variational
  equations, 9 times with the state transition matrix only. Since 12.0.0 that cost is the cost of `Sample` at the step
  asked, each state inside a step 12 evaluations of the forces (#956), and a propagation that samples nothing does not
  pay it.
- **Covariance mode with a fine grid** added the partial derivatives of every state of the grid in this table: 2.7 times
  the state transition matrix only on R2, 1.9 times on R4, at 60 s; since 12.0.0, every state of a `Sample` in
  covariance mode carries its P, at the same cost.
- **Memory**: no allocation per step or per stage; what a sampling allocates grows with its states (each one in
  covariance mode allocates its P).
- When P is needed at a few epochs only (a time of closest approach, for example), `GetCovariance` or `GetStateVector`
  at those epochs costs only those epochs: since 12.0.0 neither a propagation nor a `Scenario` computes a grid of states
  unless `Sample` asks for one.

**Where the time of R2 goes** ([#972](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/972)).
With drag, the variational equations cost more, relative to the state alone, than without it (R4): 6.10 times against
3.18 in the measurement of the issue (12.0.0, AMD Ryzen 7 5800X), where another reference tool takes 4.72 and 3.00 times, while the
library stays 2.4 and 6.4 times faster than that tool in absolute time. The time goes to the gradient of the density, not to
∂a/∂v: ∂a/∂v is analytic and reads the density of the state once, and that density comes in the same call of
NRLMSISE-00 as the four altitudes of ∂ρ/∂h (#956). ∂ρ/∂φ and ∂ρ/∂λ, the central differences along the meridian and the
parallel of the [density gradient](covariance-propagation-provenance.md#density-gradient-step), take four more
evaluations of the model, at other latitudes and longitudes, which share nothing with it. Parts of the gradient switched
off in a local build, R2 with Φ only, one day at 1e-11 (665 steps), the best of 45 runs (Linux x64, Intel Xeon 2.10 GHz, 4
cores, .NET 10.0.16, 2026-12-14; a shared container, the runs spread by 15 %):

| R2, one day | Time | Relative to the state alone |
|---|---:|---:|
| The state alone | 46 ms | 1 |
| With Φ | 221 ms | 4.8 |
| With Φ, without ∂ρ/∂φ and ∂ρ/∂λ | 123 ms | 2.7 |
| With Φ, without ∇ρ | 90 ms | 2.0 |

The four horizontal evaluations take 44 % of the run with Φ and the altitude derivative 15 %. Each choice that would
take less time moves Φ: without the horizontal derivatives, by 2.2e-4 of its 3×3 blocks on R2 and 1.4e-3 on R5 (a HEO
with a 300 km perigee); with a forward difference in each horizontal direction from the density of the state (two
evaluations instead of four), the run takes 14 % to 16 % less time, ∇ρ moves from within 1.5e-12 to 8.2e-12 of Ridders'
derivative to 3.3e-8 of itself at 400 km (median; 9.5e-7 at most at 800 km), and Φ by 1.2e-8 on R2 and 8.6e-9 on R5 for
a step of 1e-5 |r|, while a step small enough to bring the truncation down to the rounding breaks the smoothness that
the step control of `IncludeInStepControl` needs in dense air (`DensityGradientNoiseTests`, `DenseAirStepControlTests`). The other tool by
default differentiates the density forward by 1 m along each Cartesian axis, four evaluations;
that scheme in the library costs 3.4 to 4.0
times the state alone on R2 and moves Φ by 3.7e-7 to 5.2e-7, ten times what the central differences of whole
propagations resolve (`StmValidationTests`). The library keeps its gradient (decided by S. Guillet, 2026-12-14).

The conjunction analysis with the covariance propagated to TCA costs the replay of the variational equations of both
participants up to the TCA (`ConjunctionCovarianceBenchmarks`, same machine and date): two participants on a 700 km
sun-synchronous orbit in the force model of R2, crossing 23 h after the start, propagated over one day at 1e-11 without
the variational equations; `Analyze` over a 2 h window around the crossing takes 1.71 ± 0.08 s with the covariance
propagated to TCA against 0.83 ± 0.08 s with the covariance held in RTN (`CovariancePropagation = CovariancePropagationOptions.None`), 2.1 times.
Each call allocated about 403 MB either way, so the replay adds little memory; that allocation
([#447](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/447)), the copy and sort of every
stored state at each read of a participant, went with
[#522](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/522). Measured again with the same
benchmark on 2026-12-03 (Intel Xeon 2.1 GHz, 4 cores, Linux x64), at main `11bdce8`: 3.8 ms and 4.35 MB a call held in
RTN, 0.87 s and 5.02 MB propagated; since step 19 of
[#850](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/850), whose read of the stored states
allocates its result only, 2.61 MB and 3.28 MB, the times unchanged within the noise of the runs; since 12.0.0 a read
of a participant is its solution at the epoch asked (#955). See
[Conjunction Assessment](conjunction-assessment.md#covariance-at-tca).

## Equations

With x = (r, v), a = a(r, v, t; p), G = ∂a/∂r, D = ∂a/∂v, A = [[0, I], [G, D]] and B = [0 ; I]:

| Quantity | Equation | Reference |
|----------|----------|-----------|
| State transition matrix | dΦ/dt = A Φ, Φ(t0) = I | Montenbruck and Gill, *Satellite Orbits*, 2000, chapter 7 |
| Sensitivity to the parameters | dΨ/dt = A Ψ + B ∂a/∂p, Ψ(t0) = 0 | Montenbruck and Gill, op. cit., chapter 7 |
| Process-noise covariance | dQ/dt = A Q + Q Aᵀ + B Qc Bᵀ, Q(t0) = 0 | Gelb, *Applied Optimal Estimation*, 1974, chapter 4; Tapley, Schutz and Born, *Statistical Orbit Determination*, 2004, §4.9 |
| RTN noise | Qc = R_rtnᵀ diag(q_R, q_T, q_N) R_rtn, at each stage state | Tapley, Schutz and Born, op. cit., §4.9 |
| Propagated covariance | P = Φ P0 Φᵀ + Ψc Pp Ψcᵀ + Q, then (P + Pᵀ) / 2 | Tapley, Schutz and Born, op. cit., chapter 4 |
| Extended covariance | [[P, Ψc Pp], [Pp Ψcᵀ, Pp]] | Tapley, Schutz and Born, op. cit., chapter 4 |
| Across segments | Φ = Φ_seg Φ_e, Ψ = Φ_seg Ψ_e + Ψ_seg, Q = Φ_seg Q_e Φ_segᵀ + Q_seg | Chain rule of the flow |
| Execution error at a burn | Q⁺ = Q⁻ + B L_e Bᵀ, L_e of Gates | Gates, JPL TR 32-504, 1963, §II and §III |

Ψc holds the columns of Ψ of the consider parameters and Pp = diag(σ²). The variational equations use the stages of the
state step, so they add no approximation beyond the integrator. The [provenance page](covariance-propagation-provenance.md)
gives the implementation, the tests and the citation status of each equation.

## Modeling Assumptions

- **Linear propagation.** P is the linear propagation of the deviations, valid while they stay small against the
  non-linearities of the dynamics. Measured against a Monte Carlo of 5000 runs, with P0 of 100 m and 0.1 m/s on each
  RTN axis in LEO (R1 two-body at 700 km, R2 at 400 km with drag, R3 sun-synchronous with SRP):
  - For about one revolution, P is the covariance of the deviations along every direction of the state, and the
    distribution is Gaussian with covariance P. The ratios of the sample variance to the variance of P stay within
    the sampling noise up to 1 h to 2.2 h depending on the case, and the Kolmogorov-Smirnov test of the Mahalanobis
    distances passes up to 1.67 h to 2.33 h.
  - Beyond about one revolution, P is only the linear covariance. Along one direction of the state the sample
    variance grows away from P: about 1.15 times at one revolution, 350 to 610 times at 6 h, 1.3e6 to 2.4e6 times at
    24 h (2.2 and 87 with Cd sampled). Every element of P in inertial axes still agrees with the sample covariance
    within the noise of its estimator up to 24 h, but that noise is set by the along-track variance, which hides the
    thin directions of P.
  - The position, what a collision probability projects on the encounter plane, holds longer: its variances agree
    with the Monte Carlo up to 6 h. At 24 h one direction of the position has 3.3 to 5.0 times the variance of P (the
    radial variance alone 1.08 to 1.17 times). For this P0 a collision probability computed with P more than a few
    hours before the encounter therefore rests on a covariance that underestimates the spread in part of the
    encounter plane; how much this moves the probability is measured with the conjunction analysis (step 10).
  - The departure is the curvature of the orbit. The along-track spread lies on the curved orbit, so the samples sit
    below the straight line of the linear model, by a mean radial offset of about −E[δT²] / (2 r): −104 m at 24 h for
    R1, against −102 m predicted. P is very thin across that curve, so a few metres of curvature move the
    Mahalanobis distances far beyond their spread.
  - The curvature term scales with the along-track variance over the radius, σ_T² / r, and σ_T grows mainly with the
    velocity uncertainty (0.1 m/s here): a smaller P0 should delay the departure, which has not been measured.
  - Figures and tests: [Validation](../guides/validation.md#state-transition-matrix-and-covariance), published before
    the constants of the geopotential of [#410](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/410).
- **Open-loop maneuvers.** An impulsive maneuver applies its nominal ΔV at its epoch; its firing time is not
  differentiated with respect to the state, so Φ and Ψ are continuous at the burn. That is the covariance of a burn
  executed as commanded, with its execution error (Gates). A maneuver that retargets its ΔV from the state it finds,
  as `ApogeeHeightManeuver` does at its perigee, removes part of the deviation: in the eclipsing LEO case of the
  validation, Φ after the burn differs from that of the retargeted maneuver by 0.23 to 0.48 per block (Φ against the
  open-loop reference: 3.2e-8 at most per block).
- **P0 at the date of the state.** `Propagate` takes the covariance at the date of the state, whatever that date, and Φ and Ψ count
  from there in both directions ([A state inside the window](propagators.md#a-state-inside-the-window)); with
  `PropagationOptions.CarryInitialState` false, at the start of the window only. From a later state,
  `Spacecraft.PropagateBackward` carries the state and its covariance back to the start, P = Φ P0 Φᵀ + Ψc Pp Ψcᵀ with Φ and
  Ψ counted from the epoch of the state, without process noise ([Going back in time](propagators.md#going-back-in-time)). A
  covariance carried there and back over 3 days comes within 3e-5 of its standard deviations in LEO at the default tolerance.
  It takes a covariance written with enough digits: with few, the matrix found can be indefinite, which a run forwards refuses.
- **No process noise by default.** Without it, P = Φ P0 Φᵀ + Ψc Pp Ψcᵀ ignores the unmodelled accelerations and is
  usually optimistic.
- **Constant consider parameters**, independent of the initial state and of the noise.

### RTN axes of the process noise along an arc

The propagated Q integrates the noise with the RTN axes of each stage state, so the axes turn with the orbit along the
arc. A filter that applies the discrete form of Tapley §4.9 between measurements, `Q = [[Δt³/3 Qc, Δt²/2 Qc], [Δt²/2 Qc,
Δt Qc]]`, holds them fixed at the start of the arc. The difference is first order in the arc, since the axes turn at the
orbital rate: in LEO 400 km with `q_T` alone, 0.8 % over 10 s, 4.8 % over 60 s, 9.5 % over 120 s. With the same Qc held
fixed in inertial axes, the two agree to second order (`RtnProcessNoiseTests`). Neither form is wrong: they model
different noises, and the comparison of a propagated covariance with a filter covariance should take this into account.

GMAT R2026a applies that discrete form at every integration step. Over one day, its Q departs from the propagated one by
2.35e-4 at a step of 20 s, then by half as much at each halving of the step, and its first-order limit is the propagated
Q to 1e-8 (LEO 700 km two-body) and 2.7e-8 (LEO 400 km, EGM2008 10×10, Sun, Moon): the propagated Q is the limit of the
discrete form along the arc ([Validation](../guides/validation.md#against-gmat-h2)).

## Execution Error of an Impulsive Maneuver

`ImpulseManeuver.ExecutionError` (`ManeuverExecutionError`, namespace `IO.Astrodynamics.Maneuver`) describes the error of
the burn by the model of Gates, four independent zero-mean Gaussian errors:

| Parameter | Error | Unit |
|-----------|-------|------|
| `ResolutionSigma` (σ_r) | Fixed magnitude error, along ΔV | m/s |
| `ShutoffSigma` (σ_s) | Magnitude error proportional to \|ΔV\| | dimensionless |
| `AutopilotSigma` (σ_a) | Fixed pointing error, on each axis perpendicular to ΔV | m/s |
| `PointingSigma` (σ_p) | Pointing error proportional to \|ΔV\|, on each axis perpendicular to ΔV | rad |

```csharp
// Inputs: earth (CelestialBody), epoch (Time), engine (Engine)
var maneuver = new ApogeeHeightManeuver(7000000.0, engine, epoch, TimeSpan.Zero, earth)
{
    ExecutionError = new ManeuverExecutionError
    {
        ResolutionSigma = 0.01, ShutoffSigma = 0.002, AutopilotSigma = 0.005, PointingSigma = 0.001
    }
};
```

- L_e = (σ_s² − σ_p²) v vᵀ + (σ_r² − σ_a²) v vᵀ / V² + (σ_p² V² + σ_a²) I, with v the commanded ΔV and V = |v|: along ΔV
  σ_r² + σ_s² V², across it σ_a² + σ_p² V² on each axis.
- A ΔV of exactly zero adds no error: the engine burns nothing, and the model is not defined there. Any non-zero ΔV takes
  the whole model, the fixed terms included.
- The error acts only in covariance mode, added to the velocity covariance at the burn. Otherwise it is ignored and costs
  nothing. The trajectory always follows the commanded ΔV.

## An Initial Covariance Without Activation

When the initial orbital parameters carry a covariance and the propagation is not activated
(`CovariancePropagationOptions.None`, or Auto with `CarryInitialState` false and a covariance at another epoch than the start of
the window), the covariance stays on the
initial orbital parameters, the states of the solution carry none, and no partial derivative is evaluated: the propagation costs
and allocates the same as without the initial covariance, and gives the same states bit for bit
(`CovariancePropagationApiTests.WithoutActivation_*`, `CovarianceAllocationTests`).

## An Initial Covariance Indefinite From Rounding

The propagation checks the initial covariance P0 on its correlation matrix C = D^(-1/2) P0 D^(-1/2), D = diag(P0), so
that the check does not depend on the units: each asymmetry within 1e-12 of √(P_ii P_jj), the smallest eigenvalue of C
at least −1e-12 of its trace. A covariance that fails is rejected with `InvalidOperationException`, never corrected:
the user asks for this covariance to be propagated, and `PropagationSolution` has no channel to report a correction.
Rounded values can make a covariance indefinite, for example a correlation of −1 written as −1.0001 in a message.

`StateVector.WithRemediatedCovariance()` remediates such a covariance, explicitly, before the propagation. It is the
remediation of the [conjunction analysis](conjunction-assessment.md#covariance-at-tca), the same code and the same
tolerances: eigenvalue clipping (D. T. Hall, M. D. Hejduk, L. C. Johnson, *Remediating non-positive definite state
covariances for collision probability estimation*, AAS 17-567, 2017; confirmed by S. Guillet, 2026-10-18), on the
correlation matrix:

- C' = V max(Λ, 0) Vᵀ, the negative eigenvalues of C = V Λ Vᵀ set to zero, then P'_ij = C'_ij √(P_ii P_jj);
- the covariances of a zero variance set to zero;
- the result symmetric to the bit and accepted by the check of the propagation.

```csharp
// Inputs: state (StateVector), clock (Clock), window (Window), bodies (CelestialItem[])
var remediation = state.WithRemediatedCovariance();
if (remediation.Remediated)
    Console.WriteLine($"Smallest eigenvalue of the correlation matrix: {remediation.SmallestCorrelationEigenvalue:E3}");

var spacecraft = new Spacecraft(-1001, "SAT", 100.0, remediation.State, 1000.0, clock);
var solution = spacecraft.Propagate(window, new PropagationOptions
{
    ThirdBodies = bodies,
    CovariancePropagation = new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance }
});
```

| Covariance of the state | Result |
|------|--------|
| Accepted by the propagation | `Remediated` false, `State` the state itself, its covariance untouched |
| Symmetric within the tolerance, finite, non-negative variances, not positive semi-definite | `Remediated` true, `State` a new state with the same position, velocity, observer, epoch and frame, and the remediated covariance |
| None, not 6×6, a value that is not finite, a negative variance, an asymmetry beyond the tolerance, a defect deeper than the bound below | `InvalidOperationException`, with the reason: rounding does not explain it |

- `SmallestCorrelationEigenvalue` is that of the correlation matrix of the covariance given, over its positive
  variances: negative when it was remediated.
- The depth of the defect is bounded ([#443](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/443), decided by S. Guillet, 2026-11-17; the two frames and the bound of 1e-3, decided by S. Guillet, 2026-11-18), for this method and the
  conjunction analysis alike (`CovarianceChecks.RemediationDepthBound`): the smallest eigenvalue of the correlation matrix
  must be at least −1e-3 of its trace (its number of positive variances) in the frame of the state, or in the RTN frame
  of the state, the frame of the covariances of a CDM. Rounding each element of a positive semi-definite covariance to 4
  significant digits, the form of the CDM's covariances (CCSDS 508.0-B-1, confirmed by S. Guillet, 2026-11-18), moves each
  correlation by at most 2u/(1 − u), u = 5e-4, and so the smallest eigenvalue by at most 5 × 2u/(1 − u) = 5.0e-3, 8.34e-4
  of the trace 6 (Weyl's inequality), in the frame it was rounded in; measured 1.5e-4 at worst over 6000 covariances of
  LEO and GEO (Clohessy-Wiltshire propagations over up to 7 days of covariances of ranks 1 to 6, rounded in RTN or in the
  frame of the state) and 2.1e-4 by an adversarial search. A rotation to another frame does not preserve this depth: the
  same covariances rounded in RTN and rotated to the frame of the state reach −0.11 of the trace there, hence the second
  frame. A correlation of −1.01 in RTN (1.67e-3 of the trace) is refused, as −10 (5.5 times the values changed before
  11.0.0); −1.0001 changes the covariance by 7.1e-5 of √(P_ii P_jj), remediated. The analysis holds a refused covariance
  in RTN, as its other refusals, unflagged. A covariance rounded to 3 digits or fewer may be refused: remediate it
  yourself, or give it at its full precision.
- The clipping is made in a frame where the depth passes the bound: the frame of the state, the frame in which the
  propagation takes P0, when it passes there (bit for bit as before 11.0.0); otherwise the RTN frame of the state, the
  result rotated back to the frame of the state (adversarial review of #443: clipped in the frame of the state, a
  covariance rounded in RTN whose depth there reached −0.75 of the trace changed by up to 2.9 √(P_ii P_jj), +26 % on a
  σ_N). Clipped in RTN, 83 such covariances of LEO and GEO changed in RTN by 4.4e-4 of √(P_ii P_jj) at worst, the size of
  their rounding; a correlation moves by at most the largest clipped eigenvalue, 6e-3 within the bound. The clipping
  depends on the axes: the same covariance clipped in RTN and in the frame of the state comes out different, by 4.2e-5
  of √(P_ii P_jj) for a correlation of −1.0001. A covariance known in RTN (a CDM) is given to the state in its inertial
  frame (`RotateCovarianceFromRtn`), then remediated, as the analysis does.
- The conjunction analysis, given the remediated state, propagates the same covariance bit for bit as when it
  remediates the original state itself, but does not raise `EncounterQualityFlags.CovarianceRemediated`: the covariance
  it is given is valid.
- One 6×6 eigendecomposition, about 18 µs and 7.6 kB, once before the propagation.

## Ephemeris Files

The SPK written by `Spacecraft.WriteEphemeris` holds positions and velocities only: the covariance is not written. The
ephemeris queries of the spacecraft (`GetEphemeris`, `GetGeometricStateRelativeTo`, the solution read at the epoch asked,
[The trajectory](spacecraft.md#the-trajectory)) and SPICE reading the SPK carry no covariance. The covariance is read from
the `PropagationSolution`: `GetCovariance`, `GetStateVector` and `Sample`, at an impulse the covariance after the burn
with its execution error ([#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955), decided
by S. Guillet, 2026-12-11; before 12.0.0 the stored states carried it, every one of them, and a read of the spacecraft at
the epoch of one returned it, [Impulses, arcs and tables](spacecraft.md#the-stored-states-across-an-impulse)). An OEM
export with covariance is planned for a later release.

## In the Conjunction Analysis

`ConjunctionAssessment.Analyze` and `AnalyzeAll` propagate the covariance of a participant propagated in RK7(8) whose
initial state vector carries a covariance at the start of the propagation: they read it from the solution in covariance
mode, or replay the variational equations along the steps of a solution propagated without the covariance (without the
variational equations, or with the state transition matrix only), up to the last TCA
(`ConjunctionAnalysisOptions.CovariancePropagation`, on by default). The replay gives the values of a propagation run
with the covariance from the start, bit for bit, and does not change the solution. See
[Conjunction Assessment](conjunction-assessment.md#covariance-at-tca) and, for the avoidance options propagated from the
covariance at their burn, [Avoidance Studies](avoidance.md).

## Thread Safety

The evaluations of a solution (the getters above) run under the lock of the forces of its
propagator, one per instance, shared by the solutions of all its runs and held by each run (#782; a lock per solution
before). They evaluate the forces of their propagation, its own geopotential field included. See [Thread Safety](../guides/thread-safety.md).

## See Also

- [Covariance Provenance](covariance-propagation-provenance.md)
- [Propagators](propagators.md)
- [Integrators](integrators.md)
- [Impulse Maneuvers](impulse-maneuvers.md)
- [StateVector](state-vector.md)
