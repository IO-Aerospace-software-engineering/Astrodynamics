# Enumerations

Reference for the enumeration types of the library, one section per type with every value. The types generated from the
PDS4 schemas (`IO.Astrodynamics.Pds`) are not listed.

## Aberration

Controls light-time and stellar-aberration correction in ephemeris queries.

| Value | Description |
|-------|-------------|
| `None` | No correction |
| `LT` | Light-time correction |
| `LtS` | Light-time plus stellar aberration |
| `CN` | Converged Newtonian light-time |
| `CnS` | Converged Newtonian light-time plus stellar aberration |
| `XLT` | Transmission light-time |
| `XltS` | Transmission light-time plus stellar aberration |
| `XCN` | Transmission converged Newtonian |
| `XcnS` | Transmission converged Newtonian plus stellar aberration |

### The default aberration

One rule for every public reader that takes an aberration ([#1012](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1012),
design PR [#1026](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1026), decided by S. Guillet,
2026-12-18): the aberration is optional, `Aberration.None`, the geometric read, by default, after the arguments that
name what is read (only a `datum` follows it, on the surface readers).
A light-time or stellar-aberration correction is asked by name. It applies to:

- `GetEphemeris` at an epoch and over a window, on `ILocalizable`, `CelestialItem` and its overrides (`Spacecraft`,
  `Star`, `TrackedObject`) and `Site`;
- `AngularSeparation`, on `ILocalizable`, `CelestialItem` (both overloads) and `Site`;
- `Site.GetHorizontalCoordinates`, `Site.GetTopocentricState`, `Site.IlluminationIncidence`,
  `Site.IlluminationEmission` and `Site.IlluminationPhase`;
- `Instrument.IsInFov`, `Instrument.BoresightIntercept` and `Instrument.GetFootprint`;
- `OrbitalParameters.RelativeTo` and `StateVector.RelativeTo`;
- the surface points (`CelestialBody.Intercept`, `CelestialBody.GetIllumination`, `SurfacePoints.SubObserverPoint`,
  `SurfacePoints.GroundTrack`), `CelestialAttitudeTarget` and the options of the window searches (`Aberration` null),
  which had it already.

The window form of `GetEphemeris` takes the aberration after the step, its last parameter as on the epoch form
(Breaking in 13.0.0): `GetEphemeris(Window, ILocalizable, Frame, TimeSpan, Aberration)`, the parameters
`searchWindow`, `observer`, `frame`, `stepSize` and `aberration`, in place of `(searchWindow, observer, frame,
aberration, stepSize)`.

An override or an implementation of a reader declares the default of the member it overrides or implements, since C#
takes the default of the static type of the call (`ApiConventions/AberrationDefaultTests` checks both rules by
reflection).

Three exceptions, each decided:

- `CelestialItem.IsOcculted` and `CelestialItem.ShadowFraction` keep `Aberration.LT`: an eclipse is the light that
  reaches the observer. Without the light time, the contacts of a LEO and a GEO move by at most 0.2 ms, but those of a
  solar eclipse seen from the ground by 38 to 54 s, the light time moving the Moon by its barycentric velocity over 1.3 s, 38 km
  (`tools/eclipse_light_time_reference`; Dallas, 2024-04-08: totality from 18:40:43.8 to 18:44:36.5 UTC with `LT`,
  within 1.5 to 2.8 s of the contacts computed from NASA's Besselian elements, 18:41:21.7 to 18:45:30.3 without). The
  occultation searches, whose options default to `None`, take `Aberration = Aberration.LT` for an eclipse.
- The planetocentric `SubObserverPoint(target, epoch, aberration)` of `CelestialItem` and `Site` keeps its aberration
  required: a default would make `SubObserverPoint(target, epoch)` this point and hide the extension
  `SurfacePoints.SubObserverPoint`, whose method is required.
- The raw members of `SpiceApi` (`ReadEphemeris`, the six `FindWindows…` searches) and `IDataProvider.GetEphemeris`
  with its implementations say every argument, as CSPICE does.

## TimeScale

The scale of a `Time` (`Time.Scale`), a required argument of its constructors and factories since 11.0.0 (R24 of #668);
see [Time & Windows](time-and-windows.md#time-scales).

| Value | Description |
|-------|-------------|
| `TDB` | Barycentric Dynamical Time, SPICE's ET; 0, the scale of `default(Time)` |
| `TT` | Terrestrial Time, TAI + 32.184 s |
| `TAI` | International Atomic Time |
| `UTC` | Coordinated Universal Time |
| `GPS` | GPS time, TAI − 19 s |

## SolarTimeKind

The Sun a local solar time is measured against (`IO.Astrodynamics.TimeSystem`, [#1000](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1000));
see [Local solar time](celestial-bodies.md#local-solar-time).

| Value | Description |
|-------|-------------|
| `True` | The apparent Sun seen from the centre of the body (LT+S) in its body-fixed frame, CSPICE `et2lst_c`'s: every body but the Sun; the default |
| `Mean` | The mean Sun of UT1 (the IAU 1982 GMST relation, Aoki et al. 1982), which differs from the true one by the equation of time, up to about 16 min: the Earth only |

## RelationalOperator

Used in geometry-finder constraint searches.

| Value | Description |
|-------|-------------|
| `GreaterThan` | Greater than threshold (`>`) |
| `LessThan` | Lower than threshold (`<`) |
| `Equal` | Equal to threshold (`=`) |
| `NotEqual` | Not equal to threshold (`!`) |
| `GreaterThanOrEqual` | Greater than or equal to threshold (`>=`) |
| `LessThanOrEqual` | Lower than or equal to threshold (`<=`) |
| `AbsoluteMin` | Absolute minimum (`ABSMIN`) |
| `AbsoluteMax` | Absolute maximum (`ABSMAX`) |
| `LocalMin` | Local minimum (`LOCMIN`) |
| `LocalMax` | Local maximum (`LOCMAX`) |

`NotEqual`, `GreaterThanOrEqual` and `LessThanOrEqual` are accepted by every search: on the CSPICE path, which has no such
relation, `GreaterThanOrEqual` and `LessThanOrEqual` are searched as `GreaterThan` and `LessThan` (closed windows), and `NotEqual` is
the search window less the crossings of `Equal` (#482; [Sites](sites.md#window-searches)).

## OccultationType

| Value | Description |
|-------|-------------|
| `Full` | Full occultation |
| `Partial` | Partial occultation |
| `Annular` | Annular occultation |
| `Any` | Any type of occultation |
| `None` | No occultation (what `IsOcculted` returns for a target in full view) |

## ShapeType

| Value | Description |
|-------|-------------|
| `Ellipsoid` | Ellipsoidal body shape |
| `Point` | Point body shape |

## OrbitalElementsType

| Value | Description |
|-------|-------------|
| `Osculating` | Osculating (instantaneous) elements |
| `Mean` | Mean elements (e.g., from TLE/OMM): no state vector without their theory; `AtEpoch` and `ToKeplerianElements(Time)` keep the type, and a numerical propagation refuses them as initial orbit (#463) |

!!! warning
    Mean elements cannot call `ToStateVector()` directly. Use `Tle.ToOsculating()` instead.

## OrbitalNode

A node of an orbit on the equator of its central body (`IO.Astrodynamics.OrbitalParameters`, [#1000](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1000)): the node whose local time `SunSynchronousOrbit` is given and where the satellite is at the epoch.

| Value | Description |
|-------|-------------|
| `Ascending` | The ascending node, where the orbit crosses the equator northward |
| `Descending` | The descending node, where the orbit crosses the equator southward |

## EncounterQualityFlags

!!! note
    These flags are produced by the SSA workflow in `IO.Astrodynamics.Ssa`.

| Value | Description |
|-------|-------------|
| `None` | Clean conjunction solution |
| `MissingProtectedCovariance` | Protected object has no covariance |
| `MissingSecondaryCovariance` | Secondary object has no covariance |
| `CovarianceUnavailable` | No covariance for either participant |
| `CovarianceRemediated` | Covariance was remediated: the encounter-plane covariance before the probability, or the initial covariance of a participant, indefinite from rounding, by eigenvalue clipping before its propagation; an initial covariance whose defect is deeper than rounding explains (the smallest eigenvalue of its correlation matrix below −1e-3 of its trace in the frame of the state and in its RTN frame, [#443](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/443)) is not remediated but held in RTN, unflagged (see [Covariance Propagation](covariance-propagation.md#an-initial-covariance-indefinite-from-rounding)) |
| `StaleCovarianceUsed` | An initial-state covariance older than `ConjunctionAnalysisOptions.StaleCovarianceThreshold` (60 s by default) was used at TCA, held fixed in RTN |
| `SingleCovarianceMaximumPcUsed` | The covariance of one object alone is known: the probability is the greatest one (`CollisionProbability.FrisbeeMax`) |
| `NonlinearCovariancePropagation` | A propagated covariance has a non-linearity index above `ConjunctionAnalysisOptions.NonlinearityIndexThreshold`: beyond the domain where the probability was compared with a Monte Carlo, not a wrong Pc; confirm a Pc that matters by a Monte Carlo |
| `TcaAtWindowEnd` | The window holds no close approach (no range-rate zero from negative to positive): the TCA of `Analyze` and `Screen` is the closest window end, CSPICE's `ABSMIN`, where the objects are still closing or already receding; widen the window to find the closest approach. `AnalyzeAll` lists no such encounter; `AvoidanceOption.MitigatedEncounter` has it when the burn carries the encounter past an end of the window ([#1093](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1093)); a close approach found on a window end (its range-rate zero in the half-tick next to it) is not flagged ([#621](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/621), new in 11.0.0, `1 << 8`) |
| `BeyondSingleCovarianceMaximumDistance` | The covariance of one object alone is known, and the two pass farther than `ConjunctionAnalysisOptions.SingleCovarianceMaximumDistanceMeters`: no probability was computed because they are far, and the encounter is ranked below every one that has a probability, where one whose probability could not be computed counts as the worst. Never raised by default ([With one covariance, or none](conjunction-assessment.md#with-one-covariance-or-none), new in 14.0.0, `1 << 9`) |

## TrajectorySource

How the trajectory of a participant of an encounter is computed (`EncounterState.ProtectedTrajectory`,
`SecondaryTrajectory`), and that of an avoidance option after its burn (`AvoidanceOption.Trajectory`, `Propagated` or
`TwoBody`; [Avoidance Studies](avoidance.md)); in the `IO.Astrodynamics.Ssa` namespace (R17 of #668: `AvoidanceTrajectory`
before 11.0.0, of the avoidance options only).

| Value | Description |
|-------|-------------|
| `Propagated` | Propagated numerically: a `PropagationSolution` given to the analysis, the solution of the spacecraft's last propagation, or the tables given to `AddPropagatedStates`; for an option, from the state after the burn with the force model of the protected participant's propagation (RK7(8) or Velocity-Verlet) |
| `TwoBody` | The two-body orbit of the initial orbital parameters of a spacecraft without a trajectory; for an option, of the state after the burn, the participant having no numerical propagation (not propagated, TLE, SPICE kernel) |
| `Sgp4` | SGP4 from the TLE of a spacecraft that no numerical propagation published a solution for |
| `Kernel` | Read through the data provider: a kernel-backed spacecraft, or an object that is not a spacecraft |

## CloseApproachSearch

The search that found the epoch of an encounter (`EncounterCase.Search`, [Conjunction
Assessment](conjunction-assessment.md#conjunctionassessment-methods)); in the `IO.Astrodynamics.Ssa` namespace (R18
of #668).

| Value | Description |
|-------|-------------|
| `Sampled` | The range rate sampled over the window and bisected: the `ILocalizable` overloads, the screening, the avoidance options, two trajectories that do not share their observer and frame |
| `Polynomial` | The minima of the cubic Hermite of the stored steps of two propagations that share their observer and frame, refined on the range rate of the states |
| `None` | No search: the encounter given at its TCA by the states of its objects (`Cdm.ToEncounter`, decision 110 of #668) |

## AvoidanceSkipReason

Why a lead time of the avoidance grid gave no option (`SkippedLeadTime.Reason`, `AvoidanceStudy.Skipped`,
[Avoidance Studies](avoidance.md)); in the `IO.Astrodynamics.Ssa` namespace.

| Value | Description |
|-------|-------------|
| `BeforeWindow` | The burn falls before the start of the window of the encounter |
| `OutsideTrajectory` | The burn falls outside the propagation of the protected spacecraft the options are propagated on |

## CovarianceSource

Where the covariance of one participant at TCA comes from, in the order the conjunction analysis resolves it
([Conjunction Assessment](conjunction-assessment.md#covariance-at-tca)); in the `IO.Astrodynamics.Ssa` namespace.

| Value | Description |
|-------|-------------|
| `None` | No covariance |
| `ProvidedAtEncounter` | The state at TCA carried its covariance (age zero) |
| `InitialStateHeldInRtn` | The initial covariance held fixed in RTN, not propagated (the fallback) |
| `Propagated` | The initial covariance propagated to TCA by the variational equations of RK7(8) |

## CommonAtmosphereError

What an encounter does of the error of the density of the air, which two objects of one atmosphere share (`EncounterState.CommonAtmosphereError`,
[Conjunction Assessment](conjunction-assessment.md#the-error-of-the-air-that-two-objects-share)); in the `IO.Astrodynamics.Ssa` namespace.

| Value | Description |
|-------|-------------|
| `NotKnown` | Not known for one object at least: the two errors are taken as independent |
| `None` | Known to be none: the air does not move one of the two, or they fly in two atmospheres |
| `Counted` | Counted once for the two objects; left out of the one covariance when one alone is known |

## CDM Enumerations

The enumerated keywords of a CDM ([CDM](cdm.md)), in the `IO.Astrodynamics.Ccsds` namespace; each value is written as
its CCSDS keyword value, and a document whose value is none of them throws `CdmParseException`.

### CdmObjectRole

| Value | Description |
|-------|-------------|
| `Object1` | `OBJECT1`, the first object of the message (the protected spacecraft of an export) |
| `Object2` | `OBJECT2`, the second object |

### CdmScreenVolumeFrame

| Value | Description |
|-------|-------------|
| `Rtn` | `RTN`: radial, transverse, normal |
| `Tvn` | `TVN`: transverse, velocity, normal |

### CdmScreenVolumeShape

| Value | Description |
|-------|-------------|
| `Ellipsoid` | `ELLIPSOID` |
| `Box` | `BOX` |

### CdmReferenceFrame

| Value | Description |
|-------|-------------|
| `Eme2000` | `EME2000`, turned to `Frame.ICRF` when it is read, 23 mas away ([#1098](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1098)) |
| `Gcrf` | `GCRF`, read as `Frame.ICRF` |
| `Itrf` | `ITRF`, read as `Frame.ITRF93` |

### CdmCovarianceMethod

| Value | Description |
|-------|-------------|
| `Calculated` | `CALCULATED`: the covariance comes from an orbit determination |
| `Default` | `DEFAULT`: a default covariance |

### CdmManeuverable

| Value | Description |
|-------|-------------|
| `Yes` | `YES` |
| `No` | `NO` |
| `NotApplicable` | `N/A`: not available or not applicable |

### CdmValidationSeverity

| Value | Description |
|-------|-------------|
| `Info` | Information: the CDM is valid |
| `Warning` | Warning: the CDM can still be used |
| `Error` | Error: the CDM is invalid |

## CrossingDirection

Used in the [event detection](event-detection.md) system for g-function zero-crossing triggers.

| Value | Description |
|-------|-------------|
| `NegativeToPositive` | g-function crosses zero from negative to positive |
| `PositiveToNegative` | g-function crosses zero from positive to negative |
| `Any` | g-function crosses zero in either direction |

## CovariancePropagationMode

What a propagation integrates besides the state ([Covariance Propagation](covariance-propagation.md)).

| Value | Description |
|-------|-------------|
| `StateTransitionOnly` | The state transition matrix Φ and the sensitivity Ψ to the force parameters (default) |
| `Covariance` | Φ, Ψ and the covariance P = Φ P0 Φᵀ + Ψc Pp Ψcᵀ + Q |
| `None` | Nothing, the mode of `CovariancePropagationOptions.None`: turns the covariance propagation off where a null value means another rule (Auto in `PropagationOptions`) |

## ForceParameter

A force model parameter: a column of the sensitivity Ψ, or a consider parameter of the extended covariance.

| Value | Description |
|-------|-------------|
| `DragCoefficient` | Drag coefficient Cd, with atmospheric drag |
| `ReflectivityCoefficient` | Reflectivity coefficient Cr, with solar radiation, albedo or thermal radiation pressure |
| `AtmosphericDensity` | The density of the air, with atmospheric drag: a consider parameter only, a relative error that moves the trajectory as the same relative error of Cd |

## TideSystem

The treatment of the permanent tide in a geoid, the ISG keyword `tide system` (`GeoidModel.TideSystem`; see
[Geoid](geoid.md#tide-systems)), and in the tide of a gravity model (`SolidTide.TideSystem`; see [The tides of a body](force-models.md#the-tides-of-a-body)):
`TideFree` or `ZeroTide` for the Earth, `TideFree` with a Love number.

| Value | Description |
|-------|-------------|
| `TideFree` | The permanent tide and its deformation removed (ISG `tide-free`): EGM2008, NGA's grid, ITRF and GNSS coordinates |
| `ZeroTide` | The permanent deformation kept, the tide potential removed (ISG `zero-tide`) |
| `MeanTide` | The permanent tide and its deformation kept (ISG `mean-tide`) |

## OrbitalDirection

Used with [`OrbitalDirectionTarget`](attitudes.md#orbitaldirectiontarget) for TRIAD attitude targets.

| Value | Description |
|-------|-------------|
| `Prograde` | Velocity direction (+v) |
| `Retrograde` | Anti-velocity direction (-v) |
| `Nadir` | Toward central body center (-r) |
| `Zenith` | Away from central body center (+r) |
| `Normal` | Orbital angular momentum (h = r x v) |
| `AntiNormal` | Anti-orbital angular momentum |

## BodyAxis

An axis of the spacecraft body frame (`IO.Astrodynamics.Maneuver`, decision 69 of #668): the axis a single-vector
attitude points (`bodyAxis`, `Front` by default) and the axes of the `BodyAxis` constructor of
[`TriadAttitude`](attitudes.md#constructors), resolved on the instance axes of the spacecraft whose plan last held the
maneuver, the static axes before any plan ([Body Axes](attitudes.md#body-axes)). A value outside the enumeration throws
`ArgumentOutOfRangeException`.

| Value | Description |
|-------|-------------|
| `Front` | `Spacecraft.BodyFront` (+Y by default) |
| `Back` | `Spacecraft.BodyBack` (−Y by default) |
| `Right` | `Spacecraft.BodyRight` (+X by default) |
| `Left` | `Spacecraft.BodyLeft` (−X by default) |
| `Up` | `Spacecraft.BodyUp` (+Z by default) |
| `Down` | `Spacecraft.BodyDown` (−Z by default) |

## DeltaVAxes

The axes the components of a delta-V are given on (`IO.Astrodynamics.Maneuver`, [#1056](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1056)), as
[`Opm.GetManeuvers`](opm.md#the-maneuvers-of-a-message) reads them and [`DeltaVManeuver`](impulse-maneuvers.md#deltavmaneuver) takes them, `Other` aside. r and v are the inertial position and velocity at the
burn, about the centre of the orbit.

| Value | Description |
|-------|-------------|
| `Icrf` | The axes of the ICRF |
| `Rtn` | Radial, transverse, normal: R = r/\|r\|, N = (r × v)/\|r × v\|, T = N × R (CCSDS `RTN`, `RSW`, `RSW_INERTIAL` and `RSW_ROTATING`) |
| `Tnw` | Along the velocity: T = v/\|v\|, W = (r × v)/\|r × v\|, N = W × T (CCSDS `TNW`, `TNW_INERTIAL` and `TNW_ROTATING`) |
| `Other` | Axes the library does not convert, a rotating frame or one it does not know, the components as given |

## MissedManeuverReason

Why a [`DeltaVManeuver`](impulse-maneuvers.md#deltavmaneuver) can no longer be executed (`IO.Astrodynamics.Exceptions`, since 13.2.0,
[#1079](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1079)), the `Reason` of a `MissedManeuverException`.

| Value | Description |
|-------|-------------|
| `DateBeforeStart` | The date is before the start of the propagated window |
| `PrecedingWindowEndsAfterDate` | The window of the maneuver right before it in the plan, thrust and hold, ends after the date, a plan out of order included, or a burn at the end of the propagated window for a second burn there |
| `PrecedingManeuverNotExecuted` | The run ended after the date without executing a maneuver before it in the plan |
| `IntegratorMissedDate` | An `IIntegrator` outside the library went past the date, or ended before a date at the end of the window; with the library's, only a date a tick after that end, by the rounding of the labels |

## InstrumentShape

| Value | Description |
|-------|-------------|
| `Circular` | Circular field of view |
| `Elliptical` | Elliptical field of view |
| `Rectangular` | Rectangular field of view |

## IlluminationAngle

| Value | Description |
|-------|-------------|
| `Incidence` | Angle between surface normal and illumination direction |
| `Emission` | Angle between surface normal and observer direction; needs an observer: `Site.FindIlluminationWindows`, which takes none, throws for it (#682) |
| `Phase` | Angle between illumination and observer directions; needs an observer, as `Emission` |

## SubPointMethod

The point of a body's surface below an observer, as CSPICE's `subpnt_c` defines it (`IO.Astrodynamics.Body`, #996).

| Value | Description |
|-------|-------------|
| `NearPoint` | SPICE's NEAR POINT/ELLIPSOID: the point of the body's ellipsoid nearest the observer, below it along the normal, the point of a ground track on a map |
| `Intercept` | SPICE's INTERCEPT/ELLIPSOID: the point of the ellipsoid on the line from the observer to the body's centre (the far side from an observer inside the ellipsoid) |

## TleClassification

| Value | Description |
|-------|-------------|
| `Unclassified` | `'U'` — unclassified |
| `Classified` | `'C'` — classified |
| `Secret` | `'S'` — secret |

## Coordinate

A coordinate of a coordinate search (`FindCoordinateWindows`, `SpiceApi.FindWindowsOnCoordinateConstraint`), read in
its `CoordinateSystem` ([Sites](sites.md#window-searches)). Lengths in m, angles in rad.

| Value | Description |
|-------|-------------|
| `X` | X, of the rectangular system |
| `Y` | Y, of the rectangular system |
| `Z` | Z, of the rectangular system |
| `Altitude` | Altitude above the spheroid, of the geodetic and planetographic systems |
| `Declination` | Declination, of the RA/Dec system |
| `Latitude` | Geodetic latitude, of the geodetic and planetographic systems |
| `Longitude` | Longitude, of the geodetic and planetographic systems |
| `Radius` | Radius of CSPICE's latitudinal, spherical and cylindrical systems, which `CoordinateSystem` does not hold: no system takes it, and the library's search throws `ArgumentOutOfRangeException` |
| `Range` | Range, of the RA/Dec system |
| `RightAscension` | Right ascension, of the RA/Dec system |

## CoordinateSystem

| Value | Description |
|-------|-------------|
| `Rectangular` | X, Y, Z |
| `RaDec` | Range, right ascension and declination, in the frame of the search |
| `Geodetic` | Longitude in [−π, π], geodetic latitude and altitude on the spheroid of the body |
| `Planetographic` | CSPICE's PLANETOGRAPHIC (`recpgr_c`): the longitude in [0, 2π), positive west for a prograde body other than the Earth, the Moon and the Sun, the geodetic latitude and the altitude; no radius ([Planetographic coordinates](sites.md#planetographic-coordinates)) |

## HorizontalCoordinate

A coordinate of `Site.FindHorizontalWindows`, as `GetHorizontalCoordinates` gives it.

| Value | Description |
|-------|-------------|
| `Azimuth` | Azimuth, rad, in [0, 2π), from the north toward the east |
| `Elevation` | Elevation above the horizon, rad, in [−π/2, π/2] |
| `Range` | Range, m |

## TopocentricAxes

The axes of `Site.GetTopocentricState` ([#997](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/997), [Topocentric states](sites.md#topocentric-states)), each a permutation and negation of the components in the site frame (x north, y west, z zenith).

| Value | Description |
|-------|-------------|
| `NorthWestUp` | X north, Y west, Z zenith: the site frame, SPICE's `<NAME>_TOPO` convention |
| `EastNorthUp` | X east, Y north, Z zenith: (−y, x, z) |
| `NorthEastDown` | X north, Y east, Z nadir: (x, −y, −z) |

## EventAction

What an [event detector](event-detection.md) asks of the integration once its event is handled (`EventResult.Action`).

| Value | Description |
|-------|-------------|
| `StopAndRestart` | Stop the segment and restart the integration from the modified state (an impulse changes the velocity) |
| `Continue` | Go on past the event with the state unchanged (an occurrence a maneuver skips because its precondition fails) |

## LambertBranch

The branch of a multi-revolution solution of [Lambert's problem](lambert.md) (`LambertSolution.Branch`, null for the
direct transfer): for a given number of revolutions there are two.

| Value | Description |
|-------|-------------|
| `Left` | The solution on the left of the minimum of the time of flight in Izzo's variable x (the smaller x) |
| `Right` | The solution on its right (the larger x) |

## ObjectType

The `OBJECT_TYPE` of a CCSDS message and of a catalogue object (`TrackedObject.ObjectType`), in the
`IO.Astrodynamics.Ccsds` namespace.

| Value | Description |
|-------|-------------|
| `Payload` | `PAYLOAD`: operational payload or satellite |
| `RocketBody` | `ROCKET BODY`: rocket body or booster stage |
| `Debris` | `DEBRIS`: debris or fragment |
| `Unknown` | `UNKNOWN` |
| `Other` | `OTHER`: another type |

## CcsdsFormat

The form in which `Save` writes a CCSDS message (`CcsdsWriteOptions.Format`), in the `IO.Astrodynamics.Ccsds` namespace. The
reads take either form without being told.

| Value | Description |
|-------|-------------|
| `Xml` | The NDM/XML form, of every message; the default |
| `Kvn` | The text form, `keyword = value`, of the [CDM](cdm.md#the-text-form-kvn), the [OEM](oem.md#writing-a-message) and the [OPM](opm.md#the-text-form-kvn) (since 13.9.0); an OMM throws `ArgumentException` |

## CcsdsNumberFormat

How the numbers of a CCSDS message are written (`CcsdsWriteOptions.NumberFormat`), in the `IO.Astrodynamics.Ccsds` namespace. Since 13.9.0.

| Value | Description |
|-------|-------------|
| `Exact` | The shortest form that reads back to the same value, with an exponent where that form has one; the default |
| `FixedDecimals` | An [OEM](oem.md#the-decimals-and-the-dates) without exponent for its positions and velocities, as [space-track.org](space-track.md) asks for it; another message throws `ArgumentException` |

## ManeuverPurpose

Why a maneuver is made (`NotifiedManeuver.Purpose`), in the `IO.Astrodynamics.SpaceTrack` namespace; the codes of space-track.org are in [Space-Track](space-track.md#maneuverpurpose). Since 13.9.0.

| Value | Description |
|-------|-------------|
| `Aerobraking` | A pass through the atmosphere that lowers the orbit |
| `AttitudeAdjustment` | A change of attitude |
| `CollisionAvoidance` | The avoidance of a collision; the notification then gives the date of the encounter |
| `Deorbit` | The end of the orbit |
| `Disposal` | A move to a disposal orbit |
| `FlybyTargeting` | The targeting of a flyby |
| `LaunchAndEarlyOrbit` | The launch and early orbit phase |
| `ManeuverCleanup` | The correction of an earlier maneuver |
| `MassAdjustment` | A change of mass |
| `Trim` | A small adjustment |
| `Other` | None of the others |
| `PeriodReduction` | A shorter period |
| `Relocation` | A move to another position |
| `ScienceObjective` | An objective of the science mission |
| `SpinRateAdjustment` | A change of the spin rate |
| `StationKeeping` | Station keeping |
| `TrajectoryCorrection` | A correction of the trajectory |

## ManeuverStatus

Where a notified maneuver stands (`NotifiedManeuver.Status`), in the `IO.Astrodynamics.SpaceTrack` namespace. Since 13.9.0.

| Value | Description |
|-------|-------------|
| `Predicted` | Planned |
| `Determined` | Confirmed |
| `Cancelled` | Called off |

## SpaceTrackEphemerisKind

What the trajectory sent to space-track.org is (`SpaceTrackFileNames.ForEphemeris`), in the `IO.Astrodynamics.SpaceTrack` namespace. Since 13.9.0.

| Value | Description |
|-------|-------------|
| `Operational` | The trajectory that the satellite will follow |
| `Special` | One under study |

## RadiusSource

Who gave the radius of an object of an alert (`CdmObjectNotes.HardBodyRadiusSource`), in the `IO.Astrodynamics.SpaceTrack` namespace. Since 13.9.0.

| Value | Description |
|-------|-------------|
| `Operator` | Its operator |
| `Service` | The service, for its own computation |

## RadarSize

The size of an object seen by radar, in the public list of space-track.org (`PublicConjunctionObject.RadarSize`), in the `IO.Astrodynamics.SpaceTrack` namespace. Since 13.10.0.

| Value | Description |
|-------|-------------|
| `Small` | Under 0.1 m² |
| `Medium` | From 0.1 m² to 1 m² |
| `Large` | Over 1 m² |

## TrackingIssues

The limits that the observations behind an alert pass (`CdmObjectNotes.TrackingIssues`, flags), in the `IO.Astrodynamics.SpaceTrack` namespace; the limits are in [Space-Track](space-track.md#trackingissues). Since 13.9.0.

| Value | Description |
|-------|-------------|
| `None` | None, or the alert does not give what they need |
| `LastObservationTooOld` | The last observation is too old |
| `FewResidualsAccepted` | Too few residuals were accepted |
| `HighWeightedRms` | The weighted residuals are too large |

## CcsdsReferenceFrame

The `REF_FRAME` values the OMM and the OPM read (`IO.Astrodynamics.Ccsds`), with the frame of the library each maps to.

| Value | Description |
|-------|-------------|
| `ICRF` | `Frame.ICRF` |
| `EME2000` | The mean equator and equinox of J2000: its values are turned to `Frame.ICRF` when they are read, by the IAU 2006 bias of 23 mas (0.8 m on a LEO position, 4.7 m on a GEO one; ignored before 13.4.0, [#1098](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1098)); the name `J2000` of a message is read as this value ([#1104](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1104)) |
| `GCRF` | `Frame.ICRF` |
| `TEME` | `Frame.TEME`, the frame of SGP4 |
| `ITRF93` | the Earth's body-fixed frame of the process: `Frame.ITRF93`, or the ITRS of `Configuration.SetEarthOrientationParameters` (#994) |
| `ECLIPJ2000` | `Frame.ECLIPJ2000` |
| `ECLIPB1950` | `Frame.ECLIPB1950` |
| `B1950` | `Frame.B1950` |
| `FK4` | `Frame.FK4` |
| `ITRF` | `ITRF`: the Earth's body-fixed frame of the process: `Frame.ITRF93`, or the ITRS of `Configuration.SetEarthOrientationParameters` (#994); the SANA spelling confirmed by S. Guillet, 2026-12-18 |
| `Itrf1993` | `ITRF-93`: the Earth's body-fixed frame of the process: `Frame.ITRF93`, or the ITRS of `Configuration.SetEarthOrientationParameters` (#994); the SANA spelling confirmed by S. Guillet, 2026-12-18 |
| `Itrf1997` | `ITRF-97`: the Earth's body-fixed frame of the process: `Frame.ITRF93`, or the ITRS of `Configuration.SetEarthOrientationParameters` (#994); the SANA spelling confirmed by S. Guillet, 2026-12-18 |
| `ITRF2000` | `ITRF2000`, the name an `ItrsFrame` is written under: the Earth's body-fixed frame of the process: `Frame.ITRF93`, or the ITRS of `Configuration.SetEarthOrientationParameters` (#994); the SANA spelling confirmed by S. Guillet, 2026-12-18 |
| `ITRF2005` | `ITRF2005`: the Earth's body-fixed frame of the process: `Frame.ITRF93`, or the ITRS of `Configuration.SetEarthOrientationParameters` (#994); the SANA spelling confirmed by S. Guillet, 2026-12-18 |
| `ITRF2008` | `ITRF2008`: the Earth's body-fixed frame of the process: `Frame.ITRF93`, or the ITRS of `Configuration.SetEarthOrientationParameters` (#994); the SANA spelling confirmed by S. Guillet, 2026-12-18 |
| `ITRF2014` | `ITRF2014`: the Earth's body-fixed frame of the process: `Frame.ITRF93`, or the ITRS of `Configuration.SetEarthOrientationParameters` (#994); the SANA spelling confirmed by S. Guillet, 2026-12-18 |
| `ITRF2020` | `ITRF2020`: the Earth's body-fixed frame of the process: `Frame.ITRF93`, or the ITRS of `Configuration.SetEarthOrientationParameters` (#994); the SANA spelling confirmed by S. Guillet, 2026-12-18 |

## CcsdsTimeSystem

The `TIME_SYSTEM` values the OMM and the OPM read (`IO.Astrodynamics.Ccsds`), each the [`TimeScale`](#timescale) of the
same name.

| Value | Description |
|-------|-------------|
| `UTC` | Coordinated Universal Time |
| `TAI` | International Atomic Time |
| `TDB` | Barycentric Dynamical Time |
| `TT` | Terrestrial Time |
| `GPS` | GPS time |

## MeanElementTheory

The `MEAN_ELEMENT_THEORY` of an OMM (`IO.Astrodynamics.Ccsds`).

| Value | Description |
|-------|-------------|
| `SGP4` | SGP4, with SDP4 for deep-space objects: the theory of a TLE, the one `Omm.ToTle` requires |

## OemInterpolation

The `INTERPOLATION` values of an [OEM](oem.md) (`IO.Astrodynamics.Ccsds`): how a state is read between two of its lines.

| Value | Description |
|-------|-------------|
| `Linear` | A line between the two states around the epoch, for the position and for the velocity |
| `Lagrange` | The polynomial of degree d through d + 1 positions, and the one through the d + 1 velocities |
| `Hermite` | The polynomial of degree d = 2n − 1 through n positions whose rates are the velocities; the velocity is its rate |

## OemValidationSeverity

| Value | Description |
|-------|-------------|
| `Error` | The data are invalid |
| `Warning` | The data may have issues but can still be processed |
| `Info` | The data are valid, with a noteworthy characteristic |

## OmmValidationSeverity

| Value | Description |
|-------|-------------|
| `Error` | The data are invalid |
| `Warning` | The data may have issues but can still be processed |
| `Info` | The data are valid, with a noteworthy characteristic |

## OpmValidationSeverity

| Value | Description |
|-------|-------------|
| `Error` | The data are invalid |
| `Warning` | The data may have issues but can still be processed |
| `Info` | The data are valid, with a noteworthy characteristic |

## See Also

- [Predefined Objects](predefined-objects.md)
- [Conjunction Assessment](conjunction-assessment.md)
- [CDM](cdm.md)
