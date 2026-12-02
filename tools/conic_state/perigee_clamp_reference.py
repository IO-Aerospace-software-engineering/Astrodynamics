"""References of the perigee constraint of the TLE fit, at 50 digits, for the tests of #757.

The equinoctial fit of a TLE (MeanElementsConverter) keeps the perigee of each iterate above rp_min = R + 120 km. From
the corrected semi-latus rectum P and the eccentricity e (e^2 = F^2 + G^2 clamped to 0.999999, so e <= 0.9999995), it
computes

    a = P / (1 - e^2),  rp = a (1 - e),

and, when rp < rp_min, raises the orbit at the same e to a_req = rp_min / (1 - e), P = a_req (1 - e^2). Near e = 1,
1 - e e keeps the rounding of e e divided by 1 - e^2 (#472: 1.1e-11 relative at e = 0.999999). For the doubles P, e and
rp_min the tests give the library, the reference is, at 50 digits, a = P / (1 - e^2) of those doubles when the perigee
is above rp_min, and P = a_req (1 - e^2) of the double a_req = fl(rp_min / (1 - e)) the library computes (an IEEE
division, which Python's float arithmetic computes alike) when it is below: the inputs are doubles, so the reference is
exact for them and measures the computation alone.

The points:

    e       0, 0.1, 0.3, 0.4999999999999999 (below the band 0.5 <= e <= 2 of the product without cancellation, kept bit
            for bit), 0.5, 0.7, 0.9, 0.99, 0.999, 0.9999, 0.99999, 0.999999, 0.9999995 (the clamp of e);
    rp_min  6498136.6 m (the Earth's 6378136.6 m and 120 km) and 3516200 m (the Moon's 1737400 m, 1778.8 km above);
    P       the perigee at rp_min times 0.5 (the constraint raises the orbit) and times 2 (it does not), P = f rp_min (1 + e).

Each value is written in its shortest round-trip form ("R"), a double, and its rest to the 50-digit value.

Run: python3 -I perigee_clamp_reference.py > ../../IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/ConicStateReference/perigee_clamp_reference.json
(needs mpmath 1.4.1; a second or so).
"""
import json

import mpmath as mp

mp.mp.dps = 50

ECCENTRICITIES = [0.0, 0.1, 0.3, 0.4999999999999999, 0.5, 0.7, 0.9, 0.99, 0.999, 0.9999, 0.99999, 0.999999, 0.9999995]
MINIMA = [6498136.6, 3516200.0]
FACTORS = [0.5, 2.0]


def pair(x):
    hi = float(x)
    return [hi, float(x - mp.mpf(hi))]


def main():
    cases = []
    for e in ECCENTRICITIES:
        for minimum in MINIMA:
            for factor in FACTORS:
                p = factor * minimum * (1.0 + e)
                me = mp.mpf(e)
                raised = factor < 1.0
                if raised:
                    required = minimum / (1.0 - e)
                    expected_p, expected_a = mp.mpf(required) * (1 - me * me), mp.mpf(required)
                else:
                    expected_p, expected_a = mp.mpf(p), mp.mpf(p) / (1 - me * me)
                cases.append({'e': e, 'minimum': minimum, 'p': p, 'raised': raised, 'expectedP': pair(expected_p),
                              'expectedA': pair(expected_a)})
    print(json.dumps({'cases': cases}, indent=1))


if __name__ == '__main__':
    main()
