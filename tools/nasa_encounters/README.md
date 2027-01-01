# The 53 real encounters of NASA

A developer tool, run by hand; the build and the test suite never run it. `extract.py` downloads the 53 messages and the table of results
that NASA publishes in `DataFiles/PcTestCaseCDMs` of its CARA Analysis Tools (https://github.com/nasa/CARA_Analysis_Tools, commit
`43f0160f94d76a91805d86521c3e8fa0d09ecd68`), checks each file by its SHA-256 (`SHA256SUMS`), and writes the numbers that
`NasaEncountersTests` needs:

```bash
python3 tools/nasa_encounters/extract.py /tmp/cara IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/NasaEncounters/encounters.csv
```

`extract_cases.py` does the same for the encounters of the unit tests of these tools, which `NasaCasesTests` needs (`SHA256SUMS.cases`): eight
operational messages of `DataFiles/SampleCDMs`, and the twelve encounters of S. Alfano, whose sheets need `xlrd` 2.0.1:

```bash
python3 tools/nasa_encounters/extract_cases.py /tmp/cases IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/NasaEncounters
```

Two terms of the covariances of Alfano's case 6 differ across the diagonal: the upper triangle repeats a neighbour, the lower one is taken.

`extract_density.py` and `density.m` give what `density.csv` holds, the 53 encounters with the error of the air density that the two objects share: the
comments `DCP` of the messages, and the result of NASA's own program without and with its correction, which NASA does not publish. They need the whole archive of
the CARA Analysis Tools at the same commit and Octave 8 or later; about 40 minutes on four cores, `1:4:53` to `4:4:53` in parallel:

```bash
python3 tools/nasa_encounters/extract_density.py prepare <CARA>/DataFiles/PcTestCaseCDMs <encounters.csv> /tmp/density
octave-cli tools/nasa_encounters/density.m <CARA>/DistributedMatlab /tmp/density/inputs.txt /tmp/density/results.txt 1:53
python3 tools/nasa_encounters/extract_density.py write <CARA>/DataFiles/PcTestCaseCDMs <encounters.csv> /tmp/density <density.csv>
```

The files themselves are under the NASA Open Source Agreement 1.3 and are not in this repository: only numbers, names and dates are kept,
with their source. What the results are is in `docs/guides/validation.md`, "Against Real Encounters Of NASA".
