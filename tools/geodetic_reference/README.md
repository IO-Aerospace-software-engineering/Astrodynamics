# Geodetic reference harness

A small C program that produces the reference values of the geodetic (planetodetic) coordinates used to check
`Planetocentric.ToPlanetodetic` and `Planetodetic.ToPlanetocentric`
([#411](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/411)). It is a developer tool, run by
hand; the build and the test suite never run it. What it prints is committed as a JSON data file.

It calls two independent implementations, both already vendored, so no download is needed:

- CSPICE N0067 (`external-lib/cspice.a`): `georec_c` (geodetic to body-fixed Cartesian) and `recgeo_c` (back);
- IAU SOFA, release 2023-10-11 (`external-lib/sofa-src`): `iauGd2gce` and `iauGc2gde`, the latter after T. Fukushima,
  "Transformation from Cartesian to geodetic coordinates accelerated by Halley's method", *J. Geodesy* 79, 689–693,
  2006.

The grid: the Earth, Mars and the Moon with the radii of `pck00011.tpc` (the Moon a sphere), and the prolate comet
103P/Hartley 2 (1000041, radii 0.34, 0.34 and 1.16 km, f = −2.41); 6 longitudes; 16 latitudes, the poles and 1e-3°
from them included; 10 altitudes from −5 km to 384 400 km (depths below a tenth of the smaller radius left out, where
the geodetic coordinates of a point are not unique): 3744 points. For each point, the Cartesian position from both
libraries, and the geodetic coordinates computed back from the SPICE position by both; SOFA rejects a negative
flattening, so the comet has SPICE only. Then 292 points inside the evolute of the meridian ellipse, near the centre
(from 0 to half the equatorial radius), with their SPICE geodetic coordinates and the position SPICE gives back from
them, and the exact geodetic coordinates of each, those of the nearest foot point on the meridian ellipse, computed in
binary128 (`__float128`, libquadmath) by the bisection of D. Eberly, "Distance from a point to an ellipse, an ellipsoid,
or a hyperellipsoid", Geometric Tools (2013, revised 2020), its case of the ellipse (confirmed by S. Guillet, 2026-10-24); the one of
positive latitude where two foot points tie, on the equatorial disc and at the centre.

Build and run from the repository root:

```bash
gcc -O2 -I external-lib/includeLinux -I external-lib/sofa-src \
    tools/geodetic_reference/geodetic_ref.c external-lib/sofa-src/*.c external-lib/cspice.a -lquadmath -lm -o geodetic_ref
./geodetic_ref > geodetic_reference.json
```

Measured on 2026-10-19 (Linux, gcc), over the 2880 points:

| Comparison | Largest departure |
|---|---|
| Cartesian position, SPICE against SOFA | 4.4e-16 relative |
| Geodetic latitude, SPICE against SOFA | 3.3e-16 rad from −5 km to 5 km; 1.3e-11 rad at 800 km and 1.5e-10 rad at 35 786 km, both on Mars at 51.6° (SOFA's single Halley step) |
| Altitude, SPICE against SOFA | 1.2e-7 m (at 384 400 km) |
| SPICE round trip, geodetic to Cartesian and back | 5.6e-16 rad, 1.2e-7 m (at 384 400 km); 1.0e-15 rad on the prolate comet |
| SPICE inside the evolute, recgeo_c then georec_c | 1.9e-12 of the equatorial radius |
| SPICE inside the evolute, against the nearest foot point in binary128 (2026-10-20) | latitude 2.4e-10 rad (the Earth and Mars, 1e-3° of geocentric latitude), altitude 4.1e-16 of the equatorial radius |

Three more programs give the reference values of the unit tests that the conversions change. Build each the same way,
with `external-lib/cspice.a` alone:

| Program | What it prints | Consumed by |
|---|---|---|
| `dss13_topo.c` | The Moon from DSS-13 in `DSS-13_TOPO` (`earth_topo_201023.tf`, built on the WGS84 spheroid), the frame of the kernel site (#690), and in the frame of the geodetic coordinates of the station at J2000 on the `pck00011` ellipsoid, that of a site built from them; the angles of the Sun and of the Moon to that zenith, the ellipsoid normal of the illumination angles; the geodetic coordinates of the station | `SiteTests.GetHorizontalCoordinates*`, `SiteTests.Illumination*` |
| `iod_observations.c` | A reference orbit (two-body, `prop2b_c`, GM of `gm_de440.tpc`) seen from the site of the COBE observations (University of Maryland) on the `pck00011` ellipsoid, turned from ITRF93 to J2000 (`earth_latest_high_prec.bpc`): the site positions and the geometric right ascension, declination and range (`recrad_c`) at the three epochs of the test, then at 90, 45 and 22.5 s from the middle one | `InitialOrbitDeterminationTests.FromTheExactSite*` |
| `reclat_recgeo_edges.c` (also `-lquadmath`) | CSPICE `reclat_c` and `recgeo_c` on the pck00011 Earth, and the exact planetocentric and geodetic latitudes and altitude in binary128 (Bowring's fixed point), at the centre, on the polar axis with signed zeros, on the branch cut of the longitude, for components whose squares overflow or underflow (4 points) and at colatitudes from 0.3 rad to 1e-16 rad at 0, 400, 35 786 and 384 400 km (140 points, [#777](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/777)) | `ReclatRecgeoEdgeTests` (`Data/GeodeticReference/reclat_recgeo_edges.txt`) |
| `test_values_ref.c` | `recgeo_c` of the planetocentric point of `PlanetocentricTests`, `georec_c` and `reclat_c` of the geodetic point of `PlanetodeticTests`, and the geodetic coordinates of the sub-Moon point at J2000 TDB with the kernels of the CLI tests | `PlanetocentricTests.ToPlanetodetic`, `PlanetodeticTests.ToPlanetocentric`, `EphemerisTests.SubPointPlanetodetic` |

The kernel site DSS-13 agrees with `DSS-13_TOPO` to 1.6e-16 rad (117.89631808999324°, 2000-01-01, #690); before 11.0.0
it took the frame of its coordinates at J2000 on `pck00011` (117.89632135112616°), up to 6.5e-6° away in azimuth, the
plate motion between J2000 and 2020-10-23 and the difference between the two ellipsoids (9.5e-7° in the latitude of
the station). A site built from these coordinates still takes their frame.

`datum_ref.c` (#995, CSPICE alone, `external-lib/cspice.a`) measures the geodetic datum of the Earth: one geodetic
triplet put on the `pck00011` ellipsoid, WGS84 and GRS80 (the distance, its vertical and horizontal parts and the
first-order closed form ∂P/∂a Δa + ∂P/∂f Δf), one point read on two ellipsoids (latitude and altitude), the 17 DSN
stations of `earth_topo_201023.tf` from the WGS84 coordinates of its comments against `earthstns_itrf93_201023.bsp` at
2020-10-23 TDB, and the round trip WGS84 → position → `recgeo_c` on `pck00011` → `georec_c` on `pck00011`. Its output
of 2026-12-16 (Linux, gcc) is `datum_reference.txt`:

| Measurement | Value |
|---|---|
| One triplet, `pck00011` against WGS84 | 0.400 m (equator) to 0.414 m (pole), vertical; horizontal at most 1.4 cm (45°); the same at 0, 400 km and 35 786 km |
| First-order closed form against `georec_c` | within 7.3e-9 m |
| One triplet, GRS80 against WGS84 | at most 1.2e-4 m |
| One point, latitude on `pck00011` minus on WGS84 | at most 2.24e-9 rad (1.4 cm on the ground) |
| DSN stations from their WGS84 coordinates, against the station SPK | at most 2.85e-6 m on WGS84; 0.4050 to 0.4062 m on `pck00011` |
| Round trip through the `pck00011` ellipsoid | at most 2.4e-8 m (1332 points) |

`datum_test_ref.c` (#995, CSPICE alone) gives the reference values of `ReferenceEllipsoidTests` and `GeodeticDatumTests`
(`Data/GeodeticReference/datum_test_reference.txt`): `georec_c` and `recgeo_c` on WGS84 and GRS80 at the poles, the
equator, the polar axis and near the poles, at 0 m, 400 km and 35 786 km; `gfposc_c` GEODETIC ALTITUDE of the Moon from
the Earth in ITRF93 with `BODY399_RADII` of `pck00011` and of WGS84 put in the pool by `pdpool_c` (the datum of the
search), and of LRO above the Moon with its radii and with a sphere of 1738.4 km. Build and run it as `datum_ref.c`.
