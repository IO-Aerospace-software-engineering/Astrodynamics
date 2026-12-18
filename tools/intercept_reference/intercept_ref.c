/*
 * Surface intercept reference (#999, design phase).
 *
 * Calls CSPICE N0067's sincpt_c (method ELLIPSOID) and ilumin_c on the kernels of the tests and compares them with an
 * independent C re-implementation of the light-time path of a surface intercept, written from the SPICE documentation
 * and from the managed occultation helper of #828 (OccultationEvaluator.AtSurfaceLightTime), so that the design of the
 * managed intercept states, measured, which reads it makes:
 *
 *   - the ray (given in J2000), unaberrated for "+S": by default the exact inverse of stelab_c (stlabx_c on
 *     transmission) for the observer's SSB velocity, found by fixed-point iteration; a second argument 0 or 1 selects the
 *     rejected candidates (stlabx_c on reception, stelab_c on transmission; stelab_c with -v);
 *   - the first estimate: spkezp_c's position of the target centre (without stellar aberration), which spkltc reads at
 *     its previous light-time iterate, with the orientation at the light time it returns (R8: reading the position at
 *     the returned light time instead left up to 0.96 m near the limb with LT and XLT, the "unexplained" gap of the
 *     design); without correction, spkezp_c's geometric position;
 *   - the target at the light time of its centre, then at the light time of the
 *     point where the ray meets its ellipsoid read there (surfpt_c), once for LT and XLT, iterated for CN and XCN until
 *     the light time changes by no more than 1e-17 of itself (ten iterations at most); where the ray misses, the light
 *     time of a point of the ray near the ellipsoid (three candidates below);
 *   - the body-fixed frame read at the target epoch (its centre is the target).
 *
 * It prints, per case, sincpt_c's point and target epoch, the re-implementation's differences from them for each
 * candidate rule, and the size of each correction on the ground: NONE against LT, LT against CN, the centre's light
 * time against the surface point's, "+S", and the occultation helper's CN rule (the point of the ray nearest the centre
 * in the unit-sphere space, converging to the limb) against sincpt's (the intercept). Then ilumin_c against the angles
 * of the normal of surfnm_c with three candidate readings of the Sun, the geodetic coordinates of the intercept on the
 * body's ellipsoid and on WGS84 (#995), the boundary vectors of the FOVLEO instruments (getfov_c) intercepted in their
 * own frame, and the cost of a sincpt_c call.
 *
 * Build and run from the repository root (Linux):
 *   gcc -O2 -I external-lib/includeLinux tools/intercept_reference/intercept_ref.c external-lib/cspice.a -lm -o intercept_ref
 *   ./intercept_ref IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data
 */

#include <math.h>
#include <stdio.h>
#include <string.h>
#include <time.h>
#include "SpiceUsr.h"

#define C_LIGHT 299792.458 /* km/s, clight_c */

static const char *CORRECTIONS[] = {"NONE", "LT", "LT+S", "CN", "CN+S", "XLT", "XLT+S", "XCN", "XCN+S"};
#define NCORR 9

typedef struct {
    int uselt, converged, stellar, xmit;
} Correction;

static Correction parse(const char *abcorr) {
    Correction c = {0, 0, 0, 0};
    if (strcmp(abcorr, "NONE") == 0) return c;
    c.uselt = 1;
    c.xmit = abcorr[0] == 'X';
    c.converged = strstr(abcorr, "CN") != NULL;
    c.stellar = strstr(abcorr, "+S") != NULL;
    return c;
}

/* Rules for the light time of a ray that misses the ellipsoid it is tested against */
enum { MISS_RAY_NEAR_ELLIPSOID = 0, MISS_ELLIPSOID_NEAR_POINT = 1, MISS_UNIT_SPHERE_CLOSEST = 2 };
/* Rules of the converged iterations: sincpt's intercept, or the occultation helper's closest approach (#828) */
enum { CN_INTERCEPT = 0, CN_CLOSEST_APPROACH = 1 };

