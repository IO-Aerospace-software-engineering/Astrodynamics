# Five weeks of the measured orbit of Sentinel-1

Read by `Sentinel1MeasuredOrbitTests` and, for the weeks of 2019-06-24 and 2023-11-01, `Sentinel1HardWeeksTests`; written by
`tools/sentinel1_reference/orbits.py excerpt` on 2026-12-28 and 2027-01-01; the method and the
figures of the whole campaign are in `docs/guides/validation.md`, "Against the Measured Orbit of Sentinel-1".

| File | Content |
|---|---|
| `S1B_2019-06-24.txt`, `S1B_2019-06-26.txt`, `S1A_2021-09-29.txt`, `S1A_2023-06-07.txt`, `S1A_2023-11-01.txt` | The precise orbit (`AUX_POEORB` of the Copernicus POD service) of the 7 days that start there, one state every 30 minutes out of one every 10 s, the numbers as published: UTC, position (m) and velocity (m/s) in the ITRF. Contains modified Copernicus Sentinel data 2019, 2021 and 2023 |
| `spaceweather_<day>.txt` | The F10.7 observed and the Ap of the 109 days that end 7 days after the first day, in the layout of GFZ's `Kp_ap_Ap_SN_F107_since_1932.txt`, written by `orbits.py weather` from CelesTrak's `SW-All.txt`, which has the same indices; the sunspot number is left out (-1) |
| `finals2000A_<day>.all` | The lines of `finals2000A.all` (IERS Bulletin A, public domain, as the excerpts of `Data/Eop`) from 5 days before to 13 days after the first day |

The sources of the space weather, that of these files and that of the day before each week, in the test (F10.7 and its mean over 81 days: Dominion Radio Astrophysical Observatory and Natural
Resources Canada; Ap: GFZ Helmholtz Centre for Geosciences, CC BY 4.0, Matzka et al., 2021, https://doi.org/10.1029/2020SW002641).
The two burns of 2019-06-26, in `Sentinel1HardWeeksTests`, are the numbers that OKAPI:Orbits publishes in the documentation of its service
(https://okapiorbits.space/documentation/); the files of the orbit mark them from 21:35:42 to 22:34:42 UTC.
The factor of the drag that fitted the week before is in the test too.
