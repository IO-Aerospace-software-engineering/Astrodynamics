# Cosmographia Export

Propagated trajectories can be exported as SPICE SPK kernels for visualization in [JPL Cosmographia](https://naif.jpl.nasa.gov/naif/cosmographia.html) or other SPICE-compatible tools.

## Workflow

1. **Propagate** the spacecraft trajectory using `CentralBodyPropagator` or any other propagator.
2. **Write the ephemeris** over a window at a step to an SPK file using `Spacecraft.WriteEphemeris(file, window, step)`,
   or every kernel of the spacecraft (clock, frames, instruments, SPK and CK) into one directory with
   `Spacecraft.WriteKernels(directory, window, step)`, which also loads them until its handle is disposed
   ([Spacecraft](../reference/spacecraft.md#the-kernels)). The step sets the accuracy of the files alone
   ([The step of the kernels](../reference/spacecraft.md#the-step-of-the-kernels)): 60 s keeps a LEO at the floor of the
   file, about a millimetre.
3. **Load the SPK** in Cosmographia (or another SPICE viewer) alongside the standard planetary kernels.

## Example

```csharp
// Inputs: propagator (CentralBodyPropagator), spacecraft (Spacecraft)
// Propagate
var solution = propagator.Propagate();

// Export the trajectory over the propagated window as an SPK, sampled every 60 s
spacecraft.WriteEphemeris(new FileInfo("output/mission.bsp"), solution.Window, TimeSpan.FromSeconds(60.0));
```

The exported SPK uses the spacecraft's NAIF ID and covers the window given. Cosmographia can then render the trajectory relative to any loaded celestial body.

## Scenario Export

`CosmographiaExporter.ExportAsync(scenario, outputDirectory, step)` writes a simulated scenario to
`<outputDirectory>/<Mission>_<Scenario>`, which it replaces: the kernels of each spacecraft (clock, frame, CK, SPK and
instruments, the SPK and the CK over the window of the scenario at `step`, required since 12.0.0, #955 C10, where they
were written at the output step of the simulation), site and star, and the Cosmographia catalog files, among them `spice.json`, which lists the kernels.
`astro propagate` exports the same way, at its `--step`, and names the files it wrote ([command-line tool](../reference/cli.md#what-propagate-writes)). A step of zero or
less, or one that gives more epochs over the window than an array holds, throws `ArgumentOutOfRangeException` (`step`)
before anything is deleted or written.

The export checks its names first: each spacecraft, instrument, site and star name, and the export directory
`<Mission>_<Scenario>` the mission and scenario names form, make directories and files, so each is a portable file name,
the same on Linux, macOS and Windows: not empty, none of `/ \ : * ? " < > |` nor a control character, not `.` or `..`, no
trailing dot or space, and not a device name Windows reserves (CON, PRN, AUX, NUL, COM1 to COM9, LPT1 to LPT9, in any case,
alone or before a dot). A name that is not throws `InvalidOperationException` before anything is deleted or written
([#799](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/799),
[#822](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/822); before 11.0.0 a name holding a `/`
was written into nested directories, and a scenario named `/..` made the export delete the whole output directory). The
constructors of the objects do not check it: rename the object before the export.

The export then writes its kernels and its catalog into a new scratch directory, and replaces the previous export only
once everything is written: a writer that throws (a kernel variable SPICE cannot read, a spacecraft without a trajectory
or attitude, a star of fewer than three stored states) leaves the previous export as it was (#799; before 11.0.0
the previous export was deleted first). The catalog is written into the scratch directory too, before the previous
export is replaced; since #824 no input makes it throw. A failure while the previous export is deleted or the new
one copied, a full disk for instance, leaves part of either. The scratch directory is deleted in every case, and the
export leaves the kernels SPICE holds as they were: the clock kernel it loads while it writes a CK is unloaded after
(the sequence of `Spacecraft.WriteKernels`; the frame kernel was loaded too before 11.0.0, which changed no byte).

The export refuses, with `InvalidOperationException` before anything is deleted or written, to replace a previous export
SPICE holds: `<Mission>_<Scenario>` loaded with `LoadKernels`, a loaded directory above it or inside it, or a file of it
that SPICE holds, a meta-kernel's included (#799, decision 103 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668); before 11.0.0 it deleted the
export under SPICE's load, whose text kernels stayed in the kernel pool with the old content, and a later unload that
read them again failed). Unload it before the export, and load the new one after it.

The export refuses too, with `InvalidOperationException` before anything is deleted or written, two objects whose
names give the same files or define one name or code in its kernels (steps 8 and 8b of
[#850](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/850)):

- two spacecraft, two sites or two stars whose names have one upper-cased form (invariant culture), which write the
  same directory or file under `Spacecrafts`, `Sites` or `Stars` on a case-insensitive file system, and the same files
  on any when the names are equal ([#823](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/823);
  before, the last one written won with no exception);
- two objects whose frame kernels define one body or frame name
  ([#825](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/825)), which SPICE and Cosmographia
  would read from whichever kernel they load last: a spacecraft `S` defines the body `S` and its frame `S_FRAME`, an
  instrument `I` of it the frame `S_I`, a site `T` the body `T` and its frame `T_TOPO`, all upper-cased, so a spacecraft
  `A` with an instrument `B` and a spacecraft `A_B`, a spacecraft `A` and a spacecraft `A_FRAME`, or a site and a
  spacecraft of one name, are refused; the message names both objects and the name. A body name and a frame name are
  two name spaces: a spacecraft `X_TOPO` and a site `X` are exported;
- two objects whose frame kernels define one body code (`NAIF_BODY_CODE`) or one frame id (`FRAME_<id>_NAME`)
  ([#870](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/870), step 8b of #850), which SPICE
  would name, and for a frame class and centre, from whichever kernel it loads last: an instrument given the frame id
  of another spacecraft (NaifId × 1000) or its NAIF id, a spacecraft whose frame id is the NAIF id of another (`-1` and
  `-1000`), two instruments of two spacecraft given one id; the message names both objects, the code and its two names.
  Two default instrument ids, NaifId × 1000 − n, never meet each other nor a frame id, but one can be the NAIF id of
  another spacecraft (the first instrument of `-8`, `-8001`, and a spacecraft `-8001`).

Rename one of the objects, or give an instrument another id. An instrument named `FRAME`, or given the NAIF id of its
spacecraft, is refused when it is added to its spacecraft
([#812](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/812),
[#870](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/870)).

`observations.json` lists the observations (`InstrumentPointingToAttitude`) of every spacecraft of the scenario, and
holds no item for a scenario without one, since the loader file requires it
([#826](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/826); before, each spacecraft
rewrote the file, which kept the last one's only, and none was written without a spacecraft). The trajectory plot of a
spacecraft spans the period of its initial orbit, its lead a tenth of it; an open initial orbit, a parabola or a
hyperbola, has no period, and its plot spans the window of the scenario, as does an ellipse whose period a `TimeSpan`
cannot hold (29 227 years or more: the near-parabolic band, for instance)
([#824](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/824); before, the export threw
`InvalidOperationException` at the period, and `astro propagate` with an escape orbit exited with code 1).

The layout adds to the output directory `/<Mission>_<Scenario>/Spacecrafts/<name>/Orientation/<name>.ck` for the CK of
a spacecraft, usually the longest kernel: 31 characters plus the mission and scenario names and twice the spacecraft
name. SPICE takes a kernel path of at most 255 characters, so the export throws `ArgumentException` (parameter
`outputDirectory`) for a directory whose kernels would be longer, before it deletes or writes anything
([#673](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/673)); choose a shorter directory.
The scratch directory is a new directory of the system temporary directory (`Path.GetTempPath()`: `TMPDIR` on Linux and
macOS, `TEMP` on Windows), where the export loads the clock kernel of each spacecraft; their paths there, `<temp>/<6 to 12 characters>/Spacecrafts/<name>/Orientation/<name>.ck` for the CK, are
checked too, and the export throws `ArgumentException` without a parameter name when the temporary directory is the
longer one: choose a shorter temporary directory.

!!! info "Kernel compatibility"
    Ensure the Cosmographia session loads the same planetary and leap-second kernels used during propagation so that frames and epochs are consistent.

## See Also

- [Spacecraft](../reference/spacecraft.md)
- [Kernel Management](kernel-management.md)
