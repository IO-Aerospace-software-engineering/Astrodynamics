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
        /// states of a <see cref="DataProvider.MemoryDataProvider"/>) leave out the farther state of such a pair (#742).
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
        /// </remarks>
        /// <param name="sorted">The states, in strictly increasing epoch order; at least one.</param>
        /// <param name="date">The epoch of the interpolation.</param>
        /// <param name="k">The number of states of the polynomial.</param>
        /// <param name="spacingFraction">The smallest distance of two nodes, as a fraction of the mean spacing of the
        /// <paramref name="k"/> nearest states; 0 keeps every state.</param>
        internal static StateVector InterpolateSorted(IReadOnlyList<StateVector> sorted, Time date, int k = 8, double spacingFraction = 0.0)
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
            if (spacingFraction > 0.0 && n > 2)
            {
                double minimum = spacingFraction * Gap(sorted[left + 1], sorted[right - 1]) / (n - 1);
                for (int i = left + 1; i < right - 1; i++)
                {
                    if (Gap(sorted[i], sorted[i + 1]) < minimum)
                    {
                        // The same states as the nearest, so at most as many
                        int spaced = SpacedStencil(sorted, date, lo, k, minimum, nearest);
                        return InterpolateNearest(sorted, nearest[..spaced], date);
                    }
                }
            }

            return InterpolateNearest(sorted, nearest[..n], date);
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
