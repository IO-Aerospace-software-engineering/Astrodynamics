// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Concurrent;

namespace IO.Astrodynamics.Math;

/// <summary>
/// The recursion of <see cref="LegendreFunctions.ComputeGeodesyNormalizedLegendreTable"/> up to one degree, its
/// coefficients (square roots of n and m only) computed once by the same expressions, so that its table is the same
/// doubles (#956).
/// </summary>
/// <remarks>
/// The tables are flat and triangular, P̄_nm at <see cref="Index"/>(n, m) = n (n + 1) / 2 + m. An instance is immutable
/// and depends on its degree only: one instance per degree (<see cref="ForDegree"/>) is shared by every geopotential field
/// and thread, since every propagation builds its own field (R06 of #668). The arrays a caller gives hold the values of
/// one evaluation; they are the caller's, one set per thread.
/// </remarks>
internal sealed class GeodesyLegendreRecursion
{
    /// <summary>
    /// Below this |cos φ| the derivatives are those of the pole, as in
    /// <see cref="LegendreFunctions.ComputeGeodesyNormalizedLegendreTable"/>.
    /// </summary>
    internal const double NearPoleCosine = 1.0e-15;

    private static readonly ConcurrentDictionary<int, GeodesyLegendreRecursion> Instances = new();

    // The sectoral factors sqrt(deltaRatio (2m + 1) / (2m)), m ≥ 1, and the sub-diagonal factors sqrt(2m + 3)
    private readonly double[] _sectoral;
    private readonly double[] _subDiagonal;

    // a_nm and b_nm of the column recursion (n ≥ m + 2), and c_nm of the derivative (m < n), at Index(n, m)
    private readonly double[] _a;
    private readonly double[] _b;
    private readonly double[] _c;

    private GeodesyLegendreRecursion(int maxDegree)
    {
        MaxDegree = maxDegree;
        Size = Index(maxDegree, maxDegree) + 1;
        _sectoral = new double[maxDegree + 1];
        _subDiagonal = new double[maxDegree + 1];
        _a = new double[Size];
        _b = new double[Size];
        _c = new double[Size];

        // Each coefficient by the expression of ComputeGeodesyNormalizedLegendreTable: the same operations on the same
        // operands, and a correctly rounded square root, so the same doubles
        for (int m = 0; m <= maxDegree; m++)
        {
            if (m > 0)
            {
                double deltaRatio = m == 1 ? 2.0 : 1.0;
                _sectoral[m] = System.Math.Sqrt(deltaRatio * (2.0 * m + 1.0) / (2.0 * m));
            }

            _subDiagonal[m] = System.Math.Sqrt(2.0 * m + 3.0);
            for (int n = m + 2; n <= maxDegree; n++)
            {
                double n2 = (double)n * n;
                double m2 = (double)m * m;
                _a[Index(n, m)] = System.Math.Sqrt((4.0 * n2 - 1.0) / (n2 - m2));
                _b[Index(n, m)] = System.Math.Sqrt((2.0 * n + 1.0) * ((n - 1.0) * (n - 1.0) - m2) /
                                                   ((2.0 * n - 3.0) * (n2 - m2)));
            }
        }

        for (int n = 1; n <= maxDegree; n++)
        {
            for (int m = 0; m < n; m++)
            {
                _c[Index(n, m)] = System.Math.Sqrt((2.0 * n + 1.0) * (n + m) * (n - m) / (2.0 * n - 1.0));
            }
        }
    }

    /// <summary>The highest degree of the recursion.</summary>
    internal int MaxDegree { get; }

    /// <summary>The length of a table, (N + 1)(N + 2) / 2 for the degree N.</summary>
    internal int Size { get; }

    /// <summary>The recursion up to <paramref name="maxDegree"/>, one instance per degree, built at its first use.</summary>
    /// <param name="maxDegree">The highest degree, 0 or more.</param>
    internal static GeodesyLegendreRecursion ForDegree(int maxDegree)
    {
        return Instances.GetOrAdd(maxDegree, static degree => new GeodesyLegendreRecursion(degree));
    }

    /// <summary>The index of (n, m) in a flat triangular table: n (n + 1) / 2 + m.</summary>
    internal static int Index(int n, int m) => n * (n + 1) / 2 + m;

