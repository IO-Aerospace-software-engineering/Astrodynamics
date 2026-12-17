/*
 * Probe of the design of #993 (ItrsFrame on the IERS conventional rotation: IAU 2006/2000A with the celestial pole
 * offsets dX, dY; the EOP reader extended with dX, dY and the Bulletin B columns). Not run by the build or the tests.
 *
 * Modes:
 *   model    The CIP X, Y of IAU 2000A (iauBpn2xy(iauPnm00a), IAU 2000 precession) minus those of IAU 2006/2000A
 *            (iauXy06), 1990 to 2040: the table every 5 years and least-squares fits (offset + rate, and + t^2).
 *   offsets  The celestial pole offsets of finals2000A, Bulletin A (cols 98-106, 117-125, flag 96 = I) and Bulletin B
 *            (cols 166-175, 176-185), against IERS 20 C04 at the daily nodes, raw and converted to IAU 2006/2000A
 *            (dX06 = dX00 + X00 - X06, the same for Y), per span: mean, RMS and largest of each component and of the
 *            offset vector.
 *   eop      Bulletin A (past, flag I) and Bulletin B against 20 C04 at the nodes: x_p, y_p, UT1 - UTC, dX, dY (the
 *            offsets converted), per span; the dates of the columns (first and last MJD, gaps, flags).
 *   sweep    The GCRS -> ITRS rotation on epochs every 7.31 days at varying times of day, 1990-01-01 to the end of 20 C04,
 *            against the IERS reference (SOFA, IAU 2006/2000A, dX/dY, x_p, y_p, UT1 and s' from 20 C04): (a) IAU
 *            2006/2000A with the finals Bulletin A EOP, no dX/dY; (b) + Bulletin A dX/dY raw; (c) + Bulletin A dX/dY
 *            converted; (d) Bulletin B where it is given, Bulletin A after (pole, UT1, dX/dY converted); (e) the present
 *            library model (IAU 2006 precession, IAU 2000B nutation with the P03 adjustments, as itrs_ref.c) with the
 *            finals EOP, no dX/dY. EOP interpolated as the library does: Lagrange's polynomial of 4 points (LAGINT of
 *            interp.f, the window clamped at the ends) of x_p, y_p, UT1 - TAI and of dX, dY; no sub-daily terms.
 *   predict  The predicted offsets of Bulletin A (flag 96 = P) and the end of the offset columns against the end of the
 *            pole and UT1 columns; on 20 C04 2010 to its end, the error of dX = dY = 0 against holding the last value,
 *            d days after the last offset.
 *   interp   dX, dY: Lagrange's polynomial of 4 points against linear interpolation, on 20 C04 and on finals A.
 *
 * Build from the repository root:
 *   gcc -O2 -I external-lib/sofa-src tools/eop_reference/iers_conventional_probe.c external-lib/sofa-src/[a-z]*.c -lm \
 *       -o iers_conventional_probe
 * Run (the EOP files are downloaded by hand, see README.md):
 *   ./iers_conventional_probe <eopc04.1962-now> <finals2000A.all> model|offsets|eop|sweep|predict|interp
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "sofa.h"
#include "sofam.h"

#define RE 6378137.0
#define OMEGA 7.292115e-5     /* rad/s, Earth rotation, for UT1 on the ground */
#define MAS (DAS2R * 1e-3)    /* one milliarcsecond in rad */
#define UAS (DAS2R * 1e-6)    /* one microarcsecond in rad */
#define DAY0 37000            /* MJD of index 0 of the daily arrays */
#define NDAY 26000
#define NONE NAN

/* A daily series indexed by MJD - DAY0: x_p, y_p (rad), UT1 - UTC (s), dX, dY (rad); NaN where absent */
typedef struct {
    double xp[NDAY], yp[NDAY], dut[NDAY], dx[NDAY], dy[NDAY];
    char flagPole[NDAY], flagUt1[NDAY], flagNut[NDAY];
} Series;

static Series c04, finA, finB;

static void clear(Series *s) {
    for (int i = 0; i < NDAY; i++) {
        s->xp[i] = s->yp[i] = s->dut[i] = s->dx[i] = s->dy[i] = NONE;
        s->flagPole[i] = s->flagUt1[i] = s->flagNut[i] = ' ';
    }
}

static void readC04(const char *path) {
    FILE *f = fopen(path, "r");
    if (!f) {
        fprintf(stderr, "cannot read %s\n", path);
        exit(1);
    }
    char l[512];
    clear(&c04);
    while (fgets(l, sizeof l, f)) {
        if (l[0] == '#')
            continue;
        int y, m, d, h;
        double mjd, x, yy, u, dx, dy;
        if (sscanf(l, "%d %d %d %d %lf %lf %lf %lf %lf %lf", &y, &m, &d, &h, &mjd, &x, &yy, &u, &dx, &dy) != 10)
            continue;
        int i = (int)mjd - DAY0;
        c04.xp[i] = x * DAS2R;
        c04.yp[i] = yy * DAS2R;
        c04.dut[i] = u;
        /* C04 holds dX = dY = 0 before 1984 (no VLBI): absent */
        c04.dx[i] = (dx == 0 && dy == 0) ? NONE : dx * DAS2R;
        c04.dy[i] = (dx == 0 && dy == 0) ? NONE : dy * DAS2R;
    }
    fclose(f);
}

/* The number of the columns [a, b] (1-based) of a line, NaN when blank */
static double field(const char *l, int a, int b) {
    char t[32];
    int len = (int)strlen(l);
    if (len < a)
        return NONE;
    int n = (b < len ? b : len) - a + 1;
    memcpy(t, l + a - 1, n);
    t[n] = 0;
    for (int i = 0; i < n; i++)
        if (t[i] != ' ' && t[i] != '\n' && t[i] != '\r')
            return atof(t);
    return NONE;
}

