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

## The IERS conventional rotation and the offsets of finals2000A (#993)

`iers_conventional_probe.c` measures what the design of #993 needs: the celestial pole offsets dX, dY of `finals2000A`
(Bulletin A, columns 96 to 125) and its Bulletin B columns (135 to 185), against IERS 20 C04, and the GCRS → ITRS
rotation of IAU 2006/2000A with them. It links SOFA only (release 2023-10-11). The rotation, the angle and the
interpolation are those of `itrs_probe.c` (Lagrange's polynomial of 4 points of x_p, y_p, UT1 − TAI, dX and dY, the window
clamped at the ends as LAGINT of `interp.f`; no sub-daily terms); the reference is the IERS conventional rotation with the
20 C04 EOP and its dX, dY added to the CIP X, Y of `iauXy06`.

```bash
gcc -O2 -I external-lib/sofa-src tools/eop_reference/iers_conventional_probe.c external-lib/sofa-src/[a-z]*.c -lm \
    -o iers_conventional_probe
for mode in model offsets eop sweep predict interp; do
  ./iers_conventional_probe /tmp/eop/eopc04.txt /tmp/eop/finals2000A.all $mode
done
```

The readme of `finals2000A` is `https://maia.usno.navy.mil/ser7/readme.finals2000A`; the readme of 20 C04 is
`https://hpiers.obspm.fr/eoppc/eop/eopc04/readme`, and its former format with the offsets labelled IAU 2000 is
`https://hpiers.obspm.fr/iers/eop/eopc04/eopc04_IAU2000.62-now`.

| Mode | Measures |
|---|---|
| `model` | X00 − X06, Y00 − Y06: the CIP of IAU 2000A (`iauBpn2xy(iauPnm00a)`, IAU 2000 precession) minus that of IAU 2006/2000A (`iauXy06`), 1990 to 2040, with least-squares fits |
| `offsets` | dX, dY of Bulletin A (flag 96 = I) and of Bulletin B against 20 C04 at the daily nodes, raw and converted (dX + X00 − X06), per span; their yearly means beside X00 − X06; the size of the 20 C04 offsets |
| `eop` | The dates of the columns; Bulletin A (flags I) and Bulletin B against 20 C04 for the pole, UT1 − UTC and the offsets (raw), per span and per year since 2015 |
| `sweep` | The GCRS → ITRS rotation against the IERS reference on 1843 epochs every 7.31 days at varying times of day, 1990-01-01 to 2026-11-16 (the end of 20 C04): (a) IAU 2006/2000A with the Bulletin A EOP, no dX/dY; (b) + Bulletin A dX/dY raw; (c) + converted; (d) Bulletin B where given, Bulletin A after, raw; (d′) the same converted; (e) the present library model (IAU 2006 precession, IAU 2000B nutation with the P03 adjustments, as `itrs_ref.c`) with the Bulletin A EOP, no dX/dY; (e′) the same with dX/dY; (f) IAU 2006/2000A with the 20 C04 EOP but no dX/dY |
| `predict` | The predicted offsets of Bulletin A against the end of its pole and UT1; on 20 C04, the error of dX = dY = 0 against holding the last value, d days later |
| `interp` | dX, dY: Lagrange's polynomial of 4 points against linear interpolation, every 0.1 day |

Spans: 1990-2000, 2000-2010, 2010 to the end of the data, 2023 to the end. 20 C04 holds an outlier of the pole on
1992-06-25 and 26 (y_p 36 mas off the days around it, which neither Bulletin A nor B has), which sets every largest value of
1990-2000 (about 31 mas, 0.96 m); 1990-2000 without it reads 12 mas, 0.38 m, set by a 10 mas excursion of 20 C04 on
1990-01-15 and 16. Ground metres are the angle times 6378137 m, UT1 the time times 7.292115e-5 rad/s times 6378137 m.

### Figures (measured 2026-12-16, finals2000A.all, eopc04.1962-now and eopc04_IAU2000.62-now downloaded that day)

