// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.OrbitalParameters;

namespace IO.Astrodynamics.Kernels;

/// <summary>
/// The segments of type 9 an arc of stored states is written as (#915, decided by S. Guillet, 2026-12-07). SPICE's
/// type-9 read (<c>spkr09</c>) interpolates the 8 states of a segment chosen by index around the epoch, the epoch between
/// the middle two (indices j - 4 to j + 3 for an epoch between the states j - 1 and j, shifted to stay inside the
/// segment), not the 8 nearest: beside a dense part of an arc it reads the states of one side and extrapolates them,
/// 2.8 km off SGP4 for the ISS's states every 60 s with a window every 0.1 s. The amplification of the errors of the
/// states by that window is its Lebesgue function, the sum of the absolute values of its Lagrange coefficients, the
/// measure of the stored states' read (#861).
/// </summary>
/// <remarks>
/// <para>
/// An arc whose every window amplifies by at most <see cref="Body.Spacecraft.PropagatedEphemeris.StencilLebesgueBound"/>
/// (32) between its states is one segment, as before: the outputs of every propagation (8.52 at most, over the cases of
/// the arcs' tests) and any grid of one step whose end steps are 0.1 to 1.1 step (12.6). Another is split into runs of
/// consecutive states, each one segment that covers it, two runs sharing the state between them, which SPICE reads in the
/// later segment. A run starts at the end of the previous one and takes the next state as long as every window of the run
/// keeps within the bound; a run of one interval is taken whatever its bound.
/// </para>
/// <para>
/// Beyond its coverage a segment holds guards: the states of the arc outside the run, nearest first, each at least
/// <see cref="GuardSpacingFraction"/> of the run's step at that end from the state before it, as many as the windows of
/// its coverage read (3 on a side, more at an end of the arc, where the windows shift inwards), so that the windows at the
/// ends of a run read its neighbours thinned to its own step: the sparse states that continue a grid across a dense
/// window, a single step between two dense windows read as the grid, where a segment of its two states alone read 3.9 km
/// off. SPICE never reads a guard alone: the coverage of the segment, its summary's interval, is the run.
/// </para>
/// <para>
/// Λ is sampled at the 7 eighths of each interval (within 2.6 % of its maximum over the interval in the configurations
/// measured), in the barycentric form of the Lagrange basis.
/// </para>
/// </remarks>
internal static class SpkSegmentation
{
    /// <summary>
    /// The least spacing of the guards of a run, a fraction of the run's step at that end (#915): 0.9, so that a grid that
    /// continues across a dense window gives its own states whatever the rounding of their epochs (1 and 0.9 read alike
    /// on the ISS's states; 0.5 read 1.6 times as far off beside a dense window not aligned on the grid).
    /// </summary>
    internal const double GuardSpacingFraction = 0.9;

    // The states of SPICE's window, degree 7, and the most guards a side can need (an end of the arc)
    private const int Window = SpkWriter.MaximumDegree + 1;
    private const int MaximumGuards = Window - 1;

    // The interior points of an interval at which Λ is sampled: its eighths
    private const int Samples = 7;

    /// <summary>
    /// The segments of <paramref name="nodes"/>, the states of an arc in strictly increasing epoch order (as the file
    /// holds them, <see cref="SpkWriter.Seconds"/>): one segment of the arc whole, its states the same instance, when every
    /// window of SPICE's read amplifies by at most <paramref name="bound"/>, otherwise one per run, as the class describes.
    /// </summary>
    internal static IReadOnlyList<SpkSegment> Split(StateVector[] nodes, double bound)
    {
        int n = nodes.Length;
        var whole = new SpkSegment(nodes, 0, n - 1);
        if (n <= 2) return [whole];
        var t = new double[n];
        for (int i = 0; i < n; i++) t[i] = SpkWriter.Seconds(nodes[i]);
        if (WithinBound(new Run(t, 0, n - 1, withGuards: false), 1, n - 1, bound)) return [whole];

        var segments = new List<SpkSegment>();
        int s = 0;
        while (s < n - 1)
        {
            int e = s + 1;
            while (e < n - 1)
            {
                // The windows a further state changes: those of the last 8 intervals of the run (the earlier ones read the
                // run's own states, checked when they were the last)
                var run = new Run(t, s, e + 1, withGuards: true);
                if (!WithinBound(run, System.Math.Max(run.FirstIndex + 1, run.LastIndex - Window), run.LastIndex, bound)) break;
                e++;
            }

            segments.Add(new Run(t, s, e, withGuards: true).Segment(nodes));
            s = e;
        }

        return segments.Count == 1 && segments[0].States.Length == n ? [whole] : segments;
    }

