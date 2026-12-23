/* The state of an OPM on the TEME axes of a REF_FRAME_EPOCH that is not its EPOCH, in ICRF, without the library: IAU SOFA.
 *
 * TEME -> GCRS = Q(t)^T . Rz(GMST82 - ERA) at the date of the axes, constant (the TEME is quasi-inertial): the route "cip_b" of
 * tools/teme_reference, IAU 2006 precession, IAU 2000B nutation, UT1 = UTC. For each date it prints the state and the
 * covariance the tests compare with, the covariance of the state a diagonal one on the TEME axes.
 *
 * gcc -O2 -I external-lib/includeLinux -I external-lib/sofa-src -o /tmp/teme_of_date \
 *     tools/opm_axes_reference/teme_of_date_ref.c $(ls external-lib/sofa-src/[a-z]*.c | grep -v t_sofa_c) -lm
 */
#include <math.h>
#include <stdio.h>
#include "sofa.h"

static const double state[2][3] = {{-3812441.7, 5190331.25, 2201004.5}, {-5211.0037, -4602.1145, 1842.0091}};
static const double variance[6] = {1.0e4, 2.5e5, 4.0e4, 1.0e-2, 4.0e-2, 9.0e-2}; /* m^2, m^2/s^2 */

/* The rotation TEME -> GCRS at a UTC date */
static void teme(int year, int month, int day, int hour, int minute, double second, double m[3][3])
{
    double u1, u2, a1, a2, t1, t2, dpsi, deps, epsa, x, y;
    double rb[3][3], rp[3][3], rbp[3][3], rn[3][3], rbpn[3][3], c2i[3][3], rz[3][3];
    iauDtf2d("UTC", year, month, day, hour, minute, second, &u1, &u2);
    iauUtctai(u1, u2, &a1, &a2);
    iauTaitt(a1, a2, &t1, &t2);
    iauNut00b(t1, t2, &dpsi, &deps);
    iauPn06(t1, t2, dpsi, deps, &epsa, rb, rp, rbp, rn, rbpn);
    iauBpn2xy(rbpn, &x, &y);
    iauC2ixys(x, y, iauS06(t1, t2, x, y), c2i);
    iauIr(rz);
    iauRz(iauGmst82(u1, u2) - iauEra00(u1, u2), rz); /* TEME -> TIRS -> CIRS, UT1 = UTC */
    iauTr(c2i, c2i);
    iauRxr(c2i, rz, m);
}

int main(void)
{
    static const struct { const char *utc; int y, mo, d, h, mi; double s; } dates[] = {
        {"2026-03-08T12:00:00", 2026, 3, 8, 12, 0, 0.0}, {"2026-03-01T12:00:00", 2026, 3, 1, 12, 0, 0.0},
        {"2025-03-08T12:00:00", 2025, 3, 8, 12, 0, 0.0}, {"2000-01-01T12:00:00", 2000, 1, 1, 12, 0, 0.0},
        {"2016-12-31T23:59:60.5", 2016, 12, 31, 23, 59, 60.5}};
    const int n = sizeof dates / sizeof dates[0];
    printf("{\n \"units\": \"m, m/s, m^2, m^2/s^2\",\n \"position\": [%.17g, %.17g, %.17g],\n \"velocity\": [%.17g, %.17g, %.17g],\n",
           state[0][0], state[0][1], state[0][2], state[1][0], state[1][1], state[1][2]);
    printf(" \"variances\": [%.17g, %.17g, %.17g, %.17g, %.17g, %.17g],\n \"dates\": [\n", variance[0], variance[1], variance[2],
           variance[3], variance[4], variance[5]);
    for (int k = 0; k < n; k++)
    {
        double m[3][3], r[3], v[3];
        teme(dates[k].y, dates[k].mo, dates[k].d, dates[k].h, dates[k].mi, dates[k].s, m);
        iauRxp(m, (double *)state[0], r);
        iauRxp(m, (double *)state[1], v);
        printf("  {\"utc\": \"%s\", \"position\": [%.17g, %.17g, %.17g], \"velocity\": [%.17g, %.17g, %.17g],\n   \"covariance\": [",
               dates[k].utc, r[0], r[1], r[2], v[0], v[1], v[2]);
        for (int b = 0; b < 2; b++)
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    double c = 0.0;
                    for (int l = 0; l < 3; l++) c += m[i][l] * variance[3 * b + l] * m[j][l];
                    printf("%s%.17g", b || i || j ? ", " : "", c);
                }
        printf("]}%s\n", k < n - 1 ? "," : "");
    }
    printf(" ]\n}\n");
    return 0;
}
