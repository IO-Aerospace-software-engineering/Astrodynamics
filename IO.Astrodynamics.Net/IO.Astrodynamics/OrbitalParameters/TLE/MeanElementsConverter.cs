using IO.Astrodynamics.Math;
using System;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Body;

namespace IO.Astrodynamics.OrbitalParameters
{
    /// <summary>
    /// Converts between osculating and mean orbital elements using fixed-point iteration
    /// following the FixedPointConverter approach with equinoctial elements
    /// </summary>
    internal class MeanElementsConverter
    {
        const double SAFETY_ALTITUDE = 120000.0; // 120 km minimum altitude for LEO
        const double EQUATORIAL_RADIUS_EARTH = 6378136.6; // meters
        const double POSITION_TOLERANCE = 1E+04; // 10 km position tolerance for best-effort fallback
        const int MAX_NON_IMPROVING_ITERATIONS = 50;  // Increased from 20
        const int MIN_ITERATIONS_BEFORE_EARLY_EXIT = 50;  // Don't exit early before 50 iterations

        /// <summary>
        /// Fit a TLE from a state vector using the upgraded
        /// </summary>
        internal OrbitalParameters Convert(
            OrbitalParameters osculatingElements,
            int noradId,
            string name,
            string cosparId,
            int revAtEpoch = 0,
            double bstar = 0.0001,
            int maxIter = 200)
        {
            if (osculatingElements == null) throw new ArgumentNullException(nameof(osculatingElements));
            // The drag term each iteration writes, checked before the first one, whose catch otherwise turned the field's
            // exception into a non-convergence (#843)
            Tle.CheckExponentField(bstar, "bStar");

            // Convert to TEME frame (required for TLE). ToFrame returns elements in TEME unchanged, as elements: a TLE,
            // Keplerian or equinoctial elements already in TEME are taken as their state there (#464)
            var targetState = osculatingElements.ToFrame(Frame.TEME).ToStateVector();

            // Fallback to original method if new algorithm fails
            return ConvertUsingEquinoctialElements(targetState, noradId, name, cosparId, revAtEpoch, bstar, 1e-10, maxIter, 1.0);
        }

