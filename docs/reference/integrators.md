# Integrators

Integrators advance spacecraft state through time under configured force models. Both integrators share a common interface and produce dense-output records.

## IIntegrator Interface

| Method | Description |
|--------|-------------|
| `Initialize(StateVector)` | Set the observer, the frame and the epoch of the evaluations, and reset every state a run depends on (step, step-control history, event bookkeeping); called by every `CentralBodyPropagator` constructor, at the start of every run and after each event |
| `IntegrateSegment(pos, vel, baseEpoch, duration, eventDetectors)` | Advance state, returning `IntegrationResult` |

`IntegrationResult` contains the completed `PropagationSegment` and optional event information (`IntegrationEvent`) if a detector triggered during the segment; both are read-only record structs (11.0.0: their properties had public setters before).

A custom integrator collects the `AcceptedStep` values of its segment and builds the segment once, with
`new PropagationSegment(baseEpoch, steps)`, which copies them, or `new PropagationSegment(baseEpoch)` for a segment of no
step (decision 55 of #668, decided by S. Guillet, 2026-11-23,
[#796](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/796)): a segment cannot be changed from
outside the library, its `AddStep`, its constructor with a step count, its Hermite interpolation and the
`UpdateStateVector` of `Integrator` being internal since 11.0.0, so a published solution cannot be changed. Before, an
integrator filled the segment with the public `AddStep`, which also extended a published solution.

The `durationSeconds` of `IntegrateSegment`, `PropagationSegment.DurationSeconds`, the `CumulativeTime` and `StepSizeSeconds` of an
`AcceptedStep` and the time of an event count the seconds of the time argument of the propagation: TT about the Earth,
TDB about any other central body ([#501](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/501),
[Time & Windows](time-and-windows.md#the-time-argument-of-a-propagation)). The base epoch and the epochs the forces
receive are TDB labels. The two built-in integrators map the seconds to the epochs through the time argument the
propagator sets on them. A custom integrator, a bare `IIntegrator` or a subclass of `Integrator` whose
`IntegrateSegment` builds its own epochs from `baseEpoch`, keeps TDB seconds about the Earth too: its forces are then
evaluated up to 3.4e-10 relative in time from the instants of the propagation.

A `durationSeconds` of zero gives a segment of one step of zero length, which holds the start state: the propagator asks for it
after an impulse executed with no time left, so that the solution ends with the state after the impulse
([#575](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/575)). A custom integrator that
returns no step for it gets that step from the propagator, with the acceleration of its forces for a subclass of
`Integrator`, the end acceleration of the previous segment for a bare `IIntegrator` (a step of zero length is never
interpolated).

The cancellation token of a propagation ([Propagators](propagators.md#cancellation)) is read by `VVIntegrator` and
`RK78Integrator` at each accepted step, through an internal hook the propagator sets for its run, so the interface does
not change (R28 of #668); a custom integrator, a bare `IIntegrator` or a subclass of `Integrator`, is stopped by the
propagator between its segments, never inside one.

The event detectors a custom integrator receives serve the run that called it only (decision 95 of #668, decided by
S. Guillet, 2026-11-24): the run disarms every detector it built when it ends, completed, stopped or thrown, and a
detector kept past it throws `InvalidOperationException` from `Evaluate` and `HandleEvent`, changing nothing
([Event Detection](event-detection.md#the-maneuver-detector)). This holds for the calls that start after the end of the
run: a call already in progress when the run ends completes (decision 98 of #668, decided by S. Guillet, 2026-11-24), so
an integrator that keeps a detector past its `IntegrateSegment` call, against this contract, can still change the
spacecraft after the run; no lock is added. A detector executes its impulse once at most for calls that do not overlap (decision 97
of #668, decided by S. Guillet, 2026-11-24): once its `HandleEvent` has executed the impulse, or started to and thrown,
it throws in the same way within the run, so a custom integrator leaves `HandleEvent` to the propagation, which calls it
once per event and never after the execution; an integrator that calls `HandleEvent` on the event it returns makes the
propagation's own call throw, so the run throws rather than burning twice. An integrator that executes an event and
hides it (returns no event) breaks this contract: the propagation takes a result without an event for the end of its
window, and the run returns incomplete, its solution stopped at that event.

## AcceptedStep

Both integrators record `AcceptedStep` entries containing position, velocity, and acceleration at the start and end of each step. These records enable cubic Hermite interpolation between steps (internal since 11.0.0), which is exact at the step ends only.

Between the steps, the states of a propagation depend on the integrator:

- **Velocity-Verlet**: cubic Hermite interpolation of the accepted step.
- **RK7(8)**: the continuous extension of the accepted step that contains the epoch ([#961](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/961), decided by S. Guillet, 2026-12-12; [The continuous extension](#the-continuous-extension-of-rk78)), with the accuracy of the integrator. `PropagationSolution.GetStateVector` and `Sample`, the reads of the propagated spacecraft, its attitude laws and the samples of its SPK read it. The cubic Hermite interpolation is off by up to about 100 m in LEO at the default tolerance, because its error grows as the fourth power of the step size (#363). Inside a run, the location of the events and the state the propagation restarts from after a maneuver keep a shortened RK7(8) step from the start of the accepted step (#363), and so do the burn state of an avoidance option ([Avoidance](avoidance.md)), so that an option is the propagation with its burn, and the variational values of both (Φ, Ψ, Q and the cross covariance of the burn, [#970](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/970), D3); a read at the event that ends a segment is the state the propagation restarted from, so the jump of the reads across an impulse is its ΔV. Φ, Ψ, Q and the covariance read at an epoch are the extension of the variational equations of the step ([below](#the-extension-of-the-variational-equations)), so a read in covariance mode takes its state and its P from one extension.

### The continuous extension of RK7(8)

A step of RK7(8), the Prince-Dormand RK8(7)13M pair, gets P. Stone's interpolant of order 8 (#961, D1). It evaluates 8 stages beyond the 13 of the step:

- the first is f(t + h, y₁), the acceleration at the end of the step, which the next accepted step of the segment stored at its start, so it is evaluated only for the last step of a segment;
- the other 7 are evaluated at c = 0.311, 0.39, 0.075, 0.41, 0.40, 0.30 and 0.67 of the step.

A read inside the step is then a polynomial of degree 8 in θ = (t − t_k)/h_k, in seconds of the time argument (TT about the Earth). It meets every order condition up to order 8. It gives y₁ at θ = 1, and its derivative is h f₀ at θ = 0 and h f(t + h, y₁) at θ = 1, so the extensions of two consecutive steps join in position, velocity and first derivative.

- **When.** At the first read inside a step (D2): the step is computed again from its stored start, bit for bit the accepted step (12 evaluations of the forces, its first stage the stored acceleration), then the 7 extra stages, 8 for the last step of a segment. The run is unchanged, bit for bit and in time, and builds nothing of the extension: the 8 extra stage states are built at the first extension of a step ([#965](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/965); before, at the start of every run and in the dynamics of every solution, 11.6 KB a propagation). A later read of the step evaluates no force.
- **How it is summed.** The columns 4 to 8 of the polynomial are summed on the stage derivatives relative to the line through stages 1 and 14, kᵢ − k₁ − cᵢ (k₁₄ − k₁): their weights sum to zero, and to zero against c, so the sum does not cancel the weights of the columns, up to 1.1e4, which left a rounding floor of nanometres on a slow pass of the conjunction analysis (point 7 of #961).
- **Threads** (D4). The extension is computed under the lock of the forces of the propagator, then published to the segment; a later read of the step takes no lock and runs in parallel with the other reads, and with a running run of the instance. A read is a function of its step alone, whatever the reads before it and their threads.
- **What it holds.** The extension of a step is kept by its segment: 12 vectors, the columns r₃ to r₈ of its polynomial in position and velocity, about 320 B a step read (D3).
- **Its accuracy** (the design of #961, M2: 24 h, EGM2008 10×10, Moon and Sun). Against the solution of the same dynamics converged by sub-steps from the start of the step, a read is within the error of the step's own end, 0.80 to 0.95 of it. The one exception measured is LEO with NRLMSISE-00 drag and SRP at 1e-11, where the shortened step was above it too. It is 1.3 to 1.6 times the error of the shortened step, which started from the same state.
- **What moved.** Compared with the shortened step that read inside a step before #961 (11.4.0's `GetStateVector`), a read inside a step moves by at most 39 µm (LEO), 75 µm (HEO) or 0.22 mm (GEO) at 1e-9, and 0.3 µm to 2.1 µm at 1e-11. The reads at the step ends, and the propagation, do not move.
- **Its cost.** A read of an extended step is about 0.3 µs, where a shortened step costs 10 µs to 58 µs; the first read of a step costs 19 evaluations of the forces, where a shortened step costs 12.
- **At the end of the run** ([#980](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/980), design PR [#986](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/986), D1 (d), decided by S. Guillet, 2026-12-15). Within one tick (100 ns) before the end of the run, no extension is computed.
  - **Why reads land there.** About the Earth a run starts at the TDB label of the start of its window and lasts the TT seconds of the window as given. So on a window given in UTC, TT, TAI or GPS, the label of its end (`PropagationSolution.Window.EndDate`) and its end as given land within a tick of the end of the run. Which side depends on the sub-tick roundings of the two labels: 2.6e-8 s before the end on the LEO of `RK78Benchmarks`. With several segments, a read can also land within an ulp of the end on any window.
  - **What a read there is.** The instant asked, from the values the last step stored at its end. The state is its Taylor expansion of order 2, r + v δ + a δ²/2 and v + a δ, with a the acceleration stored at the end. Φ, Ψ, Q, P and the extended covariance take their first-order kinematic step: the position rows move by δ times the velocity rows.
  - **Its accuracy.** Within an ulp of the extension at the same instant: 1.5e-10 m and 1.1e-13 m/s, and 5.6e-14 of the largest term of P (`Rk78WindowEndReadTests`).
  - **What is unchanged.** The tick after the end still reads the values at the end. Velocity-Verlet keeps the Hermite of its last step, and a segment ended by an event keeps its rule.
- **The source.** P. Stone, Maple worksheets on interpolation for Runge-Kutta schemes, `RKinterp8c.mws`, confirmed by S. Guillet, 2026-12-14. The coefficients are those rklib (J. Williams, BSD-3) carries in `src/rklib_variable_dense.f90`, checked against the order conditions with the tableau of the library ([provenance](covariance-propagation-provenance.md#the-continuous-extension-of-rk78)).

### The extension of the variational equations

The variational equations of a propagation in RK7(8), Y = [Φ | Ψ] and Q ([Covariance propagation](covariance-propagation.md)), get the same interpolant ([#970](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/970), decided by S. Guillet, 2026-12-14, design PR [#977](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/977); D6 of #961, which kept them a shortened step, reversed). It is applied to Y and Q on the 13 stages of the step and the 8 extra stages of the state's extension: the derivative of a stage is A(xₛ) Yₛ + [0 | B ∂a/∂p(xₛ)] for Y, and A Q + Q Aᵀ + B Qc Bᵀ for Q, stage 14 taken at the stored end values. A read of Φ, Ψ, Q or P inside a step is then a polynomial of degree 8 in θ, of the order of the state's, and Φ at θ is the Jacobian of the state the extension gives at θ with respect to the start of the step, up to the accuracy of the partials: the same recurrence, differentiated.

- **When** (D2). The run keeps the 13 stage Jacobians of each accepted step (∂a/∂r, ∂a/∂v, ∂a/∂p and, with process noise, Qc: 13 × (18 + 3p) doubles, 2 184 B a step for one parameter), in blocks of 16 steps, so that no array of them limits the steps of a segment. The first variational read inside a step computes the step again from its stored start (12 evaluations of the forces), the extension of its state (7 more, published to the segment when no read had computed it), then the 8 stage Jacobians of the extra stages; a later read of the step is the polynomial. The run is unchanged, bit for bit, the Jacobians it keeps being those it computed.
- **The restart** (D3). The values a run restarts from keep the shortened step, as the state's: those at an event, in the run and in the replay of the conjunction analysis, a read at or after the event that ends a segment, and the burn of an avoidance option, whose state, P and cross covariance with the consider parameters come from one shortened step.
- **Threads** (D4). The extension is computed under the lock of the forces of the propagator and published to the segment; a read of a step boundary or of an extended step takes no lock, its buffers its own, and does not wait for a running run of the instance.
- **What it holds.** 7 columns of the polynomial per extended step, r₂ to r₈ of the 6 (6 + p) values of Y and, with process noise, the 21 of Q: 2 352 B for one parameter, 1 176 B more with Q.
- **Its accuracy.** Against the same dynamics converged by 32 sub-steps from the start of the step (`VariationalExtensionTests`), as the position error of the 1-σ perturbations of the benchmarks (100 m, 0.1 m/s, 0.1 on a coefficient), the extension is within the error of the step's own end on the reference cases R1, R2, R4 and R5 over six hours at 1e-9 and 1e-11, 0.19 to 0.61 of it over Linux x64, Windows x64 and macOS arm64, but on R5 at 1e-11 (the HEO of 300 km perigee with drag), 1.20 of it on all three, where the shortened step, the read of 12.0.0, was 0.40 of it; that accuracy is accepted, the case checked by its absolute record alone (decided by S. Guillet, 2026-12-14). Over a day (the design, M2), it is 0.80 to 1.02 of it on R2, R4 and the LEO and HEO of #961.
- **What moved.** Φ, Ψ, Q and P read inside a step, by the difference of the two errors: on the benchmarks' cases over a day, 8.7e-10 m to 5.5e-6 m on the 1-σ perturbations and at most 1.1e-7 of the scale of P (M2); the Pc of the conjunction analysis with the covariance propagated to TCA by 1e-14 to 3e-10 relative. The values at step ends, the runs and the states do not move.
- **Its cost.** The reads every 60 s of R2 and R4 over a day cost 0.033 to 0.38 of those of the shortened step, and every hour 0.48 to 0.91 (M3 of the design, a shared Linux x64 container, relative figures); a later read of an extended step evaluates neither the forces nor their partials.

The solution is the trajectory of the propagated spacecraft under both integrators ([#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955), decided by S. Guillet, 2026-12-11; [The trajectory](spacecraft.md#the-trajectory)): a read of the spacecraft is the state of the solution at the epoch asked, rotated to ICRF. Within the light time of a corrected read beyond the ends of the solution, RK7(8) takes shortened steps from the end of the last accepted step, its end acceleration as first stage, and back from the start of the first, each sub-step no longer than the accepted step it continues; Velocity-Verlet takes its own steps; an integrator outside the library extrapolates the cubic Hermite of its last step.

## VVIntegrator

`VVIntegrator` is the fixed-step symplectic integrator using the Velocity-Verlet scheme. The options path builds one
per run from `VVIntegratorOptions` (`PropagationOptions.Integrator`); a `CentralBodyPropagator` built without an
integrator runs RK7(8) at its defaults (`RK78IntegratorOptions.Default`, R07 of #668).

| Constructor | Description |
|-------------|-------------|
| `VVIntegrator(TimeSpan deltaT)` | Fixed step, without forces: no propagator adds forces to an integrator it is given, so add them with `AddForce` first (a propagator given one without forces integrates a straight line) |
| `VVIntegrator(IEnumerable<ForceBase> forces, TimeSpan deltaT, StateVector initialState)` | Fixed step, forces given directly, initialized at `initialState`; a propagator it is given to initializes it again with the initial state of the propagation at construction and at the start of every run, which replaces `initialState` (#782, decision 23 of lot L4) |

| Property | Description |
|----------|-------------|
| `DeltaT` | The configured step (`TimeSpan`); its seconds and their half, the internal `DeltaTs` and `HalfDeltaTs`, public before 11.0.0 (R06 of #668) |

- Symplectic: conserves energy over long durations for conservative systems.
- Second order: the global error grows with the square of the step (see below), with drag too: the acceleration at the
  end of a step is evaluated with the predicted end velocity v + h a (#439; the half-step velocity, before 11.0.0, made it
  of first order with a force that depends on the velocity).
- Event detection occurs at step boundaries only (no sub-step refinement); the step that holds an event is integrated
  again to the tick of the label of its end, the state the next segment starts from (#572).
- Its steps are reserved exactly, and a step whose steps no array can hold is refused when the propagator is built
  (#864) and by every run before its re-arm (#924); see [The buffers of a segment](#the-buffers-of-a-segment).
- Its solution is kept as that of RK7(8) since 12.0.0, and the spacecraft reads it
  ([#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955); before, it was not kept and the
  reads interpolated the output states): 160 B per step, 13.8 MB for a spacecraft-day at the default step of 1 s, kept
  until the next propagation. At the epochs of the former outputs its reads are those outputs, bit for bit.

```csharp
var integrator = new VVIntegrator(TimeSpan.FromSeconds(1.0));
```

## RK78Integrator

!!! tip "Choosing an integrator"
    `RK78Integrator` is the default choice for high-fidelity work. Prefer `VVIntegrator`
    when a fixed step and symplectic energy behaviour matter more than accuracy per step.

`RK78Integrator` implements the Prince-Dormand 7(8) method: a 13-stage, 8th-order integrator with an embedded 7th-order error estimate for adaptive step control.

### Adaptive Constructor

| Parameter | Type | Default | Description |
|-----------|------|---------|-------------|
| `absoluteTolerance` | `double` | `1e-9` | Absolute error tolerance |
| `relativeTolerance` | `double` | `1e-9` | Relative error tolerance |
| `initialStepSizeSeconds` | `double` | `60.0` | Initial step size (s) |
| `minStepSizeSeconds` | `double` | `1e-6` | Minimum allowed step size (s) |
| `maxStepSizeSeconds` | `double` | `86400.0` | Maximum allowed step size (s) |
| `safetyFactor` | `double` | `0.9` | PI controller safety factor |
| `minFactor` | `double` | `0.2` | Minimum step-size reduction factor |
| `maxFactor` | `double` | `5.0` | Maximum step-size growth factor |

### Fixed-Step Constructor

```csharp
var fixedStep = new RK78Integrator(fixedStepSizeSeconds: 30.0);
```

When created with a fixed step size, `AdaptiveMode` is `false` and the integrator uses constant steps.

### The buffers of a segment

Each segment stores its accepted steps (160 B each) and, with the variational equations, Y = [Φ | Ψ] and Q at each step
(36 to 48 doubles, and 21 more with process noise), in arrays that grow by doubling. Their initial capacity is the
duration of the segment over the current step (the initial step at the start and after each event), at most 4096 steps,
plus 16, in adaptive mode, and the duration over the fixed step plus 2, at most 65536 steps, in fixed mode
([#768](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/768)): any initial step runs, its
memory following the steps taken, and a propagation whose estimate is below these bounds (a day from the 60 s default:
1440 steps) keeps the capacity of 11.0.0. The capacity does not enter the arithmetic, so the results do not depend on it.
In fixed mode, a window whose steps, ⌈duration / step⌉, an array cannot hold (more than about 2.1e9 steps, or 2.1e9
doubles of Y or Q) is refused when the propagator is built, before a run re-arms the spacecraft, with an
`ArgumentException` naming `options` (`integrator` for the constructor of an integrator instance), the fixed step, the
duration and the step count: 1e-5 s over a day, or over 600 s with Φ. `IntegrateSegment` refuses such a segment too
(`durationSeconds`), before any step. Until #768 was fixed the adaptive estimate was not bounded: an initial step of
1e-5 s over 600 s asked for 9.6 GB of steps, and with Φ threw `OverflowException` (2e-4 s: `OutOfMemoryException`), and
over a day threw `ArgumentOutOfRangeException` before any step.

Velocity-Verlet stores its accepted steps the same way and reserves their exact count, the duration of the segment over
the step plus 2, computed in double
([#864](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/864), decided by S. Guillet,
2026-12-05), which it takes, up to a step of rounding, unless an event ends the segment (beyond about 1e8 steps the sum
of its steps can drift by a few steps and the list grows): its memory is the run's, 160 B per step (13.8 MB for a day at
the default 1 s step), and the results are bit for bit those of before. The rule bounds the count, not the memory: a
step of 1 µs over 600 s, 6e8 steps, still reserves 96 GB and fails with `OutOfMemoryException` after the re-arm; keep a
step of the order of a second. A window whose steps, ⌈duration / step⌉, an array cannot hold (more than about 2.1e9) is
refused as in fixed mode, when the propagator is built, before a run re-arms the spacecraft, with an `ArgumentException`
naming `options` (`integrator` for the constructor of an integrator instance), the step, the duration and the step
count, and by `IntegrateSegment` (`durationSeconds`) before anything is allocated. Until #864 was fixed the count was
taken in `int`: a step of one tick over a day threw `ArgumentOutOfRangeException` (`capacity`) after the re-arm, before
any step.

Every run checks the same rule again before it re-arms the spacecraft, whatever the subclass of `PropagatorBase`, on the
duration its first segment is given, the longest of the run, so that no segment of a run is refused after the re-arm
([#924](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/924)): it is the last of the run's
checks, after the mass of [#813](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/813) and
before the token ([Propagators](propagators.md#propagation-loop)), and `Propagate` throws the `ArgumentException`
naming `integrator`, the parameter of the constructor of `PropagatorBase` that took it. A `CentralBodyPropagator` is
refused by its constructor first (`options`, or `integrator`), so its runs meet it only in theory: its constructors
measure the window as the seconds of its time argument between its TDB labels, within a tick of the first segment's in
TT, the same in TDB. Until #924 was fixed only those constructors checked: a subclass of your own met the refusal of its
first segment, by `IntegrateSegment`, after the re-arm, the spacecraft left re-armed and partial. A segment that
`IntegrateSegment` refuses has accepted no step, in RK7(8) as in Velocity-Verlet since #864: before #924 RK7(8) checked
its capacity before it reset the end of its last accepted step, which a run never reached (the first segment of a run
starts from a fresh count, and no later segment is longer than the first), only a call of `IntegrateSegment` of your own
before the integrator is given to a propagator.

`Scenario.Simulate` checks the rule for every spacecraft before anything runs
([#923](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/923)): on the integrator its options
build and the window, with the doubles per step of the variational equations the spacecraft's run would enable (36 to 48:
6 (6 + p) for the parameters Cd and Cr of its forces, when the covariance is asked for, or under Auto when the initial
orbital parameters carry one at the start of the window), read only where they can decide, beyond about 4.5e7 steps
(`Array.MaxLength` / 48); its `ArgumentException` names `options`, as the propagator of that run, spacecraft by
spacecraft before the mass check and before the token, ahead of the other refusals of that run, which its propagator
makes before its own check of the step ([Propagators](propagators.md#propagation-loop)). Until #923 was fixed the
scenario met the refusal of the first spacecraft's propagator after it had set `IsSimulated` false and propagated its
stars again.

### Properties

| Property | Description |
|----------|-------------|
| `AbsoluteTolerance` | Configured absolute tolerance |
| `RelativeTolerance` | Configured relative tolerance |
| `AdaptiveMode` | `true` for adaptive PI control, `false` for fixed step |

### Key Features

- **Adaptive PI step control**: Adjusts step size to maintain error within tolerances.
- **The error norm of the state**: Hairer, Nørsett and Wanner's per-component norm, each component's embedded error
  against `atol + rtol max(|y0_i|, |y1_i|)`, the largest of the six, wherever the central body dominates the state.
  Where a third body dominates it (the largest point-mass acceleration GM/ρ² among the central body and the third bodies
  of the propagation, chosen at each step attempt: SSB mode about a planet, a lunar orbit propagated about the Earth),
  the Euclidean errors of the position and of the velocity against `atol + rtol max(|r0|, |r1|)` and
  `atol + rtol max(|v0|, |v1|)`, r and v relative to that body ([#904](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/904), decided by S. Guillet,
  2026-12-05). The coordinates of such a state are far from the body that moves it, so their rounding (an ulp of
  3.05e-5 m at 1 AU) reaches the error estimate of every component through that body's gravity gradient; the
  per-component norm measured a component near zero (the heliocentric vz of an equatorial LEO near a solstice, vx near
  an equinox) against atol alone and held the step at a floor: 157, 1 686 and 17 097 steps for an hour at 1e-10 to
  1e-12 on 2024-06-21, 31 at 1e-11 since. A run whose central body dominates throughout (every Earth orbit about the
  Earth) takes the steps it took before, bit for bit. An integrator the caller filled with its forces has no ephemeris
  cache, so no dominant body to find: the per-component norm stays on that path.
- **Shadow contacts** ([#445](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/445)): in
  adaptive mode no step crosses a contact of the Sun's disc with the disc of an occulting body of the solar radiation
  pressure (penumbra entry, umbra entry, umbra exit, penumbra exit). There the shadow fraction grows as δ^(3/2), δ the
  angular distance to the contact, so a step across one loses its order and its error estimate, and its error depended
  on where the contact fell in it: a LEO day with SRP ended 1.9 to 8.6 m from the reference at the default tolerance,
  by a draw of the step placement. A step whose end has crossed a zero of `c − (a + b)` or `c − |a − b|` (`a`, `b` the
  angular radii of the Sun and of the body, `c` their separation, the boundaries of the shadow regimes) is computed
  again up to the earliest zero, located on its cubic Hermite with no force evaluation, before the controller judges
  it; the step after it is at least the rest of the step first attempted. A zero within 1 ms of an end, or that would
  make a step shorter than `MinStep`, does not cut the step; nor does a contact passed twice within one step (a grazing
  penumbra shorter than the step), nor the point where the shadows of two bodies cross. The fixed-step mode and
  Velocity-Verlet take their steps across the shadow as before. The cost: each cut computes one step again, so a LEO
  day with SRP evaluates the forces about 20 % more at 1e-9 (444 accepted steps instead of 401 to 407, about 534
  computed instead of 438) and about 21 % less at 1e-11 (715 to 720 accepted instead of 801 to 822), where the
  controller rejected many steps across the contacts; a GEO day fewer at both (see
  [Accuracy And Cost](#accuracy-and-cost)).
- **Sub-step event refinement**: locates event times to ~1e-10 s within a step by bisection on states computed by shortened RK7(8) steps; the event time is then moved to the 100 ns grid of the epochs, so that the state at the event and the epoch the propagation restarts from are the same instant.
- **States between the steps**: each state inside a step (`GetStateVector`, `Sample`, a read of the spacecraft) costs one RK7(8) step, 12 force evaluations: its first stage is the acceleration the accepted step stored at its start, the same doubles (#956); a state at a step boundary reads the stored state. Since 12.0.0 a propagation computes no output state (#955): the cost is paid by the reads, 9.3 µs a read over a LEO day with EGM2008 10×10, the Moon and the Sun at the default tolerance, 51 µs with NRLMSISE-00 drag and solar radiation pressure, and the propagation itself took 16.3 ms with the ends only against 29.8 ms with outputs every 60 s (measured for the design of #955). Before, over one day with that model, the propagation took about the same time with outputs every 600 s, about twice as long with outputs every 60 s, and seven to nine times as long with outputs every 10 s, as with the former cubic interpolation (measured on 2026-10-08, Linux x64, .NET 10).
- **State transition matrix and covariance**: the variational equations are integrated with the state, on the same
  stages, when the propagation asks for them ([Covariance Propagation](covariance-propagation.md)). By default the step is
  controlled on the state only, so the trajectory is the same bit for bit. Velocity-Verlet does not integrate them
  (`NotSupportedException`).
- **Failures**: the adaptive step fails with an `InvalidOperationException` after 100 consecutive rejections; with the
  variational equations in the step control (`IncludeInStepControl`), a step at the minimum step size that their error
  alone rejects is accepted on the error of the state when the minimum step size is below 10 ms
  ([#468](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/468)), and the adaptive step also
  fails after 10 000 consecutive accepted steps within 100 s of flight, a collapse of the step that the rejections
  never catch ([Covariance Propagation](covariance-propagation.md#options)).
- **Accuracy**: on the 24-hour conformance cases, 0.8 cm (GEO) to 2.7 cm (LEO) from the GMAT R2026a
  goldens of conformance-tests#25 with tolerances 1e-11 and the model's GM in the central term, over
  the TT seconds of the day (7 cm to 17 cm over its TDB seconds before #501), the rest being model
  differences between the two tools; see
  [Validation](../guides/validation.md#measured-errors).

```csharp
// Adaptive (default)
var integrator = new RK78Integrator(
    absoluteTolerance: 1e-10,
    relativeTolerance: 1e-10,
    initialStepSizeSeconds: 30.0);

// Fixed-step
var fixedIntegrator = new RK78Integrator(fixedStepSizeSeconds: 10.0);
```

## Integrator options

The options entry points take the integrator as values (`PropagationOptions.Integrator`, R06 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), 11.0.0), from which each run builds
its own integrator: the closed hierarchy `IntegratorOptions` (a record no type outside the library derives from), with
two sealed records. To change one setting of an options record's integrator, go through a typed local: `with` on the
abstract property does not compile (CS0117).

| `RK78IntegratorOptions` | Type | Default | `RK78Integrator` parameter |
|-------------------------|------|---------|----------------------------|
| `AbsoluteTolerance` | `double` | `1e-9` | `absoluteTolerance` |
| `RelativeTolerance` | `double` | `1e-9` | `relativeTolerance` |
| `InitialStep` | `TimeSpan` | 60 s | `initialStepSizeSeconds` |
| `MinStep` | `TimeSpan` | 1 µs | `minStepSizeSeconds` |
| `MaxStep` | `TimeSpan` | 1 day | `maxStepSizeSeconds` |
| `SafetyFactor` | `double` | `0.9` | `safetyFactor` |
| `MinFactor` | `double` | `0.2` | `minFactor` |
| `MaxFactor` | `double` | `5.0` | `maxFactor` |
| `FixedStep` | `TimeSpan?` | null | `fixedStepSizeSeconds`: the fixed-step mode; with another setting than its default, `ArgumentException` at the start of the call |

`RK78IntegratorOptions.Default` equals `new()` and builds the integrator of `new RK78Integrator()`, bit for bit: the
steps are exact (60 s, 10 ticks, 86400 s), and an entry point that takes no integrator runs RK7(8) at these tolerances
(a point-mass LEO day 1.36 m from Kepler; structuring choice 5 of #668, decided by S. Guillet, 2026-11-19). A step given
through `TimeSpan.FromSeconds` may be a tick short of its decimal value; the exact factories avoid it.
`VVIntegratorOptions.Step` is 1 s by default, the integration step (the solution keeps every step, read by its cubic
Hermite; a grid of states is `PropagationSolution.Sample`, #955): a point-mass LEO day ends 271 m from Kepler at 1 s, 27.1 km at 10 s and 974 km at 60 s.
These figures are the MEASURE lines of `DefaultIntegratorFiguresTests` (decision 12 of lot L4 of #668: 974.02 km,
27.12 km, 271.24 m and 1.364 m on Linux x64, Windows x64 and macOS arm64, and at 1e-12 1.062 mm on Linux and 1.067 mm on
Windows and macOS arm64, in the CI of #789 at aefd6c2b). In SSB mode about the Earth (a LEO about the Solar System
barycentre with the Earth, the Moon and the Sun), RK7(8) costs about 1 ms per propagated hour at 1e-9 (1.0 to 1.1 ms,
111 steps over 6 h; 1.11 ms and 101 steps since #389 on Linux x64; 87 steps since #904) and 64 to 76 ms at 1e-12, which completes since #576
(92 907 to 93 267 steps over 6 h, the count differing by platform, then the floor of the step control below 1e-10 in SSB
mode, a state component near zero measured against atol alone while the heliocentric position rounded it:
5 210 for the hour of the LEO of #544; since #389, which reads the
Earth at the exact time of the stage, 57 ms and 56 105 steps over these 6 h on Linux x64, 136 for that hour; since
[#904](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/904), the error of the state relative to the Earth, 1.6 to 1.9 ms per propagated hour and
1 070 to 1 095 steps over these 6 h on Linux x64, Windows x64 and macOS arm64, CI run 47631111926, 193 for that hour on
Linux x64), and
Velocity-Verlet 0.6 to 0.8 ms at 60 s (360 steps) and 0.8 to 0.9 ms at 10 s
(2 160 steps) (the best of two propagations, measured alone in the CI of #789 at aefd6c2b on Linux x64, Windows x64 and
macOS arm64, no threshold; decision 30 of lot L4).
A value out of range (not finite, zero or negative) throws `ArgumentOutOfRangeException` naming the property, in `init`.

## Choosing the integrator

RK7(8) at the tolerances of 1e-9 is the default of every options entry point (`Spacecraft.Propagate`,
`CentralBodyPropagator(window, spacecraft, options)`, `Scenario.Simulate`, `PropagationTask` and
`MonteCarloConfiguration.Propagation`; structuring choice 5 of #668): `PropagationOptions.Integrator` takes another
one, as a value, and each run builds its own integrator from it, so one value serves every spacecraft of a scenario, a
batch or a campaign.

| Entry point | How to choose the integrator |
|-------------|------------------------------|
| Every options entry point | `PropagationOptions.Integrator`: `RK78IntegratorOptions` or `VVIntegratorOptions` |
| `CentralBodyPropagator` | The constructor taking an `IIntegrator` already configured with its forces and given to no other propagator, which it initializes with the initial state of the propagation at construction, at the start of every run and after each event (an `Initialize` by the caller has no effect on the run, #782); the integrator is claimed by the first constructor it is given to, and stays claimed when a later check rejects that constructor (a central body of GM 0, covariance options): build a new one (decision 27 of lot L4 of #668) |

The members that took an integrator instance, a factory or no integrator at all were removed in 11.0.0 (R07 of #668:
the flag overloads of `Spacecraft.Propagate`, the flag constructors of `CentralBodyPropagator`, the builder,
`Scenario.SimulateAsync`, `PropagationTask.IntegratorFactory`, `MonteCarloConfiguration.IntegratorFactory`): with no
integrator they stepped Velocity-Verlet at the output step, 974 km from Kepler after a LEO day at 60 s; `new
VVIntegratorOptions { Step = step }` keeps their results bit for bit, read by `PropagationSolution.Sample` every step
(a TT window about the Earth). The step of
`VVIntegrator` and every step of the options must be positive (`ArgumentOutOfRangeException` otherwise).

RK7(8) also goes back in time, for `Spacecraft.PropagateBackward` ([Going back in time](propagators.md#going-back-in-time)) and
for the past of a state dated inside the window ([`CarryInitialState`](propagators.md#a-state-inside-the-window)):
the same steps, tolerances and shadow contacts, with a negative step. Velocity-Verlet does not.

```csharp
// Inputs: scenario (Scenario)
var summary = scenario.Simulate(new PropagationOptions
{
    Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 },
});
```

## Accuracy And Cost

Velocity-Verlet is second order: halving the step divides the global error by four. Measured on
2026-10-04 on the LEO orbit of conformance case `propagator_24h_leo_grav10_001`:

| Integrator | Two-body position error after 24 h | Time per orbit, EGM2008 10x10 + Moon + Sun |
|------------|------------------------------------|--------------------------------------------|
| Velocity-Verlet, 0.5 s | 69.9 m | 18.0 ms |
| Velocity-Verlet, 1 s | 279.5 m | 8.4 ms |
| Velocity-Verlet, 2 s | 1,118 m | 4.4 ms |
| RK7(8), tolerances 1e-11 | not measured in two-body; 0.027 m from the full-model reference over the TT day (0.11 m over the TDB seconds before #501; 13.2 m from the JGM3 golden before conformance-tests#25) | 7.5 ms |

Sources: errors from `VVIntegratorTests.GlobalErrorIsSecondOrderInTheStep`, against the analytic
Keplerian solution; times from `VVBenchmarks` and `RK78Benchmarks.LeoOneOrbit_EGM10_SunMoon` in steady state
(`SteadyStateJob`, BenchmarkDotNet 0.14.0, Intel Xeon 2.10 GHz, 4 cores, Ubuntu 24.04, .NET 10.0.16, 2026-12-11,
`873637d`, [#956](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/956); on the same machine
and the same day `main` (`7d42418`) took 38.6, 18.6, 7.9 and 17.7 ms, and the other RK7(8) benchmarks, outputs every
10 s, went from 20.4 to 8.6 ms (SSO), 577 to 167 ms (GEO, ten bodies), 41.6 to 13.5 ms (LEO with drag and SRP) and 80.3
to 41.8 ms (LEO with NRLMSISE-00 drag); before #956, AMD Ryzen 7 5800X, Fedora Linux 45, .NET 10.0.15, 2026-12-04,
`2530886`: 20.3, 10.0, 5.0 and 12.0 ms; first measured with this job at `68fa7a5e` on 2026-12-01 in
[#876](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/876): 20.5, 10.0, 5.0 and 11.9 ms). The step of
`VVIntegrator` was also the output step of the benchmark, and RK7(8) output every 10 s: the figures above are those of
11.x, whose propagation computed its outputs. Since 12.0.0 (#955, C14) a propagation computes none: `RK78Benchmarks`
measures each scenario three times, the propagation alone, then its states every 10 s (`Sample`, the former load) and
then one read at the window end, and `VVBenchmarks` each step twice (`Reads`), the propagation alone and then the
propagation followed by `Sample` at its step (`SampleAtStep`, the former load); the figures of 12.0.0 are
measured on the machine of the figures above, at 11.4.0, after #956 and after #955, before the release. The Velocity-Verlet figures of
2026-10-04 (medium run: 21.0, 10.5, and about 5 or about 24 ms) measured some launches before tiered compilation had
promoted the integration loop: the 2 s step looked bimodal and slower than 1 s
([#346](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/346)). Measured again on 2026-12-03
in a Linux x64 container under the medium run, the median of each of six launches of the 2 s step fell anywhere from 7.1 to
25.5 ms; with tiered compilation off (`DOTNET_TieredCompilation=0`) all six were at 6.3 ms, and the three steps cost
25.0, 12.3 and 6.3 ms, in proportion to their number of steps. `SteadyStateJob` measures after the promotion. The
RK7(8) row read 5.5 ms on 2026-10-04: the job does not explain its difference from 11.9 ms on 2026-12-01 (a run before the promotion
is slower, not faster), and the changes between the two runs were not measured one by one.

Across the shadow ([#445](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/445)): the
position error of RK7(8) against the same propagation at 1e-14, over the step placements of 12 initial steps of the
controller (8 for one day), with SRP (A/m 0.1 m²/kg in LEO, 0.01 m²/kg at GEO), Linux x64, Release, 2026-12-04
(`ShadowContactStepBoundaryTests`, `ShadowPassageOneDayTests`):

| Case | Tolerance | No step across a contact (steps) | Before #445, steps across the contacts (steps) |
|------|-----------|----------------------------------|-----------------------------------------------|
| LEO 400 km with drag, 3 h, 8 contacts | 1e-9 | 1.5 to 2.0 cm (55-58) | 3.0 cm to 0.72 m (50-53) |
| | 1e-10 | 1.6 to 1.8 mm (70-73) | 6.0 mm to 0.25 m (70-75) |
| | 1e-11 | 0.17 to 0.22 mm (89-92) | 0.26 to 40 mm (98-104) |
| LEO 400 km, one day, 64 contacts | 1e-9 | 1.12 to 1.17 m (444-445) | 1.9 to 8.6 m (401-407) |
| | 1e-11 | 1.32 to 1.34 cm (715-720) | 1.2 cm to 0.85 m (801-822) |
| GEO in eclipse season, one day, 4 contacts | 1e-9 | 2.1 to 2.3 cm (32-34) | 2.7 to 21.5 cm (33-37) |
| | 1e-11 | 0.28 to 0.29 mm (48-51) | 0.09 to 6.7 mm (58-63) |

Without SRP the error of the same LEO over 3 h is 1.8 to 2.1 cm at 1e-9 and 0.17 to 0.19 mm at 1e-11. Two 1e-14
references at different placements agree to 4 µm over 3 h and 0.13 mm over the LEO day.

With drag the order holds: on a dense perigee pass (perigee 20 km and apogee 400 km above the equatorial radius, 45°,
10 min from 300 s before the perigee, 1 000 kg, 1e-4 m², Cd 2.2, the U.S. Standard Atmosphere 1976) the position error
against RK7(8) at 1e-13 is 6.09 m, 6.09e-2 m and 6.11e-4 m at 1, 0.1 and 0.01 s
(`VVIntegratorTests.GlobalErrorIsSecondOrderWithDrag`, Linux x64, 2026-11-17); before 11.0.0, 272.6 m, 27.8 m and 2.78 m,
first order (#439).

With the full force model, the 1 s Velocity-Verlet error on this case is 281 m, of which 280 m is
truncation (281.1 m against the GMAT golden of conformance propagator 001 over the TT day, Linux, Windows and macOS
arm64, 2026-11-01; 294 m against the JGM3 golden before conformance-tests#25). For results below about ten meters, use `RK78Integrator`: on this case it is four orders of magnitude
more accurate than Velocity-Verlet at 1 s, at 1.2 times its cost.

## See Also

- [Propagators](propagators.md)
- [Event Detection](event-detection.md)
- [Force Models](force-models.md)
