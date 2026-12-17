/*
 * Reference of the ITRS frame and of the IERS Earth orientation parameter reader (#340), the IERS conventional rotation
 * (#993).
 *
 * Reads the excerpts of finals2000A committed under IO.Astrodynamics.Tests/Data/Eop (frozen: downloaded 2026-12-04) and the
 * sub-daily corrections of the IERS routines at the epochs it uses, and prints, as JSON:
 *   - "eop": x_p, y_p (rad), UT1 - UTC (s), dX, dY (rad) at chosen UTC epochs: x_p, y_p and UT1 - TAI interpolated by
 *     Lagrange's polynomial of 4 points (two on each side, the window shifted inward in the first and last interval, as
 *     LAGINT of the IERS program interp.f), the TAI - UTC of SOFA's iauDat removed at each node and that of the day of the
 *     epoch added back, in long double, plus the sub-daily corrections of interp.f (PMUT1_OCEANS, PM_GRAVI) and of the
 *     IERS Conventions' UTLIBR; dX, dY (Bulletin A, columns 98-106 and 117-125, in mas, no conversion) by the same window
 *     over the days that hold them, the first value held before them and the last after them;
 *   - "sweep": on 300 epochs from 2025-01-01 to 2027-12-04, 12 around the leap second of 2016-12-31 and one inside it
 *     (23:59:60.5 UTC, given by its TAI label), at varying times of day, the GCRS -> CIRS, GCRS -> TIRS and GCRS -> ITRS matrices of SOFA's IERS conventional rotation with those
 *     values: the CIP of IAU 2006/2000A by the route of iauC2t06a (iauPnm06a, iauBpn2xy), s = iauS06 of that X, Y, then
 *     iauC2ixys(X + dX, Y + dY, s), iauEra00 of UT1 (iauUtcut1), iauPom00 with iauSp00, iauC2tcio.
 * The sub-daily corrections come from the IERS Fortran routines (tools/subdaily_eop_reference/subdaily_ref.f90, mode
 * "at"), given the MJDs this program lists: the UTC MJD of the epoch, (ticks of 100 ns from the MJD origin) / 864e9.
 *
 * Build and run from the repository root (SOFA release 2023-10-11, vendored):
 *   gcc -O2 -I external-lib/sofa-src tools/sofa_reference/itrs_ref.c external-lib/sofa-src/[a-z]*.c -lm -o itrs_ref
 *   D=IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data
 *   ./itrs_ref $D/Eop --epochs > mjd.txt
 *   subdaily_ref at mjd.txt > subdaily.txt          (tools/subdaily_eop_reference/README.md)
 *   ./itrs_ref $D/Eop subdaily.txt > $D/SofaReference/itrs_sweep.json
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
    int n_offsets, first_offset; /* the days first_offset to first_offset + n_offsets - 1 hold dX, dY */
    long double dx[NMAX], dy[NMAX];
} Series;

/* The sub-daily corrections of the IERS routines, read from the output of subdaily_ref (mode "at") */
#define CMAX 1000
static int n_corrections;
static double c_mjd[CMAX], c_xp[CMAX], c_yp[CMAX], c_ut1[CMAX];
static int listing; /* --epochs: list the MJDs, print nothing else */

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
    s->n_offsets = 0;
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
        double dx, dy;
        if (field(line, 98, 106, &dx) && field(line, 117, 125, &dy)) {
            if (s->n_offsets == 0)
                s->first_offset = s->n;
            s->dx[s->n_offsets] = (long double)dx * DAS2R / 1000.0L;
            s->dy[s->n_offsets] = (long double)dy * DAS2R / 1000.0L;
            s->n_offsets++;
        }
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

/* The UTC MJD of a label as the library forms it: the ticks of 100 ns from the MJD origin over the ticks of a day */
static double utc_mjd(int mjd, double sod) {
    long long ticks = (long long)mjd * 864000000000LL + (long long)llround(sod * 1e7);
    return (double)ticks / 864e9;
}

