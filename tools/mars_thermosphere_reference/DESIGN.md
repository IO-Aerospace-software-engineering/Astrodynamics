Design of #431 (design track of #850): a thermosphere for `MarsStandardAtmosphere`. **Draft: design only, no implementation.** The branch holds the reference scripts of the measurements below (`tools/mars_thermosphere_reference/`).

## 1. The need, measured

`MarsStandardAtmosphere` (main 2530886) continues the 139 K isothermal layer of Seiff (1982) above 100 km. Its density (probe `tools/mars_thermosphere_reference/probe`, the library itself) against the **Mars Climate Database v6.2** (MCD, LMD/OU/IAA/ESA/CNES, web interface, 2026-12-04; diurnal means, altitude above the areoid, Ls 0/90/180/270 × latitude 0/±45°, 12 cases per EUV scenario), geometric mean of model / MCD [min..max of the 12 cases]:

| Altitude | current, EUV min | current, EUV ave | current, EUV max | proposed (§3), EUV ave, F10.7 = 130 |
|---|---|---|---|---|
| 120 km | 2.38 | 2.38 [0.67..7.8] | 2.37 | 2.33 [0.67..7.2] (below the junction: unchanged) |
| 140 km | 3.41 | 3.14 [1.2..6.7] | 2.59 | 1.07 [0.80..1.8] |
| 160 km | 2.95 | 2.38 [0.86..5.9] | 1.39 | 1.51 [1.0..3.4] |
| 200 km | 0.60 | 0.45 [0.16..1.2] | 0.18 | 2.01 [0.94..5.7] |
| 250 km | 1.7e-2 | 1.3e-2 | 5.0e-3 | 1.82 [0.67..5.6] |
| 300 km | 2.8e-4 | 2.0e-4 | 7.4e-5 | 2.06 [0.59..7.4] |
| 400 km | 2.0e-8 | 1.9e-8 [7.8e-9..8.2e-8] | 9.8e-9 | 1.68 [0.55..5.3] |

The Mars-GRAM 2021 sample (NASA/TM-20210023957, records 200–201, 400 km, 82° N, T∞ 175 K) gives 2.6e-15 kg/m³, 4.6e7 times the layer, as #431 states.

So the issue's "underestimated above about 120 km" is to be corrected: **from 120 to about 180 km the layer is 2 to 3.4 times too dense; from about 190 km it collapses** (×0.45 at 200 km, ×1e-2 at 250 km, ×2e-4 at 300 km, ×2e-8 at 400 km). Effect on one orbit (two-body ellipse, atmosphere at rest, Cd A/m = 0.022 m²/kg; `measure.py`, F10.7 = 150):

| Orbit | Δa per orbit, current | Δa per orbit, proposed | along-track difference after one day (3π/2 · ΔΔa · N²) |
|---|---|---|---|
| 125 × 6200 km (deep dip) | −3977 m | −3291 m | 93 km |
| 150 × 6200 km (MAVEN-like) | −160 m | −85 m | 10 km |
| 255 × 320 km (MRO-like) | −4.7e-4 m | −0.23 m | 179 m |
| 300 km circular | −1.0e-5 m | −0.12 m | 91 m |
| 400 km circular (TGO-like) | −1.1e-10 m | −0.012 m | 8 m |

Operationally significant (D10): kilometres a day at aerobraking and MAVEN-like periapses, hundreds of metres a day for MRO-class science orbits, whose drag the layer gives at 1/500 to 1/1e8.

## 2. Candidate models

