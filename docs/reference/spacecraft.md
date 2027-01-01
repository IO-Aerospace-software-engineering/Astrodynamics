# Spacecraft

`Spacecraft` represents a vehicle with mass properties, instruments, engines, fuel tanks, and either a propagated or kernel-backed ephemeris.

## Standard Constructor

Creates a spacecraft for numerical propagation.

```csharp
// Inputs: orbit (StateVector)
// The NAIF id, the name, the dry mass (kg) and the initial orbit; everything else is optional
var spacecraft = new Spacecraft(-1001, "MySat", 500.0, orbit);

// The optional values, by name
var detailed = new Spacecraft(-1002, "MySat2", 500.0, orbit,
    maxOperatingMass: 2000.0, clock: new Clock("OnboardClk", 256),
    sectionalArea: 10.0, dragCoefficient: 2.2,
    cosparId: "2024-001A", solarRadiationCoefficient: 1.5);
```

| Parameter | Default | Description |
|-----------|---------|-------------|
| `maxOperatingMass` | `double.MaxValue` | Maximum operating mass (kg): informational, checked against the dry mass only, never against the fuel and the payloads |
| `clock` | Auto-created | A new `Clock` named `"{name}_CLK"`, 65536 ticks per second (the resolution of the CK the library writes) |
| `sectionalArea` | `1.0` | Mean sectional area (m2) that meets the air, for the drag, and the radiation too unless `solarRadiationArea` is given |
| `dragCoefficient` | `2.2` | Drag coefficient Cd (free-molecular flow) |
| `cosparId` | `null` | COSPAR international designator, written to the OPM |
| `solarRadiationCoefficient` | `1.0` | Solar radiation pressure coefficient Cr, typically 1.0 to 2.0 |
| `bodyFront`, `bodyRight`, `bodyUp` | +Y, +X, +Z | The body axes of the spacecraft |
| `hardBodyRadius` | `0.0` | Hard-body radius (m) of the conjunction analysis |
| `solarRadiationArea` | `null` | Mean area (m2) that receives the radiation of the Sun and that of the bodies; `null` for `sectionalArea` (13.10.0) |

