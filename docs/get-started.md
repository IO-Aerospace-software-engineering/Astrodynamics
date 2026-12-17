# Quick Start

## Install

```bash
dotnet add package IO.Astrodynamics
```

One package, no licence key, LGPL-3.0-or-later. It provides the whole API: orbital mechanics, SPICE
integration, numerical propagation with both integrators, maneuvers, attitude control, geometry
searches, Earth orientation frames, batch and Monte Carlo analysis, conjunction assessment, and
CCSDS OMM, OPM and CDM support.

The package targets `net10.0` and bundles the native CSPICE interop library for `win-x64`,
`linux-x64`, `osx-arm64` (Apple Silicon) and `osx-x64` (Intel). The right one is resolved
automatically at build time.

A project that turns `ImplicitUsings` on (`<ImplicitUsings>enable</ImplicitUsings>`, the default of `dotnet new console`)
also imports twelve namespaces of the package, beside the SDK's: `IO.Astrodynamics`, `IO.Astrodynamics.Body`,
`IO.Astrodynamics.Body.Spacecraft`, `IO.Astrodynamics.TimeSystem`, `IO.Astrodynamics.Frames`,
`IO.Astrodynamics.OrbitalParameters`, `IO.Astrodynamics.SolarSystemObjects`, `IO.Astrodynamics.Propagator`,
`IO.Astrodynamics.Propagator.Integrators`, `IO.Astrodynamics.Maneuver`, `IO.Astrodynamics.Math` (the package's
`build/IO.Astrodynamics.props`, 11.0.0) and `IO.Astrodynamics.Coordinates` (`Planetodetic`, `ReferenceEllipsoid`, 13.0.0,
[#995](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/995)). `<IOAstrodynamicsImplicitUsings>false</IOAstrodynamicsImplicitUsings>` turns
them off; the other namespaces (`IO.Astrodynamics.Ccsds`, `IO.Astrodynamics.Ssa`, ...) are imported as usual.

!!! note "Coming from `IO.Astrodynamics.Pro`"
    Replace the package reference with `IO.Astrodynamics` 10.0.0 or later and drop the licence key.
    Namespaces are unchanged. The only code edit concerns the static `Frames` accessor, which is
    gone: write `Frame.GCRF`, `Frame.CIRS` and `Frame.TIRS` instead. See
    [Versioning](contributing/versioning.md).

## Load SPICE Kernels

Most calculations require kernels before any ephemeris, frame, or geometry work. Four files of NAIF's generic kernels
are the first set: without `gm_de440.tpc` the bodies read no GM (`BODYnnn_GM`), and no two-body motion or propagation
about them can run.

| File | Content | Size | NAIF path (`https://naif.jpl.nasa.gov/pub/naif/generic_kernels/…`) |
|------|---------|------|------|
| `de440s.bsp` | Planetary ephemeris DE440, 1849 to 2150 (SPK) | 32.7 MB | `spk/planets/de440s.bsp` |
| `latest_leapseconds.tls` | Leap seconds, for UTC (LSK) | 5 kB | `lsk/latest_leapseconds.tls` |
| `pck00011.tpc` | Radii and IAU orientation models of the bodies (text PCK) | 131 kB | `pck/pck00011.tpc` |
| `gm_de440.tpc` | GM of the bodies (text PCK) | 12 kB | `pck/gm_de440.tpc` |

With these four the Earth's body-fixed frame is `IAU_EARTH`. Add `pck/earth_latest_high_prec.bpc` (the measured Earth
orientation, binary PCK) and `fk/planets/earth_assoc_itrf93.tf` (which makes `ITRF93` the Earth's frame) for the
precise Earth frame the ground stations and the drag use; the tutorials list what they need on top (the EGM2008
geopotential, the station kernels).

```bash
mkdir -p kernels && for k in spk/planets/de440s.bsp lsk/latest_leapseconds.tls pck/pck00011.tpc pck/gm_de440.tpc; do
  curl -fsSLo "kernels/${k##*/}" "https://naif.jpl.nasa.gov/pub/naif/generic_kernels/$k"; done
```

```powershell
New-Item -ItemType Directory -Force kernels | Out-Null
"spk/planets/de440s.bsp","lsk/latest_leapseconds.tls","pck/pck00011.tpc","pck/gm_de440.tpc" | ForEach-Object {
  Invoke-WebRequest "https://naif.jpl.nasa.gov/pub/naif/generic_kernels/$_" -OutFile ("kernels/" + ($_ -split "/")[-1]) }
```

Then load the folder (a path given as a `string`, a `DirectoryInfo` or a `FileInfo`). The examples of this
documentation name it `Data/SolarSystem`, the kernel folder of the library's tests: give the path of your own folder,
`kernels` above (a path that does not exist throws `ArgumentException`):

```csharp
using IO.Astrodynamics;

SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data/SolarSystem"));
```

You can also load an individual file, by its path (`kernels/de440s.bsp` above):

```csharp
SpiceApi.Instance.LoadKernels(new FileInfo("de440.bsp"));
```

A folder's files load in ordinal order of their names, component by component: where two of them define the same
variable or cover the same object, the later file wins, on every platform. Loading a path again furnishes only its new
files and keeps the precedence of the others; `SpiceApi.Instance.ReloadKernels(path)` reads a path again, on top, for a
kernel rewritten on disk. See [Kernel Management](guides/kernel-management.md).

## Compute A Basic Ephemeris

```csharp
using IO.Astrodynamics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;
using IO.Astrodynamics.SolarSystemObjects;

SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data/SolarSystem"));

var earth = PlanetsAndMoons.EarthBody;
var sun = new CelestialBody(Stars.Sun);
var epoch = new Time(2024, 6, 21, 12, 0, 0, TimeScale.TDB);

var stateVector = earth.GetEphemeris(epoch, sun, Frame.ICRF, Aberration.None);

Console.WriteLine($"Position: {stateVector.Position}");
Console.WriteLine($"Velocity: {stateVector.Velocity}");
```

## Create An Orbit

```csharp
using IO.Astrodynamics.OrbitalParameters;

var earth = PlanetsAndMoons.EarthBody;
var epoch = new Time(2024, 1, 1, 0, 0, 0, TimeScale.TDB);

var orbit = new KeplerianElements(
    7000000.0,                 // semi-major axis, m
    0.001,                     // eccentricity
    51.6 * Constants.Deg2Rad,  // inclination, rad
    100.0 * Constants.Deg2Rad, // right ascension of the ascending node, rad
    90.0 * Constants.Deg2Rad,  // argument of periapsis, rad
    0.0,                       // mean anomaly, rad
    observer: earth,
    epoch: epoch,
    frame: Frame.ICRF
);

Console.WriteLine($"Period: {orbit.Period().TotalHours:F2} hours");
```

## Parse A TLE

```csharp
using IO.Astrodynamics.OrbitalParameters;

var tle = new Tle("ISS (ZARYA)",
    "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
    "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

var epoch = new Time(2021, 1, 21, 12, 0, 0, TimeScale.TDB);
var sv = tle.ToOsculating(epoch);
```

A TLE holds **mean** elements. `ToOsculating(epoch)` runs SGP4/SDP4 and returns the osculating
state, which is the form every other API expects. See [TLE & OMM](tutorials/tle-and-omm.md).

## Propagate An Orbit

=== "Adaptive RK7(8)"

    The default: the adaptive Prince-Dormand integrator at 1e-9 with sub-step event refinement, an output every 60 s,
    the settings in one `PropagationOptions` value:

    ```csharp
    using IO.Astrodynamics.Body.Spacecraft;
    using IO.Astrodynamics.Propagator;
    using IO.Astrodynamics.Propagator.Integrators;

    // Inputs: orbit (StateVector), epoch (Time)
    // The NAIF id, the name, the dry mass (kg) and the orbit; the maximum operating mass and the on-board clock are
    // optional (MySat_CLK, 65536 ticks per second)
    var spacecraft = new Spacecraft(-1001, "MySat", 500.0, orbit);

    var window = new Window(epoch, epoch.AddHours(2));

    var solution = spacecraft.Propagate(window, new PropagationOptions
    {
        Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10 },
        ThirdBodies = new CelestialItem[] { Stars.SunBody, PlanetsAndMoons.MoonBody },
        AtmosphericDrag = true,
        SolarRadiationPressure = true
    });

    var final = solution.GetStateVector(window.EndDate);
    ```

    The orbit is on `PlanetsAndMoons.EarthBody`, which has no atmospheric model: its drag is NRLMSISE-00 at nominal
    space weather. Give the Earth an `IAtmosphericModel` for another one.

=== "Velocity-Verlet"

    The fixed-step symplectic integrator, its own step; the solution is read at any epoch, its cubic Hermite between
    the steps:

    ```csharp
    using IO.Astrodynamics.Propagator;
    using IO.Astrodynamics.Propagator.Integrators;

    // Inputs: epoch (Time), spacecraft (Spacecraft)
    var window = new Window(epoch, epoch.AddHours(2));

    var solution = spacecraft.Propagate(window, new PropagationOptions
    {
        Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10.0) },
        ThirdBodies = new CelestialItem[] { Stars.SunBody, PlanetsAndMoons.MoonBody }
    });

    var final = solution.GetStateVector(window.EndDate);
    ```

    Velocity-Verlet's error grows as the square of its step: a LEO day ends 974 km from Kepler at 60 s, 271 m at 1 s,
    where RK7(8) at its defaults ends 1.36 m from it.

## Next Steps

- [Ephemeris Queries](tutorials/ephemeris-queries.md) — query positions of planets, moons, and spacecraft
- [Coordinate Conversions](tutorials/coordinate-conversions.md) — frame transforms and Earth orientation
- [Orbit Creation](tutorials/orbit-creation.md) — Keplerian, equinoctial, and Cartesian representations
- [TLE & OMM](tutorials/tle-and-omm.md) — TLE parsing, OMM interchange, and SGP4 propagation
- [Numerical Propagation](tutorials/numerical-propagation.md) — high-accuracy orbit propagation with force models
- [API Reference](reference/index.md) — systematic type documentation
