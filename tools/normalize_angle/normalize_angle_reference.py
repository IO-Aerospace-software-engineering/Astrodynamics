"""References of SpecialFunctions.NormalizeAngle at 60 digits (#471): the double nearest x mod 2 pi, in [0, 2 pi).

For each double x the reference is x - 2 pi floor(x / 2 pi), evaluated with mpmath at 60 digits and rounded once to a
double. A remainder that rounds to fl(2 pi) (x in [-6.9e-16, 0) and the like) is 0, the rule of #471's choice 4, and
both zeros are +0.0. The points:

    one turn added   x in (-2 pi, 0), 8 seeded random doubles per range of the result: (0, 2), [2, 4) and [4, 2 pi);
    special values   -1e-17, -4.4e-16, -6.8e-16, -fl(2 pi), -0.0, fl(2 pi), fl(pi), -fl(pi), 1e-300;
    turns removed    7, 1000, 1e6, -1000, -1e6, 2^21 fl(2 pi) +- 1, the multiples k fl(2 pi) for k in {1, 3, -3, 1000},
                     and k fl(2 pi) + d for a few small d (one turn more or less than the quotient by fl(2 pi) gives), each double
                     once.

Each pair is printed as a C# InlineData of the shortest round-trip forms ("R"); the angles beyond 2^22 turns of
NormalizeAngleReferenceTests (1e9, -9.5e9, 1e15, and from 2^53, where the remainder of the double 2 pi is taken, 1e17,
-1e20, 2^60, 1e300, +-1.7e308) are printed by --large.

Run: python3 -I normalize_angle_reference.py (needs mpmath 1.4.1).
"""
import random

import mpmath as mp

mp.mp.dps = 60
TWO_PI_DOUBLE = 6.283185307179586


def reference(x):
    # 60 digits beyond those of the integer part, so that the turns of a large angle are removed exactly
    digits = 60 + (int(mp.log10(abs(mp.mpf(x)))) if x != 0 else 0)
    with mp.workdps(max(60, digits)):
        xm = mp.mpf(x)
        r = xm - 2 * mp.pi * mp.floor(xm / (2 * mp.pi))
        d = float(r)
    return 0.0 if d >= TWO_PI_DOUBLE else d + 0.0


def points():
    rng = random.Random(471)
    out = []
    for lo, hi in ((0.0, 2.0), (2.0, 4.0), (4.0, TWO_PI_DOUBLE)):
        n = 0
        while n < 8:
            x = -rng.uniform(TWO_PI_DOUBLE - hi, TWO_PI_DOUBLE - lo)
            if x < 0.0 and lo <= float(mp.mpf(x) + 2 * mp.pi) < hi:
                out.append(x)
                n += 1
    out += [-1e-17, -4.4e-16, -6.8e-16, -TWO_PI_DOUBLE, -0.0, TWO_PI_DOUBLE, 3.141592653589793, -3.141592653589793,
            1e-300]
    out += [7.0, 1000.0, 1e6, -1000.0, -1e6, 2.0 ** 21 * TWO_PI_DOUBLE + 1.0, -(2.0 ** 21 * TWO_PI_DOUBLE) - 1.0]
    for k in (1, 3, -3, 1000):
        out.append(k * TWO_PI_DOUBLE)
        for d in (1e-15, -1e-15, 4e-15):
            out.append(k * TWO_PI_DOUBLE + d)
    seen, unique = set(), []
    for x in out:
        key = (x, str(x)[0] == "-")
        if key not in seen:
            seen.add(key)
            unique.append(x)
    return unique


LARGE = [1e9, -9.5e9, 1e15, 1e17, -1e20, 2.0 ** 60, 1e300, 1.7e308, -1.7e308]


def main():
    import sys
    for x in (LARGE if "--large" in sys.argv else points()):
        print(f"        [InlineData({x!r}, {reference(x)!r})]")


if __name__ == "__main__":
    main()