/* The sub-daily corrections at an MJD; in --epochs mode the MJD is listed instead */
static void corrections(double mjd, double *xp, double *yp, double *ut1) {
    if (listing) {
        printf("%.17g\n", mjd);
        *xp = *yp = *ut1 = 0.0;
        return;
    }
    for (int k = 0; k < n_corrections; k++)
        if (c_mjd[k] == mjd) {
            *xp = c_xp[k];
            *yp = c_yp[k];
            *ut1 = c_ut1[k];
            return;
        }
    fprintf(stderr, "no sub-daily correction at MJD %.17g: run subdaily_ref at the list of --epochs\n", mjd);
    exit(1);
}

/* EOP at the UTC label (day mjd, seconds of day sod < 86400), the sub-daily corrections added, and the offsets */
static void eop(const Series *s, int mjd, double sod, double *xp, double *yp, double *dut1, double *dx, double *dy) {
    long double position = (long double)(mjd - s->mjd0) + (long double)sod / 86400.0L;
    double cx, cy, cu;
    corrections(utc_mjd(mjd, sod), &cx, &cy, &cu);
    *xp = (double)(lagrange(s->xp, s->n, position) + cx);
    *yp = (double)(lagrange(s->yp, s->n, position) + cy);
    *dut1 = (double)(lagrange(s->ut1tai, s->n, position) + tai_minus_utc(mjd) + cu);
    long double p = position - s->first_offset;
    if (p < 0.0L)
        p = 0.0L;
    if (p > s->n_offsets - 1)
        p = s->n_offsets - 1;
    *dx = (double)lagrange(s->dx, s->n_offsets, p);
    *dy = (double)lagrange(s->dy, s->n_offsets, p);
}

static void label(int mjd, double sod, char *text, int *iy, int *im, int *id, int *ih, int *imin, double *sec) {
    double fd;
    iauJd2cal(2400000.5, mjd, iy, im, id, &fd);
    *ih = (int)(sod / 3600.0);
    *imin = (int)((sod - *ih * 3600.0) / 60.0);
    *sec = sod - *ih * 3600.0 - *imin * 60.0;
    sprintf(text, "%04d-%02d-%02dT%02d:%02d:%010.7f", *iy, *im, *id, *ih, *imin, *sec);
}

static void print_matrix(const char *name, double r[3][3]) {
    printf("\"%s\": [", name);
    for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
            printf("%.17e%s", r[i][j], (i == 2 && j == 2) ? "]" : ", ");
}

static void read_corrections(const char *path) {
    FILE *f = fopen(path, "r");
    if (!f) {
        fprintf(stderr, "cannot read %s\n", path);
        exit(1);
    }
    n_corrections = 0;
    while (n_corrections < CMAX && fscanf(f, "%lf %lf %lf %lf", &c_mjd[n_corrections], &c_xp[n_corrections],
                                          &c_yp[n_corrections], &c_ut1[n_corrections]) == 4)
        n_corrections++;
    fclose(f);
}

/* One row of the sweep: the conventional rotation of SOFA at a UTC label; inside_leap: the instant sod + 1 s of the label
 * 23:59:59.f (sod = 86399.f) of the eve of a leap second, 23:59:60.f, whose parameters the library reads at the label of
 * the second before, as iauUtcut1 takes UT1 - UTC of the UTC day; the row gives the instant as its TAI label */
static void sweep_row_at(const Series *s, const char *file, int mjd, double sod, int inside_leap, int last) {
    double xp, yp, dut1, dx, dy, sec, u1, u2, a1, a2, t1, t2, b1, b2, x, y, sp, rbpn[3][3], rc2i[3][3], rpom[3][3], r[3][3];
    double identity[3][3] = {{1, 0, 0}, {0, 1, 0}, {0, 0, 1}};
    int iy, im, id, ih, imin;
    char text[64];
    eop(s, mjd, sod, &xp, &yp, &dut1, &dx, &dy);
    if (listing)
        return;
    label(mjd, sod, text, &iy, &im, &id, &ih, &imin, &sec);
    if (inside_leap)
        sec += 1.0; /* 23:59:60.f */
    iauDtf2d("UTC", iy, im, id, ih, imin, sec, &u1, &u2);
    iauUtctai(u1, u2, &a1, &a2);
    iauTaitt(a1, a2, &t1, &t2);
    iauUtcut1(u1, u2, dut1, &b1, &b2);
    double era = iauEra00(b1, b2);
    iauPnm06a(t1, t2, rbpn);
    iauBpn2xy(rbpn, &x, &y);
    sp = iauS06(t1, t2, x, y);
    iauC2ixys(x + dx, y + dy, sp, rc2i);
    if (inside_leap) {
        int ihmsf[4], ty, tm, td;
        iauD2dtf("TAI", 7, a1, a2, &ty, &tm, &td, ihmsf);
        printf("{\"file\": \"%s\", \"tai\": \"%04d-%02d-%02dT%02d:%02d:%02d.%07d\", ", file, ty, tm, td, ihmsf[0], ihmsf[1], ihmsf[2], ihmsf[3]);
    } else
        printf("{\"file\": \"%s\", \"utc\": \"%s\", ", file, text);
    print_matrix("gcrs_to_cirs", rc2i);
    printf(", ");
    iauC2tcio(rc2i, era, identity, r);
    print_matrix("gcrs_to_tirs", r);
    printf(", ");
    iauPom00(xp, yp, iauSp00(t1, t2), rpom);
    iauC2tcio(rc2i, era, rpom, r);
    print_matrix("gcrs_to_itrs", r);
    printf("}%s\n", last ? "" : ",");
}

