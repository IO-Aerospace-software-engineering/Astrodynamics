# 53 real encounters

Read by `NasaEncountersTests`, written by `tools/nasa_encounters/extract.py` on 2027-01-01 from the messages and the results that NASA
publishes (CARA Analysis Tools, https://github.com/nasa/CARA_Analysis_Tools, commit `43f0160f`, `DataFiles/PcTestCaseCDMs`).

One line for each encounter of `encounters.csv`:

| Columns | Content |
|---|---|
| `Id`, `Name1`, `Name2`, `TCA` | The identifier of the message, the two objects, the date of the closest approach (UTC, to the millisecond) |
| `HBR_m`, `MissDist_m`, `Vrel_mps` | The radius of the two objects together, the distance and the relative speed |
| `Pc2D_NoAdj`, `Pc2D` | The 2D probability of NASA at the date of the message, and at the closest approach |
| `Nc2D`, `Nc3D` | The probability of NASA by the expected number of collisions, in two approximations |
| `PcSDMC`, `PcSDMCLo`, `PcSDMCHi` | That of its Monte Carlo of the two orbits, and its 95 % interval |
| `ViolationsPc2D` | 0 where NASA finds the 2D method usable |
| `CD_AREA_OVER_MASS`, `SEDR` and the state and covariance of each object (`1`, `2`) | The keywords of the message, in its units: m²/kg, W/kg, km and km/s in EME2000, m², m²/s and m²/s² in RTN |

`density.csv` is written by `tools/nasa_encounters/extract_density.py`, a line for each of the 53 encounters:

| Columns | Content |
|---|---|
| `Nc3D`, `Nc3D_Shared` | What NASA's program `Pc3D_Hall` gives without and with its correction of the error of the air density that the two objects share, 1001 dates (run by us; the published `Nc3D` is with 101) |
| `Sigma`, `G_R_m` to `G_N_m`, `H_R_mps` to `H_N_mps` of each object (`1`, `2`) | The comments `DCP` of the message: the relative error of the forecast density, and what it moves of the position and of the velocity |

`messages.csv` and `alfano.csv` are read by `NasaCasesTests` and written by `tools/nasa_encounters/extract_cases.py` from the encounters of the
unit tests of the same tools. `messages.csv` has the columns above for eight operational messages, `Nc3D` computed with NASA's program where it
is not published. `alfano.csv` has the twelve encounters of S. Alfano, "Satellite Conjunction Monte Carlo Analysis", AAS 09-233 (2009):

| Columns | Content |
|---|---|
| `Case`, `HBR_m`, `Limit_s` | The number of the case, the radius of the two objects together, the seconds of the Monte Carlo on each side of the closest approach |
| `Nc3D`, `PcSDMC`, `PcSDMCLo`, `PcSDMCHi` | As above, 1e8 draws |
| `S1_1` to `S6_1`, `P11_1` to `P66_1`, then `_2` | The state of each object (m, m/s) and the lower triangle of its covariance, row by row, in inertial axes |
