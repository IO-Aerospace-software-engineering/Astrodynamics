"""References of the angles of StateVector at 60 digits (#471): the node, the argument of periapsis and the true anomaly
of double states, each in [0, 2 pi).

The states: 300 of the 300 x 36 000 km HEO of #471 (e = 0.7277, i = 63.4 deg) and 300 of an orbit at e = 0.99
(q = 7000 km, i = 1 rad), each built at 60 digits from a node, an argument and a true anomaly drawn (seed 471) so that
every angle lies in (pi, 2 pi) half of the time, and rounded to doubles; the reference is then the exact angles of the
double state, at 60 digits:

    h = r x v, n = z x h, e = v x h / mu - r / |r|,
    node = atan2(n_y, n_x), argument = angle from n to e about h, true anomaly = angle from e to r about h,

each reduced to [0, 2 pi) at 60 digits and written as a double and its rest. mu is the Earth GM of gm_de440.tpc as the
library reads it (398600435507022.6). The issue's measurement: a mean error of -2.25e-16 to -2.66e-16 rad over the
angles in [pi, 2 pi) before #471, the turn of fl(2 pi) added.

Run: python3 -I state_angles_reference.py > ../../IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/StateAnglesReference/state_angles_reference.json
(needs mpmath 1.4.1; a few seconds).
"""
import json
import random

import mpmath as mp

mp.mp.dps = 60
MU = mp.mpf(398600435507022.6)


def cross(a, b):
    return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]


def dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def norm(a):
    return mp.sqrt(dot(a, a))


def angle_about(h, a, b):
    hh = [c / norm(h) for c in h]
    return mp.atan2(dot(hh, cross(a, b)), dot(a, b)) % (2 * mp.pi)


def state(a, e, inc, node, arg, nu):
    p = a * (1 - e * e)
    r = p / (1 + e * mp.cos(nu))
    cn, sn, ci, si, ca, sa = mp.cos(node), mp.sin(node), mp.cos(inc), mp.sin(inc), mp.cos(arg), mp.sin(arg)
    P = [cn * ca - sn * sa * ci, sn * ca + cn * sa * ci, sa * si]
    Q = [-cn * sa - sn * ca * ci, -sn * sa + cn * ca * ci, ca * si]
    pos = [r * (mp.cos(nu) * P[k] + mp.sin(nu) * Q[k]) for k in range(3)]
    vel = [mp.sqrt(MU / p) * (-mp.sin(nu) * P[k] + (e + mp.cos(nu)) * Q[k]) for k in range(3)]
    return [float(c) for c in pos], [float(c) for c in vel]


def exact_angles(pos, vel):
    r = [mp.mpf(c) for c in pos]
    v = [mp.mpf(c) for c in vel]
    h = cross(r, v)
    n = cross([0, 0, 1], h)
    vxh = cross(v, h)
    ev = [vxh[k] / MU - r[k] / norm(r) for k in range(3)]
    return [mp.atan2(n[1], n[0]) % (2 * mp.pi), angle_about(h, n, ev), angle_about(h, ev, r)]


def split(x):
    d = float(x)
    return [d, float(x - mp.mpf(d))]


def main():
    rng = random.Random(471)
    cases = []
    orbits = [(mp.mpf(6378136.3) + (300e3 + 36000e3) / 2, mp.mpf(0.7277), mp.mpf(63.4) * mp.pi / 180, "HEO"),
              (mp.mpf(7000e3) / (1 - mp.mpf(0.99)), mp.mpf(0.99), mp.mpf(1), "e0.99")]
    for a, e, inc, name in orbits:
        for _ in range(300):
            node, arg, nu = (mp.mpf(rng.uniform(0.01, 6.27)) for _ in range(3))
            pos, vel = state(a, e, inc, node, arg, nu)
            cases.append({"orbit": name, "position": pos, "velocity": vel,
                          "angles": [split(x) for x in exact_angles(pos, vel)]})
    lines = ",\n".join("  " + json.dumps(c) for c in cases)
    print('{"mu": ' + repr(float(MU)) + ', "cases": [\n' + lines + "\n]}")


if __name__ == "__main__":
    main()
