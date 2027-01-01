# CCSDS OEM

!!! note
    The OEM types live in the `IO.Astrodynamics.Ccsds` namespace. Since 13.4.0.

The OEM (Orbit Ephemeris Message, CCSDS 502.0-B-3, section 5) is a trajectory in a table: the position and the velocity of one
object at each date, with a covariance when it is known. It is how an operator gives its planned trajectory, maneuvers
included, to a screening service. The library writes the trajectory of a propagated spacecraft in it, and reads one, in the text
form (KVN, `keyword = value`), which most services ask for, and in XML.

No operator nor screening service has received a message written by the library yet. Two other readers read them
([What was checked](#what-was-checked)).

## The trajectory of a spacecraft

```csharp
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

// Inputs: spacecraft (Spacecraft, propagated over the window), window (Window)
Oem oem = spacecraft.ToOem(window, TimeSpan.FromSeconds(60), new OemExportOptions
{
    Originator = "MyOpsCenter",
    ReferenceFrame = CcsdsReferenceFrame.EME2000
});

// The text form; without the option, Save writes the XML form
oem.Save("plan.oem", new CcsdsWriteOptions { Format = CcsdsFormat.Kvn });

// Either form is read, told by what the document holds
Oem read = Oem.Load("plan.oem");
StateVector state = read.GetStateVector(window.StartDate.AddMinutes(10));
```

`Spacecraft.ToOem(window, step, options?)` writes the solution of the last propagation:

- **The dates** are in UTC, to 100 ns: the start of the window, then every `step` in elapsed time, and its end. A leap second is a
  second of the table (`23:59:60`). Each state is that of its date as written.
- **The blocks.** A maneuver ends a block with the state before it, and the next block starts at the same date with the state
  after it, whatever the step. A reader interpolates inside one block only (CCSDS 502.0-B-3, 5.2.4.6), so it never smooths a
  burn. A state nearer the maneuver than a tenth of the step is left out, and a block of fewer than 8 states takes 16,
  evenly spaced. Maneuvers within 2 µs are one date. After a maneuver at the very end of the window there is no block.
- **The interpolation** announced is `HERMITE` of degree 7: the positions and the velocities of 4 states
  ([The step](#the-step)).
- **The frame** is `GCRF` about the Earth and `ICRF` about another body, the same axes under the name of their centre (before
  13.5.0 `ICRF` about every body), or the one of the options, `ICRF`, `GCRF`, `EME2000` or an ITRF, written as given. The states
  are turned to it: 23 mas for `EME2000`
  ([ICRF, GCRF and EME2000](frames.md#icrf-gcrf-and-eme2000)); an ITRF is the Earth's frame of the process
  ([The body-fixed frame of the Earth](frames.md#the-body-fixed-frame-of-the-earth)), with the velocities relative to the
  turning Earth. Another frame throws `ArgumentException`, and so do `GCRF` and an ITRF for a trajectory about another body
  than the Earth.
- **The covariance**, when the propagation has propagated it
  ([Covariance propagation](covariance-propagation.md)), is given for each state, in `RTN` on the inertial motion, the
  velocity terms without the rotation of the axes, as in a [CDM](cdm.md). Before a maneuver it is without the execution error of
  the maneuver, after it with it.
- **The object** is `Spacecraft.Name` and `Spacecraft.CosparId`, `UNKNOWN` without one.

The states given by `Spacecraft.AddPropagatedStates` are written too, one block for each of their windows, without a covariance.
A spacecraft that was not propagated throws `InvalidOperationException`, a window outside its trajectory
`ArgumentOutOfRangeException`.

### OemExportOptions

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Originator` | `string` | `"IO.Astrodynamics"` | The country or the operator that sends the message |
| `ReferenceFrame` | `CcsdsReferenceFrame?` | `null` | The frame of the states; `null` for `GCRF` about the Earth and `ICRF` about another body |
| `IncludeCovariance` | `bool` | `true` | Writes the covariance of each state when the propagation has it |
| `MillisecondDates` | `bool` | `false` | Whole milliseconds for every date, below (13.9.0) |

### The step

The reader finds the trajectory between two states by interpolation, so the step sets the error. The worst error at the middle of
two states, over a day with three burns, one of them on a state and two 130 s apart
(`tools/oem_reference/oem_measurements.txt`):

| Orbit, step | `HERMITE` 7, as announced | `LAGRANGE` 7 | Read by another tool |
|-------------|---------------------------|--------------|----------------|
| LEO (400 km), 30 or 60 s | 0.06 mm | 0.06 mm | 0.03 mm |
| LEO, 120 s | 0.09 mm | 34 mm | 0.03 mm |
| LEO, 180 s | 1.3 mm | 0.42 m | 0.16 mm |
| LEO, 300 s | 79 mm | 24 m | 0.18 m |
| GEO, 60 to 900 s | 0.02 mm | 0.25 mm | 0.01 mm |
| HEO (e = 0.74), 60 s | 0.06 mm | 3.2 mm | 0.03 mm |
| HEO, 120 s | 6.0 mm | 0.69 m | 0.03 mm |
| HEO, 300 s | 6.7 m | 2.6 km | 5.0 m |

The other tool, an independent reference, takes the velocities of 8 states. A step of 60 s keeps every orbit well below a millimetre. Seven days of it with a
covariance for each state are 7 MB in the text form (3 MB with gzip) and 21 MB in XML; without covariance, 1.5 MB of text.

## Reading a message

| Method | Description |
|--------|-------------|
| `Oem.Load(path, options?)` | The one OEM of a file, in either form, with the checks of `CcsdsReadOptions`: the schema, then the content, both by default |
| `Oem.LoadAll(path, options?)` | Every OEM of a file, in the order of the file |
| `Oem.Parse(text, options?)`, `Oem.ParseAll(text, options?)` | The same from a `string` or a `TextReader` |
| `Oem.TryLoad(path, out oem, options?)`, `Oem.TryParse(text, out oem, options?)` | The same without an exception for a document that is refused |

`OemParseException` tells what cannot be read, `OemValidationException` what breaks the schema or the rules of the standard; both
are a `CcsdsFormatException`. In the text form each names the line. The text form of the versions 1.0, 2.0 and 3.0 is read, with
the tolerances of [that of the CDM](cdm.md#the-text-form-kvn) for blanks, blank lines and lines of any length. A comment
goes to the part of the message that holds it, one between two states to the data of the block. The library
refuses an acceleration given by one or two of its three components, and a date that is not a date.

A message is an `Oem`: its `Header`, and its `Segments`, the blocks. Each `OemSegment` has its `Metadata`, and its `States` and
`Covariances` as the message gives them, in km and km/s. `ObjectName` and `ObjectId` are those of the one object.

### A state at any date

`Oem.GetStateVector(epoch, observer?)` gives the state in SI units, interpolated as the message says inside the block that holds
the date:

- `INTERPOLATION` is `LINEAR`, `LAGRANGE` or `HERMITE` ([OemInterpolation](enumerations.md#oeminterpolation)), any letter case, with
  its `INTERPOLATION_DEGREE`, 27 at most. Without them, `HERMITE` of degree 7, which every OEM allows, having velocities.
  Another name throws `InvalidOperationException`.
- A block with fewer states than the degree wants gives them all.
- At the date of a maneuver, which ends a block and starts the next one, it is the state after the maneuver.
- Outside the useable span of every block (`USEABLE_START_TIME` to `USEABLE_STOP_TIME`, or `START_TIME` to `STOP_TIME`), it throws
  `ArgumentOutOfRangeException` with the spans. Nothing is extrapolated, nor joined between two blocks.

The state is in the frame of the block, in the ICRF for `EME2000` and for `J2000`, the same frame in a message ([#1104](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1104); see [The two
meanings of J2000](frames.md#the-two-meanings-of-j2000)). Its centre is the one `CENTER_NAME` names; a caller of many
reads gives `observer`, so that it is not built each time.

`OemSegment.ToStateVectors(observer?)` gives the states of the table themselves, each with the covariance of its date, turned
from its `COV_REF_FRAME` as for [an OPM](opm.md#the-covariance). No covariance is interpolated: one at the date of no
state is in `OemSegment.Covariances` only.

```csharp
// Inputs: read (Oem)
foreach (OemSegment block in read.Segments)
{
    Console.WriteLine($"{block.Metadata.StartTime:O} to {block.Metadata.StopTime:O}, {block.States.Count} states");
    foreach (StateVector tabulated in block.ToStateVectors())
    {
        Console.WriteLine($"{tabulated.Epoch}: {tabulated.Position} m, covariance {(tabulated.Covariance == null ? "absent" : "given")}");
    }
}
```

### Content validation

`Validate()` returns the issues, `IsValid()` whether none is an error, and the reads and the writes make the same checks unless
`ValidateContent` is false.

| Severity | Checked |
|----------|---------|
| Error | More than one `OBJECT_ID` (5.1.3) or `TIME_SYSTEM` (5.2.4.5); states that are not in increasing order of date; a span that ends before it begins; a negative variance |
| Warning | Useable spans that overlap (5.2.4.4); states or covariances outside the time span; states that do not cover the useable span; fewer states than the degree wants (5.2.4.7); covariances out of order (5.2.5.7); an interpolation without its degree; a name of frame, time system or interpolation that is not known; `J2000` as `REF_FRAME`, read as `EME2000` |

## Writing a message

`ToKvn(options?)` gives the text form and `ToXml(options?)` the XML one. `Save(path, options?)` and `Save(stream, options?)`
write the form of `CcsdsWriteOptions.Format`, XML by default. The version written is 3.0. The text form keeps to the rules of the
standard, as [that of the CDM](cdm.md#the-text-form-kvn): printable ASCII, 254 characters in a line and 16 digits in a number at most,
which rounds a position by nanometres; the XML form keeps every bit.

### The decimals and the dates

Two choices, off by default, give the form that [space-track.org](space-track.md#the-trajectory) asks for (13.9.0):

- `OemExportOptions.MillisecondDates` of `ToOem`: every date is a whole millisecond, and each state is computed at the date
  written. The window starts at the first whole millisecond inside it and ends at the last one. A maneuver between two milliseconds
  ends a block at the one before it, and the next block starts at the one after it.
- `CcsdsWriteOptions.NumberFormat` = `CcsdsNumberFormat.FixedDecimals` of `ToKvn`, `ToXml` and `Save`: positions in km with 9 decimals and velocities in km/s
  with 12, without exponent, covariances with 8 significant digits, dates that are whole milliseconds with 3 decimals. It moves a position by 0.8 µm at
  most, a velocity by 0.8 nm/s and a covariance by 4.4e-8 of its value (measured on a LEO).

A message is also built by hand, from a `CcsdsHeader` and its blocks (two states here, to be short: a real table has more):

```csharp
using IO.Astrodynamics.Ccsds;

var start = new DateTime(2026, 3, 1, 12, 0, 0);
var metadata = new OemMetadata("SAT", "2024-001A", "EARTH", "GCRF", "UTC", start, start.AddSeconds(60),
    interpolation: "HERMITE", interpolationDegree: 3);
OemStateVector[] states =
[
    new(start, 6778.0, 0.0, 0.0, 0.0, 7.668636, 0.0),
    new(start.AddSeconds(60), 6762.388653, 459.764832, 0.0, -0.520178, 7.650973, 0.0)
];
var built = new Oem(CcsdsHeader.Create("MyOpsCenter"), [new OemSegment(metadata, states)]);
string text = built.ToKvn();
```

## What was checked

- **Another independent reference tool** reads 23 messages of a LEO, a GEO and an HEO written by `ToOem`, in `ICRF`, `EME2000` and `ITRF`, in both forms:
  the same states and covariances from each form, two blocks sharing the date of their burn, and between two states the errors of
  the table above against the propagation. It turns the messages in `EME2000` to its own ICRF within 0.04 mm.
- **ccsds-ndm 3.1.1** reads the same files, with every state.
- **The interpolation** is compared with exact polynomials in rational arithmetic, the three methods at several degrees.
- The scripts are in `tools/oem_reference`.
- The seven `oem` cases of the conformance suite, two of them against a trajectory of GMAT R2026a, are in
  [The Trajectory Message (OEM)](../guides/validation.md#the-trajectory-message-oem).

What is not known: whether a given service accepts several blocks, and a date given twice, before and after a burn, as the
standard allows. Send it a message with a maneuver first.

## See Also

- [CDM](cdm.md)
- [OPM](opm.md)
- [Space-Track](space-track.md)
- [Spacecraft](spacecraft.md)
- [Frames](frames.md)
- [Covariance propagation](covariance-propagation.md)