**The two models.** X00 − X06 and Y00 − Y06 are not linear: −0.1 / 0.1 µas in 2000, 11.9 / 51.9 µas in 2010, 68.2 /
102.1 µas in 2020, 121.3 / 134.6 µas in 2025, 340.7 / 208.8 µas in 2040; an offset and a rate leave 105 µas in X over
1990-2040, and the quadratic fits X: −0.25 − 140.45 t + 2505.03 t² µas, Y: 0.45 + 525.56 t − 57.66 t² µas (t in Julian
centuries of TT from J2000) leave 7.3 and 9.3 µas.

**The reference of the offsets.** The `readme.finals2000A` labels the Bulletin A and B offsets "wrt IAU2000A Nutation";
the header of `eopc04.1962-now` says "Reference Precession-Nutation Model: IAU 2000", and its readme "dX, dY IAU
2006/2000A"; the dX, dY of `eopc04_IAU2000.62-now` (labelled IAU 2000) equal those of `eopc04.1962-now` bit for bit,
1984-2026. The offsets of `finals2000A` follow 20 C04 raw, with no drift of X00 − X06:

| Bulletin A against 20 C04 (µas) | mean dX | mean dY | RMS of the vector | Largest |
|---|---|---|---|---|
| raw, 2010-end | 10.9 | −22.8 | 116.8 (3.6 mm) | 1299.6 (4.0 cm) |
| converted (dX + X00 − X06), 2010-end | 74.7 | 72.7 | 167.1 (5.2 mm) | 1264.3 (3.9 cm) |
| raw, 2023-end | 26.3 | −5.7 | 97.4 (3.0 mm) | 403.8 (1.25 cm) |
| converted, 2023-end | 146.7 | 129.1 | 217.8 (6.7 mm) | 470.0 (1.45 cm) |
| Bulletin B raw, 2023-end | 0.4 | 1.0 | 41.6 (1.3 mm) | 348.8 (1.1 cm) |
| Bulletin B converted, 2023-end | 120.6 | 135.7 | 186.5 (5.8 mm) | 489.3 (1.5 cm) |

From 2012 to 2026 the yearly mean of Bulletin A − 20 C04 lies between 1.6 and 36.8 µas in dX and between −40.8 and 7.5 µas in
dY, while X00 − X06 grows from 23 to 141 µas and Y00 − Y06 from 62 to 143 µas. The slope of a regression of the daily
Bulletin A − 20 C04 on X00 − X06 (with an intercept) is +0.35 in dX and +0.51 in dY from 2010, +0.55 and +0.41 from 2000;
Bulletin B − 20 C04 −0.09 and −0.31 from 2010. A series wrt IAU 2000A against one wrt IAU 2006/2000A would give −1:
the conversion moves Bulletin A away from 20 C04 (slope +1.35, +1.51). In 1990-2000 and 2000-2010 the difference between
raw and converted is below the scatter (RMS of the vector 271 / 268 µas and 205 / 199 µas).

**Bulletin A and B against 20 C04** (at the nodes; pole \|Δx_p, Δy_p\|, UT1 − UTC, offsets raw; ground metres in brackets):

| | Pole RMS / largest (mas) | UT1 RMS / largest (ms) | dX, dY RMS / largest (mas) |
|---|---|---|---|
| A, 1990-2000* | 0.776 / 13.7 (2.4 cm / 0.43 m) | 0.0295 / 0.245 (1.4 / 11.4 cm) | 0.271 / 1.60 (0.8 / 4.9 cm) |
| A, 2000-2010 | 0.084 / 0.473 (3 mm / 1.5 cm) | 0.0208 / 0.163 (1.0 / 7.6 cm) | 0.205 / 1.48 (0.6 / 4.6 cm) |
| A, 2010-end | 0.048 / 0.200 (1 / 6 mm) | 0.0238 / 0.173 (1.1 / 8.0 cm) | 0.117 / 1.30 (0.4 / 4.0 cm) |
| A, 2023-end | 0.060 / 0.200 (2 / 6 mm) | 0.0276 / 0.123 (1.3 / 5.7 cm) | 0.097 / 0.404 (0.3 / 1.2 cm) |
| B, 1990-2000* | 1.181 / 13.3 (3.7 cm / 0.41 m) | 0.1105 / 0.752 (5.1 / 35 cm) | 0.716 / 6.30 (2.2 / 19.5 cm) |
| B, 2000-2010 | 0.241 / 0.650 (7 mm / 2.0 cm) | 0.0321 / 0.285 (1.5 / 13.3 cm) | 0.270 / 1.62 (0.8 / 5.0 cm) |
| B, 2010-end | 0.074 / 0.673 (2 mm / 2.1 cm) | 0.0248 / 0.478 (1.2 / 22 cm) | 0.125 / 1.30 (0.4 / 4.0 cm) |
| B, 2023-end | 0.025 / 0.124 (1 / 4 mm) | 0.0039 / 0.051 (0.2 / 2.4 cm) | 0.042 / 0.349 (0.1 / 1.1 cm) |

