// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Runtime.CompilerServices;

namespace IO.Astrodynamics.Frames;

/// <summary>
/// The evaluation by table of the arguments of a harmonic series of K fundamental arguments a_k, each term's argument
/// Σ m_k a_k with integer multipliers (#993): once per epoch, cos(m a_k) and sin(m a_k) for every multiplier the series
/// uses, |m| ≤ M_k, from one <see cref="System.Math.SinCos"/> of a_k and the angle-addition recurrence (<see cref="Fill"/>);
/// then the cos and sin of each term as the product of the complex numbers e^{i m a_k} of its non-zero multipliers
/// (<see cref="Term"/>). One SinCos per argument instead of one Sin and one Cos per term, no reduction of the argument;
/// the recurrence loses about m ulps at multiplier m.
/// </summary>
/// <remarks>
/// Immutable once built, so one instance serves every thread: the cos and sin of an epoch live in a span of
/// <see cref="EntryCount"/> doubles the caller gives (stack allocated), never in the instance, each cos followed by its
/// sin.
/// </remarks>
internal sealed class HarmonicTable
{
    private readonly int _argumentCount;
    private readonly int[] _maxMultiplier;
    private readonly int[] _offset; // entry of m = 0 of argument k
    private readonly int[] _factorStart;
    private readonly int[] _factors;

    /// <summary>The number of terms of the series.</summary>
    internal int TermCount { get; }

    /// <summary>The number of doubles of the span <see cref="Fill"/> writes: a cos and a sin per multiplier.</summary>
    internal int EntryCount { get; }

    /// <param name="multipliers">One row of <paramref name="argumentCount"/> integers per term.</param>
    /// <param name="argumentCount">The number K of fundamental arguments.</param>
    internal HarmonicTable(int[] multipliers, int argumentCount)
    {
        _argumentCount = argumentCount;
        TermCount = multipliers.Length / argumentCount;
        _maxMultiplier = new int[argumentCount];
        int factorCount = 0;
        for (int i = 0; i < TermCount; i++)
        {
            for (int k = 0; k < argumentCount; k++)
            {
                int m = multipliers[i * argumentCount + k];
                _maxMultiplier[k] = System.Math.Max(_maxMultiplier[k], System.Math.Abs(m));
                if (m != 0) factorCount++;
            }
        }

        _offset = new int[argumentCount];
        int size = 0;
        for (int k = 0; k < argumentCount; k++)
        {
            _offset[k] = size + _maxMultiplier[k];
            size += 2 * _maxMultiplier[k] + 1;
        }

        EntryCount = 2 * size;

        _factorStart = new int[TermCount + 1];
        _factors = new int[factorCount];
        int f = 0;
        for (int i = 0; i < TermCount; i++)
        {
            _factorStart[i] = f;
            for (int k = 0; k < argumentCount; k++)
            {
                int m = multipliers[i * argumentCount + k];
                if (m != 0) _factors[f++] = 2 * (_offset[k] + m);
            }
        }

        _factorStart[TermCount] = f;
    }

    /// <summary>Writes cos(m a_k) and sin(m a_k) for every multiplier m of the table.</summary>
    /// <param name="arguments">The K fundamental arguments, in radians.</param>
    /// <param name="harmonics">The cosines and sines, <see cref="EntryCount"/> doubles, each cos followed by its sin.</param>
    internal void Fill(ReadOnlySpan<double> arguments, Span<double> harmonics)
    {
        for (int k = 0; k < _argumentCount; k++)
        {
            int o = 2 * _offset[k];
            int max = _maxMultiplier[k];
            harmonics[o] = 1.0;
            harmonics[o + 1] = 0.0;
            if (max == 0) continue;
            var (s1, c1) = System.Math.SinCos(arguments[k]);
            double c = c1, s = s1;
            for (int m = 1; m <= max; m++)
            {
                if (m > 1)
                {
                    double cm = c * c1 - s * s1;
                    s = s * c1 + c * s1;
                    c = cm;
                }

                harmonics[o + 2 * m] = c;
                harmonics[o + 2 * m + 1] = s;
                harmonics[o - 2 * m] = c;
                harmonics[o - 2 * m + 1] = -s;
            }
        }
    }

    /// <summary>The cos and sin of the argument of a term, from the span <see cref="Fill"/> wrote.</summary>
    /// <param name="term">The index of the term, in the order of the multipliers.</param>
    /// <param name="harmonics">The cosines and sines <see cref="Fill"/> wrote.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal (double cos, double sin) Term(int term, ReadOnlySpan<double> harmonics)
    {
        int f = _factorStart[term];
        int end = _factorStart[term + 1];
        if (f == end) return (1.0, 0.0);
        int e = _factors[f];
        double c = harmonics[e], s = harmonics[e + 1];
        for (f++; f < end; f++)
        {
            e = _factors[f];
            double ce = harmonics[e], se = harmonics[e + 1];
            double cn = c * ce - s * se;
            s = s * ce + c * se;
            c = cn;
        }

        return (c, s);
    }
}