    // Whether the windows of the intervals from..to of a run (indices in the run with its guards; interval j between the
    // states j - 1 and j) amplify by at most the bound
    private static bool WithinBound(in Run run, int from, int to, double bound)
    {
        Span<double> window = stackalloc double[Window];
        for (int j = from; j <= to; j++)
        {
            int lo = run.WindowStart(j);
            int count = System.Math.Min(Window, run.Count);
            for (int i = 0; i < count; i++) window[i] = run.Time(lo + i);
            if (LargestLebesgue(window[..count], run.Time(j - 1), run.Time(j)) > bound) return false;
        }

        return true;
    }

    /// <summary>
    /// The largest Lebesgue function of the nodes <paramref name="window"/> at the 7 eighths of the interval
    /// [<paramref name="a"/>, <paramref name="b"/>] between two consecutive nodes: Σ|ℓᵢ(x)| = |Π(x - tₖ)| Σ |wᵢ| / |x - tᵢ|,
    /// wᵢ = 1 / Π_{k≠i}(tᵢ - tₖ), the times taken from <paramref name="a"/>, so that a sample is never a node.
    /// </summary>
    internal static double LargestLebesgue(ReadOnlySpan<double> window, double a, double b)
    {
        int count = window.Length;
        Span<double> nodes = stackalloc double[count];
        Span<double> weights = stackalloc double[count];
        for (int i = 0; i < count; i++) nodes[i] = window[i] - a;
        for (int i = 0; i < count; i++)
        {
            double product = 1.0;
            for (int k = 0; k < count; k++)
            {
                if (k != i) product *= nodes[i] - nodes[k];
            }

            weights[i] = 1.0 / System.Math.Abs(product);
        }

        double h = b - a, largest = 0.0;
        for (int m = 1; m <= Samples; m++)
        {
            double x = h * m / (Samples + 1.0);
            double product = 1.0, sum = 0.0;
            for (int i = 0; i < count; i++)
            {
                double d = x - nodes[i];
                product *= d;
                sum += weights[i] / System.Math.Abs(d);
            }

            largest = System.Math.Max(largest, System.Math.Abs(product) * sum);
        }

        return largest;
    }

    // A run of the arc, its states s..e, with or without its guards, as the indices of a segment: the left guards (nearest
    // last), the run, the right guards
    private readonly struct Run
    {
        private readonly double[] _t;
        private readonly int _s;
        private readonly int[] _left;
        private readonly int[] _right;

        internal Run(double[] t, int s, int e, bool withGuards)
        {
            _t = t;
            _s = s;
            _left = withGuards ? Guards(t, s, -1, t[s + 1] - t[s]) : [];
            _right = withGuards ? Guards(t, e, +1, t[e] - t[e - 1]) : [];
            FirstIndex = _left.Length;
            LastIndex = _left.Length + e - s;
            Count = LastIndex + 1 + _right.Length;
        }

        // The index of the first and the last state of the run, and the count of the states with the guards
        internal int FirstIndex { get; }
        internal int LastIndex { get; }
        internal int Count { get; }

        // The index of the arc's state at the index k of the segment
        private int Node(int k) => k < FirstIndex ? _left[FirstIndex - 1 - k] : k <= LastIndex ? _s + k - FirstIndex : _right[k - LastIndex - 1];

        internal double Time(int k) => _t[Node(k)];

        // The first state of SPICE's window of the interval j: j - 4, shifted to stay inside the segment
        internal int WindowStart(int j) => Count <= Window ? 0 : System.Math.Clamp(j - Window / 2, 0, Count - Window);

        // The segment of the run: the states its windows read, its coverage the run
        internal SpkSegment Segment(StateVector[] nodes)
        {
            int first = WindowStart(FirstIndex + 1);
            int last = WindowStart(LastIndex) + System.Math.Min(Window, Count) - 1;
            var states = new StateVector[last - first + 1];
            for (int k = first; k <= last; k++) states[k - first] = nodes[Node(k)];
            return new SpkSegment(states, FirstIndex - first, LastIndex - first);
        }

        // The guards on one side of a run's end: the states outwards, each at least the fraction of the run's step at that
        // end from the one before it, up to the most a side can need
        private static int[] Guards(double[] t, int end, int direction, double step)
        {
            var guards = new List<int>(MaximumGuards);
            double minimum = GuardSpacingFraction * step;
            double previous = t[end];
            for (int i = end + direction; i >= 0 && i < t.Length && guards.Count < MaximumGuards; i += direction)
            {
                if (System.Math.Abs(t[i] - previous) < minimum) continue;
                guards.Add(i);
                previous = t[i];
            }

            return guards.ToArray();
        }
    }
}
