/*
 * The reference of the space motion of a star (IO.Astrodynamics.Body.Star, #718).
 *
 * For each star and each horizon dt (Julian years of TDB from the catalog epoch), it prints one C# row of
 * StarTests.StarpmCases:
 *   - the inputs, as the doubles the test gives the library: right ascension and declination (rad), the proper motion in
 *     right ascension mu_alpha* = (dalpha/dt) cos(delta), a true angle, and in declination (rad per Julian year), the
 *     parallax (arcsec) and the catalog epoch (TDB days from J2000);
 *   - SOFA's iauStarpm (release 2023-10-11, external-lib/sofa-src/starpm.c), the reference: fed dalpha/dt =
 *     mu_alpha* / cos(delta) (its Note 4: the RA proper motion in coordinate angle), rv = 0, TDB dates (its Note 1); its
 *     direction (the unit vector of its right ascension and declination, evaluated in long double) and the ratio of the
 *     catalog parallax to its parallax at dt, the distance in units of the catalog distance. NaN where iauStarpm cannot be
 *     fed (a declination of +-pi/2, where dalpha/dt is undefined, status -9) or where it does not move the star (status
 *     2: a space velocity above its 0.5c, the synthetic stars of the test suite), its status printed;
 *   - the closed form of the straight line at constant speed (iauStarpm's Note 5, rv = 0), evaluated in long double (x87
 *     80-bit): with x = mu_alpha* dt and y = mu_delta dt, the position in units of the catalog distance is
 *     u0 + x e_alpha + y e_delta, e_alpha = (-sin a0, cos a0, 0) and e_delta = (-sin d0 cos a0, -sin d0 sin a0, cos d0):
 *     its unit vector and its length sqrt(1 + x^2 + y^2).
 *
 * With the argument --velocity (#731), it prints the rows of StarTests.StarpmVelocityCases instead: for each star and each
 * horizon dt of 0, 1, 10, 100 and 1000 Julian years, the velocity in catalog distances per Julian year of TDB
 *   - of iauStarpm, the reference: the central difference of its position (its direction times the ratio of the catalog
 *     parallax to its parallax, evaluated in long double) at dt - 1 and dt + 1 years, over 2 years; NaN where it cannot be
 *     fed or does not move the star, the status of the first failing call printed;
 *   - of the closed form, the derivative of the straight line, constant: mu_alpha* e_alpha + mu_delta e_delta, in long
 *     double.
 *
 * With the argument --radial-velocity (#723), it prints the rows of StarRadialVelocityTests.PositionCases: for each star of
 * a radial velocity rv (m/s, positive receding, as the test gives the library) and each horizon dt of 1, 10, 100 and 1000
 * Julian years,
 *   - iauStarpm, the reference: fed dalpha/dt = mu_alpha* / cos(delta) and rv / 1000 km/s; its direction and the ratio of
 *     the catalog parallax to its parallax, as above; NaN where it cannot be fed (status -9) or where it does not move the
 *     star (status 2: a space velocity above its 0.5c, which the library refuses), its status printed;
 *   - the model of the library evaluated in long double (x87 80-bit): iauStarpm's steps fed mu_alpha* directly, in units
 *     of the catalog distance r0 and of its light time r0/c: the observed space velocity
 *     beta = (r0 (mu_alpha* e_alpha + mu_delta e_delta) / yr + rv u0) / c, iauStarpv's observed-to-inertial correction
 *     (its iteration), the observed place p = u0 + beta_i (tau + 1 - tl2), tau = dt c / r0 and tl2 the light time of the
 *     geometric position u0 + beta_i (tau + 1) (iauStarpm's quadratic): its unit vector and its length.
 * With the argument --radial-velocity-rates, the rows of StarRadialVelocityTests.VelocityCases: for the same stars at 0,
 * 1, 10, 100 and 1000 years, the velocity in catalog distances per Julian year of TDB
 *   - of iauStarpm: Richardson's extrapolation of the central differences of its position over +-1 and +-1/2 year,
 *     (4 D(1/2) - D(1)) / 3, NaN for a status other than 0, the status of the first failing call printed;
 *   - of the model in long double: the derivative of its observed place, c beta_i / (1 + p^ . beta_i).
 *
 * The rows of StarTests are printed by this program, never edited by hand. It builds as every harness of this directory
 * (README.md), from the repository root, and takes no argument, or --velocity, --radial-velocity or
 * --radial-velocity-rates.
 *
 * The catalog values (VizieR, read on 2026-11-16, #718; confirmed by S. Guillet, 2026-11-17): Barnard's star from the
 * Hipparcos new reduction I/311 (J1991.25; its pmRA is mu_alpha* = mu_alpha cos(delta): van Leeuwen 2007, Validation of
 * the new Hipparcos reduction, A&A 474, 653; confirmed by S. Guillet, 2026-11-17) and from Gaia DR3 4472832130942575872
 * (J2016.0), Polaris from I/311; the synthetic stars
 * of the issue: Barnard's I/311 motion and parallax at +89.5 deg and, mirrored, at -89.5 deg, both crossing a pole before
 * 1000 years; stars at +-pi/2 exactly; the synthetic stars of the test suite (1 rad and 0.1 rad/yr, 1.5 rad and 0.1 and
 * 0.05 rad/yr).
 */