typedef struct {
    int found;
    double spoint[3];  /* body-fixed, km */
    double trgepc;
    double srfvec[3];  /* observer to point, body-fixed at trgepc, km */
    double lt;         /* light time used for the final read, s */
    double readEpoch;  /* epoch of the final read */
    int reads;         /* reads of the target */
} Intercept;

static double radii[3];
static int stellarRule = 2; /* 0 stlabx on reception, stelab on transmission; 1 stelab with -v; 2 exact inverse of stelab */

static void unaberrate(const double dvec[3], const double v[3], int xmit, double ray[3]) {
    if (stellarRule == 0) {
        if (xmit) stelab_c(dvec, v, ray); else stlabx_c(dvec, v, ray);
    } else if (stellarRule == 1) {
        double mv[3];
        vminus_c(v, mv);
        if (xmit) stlabx_c(dvec, mv, ray); else stelab_c(dvec, mv, ray);
    } else {
        /* the direction whose aberration is dvec, by fixed-point iteration */
        double guess[3], app[3], u[3];
        vhat_c(dvec, u);
        vequ_c(u, guess);
        for (int i = 0; i < 20; i++) {
            if (xmit) stlabx_c(guess, v, app); else stelab_c(guess, v, app);
            vhat_c(app, app);
            double corr[3];
            vsub_c(u, app, corr);
            vadd_c(guess, corr, guess);
            vhat_c(guess, guess);
        }
        vequ_c(guess, ray);
    }
}

/* One read of the target at a light time: the vertex and ray in the body-fixed frame at the target epoch */
static void read_target(int trg, const char *fixref, double et, double sign, double lt, const double stobs[6],
                        const double ray[3], double vertex[3], double dir[3], double *epoch) {
    double ssbtrg[6], rel[3], rot[3][3];
    *epoch = et + sign * lt;
    spkssb_c(trg, *epoch, "J2000", ssbtrg);
    vsub_c(ssbtrg, stobs, rel); /* centre from the observer */
    pxform_c("J2000", fixref, *epoch, rot);
    mxv_c(rot, rel, vertex);
    vminus_c(vertex, vertex);
    mxv_c(rot, ray, dir);
}

/* The distance from the vertex used for the light time: the intercept, or on a miss the rule asked */
static double surface_distance(const double vertex[3], const double dir[3], int missRule, int closest, int *found,
                               double spoint[3]) {
    surfpt_c(vertex, dir, radii[0], radii[1], radii[2], spoint, found);
    if (*found && !closest) return vdist_c(spoint, vertex);
    double u[3];
    vhat_c(dir, u);
    if (closest || missRule == MISS_UNIT_SPHERE_CLOSEST) {
        /* the point of the ray nearest the centre in the space where the ellipsoid is the unit sphere */
        double v[3] = {vertex[0] / radii[0], vertex[1] / radii[1], vertex[2] / radii[2]};
        double w[3] = {u[0] / radii[0], u[1] / radii[1], u[2] / radii[2]};
        double t = -vdot_c(v, w) / vdot_c(w, w);
        return t > 0.0 ? t : 0.0;
    }
    double pnear[3], dist, pnt[3], d2;
    npedln_c(radii[0], radii[1], radii[2], vertex, u, pnear, &dist);
    if (missRule == MISS_ELLIPSOID_NEAR_POINT) return vdist_c(pnear, vertex);
    nplnpt_c(vertex, u, pnear, pnt, &d2);
    return vdist_c(pnt, vertex);
}

