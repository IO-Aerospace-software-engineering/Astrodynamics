#!/usr/bin/env python3
"""Measurements of the design of #998 (geoid undulation and orthometric height).

A developer tool, run by hand; the build and the tests never run it. See README.md for the data and the run.

Modes:
  a1      the degree-70 geoid of the embedded EGM2008 (Bruns, WGS84 normal field, NGA's hsynth_WGS84 conventions)
          against NGA's 2.5' grid: global, area-weighted statistics, by latitude band, the worst places, the NGA test
          points, the zero-degree term and the tide-system signature (degree-2 zonal of the difference).
  degrees the same at degrees 70, 120, 180, 360 of the grid's own spherical-harmonic content (omission error alone,
          from a quadrature of the grid), to show what an embedded coefficient set of higher degree would give.
  grids   the error of coarser grids subsampled from the 2.5' grid (5', 10', 15', 30', 1 deg), bilinear and bicubic,
          at every 2.5' node off the coarse grid, and their storage sizes.
  tide    the tide system of the grid: least-squares fits, by latitude band, of the per-row median and mean of
          (degree 70 - the grid's own content to degree 70) on the zero-tide - tide-free signature (needs diff70.npy,
          nga_sh360.npy); corroboration only, the zeta-to-N term of the ice sheets and mountains biases it.
  nodes   the PROJ copy of NGA's 2.5' grid against GeographicLib's 1' grid at the common nodes (the data chain).
"""
import bz2
import gzip
import lzma
import math
import sys

import numpy as np

# ---------------------------------------------------------------------------------------------------------------------
# Constants of NGA's hsynth_WGS84.f (Holmes and Pavlis, 2008)
A_MODEL = 6378136.3
GM_MODEL = 3.986004415e14
A_ELL = 6378137.0
GM_ELL = 3.986004418e14
OMEGA = 7.292115e-5
C20_ELL = -0.484166774985e-3          # hsynth: the WGS84 ellipsoid given by its C20 (rf = 0)
INV_F = 298.257223563
ZETA0 = -0.41                         # NGA's zero-degree term of EGM2008
F = 1.0 / INV_F
E2 = F * (2.0 - F)
GAMMA_E = 9.7803253359                # WGS84 normal gravity at the equator
K_SOMIGLIANA = 0.00193185265241

NGA_TEST = [  # NGA's EGM2008 test points of hsynth_WGS84 (as quoted by NRL's TrackerComponentLibrary), tide free
    (37.0, 241.0, -26.151),
    (37.0, -119.0, -26.151),
    (36.0, 242.983333, -29.170),
    (90.0, 0.0, 14.899),
    (-90.0, 359.983333, -30.150),
    (-90.0, 0.0, -30.150),
]


def read_coefficients(path, nmax):
    c = np.zeros((nmax + 1, nmax + 1))
    s = np.zeros((nmax + 1, nmax + 1))
    with open(path) as fh:
        for line in fh:
            p = line.replace('D', 'E').split()
            if len(p) < 4:
                continue
            n, m = int(p[0]), int(p[1])
            if n <= nmax:
                c[n, m] = float(p[2])
                s[n, m] = float(p[3])
    return c, s


def normal_zonals(nmax):
    """Fully normalised even zonals of the WGS84 level ellipsoid (Heiskanen and Moritz 2-92), scaled to the model."""
    j2 = -C20_ELL * math.sqrt(5.0)
    e2 = E2
    out = {}
    for k in range(1, 6):
        n = 2 * k
        if n > nmax:
            break
        j2n = (-1) ** (k + 1) * 3.0 * e2 ** k / ((2 * k + 1) * (2 * k + 3)) * (1.0 - k + 5.0 * k * j2 / e2)
        c = -j2n / math.sqrt(4 * k + 1)
        out[n] = c * (GM_ELL / GM_MODEL) * (A_ELL / A_MODEL) ** n
    return out


