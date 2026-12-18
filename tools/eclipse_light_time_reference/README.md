# Eclipse light-time reference probe

A small .NET program that produces the measurements of choice B of the design of
[#1012](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1012) (the default aberration of the
public readers): what the light time changes in `CelestialItem.IsOcculted` and `CelestialItem.ShadowFraction`, whose
default is `Aberration.LT`. It is a developer tool, run by hand; the build and the test suite never run it. Its output
of 2026-12-18 is committed beside it (`eclipse_light_time_output.txt`).

It references the library of the checkout (the native library built and staged in `resources/` first, as `CLAUDE.md`
says) and loads the kernels of the tests (`Data/SolarSystem`). For three cases it steps `IsOcculted` of the Sun every
10 s with `Aberration.LT`, bisects each contact (any occultation, full occultation) to below a microsecond, bisects the
same contact with `Aberration.None` within 120 s of it, and reads the largest difference of `ShadowFraction` between the
two corrections every 0.5 s:

| Case | Front body | Observer state (`from`) |
|---|---|---|
| Earth shadow of a LEO | the Earth | two-body circular orbit, 400 km, i = 51.6°, about the Earth in ICRF, 6 h from 2025-01-01 TDB |
| Earth shadow of a GEO | the Earth | two-body circular orbit, i = 0, 24 h from 2025-03-20 TDB (eclipse season) |
| Total solar eclipse of 2024-04-08 | the Moon | a site at 96.8° W, 32.8° N, 200 m on WGS84 (near Dallas), its state about the Earth in ICRF, 17:00 to 20:30 UTC |

```bash
cd tools/eclipse_light_time_reference/probe
dotnet run -c Release
```

The light-time correction moves a body by its barycentric velocity times its light time: the Sun by about 13 m/s ×
499 s, 6.5 km (4e-8 rad), the Moon by about 30 km/s × 1.28 s, 38 km (1e-4 rad). So the Earth's shadow of a spacecraft
about the Earth barely moves (3.8e-5 s at the LEO, 2.0e-4 s at the GEO, a shadow fraction within 5e-6), while the
contacts of a solar eclipse move by 38 to 54 s. With `Aberration.LT` the second and third contacts at the site are
18:40:43.8 and 18:44:36.5 UTC, within about 1 s of the published local circumstances for Dallas (18:40:44 and 18:44:35
UTC, NASA's eclipse tables; to be verified by S. Guillet); with `Aberration.None` they are 38 s and 54 s late.
