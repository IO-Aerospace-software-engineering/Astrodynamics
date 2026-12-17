# Sub-observer point reference harness

A small C program that produces the measurements of the design of
[#996](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/996) (the geodetic sub-observer point
and the ground track). It is a developer tool, run by hand; the build and the test suite never run it. Its output of
2026-12-16 is committed beside it (`subpoint_ref_output.txt`).

It calls CSPICE N0067 alone (`external-lib/cspice.a`), with the kernels of the tests (`Data/SolarSystem`, the LRO SPK of
`Data/LRO`). It writes a temporary SPK of five two-body Earth orbits (`spkw05_c`, deleted at the end): a sun-synchronous
LEO at 700 km, an ISS-like LEO at 420 km, a polar LEO at 500 km, a GEO and a Molniya HEO; then, over 2024-01-10 TDB every
60 s (DSS-13 every 600 s on the Moon and every 3600 s on the Earth), for each observer and each of the nine aberration
corrections, it compares `subpnt_c` (`NEAR POINT/ELLIPSOID` and `INTERCEPT/ELLIPSOID`) with three models of the point:

| Model | What it computes |
|---|---|
| BYHAND | The point as the library computes `SubObserverPoint` today: the observer read from the body, in the body's frame, with the correction (`spkezr_c(observer, et, fixref, abcorr, body)`), then `nearpt_c` or `surfpt_c` toward the centre |
| CENTRE | `subpnt_c`'s geometry (the observer at et, the body's position and orientation at et ∓ lt) with the light time of the body's centre |
| SURFACE | The same with the light time of the surface point: the first estimate as `subpnt_c` takes it (`spkezp_c`'s centre position, read at the previous light-time iterate, with the orientation at the light time it returns: rule R8 of #999), then one update for LT and XLT, iterated for CN and XCN; with +S, the stellar aberration (`stelab_c`, `stlabx_c` in transmission) of the vector from the observer to the surface point applied as a shift of the body, at each step |

Then two grids on the `pck00011` Earth: the latitude of the observer against the planetocentric latitude and the distance
between the near point and the intercept; and the near point of the `pck00011` ellipsoid read on WGS84 against the WGS84
geodetic coordinates of the observer (the datum of #995).

Build and run from the repository root:

```bash
gcc -O2 -I external-lib/includeLinux tools/subpoint_reference/subpoint_ref.c external-lib/cspice.a -lm -o subpoint_ref
./subpoint_ref IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data > subpoint_ref_output.txt
```

Measured on 2026-12-16, SURFACE again on 2026-12-17 with R8 (Linux, gcc 13), the largest distance on the surface over the day:

| Observer | BYHAND, no +S | CENTRE, no +S | SURFACE, no +S | SURFACE, +S | The correction itself (LT against NONE) |
|---|---|---|---|---|---|
| LEO 700 km | 865 m | 578 m | 0 | 1.7 cm | 66 m |
| LEO 420 km | 786 m | 614 m | 0 | 9.7 mm | 41 m |
| LEO polar 500 km | 847 m | 594 m | 0 | 1.6 cm | 49 m |
| GEO | 1.31 km | 107 m | 0 | 5.2 mm | 602 m |
| HEO (Molniya) | 1.14 km | 594 m | 0 | 2.0 cm | 528 m |
| LRO (Moon) | 182 m | 161 m | 0 | 0.46 mm | 9.4 m |
| DSS-13 on the Moon | 346 m | 0.82 m | 0 | 2.6e-5 m | 173 m |
| DSS-13 on the Earth | 652 m | 652 m | 0 | 1.6e-4 m | 0.13 m |

Without correction the three models are `subpnt_c` within 1.4e-5 m (BYHAND exactly). Without +S, SURFACE is `subpnt_c` bit
for bit, every correction (before R8 was adopted, 2026-12-17, the LT and XLT rows were within 3.3 mm); its target epochs are
`et` ∓ the distance of the final point over c, `subpnt_c`'s `trgepc` within 2.1 µs. The library reads the corrected epoch
exactly, where CSPICE forms et ∓ lt in double (1.2e-7 s in 2024, 3.6 mm at the 30 km/s of the Earth): the managed reads
are within 3.0 mm of `subpnt_c` with LT and CN. CN and XCN move the light
time by more than 1e-12 s in 2 updates (6721 cases), 3 (63766) or 4 (40) after the first estimate, one case oscillating
at 1.2e-11 s (0.1 µm on the ground).

## The reference values of the tests

`subpoint_tests.c` writes the kernel and the values the tests of the sub-observer point read
(`IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SubPointReference`):

| File | What it holds |
|---|---|
| `subpoint.bsp` | The five two-body orbits above (`spkw05_c`, J2000 about the Earth, ids −990001 to −990005, 2024-01-09T22:00 to 2024-01-11T02:00 TDB) and a point fixed in `ITRF93` (`spkw08_c`, id −990010) at the geodetic coordinates 0.025133 rad, 0.761107 rad, 150 m on the `pck00011` ellipsoid, the position of a site built from them |
| `subpoint_reference.json` | `subpnt_c` (`NEAR POINT/ELLIPSOID` and `INTERCEPT/ELLIPSOID`, the nine corrections) of the five orbits, LRO and the point on the Earth seen on the Moon, DSS-13 on the Moon and on the Earth, every 3600 s over 2024-01-10 TDB: the point, the target epoch and `srfvec` (m), the WGS84 geodetic coordinates of the point, the WGS84 altitude of the point minus `srfvec` and that of the observer's geometric position, the point minus the geometric line of sight (`srfvec` is apparent under "+S": the line of sight whose `stelab_c`, or `stlabx_c`, is `srfvec`, iterated) (`recgeo_c`); `nearpt_c` and `surfpt_c` toward the centre of synthetic positions on the Earth, the Moon and Mars, at the poles (exactly on the polar axis), on the equator, 1e-7° from the equator and from the pole, at 45° and −60°, at −5 km (inside the ellipsoid), 1 m, 400 km and 35 786 km |

Build and run from the repository root:

```bash
gcc -O2 -I external-lib/includeLinux tools/subpoint_reference/subpoint_tests.c external-lib/cspice.a -lm -o subpoint_tests
./subpoint_tests IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SubPointReference
```
