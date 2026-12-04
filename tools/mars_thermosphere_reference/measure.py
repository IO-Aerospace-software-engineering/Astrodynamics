"""Measurements of the design of #431 (Mars thermosphere).

Usage: python3 measure.py <library profile: km rho per line, from probe/> <directory of the MCD profiles of mcd_query.sh>

1. The library's MarsStandardAtmosphere and the Stewart-type thermosphere (stewart.py) against the Mars Climate Database
   v6.2, diurnal means at Ls 0/90/180/270 and latitudes 0/+-45 deg, for its three EUV scenarios.
2. The junction of the layer and the thermosphere: a quintic smootherstep of ln rho over [ZF, ZF + W].
3. The drag of one orbit of typical Mars orbits (two-body ellipse, atmosphere at rest, Cd A/m = 0.022 m^2/kg).
"""
import math, sys
import stewart as s

LIB = [tuple(map(float, l.split()[:2])) for l in open(sys.argv[1])]
MCD_DIR = sys.argv[2]
# F10.7 at 1 AU paired with the MCD EUV scenarios: an assumption (MCD documents no F10.7 for them); 70/130/200 are the
# solar levels of the MTGCM data of Mars-GRAM (Mars-GRAM 2021 user guide)
F107 = {1: 130.0, 2: 70.0, 3: 200.0}
NAME = {1: 'ave', 2: 'min', 3: 'max'}


def lib(h):
    k = h / 1e3; i = min(int(k), len(LIB) - 2)
    (a, ra), (b, rb) = LIB[i], LIB[i + 1]
    return math.exp(math.log(ra) + (math.log(rb) - math.log(ra)) * (k - a) / (b - a))


def mcd(path):
    pts = [tuple(map(float, l.split())) for l in open(path) if l.strip() and not l.startswith('#')]
    return [(a, b) for a, b in pts]


def interp(pts, h):
    for (a, ra), (b, rb) in zip(pts, pts[1:]):
        if a <= h <= b:
            return math.exp(math.log(ra) + (math.log(rb) - math.log(ra)) * (h - a) / (b - a))
    raise ValueError(h)


def rau(ls):
    a, e = 1.52366231, 0.09341233   # NSSDC mean orbital elements; perihelion at Ls 251 deg
    return a * (1 - e * e) / (1 + e * math.cos(math.radians(ls - 251.0)))


def proposed(h, f, r, width=20e3):
    zf = s.params(f, r)[1]
    if h < zf:
        return lib(h)
    x = min(1.0, (h - zf) / width); w = x ** 3 * (10 - 15 * x + 6 * x * x)
    return math.exp((1 - w) * math.log(lib(h)) + w * math.log(s.stewart(h, f, r)[0]))


def gmean(v):
    return math.exp(sum(map(math.log, v)) / len(v))


def cases():
    for dd in (2, 1, 3):
        for ls in (0, 90, 180, 270):
            for lat in (0, 45, -45):
                yield dd, ls, lat, mcd(f'{MCD_DIR}/rho_d{dd}_ls{ls}_lat{lat}.txt')


def table():
    hs = [100, 110, 120, 130, 140, 150, 160, 180, 200, 250, 300, 350, 400]
    print('1. model / MCD, geometric mean over Ls 0/90/180/270 and latitudes 0/+-45 deg [min..max]')
    for dd in (2, 1, 3):
        cur = {h: [] for h in hs}; new = {h: [] for h in hs}
        for d2, ls, lat, p in cases():
            if d2 != dd: continue
            for h in hs:
                m = interp(p, h * 1e3)
                cur[h].append(lib(h * 1e3) / m); new[h].append(proposed(h * 1e3, F107[dd], rau(ls)) / m)
        print(f'  EUV {NAME[dd]} (F10.7 at 1 AU {F107[dd]:.0f})')
        for h in hs:
            print(f'    {h:4d} km  current {gmean(cur[h]):9.3g} [{min(cur[h]):.3g}..{max(cur[h]):.3g}]'
                  f'   proposed {gmean(new[h]):5.2f} [{min(new[h]):.2f}..{max(new[h]):.2f}]')


