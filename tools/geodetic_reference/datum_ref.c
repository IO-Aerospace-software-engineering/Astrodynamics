/*
 * Reference measurements of the geodetic datum of the Earth (#995): the shape ellipsoid of pck00011.tpc
 * (BODY399_RADII) against the WGS84 and GRS80 reference ellipsoids, with CSPICE N0067 alone (georec_c, recgeo_c,
 * spkpos_c). Run from the repository root; see README.md. Prints six sections:
 *
 *   1. One geodetic triplet put on two ellipsoids: the distance between the two points, its vertical and horizontal
 *      parts, and the first-order closed form (∂P/∂a Δa + ∂P/∂f Δf), at latitudes 0 to 90 deg and altitudes 0, 400 km,
 *      35786 km; PCK against WGS84, GRS80 against WGS84.
 *   2. One point (fixed in the body-fixed frame) read on two ellipsoids: the change of its geodetic latitude (the
 *      normal) and of its altitude.
 *   3. The DSN stations of earth_topo_201023.tf: their published planetodetic coordinates (on the WGS84 spheroid of the
 *      kernel's comments) put back on WGS84 and on the PCK ellipsoid with georec_c, against the Cartesian coordinates the
 *      same comments give and against the station SPK earthstns_itrf93_201023.bsp at the topocentric epoch.
 *   4. The round trip that keeps the native layer unchanged: a geodetic point on WGS84, its body-fixed position, its
 *      geodetic coordinates on the PCK ellipsoid (recgeo_c), and georec_c of them on the PCK ellipsoid, against the
 *      position.
 *   5. The radii and flattenings themselves.
 */
#include <math.h>
#include <stdio.h>
#include <string.h>
#include "SpiceUsr.h"

static const double WGS84_A = 6378137.0, WGS84_INVF = 298.257223563;
static const double GRS80_A = 6378137.0, GRS80_INVF = 298.257222101;

static void georec(double lon, double lat, double alt, double a, double f, double out[3])
{
    georec_c(lon, lat, alt / 1000.0, a / 1000.0, f, out);
    for (int i = 0; i < 3; i++) out[i] *= 1000.0;
}

/* First order: dP = ∂P/∂a Δa + ∂P/∂f Δf, P = ((N+h) cosφ cosλ, (N+h) cosφ sinλ, (N(1−e²)+h) sinφ) */
static void firstOrder(double lon, double lat, double a, double f, double da, double df, double out[3])
{
    double e2 = f * (2.0 - f), s = sin(lat), c = cos(lat);
    double w = sqrt(1.0 - e2 * s * s), n = a / w;
    double dn_da = 1.0 / w;
    double de2_df = 2.0 - 2.0 * f;
    double dn_de2 = a * s * s / (2.0 * w * w * w);
    double dn = dn_da * da + dn_de2 * de2_df * df;
    double dz = dn * (1.0 - e2) - n * de2_df * df;
    out[0] = dn * c * cos(lon);
    out[1] = dn * c * sin(lon);
    out[2] = dz * s;
}

static void normalAt(double lon, double lat, double up[3])
{
    up[0] = cos(lat) * cos(lon);
    up[1] = cos(lat) * sin(lon);
    up[2] = sin(lat);
}

