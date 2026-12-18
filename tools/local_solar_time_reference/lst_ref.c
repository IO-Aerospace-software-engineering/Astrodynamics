/*
 * Reference harness of the local solar time (#1000). Developer tool, run by hand (see README.md).
 *
 *   lst_ref <kernel dir> probe
 *       et2lst_c against the angle of the Sun in the body-fixed frame read with each aberration correction, on the
 *       Earth (ITRF93, the frame earth_assoc_itrf93.tf associates) and Mars (IAU_MARS), at 9 longitudes and 4000
 *       epochs of 2000-01-02 to 2026-05-09 TDB (the coverage of earth_latest_high_prec.bpc): the correction whose truncated seconds equal those of et2lst_c at every sample is
 *       the one et2lst_c uses, and the sub-second value of that correction is the reference of the managed tests.
 *
 *   lst_ref <kernel dir> table
 *       The sub-second references of the managed tests: true local solar time on the Earth and Mars, mean on the Earth.
 *
 *   lst_ref <kernel dir> nodes mars < lines "ET RAAN INC"
 *       The true LTAN of orbit planes about Mars (IAU_MARS), lines "ET RAAN INC LTAN".
 *
 *   lst_ref <kernel dir> nodes < lines "ET RAAN INC"   (ET in TDB seconds past J2000, angles in rad, in J2000)
 *       The local time of the ascending and descending nodes of each orbit plane at ET, true (the Sun of et2lst_c, LT+S,
 *       in ITRF93) and mean (UT1 + longitude of the node, UT1 taken as UTC, and Aoki et al. 1982's right ascension of
 *       the fictitious mean Sun against the right ascension of the node in the mean equator and equinox of date of
 *       IAU 1976), in seconds of [0, 86400), and the inclination of the plane to the equator of ITRF93 and of J2000.
 *
 *   lst_ref <kernel dir> tle [UTC epoch] < a two-line element set (two lines)
 *       The local time of the nodes of the TLE at its epoch (or at the epoch given, SGP4 from the TLE), from its SGP4 state (evsgp4_c, WGS-72) in TEME, taken as
 *       the true equator and equinox of date (TEME differs from it by the equation of the equinoxes, at most 1.2 s of
 *       time): true against the Sun of et2lst_c (LT+S) rotated to the true equator and equinox of date (IAU 1976/1980),
 *       mean against Aoki et al. 1982's mean Sun.
 *
 *   lst_ref <kernel dir> eot
 *       The equation of time (mean minus true solar time at a longitude) on the 1st and 15th of each month of 2025.
 */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include "SpiceUsr.h"

static void load(const char *dir)
{
    const char *files[] = {"latest_leapseconds.tls", "de440s.bsp", "pck00011.tpc", "gm_de440.tpc",
                           "earth_latest_high_prec.bpc", "earth_fixed.tf", "earth_assoc_itrf93.tf"};
    char path[1024];
    for (size_t i = 0; i < sizeof files / sizeof files[0]; i++)
    {
        snprintf(path, sizeof path, "%s/%s", dir, files[i]);
        furnsh_c(path);
    }
    /* Mean equator and equinox of date (IAU 1976 precession) and true of date (IAU 1980 nutation), J2000-based. */
    static const char mod[][81] = {
        "FRAME_EARTH_MOD_1000 = 1400001",
        "FRAME_1400001_NAME = 'EARTH_MOD_1000'",
        "FRAME_1400001_CLASS = 5",
        "FRAME_1400001_CLASS_ID = 1400001",
        "FRAME_1400001_CENTER = 399",
        "FRAME_1400001_RELATIVE = 'J2000'",
        "FRAME_1400001_DEF_STYLE = 'PARAMETERIZED'",
        "FRAME_1400001_FAMILY = 'MEAN_EQUATOR_AND_EQUINOX_OF_DATE'",
        "FRAME_1400001_PREC_MODEL = 'EARTH_IAU_1976'",
        "FRAME_1400001_ROTATION_STATE = 'ROTATING'",
        "FRAME_EARTH_TOD_1000 = 1400002",
        "FRAME_1400002_NAME = 'EARTH_TOD_1000'",
        "FRAME_1400002_CLASS = 5",
        "FRAME_1400002_CLASS_ID = 1400002",
        "FRAME_1400002_CENTER = 399",
        "FRAME_1400002_RELATIVE = 'J2000'",
        "FRAME_1400002_DEF_STYLE = 'PARAMETERIZED'",
        "FRAME_1400002_FAMILY = 'TRUE_EQUATOR_AND_EQUINOX_OF_DATE'",
        "FRAME_1400002_PREC_MODEL = 'EARTH_IAU_1976'",
        "FRAME_1400002_NUT_MODEL = 'EARTH_IAU_1980'",
        "FRAME_1400002_ROTATION_STATE = 'ROTATING'",
    };
    lmpool_c(mod, 81, sizeof mod / sizeof mod[0]);
}

