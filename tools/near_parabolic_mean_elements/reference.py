"""Reference of #845: mean elements of the near-parabolic band |e - 1| < 1e-6 given by a mean motion (an OMM).

For each set (n rev/day, e, M deg) it prints, at 50 digits (mpmath):
  - a = (mu / n^2)^(1/3), mu the GM of a geocentric orbit (TT, IERS Conventions 2010), and q = a (1 - e);
  - the true anomaly of the OMM's mean anomaly read as Kepler's (the mean anomaly of the theory, SGP4's), E - e sin E = M;
  - the true anomaly of the same number read as Barker's mean anomaly D + D^3/3 = M, nu = 2 atan D, the reading of the
    library within the band (#368, #459);
  - the error code of Vallado's sgp4init (python sgp4 2.27, WGS72OLD, mode 'a') on a TLE of these elements.
Developer tool, run by hand: python3 -I reference.py
"""
import mpmath as mp
from sgp4.api import Satrec, WGS72OLD

mp.mp.dps = 50
MU = mp.mpf("3.986004415e14")  # m^3/s^2, the GM of the Earth in TT, that of the library since 14.0.0 (BODY399_GM of gm_de440.tpc before)
SECONDS_PER_DAY = mp.mpf(86400)


def kepler_true_anomaly(e, m):
    e = mp.mpf(e)
    m = mp.mpf(m)
    # Kepler's equation on an ellipse, Newton from E = pi (converges for every e < 1)
    big_e = mp.pi
    for _ in range(200):
        big_e -= (big_e - e * mp.sin(big_e) - m) / (1 - e * mp.cos(big_e))
    return 2 * mp.atan2(mp.sqrt(1 + e) * mp.sin(big_e / 2), mp.sqrt(1 - e) * mp.cos(big_e / 2))


def barker_true_anomaly(m):
    m = mp.mpf(m)
    d = 2 * mp.sinh(mp.asinh(mp.mpf(3) / 2 * m) / 3)
    return 2 * mp.atan(d)


def sgp4_error(n_rev_day, e, m_deg):
    sat = Satrec()
    n_rad_min = float(mp.mpf(n_rev_day) * 2 * mp.pi / 1440)
    rad = float(mp.pi / 180)
    sat.sgp4init(WGS72OLD, 'a', 99999, 26000.5, 1e-4, 0.0, 0.0, e, 80.0 * rad, 51.64 * rad, m_deg * rad, n_rad_min,
                 120.0 * rad)
    err, _, _ = sat.sgp4(sat.jdsatepoch, sat.jdsatepochF)
    return sat.error, err


for n, e, m_deg in [(15.5, "0.9999995", 30.0), (15.5, "0.9999999", 30.0), (15.5, 1.0 - 1e-6, 30.0),
                    (0.0002, "0.9999995", 30.0)]:
    nn = mp.mpf(n) * 2 * mp.pi / SECONDS_PER_DAY
    a = mp.cbrt(MU / nn ** 2)
    q = a * (1 - mp.mpf(e))  # e a decimal string, or a double taken exactly (the band edge 1 - 1e-6)
    m = mp.mpf(m_deg) * mp.pi / 180
    nu_k = kepler_true_anomaly(e, m)
    nu_b = barker_true_anomaly(m)
    print(f"n={n} rev/day e={e!r} M={m_deg} deg: a={mp.nstr(a, 17)} m q={mp.nstr(q, 20)} m "
          f"nu(Kepler)={mp.nstr(nu_k, 20)} rad nu(Barker)={mp.nstr(nu_b * 180 / mp.pi, 17)} deg "
          f"sgp4init error={sgp4_error(n, float(e), m_deg)}")

# The bound for a bound Earth orbit: an apoapsis 2a inside the Earth's Hill sphere r_H = 1 au (GM_E / (3 GM_S))^(1/3)
# gives q = a (1 - e) < r_H / 2 * 1e-6
au = mp.mpf("1.495978707e11")
gm_sun = mp.mpf("1.3271244004127942e20")
r_h = au * mp.cbrt(MU / (3 * gm_sun))
print(f"Earth Hill radius {mp.nstr(r_h, 6)} m, largest perigee radius of a bound orbit in the band {mp.nstr(r_h / 2 * mp.mpf('1e-6'), 6)} m")
