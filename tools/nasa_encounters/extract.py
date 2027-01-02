#!/usr/bin/env python3
"""The numbers of the 53 real encounters that NASA publishes, for NasaEncountersTests: run by hand, never by the build nor the tests.

    extract.py <dir> <out.csv>    # downloads the files into <dir> when they are not there, checks their SHA-256, writes the table

The files are never kept in the repository: only the numbers that the test needs are written (README.md)."""
import csv
import hashlib
import pathlib
import re
import sys
import urllib.parse
import urllib.request
import xml.etree.ElementTree as xml
import zipfile

COMMIT = "43f0160f94d76a91805d86521c3e8fa0d09ecd68"
BASE = f"https://raw.githubusercontent.com/nasa/CARA_Analysis_Tools/{COMMIT}/DataFiles/"
SHEET = "CARA_PcMethod_Test_Conjunctions.xlsx"
PUBLISHED = ["HBR_m", "MissDist_m", "Vrel_mps", "Pc2D_NoAdj", "Pc2D", "Nc2D", "Nc3D", "PcSDMC", "PcSDMCLo", "PcSDMCHi", "ViolationsPc2D"]
# The values of each object that the test writes in its own message: the state (km, km/s), the covariance in RTN (m²), two that NASA gives
AXES = ["R", "T", "N", "RDOT", "TDOT", "NDOT"]
OBJECT = (["CD_AREA_OVER_MASS", "SEDR", "X", "Y", "Z", "X_DOT", "Y_DOT", "Z_DOT"]
          + [f"C{row}_{column}" for i, row in enumerate(AXES) for column in AXES[:i + 1]])


def original(directory, folder, name, digest):
    """The published file, downloaded once and checked."""
    path = directory / name
    if not path.exists():
        path.write_bytes(urllib.request.urlopen(BASE + urllib.parse.quote(f"{folder}/{name}"), timeout=120).read())
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != digest:
        sys.exit(f"{name}: not the file of {COMMIT}")
    return path


def checksums(name):
    """The pairs (file, SHA-256) of a list beside this script."""
    return [tuple(reversed(line.split(maxsplit=1))) for line in pathlib.Path(__file__).with_name(name).read_text().splitlines()]


def rows(path):
    """The rows of the first sheet of an .xlsx: {header: text}."""
    main = "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}"
    with zipfile.ZipFile(path) as book:
        shared = ["".join(t.text or "" for t in item.iter(main + "t")) for item in xml.fromstring(book.read("xl/sharedStrings.xml"))]
        sheet = xml.fromstring(book.read("xl/worksheets/sheet1.xml"))
    table = []
    for row in sheet.iter(main + "row"):
        cells = {}
        for cell in row.iter(main + "c"):
            value = cell.find(main + "v")
            if value is not None:
                cells[re.match("[A-Z]+", cell.get("r"))[0]] = shared[int(value.text)] if cell.get("t") == "s" else value.text
        table.append(cells)
    return [{table[0][column]: text for column, text in cells.items() if column in table[0]} for cells in table[1:]]


def message(path):
    """The keywords of the header and those of each object."""
    parts = [{}]
    for line in path.read_text().splitlines():
        if line.startswith("COMMENT") or "=" not in line:
            continue
        key, value = (text.strip() for text in line.split("=", 1))
        if key == "OBJECT":
            parts.append({})
        parts[-1][key] = re.sub(r"\s*\[.*\]$", "", value)
    return parts


def number(text):
    return repr(float(text))    # the shortest text of the same double


def main(directory, out):
    directory.mkdir(parents=True, exist_ok=True)
    files = {name: original(directory, "PcTestCaseCDMs", name, digest) for name, digest in checksums("SHA256SUMS")}
    published = {row["Conjunction_ID"]: row for row in rows(files[SHEET]) if row.get("Conjunction_ID")}
    with open(out, "w", newline="\n") as stream:
        table = csv.writer(stream, lineterminator="\n")
        table.writerow(["Id", "Name1", "Name2", "TCA"] + PUBLISHED + [f"{key}{i}" for i in (1, 2) for key in OBJECT])
        count = 0
        for name, path in sorted(files.items()):
            if name == SHEET:
                continue
            header, first, second = message(path)
            row = published[name.removesuffix(".cdm")]
            assert all(o["REF_FRAME"] == "EME2000" for o in (first, second))
            table.writerow([name.removesuffix(".cdm"), first["OBJECT_NAME"], second["OBJECT_NAME"], header["TCA"]]
                           + [number(row[key]) for key in PUBLISHED[:-1]] + [row["ViolationsPc2D"]]
                           + [number(o[key]) if key in o else "" for o in (first, second) for key in OBJECT])
            count += 1
    print(count, "encounters")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]))
