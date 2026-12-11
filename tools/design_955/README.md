# Design material: #955, PropagationSolution as the single source of truth

Temporary folder of the design pull request, removed before merge (as `tools/design_904` was). The design itself is the
description of the pull request.

`Program.cs` measures, at `main` bee2639 (after #956), the figures of the design:

- M1, M2 (`cost`): the cost of a 24 h propagation (EGM2008 10×10, Moon, Sun, RK7(8) at 1e-9) with outputs at the ends
  only, every 60 s and every 10 s, and the cost of one read of the solution against one read of the stored states;
- M3 (`spk`): the error of the SPK written from outputs at a step (10 s to 600 s), read by SPICE every 7.3 s over the
  day, against `GetStateVector`; it is the file `WriteKernels(directory, window, step)` would write;
- M4 (`search`): a distance search over the LEO day at a 60 s step, the spacecraft read from its stored states and from
  its solution.

Run from this folder, once the native library is built (see `CLAUDE.md`):

```bash
dotnet run -c Release -- all
```

The output of the run on a shared 4-core Linux x64 container, quiet, on 2026-12-11:

```text
== M1/M2: propagation cost by output step, read cost (median of 5 runs after 2 warm-ups)
LEO            OutputStep 1.00:00:00 propagate     16.3 ms  outputs 2
LEO            OutputStep 00:01:00   propagate     29.8 ms  outputs 1441
               read: solution 9.26 µs, stored states 3.29 µs
LEO            OutputStep 00:00:10   propagate     94.9 ms  outputs 8641
LEO drag+SRP   OutputStep 1.00:00:00 propagate     49.0 ms  outputs 2
LEO drag+SRP   OutputStep 00:01:00   propagate    123.6 ms  outputs 1441
               read: solution 50.98 µs, stored states 2.78 µs
LEO drag+SRP   OutputStep 00:00:10   propagate    486.3 ms  outputs 8641
GEO            OutputStep 1.00:00:00 propagate     13.2 ms  outputs 2
GEO            OutputStep 00:01:00   propagate     26.0 ms  outputs 1441
               read: solution 8.40 µs, stored states 2.75 µs
GEO            OutputStep 00:00:10   propagate     89.1 ms  outputs 8641
HEO e=0.74     OutputStep 1.00:00:00 propagate     18.0 ms  outputs 2
HEO e=0.74     OutputStep 00:01:00   propagate     33.3 ms  outputs 1441
               read: solution 8.30 µs, stored states 2.80 µs
HEO e=0.74     OutputStep 00:00:10   propagate     87.3 ms  outputs 8641
== M3: SPK (type 9, degree 7) written at a step, read by SPICE, against GetStateVector (every 7.3 s over the day)
LEO            step   10 s  SPK max |dr| 1.23E-003 m  |dv| 1.39E-006 m/s  stored-state read max |dr| 3.91E-004 m
LEO            step   30 s  SPK max |dr| 1.23E-003 m  |dv| 1.39E-006 m/s  stored-state read max |dr| 4.06E-004 m
LEO            step   60 s  SPK max |dr| 1.24E-003 m  |dv| 1.45E-006 m/s  stored-state read max |dr| 4.38E-004 m
LEO            step  120 s  SPK max |dr| 2.99E-002 m  |dv| 1.69E-004 m/s  stored-state read max |dr| 3.01E-002 m
LEO            step  300 s  SPK max |dr| 2.01E+001 m  |dv| 5.22E-002 m/s  stored-state read max |dr| 2.01E+001 m
LEO            step  600 s  SPK max |dr| 3.89E+003 m  |dv| 4.33E+000 m/s  stored-state read max |dr| 3.89E+003 m
LEO drag+SRP   step   10 s  SPK max |dr| 1.23E-003 m  |dv| 1.39E-006 m/s  stored-state read max |dr| 3.90E-004 m
LEO drag+SRP   step   30 s  SPK max |dr| 1.23E-003 m  |dv| 1.41E-006 m/s  stored-state read max |dr| 4.04E-004 m
LEO drag+SRP   step   60 s  SPK max |dr| 1.24E-003 m  |dv| 1.45E-006 m/s  stored-state read max |dr| 4.36E-004 m
LEO drag+SRP   step  120 s  SPK max |dr| 2.99E-002 m  |dv| 1.69E-004 m/s  stored-state read max |dr| 3.01E-002 m
LEO drag+SRP   step  300 s  SPK max |dr| 2.01E+001 m  |dv| 5.21E-002 m/s  stored-state read max |dr| 2.01E+001 m
LEO drag+SRP   step  600 s  SPK max |dr| 3.89E+003 m  |dv| 4.33E+000 m/s  stored-state read max |dr| 3.89E+003 m
GEO            step   10 s  SPK max |dr| 4.95E-004 m  |dv| 3.61E-008 m/s  stored-state read max |dr| 1.57E-004 m
GEO            step   30 s  SPK max |dr| 4.95E-004 m  |dv| 3.61E-008 m/s  stored-state read max |dr| 1.62E-004 m
GEO            step   60 s  SPK max |dr| 4.95E-004 m  |dv| 3.61E-008 m/s  stored-state read max |dr| 1.72E-004 m
GEO            step  120 s  SPK max |dr| 4.97E-004 m  |dv| 3.63E-008 m/s  stored-state read max |dr| 1.91E-004 m
GEO            step  300 s  SPK max |dr| 5.26E-004 m  |dv| 3.83E-008 m/s  stored-state read max |dr| 2.54E-004 m
GEO            step  600 s  SPK max |dr| 5.09E-004 m  |dv| 3.72E-008 m/s  stored-state read max |dr| 3.52E-004 m
HEO e=0.74     step   10 s  SPK max |dr| 1.33E-003 m  |dv| 9.68E-007 m/s  stored-state read max |dr| 5.01E-004 m
HEO e=0.74     step   30 s  SPK max |dr| 1.33E-003 m  |dv| 1.62E-006 m/s  stored-state read max |dr| 6.05E-004 m
HEO e=0.74     step   60 s  SPK max |dr| 4.12E-002 m  |dv| 3.00E-004 m/s  stored-state read max |dr| 4.09E-002 m
HEO e=0.74     step  120 s  SPK max |dr| 6.46E+000 m  |dv| 4.32E-002 m/s  stored-state read max |dr| 6.46E+000 m
HEO e=0.74     step  300 s  SPK max |dr| 1.46E+003 m  |dv| 7.81E+000 m/s  stored-state read max |dr| 1.46E+003 m
HEO e=0.74     step  600 s  SPK max |dr| 2.61E+004 m  |dv| 9.91E+001 m/s  stored-state read max |dr| 2.61E+004 m
== M4: distance search r > 6793 km over the day, step 60 s (median of 5 after 2 warm-ups)
LEO            stored states       6.4 ms  1666 reads  17 windows  first 2025-08-25T11:55:44.0000000Z
LEO            solution           15.2 ms  1666 reads  17 windows  first 2025-08-25T11:55:44.0000000Z
LEO drag+SRP   stored states       4.6 ms  1634 reads  17 windows  first 2025-08-25T11:55:44.0000000Z
LEO drag+SRP   solution           83.9 ms  1629 reads  17 windows  first 2025-08-25T11:55:44.0000000Z
```
