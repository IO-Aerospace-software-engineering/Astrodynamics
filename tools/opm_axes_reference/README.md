# The axes of an OPM: measurements and references

Developer tools of the axes of an OPM (PR #1056), run by hand; the build and the test suite never run them.

- `opm_axes_reference.py`: covariances and delta-V turned between the frame of seven states (LEO, near-circular, eccentric, equatorial,
  equatorial retrograde, hyperbolic, circular) and RTN, TNW and ECLIPJ2000, without the library, with 50 digits (Python's standard library only),
  and covariances on the rotating RSW and TNW, the rate of the axes the central difference of the axes along the two-body orbit; the standard
  error gives that rate and its distance from the closed form.
  Output: `IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/OpmAxesReference/opm_axes_reference.json`, read by `OpmAxesTests`.
- `teme_of_date_ref.c`: a state and a diagonal covariance on the TEME axes of five dates, one inside the leap second of 2016-12-31, in
  ICRF, by IAU SOFA (`external-lib/sofa-src`). Output: `teme_of_date_reference.json` beside the other, read by `OpmAxesTests`.
- `probe/`: what `IO.Astrodynamics` 13.0.0 (the package of nuget.org) gives for `leo_rtn_covariance.opm.xml`, a made-up LEO whose
  state is in EME2000 and whose covariance is in RTN, and how far a position moves between the TEME of two epochs. Output of
  2026-12-23: `opm_axes_probe_output.txt`; its last two covariance rows, in RTN and read as `RSW_ROTATING`, are the expected values of `OpmAxesTests` after a day.

```bash
D=IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/OpmAxesReference
python3 tools/opm_axes_reference/opm_axes_reference.py > $D/opm_axes_reference.json
gcc -O2 -I external-lib/includeLinux -I external-lib/sofa-src -o /tmp/teme_of_date \
    tools/opm_axes_reference/teme_of_date_ref.c $(ls external-lib/sofa-src/[a-z]*.c | grep -v t_sofa_c) -lm
/tmp/teme_of_date > $D/teme_of_date_reference.json
dotnet run -c Release --project tools/opm_axes_reference/probe -- IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolarSystem tools/opm_axes_reference/leo_rtn_covariance.opm.xml
```
