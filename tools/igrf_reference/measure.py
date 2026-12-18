#!/usr/bin/env python3
"""The measurements of the design of #1001, M1 to M6 (M7, the cost, is igrf_cost.c).

Usage: python3 -I measure.py <dir>, <dir> holding igrf14coeffs.txt, and, for M1, pyigrf_tests.txt and bgs.txt (see
README.md). Each measurement prints its figures.
"""
import datetime
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import igrf_ref as R  # noqa: E402

d2r = math.radians


def m1_references(model, directory):
    """The reference against pyIGRF's published test values (0.01 nT) and BGS's web calculator (1 nT)."""
    worst = 0.0
    for line in open(os.path.join(directory, 'pyigrf_tests.txt')):
        date, _, radius, colat, lon, x, y, z = (float(v) for v in line.split())
        got = R.ned(model, date, d2r(90 - colat), d2r(lon), radius, geodetic=False)
        worst = max(worst, max(abs(a - b) for a, b in zip(got, (x, y, z))))
    print('M1 pyIGRF test values (12, geocentric, 1900 to 2030): max |dX|, |dY|, |dZ| = %.3f nT' % worst)
    w_b = w_d = w_i = 0.0
    for line in open(os.path.join(directory, 'bgs.txt')):
        p = line.split()
        lat, lon, alt = float(p[0]), float(p[1]), float(p[2])
        day = datetime.date.fromisoformat(p[3])
        first, next_first = datetime.date(day.year, 1, 1), datetime.date(day.year + 1, 1, 1)
        year = day.year + (day - first).days / (next_first - first).days  # calendar decimal year (choice E)
        ref = [float(v) for v in p[4:10]]
        x, y, z = R.ned(model, year, d2r(lat), d2r(lon), alt)
        dec, inc, _, f = R.elements(x, y, z)
        w_b = max(w_b, abs(x - ref[0]), abs(y - ref[1]), abs(z - ref[2]), abs(f - ref[5]))
        w_d = max(w_d, abs((dec - ref[3] + 180) % 360 - 180))
        w_i = max(w_i, abs(inc - ref[4]))
    print('M1 BGS calculator (22 points, poles and 4 mid-year dates included): max %.2f nT, D %.4f deg, I %.4f deg' % (w_b, w_d, w_i))


def m2_datum_and_local_frame(model):
    """The geodetic datum of the input (WGS84 against pck00011) and the local frame of the components."""
    a_p, f_p = 6378.1366, (6378.1366 - 6356.7519) / 6378.1366
    worst_datum = worst_frame = (0.0, ())
    for lat in range(-90, 91, 5):
        for lon in range(-180, 180, 15):
            for h in (0, 400, 1000):
                w = R.ned(model, 2025.0, d2r(lat), d2r(lon), h)
                p = R.ned(model, 2025.0, d2r(lat), d2r(lon), h, a=a_p, f=f_p)
                worst_datum = max(worst_datum, (math.dist(w, p), (lat, lon, h)))
                r, theta, _ = R.geodetic_to_geocentric(h, d2r(lat))
                br, bt, bp = R.field_geocentric(model, 2025.0, r, theta, d2r(lon))
                worst_frame = max(worst_frame, (math.dist(w, (-bt, bp, -br)), (lat, lon, h)))
    print('M2 same geodetic triplet on WGS84 and on pck00011: max |dB| = %.4f nT at %s' % worst_datum)
    print('M2 one point, NED on the geodetic normal against the geocentric radial: max |dB| = %.1f nT at %s' % worst_frame)
    for lon in (0, 90):
        print('M2 north pole along the meridian %d: N, E, D =' % lon,
              ' '.join('%.2f' % v for v in R.ned(model, 2025.0, d2r(90), d2r(lon), 0)),
              '; 1e-9 rad off the pole:',
              ' '.join('%.2f' % v for v in R.ned(model, 2025.0, d2r(90) - 1e-9, d2r(lon), 0)))


