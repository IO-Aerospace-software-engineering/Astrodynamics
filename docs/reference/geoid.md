---
title: Geoid and heights above mean sea level
---

# Geoid and heights above mean sea level

The altitude of a `Planetodetic`, of `ToPlanetodetic()` and of a site is the height **h above the ellipsoid** of its
datum, along its normal: the height a GNSS receiver gives. The altitude of a map, of a launch site or a landing zone, is
the height **above the geoid**, mean sea level, H = h − N, where N, the undulation of the geoid, goes from
−106.9 m (south of India) to +85.8 m (New Guinea) on WGS84 (NGA's EGM2008 grid), +44.6 m at Paris. A site given the altitude of a map as its
`Altitude` lies N off.

`GeoidModel` ([#998](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/998), in
`IO.Astrodynamics.Physics`) reads a geoid grid and gives N and H. The library embeds no geoid (decided by S. Guillet,
2026-12-17): the application loads the grid of its choice, so the accuracy of a result never moves with a release.

## Example

```csharp
// Inputs: site (Site), longitude (double), latitude (double)
var egm2008 = GeoidModel.Load("egm2008_2.5min.isg");          // NGA's EGM2008 grid, converted (below)
double msl = egm2008.GetHeightAboveGeoid(site.Planetodetic);   // the site's altitude above mean sea level, m
double n = egm2008.GetUndulation(longitude, latitude);         // N on the model's datum (WGS84), NGA's value, m

// The coordinates of a launch pad given by a map: WGS84 longitude and latitude, 12 m above mean sea level
var pad = egm2008.ToPlanetodetic(longitude, latitude, 12.0);   // h = H + N, carrying WGS84
```

```csharp
// Inputs: point (Planetodetic)
// A national hybrid model (a height datum of levelling), regional: Covers says where it holds a value
var national = GeoidModel.Load("national-model.isg");
if (national.Covers(point.Longitude, point.Latitude, point.Datum))
{
    double height = national.GetHeightAboveGeoid(point);       // a height of national.HeightDatum
}
```

## Members

| Member | Description |
|--------|-------------|
| `GeoidModel.Load(string path)`, `Parse(string text)`, `Parse(TextReader reader)` | Read an ISG 2.0 grid ([The grid file](#the-grid-file)); `FormatException` naming the line for anything else |
| `GeoidModel.TryLoad(string path, out GeoidModel result)`, `TryParse(string text, out GeoidModel result)`, `TryParse(TextReader reader, out GeoidModel result)` | The same, false for a null path or text, a missing file or a bad format, as `IersEarthOrientationParameters.TryLoad` |
| `Name` | The ISG `model name` |
| `Datum` | The datum of the undulations, the ISG `ref ellipsoid`: `ReferenceEllipsoid.Wgs84` or `ReferenceEllipsoid.Grs80` |
| `TideSystem` | The ISG `tide system`: `TideSystem.TideFree`, `ZeroTide` or `MeanTide` ([Tide systems](#tide-systems)) |
| `IsQuasiGeoid` | The ISG `data type` `quasi-geoid`: the undulations are height anomalies, the heights above it normal heights |
| `ReferenceFrame`, `HeightDatum` | The ISG `ref frame` and `height datum` as written, null for `---` ([The reference frame](#the-reference-frame)) |
| `Covers(double longitude, double latitude, ReferenceEllipsoid datum = null)` | Whether the model holds a value there: inside its grid, no `nodata` corner |
| `GetUndulation(double longitude, double latitude, ReferenceEllipsoid datum = null)` | N above the datum at a longitude and latitude on it, m; null: the model's own `Datum` |
| `GetHeightAboveGeoid(in Planetodetic point)` | H = h − N of the point on its `Datum`, m: the orthometric height, the normal height for a quasi-geoid |
| `ToPlanetodetic(double longitude, double latitude, double heightAboveGeoid, ReferenceEllipsoid datum = null)` | The coordinates on the datum of a point given by its longitude, latitude and H: altitude H + N, the result carrying the datum |

Angles are in radians, heights in metres. A longitude not finite, a latitude not finite or outside [−π/2, π/2], a height
not finite throw `ArgumentOutOfRangeException` naming the value (any finite longitude is accepted, the rule of
[#995](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/995)); a point the model does not cover
throws `InvalidOperationException`. A model is immutable once read: one instance serves any number of threads.

## The datum

N is relative to an ellipsoid. A model's undulations are relative to its own `Datum` (WGS84 for NGA's EGM2008 grid);
the members read the datum of the coordinates they are given:

- the members that take a bare longitude and latitude (`GetUndulation`, `Covers`, `ToPlanetodetic`) read them on their
  `datum` argument, and on the model's own `Datum` when it is null: `GetUndulation(lon, lat)` is NGA's value;
- `GetHeightAboveGeoid` reads the point on its `Planetodetic.Datum`, and on the Earth's `CelestialBody.GeodeticDatum`
  when it is null ([#995](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/995)): WGS84.

So, for a model on WGS84 (NGA's EGM2008 grid among them), `GetHeightAboveGeoid(new Planetodetic(lon, lat, h))` is
`h - GetUndulation(lon, lat)`. The coordinates the library computes carry their datum. Coordinates on the ellipsoid of
the Earth's radii in `pck00011.tpc` (`ReferenceEllipsoid.Of(earth)`, the Earth's datum before #995, about 0.40 m smaller
than WGS84) state it: the same doubles lie 0.400 to 0.414 m apart on the two ellipsoids (0.408 m at Paris).

On another datum D than the model's M, N is where the normal of D at (λ, φ) meets the geoid: from the point P = (λ, φ,
0) of D read on M, N_M(λ, φ_M) − h_M(P), refined by fixed-point steps along the normal of D, within the rounding of the
body-fixed coordinates (1.9e-9 m against a bisection along the normal on WGS84, GRS80, `Of(earth)` and a sphere). The
closed form alone is off by about |N_D| Δ ε (Δ the angle between the normals, ε the slope of the geoid, up to about
3e-4): below 1e-9 m between WGS84, GRS80 and `Of(earth)`, up to about 2 cm on a sphere, where N_D reaches kilometres. On
`Of(earth)` N is 0.400 to 0.414 m above its WGS84 value. H does not depend on the datum the point is given in: the point
is read on M, H = h_M − N_M (within 1e-8 m across WGS84, GRS80, `Of(earth)` and a sphere); `ToPlanetodetic` then
`GetHeightAboveGeoid` returns H within H (1 − cos Δ), 6.8e-5 m for 12 m on a sphere.

## The grid file

The library reads the ISG format v2.0 of the International Service for the Geoid of the IAG (2020-06-25,
`isgeoid.polimi.it`, confirmed by S. Guillet, 2026-12-18): a comment section, a header between `begin_of_head` and
`end_of_head` (a keyword, `:` or `=`, a value), then one line per row of the grid. It reads:

- a grid (`data format`) of geodetic coordinates (`coord type`), in `deg` or `dms` (`coord units`; the degrees, minutes
  and seconds separated by any characters, `°` `'` `"`, `’` `”`, `′` `″`, or a Latin-1 degree sign), of undulations in
  `meters` (`data units`), ordered from north to south and west to east (`data ordering`, `N-to-S, W-to-E` or
  `N-S, W-E`, the forms of the format's examples), the values of a row separated by blanks (the format allows no tabs);
- `data type` `geoid` or `quasi-geoid`; `ref ellipsoid` WGS84 or GRS80 (`WGS 84`, `GRS 1980` and other spellings);
  `tide system` `tide-free` (or `non-tidal`), `zero-tide` or `mean-tide`; `ISG format` 2.0;
- the extent (`lat min`, `lat max`, `lon min`, `lon max`, in [−90°, 90°] and at most 360° of longitude), the steps
  (`delta lat`, `delta lon`, checked against the extent and `nrows`, `ncols`, to 1e-6° in `deg` and half a second in
  `dms`), `nodata` for the knots without a value.

An extent of `nrows` − 1 steps is a grid of nodes, the rule of the format (its Example 2); an extent of `nrows` steps a
grid of cells, its nodes the centres of the cells half a step inside (its Example 1, the same data): both read the same
values. Sparse data, projected coordinates, feet, another ordering, ellipsoid, tide system or version, a header keyword
missing or repeated, a grid of more nodes than an array holds, a data line that does not hold `ncols` numbers, more or
fewer rows than `nrows`: `FormatException` naming the line. A grid whose columns span 360° of longitude wraps, its column
of the first longitude + 360° repeated or not; one whose nodes reach a pole interpolates across it.

### EGM2008

NGA's EGM2008 geoid (the full model, degree 2190, its zeta-to-N term included, tide free, on WGS84) is published as a
2.5′ and a 1′ grid, not in ISG form. `tools/geoid_reference/geoid_measure.py isg` writes NGA's 2.5′ nodes, unchanged, as
an ISG 2.0 file over any extent at any multiple of 2.5′, from PROJ's copy of NGA's grid
(`https://cdn.proj.org/us_nga_egm08_25.tif`); the licence of NGA's EGM2008 grid: confirmed by S. Guillet, 2026-12-17.

```bash
curl -sO https://cdn.proj.org/us_nga_egm08_25.tif
pip install numpy tifffile imagecodecs
python3 tools/geoid_reference/geoid_measure.py isg us_nga_egm08_25.tif egm2008_2.5min.isg -90 90 -180 180 2.5
```

Which resolution to load, the bicubic of NGA's nodes taken every step against NGA's 2.5′ nodes in between (area
weighted; the 2.5′ grid against NGA's 1′ grid), measured by `tools/geoid_reference`:

| Grid | RMS | 99 % | Max | ISG text |
|------|-----|------|-----|----------|
| 2.5′ | 1.0 mm | 2.3 mm | 2.2 cm | about 410 MB |
| 5′ | 4.7 mm | 1.9 cm | 0.29 m | about 103 MB |
| 15′ | 5.6 cm | 0.23 m | 1.65 m | about 11 MB |
| 1° | 0.46 m | 2.0 m | 12.7 m | about 0.7 MB |

The largest errors are in the mountains and the trenches (Hawaii, the Andes, the Himalaya). For comparison, the
degree-70 geoid of the EGM2008 coefficients the library carries for the geopotential is 1.20 m RMS and 20 m at worst from
NGA's grid; the library does not offer it. The 2.5′ grid's values are held as float32 (0.1 mm against the %10.4f of the
file), 150 MB in memory.

## Interpolation

Bicubic, Catmull-Rom (Keys, a = −1/2), on the 4 × 4 nodes about the point; across a pole through the node at longitude +
180° on a global grid that reaches it, across the antimeridian on a grid that spans 360°. A cell whose stencil leaves a
regional grid or touches a `nodata` knot takes the bilinear of its four corners; a point outside the grid, or with a
`nodata` corner of non-zero weight, has no value (a node next to `nodata` is its own value). The edges of a grid are
those of its own datum: a point given on another datum on the latitude of an edge may lie outside (on the Earth's radii
in the kernels, 35° N is 1.3 cm south of WGS84's). At a node the bicubic is the node: NGA's test points of
`hsynth_WGS84` (as NRL's TrackerComponentLibrary quotes them, confirmed by S. Guillet, 2026-12-18) are read within 0.5 mm,
their digits.

## Tide systems

The geoids of the three tide systems differ by a function of the latitude (Ekman, 1989, confirmed by S. Guillet, 2026-12-18):
zero tide − tide free = k (9.9 − 29.6 sin² φ) cm and mean tide − tide free = (1 + k) (9.9 − 29.6 sin² φ) cm,
k = 0.3. EGM2008 and NGA's grid are tide free, as ITRF and GNSS coordinates conventionally are; `TideSystem` states the
system of a model, and the library converts none.

## The reference frame

`ReferenceFrame` and `HeightDatum` are the header's text, kept as written. The library converts no frame: a national
model defined on NAD83 or ETRS89, applied to ITRF or GNSS coordinates, is off by decimetres to metres; read the model's
documentation for the coordinates it expects.
