# Stars

## Star

A star of a catalog: its position at the catalog epoch, its proper motion, its parallax and its radial velocity, moved
along a straight line to any epoch. `Star` derives from `CelestialBody`; its NAIF identifier is 1 000 000 000 plus its
catalog number, from 0 to 1 147 483 647 ([#936](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/936)), and every identifier from 1 000 000 000 is a star's (`IsStar`), the star of catalog number 0 included,
read by the library and not by SPICE (`IsSpiceBacked` false), which the natural-body reads by identifier refuse
([#931](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/931): before 11.3.1 the star of catalog number 0 was neither a star nor an asteroid, so a read with it as observer went
to SPICE, which knows no such object, and threw).

### Constructors

```csharp-signature
Star(int catalogNumber, string name, double mass, string spectralType, double visualMagnitude, double parallax,
    Equatorial equatorialCoordinatesAtEpoch, double declinationProperMotion, double rightAscensionProperMotion,
    double declinationSigma, double rightAscensionSigma, double declinationSigmaProperMotion,
    double rightAscensionSigmaProperMotion, Time epoch)
```

```csharp-signature
Star(int catalogNumber, string name, double mass, string spectralType, double visualMagnitude, double parallax,
    Equatorial equatorialCoordinatesAtEpoch, double declinationProperMotion, double rightAscensionProperMotion,
    double declinationSigma, double rightAscensionSigma, double declinationSigmaProperMotion,
    double rightAscensionSigmaProperMotion, Time epoch, double radialVelocity)
```

The second takes the radial velocity, last and required, so that a call that miscounts its arguments does not compile
([#723](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/723), decided by S. Guillet,
2026-12-03); the first is the second with a radial velocity of 0, bit for bit.

| Parameter | Unit and convention |
|-----------|---------------------|
| `catalogNumber` | From 0 to 1 147 483 647 (`int.MaxValue` − 1 000 000 000), the range whose identifier, 1 000 000 000 plus the catalog number, is a star's (`IsStar`). A catalog number outside it throws `ArgumentOutOfRangeException` naming it, first, before anything is built or read, the name and the mass included ([#936](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/936), decided by S. Guillet, 2026-12-07; before 11.3.1 a negative catalog number gave an identifier below 1 000 000 000, an asteroid's or another body's, and one above the range overflowed to a negative identifier, a spacecraft's) |
| `mass` | kg, finite and not negative; the GM is the mass times `Constants.GravitationalConstant`. NaN, an infinity and a negative value throw `ArgumentOutOfRangeException` naming it, before anything is built ([#929](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/929), decided by S. Guillet, 2026-12-07; before, NaN and +Infinity were accepted, a NaN or infinite GM with them, and a negative mass threw `ArgumentException` naming no parameter). A mass of 0 is accepted: its GM of 0 is refused where a GM is needed, the conversions of orbital parameters about the star ([State vectors](state-vector.md#an-observer-without-a-gm)) |
| `parallax` | Arcseconds, finite and positive: 0, a negative value, NaN, an infinity and a value whose distance overflows a double throw `ArgumentOutOfRangeException` (#732, decided by S. Guillet, 2026-11-17). `Distance` is 1/`parallax` parsecs, the parsec 648000/π au (`Constants.Parsec2Meters`, 3.0856775814913673e16 m, IAU 2015 Resolution B2; 3.085677581e16 m before 11.0.0, #733) |
| `equatorialCoordinatesAtEpoch` | Right ascension and declination in ICRF at the catalog epoch, radians; its distance is not read |
| `declinationProperMotion` | μδ = dδ/dt, radians per Julian year of TDB |
| `rightAscensionProperMotion` | μα* = (dα/dt) cos δ, a true angle, radians per Julian year of TDB: Gaia's `pmra`, Hipparcos's μα* |
| `declinationSigma` | σδ at the catalog epoch, radians |
| `rightAscensionSigma` | σα* = σα cos δ, a true angle, radians (Gaia's `ra_error`) |
| `declinationSigmaProperMotion` | σμδ, radians per Julian year of TDB |
| `rightAscensionSigmaProperMotion` | σμα*, a true angle, radians per Julian year of TDB (Gaia's `pmra_error`) |
| `epoch` | The catalog epoch, in any time scale: read in its own scale and converted to TDB (#709, decided by S. Guillet, 2026-11-16) |
| `radialVelocity` | m/s at the catalog epoch, positive receding: Gaia's `radial_velocity` times 1000. Not finite, or not 0 with a space velocity √((r0 μ)² + rv²) above 0.5 c (r0 the catalog distance, μ the total proper motion), throws `ArgumentOutOfRangeException` naming it: `iauStarpv` sets the velocity of such a star to zero (its status 2), so it would not move (#723). No sigma is taken: no member would read one |

The proper motion in right ascension and its sigmas are true angles, the convention of the Hipparcos and Gaia catalogs, so
a catalog record converts by its units alone. Before 11.0.0 the proper motion was added to the right ascension, so it was
dα/dt (SOFA's convention, `iauStarpm`, Note 4), which nothing documented: a catalog star given its μα* moved cos δ0 times
too fast in right ascension, 77.9 times for Polaris (#718).

### Properties

| Property | Description |
|----------|-------------|
| `CatalogNumber`, `SpectralType`, `VisualMagnitude` | As given |
| `Parallax` | Arcseconds |
| `Distance` | The distance from the solar system barycenter at the catalog epoch, meters: 1/`Parallax` parsecs |
| `RadialVelocity` | m/s, positive receding, as given; 0 for a star built without it |
| `Epoch` | The catalog epoch, as given |
| `EquatorialCoordinatesAtEpoch` | The catalog right ascension and declination, radians |
| `RightAscensionProperMotion`, `DeclinationProperMotion` | μα* and μδ, radians per Julian year of TDB |
| `RightAscensionSigma`, `DeclinationSigma`, `RightAscensionSigmaProperMotion`, `DeclinationSigmaProperMotion` | σα*, σδ, σμα*, σμδ |
| `IsPropagated` | True once `Propagate` or `Scenario.Simulate` stored states |

### Methods

| Method | Description |
|--------|-------------|
| `GetEquatorialCoordinates(Time)` | The right ascension in [0, 2π), the declination in [−π/2, π/2] and the distance at the epoch (see [The model](#the-model)) |
| `RightAscensionSigmaAt(Time)`, `DeclinationSigmaAt(Time)` | √(σ² + (dt σμ)²), radians, not reduced (#709); the right ascension's a true angle |
| `GetGeometricStateRelativeTo(Time, CelestialItem)` | The position and the space velocity ([The velocity](#the-velocity)) minus the reference body's state, in ICRF |
| `GetEphemeris(Time, ILocalizable, Frame, Aberration)` | The star from an observer at the epoch: a direction, no light time on the star whatever the correction, the stellar aberration of the `+S` corrections ([Occultations](occultations.md)); the velocity the space velocity minus the observer's |
| `Propagate(Window, TimeSpan)` | The states every step from the start of the window (the points of `Window.Sample`), with the space velocity, replacing those held; a window of zero length throws `ArgumentException` (`window`) and keeps them (11.0.0, decisions 7 and 18 of #668); synchronous (`PropagateAsync`, a bare `Task.Run` of it, is removed in 11.0.0, R28 of #668) |
| `WriteEphemeris(FileInfo)` | The SPK of the last propagation, three states or more; a star that stores fewer throws `InvalidOperationException` and nothing is written (decision 81 of #668; `ArgumentException` before 11.0.0) |

## The catalog epoch and dt

dt is the Julian years of TDB (365.25 days of 86 400 s) from the catalog epoch to the epoch, both converted to TDB, from
the exact difference of their ticks, as SOFA's `iauStarpm` takes TDB dates (Note 1): the same instant gives the same
position in every time scale, and a leap second between two UTC times counts (#709). A catalog epoch is given as a TDB
time: J2016.0 is `Time.CreateTdb(5844.0 * 86400.0)` (Gaia DR3), J1991.25 `Time.CreateTdb(-3195.9375 * 86400.0)`
(Hipparcos), J2000.0 `Time.J2000Tdb`.

## The model

A star moves along a straight line in ICRF, the space motion of SOFA's `iauStarpm` (release 2023-10-11,
`external-lib/sofa-src/starpm.c`, Note 5). With a radial velocity of 0, the closed form of that line at constant speed
(decided by S. Guillet, 2026-11-17); with another, `iauStarpm`'s observed place, the line at constant inertial speed
seen through its light time, so that its speed varies, its light-time and relativistic terms included ([The radial velocity](#the-radial-velocity), decided by S. Guillet, 2026-12-03).

At a radial velocity of 0, with x = μα* dt and y = μδ dt, its position in catalog distances is

    p(dt) = u0 + x e_α + y e_δ

u0 the catalog direction, e_α = (−sin α0, cos α0, 0) and e_δ = (−sin δ0 cos α0, −sin δ0 sin α0, cos δ0) its unit
tangents toward increasing right ascension and declination. With e = cos δ0 − y sin δ0:

- α = α0 + atan2(x, e), reduced to [0, 2π);
- δ = atan2(sin δ0 + y cos δ0, √(x² + e²));
- the distance is `Distance` · √(1 + x² + y²), as `iauStarpm`'s parallax decreases.

The form divides by no cos δ0: it holds at a pole (where dα/dt is undefined and the star moves along e_α) and crosses a
pole by itself. It is geometric at any speed: the synthetic stars of the tests, 0.1 rad/yr in each coordinate at 2.6 pc (about 1.2 c), move
along their line, where `iauStarpv` would freeze them (its speed limit of 0.5 c). A star without proper motion, and every
star at its catalog epoch, is its catalog, bit for bit.

Before 11.0.0 the angles moved linearly, α0 + μα dt and δ0 + μδ dt, at the catalog distance (#718): fed dα/dt, Barnard's
star left the straight line by 0.33 mas after 10 years, 34 mas after 100 and 9.4″ after 1000, Polaris by 4.2 mas after 100
years, and a star near a pole by 1.26° after 1000 years.

### Accuracy

Against `iauStarpm` (rv = 0, fed dα/dt = μα*/cos δ0), `tools/sofa_reference/starpm_ref.c`, Linux x64, 2026-11-16, over
Barnard's star (Hipparcos I/311 and Gaia DR3), Polaris (I/311) and Barnard's motion at ±89.5°, which crosses a pole:

| dt | Direction | Distance (relative) |
|---:|----------:|--------------------:|
| 1 yr | 1.8e-17 rad | 7.6e-9 |
| 10 yr | 1.8e-17 rad | 7.6e-8 |
| 100 yr | 2.4e-14 rad | 7.6e-7 |
| 1000 yr | 2.4e-10 rad | 7.6e-6 |

After 1 and 10 years both round the right ascension to the same double. After 100 and 1000 years the difference is
`iauStarpm`'s light-time and relativistic terms of the observed place, growing as dt⁴; the distance's is `iauStarpv`'s
inertial radial velocity −v_t²/(2c) for an observed radial velocity of 0, 7.6e-8 relative per decade for Barnard's star.
Against the same closed form evaluated in long double, every star of the harness, the poles and the synthetic stars
included: 7.8e-16 rad in direction (the resolution of a right ascension near 4.7 rad), 2.2e-16 relative in length. The
thresholds of `StarTests` are twice the worst over Linux x64, Windows x64 and macOS arm64, the same on the three (CI run
43974478027); after 1 and 10 years, where the worst lies below one ulp of the right ascension, the direction threshold is
twice the resolution of the returned angles, 1.9e-15 rad (one ulp of a right ascension below 2π, 8.9e-16 rad, and one of
a declination, 2.2e-16 rad), so that another platform's one-ulp difference passes (decided by S. Guillet, 2026-11-17).

### The velocity

The state of a star carries its space velocity, the derivative of its position. At a radial velocity of 0 it is the
derivative of its straight line, constant (decided by S. Guillet, 2026-11-17,
[#731](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/731)):

    v = r0 (μα* e_α + μδ e_δ) / (365.25 · 86 400 s)

r0 the catalog `Distance`, in m/s of TDB, perpendicular to the catalog direction. `GetGeometricStateRelativeTo` gives it
minus the velocity of the reference body, `GetEphemeris` minus the observer's, and `Propagate` and
`Scenario.Simulate` store it with each position, so the SPK of `WriteEphemeris` holds it: `spkezr` reads it back
(`StarVelocityTests`). Barnard's star moves at 89 km/s. Before 11.0.0 the velocity was zero while the position moved:
from the barycenter a zero velocity, from an observer the opposite of the observer's velocity.

A star as observer moves at the same velocity: a state whose observer is a star, converted to another centre
(`OrbitalParameters.RelativeTo`), takes the star's space velocity, a target seen from a star (`GetEphemeris`,
`GetGeometricStateRelativeTo`) its velocity minus the star's, and a spacecraft whose initial orbit is about a star,
propagated about the Sun (the central body of a star observer), starts with the star's velocity and moves with it.
Barnard's star moves such a spacecraft by 1.93e9 m in 6 hours where it stood still before 11.0.0: a state that was
written relative to the barycenter's motion subtracts the star's space velocity
(`GetGeometricStateRelativeTo(epoch, Barycenters.SolarSystemBarycenter).Velocity`) to keep its former trajectory.

Its accuracy, the same on Linux x64, Windows x64 and macOS arm64 (CI run 44225490669):

- against the derivative of the straight line in long double (`tools/sofa_reference/starpm_ref.c --velocity`), every
  star of the harness at 0 to 1000 years, the poles and the synthetic stars included: 2.0e-16 relative;
- against the derivative of `iauStarpm` (rv = 0, central differences over ±1 year), after adding its two terms the model
  does not take: `iauStarpv`'s inertial radial velocity for an observed radial velocity of 0, −c β²/(√(1 − β²) + 1) ≈
  −v_t²/(2c) along the catalog direction (−13.3 m/s for Barnard's star, 1.5e-4 of its speed; the term of the distance
  departure in [Accuracy](#accuracy)), and its light time counted from the catalog epoch, which scales its rate by
  1 − (ṙ(dt) − ṙ(0))/c (1.5e-8 per year for Barnard's star): 3.6e-10 relative, the resolution of the central difference
  for Polaris's 0.046″/yr;
- against the central difference of the library's own positions over ±1 year: within 6.2e-16 of the position;
- read back from the SPK: 1.8e-16 relative;
- a star as observer, against the state's velocity plus the star's minus the target's from SPICE: 0, within bounds of
  8.0e-16 relative, the rounding of the two orders of summation.

With a radial velocity, the velocity is the rate of the observed place ([The radial velocity](#the-radial-velocity)),
which varies.

### The radial velocity

A star of a radial velocity rv other than 0 moves as `iauStarpm` moves it, fed μα* without a division by cos δ0 (so at
a pole too), in units of the catalog distance r0 and of its light time r0/c
([#723](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/723), decided by S. Guillet,
2026-12-03):

- its observed space velocity at the catalog epoch, β = (r0 (μα* e_α + μδ e_δ) / (365.25 · 86 400 s) + rv u0) / c, is
  turned into the inertial velocity β_i of the line along which it moves by `iauStarpv`'s observed-to-inertial
  correction (`external-lib/sofa-src/starpv.c`, its iteration on d = 1 + β_r and δ = −β²/(√(1 − β²) + 1));
- its catalog place u0 is the place whose light reaches the barycenter at the catalog epoch, a light time of 1; dt after
  it, τ = dt c / r0, its geometric position is q = u0 + β_i (τ + 1), and the light that reaches the barycenter then left
  it tl2 earlier, |q − β_i tl2| = tl2 (`iauStarpm`'s quadratic, written so that neither sign of q · β_i cancels);
- its position is the place observed then, p = u0 + β_i (τ + 1 − tl2), its distance r0 |p|, `iauStarpm`'s 1/parallax
  at dt; `Parallax` and `Distance` stay the catalog's, and the sigmas do not change;
- the velocity of its states is the derivative of that place, c β_i / (1 + p̂ · β_i), which varies with p̂:
  `GetGeometricStateRelativeTo`, `GetEphemeris`, `Propagate` and `Scenario.Simulate` give it at each epoch, and the
  SPK of `WriteEphemeris` and the Cosmographia export, which writes that SPK, hold it.

At its catalog epoch the star is its catalog, bit for bit. A radial velocity of 0 keeps the closed form of
[The model](#the-model): the step between the two is the departure of the closed form from `iauStarpm` in
[Accuracy](#accuracy), 2.4e-10 rad and 7.6e-6 relative in distance after 1000 years for Barnard's star. A line through
the barycenter (no proper motion and a negative rv) reaches it after about r0/|rv| (r0 (1 − β/2)/|rv| to first order
in β = |rv|/c), where its direction is that of
(0, 0, 0), a right ascension and a declination of 0 at a distance of 0 (`iauPvstar`'s status −2).

Barnard's star's radial velocity, −110.47 km/s (Gaia DR3, as #723 gives it; confirmed by S. Guillet, 2026-12-03), moves it by
64.28 mas after 10 years, 6.46″ after 100 and 11.38′ after 1000, and brings it 6.2e-4 of its distance closer per decade.
Its accuracy, measured by `tools/sofa_reference/starpm_ref.c --radial-velocity` and `--radial-velocity-rates` on
Barnard's star from Gaia DR3 with that radial velocity and from I/311 with the same, Polaris receding at 50 km/s,
Barnard's motion at ±89.5° (crossing a pole), a star without proper motion along its line of sight and Barnard's DR3
motion at −0.3 c and +0.45 c, 1 to 1000 years from their catalog epoch (`StarRadialVelocityTests`), the worst over
Linux x64, Windows x64 and macOS arm64 (CI run 47136925281):

- against `iauStarpm`: 8.9e-16 rad in direction, below the resolution of the returned angles, and 6.7e-16 relative in
  distance;
- against the same model evaluated in long double, the stars at ±90° included: 8.0e-16 rad and 5.6e-16 relative;
- the velocity against Richardson's extrapolation of the central differences of `iauStarpm`'s positions over ±1 and ±½
  year: 6.4e-10 relative, the resolution of the differences for Polaris's 0.046″/yr (1.3e-11 for Barnard's star);
  against the model in long double 4.8e-16, and against the chord of the library's own positions over ±1 day 7.4e-16
  of the position;
- read back from the SPK: 1.4e-16 relative in position, 2.0e-16 in velocity.

Without the light-time and relativistic terms, the straight line r0 u0 + (r0 μ + rv u0) dt would be 0.012 mas from
`iauStarpm` after 10 years, 1.19 mas after 100 and 128 mas after 1000 for Barnard's star, and its velocity 2.4e-4 away.

### Limits

- **A catalog position is the direction of the light that reaches the barycenter at its epoch** (as SOFA's `iauPmsafe`
  reads a catalog): no light time is applied to a star, whatever the correction ([Occultations](occultations.md)).

## From a catalog record

A Gaia DR3 record converts by its units alone: `ra` and `dec` from degrees to radians, `pmra` (μα*) and `pmdec` from
mas/yr to rad/yr, `parallax` from mas to arcseconds, `ra_error` and `dec_error` from mas to radians, `radial_velocity`
from km/s to m/s, the epoch J2016.0 TDB. Barnard's star, Gaia DR3 4472832130942575872 (VizieR I/355, read on
2026-11-16, confirmed by S. Guillet, 2026-11-17; its radial velocity as #723 gives it, confirmed by S. Guillet, 2026-12-03):

```csharp
const double deg = Math.PI / 180.0;
const double mas = Math.PI / 180.0 / 3600.0 / 1000.0;
var j2016 = Time.CreateTdb(5844.0 * 86400.0);
var barnard = new Star(4472832, "Barnard", 2.9e29, "M4V", 9.5, 546.9759 / 1000.0,
    Equatorial.FromRightAscensionDeclination(269.44850252544 * deg, 4.73942005111 * deg, j2016),
    10362.394 * mas, -801.551 * mas, 0.0, 0.0, 0.0, 0.0, j2016, -110.47e3);
var in2100 = barnard.GetEquatorialCoordinates(new Time(2100, 1, 1, TimeScale.TDB));
```

Its coordinates are those of `iauStarpm` with its radial velocity to the figures of
[The radial velocity](#the-radial-velocity) (`StarRadialVelocityTests.GetEquatorialCoordinates_AreIauStarpm`); without
the last argument, those of `iauStarpm` with rv = 0 to the figures of [Accuracy](#accuracy)
(`StarTests.GetEquatorialCoordinates_FromAGaiaDr3Record_IsIauStarpm`). A Hipparcos record (I/239, μα* as `pmRA`; the new
reduction I/311, whose `pmRA` is μα* too: van Leeuwen 2007, Validation of the new Hipparcos reduction, A&A 474, 653;
confirmed by S. Guillet, 2026-11-17) converts the same way, at the epoch J1991.25 TDB.
