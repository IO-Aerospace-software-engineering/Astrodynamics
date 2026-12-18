#!/usr/bin/env python3
"""The reference values of the tests of GeomagneticModel (#1001), from igrf_ref.py, the independent synthesis.

Usage: python3 -I test_values.py <igrf14coeffs.txt> > IO.Astrodynamics.Tests/Data/Igrf/igrf14_reference.txt

Lines (one per point, values at full double precision, space separated):
  G <utc date> <latitude deg> <longitude deg> <height m>   <north> <east> <down> (nT, the geodetic normal on WGS84)
  C <utc date> <colatitude deg> <longitude deg> <radius m> <x> <y> <z> (nT, the field in the body-fixed frame)
  P <utc date>                                             <g10> <g11> <h11> (nT, the dipole terms at the epoch)
The date is read as the calendar decimal year of its UTC label (choice E of the design), as GeomagneticModel does.
"""
import datetime
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import igrf_ref as R  # noqa: E402

DATES = ['1900-01-01T00:00:00', '1932-03-15T06:00:00', '1995-01-01T00:00:00', '1997-07-02T12:00:00',
         '2000-01-01T00:00:00', '2016-02-29T18:00:00', '2025-01-01T00:00:00', '2027-06-30T23:00:00',
         '2030-01-01T00:00:00']
LATITUDES = [-90.0, -89.999, -60.0, -45.0, 0.0, 30.0, 45.0, 89.999, 90.0]
LONGITUDES = [-180.0, -72.5, 0.0, 135.0, 179.999]
HEIGHTS = [0.0, 400000.0, 35786000.0]
COLATITUDES = [0.0, 1e-7, 90.0, 135.0, 180.0]
CENTRIC_LONGITUDES = [0.0, 90.0, -120.0]
RADII = [3500000.0, 6371200.0, 6771200.0, 20000000.0, 42164000.0]


def decimal_year(text):
    t = datetime.datetime.fromisoformat(text)
    start, end = datetime.datetime(t.year, 1, 1), datetime.datetime(t.year + 1, 1, 1)
    return t.year + (t - start) / (end - start)


def main():
    model = R.Igrf(sys.argv[1])
    out = sys.stdout
    for date in DATES:
        year = decimal_year(date)
        g, h = model.coefficients(year)
        out.write('P %s %r %r %r\n' % (date, g[(1, 0)], g[(1, 1)], h[(1, 1)]))
        for lat in LATITUDES:
            for lon in LONGITUDES:
                for height in HEIGHTS:
                    n, e, d = R.ned(model, year, math.radians(lat), math.radians(lon), height / 1000.0)
                    out.write('G %s %r %r %r %r %r %r\n' % (date, lat, lon, height, n, e, d))
        for colat in COLATITUDES:
            for lon in CENTRIC_LONGITUDES:
                for radius in RADII:
                    theta, phi = math.radians(colat), math.radians(lon)
                    br, bt, bp = R.field_geocentric(model, year, radius / 1000.0, theta, phi)
                    st, ct, sp, cp = math.sin(theta), math.cos(theta), math.sin(phi), math.cos(phi)
                    x = br * st * cp + bt * ct * cp - bp * sp
                    y = br * st * sp + bt * ct * sp + bp * cp
                    z = br * ct - bt * st
                    out.write('C %s %r %r %r %r %r %r\n' % (date, colat, lon, radius, x, y, z))


if __name__ == '__main__':
    main()
