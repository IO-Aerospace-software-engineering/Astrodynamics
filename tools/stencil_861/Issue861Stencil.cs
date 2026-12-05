// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
// Prototype of the design of #861 (not the fix): the stencil of a read of the stored states beside a window of a much
// shorter step. The library is unchanged; the variants of the stencil are copies of Lagrange.InterpolateSorted with a
// rule added, and V0 is checked bit for bit against the library on every read.

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Tests.Prototypes;

using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>The variants of the stencil measured by the design of #861.</summary>
internal enum Trigger
{
    /// <summary>The read of 11.2.0: the 8 nearest, #742's thinning.</summary>
    Current,

    /// <summary>The prototype of the triage: a side of the 8 nearest (before the thinning) with fewer than m states while
    /// the arc holds m on it.</summary>
    SidesBeforeThinning,

    /// <summary>A side of the read's own stencil (after the thinning) with fewer than m nodes while the merge did not reach
    /// the end of the arc on that side.</summary>
    SidesAfterThinning,

    /// <summary>The Lebesgue function of the read's stencil (Σ|ℓ_i(t)|) above a bound.</summary>
    Lebesgue,

    /// <summary>SidesAfterThinning, the balanced stencil kept only when its Lebesgue function is smaller.</summary>
    SidesGuarded,

    /// <summary>The Lebesgue trigger; the balanced stencil of the smallest beta of 1/8, 1/4, 1/2 whose Lebesgue function is
    /// within the bound, else the one of the smallest Lebesgue function.</summary>
    LebesgueAdaptive,
}

internal sealed record Variant(string Name, Trigger Trigger, int M = 3, double Beta = 0.2, double LebesgueBound = 64.0, int PerSide = 4, bool InsideOnly = false)
{
    public override string ToString() => Name;
}

internal static class Stencil861
{
    internal const int K = 8;
    internal const double F = 0.05;

    internal static double Gap(StateVector a, StateVector b) => System.Math.Abs((b.Epoch - a.Epoch).TotalSeconds);

    internal static double Distance(StateVector sv, in Time date) => System.Math.Abs((sv.Epoch - date).TotalSeconds);

    internal static int LowerBound(IReadOnlyList<StateVector> sorted, in Time date)
    {
        int lo = 0, hi = sorted.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (sorted[mid].Epoch < date) lo = mid + 1;
            else hi = mid;
        }

