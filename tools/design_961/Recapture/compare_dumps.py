"""Compare two dumps of Rk78BitForBitFingerprintTests (IO_ASTRODYNAMICS_FINGERPRINT_DUMP): per scenario and per kind
of value (the label without its indices), the number of values that moved and the largest move. #961, removed before
the merge. Usage: python3 compare_dumps.py <main dump dir> <branch dump dir>"""
import os, re, sys
from collections import defaultdict

old_dir, new_dir = sys.argv[1], sys.argv[2]
for name in sorted(os.listdir(old_dir)):
    old = open(os.path.join(old_dir, name)).read().splitlines()
    new = open(os.path.join(new_dir, name)).read().splitlines()
    if len(old) != len(new):
        print(f"{name}: {len(old)} values on main, {len(new)} here")
    moved = defaultdict(lambda: [0, 0, 0.0])
    for a, b in zip(old, new):
        pa, pb = a.split(' '), b.split(' ')
        label = re.sub(r'\[\d+\]|\.\d+(?=\.|$)', '', pa[0])
        family = moved[label]
        family[1] += 1
        if pa[1:] != pb[1:]:
            family[0] += 1
            try:
                family[2] = max(family[2], abs(float(pb[-1]) - float(pa[-1])))
            except ValueError:
                family[2] = float('nan')
    changed = {k: v for k, v in moved.items() if v[0]}
    print(f"## {name.removesuffix('.txt')}: " + ("unchanged" if not changed else f"{sum(v[0] for v in changed.values())} of {len(old)} values moved"))
    for label, (count, total, worst) in sorted(changed.items()):
        print(f"   {label}: {count}/{total}, largest move {worst:.3e}")
