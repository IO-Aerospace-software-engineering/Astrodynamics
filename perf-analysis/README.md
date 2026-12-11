# RK7(8) performance analysis, 2026-12-10/11 (material for the implementation session)

Not for merge: the analysis, prototypes and harnesses of the RK7(8) performance work, measured on a shared 4-core Linux container at `main` 7d42418.

- `analysis-and-review.json`: per area (dense-output, force-hot-path, integrator-loop, covariance) the analyst's candidates (`analysis.candidates`: files, description, measured gain, result class, precision evidence, decisions touched, risks) and the adversarial review (`review.verdicts`: keep, confirmed gain and class, objections, required tests; `review.missed`).
- `forces-prototype-B1-B7-C-set.patch`: the analyst's prototype of B1 to B7 (bit for bit) and of the category-2 items behind `ProtoFlags` (env `PF`: F1 = C1 (Re/r)^n by products, F4 = C4 (1+q)·sqrt(1+q), F7 = C7 (Re/r)^n factored out of the m sums, B6 fused recursion, B7 rotation pair; F2, F3, F5 rejected). Applies on 7d42418.
- `forces-reviewer-variant.patch`: the reviewer's variant with attribution switches.
- `harnesses/*.cs.txt`: harness programs (timing of the four RK78Benchmarks scenarios, 24 h accuracy dumps, the reviewer's extra bit-for-bit scenarios, covariance cases, dense-output experiments, window-search sensitivity to OutputStep). They reference the library by project; adapt the paths.

24 h, outputs every 60 s, median ms (HEAD / lot 1 = B1-B3, B6, B7 / lot 1 + C1, C4, C7):
tol 1e-11: LEO 55.2 / 32.5 / 24.3, SSO 51.8 / 31.2 / 23.3, GEO 10 bodies 71.2 / 37.5 / 27.4, LEO drag+SRP 114.2 / 72.7 / 61.0;
default 1e-9: LEO 46.7 / 28.4 / 21.6, SSO 45.6 / 28.1 / 21.3, GEO 61.4 / 32.3 / 21.9, LEO drag+SRP 84.7 / 53.0 / 42.9.
Lot 1: 0 differences on the 1441 outputs of each case. C1+C4+C7 after 24 h against lot 1: LEO 5.3 µm (integrator error against a 1e-14 run 6.8 mm), SSO 1.2 µm (7.4 mm), GEO 6e-11 m on 20 outputs, 0 at the end (1.2 µm), drag+SRP 3.9 µm (0.42 mm); at 1e-9: 3.8 µm (0.89 m), 2.2 µm (0.93 m), 1.2e-10 m (2.1 cm), 54 µm (4.1 cm); drag+SRP step count 1140 -> 1138 and 634 -> 633.
