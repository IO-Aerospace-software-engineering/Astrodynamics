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
contacts of a solar eclipse move by 38 to 54 s.

The contacts at the site are checked against two public sources, both read on 2026-12-18:

- NASA's table of the 2024 eclipse by city (https://science.nasa.gov/eclipses/future-eclipses/eclipse-2024/where-when/),
  Dallas, Texas, to the minute in CDT: partial from 12:23 p.m., totality from 1:40 p.m. to 1:44 p.m., partial to
  3:02 p.m., that is 17:23, 18:40, 18:44 and 20:02 UTC; the four contacts of `Aberration.LT` fall in those minutes,
  those of `Aberration.None` (17:24:06, 18:41:22, 18:45:30, 20:03:26 UTC) after three of them.
- The Besselian elements of the eclipse (F. Espenak, NASA GSFC,
  https://eclipse.gsfc.nasa.gov/SEbeselm/SEbeselm2001/SE2024Apr08Tbeselm.html), from which `besselian_contacts.py`
  computes the local contacts of the probe's site by the method of the Explanatory Supplement, independently of the
  library and of SPICE (`python3 besselian_contacts.py`, its output in `besselian_contacts_output.txt`): with the
  library's TT − UTC of 69.184 s and UT1 = UTC, 17:23:20.6, 18:40:46.6, 18:44:34.2 and 20:02:42.3 UTC.

| Contact | `Aberration.LT` | Besselian elements | `Aberration.None` |
|---|---|---|---|
| First (partial begins) | 17:23:22.10 | 17:23:20.61 | 17:24:06.23 |
| Second (totality begins) | 18:40:43.78 | 18:40:46.58 | 18:41:21.65 |
| Third (totality ends) | 18:44:36.50 | 18:44:34.22 | 18:45:30.32 |
| Fourth (partial ends) | 20:02:40.30 | 20:02:42.27 | 20:03:25.98 |

With `Aberration.LT` the probe is within 1.5 to 2.8 s of the Besselian contacts, its totality about 5 s longer: the
elements take the lunar radius k2 = 0.272281 of the Earth's equatorial radius for the umbra, the library the Moon's
mean radius of `pck00011`, 1737.4 km (0.2724), which widens the umbra; without the light time it is 35 to 56 s off.
