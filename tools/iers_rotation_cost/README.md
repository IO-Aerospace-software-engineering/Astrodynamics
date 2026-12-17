# IAU 2006/2000A in the CIO chain: agreement and cost (#993)

Measurements for the design of #993 (open choice A: the route of the CIP X, Y) and for the grid option of #994. A
developer tool, run by hand; it is not in the solution, and the build and the tests never run it. It changes nothing in
the library: it references `IO.Astrodynamics` only to check that its copy of the present chain is the library bit for
bit, and every route it measures runs on its own copies.

## What is measured

Every chain goes from TT centuries t and UT1 days from J2000 to TIRS → ICRF, `Qᵀ(X, Y, s) · Z(ERA)` as
`TirsFrame.ComputeOrientation` forms it (before its quaternion); its transpose is GCRS → TIRS, SOFA's
`iauC2tcio(iauC2ixys(X, Y, s), ERA, I)`. The CIO locator s is `CioLocator` (iauS06) on every route.

| Route | X, Y |
|---|---|
| B | the present model: IAU 2006 precession (Fukushima-Williams), IAU 2000B nutation (77 terms) + P03, X = NPB[2][0], Y = NPB[2][1] (`Baseline2000B`, the library's code and its coefficient files) |
| R1 | IAU 2000A nutation of `iauNut00a` (678 luni-solar + 687 planetary terms) + the P03 adjustments of `iauNut06a`, then the NPB of the library's Fukushima-Williams angles (SOFA's `iauPnm06a` route), X = NPB[2][0], Y = NPB[2][1] |
| R2 | the series of `iauXy06` (polynomial, 653 luni-solar + 656 planetary frequencies, 4755 amplitudes) |

Each series is evaluated three or four ways (none skips a term):

| Evaluation | How |
|---|---|
| faithful | SOFA's operations in SOFA's order: the argument of each term, its `fmod`, one `Math.Sin` and one `Math.Cos` |
| SinCos | the same with one `Math.SinCos` per term |
| table | `HarmonicTable`: once per epoch, cos(m a_k), sin(m a_k) for every multiplier m of each fundamental argument a_k, from one `Math.SinCos` of a_k and the angle-addition recurrence; each term's cos and sin the product of the e^{i m a_k} of its non-zero multipliers (no reduction, no Sin or Cos per term: 5 + 13 SinCos per epoch for R1, 14 for R2). For R2, "s from the table" also takes the 66 terms of iauS06 from the same table (their 8 arguments are among the 14) |
| blocked (R2) | the table, with the amplitudes of `iauXy06` regrouped per frequency in dense blocks (X sin, X cos, Y sin, Y cos) per power of t, each power summed apart and multiplied once at the end (no rank lookup per amplitude) |

## Files

| File | What it is |
|---|---|
| `../sofa_reference/extract_nut00a.c` | Parses the `iauNut00a` tables from `external-lib/sofa-src/nut00a.c`, checks the parsed series against `iauNut00a` to the bit on 2500 epochs 1990-2040, then emits `Nutation2000AData.cs` |
| `../sofa_reference/extract_xy06.c` | Parses the `iauXy06` tables (`xyp`, `mfals`, `mfapl`, `nc`, `a`) from `xy06.c`, checks them against `iauXy06` to the bit on 2500 epochs 1990-2040, then emits `CipXy2006Data.cs` |
| `../sofa_reference/iers_rotation_ref.c` | The SOFA references: 2030 epochs from 1990-01-01 to 2040-01-01 UTC every 9 days, the time of day changing (the pattern of `sofa_ref.c --sweep`, to 0.1 µs), UT1 = UTC, TT and UT1 as the library's two-part dates (2451545.0, days), printed to the bit: `iauXy06` + `iauS06`, `iauXys06a`, `iauNut06a`, `iauEra00`, the GCRS → TIRS of both routes (`iauC2tcio(iauC2ixys(...), era, I)`) and `iauC2t06a` with xp = yp = 0 |
| `Nutation2000AData.cs`, `CipXy2006Data.cs` | Generated, do not edit |
| `Baseline2000B.cs`, `Rotation3.cs` | The copy of the library's present chain (checked bit for bit against `Iau2006Model` at start) |
| `SofaArguments.cs` | The fundamental arguments as SOFA writes them (iauFa*03 and the MHB2000 ones of iauNut00a) |
| `HarmonicTable.cs`, `Series2000A.cs`, `Routes.cs` | The prototypes of R1 and R2 |
| `Agreement.cs`, `Interpolation.cs`, `Benchmarks.cs`, `Program.cs` | The measurements |

