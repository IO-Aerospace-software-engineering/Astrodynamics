"""Reference values of the greatest 2D probability of collision when the covariance of each object is reduced by itself
(#1094, CollisionProbability.ScaledMax).

    P(s1, s2) = the Pc of collision_probability_reference.py for C2D = s1^2 C1 + s2^2 C2, C1 and C2 the covariances of the
    two objects projected on the encounter plane, s1 and s2 in [1/K, 1]; the reference is the greatest P over that square.

The maximum is found without the method of the library: every node of a grid of (ln s1, ln s2) is computed with the
integral itself, in double (Gauss-Legendre of 40 points on each part of the same split, scipy's erfc), then the grid is
centred again and shrunk around each of the best nodes that no neighbour exceeds, down to 1e-6; the value written is
that of the best point found, at 50 digits (pc_of). The error of the reference is that of its point: P is flat there, so
it is of second order in 1e-6, except on an edge of the square, which the grids reach exactly.

The rows: the encounters 001 to 005 of collision_probability_reference.py; then encounters in the plane (m, m^2): two circular
covariances, whose maximum for a small disc is at s^2 sigma^2 = m^2 / 2 (closed form, checked by the tests too); two
elongated covariances, the usual ones of two LEOs after some days, across, along and on each side of the miss; and a pair
whose sigmas are already below the best ones, the maximum then being the Pc as given. Then pairs of thin covariances of
nearly the same shape (#1121), whose sum almost alone counts: P has a long and nearly flat ridge, s1^2 + c s2^2 constant,
which a grid of (ln s1, ln s2) follows badly. Their maximum is that of a profile: for each ratio s2/s1 of a scan, the best
size by a scan and a golden section, then a golden section on the ratio around the best one; the ridge is crossed at each
ratio, never followed.

Run: python3 scaled_maximum_reference.py > scaled_maximum_reference.json (mpmath, numpy, scipy; a few seconds).
"""
import json
import math

import mpmath
import numpy as np
from mpmath import matrix, mpf
from scipy.special import erfc

import collision_probability_reference as base

NODES, WEIGHTS = np.polynomial.legendre.leggauss(40)


def fast_pc(miss, cov, radius):
    """The Pc in double, the split of disc_integral, Gauss-Legendre on each part."""
    a, b, c = cov
    major = 0.5 * (a + c + math.hypot(a - c, 2 * b))
    minor = (a * c - b * b) / major
    clip = (1e-4 * radius) ** 2
    angle = 0.5 * math.atan2(2 * b, a - c)
    x = miss[0] * math.cos(angle) + miss[1] * math.sin(angle)
    y = abs(-miss[0] * math.sin(angle) + miss[1] * math.cos(angle))
    major, minor = max(major, clip), max(minor, clip)
    s1, s2 = math.sqrt(major), math.sqrt(minor)
    points = {-math.pi / 2, 0.0, math.pi / 2}
    for k in (0, 1, -1, 2, -2, 4, -4, 8, -8, 16, -16):
        u = (k * s1 - x) / radius
        if -1 < u < 1:
            points.add(math.asin(u))
        reach = (y + k * s2) / radius
        if 0 < reach < 1:
            points.update((math.acos(reach), -math.acos(reach)))
    edges = np.array(sorted(points))
    half = 0.5 * np.diff(edges)[:, None]
    t = 0.5 * (edges[:-1] + edges[1:])[:, None] + half * NODES[None, :]
    h = radius * np.cos(t)
    along = x + radius * np.sin(t)
    value = h * np.exp(-along * along / (2 * major)) / (math.sqrt(2 * math.pi) * s1) * 0.5 * (
        erfc((y - h) / (math.sqrt(2) * s2)) - erfc((y + h) / (math.sqrt(2) * s2)))
    return float(np.sum(half * WEIGHTS[None, :] * value))


def reduced(cov1, cov2, x, y):
    w1, w2 = math.exp(2 * x), math.exp(2 * y)
    return [w1 * p + w2 * q for p, q in zip(cov1, cov2)]


