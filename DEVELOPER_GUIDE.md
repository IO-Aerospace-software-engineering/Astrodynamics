# IO.Astrodynamics.Net Developer Guide

The developer guide is the documentation site, [docs.io-aerospace.org](https://docs.io-aerospace.org/), built from the
pages of [`docs/`](docs/) in this repository, whose C# examples are compiled and run by the tests. This file held a
single-page copy of the guide up to 10.x; since 11.0.0 each of its former sections is a page of the site:

| Former section | Page |
|----------------|------|
| Introduction, Quick Start Guide | [Welcome](https://docs.io-aerospace.org/), [Quick Start](https://docs.io-aerospace.org/get-started/) |
| Standards and Units | [Standards and Units](https://docs.io-aerospace.org/standards-and-units/) |
| API Reference: SpiceApi, Configuration, MemoryDataProvider | [SPICE API](https://docs.io-aerospace.org/reference/spice-api/) |
| API Reference: Time, Window | [Time and Windows](https://docs.io-aerospace.org/reference/time-and-windows/) |
| API Reference: CelestialBody, CelestialItem | [Celestial Bodies](https://docs.io-aerospace.org/reference/celestial-bodies/) |
| API Reference: StateVector | [State Vector](https://docs.io-aerospace.org/reference/state-vector/) |
| API Reference: KeplerianElements, EquinoctialElements | [Keplerian Elements](https://docs.io-aerospace.org/reference/keplerian-elements/) |
| API Reference: Tle | [TLE](https://docs.io-aerospace.org/reference/tle/) |
| API Reference: Omm | [OMM](https://docs.io-aerospace.org/reference/omm/) |
| API Reference: Opm | [OPM](https://docs.io-aerospace.org/reference/opm/) |
| API Reference: Frame | [Frames](https://docs.io-aerospace.org/reference/frames/) |
| API Reference: Site, LaunchSite, Planetodetic, Planetocentric, Equatorial, Horizontal | [Sites](https://docs.io-aerospace.org/reference/sites/) |
| API Reference: Spacecraft, Engine, FuelTank, Instrument | [Spacecraft](https://docs.io-aerospace.org/reference/spacecraft/) |
| API Reference: Launch | [Mission Design](https://docs.io-aerospace.org/tutorials/mission-design/#launch-window-computation) |
| API Reference: Maneuver, ImpulseManeuver, impulse maneuvers | [Impulse Maneuvers](https://docs.io-aerospace.org/reference/impulse-maneuvers/) |
| API Reference: attitude maneuvers | [Attitudes](https://docs.io-aerospace.org/reference/attitudes/) |
| API Reference: LambertSolver | [Lambert](https://docs.io-aerospace.org/reference/lambert/) |
| API Reference: CentralBodyPropagator, TlePropagator | [Propagators](https://docs.io-aerospace.org/reference/propagators/) |
| API Reference: Geopotential Gravity Models, Atmosphere | [Force Models](https://docs.io-aerospace.org/reference/force-models/) |
| API Reference: Vector3, Quaternion, Matrix, Lagrange, Tsiolkovsky | [Math](https://docs.io-aerospace.org/reference/math/) |
| Enumerations | [Enumerations](https://docs.io-aerospace.org/reference/enumerations/) |
| Predefined Objects | [Predefined Objects](https://docs.io-aerospace.org/reference/predefined-objects/) |
| Best Practices | [Kernel Management](https://docs.io-aerospace.org/guides/kernel-management/), [Thread Safety](https://docs.io-aerospace.org/guides/thread-safety/) |
| Advanced Scenarios | [Tutorials](https://docs.io-aerospace.org/tutorials/), [High-Fidelity Propagation](https://docs.io-aerospace.org/guides/high-fidelity-propagation/), [Cosmographia Export](https://docs.io-aerospace.org/guides/cosmographia-export/) |
| Disclaimer and Validation | [Validation](https://docs.io-aerospace.org/guides/validation/) |
| Version Information, Breaking Changes in 8.5.0 and 8.6.0 | [Versioning](https://docs.io-aerospace.org/contributing/versioning/) |

## Building from source

The native library that the .NET library calls (CSPICE through the C++ layer) is not committed: build the one of your
platform and copy it into `IO.Astrodynamics.Net/IO.Astrodynamics/resources/` before the first test run, as
[CONTRIBUTING.md, "Building the native library"](CONTRIBUTING.md#building-the-native-library) describes (#772). From the
repository root, on Linux:

```bash
cmake -B build -DCMAKE_BUILD_TYPE=Release
cmake --build build --config Release --target IO.Astrodynamics
cp build/IO.Astrodynamics/libIO.Astrodynamics.so IO.Astrodynamics.Net/IO.Astrodynamics/resources/
cd IO.Astrodynamics.Net && dotnet test
```

A missing or stale native library fails `NativeLibraryCheckTests`, and the test classes that load the kernels, with
these commands. The NuGet package carries the native libraries
of every platform, built by CD: a user of the package builds nothing.
