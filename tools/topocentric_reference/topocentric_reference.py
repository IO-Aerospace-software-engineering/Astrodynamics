"""References of the topocentric states of a site (#997): the East-North-Up and North-East-Down states of a target seen
from a site, and the range rate.

1. Axes. SPICE's topocentric frames (DSS-13_TOPO of earth_topo_201023.tf, the convention of the library's SiteFrame) are
   X north, Y west, Z zenith. The script builds the East-North-Up basis from the geodetic longitude and latitude of the
   station (the frame kernel's comment, on the WGS84 spheroid), independently of the frame kernel:
     e = (-sin lon, cos lon, 0), n = (-sin lat cos lon, -sin lat sin lon, cos lat), u = (cos lat cos lon, cos lat sin lon, sin lat)
   in EARTH_FIXED (ITRF93), applies it to the state spkezr gives in J2000 from DSS-13 turned to ITRF93 at t by sxform (a
   frame fixed in ITRF93, so the velocity turns by the same constant rotation), and compares it with ENU = (-y, x, z) and NED = (x, -y, -z) of the
   state spkezr gives in DSS-13_TOPO. It checks the same at points of the equator and the poles, the TK frame of the
   library's frame kernel template (axes 3, 2, 3, angles -lon, -(pi/2 - lat), 180 deg; SiteFrameTemplate.tf) against
   the analytic basis.
2. Range rate. r . v / |r| of the state spkezr gives, for every correction, in DSS-13_TOPO and in J2000 (the range rate
   does not depend on the frame: a rotating frame adds w x r to the velocity, normal to r), against the derivative of
   the range |spkpos| by the central difference of order 4 (Richardson of steps h and 2 h, h = 64 s for the Moon and 8 s for LRO, STEPS); and the velocity of
   spkezr's apparent state against the derivative of its apparent position, by the same difference.

Targets: the Moon (301) and LRO (-85), the latter in lunar orbit, about 1.6 km/s about the Moon, at 2023-12-20 TDB.

3. References of the tests (in m and m/s, TDB seconds from J2000):
   - DSS-13, a site of the kernels: the East-North-Up state of the Moon and of LRO, the WGS84 basis of 1. applied to the
     state turned to ITRF93 at t (independent of the frame kernel), and the range rate r . v / |r| of spkezr's state in
     DSS-13_TOPO;
   - sites given by their coordinates on the ellipsoid of pck00011 (as the library places a site given by its
     coordinates, its geodetic default for the Earth): the equator at longitudes 0 and 90 deg, the north pole at
     longitudes 0 and 120 deg, the south pole at longitude 0 (altitude 0), and G (longitude -117 deg, latitude 34 deg,
     altitude 1000 m, the site of tools/light_time_reference): the state of spkcpo_c (observer fixed in ITRF93 at
     georec_c of the coordinates, output frame ITRF93, locus OBSERVER) projected on the analytic East-North-Up basis of
     the coordinates, and the range, azimuth, elevation and their rates of azlcpo_c (ELLIPSOID, azimuth clockwise from
     the north, elevation positive up), an independent range rate, except at the poles, where azlcpo_c defines no north
     (SPICE(DEPENDENTVECTORS)) and the range rate is r . v / |r| of spkcpo_c's state;
   for the corrections NONE, LT, LT+S, CN+S, XLT and XCN+S at the three epochs.

Run from this directory (needs spiceypy, CSPICE N0067):
  python3 -I topocentric_reference.py [--datum pck|wgs84]
--datum gives the datum of the sites given by their coordinates: pck, the ellipsoid of pck00011 (the default), or
wgs84, whose radii the script also puts in the kernel pool for azlcpo_c, which reads its zenith from them.
It prints the figures and writes
IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/TopocentricReference/topocentric_reference.json.
"""
import json
import math
import os
import sys

import numpy as np
import spiceypy as sp

HERE = os.path.dirname(os.path.abspath(__file__))
DATA = os.path.join(HERE, '..', '..', 'IO.Astrodynamics.Net', 'IO.Astrodynamics.Tests', 'Data')
EXTENSIONS = ('.tls', '.bsp', '.tpc', '.bpc', '.tf', '.ker')
CORRECTIONS = ('NONE', 'LT', 'LT+S', 'CN', 'CN+S', 'XLT', 'XLT+S', 'XCN+S')

