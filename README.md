# IO.Astrodynamics

[![CI](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/actions/workflows/ci.yml/badge.svg)](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/actions/workflows/ci.yml)
[![CD](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/actions/workflows/cd.yml/badge.svg)](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/actions/workflows/cd.yml)
[![NuGet](https://img.shields.io/nuget/v/IO.Astrodynamics.svg)](https://www.nuget.org/packages/IO.Astrodynamics/)
[![Downloads](https://img.shields.io/nuget/dt/IO.Astrodynamics.svg)](https://www.nuget.org/packages/IO.Astrodynamics/)
[![License: LGPL-3.0](https://img.shields.io/badge/license-LGPL--3.0--or--later-blue.svg)](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/blob/main/LICENSE)

A modern .NET astrodynamics toolkit powered by NASA/JPL NAIF SPICE. IO.Astrodynamics delivers SPICE accuracy with a productive .NET API; a thin, stable C++ layer provides fast interop with CSPICE.

## Documentation

The reference documentation lives at **[docs.io-aerospace.org](https://docs.io-aerospace.org/)**:

- [Quick Start](https://docs.io-aerospace.org/get-started/) — install, load kernels, first calculations
- [Tutorials](https://docs.io-aerospace.org/tutorials/) — ephemeris queries, coordinate conversions, orbit creation, TLE & OMM, numerical propagation, maneuvers, geometry & visibility, mission design, conjunction assessment, covariance propagation, Monte Carlo, batch propagation
- [API Reference](https://docs.io-aerospace.org/reference/) — types, methods, and parameters
- [Guides](https://docs.io-aerospace.org/guides/) — kernel management, thread safety, high-fidelity propagation, Cosmographia export, validation
- [Standards & Units](https://docs.io-aerospace.org/standards-and-units/) — SI units, frame and time conventions
- [Contributing](https://docs.io-aerospace.org/contributing/) — how to contribute, versioning policy, migration notes

The single-file `DEVELOPER_GUIDE.md` of 10.x is a pointer to these pages since 11.0.0.

## Install

```bash
dotnet add package IO.Astrodynamics
```

Requirements:

- **.NET 10** — the package targets `net10.0` only
- **Supported runtimes**: `win-x64`, `linux-x64`, `osx-arm64`, `osx-x64`. Native CSPICE interop is bundled for all four and resolved automatically by the NuGet runtime asset layout
- **SPICE kernels**: you must supply the kernels required for your computations (see [Getting SPICE data](#getting-spice-data))

## Quick start (C#)

Load kernels once at startup, then query ephemerides, frames, and more.

```csharp
using System;
using System.IO;
using IO.Astrodynamics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

// Load required kernels (recursively) from your data directory
SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data/SolarSystem"));

// Moon state relative to Earth at 2000-01-01T12:00Z, expressed in ICRF
var earth = new CelestialBody(PlanetsAndMoons.Earth);
var moon = new CelestialBody(PlanetsAndMoons.Moon);
var epoch = new Time(new DateTime(2000, 1, 1, 12, 0, 0), TimeScale.UTC);

var state = moon.GetEphemeris(epoch, earth, Frame.ICRF, Aberration.None);

Console.WriteLine($"Position: {state.Position} m");
Console.WriteLine($"Velocity: {state.Velocity} m/s");
```

More worked examples: [docs.io-aerospace.org/tutorials](https://docs.io-aerospace.org/tutorials/).

## What you can do

- **Orbital parameters** — compute and convert State Vector, Keplerian, Equinoctial, TLE (mean and osculating). Mean elements keep their precision; use `ToOsculating()` before any state-vector math. NORAD catalog numbers beyond the 5-digit range are handled through the Alpha-5 convention, up to 339999.
- **Ephemerides** — SPICE-backed ephemeris for bodies, spacecraft, sites and stars, with light-time and stellar aberration corrections. A reference-body strategy avoids solar-system-barycenter round-trips, cutting SPICE calls and allocations for spacecraft- or site-relative ephemeris.
- **Numerical propagation** — central-body propagator with a segment-based loop and event-driven maneuver execution: EGM2008 geopotential gravity (degree/order up to 70, validated against GMAT) with the solid Earth and pole tides, atmospheric drag with co-rotation (Earth, Mars), solar radiation pressure with `Cr` and continuous shadow fraction, albedo and thermal radiation pressure, the relativistic correction, Battin's third-body perturbations, dynamic mass and fuel balance, dense output at the accuracy of the integrator (the continuous extension of order 8 of each step, #961); a state given at any date, carried to the window with every force and its covariance; the solution is the trajectory of the propagated spacecraft, read at the epoch asked, and `PropagationSolution.Sample` gives a grid of states on request. A 60-second ephemeris grid with 8-point Lagrange interpolation feeds the force models.
- **State transition matrix and covariance** — in RK7(8), the state transition matrix Φ, the sensitivity Ψ to Cd and Cr, and the covariance P propagated with the state (Auto by default on the options entry points: a covariance given at the window start is propagated at the cost of an explicit request, from about 1.5 times (point mass) to about 8 times (EGM2008 10x10 and drag) the run without it ([the cost of Auto](https://docs.io-aerospace.org/reference/covariance-propagation/)); `CovariancePropagationOptions.None` turns it off): RTN process noise, Cd and Cr as consider parameters with the extended covariance, the execution error of impulsive maneuvers (model of Gates), read at any epoch of the solution; `StateVector.WithRemediatedCovariance()` for an initial covariance that rounding made indefinite. Validated against central differences, a Monte Carlo (with its measured domain of validity) and GMAT.
- **Integrator** — the 13-stage Prince-Dormand RK7(8), adaptive or with a fixed step, with embedded 7th-order error estimate, PI step control and sub-step event refinement by bisection (~1e-10 s).
- **Maneuvers** — Lambert transfers, apogee/perigee height changes, plane and apsidal alignment, phasing, combined maneuvers, all triggered by industry-standard g-function zero-crossing event detection.
- **Space situational awareness** — conjunction screening and analysis, a probability of collision that follows the real motion and the bend of the uncertainty (the expected number of collisions of Hall, 2021), for every encounter and about any body, with the covariance of each participant propagated in RK7(8) to the time of closest approach (its source stated per participant), maximum probability at a single covariance, an optional non-linearity index, encounter quality indicators, and avoidance manoeuvre evaluation with each option propagated numerically and judged on the riskiest approach it leaves.
- **Batch and statistical analysis** — one `PropagationOptions` value for the settings of a run, batch propagation of many spacecraft, and Monte Carlo dispersion analysis with per-epoch statistics and RSS percentiles.
- **Attitudes** — instrument pointing, nadir/zenith, prograde/retrograde, normal/anti-normal, TRIAD fully-constrained 3-DOF pointing with orbital and celestial targets, configurable body axes.
- **Launch and mission analysis** — launch windows from a launch site to a target orbit, scenario definition and simulation, fuel budgets.
- **Atmospheric modeling** — unified `IAtmosphericModel` interface returning an `Atmosphere` record. Earth: U.S. Standard Atmosphere 1976 and NRLMSISE-00 with space weather, fixed or that of each day (`SpaceWeatherTable`, from GFZ's file of the daily indices). Mars: standard analytical model. Earth picks NRLMSISE-00 automatically when the full context is available.
- **Frames and coordinates** — ICRF (GCRF about the Earth), Ecliptic (J2000/B1950), TEME, Galactic, FK4, body-fixed/ITRF93, the CIO-based IAU chain (IAU 2006 precession with IAU 2000B nutation: GCRF, CIRS, TIRS, and the ITRS, `ItrsFrame`) with pluggable Earth orientation parameters and a reader of the IERS `finals2000A` files (`IersEarthOrientationParameters`), the ITRS as the Earth's body-fixed frame once the application sets its parameters (`Configuration.SetEarthOrientationParameters`), plus Equatorial, Horizontal, Planetodetic and Planetographic coordinates.
- **Time scales** — TDB, TT, TAI, UTC and GPS (`TimeScale`), calendars, days of year and Julian dates, with conversions.
- **Event finding** — distance, occultation, coordinate and illumination constraints; instrument field-of-view windows.
- **CCSDS messages** — OEM (Orbit Ephemeris Message), OMM (Orbit Mean-elements Message), OPM (Orbit Parameter Message) and CDM (Conjunction Data Message) reading, writing and schema validation, the OEM, the OPM and the CDM in text (KVN) and XML, with the trajectory of a propagated spacecraft as an OEM (`Spacecraft.ToOem`), bidirectional OMM↔TLE and OPM↔Spacecraft conversion and `EncounterCase.ToCdm()` export, a propagated covariance with its consider parameters (`CDRG_*`, `CSRP_*`) and the force model of the propagation.
- **Space-Track** — the trajectory and the maneuver notification an operator sends to space-track.org, as its handbook asks for them, and the radius, the air density effect and the tracking quality that its alerts give in their comments.
- **Spacecraft configuration** — clocks, fuel tanks, engines, instruments, configurable body axes.
- **Interoperability** — SPICE kernel and star-catalog handling, Cosmographia export, PDS archive tooling (generate, materialize objects, validate against XML schemas).
- **Math helpers** — vectors, matrices, planes, quaternions, Jacobians, Lagrange interpolation, geodesy-normalized Legendre functions with derivatives, SLERP/LERP.
- **CLI** — common tasks straight from the shell (see below).

## How it works

- **SPICE data**: you supply the NAIF kernels (ephemerides, planetary constants, leap seconds, mission data)
- **Native bridge**: a small C++ interop library talks to CSPICE for performance-critical calls
- **.NET SDK**: the rich, evolving API surface for modeling, propagation and analysis
- **CLI**: command-line tools built on the .NET SDK for quick analyses

Background reading: [SPICE concept](https://naif.jpl.nasa.gov/naif/spiceconcept.html) and [SPICE data](https://naif.jpl.nasa.gov/naif/data.html).

> **The C++ layer exists to communicate with SPICE.** Features and APIs land in the .NET projects; the C++ layer changes when a technical or ergonomic reason calls for it.

## Getting SPICE data

You provide the kernels relevant to your scenario. A common set:

- Leap seconds (e.g. `naif0012.tls`)
- Planetary constants (`.tpc` / PCK files)
- Ephemerides (e.g. `de440.bsp`, plus planetary and spacecraft SPKs)
- Frame kernels and spacecraft clocks as needed

Organize them in a directory and load them recursively:

```csharp
SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data/SolarSystem"));
```

A single file works too:

```csharp
SpiceApi.Instance.LoadKernels(new FileInfo("de440.bsp"));
```

See the [kernel management guide](https://docs.io-aerospace.org/guides/kernel-management/) for layout and precedence rules.

## Using the CLI

The CLI ships as a .NET global tool named `astro`:

```bash
dotnet tool install -g IO.Astrodynamics.CLI
astro --help
```

Or run it from a clone of this repository:

```bash
dotnet run --project IO.Astrodynamics.Net/IO.Astrodynamics.CLI -- --help
```

Available commands: `ephemeris`, `propagate`, `orientation`, `sub-point`, `angular-separation`, `celestial-body-info`, `orbital-parameters-converter`, `frame-converter`, `time-converter`, and the window finders `find-windows-from-distance-constraint`, `find-windows-from-occultation-constraint`, `find-windows-from-coordinate-constraint`, `find-windows-from-illumination-constraint`, `find-windows-from-fov-constraint`. The objects of a command are its positional arguments, NAIF identifiers or names, and everything else an option:

```bash
astro ephemeris MOON EARTH -K kernels --begin 2024-01-01T00:00:00Z --end 2024-01-02T00:00:00Z --step 12h --aberration LT+S --format csv
```

Every command writes text, csv or json (`--format`), the same fields in the three, each name with the suffix of its SI unit; rows are a json array, one object per line, and a record one object:

```text
$ astro sub-point MOON EARTH -K kernels --epoch 2023-01-01T00:00:00Z --as planetodetic --format json
{
  "longitude_rad": -1.1994983015378506,
  "latitude_rad": 0.21039826364982958,
  "altitude_m": 383170336.738278,
  "datum": "WGS84"
}
```

See the [command-line tool reference](https://docs.io-aerospace.org/reference/cli/) for the grammar, the formats, the exit codes and the help of each command.

## Native C++ interop

The native C++ library is a high-performance bridge to CSPICE. Features are added to the .NET SDK; the native library changes when the .NET SDK needs it (a CSPICE call, error reporting, performance). If you need to link it directly:

- Download prebuilt binaries from [Releases](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/releases)
- **Linux**: install the headers to `/usr/local/include/IO` and `libIO.Astrodynamics.so` to `/usr/local/lib`
- **macOS**: place `libIO.Astrodynamics.dylib` alongside your app (arm64 and x64 builds are provided) and include the headers
- **Windows**: place `IO.Astrodynamics.dll` / `.lib` alongside your app and include the headers

The native library and the .NET assembly must come from the same release — P/Invoke signatures are version-coupled. Prefer the .NET SDK for all new work.

## Contributing

Contributions to the .NET SDK, CLI, docs and tests are welcome; the native layer accepts only fixes and performance or stability improvements. Please read [CONTRIBUTING.md](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/blob/main/CONTRIBUTING.md) and the [code of conduct](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/blob/main/CODE_OF_CONDUCT.md). Security reports: see [SECURITY.md](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/blob/main/SECURITY.md).

## Sponsoring

Building and sustaining a .NET-first astrodynamics toolkit on top of SPICE takes significant effort: keeping pace with SPICE releases and kernel updates, evolving the .NET API, CLI and documentation, cross-platform packaging and CI, extensive tests and validation against reference data, new features and scenarios, and community support.

You can help by sponsoring the project through [GitHub Sponsors](https://github.com/sponsors/IO-Aerospace-software-engineering), through a company sponsorship to prioritize features, integrations or support, by backing specific issues, or by contributing kernel sets, scenarios and docs. Funds go to .NET SDK and CLI development, documentation and examples, validation datasets and automated QA, and release engineering across platforms.

## Services

The framework is free; IO Aerospace funds its development through services around it: annual support with a contractual response time, integration work, validation reports against reference trajectories, training, and a hosted MCP server for AI-assisted mission analysis. See [Services](https://docs.io-aerospace.org/contributing/services/), or get in touch through [io-aerospace.org](https://io-aerospace.org/).

## Disclaimer

**THIS SOFTWARE IS PROVIDED "AS IS" WITHOUT WARRANTY OF ANY KIND.**

IO.Astrodynamics is distributed under the GNU Lesser General Public License v3.0 or later (LGPL-3.0-or-later). By using this software, you acknowledge and agree that:

- The software is provided without any warranty, express or implied, including but not limited to the implied warranties of merchantability and fitness for a particular purpose
- The authors and contributors are not liable for any damages, losses, or consequences arising from the use or inability to use this software
- **Users are solely responsible for validating all results** before use in any application
- This software is **NOT certified for flight-critical, safety-critical, or life-critical applications**
- Independent verification and validation (IV&V) is required before use in operational mission planning or spacecraft operations
- Results should be cross-checked against authoritative sources (e.g. JPL Horizons, GMAT, FreeFlyer or equivalent tools) for critical applications

The algorithms implemented are based on publicly available literature and the NAIF SPICE toolkit. While we strive for accuracy, computational results may contain errors. **You assume all risk** associated with using this software.

See the [LICENSE](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/blob/main/LICENSE) file, together with [GPL-3.0.txt](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/blob/main/GPL-3.0.txt), for complete terms.

## License and acknowledgments

- License: LGPL-3.0-or-later — see [LICENSE](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/blob/main/LICENSE). The LGPL v3 incorporates the terms of the GNU GPL v3, supplied verbatim in [GPL-3.0.txt](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/blob/main/GPL-3.0.txt)
- Built on NASA/JPL NAIF SPICE, developed by the Navigation and Ancillary Information Facility (NAIF) at JPL
- The Earth orientation parameters of the tests (excerpts of `finals2000A.all`) are IERS Bulletin A data of the IERS Rapid Service/Prediction Centre at the U.S. Naval Observatory (https://maia.usno.navy.mil), in the public domain
- The measured orbits of the tests (excerpts of the precise orbits of Sentinel-1) contain modified Copernicus Sentinel data 2019, 2021 and 2023; the Ap index of their space weather is that of the GFZ Helmholtz Centre for Geosciences (CC BY 4.0, Matzka et al., 2021, https://doi.org/10.1029/2020SW002641), the F10.7 that of the Dominion Radio Astrophysical Observatory and Natural Resources Canada
