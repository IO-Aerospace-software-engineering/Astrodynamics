#!/usr/bin/env python3
"""The precise orbits of Sentinel-1 (Copernicus POD service, AUX_POEORB), kept every 10 minutes, and the weeks without a maneuver.

    orbits.py download <dir> <first year> <last year>    # from the public copy on AWS, about 4.4 MB read per day of a satellite
    orbits.py weeks <dir>                                # writes <dir>/weeks.txt
    orbits.py starts <dir>                               # the noise of the published velocities where each week starts
    orbits.py excerpt <dir> <satellite> <start day> <finals2000A.all> <out>    # a week of the test, a state every 30 minutes
    orbits.py weather <SW-All.txt> <start day> <out>     # the space weather of a week of the test, in the layout of GFZ's file

One file of the service covers 26 hours, one state every 10 s in the ITRF: only its central day is read, 00:00 to 24:00 UTC.
A state whose quality is not NOMINAL is kept with its mark; the spans of the marks head the file of the day.
"""
import concurrent.futures
import datetime
import math
import pathlib
import re
import sys
import urllib.parse
import urllib.request

BUCKET = "https://s1-orbits.s3.amazonaws.com/"
STEP = 600          # seconds between two states kept
OFFSET = 2          # the states of the service are at hh:mm:02, 12, 22, ... since 2017
SATELLITES = ("S1A", "S1B")
STATE = re.compile(
    r"<UTC>UTC=(\S+?)</UTC>.*?<X[^>]*>(.*?)<.*?<Y[^>]*>(.*?)<.*?<Z[^>]*>(.*?)<.*?<VX[^>]*>(.*?)<.*?<VY[^>]*>(.*?)<"
    r".*?<VZ[^>]*>(.*?)<.*?<Quality>(.*?)<", re.S)


def read(url):
    for attempt in range(4):
        try:
            return urllib.request.urlopen(url, timeout=120).read().decode()
        except OSError:
            if attempt == 3:
                raise


def files(satellite):
    """The most recent file of each day: day -> key."""
    days, token = {}, None
    while True:
        query = {"list-type": "2", "prefix": f"AUX_POEORB/{satellite}"}
        if token:
            query["continuation-token"] = token
        page = read(BUCKET + "?" + urllib.parse.urlencode(query))
        for key in re.findall("<Key>([^<]*)", page):
            start = re.search(r"_V(\d{8})T2259\d\d", key)
            if start:
                day = datetime.datetime.strptime(start[1], "%Y%m%d") + datetime.timedelta(days=1)
                days[f"{day:%Y-%m-%d}"] = max(days.get(f"{day:%Y-%m-%d}", ""), key)
        more = re.search("<NextContinuationToken>([^<]*)", page)
        if not more:
            return days
        token = more[1]


def download(root, first, last):
    def one(job):
        satellite, day, key = job
        path = root / "days" / f"{satellite}_{day}.txt"
        if path.exists():
            return
        marks, states = {}, []
        for match in STATE.finditer(read(BUCKET + key)):
            epoch, quality = match[1], match[8]
            if not epoch.startswith(day):
                continue
            if quality != "NOMINAL":
                marks.setdefault(quality, [epoch, epoch])[1] = epoch
            seconds = int(epoch[11:13]) * 3600 + int(epoch[14:16]) * 60 + float(epoch[17:])
            if abs((seconds - OFFSET) % STEP) < 1e-6:
                states.append(" ".join(match.groups()))
        path.write_text("\n".join([f"# {q} {a} {b}" for q, (a, b) in marks.items()] + states) + "\n")

    (root / "days").mkdir(parents=True, exist_ok=True)
    for satellite in SATELLITES:
        jobs = [(satellite, d, k) for d, k in sorted(files(satellite).items()) if first <= int(d[:4]) <= last]
        with concurrent.futures.ThreadPoolExecutor(12) as pool:
            list(pool.map(one, jobs))
        print(satellite, len(jobs), "days")


