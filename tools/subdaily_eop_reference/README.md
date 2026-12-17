# Sub-daily EOP corrections: references and measurements (#993)

Scope item 3 of #993: the diurnal and semi-diurnal corrections of the polar motion and of UT1 that the IERS adds to its
daily Earth orientation parameters (EOP) after their interpolation. This directory measures them for the design: what
each IERS routine implements, their time arguments, their size from 1990 to 2040, and a C# prototype checked against
the gfortran-compiled IERS routines. It is a developer tool, run by hand; the build and the tests never run it, and the
C# project is not in the solution. Figures measured 2026-12-16. Since the implementation (2026-12-17) it also generates the
library's coefficients and the reference of its tests (section 7).

## Sources (not committed)

The IERS routines are not committed (licences below). Download them into a directory of their own, with the two chapters
of the IERS Conventions (2010) whose tables the prototype checks:

```bash
E=/tmp/eop && mkdir -p $E && cd $E
curl -sO https://hpiers.obspm.fr/iers/models/interp.f                                   # INTERP, LAGINT, PMUT1_OCEANS, PM_GRAVI
for f in PMSDNUT2 UTLIBR FUNDARG; do curl -sO https://iers-conventions.obspm.fr/content/chapter5/software/$f.F; done
for f in ORTHO_EOP CNMTX RG_ZONT2; do curl -sO https://iers-conventions.obspm.fr/content/chapter8/software/$f.F; done
curl -sO https://iers-conventions.obspm.fr/content/chapter5/icc5.pdf
curl -sO https://iers-conventions.obspm.fr/content/chapter8/icc8.pdf
pdftotext -layout icc5.pdf icc5.txt && pdftotext -layout icc8.pdf icc8.txt
```

SHA-256 of the files measured (downloaded 2026-12-16): `interp.f` 9ff5f893…b4e6, `PMSDNUT2.F` 0818b58b…0d965,
`UTLIBR.F` f523335d…2406, `FUNDARG.F` 18263cbb…ae78, `ORTHO_EOP.F` dfd1524b…5022, `CNMTX.F` 8a29c599…fc93.

## Build and run

From the repository root, with gfortran 13 and the .NET 10 SDK (`interp.f` has lines beyond column 72):

```bash
E=/tmp/eop; O=/tmp/subdaily && mkdir -p $O
F="gfortran -O2 -ffp-contract=off -std=legacy -w"
$F -ffixed-line-length-none -c $E/interp.f -o $O/interp.o
(cd $O && $F -c $E/PMSDNUT2.F $E/UTLIBR.F $E/ORTHO_EOP.F $E/CNMTX.F $E/FUNDARG.F)
$F tools/subdaily_eop_reference/subdaily_ref.f90 $O/*.o -o $O/subdaily_ref
$O/subdaily_ref tests                                   # the test cases of the routine headers
$O/subdaily_ref stats 47892 66154 7                     # 1990-01-01 to 2040-01-01, every 7 min
$O/subdaily_ref stats 47892 66154 7 69.184              # the change of each correction for an MJD moved by TT - UTC
$O/subdaily_ref dump 100000 47892 66154 $O/dump.txt     # 100000 pseudo-random epochs, raw outputs
$O/subdaily_ref json 2000 47892 66154 $O/subdaily_reference.json   # the reference of the library's tests (section 7)
$O/subdaily_ref at $O/mjds.txt                          # the corrections at the MJDs of a file (section 7)

dotnet build -c Release tools/subdaily_eop_reference/prototype --artifacts-path $O/artifacts
P="dotnet $O/artifacts/bin/SubdailyEopReference/release/SubdailyEopReference.dll"
$P tables $E $E/icc5.txt $E/icc8.txt                    # read the tables from the Fortran DATA statements, check them
$P compare $E $O/dump.txt                               # the C# ports against gfortran
$P timeargs $E 47892 66154 7                            # the time scales of the arguments
$P bench $E                                             # the cost of a call
$P generate $E $O/dump.txt IO.Astrodynamics.Net/IO.Astrodynamics/Frames/IersSubdailyTermsData.cs   # section 7
dotnet build -c Release tools/subdaily_eop_reference/prototype --artifacts-path $O/artifacts      # again, with the library
$P library $E $O/dump.txt                               # the library's IersSubdailyTerms against gfortran, its cost
```