def junction():
    print('2. junction width W: model / MCD (geometric mean, 36 cases) and steepest d ln rho/dh / thermosphere slope')
    hs = [115, 120, 125, 130, 135, 140, 150]
    for width in (10e3, 20e3, 30e3):
        row = {h: [] for h in hs}; steep = 0.0
        for dd, ls, lat, p in cases():
            f, r = F107[dd], rau(ls)
            for h in hs:
                row[h].append(proposed(h * 1e3, f, r, width) / interp(p, h * 1e3))
            zf = s.params(f, r)[1]
            for i in range(1, 200):
                h = zf + i * width / 200
                g = math.log(proposed(h + 1, f, r, width) / proposed(h - 1, f, r, width))
                g0 = math.log(s.stewart(h + 1, f, r)[0] / s.stewart(h - 1, f, r)[0])
                steep = max(steep, g / g0)
        print(f'  W = {width / 1e3:.0f} km: ' + '  '.join(f'{h}: {gmean(row[h]):.2f}' for h in hs) + f'   steepest {steep:.2f}')


def orbit(hp, ha, rho, bc=0.022):
    rp, ra = s.R0 + hp, s.R0 + ha; a = (rp + ra) / 2; e = (ra - rp) / (ra + rp); n = math.sqrt(s.GM / a ** 3)
    steps = 100000; dv = da = 0.0
    for i in range(steps):
        E = 2 * math.pi * (i + 0.5) / steps
        r = a * (1 - e * math.cos(E)); v = math.sqrt(s.GM * (2 / r - 1 / a)); dt = (1 - e * math.cos(E)) / n * 2 * math.pi / steps
        acc = 0.5 * rho(r - s.R0) * v * v * bc
        dv += acc * dt; da -= 2 * a * a * v / s.GM * acc * dt
    return dv, da, 2 * math.pi / n


def orbits():
    print('3. one orbit, Cd A/m = 0.022 m^2/kg: semi-major axis change (m); along-track drift after one day (m), 3 pi/2 da N^2')
    for hp, ha, label in [(125e3, 6200e3, 'deep dip 125 x 6200 km'), (150e3, 6200e3, 'MAVEN-like 150 x 6200 km'),
                          (255e3, 320e3, 'MRO-like 255 x 320 km'), (300e3, 300e3, '300 km circular'),
                          (400e3, 400e3, 'TGO-like 400 km circular')]:
        c = orbit(hp, ha, lib)
        line = f'  {label:26s} current da {c[1]:10.3e}'
        for f in (70.0, 130.0, 200.0):
            p = orbit(hp, ha, lambda h: proposed(h, f, 1.52366231))
            n = 86400 / p[2]
            line += f' | F10.7 {f:3.0f}: da {p[1]:10.3e}, drift diff {1.5 * math.pi * (p[1] - c[1]) * n * n:9.3g} m'
        print(line)


def monotonic():
    print('4. proposed density decreasing every 50 m from ZF - 1 km to ZF + W + 400 km, F10.7 0.1..1000, R 1.38..1.67 AU')
    for width in (10e3, 20e3):
        rises = 0; ratio = 1e9
        for f in (0.1, 1.0, 10.0, 50.0, 70.0, 130.0, 200.0, 300.0, 600.0, 1000.0):
            for r in (1.38, 1.45, 1.52366231, 1.60, 1.67):
                zf = s.params(f, r)[1]; prev = None
                for i in range(int((width + 401e3) / 50)):
                    v = proposed(zf - 1e3 + i * 50, f, r, width)
                    rises += prev is not None and v >= prev; prev = v
                ratio = min(ratio, min(lib(zf + width * i / 100) / s.stewart(zf + width * i / 100, f, r)[0] for i in range(101)))
        print(f'  W = {width / 1e3:.0f} km: {rises} rises; smallest layer / thermosphere in the window {ratio:.3f}')


if __name__ == '__main__':
    table(); junction(); orbits(); monotonic()
