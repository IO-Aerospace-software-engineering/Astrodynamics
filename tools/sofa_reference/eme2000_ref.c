/* EME2000 against the ICRF: the frame bias of IAU 2006 (iauBp06 at J2000), and a state given in EME2000 turned to the ICRF.
 * Prints C# literals for CcsdsEme2000Tests. Build: see README.md. */
#include <math.h>
#include <stdio.h>
#include "sofa.h"
#include "sofam.h"

int main(void)
{
    static const double states[2][2][3] = {
        {{-3812441.7, 5190331.25, 2201004.5}, {-5211.0037, -4602.1145, 1842.0091}}, /* LEO, m and m/s */
        {{42164000.0, 1250.5, -830.25}, {-0.0913, 3074.66, 1.25}}                   /* GEO */
    };
    double rb[3][3], rp[3][3], rbp[3][3], turned[3], w[3];
    iauBp06(DJ00, 0.0, rb, rp, rbp); /* GCRS -> mean equator and equinox of J2000 */
    printf("// GCRS -> EME2000, by rows\n");
    for (int i = 0; i < 3; i++)
        printf("%.17e, %.17e, %.17e,\n", rb[i][0], rb[i][1], rb[i][2]);
    iauRm2v(rb, w);
    printf("// angle %.6f mas\n", iauPm(w) * DR2AS * 1e3);
    for (int s = 0; s < 2; s++)
        for (int k = 0; k < 2; k++)
        {
            iauTrxp(rb, (double *)states[s][k], turned);
            double d = sqrt(pow(turned[0] - states[s][k][0], 2) + pow(turned[1] - states[s][k][1], 2) + pow(turned[2] - states[s][k][2], 2));
            printf("%.17g, %.17g, %.17g, // moved by %.4g\n", turned[0], turned[1], turned[2], d);
        }
    return 0;
}
