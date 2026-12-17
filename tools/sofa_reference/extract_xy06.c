/*
 * Generates the series of the CIP X, Y of IAU 2006/2000A (SOFA iauXy06, IERS Conventions 2010 Tables 5.2a and 5.2b) as
 * C# source, for the measurements of #993 (tools/iers_rotation_cost).
 *
 * The tables are static locals of iauXy06. As extract_s06.c does for iauS06, this program parses them from the vendored
 * SOFA source (xy06.c): the polynomial xyp, the luni-solar and planetary multipliers mfals and mfapl, the pointers nc
 * of each frequency into the amplitudes, and the amplitudes a. It then checks the parsed series against iauXy06 itself
 * from 1990 to 2040 before printing anything: the C# file is produced only if the series evaluated here reproduces
 * iauXy06 to the bit (the same operations in the same order).
 *
 * Usage, from the repository root (see README.md for the build):
 *   ./extract_xy06 external-lib/sofa-src/xy06.c > tools/iers_rotation_cost/CipXy2006Data.cs
 */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include "sofa.h"
#include "sofam.h"

#define CAP 20000

static double xyp[12];
static int nxyp;
static double mfals_raw[CAP], mfapl_raw[CAP], nc_raw[CAP], a[CAP];
static int nfls, nfpl, nnc, na;

/* The use of each amplitude of a frequency, by its rank j in the frequency (as iauXy06's jaxy, jasc, japt). */
static const int jaxy[] = {0,1,0,1,0,1,0,1,0,1,0,1,0,1,0,1,0,1,0,1};
static const int jasc[] = {0,1,1,0,1,0,0,1,0,1,1,0,1,0,0,1,0,1,1,0};
static const int japt[] = {0,0,0,0,1,1,1,1,2,2,2,2,3,3,3,3,4,4,4,4};

static char *read_without_comments(const char *path)
{
    FILE *f = fopen(path, "rb");
    if (!f) { perror(path); exit(1); }
    fseek(f, 0, SEEK_END);
    long size = ftell(f);
    fseek(f, 0, SEEK_SET);
    char *text = malloc(size + 1);
    if (fread(text, 1, size, f) != (size_t) size) { perror(path); exit(1); }
    text[size] = '\0';
    fclose(f);
    for (char *p = text; (p = strstr(p, "/*")) != NULL;) {
        char *end = strstr(p + 2, "*/");
        if (!end) { fprintf(stderr, "unterminated comment\n"); exit(1); }
        memset(p, ' ', end + 2 - p);
    }
    return text;
}

static int read_numbers(const char *text, const char *marker, double *out, int capacity)
{
    const char *p = strstr(text, marker);
    if (!p) { fprintf(stderr, "marker not found: %s\n", marker); exit(1); }
    p = strstr(p, "= {");
    const char *end = strstr(p, "};");
    int n = 0;
    p += 3;
    while (p < end) {
        if ((*p >= '0' && *p <= '9') || *p == '-' || *p == '+' || *p == '.') {
            char *next;
            double v = strtod(p, &next);
            if (next == p) { p++; continue; }
            if (n == capacity) { fprintf(stderr, "too many numbers after %s\n", marker); exit(1); }
            out[n++] = v;
            p = next;
        } else {
            p++;
        }
    }
    return n;
}

static void parse_source(const char *path)
{
    char *text = read_without_comments(path);
    nxyp = read_numbers(text, "static const double xyp[2][MAXPT+1]", xyp, 12);
    int n = read_numbers(text, "static const int mfals[][5]", mfals_raw, CAP);
    if (n % 5) { fprintf(stderr, "mfals: %d\n", n); exit(1); }
    nfls = n / 5;
    n = read_numbers(text, "static const int mfapl[][14]", mfapl_raw, CAP);
    if (n % 14) { fprintf(stderr, "mfapl: %d\n", n); exit(1); }
    nfpl = n / 14;
    nnc = read_numbers(text, "static const int nc[]", nc_raw, CAP);
    na = read_numbers(text, "static const double a[]", a, CAP);
    free(text);
    if (nxyp != 12 || nnc != nfls + nfpl || nfls != 653 || nfpl != 656 || na != 4755) {
        fprintf(stderr, "unexpected table sizes: xyp %d, mfals %d, mfapl %d, nc %d, a %d\n", nxyp, nfls, nfpl, nnc, na);
        exit(1);
    }
}

