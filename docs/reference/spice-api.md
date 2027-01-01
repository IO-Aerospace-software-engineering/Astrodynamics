# SpiceApi & Data Providers

## SpiceApi

`SpiceApi` is the singleton entry point for SPICE-backed operations.

SPICE reports its errors to the library only: the native layer sets SPICE to return from an error (`erract` RETURN) and
to print nothing (`errprt` NONE), and each method throws with SPICE's message. Before 11.0.0 SPICE also printed the
banner of every error on the standard output of the process, those the library handles included (a read past the
coverage of a kernel; 2888 banners in one conjunction analysis past its SPKs), which corrupted the output of a host
application such as a command-line tool ([#727](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/727),
decided by S. Guillet, 2026-11-17).

### SPICE errors

An error SPICE signals throws `SpiceException` (`IO.Astrodynamics.Exceptions`), an `InvalidOperationException`:
`ShortMessage` is SPICE's code, such as `SPICE(SPKINSUFFDATA)` for a state past the coverage of the SPKs,
`SPICE(FRAMEDATANOTFOUND)` for a frame past that of its data or `SPICE(KERNELVARNOTFOUND)` for a missing kernel variable;
`LongMessage` is SPICE's long message, empty for the errors that carry none (`prop2b_c`'s); `Message` names the call that
failed, then gives SPICE's message. The native layer reports both beside its message (`GetLastErrorShortProxy`,
`GetLastErrorLongProxy`), equal to what CSPICE gives for the same call. Every method below that the table says throws
`InvalidOperationException` with SPICE's message throws it, and so do the paths built on them (`GetEphemeris`, `ToFrame`,
the CSPICE searches of `CelestialItem`, `Site` and `Instrument`); a failure of the native layer that is not SPICE's (a
C++ exception with no SPICE error pending) stays an `InvalidOperationException`, and a frame name SPICE does
not know an `ArgumentException` whose inner exception is the `SpiceException`. Before 11.0.0 every one of them was an
`InvalidOperationException` (R03 of [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668),
structuring choice 10, decided by S. Guillet, 2026-11-19); a `catch (InvalidOperationException)` still catches them.

```csharp
try
{
    var moon = SpiceApi.Instance.ReadEphemeris(new Time(3000, 1, 1, TimeScale.TDB), 399, 301, Frame.ICRF, Aberration.None);
}
catch (SpiceException e) when (e.ShortMessage == "SPICE(SPKINSUFFDATA)")
{
    // past the coverage of the loaded SPKs: load one that covers the epoch
}
```

