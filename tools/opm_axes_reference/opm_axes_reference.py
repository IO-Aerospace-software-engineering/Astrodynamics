#!/usr/bin/env python3
"""The covariance and the delta-V of an OPM turned between the axes it gives them in, without the library.

For each state of CASES, a random covariance in the frame of the state (fixed seed) is written in RTN (RSW), in TNW and in
the ecliptic of J2000 (SPICE's ECLIPJ2000), and one delta-V, the same components on RTN and on TNW, is turned to the frame of
the state: the values the tests of Opm.ToStateVector, CovarianceMatrix.ToStateCovariance and OpmManeuver.DeltaVIn compare
with. R = r/|r|, N = W = (r x v)/|r x v|, T (RTN) = N x R; T (TNW) = v/|v|, N (TNW) = W x T: CCSDS 502.0-B-3, the local
orbital frames, 3.2.4.11, verified on the text. The obliquity of ECLIPJ2000 is 84381.448 arcseconds (Frames Required Reading).

The states and covariances are doubles; the axes, the products and their sums are computed with 50 digits, each result
rounded once. Only the standard library.
"""
import json
import math
import random
from decimal import Decimal, getcontext

getcontext().prec = 50
MU = 3.986004418e14  # m^3/s^2, to place the states only
DELTA_V = [0.5, -12.25, 3.75]  # m/s


def cross(a, b):
    return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]


def unit(a):
    n = sum(x * x for x in a).sqrt()
    return [x / n for x in a]


def turned(axes, c):
    q = [[axes[i % 3][j % 3] if i // 3 == j // 3 else Decimal(0) for j in range(6)] for i in range(6)]
    half = [[sum(q[i][k] * c[k][m] for k in range(6)) for m in range(6)] for i in range(6)]
    return [[sum(half[i][m] * q[j][m] for m in range(6)) for j in range(6)] for i in range(6)]


def state(a, e, i, raan, aop, nu):
    """A state of these elements (m, degrees), rounded to doubles."""
    i, raan, aop, nu = (math.radians(x) for x in (i, raan, aop, nu))
    p = a * (1 - e * e)
    r, u = p / (1 + e * math.cos(nu)), aop + nu
    k = math.sqrt(MU / p)
    vx, vy = -k * (math.sin(u) + e * math.sin(aop)), k * (math.cos(u) + e * math.cos(aop))

    def place(x, y):
        return [x * math.cos(raan) - y * math.cos(i) * math.sin(raan), x * math.sin(raan) + y * math.cos(i) * math.cos(raan), y * math.sin(i)]

    return place(r * math.cos(u), r * math.sin(u)), place(vx, vy)


CASES = {
    "leo": ([-3812441.7, 5190331.25, 2201004.5], [-5211.0037, -4602.1145, 1842.0091]),
    "near-circular": state(7078137.0, 1e-6, 98.2, 40.0, 10.0, 75.0),
    "eccentric": state(26600000.0, 0.74, 63.4, 200.0, 270.0, 100.0),
    "equatorial": ([42164000.0 * math.cos(0.7), 42164000.0 * math.sin(0.7), 0.0], [-3000.0, 1900.0, 0.0]),
    "equatorial retrograde": ([6900000.0, 100000.0, 0.0], [200.0, -7700.0, 0.0]),
    "hyperbolic": ([-9000000.0, 4000000.0, -1000000.0], [-9000.0, -7000.0, 3000.0]),
}

rng = random.Random(4)
cases = []
for name, (r, v) in CASES.items():
    lower = [[rng.uniform(-1, 1) * (100.0 if i < 3 else 0.1) if j <= i else 0.0 for j in range(6)] for i in range(6)]
    covariance = [[math.fsum(lower[i][k] * lower[j][k] for k in range(6)) for j in range(6)] for i in range(6)]
    position, velocity = [Decimal(x) for x in r], [Decimal(x) for x in v]
    radial, normal, along = unit(position), unit(cross(position, velocity)), unit(velocity)
    obliquity = math.radians(84381.448 / 3600.0)
    cosine, sine = Decimal(math.cos(obliquity)), Decimal(math.sin(obliquity))
    axes = {
        "RTN": [radial, cross(normal, radial), normal],
        "TNW": [along, cross(normal, along), normal],
        "ECLIPJ2000": [[Decimal(1), Decimal(0), Decimal(0)], [Decimal(0), cosine, sine], [Decimal(0), -sine, cosine]],
    }
    exact = [[Decimal(x) for x in row] for row in covariance]
    case = {"name": name, "position": r, "velocity": v, "covariance": covariance, "delta_v_components": DELTA_V}
    for key, rows in axes.items():
        case["covariance_" + key.lower()] = [[float(x) for x in row] for row in turned(rows, exact)]
        case["delta_v_from_" + key.lower()] = [float(sum(rows[k][j] * Decimal(DELTA_V[k]) for k in range(3))) for j in range(3)]
    cases.append(case)

print(json.dumps({"units": "m, m/s, m^2, m^2/s, m^2/s^2", "cases": cases}, indent=1))
