# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

IO.Astrodynamics.Net is a .NET 10 astrodynamics framework for orbital mechanics calculations, ephemeris computations, and space mission planning. It consists of:

- **IO.Astrodynamics**: Core framework library with orbital mechanics algorithms
- **IO.Astrodynamics.CLI**: Command-line interface tool (`astro`) for astrodynamics operations
- **IO.Astrodynamics.Tests**: Unit tests using xUnit framework
- **IO.Astrodynamics.CLI.Tests**: CLI tests
- **IO.Astrodynamics.Performance**: Performance benchmarking using BenchmarkDotNet

## Key Commands

### Build
```bash
dotnet build IO.Astrodynamics.sln
```

### Test
```bash
# Run all tests (the LongValidation category is skipped unless IO_ASTRODYNAMICS_LONG_VALIDATION=1)
dotnet test

# Skip the Validation category (goldens, heavy validations; the CI runs it on Linux only)
dotnet test --filter "Category!=Validation&Category!=LongValidation"

# Run specific project tests
dotnet test IO.Astrodynamics.Tests/IO.Astrodynamics.Tests.csproj
dotnet test IO.Astrodynamics.CLI.Tests/IO.Astrodynamics.CLI.Tests.csproj

# Run with coverage, as coverage.yml measures it (Microsoft.CodeCoverage, #868), then its figure
dotnet test IO.Astrodynamics.Tests/IO.Astrodynamics.Tests.csproj --filter "Category!=LongValidation" --collect "Code Coverage" --settings coverage.runsettings --results-directory coverage-results
python3 ../tools/ci/coverage-summary.py coverage-results coverage-report local

# Run a single test by fully qualified name
dotnet test --filter "FullyQualifiedName~IO.Astrodynamics.Tests.ClassName.TestName"

# Run tests matching a pattern
dotnet test --filter "DisplayName~TLE"
```