/* de440s holds the Mars barycentre (4), not Mars (499): an SPK of 499 at the barycentre (zero offset, type 9) stands
 * for it, 20 cm off at most, which moves the angle of the Sun seen from Mars by 1e-12 rad. */
static void mars_at_barycentre(const char *path)
{
    remove(path);
    SpiceInt handle;
    spkopn_c(path, "MARS AT BARYCENTRE", 0, &handle);
    double first, last;
    str2et_c("1999-01-01 TDB", &first);
    str2et_c("2051-01-01 TDB", &last);
    enum { n = 8 };
    double states[n][6] = {{0}}, epochs[n];
    for (int i = 0; i < n; i++) epochs[i] = first + (last - first) * i / (n - 1);
    spkw09_c(handle, 499, 4, "J2000", first, last, "ZERO", 7, n, states, epochs);
    spkcls_c(handle);
    furnsh_c(path);
}

static double norm2pi(double a)
{
    a = fmod(a, twopi_c());
    return a < 0 ? a + twopi_c() : a;
}

/* Local solar time in seconds of [0, 86400) at the planetocentric east longitude lon: et2lst_c's angle, the longitude
 * minus the Sun's planetocentric longitude in the body-fixed frame, plus pi. */
static double true_lst(int body, const char *frame, const char *abcorr, double et, double lon)
{
    double pos[3], lt, r, slon, slat;
    char sun[] = "10";
    char obs[16];
    snprintf(obs, sizeof obs, "%d", body);
    spkpos_c(sun, et, frame, abcorr, obs, pos, &lt);
    reclat_c(pos, &r, &slon, &slat);
    return norm2pi(lon - slon + pi_c()) * 86400.0 / twopi_c();
}

