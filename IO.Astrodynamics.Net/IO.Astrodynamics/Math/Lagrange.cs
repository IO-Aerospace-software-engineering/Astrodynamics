using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.TimeSystem;
using StateVector = IO.Astrodynamics.OrbitalParameters.StateVector;

namespace IO.Astrodynamics.Math
{
    public static class Lagrange
    {
        // The largest stencil whose indices, times and coefficients are kept on the stack; a larger one on the heap
        private const int StackStencilLength = 16;

        /// <summary>
        /// Interpolates a value using Lagrange interpolation.
        /// </summary>
        /// <param name="data">An array of tuples containing x and y values.</param>
        /// <param name="idx">The x value at which to interpolate the y value.</param>
        /// <returns>The interpolated y value at the given x value.</returns>
        public static double Interpolate((double x, double y)[] data, double idx)
        {
            int n = data.Length;
            double result = 0; // Initialize result

            for (int i = 0; i < n; i++)
            {
                // Compute individual terms of above formula
                double term = data[i].y;
                for (int j = 0; j < n; j++)
                {
                    if (j != i)
                        term = term * (idx - data[j].x) / (data[i].x - data[j].x);
                }

                // Add current term to result
                result += term;
            }

            return result;
        }

        private static List<StateVector> GetNearestStateVectors(StateVector[] stateVectors, Time targetDate, int k)
        {
            return stateVectors.OrderBy(sv => System.Math.Abs((sv.Epoch - targetDate).TotalSeconds))
                .Take(k)
                .ToList();
        }

        /// <summary>
        /// Interpolates the state vector at a given epoch using Lagrange interpolation.
        /// </summary>
        /// <param name="stateVectors">Array of state vectors to interpolate from.</param>
        /// <param name="epoch">The epoch at which to interpolate the state vector.</param>
        /// <param name="k">The number of states of the polynomial, the nearest to <paramref name="epoch"/>.</param>
        /// <returns>The interpolated state vector at the given epoch.</returns>
        /// <remarks>
        /// The result is the polynomial through the <paramref name="k"/> states nearest to <paramref name="epoch"/>, every one
        /// of them a node, whatever their spacing. Two nodes δ apart, among nodes about h apart, make Lagrange basis
        /// polynomials of the order of h/δ, which amplify the error of each state: with the ISS's SGP4 states every 60 s and
        /// one more 11 ticks after the last, a read over the last 120 s is 5.1e3 m off SGP4, where 8.7e-4 m without it
        /// (#859). Give spaced states: the library's reads of stored states (the propagated states of a spacecraft, the
        /// states of a <see cref="DataProvider.MemoryDataProvider"/>) leave out the farther state of such a pair (#742), and read
        /// a balanced stencil where the nearest states, all on one side of the epoch beside states of a much shorter step,
        /// amplify the errors of the states by more than 32 (#861); this method keeps the k nearest.
        /// </remarks>
        public static StateVector Interpolate(StateVector[] stateVectors, Time epoch, int k = 8)
        {
            // Obtenir les k points les plus proches
            List<StateVector> nearestStateVectors = GetNearestStateVectors(stateVectors, epoch, k);
            return InterpolateNearest(nearestStateVectors, epoch);
        }

