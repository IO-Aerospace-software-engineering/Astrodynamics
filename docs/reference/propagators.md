# Propagators

The propagation subsystem provides numerical and analytical orbit propagation through a segment-based architecture with event detection and dense output interpolation.

## CentralBodyPropagator

`CentralBodyPropagator` is the primary numerical propagator for LEO, GEO, lunar, and interplanetary missions. The central body is inferred from the spacecraft's initial orbital parameters.

### Propagation Frame

The initial state may be given in any inertial frame: ICRF, GCRF, B1950, FK4, ECLIPJ2000, ECLIPB1950 or GALACTIC. The
propagation runs in that frame, and its solution is in it. Every force input is evaluated in it as well: the
ephemeris cache of the bodies, the third-body positions and the rotation of the atmosphere. The trajectory therefore
does not depend on the inertial frame chosen, apart from rounding and from the step sequence of an adaptive
integrator, whose error control scales each component separately. GCRF has the axes of ICRF (the identity rotation,
[ICRF, GCRF And EME2000](frames.md#icrf-gcrf-and-eme2000)): a propagation from a GCRF state is, bit for bit, that of
its ICRF twin, labelled GCRF, with both integrators, a covariance and in SSB mode (#543; before 11.0.0 the propagator
rejected it).

A TLE or an osculating state in TEME is accepted too (#675; before 11.0.0 every path rejected it, "must be defined in
inertial frame"), and rotated once to ICRF, where the propagation runs and its states are: a TLE starts from its SGP4
state at the start of the window, on the Earth of the TLE (its observer); a TEME state from itself at its epoch, its
covariance through the Jacobian (TEME is quasi-inertial: v' = R v, P' = diag(R, R) P diag(R, R)ᵀ,
[TEME](frames.md#teme)). The run is bit for bit that of its ICRF twin, `start.ToFrame(Frame.ICRF)` on the same
observer, on every path: `Spacecraft.Propagate`, `Scenario.Simulate`, `BatchPropagator`, `MonteCarloPropagator` and
the constructors. The target orbit of an impulse of such a spacecraft is given
in ICRF: a target in another frame, TEME included, is rejected when the propagation is built. On every spacecraft the
target orbits of the impulses are given in the frame of the propagation (GCRF and ICRF, which share their axes, counting
as one), and any other frame is rejected when the
propagation is built (`ArgumentException`) and, for a maneuver attached after it was built, when it propagates
(`InvalidOperationException`) (#685; before 11.0.0 only a TLE or TEME spacecraft was checked there,
[The frame of a target orbit](impulse-maneuvers.md#the-frame-of-a-target-orbit)). CIRS, TIRS, the rotating frames and a set of mean elements in TEME
(`tle.ToMeanKeplerianElements()`, which has no state without its theory) are still rejected. For a TLE, see
[Numerical propagation of a TLE](tle.md#numerical-propagation-of-a-tle): its point-mass Earth is not SGP4.

### The date of the initial state

Give the state at the start of the window. A state given at another date is first moved to the start by two-body motion,
without the forces of the options: after one day, 230 km to 310 km off in LEO and 4 km in GEO. With
[`PropagationOptions.CarryInitialState`](#a-state-inside-the-window) it is propagated from its own date, with every force. A TLE is
read by SGP4 at the start, whatever its epoch.

### Propagation Loop

1. Write on each maneuver of the plan the engine and the centre the run resolved when it checked the chain, right after
   the re-arm (an impulse given no engine takes the spacecraft's only engine, a maneuver given no centre the observer of
   the initial orbit when it is a celestial body other than a star; decisions 61, 63, 64 and 99 of #668,
   [The engine and the centre](impulse-maneuvers.md#the-engine-and-the-centre)), then build event detectors from the
   spacecraft maneuver chain.
2. Integrate a segment until the next event or end of window.
3. Execute the maneuver via `IEventDetector.HandleEvent()`, update state; lay the attitudes chained after an impulse on
   the attitude timeline, from the end of its maneuver window, and build the detector of the next impulse. An impulse
   executed at the end of the window opens a last segment of zero length, so the solution ends with the state after it
   (#575).
4. Record the attitude from the timeline on the solution ([Attitudes](attitudes.md#the-attitude-timeline)), then
   publish the solution to the spacecraft, which reads it at the epoch asked
   ([The trajectory](spacecraft.md#the-trajectory); [#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955), decided by S. Guillet, 2026-12-11): a propagation
   computes no state on a grid, `PropagationSolution.Sample` gives one on request. Before 12.0.0 the propagation
   computed output states every `OutputStep` with the dense output of the solution, the states `GetStateVector` returns
   at their epochs, and every read of the spacecraft interpolated them, at an accuracy that output step set
   ([#954](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/954)); `PropagationOptions.OutputStep`
   is removed since 12.0.0, and the SPK and the CK of the spacecraft take a window and a step of their own
   ([The step of the kernels](spacecraft.md#the-step-of-the-kernels), #955 C10). The propagation runs to the window
   end on every path (`TlePropagator` included, one rule), so that the reads of the spacecraft, its attitude and its
   kernels cover the whole window and nothing is read past it: before 12.0.0 a grid of outputs that ended before the
   window gained its end in 11.0.0
   ([#741](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/741), decided by S. Guillet,
   2026-11-18; before, the outputs stopped up to ΔT/2 before the window end, where a read of the spacecraft throws,
   #527), and so did a grid that rounds the window up (R11 of #668, structuring choice 6, decided by S. Guillet,
   2026-11-19; before, the propagation ran to its last output, up to ΔT/2 past the window end, #626); in Velocity-Verlet
   the last integration step ends at the window end when the integration step does not divide the window.
   A window of zero length throws `ArgumentException` (`window`) at the start of the call, on every path that builds a
   numerical propagation, in `Scenario.Simulate` before its stars, whatever the scenario holds (a scenario of stars alone
   included, its stars not propagated and `IsSimulated` unchanged), in `MonteCarloPropagator.Propagate` before anything
   is sampled and in the `TlePropagator` constructor, one rule on every propagation path (decisions 7, 15 and 18 of lot
   L4, decided by S. Guillet, 2026-11-22; before, a numerical propagation re-armed the spacecraft and threw
   `InvalidOperationException` "Solution contains no segments", `TlePropagator` returned one sample at the start, and a
   scenario of stars alone propagated them and reported itself simulated), and in `Star.Propagate` before its step,
   the states the star held kept (before, the one state of the start replaced them).
   A third body whose GM is NaN, ±Infinity or negative (a natural body keeps the GM its data provider gives, #935) is
   refused with `ArgumentException` naming the parameter that carries the bodies, the message naming the body, its NAIF
   identifier, its GM and its `BODYnnn_GM`, before anything changes, on every path that builds a numerical propagation:
   by the options constructors of `CentralBodyPropagator` (and so `Spacecraft.Propagate` and a `PropagationTask`, whose
   batch reports it as the error of the task), naming `options`, for `PropagationOptions.ThirdBodies` as for the bodies
   of a scenario, after the check of one model per body and before the forces and the integrator are built, the bodies
   listed about the Sun in SSB mode included; by the constructor that takes an integrator with its forces, naming
   `integrator`, for the perturbing body of each `ThirdBodyPerturbation`, after the claim of the integrator and the GM of
   the central body; and, whatever the subclass of `PropagatorBase`, by `Propagate` before the re-arm, naming
   `integrator`, after the engines of the plan and before the mass check below. `Scenario.Simulate` checks the third
   bodies of every spacecraft (the bodies of the scenario, or `ThirdBodies`, its central body left out; a kernel-backed
   spacecraft, which takes no run, left out) before anything runs, naming `options`, spacecraft by spacecraft after its
   steps and before its mass (both below), so no star is propagated and `IsSimulated` is unchanged, the checks its run
   makes before its third bodies (its frame, its orbit, its central body) left to the run; and
   `MonteCarloPropagator.Propagate` checks those of `MonteCarloConfiguration.Propagation` before anything is sampled,
   naming `config`, after the window and before the mass. A third body of GM 0 (`new CelestialBody(id)` of a body of the
   kernels whose `BODYnnn_GM` the kernel pool lacks) is accepted: its third-body acceleration is zero, a point-mass run
   with it bit for bit the run without it, and it takes part otherwise as any listed body (an occulter of the solar
   radiation pressure, an Earth's atmosphere for drag, its ephemeris read over the window); a static object of
   `PlanetsAndMoons` whose provider gives no GM throws its `InvalidOperationException` naming `BODYnnn_GM` at the check
   ([#940](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/940), decided by S. Guillet,
   2026-12-07; before, a GM of NaN or ±Infinity failed inside the run after the re-arm with an exception naming neither
   the body nor its GM, and a negative GM repelled the spacecraft with no exception). A custom `IIntegrator`, whose
   forces the run cannot read, is not checked.
   A spacecraft of total mass 0 at the start of its run (its dry mass, the initial quantity of its tanks, its payloads
   and its child) propagated with a force that divides by that mass, drag, solar, albedo or thermal radiation pressure,
   throws `InvalidOperationException` naming the spacecraft and the forces, before anything changes, on every path that
   builds a numerical propagation: in the run's checks after the engines of the plan and before the token (for an
   avoidance option, whose integrator evaluates its forces with the trial's mass, that mass); in `Scenario.Simulate` for every
   spacecraft after the third-body check, before anything runs; in `MonteCarloPropagator.Propagate` for the template
   before anything is sampled; a batch reports it as the error of the task
   ([#813](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/813), step 10 of #850; before, an
   RK7(8) run threw `ArgumentOutOfRangeException` naming `seconds` in its integration after the re-arm, and a
   Velocity-Verlet run stored NaN states with no exception). A mass of 0 without those forces is propagated. A custom
   `IIntegrator`, whose forces the run cannot read, is not checked
   ([Force models](force-models.md#the-mass-the-forces-divide-by)).
   A fixed-step RK7(8) or a Velocity-Verlet whose steps over the window no array can hold (more than about 2.1e9) is
   refused by the constructors of `CentralBodyPropagator` (`options`, or `integrator`) and, whatever the subclass of
   `PropagatorBase`, by `Propagate` before the re-arm, the last of the run's checks, after the mass and before the token,
   with `ArgumentException` naming `integrator`
   ([#924](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/924); before, a subclass of your
   own met the refusal of its first segment after the re-arm, the spacecraft left re-armed and partial;
   [Integrators](integrators.md#the-buffers-of-a-segment)). `Scenario.Simulate` checks it for every spacecraft before
   anything runs, with the `ArgumentException` naming `options` of that spacecraft's run, its steps counted with the
   variational equations the run would enable (the covariance propagated under Auto or asked for, 6 (6 + p) doubles per
   step, p the parameters Cd and Cr of its forces): spacecraft by spacecraft after its central body (#946) and before the mass check, after the third-body
   check and before the token, so no star is propagated and `IsSimulated` is unchanged, ahead of the other refusals of
   that spacecraft's run ([#923](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/923); before,
   the scenario set `IsSimulated` false and propagated its stars again before the refusal).

### Supported Perturbations

- Central-body gravity
- Third-body perturbations
- EGM2008 geopotential
- Atmospheric drag
- Solar radiation pressure
- Albedo radiation pressure
- Thermal radiation pressure

### Propagation Options

`PropagationOptions` (R06 of [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), lot
L4, 11.0.0) holds every setting of a numerical propagation, as values: each run builds its own integrator, forces and
geopotential field from them, so one value serves any number of propagations, on any thread. A variant is
`PropagationOptions.Default with { … }`; a one-property check runs in `init`, and so again in a `with`; the rules between
the settings and the inputs run at the start of the call, before anything changes.

```csharp
// Inputs: spacecraft (Spacecraft), window (Window)
var rk = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 };
var options = PropagationOptions.Default with
{
    Integrator = rk,
    ThirdBodies = new CelestialItem[] { Stars.SunBody, PlanetsAndMoons.MoonBody },
    AtmosphericDrag = true,
    SolarRadiationPressure = true,
    Geopotential = GeopotentialModelParameters.Egm2008(10)
};
var solution = spacecraft.Propagate(window, options);
Console.WriteLine($"{solution.Options.ThirdBodies.Count} third bodies, {solution.Options.Atmosphere.GetType().Name}");
```

| Property | Default | Description |
|----------|---------|-------------|
| `Integrator` | `RK78IntegratorOptions.Default` | The integrator: `RK78IntegratorOptions` (RK7(8), the tolerances of 1e-9 of `new RK78Integrator()`, `FixedStep` for the fixed-step mode) or `VVIntegratorOptions` (Velocity-Verlet, `Step` 1 s); see [Integrators](integrators.md#integrator-options). Null throws |
| `ThirdBodies` | null | The bodies other than the central body: none on `Spacecraft.Propagate`, `CentralBodyPropagator`, `PropagationTask` and `MonteCarloConfiguration.Propagation`; the bodies of the scenario on `Scenario.Simulate`, where a list that differs from them throws. Held as a copy, compared by value |
| `AtmosphericDrag`, `SolarRadiationPressure` | false | The forces of the flags of the constructors |
| `AlbedoRadiationPressure`, `ThermalRadiationPressure` | false | The albedo and thermal radiation pressure of the central body, which needs the coefficients of its `CelestialBody` constructor: a coefficient of 0, the value of every predefined body, throws `ArgumentException`. Another body's goes through the constructor that takes an integrator with its forces |
| `RelativisticCorrection` | false | The [relativistic correction](force-models.md#relativisticcorrection) to the attraction of the central body, 2 to 3 m a day in low orbit (14.0.0) |
| `Geopotential` | null | The geopotential of the central body, with [its tide](force-models.md#the-tides-of-a-body), a fallback: a body without a model takes it, a body with an equal model runs with it, a body with another model throws `ArgumentException` naming both; null, the body's ([Force Models](force-models.md#geopotential-model-parameters)) |
| `Atmosphere` | null | The atmosphere of the central body's drag, the same fallback (the atmosphere that the Earth and Mars have without a model counts as not given: the option replaces it; for the Earth, give [the space weather of each day](force-models.md#the-space-weather-of-each-day)); about the Sun it throws |
| `CarryInitialState` | false | Whether a state of another date than the start of the window is propagated from its own date with every force, back and forwards; false moves it to the start by two-body motion ([A state inside the window](#a-state-inside-the-window); 13.8.0) |
| `CovariancePropagation` | null (Auto) | The covariance options; Auto propagates the covariance of the initial orbital parameters under RK7(8) when it is given at the window start, or at any date with `CarryInitialState`, and says otherwise why in `GetCovariance`; an indefinite one throws, naming `StateVector.WithRemediatedCovariance()` and `CovariancePropagationOptions.None`, which turns it off ([Covariance Propagation](covariance-propagation.md#activation)) |

!!! warning "Covariance Auto: the cost of an explicit request"
    With `CovariancePropagation` null (Auto), a covariance that the initial orbital parameters carry at the window start
    is propagated under RK7(8), with the options `new CovariancePropagationOptions { Mode =
    CovariancePropagationMode.Covariance }` exactly, so the run costs what asking for the covariance always cost, not a
    new cost: over a LEO day at the RK7(8) defaults, 1.5 to 1.8 times the run without covariance about a point-mass
    Earth, 5.2 times with EGM2008 10×10 and drag, 1.2 times in SSB mode
    (`DefaultIntegratorFiguresTests.CovarianceAuto_Cost`, best of five, measured alone in CI run 48975625243 of #955 on Linux x64, Windows x64 and macOS arm64, no threshold; 1.4 to 1.5, 7.4 to 8.7 and 1.4 to 1.5 times in the CI of #789 at aefd6c2b, before #956 and #955; decision 30 of lot L4), the trajectory unchanged bit for bit. Pass `CovariancePropagation = CovariancePropagationOptions.None` to
    propagate the state alone ([Covariance Propagation](covariance-propagation.md#activation); decision 17 of lot L4 of
    #668, decided by S. Guillet, 2026-11-22).

The options entry points are `Spacecraft.Propagate(window, options)`, `CentralBodyPropagator(window, spacecraft,
options)`, `Scenario.Simulate(options)` (synchronous, the spacecraft in turn), `PropagationTask(spacecraft, window,
options)` with `BatchPropagator.Propagate`, and `MonteCarloConfiguration.Propagation`; no async overload takes them
(resolution C2 of the design). Each default equals its explicit settings (`IntegratorDefaultsTests`): on every entry
point a run without settings is the run of `new RK78Integrator()` about the central body alone, and
`VVIntegratorOptions.Default` is `new VVIntegrator(TimeSpan.FromSeconds(1))`.

The members that took the settings as arguments were removed in 11.0.0 (R07 of #668, section 7 of the re-baseline: no
forwarder): the flag overloads of `Spacecraft.Propagate`, `PropagateAsync`, the flag constructors of
`CentralBodyPropagator`, the three `Scenario.SimulateAsync`, the `CentralBodyPropagatorBuilder`, the flags constructor of
`PropagationTask` and the factories of `MonteCarloConfiguration`. Their runs are those of the options naming the same
integrator, bodies and flags, bit for bit (lot L4, step 1). The members without an integrator stepped Velocity-Verlet
at the output step: pass `new VVIntegratorOptions { Step = step }` and read the states at that step with
`PropagationSolution.Sample(window, step)` (a TT window about the Earth) to keep their results bit for bit (1 442 of
1 442 states over a LEO day at 60 s with the Moon, the Sun, drag, SRP and a burn, on every path), or keep
the default RK7(8): the tutorial's point-mass LEO day ends 974 km from the Keplerian closed form with Velocity-Verlet at
60 s, 1.36 m with RK7(8) at 1e-9.

`PropagationSolution.Options` holds the resolved settings of a run of these entry points, with no null left where a
value applies: the third bodies of the run (the central body aside), the geopotential of the central body (null for a
point mass), the atmosphere of its drag (`CelestialBody.Atmosphere`: its model, the one the library knows for
the Earth and for Mars without one, or null), and the covariance options the run used (`CovariancePropagationOptions.None` when it
propagated none). Passed back to the same entry point, they repeat the run. A run of the other constructors has none.

Each run builds the geopotential field of the central body from its model, over the coefficients the model reads once:
propagations, a batch, a scenario and a Monte Carlo campaign may share one `CelestialBody` with a geopotential, on any
thread, bit for bit the runs of separate bodies (section A of the re-baseline of #668, decided by S. Guillet, 2026-11-19;
before 11.0.0 a propagation evaluated the field of the body, whose buffers are not thread-safe). The body's own
`EvaluateGravitationalAcceleration` still evaluates its field, on one thread at a time.

### CentralBodyPropagator Constructors

| Constructor | Description |
|-------------|-------------|
| `CentralBodyPropagator(window, spacecraft, options)` | The settings of a `PropagationOptions` value, null for `PropagationOptions.Default` (above): the propagator builds its integrator and forces |
| `CentralBodyPropagator(window, spacecraft, integrator, options = null)` | Use a pre-configured integrator (forces already added), which the propagator initializes with its initial state: the path of a force list of your own (albedo or thermal radiation of a body other than the central body, a force of your own); with `CovariancePropagationOptions`, the covariance propagation, the columns of Ψ following the forces of the integrator (one constructor since 11.0.0, the overload of a `covariancePropagation` parameter before); the SPK and the CK of its spacecraft on a grid of 60 s (its `deltaT` parameter removed in 12.0.0, #955) |

When the propagator builds the forces (the options constructor) the central body takes part with the models of the
observer: it is inserted first when no listed body has its NAIF identifier (a run that lists it is unchanged), and a
listed body of its identifier, or two listed bodies of one identifier, must have the same GM, radii, gravitational field
and atmospheric model (`ArgumentException` otherwise). Drag is that of the central body's atmosphere, NRLMSISE-00 at
nominal space weather for an Earth without a model, and of each other listed body with an atmosphere, the Earth and Mars
always having one, within its sphere of influence ([Force Models](force-models.md#atmosphericdrag)). A central body whose GM is not above 0, a body of the kernels whose
`BODYnnn_GM` the kernel pool lacks (no GM kernel such as NAIF's `gm_de440.tpc`), throws `ArgumentException`
(`spacecraft`) naming it, on every constructor and so on every propagation path, before the integrator of an options
constructor is built and claimed, after the claim of an integrator given to the constructor (decision 27, below), and
`Scenario.Simulate` refuses it before anything runs, in the order of the spacecraft's propagator (after the settings of
the integrator and the frame and the orbit of the initial orbital parameters), before its steps, its third bodies and
its mass, so no star is propagated and `IsSimulated` is unchanged
([#946](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/946), decided by S. Guillet, 2026-12-09;
before, unless `ThirdBodies` was given, the stars and the spacecraft before it ran first) (11.0.0, R03 of #668: before, the propagation ran without central gravity, on a straight line; `new CelestialBody(id)` still accepts
the GM of 0); the constructors without celestial bodies use the integrator and its forces as
given and initialize it with the initial state of the propagation: about the central body (the Sun in SSB mode), in the
inertial frame of the propagation, at the TDB start of the window; at construction, at the start of every run and after
each event, so an `Initialize` by the caller between construction and `Propagate` has no effect on the run, under both
integrators (#782, decision 23 of lot L4 of #668, decided by S. Guillet, 2026-11-22: before, a later one replaced it for
the first segment, and with another frame or observer changed the run, 2.9e4 m over 2 h in ECLIPJ2000 about an EGM2008
10×10 Earth, 1.3e6 m over 2 days with an SSB-centred state). Before 11.0.0 they used it as given, and one its caller had
not initialized threw `NullReferenceException` at the first step. An integrator belongs to one propagator: a constructor
given an integrator already given to another propagator throws `ArgumentException` (`integrator`) before it changes it
(decision 24; before, the last propagator built set the observer, frame, time argument and variational equations of the
integrator for all). The claim is made once the checks of the window, the spacecraft and its maneuvers pass, before
anything changes the integrator, and is never released: a constructor rejected by a later check (a central body of GM 0,
covariance options the integrator or the initial covariance cannot take) leaves the integrator claimed, and the caller
builds a new one (decision 27 of lot L4 of #668, decided by S. Guillet, 2026-11-22). A subclass of `PropagatorBase` sets `InitialState` in its constructor: `Propagate` initializes the
integrator with it at every run; the base class publishes the solution of a run to the spacecraft, so a subclass
implements nothing to store it (the protected abstract `StorePropagatedStates` and the `deltaT` parameter of the
protected constructor `PropagatorBase(window, spacecraft, integrator)` were removed in 12.0.0, #955). A step of zero or
less throws `ArgumentOutOfRangeException`: the integrator's `Step` where the options are built (#674), the step of the
integrator on the constructors that take one.

A constructor changes nothing on the spacecraft. `Propagate` re-arms it once its checks pass, on every path, as
`Spacecraft.Propagate` does: the tanks refuelled, an empty `ExecutedManeuvers` swapped in, each maneuver the run
executes then swapping in a new list that adds it (decision 58 of #668), the solution or the tables and the attitudes added by hand of the previous propagation dropped, the maneuver chain started again from its head, and the spacecraft `IsPropagated` after
the run (#583, decided by S. Guillet, 2026-11-17; before 11.0.0 a second run through a propagator built directly fired no
burn and started with the fuel the first left).

Every run of one propagator instance is a fresh run (#782, decisions 22 to 25 of lot L4 of #668, decided by S. Guillet,
2026-11-22): once its checks pass and its token is read, and before the re-arm, `Propagate` initializes the integrator
with the initial state of the propagation, so runs 2 and 3 of an instance, after a completed or a stopped run, are bit
for bit a fresh spacecraft and propagator (positions, velocities, steps, reads of the spacecraft, attitude, maneuvers, fuel,
Φ and P; `PropagatorReuseTests`), and an `Initialize` that throws changes nothing. Before, an adaptive RK7(8) started the
first segment of a second run from the last step and controller history of the first: 1.7e-5 m on a 2 h point-mass LEO,
2.0e-5 m with EGM2008 10×10, the Moon, the Sun, drag, SRP and an impulse over 3 h, 1.5e-4 m in SSB mode at 1e-12 over 2
days (2 steps against 13), every element of Φ and P off; Velocity-Verlet and a fixed-step RK7(8), which keep no step
state, were already fresh. Each run holds the lock of the forces of the instance from its start to its end, the forces
you added and a bare `IIntegrator` included, and the evaluations of the solutions of all its runs take it, so the runs of
the instance, two concurrent `Propagate` calls on it and those evaluations serialize (decision 28 of lot L4 of #668,
decided by S. Guillet, 2026-11-22); the solution of an earlier run gives the same values after a later run. Code a run
calls (a `ForceBase`, a bare `IIntegrator`) must not evaluate the solution of another propagator that may be running: two
reused instances whose forces evaluate each other's earlier solutions deadlock (the library evaluates no solution under
the SPICE lock or the lock of the attitudes added by hand, so it cannot deadlock by itself); an evaluation of an earlier solution
on another thread waits for the end of the run in progress
([Thread Safety](../guides/thread-safety.md#the-lock-of-a-propagator-instance)). A reused instance keeps the initial state, the covariance and the options of
its construction, and its `Propagate` throws `InvalidOperationException`, before anything changes, once the spacecraft
holds other initial orbital parameters than those it was built from, compared by reference, so an equal orbit given
anew by `SetInitialOrbitalParameters` is another orbit
([#783](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/783), decision 37 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), decided by S. Guillet,
2026-11-23; before 11.0.0 the run started from the former orbit, matching no fresh propagator); build a new propagator
to propagate from another initial orbit. `Spacecraft.Propagate`, `Scenario.Simulate`, `BatchPropagator` and
`MonteCarloPropagator` build a new propagator at each call and are not concerned. The guard covers the orbit only: the
maneuver chain, the tanks and the coefficients of the spacecraft are read at each run.

The re-arm of a run drops the trajectory and the attitude of the spacecraft whatever `IsPropagated` says: the
solution of its last propagation, or the tables and the attitudes given by hand to a spacecraft without one
(`AddPropagatedStates`, `AddStateOrientationToIcrf`), on every path (decision 38 of #668, decided by S. Guillet,
2026-11-23): before 11.0.0 they were dropped only after a numerical propagation, so a first run kept the attitudes added
by hand, a quarter turn off a fresh run over half of its window and outside it in the gap analysis of L5, while a second
run dropped them (`RunIndependenceTests`). During its run a spacecraft holds no solution: a read of it there (a force of
another spacecraft's propagation that reads it) is the two-body orbit of its initial orbit
([The lock order](../guides/thread-safety.md#the-lock-order)).

The covariance propagation needs an `RK78Integrator` (`NotSupportedException` otherwise). Without it, a covariance of the
initial orbital parameters is not propagated: it stays on the initial state, the states of the solution carry none, and no
partial derivative is evaluated.

### PropagationSolution

`PropagationSolution` is the multi-segment container returned by propagation. It holds `PropagationSegment` objects, each containing `AcceptedStep` records that support Hermite interpolation. An RK7(8) solution also keeps the dynamics of the propagation, to compute its states between the steps at the accuracy of the integrator.

The solution is the one source of a propagated trajectory (#955, decided by S. Guillet, 2026-12-11): a propagation keeps
its accepted steps and computes no state on a grid, the spacecraft reads its solution at the epoch asked
([The trajectory](spacecraft.md#the-trajectory)), and a grid of states is an explicit request, `Sample`. A
Velocity-Verlet run keeps its solution as RK7(8) does since 12.0.0 (160 B per step, 13.8 MB for a spacecraft-day at its
default step of 1 s; [Integrators](integrators.md#vvintegrator)).

A solution is built by the propagators of the library only and cannot be changed once returned (decision 55 of #668,
decided by S. Guillet, 2026-11-23,
[#796](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/796)): its constructor, `AddSegment`
are internal, `Segments`, `Maneuvers` and the `Steps` of each segment are read-only views (a cast cannot write them),
and a `PropagationSegment` is built once from its steps. Before 11.0.0 a caller could add a step to a published
solution, `Spacecraft.LastPropagation` included, and so widen its window, or replace one of its output states.

| Member | Description |
|--------|-------------|
| `Segments` | Read-only list of `PropagationSegment` objects |
| `Sample(Window window, TimeSpan step)` | The states at the epochs of `window.Sample(step, includeEnd: true)`, each `GetStateVector` at its epoch, a read-only list ([Sampling a solution](#sampling-a-solution)); it replaces the output states of 11.x (StateVectors, removed in 12.0.0, #955) |
| `GetStateVector(Time epoch)` | The state at any epoch of `Window` as a `StateVector` about `Observer` in `Frame`, with its covariance when the propagation propagated it; throws `ArgumentOutOfRangeException` outside `Window`, naming it. RK7(8): the continuous extension of the accepted step, of order 8, computed at the first read inside the step (19 force evaluations, 20 for the last step of a segment; a later read of the step and a read at a boundary none; #961, [Integrators](integrators.md#the-continuous-extension-of-rk78)), at an event that ends a segment the state the propagation restarted from; Velocity-Verlet: cubic Hermite interpolation. At a maneuver, the state after it, whatever the scale of `epoch`: an epoch equal to that of the impulse belongs to the segment the impulse opens (#1053; before 13.1.0 a UTC, TT, TAI or GPS epoch read the state before it about half of the time about the Earth). The one public reader: the former `InterpolateAt`, an unnamed tuple that clamped outside the window, is internal since 11.0.0 (decision 54 of #668), the same state bit for bit |
| `Maneuvers` | The record of each maneuver the run executed, in execution order (`ExecutedManeuver`, below); empty for a `TlePropagator` solution |
| `ReferenceSystem` | The system of the run, get-only: the centre, its inertial axes, its time scale and its gravitational parameter ([The reference system of a body](celestial-bodies.md#the-reference-system-of-a-body)); null for a solution built by hand (14.0.0, [#1136](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1136)) |
| `Observer`, `Frame` | The observer and frame of its states, get-only: the central body and the inertial frame of the propagation, the TLE's Earth and `Frame.TEME` for a `TlePropagator` solution; null for a solution built by hand (public since 11.0.0, decision 53 of #668) |
| `Window` | The propagated window, to one tick: [first segment base, end of the propagation] in TDB labels; the reads accept an epoch of any scale within it, as the seconds of the time argument read it, one tick allowed at each end (decision 53 of #668) |
| `Options` | The resolved settings of a run of `PropagationOptions` (above); null for the constructors that take an integrator |
| `CovariancePropagation`, `SensitivityParameters`, `ExtendedCovarianceParameters` | The options of the covariance propagation (`CovariancePropagationOptions.None` when off, a `TlePropagator` solution included; null before 11.0.0, decision 56 of #668), the columns of Ψ, the consider parameters of the extended covariance |
| `GetStateTransitionMatrix`, `GetParameterSensitivity`, `GetCovariance`, `GetExtendedCovariance` | Φ, Ψ, P and the extended covariance at any epoch; see [Covariance Propagation](covariance-propagation.md#results) |

In covariance mode, the states of `GetStateVector` and `Sample` carry their covariance; the reads of the spacecraft
(`GetEphemeris`) carry none, nor does the SPK it writes (`Spacecraft.WriteEphemeris`, positions and velocities only):
the covariance is read from the solution.

#### Sampling a solution

`Sample(window, step)` gives the states of the solution at the epochs of `window.Sample(step, includeEnd: true)`, the
grid of every window read of the library ([Time and windows](time-and-windows.md)): the window start plus i·step in the
calendar of the time scale of the start, at or before the end, then the end, appended however close it lies to the last
point (no state of the list is interpolated, so the rule that replaced a point within ΔT/10 of the end by the end does
not apply). Each state is `GetStateVector` at its epoch, about `Observer` in `Frame`, with its covariance in covariance
mode, and costs the polynomial of the continuous extension inside an accepted step whose extension a read computed, 19 force evaluations at the first read inside a step ([Integrators](integrators.md#the-continuous-extension-of-rk78), #961); in covariance mode, P is that of the extension of the variational equations of the same step, 8 stage Jacobians more at the first read inside a step, none after ([Integrators](integrators.md#the-extension-of-the-variational-equations), #970). The grid is read in order: each epoch is located from the segment and the step of the epoch before, each segment base converted once to the time argument, the same seconds and the same step as a read located from scratch, so the states are those of `GetStateVector` bit for bit ([#962](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/962): 0.39 µs a state at every Velocity-Verlet step, 0.88 µs before). A step
of zero or less throws `ArgumentOutOfRangeException` (`step`), and a window that leaves `Window` (one tick allowed at
each end) `ArgumentOutOfRangeException` (`window`), the rule of the reads of a solution (decision 81 of #668)
([#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955), decided by S. Guillet, 2026-12-11).

It replaces `StateVectors`, the output states every `OutputStep` from the start, both removed in 12.0.0: at the same
epochs the states are the same, bit for bit. About the Earth the output states were uniform in TT (the time argument of the
propagation, [The time argument of a propagation](time-and-windows.md#the-time-argument-of-a-propagation)), so a window given in TT gives that grid; a window given in TDB
drifts from it by up to 29 µs a day. To read the states of a propagation about the Earth on the grid of its former
outputs, pass its window with both ends converted by `ToTT()` and the former output step (60 s by default).


#### The executed maneuvers

`PropagationSolution.Maneuvers` holds one sealed `ExecutedManeuver` record per maneuver the run executed, attitudes
included, in execution order (decision 57 of #668, decided by S. Guillet, 2026-11-23): the values of that run, which a
later run of the same maneuver does not change, where the definitions hold those of their last run only and are reset
by the next run's re-arm ([Impulse Maneuvers](impulse-maneuvers.md#maneuver-plan)).

| Member | Description |
|--------|-------------|
| `ExecutedManeuver.Definition` | The maneuver of the plan that was executed |
| `ExecutedManeuver.Epoch` | The TDB label of the event of an impulse, which carries its whole delta-V, or the activation of an attitude |
| `ExecutedManeuver.ThrustWindow` | The thrust window, unclipped: the equivalent constant-thrust burn [t − f dt, t + (1 − f) dt] of an impulse (#335), which may open before the propagation window; the activation of an attitude, of zero length |
| `ExecutedManeuver.ManeuverWindow` | The maneuver window, whose end gated the next maneuver |
| `ExecutedManeuver.DeltaV` | The delta-V of an impulse in the frame of the solution, m/s; `Vector3.Zero` for an attitude |
| `ExecutedManeuver.FuelBurned` | The fuel the impulse burned, kg (the rocket equation of `MassBefore`); 0 for an attitude |
| `ExecutedManeuver.MassBefore`, `ExecutedManeuver.MassAfter` | The total mass of the spacecraft before and after the execution (`GetTotalMass`, the child included), kg; equal for an attitude |

A record is built by the propagation only (no public constructor). A run stopped by its token returns no solution, so no
record; `Spacecraft.ExecutedManeuvers` then lists what the run executed up to the stop.

When conjunction assessment follows propagation, pass `PropagationSolution` directly to the SSA overloads to reuse the dense output.

## TlePropagator

`TlePropagator` provides SGP4/SDP4 propagation for TLE-driven workflows. Use it for catalog screening or when working with mean-element data sources.

```csharp
// Inputs: window (Window), spacecraft (Spacecraft), deltaT (TimeSpan)
var propagator = new TlePropagator(window, spacecraft, deltaT);
var solution = propagator.Propagate();
```

| Property | Description |
|----------|-------------|
| `Window` | Propagation time window |
| `Spacecraft` | The spacecraft being propagated |
| `DeltaT` | The spacing of the SGP4 samples, the nodes of the cubic Hermite of its solution |

The spacecraft has no maneuver plan, which SGP4 cannot execute: the constructor throws `ArgumentException`
(`spacecraft`) for one with a plan, and `Propagate` `InvalidOperationException` for a plan set after it, before anything
changes (decision 40 of #668, decided by S. Guillet, 2026-11-23; before 11.0.0 the plan was ignored). `Propagate`
samples the TLE the propagator was built from, and throws `InvalidOperationException`, as the numerical path does, once
the spacecraft holds other initial orbital parameters (#783, decision 37; before 11.0.0 the first sample came from the
TLE of the construction and the others from the spacecraft's orbit).

A run computes every sample and every acceleration first, then re-arms the spacecraft as a numerical propagation does
(the solution of a numerical propagation or the tables given by hand, the attitudes given by hand and the last solution
dropped, `ExecutedManeuvers` an empty list, its tanks refuelled) and stores nothing on it; a stop or an SGP4 failure
changes nothing (decision 38 of #668, decided by S. Guillet, 2026-11-23). The spacecraft is then not `IsPropagated`, and
reads SGP4 at every epoch, exact; the samples are those of the solution the run returns ([#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955), decided by S.
Guillet, 2026-12-11: before 12.0.0 they replaced the stored states, which `GetEphemeris` from the Earth without
aberration interpolated while every other read took SGP4, two answers for one spacecraft). A spacecraft it sampled has
no state for `WriteEphemeris` and `WriteKernels`: give it the states of the solution (`solution.Sample(window, step)`)
by `Spacecraft.AddPropagatedStates` to write them, tables that serve its SPK only, a TLE spacecraft reading SGP4
whatever its tables. Before 11.0.0 a run added its samples to the stored states, in one arc with those of earlier runs (122
states after two runs of one hour at 60 s, read across the gap between them), and kept the attitude record and the
solution of an earlier numerical run. Each run fills arrays of its own, so the solutions of two runs share no state
([#785](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/785), decision 39; before 11.0.0 they
held one array, its first state built once at construction).

The samples follow the rule of the numerical propagation, the window start plus i·`DeltaT`, counted in ticks, then the window end: ceil(L/ΔT) + 1 samples for a
window of length L, the last step shorter when ΔT does not divide L (#598); a grid point closer to the end than ΔT/10
is dropped, the last step then up to 1.1 ΔT (a window given in UTC is a few ticks longer or shorter in TDB, its
samples counted on its TDB start and end). A step of zero or less throws
`ArgumentOutOfRangeException` (`deltaT`), and a window of zero length `ArgumentException` (`window`), as on every
propagation path (decision 15 of lot L4 of #668; before 11.0.0, one sample at the start). Before 11.0.0 the samples were counted in whole seconds: a step below 1 s
threw `DivideByZeroException`, a fractional step ran past the window end (1.5 s over 10 s: to +15 s), and a window
that the step does not divide lost its end (90 s at 60 s: the last sample at +60 s).

The solution holds the SGP4 states at the samples, and between them the cubic Hermite of `PropagationSegment` on the
positions, the velocities and the accelerations of SGP4 at the samples (the central difference of its velocity at
±1 s, #675; zero before 11.0.0, which put the interpolated velocity up to 49.9 m/s off SGP4). For the ISS at 60 s,
`GetStateVector` is 4.3e-4 m/s and 0.38 m off SGP4 between the samples (the same on Linux x64,
Windows and macOS arm64), and exact at them; `tle.ToStateVector(t)` is the exact SGP4 state at any instant. The
solution's `Observer` and `Frame` are those of its samples, the TLE's Earth and `Frame.TEME`, so `GetStateVector` reads
it in TEME about the Earth (decision 53 of #668; before 11.0.0 they were not set and `GetStateVector` threw
`InvalidOperationException`). A TLE whose SGP4 fails within 1 s of an end of the window throws, before the spacecraft
receives any sample.

## BatchPropagator

`BatchPropagator` propagates multiple spacecraft in parallel with fault isolation, cancellation support, and progress reporting.
A task is `new PropagationTask(spacecraft, window, options)`, the settings of a [Propagation Options](#propagation-options)
value that every task may share (since 11.0.0 `PropagationTask` is not a positional record, has no `Deconstruct`, and
its constructor of flags and an integrator factory was removed, R07 of #668).

```csharp
// Inputs: spacecraft1 and spacecraft2 (Spacecraft), window (Window)
var options = new PropagationOptions
{
    Integrator = new RK78IntegratorOptions
    {
        AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10, InitialStep = TimeSpan.FromSeconds(30.0)
    },
    ThirdBodies = new CelestialItem[] { Stars.SunBody, PlanetsAndMoons.MoonBody }
};
var tasks = new List<PropagationTask>
{
    new PropagationTask(spacecraft1, window, options),
    new PropagationTask(spacecraft2, window, options)
};

var result = BatchPropagator.Propagate(tasks, new BatchOptions
{
    MaxDegreeOfParallelism = 4
});

foreach (var r in result.Results)
{
    if (r.Succeeded)
        Console.WriteLine($"{r.Spacecraft.Name}: {r.Solution.Sample(r.Solution.Window, TimeSpan.FromMinutes(10.0)).Count} states every 10 min");
    else
        Console.WriteLine($"{r.Spacecraft.Name}: FAILED — {r.Error.Message}");
}
```

| Property | Description |
|----------|-------------|
| `AllSucceeded` | Whether every task completed without error |
| `Failed` | The results of the failed tasks, a subset of `Results` (`Failed.Count` for their number) |
| `ElapsedTime` | Wall-clock time for the batch |
| `Results` | Per-task results with `Succeeded`, `Solution`, and `Error` |

`PropagationOptions.CovariancePropagation` propagates the state transition matrix and the covariance of a task; it needs
`RK78IntegratorOptions`, otherwise the task fails with a `NotSupportedException` in its result.

Key features: fault isolation (a failed task does not corrupt others), a `CancellationToken` that stops the running tasks too ([Cancellation](#cancellation)), an `IProgress<BatchProgress>` for tracking, duplicate `Spacecraft` detection, and the run guards of all its spacecraft taken at its start, all or none: a spacecraft that a run outside the batch holds throws `InvalidOperationException` before any task runs, not as the error of its task ([One Run at a Time per Spacecraft](../guides/thread-safety.md#one-run-at-a-time-per-spacecraft), #793). The token and the progress are parameters, `Propagate(tasks, options, cancellationToken)` and `Propagate(tasks, progress, options, cancellationToken)`; `BatchOptions` holds the parallelism alone, and `PropagateAsync` is removed (11.0.0, R28 of #668). `Propagate(tasks, null)` is ambiguous between the two overloads (CS0121): write `Propagate(tasks, options: null)`.

Each maneuver draws on a fuel tank of the spacecraft of its task, and a tank belongs to one spacecraft
(`Spacecraft.AddFuelTank` rejects a tank held by another): distinct spacecraft imply distinct maneuvers and engines. A
task whose maneuver draws on another spacecraft's tank, or on a tank of none, fails before it runs with an
`InvalidOperationException` in its result (#676, #586; before, it burnt the other spacecraft's fuel and wrote its
records, or threw `NullReferenceException` at the burn).

## MonteCarloPropagator

`MonteCarloPropagator` runs dispersion analysis by sampling initial state covariance, propagating each perturbed state via `BatchPropagator`, and aggregating per-epoch statistics.

### MonteCarloConfiguration

| Property | Type | Description |
|----------|------|-------------|
| `RunCount` | `int` | Number of runs (minimum 2) |
| `Seed` | `int` | Random seed for reproducibility |
| `TemplateSpacecraft` | `Spacecraft` | Nominal spacecraft with 6x6 covariance. Each run propagates a spacecraft of its physical model ([The spacecraft of a run](#the-spacecraft-of-a-run)), without tanks or engines, so a template with a maneuver plan throws `ArgumentException` (`config`) (decision 41 of #668) |
| `Window` | `Window` | Propagation time window |
| `StatisticsStep` | `TimeSpan` | Required: the step of the statistics, taken at `Window.Sample(StatisticsStep, includeEnd: true)`, each run read by its solution (`GetStateVector`), at the instants of the output states of 11.x to the tick (uniform in TT about the Earth, so a window in TT gives that grid, read at its exact ticks, 0.4 mm at most from the former TDB labels in LEO); zero or less throws `ArgumentOutOfRangeException` (`config`) from `MonteCarloPropagator.Propagate` (#955) |
| `Propagation` | `PropagationOptions` | The settings of every run ([Propagation Options](#propagation-options)); null for `PropagationOptions.Default`. The runs share their bodies, a geopotential included (11.0.0: `CelestialBodiesFactory`, `DeltaT`, `IncludeAtmosphericDrag`, `IncludeSolarRadiationPressure` and `IntegratorFactory` removed, R07 of #668) |
| `BaseNaifId` | `int` | Base NAIF ID (default -100000) |
| `BatchOptions` | `BatchOptions` | The parallelism of the runs; null for `BatchOptions.Default` (the token and the progress are parameters of `MonteCarloPropagator.Propagate` since 11.0.0) |

### The spacecraft of a run

Each run propagates a spacecraft of the template's physical model from its sampled state, NAIF id `BaseNaifId − i`
([#795](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/795)): what the dynamics of a run
read, and what identifies the spacecraft, as the trial spacecraft of the avoidance options of the conjunction analysis.

| Carried | How |
|---------|-----|
| Mass | The template's total mass at the start of its own propagation, which refuels its tanks: the dry mass, the initial quantity of each tank, the payloads and the child's total mass, as the run's dry mass. Without a plan nothing burns, so drag and solar radiation pressure act on the mass they act on when the template itself is propagated |
| Area, drag and radiation coefficients | The template's, or the coefficients sampled for the run |
| Body axes, hard-body radius, COSPAR id | The template's |
| Clock | A clock of the template's resolution |
| Maximum operating mass | The template's, raised to the run's mass when below it (informational) |

The tanks, engines, payloads, instruments, child and plan are not carried: a run executes no maneuver, so they take no
part in its dynamics but through the mass. A run from the nominal state is the template propagated from that state with
the same settings, bit for bit under both integrators (`MonteCarloTemplateTests`). Before the fix of #795 a run took the
dry mass alone and the default axes, hard-body radius and COSPAR id: with drag, a template of 1000 kg dry and 1000 kg of
fuel ended 49.42 m from its own propagation after 3 h.

### MonteCarloResult

| Property | Type | Description |
|----------|------|-------------|
| `EpochStatistics` | `IReadOnlyList<EpochStatistics>` | Per-epoch statistical summary |
| `SuccessCount` | `int` | Runs completed successfully |
| `FailureCount` | `int` | Runs that failed |
| `TotalCount` | `int` | Total runs |
| `ElapsedTime` | `TimeSpan` | Wall-clock time |
| `Seed` | `int` | Seed used |

### EpochStatistics

| Property | Type | Description |
|----------|------|-------------|
| `Epoch` | `Time` | An epoch of the grid of `StatisticsStep` |
| `MeanPosition` | `Vector3` | Mean position (m, ICRF) |
| `MeanVelocity` | `Vector3` | Mean velocity (m/s, ICRF) |
| `SampleCovariance` | `Matrix` | 6x6 Bessel-corrected covariance |
| `StandardDeviation` | `StateComponents` | Per-component sigma |
| `Min` / `Max` | `StateComponents` | Per-component extremes |
| `RssPositionPercentiles` | `RssPercentiles` | P50, P95, P99 position (m) |
| `RssVelocityPercentiles` | `RssPercentiles` | P50, P95, P99 velocity (m/s) |

Sampling uses Cholesky decomposition with Box-Muller random generation. A fixed seed guarantees identical samples.

### Example

```csharp
// Inputs: spacecraft (Spacecraft)
var config = new MonteCarloConfiguration
{
    StatisticsStep = TimeSpan.FromSeconds(60.0),
    RunCount = 100,
    Seed = 42,
    TemplateSpacecraft = spacecraft,
    Window = new Window(Time.J2000Tdb, Time.J2000Tdb.AddHours(2)),
    Propagation = new PropagationOptions
    {
        Integrator = new RK78IntegratorOptions
        {
            AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10, InitialStep = TimeSpan.FromSeconds(30.0)
        },
        ThirdBodies = new CelestialItem[] { Stars.SunBody, PlanetsAndMoons.MoonBody }
    }
};

var result = MonteCarloPropagator.Propagate(config);

Console.WriteLine($"Success: {result.SuccessCount}/{result.TotalCount}");
var last = result.EpochStatistics[^1];
Console.WriteLine($"Position 95th percentile RSS: {last.RssPositionPercentiles.P95:F1} m");
```

## A state inside the window

A state is often known at a date inside the period studied: a conjunction data message (CDM) gives it at the closest approach,
and both the days before and the days after matter. `PropagationOptions.CarryInitialState`, false by default, propagates it from
its own date, with every force, in one run ([#1119](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1119), 13.8.0,
design of [#1118](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1118)).

```csharp
// Inputs: state (StateVector)
// The object of an alert, whose state is dated of the closest approach, and an avoidance burn 12 hours before it
var spacecraft = new Spacecraft(-2003, "OBJECT", 450.0, state, sectionalArea: 4.0, dragCoefficient: 2.2);
var tank = spacecraft.AddFuelTank(new FuelTank("TANK", 50.0, 50.0));
var engine = spacecraft.AddEngine(new Engine("ENGINE", 220.0, 0.01, tank));
spacecraft.SetManeuvers(new DeltaVManeuver(state.Epoch.AddHours(-12.0), new Vector3(0.0, 0.1, 0.0), DeltaVAxes.Rtn, engine));

// A day before the state and a day after it, in one propagation
var window = new Window(state.Epoch.AddDays(-1.0), state.Epoch.AddDays(1.0));
var solution = spacecraft.Propagate(window, new PropagationOptions
{
    CarryInitialState = true,
    Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10 },
    ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody],
    Geopotential = GeopotentialModelParameters.Egm2008(20),
    AtmosphericDrag = true,
    SolarRadiationPressure = true
});
double moved = (solution.GetStateVector(state.Epoch).Position - state.Position).Magnitude();
Console.WriteLine($"{moved:F0} m away from the state given, by the burn");
```

**How it works.** T is the date of the state. The run meets three cases, by the first maneuver of the plan:

| First maneuver of the plan | The past, back to the start of the window | The future, forwards to its end |
|----------------------------|-------------------------------------------|---------------------------------|
| None before T | From T | From T |
| Before T, with a date (`DeltaVManeuver`) or a minimum epoch | From that date | From that date, with the plan |
| Before T, with neither | None: the state is carried back to the start of the window | From the start of the window, with the plan |

When the two parts do not start from T, the state is first carried there without the plan. They start from one state, so they join
to the last bit, and the solution reads as any other over the whole window. Without a maneuver before T, it gives the state and the
covariance as given at T, bit for bit. A T before the window is carried forwards to its start, a T after its end back into it.
Without the option, the state is moved to the start of the window by [two-body motion](#the-date-of-the-initial-state), as before.

!!! warning "The state is that of the object without the maneuvers of the plan"
    As the state of a CDM, predicted before anyone decides a burn. A maneuver of the plan before T moves the object away from the
    state given. A maneuver that the object really made before T, and that is not in the plan, stays unknown: the past computed
    before it is then wrong, and nothing can tell.

**The covariance** is the one given, at T. `GetStateTransitionMatrix` and `GetParameterSensitivity` count from T, where the first is
the identity, over the whole window. An uncertain drag or reflectivity coefficient (`ConsiderParameters`) is counted once.

**The past** has the mass of a start of run, the tanks full, and no attitude before the first one of the plan. The spacecraft keeps
the solution as its trajectory, so its reads, its SPK and CK, its OPM and OEM, and the conjunction analysis read the past and the
future alike. Every path that takes the options takes this one: `Scenario.Simulate`, `BatchPropagator`, `MonteCarloPropagator`.

**What is refused**, before anything runs, and only when a part goes back in time:

| Case | Exception |
|------|-----------|
| A process noise in `CovariancePropagation`: going back would have to remove uncertainty | `ArgumentException` (`options`) |
| Another integrator than RK7(8) | `NotSupportedException` |

A TLE is not concerned: SGP4 gives its state at the start of the window.

**The time and the tolerance.** The run computes the window, plus the time between T and the first maneuver before it. A
[way back](#going-back-in-time) followed by a run forwards computes the past twice. Against GMAT R2026a, at the tolerance of 1e-10, the
position at T after a burn of 0.37 m/s made 12 hours before it is within 5.3 cm on four orbits
([Validation](../guides/validation.md#a-state-inside-the-window)).

## Going back in time

A propagation goes forwards from the state of the spacecraft. When the state known is dated later than the start needed, as
that of a conjunction data message (CDM), given at the closest approach, `Spacecraft.PropagateBackward(start, options,
cancellationToken)` carries it back to `start` with every force of the options, and its covariance with it
([#1110](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1110), 13.6.0). When the period studied holds the
date of the state, [`CarryInitialState`](#a-state-inside-the-window) gives the past and the future in one run instead.

```csharp
// Inputs: state (StateVector)
var options = new PropagationOptions
{
    Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 },
    ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody],
    Geopotential = GeopotentialModelParameters.Egm2008(20),
    AtmosphericDrag = true,
    SolarRadiationPressure = true
};

// The object of an alert, whose state is dated of the closest approach: a day earlier
var known = new Spacecraft(-2001, "OBJECT", 500.0, state, sectionalArea: 4.0, dragCoefficient: 2.2);
var start = state.Epoch.AddDays(-1.0);
var back = known.PropagateBackward(start, options);
var found = back.GetStateVector(start);   // with its covariance when the state has one

// Then forwards from the state found, over a week
var spacecraft = new Spacecraft(-2002, "OBJECT FROM START", 500.0, found, sectionalArea: 4.0, dragCoefficient: 2.2);
var solution = spacecraft.Propagate(new Window(start, start.AddDays(7.0)), options);
Console.WriteLine($"{(solution.GetStateVector(state.Epoch).Position - state.Position).Magnitude():F3} m from the state given");
```

The solution is over [`start`, epoch of the state] and reads as any other, in the order of time: `GetStateVector`, `Sample`,
`GetCovariance`. At the epoch of the state it gives that state, bit for bit. `GetStateTransitionMatrix` and
`GetParameterSensitivity` count from the epoch of the state, where the first is the identity.

**The spacecraft does not change**: its trajectory, its attitude, its tanks and its plan stay, and no kernel, message or
conjunction analysis reads the way back; `ConjunctionAssessment` refuses its solution (`ArgumentException`). It only
prepares a start: build the spacecraft of the run forwards from the state found, as above.

!!! warning "A maneuver before the state"
    The way back supposes that the object made no maneuver between `start` and the epoch of its state. Nothing in a state
    says whether it did. The mass is constant, that of a start of run, the tanks full.

**What is refused**, before anything runs:

| Case | Exception |
|------|-----------|
| `start` at the epoch of the state or after it | `ArgumentException` (`start`) |
| A plan of maneuvers, attitudes included: a burn is decided from the state before it, the one sought | `InvalidOperationException` |
| A process noise in `CovariancePropagation`: it adds uncertainty as time passes, and going back would have to remove some | `ArgumentException` (`options`) |
| Another integrator than RK7(8) | `NotSupportedException` |
| What `Propagate` refuses (mean elements, a rotating frame, a central body without a GM, a mass of 0 with drag, a run in progress on the spacecraft, a kernel-backed spacecraft) | As `Propagate` |

Consider parameters are accepted, and the covariance found holds their part. Going forwards again with the same ones counts
their uncertainty twice.

**Accuracy.** The way back is as accurate as the way forwards. Against GMAT R2026a, over 7 days with EGM2008 10×10, the Moon,
the Sun, solar radiation pressure and NRLMSISE-00 drag:

| Orbit | 7 days back | 7 days forwards |
|-------|-------------|-----------------|
| LEO, 420 km | 0.66 m | 0.62 m |
| Sun-synchronous, 700 km | 0.08 m | 0.07 m |
| GEO | 0.03 m | 0.15 m |
| Eccentric (e = 0.72) | 0.11 m | 0.05 m |

Another independent reference tool agrees within 10 cm without drag; [Validation](../guides/validation.md#the-propagation-back-in-time) gives its
figures, with drag too.

**The tolerance.** Back then forwards over the same 7 days, the error of the integrator adds in both directions. In LEO the
last state is about 100 m from the first at the default tolerance of 1e-9, 10 m at 1e-10 and under 1 m at 1e-11: take 1e-11
for a round trip. The time of a run is that of a run forwards of the same length.

## Cancellation

The methods that run take a `CancellationToken` as their last parameter (R28 of #668, decision 4 of lot L4, decided by
S. Guillet, 2026-11-22): `Spacecraft.Propagate(window, options, cancellationToken)`,
`Spacecraft.PropagateBackward(start, options, cancellationToken)`,
`Scenario.Simulate(options, cancellationToken)`, `IPropagator.Propagate(cancellationToken)` (`CentralBodyPropagator`
and `TlePropagator`), `BatchPropagator.Propagate(…, cancellationToken)` and
`MonteCarloPropagator.Propagate(config, [progress,] cancellationToken)`; the conjunction analysis too, since 14.0.0
([Stop an analysis](conjunction-assessment.md#stop-an-analysis)). No constructor, record or property holds a
token. The work is synchronous: the asynchronous members over it (`Spacecraft.PropagateAsync`, `Star.PropagateAsync`,
`Scenario.SimulateAsync`, `BatchPropagator.PropagateAsync`, `MonteCarloPropagator.PropagateAsync`) are removed in
11.0.0, and a caller that wants a task runs the call in one.

```csharp
// Inputs: spacecraft (Spacecraft), window (Window)
using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
try
{
    var solution = spacecraft.Propagate(window, PropagationOptions.Default, cts.Token);
}
catch (OperationCanceledException)
{
    // Not propagated: no stored state, and the next Propagate re-arms the spacecraft
}

// A task of the synchronous call, cancelled with the token
var task = Task.Run(() => spacecraft.Propagate(window, cancellationToken: cts.Token), cts.Token);
```

Where the token is read:

| Path | Read |
|------|------|
| `Spacecraft.Propagate`, `CentralBodyPropagator.Propagate` | Once the checks pass, before the spacecraft is re-armed; before each segment; by `VVIntegrator` and `RK78Integrator` at each accepted step, never between the rejections of a step (at most 101). Not after the last segment, so the solution published to the spacecraft, with its attitude timeline, is written as one block |
| `Spacecraft.PropagateBackward` | Once the checks pass, then at each accepted step; a stopped run changes nothing on the spacecraft |
| An `IIntegrator` implemented outside the library | Between its segments only (the interface does not change) |
| `TlePropagator.Propagate` | Before the first sample and at each sample; a stopped run changes nothing on the spacecraft |
| `Scenario.Simulate` | Once the settings are checked, before anything changes; before each star and each spacecraft; inside each propagation |
| `BatchPropagator.Propagate`, `MonteCarloPropagator.Propagate` | Before anything runs; before each task; inside each running propagation (before 11.0.0 the token of `BatchOptions` was read before each task only, and a running task ran to its end) |

A token already cancelled throws before anything changes. A `Propagate` on a `PropagatorBase` instance (a
`CentralBodyPropagator`) that is already running waits for the lock of the instance, held for the whole run (decision
28 of lot L4 of #668, decided by S. Guillet, 2026-11-22), and reads its token only once it holds it: a token cancelled
while it waits stops it then, before anything changes, and not while it waits. A `TlePropagator` has no instance lock:
a second `Propagate` on a running one is refused by the run guard below, and does not wait. The run guard of the spacecraft comes before the token (#793, step 3 of #850): a run
refused because a run of another instance or path holds its spacecraft throws `InvalidOperationException`, even with
a token already cancelled (the argument checks of the propagator's constructor, which `Spacecraft.Propagate` builds
first, come before it) ([One Run at a Time per Spacecraft](../guides/thread-safety.md#one-run-at-a-time-per-spacecraft)). Every path throws `OperationCanceledException` carrying the caller's token: a batch and a Monte Carlo campaign throw one, never an `AggregateException`. The bound is one step: a
propagation stopped inside a step makes only the force evaluations left in it (measured: 2 to 4 for RK7(8) about the
Earth, 8 in SSB mode, none for Velocity-Verlet, whose one evaluation per step is the one in progress, the same on
Linux x64, Windows x64 and macOS arm64 in the CI of #789, run 45145382114; `CancellationTests`).

What a stopped run leaves (C2 of lot L4), and, since step 3 of #850, a run that throws after its re-arm (O2, decided
by S. Guillet, 2026-11-30, which extends C2 and decision 44 of #668 to a thrown run: before, a thrown run kept the
attitudes it had scheduled past the point it reached). For a thrown run the point reached is the same as for a stop,
the end of the last step accepted inside a segment, the base of the segment for an `IIntegrator` outside the library,
the event of an impulse whose execution throws, and the end of the propagation for a run that throws after its segment
loop (while it publishes its solution), where every attitude it scheduled counts:

- the spacecraft it stopped in holds no trajectory and no attitude (the tables and attitudes added by hand to a
  spacecraft never propagated, `AddPropagatedStates` and `AddStateOrientationToIcrf`, included), is not `IsPropagated`,
  and keeps nothing
  for the conjunction analysis; a TLE spacecraft reads SGP4 again, any other its initial orbit;
- its fuel, `ExecutedManeuvers` and standby chain are advanced up to the stop: an impulse executed before it has burnt
  its fuel, and `ExecutedManeuvers` lists the maneuvers executed up to the stop (decision 58 of #668). An attitude
  counts as executed once the run has reached its activation
  ([#794](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/794), decision 44 of #668, step 3 of
  #850, decided by S. Guillet, 2026-11-30): the run schedules the attitudes up to the next impulse at its start and at
  each impulse, and a stopped run withdraws those whose activation lies past the point it reached, each out of
  `ExecutedManeuvers`, back in standby, without the `ThrustWindow` and `ManeuverWindow` of the run, and the gate it
  raised on the next maneuver lowered again (before, a `NadirAttitude` at 3600 s was listed after a stop near 300 s,
  with its windows set and the chain advanced past it). The point reached, in seconds of the time argument, is the end
  of the last step `VVIntegrator` or `RK78Integrator` accepted, since they read the token right after a step is
  accepted (an attitude inside that step counts as reached), the base of the segment for an `IIntegrator` outside the
  library, which the propagator stops between its segments, and the event of an impulse being handled; an activation
  within one tick (`EpochTick`, 1e-7 s) past it counts, the slack of the end of the chain. A reader of
  `ExecutedManeuvers` on another thread during the run sees an attitude from the moment the run schedules it, and a
  stopped run withdraws it; a stopped run returns no solution, so no `ExecutedManeuver` record lists it, and a completed
  run reaches every attitude it schedules; the next propagation re-arms the spacecraft, on every path, and runs as for
  a spacecraft never propagated, a next run of the same propagator instance included (#782);
- in `Scenario.Simulate` and a batch, the stars and spacecraft completed before the stop are complete, the later ones
  untouched; `IsSimulated` stays false, and no summary or result is returned.

A stopped `TlePropagator` run changes nothing and leaves the spacecraft as it was, its trajectory, attitude
and `IsPropagated` those it had before the run: it computes every sample before it re-arms the spacecraft (decision 19 of lot L4, decided by S. Guillet, 2026-11-22, the exception to C2 then, the rule since
decision 38 of #668, decided by S. Guillet, 2026-11-23; `CancellationTests` and `RunIndependenceTests`, a stop in the
middle of a run).

The propagators hold no resource: `IPropagator`, `PropagatorBase` and `TlePropagator` no longer implement
`IDisposable` (their `Dispose` was empty, or cleared two fields), so `using var propagator = new CentralBodyPropagator(…)`
does not compile (CS1674) and becomes `var propagator = …` (a binary break: a compiled caller is rebuilt).

## See Also

- [Integrators](integrators.md)
- [Force Models](force-models.md)
- [Conjunction Assessment](conjunction-assessment.md)
