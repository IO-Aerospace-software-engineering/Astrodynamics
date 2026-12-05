# The stencil beside a window of a shorter step (#861): prototype and measurements

The measurements of the design of #861 (draft PR). Nothing here is compiled by the solution, and the library is unchanged.

- `Issue861Stencil.cs`: the variants of the stencil of a read of the stored states, each a copy of
  `Lagrange.InterpolateSorted` with a rule added (`Stencil861.Interpolate`), the balanced stencil
  (`Stencil861.Balanced`), the Lebesgue function of a stencil (`Stencil861.Lebesgue`) and the shape the implementation
  would take (`Stencil861.Fused`: the absolute sum of the coefficients the read already computes). The variant `11.2.0`
  is checked bit for bit against `Lagrange.InterpolateSorted` on every read it makes.
- `Issue861Measurements.cs`: the accuracy against SGP4 (the ISS of #742) and against the two-body closed form (a GTO from
  its perigee, `KeplerianElements.AtEpoch`), the bit-for-bit sweeps (every arc of every case of `PropagatedArcsTests`,
  `TlePropagator`, RK7(8) and Velocity-Verlet outputs, synthetic grids of one step with end steps of 0.1 to 1.05 step,
  the #742 configurations), the light-time margin and the cost per read.
- `lebesgue.py`: the largest Lebesgue function of the 8-nearest stencil over grids of one step whose first and last
  steps are 0.1 to 1 and 0.1 to 1.05 step (8.39), and of 8 equispaced nodes (6.93).
- `results/`: the outputs of the run of 2026-12-05 (Linux x64, Intel Xeon 2.10 GHz, .NET 10, Release). Each CSV line is
  `configuration;variant;worst position (m);worst velocity (m/s);epoch of the worst (s from the TLE epoch);reads
  triggered;reads changed;largest Lebesgue function of the stencils read;largest of the 11.2.0 stencils;reads;states`.

To run them, copy the two C# files into `IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Prototypes/`, build the native
library (root `CLAUDE.md`), then from `IO.Astrodynamics.Net/`:

```bash
PROTO861=1 PROTO861_OUT=/path/to/a/directory dotnet test IO.Astrodynamics.Tests -c Release --filter "FullyQualifiedName~Issue861Measurements"
```

Each fact returns at once without `PROTO861=1`. The whole set takes about 3 minutes on 4 cores.
