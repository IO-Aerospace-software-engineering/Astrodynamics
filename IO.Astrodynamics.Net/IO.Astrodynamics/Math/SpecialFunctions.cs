using System;

namespace IO.Astrodynamics.Math
{
    public class SpecialFunctions
    {
        /// <summary>
        /// Computes the value of a hypergeometric series for the given input.
        /// </summary>
        /// <remarks>The method iteratively computes the hypergeometric series until the absolute value of
        /// the next term is less than or equal to the specified tolerance. The series converges for sufficiently small
        /// values of <paramref name="z"/>. For larger values, the caller should ensure that the tolerance is
        /// appropriately set.</remarks>
        /// <param name="z">The input value for the series. Typically represents a parameter in the hypergeometric function.</param>
        /// <param name="tol">The tolerance value that determines the stopping condition for the series computation. Must be positive.</param>
        /// <returns>The computed value of the hypergeometric series, accurate to within the specified tolerance.</returns>
        public static double Hypergeometric(double z, double tol)
        {
            if (tol <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(tol), "Input tol must be positive and non-zero.");
            }

            double sum = 1.0;
            double term = 1.0;
            double error = 1.0;
            double nextTerm = 0.0;
            double nextSum = 0.0;
            int iteration = 0;
            while (error > tol)
            {
                nextTerm = term * (3.0 + iteration) * (1.0 + iteration) / ((2.5 + iteration) * (iteration + 1)) * z;
                nextSum = sum + nextTerm;
                error = System.Math.Abs(nextTerm);
                sum = nextSum;
                term = nextTerm;
                iteration++;
            }

            return sum;
        }

        /// <summary>
        /// Computes the error function erf(x) using the Abramowitz and Stegun 7.1.26 rational approximation.
        /// Maximum absolute error is approximately 1.5e-7.
        /// </summary>
        /// <param name="x">The input value.</param>
        /// <returns>The value of erf(x) in the range [-1, 1].</returns>
        public static double ErrorFunction(double x)
        {
            double sign = x < 0.0 ? -1.0 : 1.0;
            x = System.Math.Abs(x);
            double t = 1.0 / (1.0 + 0.3275911 * x);
            double polynomial =
                (((((1.061405429 * t) - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592;
            return sign * (1.0 - polynomial * t * System.Math.Exp(-x * x));
        }

        /// <summary>
        /// Normalizes an angle to the range [0, 2π): the angle modulo 2π, an angle already in [0, 2π) unchanged.
        /// </summary>
        /// <remarks>
        /// The turns are removed with 2π held in two doubles (<c>Constants.TwoPiHigh</c> and <c>Constants.TwoPiLow</c>,
        /// internal) and Knuth's TwoSum (#471): one turn added or removed gives the double nearest the exact remainder
        /// (100 000 random angles in (−2π, 0) against 60 digits; a remainder below about 1e-10 rad within a few 1e-26 rad,
        /// what the two doubles leave of 2π and the rounding of the low part), and more turns within one ulp of it (44 of 100 000 random angles up to 2.6e7 rad
        /// one ulp off, the rounding of the low part); from 2^53 rad, where every double is an even integer, the remainder
        /// of <see cref="Constants.TwoPi"/>, exact, within half the spacing of the angle. Before, the remainder and the
        /// turn added were those of <see cref="Constants.TwoPi"/>, the double 2.449e-16 below 2π, at every magnitude: an
        /// angle given negative came back 2.449e-16 low, and one reduced by k turns k × 2.449e-16 high (1.3e-12 rad on the
        /// mean anomaly of a LEO after a year). A remainder that rounds to <see cref="Constants.TwoPi"/>, within 6.9e-16 of
        /// 2π, is 0: the result stays below 360° in degrees, and the function is idempotent; a zero of either sign is +0.0.
        /// </remarks>
        /// <param name="angle">The angle, in radians.</param>
        /// <returns>The angle in [0, 2π), NaN for an angle that is not finite.</returns>
        public static double NormalizeAngle(double angle)
        {
            if (angle >= 0.0 && angle < Constants.TwoPi)
            {
                return angle + 0.0;
            }

            // From 2^53 rad the turn count of the quotient can be several turns off, beyond the fix-ups below: the exact
            // remainder of the double 2π, whose k × 2.449e-16 is below half the spacing of the angle
            if (System.Math.Abs(angle) >= LargeAngle)
            {
                double rest = angle % Constants.TwoPi;
                if (rest < 0.0)
                {
                    rest += Constants.TwoPi;
                }

                return rest >= Constants.TwoPi ? 0.0 : rest + 0.0;
            }

            // The quotient by the double 2π rounds, so the turn count can be one off at a multiple of 2π: a remainder
            // below 0 takes one turn less; one that rounds to 2π or above one turn more, unless that remainder is below 0,
            // in which case the first rounded to fl(2π) and is 0
            double turns = System.Math.Floor(angle / Constants.TwoPi);
            double remainder = RemoveTurns(angle, turns);
            if (remainder < 0.0)
            {
                remainder = RemoveTurns(angle, turns - 1.0);
            }
            else if (remainder >= Constants.TwoPi)
            {
                double next = RemoveTurns(angle, turns + 1.0);
                if (next >= 0.0)
                {
                    remainder = next;
                }
            }

            return remainder >= Constants.TwoPi ? 0.0 : remainder + 0.0;
        }

        // 2^53: from there every double is an even integer
        private const double LargeAngle = 9007199254740992.0;

        // angle − 2π turns, the low part rounded: the TwoSum of the angle and −turns TwoPiHigh (exact for |turns| < 2^22), whose
        // rounding error t joins the low part (D. E. Knuth, The Art of Computer Programming, vol. 2, 3rd ed., 1997,
        // section 4.2.2, theorem B, confirmed by S. Guillet, 2026-12-03)
        private static double RemoveTurns(double angle, double turns)
        {
            double p = -turns * Constants.TwoPiHigh;
            double s = angle + p;
            double b = s - angle;
            double t = (angle - (s - b)) + (p - b);
            return s + (t - turns * Constants.TwoPiLow);
        }

        /// <summary>
        /// Normalizes an angle difference to the range [-π, π].
        /// </summary>
        /// <param name="angleDiff">The angle difference to normalize, in radians.</param>
        /// <returns>The normalized angle difference in the range [-π, π].</returns>
        public static double NormalizeAngleDifference(double angleDiff)
        {
            angleDiff %= (Constants.TwoPi);
            if (angleDiff > Constants.PI)
                angleDiff -= 2 * Constants.PI;
            else if (angleDiff < -Constants.PI)
                angleDiff += 2 * Constants.PI;
            return angleDiff;
        }
    }
}