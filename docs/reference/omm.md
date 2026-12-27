# CCSDS OMM

The `IO.Astrodynamics.Ccsds` module supports loading, validating, serializing, and converting CCSDS Orbit Mean-Elements Messages.

## Omm Class

`Omm` represents a parsed OMM message containing mean orbital elements and associated metadata.

### Loading

| Method | Description |
|--------|-------------|
| `Omm.Load(path, options?)` | The one OMM of a file, with the checks of `CcsdsReadOptions`: the schema, then the content, both by default |
| `Omm.LoadAll(path, options?)` | Every OMM of a file, an NDM of several messages included, in document order |
| `Omm.Parse(xml, options?)` | The one OMM of an XML text, or of a `TextReader` read to its end |
| `Omm.ParseAll(xml, options?)` | Every OMM of an XML text, or of a `TextReader` |
| `Omm.TryLoad(path, out omm, options?)` | `Load` without an exception: false for a missing file or a document the checks or the reader refuse |
| `Omm.TryParse(xml, out omm, options?)` | `Parse` without an exception |

One verb set reads and writes the three CCSDS messages, `Omm`, `Opm` and `Cdm`, as the `Tle` reads its text (R22 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), lot L7): `CcsdsReadOptions`
(`ValidateSchema`, `ValidateContent`, both true, and the switches of the content check `ValidatePhysicalConstraints`,
`ValidateTleRequirements` and `WarnOnMissingOptionalFields`, null to run it, false to turn it off) and `CcsdsWriteOptions`
(`ValidateContent`, `WrapInNdmContainer`, `Indent`, all true, and `Format`, XML, the only form of an OMM and an OPM here) are the options of every read and every write, `null` for
`Default`. Before 11.0.0 the loads were
`LoadFromFile`, `LoadFromString`, `LoadFromStream` and `TryLoadFromFile` with two bools; the reader, the writer and the
validator (`OmmReader`, `OmmWriter`, `OmmValidator`) are internal since 11.0.0, their switches those of
`CcsdsReadOptions`: `new CcsdsReadOptions { ValidateTleRequirements = false }` reads an OMM whose TLE parameters lack
`NORAD_CAT_ID`, the other checks kept.

The exceptions of the OMM reader, `OmmParseException` and `OmmValidationException`, derive from `CcsdsFormatException`, a `FormatException` of
`IO.Astrodynamics.Ccsds` shared by the OMM, OPM and CDM readers, so that one `catch (CcsdsFormatException)` covers a
document that cannot be read, at parsing or at validation (11.0.0, R03 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668): before, each derived from
`Exception` alone).