    /// <summary>
    /// Whether the derivatives at <paramref name="cosPhi"/> are those of the pole, the predicate of
    /// <see cref="LegendreFunctions.ComputeGeodesyNormalizedLegendreTable"/>.
    /// </summary>
    internal static bool IsNearPole(double cosPhi) => System.Math.Abs(cosPhi) < NearPoleCosine;

    /// <summary>
    /// P̄_nm(sin φ) and dP̄_nm/dφ, the doubles of <see cref="LegendreFunctions.ComputeGeodesyNormalizedLegendreTable"/>:
    /// the same recursion in the same association, near the pole its formulas literally.
    /// </summary>
    /// <param name="sinPhi">sin(φ), φ the geocentric latitude.</param>
    /// <param name="cosPhi">cos(φ).</param>
    /// <param name="p">Output: P̄_nm at <see cref="Index"/>(n, m), at least <see cref="Size"/> long.</param>
    /// <param name="dP">Output: dP̄_nm/dφ at <see cref="Index"/>(n, m), at least <see cref="Size"/> long.</param>
    internal void Compute(double sinPhi, double cosPhi, double[] p, double[] dP)
    {
        int maxDegree = MaxDegree;
        p[0] = 1.0;
        dP[0] = 0.0;

        if (maxDegree == 0) return;

        for (int m = 0; m <= maxDegree; m++)
        {
            int mm = Index(m, m);
            if (m > 0)
            {
                p[mm] = _sectoral[m] * cosPhi * p[Index(m - 1, m - 1)];
            }

            if (m + 1 <= maxDegree)
            {
                p[Index(m + 1, m)] = _subDiagonal[m] * sinPhi * p[mm];
            }

            for (int n = m + 2; n <= maxDegree; n++)
            {
                int i = Index(n, m);
                p[i] = _a[i] * sinPhi * p[Index(n - 1, m)] - _b[i] * p[Index(n - 2, m)];
            }
        }

        if (IsNearPole(cosPhi))
        {
            // The pole: zeros but for m = 1, by the formulas of ComputeGeodesyNormalizedLegendreTable
            Array.Clear(dP, 1, Size - 1);

            dP[Index(1, 1)] = -System.Math.Sqrt(3.0) * sinPhi;

            if (maxDegree >= 2)
            {
                dP[Index(2, 1)] = System.Math.Sqrt(5.0) * sinPhi * dP[Index(1, 1)];
            }

            for (int n = 3; n <= maxDegree; n++)
            {
                double n2 = (double)n * n;
                double a_n1 = System.Math.Sqrt((4.0 * n2 - 1.0) / (n2 - 1.0));
                double b_n1 = System.Math.Sqrt((2.0 * n + 1.0) * ((n - 1.0) * (n - 1.0) - 1.0) /
                                                ((2.0 * n - 3.0) * (n2 - 1.0)));
                dP[Index(n, 1)] = a_n1 * sinPhi * dP[Index(n - 1, 1)] - b_n1 * dP[Index(n - 2, 1)];
            }

            return;
        }

        for (int n = 1; n <= maxDegree; n++)
        {
            int row = Index(n, 0);
            int previousRow = Index(n - 1, 0);
            for (int m = 0; m < n; m++)
            {
                dP[row + m] = (-n * sinPhi * p[row + m] + _c[row + m] * p[previousRow + m]) / cosPhi;
            }

            dP[row + n] = _sectoral[n] * (-sinPhi * p[previousRow + n - 1] + cosPhi * dP[previousRow + n - 1]);
        }
    }

