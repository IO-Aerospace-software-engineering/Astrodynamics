/*
 * CSPICE references for the site example of docs/reference/sites.md on WGS84 (#1028): the site given by its coordinates
 * (longitude -117 deg, latitude 34 deg, altitude 1000 m) without a datum is on WGS84 since #995, the default datum of the
 * Earth (a = 6378.137 km, 1/f = 298.257223563), placed in ITRF93 by georec_c; light_time_ref.c keeps the site on the
 * Earth ellipsoid of pck00011, the references of the library's tests that give that datum explicitly.
 *
 * Output: the range of the Moon from the site at 2024-01-01 12:00:00 TDB with LT (spkcpo_c, J2000, m), and the bounds of
 * the window where the site is within 400000 km of the Moon with LT, 2024-01-01 TDB to 2024-01-02 TDB (spkcpt_c, 60 s
 * samples and a bisection of each sign change to adjacent doubles, s TDB from J2000), as guide_window_lt of
 * light_time_ref.c. IO.Astrodynamics.SmokeTests/DocumentationExamplesSmokeTests.TheSiteExampleRuns reads them.
 *
 * Build and run from the repository root with the vendored CSPICE (N0067):
 *   gcc -O2 -I external-lib/includeLinux tools/light_time_reference/site_example_wgs84_ref.c external-lib/cspice.a -lm -o site_example_wgs84_ref
 *   ./site_example_wgs84_ref IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolarSystem
 * Linux x64, 2026-12-18:
 *   range_lt_m 399039485.68693942
 *   bound 757374144.99546504
 *   bound 757390843.03004777
 */
#include <dirent.h>
#include <math.h>
#include <stdio.h>
#include <string.h>
#include "SpiceUsr.h"

static double site[3];

/* The distance of the site from the Moon with LT minus 400000 km, km */
static double distance(double et) {
    double state[6], lt;
    spkcpt_c(site, "EARTH", "ITRF93", et, "J2000", "OBSERVER", "LT", "MOON", state, &lt);
    return vnorm_c(state) - 400000.0;
}

int main(int argc, char **argv) {
    if (argc != 2) {
        fprintf(stderr, "usage: %s <kernel directory>\n", argv[0]);
        return 1;
    }
    DIR *dir = opendir(argv[1]);
    if (dir == NULL) {
        perror(argv[1]);
        return 1;
    }
    struct dirent *entry;
    char path[1024];
    while ((entry = readdir(dir)) != NULL) {
        const char *ext = strrchr(entry->d_name, '.');
        if (ext == NULL || !(strcmp(ext, ".tls") == 0 || strcmp(ext, ".bsp") == 0 || strcmp(ext, ".tpc") == 0 ||
                             strcmp(ext, ".bpc") == 0 || strcmp(ext, ".tf") == 0 || strcmp(ext, ".ker") == 0)) {
            continue;
        }
        snprintf(path, sizeof path, "%s/%s", argv[1], entry->d_name);
        furnsh_c(path);
    }
    closedir(dir);

    georec_c(-117.0 * rpd_c(), 34.0 * rpd_c(), 1.0, 6378.137, 1.0 / 298.257223563, site);

    double et, state[6], lt;
    str2et_c("2024-01-01 12:00:00 TDB", &et);
    spkcpo_c("MOON", et, "J2000", "OBSERVER", "LT", site, "EARTH", "ITRF93", state, &lt);
    printf("range_lt_m %.17g\n", vnorm_c(state) * 1000.0);

    double start, end;
    str2et_c("2024-01-01 00:00:00 TDB", &start);
    str2et_c("2024-01-02 00:00:00 TDB", &end);
    double previous = start, fprevious = distance(start);
    if (fprevious < 0.0) printf("bound %.17g\n", start);
    for (double t = start + 60.0; t <= end + 1e-9; t += 60.0) {
        double ft = distance(t);
        if ((fprevious < 0.0) != (ft < 0.0)) {
            double a = previous, b = t, fa = fprevious;
            for (;;) {
                double m = 0.5 * (a + b);
                if (m <= a || m >= b) break;
                double fm = distance(m);
                if ((fa < 0.0) == (fm < 0.0)) {
                    a = m;
                    fa = fm;
                } else {
                    b = m;
                }
            }
            printf("bound %.17g\n", fabs(distance(a)) <= fabs(distance(b)) ? a : b);
        }
        previous = t;
        fprevious = ft;
    }
    if (fprevious < 0.0) printf("bound %.17g\n", end);
    return 0;
}