#include <math.h>
#include <stdio.h>
#include <string.h>
#include "sofa.h"
#include "sofam.h"

/* The conversions of the test, in the same order of operations, so that the doubles are the same */
#define DEG (M_PI / 180.0)
#define MAS (M_PI / 180.0 / 3600.0 / 1000.0)

typedef struct
{
    const char *label;
    double ra, dec, pmras, pmdec, px, epochDays;
} star_t;

/* A double as a C# literal: %.17g reads back as the same double, NaN as double.NaN */
static const char *literal(double value, char *buffer)
{
    if (isnan(value))
    {
        return "double.NaN";
    }

    sprintf(buffer, "%.17g", value);
    return buffer;
}

static void row(const star_t *s, double years)
{
    double ra2 = NAN, dec2 = NAN, pmr2, pmd2, px2 = NAN, rv2;
    int status = -9;
    long double us[3] = {NAN, NAN, NAN};
    long double ratio = NAN;
    if (fabs(s->dec) < M_PI / 2.0)
    {
        status = iauStarpm(s->ra, s->dec, s->pmras / cos(s->dec), s->pmdec, s->px, 0.0, DJ00, s->epochDays, DJ00,
                           s->epochDays + years * DJY, &ra2, &dec2, &pmr2, &pmd2, &px2, &rv2);
        if (status == 0)
        {
            us[0] = cosl(dec2) * cosl(ra2);
            us[1] = cosl(dec2) * sinl(ra2);
            us[2] = sinl(dec2);
            ratio = (long double)s->px / px2;
        }
    }

    long double x = (long double)s->pmras * years, y = (long double)s->pmdec * years;
    long double ca = cosl(s->ra), sa = sinl(s->ra), cd = cosl(s->dec), sd = sinl(s->dec);
    long double e = cd - y * sd;
    long double p[3] = {ca * e - x * sa, sa * e + x * ca, sd + y * cd};
    long double n = sqrtl(p[0] * p[0] + p[1] * p[1] + p[2] * p[2]);
    long double length = sqrtl(1.0L + x * x + y * y);

    printf("        new(\"%s\", %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.1f, %d,\n", s->label, s->ra, s->dec, s->pmras,
           s->pmdec, s->px, s->epochDays, years, status);
    char b0[32], b1[32], b2[32], b3[32];
    printf("            new Vector3(%s, %s, %s), %s,\n", literal((double)us[0], b0), literal((double)us[1], b1),
           literal((double)us[2], b2), literal((double)ratio, b3));
    printf("            new Vector3(%.17g, %.17g, %.17g), %.17g),\n", (double)(p[0] / n), (double)(p[1] / n),
           (double)(p[2] / n), (double)length);
}

/* iauStarpm's position at dt years, in catalog distances: its direction times px / px2; its status */
static int starpm_position(const star_t *s, double years, long double p[3])
{
    double ra2, dec2, pmr2, pmd2, px2, rv2;
    int status = iauStarpm(s->ra, s->dec, s->pmras / cos(s->dec), s->pmdec, s->px, 0.0, DJ00, s->epochDays, DJ00,
                           s->epochDays + years * DJY, &ra2, &dec2, &pmr2, &pmd2, &px2, &rv2);
    long double ratio = (long double)s->px / px2;
    p[0] = ratio * cosl(dec2) * cosl(ra2);
    p[1] = ratio * cosl(dec2) * sinl(ra2);
    p[2] = ratio * sinl(dec2);
    return status;
}