    /// <summary>
    /// The three sums of the gradient of the geopotential in one pass over the table, away from the pole: the doubles
    /// of <see cref="Compute"/> followed by the sums of
    /// <see cref="IO.Astrodynamics.Body.GeopotentialGravitationalField.ComputeGravitationalAcceleration"/> (#956).
    /// </summary>
    /// <remarks>
    /// P̄ row by row (n, then m), each entry by its formula of <see cref="Compute"/> (the column recursion for m ≤ n − 2,
    /// the sub-diagonal for m = n − 1, the sectoral term for m = n), from the same entries, so the same doubles in another
    /// order; dP̄_nm/dφ of the row by the formulas of <see cref="Compute"/>, not stored, only the diagonal dP̄_(n−1)(n−1)
    /// carried to the next row; and the terms of the sums for n ≥ 2 in their order (n, then m) and by their expressions,
    /// so every sum is the same sequence of operations. Only where <see cref="IsNearPole"/> is false: the derivatives of
    /// the pole are those of <see cref="Compute"/>.
    /// </remarks>
    /// <param name="sinPhi">sin(φ), φ the geocentric latitude.</param>
    /// <param name="cosPhi">cos(φ), not near the pole.</param>
    /// <param name="reOverR">The reference radius over the distance, Re / r.</param>
    /// <param name="p">Output: P̄_nm at <see cref="Index"/>(n, m), at least <see cref="Size"/> long.</param>
    /// <param name="c">C̄_nm at <see cref="Index"/>(n, m).</param>
    /// <param name="s">S̄_nm at <see cref="Index"/>(n, m).</param>
    /// <param name="cosMLambda">cos(m λ), m from 0 to the degree.</param>
    /// <param name="sinMLambda">sin(m λ), m from 0 to the degree.</param>
    /// <param name="dVdr">The radial sum, Σ (n + 1) (Re/r)^n P̄_nm (C̄_nm cos mλ + S̄_nm sin mλ).</param>
    /// <param name="dVdPhi">The latitude sum, Σ (Re/r)^n dP̄_nm/dφ (C̄_nm cos mλ + S̄_nm sin mλ).</param>
    /// <param name="dVdLambda">The longitude sum, Σ m (Re/r)^n P̄_nm (S̄_nm cos mλ − C̄_nm sin mλ).</param>
    internal void ComputeGradientSums(double sinPhi, double cosPhi, double reOverR, double[] p, double[] c, double[] s,
        double[] cosMLambda, double[] sinMLambda, out double dVdr, out double dVdPhi, out double dVdLambda)
    {
        int maxDegree = MaxDegree;
        dVdr = 0.0;
        dVdPhi = 0.0;
        dVdLambda = 0.0;
        p[0] = 1.0;

        // dP̄_(n−1)(n−1)/dφ, dP̄_00 = 0 for the first row
        double dPDiagonal = 0.0;
        double reOverRn = 0.0;
        int previousRow = 0;
        int secondPreviousRow = 0;
        for (int n = 1; n <= maxDegree; n++)
        {
            int row = previousRow + n;
            for (int m = 0; m <= n - 2; m++)
            {
                p[row + m] = _a[row + m] * sinPhi * p[previousRow + m] - _b[row + m] * p[secondPreviousRow + m];
            }

            p[row + n - 1] = _subDiagonal[n - 1] * sinPhi * p[previousRow + n - 1];
            p[row + n] = _sectoral[n] * cosPhi * p[previousRow + n - 1];
            double dPnn = _sectoral[n] * (-sinPhi * p[previousRow + n - 1] + cosPhi * dPDiagonal);

            if (n >= 2)
            {
                // (Re/r)^n by a running product (#956, lot 2), applied once per degree to the m sums
                reOverRn = n == 2 ? reOverR * reOverR : reOverRn * reOverR;
                double sr = 0.0;
                double sp = 0.0;
                double sl = 0.0;
                for (int m = 0; m <= n; m++)
                {
                    double Cnm = c[row + m];
                    double Snm = s[row + m];

                    double cosmL = cosMLambda[m];
                    double sinmL = sinMLambda[m];

                    double CcosSplussin = Cnm * cosmL + Snm * sinmL;
                    double ScosmCsin = Snm * cosmL - Cnm * sinmL;

                    double Pnm = p[row + m];
                    double dPnm = m == n
                        ? dPnn
                        : (-n * sinPhi * p[row + m] + _c[row + m] * p[previousRow + m]) / cosPhi;

                    sr += Pnm * CcosSplussin;
                    sp += dPnm * CcosSplussin;
                    sl += m * Pnm * ScosmCsin;
                }

                dVdr += (n + 1) * reOverRn * sr;
                dVdPhi += reOverRn * sp;
                dVdLambda += reOverRn * sl;
            }

            dPDiagonal = dPnn;
            secondPreviousRow = previousRow;
            previousRow = row;
        }
    }
}