Yearly RMS of B against 20 C04: pole 0.127 mas and UT1 0.051 ms in 2018, 0.034 / 0.0076 in 2023, 0.024 / 0.0003 in 2024,
0.001 / 0.0001 in 2026; Bulletin A 0.04 to 0.07 mas and 0.016 to 0.031 ms every year. On the last 60 days of B
(2026-09-03 to 11-01) its pole and UT1 equal 20 C04 to the last digit (the offsets 0.053 mas RMS apart); before 2023 B is
farther from 20 C04 than A. The columns: A pole and UT1 1973-01-02 to 2027-12-17, observed (flag I) to 2026-12-10; A
offsets 1973-01-02 to 2027-02-25, observed to 2026-11-27 (flag P before 1980-09-27 too); B 1973-01-02 to 2026-11-01, daily
(the value changes on 18531 of 19661 days), no gap, ending 39 days before the last observed pole and UT1 of A and 26 days
before its last observed offsets; 20 C04 ends 2026-11-16, its offsets start 1984-01-01 (zeros before).

**The rotation** against the IERS reference (largest / RMS; mas and ground):

| Rotation | 2000-2010 | 2010-end | 2023-end |
|---|---|---|---|
| (a) 2006/2000A + A EOP, no dX/dY | 1.711 / 0.428 mas, 5.3 / 1.32 cm | 2.334 / 0.468 mas, 7.2 / 1.45 cm | 1.398 / 0.553 mas, 4.3 / 1.71 cm |
| (b) + A dX/dY raw | 1.713 / 0.378, 5.3 / 1.17 cm | 2.311 / 0.374, 7.2 / 1.16 cm | 1.344 / 0.399, 4.2 / 1.23 cm |
| (c) + A dX/dY converted | 1.715 / 0.375, 5.3 / 1.16 cm | 2.313 / 0.393, 7.2 / 1.21 cm | 1.335 / 0.445, 4.1 / 1.38 cm |
| (d) B then A, raw | 2.472 / 0.587, 7.6 / 1.82 cm | 3.001 / 0.392, 9.3 / 1.21 cm | 0.411 / 0.072, 1.3 / 0.22 cm |
| (d′) B then A, converted | 2.473 / 0.586, 7.7 / 1.81 cm | 3.009 / 0.412, 9.3 / 1.27 cm | 0.489 / 0.196, 1.5 / 0.61 cm |
| (e) library model + A EOP, no dX/dY | 1.734 / 0.508, 5.4 / 1.57 cm | 2.334 / 0.531, 7.2 / 1.64 cm | 1.440 / 0.584, 4.5 / 1.81 cm |
| (e′) library model + A EOP + dX/dY | 1.741 / 0.476, 5.4 / 1.47 cm | 2.320 / 0.460, 7.2 / 1.42 cm | 1.379 / 0.479, 4.3 / 1.48 cm |
| (f) 2006/2000A + C04 EOP, no dX/dY | 0.861 / 0.284, 2.7 / 0.88 cm | 0.739 / 0.303, 2.3 / 0.94 cm | 0.704 / 0.395, 2.2 / 1.22 cm |