## Build and run

From the repository root (gcc, and the .NET 10 SDK at `$HOME/.dotnet`):

```bash
# 1. The coefficient tables and the SOFA references (each extractor refuses to print unless it is iauNut00a / iauXy06 to the bit)
SRC=$(ls external-lib/sofa-src/*.c | grep -v t_sofa_c)
for p in extract_nut00a extract_xy06 iers_rotation_ref; do
  gcc -O2 -I external-lib/includeLinux -I external-lib/sofa-src tools/sofa_reference/$p.c $SRC -lm -o /tmp/$p
done
/tmp/extract_nut00a external-lib/sofa-src/nut00a.c > tools/iers_rotation_cost/Nutation2000AData.cs
/tmp/extract_xy06 external-lib/sofa-src/xy06.c > tools/iers_rotation_cost/CipXy2006Data.cs
/tmp/iers_rotation_ref > tools/iers_rotation_cost/sofa_reference.csv      # 1.9 MB, not committed (.gitignore)

# 2. The measurements
cd tools/iers_rotation_cost
export PATH=$HOME/.dotnet:$PATH DOTNET_ROOT=$HOME/.dotnet               # BenchmarkDotNet needs dotnet on the PATH
dotnet run -c Release -- agreement                                       # checks, then the agreement tables (a few s)
dotnet run -c Release -- interpolation                                   # the grid errors (about 30 s)
dotnet run -c Release -- bench --filter '*'                              # every benchmark (about 25 min)
dotnet run -c Release -- bench --filter '*ChainBenchmarks*'              # or one class: Chain, Component, Day, Grid
```

`agreement` stops with an exception unless `Baseline2000B` is the library's `Iau2006Model` to the bit (X, Y, s and
TIRS → ICRF, 2030 epochs), the faithful R1 nutation + P03 is `iauNut06a` to the bit and the faithful R2 is `iauXy06` to
the bit (all three hold: .NET's `Math.Sin`/`Math.Cos` are glibc's on Linux).

## Machine

Measured 2026-12-16 on Intel Xeon Processor @ 2.30 GHz (Sapphire Rapids class, family 6 model 167, AVX-512, KVM guest,
4 cores), Ubuntu 24.04.5 LTS, .NET SDK 10.0.405, runtime .NET 10.0.16 X64 RyuJIT, BenchmarkDotNet 0.14.0 (the version of
`IO.Astrodynamics.Performance`), `DefaultJob`, Release. gcc 13 `-O2` for the C side.

## Agreement (2030 epochs, 1990-2040, UT1 = UTC)

1 µas = 4.848137e-12 rad; an angle is that of R_lib R_sofaᵀ (from the Frobenius norm of the difference, ‖A − B‖ =
2√2 sin(θ/2), which keeps its digits down to the rounding floor of 2e-16 rad), and in metres at 6378137 m.

Against S, SOFA's series route (`iauXy06`, `iauS06`, `iauC2tcio(iauC2ixys)`):

| Route | max \|ΔX\| rad (µas) | RMS ΔX µas | max \|ΔY\| rad (µas) | RMS ΔY µas | max \|Δs\| rad | max angle rad (mm) | RMS angle mm |
|---|---|---|---|---|---|---|---|
| B (2000B, the library) | 3.64e-9 (750.87) | 203.93 | 4.54e-9 (936.53) | 191.02 | 8.12e-12 (1.675 µas) | 4.66e-9 (29.74) | 8.640 |
| R1 faithful, SinCos, table | 6.38e-12 (1.3154) | 0.2970 | 1.12e-11 (2.3068) | 0.6626 | 1.55e-14 | 1.13e-11 (0.0723) | 0.0225 |
| R2 faithful, SinCos | 0 | 0 | 0 | 0 | 1.6e-22 | 1.76e-16 | 0 |
| R2 table, s of CioLocator | 2.2e-19 | 0 | 2.0e-20 | 0 | 1.6e-22 | 1.92e-16 | 0 |
| R2 table, s from the table | 2.2e-19 | 0 | 2.0e-20 | 0 | 2.7e-23 | 1.92e-16 | 0 |
| R2 blocked, s from the table | 8.7e-19 | 0 | 2.7e-20 | 0 | 4.0e-23 | 1.92e-16 | 0 |

