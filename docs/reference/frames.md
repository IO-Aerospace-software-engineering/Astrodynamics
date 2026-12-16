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
| `Frame.ICRF` | International Celestial Reference Frame (SPICE `J2000`), the pivot of every transform |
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
`Frame.TEME`, `new Frame("GCRF")` or `new Frame("gcrf")` equals `Frame.GCRF`, `new Frame("CIRS")` and
`new Frame("TIRS")` equal `Frame.CIRS` and `Frame.TIRS`, and `new Frame("J2000")` equals `Frame.ICRF`; a frame built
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
`Frame.ICRF` is named `J2000`: `new Frame("ICRF")` is another name, not this frame. `Id` takes no part.
The routing follows the name too: a frame named TEME, GCRF, CIRS or TIRS, in any case, is routed to the managed
rotation of `Frame.TEME`, `Frame.GCRF`, `Frame.CIRS` or `Frame.TIRS` (see [TEME](#teme) and
[ICRF, GCRF And EME2000](#icrf-gcrf-and-eme2000)) by both data providers, the ephemeris reads and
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
| `Frame.GCRF` | ICRS axes centred on the Earth: same axes as `Frame.ICRF` |
| `Frame.CIRS` | Celestial intermediate reference system using CIO-based precession-nutation |
| `Frame.TIRS` | Terrestrial intermediate reference system adding Earth rotation angle |
| `ItrsFrame` | International terrestrial reference system: TIRS turned by the polar motion of its Earth orientation parameters (see [The ITRS](#the-itrs)) |

`Frame.TIRS` uses `NullEop`, which returns zero for UT1-UTC and polar motion. Construct
`new TirsFrame(eop)` with an `IEarthOrientationParameters`, such as the IERS file `IersEarthOrientationParameters`
reads, when you need real Earth orientation data. Without it, TIRS is off by the actual UT1-UTC, which stays within
0.9 s: up to about 13.5 arcseconds of Earth rotation angle, about 420 m for a point fixed on the equator (314 m at most
from 2000 to 2026). TIRS applies no polar motion, whatever its provider: with the real UT1 it is up to 17 m from the
ITRS on the ground; `ItrsFrame` adds the pole. See
[Accuracy Without EOP](../standards-and-units.md#accuracy-without-eop).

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
| `ItrsFrame(IEarthOrientationParameters eop)` | The ITRS of the parameters; `ArgumentNullException` for none (`NullEop.Instance`, given explicitly, makes it TIRS turned by `s'` alone) |
| `IersEarthOrientationParameters.Load`, `Parse`, `TryLoad`, `TryParse` | Read an IERS `finals2000A` file (`finals2000A.all`, `.data`, `.daily`) or a `finals.all` of the same layout, blank rows before the first day skipped (`TryLoad` false for a missing file or a bad format, as `Tle.TryLoad`); a malformed line, a gap, a row with values after the end of the series, a jump of UT1 − TAI above 0.5 s or fewer than 4 days throw `FormatException` naming the line |
| `IersEarthOrientationParameters.Coverage` | The days of the series in UTC, closed: an epoch outside throws `InvalidOperationException` |
| `IersEarthOrientationParameters.PredictionStart` | The first day of Bulletin A's predictions (flag P), null when none |
| `IersEarthOrientationParameters.GetDeltaUT1`, `GetXp`, `GetYp` | UT1 − UTC (s) and the pole (rad) at an epoch of any scale, interpolated |

**The data.** `IersEarthOrientationParameters` reads the polar motion and UT1 − UTC of IERS Bulletin A from the files
of the IERS Rapid Service/Prediction Centre at USNO (`https://maia.usno.navy.mil/ser7/`), a work of the U.S. government
in the public domain (confirmed by S. Guillet, 2026-12-04): daily values since 1973 and a year of predictions. The
library reads no network: the application downloads the file and refreshes it, as it does the SPICE kernels. The
nutation offsets dX, dY are not read. Between the daily values, `x_p`, `y_p` and UT1 − TAI are interpolated by the
4-point Lagrange window of the IERS program `interp.f` (shifted inward in the first and last interval), the leap
seconds of the library's table removed at each node. Its diurnal and sub-diurnal ocean tide and libration terms are
left out: tenths of a mas in the pole and tens of µs in UT1, a few cm on the ground (IERS Conventions 2010, §5.5.1 and
§8.2, confirmed by S. Guillet, 2026-12-05), in none of the figures below. Rows without values before the first day are
skipped. An epoch outside the file throws, so a light-time corrected read at the start of the coverage can fall just
before it.

**Accuracy**, on the ground at the equatorial radius (`tools/eop_reference` and `ItrsFrameTests`, measured 2026-12-04):

| Against | EOP, span | Largest |
|---------|-----------|---------|
| SOFA's IERS conventional rotation (IAU 2006/2000A with dX/dY) | IERS 20 C04, 2000 to 2026 | 1.16 mas, 3.6 cm (most of it the dX/dY left out) |
| SOFA's IAU 2006/2000A rotation without dX/dY | finals2000A, 2025 to 2027 | 0.82 mas, 2.5 cm |
| SOFA emulating the library's model (IAU 2006 precession, IAU 2000B nutation with the P03 adjustments), the same EOP (measured 2026-12-05, after [#908](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/908)) | finals2000A, 2025 to 2027 | 8.4e-12 rad, 0.05 mm (the resolution of the dates; 1.0e-9 rad, 6.5 mm, before #908) |
| SPICE `ITRF93` of `earth_latest_high_prec.bpc` (IAU 1976/1980 theory, JPL's EOP) | finals2000A, 2016-12 to 2026-02 | 8.7 mas, 27 cm |
| Bulletin A's past values against IERS 20 C04 | 2000 to 2026 | 7.8 cm |
| Bulletin A's predictions, the 1σ of its own formulas (Bulletin A of 2026-12-03, confirmed by S. Guillet, 2026-12-05) | | about 1.5 m at 30 days, 3.4 m at 90 days, 10 m at a year |
| `new TirsFrame(eop)`, real UT1 and no polar motion | IERS 20 C04, 2000 to 2026 | 17 m |
| `Frame.TIRS`, UT1 = UTC | 2000 to 2026 | 314 m |

**Routing by type.** An `ItrsFrame` is routed by its type, as a `TirsFrame` built with a provider, by both data
providers, the ephemeris reads, the managed coordinate searches and `SpiceApi.TransformFrame`, which composes it through
ICRF. Unlike TEME, CIRS and TIRS (#656), a frame built by the name `ITRS` is not routed to it, since a name carries no
Earth orientation parameters: SPICE does not know it and the call throws `ArgumentException`. Two `ItrsFrame` instances
are equal by their name (#562) whatever their parameters, so `ToFrame` between them is the identity. A
`MemoryDataProvider` refuses orientations stored under the name ITRS (`AddStateOrientationToIcrf`, `ArgumentException`),
which an `ItrsFrame` would never read. A state in an `ItrsFrame` is written to an OPM under `REF_FRAME = ITRS`, which is not a CCSDS frame: the
validator warns of it, and the reader reads it back as a frame of that name, which SPICE does not know, so a transform
of the state read back throws. The CCSDS `ITRF` frames and the CLI stay on SPICE's `ITRF93`.

### ICRF, GCRF And EME2000

`Frame.ICRF` is the SPICE frame `J2000`. SPICE treats it as aligned with the ICRF, and the DE
planetary ephemerides it carries are ICRF-aligned; the library follows the same convention.
`Frame.GCRF` has the same axes: the rotation between the two is the identity. The IAU 2006 frame
bias belongs to the precession-nutation matrix that leads from GCRF to CIRS.

The orientation of ICRF to itself (`Frame.ICRF`, or a base frame named `J2000`) is the identity, (1, 0, 0, 0) with a
zero angular velocity, given without asking the data provider, exactly what SPICE's `sxform_c` from J2000 to J2000
gives ([#971](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/971), decided by S. Guillet,
2026-12-14): before 12.1.0 `GetStateOrientationToIcrf` read it through SPICE at every epoch, 2.4 µs of every `ToFrame`
with ICRF at one end, and a custom provider that answered ICRF otherwise is no longer asked, as for the rotation the
forces read.

The mean equator and equinox of J2000 (EME2000, the dynamical frame) is a different frame: the
~23 mas frame bias separates it from the ICRF, about 0.8 m on a LEO position (6,778 km) and 4.7 m on
a GEO position (42,164 km). No library frame models EME2000. Data labelled EME2000, such as a CCSDS
OPM with `REF_FRAME = EME2000`, is read in `Frame.ICRF`, and the bias is ignored.

Use `Frame.ICRF` for everything that comes from SPICE: ephemerides, propagation, geometry. Use
`Frame.GCRF` when you want to name the celestial end of the `GCRF -> CIRS -> TIRS` chain
explicitly; coordinates are the same in both. SPICE has no GCRF frame: `SpiceApi` hands a frame
named GCRF (`Frame.GCRF`, or `new Frame("GCRF")` as the CLI builds it, in any case) to SPICE as
`J2000` and labels the result with the frame given. An ephemeris, an orientation (CK), a frame
transformation or a coordinate search in GCRF are then the same numbers as in J2000, and a state in
GCRF propagates as its ICRF twin (#543). `Frame.CIRS` and `Frame.TIRS` are not SPICE frames either,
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

### Model And Provenance

`Iau2006Model` implements the CIO-based chain with IAU 2006 precession (Fukushima-Williams angles)
and IAU 2000B nutation: 77 luni-solar terms with the linear arguments of Simon et al. (1994), plus
the IAU 2006 (P03) adjustments. The CIO locator `s` uses the full IAU 2006 series (66 periodic
terms). IAU 2000B is specified at about 1 mas against IAU 2000A; precession and frame bias are
sub-microarcsecond. The agreement measured against SOFA from 1990 to 2040 is published in
[Standards & Units](../standards-and-units.md#measured-agreement-with-sofa).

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
