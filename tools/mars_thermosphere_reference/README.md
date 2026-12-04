# Mars thermosphere reference (#431)

References and measurements of the design of #431 (a thermosphere for `MarsStandardAtmosphere`); the design is
`DESIGN.md`, the description of its draft pull request.

- `stewart.py`: the Stewart-type global-mean thermosphere as Mars-GRAM codes it, transcribed independently of the
  library: the regressions (2.1)–(2.4) of NASA TM-108513 (Justus, Johnson, James 1996) and subroutine THERMOS of NASA
  TM-108509 (Justus, James, Johnson 1996), both on NTRS; heavy-gas fractions at the 1.26 nbar level from the NSSDC bulk
  composition with O = 1 % (THERMOS); light gases from THERMOS.
- `probe/`: prints the density of the library's `MarsStandardAtmosphere` every km from 0 to 500 km
  (`dotnet run -c Release --project probe > lib.txt`; the library compiles without the native layer).
- `mcd_query.sh`: one diurnal-mean density profile of the Mars Climate Database v6.2 web interface (LMD/OU/IAA/ESA/CNES),
  80 to 400 km above the areoid. Its outputs are not committed:
  `for d in 1 2 3; do for ls in 0 90 180 270; do for lat in 0 45 -45; do ./mcd_query.sh $ls $lat $d mcd/rho_d${d}_ls${ls}_lat${lat}.txt; done; done; done`
- `measure.py lib.txt mcd`: the four measurements of the design (model against MCD, junction width, one orbit of drag,
  monotonicity of the junction).
