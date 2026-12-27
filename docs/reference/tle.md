# TLE

`Tle` stores mean Earth-orbit elements that must be propagated with SGP4 or SDP4 to obtain physical states.

!!! warning
    TLE stores **mean** elements. Calling `ToStateVector()` on mean `KeplerianElements` throws `InvalidOperationException`. Use `Tle.ToStateVector()` or `Tle.ToOsculating()` instead.

## Constructor

```csharp
var tle = new Tle("ISS (ZARYA)",
    "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
    "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
```

The constructor checks the text before it reads any kernel (#675; before 11.0.0 it built the Earth of the TLE first, so
that without kernels a malformed TLE threw the kernel error). A null or empty line throws `ArgumentException` naming it;
any other bad line throws `ArgumentException` naming `line1` or `line2`, with a `TleFormatException` (a
`FormatException`) as inner exception, whose `Line` (1 or 2) and `Column` (1-based) locate the field (R21 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), 11.0.0). The checks run in this
order: the length (69 characters, the column the first one missing or 70), the line number (column 1), the catalog
number of each line and their agreement (column 3, line 2 for the agreement), the checksum (column 69), then each field
and each separator, in column order:

| Line | Columns | Field | Syntax |
|------|---------|-------|--------|
| 1 | 8 | Classification | `U`, `C` or `S` |
| 1 | 10-17 | International designator | blank, or YYNNN and one to three capital letters (`98067A`) |
| 1 | 19-32 | Epoch | YYDDD.DDDDDDDD, the day from 1 to the length of its year |
| 1 | 34-43 | ṅ/2 | a decimal number or blank |
| 1 | 45-52, 54-61 | n̈/6, B* | sign, five digits, sign, one digit (` 10270-3`), or blank |
| 1 | 63 | Ephemeris type | a digit or blank |
| 1 | 65-68 | Element set number | right-aligned digits or blank (0) |
| 2 | 9-16, 18-25, 35-42, 44-51, 53-63 | i, Ω, ω, M, n | a decimal number |
| 2 | 27-33 | Eccentricity | seven digits, the decimal point assumed |
| 2 | 64-68 | Revolution number at epoch | right-aligned digits or blank (0) |
| 1 | 2, 9, 18, 33, 44, 53, 62, 64 | Separators | a blank |
| 2 | 2, 8, 17, 26, 34, 43, 52 | Separators | a blank |