static void velocity_row(const star_t *s, double years)
{
    const double h = 1.0;
    long double v[3] = {NAN, NAN, NAN};
    int status = -9;
    if (fabs(s->dec) < M_PI / 2.0)
    {
        long double before[3], after[3];
        status = starpm_position(s, years - h, before);
        if (status == 0)
        {
            status = starpm_position(s, years + h, after);
        }

        if (status == 0)
        {
            for (int i = 0; i < 3; i++)
            {
                v[i] = (after[i] - before[i]) / (2.0L * h);
            }
        }
    }

    long double ca = cosl(s->ra), sa = sinl(s->ra), cd = cosl(s->dec), sd = sinl(s->dec);
    long double x = s->pmras, y = s->pmdec;
    long double w[3] = {-x * sa - y * sd * ca, x * ca - y * sd * sa, y * cd};

    printf("        new(\"%s\", %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.1f, %d,\n", s->label, s->ra, s->dec, s->pmras,
           s->pmdec, s->px, s->epochDays, years, status);
    char b0[32], b1[32], b2[32];
    printf("            new Vector3(%s, %s, %s),\n", literal((double)v[0], b0), literal((double)v[1], b1),
           literal((double)v[2], b2));
    printf("            new Vector3(%.17g, %.17g, %.17g)),\n", (double)w[0], (double)w[1], (double)w[2]);
}

/* A star of a radial velocity (m/s, positive receding) */
typedef struct
{
    star_t star;
    double rv;
} rv_star_t;

/* iauStarpm with the radial velocity: its position at dt years, in catalog distances; its status */
static int starpm_rv_position(const rv_star_t *s, double years, long double p[3])
{
    double ra2, dec2, pmr2, pmd2, px2, rv2;
    const star_t *c = &s->star;
    int status = iauStarpm(c->ra, c->dec, c->pmras / cos(c->dec), c->pmdec, c->px, s->rv / 1000.0, DJ00, c->epochDays,
                           DJ00, c->epochDays + years * DJY, &ra2, &dec2, &pmr2, &pmd2, &px2, &rv2);
    long double ratio = (long double)c->px / px2;
    p[0] = ratio * cosl(dec2) * cosl(ra2);
    p[1] = ratio * cosl(dec2) * sinl(ra2);
    p[2] = ratio * sinl(dec2);
    return status;
}

/* The model of the library in long double, in units of r0 and r0/c: its observed place at dt years (p) and the derivative
 * of that place in catalog distances per Julian year (v) */
static void model_rv(const rv_star_t *s, double years, long double p[3], long double v[3])
{
    const star_t *c = &s->star;
    const long double cms = 299792458.0L, yr = 365.25L * 86400.0L;
    const long double r0 = (1.0L / c->px) * (648000.0L / 3.14159265358979323846264338327950288L) * 149597870700.0L;
    long double ca = cosl(c->ra), sa = sinl(c->ra), cd = cosl(c->dec), sd = sinl(c->dec);
    long double u[3] = {cd * ca, cd * sa, sd}, ea[3] = {-sa, ca, 0.0L}, ed[3] = {-sd * ca, -sd * sa, cd};
    long double k = r0 / (cms * yr);
    long double bt[3], betsr = (long double)s->rv / cms;
    for (int i = 0; i < 3; i++)
    {
        bt[i] = k * ((long double)c->pmras * ea[i] + (long double)c->pmdec * ed[i]);
    }

    long double betst = sqrtl(bt[0] * bt[0] + bt[1] * bt[1] + bt[2] * bt[2]);
    long double bett = betst, betr = betsr, d = 0.0L, del = 0.0L, od = 0.0L, odel = 0.0L, odd = 0.0L, oddel = 0.0L;
    for (int i = 0; i < 100; i++)
    {
        d = 1.0L + betr;
        long double w = betr * betr + bett * bett;
        del = -w / (sqrtl(1.0L - w) + 1.0L);
        betr = d * betsr + del;
        bett = d * betst;
        if (i > 0)
        {
            long double dd = fabsl(d - od), ddel = fabsl(del - odel);
            if (i > 1 && dd >= odd && ddel >= oddel)
            {
                break;
            }

            odd = dd;
            oddel = ddel;
        }

        od = d;
        odel = del;
    }

    long double b[3];
    for (int i = 0; i < 3; i++)
    {
        b[i] = d * bt[i] + (d * betsr + del) * u[i];
    }

    long double tau = (long double)years * yr * cms / r0, q[3];
    for (int i = 0; i < 3; i++)
    {
        q[i] = u[i] + b[i] * (tau + 1.0L);
    }

    long double r2 = q[0] * q[0] + q[1] * q[1] + q[2] * q[2], rdv = q[0] * b[0] + q[1] * b[1] + q[2] * b[2];
    long double b2 = b[0] * b[0] + b[1] * b[1] + b[2] * b[2], c2mb2 = 1.0L - b2;
    long double tl2 = (-rdv + sqrtl(rdv * rdv + c2mb2 * r2)) / c2mb2;
    for (int i = 0; i < 3; i++)
    {
        p[i] = u[i] + b[i] * (tau + (1.0L - tl2));
    }

    long double n = sqrtl(p[0] * p[0] + p[1] * p[1] + p[2] * p[2]);
    long double f = 1.0L + (p[0] * b[0] + p[1] * b[1] + p[2] * b[2]) / n;
    for (int i = 0; i < 3; i++)
    {
        v[i] = b[i] / f * (cms * yr / r0);
    }
}