        /// <summary>
        /// Convert using Equinoctial elements for better numerical stability and convergence 
        /// </summary>
        /// <param name="osculatingElements"></param>
        /// <param name="noradId"></param>
        /// <param name="name"></param>
        /// <param name="cosparId"></param>
        /// <param name="revAtEpoch"></param>
        /// <param name="bstar"></param>
        /// <param name="epsilon"></param>
        /// <param name="maxIterations"></param>
        /// <param name="scale"></param>
        /// <returns></returns>
        /// <exception cref="InvalidOperationException"></exception>
        private OrbitalParameters ConvertUsingEquinoctialElements(
            StateVector osculatingElements,
            int noradId,
            string name,
            string cosparId,
            int revAtEpoch,
            double bstar,
            double epsilon,
            int maxIterations,
            double scale)
        {
            // Convert target to Equinoctial elements for numerical stability (reuse directly)
            var currentEquinoctial = osculatingElements.ToEquinoctial();
            var targetEquinoctial = currentEquinoctial;

            double bestPositionError = double.MaxValue;
            OrbitalParameters bestTle = null;

            // The exception that ended the iterations, and the iteration it ended (#912: dropped before, so a fit that no
            // iteration got through reported a best error of double.MaxValue and no cause)
            Exception lastFailure = null;
            int lastFailedIteration = -1;

            // Cache frequently accessed values outside the loop
            var mu = osculatingElements.Observer.GM;
            var observer = osculatingElements.Observer;
            var epoch = osculatingElements.Epoch;
            var frame = osculatingElements.Frame;
            var targetPosition = osculatingElements.Position;
            var targetVelocity = osculatingElements.Velocity;
            var celestialBody = observer as CelestialBody;
            var minBodyRadius = celestialBody?.EquatorialRadius ?? EQUATORIAL_RADIUS_EARTH;
            var rpMin = minBodyRadius + SAFETY_ALTITUDE;

            // Compute thresholds based on orbit size and speed (meters and m/s)
            var aGuess = targetEquinoctial.SemiMajorAxis();
            var vScale = System.Math.Sqrt(mu / aGuess);
            var positionThreshold = epsilon * aGuess; // e.g., 1e-10 * a ~ sub-millimeter for LEO
            var velocityThreshold = epsilon * vScale; // consistent velocity scale

            // Reusable arrays to avoid allocations
            Span<double> residuals = stackalloc double[6];
            
            // Track non-improving iterations for early exit (but only after some minimum iterations)
            int nonImprovingIterations = 0;
            

            for (int iter = 0; iter < maxIterations; iter++)
            {
                try
                {
                    // Convert current equinoctial back to Keplerian for TLE creation
                    // Use internal method since we're iteratively fitting from osculating elements
                    // The fit has no public parameter of the elements, so an epoch or a mean motion its field cannot hold is refused
                    // under none, its message embedded in the fit's without a parameter of CreateInternal (#912)
                    var testTle = Tle.CreateInternal(currentEquinoctial, name, noradId, cosparId, revAtEpoch, TleClassification.Unclassified, bstar,
                        elementsParameterName: null);

                    // Propagate TLE and convert back to equinoctial for comparison
                    var propagatedState = testTle.ToStateVector(epoch);
                    
                    // Compute position/velocity errors for convergence check (before expensive ToEquinoctial)
                    var posVec = targetPosition - propagatedState.Position;
                    var velVec = targetVelocity - propagatedState.Velocity;
                    var positionError = posVec.Magnitude();
                    var velocityError = velVec.Magnitude();

                    // Track best solution
                    if (positionError < bestPositionError)
                    {
                        bestPositionError = positionError;
                        bestTle = testTle;
                        nonImprovingIterations = 0;
                    }
                    else
                    {
                        nonImprovingIterations++;
                        // Early exit only after minimum iterations and if really not improving
                        if (iter >= MIN_ITERATIONS_BEFORE_EARLY_EXIT && nonImprovingIterations >= MAX_NON_IMPROVING_ITERATIONS)
                        {
                            break;
                        }
                    }

                    // Check convergence using position AND velocity criteria
                    if (positionError < positionThreshold && velocityError < velocityThreshold)
                    {
                        return testTle;
                    }

                    // Only compute equinoctial if we need to continue iterating
                    var propagatedEquinoctial = propagatedState.ToEquinoctial();

                    // Compute residuals in equinoctial space (no singularities!)
                    ComputeEquinoctialResidualsInPlace(targetEquinoctial, propagatedEquinoctial, residuals);

                    // Fixed-point correction with adaptive scaling
                    var adaptiveScale = scale * System.Math.Max(0.1, 1.0 - (double)iter / maxIterations);

                    // Apply corrections to equinoctial elements
                    var newP = currentEquinoctial.P - adaptiveScale * residuals[0];
                    var newF = currentEquinoctial.F - adaptiveScale * residuals[1];
                    var newG = currentEquinoctial.G - adaptiveScale * residuals[2];
                    var newH = currentEquinoctial.H - adaptiveScale * residuals[3];
                    var newK = currentEquinoctial.K - adaptiveScale * residuals[4];
                    var newL0 = SpecialFunctions.NormalizeAngle(currentEquinoctial.L0 - adaptiveScale * residuals[5]);

                    // Enforce physical constraints via perigee constraint using P,F,G
                    // a = P/(1-e^2), rp = a(1-e) must be >= minRadius + safetyAltitude
                    var e2 = newF * newF + newG * newG;
                    var e = System.Math.Sqrt(System.Math.Max(0.0, System.Math.Min(e2, 0.999999))); // keep e < 1
                    (newP, var aNow) = ConstrainPerigee(newP, e, rpMin);

                    // Update semi-major axis guess for scaling next iteration
                    aGuess = aNow;

                    // Create new equinoctial elements for next iteration
                    currentEquinoctial = new EquinoctialElements(
                        newP, newF, newG, newH, newK, newL0,
                        observer, epoch, frame);
                }
                // An iteration that throws ends the fit, its exception kept as the cause of a failure (#912). A cancellation
                // or an exhausted memory is not a failure of the iteration and is not caught; every other exception ends the
                // fit as before, so a fit whose best TLE is within the tolerance returns it, bit for bit
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                {
                    lastFailure = ex;
                    lastFailedIteration = iter;
                    break;
                }
            }

            // Return best solution found
            if (bestTle != null && bestPositionError < POSITION_TOLERANCE) // Accept up to 10km error for very problematic cases
            {
                return bestTle;
            }

            throw FitFailure(bestTle != null, bestPositionError, maxIterations, lastFailure, lastFailedIteration);
        }

