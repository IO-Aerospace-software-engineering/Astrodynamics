#!/usr/bin/env python3
"""The covariance and the delta-V of an OPM turned between the axes it gives them in, without the library.

For each state of CASES, a random covariance in the frame of the state (fixed seed) is written in RTN (RSW), in TNW and in
the ecliptic of J2000 (SPICE's ECLIPJ2000), and one delta-V, the same components on RTN and on TNW, is turned to the frame of
the state: the values the tests of Opm.ToStateVector, CovarianceMatrix.ToStateCovariance and OpmManeuver.DeltaVIn compare
with. R = r/|r|, N = W = (r x v)/|r x v|, T (RTN) = N x R; T (TNW) = v/|v|, N (TNW) = W x T: CCSDS 502.0-B-3, the local
orbital frames, 3.2.4.11, verified on the text. The obliquity of ECLIPJ2000 is 84381.448 arcseconds (Frames Required Reading).

The same covariance is also written on RSW and TNW as they turn (RSW_ROTATING, TNW_ROTATING), its velocity terms relative to
the turning axes, their rate the central difference of the axes along the two-body orbit. The standard error gives that rate
and its distance from the closed form of the library, which must be below 1e-15.

The states and covariances are doubles; the axes, the products and their sums are computed with 50 digits, each result
rounded once. Only the standard library.
"""
import json
import math
import random
import sys
from decimal import Decimal, getcontext

getcontext().prec = 50
MU = 3.986004418e14  # m^3/s^2, to place the states only
GM = Decimal("3.9860043550702266e14")  # m^3/s^2, BODY399_GM of gm_de440.tpc: the two-body motion that turns the axes
STEP = Decimal("1e-6")  # s, of the differences of the axes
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


def local_axes(r, v):
    """The rows of RTN (RSW) and of TNW."""
    radial, normal, along = unit(r), unit(cross(r, v)), unit(v)
    return {"RSW": [radial, cross(normal, radial), normal], "TNW": [along, cross(normal, along), normal]}


def moved(r, v, h):
    """The state after h seconds of two-body motion: one step of Runge-Kutta 4, its error of order h^5."""
    def rate(y):
        d = sum(x * x for x in y[:3]).sqrt() ** 3
        return y[3:] + [-GM * x / d for x in y[:3]]

    y = r + v
    k1 = rate(y)
    k2 = rate([a + h / 2 * b for a, b in zip(y, k1)])
    k3 = rate([a + h / 2 * b for a, b in zip(y, k2)])
    k4 = rate([a + h * b for a, b in zip(y, k3)])
    y = [a + h / 6 * (b + 2 * c + 2 * d + e) for a, b, c, d, e in zip(y, k1, k2, k3, k4)]
    return y[:3], y[3:]


def rotating(key, r, v, c):
    """A covariance on the axes as they turn: p = Q dr and its rate u = Q dv + dQ/dt dr, dQ/dt by the central difference of the
    axes along the two-body orbit, no closed form of their rate. Also the rate about the third axis, to compare with it."""
    q = local_axes(r, v)[key]
    after, before = local_axes(*moved(r, v, STEP))[key], local_axes(*moved(r, v, -STEP))[key]
    dq = [[(a - b) / (2 * STEP) for a, b in zip(x, y)] for x, y in zip(after, before)]
    m = [q[i] + [Decimal(0)] * 3 for i in range(3)] + [dq[i] + q[i] for i in range(3)]
    half = [[sum(m[i][k] * c[k][j] for k in range(6)) for j in range(6)] for i in range(6)]
    return [[sum(half[i][k] * m[j][k] for k in range(6)) for j in range(6)] for i in range(6)], sum(a * b for a, b in zip(dq[0], q[1]))


def state(a, e, i, raan, aop, nu, mu=MU):
    """A state of these elements (m, degrees), rounded to doubles."""
    i, raan, aop, nu = (math.radians(x) for x in (i, raan, aop, nu))
    p = a * (1 - e * e)
    r, u = p / (1 + e * math.cos(nu)), aop + nu
    k = math.sqrt(mu / p)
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
    "circular": state(7000000.0, 0.0, 51.6, 40.0, 0.0, 75.0, float(GM)),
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
    h, r2, v2 = sum(x * x for x in cross(position, velocity)).sqrt(), sum(x * x for x in position), sum(x * x for x in velocity)
    for key, closed in {"RSW": h / r2, "TNW": GM * h / (r2.sqrt() ** 3 * v2)}.items():
        terms, rate = rotating(key, position, velocity, exact)
        case["covariance_" + key.lower() + "_rotating"] = [[float(x) for x in row] for row in terms]
        # The closed forms of the library, against the difference of the axes (the truncation of which is some 1e-18)
        assert abs(rate / closed - 1) < Decimal("1e-15"), (name, key, rate, closed)
        print(f"{name}, {key}: {float(rate):.6e} rad/s, closed form within {float(abs(rate / closed - 1)):.1e}", file=sys.stderr)
    cases.append(case)

print(json.dumps({"units": "m, m/s, m^2, m^2/s, m^2/s^2", "cases": cases}, indent=1))