| | Model | Reference (readable here?) | Licence | Validity | Cost / risk |
|---|---|---|---|---|---|
| **A** | **Stewart-type global-mean thermosphere**, closed form: Bates temperature, hydrostatic partial pressure per species with inverse-square gravity, parameters regressed on F10.7 at Mars and the heliocentric distance | Stewart (1987), JPL PO NQ-802429 (not readable); its closed form as Mars-GRAM codes it: Justus, James, Johnson (1996), NASA TM-108509, subroutine THERMOS (lines THRM 27–124), and the regressions (2.1)–(2.4) of Justus, Johnson, James (1996), NASA TM-108513 (both on NTRS, read) | US Government works, public domain | thermosphere base (1.26 nbar, ZF ≈ 116–130 km) upward; regressions fitted on F10.7 at Mars 26–98 sfu, R 1.38–1.67 AU (TM-108513 table 2.1) | ~150 lines, closed form, C∞ above ZF, altitude only; global mean: no latitude, local time or season (the 12-case spread of MCD, ×0.3 to ×7, remains) |
| B | Exponential table fitted to a profile (MCD or Mars-GRAM) | MCD web interface; GRAM Suite (by request) | MCD © LMD/OU/IAA/ESA/CNES; GRAM Suite NASA "General Public Release" by request: a table derived from either is redistributed data | the profile fitted | one profile per solar level; a fit of our own, no independent reference left to check it against |
| C | A full model with context (Mars-GRAM, MCD, DTM-Mars of Bruinsma & Lemoine 2002, M-GITM) | programs and data sets; DTM-Mars's coefficients not readable here | GRAM/MCD not redistributable in an LGPL library; DTM-Mars unknown | full | out of reach of this step |
| D | Document the limit only | — | — | — | leaves the factors of §1 |

**Recommendation C1: A.** It is the thermosphere Mars-GRAM itself uses above 170 km (with MTGCM data below), in closed form from public-domain NASA memoranda, and it is the "closed-form thermosphere from a published reference that S. Guillet can verify" #431 proposes.

Check of the closed form against Mars-GRAM: with the local parameters Mars-GRAM prints in its sample record 200 (T∞ 175.2 K, TF 136.5 K, ZF 118.445 km, F10.7 at Mars 30.9), A gives 2.16e-15 kg/m³ at 399.9 km against Mars-GRAM's 2.63e-15 (0.82), He 1.89e11 / 2.24e11 m⁻³, H 1.63e11 / 1.89e11, O 2.03e10 / 2.66e10.

## 3. The model (recommendation A)

