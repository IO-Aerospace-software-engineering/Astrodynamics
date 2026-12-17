/*
 * Reference values of the datum tests (#995), CSPICE N0067 alone. Run from the repository root; see README.md.
 *
 *   1. georec_c and recgeo_c on WGS84 and GRS80 at the singular coordinates (the poles, the equator, the polar axis,
 *      1e-9 rad from the poles) and ordinary ones, at 0 m, 400 km and 35786 km: one line per point,
 *      "geo <datum> <lon> <lat> <alt> <x> <y> <z> <lon'> <lat'> <alt'>", (x, y, z) = georec_c(lon, lat, alt) in m and
 *      (lon', lat', alt') = recgeo_c(x, y, z), every value %.17g.
 *   2. The geodetic altitude of the Moon seen from the Earth in ITRF93 above 380000 km (gfposc_c GEODETIC ALTITUDE, no
 *      correction, step 6 h, 2021-01-01 to 2021-03-01 TDB, in the coverage of earth_latest_high_prec.bpc), first with BODY399_RADII of pck00011, then with the radii of
 *      WGS84 put in the pool by pdpool_c: the datum of the search. One line per window,
 *      "alt <pck|wgs84> <start ET> <end ET>".
 *      Then, the WGS84 radii still in the pool, the same search in IAU_EARTH ("alt iau-wgs84 ...", a search frame other
 *      than the body's) and seen from DSS-13 in ITRF93 ("alt dss13-wgs84 ...", a site observer), threshold 3.8e5 km.
 *   3. The geodetic altitude of LRO (Data/LRO) above the Moon in MOON_ME above 100 km (gfposc_c, no correction, step 10
 *      min, ET 755870700 to 755957100, the window of WindowSearchAngleGuardTests): with BODY301_RADII of pck00011 (the
 *      CSPICE path of the library's search), then with a sphere of 1738.4 km put in the pool by pdpool_c (a datum other
 *      than the shape, the library's search). One line per window, "lro <moon|sphere1738.4> <start ET> <end ET>".
 */
#include <stdio.h>
#include "SpiceUsr.h"

static const double WGS84_A = 6378137.0, WGS84_INVF = 298.257223563;
static const double GRS80_A = 6378137.0, GRS80_INVF = 298.257222101;

static void grid(const char *name, double a, double f)
{
    const double lats[] = {90.0, -90.0, 0.0, 89.99999999994270, -45.0, 30.0, 60.0};
    const double lons[] = {0.0, 2.0, -3.0};
    const double alts[] = {0.0, 400e3, 35786e3};
    for (size_t i = 0; i < sizeof(lats) / sizeof(lats[0]); i++)
        for (size_t j = 0; j < sizeof(lons) / sizeof(lons[0]); j++)
            for (size_t k = 0; k < sizeof(alts) / sizeof(alts[0]); k++)
            {
                double lat = lats[i] * rpd_c(), lon = lons[j], alt = alts[k], p[3], l2, b2, h2;
                georec_c(lon, lat, alt / 1000.0, a / 1000.0, f, p);
                recgeo_c(p, a / 1000.0, f, &l2, &b2, &h2);
                printf("geo %s %.17g %.17g %.17g %.17g %.17g %.17g %.17g %.17g %.17g\n", name, lon, lat, alt, p[0] * 1000.0,
                       p[1] * 1000.0, p[2] * 1000.0, l2, b2, h2 * 1000.0);
            }
    /* The polar axis and the centre: positions given directly */
    const double axis[][3] = {{0.0, 0.0, 7000e3}, {0.0, 0.0, -7000e3}, {1e-3, 0.0, 6356752.0}, {7000e3, 0.0, 0.0}};
    for (size_t i = 0; i < sizeof(axis) / sizeof(axis[0]); i++)
    {
        double p[3] = {axis[i][0] / 1000.0, axis[i][1] / 1000.0, axis[i][2] / 1000.0}, l2, b2, h2;
        recgeo_c(p, a / 1000.0, f, &l2, &b2, &h2);
        printf("pos %s %.17g %.17g %.17g %.17g %.17g %.17g\n", name, axis[i][0], axis[i][1], axis[i][2], l2, b2, h2 * 1000.0);
    }
}

