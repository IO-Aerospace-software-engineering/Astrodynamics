---
title: Surface Points
---

# Surface points

Where a ray from an observer meets the surface of a body, the footprint of an instrument on the ground, and the
illumination angles at a point of the surface, as CSPICE's `sincpt_c` and `ilumin_c` with the method `ELLIPSOID` give
them ([#999](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/999)).

```csharp
// Inputs: camera (Instrument), earth (CelestialBody), epoch (Time)
// camera: an instrument of a spacecraft that has an attitude (from the kernels, propagated with a plan, or given one)
var hit = camera.BoresightIntercept(epoch, earth, Aberration.CnS);      // null when the boresight misses the Earth
if (hit != null)
{
    var (longitude, latitude, altitude) = hit.Planetodetic;              // on the Earth's geodetic datum
    var light = hit.GetIllumination();                                   // lit by the Sun
    Console.WriteLine($"{longitude} {latitude} {altitude} {light.Incidence} {light.Emission} {light.Phase}");
}

var footprint = camera.GetFootprint(epoch, earth, Aberration.CnS);       // 32 points on the boundary of the field
if (!footprint.IsComplete)
{
    // the limb crosses the field: the directions that miss the Earth are left out of footprint.Boundary
}
```

## The members

| Member | What it gives |
|---|---|
| `CelestialBody.Intercept(observer, direction, directionFrame, epoch, aberration, datum)` | The `SurfacePoint` where the ray meets the ellipsoid of the body's radii, or null on a miss (`sincpt_c`) |
| `Instrument.BoresightIntercept(epoch, target, aberration, datum)` | The intercept of the boresight, the instrument frame read at the epoch |
| `Instrument.GetFootprint(epoch, target, aberration, datum, boundaryPoints)` | The `Footprint`: the boresight intercept and those of directions on the boundary of the field |
| `CelestialBody.GetIllumination(observer, point, epoch, aberration, source)` | The `SurfaceIllumination` at a point of the body (`ilumin_c`, `illumg_c`) |
| `SurfacePoint.GetIllumination(source)` | The same at a surface point, with its body, observer, epoch and correction |

The aberration correction is none by default, as `GetEphemeris(epoch, observer)` reads. `CnS` is what an instrument
sees: the light time of the point and the stellar aberration of the observer.

`SurfacePoint` is also the result of the sub-observer points of
[#996](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/996):

| Property | Meaning |
|---|---|
| `Position` | The point in the body-fixed frame (`Frame`, the body's) at `TargetEpoch`, m, on the ellipsoid of the radii |
| `TargetEpoch` | The epoch at which the body is read: the epoch minus the light time of the point (plus it for a transmission correction), `sincpt_c`'s `trgepc` |
| `ObserverToPoint` | `sincpt_c`'s `srfvec`, in the body-fixed frame at `TargetEpoch`, m; under a "+S" correction the apparent vector |
| `Range` | Its magnitude, m |
| `Planetodetic` | The geodetic coordinates of `Position` on the datum they carry |
| `Planetocentric` | `reclat_c` of `Position` |
| `ObserverAltitude` | The geodetic altitude of the observer on the same datum, m |

## The light time

With a light-time correction the body is read at the light time of the point, as `sincpt_c` reads it (`zzsfxcor`):

1. at the light time of its centre: `spkezp`'s position, read at its previous light-time iterate, with the orientation
   at the light time it returns;
2. then at the light time of the point where the ray meets the body read there, once for LT and XLT, iterated for CN and
   XCN until the light time changes by no more than 1e-17 of itself, ten iterations at most;
3. where the first estimate misses, once more at the light time of the point of the ray nearest the body, then the
   intercept there.

Reading the body at the light time of its centre instead, as a user writes it by hand, moves the point by 35 m to 1.0 km
on a ray from a LEO, and by up to 56 km near the limb.

With a "+S" correction the direction given is the apparent one, as an instrument sees it. The ray is the direction
whose stellar aberration, for the observer's velocity from the solar system barycenter, is that direction (the exact
inverse of `stelab`). A non-inertial frame of the direction is read at the epoch minus the light time from the observer
to its centre: at the epoch for a frame centred on the observer, the frame of an instrument or of its spacecraft.

The target epoch inside a UTC leap second is labelled in TDB, the
[leap-second label rule](time-and-windows.md#a-utc-label-inside-a-leap-second).

## The shape and the datum

The ray always meets the shape of the body, the ellipsoid of its radii. The `datum` parameter is the datum of the
geodetic coordinates returned only ([#995](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/995));
null takes the body's `GeodeticDatum`. On WGS84 a point of the Earth's shape (`pck00011`) has an altitude of −0.400 m at
the equator to −0.414 m at the poles: the PCK ellipsoid is smaller than WGS84.

## The footprint

`GetFootprint` intercepts `boundaryPoints` directions (a multiple of 4, at least 4, 32 by default) on the boundary of the
field of view, in the axes of the instrument kernel: the boresight b, the reference vector made perpendicular to it b1,
and b2 = b × b1; REF the half-angle in the plane (b, b1) (`Instrument.FieldOfView`), CROSS across it.

- A circle or an ellipse: b + tan REF cos θ b1 + tan CROSS sin θ b2 at θ = 2πk/N from 0, the ends of the semi-axes among
  them (`getfov_c`'s boundary vectors).
- A rectangle: its four corners (± tan REF, ± tan CROSS), from (+, +) counterclockwise about b, each followed by N/4 − 1
  points at equal steps of its side.

Between two samples of a circle the polygon lies inside the field by 1 − cos(π/N) of its half-width: 1.9 % at N = 16,
0.48 % at 32, 0.12 % at 64. A side of a rectangle is a plane through the observer, whose ground trace is an arc: the
chord between two corners lies L²/(8ρ) below it, 2 m for a 10 km side on the Earth, 200 m for 100 km.

The directions that miss the body (the limb in the field) are left out of `Boundary`, in the order of the others, and
`IsComplete` is false. The limb itself is not computed.

## The illumination angles

`GetIllumination` gives the angles at a point as `ilumin_c`:

- the normal of the ellipsoid at the point (`surfnm_c`);
- the observer read from the point, a point fixed on the body, with its own light time to it (`spkcpt_c`);
- the source read from the point at the target epoch with the correction (`spkcpo_c`), the Sun by default.

Reading the source from the centre of the body instead is 7.0e-7 rad off. For the angles at a site's geodetic normal, the
quantity of its searches, see `Site.IlluminationIncidence` in [Sites](sites.md).

## Accuracy

Against `sincpt_c` and `ilumin_c` on the kernels of the tests (`tools/intercept_reference`; Linux x64, to be confirmed on
the three platforms of the CI):

| Case | Worst |
|---|---|
| Rays from nadir to 90 % of the limb: a LEO with a CK, a GEO, LRO over the Moon, DSS-13 toward the Moon, nine corrections | 3.4 mm |
| Within 1e-4 rad of the limb, where the intercept moves as the square root of the depth of the ray | 0.63 m |
| The boresights and boundary vectors of five instruments in their frames | 7.0 mm |
| A site from WGS84 coordinates against the SPK of the station | 1.6 mm |
| The target epoch | 1.2e-7 s |
| The illumination angles | 1.4e-8 rad |

Without correction the intercept is within 1e-5 m of `sincpt_c`. With a light time, the corrected epoch reaches SPICE as
a double ET, whose ulp at 8e8 s is 1.2e-7 s, during which the Earth and the Moon move up to 3.6 mm about the Sun.

## Exceptions

| Exception | When |
|---|---|
| `ArgumentNullException` | The observer, the frame of the direction or the target is null |
| `ArgumentException` | The direction or the point is zero or not finite; the body is a `Star`, has no radii, or is the observer (or the source of its light) |
| `ArgumentOutOfRangeException` | `boundaryPoints` is below 4 or not a multiple of 4 |
| `InvalidOperationException` | The observer is inside the ellipsoid; a managed spacecraft has no attitude (never propagated and given none, from a TLE, propagated by `TlePropagator`), as `IsInFov`; the data give no state or orientation at an epoch read |
