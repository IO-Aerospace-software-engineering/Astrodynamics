# The propagation against the measured orbit of Sentinel-1

Developer tools, run by hand; the build and the test suite never run them. They propagate each week that Sentinel-1A or Sentinel-1B
flew without a maneuver, from one measured state, and compare the result with the orbit measured over the 7 days that follow. The
figures and what they mean are in `docs/guides/validation.md`, "Against the Measured Orbit of Sentinel-1".

- `orbits.py`: `download` reads the precise orbits of the Copernicus POD service (`AUX_POEORB`, 5 cm) from their public copy on AWS and
  keeps a state every 10 minutes; `weeks` finds the weeks without a maneuver, from the mark the files give to each state
  (`DEGRADED-MANOEUVRE`); `starts` checks the published velocities where each week starts; `excerpt` writes a week of the test and `weather` its
  space weather, `Data/Sentinel1` of `IO.Astrodynamics.Tests`. The week of two maneuvers (S1B, 2019-06-24) is not in the list of `weeks`,
  which keeps those without: its line, `S1B 2019-06-24T23:00:02 2019-07-01T23:00:02`, is added to `weeks.txt` by hand before `excerpt`.
- `probe/`: `run` propagates each week with the library, in five cases, `table` in two others, `kernel` and `notides` one week out of six in the last two (below); `marks` propagates each hour of each week from its own
  measured state, where a maneuver that the files do not mark would show.
- `orekit/`: Orekit 13.1.9 on one week out of six: with the same forces (`tides-rel`, against `observed`), without the tides nor relativity
  (`orekit`, against `notides`), with the rule of the library's `SpaceWeatherTable`, written again there (`tides-rel48`, against `table48`), and with the
  GM of the Earth of the kernels, which the library had before 14.0.0 (`tides-rel-kernel`, against `kernel`): the measured orbit settles the
  GM, as the guide says. The solid tide of these runs is without the pole tide, which the library computes.
- `summary.py`: the tables of the guide.
- `measurements.txt`: its output, 2027-01-01, and those of `starts` and `marks`.

| Case | Space weather | Drag |
|---|---|---|
| `observed` | what was observed each day, known after the fact only: F10.7 of the day before, its mean over 81 days centred on the day, Ap of the day | usual: 6.2 m², Cd 2.2 |
| `departure` | what was known at the start: the values of the day before, F10.7 averaged over the 81 days that end there, held fixed | usual |
| `table` | the library's `SpaceWeatherTable`: the values measured up to the day before the start, then its rule for the days to come | usual |
| `table48` | the same with the values measured up to the day after the start: a state two days old when its orbit is computed | usual |
| `tuned` | as `departure` | the usual one times the factor that fitted the quiet week before of the same satellite |
| `nominal` | the library's default, F10.7 150 and Ap 4 | usual |
| `nodrag` | | none |
| `kernel` | as `observed` | usual; the Earth with the GM of `gm_de440.tpc`, a TDB value, instead of that of a geocentric orbit |
| `notides` | as `observed` | usual; without the tides of the Earth nor relativity: the forces of the library before 14.0.0 |

The campaign has 286 weeks. `orbits.py weeks` also lists 12 weeks of Sentinel-1B from 2022-01-05 to 2022-06-22, after the failure of 2021-12-23
that ended its mission. They are removed from `weeks.txt` by hand: the campaign keeps the weeks of its first run (2026-12-28), of satellites in
service only.

The factor is the least squares of the along-track error of a week, taken as linear in the drag, between `nodrag` and `observed`
(`factors.txt`): it uses the measured orbit and the space weather of the past week, never those of the week to come.

The forces are EGM2008 to degree 70 with the solid Earth and pole tides, relativity, the Moon and the Sun, NRLMSISE-00 and the solar radiation pressure; the measured states are turned
from the ITRF to the GCRF by the library with the IERS parameters. The mass (2151.964 kg), the area (6.2 m²), Cd (2.2) and Cr (1.3) are
those OKAPI:Orbits publishes for Sentinel-1B in the documentation of its service (https://okapiorbits.space/documentation/), taken for
both satellites and all the years.

```bash
K=IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolarSystem
python3 tools/sentinel1_reference/orbits.py download /tmp/s1 2017 2024    # 20 minutes, 100 MB kept
python3 tools/sentinel1_reference/orbits.py weeks /tmp/s1
python3 tools/sentinel1_reference/orbits.py starts /tmp/s1
# finals2000A.all of the IERS and SW-All.txt of CelesTrak (https://celestrak.org/SpaceData/SW-All.txt), here from the PyPI packages
# astropy-iers-data and spaceweather
dotnet run -c Release --project tools/sentinel1_reference/probe -- run $K finals2000A.all SW-All.txt /tmp/s1      # 30 minutes, 4 cores
dotnet run -c Release --project tools/sentinel1_reference/probe -- table $K finals2000A.all SW-All.txt /tmp/s1    # 40 minutes
dotnet run -c Release --project tools/sentinel1_reference/probe -- kernel $K finals2000A.all SW-All.txt /tmp/s1   # 2 minutes
dotnet run -c Release --project tools/sentinel1_reference/probe -- notides $K finals2000A.all SW-All.txt /tmp/s1  # 1 minute
dotnet run -c Release --project tools/sentinel1_reference/probe -- marks $K finals2000A.all SW-All.txt /tmp/s1
# <eop>: a directory that holds finals2000A.all
(cd tools/sentinel1_reference/orekit && mvn -q dependency:build-classpath -Dmdep.outputFile=/tmp/cp.txt)
java -cp "$(cat /tmp/cp.txt)" tools/sentinel1_reference/orekit/Sentinel1.java /tmp/s1 <eop> $K/EGM2008_to70_TideFree SW-All.txt 6 0 1 \
  orekit,tides-rel,tides-rel48,tides-rel-kernel
python3 tools/sentinel1_reference/summary.py /tmp/s1 --weeks
```

Sources and conditions of use:

- The orbits: Copernicus Sentinel data 2017 to 2024 (https://dataspace.copernicus.eu), free to use, to adapt and to distribute with that
  notice, or "Contains modified Copernicus Sentinel data" for an adaptation, as the excerpts of the test.
- Kp and Ap: GFZ Helmholtz Centre for Geosciences, CC BY 4.0, Matzka et al. (2021), *The geomagnetic Kp index and derived indices of
  geomagnetic activity*, Space Weather, https://doi.org/10.1029/2020SW002641. F10.7: Dominion Radio Astrophysical Observatory and
  Natural Resources Canada. Both as CelesTrak's file gives them.
- The Earth orientation parameters: IERS Bulletin A, public domain.
