# Attitudes

Attitudes define spacecraft orientation during propagation. They are laid on the attitude timeline of the propagation (not via event detection): each attitude law is in force from its activation to the next one, and the attitude of the propagated spacecraft at any epoch is its law evaluated on the solution there; see [The attitude timeline](#the-attitude-timeline) and [The attitude of a propagated spacecraft](#the-attitude-of-a-propagated-spacecraft).

## Attitude Base Class

All attitude maneuvers inherit from the abstract `Attitude` class.

| Member | Type | Description |
|--------|------|-------------|
| `ComputeOrientation(StateVector)` | Method | Compute the orientation quaternion at the given state (abstract, public): the rotation from the spacecraft frame to the frame of the state |
| `ComputeStateOrientation(StateVector)` | Method | The preview of the attitude at the state: the rotation from the spacecraft frame to ICRF (`ComputeOrientation` on the state taken about the centre of the maneuver, as the execution takes it (about its own observer for a maneuver without one), then rotated to ICRF), at the epoch of the state, labelled ICRF; pure: it sets no window and moves no chain, so it is the same before and after a run (decision 50 of #668, decided by S. Guillet, 2026-11-23). It replaces the StateOrientation property, removed (decision 52): the orientation the internal execution kept, which no re-arm cleared; in a run, the attitude at any epoch is `spacecraft.Frame.GetStateOrientationToIcrf(epoch)`, this rotation on the state of the solution there ([The attitude of a propagated spacecraft](#the-attitude-of-a-propagated-spacecraft)) |
| `ManeuverCenter` | Property | The central body the law reads: the one it was given, null for one the run infers, until a run writes the centre it used right after its re-arm (the given one, else the observer of the initial orbit when it is a celestial body other than a star, else, for the library's `TriadAttitude` or `InstrumentPointingToAttitude` whose targets are all library `CelestialAttitudeTarget`s, the central body of the run); the next re-arm restores the given value (decisions 61, 63 and 99 of #668, [The engine and the centre](impulse-maneuvers.md#the-engine-and-the-centre)) |
| `MinEpoch` | Property | Earliest epoch at which the attitude can activate: it activates at the later of this epoch and the end of the window of the previous maneuver of the chain |
| `HoldDuration` | Property | How long the attitude is held before the next maneuver of the chain may start; the law stays in force until the next activation. TT seconds about the Earth (#547); zero or more, a negative hold throwing `ArgumentOutOfRangeException` (`holdDuration`) on every maneuver constructor (since 11.0.0, R11 of #668); its setter, which applies the same check, is `private protected` (decision 11 of lot L4, its access validated by decision 16, decided by S. Guillet, 2026-11-22: `PhasingManeuver` computes its hold at execution and sets it through the check; `protected` in 10.x) |

**Constructor** (the base of a user law; the targets of a law first, then the optional parameters, D1 rule 8 of #668):

```csharp-signature
Attitude(Time minEpoch, TimeSpan holdDuration, CelestialItem maneuverCenter)
```

Each parameter is optional: `minEpoch` defaults to default(Time), no minimum, `holdDuration` to zero, `maneuverCenter` to
null, the centre the run infers ([The engine and the centre](impulse-maneuvers.md#the-engine-and-the-centre)). An
attitude takes no engine since lot L5b (decisions 48 and 93 of #668, decided by S. Guillet, 2026-11-23): it burns
nothing and orients the spacecraft whose plan holds it, whose axes the protected `GetBodyAxis(BodyAxis)` reads, so a
satellite without a thruster runs a plan of attitudes without a tank or an engine (before 11.0.0 the engine was
required, and its tank's spacecraft gave the axes). In SSB mode, where the centre cannot be inferred, a user subclass of
`Attitude`, of `TriadAttitude` or of `InstrumentPointingToAttitude` requires `maneuverCenter`, whatever its targets,
since the library cannot know what its law reads (decision 99 of #668, decided by S. Guillet, 2026-11-24). Before
11.0.0 the constructors took `(maneuverCenter, minimumEpoch, maneuverHoldDuration, engine)`, each required.

## Single-Vector Attitudes

These attitudes constrain one spacecraft body axis to a geometric direction, leaving roll unconstrained.

| Attitude | Direction | Description |
|----------|-----------|-------------|
| `ProgradeAttitude` | +v | The body axis aligns with the velocity vector |
| `RetrogradeAttitude` | -v | The body axis aligns opposite to the velocity vector |
| `NadirAttitude` | -r | The body axis points toward the central body center |
| `ZenithAttitude` | +r | The body axis points away from the central body center |
| `NormalAttitude` | h = r x v | The body axis aligns with the orbital angular momentum vector |
| `AntiNormalAttitude` | -h | The body axis aligns opposite to the orbital angular momentum vector |

All six types share the same constructor signature, every parameter optional, `bodyAxis` the axis of the spacecraft
they point, `BodyAxis.Front` by default, read on the spacecraft of the plan (decision 69 of #668; the front axis only
before 11.0.0); an undefined axis throws `ArgumentOutOfRangeException` (`bodyAxis`):

```csharp-signature
NadirAttitude(Time minEpoch, TimeSpan holdDuration, CelestialItem maneuverCenter, BodyAxis bodyAxis)
```

```csharp
// Inputs: maneuverCenter (CelestialItem), minEpoch (Time), holdDuration (TimeSpan)
new ProgradeAttitude(minEpoch, holdDuration, maneuverCenter);
new RetrogradeAttitude(minEpoch, holdDuration, maneuverCenter);
new NadirAttitude(minEpoch, holdDuration, maneuverCenter);
new ZenithAttitude(minEpoch, holdDuration, maneuverCenter);
new NormalAttitude(minEpoch, holdDuration, maneuverCenter);
new AntiNormalAttitude(minEpoch, holdDuration, maneuverCenter);

// The centre the run infers, at once, and another axis
var down = new NadirAttitude(bodyAxis: BodyAxis.Down);
```

## InstrumentPointingToAttitude

Points an instrument boresight at a target: the minimal rotation that takes the boresight, in the spacecraft frame (`Instrument.GetBoresightInSpacecraftFrame()`, through the Euler angles of the frame kernel, [Instrument orientation](spacecraft.md#instrument-orientation)), to the direction of the target. This is a single-vector attitude (roll unconstrained). Before 11.0.0 it returned the inverse rotation, which took the target's direction to the boresight: at zero orientation the boresight landed at twice the angle between them from the target.

```csharp-signature
InstrumentPointingToAttitude(Instrument instrument, IAttitudeTarget target, Time minEpoch, TimeSpan holdDuration, CelestialItem maneuverCenter)
```

The target is an `IAttitudeTarget`, which carries its correction (decision 67 of #668, decided by S. Guillet,
2026-11-23): a `CelestialAttitudeTarget` of a celestial item, a site or a spacecraft, geometric by default, or an
orbital direction. For a celestial target with a correction, the direction is that of the target as the spacecraft
sees it: the target at t − lt from the spacecraft's position at t, lt the light time of CSPICE's `spkltc` (one
iteration for `LT` and `XLT`, converged for `CN` and `XCN`), and for the `+S` corrections the stellar aberration of
`stelab` (`stlabx` for transmission) from the spacecraft's velocity relative to the solar system barycenter, as
`spkcvo_c` corrects it; a `Star` takes no light time, its `+S` corrections the stellar aberration alone, as
`Star.GetEphemeris` reads it ([#549](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/549),
decided by S. Guillet, 2026-11-17). The boresight agrees with `spkcvo_c` (the Moon from a LEO) and `spkcpt_c` (a site
given by its coordinates) to about 1e-13 and 1e-12 rad. Before lot L5b the target was an `ILocalizable` and the
attitude carried its own `Aberration`, `Aberration.LT` by default: a target given as `new CelestialAttitudeTarget(moon)`
is now geometric, 9.165e-5 rad from the former default for the Moon from a LEO; pass `new CelestialAttitudeTarget(moon,
Aberration.LT)` for it. The centre follows the rule of every maneuver (decision 62 of #668): the one given, else the one
the run infers, where the target, or a site's body, was the centre before; the direction depends on the centre through
rounding only (1.1e-13 rad at most with a light time in the tests). Before 11.0.0 the law asked for LT but read a
celestial target, the centre of the maneuver, relative to itself, so its direction was geometric: the Moon 4.4e-5 to
9.2e-5 rad from its LT direction from a LEO.

| Property | Description |
|----------|-------------|
| `Instrument` | The instrument whose boresight defines the pointing axis |
| `Target` | The `IAttitudeTarget` the boresight points at, with its correction |

The instrument is one of the spacecraft propagated, compared by reference: `SetManeuvers` throws `ArgumentException`
(`maneuvers`) for an attitude on an instrument of another spacecraft, and the propagator constructor and `Propagate`
throw `InvalidOperationException` for a chain that holds one
([#797](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/797), decision 66 of #668, decided by
S. Guillet, 2026-11-23; before 11.0.0 the run pointed that instrument's boresight, whose orientation is in the frame of
its own spacecraft: 0.577 rad off the Moon in the probe of the gap analysis of L5).

```csharp
// Inputs: minEpoch (Time), holdDuration (TimeSpan), camera (Instrument), moon (CelestialBody)
var pointing = new InstrumentPointingToAttitude(
    camera, new CelestialAttitudeTarget(moon, Aberration.LT), minEpoch, holdDuration);

// The geometric direction
var geometric = new InstrumentPointingToAttitude(
    camera, new CelestialAttitudeTarget(moon), minEpoch, holdDuration);
```

## TriadAttitude

`TriadAttitude` provides full 3-DOF orientation using the TRIAD algorithm with a primary and secondary direction constraint. The primary constraint is satisfied exactly; the secondary is satisfied as closely as possible in the remaining plane. This eliminates roll ambiguity.

| Property | Description |
|----------|-------------|
| `PrimaryTarget` | The primary `IAttitudeTarget`, never null (an `ILocalizable` before lot L5b) |
| `SecondaryTarget` | The secondary `IAttitudeTarget`, never null |
| `PrimaryBodyVector` | Spacecraft body-frame vector for primary constraint |
| `SecondaryBodyVector` | Spacecraft body-frame vector for secondary constraint |
| `MinVectorSeparation` | Minimum angle of the body vectors, and of the reference vectors, from collinear, in [1e-14, π/2] rad (default 5 degrees; `MinimumVectorSeparation` before lot L5b) |

!!! warning
    The primary and secondary body vectors (and reference vectors) must be at least `MinVectorSeparation` (5 degrees by default) from collinear, parallel or antiparallel; otherwise orientation computation is ill-conditioned. Two vectors pass when the sine of their angle, |û × ŵ| of their unit vectors, is at least sin(separation): an angle in [separation, π − separation], free of the rounding of π − separation and of the resolution of acos near ±1, so that collinear vectors that round apart are rejected at every separation allowed: their sine is at most about (3 + √2)·2^-53 = 4.9e-16 for components collinear to their rounding (measured up to 2.4e-16), and the smallest separation is 1e-14 rad, below which such a pair passed with a roll set by rounding. A separation outside [1e-14, π/2], NaN included, throws `ArgumentOutOfRangeException` (`minVectorSeparation`) at construction; body vectors too close to collinear, zero or not finite throw `ArgumentException` at construction, and reference vectors too close to collinear, or not finite, `InvalidOperationException` in `ComputeOrientation` at the epoch where they are (fourth round of #668).

### Constructors

Four constructors, each with `IAttitudeTarget` targets, then the optional `minEpoch`, `holdDuration`,
`maneuverCenter` and `minVectorSeparation` (decision 69 of #668, decided by S. Guillet, 2026-11-23). A celestial target
is a `CelestialAttitudeTarget`, geometric by default; an orbital direction an `OrbitalDirectionTarget`. A null
`maneuverCenter` is the centre the run infers; in SSB mode, where it cannot be inferred, a TRIAD whose two targets are
library `CelestialAttitudeTarget`s takes the central body of the run, and one with an orbital direction or a user target,
or a user subclass of `TriadAttitude` whatever its targets, requires it (decision 99 of #668). Before lot L5b the constructors of `ILocalizable` targets took the primary target (or
a site's body) as the centre, and the targets were read back by `PrimaryAttitudeTarget` and `SecondaryAttitudeTarget`,
both removed.

```csharp-signature
TriadAttitude(BodyAxis primaryBodyAxis, IAttitudeTarget primaryTarget, BodyAxis secondaryBodyAxis, IAttitudeTarget secondaryTarget, Time minEpoch, TimeSpan holdDuration, CelestialItem maneuverCenter, double minVectorSeparation)
```

```csharp-signature
TriadAttitude(Vector3 primaryBodyVector, IAttitudeTarget primaryTarget, Vector3 secondaryBodyVector, IAttitudeTarget secondaryTarget, Time minEpoch, TimeSpan holdDuration, CelestialItem maneuverCenter, double minVectorSeparation)
```

```csharp-signature
TriadAttitude(Instrument instrument, IAttitudeTarget primaryTarget, IAttitudeTarget secondaryTarget, Time minEpoch, TimeSpan holdDuration, CelestialItem maneuverCenter, double minVectorSeparation)
```

```csharp-signature
TriadAttitude(Instrument primaryInstrument, IAttitudeTarget primaryTarget, Instrument secondaryInstrument, IAttitudeTarget secondaryTarget, Time minEpoch, TimeSpan holdDuration, CelestialItem maneuverCenter, double minVectorSeparation)
```

**Two axes of the spacecraft** (`BodyAxis`), resolved on the spacecraft of the plan at each use, as the single-vector
attitudes resolve theirs; the same or opposite axes throw `ArgumentException`, checked on the static axes, which every
spacecraft's orthonormal axes repeat:

```csharp
// Inputs: moon and sun (CelestialBody), minEpoch (Time), holdDuration (TimeSpan)
var attitude = new TriadAttitude(
    BodyAxis.Front, new CelestialAttitudeTarget(moon),   // Primary: Front points at Moon
    BodyAxis.Up, new CelestialAttitudeTarget(sun),       // Secondary: Up toward Sun
    minEpoch, holdDuration);
```

**Single instrument** — uses instrument boresight as primary body vector and reference vector as secondary, both in the spacecraft frame through the Euler angles of the frame kernel ([Instrument orientation](spacecraft.md#instrument-orientation)), so that the boresight the field-of-view search and SPICE see is the one aimed:

```csharp
// Inputs: minEpoch (Time), holdDuration (TimeSpan), camera (Instrument), primaryTarget and secondaryTarget
//   (ILocalizable)
var attitude = new TriadAttitude(
    camera,
    new CelestialAttitudeTarget(primaryTarget),
    new CelestialAttitudeTarget(secondaryTarget),
    minEpoch,
    holdDuration);
```

The instrument forms keep their instruments: each is one of the spacecraft propagated, under the rule of
[InstrumentPointingToAttitude](#instrumentpointingtoattitude) (#797).

**Dual instruments** — different instruments for primary and secondary pointing:

```csharp
// Inputs: primaryInstrument and secondaryInstrument (Instrument), primaryTarget and secondaryTarget (ILocalizable),
//   minEpoch (Time), holdDuration (TimeSpan)
var attitude = new TriadAttitude(
    primaryInstrument,
    new CelestialAttitudeTarget(primaryTarget),
    secondaryInstrument,
    new CelestialAttitudeTarget(secondaryTarget),
    minEpoch,
    holdDuration);
```

**Literal body vectors** — a body direction that is neither an axis of the spacecraft nor an instrument's (an off-axis
antenna, a solar-array normal), with orbital directions or celestial targets:

```csharp
// Inputs: earth and sun (CelestialBody), minEpoch (Time), holdDuration (TimeSpan)
var antenna = new Vector3(0.0, 0.6, 0.8);
var attitude = new TriadAttitude(
    antenna, OrbitalDirectionTarget.Nadir,
    Spacecraft.Front, new CelestialAttitudeTarget(sun),
    minEpoch, holdDuration, earth);
```

### Factory Methods

| Method | Primary | Secondary | Description |
|--------|---------|-----------|-------------|
| `TriadAttitude.CreateLvlh(minEpoch, holdDuration, maneuverCenter)` | the spacecraft's `BodyDown` toward Nadir | its `BodyFront` toward Prograde | Local Vertical / Local Horizontal attitude |
| `TriadAttitude.CreateProgradeWithSunTracking(sun, minEpoch, holdDuration, maneuverCenter)` | the spacecraft's `BodyFront` toward Prograde | its `BodyUp` toward Sun | Prograde with solar-panel Sun tracking |

Every parameter but the Sun is optional. The factories are the `BodyAxis` shape (`CreateLVLH` and the engine of both
before lot L5b, decisions 69 and 70 of #668: the casing of D2, and the Sun stays required, so that the factory reads no
data provider of its own): the axes are those of the spacecraft whose plan last held the attitude (`SetManeuvers`),
read at execution; before any plan, the static `Spacecraft.Down`, `Front` and `Up` (the spacecraft of the engine's tank
before lot L5b, decisions 46 and 69 of #668). `PrimaryBodyVector` and `SecondaryBodyVector` of a factory attitude return
those axes. Before 11.0.0 the factories pointed the static axes whatever the spacecraft's, 90° off for a spacecraft whose
front is +X or +Z (#677); for that attitude, pass the static axes to the `Vector3` shape:
`new TriadAttitude(Spacecraft.Down, OrbitalDirectionTarget.Nadir, Spacecraft.Front, OrbitalDirectionTarget.Prograde)`.

```csharp
// Inputs: earth and sun (CelestialBody), minEpoch (Time), holdDuration (TimeSpan)
var lvlh = TriadAttitude.CreateLvlh(minEpoch, holdDuration, earth);

var sunTrack = TriadAttitude.CreateProgradeWithSunTracking(sun, minEpoch, holdDuration, earth);
```

## Body Axes

Each spacecraft has configurable body axes that define the physical orientation of the vehicle relative to the attitude frame.

| Static Field | Direction | Default Vector |
|-------------|-----------|----------------|
| `Spacecraft.Front` | Forward | +Y |
| `Spacecraft.Back` | Aft | -Y |
| `Spacecraft.Right` | Starboard | +X |
| `Spacecraft.Left` | Port | -X |
| `Spacecraft.Up` | Zenith-facing | +Z |
| `Spacecraft.Down` | Nadir-facing | -Z |

Instance-level overrides can be set via the `Spacecraft` constructor parameters (`bodyFront`, `bodyRight`, `bodyUp`). Custom axes must be finite, non-zero, orthogonal and right-handed; a zero axis, or one with a component that is not finite, throws `ArgumentException` naming it. The axes are read at execution on the spacecraft whose plan last held the maneuver (`SetManeuvers`; a plan that releases it keeps them), with the static axes before any plan, which a read outside a propagation alone meets (a run propagates the plan's spacecraft): the single-vector attitudes (`NadirAttitude`, `ZenithAttitude`, `ProgradeAttitude`, `RetrogradeAttitude`, `NormalAttitude`, `AntiNormalAttitude`) point their `bodyAxis`, `BodyFront` by default, and the attitude of an impulse `BodyFront` (the protected `GetBodyAxis(BodyAxis.Front)` of `Maneuver`, `GetBodyFront()` before 11.0.0; a user law reads any axis of `BodyAxis` through it; decisions 46, 48, 69 and 93 of #668), `TriadAttitude.CreateLvlh` points `BodyDown` and `BodyFront`, and `TriadAttitude.CreateProgradeWithSunTracking` `BodyFront` and `BodyUp` (#677), as the `BodyAxis` constructor of `TriadAttitude` its two axes. The `Vector3` constructor of `TriadAttitude` takes literal body vectors (`Spacecraft.Front`, ... are the static axes on any spacecraft). `InstrumentPointingToAttitude` points the instrument's boresight.

## The attitude timeline

A propagation lays its maneuver chain on an attitude timeline (#539): a list of activations in the order of the chain,
each in force from its epoch to the next one.

1. **An attitude** activates at the later of its `MinEpoch` and the end of the window of the previous maneuver of
   the chain (the start of the propagation for the first). Its `ThrustWindow` is that epoch, its `ManeuverWindow` runs
   to the end of its hold, which gates the next maneuver of the chain, in that propagation only. A leading attitude
   with a hold therefore delays the first impulse, and an attitude chained after an impulse starts at the end of the
   impulse's `ManeuverWindow`, not at its event.
2. **An impulse** puts its attitude, the front along ΔV, in force from the opening of its thrust window,
   `tc − f dt` (tc the centroid of the acceleration of the burn, #335), no earlier than the start of the propagation or
   the previous activation, to the end of its `ManeuverWindow`. Its windows themselves stay `[tc − f dt, …]` ([Thrust
   Window Convention](impulse-maneuvers.md#thrust-window-convention)).
3. **After an impulse**, the attitude law in force before it resumes at the end of its `ManeuverWindow`, unless an
   attitude chained after the impulse activates there (it is later in the chain, so it holds). With no law before, the
   impulse's attitude holds to the next activation.
4. **An activation after the end of the propagation** is not executed: the attitude keeps null windows, is not in
   `ExecutedManeuvers`, stays the standby maneuver, and the chain stops there.
5. **About the Earth** the holds and the windows count TT seconds from the time argument of the event (#547), as the
   integration and the output grid do (#501); about any other body, SSB mode included, TDB seconds.

The timeline is frozen on the solution once the integration is done, and every law is evaluated on the solution at the
epoch read ([The attitude of a propagated spacecraft](#the-attitude-of-a-propagated-spacecraft); before 12.0.0 it was
sampled at the output epochs and interpolated). No value is a sentinel: an attitude that is exactly the identity is
read like any other rotation, and the identity of ICRF is the attitude before the first activation. The executed attitudes,
leading, chained and trailing, are in `Spacecraft.ExecutedManeuvers` with the impulses (#570), and each has its record
on the solution, `PropagationSolution.Maneuvers`: its activation as `Epoch`, a thrust window of zero length there, its
maneuver window, no delta-V and no fuel, the mass unchanged (decision 57 of #668).

Before 11.0.0 the leading attitudes all executed on the initial state, the last one sampled at every output; an
attitude chained after an impulse was computed once on the state of the event and held inertially, the leading attitude
taking over again from the next output; a hold delayed nothing; the impulse's attitude applied from the event.

## The attitude of a propagated spacecraft

**The law on the solution.** The attitude of a propagated spacecraft (`spacecraft.Frame.GetStateOrientationToIcrf(t)`,
the instrument directions, `IsInFov`, the field-of-view searches, a state in the spacecraft or an instrument frame) is
the attitude timeline of its last propagation evaluated at the epoch read
([#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955), C9, decided by S. Guillet,
2026-12-11): the activation in force at t (the last at or before t; of a chain of activations each within 2 µs of the
one before, the later in the chain), its discrete rotation for the attitude of an impulse, and for an attitude law
`ComputeOrientation` on the state of the solution at t, in ICRF, about the centre the run resolved for the law. Before the
first activation the attitude is the identity of ICRF. The read is `law.ComputeStateOrientation(solution.GetStateVector(t))`
to the bit, at any epoch (`ExactAttitudeTests`): no sample is interpolated, and no step of the propagation sets its
accuracy.

**Frozen on the solution.** The timeline is kept by the solution with what it read in the run: the activations, the
discrete rotations of the impulses, the centre of each law (`ManeuverCenter`, which the next re-arm restores to the one
given) and the body axes of the spacecraft of the run (`GetBodyAxis`, which a later plan of the maneuver on another
spacecraft would change). The law itself is the instance of the plan: a user's `ComputeOrientation` is called after the
run, any number of times, from any thread, so it must be a function of its state alone, as the laws of the library are
(decision 50 of #668). It is evaluated with no lock held: the state is read from the solution, whose lock is released
before the law runs, so a law whose target is another propagated spacecraft never holds two locks of propagators
([Thread safety](../guides/thread-safety.md#the-lock-order)). A law that reads the orientation of a body (a site target)
reads it from the data provider, outside the orientation cache of the run. Since the law runs at each read, not in the
run, a law that throws (a `TriadAttitude` whose reference directions become collinear, a target outside its kernels)
fails the reads of the attitude at those epochs (`GetStateOrientationToIcrf`, the instruments, the field-of-view
searches, a state in the spacecraft frame, the CK), not the propagation, and a law that reads the kernels reads them at
each read: keep them loaded while the attitude is read. Before 12.0.0 the record was computed in the run, which threw.

**Its angular velocity** is the central difference of the law over ±0.5 s inside the interval of its activation,
one-sided within 0.5 s of an end of that interval (an activation, a change, an end of the solution), zero for a discrete
attitude; it is computed only where a rate is needed, a velocity rotated into the spacecraft frame and the CK, the rotation
alone (the instruments, the field-of-view searches) evaluating the law once. Against the exact rate of the LVLH frame of
a two-body orbit, h / r² (`ExactAttitudeTests`, the same on Linux x64, Windows x64 and macOS arm64, CI run 48950695632, 2026-12-12):

| Orbit | Central difference | One-sided, within 0.5 s of an end |
|---|---:|---:|
| LEO, a = 6 778 km, e = 0.001 | 3.3e-13 rad/s | 1.4e-10 rad/s |
| Molniya, e = 0.74, from its perigee | 1.1e-10 rad/s (7.4e-8 of the rate) | 1.6e-10 rad/s |

The half span of 0.5 s balances the truncation of the difference, which grows as its square (2.7e-11 rad/s at 0.25 s,
4.3e-10 rad/s at 1 s near the perigee of the Molniya orbit), against the noise of a law read from tabulated data: the
rotation of ITRF93 from the binary PCK, differenced over ±0.1 s or less, is 2.6e-11 to 7.0e-11 rad/s from SPICE's rate,
1.3e-15 rad/s over ±0.5 s (5.1e-7 m/s at the distance of the Moon).

**Its coverage** is that of the states of the solution: a read outside it throws `InvalidOperationException`, as a read
of the trajectory does ([The exceptions of the reads and the writes](spacecraft.md#the-exceptions-of-the-reads-and-the-writes)),
but within the light time of a corrected read in the spacecraft frame (#739), where the states are stepped beyond the
ends ([The trajectory](spacecraft.md#the-trajectory)). Before 12.0.0 the first or the last sample was held at any epoch.

**Computed in ICRF.** Every attitude is computed on the state of the spacecraft in ICRF, whatever the inertial frame
of the initial state, and is the rotation from the spacecraft frame to ICRF
([Attitude and kernels](spacecraft.md#attitude-and-kernels)); the execution of an attitude and of an impulse, and
`Attitude.ComputeStateOrientation`, return that rotation, labelled ICRF. One orbit therefore gives one attitude in any
frame: the roll left free by a single-vector or an impulse attitude is the minimal rotation in ICRF. Before 11.0.0 it was
taken in the axes of the initial frame, 0.48 to 0.87 rad apart between ICRF and ECLIPJ2000 on the same orbit.

**Near the singular direction of a single-vector law.** A single-vector attitude (`NadirAttitude`, `ZenithAttitude`,
`ProgradeAttitude`, `RetrogradeAttitude`, `NormalAttitude`, `AntiNormalAttitude`) is the shortest arc in ICRF from
its body axis to its target. Where the target passes at a small angle δ from the opposite of the body axis's ICRF
direction, the roll of the law about that axis makes a full turn in about 2δ/ω, ω the angular rate of the target
direction, at up to about 2ω/δ: the attitude read follows it, being the law. With the default front, nadir passes near
−Y of ICRF on orbits near the equator (a geostationary orbit included) and on orbits whose ascending node is near 90° or
270°. A `TriadAttitude` constrains the roll and has no such turn.

**The CK.** The CK the library writes (`WriteOrientation(file, window, step)`, `WriteKernels(directory, window, step)`,
the Cosmographia export) holds the law at its nodes over the window of the call, each with the rate above: the attitude
in force at the start of the window, each activation inside it, every epoch of `window.Sample(step, includeEnd: true)`
inside the interval of a law, the law 1 µs before the discrete change that ends its interval, the earlier attitude
repeated 1 µs before any other discrete change, and the last rotation at the end of the window (#955, C10, decided by
S. Guillet, 2026-12-11; before 12.0.0 the grid of `PropagationOptions.OutputStep` over the whole propagation). Between
its nodes a type-3 CK interpolates them (the exact SLERP), so the CK, unlike the attitude read, is off the law by a
residual that grows as the square of its step: on an inclined LEO (a = 6 778 km, e = 0.001, i = 51.6°) the nadir law
4.5e-5, 1.6e-3, 4.0e-2 and 0.16 rad at steps of 10, 60, 300 and 600 s, and near the singular direction of a
single-vector law up to π in roll at 60 s (the measurements of [#592](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/592),
which the attitude read had too before 12.0.0, when it interpolated samples taken at the output epochs).

**At a discrete change.** An activation is a discrete change; the attitude of an impulse (its front along ΔV) is
discrete and holds until the next activation. At an epoch shared within 2 µs, the activation later in the chain holds:
an attitude chained after an impulse over the law resumed there, an impulse's attitude over a law of zero length.

## IAttitudeTarget

`IAttitudeTarget` is an interface for objects that can serve as attitude pointing targets. It enables orbital directions and celestial bodies to be used interchangeably with `TriadAttitude`.

| Member | Description |
|--------|-------------|
| `GetDirection(StateVector)` | Returns a unit direction vector in the inertial frame |
| `Name` | Human-readable target name |

### OrbitalDirectionTarget

Computes direction from the spacecraft orbital state. Predefined static instances:

| Instance | Direction | Description |
|----------|-----------|-------------|
| `OrbitalDirectionTarget.Prograde` | +v | Velocity direction |
| `OrbitalDirectionTarget.Retrograde` | -v | Anti-velocity direction |
| `OrbitalDirectionTarget.Nadir` | -r | Toward central body center |
| `OrbitalDirectionTarget.Zenith` | +r | Away from central body center |
| `OrbitalDirectionTarget.Normal` | h = r x v | Orbital angular momentum |
| `OrbitalDirectionTarget.AntiNormal` | -h | Anti-normal |

`new OrbitalDirectionTarget(direction)` builds the same targets; a value that is not a member of `OrbitalDirection`,
`(OrbitalDirection)99`, throws `ArgumentOutOfRangeException` (`direction`) in the constructor
([#811](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/811), step 10 of #850; before, the
target was built and threw at its first `GetDirection`, inside the propagation of its attitude), as
`CelestialAttitudeTarget` refuses an unknown aberration.

### CelestialAttitudeTarget

Wraps an `ILocalizable` (celestial body, site) for use as an attitude target.

| Property | Description |
|----------|-------------|
| `Target` | The `ILocalizable` to track |
| `Aberration` | Aberration correction applied when computing direction |

`CelestialAttitudeTarget` accepts an optional `Aberration` parameter (default: `Aberration.None`); a value that is not a
member of `Aberration` throws `ArgumentOutOfRangeException` (`aberration`) in the constructor
([#806](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/806), decision 67 of #668; before
11.0.0 at the first `GetDirection`, inside the propagation of the attitude):

- **`Aberration.None`** (default) — geometric instantaneous direction, consistent with the attitude pipeline and industry practice.
- **`Aberration.LT`** — light-time corrected apparent direction, for photon-based scenarios (e.g., optical sensors observing distant targets).

Every correction other than `None` is the target as the spacecraft sees it, as CSPICE's `spkcvo_c` corrects it from
the spacecraft's state: the light time of `spkltc` from the spacecraft's position, and for the `+S` corrections the
stellar aberration of `stelab` from its velocity relative to the solar system barycenter (a `Star` without light time).
It is the target of `InstrumentPointingToAttitude` and of `TriadAttitude` since lot L5b (decisions 67 and 69 of #668). Before 11.0.0 the correction was the central body's: its
light time, the stellar aberration of its velocity, and none at all for a target that is the central body itself
([#740](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/740): from a LEO, 1.0e-6 rad for the
Moon with `LT`, 2.5e-5 rad with `LT+S`, 1.0e-4 rad for the Earth with `LT`). `None` is the geometric direction, bit for
bit as before.

```csharp
// Inputs: sun and moon (CelestialBody)
// Default: geometric (Aberration.None)
var sunTarget = new CelestialAttitudeTarget(sun);

// Explicit light-time correction
var moonTarget = new CelestialAttitudeTarget(moon, Aberration.LT);
```

## Examples

### Single-vector attitude

```csharp
// Inputs: earth (CelestialBody), epoch (Time), spacecraft (Spacecraft)
var nadir = new NadirAttitude(epoch, TimeSpan.FromMinutes(30), earth);
// Or the centre the run infers, the observer of the spacecraft's initial orbit
var inferred = new NadirAttitude(epoch, TimeSpan.FromMinutes(30));
spacecraft.SetManeuvers(nadir);
```

### Instrument pointing

```csharp
// Inputs: epoch (Time), telescope (Instrument), targetStar (ILocalizable), spacecraft (Spacecraft)
var pointing = new InstrumentPointingToAttitude(
    telescope, new CelestialAttitudeTarget(targetStar, Aberration.LT), epoch, TimeSpan.FromHours(2));
spacecraft.SetManeuvers(pointing);
```

### TRIAD with orbital directions and celestial target

```csharp
// Inputs: earth and sun (CelestialBody), epoch (Time), spacecraft (Spacecraft)
var attitude = new TriadAttitude(
    BodyAxis.Front, OrbitalDirectionTarget.Prograde,
    BodyAxis.Up, new CelestialAttitudeTarget(sun),
    epoch, TimeSpan.FromHours(1.5), earth);
spacecraft.SetManeuvers(attitude);
```

### LVLH factory

```csharp
// Inputs: earth (CelestialBody), epoch (Time), duration (TimeSpan), spacecraft (Spacecraft)
var lvlh = TriadAttitude.CreateLvlh(epoch, duration, earth);
spacecraft.SetManeuvers(lvlh);
```

## See Also

- [Impulse Maneuvers](impulse-maneuvers.md)
- [Spacecraft](spacecraft.md)
- [Propagators](propagators.md)
