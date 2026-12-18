/*
 * Surface intercept test reference (#999).
 *
 * Writes the JSON the tests of the surface intercept read (IO.Astrodynamics.Tests/Data/InterceptReference/
 * intercept_reference.json): what CSPICE N0067's sincpt_c (method ELLIPSOID) and ilumin_c give on the kernels of the
 * tests, in metres and seconds of ET.
 *
 *   "sincpt"      the rays of four scenes (FOVLEO and a GEO over the Earth in ITRF93, LRO over the Moon in its body frame,
 *                 DSS-13 toward the Moon), each ray in J2000 from nadir to beyond the limb, with the nine corrections, the
 *                 intercept and, where found, ilumin_c at it;
 *   "dref"        rays of FOVLEO given in ITRF93, a non-inertial frame not centred on the observer, the nine corrections;
 *   "instruments" the boresight and the boundary vectors (getfov_c) of five FOVLEO instruments, intercepted in their own
 *                 frames at twelve epochs, with NONE, LT+S and CN+S;
 *   "site"        the WGS84 coordinates of DSS-13 at the epoch of its scene (recgeo_c of its SPK position in ITRF93), for a
 *                 site built from coordinates;
 *   "geodetic"    recgeo_c of the FOVLEO intercepts on the PCK ellipsoid and on WGS84.
 *
 * Build and run from the repository root (Linux):
 *   gcc -O2 -I external-lib/includeLinux tools/intercept_reference/intercept_tests.c external-lib/cspice.a -lm -o intercept_tests
 *   ./intercept_tests IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data > \
 *       IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/InterceptReference/intercept_reference.json
 */

#include <stdio.h>
#include <string.h>
#include "SpiceUsr.h"

static const char *CORRECTIONS[] = {"NONE", "LT", "LT+S", "CN", "CN+S", "XLT", "XLT+S", "XCN", "XCN+S"};
#define NCORR 9

static void direction(int trg, double et, int obs, double angle, double out[3]) {
    double p[3], lt, axis[3], z[3] = {0, 0, 1};
    spkezp_c(trg, et, "J2000", "NONE", obs, p, &lt);
    vcrss_c(p, z, axis);
    if (vnorm_c(axis) == 0.0) axis[0] = 1.0;
    vrotv_c(p, axis, angle, out);
    vhat_c(out, out);
}

static double limb_angle(const char *trgName, const char *fixref, double et, int trg, int obs, const char *obsName) {
    double lo = 0.0, hi = 1.5;
    for (int i = 0; i < 200; i++) {
        double mid = 0.5 * (lo + hi), d[3], sp[3], tr, sv[3];
        SpiceBoolean found;
        direction(trg, et, obs, mid, d);
        sincpt_c("ELLIPSOID", trgName, et, fixref, "NONE", obsName, "J2000", d, sp, &tr, sv, &found);
        if (found) lo = mid; else hi = mid;
    }
    return lo;
}

static void vec(const char *name, const double v[3], double scale) {
    printf("\"%s\": [%.17g, %.17g, %.17g]", name, v[0] * scale, v[1] * scale, v[2] * scale);
}

static int first;
static void sep(void) {
    if (!first) printf(",\n");
    first = 0;
}

/* One sincpt_c case, and ilumin_c at its point when found */
static void intercept_case(const char *label, int obs, const char *obsName, int trg, const char *trgName, const char *fixref,
                           double et, const char *dref, const double dvec[3], const char *abcorr, int withIlumin) {
    double sp[3], tr, sv[3];
    SpiceBoolean found;
    sincpt_c("ELLIPSOID", trgName, et, fixref, abcorr, obsName, dref, dvec, sp, &tr, sv, &found);
    sep();
    printf("    {\"label\": \"%s\", \"observer\": %d, \"target\": %d, \"frame\": \"%s\", \"et\": %.17g, \"dref\": \"%s\", ", label,
           obs, trg, fixref, et, dref);
    vec("direction", dvec, 1.0);
    printf(", \"aberration\": \"%s\", \"found\": %s", abcorr, found ? "true" : "false");
    if (found) {
        printf(", ");
        vec("point", sp, 1000.0);
        printf(", \"targetEpoch\": %.17g, ", tr);
        vec("observerToPoint", sv, 1000.0);
        if (withIlumin) {
            double tr2, sv2[3], phase, inc, em;
            ilumin_c("ELLIPSOID", trgName, et, fixref, abcorr, obsName, sp, &tr2, sv2, &phase, &inc, &em);
            printf(", \"ilumin\": {\"phase\": %.17g, \"incidence\": %.17g, \"emission\": %.17g, \"targetEpoch\": %.17g, ", phase, inc, em, tr2);
            vec("observerToPoint", sv2, 1000.0);
            printf("}");
        }
    }
    printf("}");
}

