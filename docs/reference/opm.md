# CCSDS OPM

The `IO.Astrodynamics.Ccsds` module handles Orbit Parameter Messages for Cartesian-state interchange in the CCSDS standard format.

## Purpose

Use OPM when you need a state-vector-oriented CCSDS message rather than TLE-compatible mean elements (OMM). OPM is the standard transport format for sharing Cartesian ephemeris snapshots between systems.

It is read and written in XML and, since 13.9.0, in text: [The text form (KVN)](#the-text-form-kvn). The maneuver notification of space-track.org, which borrows
its keywords, is another file: [Space-Track](space-track.md#the-maneuver-notification).

## Unit Conversion

The managed API stores values in SI units internally. The OPM reader and writer handle conversion to and from CCSDS-standard units.

| Quantity | Internal (SI) | CCSDS (OPM) |
|----------|---------------|-------------|
| Position | m | km |
| Velocity | m/s | km/s |
| Angles | rad | deg |

## Opm Class

### Loading

| Method | Description |
|--------|-------------|
| `Opm.Load(path, options?)` | The one OPM of a file, with the checks of `CcsdsReadOptions`: the schema, then the content, both by default |
| `Opm.LoadAll(path, options?)` | Every OPM of a file, an NDM of several messages included, in document order |
| `Opm.Parse(text, options?)` | The one OPM of a text, XML or KVN, or of a `TextReader` read to its end |
| `Opm.ParseAll(text, options?)` | Every OPM of a text, XML or KVN, or of a `TextReader` |
| `Opm.TryLoad(path, out opm, options?)` | `Load` without an exception: false for a missing file or a document the checks or the reader refuse |
| `Opm.TryParse(text, out opm, options?)` | `Parse` without an exception |

Each of them reads both forms, told by what the document holds, never by the name of the file.

One verb set reads and writes the three CCSDS messages, `Opm`, `Omm` and `Cdm`, as the `Tle` reads its text (R22 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), lot L7): `CcsdsReadOptions`
(`ValidateSchema`, `ValidateContent`, both true, and the switches of the content check `ValidatePhysicalConstraints`,
`ValidateTleRequirements` and `WarnOnMissingOptionalFields`, null to run it, false to turn it off) and `CcsdsWriteOptions`
(`ValidateContent`, `WrapInNdmContainer`, `Indent`, all true) are the options of every read and every write, `null` for
`Default`. Before 11.0.0 the loads were
`LoadFromFile`, `LoadFromString`, `LoadFromStream` and `TryLoadFromFile` with two bools; the reader, the writer and the
validator (`OpmReader`, `OpmWriter`, `OpmValidator`) are internal since 11.0.0. An OPM has no TLE parameters:
`ValidateTleRequirements = false` throws `ArgumentException` naming `options`.

The exceptions of the OPM reader, `OpmParseException` and `OpmValidationException`, derive from `CcsdsFormatException`, a `FormatException` of
`IO.Astrodynamics.Ccsds` shared by the OMM, OPM and CDM readers, so that one `catch (CcsdsFormatException)` covers a
document that cannot be read, at parsing or at validation (11.0.0, R03 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668): before, each derived from
`Exception` alone).