def scaled_maximum(miss, cov1, cov2, radius, reduction):
    lowest = -math.log(reduction)

    def grid(xs, ys):
        return np.array([[fast_pc(miss, reduced(cov1, cov2, x, y), radius) for y in ys] for x in xs])

    axis = np.linspace(lowest, 0.0, 36)
    values = grid(axis, axis)
    padded = np.pad(values, 1, constant_values=-1.0)
    maxima = [(values[i, j], axis[i], axis[j]) for i in range(36) for j in range(36)
              if values[i, j] > 0 and values[i, j] >= padded[i:i + 3, j:j + 3].max()]
    maxima.sort(reverse=True)
    found = []
    for value, x, y in maxima[:3]:
        width = axis[1] - axis[0]
        while width > 1e-6:
            xs = np.clip(np.linspace(x - width, x + width, 7), lowest, 0.0)
            ys = np.clip(np.linspace(y - width, y + width, 7), lowest, 0.0)
            local = grid(xs, ys)
            i, j = np.unravel_index(np.argmax(local), local.shape)
            if local[i, j] > value:
                value, x, y = local[i, j], xs[i], ys[j]
                # Shrunk only once the best node is inside the local grid, which the maximum may otherwise leave
                if (i in (0, 6) and lowest < x < 0.0) or (j in (0, 6) and lowest < y < 0.0):
                    continue
            width *= 0.5
        found.append((value, x, y))
    found.sort(reverse=True)
    _, x, y = found[0]
    return at_scales(miss, cov1, cov2, radius, x, y) | {'local_maxima': [float(v) for v, _, _ in found]}


def at_scales(miss, cov1, cov2, radius, x, y):
    """The Pc at 50 digits at the logarithms (x, y) of the scales, and that of the covariances as given."""
    w1, w2 = mpmath.exp(2 * mpf(float(x))), mpmath.exp(2 * mpf(float(y)))
    cov = [w1 * mpf(p) + w2 * mpf(q) for p, q in zip(cov1, cov2)]
    return {'pc': base.pc_of(miss, cov, radius)['pc'],
            'as_given': base.pc_of(miss, [mpf(p) + mpf(q) for p, q in zip(cov1, cov2)], radius)['pc'],
            'scale1': math.exp(x), 'scale2': math.exp(y)}


def golden(function, low, high, steps):
    """The greatest value met and its argument, by a golden section of [low, high]."""
    ratio = (math.sqrt(5.0) - 1.0) / 2.0
    left, right = high - ratio * (high - low), low + ratio * (high - low)
    at_left, at_right = function(left), function(right)
    best = max((at_left, left), (at_right, right))
    for _ in range(steps):
        if at_left > at_right:
            high, right, at_right = right, left, at_left
            left = high - ratio * (high - low)
            at_left = function(left)
            best = max(best, (at_left, left))
        else:
            low, left, at_left = left, right, at_right
            right = low + ratio * (high - low)
            at_right = function(right)
            best = max(best, (at_right, right))
    return best


def profile_maximum(miss, cov1, cov2, radius, reduction):
    lowest = -math.log(reduction)

    def scales(ratio, size):
        return (size, size + ratio) if ratio < 0 else (size - ratio, size)

    def best_size(ratio):
        def pc(size):
            return fast_pc(miss, reduced(cov1, cov2, *scales(ratio, size)), radius)
        axis = np.linspace(lowest + abs(ratio), 0.0, 41)
        values = [pc(size) for size in axis]
        k = int(np.argmax(values))
        return max((values[k], axis[k]), golden(pc, axis[max(k - 1, 0)], axis[min(k + 1, 40)], 30))

    ratios = np.linspace(lowest, -lowest, 81)
    profile = [best_size(ratio) for ratio in ratios]
    k = max(range(81), key=lambda i: profile[i][0])
    value, ratio = golden(lambda r: best_size(r)[0], ratios[max(k - 1, 0)], ratios[min(k + 1, 80)], 25)
    if profile[k][0] >= value:
        value, ratio = profile[k][0], ratios[k]
    x, y = (min(max(v, lowest), 0.0) for v in scales(ratio, best_size(ratio)[1]))
    return at_scales(miss, cov1, cov2, radius, x, y) | {'local_maxima': [float(value)]}