static void sweep_row(const Series *s, const char *file, int mjd, double sod, int last) {
    sweep_row_at(s, file, mjd, sod, 0, last);
}

int main(int argc, char **argv) {
    if (argc < 3) {
        fprintf(stderr, "usage: itrs_ref <directory of the EOP excerpts> --epochs | <sub-daily corrections>\n");
        return 1;
    }
    listing = strcmp(argv[2], "--epochs") == 0;
    if (!listing)
        read_corrections(argv[2]);
    static Series leap, recent;
    char path[1024];
    snprintf(path, sizeof path, "%s/finals2000A_2016-12_2017-01.all", argv[1]);
    read_series(path, &leap);
    snprintf(path, sizeof path, "%s/finals2000A_2025-01_end.all", argv[1]);
    read_series(path, &recent);
    if (!listing)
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
        {&recent, "finals2000A_2025-01_end.all", 61456, 50000.0},    /* the last interval of the offsets (to MJD 61458) */
        {&recent, "finals2000A_2025-01_end.all", 61458, 3600.0},     /* past the last day of the offsets: held */
        {&recent, "finals2000A_2025-01_end.all", 61500, 70000.0},
        {&recent, "finals2000A_2025-01_end.all", 61748, 72000.0},    /* last interval */
    };
    int np = sizeof points / sizeof points[0];
    for (int k = 0; k < np; k++) {
        double xp, yp, dut1, dx, dy, sec;
        int iy, im, id, ih, imin;
        char text[64];
        eop(points[k].s, points[k].mjd, points[k].sod, &xp, &yp, &dut1, &dx, &dy);
        if (listing)
            continue;
        label(points[k].mjd, points[k].sod, text, &iy, &im, &id, &ih, &imin, &sec);
        printf("{\"file\": \"%s\", \"utc\": \"%s\", \"xp\": %.17e, \"yp\": %.17e, \"dut1\": %.17e, \"dx\": %.17e, \"dy\": %.17e}%s\n",
               points[k].file, text, xp, yp, dut1, dx, dy, k < np - 1 ? "," : "");
    }
    if (!listing)
        printf("],\n\"sweep\": [\n");
    /* Around the leap second of 2016-12-31, from 2016-12-29 to 2017-01-03, every 0.43 day */
    for (int k = 0; k < 12; k++) {
        double m = 57751.0 + 0.0731 + k * 0.43;
        int mjd = (int)floor(m);
        double sod = floor((m - mjd) * 86400.0 * 1e7 + 0.5) / 1e7;
        sweep_row(&leap, "finals2000A_2016-12_2017-01.all", mjd, sod, 0);
    }
    /* Inside the leap second: 2016-12-31T23:59:60.5 UTC, read at its label 23:59:59.5 */
    sweep_row_at(&leap, "finals2000A_2016-12_2017-01.all", 57753, 86399.5, 1, 0);
    for (int k = 0; k < 300; k++) {
        double m = 60676.0 + 0.137 + k * 3.57;
        int mjd = (int)floor(m);
        double sod = floor((m - mjd) * 86400.0 * 1e7 + 0.5) / 1e7;
        sweep_row(&recent, "finals2000A_2025-01_end.all", mjd, sod, k == 299);
    }
    if (!listing)
        printf("]\n}\n");
    return 0;
}