Against M, SOFA's matrix route (`iauXys06a` = `iauPnm06a` → `iauBpn2xy`, `iauS06`; the route of `iauC2i06a` and
`iauC2t06a`):

| Route | max \|ΔX\| rad (µas) | RMS ΔX µas | max \|ΔY\| rad (µas) | RMS ΔY µas | max \|Δs\| rad | max angle rad (mm) | RMS angle mm |
|---|---|---|---|---|---|---|---|
| B (2000B, the library) | 3.64e-9 (750.76) | 203.89 | 4.54e-9 (937.28) | 191.03 | 8.13e-12 (1.676 µas) | 4.67e-9 (29.76) | 8.640 |
| R1 faithful, SinCos, table | 8.7e-19 | 0 | 1.44e-16 | 0 | 2.2e-19 | 3.34e-16 | 0 |
| R2, every evaluation | 6.38e-12 (1.3154) | 0.2970 | 1.12e-11 (2.3068) | 0.6626 | 1.55e-14 | 1.13e-11 (0.0723) | 0.0225 |

SOFA against itself, and the s' that `iauC2t06a` keeps (`iauPom00(0, 0, s')` = R3(s'), which TIRS leaves to the ITRS):

| Comparison | max \|ΔX\| µas | max \|ΔY\| µas | max angle rad (mm) | RMS angle mm |
|---|---|---|---|---|
| M − S (`iauXys06a` − `iauXy06`) | 1.3154 | 2.3068 | 1.13e-11 (0.0723) | 0.0225 |
| `iauC2t06a` − M (s' alone) | | | 9.11e-11 (0.5813) | 0.3026 |

M − S by decade (TT): max |ΔX| 0.598, 0.577, 0.616, 0.970, 1.315 µas and max |ΔY| 1.553, 1.746, 2.307, 2.235, 2.156 µas
for 1990-2000 to 2030-2040 (angle 0.048 to 0.072 mm).

The routes against each other: R1 − R2 is M − S exactly (1.3154 / 2.3068 µas, 0.0723 mm), whatever the evaluation;
every faster evaluation is its faithful one within 8.7e-19 rad in X, Y, 2e-22 rad in s and 2.4e-16 rad in angle (SinCos:
0, bit for bit); R1 − B and R2 − B 750.9 µas in X, 937.3 µas in Y, 29.76 mm (RMS 8.64 mm).

## Cost per TIRS orientation (X, Y, s, Q, ERA, the matrix)

Mean over 16 epochs 1990-2040; no allocation on any route (the library's `TirsFrame` allocates its `StateOrientation`).

| Chain | Mean | Error | StdDev | Ratio to B |
|---|---|---|---|---|
| B: 2000B (library copy) | 3.295 µs | 0.064 µs | 0.090 µs | 1.00 |
| Library `TirsFrame.GetStateOrientationToIcrf` (time conversions, quaternion; 216 B) | 3.863 µs | 0.077 µs | 0.152 µs | 1.17 |
| R1 faithful | 57.900 µs | 0.924 µs | 0.865 µs | 17.58 |
| R1 SinCos | 54.104 µs | 0.976 µs | 0.865 µs | 16.43 |
| R1 table | 10.056 µs | 0.233 µs | 0.625 µs | 3.05 |
| R2 faithful | 81.290 µs | 1.016 µs | 0.950 µs | 24.69 |
| R2 SinCos | 73.041 µs | 1.369 µs | 2.049 µs | 22.18 |
| R2 table, s of CioLocator | 14.862 µs | 0.308 µs | 0.833 µs | 4.51 |
| R2 table, s from the table | 13.518 µs | 0.196 µs | 0.164 µs | 4.11 |
| R2 blocked, s from the table | 10.457 µs | 0.204 µs | 0.250 µs | 3.18 |

A first run of the same chains the same day (without the blocked variant) gave B 3.290 µs, R1 faithful 58.757, SinCos
53.749, table 9.868, R2 faithful 86.619, SinCos 72.823, table 14.635 / 13.532 µs, library 3.761 µs.

The components, per epoch:

| Component | Mean | Error | StdDev |
|---|---|---|---|
| Nutation 2000B (77 terms) + P03 | 1.649 µs | 0.030 µs | 0.059 µs |
| Nutation 2000A faithful + P03 | 55.472 µs | 0.979 µs | 0.868 µs |
| Nutation 2000A SinCos + P03 | 51.513 µs | 1.008 µs | 1.275 µs |
| Nutation 2000A table + P03 | 8.086 µs | 0.144 µs | 0.240 µs |
| FW angles + NPB matrix (R1, nutation given) | 41.7 ns | 1.1 ns | 3.2 ns |
| X, Y of iauXy06 faithful | 76.949 µs | 1.014 µs | 0.899 µs |
| X, Y of iauXy06 SinCos | 68.614 µs | 0.412 µs | 0.344 µs |
| X, Y of iauXy06 table | 12.613 µs | 0.165 µs | 0.155 µs |
| X, Y of iauXy06 blocked | 9.496 µs | 0.087 µs | 0.077 µs |
| s: CioLocator (library, 66 terms) | 1.261 µs | 0.023 µs | 0.022 µs |
| X, Y and s of iauXy06 + iauS06, one table | 13.038 µs | 0.251 µs | 0.289 µs |
| Q(X, Y, s) | 47.9 ns | 0.9 ns | 0.8 ns |
| ERA | 12.0 ns | 0.08 ns | 0.06 ns |
| Q, ERA and Qᵀ Z(ERA) (X, Y, s given) | 84.3 ns | 1.7 ns | 1.8 ns |

Reading: in the present chain the nutation is half the cost (1.65 of 3.30 µs) and s 1.26 µs. The sines and cosines
dominate the faithful series (1365 pairs for R1, 1309 for R2, and an `fmod` per term for R1); `Math.SinCos` saves only
7 to 12 %. The table removes them: R1's nutation 55.5 → 8.1 µs (6.9×), R2's X, Y 76.9 → 12.6 µs (6.1×), 9.5 µs blocked.
R2's series is dearer than R1's at the same evaluation (4755 amplitudes, a power of t and a rank lookup each, against
R1's 6816 amplitudes in a fixed layout); blocking its amplitudes brings it to R1 (10.46 against 10.06 µs per orientation).
s from R2's table is nearly free (13.04 µs for X, Y and s against 12.61 µs for X, Y), which R1 cannot share (its
arguments are the MHB2000 ones for most of its terms).

## Option for #994: a grid of direct evaluations

### Error (20000 epochs drawn uniformly from 1990 to 2040 TT per row, nodes centred on the interval of the epoch)

X, Y, s of R2 (table) and dpsi, deps of R1 (table) interpolated from their grid, against the direct evaluation at the
epoch; the angle is that of Q(X, Y, s) interpolated against Q direct (ERA cancels).

| Step | Nodes | max \|ΔX\| rad (µas) | max \|ΔY\| rad (µas) | max \|Δs\| rad (µas) | max angle of Q rad (mm) | RMS angle mm | max \|Δdpsi\| µas | max \|Δdeps\| µas |
|---|---|---|---|---|---|---|---|---|
| 1 h | 4 | 3.82e-15 (7.878e-4) | 4.17e-15 (8.603e-4) | 6.83e-18 (1.408e-6) | 4.27e-15 (2.721e-5) | 8.302e-6 | 1.983e-3 | 8.592e-4 |
| 1 h | 8 | 6.94e-18 (1.431e-6) | 6.57e-18 (1.356e-6) | 1.15e-20 (2.367e-9) | 3.38e-16 (2.154e-6) | 3.181e-7 | 3.022e-6 | 1.356e-6 |
| 3 h | 4 | 3.15e-13 (0.0649) | 3.40e-13 (0.07012) | 5.37e-16 (1.107e-4) | 3.44e-13 (2.195e-3) | 6.695e-4 | 0.1633 | 0.07011 |
| 3 h | 8 | 7.81e-18 (1.61e-6) | 5.93e-18 (1.223e-6) | 1.08e-20 (2.233e-9) | 2.51e-16 (1.603e-6) | 3.443e-7 | 3.525e-6 | 1.224e-6 |
| 6 h | 4 | 4.90e-12 (1.011) | 5.27e-12 (1.088) | 8.73e-15 (1.801e-3) | 5.45e-12 (0.03475) | 0.01071 | 2.541 | 1.088 |
| 6 h | 8 | 3.81e-16 (7.858e-5) | 4.37e-16 (9.022e-5) | 6.76e-19 (1.394e-7) | 4.52e-16 (2.881e-6) | 7.293e-7 | 1.976e-4 | 9.039e-5 |
| 12 h | 4 | 7.86e-11 (16.21) | 8.88e-11 (18.31) | 1.32e-13 (0.02725) | 9.01e-11 (0.5749) | 0.1699 | 40.69 | 18.29 |
| 12 h | 8 | 9.90e-14 (0.02043) | 1.08e-13 (0.02227) | 1.63e-16 (3.37e-5) | 1.10e-13 (6.995e-4) | 1.297e-4 | 0.05137 | 0.0223 |
| 1 day | 4 | 1.20e-9 (248.3) | 1.33e-9 (275.3) | 2.10e-12 (0.4323) | 1.39e-9 (8.855) | 2.688 | 625.1 | 275.2 |
| 1 day | 8 | 1.96e-11 (4.041) | 2.35e-11 (4.846) | 2.95e-14 (6.083e-3) | 2.37e-11 (0.1514) | 0.02822 | 10.16 | 4.85 |

The 8-node rows of 1 h and 3 h are the rounding floor (about 7e-18 rad in X and Y, 3e-16 rad in the angle, the floor of
the angle measure): the truncation is below it from 3 h down. The short periods of the luni-solar nutation set the
truncation at the long steps: 6.86 days (3105 µas, argument 2l + 2F + 2Ω), 7.10 days (3857 µas) and 9.12 days (5161 µas)
above 1 mas, 4.68 days (110 µas) and 5.49 days (290 µas) above 100 µas, 4.00 days (13 µas) above 10 µas, the largest of
the dpsi and deps amplitudes of `iauNut00a`.

### Cost, one day at 60 s (1441 orientations), per orientation

The grid of the day evaluated directly (the day plus the nodes beyond its ends: ⌈24 h / step⌉ + nodes evaluations), the
Lagrange weights of each epoch (n² operations), X, Y, s interpolated, then Q, ERA and the matrix. Every row 0 B allocated.

| Nodes from | Step | 4 nodes | 8 nodes |
|---|---|---|---|
| R1 table | 1 h | 312.9 ns | 366.1 ns |
| R1 table | 3 h | 216.3 ns | 253.8 ns |
| R1 table | 6 h | 183.4 ns | 227.4 ns |
| R1 table | 12 h | 170.7 ns | 216.0 ns |
| R1 table | 1 day | 163.2 ns | 207.8 ns |
| R2 blocked | 1 h | 317.2 ns | 365.9 ns |
| R2 blocked | 3 h | 211.7 ns | 258.9 ns |
| R2 blocked | 6 h | 189.7 ns | 232.3 ns |
| R2 blocked | 12 h | 171.5 ns | 219.8 ns |
| R2 blocked | 1 day | 165.1 ns | 211.2 ns |

(Error of the means 0.9 to 6.4 ns.) The same day evaluated directly at each epoch: B 3.557 µs, R1 table 9.500 µs,
R2 table 13.406 µs, R2 blocked 10.263 µs per orientation. The floor of a grid read, about 160 to 210 ns, is the
weights and the 84 ns of Q, ERA and the matrix; precomputing the weights of a fixed 60 s grid would lower it. A
propagation longer than a day amortises the nodes beyond the ends over more epochs.
