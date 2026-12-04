/*
 * UT1 and the Earth rotation angle across the leap second 2016-12-31T23:59:60 UTC, by SOFA (#830): for TAI instants
 * from 2017-01-01T00:00:35 to 00:00:38 TAI every 0.25 s, the UTC of the instant (iauTaiutc, which gives 23:59:60.x as
 * the quasi-JD of the leap day), UT1 by iauUtcut1 (UT1 = TAI + dut1 - dat of the UTC day) and ERA by iauEra00, for two
 * sets of UT1 - UTC: none (dut1 = 0, the library's NullEop) and the step of a leap second (-0.6 s on 2016-12-31, +0.4 s
 * from 2017-01-01: UT1 - UTC gains one second, IERS Bulletin C 52; the day is that of the UTC date given to iauUtcut1). Prints C# rows: TAI seconds after 2017-01-01T00:00:00 TAI,
 * dut1, UT1 seconds after 2016-12-31T23:59:59 UT1, ERA (rad).
 *
 * gcc -O2 -I external-lib/includeLinux tools/sofa_reference/leap_ut1_ref.c external-lib/sofa-src/*.c -lm -o leap_ut1_ref
 */
#include <stdio.h>
#include "sofa.h"

int main(void)
{
    double tai1, tai2, utc1, utc2, ut11, ut12, ref1, ref2;
    /* 2016-12-31T23:59:59 as a UT1 two-part JD, the origin of the printed UT1 seconds */
    iauDtf2d("UT1", 2016, 12, 31, 23, 59, 59.0, &ref1, &ref2);
    for (int pass = 0; pass < 2; pass++)
    {
        for (int k = 0; k <= 12; k++)
        {
            double s = 35.0 + 0.25 * k;
            iauDtf2d("TAI", 2017, 1, 1, 0, 0, s, &tai1, &tai2);
            iauTaiutc(tai1, tai2, &utc1, &utc2);
            int iy, im, id; double fd;
            iauJd2cal(utc1, utc2, &iy, &im, &id, &fd);
            double dut1 = pass == 0 ? 0.0 : (id == 31 ? -0.6 : 0.4);
            iauUtcut1(utc1, utc2, dut1, &ut11, &ut12);
            double ut1Seconds = ((ut11 - ref1) + (ut12 - ref2)) * 86400.0;
            double era = iauEra00(ut11, ut12);
            printf("        { %.2f, %.1f, %.9f, %.17e },\n", s, dut1, ut1Seconds, era);
        }
    }
    return 0;
}
