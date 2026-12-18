# Surface intercept reference (#999)

`intercept_ref.c` is the measurement of the design of #999 (the surface intercept of a ray, the footprint of an
instrument and the illumination angles at a surface point). It calls CSPICE N0067's `sincpt_c` (method `ELLIPSOID`)
and `ilumin_c` on the kernels of the tests and compares them with an independent C re-implementation of the light-time
path, so that the rules the managed intercept must follow are measured rather than assumed. A developer tool, run by
hand: the build and the test suite never run it.

```bash
gcc -O2 -I external-lib/includeLinux tools/intercept_reference/intercept_ref.c external-lib/cspice.a -lm -o intercept_ref
./intercept_ref IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data        # the measured rules
./intercept_ref IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data 0      # "+S" by stlabx_c, the rejected candidate
```

`intercept_ref_output.txt` is the output of the first command on Linux x64, `intercept_ref_output_stlabx.txt` that of the
second.

| Scene | Observer | Target, frame |
|---|---|---|
| FOVLEO over the Earth | -470101 of `Data/FieldOfViewReference` (LEO, a kernel spacecraft with a CK and 27 instruments) | EARTH, ITRF93 and IAU_EARTH |
| GEO over the Earth | -470002 of `Data/OccultationReference` | EARTH, ITRF93 |
| LRO over the Moon | LRO, `Data/LRO` | MOON, its body frame (`cnmfrm_c`) |
| DSS-13 to the Moon | the station of `earthstns_itrf93_201023.bsp` (a site observer) | MOON |

Per scene, seven rays in J2000 (nadir, 40 % and 90 % of the limb angle, 1e-4 and 1e-6 rad inside the limb, 1e-6 and
1e-3 rad outside it), each with the nine corrections of `sincpt_c` (NONE, LT, LT+S, CN, CN+S, XLT, XLT+S, XCN, XCN+S):
315 cases. Then `ilumin_c` at the intercepts, the geodetic coordinates of Earth intercepts on the PCK ellipsoid and on
WGS84 (#995), the boresight and boundary vectors of five FOVLEO instruments (`getfov_c`) intercepted in their own frames
at twelve epochs, the observer side of `ilumin_c` re-implemented (its light time to the fixed point), and the cost of a `sincpt_c` call.