### CLI Tool
```bash
# Build and run the CLI
dotnet run --project IO.Astrodynamics.CLI -- [command]

# Install CLI globally
dotnet tool install --global --add-source ./IO.Astrodynamics.CLI/bin/Debug IO.Astrodynamics.CLI
```
One grammar for every command (R29 of #668, lot L8; `docs/reference/cli.md`, its help blocks generated and compared by `CliPageTests`): the objects positional, a NAIF identifier or a name SPICE knows (`SpiceApi.TryGetNaifId`), everything else an option (`-K`, after `ASTRO_KERNELS`; `--begin --end --step --epoch --frame --aberration --value`, `--from`/`--as`, `--time-scale`, `--format text|csv|json`, `--verbose`), one value parser (internal `Cli/CliValues`: invariant numbers with an optional unit, steps with a colon or a unit, enumerations by name or description, frames checked once the kernels are loaded), exit code 0, 2 for the input, 3 for the kernels and 1 otherwise (an argument the tool builds a celestial body or item from refusing a barycentre, a Lagrange point or NOTO where it needs a body, #842, and the identifier of a star, 1000000000 and above, #937, with an input error naming the argument and what was given, never a library call; an object whose ellipsoid a window search reads, the target of the illumination search and an ellipsoid of the occultation search, refused under its argument when it is not a celestial body SPICE names with radii, and an illumination target without a GM, #942, and a `--center` the library refuses reported under `--center`, #943), each error on one line of the standard error, and each warning, which changes no exit code (`propagate`'s periapsis below the polar radius of its centre, its start below it refused with exit code 2, #1032, decided by S. Guillet, 2026-12-20), nothing but the data on the standard output; one output contract on every command (#1036, #1039, #1035, #1038, #1037, #1041, decided by S. Guillet, 2026-12-20; internal `Cli/CliOutput`): one list of fields per kind (`Column`, `Layout<T>`: the field name with the suffix of its SI unit, the label, the unit) writes the three formats, text one `Label (unit) : value` per field joined by two spaces (`celestial-body-info` and the window searches keep their text; `propagate` its two lines of 13.0.0, then one line per field and `Load with : -K <export directory>`, its record the spacecraft, the window its kernels cover in the scale of `--begin`, the step and the absolute paths from the export's own layout, internal `CosmographiaExporter.ExportName`, `CatalogPath` and the four kernel paths; `time-converter` the form of `--as iso|jd|seconds`, `-j -e -d` its aliases, its csv and json the record `scale`, `iso`, `jd`, `seconds_from_j2000`, null where a form cannot state the instant, and a form given to `--format` an input error naming `--as`), csv a header then one line per row, json an array of compact objects one per line streamed as read (`[]` when empty) or one indented object for a record, each real its round-trip text in the three, NaN and infinities `null` and an empty field; an empty search `No window found from <begin> to <end>.` in text; a failed row command leaves the rows before the error and an unterminated json array; `OutputContractTests` checks every command and format and, by reflection, that no command escapes it; the tests run the tool through `Program.Run(args, out, err)` (`CliRun`). Every command resolves its frame arguments by one rule (internal `Helpers.ResolveFrame`, #657): `new Frame(name)`, for which ICRF, GCRF and J2000, in any case, are `Frame.ICRF`, printed `GCRF` about the Earth and `ICRF` elsewhere (#1105). `--eop <file>` (after `ASTRO_EOP`) on `celestial-body-info`, `sub-point`, `orientation` and `propagate` sets the Earth orientation parameters of the run, the Earth's frame then the ITRS, `Program.Run` clearing the setting before and after each run, a missing or malformed file exit code 2, `--frame ITRF93` still SPICE's (#994). `propagate` runs with the library's defaults (choice 12 of #668: RK7(8) at 1e-9, Cd 2.2, NRLMSISE-00 with `--drag`), its `--step` (60 s by default) the step of the SPK and the CK it exports over the window (#955, C10: the output step of the propagation before 12.0.0); `--integrator vv --step 1s --cd 0.3` (with `--atmosphere standard` for a run with `--drag` about the Earth) gives the run of 10.x.

## Architecture

### Core Components

**Native Interop Layer (IO.Astrodynamics/SpiceApi.cs)**
- P/Invoke wrapper around native SPICE toolkit (NASA's CSPICE)
- Platform-specific libraries: `IO.Astrodynamics.dll` (Windows), `libIO.Astrodynamics.so` (Linux)
- Thread-safe access through lock synchronization
- Native error propagation: `ReadOrientationProxy`, `ReadEphemerisProxy` and the five `FindWindows*` proxies of the CSPICE window searches (fourth round of #668; before, they dropped SPICE's error and returned no window) return `bool`; on failure, `GetLastErrorProxy()` retrieves the thread-local error message, `GetLastErrorShortProxy()` and `GetLastErrorLongProxy()` SPICE's short and long messages (empty when the failure is not SPICE's), and `SpiceApi` throws `SpiceException` (`IO.Astrodynamics.Exceptions`, an `InvalidOperationException` with `ShortMessage` and `LongMessage`) for SPICE's error, `InvalidOperationException` otherwise (R03 of #668); the six exports .NET never called (`LaunchProxy`, `TDBToStringProxy`, `UTCToStringProxy`, `ConvertTDBToUTCProxy`, `ConvertUTCToTDBProxy`, `ConvertStateVectorToEquatorialCoordinatesProxy`) are removed; SPICE prints nothing on the standard output (`errprt_c` NONE, #727); a CSPICE window search returns every window of its native cell, 10000, more throwing `InvalidOperationException` with the long message of SPICE's `SPICE(WINDOWEXCESS)`, "Window has size, 20000, cardinality 20000. Cannot insert an additional interval into the window." (#653; before, the first 1000 silently), and the window reads of `ReadEphemeris` and `ReadOrientation` are at start + i·step in the time frame of the window start, exact, in buffers of their size (#563)
- The element conversions and the TLE proxies (`ConvertConicElementsToStateVectorProxy`, `ConvertEquinoctialElementsToStateVectorProxy`, `ConvertTLEToStateVectorProxy`, `GetTLEElementsProxy`) catch their C++ exceptions and return a NaN result with the message (the exception's, then SPICE's) for `GetLastErrorProxy()` (#711; before, a centre SPICE does not name ended the process and a centre without a GM gave a zero state); `ConvertConicElementsToStateVectorAtEpochProxy` returns the NaN state with SPICE's message on a failed `conics_c`, nothing left pending; the internal `SpiceApi.ConvertConicElementsToStateVector` (an ellipse) and `ConvertEquinoctialElementsToStateVector` (the ten raw conversions of `SpiceApi` are internal since 11.0.0, R04 of #668: use `Tle.ToStateVector`, `ToKeplerianElements`, `ToStateVector` and `AtEpoch`) throw `ArgumentException` for a centre that is not a celestial body SPICE names, `InvalidOperationException` with SPICE's message for one without a GM; the conversions throw `ArgumentException` for elements outside the domain of `EQNCPV` (a ≤ 0, e > 0.9) or `CONICS` (a periapsis radius not finite and above 0: an a (1 − e) that overflows; osculating elements of the wrong sign of a throw at their construction, #738, mean elements of e ≥ 1 from a mean motion in `FromOMM`, #759), `ArgumentOutOfRangeException` (`gm`) for a given GM not finite and above 0, and `InvalidOperationException` for an observer whose GM is not; a TLE read before its kernels throws SPICE's message and works once they are loaded. A failed `bool` proxy leaves SPICE reset, `ReadOrientationProxy` reporting SPICE's message (no CK, an unknown frame, no clock) instead of "No orientation found", which stays for a read outside the coverage (#712); a CK segment without angular velocity, which `ckgpav_c` skips, is read by `ckgp_c` with a zero angular velocity (#714), and the read follows the segment of highest priority `ckgp_c` reads in a fresh process, `ckgpav_c`'s rate only when that segment holds one, whatever an earlier search with angular velocity (`ckgpav_c`, a `TransformFrame` to the spacecraft's CK frame) left in CSPICE's re-use interval (#724, decided by S. Guillet, 2026-11-18)
- #714: every proxy that reports through `GetLastErrorProxy()` clears it when it starts, and a SPICE error with no long message is reported by its short one; `Propagate2BodiesProxy` and `ConvertStateVectorToConicOrbitalElementProxy` activate the error management and return a NaN result with SPICE's message (before, a first native call aborted the process, otherwise the stack's contents came back), and `TransformFrameProxy` a NaN rotation with SPICE's message (before, the zero quaternion with none); the internal `SpiceApi.Propagate2Bodies` and `ConvertStateVectorToConicOrbitalElement` throw `ArgumentException` (`stateVector`) for a state not finite, `ArgumentOutOfRangeException` (`gm`) for a given GM not finite and above 0, `InvalidOperationException` naming `BODYnnn_GM` for an observer's GM that is not, and `InvalidOperationException` with SPICE's message for a state SPICE rejects; `SpiceApi.TransformFrame` appends SPICE's message to the frames and the epoch; the element conversions throw `ArgumentException` for elements that are not finite, and return, as `Propagate2Bodies` and `ConvertStateVectorToConicOrbitalElement`, the observer and frame instances of their input, built after the SPICE lock (#725, #664: before, a new `CelestialBody` read from the kernels under the lock); `CelestialBody(int)` throws "CelestialItem id<id> can't be read:" before reading the name of a body without a GM, so the message is the same on every run
- The kernel writers and loaders (`WriteEphemerisProxy`, `WriteOrientationProxy`, `LoadKernelsProxy`, `UnloadKernelsProxy`) catch their C++ exceptions and keep SPICE's message for `GetLastErrorProxy()` (#706; before, an exception ended the process); `SpiceApi.WriteEphemeris` throws `ArgumentException` (`stateVectors`) for fewer than three states, several frames or a centre that is not a celestial body or that SPICE does not name (#714); every writer first unloads, as `UnloadKernels` does, a target `LoadKernels` loaded, then every other load of the file SPICE holds (a meta-kernel's), under the writer's path or an absolute name whose symbolic links resolve through it, so the replaced file's data are not read again under those names and `GetLoadedKernels` no longer lists them; a hard link and the file a link given to the writer names keep what they name, and a relative name other than the path (a meta-kernel's) is not found (review of #706); the new file is left unloaded, and so do the text kernel writers (`Clock.Write`, `SpacecraftFrame.Write`, `Instrument.WriteFrame`, `Instrument.WriteKernel`, `Site.WriteFrame`, `SiteFrame.Write`, synchronous since decision 78 of #668, the `Write*Async` of 10.x renamed) since decision 103 of #668; `KernelHeldProxy` (internal `SpiceApi.HoldsKernelFile`) reads by the same rule whether SPICE holds a file, a meta-kernel's included, unloading nothing (decision 102 of #668, a native change for a technical reason: the registry of `SpiceApi` does not list a meta-kernel's files), for `Spacecraft.WriteKernels` and `CosmographiaExporter.ExportAsync`, which refuse to replace a file or a directory SPICE holds (decisions 80 and 103)

**Data Provider Pattern**
- `IDataProvider` interface, in domain types since 11.0.0 (R04 with R20 of #668; `ILocalizable.GetEphemeris` and `SpiceApi.ReadEphemeris` return the `StateVector` too, and `CelestialItem` and `Site` read in ICRF without correction by `GetEphemeris(epoch, observer)` and `(window, observer, step)`): `FrameTransformationToIcrf` a `StateOrientation`, `GetEphemeris` a `StateVector`, `GetCelestialBodyInfo` a `CelestialBodyInfo` (public sealed record, SI values; the interop structs of `IO.Astrodynamics.DTO` are internal), with implementations:
  - `SpiceDataProvider`: Default, uses SPICE kernel files
  - `MemoryDataProvider`: In-memory for testing; a read is the difference of its stored states in ICRF (between its entries the 8-point Lagrange interpolation of the nearest states, a near-coincident pair's farther state left out as for a spacecraft's tables, #742, #859, and a balanced stencil where the 8 nearest amplify the states' errors by more than 32, #861; the bounds of a read the first and last epochs of the entries, kept by each add, and the sorted states and orientations built at the first read after an add, so a read enumerates no entry, #922) rotated into the frame asked (ICRF, ECLIPJ2000, TEME, CIRS and TIRS known without stored orientations; `AddStateOrientationToIcrf` throws `ArgumentException` for ICRF under its three names, TEME, CIRS, TIRS and the name ITRS, #744, #340), and an aberration other than `None` throws `NotSupportedException` (#559); an identifier of 1000000000 and above, a star's, is refused by `GetCelestialBodyInfo` (`ArgumentException`, `naifId`, the message of `SpiceDataProvider`) and its record by `AddCelestialBodyInfo` (`celestialBodyInfos`, nothing stored) (#931)
- Configured via `Configuration.Instance.SetDataProvider()`, read by `Configuration.Instance.DataProvider` (public, read only, 11.0.0); an object the caller builds reads the provider set when it is built, a static body the provider of its first read, a static SPICE `Frame` (`Frame.ICRF`, `Frame.ITRF93`, ...) the provider of the process at each transform (structuring choice 1 of #668; the table of `docs/reference/spice-api.md`); the observer of `SpiceApi.ReadEphemeris` by identifiers is kept per identifier while the provider is the same `SpiceDataProvider` and the kernel pool keeps its generation, the states of one generation sharing one `Observer` instance, bit for bit, another provider building it at every read (#975); a frame name SPICE does not know throws `ArgumentException` with SPICE's error as inner exception on `TransformFrame`, `ToFrame`, the ephemeris reads, `ReadOrientation` and CSPICE's coordinate, illumination, occultation and field-of-view searches, naming the frame's parameter in the public call (none for the frame of the instance or of the state), a coverage gap of a known frame `InvalidOperationException` (R25 of #668)
- The static objects of `Barycenters`, `PlanetsAndMoons` (`EarthBody`, `MoonBody`) and `Stars` (`SunBody`) read the provider at the first read of a member that needs its data, not in their type initializer; a read the provider cannot answer throws its exception and is retried at the next read, on the provider set at that time, and so does a read whose provider gives a GM not finite and above 0 (+Infinity too since #940) or, for a body, radii of 0 (SPICE before `LoadKernels`), with `InvalidOperationException` naming the missing variable (third round of #668); once read, an object keeps the provider it read its data from, for its data and its ephemeris; on SPICE its data are read again at the first read after each `LoadKernels` or `ReloadKernels` that hands SPICE a file (a repeated load hands it nothing, R01 of #668) and each `UnloadKernels` or `ClearKernels`, data equal to those held keeping the instances held (third round of #668)

**Key Namespaces**
- `IO.Astrodynamics.Body`: Celestial bodies, spacecraft, instruments; the sub-observer point and the ground track of every `ILocalizable` (`SurfacePoints.SubObserverPoint(target, epoch, method, aberration, datum)` and `GroundTrack(target, window, step, …)`, `SubPointMethod` `NearPoint` or `Intercept`, a `SurfacePoint`; #996, design PR #1004, decided by S. Guillet, 2026-12-17): `subpnt_c`'s point on the shape of the target (internal `Surface/SubPointGeometry`, Eberly's near point, triaxial), its coordinates and the observer's altitude on the datum, the target at the light time of the point (internal `SurfaceLightTime` of #999) with the stellar aberration of +S on the line of sight, within 3.1 mm of `subpnt_c` with LT and CN and 1.6 cm with +S (`tools/subpoint_reference`), the track at `window.Sample(step, includeEnd: true)`, the planetocentric `SubObserverPoint(target, epoch, aberration)` of `CelestialItem` and `Site` unchanged, its light time the observer read from the target (0.18 to 1.3 km from `subpnt_c` with a correction); see `docs/reference/celestial-bodies.md#sub-observer-points-and-ground-tracks`; `Spacecraft.WriteKernels(directory, window, step)` writes the clock, frame, instrument, SPK and CK kernels of a propagated spacecraft into one directory, the SPK and the CK over the window at the step (`WriteEphemeris(file, window, step)`, `WriteOrientation(file, window, step)`, #955 C10: the trajectory read at `window.Sample(step, includeEnd: true)`, the states before and after each impulse added, no default step, a window outside the trajectory `ArgumentOutOfRangeException` naming `window`; `WriteKernels(directory)` removed, and `WriteEphemeris(file)`/`WriteOrientation(file)` write the tables and the attitudes added by hand only, `InvalidOperationException` on a spacecraft that holds a solution), each byte for byte its writer's, and loads them each by its own path, the sealed `SpacecraftKernels` it returns (`Clock`, `Frame`, `Ephemeris`, `Orientation`, `Instruments` of `InstrumentKernelFiles`, `IsLoaded`) unloading exactly those at `Dispose`; every check before anything is written, created or loaded, `InvalidOperationException` (kernel-backed, no stored state or writable arc, no attitude, a name SPICE or a file system cannot take, a directory inside a loaded one, a file SPICE holds, a body or frame name a loaded set of another call defines under another id, #825, or a body code or frame id under another name, #870, a frame or instrument kernel of the directory that defines another object than the call would write in its place, #869, another text kernel a load of the directory reads that defines a name or code of the set otherwise, #873, decided by S. Guillet, 2026-12-05, another file of it, whatever its name, that is a clock kernel of the spacecraft's NAIF id, an SPK whose segments cover its NAIF id or a CK whose segments cover its CK frame id, read from the DAF summaries in managed code, a copy of the set's included, #916, decided by S. Guillet, 2026-12-07), a path longer than SPICE takes `ArgumentException` (R14 and decisions 78 to 81 of #668; `docs/reference/spacecraft.md#the-kernels`); the exceptions of the reads and the writes follow one table (decision 81, `docs/reference/spacecraft.md#the-exceptions-of-the-reads-and-the-writes`); where CSPICE cannot read a pair, the reference-body path (internal `CelestialItem.ApparentStateFromReferenceBody`) corrects as `spkaps` (#491) and rotates to a non-inertial frame at t ∓ lt of the frame's centre, as `spkezr_c` (#593, `SpiceApi.NonInertialFrameCenter`, the native `GetFrameInfoProxy`; a centre that is a third object, a site from coordinates or a managed spacecraft included, read as that path reads it); a site built from coordinates as a target takes it for every observer with a correction, as `spkcpt_c` (#489); where CSPICE reads the pair in a frame only the library holds (TEME, CIRS, TIRS, a site or spacecraft frame of the library), the J2000 read is rotated by the same frame-centre rule (#739)
- Window searches (R15 and R16 of #668, lot L6): on the observer, one options record per kind (`WindowSearches.FindDistanceWindows`, `FindCoordinateWindows`, `FindOccultationWindows` on any `ILocalizable`, `Site.FindHorizontalWindows`, `Site.FindIlluminationWindows`, `Instrument.FindFieldOfViewWindows`, the static `GeometryFinder.FindWindows`; `WindowSearchOptions`, `OccultationSearchOptions`, `FieldOfViewSearchOptions`, `Step` required but for the library's occultation search of a propagated or TLE spacecraft about the front body, decision 106), each returning an `IReadOnlyList<Window>` labelled in the scale of the search window's start; the searches on the target removed outright, the six raw `SpiceApi` searches kept (TDB labels); `Window.Contains`, `Hull`, `TryMerge`, `TryGetIntersection` and `Sample` (`Merge` and `Intersects(Time)` removed), and `WindowList` (`IntersectWindows`, `UnionWindows`, `ExceptWindows`, `ComplementWithin`, `TotalDuration`), the algebra of CSPICE's `wn*`; see `docs/reference/sites.md#window-searches`, `docs/reference/occultations.md` and `docs/reference/time-and-windows.md#window-lists`
- `IO.Astrodynamics.Surface`: sites, and the surface points of #999: `CelestialBody.Intercept` (CSPICE's `sincpt_c`, `ELLIPSOID`, a `SurfacePoint` or null on a miss, the body at the light time of the point), `Instrument.BoresightIntercept` and `GetFootprint` (`Footprint`), `CelestialBody.GetIllumination` and `SurfacePoint.GetIllumination` (`ilumin_c`, `SurfaceIllumination`); the point on the shape, its coordinates on the datum (#995); see `../docs/reference/surface-points.md`
- `IO.Astrodynamics.OrbitalParameters`: State vectors, Keplerian elements, TLE, mean/osculating elements; `ToFrame` and `RelativeTo` typed as a `StateVector` on a `StateVector`, `ToPlanetodetic()` the geodetic coordinates of a state on its observer's ellipsoid in one call (R20 of #668; the coordinate records take the `CelestialBody` and camelCase constructor parameters (`longitude:`), `Equatorial.FromRightAscensionDeclination` in place of the constructors of two angles, `AtmosphericContext.FromPlanetodetic(planetodetic, epoch)`); equality is value equality within one concrete type (values, the perigee radius of the parabolic band included, observer NAIF id, epoch as an instant, frame, `ElementsType`), computing no state, never throwing, with a hash code of the same values (#475): a set and its own state are different, compare `ToStateVector()` to compare two orbits
- `IO.Astrodynamics.OrbitalParameters` (TLE; `OrbitalParameters.TLE` before 11.0.0): Two-Line Element sets and OMM support
- `IO.Astrodynamics.Ccsds` (OMM; `CCSDS.OMM` before 11.0.0): CCSDS Orbit Mean-elements Message support (read/write/validate/convert); a numeric value NaN or ±Infinity throws `OmmParseException` naming its keyword (#708); `TleParameters` and `CovarianceMatrix` refuse a non-finite value with `ArgumentOutOfRangeException` naming the parameter (#717), and `CovarianceMatrix` a term whose value in m², m²/s or m²/s² (times 1e6) is not finite (#729); `Omm.ToTle` throws `InvalidOperationException` naming `MEAN_MOTION` above the 99.99999999 rev/day of its TLE field (#729: a TLE whose mean motion was the text `Infinity` above 2.86e307 rev/day) and `ECCENTRICITY` of 1 or more (#759: written 0.9999999 before); a negative revolution number names `revolutionNumberAtEpoch` (#734); a date outside the two CCSDS forms (`yyyy-mm-ddThh:mm:ss[.d…][Z|±hh:mm]`, `yyyy-dddThh:mm:ss…`) throws `OmmParseException` (#619); a date in a UTC leap second (`23:59:60.f` on its eve, under `TIME_SYSTEM = UTC`) is read as its instant, `GetEpoch()` in TAI, `Epoch` the second before, written `23:59:60.fffffff`, and `ToTle` refuses such an epoch (#616)
- `IO.Astrodynamics.Ccsds` (OPM; `CCSDS.OPM` before 11.0.0): CCSDS Orbit Parameter Message support (read/write/validate/convert); a numeric value NaN or ±Infinity throws `OpmParseException` naming its keyword, and the four angles of `OpmKeplerianElements` are in [-360, 360), the schema's `angleRange` (#708); `OpmStateVector`, `CovarianceMatrix` and the ΔV of `OpmManeuverParameters` refuse a non-finite value with `ArgumentOutOfRangeException` naming the parameter (#717), and `OpmStateVector` and `CovarianceMatrix` a value whose value in SI units (times 1000 or 1e6) is not finite, which the reader reports naming the keyword (#729); a date outside the two CCSDS forms throws `OpmParseException` (#619)
- `IO.Astrodynamics.Ccsds` (CDM; `CCSDS.CDM` before 11.0.0): CCSDS Conjunction Data Message support (read/write/validate, `EncounterCase.ToCdm()`; `Cdm.ToStateVector(role)` and `Cdm.ToEncounter(hbr)`, the encounter at the CDM's TCA from its states, its Pc `CollisionProbability.Of` of them bit for bit, decision 110 of #668; a UTC `Time` beside each `DateTime` of the records, R19 of #668; `Cdm.Save` and `ToXml` write the root, `cdm` or the wrapping `ndm`, in no namespace with `xmlns:ndm` on it and every element below it under the prefix `ndm`, the qualified form of CCSDS 508.0-B-1 Cor. 2 §4.3.3 that the SANA master accepts, #615; `ToCdm` writes the probability with a comment that names it, the expected number of collisions, and no `COLLISION_PROBABILITY_METHOD` unless the options give one, and refuses a single-covariance maximum Pc, #618, #1137; a `CD_AREA_OVER_MASS`, `CR_AREA_OVER_MASS` or `SEDR` below 0 is read with a warning and refused in a write, #1138; an enumerated keyword whose value is not one of its own throws `CdmParseException` naming it, the `FormatException` of the enumeration as inner exception, fourth round of #668; a numeric value NaN or ±Infinity throws `CdmParseException` naming its keyword, and so does a value in km or km/s that overflows in m or m/s, #708, a value with a comma, #717, a `lengthTypeUO` length (`MISS_DISTANCE`, `RELATIVE_POSITION_R/T/N`, `SCREEN_VOLUME_X/Y/Z`) with units other than m, and a date outside the two CCSDS forms, #619; every real value of the CDM records refuses NaN and ±Infinity at init with `ArgumentOutOfRangeException` naming the property, and `CdmCovarianceMatrix` copies its covariance `Matrix` in and out, #717, and refuses one that is not 6×6 with `ArgumentException` naming `StateCovarianceRtn`, #730)
- `IO.Astrodynamics.Ccsds` (OEM, 13.4.0): CCSDS Orbit Ephemeris Message support (`Spacecraft.ToOem(window, step, options)`, `Oem.GetStateVector(epoch)`, `OemSegment.ToStateVectors()`, the verb set of the other messages), in `GCRF` about the Earth and `ICRF` about another body unless `OemExportOptions.ReferenceFrame` names a frame; the OEM and the CDM are read and written in the text form too (`ToKvn`, `CcsdsWriteOptions.Format`); `docs/reference/oem.md`
- `IO.Astrodynamics.Maneuver`: Lambert solvers, launch windows, maneuver planning, attitude maneuvers, IAttitudeTarget system (orbital direction targets, celestial attitude targets)
- `IO.Astrodynamics.Frames`: Reference frames and transformations, including the CIO-based IAU chain (IAU 2006 precession with IAU 2000B nutation) exposed as `Frame.CIRS` and `Frame.TIRS` (`Frame.GCRF` is `Frame.ICRF`, one object, #1105; `CirsFrame`, `TirsFrame`, `Iau2006Model`, `IEarthOrientationParameters`), and the ITRS, `new ItrsFrame(eop)`, TIRS turned by the polar motion of IERS Bulletin A that `IersEarthOrientationParameters` reads from a `finals2000A` file the application supplies, routed by its type only, not by the name ITRS (#340); with `Configuration.Instance.SetEarthOrientationParameters(eop)` that ITRS is the body-fixed frame of every Earth, read at each access (#994; `docs/reference/frames.md#the-body-fixed-frame-of-the-earth`); a frame of the chain built with Earth orientation parameters other than `NullEop` (`new CirsFrame(eop)`, `new TirsFrame(eop)`, `new ItrsFrame(eop)`) is the IERS conventional rotation, IAU 2006/2000A with the celestial pole offsets `GetDX`/`GetDY` of its provider, and the reader adds the sub-daily ocean-tide and libration terms to x_p, y_p and UT1 and refuses a `finals.all` file (#993); without data, IAU 2006/2000B bit for bit, and the managed TEME of SGP4, `Frame.TEME` (`TemeFrame`, Vallado et al. 2006: Q(t)ᵀ · Rz(ERA − GMST82), quasi-inertial, no kernel; a frame named TEME is routed to it, #451); a frame named TEME, CIRS or TIRS, in any case, is routed to `Frame.TEME`, `Frame.CIRS` or `Frame.TIRS` by both data providers, the ephemeris reads and `SpiceApi.TransformFrame`, which composes such an end through ICRF (#656); a frame keeps the orientation of its last epoch only, not one per epoch, and the attitude API (`AddStateOrientationToIcrf`, `ClearStateOrientations`; the list readers removed by #955, C9) is `SpacecraftFrame`'s (#541)
- `IO.Astrodynamics.TimeSystem`: `Time`, a calendar in a `TimeScale` (TDB, TT, TAI, UTC, GPS), the scale a required argument (R24 of #668: no frameless constructor, no `Time(string)`, no `ITimeFrame`, no local time; a `DateTime` of kind `Local`, or `Utc` with another scale, throws); `Parse`/`TryParse`/`ISpanParsable` on one grammar (ISO 8601 or day of year, then `Z`, an offset or a scale tag; `JD n TAG`), an untagged string refused unless `Parse(s, scale)` names its scale, a tag of another scale than `scale` refused, a UTC leap second (`23:59:60.f` UTC on the eve of one of the table) read as its instant in TAI and any other second 60 refused (the leap-second label rule of #616, `docs/reference/time-and-windows.md#a-utc-label-inside-a-leap-second`); `ToString` writes TT as TT, `IFormattable` a custom `DateTime` format then the tag (standard formats and zone specifiers refused); two times are equal when they are the same instant, whatever their scales, `Equals`, `==` and `GetHashCode` following `CompareTo` by the TAI ticks, and so does `Window` equality, by its ends (#512); `Window.Sample(step, includeEnd = false)` gives the lazy points start + i·step at or before the end, the grid of every window read (`GetEphemeris`, `Star.Propagate`, `SpiceApi.TransformFrame`, which reads the end on the grid since lot L6, #781); `EqualsExact` and `Time.ExactComparer` compare the labels (calendar and scale); a test of a label uses the tests' `LabelAssert`, not `Assert.Equal`
- `IO.Astrodynamics.Propagator`: PropagatorBase, CentralBodyPropagator, PropagationSegment, PropagationSolution, AcceptedStep
- `IO.Astrodynamics.Propagator`: `PropagationOptions` (R06 of #668, lot L4), the settings of a propagation as values (integrator, third bodies, forces, the central body's geopotential and atmosphere as fallbacks, the covariance, null for Auto: the cost of an explicit request for a covariance given at the window start, `CovariancePropagationOptions.None` turning it off, decision 17 of lot L4), taken by `Spacecraft.Propagate(window, options)`, `CentralBodyPropagator(window, spacecraft, options)`, `Scenario.Simulate(options)`, `PropagationTask(spacecraft, window, options)` and `MonteCarloConfiguration.Propagation`; the resolved settings on `PropagationSolution.Options`; a window of zero length throws `ArgumentException` (`window`) at the start of the call on every propagation path, `TlePropagator` included, and in `Scenario.Simulate` whatever the scenario holds, stars alone included (decisions 7, 15 and 18 of lot L4 of #668); see `docs/reference/propagators.md#propagation-options`; the methods that run take a `CancellationToken` last (`Spacecraft.Propagate`, `Scenario.Simulate`, `IPropagator.Propagate`, `BatchPropagator.Propagate` and `MonteCarloPropagator.Propagate`, each with a progress overload for the last two; `BatchOptions` the parallelism alone), read before the re-arm, before each segment and by both integrators at each accepted step, never after the last segment; a stopped run leaves the spacecraft re-armed and partial, its fuel and maneuvers advanced up to the stop (R28 of #668, lot L4), an attitude counted only once the run reached its activation (#794, decision 44 of #668), and a run that throws after its re-arm the same way (O2 of step 3 of #850), except a stopped `TlePropagator` run, which changes nothing, since it re-arms the spacecraft once every sample is computed and stores nothing on it (#955) (decision 19 of lot L4, the rule since decision 38 of #668); the `PropagateAsync` and `SimulateAsync` members are removed and the propagators are not `IDisposable`; see `docs/reference/propagators.md#cancellation`
- `PropagationOptions.CarryInitialState` (13.8.0, false by default): a state dated inside the window (a CDM's) propagated from its own date, its past and its future in one solution; the state is that of the object without its plan; RK7(8), no process noise, 1e-10 a week away (#1118; `docs/reference/propagators.md#a-state-inside-the-window`)
- `Spacecraft.PropagateBackward(start, options)`: the state carried back in time to prepare a run forwards (a CDM's state is dated of the closest approach); RK7(8), no plan, no process noise, the spacecraft unchanged, 1e-11 for a round trip (#1110; `docs/reference/propagators.md#going-back-in-time`)
- `IO.Astrodynamics.Propagator.Integrators`: IIntegrator, Integrator (abstract), VVIntegrator (Velocity-Verlet), RK78Integrator (adaptive Prince-Dormand 7(8)); `IntegratorOptions` (closed), `RK78IntegratorOptions` (steps as `TimeSpan`, `FixedStep`; `Default` the integrator of `new RK78Integrator()`), `VVIntegratorOptions` (`Step` 1 s); RK7(8) at `RK78IntegratorOptions.Default` on every options entry point given no integrator (R07 of #668: the flag overloads, `CentralBodyPropagatorBuilder`, the flags `PropagationTask`, the factories of `MonteCarloConfiguration`, `Spacecraft.PropagateAsync` and `Scenario.SimulateAsync`, Velocity-Verlet at the output step without one, removed in 11.0.0)
- `IO.Astrodynamics.Propagator.Forces`: Force models (gravitational, atmospheric drag, solar radiation pressure, albedo and thermal radiation pressure, relativistic correction)
- `IO.Astrodynamics.Propagator.Events`: IEventDetector, EventResult, EventAction, CrossingDirection; `ManeuverEventDetector` internal (decision 88 of #668, #802), serving the run that built it only: disarmed when the run ends (completed, stopped or thrown), its `Evaluate` and `HandleEvent` then throwing `InvalidOperationException` (decision 95 of #668) for the calls that start after the end, a call in progress when the run ends completing (decision 98 of #668, no lock: only an integrator that keeps a detector past its `IntegrateSegment` call meets it); it executes its impulse once at most for calls that do not overlap, disarming itself as its `HandleEvent` starts to execute it (an execution that throws included), a later call throwing `InvalidOperationException`, one that skipped the occurrence (`Continue`) staying armed (decision 97 of #668)
- `IO.Astrodynamics.Propagator.Variational`: state transition matrix Φ, sensitivity Ψ to Cd and Cr, and covariance P propagated with the state by RK7(8) (`CovariancePropagationOptions`; off by default on the paths that take them alone, an initial covariance then not propagated; Auto on the options entry points, `PropagationOptions.CovariancePropagation` null: propagated under RK7(8) from a covariance at the window start, an indefinite one throwing; `CovariancePropagationOptions.None` off); Φ, Ψ, P and the extended covariance read from `PropagationSolution` (`GetStateTransitionMatrix`, `GetParameterSensitivity`, `GetCovariance`, `GetExtendedCovariance`, `GetStateVector`); maneuver execution error by `ImpulseManeuver.ExecutionError` (`ManeuverExecutionError`, in `IO.Astrodynamics.Maneuver`; model of Gates); an initial covariance that rounding made indefinite is rejected by the propagation, remediated beforehand by `StateVector.WithRemediatedCovariance()` (the eigenvalue clipping of the conjunction analysis, `CovarianceRemediation`), a defect deeper than −1e-3 of the trace of the correlation matrix in the frame of the state and in its RTN frame refused by both (#443), clipped in the frame of the state where its depth passes there, in its RTN frame and rotated back otherwise. See `docs/reference/covariance-propagation.md`
- `IO.Astrodynamics.Propagator.MonteCarlo`: MonteCarloPropagator, StateSampler, StatisticsAggregator, per-epoch statistics and RSS percentiles
- `IO.Astrodynamics.Ssa`: ConjunctionAssessment (Screen, Analyze, AnalyzeAll, EvaluateAvoidance; the protected `Spacecraft` itself as first argument, `EvaluateAvoidance` an `AvoidanceStudy` of `Options` and `Skipped` lead times, the grid of `AvoidanceSearchOptions` the constraint, one `ConjunctionAnalysisOptions` in `ScreeningOptions.Analysis` and `AvoidanceSearchOptions.Analysis`, R17 and structuring choice 2 of #668), catalogue objects (`TrackedObject` in `IO.Astrodynamics.Body`: `FromTle`, `FromOmm`, `FromState`, its own hard-body radius, NORAD and COSPAR ids and `ObjectType`, NAIF id −100000 − NORAD by default, exported to a CDM under its NORAD number in the SATCAT; R19 of #668), probability of collision, the expected number of collisions of Hall (2021) for every encounter and about any body, and the maximum probability with one covariance (public for two states at TCA: `CollisionProbability.Of`, `FrisbeeMax`; `Foster2D` the 2D one by its name, used by nothing in the library; #1137), encounter quality flags (a window without a close approach: an empty `AnalyzeAll`, the closest window end from `Analyze` and `Screen`, flagged `TcaAtWindowEnd`, on both paths, #621); the covariance at TCA propagated for participants propagated in RK7(8) with an initial covariance (replay of the variational equations, `ConjunctionAnalysisOptions.CovariancePropagation`, on by default, `CovariancePropagationOptions.None` for the covariance held in RTN, null throwing since 11.0.0), its source per participant (`CovarianceSource`, `ParticipantCovariance`) and the non-linearity index, blind to the encounter geometry; `LowRelativeVelocityEncounter` raised below `LowRelativeSpeedThresholdMetersPerSecond` (1 m/s) and at an encounter arc θ = n (R + 3σ_v) / v_rel ≥ `EncounterArcThresholdRadians` (2.5, +∞ off), where a 2D probability is 31 % to 49 % low against a Monte Carlo (#403, decided by S. Guillet, 2026-12-04), which does not touch that of the library since 14.0.0; `EncounterCase` shortcuts (`Tca`, `MissDistanceMeters`, `RelativeSpeedMetersPerSecond`, `ProbabilityOfCollision`, `ToString`), its public `AnalysisOptions` and `Search` (`CloseApproachSearch`), and the trajectory of each participant (`TrajectorySource`) (R17 and R18 of #668, lot L7), the constructors of the result types internal (R17 choice 4); `ReadRangeRateOverWindow = true` throws where the search is sampled; avoidance options propagated numerically from the covariance at their burn, and without it with the force model of the participant's propagation (RK7(8) or Velocity-Verlet), the two-body orbit stated by `AvoidanceOption.Trajectory` (`TrajectorySource`) without one; an option judged on the riskiest approach left after its burn (`PostManeuverEncounter`), the encounter to mitigate beside it (`MitigatedEncounter`), over `AvoidanceSearchOptions.ApproachWindow` (#1093, 13.3.0); `CollisionProbability.ScaledMax`, the greatest Pc a better knowledge could reach (#1094); `AvoidanceOption.FuelAvailableKilograms` the fuel on board at the burn, an option whose fuel exceeds it infeasible, ranked after every feasible one, its trial, on every path, the mass at the burn less the cost, never lighter than the dry mass, payloads and child (no engine: a cost of 0, never infeasible; the two-body trial the dry mass before #838; #801 part 2, decisions 116 to 118 of #668); CDM export of the consider parameters (`CDRG_*`, `CSRP_*`) and of the force model
- `IO.Astrodynamics.Atmosphere`: Atmospheric density, temperature, and pressure models for Earth and Mars
- `IO.Astrodynamics.Math`: Vectors, matrices, quaternions, Legendre functions; `Matrix` is immutable (R26 of #668: the indexer, `With`, `Create`, `Diagonal`, `Identity(n)`; no public `Set`), `new Matrix(double[,])` copies the caller's array (#745), and its public holders (`StateVector.Covariance`, `EncounterState`, `CollisionRisk`, `EpochStatistics`, `CdmCovarianceMatrix`, `Iau2006Model.FrameBias()`) copy it in and out (#722); `Vector3.Dot` is the dot product (no operator `*` between vectors), with the unary minus, `double * v` and `Matrix * v`; the public methods that normalize (`Normalize()` of `Vector3` and `Quaternion`, `Matrix.FromQuaternion`, `TransformCovariance`, `Lerp`, `Slerp`, the axis-angle constructor, `Vector3.To`, the plane normal of the signed `Angle`, `Plane.GetAngle`) throw for a zero or non-finite input and accept every finite non-zero one, scaled outside the ordinary range of its squares (by the power of two of its largest component, `Vector3.To` by its largest component; the ranges in the root `CLAUDE.md`), bit for bit inside it; the vectors of `Angle(Vector3)` and the signed `Angle` are scaled likewise, 0 when zero, NaN when not finite (third round of #668)
- `IO.Astrodynamics.Physics`: Geopotential model reader, coefficients; `GeoidModel`, the undulation of a geoid grid of the ISG 2.0 format the user loads (nothing embedded) and the height above it, H = h − N, on the datum of the coordinates (#998, `docs/reference/geoid.md`)
- `IO.Astrodynamics.Coordinates`: `Planetodetic`, `Planetocentric`, `Horizontal`, `Equatorial`, and the datum of geodetic coordinates (#995, design PR #1002, decided by S. Guillet, 2026-12-17): `ReferenceEllipsoid` (`Wgs84`, `Grs80`, `Of(body)` the shape of a body, its radii; equal by radius and flattening, the name a label), carried by `Planetodetic.Datum` (null: the `CelestialBody.GeodeticDatum` of the body the coordinates are used with, `ReferenceEllipsoid.Wgs84` for the Earth (decided by S. Guillet, 2026-12-17: a site of the Earth from coordinates 0.400 to 0.414 m from the PCK ellipsoid's, a default geodetic search about the Earth the library's, `Of(earth)` the results of before), `Of(body)` for every other body, bit for bit); one rule: coordinates given carry their datum, a member that returns geodetic coordinates takes `ReferenceEllipsoid datum = null` and stamps the datum it computed on, never null (`OrbitalParameters.ToPlanetodetic(datum)`, `Planetocentric.ToPlanetodetic(body, datum)`, `Site.Planetodetic`, `ReferenceEllipsoid.ToPlanetodetic`), so a computed value is not equal to the same doubles without a datum; the shape stays the body's radii (searches, occultations, drag, the altitude of `AtmosphericContext`, whose overload without a body refuses coordinates that carry a datum); `WindowSearchOptions.Datum` for `CoordinateSystem.Geodetic` only (CSPICE's `gfposc_c` on the datum of the shape of the observer body in its frame, the library's search otherwise; any other search `ArgumentException`, `options`); the native layer converts on the body's radii, a site of another datum put on them first (internal `Planetodetic.OnShape`, within 2.4e-8 m); WGS84 against the `pck00011` Earth 0.400 to 0.414 m, the DSN stations from their WGS84 coordinates within 2.85e-6 m of their SPK (`tools/geodetic_reference/datum_ref.c`, `datum_test_ref.c`); see `../docs/reference/sites.md#the-datum-of-the-coordinates`
- `IO.Astrodynamics.Physics`: Geopotential model reader, coefficients; the Earth's magnetic field from the IGRF (#1001, design PR #1005, decided by S. Guillet, 2026-12-17): `GeomagneticModel` (the coefficient table the user loads, `Load`, `Parse`, `TryLoad`, `TryParse`, nothing embedded; `Coverage` 1900 to 2030 UTC for IGRF-14, outside it `InvalidOperationException`; `GetField(position, epoch, datum)` in the Earth's `CelestialBody.Frame`, `GetField(coordinates, epoch)`, `GetDipole(epoch)`; a position below 3485 km refused), `MagneticField` (tesla; north, east, down on the geodetic normal of the datum, null the model's WGS84; at a pole north along the meridian of the longitude; `ToFrame(frame)`; geomagnetic coordinates of the centred dipole) and `GeomagneticDipole`; the epoch the calendar decimal year of its UTC label; `MagneticFields.GetMagneticField` of an `ILocalizable` (an epoch, or `window.Sample(step, includeEnd: true)`) and `WindowSearches.FindMagneticFieldWindows` (`GeometryFinder.FindWindows` of the magnitude, the South Atlantic Anomaly); within 1.2e-10 nT of the independent synthesis of `tools/igrf_reference` on a frozen IGRF-14 table (`Data/Igrf`); see `docs/reference/magnetic-field.md`

**External Dependencies**
- MathNet.Numerics: Linear algebra operations
- Cocona: CLI framework (CLI project only)
- xUnit + BenchmarkDotNet: Testing and benchmarking

### Orbital Elements: Mean vs Osculating

The framework distinguishes between two types of orbital elements using `OrbitalElementsType`:

**OrbitalElementsType Enum**
- `Osculating`: Instantaneous Keplerian orbit at a specific epoch (default)
- `Mean`: Averaged elements used by analytical propagators (TLE/SGP4, OMM)

**Key Concepts**
- **Osculating elements** represent the instantaneous two-body orbit that would result if all perturbations vanished. They can be directly converted to position/velocity (StateVector).
- **Mean elements** are averaged over time to remove short-periodic variations. They require a specific propagator (SGP4/SDP4) to compute actual position/velocity.

**Important Conversion Rules**
1. **Mean elements CANNOT be directly converted to StateVector** - attempting to call `ToStateVector()` on mean KeplerianElements throws `InvalidOperationException`
2. **TLE overrides this behavior** - `Tle.ToStateVector()` uses SGP4/SDP4 propagation internally
3. **ElementsType propagates** through conversions (e.g., mean KeplerianElements → mean EquinoctialElements), `AtEpoch` and `ToKeplerianElements(Time)` included (#463; a TLE's `ToKeplerianElements(Time)` is its osculating SGP4 set, osculating)
4. **A numerical propagation refuses mean initial elements** other than a TLE: `ArgumentException` (`spacecraft`) from every `CentralBodyPropagator` constructor, pointing to `TlePropagator` and `Tle.ToOsculating()` (#463)
5. **The constructors refuse what no conic has** (#476, #481, #726, #738, #759): non-finite elements (`ArgumentException` naming the parameter; the +Infinity semi-major axis of a parabola excepted), a semi-major axis of the wrong sign outside the parabolic band, a (1 − e) ≤ 0 (`ArgumentException`, `semiMajorAxis`), an eccentricity not finite or negative and an equinoctial P or a perigee radius not finite and above 0 (`ArgumentOutOfRangeException`), and from a mean motion (`Omm.ToMeanElements`) an eccentricity of 1 or more (`ArgumentOutOfRangeException`, `eccentricity`: a mean motion defines an ellipse), and one within 1e-6 below 1, as the near-parabolic band from `SEMI_MAJOR_AXIS` (`ArgumentException`, `eccentricity`, #845: the band is defined by a perigee radius and Barker's anomaly, which a mean motion does not give; `ToTle` still writes the message's TLE, which SGP4 refuses); an open orbit has no apoapsis, `ApogeeVector()` and `ApogeeVelocity()` throwing `InvalidOperationException` as `Period()` does, and the periapsis of the band is q P̂ (#737)
6. **Within 1e-6 of e = 1** the anomalies are Barker's and the motion the conic's in universal variables (#753; Barker's law at e = 1 exactly), the semi-major axis, mean motion, state and equinoctial P the conic's (#459, #462, #477, #478); `KeplerianElements.Parabolic(q, …, e = 1)` builds them from the perigee radius q, a = q / (1 − e), +Infinity at e = 1, the constructor taking the six elements with the mean anomaly outside the band only and `FromTrueAnomaly` elements given with ν (R23 of #668: no `trueAnomaly`, `period` or `perigeeRadius` parameter; an `EquinoctialElements` perigee radius only with a non-finite P); `Period()` of an open orbit throws `InvalidOperationException`, SPICE's period included (#663); see `docs/reference/keplerian-elements.md#the-near-parabolic-band`

**Creating Mean Elements from OMM Data**
```csharp
// omm: an OMM of SGP4 mean elements (CCSDS units: rev/day, degrees), as Omm.Load("iss.omm") reads it
// ToMeanElements gives them in SI units, about the centre CENTER_NAME names, in REF_FRAME, at the epoch of TIME_SYSTEM
var meanKep = omm.ToMeanElements();

// The mean motion of the OMM is kept as given, to preserve precision
// when converting back to TLE format
Assert.Equal(OrbitalElementsType.Mean, meanKep.ElementsType);

// This would throw InvalidOperationException:
// var sv = meanKep.ToStateVector();  // ERROR!
```

**Working with TLE**
```csharp
// Parse TLE - elements are mean by definition
var tle = new Tle("ISS",
    "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
    "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

Assert.Equal(OrbitalElementsType.Mean, tle.ElementsType);

// Get osculating state vector via SGP4 propagation
var osculating = tle.ToOsculating();           // At TLE epoch
var osculatingLater = tle.ToOsculating(epoch); // At specific epoch
Assert.Equal(OrbitalElementsType.Osculating, osculating.ElementsType);

// Get mean Keplerian elements (for creating new TLEs)
var meanKep = tle.ToMeanKeplerianElements();
Assert.Equal(OrbitalElementsType.Mean, meanKep.ElementsType);

// NORAD catalog number, decoded from Alpha-5 when applicable
Assert.Equal(25544, tle.NoradCatalogId);
```

**NORAD Catalog Numbers (Alpha-5)**

The catalog number field is 5 characters wide on both lines. The catalog passed 65535 long ago, so
identifiers are `int` everywhere (`ToTle`'s `noradId`, `Tle.Create`) — never `ushort`.

| Range | Encoding | Example |
|-------|----------|---------|
| 0 – 99999 | Plain zero-padded digits | `25544` |
| 100000 – 339999 | Alpha-5: leading letter, `A`=10 … `Z`=33, excluding `I` and `O` | `T5544` = 275544 |
| Above 339999 | Not representable in TLE — use OMM (`NORAD_CAT_ID`, 9 digits) | — |

- `NoradCatalogNumber.Format` / `.Parse` / `.TryParse` / `.IsValid` handle the encoding
- `Tle.NoradCatalogId` returns the decoded numeric value
- Alpha-5 letters count as 0 in the TLE checksum, and SGP4/SDP4 ignores the field entirely
- The element set number defaults to `Tle.DefaultElementSetNumber`, 999, on every path (`Tle.Create`, `TleFitOptions`,
  `Omm.ToTle` without `ELEMENT_SET_NO`; #606)
- Out-of-range identifiers, revolution numbers (> 99999) and element set numbers (> 9999) throw
  instead of being silently truncated: `ToTle` its identifiers before its fit, `TleFitOptions` its numbers at init (#765)
- `Tle.Create` refuses mean elements of e ≥ 1 (`ArgumentException`, `meanElements`, #844) or of an epoch inside a UTC leap second (#616; `ToTle` and `Omm.ToTle` `InvalidOperationException`) and, before any line is written,
  a B* or n̈/6 that is not finite or rounds to 1e9 or more in magnitude, a ṅ/2 that is not finite or rounds to 1 or more,
  and a classification outside `TleClassification` (`ArgumentOutOfRangeException` naming the parameter); `TleFitOptions`
  checks them at init naming the property, `Omm.ToTle` names the keyword (#843); then an epoch whose field (its UTC to
  the 1e-8 day, after the carry) falls outside 1957 to 2056, the years SGP4's `getelm_c` and the reader read back, and a
  mean motion not finite or that rounds to 100 rev/day or more (`ArgumentException`, `meanElements`; for the epoch,
  `ToTle` `InvalidOperationException` before its fit and `Omm.ToTle` naming `EPOCH`; #880, decided by S. Guillet,
  2026-12-05)
- `Tle.Parse`, `ParseAll`, `Load`, `LoadAll`, `TryParse`, `TryLoad` (`IParsable<Tle>`) read TLE text: two- and three-line
  sets mixed, CR/LF, blanks and Space-Track's `0 ` tolerated, a bad set `TleFormatException` at its line and column
- The `Tle` constructor checks every field of the text, and the blank columns between the fields (#950), before any kernel read and throws `ArgumentException` naming
  `line1` or `line2` with a `TleFormatException` (`Line`, `Column`) as inner exception, lines whose catalog numbers
  disagree included (line 2, column 3); a null or blank name is the catalog field as written; `CosparId` (null when
  blank), `Classification`, `ElementSetNumber` and `RevolutionNumberAtEpoch` (0 when blank) read the lines (R21 of #668)

**Mean Motion Precision Preservation**
When converting OMM → KeplerianElements → TLE, mean motion is cached to avoid precision loss from round-trip conversions:
```
OMM: meanMotion = 15.49309423 rev/day
  → Omm.ToMeanElements() keeps the original mean motion
  → MeanMotion() returns cached value (not recomputed from semi-major axis)
  → TLE output: 15.49309423 rev/day (EXACT)
```

**SGP4 model and TLE text**
- SGP4 is CSPICE `evsgp4_c`: Vallado's 2006 code, AFSPC mode, WGS-72 old (KE 7.43669161e-2), no other mode or constants;
  tsince is the TT seconds from the TLE epoch (UTC, exact to the tick) to the instant, whatever its time frame (#599)
- The constructor reads no kernel (R21 of #668): the TLE's Earth reads its data at the first member that needs them, so
  a valid TLE gives its fields, `MeanMeanMotion` (the field of line 2 in rad/s) and `ToOmm` (`MEAN_MOTION` the field as
  written) without kernels, `MeanSemiMajorAxis` and SGP4 throwing `InvalidOperationException` (`BODY399_GM`) before them
  and working once they are loaded; `MeanMotion()` is removed, `tle.MeanMotion()` the osculating one of the base class
  (decision 111 of #668, decided by S. Guillet, 2026-11-26)
- `MeanMotionDot` and `MeanMotionDDot` hold the TLE fields ṅ/2 and n̈/6 (OMM's
  `MEAN_MOTION_DOT`, `MEAN_MOTION_DDOT`); `Tle.Create` writes the UTC of the epoch and the nearest value of each field
  (#479, #480, #600 to #602)
- OPM and OMM epochs are read in their `TIME_SYSTEM` (#485); the writers write a date of kind `Utc` or `Unspecified` as its clock reading in `TIME_SYSTEM`, one of kind `Local` as its UTC under `TIME_SYSTEM = UTC` and throw `ArgumentException` under any other (`CREATION_DATE` always UTC), and the CDM writer takes `Unspecified` as UTC (#617); every date written with the seven fraction digits of the tick, read back to the tick (#748), and `TIME_SYSTEM`, `REF_FRAME` and `MEAN_ELEMENT_THEORY` parsed trimmed, in any case (#749)

**Osculating vs Mean Accessors in TLE**
| Accessor | Returns | Use Case |
|----------|---------|----------|
| `MeanSemiMajorAxis`, `MeanEccentricity`, `MeanMeanMotion` (rad/s, the field of line 2), etc. | Mean elements | Creating TLEs, orbit comparison |
| `SemiMajorAxis()`, `Eccentricity()`, etc. | Osculating (via SGP4) | Physical calculations |
| `ToOsculating()` | Osculating StateVector | Position/velocity calculations |
| `ToMeanKeplerianElements()` | Mean KeplerianElements | TLE creation |

### CCSDS OMM (Orbit Mean-elements Message)

The `IO.Astrodynamics.Ccsds` namespace provides full support for CCSDS Orbit Mean-elements Message format (CCSDS 502.0-B-3, NDM/XML Blue Book).

**Key Classes**
- `Omm`: Main class representing a complete OMM document
- `Omm.Load`, `LoadAll`, `Parse`, `ParseAll`, `TryLoad`, `TryParse`, `Save`, `ToXml`, `Validate`, `IsValid`: the one verb set of the OMM, OPM and CDM, with `CcsdsReadOptions` (`ValidateSchema`, `ValidateContent`, and the validator switches `ValidatePhysicalConstraints`, `ValidateTleRequirements`, `WarnOnMissingOptionalFields`, `bool?`, false on a type without the check throwing) and `CcsdsWriteOptions` (`ValidateContent`, `WrapInNdmContainer`, `Indent`), every check on by default (R22 of #668; the reader, writer and validator classes internal, the `LoadFrom*`, `SaveTo*`, `TryLoadFromFile` and `ToXmlString` of 10.x removed)
- `MeanElements`, `TleParameters`, `OmmMetadata`: Data structures

**Loading and Saving OMM**
```csharp
// Load OMM from file (with optional validation)
var omm = Omm.Load("satellite.omm");

// Access data
Console.WriteLine($"Object: {omm.ObjectName}");
Console.WriteLine($"COSPAR ID: {omm.ObjectId}");  // Format: "1998-067A"
Console.WriteLine($"Mean Motion: {omm.Data.MeanElements.MeanMotion} rev/day");

// Save OMM to file
omm.Save("output.omm");
```

**OMM ↔ TLE Bidirectional Conversion**
```csharp
// OMM to TLE (for SGP4 propagation)
var omm = Omm.Load("iss.omm");
if (omm.IsTleCompatible)
{
    var tle = omm.ToTle();
    var stateVector = tle.ToStateVector();  // Propagate with SGP4
}

// TLE to OMM (for archiving/sharing)
var issTle = new Tle("ISS", line1, line2);
var issOmm = issTle.ToOmm(originator: "My Organization");
issOmm.Save("iss.omm");
```

**COSPAR ID Format Handling**
- OMM uses full format: `"1998-067A"` (9 chars with hyphen)
- TLE uses abbreviated format: `"98067A"` (6-8 chars)
- Conversion is automatic in `ToTle()` and `ToOmm()` methods, for a launch year of 1957 to 2056, the years the two-digit year of the designator holds and `ToOmm()` reads back (the range of the TLE epoch, #880): `ToTle()` refuses an `OBJECT_ID` YYYY-NNNP of another year with `InvalidOperationException` naming `OBJECT_ID` (#945: the `ArgumentException` (`cosparId`) of `Tle.Create` before 11.4.0) and the validator reports it with its information message (`WarnOnMissingOptionalFields`, on by default), one range for both (#917, decided by S. Guillet, 2026-12-07: before, 2057 to 2099 were written as 1957 to 1999 and the validator took 1957 to 2100), and one syntax for both (#938, #939): YYYY-NNNP, trimmed, of four ASCII digits, a hyphen, three ASCII digits and one to three capital letters A-Z, a designator already in TLE form (`20001AB`) written as it is, `1998067A`, `98-067A` and `1998-067-A` written `98067A` as before and reported by the validator (decided by S. Guillet, 2026-12-08), any other text refused by `ToTle()` with the same `InvalidOperationException` and reported by the validator (before, `2020-1A` was written as 2020-201A, `20001AB` refused, and the validator took any letter and a sign or blanks in the launch number); the reader reads every year and every text, and `IsTleCompatible` does not check them
- A TLE without a designator (blank columns 10-17) gives `OBJECT_ID = UNKNOWN`, which `ToTle()` reads back (trimmed, any case) as blank columns, and `Tle.Create` and the fit of `ToTle` take a null or blank `cosparId` (#604); an empty `OBJECT_ID` stays refused (#708), the empty value of #604's decision reaching no public path (closed by S. Guillet, 2026-11-29: the reader keeps refusing it)

**TLE Precision Limitations**
When converting OMM → TLE → OMM, expect some precision loss:
- Angles: ~4 decimal places (TLE format constraint)
- BSTAR: ~6 decimal places
- Mean motion is preserved exactly (cached internally)
- NORAD catalog ID is preserved exactly, including Alpha-5 identifiers

**TLE Capacity Limitations**
`ToTle()` throws `InvalidOperationException` rather than truncating when an OMM field is too wide
for its TLE counterpart:
- `NORAD_CAT_ID` above 339999 (5-character field, Alpha-5 encoded)
- `REV_AT_EPOCH` above 99999 (5-character field)
- `ECCENTRICITY` of 1 or more (a mean motion defines an ellipse; the 7-digit field holds a value below 1, #759)

### CCSDS OPM (Orbit Parameter Message)

The `IO.Astrodynamics.Ccsds` namespace provides full support for CCSDS Orbit Parameter Message format (CCSDS 502.0-B-3, NDM/XML 505.0-B-3).

**Key Classes**
- `Opm`: Main class representing a complete OPM document
- `Opm.Load`, `LoadAll`, `Parse`, `ParseAll`, `TryLoad`, `TryParse`, `Save`, `ToXml`, `Validate`, `IsValid`: the verb set of the OMM (the writer writes the units attributes per CCSDS standard)
- `OpmData`, `OpmStateVector`, `OpmKeplerianElements`, `OpmMetadata`: Data structures
- `OpmManeuverParameters`: Maneuver data (epoch, duration, delta-V, delta-mass)
- `OpmUserDefinedParameters`: Custom user-defined parameters
- `CovarianceMatrix`: 6x6 position-velocity covariance in CCSDS format; `ToStateCovariance(state)` turns it from its `COV_REF_FRAME` (RTN, RSW, TNW, RSW_INERTIAL, RSW_ROTATING, TNW_INERTIAL, TNW_ROTATING or a frame the library knows, another throwing `InvalidOperationException`) into the frame of a state, in SI units, as `Opm.ToStateVector()` does since 13.1.0 (#1056)
- `OpmManeuver`: a maneuver in SI units on `DeltaVAxes`, from `Opm.GetManeuvers()`; `DeltaVIn(state)` its delta-V in the frame of a state (#1056)

**Loading and Saving OPM**
```csharp
// Load OPM from file (with optional validation)
var opm = Opm.Load("spacecraft.opm");

// Access data
Console.WriteLine($"Object: {opm.ObjectName}");
Console.WriteLine($"COSPAR ID: {opm.ObjectId}");  // Format: "1998-067A"
Console.WriteLine($"Position: {opm.Data.StateVector.X}, {opm.Data.StateVector.Y}, {opm.Data.StateVector.Z} km");

// Save OPM to file
opm.Save("output.opm");
```

**OPM ↔ Spacecraft Bidirectional Conversion**
```csharp
// Spacecraft to OPM (for archiving/sharing)
var spacecraft = new Spacecraft(-1000, "ISS", 420000.0, stateVector, 500000.0, clock,
    1600.0, 2.2, "1998-067A", 1.5);
var opm = spacecraft.ToOpm(
    originator: "My Organization",
    options: OpmExportOptions.Default);  // Keplerian elements, spacecraft parameters, executed maneuvers
opm.Save("iss.opm");

// OPM to Spacecraft (for mission operations)
var restoredOpm = Opm.Load("iss.opm");
var restored = restoredOpm.ToSpacecraft(
    naifId: -1000,
    maxOperatingMass: 500000.0,
    clock: new Clock("OnboardClock", 256),
    observer: earth);  // Optional, defaults to the CENTER_NAME centre (an unknown one throws)
```

**OPM ↔ StateVector Conversion**
```csharp
// OPM to StateVector (simple conversion)
var opm = Opm.Load("spacecraft.opm");
var stateVector = opm.ToStateVector(observer: earth);
// Units converted: km → m, km/s → m/s

// StateVector to OPM
var newOpm = Opm.CreateFromStateVector("SAT-1", "2024-001A", stateVector,
    originator: "Mission Control");
```

**Maneuver Integration**
```csharp
// spacecraft: a propagated spacecraft with a COSPAR id; end: an epoch of its propagation after its burns
// The OPM carries the state of its epoch, with the mass and the maneuvers ignited by then (#658)
var opm = spacecraft.ToOpm(epoch: end);   // the maneuvers included (OpmExportOptions.Default)
// OPM will contain OpmManeuverParameters for each ImpulseManeuver ignited by then

// Manual maneuver export from ImpulseManeuver
foreach (var maneuver in spacecraft.ExecutedManeuvers)
{
    if (maneuver is ImpulseManeuver impulseManeuver && impulseManeuver.ThrustWindow.HasValue)
    {
        var opmManeuver = impulseManeuver.ToOpmManeuverParameters();
        // Contains: epoch, duration, delta-mass, delta-V (km/s) in the frame MAN_REF_FRAME names
    }
}
```

**User-Defined Parameters**
```csharp
// Create OPM with custom parameters
var userParams = new OpmUserDefinedParameters(
    new Dictionary<string, string>
    {
        ["MISSION_ID"] = "STS-001",
        ["OPERATOR"] = "NASA"
    },
    comments: new[] { "Custom mission parameters" });

var data = new OpmData(OpmStateVector.FromStateVector(stateVector), userDefinedParameters: userParams);
```

**Covariance Matrix Support**
```csharp
// OPM with covariance (units: km², km²/s, km²/s²)
var covariance = new CovarianceMatrix(
    cxX: 1.0e-6, cyX: 0.0, cyY: 1.0e-6, czX: 0.0, czY: 0.0, czZ: 1.0e-6,
    cxDotX: 0.0, cxDotY: 0.0, cxDotZ: 0.0, cxDotXDot: 1.0e-9,
    cyDotX: 0.0, cyDotY: 0.0, cyDotZ: 0.0, cyDotXDot: 0.0, cyDotYDot: 1.0e-9,
    czDotX: 0.0, czDotY: 0.0, czDotZ: 0.0, czDotXDot: 0.0, czDotYDot: 0.0, czDotZDot: 1.0e-9,
    referenceFrame: "ICRF");

var data = new OpmData(OpmStateVector.FromStateVector(stateVector), covariance: covariance);
```

**Unit Handling**
- OPM uses CCSDS units: km, km/s, deg, kg, m², km², km²/s, km²/s²
- Framework uses SI units: m, m/s, rad, kg, m²
- Conversions are automatic in `ToStateVector()`, `ToSpacecraft()`, and `ToOpm()`
- XML output includes `units` attributes on all numeric elements per CCSDS standard
- Each real value is written in its shortest round-trip form (`"R"`), read back bit for bit, in the OPM, OMM and CDM alike (#728)

### Atmospheric Modeling

The framework provides a unified atmospheric modeling system with support for multiple planets and models of varying complexity.

**Architecture**
- `IAtmosphericModel` interface: Unified API for all atmospheric models
- `IAtmosphericContext` interface: Encapsulates position, time, and environmental data
- `AtmosphericContext` record: Helper with factory methods `FromAltitude()` and `FromPlanetodetic()`
- `Atmosphere` record: Result type with Temperature, Pressure, Density, and optional Details
- `IAtmosphericDetails` interface: Marker for model-specific details
- `NrlmsiseDetails` record: NRLMSISE-00 specific data (molecular densities, exospheric temp)

All models implement `IAtmosphericModel` with these methods:
- `GetAtmosphere(context)`: Returns `Atmosphere` record with all data + optional model-specific details
- `GetTemperature(context)`: Temperature in Celsius
- `GetPressure(context)`: Pressure in kPa
- `GetDensity(context)`: Density in kg/m³

**Available Models**

**Earth Models:**
1. **EarthStandardAtmosphere** (U.S. Standard Atmosphere 1976)
   - The standard itself (NASA-TM-X-74335) from −5 to 1000 km (#437): its seven layers below 86 km, joined by C²
     transitions of ±100 m, and its thermosphere from 86 to 1000 km (number densities of its diffusion equations,
     integrated once when the type loads, `Thermosphere1976`); within 4.2e-4 of its table I; above 1000 km ln ρ is
     continued with its slope. Before #437 it was the NASA Glenn curve fit, up to 80 times the tables above 86 km
   - Uses only altitude (ignores time and space weather)
   - Fast and suitable for preliminary analysis
   - Details property is null

2. **Nrlmsise00Model** (NRLMSISE-00)
   - Full empirical model valid from ground to exosphere (0-2000+ km)
   - Complete C# implementation of NRLMSISE-00 algorithm
   - Requires full context: altitude, position, time, and space weather data (F10.7, Ap indices)
   - Thread-safe for concurrent use
   - Returns `NrlmsiseDetails` with molecular densities (He, O, N₂, O₂, Ar, H, N, anomalous O) and exospheric temperature
   - Advanced features:
     - Configurable via `NrlmsiseFlags` for enabling/disabling variations
     - `SpaceWeather` presets: `Nominal`, `SolarMinimum`, `SolarMaximum`, `Moderate`
     - `new Nrlmsise00Model(SpaceWeatherTable)`: the space weather measured each day (GFZ's file, or `SpaceWeatherDay` values), then a rule for the days to come
     - Direct access via `Nrlmsise00` class for low-level control

**Mars Models:**
- **MarsStandardAtmosphere**: Simplified analytical model using altitude only: the NASA Glenn curve fit below 49.887 km,
  ρ = p / [0.1921 (T + 273.1)] with the fit's own 273.1 (#438, decided by S. Guillet, 2026-11-17; 273.15 before 11.0.0),
  the isothermal layer of Seiff (1982) at 139 K above (5 km C² transition), the branches of the curve fit joined over
  500 m at 7 km (#433); positive and decreasing at every altitude; above the base of the thermosphere (the 1.26 nbar
  level, 123.19 km at the default solar input) the global-mean thermosphere of Stewart (1987) in Mars-GRAM's closed
  form (NASA TM-108509, TM-108513), joined to the layer over 20 km, of a solar input:
  `new MarsStandardAtmosphere(f107, heliocentricDistance)` (F10.7 at 1 AU in (0, 1000] sfu, the distance in m from 1.38
  to 1.67 AU; `F107`, `HeliocentricDistance`; by default 130 sfu and 1.52366231 AU), two models of different solar
  inputs different models of a body (#431)

**Usage Pattern**
```csharp
// Simple case - altitude only (standard atmosphere)
var context = AtmosphericContext.FromAltitude(10000);  // 10 km
var model = new EarthStandardAtmosphere();
var atmosphere = model.GetAtmosphere(context);
// atmosphere.Temperature, .Pressure, .Density, .Details (null for simple models)

// Full context with NRLMSISE-00
var fullContext = AtmosphericContext.FromPlanetodetic(
    new Planetodetic(-75 * Constants.Deg2Rad, 45 * Constants.Deg2Rad, 400000),  // longitude, latitude (rad), altitude (m): 400 km
    new Time(2024, 6, 21, 12, 0, 0, TimeScale.TDB));
var nrlmsise = new Nrlmsise00Model(SpaceWeather.Nominal);
var thermosphere = nrlmsise.GetAtmosphere(fullContext);

// Access model-specific details via pattern matching
if (thermosphere.Details is NrlmsiseDetails details)
{
    var o2Density = details.MolecularOxygenDensity;  // m⁻³
    var exoTemp = details.ExosphericTemperature;     // K
}

// Via CelestialBody: its configured model; an Earth without one takes NRLMSISE-00 at nominal space weather with a
// full context, the atmosphere of its drag (#674), and the U.S. Standard Atmosphere 1976, its base atmosphere, with an
// altitude only or a partial context (decided by S. Guillet, 2026-11-14)
var earth = PlanetsAndMoons.EarthBody;
var atm = earth.GetAtmosphere(fullContext);  // NRLMSISE-00 nominal: EarthBody has no model
var low = earth.GetAtmosphere(10000.0);  // U.S. Standard Atmosphere 1976: an altitude only
```

**Model Selection Guidelines**
- Use `EarthStandardAtmosphere` for quick calculations without time-dependent effects (the mean 1976 standard, to 1000 km)
- Use `Nrlmsise00Model` for accurate high-altitude modeling, time-varying conditions, or space weather effects
- `CelestialBody.GetAtmosphere(context)` reads the body's model; an Earth without one takes NRLMSISE-00 at nominal space weather with a full context, the U.S. Standard Atmosphere 1976 otherwise (an altitude only, a partial context), and Mars `MarsStandardAtmosphere` (14.0.0); a null context, or a body without a model other than the Earth and Mars, gives NaN, 0 and 0
- Use `MarsStandardAtmosphere` for preliminary Mars mission analysis: entry below about 100 km, and orbit lifetime and aerobraking at the level of a global mean (within 0.94 to 2.2 of the Mars Climate Database from 140 to 400 km, its cases 0.32 to 7.5 times), with the solar input of the mission

### Geopotential Gravity Model

The framework supports spherical harmonic gravity modeling using EGM2008 coefficients (up to degree/order 70).

**Key Classes**
- `GeopotentialModelParameters`: The gravity model of one body: `Egm2008(degree)` for the Earth, embedded to degree 70, or a model file or stream with its degree, body, axes, GM (a `GravitationalParameter`) and reference radius (14.0.0, #1136); a value (R06 of #668), refused on another body
- `GeopotentialGravitationalField`: Computes full 3D acceleration via Montenbruck & Gill formulation
- `GeopotentialModelReader`: Parses EGM2008 coefficient files
- `GeopotentialCoefficient`: Holds C_nm, S_nm coefficients for a single (n,m) pair
- `LegendreFunctions`: Geodesy-normalized associated Legendre functions and derivatives

**Conventions**
- Geodesy normalization: `sqrt((2-delta_0m)(2n+1)(n-m)!/(n+m)!)` — no Condon-Shortley phase
- Coefficients: fully-normalized C_nm and S_nm from EGM2008 (tide-free)
- Model file starts at degree 2 (degrees 0 and 1 are absent; handled as zeros); the degree is at most the file's highest, every (n, m) with 2 ≤ n ≤ degree present, or the body (or field) throws when it is built (#689)
- Body, axes and constants: the file carries none, so the parameters do; the field is computed in the axes of the model, and its harmonics take the constants of the model, the central term the GM of the body (#410, #1136)
- Central term: the GM of the body, for the Earth EGM2008's (TT), as GMAT applies a `.cof` header; no option (14.0.0, #1136)

**Usage**
```csharp
// Create Earth with degree-10 geopotential
var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, epoch,
    GeopotentialModelParameters.Egm2008(10));

// A propagation takes the models of the orbit's centre, and a listed body of its id with other models throws
// (#674): the orbit is built on this earth
var orbit = new StateVector(new Vector3(6800000.0, 0, 0), new Vector3(0, 7500.0, 0), earth, epoch);
var spacecraft = new Spacecraft(-1000, "Sat", 100.0, orbit, 10000.0, clock);

// The propagator uses the geopotential model of the orbit's centre; the settings in one PropagationOptions value
var propagator = new CentralBodyPropagator(window, spacecraft, new PropagationOptions
{
    Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) },
    ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody]
});
```

**Thread Safety:** `GeopotentialGravitationalField` is NOT thread-safe (pre-allocated buffers). Every propagation that builds its forces builds its own field from the central body's model (R06 of #668), so one `CelestialBody` with a geopotential serves concurrent propagations; its own field (`EvaluateGravitationalAcceleration`) serves one thread at a time. One `GeopotentialModelParameters` can build any number of bodies and propagations, on any thread (its coefficients are read once and shared, #674).

### Force Models (Propagator Perturbations)

The `IO.Astrodynamics.Propagator.Forces` namespace provides configurable perturbation models used by `CentralBodyPropagator`.

**Atmospheric Drag (`AtmosphericDrag`)**
- Uses **atmosphere-relative velocity**: body-centered velocity minus co-rotation (`v_rel = v_body - omega x r_body`)
- The body's angular velocity is obtained via `CelestialBody.GetOrientation(stateVector.Frame, epoch).AngularVelocity`, in the inertial frame of the state
- **Dynamic mass**: area/mass ratio is computed per step using `Spacecraft.GetTotalMass()` (dry + fuel + payload)
- Drag coefficient default is **2.2** (appropriate for satellites in free-molecular flow)

```csharp
// Atmospheric drag reads the body's atmosphere: its model, or NRLMSISE-00 at nominal space weather for an Earth without
// one (MarsStandardAtmosphere for Mars); any other body without a model throws (#674)
var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, epoch,
    geopotentialParams, new EarthStandardAtmosphere());
var drag = new AtmosphericDrag(spacecraft, earth);
```

In a propagation the central body takes part whether or not it is listed, with the observer's models; listed bodies of
one NAIF identifier must have the same models (`ArgumentException` otherwise); drag about a central body other than the
Earth, Mars and the Sun without a model throws `InvalidOperationException`, and about the Sun (SSB mode) comes from the
listed bodies with an atmosphere; the Earth (NRLMSISE-00 nominal) and Mars (`MarsStandardAtmosphere`) always have one
without a model, listed or central, within their sphere of influence. A force-building path rejects an integrator that
holds forces or was already used, and every entry rejects a step of zero or less.

**Third-Body Perturbation (`ThirdBodyPerturbation`)**
- Battin's form far from the perturbing body; the direct difference −μ ((r − d)/|r − d|³ + d/|d|³) where |r − d| < |d|/2 (SSB mode near a planet, a spacecraft near the Moon about the Earth), where Battin's 1 + q lost eight digits (#576, #544); Battin's formula elsewhere, (1 + q)^(3/2) as (1 + q)·√(1 + q) since lot 2 of #956 (`Math.Pow` before), the arithmetic of the public `BattinF` too
- A third body whose GM is NaN, ±Infinity or negative is refused with `ArgumentException` before the re-arm, on every path (`options`, `config` for a Monte Carlo campaign, `integrator` for the forces of an integrator); a GM of 0 is accepted, its third-body acceleration zero (#940)

**Solar Radiation Pressure (`SolarRadiationPressure`)**
- Cannonball model: `F = (L_sun / 4*pi*c) * Cr * (A/m) * r_hat / r^2`
- Includes **reflectivity coefficient Cr** from `Spacecraft.SolarRadiationCoefficient` (typically 1.0 to 2.0; finite and not negative; default 1.0)
- **Continuous shadow model**: uses `ShadowFraction` (two-circle overlap area) instead of binary eclipse check
  - Handles none, partial, annular, and total eclipse geometries
  - SRP is scaled by `(1 - maxShadowFraction)` across all occluding bodies
- **Dynamic mass**: area/mass ratio recomputed each step via `GetTotalMass()`
- Occluding bodies are materialized to `CelestialBody[]` (avoids IEnumerable re-evaluation)

```csharp
// SRP with Cr = 1.5
var spacecraft = new Spacecraft(-1001, "Sat", 100.0, orbit, 10000.0, clock,
    sectionalArea: 10.0, solarRadiationCoefficient: 1.5);
var srp = new SolarRadiationPressure(spacecraft, [earth]);
```

**Shadow Fraction (`CelestialItem.ShadowFraction`)**
- Static method: `ShadowFraction(double angularSeparation, double backSize, double bySize)` → `[0, 1]`, guaranteed for finite inputs
- Instance method: `ShadowFraction(CelestialItem by, OrbitalParameters from, Aberration aberration)` → `[0, 1]`
- Returns 0.0 for full illumination, 1.0 for total eclipse, `b² / a²` for an annular one; the regime from the angles
- Partial eclipses: the sum of the two circular segments cut by the common chord (`Body/DiscOverlap.cs`), Heron's half chord in Kahan's form and the half angles from atan2, without cancellation near the contacts (#434: the closed two-circle formula cancelled there, up to 1.7e-4 in LEO, and left [0, 1]); the SRP partials take ν and ∇ν from the same `DiscOverlap`

### Propagator Architecture

The propagation system uses a segment-based architecture with event-driven maneuver execution.

**Propagator Hierarchy**
```
PropagatorBase (abstract)
├── TlePropagator         — SGP4/SDP4 from Two-Line Elements, sampled every ΔT from the start and at the window end (#598), its solution its own (#955)
└── CentralBodyPropagator — All numerical propagation (LEO, GEO, lunar, interplanetary)
```

`CentralBodyPropagator` infers the central body from `spacecraft.InitialOrbitalParameters.Observer`. For Star/Barycenter observers, Sun is used as central body. There is no separate SSB propagator.

**Key Classes**
- `PropagatorBase`: Abstract base with segment-based propagation loop, event detection, and dense output
- `CentralBodyPropagator`: Concrete implementation with auto force-building and ephemeris cache injection
- Force caches: `PropagationFrameOrientationCache` (the central body's orientation, 60 s grid, exact SLERP, #561; the grid read when the propagator is built where a force reads the orientation, at the first read of the cache otherwise, so a point mass without drag reads none, #595; through the SPICE provider in one native read and one acquisition of the SPICE lock per 500 epochs, the same doubles, #966) and `PropagationEphemerisCache` (the bodies, 8-point Lagrange) cover the span the propagation integrates, its window (#626; up to ΔT/2 past it before choice 6 of #668); a read outside their grid reads the data provider at its epoch; both read, inside their grid, at the exact time of the stage being evaluated, not at its label, the nearest tick (internal `StageTime`, #389: in SSB mode about the Earth the tick held the step control at a floor and made `IncludeInStepControl` fail from 1e-9 down; since #904 the error of a state a third body dominates is measured relative to that body and the error of Φ by 3×3 block, so an equatorial LEO in SSB mode no longer collapses or floors)
- `PropagationSolution`: Multi-segment container, the one source of a propagated trajectory (#955), with `GetStateVector(epoch)` for dense output and `Sample(window, step)` for a grid (the internal `InterpolateAt`, which clamps outside the window, for the library's readers; decision 54 of #668), immutable from outside (decision 55, #796: internal constructor and mutators, read-only `Segments`, `Maneuvers`; `StateVectors` removed by #955), `Maneuvers` the `ExecutedManeuver` records of the run (decision 57), `CovariancePropagation` `None` when off (decision 56): for RK7(8) the continuous extension of order 8 of the accepted step (#961, decided by S. Guillet, 2026-12-12: P. Stone's interpolant of RK8(7)13M, the accuracy of the integrator, computed at the first read inside a step under the lock of the forces of the propagator, 19 force evaluations, 20 for the last step of a segment, then published to the segment and read without the lock; at the event that ends a segment, the state the propagation restarted from; `docs/reference/integrators.md#the-continuous-extension-of-rk78`), cubic Hermite for Velocity-Verlet. When the covariance propagation is on, Φ, Ψ and P at any epoch, inside a step the continuous extension of the variational equations of the step (#970, decided by S. Guillet, 2026-12-14: the interpolant of the state's extension applied to Φ, Ψ and Q, from the 13 stage Jacobians the run keeps per accepted step, 2 184 B for one parameter, and 8 more at the first variational read inside the step, computed under the lock of the forces of the propagator, one per instance, shared by the solutions of all its runs and held by each run, #782, a polynomial without the lock after; D6 of #961 reversed), the values a run restarts from (events, the burn of an avoidance option) a shortened RK7(8) step (12 force evaluations, its first stage the acceleration the accepted step stored, #956, and 13 of their partial derivatives), the state of a read in covariance mode the extension's and its P that of the same step
- `PropagationSegment`: List of `AcceptedStep` records with Hermite interpolation, built once by `new PropagationSegment(baseEpoch, steps)` outside the library (`AddStep` internal, decision 55 of #668)
- `AcceptedStep`: Start/end position, velocity, and acceleration: the cubic Hermite interpolation of Velocity-Verlet, and the start of the step that the continuous extension of RK7(8) computes again at the first read inside it (#961)
- `IntegrationResult`: Segment + optional `IntegrationEvent` (detector index, precise event time and state), both read-only record structs (11.0.0, as `EventResult`)

**Propagation Loop**
1. Build event detectors from maneuver chain: the leading attitudes on the attitude timeline (each at the later of its minimum epoch and the end of the previous hold), the first impulse gated by the last hold (#539)
2. Segment loop: `Integrator.IntegrateSegment()` advances with event detection
3. On event: `IEventDetector.HandleEvent()` → execute maneuver, reinitialize integrator
4. The solution, the one source of the trajectory (#955, decided by S. Guillet, 2026-12-11, PR 1 of 3; #954): no output state is computed (`PropagationSolution.StateVectors`, `IPropagator.DeltaT`, `PropagatorBase.DeltaT`, the `deltaT` constructor parameters and the abstract `StorePropagatedStates` removed); the base class publishes the solution to the spacecraft, whatever the integrator (Velocity-Verlet keeps its solution, C3), which reads it at the epoch asked, bit for bit `GetStateVector`, rotated to ICRF by the constant rotation of the run, without a covariance, the dynamics stepped beyond the ends within the light time of a corrected read (C7); a grid is `PropagationSolution.Sample(window, step)` (the epochs of `window.Sample(step, includeEnd: true)`); then the attitude timeline, frozen on the solution, which the spacecraft reads: each law evaluated on the ICRF state of the solution at the epoch read, exact, its rate the central difference of the law over ±0.5 s (#955, C9, PR 2 of 3; before, each law sampled every `PropagationOptions.OutputStep` and interpolated, #592: `docs/reference/attitudes.md#the-attitude-of-a-propagated-spacecraft`), the CK writing the law over the window and at the step its writer takes (#955, C10: the attitude in force at the start of the window, the grid `window.Sample(step, includeEnd: true)`), at each activation and 1 µs before each discrete change; the impulse's attitude over [tc − f dt, end of its maneuver window] (#539; tc the centroid of the acceleration of the equivalent constant-thrust burn, f = 1/x + 1/ln(1 − x) for the mass fraction burned x, #335, a fixed 0.666 before 11.0.0); the attitude in ICRF (#523, #529, #534, #535; `docs/reference/spacecraft.md#attitude-and-kernels`)
5. The SPK of a propagated spacecraft (`WriteEphemeris(file, window, step)`, #955 C10): the solution at `window.Sample(step, includeEnd: true)`, split into arcs at each impulse of the window with the states of the integrator before and after it (`ImpulseBoundary`, kept by the solution, internal `SpkArcs.Build`), the #579 group of impulses within 2 µs one epoch (the reads take the solution as it is, C6), one type-9 segment per arc by the managed writer, an arc of mixed steps one segment per run of comparable steps where SPICE's 8-state index window would amplify the errors of its states by more than 32 (#915) (#540; `docs/reference/spacecraft.md#the-stored-states-across-an-impulse`), not byte for byte the SPK of 11.x (its grid in the scale of the window, its end appended); `Spacecraft.AddPropagatedStates` gives tables to a spacecraft without a solution (refused with `InvalidOperationException` on one that holds a solution, and so are `SpacecraftFrame.AddStateOrientationToIcrf` and `ClearStateOrientations`, C5), one window per call, a new window when its hull meets none of the tables, a call over a gap merging the windows on either side, a read in a gap between windows throwing as outside them and a window argument that meets one refused up front (`InvalidOperationException` from the field-of-view search since lot L6 and the conjunction analysis since lot L7), a window of one state read at its exact epoch only, an epoch in a gap within the light-time margin of two windows read by the nearer (the later on a tie) (decisions 42, 83 to 87, 89 and 91 of #668, #792; decision 90 has no object since #955); a TLE spacecraft reads SGP4 unless a numerical propagation published a solution, `TlePropagator` storing nothing on it (C4)

**Integrator Interface**
```csharp
public interface IIntegrator
{
    void Initialize(StateVector initialState);
    IntegrationResult IntegrateSegment(
        Vector3 startPosition, Vector3 startVelocity,
        Time baseEpoch, double durationSeconds,
        IReadOnlyList<IEventDetector> eventDetectors = null);
}
```

Every `CentralBodyPropagator` constructor calls `Initialize` with the initial state of the propagation (about the central body, in the inertial frame of the propagation, at the TDB start of the window), those that take an integrator with its forces included, and `PropagatorBase.Propagate` calls it again at the start of every run, after the token check and before the re-arm, so every run of one instance is a fresh run and an `Initialize` by the caller between construction and the run has no effect on it, under both integrators (#782, decisions 22 and 23 of lot L4 of #668); an `IIntegrator` resets in `Initialize` every state a run depends on, and a `PropagatorBase` subclass sets `InitialState` before `Propagate`. An integrator belongs to one propagator: a second propagator given it throws `ArgumentException` (`integrator`, decision 24), and a constructor rejected after its claim (a central body of GM 0, covariance options) leaves it claimed (decision 27). A reused instance keeps the initial state, covariance and options of its construction, and its `Propagate` (and `TlePropagator`'s) throws `InvalidOperationException` once the spacecraft holds other `InitialOrbitalParameters` than those it was built from, compared by reference (#783, decision 37 of #668). The re-arm drops the solution, the tables and the attitudes added by hand whatever `IsPropagated` says, on every path (decision 38 of #668, #803; #955); `TlePropagator` and `MonteCarloPropagator` refuse a spacecraft (a template) with a maneuver plan (decisions 40 and 41); a `TlePropagator` solution has the public get-only `Observer` and `Frame` of its samples, and `PropagationSolution.Window` is [first segment base, end] in TDB labels (decision 53).

VVIntegrator is the fixed-step symplectic option; RK78Integrator is the adaptive high-accuracy one. Both store `AcceptedStep`: Velocity-Verlet's solution reads the cubic Hermite of its steps, RK7(8)'s the continuous extension of order 8 of the step (#961). Event detection happens at step boundaries (VV, the step integrated again to the tick of the label of its end, #572) or with sub-step bisection refinement (RK78) on states computed by shortened RK7(8) steps; the RK7(8) restart after a maneuver uses the same shortened step, never the cubic Hermite interpolation, which is off by up to ~100 m in LEO (#363).

### Event Detection System

Industry-standard g-function zero-crossing approach for maneuver triggering and general event detection.

**Key Types**
- `IEventDetector`: `Evaluate(state)` → scalar, `Direction` → `CrossingDirection`, `HandleEvent()` → `EventResult`
- `ManeuverEventDetector` (internal, decision 88 of #668: the propagation takes no user detector, and its public `HandleEvent` executed a maneuver outside a run): Wraps `ImpulseManeuver`, delegates to `ComputeEventValue()` through the internal `ComputeEventValueInRun`, where a `PlaneAlignmentManeuver` locks its node (the public `ComputeEventValue` is pure, decision 50 of #668); `HandleEvent` executes the impulse only and returns no next detector, the propagation advancing the chain (#539); its `MinEpoch` is the gate of the detector (#569, internal `IGatedEventDetector`): `VVIntegrator` and `RK78Integrator` evaluate the g-function at the gate in the step that holds it and fire at the first crossing at or after it (a zero at the gate counts there when the sign after it is the target sign); `Evaluate` keeps its +1 before the gate for a custom `IIntegrator`; internally, `EvaluateOpen` calls `ImpulseManeuver.ComputeEventValueAtSearchStart` (internal virtual, `ComputeEventValue` by default), which only `PlaneAlignmentManeuver` overrides: from the state at a minimum epoch inside a step it takes the node it moves toward, never one just passed, and so at a segment base whose gate is open there (#581; the detector of an event just handled starts from its g-value past that root); a g exactly zero at a step end after a non-zero one is a crossing there, a gated g exactly zero at the base with its gate at or before the base a crossing there when the first step end has the target sign (#580), and `IIntegrator.IntegrateSegment` reports the earliest crossing of a step, ties in list order (#578); the gate of a chained maneuver belongs to one propagation (#573): `Spacecraft.ChainStandbyManeuver` raises `Maneuver.PropagationGate`, cleared by `Maneuver.Reset` at each propagation, on every path (`PropagatorBase.Propagate` re-arms the spacecraft once its checks pass, #583); `Spacecraft.SetManeuvers(params Maneuver[])` sets the plan, the one way to link it, claiming each maneuver for its spacecraft, nothing added to `ExecutedManeuvers` (#584; decisions 45 to 47 of #668, `SetStandbyManeuver` and `SetNextManeuver` removed); `MinEpoch` is the later of the gate and the minimum epoch of the maneuver's constructor
- `CrossingDirection` enum: `NegativeToPositive`, `PositiveToNegative`, `Any`
- `EventResult`: Modified state, orientation, action (`StopAndRestart` or `Continue`), next detector

**Maneuver Event Functions**
Each `ImpulseManeuver` implements:
- `ComputeEventValue(StateVector localState)` → continuous g-function (state is maneuver-center-relative)
- `EventCrossingDirection` → which zero-crossing triggers the maneuver
- `CheckPreconditions(StateVector)` → optional additional constraints (default: true)

| Maneuver | g-function | Direction | Fires at |
|----------|-----------|-----------|----------|
| ApogeeHeightManeuver (target: apogee radius from the centre, m) | r·v | neg→pos | Perigee |
| PerigeeHeightManeuver (target: perigee radius from the centre, m) | r·v | pos→neg | Apogee |
| PhasingManeuver | r·v | neg→pos | Perigee |
| CombinedManeuver (target: perigee radius from the centre, m, and inclination) | r·v | pos→neg | Apogee (+ precondition) |
| PlaneAlignmentManeuver | r·ĥ_target | adaptive | Nearest node |
| ApsidalAlignmentManeuver | d·ḋ, d = \|r\|(1 + e·q̂) − p the distance to the target orbit (#1066) | neg→pos | First point on the target orbit |
| DeltaVManeuver (a given delta-V on `DeltaVAxes` at a given date) | t − date | neg→pos | Its date |

A burn at r·v = 0 takes the radius of the state (#1054): on a nearly circular orbit with J2 the crossing can be at the other osculating apsis

**Maneuver Chain Processing**
- The engine and the centre (decisions 48, 61, 63, 64 and 93 of #668, decided by S. Guillet, 2026-11-23; decision 99, 2026-11-24): `Engine` is on `ImpulseManeuver` (an attitude takes none, so a spacecraft without a tank runs a plan of attitudes); an impulse given no engine takes the only engine of the spacecraft, a maneuver given no centre the observer of the initial orbit when it is a celestial body other than a star; where the centre cannot be inferred (SSB mode) the library's `TriadAttitude` or `InstrumentPointingToAttitude` whose targets are all library `CelestialAttitudeTarget`s takes the central body of the run and any other law (impulses, orbital directions, a user `IAttitudeTarget`, a user `Attitude` subclass, one of `TriadAttitude` or `InstrumentPointingToAttitude` included) throws `InvalidOperationException` from the propagator constructor and `Propagate`, as an impulse given no engine on a spacecraft of none or several; the resolved values are written right after the re-arm (`Engine`, `ManeuverCenter`: the given ones before a run, the last run's after it), and every check before the write and every preview read the given ones (internal `GivenEngine`, `GivenCenter`)
- Leading `Attitude` maneuvers are laid on the attitude timeline (not via event detection): each activates at the later of its `MinEpoch` and the end of the previous hold; the last hold gates the first impulse
- First `ImpulseManeuver` is wrapped in `ManeuverEventDetector`
- After impulse fires: `ManeuverEventDetector.HandleEvent` executes the impulse only; the propagation counts its windows in TT seconds about the Earth (#547), lays the attitudes chained after it on the timeline from the end of its maneuver window, and builds the detector of the next impulse, gated by the end of their holds
- `Attitude.ComputeOrientation()` is `public`: the attitude of a propagated spacecraft evaluates it on the solution at each epoch read, after the run, any number of times, from any thread (#955, C9), so a user law is a function of its state alone

### Attitude Maneuvers

The framework provides a family of attitude maneuvers for spacecraft orientation control. All inherit from the abstract `Attitude` base class.

**Available Attitude Maneuvers**
- `NadirAttitude`: Points toward nadir (center of central body)
- `ZenithAttitude`: Points toward zenith (away from central body)
- `ProgradeAttitude`: Velocity-direction pointing
- `RetrogradeAttitude`: Anti-velocity pointing
- `NormalAttitude`: Orbital normal pointing (h = r × v)
- `AntiNormalAttitude`: Anti-normal pointing (−h)
- `InstrumentPointingToAttitude`: Single-vector instrument pointing at an `IAttitudeTarget`, which carries its correction (decision 67 of #668: a `CelestialAttitudeTarget` geometric by default, `Aberration.LT` the target as the spacecraft sees it, as `spkcvo_c`; a `Star` without light time, as `Star.GetEphemeris`; #549), or an orbital direction; the attitude's own `Aberration`, `Aberration.LT` by default, removed in lot L5b
- `TriadAttitude`: Two-vector fully-constrained attitude (eliminates roll ambiguity)

**TRIAD Attitude Determination**

The `TriadAttitude` class implements the TRIAD algorithm for fully-constrained 3-DOF attitude determination using two non-collinear observation vectors. Unlike single-vector pointing (which leaves roll unconstrained), TRIAD provides a unique, unambiguous spacecraft orientation.

**Key Concepts**
- **Primary constraint**: Aligns a spacecraft body vector with the direction to a primary target
- **Secondary constraint**: Constrains roll by orienting a secondary body vector toward a secondary target (as much as possible while maintaining primary constraint)
- **Minimum vector separation**: Default 5 degrees, in [1e-14, π/2] rad (another separation throws `ArgumentOutOfRangeException`); prevents numerical instability from near-collinear vectors, tested as the sine of their angle, so collinear vectors (to the rounding of their components: a sine of at most about 4.9e-16), zero and non-finite vectors throw at every separation allowed (fourth round of #668)

**Spacecraft Body Frame Convention**

Default body axes (static fields, backward-compatible):
- Front (+Y): `Spacecraft.Front`
- Right (+X): `Spacecraft.Right`
- Up (+Z): `Spacecraft.Up`
- Down (-Z): `Spacecraft.Down`

**Configurable Body Axes** — per-instance overrides for non-standard body frames (e.g., +X forward):
- `BodyFront`, `BodyRight`, `BodyUp` — instance properties (default to static values)
- `BodyBack`, `BodyLeft`, `BodyDown` — computed inverses
- Passed via optional constructor parameters: `bodyFront`, `bodyRight`, `bodyUp`
- Validation enforces orthogonality and right-handedness when custom axes are provided; a zero axis, or one with a component that is not finite, throws `ArgumentException` naming `bodyFront`, `bodyRight` or `bodyUp` (#680, fourth round of #668)
- The axes are read at execution on the spacecraft whose plan last held the maneuver (`SetManeuvers`; the claim's release keeps them), with the static axes before any plan (a read outside a propagation only: a run propagates the plan's spacecraft) (decisions 46, 48, 69 and 93 of #668; the spacecraft of the engine's tank before lot L5b): the single-vector attitudes their `bodyAxis` (`BodyAxis.Front` by default) and the impulse attitude `BodyFront` through the protected `GetBodyAxis(BodyAxis)` (`enum BodyAxis` {Front, Back, Right, Left, Up, Down}; `GetBodyFront()` before 11.0.0), the `BodyAxis` constructor of `TriadAttitude` its two axes, `TriadAttitude.CreateLvlh` `BodyDown`/`BodyFront` and `CreateProgradeWithSunTracking` `BodyFront`/`BodyUp`, all through that one rule (#677, decision 69 of #668); the `Vector3` constructor of `TriadAttitude` takes literal body vectors

```csharp
// Spacecraft with +X as front (e.g., matching a SPICE FK convention)
var spacecraft = new Spacecraft(-1001, "Sat", 1000, orbit, 5000, clock,
    bodyFront: Vector3.VectorX, bodyRight: Vector3.VectorY.Inverse(), bodyUp: Vector3.VectorZ);

// The single-vector attitudes, the impulse attitude and the TRIAD factories use the instance axes
var prograde = new ProgradeAttitude(epoch, duration, earth);
// → orients spacecraft.BodyFront (+X) along velocity vector
```

**Constructor Options**

Four constructors, all of `IAttitudeTarget` targets (orbital directions and celestial bodies alike, decision 69 of #668):

1. **Single Instrument**: Uses instrument's boresight (primary) and refVector (secondary)
```csharp
// Point camera boresight at Earth, constrain roll using camera refVector toward Sun
var attitude = new TriadAttitude(
    camera,
    new CelestialAttitudeTarget(earth),
    new CelestialAttitudeTarget(sun),
    minimumEpoch,
    holdDuration);
```

2. **Dual Instruments**: Different instruments for primary and secondary pointing
```csharp
// Point nadir camera at Earth, star tracker at reference star
var attitude = new TriadAttitude(
    nadirCamera,
    new CelestialAttitudeTarget(earth),
    starTracker,
    new CelestialAttitudeTarget(referenceStar),
    minimumEpoch,
    holdDuration);
```

3. **Explicit Body Vectors**: Literal spacecraft frame vectors (`Spacecraft.Front`, ... are the static axes on any spacecraft)
```csharp
// Point the static Front at Moon, keep the static Up toward Sun
var attitude = new TriadAttitude(
    Spacecraft.Front,
    new CelestialAttitudeTarget(moon),
    Spacecraft.Up,
    new CelestialAttitudeTarget(sun),
    minimumEpoch,
    holdDuration);
```

4. **Body Axes**: `BodyAxis` values, resolved on the instance axes of the spacecraft whose plan holds the attitude at each read (the static axes before any plan)
```csharp
// Point prograde with solar panels toward Sun
var attitude = new TriadAttitude(
    BodyAxis.Front,
    OrbitalDirectionTarget.Prograde,
    BodyAxis.Up,
    new CelestialAttitudeTarget(sun),
    epoch,
    duration,
    earth);

// Full LVLH attitude (nadir pointing with prograde constraint)
var lvlh = new TriadAttitude(
    BodyAxis.Down,
    OrbitalDirectionTarget.Nadir,
    BodyAxis.Front,
    OrbitalDirectionTarget.Prograde,
    epoch,
    duration,
    earth);
```

**IAttitudeTarget System**

The `IAttitudeTarget` interface enables orbital directions and celestial bodies to be used interchangeably as TRIAD targets:
- `IAttitudeTarget.GetDirection(StateVector)` — returns a unit vector in the inertial frame
- `IAttitudeTarget.Name` — human-readable target name

**Implementations:**
- `OrbitalDirectionTarget` — computes direction from state vector (prograde, nadir, normal, etc.)
  - Predefined static instances: `OrbitalDirectionTarget.Prograde`, `.Retrograde`, `.Nadir`, `.Zenith`, `.Normal`, `.AntiNormal`
- `CelestialAttitudeTarget` — wraps `ILocalizable`, computes direction via ephemeris (default: `Aberration.None`; configurable via constructor parameter, e.g. `Aberration.LT` for photon-based scenarios; every correction is the target as the spacecraft sees it, as `spkcvo_c`, #740)

**`OrbitalDirection` enum**: `Prograde`, `Retrograde`, `Nadir`, `Zenith`, `Normal`, `AntiNormal`

**Factory Methods**

Convenience factories for common operational attitudes:
```csharp
// LVLH: BodyDown→Nadir, BodyFront→Prograde (the axes of the plan's spacecraft, #677)
var lvlh = TriadAttitude.CreateLvlh(epoch, duration, earth);

// Prograde with sun tracking: BodyFront→Prograde, BodyUp→Sun
var sunTrack = TriadAttitude.CreateProgradeWithSunTracking(sun, epoch, duration, earth);
```

**Use Case Examples**

*Earth Observation with Sun Tracking*
```csharp
// Keep nadir sensor pointed at Earth, the roll about nadir set by the Sun (Up, opposite to Down, would be
// rejected: the body vectors must be at least 5 degrees apart)
var earthObservation = new TriadAttitude(
    Spacecraft.Down, new CelestialAttitudeTarget(earth),  // Primary: nadir pointing
    Spacecraft.Right, new CelestialAttitudeTarget(sun),
    epoch, TimeSpan.FromMinutes(30));
```

*Instrument Pointing with Roll Constraint*
```csharp
// Point telescope at target star, constrain roll using reference star
var observation = new TriadAttitude(
    telescope,
    new CelestialAttitudeTarget(targetStar),
    rollSensor,
    new CelestialAttitudeTarget(referenceStar),
    epoch,
    TimeSpan.FromHours(2));
```

*Plane-Change Attitude (Normal Pointing)*
```csharp
// Orient for plane-change burn: front along orbital normal
var normalAttitude = new NormalAttitude(epoch, duration, earth);
```

**Instrument Enhancements**

The `Instrument` class now provides:
- `GetBoresightInSpacecraftFrame()`: Returns instrument boresight vector in spacecraft body frame
- `GetRefVectorInSpacecraftFrame()`: Returns instrument reference vector in spacecraft body frame (new in this release)

Both methods transform the instrument-frame vectors to the spacecraft body frame, enabling direct use with TRIAD constructors.
An instrument is built with a finite, non-zero boresight and reference vector that are not parallel, a finite positive
field of view, the fields CSPICE's `getfov` accepts, and finite Euler angles (#715); otherwise `AddCircularInstrument`, `AddEllipticalInstrument` and
`AddRectangularInstrument` throw `ArgumentException` naming the parameter, and the last two
`ArgumentOutOfRangeException` for a cross angle that is not a finite positive number (#707, #715). The three methods
return the instrument they add and take `(name, fieldOfView, [crossAngle,] boresight, refVector, orientation = default,
naifId = null, model = null)`: the id by default the smallest free NaifId × 1000 − n, n in [1, 999]
(`InvalidOperationException` when none is left), required on a kernel-backed spacecraft (`ArgumentNullException`), not
another instrument's (`ArgumentException`), the name unique on its invariant upper-cased form and not `FRAME` on a managed spacecraft (`ArgumentException`, #812), the id not the spacecraft's NAIF id there (`ArgumentException`, #870), all
checked before the instrument is built; the constructor of `Instrument` is `private protected`, so they are the only
way to build one (decisions 72 to 74 of #668).

**Matrix Utility**

The `Matrix` class includes a new static method for attitude computation:
```csharp
// Create 3x3 matrix from column vectors (used in TRIAD algorithm)
var rotationMatrix = Matrix.FromColumnVectors(col0, col1, col2);
```

### Testing Approach

Test classes load the solar system kernels in their constructor through `TestKernels.EnsureSolarSystem()`, which loads them once per test process; see the root `CLAUDE.md` (Data Provider Pattern) for the rules (no unload of `Data/SolarSystem` in the test process, no kernel that shadows it):
```csharp
TestKernels.EnsureSolarSystem();
```

A class that reads LRO calls `TestKernels.EnsureLro()`, and one that reads the occultation references
`TestKernels.EnsureOccultationReference()`: those sets are loaded once per process too and never unloaded; a kernel only
one class reads is loaded by a class fixture and unloaded in its `Dispose` (#668, second round).

Test data files are in `Data/SolarSystem/` and copied to output directory.

The C# blocks of this file and of the root `CLAUDE.md` are compiled regions of
`IO.Astrodynamics.Tests/Documentation/ClaudeMdExamples.cs`, which `ClaudeMdExamplesTests` compares with them and runs
where they need only `Data/SolarSystem`: change a block and its region together (#668, third round). The csharp
blocks of `docs/` and `README.md` are compiled the same way, one file per page under
`IO.Astrodynamics.Tests/Documentation/Pages/`, by `DocumentationPagesExamplesTests`, which also compiles every block of
a page that declares using directives with those of its page alone (its own and the earlier blocks'), as a reader
compiles it (#705, #716).

**Name shadowing in test namespaces.** `IO.Astrodynamics.Tests` contains the sub-namespaces `Frame`
and `Time`, and a local `Constants` class. Inside any `IO.Astrodynamics.Tests.*` namespace these
shadow the library types of the same name, so always qualify them:

```csharp
var icrf = Frames.Frame.ICRF;                     // not Frame.ICRF
var j2000 = TimeSystem.Time.J2000Tdb;             // not Time.J2000Tdb
var deg2Rad = IO.Astrodynamics.Constants.Deg2Rad; // not Constants.Deg2Rad (that is the test helper)
```

## Development Guidelines

1. **Thread Safety**: CSPICE operations are not thread-safe - all API calls must use the shared lock object, a read replica of CSPICE its own lock (`Configuration.Instance.SetSpiceReadReplicas`, off by default: copies of the native library that read the grids of the caches of a propagation outside the SPICE lock, bit for bit, #966; `docs/reference/spice-api.md#read-replicas-of-cspice`); the tasks of one `BatchPropagator.Propagate` call share the ephemeris and orientation caches they build from the same inputs, keyed by reference, never across calls (#956); a propagator instance has one lock for its forces, held by each of its runs for the whole run (user forces included) and taken by the evaluations of the solutions of all its runs (#782, decisions 25 and 28 of lot L4 of #668), so code a run calls (a `ForceBase`, a bare `IIntegrator`) must not evaluate the solution of another propagator that may be running (two reused instances whose forces evaluate each other's earlier solutions deadlock; the library evaluates no solution under the SPICE lock or the record lock), an evaluation of an earlier solution waits for the end of a running run of the instance (but a read of a step of an RK7(8) solution whose extension an earlier read computed, which takes no lock, #961), and a `Propagate` waiting for the lock reads its token once it holds it; an integrator belongs to one propagator (decision 24); a spacecraft takes one run at a time (decision 43 of #668), checked by its run guard (#793, step 3 of #850): a run of a spacecraft that a run holds, through another propagator, `Spacecraft.Propagate`, a `TlePropagator`, a scenario or a batch, or nested in the run, throws `InvalidOperationException` before anything changes, and so does `SetManeuvers` (decision 96 of #668), two calls on one `CentralBodyPropagator` instance serializing on its lock (a second call on a running `TlePropagator` refused), a scenario and a batch taking the guards of all their spacecraft at their start, all or none (`docs/guides/thread-safety.md#one-run-at-a-time-per-spacecraft`)
2. **Kernel Management**: Load/unload SPICE kernels appropriately to avoid memory leaks; dispose the `SpacecraftKernels` of `WriteKernels` (a `using`) to unload what it loaded, and write a spacecraft's kernels outside a run on it (decisions 43 and 96 of #668)
3. **Native Error Handling**: The C++ proxy functions (`ReadOrientationProxy`, `ReadEphemerisProxy`, the five `FindWindows*` proxies of the CSPICE window searches, and the kernel writers and loaders, #706) return `bool` instead of throwing exceptions across the P/Invoke boundary. On failure, call `GetLastErrorProxy()` for the error message. The `SpiceApi` class wraps this pattern and throws `SpiceException` (an `InvalidOperationException`, `ShortMessage` and `LongMessage` from `GetLastErrorShortProxy()` and `GetLastErrorLongProxy()`) for SPICE's error, `InvalidOperationException` for another failure of the native layer, with the native message (R03 of #668).
4. **Native Resources**: Properly free unmanaged memory returned from native calls
5. **Time Systems**: Every `Time` names its `TimeScale`; read strings with `Time.Parse` (an untagged string needs `Parse(s, scale)`)
6. **Coordinate Systems**: Always specify reference frames for state vectors and transformations
7. **Mean vs Osculating Elements**: Always check `ElementsType` when working with orbital parameters:
   - Use `ToOsculating()` for TLE position/velocity calculations
   - Never call `ToStateVector()` directly on mean KeplerianElements
   - Use `Tle.Create()` only with mean elements of an Earth orbit in TEME (it validates `ElementsType.Mean`, `Frame.TEME` and
     the Earth, NAIF id 399, `ArgumentException` otherwise; `ToTle` refuses an orbit not about the Earth with
     `InvalidOperationException`, #607, and its identifiers before the fit with `Create`'s exceptions, #765)
   - NORAD catalog numbers are `int`, not `ushort`; values above 99999 use Alpha-5 encoding, and
     `NoradCatalogNumber` handles the conversion — never format the field by hand
8. **CCSDS OMM Handling**: When working with OMM files:
   - Use `Omm.Load()` (or `LoadAll()` for a catalog NDM), which checks the schema and the content by default
   - A document with several OMM messages (#679), or an OMM with several segments, headers, bodies, metadata or data sections, or blocks of a data section, throws `OmmParseException` (naming `LoadAll` for several messages) without the schema check (`CcsdsReadOptions.ValidateSchema`); with it (the default) the NDM/XML 4.0.0 schema, checked in the form of the document (a root `ndm` or `omm` without a namespace, every element unqualified as Space-Track and the writer write it, or every element below the root in the namespace; third round of #668), rejects the repeated elements first, `OmmValidationException`, but not several OMMs of an NDM; split it into one message per segment. An `ndm` without an OMM (empty, or of other messages only), which the NDM master accepts, is a schema error too, `OmmValidationException` where the reader's `OmmParseException` came before
   - A keyword whose value the data model refuses (out of its range, or an empty required string) throws `OmmParseException` naming the keyword and its value, with the data model's `ArgumentException` as inner exception, with or without the schema check for a value the schema accepts (the library's rules beyond the schema, #708, decided by S. Guillet, 2026-11-16; fourth round of #668; before, the `ArgumentException` crossed the reader); the data-model constructors keep their `ArgumentException`
   - Check `IsTleCompatible` (TLE parameters, `MEAN_ELEMENT_THEORY` SGP4, `REF_FRAME` TEME, `CENTER_NAME` EARTH) before calling `ToTle()`, which otherwise throws naming the keywords at fault (#679)
   - Use `Tle.ToOmm()` to convert TLE data for CCSDS-compliant archiving
   - COSPAR ID format conversion is automatic (OMM: "1998-067A" ↔ TLE: "98067A")
   - `ToTle()` throws when `NORAD_CAT_ID` (> 339999), `REV_AT_EPOCH` (> 99999) or `ECCENTRICITY` (≥ 1, #759) exceeds TLE capacity
9. **CCSDS OPM Handling**: When working with OPM files:
   - Use `Opm.Load()` (or `LoadAll()`), which checks the schema and the content by default
   - A document with several OPM messages (#679), or an OPM with several segments, headers, bodies, metadata or data sections, or blocks of a data section, throws `OpmParseException` (naming `LoadAll` for several messages) without the schema check (`CcsdsReadOptions.ValidateSchema`); with it (the default) the NDM/XML 4.0.0 schema, checked in the form of the document (a root `ndm` or `opm` without a namespace, every element unqualified as Space-Track and the writer write it, or every element below the root in the namespace; third round of #668), rejects the repeated elements first, `OpmValidationException`, but not several OPMs of an NDM; split it into one message per segment. An `ndm` without an OPM (empty, or of other messages only), which the NDM master accepts, is a schema error too, `OpmValidationException` where the reader's `OpmParseException` came before
   - A keyword whose value the data model refuses (out of its range, or an empty required string) throws `OpmParseException` naming the keyword and its value, with the data model's `ArgumentException` as inner exception, with or without the schema check for a value the schema accepts (the library's rules beyond the schema, #708, decided by S. Guillet, 2026-11-16; fourth round of #668; before, the `ArgumentException` crossed the reader); the data-model constructors keep their `ArgumentException`
   - Use `Spacecraft.ToOpm()` for archiving spacecraft state with maneuvers
   - Use `Opm.ToSpacecraft()` to restore spacecraft (requires naifId; `DRAG_AREA` its `SectionalArea` and `SOLAR_RAD_AREA` its `SolarRadiationArea`, one alone serving both, 13.10.0; `maxOperatingMass` and `clock` optional, a MASS above the maximum throwing, decision 77 of #668)
   - Use `Opm.ToStateVector()` for simple state vector extraction
   - Unit conversions (km↔m, deg↔rad) are automatic
   - Maneuver conversion is one-way: Spacecraft→OPM (OPM maneuvers are archival only; `Opm.GetManeuvers()` reads them in SI units)
   - A message in `EME2000` comes back in `Frame.ICRF`, turned by the 23 mas between them (OPM, OMM, OEM, CDM; #1098); never label ICRF values `EME2000`, nor `J2000`, which a message (OPM, OMM, OEM) means as `EME2000` (#1104, 13.5.0) while the code means the ICRF: never pass `Frame.Name` as the frame of a message
   - Never turn the covariance of `Opm.ToStateVector()`: it is in the frame of the state whatever `COV_REF_FRAME`; a TEME state of another `REF_FRAME_EPOCH` comes back in ICRF (#1056)
   - `Opm.CreateFromStateVector` and `Spacecraft.ToOpm` write `REF_FRAME` as the CCSDS name of the frame: for `Frame.ICRF`, `GCRF` about the Earth and `ICRF` about another centre (13.5.0), or the one of the two `OpmExportOptions.ReferenceFrame` asks, the frame's own name otherwise (#339); a TLE, an orbit or a state in TEME is written on these axes, turned at the epoch of the message with its covariance (#1057: TEME is the OMM's; the reader still reads it); each `MAN_REF_FRAME` is the CCSDS name of the frame of its delta-V, that of the propagation, so `GCRF` for a TLE or an osculating TEME spacecraft (#841), the same name as `REF_FRAME` for these axes, the default of `ImpulseManeuver.ToOpmManeuverParameters()`, a label given written as given (#763: `EME2000` whatever the frame before 11.0.0)
   - User-defined parameters support custom mission-specific data
10. **Attitude Maneuvers**: When implementing attitude control:
   - Use `TriadAttitude` for fully-constrained orientation (eliminates roll ambiguity)
   - Use single-vector attitudes (`NadirAttitude`, `ProgradeAttitude`, `NormalAttitude`, etc.) only when roll is unconstrained
   - Use `NormalAttitude` / `AntiNormalAttitude` for plane-change burns (h = r × v)
   - Ensure body vectors and reference vectors are not collinear (`MinVectorSeparation`, 5 degrees by default, in [1e-14, π/2] rad)
   - Use `Spacecraft.Front`, `Spacecraft.Up`, etc. for standard body frame directions; use instance `BodyFront`, `BodyRight`, `BodyUp` for non-standard frames
   - Custom body axes must be finite, non-zero, orthogonal and right-handed (`BodyRight.Cross(BodyFront) == BodyUp`)
   - The single-vector attitudes use `GetBodyAxis(bodyAxis)` (`BodyAxis.Front` by default), the impulse attitude `GetBodyAxis(BodyAxis.Front)`, the TRIAD factories `BodyDown`/`BodyFront` and `BodyFront`/`BodyUp`, and the `BodyAxis` constructor of `TriadAttitude` its two axes, all on the spacecraft of the plan that last held the maneuver, with the static axes before any plan (decisions 46 and 69 of #668); the `Vector3` constructor of `TriadAttitude` takes literal vectors
   - Use `IAttitudeTarget` with `TriadAttitude` to mix orbital directions (`OrbitalDirectionTarget.Prograde`, etc.) and celestial targets (`CelestialAttitudeTarget`)
   - Use factory methods `TriadAttitude.CreateLvlh()` and `CreateProgradeWithSunTracking()` for common operational attitudes (on the spacecraft's instance axes)
   - Use `Instrument.GetBoresightInSpacecraftFrame()` and `GetRefVectorInSpacecraftFrame()` for instrument-based pointing
11. **Geopotential Gravity**: When working with spherical harmonic gravity models:
   - Pass `GeopotentialModelParameters` to `CelestialBody` constructor to enable geopotential
   - Use degree 10 for typical LEO accuracy; degree 2 for J2-only analysis
   - EGM2008 model file: `Data/SolarSystem/EGM2008_to70_TideFree` (degrees 2-70)
   - `GeopotentialGravitationalField` is NOT thread-safe — one instance per thread; a propagation builds its own from the body's model, so a geopotential body is shared by propagations (R06 of #668)
   - `GeopotentialModelParameters.Egm2008(degree)` is EGM2008 embedded to degree 70; `PropagationOptions.Geopotential` fills a central body without a model (a TLE's point-mass Earth included) and throws for another model
   - Legendre functions use geodesy normalization without Condon-Shortley phase
   - The model file starts at degree 2; degrees 0 and 1 are handled as zeros internally; a field of degree 0 or 1 is the point mass of its central term in the frame of the state, without the body's orientation
   - A degree above the model file throws `ArgumentOutOfRangeException` (`maxDegrees`), a file missing a harmonic (n, m) with 2 ≤ n ≤ degree `ArgumentException`, when the body or the field is built (#689)
   - A model of the Earth computes the solid Earth and pole tides (14.0.0), `WithoutTides()` removes them; a model file of any body takes its tide last, `SolidTide.FromLoveNumber(k2, TideSystem.TideFree, bodies)`, `SolidTide.Iers2010(tideSystem)` for the Earth, or `SolidTide.None`; `PropagationOptions.RelativisticCorrection` adds relativity, off by default
   - The harmonics take the constants of the model (#410): EGM2008's GM 3.986004415e14 m³/s² (TT) and radius 6378136.3 m for `Egm2008`, or those given with a file, as its body and its axes (#1136); the central term takes the one GM of the body, `CelestialItem.GM`: 3.986004415e14 m³/s² (TT) for the Earth, the kernels' for another body, or the one given (`gravitationalParameter:`)
12. **Force Models (Drag & SRP)**: When working with atmospheric drag or solar radiation pressure:
   - Default drag coefficient (Cd) is **2.2** (free-molecular flow for satellites), not 0.3
   - Drag reads the central body's atmosphere: an Earth without a model takes NRLMSISE-00 at nominal space weather, Mars `MarsStandardAtmosphere` (14.0.0); another central body needs a model (#674); no drag beyond the sphere of influence of the body
   - Atmospheric drag uses **atmosphere-relative velocity** (body-centered velocity minus co-rotation)
   - SRP includes **Cr coefficient** from `Spacecraft.SolarRadiationCoefficient` (default 1.0; typically 1.0 to 2.0, finite and not negative)
   - SRP uses **continuous shadow fraction** (partial/annular eclipses reduce SRP proportionally); the adaptive RK7(8) ends a step at each shadow contact, the zeros of c − (a + b) and c − |a − b| per occulting body, so that no step holds one but within 1 ms of its ends, a contact passed twice within one step and the crossing of two shadows (#445; fixed step and Velocity-Verlet unchanged)
   - Both forces use **dynamic mass** via `GetTotalMass()` (accounts for fuel consumption during propagation)
   - Use `CelestialItem.ShadowFraction()` for eclipse geometry calculations
13. **CelestialBody Thermal Properties**: `CelestialBody` supports optional `thermalEffectiveTemperature` (K) and `thermalEmissivity` (0-1) constructor parameters for thermal radiation pressure modeling. Typical values: Earth T_eff=254K, emissivity=0.95. The mass of a body built from custom parameters (the protected constructors of `CelestialItem` and `CelestialBody`, both `Star` constructors) is finite and not negative, or `ArgumentOutOfRangeException` (`mass`) before anything is built or read; a mass of 0 is accepted, its GM of 0 refused where a GM is needed (#929). A natural body keeps the GM, and the mass GM / G, its data provider gives, 0, NaN, an infinity or a negative value included, refused, a GM finite and above 0 required, by the users of an orbit about it (the conversions, the two-body motion, an impulse's centre, a propagation about it, `LambertSolver.Solve`, `CreateFromGaussMethod`), the other uses taking it as it is (the scalar members' IEEE values, the point-mass acceleration), a third body of a propagation refused when its GM is NaN, ±Infinity or negative (`ArgumentException` at the start of the run, before the re-arm; a GM of 0 accepted, #940) (#935, decided by S. Guillet, 2026-12-07). A `Star` takes a catalog number from 0 to 1147483647, the range whose identifier (1000000000 plus it) is a star's; another throws `ArgumentOutOfRangeException` (`catalogNumber`) first, before the name and the mass (#936).
14. **Public API** (#668, lot L0; `docs/contributing/public-api.md`, the root `CLAUDE.md`, "Public API"):
   - A public member's XML comment compiles: a cref that does not resolve or names several overloads, a stale or missing param tag are build errors (#556)
   - Its name follows D2's N1 to N3 (`NamingRuleTests`, namespaces and each overload included), an options type and parameter D1 (`OptionsConventionTests`: also no two bool parameters, no double named Step, Duration or Tolerance without Seconds, sibling settings of one type and default), with no violation since lot L9 (their baselines emptied and removed); no two public types of the twelve implicit namespaces (`IO.Astrodynamics.Coordinates` since #995) share a simple name, nor one with the SDK's (`PackageImplicitUsingsTests`), and its words are English or in `cspell.json` (the cspell step of the CI over `ApiConventions/public-names.txt`); the CA naming rules (`AnalysisModeNaming` All) and CA1050 are build errors since lot L9, their exceptions in `IO.Astrodynamics/GlobalSuppressions.cs`, each with the decision that keeps the name (the six CA1724 pairs of D2 N8 and decision 114 of #668)
   - A member a table of `docs/` or `README.md` cites is public (`DocumentationTableMembersTests`), an internal one only after the word "internal" in its cell, any one in a column headed Implementation
   - A new member is documented in its reference page of `docs/` and listed under Added in `docs/contributing/versioning.md`; a member renamed or replaced is renamed or removed outright, with no `[Obsolete]` forwarder, and listed there under Changed as a Breaking entry with its migration on the same line, or under Removed with what replaces it (decided by S. Guillet, 2026-11-19); each entry one line, as "Releasing" in `docs/contributing/versioning.md` describes

## Code Quality Standards

Per CONTRIBUTING.md:
- OOP, SOLID, and DRY principles required
- Unit test coverage must exceed 95%

The rules for expected values, references and thresholds, and the repository process (authorship, design first,
citations, releases), are in the root `CLAUDE.md`: "Validation and Thresholds" and "Repository Process".
- Feature branches required before merge