OUT = os.path.join(DATA, 'TopocentricReference', 'topocentric_reference.json')
# The datum of the sites given by their coordinates (--datum pck|wgs84): the Earth's geodetic default of the library,
# pck00011's ellipsoid before #995 made it WGS84 (decided by S. Guillet, 2026-12-17)
DATUM = sys.argv[sys.argv.index('--datum') + 1] if '--datum' in sys.argv else 'pck'
WGS84_A_KM = 6378.137
WGS84_INVERSE_FLATTENING = 298.257223563
DATES = ('2023-12-20 00:00:00 TDB', '2023-12-20 06:00:00 TDB', '2023-12-20 12:00:00 TDB')
TEST_CORRECTIONS = ('NONE', 'LT', 'LT+S', 'CN+S', 'XLT', 'XCN+S')

# DSS-13 on the WGS84 spheroid, the comment of DSS-13_TOPO in earth_topo_201023.tf
DSS13_LON = math.radians(-116.7944627147624)
DSS13_LAT = math.radians(35.2471635434595)


def load_directory(path):
    for f in sorted(os.listdir(path)):
        if os.path.splitext(f)[1] in EXTENSIONS:
            sp.furnsh(os.path.join(path, f))


def enu_basis(lon, lat):
    """Rows e, n, u in the body-fixed frame."""
    return np.array([
        [-math.sin(lon), math.cos(lon), 0.0],
        [-math.sin(lat) * math.cos(lon), -math.sin(lat) * math.sin(lon), math.cos(lat)],
        [math.cos(lat) * math.cos(lon), math.cos(lat) * math.sin(lon), math.sin(lat)]])


def enu_of_topo(v):
    return np.array([-v[1], v[0], v[2]])


def ned_of_topo(v):
    return np.array([v[0], -v[1], -v[2]])


def ned_of_enu(v):
    return np.array([v[1], v[0], -v[2]])


def template_topo_to_fixed(lon, lat):
    """The rotation from the TK frame of SiteFrameTemplate.tf to the body-fixed frame: TKFRAME angles
    (-lon, -(pi/2 - lat), pi) about the axes (3, 2, 3), eul2m(angle1, angle2, angle3, 3, 2, 3), which is
    pxform(frame, relative frame) of a TK frame of ANGLES (checked against pxform('DSS-13_TOPO', 'EARTH_FIXED') of the
    kernel's angles, 0.0)."""
    return np.array(sp.eul2m(-lon, -(math.pi / 2 - lat), math.pi, 3, 2, 3))


def range_rate(state):
    r = np.array(state[:3])
    v = np.array(state[3:])
    return float(np.dot(r, v) / np.linalg.norm(r))


# The step of the central differences per target: with a light-time correction spkpos reads the target at the double
# t - lt, whose rounding (1.2e-7 s at 2023) moves a target at 30 km/s from the SSB by about 3.6 mm, so a difference over
# 1 s reads about 2 mm/s of noise, falling as 1/h; the steps are long enough to bring it below 1e-5 m/s and short enough
# for the truncation of the order-4 difference
STEPS = {'MOON': 64.0, 'LRO': 8.0}


def range_derivative(target, et, frame, corr, observer):
    def rng(t):
        return float(np.linalg.norm(sp.spkpos(target, t, frame, corr, observer)[0]))

    def central(h):
        return (rng(et + h) - rng(et - h)) / (2 * h)

    h = STEPS[target]
    return (4 * central(h) - central(2 * h)) / 3


def velocity_minus_position_derivative(target, et, frame, corr, observer):
    """|v - dp/dt| of spkezr's state, dp/dt by the same central difference of order 4: SPICE's velocity of an apparent
    state against the derivative of its apparent position."""
    def pos(t):
        return np.array(sp.spkpos(target, t, frame, corr, observer)[0])

    def central(h):
        return (pos(et + h) - pos(et - h)) / (2 * h)

    v = np.array(sp.spkezr(target, et, frame, corr, observer)[0][3:])
    h = STEPS[target]
    return float(np.linalg.norm(v - (4 * central(h) - central(2 * h)) / 3))


