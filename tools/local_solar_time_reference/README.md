# Local solar time reference harness (#1000)

A C program that calls CSPICE to measure the design of #1000 (local solar time, local time of the nodes, sun-synchronous
orbits from the local time of a node). Like the [SPICE harness](../spice_reference/README.md), it is a developer tool,
run by hand: the build and the test suite never run it, and its figures are quoted in the design PR and, at the
implementation, committed as literals in the tests.

From the repository root:

```bash
gcc -O2 -I external-lib/includeLinux tools/local_solar_time_reference/lst_ref.c external-lib/cspice.a -lm -o lst_ref
K=IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolarSystem
./lst_ref $K probe          # et2lst_c against each aberration correction, Earth and Mars; sub-second references
./lst_ref $K table          # the references of LocalSolarTimeTests and MarsLocalSolarTimeTests
./lst_ref $K nodes < nodes  # lines "ET RAAN INC" (TDB s past J2000, rad, J2000): true and mean LTAN/LTDN, inclinations
./lst_ref $K tle [UTC] < tle # the LTDN of a TLE at its epoch, or at the UTC given (SGP4 of CSPICE)
# Landsat 8 of the tests: tle "2026-05-01 00:00:00 UTC" < IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/LocalSolarTimeReference/landsat8_2026-12-16.tle
./lst_ref $K eot            # the equation of time on the 1st and 15th of each month of 2025
```

| Mode | What it does |
|---|---|
| `probe` | `et2lst_c` at 9 longitudes and 4000 epochs (2000-01-02 to 2026-05-09 TDB, the coverage of `earth_latest_high_prec.bpc`) on the Earth (ITRF93, the frame `earth_assoc_itrf93.tf` associates) and Mars (IAU_MARS), against the planetocentric longitude of the Sun in the body-fixed frame read with NONE, LT, LT+S, CN+S and XLT+S: the correction whose truncated seconds equal `et2lst_c`'s at every sample is the one it uses (LT+S; CN+S agrees to the second). Then the sub-second local time of that correction at a few epochs and longitudes, the references of the managed tests. `de440s.bsp` holds the Mars barycentre, not Mars: the harness writes `lst_ref_mars499.bsp` in the working directory, 499 at the barycentre (type 9, zero offset, 20 cm off at most, 1e-12 rad on the Sun's direction) |
| `table` | The references of `LocalSolarTimeTests` and `MarsLocalSolarTimeTests`, written to `IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/LocalSolarTimeReference/local_solar_times.txt`: at 24 integer TDB seconds from 2000-01-05 to 2026-05-01 (exact as a `Time`) and 7 longitudes (±π included), the true local solar time of the Earth and Mars (LT+S, sub-second) and, on the Earth, the mean (UT1 = UTC from midnight plus the longitude) at the UTC of the instant as `deltet_c` gives it, written as integer seconds past J2000 UTC plus a fraction (the TDB − TT series of `Time` differs from `deltet_c`'s by about 1e-6 s) |
| `nodes` | For each orbit plane (ET, right ascension of the ascending node and inclination in J2000), the true LTAN and LTDN (the node and the LT+S Sun in ITRF93, `et2lst_c`'s arithmetic), the mean LTAN by UT1 (taken as UTC) plus the longitude of the node in ITRF93, the mean LTAN by Aoki et al. 1982's right ascension of the fictitious mean Sun against the node in the mean equator and equinox of date (IAU 1976 precession), and the inclination of the plane to the equators of ITRF93 and J2000. The references of `LocalSolarTimeTests.LocalTimeOfNodes_MatchSpice`, `Data/LocalSolarTimeReference/node_local_times.txt`: its first three columns are the input (36 planes: inclinations 98.2°, 51.6°, 0.5°, 90°, 179.5° and 135°, six nodes each, from 2000 to 2026), its last two the true LTAN and the mean LTAN by Aoki. In the design (PR #1009) the input was the `SunSynchronousOrbit` overloads without a local time over 2021 and 2025, removed by #1008, and in that of #1008 (PR #1025) the dawn-dusk orbits of their migration line (all 96 at a true LTDN of 06:00:00.000000) |
| `tle` | The true and mean LTDN of a TLE at its epoch, or at the UTC epoch given as third argument (SGP4 from the TLE, to stay inside the coverage of the Earth's binary PCK of the tests): `getelm_c` and `evsgp4_c` (WGS-72), the TEME plane taken as the true equator and equinox of date (IAU 1976/1980; TEME differs from it by the equation of the equinoxes, 1.2 s of time at most), the LT+S Sun and Aoki's mean Sun |
| `eot` | The equation of time (true minus mean local solar time, the mean by UT1 = UTC) at noon UTC at longitude 0 |

The mean Sun of Aoki et al. (1982), the IAU 1982 GMST relation, its right ascension
18h41m50.54841s + 8640184.812866 s T + 0.093104 s T² − 6.2e-6 s T³ (T in Julian centuries of UT1 from J2000), confirmed
by S. Guillet, 2026-12-18.
