# Command-Line Tool

`astro` is the command-line tool of IO.Astrodynamics: ephemerides, orientations, window searches, conversions of orbits,
frames and times, and propagations, from SPICE kernels. It ships as a .NET global tool:

```bash
dotnet tool install -g IO.Astrodynamics.CLI
astro --help
```

Its grammar is one for every command (R29 of [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668),
11.0.0): the objects of a command are its positional arguments, everything else is an option.

```bash
astro ephemeris MOON EARTH -K kernels --begin 2024-01-01T00:00:00Z --end 2024-01-02T00:00:00Z --step 12h --aberration LT+S
astro ephemeris -1000 EARTH -K kernels -K out/MissionSat_ScenarioSat --begin 0 --end 3600 --step 60s --format csv
astro propagate Sat -K kernels --output out --naif-id -1000 --from keplerian --orbit "6800km 0.001 51.6deg 0 0 0" --center EARTH --epoch 0 --frame ICRF --begin 0 --end 86400 --drag
```

## Options

The options of a command are those its help lists, read from the command itself
([#1034](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1034)). A flag (`--verbose`, `--drag`,
`--srp`, `--help`, the aliases of `time-converter`) takes no value; every other option takes the next argument, or
the value after `=` (`--begin=0`), and one given last without its value is an input error (`Error: --format requires a
value.`). The short flags of `time-converter` can be bundled behind one minus sign (`-tj`). An option the command does
not take, a misspelled flag included, is an input error, exit code 2, that names it as typed, with the options of the
command it is near (an edit distance of 2 or less, or the one option it begins) and the help to read:

```text
$ astro ephemeris 399 10 -K kernels --begn 2024-01-01T00:00:00Z --end 2024-01-01T00:01:00Z --step 60s
Error: Unknown option '--begn' for ephemeris; did you mean '--begin'? See 'astro ephemeris --help'.
```

A line of options and their values alone names no command: it is read against the options of the tool itself, `--help`
and `--version`, so `astro --begn 2024-01-01` gives `Error: Unknown option '--begn'. See 'astro --help'.` In 13.0.0 and
before, such an option was reported joined to its value (`Unknown option 'begn=2024-01-01T00:00:00Z'`), and a misspelled
flag took the next argument as its value, or, given last, was said to require one.

Each option that takes a value is given once
([#1033](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1033)): given twice or more, in its
long form or its `=value` form, even with equal values, it is an input error, exit code 2, that names it and its values
in the order given, `twice` or `3 times`:

```text
$ astro orbital-parameters-converter -K kernels --from keplerian --orbit "6800km 0.001 51.6deg 0 0 0" --center EARTH --center MOON --epoch 0 --frame ICRF --as state
Error: --center is given twice (EARTH, MOON): give it once.
```

The options whose value ends with `...` in the help are repeatable: `-K` (`--kernels`), `--orbit` (the two lines of a
TLE) and `--body`. A flag given again changes nothing and is accepted (`--verbose --verbose`, `-t -t`), unless one of
its occurrences gives a value (`--to-utc=false`, which the tool reads, the last winning): it is then a value given more
than once, a bare occurrence read as `true` (`Error: --to-utc is given twice (true, false): give it once.`). The aliases of
`time-converter` are options of their own: `--to utc --to tai` is an option given twice, and `--to utc -t` keeps its
message, `Error: Two scales are asked for: utc and tdb. Give one.` A bundle of short flags that holds `-h` (`-th`) is the
help, as `-h` alone. A command the tool does not know is reported with its similar commands, whatever options follow it.
In 13.0.0 and before, the last value of an option given twice was taken silently (`--center EARTH --center MOON` converted
about the Moon), `-th` was refused (`Error: -th requires a value.`), and an unknown command followed by an option given
last without its value (`astro ephemris 399 10 --begn`) was reported as `Error: --begn requires a value.`

## Kernels

`-K` (`--kernels`) gives a kernel file, a meta-kernel or a directory of kernels; it is repeatable, and the paths of the
environment variable `ASTRO_KERNELS`, separated by the path separator of the platform (`:`, `;` on Windows), are loaded
first, then those of `-K` in order. A command that reads the kernels without any, or with a path that does not exist,
or a file SPICE refuses, ends with exit code 3. `time-converter` reads no kernel.

## Earth orientation parameters

`--eop <file>` gives an IERS `finals2000A` file (`finals2000A.all`, `.data` or `.daily`) to the commands that read the
Earth's body-fixed frame: `celestial-body-info`, `sub-point`, `orientation` and `propagate`
([#994](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/994)). The file of the environment
variable `ASTRO_EOP` is the default, a blank value none, and `--eop` wins over it. With a file, the Earth's frame is the
ITRS of its parameters (`Configuration.SetEarthOrientationParameters`, see
[Frames](frames.md#the-body-fixed-frame-of-the-earth)) instead of SPICE's `ITRF93`: `celestial-body-info 399` prints
`fixed_frame` `ITRS`, `sub-point` on the Earth gives ITRS coordinates, `orientation 399` the rotation to the ITRS, and
`propagate` about the Earth runs its geopotential and its drag in the ITRS. A missing file, or one not of that format, is
an input error naming `--eop` or `ASTRO_EOP` and the file, exit code 2, checked before the kernels are loaded; an epoch
outside the file throws where the Earth's orientation is read. Without the option and the variable every output is the
same as before, byte for byte.

A frame named on the command line keeps its meaning: `--frame ITRF93` stays SPICE's `ITRF93` with `--eop` (so
`orientation 399 --frame ITRF93 --eop f` is the rotation between ITRF93 and the ITRS, a few 1e-8 rad, no longer the
identity), and `--frame ITRS` stays refused, since a name carries no parameters. `geometry-finder`, `ephemeris`,
`angular-separation`, `frame-converter` and `orbital-parameters-converter` take no `--eop`: they hand SPICE its frames by
name, and their sites are those of the kernels.

## Objects, values, epochs and steps

- **Objects.** A NAIF identifier (`399`, `-1000`, a negative number given bare) or a name SPICE knows, built in or given
  by the loaded kernels (`EARTH`, `Moon`, `DSS-13`, `SOLAR SYSTEM BARYCENTER`), read by `SpiceApi.TryGetNaifId`
  (`bodn2c_c`, choice 12 of #668). An identifier is not checked. The spacecraft a propagation wrote is named by its
  frame kernel (`NAIF_BODY_NAME`), so `astro ephemeris Sat EARTH -K kernels -K out` reads it by name as by its identifier
  ([Propagation](#propagation)).
  The objects of `ephemeris` and `angular-separation` are built as `SpiceApi.ReadEphemeris` by identifiers builds its
  observer: a site of a body SPICE names, NOTO and NEW NORCIA read by their identifier, a barycentre (`3`,
  `EARTH BARYCENTER`, `0`), a Lagrange point (391 to 395) or a body (`CelestialItem.Create`), a spacecraft from its
  kernels for a negative identifier; the object of `sub-point` likewise, but a site, which has no sub-observer point
  ([#842](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/842): a barycentre exited with
  code 2 before). A Lagrange point is read at the epochs asked, whatever its SPK covers at J2000 TDB, and an epoch its
  SPK does not cover gives SPICE's error naming that epoch, exit code 1
  ([#862](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/862): before, its construction read
  J2000 and failed there). The arguments
  that need a celestial body, the body of `celestial-body-info`, `orientation` and `sub-point`, `--body` and
  `--center`, refuse a barycentre, a Lagrange point, and NOTO or NEW NORCIA when no loaded
  kernel gives them a frame, with exit code 2 and a message that names the argument and what was given.
  Every one of those arguments and the objects of `ephemeris`, `angular-separation` and `sub-point` refuse an
  identifier of 1000000000 and above, a star of the library (1000000000 plus its catalog number), given or named by a
  loaded kernel, with exit code 2 and a message that names the argument and what was given and says that it is a star's
  identifier, which the command does not take
  ([#937](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/937): in 11.3.0 the library's error,
  exit code 1 for one a loaded kernel names). The window searches build no body from their objects and pass it to the
  searches of `SpiceApi` as any identifier: SPICE's error for an object it has no ephemeris of, exit code 1, with the
sentences of [a state the kernels do not cover](#a-state-the-kernels-do-not-cover). An object
  whose ellipsoid a search reads by its identifier, the target of `find-windows-from-illumination-constraint` and the
  target or front body of `find-windows-from-occultation-constraint` given `--target-shape ellipsoid` or
  `--front-shape ellipsoid`, is checked first: one that is not a celestial body (a spacecraft, an instrument, a star of
  the library), that SPICE does not name or that has no radii in the loaded kernels (`BODYnnn_RADII`: a barycentre),
  and an illumination target without a GM (`BODYnnn_GM`, which the native search reads), is refused with exit code 2 and a message under `target` or `front` that
  names what was given and why ([#942](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/942): before, the library's error naming `frontBodyId` or `targetId`, or the
  native "CelestialItem id999999999 can't be read:", exit code 1). A `--center` the library refuses (an identifier SPICE
  does not name) is reported under `--center` ([#943](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/943): under `--orbit` before).
  An orbit needs the GM of its centre: `orbital-parameters-converter` refuses a `--center` whose GM is not finite and
  above 0 (a body read from kernels that hold no `BODYnnn_GM`, as Elara, 507, with `gm_de440.tpc`), and `ephemeris
  --as keplerian` or `--as equinoctial` an observer of none (a Lagrange point, a site, such a body), with exit code 2
  and a message under `--center` or `--as` that names it and its `BODYnnn_GM`; `ephemeris --as state` needs no GM and
  writes the states ([#863](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/863), decided
  by S. Guillet, 2026-12-05: before, the converter wrote Keplerian elements about Elara as a state of zero velocity
  with exit code 0, and the elements relative to a Lagrange point ended with the library's error, exit code 1).
  Elements asked in a rotating frame (`--target-frame ITRF93 --as keplerian`, `ephemeris --frame ITRF93 --as keplerian`)
  are those of the orbit in ICRF, and their row says so (`GCRF`), since no conic describes the motion on axes that turn
  ([#1131](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1131): before 13.10.0, elements of the velocity relative to the Earth).
- **Values.** A number in invariant culture, a dot as decimal separator and no thousands separator, finite, in SI units and
  radians, or followed by a unit of its dimension: `km` for a length, `km/s` for a speed, `deg` for an angle
  (`400000km`, `7.5km/s`, `51.6deg`); `m`, `m/s`, `rad`, `kg` and `m2` are read too. A bare number is in metres, metres
  per second and radians: the orbit `--orbit "7000 0 98 0 0 0"` is a semi-major axis of 7 km and an inclination of 98 rad,
  and `--orbit "6800km 0.001 51.6deg 0 0 0"` the low Earth orbit it may have meant (the help of `--orbit` says so since
  [#1032](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1032); `propagate` refuses an
  initial position inside its centre, [Propagation](#propagation)).
- **Steps.** `[d.]hh:mm:ss[.f]`, or a number and `s`, `min`, `h` or `d` (`60s`, `1.5min`, `12h`, `1d`), above zero. A bare
  number has no unit, and is refused: it was a number of days before 11.0.0.
- **Epochs.** An ISO 8601 date or a day of year with an optional time, then `Z`, an offset or a scale tag
  (`2024-01-01T21:00:00Z`, `2024-001T21:00:00 UTC`), seconds from J2000 with an optional tag, TDB without one, SPICE's
  ephemeris time (`144521.0 UTC`, `0`), or a Julian date then a tag (`2460310.5 JD UTC`); the tags are UTC, TT, TDT,
  TDB, TAI and GPS (the grammar of `Time.Parse`, [time and windows](time-and-windows.md)). A date, a day of year or a
  Julian date that names no scale, without `Z`, an offset or a tag, is refused by every option that takes an epoch
  (`--begin`, `--end`, `--epoch`, `--target-epoch`) and by the epoch of `time-converter`, with exit code 2 and a message
  that names the option and gives both readings (the `Z` form alone for a second 60, which only UTC holds):

  ```text
  $ astro time-converter 2024-01-01 --to utc
  Error: epoch: '2024-01-01' names no time scale: add Z for UTC (2024-01-01T00:00:00Z) or a tag (2024-01-01T00:00:00 TDB).
  $ astro ephemeris 399 10 -K kernels --begin "2460310.5 JD" --end "2460310.6 JD UTC" --step 60s
  Error: --begin: '2460310.5 JD' names no time scale: add a tag, UTC (2460310.5 JD UTC) or TDB (2460310.5 JD TDB).
  ```

  ([#1040](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1040), decided by S. Guillet,
  2026-12-20: in 13.0.0 and before, such an epoch was read as TDB, 69.18 s from the UTC instant a calendar date usually
  means, with exit code 0 and no notice; append `Z` for UTC or the tag of its scale, `TDB` for the reading of before).
  A UTC leap second, `2016-12-31T23:59:60.5Z`, is its instant
  (2017-01-01T00:00:36.5 TAI); `time-converter --to utc` writes such an instant `2016-12-31T23:59:60.5000000Z` in ISO,
  and a UTC Julian date, UTC seconds and a local time, which cannot state it, end with exit code 2 in text and are
  `null` in csv and json ([Time conversion](#time-conversion))
  ([#616](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/616),
  [the leap-second label rule](time-and-windows.md#a-utc-label-inside-a-leap-second); before, the epoch was refused and
  an instant of a leap second given in another scale was written the second before).
- **Frames.** ICRF, GCRF and J2000, in any case, are the same axes, those of the ICRF, written `GCRF` about the Earth and `ICRF` about another centre
  ([#1105](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1105); `J2000`, or the name given, before 14.0.0); any other name is a frame of the library (TEME, CIRS, TIRS) or of the loaded kernels, checked once they are loaded.
- **Enumerations.** The aberration, the relation, the coordinate system and coordinate, the shapes, the occultation and the
  illumination angle are read by their SPICE name (`LT+S`, `<=`, `RA/DEC`, `RIGHT ASCENSION`) or their member name
  (`LtS`, `LessThanOrEqual`, `RaDec`, `RightAscension`), in any case.

### The datum of geodetic coordinates

`sub-point --as planetodetic` and the `--site` of `find-windows-from-illumination-constraint` take `--datum`
([#995](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/995)); `body` and `shape` are not
synonyms:

| `--datum` | The ellipsoid of the coordinates |
|---|---|
| `body` (default) | The body's geodetic datum, `CelestialBody.GeodeticDatum`: WGS84 for the Earth, the body's radii for every other body |
| `shape` | The body's radii (`BODYnnn_RADII`, `ReferenceEllipsoid.Of(body)`): the `pck00011` ellipsoid for the Earth, 0.400 to 0.414 m inside WGS84, the results of 12.x and before |
| `wgs84`, `grs80` | WGS84 or GRS80, whatever the body |

See [The datum of the coordinates](sites.md#the-datum-of-the-coordinates).

## Output

Every command writes its data in three formats, chosen by `--format`, from one list of fields per kind of data, so that
the three name the same fields in the same order and give the same values
([#1036](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1036),
[#1039](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1039),
[#1037](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1037),
[#1041](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1041), decided by S. Guillet,
2026-12-20):

- `text`, the default, for a reader: one line per row or record, each field `Label (unit) : value`, the fields
  separated by two spaces. `celestial-body-info` writes the library's table of its body, the window searches one
  line `From <start> to <end> - Length <length>` per window, as before, `propagate` one line per field
  ([Propagation](#propagation)) and `time-converter` the epoch in the form of `--as` ([Time conversion](#time-conversion)).
- `csv`, for a spreadsheet: a header of field names, each with the suffix of its unit, then one line per row, or one
  line for a record. A field that holds a comma, a quote or a line break is quoted.
- `json`, for a program: an array of rows, one compact object per line, `[]` when there is none, or one indented object
  for a record. No envelope wraps them.

| Command | Writes | Fields |
|---|---|---|
| `ephemeris` (`--as state`) | rows | `epoch`, `frame`, `x_m`, `y_m`, `z_m`, `vx_m_s`, `vy_m_s`, `vz_m_s` |
| `ephemeris --as keplerian` | rows | `epoch`, `frame`, `a_m`, `e`, `i_rad`, `raan_rad`, `aop_rad`, `m_rad` |
| `ephemeris --as equinoctial` | rows | `epoch`, `frame`, `p_m`, `f`, `g`, `h`, `k`, `l0_rad` |
| `orientation` | rows | `epoch`, `frame`, `qw`, `qx`, `qy`, `qz`, `wx_rad_s`, `wy_rad_s`, `wz_rad_s` |
| the window searches | rows | `start`, `end`, `length_s` |
| `sub-point` | a record | `longitude_rad`, `latitude_rad`, `radius_m`; with `--as planetodetic` `longitude_rad`, `latitude_rad`, `altitude_m`, `datum`; with `--as cartesian` `x_m`, `y_m`, `z_m` |
| `angular-separation` | a record | `angle_rad` |
| `frame-converter` | a record | the fields of `orientation` |
| `orbital-parameters-converter` | a record | the fields of `ephemeris` for its `--as` |
| `celestial-body-info` | a record | `naif_id`, `name`, `type`, `mass_kg`, `gm_m3_s2`, `fixed_frame`, `equatorial_radius_m`, `polar_radius_m`, `flattening`, `j2`, `j3`, `j4` |
| `propagate` | a record | `naif_id`, `name`, `frame`, `begin`, `end`, `step_s`, `output`, `export_directory`, `spk`, `ck`, `frame_kernel`, `clock_kernel`, `cosmographia_catalog` |
| `time-converter` | a record | `scale`, `iso`, `jd`, `seconds_from_j2000` |

The suffix of a field name is its SI unit, and the text writes the same unit in parentheses after its label:

| Suffix | Text | Unit |
|---|---|---|
| `_m` | `(m)` | metre |
| `_m_s` | `(m/s)` | metre per second |
| `_rad` | `(rad)` | radian |
| `_rad_s` | `(rad/s)` | radian per second |
| `_s` | `(s)` | second |
| `_kg` | `(kg)` | kilogram |
| `_m3_s2` | `(m^3/s^2)` | cubic metre per second squared |
| none | none | a number without dimension (`e`, `f`, `qw`, `flattening`), an integer (`naif_id`), a Julian date in days (`jd`) and seconds of its scale (`seconds_from_j2000`), or text (`epoch`, `frame`, `name`, `datum`, a path) |

The type of `celestial-body-info` is one of `planet`, `moon`, `asteroid`, `barycenter`, `star`, `lagrange_point`,
`site` and `unknown`, the words of the `Type` of its text
([#1038](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1038)). Every real is written in its
shortest round-trip form in invariant culture, the same text in the three formats, read back bit for bit; an epoch is
its label and its scale (`2024-01-01T00:00:00.0000000Z`, `2024-01-01T00:01:09.1839061 TDB`). A value that is not a
number (the J2 to J4 of a body without them, NaN in text) is `null` in json and an empty field in csv; so is an
infinity, which only the semi-major axis of a set at an eccentricity of 1 exactly can reach, and so is a form of
`time-converter` that cannot state its instant. The same states in the three formats:

```text
$ astro ephemeris MOON EARTH -K kernels --begin 2024-01-01T00:00:00Z --end 2024-01-01T12:00:00Z --step 12h
Epoch : 2024-01-01T00:00:00.0000000Z  Frame : GCRF  X (m) : -367980874.24400723  Y (m) : 142721023.2863649  Z (m) : 89314421.81696178  Vx (m/s) : -409.61211572568277  Vy (m/s) : -779.8565504567598  Vz (m/s) : -402.71628632289537
Epoch : 2024-01-01T12:00:00.0000000Z  Frame : GCRF  X (m) : -383545231.476971  Y (m) : 108302982.67161898  Z (m) : 71449968.32531716  Vx (m/s) : -310.29803617182347  Vy (m/s) : -812.0702726792581  Vz (m/s) : -423.559279295021
$ astro ephemeris MOON EARTH -K kernels --begin 2024-01-01T00:00:00Z --end 2024-01-01T12:00:00Z --step 12h --format csv
epoch,frame,x_m,y_m,z_m,vx_m_s,vy_m_s,vz_m_s
2024-01-01T00:00:00.0000000Z,GCRF,-367980874.24400723,142721023.2863649,89314421.81696178,-409.61211572568277,-779.8565504567598,-402.71628632289537
2024-01-01T12:00:00.0000000Z,GCRF,-383545231.476971,108302982.67161898,71449968.32531716,-310.29803617182347,-812.0702726792581,-423.559279295021
$ astro ephemeris MOON EARTH -K kernels --begin 2024-01-01T00:00:00Z --end 2024-01-01T12:00:00Z --step 12h --format json
[
{"epoch":"2024-01-01T00:00:00.0000000Z","frame":"GCRF","x_m":-367980874.24400723,"y_m":142721023.2863649,"z_m":89314421.81696178,"vx_m_s":-409.61211572568277,"vy_m_s":-779.8565504567598,"vz_m_s":-402.71628632289537},
{"epoch":"2024-01-01T12:00:00.0000000Z","frame":"GCRF","x_m":-383545231.476971,"y_m":108302982.67161898,"z_m":71449968.32531716,"vx_m_s":-310.29803617182347,"vy_m_s":-812.0702726792581,"vz_m_s":-423.559279295021}
]
```

and a record:

```text
$ astro sub-point MOON EARTH -K kernels --epoch 2023-01-01T00:00:00Z --as planetodetic
Longitude (rad) : -1.1994983015378506  Latitude (rad) : 0.21039826364982958  Altitude (m) : 383170336.738278  Datum : WGS84
$ astro sub-point MOON EARTH -K kernels --epoch 2023-01-01T00:00:00Z --as planetodetic --format json
{
  "longitude_rad": -1.1994983015378506,
  "latitude_rad": 0.21039826364982958,
  "altitude_m": 383170336.738278,
  "datum": "WGS84"
}
```

A window search that finds no window succeeds, exit code 0, and says so: one line in text that names the window
searched, in the scale of the epochs written, the header alone in csv, `[]` in json
([#1035](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1035), decided by S. Guillet,
2026-12-20; up to 13.0.0, an empty output in text):

```text
$ astro find-windows-from-distance-constraint EARTH MOON -K kernels --relation ">" --value 500000km --begin "2024-03-01T00:00:00 TDB" --end "2024-03-21T00:00:00 TDB" --step 1d
No window found from 2024-03-01T00:00:00.0000000 TDB to 2024-03-21T00:00:00.0000000 TDB.
```

The exit code says whether the output is whole: 0, it is; any other code, it is not. A command that fails before it
writes, and every failed record or search, leaves the standard output empty in every format; a row command that fails
inside its window (`ephemeris` or `orientation` at an epoch the kernels do not cover) keeps the rows written before the
error, the csv header with them, and leaves the json array without its closing bracket, so that no json reader takes it
for the whole result. The error is the same line on the standard error in every format.

The epochs written are in the scale of the input epoch, that of `--begin` for a window (UTC labels for a `Z` input);
`--time-scale tdb|tt|tai|utc|gps` writes another. A label converted to another scale is the nearest tick of its instant,
which can sit one tick off it.

The standard output holds the data only. Each error is one line on the standard error, `Error: ` and its message;
`--verbose` adds its trace. A warning is one line on the standard error, `Warning: ` and its message, which does not
change the exit code: the run goes on, and ends with exit code 0, or with the exit code of an error after it.
`propagate` writes one for an initial orbit whose periapsis is below the surface of its centre ([Propagation](#propagation)).
On Linux and macOS a standard output that is a pipe is written in blocks of 64 KB and when
the command ends, rather than line by line, so that a reader that closes it is seen
([#1043](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1043)); a terminal and a file are
written as before. Every command whose standard output its reader closed before the end of the output (`| head` of an
output above 64 KB, a window search, the help and the version included) stops silently with exit code 141, 128 + SIGPIPE,
the status of any Unix producer whose reader stops early (`yes | head`), and writes nothing on the standard error, with
`--verbose` too: the reader chose to stop, the command did not fail (decided by S. Guillet, 2026-12-20; up to 13.0.0 it
ended with exit code 0). An output that fits in the pipe's buffer may end either way, as the reader closes it before or
after the last write, and a command that failed before its reader closed the output keeps its exit code and its message.
A script under `set -o pipefail` that pipes a command into `head` reads 141, as it does from any such producer:

```text
$ set -o pipefail
$ astro ephemeris MOON EARTH -K kernels --begin 2023-01-01T00:00:00Z --end 2023-04-01T00:00:00Z --step 1s --max-rows none | head -1; echo ${PIPESTATUS[@]}
Epoch : 2023-01-01T00:00:00.0000000Z  Frame : GCRF  X (m) : 325449696.89234143  Y (m) : 198317209.3940485  Z (m) : 80622994.08611174  Vx (m/s) : -504.8831504349658  Vy (m/s) : 759.5508922135637  Vz (m/s) : 424.9487978245566
141 0
```

| Exit code | Meaning |
|---|---|
| 0 | Success, and the help and the version |
| 1 | An error of the library or of SPICE: a read outside the coverage of the kernels, a search SPICE cannot run |
| 2 | An argument the command cannot read: an unknown command, option, object, frame, value or unit, a missing argument, two options that exclude each other, an option that takes one value given twice |
| 3 | The kernels: none given, a path that does not exist, a file SPICE refuses |
| 141 | A standard output its reader closed (a broken pipe), on Linux and macOS, nothing on the standard error |

### The rows of ephemeris and orientation

`ephemeris` and `orientation` write one row per step of their window, at the epochs `start + i·step` in the calendar of
the scale of `--begin`, up to `--end` (the points of `Window.Sample`). Before any kernel is read they count those rows
from the window and the step, and refuse more than `--max-rows`, 1000000 by default, with exit code 2 and a message under
`--step` that names the count, the window, the step and the option
([#1043](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1043), decided by S. Guillet,
2026-12-20):

```text
$ astro ephemeris MOON EARTH -K kernels --begin 2024-01-01T00:00:00Z --end 2025-01-01T00:00:00Z --step 1s --format csv
Error: --step: 31622401 rows from 2024-01-01T00:00:00.0000000Z to 2025-01-01T00:00:00.0000000Z at 1 s, above the limit of 1000000: give a larger step or --max-rows <n> or --max-rows none.
```

The message is under `--step`, since a step in the wrong unit (`1s` for `1d`) is the mistake the limit stops: up to
13.0.0 that run read its 31622401 states into memory, about 0.7 KB each, before it wrote the first row. `--max-rows <n>`
sets another limit, a positive integer, and `--max-rows none` removes it; 0, a negative number or any other text is an
input error naming `--max-rows`, exit code 2. One million rows is about 150 MB of the csv of `ephemeris`: a day at
0.1 s, a year at 1 min, a century at 1 h. The window searches write windows, not one row per step, and take no `--max-rows`.

The rows are written as they are read, 10000 at a time, in every format, the json array included, so the memory stays
bounded whatever the window. A read that fails ends the command with exit code 1 after the rows read before it, which are
written, the csv header and the opening bracket of the json array with them, the array left unterminated after the line
break of its last row, so that the error starts its own line where the two streams are shown together
([Output](#output); up to 13.0.0, none was); one that fails at the first epoch writes nothing, as before.
A reader that closes the standard output (`| head`) ends the command within 10000 rows, on Linux and macOS, silently
with exit code 141 ([Output](#output); up to 13.0.0 the command read and dropped every row after it, exit code 0).

### A state the kernels do not cover

A state the loaded SPKs do not cover (SPICE's `SPICE(SPKINSUFFDATA)`) ends the command with exit code 1 and SPICE's
message first, unchanged, then one sentence that labels its epoch, which SPICE writes in TDB whatever the scale of the
input (about 69.18 s after a UTC label in 2024): `The epoch of SPICE's message is TDB (ephemeris time).` A generic
planetary SPK such as `de440s.bsp` holds the barycentre of each planetary system but not the planet itself (Mars, 499,
or Jupiter, 599); for a planet (NAIF identifier k99, k from 1 to 9) of the pair SPICE's message names, which the
command was given and SPICE cannot read relative to the barycentre of its system (k), the tool reads the same pair with
that barycentre in place of the planet at the first epoch of the command (geometric, in ICRF) and, when SPICE reads it,
adds one sentence per planet ([#1044](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1044),
decided by S. Guillet, 2026-12-20):

```text
$ astro ephemeris MARS EARTH -K kernels --begin 2024-01-01T00:00:00Z --end 2024-01-01T01:00:00Z --step 1h
Error: Insufficient ephemeris data has been loaded to compute the state of 499 (MARS) relative to 399 (EARTH) at the ephemeris epoch 2024 JAN 01 00:01:09.183. The epoch of SPICE's message is TDB (ephemeris time). The loaded kernels cover MARS BARYCENTER (4): give 4 for the barycentre of the system, or load a satellite SPK of MARS for 499.
```

The planet may be the target, the observer or a third object of the command, and the pair SPICE names may hold the
solar system barycentre (a light-time correction reads the target from it). The hint is given for the objects of
`ephemeris`, `angular-separation`, the object of `sub-point` and the objects of the window searches, but not for an
argument that takes a celestial body, which a barycentre cannot replace: the body of `sub-point`, the target of
`find-windows-from-illumination-constraint`, and a target or front body given as an ellipsoid. No hint is given when
the barycentre is not covered either (an epoch past the SPK), when the pair would be a barycentre relative to itself,
or for an object that is not a planet. The library's `SpiceException` keeps SPICE's message as SPICE wrote it; the
sentences are the tool's.

## Propagation

`propagate` runs the library's propagation with its defaults (choice 12 of #668): RK7(8) at 1e-9, the SPK and the CK
it writes over the window every `--step`, 60 s by default (the step of their accuracy alone, the grid of the window as
given, its end appended; the output step of the propagation before 12.0.0, #955 C10), a drag coefficient of 2.2, and with `--drag` NRLMSISE-00 at nominal space weather for the Earth; Mars takes its
standard atmosphere (its thermosphere at the default solar input, F10.7 130 and Mars at its semi-major axis, #431), and the drag about another centre is refused. The Earth carries EGM2008 to `--degree` (10 by
default, 100 at most), with [the tides of the solid Earth](force-models.md#the-tides-of-the-earth) since 14.0.0. It writes the kernels of the spacecraft, NAIF identifier `--naif-id` (required, from -2147483 to
-1, the library's range of a spacecraft; -1000 before
[#1031](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1031), whatever the spacecraft), and a
Cosmographia scenario in `--output`, and writes what it wrote ([What propagate writes](#what-propagate-writes)). `--integrator vv --step 1s --cd 0.3` gives the settings of the
command before 11.0.0, with `--atmosphere standard` for a run with `--drag` about the Earth, and with `--naif-id -1000`
the identifier it wrote, whose SPK it writes byte for byte. An atmosphere is read by the drag only: `--atmosphere` without `--drag`, or about another centre than the Earth, is
an input error, and so are `--drag` about another centre than the Earth and Mars, a `--body` that is the centre, a mass
or an area of 0 or less, a negative drag coefficient, a name that is not a portable file name (a `/`, `\`, `:` or another character
Windows refuses, a trailing dot or space, a device name such as CON or NUL; the rule of the
[Cosmographia export](../guides/cosmographia-export.md#scenario-export), #799) and a name that cannot name a kernel
variable (a blank, a quote, more than 32 bytes with its frame), all refused before the propagation.
An initial position inside the centre is refused under `--orbit` with exit code 2 before the integrator runs: a distance from the
centre of the body below its polar radius, the smallest of its radii, no frame read, at the start of the propagation
([#1032](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1032), decided by S. Guillet,
2026-12-20). The message gives the distance and the radius and recalls that a bare length is in metres:
`Error: --orbit: the initial position is 7000 m from the centre of EARTH, below its polar radius of 6356751.9 m; a bare
number is in metres and radians, write 7000km and 51.6deg for km and degrees.` Before, a semi-major axis of 7000 meant as
kilometres ended with the integrator's message on its tolerances (exit code 1) under RK7(8), wrote states of 1e34 m with
exit code 0 under `--integrator vv`, and a start at 6000 km ran without a word. A start above the polar radius whose
osculating periapsis, that of the initial orbit, is below it is a reentry, which is legal: the propagation runs, exit
code 0 when it completes, the standard output unchanged, with one line on the standard error, `Warning: --orbit: the periapsis of the
initial orbit is 5600000 m from the centre of EARTH, below its polar radius of 6356751.9 m; the trajectory can reach the
surface, and the propagation runs through it.` The run goes on, the warning changing no exit code: a trajectory the
integrator cannot follow, such as a fall through the centre, still ends with its error and exit code 1. The position is
the one the propagation starts from at `--begin`, whatever `--epoch` says: the orbit moved from its epoch to the start
by its two-body motion (a state vector given at the start as it is; a TLE's SGP4 state at the start), so an ellipse
given at its apoapsis at its epoch and started half a period later at its periapsis inside the Earth is refused, and
the converse runs with the warning. The periapsis is that of the osculating initial orbit, which its two-body motion
keeps (for a TLE, that of its SGP4 state at the start; SGP4 itself refuses a TLE whose mean periapsis is below one Earth
radius of WGS-72, 6378.135 km, with "TLE elements suborbital", exit code 1). A centre without radii (no
`BODYnnn_RADII` in the kernels) is not checked, and neither is a centre without a GM, which the propagation refuses.
The export refuses, after the propagation, an `--output` whose previous export SPICE holds: the kernels given with `-K`
above or inside it, or a meta-kernel that names its files (decision 103 of #668,
[Cosmographia export](../guides/cosmographia-export.md#scenario-export)); give another directory.

The frame kernel of a run maps its name to its identifier (`NAIF_BODY_NAME`, `NAIF_BODY_CODE`), so two outputs of one
identifier cannot be loaded together: SPICE maps both names to that identifier and reads the SPK loaded last under both
([#1031](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1031)). Give each spacecraft its own
`--naif-id`. Once the kernels are loaded, before the propagation, the command refuses with exit code 2:

- a name SPICE already gives to another identifier (`SpiceApi.TryGetNaifId`, its built-in names included, such as
  `EARTH`); the message names `name` and the identifier, which it suggests as `--naif-id` only for an earlier output,
  whose frame kernel the loaded kernels hold (the frame of that identifier named `<NAME>_FRAME`);
- an identifier whose spacecraft frame (the identifier × 1000) the loaded kernels define under another name than
  `<NAME>_FRAME`, the frame of another spacecraft (`--naif-id`, a free identifier suggested);
- an identifier SPICE already names otherwise (`bodc2n_c`), a built-in spacecraft such as GEOTAIL (-1) or CASSINI (-82)
  or a name of the loaded kernels, given to a spacecraft whose name SPICE does not map to it: the built-in name would read
  the spacecraft written (`--naif-id`, the nearest identifier SPICE does not name suggested). A built-in name with its
  own identifier (`propagate Cassini --naif-id -82`) runs.

The same name with the same identifier runs: a spacecraft written again to another `--output` with its earlier output
loaded. Written again in place, to the `--output` given with `-K`, it is refused by the export after the propagation
(exit code 1, above). The check sees the kernels loaded only: give the earlier outputs with `-K` for it to see them.

### What propagate writes

`propagate` names what it wrote, in the three formats of [Output](#output), every path absolute
([#1037](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1037), decided by S. Guillet,
2026-12-20): the identifier and the name of the spacecraft (as given; SPICE reads it in any case), its frame as its frame
kernel defines it, the window its SPK and its CK cover, both ends in the scale of `--begin`, their step, `--output`, the
export directory and each file of the spacecraft. The text keeps the two lines of 13.0.0 first, `NAIF id : ` and
`Output : `, then one line per field, and ends with the option that loads the export, its path quoted where a shell
would split it (in single quotes on Linux and macOS, in double quotes on Windows):

```text
$ astro propagate Sat --output out2 --naif-id -1000 -K kernels --from keplerian --orbit "7000km 0 51.6deg 0 0 0" --center EARTH --epoch 2023-01-01T00:00:00Z --frame ICRF --begin 2023-01-01T00:00:00Z --end 2023-01-01T02:00:00Z --step 90s
NAIF id : -1000
Output : /work/out2
Name : Sat
Frame : SAT_FRAME
Window : 2023-01-01T00:00:00.0000000Z to 2023-01-01T02:00:00.0000000Z
Step (s) : 90
SPK : /work/out2/MissionSat_ScenarioSat/Spacecrafts/Sat/Ephemeris/Sat.spk
CK : /work/out2/MissionSat_ScenarioSat/Spacecrafts/Sat/Orientation/Sat.ck
Frame kernel : /work/out2/MissionSat_ScenarioSat/Spacecrafts/Sat/Frames/Sat.tf
Clock kernel : /work/out2/MissionSat_ScenarioSat/Spacecrafts/Sat/Clocks/Sat.tsc
Cosmographia catalog : /work/out2/MissionSat_ScenarioSat/MissionSat_ScenarioSat.json
Load with : -K /work/out2/MissionSat_ScenarioSat
$ astro propagate Sat ... --format json
{
  "naif_id": -1000,
  "name": "Sat",
  "frame": "SAT_FRAME",
  "begin": "2023-01-01T00:00:00.0000000Z",
  "end": "2023-01-01T02:00:00.0000000Z",
  "step_s": 90,
  "output": "/work/out2",
  "export_directory": "/work/out2/MissionSat_ScenarioSat",
  "spk": "/work/out2/MissionSat_ScenarioSat/Spacecrafts/Sat/Ephemeris/Sat.spk",
  "ck": "/work/out2/MissionSat_ScenarioSat/Spacecrafts/Sat/Orientation/Sat.ck",
  "frame_kernel": "/work/out2/MissionSat_ScenarioSat/Spacecrafts/Sat/Frames/Sat.tf",
  "clock_kernel": "/work/out2/MissionSat_ScenarioSat/Spacecrafts/Sat/Clocks/Sat.tsc",
  "cosmographia_catalog": "/work/out2/MissionSat_ScenarioSat/MissionSat_ScenarioSat.json"
}
```

(The paths shortened to `/work`.) The export directory, `<output>/Mission<name>_Scenario<name>`, holds one spacecraft:

```text
Mission<name>_Scenario<name>/
  Mission<name>_Scenario<name>.json      the Cosmographia catalog, which requires the four files below
  spice.json  spacecrafts.json  sensors.json  observations.json
  Spacecrafts/<name>/Clocks/<name>.tsc   the clock kernel
  Spacecrafts/<name>/Frames/<name>.tf    the frame kernel: the name and the frame of the spacecraft
  Spacecrafts/<name>/Ephemeris/<name>.spk
  Spacecrafts/<name>/Orientation/<name>.ck
```

Load the export directory, not `--output`: two spacecraft written to one `--output` are two export directories under it,
and loading `--output` gives SPICE both. The frame kernel names the spacecraft, so the other commands read it by its name
or its identifier once the export directory is loaded:

```text
$ astro ephemeris SAT EARTH -K kernels -K /work/out2/MissionSat_ScenarioSat --begin 2023-01-01T02:00:00Z --end 2023-01-01T02:00:00Z --step 60s
Epoch : 2023-01-01T02:00:00.0000000Z  Frame : GCRF  X (m) : 577659.9791108753  Y (m) : 4330094.441430785  Z (m) : 5460574.869901465  Vx (m/s) : -7522.103348576276  Vy (m/s) : 413.5231956158131  Vz (m/s) : 459.66231583204535
```

The SPK and the CK cover the window exactly, its ends included: a read one step past `--end` ends with SPICE's message
on insufficient ephemeris data and exit code 1, and so does a read with a light-time correction that reads the
spacecraft outside the window, the spacecraft as target with a reception correction (`LT`, `CN`) at the start of the
window, or with a transmission correction (`XLT`, `XCN`) at its end, its light time before the start or after the end.

## Time conversion

`time-converter` converts an epoch to the scale of `--to` (`tdb`, `tt`, `tai`, `utc`, `gps` or `local`, TDB by default)
and writes it in the form of `--as` (`iso`, `jd` or `seconds` from J2000, ISO by default), the Julian date and the
seconds followed by the tag of their scale so that the tool reads them back as the same instant; `-t`, `-u`, `-l` are
aliases of `--to tdb`, `--to utc`, `--to local`, and `-j`, `-e`, `-d` of `--as jd`, `--as seconds`, `--as iso`
([#1041](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1041), decided by S. Guillet,
2026-12-20: `--as` was `--format iso|jd|seconds` up to 13.0.0). A local time, the calendar of the machine's zone, is
written in ISO only. `--format` is the output format of every command: in text the form of `--as`; in csv and json one
record of the scale and every form whatever `--as`, the Julian date and the seconds as numbers in the scale, `null` where
they cannot state the instant (a local time, scale `local`, and an instant inside a UTC leap second, which the text
refuses with exit code 2; the `iso` of a local time inside a UTC leap second is `null` too, the calendar of a zone holding
no second 60):

```text
$ astro time-converter 2024-01-01T00:00:00Z --to utc --as jd
2460310.5 JD UTC
$ astro time-converter 2024-01-01T00:00:00Z --format json
{
  "scale": "TDB",
  "iso": "2024-01-01T00:01:09.1839061 TDB",
  "jd": 2460310.5008007395,
  "seconds_from_j2000": 757339269.1839061
}
$ astro time-converter 2016-12-31T23:59:60.5Z --to utc --format json
{
  "scale": "UTC",
  "iso": "2016-12-31T23:59:60.5000000Z",
  "jd": null,
  "seconds_from_j2000": null
}
```

`iso` is the label, exact to the tick and read back by every option that takes an epoch, and `seconds_from_j2000` holds
the instant to the tick in its scale; `jd`, a double of about 2.46e6 days, holds it to some tens of microseconds
(`2460310.5008007395 JD TDB` reads back as `00:01:09.1838928 TDB` for `00:01:09.1839061 TDB`). A form given to `--format`
is an input error, exit code 2, that names `--as`, no alias kept:

```text
$ astro time-converter 2024-01-01T00:00:00Z --format jd
Error: --format: 'jd' is a form of the epoch, given with --as since 13.1.0 (--as jd); --format takes text, csv or json.
```

## Known limitations

The window searches are those of CSPICE (`gfdist`, `gfposc`, `gfoclt`, `gftfov`, `gfilum`), on objects of the kernels;
the managed searches of the library, the conjunction assessment and the CDM have no command.
`find-windows-from-illumination-constraint` gives its site to `gfilum` as a point, whose normal `gfilum` takes from
`surfnm` there: above the ellipsoid, that normal is tilted from the geodetic normal (about 0.1″ per km at mid-latitudes,
0 at the equator), and the edges move by up to 1.6 s at 100 km; the library's `Site.FindIlluminationWindows` takes the
geodetic normal ([Sites](sites.md#illumination),
[#654](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/654)).
On Windows a standard output closed by its reader is not detected: the tool writes through .NET's console writer, which
ignores a closed pipe, so every command ends with its own exit code, not 141, and `ephemeris` and `orientation` read the
rest of their rows, within `--max-rows` ([The rows of ephemeris and orientation](#the-rows-of-ephemeris-and-orientation)).

## Migrating from 13.0.0

Each change of 13.1.0 that a script or a program reading the tool can meet, and what to do (the entries
marked **Breaking** in the [changelog](../contributing/versioning.md#1310)):

| Change | What to do |
|---|---|
| The text of the rows and records is one `Label (unit) : value` per field, separated by two spaces ([#1039](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1039); [Output](#output)): `Epoch : ...  Frame : J2000  X (m) : ...` where `ephemeris` wrote `Epoch : ... Position : X : ... Z: ... Frame : J2000`, and so for `orientation`, `sub-point`, `angular-separation` (`Angle (rad) : ...` where it wrote the bare number), `frame-converter` and `orbital-parameters-converter` | Read `--format csv` or `--format json`, whose fields do not move; a parser of the text reads the new labels |
| A window search that finds nothing writes `No window found from <begin> to <end>.` in text ([#1035](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1035)), where it wrote nothing | Tell an empty result by `--format csv` (the header alone) or `--format json` (`[]`), not by an empty text |
| `propagate` requires `--naif-id <id>` ([#1031](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1031)) | Add `--naif-id -1000` for the identifier every run wrote |
| `propagate` refuses a spacecraft the loaded kernels would confuse with another object ([#1031](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1031); [Propagation](#propagation)) | Give it another name or another `--naif-id` |
| `propagate` refuses an initial position inside its centre, exit code 2 ([#1032](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1032)) | Give the lengths with their unit (`7000km`) or in metres |
| `propagate` warns on the standard error of a periapsis below the surface of its centre, exit code 0 ([#1032](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1032)) | Tell a success by the exit code, not by an empty standard error |
| An option that takes one value given twice is an input error, exit code 2 ([#1033](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1033); [Options](#options)) | Give each option once |
| An epoch without `Z`, an offset or a scale tag is refused, exit code 2 ([#1040](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1040); [Objects, values, epochs and steps](#objects-values-epochs-and-steps)) | Append `Z` for UTC, or the tag `TDB` for the reading of 13.0.0 (`2024-01-01T00:00:00 TDB`) |
| `ephemeris` and `orientation` refuse more than 1000000 rows, exit code 2 ([#1043](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1043); [The rows of ephemeris and orientation](#the-rows-of-ephemeris-and-orientation)) | Give `--max-rows none` or a larger step |
| `ephemeris` and `orientation` write the rows read before a failed read, exit code 1 ([#1043](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1043)), and leave the json array unterminated ([Output](#output)) | Read the exit code, not an empty output, to tell a failure |
| A standard output its reader closed ends the command with exit code 141, on Linux and macOS ([#1043](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1043); [Output](#output)) | Under `set -o pipefail`, accept 141 for a pipeline into `head`, or read the whole output |
| `time-converter --format iso\|jd\|seconds` is `--as iso\|jd\|seconds` ([#1041](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1041); [Time conversion](#time-conversion)): `--format` takes text, csv or json, and a form given to it is an input error naming `--as`, exit code 2; two forms asked for say `Two forms are asked for` | Replace `--format` by `--as`; `-j`, `-e`, `-d` are unchanged |
| `propagate` writes more lines after its two lines ([#1037](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1037); [What propagate writes](#what-propagate-writes)) | Read `Output : ` by its title, not as the last line, or read `--format json` (`export_directory`, the directory to load) |
| The library's `Vector3.ToString` writes `Z :` and `EquinoctialElements.ToString` writes `K :` ([#1039](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1039)), where they wrote `Z:` and `K` | A parser of these strings reads the new spelling, or reads the properties |

## Migrating from 10.x

11.0.0 keeps no positional form of 10.x but the aliases of `time-converter` (`-t -u -l -j -e -d`). Each command of 10.x
and its form in 11.0.0 (`k` the kernels, `B` and `E` the window, `T` an epoch), `propagate` with the `--naif-id` it
requires since [#1031](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1031), -1000 the
identifier 10.x wrote:

```text
ephemeris k 301 399 B E 00:01:00 ICRF LT -k
ephemeris 301 399 -K k --begin B --end E --step 1min --aberration LT --as keplerian

orientation k 399 B E 00:01:00 ITRF93
orientation 399 -K k --begin B --end E --step 1min --frame ITRF93

sub-point k 301 399 T LT -d
sub-point 301 399 -K k --epoch T --aberration LT --as planetodetic        (-c: --as cartesian)

angular-separation k 399 301 10 T
angular-separation 399 301 10 -K k --epoch T

celestial-body-info k 399
celestial-body-info 399 -K k

frame-converter k ICRF ITRF93 T
frame-converter ICRF ITRF93 -K k --epoch T

orbital-parameters-converter k 399 "a e i raan aop m" T0 ICRF -k --to-state-vector T ECLIPJ2000
orbital-parameters-converter -K k --from keplerian --orbit "a e i raan aop m" --center 399 --epoch T0 --frame ICRF --as state --target-epoch T --target-frame ECLIPJ2000

orbital-parameters-converter k 399 "<line 1>,<line 2>" T0 ICRF -t --to-keplerian
orbital-parameters-converter -K k --from tle --orbit "<line 1>" --orbit "<line 2>" --as keplerian

propagate k Sat 399 "x y z vx vy vz" T0 ICRF B E out -r -a -n 20 100 1 0.3 10 301
propagate Sat -K k --output out --naif-id -1000 --from state --orbit "x y z vx vy vz" --center 399 --epoch T0 --frame ICRF --begin B --end E --srp --drag --degree 20 --mass 100 --area 1 --body 10 --body 301 --integrator vv --step 1s --cd 0.3 --atmosphere standard

propagate k Sat 301 "x y z vx vy vz" T0 ICRF B E out
propagate Sat -K k --output out --naif-id -1000 --from state --orbit "x y z vx vy vz" --center 301 --epoch T0 --frame ICRF --begin B --end E --integrator vv --step 1s --cd 0.3

find-windows-from-distance-constraint k 399 301 "<" 400000000 B E 1.00:00:00 LT
find-windows-from-distance-constraint 399 301 -K k --relation "<" --value 400000km --begin B --end E --step 1d --aberration LT

find-windows-from-coordinate-constraint k 10 399 RA/DEC DECLINATION "=" 0 B E 20.00:00:00 NONE 0 ICRF
find-windows-from-coordinate-constraint 10 399 -K k --system RA/DEC --coordinate DECLINATION --relation "=" --value 0 --begin B --end E --step 20d

find-windows-from-occultation-constraint k 399 10 Ellipsoid 301 Ellipsoid ANY B E 01:00:00 LT
find-windows-from-occultation-constraint 399 10 301 -K k --target-shape ellipsoid --front-shape ellipsoid --occultation any --begin B --end E --step 1h --aberration LT

find-windows-from-FOV-constraint k -172 -172600 399 ITRF93 Ellipsoid B E 01:00:00 LT
find-windows-from-fov-constraint -172 -172600 399 -K k --target-frame ITRF93 --target-shape ellipsoid --begin B --end E --step 1h --aberration LT

find-windows-from-illumination-constraint k 10 399 10 ITRF93 "0.0349 0.8378 0" Incidence "<" 1.585 B E 04:30:00 CN+S
find-windows-from-illumination-constraint 10 399 10 -K k --fixed-frame ITRF93 --site "0.0349 0.8378 0" --angle incidence --relation "<" --value 1.585 --begin B --end E --step 4.5h --aberration CN+S
```

Beyond the grammar, a step needs a colon or a unit (`60` was 60 days), the numbers are read in invariant culture,
the epochs are written in the scale of the input (`--time-scale tdb` for the TDB labels of 10.x), the exit codes are 0,
1, 2 and 3 (129 for an unknown option and for the help before), no banner precedes the data, and `propagate` runs
with the library's defaults (`--integrator vv --step 1s --cd 0.3` for the run of 10.x, with `--atmosphere standard` for
a run with `--drag` about the Earth). A positional argument a command does not take is an input error.

## Commands

The help of each command, as `astro <command> --help` writes it (generated from the tool and compared with it by
`CliPageTests`). It lists the arguments a command takes, and no other: in 13.0.0 and before, every usage line but the
root's ended with `unexpected0 ... unexpectedN` and its `Arguments` listed `unexpected`, the catch-all that collects the
positional arguments a command refuses
([#1042](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1042)).

<!-- generated: astro --help -->
```text
Usage: astro [command]

The command-line tool of IO.Astrodynamics: ephemerides, orientations, window searches, conversions and propagations from SPICE kernels

Commands:
  ephemeris                                    The states of a target relative to an observer over a window, as state vectors, Keplerian or equinoctial elements
  sub-point                                    The sub-observer point of an object on a celestial body, in planetocentric, planetodetic or planetocentric cartesian coordinates
  angular-separation                           The angle between two objects seen from an observer, in rad
  orientation                                  The orientations of a celestial body or a spacecraft relative to a frame over a window: the rotation from the frame and the angular velocity
  find-windows-from-coordinate-constraint      The windows where a coordinate of a target seen from an observer meets a relation (CSPICE gfposc)
  find-windows-from-distance-constraint        The windows where the distance of a target from an observer meets a relation (CSPICE gfdist)
  find-windows-from-occultation-constraint     The windows where a front body occults a target seen from an observer (CSPICE gfoclt)
  find-windows-from-fov-constraint             The windows where a target is in the field of view of an instrument of a spacecraft (CSPICE gftfov)
  find-windows-from-illumination-constraint    The windows where an illumination angle at a site of a target body, seen from an observer, meets a relation (CSPICE gfilum)
  orbital-parameters-converter                 Converts an orbit to a state vector, Keplerian or equinoctial elements, at an epoch and in a frame
  frame-converter                              The orientation of a frame relative to another at an epoch: the rotation from the first and the angular velocity
  time-converter                               Converts an epoch to a time scale (tdb, tt, tai, utc, gps or local) and a form (iso, jd or seconds from J2000)
  celestial-body-info                          The information of a celestial body: identifier, name, type, mass, GM, fixed frame, radii, flattening, J2 to J4
  propagate                                    Propagates a spacecraft about its centre and writes its kernels and a Cosmographia scenario

Options:
  -h, --help    Show help message
  --version     Show version
```

### ephemeris

<!-- generated: astro ephemeris --help -->
```text
Usage: astro ephemeris [--kernels <path>...] [--begin <epoch>] [--end <epoch>] [--step <step>] [--max-rows <n|none>] [--aberration <correction>] [--time-scale <tdb|tt|tai|utc|gps>] [--verbose] [--format <text|csv|json>] [--frame <frame>] [--as <state|keplerian|equinoctial>] [--help] target observer

The states of a target relative to an observer over a window, as state vectors, Keplerian or equinoctial elements

Arguments:
  0: target      Target: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)
  1: observer    Observer: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)

Options:
  -K, --kernels <path>...               A kernel, a meta-kernel or a directory of kernels; repeatable, loaded in order after the paths of the environment variable ASTRO_KERNELS (separated by the path separator of the platform)
  --begin <epoch>                       Start of the window: an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused (Required)
  --end <epoch>                         End of the window, in the same forms (Required)
  --step <step>                         Step: [d.]hh:mm:ss[.f], or a number and s, min, h or d (60s, 12h) (Required)
  --max-rows <n|none>                   Most rows the command writes, counted from the window and the step before any kernel is read: a positive integer, or none for no limit; a window of more rows is refused (Default: 1000000)
  --aberration <correction>             Aberration correction: NONE, LT, LT+S, CN, CN+S, XLT, XLT+S, XCN or XCN+S, in any case (Default: NONE)
  --time-scale <tdb|tt|tai|utc|gps>     Scale of the epochs written: the scale of the input epoch by default (that of --begin for a window)
  --verbose                             Write the trace of an error after its message
  --format <text|csv|json>              Output format: text (default), one line per state with its units; csv, a header of field names with their unit, then one row per state; json, an array of states, one object per state
  --frame <frame>                       Frame of the states: ICRF (or GCRF, the same axes) or a frame of the library or of the loaded kernels (Default: ICRF)
  --as <state|keplerian|equinoctial>    Kind of the states written: state, keplerian or equinoctial (Default: state)
  -h, --help                            Show help message
```

### sub-point

<!-- generated: astro sub-point --help -->
```text
Usage: astro sub-point [--kernels <path>...] [--eop <file>] [--epoch <epoch>] [--aberration <correction>] [--verbose] [--format <text|csv|json>] [--as <planetocentric|planetodetic|cartesian>] [--datum <body|shape|wgs84|grs80>] [--method <intercept|near-point>] [--help] object body

The sub-observer point of an object on a celestial body, in planetocentric, planetodetic or planetocentric cartesian coordinates

Arguments:
  0: object    Object projected, a celestial body or a spacecraft: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)
  1: body      Celestial body onto which the object is projected: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)

Options:
  -K, --kernels <path>...                         A kernel, a meta-kernel or a directory of kernels; repeatable, loaded in order after the paths of the environment variable ASTRO_KERNELS (separated by the path separator of the platform)
  --eop <file>                                    An IERS finals2000A file of Earth orientation parameters (finals2000A.all, .data or .daily): the body-fixed frame of the Earth becomes the ITRS of its parameters instead of SPICE's ITRF93; the file of the environment variable ASTRO_EOP by default
  --epoch <epoch>                                 Epoch: an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused (Required)
  --aberration <correction>                       Aberration correction: NONE, LT, LT+S, CN, CN+S, XLT, XLT+S, XCN or XCN+S, in any case (Default: NONE)
  --verbose                                       Write the trace of an error after its message
  --format <text|csv|json>                        Output format: text (default), the record with its units; csv, a header of field names with their unit, then one row; json, one object of the same fields
  --as <planetocentric|planetodetic|cartesian>    Coordinates written: planetocentric, planetodetic, or the planetocentric cartesian position on the surface (Default: planetocentric)
  --datum <body|shape|wgs84|grs80>                Datum of the planetodetic coordinates: the body's geodetic datum (WGS84 for the Earth), its radii, WGS84 or GRS80 (Default: body)
  --method <intercept|near-point>                 Point: intercept, the coordinates of the object read from the body (the line to its centre); near-point, the point of the body's ellipsoid nearest the object as CSPICE's subpnt_c computes it, its light time included (Default: intercept)
  -h, --help                                      Show help message
```

### angular-separation

<!-- generated: astro angular-separation --help -->
```text
Usage: astro angular-separation [--kernels <path>...] [--epoch <epoch>] [--aberration <correction>] [--verbose] [--format <text|csv|json>] [--help] observer first second

The angle between two objects seen from an observer, in rad

Arguments:
  0: observer    Observer: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)
  1: first       First object: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)
  2: second      Second object: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)

Options:
  -K, --kernels <path>...      A kernel, a meta-kernel or a directory of kernels; repeatable, loaded in order after the paths of the environment variable ASTRO_KERNELS (separated by the path separator of the platform)
  --epoch <epoch>              Epoch: an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused (Required)
  --aberration <correction>    Aberration correction: NONE, LT, LT+S, CN, CN+S, XLT, XLT+S, XCN or XCN+S, in any case (Default: NONE)
  --verbose                    Write the trace of an error after its message
  --format <text|csv|json>     Output format: text (default), the record with its units; csv, a header of field names with their unit, then one row; json, one object of the same fields
  -h, --help                   Show help message
```

### orientation

<!-- generated: astro orientation --help -->
```text
Usage: astro orientation [--kernels <path>...] [--eop <file>] [--begin <epoch>] [--end <epoch>] [--step <step>] [--max-rows <n|none>] [--time-scale <tdb|tt|tai|utc|gps>] [--verbose] [--format <text|csv|json>] [--frame <frame>] [--help] object

The orientations of a celestial body or a spacecraft relative to a frame over a window: the rotation from the frame and the angular velocity

Arguments:
  0: object    Celestial body, or spacecraft read from its CK: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)

Options:
  -K, --kernels <path>...              A kernel, a meta-kernel or a directory of kernels; repeatable, loaded in order after the paths of the environment variable ASTRO_KERNELS (separated by the path separator of the platform)
  --eop <file>                         An IERS finals2000A file of Earth orientation parameters (finals2000A.all, .data or .daily): the body-fixed frame of the Earth becomes the ITRS of its parameters instead of SPICE's ITRF93; the file of the environment variable ASTRO_EOP by default
  --begin <epoch>                      Start of the window: an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused (Required)
  --end <epoch>                        End of the window, in the same forms (Required)
  --step <step>                        Step: [d.]hh:mm:ss[.f], or a number and s, min, h or d (60s, 12h) (Required)
  --max-rows <n|none>                  Most rows the command writes, counted from the window and the step before any kernel is read: a positive integer, or none for no limit; a window of more rows is refused (Default: 1000000)
  --time-scale <tdb|tt|tai|utc|gps>    Scale of the epochs written: the scale of the input epoch by default (that of --begin for a window)
  --verbose                            Write the trace of an error after its message
  --format <text|csv|json>             Output format: text (default), one line per orientation with its units; csv, a header of field names with their unit, then one row per orientation; json, an array of orientations, one object per orientation
  --frame <frame>                      Reference frame: ICRF (or GCRF, the same axes) or a frame of the library or of the loaded kernels (Default: ICRF)
  -h, --help                           Show help message
```

### find-windows-from-coordinate-constraint

<!-- generated: astro find-windows-from-coordinate-constraint --help -->
```text
Usage: astro find-windows-from-coordinate-constraint [--system <system>] [--coordinate <coordinate>] [--relation <relation>] [--value <value>] [--kernels <path>...] [--begin <epoch>] [--end <epoch>] [--step <step>] [--aberration <correction>] [--time-scale <tdb|tt|tai|utc|gps>] [--verbose] [--format <text|csv|json>] [--adjust <value>] [--frame <frame>] [--help] observer target

The windows where a coordinate of a target seen from an observer meets a relation (CSPICE gfposc)

Arguments:
  0: observer    Observer: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)
  1: target      Target: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)

Options:
  --system <system>                    Coordinate system: RECTANGULAR, RA/DEC, GEODETIC or PLANETOGRAPHIC, in any case (the member name RaDec read too) (Required)
  --coordinate <coordinate>            Coordinate of the system: X, Y, Z, ALTITUDE, DECLINATION, LATITUDE, LONGITUDE, RADIUS, RANGE or RIGHT ASCENSION, in any case (the member name RightAscension read too) (Required)
  --relation <relation>                Relation: <, >, =, <=, >=, !, ABSMIN, ABSMAX, LOCMIN or LOCMAX, in any case (<= and >= are searched as < and >, whose windows are closed; ! is the window less the instants of =) (Required)
  --value <value>                      Value of the relation: a length in m (or km) for X, Y, Z, ALTITUDE, RADIUS and RANGE, an angle in rad (or deg) otherwise (Required)
  -K, --kernels <path>...              A kernel, a meta-kernel or a directory of kernels; repeatable, loaded in order after the paths of the environment variable ASTRO_KERNELS (separated by the path separator of the platform)
  --begin <epoch>                      Start of the window: an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused (Required)
  --end <epoch>                        End of the window, in the same forms (Required)
  --step <step>                        Step: [d.]hh:mm:ss[.f], or a number and s, min, h or d (60s, 12h) (Required)
  --aberration <correction>            Aberration correction: NONE, LT, LT+S, CN, CN+S, XLT, XLT+S, XCN or XCN+S, in any case (Default: NONE)
  --time-scale <tdb|tt|tai|utc|gps>    Scale of the epochs written: the scale of the input epoch by default (that of --begin for a window)
  --verbose                            Write the trace of an error after its message
  --format <text|csv|json>             Output format: text (default), one line per window, or one line that says that none is found; csv, a header of field names with their unit, then one row per window; json, an array of windows, one object per window, [] when none is found
  --adjust <value>                     Adjustment of ABSMIN and ABSMAX: the windows where the value is within it of the absolute extremum, in the unit of --value (Default: 0)
  --frame <frame>                      Frame of the coordinates: ICRF (or GCRF, the same axes) or a frame of the kernels (Default: ICRF)
  -h, --help                           Show help message
```

### find-windows-from-distance-constraint

<!-- generated: astro find-windows-from-distance-constraint --help -->
```text
Usage: astro find-windows-from-distance-constraint [--relation <relation>] [--value <distance>] [--kernels <path>...] [--begin <epoch>] [--end <epoch>] [--step <step>] [--aberration <correction>] [--time-scale <tdb|tt|tai|utc|gps>] [--verbose] [--format <text|csv|json>] [--help] observer target

The windows where the distance of a target from an observer meets a relation (CSPICE gfdist)

Arguments:
  0: observer    Observer: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)
  1: target      Target: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)

Options:
  --relation <relation>                Relation: <, >, =, <=, >=, !, ABSMIN, ABSMAX, LOCMIN or LOCMAX, in any case (<= and >= are searched as < and >, whose windows are closed; ! is the window less the instants of =) (Required)
  --value <distance>                   Distance of the relation, in m (or km) (Required)
  -K, --kernels <path>...              A kernel, a meta-kernel or a directory of kernels; repeatable, loaded in order after the paths of the environment variable ASTRO_KERNELS (separated by the path separator of the platform)
  --begin <epoch>                      Start of the window: an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused (Required)
  --end <epoch>                        End of the window, in the same forms (Required)
  --step <step>                        Step: [d.]hh:mm:ss[.f], or a number and s, min, h or d (60s, 12h) (Required)
  --aberration <correction>            Aberration correction: NONE, LT, LT+S, CN, CN+S, XLT, XLT+S, XCN or XCN+S, in any case (Default: NONE)
  --time-scale <tdb|tt|tai|utc|gps>    Scale of the epochs written: the scale of the input epoch by default (that of --begin for a window)
  --verbose                            Write the trace of an error after its message
  --format <text|csv|json>             Output format: text (default), one line per window, or one line that says that none is found; csv, a header of field names with their unit, then one row per window; json, an array of windows, one object per window, [] when none is found
  -h, --help                           Show help message
```

### find-windows-from-occultation-constraint

<!-- generated: astro find-windows-from-occultation-constraint --help -->
```text
Usage: astro find-windows-from-occultation-constraint [--target-shape <point|ellipsoid>] [--front-shape <point|ellipsoid>] [--occultation <full|annular|partial|any>] [--kernels <path>...] [--begin <epoch>] [--end <epoch>] [--step <step>] [--aberration <correction>] [--time-scale <tdb|tt|tai|utc|gps>] [--verbose] [--format <text|csv|json>] [--help] observer target front

The windows where a front body occults a target seen from an observer (CSPICE gfoclt)

Arguments:
  0: observer    Observer: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)
  1: target      Target occulted: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)
  2: front       Front body, which occults the target: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)

Options:
  --target-shape <point|ellipsoid>            Shape of the target: point or ellipsoid (Required)
  --front-shape <point|ellipsoid>             Shape of the front body: point or ellipsoid (Required)
  --occultation <full|annular|partial|any>    Occultation: full, annular, partial or any (Required)
  -K, --kernels <path>...                     A kernel, a meta-kernel or a directory of kernels; repeatable, loaded in order after the paths of the environment variable ASTRO_KERNELS (separated by the path separator of the platform)
  --begin <epoch>                             Start of the window: an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused (Required)
  --end <epoch>                               End of the window, in the same forms (Required)
  --step <step>                               Step: [d.]hh:mm:ss[.f], or a number and s, min, h or d (60s, 12h) (Required)
  --aberration <correction>                   Aberration correction: NONE, LT, LT+S, CN, CN+S, XLT, XLT+S, XCN or XCN+S, in any case (Default: NONE)
  --time-scale <tdb|tt|tai|utc|gps>           Scale of the epochs written: the scale of the input epoch by default (that of --begin for a window)
  --verbose                                   Write the trace of an error after its message
  --format <text|csv|json>                    Output format: text (default), one line per window, or one line that says that none is found; csv, a header of field names with their unit, then one row per window; json, an array of windows, one object per window, [] when none is found
  -h, --help                                  Show help message
```

### find-windows-from-fov-constraint

<!-- generated: astro find-windows-from-fov-constraint --help -->
```text
Usage: astro find-windows-from-fov-constraint [--target-frame <frame>] [--target-shape <point|ellipsoid>] [--kernels <path>...] [--begin <epoch>] [--end <epoch>] [--step <step>] [--aberration <correction>] [--time-scale <tdb|tt|tai|utc|gps>] [--verbose] [--format <text|csv|json>] [--help] observer instrument target

The windows where a target is in the field of view of an instrument of a spacecraft (CSPICE gftfov)

Arguments:
  0: observer      Spacecraft that carries the instrument: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)
  1: instrument    Instrument: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)
  2: target        Target: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)

Options:
  --target-frame <frame>               Body-fixed frame of the target (ITRF93, IAU_MOON, ...), which orients its ellipsoid (Required)
  --target-shape <point|ellipsoid>     Shape of the target: point or ellipsoid (Required)
  -K, --kernels <path>...              A kernel, a meta-kernel or a directory of kernels; repeatable, loaded in order after the paths of the environment variable ASTRO_KERNELS (separated by the path separator of the platform)
  --begin <epoch>                      Start of the window: an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused (Required)
  --end <epoch>                        End of the window, in the same forms (Required)
  --step <step>                        Step: [d.]hh:mm:ss[.f], or a number and s, min, h or d (60s, 12h) (Required)
  --aberration <correction>            Aberration correction: NONE, LT, LT+S, CN, CN+S, XLT, XLT+S, XCN or XCN+S, in any case (Default: NONE)
  --time-scale <tdb|tt|tai|utc|gps>    Scale of the epochs written: the scale of the input epoch by default (that of --begin for a window)
  --verbose                            Write the trace of an error after its message
  --format <text|csv|json>             Output format: text (default), one line per window, or one line that says that none is found; csv, a header of field names with their unit, then one row per window; json, an array of windows, one object per window, [] when none is found
  -h, --help                           Show help message
```

### find-windows-from-illumination-constraint

<!-- generated: astro find-windows-from-illumination-constraint --help -->
```text
Usage: astro find-windows-from-illumination-constraint [--fixed-frame <frame>] [--site <"longitude latitude altitude">] [--angle <phase|incidence|emission>] [--relation <relation>] [--value <angle>] [--kernels <path>...] [--begin <epoch>] [--end <epoch>] [--step <step>] [--aberration <correction>] [--time-scale <tdb|tt|tai|utc|gps>] [--verbose] [--format <text|csv|json>] [--adjust <angle>] [--datum <body|shape|wgs84|grs80>] [--help] observer target source

The windows where an illumination angle at a site of a target body, seen from an observer, meets a relation (CSPICE gfilum)

Arguments:
  0: observer    Observer: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)
  1: target      Target body of the site: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)
  2: source      Illumination source: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)

Options:
  --fixed-frame <frame>                     Body-fixed frame of the target (ITRF93, IAU_MOON, ...) (Required)
  --site <"longitude latitude altitude">    Planetodetic coordinates of the site: longitude and latitude in rad (or deg), altitude in m (or km) (Required)
  --angle <phase|incidence|emission>        Illumination angle: phase, incidence or emission (Required)
  --relation <relation>                     Relation: <, >, =, <=, >=, !, ABSMIN, ABSMAX, LOCMIN or LOCMAX, in any case (<= and >= are searched as < and >, whose windows are closed; ! is the window less the instants of =) (Required)
  --value <angle>                           Angle of the relation, in rad (or deg) (Required)
  -K, --kernels <path>...                   A kernel, a meta-kernel or a directory of kernels; repeatable, loaded in order after the paths of the environment variable ASTRO_KERNELS (separated by the path separator of the platform)
  --begin <epoch>                           Start of the window: an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused (Required)
  --end <epoch>                             End of the window, in the same forms (Required)
  --step <step>                             Step: [d.]hh:mm:ss[.f], or a number and s, min, h or d (60s, 12h) (Required)
  --aberration <correction>                 Aberration correction: NONE, LT, LT+S, CN, CN+S, XLT, XLT+S, XCN or XCN+S, in any case (Default: NONE)
  --time-scale <tdb|tt|tai|utc|gps>         Scale of the epochs written: the scale of the input epoch by default (that of --begin for a window)
  --verbose                                 Write the trace of an error after its message
  --format <text|csv|json>                  Output format: text (default), one line per window, or one line that says that none is found; csv, a header of field names with their unit, then one row per window; json, an array of windows, one object per window, [] when none is found
  --adjust <angle>                          Adjustment of ABSMIN and ABSMAX: the windows where the value is within it of the absolute extremum, in the unit of --value (Default: 0)
  --datum <body|shape|wgs84|grs80>          Datum of the coordinates of --site: the target body's geodetic datum (WGS84 for the Earth), its radii, WGS84 or GRS80 (Default: body)
  -h, --help                                Show help message
```

### orbital-parameters-converter

<!-- generated: astro orbital-parameters-converter --help -->
```text
Usage: astro orbital-parameters-converter [--as <state|keplerian|equinoctial>] [--from <state|keplerian|equinoctial|tle>] [--orbit <values>...] [--center <body>] [--epoch <epoch>] [--frame <frame>] [--kernels <path>...] [--time-scale <tdb|tt|tai|utc|gps>] [--verbose] [--format <text|csv|json>] [--target-epoch <epoch>] [--target-frame <frame>] [--help]

Converts an orbit to a state vector, Keplerian or equinoctial elements, at an epoch and in a frame

Options:
  --as <state|keplerian|equinoctial>          Kind of the orbit written: state, keplerian or equinoctial (Required)
  --from <state|keplerian|equinoctial|tle>    Kind of the orbit given: state, keplerian, equinoctial or tle (Required)
  --orbit <values>...                         The values of the orbit, in one quoted argument or several: state "x y z vx vy vz" (m and m/s, or km and km/s), keplerian "a e i raan aop m" (m or km, rad or deg), equinoctial "p f g h k l0" (m or km, rad or deg for l0); a bare number is in SI units (m, m/s, rad), a unit is a suffix of its number (km, km/s, deg): "6800km 0.001 51.6deg 0 0 0"; tle: --orbit "<line 1>" --orbit "<line 2>" (Required)
  --center <body>                             Centre of motion: a NAIF identifier or a name SPICE knows; not given for a TLE
  --epoch <epoch>                             Epoch of the orbit: an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused; not given for a TLE
  --frame <frame>                             Frame of the orbit: ICRF (or GCRF, the same axes) or a frame of the library or of the loaded kernels; not given for a TLE
  -K, --kernels <path>...                     A kernel, a meta-kernel or a directory of kernels; repeatable, loaded in order after the paths of the environment variable ASTRO_KERNELS (separated by the path separator of the platform)
  --time-scale <tdb|tt|tai|utc|gps>           Scale of the epochs written: the scale of the input epoch by default (that of --begin for a window)
  --verbose                                   Write the trace of an error after its message
  --format <text|csv|json>                    Output format: text (default), the record with its units; csv, a header of field names with their unit, then one row; json, one object of the same fields
  --target-epoch <epoch>                      Epoch of the orbit written, by the two-body motion (SGP4 for a TLE): the epoch of the orbit given by default
  --target-frame <frame>                      Frame of the orbit written: ICRF (or GCRF, the same axes) or a frame of the library or of the loaded kernels (Default: ICRF)
  -h, --help                                  Show help message
```

### frame-converter

<!-- generated: astro frame-converter --help -->
```text
Usage: astro frame-converter [--kernels <path>...] [--epoch <epoch>] [--time-scale <tdb|tt|tai|utc|gps>] [--verbose] [--format <text|csv|json>] [--help] from to

The orientation of a frame relative to another at an epoch: the rotation from the first and the angular velocity

Arguments:
  0: from    Frame converted from: ICRF (or GCRF, the same axes) or a frame of the library or of the loaded kernels (Required)
  1: to      Frame converted to, as the first (Required)

Options:
  -K, --kernels <path>...              A kernel, a meta-kernel or a directory of kernels; repeatable, loaded in order after the paths of the environment variable ASTRO_KERNELS (separated by the path separator of the platform)
  --epoch <epoch>                      Epoch: an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused (Required)
  --time-scale <tdb|tt|tai|utc|gps>    Scale of the epochs written: the scale of the input epoch by default (that of --begin for a window)
  --verbose                            Write the trace of an error after its message
  --format <text|csv|json>             Output format: text (default), the record with its units; csv, a header of field names with their unit, then one row; json, one object of the same fields
  -h, --help                           Show help message
```

### time-converter

<!-- generated: astro time-converter --help -->
```text
Usage: astro time-converter [--verbose] [--to-tdb] [--to-utc] [--to-local] [--to-julian] [--to-seconds-from-j2000] [--to-date-time] [--to <tdb|tt|tai|utc|gps|local>] [--as <iso|jd|seconds>] [--format <text|csv|json>] [--help] epoch

Converts an epoch to a time scale (tdb, tt, tai, utc, gps or local) and a form (iso, jd or seconds from J2000)

Arguments:
  0: epoch    Epoch: an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused; an epoch with a space is quoted (Required)

Options:
  --verbose                          Write the trace of an error after its message
  -t, --to-tdb                       Convert to TDB (alias of --to tdb)
  -u, --to-utc                       Convert to UTC (alias of --to utc)
  -l, --to-local                     Convert to the local time of the machine, ISO only (alias of --to local)
  -j, --to-julian                    Write the Julian date (alias of --as jd)
  -e, --to-seconds-from-j2000        Write the seconds from J2000 of the target scale (alias of --as seconds)
  -d, --to-date-time                 Write the ISO 8601 calendar (alias of --as iso)
  --to <tdb|tt|tai|utc|gps|local>    Target scale: tdb, tt, tai, utc, gps or local (tdb by default)
  --as <iso|jd|seconds>              Form of the epoch written in text: iso, jd or seconds from J2000 (iso by default); csv and json write every form
  --format <text|csv|json>           Output format: text (default), the epoch in the form of --as; csv, a header of field names, then one row of the scale and every form; json, one object of the same fields, null for a form that cannot state the instant
  -h, --help                         Show help message
```

### celestial-body-info

<!-- generated: astro celestial-body-info --help -->
```text
Usage: astro celestial-body-info [--kernels <path>...] [--eop <file>] [--verbose] [--format <text|csv|json>] [--help] body

The information of a celestial body: identifier, name, type, mass, GM, fixed frame, radii, flattening, J2 to J4

Arguments:
  0: body    Celestial body: a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13) (Required)

Options:
  -K, --kernels <path>...     A kernel, a meta-kernel or a directory of kernels; repeatable, loaded in order after the paths of the environment variable ASTRO_KERNELS (separated by the path separator of the platform)
  --eop <file>                An IERS finals2000A file of Earth orientation parameters (finals2000A.all, .data or .daily): the body-fixed frame of the Earth becomes the ITRS of its parameters instead of SPICE's ITRF93; the file of the environment variable ASTRO_EOP by default
  --verbose                   Write the trace of an error after its message
  --format <text|csv|json>    Output format: text (default), the record with its units; csv, a header of field names with their unit, then one row; json, one object of the same fields
  -h, --help                  Show help message
```

### propagate

<!-- generated: astro propagate --help -->
```text
Usage: astro propagate [--output <directory>] [--naif-id <id>] [--from <state|keplerian|equinoctial|tle>] [--orbit <values>...] [--center <body>] [--epoch <epoch>] [--frame <frame>] [--kernels <path>...] [--eop <file>] [--begin <epoch>] [--end <epoch>] [--step <step>] [--verbose] [--format <text|csv|json>] [--integrator <rk78|vv>] [--drag] [--srp] [--atmosphere <nrlmsise00|standard>] [--degree <degree>] [--mass <mass>] [--area <area>] [--cd <coefficient>] [--body <body>...] [--help] name

Propagates a spacecraft about its centre and writes its kernels and a Cosmographia scenario

Arguments:
  0: name    Name of the spacecraft (Required)

Options:
  --output <directory>                        Directory of the kernels and the Cosmographia scenario written (Required)
  --naif-id <id>                              NAIF identifier of the spacecraft, from -2147483 to -1, one per spacecraft whose outputs are loaded together; one SPICE gives to another name, built in or by the loaded kernels, is refused (Required)
  --from <state|keplerian|equinoctial|tle>    Kind of the orbit given: state, keplerian, equinoctial or tle (Required)
  --orbit <values>...                         The values of the orbit, in one quoted argument or several: state "x y z vx vy vz" (m and m/s, or km and km/s), keplerian "a e i raan aop m" (m or km, rad or deg), equinoctial "p f g h k l0" (m or km, rad or deg for l0); a bare number is in SI units (m, m/s, rad), a unit is a suffix of its number (km, km/s, deg): "6800km 0.001 51.6deg 0 0 0"; tle: --orbit "<line 1>" --orbit "<line 2>" (Required)
  --center <body>                             Centre of motion: a NAIF identifier or a name SPICE knows; not given for a TLE
  --epoch <epoch>                             Epoch of the orbit: an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused; not given for a TLE
  --frame <frame>                             Frame of the orbit: ICRF (or GCRF, the same axes) or a frame of the library or of the loaded kernels; not given for a TLE
  -K, --kernels <path>...                     A kernel, a meta-kernel or a directory of kernels; repeatable, loaded in order after the paths of the environment variable ASTRO_KERNELS (separated by the path separator of the platform)
  --eop <file>                                An IERS finals2000A file of Earth orientation parameters (finals2000A.all, .data or .daily): the body-fixed frame of the Earth becomes the ITRS of its parameters instead of SPICE's ITRF93; the file of the environment variable ASTRO_EOP by default
  --begin <epoch>                             Start of the propagation: an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused (Required)
  --end <epoch>                               End of the propagation, in the same forms (Required)
  --step <step>                               Step of the SPK and the CK written: [d.]hh:mm:ss[.f], or a number and s, min, h or d (Default: 60s)
  --verbose                                   Write the trace of an error after its message
  --format <text|csv|json>                    Output format: text (default), one line per field of what was written, with its units, then the option that loads it; csv, a header of field names with their unit, then one row; json, one object of the same fields, the paths absolute
  --integrator <rk78|vv>                      Integrator: rk78, RK7(8) at 1e-9 (default), or vv, Velocity-Verlet at 1 s
  --drag                                      Atmospheric drag, about the Earth or Mars
  --srp                                       Solar radiation pressure
  --atmosphere <nrlmsise00|standard>          Atmosphere of the Earth for --drag: nrlmsise00, NRLMSISE-00 at nominal space weather (default), or standard, the U.S. Standard Atmosphere 1976; Mars takes its standard atmosphere
  --degree <degree>                           Degree of the geopotential of the Earth (EGM2008), 10 by default, 100 at most
  --mass <mass>                               Mass of the spacecraft, kg (Default: 100)
  --area <area>                               Cross-sectional area of the spacecraft, m2 (Default: 1)
  --cd <coefficient>                          Drag coefficient (2.2 by default)
  --body <body>...                            A celestial body whose gravity acts as a third body, in addition to the centre: a NAIF identifier or a name SPICE knows; repeatable
  -h, --help                                  Show help message
```
