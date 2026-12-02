"""References of the illumination search of a site (#654): the incidence of the Sun measured from the geodetic normal at
the site's planetodetic coordinates, the normal of the library's search for every site, and gfilum at points above the
ellipsoid, whose normal is that of surfnm at the point.

The incidence of a site is the angle between the direction of the Sun from the site and the geodetic normal
(cos lat cos lon, cos lat sin lon, sin lat) at its planetodetic coordinates on the ellipsoid of pck00011 (the equatorial
radius and the flattening (a - c) / a), fixed in ITRF93 and rotated to J2000 at the epoch (pxform):
  - DSS-13 as a site of the kernels (399013): its coordinates are those of its position at J2000 TDB (recgeo of spkpos
    399013 in ITRF93, as the library computes them), the Sun seen from it by spkezr in J2000 with the correction of the
    search: incidence > 90 deg without correction, < 90.8 deg and < 96 deg with LT+S (Site.FindDayWindows at 0.8 and
    6 deg), > 60 deg with CN+S;
  - points given by their coordinates (a site built from them): georec(lon, lat, altitude), the Sun seen from the point
    by spkcpo (observer fixed in ITRF93, centre 399), without correction: the longitude of DSS-13 at the latitude of
    DSS-13 at 1.071 and 5 km, at latitudes 0 deg (1.071 km), 35 and 60 deg (1.071, 10 and 100 km) and 89 deg (100 km),
    incidence > 90 deg, and > 113.27 deg at 89 deg, where the Sun stays below the horizon (the middle of its range over
    the day).
Each edge is the root of the incidence minus the threshold between two samples 60 s apart, bisected to the spacing of
the doubles of the epoch (1.2e-7 s), finer than the 1 us of the library's search; no extreme of the incidence lies within
the threshold of these searches.

gfilum (method ELLIPSOID, observer 399013, no correction, gfstol 1e-9) at the same points, for the points that
kernel_search_reference.json does not hold: its normal is that of surfnm at the point, tilted from the geodetic normal by
atan(k tan lat) - lat, k = (N (1 - e^2) + h) / ((1 - e^2) (N + h)), N the radius of curvature in the prime vertical; the
script checks that tilt against surfnm at every point.

Search window 2023-12-15 00:05 TDB to 2023-12-16 00:05 TDB. Each entry is "<label>": a list of [start, end] in TDB
seconds from J2000.

Run from this directory (needs spiceypy, CSPICE N0067):
  python3 -I site_illumination_reference.py
It writes IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/GeometryReference/site_illumination_reference.json.
"""
import json
import math
import os

import spiceypy as sp

HERE = os.path.dirname(os.path.abspath(__file__))
TESTS = os.path.join(HERE, '..', '..', 'IO.Astrodynamics.Net', 'IO.Astrodynamics.Tests', 'Data')
OUT = os.path.join(TESTS, 'GeometryReference', 'site_illumination_reference.json')
EXTENSIONS = ('.tls', '.bsp', '.tpc', '.bpc', '.tf', '.ker')
STEP = 60.0


def load_directory(path):
    for f in sorted(os.listdir(path)):
        if os.path.splitext(f)[1] in EXTENSIONS:
            sp.furnsh(os.path.join(path, f))


def geodetic_normal(lon, lat):
    return [math.cos(lat) * math.cos(lon), math.cos(lat) * math.sin(lon), math.sin(lat)]


def incidence(source, normal_itrf93, et):
    return sp.vsep(source, sp.mxv(sp.pxform('ITRF93', 'J2000', et), normal_itrf93))


def bisect(g, lo, hi):
    """The root of g between lo and hi, to the spacing of the doubles of the epoch."""
    glo = g(lo)
    for _ in range(64):
        mid = 0.5 * (lo + hi)
        if mid <= lo or mid >= hi:
            break
        gm = g(mid)
        if (gm > 0.0) == (glo > 0.0):
            lo, glo = mid, gm
        else:
            hi = mid
    return 0.5 * (lo + hi)


def windows(g, relate, first, last):
    """The windows where g > 0 (relate '>') or g < 0 (relate '<') over [first, last], g = incidence - threshold."""
    n = int(round((last - first) / STEP))
    epochs = [first + STEP * i for i in range(n)] + [last]
    sign = 1.0 if relate == '>' else -1.0
    values = [sign * g(t) for t in epochs]
    result, start = [], first if values[0] > 0.0 else None
    for i in range(1, len(epochs)):
        if (values[i - 1] > 0.0) != (values[i] > 0.0):
            root = bisect(g, epochs[i - 1], epochs[i])
            if values[i] > 0.0:
                start = root
            else:
                result.append([start, root])
                start = None
    if start is not None:
        result.append([start, last])
    return result


