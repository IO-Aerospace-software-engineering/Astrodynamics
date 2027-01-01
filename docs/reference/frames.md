# Frames & Orientation

## Transform Convention

The frame API always returns rotations from the source frame to the destination frame named by the method.

| API | Returned rotation |
|-----|-------------------|
| `frame.GetStateOrientationToIcrf(epoch)` | `frame -> ICRF` |
| `frame.ToFrame(targetFrame, epoch)` | `frame -> targetFrame` |

Apply the returned quaternion to rotate a vector from the source frame into the destination frame. Use the conjugate for the inverse direction.

### Angular Velocity

The angular velocity of a frame transform follows the SPICE convention (`xf2rav_c`), in rad/s:

| API | Returned angular velocity |
|-----|---------------------------|
| `frame.GetStateOrientationToIcrf(epoch)` | ICRF relative to `frame`, expressed in `frame`: about `(0, 0, -7.292e-5)` for an Earth-fixed frame |
| `frame.ToFrame(targetFrame, epoch)` | `targetFrame` relative to `frame`, expressed in `frame` |

With `R` the rotation `frame -> ICRF` and `ω` the angular velocity of `GetStateOrientationToIcrf`, the rotation
evolves as `R(t + dt) = R(t) exp(-[ω×] dt)`. The SPICE frames, TIRS, CIRS and the site frames all follow this
convention, which the tests check on ITRF93, IAU_MOON, MOON_ME and a DSN topocentric frame.
`StateOrientation.AtEpoch` applies its angular velocity in the destination axes, as the angular velocity of the source
relative to the destination, `−R ω`: it extrapolates neither a frame transform nor the attitude of a spacecraft, whose
frame follows the convention above ([Attitude and kernels](spacecraft.md#attitude-and-kernels)).

### States And Covariance

`OrbitalParameters.ToFrame(frame)` converts a whole state. With `R` and `ω` the rotation and angular velocity of
`frame.ToFrame(target, epoch)`, the position becomes `r' = R r` and the velocity `v' = R v - (R ω) × r'`: `R ω`
expresses in the target frame the angular velocity that `ToFrame` gives in the source frame. The second term is zero
between inertial frames and non-zero towards or from a rotating frame (ITRF93, TIRS, a body-fixed frame). The result
matches the states SPICE computes directly in ITRF93 to a few 1e-16 in relative terms.

A covariance carried by the state goes through the Jacobian of this transformation:

```
P' = J P Jᵀ,   J = | R              0 |
                   | -[(R ω)×] R    R |
```

`[(R ω)×]` is the cross-product matrix of `R ω`. The result is symmetrized. Towards an Earth-fixed frame, the
lower-left block makes the velocity covariance depend on the position covariance: 100 m of position uncertainty brings
about 7 mm/s of velocity uncertainty. `Matrix.TransformCovariance(covariance, rotation)` applies `diag(R, R)` only and
is reserved for changes between inertial frames.

## Frame

`Frame` represents a named reference frame.

| Static Properties | Description |
|-------------------|-------------|
| `Frame.ICRF`, `Frame.GCRF` | The axes of the International Celestial Reference Frame (SPICE `J2000`), one object, the pivot of every transform and the default of an orbit ([below](#icrf-gcrf-and-eme2000)); in a CCSDS message `J2000` is another frame ([The two meanings of J2000](#the-two-meanings-of-j2000)) |
| `Frame.ECLIPJ2000` | Ecliptic plane at J2000 |
| `Frame.TEME` | True Equator, Mean Equinox, the frame of SGP4 states: the managed `TemeFrame`, see [TEME](#teme) |
| `Frame.ECLIPB1950` | Ecliptic plane at B1950 |
| `Frame.GALACTIC` | Galactic coordinate system |
| `Frame.B1950` | B1950 equatorial frame |
| `Frame.FK4` | FK4 frame |
| `Frame.ITRF93` | The Earth's precise body-fixed frame (SPICE `ITRF93`, oriented by `earth_latest_high_prec.bpc`), the frame of the Earth with `earth_assoc_itrf93.tf`; equal to `new Frame("ITRF93")` (11.0.0) |

The static SPICE frames (`Frame.ICRF`, `Frame.ECLIPJ2000`, `Frame.ECLIPB1950`, `Frame.GALACTIC`,
`Frame.B1950`, `Frame.FK4`, `Frame.ITRF93`) read the data provider of the process, `Configuration.Instance.DataProvider`,
at each transform, whereas a frame built by name reads the provider set at its construction (structuring choice 1 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), decided by S. Guillet,
2026-11-19; before 11.0.0 the static frames read the provider set when the type `Frame` was first used, for the life of
the process). The rules of every object are one table: [SPICE API](spice-api.md#which-provider-an-object-reads).

### Names SPICE does not know

A frame is checked by name at each transform, not at `new Frame(name)`, since a frame kernel loaded afterwards defines
it. A name the loaded kernels do not define throws `ArgumentException` on every path that hands it to SPICE:
`SpiceApi.TransformFrame` (naming `fromFrame` or `toFrame`, also when the other end is TEME, CIRS, TIRS, an `ItrsFrame` or a
site frame only the library holds), `ToFrame` of a frame or of a state, either way (naming `targetFrame` or `frame` for the target,
no parameter for the frame of the instance or of the state, which is no argument of the call, nor for
`GetStateOrientationToIcrf` and `ToEquatorial`; `SpiceDataProvider.FrameTransformationToIcrf` names `source`), the ephemeris
reads (`GetEphemeris`, `SpiceApi.ReadEphemeris`, at an epoch or over a window, naming `frame`), `SpiceApi.ReadOrientation`
(`referenceFrame`) and the window searches of CSPICE: `FindWindowsOnCoordinateConstraint` (`frame`),
`FindWindowsOnIlluminationConstraint` (`fixedFrame`), `FindWindowsOnOccultationConstraint` (`frontFrame`, `targetFrame`,
for an ellipsoid) and `FindWindowsInFieldOfViewConstraint` (`targetFrame`, for an ellipsoid; a point target reads no
frame), and so the searches on an observer that reach them: `FindCoordinateWindows` (`frame`), and
`FindOccultationWindows` and `Instrument.FindFieldOfViewWindows` (`options`, for the frames of their options; lot
L6 of #668). The library asks SPICE (`namfrm_c`) after the failed call; the message names the frame, and the
`InvalidOperationException` of the call, with SPICE's message (`SPICE(UNKNOWNFRAME)`'s "was not recognized as a known
reference frame" for a transform), is its inner exception (R25 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), decided by S. Guillet,
2026-11-19; before 11.0.0 that `InvalidOperationException` alone, the type of a coverage gap). A `MemoryDataProvider`
throws `ArgumentException` for a frame it neither holds nor defines. A known frame SPICE cannot orient at the epoch (the
Earth's binary PCK does not cover it, `SPICE(FRAMEDATANOTFOUND)`) still throws `InvalidOperationException`, which the
orientation cache of a propagation reads as an orientation unavailable there. The names `ICRF` and `EME2000` are not
SPICE's: they stay other names (see [Equality](#equality)), and their message points to `Frame.ICRF`.

### Constructors

| Constructor | Description |
|-------------|-------------|
| `Frame(string name)` | Create frame by name (e.g., "IAU_EARTH", "ITRF93") |

### Methods

| Method | Description |
|--------|-------------|
| `GetStateOrientationToIcrf(Time epoch)` | Get orientation relative to ICRF |
| `ToFrame(Frame targetFrame, Time epoch)` | Get transformation to another frame |

A frame keeps no orientation per epoch ([#541](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/541),
decided by S. Guillet, 2026-11-17): a frame keeps the orientation of its last epoch only, read from the data provider (a
SPICE frame, or one of a `MemoryDataProvider`) or computed by the library (`CirsFrame`, `TirsFrame`, `TemeFrame`, the
frame of a site from coordinates; `GcrfFrame` keeps none), and reads again after a `LoadKernels`, `UnloadKernels` or
`ClearKernels`. Before 11.0.0 each
orientation read was kept for the life of the frame (16.5 MB after 100 000 reads of ITRF93, the static frames living for
the whole process). The attitudes added by hand to a spacecraft, `AddStateOrientationToIcrf` and `ClearStateOrientations`, belong to
`SpacecraftFrame` ([Spacecraft](spacecraft.md#attitude-and-kernels)); before 11.0.0 they were virtual members of `Frame`,
with `GetStateOrientationsToIcrf` and `GetLatestStateOrientationToIcrf`, removed in 12.0.0 (#955, C9).

### Equality

A frame is its name, compared ignoring case as SPICE compares frame names (`namfrm_c`), whatever the instance or its
type: `==`, `!=`, `Equals(Frame)`, `Equals(object)` and `GetHashCode` are one relation, so the operators, `HashSet`,
`Dictionary` and `Assert.Equal` agree
([#562](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/562)). `new Frame("TEME")` equals
`Frame.TEME`, `new Frame("CIRS")` and
`new Frame("TIRS")` equal `Frame.CIRS` and `Frame.TIRS`, and `new Frame("ICRF")`, `new Frame("GCRF")` and `new Frame("J2000")`, in any case, equal `Frame.ICRF`; a frame built
by name (a CCSDS file, the CLI) takes the identity shortcut of `ToFrame` and passes the inertial-frame check of a
propagation as the static frame does. The name does not carry the Earth orientation parameters of a `TirsFrame` or a
`TemeFrame` built with a provider: it equals `Frame.TIRS` or `Frame.TEME`, so `ToFrame` between them is the identity.
Nor does it carry the definition of a `SiteFrame` or a `SpacecraftFrame`: each equals any frame of its name, a kernel
frame included, whatever its axes. A site built from coordinates and named DSS-13 has the frame `DSS-13_TOPO`, the name
of the kernel frame of the real station (`earth_topo_201023.tf`): if its coordinates differ, `new
Frame("DSS-13_TOPO").ToFrame(site.Frame, t)` is the identity, not the rotation between the two topocentric frames. Give a
site from coordinates or a spacecraft a name no loaded kernel uses for another frame. A site from the kernels has the
kernel frame of its id (1000000 + NaifId) when a loaded kernel defines it, whatever its name, so the identity is then
exact ([Sites](sites.md#reads-in-the-sites-frame), #690); when none does, the frame of its J2000 coordinates, in which an
ephemeris is read in J2000 and rotated, as in the frame of a site from coordinates.
`Id` takes no part.
The routing follows the name too: a frame named TEME, CIRS or TIRS, in any case, is routed to the managed
rotation of `Frame.TEME`, `Frame.CIRS` or `Frame.TIRS` (see [TEME](#teme)) by both data providers, the ephemeris reads and
`SpiceApi.TransformFrame`, so `new Frame("CIRS").ToFrame(Frame.ICRF, t)` is `Frame.CIRS.ToFrame(Frame.ICRF, t)` bit for
bit ([#656](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/656), decided by S. Guillet,
2026-11-17; before, a frame built by the names CIRS and TIRS was handed to SPICE, which does not know them, and threw).
An instance of `TirsFrame` or `TemeFrame` built with a provider keeps its own Earth orientation parameters; a frame built
by name takes those of the static frame (UT1 = UTC). A `MemoryDataProvider` therefore never reads orientations stored
under those names.

## StateOrientation

`StateOrientation` packages a rotation, angular velocity, epoch, and source frame.

| Member | Description |
|--------|-------------|
| `Rotation` | Quaternion from `ReferenceFrame` to destination |
| `AngularVelocity` | Angular velocity of the transform; for a frame transform, see [Angular Velocity](#angular-velocity) |
| `ReferenceFrame` | Source frame of the transform |
| `AtEpoch(Time)` | Propagate an attitude using constant angular velocity, applied in the destination axes; not for frame transforms |
| `RelativeTo(Frame)` | Re-express in another destination frame |

## Earth Orientation Frames

!!! note
    These frames are exposed as `Frame.GCRF`, `Frame.CIRS` and `Frame.TIRS`, alongside
    `Frame.ICRF` and the other predefined frames; the ITRS is built from Earth orientation parameters,
    `new ItrsFrame(eop)` (11.2.0).

| Frame | Description |
|-------|-------------|
| `Frame.GCRF` | `Frame.ICRF`, by the name of its axes about the Earth: the celestial end of the chain |
| `Frame.CIRS` | Celestial intermediate reference system using CIO-based precession-nutation (IAU 2006/2000B); `new CirsFrame(eop)` takes IAU 2006/2000A with the celestial pole offsets of its parameters |
| `Frame.TIRS` | Terrestrial intermediate reference system adding Earth rotation angle (IAU 2006/2000B, UT1 = UTC); `new TirsFrame(eop)` takes UT1, IAU 2006/2000A and the offsets of its parameters |
| `ItrsFrame` | International terrestrial reference system: TIRS turned by the polar motion of its Earth orientation parameters (see [The ITRS](#the-itrs)) |

`Frame.TIRS` uses `NullEop`, which returns zero for UT1-UTC and polar motion. Construct
`new TirsFrame(eop)` with an `IEarthOrientationParameters`, such as the IERS file `IersEarthOrientationParameters`
reads, when you need real Earth orientation data. Without it, TIRS is off by the actual UT1-UTC, which stays within
0.9 s: up to about 13.5 arcseconds of Earth rotation angle, about 420 m for a point fixed on the equator (314 m at most
from 2000 to 2026). TIRS applies no polar motion, whatever its provider: with the real UT1 it is up to 17 m from the
ITRS on the ground; `ItrsFrame` adds the pole. See
[Accuracy Without EOP](../standards-and-units.md#accuracy-without-eop).

**The model follows the data** ([#993](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/993)).
A frame of the chain built with Earth orientation parameters other than `NullEop` (`new CirsFrame(eop)`,
`new TirsFrame(eop)`, `new ItrsFrame(eop)`) is the IERS conventional rotation of the IERS Conventions (2010), chapter 5:
the precession-nutation of IAU 2006/2000A (the 1365 terms of IAU 2000A nutation with the P03 adjustments, the route of
SOFA's `iauC2t06a`), the celestial pole offsets dX, dY of the parameters added to the CIP X, Y (`GetDX`, `GetDY`; s from
the model's X, Y). Without them (`Frame.CIRS`, `Frame.TIRS`, the parameterless constructors, `NullEop`), the IAU 2006/2000B
chain as before, bit for bit, since UT1 = UTC alone is 314 m off and the IAU 2000A nutation, up to 29.8 mm from 2000B, buys
nothing there. `TemeFrame` keeps IAU 2006/2000B whatever its provider: TEME is defined by GMST82 and its PEF, and SGP4's
own error is kilometres (with the IERS reader, the sub-daily terms of UT1, which cancel between GMST82 and the ERA, move
it by at most 8.5e-14 rad). A provider of the application's own (a constant UT1, a wrapper) takes the IAU 2000A route with
the offsets it returns: `GetDX` and `GetDY` are 0 by default, so a wrapper forwards them. A frame is its name (#562):
`Frame.CIRS` and `new CirsFrame(eop)`, up to 3 to 4 cm apart on the ground, are equal, `ToFrame` between them is the
identity, `Frame.CIRS` → `new TirsFrame(eop)` is no longer R3(ERA) alone, and `new TemeFrame(eop)` →
`new TirsFrame(eop)` no longer R3(GMST82) alone: keep one instance per provider. The IAU 2000A pole is interpolated from nodes 3 h apart (#1018), so an orientation costs
about the IAU 2000B one (see [The cost of an orientation](#the-cost-of-an-orientation)).

Inside a UTC leap second (23:59:60.f, which no UTC label holds), UT1 is that of IAU SOFA `iauUtcut1`: the UTC of the
instant, the label of the second before plus one second, plus UT1 − UTC read at that label, the day of the leap second
([#830](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/830); before, UT1 was the label of the
second before: with a provider of the real UT1 − UTC, one second of Earth rotation early, 465 m at the equator). With a
provider whose UT1 − UTC gains the leap second's second (the value of the day of the leap second returned for its
23:59:59.f label, see `IEarthOrientationParameters.GetDeltaUT1`), UT1 and the frame are continuous through it. With
`NullEop` (UT1 = UTC) the model has a one-second step either way: it is now at the end of the leap second, as SOFA's with
a UT1 − UTC of zero, where it was at its start, no nearer the real UT1. `TemeFrame` takes UT1 the same way (its
rotation, ERA − GMST82, moves only at the precession rate with UT1). Reference: `tools/sofa_reference/leap_ut1_ref.c`.

The angular velocity of TIRS is `(0, 0, -Ω)` in TIRS axes, with `Ω = 2π × 1.00273781191135448 / 86400` rad/s, the
rate of the Earth rotation angle used by IAU SOFA `iauPvtob`. As there, the motion of the CIP itself
(precession-nutation, a few 1e-12 rad/s) is left out: about 1e-7 of the velocity of an Earth-fixed point. CIRS, which
only follows the CIP, takes its angular velocity from a central difference of its rotation.

### The ITRS

`ItrsFrame` is the end of the IAU CIO-based chain, `GCRF → CIRS → TIRS → ITRS`, SOFA's `iauC2tcio`
([#340](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/340)):

```
[ITRS] = rpom · R3(ERA) · Q · [GCRS]
```

with `rpom = Iau2006Model.PolarMotionMatrix(x_p, y_p, s')`, SOFA's `iauPom00`, which maps TIRS to ITRS, `s'` the TIO
locator `Iau2006Model.TioLocator` (−47 µas per century), and UT1, `x_p`, `y_p` read from its Earth orientation
parameters at the UTC of the epoch. Its angular velocity is `rpom · (0, 0, −Ω)`, the rate of TIRS in ITRS axes; the
rate of the pole itself, about 1e-13 rad/s, is left out, as the CIP's is for TIRS.

| Members | Description |
|---------|-------------|
| `ItrsFrame(IEarthOrientationParameters eop)` | The ITRS of the parameters, the IERS conventional rotation; `ArgumentNullException` for none (`NullEop.Instance`, given explicitly, makes it the IAU 2006/2000B TIRS turned by `s'` alone) |
| `CirsFrame(IEarthOrientationParameters eop)` | The CIRS of IAU 2006/2000A with the parameters' dX, dY (#993); null or `NullEop` the IAU 2006/2000B CIRS |
| `IersEarthOrientationParameters.Load`, `Parse`, `TryLoad`, `TryParse` | Read an IERS `finals2000A` file (`finals2000A.all`, `.data`, `.daily`), blank rows before the first day skipped (`TryLoad` false for a missing file or a bad format, as `Tle.TryLoad`); a malformed line, a gap, a row with values after the end of the series, a jump of UT1 − TAI above 0.5 s or fewer than 4 days throw `FormatException` naming the line, and so do a row with dX and not dY or the reverse, offsets after a day of the series without them, fewer than 4 days of offsets and an offset above 20 mas, which marks a `finals.all` file (#993) |
| `IersEarthOrientationParameters.Coverage` | The days of the pole and UT1 in UTC, closed: an epoch outside throws `InvalidOperationException` |
| `IersEarthOrientationParameters.PredictionStart` | The first day of Bulletin A's predictions of the pole or UT1 (flag P), null when none |
| `IersEarthOrientationParameters.GetDeltaUT1`, `GetXp`, `GetYp` | UT1 − UTC (s) and the pole (rad) at an epoch of any scale, interpolated, the sub-daily terms added |
| `IersEarthOrientationParameters.GetDX`, `GetDY` | The celestial pole offsets (rad) at an epoch of any scale, interpolated, the first value held before their days and the last after them; 0 for a file without them (#993) |
| `IEarthOrientationParameters.GetDX`, `GetDY` | The offsets of a provider, 0 by default (#993) |

**The data.** `IersEarthOrientationParameters` reads the polar motion, UT1 − UTC and the celestial pole offsets dX, dY
of IERS Bulletin A from the `finals2000A` files of the IERS Rapid Service/Prediction Centre at USNO
(`https://maia.usno.navy.mil/ser7/`), a work of the U.S. government in the public domain (confirmed by S. Guillet,
2026-12-04): daily values since 1973 and a year of predictions. The application downloads the file and refreshes it, as
it does the SPICE kernels: no file is embedded and the library reads no network (decided by S. Guillet, 2026-12-17).
Between the daily values, `x_p`, `y_p`, UT1 − TAI, dX and dY are interpolated by the 4-point Lagrange window of the IERS
program `interp.f` (shifted inward in the first and last interval), the leap seconds of the library's table removed at
each node. Rows without values before the first day are skipped. An epoch outside the file throws, so a light-time
corrected read at the start of the coverage can fall just before it.

- **The offsets** (#993) are those of Bulletin A, columns 98–106 and 117–125, read as given, relative to IAU 2006/2000A
  as those of IERS 20 C04: the readme of the file labels them "wrt IAU2000A Nutation", but they match C04's without
  conversion, and converting them from IAU 2000A doubles their gap to C04 (218 against 97 µas RMS from 2023; the reference
  confirmed by S. Guillet, 2026-12-18). They end 90 days after the last observed day, the pole and UT1 a year after: past their
  last day the last value is held (about 5 mm RMS at a year, against 12 mm for zero), so `Coverage` stays that of the
  pole and UT1. The Bulletin B columns are not read: before 2023 they are further from 20 C04 than Bulletin A, and
  their offsets before 1984 are of another reference, up to 18.6 mas off (design of #993, decided by S. Guillet,
  2026-12-17).
- **A `finals.all` file is not read** (#993): its same columns hold the IAU 1980 nutation corrections dψ, dε, up to
  125 mas (113 mas, 3.5 m, in January 2025), which no `finals2000A` file approaches (8.7 mas at most since 1973); an
  offset above 20 mas throws `FormatException`.
- **The sub-daily terms** (#993) are added after the interpolation, as `interp.f` adds them, since the IERS series leave
  them out (IERS Conventions 2010, Eq. 5.11, §5.5.1.1, §5.5.3.1): the diurnal and semi-diurnal ocean tides of `x_p`,
  `y_p` and UT1 (Tables 8.2a, 8.2b, 8.3a and 8.3b, the 71 terms of `interp.f`'s `PMUT1_OCEANS`), the diurnal libration of
  the pole (Table 5.1a, `PM_GRAVI`) and the libration of UT1 (Table 5.1b, the Conventions' `UTLIBR`), all at the UTC MJD
  of the interpolation, as `interp.f`: up to 0.95 mas in the pole and 90 µs in UT1, 4.8 cm on the ground (RMS 1.7 cm),
  within 1.8e-12 µas and 1.4e-13 µs of the IERS routines compiled with gfortran (`tools/subdaily_eop_reference`). Their
  coefficients are those of the IERS routines; their use, carried as numbers in code, confirmed by S. Guillet,
  2026-12-17. The getters return the values to apply, so a provider of the application's own returns them with its
  sub-daily terms, or the rotation goes without them.

**Accuracy**, on the ground at the equatorial radius (`tools/eop_reference`, `tools/sofa_reference/itrs_ref.c` and
`ItrsFrameTests`, measured 2026-12-16 and 2026-12-17):

| Against | EOP, span | Largest |
|---------|-----------|---------|
| SOFA's IERS conventional rotation (the route of `iauC2t06a`, IAU 2006/2000A, dX/dY), the same EOP, sub-daily terms included on both sides | finals2000A, 2016-12 to 2017-01 and 2025-01 to 2027-12 | 8.4e-12 rad, 0.05 mm (the resolution of the dates); CIRS 1.1e-14 rad |
| SOFA's IERS conventional rotation with the EOP of IERS 20 C04, no sub-daily terms on either side | finals2000A's Bulletin A, 2010 to 2026 | 2.31 mas, 7.2 cm (RMS 1.16 cm), Bulletin A's own UT1 against C04 (2023 to 2026: 1.34 mas, 4.2 cm, RMS 1.23 cm; 1.64 and 1.81 cm RMS before #993) |
| SPICE `ITRF93` of `earth_latest_high_prec.bpc` (IAU 1976/1980 theory, JPL's EOP) | finals2000A, 2016-12 to 2026-02 | 8.9 mas, 27.5 cm every 1.31 days with the file of 2026-12-16 (RMS 21 cm; 8.7 mas, 26.8 cm before #993), 9.1 mas, 0.28 m every 31.3 h of 2025-01 to 2026-02 with the frozen excerpt of the tests |
| Bulletin A's past values against IERS 20 C04 | 2000 to 2026 | 7.8 cm |
| Bulletin A's predictions, the 1σ of its own formulas (Bulletin A of 2026-12-03, confirmed by S. Guillet, 2026-12-05) | | about 1.5 m at 30 days, 3.4 m at 90 days, 10 m at a year |
| `new TirsFrame(eop)`, real UT1 and no polar motion | IERS 20 C04, 2000 to 2026 | 17 m |
| `Frame.TIRS`, UT1 = UTC | 2000 to 2026 | 314 m |

Before #993 the frame was the IAU 2006/2000B model without dX/dY and without the sub-daily terms: within 1.16 mas
(3.6 cm) of the IERS conventional rotation with the EOP of IERS 20 C04 (2000 to 2026), and 8.4e-12 rad of SOFA emulating
that model.

**Routing by type.** An `ItrsFrame` is routed by its type, as a `TirsFrame` built with a provider, by both data
providers, the ephemeris reads, the managed coordinate searches and `SpiceApi.TransformFrame`, which composes it through
ICRF. Unlike TEME, CIRS and TIRS (#656), a frame built by the name `ITRS` is not routed to it, since a name carries no
Earth orientation parameters: SPICE does not know it and the call throws `ArgumentException`. Two `ItrsFrame` instances
are equal by their name (#562) whatever their parameters, so `ToFrame` between them is the identity. A
`MemoryDataProvider` refuses orientations stored under the name ITRS (`AddStateOrientationToIcrf`, `ArgumentException`),
which an `ItrsFrame` would never read. The CCSDS messages write a state in an `ItrsFrame` under an ITRF name and read
the ITRF names as the Earth's frame of the process (see [The body-fixed frame of the Earth](#the-body-fixed-frame-of-the-earth)).

### The body-fixed frame of the Earth

The Earth's body-fixed frame, `CelestialBody.Frame` of NAIF id 399, is SPICE's `ITRF93` by default: the frame the
kernels give the body (`earth_assoc_itrf93.tf`, `earth_latest_high_prec.bpc`, IAU 1976/1980 theory, JPL's EOP). With
Earth orientation parameters set for the process, it is the ITRS of those parameters
([#994](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/994), design PR #1007, decided by
S. Guillet, 2026-12-17):

| Member | Description |
|--------|-------------|
| `Configuration.SetEarthOrientationParameters(eop)` | Makes the frame of every Earth the one `ItrsFrame` of `eop`; null clears the setting (SPICE's `ITRF93` again); `NullEop.Instance` throws `ArgumentException`, since it is not an ITRS |
| `Configuration.EarthOrientationParameters` | The parameters set, null by default |

- **Every Earth, at each access.** `CelestialBody.Frame` of 399 reads the setting at each access, whatever the data
  provider: a body built before the call, the static `PlanetsAndMoons.EarthBody`, the Earth of a TLE and of its SGP4
  states, the observers the library keeps for its ephemeris reads and the CCSDS centres alike, so the process has one
  Earth frame at any time. The other bodies keep their frames. Set the parameters once at start-up: a propagation keeps
  the setting of the build of its propagator, for its run and every later read of its solution (its orientation cache
  holds it), and a state labelled `ITRS` under some parameters is equal by name to the ITRS
  of others (#562), so changing the setting does not convert it.
- **What follows it.** Every Earth-fixed path: the geopotential and the drag of a propagation about the Earth (and of a
  listed Earth in SSB mode), the planetocentric and planetodetic coordinates, the sub-observer points, a site built from
  coordinates (its position, its topocentric frame and its illumination searches), the coordinate searches in the Earth's
  frame, and the occultation and field-of-view searches on the Earth's ellipsoid, which take the library's search for a
  frame SPICE does not hold (see [Occultations](occultations.md)).
- **What does not.** `Frame.ITRF93` stays SPICE's `ITRF93`, the frame of the kernels, not "the Earth's frame":
  `Frame.ITRF93 != earth.Frame` with the setting. A site from the kernels (DSS-13 and the DSN stations) keeps its kernel
  frames, defined relative to `ITRF93`, on every path, up to 27 cm from the same point in the ITRS (see
  [Sites](sites.md)). The site kernels the library writes name `ITRF93`, the frame SPICE knows, with the ITRS numbers, up
  to 27 cm off when SPICE reads them.
- **Outside the parameters** an Earth-fixed computation throws `InvalidOperationException`, as the binary PCK does
  outside its coverage, with no fallback to `ITRF93`: a propagation throws only where it reads the Earth's orientation (a
  point mass without drag reads none), and a site built from coordinates reads none when it is built. The file must cover
  the epochs at which the Earth's orientation is used.
- **Without the setting** every result is the same as before, bit for bit.

Measured in CI run 50167390545 (2026-12-17, Release, Linux x64, Windows x64 and macOS arm64, the pole interpolated from
the nodes of #1018; `EarthOrientationSettingTests` and `EarthOrientationSearchTests` log them): a grid of the Earth's
orientation for a day (1441 points every 60 s, which a propagation reads once, one evaluation of the chain a point) in
2.0 to 2.9 µs a point for the ITRS (IAU 2006/2000A, the celestial pole offsets and the sub-daily terms) against 2.1 to
2.6 µs for SPICE's batched read (10.2 to 13.7 µs before #1018, run 50162679826); a LEO day with EGM2008 10×10 and
NRLMSISE-00 builds its propagator in 7.4 to 10.2 ms against 7.7 to 9.9 ms with `ITRF93` (24.0 to 26.5 ms before the
nodes of #1018), runs in the same time and the same steps, and moves by 2.3 cm (70×70) to 5.2 cm (10×10) over the day (Linux)
and 0.8 to 6.4 mm over 3 h (both integrators, about the Earth and in SSB mode); a grid read for a managed frame takes no
SPICE lock. The library's occultation and field-of-view searches, which the Earth's ellipsoid takes in the ITRS, cost
0.5 to 1.9 times `gfoclt` and 0.9 to 1.7 times `gftfov`, the geodetic coordinate searches 0.5 to 0.6 times `gfposc`
(over runs 50167390545 and 50277858825 on the three platforms, the partial occultation the dearest), their windows within 1.4 µs (7.4e-5 s for a geodetic latitude, the 27 cm between the frames). The
27 cm between the ITRS and `ITRF93` hold where `earth_latest_high_prec.bpc` carries observed EOP (to 2026-02-12 for the
committed file); past them its predictions drift, 0.68 m on 2026-03-01 and 3.9 m on 2026-03-31.


### ICRF, GCRF And EME2000

ICRF and GCRF are two names of the same axes: GCRF about the centre of the Earth, ICRF about any other origin, with no
rotation between the two. So the library has one object for them (14.0.0, [#1105](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1105)): `Frame.GCRF` is `Frame.ICRF`, and
`new Frame("ICRF")`, `new Frame("GCRF")` and `new Frame("J2000")`, in any case, are equal to it. Its `Name` is `ICRF`. A frame has no
centre, an orbit has one: the text of an orbit, the messages of the exceptions, the command line and the CCSDS messages give the
name that goes with the centre of the positions, `GCRF` about the Earth and `ICRF` about another centre.

These axes are the default of an orbit: `new StateVector(position, velocity, observer, epoch)`, `new KeplerianElements(…, observer,
epoch)`, `KeplerianElements.FromTrueAnomaly`, `KeplerianElements.Parabolic` and `new EquinoctialElements(…, observer, epoch)` take a frame only for
other axes. A frame given as null is still refused, and mean elements always say their frame.

SPICE names these axes `J2000`, treats them as aligned with the ICRF, and the DE planetary ephemerides it carries are ICRF-aligned;
the library follows the same convention, and uses that name only for what it hands to SPICE and for the kernels it writes. The IAU 2006 frame bias belongs to the precession-nutation matrix that leads from GCRF to
CIRS.

The inertial axes of the motion about a body, and their name there, are in its
[reference system](celestial-bodies.md#the-reference-system-of-a-body): `body.ReferenceSystem.InertialFrame` and
`InertialFrameName`. `body.Frame` is the frame attached to the body.

**The name in the messages.** In an [OPM](opm.md) and an [OEM](oem.md) the name follows the centre of the positions (decided by
S. Guillet, 2026-12-27): `GCRF` about the Earth, `ICRF` about any other centre, the barycentre of the Earth and the Moon
included. A message has one name, in `REF_FRAME` and in each
`MAN_REF_FRAME`. The values are the same under both names, and both are read as `Frame.ICRF`. Before 13.5.0 the name was `ICRF`
for a state in `Frame.ICRF`, whatever its centre. The `ReferenceFrame` of `OpmExportOptions` and of `OemExportOptions` asks for
`ICRF` about the Earth, for a tool that does not know `GCRF`; `GCRF` about another body is refused. A [CDM](cdm.md) says `GCRF`
about every centre: its standard has no `ICRF`.

The orientation of ICRF to itself (`Frame.ICRF`) is the identity, (1, 0, 0, 0) with a
zero angular velocity, given without asking the data provider, exactly what SPICE's `sxform_c` from J2000 to J2000
gives ([#971](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/971), decided by S. Guillet,
2026-12-14): before 12.1.0 `GetStateOrientationToIcrf` read it through SPICE at every epoch, 2.4 µs of every `ToFrame`
with ICRF at one end, and a custom provider that answered ICRF otherwise is no longer asked, as for the rotation the
forces read.

The mean equator and equinox of J2000 (EME2000, the dynamical frame) is a different frame: the
~23 mas frame bias separates it from the ICRF, about 0.8 m on a LEO position (6,778 km) and 4.7 m on
a GEO position (42,164 km). The library gives no state in it and has no public frame of that name.
The values a CCSDS message gives in `EME2000`, whether OPM, OMM, CDM or OEM, or in `J2000`, the same frame in an OPM, an OMM or an OEM, are turned to `Frame.ICRF` by the
IAU 2006 bias when they are read, the state, its covariance, the mean elements and the delta-V alike
([#1098](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1098), decided by S. Guillet, 2026-12-26). Before 13.4.0 they were read in `Frame.ICRF` as given, 0.3 m
off for a LEO state and 4.5 m for a GEO one of the tests, against SOFA (`tools/sofa_reference/eme2000_ref.c`) and
another independent reference tool, which agree within 0.05 mm. An
[OEM](oem.md) is written in `EME2000` when its options ask for it, its values turned by the same bias. No
other writer chooses the name: a caller that writes it over ICRF components, such as the `referenceFrame` of
`ImpulseManeuver.ToOpmManeuverParameters`, states a frame 23 mas away from them.

#### The two meanings of J2000

The name `J2000` does not mean the same frame for SPICE and in a CCSDS message:

| Where | `J2000` is |
|-------|------------|
| SPICE and the kernels, `new Frame("J2000")`, a frame named to the command line | The ICRF, `Frame.ICRF` |
| In an OPM, an OMM or an OEM: `REF_FRAME`, `COV_REF_FRAME`, `MAN_REF_FRAME` | EME2000, 23 mas from the ICRF |

CCSDS 502.0-B-3 defines the name in its annex D (informative): "J2000: Earth Mean Equator and Equinox of J2000 (Julian Date
2000)", the meaning its section 3.2.3.3 gives to `EME2000`. So the values of a message in `J2000` are turned to `Frame.ICRF`
as those in `EME2000`, bit for bit ([#1104](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1104), decided by S. Guillet, 2026-12-27). Another independent reference tool reads both names as EME2000 too, and gives the
same positions within 0.04 mm. Before 13.5.0 the library did not turn the values of a message in `J2000`: they were 0.3 m off for a
LEO state and 4.5 m for a GEO one of the tests.

`Metadata.ReferenceFrame` keeps the text `J2000`, which the writer writes back. The validators give a warning for a `REF_FRAME` in
`J2000`, which is not in the set of names of section 3.2.3.3, and say nothing of the name in a `COV_REF_FRAME` or a `MAN_REF_FRAME`: the message is
valid.

- **An OPM written by this library before 11.0.0** has the name `J2000` and values in the ICRF
  ([#339](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/339)). It is now read as EME2000, so its state moves by up to
  0.8 m in LEO and 4.7 m in GEO, and the delta-V of its maneuvers turns by 23 mas. Replace `J2000` by `GCRF` about the Earth, or by
  `ICRF` about another centre, in its `REF_FRAME` and in each `MAN_REF_FRAME`.
- **Do not give `Frame.Name` as the frame of a message.** About the Earth it is not the usual name of these axes, `GCRF`. Give the name, or let
  `Opm.CreateFromStateVector`, `Spacecraft.ToOpm` and `Spacecraft.ToOem` choose the name.

Before 14.0.0 `Frame.GCRF` was an object of its own, `GcrfFrame`, named `GCRF` whatever the centre, and `Frame.ICRF` was named `J2000`; the
numbers were already the same (#543). `Frame.CIRS` and `Frame.TIRS` are not SPICE frames,
and they rotate: an ephemeris read in `Frame.CIRS` or `Frame.TIRS` (an instance of `CirsFrame` or `TirsFrame`, or a frame of those names, #656) is read in
J2000 and rotated by the frame at the epoch of the read, the numbers `ToFrame` gives on the state read in ICRF (#558); a
light-time corrected read at the epoch of the frame's centre seen from the observer, as `spkezr` rotates a non-inertial
frame (#739, [Light time](celestial-bodies.md)). So
are the frames only the library holds, the `SiteFrame` of a site built from coordinates and the `SpacecraftFrame` of a
managed spacecraft with an attitude, propagated or given attitudes by hand (#682; before 11.0.0 a read in them reached SPICE by name and threw
SPICE(UNKNOWNFRAME)), whatever a loaded kernel defines under their names, and the `SiteFrame` of a site from the kernels
whose frame id (1000000 + NaifId) no loaded kernel defines, the frame of its J2000 coordinates (third review of #690;
before, a read in it threw SPICE(UNKNOWNFRAME)), decided at each read. The frame of a managed spacecraft whose record
is empty (never propagated, no orientation added, built from a TLE or propagated by `TlePropagator`) holds no attitude in
the library: a read in it still reaches SPICE by name, which reads the frame kernel and the CK of that id when they are
loaded (those the library wrote for an earlier object of the id) and throws SPICE(UNKNOWNFRAME) otherwise. A coordinate
search on an observer (`FindCoordinateWindows`, `Site.FindHorizontalWindows`) in a frame whose reads are the library's is the library's, also when a kernel
spacecraft takes part, so that it agrees with the reads; `SpiceApi.FindWindowsOnCoordinateConstraint`, which hands the
frame to CSPICE by name, throws `ArgumentException` for TEME, CIRS, TIRS and the frame of a site or a spacecraft that no
loaded kernel defines under its name (third review of #690; before, no window), and for any other name SPICE does not
know, with SPICE's error as inner exception (R25 of #668; in the fourth round of #668, before 11.0.0, the
`InvalidOperationException` of that error; before, no window).
`SpiceApi.TransformFrame` composes through ICRF a TEME end and the `SiteFrame` of a site only the library holds (from
coordinates, or from the kernels with no frame kernel of its id loaded), decided at each call (fourth round of #668;
before, a site's frame threw), and so a CIRS or TIRS end, by instance or by name (#656; before, it threw); the frame of a spacecraft is SPICE's by name,
which reads the frame kernel and the CK written for it.

The cost of a window read in such a frame, against the same read in ICRF (`ManagedFrameReadBenchmarks`, #761:
`SpiceApi.ReadEphemeris` over 1000 epochs one minute apart, BenchmarkDotNet default job, Linux x64 container,
2026-12-03). SPICE reads the 1000 states in one call; in TIRS each is then rotated by the library's IAU 2006/2000B
chain, and with a light-time correction, when the observer is not the centre of the frame, at the epoch of that centre
seen from the observer, which reads the observer and the centre from the solar system barycentre and iterates the
centre's light time, three single-epoch SPICE reads per epoch:

| Read of 1000 epochs | ICRF | TIRS |
|---------------------|------|------|
| The Moon from the Earth, `None` | 2.0 ms | 9.2 ms |
| The Moon from the Earth, `LT` (the observer is the centre of TIRS: rotated at the epoch) | 3.6 ms | 9.9 ms |
| The Earth from the Moon, `None` | 2.0 ms | 8.7 ms |
| The Earth from the Moon, `LT` (rotated at the epoch of the Earth seen from the Moon) | 3.8 ms | 21.1 ms |

The rotation by the IAU chain, about 7 µs per epoch, is most of the cost of TIRS; the reads at the centre's epoch add
about 11 µs per epoch.

### The cost of an orientation

One orientation of a frame of the IAU chain at an epoch it has not read before (`FrameOrientationBenchmarks`, 1000 epochs
one minute apart, BenchmarkDotNet default job with `DOTNET_TC_CallCountingDelayMs=0`, Linux x64 container, Intel Xeon
2.3 GHz, .NET 10.0.16, 2026-12-17, commit of #1019; the IERS parameters of the frozen excerpt of the tests), beside
SPICE's `ITRF93` (`sxform_c` of the binary PCK):

| Frame | Without Earth orientation parameters (IAU 2006/2000B) | With them (IAU 2006/2000A from its nodes, dX/dY, sub-daily terms; #993, #1018) |
|-------|------|------|
| CIRS (three evaluations of the model: the rotation, and the two ends of the central difference of its rate) | 10.5 µs | 2.0 µs |
| TIRS | 4.0 µs | 1.9 µs |
| ITRS (`new ItrsFrame(NullEop.Instance)` without) | 4.7 µs | 2.5 µs |
| SPICE `ITRF93` | 3.2 µs | |

With Earth orientation parameters the CIP is interpolated from its nodes, about 0.2 µs a read (see
[Model And Provenance](#model-and-provenance)), so the frames cost less than the IAU 2006/2000B ones, whose series runs at
each epoch: what remains is the parameters' read (about 1.1 µs, the sub-daily terms 0.85 µs of it), the time conversions
and the products of the chain. Before #1018 the IAU 2000A series ran at each epoch: 43.7 µs for CIRS, 17.1 µs for TIRS,
18.1 µs for the ITRS. A propagation reads the orientation of the Earth on its 60 s grid, 1445 orientations for a day:
about 3.6 to 4.4 ms for the ITRS of the IERS parameters, 3.0 to 4.2 ms for `ITRF93` (`ItrsCostTests`, 22.5 ms
before #1018).

### TEME

`Frame.TEME` is the True Equator, Mean Equinox frame of the SGP4/SDP4 states of a TLE, an instance of `TemeFrame`
(#451). The definition is that of Vallado, Crawford, Hujsak and Kelso (2006), "Revisiting Spacetrack Report #3",
AIAA 2006-6753 Rev2, appendix C (confirmed by S. Guillet, 2026-11-08): the pseudo Earth-fixed frame of a TEME state is
`r_PEF = R3(GMST82(UT1)) r_TEME`, with the PEF taken as the TIRS. So

```
TEME → ICRF = Q(t)ᵀ · Rz(ERA − GMST82)
```

with `Q(t)` the CIO-based precession-nutation matrix of `Frame.CIRS` (IAU 2006/2000B), the Earth rotation angle of
`Frame.TIRS`, GMST82 the IAU 1982 Greenwich mean sidereal time (the expression of SOFA `iauGmst82`) and `Rz` the active
rotation about z.

- **No file.** UT1 enters GMST82 and the ERA alike, so UT1 − UTC cancels between them to 0.03 mm in LEO and 0.2 mm at
  the geostationary radius: `Frame.TEME` takes UT1 = UTC, and `new TemeFrame(eop)` takes UT1 − UTC from a provider.
  Neither polar motion nor the Earth's binary PCK enters, so `Frame.TEME` ↔ ICRF works at any epoch, before 2000 and
  after the end of the PCK; a `TemeFrame` with a provider, within its coverage (`IersEarthOrientationParameters` throws
  outside its file).
- **Quasi-inertial.** The angular velocity is zero: a state transforms as `r' = R r`, `v' = R v`, as Vallado's
  `teme2eci` and GMAT. The rotation rate of the frame (about 7e-12 rad/s) would move a LEO velocity by at most
  0.08 mm/s, a geostationary one by 0.39 mm/s. Toward a rotating frame such as ITRF93, the angular velocity of that
  frame applies: TEME → ITRF93 is TEME → ICRF, then ICRF → ITRF93 from SPICE.
- **By name.** A frame built by name, `new Frame("TEME")` in any case (a CCSDS file, the CLI, user code), is routed to
  `Frame.TEME` by `SpiceDataProvider` and `MemoryDataProvider`, and `SpiceApi.TransformFrame` composes a TEME end
  through ICRF (as it composes the frame of a site only the library holds, #668); the native TEME of the C++ layer is no longer used. An ephemeris read in TEME is read in J2000
  and rotated (#558). A frame built by name equals `Frame.TEME` ([Equality](#equality), #562).
- **Measured** (`tools/teme_reference`, 2026-12-05; a LEO and a GEO state at 13 epochs from 1980 to 2026): within
  0.13 mm (LEO) and 1.1 mm (GEO) of ERFA's CIP route with IAU 2006/2000B, 19 mm and 106 mm (0.55 mas, IAU 2000B's
  accuracy) of the route with IAU 2006/2000A, and 9.4 cm and 56 cm of GMAT R2026a's TEME → EarthICRF, whose residual is
  the kinematic terms of the 1994 equation of the equinoxes that GMAT applies from 1997-02-27 (up to 2.6 mas) and
  Vallado's TEME leaves out; velocities within 0.094 mm/s of GMAT. Before 11.2.0 the t² term of the precession angle γ̄
  had the sign opposite to IAU SOFA's `iauPfw06`
  ([#908](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/908)): 0.9 mm and 18 mm from the
  2006/2000B route.

Before 11.0.0 TEME was ITRF93 of the Earth's binary PCK composed with R3(GAST06) of UTC: 0.3″ to 23.3″ from the
definition over 2000–2026 (70 to 797 m in LEO, up to 4.75 km at the geostationary radius), with a spurious rotation
rate, and a zero rotation outside the PCK.

### Example

```csharp
// Inputs: epoch (Time), positionCirs (Vector3)
var cirsToIcrf = Frame.CIRS.GetStateOrientationToIcrf(epoch);
var positionIcrf = positionCirs.Rotate(cirsToIcrf.Rotation);
```

A position on the ground, from the ITRS of the IERS file the application downloaded:

```csharp
// Inputs: epoch (Time), positionItrs (Vector3)
var eop = IersEarthOrientationParameters.Load("finals2000A.all");
var itrs = new ItrsFrame(eop);
var itrsToIcrf = itrs.GetStateOrientationToIcrf(epoch);
var positionIcrf = positionItrs.Rotate(itrsToIcrf.Rotation);
```

The ITRS as the frame of every Earth of the process, set once at start-up:

```csharp
// Inputs: epoch (Time), state (StateVector), an orbit about the Earth
Configuration.Instance.SetEarthOrientationParameters(IersEarthOrientationParameters.Load("finals2000A.all"));
var earth = new CelestialBody(PlanetsAndMoons.Earth);   // earth.Frame is the ITRS of the file
var geodetic = state.ToPlanetodetic();                  // in the ITRS
var groundToIcrf = earth.Frame.GetStateOrientationToIcrf(epoch);
```

### Model And Provenance

`Iau2006Model` implements the CIO-based chain with IAU 2006 precession (Fukushima-Williams angles)
and IAU 2000B nutation: 77 luni-solar terms with the linear arguments of Simon et al. (1994), plus
the IAU 2006 (P03) adjustments. The CIO locator `s` uses the full IAU 2006 series (66 periodic
terms). IAU 2000B is specified at about 1 mas against IAU 2000A; precession and frame bias are
sub-microarcsecond. The agreement measured against SOFA from 1990 to 2040 is published in
[Standards & Units](../standards-and-units.md#measured-agreement-with-sofa).

The frames built with Earth orientation parameters take, internally, the IAU 2000A nutation with the same P03 adjustments
(#993): the 678 luni-solar and 687 planetary terms of SOFA's `iauNut00a`, with its own fundamental arguments (the MHB2000
arguments of its planetary part), in the NPB of the same Fukushima-Williams angles, the route of SOFA's `iauPnm06a` and
`iauC2t06a`. The series is evaluated by a table: one sine and cosine per fundamental argument, its multiples by the
angle-addition recurrence, each term the product of the complex numbers of its arguments, within 8.7e-19 rad (X) and
1.4e-16 rad (Y) of `iauXys06a` and 2.7e-20 rad of `iauNut06a` from 1990 to 2040 (`Iau2000ANutationTests`), about 8 µs
where a sine and a cosine per term cost 55 µs. Its coefficients (Tables 5.3a and 5.3b of the IERS Conventions as SOFA
carries them, the provenance confirmed by S. Guillet, 2026-12-18) were extracted from `nut00a.c` by
`tools/sofa_reference/extract_nut00a.c`, which prints them only once it reproduces `iauNut00a` to the bit. SOFA's other
route, the CIP series of `iauXy06`, is up to 2.3 µas (0.07 mm) from this one; the design of #993 chose the route of
`iauC2t06a` (decided by S. Guillet, 2026-12-17). The public members of `Iau2006Model` stay those of IAU 2006/2000B.

A frame does not evaluate that series at each epoch: it interpolates the CIP X, Y and the CIO locator s of the series from
nodes at fixed epochs of TT, 3 h apart from J2000 (k × 3 h, whatever the epochs read), by Lagrange's polynomial of the 8
nodes around the epoch, the series evaluated once per node
([#1018](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1018)). The value at an epoch depends
on the epoch alone, never on the reads before it or on the thread: each frame instance keeps a window of 16 nodes, an
immutable object replaced as a whole when an epoch leaves it, as it keeps the orientation of its last epoch (#541). From
1990 to 2040 the interpolated X, Y and s are within 6.9e-18, 3.4e-16 and 5.0e-19 rad of the series (`CipNodesTests`): the
difference in Y is the rounding of the series itself, the same with nodes 1.5 h or 45 min apart, while X, which rounds
less, shows the truncation of the polynomial; the shortest terms of the series, 4.7 days and more, are resolved far below
it (nodes 6 h apart: 3.5e-16 rad in X). The rotation of the ITRS is within 1.4e-15 rad of the same rotation from the
series, below the 8.4e-12 rad of its agreement with SOFA, which stays. The model without data (`NullEop`) and `TemeFrame`,
IAU 2006/2000B, evaluate their series at each epoch, bit for bit.

The implementation follows the
[IERS Conventions 2010](https://www.iers.org/IERS/EN/Publications/TechnicalNotes/tn36.html). The
nutation and CIO locator coefficient tables were extracted from the source of the IAU SOFA library
(release 2023-10-11) by the harnesses in `tools/sofa_reference`, which also produce the reference
values the tests compare against.

The orientations of `TirsFrame`, `CirsFrame` and `TemeFrame` form the products of the chain in nine doubles, not a
`Matrix` per factor: the terms of `Matrix.Multiply` in the same order, each sine and cosine computed once, so the same
doubles, and the public matrices of `Iau2006Model` are built from them
([#971](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/971), decided by S. Guillet,
2026-12-14: 1.2 µs and 1.6 KB less per orientation of TIRS). The series, about 290 sines and cosines per epoch, are the
rest of its 4.6 µs.

Separately, the native library links the SOFA C library, unmodified, for a few computations made on
the SPICE side (sidereal time, precession-nutation and UTC/TT conversions in `Frames.cpp` and
`UTC.cpp`).

This software uses routines and computations derived by the authors from software provided by SOFA
under license; it does not itself constitute software provided by and/or endorsed by SOFA.

## See Also

- [Coordinate Conversions](../tutorials/coordinate-conversions.md)
- [Standards & Units](../standards-and-units.md#frame-transform-convention)