def main():
    load_directory(os.path.join(DATA, 'SolarSystem'))
    load_directory(os.path.join(DATA, 'LRO'))
    out = {'axes': {}, 'rangeRate': {}, 'coordinateSites': {}}

    # 1. The axes of DSS-13_TOPO against the ENU basis of the station's WGS84 coordinates
    basis = enu_basis(DSS13_LON, DSS13_LAT)
    worst_pos = worst_vel = worst_ned = worst_angle = 0.0
    for target in ('MOON', 'LRO'):
        for date in ('2023-12-20 00:00:00 TDB', '2023-12-20 06:00:00 TDB', '2023-12-20 12:00:00 TDB'):
            et = sp.str2et(date)
            for corr in CORRECTIONS:
                topo = np.array(sp.spkezr(target, et, 'DSS-13_TOPO', corr, 'DSS-13')[0])
                # Rotated to ITRF93 at t: spkezr in ITRF93 with a correction would evaluate the frame at t - lt of its
                # centre, the Earth's, 21 ms from DSS-13 (1.55e-6 rad), while DSS-13_TOPO is centred on the observer
                j2000 = np.array(sp.spkezr(target, et, 'J2000', corr, 'DSS-13')[0])
                fixed = np.array(sp.sxform('J2000', 'ITRF93', et)) @ j2000
                enu_ref_p, enu_ref_v = basis @ fixed[:3], basis @ fixed[3:]
                enu_p, enu_v = enu_of_topo(topo[:3]), enu_of_topo(topo[3:])
                ned_p = ned_of_topo(topo[:3])
                rel_p = np.linalg.norm(enu_p - enu_ref_p) / np.linalg.norm(enu_ref_p)
                rel_v = np.linalg.norm(enu_v - enu_ref_v) / np.linalg.norm(enu_ref_v)
                ang = math.atan2(float(np.linalg.norm(np.cross(enu_p, enu_ref_p))), float(np.dot(enu_p, enu_ref_p)))
                worst_angle = max(worst_angle, ang)
                worst_pos, worst_vel = max(worst_pos, rel_p), max(worst_vel, rel_v)
                # NED from ENU by its own permutation, exact
                worst_ned = max(worst_ned, float(np.max(np.abs(ned_p - ned_of_enu(enu_p)))))
                out['axes'][f'{target} {date} {corr}'] = {
                    'topo': topo.tolist(), 'enu': np.concatenate([enu_p, enu_v]).tolist(),
                    'ned': np.concatenate([ned_p, ned_of_topo(topo[3:])]).tolist(),
                    'enuFromWgs84Basis': np.concatenate([enu_ref_p, enu_ref_v]).tolist()}
    print(f'DSS-13_TOPO permuted vs ENU basis of the WGS84 coordinates: position {worst_pos:.3e} relative, '
          f'velocity {worst_vel:.3e} relative, angle {worst_angle:.3e} rad; NED vs ENU permuted {worst_ned:.1e} m')
    out['axesWorst'] = {'positionRelative': worst_pos, 'velocityRelative': worst_vel, 'angle': worst_angle}

    # The frame of the library's template at the equator, the poles and DSS-13: north, west, zenith
    worst_template = 0.0
    for name, lon, lat in (('equator lon 0', 0.0, 0.0), ('equator lon 90', math.pi / 2, 0.0),
                           ('north pole lon 0', 0.0, math.pi / 2), ('north pole lon 120', math.radians(120), math.pi / 2),
                           ('south pole lon 0', 0.0, -math.pi / 2), ('DSS-13', DSS13_LON, DSS13_LAT)):
        m = template_topo_to_fixed(lon, lat)  # columns: the topocentric axes in the body-fixed frame
        e, n, u = enu_basis(lon, lat)
        d = max(np.max(np.abs(m[:, 0] - n)), np.max(np.abs(m[:, 1] + e)), np.max(np.abs(m[:, 2] - u)))
        worst_template = max(worst_template, float(d))
        out['coordinateSites'][name] = {'lon': lon, 'lat': lat, 'xNorth': m[:, 0].tolist(), 'yWest': m[:, 1].tolist(),
                                        'zZenith': m[:, 2].tolist(), 'maxDeviationFromNorthWestUp': float(d)}
    print(f'template TK frame vs (n, -e, u) at the equator, the poles and DSS-13: {worst_template:.1e}')

    # 2. Range rate against the derivative of the range
    for target in ('MOON', 'LRO'):
        for date in ('2023-12-20 00:00:00 TDB', '2023-12-20 06:00:00 TDB', '2023-12-20 12:00:00 TDB'):
            et = sp.str2et(date)
            for corr in CORRECTIONS:
                topo = sp.spkezr(target, et, 'DSS-13_TOPO', corr, 'DSS-13')[0]
                j2000 = sp.spkezr(target, et, 'J2000', corr, 'DSS-13')[0]
                rr_topo, rr_j2000 = range_rate(topo), range_rate(j2000)
                deriv = range_derivative(target, et, 'J2000', corr, 'DSS-13')
                out['rangeRate'][f'{target} {date} {corr}'] = {
                    'topo': rr_topo, 'j2000': rr_j2000, 'derivativeOfRange': deriv,
                    'topoMinusJ2000': rr_topo - rr_j2000, 'topoMinusDerivative': rr_topo - deriv,
                    'velocityMinusPositionDerivative': velocity_minus_position_derivative(target, et, 'J2000', corr, 'DSS-13')}
    # SPICE's km and km/s, printed in m/s
    for target in ('MOON', 'LRO'):
        for corr in CORRECTIONS:
            rows = [v for k, v in out['rangeRate'].items() if k.startswith(target + ' ') and k.endswith(' ' + corr)]
            print(f'{target:4s} {corr:6s} range rate: |topo - J2000| <= {1e3 * max(abs(r["topoMinusJ2000"]) for r in rows):.1e} m/s, '
                  f'|topo - d|r|/dt| <= {1e3 * max(abs(r["topoMinusDerivative"]) for r in rows):.1e} m/s, '
                  f'|v - dp/dt| <= {1e3 * max(r["velocityMinusPositionDerivative"] for r in rows):.1e} m/s, '
                  f'|rr| from {1e3 * min(abs(r["topo"]) for r in rows):.1f} to {1e3 * max(abs(r["topo"]) for r in rows):.1f} m/s')

    tests = test_references()
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, 'w') as f:
        json.dump(tests, f, indent=1)
        f.write('\n')


