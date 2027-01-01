# Celestial Bodies

## CelestialBody

`CelestialBody` represents a planet, moon, or star with physical properties and ephemeris access.

### Properties

| Property | Description |
|----------|-------------|
| `NaifId` | NAIF ID code |
| `Name` | Body name |
| `GM` | Gravitational parameter (m³/s²), in the seconds of `ReferenceSystem.TimeScale`; see [The GM of a body](#the-gm-of-a-body) |
| `ReferenceSystem` | The system of the motion about the body: its inertial axes, its time scale and its gravitational parameter (14.0.0); see [The reference system](#the-reference-system-of-a-body) |
| `Mass` | Mass (kg) |
| `EquatorialRadius` | Equatorial radius (m) |
| `PolarRadius` | Polar radius (m) |
| `Flattening` | Flattening coefficient |
| `Frame` | The frame attached to the body, which turns with it; the inertial one is `ReferenceSystem.InertialFrame` |
| `J2` | Second zonal harmonic (oblateness) |
| `J3` | Third zonal harmonic |
| `J4` | Fourth zonal harmonic |
| `SphereOfInfluence` | Sphere of influence radius (m) |
| `HasAtmosphericModel` | Whether an atmospheric model was given (an Earth without one still has the NRLMSISE-00 default of its drag and getters) |
| `Atmosphere` | The atmosphere its drag reads: its model, NRLMSISE-00 at nominal space weather for an Earth without one, null for another body without one (public since 11.0.0, R06 of #668; `PropagationSolution.Options.Atmosphere` reports it) |
| `Albedo` | Bond albedo for reflected sunlight |
| `ThermalEffectiveTemperature` | Effective radiating temperature in Kelvin |
| `ThermalEmissivity` | Thermal emissivity |

### Constructors

| Constructor | Description |
|-------------|-------------|
| `CelestialBody(NaifObject naifObject)` | Create from NAIF object |
| `CelestialBody(NaifObject, Frame, Time, GeopotentialModelParameters)` | Create with geopotential |
| `GeopotentialModelParameters.Egm2008(degree)`, `GeopotentialModelParameters.ForEarth(path, degree, tideSystem, gravitationalParameter, referenceRadius)`, `GeopotentialModelParameters(path, degree, body, frame, gravitationalParameter, referenceRadius)`, and the same with a `Stream` instead of the path | The gravity model of one body: EGM2008 for the Earth, embedded in the library to degree 70, another model of the Earth with `ForEarth`, both with [the tides](force-models.md#the-tides-of-the-earth), or a model file of another body with its axes and its constants (14.0.0); refused on another body; see [Force Models](force-models.md#geopotential-model-parameters). A value, which builds any number of bodies and propagations, on any thread (#674) |
| `CelestialBody(NaifObject, geopotentialModelParameters = null, atmosphericModel = null, albedo = 0, thermalEffectiveTemperature = 0, thermalEmissivity = 0, gravitationalParameter = null)` | Create with a geopotential, an atmosphere, radiation properties and a gravitational parameter of your own (named arguments, e.g. `albedo: 0.3`); without one, the one of its system; see [The GM of a body](#the-gm-of-a-body) |

A body built from its identifier (`new CelestialBody(id)`, `CelestialItem.Create(id)`) reads its constants from the
loaded kernels through the data provider (`SpiceApi.GetCelestialBodyInfo` for the default `SpiceDataProvider`):

- its name, which SPICE gives (`bodc2n_c`, built-in names or a kernel's `NAIF_BODY_NAME`); an identifier SPICE does not
  name throws `ArgumentException` (#672), as one that is not a celestial body does (#560), and one of 1000000000 and
  above, a star's (`IsStar`), before any read, naming `naifId`, whatever the kernels name: build a [Star](stars.md)
  ([#931](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/931); before 11.3.1 the native record gave such an identifier a kernel names the Sun and 0, and the constructor then
  threw "Invalid Naif Id" naming no parameter);
- its GM from `BODYnnn_GM`, 0 when the kernel pool has none (Elara, Nereid: 39 bodies of `pck00011.tpc` have radii and
  no GM in `gm_de440.tpc`); such a body, as a Lagrange point or a site, which have a GM of 0, has no orbits about it:
  the conversions of orbital parameters about it and their two-body motion throw `InvalidOperationException` naming
  its `BODYnnn_GM` (#863, decided by S. Guillet, 2026-12-05; [StateVector](state-vector.md#an-observer-without-a-gm)),
  a propagation about it throws `ArgumentException` (`spacecraft`), and an impulse given it as `maneuverCenter` is
  refused before the run with `InvalidOperationException` ([Spacecraft](spacecraft.md)); the body keeps the GM its data
  provider gives, and its mass GM / G, whatever it is: 0 as above, and NaN, an infinity or a negative value from a
  provider that gives one (a record added to a `MemoryDataProvider`, a custom `IDataProvider`), which are refused at
  the same places, each requiring a GM finite and above 0, and by `LambertSolver.Solve` and
  `InitialOrbitDetermination.CreateFromGaussMethod` about the body
  ([#913](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/913)); a propagation refuses a
  third body whose GM is NaN, ±Infinity or negative with `ArgumentException` before anything changes, a GM of 0
  accepted, its third-body acceleration zero ([#940](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/940),
  [Propagators](propagators.md#propagation-loop)), and the other uses take it as it is (the scalar members of orbital parameters about the body keep their IEEE values,
  `EvaluateGravitationalAcceleration` gives its point mass)
  ([#935](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/935), decided by S. Guillet,
  2026-12-07);
- its radii from `BODYnnn_RADII`, 0 when the pool has none (Pallas, Nix, Didymos), the flattening then 0;
- its body-fixed frame, the one `cnmfrm_c` associates with its name; a body without one (Kerberos, Styx) throws
  `InvalidOperationException`, and a barycentre (0 to 9), which has none, `ArgumentException` naming `naifId`: build it
  with `new Barycenter(id)` or `CelestialItem.Create(id)`
  ([#818](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/818); before 11.0.0 the `InvalidOperationException` of a body without a frame).

Before #672 a missing `BODYnnn_RADII` or `BODYnnn_GM` left the GM 0 and the frame undefined, so Pallas could not be
built and Elara was built with a garbage frame name. A site identifier (399013, DSS-13) builds a body named after the site,
of GM 0 and frame `DSS-13_TOPO`, about its body (`CenterOfMotionId` 399, `BarycenterOfMotionId` 3, `IsAsteroid` false;
before 11.0.0 an asteroid about the Sun, [#651](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/651)):
build a `Site` instead. The rule needs SPICE to name the body (identifier / 1000): SPICE's NOTO (398989) and NEW NORCIA
(398990), ESA stations of no body 398, are classed as an asteroid, 1001 to 999999999; as observers of the reads by
identifiers they are objects of the kernels read by their identifier
([#750](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/750), see the
[SPICE API](spice-api.md)), and so is `CelestialItem.Create` of them when no kernel gives them a frame, while `new CelestialBody` of them throws
`ArgumentException` (`naifId`) once it has read their information, which holds no frame: they are no body
([#760](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/760); before 11.0.0 both threw `InvalidOperationException` "frame can't be defined"). A kernel that
associates a frame with one of them (`OBJECT_398989_FRAME`) makes it a body of that frame, from `new CelestialBody` and
`CelestialItem.Create` alike, as `earth_topo_201023.tf` does
DSS-13.

A body built from custom parameters (the protected constructors of `CelestialItem` and `CelestialBody` for a subclass of
your own, and both [`Star`](stars.md#constructors) constructors) takes its mass in kg, finite and not negative, its GM
the mass times `Constants.GravitationalConstant`: NaN, an infinity and a negative mass throw
`ArgumentOutOfRangeException` naming `mass`, before anything is built or read, the item listed nowhere
([#929](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/929), decided by S. Guillet,
2026-12-07; before, NaN and +Infinity were accepted, a NaN or infinite GM with them, and a negative mass threw
`ArgumentException` naming no parameter), as for a [spacecraft](spacecraft.md) since #800. A mass of 0 is accepted; its
GM of 0 is refused where a GM is needed, as that of a body of the kernels without `BODYnnn_GM` above.

### Methods

An `Aberration` argument of these methods is `Aberration.None` by default, but `IsOcculted`, `ShadowFraction` (`Aberration.LT`)
and the planetocentric `SubObserverPoint` (required): [the default aberration](enumerations.md#the-default-aberration).

| Method | Description |
|--------|-------------|
| `GetEphemeris(Time, ILocalizable, Frame, Aberration)` | Get state at epoch, a `StateVector` (11.0.0: typed `OrbitalParameters` before, R20 of #668) |
| `GetEphemeris(Time, ILocalizable)` | Get state at epoch in ICRF without correction, bit for bit the read with `Frame.ICRF` and `Aberration.None` (11.0.0) |
| `GetEphemeris(Window, ILocalizable, Frame, TimeSpan, Aberration)` | Get states over window, `StateVector`s: every step from the start, in the window's calendar, up to its end (across a leap second the end bounds them, #682); a step of zero or less throws `ArgumentOutOfRangeException` (`stepSize`; since 11.0.0, R11 of #668) |
| `GetEphemeris(Window, ILocalizable, TimeSpan)` | Get states over window in ICRF without correction (11.0.0) |
| `GetOrientation(Frame, Time)` | Get body orientation |
| `GeosynchronousOrbit(double, double, Time)` | Compute geosynchronous orbit, of the sidereal rotation period of the body frame at the epoch |
| `GeosynchronousOrbit(double, double, Time, TimeSpan)` | Compute geosynchronous orbit of a declared period |
| `SunSynchronousOrbit(double, double, in Time, TimeSpan, OrbitalNode, SolarTimeKind, double)` | A sun-synchronous orbit from the local time of a node ([#1000](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1000)): the satellite at that node at the epoch, the node and the inclination on the equator of date, ω π/2 by default; the overload `(eccentricity, epoch, nbOrbitPerDay, localTimeOfNode, …)` takes the semi-major axis of `nbOrbitPerDay` orbits per true solar day; see [Local solar time](#local-solar-time) |
| `LocalSolarTime(double, in Time, SolarTimeKind)` | The local solar time at a planetocentric east longitude, a `TimeSpan` in [0, 24 h) ([#1000](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1000)); see [Local solar time](#local-solar-time) |
| `FindDistanceWindows(...)` | Find the windows of the distance of a target seen from this item, the observer (`WindowSearches`) |
| `FindCoordinateWindows(...)` | Find the windows of a coordinate of a target seen from this item, the observer (`WindowSearches`) |
| `FindOccultationWindows(...)` | Find occultation/eclipse windows seen from this item, the observer (`WindowSearches`, [Occultations](occultations.md)) |
| `AngularSeparation(Time, ILocalizable, ILocalizable, Aberration)` | Compute angular separation |
| `SubObserverPoint(CelestialBody, Time, Aberration)` | The planetocentric coordinates of this item seen from the body in its body-fixed frame: the longitude and latitude of the sub-observer point and the distance to the body's centre, CSPICE `reclat_c` of the read ((0, 0, 0) at the centre, the longitude 0 on the polar axis; [#777](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/777): asin(z / r) before, up to 1.8e-8 rad off near the axis); the coordinates of the `INTERCEPT/ELLIPSOID` point, with a correction the item read from the body, not `subpnt_c`'s light time ([Sub-observer points](#sub-observer-points-and-ground-tracks)) |
| `SubObserverPoint(CelestialBody, Time, SubPointMethod, Aberration, ReferenceEllipsoid)` | The sub-observer point as CSPICE's `subpnt_c` computes it, a `SurfacePoint` (`SurfacePoints`, an extension of every `ILocalizable`, [#996](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/996)) |
| `GroundTrack(CelestialBody, Window, TimeSpan, SubPointMethod, Aberration, ReferenceEllipsoid)` | The sub-observer points at `window.Sample(step, includeEnd: true)`, the near point by default (`SurfacePoints`, #996) |
| `GetAtmosphere(double)` / `GetAtmosphere(AtmosphericContext)` | Get atmospheric data: from the configured atmospheric model of the body; for an Earth without one, NRLMSISE-00 at nominal space weather (the atmosphere of its drag) when the context holds the geodetic position and the epoch, and otherwise the U.S. Standard Atmosphere 1976 (`EarthStandardAtmosphere`), its base atmosphere, which needs the altitude only: `GetAtmosphere(double)` and every altitude-only or partial context (decided by S. Guillet, 2026-11-14); a null context, which holds no altitude, and another body without a model give a NaN temperature and a zero pressure and density. `GetAirDensity`, `GetAirPressure` and `GetAirTemperature` give the same values (#674) |

### Example

```csharp
// Inputs: epoch (Time)
var earth = PlanetsAndMoons.EarthBody;
var moon = new CelestialBody(PlanetsAndMoons.Moon);
var state = moon.GetEphemeris(epoch, earth, Frame.ICRF, Aberration.None);
```

### The reference system of a body

Axes, a time scale and a gravitational parameter go together: a motion counted in the seconds of one scale with the GM of
another drifts by about 20 m a day in low Earth orbit, with no error. So a body holds the three in one object,
`CelestialBody.ReferenceSystem` (14.0.0, [#1136](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1136)), which the library builds and uses everywhere; it is read,
never chosen.

| `ReferenceSystem` | About the Earth | About any other body |
|-------------------|-----------------|----------------------|
| `Center` | the Earth | the body |
| `InertialFrame` | the axes of the ICRF | the axes of the ICRF |
| `InertialFrameName` | `GCRF` | `ICRF` |
| `TimeScale` | TT | TDB |
| `GravitationalParameter` | its GM | its GM |

These are the geocentric system and that of the planetary ephemerides of the IERS Conventions (2010), IERS Technical
Note 36, chapter 10. `ReferenceSystem.InertialFrame` does not turn; the frame attached to the body, which turns with it, is
`CelestialBody.Frame`.

A `GravitationalParameter` is a number with the scale of its seconds, TT or TDB, and `In(scale)` gives the same attraction in
the other one: `GM_TT = GM_TDB (1 − L_G) / (1 − L_B)`, with the defining constants L_G = 6.969290134e-10 and
L_B = 1.550519768e-8 (same reference, table 1.1). The GM of DE440 (TDB), 3.986004355070e14 m³/s², is 3.986004414e14 in TT,
within 2.3e-10 of that of EGM2008. Another scale, or a value not finite and above 0, throws `ArgumentOutOfRangeException`.

#### The GM of a body

A body has one GM, which the library chooses by its system; there is nothing to set (14.0.0, [#1136](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1136)):

| Body | `CelestialItem.GM` | Its attraction on an orbit about another body |
|------|--------------------|-----------------------------------------------|
| The Earth | 3.986004415e14 m³/s², the TT value of a geocentric orbit (IERS Technical Note 36, table 1.1), EGM2008's and GMAT's | the GM of the kernels, the TDB value of the planetary ephemerides |
| Any other body | the GM of the kernels, a TDB value | the same |
| A body given a GM | the GM given, in the seconds of its system | the GM given, in TDB |

`CelestialItem.GM` is in the orbits about the body, their elements and their maneuvers, the central term of its gravity field
and the reference orbit of a Lambert problem. `SpiceApi.GetCelestialBodyInfo` keeps giving what the kernels hold, and so a
body built from the record of a `MemoryDataProvider` keeps the GM of that record.

A GM of your own is given to the constructor with its scale, and the body converts it:

```csharp
// The Earth of a run to compare with a tool that takes the GM of DE440 for a geocentric orbit
double kernelGm = SpiceApi.Instance.GetCelestialBodyInfo(PlanetsAndMoons.Earth.NaifId).GM;
var earth = new CelestialBody(PlanetsAndMoons.Earth,
    gravitationalParameter: new GravitationalParameter(kernelGm, TimeScale.TT));

Console.WriteLine(PlanetsAndMoons.EarthBody.ReferenceSystem.TimeScale);              // TT
Console.WriteLine(PlanetsAndMoons.EarthBody.ReferenceSystem.InertialFrameName);      // GCRF
Console.WriteLine(PlanetsAndMoons.EarthBody.ReferenceSystem.GravitationalParameter); // 398600441500000 m³/s² (TT)
Console.WriteLine(earth.ReferenceSystem.GravitationalParameter);                     // 398600435507022.6 m³/s² (TT)
```

Before 14.0.0 the Earth took the GM of the kernels, a TDB value, with TT seconds: 1.5e-8 too small, a drift along the orbit
of about 20 m a day in LEO, 10 m for GPS and 8 m in GEO. The position and the velocity of a state given do not change; its
semi-major axis does, by 0.1 m in LEO and 0.6 m in GEO. Against the measured orbit of Sentinel-1, a run with the solid tides and
relativity has no drift left with the TT value and 19 m a day with that of the kernels
([Validation](../guides/validation.md#the-gm-of-the-earth-on-the-measured-orbit)).

Two bodies of one identifier and of different GMs are two models. An orbit about one is refused where the other is the
centre: the target orbit of a [maneuver](impulse-maneuvers.md), the two states of a [Lambert problem](lambert.md), the
listed bodies of a propagation ([#674](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/674)).

### Atmospheric Context

`GetAtmosphere(AtmosphericContext)` reads the atmosphere at a point given as an `AtmosphericContext`
(`IO.Astrodynamics.Atmosphere`), a record of SI values:

| Member | Description |
|--------|-------------|
| `AtmosphericContext.FromAltitude(double)` | A context of the altitude alone (m): the U.S. Standard Atmosphere 1976 of a model-less Earth |
| `AtmosphericContext.FromPlanetodetic(Planetodetic, Time)` | A full context: the altitude, geodetic latitude and longitude of the `Planetodetic` and the epoch, which NRLMSISE-00 needs (11.0.0, R20 of #668: it replaces `FromPlanetodetic(altitude, geodeticLatitude, geodeticLongitude, epoch)`, whose three doubles ran in the order opposite to that of `Planetodetic`) |
| `AtmosphericContext.Altitude` | Altitude above the reference ellipsoid, m |
| `AtmosphericContext.GeodeticLatitude` / `AtmosphericContext.GeodeticLongitude` | Geodetic latitude and longitude, rad, null when not given |
| `AtmosphericContext.Epoch` | The epoch, null when not given |

```csharp
// Inputs: epoch (Time)
var earth = PlanetsAndMoons.EarthBody;
var context = AtmosphericContext.FromPlanetodetic(
    new Planetodetic(longitude: 2.35 * Constants.Deg2Rad, latitude: 48.85 * Constants.Deg2Rad, altitude: 400e3), epoch);
double density = earth.GetAirDensity(context); // kg/m³, NRLMSISE-00 at nominal space weather
```

### Local solar time

The local solar time of a point of a body, the local time of the nodes of an orbit and the sun-synchronous orbits built
from it ([#1000](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1000), design PR
[#1009](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1009), approved by S. Guillet,
2026-12-17). Each is a time of day, a `TimeSpan` in [0, 24 h) to the nearest tick, of one of two kinds
(`SolarTimeKind`, `IO.Astrodynamics.TimeSystem`):

| Kind | Definition | Bodies |
|------|------------|--------|
| `SolarTimeKind.True` (the default) | CSPICE `et2lst_c` without its rounding to the second: (λ − λ☉ + π), λ☉ the planetocentric longitude of the Sun seen from the centre of the body with LT+S, in its body-fixed frame (`CelestialBody.Frame`) at the epoch (the correction whose seconds equal `et2lst_c`'s at every one of 36 000 samples on the Earth and Mars) | Every body but the Sun; on a body other than the Earth a clock reading in local hours, 1/24 of the body's true solar day, not an SI duration |
| `SolarTimeKind.Mean` | At a longitude, UT1 from midnight plus the longitude (mean solar time at Greenwich being UT1), UT1 − UTC from the Earth orientation parameters of the process (`Configuration.SetEarthOrientationParameters`, [#994](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/994), which also make the ITRS the body-fixed frame of the Earth); without them UT1 is taken as UTC (within 0.9 s), while the true kind reads the real rotation of ITRF93: the two kinds can then differ by up to 0.9 s beyond the equation of time. For a node, 12 h + (α_node − α_m), the node on the IAU 2006 mean equator and equinox of date and α_m the right ascension of the mean Sun of Aoki et al. (1982), the IAU 1982 GMST relation (confirmed by S. Guillet, 2026-12-18), which reads no UT1 (2.5 ms for 0.9 s of UT1 − UTC) | The Earth only; another body throws `ArgumentException` (`kind`) |

The two kinds differ by the equation of time, up to about 16 min.

| Member | Description |
|--------|-------------|
| `CelestialBody.LocalSolarTime(double, in Time, SolarTimeKind)` | At a planetocentric (or geodetic, the same angle) east longitude, rad: any finite longitude, reduced; one not finite `ArgumentOutOfRangeException` (`longitude`) |
| `Site.LocalSolarTime(in Time, SolarTimeKind)` | The body's at the longitude of the site's `Planetodetic` |
| `OrbitalParameters.Ltan(SolarTimeKind)` / `Ltdn(SolarTimeKind)` | The local time of the ascending (descending) node of the orbit at its epoch, on its observer: the node of the plane of r × v of the osculating state on the equator of date (the body frame for the true kind, the mean equator of date for the mean), not on the ICRF equator, from which the precession alone moved it by about 1.4 min of local time by 2026; LTDN = LTAN + 12 h exactly. The geometric local time of the node at the epoch, not that of the next crossing, which differs by \|Ω̇ − n☉\| times the time to it (none for a sun-synchronous orbit). `InvalidOperationException` for an observer that is not a `CelestialBody` or is the Sun, a plane within 1e-12 rad of the equator, or mean elements; a `Tle` gives the plane of its SGP4 state |
| `CelestialBody.SunSynchronousOrbit(double semiMajorAxis, double eccentricity, in Time epoch, TimeSpan localTimeOfNode, OrbitalNode node = Ascending, SolarTimeKind kind = True, double argumentOfPeriapsis = π/2)` | The elements in ICRF, the satellite at the node `node` at the epoch, the node at the local time given (`Ltan`/`Ltdn` of the elements give it back to the rounding), the inclination of the closed form cos i = 2 a^3.5 (1 − e²)² n / (3 √GM (−J2) R²) on the equator of date of the kind (J2 acts about the pole of date), ω from the node on that equator. `ArgumentOutOfRangeException` for an eccentricity not finite or outside [0, 1), a local time outside [0, 24 h), a non-finite ω, or a semi-major axis without a sun-synchronous inclination (above about 12 350 km for the Earth); `ArgumentException` for a perigee below the equatorial radius (`semiMajorAxis`) or the mean kind about another body than the Earth (`kind`); `InvalidOperationException` for the Sun, a body without J2 (`BODYnnn_J2`), or one whose body-fixed pole is 90° or more from its orbital angular momentum (the Sun moves retrograde on its equator; SPICE's IAU frames give every planet its north pole on the north side of the invariable plane, so none of them) |
| `CelestialBody.SunSynchronousOrbit(double eccentricity, in Time epoch, int nbOrbitPerDay, TimeSpan localTimeOfNode, …)` | The same with the semi-major axis of `nbOrbitPerDay` orbits per `TrueSolarDay`, a = ∛(GM (T / `nbOrbitPerDay`)² / 4π²), T the true solar day of the epoch; `nbOrbitPerDay` below 1 `ArgumentOutOfRangeException` |

Checked against `tools/local_solar_time_reference`: the true time within half a tick (the rounding of the `TimeSpan`) of
`et2lst_c`'s arithmetic on the Earth and Mars, the mean within a tick of UT1 = UTC plus the longitude, the true local time
of the nodes within the microsecond of CSPICE and the mean within 7.1e-3 s times max(1, |cot i|) of Aoki's mean Sun on
the IAU 1976 mean equator of date, and Landsat 8: mean LTDN 10:12:35 on 2026-05-01, within its specified
10:00 ± 15 min.

```csharp
// Inputs: epoch (Time)
var earth = PlanetsAndMoons.EarthBody;
TimeSpan toulouse = earth.LocalSolarTime(1.44 * Constants.Deg2Rad, epoch);                     // true, et2lst_c's
TimeSpan toulouseMean = earth.LocalSolarTime(1.44 * Constants.Deg2Rad, epoch, SolarTimeKind.Mean);

// A sun-synchronous orbit of mean local time of the descending node 10:30, the satellite at the node at the epoch
var sso = earth.SunSynchronousOrbit(7_080_000.0, 0.0012, epoch, TimeSpan.FromHours(10.5),
    OrbitalNode.Descending, SolarTimeKind.Mean);
TimeSpan ltdn = sso.Ltdn(SolarTimeKind.Mean); // 10:30, to the rounding
TimeSpan ltan = sso.Ltan();                   // the true local time of the ascending node
```

## CelestialItem

`CelestialItem` is the shared base abstraction for natural bodies, spacecraft, and other localizable objects.

| Method | Description |
|--------|-------------|
| `GetGeometricStateRelativeTo(Time, CelestialItem)` | Get geometric state relative to a reference body in ICRF |
| `AngularSize(double distance)` | Compute angular diameter |
| `IsOcculted(CelestialItem, OrbitalParameters, Aberration)` | Type of occultation at an instant ([Occultations](occultations.md)) |
| `WriteEphemeris(FileInfo)` | Throws `NotSupportedException` on a natural body, whose ephemeris comes from the kernels; overridden by `Spacecraft` and `Star`, which write their states as an SPK |

`Satellites` lists the items whose initial orbital parameters have the item as observer: the instances, by reference,
held weakly, so that a spacecraft referenced nowhere else leaves it when the garbage collector collects it, and safe
across threads, constructions about one body on several threads included (#676). Two items of one NAIF id are both
listed; an item is listed at the end of its constructor, after every check, so a constructor that throws lists nothing;
the order of the enumeration is not specified, and `Count` enumerates. A natural body or a barycentre is listed by its
observer, a spacecraft or a body of custom parameters by a `CelestialBody` observer only. Before 11.0.0 it was a set
compared by NAIF id, without a lock, that kept its items alive.

The implementation uses a reference-body strategy for relative ephemerides to avoid numerical issues from subtracting large SSB vectors.
When CSPICE cannot read the pair (an observer or a target that is a site, a spacecraft not from a kernel or a star), the
library applies the aberration corrections itself, as CSPICE's `spkaps` does
([#491](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/491)): the light time of `spkltc`, one
iteration for `LT` and `XLT`, converged for `CN` and `XCN`, the target taken at t − lt (t + lt for the transmission
cases) and the velocity scaled by the rate of the light time; for the `+S` corrections, the stellar aberration of
`stelab` (`stlabx` for transmission) of that position, with its rate from the observer's acceleration. A site given by
its coordinates as the target takes this path for every observer when the correction is not `None`, as `spkcpt_c`
corrects it ([#489](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/489),
[Light time of a site](sites.md#light-time-of-a-site)).

The corrected state is rotated to the output frame as `spkezr` rotates it
([#593](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/593)): an inertial frame, or a frame
centred on the observer (the topocentric frame of the observing site), at the epoch of the observation; any other
non-inertial frame at t − lt_c (t + lt_c for the transmission corrections), lt_c the light time from the observer to the
frame's centre by the method of the correction (that of the target when the centre is the target), with the derivative
of the rotation scaled by 1 ∓ dlt_c/dt, as CSPICE's `zzcorsxf`. The centre of a SPICE frame is SPICE's (`frinfo_c`); that
of the library's frames the site of a site frame, the spacecraft of a spacecraft frame, the Earth for TEME, CIRS and
TIRS. The centre may be a third object, neither the observer nor the target: the site of a site frame (a site given by
its coordinates included), the spacecraft of a spacecraft frame (a managed spacecraft with an attitude or a
spacecraft from a kernel), a site of the kernels, a body, or any other object, read from SPICE by its identifier (a frame
given by name centred on a spacecraft), which throws `InvalidOperationException` where SPICE has no state of it, as
`spkezr` does. Measured against `spkezr`, `spkcpo` and `spkcpt` (locus `CENTER`): 1.7e-5 m and 1.1e-8 m/s in ITRF93 and the
topocentric frame of DSS-13, and in the frame of a site given by its coordinates centred on a third object; 2.4e-4 m in
MOON_ME centred on the target, the resolution of SPICE's own MOON_ME rotation within a few ulps of its epoch; 1.7e-5 m
in the frame of a spacecraft propagated with an attitude law that gives the rotation of ITRF93 (#955, C9: 1.7e-3 m
before, when it was a record of that rotation read at the 100 ns of the epoch of its centre, where CSPICE reads the double
of that epoch, 6e-8 s apart at most in 2024). Before 11.0.0 the frame was evaluated at the epoch of the observation: the Moon from
DSS-13 with `LT` 620 m off in ITRF93 and 1.48 km in MOON_ME, a site given by its coordinates 38 km off in its own
topocentric frame from the Moon. The CSPICE path (an observer and a target SPICE reads) is `spkezr`'s; in a frame only
the library holds (TEME, CIRS, TIRS, an `ItrsFrame`, the frame of a site given by its coordinates, the frame of a
managed spacecraft with an attitude), it reads J2000 and rotates by the same rule
([#739](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/739)): at t ∓ lt_c with the rate of
lt_c, lt_c the light time of the frame's centre from the observer (both read from the solar system barycenter, the
centre the frame's site or spacecraft, or the Earth from SPICE for TEME, CIRS, TIRS and an `ItrsFrame`), at the epoch for a geometric
read and in a frame centred on the observer. Measured against `spkezr` in the frame of a site given by its coordinates
(an SPK and a TK frame of the site) and in the frame of a spacecraft oriented as ITRF93 by an attitude law, the Moon from
the Earth and the Earth from the Moon: 3.3e-7 m and 7.6e-9 m/s, and 3.3e-7 m and 7.1e-7 m/s (the rate of the law, its
central difference over ±0.5 s; 1.6e-3 m before #955, the resolution of the epoch of a record); TEME, CIRS and TIRS 0 from the ICRF read rotated at the epoch of the Earth, the closed form that reproduces
`spkezr` in ITRF93 to 2.4e-7 m. Before 11.0.0 this path rotated at the epoch of the observation whatever the correction:
the Earth from the Moon with `LT` 3.9e4 m off in TIRS and in those two frames, the Moon from the Earth 620 m in the frame
of a site and 670 m in that of a spacecraft, 4.3 mm in TEME and 0.9 mm in CIRS.

## Sub-observer points and ground tracks

The point of a body's surface below an observer, as CSPICE's `subpnt_c` computes it
([#996](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/996)), is an extension of every
`ILocalizable` (`SurfacePoints`, in `IO.Astrodynamics.Body`): a spacecraft (propagated, from a TLE or from the kernels), a
site or a celestial item.

```csharp-signature
public SurfacePoint SubObserverPoint(ILocalizable observer, CelestialBody target, in Time epoch, SubPointMethod method,
    Aberration aberration, ReferenceEllipsoid datum)
```

and `GroundTrack(observer, target, window, step, method, aberration, datum)`, an `IReadOnlyList<SurfacePoint>`. Both
extend `ILocalizable` (`observer` the receiver); `aberration` is `Aberration.None` and `datum` null by default, and the
`method` of `GroundTrack` is `SubPointMethod.NearPoint` by default.

The common use is one call: `spacecraft.SubObserverPoint(earth, epoch, SubPointMethod.NearPoint)` for the point under a
spacecraft (its `Planetodetic`, its `ObserverAltitude`), `spacecraft.GroundTrack(earth, window, step)` for the track a
map draws.

| `SubPointMethod` | The point, on the ellipsoid of the target's radii |
|---|---|
| `NearPoint` | `NEAR POINT/ELLIPSOID`: the point nearest the observer, below it along the normal (`nearpt_c`); its geodetic longitude and latitude are the observer's on the shape, the point of a ground track on a map |
| `Intercept` | `INTERCEPT/ELLIPSOID`: the point on the line from the observer to the centre (`surfpt_c`); its planetocentric longitude and latitude are the observer's; the far side from an observer inside the ellipsoid, as `subpnt_c` |

The result is a `SurfacePoint` (`IO.Astrodynamics.Surface`, shared with the surface intercept of
[#999](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/999)): `Position` and `ObserverToPoint`
(`subpnt_c`'s `srfvec`) in the body-fixed frame of the target at `TargetEpoch` (`trgepc`), `Range`, `Planetodetic` and
`Planetocentric` of the point, and `ObserverAltitude`, the geodetic altitude of the observer's geometric position. Under
the "+S" corrections `ObserverToPoint` is `subpnt_c`'s apparent vector, the line of sight corrected for the stellar
aberration, so `Position` − `ObserverToPoint` is not the observer's position.

**The datum.** The point is always on the shape of the target, the ellipsoid of its three radii; `datum` is the datum of
the coordinates returned only, `CelestialBody.GeodeticDatum` of the target by default (WGS84 for the Earth)
([#995](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/995)). On WGS84 a point of the
`pck00011` Earth has an altitude of −0.400 m (equator) to −0.414 m (poles), and `ObserverAltitude` is the observer's
height above WGS84, `Range` plus that altitude for the near point; the near point of the shape read on WGS84 is within
1.4 cm horizontally of the observer's own WGS84 coordinates (2.2e-9 rad at the Moon's distance, 1.3e-10 rad at 400 km).

**The light time.** As `subpnt_c`: the observer at the epoch, the target's position and orientation at the light time of
the sub-observer point (CSPICE's `zzsfxcor`: one update for LT and XLT, converged for CN and XCN), the stellar aberration
of the "+S" corrections on the line of sight of the point. Against `subpnt_c` (`tools/subpoint_reference`, five Earth
orbits from LEO to GEO and a Molniya, LRO on the Moon, DSS-13 and a site from coordinates on the Moon and the Earth),
the near point and the intercept are within 1.7e-5 m without correction, 3.1 mm with LT and CN, 1.6 cm with "+S", the target epoch within
one tick (`SubObserverPointReferenceTests`). The planetocentric `SubObserverPoint(CelestialBody, Time, Aberration)` of
`CelestialItem` and `Site` keeps reading the observer from the target, the light time from its centre: 0.18 km (LRO) to
1.3 km (GEO) from `subpnt_c` with a correction, the same point without.

**Near point or intercept, geodetic or planetocentric.** Plotted as a geodetic latitude, the planetocentric latitude of
the observer misplaces the point by up to 0.19° at 45°, about 20 km on a map (0.18° from 400 km, 0.029° from GEO); the
two points themselves are 1.26 km apart seen from 400 km at 45°, 18 km from GEO altitude, and coincide at the equator
and the poles.

**The ground track.** The points at `window.Sample(step, includeEnd: true)`, in the scale of the window's start, the end
appended, each the `SubObserverPoint` of its epoch; a step of zero or less throws `ArgumentOutOfRangeException` (`step`)
at the call, and a window that leaves the trajectory of a propagated spacecraft, or meets a gap between its tables,
`InvalidOperationException` before any point. The longitudes are in (−π, π], as `recgeo_c`'s: a map splits the track
where it crosses the antimeridian.

**Exceptions.** `ArgumentNullException` for a null observer or target; `ArgumentException` (`target`) for a target
without radii, (`observer`) for the target itself; `ArgumentOutOfRangeException` (`method`, `aberration`) for a value
outside its enumeration; `InvalidOperationException` for an observer at the centre of the target, where neither point is
defined (`subpnt_c`'s error), and for a read the data cannot give, as `GetEphemeris`.

## See Also

- [Predefined Objects](predefined-objects.md)
- [Force Models](force-models.md)
