# Standards & Units

## SI Units

IO.Astrodynamics uses SI units throughout.

| Quantity | Unit | Symbol |
|----------|------|--------|
| Length | Meters | m |
| Mass | Kilograms | kg |
| Time | Seconds | s |
| Angle | Radians | rad |
| Velocity | Meters per second | m/s |
| Acceleration | Meters per second squared | m/s2 |
| Gravitational parameter | m3/s2 | m3/s2 |
| Temperature | Celsius | deg C |
| Pressure | Kilopascals | kPa |
| Density | Kilograms per cubic meter | kg/m3 |

### State Transition Matrix And Covariance

| Quantity | Unit |
|----------|------|
| State transition matrix Φ | position-position and velocity-velocity blocks dimensionless; ∂r/∂v0 in s; ∂v/∂r0 in 1/s |
| Sensitivity Ψ to Cd and Cr | m and m/s per unit of the coefficient |
| State covariance P | m², m²/s, m²/s² |
| Extended covariance, state-parameter and parameter blocks | m, m/s; dimensionless |
| Process noise spectral densities q_R, q_T, q_N | m²/s³ |
| Consider parameter standard deviations (Cd, Cr) | dimensionless |
| Maneuver execution error (Gates): σ_r and σ_a | m/s (σ_a on each axis perpendicular to ΔV) |
| Maneuver execution error (Gates): σ_s | dimensionless |
| Maneuver execution error (Gates): σ_p | rad, on each axis perpendicular to ΔV |

See [Covariance Propagation](reference/covariance-propagation.md).

## Physical Constants

Defined in `IO.Astrodynamics.Constants`:

```csharp
public const double GravitationalConstant = 6.67430e-11;
public const double AU = 149597870700.0;
public const double SpeedOfLight = 299792458.0;
public const double StandardGravity = 9.80665;
public const double Deg2Rad = Math.PI / 180.0;
public const double Rad2Deg = 180.0 / Math.PI;
```

## Reference Standards

