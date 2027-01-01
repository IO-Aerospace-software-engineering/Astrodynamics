# Impulse Maneuvers

Impulse maneuvers model instantaneous delta-V burns triggered by g-function zero-crossings during propagation. Each maneuver defines its own event function and firing condition.

## ImpulseManeuver (Abstract)

| Member | Description |
|--------|-------------|
| `ComputeEventValue(StateVector)` | Scalar g-function evaluated at the current state; pure on every library maneuver (decision 50 of #668: before 11.0.0 a call locked the node of a `PlaneAlignmentManeuver` and wrote the intersection of an `ApsidalAlignmentManeuver`, #802), the node locked by the detector of a run |
| `ComputeDeltaV(StateVector)` | The delta-V of the impulse at the state, in the frame of the state, without executing it: the state is taken about the centre of the maneuver, as the execution takes it (about its own observer for a maneuver without one), so at one state, whatever its observer (an SSB-mode solution's states are about the Sun), it is the delta-V of the execution; pure, it touches no tank, chain, window, gate or node lock, so it is the same before and after a run; at the state of its event in a run, the delta-V the run applies (decision 50 of #668, decided by S. Guillet, 2026-11-23; before, the preview was the execution, internal `TryExecute` since then, which burnt the fuel and moved the chain of a finished run, #802). A `PlaneAlignmentManeuver` takes the node of the rule of its g-function at the state; the fuel of a delta-V is `Tsiolkovsky.DeltaM` |
| `EventCrossingDirection` | `CrossingDirection` that triggers the burn |
| `CheckPreconditions(StateVector)` | Optional additional constraints (returns `true` to allow firing). When it returns `false`, the occurrence is skipped and the maneuver waits for its next crossing; if none satisfies it within the window, the maneuver is not executed (`ThrustWindow` stays null) |
| `DeltaV` | Burn delta-V vector, in the inertial frame of the propagated state (ICRF for a TLE or an osculating TEME start): the last run's value (below); `ToOpmManeuverParameters()` names this frame as its `MAN_REF_FRAME` by default (#763), the axes of the ICRF by their centre: `GCRF` about the Earth, `ICRF` about another body ([the maneuvers of a propagation](opm.md#the-maneuvers-of-a-propagation)) |
| `ThrustWindow` | Window of the equivalent finite burn (see below) |
| `ManeuverWindow` | Thrust window extended by the maneuver hold duration (zero or more: a negative hold throws `ArgumentOutOfRangeException`, `holdDuration`, since 11.0.0, R11 of #668) |
| `Engine` | The engine of the impulse: the one it was given, null for one the run infers, until a run writes the engine it used right after its re-arm (the given one, else the only engine of the spacecraft); the next re-arm restores the given value ([The engine and the centre](#the-engine-and-the-centre); on `Maneuver` before lot L5b, decisions 48 and 93 of #668) |
| `ManeuverCenter` | The centre of the impulse, by the same rule: the given one, else the observer of the initial orbit when it is a celestial body other than a star; required in SSB mode |
| `ExecutionError` | Optional execution error by the model of Gates (`ManeuverExecutionError`), set with an object initializer; added to the velocity covariance at the burn when the propagation propagates the covariance, ignored otherwise. See [Covariance Propagation](covariance-propagation.md#execution-error-of-an-impulsive-maneuver) |

`ManeuverExecutionError` takes its four standard deviations by name, so that two of different units cannot be swapped:
`new ManeuverExecutionError { ResolutionSigma = 0.01, PointingSigma = 0.001 }`. `ResolutionSigma` (σ_r), fixed magnitude
error, in m/s; `ShutoffSigma` (σ_s), magnitude error proportional to |ΔV|, dimensionless; `AutopilotSigma` (σ_a), fixed
pointing error, in m/s on each axis perpendicular to ΔV; `PointingSigma` (σ_p), pointing error proportional to |ΔV|, in
rad on each axis. Each finite and non-negative, zero when left out. A ΔV of
exactly zero adds no error; any non-zero ΔV takes the whole model, the fixed terms included. The trajectory follows the
commanded ΔV (open loop).

### The frame of a target orbit

`PlaneAlignmentManeuver`, `ApsidalAlignmentManeuver` and the target-orbit `PhasingManeuver` compare their target with
the integrated state, so the target is given in the frame the spacecraft is propagated in: the frame of its initial
orbit, or ICRF for a spacecraft whose initial orbit is a TLE or an osculating TEME state, which is propagated in ICRF
([Propagation Frame](propagators.md#propagation-frame)). `Spacecraft.SetManeuvers` checks every target of the plan
against that frame, `ArgumentException` (parameter `maneuvers`) for one in another frame (decision 46 of #668). The
propagation checks every target of the chain, leading and chained, when it is built, on every spacecraft and every path (`Spacecraft.Propagate`, `Scenario.Simulate`,
`BatchPropagator`, the constructors and the avoidance propagations of the conjunction analysis; `MonteCarloPropagator`
refuses a template with a plan, decision 41 of #668): a target in another frame throws `ArgumentException` (parameter
`spacecraft`) naming the maneuver, the two frames and the fix, `targetOrbit.ToFrame(Frame.ICRF)` for ICRF, before it
changes anything (the case of a spacecraft whose initial orbit's frame changed after `SetManeuvers`: the constructor
keeps its `ArgumentException`, the call receiving the faulty object, decision 94 of #668, decided by S. Guillet,
2026-11-23), and again when the propagator propagates (`PropagatorBase.Propagate`, which reads the chain of the
spacecraft again), against the frame it integrates in, the only check that throws `InvalidOperationException`, the
state of the spacecraft (#685; before 11.0.0 only a
TLE or TEME spacecraft was checked there, #675, and on another spacecraft the components of the target were read as if
they were in the integration frame: a plane change of 2° from an ECLIPJ2000 target on an ICRF spacecraft burned
2807 m/s for 263 m/s). The constructor of a maneuver checks no frame since lot L5b (decision 65 of #668, decided by
S. Guillet, 2026-11-23): the plan and the propagation are the one rule. Before, it compared the target, when the tank of
its engine was on a spacecraft, with the frame of that spacecraft's initial orbit or ICRF, a weaker rule that took a
TEME target on a TLE spacecraft the propagation then rejected. Frames are compared by name, as everywhere in the library, but for ICRF and GCRF, which the library gives the
same axes (`GcrfFrame`, the identity rotation): a GCRF target is taken on a spacecraft propagated in ICRF (a TLE or TEME
spacecraft included), and an ICRF target on one propagated in GCRF, by `SetManeuvers` and the propagation alike, the
components of the target being those the integration reads; the burn is bit for bit that of the relabelled target
(third review of #685; before, both were rejected, and the fix the message named, `targetOrbit.ToFrame(Frame.ICRF)`,
changed no number). Any other pair of frames is rejected, whatever their rotation.

## Thrust Window Convention

The burn is impulsive: the propagated state receives the whole delta-V at the event epoch `t`.
The library also reports the finite burn the impulse stands for, a burn of constant thrust F = Isp g0 q and fuel flow q.
Its duration `dt` follows from the rocket equation (engine ISP, fuel flow and total mass), and the impulse epoch is the
centroid of its acceleration, F / (m0 − q τ), which grows as the mass drops: the window is placed on
`[t - f dt, t + (1 - f) dt]` with

f = 1/x + 1/ln(1 − x) = 1/(1 − e^(−u)) − 1/u, x = Δm / m0 = 1 − e^(−u), u = Δv / (Isp g0),

x the mass fraction burned, m0 the mass before the burn
([#335](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/335), derived from
S. Guillet's remark of 2026-11-18 that the acceleration is stronger at the end of the burn than at its start, decided by
S. Guillet, 2026-11-18). f → 1/2 as x → 0 (1/2 + u/12 − u³/720 + …), 0.509 at x = 0.1, 0.557 at 0.5, 2/3 only at x ≈ 0.89, and f → 1 as x → 1. The impulse
at the centroid gives the burn's velocity change and, in a field-free space, its displacement after the burn: the
position after a burn of acceleration a(τ) gains ∫ (T − τ) a(τ) dτ = Δv (T − f dt) at T after its start, as from Δv at
f dt. `ManeuverWindow` runs from the start of the thrust window to the later of the end of the hold and the end of the
thrust window: `[t - f dt, t - f dt + max(hold, dt)]`.

The end of `ManeuverWindow` is the earliest epoch at which the next maneuver of the chain may fire, an attitude
included: an attitude chained after an impulse activates there (#539).

In a propagation about the Earth both windows, and the holds of the attitudes, count TT seconds from the time argument
of the event (#547), as the integration does (#501); about any other body, SSB mode included, TDB seconds, bit for bit
as before 11.0.0. The execution of an impulse, internal since 11.0.0 (decision 48 of #668), returns the state after the
impulse as a new state, its velocity plus ΔV, and leaves the state it is given unchanged (before 11.0.0 it added ΔV to
that state's velocity, #588). The attitude of the impulse, its front along ΔV, is in force over `[t - f dt, end of ManeuverWindow]`,
its start no earlier than the start of the propagation or the previous activation of the chain
([Attitudes](attitudes.md#the-attitude-timeline)).

Before 11.0.0 the window was `[t - 0.666 dt, t + 0.334 dt]`, two thirds of the burn before the impulse, a split
of no recorded derivation from the initial .NET implementation: the thrust window, `MAN_EPOCH_IGNITION` and the gate of
the next maneuver opened (0.666 − f) dt earlier, 1.6 s for a burn of 10 s at x = 0.1, 5.4 s for one of 50 s at x = 0.5.
The propagated state is unchanged, but where the gate binds a chained maneuver fires later.

## Minimum Epoch

`MinEpoch` is the earliest epoch at which the maneuver may fire (#569). The maneuver fires at the first crossing of
its g-function in its direction at or after the minimum epoch, searched from the integrated state there, as GMAT's
`Propagate` to the epoch followed by a `Propagate` to the apsis does:

- `VVIntegrator` and `RK78Integrator` evaluate the g-function at the minimum epoch, in the integration step that holds
  it: RK7(8) on the state of a shortened step from the start of that step (12 force evaluations, its first stage the
  acceleration the step stored, #956), Velocity-Verlet on the
  cubic Hermite of the step (none). RK7(8) then locates the crossing between the minimum epoch and the end of the step,
  and never labels it before the minimum epoch; Velocity-Verlet fires at the end of the step that holds it, as for any
  event.
- A crossing before the minimum epoch never counts. A user `ImpulseManeuver` whose g-function has no later crossing (a
  time-like g, `t − t*`) therefore never fires when its root precedes its minimum epoch.
- A g-function exactly zero at the minimum epoch is a crossing there when the sign that follows it is the target sign,
  a minimum epoch on a step end or equal to the start of the propagation included (an apsis given by Keplerian elements
  at the start, where r·v is 0.0): RK7(8) fires at the minimum epoch; Velocity-Verlet at the first step end whose sign is
  known after it, the next one when the minimum epoch is a step end. A g-function exactly zero at the start with the
  minimum epoch before it fires at the start the same way (GMAT's convention, #580; decided by S. Guillet, 2026-11-17):
  a minimum epoch at the start and one before it give the same burn.
- A g-function exactly zero at a step end after the minimum epoch is a crossing there (#580): a time-like user impulse
  whose root is a step end of Velocity-Verlet or of fixed-step RK7(8) fires at its root.
- `PlaneAlignmentManeuver` takes the node it moves toward from the state at its minimum epoch, or at the start of the
  segment when the minimum epoch is at or before it, never a node just passed: within 1e-6 |r| of a node it moves away
  from, it waits for the next node (#581; before 11.0.0 a start less than 1e-6 |r| past a node took that node, a period
  later).
- A chained impulse is gated by the end of the previous maneuver's window, the same way, in whichever step holds it:
  an impulse, or an attitude (#539). The last leading attitude gates the first impulse by the end of its hold, and an
  attitude chained after an impulse delays the next impulse by its hold from the end of the impulse's window. About the
  Earth the end of an impulse's window is counted in TT seconds and replaces, as the gate of the next maneuver, the TDB
  end the execution raised it to (#547).
- That gate belongs to the propagation that set it (#573). `MinEpoch` reports the later of the minimum epoch the
  maneuver was given (its constructor's, which lasts; before 11.0.0 `Spacecraft.SetStandbyManeuver(maneuver, minimumEpoch)`
  could raise it: a later minimum epoch is now a new maneuver in a new plan, decision 47 of #668) and that gate, which holds after the propagation with the windows of the maneuver; the next propagation, on every
  path (`Spacecraft.Propagate`, `Scenario.Simulate`, `BatchPropagator`, a `CentralBodyPropagator` built directly, #583), clears it before it runs. A spacecraft propagated again,
  from another state or over another window, so fires its maneuvers as a spacecraft never propagated would.
- With Velocity-Verlet, the decision follows its own trajectory, whose crossings lag the Keplerian epoch: with 10 s
  steps, up to 0.096 s at a node, 0.18 s at an apsis of the orbit after a Velocity-Verlet burn and 1.5 s at the
  intersection of an apsidal alignment (worsts 0.0953 s, 0.176 s and 1.44 s on Linux x64, Windows and macOS arm64). A
  minimum epoch within that lag of a crossing is decided on that trajectory.
- The maneuver detector's `Evaluate` (internal since decision 88 of #668; a custom `IIntegrator` given to the propagator reads it as an `IEventDetector`, within the run only: once the run ends it throws `InvalidOperationException` for the calls that start after the end, decision 95 of #668, a call in progress then completing, decision 98 of #668, and so it does once the detector has executed its impulse, decision 97 of #668; see [Event Detection](event-detection.md#the-maneuver-detector)) still returns +1 before the minimum epoch. A custom integrator that compares
  that value with the first g-value after the minimum epoch keeps the behaviour before 11.0.0: a false crossing at the
  minimum epoch for a positive-to-negative maneuver whose g is already negative there, and a missed negative-to-positive
  crossing in the step that holds it.

Before 11.0.0 the integrators compared that +1 with the first step end after the minimum epoch: a `PerigeeHeightManeuver`
gated where r·v < 0 fired at the minimum epoch, and an `ApogeeHeightManeuver` gated in the step of its perigee, before
it, fired one orbit later (#569).

## Constructors

Each impulse takes its target first, then the optional `engine`, `minEpoch`, `holdDuration` and `maneuverCenter`
(D1 rule 8 of #668, lot L5b, decided by S. Guillet, 2026-11-23), for instance `new ApogeeHeightManeuver(rGeo)` or
`new PerigeeHeightManeuver(rGeo, holdDuration: TimeSpan.FromMinutes(10))`. A null `engine` is the only engine of the
spacecraft and a null `maneuverCenter` the observer of its initial orbit, both inferred by the run
([The engine and the centre](#the-engine-and-the-centre)); `minEpoch` defaults to default(Time), no minimum, and
`holdDuration` to zero (every parameter after the target is optional). The target-orbit forms take no `maneuverCenter`: their centre is the observer of the target,
which must be a celestial item (`ArgumentException`, `targetOrbit`, for a site). `PhasingManeuver` takes no hold; both
its constructors throw `ArgumentOutOfRangeException` naming `revolutionNumber` for 0 revolutions, and the true-longitude
form naming `trueLongitude` for a longitude that is not finite
([#810](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/810), step 10 of #850; before, they
were accepted and the burn threw `ArgumentException` naming `seconds` inside the run, from the hold 0.9 N T₂ of an
infinite or NaN T₂).

```csharp-signature
ApogeeHeightManeuver(double apogeeRadius, Engine engine, Time minEpoch, TimeSpan holdDuration, CelestialItem maneuverCenter)
```

```csharp-signature
ApogeeHeightManeuver(OrbitalParameters targetOrbit, Engine engine, Time minEpoch, TimeSpan holdDuration)
```

```csharp-signature
PerigeeHeightManeuver(double perigeeRadius, Engine engine, Time minEpoch, TimeSpan holdDuration, CelestialItem maneuverCenter)
```

```csharp-signature
PerigeeHeightManeuver(OrbitalParameters targetOrbit, Engine engine, Time minEpoch, TimeSpan holdDuration)
```

```csharp-signature
CombinedManeuver(double perigeeRadius, double inclination, Engine engine, Time minEpoch, TimeSpan holdDuration, CelestialItem maneuverCenter)
```

```csharp-signature
PhasingManeuver(double trueLongitude, uint revolutionNumber, Engine engine, Time minEpoch, CelestialItem maneuverCenter)
```

```csharp-signature
PhasingManeuver(OrbitalParameters targetOrbit, uint revolutionNumber, Engine engine, Time minEpoch)
```

```csharp-signature
PlaneAlignmentManeuver(OrbitalParameters targetOrbit, Engine engine, Time minEpoch, TimeSpan holdDuration)
```

```csharp-signature
ApsidalAlignmentManeuver(OrbitalParameters targetOrbit, Engine engine, Time minEpoch, TimeSpan holdDuration)
```

```csharp-signature
DeltaVManeuver(Time epoch, Vector3 deltaV, DeltaVAxes axes, Engine engine, TimeSpan holdDuration, CelestialItem maneuverCenter)
```

`DeltaVManeuver` takes its date in place of a minimum epoch. A `deltaV` with a component that is not finite, and the axes
`DeltaVAxes.Other`, which the library does not turn, throw `ArgumentException` naming the parameter.

Radii are checked (decision 68 of #668, decided by S. Guillet, 2026-11-23): a radius of 0 or less, or not finite, throws
`ArgumentOutOfRangeException` naming it (`apogeeRadius`, `perigeeRadius`), its message "a radius from the centre ...;
for a height h pass R + h"; an apogee radius below the equatorial radius of a celestial body centre throws
`ArgumentException` in the constructor for a given centre (the target-orbit form included, naming `targetOrbit`; the
radius of a deferred body such as `PlanetsAndMoons.EarthBody` is read there) and `InvalidOperationException` from the
propagator constructor and `Propagate` for a centre the run infers. A perigee inside the body stays legal (a deorbit).
`CombinedManeuver` checks its inclination in [0, π] (`ArgumentOutOfRangeException`, `inclination`). Before 11.0.0 the
radii were accepted, and 1000e3 m, an altitude given for a radius, put the apogee 5378 km under the surface.

## Concrete Maneuvers

### The radius of a burn at an apsis

`ApogeeHeightManeuver`, `PerigeeHeightManeuver`, `PhasingManeuver` and `CombinedManeuver` fire where r . v crosses zero, at
an apsis of the osculating orbit, and burn at the radius of the state there
([#1054](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1054), approved by S. Guillet,
2026-12-23, for the first two; the other two made the same assumption).

The crossing direction gives the apsis on an unperturbed orbit: r . v goes from negative to positive at the perigee, from
positive to negative at the apogee. On a nearly circular orbit perturbed by J2 it does not: the osculating apsides turn
faster than the spacecraft, and r . v crosses zero in the direction of the perigee at the osculating apogee too, and the
other way round. The maneuver fires there all the same, and since r . v = 0 the radius of the state is that of the apsis it
is at, whichever it is: the opposite apsis is then the target. "Perigee" and "apogee" below and in the
[g-function table](event-detection.md#maneuver-g-functions) name the apsis of an orbit whose eccentricity is well above
the one J2 gives it, about 1e-3 in low Earth orbit.

Before 13.1.0 the radius was that of the expected osculating apsis, a(1 − e) or a(1 + e). Over orbits of a = 6928 km, e
from 1e-4 to 5e-3 and i of 51.6° and 98°, with EGM2008 to degree 10, the largest error after the burn, and the largest
change of the ΔV vector (the burn can change sign):

| Maneuver | Burns | Error | Before 13.1.0 | Since | ΔV moved by |
|----------|-------|-------|---------------|-------|-------------|
| `ApogeeHeightManeuver`, +200 km | 768 | the apogee radius | 93 km | 8e-9 m | 24 m/s |
| `PerigeeHeightManeuver`, −200 km | 768 | the perigee radius | 42 km | 7e-9 m | 12 m/s |
| `CombinedManeuver`, −200 km, same inclination | 311 | the perigee radius | 209 km | 7e-7 m | 234 m/s |
| `PhasingManeuver`, two revolutions | 24 | the distance to the target at the rendezvous, two-body motion | 105 km | 8e-4 m | 3 m/s (768 burns) |

With a plane change, the perigee of `CombinedManeuver` was still missed away from the node, by up to 0.5 m for 0.5° and 3 km
for 5° over other orbits of this family; since 13.2.0 it is the target ([CombinedManeuver](#combinedmaneuver)).

Where the burn was at the expected apsis, the change is that of rounding with RK7(8): 1e-11 m/s on the ΔV, 2e-7 m/s for
`CombinedManeuver`, which read the mean anomaly. Velocity-Verlet fires at the end of the step that holds the crossing, not
exactly at the apsis, so its burns move there too: by 1.8 mm/s for an apogee raised from an orbit of e = 0.48 at a step of
1 s, whose apogee is then 0.5 m from its target instead of 5.2 m, and for `CombinedManeuver` on an orbit of e = 0.1 by
0.03 m/s at 1 s and 0.5 m/s at 10 s, its ΔV then that of `PerigeeHeightManeuver` and nearer the burn of RK7(8). The
flight-path angle at the burn is kept: the velocity stays along the motion, in the new plane for `CombinedManeuver`.

The state given to `ComputeDeltaV` is the state at the impulse, r . v = 0 for these four maneuvers. A preview at another
state takes the radius of that state too, where it took the osculating apsis before: `PhasingManeuver` gave the ΔV of the
perigee whatever the state. Read the state at the burn first (`ExecutedManeuver.Epoch`, or the orbit at its apsis). A
`PhasingManeuver` for which no phasing orbit exists at the radius of the state throws `InvalidOperationException`.

A target on the other side of the burn is not refused, before as since: the burn is at an apsis, and the target radius is
always the other one. An apogee asked below the radius of the burn becomes the perigee of the orbit, whose apogee is the
radius of the burn, and a perigee asked above it becomes the apogee. Compare the target with the radius of the burn
(`ExecutedManeuver.Epoch` read in the solution) when the direction matters.

### ApogeeHeightManeuver

Moves the apogee, up or down, to `TargetApogeeRadius` (`TargetApogee` before 11.0.0), a radius in metres from the
centre of `ManeuverCenter` (not an altitude: R + h for an altitude h), at or above its equatorial radius. Fires at perigee (r . v crosses zero from
negative to positive), and burns at the [radius of the state](#the-radius-of-a-burn-at-an-apsis).

### PerigeeHeightManeuver

Moves the perigee, up or down, to `TargetPerigeeRadius` (`TargetPerigeeHeight` before 11.0.0), a radius in metres from
the centre of `ManeuverCenter` (not an altitude). Fires at apogee (r . v crosses zero from positive to negative), and burns
at the [radius of the state](#the-radius-of-a-burn-at-an-apsis).

### PhasingManeuver

Adjusts orbital period for phasing. Fires at perigee (r . v, negative to positive); at the osculating
[apogee of a nearly circular orbit](#the-radius-of-a-burn-at-an-apsis), "perigee" and r_p below read "apogee" and r_a, and
λ_sc(burn) is Ω + ω + π.

The burn, along the velocity, puts the spacecraft on a phasing orbit after `RevolutionNumber` (N) revolutions of which
it is back at the perigee together with its target, in two-body motion: N periods of the phasing orbit are the time the target takes, on its own
orbit, to come back to the direction of the burn. The target is Δθ ahead of that direction at the burn, in (−π, π], negative
for a target behind: ahead or behind is decided by the angle, half a turn, not by half of the period of the target. It comes back after N − 1 turns and the rest of one when it is ahead, after its way to the burn and N turns
when it is behind: N T₂ = N T_target − t(Δθ), t(Δθ) the time the target takes from the direction of the burn to Δθ ahead of it by
Kepler's equation (negative for a target behind; the form of #484 for 0.5 ≤ e < 1, (1 − e) E + e (E − sin E), which does not
cancel near the perigee at e → 1, #756). The phasing orbit has the semi-major axis a₂ = (√μ T₂ / 2π)^(2/3), and
ΔV = h₂ / r_p − h / r_p at the perigee, h the angular momentum of the spacecraft before the burn. The hold is set to 0.9 N T₂ by the run that executes the burn, the last run's value: 0 before the burn and
after the re-arm of the next run; the constructors take no hold (decision 51 of #668, decided by S. Guillet, 2026-11-23:
before 11.0.0 they took one that the burn replaced, and the computed hold was left for good, #784). Two constructors set
the target:

| Constructor | Target | Δθ | T_target |
|-------------|--------|----|----------|
| `PhasingManeuver(targetOrbit, revolutionNumber, engine, minEpoch)` | the object on `targetOrbit`, about the maneuver center (its observer) in the frame of the spacecraft; its orbit closed (`InvalidOperationException` at the burn otherwise) | the angle from the burn to the target about the angular momentum of the target, at the burn | the target orbit's |
| `PhasingManeuver(trueLongitude, revolutionNumber, engine, minEpoch, maneuverCenter)` | a virtual target on the spacecraft's current orbit (#588) | `trueLongitude` − λ_sc(burn), in radians, about the maneuver centre in the frame of the spacecraft's state | the current orbit's |

With a true longitude, Δθ = λ − λ_sc(burn), and for a burn at the perigee λ_sc(burn) is the longitude of the
perigee Ω + ω: λ − (Ω + ω) is the phase of the target ahead of the spacecraft along its orbit, taken modulo 2π. For
instance, with a perigee longitude of 80°, 110° asks to catch up a target 30° ahead, 50° to let a target 30° behind
catch up. `TargetTrueLongitude` holds the value given, NaN for the target-orbit constructor. Before 11.0.0 the
true-longitude constructor threw `NullReferenceException` at its burn (#588). A true longitude is counted from the node, which
an orbit at i = 180° does not define: give a target orbit there.

**What the maneuver reaches.** The burn is along the velocity: it sets the time of the return, neither the radius nor the plane
of the rendezvous. At the end of the N revolutions a target of another size is in the direction of the spacecraft, at its own
radius, and a target in another plane at its distance from the plane of the spacecraft: align the planes and the apsides first.

**Give the target near the burn.** The target moves from the epoch of its orbit in two-body motion, and so do both during the N
revolutions. With EGM2008 to degree 10 and RK7(8), a target propagated from its orbit is off its two-body motion by:

| Orbit of the target | After 10 min | After 1 h | After 6 h | After a day |
|---------------------|--------------|-----------|-----------|-------------|
| a = 6928 km, e ≤ 1e-3: median, worst | 1.9 km, 3.2 km | 50 km, 99 km | 237 km, 530 km | 975 km, 2030 km |
| Geosynchronous, e = 0: median, worst | | 0.05 km, 0.09 km | | 11 km, 22 km |

and the distance of the spacecraft to the target at the rendezvous, both propagated with that field, over 1152 burns toward
targets whose osculating orbit has the size, the eccentricity and the plane of the spacecraft's:

| Orbits, target at the start of the run | 13.1.0: median, worst | Since | Since, target given at the burn |
|----------------------------------------|-----------------------|-------|---------------------------------|
| a = 6928 km, e ≤ 0.01 (384 burns) | 92 km, 719 km | 61 km, 504 km | 13 km, 454 km |
| Perigee of 6928 km, e = 0.1 (96) | 103 km, 1080 km | 72 km, 658 km | 18 km, 604 km |
| Perigee of 6928 km, e = 0.5 (96) | 520 km, 3830 km | 615 km, 2200 km | 206 km, 2330 km |
| Geosynchronous, e ≤ 0.01 (384) | 15 km, 118 km | 11 km, 83 km | 2.0 km, 73 km |
| Perigee of 42 164 km, e = 0.1 (96) | 16 km, 177 km | 12 km, 109 km | 2.9 km, 98 km |
| Perigee of 42 164 km, e = 0.5 (96) | 85 km, 653 km | 99 km, 363 km | 35 km, 385 km |

**A first estimate, not a precise rendezvous.** The maneuver is a two-body rendezvous (decided by S. Guillet, 2026-12-23), tens
of kilometres off in low orbit with J2. In case 019 of the conformance suite (a = 7000 km, a target 10° ahead, three
revolutions, spacecraft and target both propagated in the field) the spacecraft ends 47 km from its target when the orbit of the target is
known at the burn, and about 350 km when it is given at the start of the run, half an hour before the burn. So give the target
near the burn, and for a precise rendezvous correct a [`DeltaVManeuver`](#deltavmaneuver) on propagations of the two.

What remains with the target given at the burn is the osculating period, which is not the mean one under J2, for the spacecraft and
the target alike. In the table 685 of the 1152 burns end nearer the target than in 13.1.0, 948 with the target given at the burn; one
burn along the velocity could come within 0.5 km (median) of these targets in low orbit, but its ΔV is found by propagating
both, which the maneuver does not do.

Before 13.2.0 the maneuver took the time of the return from the orbit of the spacecraft and the speed before the burn from that of the target
([#1077](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1077)): exact only for a target on the orbit of the
spacecraft, it missed a target whose semi-major axis is 10 km larger, in two-body motion, by up to 530 km for e ≤ 0.01, 640 km at
e = 0.1 and 1800 km at e = 0.5 (N from 1 to 3).

### CombinedManeuver

Combined plane and perigee change: the perigee moves, up or down, to `TargetPerigeeRadius` (`TargetPerigeeHeight`
before 11.0.0), a radius in metres from the centre of the maneuver centre (not an altitude), and the inclination to
`TargetInclination`, in [0, π]. Fires at apogee (r . v,
positive to negative), at the [radius of the state](#the-radius-of-a-burn-at-an-apsis), with an additional precondition:
the apogee within 25.8° of a node (the cosine of the angle above 0.9), ascending or descending, or an orbit within 1e-4 rad
(0.006°) of the equator of the propagation frame at the apogee, prograde or retrograde, which every point is a node of. The
Earth's equator of date is inclined by 0.14° on that of ICRF in 2025, so an orbit in it has a node, and the 25.8° rule applies; an
orbit started at i = 0 in ICRF leaves the threshold after a few revolutions in low Earth orbit. An apogee that does not meet it is
skipped and the next one awaited; the maneuver is not executed when none does before the end of the window.

**The burn** gives the speed of the orbit whose apsides are the radius of the state and `TargetPerigeeRadius`, and turns the
velocity about the radius to `TargetInclination`, its flight-path angle kept. The perigee is the target whatever the
latitude φ of the burn. The inclination is the target wherever a plane of that inclination passes through the
spacecraft, |φ| ≤ i ≤ π − |φ|. Out of that range, reached with a burn away from the node and a target near the equator, the burn
is due east (west for a target above 90°) and the inclination is the closest one, |φ| or π − |φ|: from 28.5° to 0°, an apogee
10° from the node leaves 4.8°. Compare the inclination after the burn (`ExecutedManeuver.Epoch` read in the solution) with
the target there, or give a minimum epoch at which the apogee is at the node.

**The node moves** when the burn is away from it, since the plane turns about the radius: by
asin(tan φ / tan i₁) − asin(tan φ / tan i₂) for a northbound burn, by the opposite for a southbound one, zero for a burn at the node.
An orbit in the equator of the frame gets its node where it burns: the ascending node there when it is exactly in the equator or
moves north at the burn, however little, the descending node when it moves south.

These three rules, the inclination and the perigee exact while the node moves, the closest inclination where the latitude does
not allow the target, and the burn of an equatorial orbit at its first apogee, are decided by S. Guillet, 2026-12-23.

Before 13.2.0 the node was kept, and the inclination and the perigee missed instead, in silence
([#1067](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1067)). Over 144 orbits of a = 6928 km, e from 1e-4 to
5e-3, at each of i = 51.6° and 98° (146 of the 288 burn), with EGM2008 to degree 10 and RK7(8), and over transfer orbits (GTO) of 5° and 28.5°:

| Change | Inclination missed, before | Since | Perigee missed, before | Since | Node moved, before | Since | Mean ΔV, before | Since |
|--------|------|-------|------|-------|------|-------|------|-------|
| 0.5° | 0.097° | 1e-14° | 0.51 m | 1e-8 m | 0.25° | 0.31° | 65.4 m/s | 68.2 m/s |
| ±5° | 0.97° | 1e-14° | 3.1 km | 1e-8 m | 2.65° | 3.35° | 647 m/s | 675 m/s |
| GTO, to 0°, 0.1°, 1° and 4° | 4.76° | 4.76° (the latitude), 1e-14° in reach | 870 km | 7e-8 m | | 72.6° | 1481 m/s (5°), 1803 m/s (28.5°) | 1481 m/s, 1813 m/s |

An equatorial orbit burned only when its apogee happened to lie within 25.8° of the x axis of the frame, which stood for its
undefined node, or of the node the perturbations gave it, sometimes hours later and with the perigee missed by kilometres; it now
burns at its first apogee. The firing epochs of the others are unchanged. With `VVIntegrator`,
which burns at the end of a step, the osculating perigee is off by 4 to 9 m in low Earth orbit at a step of 5 s and by 1.7 km on
the transfer orbits, the flight-path angle at the step end being kept.

### PlaneAlignmentManeuver

Changes orbital plane to match a target. Uses an adaptive crossing direction on the g-function r . h_target to fire at the nearest orbital node (ascending or descending). The detector of a run locks the node at its first evaluation (`IsAscendingNode`, `EventCrossingDirection`); the re-arm of the next run clears both, the direction back to `Any` (#784: before 11.0.0 the direction of the last run's node was left). `RelativeInclination`, and the `IntersectsP`/`IntersectsQ` of `ApsidalAlignmentManeuver`, side results of the execution that nothing read, are internal since 11.0.0 (decision 51 of #668); the last two are removed since 13.2.0 ([#1066](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1066)).

### ApsidalAlignmentManeuver

Puts the spacecraft on `TargetOrbit`, its line of apsides, its eccentricity and its semi-major axis, by one burn at the first
point where the spacecraft reaches that orbit. The target lies in the plane of the spacecraft's orbit; the maneuver is no
plane change.

**Where it burns.** The spacecraft is on the target orbit when d = |r| (1 + e · q̂) − p is zero (the focal equation of the
target): r is its position, q̂ the direction of r in the target plane, e and p the eccentricity vector and the parameter of the
target. The propagation searches the first zero of d after the [minimum epoch](#minimum-epoch), crossed from inside or from
outside, two crossings within one step included. A spacecraft already on the target orbit burns at the start of the search. The
velocity after the burn is that of the target orbit there. The public `ComputeEventValue` is d · ḋ, which goes from negative to
positive at each crossing and at each closest approach without a crossing; the run tells them apart.

**A target orbit that is not reached** leaves the maneuver in the plan, not executed, as an apsis never reached does: look
for it in `PropagationSolution.Maneuvers`. Two orbits that touch without crossing count as reached when the closest approach
is within 1e-8 of the radius, 7 cm in low Earth orbit. The closest approach is that of the integrated trajectory: with
`VVIntegrator` at a thousandth of the period the periapsis is too high by 4e-7 to 1e-4 of the radius, so a target that touches
the orbit there from the inside is not reached, and one that touches it from the outside is, its semi-major axis off by up to
0.4 km about the Moon; use `RK78Integrator` for tangent orbits.

**Precision.** `RK78Integrator` burns on the target orbit: over 880 orbits of the Earth with EGM2008 to degree 10, of the
Moon and of Mars, of eccentricities from 0 to 0.8, the semi-major axis is that of the target within 1.3e-4 m and the
eccentricity vector, times a, within 0.025 m in the target plane. `VVIntegrator` burns at the end of the step that
holds the crossing, a little off the target orbit: the apsides and the eccentricity are still those of the target, within 1 m
times a, and the semi-major axis is off by the relative distance to the target orbit there, up to 330 m in low Earth orbit
at a step of 5 s and 1 % at e = 0.8 for a step of a thousandth of the period.

Before 13.2.0 the burn was at an intersection of the osculating orbit with the target orbit
([#1066](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1066)). On a nearly circular orbit perturbed by J2 the
osculating apsides turn with the spacecraft, and the two ellipses can stop crossing for a while: of 144 runs in low Earth orbit, half with each integrator,
26 threw `ArgumentException` "Apsidal alignment requires orbits intersection", and with Velocity-Verlet the eccentricity vector
times a was up to 37 km off without a message.

### DeltaVManeuver

A burn of a given delta-V at a given date (since 13.1.0, [#1064](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1064), its name and signature decided by S. Guillet, 2026-12-23): a burn already decided, of an operations plan or of an OPM
([The maneuvers of a message](opm.md#the-maneuvers-of-a-message)). `Epoch` is the date as given, `Components` the delta-V
in m/s on `Axes`, one of [`DeltaVAxes`](enumerations.md#deltavaxes): `Icrf`, or `Rtn` and `Tnw`, the local axes of the state
at the burn about the maneuver centre. `DeltaV` is the vector of the last run in the frame of the propagation, as for every
impulse. An `Icrf` delta-V reads no centre, so it needs none in SSB mode.

```csharp
// Inputs: spacecraft (Spacecraft), with one engine and its fuel, and window (Window)
// 12 m/s along the track an hour after the start, then 3 m/s along the normal to the orbit at a TT date
var burn = new DeltaVManeuver(window.StartDate.AddHours(1.0), new Vector3(0.0, 12.0, 0.0), DeltaVAxes.Rtn);
var correction = new DeltaVManeuver(window.StartDate.ToTT().AddHours(2.0), new Vector3(0.0, 0.0, 3.0), DeltaVAxes.Rtn);
spacecraft.SetManeuvers(burn, correction);

var solution = spacecraft.Propagate(window, new PropagationOptions());
foreach (var executed in solution.Maneuvers)
{
    var after = solution.GetStateVector(executed.Epoch);
    Console.WriteLine($"{executed.Epoch}: {executed.DeltaV.Magnitude()} m/s, {executed.FuelBurned} kg, then {after.Velocity}");
}
```

**The date** is that of the impulse, at which the state takes the whole delta-V: the centroid of the thrust, not its start
([Thrust Window Convention](#thrust-window-convention)). The burn of duration dt it stands for starts f dt before the date.
A plan that gives the start of the thrust, such as `MAN_EPOCH_IGNITION`, gives the date t = ignition + f dt, and
f = 1/x + 1/ln(1 − x) for x the fraction of the mass burned, which half the duration approaches: it is
dt u/12 early, u = Δv/(Isp g0), 2.2 ms for the 7.3 s of 11 m/s at 300 s of Isp, 2.9 s for the 255 s of 401 m/s. The other
way, `ThrustWindow.StartDate` of the executed maneuver is the ignition, which `ToOpmManeuverParameters` writes.

**Precision.** `RK78Integrator` burns at the date, in whatever scale it is given, at the start and at the end of the window
included. `VVIntegrator` burns at the first end of a step at or after the date, as for
every maneuver, and at the end of the first step for a date at the start: up to one step late, 1 s by default (decided by S. Guillet, 2026-12-23: a burn inside the step would change the propagation). Give it a
date on its steps, or use RK7(8). An `IIntegrator` outside the library that labels its steps in TDB seconds about the Earth is
off by the variation of TDB − TT since the start of the segment, about 1 µs an hour at most: end the window after the last
date, or the run throws for a date at its very end.

An impulse at the very end of the window is labelled no later than that end, so a read at the end gives the state after it
([#1068](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1068); before 13.2.0, about the Earth and for a window given in
UTC or TT, 9 of 100 such reads gave the state before the burn, with both integrators).

`ExecutedManeuver.Epoch`, the TDB label of the burn, is the date given with RK7(8) and for a date on a step of
Velocity-Verlet, and a read of the solution there, or at the date in any time scale, gives the state after the burn
([#1053](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1053), [#1081](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1081);
in 13.1.0 the label was a tick, 100 ns, beside the date in about 60 % of the burns, and always at the start of the window, and
a read at the date gave the state before the burn in about 27 % of them). Four exceptions, where the burn can be after its date
and a read at the date before it: a burn that Velocity-Verlet makes at the end of a step, up to a step late (its steps
count TT seconds about the Earth and TDB seconds elsewhere, and so does a date on them); a burn behind a hold that ends after
the date, up to 4 ms late (below), a hold of a number of seconds up to a date in the other scale ending up to a microsecond
beside it over half an hour; about 2 dates in a million, in UTC, TT, TAI or GPS, which have no TDB label of the same
tick, their burn at the nearest one; and a date more than 17 years after the start of the run or the burn before it, whose
seconds, a double, no longer hold a tick: the burn is a tick beside it in some of the runs. A read at `ExecutedManeuver.Epoch` is always after the burn.

**A date is not lost in silence.** A maneuver waits for the end of the window of the one before it in the plan. A burn whose
date is inside the propagated window and can no longer happen stops the run with `MissedManeuverException`
(`IO.Astrodynamics.Exceptions`), its message naming the burn, its date and its spacecraft (decided by S. Guillet, 2026-12-23):

| The date is | The run stops | `Reason` |
|-------------|---------------|----------|
| Before the start of the window | At its start | `DateBeforeStart` |
| Inside the hold of an attitude before it | When the attitude is laid on the timeline: at the start of the run, or at the impulse before that attitude | `PrecedingWindowEndsAfterDate` |
| Inside the thrust or the hold of an impulse before it, a plan out of order included | At that impulse, before it burns | `PrecedingWindowEndsAfterDate` |
| Past, the burn still waiting for a maneuver that was not executed (an apsis never reached, an attitude after the end) | At the end of the run | `PrecedingManeuverNotExecuted` |
| At the end of the window, behind a burn there: the run ends with the first one, but where the rounding of the labels leaves a tick for the second | At the end of the run | `PrecedingWindowEndsAfterDate` |
| Passed by an `IIntegrator` outside the library, which did not evaluate the burn before it or ended before it | At that evaluation, or at the end of the run | `IntegratorMissedDate` |

The exception (since 13.2.0, [#1079](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1079)) derives from `InvalidOperationException`, the type of 13.1.0,
whose messages it keeps but two: a date before the end of the maneuver before it, which was said to be inside its window, a plan
out of order included, and a second burn at the end of the window, which named the integrator:

| Property | Description |
|----------|-------------|
| `Maneuver` | The burn missed, the instance of the plan |
| `Epoch` | Its date, in the scale it was given in |
| `Reason` | The first reason the run meets, a [`MissedManeuverReason`](enumerations.md#missedmaneuverreason) |
| `BlockingManeuver` | The maneuver right before it for `PrecedingWindowEndsAfterDate`, the first one the run did not execute for `PrecedingManeuverNotExecuted`, null otherwise |
| `BlockingWindowEnd` | The end of the window of that maneuver, in the scale of `Epoch`, for `PrecedingWindowEndsAfterDate`, null otherwise |

```csharp
// Inputs: spacecraft (Spacecraft), with its plan, and window (Window)
try
{
    spacecraft.Propagate(window, new PropagationOptions());
}
catch (MissedManeuverException e)
{
    int place = spacecraft.Maneuvers.ToList().IndexOf(e.Maneuver);
    Console.WriteLine($"Burn {place}, of {e.Epoch}: {e.Reason}, {e.BlockingManeuver?.GetType().Name} until {e.BlockingWindowEnd}");
}
```

A date before the start of the window behind another maneuver is reported with that maneuver, which the run meets first.
`Scenario.Simulate` throws the exception as it is, the spacecraft the one whose `Maneuvers` hold the instance; a batch gives it as
the `Error` of the task; a Monte Carlo campaign refuses a plan before any run.

The spacecraft is then as after any run that throws: re-armed, without a solution. A date after the end of the window is not
an error: the burn stays in the plan, not executed, as every maneuver, and a longer run executes it.

A window that ends up to 4 ms after the date delays the burn to its end instead (decided by S. Guillet, 2026-12-23). Holds count TT seconds about the Earth and
TDB seconds elsewhere (#547), so an attitude held up to the date ends beside it when the date is in the other scale: TDB − TT
varies by at most 3.4 ms, 0.09 ms over three days. When that end is at the end of the propagated window or after it, the
burn is at the end of the window ([#1085](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1085); 13.1.0 refused it), so an attitude held for the
whole window can be followed by a burn at its end. With a second attitude between the two, the run can still refuse the burn ([#1087](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1087)):
end the first hold a millisecond before the end of the window. `VVIntegrator` executing a burn up to a step late moves the end of its
hold as much: leave a step between that end and the next date.

## Maneuver Plan

A spacecraft runs its plan, set by `Spacecraft.SetManeuvers(params Maneuver[])` in order and read back by
`Spacecraft.Maneuvers` (decision 45 of #668, decided by S. Guillet, 2026-11-23): it links each maneuver to the next
(`NextManeuver`, whose setter is internal) and the last to none, and is the one way to link a plan; no maneuver clears
it. Every propagation runs the plan from its first maneuver, whatever an earlier one executed. Before 11.0.0
`Spacecraft.SetStandbyManeuver` set the head of a chain that `Maneuver.SetNextManeuver` linked; both are removed, with
`Spacecraft.InitialManeuver`, and `Spacecraft.StandbyManeuver`, the run's own state, is internal.

`SetManeuvers` claims each maneuver for its spacecraft (decision 46): a maneuver is in one plan at a time, and it throws
`ArgumentException` (`maneuvers`), changing nothing, for a maneuver in another spacecraft's plan, a maneuver listed
twice (the chain would be a cycle), an engine that is not one of the spacecraft's `Engines` (added with `AddEngine`,
compared by reference: an engine built on the spacecraft's tank and never added, or a twin of an added engine, is
refused; decision 92, decided by S. Guillet, 2026-11-23), an engine whose fuel tank is not one of the spacecraft's, or
a target orbit in another frame than the one the spacecraft is propagated in (below). The claim is released, and the link cleared, when the
owner sets another plan without the maneuver. So the tanks and engines are added (`AddFuelTank`, `AddEngine`) and the
initial orbit set before the plan. What changes after it is checked again: a propagator built after the initial
orbit's frame changed throws `ArgumentException` (`spacecraft`), the case of `Spacecraft.Propagate`, a scenario and a
batch, which build theirs (decision 94); a propagator built before the change throws `InvalidOperationException` at
`Propagate`, through the initial-orbit guard (#783) or the re-check of the chain.

The plan of a spacecraft is not changed during a run on it (decision 96 of #668, decided by S. Guillet, 2026-11-24): a
run reads the plan as it goes, its head at the re-arm and each next maneuver when the previous one ends, so a
`SetManeuvers` from another thread, or from code the run calls (a force, a custom integrator), mixes the two plans (in
the second review of L5a, the plan [m1, m2] set again during a run of [m1, m2] left `ExecutedManeuvers` reading m1,
m1). Set the plan before the run, or once it has returned: `SetManeuvers` throws `InvalidOperationException` while a
run holds the spacecraft, the plan left as it was, through the run guard of
[#793](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/793) (step 3 of #850; a scenario and a
batch hold the guards of all their spacecraft until they return;
[Thread Safety](../guides/thread-safety.md#one-run-at-a-time-per-spacecraft)).

The `Maneuver` hierarchy is closed (decision 48): its constructor is `private protected`, so a user maneuver derives
from `ImpulseManeuver` (its delta-V in the protected `Execute`, its g-function, crossing direction and preconditions) or
from `Attitude` (`ComputeOrientation`); the concrete types stay unsealed. `TryExecute`, the execution a run calls, is
internal, and so is `Engine.Ignite` (decision 49): called as previews they changed a finished run (#802). The previews are
`ComputeDeltaV` and `Attitude.ComputeStateOrientation`.

**The last run's values** (decision 52): a public member a run writes on a maneuver holds the value of the last run that
executed it, and the re-arm of the next run clears it: `DeltaV`, `FuelBurned`, `ThrustWindow`, `ManeuverWindow`,
`MinEpoch` (back to the minimum epoch the maneuver was given), the node of a `PlaneAlignmentManeuver`
(`IsAscendingNode`, `EventCrossingDirection`) and the hold of a `PhasingManeuver`. `Attitude.StateOrientation` is
removed: the attitude of a run is that of the spacecraft, `spacecraft.Frame.GetStateOrientationToIcrf(epoch)`. A stopped run leaves the values it wrote up to the stop, but
those of an attitude whose activation it did not reach ([#794](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/794),
[Cancellation](propagators.md#cancellation)).

**An impulse is executed all or nothing** ([#807](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/807),
step 3 of #850, decided by S. Guillet, 2026-11-30): its execution computes every value that can throw (its delta-V and
the side results of its maneuver, the fuel against its tank, the burn duration and its windows, the delta-V in ICRF)
before it writes anything, then burns, records and chains. An execution that throws leaves the tank, the maneuver (its
`DeltaV`, `FuelBurned`, windows, the hold of a `PhasingManeuver`), `ExecutedManeuvers` and the gate of the next
maneuver as they were: a tank too small throws its `InsufficientFuelException` with nothing burnt or recorded (before,
`DeltaV` was set), and a burn whose duration a `TimeSpan` cannot hold (about 9.2e11 s, a fuel flow of 1e-12 kg/s for a
few m/s) throws `OverflowException`, one whose windows leave the years 1 to 9999 `ArgumentOutOfRangeException`, each
naming the maneuver, the engine, its fuel flow and the duration, the exception of the arithmetic as inner exception
(before, the fuel was burnt, `DeltaV` and `FuelBurned` set, and the windows not). The delta-V and its frame, which #763
wrote before the ignition so that a burn that threw left the two in step, are written together with the rest.

### The chain of a run

The maneuvers of the plan run as a chain:

1. **Leading attitudes** are laid on the attitude timeline: each activates at the later of its `MinEpoch` and the end
   of the previous one's hold, from the start of the propagation; the last one's hold gates the first impulse.
2. The first `ImpulseManeuver` is wrapped in the internal maneuver detector (`ManeuverEventDetector`, decision 88 of #668).
3. When the event fires, the detector executes the burn, and only the burn (`HandleEvent` returns no next detector).
   The propagation then lays the attitudes chained after it on the timeline, each from the end of the previous window,
   and builds the detector of the next impulse.
4. The process repeats until all maneuvers in the chain have executed. An attitude whose activation falls after the end
   of the propagation is not executed, and the chain stops there.

Every executed maneuver, attitudes included, is in `Spacecraft.ExecutedManeuvers`, once, in the order of the chain
(#570): a new read-only list at each run, replaced by a new list at each execution (decision 58 of #668), so a list held from an
earlier run keeps its members; their values (`DeltaV`, `FuelBurned`, the windows) are those of the last run. The record
of each, with the values of its run, is on the solution, `PropagationSolution.Maneuvers`, one sealed `ExecutedManeuver`
per executed maneuver (decision 57, [Propagators](propagators.md#the-executed-maneuvers)), and a scenario's
`SpacecraftSummary` is built from them (decision 59).

A chain is a list: a maneuver appears in it once, and a repeated burn is a new maneuver object (#585). Each maneuver
keeps one record (its windows, `DeltaV`, `FuelBurned`), so a maneuver met twice would lose the first. A cycle is
rejected where it is made: `SetManeuvers` throws `ArgumentException` for a maneuver listed twice and leaves the plan as
it was (before 11.0.0 `SetNextManeuver` threw for a link that closed a cycle). The walks of the chain keep their guard:
a chain that is a cycle is rejected by the construction of the propagator (`Spacecraft.Propagate` and so the scenario and the batch, a
`CentralBodyPropagator` built directly: `InvalidOperationException`, before the states of an earlier
propagation are cleared) and by `Propagate` (`InvalidOperationException`). Before 11.0.0 a cycle ended the process with
a stack overflow at the first `Spacecraft.Propagate`, or never returned through the builder of 10.x.

### The engine and the centre

A maneuver may be given no engine and no centre (decisions 61, 63 and 64 of #668, decided by S. Guillet, 2026-11-23):
the run infers them, from the values the maneuver was given, when the propagator is built and again at `Propagate`,
writing nothing, and writes the values it uses on the maneuver right after its re-arm.

- **The engine** of an impulse (`ImpulseManeuver.Engine`; an attitude has none): the one it was given, else the only
  engine of the spacecraft (`Spacecraft.Engines`, decision 92). An impulse given no engine on a spacecraft of no engine
  or of several throws `InvalidOperationException` naming them, "pass engine:".
- **The centre** of every maneuver (`ManeuverCenter`): the one it was given, else the observer of the spacecraft's
  initial orbit, as given, when it is a celestial body other than a star. Where it cannot be inferred (SSB mode: the
  observer is a star or a barycentre), the library's own law whose targets are all library `CelestialAttitudeTarget`s
  (a `TriadAttitude` of celestial targets, an `InstrumentPointingToAttitude`) takes the central body of the run, the
  Sun, and every other law requires `maneuverCenter`: the impulses, the orbital-direction attitudes in any form, a user
  `IAttitudeTarget` (or a subclass of `CelestialAttitudeTarget`) and a user `Attitude` subclass (a subclass of
  `TriadAttitude` or `InstrumentPointingToAttitude` included, whatever its targets), whose use of the centre the
  library cannot know. Without it the propagator constructor and `Propagate` throw `InvalidOperationException` (decision 99 of #668,
  decided by S. Guillet, 2026-11-24; before, such a law received a heliocentric state silently). A state read from an
  SSB-mode solution is about the Sun, so an initial orbit built from it infers the Sun.
- **The GM of a target orbit**: a target orbit about a body of the identifier of the spacecraft's central body and of another
  GM is refused where a target in another frame is, by `SetManeuvers`, the propagator and `Propagate` (14.0.0; before, the
  delta-V mixed the two GMs with no error). Build both orbits on one body.
- **The GM of the centre** of an impulse, which computes its delta-V from the orbit about it: a centre given to an
  impulse whose GM is not finite and above 0 (a Lagrange point, a body read from kernels that hold no `BODYnnn_GM`, as
  Elara with `gm_de440.tpc`) is refused by the same checks, when the propagator is built and at `Propagate`, before the
  re-arm, with `InvalidOperationException` naming the maneuver, the centre and its `BODYnnn_GM` (#863, decided by
  S. Guillet, 2026-12-05: before, the run executed it with a NaN or zero delta-V). An inferred centre is the central
  body of the run, whose GM the propagation checks. The check is on impulses only, the maneuvers whose delta-V the
  defect gave as NaN or zero: an attitude computes its orientation from the state about its centre and reads no GM of
  it, so a prograde attitude about L2 keeps working. The preview `ComputeDeltaV` throws the same error for a centre
  of no GM, the given one or else the observer of the state it receives (#863; before, a NaN or zero delta-V).

Before a run, `Engine` and `ManeuverCenter` return the values the maneuver was given (null for an inferred one); after
it, the values the run used, the last run's values (decision 52); the re-arm of the next run restores the given ones,
and a stopped run keeps the resolved ones. A token already cancelled or an `IIntegrator.Initialize` that throws changes
neither (decisions 6 and 22 of lot L4). Every check before the write and every preview read the given values (IC-1 of
lot L5b): a maneuver a run inferred the engine of can go to another spacecraft's plan once released, an engine added
between two runs makes the second throw, and `ComputeDeltaV` and `ComputeStateOrientation` take the state about the
given centre, or about its own observer, never about the centre of the last run.

Each impulse given an engine draws on a tank of the propagated spacecraft: its `Engine.FuelTank` is one of the
spacecraft's tank instances, held by it. The same constructions and `Propagate` check it and throw
`InvalidOperationException` naming the maneuver, the engine, its tank and the spacecraft, before anything changes
(#676, #586). Before 11.0.0 an impulse on a tank added to no spacecraft threw `NullReferenceException` at its burn, and
one on another spacecraft's tank burnt that spacecraft's fuel.

## Example

```csharp
// Inputs: earth (CelestialBody), engine (Engine), spacecraft (Spacecraft), window (Window), perturbingBodies
//   (CelestialItem[])
// Raise the apogee radius to 42,164 km (meters), at the first perigee after J2000 TDB.
var maneuver = new ApogeeHeightManeuver(
    42164000.0,
    engine,
    Time.J2000Tdb,
    TimeSpan.Zero,
    earth);

spacecraft.SetManeuvers(maneuver);
var solution = spacecraft.Propagate(window, new PropagationOptions { ThirdBodies = perturbingBodies });
```

## See Also

- [Event Detection](event-detection.md)
- [Attitudes](attitudes.md)
- [Propagators](propagators.md)
