/*
 * Generates the coefficient tables of the IAU 2000A nutation (SOFA iauNut00a: 678 luni-solar and 687 planetary
 * terms, Mathews, Herring & Buffett 2002, IERS Conventions 2010 Tables 5.3a and 5.3b) as C# source, for the
 * measurements of #993 (tools/iers_rotation_cost).
 *
 * The tables are static locals of iauNut00a, so they cannot be linked against. As extract_s06.c does for iauS06, this
 * program parses them from the vendored SOFA source (nut00a.c), then checks the parsed series against iauNut00a itself
 * from 1990 to 2040 before printing anything: the C# file is produced only if the series evaluated here reproduces
 * iauNut00a to the bit (the same operations in the same order).
 *
 * Usage, from the repository root (see README.md for the build):
 *   ./extract_nut00a external-lib/sofa-src/nut00a.c > tools/iers_rotation_cost/Nutation2000AData.cs
 * and, with --library, the library's internal table (the same numbers, the library's header, namespace and class):
 *   ./extract_nut00a --library external-lib/sofa-src/nut00a.c \
 *       > IO.Astrodynamics.Net/IO.Astrodynamics/Frames/Iau2000ANutationData.cs
 */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include "sofa.h"
#include "sofam.h"

#define NLS_EXPECTED 678
#define NPL_EXPECTED 687

static double ls[NLS_EXPECTED][11]; /* nl nlp nf nd nom  sp spt cp  ce cet se (0.1 uas) */
static int pl[NPL_EXPECTED][17];    /* nl nf nd nom nme nve nea nma nju nsa nur nne npa  sp cp se ce (0.1 uas) */
static int nls = 0, npl = 0;

/* Reads the whole file into memory with the C comments blanked out. */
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

/* Collects the numbers of the initializer that follows `marker`, up to its closing "};". */
static int read_numbers(const char *text, const char *marker, double *out, int capacity)
{
    const char *p = strstr(text, marker);
    if (!p) { fprintf(stderr, "marker not found: %s\n", marker); exit(1); }
    p = strchr(p, '{');
    const char *end = strstr(p, "};");
    int n = 0;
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
    static double buffer[NPL_EXPECTED * 17 + NLS_EXPECTED * 11];

    int n = read_numbers(text, "} xls[] =", buffer, NLS_EXPECTED * 11 + 1);
    if (n % 11 != 0) { fprintf(stderr, "luni-solar: %d numbers, not a multiple of 11\n", n); exit(1); }
    nls = n / 11;
    for (int i = 0; i < nls; i++) memcpy(ls[i], buffer + 11 * i, sizeof ls[i]);

    n = read_numbers(text, "} xpl[] =", buffer, NPL_EXPECTED * 17 + 1);
    if (n % 17 != 0) { fprintf(stderr, "planetary: %d numbers, not a multiple of 17\n", n); exit(1); }
    npl = n / 17;
    for (int i = 0; i < npl; i++)
        for (int j = 0; j < 17; j++) {
            if (buffer[17 * i + j] != (int) buffer[17 * i + j]) { fprintf(stderr, "planetary: not an integer\n"); exit(1); }
            pl[i][j] = (int) buffer[17 * i + j];
        }
    free(text);

    if (nls != NLS_EXPECTED || npl != NPL_EXPECTED) {
        fprintf(stderr, "unexpected table sizes: luni-solar %d, planetary %d\n", nls, npl);
        exit(1);
    }
}

/* Evaluates the parsed series exactly as iauNut00a does (same arguments, same order of the operations). */
static void evaluate(double date1, double date2, double *dpsi, double *deps)
{
    const double U2R = DAS2R / 1e7;
    double t = ((date1 - DJ00) + date2) / DJC;

    double el = iauFal03(t);
    double elp = fmod(1287104.79305 + t * (129596581.0481 + t * (-0.5532 + t * (0.000136 + t * (-0.00001149)))), TURNAS) * DAS2R;
    double f = iauFaf03(t);
    double d = fmod(1072260.70369 + t * (1602961601.2090 + t * (-6.3706 + t * (0.006593 + t * (-0.00003169)))), TURNAS) * DAS2R;
    double om = iauFaom03(t);

    double dp = 0.0, de = 0.0;
    for (int i = nls - 1; i >= 0; i--) {
        double arg = fmod(ls[i][0] * el + ls[i][1] * elp + ls[i][2] * f + ls[i][3] * d + ls[i][4] * om, D2PI);
        double sarg = sin(arg), carg = cos(arg);
        dp += (ls[i][5] + ls[i][6] * t) * sarg + ls[i][7] * carg;
        de += (ls[i][8] + ls[i][9] * t) * carg + ls[i][10] * sarg;
    }
    double dpsils = dp * U2R, depsls = de * U2R;

    double al = fmod(2.35555598 + 8328.6914269554 * t, D2PI);
    double af = fmod(1.627905234 + 8433.466158131 * t, D2PI);
    double ad = fmod(5.198466741 + 7771.3771468121 * t, D2PI);
    double aom = fmod(2.18243920 - 33.757045 * t, D2PI);
    double apa = iauFapa03(t);
    double alme = iauFame03(t), alve = iauFave03(t), alea = iauFae03(t), alma = iauFama03(t);
    double alju = iauFaju03(t), alsa = iauFasa03(t), alur = iauFaur03(t);
    double alne = fmod(5.321159000 + 3.8127774000 * t, D2PI);

    dp = 0.0;
    de = 0.0;
    for (int i = npl - 1; i >= 0; i--) {
        const int *x = pl[i];
        double arg = fmod((double) x[0] * al + (double) x[1] * af + (double) x[2] * ad + (double) x[3] * aom
                          + (double) x[4] * alme + (double) x[5] * alve + (double) x[6] * alea + (double) x[7] * alma
                          + (double) x[8] * alju + (double) x[9] * alsa + (double) x[10] * alur + (double) x[11] * alne
                          + (double) x[12] * apa, D2PI);
        double sarg = sin(arg), carg = cos(arg);
        dp += (double) x[13] * sarg + (double) x[14] * carg;
        de += (double) x[15] * sarg + (double) x[16] * carg;
    }
    *dpsi = dpsils + dp * U2R;
    *deps = depsls + de * U2R;
}

