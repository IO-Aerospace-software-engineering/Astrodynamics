/*
 * SOFA references of the IAU 2006/2000A celestial-to-terrestrial chain for the measurements of #993
 * (tools/iers_rotation_cost): on 2030 epochs from 1990-01-01 to 2040-01-01 UTC, every 9 days at a time of day that
 * changes from one epoch to the next (the pattern of sofa_ref.c --sweep, with a sub-second part to 0.1 us), UT1 = UTC.
 *
 * TT and UT1 are given to SOFA as the two-part dates the library forms, (2451545.0, days from J2000), and those days
 * are printed with 17 significant digits, so the C# side reads the very same doubles.
 *
 * One CSV row per epoch:
 *   tt_days, ut1_days,
 *   xy06_x, xy06_y, s06            the series route: iauXy06, then iauS06 of that X, Y
 *   xys06a_x, xys06a_y, xys06a_s   the matrix route: iauXys06a (iauPnm06a = iauPfw06 + iauNut06a + iauFw2m, iauBpn2xy, iauS06)
 *   nut06a_dpsi, nut06a_deps       iauNut06a (IAU 2000A with the P03 adjustments)
 *   era                            iauEra00
 *   series_m00..m22                GCRS -> TIRS of the series route: iauC2tcio(iauC2ixys(xy06, s06), era, identity)
 *   matrix_m00..m22                GCRS -> TIRS of the matrix route: iauC2tcio(iauC2ixys(xys06a), era, identity)
 *   c2t06a_m00..m22                iauC2t06a with xp = yp = 0 (which keeps R3(s') of iauPom00)
 *
 * Build and run from the repository root:
 *   gcc -O2 -I external-lib/includeLinux -I external-lib/sofa-src tools/sofa_reference/iers_rotation_ref.c \
 *       <every .c file of external-lib/sofa-src> -lm -o iers_rotation_ref
 *   ./iers_rotation_ref > tools/iers_rotation_cost/sofa_reference.csv
 */
#include <stdio.h>
#include "sofa.h"
#include "sofam.h"

static void print_matrix(double m[3][3])
{
    for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++) printf(",%.17e", m[i][j]);
}

int main(void)
{
    printf("tt_days,ut1_days,xy06_x,xy06_y,s06,xys06a_x,xys06a_y,xys06a_s,nut06a_dpsi,nut06a_deps,era");
    const char *names[] = {"series", "matrix", "c2t06a"};
    for (int n = 0; n < 3; n++)
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++) printf(",%s_m%d%d", names[n], i, j);
    printf("\n");

    for (int k = 0; ; k++) {
        double mjd = 47892.0 + 9.0 * k;               /* 1990-01-01 + 9 k days */
        if (mjd > 66154.0) break;                     /* 2040-01-01 */
        int seconds = (int) ((k * 27449L) % 86400L);  /* time of day, whole seconds */
        long ticks = (k * 7919L * 1009L) % 10000000L; /* sub-second part, in 0.1 us */

        int iy, im, id;
        double fd;
        iauJd2cal(DJM0, mjd, &iy, &im, &id, &fd);
        int hh = seconds / 3600, mm = (seconds / 60) % 60, ss = seconds % 60;

        double utc1, utc2, tai1, tai2, tt1, tt2, ut11, ut12;
        iauDtf2d("UTC", iy, im, id, hh, mm, ss + ticks * 1e-7, &utc1, &utc2);
        iauUtctai(utc1, utc2, &tai1, &tai2);
        iauTaitt(tai1, tai2, &tt1, &tt2);
        iauUtcut1(utc1, utc2, 0.0, &ut11, &ut12);

        /* The library's two-part dates, printed to the bit and used for every SOFA call below. */
        double tt = (tt1 - DJ00) + tt2, ut1 = (ut11 - DJ00) + ut12;

        double x, y, s, xm, ym, sm, dpsi, deps, era, rc2i[3][3], rpom[3][3], series[3][3], matrix[3][3], c2t06a[3][3];
        iauXy06(DJ00, tt, &x, &y);
        s = iauS06(DJ00, tt, x, y);
        iauXys06a(DJ00, tt, &xm, &ym, &sm);
        iauNut06a(DJ00, tt, &dpsi, &deps);
        era = iauEra00(DJ00, ut1);
        iauIr(rpom);
        iauC2ixys(x, y, s, rc2i);
        iauC2tcio(rc2i, era, rpom, series);
        iauC2ixys(xm, ym, sm, rc2i);
        iauC2tcio(rc2i, era, rpom, matrix);
        iauC2t06a(DJ00, tt, DJ00, ut1, 0.0, 0.0, c2t06a);

        printf("%.17e,%.17e,%.17e,%.17e,%.17e,%.17e,%.17e,%.17e,%.17e,%.17e,%.17e",
               tt, ut1, x, y, s, xm, ym, sm, dpsi, deps, era);
        print_matrix(series);
        print_matrix(matrix);
        print_matrix(c2t06a);
        printf("\n");
    }
    return 0;
}
