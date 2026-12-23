#!/usr/bin/env python3
"""Two-body orbits with burns of a given delta-V at given dates, without the library.

For each case: the state at a start date, burns at dates in UTC, TT, TAI or TDB, their components on the ICRF, on RTN or on
TNW, and an end date. The output gives each delta-V on the ICRF, the state after each burn and at the end, the fuel and the
duration of each burn and the fraction of it before the impulse, and the covariance at the end, the burns held fixed.

- Motion: Kepler's problem in universal variables (Stumpff functions), over the TT seconds between the dates about the Earth
  and the TDB seconds elsewhere, the time arguments the library integrates over.
- Dates: TT = TAI + 32.184 s, TAI = UTC + the leap seconds of LEAPS; TDB - TT = 0.001658 sin(g + 0.0167 sin(g)),
  g = 357.528 + 35999.05 T degrees, the series the library documents; that of the leapseconds kernel is within 1.1e-6 s of it.
- Axes: R = r/|r|, N = W = (r x v)/|r x v|, T (RTN) = N x R; T (TNW) = v/|v|, N (TNW) = W x T.
- Burn: the rocket equation; the lead is the centroid of the acceleration F/(m0 - q t), 1/x + 1/ln(1 - x) with x the mass
  fraction burned.
- Covariance: Phi P Phi^T, Phi the central difference of the final state, each delta-V held at its nominal vector.

Everything is computed with 50 digits and rounded once. Only the standard library.
"""
import datetime
import json
from decimal import Decimal as D, getcontext

getcontext().prec = 50
G0 = D("9.80665")
GMS = {"EARTH": D("3.9860043550702266e14"), "MARS": D("4.282837362069909e13")}  # m^3/s^2, gm_de440.tpc
ISP, FLOW, MASS = D(300), D("0.5"), D(1000)
LEAPS = [("2015-07-01", 36), ("2017-01-01", 37)]
J2000 = datetime.datetime(2000, 1, 1, 12)


def seconds(label):
    """The seconds from 2000-01-01T12:00:00 of a label, and 1 for a second 60, read as the second before plus one."""
    whole, _, fraction = label.partition(".")
    leap = whole.endswith(":60")
    if leap:
        whole = whole[:-2] + "59"
    delta = datetime.datetime.fromisoformat(whole) - J2000
    return D(delta.days * 86400 + delta.seconds) + D("0." + (fraction or "0")), leap


def sine(x):
    x = x % (2 * PI)
    term = total = x
    n = 1
    while abs(term) > D(10) ** -55:
        term *= -x * x / ((n + 1) * (n + 2))
        n += 2
        total += term
    return total


def tdb_minus_tt(t):
    g = (D("357.528") + D("35999.05") * t / (36525 * 86400)) * PI / 180
    return D("0.001658") * sine(g + D("0.0167") * sine(g))


def tt(date):
    """The TT seconds past J2000 of a date "label scale"."""
    label, scale = date.split()
    s, leap = seconds(label)
    if scale == "TT":
        return s
    if scale == "TAI":
        return s + D("32.184")
    if scale == "TDB":
        t = s
        for _ in range(8):
            t = s - tdb_minus_tt(t)
        return t
    offset = [n for day, n in LEAPS if label >= day][-1]
    return s + leap + offset + D("32.184")


def argument(date, centre):
    t = tt(date)
    return t if centre == "EARTH" else t + tdb_minus_tt(t)


def pi():
    """Machin's formula."""
    def arctan_inverse(n):
        total, term, k = D(0), D(1) / n, 0
        while abs(term) > D(10) ** -55:
            total += term / (2 * k + 1) * (-1) ** k
            term /= n * n
            k += 1
        return total
    return 4 * (4 * arctan_inverse(D(5)) - arctan_inverse(D(239)))


PI = pi()


def dot(a, b):
    return sum(x * y for x, y in zip(a, b))


def cross(a, b):
    return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]


def unit(a):
    n = dot(a, a).sqrt()
    return [x / n for x in a]


def stumpff(psi):
    """c0 to c3 of psi by their series, psi divided by four until it is small."""
    halvings = 0
    while abs(psi) > D("0.1"):
        psi /= 4
        halvings += 1

    def series(k):
        term = D(1)
        for i in range(1, k + 1):
            term /= i
        total, n = term, k
        while abs(term) > D(10) ** -55:
            term *= -psi / ((n + 1) * (n + 2))
            n += 2
            total += term
        return total

    c2, c3 = series(2), series(3)
    c1, c0 = 1 - psi * c3, 1 - psi * c2
    for _ in range(halvings):
        c3 = (c2 + c0 * c3) / 4
        c2 = c1 * c1 / 2
        c1 = c0 * c1
        c0 = 2 * c0 * c0 - 1
    return c0, c1, c2, c3


def kepler(state, dt, mu):
    r, v = state[:3], state[3:]
    r0, root = dot(r, r).sqrt(), mu.sqrt()
    alpha, sigma = 2 / r0 - dot(v, v) / mu, dot(r, v) / root
    x = root * dt * alpha
    for _ in range(200):
        c0, c1, c2, c3 = stumpff(alpha * x * x)
        f = r0 * x * c1 + sigma * x * x * c2 + x ** 3 * c3 - root * dt
        step = f / (r0 * c0 + sigma * x * c1 + x * x * c2)
        x -= step
        if abs(step) < D(10) ** -40 * (1 + abs(x)):
            break
    c0, c1, c2, c3 = stumpff(alpha * x * x)
    radius = r0 * c0 + sigma * x * c1 + x * x * c2
    f, g = 1 - x * x * c2 / r0, dt - x ** 3 * c3 / root
    df, dg = -root * x * c1 / (radius * r0), 1 - x * x * c2 / radius
    return [f * a + g * b for a, b in zip(r, v)] + [df * a + dg * b for a, b in zip(r, v)]