def legendre(nmax, t):
    """Fully normalised associated Legendre functions (geodesy, no Condon-Shortley), t = sin(latitude): array
    (nmax+1, nmax+1, len(t))."""
    t = np.atleast_1d(t).astype(float)
    u = np.sqrt(np.maximum(0.0, 1.0 - t * t))
    p = np.zeros((nmax + 1, nmax + 1, t.size))
    p[0, 0] = 1.0
    for m in range(1, nmax + 1):
        f = math.sqrt((2 * m + 1) / (2 * m)) if m > 1 else math.sqrt(3.0)
        p[m, m] = f * u * p[m - 1, m - 1]
    for m in range(0, nmax):
        p[m + 1, m] = math.sqrt(2 * m + 3) * t * p[m, m]
    for m in range(0, nmax + 1):
        for n in range(m + 2, nmax + 1):
            a = math.sqrt((2 * n - 1) * (2 * n + 1) / ((n - m) * (n + m)))
            b = math.sqrt((2 * n + 1) * (n + m - 1) * (n - m - 1) / ((n - m) * (n + m) * (2 * n - 3)))
            p[n, m] = a * t * p[n - 1, m] - b * p[n - 2, m]
    return p


def geocentric(lat_deg):
    phi = np.radians(lat_deg)
    nrad = A_ELL / np.sqrt(1.0 - E2 * np.sin(phi) ** 2)
    rho = nrad * np.cos(phi)
    z = nrad * (1.0 - E2) * np.sin(phi)
    r = np.hypot(rho, z)
    return r, z / r


def normal_gravity(lat_deg):
    s2 = np.sin(np.radians(lat_deg)) ** 2
    return GAMMA_E * (1.0 + K_SOMIGLIANA * s2) / np.sqrt(1.0 - E2 * s2)


def undulation_rows(c, s, nmax, lats, lons_deg):
    """zeta* + zeta0 of hsynth (isw = 82 without the zeta-to-N correction) at every (lat, lon) of a grid."""
    dc = c.copy()
    for n, cn in normal_zonals(nmax).items():
        dc[n, 0] -= cn
    dc[0, :] = 0.0
    dc[1, :] = 0.0
    s = s.copy()
    s[0, :] = 0.0
    s[1, :] = 0.0
    lam = np.radians(np.asarray(lons_deg))
    m = np.arange(nmax + 1)
    cosm = np.cos(np.outer(m, lam))
    sinm = np.sin(np.outer(m, lam))
    out = np.empty((len(lats), len(lam)))
    chunk = 256
    for i0 in range(0, len(lats), chunk):
        la = np.asarray(lats[i0:i0 + chunk])
        r, t = geocentric(la)
        p = legendre(nmax, t)                                  # (n, m, k)
        q = (A_MODEL / r)[None, :] ** np.arange(nmax + 1)[:, None]   # (n, k)
        am = np.einsum('nmk,nk,nm->km', p, q, dc)
        bm = np.einsum('nmk,nk,nm->km', p, q, s)
        tpot = (GM_MODEL / r)[:, None] * (am @ cosm + bm @ sinm)
        out[i0:i0 + chunk] = tpot / normal_gravity(la)[:, None] + ZETA0
    return out


def undulation_points(c, s, nmax, pts):
    return np.array([undulation_rows(c, s, nmax, [la], [lo])[0, 0] for la, lo in pts])


# ---------------------------------------------------------------------------------------------------------------------
def load_nga(path):
    import tifffile
    g = tifffile.imread(path).astype(np.float64)        # 4321 x 8640, row 0 at 90N, column 0 at 180W, 2.5'
    lats = 90.0 - np.arange(g.shape[0]) * 2.5 / 60.0
    lons = -180.0 + np.arange(g.shape[1]) * 2.5 / 60.0
    return g, lats, lons


def weights(lats):
    w = np.cos(np.radians(lats))
    w[0] = w[-1] = (1.0 - math.cos(math.radians(2.5 / 120.0))) / math.radians(2.5 / 60.0)  # polar caps
    return w


def wstats(d, lats):
    w = np.broadcast_to(weights(lats)[:, None], d.shape)
    a = np.abs(d)
    mean = np.sum(w * d) / np.sum(w)
    rms = math.sqrt(np.sum(w * d * d) / np.sum(w))
    order = np.argsort(a, axis=None)
    cw = np.cumsum(w.ravel()[order]) / np.sum(w)
    p = lambda q: a.ravel()[order][np.searchsorted(cw, q)]
    return dict(mean=mean, rms=rms, p50=p(0.5), p95=p(0.95), p99=p(0.99), p999=p(0.999), max=a.max())


