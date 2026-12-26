"""The reference of the interpolation of an OEM: the exact polynomial through the numbers of the document.

    python3 interpolation.py <directory>    (IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/OemReference)

Writes interpolation.oem, a block of 14 states with uneven dates on an ellipse of a low orbit, its numbers of a few decimals, and
interpolation.csv: for each interpolation and each date, the position (m) and the velocity (m/s) of the polynomial through the states
around the date. The coefficients solve the linear system of the conditions in rational numbers, so nothing is rounded before the
last line, and nothing is shared with the divided differences of the library. The states taken are those of CSPICE's SPK types 9
and 13: as many on each side of the date, or around the nearest state for an odd number, shifted inside the block at its ends.
"""
import datetime
import math
import pathlib
import sys
from fractions import Fraction

START = datetime.datetime(2026, 3, 1, 12, 0, 0)
SECONDS = ["0", "60", "120.5", "180.25", "241", "299.125", "360", "420", "487.5", "540", "600.75", "660", "719.5", "780"]
DATES = ["12.5", "30", "90.0000001", "150", "270", "329", "330", "397.25", "453.0625", "570.5", "690", "779.9999999"]
GM = 398600.4418


def state(t):
    """Two-body motion, only to have plausible numbers: a = 6800 km, e = 0.01, 51.6 degrees."""
    a, e, i, node = 6800.0, 0.01, math.radians(51.6), 0.7
    n = math.sqrt(GM / a ** 3)
    mean = 0.4 + n * t
    x = mean
    for _ in range(20):
        x -= (x - e * math.sin(x) - mean) / (1 - e * math.cos(x))
    r = a * (1 - e * math.cos(x))
    b = math.sqrt(1 - e * e)
    p = (a * (math.cos(x) - e), a * b * math.sin(x))
    v = (-n * a * a / r * math.sin(x), n * a * a / r * b * math.cos(x))

    def turn(q):
        return (q[0] * math.cos(node) - q[1] * math.cos(i) * math.sin(node), q[0] * math.sin(node) + q[1] * math.cos(i) * math.cos(node), q[1] * math.sin(i))

    return [f"{c:.6f}" for c in turn(p)] + [f"{c:.9f}" for c in turn(v)]


def solve(rows, values):
    """Gauss's elimination in rational numbers."""
    m = [row + [value] for row, value in zip(rows, values)]
    size = len(m)
    for c in range(size):
        pivot = next(r for r in range(c, size) if m[r][c] != 0)
        m[c], m[pivot] = m[pivot], m[c]
        m[c] = [x / m[c][c] for x in m[c]]
        for r in range(size):
            if r != c and m[r][c] != 0:
                m[r] = [x - m[r][c] * y for x, y in zip(m[r], m[c])]
    return [row[-1] for row in m]


def polynomial(times, values, rates, t):
    """The value and the rate at t of the polynomial through the values, and the rates when there are some."""
    size = len(times) * (1 if rates is None else 2)
    rows = [[x ** k for k in range(size)] for x in times]
    right = list(values)
    if rates is not None:
        rows += [[k * x ** (k - 1) if k else Fraction(0) for k in range(size)] for x in times]
        right += rates
    c = solve(rows, right)
    return sum(a * t ** k for k, a in enumerate(c)), sum(k * a * t ** (k - 1) for k, a in enumerate(c) if k)


def states_around(times, t, count):
    i = max(k for k, x in enumerate(times) if x <= t)
    first = i - count // 2 + 1 if count % 2 == 0 else (i if t - times[i] <= times[i + 1] - t else i + 1) - count // 2
    return range(min(max(first, 0), len(times) - count), min(max(first, 0), len(times) - count) + count)


def main():
    directory = pathlib.Path(sys.argv[1])
    lines = [state(float(s)) for s in SECONDS]

    def date(seconds):
        whole, _, rest = seconds.partition(".")
        return (START + datetime.timedelta(seconds=int(whole))).isoformat() + "." + (rest or "0").ljust(7, "0")

    head = ["CCSDS_OEM_VERS = 3.0", "COMMENT Made up by tools/oem_reference/interpolation.py", "CREATION_DATE = 2026-03-01T00:00:00", "ORIGINATOR = TEST",
            "META_START", "OBJECT_NAME = MADE UP", "OBJECT_ID = UNKNOWN", "CENTER_NAME = EARTH", "REF_FRAME = ICRF", "TIME_SYSTEM = TAI",
            f"START_TIME = {date(SECONDS[0])}", f"STOP_TIME = {date(SECONDS[-1])}", "INTERPOLATION = HERMITE", "INTERPOLATION_DEGREE = 7", "META_STOP"]
    (directory / "interpolation.oem").write_text("\n".join(head + [" ".join([date(s)] + line) for s, line in zip(SECONDS, lines)]) + "\n", encoding="ascii")

    times = [Fraction(s) for s in SECONDS]
    position = [[Fraction(line[k]) * 1000 for line in lines] for k in range(3)]
    velocity = [[Fraction(line[k + 3]) * 1000 for line in lines] for k in range(3)]
    rows = ["interpolation,degree,date,x,y,z,vx,vy,vz"]
    for name, degree, count in (("HERMITE", 7, 4), ("HERMITE", 5, 3), ("HERMITE", 15, 8), ("LAGRANGE", 7, 8), ("LAGRANGE", 4, 5), ("LINEAR", 1, 2)):
        for text in DATES:
            t = Fraction(text)
            used = states_around(times, t, count)
            node = [times[k] - t for k in used]
            values = []
            rates = []
            for axis in range(3):
                p, v = [position[axis][k] for k in used], [velocity[axis][k] for k in used]
                if name == "HERMITE":
                    value, rate = polynomial(node, p, v, Fraction(0))
                else:
                    value, rate = polynomial(node, p, None, Fraction(0))[0], polynomial(node, v, None, Fraction(0))[0]
                values.append(value)
                rates.append(rate)
            rows.append(",".join([name, str(degree), date(text)] + [repr(float(x)) for x in values + rates]))
    (directory / "interpolation.csv").write_text("\n".join(rows) + "\n", encoding="ascii")


if __name__ == "__main__":
    main()
