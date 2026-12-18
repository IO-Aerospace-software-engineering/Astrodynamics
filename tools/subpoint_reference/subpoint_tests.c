/*
 * Reference values of the tests of #996 (the sub-observer point and the ground track), CSPICE N0067 alone.
 *
 * Writes, into the directory given as its second argument:
 *   - subpoint.bsp: five two-body Earth orbits (spkw05_c, J2000 about the Earth, ids -990001 to -990005, the orbits of
 *     subpoint_ref.c) and a point fixed on the Earth (spkw08_c in ITRF93, id -990010) at the geodetic coordinates
 *     SITE_LON, SITE_LAT, SITE_ALT on the pck00011 ellipsoid, the position of a site built from those coordinates;
 *   - subpoint_reference.json: subpnt_c (NEAR POINT/ELLIPSOID and INTERCEPT/ELLIPSOID, the nine corrections) for each
 *     observer every 3600 s over 2024-01-10 TDB: the point, the target epoch and srfvec in m, then the WGS84 geodetic
 *     coordinates of the point, the WGS84 altitude of the point minus srfvec (recgeo_c) and the WGS84 altitude of the
 *     observer's geometric position (the point minus the geometric line of sight: srfvec is apparent under +S); and nearpt_c
 *     and surfpt_c (toward the centre) of synthetic positions at the poles, on the equator, on the polar axis and inside
 *     the ellipsoid.
 *
 * Build and run from the repository root:
 *   gcc -O2 -I external-lib/includeLinux tools/subpoint_reference/subpoint_tests.c external-lib/cspice.a -lm -o subpoint_tests
 *   ./subpoint_tests IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SubPointReference
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "SpiceUsr.h"

#define NABC 9
static const char *ABC[NABC] = {"NONE", "LT", "LT+S", "CN", "CN+S", "XLT", "XLT+S", "XCN", "XCN+S"};
static const double WGS84_A = 6378.137, WGS84_F = 1.0 / 298.257223563;
static const double SITE_LON = 0.025133, SITE_LAT = 0.761107, SITE_ALT = 0.150; /* rad, rad, km */
static const int SITE_ID = -990010;

static void check(void)
{
    if (failed_c())
    {
        SpiceChar msg[1841];
        getmsg_c("LONG", sizeof msg, msg);
        fprintf(stderr, "SPICE: %s\n", msg);
        exit(1);
    }
}

typedef struct
{
    int id;
    const char *name;
    double rp_km, ecc, inc_deg, node_deg, argp_deg, m0_deg;
} Orbit;

static const Orbit ORBITS[] = {
    {-990001, "LEO_SSO_700", 7078.137 * (1 - 0.001), 0.001, 98.19, 30.0, 90.0, 0.0},
    {-990002, "LEO_ISS_420", 6798.137, 0.0005, 51.64, 120.0, 30.0, 10.0},
    {-990003, "LEO_POLAR_500", 6878.137, 0.0, 90.0, 0.0, 0.0, 0.0},
    {-990004, "GEO", 42164.137, 0.0002, 0.05, 80.0, 0.0, 0.0},
    {-990005, "HEO_MOLNIYA", 26600.0 * (1 - 0.74), 0.74, 63.4, 200.0, 270.0, 0.0},
};
#define NORB (sizeof ORBITS / sizeof ORBITS[0])

static double ET0, ET1;

static void write_spk(const char *path)
{
    SpiceDouble gm, radii[3];
    SpiceInt n;
    bodvrd_c("EARTH", "GM", 1, &n, &gm);
    bodvrd_c("EARTH", "RADII", 3, &n, radii);
    remove(path);
    SpiceInt handle;
    spkopn_c(path, "SUBPOINT", 0, &handle);
    double first = ET0 - 7200.0, last = ET1 + 7200.0;
    for (size_t k = 0; k < NORB; k++)
    {
        const Orbit *o = &ORBITS[k];
        SpiceDouble elts[8] = {o->rp_km, o->ecc, o->inc_deg * rpd_c(), o->node_deg * rpd_c(), o->argp_deg * rpd_c(),
                               o->m0_deg * rpd_c(), ET0, gm};
        enum { NS = 400 };
        static SpiceDouble states[NS][6];
        static SpiceDouble epochs[NS];
        for (int i = 0; i < NS; i++)
        {
            epochs[i] = first + (last - first) * i / (NS - 1);
            conics_c(elts, epochs[i], states[i]);
        }
        spkw05_c(handle, o->id, 399, "J2000", first, last, o->name, gm, NS, states, epochs);
    }
    /* the site: a constant position in ITRF93, two identical states, type 8 of degree 1 */
    double f = (radii[0] - radii[2]) / radii[0];
    double p[3];
    georec_c(SITE_LON, SITE_LAT, SITE_ALT, radii[0], f, p);
    SpiceDouble sst[2][6] = {{p[0], p[1], p[2], 0, 0, 0}, {p[0], p[1], p[2], 0, 0, 0}};
    spkw08_c(handle, SITE_ID, 399, "ITRF93", first, last, "SITE", 1, 2, sst, first, last - first);
    spkcls_c(handle);
    check();
}

