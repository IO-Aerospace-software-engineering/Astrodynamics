"""Bulletin A and B celestial pole offsets of finals2000A against IERS 20 C04, year by year (#993 design review).

Usage: python3 -I tools/eop_reference/offsets_by_year.py eopc04.1962-now finals2000A.all [last_year]
Prints, per year: the mean dX of A, of B and of C04 (mas), and the RMS of |A - C04| and |B - C04| over dX, dY (mas).
Measured 2026-12-16 (files of that day): B's dX is -17.4 mas on average in 1973 (RMS 17.6 mas from C04, A 0.74),
-2.9 in 1980 (4.1 against 0.89), RMS 2.65 against 0.55 in 1985, 1.40 against 0.32 in 1990, 0.46 against 0.29 in 1995.
"""
import collections
import math
import sys


def main(c04_path, finals_path, last_year=1995):
    c04 = {}
    for line in open(c04_path):
        if line.startswith('#') or not line.strip():
            continue
        f = line.split()
        try:
            c04[int(float(f[4]))] = (float(f[8]) * 1000.0, float(f[9]) * 1000.0)  # arcsec -> mas
        except (ValueError, IndexError):
            continue
    rows = collections.defaultdict(list)
    for line in open(finals_path):
        if len(line) < 185:
            continue
        try:
            mjd = int(float(line[7:15]))
            year = (1900 if mjd <= 51543 else 2000) + int(line[0:2])
            a = (float(line[97:106]), float(line[116:125]))
            b = (float(line[165:175]), float(line[175:185]))
        except ValueError:
            continue
        if year <= last_year and mjd in c04:
            rows[year].append((a, b, c04[mjd]))
    for year in sorted(rows):
        r = rows[year]
        mean = lambda k: sum(x[k][0] for x in r) / len(r)
        rms = lambda k: math.sqrt(sum((x[k][0] - x[2][0]) ** 2 + (x[k][1] - x[2][1]) ** 2 for x in r) / len(r))
        print(f"{year} A dX {mean(0):6.2f} B dX {mean(1):6.2f} C04 dX {mean(2):6.2f} | RMS A-C04 {rms(0):5.2f} B-C04 {rms(1):5.2f} mas")


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2], int(sys.argv[3]) if len(sys.argv) > 3 else 1995)
