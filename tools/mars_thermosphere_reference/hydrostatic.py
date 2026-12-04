"""Reference densities of the Mars thermosphere (#431) by quadrature of the hydrostatic equation, independently of the
closed form of THERMOS (NASA TM-108509, THRM113): per species, ln p_i(h) = ln(p_F f_i) - int_ZF^h m_i g(z) / (k T(z)) dz,
g = GM / (R_M + z)^2, T the Bates profile of THRM109 in y = (z - ZF) r_F / (r_F + z - ZF); n_i = p_i / (k T(h)),
rho = sum n_i m_i. mpmath at 40 digits (mpmath.quad, tanh-sinh).

The inputs are those of the model: the regressions (2.1)-(2.4) of NASA TM-108513, the base pressure 1.26 nbar, the
NSSDC bulk composition scaled to 99 % with O 1 %, and the light gases of THERMOS (see stewart.py).

Prints the C# rows of MarsThermosphereTests.HydrostaticReference: F10.7 (sfu at 1 AU), R (AU), altitude (m), density (kg/m^3).
"""
import mpmath as mp

mp.mp.dps = 40
K = mp.mpf('1.380649e-23'); AMU = mp.mpf('1.66053906660e-27')
GM = mp.mpf('4.2828e13'); RM = mp.mpf('3389.5e3'); PF = mp.mpf('1.26e-4'); BAR = mp.mpf('1e5')
WEIGHTS = [mp.mpf(x) for x in ('44.0095', '28.0134', '39.948', '31.9988', '28.0101', '15.9994', '4.002602', '2.01588', '1.00794')]
BULK = [mp.mpf(x) for x in ('0.951', '0.0259', '0.0194', '0.0016', '0.0006')]


def reference(f107, rau, h):
    f107 = mp.mpf(f107); rau = mp.mpf(rau); h = mp.mpf(h)
    flux = f107 / rau ** 2
    tinf = mp.mpf('156.3') + mp.mpf('0.9427') * flux
    tf = mp.mpf('113.7') + mp.mpf('0.5791') * flux
    zf = (mp.mpf('197.94') - mp.mpf('49.058') * rau) * 1000
    scale = (mp.mpf('8.38') + mp.mpf('0.09725') * flux) * 1000
    rf = RM + zf
    fractions = [b / sum(BULK) * mp.mpf('0.99') for b in BULK] + [mp.mpf('0.01')]
    fractions.append(mp.mpf('3.3e-16') * tinf * BAR / PF)
    fractions.append(mp.mpf('2.4e-15') * BAR / PF)
    if tinf <= 330:
        hydrogen = mp.mpf('5.2e-16') * tinf * mp.exp(-tinf / 70)
    else:
        ratio = 1440 / tinf
        hydrogen = mp.mpf('5.8e-18') * mp.sqrt(tinf) * mp.exp(ratio) / (1 + ratio)
    fractions.append(hydrogen * BAR / PF)

    def temperature(z):
        y = (z - zf) * rf / (rf + z - zf)
        return tinf - (tinf - tf) * mp.exp(-y / scale)

    integral = mp.quad(lambda z: GM / (RM + z) ** 2 / (K * temperature(z)), [zf, (zf + h) / 2, h])
    t = temperature(h)
    rho = mp.mpf(0)
    for weight, fraction in zip(WEIGHTS, fractions):
        mass = weight * AMU
        rho += PF * fraction * mp.exp(-mass * integral) / (K * t) * mass
    return rho


if __name__ == '__main__':
    for f107 in ('70', '130', '200', '1000'):
        for rau in ('1.38', '1.52366231', '1.67'):
            for h in ('150e3', '200e3', '300e3', '500e3', '1000e3'):
                print(f'        {{ {f107}.0, {rau}, {h}, {mp.nstr(reference(f107, rau, h), 17, min_fixed=1, max_fixed=0)} }},')
