# Thread Safety

When propagating multiple spacecraft concurrently (via `BatchPropagator`, `MonteCarloPropagator`, or manual `Parallel.ForEach`), several components have thread-safety constraints that must be respected.

## Three Ways to Run in Parallel

| Way | When | Details |
|-----|------|---------|
| `BatchPropagator.Propagate` | Many spacecraft over a window, a catalogue or a constellation: one task per spacecraft, the tasks spread over the thread pool, the failure of one task isolated from the others | [Batch Propagation](../tutorials/batch-propagation.md) |
| `MonteCarloPropagator.Propagate` | The dispersion of one spacecraft: runs sampled from the covariance of its initial state, spread over the thread pool, statistics per epoch | [Monte Carlo](../tutorials/monte-carlo.md) |
| Your own threads, each calling `Spacecraft.Propagate` | Propagations your application schedules itself, as a service whose requests are independent | [Your Own Threads](#your-own-threads) |

The three follow the same rules: a spacecraft takes one run at a time
([One Run at a Time per Spacecraft](#one-run-at-a-time-per-spacecraft)), one `PropagationOptions` value and one set of
bodies serve every run, each run building its own integrator, forces and geopotential field
([Shared Bodies, One Options Value](#shared-bodies-one-options-value)), and the SPICE reads of every thread go through
one lock, which [read replicas of CSPICE](#read-replicas-of-cspice) relieve when propagators are built on several
threads at once.

## Constraint Table

| Component | Thread-safe? | Guidance |
|-----------|-------------|----------|
| SPICE API | Yes (global lock) | Safe but serialized — may limit parallel scaling; it is taken after the lock of a propagator and before the lock of the attitudes added by hand to a spacecraft, never the other way ([The Lock Order](#the-lock-order)). The grids a propagator reads when it is built can be read outside it by read replicas of CSPICE, `Configuration.Instance.SetSpiceReadReplicas` ([Read replicas of CSPICE](../reference/spice-api.md#read-replicas-of-cspice), #966) |
| Integrator instances | No | The options entry points (`PropagationOptions`) build one per run, every task of a batch and every run of a Monte Carlo campaign included. The constructor of `CentralBodyPropagator` that takes an integrator holding its forces uses the instance given: an integrator belongs to one propagator, a second propagator given it throwing `ArgumentException` (`integrator`, #782); give each propagator its own (11.0.0: the factories and the flag members that took an instance were removed, R07 of #668) |
| `PropagationOptions`, `RK78IntegratorOptions`, `VVIntegratorOptions` | Yes | Immutable values: one serves any number of runs, each building its own integrator, forces and geopotential field |
| `CelestialBody` without geopotential | Yes | Two-body gravity is stateless |
| `CelestialBody` with `GeopotentialModelParameters` | Yes in propagations, **no** for its own field | Since 11.0.0 each propagation that builds its forces builds its own field from the body's model, over the shared coefficients (R06 of #668), so propagations, batches, scenarios and Monte Carlo runs may share the body, bit for bit the runs of separate bodies. The body's own field, which `EvaluateGravitationalAcceleration` evaluates (and a force list of your own built on `GravitationalAcceleration`), has mutable Legendre/trig buffers, overwritten on every evaluation: one thread at a time |
| `GeopotentialModelParameters` | Yes | An immutable value that builds any number of bodies and propagations, on any thread: the coefficients are read once and shared read only; each body and each propagation gets its own field and buffers |
| Frame orientation cache of a propagation | Yes | Active only on the thread that propagates or evaluates the propagation; the shared `Frame` is never changed. Its grid is read once and published once, so the tasks of one batch call may share it ([BatchPropagator Constraints](#batchpropagator-constraints)). Through the SPICE provider the grid takes the SPICE lock once per 500 epochs, not once per epoch ([#966](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/966)); the reads themselves stay serialized, so the construction of propagators on several threads does not scale beyond the time CSPICE spends on their grids |
| Ephemeris cache of a propagation | Yes | Its points are read once, when the propagator is built, and only read afterwards, so the tasks of one batch call may share it ([BatchPropagator Constraints](#batchpropagator-constraints)). The Lagrange weights of a stage time, shared by every body of the cache, are kept per thread and keyed by an identifier of the cache and the bits of the time, never by a reference to it, so a thread keeps no cache alive after its propagator is dropped; each force holds the points of its body in one immutable entry, so a force given to two integrators never pairs one cache with another's points ([#956](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/956)) |
| Third-body perturbation bodies (Sun, Moon, etc.) | Yes | Stateless — safe to share |
| `Nrlmsise00Model` | Yes | Thread-safe atmospheric model; its calls are serialized on a lock of the instance, so one configured model shared by parallel propagations serializes their densities (4 threads × 200 000 densities: 5.8 s on one instance, 0.9 s on one per thread). The default atmosphere of an Earth built without a model is one instance per thread |
| `SpaceWeatherTable` | Yes | Immutable: one table serves any number of `Nrlmsise00Model`, on any thread |
| `Nrlmsise00` (the low-level model) | No | Keeps intermediate values and work arrays between calls; `Nrlmsise00Model` serializes its calls to its own instance |
| `CentralBodyPropagator.Propagate` (and `PropagatorBase.Propagate` of a subclass) on one instance | Serialized per propagator instance | A run holds the lock of the forces of its instance for the whole run, the forces you added included, so two concurrent `Propagate` calls on one instance and the evaluations of its earlier solutions serialize with it (decision 28 of lot L4 of #668); see [The Lock of a Propagator Instance](#the-lock-of-a-propagator-instance) for the rule on code a run calls. Separate instances on separate spacecraft run concurrently; two instances on one spacecraft refuse the second run ([One Run at a Time per Spacecraft](#one-run-at-a-time-per-spacecraft)). The past of a run with `CarryInitialState` is part of that run: same lock, and a stop there changes nothing on the spacecraft |
| A run on a `Spacecraft` (`Spacecraft.Propagate`, `Spacecraft.PropagateBackward`, a `CentralBodyPropagator`, `TlePropagator`, `Scenario.Simulate`, a batch task) | **No**, checked: one run at a time per spacecraft | A run re-arms its spacecraft and writes its tanks and executed maneuvers, and publishes its solution, with its attitude timeline, at its end. Every run takes the run guard of its spacecraft, so a second run on it while one holds it, through another propagator, `Spacecraft.Propagate`, a `TlePropagator`, a scenario or a batch, or nested in the run, throws `InvalidOperationException` before anything changes, and so does `SetManeuvers` ([#793](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/793), decisions 43 and 96 of #668); two calls on one `PropagatorBase` instance (a `CentralBodyPropagator`) serialize instead, while a second call on a running `TlePropagator`, which has no instance lock, is refused. See [One Run at a Time per Spacecraft](#one-run-at-a-time-per-spacecraft) |
| The maneuver detectors a custom `IIntegrator` receives (`IEventDetector`, in `IntegrateSegment`) | For its `IntegrateSegment` call only | A run disarms every detector it built when it ends, completed, stopped or thrown, and a later `Evaluate` or `HandleEvent` throws `InvalidOperationException`, changing nothing (decision 95 of #668). The rule holds for the calls that start after the end of the run: a call already in progress on another thread when the run ends completes, and no lock is added to the detector (decision 98 of #668, decided by S. Guillet, 2026-11-24: 12 of 300 runs of a probe whose thread called `HandleEvent` in a loop burned fuel after `Propagate` returned, in the third review of L5a). A detector that has executed its impulse, or started to and thrown, throws `InvalidOperationException` at a later call (decision 97 of #668). Use the detectors on the thread of the call, within it, and leave `HandleEvent` to the propagation; see [Event Detection](../reference/event-detection.md#the-maneuver-detector) |
| `PropagationSolution.GetStateVector` and `Sample` of an RK7(8) solution | Yes, once a step is extended; its first read serialized per propagator instance | A read inside a step is the continuous extension of the step ([#961](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/961), decided by S. Guillet, 2026-12-12; [Integrators](../reference/integrators.md#the-continuous-extension-of-rk78)). The first read of a step computes it: it evaluates the forces of the propagation under the lock of the forces of its propagator, one per instance, shared by the solutions of all its runs and held by each run (#782), then publishes it to the segment; a concurrent first read of the same step waits for it and reads it. A later read of the step is the polynomial, without the lock and without evaluating a force, so the reads of one solution from several threads run in parallel, and a read of an extended step of an earlier solution does not wait for a running run of the instance (D4). A read is a function of its step alone: the same doubles whatever the order of the reads and the threads. In covariance mode, P adds a shortened step with the variational equations under the lock. Solutions of different propagators run concurrently |
| The reads of a propagated spacecraft (`GetEphemeris`, `GetGeometricStateRelativeTo`, the window searches, the conjunction analysis with an `ILocalizable`, `ToOpm`) | Yes, once a step is extended; its first read serialized per propagator instance | They read the solution of its last propagation ([The trajectory](../reference/spacecraft.md#the-trajectory)), the rule of `GetStateVector` above: the first read inside a step takes the lock of its propagator to compute the extension of the step, the later reads of the step run in parallel (#961; between #955 and #961 every read inside a step took the lock, and before 12.0.0 the reads of the stored states ran in parallel). Beyond the ends of the solution, within the light time of a corrected read, the dynamics are stepped under the lock |
| `PropagationSolution.GetStateTransitionMatrix`, `GetParameterSensitivity`, `GetCovariance`, `GetExtendedCovariance` (and the internal `InterpolateAt`, `EvaluateVariational`, `EvaluateCovariance`, `EvaluateExtendedCovariance`) | Yes, once a step is extended; its first read serialized per propagator instance | The same rule as `GetStateVector` ([#970](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/970), D4, decided by S. Guillet, 2026-12-14): inside a step they are the extension of the variational equations of the step, computed under the lock at the first variational read inside it, then read without the lock, in buffers of the call; a read at a step boundary takes no lock |
| A published `PropagationSolution` and `Spacecraft.ExecutedManeuvers` | Yes | Immutable from outside the library: its segments, steps and records are read-only views (decision 55 of #668), and `ExecutedManeuvers` is a new read-only list per run, swapped in at the re-arm (empty) and at each maneuver the run executes (a new list that adds it, decision 58), so a reader on another thread during a run sees the maneuvers executed so far and a list once read never changes |
| `ConjunctionAssessment.Analyze`, `AnalyzeAll` with a propagated covariance, `EvaluateAvoidance` | Serialized per propagator instance | The replay of the variational equations, the propagations of the non-linearity index and of the avoidance options use the forces of the participant's propagation (in RK7(8) or by Velocity-Verlet for the avoidance options), under the lock of the forces of its propagator, which its solution and the force model its spacecraft keeps carry, each with its own geopotential field |
| Managed occultation search (`FindOccultationWindows`, `IsOcculted`) and field-of-view search (`Instrument.FindFieldOfViewWindows`, `IsInFov`) | Yes | They keep no state and read the kernels through the shared lock of `SpiceApi`, so searches on separate propagations may run concurrently. A search reads the attitude without changing it: the attitude of a propagated spacecraft is the timeline of its run frozen on its solution, each law evaluated on the state read (#955, C9), the attitudes added by hand (`AddStateOrientationToIcrf`) those of a spacecraft without a solution, and a read stores nothing ([#523](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/523); see the next row), so the attitude a search reads depends neither on earlier reads nor on the order of the threads. The frame of a kernel-backed spacecraft reads SPICE at each call and caches nothing. Searches on the same spacecraft or on fresh ones, concurrently or in sequence, give the same windows to the tick (`FieldOfViewSearchTests.ConcurrentSearches_EqualSequentialSearches`, `OccultationSearchValidationTests.ConcurrentSearches_GiveTheResultsOfSequentialOnes`) |
| The attitude of a managed spacecraft (`SpacecraftFrame`) and the frames only the library holds | Yes | The attitude of a propagated spacecraft reads the state of the solution (the lock of its propagator taken by the first read inside a step only, #961), then evaluates its law with no lock held (#955, C9); the attitudes added by hand are read under a lock of their own, a leaf: no region of it takes another lock or calls SPICE. An ephemeris read in the frame of a managed spacecraft with an attitude, or of a site built from coordinates (TEME, CIRS and TIRS too), is read in J2000 and checked under the shared SPICE lock, then rotated into that frame after it, each SPICE call the rotation makes taking the lock itself ([#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955); before 12.0.0 it was rotated under the SPICE lock, [#682](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/682), and the lock of the attitudes nested inside it), so the frame code of a custom `IDataProvider` no longer runs under the SPICE lock. A `SiteFrame` reads its body's frame through SPICE, whose lock is re-entrant. Whether the frame of a site from the kernels is the kernel frame or the frame of its coordinates (#690) is decided under the lock of the SPICE read itself, in `SpiceApi.TransformFrame`, the ephemeris reads and the coordinate searches, and the rotation after the lock follows that decision, so a frame kernel loaded or unloaded by another thread gives the result of one kernel pool or the other, never a mix ([#983](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/983)) |
| `CovariancePropagationOptions`, `RtnProcessNoise`, `ConsiderParameters`, `ManeuverExecutionError` | Yes | Immutable |
| `Spacecraft.WriteKernels` and the `SpacecraftKernels` it returns | Yes, outside a run on the spacecraft | The call samples the trajectory of the spacecraft before it takes the shared SPICE lock (the samples evaluate its solution, under the lock of its propagator, #955), then holds the SPICE lock from its load-scope checks to its last load, and `Dispose`, idempotent, unloads under it; two calls on two spacecraft serialize. Not during a run on the spacecraft, whose solution it writes ([One Run at a Time per Spacecraft](#one-run-at-a-time-per-spacecraft)) |

## One Run at a Time per Spacecraft

A spacecraft takes one run at a time (decision 43 of #668, decided by S. Guillet, 2026-11-23). Every run re-arms its
spacecraft before it integrates (the solution or tables and the attitudes added by hand dropped, tanks refuelled,
`ExecutedManeuvers` emptied, the plan run again from its first maneuver) and writes its results on it as it goes, its
solution at its end. Before the run guard,
two runs on one spacecraft through different paths interleaved with no exception: two concurrent `Spacecraft.Propagate`
calls with an apogee raise left the tank at 841.263915 kg in 1 trial of 12 in the gap analysis of lot L5, against
917.541305 kg for a run alone, and at 822.53 kg against 907.36 kg in 12 trials of 12 started together on 11.0.0 (step 3
of #850), the burn charged twice, while both returned solutions were those of a run alone
([#793](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/793)).

Since step 3 of #850 (#793, decided by S. Guillet, 2026-11-30), every run takes the **run guard** of its spacecraft,
and returns it when it ends, completed, stopped or thrown:

- **A second run is refused.** A run on a spacecraft that a run holds, through another propagator instance,
  `Spacecraft.Propagate`, a `TlePropagator`, a scenario or a batch, on another thread or nested in the run on its own
  thread (a force or an `IIntegrator` of yours that propagates the spacecraft of its run), throws
  `InvalidOperationException` ("Spacecraft *name* (*id*) is in a run already: a spacecraft takes one run at a time")
  before anything changes. It is not queued: a lock that serialized the runs of a spacecraft would hide the misuse and
  leave the stored result to whichever thread ran last (#793).
- **Two calls on one `PropagatorBase` instance serialize.** The guard is taken inside the lock of the instance, before
  the checks of `Propagate` and its token, so a second `Propagate` on a running `CentralBodyPropagator` waits for the
  lock as before (decision 28 of lot L4) and takes the guard once the first run has returned it
  ([The Lock of a Propagator Instance](#the-lock-of-a-propagator-instance)). A `TlePropagator` has no instance lock: a
  second call on a running one is refused like any other run. `Propagate` checks nothing before the guard, so a token
  already cancelled gives the guard's exception; the argument checks of a propagator's constructor come first, and
  `Spacecraft.Propagate` builds its propagator before it runs it, so a busy spacecraft given, say, a window of zero
  length throws that `ArgumentException`.
- **The plan is not changed during a run** (decision 96 of #668, decided by S. Guillet, 2026-11-24). A run reads the
  plan as it goes, its head at the re-arm and each next maneuver when the previous one ends, so `SetManeuvers` throws
  `InvalidOperationException` ("The plan of *name* (*id*) cannot change during a run on it") while a run holds the
  spacecraft, from another thread or from code the run calls, and the plan is left as it was (in the second review of
  L5a, the plan [m1, m2] set again during a run of [m1, m2] left `ExecutedManeuvers` reading m1, m1). The guard is read
  and written under the lock of `SetManeuvers`, so a plan set before the run starts is the plan the run reads.
- **A scenario and a batch take the guards of all their spacecraft at their start**, all or none (O3 of step 3 of
  #850): a spacecraft that a run outside them holds makes `Scenario.Simulate` or `BatchPropagator.Propagate` throw
  `InvalidOperationException` naming it before any star, spacecraft or task runs, and no plan of their spacecraft
  changes until they return, even before the turn of that spacecraft. `Scenario.Simulate` takes them after the checks
  of its own arguments (something to simulate, the length of its window) and before its third-body check and its
  token; `BatchPropagator.Propagate` after its duplicate check and before its token. The runs inside them know that the
  guard is held through the call that holds it, not through their thread (the tasks of a batch run on pool threads).
- **A Monte Carlo campaign** propagates a spacecraft built for each run from its template, never the template, so it
  runs whether or not a run holds the template.

What the guard does not check, the rules that stay documented: the other writes on a spacecraft during a run on it
(`SetInitialOrbitalParameters`, which a built propagator refuses at its run since #783, `AddPropagatedStates`,
`SpacecraftFrame.AddStateOrientationToIcrf`, `AddFuelTank`, `AddEngine`, `AddPayload`, `SetChild`, `SetParent`), and
the reads of what a run writes (its solution and attitude, fuel, `ExecutedManeuvers`), which are those of the
run once it has returned (O4 of step 3 of #850). During the run the spacecraft holds no solution (the re-arm): a read of
it is the two-body orbit of its initial orbit, SGP4 for a TLE (#955). Write the kernels of a spacecraft (`WriteKernels`,
`WriteEphemeris`, `WriteOrientation`, a Cosmographia export) once the run has returned: they read the solution and the
attitude the run is replacing (decisions 43 and 96 of #668). `WriteKernels` itself holds the SPICE lock from its
load-scope checks to its last load, so two calls on two spacecraft, into one directory or two, serialize and both
succeed.

The guard costs a take and a return per run, each under the lock of the plans of all spacecraft (a static lock, held
for a test and a write). `RunGuardCostTests` measures a take and a return of the guard (`EnterRun`, `ExitRun`), 250 000
pairs on one spacecraft alone and on four threads at once, each on its own spacecraft, so the four contend for that
lock: 17.4 to 29.0 ns per pair alone and 43.3 to 75.0 ns on four threads. It also times a parallel batch of 16
point-mass LEO hours in RK7(8), 9.9 to 12.8 ms, as the scale of a run; that batch takes the guards of its 16 spacecraft
once at its start, and its runs take none of their own, so its time does not measure the guard per run (best of 3 on
Linux x64, Windows x64 and macOS arm64, CI run 46531463694 of step 3 of #850, no threshold).

## The Lock of a Propagator Instance

A propagator instance has one lock for its forces, kept across its runs (#782, decisions 25 and 28 of lot L4 of #668,
decided by S. Guillet, 2026-11-22). Each run of the instance holds it from its start to its end, the forces you added to
an integrator (a `ForceBase` of your own) and a bare `IIntegrator` included; the evaluations of the solutions of all its
runs (`GetStateVector`, `GetStateTransitionMatrix`, `GetCovariance`, …, the replay of a conjunction analysis) take it.
Three consequences follow:

- **Lock order.** Code a run calls (a `ForceBase`, a bare `IIntegrator`) must not evaluate the solution of another
  propagator that may be running: two reused instances whose forces evaluate each other's earlier solutions deadlock,
  each run holding its own lock and waiting for the other's. The library itself evaluates no solution under the SPICE
  lock or the lock of the attitudes added by hand, refuses a spacecraft as a third body, and throws where the evaluation of a
  solution reaches the evaluation of a solution ([The Lock Order](#the-lock-order)), so it cannot deadlock by itself.
- **An evaluation waits for a running run.** An evaluation of an earlier solution of an instance, on another thread,
  waits for the end of the run of that instance in progress, and then gives the values it gave before that run
  (`PropagatorReuseTests`); query the solutions of an instance between its runs, or build a new propagator per run, as
  `Spacecraft.Propagate`, `Scenario.Simulate`, `BatchPropagator` and `MonteCarloPropagator` do. A read of a step of an
  RK7(8) solution whose extension an earlier read computed takes no lock and does not wait (#961, D4), its state and,
  since #970 (D4), Φ, Ψ and the covariance; the first read of a step, the state's or the variational values', does.
- **A waiting `Propagate` reads its token once it holds the lock.** A second `Propagate` on an instance that is running
  waits for the first to end before it reads its `CancellationToken`, so a token cancelled while it waits stops it only
  once it holds the lock, before anything changes ([Cancellation](../reference/propagators.md#cancellation)).

## The Lock Order

Since the reads of a propagated spacecraft evaluate its solution under the lock of its propagator
([#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955), decided by S. Guillet, 2026-12-11), the library takes its locks in one order: the lock of a propagator
(internal `DynamicsSyncRoot`), then the SPICE lock, then the lock of the attitudes added by hand to a spacecraft, a leaf. No path goes from the SPICE
lock to a propagator:

- **`SpiceApi.ReadEphemeris`** (both overloads) reads and checks its J2000 state under the SPICE lock, and rotates it
  into a frame only the library holds (TEME, CIRS, TIRS, the frame of a site from coordinates or of a managed
  spacecraft) after it, each SPICE call of the rotation taking the lock itself. The frame code of a custom
  `IDataProvider` no longer runs under the SPICE lock, and the record lock no longer nests inside it (before 12.0.0 the
  rotation ran under the SPICE lock, [#682](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/682)).
- **The evaluation of a solution is not re-entrant.** An evaluation that runs the forces of a propagation (the extension
  of a step of an RK7(8) solution, its variational values, the steps of its dynamics beyond its ends) marks its thread, and
  an evaluation that starts on a marked thread throws `InvalidOperationException` naming both spacecraft. Every read
  inside a step of an RK7(8) solution counts as an evaluation, its step extended or not (#961), so that whether a force
  may read a solution does not depend on the reads made before: a force that
  reads its own propagated spacecraft would recurse into a stack overflow, which ends the process, and two spacecraft
  whose forces read each other would deadlock on the locks of their propagators. Read the other spacecraft before the
  propagation, or give the force a model of its own. A run is not an evaluation: during its run a spacecraft has no
  solution (the re-arm), and a read of it is the two-body orbit of its initial orbit, which takes no lock.
- **A spacecraft is refused as a third body** with `ArgumentException` before the re-arm, at the place of the GM check
  of #940: in `PropagationOptions.ThirdBodies` and the bodies of a scenario (`options`), in a Monte Carlo configuration
  (`config`) and in the third-body forces of an integrator given to a propagator (`integrator`).
- **The attitude law is evaluated with no lock held** (C9): the attitude of a propagated spacecraft reads the state of
  its solution, under the lock of its propagator, releases it, then evaluates the law, so a law whose target is another
  propagated spacecraft never nests two locks of propagators. A user's `Attitude.ComputeOrientation` is called after the
  run, any number of times, from any thread ([The attitude of a propagated spacecraft](../reference/attitudes.md#the-attitude-of-a-propagated-spacecraft)).
- **A read replica of CSPICE has its own lock, a leaf** (#966): the version of the kernel set and the list of kernels of
  the main instance are read under the SPICE lock, which is released before a replica is taken, loaded or read; no
  thread holds the SPICE lock and the lock of a replica together, and a replica is taken without waiting.
- **The kernels are sampled before the SPICE lock**: `WriteKernels` and the Cosmographia export evaluate the solution of
  the spacecraft for its SPK and its attitude for its CK first, then take the SPICE lock to check, write and load.

Reads of one spacecraft from several threads follow the rule of `GetStateVector` in the table above: the first read
inside a step of an RK7(8) solution takes the lock of its propagator to compute the extension of the step, and the later
reads of that step take no lock and run in parallel (#961, and #970 for Φ, Ψ and the covariance; between #955 and #961
every read inside a step took the lock, and before 12.0.0 the reads of the stored states ran in parallel). To read one
spacecraft at many epochs from several threads, sample its solution once (`PropagationSolution.Sample`) and share the
list.

## Shared Bodies, One Options Value

Since 11.0.0 a task need not have its own `CelestialBody` with geopotential: each propagation builds its own field
from the body's model (R06 of #668), so the tasks may share one Earth, and one `PropagationOptions` value
([Propagation Options](../reference/propagators.md#propagation-options)), bit for bit the runs of a body per task.

Build each task's initial state on that Earth: the bodies of one NAIF identifier in a propagation, the centre of the
orbit included, must have the same GM, radii, gravitational field and atmospheric model, so a state about another Earth
without the geopotential fails every task with `ArgumentException` (#674).

```csharp
// Inputs: taskCount (int), orbit (StateVector), window (Window)
// One Earth with geopotential, shared by every task
var earth = new CelestialBody(PlanetsAndMoons.Earth,
    new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10));
var options = new PropagationOptions
{
    Integrator = new RK78IntegratorOptions
    {
        AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10, InitialStep = TimeSpan.FromSeconds(30.0)
    },
    ThirdBodies = new CelestialItem[] { Stars.SunBody, PlanetsAndMoons.MoonBody }
};

var tasks = new List<PropagationTask>();
for (int i = 0; i < taskCount; i++)
{
    // The same state about the shared Earth
    var spacecraft = new Spacecraft(-(1000 + i), $"Sat-{i}", 100.0, new StateVector(orbit.Position, orbit.Velocity, earth, orbit.Epoch, orbit.Frame),
        10000.0, new Clock($"clk-{i}", 256));
    tasks.Add(new PropagationTask(spacecraft, window, options));
}

var result = BatchPropagator.Propagate(tasks);
```

## Monte Carlo Pattern

A campaign of `MonteCarloConfiguration.Propagation` shares its bodies, the template's central body with a geopotential
included: each run builds its own integrator, forces and field (11.0.0, R06 of #668). The `CelestialBodiesFactory`,
`DeltaT` and `IntegratorFactory` of 10.x were removed in 11.0.0 (R07 of #668).

```csharp
// Inputs: spacecraft (Spacecraft), window (Window)
var config = new MonteCarloConfiguration
{
    StatisticsStep = TimeSpan.FromSeconds(60.0),
    RunCount = 100,
    Seed = 42,
    TemplateSpacecraft = spacecraft,   // its initial state carries the covariance that is sampled
    Window = window,
    Propagation = new PropagationOptions
    {
        Integrator = new RK78IntegratorOptions
        {
            AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10, InitialStep = TimeSpan.FromSeconds(30.0)
        },
        ThirdBodies = new CelestialItem[] { Stars.SunBody, PlanetsAndMoons.MoonBody }
    }
};
```

## Your Own Threads

An application that schedules its propagations itself, a service whose requests are independent for instance, calls
`Spacecraft.Propagate` on as many threads as it likes, each on a spacecraft of its own: a spacecraft takes one run at a
time, and a second run on one that a run holds throws `InvalidOperationException`
([One Run at a Time per Spacecraft](#one-run-at-a-time-per-spacecraft)). Once, at the start of the application, turn
on the read replicas of CSPICE, one per thread that builds propagators ([below](#read-replicas-of-cspice)):

```csharp
// Once, at the start of the application: one read replica of CSPICE per thread that builds propagators (at most 64)
int threads = Math.Min(Environment.ProcessorCount, 64);
Configuration.Instance.SetSpiceReadReplicas(threads);
```

Then each request builds its spacecraft and propagates it on its thread. The options value and the bodies are shared,
and each solution is bit for bit that of the same propagation run alone:

```csharp
// Inputs: threads (int), orbits (IReadOnlyList<StateVector>), window (Window)
var options = new PropagationOptions
{
    ThirdBodies = new CelestialItem[] { Stars.SunBody, PlanetsAndMoons.MoonBody }
};

var ephemerides = new IReadOnlyList<StateVector>[orbits.Count];
Parallel.For(0, orbits.Count, new ParallelOptions { MaxDegreeOfParallelism = threads }, i =>
{
    // One spacecraft per request: a spacecraft takes one run at a time
    var spacecraft = new Spacecraft(-(2000 + i), $"REQUEST-{i}", 100.0, orbits[i]);
    var solution = spacecraft.Propagate(window, options);
    ephemerides[i] = solution.Sample(window, TimeSpan.FromMinutes(10.0));
});
```

### Read Replicas of CSPICE

The constructor of a propagator reads, through CSPICE, the ephemerides of its third bodies every 60 s over the window
and the orientation of its central body where a force needs it (a geopotential of degree 2 or more, drag). CSPICE is
not thread-safe, so those reads take the one SPICE lock of the process, and without replicas the constructors of
propagators on several threads read their grids one at a time
([#966](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/966)).
`Configuration.Instance.SetSpiceReadReplicas(count)` (0 by default, at most 64) loads `count` copies of the native
library, each with its own CSPICE state, kernels and lock, which read those grids outside the SPICE lock. Every result
is the same, bit for bit; a read that finds no free replica does not wait for one and is read under the SPICE lock, as
without replicas. Each replica is a file in the system's temporary directory, holds about 13 MB with the kernels of
the tests, and loads the kernels of the main instance again after each load or unload of a kernel, so change the
kernels before the parallel work, not during it. The details, and what a replica does not serve (an orientation while a
CK is loaded, among others), are on [Read replicas of CSPICE](../reference/spice-api.md#read-replicas-of-cspice).

The replicas serve every path that builds a propagator, `Spacecraft.Propagate`, `CentralBodyPropagator`,
`Scenario.Simulate`, a batch and a Monte Carlo campaign alike. The tasks of one `BatchPropagator.Propagate` call, and
so the runs of one Monte Carlo campaign, already read the grids they share once
([BatchPropagator Constraints](#batchpropagator-constraints)): there the replicas serve the tasks whose grids differ
(another window, another central body or other third bodies).

### Reading the Solutions on Several Threads

A solution is immutable from outside the library once published, and its reads follow the rule of `GetStateVector` in
the [table](#constraint-table): the first read inside a step of an RK7(8) solution takes the lock of its propagator,
the later reads of that step run in parallel. Read each spacecraft on the thread that propagated it, as above, or sample
it once (`PropagationSolution.Sample`) and share the list. A force or an attitude law of yours that reads another
propagated spacecraft follows [The Lock Order](#the-lock-order).

## BatchPropagator Constraints

- **Duplicate detection**: Reusing the same `Spacecraft` instance across tasks throws `ArgumentException`.
- **A busy spacecraft**: the batch takes the run guards of all its spacecraft at its start, so a spacecraft that a run
  outside the batch holds throws `InvalidOperationException` naming it before any task runs, and a run of a spacecraft
  of the batch outside it while the batch runs, or a `SetManeuvers` on it, throws too
  ([One Run at a Time per Spacecraft](#one-run-at-a-time-per-spacecraft)).
- **Fault isolation**: A failed task does not cancel or corrupt other tasks; a busy spacecraft is refused for the whole
  batch, before any task runs, not as the error of its task.
- **Integrators**: each task builds its own integrator from its `PropagationOptions`, so one options value serves
  every task.
- **Shared caches**: the tasks of one `BatchPropagator.Propagate` call (and so the runs of one Monte Carlo campaign)
  share the ephemeris and orientation caches they would build from the same inputs (the same body, observer and frame
  instances, the same window and grid step), built once by the first task that needs them and only read afterwards,
  each task bit for bit as if run alone; nothing is shared across calls
  ([#956](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/956)).

## See Also

- [Propagators](../reference/propagators.md)
- [Force Models](../reference/force-models.md)
- [High-Fidelity Propagation](high-fidelity-propagation.md)