static void probe(void)
{
    mars_at_barycentre("lst_ref_mars499.bsp");
    const char *abcorrs[] = {"NONE", "LT", "LT+S", "CN+S", "XLT+S"};
    const int nab = 5;
    struct { int body; const char *frame; const char *name; } bodies[] = {{399, "ITRF93", "EARTH"}, {499, "IAU_MARS", "MARS"}};
    double lons[] = {-180.0, -135.0, -90.0, -30.0, 0.0, 30.0, 90.0, 135.0, 179.999};
    double et0, et1;
    str2et_c("2000-01-02 TDB", &et0);
    str2et_c("2026-05-09 TDB", &et1); /* coverage of earth_latest_high_prec.bpc: 2000-01-01 to 2026-05-11 */
    const int n = 4000;
    for (int b = 0; b < 2; b++)
    {
        long mismatch[5] = {0};
        double maxdiff[5] = {0};
        long count = 0;
        for (int k = 0; k < n; k++)
        {
            double et = et0 + (et1 - et0) * ((k + 0.5) / n) + 1234.567 * k;
            if (et > et1) et = et0 + fmod(et - et0, et1 - et0);
            for (size_t l = 0; l < sizeof lons / sizeof lons[0]; l++)
            {
                double lon = lons[l] * rpd_c();
                SpiceInt hr, mn, sc;
                char time[64], ampm[64];
                et2lst_c(et, bodies[b].body, lon, "PLANETOCENTRIC", 64, 64, &hr, &mn, &sc, time, ampm);
                double ref = hr * 3600.0 + mn * 60.0 + sc;
                count++;
                for (int a = 0; a < nab; a++)
                {
                    double v = true_lst(bodies[b].body, bodies[b].frame, abcorrs[a], et, lon);
                    double tr = floor(v);
                    double d = v - ref; /* in [0, 1) when the truncation matches */
                    if (d > 43200) d -= 86400;
                    if (d < -43200) d += 86400;
                    if (tr != ref && !(tr == 86400 && ref == 0)) mismatch[a]++;
                    double dd = fabs(d - 0.5);
                    if (dd > maxdiff[a]) maxdiff[a] = dd;
                }
            }
        }
        for (int a = 0; a < nab; a++)
            printf("{\"body\":\"%s\",\"abcorr\":\"%s\",\"samples\":%ld,\"truncationMismatches\":%ld,\"maxDistanceFromSecondCentre\":%.6f}\n",
                   bodies[b].name, abcorrs[a], count, mismatch[a], maxdiff[a]);
    }
    /* A few sub-second reference values for the managed tests. */
    const char *epochs[] = {"2000-01-01 12:00:00 TDB", "2021-01-01 00:00:00 TDB", "2026-03-20 06:30:00 TDB", "2013-11-03 17:45:12.5 TDB"};
    for (int b = 0; b < 2; b++)
        for (int e = 0; e < 4; e++)
        {
            double et;
            str2et_c(epochs[e], &et);
            for (size_t l = 0; l < sizeof lons / sizeof lons[0]; l += 2)
            {
                double lon = lons[l] * rpd_c();
                SpiceInt hr, mn, sc;
                char time[64], ampm[64];
                et2lst_c(et, bodies[b].body, lon, "PLANETOCENTRIC", 64, 64, &hr, &mn, &sc, time, ampm);
                printf("{\"value\":1,\"body\":\"%s\",\"epoch\":\"%s\",\"longitudeDeg\":%.3f,\"et2lst\":\"%s\",\"seconds\":%.9f}\n",
                       bodies[b].name, epochs[e], lons[l], time, true_lst(bodies[b].body, bodies[b].frame, "LT+S", et, lon));
            }
        }
}

/* Aoki et al. 1982 (IAU 1982 GMST): right ascension of the fictitious mean Sun, rad, T Julian centuries of UT1 from J2000. */
static double mean_sun_ra(double t)
{
    double s = 67310.54841 + (8640184.812866 + (0.093104 - 6.2e-6 * t) * t) * t; /* 18h41m50.54841s = 67310.54841 s */
    return norm2pi(s / 86400.0 * twopi_c());
}

/* The true LTAN of orbit planes about Mars ("nodes mars"): the node and the LT+S Sun in IAU_MARS. */
static void mars_nodes(void)
{
    mars_at_barycentre("lst_ref_mars499.bsp");
    double et, raan, inc;
    while (scanf("%lf %lf %lf", &et, &raan, &inc) == 3)
    {
        double h[3] = {sin(inc) * sin(raan), -sin(inc) * cos(raan), cos(inc)};
        double m[3][3], hb[3], node[3], z[3] = {0, 0, 1}, r, lon, lat;
        pxform_c("J2000", "IAU_MARS", et, m);
        mxv_c(m, h, hb);
        ucrss_c(z, hb, node);
        reclat_c(node, &r, &lon, &lat);
        printf("%.0f %.17g %.17g %.9f\n", et, raan, inc, true_lst(499, "IAU_MARS", "LT+S", et, lon));
    }
}

