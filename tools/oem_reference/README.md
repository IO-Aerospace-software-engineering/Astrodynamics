# The OEM: measurements behind its design

Developer tools of the Orbit Ephemeris Message (CCSDS 502.0-B-3, section 5), run by hand; the build and the test suite never run them.

- `probe/`: a day of a LEO, a GEO and an HEO (e = 0.74) with three burns, cut in one block between two burns by the arcs of the library's SPK.
  `accuracy` writes a document for each orbit, frame and step, and gives the worst distance between the solution and what a reader finds at the
  middle of two lines, with Lagrange's and Hermite's interpolations. `size` gives the time and the size of seven days every 60 s with a
  covariance per state, as text (KVN) and as XML. Its assembly has the name of the tests' to read the arcs, which are internal.
- `orekit_cdm.py`: Orekit reads the CDMs the library writes in the text form (KVN) and gives the same keywords, texts and numbers as from
  the documents they come from.
- `orekit_read.py`: Orekit reads the documents in ICRF and its own interpolation is compared with the same solution; then the rotation
  between its GCRF and its EME2000, against the frame bias of IAU 2006.
- `oem_measurements.txt`: their output of 2026-12-26.

```bash
K=IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolarSystem
dotnet run -c Release --project tools/oem_reference/probe -- accuracy $K /tmp/oem
dotnet run -c Release --project tools/oem_reference/probe -- size $K
# orekit_jpype from PyPI; the data directory: src/test/resources/regular-data of Orekit's sources
python3 tools/oem_reference/orekit_read.py <orekit data directory> /tmp/oem
```
