"""References of the goldens of KeplerianElementsTests at 60 digits (#473): closed forms of the doubles the tests give.

Each test builds KeplerianElements from doubles (an angle in degrees times Deg2Rad = fl(pi / 180), in double); the
reference is the value of the closed form for those doubles, evaluated with mpmath at 60 digits, so that it measures
the library alone. mu is the GM the library reads from gm_de440.tpc (CSPICE bodvcd_c, km^3/s^2 times 1e9 in doubles):
398600435507022.6 for the Earth, 1.3271244004127939e20 for the Sun (#473's measurement).

    true anomaly    E - e sin E = M solved by Newton's method at 60 digits, nu = 2 atan(sqrt((1 + e)/(1 - e)) tan(E/2))
                    in [0, 2 pi);
    state           p = a (1 - e^2), r = p / (1 + e cos nu) (cos nu, sin nu, 0), v = sqrt(mu / p) (-sin nu, e + cos nu, 0),
                    turned by R3(node) R1(i) R3(argument) (D. A. Vallado, Fundamentals of Astrodynamics and
                    Applications, 4th ed., 2013, algorithm 10 COE2RV; confirmed by S. Guillet, 2026-11-15);
    eccentricity vector   e P, P the perifocal x axis turned likewise;
    angular momentum      sqrt(mu p) W, W the perifocal z axis;
    energy                -mu / (2 a);
    perigee, apogee       a (1 - e) P and -a (1 + e) P.

Each value is printed in its shortest round-trip form ("R"), the double nearest the 60-digit value.

Run: python3 -I keplerian_elements_reference.py (needs mpmath 1.4.1).
"""
import mpmath as mp

mp.mp.dps = 60

MU_EARTH = mp.mpf(398600435507022.6)
MU_SUN = mp.mpf(1.3271244004127939e20)
DEG2RAD = 3.141592653589793 / 180.0  # Constants.Deg2Rad, a double


def d(x):
    """The double nearest x, in its shortest round-trip form."""
    return repr(float(x))


def deg(x):
    """An angle in degrees times Deg2Rad, as the tests compute it (one rounding, in double)."""
    return mp.mpf(x * DEG2RAD)


def rotation(node, inc, arg):
    """R3(node) R1(i) R3(argument): the columns P, Q, W of the perifocal frame."""
    cn, sn, ci, si, ca, sa = mp.cos(node), mp.sin(node), mp.cos(inc), mp.sin(inc), mp.cos(arg), mp.sin(arg)
    p = mp.matrix([cn * ca - sn * sa * ci, sn * ca + cn * sa * ci, sa * si])
    q = mp.matrix([-cn * sa - sn * ca * ci, -sn * sa + cn * ca * ci, ca * si])
    w = mp.matrix([sn * si, -cn * si, ci])
    return p, q, w


def true_anomaly(m, e):
    ea = m if e < 0.8 else mp.pi
    for _ in range(100):
        ea = ea - (ea - e * mp.sin(ea) - m) / (1 - e * mp.cos(ea))
    nu = 2 * mp.atan(mp.sqrt((1 + e) / (1 - e)) * mp.tan(ea / 2))
    return nu % (2 * mp.pi)


def state(a, e, inc, node, arg, m, mu):
    nu = true_anomaly(m, e)
    p_ = a * (1 - e * e)
    r = p_ / (1 + e * mp.cos(nu))
    P, Q, _ = rotation(node, inc, arg)
    pos = r * (mp.cos(nu) * P + mp.sin(nu) * Q)
    vel = mp.sqrt(mu / p_) * (-mp.sin(nu) * P + (e + mp.cos(nu)) * Q)
    return pos, vel


def main():
    print("TrueAnomaly10  nu (rad)", d(true_anomaly(deg(10.0), mp.mpf(0.5))))
    print("TrueAnomaly300 nu (rad)", d(true_anomaly(deg(300.0), mp.mpf(0.5))))

    pos, vel = state(mp.mpf(6.800803544958167E+06), mp.mpf(1.353139738203394E-03), deg(5.171921958517460E+01),
                     deg(3.257605322534260E+01), deg(1.062574316262159E+02), deg(4.541224977546975E+01), MU_EARTH)
    print("ToStateVector position (m)", ", ".join(d(c) for c in pos))
    print("ToStateVector velocity (m/s)", ", ".join(d(c) for c in vel))

    P, _, _ = rotation(mp.mpf(0.0), mp.mpf(0.0), mp.mpf(0.0))
    print("ExcentricityVector (e P)", ", ".join(d(mp.mpf(0.0918) * c) for c in P))

    a, e = mp.mpf(149753367811.78582), mp.mpf(0.0010241359778564595)
    print("SpecificAngularMomentum z (m^2/s)", d(mp.sqrt(MU_SUN * a * (1 - e * e))))

    print("SpecificOrbitalEnergy (J/kg)", d(-MU_EARTH / (2 * mp.mpf(6800811.78582))))

    P, _, _ = rotation(deg(40.0), deg(30.0), deg(50.0))
    print("PerigeeVector (m)", ", ".join(d(20000 * (1 - mp.mpf(0.5)) * c) for c in P))
    print("ApogeeVector (m)", ", ".join(d(-20000 * (1 + mp.mpf(0.5)) * c) for c in P))


if __name__ == "__main__":
    main()
