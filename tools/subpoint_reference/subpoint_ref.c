/*
 * Reference measurements of the design of #996 (geodetic sub-observer point and ground track).
 *
 * CSPICE N0067 (external-lib/cspice.a) only. Writes a temporary SPK of five two-body Earth orbits (spkw05_c), then,
 * over one day every 60 s, for each observer and each aberration correction, compares CSPICE's subpnt_c
 * (NEAR POINT/ELLIPSOID and INTERCEPT/ELLIPSOID) with:
 *   - BYHAND: the point computed as the library computes SubObserverPoint today, from the observer's state read from
 *     the target in the target's frame with the correction (spkezr_c(observer, et, fixref, abcorr, target)), then
 *     nearpt_c (near point) or surfpt_c along the line to the centre (intercept);
 *   - CENTRE: subpnt_c's geometry with the body at the light time of its centre (the observer at et, the target body,
 *     position and orientation, at et -/+ lt_centre);
 *   - SURFACE: the same with the light time of the surface point (zzsfxcor's semantics), one update for LT/XLT,
 *     converged for CN/XCN; with +S the stellar aberration applied to the observer-to-centre vector.
 * Prints the largest distance on the surface (m) and the largest |trgepc| difference (s) of each.
 * Then the datum measurement (near point of the PCK ellipsoid, its WGS84 coordinates against the WGS84 geodetic
 * coordinates of the observer), and the intercept/near-point separation on a synthetic grid.
 *
 * Build and run from the repository root:
 *   gcc -O2 -I external-lib/includeLinux tools/subpoint_reference/subpoint_ref.c external-lib/cspice.a -lm -o subpoint_ref
 *   ./subpoint_ref IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data
 */
#include <math.h>
#include <stdio.h>
#include <string.h>
#include <stdlib.h>
#include "SpiceUsr.h"

#define NABC 9
static const char *ABC[NABC] = {"NONE", "LT", "LT+S", "CN", "CN+S", "XLT", "XLT+S", "XCN", "XCN+S"};
static const double C_KMS = 299792.458;

static char DATA[1024];
static long HIST[12]; /* CN and XCN: how many light-time updates moved the light time by more than 1e-12 s */

static void load(const char *rel)
{
    char path[2048];
    snprintf(path, sizeof path, "%s/%s", DATA, rel);
    furnsh_c(path);
}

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
    SpiceDouble gm;
    SpiceInt n;
    bodvrd_c("EARTH", "GM", 1, &n, &gm);
    remove(path);
    SpiceInt handle;
    spkopn_c(path, "SUBPOINT", 0, &handle);
    for (size_t k = 0; k < NORB; k++)
    {
        const Orbit *o = &ORBITS[k];
        SpiceDouble elts[8] = {o->rp_km, o->ecc, o->inc_deg * rpd_c(), o->node_deg * rpd_c(), o->argp_deg * rpd_c(),
                               o->m0_deg * rpd_c(), ET0, gm};
        enum { NS = 400 };
        static SpiceDouble states[NS][6];
        static SpiceDouble epochs[NS];
        double first = ET0 - 3600.0, last = ET1 + 3600.0;
        for (int i = 0; i < NS; i++)
        {
            epochs[i] = first + (last - first) * i / (NS - 1);
            conics_c(elts, epochs[i], states[i]);
        }
        spkw05_c(handle, o->id, 399, "J2000", first, last, o->name, gm, NS, states, epochs);
    }
    spkcls_c(handle);
    check();
}

typedef struct
{
    const char *obs;
    const char *target;
} Pair;

static void radii(const char *target, double r[3])
{
    SpiceInt n;
    bodvrd_c(target, "RADII", 3, &n, r);
}

static double dist(const double a[3], const double b[3])
{
    return vdist_c(a, b) * 1000.0;
}


static SpiceInt code(const char *name)
{
    SpiceInt c;
    SpiceBoolean found;
    bods2c_c(name, &c, &found);
    if (!found)
    {
        fprintf(stderr, "no code for %s\n", name);
        exit(1);
    }
    return c;
}

/* The observer's position from the target centre in the target's body-fixed frame, the body (position and
   orientation) at et + s lt, the observer at et; r receives the rotation J2000 to the body-fixed frame. */