static char flag(const char *l, int c) { return (int)strlen(l) >= c ? l[c - 1] : ' '; }

static void readFinals(const char *path) {
    FILE *f = fopen(path, "r");
    if (!f) {
        fprintf(stderr, "cannot read %s\n", path);
        exit(1);
    }
    char l[512];
    clear(&finA);
    clear(&finB);
    while (fgets(l, sizeof l, f)) {
        double mjd = field(l, 8, 15);
        if (isnan(mjd))
            continue;
        int i = (int)mjd - DAY0;
        finA.xp[i] = field(l, 19, 27) * DAS2R;
        finA.yp[i] = field(l, 38, 46) * DAS2R;
        finA.dut[i] = field(l, 59, 68);
        finA.dx[i] = field(l, 98, 106) * MAS;
        finA.dy[i] = field(l, 117, 125) * MAS;
        finA.flagPole[i] = flag(l, 17);
        finA.flagUt1[i] = flag(l, 58);
        finA.flagNut[i] = flag(l, 96);
        finB.xp[i] = field(l, 135, 144) * DAS2R;
        finB.yp[i] = field(l, 145, 154) * DAS2R;
        finB.dut[i] = field(l, 155, 165);
        finB.dx[i] = field(l, 166, 175) * MAS;
        finB.dy[i] = field(l, 176, 185) * MAS;
    }
    fclose(f);
}

/* TT (two-part JD) of an MJD in UTC */
static void ttOfUtc(double mjd, double *t1, double *t2) {
    int iy, im, id;
    double fd, u1, u2, a1, a2;
    iauJd2cal(2400000.5, mjd, &iy, &im, &id, &fd);
    iauDtf2d("UTC", iy, im, id, 0, 0, 0, &u1, &u2);
    u2 += fd;
    iauUtctai(u1, u2, &a1, &a2);
    iauTaitt(a1, a2, t1, t2);
}

/* X00 - X06 and Y00 - Y06 (rad) at a TT date */
static void modelDifference(double t1, double t2, double *ddx, double *ddy) {
    double r[3][3], x0, y0, x6, y6;
    iauPnm00a(t1, t2, r);
    iauBpn2xy(r, &x0, &y0);
    iauXy06(t1, t2, &x6, &y6);
    *ddx = x0 - x6;
    *ddy = y0 - y6;
}

/* Converts the offsets of a series (wrt IAU 2000A) to IAU 2006/2000A in place: dX06 = dX00 + X00 - X06 */
static void convert(Series *s) {
    for (int i = 0; i < NDAY; i++) {
        if (isnan(s->dx[i]))
            continue;
        double t1, t2, ddx, ddy;
        ttOfUtc(i + DAY0, &t1, &t2);
        modelDifference(t1, t2, &ddx, &ddy);
        s->dx[i] += ddx;
        s->dy[i] += ddy;
    }
}

static double taiUtc(double mjd) {
    int iy, im, id;
    double fd, d;
    iauJd2cal(2400000.5, mjd, &iy, &im, &id, &fd);
    iauDat(iy, im, id, fd, &d);
    return d;
}

/*
 * The library's interpolation at a UTC MJD: Lagrange's polynomial of 4 nodes (LAGINT of interp.f, two on each side, the
 * window clamped inward at the ends of the series, the series being the days of [first, last]) of x_p, y_p, UT1 - TAI,
 * dX, dY; linear = 1 interpolates linearly instead. out: xp, yp, UT1 - UTC, dX, dY. Returns 0 when a node is absent.
 */
static int interpolate(const Series *s, int first, int last, double mjd, int linear, double out[5]) {
    int n = last - first + 1;
    double p = mjd - first;
    int lower = (int)floor(p);
    if (lower < 0)
        lower = 0;
    if (lower > n - 2)
        lower = n - 2;
    const double *arr[5] = {s->xp, s->yp, s->dut, s->dx, s->dy};
    for (int k = 0; k < 5; k++)
        out[k] = 0;
    if (linear) {
        double t = p - lower;
        for (int k = 0; k < 5; k++) {
            double a = arr[k][first + lower - DAY0], b = arr[k][first + lower + 1 - DAY0];
            if (k == 2) {
                a -= taiUtc(first + lower);
                b -= taiUtc(first + lower + 1);
            }
            out[k] = a + t * (b - a);
        }
    } else {
        int s0 = lower - 1;
        if (s0 < 0)
            s0 = 0;
        if (s0 > n - 4)
            s0 = n - 4;
        for (int i = 0; i < 4; i++) {
            double w = 1;
            for (int j = 0; j < 4; j++)
                if (j != i)
                    w *= (p - (s0 + j)) / (double)(i - j);
            for (int k = 0; k < 5; k++) {
                double v = arr[k][first + s0 + i - DAY0];
                if (k == 2)
                    v -= taiUtc(first + s0 + i);
                out[k] += w * v;
            }
        }
    }
    out[2] += taiUtc(mjd);
    for (int k = 0; k < 5; k++)
        if (isnan(out[k]))
            return 0;
    return 1;
}

