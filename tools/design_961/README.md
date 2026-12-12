# Design probe of #961 (removed before the merge)

The measurements of the design of #961, the dense output of RK7(8). Nothing here is part of the library, and the whole
directory is removed before the design PR is merged.

- `stone_rk87_dense.py`: the coefficients of P. Stone's order-8 continuous extension of RK8(7)13M as rklib carries them
  (`src/rklib_variable_dense.f90`, BSD-3), 40 digits.
- `order_conditions.py`: checks that extension against the 200 order conditions up to order 8 (and the 286 of order 9),
  with the tableau read from `RK78ButcherTableau.cs`. `python3 order_conditions.py <RK78ButcherTableau.cs>`.
- `reachable_order.py`: the highest order a continuous extension can reach on the 13 stages and the first extra stages.
- `order7_extension.py`: an order-7 extension on the first three extra stages, derived here (not published), to measure
  what a cheaper extension would cost in accuracy.
- `prototype.patch`: the prototype of the extension in the library (lazy and eager, switched by
  `IO_ASTRODYNAMICS_DENSE=off|lazy|eager`, the order by `IO_ASTRODYNAMICS_DENSE_ORDER=7`). Apply it with
  `git apply tools/design_961/prototype.patch` from the repository root; it is never committed to the library sources.
- `profile_bee2639.patch`: the read hook of the profile, for a worktree of bee2639.
- `Profile/`: the profile of `Analyze` with the covariance held in RTN (M7) and the whole chain (M8), one source built
  against this tree with the prototype (`Profile/main`) and against bee2639 (`Profile/bee`, `-p:Bee2639Root=<worktree>`,
  the worktree patched with `profile_bee2639.patch`); the prototype also carries the read hook and D10
  (`IO_ASTRODYNAMICS_D10=1`).
- `Probe/`: the measurements, built against the patched library. Its assembly takes the name of the conformance runner,
  which the library lists in `InternalsVisibleTo`, to read the internals of a solution without changing the library.

```bash
git apply tools/design_961/prototype.patch
cd tools/design_961/Probe && dotnet build -c Release && cd bin/Release/net10.0
./IO.Astrodynamics.ConformanceRunner accuracy 32      # the error of the reads, every case of M2 of #957
./IO.Astrodynamics.ConformanceRunner bits             # end states and steps, to compare the modes bit for bit
DOTNET_TC_CallCountingDelayMs=0 ./IO.Astrodynamics.ConformanceRunner compare   # the modes interleaved in one process
IO_ASTRODYNAMICS_DENSE=lazy ./IO.Astrodynamics.ConformanceRunner bench          # the benchmarks of the issue

git worktree add ../bee2639 bee2639 && (cd ../bee2639 && git apply ../Astrodynamics/tools/design_961/profile_bee2639.patch)
(cd tools/design_961/Profile/bee && dotnet build -c Release -o ../out-bee -p:Bee2639Root=../../../../../bee2639)
(cd tools/design_961/Profile/main && dotnet build -c Release -o ../out-main)
cd tools/design_961/Profile/out-main && DOTNET_TC_CallCountingDelayMs=0 IO_ASTRODYNAMICS_DENSE=lazy ./IO.Astrodynamics.ConformanceRunner rtn
DOTNET_TC_CallCountingDelayMs=0 IO_ASTRODYNAMICS_DENSE=lazy IO_ASTRODYNAMICS_D10=1 ./IO.Astrodynamics.ConformanceRunner chain 5
```