def designed(e):
    """The miss and the two projected covariances of an encounter of the designed set, km and km^2."""
    r1, v1, r2, v2 = (base.vec(e[k]) for k in ('r1', 'v1', 'r2', 'v2'))
    zero = matrix(3, 3)
    c1, c2 = base.rtn_to_inertial(e['cov1_rtn'], r1, v1), base.rtn_to_inertial(e['cov2_rtn'], r2, v2)
    miss, p1 = base.project(r2 - r1, v2 - v1, c1 + zero)
    _, p2 = base.project(r2 - r1, v2 - v1, c2 + zero)
    return [float(m) for m in miss], [float(c) for c in p1], [float(c) for c in p2]


def elongated(major, minor, degrees):
    c, s = math.cos(math.radians(degrees)), math.sin(math.radians(degrees))
    a, b = major * major, minor * minor
    return [a * c * c + b * s * s, (a - b) * c * s, a * s * s + b * c * c]


PLANE = [
    ('two circular covariances', (1000.0, 0.0), [4.0e6, 0.0, 4.0e6], [9.0e6, 0.0, 9.0e6], 10.0),
    ('two LEOs after some days, both along-track sigmas 20 km', (120.0, 0.0), elongated(2.0e4, 60.0, 35.0),
     elongated(1.5e4, 150.0, -40.0), 10.0),
    ('a long miss along one of the sigmas', (14500.0, 0.0), elongated(2.0e4, 60.0, 3.0), elongated(1.5e4, 150.0, 70.0), 10.0),
    ('one covariance on each side of the miss', (800.0, 0.0), elongated(5.0e3, 20.0, 8.0), elongated(5.0e3, 20.0, -7.0), 10.0),
    ('sigmas below the best ones', (1000.0, 0.0), [1.0e4, 0.0, 1.0e4], [4.0e4, 0.0, 2.25e4], 10.0),
]

RIDGE = [
    ('the same shape within 0.02 deg', (350.0, -60.0), elongated(2.0e4, 100.0, -4.0), elongated(2.0e4, 100.0, -3.98), 10.0),
    ('the same shape within 0.05 deg, one covariance smaller', (350.0, -60.0), elongated(2.0e4, 100.0, -4.0),
     elongated(6.0e3, 30.0, -3.95), 10.0),
    ('the same shape within 0.01 deg', (260.0, 0.0), elongated(2.0e4, 100.0, -4.0), elongated(1.5e4, 75.0, -3.99), 10.0),
    ('exactly the same shape', (350.0, -60.0), elongated(2.0e4, 100.0, -4.0), [0.25 * v for v in elongated(2.0e4, 100.0, -4.0)], 10.0),
]


def main():
    doc = {'generated_by': 'tools/collision_probability/scaled_maximum_reference.py, mpmath ' + mpmath.__version__,
           'units': 'encounters: km, km^2; plane: m, m^2', 'encounters': [], 'plane': []}
    for e in base.ENCOUNTERS[:5]:
        miss, cov1, cov2 = designed(e)
        doc['encounters'].append({'name': e['name'], 'reduction': 1000.0,
                                  'maximum': scaled_maximum(miss, cov1, cov2, e['hbr'], 1000.0)})
    for rows, search in ((PLANE, scaled_maximum), (RIDGE, profile_maximum)):
        for name, miss, cov1, cov2, radius in rows:
            for reduction in (1000.0, 3.0):
                doc['plane'].append({'name': name, 'miss': list(miss), 'cov1': cov1, 'cov2': cov2, 'hbr': radius,
                                     'reduction': reduction, 'maximum': search(miss, cov1, cov2, radius, reduction)})
    print(json.dumps(doc, indent=1))


if __name__ == '__main__':
    main()