def fmt(st):
    return ' '.join(f"{k} {v:8.3f}" for k, v in st.items())


def bilinear_at(gr, la0, dlat, lats_q, lons_q):
    """Grid gr indexed [i, j], lat = la0 - i dlat (decreasing), lon = -180 + j dlat, periodic in lon."""
    fi = (la0 - lats_q) / dlat
    fj = (lons_q + 180.0) / dlat
    i = np.clip(np.floor(fi).astype(int), 0, gr.shape[0] - 2)
    j = np.floor(fj).astype(int)
    u = fi - i
    v = fj - j
    nj = gr.shape[1]
    g00 = gr[i, j % nj]; g01 = gr[i, (j + 1) % nj]; g10 = gr[i + 1, j % nj]; g11 = gr[i + 1, (j + 1) % nj]
    return (1 - u) * (1 - v) * g00 + (1 - u) * v * g01 + u * (1 - v) * g10 + u * v * g11


def cubic_w(x):
    """Catmull-Rom (Keys a = -0.5) weights of the 4 nodes -1, 0, 1, 2 at x in [0, 1)."""
    x2, x3 = x * x, x * x * x
    return (-0.5 * x3 + x2 - 0.5 * x, 1.5 * x3 - 2.5 * x2 + 1.0, -1.5 * x3 + 2.0 * x2 + 0.5 * x, 0.5 * x3 - 0.5 * x2)