Each load reads one OPM: a standalone `<opm>`, or the one `<opm>` of an `<ndm>` or of another root (messages of
another type beside it are ignored). A document that holds several OPMs, such as a catalog NDM, or a second OPM at any depth below the root, throws
`OpmParseException` naming their number and `LoadAll`, and `TryLoad` returns false (#679); before 11.0.0 the first one
was read. `LoadAll` and `ParseAll` read every OPM of such a document, the schema checked once and the content of each.

The OPM itself holds one header and one body, the body one segment, the segment one metadata and one data section, and
the data at most one of each block, the maneuvers excepted (NDM/XML 4.0.0, `ndmxml-4.0.0-opm-3.0.xsd`; CCSDS 502.0-B-3). An OPM
with a second segment, or a second header, body, metadata, data section or block, throws `OpmParseException` naming
the element and its count without the schema check (`ValidateSchema = false`); with it the schema rejects the document
first, an `OpmValidationException` (`TryLoad` returns false either way). Before 11.0.0 the first one was read and
the others dropped, a whole second segment included. Split such a document into one message per segment.

A keyword whose value the data model refuses throws `OpmParseException` naming the keyword, its value, its block and the
rule, the data model's exception as `InnerException` (fourth round of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668)): `ECCENTRICITY` negative,
`SEMI_MAJOR_AXIS` not above 0 for an `ECCENTRICITY` below 1 or not below 0 above 1 (the message gives both keywords),
`INCLINATION` outside [0, 180], `GM` not above 0, `RA_OF_ASC_NODE`, `ARG_OF_PERICENTER`, `TRUE_ANOMALY` or
`MEAN_ANOMALY` outside [-360, 360) (the `angleRange` of the schema and of the OMM's angles; [#708](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/708): not checked
before 11.0.0, so a document read without the schema step kept an angle of 1000 or NaN), a negative `MASS`, `SOLAR_RAD_AREA`, `SOLAR_RAD_COEFF`,
`DRAG_AREA` or `DRAG_COEFF`, a negative `MAN_DURATION`, a positive `MAN_DELTA_MASS`, or an empty `MAN_REF_FRAME`,
`OBJECT_NAME`, `OBJECT_ID`, `CENTER_NAME`, `REF_FRAME`, `TIME_SYSTEM` or `ORIGINATOR`, for example
`SEMI_MAJOR_AXIS '-6878.137' in keplerianElements with ECCENTRICITY '0.0001234' is invalid: Semi-major axis must be positive for elliptical orbits (e < 1).` Before 11.0.0 the `ArgumentOutOfRangeException` or
`ArgumentException` of the data model's constructor crossed the reader, naming its parameter. With the schema check the
schema rejects most of these values first (`OpmValidationException`), but not those its types allow: `SEMI_MAJOR_AXIS`
is `xsd:double` and the strings `xsd:string`, so a `SEMI_MAJOR_AXIS` of the wrong sign or an empty `OBJECT_NAME` throws
`OpmParseException` with the default validation too. These rules go beyond the schema and are the library's
([#708](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/708), decided by S. Guillet, 2026-11-16): a = p / (1 − e²) with a semi-latus rectum p above 0
gives no conic for the other sign, CCSDS 502.0-B-3 makes `OBJECT_NAME` and the other metadata mandatory, each with a
non-empty value (7.5.1; 8.13.1 for ODM/XML), and the parse exception names the keyword. The readers refuse these schema-valid
values, as before 11.0.0. A `MASS` of 0 is read, `massType` being a `nonNegativeDouble` (its
`minInclusive` 0.0), as for the `MASS` of an OMM: `OpmData` and `OpmValidator` take a mass of 0 or more ([#708](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/708); before
11.0.0 a mass of 0 threw `OpmParseException`, `Mass must be positive.`). `ToSpacecraft` builds a spacecraft of mass 0.
`TryLoad` returns false.
The constructors of the data model (`OpmKeplerianElements`, `OpmData`, ...) keep their `ArgumentException`; a ranged
parameter of `OpmKeplerianElements` (a, e, i, GM, and the four angles in [-360, 360) since [#708](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/708)), `OpmData` (the five spacecraft parameters) or `OpmManeuverParameters`
(`MAN_DURATION`, `MAN_DELTA_MASS`) refuses NaN and ±Infinity with its `ArgumentOutOfRangeException`, and so does
`Spacecraft.ToOpm`, which builds them, for such a value, where it wrote `NaN`
([#708](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/708)). The values without a range are real numbers too ([#717](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/717)): a component of `OpmStateVector`, a term of
`CovarianceMatrix` and a ΔV component of `OpmManeuverParameters` throw `ArgumentOutOfRangeException` naming the parameter
(`x` ... `zDot`, `cxX` ... `czDotZDot`, `manDv1` ... `manDv3`) for NaN or ±Infinity, from the constructors and from the
factories that build them (`OpmStateVector.FromStateVector`, `CovarianceMatrix.FromFullMatrix`, `FromMatrix`,
`FromMatrixWithUnitConversion`, `OpmManeuverParameters.CreateImpulsive`), so from `Opm.CreateFromStateVector`,
`Spacecraft.ToOpm` and `ImpulseManeuver.ToOpmManeuverParameters`. Before 11.0.0 they built it, `Validate()` passed it
and `SaveToFile` wrote `NaN`, `Infinity` or `-Infinity`, which the reader refuses (`Infinity` is not an `xsd:double`
literal). The data model holds only what its reader reads.

A numeric value is a real number: a text that .NET reads as NaN or ±Infinity (`NaN`, `Infinity` or `-Infinity` in any
case, or a value beyond the range of a `double` such as `1e400`, which .NET rounds to ±Infinity) throws
`OpmParseException` naming the keyword and the text, for every numeric keyword of the message ([#708](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/708)), for example
`Failed to parse numeric value 'NaN' for field 'ECCENTRICITY': not a finite number.` Before 11.0.0 the document loaded
with the value, which every range check passed, the comparisons with NaN being false. The schema step does not stop
these values: .NET's schema validator accepts NaN against the bound facets of NDM/XML 4.0.0 and `Infinity` or an
overflow as an `xsd:double`. `TryLoad` returns false. The lexical `INF` and `-INF` of `xsd:double` throw the parse exception, as before.

A date (`EPOCH`, `CREATION_DATE`, `MAN_EPOCH_IGNITION`) is read in the two forms of CCSDS 502.0-B-3: calendar
(`2026-01-13T05:00:55.752768`) or day of year (`2026-013T05:00:55.752768`), each field with its leading zeros, any
fraction, an optional `Z` or `±hh:mm` offset of the NDM/XML `epochType`, as UTC. Any other text throws `OpmParseException`
naming the field and the text ([#619](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/619), decided by S. Guillet, 2026-11-17): a time alone, a date alone, a bare
number, a space or a lowercase `t` for the `T`, a decimal comma, a missing second, a short offset, a blank around the
date. Before 11.0.0 the reader passed such a text to `DateTime.TryParse`, which gave a time alone the day of the read
and `1.5` or `1,5` 5 January of the current year.

A date of `23:59:60.f` on the eve of a leap second of the library's table (`CREATION_DATE`, and `EPOCH`,
`REF_FRAME_EPOCH` and `MAN_EPOCH_IGNITION` under `TIME_SYSTEM = UTC`) is read as its instant ([#616](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/616), [the leap-second label rule](time-and-windows.md#a-utc-label-inside-a-leap-second)):
`GetEpoch()`, `ToStateVector()` and `ToSpacecraft()` take that instant in TAI, `2016-12-31T23:59:60.5` giving
`2017-01-01T00:00:36.5 TAI`; `Epoch` and the other `DateTime` properties read the second before, 23:59:59.5, the UTC
label of that instant; the writer writes it `2016-12-31T23:59:60.5000000`, and so do `CreateFromStateVector`,
`OpmStateVector.FromStateVector`, `Spacecraft.ToOpm` and `ImpulseManeuver.ToOpmManeuverParameters` for an instant inside
a leap second (before #616 they wrote it the second before, 1 s early, and the reader threw `OpmParseException`). A
second 60 anywhere else, or under another `TIME_SYSTEM`, throws `OpmParseException`, and `new Opm` of such a date under
another `TIME_SYSTEM` throws `ArgumentException` (`data`).

`TIME_SYSTEM` and `REF_FRAME` are read trimmed and in any letter case, the rule of `CENTER_NAME` ([#749](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/749)): `<TIME_SYSTEM> UTC </TIME_SYSTEM>` is UTC and `<REF_FRAME> EME2000 </REF_FRAME>` EME2000, and
`Metadata.TimeSystem` and `Metadata.ReferenceFrame` keep the text as read, which the writer writes back. Before the fix of #749
a padded value was an unknown one: `TimeSystemEnum` null, the epoch conversions throwing `InvalidOperationException`
naming the value and the validator warning.

The terrestrial frames ([#994](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/994)):
`REF_FRAME` of `ITRF`, `ITRF93`, `ITRF-93`, `ITRF-97`, `ITRF2000`, `ITRF2005`, `ITRF2008`, `ITRF2014` and `ITRF2020` is
read as the Earth's body-fixed frame of the process, SPICE's `ITRF93` without Earth orientation parameters and the ITRS
with them (`Configuration.SetEarthOrientationParameters`, see [Frames](frames.md#the-body-fixed-frame-of-the-earth)), an
explicit `ITRF93` included, which is then read in the ITRS, the numbers unchanged (the two frames differ by a rotation of
27 cm at most on the ground where the Earth's binary PCK holds observed data). A state in the ITRS is written
`REF_FRAME = ITRF2000`; the validators do not warn for these names, and keep warning for `ITRS`, which is no CCSDS frame
(the SANA spellings and the realization written confirmed by S. Guillet, 2026-12-18).

A state vector component (`X` ... `Z_DOT`, km, km/s) whose value in m or m/s, its product by 1000, is beyond the range of
a `double` (above about 1.8e305), and a covariance term (`CX_X` ... `CZ_DOT_Z_DOT`) whose product by 1e6 is, throw
`OpmParseException` naming the keyword and the text, as the CDM reader refuses such a value
([#729](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/729)); `new OpmStateVector(...)`, `new CovarianceMatrix(...)` and their factories throw
`ArgumentOutOfRangeException` naming the parameter. Before 11.0.0 the document loaded and `ToStateVector` gave ±Infinity
in the state or its covariance.

### Schema validation

`CcsdsReadOptions.ValidateSchema` checks the document against the CCSDS NDM/XML 4.0.0 schemas (CCSDS
505.0-B-3) in its form, as SANA publishes them: a root `ndm` or `opm` without a namespace, every element unqualified (the
form of Space-Track and of the writer, SANA's `ndmxml_unqualified` set) or every element below the root in the
namespace `urn:ccsds:schema:ndmxml` (the qualified set). Any other root is an error, and so is an `ndm` that holds no
`opm` child (an empty `ndm`, or one of other messages only), which the NDM master accepts but in which the reader
finds no OPM (`OPM006`; reported valid before 11.0.0, `Load` then throwing `OpmParseException`).
A root in the namespace, the library's earlier form of a bare message, is checked as before, against the OPM schema with that root declared in the
namespace (an `ndm` root in the namespace has no declaration and is rejected, by SANA too). The unqualified set is the
embedded one with its `elementFormDefault` set to `unqualified`, the one difference between the two sets SANA publishes.

Before the third round of [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668) an
unqualified document matched no declaration of the validator, so it was reported valid with a warning per element and
nothing below its root was checked: an OPM whose `X` is in `units="m"` loaded with its value read as km, and undeclared
elements were ignored. Such a document now makes `Load` throw `OpmValidationException`; fix the document, or pass
`new CcsdsReadOptions { ValidateSchema = false }` to read it without the schema step, where a keyword out of its range throws `OpmParseException`
since the fourth round (above). A valid document, the writer's output included, validates without a warning.

A document type declaration, elements nested more than 64 deep, or a namespace of more than 1000 characters throw
`OpmParseException` with or without the schema check, which stops after 100 issues; see [Documents nobody checked](omm.md#documents-nobody-checked).

### Content validation

`CcsdsReadOptions.ValidateContent`, `CcsdsWriteOptions.ValidateContent` and `Validate()` check the physical constraints of the data model's values. Each
error check is the negation of its admitted range, so that NaN, in no range, is an error (`OPM002`), as is an infinite
value where the range is half-open: a covariance variance must be finite and non-negative; the covariance constructors
refuse a non-finite term ([#717](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/717)) but take a negative one, which the validator reports ([#708](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/708); before 11.0.0 a NaN
variance was valid). The warnings and the
information levels (an unusual drag coefficient, a large eccentricity) are unchanged.

### Saving

| Method | Description |
|--------|-------------|
| `Save(path, options?)` | Write to a file, in UTF-8, with the output of `CcsdsWriteOptions`: the content validated, wrapped in an `ndm` and indented by default, the [text form](#the-text-form-kvn) with `Format = CcsdsFormat.Kvn`; a `Stream` too, left open |
| `ToXml(options?)` | The XML text, as `Save` writes it; validated by default since 11.0.0, as `Save` was |
| `ToKvn(options?)` | The [text form](#the-text-form-kvn) (KVN), as `Save` writes it with `CcsdsFormat.Kvn` (13.9.0) |

Each real value is written in its shortest round-trip form (`"R"`, invariant culture), which reads back bit for bit
([#728](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/728)). Before 11.0.0 a value written
in fixed-point form kept 14 decimals and 15 significant digits at most: an eccentricity of 0.00012345678901234567 was
written 0.00012345678901, up to 4.9e-11 of a value below 1e-3 lost.

The dates are written with the seven fraction digits of the 100 ns tick of their `DateTime`
(`2024-01-15T12:00:00.1234567`), as the CDM writer writes them, and read back to the tick ([#748](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/748)). Before the fix
of #748 they were written to the microsecond, the tick lost: a date read back up to 0.9 µs early.

The dates of the document follow the kind of their `DateTime`
([#617](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/617), decided by S. Guillet,
2026-11-17). `EPOCH`, `REF_FRAME_EPOCH` and `MAN_EPOCH_IGNITION` are in `TIME_SYSTEM` (CCSDS 502.0-B-3): a date of kind `Utc` or `Unspecified` is written as
the clock reading given, under any time system; a date of kind `Local` is written as its UTC under `TIME_SYSTEM = UTC`,
and under any other time system the writer throws `ArgumentException` (`opm`) naming the keyword, a local time having
no reading in TDB, TT, TAI or GPS that the writer could give without a conversion of time scales. `CREATION_DATE` is UTC
(Table 3-1): `Utc` and `Unspecified` as given, `Local` converted, whatever `TIME_SYSTEM`. Before 11.0.0 a local time was
written as its clock reading under every time system. The library's own conversions (`Opm.CreateFromStateVector`, `Spacecraft.ToOpm`) give dates of kind `Utc`.

### Factory Methods

| Method | Description |
|--------|-------------|
| `Opm.CreateFromStateVector(objectName, objectId, stateVector, originator?)` | Create from a state vector; writes `REF_FRAME` as the CCSDS name of the state's frame: for `Frame.ICRF` and `Frame.GCRF`, the same axes, `GCRF` about the Earth and `ICRF` about another centre ([ICRF, GCRF And EME2000](frames.md#icrf-gcrf-and-eme2000); before 13.5.0 `ICRF` for `Frame.ICRF` whatever the centre), the frame's own name otherwise (`ECLIPJ2000`, ...); a state in TEME is turned to these axes at its epoch with its covariance ([#1057](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1057); `TEME` before 13.1.0), `ITRF2000` for an `ItrsFrame` ([#994](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/994)); `J2000` before 11.0.0 ([#339](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/339)), a name now read as [EME2000](#a-message-in-eme2000) |
| `Opm.CreateMinimal(...)` | Create a minimal OPM with required fields only |

### Conversion

| Method | Description |
|--------|-------------|
| `ToStateVector(observer)` | Convert to a `StateVector` (applies unit conversion), its covariance in the frame of the state: see [The covariance](#the-covariance); `EPOCH` is read in `TIME_SYSTEM` (UTC, TAI, TDB, TT or GPS), another time system throws (#485). The library's writers write the epoch in UTC under `TIME_SYSTEM = UTC` (#479). The observer is optional: see [The centre](#the-centre) |
| `ToSpacecraft(naifId, maxOperatingMass, clock, observer)` | Create a `Spacecraft` from OPM data, under the rules of its constructor (`maxOperatingMass` `double.MaxValue` and `clock` `OBJECT_NAME + "_CLK"` at 65536 ticks per second by default, a `MASS` above `maxOperatingMass` throwing `ArgumentOutOfRangeException`, decision 77 of #668; before 11.0.0 the maximum was raised to the mass and the clock required): `naifId` in [-2147483, -1], and `clock` not attached to a spacecraft of another NAIF id (`ArgumentException`, #676); the observer as on `ToStateVector`; `DRAG_AREA` is the area of the drag and `SOLAR_RAD_AREA` that of the radiation ([The area of each force](force-models.md#the-area-of-each-force)), one given alone serving both and 1 m² without either (13.10.0; before, two different values threw `InvalidOperationException`, [#805](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/805)) |
| `GetManeuvers()` | The maneuvers in SI units, a list of `OpmManeuver`: see [The maneuvers of a message](#the-maneuvers-of-a-message) |
| `GetEpoch()` | `EPOCH` as a `Time` in its `TIME_SYSTEM` (UTC, TAI, TDB, TT or GPS), the epoch `ToStateVector` reads; another time system, as UT1, throws `InvalidOperationException` (R22 of [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), lot L7). `Epoch` keeps the `DateTime` of the message |
| `Validate()` | Validate and return `OpmValidationResult` |
| `IsValid()` | Whether `Validate()` reports no error (11.0.0) |

### The centre

Without an observer, `ToStateVector` and `ToSpacecraft` take the centre `CENTER_NAME` names (#679), read trimmed and in
any letter case:

| `CENTER_NAME` | Observer |
|---------------|----------|
| `SOLAR SYSTEM BARYCENTER`, `SSB`, `SOLAR_SYSTEM_BARYCENTER` | `Barycenter` 0 |
| `<PLANET> BARYCENTER`, `<PLANET>_BARYCENTER` (`MERCURY` to `PLUTO`) | `Barycenter` 1 to 9 |
| `EMB`, `EARTH MOON BARYCENTER`, `EARTH-MOON BARYCENTER` | `Barycenter` 3 |
| `SUN` | `CelestialBody` 10 |
| the SPICE name of a planet or moon of `PlanetsAndMoons` (`EARTH`, `MOON`, `MARS`, ...) | `CelestialBody` of its id |

The names are those SPICE gives the ids (`bodc2n`), which the writers emit, and NAIF's built-in synonyms of the
barycenters (NAIF IDs Required Reading). A `CelestialBody` is built in ICRF at the epoch, a `Barycenter` at the epoch.

- Any other `CENTER_NAME` without an observer (a ground station such as `DSS-13`, a site, a spacecraft, a body that only
  a kernel names) throws `ArgumentException`: pass the observer, which is then used as given.
- An observer whose NAIF id differs from the centre a known `CENTER_NAME` names throws `ArgumentException`.

Before 11.0.0 the observer was the Earth whatever `CENTER_NAME` said.

### A message in EME2000

`EME2000` is the mean equator and equinox of J2000, 23 mas from the ICRF. `ToStateVector`, and so `ToSpacecraft`, returns the
state of such a message in `Frame.ICRF`, its position, its velocity and its covariance turned by the IAU 2006 bias, and
`GetManeuvers` turns a delta-V given in `EME2000` the same way ([#1098](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1098), decided by S. Guillet, 2026-12-26). A LEO position
moves by up to 0.8 m and a GEO one by up to 4.7 m; before 13.4.0 the values were taken as if they were in the ICRF. `ICRF`
and `GCRF` are read as given. See [ICRF, GCRF And EME2000](frames.md#icrf-gcrf-and-eme2000).

`J2000` is another name of `EME2000` in a message, in `REF_FRAME`, `COV_REF_FRAME` and `MAN_REF_FRAME`: CCSDS 502.0-B-3 (annex D)
defines it as the "Earth Mean Equator and Equinox of J2000". `Metadata.ReferenceFrameEnum` is `EME2000`, the values are
turned the same way, and the validator gives a warning for a `REF_FRAME` in `J2000` ([#1104](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1104), decided by S. Guillet, 2026-12-27; before 13.5.0 they were read as given). An OPM
that this library wrote before 11.0.0 says `J2000` over values in the ICRF: replace the name by `GCRF`, or by `ICRF` about another centre than the
Earth, in `REF_FRAME` and in each `MAN_REF_FRAME`, before reading it. In the code, `J2000` stays the SPICE name of the ICRF ([The two meanings of
J2000](frames.md#the-two-meanings-of-j2000)).

### The covariance

`ToStateVector`, and so `ToSpacecraft`, gives the covariance in the frame of the state it returns, in m², m²/s and m²/s²,
whatever the `COV_REF_FRAME` of the message, read trimmed and in any case ([#1056](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1056)):

| `COV_REF_FRAME` | Covariance of the state |
|-----------------|-------------------------|
| none, or the frame of the state | the terms as given, bit for bit (`ICRF` and `GCRF` are one frame), turned with the state when `REF_FRAME` is `EME2000` or `J2000` |
| `EME2000` or `J2000`, the state in another frame | turned by the 23 mas between EME2000 and the ICRF |
| `RTN`, `RSW`, `RSW_INERTIAL` | turned from R = r/\|r\|, N = (r × v)/\|r × v\|, T = N × R, as the covariance of a [CDM](cdm.md) |
| `TNW`, `TNW_INERTIAL` | turned from T = v/\|v\|, W = (r × v)/\|r × v\|, N = W × T, in the plane of the orbit |
| `RSW_ROTATING`, `TNW_ROTATING` | the same axes, the velocity terms relative to the axes as they turn: the rate of the axes is added, below |
| another frame the library knows, inertial or Earth-fixed | carried by the Jacobian of the change of frame, as `StateVector.ToFrame` |
| a name it does not know | `InvalidOperationException` naming it |

The local axes are those of the inertial position and velocity. CCSDS 502.0-B-3
(3.2.4.11, verified on the text) makes RSW another name of RTN, puts the x axis of TNW along the velocity, W along the
orbital angular momentum and N to complete a right-handed system; the axes of RTN themselves are written in the SANA
registry of orbit-relative reference frames. The book also says (annex B5) that such a frame has an inertial and a rotating
version, and not which one a bare `RTN`, `RSW` or `TNW` is. The registry gives RTN as another name of `RSW_ROTATING`, and of
`RSW_INERTIAL` as the U.S. Space Force reads it in its CDMs. The library takes the inertial one, as for a
[CDM](cdm.md) (decided by S. Guillet, 2026-12-23). A message states its version by the names of the registry,
`RSW_INERTIAL`, `RSW_ROTATING`, `TNW_INERTIAL` and `TNW_ROTATING`; the registry has no `RTN_INERTIAL` nor `RTN_ROTATING`,
which stay unknown names, as `NTW_ROTATING`, `LVLH_ROTATING` and its other local frames do.

In the rotating version a position error p and a velocity error u, both on the axes, are the inertial velocity error
u + ω × p on the same axes. ω is along r × v, the third axis, of magnitude |r × v|/|r|² for RSW, and for TNW
GM |r × v|/(|r|³ |v|²), the rate of the direction of the velocity on the two-body motion about the observer (a
perturbation changes it by its ratio to the central gravity); the two are equal on a circular orbit. ω is taken as exact,
the one of the state given: it depends on the state, and the errors of the state it would carry are left out.
`TNW_ROTATING` about an observer whose GM is not finite and above 0 (a Lagrange point, a site) throws
`InvalidOperationException`; the other names read no GM.

The version changes the velocity terms of a covariance, not a delta-V: the covariance below, given in RTN, reaches 34.9 km
along the track after a day, and the same terms given in `RSW_ROTATING` 55.1 km.

The local axes of a state in an ITRF are built on that state in ICRF, and the covariance is then carried into its frame, as
`Cdm.ToStateVector` does. Local axes need a state whose position and velocity are not
parallel, or `InvalidOperationException`; a known frame outside its data (an ITRF past the Earth's kernel) throws
`SpiceException`.

Before 13.1.0 the matrix was attached as the message gives it, whatever its frame: a covariance of 100, 500 and 100 m in
RTN propagated for a day in LEO gave 12.7, 106 and 0.09 km where it gives 4.3, 34.9 and 0.09 km. A caller who turned the
matrix after `ToStateVector` must stop. `CovarianceReferenceFrameConsistent` still says whether the message names two frames.

A message whose covariance cannot be turned still gives its state, rebuilt without it:
`new Opm(opm.Header, opm.Metadata, new OpmData(opm.Data.StateVector)).ToStateVector()`.

`CovarianceMatrix.ToStateCovariance(state)` is the conversion itself, for the covariance of an [OMM](omm.md). Without
`COV_REF_FRAME` the covariance is in the `REF_FRAME` of the message, which the matrix does not hold: the state given must be
in that frame, the terms being returned as they are.

### A TEME of another date

`REF_FRAME_EPOCH` is the date of the axes of a `REF_FRAME` that has one. For a state in `TEME`, when it is not the `EPOCH`,
the state is on the true equator and mean equinox of that other date: `ToStateVector` turns it by the TEME of
`REF_FRAME_EPOCH` and returns it in ICRF, at its `EPOCH`, with its covariance (CCSDS 502.0-B-3,
table 3-2, verified on the text: the epoch of the frame, when its definition does not hold one; [#1056](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1056)). When it is the `EPOCH`, or absent, the state is in `Frame.TEME` as before. Before 13.1.0 it was read in the
TEME of its epoch: at 6 800 km 29 to 40 m off for 7 days between the two dates (2000 to 2026), 1.7 km for a year, 45 km for the TEME of
J2000 (`tools/opm_axes_reference`). `REF_FRAME_EPOCH` is not read for another frame, nor by the conversions of an OMM,
whose TEME is that of its epoch (4.2.4.9). The standard keeps TEME for the OMM (3.2.3.3, 4.2.4.9), although its table 3-2
names it among the examples of an OPM: an OPM in TEME is a message it does not provide for, which the library reads and,
since 13.1.0, no longer writes ([Spacecraft Export](#spacecraft-export)).

### Properties

| Property | Description |
|----------|-------------|
| `HasKeplerianElements` | Whether optional Keplerian elements are present |
| `HasSpacecraftParameters` | Whether optional spacecraft parameters are present |
| `HasManeuvers` | Whether maneuver parameters are present |
| `HasCovariance` | Whether the optional covariance matrix is present |

## Spacecraft Export

`Spacecraft.ToOpm(originator, epoch, options)` exports to OPM
format the spacecraft at `epoch`, the epoch of its initial orbital parameters by default (kept, decided by S. Guillet, 2026-11-18): its state, its mass and its
maneuvers at that instant ([#658](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/658), decided
by S. Guillet, 2026-11-17). `OpmExportOptions` (`IncludeKeplerianElements`, `IncludeSpacecraftParameters`,
`IncludeManeuvers`, all true, `null` for `Default`) chooses the blocks written besides the state; they were three bools
of `ToOpm` before 11.0.0 (D1 of [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668),
lot L7). Its `ReferenceFrame` chooses [the name of the frame](#the-name-of-the-frame).

- A spacecraft that holds a trajectory (the solution of a propagation by `Propagate`, `Scenario.Simulate` or a
  `CentralBodyPropagator` built directly, or tables given by `AddPropagatedStates` to a spacecraft other than a TLE one;
  [The trajectory](spacecraft.md#the-trajectory)) writes the state read from it,
  `GetEphemeris(epoch, observer, frame, Aberration.None)` with the observer and the frame of its initial orbital
  parameters (ICRF for a TLE or an orbit in TEME, and for any orbit when `ReferenceFrame` is given), with the mass and the impulses ignited by then: its mass after the propagation plus the
  fuel of the impulses ignited after the epoch, and the impulses ignited by the epoch. An impulse counts from its
  ignition, the start of its thrust window, the `MAN_EPOCH_IGNITION` written. The propagated state receives its ΔV at
  its event, the centroid of the acceleration of the burn, about half of the burn later (`ImpulseManeuver`, #335): at
  an epoch between the two (2.6 s for a 5.2 s burn) the state written is the state before the impulse, with the burn listed and its fuel spent; from the event on,
  the state after it. An epoch outside the trajectory throws `InvalidOperationException`, as every read there
  ([#527](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/527)); so does the default epoch
  when the propagation started later.
- A spacecraft without a trajectory (never propagated, or a TLE spacecraft only sampled by `TlePropagator`) writes
  `InitialOrbitalParameters.ToStateVector(epoch)`, the two-body motion of osculating elements (SGP4 for a TLE), with its
  mass now and the maneuvers its chain executed, none when it never ran, as before 11.0.0. About an observer whose GM is
  not finite and above 0 (a Lagrange point, a site, a body without `BODYnnn_GM`), that motion and the Keplerian
  elements have no GM to read: the export throws `InvalidOperationException` naming its `BODYnnn_GM` (#863, decided by
  S. Guillet, 2026-12-05; the error of the eccentricity before). Only an initial orbit given as a `StateVector`, with
  `IncludeKeplerianElements` false and the epoch of that state, is written: the state itself, read without a GM.
  Initial Keplerian or equinoctial elements have no state without a GM, so their export throws at every epoch, their
  own included.

Before 11.0.0 a propagated spacecraft wrote the motion of its initial orbit with the mass and every maneuver after the
propagation: 1 212 km and 1 137 m/s off the propagated state one burn later. Every argument is optional, so name the ones you pass (`epoch: epoch`). The spacecraft needs a `CosparId` (`InvalidOperationException` otherwise).
The Keplerian elements of an orbit given in a rotating frame (ITRF93, ...) are not written, unless `ReferenceFrame` asks for
the axes of the ICRF: they are in ICRF, and the message names one frame, `REF_FRAME` ([#1131](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1131);
before 13.10.0, elements of the relative velocity were written).
The Keplerian elements are those of `OpmKeplerianElements.FromKeplerianElements` with the true anomaly, each angle
written as its value in [0, 360), inside the schema's [-360, 360). `FromKeplerianElements` writes 0 for an angle of
2π, which the [0, 2π) normalization of `KeplerianElements` gave for a negative angle below half the ulp of 2π, where it
wrote 360 before 11.0.0, which the schema rejects; the elements of `ToOpm`, computed from a state, never reach 2π, so
its output is unchanged ([#708](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/708)); an angle inside [0, 360) is written as before, bit for bit.
Since [#471](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/471) the elements store such an
angle as 0 themselves (`SpecialFunctions.NormalizeAngle`, [Keplerian elements](keplerian-elements.md#properties)).

The covariance of the initial state (`StateVector.Covariance`, m², m²/s, m²/s²) is exported, in km², km²/s and km²/s², when
the OPM is written at the initial epoch (the default, or the same instant in any time scale) (#551). At another epoch the
OPM carries no covariance: moving it there would take the state transition matrix, which the export does not compute.

### The name of the frame

The state is written in the frame of the spacecraft's initial orbital parameters. `REF_FRAME` carries the CCSDS name of that
frame ([#339](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/339), decided by S. Guillet, 2026-11-18), and each `MAN_REF_FRAME` that of the frame its delta-V is in,
the frame of the propagation:

| Initial orbit | `REF_FRAME` and `MAN_REF_FRAME` |
|---------------|---------------------------------|
| In `Frame.ICRF` or `Frame.GCRF`, about the Earth | `GCRF` (`ICRF` for `Frame.ICRF` before 13.5.0) |
| In one of the two, about another body | `ICRF` |
| A TLE, or an orbit in TEME | `GCRF`: the state, its Keplerian elements and its covariance are turned to these axes at the epoch of the message, since CCSDS 502.0-B-3 keeps TEME for the OMM (3.2.3.3, 4.2.4.9; [#1057](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1057), decided by S. Guillet, 2026-12-23); the delta-V is on them already ([#675](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/675), [#841](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/841)) |
| In another frame (`ECLIPJ2000`, ...) | The name of that frame |

`GCRF` and `ICRF` are two names of the same axes, with the same values ([ICRF, GCRF And
EME2000](frames.md#icrf-gcrf-and-eme2000)). `OpmExportOptions.ReferenceFrame` (`CcsdsReferenceFrame?`, `null` by default for
the rule above; 13.5.0) asks for one of them, `ICRF` for a tool that does not know `GCRF`:

```csharp
// Inputs: spacecraft (Spacecraft), epoch (Time)
var icrf = spacecraft.ToOpm(epoch: epoch, options: new OpmExportOptions { ReferenceFrame = CcsdsReferenceFrame.ICRF });
```

It names these axes in the whole message, the maneuvers included. An orbit in another frame is then turned to them, its state,
its Keplerian elements and its covariance, while each of its maneuvers keeps the frame of its components (`ECLIPJ2000`, ...).
Any other value, and `GCRF` for an orbit about another body than the Earth, throws `ArgumentException` (`options`).

## Example

```csharp
// Inputs: spacecraft (Spacecraft), epoch (Time), earth (CelestialBody)
// Export spacecraft state to OPM, in the frame of its state
var opm = spacecraft.ToOpm(epoch: epoch);
opm.Save("state.opm.xml");

// Load and convert back
var loaded = Opm.Load("state.opm.xml");
var sv = loaded.ToStateVector(earth);
```

## Building an OPM

The data model builds a message field by field, in CCSDS units: `OpmStateVector` the required state (km, km/s),
`OpmKeplerianElements` (km, degrees), `CovarianceMatrix` (km², km²/s, km²/s²), `OpmManeuverParameters` (s, kg, km/s)
and `OpmUserDefinedParameters` the optional blocks, assembled by `OpmData`.

```csharp
// Inputs: epoch (DateTime), the epoch of the state; x, y, z (double, km) and vx, vy, vz (double, km/s), its components
var header = CcsdsHeader.Create("My Organization");
var metadata = new OpmMetadata("SAT-1", "2024-001A", "EARTH", "GCRF", "UTC");

// State vector (required) - units: km, km/s
var stateVector = new OpmStateVector(epoch, x, y, z, vx, vy, vz);

// Keplerian elements (optional) - units: km, degrees
var keplerianElements = OpmKeplerianElements.CreateWithTrueAnomaly(
    semiMajorAxis: 6878.137,   // km
    eccentricity: 0.001,
    inclination: 51.6,         // degrees
    raan: 120.0,               // degrees
    aop: 90.0,                 // degrees
    trueAnomaly: 45.0,         // degrees
    gm: 398600.4418);          // km³/s²

// Covariance matrix (optional) - units: km², km²/s, km²/s²
var covariance = new CovarianceMatrix(
    cxX: 1.0e-6, cyX: 0.0, cyY: 1.0e-6, czX: 0.0, czY: 0.0, czZ: 1.0e-6,
    cxDotX: 0.0, cxDotY: 0.0, cxDotZ: 0.0, cxDotXDot: 1.0e-9,
    cyDotX: 0.0, cyDotY: 0.0, cyDotZ: 0.0, cyDotXDot: 0.0, cyDotYDot: 1.0e-9,
    czDotX: 0.0, czDotY: 0.0, czDotZ: 0.0, czDotXDot: 0.0, czDotYDot: 0.0, czDotZDot: 1.0e-9,
    referenceFrame: "GCRF");

// Maneuver parameters (optional) - units: s, kg, km/s
var maneuver = new OpmManeuverParameters(
    manEpochIgnition: epoch.AddHours(2),
    manDurationSeconds: 120.0,        // seconds
    manDeltaMass: -30.0,       // kg (negative = expelled)
    manRefFrame: "RSW",
    manDv1: 0.05,              // km/s (radial)
    manDv2: 0.0,               // km/s (transverse)
    manDv3: 0.01);             // km/s (normal)

// User-defined parameters (optional)
var userParams = new OpmUserDefinedParameters(
    new Dictionary<string, string>
    {
        ["MISSION_ID"] = "MISSION-001",
        ["OPERATOR"] = "Space Agency"
    });

// Assemble OPM data
var data = new OpmData(
    stateVector: stateVector,
    keplerianElements: keplerianElements,
    mass: 2000.0,                         // kg
    dragArea: 30.0,                       // m²
    dragCoefficient: 2.2,
    solarRadiationPressureArea: 35.0,     // m²
    solarRadiationCoefficient: 1.5,
    covariance: covariance,
    maneuvers: new[] { maneuver },
    userDefinedParameters: userParams);

var opm = new Opm(header, metadata, data);
opm.Save("complete_opm.xml");
```

## The maneuvers of a propagation

`ImpulseManeuver.ToOpmManeuverParameters` gives the OPM block of an executed impulse, which `Spacecraft.ToOpm` writes
for each impulse ignited by its epoch. Its delta-V components are `DeltaV` in km/s, never rotated, in the inertial frame
of the propagation that executed the impulse, and its `MAN_REF_FRAME` is by default the CCSDS name of that frame:
after a propagation in `Frame.ICRF` or `Frame.GCRF`, `GCRF` about the Earth and `ICRF` about another body, `ECLIPJ2000` after
one in ECLIPJ2000, `GCRF` for a TLE or an osculating TEME spacecraft, propagated in ICRF ([#763](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/763); `EME2000` whatever the frame before 11.0.0). A `referenceFrame`
given is written as given, the components unchanged. An impulse not executed, or re-armed by a later run, has no
block (`InvalidOperationException`).

```csharp
// Inputs: spacecraft (Spacecraft), propagated with impulse maneuvers
foreach (var maneuver in spacecraft.ExecutedManeuvers)
{
    if (maneuver is ImpulseManeuver impulseManeuver && impulseManeuver.ThrustWindow.HasValue)
    {
        var opmManeuver = impulseManeuver.ToOpmManeuverParameters(
            comments: new[] { "Orbit raising maneuver" });

        Console.WriteLine($"Epoch: {opmManeuver.ManEpochIgnition}");
        Console.WriteLine($"Duration: {opmManeuver.ManDurationSeconds} s");
        Console.WriteLine($"Delta-V: {opmManeuver.DeltaVMagnitude:F6} km/s");
        Console.WriteLine($"Delta-Mass: {opmManeuver.ManDeltaMass} kg");
    }
}
```

## The maneuvers of a message

`Opm.GetManeuvers()` reads the maneuver blocks in SI units ([#1056](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1056)), an `OpmManeuver` each, in the order of the
message; the list is empty without maneuvers.

| Property | Description |
|----------|-------------|
| `Ignition` | `MAN_EPOCH_IGNITION` as a `Time` in the scale of `TIME_SYSTEM`; a UTC date inside a leap second is its instant in TAI |
| `Duration` | `MAN_DURATION`, a `TimeSpan`, zero for an impulse |
| `MassChange` | `MAN_DELTA_MASS` in kg, zero or negative |
| `DeltaV` | The delta-V in m/s, on `Axes` |
| `Axes` | A [`DeltaVAxes`](enumerations.md#deltavaxes): `Icrf`, `Rtn`, `Tnw` or `Other` |
| `FrameName` | `MAN_REF_FRAME` as the message writes it, trimmed |

A delta-V in an inertial frame (`EME2000` or `J2000`, which are one frame, `TEME`, `ECLIPJ2000`, any frame SPICE knows that does not rotate relative to the
ICRF) is turned to the ICRF at the ignition. `RTN` and `RSW` are `Rtn`, `TNW` is `Tnw`, and so are
`RSW_INERTIAL`, `RSW_ROTATING`, `TNW_INERTIAL` and `TNW_ROTATING`, a delta-V being one vector in both versions, the components as given: these axes
need the state at the burn, which `DeltaVIn(state)` takes to give the vector in the frame of that state, the local axes
those of its inertial position and velocity. An Earth-fixed or other rotating frame, a name the library does not know, or a
frame whose orientation the loaded kernels do not give, is `Other`: `DeltaV` holds the components of the message, and
`DeltaVIn` throws `InvalidOperationException`. A `TEME` maneuver is on the TEME of its ignition, whatever `REF_FRAME_EPOCH`.

```csharp
// Inputs: opm (Opm), a message with maneuvers, and atBurn (StateVector), the state of the spacecraft at the burn
foreach (var maneuver in opm.GetManeuvers())
{
    Console.WriteLine($"{maneuver.Ignition}: {maneuver.DeltaV} m/s on {maneuver.Axes} ({maneuver.FrameName}), {maneuver.MassChange} kg");
    if (maneuver.Axes != DeltaVAxes.Other)
    {
        // The velocity after the burn taken as an impulse, in the frame of the state
        Vector3 after = atBurn.Velocity + maneuver.DeltaVIn(atBurn);
    }
}
```

A message gives neither the engine nor the tank of its maneuvers, so the library does not turn it into a plan. On a
spacecraft that has them, each maneuver is a [`DeltaVManeuver`](impulse-maneuvers.md#deltavmaneuver) (since 13.1.0), whose
date is the centroid of the thrust while `Ignition` is its start: about half the duration later, exactly
`Duration` × (1/x + 1/ln(1 − x)) for x the fraction of the mass burned, −`MassChange` over the mass before the burn. A
maneuver on `DeltaVAxes.Other` makes the constructor throw: turn its delta-V to the ICRF first. The fuel is that of the
engine of the spacecraft, not `MAN_DELTA_MASS`.

```csharp
// Inputs: opm (Opm), a message with maneuvers, spacecraft (Spacecraft), with one engine and its fuel, and window (Window)
var plan = opm.GetManeuvers()
    .Select(maneuver => new DeltaVManeuver(maneuver.Ignition + maneuver.Duration / 2.0, maneuver.DeltaV, maneuver.Axes))
    .ToArray();
spacecraft.SetManeuvers(plan);
var solution = spacecraft.Propagate(window, new PropagationOptions());
```

## The text form (KVN)

Since 13.9.0 an OPM is also read and written in the text form of CCSDS 502.0-B-3, one `keyword = value [unit]` per line:

```text
CCSDS_OPM_VERS               = 3.0
CREATION_DATE                = 2026-03-01T12:00:00.0000000
ORIGINATOR                   = MyOpsCenter
OBJECT_NAME                  = SAT
```

```csharp
// Inputs: opm (Opm)
string text = opm.ToKvn();
opm.Save("state.opm", new CcsdsWriteOptions { Format = CcsdsFormat.Kvn });

// The form is told by what the document holds
Opm fromText = Opm.Parse(text);
Opm fromFile = Opm.Load("state.opm");
```

It follows the rules of [the text form of the CDM](cdm.md#the-text-form-kvn): the same checks and the same reader as the XML, a refusal
naming the line of the text; written with the keywords in the order of the standard, each value with its unit, printable ASCII
characters, 254 characters at most in a line and 16 digits at most in a number, which rounds a position by nanometres where the XML
keeps every bit. What is particular to the OPM:

- the versions 1.0, 2.0 and 3.0 are read, and 3.0 is written;
- a maneuver starts at its `MAN_EPOCH_IGNITION`, and the maneuvers follow each other;
- a user-defined parameter is `USER_DEFINED_` and its name, after the maneuvers;
- a maneuver notification of space-track.org is refused, the message naming `ManeuverNotification`, which
  [reads it](space-track.md#the-maneuver-notification).

Another independent reference tool and ccsds-ndm 3.1.1 read the texts written, for a LEO, a GEO and an HEO with a covariance or with three burns: the first gives the numbers
of the text, and the same ones as from the XML (`tools/oem_reference`). The five `opm` cases of the
conformance suite are in [The Orbit Message (OPM)](../guides/validation.md#the-orbit-message-opm).

## See Also

- [OMM](omm.md)
- [CDM](cdm.md)
- [OEM](oem.md)
- [Space-Track](space-track.md)
- [StateVector](state-vector.md)
- [Spacecraft](spacecraft.md)