static void nodes(void)
{
    double et, raan, inc;
    while (scanf("%lf %lf %lf", &et, &raan, &inc) == 3)
    {
        /* Angular momentum direction in J2000 from (RAAN, i). */
        double h[3] = {sin(inc) * sin(raan), -sin(inc) * cos(raan), cos(inc)};
        double m[3][3], hb[3], node[3], z[3] = {0, 0, 1};
        /* True: node in ITRF93, Sun LT+S in ITRF93 (et2lst_c). */
        pxform_c("J2000", "ITRF93", et, m);
        mxv_c(m, h, hb);
        ucrss_c(z, hb, node);
        double r, lon, lat;
        reclat_c(node, &r, &lon, &lat);
        double trueAn = true_lst(399, "ITRF93", "LT+S", et, lon);
        /* Mean, UT1 = UTC: mean solar time at Greenwich is UT1 (from midnight), plus the longitude. */
        double deltaEt;
        deltet_c(et, "ET", &deltaEt);
        double utc = et - deltaEt; /* UTC seconds past J2000 (12:00), leap seconds counted through deltet */
        double ut1Day = norm2pi((utc / 86400.0 + 0.5) * twopi_c()) * 86400.0 / twopi_c();
        double meanUt1 = fmod(ut1Day + lon * 86400.0 / twopi_c() + 86400.0, 86400.0);
        /* Mean, Aoki: hour angle of the node relative to the mean Sun in the mean equator and equinox of date. */
        double mm[3][3], hm[3], nm[3];
        pxform_c("J2000", "EARTH_MOD_1000", et, mm);
        mxv_c(mm, h, hm);
        ucrss_c(z, hm, nm);
        double rm, ram, decm;
        recrad_c(nm, &rm, &ram, &decm);
        double t = utc / 86400.0 / 36525.0;
        double meanAoki = norm2pi(ram - mean_sun_ra(t) + pi_c()) * 86400.0 / twopi_c();
        double incBody = acos(hb[2] / vnorm_c(hb)) * dpr_c();
        printf("{\"et\":%.6f,\"inclinationToBodyEquatorDeg\":%.9f,\"inclinationToIcrfEquatorDeg\":%.9f,\"trueLtan\":%.6f,\"trueLtdn\":%.6f,\"meanLtanUt1\":%.6f,\"meanLtanAoki\":%.6f}\n",
               et, incBody, inc * dpr_c(), trueAn, fmod(trueAn + 43200.0, 86400.0), meanUt1, meanAoki);
    }
}

static void tle(const char *at)
{
    char lines[2][80];
    if (!fgets(lines[0], 80, stdin) || !fgets(lines[1], 80, stdin)) return;
    for (int k = 0; k < 2; k++) lines[k][strcspn(lines[k], "\r\n")] = 0;
    double epoch, elems[10], state[6];
    getelm_c(1957, 80, lines, &epoch, elems);
    double geophs[8] = {1.082616e-3, -2.53881e-6, -1.65597e-6, 7.43669161e-2, 120.0, 78.0, 6378.135, 1.0};
    if (at) str2et_c(at, &epoch); /* SGP4 from the TLE to another epoch, inside the coverage of the kernels of the tests */
    evsgp4_c(epoch, geophs, elems, state);
    double h[3], z[3] = {0, 0, 1}, node[3], r, raNode, dec;
    vcrss_c(state, state + 3, h);
    ucrss_c(z, h, node);
    recrad_c(node, &r, &raNode, &dec);
    double sunJ2000[3], m[3][3], sun[3], lt, sunRa, sunDec;
    spkpos_c("10", epoch, "J2000", "LT+S", "399", sunJ2000, &lt);
    pxform_c("J2000", "EARTH_TOD_1000", epoch, m);
    mxv_c(m, sunJ2000, sun);
    recrad_c(sun, &r, &sunRa, &sunDec);
    double trueLtan = norm2pi(raNode - sunRa + pi_c()) * 86400.0 / twopi_c();
    double deltaEt;
    deltet_c(epoch, "ET", &deltaEt);
    double meanLtan = norm2pi(raNode - mean_sun_ra((epoch - deltaEt) / 86400.0 / 36525.0) + pi_c()) * 86400.0 / twopi_c();
    char utc[40];
    et2utc_c(epoch, "ISOC", 3, 40, utc);
    printf("{\"epoch\":\"%s\",\"inclinationDeg\":%.4f,\"trueLtdnHours\":%.6f,\"meanLtdnHours\":%.6f,\"trueLtdnSeconds\":%.6f,\"meanLtdnSeconds\":%.6f}\n",
           utc, elems[3] * dpr_c(), fmod(trueLtan + 43200.0, 86400.0) / 3600.0, fmod(meanLtan + 43200.0, 86400.0) / 3600.0,
           fmod(trueLtan + 43200.0, 86400.0), fmod(meanLtan + 43200.0, 86400.0));
}