static Intercept my_sincpt(const char *abcorr, int trg, const char *fixref, double et, int obs, const double dvec[3],
                           int missRule, int extraStepOnMiss, int cnRule) {
    Intercept r;
    memset(&r, 0, sizeof r);
    Correction c = parse(abcorr);
    double stobs[6], ray[3], vertex[3], dir[3], epoch;
    spkssb_c(obs, et, "J2000", stobs);
    double sign = c.xmit ? 1.0 : -1.0;
    vequ_c(dvec, ray);
    if (c.stellar) {
        /* the ray given is the apparent direction: the actual direction removes the observer's stellar aberration */
        unaberrate(dvec, stobs + 3, c.xmit, ray);
    }
    double lt = 0.0;
    if (c.uselt) {
        double ptarg[3];
        char loc[8];
        strcpy(loc, c.xmit ? (c.converged ? "XCN" : "XLT") : (c.converged ? "CN" : "LT"));
        spkezp_c(trg, et, "J2000", loc, obs, ptarg, &lt);
        r.reads++;
        int found;
        /* R8, the first estimate: spkezp's position, read at its previous light-time iterate, with the orientation at
           the light time it returns, the distance of that position (spkltc's), as ApparentPositionReader.Position */
        {
            double rot[3][3];
            epoch = et + sign * lt;
            pxform_c("J2000", fixref, epoch, rot);
            mxv_c(rot, ptarg, vertex);
            vminus_c(vertex, vertex);
            mxv_c(rot, ray, dir);
        }
        double d = surface_distance(vertex, dir, missRule, 0, &found, r.spoint);
        if (!found && extraStepOnMiss) {
            lt = d / C_LIGHT;
            read_target(trg, fixref, et, sign, lt, stobs, ray, vertex, dir, &epoch);
            r.reads++;
            d = surface_distance(vertex, dir, missRule, 0, &found, r.spoint);
            if (!found) {
                lt = d / C_LIGHT;
                goto final;
            }
        }
        lt = d / C_LIGHT;
        if (c.converged) {
            for (int i = 0; i < 10; i++) {
                read_target(trg, fixref, et, sign, lt, stobs, ray, vertex, dir, &epoch);
                r.reads++;
                double next = surface_distance(vertex, dir, missRule, cnRule == CN_CLOSEST_APPROACH, &found, r.spoint) / C_LIGHT;
                if (fabs(next - lt) <= 1e-17 * fabs(next)) break;
                lt = next;
            }
        }
    }
final:
    if (!c.uselt) {
        /* without correction, spkezp's geometric position, as sincpt reads it (the order of its sums) */
        double ptarg[3], lt0, rot[3][3];
        spkezp_c(trg, et, "J2000", "NONE", obs, ptarg, &lt0);
        pxform_c("J2000", fixref, et, rot);
        mxv_c(rot, ptarg, vertex);
        vminus_c(vertex, vertex);
        mxv_c(rot, ray, dir);
        epoch = et;
        r.reads++;
    } else
        read_target(trg, fixref, et, sign, lt, stobs, ray, vertex, dir, &epoch);
    r.reads++;
    surfpt_c(vertex, dir, radii[0], radii[1], radii[2], r.spoint, &r.found);
    vsub_c(r.spoint, vertex, r.srfvec);
    r.lt = lt;
    r.readEpoch = epoch;
    /* sincpt's target epoch: the epoch at the light time of the distance to the final point, not of the final read */
    r.trgepc = (c.uselt && r.found) ? et + (c.xmit ? 1.0 : -1.0) * vnorm_c(r.srfvec) / C_LIGHT : epoch;
    return r;
}

/* The target read at the light time of its centre only: the naive correction a user applies */
static Intercept centre_light_time(const char *abcorr, int trg, const char *fixref, double et, int obs, const double dvec[3]) {
    Intercept r;
    memset(&r, 0, sizeof r);
    Correction c = parse(abcorr);
    double stobs[6], vertex[3], dir[3], epoch, lt = 0.0, ptarg[3], ray[3];
    spkssb_c(obs, et, "J2000", stobs);
    vequ_c(dvec, ray);
    if (c.stellar) unaberrate(dvec, stobs + 3, c.xmit, ray);
    if (c.uselt) {
        char loc[8];
        strcpy(loc, c.xmit ? (c.converged ? "XCN" : "XLT") : (c.converged ? "CN" : "LT"));
        spkezp_c(trg, et, "J2000", loc, obs, ptarg, &lt);
    }
    read_target(trg, fixref, et, c.xmit ? 1.0 : -1.0, lt, stobs, ray, vertex, dir, &epoch);
    surfpt_c(vertex, dir, radii[0], radii[1], radii[2], r.spoint, &r.found);
    r.trgepc = epoch;
    return r;
}