/* Evaluates the parsed series exactly as iauXy06 does. */
static void evaluate(double date1, double date2, double *x, double *y)
{
    double t = ((date1 - DJ00) + date2) / DJC, pt[6], w = 1.0;
    for (int jpt = 0; jpt <= 5; jpt++) { pt[jpt] = w; w *= t; }
    double xypr[2] = {0.0, 0.0}, xyls[2] = {0.0, 0.0}, xypl[2] = {0.0, 0.0}, fa[14], sc[2];
    fa[0] = iauFal03(t); fa[1] = iauFalp03(t); fa[2] = iauFaf03(t); fa[3] = iauFad03(t); fa[4] = iauFaom03(t);
    fa[5] = iauFame03(t); fa[6] = iauFave03(t); fa[7] = iauFae03(t); fa[8] = iauFama03(t); fa[9] = iauFaju03(t);
    fa[10] = iauFasa03(t); fa[11] = iauFaur03(t); fa[12] = iauFane03(t); fa[13] = iauFapa03(t);
    for (int jxy = 0; jxy < 2; jxy++)
        for (int j = 5; j >= 0; j--) xypr[jxy] += xyp[6 * jxy + j] * pt[j];

    int ialast = na;
    for (int ifreq = nfpl - 1; ifreq >= 0; ifreq--) {
        double arg = 0.0;
        for (int i = 0; i < 14; i++) {
            int m = (int) mfapl_raw[14 * ifreq + i];
            if (m != 0) arg += (double) m * fa[i];
        }
        sc[0] = sin(arg); sc[1] = cos(arg);
        int ia = (int) nc_raw[ifreq + nfls];
        for (int i = ialast; i >= ia; i--) {
            int j = i - ia;
            xypl[jaxy[j]] += a[i - 1] * sc[jasc[j]] * pt[japt[j]];
        }
        ialast = ia - 1;
    }
    for (int ifreq = nfls - 1; ifreq >= 0; ifreq--) {
        double arg = 0.0;
        for (int i = 0; i < 5; i++) {
            int m = (int) mfals_raw[5 * ifreq + i];
            if (m != 0) arg += (double) m * fa[i];
        }
        sc[0] = sin(arg); sc[1] = cos(arg);
        int ia = (int) nc_raw[ifreq];
        for (int i = ialast; i >= ia; i--) {
            int j = i - ia;
            xyls[jaxy[j]] += a[i - 1] * sc[jasc[j]] * pt[japt[j]];
        }
        ialast = ia - 1;
    }
    *x = DAS2R * (xypr[0] + (xyls[0] + xypl[0]) / 1e6);
    *y = DAS2R * (xypr[1] + (xyls[1] + xypl[1]) / 1e6);
}

static void self_check(void)
{
    double worst = 0.0;
    int count = 0;
    for (double days = -3652.5; days <= 14610.0; days += 7.30517) {
        double x1, y1, x2, y2;
        evaluate(DJ00, days, &x1, &y1);
        iauXy06(DJ00, days, &x2, &y2);
        double diff = fmax(fabs(x1 - x2), fabs(y1 - y2));
        if (diff > worst) worst = diff;
        count++;
    }
    if (worst != 0.0) {
        fprintf(stderr, "parsed series differs from iauXy06 by %.3e rad\n", worst);
        exit(1);
    }
    fprintf(stderr, "extract_xy06: %d luni-solar and %d planetary frequencies, %d amplitudes, bit for bit iauXy06 on %d epochs 1990-2040\n",
            nfls, nfpl, na, count);
}

