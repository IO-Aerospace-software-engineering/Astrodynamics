/* Cost of one IGRF synthesis of degree 13 at a body-fixed position (#1001 design, measurement M7).
 * The algorithm the design proposes for the library: Schmidt quasi-normalised P_n^m and dP_n^m/dtheta by their
 * recursions, cos m phi and sin m phi by the angle-sum recursion, the coefficients already interpolated to the epoch.
 * The coefficients are arbitrary (the cost does not depend on their values); the result is printed so that the
 * compiler keeps the work. Build: gcc -O2 igrf_cost.c -lm -o igrf_cost && ./igrf_cost
 */
#include <math.h>
#include <stdio.h>
#include <time.h>

#define NMAX 13

static double g[NMAX + 1][NMAX + 1], h[NMAX + 1][NMAX + 1];
static double k_[NMAX + 1][NMAX + 1], s_[NMAX + 1][NMAX + 1];

static void field(const double pos[3], double out[3]) {
    const double a = 6371.2;
    double rho2 = pos[0] * pos[0] + pos[1] * pos[1], r = sqrt(rho2 + pos[2] * pos[2]), rho = sqrt(rho2);
    double ct = pos[2] / r, st = rho / r, cp = rho > 0 ? pos[0] / rho : 1.0, sp = rho > 0 ? pos[1] / rho : 0.0;
    double P[NMAX + 1][NMAX + 1], dP[NMAX + 1][NMAX + 1], cm[NMAX + 1], sm[NMAX + 1];
    cm[0] = 1; sm[0] = 0;
    for (int m = 1; m <= NMAX; m++) { cm[m] = cm[m - 1] * cp - sm[m - 1] * sp; sm[m] = sm[m - 1] * cp + cm[m - 1] * sp; }
    P[0][0] = 1; dP[0][0] = 0;
    double br = 0, bt = 0, bp = 0, f = (a / r) * (a / r);
    for (int n = 1; n <= NMAX; n++) {
        f *= a / r;
        for (int m = 0; m <= n; m++) {
            if (n == m) { P[n][m] = st * P[n - 1][m - 1]; dP[n][m] = st * dP[n - 1][m - 1] + ct * P[n - 1][m - 1]; }
            else {
                double p2 = n > 1 && m <= n - 2 ? P[n - 2][m] : 0, d2 = n > 1 && m <= n - 2 ? dP[n - 2][m] : 0;
                P[n][m] = ct * P[n - 1][m] - k_[n][m] * p2;
                dP[n][m] = ct * dP[n - 1][m] - st * P[n - 1][m] - k_[n][m] * d2;
            }
            double pn = P[n][m] * s_[n][m], dpn = dP[n][m] * s_[n][m];
            double gc = g[n][m] * cm[m] + h[n][m] * sm[m];
            br += (n + 1) * f * gc * pn;
            bt -= f * gc * dpn;
            if (m) bp += f * m * (g[n][m] * sm[m] - h[n][m] * cm[m]) * (st > 0 ? pn / st : dpn / ct);
        }
    }
    out[0] = br; out[1] = bt; out[2] = bp;
}

int main(void) {
    for (int n = 1; n <= NMAX; n++)
        for (int m = 0; m <= n; m++) {
            g[n][m] = 1000.0 / (n * n + m + 1); h[n][m] = m ? 500.0 / (n + m) : 0;
            k_[n][m] = n > 1 ? ((n - 1.0) * (n - 1) - m * m) / ((2.0 * n - 1) * (2 * n - 3)) : 0;
        }
    s_[0][0] = 1;
    for (int n = 1; n <= NMAX; n++) {
        s_[n][0] = s_[n - 1][0] * (2.0 * n - 1) / n;
        for (int m = 1; m <= n; m++) s_[n][m] = s_[n][m - 1] * sqrt((n - m + 1.0) * (m == 1 ? 2 : 1) / (n + m));
    }
    const int count = 2000000;
    double sum = 0, out[3], pos[3];
    clock_t start = clock();
    for (int i = 0; i < count; i++) {
        pos[0] = 6800.0 * cos(i * 1e-3); pos[1] = 6800.0 * sin(i * 1e-3); pos[2] = 100.0 * (i % 50);
        field(pos, out);
        sum += out[0] + out[1] + out[2];
    }
    double seconds = (double)(clock() - start) / CLOCKS_PER_SEC;
    printf("%.3f us per synthesis of degree %d (checksum %.6e)\n", seconds / count * 1e6, NMAX, sum);
    return 0;
}
