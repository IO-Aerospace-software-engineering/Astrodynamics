/*
 * Probe of the design of #340 (ITRS with polar motion, an EOP provider). Not run by the build or the tests.
 *
 * It compares, on the epochs of the EOP data of earth_latest_high_prec.bpc (2000-01-01 to 2026-02-12, every 7.31 days
 * at varying times of day):
 *   - the IERS conventional GCRS -> ITRS rotation (SOFA, IAU 2006/2000A, dX/dY, xp/yp, UT1 and s' from IERS 20 C04,
 *     Lagrange interpolation of 4 points of xp, yp and UT1 - TAI), the reference;
 *   - the library's model (IAU 2006 precession, IAU 2000B nutation with the P03 adjustments, as Iau2006Model.CipXY)
 *     with the same EOP, with and without dX/dY: the managed ITRS the design proposes;
 *   - SPICE's ITRF93 (pxform J2000 -> ITRF93 from earth_latest_high_prec.bpc);
 *   - TIRS without EOP (Frame.TIRS) and TIRS with UT1 but no polar motion (new TirsFrame(eop)).
 * Modes: sweep (the above), predict (the bpc's predicted span against C04), interp (interpolation schemes),
 * finals (finals2000A's past values against C04).
 *
 * Build from the repository root:
 *   gcc -O2 -I external-lib/includeLinux -I external-lib/sofa-src tools/eop_reference/itrs_probe.c \
 *       external-lib/sofa-src/*.c external-lib/cspice.a -lm -o itrs_probe
 * Run (the EOP files are downloaded by hand, see README.md):
 *   ./itrs_probe <lsk> <earth bpc> <eopc04.1962-now> <finals2000A.all> sweep|predict|interp|finals
 */
