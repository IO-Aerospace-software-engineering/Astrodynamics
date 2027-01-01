# The tides of a solid body and relativity: the references

Developer tools, run by hand; the build and the test suite never run them. `SolidEarthTideReferenceTests` reads what they write in
`IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolidTideReference/`. Orekit 13.1.9 gives the corrections of the coefficients
at nine dates, and with GMAT R2026a six orbits carried 1, 3 and 7 days forwards from 2026-03-05T00:00:00Z: three in low orbit (420,
700 and 1 336 km), a very elliptical one, one of GPS and a geostationary one. Forces: EGM2008 10×10, the Moon and the Sun, alone (`none`), with the
solid Earth and pole tides (`tides`), with the relativistic correction (`relativity`), with both (`both`).

| File | What it does |
|---|---|
| `SolidTideReference.java` | The Orekit runs, with the constants of the library |
| `gmat_tides.py` | Writes and runs the GMAT scripts, Prince-Dormand 7(8) at 1e-12 |
| `gmat_love_tides.py` | The same about the Moon and Mars, with the tide of a Love number ([below](#the-tide-of-a-love-number-about-the-moon-and-mars)) |
| `Data/SolidTideReference/orbits.txt` | The states at the start |
| `Data/SolidTideReference/coefficients.txt` | The corrections of degree 2 to 4 by Orekit, normalized |
| `Data/SolidTideReference/states.txt`, `gmat.txt` | The states of the two references |

The data directory, the jars and the installation of GMAT are those of [`tools/backward_reference`](../backward_reference/README.md).

```bash
java -cp "<jars>/*:<classes>" SolidTideReference <data> coefficients > coefficients.txt
java -cp "<jars>/*:<classes>" SolidTideReference <data> states <tests>/Data/SolidTideReference/orbits.txt > states.txt
python3 -I tools/solid_tide_reference/gmat_tides.py <GMAT> <scratch> > gmat.txt
python3 -I tools/solid_tide_reference/gmat_love_tides.py <GMAT> <scratch>     # 20 s, writes love-orbits.txt and love-gmat.txt
```

## The distances (m)

What each effect is worth by Orekit, the distance to the run without it, and GMAT against Orekit:

| Orbit | Tides, 1 / 3 / 7 d | Relativity, 1 / 3 / 7 d | GMAT, neither | GMAT, tides | GMAT, relativity |
|---|---|---|---|---|---|
| LEO 420 km | 26.4 / 69.6 / 139.4 | 2.6 / 7.8 / 18.1 | 0.00 / 0.01 / 0.02 | 0.8 / 2.5 / 5.8 | 0.02 / 0.06 / 0.14 |
| SSO 700 km | 17.3 / 34.1 / 15.9 | 2.5 / 7.4 / 17.2 | 0.01 / 0.02 / 0.04 | 0.8 / 2.5 / 6.0 | 0.01 / 0.05 / 0.16 |
| LEO 1 336 km | 18.8 / 41.5 / 40.0 | 2.2 / 6.4 / 15.1 | 0.00 / 0.00 / 0.03 | 0.8 / 2.5 / 5.7 | 0.02 / 0.06 / 0.11 |
| HEO | 0.5 / 2.4 / 9.3 | 3.7 / 10.2 / 20.5 | 0.01 / 0.04 / 0.05 | 0.3 / 0.7 / 1.5 | 0.02 / 0.07 / 0.13 |
| GPS | 0.5 / 0.9 / 0.8 | 0.3 / 1.0 / 2.4 | 0.02 / 0.06 / 0.09 | 0.06 / 0.2 / 0.4 | 0.00 / 0.02 / 0.02 |
| GEO | 0.1 / 0.2 / 0.8 | 0.2 / 0.5 / 1.2 | 0.03 / 0.08 / 0.15 | 0.03 / 0.08 / 0.15 | 0.05 / 0.14 / 0.31 |

The library is within 5 cm of Orekit after 7 days on every orbit, whatever the forces.

- **The metres of GMAT with the tides** are its model: nominal Love numbers, without the corrections of degree 2 that depend on the
  frequency of each tide (step 2 of the IERS Conventions 2010, section 6.2), which Orekit and the library have.
- **The decimetres of GMAT with relativity** are its Lense-Thirring and de Sitter terms: `Relativity` of Orekit and the library have
  the Schwarzschild term only.

## The tide of a Love number, about the Moon and Mars

`SolidTideLoveReferenceTests` reads `love-orbits.txt` and `love-gmat.txt`: three orbits about the Moon (LP165P 20×20 in `MOON_PA`, k₂ 0.02405,
the tide raised by the Earth and the Sun; 1, 3 and 7 days) and two about Mars (GMM-2B 20×20, k₂ 0.169, raised by the Sun; 1, 2
and 3 days, the span of `mars_centre.bsp`), each with the tide and without it. `LP165P_to20` and `GMM2B_to20` are the fields of
GMAT cut at degree 20, written in the format of the library.

| Orbit | What the tide is worth | Library against GMAT, the effect | Library against GMAT, the trajectory |
|---|---|---|---|
| The Moon, 100 km polar, 80 km at 40°, elliptical | 31 to 171 m | 1.1 mm | 1.1 to 4.7 mm |
| Mars, near sun-synchronous, elliptical | 0.13 to 1.05 m | 0.4 to 6.4 mm | 7 mm to 10 cm |

The centimetres about Mars are there without the tide too. The force itself is checked apart, by the exact vector formula of
the potential of degree 2 (`SolidTideTests`): within 4e-16 of the gravity, the rounding.
