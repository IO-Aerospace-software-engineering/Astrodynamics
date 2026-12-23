#!/usr/bin/env python3
"""The covariance of a state turned between the axes an OPM gives it in, without the library.

A random covariance in the frame of the state (fixed seed) is written in RTN, RSW and TNW by the rotations below, the
values the tests of Opm.ToStateVector compare with. R = r/|r|, N = W = (r x v)/|r x v|, T (RTN) = N x R; T (TNW) = v/|v|,
N (TNW) = W x T: CCSDS 502.0-B-3, the local orbital frames, to be verified by S. Guillet. Only the standard library.
"""
import math
import random

R = [-3812441.7, 5190331.25, 2201004.5]  # m
V = [-5211.0037, -4602.1145, 1842.0091]  # m/s


def cross(a, b):
    return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]


def unit(a):
    n = math.sqrt(math.fsum(x * x for x in a))
    return [x / n for x in a]


def turned(axes, c):
    q = [[axes[i % 3][j % 3] if i // 3 == j // 3 else 0.0 for j in range(6)] for i in range(6)]
    return [[math.fsum(q[i][k] * c[k][m] * q[j][m] for k in range(6) for m in range(6)) for j in range(6)] for i in range(6)]


radial, normal, along = unit(R), unit(cross(R, V)), unit(V)
AXES = {"RTN": [radial, cross(normal, radial), normal], "TNW": [along, cross(normal, along), normal]}

random.seed(4)
L = [[random.uniform(-1, 1) * (100.0 if i < 3 else 0.1) if j <= i else 0.0 for j in range(6)] for i in range(6)]
C = [[math.fsum(L[i][k] * L[j][k] for k in range(6)) for j in range(6)] for i in range(6)]

for name, c in [("frame of the state", C)] + [(n, turned(a, C)) for n, a in AXES.items()]:
    print(f"{name}: lower triangle (m, m/s), then the standard deviations")
    for i in range(6):
        print("  " + " ".join(f"{c[i][j]!r}" for j in range(i + 1)))
    print("  sigma " + " ".join(f"{math.sqrt(c[i][i])!r}" for i in range(6)))