/* The CIP of the present library model: IAU 2006 precession, IAU 2000B nutation with the P03 adjustments */
static void libraryXy(double t1, double t2, double *x, double *y) {
    double dp, de, epsa, rb[3][3], rp[3][3], rbp[3][3], rn[3][3], rbpn[3][3];
    iauNut00b(t1, t2, &dp, &de);
    double t = ((t1 - DJ00) + t2) / DJC, fj2 = -2.7774e-6 * t;
    dp += dp * (0.4697e-6 + fj2);
    de += de * fj2;
    iauPn06(t1, t2, dp, de, &epsa, rb, rp, rbp, rn, rbpn);
    iauBpn2xy(rbpn, x, y);
}

/* GCRS -> ITRS at a UTC MJD; model 0 IAU 2006/2000A (iauXy06), 1 the library model */
static void c2t(double mjd, const double e[5], int withOffsets, int model, double r[3][3]) {
    int iy, im, id;
    double fd, u1, u2, a1, a2, t1, t2, b1, b2, x, y;
    iauJd2cal(2400000.5, mjd, &iy, &im, &id, &fd);
    iauDtf2d("UTC", iy, im, id, 0, 0, 0, &u1, &u2);
    u2 += fd;
    iauUtctai(u1, u2, &a1, &a2);
    iauTaitt(a1, a2, &t1, &t2);
    iauUtcut1(u1, u2, e[2], &b1, &b2);
    if (model == 0)
        iauXy06(t1, t2, &x, &y);
    else
        libraryXy(t1, t2, &x, &y);
    if (withOffsets) {
        x += e[3];
        y += e[4];
    }
    double rc2i[3][3], rpom[3][3];
    iauC2ixys(x, y, iauS06(t1, t2, x, y), rc2i);
    iauPom00(e[0], e[1], iauSp00(t1, t2), rpom);
    iauC2tcio(rc2i, iauEra00(b1, b2), rpom, r);
}

/* The angle of a b^T */
static double angle(double a[3][3], double b[3][3]) {
    double r[3][3], bt[3][3];
    iauTr(b, bt);
    iauRxr(a, bt, r);
    double c = (r[0][0] + r[1][1] + r[2][2] - 1) / 2;
    double sx = r[2][1] - r[1][2], sy = r[0][2] - r[2][0], sz = r[1][0] - r[0][1];
    return atan2(0.5 * sqrt(sx * sx + sy * sy + sz * sz), c);
}

/* Spans of the statistics (MJD UTC) */
/* 20 C04 holds an outlier of the pole on 1992-06-25 and 26 (MJD 48798, 48799: y_p 36 mas off the days around it, which
   finals A and B do not have); span 1990-2000* is 1990-2000 without the epochs within 1 day of it */
#define NSPAN 6
static const double spanStart[NSPAN] = {47892, 51544, 55197, 47892, 47892, 59945}; /* 1990, 2000, 2010, 1990, 1990, 2023 */
static const double spanEnd[NSPAN] = {51544, 55197, 99999, 99999, 51544, 99999};
static const char *spanName[NSPAN] = {"1990-2000", "2000-2010", "2010-end ", "1990-end ", "1990-2000*", "2023-end "};
#define GLITCH_FIRST 48797.0
#define GLITCH_LAST 48801.0

typedef struct {
    double sum, sum2, max, at; /* at: the MJD of the largest, when known */
    int n;
} Stat;

static double currentMjd = NAN;

static void add(Stat *s, double v) {
    s->sum += v;
    s->sum2 += v * v;
    if (fabs(v) > s->max) {
        s->max = fabs(v);
        s->at = currentMjd;
    }
    s->n++;
}
static double mean(const Stat *s) { return s->n ? s->sum / s->n : NAN; }
static double rms(const Stat *s) { return s->n ? sqrt(s->sum2 / s->n) : NAN; }

static void addSpans(Stat st[NSPAN], double mjd, double v) {
    currentMjd = mjd;
    for (int k = 0; k < NSPAN; k++)
        if (mjd >= spanStart[k] && mjd < spanEnd[k] && !(k == 4 && mjd > GLITCH_FIRST && mjd < GLITCH_LAST))
            add(&st[k], v);
}

static int firstDay(const double *a) {
    for (int i = 0; i < NDAY; i++)
        if (!isnan(a[i]))
            return i + DAY0;
    return -1;
}
static int lastDay(const double *a) {
    for (int i = NDAY - 1; i >= 0; i--)
        if (!isnan(a[i]))
            return i + DAY0;
    return -1;
}
static int gaps(const double *a) {
    int f = firstDay(a), l = lastDay(a), g = 0;
    for (int m = f; m <= l; m++)
        if (isnan(a[m - DAY0]))
            g++;
    return g;
}
static const char *date(int mjd) {
    static char text[8][16];
    static int k = 0;
    int iy, im, id;
    double fd;
    iauJd2cal(2400000.5, mjd, &iy, &im, &id, &fd);
    k = (k + 1) % 8;
    sprintf(text[k], "%04d-%02d-%02d", iy, im, id);
    return text[k];
}