        /// <summary>
        /// The exception of a fit that returns no TLE (#912): when no iteration produced a TLE whose position error was
        /// measured, the message says so and why, the exception of the iteration that ended the fit as inner exception and
        /// its message in the text, never the best error of no TLE (<see cref="double.MaxValue"/> before); otherwise the
        /// best position error, as before, the exception that ended the fit, if any, as inner exception.
        /// </summary>
        internal static InvalidOperationException FitFailure(bool anyTleMeasured, double bestPositionError, int maxIterations,
            Exception lastFailure, int lastFailedIteration)
        {
            if (anyTleMeasured)
            {
                return new InvalidOperationException(
                    $"TLE conversion using Equinoctial elements failed after {maxIterations} iterations. " +
                    $"Best position error: {bestPositionError:F2}m", lastFailure);
            }

            string reason = lastFailure != null
                ? $": iteration {lastFailedIteration + 1} of {maxIterations} failed: {lastFailure.Message}"
                : maxIterations == 0
                    ? ": the maximum number of iterations is 0."
                    : ": none of their position errors was finite.";
            return new InvalidOperationException(
                $"TLE conversion using Equinoctial elements failed: no iteration produced a TLE whose position error was measured{reason}",
                lastFailure);
        }

        /// <summary>
        /// The perigee constraint of an iterate of the fit: the semi-major axis a = P / (1 − e²) of the semi-latus rectum
        /// <paramref name="p"/> and the eccentricity <paramref name="e"/>, and, when its perigee a (1 − e) is below
        /// <paramref name="minimumPerigeeRadius"/>, the orbit of the same e raised to that perigee,
        /// a = r_min / (1 − e) and P = a (1 − e²).
        /// </summary>
        /// <remarks>1 − e² and a (1 − e²) are the products without cancellation of #472 (#757): (1 − e)(1 + e) and
        /// (a (1 − e))(1 + e) for 0.5 ≤ e ≤ 2 (<see cref="OrbitalParameters.ConicSemiLatusRectum"/>), where 1 − e·e kept
        /// the rounding of e·e divided by 1 − e², 1.1e-11 relative at e = 0.999999; below e = 0.5, 1 − e·e as before, bit
        /// for bit.</remarks>
        /// <returns>The semi-latus rectum, <paramref name="p"/> unless the orbit was raised, and the semi-major axis.</returns>
        internal static (double P, double SemiMajorAxis) ConstrainPerigee(double p, double e, double minimumPerigeeRadius)
        {
            // 1 − e², as the product of ConicSemiLatusRectum of a unit semi-major axis
            var denom = System.Math.Max(1e-12, OrbitalParameters.ConicSemiLatusRectum(1.0, e));
            var aNow = p / denom;
            var rp = aNow * (1.0 - e);
            if (!(rp < minimumPerigeeRadius))
            {
                return (p, aNow);
            }

            // Increase a to satisfy perigee constraint while keeping e
            var aReq = minimumPerigeeRadius / (1.0 - e);
            return (OrbitalParameters.ConicSemiLatusRectum(aReq, e), aReq);
        }

        /// <summary>
        /// Compute residuals between target and propagated Equinoctial elements in-place
        /// to avoid array allocation overhead
        /// </summary>
        private static void ComputeEquinoctialResidualsInPlace(EquinoctialElements target, EquinoctialElements propagated, Span<double> residuals)
        {
            residuals[0] = propagated.P - target.P;
            residuals[1] = propagated.F - target.F;
            residuals[2] = propagated.G - target.G;
            residuals[3] = propagated.H - target.H;
            residuals[4] = propagated.K - target.K;
            residuals[5] = SpecialFunctions.NormalizeAngleDifference(propagated.L0 - target.L0);
        }
    }
}