static void searchFrom(const char *label, const char *observer, const char *frame)
{
    SPICEDOUBLE_CELL(cnfine, 2000);
    SPICEDOUBLE_CELL(result, 2000);
    double et0, et1;
    str2et_c("2021-01-01 00:00:00 TDB", &et0);
    str2et_c("2021-03-01 00:00:00 TDB", &et1);
    wninsd_c(et0, et1, &cnfine);
    gfposc_c("MOON", frame, "NONE", observer, "GEODETIC", "ALTITUDE", ">", 380000.0, 0.0, 21600.0, 2000, &cnfine, &result);
    for (SpiceInt i = 0; i < wncard_c(&result); i++)
    {
        double s, e;
        wnfetd_c(&result, i, &s, &e);
        printf("alt %s %.17g %.17g\n", label, s, e);
    }
}

static void search(const char *label)
{
    SPICEDOUBLE_CELL(cnfine, 2000);
    SPICEDOUBLE_CELL(result, 2000);
    double et0, et1;
    str2et_c("2021-01-01 00:00:00 TDB", &et0);
    str2et_c("2021-03-01 00:00:00 TDB", &et1);
    wninsd_c(et0, et1, &cnfine);
    gfposc_c("MOON", "ITRF93", "NONE", "EARTH", "GEODETIC", "ALTITUDE", ">", 380000.0, 0.0, 21600.0, 2000, &cnfine, &result);
    for (SpiceInt i = 0; i < wncard_c(&result); i++)
    {
        double s, e;
        wnfetd_c(&result, i, &s, &e);
        printf("alt %s %.17g %.17g\n", label, s, e);
    }
}

static void lroSearch(const char *label)
{
    SPICEDOUBLE_CELL(cnfine, 2000);
    SPICEDOUBLE_CELL(result, 2000);
    wninsd_c(755870700.0, 755957100.0, &cnfine);
    gfposc_c("-85", "MOON_ME", "NONE", "MOON", "GEODETIC", "ALTITUDE", ">", 100.0, 0.0, 600.0, 2000, &cnfine, &result);
    for (SpiceInt i = 0; i < wncard_c(&result); i++)
    {
        double s, e;
        wnfetd_c(&result, i, &s, &e);
        printf("lro %s %.17g %.17g\n", label, s, e);
    }
}

int main(void)
{
    const char *data = "IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolarSystem/";
    const char *kernels[] = {"latest_leapseconds.tls", "pck00011.tpc", "de440s.bsp", "earth_latest_high_prec.bpc",
                             "earth_fixed.tf", "earth_assoc_itrf93.tf"};
    char path[512];
    for (size_t i = 0; i < sizeof(kernels) / sizeof(kernels[0]); i++)
    {
        snprintf(path, sizeof(path), "%s%s", data, kernels[i]);
        furnsh_c(path);
    }

    grid("WGS84", WGS84_A, 1.0 / WGS84_INVF);
    grid("GRS80", GRS80_A, 1.0 / GRS80_INVF);

    search("pck");
    double wgs[3] = {WGS84_A / 1000.0, WGS84_A / 1000.0, WGS84_A * (1.0 - 1.0 / WGS84_INVF) / 1000.0};
    pdpool_c("BODY399_RADII", 3, wgs);
    search("wgs84");
    searchFrom("iau-wgs84", "EARTH", "IAU_EARTH");
    snprintf(path, sizeof(path), "%searthstns_itrf93_201023.bsp", data);
    furnsh_c(path);
    searchFrom("dss13-wgs84", "DSS-13", "ITRF93");

    const char *moon[] = {"moon_080317.tf", "moon_assoc_me.tf", "moon_pa_de421_1900-2050.bpc"};
    for (size_t i = 0; i < sizeof(moon) / sizeof(moon[0]); i++)
    {
        snprintf(path, sizeof(path), "%s%s", data, moon[i]);
        furnsh_c(path);
    }
    furnsh_c("IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/LRO/lro-reconstructed-2023349_2024075_v01_little_endian.bsp");
    lroSearch("moon");
    double sphere[3] = {1738.4, 1738.4, 1738.4};
    pdpool_c("BODY301_RADII", 3, sphere);
    lroSearch("sphere1738.4");
    return 0;
}
