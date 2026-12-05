/*
 * Reference values of #777: CSPICE reclat_c and recgeo_c (N0067), and the exact planetocentric and geodetic latitudes in
 * binary128, at the degenerate positions (the centre, the polar axis with signed zeros, the branch cut of the longitude)
 * on positions whose squares overflow or underflow, and on a sweep toward the poles of the Earth (pck00011 radii). Each line: a label, the three components as IEEE bits
 * (hex), then reclat_c (radius, longitude, latitude), recgeo_c (longitude, latitude, altitude), the binary128 planetocentric
 * latitude and the binary128 geodetic latitude and altitude, all rounded to double. See README.md.
 */
#include <math.h>
#include <quadmath.h>
#include <stdio.h>
#include <string.h>
#include <stdint.h>
#include "SpiceUsr.h"

static const double A = 6378136.6, B = 6356751.9; /* m, BODY399_RADII of pck00011.tpc */

static uint64_t Bits(double v) { uint64_t u; memcpy(&u, &v, 8); return u; }

/* Exact geodetic latitude and altitude of (p, z), p >= 0, outside the evolute: Bowring's fixed point in binary128 */
static void GeodeticQuad(__float128 p, __float128 z, __float128 *lat, __float128 *alt)
{
    __float128 a = A, b = B, e2 = 1 - (b * b) / (a * a);
    __float128 phi = atan2q(z, p * (1 - e2));
    for (int i = 0; i < 200; i++)
    {
        __float128 s = sinq(phi), n = a / sqrtq(1 - e2 * s * s);
        phi = atan2q(z + e2 * n * s, p);
    }
    __float128 s = sinq(phi), c = cosq(phi), n = a / sqrtq(1 - e2 * s * s);
    *lat = phi;
    *alt = p * c + (z + e2 * n * s) * s - n;
}

static void Line(const char *label, double x, double y, double z)
{
    double pos[3] = {x, y, z}, r, lon, lat, glon, glat, galt;
    reclat_c(pos, &r, &lon, &lat);
    recgeo_c(pos, A, (A - B) / A, &glon, &glat, &galt);
    __float128 qx = x, qy = y, qz = z, p = sqrtq(qx * qx + qy * qy);
    double clat = (double)atan2q(qz, p);
    double qlat = NAN, qalt = NAN;
    if (sqrtq(p * p + qz * qz) > 1e5) /* far outside the evolute */
    {
        __float128 l, h;
        GeodeticQuad(p, fabsq(qz), &l, &h);
        qlat = (double)(qz < 0 ? -l : l);
        qalt = (double)h;
    }
    printf("%s %016llx %016llx %016llx %.17g %.17g %.17g %.17g %.17g %.17g %.17g %.17g %.17g\n", label,
           (unsigned long long)Bits(x), (unsigned long long)Bits(y), (unsigned long long)Bits(z), r, lon, lat, glon,
           glat, galt, clat, qlat, qalt);
}

int main(void)
{
    erract_c("SET", 0, "RETURN");
    Line("centre", 0.0, 0.0, 0.0);
    Line("centre-negzero", -0.0, -0.0, -0.0);
    Line("northpole-negzero-x", -0.0, 0.0, B);
    Line("northpole-negzero-y", 0.0, -0.0, B);
    Line("northpole-negzero-xy", -0.0, -0.0, B);
    Line("southpole-negzero-xy", -0.0, -0.0, -B);
    Line("geo-axis-negzero-xy", -0.0, -0.0, 42164e3);
    Line("branchcut-negzero-y", -A, -0.0, 0.0);
    /* Components whose squares overflow, underflow, or underflow in x² + y² alone (the scaling of the latitude) */
    Line("scale-huge", 1e200, -2e200, 3e200);
    Line("scale-tiny", 1e-200, -2e-200, 3e-200);
    Line("scale-mixed", 1.53e-162, 0.0, 1e-150);
    Line("scale-huge-nearaxis", 1e192, 1e192, 1e200);
    const double altitudes[] = {0.0, 400e3, 35786e3, 384400e3};
    const double lambda = 17.2 * M_PI / 180.0;
    for (int ia = 0; ia < 4; ia++)
    {
        for (int k = 1; k <= 32; k++)
        {
            double delta = pow(10.0, -k / 2.0); /* colatitude from 0.3 rad to 1e-16 rad */
            double r = B + altitudes[ia];
            double rho = r * sin(delta);
            char label[64];
            snprintf(label, sizeof label, "pole-h%.0f-d%.1e", altitudes[ia], delta);
            Line(label, rho * cos(lambda), rho * sin(lambda), r * cos(delta));
        }
    }
    return 0;
}