static void observer_fixed(SpiceInt target, const char *fixref, double et, double s, double lt, const double obsssb[6],
                           double out[3], double *trgepc, double r[3][3])
{
    double tssb[6], tpos[3];
    *trgepc = et + s * lt;
    spkssb_c(target, *trgepc, "J2000", tssb);
    vsub_c(tssb, obsssb, tpos);
    pxform_c("J2000", fixref, *trgepc, r);
    mxv_c(r, tpos, out);
    vminus_c(out, out);
}

static void surface_point(int near, const double obsfix[3], const double rad[3], double sp[3])
{
    if (near)
    {
        double alt;
        nearpt_c(obsfix, rad[0], rad[1], rad[2], sp, &alt);
    }
    else
    {
        double dir[3];
        SpiceBoolean found;
        vminus_c(obsfix, dir);
        surfpt_c(obsfix, dir, rad[0], rad[1], rad[2], sp, &found);
        if (!found)
        {
            fprintf(stderr, "surfpt: no intercept\n");
            exit(1);
        }
    }
}

/* The stellar aberration of the vector from the observer to the surface point (stelab_c, or stlabx_c in transmission),
   applied as a shift of the body: the observer's body-fixed position moved by minus the correction, then the surface
   point of that position. */
static void stellar(int near, double s, const double obsssb[6], double r[3][3], const double rad[3], double obsfix[3],
                    double sp[3])
{
    double srf[3], srfj[3], cor[3], d[3], df[3];
    vsub_c(sp, obsfix, srf);
    mtxv_c(r, srf, srfj);
    if (s < 0)
        stelab_c(srfj, obsssb + 3, cor);
    else
        stlabx_c(srfj, obsssb + 3, cor);
    vsub_c(cor, srfj, d);
    mxv_c(r, d, df);
    vsub_c(obsfix, df, obsfix);
    surface_point(near, obsfix, rad, sp);
}

/* The point with the body at the light time of its centre (mode 0), or at the light time of the surface point (one
   update for LT/XLT, converged for CN/XCN), +S applied to the surface vector at each step (mode 1) or once at the end
   (mode 2). */
static void model_point(int mode, int near, const char *obs, const char *target, const char *fixref, const char *abc,
                        double et, const double rad[3], double sp[3], double *trgepc)
{
    SpiceInt tc = code(target), oc = code(obs);
    double obsssb[6], obsfix[3], r[3][3];
    spkssb_c(oc, et, "J2000", obsssb);
    int none = strcmp(abc, "NONE") == 0;
    int st = strstr(abc, "+S") != NULL;
    int xmit = abc[0] == 'X';
    int converged = strstr(abc, "CN") != NULL;
    double s = xmit ? 1.0 : -1.0;
    if (none)
    {
        observer_fixed(tc, fixref, et, 0.0, 0.0, obsssb, obsfix, trgepc, r);
        surface_point(near, obsfix, rad, sp);
        return;
    }
    char base[8];
    snprintf(base, sizeof base, "%s", abc);
    char *plus = strchr(base, '+');
    if (plus)
        *plus = 0;
    double tpos[3], lt;
    spkezp_c(tc, et, "J2000", base, oc, tpos, &lt);
    observer_fixed(tc, fixref, et, s, lt, obsssb, obsfix, trgepc, r);
    /* The first estimate as subpnt_c takes it (rule R8 of #999): spkezp_c's centre position, read at the previous
       light-time iterate, with the orientation at the light time it returns */
    mxv_c(r, tpos, obsfix);
    vminus_c(obsfix, obsfix);
    surface_point(near, obsfix, rad, sp);
    if (st && mode != 2)
        stellar(near, s, obsssb, r, rad, obsfix, sp);
    if (mode == 0)
        return;
    int iterations = converged ? 10 : 1;
    int moved = 0;
    for (int i = 0; i < iterations; i++)
    {
        double next = vdist_c(sp, obsfix) / C_KMS;
        observer_fixed(tc, fixref, et, s, next, obsssb, obsfix, trgepc, r);
        surface_point(near, obsfix, rad, sp);
        if (st && mode == 1)
            stellar(near, s, obsssb, r, rad, obsfix, sp);
        if (fabs(next - lt) > 1e-12)
            moved = i + 1;
        if (fabs(next - lt) <= 1e-17 * fabs(next))
            break;
        lt = next;
    }
    if (converged && mode == 1)
        HIST[moved]++;
    if (st && mode == 2)
        stellar(near, s, obsssb, r, rad, obsfix, sp);
}