def test_references():
    """The references of TopocentricStateTests, in m, m/s and rad."""
    if DATUM == 'wgs84':
        re, flattening = WGS84_A_KM, 1.0 / WGS84_INVERSE_FLATTENING
        # azlcpo_c takes its zenith from the radii of the pool (ELLIPSOID): the pool given the datum's, so that the
        # zenith is the geodetic normal of the coordinates on that datum, as the library's site frame
        sp.pdpool('BODY399_RADII', [re, re, re * (1.0 - flattening)])
    else:
        radii = sp.bodvrd('EARTH', 'RADII', 3)[1]
        re, flattening = radii[0], (radii[0] - radii[2]) / radii[0]
    sites = [('equator lon 0', 0.0, 0.0, 0.0), ('equator lon 90', 90.0, 0.0, 0.0), ('north pole lon 0', 0.0, 90.0, 0.0),
             ('north pole lon 120', 120.0, 90.0, 0.0), ('south pole lon 0', 0.0, -90.0, 0.0), ('G', -117.0, 34.0, 1000.0)]
    kernel_basis = enu_basis(DSS13_LON, DSS13_LAT)
    kernel_rows, coordinate_rows = [], []
    worst_rr = 0.0
    for target in ('MOON', 'LRO'):
        for date in DATES:
            et = sp.str2et(date)
            for corr in TEST_CORRECTIONS:
                topo = np.array(sp.spkezr(target, et, 'DSS-13_TOPO', corr, 'DSS-13')[0]) * 1e3
                fixed = np.array(sp.sxform('J2000', 'ITRF93', et)) @ (np.array(sp.spkezr(target, et, 'J2000', corr, 'DSS-13')[0]) * 1e3)
                kernel_rows.append({'target': target, 'et': et, 'aberration': corr,
                                    'enu': np.concatenate([kernel_basis @ fixed[:3], kernel_basis @ fixed[3:]]).tolist(),
                                    'rangeRate': range_rate(topo)})
                for name, lon_deg, lat_deg, alt in sites:
                    lon, lat = math.radians(lon_deg), math.radians(lat_deg)
                    obspos = sp.georec(lon, lat, alt / 1e3, re, flattening)
                    state = np.array(sp.spkcpo(target, et, 'ITRF93', 'OBSERVER', corr, obspos, 'EARTH', 'ITRF93')[0]) * 1e3
                    basis = enu_basis(lon, lat)
                    row = {'site': name, 'longitude': lon, 'latitude': lat, 'altitude': alt, 'target': target, 'et': et,
                           'aberration': corr, 'enu': np.concatenate([basis @ state[:3], basis @ state[3:]]).tolist(),
                           'rangeRate': range_rate(state)}
                    if abs(lat_deg) < 90.0:
                        # azlcpo defines no north at a pole (SPICE(DEPENDENTVECTORS)): there the range rate of spkcpo's state
                        azl = np.array(sp.azlcpo('ELLIPSOID', target, et, corr, False, True, obspos, 'EARTH', 'ITRF93')[0])
                        worst_rr = max(worst_rr, abs(range_rate(state) - azl[3] * 1e3))
                        row.update({'range': azl[0] * 1e3, 'azimuth': azl[1], 'elevation': azl[2], 'rangeRate': azl[3] * 1e3})
                    coordinate_rows.append(row)
    print(f'sites from coordinates: r . v / |r| of spkcpo against the range rate of azlcpo <= {worst_rr:.1e} m/s')
    return {'datum': DATUM, 'equatorialRadius': re * 1e3, 'flattening': flattening, 'kernelSite': kernel_rows,
            'coordinateSites': coordinate_rows}


if __name__ == '__main__':
    main()
