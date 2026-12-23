# The axes of an OPM: measurements and reference

Developer tools of the design of the axes of an OPM, run by hand; the build and the test suite never run them.

- `probe/`: what `IO.Astrodynamics` 13.0.0 (the package of nuget.org) gives for `leo_rtn_covariance.opm.xml`, a made-up LEO whose
  state is in EME2000 and whose covariance is in RTN, and how far a position moves between the TEME of two epochs. Output of
  2026-12-23: `opm_axes_probe_output.txt`.
- `opm_axes_reference.py`: a covariance turned to RTN and TNW without the library (Python's standard library only), the expected values
  of the tests. Output: `opm_axes_reference.txt`.

```bash
dotnet run -c Release --project tools/opm_axes_reference/probe -- IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolarSystem tools/opm_axes_reference/leo_rtn_covariance.opm.xml
python3 tools/opm_axes_reference/opm_axes_reference.py
```
