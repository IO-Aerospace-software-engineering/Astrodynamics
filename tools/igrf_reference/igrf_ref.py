#!/usr/bin/env python3
"""Independent IGRF-14 synthesis in double precision, the reference of the design of #1001.

Written from the published model (IAGA Working Group V-MOD, IGRF-14: Beggan et al., Earth Planets Space 78, 127,
2026, confirmed by S. Guillet, 2026-12-17): V = a sum_n sum_m (a/r)^(n+1) (g_n^m cos m phi + h_n^m sin m phi) P_n^m(cos theta),
Schmidt quasi-normalised P_n^m, a = 6371.2 km, B = -grad V; the main-field coefficients of the 5-year epochs
interpolated linearly in decimal years, the secular variation of the last epoch extrapolating it to 2030.0.
It reads the coefficient table igrf14coeffs.txt of NCEI (not committed) and runs no code of the IGRF programs.

Usage: igrf_ref.py igrf14coeffs.txt < lines "date itype alt colat elong"
  itype 1: geodetic (WGS84), alt the height in km; itype 2: geocentric, alt the radius in km.
  Writes north, east, down in nT, in the local frame of the input (the geodetic normal for itype 1).
"""
import math
import sys

A_REF = 6371.2  # km, the IGRF reference radius
WGS84_A = 6378.137  # km
WGS84_F = 1.0 / 298.257223563


