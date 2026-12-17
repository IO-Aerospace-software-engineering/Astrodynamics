namespace IersRotationCost;

/// <summary>
/// The cheap evaluation of the cos and sin of the arguments of a series of K fundamental arguments (the speed-up of the
/// "table" options): once per epoch, cos(m a_k) and sin(m a_k) for every multiplier m the series uses, |m| ≤ M_k, from one
/// <see cref="Math.SinCos"/> of a_k and the angle-addition recurrence; then each term's cos and sin as the product of the
/// complex numbers e^{i m a_k} of its non-zero multipliers. One SinCos per argument instead of one Sin and one Cos per term;
/// the recurrence loses about m ulps at multiplier m, far below what is measured (see README.md).
/// </summary>
/// <remarks>Holds its scratch: one instance per thread.</remarks>
internal sealed class HarmonicTable
{
    private readonly int _argumentCount;
    private readonly int[] _maxMultiplier;
    private readonly int[] _offset; // entry of m = 0 of argument k
    private readonly double[] _cos;
    private readonly double[] _sin;
    private readonly int[] _factorStart;
    private readonly int[] _factors;

    internal int TermCount { get; }

    /// <param name="multipliers">One row of <paramref name="argumentCount"/> integers per term.</param>
    /// <param name="argumentCount">K.</param>
    internal HarmonicTable(int[] multipliers, int argumentCount)
    {
        _argumentCount = argumentCount;
        TermCount = multipliers.Length / argumentCount;
        _maxMultiplier = new int[argumentCount];
        for (int i = 0; i < TermCount; i++)
            for (int k = 0; k < argumentCount; k++)
                _maxMultiplier[k] = Math.Max(_maxMultiplier[k], Math.Abs(multipliers[i * argumentCount + k]));

        _offset = new int[argumentCount];
        int size = 0;
        for (int k = 0; k < argumentCount; k++)
        {
            _offset[k] = size + _maxMultiplier[k];
            size += 2 * _maxMultiplier[k] + 1;
        }
        _cos = new double[size];
        _sin = new double[size];

        _factorStart = new int[TermCount + 1];
        var factors = new List<int>();
        for (int i = 0; i < TermCount; i++)
        {
            _factorStart[i] = factors.Count;
            for (int k = 0; k < argumentCount; k++)
            {
                int m = multipliers[i * argumentCount + k];
                if (m != 0) factors.Add(_offset[k] + m);
            }
        }
        _factorStart[TermCount] = factors.Count;
        _factors = factors.ToArray();
    }

    internal int EntryCount => _cos.Length;

    internal double MeanFactors => (double)_factors.Length / TermCount;

    /// <summary>cos(m a_k), sin(m a_k) for every m of the table.</summary>
    internal void Fill(ReadOnlySpan<double> arguments)
    {
        double[] c = _cos, s = _sin;
        for (int k = 0; k < _argumentCount; k++)
        {
            int o = _offset[k];
            int max = _maxMultiplier[k];
            c[o] = 1.0;
            s[o] = 0.0;
            if (max == 0) continue;
            var (s1, c1) = Math.SinCos(arguments[k]);
            c[o + 1] = c1;
            s[o + 1] = s1;
            c[o - 1] = c1;
            s[o - 1] = -s1;
            for (int m = 2; m <= max; m++)
            {
                double cm = c[o + m - 1] * c1 - s[o + m - 1] * s1;
                double sm = s[o + m - 1] * c1 + c[o + m - 1] * s1;
                c[o + m] = cm;
                s[o + m] = sm;
                c[o - m] = cm;
                s[o - m] = -sm;
            }
        }
    }

    /// <summary>The cos and sin of the argument of term <paramref name="term"/>.</summary>
    internal (double cos, double sin) Term(int term)
    {
        int f = _factorStart[term];
        int end = _factorStart[term + 1];
        if (f == end) return (1.0, 0.0);
        int e = _factors[f];
        double c = _cos[e], s = _sin[e];
        for (f++; f < end; f++)
        {
            e = _factors[f];
            double ce = _cos[e], se = _sin[e];
            double cn = c * ce - s * se;
            s = s * ce + c * se;
            c = cn;
        }
        return (c, s);
    }
}
