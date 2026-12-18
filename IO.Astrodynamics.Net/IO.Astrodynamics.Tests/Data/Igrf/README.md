# IGRF-14 (#1001)

| File | Source |
|---|---|
| `igrf14coeffs.txt` | The coefficient table of IGRF-14, IAGA Working Group V-MOD, as NCEI publishes it (https://www.ngdc.noaa.gov/IAGA/vmod/coeffs/igrf14coeffs.txt), read 2026-12-16, sha256 `8f8d88403028fc4ee92c4f38d97b46e0a87e2cfc496045b43c9e26c1d6b0903c`, frozen so that the expected values of the tests do not move (decided by S. Guillet, 2026-12-17). Beggan, C.D., Kloss, C., Amblard, P. et al., International Geomagnetic Reference Field: the fourteenth generation, Earth Planets Space 78, 127 (2026), doi:10.1186/s40623-025-02360-0 (licence and citation confirmed by S. Guillet, 2026-12-17) |
| `igrf14_reference.txt` | The reference values of the tests, written by `tools/igrf_reference/test_values.py` from the independent synthesis `igrf_ref.py` on that file |
| `bgs.txt` | 22 values of BGS's IGRF-14 web calculator, read 2026-12-16 (`tools/igrf_reference/README.md`) |

Read by `GeomagneticModelTests` and `MagneticFieldsTests`.