        return lo;
    }

    // The stencil of 11.2.0 (InterpolateSorted with the fraction), and the frontiers of the merge that built it: left the
    // last state before the date not examined (-1 when every one was), right the first state after it not examined (count
    // when every one was); thinned when #742's rule left a state out; nearest the stencil before the thinning
    internal static int Current(IReadOnlyList<StateVector> sorted, in Time date, int k, double f, Span<int> stencil, Span<int> nearest, out int n0,
        out int left, out int right, out double minimum, out bool thinned)
    {
        int count = sorted.Count;
        int lo = LowerBound(sorted, date);
        int n = 0;
        left = lo - 1;
        right = lo;
        while (n < k && (left >= 0 || right < count))
        {
            if (right >= count || (left >= 0 && Distance(sorted[left], date) <= Distance(sorted[right], date))) nearest[n++] = left--;
            else nearest[n++] = right++;
        }

        n0 = n;
        nearest[..n].CopyTo(stencil);
        minimum = 0.0;
        thinned = false;
        if (f > 0.0 && n > 2)
        {
            minimum = f * Gap(sorted[left + 1], sorted[right - 1]) / (n - 1);
            for (int i = left + 1; i < right - 1; i++)
            {
                if (Gap(sorted[i], sorted[i + 1]) < minimum)
                {
                    thinned = true;
                    return Spaced(sorted, date, lo, k, minimum, stencil, out left, out right);
                }
            }
        }

        return n;
    }

    private static int Spaced(IReadOnlyList<StateVector> sorted, in Time date, int lo, int k, double minimum, Span<int> stencil, out int left, out int right)
    {
        int count = sorted.Count;
        left = lo - 1;
        right = lo;
        int n = 0;
        while (n < k && (left >= 0 || right < count))
        {
            int candidate;
            if (right >= count || (left >= 0 && Distance(sorted[left], date) <= Distance(sorted[right], date))) candidate = left--;
            else candidate = right++;
            bool spaced = true;
            for (int i = 0; i < n; i++)
            {
                if (Gap(sorted[stencil[i]], sorted[candidate]) < minimum)
                {
                    spaced = false;
                    break;
                }
            }

            if (spaced) stencil[n++] = candidate;
        }

        return n;
    }

    // The balanced stencil: on each side of the date, walking outwards from the nearest state, each node at least
    // max(minimum, beta × its distance to the date) from the node before it on its side (the first node of the farther side
    // at least minimum from the first of the nearer, #742's rule across the date); perSide nodes of each side, the other
    // side filling a side that has fewer, ordered by distance (the earlier first at equal distances), as the merge orders
    // them
    internal static int Balanced(IReadOnlyList<StateVector> sorted, in Time date, int k, int perSide, double beta, double minimum, Span<int> stencil,
        out int scanned)
    {
        int count = sorted.Count;
        int lo = LowerBound(sorted, date);
        Span<int> l = stackalloc int[k];
        Span<int> r = stackalloc int[k];
        scanned = 0;
        bool leftNearer = lo - 1 >= 0 && (lo >= count || Distance(sorted[lo - 1], date) <= Distance(sorted[lo], date));
        int nl, nr;
        if (leftNearer)
        {
            nl = Side(sorted, date, lo - 1, -1, k, beta, minimum, -1, l, ref scanned);
            nr = Side(sorted, date, lo, +1, k, beta, minimum, nl > 0 ? l[0] : -1, r, ref scanned);
        }
        else
        {
            nr = Side(sorted, date, lo, +1, k, beta, minimum, -1, r, ref scanned);
            nl = Side(sorted, date, lo - 1, -1, k, beta, minimum, nr > 0 ? r[0] : -1, l, ref scanned);
        }

        int tl = System.Math.Min(nl, perSide), tr = System.Math.Min(nr, perSide);
        int rest = k - tl - tr;
        int add = System.Math.Min(nl - tl, rest);
        tl += add;
        rest -= add;
        tr += System.Math.Min(nr - tr, rest);

        int n = 0, i = 0, j = 0;
        while (i < tl || j < tr)
        {
            if (j >= tr || (i < tl && Distance(sorted[l[i]], date) <= Distance(sorted[r[j]], date))) stencil[n++] = l[i++];
            else stencil[n++] = r[j++];
        }

        return n;
    }

    // The nodes of one side, outwards from start by dir: each the first state at least max(minimum, beta × its distance)
    // from the node before it on the side, found by a binary search of that monotone condition; the first one at least
    // minimum from other (the first node of the nearer side) when given
    private static int Side(IReadOnlyList<StateVector> sorted, in Time date, int start, int dir, int k, double beta, double minimum, int other,
        Span<int> nodes, ref int scanned)
    {
        int count = sorted.Count;
        int n = 0;
        int j = start;
        while (n < k && j >= 0 && j < count)
        {
            int previous = n > 0 ? nodes[n - 1] : other;
            if (previous < 0)
            {
                nodes[n++] = j;
                j += dir;
                continue;
            }

            double bound = n > 0 ? beta : 0.0;
            var p = sorted[previous];
            var d = date;
            bool Accepts(int index) => Gap(p, sorted[index]) >= System.Math.Max(minimum, bound * Distance(sorted[index], d));
            scanned++;
            if (Accepts(j))
            {
                nodes[n++] = j;
                j += dir;
                continue;
            }

            // The first accepted index beyond j, outwards
            int a = j, b = dir > 0 ? count - 1 : 0;
            if (!Accepts(b)) break;
            while (a != b)
            {
                scanned++;
                int mid = dir > 0 ? (a + b) >> 1 : (a + b + 1) >> 1;
                if (Accepts(mid)) b = mid;
                else a = mid + dir;
            }

            nodes[n++] = a;
            j = a + dir;
        }

        return n;
    }

    // The Lagrange polynomial of InterpolateNearest, bit for bit
    internal static StateVector Evaluate(IReadOnlyList<StateVector> states, ReadOnlySpan<int> order, in Time date)
    {
        int n = order.Length;
        var first = states[order[0]];
        Span<double> t = stackalloc double[n];
        for (int i = 0; i < n; i++) t[i] = (states[order[i]].Epoch - first.Epoch).TotalSeconds;
        double tTarget = (date - first.Epoch).TotalSeconds;
        for (int i = 0; i < n; i++)
        {
            if (System.Math.Abs(t[i] - tTarget) < 1e-9) return states[order[i]];
        }

        Span<double> L = stackalloc double[n];
        for (int i = 0; i < n; i++)
        {
            L[i] = 1.0;
            for (int j = 0; j < n; j++)
            {
                if (i != j)
                {
                    double denominator = t[i] - t[j];
                    if (System.Math.Abs(denominator) > 1e-10) L[i] *= (tTarget - t[j]) / denominator;
                }
            }
        }

        Vector3 position = new Vector3(0, 0, 0);
        Vector3 velocity = new Vector3(0, 0, 0);
        for (int i = 0; i < n; i++)
        {
            var state = states[order[i]];
            position += state.Position * L[i];
            velocity += state.Velocity * L[i];
        }

        return new StateVector(position, velocity, first.Observer, date, first.Frame);
    }

    // The production shape of the rule: the coefficients of Evaluate, their absolute sum on the way; the balanced stencil
    // only when that sum exceeds the bound inside the arc and the balanced one's is smaller
    internal static StateVector Fused(IReadOnlyList<StateVector> sorted, in Time date, double bound, double beta)
    {
        Span<int> s1 = stackalloc int[K];
        Span<int> s0 = stackalloc int[K];
        int n1 = Current(sorted, date, K, F, s1, s0, out _, out _, out _, out double minimum, out _);
        var current = s1[..n1];
        int n = current.Length;
        var first = sorted[current[0]];
        Span<double> t = stackalloc double[n];
        for (int i = 0; i < n; i++) t[i] = (sorted[current[i]].Epoch - first.Epoch).TotalSeconds;
        double tTarget = (date - first.Epoch).TotalSeconds;
        for (int i = 0; i < n; i++)
        {
            if (System.Math.Abs(t[i] - tTarget) < 1e-9) return sorted[current[i]];
        }

        Span<double> L = stackalloc double[n];
        double lebesgue = 0.0;
        for (int i = 0; i < n; i++)
        {
            L[i] = 1.0;
            for (int j = 0; j < n; j++)
            {
                if (i != j)
                {
                    double denominator = t[i] - t[j];
                    if (System.Math.Abs(denominator) > 1e-10) L[i] *= (tTarget - t[j]) / denominator;
                }
            }

            lebesgue += System.Math.Abs(L[i]);
        }

        if (lebesgue > bound && sorted[0].Epoch < date && date < sorted[sorted.Count - 1].Epoch)
        {
            Span<int> b = stackalloc int[K];
            int nb = Balanced(sorted, date, K, 4, beta, minimum, b, out _);
            if (Lebesgue(sorted, b[..nb], date) < lebesgue) return Evaluate(sorted, b[..nb], date);
        }

        Vector3 position = new Vector3(0, 0, 0);
        Vector3 velocity = new Vector3(0, 0, 0);
        for (int i = 0; i < n; i++)
        {
            var state = sorted[current[i]];
            position += state.Position * L[i];
            velocity += state.Velocity * L[i];
        }

        return new StateVector(position, velocity, first.Observer, date, first.Frame);
    }

    // The Lebesgue function of a stencil at the date, Σ|ℓ_i|, in the arithmetic of Evaluate; 1 at a node
    internal static double Lebesgue(IReadOnlyList<StateVector> states, ReadOnlySpan<int> order, in Time date)
    {
        int n = order.Length;
        var first = states[order[0]];
        Span<double> t = stackalloc double[n];
        for (int i = 0; i < n; i++) t[i] = (states[order[i]].Epoch - first.Epoch).TotalSeconds;
        double tTarget = (date - first.Epoch).TotalSeconds;
        for (int i = 0; i < n; i++)
        {
            if (System.Math.Abs(t[i] - tTarget) < 1e-9) return 1.0;
        }

        double sum = 0.0;
        for (int i = 0; i < n; i++)
        {
            double li = 1.0;
            for (int j = 0; j < n; j++)
            {
                if (i != j)
                {
                    double denominator = t[i] - t[j];
                    if (System.Math.Abs(denominator) > 1e-10) li *= (tTarget - t[j]) / denominator;
                }
            }

            sum += System.Math.Abs(li);
        }

        return sum;
    }

    internal readonly record struct Read(StateVector State, bool Triggered, bool Changed, double Lebesgue, double LebesgueCurrent, int Scanned);

    /// <summary>A read by a variant; Changed when its stencil is not that of 11.2.0 (as a sequence).</summary>
    internal static Read Interpolate(IReadOnlyList<StateVector> sorted, in Time date, Variant v)
    {
        Span<int> s1 = stackalloc int[K];
        Span<int> s0 = stackalloc int[K];
        int n1 = Current(sorted, date, K, F, s1, s0, out int n0, out int left, out int right, out double minimum, out _);
        var current = s1[..n1];
        double lc = double.NaN;
        bool trigger = false;
        int count = sorted.Count;
        bool inside = sorted[0].Epoch < date && date < sorted[count - 1].Epoch;
        if (v.InsideOnly && !inside && v.Trigger != Trigger.Current)
            return new Read(Evaluate(sorted, current, date), false, false, double.NaN, double.NaN, 0);
        switch (v.Trigger)
        {
            case Trigger.Current:
                return new Read(Evaluate(sorted, current, date), false, false, double.NaN, double.NaN, 0);
            case Trigger.SidesBeforeThinning:
            {
                int lo = LowerBound(sorted, date);
                int before = lo, after = count - lo - (lo < count && sorted[lo].Epoch == date ? 1 : 0);
                CountSides(sorted, s0[..n0], date, out int l0, out int r0);
                trigger = l0 < v.M && before >= v.M || r0 < v.M && after >= v.M;
                break;
            }
            case Trigger.SidesAfterThinning:
            case Trigger.SidesGuarded:
            {
                CountSides(sorted, current, date, out int l1, out int r1);
                trigger = l1 < v.M && left >= 0 || r1 < v.M && right < count;
                break;
            }
            case Trigger.Lebesgue:
            case Trigger.LebesgueAdaptive:
                lc = Lebesgue(sorted, current, date);
                trigger = lc > v.LebesgueBound;
                break;
        }

        if (trigger && v.Trigger == Trigger.LebesgueAdaptive)
        {
            Span<int> best = stackalloc int[K];
            Span<int> trial = stackalloc int[K];
            int nBest = 0, total = 0;
            double lBest = lc;
            foreach (double beta in new[] { 0.125, 0.25, 0.5 })
            {
                int nt = Balanced(sorted, date, K, v.PerSide, beta, minimum, trial, out int sc);
                total += sc;
                double lt = Lebesgue(sorted, trial[..nt], date);
                if (lt < lBest)
                {
                    lBest = lt;
                    trial[..nt].CopyTo(best);
                    nBest = nt;
                }

                if (lt <= v.LebesgueBound) break;
            }

            if (nBest == 0) return new Read(Evaluate(sorted, current, date), true, false, lc, lc, total);
            return new Read(Evaluate(sorted, best[..nBest], date), true, !best[..nBest].SequenceEqual(current), lBest, lc, total);
        }

        if (!trigger) return new Read(Evaluate(sorted, current, date), false, false, lc, lc, 0);
        Span<int> b = stackalloc int[K];
        int nb = Balanced(sorted, date, K, v.PerSide, v.Beta, minimum, b, out int scanned);
        var balanced = b[..nb];
        if (v.Trigger is Trigger.Lebesgue or Trigger.SidesGuarded)
        {
            if (double.IsNaN(lc)) lc = Lebesgue(sorted, current, date);
            double lb = Lebesgue(sorted, balanced, date);
            if (!(lb < lc)) return new Read(Evaluate(sorted, current, date), true, false, lc, lc, scanned);
            return new Read(Evaluate(sorted, balanced, date), true, !balanced.SequenceEqual(current), lb, lc, scanned);
        }

        return new Read(Evaluate(sorted, balanced, date), true, !balanced.SequenceEqual(current), double.NaN, lc, scanned);
    }

    internal static void CountSides(IReadOnlyList<StateVector> sorted, ReadOnlySpan<int> stencil, in Time date, out int before, out int after)
    {
        before = after = 0;
        foreach (int i in stencil)
        {
            if (sorted[i].Epoch < date) before++;
            else if (sorted[i].Epoch > date) after++;
        }
    }

    internal static bool SameBits(StateVector a, StateVector b) => a.Position == b.Position && a.Velocity == b.Velocity;
}
