# Three weeks of the measured orbit of Sentinel-1

Read by `Sentinel1MeasuredOrbitTests`, written by `tools/sentinel1_reference/orbits.py excerpt` on 2026-12-28; the method and the
figures of the whole campaign are in `docs/guides/validation.md`, "Against the Measured Orbit of Sentinel-1".

| File | Content |
|---|---|
| `S1B_2019-06-26.txt`, `S1A_2021-09-29.txt`, `S1A_2023-06-07.txt` | The precise orbit (`AUX_POEORB` of the Copernicus POD service) of the 7 days that start there, one state every 30 minutes out of one every 10 s, the numbers as published: UTC, position (m) and velocity (m/s) in the ITRF. Contains modified Copernicus Sentinel data 2019, 2021 and 2023 |
| `finals2000A_<day>.all` | The lines of `finals2000A.all` (IERS Bulletin A, public domain, as the excerpts of `Data/Eop`) from 5 days before to 13 days after the first day |

The space weather of the day before each week (F10.7 and its mean over 81 days: Dominion Radio Astrophysical Observatory and Natural
Resources Canada; Ap: GFZ Helmholtz Centre for Geosciences, CC BY 4.0, Matzka et al., 2021, https://doi.org/10.1029/2020SW002641) and
the factor of the drag that fitted the week before are in the test.
