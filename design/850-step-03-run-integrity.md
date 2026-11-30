# Step 3 of #850: the integrity of a run on a spacecraft (#793, #794, #807)

Step 3 of #850, **design first**: the integrity of a run on a spacecraft. Closes #793, #794 and #807 once implemented. A patch (D1 of #850): the refusals replace results that are silently wrong today. The version is given when the PR merges.

This description is the design. Nothing is implemented yet. The branch holds one commit beyond `main` (f7e789e): this design as `design/850-step-03-run-integrity.md`, as #671 did. The implementation removes it; the description keeps it. S. Guillet approves it, or changes the open choices, before the implementation starts.

## Measurements on `main` (f7e789e)

Linux x64, Release, native library built from the tree. The probes were a temporary test class, not committed. Two concurrent runs were started on one spacecraft with a `Barrier`; the stop was placed by an atmospheric model that cancels the token once the propagation reaches an epoch.

| Issue | Probe | Result on `main` |
|---|---|---|
| #793 | Two concurrent `Spacecraft.Propagate` calls on one spacecraft, released together by a `Barrier`. The plan is the apogee raise of `CancellationTests` (perigee 6700 km, 8000 m/s, target apogee 9000 km), a 3 h window, 12 trials per integrator. | 12 of 12 trials leave the tank at 822.528257 kg (RK7(8)) and 822.515605 kg (Velocity-Verlet). A run alone leaves 907.363431 kg and 907.356524 kg. The burn is charged twice: the second burn starts from the lighter spacecraft. `ExecutedManeuvers` holds 1 maneuver, and no exception is thrown. Without the barrier, #793 measured 1 trial in 12. |
| #794 | A leading `NadirAttitude` (minimum epoch +3600 s, hold 60 s) before an apogee raise; the run stops near +300 s. | Both integrators: `OperationCanceledException`, but `ExecutedManeuvers` = [NadirAttitude], the standby is the apogee raise, the nadir windows are set (13:00:00–13:01:00), and the apogee raise's gate and `MinEpoch` are raised to 13:01:00 by the nadir. |
| #794 | An apogee raise (fires at 13:42 TDB), then a `NadirAttitude` (+9000 s) and a `ProgradeAttitude` (+9500 s); the run stops near +7200 s (14:00), after the impulse. | Both integrators: `ExecutedManeuvers` = [ApogeeHeightManeuver, NadirAttitude, ProgradeAttitude] and the standby is null. Both attitudes are past the stop, yet the nadir windows are set (14:30–14:31) and the prograde's gate is raised to 14:31. |
| #807 | An engine of fuel flow 1e-12 kg/s, apogee raise. | Both integrators: `OverflowException` "A span of 9.264e13 s is outside the range of a TimeSpan". The tank is left at 907.36 kg (92.64 kg burnt), with `DeltaV` and `FuelBurned` set, no windows, and `ExecutedManeuvers` empty. |
| #807 | A tank of 1 kg; the burn needs 8.51 kg. | `InsufficientFuelException`. The tank is left at 1 kg, but `DeltaV` and `DeltaVFrame` are already set: also a partial execution, not listed in #807. |

## 1. The run guard (#793, decisions 43 and 96 of #668)

**Where the guard lives.** On the `Spacecraft`, as an internal "run in progress" holder. It is read and written under the plan lock `SetManeuvers` already takes (`Spacecraft.PlanSync`). That one lock orders a run's start and a plan change: either the plan is set before the run takes the guard, or the run holds the guard and `SetManeuvers` throws. With a separate `Interlocked` flag, a `SetManeuvers` could pass its check and then interleave with a run's start. The lock is uncontended and held for a field test and write, so its cost per run is negligible beside a propagation (to be measured on the implementation; see Tests).

**Which paths take it.** Every path that writes on a spacecraft:
- `PropagatorBase.Propagate`. This covers every numerical path: `Spacecraft.Propagate`, a `CentralBodyPropagator` built directly, `Scenario.Simulate`, a `BatchPropagator` task, and the runs of a `MonteCarloPropagator`. The library's internal runs (an avoidance trial, the non-linearity index) each propagate a spacecraft built for that run, so they are never refused.
- `TlePropagator.Propagate`. It writes nothing until its last block, but it re-arms and stores there, so a numerical run beside it would interleave with that block.