static void modeModel(void) {
    printf("X00 - X06, Y00 - Y06 (uas): IAU 2000A (iauPnm00a) minus IAU 2006/2000A (iauXy06), 0h TT on 1 January\n");
    for (int y = 1990; y <= 2040; y += 5) {
        double d1, d2, ddx, ddy;
        iauCal2jd(y, 1, 1, &d1, &d2);
        modelDifference(d1, d2, &ddx, &ddy);
        printf("  %d  dX %9.3f  dY %9.3f\n", y, ddx / UAS, ddy / UAS);
    }
    /* Least squares on 10-day samples, 1990-2040, t in Julian centuries from J2000 TT */
    for (int degree = 1; degree <= 2; degree++) {
        for (int c = 0; c < 2; c++) {
            double ata[3][3] = {{0}}, atb[3] = {0};
            int m = degree + 1;
            for (double jd = 2447892.5; jd <= 2466155.5; jd += 10) {
                double ddx, ddy, t = (jd - DJ00) / DJC, v, phi[3] = {1, t, t * t};
                modelDifference(jd, 0, &ddx, &ddy);
                v = (c == 0 ? ddx : ddy) / UAS;
                for (int i = 0; i < m; i++) {
                    atb[i] += phi[i] * v;
                    for (int j = 0; j < m; j++)
                        ata[i][j] += phi[i] * phi[j];
                }
            }
            /* Gauss elimination */
            double a[3][4];
            for (int i = 0; i < m; i++) {
                for (int j = 0; j < m; j++)
                    a[i][j] = ata[i][j];
                a[i][m] = atb[i];
            }
            for (int i = 0; i < m; i++)
                for (int k = i + 1; k < m; k++) {
                    double f = a[k][i] / a[i][i];
                    for (int j = i; j <= m; j++)
                        a[k][j] -= f * a[i][j];
                }
            double coef[3] = {0};
            for (int i = m - 1; i >= 0; i--) {
                double s = a[i][m];
                for (int j = i + 1; j < m; j++)
                    s -= a[i][j] * coef[j];
                coef[i] = s / a[i][i];
            }
            double maxRes = 0;
            for (double jd = 2447892.5; jd <= 2466155.5; jd += 1) {
                double ddx, ddy, t = (jd - DJ00) / DJC;
                modelDifference(jd, 0, &ddx, &ddy);
                double v = (c == 0 ? ddx : ddy) / UAS, f = coef[0] + coef[1] * t + coef[2] * t * t;
                if (fabs(v - f) > maxRes)
                    maxRes = fabs(v - f);
            }
            if (degree == 1)
                printf("fit %s, offset + rate: %.2f + %.2f t uas (t Julian centuries TT from J2000), largest residual "
                       "%.2f uas\n",
                       c == 0 ? "dX" : "dY", coef[0], coef[1], maxRes);
            else
                printf("fit %s, quadratic: %.2f + %.2f t + %.2f t^2 uas, largest residual %.2f uas\n",
                       c == 0 ? "dX" : "dY", coef[0], coef[1], coef[2], maxRes);
        }
    }
}

/* Offsets of a series against C04 at the nodes, per span: mean and RMS of dX and dY, largest and RMS of the vector */
static void compareOffsets(const char *name, const Series *s, int (*use)(const Series *, int)) {
    Stat sx[NSPAN] = {{0}}, sy[NSPAN] = {{0}}, sv[NSPAN] = {{0}};
    for (int i = 0; i < NDAY; i++) {
        if (isnan(s->dx[i]) || isnan(c04.dx[i]) || (use && !use(s, i)))
            continue;
        double ex = s->dx[i] - c04.dx[i], ey = s->dy[i] - c04.dy[i];
        addSpans(sx, i + DAY0, ex / UAS);
        addSpans(sy, i + DAY0, ey / UAS);
        addSpans(sv, i + DAY0, hypot(ex, ey) / UAS);
    }
    printf("%s\n", name);
    for (int k = 0; k < NSPAN; k++)
        printf("  %s n %5d  dX mean %8.1f rms %7.1f  dY mean %8.1f rms %7.1f  |d| max %7.1f rms %7.1f uas = max %.4f m "
               "rms %.4f m\n",
               spanName[k], sv[k].n, mean(&sx[k]), rms(&sx[k]), mean(&sy[k]), rms(&sy[k]), sv[k].max, rms(&sv[k]),
               sv[k].max * UAS * RE, rms(&sv[k]) * UAS * RE);
}

static int observedNutation(const Series *s, int i) { return s->flagNut[i] == 'I'; }
static int observedPoleUt1(const Series *s, int i) { return s->flagPole[i] == 'I' && s->flagUt1[i] == 'I'; }