Above the base, from TM-108513 §2.1 and TM-108509 THERMOS, with F = F10.7(1 AU) / R² (R in AU), global means (ES terms 0, no latitude or local-time factor):
- T∞ = 156.3 + 0.9427 F, TF = 113.7 + 0.5791 F (K), ZF = 197.94 − 49.058 R, SCALE = 8.38 + 0.09725 F (km); pressure at ZF 1.26 nbar.
- y = (h − ZF) r_F / (r_F + h − ZF), r_F = R_M + ZF; T = T∞ − (T∞ − TF) exp(−y / SCALE).
- per species i, H_i = k T∞ / (g_F m_i), g_F = GM / r_F²: p_i = 1.26 nbar · f_i · exp(−y / H_i − (SCALE / H_i) ln(T / TF)), n_i = p_i / (k T), ρ = Σ n_i m_i, p = Σ p_i.
- heavy gases CO₂, N₂, Ar, O₂, CO, O; light gases He, H₂, H with the base pressures of THERMOS: p_He = 3.3e-16 T∞ bar, p_H₂ = 2.4e-15 bar, p_H = 5.2e-16 T∞ exp(−T∞/70) bar (T∞ ≤ 330 K; THERMOS's other branch above).
- dρ/dh in closed form (`IAltitudeDensityDerivative`): dρ/dh = Σ ρ_i (d ln p_i/dh − T′/T), d ln p_i/dh = −(1 + SCALE T′_y / T) / H_i · y′, T′ = T′_y y′, T′_y = (T∞ − TF)/SCALE · exp(−y/SCALE), y′ = (r_F/(r_F + h − ZF))² (checked against central differences of the reference, 4e-9 relative at 130 km, the differences' own error).
- GM and R_M those of the layer (NSSDC, confirmed 2026-10-24).

**C5, the heavy-gas fractions at ZF.** Stewart's own fractions (TM-108509 THRM 77–89) are not printed in the memoranda (the Pascal code of JSC-24455 is not on NTRS), except O = 1 % (THRM 90). Recommendation: **the NSSDC bulk composition** (CO₂ 95.1 %, N₂ 2.59 %, Ar 1.94 %, O₂ 0.16 %, CO 0.06 %, the fact sheet already cited) scaled to 99 %, O 1 %. Mars-GRAM's record 200 shows more CO and N₂ (its base fractions differ), Taking CO 2 % and N₂ 4 % instead moves ρ by +2 % at 150 km, +14 % at 200 km, +18 % at 250 km: inside the 12-case spread of §1, not negligible; S. Guillet may replace them with Stewart's from the GRAM Suite source if he wishes.

**C2, the junction.** Below ZF nothing changes (bit for bit). Over [ZF, ZF + W] ln ρ, ln p and T go from the layer to the thermosphere by the quintic smootherstep of #430, so ρ and its first two derivatives stay continuous (#430: RK7(8) with `IncludeInStepControl` stopped on a jump of slope). At ZF the layer is 1.4 (perihelion) to 10 (aphelion) times the thermosphere (4.0 at the mean distance), so the transition is steep:

| W | model/MCD at 125 / 130 / 135 / 140 km | steepest d ln ρ/dh / thermosphere's |
|---|---|---|
| 10 km | 1.41 / 1.05 / 0.90 / 0.93 | 4.55 |
| **20 km** | 2.16 / 1.61 / 1.20 / 1.03 | 3.02 |
| 30 km | 2.46 / 2.19 / 1.74 / 1.34 | 2.47 |

Recommendation: **W = 20 km**: half the steepest slope of 10 km (a factor 10 offset at aphelion), within the 12-case spread of MCD either way. Density decreasing every 50 m over F10.7 50–250 and R 1.38–1.67 AU at 10 and 20 km (`measure.py`, part 4); the layer stays above the thermosphere in the window (ratio ≥ 1.01), so the blend term never rises.

**C3, the solar input and the default.** Recommendation: F10.7 at 1 AU and the heliocentric distance as constructor parameters, defaults **F10.7 = 150** (the library's nominal, `SpaceWeather.Nominal`, so one nominal across the bodies) and **R = 1.52366231 AU** (NSSDC semi-major axis). At 300 km the density changes by a factor 3 between F10.7 70 and 200, and by a factor 2.5 (at F10.7 150) between perihelion and aphelion. Alternative: 130 (MTGCM's medium, MCD's "ave" pairing); the difference at 300 km is 18 %.

**C4, the API.** Recommendation: on `MarsStandardAtmosphere` itself (one Mars model, the default constructor gaining the thermosphere), not a new class:
```csharp-signature
public MarsStandardAtmosphere();                                         // F10.7 150, R the semi-major axis of Mars
public MarsStandardAtmosphere(double f107, double heliocentricDistance); // sfu at 1 AU; m (SI), e.g. 1.45 * Constants.AU
public double F107 { get; }
public double HeliocentricDistance { get; }
```
`ArgumentOutOfRangeException` naming the parameter for an F10.7 not finite or not above 0, and a distance not finite or outside [1.3, 1.7] AU (Mars's orbit, 1.381–1.666 AU, with margin; outside it ZF and the regressions mean nothing for Mars). F10.7 outside the regression's data (26–98 sfu at Mars) is extrapolated and documented, not refused. `AtmosphericModelComparer` compares the two values for `MarsStandardAtmosphere` (two Mars bodies of different solar inputs are different models for `ModelDifference`), and the CDM's `ATMOSPHERIC_MODEL` stays `MARS STANDARD ATMOSPHERE`. The CLI keeps the default constructor. The model stays altitude-only (`IGeodeticDensityModel`, `IAltitudeDensityDerivative`), allocation-free, with no epoch: a propagation over weeks takes one R.

## 4. What moves, and the version

- Every Mars density above ZF (123.2 km at the default R; 116–130 km over the orbit): §1's factors. Below ZF bit for bit, so the curve fit, the layer, Seiff's comparison and every test below ~116 km are unchanged.
- Tests whose figures move: `MarsStandardAtmosphereDomainTests` (the hydrostatic check of the layer at 150, 200, 400, 1000 km; temperature at 100 km unchanged), `StandardAtmosphereDerivativeTests` (Mars 150–1000 km, still checked by Ridders against the new branch), `MarsDragTests` (`OneDay_DragLowersTheOrbit` 200/300 km and `EveryPublicPath_DragLowersA150KmOrbit` assert a sign, still negative; their printed decays move), `StandardAtmosphereAllocationTests` (altitudes list), `AcrossTheBaseOfTheLayer_IncludeInStepControl_Completes` (apoapsis 400 km: now crosses the junction too). No golden of another body moves; no conformance case uses Mars drag.
- Public API added: the constructor and two properties → **a minor** (D1): 11.1.0 if it merges before that release, else the next minor. The change of the default constructor above ZF is the fix of a wrong result (D1), listed under **Changed** with its Migration line (pass `f107`/`heliocentricDistance` for the conditions of the mission).

## 5. Tests and references of the implementation

1. **Closed form**: the C# model against `tools/mars_thermosphere_reference/stewart.py` (an independent transcription of THERMOS and the regressions, double precision), ρ, p, T and every n_i at 120–1000 km, F10.7 {70, 150, 200}, R {1.38, 1.52, 1.67} AU: within 1e-12 relative (threshold set from the measured agreement on three platforms).
2. **Mars-GRAM's structure**: with record 200's local parameters (T∞, TF, ZF, SCALE) the species and density of Mars-GRAM's sample within the measured 0.82 → a bound from the measurement (as the test of Seiff in `MarsStandardAtmosphereReferenceTests`).
3. **MCD envelope**: at 140–400 km the 36 MCD cases above within ×0.3–×7.5 of the model at the paired F10.7 (the measured envelope, documented as the spread of a global mean, not an accuracy).
4. **Junction**: ρ, dρ/dh and d²ρ/dh² continuous across ZF and ZF + W (the existing C² tests of #433 and #437, Ridders on `IAltitudeDensityDerivative`), positive and decreasing every 10 m to 10 000 km for the corners of F10.7 and R.
5. **RK7(8) with `IncludeInStepControl`** across the junction at 1e-11 to 1e-13 (as #430's test, perigee 100 km, apoapsis 400 km) completes, and Velocity-Verlet; the drag of a 300 km orbit over a day lowers it on every public path (`MarsDragTests` extended).
6. **API**: the argument checks, `AtmosphericModelComparer` with different solar inputs, allocation-free reads.
7. A change of the dynamics: `long-validation.yml` once, not in a session container.

## 6. Documentation and CLAUDE.md lines

- XML documentation of `MarsStandardAtmosphere` (the thermosphere paragraph replaces "Domain: ... underestimated by orders of magnitude").
- `docs/reference/force-models.md`: the `MarsStandardAtmosphere` row.
- `docs/reference/covariance-propagation-provenance.md`: a row for the thermosphere and its derivative (TM-108509, TM-108513, NSSDC); the citations marked "to be verified by S. Guillet" until he confirms them.
- `docs/contributing/versioning.md`: **Added** (the constructor and properties), **Changed** (the densities above ZF, with Migration), and the Known limitation "No Martian thermosphere (#431)" of 10.2.0-preview-1's notes left as history, a new limitation "a global mean" stated.
- `IO.Astrodynamics.Net/CLAUDE.md`: the `MarsStandardAtmosphere` bullet (the thermosphere, its parameters, global mean) and the Model Selection line ("not for orbit lifetime" → orbit studies at the level of a global mean, a factor 2 against MCD, its 12-case spread ×0.3–×7).

## 7. Defects outside the scope

None filed (D7). Between 100 km and ZF the layer stays 1.9 to 2.4 times MCD's mean, within its documented factor 2.81 against Seiff; not a serious defect.

## References readable from the environment

- C. G. Justus, D. L. Johnson, B. F. James (1996), *A Revised Thermosphere for the Mars Global Reference Atmospheric Model (Mars-GRAM Version 3.4)*, NASA TM-108513, NTRS 19960042695.
- C. G. Justus, B. F. James, D. L. Johnson (1996), *Mars Global Reference Atmospheric Model (Mars-GRAM 3.34): Programmer's Guide*, NASA TM-108509, NTRS 19960036976, subroutine THERMOS.
- Mars-GRAM User Guide (2021), NASA/TM-20210023957, sample records 200–201.
- NSSDC Mars fact sheet (composition by volume, mean orbital elements).
- Mars Climate Database v6.2 web interface, https://www-mars.lmd.jussieu.fr/mcd_python/ (Forget et al. 1999; Millour et al. 2018; Gonzalez-Galindo et al. 2015 for the upper atmosphere): values used as a check, not embedded (to be verified by S. Guillet: the use of a few of its values as test references).