static FILE *J;

static void case_values(const char *obs, const char *target, const char *method, const char *abc, int first)
{
    char fixref[64];
    SpiceInt fcode;
    SpiceBoolean found;
    cnmfrm_c(target, sizeof fixref, &fcode, fixref, &found);
    fprintf(J, "%s\n    {\"observer\": \"%s\", \"target\": \"%s\", \"frame\": \"%s\", \"aberration\": \"%s\", \"method\": \"%s\",\n"
               "     \"points\": [",
            first ? "" : ",", obs, target, fixref, abc, method);
    int k = 0;
    for (double et = ET0; et <= ET1 + 1e-6; et += 3600.0, k++)
    {
        double sp[3], trgepc, srf[3], ob[3], lon, lat, alt, olon, olat, oalt;
        subpnt_c(method, target, et, fixref, abc, obs, sp, &trgepc, srf);
        check();
        vsub_c(sp, srf, ob);
        recgeo_c(sp, WGS84_A, WGS84_F, &lon, &lat, &alt);
        recgeo_c(ob, WGS84_A, WGS84_F, &olon, &olat, &oalt);
        /* the observer's geometric position: under +S srfvec is the apparent vector (stelab_c, or stlabx_c in
           transmission, of the geometric line of sight), so the point minus srfvec is not the observer; the geometric line
           of sight g is the solution of stelab(g) = srfvec, iterated in J2000 */
        double geo[3], glon, glat, galt;
        vequ_c(ob, geo);
        if (strstr(abc, "+S"))
        {
            double ossb[6], r[3][3], app[3], g[3], cor[3], d[3], gf[3];
            SpiceInt ocode;
            SpiceBoolean f2;
            bods2c_c(obs, &ocode, &f2);
            spkssb_c(ocode, et, "J2000", ossb);
            pxform_c("J2000", fixref, trgepc, r);
            mtxv_c(r, srf, app);
            vequ_c(app, g);
            for (int it = 0; it < 20; it++)
            {
                if (abc[0] == 'X')
                    stlabx_c(g, ossb + 3, cor);
                else
                    stelab_c(g, ossb + 3, cor);
                vsub_c(app, cor, d);
                vadd_c(g, d, g);
            }
            mxv_c(r, g, gf);
            vsub_c(sp, gf, geo);
        }
        recgeo_c(geo, WGS84_A, WGS84_F, &glon, &glat, &galt);
        fprintf(J, "%s\n      [%.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.17g]",
                k ? "," : "", et, sp[0] * 1e3, sp[1] * 1e3, sp[2] * 1e3, trgepc, srf[0] * 1e3, srf[1] * 1e3,
                srf[2] * 1e3, lon, lat, alt * 1e3, oalt * 1e3, galt * 1e3);
    }
    fprintf(J, "]}");
}

static void geometry(const char *body, int first)
{
    double r[3];
    SpiceInt n;
    bodvrd_c(body, "RADII", 3, &n, r);
    double f = (r[0] - r[2]) / r[0];
    /* geodetic latitude (deg) and altitude (km) of the synthetic observers, longitude 0.7 rad; then the polar axis */
    double lats[] = {90, -90, 0, 1e-7, 45, -60, 89.9999999};
    double alts[] = {400, 35786, -5, 0.001};
    int k = 0;
    fprintf(J, "%s\n    {\"body\": \"%s\", \"positions\": [", first ? "" : ",", body);
    for (size_t i = 0; i < sizeof lats / sizeof *lats; i++)
        for (size_t j = 0; j < sizeof alts / sizeof *alts; j++)
        {
            double p[3], np[3], ip[3], h, dir[3];
            SpiceBoolean hit;
            georec_c(0.7, lats[i] * rpd_c(), alts[j], r[0], f, p);
            if (fabs(lats[i]) == 90)
                p[0] = p[1] = 0.0; /* exactly on the polar axis */
            nearpt_c(p, r[0], r[1], r[2], np, &h);
            vminus_c(p, dir);
            surfpt_c(p, dir, r[0], r[1], r[2], ip, &hit);
            check();
            fprintf(J, "%s\n      [%.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.17g, %.17g]", k++ ? "," : "",
                    p[0] * 1e3, p[1] * 1e3, p[2] * 1e3, np[0] * 1e3, np[1] * 1e3, np[2] * 1e3, h * 1e3,
                    hit ? ip[0] * 1e3 : NAN, hit ? ip[1] * 1e3 : NAN, hit ? ip[2] * 1e3 : NAN);
        }
    fprintf(J, "]}");
}

