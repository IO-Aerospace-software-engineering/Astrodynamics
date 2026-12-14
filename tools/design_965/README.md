# Probe of #965 (removed before the merge)

- `Probe`: one benchmark method of `RK78Benchmarks` or `CovariancePropagationBenchmarks` (the sources of
  `IO.Astrodynamics.Performance`, compiled in), against the library of the tree `LibRoot` names; per round a fresh
  `IterationSetup`, a full GC, then the call, its time and `GC.GetAllocatedBytesForCurrentThread`. Medians and minima.
  `dotnet build -c Release -p:LibRoot=<tree> -o p-<tree>/out`, then
  `dotnet Probe.dll rk LeoOneOrbit_EGM10_SunMoon x None 40 15` or `dotnet Probe.dll cov R4 None Sample3600s 15 15`,
  with `DOTNET_TC_CallCountingDelayMs=0`.
- `sparse.sh`: the four trees (9683725, b3d1da6, main, main + `prototype.patch`) interleaved per case, twice.
- `EndRead`: where a read at `PropagationSolution.Window.EndDate` lands in the last step (#980).
- `prototype.patch`: the change recommended for point 2, never applied to the library sources of this branch.
