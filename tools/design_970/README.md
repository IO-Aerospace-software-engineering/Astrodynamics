# The probe of the design of #970

Removed before the merge, as `tools/design_961` was. Every figure of the design PR comes from it.

- `prototype.patch`: the extension of the variational equations in the library (#970), never applied to the library
  sources of this branch. `PropagationDynamics.ExtendVariationalEquations` (internal, static, true by default) switches
  it off, so that the probe compares the two reads in one process. `VariationalSegmentData.KeepStageJacobians` (internal,
  static, false by default) switches on option (c): the run keeps the 13 stage Jacobians of each accepted step, which
  the extension then reads instead of evaluating them again. The patch also keeps the shortened step for the values at an
  event, in the run and in the replay (`PropagationDynamics.Evaluate(…, restart: true)`).
- `Probe/`: a console project whose assembly takes the name of the conformance runner, which the library lists in
  `InternalsVisibleTo`, so that it reads the internals of a solution without changing the library.

## Running it

From the repository root, the native library built and copied as `CLAUDE.md` says:

```bash
git apply tools/design_970/prototype.patch
dotnet build tools/design_970/Probe -c Release -o probe
DATA=IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolarSystem
export DOTNET_TC_CallCountingDelayMs=0
dotnet probe/IO.Astrodynamics.ConformanceRunner.dll $DATA profile R4        # M1 (run it on main, without the patch)
dotnet probe/IO.Astrodynamics.ConformanceRunner.dll $DATA accuracy R2 1e-11 # M2; "noise" after the tolerance for Q
dotnet probe/IO.Astrodynamics.ConformanceRunner.dll $DATA cost R4           # M3
dotnet probe/IO.Astrodynamics.ConformanceRunner.dll $DATA allocation R2    # M5
dotnet probe/IO.Astrodynamics.ConformanceRunner.dll $DATA fingerprint R2    # M4, compared with a build of main:
# without the patch, dotnet build tools/design_970/Probe -c Release -p:DefineConstants=MAIN -o probe-main
```

The cases are R2 and R4 of `CovariancePropagationBenchmarks`, built as the benchmark builds them, and the LEO and HEO of
M2 of #964 (EGM2008 10×10, the Moon and the Sun, no drag), one day at 1e-9 or 1e-11. `results/` holds the outputs the
design cites, taken in a shared 4-core Linux x64 cloud container, .NET SDK 10.0.405, on main a215132.
