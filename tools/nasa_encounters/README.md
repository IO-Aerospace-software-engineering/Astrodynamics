# The 53 real encounters of NASA

A developer tool, run by hand; the build and the test suite never run it. `extract.py` downloads the 53 messages and the table of results
that NASA publishes in `DataFiles/PcTestCaseCDMs` of its CARA Analysis Tools (https://github.com/nasa/CARA_Analysis_Tools, commit
`43f0160f94d76a91805d86521c3e8fa0d09ecd68`), checks each file by its SHA-256 (`SHA256SUMS`), and writes the numbers that
`NasaEncountersTests` needs:

```bash
python3 tools/nasa_encounters/extract.py /tmp/cara IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/NasaEncounters/encounters.csv
```

The files themselves are under the NASA Open Source Agreement 1.3 and are not in this repository: only numbers, names and dates are kept,
with their source. What the results are is in `docs/guides/validation.md`, "Against 53 Real Encounters Of NASA".