#include "SpiceUsr.h"
#include "sofa.h"
#include "sofam.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#define AS2R (M_PI / 648000.0)
#define RE 6378137.0
#define NMAX 40000
static double cmjd[NMAX], cxp[NMAX], cyp[NMAX], cdut[NMAX], cdx[NMAX], cdy[NMAX];
static int cn = 0; /* C04 */
static double fmjd[NMAX], fxp[NMAX], fyp[NMAX], fdut[NMAX], fdx[NMAX], fdy[NMAX];
static int fn = 0; /* finals A */
static void readc04(const char *p) {
    FILE *f = fopen(p, "r");
    char l[512];
    while (fgets(l, 512, f)) {
        if (l[0] == '#')
            continue;
        int y, m, d, h;
        double mjd, x, yy, u, dx, dy;
        if (sscanf(l, "%d %d %d %d %lf %lf %lf %lf %lf %lf", &y, &m, &d, &h, &mjd, &x, &yy, &u, &dx, &dy) == 10) {
            cmjd[cn] = mjd;
            cxp[cn] = x * AS2R;
            cyp[cn] = yy * AS2R;
            cdut[cn] = u;
            cdx[cn] = dx * AS2R;
            cdy[cn] = dy * AS2R;
            cn++;
        }
    }
    fclose(f);
}
static double fld(const char *l, int a, int b) {
    char t[32];
    int n = b - a + 1;
    memcpy(t, l + a - 1, n);
    t[n] = 0;
    for (int i = 0; i < n; i++)
        if (t[i] != ' ')
            return atof(t);
    return NAN;
}
static void readfin(const char *p) {
    FILE *f = fopen(p, "r");
    char l[512];
    while (fgets(l, 512, f)) {
        if (strlen(l) < 80)
            continue;
        double x = fld(l, 19, 27);
        if (isnan(x))
            continue;
        fmjd[fn] = fld(l, 8, 15);
        fxp[fn] = x * AS2R;
        fyp[fn] = fld(l, 38, 46) * AS2R;
        fdut[fn] = fld(l, 59, 68);
        double dx = strlen(l) > 105 ? fld(l, 98, 106) : NAN, dy = strlen(l) > 124 ? fld(l, 117, 125) : NAN;
        fdx[fn] = isnan(dx) ? 0 : dx * 1e-3 * AS2R;
        fdy[fn] = isnan(dy) ? 0 : dy * 1e-3 * AS2R;
        fn++;
    }
    fclose(f);
}
/* TAI-UTC at an MJD (UTC) via SOFA */
static double taiutc(double mjd) {
    int iy, im, id;
    double fd, d;
    iauJd2cal(2400000.5, mjd, &iy, &im, &id, &fd);
    iauDat(iy, im, id, fd, &d);
    return d;
}
/* interpolate: mode 0 linear UT1-UTC naive, 1 linear of UT1-TAI, 2 Lagrange-4 of UT1-TAI */
static void interp(double *mj, double *xp, double *yp, double *dut, double *dx, double *dy, int n, double mjd, int mode,
                   double out[5]) {
    int lo = 0, hi = n - 1;
    while (hi - lo > 1) {
        int m = (lo + hi) / 2;
        if (mj[m] <= mjd)
            lo = m;
        else
            hi = m;
    }
    if (mode < 2) {
        double t = (mjd - mj[lo]) / (mj[lo + 1] - mj[lo]);
        double a0 = dut[lo], a1 = dut[lo + 1];
        if (mode == 1) {
            a0 -= taiutc(mj[lo]);
            a1 -= taiutc(mj[lo + 1]);
        }
        double u = a0 + t * (a1 - a0);
        if (mode == 1)
            u += taiutc(mjd);
        out[0] = xp[lo] + t * (xp[lo + 1] - xp[lo]);
        out[1] = yp[lo] + t * (yp[lo + 1] - yp[lo]);
        out[2] = u;
        out[3] = dx[lo] + t * (dx[lo + 1] - dx[lo]);
        out[4] = dy[lo] + t * (dy[lo + 1] - dy[lo]);
        return;
    }
    int s = lo - 1; /* 4 nodes, two on each side; clamped inward at the ends of the series, as LAGINT */
    if (s < 0)
        s = 0;
    if (s > n - 4)
        s = n - 4;
    double w[4];
    for (int i = 0; i < 4; i++) {
        w[i] = 1;
        for (int j = 0; j < 4; j++)
            if (j != i)
                w[i] *= (mjd - mj[s + j]) / (mj[s + i] - mj[s + j]);
    }
    for (int k = 0; k < 5; k++)
        out[k] = 0;
    double *arr[5] = {xp, yp, dut, dx, dy};
    for (int i = 0; i < 4; i++) {
        for (int k = 0; k < 5; k++) {
            double v = arr[k][s + i];
            if (k == 2)
                v -= taiutc(mj[s + i]);
            out[k] += w[i] * v;
        }
    }
    out[2] += taiutc(mjd);
}
static double gz = 0, gxy = 0;
static void decomp(double a[3][3], double b[3][3]) {
    double r[3][3], bt[3][3];
    iauTr(b, bt);
    iauRxr(a, bt, r);
    double z = fabs(r[1][0] - r[0][1]) / 2, xy = hypot(r[2][1] - r[1][2], r[0][2] - r[2][0]) / 2;
    if (z > gz)
        gz = z;
    if (xy > gxy)
        gxy = xy;
}
static double angle(double a[3][3], double b[3][3]) {
    double r[3][3], bt[3][3];
    iauTr(b, bt);
    iauRxr(a, bt, r);
    double c = (r[0][0] + r[1][1] + r[2][2] - 1) / 2;
    double sx = r[2][1] - r[1][2], sy = r[0][2] - r[2][0], sz = r[1][0] - r[0][1];
    return atan2(0.5 * sqrt(sx * sx + sy * sy + sz * sz), c);
}
/* library model of x,y: IAU 2006 precession + IAU 2000B nutation with P03 adjustments */
static void libxy(double tt1, double tt2, double *x, double *y) {
    double dp, de;
    iauNut00b(tt1, tt2, &dp, &de);
    double t = ((tt1 - DJ00) + tt2) / DJC;
    double fj2 = -2.7774e-6 * t;
    dp += dp * (0.4697e-6 + fj2);
    de += de * fj2;
    double epsa, rb[3][3], rp[3][3], rbp[3][3], rn[3][3], rbpn[3][3];
    iauPn06(tt1, tt2, dp, de, &epsa, rb, rp, rbp, rn, rbpn);
    iauBpn2xy(rbpn, x, y);
}
/* GCRS->ITRS (or TIRS when pm=0) */
static void c2t(double utc_mjd, double ut1mutc, double xp, double yp, double dx, double dy, int model, int pm,
                double r[3][3]) {
    double u1, u2, a1, a2, t1, t2, b1, b2;
    int iy, im, id;
    double fd;
    iauJd2cal(2400000.5, utc_mjd, &iy, &im, &id, &fd);
    iauDtf2d("UTC", iy, im, id, 0, 0, 0, &u1, &u2);
    u2 += fd;
    iauUtctai(u1, u2, &a1, &a2);
    iauTaitt(a1, a2, &t1, &t2);
    iauUtcut1(u1, u2, ut1mutc, &b1, &b2);
    double x, y, s;
    if (model == 0) {
        iauXy06(t1, t2, &x, &y);
    } else
        libxy(t1, t2, &x, &y);
    x += dx;
    y += dy;
    s = iauS06(t1, t2, x, y);
    double rc2i[3][3];
    iauC2ixys(x, y, s, rc2i);
    double era = iauEra00(b1, b2);
    double rpom[3][3];
    if (pm)
        iauPom00(xp, yp, iauSp00(t1, t2), rpom);
    else
        iauIr(rpom);
    iauC2tcio(rc2i, era, rpom, r);
}
static void spice(double utc_mjd, double r[3][3]) {
    int iy, im, id;
    double fd;
    iauJd2cal(2400000.5, utc_mjd, &iy, &im, &id, &fd);
    char s[80];
    int h = (int)(fd * 24);
    int mi = (int)((fd * 24 - h) * 60);
    double sec = ((fd * 24 - h) * 60 - mi) * 60;
    sprintf(s, "%04d-%02d-%02d %02d:%02d:%09.6f UTC", iy, im, id, h, mi, sec);
    double et;
    str2et_c(s, &et);
    pxform_c("J2000", "ITRF93", et, r);
}
int main(int argc, char **argv) {
    furnsh_c(argv[1]);
    furnsh_c(argv[2]);
    readc04(argv[3]);
    readfin(argv[4]);
    erract_c("SET", 0, "RETURN");
    errprt_c("SET", 0, "NONE");
    const char *mode = argv[5];
    if (!strcmp(mode,
                "sweep")) { /* 2000-01-01 .. 2026-02-12 (EOP data of the bpc), every 7.3 d at varying times of day */
        double m0 = 51544.0, m1 = 61083.0;
        double mx[8] = {0};
        int n = 0;
        double sum[8] = {0};
        for (double m = m0 + 0.137; m < m1; m += 7.31) {
            double e[5];
            interp(cmjd, cxp, cyp, cdut, cdx, cdy, cn, m, 2, e);
            double Rsp[3][3], Rref[3][3], RlibNoDxdy[3][3], RlibDxdy[3][3], Rtirs0[3][3], Rtirs1[3][3],
                RrefNoDxdy[3][3];
            spice(m, Rsp);
            if (failed_c()) {
                static int k = 0;
                if (k++ < 2) {
                    char msg[1841];
                    getmsg_c("LONG", 1840, msg);
                    printf("ERR %s\n", msg);
                }
                reset_c();
                continue;
            }
            c2t(m, e[2], e[0], e[1], e[3], e[4], 0, 1, Rref);     /* IERS: 2006/2000A + dX dY + EOP */
            c2t(m, e[2], e[0], e[1], 0, 0, 0, 1, RrefNoDxdy);     /* 2006/2000A no dX dY */
            c2t(m, e[2], e[0], e[1], 0, 0, 1, 1, RlibNoDxdy);     /* library model 2006/2000B + EOP, no dX dY */
            c2t(m, e[2], e[0], e[1], e[3], e[4], 1, 1, RlibDxdy); /* library model + dX dY */
            c2t(m, 0, 0, 0, 0, 0, 1, 0, Rtirs0);                  /* TIRS NullEop */
            c2t(m, e[2], 0, 0, 0, 0, 1, 0, Rtirs1);               /* TIRS with UT1 */
            double v[8] = {angle(RlibNoDxdy, Rref), angle(RlibDxdy, Rref),  angle(RrefNoDxdy, Rref),
                           angle(Rsp, Rref),        angle(Rsp, RlibNoDxdy), angle(Rtirs0, Rref),
                           angle(Rtirs1, Rref),     angle(Rsp, RlibDxdy)};
            decomp(Rsp, Rref);
            for (int k = 0; k < 8; k++) {
                if (v[k] > mx[k])
                    mx[k] = v[k];
                sum[k] += v[k] * v[k];
            }
            n++;
        }
        const char *nm[8] = {"ITRS lib model (2000B) + EOP, no dX/dY vs IERS ref",
                             "ITRS lib model + EOP + dX/dY vs IERS ref",
                             "SOFA 2000A + EOP no dX/dY vs IERS ref",
                             "SPICE ITRF93 vs IERS ref",
                             "SPICE ITRF93 vs ITRS lib+EOP (no dXdY)",
                             "TIRS NullEop vs IERS ref",
                             "TIRS UT1 (no pm) vs IERS ref",
                             "SPICE ITRF93 vs ITRS lib+EOP+dXdY"};
        printf("n=%d epochs 2000-01-01..2026-02-12 (C04, Lagrange-4)\n", n);
        printf("SPICE vs ref: max about z %.3f mas, max about x/y %.3f mas\n", gz / AS2R * 1e3, gxy / AS2R * 1e3);
        for (int k = 0; k < 8; k++)
            printf("%-48s max %.3e rad = %7.3f mas = %9.4f m  rms %.3f m\n", nm[k], mx[k], mx[k] / AS2R * 1e3,
                   mx[k] * RE, sqrt(sum[k] / n) * RE);
    }
    if (!strcmp(mode, "predict")) { /* bpc predictions past 2026-02-12, and finals A (bulletin A) vs C04 */
        for (double m = 61083.5; m < 61171; m += 7) {
            double e[5];
            interp(cmjd, cxp, cyp, cdut, cdx, cdy, cn, m, 2, e);
            double Rsp[3][3], Rref[3][3];
            spice(m, Rsp);
            if (failed_c()) {
                static int k = 0;
                if (k++ < 2) {
                    char msg[1841];
                    getmsg_c("LONG", 1840, msg);
                    printf("ERR %s\n", msg);
                }
                reset_c();
                continue;
            }
            c2t(m, e[2], e[0], e[1], e[3], e[4], 0, 1, Rref);
            printf("mjd %.1f lead %5.1f d  SPICE predicted vs C04 ref: %8.3f m\n", m, m - 61083, angle(Rsp, Rref) * RE);
        }
    }
    if (!strcmp(mode, "interp")) { /* interpolation: naive linear across leap second; linear vs Lagrange */
        double mx1 = 0, mx2 = 0, mp = 0;
        for (double m = 51544.05; m < 61083; m += 0.0917) {
            double a[5], b[5], c[5];
            interp(cmjd, cxp, cyp, cdut, cdx, cdy, cn, m, 0, a);
            interp(cmjd, cxp, cyp, cdut, cdx, cdy, cn, m, 1, b);
            interp(cmjd, cxp, cyp, cdut, cdx, cdy, cn, m, 2, c);
            double d1 = fabs(a[2] - c[2]), d2 = fabs(b[2] - c[2]);
            double dpm = hypot(b[0] - c[0], b[1] - c[1]);
            if (d1 > mx1)
                mx1 = d1;
            if (d2 > mx2)
                mx2 = d2;
            if (dpm > mp)
                mp = dpm;
        }
        double w = 7.292115e-5 * RE;
        printf("Polar motion: linear vs Lagrange-4: max %.3e mas = %.4f m\n", mp / AS2R * 1e3, mp * RE);
        printf("UT1: naive linear UT1-UTC vs Lagrange of UT1-TAI: max %.4f s = %.1f m equator\n", mx1, mx1 * w);
        printf("UT1: linear UT1-TAI vs Lagrange-4 UT1-TAI: max %.3e s = %.4f m equator\n", mx2, mx2 * w);
    }

    if (!strcmp(mode, "finals")) {
        double mx = 0, ss = 0;
        int n = 0;
        for (double m = 51544.3; m < 61340; m += 3.7) {
            double a[5], b[5];
            interp(cmjd, cxp, cyp, cdut, cdx, cdy, cn, m, 2, a);
            interp(fmjd, fxp, fyp, fdut, fdx, fdy, fn, m, 2, b);
            double R1[3][3], R2[3][3];
            c2t(m, a[2], a[0], a[1], 0, 0, 1, 1, R1);
            c2t(m, b[2], b[0], b[1], 0, 0, 1, 1, R2);
            double v = angle(R1, R2) * RE;
            if (v > mx)
                mx = v;
            ss += v * v;
            n++;
        }
        printf("finals2000A (Bulletin A, past values) vs 20 C04, ITRS lib model, 2000..2026-11: max %.4f m rms %.4f m "
               "n=%d\n",
               mx, sqrt(ss / n), n);
    }
    if (!strcmp(mode,
                "spicefinals")) { /* SPICE ITRF93 against the library model with finals2000A, 2016-12-01..2026-02-12 */
        double mx = 0, ss = 0, worst = 0;
        int n = 0;
        for (double m = 57723.137; m < 61083; m += 1.31) {
            double b[5], Rsp[3][3], R[3][3];
            if (taiutc(floor(m) + 1) != taiutc(floor(m)))
                continue; /* a UTC day of 86401 s: c2t and spice() map its fraction differently (a probe artefact) */
            interp(fmjd, fxp, fyp, fdut, fdx, fdy, fn, m, 2, b);
            spice(m, Rsp);
            if (failed_c()) {
                reset_c();
                continue;
            }
            c2t(m, b[2], b[0], b[1], 0, 0, 1, 1, R);
            double v = angle(Rsp, R);
            if (v > mx) {
                mx = v;
                worst = m;
            }
            ss += v * v;
            n++;
        }
        printf("SPICE ITRF93 vs library model + finals2000A, 2016-12..2026-02-12: max %.3e rad = %.3f mas = %.4f m, "
               "rms %.4f m, n=%d, worst MJD %.3f\n",
               mx, mx / AS2R * 1e3, mx * RE, sqrt(ss / n) * RE, n, worst);
    }
    if (!strcmp(mode, "onesided")) { /* last interval of a series: stencil [k-3..k] against the centred [k-2..k+1] */
        double mu = 0, mp = 0;
        for (int k = 3; k < cn - 2; k++) {
            if (cmjd[k] < 51544)
                continue;
            for (double f = 0.05; f < 1; f += 0.1) {
                double m = cmjd[k - 1] + f, a[5], c[5];
                interp(cmjd, cxp, cyp, cdut, cdx, cdy, k + 1, m, 2, a); /* series ending at node k */
                interp(cmjd, cxp, cyp, cdut, cdx, cdy, cn, m, 2, c);
                if (fabs(a[2] - c[2]) > mu)
                    mu = fabs(a[2] - c[2]);
                if (hypot(a[0] - c[0], a[1] - c[1]) > mp)
                    mp = hypot(a[0] - c[0], a[1] - c[1]);
            }
        }
        printf("One-sided stencil in the last interval vs centred, C04 2000..: UT1 %.3e s = %.4f m, pole %.3f mas = "
               "%.4f m\n",
               mu, mu * 7.292115e-5 * RE, mp / AS2R * 1e3, mp * RE);
    }
    return 0;
}