def m3_time(model):
    """The largest secular variation, and the decimal year conventions."""
    best = (0.0, ())
    for year in [1902.5 + 5 * k for k in range(26)] + [2027.0]:
        for lat in range(-90, 91, 10):
            for lon in range(-180, 180, 20):
                s = R.ned(model, year, d2r(lat), d2r(lon), 0, sv=True)
                best = max(best, (math.sqrt(sum(c * c for c in s)), (year, lat, lon)))
    print('M3 largest |dB/dt| at the surface, 1900 to 2030: %.1f nT/year at %s' % best)

    def calendar(t):
        start, end = datetime.datetime(t.year, 1, 1), datetime.datetime(t.year + 1, 1, 1)
        return t.year + (t - start).total_seconds() / (end - start).total_seconds()

    def julian(t, tt_minus_utc):
        return 2000.0 + ((t - datetime.datetime(2000, 1, 1, 12)).total_seconds() + tt_minus_utc) / 86400 / 365.25

    worst, at, t = 0.0, None, datetime.datetime(1900, 1, 1)
    while t < datetime.datetime(2030, 1, 1):
        d = abs(calendar(t) - julian(t, 69.184 if t.year > 2016 else 42.184 if t.year > 1972 else 32.184))
        if d > worst:
            worst, at = d, t
        t += datetime.timedelta(hours=7)
    print('M3 calendar decimal year of UTC against the Julian epoch of TT: max %.3f days (%s), %.2f nT at the largest rate'
          % (worst * 365.25, at, worst * best[0]))
    print('M3 UTC against TT (69.184 s): %.1e nT at the largest rate' % (69.184 / 86400 / 365.25 * best[0]))


def m4_dipole(model):
    """The centred dipole of the epoch: B0, the boreal geomagnetic pole, the moment."""
    for year in (1900.0, 1950.0, 2000.0, 2020.0, 2025.0, 2030.0):
        g, h = model.coefficients(year)
        g10, g11, h11 = g[(1, 0)], g[(1, 1)], h[(1, 1)]
        b0 = math.sqrt(g10 ** 2 + g11 ** 2 + h11 ** 2)
        print('M4 %.1f: B0 %.1f nT, boreal pole %.3f N %.3f E, moment %.4e A m2'
              % (year, b0, 90 - math.degrees(math.acos(-g10 / b0)), math.degrees(math.atan2(-h11, -g11)),
                 1e7 * 6371.2e3 ** 3 * b0 * 1e-9))


def m5_frame():
    """The Earth-fixed frame: ITRF93 against the ITRS, 8.7 mas (docs/reference/frames.md#the-itrs)."""
    angle = 8.7e-3 / 3600 * math.pi / 180
    print('M5 a rotation of 8.7 mas of a 65 000 nT field: %.4f nT' % (angle * 65000))


def m6_south_atlantic_anomaly(model):
    """|B| along an ISS-like circular orbit (420 km, 51.64 deg) over a day, sampled every second."""
    mu, a, inc, raan, we, year = 398600.4418, 6378.137 + 420, d2r(51.64), 0.3, 7.2921150e-5, 2025.5
    n = math.sqrt(mu / a ** 3)

    def magnitude(t):
        u = n * t
        x = a * (math.cos(raan) * math.cos(u) - math.sin(raan) * math.sin(u) * math.cos(inc))
        y = a * (math.sin(raan) * math.cos(u) + math.cos(raan) * math.sin(u) * math.cos(inc))
        z = a * math.sin(u) * math.sin(inc)
        th = we * t
        xf, yf = math.cos(th) * x + math.sin(th) * y, -math.sin(th) * x + math.cos(th) * y
        r = math.sqrt(xf * xf + yf * yf + z * z)
        b = R.field_geocentric(model, year + t / 86400 / 365.25, r, math.acos(z / r), math.atan2(yf, xf))
        return math.sqrt(sum(c * c for c in b))

    values = [magnitude(float(t)) for t in range(86401)]
    extremes = [t for t in range(1, 86400) if (values[t] - values[t - 1]) * (values[t + 1] - values[t]) <= 0]
    gaps = sorted(b - a_ for a_, b in zip(extremes, extremes[1:]))
    print('M6 |B| from %.0f to %.0f nT; %d extremes, the shortest time between two %d s, the median %d s'
          % (min(values), max(values), len(extremes), gaps[0], gaps[len(gaps) // 2]))
    for threshold in (22000, 23000, 25000):
        lengths, start = [], None
        for t, v in enumerate(values):
            if v < threshold and start is None:
                start = t
            elif v >= threshold and start is not None:
                lengths.append(t - start)
                start = None
        print('M6 below %d nT: %d windows, from %d s to %d s' % (threshold, len(lengths), min(lengths), max(lengths)))


if __name__ == '__main__':
    directory = sys.argv[1]
    igrf = R.Igrf(os.path.join(directory, 'igrf14coeffs.txt'))
    m1_references(igrf, directory)
    m2_datum_and_local_frame(igrf)
    m3_time(igrf)
    m4_dipole(igrf)
    m5_frame()
    m6_south_atlantic_anomaly(igrf)
