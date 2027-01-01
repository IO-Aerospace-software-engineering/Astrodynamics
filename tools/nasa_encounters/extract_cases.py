#!/usr/bin/env python3
"""The numbers of the encounters of the unit tests of NASA's CARA Analysis Tools, for NasaCasesTests: run by hand, never by the build nor the tests.

    extract_cases.py <dir> <out dir>    # downloads the files into <dir> when they are not there, checks their SHA-256, writes the two tables

Two tables: messages.csv, the eight operational messages (Omitron), and alfano.csv, the twelve encounters of S. Alfano, "Satellite Conjunction
Monte Carlo Analysis", AAS 09-233 (2009), whose sheets are .xls files: it needs xlrd (2.0.1). The files are never kept in the repository: only
the numbers that the tests need are written (README.md)."""
import csv
import pathlib
import sys

import xlrd

from extract import OBJECT, checksums, message, number, original

# The radius of each message (m) in the unit tests, and the two values of the programs of NASA on it: Pc2D_Foster and Pc3D_Hall, the second
# published for the last two (Pc3D_Hall_UnitTest.m) and computed by us for the others, with its default parameters, in Octave (2027-01-01). Test06,
# two satellites that fly together at 1 cm/s, is computed over the interval of our approach, from -2788.9405 s to 2885.1109 s, with 2000 dates:
# the rate never falls to nothing between them, so the number is that of its interval (3.3526e-01 over the one that the program takes by itself)
MESSAGES = {
    "OmitronTestCase_Test01_HighPc.cdm": (20, "4.1992993779e-01", "4.2056900457e-01"),
    "OmitronTestCase_Test02_MaxRadialSigma.cdm": (20, "1.2886904307e-04", "1.2896486818e-04"),
    "OmitronTestCase_Test03_MaxIntrackSigma.cdm": (20, "1.2025699801e-04", "1.2107544387e-04"),
    "OmitronTestCase_Test04_MaxCrossTrackSigma.cdm": (20, "1.0090380934e-04", "1.0019768536e-04"),
    "OmitronTestCase_Test05_MinMiss.cdm": (6, "1.5584742914e-04", "1.5596908374e-04"),
    "OmitronTestCase_Test06_MinRelVel.cdm": (20, "1.1325061540e-01", "3.3074749972e-01"),
    "OmitronTestCase_Test07_NonPDCovariance.cdm": (20, "0", "0"),
    "OmitronTestCase_Test08_3DNc.cdm": (20, "2.2660816e-20", "1.9271201e-05"),
}

# Alfano's twelve: the radius (m), the seconds on each side of the closest approach that the Monte Carlo covers, what Pc3D_Hall must give within
# 1e-3 (Pc3D_Hall_UnitTest.m), and the Monte Carlo of NASA on the two orbits, 1e8 draws, with its 95 % interval (Pc3D_Hall_Utils,
# Output_AlfanoTestCases_Pc3D/A09TestCases_01_12_Distributed.csv)
ALFANO = [
    (15, 21600, "2.1680836276e-01", "0.21686537", "0.2167846", "0.2169462"),
    (4, 21600, "1.5567748968e-02", "1.55469e-2", "1.5522662e-2", "1.5571167e-2"),
    (15, 21600, "1.0033642320e-01", "0.10034086", "0.1002820", "0.1003998"),
    (15, 21600, "7.3640419383e-02", "7.364054e-2", "7.3589356e-2", "7.3691749e-2"),
    (10, 1419, "4.4489813350e-02", "4.446611e-2", "4.4425718e-2", "4.4506529e-2"),
    (10, 1419, "4.3331309702e-03", "4.32422e-3", "4.3113688e-3", "4.3370999e-3"),
    (10, 1419, "1.6184123020e-04", "1.6011e-4", "1.5763965e-4", "1.6260937e-4"),
    (4, 10135, "3.5250174961e-02", "3.523735e-2", "3.5201221e-2", "3.5273506e-2"),
    (6, 10800, "2.7983426149e-01", "0.27977477", "0.2796868", "0.2798628"),
    (6, 21600, "3.6406379645e-01", "0.36404591", "0.3639516", "0.3641402"),
    (4, 1420, "2.4407488450e-03", "2.43642e-3", "2.4267668e-3", "2.4461020e-3"),
    (4, 1420, "2.4415473580e-03", "2.42273e-3", "2.4131039e-3", "2.4323849e-3"),
]


def table(path, header):
    writer = csv.writer(path.open("w", newline="\n"), lineterminator="\n")
    writer.writerow(header)
    return writer


def finite(value):
    return "" if value == "NaN" else number(value)


def main(directory, out):
    directory.mkdir(parents=True, exist_ok=True)
    digests = dict(checksums("SHA256SUMS.cases"))

    messages = table(out / "messages.csv", ["Id", "Name1", "Name2", "TCA", "MissDist_m", "Vrel_mps", "HBR_m", "Pc2D", "Nc3D"]
                     + [f"{key}{i}" for i in (1, 2) for key in OBJECT])
    for name, (radius, flat, expected) in MESSAGES.items():
        header, first, second = message(original(directory, "SampleCDMs", name, digests[name]))
        assert all(o["REF_FRAME"] == "EME2000" for o in (first, second))
        messages.writerow([header["MESSAGE_ID"], first["OBJECT_NAME"], second["OBJECT_NAME"], header["TCA"], number(header["MISS_DISTANCE"]),
                           number(header["RELATIVE_SPEED"]), radius, flat, expected]
                          + [finite(o.get(key, "NaN")) for o in (first, second) for key in OBJECT])

    # The states (m, m/s) and the lower triangle of the covariances, row by row, in the inertial axes of the sheets
    values = [f"S{i + 1}" for i in range(6)]
    lower = [f"P{i + 1}{j + 1}" for i in range(6) for j in range(i + 1)]
    alfano = table(out / "alfano.csv", ["Case", "HBR_m", "Limit_s", "Nc3D", "PcSDMC", "PcSDMCLo", "PcSDMCHi"]
                   + [f"{key}_{k}" for k in (1, 2) for key in values + lower])
    for case, published in enumerate(ALFANO, 1):
        name = f"Case{case} data at TCA.xls"
        sheet = xlrd.open_workbook(original(directory, "AlfanoInputData/Alfano_2009_Test_Cases", name, digests[name])).sheet_by_index(0)
        numbers = [[c for c in sheet.row_values(r) if c != ""] for r in range(sheet.nrows)]
        numbers = [row for row in numbers if row and all(isinstance(c, float) for c in row)]
        assert [len(row) for row in numbers] == [3, 3] + [6] * 6 + [3, 3] + [6] * 6, name
        row = []
        for block in (numbers[:8], numbers[8:]):
            covariance = block[2:]
            # Two matrices of case 6 are not symmetric: one term of their upper triangle repeats its neighbour. The lower one is right
            gap = max(abs(covariance[i][j] - covariance[j][i]) for i in range(6) for j in range(i))
            print(case, f"largest difference between the two triangles {gap:.1e}")
            row += block[0] + block[1] + [covariance[i][j] for i in range(6) for j in range(i + 1)]
        alfano.writerow([case, *published] + [number(v) for v in row])


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]))
