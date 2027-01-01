#!/usr/bin/env python3
"""The figures of the campaign from the errors that the probe and Orekit wrote.

    summary.py <dir> [--weeks]        # --weeks adds the line of each week

"After D days" is the largest error of the orbit that ends there (0.09 day). A median, a 90th percentile and a largest value are
taken over the weeks; "7" is the end of the week, 6.9 to 7 days after its start.
"""
import pathlib
import sys

import numpy as np

root = pathlib.Path(sys.argv[1])
weeks = [line.split() for line in (root / "weeks.txt").read_text().splitlines()]
names = [f"{satellite}_{start[:10]}" for satellite, start, _ in weeks]
factors = dict(line.split() for line in (root / "factors.txt").read_text().splitlines())
DAYS = (1, 2, 3, 4, 5, 6, 7)
AXES = {"radial": 1, "along-track": 2, "cross-track": 3}


def after(name, case, axis):
    """|error| after 1 to 7 days, or None when the case was not run for the week."""
    path = root / "errors" / f"{name}_{case}.txt"
    if not path.exists():
        return None
    data = np.loadtxt(path)
    ends = [min(day, data[-1, 0]) for day in DAYS]
    return [np.abs(data[(data[:, 0] <= end + 1e-3) & (data[:, 0] > end - 0.09), AXES[axis]]).max() for end in ends]


def table(title, selected, cases, axis="along-track"):
    print(f"\n{title}, {axis}, m: median / 90th percentile / largest after 1, 3, 5 and 7 days")
    for case in cases:
        rows = np.array([row for row in (after(name, case, axis) for name in selected) if row])
        if len(rows):
            cells = [f"{np.median(rows[:, d - 1]):8.0f} /{np.percentile(rows[:, d - 1], 90):6.0f} /{rows[:, d - 1].max():6.0f}" for d in (1, 3, 5, 7)]
            print(f"  {case:11s} {len(rows):4d} weeks " + " |".join(cells))


CASES = ("observed", "departure", "table", "table48", "tuned", "nominal", "nodrag")
tuned = [name for name in names if (root / "errors" / f"{name}_tuned.txt").exists()]
table("All weeks", names, CASES)
for axis in ("radial", "cross-track"):
    table("All weeks", names, ("observed", "departure", "tuned"), axis)
table("The weeks that have a quiet week before", tuned, ("departure", "tuned"))
# The rule of SpaceWeatherTable was chosen on the weeks of Sentinel-1A of 2021 to 2023: the others check it
chosen = [name for name in names if name.startswith("S1A") and "2021" <= name[4:8] <= "2023"]
FORECASTS = ("observed", "departure", "table", "table48", "nominal")
table("The weeks on which the rule of the table was chosen", chosen, FORECASTS)
table("The other weeks", [name for name in names if name not in chosen], FORECASTS)
for year in sorted({start[:4] for _, start, _ in weeks}):
    selected = [name for name, (_, start, _) in zip(names, weeks) if start.startswith(year)]
    table(year, selected, CASES)

k = np.array([float(factors[name]) for name in names])
print(f"\nfactor of the usual drag that fits a week: median {np.median(k):.2f}, 5 % to 95 % {np.percentile(k, 5):.2f} to {np.percentile(k, 95):.2f}, "
      f"smallest {k.min():.2f}, largest {k.max():.2f}")

compared = [name for name in names if (root / "errors" / f"{name}_tides-rel.txt").exists()]
if compared:
    for case, ours_case, label in (("tides-rel", "observed", "Orekit with the same forces"),
                                   ("orekit", "notides", "Orekit and the library without tides nor relativity"),
                                   ("tides-rel48", "table48", "Orekit with the same forces and the rule of the table")):
        gaps = []
        for name in compared:
            if not (root / "errors" / f"{name}_{case}.txt").exists():
                continue
            ours, theirs = (np.loadtxt(root / "errors" / f"{name}_{c}.txt") for c in (ours_case, case))
            gaps.append(np.abs(ours[:, 1:] - theirs[:, 1:]).max(0))
        if not gaps:
            continue
        gaps = np.array(gaps)
        print(f"\n{label}, {len(gaps)} weeks: largest difference with the library over the week, radial / along-track / cross-track, m: "
              f"median {' / '.join(f'{v:.2f}' for v in np.median(gaps, 0))}, largest {' / '.join(f'{v:.2f}' for v in gaps.max(0))}")
    for axis in AXES:
        table("The weeks run by Orekit", compared, ("notides", "orekit", "observed", "tides-rel"), axis)

# The GM of the Earth: an error of GM moves the satellite along its orbit in proportion to the time, one of the drag as its square
fitted = []
for case in ("kernel", "observed", "tides-rel-kernel", "tides-rel"):
    fits = []
    for name in names:
        path = root / "errors" / f"{name}_{case}.txt"
        if path.exists() and (root / "errors" / f"{name}_tides-rel.txt").exists():
            data = np.loadtxt(path)
            fits.append(np.linalg.lstsq(np.stack([data[:, 0], data[:, 0] ** 2], 1), data[:, 2], rcond=None)[0][0])
    if fits:
        fitted.append(f"  {case:17s} {len(fits):4d} weeks {np.mean(fits):7.1f} +- {np.std(fits, ddof=1) / len(fits) ** 0.5:.1f}")
if fitted:
    print("\nalong-track error fitted by a t + b t^2, mean of a over the weeks and its standard error, m/day")
    print("\n".join(fitted))

if "--weeks" in sys.argv:
    print("\nweek, factor of the drag, along-track after 7 days, m: " + ", ".join(CASES))
    for name in names:
        print(name, factors[name], *(f"{row[-1]:.0f}" if (row := after(name, case, "along-track")) else "-" for case in CASES))
