// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Propagator.Integrators;

namespace IO.Astrodynamics.Propagator.Variational;

/// <summary>
/// The continuous extension of Y = [Φ | Ψ] and Q over one accepted step (#970,
/// <see cref="VariationalEquations.Extend"/>): the columns r₂ to r₈ of the DOPRI form of
/// <see cref="RK78ContinuousExtension"/>, r₁ following from the values at the ends of the step. Immutable, computed once
/// at the first variational read inside the step and published to its segment.
/// </summary>
internal sealed class VariationalStepExtension
{
    /// <summary>The columns stored: r₂ to r₈.</summary>
    internal const int StoredColumns = 7;

    private readonly double[] _y;
    private readonly double[] _q;

    internal VariationalStepExtension(int yLength, double[] y, int qLength, double[] q)
    {
        YLength = yLength;
        QLength = qLength;
        _y = y;
        _q = q;
    }

    internal int YLength { get; }

    internal int QLength { get; }

    /// <summary>Y at θ ∈ [0, 1] of the step from <paramref name="y0"/> to <paramref name="y1"/>.</summary>
    internal void EvaluateY(double theta, ReadOnlySpan<double> y0, ReadOnlySpan<double> y1, Span<double> y) =>
        Evaluate(theta, _y, YLength, y0, y1, y);

    /// <summary>Q at θ ∈ [0, 1] of the step; nothing without process noise.</summary>
    internal void EvaluateQ(double theta, ReadOnlySpan<double> q0, ReadOnlySpan<double> q1, Span<double> q)
    {
        if (QLength > 0)
        {
            Evaluate(theta, _q, QLength, q0, q1, q);
        }
    }

    // The Horner form of RK78ContinuousExtension.Evaluate, element by element
    private static void Evaluate(double theta, double[] columns, int length, ReadOnlySpan<double> y0,
        ReadOnlySpan<double> y1, Span<double> y)
    {
        double rest = 1.0 - theta;
        for (int e = 0; e < length; e++)
        {
            double value = columns[5 * length + e] + columns[6 * length + e] * rest; // r7 + r8 θ̄
            value = columns[4 * length + e] + value * theta; // r6
            value = columns[3 * length + e] + value * rest; // r5
            value = columns[2 * length + e] + value * theta; // r4
            value = columns[length + e] + value * rest; // r3
            value = columns[e] + value * theta; // r2
            value = (y1[e] - y0[e]) + value * rest; // r1
            y[e] = y0[e] + value * theta;
        }
    }
}