int main(int argc, char **argv) {
    if (argc != 2) {
        fprintf(stderr, "usage: %s <IO.Astrodynamics.Tests/Data>\n", argv[0]);
        return 1;
    }
    const char *kernels[] = {"SolarSystem/latest_leapseconds.tls", "SolarSystem/de440s.bsp", "SolarSystem/pck00011.tpc",
                             "SolarSystem/gm_de440.tpc", "SolarSystem/earth_latest_high_prec.bpc",
                             "SolarSystem/earth_fixed.tf", "SolarSystem/earth_assoc_itrf93.tf",
                             "SolarSystem/moon_080317.tf", "SolarSystem/moon_assoc_me.tf",
                             "SolarSystem/moon_pa_de421_1900-2050.bpc", "SolarSystem/earthstns_itrf93_201023.bsp",
                             "SolarSystem/earth_topo_201023.tf",
                             "LRO/lro-reconstructed-2023349_2024075_v01_little_endian.bsp",
                             "OccultationReference/geo_season.bsp", "FieldOfViewReference/fovleo.bsp",
                             "FieldOfViewReference/fovleo.bc", "FieldOfViewReference/fovleo.tsc",
                             "FieldOfViewReference/fovleo.tf", "FieldOfViewReference/fovleo_instruments.tf",
                             "FieldOfViewReference/fovleo_instruments.ti"};
    char path[1024];
    for (unsigned i = 0; i < sizeof kernels / sizeof kernels[0]; i++) {
        snprintf(path, sizeof path, "%s/%s", argv[1], kernels[i]);
        furnsh_c(path);
    }

    char moonFrame[40];
    SpiceInt frcode;
    SpiceBoolean ok;
    cnmfrm_c("MOON", sizeof moonFrame, &frcode, moonFrame, &ok);
    double etLro, etGeo, etSite;
    str2et_c("2024-01-15 12:00:00 TDB", &etLro);
    str2et_c("2026-03-01 06:00:00 TDB", &etGeo);
    str2et_c("2024-01-20 03:00:00 TDB", &etSite);
    double etLeo = 828273600.0 + 1234.5;

    struct {
        const char *name;
        int obs, trg;
        const char *obsName, *trgName, *fixref;
        double et;
    } scenes[] = {
        {"FOVLEO", -470101, 399, "FOVLEO", "EARTH", "ITRF93", etLeo},
        {"GEO", -470002, 399, "-470002", "EARTH", "ITRF93", etGeo},
        {"LRO", -85, 301, "LRO", "MOON", moonFrame, etLro},
        {"DSS-13", 399013, 301, "DSS-13", "MOON", moonFrame, etSite},
    };
    struct {
        const char *label;
        double fraction, offset; /* the angle: fraction of the limb angle plus offset */
    } rays[] = {
        {"nadir", 0.0, 0.0}, {"40% of the limb", 0.4, 0.0}, {"90% of the limb", 0.9, 0.0}, {"1e-4 rad inside the limb", 1.0, -1e-4},
        {"1e-6 rad inside the limb", 1.0, -1e-6}, {"1e-6 rad outside the limb", 1.0, 1e-6}, {"1e-3 rad outside the limb", 1.0, 1e-3},
    };

    printf("{\n  \"sincpt\": [\n");
    first = 1;
    for (unsigned s = 0; s < sizeof scenes / sizeof scenes[0]; s++) {
        double limb = limb_angle(scenes[s].trgName, scenes[s].fixref, scenes[s].et, scenes[s].trg, scenes[s].obs, scenes[s].obsName);
        for (unsigned r = 0; r < sizeof rays / sizeof rays[0]; r++) {
            double d[3], angle = rays[r].fraction * limb + rays[r].offset;
            direction(scenes[s].trg, scenes[s].et, scenes[s].obs, angle, d);
            char label[96];
            snprintf(label, sizeof label, "%s %s", scenes[s].name, rays[r].label);
            for (int k = 0; k < NCORR; k++)
                intercept_case(label, scenes[s].obs, scenes[s].obsName, scenes[s].trg, scenes[s].trgName, scenes[s].fixref,
                               scenes[s].et, "J2000", d, CORRECTIONS[k], 1);
        }
    }

    printf("\n  ],\n  \"dref\": [\n");
    first = 1;
    {
        double limb = limb_angle("EARTH", "ITRF93", etLeo, 399, -470101, "FOVLEO");
        double fractions[] = {0.0, 0.4, 0.9};
        for (int r = 0; r < 3; r++) {
            double d[3], rot[3][3], dItrf[3];
            direction(399, etLeo, -470101, fractions[r] * limb, d);
            pxform_c("J2000", "ITRF93", etLeo, rot);
            mxv_c(rot, d, dItrf);
            char label[64];
            snprintf(label, sizeof label, "FOVLEO ITRF93 ray %.0f%% of the limb", 100.0 * fractions[r]);
            for (int k = 0; k < NCORR; k++)
                intercept_case(label, -470101, "FOVLEO", 399, "EARTH", "ITRF93", etLeo, "ITRF93", dItrf, CORRECTIONS[k], 0);
        }
    }

    printf("\n  ],\n  \"instruments\": [\n");
    first = 1;
    {
        int ids[] = {-470101001, -470101002, -470101005, -470101006, -470101007};
        const char *abs[] = {"NONE", "LT+S", "CN+S"};
        for (unsigned k = 0; k < sizeof ids / sizeof ids[0]; k++) {
            char shape[32], frame[64];
            double bs[3], bounds[10][3];
            SpiceInt nb;
            getfov_c(ids[k], 10, sizeof shape, sizeof frame, shape, frame, bs, &nb, bounds);
            for (int t = 0; t < 12; t++) {
                double et = 828273600.0 + 900.0 * t;
                for (int v = -1; v < nb; v++) {
                    char label[64];
                    snprintf(label, sizeof label, "%d %s %d", ids[k], v < 0 ? "boresight" : "boundary", v);
                    for (int a = 0; a < 3; a++)
                        intercept_case(label, -470101, "FOVLEO", 399, "EARTH", "ITRF93", et, frame, v < 0 ? bs : bounds[v], abs[a], 0);
                }
            }
        }
    }

    printf("\n  ],\n  \"site\": ");
    {
        double st[6], lt, lon, lat, alt;
        spkezr_c("DSS-13", etSite, "ITRF93", "NONE", "EARTH", st, &lt);
        recgeo_c(st, 6378.137, 1.0 / 298.257223563, &lon, &lat, &alt);
        printf("{\"et\": %.17g, \"longitude\": %.17g, \"latitude\": %.17g, \"altitude\": %.17g, ", etSite, lon, lat, alt * 1000.0);
        vec("position", st, 1000.0);
        printf("}");
    }

    printf(",\n  \"geodetic\": [\n");
    first = 1;
    {
        double re[3];
        SpiceInt n;
        bodvcd_c(399, "RADII", 3, &n, re);
        double limb = limb_angle("EARTH", "ITRF93", etLeo, 399, -470101, "FOVLEO");
        for (int j = 0; j < 4; j++) {
            double et = etLeo + 600.0 * j, d[3], sp[3], tr, sv[3];
            SpiceBoolean found;
            direction(399, et, -470101, 0.25 * limb * j, d);
            sincpt_c("ELLIPSOID", "EARTH", et, "ITRF93", "CN+S", "FOVLEO", "J2000", d, sp, &tr, sv, &found);
            double lon1, lat1, alt1, lon2, lat2, alt2;
            recgeo_c(sp, re[0], (re[0] - re[2]) / re[0], &lon1, &lat1, &alt1);
            recgeo_c(sp, 6378.137, 1.0 / 298.257223563, &lon2, &lat2, &alt2);
            sep();
            printf("    {\"et\": %.17g, ", et);
            vec("direction", d, 1.0);
            printf(", ");
            vec("point", sp, 1000.0);
            printf(", \"shape\": [%.17g, %.17g, %.17g], \"wgs84\": [%.17g, %.17g, %.17g]}", lon1, lat1, alt1 * 1000.0, lon2, lat2,
                   alt2 * 1000.0);
        }
    }
    printf("\n  ]\n}\n");
    if (failed_c()) {
        char msg[1841];
        getmsg_c("LONG", sizeof msg, msg);
        fprintf(stderr, "SPICE error: %s\n", msg);
        return 1;
    }
    return 0;
}