def on_icrf(axes, dv, state):
    r, v = state[:3], state[3:]
    w = unit(cross(r, v))
    if axes == "Icrf":
        return list(dv)
    rows = [unit(r), cross(w, unit(r)), w] if axes == "Rtn" else [unit(v), cross(w, unit(v)), w]
    return [sum(rows[k][i] * dv[k] for k in range(3)) for i in range(3)]


def flown(state, times, deltas, mu):
    """The final state from a start, each delta-V held fixed."""
    for k in range(len(deltas)):
        state = kepler(state, times[k + 1] - times[k], mu)
        state = state[:3] + [a + b for a, b in zip(state[3:], deltas[k])]
    return kepler(state, times[-1] - times[-2], mu)


CASES = [
    dict(name="EarthThreeAxes", centre="EARTH", start="2026-03-01T00:00:00 UTC", end="2026-03-01T06:00:00 UTC",
         state=[7000000, 0, 0, 0, 5400, 5300],
         burns=[("2026-03-01T01:00:00.25 UTC", "Icrf", [1, -2, 3]),
                ("2026-03-01T02:31:09.184 TT", "Rtn", ["0.5", 10, -4]),
                ("2026-03-01T04:10:00.1234567 TDB", "Tnw", [20, "1.5", "-2.5"])]),
    dict(name="LeapSecond", centre="EARTH", start="2016-12-31T22:00:00 UTC", end="2017-01-01T02:00:00 UTC",
         state=[-5000000, 5100000, 1000000, -4500, -5000, 3300],
         burns=[("2016-12-31T23:59:60.5 UTC", "Tnw", [15, 0, 2]),
                ("2017-01-01T00:30:00 UTC", "Rtn", [1, 8, 3])]),
    dict(name="StartAndEnd", centre="EARTH", start="2026-06-01T00:00:00 UTC", end="2026-06-01T03:00:00 UTC",
         state=[9000000, 1000000, -500000, 100, 6000, 3500],
         burns=[("2026-06-01T00:00:00 UTC", "Tnw", [5, 1, 2]), ("2026-06-01T03:00:00 UTC", "Rtn", [-3, 6, 1])]),
    dict(name="Mars", centre="MARS", start="2026-07-01T00:00:00 TDB", end="2026-07-01T08:00:00 TDB",
         state=[4000000, 0, 500000, 200, 3100, 900],
         burns=[("2026-07-01T01:20:00.5 UTC", "Rtn", [2, 12, -3]),
                ("2026-07-01T05:00:00 TAI", "Icrf", [-4, 5, 6]),
                ("2026-07-01T06:30:00 TDB", "Tnw", [7, -1, 2])]),
]
VARIANCES = [100, 400, 25, "1e-4", "4e-4", "2.5e-5"]


def floats(values):
    return [float(x) for x in values]


def solve(case):
    mu = GMS[case["centre"]]
    dates = [case["start"]] + [b[0] for b in case["burns"]] + [case["end"]]
    times = [argument(d, case["centre"]) for d in dates]
    start = [D(x) for x in case["state"]]
    state, mass, deltas, burns = start, MASS, [], []
    for k, (date, axes, dv) in enumerate(case["burns"]):
        dv = [D(x) for x in dv]
        state = kepler(state, times[k + 1] - times[k], mu)
        delta = on_icrf(axes, dv, state)
        state = state[:3] + [a + b for a, b in zip(state[3:], delta)]
        deltas.append(delta)
        x = 1 - (-dot(dv, dv).sqrt() / (ISP * G0)).exp()
        fuel = mass * x
        burns.append(dict(date=date, axes=axes, components=floats(dv), seconds=float(times[k + 1] - times[0]),
                          deltaV=floats(delta), stateAfter=floats(state), fuel=float(fuel), duration=float(fuel / FLOW),
                          lead=float(1 / x + 1 / (1 - x).ln())))
        mass -= fuel
    final = kepler(state, times[-1] - times[-2], mu)
    phi = []
    for j in range(6):
        h = D("1e-6")
        up, down = (flown([a + s * h * (i == j) for i, a in enumerate(start)], times, deltas, mu) for s in (1, -1))
        phi.append([(a - b) / (2 * h) for a, b in zip(up, down)])
    variances = [D(x) for x in VARIANCES]
    covariance = [[sum(phi[k][i] * variances[k] * phi[k][j] for k in range(6)) for j in range(6)] for i in range(6)]
    return dict(name=case["name"], centre=case["centre"], gm=float(mu), start=case["start"], end=case["end"],
                duration=float(times[-1] - times[0]), state=floats(start), burns=burns, final=floats(final),
                covariance=[floats(row) for row in covariance])


print(json.dumps(dict(isp=float(ISP), fuelFlow=float(FLOW), mass=float(MASS), variances=floats(D(x) for x in VARIANCES),
                      cases=[solve(c) for c in CASES]), indent=1))