static void self_check(void)
{
    /* 1990 to 2040, every 7.3 days or so, at varying fractions of the day: bit for bit iauNut00a. */
    double worst = 0.0;
    int count = 0;
    for (double days = -3652.5; days <= 14610.0; days += 7.30517) {
        double dp1, de1, dp2, de2;
        evaluate(DJ00, days, &dp1, &de1);
        iauNut00a(DJ00, days, &dp2, &de2);
        double diff = fmax(fabs(dp1 - dp2), fabs(de1 - de2));
        if (diff > worst) worst = diff;
        count++;
    }
    if (worst != 0.0) {
        fprintf(stderr, "parsed series differs from iauNut00a by %.3e rad\n", worst);
        exit(1);
    }
    fprintf(stderr, "extract_nut00a: %d luni-solar and %d planetary terms, bit for bit iauNut00a on %d epochs 1990-2040\n",
            nls, npl, count);
}

int main(int argc, char **argv)
{
    int library = argc == 3 && strcmp(argv[1], "--library") == 0;
    if (argc != 2 && !library) {
        fprintf(stderr, "usage: %s [--library] path/to/sofa-src/nut00a.c\n", argv[0]);
        return 1;
    }
    parse_source(argv[argc - 1]);
    self_check();

    const char *cls;
    if (library) {
        cls = "Iau2000ANutationData";
        printf("// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)\n");
        printf("// Generated by tools/sofa_reference/extract_nut00a.c --library from the SOFA iauNut00a source (release 2023-10-11).\n");
        printf("// Do not edit by hand. Derived from SOFA software; not itself SOFA software (SOFA licence, see nut00a.c).\n");
        printf("namespace IO.Astrodynamics.Frames;\n\n");
        printf("/// <summary>\n");
        printf("/// The IAU 2000A nutation series (Mathews, Herring and Buffett 2002, MHB2000): the coefficients of the IERS\n");
        printf("/// Conventions 2010, Tables 5.3a and 5.3b, as SOFA iauNut00a carries them (confirmed by S. Guillet, 2026-12-18): %d\n", nls);
        printf("/// luni-solar and %d planetary terms, amplitudes in 0.1 microarcsecond, in the order of the SOFA tables. Read by\n", npl);
        printf("/// <see cref=\"Iau2000ANutation\"/> (#993). The generator reproduced iauNut00a to the bit from these numbers before\n");
        printf("/// printing them.\n");
        printf("/// </summary>\n");
    } else {
        cls = "Nutation2000AData";
        printf("// Generated by tools/sofa_reference/extract_nut00a.c from the SOFA iauNut00a source (release 2023-10-11).\n");
        printf("// Do not edit by hand. Derived from SOFA software; not itself SOFA software (SOFA licence, see nut00a.c).\n");
        printf("namespace IersRotationCost;\n\n");
        printf("/// <summary>\n");
        printf("/// The IAU 2000A nutation series of SOFA iauNut00a (IERS Conventions 2010, Tables 5.3a and 5.3b): %d luni-solar\n", nls);
        printf("/// and %d planetary terms, amplitudes in 0.1 microarcsecond, in the order of the SOFA tables.\n", npl);
        printf("/// </summary>\n");
    }
    printf("internal static class %s\n{\n", cls);
    printf("    /// <summary>Luni-solar multipliers of l, l', F, D, Omega, five per term.</summary>\n");
    printf("    internal static readonly int[] LuniSolarMultipliers =\n    [\n");
    for (int i = 0; i < nls; i++)
        printf("        %d, %d, %d, %d, %d,\n", (int) ls[i][0], (int) ls[i][1], (int) ls[i][2], (int) ls[i][3], (int) ls[i][4]);
    printf("    ];\n\n");
    printf("    /// <summary>Luni-solar amplitudes sp, spt, cp, ce, cet, se, six per term (0.1 microarcsecond, and per century).</summary>\n");
    printf("    internal static readonly double[] LuniSolarAmplitudes =\n    [\n");
    for (int i = 0; i < nls; i++)
        printf("        %.17g, %.17g, %.17g, %.17g, %.17g, %.17g,\n", ls[i][5], ls[i][6], ls[i][7], ls[i][8], ls[i][9], ls[i][10]);
    printf("    ];\n\n");
    printf("    /// <summary>Planetary multipliers of l, F, D, Omega, Mercury to Neptune and pA, thirteen per term.</summary>\n");
    printf("    internal static readonly int[] PlanetaryMultipliers =\n    [\n");
    for (int i = 0; i < npl; i++) {
        printf("        ");
        for (int j = 0; j < 13; j++) printf("%d,%s", pl[i][j], j < 12 ? " " : "\n");
    }
    printf("    ];\n\n");
    printf("    /// <summary>Planetary amplitudes sp, cp, se, ce, four per term (0.1 microarcsecond).</summary>\n");
    printf("    internal static readonly double[] PlanetaryAmplitudes =\n    [\n");
    for (int i = 0; i < npl; i++) printf("        %d, %d, %d, %d,\n", pl[i][13], pl[i][14], pl[i][15], pl[i][16]);
    printf("    ];\n}\n");
    return 0;
}