static void rv_row(const rv_star_t *s, double years)
{
    long double us[3] = {NAN, NAN, NAN}, ratio = NAN;
    int status = -9;
    const star_t *c = &s->star;
    if (fabs(c->dec) < M_PI / 2.0)
    {
        long double p[3];
        status = starpm_rv_position(s, years, p);
        if (status == 0)
        {
            ratio = sqrtl(p[0] * p[0] + p[1] * p[1] + p[2] * p[2]);
            for (int i = 0; i < 3; i++)
            {
                us[i] = p[i] / ratio;
            }
        }
    }

    long double m[3], v[3];
    model_rv(s, years, m, v);
    long double n = sqrtl(m[0] * m[0] + m[1] * m[1] + m[2] * m[2]);
    printf("        new(\"%s\", %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.1f, %d,\n", c->label, c->ra, c->dec,
           c->pmras, c->pmdec, c->px, c->epochDays, s->rv, years, status);
    char b0[32], b1[32], b2[32], b3[32];
    printf("            new Vector3(%s, %s, %s), %s,\n", literal((double)us[0], b0), literal((double)us[1], b1),
           literal((double)us[2], b2), literal((double)ratio, b3));
    char m0[32], m1[32], m2[32], m3[32];
    printf("            new Vector3(%s, %s, %s), %s),\n", literal((double)(m[0] / n), m0), literal((double)(m[1] / n), m1),
           literal((double)(m[2] / n), m2), literal((double)n, m3));
}

static void rv_velocity_row(const rv_star_t *s, double years)
{
    long double w[3] = {NAN, NAN, NAN};
    int status = -9;
    const star_t *c = &s->star;
    if (fabs(c->dec) < M_PI / 2.0)
    {
        /* Richardson's extrapolation of the central differences over +-1 and +-1/2 year, (4 D(1/2) - D(1)) / 3, whose
         * truncation is of the fourth order: a star near the barycenter (Barnard's DR3 motion at -0.3c, 10 years after its
         * catalog epoch, 10 years before its closest approach) turns too fast for the second order of --velocity */
        const double steps[4] = {-1.0, -0.5, 0.5, 1.0};
        long double p[4][3];
        status = 0;
        for (int k = 0; k < 4 && status == 0; k++)
        {
            status = starpm_rv_position(s, years + steps[k], p[k]);
        }

        if (status == 0)
        {
            for (int i = 0; i < 3; i++)
            {
                long double wide = (p[3][i] - p[0][i]) / 2.0L, narrow = p[2][i] - p[1][i];
                w[i] = (4.0L * narrow - wide) / 3.0L;
            }
        }
    }

    long double m[3], v[3];
    model_rv(s, years, m, v);
    printf("        new(\"%s\", %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.1f, %d,\n", c->label, c->ra, c->dec,
           c->pmras, c->pmdec, c->px, c->epochDays, s->rv, years, status);
    char b0[32], b1[32], b2[32];
    printf("            new Vector3(%s, %s, %s),\n", literal((double)w[0], b0), literal((double)w[1], b1),
           literal((double)w[2], b2));
    char m0[32], m1[32], m2[32];
    printf("            new Vector3(%s, %s, %s)),\n", literal((double)v[0], m0), literal((double)v[1], m1),
           literal((double)v[2], m2));
}

