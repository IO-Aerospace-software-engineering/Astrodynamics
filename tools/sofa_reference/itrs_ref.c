/*
 * Reference of the ITRS frame and of the IERS Earth orientation parameter reader (#340).
 *
 * Reads the excerpts of finals2000A committed under IO.Astrodynamics.Tests/Data/Eop and prints, as JSON:
 *   - "eop": x_p, y_p (rad) and UT1 - UTC (s) at chosen UTC epochs, interpolated by Lagrange's polynomial of 4 points (two
 *     on each side, the window shifted inward in the first and last interval, as LAGINT of the IERS program interp.f) of
 *     x_p, y_p and UT1 - TAI, the TAI - UTC of SOFA's iauDat removed at each node and that of the day of the epoch added
 *     back; computed in long double;
 *   - "sweep": on 300 epochs from 2025-01-01 to 2027-12-04, at varying times of day, the GCRS -> ITRS matrix of SOFA
 *     (iauC2tcio: IAU 2006/2000A CIP from iauXy06, iauS06, iauEra00, iauPom00 with iauSp00), without the nutation offsets
 *     dX/dY, with the interpolated EOP;
 *   - in the same rows, the GCRS -> ITRS matrix of SOFA emulating the library's model (#908): the CIP of the IAU 2006
 *     precession (iauPn06, so iauPfw06) with the IAU 2000B nutation (iauNut00b) adjusted for P03 as iauNut06a adjusts
 *     IAU 2000A (Iau2006Model.CipXY), then iauS06, iauEra00 and iauPom00 as above.
 *
 * Build and run from the repository root (SOFA release 2023-10-11, vendored):
 *   gcc -O2 -I external-lib/sofa-src tools/sofa_reference/itrs_ref.c external-lib/sofa-src/[a-z]*.c -lm -o itrs_ref
 *   ./itrs_ref IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/Eop > IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SofaReference/itrs_sweep.json
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "sofa.h"
#include "sofam.h"

#define NMAX 4000

typedef struct {
    int n;
    double mjd0;
    long double xp[NMAX], yp[NMAX], ut1tai[NMAX];
} Series;

static int field(const char *line, int first, int last, double *value) {
    char text[32];
    int length = (int)strlen(line);
    if (length < first)
        return 0;
    int n = (last < length ? last : length) - first + 1;
    memcpy(text, line + first - 1, n);
    text[n] = 0;
    char *end;
    for (char *c = text; *c; c++)
        if (*c != ' ' && *c != '\n' && *c != '\r') {
            *value = strtod(text, &end);
            return 1;
        }
    return 0;
}

static double tai_minus_utc(int mjd) {
    int iy, im, id;
    double fd, d;
    iauJd2cal(2400000.5, mjd, &iy, &im, &id, &fd);
    iauDat(iy, im, id, 0.0, &d);
    return d;
}

static void read_series(const char *path, Series *s) {
    FILE *f = fopen(path, "r");
    if (!f) {
        fprintf(stderr, "cannot read %s\n", path);
        exit(1);
    }
    char line[512];
    s->n = 0;
    while (fgets(line, sizeof line, f)) {
        double mjd, xp, yp, dut1;
        if (!field(line, 19, 27, &xp) || !field(line, 38, 46, &yp) || !field(line, 59, 68, &dut1))
            break;
        field(line, 8, 15, &mjd);
        if (s->n == 0)
            s->mjd0 = mjd;
        s->xp[s->n] = (long double)xp * DAS2R;
        s->yp[s->n] = (long double)yp * DAS2R;
        s->ut1tai[s->n] = (long double)dut1 - tai_minus_utc((int)mjd);
        s->n++;
    }
    fclose(f);
}

/* LAGINT of interp.f: 4 points around the position, the window shifted inward in the first and last interval */
static long double lagrange(const long double *y, int n, long double position) {
    int lower = (int)floorl(position);
    if (lower < 0)
        lower = 0;
    if (lower > n - 2)
        lower = n - 2;
    int first = lower - 1;
    if (first < 0)
        first = 0;
    if (first > n - 4)
        first = n - 4;
    long double value = 0.0L;
    for (int i = 0; i < 4; i++) {
        long double w = 1.0L;
        for (int j = 0; j < 4; j++)
            if (j != i)
                w *= (position - (first + j)) / (long double)(i - j);
        value += w * y[first + i];
    }
    return value;
}

/* EOP at the UTC label (day mjd, seconds of day sod < 86400) */
static void eop(const Series *s, int mjd, double sod, double *xp, double *yp, double *dut1) {
    long double position = (long double)(mjd - s->mjd0) + (long double)sod / 86400.0L;
    *xp = (double)lagrange(s->xp, s->n, position);
    *yp = (double)lagrange(s->yp, s->n, position);
    *dut1 = (double)(lagrange(s->ut1tai, s->n, position) + tai_minus_utc(mjd));
}

static void label(int mjd, double sod, char *text, int *iy, int *im, int *id, int *ih, int *imin, double *sec) {
    double fd;
    iauJd2cal(2400000.5, mjd, iy, im, id, &fd);
    *ih = (int)(sod / 3600.0);
    *imin = (int)((sod - *ih * 3600.0) / 60.0);
    *sec = sod - *ih * 3600.0 - *imin * 60.0;
    sprintf(text, "%04d-%02d-%02dT%02d:%02d:%010.7f", *iy, *im, *id, *ih, *imin, *sec);
}