Each load reads one OMM: a standalone `<omm>`, or the one `<omm>` of an `<ndm>` or of another root (messages of
another type beside it are ignored). A document that holds several OMMs, such as a catalog NDM, or a second OMM at any depth below the root, throws
`OmmParseException` naming their number and `LoadAll`, and `TryLoad` returns false (#679); before 11.0.0 the first one
was read. `LoadAll` and `ParseAll` read every OMM of such a document, the schema checked once and the content of each.

The OMM itself holds one header and one body, the body one segment, the segment one metadata and one data section, and
the data at most one of each block (NDM/XML 4.0.0, `ndmxml-4.0.0-omm-3.0.xsd`; CCSDS 502.0-B-3). An OMM
with a second segment, or a second header, body, metadata, data section or block, throws `OmmParseException` naming
the element and its count without the schema check (`ValidateSchema = false`); with it the schema rejects the document
first, an `OmmValidationException` (`TryLoad` returns false either way). Before 11.0.0 the first one was read and
the others dropped, a whole second segment included. Split such a document into one message per segment.

A keyword whose value the data model refuses throws `OmmParseException` naming the keyword, its value, its block and the
rule, the data model's exception as `InnerException` (fourth round of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668)): `ECCENTRICITY` negative,
`INCLINATION` outside [0, 180], `RA_OF_ASC_NODE`, `ARG_OF_PERICENTER` or `MEAN_ANOMALY` outside [-360, 360),
`MEAN_MOTION` or `SEMI_MAJOR_AXIS` not above 0, `GM` not above 0, `ELEMENT_SET_NO` outside [0, 9999], `REV_AT_EPOCH`
negative, a negative spacecraft parameter, an empty `OBJECT_NAME`, `OBJECT_ID`, `CENTER_NAME`, `REF_FRAME`,
`TIME_SYSTEM`, `MEAN_ELEMENT_THEORY` or `ORIGINATOR`, or a blank `USER_DEFINED` parameter name, for example
`ECCENTRICITY '-0.5' in meanElements is invalid: Eccentricity must be non-negative.` Before 11.0.0 the
`ArgumentOutOfRangeException` or `ArgumentException` of the data model's constructor crossed the reader, naming its
parameter. With the schema check the schema rejects most of these values first (`OmmValidationException`), but not those
its types allow: `MEAN_MOTION` and `SEMI_MAJOR_AXIS` are `xsd:double` and the metadata strings `xsd:string`, so a
`MEAN_MOTION` of 0 or an empty `OBJECT_NAME` throws `OmmParseException` with the default validation too. These rules
go beyond the schema and are the library's ([#708](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/708), decided by S. Guillet, 2026-11-16): a = (μ / n²)^(1/3) is
infinite for a mean motion of 0 and no mean motion or semi-major axis below 0 describes an orbit, CCSDS 502.0-B-3 makes
`OBJECT_NAME` and the other metadata mandatory, each with a non-empty value (7.5.1; 8.13.1 for ODM/XML), and the parse exception
names the keyword. The readers refuse these schema-valid values, as before 11.0.0.
`TryLoad` returns false.
The constructors of the data model (`MeanElements`, `OmmMetadata`, ...) keep their `ArgumentException`; a ranged
parameter of `MeanElements` (a, n, e, i, the three angles, GM) or `SpacecraftParameters` refuses NaN and ±Infinity with
its `ArgumentOutOfRangeException`, and so does `Tle.ToOmm`, which builds them, for such a value, where it wrote `NaN` ([#708](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/708)).
The values without a range are real numbers too ([#717](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/717)): a term of `CovarianceMatrix` and a value of `TleParameters`
(`BSTAR`, `BTERM`, `MEAN_MOTION_DOT`, `MEAN_MOTION_DDOT`, `AGOM`) throw `ArgumentOutOfRangeException` naming the
parameter (`cxX` ... `czDotZDot`; `bstar`, `bterm`, `meanMotionDot`, `meanMotionDDot`, `agom`) for NaN or ±Infinity, from
the constructors, the covariance factories (`FromFullMatrix`, `FromMatrix`, `FromMatrixWithUnitConversion`), the four
`TleParameters.CreateWith*` factories and `Omm.CreateForTle`. Before 11.0.0 they built it, `Validate()` passed it (an
infinite `BSTAR` with an information message only) and `SaveToStream` wrote `NaN`, `Infinity` or `-Infinity`, which the
reader refuses. `Tle.ToOmm`, whose values come from the finite text of a TLE, is unchanged.

A numeric value is a real number: a text that .NET reads as NaN or ±Infinity (`NaN`, `Infinity` or `-Infinity` in any
case, or a value beyond the range of a `double` such as `1e400`, which .NET rounds to ±Infinity) throws
`OmmParseException` naming the keyword and the text, for every numeric keyword of the message ([#708](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/708)), for example
`Failed to parse numeric value 'NaN' for field 'ECCENTRICITY': not a finite number.` Before 11.0.0 the document loaded
with the value, which every range check passed, the comparisons with NaN being false. The schema step does not stop
these values: .NET's schema validator accepts NaN against the bound facets of NDM/XML 4.0.0 and `Infinity` or an
overflow as an `xsd:double`. `TryLoad` returns false. The lexical `INF` and `-INF` of `xsd:double` throw the parse exception, as before.

A date (`EPOCH`, `CREATION_DATE`) is read in the two forms of CCSDS 502.0-B-3: calendar
(`2026-01-13T05:00:55.752768`) or day of year (`2026-013T05:00:55.752768`), each field with its leading zeros, any
fraction, an optional `Z` or `±hh:mm` offset of the NDM/XML `epochType`, as UTC. Any other text throws `OmmParseException`
naming the field and the text ([#619](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/619), decided by S. Guillet, 2026-11-17): a time alone, a date alone, a bare
number, a space or a lowercase `t` for the `T`, a decimal comma, a missing second, a short offset, a blank around the
date. Before 11.0.0 the reader passed such a text to `DateTime.TryParse`, which gave a time alone the day of the read
and `1.5` or `1,5` 5 January of the current year.

`REF_FRAME` of an ITRF name (`ITRF`, `ITRF93`, `ITRF-93`, `ITRF-97`, `ITRF2000` to `ITRF2020`) is read by
`ToMeanElements()` as the Earth's body-fixed frame of the process, as in the [OPM](opm.md) (#994).

A date of `23:59:60.f` on the eve of a leap second of the library's table (`CREATION_DATE`, and `EPOCH` and
`REF_FRAME_EPOCH` under `TIME_SYSTEM = UTC`) is read as its instant ([#616](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/616), [the leap-second label rule](time-and-windows.md#a-utc-label-inside-a-leap-second)): `GetEpoch()` and `ToMeanElements()`
give that instant in TAI, `2016-12-31T23:59:60.5` giving `2017-01-01T00:00:36.5 TAI`; `Epoch` reads the second before,
23:59:59.5, the UTC label of that instant; the writer writes it `2016-12-31T23:59:60.5000000`. A second 60 anywhere else,
or under another `TIME_SYSTEM`, throws `OmmParseException`, and `new Omm` of such a date under another `TIME_SYSTEM`
throws `ArgumentException` (`data`). `ToTle()` throws `InvalidOperationException` naming `EPOCH` for an epoch inside a
leap second, whatever `TIME_SYSTEM`: the epoch of a TLE holds no 23:59:60 (before #616, such a date threw
`OmmParseException`, and a TAI `EPOCH` inside a leap second gave a TLE 1 s early).

`TIME_SYSTEM`, `REF_FRAME` and `MEAN_ELEMENT_THEORY` are read trimmed and in any letter case, the rule of `CENTER_NAME` ([#749](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/749)): `<TIME_SYSTEM> UTC </TIME_SYSTEM>` is UTC and `<REF_FRAME> TEME </REF_FRAME>` TEME, and
`Metadata.TimeSystem`, `Metadata.ReferenceFrame` and `Metadata.MeanElementTheory` keep the text as read, which the writer writes back. Before the fix of #749
a padded value was an unknown one: `TimeSystemEnum` null, the epoch conversions throwing `InvalidOperationException`
naming the value and the validator warning.

A term of the covariance (`CX_X` ... `CZ_DOT_Z_DOT`, km², km²/s, km²/s²) whose value in m², m²/s or m²/s², its product by
1e6, is beyond the range of a `double` (above about 1.8e302) throws `OmmParseException` naming the keyword and the text,
and `new CovarianceMatrix(...)` and its factories `ArgumentOutOfRangeException` naming the term
([#729](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/729)): `ToMatrixWithUnitConversion` gave ±Infinity before 11.0.0.
`CovarianceMatrix.ToStateCovariance(state)` gives the covariance in m², m²/s and m²/s² turned from its `COV_REF_FRAME`
(`RTN`, `RSW`, `TNW`, the inertial and rotating versions of the last two, or a frame the library knows) into the frame of a state, such as the osculating state of the
message's TLE, `omm.ToTle().ToOsculating()`, in TEME; without `COV_REF_FRAME` the state must be in the `REF_FRAME` of the
message, the terms being returned as they are. The rules are those of [an OPM](opm.md#the-covariance)
([#1056](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1056)). `ToTle` throws `InvalidOperationException`
naming `MEAN_MOTION` and its value for a mean motion above the 99.99999999 rev/day its 11-character TLE field holds, as
for a `NORAD_CAT_ID` or a `REV_AT_EPOCH` the TLE cannot represent; before 11.0.0 it threw the TLE's line-length
`ArgumentException`, and above about 2.86e307 rev/day, where the conversion to rad/s and back overflowed, it returned a
TLE whose mean motion was the text `Infinity` ([#729](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/729)). It throws
`InvalidOperationException` naming `ECCENTRICITY` and its value for an eccentricity of 1 or more: a mean motion defines an
ellipse, and the TLE field holds a value below 1; before 11.0.0 it wrote 0.9999999, a TLE of another orbit
([#759](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/759)). An eccentricity within 1e-6
below 1, the near-parabolic band, is rounded to its field: `ToMeanElements` refuses such mean elements
([#845](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/845)), while `ToTle` writes the
message's numbers, a TLE SGP4 refuses (an Earth orbit in the band whose apoapsis stays inside the Earth's Hill sphere
has a perigee radius below 748 m). `Omm.ToMeanElements` (and `ToTle`) gives a finite mean motion in rad/s above about 2.86e307
rev/day, where (n × 2π) / 86400 gave +Infinity; such elements carry no orbit a TLE can hold. A negative `REV_AT_EPOCH` names `revolutionNumberAtEpoch` in the `ArgumentOutOfRangeException` of
`TleParameters` (its constructor and the four `CreateWith*` factories), the parameter they take, where it named
`revNumber` ([#734](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/734)).

### Schema validation

`CcsdsReadOptions.ValidateSchema` checks the document against the CCSDS NDM/XML 4.0.0 schemas (CCSDS
505.0-B-3) in its form, as SANA publishes them: a root `ndm` or `omm` without a namespace, every element unqualified (the
form of Space-Track and of the writer, SANA's `ndmxml_unqualified` set) or every element below the root in the
namespace `urn:ccsds:schema:ndmxml` (the qualified set). Any other root is an error, and so is an `ndm` that holds no
`omm` child (an empty `ndm`, or one of other messages only), which the NDM master accepts but in which the reader
finds no OMM (`OMM007`; reported valid before 11.0.0, `Load` then throwing `OmmParseException`).
A root in the namespace, the library's earlier form of a bare message, is checked as before, against the OMM schema with that root declared in the
namespace (an `ndm` root in the namespace has no declaration and is rejected, by SANA too). The unqualified set is the
embedded one with its `elementFormDefault` set to `unqualified`, the one difference between the two sets SANA publishes.

Before the third round of [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668) an
unqualified document matched no declaration of the validator, so it was reported valid with a warning per element and
nothing below its root was checked: an OMM with `ECCENTRICITY` -0.5 threw `ArgumentOutOfRangeException` from
`MeanElements` and one with `INCLINATION` in `rad` loaded, and undeclared elements were ignored. Such a document now
makes `Load` throw `OmmValidationException`; fix the document, or pass `new CcsdsReadOptions { ValidateSchema = false }` to read it without the
schema step, where a keyword out of its range, as that `ECCENTRICITY`, throws `OmmParseException` since the fourth round
(above). A valid document, the writer's output included, validates without a warning.

### Documents nobody checked

The three CCSDS readers (OMM, OPM, CDM) read a document from any source at a cost, in time and in memory, proportional to
its size, and with no limit on its size or on its number of messages. Whatever `CcsdsReadOptions` asks, three documents are refused
with the parse exception of the message (`OmmParseException`, `OpmParseException`, `CdmParseException`; `TryLoad` and
`TryParse` return false):

- a document that holds a document type declaration (`<!DOCTYPE ...>`), which NDM/XML does not use: no entity it
  declares is expanded, and nothing it names is opened;
- a document whose elements nest more than 64 deep, the root counting 1: a valid OMM, OPM or CDM has 7 levels, its
  `ndm` included;
- a document with an element or an attribute in a namespace whose name is longer than 1000 characters: the longest of a
  valid message has 41. A namespace that is only declared is not refused.

The schema check stops after 100 issues, or earlier once their messages hold more than 200000 characters; its last
issue then says that the document may hold more. A document of fewer issues has them all, in the same order. Every
message of an exception or of an issue is at most about 2000 characters: a longer one has the names, the namespaces and
the values it quotes shortened to their ends, with the number of characters each had (`[... 50000 characters ...]`). The
message of a validation exception holds the messages of its errors: the first three of an OMM or an OPM, and those of a
CDM up to about 20000 characters, more than a hundred ordinary errors, the others counted. `ValidationResult` holds them all.

The encoding that the XML declaration names is that of the bytes of a file. It is not read in a text given to `Parse`,
whose characters are already decoded, so a text that starts with `<?xml version="1.0" encoding="utf-16"?>` is read with
the schema check as without it. A file is read in UTF-16 or UTF-32 by its byte order mark or its first character,
otherwise in the encoding its declaration names, in its first 64 kB, and in UTF-8 without one; an invalid byte of UTF-8,
UTF-16 or UTF-32, a character cut at the end of the file included, is an error without a position.

### Content validation

`CcsdsReadOptions.ValidateContent`, `CcsdsWriteOptions.ValidateContent` and `Validate()` check the physical constraints of the data model's values. Each
error check is the negation of its admitted range, so that NaN, in no range, is an error (`OMM002`), as is an infinite
value where the range is half-open: a covariance variance must be finite and non-negative; the covariance constructors
refuse a non-finite term ([#717](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/717)) but take a negative one, which the validator reports ([#708](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/708); before 11.0.0 a NaN
variance was valid). The warnings and the
information levels (an unusual drag coefficient, a large eccentricity) are unchanged. `RA_OF_ASC_NODE`,
`ARG_OF_PERICENTER` and `MEAN_ANOMALY` are checked against [-360, 360), the `angleRange` of the schema and the range of
`MeanElements` (#708: [0, 360) before 11.0.0, so the default `Load` threw `OmmValidationException` for a schema-valid
negative angle); `ToTle` writes a negative angle as its value in [0, 360). A `MASS` of 0, a `massType` value, is
valid, as for the other spacecraft parameters (#708: an error before 11.0.0).

### Saving

| Method | Description |
|--------|-------------|
| `Save(path, options?)` | Write to a file, in UTF-8, with the output of `CcsdsWriteOptions`: the content validated, wrapped in an `ndm` and indented by default; a `Stream` too, left open |
| `ToXml(options?)` | The XML text, as `Save` writes it; validated by default since 11.0.0, as `Save` was |

Each real value is written in its shortest round-trip form (`"R"`, invariant culture), which reads back bit for bit
([#728](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/728)). Before 11.0.0 a value written
in fixed-point form kept 14 decimals and 15 significant digits at most: an eccentricity of 0.00012345678901234567 was
written 0.00012345678901, up to 4.9e-11 of a value below 1e-3 lost.

The dates are written with the seven fraction digits of the 100 ns tick of their `DateTime`
(`2024-01-15T12:00:00.1234567`), as the CDM writer writes them, and read back to the tick ([#748](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/748)). Before the fix
of #748 they were written to the microsecond, the tick lost: a date read back up to 0.9 µs early.

The dates of the document follow the kind of their `DateTime`
([#617](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/617), decided by S. Guillet,
2026-11-17). `EPOCH` and `REF_FRAME_EPOCH` are in `TIME_SYSTEM` (CCSDS 502.0-B-3): a date of kind `Utc` or `Unspecified` is written as
the clock reading given, under any time system; a date of kind `Local` is written as its UTC under `TIME_SYSTEM = UTC`,
and under any other time system the writer throws `ArgumentException` (`omm`) naming the keyword, a local time having
no reading in TDB, TT, TAI or GPS that the writer could give without a conversion of time scales. `CREATION_DATE` is UTC
(Table 3-1): `Utc` and `Unspecified` as given, `Local` converted, whatever `TIME_SYSTEM`. Before 11.0.0 a local time was
written as its clock reading under every time system. The library's own conversions (`Tle.ToOmm`) give dates of kind `Utc`.

### Factory Methods

| Method | Description |
|--------|-------------|
| `Omm.CreateForTle(...)` | Create an OMM from TLE-compatible data |
| `Omm.CreateMinimal(...)` | Create a minimal OMM with required fields only |

### Properties

| Property | Description |
|----------|-------------|
| `IsTleCompatible` | Whether this OMM can be converted to a TLE: it holds TLE parameters, its `MEAN_ELEMENT_THEORY` is SGP4, its `REF_FRAME` TEME and its `CENTER_NAME` the Earth (each read trimmed and in any letter case, so ` TEME ` and `sgp4` are TEME and SGP4). SGP4-XP and DSST are not compatible: the library runs the classic SGP4 (CSPICE `evsgp4_c`). Before 11.0.0 only the TLE parameters were checked (#679). It does not check the values: an `EPOCH` outside 1957 to 2056 or a `MEAN_MOTION` above 99.99999999 rev/day leaves it true, and `ToTle` refuses them (#880, decided by S. Guillet, 2026-12-05) |
| `ObjectName` | Satellite name |
| `ObjectId` | Full COSPAR international designator, `OBJECT_ID` (e.g., `1998-067A`) |

### Conversion & Validation

| Method | Description |
|--------|-------------|
| `ToTle()` | Convert to a `Tle` object (requires `IsTleCompatible`; an OMM with TLE parameters that is not SGP4, TEME and Earth throws `InvalidOperationException` naming each keyword at fault and its value, #679); `EPOCH` is read in `TIME_SYSTEM` (UTC, TAI, TDB, TT or GPS) and written as its UTC, another time system throws (#485); a `NORAD_CAT_ID`, `REV_AT_EPOCH` or `MEAN_MOTION` its TLE field cannot hold throws `InvalidOperationException` naming it (#729 for `MEAN_MOTION`, above 99.99999999 rev/day), and so does an `ECCENTRICITY` of 1 or more (#759: a mean motion defines an ellipse; before 11.0.0 it was written 0.9999999), and an `EPOCH` outside the years 1957 to 2056, which the two-digit year of the TLE epoch field holds, naming `EPOCH` and its value ([#880](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/880), decided by S. Guillet, 2026-12-05; before, the TLE was written a century off, 2060 read back as 1960); an `OBJECT_ID` whose designator a TLE cannot hold throws `InvalidOperationException` naming `OBJECT_ID` and its value, as the other keywords, after every other field ([#945](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/945), decided by S. Guillet, 2026-12-09; before 11.4.0, the `ArgumentException` of `Tle.Create` naming `cosparId`, a parameter `ToTle()` does not have): a YYYY-NNNP whose launch year lies outside 1957 to 2056 ([#917](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/917); before, 2057 to 2099 were written as 1957 to 1999), or a text that is neither YYYY-NNNP, a designator in TLE form nor one of the spellings YYYYNNNP, YY-NNNP and YYYY-NNN-P of the range ([#938](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/938), [below](#cospar-id-format); before, `2020-1A` was written as 2020-201A) |
| `ToMeanElements(observer?)` | The mean elements in SI units, mean `KeplerianElements` (R22 of [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), lot L7): about the centre `CENTER_NAME` names, by the rules of `Opm.ToStateVector` (a barycenter, the Sun, a planet or a moon; another name without an observer, or an observer that contradicts it, `ArgumentException`), in the frame of `REF_FRAME` (`ICRF` and `GCRF` as `Frame.ICRF`, `EME2000`, and `J2000`, the same frame in a message, turned to `Frame.ICRF`: the inclination, the node and the argument of pericenter those of the same orbit 23 mas away, [#1098](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1098), [#1104](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1104), `TEME` as `Frame.TEME`), at `GetEpoch()`; from `MEAN_MOTION` the mean motion kept as given and the semi-major axis ∛(GM/n²) of the observer's kernel GM (the `GM` keyword is not read), an `ECCENTRICITY` of 1 or more throwing `ArgumentOutOfRangeException` (`eccentricity`, #759: a mean motion defines an ellipse), from `SEMI_MAJOR_AXIS` that axis in m, an `ECCENTRICITY` more than 1e-6 above 1 throwing `ArgumentException` (`semiMajorAxis`, #738); an `ECCENTRICITY` in the near-parabolic band, within 1e-6 of 1 from `SEMI_MAJOR_AXIS` and within 1e-6 below 1 from `MEAN_MOTION`, `ArgumentException` (`eccentricity`, [#845](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/845)): there the library defines an orbit by its perigee radius and reads its mean anomaly as Barker's, which a mean motion and the mean anomaly of a theory do not give (before, from `MEAN_MOTION`, elements whose true anomaly read the mean anomaly as Barker's, 51.79° for 179.94° at M = 30° and e = 0.9999995, and whose `PerigeeRadius()` threw). It gives the elements of the factory of degrees and rev/day public before 11.0.0, now the internal `KeplerianElements.FromOMM`, bit for bit on the same values |
| `GetEpoch()` | `EPOCH` as a `Time` in its `TIME_SYSTEM` (UTC, TAI, TDB, TT or GPS); another time system, as UT1, which a message may hold, throws `InvalidOperationException`. `Epoch` keeps the `DateTime` of the message |
| `Validate()` | Validate and return `OmmValidationResult` |
| `IsValid()` | Quick validity check (returns `bool`) |

## Supporting Types

| Type | Description |
|------|-------------|
| `CcsdsReadOptions` | The checks of a read (`ValidateSchema`, `ValidateContent`, `ValidatePhysicalConstraints`, `ValidateTleRequirements`, `WarnOnMissingOptionalFields`) |
| `CcsdsWriteOptions` | The output of a write (`ValidateContent`, `Format`, `WrapInNdmContainer`, `Indent`) |

## COSPAR ID Format

OMM uses full COSPAR IDs such as `1998-067A`. TLE uses abbreviated IDs such as `98067A`. The conversion layer handles this automatically when calling `ToTle()`.

The two-digit year of a TLE designator holds the launch years 1957 to 2056: `Tle.ToOmm` reads 57 to 99 as 1957 to 1999 and 00 to 56 as 2000 to 2056, the pivot of SGP4's `getelm_c` (`FRSTYR` 1957) and the range of the TLE epoch ([#880](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/880)). `ToTle()` writes the designator of an `OBJECT_ID` YYYY-NNNP of those years only, and throws `InvalidOperationException` naming `OBJECT_ID` for another ([#945](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/945); the `ArgumentException` of `Tle.Create` naming `cosparId` before 11.4.0), which the TLE would read back as another century (2057 as 1957) or cannot hold (1956, 2100); `IsTleCompatible` does not check it. The validator takes the same range: an `OBJECT_ID` of another year gets its information message (with `WarnOnMissingOptionalFields`, on by default), "does not match standard international designator format (YYYY-NNNP: a launch year from 1957 to 2056, a three-digit launch number, a piece of one to three capital letters A-Z)", which fails no read ([#917](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/917), decided by S. Guillet, 2026-12-07; before, `ToTle()` wrote 2057 to 2099 as 1957 to 1999 and the validator took 1957 to 2100).

One syntax serves `ToTle()` and the validator ([#938](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/938), [#939](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/939)): an `OBJECT_ID` YYYY-NNNP is, once trimmed as `UNKNOWN` is, four ASCII digits of the launch year, a hyphen, three ASCII digits of the launch number and one to three capital letters A-Z of the piece, nothing else. `ToTle()` writes such a designator of the range as YYNNNP, a designator already in TLE form, YYNNN and one to three capital letters (`20001AB`, 2020-001AB), as it is, the spellings YYYYNNNP, YY-NNNP and YYYY-NNN-P of a launch year of the range (`1998067A`, `98-067A`, `1998-067-A`, same ASCII rule) as YYNNNP, as before (decided by S. Guillet, 2026-12-08), and refuses any other text with the same `InvalidOperationException` naming `OBJECT_ID`, the `OBJECT_ID` as written, trimmed, in its message, so that no `OBJECT_ID` is written as another designator; the validator takes as standard each YYYY-NNNP `ToTle()` writes, and gives its information message to every text `ToTle()` refuses (and to the TLE form and those spellings, which are not the CCSDS form). Before, `ToTle()` removed every hyphen and stripped the first two digits of a text of 7 characters or more beginning with a year of the range: `2020-1A` was written `20201A`, a TLE of 2020-201A, `1956-1A` `19561A` (2019-561A) and `2057-1A` `20571A` (2020-571A), and `20001AB` became `001AB`, refused; the validator took any letter for the piece (`1998-067a`, `1998-067é`) and a launch number with a sign or blanks (`1998-+67A`, `1998- 67A`), which `ToTle()` refuses, and reported a designator with surrounding blanks, which `ToTle()` now writes.

A TLE without an international designator (blank columns 10-17 of line 1, as 11801 and 88888 of Vallado's `SGP4-VER.TLE`) is carried through: `Tle.Create` takes a null or blank `cosparId` and writes eight blanks there, `Tle.ToOmm` writes `OBJECT_ID = UNKNOWN` (the element is mandatory in the ODM; CCSDS's value for an unknown designator, confirmed by S. Guillet, 2026-11-18), and `Omm.ToTle` reads `UNKNOWN`, trimmed and in any letter case, back as the blank columns ([#604](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/604), decided by S. Guillet, 2026-11-18). The fit of `OrbitalParameters.ToTle` writes a null or blank `cosparId` as the same blank columns. Before 11.0.0 `Create` threw `ArgumentException` (`cosparId`), `ToTle` "TLE conversion using Equinoctial elements failed" (`InvalidOperationException`), `ToOmm` "Object ID is required." (`objectId`), and `ToTle` wrote `UNKNOWN ` in the designator columns. An empty `OBJECT_ID` is still refused by the reader and `OmmMetadata`, as #708 decided (2026-11-16): the decision of #604 also reads an empty value as the blank columns, but no OMM holds one, and the reader keeps refusing it (closed by S. Guillet, 2026-11-29). `Omm.Validate()` takes `UNKNOWN`, trimmed and in any letter case, as that value and reports no information message for it ([#764](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/764); before, "OBJECT_ID 'UNKNOWN' does not match standard international designator format (YYYY-NNNP)." for every OMM of a blank designator, with `WarnOnMissingOptionalFields`, on by default).

## Example

```csharp
// Load and convert to TLE
var omm = Omm.Load("satellite.omm");

if (omm.IsTleCompatible)
{
    var tle = omm.ToTle();
    var state = tle.ToOsculating(new Time(2024, 6, 1, 12, 0, 0, TimeScale.TDB));
    Console.WriteLine($"Position: {state.Position}");
}

// Save back to XML
omm.Save("output.omm");
```

## See Also

- [TLE](tle.md)
- [OPM](opm.md)
- [CDM](cdm.md)