/* The library's SubObserverPoint today: the observer read from the target, in its frame, with the correction. */
static void byhand_point(int near, const char *obs, const char *target, const char *fixref, const char *abc, double et,
                         const double rad[3], double sp[3])
{
    double st[6], lt;
    spkezr_c(obs, et, fixref, abc, target, st, &lt);
    surface_point(near, st, rad, sp);
}

static void measure_pair(const char *obs, const char *target, double step)
{
    char fixref[64];
    SpiceInt fcode;
    SpiceBoolean found;
    cnmfrm_c(target, sizeof fixref, &fcode, fixref, &found);
    double rad[3];
    radii(target, rad);
    printf("\n%s from %s (frame %s), %s to %s every %.0f s\n", obs, target, fixref, "ET0", "ET1", step);
    printf("%-7s %-9s | %-12s | %-12s %-12s | %-12s %-12s | %-12s | %-12s\n", "abcorr", "method", "BYHAND m",
           "CENTRE m", "dt s", "SURFACE m", "dt s", "SURF+S end m", "vs NONE m");
    for (int near = 1; near >= 0; near--)
    {
        const char *method = near ? "NEAR POINT/ELLIPSOID" : "INTERCEPT/ELLIPSOID";
        for (int a = 0; a < NABC; a++)
        {
            double mb = 0, mc = 0, ms = 0, dc = 0, ds = 0, mn = 0, me = 0;
            for (double et = ET0; et <= ET1 + 1e-6; et += step)
            {
                double spoint[3], trgepc, srfvec[3];
                subpnt_c(method, target, et, fixref, ABC[a], obs, spoint, &trgepc, srfvec);
                check();
                double p[3], t;
                byhand_point(near, obs, target, fixref, ABC[a], et, rad, p);
                mb = fmax(mb, dist(p, spoint));
                model_point(0, near, obs, target, fixref, ABC[a], et, rad, p, &t);
                mc = fmax(mc, dist(p, spoint));
                dc = fmax(dc, fabs(t - trgepc));
                model_point(1, near, obs, target, fixref, ABC[a], et, rad, p, &t);
                ms = fmax(ms, dist(p, spoint));
                ds = fmax(ds, fabs(t - trgepc));
                model_point(2, near, obs, target, fixref, ABC[a], et, rad, p, &t);
                me = fmax(me, dist(p, spoint));
                double s0[3], t0, v0[3];
                subpnt_c(method, target, et, fixref, "NONE", obs, s0, &t0, v0);
                mn = fmax(mn, dist(s0, spoint));
                check();
            }
            printf("%-7s %-9s | %-12.4e | %-12.4e %-12.4e | %-12.4e %-12.4e | %-12.4e | %-12.4e\n", ABC[a],
                   near ? "near" : "intercept", mb, mc, dc, ms, ds, me, mn);
        }
    }
}

/* Intercept against near point, and planetocentric latitude of the observer against geodetic latitude, on the pck00011
   Earth, for a few altitudes and latitudes. */
static void synthetic_separation(void)
{
    double rad[3];
    radii("EARTH", rad);
    double f = (rad[0] - rad[2]) / rad[0];
    printf("\nIntercept and near point on the pck00011 Earth (geodetic latitude of the observer, altitude)\n");
    printf("%-8s %-10s | %-14s %-14s (ground: the distance between the two points, observers above the surface)\n", "lat deg",
           "alt km", "lat-psi deg", "ground m");
    double lats[] = {0, 15, 30, 45, 60, 75, 89, 90};
    double alts[] = {0, 400, 700, 20200, 35786};
    for (size_t i = 0; i < sizeof lats / sizeof *lats; i++)
        for (size_t j = 0; j < sizeof alts / sizeof *alts; j++)
        {
            double obs[3];
            georec_c(0.3, lats[i] * rpd_c(), alts[j], rad[0], f, obs);
            double np[3], ip[3];
            surface_point(1, obs, rad, np);
            surface_point(0, obs, rad, ip);
            double r, lon, psi;
            reclat_c(obs, &r, &lon, &psi);
            if (alts[j] > 0)
                printf("%-8.2f %-10.1f | %-14.6e %-14.6e\n", lats[i], alts[j], lats[i] - psi * dpr_c(), dist(np, ip));
            else
                printf("%-8.2f %-10.1f | %-14.6e %-14s\n", lats[i], alts[j], lats[i] - psi * dpr_c(), "-");
        }
}