        /// <summary>
        /// <see cref="Interpolate(StateVector[], Time, int)"/> over states already in strictly increasing epoch order, without
        /// sorting them: the <paramref name="k"/> nearest are found by a binary search and a merge outwards, in the order the
        /// stable sort by distance gives them (the earlier state first at equal distances), so that the result is bit for bit
        /// that of <see cref="Interpolate(StateVector[], Time, int)"/> on the same states (#522, #540), unless two of them are
        /// nearer each other than <paramref name="spacingFraction"/> of their mean spacing (#742).
        /// </summary>
        /// <remarks>
        /// The stencil keeps its nodes at least <paramref name="spacingFraction"/> times h apart, h the mean spacing of the
        /// <paramref name="k"/> nearest states (the span of their epochs over k − 1): taken in the order of their distance
        /// to <paramref name="date"/>, a state nearer than that to a state already taken is skipped, and the next one
        /// outwards taken in its place, so that of a near-coincident pair the state farther from the date is skipped. Two
        /// nodes δ apart make Lagrange basis polynomials of the order of h/δ, which amplify the error of each state (#742:
        /// the tick of the epoch of an SGP4 state, about 0.77 mm at 7.7 km/s, made a read 4.9 km off with two states 11
        /// ticks apart, read every 15 s over the last 90 s; 5.1 km every second over the last 120 s). When no two consecutive states of the <paramref name="k"/> nearest are that near, none is skipped:
        /// the read is bit for bit the former one. The state at <paramref name="date"/>, when one is stored there, is the
        /// first taken and the one returned.
        /// <para>
        /// A read strictly inside the states (after the first, before the last) whose stencil amplifies the errors of its
        /// states by more than <paramref name="lebesgueBound"/> reads a balanced stencil instead (#861, decided by S. Guillet,
        /// 2026-12-05). The amplification is the Lebesgue function of the stencil at the date, Λ = Σ|ℓᵢ|, the sum of the
        /// absolute values of the Lagrange coefficients the read computes anyway: two nodes δ apart at a distance d make ℓ of
        /// the order of d/δ (#742), a cluster of span s at a distance d of the order of (d/s)⁷, and a read beside a window of
        /// a much shorter step, whose k nearest states all lie in the window on one side of it, extrapolates them (the ISS's
        /// SGP4 states every 60 s with a window every 0.1 s: Λ = 4.8e15, 5.1e11 m off SGP4). The balanced stencil takes
        /// k / 2 states on each side of the date, the other side filling a side that has fewer: walking outwards, each the
        /// first state at least max(m, β d) from the node before it on its side, d its distance to the date and m the
        /// minimum distance of the rule above (the first node of the farther side at least m from the first of the nearer),
        /// found by a binary search; the nodes ordered by distance, the earlier first at equal distances. β is the smallest of
        /// 1/8, 1/4 and 1/2 whose stencil's Λ is within the bound; when none is, the stencil of the least Λ is read, and the
        /// k nearest when they have the least. Where Λ is within the bound, or the date is outside the states (the light-time
        /// margin of the stored states, decision 85 of #668), the read is the former one, operation for operation: the
        /// absolute sum changes no coefficient.
        /// </para>
        /// </remarks>
        /// <param name="sorted">The states, in strictly increasing epoch order; at least one.</param>
        /// <param name="date">The epoch of the interpolation.</param>
        /// <param name="k">The number of states of the polynomial.</param>
        /// <param name="spacingFraction">The smallest distance of two nodes, as a fraction of the mean spacing of the
        /// <paramref name="k"/> nearest states; 0 keeps every state.</param>
        /// <param name="lebesgueBound">The largest Lebesgue function of the stencil read as it is; +∞, the default, never
        /// reads a balanced stencil.</param>
        internal static StateVector InterpolateSorted(IReadOnlyList<StateVector> sorted, Time date, int k = 8, double spacingFraction = 0.0,
            double lebesgueBound = double.PositiveInfinity)
        {
            int count = sorted.Count;
            int lo = 0, hi = count;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (sorted[mid].Epoch < date) lo = mid + 1;
                else hi = mid;
            }

            // The indices of the k nearest states, in the order of their distance, on the stack (#447: a list per read)
            int capacity = System.Math.Min(k, count);
            Span<int> nearest = capacity <= StackStencilLength ? stackalloc int[capacity] : new int[capacity];
            int n = 0;
            int left = lo - 1, right = lo;
            while (n < k && (left >= 0 || right < count))
            {
                if (right >= count || (left >= 0 && Distance(sorted[left], date) <= Distance(sorted[right], date)))
                {
                    nearest[n++] = left--;
                }
                else
                {
                    nearest[n++] = right++;
                }
            }

            // The k nearest are the states left + 1 to right - 1: none skipped unless two consecutive ones are too near
            double minimum = 0.0;
            int stencil = n;
            if (spacingFraction > 0.0 && n > 2)
            {
                minimum = spacingFraction * Gap(sorted[left + 1], sorted[right - 1]) / (n - 1);
                for (int i = left + 1; i < right - 1; i++)
                {
                    if (Gap(sorted[i], sorted[i + 1]) < minimum)
                    {
                        // The same states as the nearest, so at most as many
                        stencil = SpacedStencil(sorted, date, lo, k, minimum, nearest);
                        break;
                    }
                }
            }

            return InterpolateStencil(sorted, nearest[..stencil], date, k, minimum, lebesgueBound);
        }

