# EOP and ITRS reference probe (#340)

`itrs_probe.c` measures the need and the accuracy of the ITRS frame and the Earth orientation parameter (EOP) reader that
the design of #340 proposes. It is a developer tool, run by hand; the build and the tests never run it. It links the
vendored SOFA (release 2023-10-11, `external-lib/sofa-src`) and CSPICE (`external-lib/cspice.a`).

## Data

The EOP files are not committed. Download them into a directory of their own:

```bash
mkdir -p /tmp/eop && cd /tmp/eop
curl -sO https://maia.usno.navy.mil/ser7/finals2000A.all             # IERS Rapid Service/Prediction Centre (USNO)
curl -s -o eopc04.txt https://hpiers.obspm.fr/iers/eop/eopc04/eopc04.1962-now   # IERS 20 C04 (Paris Observatory)
```

## Build and run

From the repository root:

```bash
gcc -O2 -I external-lib/includeLinux -I external-lib/sofa-src tools/eop_reference/itrs_probe.c \
    external-lib/sofa-src/*.c external-lib/cspice.a -lm -o itrs_probe
S=IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolarSystem
for mode in sweep predict interp finals spicefinals onesided; do
  ./itrs_probe $S/latest_leapseconds.tls $S/earth_latest_high_prec.bpc /tmp/eop/eopc04.txt /tmp/eop/finals2000A.all $mode
done
```

## Modes

| Mode | Compares |
|---|---|
| `sweep` | On 1305 epochs from 2000-01-01 to 2026-02-12 (the EOP data of the committed `earth_latest_high_prec.bpc`, every 7.31 days at varying times of day): the IERS conventional GCRS → ITRS rotation (SOFA, IAU 2006/2000A, dX/dY, xp/yp, UT1 and s' from 20 C04), the library's model (IAU 2006 precession, IAU 2000B nutation with the P03 adjustments, as `Iau2006Model.CipXY`) with the same EOP, SPICE's ITRF93, TIRS without EOP and TIRS with UT1 but no polar motion |
| `predict` | The predicted span of the committed bpc (its last datum 2026-02-12, its end 2026-05-11) against 20 C04 |
| `interp` | Linear interpolation of UT1 − UTC across a leap second, linear and 4-point Lagrange interpolation of UT1 − TAI and of the pole |
| `finals` | The past values of `finals2000A.all` against 20 C04, through the library's model |
| `spicefinals` | SPICE's ITRF93 against the library's model with `finals2000A.all`, 2016-12-01 to 2026-02-12, every 1.31 days (the UTC days of a leap second skipped: the probe's own mapping of their fraction differs between SOFA and its SPICE string) |
| `onesided` | The 4-point window clamped in the last interval of a series against the centred window, C04 from 2000 |

A rotation difference is the angle of R₁ R₂ᵀ, shown in metres at the equatorial radius (6378137 m), the largest
displacement of a point on the ground.

## Figures (measured 2026-12-04, finals2000A.all and 20 C04 downloaded that day)

| Comparison | Largest | RMS |
|---|---|---|
| Library model + EOP, no dX/dY, against the IERS reference | 1.16 mas, 3.6 cm | 1.2 cm |
| Library model + EOP + dX/dY, against the IERS reference | 0.90 mas, 2.8 cm | 0.8 cm |
| SPICE ITRF93 (bpc) against the IERS reference | 8.41 mas, 26 cm (3.4 mas about z, 8.0 mas about x/y) | 16 cm |
| SPICE ITRF93 against the library model + EOP | 8.54 mas, 26 cm | 16 cm |
| `Frame.TIRS` (UT1 = UTC, no polar motion) against the IERS reference | 10.2″, 314 m | 130 m |
| `new TirsFrame(eop)` (UT1, no polar motion) against the IERS reference | 0.56″, 17 m | 12 m |
| finals2000A past values against 20 C04 (library model) | 7.8 cm | 1.0 cm |
| bpc prediction against 20 C04, 0.5 / 28.5 / 56.5 / 84.5 days after its last datum | 0.22 / 2.1 / 6.4 / 11.7 m | |
| Linear interpolation of UT1 − UTC across a leap second | 0.974 s, 453 m | |
| Linear against 4-point Lagrange, UT1 − TAI / pole | 51 µs, 2.4 cm / 0.14 mas, 4 mm | |
| SPICE ITRF93 against the library model + finals2000A, 2016-12 to 2026-02-12 | 8.66 mas, 26.8 cm | 21 cm |
| Window clamped in the last interval against centred, UT1 / pole | 29 µs, 1.3 cm / 0.19 mas, 6 mm | |