**When it is taken and released.** It is taken as the first statement of `Propagate`, before the checks of the run, the token and the lock of the propagator instance (open choice O1). It is released in `finally` whatever ends the run: completed, stopped by the token, or thrown. A run refused by the guard changes nothing. The token, the checks and the re-arm all come after the guard.

**What it refuses**, with `InvalidOperationException`, before anything changes:
- A second run on a spacecraft while a run holds it. This covers any path, any thread, and a run nested on the same thread (a force or a custom `IIntegrator` that propagates the spacecraft of its own run).
  Message: `Spacecraft {Name} ({NaifId}) is in a run already: a spacecraft takes one run at a time (decision 43 of #668). Wait for that run to return, or propagate another spacecraft.`
- `SetManeuvers` while a run holds the spacecraft, from another thread or from code the run calls (decision 96). The plan is left as it was.
  Message: `The plan of {Name} ({NaifId}) cannot change during a run on it (decision 96 of #668): set it before the run, or once the run has returned.`

The exception type follows #793 and decision 96: the spacecraft's state is at fault, not an argument. A refused run is not retried or waited for: as #793 decided, a lock that serializes the runs per spacecraft would hide the misuse.

**Not guarded** (open choice O4): the other writes a run makes or reads stay documented rules without a check. These are `SetInitialOrbitalParameters` (a built propagator already refuses a changed orbit, #783), `AddPropagatedStates`, `AddStateOrientationToIcrf`, `AddFuelTank`/`AddEngine`/`AddPayload`, and the kernel writers.

**Docs.** `docs/guides/thread-safety.md`:
- the "A run on a `Spacecraft`" row and the "One Run at a Time per Spacecraft" section state the check and its exception, beside the duplicate rule of `BatchPropagator`;
- the "on one instance" row and the waiting sentence of `docs/reference/propagators.md#cancellation` change under O1.

The rule is also stated in:
- the XML documentation of `PropagatorBase.Propagate`, `TlePropagator.Propagate`, `Spacecraft.Propagate`, `Scenario.Simulate`, `BatchPropagator.Propagate` and `SetManeuvers` (a new `<exception>`);
- `docs/reference/spacecraft.md` (the `SetManeuvers` row);
- `docs/reference/impulse-maneuvers.md` (the decision 96 paragraph);
- the two `CLAUDE.md` files (Thread Safety, "until the run guard of #793").

## 2. An attitude counted only once reached (#794, decision 44)

**Choice of fix.** #794 offers two fixes, and this design takes the second. The first moves the moment an attitude counts as executed. The second undoes the attitudes scheduled past the stop. The undo runs only on a run that ends without a solution after its re-arm, so a completed run and a run with a live token are untouched by construction, bit for bit. Moving the commit instead would mean:
- the gate of the impulse after the attitudes could no longer be raised on the definition when its detector is built (it is read through `MinEpoch`), so the detector would need its own gate;
- the commit points are the segment ends, so a live reader would see an attitude later than integration reached it, not earlier.

**The point the run reached**, τ_reached in seconds of the time argument from the window start:
- the end of the last step the integrator accepted, for `RK78Integrator` and `VVIntegrator`, which read the token right after a step is accepted. `Integrator` keeps the end of its last accepted step of the current segment: one double written per accepted step, read only on this path.
- the event being handled, once a segment returns with an event (an execution that throws in `HandleEvent`, under O2);
- the base of the segment, when the propagator's own token read, before each segment, stops the run: always for an `IIntegrator` outside the library, which reads no token.

An attitude whose activation τ_a ≤ τ_reached is executed: it is listed, its windows are kept, and the chain is advanced past it. Every attitude the run scheduled is bounded by the gate of the impulse that follows it, so an attitude is never counted after an impulse that did not fire.

**The undo.** It covers each attitude past τ_reached, latest first: the attitudes scheduled at the start or at the last impulse's event. For each one:
- it is removed from `ExecutedManeuvers`: a new, shorter list is swapped in, so a list once read never changes (decision 58);
- `StandbyManeuver` points back to the earliest attitude undone;
- its `ThrustWindow` and `ManeuverWindow` go back to the values they had before the run scheduled it (none: the re-arm cleared them);
- the gate it raised on the next maneuver goes back to its value before (`PropagationGate`, none after the re-arm), so that maneuver's `MinEpoch` is its given one again.

To support this, `ScheduleAttitudes` records each attitude with its activation and these prior values. Records of the run (`ExecutedManeuver`) and the timeline are dropped with the run, as today.

**A reader during the run** still sees an attitude listed from the moment the run schedules it: at its start, or at the impulse before it. That is unchanged, and the docs say so: a stopped run withdraws the attitudes it did not reach.

**Docs.**
- The C2 bullet of `docs/reference/propagators.md#cancellation` drops "until the fix of #794" and states the rule.
- The XML docs of `ExecutedManeuvers` and of `PropagatorBase.Propagate`, and both `CLAUDE.md` files, say the same.

## 3. An impulse executed all or nothing (#807)

`ImpulseManeuver.TryExecute` computes every value that can throw before it writes anything, then commits them.

**Computed first**, writing nothing:
- the state about the centre and the ΔV, through a pure form of `ExecuteInRun`. It returns the ΔV with the run values of the three stateful maneuvers instead of writing them: the hold 0.9 N T₂ of `PhasingManeuver`, the relative inclination of `PlaneAlignmentManeuver`, and the intersection of `ApsidalAlignmentManeuver`.
- the fuel to burn, `Tsiolkovsky.DeltaM`, checked against the tank. `InsufficientFuelException` is then thrown before anything changes; today `DeltaV` and `DeltaVFrame` are already written when it throws.
- the burn duration (the `OverflowException` of #807) and its lead fraction;
- the thrust and maneuver windows, with the computed hold;
- the ΔV in ICRF and the attitude of the burn.

**Then committed**, in a block that throws nothing:
- `Burn` on the tank;
- `DeltaV`, `DeltaVFrame`, `FuelBurned` and `ThrustLead`;
- the windows and the run values;
- the chaining of the next maneuver (`ChainStandbyManeuver`).

The node lock that `ComputeEventValueInRun` sets on a `PlaneAlignmentManeuver` stays where it is. In a run, the detector has already set it before the event, so `TryExecute` changes nothing there.

The detector stays disarmed after an execution that throws (decision 97), as today. A run whose impulse throws leaves the spacecraft re-armed, with the maneuvers before the impulse executed. With O2 it also leaves the attitudes past the event undone.

**Rejected alternative.** #807 also offers refusing, at `SetManeuvers`, an engine whose burns could exceed a `TimeSpan`. The ΔV is not known before the burn, and a bound from the tank's capacity over the fuel flow would refuse engines whose actual burns fit.

**Docs.** `docs/reference/impulse-maneuvers.md` (the execution), and the XML docs of the affected members.

## Tests (written first, each failing on `main`)

The concurrency tests are deterministic, with no race. The first run is held at a known epoch by a hook, and released once the second call has thrown:
- an atmospheric model or a force that blocks on a `ManualResetEventSlim` for the numerical paths;
- a `Tle` subclass that blocks in `ToStateVector` for `TlePropagator`, as `CancellationTests.CancellingTle` does.

**Run guard**, numerical paths × both integrators (RK7(8) at its default, Velocity-Verlet at 10 s):
- the second run is refused with `InvalidOperationException` and its message, for these pairs:
  - two `Spacecraft.Propagate` calls;
  - two `CentralBodyPropagator` instances;
  - two calls on one instance (under O1);
  - `Scenario.Simulate` beside a direct run;
  - a batch task beside a direct run, the task's `PropagationResult.Error` under O3;
  - a `TlePropagator` beside a numerical run on a TLE spacecraft, both orders;
  - a run nested from a force of the run on the same thread.
- the held run then completes as a run alone, bit for bit: its states, its fuel, `ExecutedManeuvers`, and the tank of #793's apogee raise.
- `SetManeuvers` from another thread and from a force of the run throws, and the plan is unchanged. The run of [m1, m2] lists m1, m2 (decision 96's case read m1, m1).
- the guard is released after a completed, a stopped and a thrown run: a next run succeeds.
- a refused run with a cancelled token throws the guard's exception (under O1).
- a `MonteCarloPropagator` campaign gives the same statistics while its template is held by a run elsewhere: its runs propagate spacecraft of their own.
- the existing probe of #793 (two concurrent runs, 12 trials per integrator) leaves no wrong tank: one run returns and the other is refused.

**Attitudes after a stop**, both integrators. Each case checks `ExecutedManeuvers`, `StandbyManeuver`, the windows of the attitude and the `MinEpoch` of the maneuver after it, against an attitude reached before the stop:
- a leading attitude past the stop;
- an attitude chained after an impulse, the stop between the impulse and the attitude;
- an attitude exactly at the stop's step end;
- an `IIntegrator` outside the library, stopped between its segments;
- under O2, a run thrown by a force mid-segment.

The existing `CancellationTests.ALiveToken_GivesTheRunWithoutToken_BitForBit`, `PropagationGoldenTests` and `AttitudeTimelineTests` stay unchanged.

**Impulse all or nothing**, both integrators:
- a fuel flow of 1e-12 kg/s (the overflow);
- a tank too small (`InsufficientFuelException`);
- a `PhasingManeuver` whose burn throws: its hold stays 0.

After the exception, every case checks the tank, `DeltaV`, `DeltaVFrame`, `FuelBurned`, the windows, the run values, `ExecutedManeuvers` and the gate of the next maneuver: each is as before the event. A successful burn stays bit for bit under the goldens.

**Cost of the guard.** Measured on the implementation: a 2 h point-mass LEO with and without the guard, best of five, on the three platforms in CI. Published, with no threshold.

## Release note

Under the next patch version of `docs/contributing/versioning.md`:
- **Changed**: #793, with its **Migration** line (D1): a second run on a spacecraft, or a `SetManeuvers` during a run, now throws `InvalidOperationException`; run one at a time per spacecraft and set the plan outside a run.
- **Fixed**: #794 and #807.

The 11.0.0 known limitations are not edited. The release PR lists them as fixed.

## Open choices, one recommendation each

- **O1. Where the guard is taken in `PropagatorBase.Propagate`.**
  - (a) **Recommended**: first, before the lock of the instance, the checks and the token. The checks and the run then read one plan, because `SetManeuvers` is refused from the first check on. A second concurrent call on the *same* instance is refused instead of waiting for the lock. That amends the "two concurrent `Propagate` calls on one instance serialize" of decision 28 of lot L4 (the evaluations of earlier solutions still wait for a run), under #793's reasoning that serializing the runs of one spacecraft hides the misuse.
  - (b) Inside the lock, before the checks: one instance still serializes its calls (decision 28 unchanged), and runs through different instances are refused.
  - (c) After the checks and the token, as #793's text first sketched: this leaves a window between the checks and the guard in which `SetManeuvers` passes unchecked.
- **O2. Which runs the undo of #794 covers.**
  - (a) **Recommended**: every run that ends without a solution after its re-arm, stopped or thrown, under one rule: an attitude counts as executed once integration reached its activation. A run thrown mid-segment, for example by an ephemeris outside its coverage, leaves the same unreached attitudes today.
  - (b) Stopped runs only, as #794's title.
- **O3. Scenario and batch.**
  - (a) **Recommended**: `Scenario.Simulate` and `BatchPropagator.Propagate` take the guards of all their spacecraft at their start, all or none. Each distinct instance is taken once; a scenario holding one spacecraft twice is left to #804 of step 10.
    - A busy spacecraft makes the whole call throw `InvalidOperationException`, naming it, before any star or spacecraft runs. For a batch, this is like its eager duplicate rule.
    - The guards are held until the call returns, so no plan of theirs changes mid-call.
    - The runs inside the call do not take the guard again.
  - (b) Per run: a scenario throws at the busy spacecraft after propagating the ones before it, and a batch reports it as that task's error.
- **O4. Other writes during a run** (`SetInitialOrbitalParameters`, `AddPropagatedStates`, `AddStateOrientationToIcrf`, `Add*` components, the kernel writers).
  - **Recommended**: not guarded in this patch; they stay documented rules, as decided. The guard makes such a check one line each, if S. Guillet wants one in a later step.
- **O5. The exception of a burn longer than a `TimeSpan` (#807).**
  - **Recommended**: keep `OverflowException`, so the type is unchanged in a patch. Its message names the maneuver, the engine, its fuel flow and the burn duration, with the original exception as inner exception.
  - The alternative is an `InvalidOperationException`, like the other run-time refusals, at the cost of changing an exception type in a patch.

## Plan of the implementation

Commits on this branch, after the design file is removed: tests first, then one commit per issue (#807, #794, #793), then the docs and the release note, then the review's fixes. CI must be green on Linux, Windows and macOS arm64. One adversarial review and its fixes. Then mark the PR ready; it is not merged by the session.