        // The spacings of the balanced stencil, as fractions of the distance of a node to the date, in the order tried (#861)
        private static readonly double[] BalancedSpacings = [0.125, 0.25, 0.5];

        // The polynomial of the stencil, or of a balanced stencil when the stencil's Lebesgue function exceeds the bound
        // strictly inside the states (#861); the state at the date when the stencil holds one
        private static StateVector InterpolateStencil(IReadOnlyList<StateVector> sorted, ReadOnlySpan<int> stencil, Time date, int k, double minimum,
            double lebesgueBound)
        {
            int n = stencil.Length;
            Span<double> t = n <= StackStencilLength ? stackalloc double[n] : new double[n];
            int node = Times(sorted, stencil, date, t, out double tTarget);
            if (node >= 0) return sorted[stencil[node]];

            Span<double> coefficients = n <= StackStencilLength ? stackalloc double[n] : new double[n];
            double lebesgue = Coefficients(t, tTarget, coefficients);
            if (lebesgue > lebesgueBound && sorted[0].Epoch < date && date < sorted[sorted.Count - 1].Epoch)
            {
                // The smallest spacing whose stencil is within the bound, else the stencil of the least Lebesgue function
                int capacity = System.Math.Min(k, sorted.Count);
                bool onStack = capacity <= StackStencilLength;
                Span<int> best = onStack ? stackalloc int[capacity] : new int[capacity];
                Span<int> trial = onStack ? stackalloc int[capacity] : new int[capacity];
                Span<double> bestCoefficients = onStack ? stackalloc double[capacity] : new double[capacity];
                Span<double> trialCoefficients = onStack ? stackalloc double[capacity] : new double[capacity];
                Span<double> trialTimes = onStack ? stackalloc double[capacity] : new double[capacity];
                int chosen = 0;
                double least = lebesgue;
                foreach (double beta in BalancedSpacings)
                {
                    int m = BalancedStencil(sorted, date, k, beta, minimum, trial);
                    Times(sorted, trial[..m], date, trialTimes[..m], out double target);
                    double trialLebesgue = Coefficients(trialTimes[..m], target, trialCoefficients[..m]);
                    if (trialLebesgue < least)
                    {
                        least = trialLebesgue;
                        trial[..m].CopyTo(best);
                        trialCoefficients[..m].CopyTo(bestCoefficients);
                        chosen = m;
                    }

                    if (trialLebesgue <= lebesgueBound) break;
                }

                if (chosen > 0) return Combine(sorted, best[..chosen], bestCoefficients[..chosen], date);
            }

            return Combine(sorted, stencil, coefficients, date);
        }

        // The balanced stencil of #861: k / 2 nodes on each side of the date, the other side filling a side that has fewer,
        // each the first state outwards at least max(minimum, beta × its distance to the date) from the node before it on its
        // side, the first node of the farther side at least minimum from the first of the nearer; ordered by distance, the
        // earlier first at equal distances, as the merge of the k nearest orders them. Their number
        private static int BalancedStencil(IReadOnlyList<StateVector> sorted, in Time date, int k, double beta, double minimum, Span<int> stencil)
        {
            int count = sorted.Count;
            int lo = 0, hi = count;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (sorted[mid].Epoch < date) lo = mid + 1;
                else hi = mid;
            }

            Span<int> before = k <= StackStencilLength ? stackalloc int[k] : new int[k];
            Span<int> after = k <= StackStencilLength ? stackalloc int[k] : new int[k];
            int nb, na;
            bool beforeNearer = lo >= 1 && (lo >= count || Distance(sorted[lo - 1], date) <= Distance(sorted[lo], date));
            if (beforeNearer)
            {
                nb = Side(sorted, date, lo - 1, -1, k, beta, minimum, -1, before);
                na = Side(sorted, date, lo, 1, k, beta, minimum, nb > 0 ? before[0] : -1, after);
            }
            else
            {
                na = Side(sorted, date, lo, 1, k, beta, minimum, -1, after);
                nb = Side(sorted, date, lo - 1, -1, k, beta, minimum, na > 0 ? after[0] : -1, before);
            }

            int half = k / 2;
            int takeBefore = System.Math.Min(nb, half), takeAfter = System.Math.Min(na, half);
            int rest = k - takeBefore - takeAfter;
            int more = System.Math.Min(nb - takeBefore, rest);
            takeBefore += more;
            takeAfter += System.Math.Min(na - takeAfter, rest - more);

