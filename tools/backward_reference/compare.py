"""Prints the distance (m) between the library and a reference, back and forwards.

Usage: python3 -I compare.py <library> <reference>, two files of lines: orbit forces days x y z vx vy vz.
"""
import math
import sys

DAYS = (-1, 1, -3, 3, -7, 7)


def read(path):
    with open(path, encoding='ascii') as lines:
        rows = [line.split() for line in lines]
    return {(r[0], r[1], int(r[2])): [float(v) for v in r[3:6]] for r in rows}


def main(library, reference):
    ours, theirs = read(library), read(reference)
    print(f"{'orbit':8}{'forces':8}" + ''.join(f'{f"{d:+d} d":>11}' for d in DAYS))
    for orbit, forces in dict.fromkeys(key[:2] for key in theirs):
        distances = (math.dist(ours[orbit, forces, d], theirs[orbit, forces, d]) for d in DAYS)
        print(f'{orbit:8}{forces:8}' + ''.join(f'{distance:11.4f}' for distance in distances))


if __name__ == '__main__':
    main(*sys.argv[1:3])
