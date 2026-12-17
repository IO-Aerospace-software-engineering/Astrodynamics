// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Threading;

namespace IO.Astrodynamics.Frames;

/// <summary>
/// The CIP X, Y and the CIO locator s of IAU 2006/2000A (<see cref="Iau2006Model.CipXY2000A"/>,
/// <see cref="Iau2006Model.CioLocator"/>) interpolated from nodes at fixed absolute epochs (#1018): t_k = k Δ Julian
/// centuries TT since J2000, Δ = 3 h, the 8 nodes k₀ − 3 to k₀ + 4 around t (k₀ = ⌊t / Δ⌋) by Lagrange's polynomial. The
/// value at an epoch depends on the epoch alone, never on the reads before it.
/// </summary>
/// <remarks>
/// <para>
/// Within 6.9e-18 rad (X), 3.4e-16 rad (Y) and 5.0e-19 rad (s) of the direct series from 1990 to 2040 (<c>CipNodesTests</c>):
/// the difference in Y is the rounding of the series itself, the same with nodes 1.5 h or 45 min apart, while X shows the
/// truncation of the polynomial; the shortest terms of the series, 4.7 days and more, are resolved far below it. A read
/// costs the 8 Lagrange weights and three sums, about 0.2 µs, and the series, about 10 µs a node, is evaluated for the
/// nodes a window adds, 8 of them every 24 h of a sequence of epochs.
/// </para>
/// <para>
/// One instance per frame instance: the window of nodes, 16 of them, is an immutable object replaced as a whole by
/// <see cref="Volatile"/> publication, as <c>Frame.LastOrientation</c> (#541), so reads from any thread see a complete window;
/// two threads that move it at once compute the same nodes, and the last one published stays.
/// </para>
/// </remarks>
internal sealed class CipNodes
{
    /// <summary>The spacing of the nodes, 3 h, in Julian centuries.</summary>
    internal const double Spacing = 3.0 / 24.0 / 36525.0;

    // The nodes the interpolation reads around t: k₀ − 3 to k₀ + 4
    private const int Before = 3;
    private const int Order = 8;

    // The nodes a window holds: those of two neighbouring intervals' stencils and more, so a sequential read moves it once
    // every WindowSize - Order + 1 nodes
    private const int WindowSize = 16;

    private sealed class Window
    {
        internal readonly long First;
        internal readonly double[] X = new double[WindowSize];
        internal readonly double[] Y = new double[WindowSize];
        internal readonly double[] S = new double[WindowSize];

        internal Window(long first, Window previous)
        {
            First = first;
            for (int i = 0; i < WindowSize; i++)
            {
                long k = first + i;
                long j = previous == null ? -1 : k - previous.First;
                if (j >= 0 && j < WindowSize)
                {
                    // A node the previous window holds: the same doubles
                    X[i] = previous.X[j];
                    Y[i] = previous.Y[j];
                    S[i] = previous.S[j];
                    continue;
                }

                double t = k * Spacing;
                var (x, y) = Iau2006Model.CipXY2000A(t);
                X[i] = x;
                Y[i] = y;
                S[i] = Iau2006Model.CioLocator(t, x, y);
            }
        }
    }

    // The 8 Lagrange denominators of equally spaced nodes 0 to 7: Π_{j≠i} (i − j)
    private static readonly double[] Denominators = BuildDenominators();

    private Window _window;

    private static double[] BuildDenominators()
    {
        var d = new double[Order];
        for (int i = 0; i < Order; i++)
        {
            double p = 1.0;
            for (int j = 0; j < Order; j++)
            {
                if (j != i)
                {
                    p *= i - j;
                }
            }

            d[i] = p;
        }

        return d;
    }

    /// <summary>
    /// X, Y and s at <paramref name="t"/>, interpolated from the nodes.
    /// </summary>
    /// <param name="t">Julian centuries TT since J2000.0.</param>
    internal (double X, double Y, double S) At(double t)
    {
        double position = t / Spacing;
        long k0 = (long)System.Math.Floor(position);
        long first = k0 - Before;
        var window = Volatile.Read(ref _window);
        if (window == null || first < window.First || first + Order > window.First + WindowSize)
        {
            // Centre the stencil of t in the new window, keeping the nodes the old one shares
            window = new Window(first - (WindowSize - Order) / 2, window);
            Volatile.Write(ref _window, window);
        }

        // u: the position of t from the first node of the stencil, in [Before, Before + 1)
        double u = position - first;
        int offset = (int)(first - window.First);

        // Lagrange's weights, the product of (u − j) over j ≠ i, divided by Π (i − j); an exact node gives its value
        Span<double> numerators = stackalloc double[Order];
        double x = 0.0, y = 0.0, s = 0.0;
        for (int i = 0; i < Order; i++)
        {
            double p = 1.0;
            for (int j = 0; j < Order; j++)
            {
                if (j != i)
                {
                    p *= u - j;
                }
            }

            double w = p / Denominators[i];
            x += w * window.X[offset + i];
            y += w * window.Y[offset + i];
            s += w * window.S[offset + i];
        }

        return (x, y, s);
    }
}
