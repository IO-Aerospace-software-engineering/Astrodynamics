"""Writes the Sun and the Moon from the centre of the Earth (ICRF axes, m and m/s), every 1800 s over 8 days on each side
of 2026-03-05T00:00:00Z, read by CSPICE (spiceypy) from de440s.bsp: the third bodies of BackwardReference.java.

Usage: python3 bodies.py <directory of the SPICE kernels> <output directory>
"""
import pathlib
import sys

import spiceypy

STEP, SPAN = 1800, 8 * 86400


def main(kernels, output):
    for name in ('latest_leapseconds.tls', 'de440s.bsp'):
        spiceypy.furnsh(str(pathlib.Path(kernels) / name))
    epoch = spiceypy.str2et('2026-03-05T00:00:00')
    # TDB - TT stays within 2 ms: over 8 days, its variation moves the Sun by less than 1 cm
    for body, name in ((10, 'sun'), (301, 'moon')):
        with open(pathlib.Path(output) / f'{name}.txt', 'w', encoding='ascii') as table:
            for seconds in range(-SPAN, SPAN + 1, STEP):
                state = 1e3 * spiceypy.spkgeo(body, epoch + seconds, 'J2000', 399)[0]
                table.write(' '.join([str(seconds), *(repr(float(value)) for value in state)]) + '\n')


if __name__ == '__main__':
    main(*sys.argv[1:3])