def bicubic_at(gr, la0, dlat, lats_q, lons_q):
    fi = (la0 - lats_q) / dlat
    fj = (lons_q + 180.0) / dlat
    i = np.floor(fi).astype(int)
    j = np.floor(fj).astype(int)
    wu = cubic_w(fi - i)
    wv = cubic_w(fj - j)
    ni, nj = gr.shape
    out = np.zeros_like(lats_q, dtype=float)
    for a in range(4):
        ii = i - 1 + a
        # across a pole: the node on the other side of the pole, longitude + 180
        flip = (ii < 0) | (ii > ni - 1)
        iic = np.where(ii < 0, -ii, np.where(ii > ni - 1, 2 * (ni - 1) - ii, ii))
        for b in range(4):
            jj = j - 1 + b + np.where(flip, nj // 2, 0)
            out += wu[a] * wv[b] * gr[iic, jj % nj]
    return out


def mode_a1(nga_path, coef_path, nmax=70):
    g, lats, lons = load_nga(nga_path)
    c, s = read_coefficients(coef_path, nmax)
    print(f"# degree {nmax}: synthesis on the 2.5' grid ({g.shape[0]} x {g.shape[1]})", flush=True)
    n70 = undulation_rows(c, s, nmax, lats, lons)
    d = n70 - g
    np.save(f'diff{nmax}.npy', d.astype(np.float32))
    print("N_model - N_NGA (m), area weighted:", fmt(wstats(d, lats)))
    w = weights(lats)
    print(f"zero-degree check: weighted mean of (N_model - ZETA0) - N_NGA = {np.sum(w[:, None] * (d - ZETA0)) / (np.sum(w) * d.shape[1]):.4f} m"
          f" (NGA's term {ZETA0} m)")
    # degree-2 zonal of the difference: the tide-system signature k (9.9 - 29.6 sin^2 phi) cm = 0.3 * ... (zero - free)
    zon = np.mean(d, axis=1)
    sphi = np.sin(np.radians(lats))
    p2 = math.sqrt(5.0) * (1.5 * sphi ** 2 - 0.5)
    c2 = np.sum(w * zon * p2) / np.sum(w)
    sig = 0.3 * (0.099 - 0.296 * sphi ** 2)
    c2z = np.sum(w * sig * p2) / np.sum(w)
    print(f"degree-2 zonal (normalised) of the difference: {c2:.5f} m; that of zero tide - tide free: {c2z:.5f} m,"
          f" of mean tide - tide free: {c2z / 0.3 * 1.3:.5f} m")
    print("by latitude band (|lat| < 60, 60-80, > 80):")
    for lo, hi in ((0, 60), (60, 80), (80, 90.1)):
        sel = (np.abs(lats) >= lo) & (np.abs(lats) < hi)
        print(f"  {lo:2d}-{hi:4.1f}: {fmt(wstats(d[sel], lats[sel]))}")
    # the worst places, 1 deg cells
    a = np.abs(d)
    idx = np.argsort(a, axis=None)[::-1]
    seen = []
    print("worst places (one per 5 deg cell):")
    for k in idx:
        i, j = divmod(int(k), d.shape[1])
        cell = (int(lats[i] // 5), int(lons[j] // 5))
        if cell in seen:
            continue
        seen.append(cell)
        print(f"  lat {lats[i]:8.3f} lon {lons[j]:9.3f}: model {n70[i, j]:9.3f}  NGA {g[i, j]:9.3f}  diff {d[i, j]:8.3f}")
        if len(seen) >= 12:
            break
    pts = [(la, lo) for la, lo, _ in NGA_TEST]
    nm = undulation_points(c, s, nmax, pts)
    print("NGA test points (hsynth, degree 2190, isw = 82):")
    for (la, lo, ref), v in zip(NGA_TEST, nm):
        lo180 = (lo + 180.0) % 360.0 - 180.0
        gb = bicubic_at(g, 90.0, 2.5 / 60.0, np.array([la]), np.array([lo180]))[0]
        print(f"  {la:7.3f} {lo:11.6f}  NGA {ref:8.3f}  degree {nmax} {v:9.4f} ({v - ref:+7.3f})  2.5' grid bicubic {gb:9.4f} ({gb - ref:+7.4f})")
    for name, la, lo in (("Paris", 48.8566, 2.3522), ("Kourou", 5.236, -52.769), ("Cape Canaveral", 28.396, -80.605),
                         ("Baikonur", 45.965, 63.305), ("Everest", 27.988, 86.925), ("New Guinea", -5.0, 142.0),
                         ("South of India", 4.7, 78.8)):
        v = undulation_points(c, s, nmax, [(la, lo)])[0]
        gb = bicubic_at(g, 90.0, 2.5 / 60.0, np.array([la]), np.array([lo]))[0]
        print(f"  {name:16s} {la:8.3f} {lo:9.3f}: degree {nmax} {v:9.3f}  grid {gb:9.3f}  diff {v - gb:+7.3f}")


def mode_degrees(nga_path, coef_path):
    """Omission error alone: the grid minus its own spherical-harmonic content to degree L (rectangle quadrature)."""
    g, lats, lons = load_nga(nga_path)
    w = weights(lats) * math.radians(2.5 / 60.0)
    L = 360
    t = np.sin(np.radians(lats))
    f = np.fft.rfft(g, axis=1) / g.shape[1]          # f[:, m]: (a_m - i b_m)/2 for m > 0
    am = np.real(f[:, :L + 1])                       # <N cos m lambda>
    bm = -np.imag(f[:, :L + 1])                      # <N sin m lambda>
    cnm = np.zeros((L + 1, L + 1)); snm = np.zeros((L + 1, L + 1))
    # P_nm per row, row by row to keep memory down
    for i0 in range(0, len(lats), 128):
        p = legendre(L, t[i0:i0 + 128])               # (n, m, k)
        cnm += np.einsum('nmk,k,km->nm', p, w[i0:i0 + 128], am[i0:i0 + 128]) / 2.0
        snm += np.einsum('nmk,k,km->nm', p, w[i0:i0 + 128], bm[i0:i0 + 128]) / 2.0
    # (1/4pi) int (P_nm cos m lambda)^2 dOmega = 1, so c_nm = (1/4pi) int N P_nm cos m lambda dOmega
    #                                                     = (1/2) int <N cos m lambda> P_nm cos(phi) dphi
    np.save('nga_sh360.npy', np.stack([cnm, snm]))
    sub_lat = slice(0, None, 6)
    sub_lon = slice(0, None, 6)
    gl, gn = lats[sub_lat], lons[sub_lon]
    lam = np.radians(gn - lons[0])                   # the FFT phase origin is the first column, 180 W
    for deg in (70, 120, 180, 360):
        m = np.arange(deg + 1)
        cosm = np.cos(np.outer(m, lam)); sinm = np.sin(np.outer(m, lam))
        out = np.empty((len(gl), len(gn)))
        for i0 in range(0, len(gl), 128):
            p = legendre(deg, np.sin(np.radians(gl[i0:i0 + 128])))
            a = np.einsum('nmk,nm->km', p, cnm[:deg + 1, :deg + 1])
            b = np.einsum('nmk,nm->km', p, snm[:deg + 1, :deg + 1])
            out[i0:i0 + 128] = a @ cosm + b @ sinm
        d = out - g[sub_lat, sub_lon]
        print(f"grid content to degree {deg:3d} - grid (omission, 15' nodes): {fmt(wstats(d, gl))}", flush=True)
        if deg == 70:
            d70 = np.load('diff70.npy')[sub_lat, sub_lon]
            dd = d70 - d
            print(f"  model degree 70 - grid content to degree 70 (commission, tide, zeta-to-N to degree 70): {fmt(wstats(dd, gl))}")


def mode_grids(nga_path):
    g, lats, lons = load_nga(nga_path)
    sizes = []
    for k, label in ((2, "5'"), (4, "10'"), (6, "15'"), (12, "30'"), (24, "1 deg")):
        coarse = g[::k, ::k]                          # rows 90 .. -90 every k nodes (4320 divisible by every k)
        mask = np.ones(g.shape, bool)
        mask[::k, ::k] = False
        ii, jj = np.nonzero(mask[:, :])
        # every off-coarse node at |lat| < 89.9 (all of them for k <= 6; one row in 3 beyond for memory)
        if k >= 12:
            pass
        lq = lats[ii]; oq = lons[jj]
        dl = k * 2.5 / 60.0
        for name, f in (("bilinear", bilinear_at), ("bicubic", bicubic_at)):
            v = np.empty(ii.size)
            for s0 in range(0, ii.size, 4_000_000):
                v[s0:s0 + 4_000_000] = f(coarse, 90.0, dl, lq[s0:s0 + 4_000_000], oq[s0:s0 + 4_000_000])
            d = v - g[ii, jj]
            wq = np.cos(np.radians(lq))
            a = np.abs(d)
            order = np.argsort(a)
            cw = np.cumsum(wq[order]) / wq.sum()
            p = lambda q: a[order][np.searchsorted(cw, q)]
            print(f"{label:6s} {name:9s}: rms {math.sqrt(np.sum(wq * d * d) / wq.sum()):.4f}  p95 {p(0.95):.4f}"
                  f"  p99 {p(0.99):.4f}  p99.9 {p(0.999):.4f}  max {a.max():.4f} m", flush=True)
        # storage: int16 in mm would overflow (+-107 m); int16 of 3 mm steps over [-108, 88.6] (GeographicLib's form),
        # and in cm; raw and compressed
        q3 = np.round((coarse + 108.0) / 0.003).astype('<u2')
        qcm = np.round(coarse * 100.0).astype('<i2')
        delta = np.diff(qcm.astype(np.int32), axis=1, prepend=0).astype('<i2')   # row-wise differences
        for nm, arr in (("uint16 3 mm", q3), ("int16 cm", qcm), ("int16 cm, row deltas", delta)):
            raw = arr.tobytes()
            print(f"        {nm:22s}: {coarse.shape[0]} x {coarse.shape[1]}, raw {len(raw) / 1e6:7.2f} MB,"
                  f" gzip {len(gzip.compress(raw, 9)) / 1e6:6.2f} MB, xz {len(lzma.compress(raw, preset=9)) / 1e6:6.2f} MB")
        qerr = (np.round(coarse * 100.0) / 100.0 - coarse)
        print(f"        quantisation of cm: max {np.abs(qerr).max() * 1000:.1f} mm")


def mode_tide(nga_path):
    g, lats, lons = load_nga(nga_path)
    c, s = np.load('nga_sh360.npy')
    gl, gn = lats[::6], lons[::6]
    lam = np.radians(gn - lons[0])
    m = np.arange(71)
    cosm = np.cos(np.outer(m, lam)); sinm = np.sin(np.outer(m, lam))
    out = np.empty((len(gl), len(gn)))
    for i0 in range(0, len(gl), 128):
        p = legendre(70, np.sin(np.radians(gl[i0:i0 + 128])))
        out[i0:i0 + 128] = (np.einsum('nmk,nm->km', p, c[:71, :71]) @ cosm
                            + np.einsum('nmk,nm->km', p, s[:71, :71]) @ sinm)
    com = np.load('diff70.npy')[::6, ::6].astype(float) - (out - g[::6, ::6])
    sig = 0.3 * (0.099 - 0.296 * np.sin(np.radians(gl)) ** 2)     # zero tide - tide free, m
    w = np.cos(np.radians(gl))
    A = np.vstack([np.ones_like(sig), sig]).T
    print("coefficient of the zero-tide - tide-free signature (0: tide-free grid, -1: zero-tide grid)")
    for band in (40, 50, 60, 70, 80, 90):
        sel = np.abs(gl) <= band
        row = []
        for name, est in (("median", np.median(com, axis=1)), ("mean", np.mean(com, axis=1))):
            k = np.linalg.lstsq(A[sel] * np.sqrt(w[sel])[:, None], est[sel] * np.sqrt(w[sel]), rcond=None)[0][1]
            row.append(f"{name} {k:+.3f}")
        print(f"  |lat| <= {band:2d}: " + "  ".join(row))


def mode_nodes(nga_path, pgm_path):
    g, lats, lons = load_nga(nga_path)
    with open(pgm_path, 'rb') as fh:
        hdr = []
        while len(hdr) < 4:
            line = fh.readline()
            if line.startswith(b'#'):
                if b'Offset' in line or b'Scale' in line:
                    print(line.decode().strip())
                continue
            hdr += line.split()
        w, h = int(hdr[1]), int(hdr[2])
        data = np.frombuffer(fh.read(), dtype='>u2').reshape(h, w)
    # GeographicLib: row 0 at 90N, column 0 at 0E, 1' spacing; offset -108, scale 0.003 (read from the header)
    offset, scale = -108.0, 0.003
    # common nodes: every 5' (multiple of 1' and 2.5')
    gi = np.arange(0, g.shape[0], 2)              # 5' rows of the 2.5' grid
    gj = np.arange(0, g.shape[1], 2)
    li = gi * 5 // 2                              # rows of the 1' grid
    lj = ((gj * 5 // 2) + 180 * 60) % (360 * 60)  # 2.5' column j at lon -180 + j 2.5' -> 1' column of lon in [0, 360)
    gl = offset + scale * data[np.ix_(li, lj)].astype(float)
    d = gl - g[np.ix_(gi, gj)]
    print(f"GeographicLib egm2008-1 - PROJ us_nga_egm08_25 at 5' nodes: {fmt(wstats(d, lats[gi]))}")


def mode_isg(nga_path, out_path, lat_min, lat_max, lon_min, lon_max, step_minutes):
    """Writes an ISG 2.0 file of NGA's 2.5' nodes over an extent (deg) at a step (minutes, a multiple of 2.5): the
    conversion a user runs to load NGA's grid, and the extracts the tests read. Every value is NGA's node, %10.4f."""
    g, lats, lons = load_nga(nga_path)
    k = round(step_minutes / 2.5)
    if abs(k * 2.5 - step_minutes) > 1e-9:
        raise SystemExit("the step must be a multiple of 2.5'")
    step = step_minutes / 60.0
    rows = [round((90.0 - la) * 24) for la in np.arange(lat_max, lat_min - step / 2, -step)]
    cols = [round((lo + 180.0) * 24) % g.shape[1] for lo in np.arange(lon_min, lon_max + step / 2, step)]
    sub = g[np.ix_(rows, cols)]
    def dms(x):          # ISG's "%4d°%02d'%02d\"": exact for every multiple of 2.5'
        sec = round(abs(x) * 3600)
        return f"{'-' if x < 0 else ''}{sec // 3600}°{sec // 60 % 60:02d}'{sec % 60:02d}\"".rjust(11)

    head = [
        ("model name", ":", "EGM2008"), ("model year", ":", "2008"), ("model type", ":", "gravimetric"),
        ("data type", ":", "geoid"), ("data units", ":", "meters"), ("data format", ":", "grid"),
        ("data ordering", ":", "N-to-S, W-to-E"), ("ref ellipsoid", ":", "WGS84"), ("ref frame", ":", "---"),
        ("height datum", ":", "---"), ("tide system", ":", "tide-free"), ("coord type", ":", "geodetic"),
        ("coord units", ":", "dms"), ("map projection", ":", "---"), ("EPSG code", ":", "---"),
        ("lat min", "=", dms(lat_min)), ("lat max", "=", dms(lat_max)),
        ("lon min", "=", dms(lon_min)), ("lon max", "=", dms(lon_max)),
        ("delta lat", "=", dms(step)), ("delta lon", "=", dms(step)),
        ("nrows", "=", f"{sub.shape[0]:11d}"), ("ncols", "=", f"{sub.shape[1]:11d}"),
        ("nodata", "=", f"{-9999.0:11.4f}"), ("creation date", "=", "17/12/2026"), ("ISG format", "=", "2.0"),
    ]
    with open(out_path, 'w', newline='\n', encoding='utf-8') as fh:
        fh.write("EGM2008 geoid undulations, NGA's 2.5' grid (egm08_25, as distributed by PROJ, us_nga_egm08_25.tif),\n"
                 f"nodes taken every {step_minutes}' by tools/geoid_reference/geoid_measure.py (isg mode), unchanged.\n"
                 "Source: U.S. National Geospatial-Intelligence Agency (NGA), EGM2008; licence confirmed by S. Guillet,\n"
                 "2026-12-17.\n")
        fh.write("begin_of_head ================================================\n")
        for key, sep, val in head:
            fh.write(f"{key:<14s} {sep} {val}\n")
        fh.write("end_of_head ==================================================\n")
        for row in sub:
            fh.write(" ".join(f"{v:10.4f}" for v in row) + "\n")
    import os
    print(f"{out_path}: {sub.shape[0]} x {sub.shape[1]} nodes, {os.path.getsize(out_path) / 1e3:.1f} kB")


def read_isg_global(path):
    """The values of a global ISG grid written by mode isg (N-to-S, W-to-E, -180 to 180), as float32 then float64, the
    storage of GeoidModel."""
    text = open(path, encoding='utf-8').read().split('end_of_head', 1)[1].split('\n', 1)[1]
    rows = [[float(v) for v in line.split()] for line in text.split('\n') if line.strip()]
    return np.array(rows, dtype=np.float32).astype(np.float64)


def mode_bicubic_reference(isg_path, out_path, count):
    """Reference values of the bicubic of a global ISG grid at random points, the poles and the antimeridian, by the
    numpy Catmull-Rom of this file (bicubic_at, its pole crossing through longitude + 180): an implementation independent
    of GeoidModel's, for GeoidModelTests."""
    import json
    g = read_isg_global(isg_path)[:, :-1]          # the column of +180 repeats -180
    step = 180.0 / (g.shape[0] - 1)
    rng = np.random.default_rng(998)
    lat = np.concatenate([rng.uniform(-90, 90, count), [90.0, -90.0, 89.9, -89.9, 0.0, 45.0, -45.0, 1.0]])
    lon = np.concatenate([rng.uniform(-180, 180, count), [0.0, 0.0, 17.0, -163.0, 179.999, -179.999, 180.0, -180.0]])
    v = bicubic_at(g, 90.0, step, lat, np.where(lon >= 180.0, lon - 360.0, lon))
    points = [dict(latitude=float(a), longitude=float(b), undulation=float(c)) for a, b, c in zip(lat, lon, v)]
    with open(out_path, 'w') as fh:
        json.dump(dict(source=os.path.basename(isg_path), method="Catmull-Rom (Keys a = -1/2), numpy, geoid_measure.py",
                       points=points), fh, indent=1)
    print(f"{out_path}: {len(points)} points")


if __name__ == '__main__':
    import os
    mode = sys.argv[1]
    if mode == 'bicubic':
        mode_bicubic_reference(sys.argv[2], sys.argv[3], int(sys.argv[4]))
        sys.exit(0)
    if mode == 'isg':
        mode_isg(sys.argv[2], sys.argv[3], *(float(a) for a in sys.argv[4:9]))
        sys.exit(0)
    if mode == 'a1':
        mode_a1(sys.argv[2], sys.argv[3], int(sys.argv[4]) if len(sys.argv) > 4 else 70)
    elif mode == 'degrees':
        mode_degrees(sys.argv[2], sys.argv[3])
    elif mode == 'grids':
        mode_grids(sys.argv[2])
    elif mode == 'tide':
        mode_tide(sys.argv[2])
    elif mode == 'nodes':
        mode_nodes(sys.argv[2], sys.argv[3])
