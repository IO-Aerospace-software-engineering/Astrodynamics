Design of #431 (design track of #850): a thermosphere for `MarsStandardAtmosphere`. **Draft: design only, no implementation.** The branch holds the reference scripts of the measurements below (`tools/mars_thermosphere_reference/`, `README.md` there to reproduce them).

## 1. The need, measured

`MarsStandardAtmosphere` (main 2530886) continues the 139 K isothermal layer of Seiff (1982) above 100 km. Its density (probe `tools/mars_thermosphere_reference/probe`, the library itself) against the **Mars Climate Database v6.2** (MCD, LMD/OU/IAA/ESA/CNES, web interface, 2026-12-04; diurnal means, altitude above the MOLA areoid, Ls 0/90/180/270 × latitude 0/±45°, 12 cases per EUV scenario), geometric mean of model / MCD [min..max of the 12 cases]:

| Altitude | current, EUV min | current, EUV ave | current, EUV max | proposed (§3, default F10.7 = 130), EUV ave |
|---|---|---|---|---|
| 120 km | 2.38 | 2.38 [0.67..7.8] | 2.37 | 2.33 [0.67..7.2] (below the junction: unchanged) |
| 140 km | 3.41 | 3.14 [1.2..6.7] | 2.59 | 1.07 [0.80..1.8] |
| 160 km | 2.95 | 2.38 [0.86..5.9] | 1.39 | 1.51 [1.0..3.4] |
| 200 km | 0.60 | 0.45 [0.16..1.2] | 0.18 | 2.01 [0.94..5.7] |
| 250 km | 1.7e-2 | 1.3e-2 | 5.0e-3 | 1.82 [0.67..5.6] |
| 300 km | 2.8e-4 | 2.0e-4 | 7.4e-5 | 2.06 [0.59..7.4] |
| 400 km | 2.0e-8 | 1.9e-8 [7.8e-9..8.2e-8] | 9.8e-9 | 1.68 [0.55..5.3] |

The pairing of MCD's EUV scenarios with F10.7 (at 1 AU) 70/130/200 is an assumption: MCD documents no F10.7 for them; 70/130/200 are the solar levels of Mars-GRAM's MTGCM data. Altitudes: MCD's above the areoid, the library's geodetic above the IAU ellipsoid; 1–2 km between them moves the density by 15–25 % near 130 km, inside the 12-case spread. The Mars-GRAM 2021 sample (NASA/TM-20210023957, records 200–201, 400 km, 82° N, T∞ 175 K) gives 2.6e-15 kg/m³, 4.6e7 times the layer, as #431 states.

So the issue's "underestimated above about 120 km" is to be corrected: **from 120 to about 180 km the layer is 2 to 3.4 times too dense; from about 190 km it collapses** (×0.45 at 200 km, ×1e-2 at 250 km, ×2e-4 at 300 km, ×2e-8 at 400 km). Effect on one orbit (two-body ellipse, atmosphere at rest, Cd A/m = 0.022 m²/kg; `measure.py` part 3, F10.7 = 130, mean distance):

| Orbit | Δa per orbit, current | Δa per orbit, proposed | along-track difference after one day (3π/2 · ΔΔa · N²) |
|---|---|---|---|
| 125 × 6200 km (deep dip) | −3977 m | −3288 m | 93 km |
| 150 × 6200 km (MAVEN-like) | −160 m | −80 m | 11 km |
| 255 × 320 km (MRO-like) | −4.7e-4 m | −0.20 m | 153 m |
| 300 km circular | −1.0e-5 m | −0.10 m | 78 m |
| 400 km circular (TGO-like) | −1.1e-10 m | −0.010 m | 7 m |

Operationally significant (D10): kilometres a day at aerobraking and MAVEN-like periapses, a hundred metres a day for MRO-class science orbits, whose drag the layer gives at 1/400 to 1/1e8.

## 2. Candidate models