`subdaily_ref tests` reproduces every test case of the routine headers to the 18 digits printed (PMSDNUT2 at MJD 54335,
UTLIBR at 44239.1 and 55227.4, ORTHO_EOP at 47100, CNMTX at 54964; FUNDARG within 1e-13 rad, its header's T given to 16
digits).

## 1. What each routine implements

| Routine | Source | Terms | Content | Status (header) |
|---|---|---|---|---|
| `PMUT1_OCEANS` | `interp.f` (Bizouard 2002, from Eanes's ORTHO_EOP; "Corrected: September 2007") | 71 (41 diurnal, 30 semi-diurnal) | ocean tides in x_p, y_p (and UT1, LOD): the coefficients of Tables 8.2a, 8.2b (pole) and 8.3a, 8.3b (UT1, LOD) to 0.01 µas / 0.001 µs | not IERS Conventions software |
| `PM_GRAVI` | `interp.f` | 10 diurnal | polar-motion libration, the 10 diurnal terms of Table 5.1a, to 0.01 µas | idem |
| `PMSDNUT2` | Conventions ch. 5 (Brzeziński) | 25, 10 used (`IBAND = 1`) | Table 5.1a exactly (to 0.1 µas); the 15 long-period terms and the secular rate skipped, "already contained in the observed polar motion" (§5.5.1.1) | Class 1 |
| `UTLIBR` | Conventions ch. 5 (Brzeziński) | 11 semi-diurnal | UT1 and LOD libration, Table 5.1b; **not called by interp.f** | Class 3 |
| `ORTHO_EOP` + `CNMTX` | Conventions ch. 8 (Eanes 1997) | 12 orthoweights × 71 lines of the tidal potential | the ocean-tide model of Ray et al. (1994) itself, of which Tables 8.2/8.3 are a harmonic fit (§8.2) | Class 1 (CNMTX canonical) |
| `FUNDARG` | Conventions ch. 5 | | Delaunay arguments, Simon et al. (1994) | canonical |

There is no Table 8.2c: the ocean terms are Tables 8.2a and 8.2b (x_p, y_p) and 8.3a and 8.3b (UT1, LOD). The issue's
"Tables 8.2a to 8.2c" is to be read as those four. ORTHO_EOP is not an older model: it is the Conventions' Class 1 ocean
model (Ray et al. 1994); "the older model of the Conventions (1996)" of §8.2 is another one, not measured here.

Checks of `tables` (the tables read from the Fortran DATA statements by `FortranDataTables`, no value typed, against the
tables of `icc5.txt` and `icc8.txt`):

| Check | Result |
|---|---|
| Rows | PMUT1_OCEANS 71, PM_GRAVI 10, PMSDNUT2 25, UTLIBR 11; Conventions 5.1a 25, 5.1b 11, 8.2a 41, 8.2b 30, 8.3a 41, 8.3b 30 |
| Arguments | the 71 of PMUT1_OCEANS distinct; every argument of PM_GRAVI, PMSDNUT2 (diurnal) and UTLIBR one of them; PM_GRAVI = PMSDNUT2 rows 16-25 in order |
| Periods | PER of PMSDNUT2/UTLIBR and the periods of the tables against 2π / rate of the arguments: within 9.2e-8 and 1.1e-7 relative |
| PMUT1_OCEANS x_p, y_p against 8.2a/8.2b | within 0.050 µas (the tables' rounding) |
| PMUT1_OCEANS UT1 against 8.3a/8.3b | within 0.005 µs except **M2 (2,0,0,-2,0,-2) cos: interp.f −7.14 µs, Table 8.3b −7.25 µs** (0.11 µs, 0.05 mm on the ground) |
| PMSDNUT2 against 5.1a | equal |
| PM_GRAVI against 5.1a (diurnal) | within 0.050 µas (rounding) |
| UTLIBR against 5.1b | three differences: T2 (2,0,−1,−2,2,−2) UT1 sin 0.04 (Table 0.05); N2 LOD cos −4.1 (−4.2); S2 LOD cos −9.6 (−9.5) |

A least-squares fit of the 71 harmonics to ORTHO_EOP (100000 epochs 1990-2040) gives for M2 UT1 sin −16.175, cos
−7.187 µs, between interp.f (−16.195, −7.14) and the table (−16.19, −7.25), and M2 x_p cos −27.91 against interp.f
−26.96: the harmonic tables reproduce ORTHO_EOP to about 1 µas and 0.05 µs per term
(`python3 -I tools/subdaily_eop_reference/fit_ortho_eop.py $O/dump.txt $E/interp.f`, numpy; the differences of the
routines are measured directly in section 3).

gfortran stores the coefficients as single-precision values (PMUT1_OCEANS and PM_GRAVI declare their arrays `REAL*4`;
PMSDNUT2 and UTLIBR give `DOUBLE PRECISION` arrays default-REAL literals such as `0.6`, which gfortran rounds to single
then widens, and so is the GMST cubic term `-0.0000062` of PMSDNUT2 and UTLIBR): up to 6.1e-6 µas / µs from the decimal
text. The test cases of the headers are reproduced only with those single-precision values, so the IERS's own outputs
were computed the same way. The parser mirrors gfortran (`FortranDataTables.Real`).

## 2. Time arguments

| Routine | Argument | T | γ = GMST + π |
|---|---|---|---|
| `INTERP` (interp.f) | `rjd_int`, the MJD of the data series: **UTC** for finals2000A ("fractional Modified Julian Date (MJD UTC)", its readme) and C04 (sampled at 0h UTC) | (MJD − 51544.5)/36525 of that MJD | the IAU 1982 GMST polynomial of that same T, in arcseconds, + 648000″ |
| `PMSDNUT2`, `UTLIBR` | "Time expressed as modified Julian date"; the code comment says "Julian centuries of TDB since J2000" | idem | IAU 1982 GMST of that T, mod 86400 s, / (86400/2π) + π |
| `FUNDARG` | "TT, Julian centuries since J2000 … Though T is strictly TDB, it is usually more convenient to use TT" | | |
| `ORTHO_EOP`, `CNMTX` | "Modified Julian Date" (scale not stated; to be verified by S. Guillet) | | Cartwright-Tayler-Edden phases from MJD 37076.5 |

Strictly, γ is a function of UT1 and the Delaunay arguments of TT; every routine takes one MJD for both, and interp.f
gives it the UTC of its series. Effect of the scale, the 71 + 10 + 11 terms over 1990-2040 every 7 min (3756755 epochs;
`timeargs`, and `stats … 69.184` for each routine):

| Arguments, against all of UTC (interp.f) | x_p max / rms (µas) | y_p max / rms (µas) | UT1 max / rms (µs) | ground max (mm) |
|---|---|---|---|---|
| γ of UTC, Delaunay of TT (the Conventions' scales, UT1 ≈ UTC) | 0.261 / 0.098 | 0.190 / 0.067 | 0.0247 / 0.0074 | 0.013 |
| γ and Delaunay of TT (an MJD TT given to the routines) | 7.29 / 2.72 | 4.96 / 1.79 | 0.510 / 0.163 | 0.32 |
| an MJD moved by 0.9 s (UT1 − UTC at most), ocean terms | 0.094 / 0.035 | 0.065 / 0.023 | 0.0070 / 0.0022 | 0.004 |

Per routine, an MJD moved by 69.184 s: PMUT1_OCEANS 7.20 µas, 5.03 µas, 0.535 µs; PM_GRAVI and PMSDNUT2 0.217 µas;
UTLIBR 0.036 µs (57.184 s, TT − UTC of 1990: 5.95 µas, 4.16 µas, 0.443 µs).

Rule for the library: give the corrections the **MJD of UTC the interpolation already uses** (`Position` of
`IersEarthOrientationParameters`: the ticks of the UTC label from MJD 0), as interp.f does, for every term including
UTLIBR. The result is then interp.f to the bit (below); the Conventions' strict scales differ from it by 0.26 µas and
0.025 µs, below the tables' own rounding (0.05 µas, 0.005 µs) and far below ORTHO_EOP − interp.f (1.9 µas, 0.13 µs).
Inside a leap second the UTC label is the second before (LS1), a 1 s shift: 0.1 µas. Giving TT (or TDB) to the routines
moves the result by 7 µas: an acceptance test against interp.f must give both sides the same MJD of UTC. The double of
an MJD near 66000 has a resolution of 1.3 µs of time: nothing.

## 3. Magnitudes, 1990-01-01 to 2040-01-01

Every 7 min (3756755 epochs; every 60 min gives the same figures within 0.5 %). Ground: the largest displacement at the
equatorial radius a = 6378137 m of the small rotation (Δx, Δy, Ω ΔUT1), a·√(Δx² + Δy² + (Ω ΔUT1)²), Ω = 7.292115e-5
rad/s (1 µas = 0.0309 mm, 1 µs of UT1 = 0.465 mm).

| Correction | max | rms | max on the ground |
|---|---|---|---|
| Ocean tides x_p (PMUT1_OCEANS) | 946.5 µas | 311.9 µas | 29.3 mm |
| Ocean tides y_p | 765.4 µas | 231.0 µas | 23.7 mm |
| Ocean tides UT1 | 90.07 µs | 25.15 µs | 41.9 mm |
| Libration x_p (PM_GRAVI) | 44.66 µas | 15.48 µas | 1.38 mm |
| Libration y_p (PM_GRAVI) | 44.65 µas | 15.48 µas | 1.38 mm |
| Libration x_p, y_p (PMSDNUT2) | 44.59, 44.57 µas | 15.50 µas | 1.38 mm |
| Libration UT1 (UTLIBR) | 3.724 µs | 1.602 µs | 1.73 mm (rms 0.75 mm) |
| **interp.f set** (ocean + PM_GRAVI), combined | | | **48.1 mm (rms 16.8 mm)** |
| Conventions set (ORTHO_EOP + PMSDNUT2 + UTLIBR), combined | | | 47.6 mm (rms 16.6 mm) |

| Difference between models | max | rms | ground |
|---|---|---|---|
| ORTHO_EOP − PMUT1_OCEANS, x_p / y_p | 1.94 / 1.31 µas | 0.75 / 0.48 µas | 0.060 / 0.040 mm |
| ORTHO_EOP − PMUT1_OCEANS, UT1 | 0.127 µs | 0.044 µs | 0.059 mm |
| PMSDNUT2 − PM_GRAVI, x_p / y_p | 0.333 / 0.333 µas | 0.107 µas | 0.010 mm |
| UTLIBR, absent from interp.f | 3.72 µs | 1.60 µs | 1.73 mm |

§8.2 states "The two routines agree at the level of a few microarcseconds in polar motion and a few tenths of a
microsecond in UT1": measured 1.9 µas and 0.13 µs. PMSDNUT2 and PM_GRAVI differ by the rounding of Table 5.1a (0.1 µas)
and their arguments (PM_GRAVI's l′ has the sign of its T³ term flipped, and interp.f's Ω has −6962890.2665″/cy where
FUNDARG has −6962890.5431, corrected in 2009 per its header): 0.33 µas.

For scale (tools/eop_reference, 2026-12-04): the library's model without dX/dY is within 3.6 cm of the IERS
conventional rotation, finals2000A's past values within 7.8 cm of C04, SPICE's ITRF93 within 26 cm. The sub-daily
corrections (4.8 cm) are of the size of the current model error.

The rate of the corrections (an estimate, not measured: 950 µas at the semi-diurnal frequency 1.4e-4 rad/s) is about
6e-13 rad/s for the pole and 1e-9 relative for the Earth rotation rate (LOD up to about 0.2 ms; `cor_lod`), against the
rate of the pole of about 1e-13 rad/s the frame already leaves out (`ItrsFrame` remarks).

## 4. The C# prototype

`prototype/` (net10.0 console): `FortranDataTables` reads the DATA statements of the routines (the implied DO loops,
`PARAMETER` bounds, `REAL*4` and `INTEGER` declarations, gfortran's literal kinds; it throws unless the values fill rows ×
columns exactly and the rows cover 1 to n); `ConventionsTables` reads Tables 5.1a, 5.1b, 8.2a, 8.2b, 8.3a, 8.3b from the
pdftotext output; `IersSubdaily` holds the ports, each with its Fortran's arithmetic (order of operations, `T**4` as
T²·T², its own argument polynomials, `fmod`), and two merged forms.

`compare` on 100000 pseudo-random epochs from MJD 47892.135 to 66153.966 (1990-2040), Linux x64, glibc's sin/cos on
both sides:

| C# against gfortran | max \|Δ\| | bit for bit |
|---|---|---|
| PMUT1_OCEANS x_p, y_p (µas), UT1 (µs) | 0, 0, 0 | 100000 / 100000 |
| PM_GRAVI x_p, y_p | 0, 0 | 100000 |
| PMSDNUT2 x_p, y_p | 0, 0 | 100000 |
| UTLIBR UT1 | 0 | 100000 |
| the same ports with the decimal coefficients (not gfortran's single values) | 2.3e-5 µas, 2.2e-6 µs | |
| merged form, interp.f's arguments, against PMUT1_OCEANS + PM_GRAVI | 1.1e-12 µas, 1.3e-13 µs | ~10 % |
| merged form, FUNDARG's arguments, against PMUT1_OCEANS + PM_GRAVI (+ UTLIBR) | 8.3e-4 µas, 7.0e-5 µs (3.9e-8 m) | 0 |
| merged by products (6 SinCos) against the merged form | 1.4e-12 µas, 8.2e-14 µs | ~15 % |

The merged form is one loop over the 71 arguments of PMUT1_OCEANS, the 10 coefficients of PM_GRAVI added to the x_p,
y_p coefficients of their argument and the 11 of UTLIBR to the UT1 coefficients of theirs (every libration argument
is an ocean argument), the arguments of FUNDARG (or interp.f's) computed once. The merged form by products builds
e^{i·angle} of each term from the powers −3 to 3 of the six e^{i·arg}: 6 SinCos instead of 71. Neither is bit for bit
interp.f, both are within 1e-3 µas of it: the resolution an implementation can claim against interp.f is the
arguments' (8e-4 µas with FUNDARG's Ω, 1e-12 µas with interp.f's), not the tables' rounding.

Cost per call (`bench`, Release, 262144 calls per run, 9 runs after 3 warm-up runs, min / median ns; .NET 10.0.16,
Ubuntu 24.04.5, Intel Xeon 2.30 GHz VM, 4 CPUs):

| Form | sin + cos | ns per call |
|---|---|---|
| PMUT1_OCEANS port | 71 + 71 (and 77 fmod) | 2869 / 2982 |
| PM_GRAVI port | 10 + 10 | 422 / 426 |
| PMSDNUT2 port | 20 + 20 (the Fortran calls each twice) | 437 / 438 |
| UTLIBR port | 11 + 11 | 483 / 486 |
| the four ports (interp.f + UTLIBR) | 112 + 112 | 3821 / 3869 |
| merged, UTLIBR folded in | 71 SinCos | 2203 / 2258 |
| merged, without UTLIBR | 71 SinCos | 2078 / 2137 |
| merged by products, UTLIBR folded in | 6 SinCos | 775 / 875 |

## 5. Are the daily series free of the sub-daily terms?

IERS Conventions (2010), §5.5.1.1 (icc5.pdf, version of 10 August 2012): "The subdaily variations are not part of the
polar motion values reported to and distributed by the IERS and are therefore to be added after interpolation. This is
appropriately done by the routine "INTERP.F" of the IERS EOP Product Center, which interpolates series of xIERS, yIERS
values to a chosen date and then adds the contribution for this date of (i) the tidal terms (∆x, ∆y)ocean tides derived
from Tables 8.2a and 8.2b, and (ii) the diurnal components of the (∆x, ∆y)libration terms, derived from Table 5.1a. The
long-period terms, as well as the secular variation of the libration contribution, are already contained in the
observed polar motion and need not be added to the reported values (x, y)IERS."

§5.5.3.1: "The subdaily variations are not part of the UT1 or LOD values reported to and distributed by the IERS and are
therefore to be added after interpolation. This is appropriately done for the first effect by the routine "INTERP.F" of
the IERS EOP Product Center, which interpolates series of UT1IERS and LODIERS values to a chosen date and then adds the
contribution for this date of the tidal terms ∆UT1ocean tides, or ∆LODocean tides, derived from Tables 8.3a and 8.3b. The
semi-diurnal components of the libration contribution ∆UT1libration, or ∆LODlibration derived from Table 5.1b should be
included in that routine."

The readmes of the series say nothing of it: `readme.finals2000A` (USNO) gives the columns only, the C04 readme
(hpiers.obspm.fr/eoppc/eop/eopc04/readme) "daily values … sampled at 0h UTC" and its combination steps; neither states
that the sub-daily terms are removed (Bulletin A and C04 being "values reported to and distributed by the IERS", the
Conventions' statement covers them; to be verified by S. Guillet for Bulletin A, whose `ser7.dat` does not mention it).
So adding them after the interpolation, as interp.f, is the Conventions' procedure.

SOFA has no sub-daily model, and neither reference of the repository adds one: `tools/eop_reference/itrs_probe.c`
(`interp`, mode 2: Lagrange of 4 points, nothing added) and `tools/sofa_reference/itrs_ref.c` ("interpolated by
Lagrange's polynomial of 4 points … as LAGINT of the IERS program interp.f", without PMUT1_OCEANS or PM_GRAVI). An
acceptance against SOFA must therefore run with the corrections off, or apply the same corrections on both sides (the
C reference adding PMUT1_OCEANS + PM_GRAVI (+ UTLIBR) from interp.f's coefficients). The existing tests of the reader
(`IersEarthOrientationParametersTests`, x_p, y_p within 4e-20 rad and UT1 − UTC within 1.5e-14 s of LAGINT in long
double) read `GetXp`, `GetYp`, `GetDeltaUT1` without them.

## 6. What the Conventions recommend

- Polar motion (§5.5.1, Eq. 5.11): (x_p, y_p) = (x, y)_IERS + (Δx, Δy)_ocean tides + (Δx, Δy)_libration, "if not
  estimated from the observations": the x_p, y_p of the rotation (Eq. 5.3) include both.
- Ocean tides (§5.5.1.2, §8.2): ORTHO_EOP (Class 1, Ray et al. 1994) is the model; Tables 8.2a-8.3b are its 71-term
  harmonic fit, "implemented … in the alternative software interp.f"; "The two routines agree at the level of a few
  microarcseconds in polar motion and a few tenths of a microsecond in UT1."
- Polar-motion libration (§5.5.1.3): PMSDNUT2 (Class 1), its 10 diurnal terms only, "considered similarly to the
  diurnal and semi-diurnal variations due to ocean tides".
- UT1 libration (§5.5.3.3): UTLIBR (Class 3); "should be included in that routine" (interp.f) but is not, in the
  interp.f measured; its peak-to-peak "about 0.105 mas" (measured: 3.72 µs ≈ 0.056 mas amplitude).
- Whether a later interp.f includes UTLIBR: to be verified by S. Guillet (the file measured says "Corrected: September
  2007").

## 7. The library's implementation (#993, choice D)

`IO.Astrodynamics.Net/IO.Astrodynamics/Frames/IersSubdailyTerms.cs` (internal) holds the corrections the library adds to
the interpolated EOP, `IersSubdailyTerms.Evaluate(double mjdUtc, out double xp, out double yp, out double ut1)`: x_p, y_p
in radians, `PMUT1_OCEANS` + `PM_GRAVI` of interp.f, and UT1 in seconds, `PMUT1_OCEANS` + `UTLIBR`, all at the MJD of UTC
the interpolation uses (section 2). It is the merged form by products of section 4: the 71 ocean arguments of interp.f,
the 10 `PM_GRAVI` coefficients added to the x_p, y_p coefficients of their argument, 6 SinCos per call. Two details of the
arguments:

- `PM_GRAVI`'s l′ (the sign of its T³ term flipped) is not computed: its 10 rows have a multiplier 0 on l′, and `PM_GRAVI`
  evaluated on the ocean arguments is `PM_GRAVI` bit for bit on the 100000 epochs of the dump (`generate` prints it).
- `UTLIBR` takes FUNDARG's Ω (−6962890.5431″/cy against interp.f's −6962890.2665″/cy) and its own GMST: evaluated on
  interp.f's arguments it differs from `UTLIBR` by up to 3.726e-6 µs (1.7e-9 m) on the dump. So each `UTLIBR` term is
  turned by the difference of its own argument from interp.f's (computed from both sets of arguments, reduced to
  (−π, π], at most 1.1e-6 rad from 1990 to 2040; its sine and cosine by their Taylor series to the third order).

**The generator.** The mode `generate` of the prototype reads the DATA statements of `PMUT1_OCEANS`, `PM_GRAVI` (interp.f)
and `UTLIBR` (UTLIBR.F) with `FortranDataTables`, as gfortran holds them (single precision widened), checks the row counts,
the distinct arguments, the multipliers within −3 to 3 and that every libration argument is an ocean argument, and
refuses to write unless the ports of the three routines on those tables reproduce gfortran bit for bit on every epoch of
the dump (100000 epochs, 1990-2040). It then writes `IersSubdailyTermsData.cs` (internal), each coefficient in its
shortest round-trip form (`"R"`, read back to the bit), with the provenance and the licence statement in its header.

**The modes of `subdaily_ref` for the library.** Both evaluate one subroutine, `corrections`: x_p, y_p =
(`PMUT1_OCEANS` + `PM_GRAVI`, arcseconds) × π/648000 in double, UT1 = `PMUT1_OCEANS` (s) + `UTLIBR` (µs) × 1e-6.
- `json N MJD0 MJD1 FILE`: N epochs of the dump's generator (another seed), `{"mjd", "xp", "yp", "ut1"}` with 18
  significant digits. `IO.Astrodynamics.Tests/Data/SubdailyReference/subdaily_reference.json` is
  `json 2000 47892 66154`, read by `IersSubdailyTermsTests`; regenerated only for an intended change.
- `at FILE`: one MJD of UTC per line of FILE (any Fortran real, e.g. `%.17g`), printed back with `dxp dyp dut1` in the
  same units, one line per MJD, `4es26.17e3` (18 significant digits), for `tools/sofa_reference/itrs_ref.c`, which builds
  the SOFA reference of the full IERS rotation with the same corrections.

**The mode `library`** (built when `IersSubdailyTermsData.cs` exists: the project then compiles the library's two files)
gives, on the 100000 epochs of the dump against gfortran (Linux x64, 2026-12-17):

| | max \|library − gfortran\| | equal doubles |
|---|---|---|
| x_p | 1.770e-12 µas | 9919 |
| y_p | 1.194e-12 µas | 9539 |
| UT1 | 1.355e-13 µs | 7674 |

and on the 2000 epochs of the test's JSON 1.24e-12 µas, 9.4e-13 µas and 9.5e-14 µs (the test's thresholds twice those,
to be confirmed by the CI logs of Windows and macOS arm64). Cost: 864 to 888 ns per call (min), 926 to 961 ns (median),
0 B allocated, against 898 / 925 ns for the prototype's merged form by products measured in the same session (the
extra arithmetic of the `UTLIBR` turn is within the noise of this VM; 775 ns was measured on 2026-12-16).

## Licences (verbatim; their use, the coefficients of the Conventions' tables carried as numbers in code, confirmed by S. Guillet, 2026-12-17)

`interp.f` carries no licence or copyright statement; its only provenance lines are "coded by Ch. BIZOUARD (Observatoire
de Paris) : November 2002 / Corrected : September 2007" (INTERP) and "coded by Ch. Bizouard (2002), initially coded by
McCarthy and D.Gambis(1997) for the 8 prominent tidal waves." (PMUT1_OCEANS).

`PMSDNUT2.F`, `UTLIBR.F`, `FUNDARG.F`, `ORTHO_EOP.F`, `CNMTX.F` and `RG_ZONT2.F` carry the same notice (identical but for
white space; quoted from `UTLIBR.F`):

```text
*  Copyright (C) 2008
*  IERS Conventions Center
*
*  ==================================
*  IERS Conventions Software License
*  ==================================
*
*  NOTICE TO USER:
*
*  BY USING THIS SOFTWARE YOU ACCEPT THE FOLLOWING TERMS AND CONDITIONS
*  WHICH APPLY TO ITS USE.
*
*  1. The Software is provided by the IERS Conventions Center ("the
*     Center").
*
*  2. Permission is granted to anyone to use the Software for any
*     purpose, including commercial applications, free of charge,
*     subject to the conditions and restrictions listed below.
*
*  3. You (the user) may adapt the Software and its algorithms for your
*     own purposes and you may distribute the resulting "derived work"
*     to others, provided that the derived work complies with the
*     following requirements:
*
*     a) Your work shall be clearly identified so that it cannot be
*        mistaken for IERS Conventions software and that it has been
*        neither distributed by nor endorsed by the Center.
*
*     b) Your work (including source code) must contain descriptions of
*        how the derived work is based upon and/or differs from the
*        original Software.
*
*     c) The name(s) of all modified routine(s) that you distribute
*        shall be changed.
*
*     d) The origin of the IERS Conventions components of your derived
*        work must not be misrepresented; you must not claim that you
*        wrote the original Software.
*
*     e) The source code must be included for all routine(s) that you
*        distribute.  This notice must be reproduced intact in any
*        source distribution.
*
*  4. In any published work produced by the user and which includes
*     results achieved by using the Software, you shall acknowledge
*     that the Software was used in obtaining those results.
*
*  5. The Software is provided to the user "as is" and the Center makes
*     no warranty as to its use or performance.   The Center does not
*     and cannot warrant the performance or results which the user may
*     obtain by using the Software.  The Center makes no warranties,
*     express or implied, as to non-infringement of third party rights,
*     merchantability, or fitness for any particular purpose.  In no
*     event will the Center be liable to the user for any consequential,
*     incidental, or special damages, including any lost profits or lost
*     savings, even if a Center representative has been advised of such
*     damages, or for any claim by any third party.
```

(followed by the correspondence addresses of G. Petit, BIPM, and B. Luzum, USNO). None of these files is committed here;
the prototype reads them from the download directory.
