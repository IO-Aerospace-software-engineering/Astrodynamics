"""Local contacts of the total solar eclipse of 2024-04-08 from NASA's Besselian elements (F. Espenak,
https://eclipse.gsfc.nasa.gov/SEbeselm/SEbeselm2001/SE2024Apr08Tbeselm.html, read 2026-12-18), the independent reference
of the contacts the probe computes with IsOcculted (#1012). The method is the Explanatory Supplement's local
circumstances: the observer's fundamental-plane coordinates (xi, eta, zeta), the penumbral and umbral radii there
(L1' = l1 - zeta tan f1, L2' = l2 - zeta tan f2), a contact where the distance to the shadow axis equals |L'|, solved
by bisection. Times are TT; the UTC labels take TT - UTC = 69.184 s (32.184 s + 37 leap seconds) and UT1 = UTC for the
hour angle, as the library's site does (NullEop), and NASA's own Delta T of 70.6 s for comparison."""
import math

T0 = 18.0  # TT hours
X = [-0.318157, 0.5117105, 0.0000326, -0.0000085]
Y = [0.219747, 0.2709586, -0.0000594, -0.0000047]
D = [7.58620, 0.014844, -0.000002]
L1 = [0.535813, 0.0000618, -0.0000128]
L2 = [-0.010274, 0.0000615, -0.0000127]
MU = [89.59122, 15.004084]
TAN_F1, TAN_F2 = 0.0046683, 0.0046450

LON, LAT, H = -96.8, 32.8, 200.0  # the probe's site, WGS84
A, F = 6378137.0, 1 / 298.257223563


def poly(c, t):
    return sum(a * t ** n for n, a in enumerate(c))


def observer():
    phi = math.radians(LAT)
    e2 = F * (2 - F)
    n = A / math.sqrt(1 - e2 * math.sin(phi) ** 2)
    rho_cos = (n + H) * math.cos(phi) / A
    rho_sin = (n * (1 - e2) + H) * math.sin(phi) / A
    return rho_cos, rho_sin


def distance_minus_radius(t_tt_hours, delta_t, umbra):
    t = t_tt_hours - T0
    rho_cos, rho_sin = observer()
    d = math.radians(poly(D, t))
    # Hour angle of the observer: mu is for the TT instant; the Earth turns by Delta T less (1.002738 deg per 240 s)
    h = math.radians(poly(MU, t) - 0.00417807 * delta_t + LON)
    xi = rho_cos * math.sin(h)
    eta = rho_sin * math.cos(d) - rho_cos * math.cos(h) * math.sin(d)
    zeta = rho_sin * math.sin(d) + rho_cos * math.cos(h) * math.cos(d)
    radius = abs(poly(L2, t) - zeta * TAN_F2) if umbra else poly(L1, t) - zeta * TAN_F1
    return math.hypot(poly(X, t) - xi, poly(Y, t) - eta) - radius


def contacts(delta_t):
    found = []
    for umbra in (False, True):
        step = 10.0 / 3600.0
        t = 15.5
        while t < 21.0:
            a, b = distance_minus_radius(t, delta_t, umbra), distance_minus_radius(t + step, delta_t, umbra)
            if a * b < 0:
                lo, hi = t, t + step
                for _ in range(60):
                    m = 0.5 * (lo + hi)
                    if (distance_minus_radius(m, delta_t, umbra) < 0) == (a < 0):
                        lo = m
                    else:
                        hi = m
                found.append(0.5 * (lo + hi))
            t += step
    return sorted(found)


def label(hours):
    s = hours * 3600.0
    return f"{int(s // 3600):02d}:{int(s % 3600 // 60):02d}:{s % 60:06.3f}"


for name, delta_t in (("TT - UT1 = 69.184 s (the library's UTC with UT1 = UTC)", 69.184), ("NASA's Delta T = 70.6 s", 70.6)):
    print(name)
    for c in contacts(delta_t):
        print(f"  TT {label(c)}  UT {label(c - delta_t / 3600.0)}")