/* One frequency per row: its multipliers, then the first amplitude index (0-based) and the number of amplitudes. */
int main(int argc, char **argv)
{
    if (argc != 2) {
        fprintf(stderr, "usage: %s path/to/sofa-src/xy06.c\n", argv[0]);
        return 1;
    }
    parse_source(argv[1]);
    self_check();

    printf("// Generated by tools/sofa_reference/extract_xy06.c from the SOFA iauXy06 source (release 2023-10-11).\n");
    printf("// Do not edit by hand. Derived from SOFA software; not itself SOFA software (SOFA licence, see xy06.c).\n");
    printf("namespace IersRotationCost;\n\n");
    printf("/// <summary>\n");
    printf("/// The series of the CIP X, Y of IAU 2006/2000A as SOFA iauXy06 (IERS Conventions 2010, Tables 5.2a and 5.2b): a\n");
    printf("/// polynomial, %d luni-solar and %d planetary frequencies, %d amplitudes in microarcseconds. The amplitudes of a\n", nfls, nfpl, na);
    printf("/// frequency are consecutive; the rank j of an amplitude in its frequency says whether it is of X or Y (j even: X),\n");
    printf("/// of sin or cos, and the power of t it multiplies (AmplitudeAxis, AmplitudeCos, AmplitudePower).\n");
    printf("/// </summary>\n");
    printf("internal static class CipXy2006Data\n{\n");
    printf("    /// <summary>Polynomial coefficients of t^0 to t^5, X then Y (arcseconds).</summary>\n");
    printf("    internal static readonly double[] Polynomial = [");
    for (int i = 0; i < 12; i++) printf("%.17g%s", xyp[i], i < 11 ? ", " : "");
    printf("];\n\n");
    printf("    internal static readonly int[] AmplitudeAxis = [");
    for (int i = 0; i < 20; i++) printf("%d%s", jaxy[i], i < 19 ? ", " : "");
    printf("];\n");
    printf("    /// <summary>1 when the amplitude multiplies the cosine, 0 the sine.</summary>\n");
    printf("    internal static readonly int[] AmplitudeCos = [");
    for (int i = 0; i < 20; i++) printf("%d%s", jasc[i], i < 19 ? ", " : "");
    printf("];\n");
    printf("    internal static readonly int[] AmplitudePower = [");
    for (int i = 0; i < 20; i++) printf("%d%s", japt[i], i < 19 ? ", " : "");
    printf("];\n\n");
    printf("    /// <summary>Luni-solar multipliers of l, l', F, D, Omega, five per frequency.</summary>\n");
    printf("    internal static readonly int[] LuniSolarMultipliers =\n    [\n");
    for (int i = 0; i < nfls; i++)
        printf("        %d, %d, %d, %d, %d,\n", (int) mfals_raw[5 * i], (int) mfals_raw[5 * i + 1], (int) mfals_raw[5 * i + 2],
               (int) mfals_raw[5 * i + 3], (int) mfals_raw[5 * i + 4]);
    printf("    ];\n\n");
    printf("    /// <summary>Planetary multipliers of l, l', F, D, Omega, Mercury to Neptune and pA, fourteen per frequency.</summary>\n");
    printf("    internal static readonly int[] PlanetaryMultipliers =\n    [\n");
    for (int i = 0; i < nfpl; i++) {
        printf("        ");
        for (int j = 0; j < 14; j++) printf("%d,%s", (int) mfapl_raw[14 * i + j], j < 13 ? " " : "\n");
    }
    printf("    ];\n\n");
    printf("    /// <summary>Index (0-based) of the first amplitude of each frequency, luni-solar then planetary, then the total.</summary>\n");
    printf("    internal static readonly int[] FirstAmplitude =\n    [\n");
    for (int i = 0; i < nnc; i++) printf("%s%d,%s", i % 10 == 0 ? "        " : " ", (int) nc_raw[i] - 1, i % 10 == 9 ? "\n" : "");
    printf("%s%d\n    ];\n\n", nnc % 10 == 0 ? "        " : " ", na);
    printf("    /// <summary>Amplitudes (microarcseconds).</summary>\n");
    printf("    internal static readonly double[] Amplitudes =\n    [\n");
    for (int i = 0; i < na; i++) printf("%s%.17g,%s", i % 6 == 0 ? "        " : " ", a[i], i % 6 == 5 ? "\n" : "");
    printf("\n    ];\n}\n");
    return 0;
}
