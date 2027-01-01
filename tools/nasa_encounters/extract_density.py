#!/usr/bin/env python3
"""The error of the density of the air in the 53 messages of NASA, and the probability of NASA's own program with it, for
NasaEncountersTests: run by hand, never by the build nor the tests.

    extract_density.py prepare <dir> <encounters.csv> <work dir>    # from the messages of extract.py: one line of numbers for each encounter
    octave-cli density.m <CARA_Analysis_Tools>/DistributedMatlab <work dir>/inputs.txt <work dir>/results.txt 1:53
    extract_density.py write <dir> <encounters.csv> <work dir> <density.csv>

The second command runs Pc3D_Hall twice on each encounter, without and with its correction of the error that the two objects share
(apply_covXcorr_corrections). Several runs can share the encounters, each with its own range and its own file, joined afterwards."""
import csv
import math
import pathlib
import sys

from extract import message, number, original, checksums, SHEET

STATE = ["X", "Y", "Z", "X_DOT", "Y_DOT", "Z_DOT"]
AXES = ["R", "T", "N", "RDOT", "TDOT", "NDOT"]
VALUES = ["Sigma", "G_R_m", "G_T_m", "G_N_m", "H_R_mps", "H_T_mps", "H_N_mps"]


def densities(path):
    """The seven values of each object, in its comments."""
    objects = [None]
    for line in path.read_text().splitlines():
        if line.replace(" ", "").startswith("OBJECT="):
            objects.append([])
        elif line.startswith("COMMENT DCP"):
            objects[-1] += [float(text) for text in line.split("=", 1)[1].split("[")[0].split()]
    assert [len(values) for values in objects[1:]] == [7, 7], path
    return objects[1:]


def encounters(directory, table):
    numbers = {row["Id"]: row for row in csv.DictReader(open(table))}
    for name, digest in sorted(checksums("SHA256SUMS")):
        if name != SHEET:
            row = numbers[name.removesuffix(".cdm")]
            yield row, densities(original(directory, "PcTestCaseCDMs", name, digest))


def unit(v):
    size = math.sqrt(sum(x * x for x in v))
    return [x / size for x in v]


def cross(a, b):
    return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]


def prepare(directory, table, work):
    work.mkdir(parents=True, exist_ok=True)
    with open(work / "inputs.txt", "w") as stream:
        for row, values in encounters(directory, table):
            line = [float(row["HBR_m"])]
            for k, density in zip((1, 2), values):
                state = [1000.0 * float(row[f"{key}{k}"]) for key in STATE]
                radial = unit(state[:3])
                normal = unit(cross(state[:3], state[3:]))
                axes = [radial, cross(normal, radial), normal]
                turn = [[axes[j % 3][i % 3] if i // 3 == j // 3 else 0.0 for j in range(6)] for i in range(6)]
                rtn = [[float(row[f"C{AXES[max(i, j)]}_{AXES[min(i, j)]}{k}"]) for j in range(6)] for i in range(6)]
                covariance = [math.fsum(turn[i][a] * rtn[a][b] * turn[j][b] for a in range(6) for b in range(6)) for i in range(6) for j in range(6)]
                moved = [math.fsum(turn[i][a] * density[1 + a] for a in range(6)) for i in range(6)]
                line += state + covariance + [density[0]] + moved
            stream.write(" ".join(map(repr, line)) + "\n")


def write(directory, table, work, out):
    results = {int(k): values for k, *values in (line.split() for line in open(work / "results.txt"))}
    with open(out, "w", newline="\n") as stream:
        target = csv.writer(stream, lineterminator="\n")
        target.writerow(["Id", "Nc3D", "Nc3D_Shared"] + [f"{key}{k}" for k in (1, 2) for key in VALUES])
        for index, (row, values) in enumerate(encounters(directory, table), 1):
            target.writerow([row["Id"]] + [number(text) for text in results[index]] + [repr(x) for density in values for x in density])


if __name__ == "__main__":
    paths = [pathlib.Path(text) for text in sys.argv[2:]]
    if len(sys.argv) == 5 and sys.argv[1] == "prepare":
        prepare(*paths)
    elif len(sys.argv) == 6 and sys.argv[1] == "write":
        write(*paths)
    else:
        sys.exit(__doc__)
