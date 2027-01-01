# The propagation back in time: the references

Developer tools, run by hand; the build and the test suite never run them. The tests read the orbits and the states of GMAT and
Orekit from `IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/BackwardReference/` (`BackwardPropagationReferenceTests`, `CarriedInitialStateReferenceTests`). Four orbits (`orbits.txt`: LEO at 420 km,
sun-synchronous at 700 km, geostationary, eccentric with a perigee at 1 060 km), their state at 2026-03-05T00:00:00Z, are
carried 1, 3 and 7 days back and forwards by GMAT R2026a and by Orekit 13.1.9, and compared with the library. Forces: EGM2008
10×10 (`-`), with the Sun and the Moon (`T`), solar radiation pressure (`S`, Cr 1.3) and NRLMSISE-00 drag (`D`, F10.7 150, Ap 4).

| File | What it does |
|---|---|
| `Data/BackwardReference/orbits.txt` | The states, and Cd·A/m of each object |
| `gmat_backward.py` | Writes and runs the GMAT scripts (`BackProp`), Prince-Dormand 7(8) at 1e-12 |
| `bodies.py` | The Sun and the Moon of the Orekit runs, from `de440s.bsp` by CSPICE (spiceypy 8.4.0) |
| `BackwardReference.java` | The Orekit runs, Dormand-Prince 8(5,3), with the constants of the library |
| `JoinedReference.java` | The Orekit runs with a burn 12 hours before the date of the state, the covariance and the risk (below) |
| `compare.py` | The distances between two sets of states |
| `Data/BackwardReference/` | The states of the references: `gmat.txt`, `orekit-sphere.txt`, and with the burn `burn-gmat.txt`, `burn-orekit.txt`, and with two areas `areas-gmat.txt`, `areas-orekit.txt` |
| `results/` | The states of the library (`library.txt`, RK7(8) at 1e-12) and of Orekit with its own shadow (`orekit-ellipsoid.txt`) |

GMAT is installed as `tools/gmat_reference/README.md` says. Orekit 13.1.9 and Hipparchus 4.0.3 (core, geometry, ode, fitting,
optim, filtering, stat) come from Maven Central. The data directory of the Orekit runs holds `finals2000A.all`
(`finals2000A_2025-01_end.all` of the frozen excerpts of the tests of the REST API, `Tests/Data/Eop`, renamed), a `tai-utc.dat` with the leap seconds of
`latest_leapseconds.tls`, `EGM2008.txt` (`EGM2008_to70_TideFree` of the test data) and the tables of `bodies.py`.

```bash
python3 -I tools/backward_reference/gmat_backward.py <GMAT> <scratch> > gmat.txt
java -cp "<jars>/*:<classes>" BackwardReference <data> <tests>/Data/BackwardReference/orbits.txt LEO420 TS sphere 1e-9
python3 -I tools/backward_reference/compare.py tools/backward_reference/results/library.txt gmat.txt
```

## The distances (m)

Library against GMAT:

| Orbit | Forces | −1 d | +1 d | −3 d | +3 d | −7 d | +7 d |
|---|---|---|---|---|---|---|---|
| LEO 420 km | T | 0.003 | 0.004 | 0.020 | 0.010 | 0.024 | 0.043 |
| | TS | 0.000 | 0.005 | 0.010 | 0.010 | 0.031 | 0.027 |
| | TSD | 0.002 | 0.016 | 0.102 | 0.145 | 0.663 | 0.618 |
| SSO 700 km | T | 0.002 | 0.012 | 0.011 | 0.027 | 0.040 | 0.019 |
| | TS | 0.003 | 0.005 | 0.008 | 0.024 | 0.028 | 0.019 |
| | TSD | 0.002 | 0.007 | 0.020 | 0.031 | 0.082 | 0.072 |
| GEO | TSD | 0.003 | 0.029 | 0.054 | 0.077 | 0.028 | 0.153 |
| HEO | TSD | 0.005 | 0.010 | 0.033 | 0.040 | 0.110 | 0.051 |

Library against Orekit, the shadow of a spherical Earth (`sphere`), its position tolerance 1e-9 m (1e-8 m without `S`):

| Orbit | Forces | −1 d | +1 d | −3 d | +3 d | −7 d | +7 d |
|---|---|---|---|---|---|---|---|
| LEO 420 km | T | 0.000 | 0.000 | 0.004 | 0.004 | 0.032 | 0.034 |
| | TS | 0.000 | 0.002 | 0.012 | 0.013 | 0.093 | 0.086 |
| | TSD | 0.834 | 0.847 | 7.586 | 7.581 | 41.7 | 41.1 |
| SSO 700 km | TS | 0.000 | 0.000 | 0.005 | 0.005 | 0.034 | 0.030 |
| | TSD | 5.957 | 5.983 | 54.2 | 53.5 | 300.0 | 289.5 |
| GEO | TSD | 0.000 | 0.000 | 0.000 | 0.000 | 0.000 | 0.001 |
| HEO | TSD | 0.031 | 0.009 | 0.234 | 0.131 | 1.384 | 0.718 |

- **The metres at 420 km without drag** come from the Earth of the shadow. The library and GMAT take a sphere of the equatorial
  radius, Orekit the ellipsoid by default (`ellipsoid`): 3.9 m after 7 days back and 18.3 m forwards; with the same sphere,
  9 cm both ways. Orekit needs a tight tolerance there: at 1e-6 m, 6.6 m and 11.7 m of its own.
- **The metres with drag** are Orekit's density, not the direction: with the same inputs, GMAT agrees within 0.7 m at 420 km and
  9 cm at 700 km.