A separator column holding any other character, a letter, a digit or a newline, which the checksum does not count, is
refused at its column, the message naming the fields it separates ([#950](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/950); before, any character was
accepted there). No physical range is checked: SGP4 reports a set it cannot evaluate (#454). Before 11.0.0 a wrong checksum and two
catalog numbers threw `InvalidOperationException`, a malformed field a `FormatException` without its column, and a day
of year out of range (000, 400) rolled into the neighbouring year. A null or blank name is the catalog field of line 1
as written (`25544`, `T5544`), as a two-line set from Space-Track has no name line; before 11.0.0 it threw
`ArgumentException`.

The constructor reads no kernel at all (R21 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), 11.0.0): the Earth of the TLE (its
`Observer`) reads its GM, radii and frame from the data provider at the first member that needs them, retried on
failure. A valid TLE gives its fields, `NoradCatalogId`, `MeanMeanMotion` and `ToOmm` without kernels;
`MeanSemiMajorAxis`, `ToMeanKeplerianElements` and SGP4 need the kernels that define the Earth and throw
`InvalidOperationException` without them (`BODY399_GM`), keeping nothing, so that the same `Tle` works once they are
loaded. Before 11.0.0 a TLE built before the kernels kept a GM of 0 for its life.

## Properties

| Property | Description |
|----------|-------------|
| `Name` | Object name |
| `Line1`, `Line2` | The two lines as given |
| `Epoch` | Epoch of elements |
| `ElementsType` | Always `Mean` |
| `MeanSemiMajorAxis` | Mean semi-major axis (m), ∛(GM/n²) with the kernel GM of the Earth, read at the first use |
| `MeanMeanMotion` | Mean motion n of line 2 (rad/s): the field (rev/day) × 2π / 86400, read without kernels (decision 111 of #668) |
| `MeanEccentricity` | Mean eccentricity |
| `MeanInclination` | Mean inclination (rad) |
| `MeanAscendingNode` | Mean RAAN (rad) |
| `MeanArgumentOfPeriapsis` | Mean argument of periapsis (rad) |
| `MeanMeanAnomaly` | Mean mean anomaly (rad) |
| `BStar` | B* drag coefficient (1/earth radii) |
| `MeanMotionDot` | ṅ/2, the first-derivative field of line 1 (rev/day²), OMM's `MEAN_MOTION_DOT` |
| `MeanMotionDDot` | n̈/6, the second-derivative field of line 1 (rev/day³), OMM's `MEAN_MOTION_DDOT` |
| `NoradCatalogId` | NORAD catalog number, Alpha-5 decoded (`T5544` reads as 275544) |
| `CosparId` | International designator of line 1 as written (`98067A`), null when blank |
| `Classification` | Classification of line 1 (`Unclassified`, `Classified`, `Secret`) |
| `ElementSetNumber` | Element set number of line 1, 0 when blank |
| `RevolutionNumberAtEpoch` | Revolution number at epoch of line 2, 0 when blank |

## Methods

| Method | Description |
|--------|-------------|
| `ToStateVector()` | Propagate to TLE epoch via SGP4/SDP4 |
| `ToStateVector(Time)` | Propagate to specified epoch |
| `ToOsculating()` | Convert to osculating StateVector at TLE epoch |
| `ToOsculating(Time)` | Convert to osculating StateVector at epoch |
| `ToMeanKeplerianElements()` | Get mean Keplerian elements directly |
| `ToKeplerianElements()` | Osculating Keplerian elements of the SGP4 state at the epoch |
| `ToOmm(string originator)` | Convert to CCSDS OMM, `MEAN_MOTION` the field of line 2 as written, without kernels |
| `Create(OrbitalParameters, string, int, string, ...)` | Create TLE from mean orbital parameters about the Earth in `Frame.TEME`; an epoch inside a UTC leap second, which the epoch field cannot state, throws `ArgumentException` (`meanElements`), and so does `ToTle` with `InvalidOperationException` before its fit ([#616](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/616): the TLE was written 1 s early); so do an epoch outside the years 1957 to 2056 and a mean motion of 100 rev/day or more ([#880](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/880), [below](#the-epoch-range-and-the-mean-motion-field)) |

The inherited members of `OrbitalParameters` (`MeanMotion()`, `SemiMajorAxis()`, `Eccentricity()`, ...) are those of
the osculating SGP4 set at the epoch; the mean values are the `Mean…` properties. `MeanMeanMotion` replaces the method
`MeanMotion()` of 10.x, √(GM/a³) with a = ∛(GM/n²), within 2 ulp of the field (decision 111 of #668, decided by
S. Guillet, 2026-11-26): `tle.MeanMotion()` now binds to the osculating one, 0.14 % off for the ISS.

The 5-character catalog field holds plain numbers up to 99999 and Alpha-5 numbers up to 339999
(`NoradCatalogNumber.MaxValue`): a leading letter, `A` = 10 to `Z` = 33 without `I` and `O`, then four digits (`T5544`
is 275544). `NoradCatalogNumber.Format` and `Parse` encode and decode the field, and `Tle.NoradCatalogId` gives the
decoded value. A larger number cannot be written in a TLE: use a CCSDS OMM, whose `NORAD_CAT_ID` takes 9 digits.

### The options of a fit

`OrbitalParameters.ToTle(name, noradId, cosparId, options)` fits a TLE to osculating orbital parameters; its
`TleFitOptions` (a sealed record, `TleFitOptions.Default` the options of `new()`, null for the defaults) hold the
settings of the fit and the fields it writes besides the elements, each default that of the record `TLE.Configuration`
of 10.x (decision 113 of #668, decided by S. Guillet, 2026-11-26):

| Option | Default | Meaning |
|--------|---------|---------|
| `TleFitOptions.RevolutionNumberAtEpoch` | 0 | The revolution number at epoch, 0 to 99999; another value throws `ArgumentOutOfRangeException` naming the property at init (#765) |
| `TleFitOptions.Classification` | `TleClassification.Unclassified` | The security classification of the object; a value that is not a member of `TleClassification` throws `ArgumentOutOfRangeException` naming the property at init (#843) |
| `TleFitOptions.BStar` | 0.0001 | The B* drag term, in 1/earth radii, the initial value of the fit and the field written; a value that is not finite or rounds to 1e9 or more in magnitude throws `ArgumentOutOfRangeException` naming the property at init (#843) |
| `TleFitOptions.MeanMotionDot` | 0 | ṅ/2, in revolutions/day², as OMM's `MEAN_MOTION_DOT`; a value that is not finite or rounds to 1 or more in magnitude throws `ArgumentOutOfRangeException` naming the property at init (#843) |
| `TleFitOptions.MeanMotionDDot` | 0 | n̈/6, in revolutions/day³, as OMM's `MEAN_MOTION_DDOT`; a value that is not finite or rounds to 1e9 or more in magnitude throws `ArgumentOutOfRangeException` naming the property at init (#843) |
| `TleFitOptions.ElementSetNumber` | `Tle.DefaultElementSetNumber` (999) | The element set number, 0 to 9999; another value throws `ArgumentOutOfRangeException` naming the property at init (#765) |
| `TleFitOptions.MaxIterations` | 15 | The maximum number of iterations of the fit; a negative value throws `ArgumentOutOfRangeException` at init |

The fit returns the TLE of the first iteration that converges, or its best TLE when that lies within 10 km of the
state; otherwise it throws `InvalidOperationException`. An iteration that throws ends the fit, a cancellation or an
`OutOfMemoryException` passing through. When no iteration produced a TLE whose position error was measured, the message says so and why, the exception of
the iteration that ended the fit as inner exception and its message in the text, as a first trial whose mean motion is
100 rev/day or more (a sub-surface orbit), or a `MaxIterations` of 0; otherwise the message gives the number of
iterations that ran and why they stopped, then the best position error, with two decimals in the invariant culture, the
exception that ended the fit, if any, as inner exception and its message last
([#912](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/912); before, the message of a fit
that produced no TLE gave a best position error of `double.MaxValue`, 1.797e308 m, and dropped the cause):

| The fit stopped | Message |
|-----------------|---------|
| At the limit, every iteration run | "... failed after 1 iteration, the maximum. Best position error: 11750.66m" |
| On no improvement: 50 iterations, after the 50th, without a better position error (a `MaxIterations` of 52 or more; never at the default 15) | "... failed after 57 of 200 iterations: the position error did not improve in the last 50. Best position error: 16350.34m" |
| On an iteration that threw | "... failed after 2 of 15 iterations: iteration 2 threw. Best position error: 8447512.18m. <its message>" |

([#934](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/934); before, the message gave
`MaxIterations` as its count whatever number ran, and wrote the error in the culture of the thread, `11750,66m` under
fr-FR.)

## SGP4/SDP4

The model is CSPICE's `evsgp4_c`, Vallado's 2006 code (Vallado, Crawford, Hujsak and Kelso, AIAA 2006-6753), in the
AFSPC mode, with the WGS-72 "old" constants of Vallado's `wgs72old`: KE = 7.43669161e-2 exactly (not derived from GM
and the radius), R = 6378.135 km, J2 = 1.082616e-3, J3 = −2.53881e-6, J4 = −1.65597e-6, q0 = 120 km, s0 = 78 km. No
other mode (the improved mode of Vallado's code) or constants (WGS-72, WGS-84) are offered.

tsince, SGP4's time argument, is the TT seconds from the TLE epoch to the requested instant over 60, whatever the time
frame of the instant: away from a leap second, the UTC days of Vallado's driver. The library calls `evsgp4_c` at the
epoch `getelm_c` reads plus those seconds (#599). Against Vallado's code in this configuration (`sgp4` 2.27,
`tools/sgp4_reference`), the 29 element sets of Vallado's verification set that SGP4 evaluates agree to 7.6e-5 m and
1.3e-8 m/s per component, CSPICE's own difference from it.

The epoch is the UTC instant of the field, exact: the day fraction is read in decimal and rounded to the 100 ns tick
(#603). `Create` and `ToTle` write the UTC of the elements' epoch, whatever its time scale (#479), each field the
nearest value its columns hold: the epoch to the 1e-8 day with the carry into the next day and year (#600), B* and n̈/6
as a five-digit mantissa and a one-digit exponent, zero below 5e-11 (#601), an e below 1 in [0, 0.9999999] (#602), a
zero without a sign (#480). Without an element set number, `Create`, the `TleFitOptions` of `ToTle` and `Omm.ToTle` (an OMM
without `ELEMENT_SET_NO`) write `Tle.DefaultElementSetNumber`, 999, as CelesTrak and Space-Track publish (#606, decided
by S. Guillet, 2026-11-17; before 11.0.0, `Create` and `ToTle` wrote 9999).

A TLE holds SGP4 mean elements of an Earth orbit in TEME, so `Create` throws `ArgumentException` (`meanElements`) for
elements that are not mean, not in `Frame.TEME` (frames compared by name) or not about the Earth (NAIF id 399), and
`ToTle` throws `InvalidOperationException` before its fit for orbital parameters that are not about the Earth, in any
frame (#607, decided by S. Guillet, 2026-11-17; before 11.0.0, `Create` wrote elements in another frame or about another
centre as if they were, their angles taken as TEME's and their mean motion from their centre's GM, and `ToTle` took an
orbit about another centre for an Earth orbit and failed in its fit). Rotate mean elements to TEME with
`ToFrame(Frame.TEME)` before `Create`, or give `ToTle` the osculating state, which it rotates to TEME itself.

The eccentricity, B*, n̈/6, ṅ/2 and the classification are refused, when their columns cannot hold them, before any line
is written, each under its own name: `Create` throws
`ArgumentException` (`meanElements`) for mean elements of an eccentricity of 1 or more, a TLE holding the mean elements
of an ellipse, as `Omm.ToTle` since #759 ([#844](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/844);
before, a mean hyperbola was written e = 0.9999999, a TLE of another orbit), and `ArgumentOutOfRangeException` naming
`bStar` or `meanMotionDDot` for a value that is not finite or, rounded to its five digits, is 1e9 or more in magnitude
(the exponent a single digit), `meanMotionDot` for one that is not finite or, rounded to its eight decimals, is 1 or
more in magnitude, and `classification` for a value that is not a member of `TleClassification`
([#843](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/843); before, the formatter's
exception naming `value`, or the line check's `ArgumentException` naming `line1`). `TleFitOptions` checks the same
values at init, naming the property, so `ToTle` meets none of them after its fit, and `Omm.ToTle` reports a `BSTAR`,
`MEAN_MOTION_DOT` or `MEAN_MOTION_DDOT` its field cannot hold as `InvalidOperationException` naming the keyword, as it
does `MEAN_MOTION` and `ECCENTRICITY`.

`ToTle` checks its `name`, `noradId` and `cosparId` as `Create` does, after its centre and before its fit:
`ArgumentNullException` (`name`), `ArgumentOutOfRangeException` (`noradId`, outside 0 to 339999) and `ArgumentException`
(`cosparId`, neither null, blank, nor YYNNN and one to three capital letters, blanks after it within its 8 columns allowed, a longer text or one ending in a newline refused, [#947](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/947)), so a field at fault is reported before
the fit refuses mean elements (#765; before 11.0.0 the fit caught them and threw `InvalidOperationException` "TLE
conversion using Equinoctial elements failed").

A TLE without an international designator (blank columns 10-17 of line 1, as 11801 and 88888 of Vallado's `SGP4-VER.TLE`) is carried through: `Tle.Create` takes a null or blank `cosparId` and writes eight blanks there, `Tle.ToOmm` writes `OBJECT_ID = UNKNOWN` (the element is mandatory in the ODM; CCSDS's value for an unknown designator, confirmed by S. Guillet, 2026-11-18), and `Omm.ToTle` reads `UNKNOWN`, trimmed and in any letter case, back as the blank columns ([#604](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/604), decided by S. Guillet, 2026-11-18). The fit of `OrbitalParameters.ToTle` writes a null or blank `cosparId` as the same blank columns. Before 11.0.0 `Create` threw `ArgumentException` (`cosparId`), `ToTle` "TLE conversion using Equinoctial elements failed" (`InvalidOperationException`), `ToOmm` "Object ID is required." (`objectId`), and `ToTle` wrote `UNKNOWN ` in the designator columns. An empty `OBJECT_ID` is still refused by the reader and `OmmMetadata`, as #708 decided (2026-11-16): the decision of #604 also reads an empty value as the blank columns, but no OMM holds one, and the reader keeps refusing it (closed by S. Guillet, 2026-11-29). `Omm.Validate()` takes `UNKNOWN`, trimmed and in any letter case, as that value and reports no information message for it ([#764](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/764); before, "OBJECT_ID 'UNKNOWN' does not match standard international designator format (YYYY-NNNP)." for every OMM of a blank designator, with `WarnOnMissingOptionalFields`, on by default).

The states of SGP4/SDP4 are in `Frame.TEME`, the managed TEME frame ([Frames](frames.md#teme)); `ToFrame(Frame.ICRF)`
needs no Earth orientation kernel, at any epoch. The Earth a TLE refers to is built in an inertial frame, so that a TLE
outside the coverage of the Earth's binary PCK reads nothing it does not need (#597). A failed SGP4 evaluation (a
decayed or suborbital orbit, an eccentricity out of range) throws `InvalidOperationException` instead of returning a
zero state (#454), with SPICE's message (#711). So does a TLE read before the kernels are loaded (SPICE's
"The variable BODY399_GM could not be found in the kernel pool."): nothing is cached by the failed read, and the same
`Tle` gives its states once the kernels are loaded (#711).

NORAD catalog numbers run from 0 to 339999. Above 99999 they are written with the Alpha-5
convention of the 18th Space Defense Squadron, which replaces the first digit with a letter
(`I` and `O` excluded) without changing the column layout.

### The epoch range and the mean motion field

The epoch field writes its year in two digits, which SGP4's `getelm_c` (its first year, `FRSTYR`, 1957), Vallado's
`twoline2rv` and the library's reader read as 1957 to 1999 for 57 to 99 and 2000 to 2056 for 00 to 56, so a TLE states
an epoch of the years 1957 to 2056 only. `Create` throws `ArgumentException` (`meanElements`) for an epoch whose field,
its UTC rounded to the 1e-8 day with the carry into the next day and year (#600), falls in another year, and for a mean
motion that is not finite or rounds to 100 rev/day or more, which the 11 characters of its field (`NN.NNNNNNNN`) cannot
hold, after the checks of the other fields and before any line is written
([#880](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/880), decided by S. Guillet,
2026-12-05; before, the epoch was written with the year of another century, 2060-01-01 written `60001.00000000` and
read back as 1960-01-01, and such a mean motion threw the line check's `ArgumentException` naming `line2` once the line
was written). The year is that of the field: the carry happens from a time of day of 86400 s − 432 µs, so
2056-12-31T23:59:59.9995679Z is written `56366.99999999` and 2056-12-31T23:59:59.9995680Z, which rounds to
`57001.00000000`, is refused, while 1956-12-31T23:59:59.9995680Z is written `57001.00000000`, 1957-01-01, and
1956-12-31T23:59:59.9995679Z is refused. `ToTle` throws `InvalidOperationException` for such an epoch before its fit
(before, the fit ran SGP4 a century off and failed with "Best position error: 1.797e308 m"), and `Omm.ToTle` throws
`InvalidOperationException` naming `EPOCH` and its value, as it names `MEAN_MOTION`. An object of another epoch or of a
faster mean motion is kept as an OMM.

## Numerical propagation of a TLE

A spacecraft whose initial orbit is a TLE is propagated numerically by `Spacecraft.Propagate`, `Scenario.Simulate`,
`BatchPropagator`, `MonteCarloPropagator` and `CentralBodyPropagator`, as any spacecraft (#675; before
11.0.0 every path threw "must be defined in inertial frame"). Its start is the SGP4 state at the start of the window,
rotated once to ICRF, on the Earth of the TLE; the propagation runs in ICRF and its states are in ICRF
([Propagation Frame](propagators.md#propagation-frame)). The TLE is not SGP4 then: the central body is the Earth of
the TLE, a point mass without an atmospheric model, whose drag, when asked, is NRLMSISE-00 at nominal space weather, as
for any Earth without one (#674), and B* is not used. For the ISS (`21020.53488036`), RK7(8) at 1e-9, the
propagation is 53.663 km, 275.692 km and 1118.386 km from SGP4 after 1 h, 6 h and 24 h. An Earth with a geopotential or
an atmosphere in the bodies does not replace it: bodies of one NAIF identifier must have the same models, so the
propagation throws `ArgumentException` naming them (#674; before, such an Earth was ignored for gravity and its
atmosphere used for drag). For a geopotential and an atmosphere of your choice, give the spacecraft a TEME state on an
Earth that carries them:

```csharp
// Inputs: window (Window), tle (Tle)
var start = window.StartDate.ToTdb();
var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, start,
    new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10), new Nrlmsise00Model(SpaceWeather.Nominal));
var sgp4 = tle.ToStateVector(start);
var spacecraft = new Spacecraft(-1001, "ISS", 420000.0, new StateVector(sgp4.Position, sgp4.Velocity, earth, start, Frame.TEME), 450000.0,
    new Clock("iss", 65536), 1600.0, 2.2);
spacecraft.Propagate(window, new PropagationOptions { AtmosphericDrag = true, SolarRadiationPressure = true });
```

The options of a propagation do it in one line (R12 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), 11.0.0): the point-mass Earth of the
TLE has no model, which counts as not given, so `PropagationOptions.Geopotential` and `PropagationOptions.Atmosphere`
fill it ([Propagation Options](propagators.md#propagation-options)), bit for bit the run of the TEME twin on an Earth
built with that model (`GeopotentialOptionsTests`):

```csharp
// Inputs: window (Window), tle (Tle)
var spacecraft = new Spacecraft(-1002, "ISS", 420000.0, tle, 450000.0, new Clock("iss2", 65536), 1600.0, 2.2);
spacecraft.Propagate(window, PropagationOptions.Default with
{
    Geopotential = GeopotentialModelParameters.Egm2008(10),
    Atmosphere = new Nrlmsise00Model(SpaceWeather.Nominal),
    AtmosphericDrag = true,
    SolarRadiationPressure = true
});
```

With EGM2008 at degree 10 and no drag, the same ISS is 0.555 km, 0.788 km and 7.217 km from SGP4 after 1 h, 6 h and
24 h. The command `astro propagate --from tle` does so, on the Earth of the CLI (EGM2008 at the degree of `--degree`, 10
by default, with `--drag` NRLMSISE-00 at nominal space weather, or the U.S. Standard Atmosphere 1976 with
`--atmosphere standard`); a TLE carries its centre, the Earth, its epoch and its frame ([command-line tool](cli.md)).

A TLE spacecraft reads the solution of a numerical propagation by any path (`GetEphemeris`, `WriteEphemeris`,
the window searches, the conjunction analysis with the check of #527, the avoidance options on its force model), and
SGP4 at every epoch otherwise: unpropagated, sampled by `TlePropagator`, which stores nothing on it, or given tables by
`AddPropagatedStates`, which serve its SPK only, one answer for every read
([#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955), decided by S. Guillet,
2026-12-11; [The trajectory](spacecraft.md#the-trajectory)). Before 12.0.0 one read of a sampled spacecraft was not
SGP4 at the instant: the samples of `TlePropagator` replaced its stored states, which `GetEphemeris` from its Earth
without aberration interpolated (SGP4 at the samples, 9.1e-4 m from it between them for the ISS at 60 s over one UTC
hour), while its geometric state and the reads from any other body were SGP4. The samples are those of the solution
`TlePropagator` returns, read by `GetStateVector` and `Sample`; to write the SPK of a TLE spacecraft without a numerical
propagation, give it those states by `AddPropagatedStates`.
`Spacecraft.ToOpm` writes the state of the solution after a numerical propagation, and the SGP4 state otherwise,
also when `TlePropagator` sampled it (#658, decided by S. Guillet, 2026-11-17; the SGP4 state on every path before 11.0.0). Both are
written in `GCRF`, about the Earth on the axes of the ICRF, turned at the epoch of the message ([#1057](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1057); `REF_FRAME = TEME` before 13.1.0: CCSDS 502.0-B-3 keeps TEME for the
OMM). Its impulses carry `MAN_REF_FRAME = GCRF`: their delta-V is on the same axes, those of the propagation (#675), and is
written unrotated (`ICRF` in both before 13.5.0; #841; `TEME` before 11.0.0, about 0.28° off for an epoch of 2021). For SGP4 itself, use `TlePropagator` or `tle.ToStateVector(t)`.

## Reading TLE text

One verb set reads a TLE text, shared with the CCSDS messages (R21 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668)): `Tle.Parse` (a `string` or a
`TextReader`) and `Tle.Load` (a file) read one set, `ParseAll` and `LoadAll` every set in its order, `TryParse` and
`TryLoad` return false where the others throw, and `Tle` is an `IParsable<Tle>`. A text holds two-line sets (named by
their catalog field), three-line sets, or both: CR/LF or LF, trailing blanks and blank lines are ignored, and a name line
is trimmed, the `0 ` Space-Track writes before it removed. A bad set throws `TleFormatException` at its line of the text
and the column of its field, the first one in the text, with no partial list; `Parse` and `Load` throw it too for a text
of no set or of several. The constructor stays strict: two lines of 69 characters.

```csharp
// Inputs: catalogPath (string)
var catalog = Tle.LoadAll(catalogPath);
var iss = Tle.Parse("ISS (ZARYA)\n" +
    "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054\n" +
    "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
// The lines again, from the properties, without slicing them
var again = Tle.Create(iss.ToMeanKeplerianElements(), iss.Name, iss.NoradCatalogId, iss.CosparId, iss.RevolutionNumberAtEpoch,
    iss.Classification, iss.BStar, iss.MeanMotionDot, iss.MeanMotionDDot,
    iss.ElementSetNumber);
```

## A TLE as a catalogue object

`TrackedObject.FromTle(tle, hardBodyRadiusMeters)` makes a TLE the secondary of the conjunction analysis and of the CDM
export, moving by SGP4 bit for bit as a `Spacecraft` of the same TLE, its NAIF identifier −100000 − NORAD by default
(R19 of [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668); see
[Conjunction Assessment](conjunction-assessment.md#catalogue-objects)).

## See Also

- [TLE & OMM Tutorial](../tutorials/tle-and-omm.md)
- [OMM](omm.md)
