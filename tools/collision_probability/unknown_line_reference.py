"""Reference value of the greatest probability of collision when the uncertainty of one object alone is known, where the date of
the line counts (CollisionProbability.FrisbeeMax), on the Omitron encounter without gravity.

    P(s, L) = integral of Pc(q) exp(-(q/L)^2 / 2) / (L sqrt(2 pi)) dq

q moves the unknown object along the line that goes, at the date s, from its place to that of the known one (q = 1); its orbit
moves with it, so its velocity turns as its place does, by the same rotation about the center. Pc(q) is then the probability of the
straight encounter of the two, the density of the known uncertainty at the center of the disc times its area: the radius is 2 cm for
sigmas of meters. The reference is the greatest P over the dates and the lengths L.

With the velocity left as it is ("fixed"), every line of a straight encounter gives the same greatest value, which is Frisbee's:
the check of the quadrature. With the velocity turned ("turned"), the value depends on the date: the states of this encounter are
7 km from the center, so some meters turn the velocity by more than a thousandth.

Run: python3 unknown_line_reference.py (numpy, scipy; a few seconds).
"""
import numpy as np
from scipy.optimize import minimize, minimize_scalar

RADIUS = 0.02
KNOWN = np.array([[44.5757544811362, 81.6751751052616, -67.8687662707124],
                  [81.6751751052616, 158.4534029561630, -128.6169216448570],
                  [-67.8687662707124, -128.6169216448580, 105.4905425627010]])
R1 = np.array([378.39559, 4305.721887, 5752.767554])
V1 = np.array([2.360800244, 5.580331936, -4.322349039])
R2 = np.array([374.5180598, 4307.560983, 5751.130418])
V2 = np.array([-5.388125081, -3.946827739, 3.322820358])


def turned(a, b, v):
    """v turned by the rotation that takes the direction of a to that of b."""
    a, b = a / np.linalg.norm(a), b / np.linalg.norm(b)
    k, c = np.cross(a, b), a @ b
    return v * c + np.cross(k, v) + k * (k @ v) / (1.0 + c)


def straight(q, s, turn):
    """The probability of the encounter once the unknown object is moved by q along the line of the date s."""
    known, unknown = R1 + V1 * s, R2 + V2 * s
    velocity = turned(unknown, known, V2) if turn else V2
    r = R2 + q * (known - velocity * s - R2) - R1
    v = V2 + q * (velocity - V2) - V1
    z = v / np.linalg.norm(v)
    x = np.cross(z, [0.3, 0.5, 0.8])
    x /= np.linalg.norm(x)
    plane = np.array([x, np.cross(z, x)])
    covariance, miss = plane @ KNOWN @ plane.T, plane @ r
    return RADIUS ** 2 / 2.0 / np.sqrt(np.linalg.det(covariance)) * np.exp(-0.5 * miss @ np.linalg.solve(covariance, miss))


def along_the_line(s, logarithm, turn):
    length = np.exp(logarithm)
    q = np.linspace(-9.0 * length, 9.0 * length, 401)
    values = np.array([straight(x, s, turn) for x in q])
    return (values * np.exp(-0.5 * (q / length) ** 2)).sum() * (q[1] - q[0]) / length / np.sqrt(2.0 * np.pi)


if __name__ == "__main__":
    for turn in (False, True):
        for s in (0.0, 1.0, 2.0, 4.0, 8.0):
            best = minimize_scalar(lambda x: -along_the_line(s, x, turn), bounds=(-1.5, 0.5), method="bounded", options={"xatol": 1e-4})
            print("turned" if turn else "fixed ", f"{s:5.1f} s, ln L {best.x:7.4f}: {-best.fun:.6e}")
    best = minimize(lambda x: -along_the_line(x[0], x[1], True) * 1.0e5, [2.0, -0.35], method="Nelder-Mead",
                    options={"xatol": 1e-4, "fatol": 1e-7})
    print(f"the greatest: {-best.fun * 1.0e-5:.6e} at {best.x[0]:.3f} s, ln L {best.x[1]:.4f}")
