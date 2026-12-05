# Design of #904: the prototype and the probe

The material of the design of [#904](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/904)
(the error norms of RK7(8) in SSB mode). It is not part of the library and is removed by the implementation, as the probe
of #389 was.

## Files

| File | What it is |
|---|---|
| `error-norm-prototype.patch` | The prototype: the norms of the design in the library, selected at run time (`P904_STATE`, `P904_Y`), with counters of the component that drove each accepted step. Unset, the norms of main, bit for bit. |
| `../../IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Propagators/Variational/ErrorNormProbeTests.cs` | The probe, run on demand (`IO_ASTRODYNAMICS_PROBE_904=1`). Without the patch every run takes the norms of main. |
| `table.py` | Tabulates the `MEASURE` lines of a result file: steps / end-state error / Φ error per case, norm and tolerance. |
| `results/ssb-mode.txt` | `Probe_SsbCases`: the cases of #904 and #389 in SSB mode (and the lunar orbit about the Earth), each with its twin about the body orbited. |
| `results/geocentric.txt` | `Probe_GeocentricCases`: the three goldens and the GMAT conformance cases 001 to 003. |
| `results/date-sweep.txt` | `Probe_DateSweep`: the equatorial LEO in SSB mode at 1e-11 on the 1st and 15th of each month of 2024. |
| `results/fixed-step-convergence.txt` | `Probe_FixedStepConvergence`: fixed RK7(8) steps from 60 s to 6 s against 5 s, SSB mode and about the Earth. |
| `results/ephemeris-noise.txt` | `Probe_EphemerisNoise`: the residual of the positions SSB mode reads from the kernels about a polynomial of degree 8 over 2 min. |
| `results/test-sample-s5-y2.txt` | The test classes of the option run under the recommended norms (S5, Y2). |
| `results/cost-lines.txt` | `DefaultIntegratorFiguresTests` SSB and covariance cost lines under each pair of norms. |

## The norms

State (`P904_STATE`):

- **S0** Hairer's per-component norm, `|e_i| / (atol + rtol max(|y0_i|, |y1_i|))`, maximum over the six (main).
- **S1** the vector magnitude: `|e_r| / (atol + rtol max(|r0|, |r1|))`, the same for `v`, Euclidean `|e_r|`.
- **S2** S1 with `r` and `v` relative to the dominant body: the largest `GM / ρ²` at the segment start among the central
  body and the third bodies of the ephemeris cache.
- **S3** S0 with each component relative to the dominant body.
- **S4** the change over the step, `|e_r| / (atol + rtol |r1 − r0|)` (the form of GMAT's `RSSStep`).
- **S5** S0 when the central body dominates, S2 otherwise.

Y (`P904_Y`), each column of Y scaled by the perturbation it stands for (`|r0|`, `|v0|`, `|p|`):

- **Y0** Hairer's per-entry norm on the scaled entries (main).
- **Y1** Y0 with the column scales relative to the dominant body (C2 (b) of the design of #389).
- **Y2** each entry against `atol + rtol` times the largest scaled entry of its 3×3 block of Y0 and Y1 (a parameter
  column: its three entries).
- **Y3** each 3-vector of a column (position rows, velocity rows): its Euclidean error against `atol + rtol` times its
  largest norm over Y0 and Y1.

## Running

```bash
# from the repository root, on a branch of its own
git apply tools/design_904/error-norm-prototype.patch
cd IO.Astrodynamics.Net
dotnet build IO.Astrodynamics.Tests/IO.Astrodynamics.Tests.csproj -c Release
IO_ASTRODYNAMICS_PROBE_904=1 IO_ASTRODYNAMICS_PROBE_904_OUT=/tmp/ssb.txt \
  dotnet test IO.Astrodynamics.Tests/IO.Astrodynamics.Tests.csproj -c Release --no-build \
  --filter "FullyQualifiedName~ErrorNormProbeTests.Probe_SsbCases"
python3 ../tools/design_904/table.py /tmp/ssb.txt
```

`P904_CASES` (prefixes of the case names), `P904_OFF` (state norms) and `P904_ON` (pairs such as `S2Y2`) restrict a
run. Any other test runs under the norms `P904_STATE` and `P904_Y` name.

The results were measured on Linux x64 in a session container, on main 0722faea with the prototype, on 2026-12-05.
The step counts are deterministic on a platform; the times are not reliable in that container.
