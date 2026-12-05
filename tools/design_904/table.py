import sys, collections
# usage: table.py file [case-prefix-filter] [on|off]
rows = collections.OrderedDict()
tols = ["1E-009","1E-010","1E-011","1E-012"]
flt = sys.argv[2] if len(sys.argv) > 2 else ""
mode = sys.argv[3] if len(sys.argv) > 3 else ""
for line in open(sys.argv[1]):
    if not line.startswith("MEASURE"): continue
    f = line.rstrip("\n").split("|")
    case, tol, on, s, y = f[1], f[2], f[3], f[4], f[5]
    if flt and not case.startswith(flt): continue
    if mode and on != mode: continue
    steps, t, dp, dv, phi = f[6], f[7], f[8], f[9], f[10]
    key = (case, on, s + ("" if y == "-" else y))
    cell = "FAIL" if steps == "FAILED" else f"{steps}/{dp}" + ("" if phi in ("-","") or phi.startswith("gmat") else f"/{phi}")
    if phi.startswith("gmat"): cell += "/" + phi.split()[1]
    rows.setdefault(key, {})[tol] = cell
for (case, on, n), cells in rows.items():
    print(f"{case:26s} {on:3s} {n:5s} " + "  ".join(f"{cells.get(t,''):30s}" for t in tols))
