# Magnetic field

`GeomagneticModel` gives the Earth's main magnetic field from the International Geomagnetic Reference Field (IGRF) of
IAGA's Working Group V-MOD: at a position or at geodetic coordinates, at an epoch, its vector, its components north, east
and down, its declination and inclination, and the geomagnetic (centred dipole) coordinates of the point. A spacecraft, a
site or any `ILocalizable` reads it at its position, and `FindMagneticFieldWindows` finds the windows of its magnitude,
the South Atlantic Anomaly among them (#1001, design PR #1005, decided by S. Guillet, 2026-12-17).

```csharp
// Inputs: spacecraft (Spacecraft), epoch (Time), window (Window), path (string)
// The coefficient table of the IGRF generation you choose, as IAGA and NCEI publish it (igrf14coeffs.txt)
var igrf = GeomagneticModel.Load(path);

// The field at the spacecraft: in the Earth's frame, north, east and down, and in the spacecraft's frame (a magnetometer)
MagneticField b = spacecraft.GetMagneticField(epoch, igrf);
Console.WriteLine($"|B| = {b.Magnitude * 1e9:F1} nT, D = {b.Declination * Constants.Rad2Deg:F2}°, I = {b.Inclination * Constants.Rad2Deg:F2}°");
Vector3 inIcrf = b.ToFrame(Frame.ICRF);

// The South Atlantic Anomaly as the windows below 23 µT, at a step of 60 s
var saa = spacecraft.FindMagneticFieldWindows(window, RelationalOperator.LessThan, 23e-6, igrf,
    new WindowSearchOptions { Step = TimeSpan.FromSeconds(60.0) });

// The field at geodetic coordinates on WGS84 (Paris, 35 m above the ellipsoid)
MagneticField paris = igrf.GetField(new Planetodetic(0.0409, 0.8527, 35.0, ReferenceEllipsoid.Wgs84), epoch);
```

## The model

The potential V = a Σₙ Σₘ (a/r)ⁿ⁺¹ (gₙᵐ cos mφ + hₙᵐ sin mφ) Pₙᵐ(cos θ), with Schmidt quasi-normalised Pₙᵐ and
a = 6371.2 km, and B = −∇V, at the geocentric radius r, colatitude θ and east longitude φ of the point in the Earth's
body-fixed frame (`CelestialBody.Frame` of the Earth). The coefficients of the 5-year epochs are interpolated linearly in
decimal years; after the last epoch they follow its secular variation. IGRF-14 is of degree 10 to 1995, 13 from 2000,
its secular variation of degree 8, and covers 1900-01-01 to 2030-01-01 UTC.

Reference: Beggan, C.D., Kloss, C., Amblard, P. et al., *International Geomagnetic Reference Field: the fourteenth
generation*, Earth Planets Space 78, 127 (2026), doi:10.1186/s40623-025-02360-0.

| Member | What it gives |
|---|---|
| `GeomagneticModel.Load`, `Parse`, `TryLoad`, `TryParse` | The model of a coefficient table (`igrfNNcoeffs.txt`); a malformed table `FormatException` naming its line |
| `GeomagneticModel.Name`, `MaximumDegree`, `Coverage`, `Datum` | `IGRF-14`, 13, 1900 to 2030 UTC, WGS84 |
| `GeomagneticModel.GetField(position, epoch, datum)` | The field at a position (m) in the Earth's body-fixed frame |
| `GeomagneticModel.GetField(coordinates, epoch)` | The field at geodetic coordinates, on the datum they carry |
| `GeomagneticModel.GetDipole(epoch)` | The centred dipole of the epoch: `ReferenceField` B₀, `Moment`, `NorthPoleLatitude`, `NorthPoleLongitude` |
| `MagneticFields.GetMagneticField(epoch, model, datum)` | The field at an `ILocalizable`, at its geometric position relative to the Earth |
| `MagneticFields.GetMagneticField(window, step, model, datum)` | The same at `window.Sample(step, includeEnd: true)` |
| `WindowSearches.FindMagneticFieldWindows` | The windows of the magnitude, `GeometryFinder.FindWindows` of it |

Nothing is embedded: you load the table of the generation you choose, so that a new release never changes a result
silently. The library reads no network. `GetField` and `GetDipole` read no data provider, so they need no kernel; `MagneticField.Frame`
and `ToFrame` read the Earth's frame from it. A table holds degrees 1 to 100.

## Units, frames and conventions

| Quantity | Convention |
|---|---|
| Field | tesla (the tables are in nT) |
| `Vector`, `Position` | in `Frame`, the Earth's body-fixed frame (`ITRF93` of the kernels); any realisation of an Earth-fixed frame moves the field by 0.003 nT at most |
| `North`, `East`, `Down` | the axes of the geodetic normal of `Coordinates` on its datum: the frame of the IGRF programs for a geodetic input and of every published declination and inclination; the radial frame would differ by up to 217 nT |
| Datum | a `Planetodetic` carries its own; a position takes `datum = null`, the model's WGS84; WGS84 against the `pck00011` Earth moves the components by 0.014 nT at most, the vector not at all |
| At a geographic pole | north is the direction of the meridian of the longitude (of the coordinates; 0 for a position on the polar axis), the limit along that meridian, as BGS's calculator |
| `Declination` | atan2(East, North), positive east, (−π, π] |
| `Inclination` | atan2(Down, H), positive downward |
| Epoch | the calendar decimal year of its UTC label (the year plus its elapsed days over the days of the year), as the IGRF programs take "years A.D."; inside a leap second the second before; TT against UTC moves the field by 7e-4 nT |
| Geomagnetic coordinates | about the centred dipole of the epoch: z toward its boreal pole (80.789° N, 72.763° W at 2025.0), the prime meridian the half-plane of the geographic south pole (Laundal and Richmond, *Magnetic Coordinate Systems*, Space Sci. Rev. 206, 2017, §3.1, confirmed by S. Guillet, 2026-12-18) |

## Domain and exceptions

The IGRF represents the field of the Earth's core. The crustal field (hundreds of nT at the surface) and the external
fields (tens to thousands of nT in a magnetic storm, dominant beyond a few Earth radii) are not in it. An `ILocalizable`
of any body reads the Earth's field at its position relative to the Earth: a site of the Moon, a spacecraft propagated
about the Sun.

| Case | Exception |
|---|---|
| An epoch outside `Coverage` | `InvalidOperationException` naming the epoch and the model, before any state is read |
| A position not finite | `ArgumentException` (`position`) |
| A position below 3485 km from the centre (the core) | `ArgumentOutOfRangeException` (`position`, `coordinates`) |
| Coordinates of a latitude outside [−π/2, π/2] or a value not finite | `ArgumentOutOfRangeException` (`coordinates`) |
| An `ILocalizable` below 3485 km from the centre (the Earth itself) | `InvalidOperationException` naming it |
| A null model | `ArgumentNullException` (`model`) |
| `MagneticField.Frame` or `ToFrame` without data of the Earth (SPICE before its kernels) | `InvalidOperationException` |
| A step of zero or less | `ArgumentOutOfRangeException` (`step`) |
| `WindowSearchOptions` without a step, or with an `Aberration` or a `Datum` | `ArgumentException` (`options`) |

## The magnitude windows

`FindMagneticFieldWindows` is `GeometryFinder.FindWindows` of `MagneticField.Magnitude` at the observer: its windows are
labelled in the scale of the search window's start and its step must be at most half the time between two extremes of
the magnitude. Along an orbit of 420 km and 51.6°, the magnitude goes from 18.9 µT to 53.3 µT over a day, with 64
extremes and 139 s between the two closest, so 60 s serves a low Earth orbit; below 23 µT the orbit meets the South
Atlantic Anomaly 11 times a day, each pass 253 s to 1487 s long.

## Accuracy

Against an independent synthesis in double precision (`tools/igrf_reference/igrf_ref.py`, written from the published
model) on a frozen copy of IGRF-14 (`GeomagneticModelTests`): 1.2e-10 nT on 1215 geodetic points (both poles, 1e-3° from
them, the equator, the antimeridian, from the surface to 35 786 km, nine epochs from 1900 to 2030), 1.0e-9 nT on 675
body-fixed positions from 3500 km to the geostationary radius, the polar axis included. Against the published references:
0.010 nT from the 12 test values of BGS's pyIGRF14 (2 decimals), and within the 1 nT rounding of BGS's IGRF-14 calculator
on 22 points (0.56 nT at most, the declination 0.0026° at the poles). `ToFrame` rotates as SPICE: the position of DSS-13
rotated into ICRF, ECLIPJ2000 and IAU_EARTH is the position `spkezr_c` reads there within 5.2e-9 m. One synthesis of degree 13 costs about 0.6 µs.