static void modeOffsets(void) {
    printf("Celestial pole offsets against IERS 20 C04 (IAU 2006/2000A) at the daily nodes; 1 uas = %.4f mm\n",
           UAS * RE * 1e3);
    /* Yearly means: C04's offsets, A raw - C04, B raw - C04 and X00 - X06 (a drift of the offsets of one series against
       the other equal to X00 - X06 would tell a series wrt IAU 2000A) */
    printf("Yearly means (uas): C04 dX dY | A raw - C04 | B raw - C04 | X00 - X06, Y00 - Y06 (mid-year)\n");
    for (int y = 1985; y <= 2026; y++) {
        double d1, d2, e1, e2;
        iauCal2jd(y, 1, 1, &d1, &d2);
        iauCal2jd(y + 1, 1, 1, &e1, &e2);
        Stat cx = {0}, cy = {0}, ax = {0}, ay = {0}, bx = {0}, by = {0};
        for (int m = (int)d2; m < (int)e2; m++) {
            int i = m - DAY0;
            if (isnan(c04.dx[i]))
                continue;
            add(&cx, c04.dx[i] / UAS);
            add(&cy, c04.dy[i] / UAS);
            if (!isnan(finA.dx[i]) && finA.flagNut[i] == 'I') {
                add(&ax, (finA.dx[i] - c04.dx[i]) / UAS);
                add(&ay, (finA.dy[i] - c04.dy[i]) / UAS);
            }
            if (!isnan(finB.dx[i])) {
                add(&bx, (finB.dx[i] - c04.dx[i]) / UAS);
                add(&by, (finB.dy[i] - c04.dy[i]) / UAS);
            }
        }
        double t1, t2, ddx, ddy;
        ttOfUtc(d2 + 182, &t1, &t2);
        modelDifference(t1, t2, &ddx, &ddy);
        printf("  %d n %3d  C04 %7.1f %7.1f | A-C04 %7.1f %7.1f | B-C04 %7.1f %7.1f | %7.1f %7.1f\n", y, cx.n, mean(&cx),
               mean(&cy), mean(&ax), mean(&ay), mean(&bx), mean(&by), ddx / UAS, ddy / UAS);
    }
    /* Regression with an intercept of (series - C04) on X00 - X06 (and Y), daily: a series wrt IAU 2000A against C04 wrt
       IAU 2006/2000A gives a slope of -1, two series on one reference 0 */
    {
        const Series *src[2] = {&finA, &finB};
        const char *srcName[2] = {"A", "B"};
        int from[2] = {51544, 55197};
        for (int k = 0; k < 2; k++)
            for (int f = 0; f < 2; f++) {
                double sl[2];
                for (int c = 0; c < 2; c++) {
                    double sx = 0, sy = 0, sxx = 0, sxy = 0;
                    int n = 0;
                    for (int i = from[f] - DAY0; i < NDAY; i++) {
                        const Series *s = src[k];
                        if (isnan(s->dx[i]) || isnan(c04.dx[i]) || (k == 0 && s->flagNut[i] != 'I'))
                            continue;
                        double t1, t2, ddx, ddy;
                        ttOfUtc(i + DAY0, &t1, &t2);
                        modelDifference(t1, t2, &ddx, &ddy);
                        double x = (c == 0 ? ddx : ddy) / UAS, y = (c == 0 ? s->dx[i] - c04.dx[i] : s->dy[i] - c04.dy[i]) / UAS;
                        sx += x;
                        sy += y;
                        sxx += x * x;
                        sxy += x * y;
                        n++;
                    }
                    sl[c] = (sxy - sx * sy / n) / (sxx - sx * sx / n);
                }
                printf("Slope of %s - C04 on X00 - X06 (dX) and Y00 - Y06 (dY), daily from %s: %.3f, %.3f (-1 for a series wrt "
                       "IAU 2000A)\n",
                       srcName[k], date(from[f]), sl[0], sl[1]);
            }
    }
    /* The error of dX = dY = 0: the size of the offsets themselves */
    {
        Stat sv[NSPAN] = {{0}};
        for (int i = 0; i < NDAY; i++)
            if (!isnan(c04.dx[i]))
                addSpans(sv, i + DAY0, hypot(c04.dx[i], c04.dy[i]) / UAS);
        printf("|(dX, dY)| of C04, the error of dX = dY = 0\n");
        for (int k = 0; k < NSPAN; k++)
            printf("  %s n %5d  max %7.1f rms %7.1f uas = max %.4f m rms %.4f m\n", spanName[k], sv[k].n, sv[k].max,
                   rms(&sv[k]), sv[k].max * UAS * RE, rms(&sv[k]) * UAS * RE);
    }
    compareOffsets("Bulletin A raw (wrt IAU 2000A per the readme)", &finA, observedNutation);
    compareOffsets("Bulletin B raw", &finB, NULL);
    Series *a = malloc(sizeof(Series)), *b = malloc(sizeof(Series));
    *a = finA;
    *b = finB;
    convert(a);
    convert(b);
    compareOffsets("Bulletin A converted (dX + X00 - X06)", a, observedNutation);
    compareOffsets("Bulletin B converted (dX + X00 - X06)", b, NULL);
    /* the opposite sign, as a check of the direction of the conversion */
    Series *w = malloc(sizeof(Series));
    *w = finA;
    for (int i = 0; i < NDAY; i++)
        if (!isnan(w->dx[i])) {
            double t1, t2, ddx, ddy;
            ttOfUtc(i + DAY0, &t1, &t2);
            modelDifference(t1, t2, &ddx, &ddy);
            w->dx[i] -= ddx;
            w->dy[i] -= ddy;
        }
    compareOffsets("Bulletin A converted with the opposite sign (dX - X00 + X06), check", w, observedNutation);
    free(a);
    free(b);
    free(w);
}

static void compareEop(const char *name, const Series *s, int (*use)(const Series *, int), int offsetsToo) {
    Stat sp[NSPAN] = {{0}}, su[NSPAN] = {{0}}, sn[NSPAN] = {{0}};
    for (int i = 0; i < NDAY; i++) {
        if (isnan(s->xp[i]) || isnan(c04.xp[i]) || (use && !use(s, i)))
            continue;
        double m = i + DAY0;
        addSpans(sp, m, hypot(s->xp[i] - c04.xp[i], s->yp[i] - c04.yp[i]) / MAS);
        addSpans(su, m, (s->dut[i] - c04.dut[i]) * 1e3);
        if (offsetsToo && !isnan(s->dx[i]) && !isnan(c04.dx[i]) && s->flagNut[i] != 'P')
            addSpans(sn, m, hypot(s->dx[i] - c04.dx[i], s->dy[i] - c04.dy[i]) / MAS);
    }
    printf("%s\n", name);
    for (int k = 0; k < NSPAN; k++) {
        printf("  %s n %5d  pole max %6.3f [%.0f] rms %6.3f mas (%.3f / %.3f m)  UT1 max %6.4f [%.0f] rms %6.4f ms "
               "(%.3f / %.3f m)",
               spanName[k], sp[k].n, sp[k].max, sp[k].at, rms(&sp[k]), sp[k].max * MAS * RE, rms(&sp[k]) * MAS * RE,
               su[k].max, su[k].at, rms(&su[k]), su[k].max * 1e-3 * OMEGA * RE, rms(&su[k]) * 1e-3 * OMEGA * RE);
        if (offsetsToo)
            printf("  dXdY max %6.3f [%.0f] rms %6.3f mas (%.3f / %.3f m)", sn[k].max, sn[k].at, rms(&sn[k]),
                   sn[k].max * MAS * RE, rms(&sn[k]) * MAS * RE);
        printf("\n");
    }
}