            int n = 0, i = 0, j = 0;
            while (i < takeBefore || j < takeAfter)
            {
                if (j >= takeAfter || (i < takeBefore && Distance(sorted[before[i]], date) <= Distance(sorted[after[j]], date)))
                {
                    stencil[n++] = before[i++];
                }
                else
                {
                    stencil[n++] = after[j++];
                }
            }

            return n;
        }

        // The nodes of one side of the date, outwards from start by direction, at most k: each the first state at least
        // max(minimum, beta × its distance to the date) from the node before it on the side, found by a binary search of that
        // condition, which grows with the distance; the first node at least minimum from other, the first node of the other
        // side, when there is one (-1 otherwise). Their number
        private static int Side(IReadOnlyList<StateVector> sorted, in Time date, int start, int direction, int k, double beta, double minimum, int other,
            Span<int> nodes)
        {
            int count = sorted.Count;
            int last = direction > 0 ? count - 1 : 0;
            int n = 0;
            int j = start;
            while (n < k && j >= 0 && j < count)
            {
                int previous = n > 0 ? nodes[n - 1] : other;
                if (previous < 0)
                {
                    nodes[n++] = j;
                    j += direction;
                    continue;
                }

                double fraction = n > 0 ? beta : 0.0;
                if (!Spaced(sorted, previous, j, date, fraction, minimum))
                {
                    // The first spaced state beyond j, outwards; none: the side ends
                    if (!Spaced(sorted, previous, last, date, fraction, minimum)) break;
                    int a = j, b = last;
                    while (a != b)
                    {
                        int mid = direction > 0 ? (a + b) >> 1 : (a + b + 1) >> 1;
                        if (Spaced(sorted, previous, mid, date, fraction, minimum)) b = mid;
                        else a = mid + direction;
                    }

                    j = a;
                }

                nodes[n++] = j;
                j += direction;
            }

            return n;
        }

        // Whether the state at index is at least max(minimum, fraction × its distance to the date) from the node at previous
        private static bool Spaced(IReadOnlyList<StateVector> sorted, int previous, int index, in Time date, double fraction, double minimum) =>
            Gap(sorted[previous], sorted[index]) >= System.Math.Max(minimum, fraction * Distance(sorted[index], date));

        // The times of the stencil in seconds from its first state, and of the date; the index in the stencil of a state
        // within 1e-9 s of the date, -1 when none is (the arithmetic of InterpolateNearest)
        private static int Times(IReadOnlyList<StateVector> states, ReadOnlySpan<int> order, in Time date, Span<double> t, out double tTarget)
        {
            int n = order.Length;
            var first = states[order[0]];
            for (int i = 0; i < n; i++)
            {
                t[i] = (states[order[i]].Epoch - first.Epoch).TotalSeconds;
            }

            tTarget = (date - first.Epoch).TotalSeconds;
            for (int i = 0; i < n; i++)
            {
                if (System.Math.Abs(t[i] - tTarget) < 1e-9)
                {
                    return i;
                }
            }

            return -1;
        }

        // The Lagrange coefficients at the date (the arithmetic of InterpolateNearest), and their absolute sum, the Lebesgue
        // function of the nodes there, which changes none of them (#861)
        private static double Coefficients(ReadOnlySpan<double> t, double tTarget, Span<double> L)
        {
            int n = t.Length;
            double lebesgue = 0.0;
            for (int i = 0; i < n; i++)
            {
                L[i] = 1.0;
                for (int j = 0; j < n; j++)
                {
                    if (i != j)
                    {
                        double denominator = t[i] - t[j];
                        if (System.Math.Abs(denominator) > 1e-10)
                        {
                            L[i] *= (tTarget - t[j]) / denominator;
                        }
                    }
                }

                lebesgue += System.Math.Abs(L[i]);
            }

            return lebesgue;
        }

        // The states of the stencil combined by their coefficients, position and velocity apart (the arithmetic of
        // InterpolateNearest), about the observer and in the frame of its first state, at the date
        private static StateVector Combine(IReadOnlyList<StateVector> states, ReadOnlySpan<int> order, ReadOnlySpan<double> L, Time date)
        {
            Vector3 interpolatedPosition = new Vector3(0, 0, 0);
            Vector3 interpolatedVelocity = new Vector3(0, 0, 0);
            for (int i = 0; i < order.Length; i++)
            {
                var state = states[order[i]];
                interpolatedPosition += state.Position * L[i];
                interpolatedVelocity += state.Velocity * L[i];
            }

            var first = states[order[0]];
            return new StateVector(interpolatedPosition, interpolatedVelocity, first.Observer, date, first.Frame);
        }

        // The indices of the k states nearest to the date, in the order of their distance (the earlier first at equal
        // distances), each at least minimum seconds from those taken before it, written to stencil; their number. lo is the
        // first state at or after the date
        private static int SpacedStencil(IReadOnlyList<StateVector> sorted, in Time date, int lo, int k, double minimum,
            Span<int> stencil)
        {
            int count = sorted.Count;
            int left = lo - 1, right = lo;
            int n = 0;
            while (n < k && (left >= 0 || right < count))
            {
                int candidate;
                if (right >= count || (left >= 0 && Distance(sorted[left], date) <= Distance(sorted[right], date)))
                {
                    candidate = left--;
                }
                else
                {
                    candidate = right++;
                }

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

        // The seconds between two states, in the arithmetic of the distances; also the gaps of the states an SPK of the stored
        // states leaves out (#858, Spacecraft.SpkNodes)
        internal static double Gap(StateVector a, StateVector b) => System.Math.Abs((b.Epoch - a.Epoch).TotalSeconds);

        // The distance of the former sort, in the same arithmetic
        private static double Distance(StateVector sv, in Time date) => System.Math.Abs((sv.Epoch - date).TotalSeconds);

        // The states of the stencil of a list, in its order; an empty one throws the list's ArgumentOutOfRangeException, as
        // its first state was read before
        private static StateVector InterpolateNearest(List<StateVector> nearestStateVectors, Time date)
        {
            _ = nearestStateVectors[0];
            int n = nearestStateVectors.Count;
            Span<int> order = n <= StackStencilLength ? stackalloc int[n] : new int[n];
            for (int i = 0; i < n; i++)
            {
                order[i] = i;
            }

            return InterpolateNearest(nearestStateVectors, order, date);
        }

        // The Lagrange polynomial of the states order names, in that order, at the date: its arithmetic that of the
        // former list of the stencil, bit for bit, the times and the coefficients on the stack (#447)
        private static StateVector InterpolateNearest(IReadOnlyList<StateVector> states, ReadOnlySpan<int> order, Time date)
        {
            int n = order.Length;
            var first = states[order[0]];

            // Convertir les dates en secondes depuis la première date du sous-ensemble
            Span<double> t = n <= StackStencilLength ? stackalloc double[n] : new double[n];
            for (int i = 0; i < n; i++)
            {
                t[i] = (states[order[i]].Epoch - first.Epoch).TotalSeconds;
            }

            double tTarget = (date - first.Epoch).TotalSeconds;

            // Vérifier si la date cible correspond à l'une des dates dans nearestStateVectors
            for (int i = 0; i < n; i++)
            {
                if (System.Math.Abs(t[i] - tTarget) < 1e-9)
                {
                    return states[order[i]];
                }
            }

            // Initialiser les coefficients de Lagrange
            Span<double> L = n <= StackStencilLength ? stackalloc double[n] : new double[n];

            // Calcul des coefficients de Lagrange
            for (int i = 0; i < n; i++)
            {
                L[i] = 1.0;
                for (int j = 0; j < n; j++)
                {
                    if (i != j)
                    {
                        double denominator = t[i] - t[j];
                        if (System.Math.Abs(denominator) > 1e-10)
                        {
                            L[i] *= (tTarget - t[j]) / denominator;
                        }
                    }
                }
            }

            // Interpoler la position et la vitesse séparément
            Vector3 interpolatedPosition = new Vector3(0, 0, 0);
            Vector3 interpolatedVelocity = new Vector3(0, 0, 0);

            for (int i = 0; i < n; i++)
            {
                var state = states[order[i]];
                interpolatedPosition += state.Position * L[i];
                interpolatedVelocity += state.Velocity * L[i];
            }

            // Retourner le vecteur état interpolé
            return new StateVector(interpolatedPosition, interpolatedVelocity, first.Observer, date, first.Frame);
        }
    }
}
