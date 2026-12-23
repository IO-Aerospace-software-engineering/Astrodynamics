# Burns at given dates: the reference

Developer tool of `DeltaVManeuver`, run by hand; the build and the test suite never run it.

`burn_at_date.py` propagates four two-body orbits through burns of a given delta-V at given dates, without the library, with 50
digits (Python's standard library only): three axes about the Earth, a burn inside the leap second of 2016-12-31, burns at the
start and at the end of the window, and an orbit about Mars. It gives each delta-V on the ICRF, the states, the fuel, the
duration of each burn and the fraction of it before the impulse, and the covariance at the end. Output:
`IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/BurnAtDateReference/burn_at_date.json`, read by `DeltaVManeuverTests`.

```bash
python3 tools/burn_at_date_reference/burn_at_date.py > \
    IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/BurnAtDateReference/burn_at_date.json
```