1990-2000*: (a) 12.24 / 0.984 mas (0.38 m / 3.0 cm), (b) 11.73 / 0.963, (d) 13.18 / 2.149, (e) 12.30 / 1.024. The largest
values of (a) to (e′) after 2000 are UT1 (Bulletin A against 20 C04, 0.17 ms on 2017-12-24).

**Predictions and the end of the offsets.** Bulletin A predicts dX, dY 90 days past its last observed day (2026-11-28 to
2027-02-25, flag P, about 0.41 to 0.48 mas in dX), the pole and UT1 365 days (to 2027-12-17): 295 days hold the pole and
UT1 without offsets. On 20 C04, the error of dX = dY = 0 is the size of the offsets: RMS 305 µas (9.4 mm), largest 1394 µas
(4.3 cm) since 2010; RMS 381 to 409 µas (1.2 cm), largest 703 µas (2.2 cm) since 2022. Holding the value of day t0 at
t0 + d (t0 + d at least 30 days before the end of 20 C04):

| d (days) | Hold, from 2010: RMS / largest | Hold, from 2022: RMS / largest | Zero, from 2022: RMS |
|---|---|---|---|
| 10 | 180 / 1231 µas (5.6 mm / 3.8 cm) | 156 / 538 µas (4.8 mm / 1.7 cm) | 382 µas (1.2 cm) |
| 30 | 196 / 1363 µas (6.1 mm / 4.2 cm) | 158 / 608 µas (4.9 mm / 1.9 cm) | 383 µas (1.2 cm) |
| 90 | 291 / 1714 µas (9.0 mm / 5.3 cm) | 181 / 499 µas (5.6 mm / 1.5 cm) | 387 µas (1.2 cm) |
| 180 | 393 / 1584 µas (1.2 / 4.9 cm) | 192 / 565 µas (5.9 mm / 1.8 cm) | 390 µas (1.2 cm) |
| 365 | 246 / 1230 µas (7.6 mm / 3.8 cm) | 175 / 578 µas (5.4 mm / 1.8 cm) | 396 µas (1.2 cm) |

**Interpolation of dX, dY.** Lagrange's polynomial of 4 points against linear: 20 C04 RMS 7.9 µas, largest 152 µas
(4.7 mm), 1990 to its end (3.0 / 28 µas since 2023); Bulletin A RMS 3.7 µas, largest 73 µas (2.3 mm) (1.7 / 18.5 µas since
2023).

### Bulletin B's offsets before 1995 (`offsets_by_year.py`, review of the design of #993)

`python3 -I tools/eop_reference/offsets_by_year.py eopc04.1962-now finals2000A.all [last_year]` prints, year by year,
the mean dX of Bulletin A, Bulletin B and 20 C04 and the RMS of A − C04 and B − C04 over dX, dY. Measured 2026-12-16:
B's dX drifts from −17.4 mas (1973, RMS 17.6 mas from C04, A 0.74) through −2.9 mas (1980; 4.1 against 0.89) to
RMS 2.65 against 0.55 (1985), 1.40 against 0.32 (1990) and 0.46 against 0.29 (1995); C04 has no offsets before 1984.
B's offsets before about 1984 are of another reference, and B is further from C04 than A up to 2022.

### The conventional ITRS against SPICE's ITRF93 (`itrf93_conventional`, #993)

`tools/eop_reference/itrf93_conventional` is a console program on the library (`dotnet run -c Release --
<Data/SolarSystem> <finals2000A.all>`, the native library copied next to it as for the tests): `new ItrsFrame(eop)`, the
IERS conventional rotation of #993 (IAU 2006/2000A, dX/dY, the sub-daily terms), against SPICE's `ITRF93` of
`earth_latest_high_prec.bpc` from 2016-12-01 to 2026-02-12 every 1.31 days, the span of the mode `spicefinals` above.
Measured 2026-12-17 with the `finals2000A.all` of 2026-12-16: 8.88 mas (0.275 m) at most, RMS 0.209 m, on 2565 epochs
(8.66 mas, 26.8 cm, for the IAU 2006/2000B model before #993).