## Two areas

The references of `Spacecraft.SolarRadiationArea` (13.10.0): the same orbits with the forces `TSD`, the object showing the Sun three times the
area that it shows the air (`SRPArea` and `DragArea` of GMAT, an `IsotropicRadiationSingleCoefficient` and an `IsotropicDrag` of their own in Orekit).

```bash
python3 -I tools/backward_reference/gmat_backward.py <GMAT> <scratch> areas > areas-gmat.txt
java -cp "<jars>/*:<classes>" BackwardReference <data> <tests>/Data/BackwardReference/orbits.txt LEO420 TSD sphere 1e-8 3
```

| Reference | Orbit | −1 d | +1 d | −3 d | +3 d | −7 d | +7 d |
|---|---|---|---|---|---|---|---|
| Library against GMAT | LEO 420 km | 0.003 | 0.023 | 0.127 | 0.134 | 0.746 | 0.585 |
| | SSO 700 km | 0.002 | 0.011 | 0.021 | 0.038 | 0.084 | 0.084 |
| | GEO | 0.003 | 0.029 | 0.054 | 0.077 | 0.028 | 0.153 |
| | HEO | 0.005 | 0.010 | 0.036 | 0.038 | 0.111 | 0.050 |
| Library against Orekit | GEO | 0.000 | 0.000 | 0.000 | 0.000 | 0.003 | 0.002 |

With one area in the place of two, GMAT is 26 to 217 m away after 7 days at 420 km, 188 to 244 m at 700 km, 2.7 to 2.9 km on the
geostationary orbit and 1.0 to 1.35 km on the eccentric one. Orekit against GMAT is as with one area: its own density leaves the metres where there is drag.

## A state inside the window

The references of `PropagationOptions.CarryInitialState` (13.8.0, #1118): the same orbits and forces, with a burn of
(0.3, −0.2, 0.1) m/s in ICRF 12 hours before the date of the state, specific impulse 300 s, 1000 kg before it. The state given is
that of the object without the burn. Each reference carries it back to the burn, applies the burn, then goes forwards to 0, 1, 3 and
7 days after the date of the state. The part before the burn is that of the runs above.

```bash
python3 -I tools/backward_reference/gmat_backward.py <GMAT> <scratch> burn > burn-gmat.txt
java -cp "<jars>/*:<classes>" JoinedReference <data> <tests>/Data/BackwardReference/orbits.txt LEO420 T sphere 1e-8
```

`JoinedReference` runs with the forces `T` at 1e-8 m and `TS` at 1e-9 m; each run writes its states, and with `T` also:

- `covariance`: the 21 terms (lower triangle, m and s) of the covariance 6 hours after the date of the state, from 50 m and 0.01 m/s on
  each axis at that date, by Orekit's state transition matrices back to the burn and forwards;
- `second`: the state, at the date given, of an object that the first one meets 6 hours later at 120 m, with 100 m and 0.02 m/s;
- `risk`: the miss (m) and the probability of collision of that encounter, Patera (2005), for a combined radius of 20 m.

GMAT and Orekit agree within 9 mm at the date of the state and 18 cm after 7 days (`T`, `TS`). The distances in m of one solution of the
library, RK7(8) at 1e-12, over 7 days on each side of the date of the state, to GMAT:

| Orbit | Forces | −7 d | −3 d | −1 d | 0 d | +1 d | +3 d | +7 d |
|---|---|---|---|---|---|---|---|---|
| LEO 420 km | T | 0.024 | 0.020 | 0.003 | 0.001 | 0.010 | 0.028 | 0.030 |
| | TS | 0.030 | 0.010 | 0.000 | 0.003 | 0.015 | 0.037 | 0.052 |
| | TSD | 0.638 | 0.097 | 0.002 | 0.006 | 0.044 | 0.212 | 0.771 |
| SSO 700 km | T | 0.040 | 0.011 | 0.002 | 0.005 | 0.005 | 0.003 | 0.036 |
| | TS | 0.028 | 0.008 | 0.003 | 0.002 | 0.004 | 0.005 | 0.036 |
| | TSD | 0.079 | 0.020 | 0.002 | 0.002 | 0.001 | 0.009 | 0.015 |
| GEO | TSD | 0.028 | 0.054 | 0.003 | 0.002 | 0.030 | 0.080 | 0.159 |
| HEO | TSD | 0.110 | 0.034 | 0.005 | 0.008 | 0.021 | 0.045 | 0.083 |

And to Orekit:

| Orbit | Forces | −7 d | −3 d | −1 d | 0 d | +1 d | +3 d | +7 d |
|---|---|---|---|---|---|---|---|---|
| LEO 420 km | T | 0.032 | 0.004 | 0.000 | 0.001 | 0.006 | 0.020 | 0.065 |
| | TS | 0.093 | 0.012 | 0.000 | 0.000 | 0.007 | 0.032 | 0.128 |
| SSO 700 km | T | 0.034 | 0.005 | 0.000 | 0.001 | 0.011 | 0.029 | 0.049 |
| | TS | 0.034 | 0.005 | 0.000 | 0.001 | 0.011 | 0.029 | 0.048 |
| GEO | TS | 0.001 | 0.000 | 0.000 | 0.000 | 0.001 | 0.001 | 0.003 |
| HEO | TS | 0.011 | 0.003 | 0.001 | 0.000 | 0.003 | 0.009 | 0.015 |

The covariance is within 2.4e-8 of Orekit's (each term over the product of its standard deviations), the miss within 2.3 mm and the
probability within 5.7e-7 of its value (Linux, 2026-12-28).