static void modeEop(void) {
    printf("Columns of finals2000A (first .. last MJD, days missing inside)\n");
    struct {
        const char *name;
        const double *a;
    } cols[] = {{"A pole", finA.xp}, {"A UT1", finA.dut}, {"A dX/dY", finA.dx}, {"B pole", finB.xp},
                {"B UT1", finB.dut},  {"B dX/dY", finB.dx}, {"C04 pole", c04.xp}, {"C04 dX/dY", c04.dx}};
    for (int k = 0; k < 8; k++)
        printf("  %-10s %d (%s) .. %d (%s), %d missing\n", cols[k].name, firstDay(cols[k].a), date(firstDay(cols[k].a)),
               lastDay(cols[k].a), date(lastDay(cols[k].a)), gaps(cols[k].a));
    int lastIPole = -1, lastIUt1 = -1, lastINut = -1, firstPNut = -1, lastPNutEarly = -1;
    for (int i = 0; i < NDAY; i++) {
        if (finA.flagPole[i] == 'I')
            lastIPole = i + DAY0;
        if (finA.flagUt1[i] == 'I')
            lastIUt1 = i + DAY0;
        if (finA.flagNut[i] == 'I')
            lastINut = i + DAY0;
        if (finA.flagNut[i] == 'P' && i + DAY0 > 50000 && firstPNut < 0)
            firstPNut = i + DAY0;
        if (finA.flagNut[i] == 'P' && i + DAY0 < 50000)
            lastPNutEarly = i + DAY0;
    }
    printf("  A flags: last I pole %d (%s), last I UT1 %d (%s), last I dX/dY %d (%s), first P dX/dY %d (%s); dX/dY "
           "flagged P before 1995 up to %d (%s)\n",
           lastIPole, date(lastIPole), lastIUt1, date(lastIUt1), lastINut, date(lastINut), firstPNut, date(firstPNut),
           lastPNutEarly, date(lastPNutEarly));
    printf("  B ends %d days before the last observed (I) pole of A, %d days before the last observed dX/dY of A\n",
           lastIPole - lastDay(finB.xp), lastINut - lastDay(finB.dx));
    /* daily or 5-day: count the days of B whose value differs from the day before */
    int changed = 0, total = 0;
    for (int m = firstDay(finB.xp) + 1; m <= lastDay(finB.xp); m++) {
        total++;
        if (finB.xp[m - DAY0] != finB.xp[m - 1 - DAY0])
            changed++;
    }
    printf("  B x_p changes from one day to the next on %d of %d days\n", changed, total);

    /* the offsets raw: see mode offsets, finals2000A and C04 give them on one reference */
    Series *a = malloc(sizeof(Series)), *b = malloc(sizeof(Series));
    *a = finA;
    *b = finB;
    printf("\nAgainst IERS 20 C04 at the daily nodes (pole: |(dx_p, dy_p)|; UT1: UT1 - UTC; dX/dY raw; ground m at "
           "%.0f m; [the MJD of the largest])\n",
           RE);
    compareEop("Bulletin A, past values (flags I)", a, observedPoleUt1, 1);
    compareEop("Bulletin B", b, NULL, 1);
    /* B against A, the past values */
    Stat sp[NSPAN] = {{0}}, su[NSPAN] = {{0}};
    for (int i = 0; i < NDAY; i++)
        if (!isnan(finB.xp[i]) && finA.flagPole[i] == 'I') {
            addSpans(sp, i + DAY0, hypot(finB.xp[i] - finA.xp[i], finB.yp[i] - finA.yp[i]) / MAS);
            addSpans(su, i + DAY0, (finB.dut[i] - finA.dut[i]) * 1e3);
        }
    printf("Bulletin B against Bulletin A\n");
    for (int k = 0; k < NSPAN; k++)
        printf("  %s pole max %6.3f rms %6.3f mas  UT1 max %6.4f rms %6.4f ms\n", spanName[k], sp[k].max, rms(&sp[k]),
               su[k].max, rms(&su[k]));
    /* The last 60 days of B against C04 */
    Stat lp = {0}, lu = {0}, ln = {0}, ap = {0}, au = {0}, an = {0};
    int lb = lastDay(finB.xp);
    for (int m = lb - 59; m <= lb; m++) {
        int i = m - DAY0;
        add(&lp, hypot(b->xp[i] - c04.xp[i], b->yp[i] - c04.yp[i]) / MAS);
        add(&lu, (b->dut[i] - c04.dut[i]) * 1e3);
        add(&ln, hypot(b->dx[i] - c04.dx[i], b->dy[i] - c04.dy[i]) / MAS);
        add(&ap, hypot(a->xp[i] - c04.xp[i], a->yp[i] - c04.yp[i]) / MAS);
        add(&au, (a->dut[i] - c04.dut[i]) * 1e3);
        add(&an, hypot(a->dx[i] - c04.dx[i], a->dy[i] - c04.dy[i]) / MAS);
    }
    printf("The last 60 days of B (%s .. %s) against C04: pole max %.3f rms %.3f mas, UT1 max %.4f rms %.4f ms, dX/dY "
           "max %.3f rms %.3f mas\n",
           date(lb - 59), date(lb), lp.max, rms(&lp), lu.max, rms(&lu), ln.max, rms(&ln));
    printf("A on the same days against C04:                    pole max %.3f rms %.3f mas, UT1 max %.4f rms %.4f ms, "
           "dX/dY max %.3f rms %.3f mas\n",
           ap.max, rms(&ap), au.max, rms(&au), an.max, rms(&an));
    /* Yearly RMS against C04 from 2015: when B became the current C04 */
    printf("Yearly RMS against C04 (pole mas, UT1 ms, dX/dY mas): A (flags I) | B\n");
    for (int y = 2015; y <= 2026; y++) {
        double d1, d2, e1, e2;
        iauCal2jd(y, 1, 1, &d1, &d2);
        iauCal2jd(y + 1, 1, 1, &e1, &e2);
        Stat q[6] = {{0}};
        for (int m = (int)d2; m < (int)e2; m++) {
            int i = m - DAY0;
            if (isnan(c04.xp[i]))
                continue;
            if (finA.flagPole[i] == 'I') {
                add(&q[0], hypot(finA.xp[i] - c04.xp[i], finA.yp[i] - c04.yp[i]) / MAS);
                add(&q[1], (finA.dut[i] - c04.dut[i]) * 1e3);
                if (finA.flagNut[i] == 'I')
                    add(&q[2], hypot(finA.dx[i] - c04.dx[i], finA.dy[i] - c04.dy[i]) / MAS);
            }
            if (!isnan(finB.xp[i])) {
                add(&q[3], hypot(finB.xp[i] - c04.xp[i], finB.yp[i] - c04.yp[i]) / MAS);
                add(&q[4], (finB.dut[i] - c04.dut[i]) * 1e3);
                add(&q[5], hypot(finB.dx[i] - c04.dx[i], finB.dy[i] - c04.dy[i]) / MAS);
            }
        }
        printf("  %d  A %6.3f %7.4f %6.3f | B %6.3f %7.4f %6.3f\n", y, rms(&q[0]), rms(&q[1]), rms(&q[2]), rms(&q[3]),
               rms(&q[4]), rms(&q[5]));
    }
    free(a);
    free(b);
}