| | Model | Reference (readable here?) | Licence | Validity | Cost / risk |
|---|---|---|---|---|---|
| **A** | **Stewart-type global-mean thermosphere**, closed form: Bates temperature, hydrostatic partial pressure per species with inverse-square gravity, parameters regressed on F10.7 at Mars and the heliocentric distance | Stewart (1987), JPL PO NQ-802429 (not readable); its closed form as Mars-GRAM codes it: Justus, James, Johnson (1996), NASA TM-108509, subroutine THERMOS (THRM 27–124), and the regressions (2.1)–(2.4) of Justus, Johnson, James (1996), NASA TM-108513 (both on NTRS, read) | US Government works, public domain | from the thermosphere base (1.26 nbar, ZF ≈ 116–130 km) upward; T∞, TF, ZF regressed on the 13 cases of TM-108513 table 2.1 (F10.7 at Mars 26–98, R 1.38–1.67 AU), SCALE on its 4 MTGCM cases only (F10.7 at Mars 41–68) | ~150 lines, closed form, C∞ above ZF, altitude only; global mean: no latitude, local time or season (MCD's 12-case spread, ×0.3 to ×7, remains) |
| B | Exponential table fitted to a profile (MCD or Mars-GRAM) | MCD web interface; GRAM Suite (by request) | MCD © LMD/OU/IAA/ESA/CNES; GRAM Suite NASA "General Public Release" by request: a table derived from either is redistributed data in an LGPL-3.0 library | the profile fitted | one profile per solar level; a fit of our own, no independent reference left to check it |
| C | A full model with context (Mars-GRAM, MCD, DTM-Mars of Bruinsma & Lemoine 2002, M-GITM) | programs and data sets; DTM-Mars's coefficients not readable here | GRAM and MCD not redistributable here; DTM-Mars unknown | full | out of reach of this step |
| D | Document the limit only | — | — | — | leaves the factors of §1 |

**Recommendation C1: A.** It is the thermosphere Mars-GRAM itself uses above 170 km (with MTGCM data below), in closed form from public-domain NASA memoranda, and it is the "closed-form thermosphere from a published reference that S. Guillet can verify" #431 proposes.

Check against Mars-GRAM: Mars-GRAM 2021 is a *modified* Stewart-type model with latitude and local-time terms (Thermpar). With the local values record 200 prints (T∞ 175.2 K, TF 136.5 K, ZF 118.445 km, ellipsoid radius 3376.6 km) and two it does not print, inferred (F10.7 at Mars 68/1.48² for SCALE, and Thermpar's latitude factor 1.14 − 0.18 cos 82° on SCALE), A gives 2.16e-15 kg/m³ at 399.9 km against Mars-GRAM's 2.63e-15 (0.82; 0.85 with R_M = 3389.5 km and no latitude factor); per species O 0.76, He 0.84, H 0.86, the gaps of Mars-GRAM's modifications, not explained further.

## 3. The model (recommendation A)

Above the base, from TM-108513 §2.1 and TM-108509 THERMOS, with F = F10.7(1 AU) / R² (R in AU), global means (ES terms 0, no Thermpar factor):
- T∞ = 156.3 + 0.9427 F, TF = 113.7 + 0.5791 F (K), ZF = 197.94 − 49.058 R, SCALE = 8.38 + 0.09725 F (km); pressure at ZF 1.26 nbar.
- y = (h − ZF) / (1 + (h − ZF) / r_F) (THRM109's (h − ZF) r_F / (r_F + h − ZF), without its overflow), r_F = R_M + ZF; T = T∞ − (T∞ − TF) exp(−y / SCALE).
- per species i, H_i = k T∞ / (g_F m_i), g_F = GM / r_F²: p_i = 1.26 nbar · f_i · exp(−y / H_i − (SCALE / H_i) ln(T / TF)), n_i = p_i / (k T), ρ = Σ n_i m_i, p = Σ p_i.
- heavy gases CO₂, N₂, Ar, O₂, CO, O; light gases He, H₂, H with THERMOS's base pressures: p_He = 3.3e-16 T∞ bar, p_H₂ = 2.4e-15 bar, p_H = 5.2e-16 T∞ exp(−T∞/70) bar for T∞ ≤ 330 K, THERMOS's other branch above (p_H jumps by 0.3 % as a function of F10.7 at T∞ = 330 K, F10.7 ≈ 351 at perihelion; no discontinuity in altitude; documented).
- dρ/dh in closed form (`IAltitudeDensityDerivative`): dρ/dh = Σ ρ_i (d ln p_i/dh − T′/T), d ln p_i/dh = −(1 + SCALE T′_y / T) / H_i · y′, T′ = T′_y y′, T′_y = (T∞ − TF)/SCALE · exp(−y/SCALE), y′ = (r_F/(r_F + h − ZF))² (the review found it within 1e-12 of a 5-point difference from 124 to 10 000 km).
- At great altitude the light gases tend to a non-zero limit (at the default, 1.7e-18 kg/m³ at 10 000 km, 2.7e-19 at 1e12 m and at 1e300 m), as the hydrostatic closed form does; documented.
- GM and R_M those of the layer (NSSDC, confirmed 2026-10-24).

**C5, the heavy-gas fractions at ZF.** Stewart's own fractions (THRM 77–89) are not printed in the memoranda (the Pascal code of JSC-24455 is not on NTRS), except O = 1 % (THRM 90). Recommendation: **the NSSDC bulk composition** (CO₂ 95.1 %, N₂ 2.59 %, Ar 1.94 %, O₂ 0.16 %, CO 0.06 %, the fact sheet already cited) scaled to 99 %, O 1 %: a cited source, though a surface composition, not that of ZF. Alternative: the fractions inverted from Mars-GRAM's record 200 (CO ≈ 2 %, N₂ ≈ 3.9 %, Ar ≈ 2.5 %, O ≈ 1.3 % at local time 11.8 h), closer to Stewart's own but resting on one local record and on the 0.82 above. CO 2 % and N₂ 4 % move ρ by +2 % at 150 km, +14 % at 200 km, +18 % at 250 km: inside the 12-case spread, not negligible. S. Guillet may supply Stewart's own from the GRAM Suite source.

**C2, the junction.** Below ZF nothing changes (bit for bit). Over [ZF, ZF + W] ln ρ, ln p and T go from the layer to the thermosphere by the quintic smootherstep of #430, so ρ and its first two derivatives stay continuous (#430: RK7(8) with `IncludeInStepControl` stopped on a jump of slope). At ZF the layer is 1.4 (perihelion) to 10 (aphelion) times the thermosphere (4.0 at the mean distance), so the transition is steep:

| W | model/MCD at 125 / 130 / 135 / 140 km | steepest d ln ρ/dh / thermosphere's |
|---|---|---|
| 10 km | 1.41 / 1.05 / 0.90 / 0.93 | 4.55 |
| **20 km** | 2.16 / 1.61 / 1.20 / 1.03 | 3.02 |
| 30 km | 2.46 / 2.19 / 1.74 / 1.34 | 2.47 |

Recommendation: **W = 20 km**: about two thirds of the steepest slope of 10 km (whose offset reaches a factor 10 at aphelion), within MCD's 12-case spread either way. Decreasing: no rise every 50 m from ZF − 1 km to ZF + W + 400 km over the whole domain of §C4 (F10.7 0.1 to 1000, R 1.38 to 1.67 AU; `measure.py` part 4). The layer falls below the thermosphere inside the window at extreme F10.7 (smallest ratio 0.87), where the blend term w′ ln(ρ_th/ρ_layer) turns positive, but stays below the slope of either branch (≤ 1.875/W · |ln ratio| ≈ 1e-5 /m there against ≈ 1.3e-4 /m); the implementation's domain test scans that domain.

**C3, the solar input and the default.** Recommendation: F10.7 at 1 AU and the heliocentric distance as constructor parameters, defaults **F10.7 = 130** and **R = 1.52366231 AU** (NSSDC semi-major axis). 130 is the medium solar level of the MTGCM data and the middle of the regressions' data; the model sits above MCD at every level above 160 km (geometric mean 1.3 to 2.2), and the library's Earth nominal, 150 (`SpaceWeather.Nominal`), raises that bias (2.34 at 200 km, 2.43 [0.69..8.8] at 300 km, 2.01 at 400 km against MCD ave). Sensitivity at 300 km: a factor 3 between F10.7 70 and 200, a factor 2.5 between perihelion and aphelion, 18 % between 130 and 150.

**C4, the API.** Recommendation: on `MarsStandardAtmosphere` itself (one Mars model, the default constructor gaining the thermosphere), not a new class:
```csharp-signature
public MarsStandardAtmosphere();                                         // F10.7 130, R the semi-major axis of Mars
public MarsStandardAtmosphere(double f107, double heliocentricDistance); // sfu at 1 AU; m (SI), e.g. 1.45 * Constants.AU
public double F107 { get; }
public double HeliocentricDistance { get; }
```
`F107` as `SpaceWeather.F107`. `ArgumentOutOfRangeException` naming the parameter for an F10.7 not finite or outside (0, 1000] sfu (the domain measured), and a distance not finite or outside [1.38, 1.67] AU (Mars's orbit, 1.381–1.666 AU; outside it ZF and the regressions mean nothing for Mars). F10.7 outside the regressions' data is extrapolated and documented, not refused. `AtmosphericModelComparer` (and so `CelestialItem.ModelDifference`) compares the two values for `MarsStandardAtmosphere`: two Mars bodies of different solar inputs are different models. The CDM's `ATMOSPHERIC_MODEL` stays `MARS STANDARD ATMOSPHERE` for every F10.7 and R (the CDM has no field for them). The CLI keeps the default constructor. The model stays altitude-only (`IGeodeticDensityModel`, `IAltitudeDensityDerivative`), immutable (thread-safe), allocation-free, with no epoch: a propagation over weeks takes one R.

## 4. What moves, and the version

- Every Mars density above ZF (123.2 km at the default R; 116–130 km over the allowed R): §1's factors. Below ZF bit for bit, so the curve fit, the layer, Seiff's comparison and every test below ~116 km are unchanged.
- Tests whose figures or cases move: `MarsStandardAtmosphereDomainTests` (the hydrostatic check of the layer at 150, 200, 400, 1000 km, now of the thermosphere; the 10 000 km scan), `StandardAtmosphereDerivativeTests` (Mars 150–1000 km, still Ridders against the new branch), `MarsDragTests` (`OneDay_DragLowersTheOrbit` 200/300 km and `EveryPublicPath_DragLowersA150KmOrbit` assert a sign, still negative; their printed decays move), `ForceModelComparisonTests` (new comparer cases); `StandardAtmosphereAllocationTests` only gains altitudes. `AcrossTheBaseOfTheLayer_IncludeInStepControl_Completes` reaches 49 km and does not cross the junction: a new test does (§5.5). No golden of another body moves; no conformance case uses Mars drag; `astro propagate --drag` about Mars (`docs/reference/cli.md`) gives the new densities.
- Public API added: the constructor and two properties → **a minor** (D1): 11.1.0 if it merges before that release (Unreleased already holds the minor of step 22), else the next minor. The change of the default constructor above ZF is the fix of a wrong result (D1), listed under **Changed** with its Migration line (pass `f107`/`heliocentricDistance` for the conditions of the mission).

## 5. Tests and references of the implementation

1. **Hydrostatic reference, independent of the closed form**: per species, dp_i/dh = −p_i m_i g(h) / (k T(h)) integrated numerically (g = GM/r², Bates T) from (ZF, 1.26 nbar · f_i) to 1000 km in extended precision (`tools/mars_thermosphere_reference`, mpmath), against the C# densities at F10.7 {70, 130, 200, 1000}, R {1.38, 1.52, 1.67} AU; threshold from the measured agreement on the three platforms. This checks THRM113's closed form, not only its transcription.
2. **Transcription**: the C# regressions, base pressures and light-gas branches against `stewart.py` (a self-consistency check of the reading of TM-108509/108513, not an independent reference; S. Guillet verifies the citations).
3. **Mars-GRAM's structure**: with record 200's printed and inferred inputs (§2), through an internal entry point taking T∞, TF, ZF, SCALE and the radius, the density and species within the measured 0.82 and per-species ratios (a bound from that measurement, as Seiff's test in `MarsStandardAtmosphereReferenceTests`).
4. **Junction and domain**: ρ, dρ/dh and d²ρ/dh² continuous across ZF and ZF + W (the C² tests of #433 and #437, Ridders on `IAltitudeDensityDerivative`); positive and decreasing every 10 m to 10 000 km at the corners and centre of the domain (F10.7 0.1, 130, 1000; R 1.38, 1.52, 1.67 AU); finite and positive at 1e300 m.
5. **RK7(8) with `IncludeInStepControl`** across the junction at 1e-11 to 1e-13, and Velocity-Verlet: an orbit whose window brackets [ZF, ZF + W] (e.g. perigee 110 km, apoapsis 400 km, the window from 150 km on the way down through the perigee), the test asserting that its lowest altitude is below ZF and its highest above ZF + W; the drag of a 300 km orbit over a day lowers it on every public path (`MarsDragTests` extended).
6. **API**: the argument checks, `AtmosphericModelComparer` with different solar inputs, allocation-free reads.
7. **MCD**: not committed (licence, §2): `measure.py` re-run in the implementation PR against the MCD outputs of `mcd_query.sh`, its figures reported there.
8. A change of the dynamics: `long-validation.yml` once, not in a session container.

## 6. Documentation and CLAUDE.md lines

- XML documentation of `MarsStandardAtmosphere` (the thermosphere paragraph replaces "Domain: ... underestimated by orders of magnitude"; the global mean, the bias against MCD, the limit at great altitude, the H branch).
- `docs/reference/force-models.md`: the `MarsStandardAtmosphere` row; `docs/reference/cli.md`: the Mars drag of `astro propagate`.
- `docs/reference/covariance-propagation-provenance.md`: row 40 (its test column: the layer's hydrostatic check up to 1000 km, the 10 000 km scan) amended, and a row for the thermosphere and its derivative (TM-108509, TM-108513, NSSDC), the citations "to be verified by S. Guillet" until he confirms them.
- `docs/contributing/versioning.md`: **Added** (the constructor and properties), **Changed** (the densities above ZF, with Migration); the Known limitations "No Martian thermosphere (#431)" of 10.2.0-preview-1 and 11.0.0 left as history; a new Known limitation: a global mean (MCD's spread ×0.3 to ×7, above it by 1.3 to 2.2 at 160–400 km).
- `IO.Astrodynamics.Net/CLAUDE.md`: the `MarsStandardAtmosphere` bullet (the thermosphere, its parameters, global mean) and the Model Selection line ("not for orbit lifetime" → orbit studies at the level of a global mean).
- The website, if it states the Mars model (Repository Process), in both languages.

## 7. Defects outside the scope

None filed (D7). Between 100 km and ZF the layer stays 1.9 to 2.4 times MCD's mean, within its documented factor 2.81 against Seiff; not a serious defect.

## References readable from the environment

- C. G. Justus, D. L. Johnson, B. F. James (1996), *A Revised Thermosphere for the Mars Global Reference Atmospheric Model (Mars-GRAM Version 3.4)*, NASA TM-108513, NTRS 19960042695.
- C. G. Justus, B. F. James, D. L. Johnson (1996), *Mars Global Reference Atmospheric Model (Mars-GRAM 3.34): Programmer's Guide*, NASA TM-108509, NTRS 19960036976, subroutine THERMOS.
- Mars-GRAM User Guide (2021), NASA/TM-20210023957, sample records 200–201.
- NSSDC Mars fact sheet (composition by volume, mean orbital elements).
- Mars Climate Database v6.2 web interface, https://www-mars.lmd.jussieu.fr/mcd_python/ (Forget et al. 1999; Millour et al. 2018; Gonzalez-Galindo et al. 2015 for the upper atmosphere): a check run from `tools/`, its outputs not committed.

## Review

One independent adversarial review of this design: no blocking finding; folded in: the junction tests that did not reach the junction (§4, §5.5), the monotonicity over the whole allowed domain (C2, C4 bounds), the default against its own figures (C3: 150 → 130), the MCD licence against the test plan (§5.7), an independent hydrostatic reference instead of the transcription alone (§5.1–5.3), the inferred inputs of the Mars-GRAM check, the overflow of y, the limit at great altitude and the H branch (§3), the SCALE regression's data, the C5 alternative, and the list of what moves.