/* The references of the managed tests: at integer TDB seconds (exact as a Time), the true local solar time (et2lst_c's
 * arithmetic, LT+S, sub-second) on the Earth and Mars, and the mean (UT1 = UTC from midnight plus the longitude) on the
 * Earth, at 24 epochs from 2000-01-05 to 2026-05-01 and 7 longitudes, ±π included. Lines "BODY ET LON TRUE MEAN UTC FRACTION", the UTC of the mean UTC + FRACTION seconds past J2000 UTC. */
static void table(void)
{
    mars_at_barycentre("lst_ref_mars499.bsp");
    double lons[] = {-pi_c(), -2.0, -0.5, 0.0, 0.75, 2.5, pi_c()};
    double et0, et1;
    str2et_c("2000-01-05 TDB", &et0);
    str2et_c("2026-05-01 TDB", &et1);
    for (int b = 0; b < 2; b++)
        for (int k = 0; k < 24; k++)
        {
            double et = floor(et0 + (et1 - et0) * k / 23.0) + 37 * k; /* integer seconds, spread over the day */
            if (et > et1) et = floor(et1);
            for (int l = 0; l < 7; l++)
            {
                double lon = lons[l];
                if (b == 0)
                {
                    double tr = true_lst(399, "ITRF93", "LT+S", et, lon);
                    double deltaEt;
                    deltet_c(et, "ET", &deltaEt);
                    /* UTC seconds of the day from the integer ET without its rounding: fmod(et, 86400) is exact */
                    double day = fmod(fmod(et, 86400.0) - deltaEt + 43200.0 + 86400.0, 86400.0);
                    double mean = fmod(day + norm2pi(lon) * 86400.0 / twopi_c(), 86400.0);
                    /* The UTC of the instant as SPICE converts it (deltet_c), integer seconds past J2000 UTC plus a
                     * fraction, so that the mean is compared at the same UTC whatever the TDB - TT series of the reader */
                    double whole = floor(deltaEt);
                    printf("EARTH %.1f %.17g %.9f %.9f %.0f %.12f\n", et, lon, tr, mean, et - whole, whole - deltaEt);
                }
                else
                    printf("MARS %.1f %.17g %.9f NaN 0 0\n", et, lon, true_lst(499, "IAU_MARS", "LT+S", et, lon));
            }
        }
}

static void eot(void)
{
    for (int mo = 1; mo <= 12; mo++)
        for (int d = 1; d <= 15; d += 14)
        {
            char s[64];
            double et;
            snprintf(s, sizeof s, "2025-%02d-%02d 12:00:00 UTC", mo, d);
            str2et_c(s, &et);
            double lon = 0.0;
            double tr = true_lst(399, "ITRF93", "LT+S", et, lon);
            double deltaEt;
            deltet_c(et, "ET", &deltaEt);
            double utc = et - deltaEt;
            double mean = fmod(norm2pi((utc / 86400.0 + 0.5) * twopi_c()) * 86400.0 / twopi_c() + 86400.0, 86400.0);
            double e = tr - mean;
            if (e > 43200) e -= 86400;
            if (e < -43200) e += 86400;
            printf("{\"date\":\"2025-%02d-%02d\",\"equationOfTimeSeconds\":%.3f}\n", mo, d, e);
        }
}

int main(int argc, char **argv)
{
    if (argc < 3) { fprintf(stderr, "usage: lst_ref <kernel dir> probe|table|nodes|tle|eot\n"); return 2; }
    erract_c("SET", 0, "ABORT");
    load(argv[1]);
    if (!strcmp(argv[2], "probe")) probe();
    else if (!strcmp(argv[2], "nodes")) { if (argc > 3 && !strcmp(argv[3], "mars")) mars_nodes(); else nodes(); }
    else if (!strcmp(argv[2], "eot")) eot();
    else if (!strcmp(argv[2], "table")) table();
    else if (!strcmp(argv[2], "tle")) tle(argc > 3 ? argv[3] : NULL);
    else return 2;
    return 0;
}
