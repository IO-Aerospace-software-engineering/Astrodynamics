# The OEM: measurements and references

Developer tools of the Orbit Ephemeris Message (CCSDS 502.0-B-3, section 5), run by hand; the build and the test suite never run them.

- `interpolation.py`: writes `interpolation.oem` and `interpolation.csv` of the tests' `Data/OemReference`, polynomials in exact rational
  arithmetic and their values between the states, for the three interpolations at several degrees.
- `probe/`: a day of a LEO, a GEO and an HEO (e = 0.74) with three burns, written by `Spacecraft.ToOem`. `accuracy` writes a document for
  each orbit, frame and step, in both forms, and gives the worst distance between the solution and what a reader finds at the middle of two
  states, with Lagrange's and Hermite's interpolations and with `Oem.GetStateVector`. `size` gives the time and the size of seven days every
  60 s with a covariance per state.
- `orekit_read.py`: Orekit reads these documents in both forms, their covariances included, and its own interpolation is compared with the
  same solution, an `EME2000` one once Orekit has turned it to the ICRF; ccsds-ndm reads them too. Then the rotation between Orekit's GCRF
  and its EME2000, against the frame bias of IAU 2006.
- `orekit_cdm.py`: Orekit reads the CDMs the library writes in the text form (KVN) and gives the same keywords, texts and numbers as from
  the documents they come from.
- `orekit_space_track.py`: Orekit and ccsds-ndm read the documents that the mode `space-track` of the probe writes, an OPM in text and in
  XML, with its covariance or its burns, and an OEM as the handbook of space-track.org asks for it. They give the numbers of the text, and
  the states of the OEM are those of the solution to the 1e-5 m of the frame bias, at the dates written and between them.
- `oem_measurements.txt`: the output of the probe and of `orekit_read.py`, 2026-12-26, and of `orekit_space_track.py`, 2026-12-31.

```bash
K=IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolarSystem
python3 tools/oem_reference/interpolation.py IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/OemReference
dotnet run -c Release --project tools/oem_reference/probe -- accuracy $K /tmp/oem
dotnet run -c Release --project tools/oem_reference/probe -- size $K
# orekit_jpype and ccsds-ndm from PyPI; the data directory: src/test/resources/regular-data of Orekit's sources
python3 tools/oem_reference/orekit_read.py <orekit data directory> /tmp/oem
dotnet run -c Release --project tools/oem_reference/probe -- space-track $K /tmp/space_track
python3 -I tools/oem_reference/orekit_space_track.py <directory of the leap seconds> /tmp/space_track
```
