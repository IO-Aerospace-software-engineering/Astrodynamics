# Design material: the speed of the RK7(8) propagation (lots 1 and 2)

Temporary folder of the design pull request, removed before merge (as `tools/design_904` was). The design itself is the
description of the pull request.

## Source of the figures

The figures of the design come from the analysis of 2026-12-10/11 on the branch `claude/magical-hypatia-iu92uk`
(folder `perf-analysis/`, not for merge): `analysis-and-review.json` (each candidate, its measured gain, its precision
evidence and the adversarial review of it), the prototype patches `forces-prototype-B1-B7-C-set.patch` and
`forces-reviewer-variant.patch`, and the harnesses of `harnesses/`. They were measured at `main` 7d42418 on a shared
4-core Linux x64 container, A and B interleaved in one process, medians; the noise there was about ±1 to 5 %.

24 h, outputs every 60 s, median ms of `Propagate` (main / lot 1 = B1 to B3, B6, B7 / lot 1 + C1, C4, C7):

| Case | 1e-11 | 1e-9 (default) |
|------|-------|----------------|
| LEO (EGM2008 10×10, Moon, Sun) | 55.2 / 32.5 / 24.3 | 46.7 / 28.4 / 21.6 |
| SSO | 51.8 / 31.2 / 23.3 | 45.6 / 28.1 / 21.3 |
| GEO, 10 bodies | 71.2 / 37.5 / 27.4 | 61.4 / 32.3 / 21.9 |
| LEO drag + SRP | 114.2 / 72.7 / 61.0 | 84.7 / 53.0 / 42.9 |

Lot 1: 0 differing bits on the 1441 outputs of each case. Lot 2 against lot 1 after 24 h, against the error of the
integrator (the run at the tolerance against a run at 1e-14):

| Case | 1e-11: departure (error) | 1e-9: departure (error) |
|------|--------------------------|-------------------------|
| LEO | 5.3 µm (6.8 mm) | 3.8 µm (0.89 m) |
| SSO | 1.2 µm (7.4 mm) | 2.2 µm (0.93 m) |
| GEO | 6e-11 m on 20 outputs, 0 at the end (1.2 µm) | 1.2e-10 m (2.1 cm) |
| LEO drag + SRP | 3.9 µm (0.42 mm) | 54 µm (4.1 cm); 634 steps → 633 |

These figures are measured again by the implementation (machine, date and commit stated in the pull request).