int main(int argc, char **argv)
{
    const int velocity = argc > 1 && strcmp(argv[1], "--velocity") == 0;
    const int radialVelocity = argc > 1 && strcmp(argv[1], "--radial-velocity") == 0;
    const int radialVelocityRates = argc > 1 && strcmp(argv[1], "--radial-velocity-rates") == 0;
    const double j1991 = -3195.9375, j2016 = 5844.0, j2001 = 366.5;
    const star_t stars[] = {
        {"Barnard I/311", 269.45402263 * DEG, 4.66828781 * DEG, -798.58 * MAS, 10328.12 * MAS, 548.31 / 1000.0, j1991},
        {"Barnard DR3", 269.44850252544 * DEG, 4.73942005111 * DEG, -801.551 * MAS, 10362.394 * MAS, 546.9759 / 1000.0,
         j2016},
        {"Polaris I/311", 37.946143 * DEG, 89.26413778 * DEG, 44.48 * MAS, -11.85 * MAS, 7.54 / 1000.0, j1991},
        {"Barnard I/311 at +89.5 deg", 269.45402263 * DEG, 89.5 * DEG, -798.58 * MAS, 10328.12 * MAS, 548.31 / 1000.0,
         j1991},
        {"Barnard I/311 at -89.5 deg", 269.45402263 * DEG, -89.5 * DEG, -798.58 * MAS, -10328.12 * MAS,
         548.31 / 1000.0, j1991},
        {"North pole", 1.0, M_PI / 2.0, 1.0e-5, 2.0e-5, 0.3792, j2001},
        {"South pole", 1.0, -M_PI / 2.0, 1.0e-5, -2.0e-5, 0.3792, j2001},
        {"1 rad, 0.1 rad/yr", 1.0, 1.0, 0.1, 0.1, 0.3792, j2001},
        {"1.5 rad, 0.1 and 0.05 rad/yr", 1.0, 1.5, 0.05, 0.1, 0.3792, j2001},
        {"-1.5 rad, -0.1 and 0.05 rad/yr", 1.0, -1.5, 0.05, -0.1, 0.3792, j2001},
    };
    const double horizons[] = {1.0, 10.0, 100.0, 1000.0};
    const double velocityHorizons[] = {0.0, 1.0, 10.0, 100.0, 1000.0};
    if (radialVelocity || radialVelocityRates)
    {
        /* Barnard's star from Gaia DR3 with its radial velocity, -110.47 km/s (as #723 gives it; confirmed by S.
         * Guillet, 2026-12-03), and from I/311 with the same; the
         * others synthetic: Polaris receding at 50 km/s, the stars at +-89.5 deg (crossing a pole) and at +-90 deg, a star
         * without proper motion moving along its line of sight, and Barnard's DR3 motion at 0.3c approaching and 0.45c
         * receding (iauStarpv's relativistic correction); the synthetic star of 1 rad at 0.1 rad/yr given 1 km/s and
         * Barnard's DR3 motion at 0.6c, faster than iauStarpv's 0.5c (status 2), which the library refuses */
        const double c = 299792458.0;
        const rv_star_t rvStars[] = {
            {stars[1], -110470.0},
            {{"Barnard I/311, DR3 rv", stars[0].ra, stars[0].dec, stars[0].pmras, stars[0].pmdec, stars[0].px,
              stars[0].epochDays}, -110470.0},
            {{"Polaris I/311, rv +50 km/s", stars[2].ra, stars[2].dec, stars[2].pmras, stars[2].pmdec, stars[2].px,
              stars[2].epochDays}, 50000.0},
            {stars[3], -110470.0},
            {stars[4], 110470.0},
            {stars[5], -50000.0},
            {stars[6], 50000.0},
            {{"No proper motion, rv -1000 km/s", 1.0, 0.5, 0.0, 0.0, 0.3792, j2001}, -1.0e6},
            {{"Barnard DR3 at -0.3c", stars[1].ra, stars[1].dec, stars[1].pmras, stars[1].pmdec, stars[1].px,
              stars[1].epochDays}, -0.3 * c},
            {{"Barnard DR3 at +0.45c", stars[1].ra, stars[1].dec, stars[1].pmras, stars[1].pmdec, stars[1].px,
              stars[1].epochDays}, 0.45 * c},
            {stars[7], 1000.0},
            {{"Barnard DR3 at +0.6c", stars[1].ra, stars[1].dec, stars[1].pmras, stars[1].pmdec, stars[1].px,
              stars[1].epochDays}, 0.6 * c},
        };
        for (size_t i = 0; i < sizeof rvStars / sizeof rvStars[0]; i++)
        {
            if (radialVelocityRates)
            {
                for (size_t k = 0; k < sizeof velocityHorizons / sizeof velocityHorizons[0]; k++)
                {
                    rv_velocity_row(&rvStars[i], velocityHorizons[k]);
                }

                continue;
            }

            for (size_t k = 0; k < sizeof horizons / sizeof horizons[0]; k++)
            {
                rv_row(&rvStars[i], horizons[k]);
            }
        }

        return 0;
    }

    for (size_t i = 0; i < sizeof stars / sizeof stars[0]; i++)
    {
        if (velocity)
        {
            for (size_t k = 0; k < sizeof velocityHorizons / sizeof velocityHorizons[0]; k++)
            {
                velocity_row(&stars[i], velocityHorizons[k]);
            }

            continue;
        }

        for (size_t k = 0; k < sizeof horizons / sizeof horizons[0]; k++)
        {
            row(&stars[i], horizons[k]);
        }
    }

    return 0;
}