int main(void)
{
    const char *data = "IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolarSystem/";
    const char *kernels[] = {"latest_leapseconds.tls", "pck00011.tpc", "earth_fixed.tf", "earth_assoc_itrf93.tf",
                             "earth_latest_high_prec.bpc", "earth_topo_201023.tf", "earthstns_itrf93_201023.bsp"};
    char path[512];
    for (size_t i = 0; i < sizeof(kernels) / sizeof(kernels[0]); i++)
    {
        snprintf(path, sizeof(path), "%s%s", data, kernels[i]);
        furnsh_c(path);
    }

    SpiceInt n;
    SpiceDouble radii[3];
    bodvrd_c("EARTH", "RADII", 3, &n, radii);
    double pckA = radii[0] * 1000.0, pckC = radii[2] * 1000.0, pckF = (pckA - pckC) / pckA;
    double wgsF = 1.0 / WGS84_INVF, grsF = 1.0 / GRS80_INVF;

    printf("# 5. Ellipsoids\n");
    printf("PCK   a %.17g m c %.17g m f %.17g 1/f %.17g\n", pckA, pckC, pckF, 1.0 / pckF);
    printf("WGS84 a %.17g m c %.17g m f %.17g 1/f %.17g\n", WGS84_A, WGS84_A * (1 - wgsF), wgsF, WGS84_INVF);
    printf("GRS80 a %.17g m c %.17g m f %.17g 1/f %.17g\n", GRS80_A, GRS80_A * (1 - grsF), grsF, GRS80_INVF);
    printf("c(GRS80) - c(WGS84) %.6e m\n\n", GRS80_A * (1 - grsF) - WGS84_A * (1 - wgsF));

    const double lats[] = {0, 15, 30, 45, 60, 75, 89.999, 90};
    const double alts[] = {0.0, 400e3, 35786e3};
    struct { const char *name; double a, f; } pairs[2] = {{"PCK", pckA, pckF}, {"GRS80", GRS80_A, grsF}};

    printf("# 1. One triplet on two ellipsoids (lon 0.3 rad): |P(other) - P(WGS84)|, vertical, horizontal, first order\n");
    for (int k = 0; k < 2; k++)
    {
        double worstFirstOrder = 0.0;
        for (size_t j = 0; j < 3; j++)
        {
            for (size_t i = 0; i < sizeof(lats) / sizeof(lats[0]); i++)
            {
                double lon = 0.3, lat = lats[i] * rpd_c(), alt = alts[j];
                double pw[3], po[3], d[3], fo[3], up[3];
                georec(lon, lat, alt, WGS84_A, wgsF, pw);
                georec(lon, lat, alt, pairs[k].a, pairs[k].f, po);
                vsub_c(po, pw, d);
                normalAt(lon, lat, up);
                double vertical = vdot_c(d, up);
                double horizontal = sqrt(fmax(0.0, vdot_c(d, d) - vertical * vertical));
                firstOrder(lon, lat, WGS84_A, wgsF, pairs[k].a - WGS84_A, pairs[k].f - wgsF, fo);
                double r[3];
                vsub_c(d, fo, r);
                worstFirstOrder = fmax(worstFirstOrder, vnorm_c(r));
                printf("%-5s lat %7.3f h %9.0f m: dist %.6e m vertical %+.6e m horizontal %.3e m first-order residual %.2e m\n",
                       pairs[k].name, lats[i], alt, vnorm_c(d), vertical, horizontal, vnorm_c(r));
            }
        }
        printf("%-5s largest first-order residual %.2e m\n", pairs[k].name, worstFirstOrder);
    }

    printf("\n# 2. One point read on two ellipsoids: latitude(PCK) - latitude(WGS84), altitude(PCK) - altitude(WGS84)\n");
    double worstDlat = 0.0;
    for (size_t j = 0; j < 3; j++)
    {
        for (size_t i = 0; i < sizeof(lats) / sizeof(lats[0]); i++)
        {
            double lon = 0.3, lat = lats[i] * rpd_c(), alt = alts[j];
            double p[3], lonp, latp, altp, lonw, latw, altw;
            georec(lon, lat, alt, WGS84_A, wgsF, p);
            recgeo_c(p, pckA, pckF, &lonp, &latp, &altp);
            recgeo_c(p, WGS84_A, wgsF, &lonw, &latw, &altw);
            worstDlat = fmax(worstDlat, fabs(latp - latw));
            printf("lat %7.3f h %9.0f m: dlat %+.3e rad (%+.3e m on the ground) dalt %+.6e m\n", lats[i], alt,
                   latp - latw, (latp - latw) * WGS84_A, altp - altw);
        }
    }
    printf("largest |dlat| %.3e rad\n", worstDlat);

    printf("\n# 3. DSN stations of earth_topo_201023.tf: published WGS84 coordinates against their Cartesian and the SPK\n");
    snprintf(path, sizeof(path), "%searth_topo_201023.tf", data);
    FILE *file = fopen(path, "r");
    char line[512], name[64] = "";
    double xyz[3] = {0}, lon = 0, lat = 0, alt = 0, ea = 0, ep = 0;
    int have = 0;
    double worstW = 0, worstSpkW = 0, worstP = 0, bestP = 1e9, worstDlatStation = 0;
    while (fgets(line, sizeof(line), file))
    {
        char tmp[64];
        if (sscanf(line, " Topocentric frame %63s", tmp) == 1 && strstr(tmp, "_TOPO") && !strstr(line, "is centered"))
        {
            strncpy(name, tmp, sizeof(name) - 1);
            *strstr(name, "_TOPO") = '\0';
            have = 0;
        }
        if (sscanf(line, " X (km): %lf", &xyz[0]) == 1) have |= 1;
        if (sscanf(line, " Y (km): %lf", &xyz[1]) == 1) have |= 2;
        if (sscanf(line, " Z (km): %lf", &xyz[2]) == 1) have |= 4;
        if (sscanf(line, " Longitude (deg): %lf", &lon) == 1) have |= 8;
        if (sscanf(line, " Latitude (deg): %lf", &lat) == 1) have |= 16;
        if (sscanf(line, " Altitude (km): %lf", &alt) == 1) have |= 32;
        if (sscanf(line, " Equatorial radius (km): %lf", &ea) == 1) have |= 64;
        if (sscanf(line, " Polar radius (km): %lf", &ep) == 1) have |= 128;
        if (have == 255)
        {
            have = 0;
            double given[3] = {xyz[0] * 1000, xyz[1] * 1000, xyz[2] * 1000};
            double pw[3], pp[3], spk[3], lt, et, d[3];
            georec(lon * rpd_c(), lat * rpd_c(), alt * 1000, WGS84_A, wgsF, pw);
            georec(lon * rpd_c(), lat * rpd_c(), alt * 1000, pckA, pckF, pp);
            str2et_c("2020-10-23 00:00:00 TDB", &et);
            char target[64];
            snprintf(target, sizeof(target), "%s", name);
            spkpos_c(target, et, "ITRF93", "NONE", "EARTH", spk, &lt);
            for (int i = 0; i < 3; i++) spk[i] *= 1000.0;
            vsub_c(pw, given, d);
            double dW = vnorm_c(d);
            vsub_c(pw, spk, d);
            double dSpkW = vnorm_c(d);
            vsub_c(pp, spk, d);
            double dSpkP = vnorm_c(d);
            double lonp, latp, altp;
            recgeo_c(spk, pckA, pckF, &lonp, &latp, &altp);
            double dlat = latp - lat * rpd_c();
            worstW = fmax(worstW, dW);
            worstSpkW = fmax(worstSpkW, dSpkW);
            worstP = fmax(worstP, dSpkP);
            bestP = fmin(bestP, dSpkP);
            worstDlatStation = fmax(worstDlatStation, fabs(dlat));
            printf("%-8s spheroid a %.4f km c %.10f km | WGS84 vs given XYZ %.2e m | WGS84 vs SPK %.2e m | PCK vs SPK %.4f m | lat on PCK - published %+.2e rad\n",
                   name, ea, ep, dW, dSpkW, dSpkP, dlat);
        }
    }
    fclose(file);
    printf("stations: WGS84 vs given XYZ <= %.2e m, WGS84 vs SPK <= %.2e m, PCK vs SPK %.4f to %.4f m, |dlat| <= %.2e rad\n",
           worstW, worstSpkW, bestP, worstP, worstDlatStation);

    printf("\n# 4. Round trip through the PCK ellipsoid: WGS84 geodetic -> position -> recgeo_c(PCK) -> georec_c(PCK)\n");
    double worstRoundTrip = 0.0;
    for (int ilon = 0; ilon < 12; ilon++)
    {
        for (int ilat = -18; ilat <= 18; ilat++)
        {
            for (size_t j = 0; j < 3; j++)
            {
                double lo = ilon * 30.0 * rpd_c(), la = ilat * 5.0 * rpd_c();
                double p[3], q[3], l2, b2, h2, d[3];
                georec(lo, la, alts[j] - (j == 0 ? 100.0 : 0.0), WGS84_A, wgsF, p);
                recgeo_c(p, pckA, pckF, &l2, &b2, &h2);
                georec(l2, b2, h2, pckA, pckF, q);
                vsub_c(q, p, d);
                double rel = vnorm_c(d);
                worstRoundTrip = fmax(worstRoundTrip, rel);
            }
        }
    }
    printf("largest |round trip - position| %.3e m over 1332 points (h -100 m, 400 km, 35786 km)\n", worstRoundTrip);
    return 0;
}