def weeks(root):
    """The first 7 days after each maneuver, where the next one is at least 6.9 days later."""
    lines = []
    for satellite in SATELLITES:
        burns, known = [], set()
        for path in sorted((root / "days").glob(f"{satellite}_*.txt")):
            known.add(path.stem[4:])
            for line in path.read_text().splitlines():
                if not line.startswith("#"):
                    break
                _, quality, first, last = line.split()
                if "MANOEUVRE" in quality:
                    burns.append((datetime.datetime.fromisoformat(first), datetime.datetime.fromisoformat(last)))
        burns.sort()
        for (_, end), (following, _) in zip(burns, burns[1:]):
            start = end + datetime.timedelta(hours=1, minutes=10)
            start = start.replace(minute=start.minute // 10 * 10, second=OFFSET, microsecond=0)
            stop = min(start + datetime.timedelta(days=7), following - datetime.timedelta(minutes=30))
            stop = stop.replace(minute=stop.minute // 10 * 10, second=OFFSET, microsecond=0)
            days = {f"{start + datetime.timedelta(days=i):%Y-%m-%d}" for i in range((stop.date() - start.date()).days + 1)}
            if (stop - start).total_seconds() >= 6.9 * 86400 and days <= known:
                lines.append(f"{satellite} {start.isoformat()} {stop.isoformat()}")
    (root / "weeks.txt").write_text("\n".join(lines) + "\n")
    print(len(lines), "weeks")


def velocity_noise(states):
    """The standard deviation of the noise of the velocities, m/s: their 8th differences, which leave nothing of an orbit at 10 s."""
    weights = [(-1) ** k * math.comb(8, k) for k in range(9)]
    squares = [sum(w * float(states[i + k][axis]) for k, w in enumerate(weights)) ** 2 for i in range(len(states) - 8) for axis in (4, 5, 6)]
    return math.sqrt(sum(squares) / len(squares) / sum(w * w for w in weights))


def starts(root):
    """The velocities of the 30 minutes around the start of each week, as published every 10 s."""
    keys = {satellite: files(satellite) for satellite in SATELLITES}

    def one(line):
        satellite, start, _ = line.split()
        states = [match.groups() for match in STATE.finditer(read(BUCKET + keys[satellite][start[:10]]))]
        i = next(k for k, state in enumerate(states) if state[0].startswith(start))
        return velocity_noise(states[max(0, i - 90):i + 90]), satellite, start[:10]

    with concurrent.futures.ThreadPoolExecutor(8) as pool:
        noises = sorted(pool.map(one, (root / "weeks.txt").read_text().splitlines()))
    print(f"noise of the velocities at the start of {len(noises)} weeks: largest {1000 * noises[-1][0]:.4f} mm/s, {noises[-1][1]} {noises[-1][2]}")


def excerpt(root, satellite, day, finals, out):
    """The states of a week every 30 minutes, and the lines of the Earth orientation file around it."""
    _, start, stop = next(q for q in map(str.split, (root / "weeks.txt").read_text().splitlines()) if q[0] == satellite and q[1].startswith(day))
    first, last = datetime.datetime.fromisoformat(start), datetime.datetime.fromisoformat(stop)
    lines = [f"# Contains modified Copernicus Sentinel data {first.year}: precise orbit of {satellite} (AUX_POEORB), one state every 30 minutes",
             "# UTC, then the position (m) and the velocity (m/s) in the ITRF"]
    for i in range((last.date() - first.date()).days + 1):
        path = root / "days" / f"{satellite}_{first + datetime.timedelta(days=i):%Y-%m-%d}.txt"
        for line in path.read_text().splitlines():
            if line.startswith("#"):
                continue
            q = line.split()
            epoch = datetime.datetime.fromisoformat(q[0])
            if first <= epoch <= last and (epoch - first).total_seconds() % 1800 == 0:
                lines.append(" ".join(q[:-1]))
    (out / f"{satellite}_{day}.txt").write_text("\n".join(lines) + "\n", newline="\n")
    mjd = (first - datetime.datetime(1858, 11, 17)).days
    kept = [line for line in finals.read_text().splitlines() if line[7:15].strip() and mjd - 5 <= float(line[7:15]) <= mjd + 13]
    (out / f"finals2000A_{day}.all").write_text("\n".join(kept) + "\n", newline="\n")
    print(len(lines) - 2, "states,", len(kept), "days of Earth orientation")


def weather(source, day, out):
    """The 100 days before a week and the week, from CelesTrak's file (GFZ's Kp and ap, Penticton's F10.7), a line a day as GFZ writes it.

    The sunspot number, under another licence, is written as missing."""
    start = datetime.date.fromisoformat(day)
    lines = [f"# The space weather around {day} in the layout of GFZ's Kp_ap_Ap_SN_F107_since_1932.txt, made from CelesTrak's SW-All.txt",
             "# Kp, ap, Ap: GFZ Helmholtz Centre for Geosciences, CC BY 4.0. F10.7: Dominion Radio Astrophysical Observatory and NRCan",
             "#YYY MM DD  days  days_m  Bsr dB    Kp1    Kp2    Kp3    Kp4    Kp5    Kp6    Kp7    Kp8  ap1  ap2  ap3  ap4  ap5  ap6  ap7"
             "  ap8    Ap  SN F10.7obs F10.7adj D"]
    for line in source.read_text().split("BEGIN OBSERVED\n")[1].split("END OBSERVED")[0].splitlines():
        date = datetime.date(int(line[:4]), int(line[5:7]), int(line[8:10]))
        if not -100 <= (date - start).days <= 8:
            continue
        days = (date - datetime.date(1932, 1, 1)).days
        kp = "".join(f"{round(int(line[18 + 3 * k:21 + 3 * k]) * 0.3) / 3:7.3f}" for k in range(8))
        ap = "".join(f"{int(line[46 + 4 * k:50 + 4 * k]):5d}" for k in range(8))
        lines.append(f"{date:%Y %m %d} {days:5d} {days + 0.5:7.1f} {int(line[10:15]):4d} {int(line[15:18]):2d}{kp}{ap} {int(line[78:82]):5d}  -1"
                     f" {float(line[112:118]):8.1f} {float(line[92:98]):8.1f} 2")
    (out / f"spaceweather_{day}.txt").write_text("\n".join(lines) + "\n", newline="\n")
    print(len(lines) - 3, "days")


if __name__ == "__main__":
    if len(sys.argv) == 5 and sys.argv[1] == "download":
        download(pathlib.Path(sys.argv[2]), int(sys.argv[3]), int(sys.argv[4]))
    elif len(sys.argv) == 3 and sys.argv[1] == "weeks":
        weeks(pathlib.Path(sys.argv[2]))
    elif len(sys.argv) == 3 and sys.argv[1] == "starts":
        starts(pathlib.Path(sys.argv[2]))
    elif len(sys.argv) == 7 and sys.argv[1] == "excerpt":
        excerpt(pathlib.Path(sys.argv[2]), sys.argv[3], sys.argv[4], pathlib.Path(sys.argv[5]), pathlib.Path(sys.argv[6]))
    elif len(sys.argv) == 5 and sys.argv[1] == "weather":
        weather(pathlib.Path(sys.argv[2]), sys.argv[3], pathlib.Path(sys.argv[4]))
    else:
        sys.exit(__doc__)