| Method | Description |
|--------|-------------|
| `LoadKernels(FileSystemInfo path)` | Load a kernel file or a directory of kernels, the path taken as what it is on disk, `ArgumentException` for one that does not exist; paths compared by components (#673); the files of a directory in ordinal order, component by component, the later file winning; only the files SPICE does not hold from a load of `SpiceApi` (11.0.0: before, a repeated load reloaded); `InvalidOperationException` for a binary kernel shorter than its file record or a file it cannot read, before SPICE reads it (11.3.1, [below](#a-binary-kernel-shorter-than-its-file-record)) |
| `LoadKernels(string path)` | The same, the path given as text |
| `ReloadKernels(FileSystemInfo path)` | Unload the loaded files of the path and load all its files again, on top (11.0.0: what a repeated `LoadKernels` did) |
| `ReloadKernels(string path)` | The same, the path given as text |
| `UnloadKernels(FileSystemInfo path)` | Unload the files a load handed SPICE, whether the path still exists or not; after a file or subdirectory of a loaded directory, its other files stay listed in its place (#673); a deleted SPK, CK, binary PCK or EK already dropped by an earlier native call is no longer listed, and its unload does nothing (#668); null throws `ArgumentNullException` (11.0.0: before, it returned) |
| `UnloadKernels(string path)` | The same, the path given as text |
| `ClearKernels()` | Unload all kernels (`kclear_c`) |
| `GetLoadedKernels()` | Inspect the loaded paths; a deleted SPK, CK, binary PCK or EK leaves the listing at the next native load, unload or write (#668), and a file a writer replaces leaves it before the write (#706) |
| `GetSpiceVersion()` | Read the underlying CSPICE version |
| `ReadEphemeris(...)` | Read state data, a `StateVector` (over a window, `StateVector`s; 11.0.0: typed `OrbitalParameters` before, R20 of #668) (throws `InvalidOperationException` with SPICE's message when the kernels give no state, #454); over a window, at the points of `Window.Sample(step)`, start + i·step in the time scale of the window start (UTC steps for a UTC window), i from 0 while within the window, the end included when it falls on the grid, each state the read of its epoch alone and labelled with it in that frame (#563; 11.0.0, #829: before, a UTC window across a leap second was read one step past its end) |
| `ReadOrientation(...)` | Read orientation data (throws `InvalidOperationException` on native error); a record of a CK segment without angular velocity has a zero angular velocity (#714); at the points of `Window.Sample(step)`, start + i·step in the time scale of the window start, i from 0 while within the window, in a buffer of the epochs read, each record labelled with the TDB epoch of the CK's record (#563; 11.0.0, #829: before, a UTC window across a leap second was read one step past its end) |
| `WriteOrientation(FileInfo, int, IEnumerable<StateOrientation>)` | Write orientation records as a type-3 CK (throws `ArgumentException` for records in more than one frame, #560, and for a path longer than 255 characters, #673; `InvalidOperationException` with SPICE's message when the writing or the last unload of the written CK fails, #668, or with the file system's for a path it rejects, #706); a file it replaces that `LoadKernels` loaded is unloaded first (#706) |
| `WriteEphemeris(FileInfo, int, IEnumerable<StateVector>)` | Write states as an SPK through the native writer, under `Star` and `Site` (throws `ArgumentException` for fewer than three states, states in more than one frame or a centre that is not a celestial body, #706, or that SPICE does not name, #714, and for a path longer than 255 characters, #673; `InvalidOperationException` with SPICE's message when the writing or the last unload of the written SPK fails, #668, or with the file system's for a path it rejects, #706); a file it replaces that `LoadKernels` loaded is unloaded first (#706) |
| `GetCelestialBodyInfo(int)` | Read the name, centre of motion, radii, GM and frame of a celestial body as a `CelestialBodyInfo` (11.0.0: the interop struct IO.Astrodynamics.DTO.CelestialBody, now internal, before, the same values; throws `ArgumentException` for an identifier that is not one, #560, or that SPICE does not name, #672) |
| `TransformFrame(Time, Frame, Frame)` | The rotation and angular velocity from one frame to another (throws `ArgumentException` naming `fromFrame` or `toFrame` for a name SPICE does not know, the error below its inner exception, 11.0.0; `InvalidOperationException` naming the frames and the epoch, then SPICE's message, when SPICE gives none for frames it knows: frame data that do not cover the epoch, #714) |
| `TransformFrame(Window, Frame, Frame, TimeSpan)` | The orientations at the points of `Window.Sample(step)`, start + i·step up to the window end, read lazily, the end read when it lies on the grid (11.0.0, #781: before, it was dropped even on the grid); a step of zero or less throws `ArgumentOutOfRangeException` (`stepSize`) at the call (decision 10 of lot L4 of #668: before, a zero step enumerated without end) |

`GetCelestialBodyInfo`, and so `new CelestialBody(id)` and the command `celestial-body-info` but for a barycenter (see
below), take the identifier of a celestial body: a barycenter (0 to 9), the Sun (10), a planet, a moon or a Lagrange point (101 to 999), or an identifier
from 1001 to 999999999 (an asteroid, a comet). Any other identifier, a spacecraft or an instrument (negative)
among them, throws `ArgumentException`: the native layer reads the centre of motion of any named identifier and ended the
process for a named spacecraft such as CASSINI (-82) before 11.0.0. So does an identifier of those classes that SPICE
does not name, by its built-in names or the loaded kernels (12345678, 2000003): its record held the name of a previous
call or undefined bytes (#672). An identifier of 1000000000 and above, a star of the
library (`CelestialItem.IsStar`, a `Star` being 1000000000 plus its catalog number), throws `ArgumentException` naming
`naifId` before any read of SPICE, from `GetCelestialBodyInfo`, `SpiceDataProvider.GetCelestialBodyInfo`, the
natural-body constructors and `CelestialItem.Create` alike, and `MemoryDataProvider.GetCelestialBodyInfo` with the same
message before its lookup, its `AddCelestialBodyInfo` refusing a record of such an identifier (`ArgumentException`
naming `celestialBodyInfos`, nothing of the call stored): build a `Star` from its catalog ([#931](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/931), decided by S. Guillet,
2026-12-07: before 11.3.1 the native layer classed it as an asteroid, so the record of such an identifier a kernel names
gave the Sun and 0, and the constructors then threw an `ArgumentException` "Invalid Naif Id" naming no parameter; the
native `CelestialBody::IsAsteroid` now stops below 1000000000, as `CelestialItem.IsAsteroid`). The same checks guard the ellipsoid of an occultation search whose frame is read from the
body (`FindWindowsOnOccultationConstraint` without frames, `ArgumentException` naming `frontBodyId` or `targetId`) and the
observer of `ReadEphemeris` by identifiers built as a celestial body. A Lagrange point (391 to 395) is the exception:
`CelestialItem.Create`, and so the observer of `ReadEphemeris`, builds it as a `LagrangePoint` without reading its body
information, whether the kernels name it or not (`Data/SolarSystem` names none of them). Its `InitialOrbitalParameters` are
its state at J2000 TDB about the Earth barycentre, null when the kernels do not cover that epoch or no kernel is loaded
yet, as for a planet the kernels do not chain to its barycentre, so that it is read at the epochs its SPK covers and an
epoch it does not cover gives SPICE's error naming that epoch ([#862](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/862),
decided by S. Guillet, 2026-12-05: before, `CelestialItem.Create` threw SPICE's error naming J2000; the public
`LagrangePoint` constructors keep reading their epoch, J2000 TDB by default), while `GetCelestialBodyInfo` and `new CelestialBody` of
an unnamed one throw. Every `LagrangePoint`, whichever path builds it, has the `CenterOfMotionId` and `BarycenterOfMotionId`
of the identifier rules of `CelestialItem`: 3 and 3 for L1 (391) and L2 (392), about the Earth barycentre; 10 and 0 for
L3 (393), L4 (394) and L5 (395), about the Sun and the solar system barycentre, its orbit about the Earth barycentre
whatever they are, and an item built from custom parameters about a point has the point's barycentre as its own
([#914](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/914): before 11.3.1, 10 and 3 for all
five). The record `GetCelestialBodyInfo` reads for a point a loaded kernel names (`NAIF_BODY_NAME`, `NAIF_BODY_CODE`)
gives the same ids, which the native layer computes by the same rules ([#928](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/928): before 11.3.1, the 399
and 3 of a moon of the Earth for all five). `new CelestialBody` of a barycentre, or of NOTO or NEW NORCIA (below) when no kernel gives them a
frame, throws `ArgumentException` naming `naifId` once it has read their information, which holds no frame: they are no
body ([#818](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/818), [#760](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/760); before 11.0.0 `InvalidOperationException`
"frame can't be defined").

The record of a site identifier, its body's identifier times 1000 plus its own (399013 for DSS-13, the body a planet or a
moon SPICE names), has its body as centre of motion and its body's barycentre as barycentre, 399 and 3 for DSS-13 as its
SPK segment ([#651](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/651): before 11.0.0 the Sun
and 0, the native layer classing every identifier above 1000 as an asteroid); `CelestialItem.IsAsteroid` is false for it.
An identifier of that form whose body SPICE does not name keeps 10 and 0 and stays an asteroid: SPICE's built-in names
include two ESA stations, NOTO (398989) and NEW NORCIA (398990), whose identifiers do not follow the rule, 398 being no
body.

A body the kernel pool gives no `BODYnnn_RADII` has radii 0, one it gives no `BODYnnn_GM` a GM of 0, and its frame is
still read (`cnmfrm_c`); a barycentre has no frame (an empty `FrameName`, `FrameId` 0). Before #672 a missing variable
left the GM 0 and the frame name undefined (Pallas, Nix, Hydra, Didymos and Dimorphos read GM 0; Elara a garbage frame).

The observer of `ReadEphemeris` by identifiers is a `Site` for a site identifier, its body's identifier times 1000 plus
its own (1 to 999), the body a planet or a moon that SPICE names (399013 is DSS-13 on the Earth): `new Site(id % 1000,
its SPICE name, new CelestialBody(id / 1000))`, whose constructor reads the site's state at J2000 TDB, so its SPK must
cover that epoch. An identifier of that form whose body SPICE does not name, NOTO (398989) and NEW NORCIA (398990), is an
object of the kernels read by its identifier, named as SPICE names it, so the read is `spkezr_c`'s from that identifier:
the state when its SPK is loaded, SPICE's missing-data error (`InvalidOperationException`) otherwise
([#750](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/750): before 11.0.0 it was built as a
site of the body 398 and threw `ArgumentException`, "The NAIF identifier 398 has no name in SPICE"); so is a frame
centre of that form on the reference-body path, the commands of the CLI build the same object (`ephemeris`,
`sub-point`), and so does `CelestialItem.Create` ([#760](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/760)). Any other identifier is built by `CelestialItem.Create`, a barycenter, a Lagrange point or a celestial body (#672: a
site observer was built as a celestial body, which threw or was built from undefined bytes). The state itself is
`spkezr_c`'s, which needs only the identifier. The commands of the CLI build their objects by identifier with the same
rule and the same site (since 11.0.0; before, any identifier from 100001 to 999998 was a site named `site<id>`), so a
site the loaded kernels do not name fails in both with "has no name in SPICE": load a kernel that names it, as the frame
kernel of `Site.WriteFrame` does, with its SPK. The two conditions, measured on a site from coordinates whose SPK
`Site.WriteEphemeris` wrote over two days of 2024 (fourth round of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668)): loaded alone, a read from the
site throws `ArgumentException` (`naifId`, "The NAIF identifier 399786 has no name in SPICE"); with the naming frame
kernel loaded too, `InvalidOperationException` with SPICE's message ("Insufficient ephemeris data ... at the ephemeris
epoch 2000 JAN 01 12:00:00.000"), the `Site` constructor reading the site at J2000 TDB. The read with the site as target
(`ReadEphemeris(epoch, 399, 399786, ...)`) needs neither: with `Aberration.None`, read the site as target from the
observer and negate the state (with LT, CN or +S the negation is not the state `spkezr` gives).

The observer of the reads by identifiers is built once per generation of the kernel pool ([#975](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/975),
decided by S. Guillet, 2026-12-14): while the provider of the process is the same `SpiceDataProvider` (that exact type,
a subclass can answer otherwise) and no `LoadKernels` or `ReloadKernels` that hands SPICE a file, `UnloadKernels` or
`ClearKernels` changed the pool, the reads by identifiers of one observer, of one epoch or over a window, label their
states with one instance, built at the first of them; a build that throws keeps nothing, so every read throws as before.
The states and the observer's data are bit for bit those of an observer built at each read, and equality, by NAIF
identifier, is unchanged; what changes is the instance: `ReferenceEquals(a.Observer, b.Observer)` holds between two such
reads, and the `Satellites` of that observer list the items built about any state it labelled (held weakly), where an
observer built at each read listed only its own. Another provider, whose data can change without a change of the kernel
pool (`MemoryDataProvider.AddCelestialBodyInfo`), builds the observer at every read. As for the static bodies (below),
the unload of a file a writer replaces and a binary kernel the registry drops once its file is deleted do not change the
generation. Before, each read built its observer, the whole cost of a read of one epoch: 100 to 180 µs and 19.5 KB for
the Moon, about 40 times the window read per state; 4.7 ms instead of 116 ms for 1000 reads of the Earth from the Moon
in ICRF, 26 ms instead of 153 ms in TIRS with LT (`EpochReadBenchmarks`, a cloud container, Linux x64), the read of the
frame's centre from the solar system barycentre, by identifiers, building its barycentre once too.

SPICE takes a kernel path of at most 255 characters (NAIF, SPICE Kernel Required Reading, "Recommendations on Kernel
File Naming"). `LoadKernels` hands it the full path, so a longer one fails with `SPICE(FILENAMETOOLONG)`; the native
writers `WriteEphemeris` and `WriteOrientation` throw `ArgumentException` for such a target before they write, where
CSPICE wrote a file under the name truncated to 255 and then failed before 11.0.0. The length counted is that of the
bytes handed to CSPICE, UTF-8 on Linux and macOS. `Spacecraft.WriteEphemeris` (the managed SPK writer) and the text
kernel writers write any path.

Each native load and unload, and the native writers, first close and unload the SPKs, CKs, binary PCKs and EKs whose
file, named by an absolute path, was deleted since its load. A name SPICE holds relative to the working directory, from
a meta-kernel's `KERNELS_TO_LOAD` or a direct C++ caller of `LoadKernelsProxy`, is left to SPICE whether its file was
deleted or not: after a change of working directory the name no longer tells, and KEEPER's own reopening of such a
kernel then fails with `SPICE(FILENOTFOUND)` once the working directory changed or the file was deleted. `LoadKernels`
always passes full paths. The native writers unload the file they wrote, which opens the other loaded SPKs or CKs
again: when that fails on such a kernel, `WriteEphemeris` and `WriteOrientation` throw `InvalidOperationException`
with SPICE's message and leave no error pending (fourth round of #668; before, they returned and the next kernel call
failed with a wrong error). A new file is written by then; a file the call replaces is unloaded before its removal, an
unload that fails the same way, and is then left on disk as it was, no longer loaded, nothing written (before, it was
removed and nothing written in its place). See [Kernel Management](../guides/kernel-management.md).

No C++ exception of the native writers or loaders crosses P/Invoke any more (#706): before 11.0.0 each ended the process
(`std::terminate`, exit code 134). `WriteEphemeris` (and so `Star.WriteEphemeris` and `Site.WriteEphemeris`) throws
`ArgumentException` naming `stateVectors`, before anything is written, for what the native writer rejects or cannot read:
fewer than three states (its own rule, whose message said "2 items or more"), states not all in the frame of the first
one (compared by name, ordinal), or a centre of motion that is not a celestial body (`IsCelestialBodyId`: a barycenter, the
Sun, a planet, a moon, a Lagrange point or an identifier from 1001 to 999999999; not a spacecraft, a site nor, since
11.3.1, a star of the library, [#931](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/931)), whose GM the native layer
read from a failed read, or that SPICE does not name, by its built-in names or the loaded kernels (a body built from custom
parameters of an identifier no kernel names; #714, where the native writer threw `InvalidOperationException`), an existing
file then kept byte for byte. A centre SPICE names whose GM the kernel pool lacks (ELARA, 507) reaches the native writer,
which throws `InvalidOperationException` "CelestialItem id507 can't be read: The variable BODY507_GM could not be found in
the kernel pool.", nothing written. A site's 1-minute step gives three states over two minutes, so `Site.WriteEphemeris` over a
shorter window throws. A path the native file system calls reject, a loop of symbolic links, makes the writers and
`LoadKernels` throw `InvalidOperationException` with the file system's message (POSIX `ELOOP`, "Too many levels of
symbolic links"). `LoadKernels` and `UnloadKernels` give SPICE's message of a failed native call in their
`InvalidOperationException` (#706; before, "You can have more details on standard output").

A writer that replaces a file `LoadKernels` loaded, by itself or in a loaded directory, first unloads it as
`UnloadKernels` does (#706): `GetLoadedKernels` no longer lists it, a directory being replaced by its remaining files, and
the new file is left unloaded, as the writers leave every file they write: load it again to read it. Before 11.0.0 the
native writers (`WriteEphemeris`, `WriteOrientation`, `Star.WriteEphemeris`, `Site.WriteEphemeris`,
`Spacecraft.WriteOrientation`) unloaded the file once after loading it once more, so the caller's load stayed in SPICE,
which held the replaced file, deleted but open, and read its data until the file was unloaded (on Windows, from the code,
not measured, the removal of the open file ended the process); `Spacecraft.WriteEphemeris` unloaded it in SPICE but left it listed. Every
writer now also unloads every other load of the file before the removal (a meta-kernel's, a direct C++ caller's, two
meta-kernels' included; `Spacecraft.WriteEphemeris` made one unload, which left the second load holding the replaced
data), whether its name is the writer's path or an absolute name whose symbolic links resolve through it, followed one
at a time: a symbolic link to the file, or the file in a directory loaded through a link, unloaded and no longer listed
(a directory replaced by its remaining files). Kept, as they still name what they named: a hard link to the file (the
replaced data stay on disk under it) and the file a symbolic link given to the writer names (the writer replaces the
link). Not found, so still loaded, and the replaced data still read: a relative name other than the writer's path (a
meta-kernel's `KERNELS_TO_LOAD` without an absolute path; relative to the working directory of its load) and a name that
differs only by the case of its letters on a file system that ignores it. A failed unload
of the file (the reopening of the other SPKs or CKs, on a deleted one SPICE holds under a relative name) throws
`InvalidOperationException` with SPICE's message and keeps the file on disk as it was, no longer loaded, nothing written:
`Spacecraft.WriteEphemeris` ignored that failure and replaced the file before #706.

The text kernel writers (`Clock.Write`, `SpacecraftFrame.Write`, `Instrument.WriteFrame`, `Instrument.WriteKernel`,
`Site.WriteFrame`, `SiteFrame.Write`) follow the same rule since decision 103 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668) (decided by S. Guillet,
2026-11-25): they rewrote a loaded file under SPICE's load, which a later `LoadKernels` skipped as a file already
loaded, so SPICE read the replaced content (a frame kernel rewritten for another spacecraft still named the first).
`Spacecraft.WriteKernels` and `CosmographiaExporter.ExportAsync` replace nothing SPICE holds: they refuse, with
`InvalidOperationException` before anything is written or deleted, a file or a directory SPICE holds, from
`LoadKernels`, a live `SpacecraftKernels` handle or a loaded meta-kernel, whose files the registry of `SpiceApi` does not
list: a native query reads SPICE's own list by the rule above, unloading nothing (decisions 80, 102 and 103 of #668), so
a meta-kernel's relative name other than the path is not found there either.

`TransformFrame` composes a TEME end through ICRF (#451), and so the frame of a site built from coordinates or of a site
from the kernels whose frame id no loaded kernel defines, the frame only the library holds, whose orientation is
`SiteFrame.GetStateOrientationToIcrf`, bit for bit `ToFrame`'s (fourth round of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668); before, its name went to SPICE,
which threw): within 9.3e-16 rad and 5.7e-20 rad/s of `sxform_c` in the frame kernel `Site.WriteFrame` writes for
the site (the same on Linux x64, Windows x64 and macOS arm64, CI run 43773937161). The frame of a site whose frame the kernels define and the frame of a spacecraft are
SPICE's by name. A CIRS or TIRS end, `Frame.CIRS`, `Frame.TIRS`, any `CirsFrame` or `TirsFrame` or a frame of those names
in any case, is composed through ICRF by its managed orientation, as TEME's
([#656](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/656); before, it threw).
A transformation SPICE cannot give between two frames it knows throws `SpiceException` (an `InvalidOperationException`)
"SPICE gives no transformation from {from} to {to} at {epoch}: " followed by SPICE's message, such as
`SPICE(FRAMEDATANOTFOUND)`'s "PCK data required to compute the orientation of the body-fixed frame ITRF93 for epoch 2199
AUG 22 04:00:00.000 TDB were not found. ..." past the coverage of the frame data
([#714](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/714); before, the native layer dropped
SPICE's message and the call named the coverage whatever the cause). A frame SPICE does not know throws
`ArgumentException` naming `fromFrame` or `toFrame`, also when the other end is TEME, CIRS, TIRS, an `ItrsFrame` or a site
frame only the library holds, that `SpiceException`, with `SPICE(UNKNOWNFRAME)`'s "The frame NOT_A_FRAME was not recognized as a known
reference frame.", its inner exception (R25 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668); see
[Frames](frames.md#names-spice-does-not-know)). A native caller of
`TransformFrameProxy` gets a NaN rotation and angular velocity with SPICE's message in `GetLastErrorProxy()` (the zero
quaternion with no message before).

SPICE names the axes of the ICRF `J2000`, and knows neither ICRF nor GCRF. Every member that takes a `Frame` hands it `Frame.ICRF` under
that name ([ICRF, GCRF and EME2000](frames.md#icrf-gcrf-and-eme2000)), and labels what SPICE returns with the frame given.

### A binary kernel shorter than its file record

`LoadKernels` refuses with `InvalidOperationException`, before CSPICE reads it and nothing of it loaded, a file CSPICE
cannot load safely, whether it is given by its path or found in a directory
([#941](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/941), decided by S. Guillet,
2026-12-08):

- a file that begins with the ID word of a binary kernel (`DAF/`, `DAS/`, `NAIF/DAF`, `NAIF/DAS`, `NAIF/NIP`) but holds
  fewer than the 1024 bytes of its file record, a truncated or corrupt kernel;
- a file the process cannot open for reading.

CSPICE N0067's load of such a file (`furnsh_c`, then `GETFAT`) fails to read its identity, then opens and closes a
Fortran logical unit it never set. Where that unit was another loaded kernel's, every later read of that kernel failed
with `SPICE(DAFFRNOTFOUND)` ("File record not found for file handle n") for the life of the process, f2c reading an empty
file `fort.<unit>` it made in the working directory. Before 11.3.1 such a load threw SPICE's error and, on some runs,
broke an unrelated kernel. A DAF of 1000 to 1023 bytes, which CSPICE loaded although it holds less than its file record,
is refused too. The native writers (`WriteEphemeris`, `WriteOrientation`, so `Star`, `Site` and
`Spacecraft.WriteOrientation`) no longer load such a target before they replace it: a target truncated by an interrupted
write is replaced, where the write failed with SPICE's error.

**Known limitation.** A file that a meta-kernel's `KERNELS_TO_LOAD` names is loaded by CSPICE itself, which the library
does not see: a truncated or unreadable kernel named there can still close the unit of another kernel. Load such files by
their paths, or check them before loading the meta-kernel.

### Units of the window searches

The window searches take the units of the library, except the coordinate search:

- `FindWindowsOnDistanceConstraint`: the distance in m, as `FindDistanceWindows` takes it (the native layer hands
  km to `gfdist_c`). Before 11.0.0 the kernel-spacecraft branch of `CelestialItem` and `Site` divided it by 1000 once
  more ([#466](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/466)).
- `FindWindowsOnCoordinateConstraint`: the value as `gfposc_c` takes it, km for a distance coordinate (X, Y, Z, range,
  radius, altitude) and rad for an angle; `FindCoordinateWindows` converts its metres.
- `FindWindowsOnIlluminationConstraint`: the surface point as `Planetodetic`, longitude and latitude in rad and the
  altitude in m above its datum (`Planetodetic.Datum`; none: the target's geodetic datum, WGS84 for the Earth, the
  ellipsoid of the kernels for every other body, #995), put on the radii of the kernels before the call; before 11.0.0 the
  altitude was read in km ([#488](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/488)). So
  does the CLI command `find-windows-from-illumination-constraint`. The method is ELLIPSOID, the only one `gfilum_c`
  supports, whatever its case and its leading or trailing whitespace; any other, DSK forms included, throws
  `ArgumentException`, where before 11.0.0 `gfilum_c`'s error was dropped and no window returned
  ([#682](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/682)). `gfilum_c` takes the normal
  of `surfnm_c` at the point, which its documentation states for a point on the ellipsoid: at a point above it, that
  normal is tilted from the geodetic normal by atan(k tan φ) − φ (0.110″ at DSS-13, 10.07″ at 100 km and 35°), and the
  window edges move by up to 1.6 s at 100 km; `Site.FindIlluminationWindows` measures the incidence from the geodetic
  normal, whatever the site ([Sites](sites.md#illumination),
  [#654](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/654)).

### Errors of the window searches

A search CSPICE cannot run throws `InvalidOperationException` with SPICE's message (a frame name SPICE does not know
throws `ArgumentException` naming the frame's parameter, SPICE's error as inner exception, R25 of #668): a
body or an epoch without ephemeris data, an epoch outside the coverage of the frame data or of the C-kernel, an
instrument whose kernel is not loaded (`INS<id>_FOV_FRAME` not found), a step SPICE rejects, a result cell that
overflows. So do the CSPICE paths of the searches on an observer (`WindowSearches`, `Site`, `Instrument`), and the CLI
commands `find-windows-from-*-constraint` end with it (exit code 1); the library's searches throw the exception of the
read that fails, SPICE's on the kernels (the illumination of a site, `Site.FindDayWindows` and the launch windows, the
library's searches whatever the site since
[#654](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/654)). Before the fourth round of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668) the native proxies printed the
error on standard output, dropped it and returned no window, which a caller could not tell from a condition that never
holds. The checks made before the native call keep their `ArgumentException`: a frame of the library SPICE does not
know in `FindWindowsOnCoordinateConstraint`, an occultation body without a frame, an illumination method other than
ELLIPSOID. A search SPICE runs returns every window it finds, up to the 10000 of its result cell; more throw
`InvalidOperationException` with the long message of CSPICE's `SPICE(WINDOWEXCESS)`, "Window has size, 20000,
cardinality 20000. Cannot insert an additional interval into the window." (the size counts the endpoints; the short code
is not in the message): before 11.0.0 the native layer copied the first 1000 and dropped the rest without an error, and
the cell of `gfilum_c` held 1000 ([#653](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/653)).

### Orientation kernels

`ReadOrientation` and `WriteOrientation` are the C-matrix pair of CSPICE's `ckgpav_c` and `ckw03_c`. Each record is
the rotation from its `ReferenceFrame` (the reference frame of the CK, the source of the rotation) to the spacecraft
frame, `vectorInSpacecraft = vectorInReference.Rotate(Rotation)`, with the angular velocity of the spacecraft relative
to the reference frame, expressed in the reference frame: the convention of `Frame.ToFrame` for that rotation, and of
`Spacecraft.GetOrientation`. On the external CK of the tests (PHSRM) it equals `pxform` from J2000 to its bus frame to 0 rad.

A CK segment without angular velocity (a type-1 CK, or a type-2 or type-3 CK written without rates) is read by `ckgp_c`,
which `ckgpav_c` skips with no error ("Segments containing only pointing data will be skipped over", `ckgpav_c` Restrictions
1): its records have the pointing `ckgp_c` gives and a zero angular velocity
([#714](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/714); before, the read threw "No
orientation found"). The CKs the library writes carry their rates.

Where several segments cover an epoch, each record is that of the segment `ckgp_c` reads: the one of highest priority
(the CK loaded last, and in a file its last segment) that gives a pointing within the tolerance. Its angular velocity is
the one `ckgpav_c` gives when that segment holds angular velocity (`ckgpav_c` then finds the same segment: its
candidates are `ckgp_c`'s that hold rates, in the same order), and zero when it holds none; the pointing or the rate of
a lower-priority segment is never returned (decided by S. Guillet, 2026-11-18). Before
[#724](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/724), `ckgpav_c` was read first, so
that a segment without rates loaded over one with rates gave the record of the one with rates: 1.54 rad from `ckgp_c`'s
pointing on two CKs as those of `tools/ck_priority_reference` (C++ `API.ReadOrientationProxyReadsAHigherPrioritySegmentWithoutAngularVelocity`),
and, at an epoch within the tolerance of the higher-priority segment, a record 0.5 s from the one `ckgp_c` takes. A CK holding rates
everywhere reads as before, bit for bit.

The priority is that of a search made in a fresh process, whatever the calls before the read. CSPICE keeps, for each
instrument, the segment of its last search and the interval over which that segment has the highest priority (the re-use
interval of `ckbsr.c`), and a search inside that interval takes the segment first. A search with angular velocity
(`ckgpav_c`, or `sxform_c` through `ckfxfm`, as `TransformFrame` to the spacecraft's CK frame) skips a segment without
rates that holds the epoch and does not shrink the interval by it, so that `ckgp_c` itself, called after it, can read
the lower-priority segment with rates. The read first voids that interval (a search at an encoded clock of -dpmax, before
every segment, lies outside it), then searches from the highest priority. In the first implementation of #724 it did
not: after a `TransformFrame` or a `ckgpav_c` at 500 s on the kernels of `tools/ck_priority_reference`, or after the
epochs of the same call in the gap of a CK without rates whose interpolation intervals are [300, 400] s and
[600, 700] s (`ckprio_gap.bc`), a read took the record of the CK with rates, 1.43 to 1.54 rad from `ckgp_c` in a fresh
process (C++ `API.ReadOrientationProxyFollowsTheSegmentPriorityAfter*`, `SpiceApiTest.ReadOrientation_FollowsTheCkSegmentPriority_After*`).
`TransformFrame` and CSPICE's own routines keep CSPICE's re-use interval.

`WriteOrientation` writes its records unchanged, in one interval of one segment tagged with the frame of the first
record: every record carries the same frame (another frame throws `ArgumentException` before the native call, which
ended the process before 11.0.0, #560), in increasing order of their encoded SCLK, and the spacecraft clock kernel
is loaded. To write the attitude of a propagated spacecraft, use `Spacecraft.WriteOrientation`, which writes its
attitude in this convention, in J2000 ([Attitude and kernels](spacecraft.md#attitude-and-kernels)).

### Two-body calls and element conversions

The ten raw conversions of `SpiceApi` that twinned the object API left the public API in 11.0.0, outright, with no
forwarder (R04 of [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), section 7 of the
re-baseline of #671, decided by S. Guillet, 2026-11-19); the library keeps them internal, the SPICE references of its
tests. Use the object API, whose results are the library's own computation, not CSPICE's: they agree with `prop2b_c`,
`oscltx_c`, `conics_c`, `eqncpv_c` and `evsgp4_c` to the tolerances of the tests, not bit for bit, and a two-body motion
about the Earth counts the TT seconds between its instants (#508), where `Propagate2Bodies` counted the difference of
the labels.

| Removed | Object API |
|---------|------------|
| internal `ConvertTleToStateVector(name, line1, line2, epoch)` | `new Tle(name, line1, line2).ToStateVector(epoch)` (SGP4 in `Frame.TEME`, the same `evsgp4_c`) |
| internal `ConvertStateVectorToConicOrbitalElement(stateVector)` | `stateVector.ToKeplerianElements()` |
| internal `ConvertStateVectorToConicOrbitalElement(stateVector, gm)` | `stateVector.ToKeplerianElements()` about an observer of that GM, a `CelestialBody` built from custom parameters |
| internal `ConvertEquinoctialElementsToStateVector(elements)` | `elements.ToStateVector()` |
| internal `ConvertConicElementsToStateVector(elements)` | `elements.ToStateVector()` |
| internal `ConvertConicElementsToStateVector(elements, epoch)` | `elements.ToStateVector(epoch)` |
| internal `ConvertConicElementsToStateVector(elements, epoch, gm)` | `elements.ToStateVector(epoch)` about an observer of that GM |
| internal `Propagate2Bodies(stateVector, dt)` | `stateVector.AtEpoch(stateVector.Epoch + dt).ToStateVector()` |
| internal `Propagate2Bodies(stateVector, gm, dt)` | the same about an observer of that GM |
| internal `Propagate2Bodies(stateVector, targetEpoch)` | `stateVector.AtEpoch(targetEpoch).ToStateVector()` |

Each proxy that reports through `GetLastErrorProxy()` clears it when it starts (#714), so the message read after a call is
that call's: before, it held the message of the last failure, about another call, until another failure replaced it.
`SpiceApi` reads it before any other native call: `ReadEphemeris` over a window checks every state before it rotates any
into a managed frame (TEME, CIRS, TIRS, the frame of a site from coordinates), since the rotation calls the native layer;
the rotation runs after the SPICE lock since 12.0.0 (#955). A
SPICE error with no long message is reported by its short one (`SPICE(ZEROVELOCITY)`), where the proxies that report through
the shared routine reported such an error as a success.

### Body names

`SpiceApi.Instance.TryGetNaifId(name, out naifId)` gives the NAIF identifier SPICE gives to a body name (`bodn2c_c`):
its built-in names (the planets, their moons and barycentres, the Sun, the solar system barycentre, the stations of the
DSN, many spacecraft) and those the loaded kernels assign (`NAIF_BODY_NAME`, `NAIF_BODY_CODE`), in any case, the
blanks compressed (choice 12 of [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668),
decided by S. Guillet, 2026-11-19). It returns false for a name SPICE does not know, a blank name and the text of an
identifier (`"399"`, which is not a name), throws `ArgumentNullException` for null, and reads the kernels loaded at
the time of the call, under the lock. The command-line tool names its objects through it. The CCSDS readers keep their
own kernel-free table of centre names.

### Example

```csharp
SpiceApi.Instance.LoadKernels(new DirectoryInfo("kernels/"));

foreach (var kernel in SpiceApi.Instance.GetLoadedKernels())
    Console.WriteLine(kernel);
```

## Configuration

Use `Configuration.Instance.SetDataProvider(...)` to swap between SPICE-backed and memory-backed data access, and
`Configuration.Instance.DataProvider` (public and read only since 11.0.0) to read the provider set.

### Read replicas of CSPICE

CSPICE is not thread-safe, so every SPICE call of the process takes one lock, and the grids a `CentralBodyPropagator`
reads when it is built (the ephemerides of its bodies every 60 s, the orientation of its central body) are read one
propagator at a time: constructors on several threads do not run faster than on one
([#966](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/966)).
`Configuration.Instance.SetSpiceReadReplicas(count)` (0 by default, at most 64; `Configuration.Instance.SpiceReadReplicas`
reads it) turns on read replicas: copies of the native library loaded at their own paths, each with its own CSPICE
state, kernel pool and lock, which read those grids outside the SPICE lock, so the constructors of propagators on several
threads read them in parallel. Set it to about the number of threads that build propagators; an example of propagations
on threads of your own is in [Your Own Threads](../guides/thread-safety.md#your-own-threads).

- **Every result is the same, bit for bit.** A replica is the same native code reading the same kernel files in the same
  order as the main instance. Its kernels are those the main instance holds at a version of the kernel set, raised after
  every native call that can change it (a load, an unload, a kernel write): a replica of another version is emptied and
  loaded again with each file of the main instance's list of loaded kernels (KEEPER), in its order, then its list is
  compared with the main instance's. The first use of a version therefore costs one load of those kernels per replica.
- **What a replica does not serve is read under the SPICE lock, as without replicas**: a read that finds no free replica,
  a kernel set a replica cannot load (a file deleted while the main instance holds it open, a relative name of a
  meta-kernel), an orientation while a CK is loaded (a CK search depends on the searches before it, #724), and a system
  that maps the copy onto the library already loaded.
- **Each replica is a file.** The copies are written in a directory of the system's temporary directory, one per
  process, at the first use of each replica; the directories of processes that no longer run are deleted at the next
  first use (a loaded library cannot be deleted on Windows). A replica holds about 13 MB with the kernels of the tests
  and opens the binary kernels again.
- **The lock order.** No thread holds the SPICE lock and the lock of a replica together: the version and the list of the
  main instance are read under the SPICE lock, which is released before the replica is loaded or read.
- **The choices of the design** (PR [#989](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/989),
  decided by S. Guillet, 2026-12-15): the setting `SetSpiceReadReplicas`; a read never waits for a replica, it falls back
  to the main instance; the copies in a directory per process of the system's temporary directory; the orientations on
  the main instance while any CK is loaded, the ephemerides still on the replicas; the two grid caches of a propagation
  as the only readers.

## Data Providers

| Provider | Description |
|----------|-------------|
| `SpiceDataProvider` | Default provider using SPICE kernels for production use |
| `MemoryDataProvider` | In-memory provider for testing without kernel files |

### The provider seam

A provider implements `IDataProvider`, three members in domain types:

| Member | Returns |
|--------|---------|
| `FrameTransformationToIcrf(in Time epoch, Frame source)` | The orientation of the frame relative to ICRF, a `StateOrientation` labelled with the frame |
| `GetEphemeris(in Time epoch, ILocalizable target, ILocalizable observer, Frame frame, Aberration aberration)` | The state of the target from the observer, a `StateVector` (11.0.0: `OrbitalParameters` before) |
| `GetCelestialBodyInfo(int naifId)` | The information of a celestial body, a `CelestialBodyInfo` (11.0.0: the interop struct IO.Astrodynamics.DTO.CelestialBody, now internal, before), never null |

`CelestialBodyInfo` is a sealed record of SI values: `NaifId`, `Name`, `CenterOfMotionId`, `BarycenterOfMotionId`,
`Radii` (a `Vector3`, m), `GM` (m³/s²), `FrameName`, and the optional `FrameId` (0 when not given) and `J2`, `J3`, `J4`
(NaN when not given, as SPICE gives them for a body without them); two records are equal when every value is. The record
`SpiceApi.GetCelestialBodyInfo` reads is the native one field for field, bit for bit. The interop structs of the native
layer, `IO.Astrodynamics.DTO`, are internal since 11.0.0 (R04 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668)): eleven of them bore the names of
domain types (`CelestialBody`, `StateVector`, `Quaternion`, ...), so that a `using IO.Astrodynamics.DTO` made them
ambiguous.

A provider follows one exception contract, on which the library's handlers of missing data rely: an unknown name (a
frame) or identifier (a body) throws `ArgumentException` naming the parameter; a known item without data at the date
throws `InvalidOperationException` (`SpiceException` on SPICE). Before 12.0.0 it ran under the SPICE lock for an
ephemeris read in TEME, CIRS or TIRS; since [#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955)
`ReadEphemeris` reads and checks its J2000 state under the lock and rotates it into such a frame after it, each SPICE
call taking the lock itself ([The Lock Order](../guides/thread-safety.md#the-lock-order)). A provider still must not
read `PlanetsAndMoons`, `Stars` or `Barycenters` from code the SPICE lock may hold (#623).

The reads of the native layer call `spkez_c` with the identifiers, not `spkezr_c` with their text: the same states and
the same messages, `spkezr_c` being the translation of the names, then `spkez_c`, 0.18 µs a read less; a kernel that
gives a body the name of another body's identifier no longer redirects the read of that identifier
([#971](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/971), a native change for performance,
decided by S. Guillet, 2026-12-14). A window read in a frame only the library holds (TEME, CIRS, TIRS, an `ItrsFrame`)
with a light-time correction, from an observer that is not the frame's centre, rotates each state at the epoch of the
centre (#739) and reads the centre's light time in three batches over the window, the observer and the centre from the
solar system barycenter at each epoch and the centre at the first corrected epoch, instead of three reads per epoch;
a later iteration of a converged correction (`CN`, `XCN`) reads one epoch at a time, and so does a window whose batch
SPICE cannot give, which then throws the error of the read of one epoch: every state the same double (#971, decided by
S. Guillet, 2026-12-14: the first iteration only).

The orientation grid of a propagation (the central body's frame, every 60 s over the window, read where a force reads the
orientation) is read in one native call per 500 epochs, `TransformFramesProxy`, each under one acquisition of the SPICE
lock, instead of one call and one acquisition per epoch: each epoch the body of `TransformFrameProxy`, so the same
doubles, with the error management of SPICE set once per call; the call stops at the first epoch SPICE fails, with its
message in `GetLastErrorProxy()`. It applies to a base `Frame` read by its SPICE name through a `SpiceDataProvider`
(not ICRF, and not a frame routed to TEME, CIRS or TIRS); a grid any of whose epochs SPICE cannot give, or any other
frame, is read point by point as before, which keeps a point outside the coverage as unavailable and throws for a frame
SPICE does not know ([#966](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/966), design PR
[#982](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/982), a native change for performance,
decided by S. Guillet, 2026-12-15). Before, the constructors of propagators on several threads waited on each other's
1445 acquisitions a day, so that the construction ran slower on 4 threads than on 1.

### Which provider an object reads

`Configuration.Instance.DataProvider` is the provider of the process, which `SetDataProvider` replaces. The objects
read it by three rules (structuring choice 1 of #668, decided by S. Guillet, 2026-11-19); there is no scoped provider in
11.0.0.

| Object | Provider it reads |
|--------|-------------------|
| An object the caller builds: `new CelestialBody(...)`, `new Site(...)`, `new Frame(name)`, a spacecraft | The provider set when it is built, for its life |
| A static body: `PlanetsAndMoons.EarthBody`, `MoonBody`, `Stars.SunBody`, the `Barycenters` | The provider of its first read that succeeds, for its life (see below) |
| The observer of `SpiceApi.ReadEphemeris` by identifiers | The provider of the process at the read; on a `SpiceDataProvider`, one instance per identifier and generation of the kernel pool, built at its first read (#975) |
| A static frame: `Frame.ICRF`, `Frame.ECLIPJ2000`, `Frame.ITRF93` and the other SPICE frames of `Frame` | The provider of the process at each transform (11.0.0; before, the provider set when the type `Frame` was first used, for the life of the process) |
| A managed frame of the IAU chain: `Frame.TEME`, `Frame.CIRS`, `Frame.TIRS`, a `TirsFrame`, `TemeFrame` or `ItrsFrame` built with Earth orientation parameters | No provider: the library computes it, from its own Earth orientation parameters (11.2.0 for `ItrsFrame`) |

### MemoryDataProvider

| Method | Description |
|--------|-------------|
| `AddCelestialBodyInfo(params CelestialBodyInfo[] celestialBodyInfos)` | Add the information of bodies, each under its `NaifId` (`ArgumentNullException` for a null array or record, `ArgumentException` (`celestialBodyInfos`) for a record of an identifier of 1000000000 and above, a star's, nothing of the call stored, #931); a `CelestialBodyInfo` since 11.0.0, the interop struct IO.Astrodynamics.DTO.CelestialBody, now internal, before |
| `AddStateVector(int naifId, Time epoch, StateVector stateVector)` | Add state vector |
| `AddStateOrientationToIcrf(Frame frame, Time epoch, StateOrientation stateOrientation)` | Add orientation; `ArgumentException` (`frame`) for ICRF (GCRF and J2000 are its other names), TEME, CIRS and TIRS, which the provider defines (#744), and ITRS, the name of `ItrsFrame` (11.2.0, #340) |

A read at an added epoch returns that entry. A read between entries is interpolated and never stored, so it depends on
the entries only, not on the reads before it (#548): an orientation is the exact spherical linear interpolation of the two
entries around it (`StateOrientation.Interpolate`), a state the 8-point Lagrange interpolation of the added states
nearest to the epoch by their own epochs, with the rule of the tables of a spacecraft (#742, see
[Spacecraft](spacecraft.md)): of two states nearer each other than a twentieth of the mean spacing of those 8, the one
farther from the epoch is left out and the next one outwards taken, since two nodes δ apart among nodes h apart amplify
the errors of the states by about h/δ (11.3.0, #859, decided by S. Guillet, 2026-12-05: before, every state was kept,
and the ISS's SGP4 states every 60 s with one more 11 ticks after the last read 5.1e3 m off SGP4, 8.7e-4 m since);
without such a pair the read is the former one, bit for bit, for states added under epochs in the order of their
own. A read strictly between the first and the last state of an item whose 8 nodes amplify the errors of the states by
more than 32 (the sum of the absolute values of their Lagrange coefficients) reads a balanced stencil instead, 4 states
on each side of the epoch spaced as their distance to it, as the tables of a spacecraft (11.3.0, #861, see
[Spacecraft](spacecraft.md#the-stored-states-across-an-impulse)): beside states added at a much shorter step, the 8
nearest lie on one side of the epoch. Of states added under different epochs whose own epochs
are one instant, the one added under the latest epoch is read between the entries, whatever the order of the adds.
The states sorted by their epochs are built at the first read after an add, so adding n states costs one sort, and a
read no longer sorts them; so are a frame's orientations in the order of their epochs, and the first and last epochs of
the entries, which bound the reads, are kept by each add, so a read no longer enumerates the entries (11.3.1, #922). Missing data throw `InvalidOperationException`, which the library's handlers of missing data catch (#680): a
state read for a target without entries or outside them and an orientation read outside a frame's entries, the type
SPICE throws for the same reads. A bad argument throws `ArgumentException` (#680, decided by S. Guillet, 2026-11-14): a
frame neither added nor known (below), from `GetEphemeris` too since #559, and the information of an identifier never
added, whose `ParamName` is `naifId`, the type and the
parameter `SpiceDataProvider.GetCelestialBodyInfo` throws for an identifier SPICE does not name or that is not a
celestial body's (#672); `new CelestialBody(id)` and `CelestialItem.Create(id)` of that identifier throw it too, on both
providers, except `CelestialItem.Create` of a Lagrange point (391 to 395), which reads the point's state and not its
information (above): a provider without that state at J2000 TDB builds the point with `InitialOrbitalParameters` null,
as SPICE for L3, whose state `Data/SolarSystem` lacks, and a read of the point at an epoch without its state throws
`InvalidOperationException` (#862, decided by S. Guillet, 2026-12-05: before, `CelestialItem.Create` threw it). A body whose barycentre's data, information included, the provider lacks builds with
`InitialOrbitalParameters` null and an infinite sphere of influence, as a body the kernels do not chain to its
barycentre (SPICE names every barycentre), and the orientation cache of a propagation keeps the points the entries do not
reach unavailable. Before 11.0.0 the state and orientation reads threw `ArgumentException` and the information of an
identifier never added `KeyNotFoundException`.

`GetEphemeris` takes the stored states about the solar system barycentre in ICRF (a state stored in another frame is
rotated by the provider's orientation of it), subtracts them and rotates the difference into the frame asked by the
provider's orientation of that frame, r' = R r and v' = R v + ω × r' as `ToFrame`; a read in ICRF or GCRF is the
stored difference, unrotated. Besides the frames whose orientations were added, the provider knows ICRF and GCRF (the
identity), ECLIPJ2000 (SPICE's rotation of the J2000 obliquity, 84381.448″ about x; the default frame of the bodies)
and the managed TEME, CIRS and TIRS, in any case, and an `ItrsFrame` instance by its type (11.2.0, #340); another frame
throws `ArgumentException`. No orientation can be added under ICRF, GCRF, TEME, CIRS or TIRS, the frames it defines and
never reads from stored entries, nor under ITRS, the name of `ItrsFrame`, which computes its own orientation:
`AddStateOrientationToIcrf` throws `ArgumentException` naming `frame` for them, by name in any case, and stores nothing
(#744, decided by S. Guillet, 2026-11-18, and #340 for ITRS; before, an orientation stored under ICRF or GCRF was
returned by `FrameTransformationToIcrf` while `GetEphemeris` took the identity, and one stored under TEME, CIRS or TIRS
was never read). It holds geometric states
only: an aberration other than `Aberration.None` throws `NotSupportedException` (#559, decided by S. Guillet,
2026-11-17). Before 11.0.0 the ICRF difference came back labelled with the frame asked, and an aberrated read was
geometric.

The static objects of `Barycenters`, `PlanetsAndMoons` (`EarthBody`, `MoonBody`) and `Stars` (`SunBody`) read the
provider at the first read of a member that needs its data (see [Predefined Objects](predefined-objects.md)), so a
provider set before they are first read, and lacking their data, does not leave them unusable: each read throws the
provider's exception (`ArgumentException` naming `naifId` for missing information) until the data are there, and each
read goes to the provider set at its time, so that the data may be added to that provider or another provider set in
its place (a `SpiceDataProvider` and `LoadKernels`, for instance). Once read, an object keeps the provider it read its
data from, for its data and its ephemeris. A provider that gives one of them a GM or, for a body, radii of 0 (SPICE
before `LoadKernels`) makes the read throw `InvalidOperationException` naming the missing variable, and nothing is kept
(third round of #668). On the `SpiceDataProvider` their data hold for the kernel pool they were read from: the first read
after each `LoadKernels` or `ReloadKernels` that hands SPICE a file (a repeated load hands it nothing, 11.0.0), and after each `UnloadKernels` or `ClearKernels`, reads them again (data equal to those held keep the
instances held), so that a kernel loaded later, or unloaded, reaches them (third round of #668). Before
11.0.0 their type initializers read the provider, and one missing datum threw a `TypeInitializationException` that the
runtime keeps for the life of the process.

```csharp
var memoryProvider = new MemoryDataProvider();
memoryProvider.AddCelestialBodyInfo(new CelestialBodyInfo(NaifId: 399, Name: "EARTH", CenterOfMotionId: 10,
    BarycenterOfMotionId: 3, Radii: new Vector3(6378137.0, 6378137.0, 6356752.0), GM: 3.986004418e14,
    FrameName: "ITRF93", FrameId: 13000));
Configuration.Instance.SetDataProvider(memoryProvider);
```

## See Also

- [Kernel Management](../guides/kernel-management.md)
- [Time & Windows](time-and-windows.md)