def gfilum(point, relate, angle, first, last):
    cnfine = sp.cell_double(2)
    sp.wninsd(first, last, cnfine)
    result = sp.cell_double(2000)
    sp.gfilum('ELLIPSOID', 'INCIDENCE', '399', '10', 'ITRF93', 'NONE', '399013', point, relate, angle, 0.0, STEP, 1000, cnfine,
              result)
    return [list(sp.wnfetd(result, i)) for i in range(sp.wncard(result))]


def main():
    load_directory(os.path.join(TESTS, 'SolarSystem'))
    sp.gfstol(1e-9)
    radii = sp.bodvcd(399, 'RADII', 3)[1]
    a, c = radii[0], radii[2]
    f = (a - c) / a
    e2 = 1.0 - (c / a) ** 2
    first, last = sp.str2et('2023-12-15 00:05:00 TDB'), sp.str2et('2023-12-16 00:05:00 TDB')
    half_pi = math.pi / 2.0
    ref = {}

    dss13 = sp.spkpos('399013', 0.0, 'ITRF93', 'NONE', '399')[0]
    lon, lat, _ = sp.recgeo(dss13, a, f)
    normal = geodetic_normal(lon, lat)
    for label, abcorr, relate, angle in (('> 90 deg NONE', 'NONE', '>', half_pi),
                                         ('< 90.8 deg LT+S', 'LT+S', '<', half_pi + math.radians(0.8)),
                                         ('< 96 deg LT+S', 'LT+S', '<', half_pi + math.radians(6.0)),
                                         ('> 60 deg CN+S', 'CN+S', '>', math.radians(60.0))):
        def g(et, abcorr=abcorr, angle=angle):
            return incidence(sp.spkezr('10', et, 'J2000', abcorr, '399013')[0][:3], normal, et) - angle

        ref[f'dss13_sun_incidence {label} geodetic'] = windows(g, relate, first, last)

    points = [('dss13 1071 m', lat, 1.071), ('dss13 5000 m', lat, 5.0), ('lat 0 1071 m', 0.0, 1.071)]
    points += [(f'lat {d} {km * 1000.0:.0f} m', math.radians(d), km) for d in (35, 60) for km in (1.071, 10.0, 100.0)]
    points += [('lat 89 100000 m', math.radians(89.0), 100.0)]
    for label, latitude, km in points:
        point = sp.georec(lon, latitude, km, a, f)
        normal = geodetic_normal(lon, latitude)
        n = a / math.sqrt(1.0 - e2 * math.sin(latitude) ** 2)
        k = (n * (1.0 - e2) + km) / ((1.0 - e2) * (n + km))
        tilt = math.atan(k * math.tan(latitude)) - latitude
        measured = sp.vsep(normal, sp.surfnm(a, a, c, point))
        assert abs(measured - abs(tilt)) < 1e-12, (label, measured, tilt)
        angle = math.radians(113.27) if latitude > math.radians(80.0) else half_pi
        threshold = '113.27' if latitude > math.radians(80.0) else '90'

        def g(et, point=point, normal=normal, angle=angle):
            source = sp.spkcpo('10', et, 'J2000', 'OBSERVER', 'NONE', point, '399', 'ITRF93')[0][:3]
            return incidence(source, normal, et) - angle

        key = f'point_sun_incidence {label} > {threshold} deg NONE'
        ref[f'{key} geodetic'] = windows(g, '>', first, last)
        ref[f'{key} gfilum'] = gfilum(point, '>', angle, first, last)
        print(f'{label}: tilt {math.degrees(tilt) * 3600.0:.6f} arcsec')

    with open(OUT, 'w', newline='\n') as out:
        out.write('{\n' + ',\n'.join(f'  {json.dumps(k)}: [' + ', '.join(f'[{s!r}, {e!r}]' for s, e in v) + ']'
                                     for k, v in ref.items()) + '\n}\n')
    for k, v in ref.items():
        print(f'{k}: {len(v)} windows')


if __name__ == '__main__':
    main()