class Igrf:
    def __init__(self, path):
        rows = [line.split() for line in open(path) if line.strip() and not line.startswith('#')]
        header = rows[1]  # g/h n m 1900.0 ... 2025.0 2025-30
        self.epochs = [float(x) for x in header[3:-1]]
        self.g, self.h, self.sv_g, self.sv_h = {}, {}, {}, {}
        for r in rows[2:]:
            kind, n, m = r[0], int(r[1]), int(r[2])
            vals = [float(x) for x in r[3:]]
            if kind == 'g':
                self.g[(n, m)], self.sv_g[(n, m)] = vals[:-1], vals[-1]
                self.h.setdefault((n, m), [0.0] * len(self.epochs))
                self.sv_h.setdefault((n, m), 0.0)
            else:
                self.h[(n, m)], self.sv_h[(n, m)] = vals[:-1], vals[-1]

    def coefficients(self, year, sv=False):
        """g, h (nT) at a decimal year, or their rates (nT/year) with sv."""
        e = self.epochs
        if year < e[0] or year > e[-1] + 5.0:
            raise ValueError('outside 1900.0 to 2030.0')
        if year >= e[-1]:
            dt = year - e[-1]
            if sv:
                return dict(self.sv_g), dict(self.sv_h)
            return ({k: self.g[k][-1] + dt * self.sv_g[k] for k in self.g},
                    {k: self.h[k][-1] + dt * self.sv_h[k] for k in self.h})
        i = min(int((year - e[0]) // 5.0), len(e) - 2)
        t = (year - e[i]) / 5.0
        if sv:
            return ({k: (v[i + 1] - v[i]) / 5.0 for k, v in self.g.items()},
                    {k: (v[i + 1] - v[i]) / 5.0 for k, v in self.h.items()})
        return ({k: (1 - t) * v[i] + t * v[i + 1] for k, v in self.g.items()},
                {k: (1 - t) * v[i] + t * v[i + 1] for k, v in self.h.items()})


def schmidt(nmax, theta):
    """Schmidt quasi-normalised P_n^m(cos theta) and dP_n^m/dtheta (Gauss recursion, then the Schmidt factors)."""
    ct, st = math.cos(theta), math.sin(theta)
    P = [[0.0] * (nmax + 1) for _ in range(nmax + 1)]
    dP = [[0.0] * (nmax + 1) for _ in range(nmax + 1)]
    P[0][0] = 1.0
    for n in range(1, nmax + 1):
        for m in range(n + 1):
            if n == m:
                P[n][m] = st * P[n - 1][m - 1]
                dP[n][m] = st * dP[n - 1][m - 1] + ct * P[n - 1][m - 1]
            else:
                k = ((n - 1) ** 2 - m ** 2) / ((2 * n - 1) * (2 * n - 3)) if n > 1 else 0.0
                p2 = P[n - 2][m] if n > 1 else 0.0
                d2 = dP[n - 2][m] if n > 1 else 0.0
                P[n][m] = ct * P[n - 1][m] - k * p2
                dP[n][m] = ct * dP[n - 1][m] - st * P[n - 1][m] - k * d2
    S = [[0.0] * (nmax + 1) for _ in range(nmax + 1)]
    S[0][0] = 1.0
    for n in range(1, nmax + 1):
        S[n][0] = S[n - 1][0] * (2 * n - 1) / n
        for m in range(1, n + 1):
            S[n][m] = S[n][m - 1] * math.sqrt((n - m + 1) * (2 if m == 1 else 1) / (n + m))
    for n in range(nmax + 1):
        for m in range(n + 1):
            P[n][m] *= S[n][m]
            dP[n][m] *= S[n][m]
    return P, dP


def field_geocentric(model, year, r, theta, phi, sv=False):
    """B_r, B_theta, B_phi (nT) at the geocentric radius r (km), colatitude theta and east longitude phi (rad).
    On the polar axis B_phi is its limit along the meridian phi (P_n^1 / sin theta -> dP_n^1/dtheta / cos theta)."""
    g, h = model.coefficients(year, sv)
    nmax = max(n for (n, m) in g if g[(n, m)] != 0.0 or h[(n, m)] != 0.0)
    P, dP = schmidt(nmax, theta)
    st = math.sin(theta)
    br = bt = bp = 0.0
    for n in range(1, nmax + 1):
        f = (A_REF / r) ** (n + 2)
        for m in range(n + 1):
            c, s = math.cos(m * phi), math.sin(m * phi)
            gnm, hnm = g[(n, m)], h[(n, m)]
            br += (n + 1) * f * (gnm * c + hnm * s) * P[n][m]
            bt -= f * (gnm * c + hnm * s) * dP[n][m]
            if m:
                q = P[n][m] / st if st != 0.0 else dP[n][m] / math.cos(theta)
                bp += f * m * (gnm * s - hnm * c) * q
    return br, bt, bp


def geodetic_to_geocentric(h, lat, a=WGS84_A, f=WGS84_F):
    """Geodetic latitude (rad) and height (km) -> geocentric radius (km), colatitude, psi = lat - geocentric lat."""
    e2 = f * (2 - f)
    sl, cl = math.sin(lat), math.cos(lat)
    N = a / math.sqrt(1 - e2 * sl * sl)
    rho, z = (N + h) * cl, (N * (1 - e2) + h) * sl
    latc = math.atan2(z, rho)
    return math.hypot(rho, z), math.pi / 2 - latc, lat - latc


def ned(model, year, lat, lon, h, geodetic=True, a=WGS84_A, f=WGS84_F, sv=False):
    """North, east, down (nT) in the local frame of the input: the geodetic normal when geodetic, radial otherwise."""
    if geodetic:
        r, theta, psi = geodetic_to_geocentric(h, lat, a, f)
    else:
        r, theta, psi = h, math.pi / 2 - lat, 0.0
    br, bt, bp = field_geocentric(model, year, r, theta, lon, sv)
    x, y, z = -bt, bp, -br
    cp, sp = math.cos(psi), math.sin(psi)
    return x * cp + z * sp, y, z * cp - x * sp


def elements(x, y, z):
    """Declination, inclination (deg), horizontal intensity and total intensity (nT)."""
    hh = math.hypot(x, y)
    return math.degrees(math.atan2(y, x)), math.degrees(math.atan2(z, hh)), hh, math.sqrt(hh * hh + z * z)


if __name__ == '__main__':
    model = Igrf(sys.argv[1])
    for line in sys.stdin:
        date, itype, alt, clt, lon = (float(x) for x in line.split())
        x, y, z = ned(model, date, math.radians(90 - clt), math.radians(lon), alt, itype == 1)
        print('%.6f %.6f %.6f' % (x, y, z))
