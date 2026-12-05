/*
 * Reference of the Fukushima-Williams precession angles (#908).
 *
 * Prints, as C# rows, SOFA's iauPfw06 (IAU 2006 bias-precession angles gamb, phib, psib, epsa, in rad) every 5 Julian
 * years of TT from 1900 to 2100, 41 dates, with the TT Julian centuries t since J2000.0 that iauPfw06 computed from its
 * two-part date, so that Iau2006Model.FukushimaWilliamsAngles(t) is fed the same argument.
 *
 * Build and run from the repository root (SOFA release 2023-10-11, vendored):
 *   gcc -O2 -I external-lib/sofa-src tools/sofa_reference/pfw06_ref.c external-lib/sofa-src/[a-z]*.c -lm -o pfw06_ref
 *   ./pfw06_ref
 */
#include <stdio.h>

#include "sofa.h"
#include "sofam.h"

int main(void) {
    for (int year = 1900; year <= 2100; year += 5) {
        /* Julian years of TT from J2000.0: date1 = J2000.0, date2 = the days since it */
        double date1 = DJ00, date2 = (year - 2000) * DJY;
        double t = ((date1 - DJ00) + date2) / DJC;
        double gamb, phib, psib, epsa;
        iauPfw06(date1, date2, &gamb, &phib, &psib, &epsa);
        printf("        { %.17e, %.17e, %.17e, %.17e, %.17e }, // %d\n", t, gamb, phib, psib, epsa, year);
    }
    return 0;
}
