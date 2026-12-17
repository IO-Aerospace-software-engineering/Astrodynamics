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
 * With --json, the reference of the library's internal IAU 2000A nutation (Iau2006Model.Nutation2000A and CipXY2000A,
 * #993) instead: on 400 epochs from 1990-01-01 to 2039-12 UTC, every 45 or 46 days at a time of day that changes from
 * one epoch to the next (the same pattern), one JSON object per epoch:
 *   utc                            the UTC label, to 0.1 us
 *   tt_days                        TT in days from J2000, the second part of the two-part date (2451545.0, days) the
 *                                  library forms; the test builds t = tt_days / 36525, the t of SOFA's routines
 *   nut00a_dpsi, nut00a_deps       iauNut00a (IAU 2000A, MHB2000)
 *   nut06a_dpsi, nut06a_deps       iauNut06a (IAU 2000A with the P03 adjustments)
 *   xys06a_x, xys06a_y             X, Y of iauXys06a: iauBpn2xy of iauPnm06a (iauPfw06, iauNut06a, iauFw2m)
 * every value printed with %.17g, so the C# side reads the very same doubles.
 *
 * Build and run from the repository root:
 *   gcc -O2 -I external-lib/includeLinux -I external-lib/sofa-src tools/sofa_reference/iers_rotation_ref.c \
 *       <every .c file of external-lib/sofa-src> -lm -o iers_rotation_ref
 *   ./iers_rotation_ref > tools/iers_rotation_cost/sofa_reference.csv
 *   ./iers_rotation_ref --json > IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SofaReference/nutation2000a_sweep.json
 */
#include <stdio.h>
#include <string.h>
#include "sofa.h"
#include "sofam.h"

/* The reference of Iau2000ANutationTests: 400 epochs, 1990 to 2040, as JSON. */
static int print_json(void)
{
    printf("[\n");
    const int count = 400;
    for (int k = 0; k < count; k++) {
        double mjd = 47892.0 + (double) ((k * 18262L) / count); /* 1990-01-01 + 45 or 46 days per epoch */
        int seconds = (int) ((k * 27449L) % 86400L);
        long ticks = (k * 7919L * 1009L) % 10000000L;

        int iy, im, id;
        double fd;
        iauJd2cal(DJM0, mjd, &iy, &im, &id, &fd);
        int hh = seconds / 3600, mm = (seconds / 60) % 60, ss = seconds % 60;

        double utc1, utc2, tai1, tai2, tt1, tt2;
        iauDtf2d("UTC", iy, im, id, hh, mm, ss + ticks * 1e-7, &utc1, &utc2);
        iauUtctai(utc1, utc2, &tai1, &tai2);
        iauTaitt(tai1, tai2, &tt1, &tt2);
        double tt = (tt1 - DJ00) + tt2;

        double dpsi0, deps0, dpsi, deps, rbpn[3][3], x, y;
        iauNut00a(DJ00, tt, &dpsi0, &deps0);
        iauNut06a(DJ00, tt, &dpsi, &deps);
        iauPnm06a(DJ00, tt, rbpn);
        iauBpn2xy(rbpn, &x, &y);

        printf("  {\"utc\": \"%04d-%02d-%02dT%02d:%02d:%02d.%07ld\", \"tt_days\": %.17g, "
               "\"nut00a_dpsi\": %.17g, \"nut00a_deps\": %.17g, \"nut06a_dpsi\": %.17g, \"nut06a_deps\": %.17g, "
               "\"xys06a_x\": %.17g, \"xys06a_y\": %.17g}%s\n",
               iy, im, id, hh, mm, ss, ticks, tt, dpsi0, deps0, dpsi, deps, x, y, k < count - 1 ? "," : "");
    }
    printf("]\n");
    return 0;
}

static void print_matrix(double m[3][3])
{
    for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++) printf(",%.17e", m[i][j]);
}

int main(int argc, char **argv)
{
    if (argc == 2 && strcmp(argv[1], "--json") == 0) return print_json();
    if (argc != 1) {
        fprintf(stderr, "usage: %s [--json]\n", argv[0]);
        return 1;
    }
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
