"""References of the perigee radius of a state and of its round trip through Keplerian elements, at 50 digits, for #758.

For each case, the state is the conic state of q, e and nu (i = 0.2, node 0.3 and argument 0.4 rad, as the tests of
#472), computed with mpmath at 50 digits and rounded to doubles: those doubles are the input of the test, a
StateVector. Of that double state exactly, at 50 digits, the reference gives

    h = r x v,  p = |h|^2 / mu,  e = |(v x h) / mu - r / |r||,  q = p / (1 + e),  a = -mu / (2 xi),  xi = |v|^2 / 2 - mu / |r|,

the semi-latus rectum, eccentricity, perigee radius and semi-major axis of the conic of the double state (D. A. Vallado,
Fundamentals of Astrodynamics and Applications, 4th ed., 2013, algorithm 9 RV2COE; confirmed by S. Guillet,
2026-11-15). The inputs are doubles, so the reference is exact for them and measures the computation alone; the
reference of the round trip state -> ToKeplerianElements() -> ToStateVector() is the input state itself. mu is the Earth
GM of gm_de440.tpc as the library reads it (CSPICE bodvcd_c, km^3/s^2, times 1e9 in doubles; 398600435507022.6).

The points:

    e   below 0.5 (0.1, 0.3, 0.4999999999999999), the band of the products 0.5 <= e <= 2 (0.5, 0.7, 0.9, 0.99,
        0.999 to 0.999999, 0.9999985, 1.0000015, 1.000002 to 1.001, 1.01, 1.5, 2), its edge above (2.0000000000000004)
        and beyond (3); the near-parabolic band |e - 1| < 1e-6 (0.9999995, 1, 1.0000005), where the perigee radius was
        already h^2 / (mu (1 + e)) (#459);
    q   7000 km and 42164 km;
    nu  for an ellipse 0.5, 1, 2 and 3, after the periapsis; for an open orbit 0 and +-f nu_inf, f in
        {0.5, 0.9, 0.99}, nu_inf = acos(-1/e). An ellipse before its periapsis is left out: its mean anomaly, held in
        [0, 2pi), lies there within (1 - e)^(3/2) of 2pi, whose rounding, 4.4e-16 rad, dnu/dM ~ (1 - e)^(-3/2) amplifies
        (1e-7 of |r| at e = 0.9999985, nu = -1): the representation of the angle, not the conversion of #758.

Each value is written in its shortest round-trip form ("R"), a double, and its rest to the 50-digit value, so that an
error of the order of an ulp is measured without the rounding of the reference.

Run: python3 -I state_round_trip_reference.py > ../../IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/ConicStateReference/state_round_trip_reference.json
(needs mpmath 1.4.1; a second or so).
"""
import json
import math

import mpmath as mp

mp.mp.dps = 50

MU = 398600435507022.6
I, NODE, ARGUMENT = 0.2, 0.3, 0.4
PERIGEES = [7000000.0, 42164000.0]
ECCENTRICITIES = [0.1, 0.3, 0.4999999999999999, 0.5, 0.7, 0.9, 0.99, 0.999, 0.9999, 0.99999, 0.999999, 0.9999985,
                  0.9999995, 1.0, 1.0000005, 1.0000015, 1.000002, 1.00001, 1.0001, 1.001, 1.01, 1.5, 2.0,
                  2.0000000000000004, 3.0]


def pair(x):
    hi = float(x)
    return [hi, float(x - mp.mpf(hi))]


def rotation():
    co, so, ci, si, cw, sw = (mp.cos(NODE), mp.sin(NODE), mp.cos(I), mp.sin(I), mp.cos(ARGUMENT), mp.sin(ARGUMENT))
    px = [co * cw - so * sw * ci, so * cw + co * sw * ci, sw * si]
    py = [-co * sw - so * cw * ci, -so * sw + co * cw * ci, cw * si]
    return px, py


def state(q, e, nu):
    q, e, nu = mp.mpf(q), mp.mpf(e), mp.mpf(nu)
    p = q * (1 + e)
    px, py = rotation()
    r = p / (1 + e * mp.cos(nu))
    x, y = r * mp.cos(nu), r * mp.sin(nu)
    w = mp.sqrt(MU / p)
    vx, vy = -w * mp.sin(nu), w * (e + mp.cos(nu))
    pos = [float(x * px[k] + y * py[k]) for k in range(3)]
    vel = [float(vx * px[k] + vy * py[k]) for k in range(3)]
    return pos, vel


def cross(a, b):
    return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]


def norm(a):
    return mp.sqrt(sum(c * c for c in a))


def conic(pos, vel):
    r = [mp.mpf(c) for c in pos]
    v = [mp.mpf(c) for c in vel]
    mu = mp.mpf(MU)
    h = cross(r, v)
    p = sum(c * c for c in h) / mu
    vh = cross(v, h)
    rn = norm(r)
    e = norm([vh[k] / mu - r[k] / rn for k in range(3)])
    xi = sum(c * c for c in v) / 2 - mu / rn
    return p, e, p / (1 + e), -mu / (2 * xi)


def anomalies(e):
    if e < 1:
        return [0.5, 1.0, 2.0, 3.0]
    nu_inf = math.acos(-1.0 / e)
    out = [0.0]
    for f in [0.5, 0.9, 0.99]:
        out += [f * nu_inf, -f * nu_inf]
    return out


def main():
    cases = []
    for q in PERIGEES:
        for e in ECCENTRICITIES:
            for nu in anomalies(e):
                pos, vel = state(q, e, nu)
                p, ecc, perigee, a = conic(pos, vel)
                cases.append({'q0': q, 'e0': e, 'nu': nu, 'r': pos, 'v': vel, 'p': pair(p), 'e': pair(ecc),
                              'q': pair(perigee), 'a': pair(a)})
    print(json.dumps({'mu': MU, 'cases': cases}, indent=1))


if __name__ == '__main__':
    main()