- Time: the managed conversions between the scales of `Time` (`TimeScale`: TDB, TT, TAI, UTC, GPS) read no kernel. They use the leap second table of the library (last entry 2017-01-01, a fixed 9 s before 1972), TT = TAI + 32.184 s, GPS = TAI − 19 s and the one-term TDB − TT series 0.001658 sin(g + 0.0167 sin g) s. CSPICE is given the managed TDB as its ephemeris time; see [Conversions Between Scales](reference/time-and-windows.md#conversions-between-scales)
- Ephemerides: JPL DE series
- Frames: IAU, IAG, and IERS conventions
- Gravity: EGM2008 spherical harmonics up to degree and order 70
- Atmosphere: U.S. Standard Atmosphere 1976 and NRLMSISE-00
- TLE propagation: SGP4 and SDP4 compatibility

## Frame Transform Convention

Frame transforms in the managed API use a consistent source-to-destination convention.

- `frame.GetStateOrientationToIcrf(epoch)` returns a rotation `frame -> ICRF`
- `frame.ToFrame(targetFrame, epoch)` returns a rotation `frame -> targetFrame`
- applying the returned quaternion rotates a vector from the source frame into the destination frame

Example:

```csharp
// Inputs: epoch (Time), positionIcrf (Vector3)
var so = Frame.CIRS.GetStateOrientationToIcrf(epoch);
var positionCirs = positionIcrf.Rotate(so.Rotation.Conjugate());  // ICRF -> CIRS
var positionBack = positionCirs.Rotate(so.Rotation);              // CIRS -> ICRF, positionIcrf again
```

`StateOrientation.ReferenceFrame` identifies the source frame of the rotation, not the destination frame.

The angular velocity of a frame transform follows the SPICE convention (`xf2rav_c`): `frame.ToFrame(targetFrame, epoch)`
returns the angular velocity of `targetFrame` relative to `frame`, expressed in `frame`, in rad/s. A state then
transforms as `r' = R r` and `v' = R v - (R ω) × r'`. See [Frames & Orientation](reference/frames.md#angular-velocity).

## Earth-Centered Inertial And Intermediate Frames

!!! note
    These frames are exposed as `Frame.GCRF`, `Frame.CIRS` and `Frame.TIRS`; the ITRS as `new ItrsFrame(eop)`.

- `ICRF`: shared inertial axes used throughout the API, those of the SPICE frame `J2000`, treated as ICRF-aligned (in a CCSDS message `J2000` is EME2000, below)
- `GCRF`: the name of these axes about the Earth; `Frame.GCRF` is `Frame.ICRF`, and an orbit shows the name that goes with its centre
- `CIRS`: celestial intermediate frame, CIO-based, IAU 2006 precession with IAU 2000B nutation; built with Earth
  orientation parameters, IAU 2006/2000A with their celestial pole offsets dX, dY (`new CirsFrame(eop)`, #993)
- `TIRS`: terrestrial intermediate frame adding Earth rotation angle to `CIRS`
- `ITRS`: terrestrial frame adding the polar motion of IERS Bulletin A to `TIRS` (`ItrsFrame`, `IersEarthOrientationParameters`), the IERS conventional rotation of the IERS Conventions (2010): IAU 2006/2000A, dX/dY and the sub-daily terms (#993)

These frames are useful when you need an explicit IAU Earth-orientation chain instead of relying only on SPICE-defined built-in frames.

### ICRF, GCRF And EME2000

SPICE treats its `J2000` frame as aligned with the ICRF, and the DE ephemerides it carries are
ICRF-aligned. `Frame.ICRF` is that frame, and `Frame.GCRF` is the same object under the name these axes have
about the Earth. The ~23 mas IAU 2006 frame bias separates the ICRF from the mean equator and
equinox of J2000 (EME2000), about 0.8 m on a LEO position (6,778 km) and 4.7 m on a GEO position
(42,164 km). The values a CCSDS message gives in EME2000 are turned to `Frame.ICRF` when they are read ([#1098](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1098); before
13.4.0 the bias was ignored), and no public frame of the library is EME2000. The name `J2000` is the ICRF for SPICE and for `new Frame("J2000")`, and
EME2000 in an OPM, an OMM or an OEM, as CCSDS 502.0-B-3 defines it ([#1104](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1104)). A `MAN_REF_FRAME` given to
`ImpulseManeuver.ToOpmManeuverParameters` is written as given over the components of the delta-V, which
stay in the frame of the propagation that executed the impulse; the default label names that frame (#763). See [Frames & Orientation](reference/frames.md#icrf-gcrf-and-eme2000).

### Accuracy Without EOP

The IAU chain takes Earth orientation parameters through `IEarthOrientationParameters`. With the
default `NullEop` (`Frame.TIRS`, `new TirsFrame()`):

| Quantity | Neglected | Effect |
|----------|-----------|--------|
| UT1 - UTC | up to 0.9 s, the IERS limit | up to about 13.5 arcseconds of Earth rotation angle in TIRS, about 420 m for a point fixed on the equator |
| Polar motion | up to about 0.5 arcsecond | up to 17 m on the ground from 2000 to 2026; applied by `ItrsFrame` alone, from its provider (`IersEarthOrientationParameters` reads the IERS values), never by TIRS |

SPICE body-fixed frames, such as `ITRF93` with `earth_latest_high_prec.bpc`, include the EOP and are
not affected. With the IERS values of `IersEarthOrientationParameters`, `ItrsFrame` is SOFA's IERS conventional rotation
(IAU 2006/2000A with dX/dY, #993) to 8.4e-12 rad given the same EOP; with Bulletin A against the EOP of IERS 20 C04 it is
within 7.2 cm (RMS 1.16 cm) from 2010 to 2026, Bulletin A's own UT1 the largest part, and within 9.1 mas (28 cm) of SPICE's `ITRF93`
(finals2000A from 2016-12 to 2026-02); see [The ITRS](reference/frames.md#the-itrs). Before #993 (IAU 2006/2000B, no
dX/dY, no sub-daily terms), 3.6 cm from the conventional rotation with the EOP of 20 C04.

### Measured Agreement With SOFA

`Iau2006SofaSweepTests` compares the chain with SOFA (IAU 2006/2000A, release 2023-10-11) on 300
epochs from 1990 to 2040, generated by `tools/sofa_reference/sofa_ref.c --sweep`. Largest
deviations, measured on 2026-10-04:

| Quantity | Largest deviation | Test tolerance | Origin of the deviation |
|----------|-------------------|----------------|-------------------------|
| CIP X, Y | 3.6e-9 rad (0.73 mas) | 5e-9 rad | IAU 2000B nutation against IAU 2000A |
| CIO locator s, from SOFA's X, Y | 9.3e-23 rad | 1e-11 rad | none: same series and arguments as `iauS06` |
| Earth rotation angle | 1.3e-11 rad | 2e-11 rad | double resolution of the date |
| GCRS to TIRS rotation | 4.2e-9 rad (0.87 mas) | 5e-9 rad | inherits the CIP deviation |

Measured again on 2026-12-05, after the t² term of γ̄ took the sign of SOFA's `iauPfw06`
([#908](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/908)): the same figures to the digits
shown (CIP Y 2.7e-9 rad, 3.5e-9 before; GCRS to TIRS 4.21e-9, 4.23e-9 before; GCRS to ITRS, a test retired by #993, 3.96e-9, 3.98e-9 before).

`Iau2006ModelTests` also checks the nutation against SOFA `iauNut00b` with the P03 adjustments to
1e-13 rad between 1990 and 2050, and the CIO locator against `iauS06` to 1e-11 rad where its
periodic terms peak. `FukushimaWilliamsAnglesTests` checks the Fukushima-Williams precession angles against SOFA
`iauPfw06` bit for bit from 1900 to 2100 (`tools/sofa_reference/pfw06_ref.c`).

The frames built with Earth orientation parameters are the IERS conventional rotation since
[#993](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/993): `Iau2000ANutationTests` checks
the internal IAU 2000A nutation against `iauNut06a` to 2.7e-20 rad and its CIP against `iauXys06a` to 1.4e-16 rad on 400
epochs from 1990 to 2040, and `ItrsFrameTests` the GCRS to CIRS, TIRS and ITRS rotations against SOFA's conventional
rotation (`iauPnm06a`, dX/dY, `iauC2ixys`, `iauPom00`, `iauC2tcio`) with the same EOP, the sub-daily terms of the IERS
routines included on both sides, to 1.1e-14, 8.4e-12 and 8.4e-12 rad, the resolution of the dates
(`tools/sofa_reference/itrs_ref.c`, measured 2026-12-17; before #993, the GCRS to ITRS rotation against SOFA emulating the
IAU 2006/2000B model to the same 8.4e-12 rad).

## NAIF IDs

- Sun: `10`
- Earth: `399`
- Moon: `301`
- Barycenters include `0` for the solar-system barycenter and `3` for the Earth-Moon barycenter

Be explicit about units when consuming external data, especially for OMM, OPM, and TLE-derived values where source conventions may differ from internal SI storage.

## SSA And CDM Units

Internally, the SSA workflow stays in SI units:

- miss distance in meters
- relative position in meters
- relative velocity in meters per second
- covariance in `m²`, `m²/s`, and `m²/s²`
- hard-body radius in meters

When you export a CCSDS CDM, the XML writer converts values to the units required by the schema:

- `X`, `Y`, `Z` state-vector elements use `km`
- `X_DOT`, `Y_DOT`, `Z_DOT` use `km/s`
- `MISS_DISTANCE` and `RELATIVE_POSITION_*` use `m`
- covariance terms use the CCSDS units defined by the CDM schema

That split is intentional: end users work in SI inside the managed API, while interchange files follow CCSDS rules.