/* A series of B where B is given, A after; the offsets converted or not */
static void mergeBThenA(Series *out, int converted) {
    Series *b = malloc(sizeof(Series));
    *out = finA;
    *b = finB;
    if (converted) {
        convert(out);
        convert(b);
    }
    for (int i = 0; i < NDAY; i++)
        if (!isnan(b->xp[i])) {
            out->xp[i] = b->xp[i];
            out->yp[i] = b->yp[i];
            out->dut[i] = b->dut[i];
            out->dx[i] = b->dx[i];
            out->dy[i] = b->dy[i];
        }
    free(b);
}

static void modeSweep(void) {
    enum { NV = 8 };
    Series *aConv = malloc(sizeof(Series)), *ba = malloc(sizeof(Series)), *baConv = malloc(sizeof(Series));
    *aConv = finA;
    convert(aConv);
    mergeBThenA(ba, 0);
    mergeBThenA(baConv, 1);
    int c0 = firstDay(c04.xp), c1 = lastDay(c04.xp), f0 = firstDay(finA.xp);
    /* the series of finals end at the last day of the A offsets (pole and UT1 go on, see mode predict) */
    int f1 = lastDay(finA.dx);
    const char *nm[NV] = {"(a)  2006/2000A + finals A EOP, no dX/dY",
                          "(b)  2006/2000A + finals A EOP + A dX/dY raw",
                          "(c)  2006/2000A + finals A EOP + A dX/dY converted (dX + X00 - X06)",
                          "(d)  2006/2000A + B where given then A, dX/dY raw",
                          "(d') 2006/2000A + B where given then A, dX/dY converted",
                          "(e)  present library model (2006 prec. + 2000B P03) + finals A EOP, no dX/dY",
                          "(e') present library model + finals A EOP + A dX/dY raw",
                          "(f)  2006/2000A + C04 EOP, no dX/dY (the size of the offsets)"};
    Stat st[NV][NSPAN];
    memset(st, 0, sizeof st);
    int n = 0;
    for (double m = 47892.0 + 0.137; m < c1; m += 7.31) { /* 1990-01-01 + 0.137 d .. */
        double ref[5], ea[5], eac[5], eb[5], ebc[5];
        if (!interpolate(&c04, c0, c1, m, 0, ref) || !interpolate(&finA, f0, f1, m, 0, ea) ||
            !interpolate(aConv, f0, f1, m, 0, eac) || !interpolate(ba, f0, f1, m, 0, eb) ||
            !interpolate(baConv, f0, f1, m, 0, ebc))
            continue;
        double R[3][3], X[NV][3][3];
        c2t(m, ref, 1, 0, R);
        c2t(m, ea, 0, 0, X[0]);
        c2t(m, ea, 1, 0, X[1]);
        c2t(m, eac, 1, 0, X[2]);
        c2t(m, eb, 1, 0, X[3]);
        c2t(m, ebc, 1, 0, X[4]);
        c2t(m, ea, 0, 1, X[5]);
        c2t(m, ea, 1, 1, X[6]);
        c2t(m, ref, 0, 0, X[7]);
        for (int k = 0; k < NV; k++)
            addSpans(st[k], m, angle(X[k], R));
        n++;
    }
    printf("GCRS -> ITRS against the IERS reference (SOFA 2006/2000A + C04 dX/dY, pole, UT1), %d epochs every 7.31 days "
           "from %s to %s; [the MJD of the largest]\n",
           n, date(47892), date(c1));
    for (int k = 0; k < NV; k++) {
        printf("%s\n", nm[k]);
        for (int s = 0; s < NSPAN; s++)
            printf("  %s n %4d  max %6.3f mas = %.4f m [%.1f]  rms %6.3f mas = %.4f m\n", spanName[s], st[k][s].n,
                   st[k][s].max / MAS, st[k][s].max * RE, st[k][s].at, rms(&st[k][s]) / MAS, rms(&st[k][s]) * RE);
    }
    free(aConv);
    free(ba);
    free(baConv);
}

