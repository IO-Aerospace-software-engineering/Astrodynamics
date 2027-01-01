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