static double km2m(double km) { return km * 1000.0; }

/* The direction from the observer to the target centre turned by angle about the axis normal to it and to J2000 Z */
static void direction(int trg, double et, int obs, double angle, double out[3]) {
    double p[3], lt, axis[3], z[3] = {0, 0, 1};
    spkezp_c(trg, et, "J2000", "NONE", obs, p, &lt);
    vcrss_c(p, z, axis);
    if (vnorm_c(axis) == 0.0) axis[0] = 1.0;
    vrotv_c(p, axis, angle, out);
    vhat_c(out, out);
}

/* The geometric limb angle in that plane, by bisection on surfpt_c at the epoch */
static double limb_angle(int trg, const char *trgName, const char *fixref, double et, int obs, const char *obsName) {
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

typedef struct {
    const char *name;
    int obs, trg;
    const char *obsName, *trgName, *fixref;
    double et;
} Scene;

static double worstPoint[3][2], worstEpoch[3][2]; /* [missRule][extraStep] */
static double worstFound[3][2];
static double worstReadEpoch; /* the alternative of R5: the epoch of the final read as target epoch */

static void run_case(const Scene *s, const char *label, const double dvec[3]) {
    printf("  %-22s", label);
    printf("\n");
    for (int k = 0; k < NCORR; k++) {
        const char *ab = CORRECTIONS[k];
        double spoint[3], trgepc, srfvec[3];
        SpiceBoolean found;
        sincpt_c("ELLIPSOID", s->trgName, s->et, s->fixref, ab, s->obsName, "J2000", dvec, spoint, &trgepc, srfvec, &found);
        printf("    %-6s found %d", ab, found);
        if (found) printf("  et-trgepc %.12e s", s->et - trgepc);
        for (int m = 0; m < 3; m++)
            for (int x = 0; x < 2; x++) {
                Intercept mine = my_sincpt(ab, s->trg, s->fixref, s->et, s->obs, dvec, m, x, CN_INTERCEPT);
                if (mine.found != found) worstFound[m][x] += 1;
                if (found && mine.found) {
                    double dp = km2m(vdist_c(mine.spoint, spoint)), de = fabs(mine.trgepc - trgepc);
                    if (dp > worstPoint[m][x]) worstPoint[m][x] = dp;
                    if (de > worstEpoch[m][x]) worstEpoch[m][x] = de;
                }
            }
        if (found) {
            Intercept mine = my_sincpt(ab, s->trg, s->fixref, s->et, s->obs, dvec, MISS_RAY_NEAR_ELLIPSOID, 1, CN_INTERCEPT);
            if (fabs(mine.readEpoch - trgepc) > worstReadEpoch) worstReadEpoch = fabs(mine.readEpoch - trgepc);
            printf("  reads %d  re-impl %.3e m %.3e s", mine.reads, mine.found ? km2m(vdist_c(mine.spoint, spoint)) : -1.0, mine.trgepc - trgepc);
            Intercept naive = centre_light_time(ab, s->trg, s->fixref, s->et, s->obs, dvec);
            if (naive.found) printf("  centre-LT %.3e m", km2m(vdist_c(naive.spoint, spoint)));
            else printf("  centre-LT miss");
            if (parse(ab).converged) {
                Intercept occ = my_sincpt(ab, s->trg, s->fixref, s->et, s->obs, dvec, MISS_RAY_NEAR_ELLIPSOID, 1, CN_CLOSEST_APPROACH);
                if (occ.found) printf("  occultation-CN %.3e m", km2m(vdist_c(occ.spoint, spoint)));
                else printf("  occultation-CN miss");
            }
            /* NONE, LT and LT+S intercepts of the same ray, for the size of the corrections */
            double sp0[3], tr0, sv0[3];
            SpiceBoolean f0;
            const char *ref = strcmp(ab, "NONE") == 0 ? NULL : strstr(ab, "+S") ? (ab[0] == 'X' ? (strstr(ab, "CN") ? "XCN" : "XLT") : (strstr(ab, "CN") ? "CN" : "LT")) : (strstr(ab, "CN") ? (ab[0] == 'X' ? "XLT" : "LT") : "NONE");
            if (ref) {
                sincpt_c("ELLIPSOID", s->trgName, s->et, s->fixref, ref, s->obsName, "J2000", dvec, sp0, &tr0, sv0, &f0);
                if (f0) printf("  vs %s %.3e m", ref, km2m(vdist_c(sp0, spoint)));
            }
        }
        printf("\n");
    }
}

/* ilumin_c against the normal of surfnm_c and three readings of the Sun */
static double worstIlum[3];
static double worstOwnObs[3], worstSincptObs;

/* The observer-to-point vector of a point fixed on the body, light time to it updated `updates` times from the
   geometric distance (1: one update as spkezr's LT, 10 to convergence as CN); body-fixed at the target epoch */
static void fixed_point_vector(int trg, const char *fixref, double et, int obs, const double point[3], int xmit, int updates,
                               double out[3], double *trgepc) {
    double stobs[6], lt = 0.0, sign = xmit ? 1.0 : -1.0;
    spkssb_c(obs, et, "J2000", stobs);
    for (int i = 0; i <= updates; i++) {
        double epoch = et + sign * lt, ssbtrg[6], rot[3][3], pj[3], rel[3];
        spkssb_c(trg, epoch, "J2000", ssbtrg);
        pxform_c(fixref, "J2000", epoch, rot);
        mxv_c(rot, point, pj);
        vadd_c(ssbtrg, pj, rel);
        vsub_c(rel, stobs, rel);
        double next = vnorm_c(rel) / C_LIGHT;
        if (i == updates || (updates > 1 && fabs(next - lt) <= 1e-17 * next)) {
            double back[3][3];
            xpose_c(rot, back);
            mxv_c(back, rel, out);
            *trgepc = epoch;
            return;
        }
        lt = next;
    }
}
static void run_ilumin(const Scene *s, const double dvec[3]) {
    for (int k = 0; k < NCORR; k++) {
        const char *ab = CORRECTIONS[k];
        double spoint[3], trgepc, srfvec[3], phase, inc, em, trg2, srf2[3];
        SpiceBoolean found;
        sincpt_c("ELLIPSOID", s->trgName, s->et, s->fixref, ab, s->obsName, "J2000", dvec, spoint, &trgepc, srfvec, &found);
        if (!found) continue;
        ilumin_c("ELLIPSOID", s->trgName, s->et, s->fixref, ab, s->obsName, spoint, &trg2, srf2, &phase, &inc, &em);
        double normal[3], toObs[3], sun[3][3], lt;
        surfnm_c(radii[0], radii[1], radii[2], spoint, normal);
        vminus_c(srf2, toObs);
        /* (0) the Sun from the target centre at trgepc with the correction, minus the point */
        double p[3];
        spkpos_c("SUN", trg2, s->fixref, ab, s->trgName, p, &lt);
        vsub_c(p, spoint, sun[0]);
        /* (1) the Sun geometric from the centre at trgepc */
        spkpos_c("SUN", trg2, s->fixref, "NONE", s->trgName, p, &lt);
        vsub_c(p, spoint, sun[1]);
        /* (2) the Sun from the surface point (spkcpo_c), at trgepc */
        double st[6];
        if (strcmp(ab, "NONE") == 0) {
            spkcpo_c("SUN", trg2, s->fixref, "OBSERVER", "NONE", spoint, s->trgName, s->fixref, st, &lt);
        } else {
            char loc[8];
            strcpy(loc, ab[0] == 'X' ? "XLT" : "LT");
            if (strstr(ab, "CN")) strcpy(loc, ab[0] == 'X' ? "XCN" : "CN");
            if (strstr(ab, "+S")) strcat(loc, "+S");
            spkcpo_c("SUN", trg2, s->fixref, "OBSERVER", loc, spoint, s->trgName, s->fixref, st, &lt);
        }
        vequ_c(st, sun[2]);
        double dsrf = km2m(vdist_c(srf2, srfvec));
        /* the observer side re-implemented: the light time to the fixed point, 1 or 2 updates for LT, converged for CN */
        if (strcmp(ab, "NONE") != 0) {
            Correction cc = parse(ab);
            for (int u = 0; u < 3; u++) {
                int updates = cc.converged ? 10 : u + 1;
                double own[3], ep;
                fixed_point_vector(s->trg, s->fixref, s->et, s->obs, spoint, cc.xmit, updates, own, &ep);
                if (cc.stellar) {
                    /* stellar aberration of the observer's SSB velocity, in J2000, on the observer-to-point vector */
                    double st[6], rot[3][3], j[3], ap[3], back[3][3];
                    spkssb_c(s->obs, s->et, "J2000", st);
                    pxform_c(s->fixref, "J2000", ep, rot);
                    mxv_c(rot, own, j);
                    if (cc.xmit) stlabx_c(j, st + 3, ap); else stelab_c(j, st + 3, ap);
                    xpose_c(rot, back);
                    mxv_c(back, ap, own);
                }
                vminus_c(own, own);
                double e = fabs(vsep_c(normal, own) - vsep_c(normal, toObs));
                if (e > worstOwnObs[u]) worstOwnObs[u] = e;
            }
            /* the angles with sincpt_c's observer vector instead of ilumin's: open point 2 */
            double so[3];
            vminus_c(srfvec, so);
            double e1 = fabs(vsep_c(normal, so) - em), e2 = fabs(vsep_c(so, sun[2]) - phase);
            if (e1 > worstSincptObs) worstSincptObs = e1;
            if (e2 > worstSincptObs) worstSincptObs = e2;
        }
        printf("    %-6s ilumin srfvec vs sincpt %.3e m, trgepc %.3e s;", ab, dsrf, trg2 - trgepc);
        for (int v = 0; v < 3; v++) {
            double di = fabs(vsep_c(normal, sun[v]) - inc), dp = fabs(vsep_c(toObs, sun[v]) - phase);
            double d = di > dp ? di : dp;
            if (d > worstIlum[v]) worstIlum[v] = d;
            printf(" sun%d %.1e", v, d);
        }
        printf(" emission %.1e rad\n", fabs(vsep_c(normal, toObs) - em));
    }
}

int main(int argc, char **argv) {
    if (argc != 2 && argc != 3) {
        fprintf(stderr, "usage: %s <IO.Astrodynamics.Tests/Data> [stellar rule 0|1|2]\n", argv[0]);
        return 1;
    }
    if (argc == 3) stellarRule = argv[2][0] - '0';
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
    erract_c("SET", 0, "RETURN");

    char moonFrame[40];
    SpiceInt frcode;
    SpiceBoolean ok;
    cnmfrm_c("MOON", sizeof moonFrame, &frcode, moonFrame, &ok);
    double et0;
    str2et_c("2024-01-15 12:00:00 TDB", &et0);
    double etGeo;
    str2et_c("2026-03-01 06:00:00 TDB", &etGeo);
    double etMoonSite;
    str2et_c("2024-01-20 03:00:00 TDB", &etMoonSite);

    Scene scenes[] = {
        {"FOVLEO over the Earth (ITRF93)", -470101, 399, "FOVLEO", "EARTH", "ITRF93", 828273600.0 + 1234.5},
        {"FOVLEO over the Earth (IAU_EARTH)", -470101, 399, "FOVLEO", "EARTH", "IAU_EARTH", 828273600.0 + 4321.0},
        {"GEO over the Earth (ITRF93)", -470002, 399, "-470002", "EARTH", "ITRF93", etGeo},
        {"LRO over the Moon", -85, 301, "LRO", "MOON", moonFrame, et0},
        {"DSS-13 to the Moon (site)", 399013, 301, "DSS-13", "MOON", moonFrame, etMoonSite},
    };
    int nScenes = sizeof scenes / sizeof scenes[0];

    printf("# sincpt_c (ELLIPSOID) against the re-implementation, per scene and ray\n");
    for (int i = 0; i < nScenes; i++) {
        Scene *s = &scenes[i];
        SpiceInt n;
        bodvcd_c(s->trg, "RADII", 3, &n, radii);
        double limb = limb_angle(s->trg, s->trgName, s->fixref, s->et, s->obs, s->obsName);
        printf("\n## %s, et %.3f, limb at %.9f rad from the centre direction\n", s->name, s->et, limb);
        struct { const char *label; double angle; } rays[] = {
            {"nadir", 0.0}, {"off-nadir 40% of limb", 0.4 * limb}, {"off-nadir 90% of limb", 0.9 * limb},
            {"1e-4 rad inside limb", limb - 1e-4}, {"1e-6 rad inside limb", limb - 1e-6},
            {"1e-6 rad outside limb", limb + 1e-6}, {"1e-3 rad outside (miss)", limb + 1e-3},
        };
        for (unsigned j = 0; j < sizeof rays / sizeof rays[0]; j++) {
            double d[3];
            direction(s->trg, s->et, s->obs, rays[j].angle, d);
            run_case(s, rays[j].label, d);
        }
        if (failed_c()) {
            char msg[1841];
            getmsg_c("LONG", sizeof msg, msg);
            printf("SPICE error: %s\n", msg);
            reset_c();
        }
    }

    printf("\n# Worst differences from sincpt_c over every found case (point m, target epoch s, found mismatches)\n");
    const char *missNames[] = {"ray point nearest the ellipsoid", "ellipsoid point nearest the ray", "unit-sphere closest approach"};
    for (int m = 0; m < 3; m++)
        for (int x = 0; x < 2; x++)
            printf("  miss rule %-32s extra step on a miss %d: point %.3e m, epoch %.3e s, found mismatches %.0f\n",
                   missNames[m], x, worstPoint[m][x], worstEpoch[m][x], worstFound[m][x]);

    printf("  the epoch of the final read as target epoch instead (rule R5's alternative): %.3e s\n", worstReadEpoch);

    printf("\n# ilumin_c at sincpt_c's point: |angle - ilumin| (rad) for the Sun read (0) from the centre with the correction,"
           " (1) from the centre geometric, (2) from the surface point with the correction\n");
    for (int i = 0; i < nScenes; i++) {
        Scene *s = &scenes[i];
        SpiceInt n;
        bodvcd_c(s->trg, "RADII", 3, &n, radii);
        double limb = limb_angle(s->trg, s->trgName, s->fixref, s->et, s->obs, s->obsName);
        printf("## %s\n", s->name);
        double angles[] = {0.0, 0.9 * limb};
        for (int j = 0; j < 2; j++) {
            double d[3];
            direction(s->trg, s->et, s->obs, angles[j], d);
            run_ilumin(s, d);
        }
        if (failed_c()) { char msg[1841]; getmsg_c("LONG", sizeof msg, msg); printf("SPICE error: %s\n", msg); reset_c(); }
    }
    printf("  worst: sun0 %.3e, sun1 %.3e, sun2 %.3e rad\n", worstIlum[0], worstIlum[1], worstIlum[2]);
    printf("  emission with the observer vector re-implemented (light time to the fixed point; LT: 1 update, 2 updates, 3"
           " updates; CN converged in all three): %.3e, %.3e, %.3e rad\n", worstOwnObs[0], worstOwnObs[1], worstOwnObs[2]);
    printf("  emission and phase with sincpt_c's observer vector instead of ilumin_c's: %.3e rad\n", worstSincptObs);

    printf("\n# Geodetic coordinates of an Earth intercept on the PCK ellipsoid and on WGS84 (#995)\n");
    {
        SpiceInt n;
        bodvcd_c(399, "RADII", 3, &n, radii);
        double fpck = (radii[0] - radii[2]) / radii[0];
        double fw = 1.0 / 298.257223563;
        for (int j = 0; j < 4; j++) {
            Scene *s = &scenes[0];
            double limb = limb_angle(s->trg, s->trgName, s->fixref, s->et, s->obs, s->obsName);
            double d[3], sp[3], tr, sv[3];
            SpiceBoolean found;
            direction(s->trg, s->et + 600.0 * j, s->obs, 0.5 * limb * j / 3.0, d);
            sincpt_c("ELLIPSOID", "EARTH", s->et + 600.0 * j, "ITRF93", "CN+S", "FOVLEO", "J2000", d, sp, &tr, sv, &found);
            double lon1, lat1, alt1, lon2, lat2, alt2;
            recgeo_c(sp, radii[0], fpck, &lon1, &lat1, &alt1);
            recgeo_c(sp, 6378.137, fw, &lon2, &lat2, &alt2);
            printf("  lat %+.6f deg: altitude on PCK %.3e m, on WGS84 %.4f m, latitude difference %.3e rad\n",
                   lat1 * dpr_c(), km2m(alt1), km2m(alt2), lat2 - lat1);
        }
    }

    printf("\n# FOVLEO instruments: boresight and boundary vectors intercepted in the instrument frame (sincpt_c) and"
           " rotated to J2000 at the epoch (re-implementation)\n");
    {
        SpiceInt n;
        bodvcd_c(399, "RADII", 3, &n, radii);
        double worst = 0.0;
        int ids[] = {-470101001, -470101002, -470101005, -470101006, -470101007};
        for (unsigned k = 0; k < sizeof ids / sizeof ids[0]; k++) {
            char shape[32], frame[64];
            double bs[3], bounds[10][3];
            SpiceInt nb;
            getfov_c(ids[k], 10, sizeof shape, sizeof frame, shape, frame, bs, &nb, bounds);
            printf("  %d %s %s: %d boundary vectors\n", ids[k], shape, frame, nb);
            for (int t = 0; t < 12; t++) {
                double et = 828273600.0 + 900.0 * t;
                for (int v = -1; v < nb; v++) {
                    double *vec = v < 0 ? bs : bounds[v];
                    double sp[3], tr, sv[3], rot[3][3], j2[3];
                    SpiceBoolean found;
                    sincpt_c("ELLIPSOID", "EARTH", et, "ITRF93", "CN+S", "FOVLEO", frame, vec, sp, &tr, sv, &found);
                    pxform_c(frame, "J2000", et, rot);
                    mxv_c(rot, vec, j2);
                    Intercept mine = my_sincpt("CN+S", 399, "ITRF93", et, -470101, j2, MISS_RAY_NEAR_ELLIPSOID, 1, CN_INTERCEPT);
                    if (found != mine.found) printf("    found mismatch at %d %d\n", t, v);
                    else if (found && km2m(vdist_c(sp, mine.spoint)) > worst) worst = km2m(vdist_c(sp, mine.spoint));
                }
            }
        }
        printf("  worst point difference %.3e m\n", worst);
    }

    printf("\n# Cost of one sincpt_c call (CN+S, FOVLEO nadir), and of LT, NONE\n");
    {
        Scene *s = &scenes[0];
        double d[3];
        direction(s->trg, s->et, s->obs, 0.1, d);
        const char *abs[] = {"NONE", "LT", "CN+S"};
        for (int a = 0; a < 3; a++) {
            double sp[3], tr, sv[3];
            SpiceBoolean found;
            int N = 20000;
            clock_t t0 = clock();
            for (int i = 0; i < N; i++)
                sincpt_c("ELLIPSOID", "EARTH", s->et + 0.25 * i, "ITRF93", abs[a], "FOVLEO", "J2000", d, sp, &tr, sv, &found);
            double us = 1e6 * (double)(clock() - t0) / CLOCKS_PER_SEC / N;
            printf("  %-5s %.2f us per call\n", abs[a], us);
        }
    }
    if (failed_c()) {
        char msg[1841];
        getmsg_c("LONG", sizeof msg, msg);
        printf("SPICE error: %s\n", msg);
        return 1;
    }
    return 0;
}