static void modePredict(void) {
    int firstP = -1, lastP = -1, lastI = -1;
    for (int i = 0; i < NDAY; i++) {
        int m = i + DAY0;
        if (m < 50000)
            continue;
        if (finA.flagNut[i] == 'P' && !isnan(finA.dx[i])) {
            if (firstP < 0)
                firstP = m;
            lastP = m;
        }
        if (finA.flagNut[i] == 'I')
            lastI = m;
    }
    int lastPole = lastDay(finA.xp), lastUt1 = lastDay(finA.dut);
    printf("Bulletin A dX/dY: last observed (I) %d (%s), predicted (P) %d (%s) .. %d (%s), %d days ahead of the last "
           "observed\n",
           lastI, date(lastI), firstP, date(firstP), lastP, date(lastP), lastP - lastI);
    printf("Pole ends %d (%s), UT1 ends %d (%s): %d days with pole and UT1 but no dX/dY\n", lastPole, date(lastPole),
           lastUt1, date(lastUt1), lastPole - lastP);
    printf("Predicted dX/dY of A (mas), every 10 days:\n");
    for (int m = lastI; m <= lastP; m += 10)
        printf("  %d (%s) %c dX %7.3f dY %7.3f\n", m, date(m), finA.flagNut[m - DAY0], finA.dx[m - DAY0] / MAS,
               finA.dy[m - DAY0] / MAS);
    /* On C04 from 2010: the error of zero against the error of holding the value of day t0, at t0 + d */
    int leads[] = {1, 10, 30, 90, 180, 365, 730};
    int c1 = lastDay(c04.dx);
    int starts[2] = {55197, 59580}; /* 2010-01-01, 2022-01-01 */
    for (int r = 0; r < 2; r++) {
        printf("IERS 20 C04 offsets, t0 from %s: zero |(dX, dY)(t0 + d)| against hold |(dX, dY)(t0 + d) - (dX, dY)(t0)| "
               "(uas; ground m)\n",
               date(starts[r]));
        for (int k = 0; k < 7; k++) {
            Stat zero = {0}, hold = {0};
            /* t0 + d at most 30 days before the end of C04: its last days are its least certain */
            for (int t0 = starts[r]; t0 + leads[k] <= c1 - 30; t0++) {
                int i0 = t0 - DAY0, i1 = t0 + leads[k] - DAY0;
                add(&zero, hypot(c04.dx[i1], c04.dy[i1]) / UAS);
                add(&hold, hypot(c04.dx[i1] - c04.dx[i0], c04.dy[i1] - c04.dy[i0]) / UAS);
            }
            printf("  d %4d  zero: max %6.1f rms %6.1f uas (%.4f / %.4f m)   hold: max %6.1f rms %6.1f uas (%.4f / %.4f "
                   "m)\n",
                   leads[k], zero.max, rms(&zero), zero.max * UAS * RE, rms(&zero) * UAS * RE, hold.max, rms(&hold),
                   hold.max * UAS * RE, rms(&hold) * UAS * RE);
        }
    }
}

static void modeInterp(void) {
    struct {
        const char *name;
        const Series *s;
    } src[2] = {{"IERS 20 C04", &c04}, {"finals A (observed)", &finA}};
    for (int k = 0; k < 2; k++) {
        const Series *s = src[k].s;
        int f = k == 0 ? 45700 : firstDay(s->dx), l = k == 0 ? lastDay(s->dx) : lastDay(s->dx);
        Stat st[NSPAN];
        memset(st, 0, sizeof st);
        for (double m = (k == 0 ? 47892 : f) + 0.05; m < l; m += 0.1) {
            double a[5], b[5];
            if (!interpolate(s, f, l, m, 0, a) || !interpolate(s, f, l, m, 1, b))
                continue;
            addSpans(st, m, hypot(a[3] - b[3], a[4] - b[4]) / UAS);
        }
        printf("%s dX/dY, 4-point Lagrange against linear, every 0.1 day\n", src[k].name);
        for (int j = 0; j < NSPAN; j++)
            printf("  %s max %6.1f rms %5.1f uas (%.4f / %.4f m)\n", spanName[j], st[j].max, rms(&st[j]),
                   st[j].max * UAS * RE, rms(&st[j]) * UAS * RE);
    }
}

int main(int argc, char **argv) {
    if (argc < 4) {
        fprintf(stderr, "usage: %s <eopc04.1962-now> <finals2000A.all> model|offsets|eop|sweep|predict|interp\n", argv[0]);
        return 1;
    }
    readC04(argv[1]);
    readFinals(argv[2]);
    const char *mode = argv[3];
    if (!strcmp(mode, "model"))
        modeModel();
    else if (!strcmp(mode, "offsets"))
        modeOffsets();
    else if (!strcmp(mode, "eop"))
        modeEop();
    else if (!strcmp(mode, "sweep"))
        modeSweep();
    else if (!strcmp(mode, "predict"))
        modePredict();
    else if (!strcmp(mode, "interp"))
        modeInterp();
    else {
        fprintf(stderr, "unknown mode %s\n", mode);
        return 1;
    }
    return 0;
}