/* The near point of the pck00011 ellipsoid read on WGS84, against the WGS84 geodetic coordinates of the observer. */
static void datum(void)
{
    double rad[3];
    radii("EARTH", rad);
    const double aw = 6378.137, fw = 1.0 / 298.257223563;
    double fp = (rad[0] - rad[2]) / rad[0];
    printf("\nDatum: pck00011 shape (a %.4f km, 1/f %.6f) and WGS84 (a %.4f km, 1/f %.9f)\n", rad[0], 1 / fp, aw, 1 / fw);
    printf("%-8s %-10s | %-12s %-12s | %-12s %-12s | %-12s\n", "lat deg", "alt km", "dlat rad", "dlat m",
           "h_np m", "h_obs-|d| m", "near pts m");
    double maxdl = 0;
    double lats[] = {0, 1e-6, 15, 30, 45, 60, 75, 89, 90 - 1e-9, 90};
    double alts[] = {-5, 0, 0.5, 400, 700, 20200, 35786, 384400};
    for (size_t i = 0; i < sizeof lats / sizeof *lats; i++)
        for (size_t j = 0; j < sizeof alts / sizeof *alts; j++)
        {
            double obs[3];
            georec_c(1.1, lats[i] * rpd_c(), alts[j], aw, fw, obs);
            double np[3], npw[3], alt;
            nearpt_c(obs, rad[0], rad[1], rad[2], np, &alt);
            nearpt_c(obs, aw, aw, aw * (1 - fw), npw, &alt);
            double lon1, lat1, h1, lon2, lat2, h2;
            recgeo_c(np, aw, fw, &lon1, &lat1, &h1);
            recgeo_c(obs, aw, fw, &lon2, &lat2, &h2);
            double dl = fabs(lat1 - lat2);
            maxdl = fmax(maxdl, dl);
            printf("%-8.3g %-10.1f | %-12.4e %-12.4e | %-12.4e %-12.4e | %-12.4e\n", lats[i], alts[j], dl,
                   dl * aw * 1000.0, h1 * 1000.0, (h2 - vdist_c(obs, np)) * 1000.0, dist(np, npw));
        }
    printf("largest |dlat| %.4e rad\n", maxdl);
}

int main(int argc, char **argv)
{
    if (argc < 2)
    {
        fprintf(stderr, "usage: %s <Data directory of the tests>\n", argv[0]);
        return 2;
    }
    snprintf(DATA, sizeof DATA, "%s", argv[1]);
    erract_c("SET", 0, "RETURN");
    errprt_c("SET", 0, "NONE");
    const char *kernels[] = {"SolarSystem/latest_leapseconds.tls", "SolarSystem/de440s.bsp", "SolarSystem/pck00011.tpc",
                             "SolarSystem/gm_de440.tpc", "SolarSystem/earth_latest_high_prec.bpc",
                             "SolarSystem/earth_assoc_itrf93.tf", "SolarSystem/moon_080317.tf",
                             "SolarSystem/moon_assoc_me.tf", "SolarSystem/moon_pa_de421_1900-2050.bpc",
                             "SolarSystem/earthstns_itrf93_201023.bsp", "SolarSystem/earth_topo_201023.tf",
                             "LRO/lro-reconstructed-2023349_2024075_v01_little_endian.bsp"};
    for (size_t i = 0; i < sizeof kernels / sizeof *kernels; i++)
        load(kernels[i]);
    check();
    str2et_c("2024-01-10 00:00:00 TDB", &ET0);
    ET1 = ET0 + 86400.0;
    const char *spk = "subpoint_orbits.bsp";
    write_spk(spk);
    furnsh_c(spk);
    check();
    printf("CSPICE subpnt_c against the models, 2024-01-10 TDB, one day\n");
    for (size_t k = 0; k < NORB; k++)
    {
        char name[16];
        snprintf(name, sizeof name, "%d", ORBITS[k].id);
        printf("\n== %s", ORBITS[k].name);
        measure_pair(name, "EARTH", 60.0);
    }
    printf("\n== LRO");
    measure_pair("LRO", "MOON", 60.0);
    printf("\n== DSS-13 (site, kernels) on the Moon");
    measure_pair("DSS-13", "MOON", 600.0);
    printf("\n== DSS-13 (site, kernels) on the Earth");
    measure_pair("DSS-13", "EARTH", 3600.0);
    printf("\nCN and XCN: number of light-time updates that moved the light time by more than 1e-12 s (cases)\n");
    for (int i = 0; i < 11; i++)
        if (HIST[i])
            printf("  %d: %ld\n", i, HIST[i]);
    synthetic_separation();
    datum();
    unload_c(spk);
    remove(spk);
    return 0;
}
