# Excerpts of IERS Bulletin A (#340)

Excerpts of the files of the IERS Rapid Service/Prediction Centre at the U.S. Naval Observatory
(https://maia.usno.navy.mil/ser7/), downloaded on 2026-12-04, lines kept as published. The data are a work of the U.S.
government, in the public domain (confirmed by S. Guillet, 2026-12-04), credited in the repository's README.

| File | Source | Lines |
|---|---|---|
| `finals2000A_2016-12_2017-01.all` | `finals2000A.all` | 2016-12-01 to 2017-01-31 (MJD 57723 to 57784): the leap second of 2016-12-31 |
| `finals2000A_2025-01_end.all` | `finals2000A.all` | 2025-01-01 (MJD 60676) to the end of the file's predictions, 2027-12-10, and the first 6 rows without values that follow |
| `finals_2025-01.all` | `finals.all` (IAU 1980) | 2025-01-01 to 2025-01-30 (MJD 60676 to 60705) |

Read by `IersEarthOrientationParametersTests`, `IersEarthOrientationOffsetsTests`, `ConventionalModelTests` and
`ItrsFrameTests`, and by `tools/sofa_reference/itrs_ref.c`, which writes `Data/SofaReference/itrs_sweep.json` from them
with the sub-daily corrections of the IERS routines (`tools/subdaily_eop_reference`, mode `at`; #993).
`finals2000A_2016-12_2017-01.all` is also linked into `IO.Astrodynamics.CLI.Tests` (`Eop/`), read by its
`EarthOrientationTests` through `--eop` (#994).

The excerpts are frozen (decided by S. Guillet, 2026-12-17): the tests read only these dated snapshots, never a download,
so the tests do not move when the IERS publishes; a new fixture is a new dated snapshot here, with its source and its date
in this table, and the expected values are computed once from these files by the tools. `finals2000A_2025-01_end.all`
holds the celestial pole offsets dX, dY of Bulletin A to 2027-02-22 (line 783) and the pole and UT1 alone after them, to
2027-12-10. `finals_2025-01.all` (finals.all, IAU 1980, whose columns 98-125 hold dψ, dε) is kept for the test of its
refusal (#993).
