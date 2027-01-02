# StateVector

`StateVector` stores Cartesian position and velocity in a frame around an observer body.

## Constructor

```csharp
// Inputs: earth (CelestialBody), epoch (Time)
var sv = new StateVector(
    new Vector3(6800000.0, 0.0, 0.0),
    new Vector3(0.0, 8000.0, 0.0),
    earth, epoch);
```

The state is on the axes of the ICRF, which are called GCRF about the Earth ([Frames](frames.md#icrf-gcrf-and-eme2000)). Name the frame
for other axes, before the covariance:

```csharp
// Inputs: position and velocity (Vector3), earth (CelestialBody), epoch (Time)
var inEarthFrame = new StateVector(position, velocity, earth, epoch, Frame.ITRF93);
```

An optional 6x6 covariance matrix can be attached:

```csharp
// Inputs: position and velocity (Vector3), earth (CelestialBody), epoch (Time), covarianceMatrix (Matrix)
var sv = new StateVector(position, velocity, earth, epoch, covarianceMatrix);
```

The covariance is 6x6, in `m²`, `m²/s` and `m²/s²`, ordered `X, Y, Z, X_DOT, Y_DOT, Z_DOT` in the frame of the
state.

| Operation | What happens to the covariance |
|-----------|--------------------------------|
| `ToFrame(frame)` | Transformed with the Jacobian of the state transformation, `P' = J P Jᵀ`, symmetrized. Towards a rotating frame (ITRF93, TIRS, body-fixed frames) `J` includes the angular velocity term, so the velocity covariance also depends on the position covariance. See [Frames](frames.md#states-and-covariance). |
| `RotateCovarianceToRtn(covariance)` / `RotateCovarianceFromRtn(covariance)` | Pure rotation `diag(R, R)` into or out of RTN; the rotation rate of the RTN frame is not applied. This is the convention of the conjunction analysis and of the CDM export. The RTN axes are those of the inertial velocity whatever the frame of the state: for a state in a rotating frame, the covariance of that frame is taken to ICRF as `ToFrame` does, then turned, and the reverse out of RTN ([#1129](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1129); before 13.10.0 the axes were those of the velocity relative to the rotating frame). A rectilinear state (r × v = 0) has no RTN frame: they throw `InvalidOperationException` (#687). |
| `ToStateVector(epoch)`, `ToStateVector(trueAnomaly)` | At the instant of the state's own epoch, in any time scale, the state itself, position, velocity and covariance unchanged, tagged as `epoch` is (#551). At any other instant, the two-body motion without a covariance, for a state in a rotating frame that of its inertial velocity, the result in the frame of the state ([#1129](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1129)): moving the covariance would take the state transition matrix, which this conversion does not compute; a covariance at another epoch is the one of a [covariance propagation](covariance-propagation.md). |
| `Matrix.TransformCovariance(covariance, rotation)` | Pure rotation `diag(R, R)`, valid only between inertial frames. |
| `WithRemediatedCovariance()` | The covariance made positive semi-definite by eigenvalue clipping when rounding made it indefinite, before a propagation ([below](#covariance-indefinite-from-rounding)) |
| A propagation | Not propagated unless the covariance propagation is activated ([Covariance Propagation](covariance-propagation.md)): without it, the covariance stays on the initial orbital parameters, the states of the solution carry none, and no partial derivative is evaluated. With it, in `CovariancePropagationMode.Covariance`, each state of the solution (`PropagationSolution.GetStateVector`, `PropagationSolution.Sample`) carries its propagated covariance; the reads of the propagated spacecraft carry none (#955). |

## Covariance Indefinite From Rounding

A propagation in covariance mode rejects an initial covariance that is not positive semi-definite. When rounding made it
so (a correlation of −1 written as −1.0001, for example), `WithRemediatedCovariance()` returns a
`CovarianceRemediation`:

| Member | Meaning |
|--------|---------|
| `State` | The state itself when its covariance is accepted, otherwise a new state with the same position, velocity, observer, epoch and frame and the remediated covariance |
| `Remediated` | Whether the covariance was changed |
| `SmallestCorrelationEigenvalue` | The smallest eigenvalue of the correlation matrix of the covariance given: negative when it was remediated |

It throws `InvalidOperationException` for a state without a 6×6 covariance, a value that is not finite, a negative
variance or an asymmetry that rounding does not explain. The clipping, its tolerances and its limits are those of the
conjunction analysis; see
[Covariance Propagation](covariance-propagation.md#an-initial-covariance-indefinite-from-rounding).

## The Error of the Air

`AtmosphereError` says how much of the covariance comes from the error of the density of the air, which another object in the same air shares (14.0.0). It
changes neither the state nor its covariance; the [probabilities of collision](conjunction-assessment.md#the-error-of-the-air-that-two-objects-share)
read it. `Cdm.ToStateVector` and the [covariance propagation](covariance-propagation.md#the-density-of-the-air) give it, and
`WithAtmosphereError` sets it on a state whose covariance holds it:

```csharp
// Inputs: state (StateVector, with its covariance), earth (CelestialBody)
// The density known to 15 %; an air twice as dense would move the object by 130 m down, 42 km along its track and 5 m across it
var error = new AtmosphereError(earth, relativeDensityError: 0.15,
    positionSensitivityRtn: new Vector3(-130.0, 42000.0, 5.0), velocitySensitivityRtn: new Vector3(-46.0, 0.07, 0.09));
var known = state.WithAtmosphereError(error);
Console.WriteLine(known.AtmosphereError.IsNone);
```

| Member of `AtmosphereError` | Description |
|-----------------------------|-------------|
| `Body` | The body whose air it is |
| `RelativeDensityError` | The standard deviation of the density, as a share of it |
| `PositionSensitivityRtn`, `VelocitySensitivityRtn` | What a density greater by 100 % would do to the state (m, m/s), along its RTN axes, those of the inertial velocity |
| `IsNone` | Whether the air moves the object by nothing, as on a high orbit: known to be zero, where null is not known |

- `null`, the default, is "not known".
- It follows the state where its covariance does: a change of frame keeps it, and a two-body move, which gives no covariance, gives none.
- An error that moves the state by more than its covariance holds is refused, `ArgumentException`: a defect that the rounding of a message explains, to
  4 significant digits, is accepted, by the rule of [a covariance indefinite from rounding](#covariance-indefinite-from-rounding). In a
  CDM, the state is then read without it and `CdmObjectNotes.AtmosphereErrorRefusal` says why.

## Properties

| Property | Description |
|----------|-------------|
| `Position` | Position vector (m) |
| `Velocity` | Velocity vector (m/s) |
| `Observer` | Central body |
| `Epoch` | Time of state |
| `Frame` | Reference frame |
| `AtmosphereError` | `AtmosphereError`: how much of the covariance comes from the density of the air, null when it is not known ([above](#the-error-of-the-air)) |
| `Covariance` | `Matrix?`: the 6×6 covariance, null when the state carries none; a copy of the one the state holds, which its constructor copied too (#722) |

Two states are equal (`==`, `Equals`, through `OrbitalParameters` or not) when their position, velocity, observer (by
NAIF id), epoch (an instant, whatever its time scale, #512) and frame are; the covariance does not take part. A state is
never equal to a set of elements, its own included ([Keplerian Elements](keplerian-elements.md#equality)).

## Orbital Element Methods

| Method | Description |
|--------|-------------|
| `SemiMajorAxis()` | Semi-major axis (m), −μ/(2ξ): the conic's within 1e-6 of e = 1 too, +Infinity for e = 1 exactly or a zero energy (#459; [the near-parabolic band](keplerian-elements.md#the-near-parabolic-band)) |
| `Eccentricity()` | Eccentricity |
| `Inclination()` | Inclination (rad) |
| `AscendingNode()` | RAAN (rad) |
| `ArgumentOfPeriapsis()` | Argument of periapsis (rad) |
| `TrueAnomaly()` | True anomaly (rad) |
| `MeanAnomaly()` | Mean anomaly (rad) |
| `EccentricAnomaly()` | Eccentric anomaly (rad) |
| `Period()` | Orbital period of an ellipse; an open orbit throws `InvalidOperationException` (#663) |
| `MeanMotion()` | Mean motion (rad/s), √(μ/\|a\|³); Barker's √(μ/(2q³)) for a parabola (#459) |
| `SpecificOrbitalEnergy()` | Vis-viva energy (m²/s²) |
| `SpecificAngularMomentum()` | Angular momentum vector |
| `EccentricityVector()` | Eccentricity vector |
| `PerigeeVector()` / `ApogeeVector()` | Apse position vectors, a(1 − e) P̂ (q P̂ within 1e-6 of e = 1, #737) and −a(1 + e) P̂, the apoapsis of an ellipse only (an open orbit throws `InvalidOperationException`, #737): P̂ the perifocal axis of the elements (Ω, ω, i), defined at e = 0 (at ω from the node); for a state, the part of its eccentricity vector in its orbit plane, normalized, or its unit node vector when that part is zero, x̂ for an equatorial orbit (#686); for a TLE, the axis of its osculating elements at its epoch; mean elements throw, as `ToStateVector()` and `EccentricityVector()` do |
| `PerigeeVelocity()` / `ApogeeVelocity()` | Apse velocities (m/s) |

The velocity of a state in a rotating frame (ITRF93, TIRS, a body-fixed frame) is relative to axes that turn, and no conic
describes the motion on them. Its elements are therefore those of the same state in ICRF ([#1131](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1131),
13.10.0; before, those of the relative velocity: a semi-major axis of 6252 km for 6975 km in low orbit):

- the numbers (`SemiMajorAxis()`, `Inclination()`, `TrueAnomaly()`, `Period()`, ...) are those of
  `state.ToFrame(Frame.ICRF)`, the angles of the plane counted from the equator of the ICRF;
- `ToKeplerianElements`, `ToEquinoctial` and `AtEpoch` return elements whose `Frame` is `Frame.ICRF`;
- the vectors (`SpecificAngularMomentum()`, `EccentricityVector()`, `AscendingNodeVector()`, `PerigeeVector()`,
  `ApogeeVector()`) are the same vectors on the axes of the frame of the state.

A state in an inertial frame (ICRF, GCRF, ECLIPJ2000, TEME, ...) has its elements in that frame, as before, bit for bit.
Elements built by hand in a rotating frame are not converted: give them in an inertial one.

A rectilinear state (r × v = 0: a radial motion, a zero velocity, the centre) or a non-finite one has no orbit plane and
no RTN frame, and every member that reads the plane throws `InvalidOperationException` (#687; SPICE `oscltx` signals
`SPICE(DEGENERATECASE)` on the same states):

- the RTN frame: `CreateRtnRotation()`, `ToRtn`, `FromRtn`, `RotateCovarianceToRtn`, `RotateCovarianceFromRtn` (a matrix
  with zero rows before 11.0.0);
- the plane: `Inclination()`, `AscendingNode()`, `ArgumentOfPeriapsis()`, `AscendingNodeVector()`,
  `DescendingNodeVector()`, `TrueLongitude()`, `TrueLongitude(Time)`, `MeanLongitude()` (0, 0, π, x̂, −x̂, 0 and a
  number, or NaN, before);
- the elements and the two-body motion: `ToKeplerianElements()`, `ToKeplerianElements(Time)`, `ToEquinoctial()`,
  `AtEpoch(Time)`, `TrueAnomaly(Time)` and `ToStateVector(Time)` at another instant, the two-body ephemeris of a
  spacecraft that is not propagated (equatorial elements, NaN or a NaN state before);
- at the centre (r = 0), whose eccentricity vector is zero, so that its anomalies count from the node and its periapsis
  lies along it: also `TrueAnomaly()`, `MeanAnomaly()`, `EccentricAnomaly()`, `EpochAtMeanAnomaly(double)`,
  `ToStateVector(double)`, `PerigeeVector()`, `ApogeeVector()`, `PerigeeVelocity()` and `ApogeeVelocity()` (0, the
  epoch, the state itself, the zero vector or NaN before); and `MeanAnomaly()` of a non-finite state (the message of an
  empty `Nullable` before).

A moving state off the centre keeps `Eccentricity()` (1) and `TrueAnomaly()` (π), the limits of every nearby orbit, and
the members that read no plane. Only r × v = 0 exactly throws: a state near it is ill-conditioned, its plane that of a
small angular momentum.

### An observer without a GM

The elements and the two-body motion of a state are those of its observer's GM. An observer whose GM is not finite and
above 0 (a Lagrange point, a site, a body read from kernels that hold no `BODYnnn_GM`, as Elara with `gm_de440.tpc`) has
none, and the members that need it throw `InvalidOperationException` naming the observer, its NAIF id, its GM and its
`BODYnnn_GM`, the error of `SpiceApi`'s conversions (#714, #725), as SPICE's `oscelt` (`SPICE(NONPOSITIVEMASS)`) and
`conics` (`SPICE(BADGM)`) refuse such a GM (#863, decided by S. Guillet, 2026-12-05):
`ToKeplerianElements()`, `ToKeplerianElements(Time)`, `ToEquinoctial()`, `AtEpoch(Time)`, `ToStateVector(Time)` at
another instant, `ToStateVector(double)`, `EpochAtMeanAnomaly(double)`, `TimeToRadius(double)`, `Period()` and
`MeanMotion()`, each before it computes an anomaly, whatever the eccentricity vector, and so the two-body ephemeris of a spacecraft or a tracked object that is not propagated. Before, the
conversion built elements of an eccentricity of +Infinity, whose check named `eccentricity`, a parameter the caller never
gave, and the other members threw argument errors or returned NaN. The scalar members keep their IEEE values
(`Eccentricity()` +Infinity, or NaN where a component of v × h is exactly 0, as for a planar state of z = vz = 0;
`SemiMajorAxis()` −0, `SemiLatusRectum()` +Infinity, NaN anomalies), which the library reads
where the GM of the centre does not matter. Give the state relative to a body with a GM (`RelativeTo`) to read its
elements. The Lambert solver (`LambertSolver.Solve`) and Gauss's orbit determination
(`InitialOrbitDetermination.CreateFromGaussMethod`) refuse such a centre with the same exception, before any state or
observation is read ([#913](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/913); before, the
solver threw `ArgumentException` for a GM of 0 or below and ran on one not finite, and Gauss's method returned an orbit
without meaning for a GM of 0 and threw Newton-Raphson's divergence error for one not finite). Before that check and any
read, `CreateFromGaussMethod` refuses a null `observer` or `expectedCenterOfMotion` with `ArgumentNullException` naming
it, its observations being `Equatorial` values ([#930](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/930);
before, a `NullReferenceException` from the check of the GM or from the first ephemeris read).

## Conversion Methods

| Method | Description |
|--------|-------------|
| `ToKeplerianElements()` | Convert to Keplerian elements |
| `ToEquinoctial()` | Convert to equinoctial elements |
| `ToEquatorial()` | Right ascension and declination in ICRF, whatever the frame of the state (rotated at its epoch, #680), and the distance |
| `ToFrame(Frame)` | Transform to different reference frame; on a `StateVector` typed as a `StateVector` (11.0.0, R20 of #668), this state when it is in that frame |
| `ToPlanetocentric()` | Longitude, planetocentric latitude and radius of the position in the body-fixed frame of the observer, a `CelestialBody`, at the epoch (`reclat_c`, (0, 0, 0) at the centre of the body and the longitude 0 on the polar axis included, [#777](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/777)); `InvalidOperationException` for another observer (11.0.0, replaces `ToPlanetocentric(Aberration)`, whose correction was not used) |
| `Ltan(SolarTimeKind)` / `Ltdn(SolarTimeKind)` | The local time of the ascending (descending) node at the epoch, on the observer, a `TimeSpan` in [0, 24 h), true by default ([#1000](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1000)); see [Local solar time](celestial-bodies.md#local-solar-time) |
| `ToPlanetodetic()` | Geodetic longitude, latitude and altitude of the position on the ellipsoid of the observer, a `CelestialBody`, in its body-fixed frame at the epoch (`recgeo_c`, (0, π/2, −b) at the centre of the body and the longitude 0 on the polar axis included, #777): `ToPlanetocentric()` then `ToPlanetodetic(body)` in one call, bit for bit; `InvalidOperationException` for another observer (11.0.0) |
| `RelativeTo(ILocalizable, Aberration)` | Typed as a `StateVector` on a `StateVector` (11.0.0); transform to a different center: the state minus the new center as the current center sees it, corrected by the aberration; the state itself is not moved in time, so the result is not the object seen from the new center with light time (for a site, `Site.GetEphemeris`, [#489](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/489)) |
| `Inverse()` | Invert position and velocity |
| `ToTle(string, int, string, TleFitOptions)` | Convert to TLE format (a fit of SGP4 mean elements in TEME), the name, NORAD id and COSPAR id in the order of `Tle.Create`, the other fields and the fit in `TleFitOptions` (decision 113 of #668); an orbit about the Earth only, `InvalidOperationException` naming the centre otherwise (#607); then, before the fit, `ArgumentNullException` (`name`), `ArgumentException` (`cosparId`) and `ArgumentOutOfRangeException` (`noradId`), as `Tle.Create` throws them, and `TleFitOptions` checks its revolution and element set numbers at init (#765) |

## See Also

- [Keplerian Elements](keplerian-elements.md)
- [Orbit Creation](../tutorials/orbit-creation.md)
