"""References of the time to the phase of a phasing maneuver, at 50 digits, for the tests of #756.

PhasingManeuver computes, from the period t1 of the spacecraft's orbit, the phase dtheta of the target ahead of it and
the eccentricity e, the time the spacecraft takes from its periapsis to the true anomaly dtheta,

    E = 2 atan(sqrt((1 - e) / (1 + e)) tan(dtheta / 2)),  t = t1 / (2 pi) (E - e sin E),

Kepler's equation from the periapsis, and the period of the phasing orbit of N revolutions, t2 = t1 - t / N. Near
the periapsis at e -> 1, E - e sin E cancels (#484). For the doubles t1, dtheta and e that the tests give the library,
the reference is t and t2 of those doubles at 50 digits (the principal value of the arctangent, E in (-pi, pi), as the library takes it): the inputs are doubles, so
the reference is exact for them and measures the computation alone.

The points:

    e       0.1, 0.3, 0.4999999999999999 (below the band of the rewritten form, kept bit for bit), 0.5, 0.7, 0.9, 0.99,
            0.999, 0.9999, 0.99999, 0.999999 (an ellipse, e <= 1 - 1e-6: a phasing maneuver needs a period);
    dtheta  1e-6, 1e-3, 0.1, 1, 2, pi - 1e-2, 4, 6, 2 pi - 1e-3 rad;
    t1      5400 s and 86164 s; N 1 and 3.

Each value is written in its shortest round-trip form ("R"), a double, and its rest to the 50-digit value.

Run: python3 -I phasing_time_reference.py > ../../IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/KeplerEquationReference/phasing_time_reference.json
(needs mpmath 1.4.1; a second or so).
"""
import json
import math

import mpmath as mp

mp.mp.dps = 50

ECCENTRICITIES = [0.1, 0.3, 0.4999999999999999, 0.5, 0.7, 0.9, 0.99, 0.999, 0.9999, 0.99999, 0.999999]
PHASES = [1e-6, 1e-3, 0.1, 1.0, 2.0, math.pi - 1e-2, 4.0, 6.0, 2 * math.pi - 1e-3]
PERIODS = [5400.0, 86164.0]
REVOLUTIONS = [1, 3]


def pair(x):
    hi = float(x)
    return [hi, float(x - mp.mpf(hi))]


def main():
    cases = []
    for e in ECCENTRICITIES:
        for phase in PHASES:
            for t1 in PERIODS:
                me, mphase, mt1 = mp.mpf(e), mp.mpf(phase), mp.mpf(t1)
                anomaly = 2 * mp.atan(mp.sqrt((1 - me) / (1 + me)) * mp.tan(mphase / 2))
                t = mt1 / (2 * mp.pi) * (anomaly - me * mp.sin(anomaly))
                for n in REVOLUTIONS:
                    cases.append({'e': e, 'phase': phase, 't1': t1, 'n': n, 't': pair(t), 't2': pair(mt1 - t / n)})
    print(json.dumps({'cases': cases}, indent=1))


if __name__ == '__main__':
    main()
