# IGRF reference (#1001)

The measurements of the design of #1001 (the Earth's magnetic field from the IGRF): an independent synthesis of the IGRF
in double precision, the reference values it is checked against, and the probes of the design's choices. A developer
tool, run by hand; the build and the tests never run it.

| File | What it is |
|---|---|
| `igrf_ref.py` | The synthesis, written from the published model (Schmidt quasi-normalised harmonics, a = 6371.2 km, linear interpolation of the 5-year epochs, the secular variation past the last one; geodetic input on WGS84, exact), no code of the IGRF programs run |
| `measure.py` | Measurements M1 to M6 of the design |
| `igrf_cost.c` | Measurement M7: the cost of one synthesis of degree 13 in C |
| `pyigrf_tests.txt` | The 12 test values of BGS's pyIGRF14 (`tests/tests_igrf14.py`, MIT licence, C. Beggan 2024): date, itype 2, radius (km), colatitude, longitude, X, Y, Z (nT, 2 decimals) |
| `bgs.txt` | 22 values (the last 4 mid-year, a leap year among them, the date read as a calendar decimal year) of BGS's IGRF-14 web calculator, read 2026-12-16 (`https://geomag.bgs.ac.uk/web_service/GMModels/igrf/14/?latitude=…&longitude=…&altitude=…&date=…&format=json`): latitude, longitude, altitude (km, geodetic), date, X, Y, Z (nT, rounded to 1 nT), D, I (deg, 0.001), F (nT) |

## Data

The coefficients are not committed here (their licence confirmed by S. Guillet, 2026-12-17; the tests of the implementation read a frozen dated copy under `Data/`). Download them into a directory of
their own:

```bash
mkdir -p /tmp/igrf && cd /tmp/igrf
curl -sO https://www.ngdc.noaa.gov/IAGA/vmod/coeffs/igrf14coeffs.txt   # sha256 8f8d8840…0903c, read 2026-12-16
cp <repository>/tools/igrf_reference/{pyigrf_tests.txt,bgs.txt} .
```

## Run

```bash
python3 -I tools/igrf_reference/measure.py /tmp/igrf
gcc -O2 tools/igrf_reference/igrf_cost.c -lm -o /tmp/igrf/igrf_cost && /tmp/igrf/igrf_cost
echo "2025.0 1 400 45 30" | python3 -I tools/igrf_reference/igrf_ref.py /tmp/igrf/igrf14coeffs.txt
```

## Not run: BGS's Fortran program

BGS's reference program `igrf14.f` (`https://www.ngdc.noaa.gov/IAGA/vmod/igrf14.f`, sha256 0c4fe066…d2c0, no licence
stated in it) was not compiled in the design session. Its synthesis routine `igrf14syn` writes its constants as default
`REAL` literals (6371.2, 0.017453292, the WGS84 a² and b² 40680631.6 and 40408296.0), single precision unless compiled
with `-fdefault-real-8`; its b² is 4 km² below WGS84's (b 0.31 m short). To compare it with `igrf_ref.py` at full
precision, extract the routine and call it from a driver that reads `isv date itype alt colat elong` and writes `x y z f`:

```bash
sed -n '478,$p' igrf14.f > igrf14syn.f
gfortran -O2 -fdefault-real-8 driver.f igrf14syn.f -o igrf_double    # and without the flag: igrf_single
```
