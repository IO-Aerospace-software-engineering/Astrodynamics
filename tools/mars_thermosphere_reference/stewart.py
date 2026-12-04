# Stewart-type global-mean thermosphere of Mars (Stewart 1987) as Mars-GRAM 3.4 computes it:
# Justus, Johnson, James (1996) NASA TM-108513, eq. (2.1)-(2.4) and THRM109-113;
# Justus, James, Johnson (1996) NASA TM-108509, THERMOS (PRESSF, light gases).
# Heavy-gas fractions at the 1.26 nbar level: NSSDC bulk composition, O = 1 % (FF(5) = 0.01 of THERMOS).
import math
K = 1.380649e-23; AMU = 1.66053906660e-27
GM = 4.2828e13; R0 = 3389.5e3
PRESSF = 1.26e-4  # Pa
MASS = {'CO2': 44.0095, 'N2': 28.0134, 'Ar': 39.948, 'O2': 31.9988, 'CO': 28.0101, 'O': 15.9994,
        'He': 4.002602, 'H2': 2.01588, 'H': 1.00794}
BULK = {'CO2': 0.951, 'N2': 0.0259, 'Ar': 0.0194, 'O2': 0.0016, 'CO': 0.0006}

def params(f107_1au=130.0, rau=1.52366231):
    f = f107_1au / rau**2
    tinf = 156.3 + 0.9427 * f
    zf = (197.94 - 49.058 * rau) * 1e3
    tf = 113.7 + 0.5791 * f
    scale = (8.38 + 0.09725 * f) * 1e3
    return tinf, zf, tf, scale

def fractions(tinf):
    s = sum(BULK.values())
    ff = {k: v / s * 0.99 for k, v in BULK.items()}
    ff['O'] = 0.01
    # light gases, TM-108509 THERMOS (bars -> fraction of 1.26e-9 bar)
    ff['He'] = 3.3e-16 * tinf / 1.26e-9
    ff['H2'] = 2.4e-15 / 1.26e-9
    if tinf <= 330.0:
        pfh = 5.2e-16 * tinf * math.exp(-tinf / 70.0)
    else:
        r = 1440.0 / tinf; pfh = 5.8e-18 * math.sqrt(tinf) * math.exp(r) / (1.0 + r)
    ff['H'] = pfh / 1.26e-9
    return ff

def stewart(h, f107_1au=130.0, rau=1.52366231, species=None, light=True):
    tinf, zf, tf, scale = params(f107_1au, rau)
    rf = R0 + zf; gf = GM / rf**2
    zz = h - zf; ysc = zz / (1.0 + zz / rf)   # zz rF / (rF + zz), without its overflow
    tz = tinf - (tinf - tf) * math.exp(-ysc / scale)
    rho = 0.0; ptot = 0.0; parts = {}
    for sp, f in fractions(tinf).items():
        if not light and sp in ('He', 'H2', 'H'): continue
        hh = K * tinf / (gf * MASS[sp] * AMU)
        p = PRESSF * f * math.exp(-ysc / hh - (scale / hh) * math.log(tz / tf))
        n = p / (K * tz); r = n * MASS[sp] * AMU
        rho += r; ptot += p; parts[sp] = n
    return rho, tz, ptot, parts

if __name__ == '__main__':
    # Mars-GRAM 2021 sample, record 200: 398 km, Ls 172.8, T_inf 175.2, TF 136.5, ZF 118.445 (local values)
    print(params())
