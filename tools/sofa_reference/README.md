# SOFA reference harnesses

Small C programs that call the IAU SOFA library to produce the reference values and coefficient
tables used by the managed IAU 2006 / 2000B implementation in `IO.Astrodynamics/Frames/`. They are
developer tools, run by hand when the model changes or a new reference epoch is needed. The build
and the test suite never run them: what they print is committed, as literals in the tests, as a JSON
data file, or as generated C# source.

SOFA (release 2023-10-11) is already vendored in `external-lib/sofa-src`, so no extra download is
needed. Every harness builds the same way, from the repository root:

```bash
gcc -O2 -I external-lib/includeLinux \
    tools/sofa_reference/sofa_ref.c external-lib/sofa-src/*.c -lm -o sofa_ref
./sofa_ref
```

| Program | What it does | Consumed by |
|---|---|---|
| `sofa_ref.c` | Prints CIP X/Y, CIO locator s, ERA, TIO locator s', dpsi/deps, the fundamental arguments and the full rotation matrices at seven named epochs, as JSON | The expected values in `IO.Astrodynamics.Tests/Frame/Iau2006ModelTests.cs`, `GcrfFrameTests.cs`, `CirsFrameTests.cs`, `TirsFrameTests.cs` and `FrameChainIntegrationTests.cs` |
| `sofa_ref.c --sweep` | Prints CIP X/Y, CIO locator s, ERA and the GCRS-to-TIRS matrix on 300 epochs from 1990 to 2040, at varying times of day, with UT1 = UTC | `IO.Astrodynamics.Tests/Data/SofaReference/iau2006_sweep.json`, read by `Iau2006SofaSweepTests` |
| `extract_coefficients.c` | Emits the 77 IAU 2000B luni-solar nutation terms as C# source | `IO.Astrodynamics/Frames/Iau2006NutationData.cs` was generated from it |
| `extract_s06.c` | Parses the IAU 2006 CIO locator series (66 terms) from `external-lib/sofa-src/s06.c`, checks the parsed series against `iauS06` from 1990 to 2040, and only then emits it as C# source | `IO.Astrodynamics/Frames/Iau2006CioLocatorData.cs`: `./extract_s06 external-lib/sofa-src/s06.c > IO.Astrodynamics.Net/IO.Astrodynamics/Frames/Iau2006CioLocatorData.cs` |
| `starpm_ref.c` | Prints, for Barnard's star (Hipparcos I/311 and Gaia DR3), Polaris, stars at ±89.5° and ±90° and the synthetic stars of the suite, 1 to 1000 Julian years from their catalog epoch: `iauStarpm` (rv = 0, fed μα*/cos δ) and the closed form of the straight line at constant speed in long double, as C# rows (#718); with `--velocity`, the velocity at 0 to 1000 years: the central difference of `iauStarpm`'s position over ±1 year and the derivative of the straight line in long double (#731); with `--radial-velocity`, stars of a radial velocity (Barnard's star with its −110.47 km/s, synthetic stars up to ±0.45 c, the poles, and stars above 0.5 c, which the library refuses) 1 to 1000 years from their catalog epoch: `iauStarpm` fed the radial velocity and the library's model (`iauStarpm`'s steps fed μα*) in long double; with `--radial-velocity-rates`, their velocity at 0 to 1000 years: Richardson's extrapolation of the central differences of `iauStarpm`'s position over ±1 and ±½ year and the derivative of the model's observed place in long double (#723) | `StarTests.StarpmCases` in `IO.Astrodynamics.Tests/Body/StarTests.cs`, read by the tests of `Star.GetEquatorialCoordinates`; `StarVelocityTests.VelocityCases` in `IO.Astrodynamics.Tests/Body/StarVelocityTests.cs`, read by the tests of the velocity of a star's state; `StarRadialVelocityTests.PositionCases` and `VelocityCases` in `IO.Astrodynamics.Tests/Body/StarRadialVelocityTests.cs`, read by the tests of a star of a radial velocity |
| `leap_ut1_ref.c` | Prints UT1 (`iauUtcut1`) and ERA (`iauEra00`) for TAI instants across the leap second 2016-12-31T23:59:60 UTC, every 0.25 s from 35 to 38 s after 2017-01-01T00:00:00 TAI, with UT1 − UTC of zero and with the step of a leap second (−0.6 s, then +0.4 s), as C# rows (#830) | `LeapSecondUt1Tests.Sofa` in `IO.Astrodynamics.Tests/Frame/LeapSecondUt1Tests.cs`, read by the tests of UT1 and of the ERA of `TirsFrame` inside a leap second |
| `itrs_ref.c` | Reads the excerpts of IERS finals2000A committed under `IO.Astrodynamics.Tests/Data/Eop` and prints, as JSON, x_p, y_p and UT1 − UTC interpolated by the 4-point Lagrange window of the IERS `interp.f` (UT1 − TAI, clamped at the ends, long double) at chosen epochs, the leap second of 2016-12-31 included, and the GCRS → ITRS matrix of SOFA (`iauC2tcio`: IAU 2006/2000A without dX/dY, `iauPom00`, `iauSp00`) with those EOP on 300 epochs from 2025-01-01 to 2027-12-04 (#340), and in the same rows that of SOFA emulating the library's model (the CIP of `iauPn06` with `iauNut00b` adjusted for P03 as `iauNut06a` adjusts IAU 2000A, #908): `./itrs_ref IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/Eop > IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SofaReference/itrs_sweep.json` | `IersEarthOrientationParametersTests` and `ItrsFrameTests` in `IO.Astrodynamics.Tests/Frame/` |
| `pfw06_ref.c` | Prints `iauPfw06`'s Fukushima-Williams angles (γ̄, φ̄, ψ̄, ε_A) every 5 Julian years of TT from 1900 to 2100, with the t that `iauPfw06` computed from its date, as C# rows (#908) | `FukushimaWilliamsAnglesTests.Pfw06` in `IO.Astrodynamics.Tests/Frame/FukushimaWilliamsAnglesTests.cs` |
| `extract_nut00b.c` | Evaluates `iauNut06a`, `iauNut00b`, and `iauNut00b` with the P03 adjustments, plus the precession angles, at seven epochs | `Iau2006ModelTests.NutationMatchesSofaNut00bWithP03Adjustments` and the accuracy tolerances in the frame tests |
| `extract_nut00a.c` | Parses the IAU 2000A nutation series (678 luni-solar and 687 planetary terms) from `external-lib/sofa-src/nut00a.c`, checks the parsed series against `iauNut00a` to the bit on 2500 epochs from 1990 to 2040, and only then emits it as C# source (#993) | `tools/iers_rotation_cost/Nutation2000AData.cs`, the design measurements of #993 |
| `extract_xy06.c` | Parses the IAU 2006/2000A CIP X, Y series from `external-lib/sofa-src/xy06.c`, checks it against `iauXy06` to the bit on 2500 epochs from 1990 to 2040, then emits it as C# source (#993) | `tools/iers_rotation_cost/CipXy2006Data.cs` |
| `iers_rotation_ref.c` | Prints, on 2030 epochs from 1990 to 2040, the two SOFA routes of IAU 2006/2000A (the series `iauXy06` + `iauS06`, the matrix `iauXys06a`), `iauNut06a`, the ERA and the GCRS → TIRS matrices of both routes and of `iauC2t06a` with no polar motion, as CSV (#993) | `tools/iers_rotation_cost` (`agreement`), the measurements of the design of #993 |

The managed implementation follows the IERS Conventions 2010. Its coefficient tables come from the
SOFA sources through these harnesses, and its results are checked against SOFA; the code itself is
not a port of SOFA. `sofa_ref.c` at J2000.0 TT prints `cip_x_rad = -2.69463795685740364e-05`, which
is the literal asserted in `Iau2006ModelTests.CipXYAtJ2000MatchesSofaWithinNutationAccuracy`.