Since 11.0.0 (decisions 70 and 71 of #668, decided by S. Guillet, 2026-11-23) the initial orbit is the fourth
parameter and the maximum operating mass and the clock are optional; before, `(naifId, name, mass,
maximumOperatingMass, clock, initialOrbitalParameters, ...)` with a required clock. An old positional call no longer
compiles (a `double` does not convert to `OrbitalParameters`): move the orbit after the mass, or name the arguments.
The parameters `maximumOperatingMass`, `dragCoeff` and `solarRadiationCoeff` of both constructors are named
`maxOperatingMass`, `dragCoefficient` and `solarRadiationCoefficient`, and the property `MaximumOperatingMass`
`MaxOperatingMass`.

The NAIF id is in [-2147483, -1], so that the id of the spacecraft frame, NaifId × 1000, is an `int`
(`ArgumentOutOfRangeException` otherwise, #676; below -2147483 the frame id wrapped around before 11.0.0). A clock
belongs to the spacecraft of one NAIF id, whose id its SCLK declares (`SCLK_DATA_TYPE_<id>`): a clock attached to a
spacecraft of another id is rejected with `ArgumentException`, one attached to another instance of the same id (a
kernel-backed twin) is accepted and stays with its first spacecraft. Give each spacecraft its own `new Clock(...)`. The
clock is attached, and the spacecraft listed by its observer's `Satellites`, at the end of the constructor, after every
check: a constructor that throws leaves the clock free and lists nothing (#676). The clock is attached atomically: of
spacecraft of different ids built at once on several threads with one clock, one takes it and the others throw.

The physical values are finite and in their ranges, or the constructor throws `ArgumentOutOfRangeException` naming the
parameter ([#800](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/800), decision 75 of #668,
decided by S. Guillet, 2026-11-23): `mass` not negative, `maxOperatingMass` at least `mass`, `sectionalArea` and `solarRadiationArea` above
0, `dragCoefficient`, `solarRadiationCoefficient` and `hardBodyRadius` not negative. The kernel-backed constructor runs the same
checks, before it reads the kernels. Before 11.0.0 a NaN passed the comparisons (a NaN of positive sign the area and
the drag coefficient too), an infinity passed them, a negative mass threw `ArgumentException` naming no parameter, and
the kernel-backed constructor checked the hard-body radius only.

## Kernel-Backed Constructor

Creates a spacecraft whose ephemeris comes from loaded SPK/CK kernels. Use for archived missions (LRO, Cassini, JWST) or when using a spacecraft as an observer without propagation.

```csharp
var lro = new Spacecraft(naifId: -85, name: "LRO",
    epoch: new Time(2024, 6, 1, 12, 0, 0, TimeScale.TDB), mass: 1018.0, sectionalArea: 12.0);
```

| Parameter | Default | Description |
|-----------|---------|-------------|
| `epoch` | `Time.J2000Tdb` | Epoch for initial state lookup |
| `mass` | `0.0` | Dry mass (kg) |
| `maxOperatingMass` | `double.MaxValue` | Maximum operating mass (kg) |
| `clock` | Auto-created | A new `Clock` named `"{name}_CLK"`, 256 ticks per second (as before 11.0.0) |
| `sectionalArea` | `1.0` | Mean sectional area (m2), for the drag, and the radiation too unless `solarRadiationArea` is given |
| `dragCoefficient` | `2.2` | Drag coefficient |
| `solarRadiationCoefficient` | `1.0` | Solar radiation pressure coefficient |
| `centerOfMotion` | the Earth | Centre of the initial orbital parameters (`InitialOrbitalParameters.Observer`), which the conjunction analysis takes as its observer when the spacecraft is protected |
| `solarRadiationArea` | `null` | Mean area (m2) that receives the radiation; `null` for `sectionalArea` (13.10.0) |

The initial orbital parameters are the state at `epoch` relative to `centerOfMotion`, the Earth by default (#620; the
Solar System barycentre before 11.0.0): pass `new Barycenter(0)`, or the body the spacecraft orbits, otherwise. The
kernels must cover `epoch` and chain the spacecraft to that centre, or the constructor throws
`InvalidOperationException` with SPICE's message (#454).

Kernel-backed spacecraft: `IsSpiceBacked` returns `true`. Calling `Propagate()` throws `InvalidOperationException`.

The NAIF id, the clock and the physical values follow the rules of the standard constructor, checked before the SPK is
read (the physical values since 11.0.0, #800). The frame of
a kernel-backed spacecraft is the frame the loaded kernels define for the id NaifId × 1000, whatever its name: SPICE is
asked for that name (`frmnam_c`) at each read, so a twin named otherwise than the propagated spacecraft, or a mission FK
that names the frame `KSAT_BUS`, is read, and so is an FK loaded after the twin is built. `Frame.Name` stays
`Name + "_FRAME"`, the name handed to SPICE when no loaded kernel defines the id (#676; before, always that name). A twin
whose `Name + "_FRAME"` is the name of the frame of another id, which read that other frame without an error before,
reads the frame of its own id.

## Properties

| Property | Description |
|----------|-------------|
| `NaifId` | NAIF ID, in [-2147483, -1] |
| `DryOperatingMass` | Mass without fuel (kg): finite and not negative |
| `MaxOperatingMass` | Maximum operating mass (kg): informational, finite and at least the dry mass, checked against the dry mass only (`MaximumOperatingMass` before 11.0.0) |
| `SectionalArea` | Cross-sectional area for the drag (m2): finite and above 0 |
| `SolarRadiationArea` | Area for the solar radiation pressure, the albedo and the thermal radiation (m2): finite and above 0, `SectionalArea` unless the constructor is given another ([The area of each force](force-models.md#the-area-of-each-force)) |
| `DragCoefficient` | Cd (default 2.2): finite and not negative |
| `SolarRadiationCoefficient` | Cr (default 1.0): typically 1.0 to 2.0; finite and not negative |
| `CosparId` | COSPAR international designator |
| `HardBodyRadius` | Hard-body radius for conjunction assessment (m): finite and not negative, 0 (the default) for none, both constructors throwing `ArgumentOutOfRangeException` otherwise; the radius of the spacecraft as a secondary object too, an option of the analysis that gives another value throwing ([#683](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/683), [Conjunction Assessment](conjunction-assessment.md#conjunctionassessment-methods)) |
| `BodyFront` / `BodyRight` / `BodyUp` | Instance body axes (override static defaults) |
| `Instruments` | Read-only collection of instruments |
| `Engines` | Read-only collection of engines |
| `FuelTanks` | Read-only collection of fuel tanks |
| `Payloads` | Read-only collection of payloads |
| `IsSpiceBacked` | Whether ephemeris comes from SPICE kernels |
| `Frame` | Spacecraft body-fixed reference frame |

## Static Body Axes

Default body-frame directions. The single-vector attitudes, the attitude of an impulse, the `BodyAxis` constructor of
`TriadAttitude` and the TRIAD factories (`TriadAttitude.CreateLvlh`, `CreateProgradeWithSunTracking`) read the instance axes (`BodyFront`, `BodyRight`,
`BodyUp`) of the spacecraft whose plan last held the maneuver (`SetManeuvers`), and these static axes when no instance
override is set or before any plan (#677), a read outside a propagation only: a run propagates the plan's spacecraft
(decisions 46 and 69 of #668; the spacecraft of the engine's tank before lot L5b). The `Vector3` constructor of
`TriadAttitude` takes literal body vectors: these static axes, or `spacecraft.BodyFront`, ... copied at the call.

| Field | Direction | Vector |
|-------|-----------|--------|
| `Spacecraft.Front` | Forward | +Y |
| `Spacecraft.Back` | Aft | -Y |
| `Spacecraft.Right` | Starboard | +X |
| `Spacecraft.Left` | Port | -X |
| `Spacecraft.Up` | Zenith-facing | +Z |
| `Spacecraft.Down` | Nadir-facing | -Z |

Instance-level overrides can be set via constructor parameters (`bodyFront`, `bodyRight`, `bodyUp`). Custom axes must be finite, non-zero, orthogonal and right-handed; a zero axis, or one with a component that is not finite, throws `ArgumentException` naming it.

## Methods

| Method | Description |
|--------|-------------|
| `AddCircularInstrument(name, fieldOfView, boresight, refVector, orientation = default, naifId = null, model = null)` | Add a circular FOV instrument and return it ([Adding an instrument](#adding-an-instrument)) |
| `AddEllipticalInstrument(name, fieldOfView, crossAngle, boresight, refVector, orientation = default, naifId = null, model = null)` | Add an elliptical FOV instrument and return it, under the same rules |
| `AddRectangularInstrument(name, fieldOfView, crossAngle, boresight, refVector, orientation = default, naifId = null, model = null)` | Add a rectangular FOV instrument and return it, under the same rules |
| `AddEngine(Engine)` | Add a propulsion engine and return it, whose fuel tank is a tank added to the spacecraft (`ArgumentException` otherwise, #676, #586; `InvalidOperationException` for an unknown tank before 11.0.0); a second engine of a name (ordinal) is refused (`ArgumentException` naming `engine`, decision 76 of #668) |
| `AddFuelTank(FuelTank)` | Add a fuel tank and return it (a burn that needs more fuel than its tank holds throws `InsufficientFuelException`, an `InvalidOperationException` since 11.0.0, with `RequiredMass` and `AvailableMass` in kg); a second tank of a name (ordinal) is refused (`ArgumentException` naming `fuelTank`, decision 76 of #668), checked before the tank is attached, so a refused tank can go to another spacecraft; a tank held by another spacecraft is rejected (`ArgumentException`, #676, #586); the tank is attached atomically, so that of spacecraft adding one tank at once on several threads one takes it |
| `AddPayload(Payload)` | Add a payload and return it; a second payload of a name (ordinal) is refused (`ArgumentException` naming `payload`): the rule of every component, for uniformity, since a payload name reaches no file (decision 76 of #668) |
| `GetTotalMass()` | Total mass including fuel |
| `GetInitialFuel()` | The fuel of the spacecraft's own tanks at the start of a run, the sum of their initial quantities, the child's tanks aside (decision 60 of #668, decided by S. Guillet, 2026-11-23; `GetTotalFuel` before 11.0.0, the same value) |
| `GetRemainingFuel()` | The fuel left in the spacecraft's own tanks, the sum of their quantities: what the last run left |
| `GetTotalIsp()`, `GetTotalFuelFlow()` | The specific impulse of the engines fired together (Σ thrust / g0 / Σ fuel flow) and their total fuel flow, over every engine, whatever its tank holds: an engine on an empty tank counts, so engines of 300 s at 10 kg/s and 200 s at 30 kg/s give 225 s whatever the second tank holds ([#801](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/801) part 1, decision 60 of #668; before lot L5b, the engines whose tank held fuel at the start of a run, which left out the engine of a tank of NaN quantity, refused since [#800](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/800)); `GetTotalIsp` is NaN (0 / 0) and `GetTotalFuelFlow` 0 without an engine |
| `ExecutedManeuvers` | The maneuvers the last run executed, attitudes included, in execution order: a new read-only list at each run, empty at the re-arm and replaced by a new list at each maneuver the run executes, so a list once read never changes (decision 58 of #668); the definitions, whose values are those of their last run: the stable values of a run are its records, `PropagationSolution.Maneuvers`. A run that ends without a solution, stopped or thrown, lists an attitude only once it has reached its activation ([#794](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/794), [Cancellation](propagators.md#cancellation)) |
| `SetManeuvers(params Maneuver[])` | Set the maneuver plan, in order, each maneuver linked to the next, the one way to link a plan: a second call replaces the first, no maneuver clears it, and nothing is added to `ExecutedManeuvers` (#584); it claims each maneuver for the spacecraft and throws `ArgumentException` (`maneuvers`) for a maneuver of another spacecraft's plan, a maneuver listed twice, an impulse given an engine that is not one of its `Engines` (added with `AddEngine`, by reference, decision 92) or whose tank is not the spacecraft's (an impulse given none takes the spacecraft's only engine at the run, decision 61), an attitude that points an instrument of another spacecraft (by reference, [#797](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/797), decision 66 of #668; the run re-checks it with `InvalidOperationException`) or a target orbit in another frame, so the tanks, engines, instruments and initial orbit come first; a frame changed after it throws `ArgumentException` (`spacecraft`) from a propagator built after the change (`Propagate`, a scenario, a batch; decision 94) and `InvalidOperationException` at the `Propagate` of one built before it ([Maneuver Plan](impulse-maneuvers.md#maneuver-plan); decisions 45 to 47 of #668, decided by S. Guillet, 2026-11-23: SetStandbyManeuver, its minimum epoch now the maneuver's own, and Maneuver.SetNextManeuver removed); the plan is not changed during a run on the spacecraft (decision 96 of #668, decided by S. Guillet, 2026-11-24: a call during a run mixed the two plans, `ExecutedManeuvers` reading m1, m1 for the plan [m1, m2] set again mid-run), so it throws `InvalidOperationException` while a run holds the spacecraft, the plan left as it was (the run guard of [#793](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/793), step 3 of #850; [One Run at a Time per Spacecraft](../guides/thread-safety.md#one-run-at-a-time-per-spacecraft)) |
| `Maneuvers` | The plan, as `SetManeuvers` set it, whatever a run executed; empty for none |
| `Propagate(Window, PropagationOptions, CancellationToken)` | Propagate the orbit with the settings of the options, RK7(8) at 1e-9 about the central body alone by default ([Propagation Options](propagators.md#propagation-options); 11.0.0, R06 of #668); `InvalidOperationException` before anything changes while a run holds the spacecraft (one run at a time per spacecraft, [#793](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/793)) |
| `PropagateBackward(Time, PropagationOptions, CancellationToken)` | Carry the state of the spacecraft, with its covariance, back to an earlier date with every force of the options, to start a run forwards from there; the spacecraft does not change ([Going back in time](propagators.md#going-back-in-time); 13.6.0) |
| `GetEphemeris(Time, ILocalizable, Frame, Aberration)` | Get state relative to observer |
| `GetOrientation(Frame, Time)` | The rotation from the frame to the spacecraft frame (the C-matrix of a CK), with the angular velocity of the spacecraft relative to the frame, in the frame ([Attitude and kernels](#attitude-and-kernels)) |
| `WriteEphemeris(FileInfo, Window, TimeSpan)` | Write the trajectory over a window to an SPK file, in J2000, sampled at a step: the solution of the last propagation, or the tables given to `AddPropagatedStates`, read at `window.Sample(step, includeEnd: true)`, the states before and after each impulse of the window added, one type-9 segment per arc between impulses ([Impulses, arcs and tables](#the-stored-states-across-an-impulse)), an arc of fewer than 8 states in the file, a window of a few steps included, holding 16 states of the solution evenly spaced in place of the grid ([#1088](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1088), [#1090](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1090)), a state nearer the last written than a twentieth of the mean spacing of its 8-state index window, or of the same TDB second of the file as the last written, left out, the ends of each arc kept ([#858](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/858)), an arc of mixed steps one segment per run of comparable steps ([#915](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/915), [The kernels](#the-kernels)); the step sets the accuracy of the file ([The step of the kernels](#the-step-of-the-kernels)); a step of zero or less `ArgumentOutOfRangeException` (`step`), a window outside the trajectory `ArgumentOutOfRangeException` (`window`), a window shorter than 2 µs `ArgumentException` (`window`), a spacecraft without a trajectory `InvalidOperationException`; positions and velocities only, never the covariance ([#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955), C10) |
| `WriteEphemeris(FileInfo)` | Write the tables given to `AddPropagatedStates` to an SPK file as they are, one segment per window, by the same pipeline; an arc of one state refused (`ArgumentException`), a spacecraft without tables `InvalidOperationException` (decision 81 of #668), a spacecraft that holds a solution `InvalidOperationException` naming the overload with a window (#955, C10) |
| `AddPropagatedStates(params StateVector[])` | Give a spacecraft without a solution the states of one window of its ephemeris, the tables, kept in ICRF and read by Lagrange interpolation: one window per call, a new window when it meets none, a read in the gap between two windows throwing ([Impulses, arcs and tables](#the-stored-states-across-an-impulse)); `InvalidOperationException` on a spacecraft that holds the solution of a propagation, its trajectory (#955); a propagation replaces them |
| `WriteOrientation(FileInfo, Window, TimeSpan)` | Write the attitude over a window as a type-3 CK, in J2000, sampled at a step: the law of the last propagation at the grid, each activation and 1 µs before each discrete change, or the attitudes added by hand ([The kernels](#the-kernels); #955, C10); the errors of `WriteEphemeris(FileInfo, Window, TimeSpan)`, a spacecraft without an attitude `InvalidOperationException` |
| `WriteOrientation(FileInfo)` | Write the attitudes added by hand as a type-3 CK, in J2000; a spacecraft that holds a solution `InvalidOperationException` naming the overload with a window (#955, C10) |
| `WriteKernels(DirectoryInfo, Window, TimeSpan)` | Write the clock, frame, instrument, SPK and CK kernels into one directory and load them, the SPK and the CK over the window at the step, each byte for byte what its writer writes; `Dispose` the returned `SpacecraftKernels` to unload exactly what the call loaded ([The kernels](#the-kernels); R14 and decisions 79 to 81 of #668; `WriteKernels(DirectoryInfo)` before 12.0.0, #955 C10) |
| `ToOpm(...)` | Export to CCSDS [OPM](opm.md), under [the name of its frame](opm.md#the-name-of-the-frame): `GCRF` for an orbit about the Earth on the axes of the ICRF or in TEME |
| `ToOem(window, step, options?)` | The trajectory of the last propagation as a CCSDS [OEM](oem.md), a block between two maneuvers, in `GCRF` about the Earth by default |

Each propagation, by every path (`Propagate`, `Scenario.Simulate`, `BatchPropagator` and a `CentralBodyPropagator`
built directly), starts the maneuver chain again from its
head, the first maneuver of the plan `SetManeuvers` set: it refuels the tanks, swaps in an empty `ExecutedManeuvers`, each maneuver the run executes then swapping in a new list that adds it, so another thread reads the maneuvers executed so far and a list once read never changes (decision 58 of #668), drops the trajectory (the
solution of the previous propagation, or the tables given by hand), the attitudes added by hand (whatever `IsPropagated` says,
decision 38 of #668), the windows of the
maneuvers and the gates of the previous propagation (#573), and the spacecraft is then `IsPropagated`.
`MonteCarloPropagator` runs no plan: it propagates spacecraft of the template's physical model, its total mass without
tanks or engines ([The spacecraft of a run](propagators.md#the-spacecraft-of-a-run), #795), and throws `ArgumentException` (`config`) for a template with a maneuver plan (decision 41 of #668,
decided by S. Guillet, 2026-11-23; before 11.0.0 the plan was dropped silently), and so does `TlePropagator`, which
SGP4 samples, for a spacecraft with one (decision 40). The reset belongs to `PropagatorBase.Propagate`, once its checks pass (#583, decided by S. Guillet,
2026-11-17: before 11.0.0 only `Spacecraft.Propagate` reset the spacecraft, so a second run through the builder of 10.x or a
propagator built directly fired no burn and started with the fuel left by the first). The inputs of a propagation are
checked when its propagator is built, and its chain again when it runs, before anything is reset: a propagation
rejected there, or a propagator built and never run, leaves the previous one as it was. A spacecraft propagated again fires
its chain as a spacecraft never propagated. Among those inputs, each impulse of the chain given an engine draws on an engine of the
spacecraft: an engine of `Engines`, added with `AddEngine`, compared by reference, a twin equal by name, model and
serial number being another engine (decision 92 of #668, decided by S. Guillet, 2026-11-23: before, the tank alone was
checked, so an engine built on the spacecraft's tank and never added ran), whose fuel tank is one of the spacecraft's
tank instances, held by it; otherwise `SetManeuvers` throws `ArgumentException` (`maneuvers`) and the propagation
`InvalidOperationException`, naming the maneuver, the engine and the spacecraft (#676, #586; before, an impulse on a
foreign tank threw `NullReferenceException` at its burn or burnt another spacecraft's fuel, and an attitude took the
static or another spacecraft's body axes). An impulse given no engine takes the only engine of the spacecraft, and a
maneuver given no centre the observer of the initial orbit when it is a celestial body other than a star; where either
cannot be inferred, the propagator constructor and `Propagate` throw `InvalidOperationException` (decisions 61, 64 and
99 of #668, [The engine and the centre](impulse-maneuvers.md#the-engine-and-the-centre)), and so do they for an
impulse given a centre whose GM is not finite and above 0, before the re-arm (#863, decided by S. Guillet,
2026-12-05). An attitude has no engine since lot L5b, so a spacecraft without a tank or an engine runs a plan of
attitudes.

The exception types of these rules follow one rule (decided by S. Guillet, 2026-11-14, after the .NET Framework Design
Guidelines: `ArgumentException` for a bad argument, `InvalidOperationException` for the state of an object):
`ArgumentException` where the call receives the faulty object (`AddFuelTank`, `AddEngine`, the clock of a
constructor), `InvalidOperationException` for the chain checked at a propagation, a state of the spacecraft.

### The exceptions of the reads and the writes

The reads and the writes of a body follow the same rule, the type naming the object whose state is at fault (decision 81
of [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), decided by S. Guillet,
2026-11-23, with choice 8 of its re-baseline for the first two rows):

| Case | Exception | Where |
|------|-----------|-------|
| A body read at an epoch where it has no data | `InvalidOperationException` | `GetEphemeris` and `GetGeometricStateRelativeTo` of a propagated spacecraft before the start of its trajectory or after its end (the solution of its last propagation, or its tables), its light-time margin aside ([#527](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/527)), or in a gap between the windows given to `AddPropagatedStates`; a body read outside the coverage of the kernels (`SpiceException`, an `InvalidOperationException`) |
| A solution read outside its window | `ArgumentOutOfRangeException` | `PropagationSolution.GetStateVector`, `PropagationSolution.Sample` and the getters of the covariance propagation outside `PropagationSolution.Window` ([Propagators](propagators.md)) |
| A window of a write that leaves the trajectory | `ArgumentOutOfRangeException` | `WriteEphemeris(FileInfo, Window, TimeSpan)`, `WriteOrientation(FileInfo, Window, TimeSpan)` and `WriteKernels(DirectoryInfo, Window, TimeSpan)` for a window outside the solution (one tick allowed at each end, as `PropagationSolution.Sample` reads it) or meeting a gap between the windows of the tables, naming `window`, the rule of the reads of a solution (#955, C10); a step of zero or less naming `step` |
| A write with nothing to write | `InvalidOperationException` | `WriteEphemeris` of a spacecraft without a trajectory (never propagated, or sampled by `TlePropagator`, which stores nothing since 12.0.0), `WriteOrientation` of a spacecraft without an attitude (a `TlePropagator` run records none, [#546](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/546)), `WriteKernels` of either, `Star.WriteEphemeris` of a star that stores fewer than three states; nothing is written. An arc of one state keeps its `ArgumentException` in `WriteEphemeris` (decisions 87 and 89 of #668), which `WriteKernels` refuses with `InvalidOperationException`; `SpiceApi.WriteEphemeris` and `Site.WriteEphemeris`, whose arguments are at fault, keep theirs |
| A window argument that leaves a body's trajectory | `InvalidOperationException` | `GetEphemeris` over a window and the managed distance search (`FindDistanceWindows`) past a propagated spacecraft's trajectory; the managed field-of-view search (`Instrument.FindFieldOfViewWindows`) for a search window that leaves the trajectory of the instrument's spacecraft or of a spacecraft target, or meets a gap between them (decision 86; `ArgumentException` before lot L6); the `ILocalizable` overloads of `ConjunctionAssessment.Analyze`, `AnalyzeAll` and `Screen` for a window that leaves the trajectory of the protected or a secondary spacecraft, or meets a gap between its tables (decisions 81 and 86; `ArgumentException` naming `screeningWindow` before lot L7). A `PropagationSolution` given to the conjunction analysis that does not cover the window is an argument, and keeps `ArgumentException` naming it |

Before 11.0.0 a write with nothing to write threw the `ArgumentException` of the SPK writer (`arcs`) or of
`SpiceApi.WriteEphemeris` (`stateVectors`), which blamed the file for what the spacecraft or the star lacked
([#799](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/799)).

## Attitude and kernels

A propagated spacecraft keeps the trajectory and the attitude that the library reads (`GetEphemeris`, the instruments,
the field-of-view and occultation searches, sites, conjunctions) and that it writes as an SPK and a CK. Both are read in
ICRF, whatever the inertial frame of the initial state (ICRF, GCRF, ECLIPJ2000, B1950, FK4, ECLIPB1950 or GALACTIC): the
integration and the `PropagationSolution` stay in that frame, bit for bit, and a read rotates the state of the solution
to ICRF by the constant rotation of the run, read once at the start of its window (before 12.0.0 each output state was
rotated to ICRF when it was stored, its covariance through the Jacobian of the rotation, and a read at an output epoch was
that state bit for bit). The states of a spacecraft propagated from another frame, read back in that frame, are
therefore a rotation round trip, not bit for bit those of the solution. Before 11.0.0 they were stored in the initial
frame and read as ICRF: up to 1.18e7 m off from GALACTIC, 1.86e11 m in SSB mode
([#535](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/535),
[#529](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/529)). A TLE or an osculating TEME
state is rotated once to ICRF at the start, where the integration and the solution run
([Propagation Frame](propagators.md#propagation-frame), #675).

### The trajectory

A managed spacecraft reads one trajectory, of two kinds, never both
([#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955), decided by S. Guillet,
2026-12-11):

- **The solution of its last numerical propagation**, published to the spacecraft at the end of the run, on every path
  (`Propagate`, `Scenario.Simulate`, `BatchPropagator` and a `CentralBodyPropagator` built directly). A read
  (`GetEphemeris`, `GetGeometricStateRelativeTo`, the window searches, the instruments, the `ILocalizable` overloads of
  the conjunction analysis, `ToOpm`) reads it at the epoch asked, at the accuracy of the integrator: RK7(8) by the
  continuous extension of the accepted step that holds the epoch (#961, [Integrators](integrators.md#the-continuous-extension-of-rk78)),
  Velocity-Verlet and an integrator outside the library by the cubic Hermite of the step, the state `PropagationSolution.GetStateVector` returns, rotated to ICRF. Before 12.0.0 the
  reads interpolated output states, one every `PropagationOptions.OutputStep`, by the 8-point Lagrange polynomial, so
  the output step set their accuracy without a warning
  ([#954](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/954): in LEO 0.44 mm at 60 s,
  3 cm at 120 s, 20 m at 300 s, 3.9 km at 600 s, 13 160 km with an output step equal to the window). `OutputStep` is
  removed: the SPK and the CK take a window and a step of their own ([The step of the kernels](#the-step-of-the-kernels)).
  A Velocity-Verlet propagation keeps its solution since
  12.0.0 (it was not kept before), its reads at the epochs of the former outputs bit for bit those outputs.
- **The tables** a caller gives a spacecraft without a solution by `AddPropagatedStates`, an ephemeris of its own, read
  by Lagrange interpolation ([Impulses, arcs and tables](#the-stored-states-across-an-impulse)); a TLE spacecraft reads
  SGP4 whatever its tables, which serve its SPK only (`WriteEphemeris`, `WriteKernels`, which read them at their grid). On a spacecraft that
  holds a solution, `AddPropagatedStates` throws `InvalidOperationException`, and so do
  `SpacecraftFrame.AddStateOrientationToIcrf` and `ClearStateOrientations`: the attitude of a propagated spacecraft is
  that of the attitude timeline of its run. A propagation replaces the tables (the re-arm).

A spacecraft without a solution reads SGP4 for a TLE, its tables or else the two-body motion of its initial orbit
otherwise. `TlePropagator` stores nothing on the spacecraft, so a TLE spacecraft reads SGP4 at every epoch unless a
numerical propagation published a solution, one answer for every read (before 12.0.0 its samples, or states added by
`AddPropagatedStates`, were stored states, which `GetEphemeris` from the Earth without aberration interpolated while
every other read took SGP4, two answers). To write the kernels of a TLE spacecraft, give it tables, the states of the
solution of `TlePropagator` for instance (`solution.Sample(window, step)` given to `AddPropagatedStates`).

A read carries no covariance: read the covariance of a propagation from its solution
(`PropagationSolution.GetCovariance`, [Covariance Propagation](covariance-propagation.md#results)); before 12.0.0 a read
at the exact epoch of an output state carried the covariance of that state.

A read stays within the trajectory: an epoch before its start or after its end throws `InvalidOperationException`, as a
read past the coverage of SPICE ([#527](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/527),
decided by S. Guillet, 2026-11-17; decision 81 of #668), and so does a read in a gap between two windows of the tables.
The epoch a light-time correction reads, the observation epoch shifted by the light time, may lie up to that light time
outside it, the observation epoch itself within it; so the managed geometry searches over a window that leaves the
trajectory throw too. Beyond the ends of a solution, within that margin, the dynamics of the propagation are stepped:
RK7(8) by shortened steps from the end of the last accepted step, its end acceleration as first stage, and back from the
start of the first, each sub-step no longer than the accepted step it continues; Velocity-Verlet by its own steps; an
integrator outside the library by the cubic Hermite of its last step, extrapolated. Before 12.0.0 the 8-point Lagrange
polynomial of the output states was extrapolated there; the tables still extrapolate theirs.

A read of an RK7(8) solution is the polynomial of the continuous extension of its step, about 0.3 µs, once a read inside
the step computed the extension (19 evaluations of the forces, 20 for the last step of a segment); a read of output
states cost a Lagrange interpolation, about 0.5 µs. Between #955 and #961 a read was a shortened RK7(8) step, 9.3 µs for
a LEO day with EGM2008 10×10, the Moon and the Sun at the RK7(8) defaults and 51 µs with NRLMSISE-00 drag and solar
radiation pressure (the design of #955). For the design of #961, in one container: a distance search over that day at a
step of 60 s (about 1 650 reads) 7.1 ms with the extensions to compute, against 17.8 ms by shortened steps, and 40.1 ms
against 97.3 ms with NRLMSISE-00 drag and SRP; `ConjunctionAssessment.Analyze` with the covariance held in RTN on two
propagated LEO days 11 ms at a first call, 2.9 ms at later calls, against 3.1 ms for the output states of 11.x. A
propagation computes no outputs and no extension: 16.3 ms against 29.8 ms with outputs every 60 s (the design of #955).
The reads of one spacecraft from several threads run in parallel once the extension of their step is computed; the
first read of a step computes it under the lock of its propagator
([#782](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/782)), and a concurrent first read of
the same step waits for it ([Thread Safety](../guides/thread-safety.md#the-lock-order)).

### Impulses, arcs and tables { #the-stored-states-across-an-impulse }

An impulse is a jump of the velocity at its epoch tc. A read at tc gives the state after it, tc given in any scale
([#1053](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1053)), as
`PropagationSolution.GetStateVector`, SPICE (the later segment of an SPK) and GMAT's ephemeris give it, and a read
between two impulses within 2 µs the state of the solution between them (#955; before 12.0.0 the state after both,
below). The SPK the spacecraft writes is split into **arcs** at each impulse
([#540](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/540)), so that no segment interpolates
across the jump. The arcs are the states of the solution on the grid of the call, `window.Sample(step, includeEnd:
true)` over the window given to `WriteEphemeris`, `WriteKernels` or the export, each impulse of the window, its ends
included, adding the state before it and the state after it, so that the step need not fall on the maneuvers (#955,
C10; before 12.0.0 they were the stored states, the output states every `OutputStep`, which every read of the
spacecraft interpolated):

- **An arc** holds the state after the impulse that opens it, the states of the grid strictly inside it and the state
  before the impulse that closes it, both at the impulse's epoch: the states of the integrator at the event, before and
  after the maneuver. A grid point closer to an impulse than a tenth of the step is not written, the impulse's state is:
  beside it, two nodes that close make the interpolation ill-conditioned (Velocity-Verlet puts a grid point at tc or one
  tick after it; a grid point 3 µs from an RK7(8) impulse put the SPK 301 m off at 10 s). The first and the last grid
  point, the ends of the window, are always written: an impulse within 2 µs of the start or of the end keeps them in an
  arc of two states with its own state. An impulse at the start of the window opens its first arc with the state after
  it, and one at its end closes the last arc with the state before it, the state after it left out (below).
- **A short arc**, of fewer than 8 states in the file, the states of a segment of degree 7 (two impulses a few steps
  apart, an impulse a few steps from the start or the end of the window, or a window without an impulse of 6 steps or a
  hair more, whose last state of the grid the file leaves out), takes 16 states of the solution evenly spaced over it, its
  two ends kept, so that in LEO it is within about 3 mm of the motion at
  the steps of [the table](#the-step-of-the-kernels) up to 120 s, the resolution of the epochs of the file
  ([#1088](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1088): before 13.2.0 only an arc of
  fewer than 4 states did, and one of 4 to 7 was written at a degree of 3 to 6, up to 6.6 m off in LEO at 60 s and 110 m at
  120 s), when it is 15 µs long or more (the states then 1 µs apart, distinct epochs of the SPK; shorter, its
  interpolation is linear within 3e-10 m). Without an impulse the states make one arc, filled the same way since 13.2.0
  ([#1090](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1090): never before, up to 3.7 km off
  in LEO at 60 s for a window of one step, 121 m for two and 5.1 m for three). The tables of `AddPropagatedStates` are never
  filled, no solution giving the states between them: fewer than 8 states are written at a lower degree, with such errors,
  so give at least 8, and write a part of them at a step of at most a seventh of the window.
- **An arc of zero length** is not stored: two impulses at one event; nor an arc between impulses within 2 µs, one
  epoch: the arc after them opens at the first with the state after them all, the position of the first and its
  velocity after it plus the jump of each later one, so that the SPK from the first impulse on gives the state after
  them all, as at one event (#579, decided by S. Guillet, 2026-11-17; before 11.0.0 the arc after them opened at the
  last, a read at the first returned the state before them all, 50 m/s off for a 50 m/s burn 1 µs after a trim, and an
  SPK read between them threw SPKINSUFFDATA). From 11.0.0 to 12.0.0 the reads followed the arcs too; since 12.0.0 they
  read the solution, which gives the state between the impulses there (#955), and the grouping serves the SPK alone.
  An impulse at the end of the propagation (Velocity-Verlet locates a crossing of its last step at its end, RK7(8)
  a root at the end of the window) is carried by a last segment of zero length (#575): it opens a last arc of one state,
  the state after it; a read at the end gives the state after it, as the solution does, and so do the corrected reads
  within the light time past the end. An SPK segment needs two epochs: `WriteEphemeris` leaves that arc out, and so it
  does at an impulse at the end of the window of the call, so that the
  run of arcs ends with the arc before it, and SPICE reads the state before the impulse at that epoch. Decision 90 of
  #668, a window added by `AddPropagatedStates` after that arc, has no object since 12.0.0: a spacecraft that holds a
  solution takes no tables.
- **A read of the tables** (`GetEphemeris`, `GetGeometricStateRelativeTo`, the managed occultation and field-of-view
  searches, the geometry finders, the conjunctions with an `ILocalizable`, on a spacecraft given states by
  `AddPropagatedStates`; before 12.0.0 also the read of the stored states of a propagation, arc by arc, the later arc at
  tc) takes the window that holds its epoch and interpolates its 8 states nearest to the epoch (Lagrange), in the
  order and arithmetic of the read before 11.0.0. Of two
  states nearer each other than a twentieth of the mean spacing of those 8, the one farther from the epoch is left out
  of the read and the next state outwards taken in its place, the states staying as given and a read at the epoch of a
  state returning that state ([#742](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/742)):
  two nodes δ apart make Lagrange basis polynomials of the order of h/δ, which amplify the error of each state, the
  rounding of the epoch of an SGP4 state for instance (the ISS's SGP4 states every 60 s with one 11 ticks after the
  last, given to `AddPropagatedStates`, read 5.1 km off SGP4 before #742's fix, 8.7e-4 m after, the read of the states
  without it). Such a read has the accuracy of the states without the one left out, which a state its rounding did not
  spoil could have bettered where the truncation of a sparse grid dominates (the ISS every 300 s, 26 m at the end
  with a state 0.003 to 0.03 step after the last left out, 1.6 m with it). The rule reads the mean spacing of the 8, so
  it also leaves out states of a dense window given beside a sparse one when both are among the 8 nearest. No output
  of a propagation was that near another, and their reads were unchanged, to the bit. A read strictly inside a window
  whose stencil amplifies the errors of its states by more than 32 (its Lebesgue function at the epoch, the sum of the
  absolute values of its Lagrange coefficients; internal `PropagatedEphemeris.StencilLebesgueBound`) reads a balanced
  stencil instead ([#861](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/861), decided by
  S. Guillet, 2026-12-05): beside a window of a much shorter step given to `AddPropagatedStates`, the 8 nearest states
  lie in the window, on one side of the read, which extrapolated them (the ISS every 60 s with a window over
  [3600, 3660] s every 2, 1, 0.5 and 0.1 s: 0.444 m, 12.5 m, 4.83e3 m and 5.07e11 m off SGP4 before 11.3.0, 8.65e-4 m,
  the floor of the 60 s grid, at 2 to 0.5 s and 8.05e-3 m at 0.1 s since). The balanced stencil takes 4 states on each
  side of the epoch, the other side filling a side that has fewer, each the first state outwards at least
  max(f h̄, β d) from the node before it on its side (d its distance to the epoch, f h̄ the minimum of the rule above),
  ordered by distance; β is the smallest of 1/8, 1/4 and 1/2 whose stencil is within the bound, else the stencil of the
  least amplification is read, the 8 nearest when they have it. The outputs of every propagation stayed well within the
  bound (8.55 at most), so their reads were unchanged, to the bit; windows of mixed steps given to `AddPropagatedStates`
  read better (the random steps of 0.5 to 10 s of #742's tests: 8.0e-2 m before, 9.2e-3 m since). The rule bounds the
  amplification of the errors of the states, not the truncation of a grid too sparse for the motion: where the grid
  itself is metres off (a GTO sampled every 120 to 600 s near its perigee), a balanced stencil spans farther than the
  one-sided stencil it replaces and can read worse locally (up to 8.3 times: 1.6e4 m against 1.9e3 m on a GTO every
  600 s, whose grid reads kilometres off without the window). A read outside a
  window, within the light-time margin of [The trajectory](#the-trajectory), extrapolates the 8 nearest, a dense window
  at the end of the tables included (1.02e3 m 1.28 s past a window every 0.1 s), a known limitation of the tables: a
  propagated spacecraft steps its dynamics there since 12.0.0. A read stays within the tables, a read in a gap between
  their windows throwing (#792, below), where the 8-point polynomial was extrapolated without an error before 11.0.0
  (567 km off 6 min before the first state, 8 282 km 6 min after the last in LEO;
  [#527](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/527), decided by S. Guillet,
  2026-11-17). The windows are immutable arrays read by a binary search: a read takes no lock and sorts nothing, 0.001 to 0.003 ms at 7 000 to
  9 000 states, where the sort of every state at each call took 1.6 to 2.2 ms
  ([#522](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/522); 2 000 reads in one process,
  Linux x64, 2026-11-03, not a benchmark).
- **In covariance mode** the solution carries the covariance (`PropagationSolution.GetCovariance`): at an impulse the
  covariance after the burn, the covariance of its execution error added (`ImpulseManeuver.ExecutionError`). The reads
  of the spacecraft and its SPK carry none (#955; before 12.0.0 every stored state carried its covariance, the state
  before an impulse the covariance at its event).
- **`AddPropagatedStates`** takes one window per call ([#792](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/792),
  decisions 42, 83 to 87 and 89 to 91 of #668, decided by S. Guillet, 2026-11-23), on a spacecraft without a solution
  only (#955, decided by S. Guillet, 2026-12-11: it throws `InvalidOperationException` on one that holds the solution of
  a propagation, whose trajectory the solution is; from 11.0.0 to 12.0.0 its states joined the arcs of the run). When
  the hull of the epochs of a call, closed, meets no window of the tables (touching counts as meeting), its states make
  a new window, inserted in time order; otherwise the windows it meets are merged, so a call over the gap between two
  windows joins them, each state replacing a state at the same epoch. A gap inside the states of one call is not
  detected: give each window its own call. The reads hold at every window end the rule of the ends of the trajectory: a
  read in a gap between two windows throws `InvalidOperationException`, as a read outside them, the light time of a
  corrected read allowed outside each window (an epoch inside a window is read by that window, bit for bit; a corrected
  epoch in a gap within the light time of two windows is read by the nearer, the later one on a tie, decision 91), and a window
  argument that meets a gap is refused up front, by a field-of-view search with `InvalidOperationException` (decision 81
  of #668, lot L6) and by the `ILocalizable` overloads of the conjunction analysis with the same exception (decisions 81 and
  86, lot L7; `ArgumentException` before). A window of one state (a call of one state apart from every window) is read at its exact
  epoch only, any other read throwing as in a gap, and `WriteEphemeris` refuses it with `ArgumentException` (a segment
  needs two epochs); so is a spacecraft given one state only, whose window is that epoch (decision 89: before
  11.0.0 it read the two-body orbit of its initial orbital parameters, at every epoch, its own one included). Only a
  spacecraft without a trajectory and without a TLE reads the two-body orbit, which needs the GM of the observer of its
  initial orbit:
  about an observer whose GM is not finite and above 0 (a Lagrange point, a site, a body without `BODYnnn_GM`), an
  initial `StateVector` is read at its own epoch only, the state itself, and initial Keplerian or equinoctial elements at
  no epoch, their own included, since they have no state without a GM; every other read throws
  `InvalidOperationException` naming its `BODYnnn_GM`, as a `TrackedObject` of such a state does (#863, decided by S. Guillet, 2026-12-05; the error of the eccentricity before,
  [StateVector](state-vector.md#an-observer-without-a-gm)). Decisions 85 and 87 apply to windows separated by a gap.
  Before 11.0.0 the states of every call joined the arc of their epoch, so the windows of two calls made one arc read
  across the gap between them without an error (9.28e9 m off the two-body orbit 1 h 56 min into a gap of 4 h between two
  windows of one hour at 60 s). A propagation, by every path, replaces the tables (the re-arm): before 11.0.0 they were
  merged with the propagated states. `TlePropagator.Propagate` re-arms the spacecraft, the tables dropped, and stores
  nothing (#955; decision 38 of #668, decided by S. Guillet, 2026-11-23: from 11.0.0 to 12.0.0 it stored its samples
  alone, in one arc, and before 11.0.0 added them to the stored states).
- **A TLE spacecraft** reads the solution once a numerical propagation published one, by any path, a
  `CentralBodyPropagator` built directly included (which makes it `IsPropagated` since #583, false before), and SGP4
  otherwise: unpropagated, sampled by `TlePropagator`, which stores nothing on it, or given tables by
  `AddPropagatedStates`, which serve its SPK only (#675; before 11.0.0 it read SGP4 whatever its stored states, and no
  numerical propagation of a TLE ran). The rule is that of every read, `GetEphemeris` from the Earth without aberration
  included (#955, decided by S. Guillet, 2026-12-11: before 12.0.0 that read took the stored states directly, so after
  `TlePropagator` it interpolated its samples, 9.1e-4 m from SGP4 between them for the ISS at 60 s, while every other
  read took SGP4).

**Accuracy across an impulse in 11.0.0**, of the stored states every read interpolated before 12.0.0; since then a read
is the solution itself, and the rows of `spkezr` hold for the SPK (`PropagatedArcsTests`, the worst over Linux x64, Windows and macOS arm64, CI run
41651463194, 2026-11-03, and run 41689602272 for the velocities in SSB mode against the anchored reference; the
cases: #540's LEO, 233.8 m/s at perigee; perigee, plane alignment, combined maneuvers; the chain of four of `ScenarioTests`;
Velocity-Verlet and RK7(8); 1, 10 and 60 s outputs; the paths of `Propagate` and `Scenario`;
the initial frames; SSB mode; the Moon; within ±150 s of each impulse, every 0.25 s and at tc ± 1 µs; against the
solution of the propagation, itself checked against `prop2b` in the two-body cases; and a timed impulse 2.2 µs to 1 s
from an output, on either side):

| Reader | Before 11.0.0 | 11.0.0 |
|---|---:|---:|
| The managed reads, RK7(8) at 1 and 10 s outputs | 23.5 to 1 420 m; 763 m on the chain of four | 6e-9 to 1.7e-8 m; 2.3e-8 m on the chain, their error far from the impulses |
| The same at 60 s outputs (one-sided at the ends of an arc) | 2 120 m to 16.1 km | 3.3e-4 m; 1.8e-2 m on the chain, whose arcs end 7 min apart |
| `spkezr` on the SPK the library writes | 22.4 m to 150 km | the managed reads within 1.2e-3 m (1.1e-3 m on the chain, 1.7e-3 m in SSB mode) |
| The velocity 1 µs before an impulse | 40 to 890 m/s, nearly the whole ΔV | 1.3e-11 m/s managed (RK7(8); 4.9e-12 m/s in SSB mode at 1e-9, 3.8e-12 m/s at 1e-10 and up to 7.7e-12 m/s over step sequences one to 13 ulps of tolerance apart, against the anchored reference below), 8.4e-7 m/s (Velocity-Verlet), 8.5e-7 m/s by `spkezr` (6.3e-7 m/s in SSB mode, anchored), since #569, where the combined maneuvers fire at their apogee (8.0e-7 m/s before) |
| Velocity-Verlet | 18.5 m to 16 km | its own error far from the impulses (0.16 m at 10 s, 33 m at 60 s outputs, the Lagrange of its outputs against its cubic Hermite); 5.9e-4 m at 1 s steps, the label of its event (up to 1e-7 s from the event) |

In SSB mode the solution's dense output carried, before 11.0.0, the noise of the third-body acceleration of the Earth,
which lost about eight digits there (#576), and the RK7(8) step sequence, so the noise, differed per platform: the reads
against the solution, 2.1e-4 to 3.4e-4 m within ±150 s of the impulse and 3.3e-8 to 2.0e-6 m/s at tc − 1 µs over Linux,
Windows and macOS arm64 (CI run 41651463194), were measured, not asserted. With the direct difference near the Earth they
are asserted again: 1.6e-4 m and 5.4e-7 m/s on Linux x64, Windows x64 and macOS arm64 alike at the SSB tolerance of
1e-9 (CI run 44225490669); at 1e-10 since #752, 1.8e-4 m and 4.4e-8 m/s on the three (CI run 46982366452), up to
2.1e-4 m and 3.7e-7 m/s over step sequences one to 13 ulps of tolerance apart (limits twice those). Below 1e-10 these
figures were measured not to tighten: the step control of SSB mode followed a noise floor there (an hour of LEO took
49, 523 and 5 210 steps at 1e-10, 1e-11 and 1e-12 in ICRF, 405, 4 949 and 49 191 in ECLIPJ2000), and each step rounds
the heliocentric position (an ulp of 3.05e-5 m), so the positions between the outputs against the solution reached
2.3e-3 m at 1e-12 in ECLIPJ2000 (Linux x64, 2026-12-02). Since #389 the forces read the Earth at the exact time of the
stage, not at its tick: the floor of the tick is gone for this orbit (20, 27 and 136 steps at 1e-10, 1e-11 and 1e-12 in
ICRF, 23 at 1e-10 in ECLIPJ2000), and since #904 the error of the state is measured relative to the Earth where it
dominates, so the floor of a heliocentric component near zero is gone too (an equatorial LEO on 2024-06-21: 21, 31
and 185 steps at 1e-10 to 1e-12, 157, 1 686 and 17 097 before; [Integrators](integrators.md#key-features)). In SSB mode
a trajectory does not converge below a few millimetres per hour, the rounding of the heliocentric state, so these
tests stay at 1e-10, their limits unchanged. The velocity 1 µs before the impulse is also measured against the anchored reference: the state before the impulse moved back by 1 µs with the closed-form
acceleration of the Sun and the Earth (point masses, kernel GMs, the Earth from the Sun of `spkezr` at the impulse),
whose floor is a few 1e-12 m/s (the roundings of its 1 µs, an ulp of 4.55e-13 s near 2 963 s, and of the heliocentric
velocity, an ulp of 3.64e-12 m/s), the size of the managed figure: 2.6e-12 to 9.1e-12 m/s over 26 step sequences on
Linux x64. The SPK against it is the resolution of the ET doubles (1.2e-7 s) times the acceleration, 8.67 m/s².

### The attitude

`Spacecraft.Frame` gives the attitude of a managed spacecraft: the rotation from the spacecraft frame to ICRF at each
epoch, `vectorIcrf = vectorInSpacecraft.Rotate(q)`, labelled with the spacecraft frame, its source, as
`GetStateOrientationToIcrf` returns it.

- **A propagated spacecraft** reads the attitude timeline of its last propagation, frozen on its solution
  ([Attitudes](attitudes.md#the-attitude-of-a-propagated-spacecraft),
  [#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955), C9, decided by S. Guillet,
  2026-12-11): the identity of ICRF before the first activation; the attitude of an impulse, its front along ΔV, from
  the opening of its thrust window; an attitude law evaluated on the state of the solution at the epoch read, in ICRF,
  about the centre and with the body axes of the run, exact to the solution, `law.ComputeStateOrientation(solution.GetStateVector(t))`
  to the bit. Its coverage is the solution's: a read outside it throws `InvalidOperationException`, but within the light
  time of a corrected read in the spacecraft frame. Before 12.0.0 the propagation sampled each law at the output epochs
  into an attitude record, interpolated by SLERP between its samples (1.5e-3 to 2.1e-3 rad off the law at 60 s outputs on
  an inclined LEO, up to π in roll near the singular direction of a single-vector law, #592), whose first or last
  sample held outside it. A read changes nothing, and reads before, during or after a propagation leave the attitude and
  the CK unchanged ([#523](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/523)).
- **Attitudes added by hand.** `AddStateOrientationToIcrf` adds a discrete attitude to a spacecraft without a
  propagation solution, labelled with the spacecraft frame (`ArgumentException` otherwise): each holds until the next
  one, the first before it, with a zero angular velocity, and one added within 2 µs of another replaces it.
  `ClearStateOrientations` empties them. On a spacecraft that holds the solution of a propagation both throw
  `InvalidOperationException`, and a propagation drops them (#955, C5, decided by S. Guillet, 2026-12-11).
  `GetStateOrientationsToIcrf` and `GetLatestStateOrientationToIcrf`, the lists of the sampled record, are removed
  (#955, C9).
- **Without either** (a spacecraft never propagated, or sampled by `TlePropagator`), the attitude is the identity of
  ICRF, which `Frame.GetStateOrientationToIcrf` and getters such as `GetBoresightInIcrfFrame` return, but which the
  field-of-view search does not take for an attitude: it throws ([Field-of-view search](#field-of-view-search),
  [#682](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/682)). An ephemeris read in the frame
  of a managed spacecraft is rotated by its attitude once it has one; without one the frame is read by name in SPICE, as
  before 11.0.0, which reads the frame kernel and the CK of that id when they are loaded and throws SPICE(UNKNOWNFRAME)
  otherwise ([Frames](frames.md)).
- **The angular velocity** of an attitude law is the central difference of the law over ±0.5 s inside the interval of
  its activation, one-sided within 0.5 s of its ends, zero for a discrete attitude
  ([Attitudes](attitudes.md#the-attitude-of-a-propagated-spacecraft); before 12.0.0 the rate of the interpolation of the
  record, the CK's model). It is returned in the convention of the frames ([Frames](frames.md#angular-velocity)): ICRF
  relative to the spacecraft, in the spacecraft frame. A velocity expressed in the spacecraft frame (`ToFrame`,
  `GetEphemeris`, `GetOrientation`) takes this rotation, v' = R v − (R ω) × r': 7.7e3 m/s for the Earth's centre seen
  from a nadir-pointing LEO (it was 0 before 11.0.0). The rotation alone (the instruments, the field-of-view searches)
  evaluates the law once, without its rate.

A kernel-backed spacecraft reads its frame kernel and its CK through SPICE at every call, and keeps nothing.

### The kernels

- **`WriteKernels(directory, window, step)`** writes the kernels of the spacecraft in one call and loads them (R14 and
  decisions 79 to 81 of #668, decided by S. Guillet, 2026-11-23; the window and the step since 12.0.0, #955 C10,
  `WriteKernels(directory)` before): `<name>.tsc` (the clock), `<name>.tf` (the frame), `<name>_<instrument>.tf` and
  `<name>_<instrument>.ti` for each instrument, `<name>.bsp` (`WriteEphemeris(file, window, step)`) and `<name>.bc`
  (`WriteOrientation(file, window, step)`), each byte for byte what its writer writes, the names as the spacecraft and the
  instruments hold them. It returns a `SpacecraftKernels` handle, whose `Clock`, `Frame`, `Ephemeris`, `Orientation` and
  `Instruments` (`InstrumentKernelFiles`) give the files and whose `Dispose` unloads exactly what the call loaded, once,
  leaving the files on disk; `IsLoaded` is true until then (a user's `UnloadKernels` of the files is not tracked). It
  checks everything before it writes, creates or loads anything: the step and the window first, with the exceptions of
  `WriteEphemeris(file, window, step)` (`ArgumentOutOfRangeException` naming `step` or `window`, `ArgumentException` for a
  window shorter than 2 µs), then with `InvalidOperationException`: a kernel-backed spacecraft; no trajectory (a spacecraft never propagated, or sampled by `TlePropagator`, which stores nothing since
  12.0.0), no arc an SPK can write (an arc of one state), or no attitude (a spacecraft given tables by
  `AddPropagatedStates`: give it attitudes with `SpacecraftFrame.AddStateOrientationToIcrf`, and it is written); a name SPICE cannot read in a kernel variable or that is not a portable file name; a directory that is,
  or lies inside, a loaded directory (whose later load or unload would take the files), or a file it would write that
  SPICE holds, from `LoadKernels`, a live handle or a loaded meta-kernel, through a symbolic link too (decisions 80 and
  102): unload it, or dispose the handle, first. A path longer than SPICE takes throws `ArgumentException` naming
  `directory`. The files are written into a new subdirectory first, the clock kernel loaded only while the CK is
  written, then moved into the directory, replacing files of the same names, and loaded, the clock and the frames
  first; a failure before the move leaves the directory as it was, one during the move can leave a mix of old and new
  files, and a failed load unloads what the call loaded. A load of the directory, or of a directory above it, made while
  the handle lives furnishes nothing for the handle's files and does not take them over: `Dispose` unloads them all,
  and that entry of `GetLoadedKernels` is replaced by its other files; load them again after `Dispose` to keep them.
  It refuses too, with `InvalidOperationException` before anything is written, created or loaded, a spacecraft whose
  frame kernels define a body or frame name that a loaded set of another call defines under another id
  ([#825](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/825), step 8 of
  [#850](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/850)): the instrument `B` of a
  spacecraft `A` and a spacecraft `A_B` both define the body `A_B`, and SPICE would read whichever frame kernel it
  loaded last; the message names both objects, the name and the frame kernel of the set that holds it. The names are
  those of the frame kernels, upper-cased in the invariant culture: a spacecraft `S` defines the body `S` and its frame
  `S_FRAME`, as a frame and as a body, an instrument `I` the frame `S_I`, as a frame and as a body; a body name and a
  frame name are two name spaces. A name counts while SPICE holds, from the call's own load, the frame kernel that
  defines it (the spacecraft's `<name>.tf` for its names, `<name>_<instrument>.tf` for an instrument's): once the handle
  is disposed, or that file unloaded by the user, the second spacecraft is written; the same spacecraft written
  again elsewhere defines its names under the same ids and is written. The codes follow the same rule
  ([#870](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/870), step 8b of #850): a body code
  (`NAIF_BODY_CODE`) or a frame id (`FRAME_<id>_NAME`) of the spacecraft's frame kernels that a loaded set of another
  call defines under another name is refused, so that SPICE does not read the name, and for a frame its class and
  centre, from whichever kernel it loaded last: an instrument given the frame id of another spacecraft (NaifId × 1000)
  or its NAIF id, a spacecraft whose frame id is the NAIF id of another (`-1` and `-1000`), two instruments of two
  spacecraft given one id; the message names both objects, the code and its two names. Two default instrument ids,
  NaifId × 1000 − n, never meet each other nor a frame id, but one can be the NAIF id of another spacecraft (the first
  instrument of `-8`, `-8001`, and a spacecraft `-8001`).

  Two spacecraft can be written into one directory, the first handle alive. A file of the directory that the call would
  replace is checked too, before anything is written, created or loaded
  ([#869](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/869), step 8b of #850, D6 of #850,
  decided by S. Guillet, 2026-12-01): a frame kernel (`.tf`) or an instrument kernel (`.ti`) there must define what the
  call writes in its place, by name, read from its assignments (each frame, `FRAME_<name>` and `FRAME_<id>_NAME`, and
  the frame a TK frame is relative to, `TKFRAME_<id>_RELATIVE`; each body, `NAIF_BODY_NAME` paired with
  `NAIF_BODY_CODE`; each instrument, `INS<id>_…`, with its `INS<id>_FOV_FRAME`), so the same spacecraft written again
  into its directory replaces its own files, its ids changed or not (its instruments added in another order, another
  NAIF id: every file of the set is replaced together), and the
  kernel of another object is refused with `InvalidOperationException` naming the file, what it defines and what the
  call would write: a spacecraft `A_B` written into the directory of a spacecraft `A` with an instrument `B`, whose
  `A_B.tf` (the instrument's frame `A_B`) it would replace with its own frame kernel, leaving `A_B.ti` naming a frame no
  file of the directory defines (before, replaced once the first handle was disposed); or the instrument `X_Y` of a
  spacecraft `S` over the frame kernel of the instrument `Y` of a spacecraft `S_X`, one frame `S_X_Y` relative to
  `S_FRAME` or to `S_X_FRAME`. A file that defines no frame,
  body or instrument is replaced. The other files of the directory, those a later `SpiceApi.LoadKernels` of the
  directory would read, follow the rule of the names and codes of #825 and #870
  ([#873](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/873), D6 of #850 extended to the
  files outside the set, decided by S. Guillet, 2026-12-05): every kernel file of the directory and of its
  subdirectories, symbolic links followed, but the files the call writes and the binary kernels (recognised by their ID
  word, `DAF/`, `DAS/`, `NAIF/DAF`, `NAIF/DAS`, whatever their extension, of which only the first bytes are read), read
  as a text kernel with its `KPL/` header or, without it, a `\begindata` marker (SPICE loads a text kernel without the
  header), must not define a body or frame name of the set under another code, a
  body code or frame id of the set under another name, or an instrument id of the set (`INS<id>_…`) with another
  field-of-view frame. Otherwise the call throws `InvalidOperationException` before anything is written, created or
  loaded, naming the file, the name or code and the two objects: the kernels of an instrument the spacecraft no longer
  has, whose default id an instrument of the set took (a spacecraft written with `CAM`, then with `SPEC` alone, beside
  `<name>_CAM.tf` and `.ti`: a later load of the directory gave one of the two frames the other's angles, whichever
  file SPICE loaded last), or the kernels of an earlier name of the spacecraft under its NAIF id. Nothing is deleted:
  remove the file the message names, or write into another directory. The rule compares names and codes only: the
  same name under the same code is allowed whatever else the file holds, so the frame and instrument kernels of a copy
  of the set in a subdirectory (an archived copy, a scratch subdirectory a killed process left) are accepted even when
  its instrument angles or fields of view differ from those written, and a later load of the directory reads whichever
  copy SPICE loads last.
  An instrument removed is refused only when the set reuses its id; the kernels of one whose id the set does not reuse
  stay in the directory, defining a frame of the spacecraft no instrument has. Nor may another file of the directory,
  whatever its name, be a clock kernel of the spacecraft's NAIF id, an SPK of segments of its NAIF id or a CK of
  segments of its CK frame id (NaifId × 1000)
  ([#916](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/916), D6 of #850 extended to the
  binary kernels and the clock kernel, decided by S. Guillet, 2026-12-07): a text kernel that assigns the SCLK
  variables of its clock (`SCLK_DATA_TYPE_<n>`, `SCLK01_…_<n>`, `SCLK_PARTITION_…_<n>`, n = −NaifId; SCLK Required
  Reading), or a DAF whose summaries hold its id as the body of an SPK segment or the instrument of a CK segment, read
  in managed code from the file record and the chain of summary records (DAF Required Reading), little- or big-endian
  (`LTL-IEEE`, `BIG-IEEE`, which CSPICE reads at run time; a blank format word in the order of the machine), a DAF of
  the oldest ID word (`NAIF/DAF`), which SPICE loads as an SPK or a CK, read as both. The call throws
  `InvalidOperationException` before anything is written, created or loaded, naming the file and the id, once the
  rule of #873 has found nothing (a directory it refuses names the same file as before): the SPK, CK or clock kernel of
  an earlier name of the spacecraft, its frame kernel removed, or of a copy of the set, which a later load of the
  directory reads in place of the set's where SPICE loads it last (an `archive/` subdirectory is loaded after the files
  of the directory, `W` before `a` in ordinal order). No kernel is loaded or opened by SPICE for the check, and only
  the file record and the summary records of a DAF are read: 200 SPKs and 200 text kernels are read in 6.7 to 7.6 ms,
  6.0 to 7.1 ms for the text kernels alone, the difference within the noise of two runs (best of five each, a test run on
  Linux x64, measured 2026-12-07). A file that cannot be read defines
  nothing, and so does a DAF whose file record cannot be read (shorter than a record, an ND or NI that no summary
  record holds, a VAX format), as a load of the directory would fail on it; a chain of summary records cut short (a
  truncated file, a record number or a count no DAF holds, a record read twice) keeps the summaries read before the
  cut, which SPICE reads as it searches the file. A file that `SpiceApi.LoadKernels` does not hand to SPICE (empty, or
  neither `KPL/` nor `\begindata`) is not read; a binary PCK, a DSK or an EK covers no id here; a meta-kernel of the
  tree is read as a text kernel, the files its `KERNELS_TO_LOAD` names not followed. One spacecraft per directory
  remains the simplest layout; the layout stays flat (R14).
  The call is not made during a run on the spacecraft (one run at a time per spacecraft, decision 43),
  which the run guard does not check.

  For a spacecraft `Sat` with an instrument `Cam`, propagated:

  ```csharp
  // Inputs: sat (Spacecraft, propagated, with an instrument Cam), window (Window, within its propagation)
  // Writes out/Sat.tsc, Sat.tf, Sat_Cam.tf, Sat_Cam.ti, Sat.bsp and Sat.bc, the SPK and the CK every 60 s over the window,
  // and loads them
  using (var kernels = sat.WriteKernels(new DirectoryInfo("out"), window, TimeSpan.FromSeconds(60.0)))
  {
      Console.WriteLine(kernels.Ephemeris.FullName);
      foreach (var instrument in kernels.Instruments)
      {
          Console.WriteLine($"{instrument.Instrument.Name}: {instrument.Frame.Name}, {instrument.Kernel.Name}");
      }

      // SPICE reads the spacecraft here: a kernel-backed twin, a CSPICE search, another tool through the files
  }
  // Disposed: the files the call loaded are unloaded, and stay on disk
  ```
- **`WriteEphemeris(file, window, step)`** writes the trajectory over the window, in J2000: the solution of the last
  propagation, or the tables, read at `window.Sample(step, includeEnd: true)`, in the scale of the start of the window,
  its end appended however close, split into arcs at the impulses of the window, the states before and after each
  added ([Impulses, arcs and tables](#the-stored-states-across-an-impulse)) (#955, C10, decided by S. Guillet,
  2026-12-11). Before 12.0.0 the SPK was written at the output states of the propagation, every `OutputStep` from the
  start in the time argument (TT about the Earth), the end in place of a point within a tenth of the step (#741), so the
  files differ from those of 11.x: a TDB or UTC window about the Earth gives a grid that drifts from the former TT grid
  by up to 29 µs a day (a TT window gives its instants), and the end is appended. `WriteEphemeris(file)` writes the
  windows of the tables as they are, and throws `InvalidOperationException` for a spacecraft that holds a solution. One
  segment of type
  9 (Lagrange, unequal steps) per arc (per
  run of an arc of mixed steps, below), in time order, of degree min(7, N − 1) for an arc of N states, the managed reader's window of 8 states; at an impulse the
  later segment, the state after it, is the one SPICE reads, and 1 µs before it the earlier one, the state before. The
  file is written by the library's managed DAF writer (`LTL-IEEE`), in SSB mode and about any central body alike;
  CSPICE's `spkw09_c`, fed the same segments, writes the same file, byte for byte, up to 24 segments (one summary
  record); from 25 on, where CSPICE appends each new summary record after the data, the same summaries and data, a full
  summary record followed by an empty one, so that CSPICE can append to the file (`spkopa`). An arc whose states are one
  TDB second of the file (an impulse within the resolution of the double, 1.2e-7 s in 2024, of the start or the end of
  the propagation) cannot be a segment and is left out: SPICE reads there the neighbouring segment. A segment holds the
  states of its arc but those near another
  ([#858](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/858), decided by S. Guillet,
  2026-12-05): in one pass in epoch order, a state nearer the last state written than a twentieth of the mean spacing of
  its 8-state index window, or of the same TDB second of the file as the last state written, is left out. The window is
  the one SPICE's type-9 read (`spkr09`) interpolates around the state, the indices i − 4 to i + 3 shifted to stay
  inside the arc, taken on the arc, not on the written one. The first and the last state of an arc are never left
  out, the last taking the place of the last state written when they are near, so that the segment covers the arc. SPICE chooses its 8 states by index and cannot leave out the farther state of a near pair at each read as the
  managed read does (#742): before, the ISS's SGP4 states every 60 s with one 11 ticks after the last read 6.8 km off
  SGP4 in SPICE (73 m with one 100 µs after it, 0.30 m with one 11 ticks after the state at +1800 s), and states 1 or 2
  ticks apart that round to one double of the file threw `ArgumentException` ("not strictly increasing"). A pair left
  out then reads within the error of the states, not bit for bit (9.6e-4 m and 1.2e-6 m/s off SGP4 in those
  cases, the managed read 8.7e-4 m; at a stored epoch left out SPICE interpolates the others where the managed read
  returns the state). A pair at or just beyond a twentieth is written, and both reads amplify its error, SPICE's up to
  about 4 times the managed read's: with a state 2.6 s after the one at +1800 s, beyond the 2.57 s of the cut, SPICE
  reads 5.6e-3 m off SGP4, the managed read 1.5e-3 m (with one left out 2.55 s after it, 9.1e-4 m). A dense cluster may
  leave in the file a pair nearer than a twentieth of the window SPICE reads, since the window is taken on the stored
  arc: four states 0.6 s apart after the one at +1800 s write it and the one at +1801.8 s, which SPICE reads 8.0e-3 m
  off SGP4 (7.1 m before; the managed read 6.3e-3 m). An arc of three states may become an arc of two, read linearly, as
  the managed read reads it; an arc of mixed steps may lose states at the edges of its dense part, where its 8 states
  mix both steps (two hours of 60 s states with 59 at 1 s inside one step write 178 of their 180 states, the first at 1
  s and the 60 s state after the last one left out), where the managed read leaves none out. The grid of a call holds
  such a pair only at its end, appended however close to the last point of the grid: the end then takes the place of
  that point. The states of the tables stay as given.
  An arc of mixed steps is written as several segments
  ([#915](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/915), decided by S. Guillet,
  2026-12-07). SPICE's type-9 read interpolates the 8 states of a segment chosen by index, the epoch between the middle
  two (indices j − 4 to j + 3, shifted to stay inside the segment), not the 8 nearest: beside a window of a much shorter
  step it read the states of one side and extrapolated them, as the managed read did before #861 (the ISS every 60 s
  with a window over (3600, 3660) s every 0.5 and 0.1 s: 6.2e-3 m and 2.85e3 m off SGP4; 4.29e3 m with a second window
  of 0.1 s one step after the first). The writer measures each window as the managed read measures its stencil, by its
  Lebesgue function, against the same bound of 32 (internal `PropagatedEphemeris.StencilLebesgueBound`), at the 7
  eighths of each step between two states. An arc whose every window is within the bound is one segment, as before:
  the arcs of the output grids of 11.x were (8.49 at most), and so is any grid of one step whose first and last steps
  are 0.1 to 1.1 step (12.6). Another is cut into runs of consecutive
  states, each one segment that covers it, two runs sharing the state between them, which SPICE reads in the later
  segment: a run takes the next state as long as every window of its segment stays within the bound, a run of one step
  whatever its bound. Beyond its coverage, the interval of its summary, a segment holds the states of the arc outside
  the run that its windows read, nearest first, each at least 0.9 of the run's step at that end from the one before it
  (internal `Kernels/SpkSegmentation`): the windows at the ends of a run read its neighbours thinned to its own step, the
  grid that continues across a dense window, so that a single step between two dense windows reads as the grid (3.9e3 m
  off SGP4 with a segment of its two states alone). SPICE never reads such a state alone, and `spkw09_c`, given each
  segment with its coverage as `first` and `last`, writes the same file, byte for byte. The same cases then read 7.8e-4 m
  (the floor of the 60 s grid, as the managed read) and 9.1e-3 m off SGP4, and 9.1e-3 m with the second window, where
  the managed read reads 1.1e-2 m, the worst in the step that #858's thinning leaves at the edge of the window.
  Where those states leave a segment fewer than the 8 of SPICE's window, at an end of the arc whose few sparse steps
  border a denser part, which has no 8 states of comparable steps, the segment holds the guards of the managed read's
  balanced stencil about the middle of its run
  ([#933](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/933), decided by S. Guillet,
  2026-12-09): on each side, outwards, each the first state at least β d from the one before it, d its distance to the
  middle of the run, β the smallest of 1/8, 1/4 and 1/2 whose windows over the run are within the bound, else the one of
  the least amplification, the segment's degree one less than its states where they are fewer than 8. One 60 s step
  after 30 s of the ISS's states every 0.1 s reads 1.2 m off SGP4 (3.6e10 m in one segment; the managed read 69 m), two
  such steps 0.11 m (the managed read, which chooses its stencil per epoch, 4.2 m), three 9.6e-3 m (0.88 m), one step
  before such a window at the start of the arc 1.2 m (69 m), and two 4.5 m (4.2 m), at most 1.05 times the managed
  read. 11.3.1 halved the fraction of the run's step until the segment held 8 states, which took the dense states next
  to the run and read the sparse steps as an extrapolation of them: 55 m and 117 m for one and two steps after the
  window, from 4e-4 to 28 times the managed read over those cases. Two cases read worse than in 11.3.1, where its
  extrapolation happened to fall close: two steps before such a window at the start of the arc 4.5 m (3.1e-3 m in
  11.3.1) and two steps after 30 s of states every 1 s 0.11 m (4.5e-3 m), the rule choosing the guards whose
  amplification is bounded, not those of the least error, within 1.05 times the managed read. As for the managed read, the
  rule bounds the amplification of the errors of the states, not the truncation of a grid too sparse for the motion:
  on a GTO sampled every 60 to 600 s near its perigee, whose states are exact, the segments read as the grid alone or
  better, where one segment, which extrapolated the window from both sides, could read closer (up to 7.5 times:
  1.1e3 m against 1.4e2 m beside a window every 10 s at the perigee of a GTO every 300 s, whose grid alone reads 2.0e3 m
  off). Steps graded by a factor of 3 inside an arc stay one segment, but not within the 8 states of an end of the arc,
  where the window cannot be centred: that end is a segment of its own.
  `SpiceApi.WriteEphemeris`, the raw writer, writes every state it is given, as `spkw09_c`. The file is built and
  checked before an existing file is unloaded and replaced, so that a refused write leaves it as it was; the new one is
  left unloaded, as before. Before 11.0.0 the native writer wrote one segment of degree
  15 across every impulse, of type 8 for equal steps (SSB mode, other central bodies); `Star` and `Site` keep it.
- **`WriteOrientation(file, window, step)`** writes the attitude over the window as a type-3 CK in J2000, one interval,
  at its nodes (#955, C10): for a propagated spacecraft the attitude in force at the start of the window, each
  activation of its timeline inside the window, each epoch of `window.Sample(step, includeEnd: true)` inside the
  interval of an attitude law, more than 2 µs from its ends, and the law 1 µs before the discrete change that ends that
  interval, each the law itself (#955, C9), the last rotation held at the end of the window, an activation within 2 µs
  before the end one epoch with it; for a spacecraft given
  attitudes by hand, the one in force at the start of the window, each of them inside it and the one in force at its
  end, each within 2 µs of an end one epoch with it. At each node the C-matrix, J2000 to the spacecraft frame (the
  conjugate of the rotation, as `ckw03_c` takes it), with the angular velocity of the spacecraft relative to J2000, in
  J2000 (the rate of the law, zero for a discrete attitude); before each other discrete change, the earlier attitude
  repeated 1 µs before it. The CK then gives the library's attitude at its nodes and over a discrete attitude, but over
  that microsecond, where it turns to the new attitude (up to 0.79 rad in the tests), and between the nodes of a law the
  SLERP of the law, off it by a residual that grows as the square of the step
  ([Attitudes](attitudes.md#the-attitude-of-a-propagated-spacecraft)). `WriteOrientation(file)` writes the attitudes
  added by hand, and throws `InvalidOperationException` for a spacecraft that holds a solution. The
spacecraft clock kernel must be loaded. `InvalidOperationException` for a kernel-backed spacecraft or one without an
  attitude: never propagated numerically, or sampled by a `TlePropagator`, which records no attitude; its message names
  `SpacecraftFrame.AddStateOrientationToIcrf`, which gives it one (#546).
- **The frame kernels** (`SpacecraftFrame.Write`, `Instrument.WriteFrame`) put the upper-cased names in kernel
  variable names, `FRAME_<SPACECRAFT>_FRAME` and `FRAME_<SPACECRAFT>_<INSTRUMENT>`, which SPICE reads with the rules of
  the Kernel Required Reading ("Variable Name Rules"): no blank, comma, parenthesis, '=' or TAB, and 32 characters at
  most, counted in the bytes of the file (UTF-8); a quote, which ends the string values the names are also written in,
  is refused too. A name outside the rule throws `InvalidOperationException` and nothing is written (#676; before, the
  FK was written and `LoadKernels` rejected it): 20 ASCII characters at most for a spacecraft, 25 for a spacecraft and an
  instrument together; `-`, `.`, `/` and non-ASCII letters are accepted within the 32 bytes. The instrument kernels
  (`Instrument.WriteKernel`) name the instrument frame, `<SPACECRAFT>_<INSTRUMENT>`, in the string
  `INS<id>_FOV_FRAME`, and check the instrument FK's variable by the same rule: a quote ended that string, which SPICE
  rejected at `furnsh_c` (SPICE(TYPEMISMATCH)), and a blank or a longer name named a frame no FK can define. The text
  kernel writers (`Clock.Write`, `SpacecraftFrame.Write`, `Instrument.WriteFrame`, `Instrument.WriteKernel`) unload a
  file they replace, as `WriteEphemeris` and `WriteOrientation` do, and leave the new one unloaded, so that a later
  `LoadKernels` reads it (decision 103 of #668; before 11.0.0 SPICE went on reading the replaced content).
- **The encoded SCLK.** The CK's epochs are the spacecraft clock of the library, counted from 1957 at the resolution
  of its `Clock`, 65 536 ticks per second by default: for that clock a double whose spacing is 2.4e-7 s up to 2025-01-19 03:13 TDB and 4.8e-7 s from then to 2093. It is the floor of the
  attitude read from the CK.
- **Accuracy** (CSPICE N0067 in the test process on the kernels the library writes, against the closed forms of the
  attitude laws on the solution of the propagation, never on the SPK the library wrote; 8 attitude cases, Velocity-Verlet
  and RK7(8), the six inertial frames, the scenario path in three frames, SSB mode (RK7(8) at 1e-9, 1e-10 since #752), an epoch after
  2025-01-19, `AttitudeRecordTests`; the worst over Linux x64, Windows x64 and macOS arm64, CI run 41522747911,
  2026-11-02, the same on the three: the whole grid on Linux, the case of each worst on the three; the rows of the
  attitude, its rate and the spacecraft frame since 12.0.0 measured again on the three, CI run 48950695632, 2026-12-12):

  | Quantity | Worst |
  |---|---:|
  | The library's attitude against the closed form of its law, at every epoch (since 12.0.0, #955 C9: the law on the solution) | 7.5e-16 rad (macOS arm64; 7.2e-16 rad on Linux and Windows), SSB mode included |
| The library's attitude against `pxform` on its CK at its nodes and over a discrete attitude, outside the 1 µs before the changes (since 12.0.0, where the CK holds the law; 6.1e-10 rad in 2024 and 1.3e-9 rad in 2026 before, the SLERP of the same samples read between them) | 1.0e-15 rad |
  | The instrument axes against `pxform(instrument, J2000)`, at the nodes of the CK | 1.2e-15 rad (6.1e-10 rad and 1.3e-9 rad before 12.0.0) |
  | The CK at its nodes against the law | 1.3e-15 rad; 3.5e-12 rad in SSB mode, where the reference state relative to the Earth is the difference of two states 1.5e11 m from the Sun |
  | The CK between its nodes, against the law (the interpolation residual at a grid of 10 s; the attitude read before 12.0.0) | 5.7e-5 rad; 5.9e-5 rad for the TRIAD after an impulse, a law sampled since #539 (the same on Linux, Windows and macOS arm64, CI run 42021804663) |
  | A discrete attitude against its closed form | 4.8e-16 rad; 3.5e-12 rad in SSB mode, 4.0e-16 rad since the TRIAD after an impulse is a sampled law (#539; CI run 46982366452) |
  | The angular velocity against the rate of the law (its closed form over 0.1 s), the library's and the CK's alike | 1.0e-6 rad/s, one-sided within 0.5 s of the ends of an interval (2.3e-5 rad/s before 12.0.0, the rate of the interpolation) |
  | The stored states of 11.x against the solution rotated to ICRF by `pxform`, at the outputs (since 12.0.0 a read is the solution rotated to ICRF) | 0, in every frame and in SSB mode |
  | The positions between the outputs against the solution (RK7(8), whose dense output resolves them; the reads of the stored states of 11.x, the solution itself since 12.0.0) | 1.3e-8 m; 7.1e-4 m in SSB mode; across an impulse, 1.2e-8 m (CI run 41651463194, the worst on Linux, in the Validation category); in SSB mode across an impulse 4.1e-4 m, asserted since the direct difference near the Earth (#576; measured, not asserted, before 11.0.0). In SSB mode at 1e-10 (#752), 2.2e-4 m, 3.3e-4 m across an impulse (CI run 46982366452, the three platforms; up to 4.0e-4 m over step sequences one to 13 ulps of tolerance apart, the TRIAD factories of #677 included); 2.3e-3 m at 1e-12, where the step control follows the noise floor of SSB mode (#389) and the rounding of the heliocentric position accumulates over 10 to 100 times more steps |
  | The state relative to the Earth in the spacecraft frame (`GetEphemeris`) against `spkezr` in that frame, at the nodes of the CK | 5.3e-4 m, 6.1e-7 m/s (2024); 4.6e-4 m, 5.3e-7 m/s (2026); 5.9e-5 m, 1.2e-7 m/s in SSB mode, 1.8e-3 m and 6.2e-7 m/s across an impulse (the agreement of the SPK with its states; before 12.0.0, at every epoch, 3.9e-3 m and 1.0e-5 m/s, 8.8e-3 m and 2.1e-5 m/s in 2026, the floor of the CK times the distance; 2.3e-2 m and 1.4e-3 m/s with the type-8 segment of the native writer before 11.0.0) |
  | The managed occultation of the Sun by the Earth from GALACTIC, against its ICRF twin and `gfoclt` on the SPK | within one tick (100 ns); 4.0e-7 s |

  The angular velocity of the CK at its nodes is the rate of the law, the central difference of the law over ±0.5 s
  (#955, C9), linear between them in the CK's model. Two further figures are agreements, not accuracies: the library's
  angular velocity against `xf2rav` of `sxform` on the CK it wrote with that rate, at its nodes, 2.3e-18 rad/s (9.9e-13
  rad/s before 12.0.0, between them), and its positions against `spkezr` on its SPK, two interpolations of the same
  states in 11.x, 7.4e-4 m (1.8e-3 m in SSB mode on the three platforms, CI run 41651463194; 2.3e-2 m with the type-8
  segment of the native writer before 11.0.0); across an impulse, one-sided at the ends of the arcs, 7.8e-4 m (2.6e-3 m
  in SSB mode, 1.7e-3 m at 1e-10 since #752 on macOS arm64, 1.6e-3 m on Linux and Windows, CI run 46982366452; the worst
  on Linux, in the Validation category, CI run 41651463194; these cases were excluded before 11.0.0, #540).

  Between its nodes the CK is the SLERP of the law, off it by a residual that grows as the square of the step of the
  call (`OutputStep` before 12.0.0): on the orbit of the tests (a = 6 778 km, e = 0.001,
  i = 51.6°, the TRIAD of an instrument, the worst of its attitudes without an impulse) 5.7e-7, 5.7e-5 and 2.1e-3 rad at
  1, 10 and 60 s, the TRIAD after an impulse 5.9e-5 rad at 10 s, a nadir attitude 4.0e-7 and 1.4e-3 rad at 1 and 60 s;
  near the opposite of the body axis a single-vector law turns its roll by a full turn that the nodes cut across (π in
  roll and 1.037° off nadir in #592's case at 60 s). The attitude the library reads is the law itself, without that
  residual since 12.0.0 ([Attitudes](attitudes.md#the-attitude-of-a-propagated-spacecraft)).

### The step of the kernels

The step of `WriteEphemeris(file, window, step)`, `WriteOrientation(file, window, step)`, `WriteKernels(directory,
window, step)` and `CosmographiaExporter.ExportAsync(scenario, directory, step)` is the one setting that fixes the
accuracy of the files, of the files alone: every read of the spacecraft takes the solution, exact to the integrator
([The trajectory](#the-trajectory)). No step is chosen by default (#955, C10, decided by S. Guillet, 2026-12-11); a step
chosen to bound the error of the SPK can come later, in its own issue.

The error of the SPK written at a step, read by SPICE every 7.3 s over a day against `PropagationSolution.GetStateVector`
(type 9, degree 7, the managed writer; 24 h, EGM2008 10×10, the Moon and the Sun, RK7(8) at 1e-9; measured for the
design of #955 at `main` bee2639 on a shared 4-core Linux x64 container, the SPK of the output states at that step,
the file this writer writes):

| Case | 10 s | 30 s | 60 s | 120 s | 300 s | 600 s |
|---|---:|---:|---:|---:|---:|---:|
| LEO | 1.2 mm | 1.2 mm | 1.2 mm | 3.0 cm | 20 m | 3.9 km |
| LEO, NRLMSISE-00 drag and SRP | 1.2 mm | 1.2 mm | 1.2 mm | 3.0 cm | 20 m | 3.9 km |
| GEO | 0.50 mm | 0.50 mm | 0.50 mm | 0.50 mm | 0.53 mm | 0.51 mm |
| HEO, e = 0.74 | 1.3 mm | 1.3 mm | 4.1 cm | 6.5 m | 1.5 km | 26 km |

The floor of 0.4 to 1.3 mm is not the interpolation's: it is the resolution of a time held in double seconds from
J2000, the epochs of the file, 1.2e-7 s at 8e8 s, 0.9 mm at 7.6 km/s. Above the floor the error grows as the eighth
power of the step. Choose the step from the orbit: in LEO 60 s keeps the floor; a HEO needs 30 s or less near its
perigee. The CK interpolates the law between its nodes by SLERP, its residual growing as the square of the step
([Accuracy](#the-kernels), 5.7e-5 rad at 10 s for the TRIAD of the tests).

`SpiceApi.ReadOrientation` and `SpiceApi.WriteOrientation` are the raw C-matrix pair of `ckgpav_c` and `ckw03_c`
([SpiceApi](spice-api.md#orientation-kernels)); a CK segment without angular velocity is read by `ckgp_c`, with a zero
angular velocity (#714), and where several segments cover an epoch the record is that of the segment of highest priority,
`ckgp_c`'s in a fresh process whatever the calls before, with `ckgpav_c`'s rate when it holds one (#724). `ReadOrientation` of a CK written by 11.0.0 returns the C-matrix of the
attitude.

**CKs written before 11.0.0** hold the inverse of the attitude (3.14 rad off for a nadir attitude), in the initial frame
of the propagation, interpolated across the discrete changes (107.5° on the case of #534): every reader, SPICE,
Cosmographia, `ReadOrientation` and a kernel-backed spacecraft, reads them as before. They cannot be repaired from their
content: regenerate them by propagating again. SPKs written before are right (in the initial frame, which SPICE
converts) away from the impulses; across an impulse they interpolate through the jump of the velocity, by up to 150 km
near a 635 m/s burn (#540): regenerate them. A CK of the identity attitude from ICRF is unaffected.

**Not covered.** `TlePropagator`, which `Spacecraft.Propagate` does not use, records no attitude: its SPK is written (in
J2000), its CK is not (`InvalidOperationException`), nor its set of kernels by `WriteKernels`, until the spacecraft is
given attitudes by `SpacecraftFrame.AddStateOrientationToIcrf` after the run.

## Components

### Engine

| Property | Description |
|----------|-------------|
| `Name` | Engine name, unique among the engines of its spacecraft |
| `Model` | Engine model identifier, informational; null when none was given |
| `SerialNumber` | Serial number, informational; null when none was given |
| `Isp` | Specific impulse (s): finite and above 0 |
| `FuelFlow` | Fuel mass flow rate (kg/s): finite and above 0 |
| `Thrust` | Computed thrust (N) |
| `FuelTank` | Associated fuel tank; a maneuver on the engine is propagated with the spacecraft that holds this tank, and with no other (#676, #586) |

```csharp
// Inputs: tank (FuelTank)
var engine = new Engine("MainEngine", isp: 366.0, fuelFlow: 0.5, fuelTank: tank,
    model: "RS-25", serialNumber: "SN001");
```

### FuelTank

| Property | Description |
|----------|-------------|
| `Name` | Tank name, unique among the tanks of its spacecraft |
| `Model` | Tank model identifier, informational; null when none was given |
| `SerialNumber` | Serial number, informational; null when none was given |
| `Capacity` | Maximum capacity (kg): finite and above 0, checked first |
| `InitialQuantity` | Initial fuel quantity (kg): finite, from 0 (an empty tank, whose first burn throws `InsufficientFuelException`) to the capacity |
| `Quantity` | Current fuel quantity (kg) |

```csharp
var tank = new FuelTank("MainTank", capacity: 1000.0, initialQuantity: 800.0,
    model: "FT-100", serialNumber: "SN001");
```

### Instrument

| Property | Description |
|----------|-------------|
| `NaifId` | NAIF instrument ID: negative, not the spacecraft frame's id NaifId × 1000, which the instrument FK would define relative to itself (SPICE(BADFRAMESPEC2), #676), and not the spacecraft's NAIF id on a managed spacecraft ([#870](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/870)); NAIF's convention is NaifId × 1000 − n, n from 1 to 999 (NAIF IDs Required Reading, "Instruments"), the default of the `Add*Instrument` methods |
| `Name` | Instrument name, unique on its spacecraft on its invariant upper-cased form, and not `FRAME` in any case on a managed spacecraft, whose own frame is `<SPACECRAFT>_FRAME` ([#812](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/812)) |
| `Model` | Instrument model identifier, informational (no kernel reads it); null when none was given |
| `FieldOfView` | Half-angle in the plane of the boresight and the reference vector, the IK's `FOV_REF_ANGLE` (rad): finite and positive |
| `CrossAngle` | Half-angle across that plane, the IK's `FOV_CROSS_ANGLE` (rad): finite and positive ([#715](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/715)); `EllipticalInstrument` and `RectangularInstrument` |
| `Shape` | `InstrumentShape` (Circular, Rectangular, Elliptical) |
| `Boresight` | Boresight direction in instrument frame: finite components, a non-zero magnitude |
| `RefVector` | Reference vector in instrument frame: finite components, a non-zero magnitude, not parallel to the boresight (b × r ≠ 0) |
| `Orientation` | Instrument orientation relative to spacecraft: the Euler angles (x, y, z), in radians, about the axes 1, 2, 3 of the frame kernel ([Instrument orientation](#instrument-orientation)) |
| `RotationToSpacecraft` | The rotation from the instrument frame to the spacecraft frame of `Orientation`, `vectorInSpacecraft = vectorInInstrument.Rotate(q)` |

| Method | Description |
|--------|-------------|
| `IsInFov(Time, ILocalizable, Aberration)` | Whether the center of the target is in the field at an epoch: the `POINT` condition of CSPICE's `fovtrg`, with the corrections of the search |
| `FindFieldOfViewWindows(Window, ILocalizable, FieldOfViewSearchOptions)` | The windows where the target is in the field, labelled in the scale of the search window's start: those of CSPICE's `gftfov` ([Field-of-view search](#field-of-view-search)) |
| `GetBoresightInSpacecraftFrame()` | Transform boresight to spacecraft body frame |
| `GetRefVectorInSpacecraftFrame()` | Transform reference vector to spacecraft body frame |

#### Adding an instrument

`AddCircularInstrument`, `AddEllipticalInstrument` and `AddRectangularInstrument` build the instrument, list it in
`Instruments` and return it, typed as its shape: `var camera = spacecraft.AddCircularInstrument("Camera", 0.1,
Vector3.VectorZ, Vector3.VectorX);` (decision 72 of #668, decided by S. Guillet, 2026-11-23). They are the only way to
build an instrument: the constructor of `Instrument` is `private protected` since 11.0.0, so every instrument is one of
the three library shapes, under the rules below, and the kernel writers write it.

- **The orientation** is zero by default: the instrument frame is the spacecraft frame.
- **The NAIF id** is optional. By default it is the smallest free NaifId × 1000 − n, n from 1 to 999 (NAIF IDs Required
  Reading, "Instruments"), that is an `int` (n up to 648 at NaifId -2147483): -1001001 for the first instrument of
  -1001, then -1001002, the gaps the given ids leave filled first. When none is left, the call throws
  `InvalidOperationException`: pass `naifId`. A given id outside the convention is accepted (mission kernels use them),
  but not the spacecraft frame's id, NaifId × 1000 (`ArgumentOutOfRangeException`, #676), nor the id of another
  instrument of the spacecraft (`ArgumentException` naming `naifId`), nor, on a managed spacecraft, the spacecraft's NAIF
  id ([#870](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/870), step 8b of
  [#850](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/850): both frame kernels would map
  that body code, the instrument's to `<SPACECRAFT>_<INSTRUMENT>`, SPICE naming the spacecraft from whichever it loads
  last; `ArgumentException` naming `naifId`; before, accepted). A default id writes the kernels of the same id
  given explicitly, byte for byte. The ids of the instruments of other spacecraft are checked where their kernels meet:
  `WriteKernels` and the Cosmographia export (below).
- **A kernel-backed spacecraft requires the id** (decision 73 of #668): `gftfov` reads the instrument kernel loaded under
  it, and a default id could read another instrument of the mission's kernel. Without one the call throws
  `ArgumentNullException` naming `naifId`.
- **The name** is unique on the spacecraft on its invariant upper-cased form (decision 74 of #668): "Cam" and "CAM" both
  write the kernel variable `FRAME_<SPACECRAFT>_CAM`, and the same file on a case-insensitive file system, so the second
  throws `ArgumentException` naming `name`. The writers upper-case the names in the invariant culture too, whatever the culture of the thread (#798, decision 101 of #668).
  Nor is it `FRAME`, in any case ([#812](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/812),
  step 8 of [#850](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/850)): the instrument frame
  `<SPACECRAFT>_FRAME` would be the spacecraft's own frame, which both frame kernels would define under two ids, SPICE
  reading whichever it loads last; `ArgumentException` naming `name`. A kernel-backed spacecraft, whose frame kernel the
  library does not write, takes the name. Before, the name was accepted.
- **The model** is optional and informational: it reaches no kernel.

The checks of the id and the name run in that order before the instrument is built, so a rejected call adds nothing.
Before 11.0.0 the three methods returned nothing and took `(naifId, name, model, fieldOfView, ...)`, the id and the
model required, a second name differing in case only accepted, and a subclass of `Instrument` outside the library could
build an instrument none of these rules covered.

The constructor, so `AddCircularInstrument`, `AddEllipticalInstrument` and `AddRectangularInstrument`, throws
`ArgumentException` naming the parameter for the fields CSPICE's `getfov` rejects on the kernel the library writes, or
cannot read ([#707](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/707)): a boresight or a reference vector with a component that is not finite or a magnitude of 0
(SPICE(ZEROBORESIGHT); `boresight` checked first), a reference vector parallel to the boresight, |b × r| = 0 on the
given vectors as `getfov` tests it (SPICE(BADREFVECTORSPEC)), and a field of view that is not a finite positive number;
`AddEllipticalInstrument` and `AddRectangularInstrument` throw `ArgumentOutOfRangeException` naming `crossAngle` for a
cross angle that is not a finite positive number: SPICE cannot read a NaN or an infinity in the kernel, and a cross angle
of 0 is a field of no width, which CSPICE's `gftfov` rejects (SPICE(DEGENERATECASE): consecutive boundary vectors of the
rectangle with a zero cross product, a semi-axis of the ellipse of zero length) or, for an ellipse whose computed
semi-axis rounds to a non-zero length, searches as a segment ([#715](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/715); before, it was accepted and the library's
searches threw). A reference vector off the boresight by any non-zero cross product is accepted, as `getfov` accepts it. The bound of the
angular radius, π/2 − 1e-6, is checked by the search. The three methods throw `ArgumentException` naming `orientation`
for Euler angles with a component that is NaN or infinite ([#715](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/715)): such an angle has no rotation, and SPICE cannot
read it in the frame kernel (`ANGLES = ( NaN,0,0 )`, SPICE(NUMBEREXPECTED) when it is loaded); before, the instrument
was built with a NaN `RotationToSpacecraft` and NaN spacecraft-frame getters.

#### Instrument orientation

`Orientation` holds the Euler angles (x, y, z), in radians, of the frame kernel the library writes for the instrument
(`WriteFrame`): `TKFRAME_<id>_ANGLES = (x, y, z)`, `TKFRAME_<id>_AXES = (1, 2, 3)`, `UNITS = 'RADIANS'`, relative to
the spacecraft frame. NAIF's Frames Required Reading defines them in "Defining a TK Frame Using Euler Angles"
(https://naif.jpl.nasa.gov/pub/naif/toolkit_docs/C/req/frames.html): "If M is the matrix that converts vectors relative
to the TK frame to the RELATIVE frame by left multiplication, then the angles and axes must satisfy the following
relationship: M = [angle_1]<sub>axis_1</sub> [angle_2]<sub>axis_2</sub> [angle_3]<sub>axis_3</sub> where the symbol
[ A ]<sub>i</sub> stands for a rotation by the angle A about the i'th axis". Its matrices of [A]<sub>i</sub> are the
rotations of the frame, the transposes of the rotations of a vector by A. So `pxform(instrument, spacecraft)` = [x]1 [y]2 [z]3 = `eul2m(x, y, z, 1, 2, 3)`: a vector of the
instrument frame is rotated by −z about Z, then by −y about Y, then by −x about X, into the spacecraft frame.
`RotationToSpacecraft` is that rotation; the managed field-of-view path, `GetBoresightInSpacecraftFrame`,
`GetRefVectorInSpacecraftFrame`, and the attitudes built from an instrument (`TriadAttitude`,
`InstrumentPointingToAttitude`) all use it, so they agree with SPICE reading the frame kernel (#524).

The angles are finite ([#715](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/715)), and any finite angle is accepted. SPICE reads each angle from the text of the
kernel, the shortest decimal that reads back to the same double, and converts it with `CONVRT`; both can move it by a
few ulps, so SPICE's frame and `RotationToSpacecraft` differ by up to 1.8e-15 rad for angles within [−2π, 2π], and by
more for large angles (1.6e-2 rad near 1e13, 0.268 rad at 1e300; measured with CSPICE N0067 on 20 000 angles per
decade, #715; every finite angle accepted, decided by S. Guillet, 2026-11-17). Give angles within a few turns.

#### Field-of-view search

`FindFieldOfViewWindows` finds the windows when a target is in the field of view of an instrument, its spacecraft the
observer. It computes what CSPICE's `gftfov` computes.

```csharp
// Inputs: spacecraft (Spacecraft), window (Window), earth (CelestialBody)
var camera = spacecraft.Instruments.First();
var windows = camera.FindFieldOfViewWindows(window, earth, new FieldOfViewSearchOptions
{
    Step = TimeSpan.FromSeconds(60.0), Aberration = Aberration.LT, TargetShape = ShapeType.Ellipsoid, TargetFrame = new Frame("ITRF93")
});
```

**The field.** The field of the instrument kernel: `FieldOfView` is the half-angle in the plane of the boresight and the
reference vector, `CrossAngle` the half-angle across it (`getfov`). The reference vector is made perpendicular to the
boresight, as `getfov` does, and the axes are read at each epoch through the spacecraft's attitude.

**The condition.**

| Field \ target | `ShapeType.Point` | `ShapeType.Ellipsoid` |
|---|---|---|
| Circle | the direction of the center within the cone of half-angle `FieldOfView` | the apparent disc of the ellipsoid overlaps the field, partly or whole |
| Ellipse | the ray through the plane at unit distance along the boresight within the ellipse of semi-axes tan `FieldOfView` and tan `CrossAngle` | the same |
| Rectangle | the ray within the rectangle of half-sides tan `FieldOfView` and tan `CrossAngle` | a ray of the pyramid meets the ellipsoid in front of the observer |

An ellipsoid target is the triaxial ellipsoid of the radii of a `CelestialBody` (`BODYnnn_RADII`), oriented by
`FieldOfViewSearchOptions.TargetFrame` (the target's own frame when null) at the light-time corrected epoch; a null
`TargetShape` is an ellipsoid for a body with radii and a point otherwise. The frame is used as given, without a check of its center; `gftfov`
requires a body-fixed frame centered on the target. It is ignored for a point, as `gftfov` ignores it.

**Two paths.**

- **CSPICE.** When the instrument's spacecraft and the target both come from the kernels, `gftfov` searches, with the
  instrument and frame kernels loaded under the instrument's NAIF identifier, and its convergence tolerance of 1 µs.
- **Managed.** Otherwise the library searches: a propagated spacecraft or a spacecraft from a TLE, a kernel-backed
  spacecraft with a propagated spacecraft as target, a site given by its coordinates, or a star. It reads the states and
  the orientations, and never writes a kernel. The margin of the target in the field, continuous, positive in view and
  zero at the contact, is sampled at every step; between three samples that show an extreme not reaching zero, the
  extreme is searched, and Brent's method locates each zero to 1 µs, `gftfov`'s tolerance. For a circle or an ellipse
  against an ellipsoid, the margin is `gftfov`'s construction, an ellipsoid whose limb is the cone of the field, and the
  overlap margin of the [occultation search](occultations.md), with the target mapped to the unit sphere; for a
  rectangle against an ellipsoid, the largest discriminant over the rectangle of the ray through the ellipsoid, in
  closed form.

Both paths count the step in TDB seconds, and label the windows in the scale of the search window's start (lot L6 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668)): an end at a bound of the search
window is that bound, every other end the same instant in that scale, an end inside a UTC leap second kept in TDB;
before 11.0.0 both returned TDB windows. The step is required (`ArgumentException`, `options`, naming `Step`); a
`ConvergenceTolerance` applies to the managed path (1 µs when null) and throws `ArgumentException` on CSPICE's. A
window that holds at the start or the end of the search window, or whose transition lies within 1 µs of them, starts or
ends there. The managed path reads no state outside the search window, except the target at its light-time corrected
epoch: up to its light time before the start (reception, `LT` and `CN`) or after the end (transmission, `XLT` and
`XCN`).

**Domain.** The overlap margin samples the limb of the field in the space of the target. It was measured for targets of
aspect ratio up to 1.0034 (the Earth, the Moon, the Sun) and fields of aspect ratio up to 10 311: no sign error. An
elongated target stretches the limb of the field by its own aspect ratio.

**Tiny half-angles.** The half-angles are finite and positive, checked when the instrument is built ([#707](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/707),
[#715](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/715)), but a field with a half-angle below about 1e-16 rad can be degenerate for `gftfov`, whose tests of a
zero length or a zero cross product are exact on computed vectors, so their threshold depends on the boresight
(`fovtrg_c`, CSPICE N0067, measured in #715): SPICE(DEGENERATECASE) up to 1.53e-17 rad for a rectangle and 1.42e-17 rad
for an ellipse with the boresight at the Moon; none down to 5e-324 with the boresight +Z, but for an ellipse and an
ellipsoid target, SPICE(BADAXISLENGTH) up to 2.73e-319. The managed path searches such fields, so the two paths can
then disagree (documented, not rejected: decided by S. Guillet, 2026-11-17). Its cone of a circle or an ellipse loses
its precision far below (measured: the Moon's ellipsoid at the boresight not found for a half-angle of 1e-155 rad in the
reference plane), and where the squares of its semi-axes underflow at the target's distance (a half-angle below about
6e-171 rad at the Moon's distance) it throws `InvalidOperationException`, the field cannot be searched
([#715](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/715); before, an unrelated
`ArgumentException`, "The semi-axes of an ellipsoid must have positive lengths"). A point target at the observer,
distance 0 (two spacecraft of the same state), has no direction: `IsInFov` and the search of every shape throw
`InvalidOperationException` naming the target at the observer, not the field (before 11.0.0, for a circle or an
ellipse the same unrelated `ArgumentException`, and for a rectangle, whose point margin took the angles of the zero
vector as 0, the target in view; the rectangle throws as the circle and the ellipse do since
[#721](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/721), decision 9 of #719, decided by
S. Guillet, 2026-11-17); an ellipsoid target centred on the observer throws the `InvalidOperationException` of an
observer inside the target.

**Step.** `gftfov` asks the step to be shorter than every window and every gap. The managed search finds an event or a
gap shorter than the step as long as the step is at most half the time between the extremes of the margin, down to the
resolution of the search of an extreme between samples (Brent's `localmin`): an event or a gap narrower than about
2 √ε h + 2τ/3 (h the step, τ the 1 µs tolerance; 2.5 µs at 1 min, 19 µs at 10 min) can be missed, and a tangency between
samples is not found (#668; see `docs/reference/occultations.md`, "Resolution"). With a step longer than an event, the
managed path may find a window that `gftfov` misses.

**Aberration.** The light time of `spkltc` (`LT`, `CN` and their transmission forms `XLT`, `XCN`); for the `+S`
corrections, the stellar aberration of `stelab` (`stlabx` for transmission), as `gftfov` applies them. A `Star` is a
direction, as `gfrfov` reads a ray: no light time (`LT` and `CN` read as `None`, their `+S` forms as the stellar
aberration alone). `CelestialItem.GetEphemeris` does not yet apply the stellar aberration as `stelab` does
([#491](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/491)), so it can differ from the
search for a `+S` correction.

**Errors.** Both paths check the same rules before the search, and throw:

- `ArgumentOutOfRangeException`: a step or a convergence tolerance that is not positive, when the options are built
  (`init`, so through `with` too);
- `ArgumentException`: no step (`options`), a target that is the instrument's spacecraft, an ellipsoid target without
  radii (a site, a spacecraft, a barycenter, a Lagrange point, a star), a `TargetFrame` SPICE does not know
  (`options`, SPICE's error as inner exception); a `Window` cannot end before it starts (its constructor throws);
- `InvalidOperationException`: a field whose angular radius (the larger half-angle of a circle or an ellipse, the angle
  of the corner of a rectangle) exceeds π/2 − 1e-6, as `gftfov` rejects it (before 11.0.0 also a shape other than a
  circle on an instrument of a subclass outside the library, which the closed hierarchy no longer allows, decision 72
  of #668). The boresight, the reference
  vector, the field of view and the cross angle, whose half-angles are positive, are checked when the instrument is
  built ([#707](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/707), [#715](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/715), [Instrument](#instrument)).

The managed path also throws `InvalidOperationException` (decisions 81 and 86 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), lot L6; `ArgumentException`
before 11.0.0) when the search window leaves the trajectory of the
instrument's spacecraft or of a spacecraft target ([The trajectory](#the-trajectory)), or meets a gap between the windows given
to `AddPropagatedStates` ([#792](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/792)) (a spacecraft target is read up to its
light time before the start for the reception corrections, or after the end for the transmission ones, `XLT` and `XCN`,
milliseconds about the Earth, which its trajectory allows, as for `GetEphemeris`:
[#527](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/527), decided by S. Guillet,
2026-11-17), and `InvalidOperationException` when the instrument's spacecraft
has no attitude, when the observer is inside the ellipsoid of the target, or when the half-angles of a circle or an
ellipse are too small for its cone at the target's distance ([Tiny half-angles](#field-of-view-search)). A managed spacecraft has no attitude
when it is never propagated and with no orientation added, built from a TLE and not propagated by
`Spacecraft.Propagate` ([#675](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/675)), or propagated by
`TlePropagator` ([#546](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/546)); its CK cannot be written either. Propagate it, or give it its attitude,
`spacecraft.Frame.AddStateOrientationToIcrf(new StateOrientation(q, Vector3.Zero, epoch, spacecraft.Frame))`, held from
then on ([#682](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/682); before 11.0.0 the identity of ICRF was searched). This check comes after those of the
arguments and of the field, whose errors come first. On the CSPICE path an error of `gftfov` (a missing kernel, an
epoch outside the coverage of the kernels) throws `InvalidOperationException` with SPICE's message (fourth round of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668); before, the native layer dropped it
and the search returned no window).

`IsInFov` is the `POINT` condition with the same field and corrections, and the same field and attitude errors
(`InvalidOperationException`) and target error (`ArgumentException`, the instrument's own spacecraft); the search does
not call it, so an override does not change the search.

##### Accuracy

Against CSPICE N0067, the worst over Linux x64, Windows x64 and macOS arm64 (CI run 41365060160, 2026-11-02): every
row the same on the three platforms. The grids of the kernel-backed observers and of the propagated spacecraft run on
Linux only (the `Validation` category), their worst rows on the three. The limit of each test is twice the worst of the
rows it bounds, rounded up at the second significant digit.

| Scenario | Reference | Worst edge |
|----------|-----------|-----------:|
| Kernel-backed observers, managed search (`tools/fov_reference`: an inclined LEO with a turning attitude and a polar LEO, 30 fields, circles, ellipses and rectangles; the Earth, the Moon, the Sun, DSS-13, a spacecraft, the Earth-Moon barycenter, L1), geometric | `gftfov` converged to 1e-9 s | 8.3e-7 s |
| The same, with the light time and `+S` | same | 2.1e-6 s |
| A rectangle against the Earth's ellipsoid near the pole, where `gftfov` stops on `SPICE(INVALIDELLIPSE)` | a scan of the rays of the pyramid's faces (`surfpt`), `gfudb` converged to 1e-9 s | 4.8e-7 s |
| A star, `None`, `S`, `XS` | `gfrfov` converged to 1e-9 s | 4.8e-7 s |
| The CSPICE path on the same kernels (`gftfov` at its 1 µs) | `gftfov` converged to 1e-9 s | 9.5e-7 s |
| Propagated spacecraft, the public managed path and its kernel-backed twin: 26 fields, both target shapes, the Earth, the Moon, the Sun, DSS-13, a site given by its coordinates, a spacecraft, the Earth-Moon barycenter, L1, a star; `None`, `LT` and `LT+S` on every field, the nine aberrations on a circle and a narrow field (221 searches off the grazing and slow edges) | `gftfov` at 1 µs on the kernels the library writes | 1.3e-6 s |
| RK7(8), SSB mode, a TLE | same (for the TLE, an SPK of its states, which the library does not write for a TLE that is not propagated) | 1.2e-6 s |
| A TLE propagated by RK7(8) (#675; the same on Linux x64, Windows and macOS arm64, CI run 43591654097, 2026-11-14) | same | 5.0e-7 s |
| An impulse followed by a TRIAD attitude, a nadir attitude, the six inertial initial frames, the path of the scenario (CI run 41522747911, 2026-11-02: the variants of #515 the same on the three platforms, those of #537 on Linux only) | `gftfov` at 1 µs on the kernels the library writes | 1.2e-6 s (SSB mode); TRIAD 1.0e-6 s, nadir 4e-7 s |
| Fields that graze the Earth's limb (a margin of slope 1.2e-6 rad/s at the contact) | `gftfov` at a step of 1 s | 2.5e-4 s |
| A slow edge (an ellipse, slope 6.1e-4 per second, `LT+S`) | same | 4.4e-6 s |
| `IsInFov` on a grid of epochs more than 1 ms from an edge | `fovtrg` and `fovray` | every epoch equal |

Off the grazing and slow edges, the differences are the rounding of the light-time corrected epochs to a double ET on
both sides (up to 1.8 mm on the Earth's position). At a grazing contact the margin changes slowly, and the same
millimetres cost up to 2.5e-4 s.

The kernels the library writes describe what it reads ([Attitude and kernels](#attitude-and-kernels)): the CK repeats
the earlier attitude 1 µs before a discrete change, which moves an edge by at most that microsecond and the rounding of
its encoded SCLK. Before 11.0.0 they did not, for an attitude other than the identity or an initial state outside ICRF,
and `gftfov` on them differed from both paths of the library: the CK held the inverse attitude
([#529](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/529)), interpolated across a discrete
change (971.8 s on an edge,
[#534](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/534)), a spacecraft from ECLIPJ2000 was
read 2.5e6 m off its SPK (232.6 s,
[#535](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/535)), and the library held a nadir
attitude over each output step where the CK interpolates (0.885 s).

Before 11.0.0 the managed search tested the direction of the target's center, whatever its shape, the circle as a
square, the ellipse with its half-angles swapped, the rectangle on the axes of ICRF, and the reference vector without
making it perpendicular to the boresight; it sampled a boolean condition, refined it to about 1 s, and could start a
window one step before the search window. On the cases of the tests its windows were off by up to 1 480 s, and it
found no window for a rectangle where `gftfov` finds two.

### Payload

```csharp
var payload = new Payload("Camera", 25.0, "SN-42");
```

The constructors of `Engine`, `FuelTank` and `Payload` throw `ArgumentOutOfRangeException` naming the parameter for a
value that is not finite or out of its range: an engine's `isp` and `fuelFlow` above 0, a tank's `capacity` above 0 and
its `initialQuantity` not negative and at most the capacity, a payload's `mass` above 0 (#800; before 11.0.0 a NaN and an
infinity passed, and an engine or a payload with a value of 0 or less threw `ArgumentException` naming no parameter).

`FuelTank(name, capacity, initialQuantity, model = null, serialNumber = null)`, `Engine(name, isp, fuelFlow, fuelTank,
model = null, serialNumber = null)` and `Payload(name, mass, serialNumber = null)` take their model and serial number
last and optional, informational values no kernel reads (R10 and decision 76 of #668, decided by S. Guillet,
2026-11-23; before 11.0.0 `(name, model, serialNumber, ...)`, each string required, and a payload's serial number
required). A tank may start empty, `initialQuantity` 0; its first burn throws `InsufficientFuelException`. The three
compare by reference: they are entities, a tank's quantity changes in a run, and two components of the same values
are two components (value equality on the name, the model and the serial number before, the mass too for a payload,
so a twin passed for the instance). `AddFuelTank`, `AddEngine` and `AddPayload` return their argument and refuse a
second component of a name on a spacecraft, compared ordinally, with `ArgumentException` naming the parameter: a tank
or an engine of a name, accepted before when its model or serial number differed, now throws. The payload's rule has no
file behind it, unlike the instruments' (a payload name reaches no kernel): it is the rule of every component.

## See Also

- [Numerical Propagation](../tutorials/numerical-propagation.md)
- [Maneuvers](../tutorials/maneuvers.md)
- [Attitudes](attitudes.md)
- [OPM](opm.md)
- [OEM](oem.md)