int main(int argc, char **argv)
{
    if (argc < 3)
    {
        fprintf(stderr, "usage: %s <Data directory of the tests> <output directory>\n", argv[0]);
        return 2;
    }
    erract_c("SET", 0, "RETURN");
    errprt_c("SET", 0, "NONE");
    const char *kernels[] = {"SolarSystem/latest_leapseconds.tls", "SolarSystem/de440s.bsp", "SolarSystem/pck00011.tpc",
                             "SolarSystem/gm_de440.tpc", "SolarSystem/earth_latest_high_prec.bpc",
                             "SolarSystem/earth_assoc_itrf93.tf", "SolarSystem/moon_080317.tf",
                             "SolarSystem/moon_assoc_me.tf", "SolarSystem/moon_pa_de421_1900-2050.bpc",
                             "SolarSystem/earthstns_itrf93_201023.bsp", "SolarSystem/earth_topo_201023.tf",
                             "LRO/lro-reconstructed-2023349_2024075_v01_little_endian.bsp"};
    char path[4096];
    for (size_t i = 0; i < sizeof kernels / sizeof *kernels; i++)
    {
        snprintf(path, sizeof path, "%s/%s", argv[1], kernels[i]);
        furnsh_c(path);
    }
    check();
    str2et_c("2024-01-10 00:00:00 TDB", &ET0);
    ET1 = ET0 + 86400.0;
    snprintf(path, sizeof path, "%s/subpoint.bsp", argv[2]);
    write_spk(path);
    furnsh_c(path);
    check();

    snprintf(path, sizeof path, "%s/subpoint_reference.json", argv[2]);
    J = fopen(path, "w");
    double radii[3];
    SpiceInt n;
    bodvrd_c("EARTH", "RADII", 3, &n, radii);
    fprintf(J, "{\n  \"start\": %.17g,\n  \"end\": %.17g,\n  \"step\": 3600,\n", ET0, ET1);
    fprintf(J, "  \"site\": {\"id\": %d, \"longitude\": %.17g, \"latitude\": %.17g, \"altitude\": %.17g},\n", SITE_ID,
            SITE_LON, SITE_LAT, SITE_ALT * 1e3);
    fprintf(J, "  \"wgs84\": {\"equatorialRadius\": %.17g, \"flattening\": %.17g},\n", WGS84_A * 1e3, WGS84_F);
    fprintf(J, "  \"orbits\": [");
    for (size_t k = 0; k < NORB; k++)
        fprintf(J, "%s{\"id\": %d, \"name\": \"%s\"}", k ? ", " : "", ORBITS[k].id, ORBITS[k].name);
    fprintf(J, "],\n  \"cases\": [");
    const char *pairs[][2] = {{"-990001", "EARTH"}, {"-990002", "EARTH"}, {"-990003", "EARTH"}, {"-990004", "EARTH"},
                              {"-990005", "EARTH"}, {"LRO", "MOON"},       {"DSS-13", "MOON"},  {"DSS-13", "EARTH"},
                              {"-990010", "MOON"}};
    const char *methods[] = {"NEAR POINT/ELLIPSOID", "INTERCEPT/ELLIPSOID"};
    int first = 1;
    for (size_t p = 0; p < sizeof pairs / sizeof *pairs; p++)
        for (int m = 0; m < 2; m++)
            for (int a = 0; a < NABC; a++)
            {
                case_values(pairs[p][0], pairs[p][1], methods[m], ABC[a], first);
                first = 0;
            }
    fprintf(J, "\n  ],\n  \"geometry\": [");
    geometry("EARTH", 1);
    geometry("MOON", 0);
    geometry("MARS", 0);
    fprintf(J, "\n  ]\n}\n");
    fclose(J);
    return 0;
}