/* The CIP of the library's model: IAU 2006 precession, IAU 2000B nutation with the P03 adjustments of iauNut06a */
static void model_xy(double tt1, double tt2, double *x, double *y) {
    double dpsi, deps, epsa, rb[3][3], rp[3][3], rbp[3][3], rn[3][3], rbpn[3][3];
    iauNut00b(tt1, tt2, &dpsi, &deps);
    double t = ((tt1 - DJ00) + tt2) / DJC;
    double fj2 = -2.7774e-6 * t;
    dpsi += dpsi * (0.4697e-6 + fj2);
    deps += deps * fj2;
    iauPn06(tt1, tt2, dpsi, deps, &epsa, rb, rp, rbp, rn, rbpn);
    iauBpn2xy(rbpn, x, y);
}

static void print_matrix(const char *name, double r[3][3]) {
    printf("\"%s\": [", name);
    for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
            printf("%.17e%s", r[i][j], (i == 2 && j == 2) ? "]" : ", ");
}

int main(int argc, char **argv) {
    if (argc < 2) {
        fprintf(stderr, "usage: itrs_ref <directory of the EOP excerpts>\n");
        return 1;
    }
    static Series leap, recent;
    char path[1024];
    snprintf(path, sizeof path, "%s/finals2000A_2016-12_2017-01.all", argv[1]);
    read_series(path, &leap);
    snprintf(path, sizeof path, "%s/finals2000A_2025-01_end.all", argv[1]);
    read_series(path, &recent);

    printf("{\n\"eop\": [\n");
    struct {
        const Series *s;
        const char *file;
        int mjd;
        double sod;
    } points[] = {
        {&leap, "finals2000A_2016-12_2017-01.all", 57723, 0.0},     /* first node */
        {&leap, "finals2000A_2016-12_2017-01.all", 57723, 21600.0}, /* first interval */
        {&leap, "finals2000A_2016-12_2017-01.all", 57752, 43200.0},
        {&leap, "finals2000A_2016-12_2017-01.all", 57753, 0.0},
        {&leap, "finals2000A_2016-12_2017-01.all", 57753, 43200.0},  /* the day of the leap second */
        {&leap, "finals2000A_2016-12_2017-01.all", 57753, 86399.5},  /* 23:59:59.5 */
        {&leap, "finals2000A_2016-12_2017-01.all", 57754, 0.5},      /* 2017-01-01T00:00:00.5 */
        {&leap, "finals2000A_2016-12_2017-01.all", 57754, 30000.25},
        {&leap, "finals2000A_2016-12_2017-01.all", 57783, 64800.0},  /* last interval */
        {&leap, "finals2000A_2016-12_2017-01.all", 57784, 0.0},      /* last node */
        {&recent, "finals2000A_2025-01_end.all", 60676, 3600.0},
        {&recent, "finals2000A_2025-01_end.all", 60800, 12345.6789},
        {&recent, "finals2000A_2025-01_end.all", 61384, 43200.0},    /* a predicted day (the first is MJD 61378) */
        {&recent, "finals2000A_2025-01_end.all", 61500, 70000.0},
        {&recent, "finals2000A_2025-01_end.all", 61748, 72000.0},    /* last interval */
    };
    int np = sizeof points / sizeof points[0];
    for (int k = 0; k < np; k++) {
        double xp, yp, dut1, sec;
        int iy, im, id, ih, imin;
        char text[64];
        eop(points[k].s, points[k].mjd, points[k].sod, &xp, &yp, &dut1);
        label(points[k].mjd, points[k].sod, text, &iy, &im, &id, &ih, &imin, &sec);
        printf("{\"file\": \"%s\", \"utc\": \"%s\", \"xp\": %.17e, \"yp\": %.17e, \"dut1\": %.17e}%s\n", points[k].file, text,
               xp, yp, dut1, k < np - 1 ? "," : "");
    }

    printf("],\n\"sweep\": [\n");
    for (int k = 0; k < 300; k++) {
        double m = 60676.0 + 0.137 + k * 3.57;
        int mjd = (int)floor(m);
        double sod = floor((m - mjd) * 86400.0 * 1e7 + 0.5) / 1e7;
        double xp, yp, dut1, sec, u1, u2, a1, a2, t1, t2, b1, b2, x, y, s, rc2i[3][3], rpom[3][3], r[3][3];
        int iy, im, id, ih, imin;
        char text[64];
        eop(&recent, mjd, sod, &xp, &yp, &dut1);
        label(mjd, sod, text, &iy, &im, &id, &ih, &imin, &sec);
        iauDtf2d("UTC", iy, im, id, ih, imin, sec, &u1, &u2);
        iauUtctai(u1, u2, &a1, &a2);
        iauTaitt(a1, a2, &t1, &t2);
        iauUtcut1(u1, u2, dut1, &b1, &b2);
        double era = iauEra00(b1, b2);
        iauPom00(xp, yp, iauSp00(t1, t2), rpom);
        printf("{\"utc\": \"%s\", \"xp\": %.17e, \"yp\": %.17e, \"dut1\": %.17e, ", text, xp, yp, dut1);
        iauXy06(t1, t2, &x, &y);
        s = iauS06(t1, t2, x, y);
        iauC2ixys(x, y, s, rc2i);
        iauC2tcio(rc2i, era, rpom, r);
        print_matrix("gcrs_to_itrs_2000a", r);
        printf(", ");
        model_xy(t1, t2, &x, &y);
        s = iauS06(t1, t2, x, y);
        iauC2ixys(x, y, s, rc2i);
        iauC2tcio(rc2i, era, rpom, r);
        print_matrix("gcrs_to_itrs_model", r);
        printf("}%s\n", k < 299 ? "," : "");
    }
    printf("]\n}\n");
    return 0;
}
