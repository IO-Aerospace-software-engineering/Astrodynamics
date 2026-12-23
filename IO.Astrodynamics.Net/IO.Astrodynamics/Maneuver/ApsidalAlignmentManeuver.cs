using System;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Events;
using IO.Astrodynamics.TimeSystem;


namespace IO.Astrodynamics.Maneuver
{
    /// <summary>
    /// An impulse where the spacecraft reaches the target orbit, that puts it on that orbit: its line of apsides, its
    /// eccentricity and its semi-major axis.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The spacecraft is on the target orbit when its distance to the centre is the radius of that orbit in its direction,
    /// p / (1 + e · q̂), p the parameter of the target orbit, e its eccentricity vector and q̂ the direction of the spacecraft
    /// projected on the target plane. The radius is that of the spacecraft, not that of its osculating orbit, whose apsides
    /// turn quickly when it is nearly circular and perturbed by J2 (#1066): before 13.2.0 the maneuver took the
    /// intersections of the two osculating ellipses, and threw during the run when they did not cross at an evaluation.
    /// </para>
    /// <para>
    /// A target orbit the spacecraft does not reach leaves the maneuver not executed. The maneuver changes the line of
    /// apsides in the plane of the target orbit, which must be that of the spacecraft.
    /// </para>
    /// </remarks>
    public class ApsidalAlignmentManeuver : ImpulseManeuver
    {
        /// <summary>
        /// The distance to the target orbit, relative to the radius, below which the closest approach to it is on it: the
        /// tangent orbits, which touch without crossing, to the rounding of their elements and the error of the propagation
        /// (7 cm in low Earth orbit). The error of Velocity-Verlet on the radius is larger at its ordinary steps.
        /// </summary>
        private const double TangencyThreshold = 1e-8;

        /// <summary>
        /// An impulse at the first point where the spacecraft reaches <paramref name="targetOrbit"/>, that puts it on that
        /// orbit.
        /// </summary>
        /// <param name="targetOrbit">The orbit whose apsides are the target, in the frame the spacecraft is propagated in;
        /// its observer is the maneuver centre.</param>
        /// <param name="engine">The engine; null for the only engine of the spacecraft, which the run infers.</param>
        /// <param name="minEpoch">Earliest epoch when the maneuver can execute; default(Time) for none.</param>
        /// <param name="holdDuration">Duration to hold after the maneuver; zero by default.</param>
        /// <exception cref="ArgumentNullException"><paramref name="targetOrbit"/> is null.</exception>
        /// <exception cref="ArgumentException">The observer of <paramref name="targetOrbit"/> is not a celestial
        /// item.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="holdDuration"/> is negative.</exception>
        public ApsidalAlignmentManeuver(OrbitalParameters.OrbitalParameters targetOrbit, Engine engine = null, Time minEpoch = default,
            TimeSpan holdDuration = default) : base(targetOrbit, engine, minEpoch, holdDuration)
        {
        }

        /// <summary>
        /// g = d · ḋ, in m²/s: d = |r| (1 + e · q̂) − p, zero on the target orbit (its focal equation), and ḋ its rate. It goes
        /// from negative to positive where |d| is the smallest: at each crossing of the target orbit, from inside or from
        /// outside, where d is zero, and at each closest approach without a crossing.
        /// </summary>
        /// <remarks>Pure (decision 50 of #668, decided by S. Guillet, 2026-11-23); a run searches the first zero of d
        /// (#1066). Before 13.2.0 r · (ĥ × p̂), p̂ the direction of the nearest intersection of the osculating orbit with the
        /// target orbit, which threw <see cref="ArgumentException"/> without one.</remarks>
        public override double ComputeEventValue(StateVector localState)
        {
            var (distance, rate) = DistanceToTarget(localState);
            return distance * rate;
        }

        /// <inheritdoc />
        public override CrossingDirection EventCrossingDirection => CrossingDirection.NegativeToPositive;

        // The search of a run (#1066): the side of the target orbit it starts on, the sign of d, and the two last states the
        // integrator evaluated in the order of time, the ends of the step it searches
        private double _side;
        private Sample? _stepStart;
        private Sample? _stepEnd;

        // d and its rate on the side the search started on: Distance is positive there and negative once the target orbit is
        // crossed
        private readonly record struct Sample(Time Epoch, double Distance, double Rate, bool Approaching);

        /// <inheritdoc />
        /// <remarks>
        /// Positive past the target orbit, and past a closest approach to it in the step that holds it, negative otherwise, so
        /// that a step that starts on one side has a change of sign wherever the first crossing is: between two farthest points
        /// closer than the step, and where the orbit crosses the target twice, or touches it, within the step. The integrators
        /// locate the first change of sign on the states inside the step, which this gives the same rule. A search that
        /// starts on the target orbit fires there.
        /// </remarks>
        internal override double ComputeEventValueInRun(StateVector localState)
        {
            var (distance, rate) = DistanceToTarget(localState);
            if (_stepEnd is null)
            {
                _side = distance < 0.0 ? -1.0 : 1.0;
                bool onTarget = IsOnTarget(distance, localState);
                double start = onTarget ? 0.0 : distance * _side;
                _stepStart = _stepEnd = new Sample(localState.Epoch, start, rate * _side, onTarget || rate * _side < 0.0);
                return onTarget ? 0.0 : -start;
            }

            distance *= _side;
            rate *= _side;
            if (localState.Epoch > _stepEnd.Value.Epoch)
            {
                _stepStart = _stepEnd;
                _stepEnd = new Sample(localState.Epoch, distance, rate, rate < 0.0);
            }

            // The search started on the target orbit: every later state is past the burn
            if (_stepStart!.Value.Distance == 0.0)
            {
                return 1.0;
            }

            bool closestApproachPassed = rate >= 0.0 && _stepStart.Value.Approaching;
            return distance > 0.0 && closestApproachPassed ? distance : -distance;
        }

        /// <inheritdoc />
        /// <remarks>
        /// Whether the target orbit was reached: the search started on it, the state is on it, or past it at the end of the step that crossed it, where
        /// Velocity-Verlet fires, or the step touched it, the smallest distance read on the cubic Hermite of its ends. A
        /// closest approach that does not reach it is skipped, and the next one awaited (#1066).
        /// </remarks>
        internal override bool CheckPreconditionsInRun(StateVector state)
        {
            double distance = DistanceToTarget(state).Distance;
            if (IsOnTarget(distance, state) || distance * _side <= 0.0 || _stepStart is { Distance: 0.0 })
            {
                return true;
            }

            if (_stepEnd is { } end && _stepStart is { } start && state.Epoch == end.Epoch && start.Epoch < end.Epoch &&
                IsOnTarget(SmallestDistance(start, end), state))
            {
                return true;
            }

            // The segment starts again at this state, before the end of the step that was searched
            _stepStart = _stepEnd = new Sample(state.Epoch, distance * _side, 0.0, false);
            return false;
        }

        /// <summary>Clears the search of the last run, with what every maneuver clears.</summary>
        internal override void Reset()
        {
            _side = 0.0;
            _stepStart = null;
            _stepEnd = null;
            base.Reset();
        }

        private static bool IsOnTarget(double distance, StateVector state) =>
            System.Math.Abs(distance) <= TangencyThreshold * state.Position.Magnitude();

        // The smallest value of the cubic Hermite of d over a step that approaches the target orbit then leaves it, zero or
        // less read as zero
        private static double SmallestDistance(in Sample start, in Sample end)
        {
            double h = (end.Epoch - start.Epoch).TotalSeconds;
            double m0 = start.Rate * h;
            double m1 = end.Rate * h;
            double cubic = 2.0 * (start.Distance - end.Distance) + m0 + m1;
            double square = -3.0 * (start.Distance - end.Distance) - 2.0 * m0 - m1;

            // The minimum of the cubic, the root of 3 c s² + 2 b s + m0 where the derivative goes from negative to positive
            double root = System.Math.Sqrt(System.Math.Max(square * square - 3.0 * cubic * m0, 0.0));
            double s = System.Math.Clamp(-m0 / (square + root), 0.0, 1.0);
            double smallest = start.Distance + s * (m0 + s * (square + s * cubic));
            return double.IsFinite(smallest) ? System.Math.Max(smallest, 0.0) : System.Math.Min(start.Distance, end.Distance);
        }

        /// <inheritdoc />
        /// <remarks>
        /// The velocity at the position of the state of the orbit that has the eccentricity vector and the plane of the target
        /// orbit, √(μ / p′) ĥ × (e + q̂), p′ = |r| (1 + e · q̂): on the target orbit p′ is its parameter p, and the velocity its
        /// own. Velocity-Verlet burns at the end of the step that holds the crossing, a little off the target orbit:
        /// the apsides and the eccentricity are still those of the target, the size that of the orbit through the
        /// spacecraft (#1066). Pure (decision 50 of #668, decided by S. Guillet, 2026-11-23).
        /// </remarks>
        /// <exception cref="ArgumentException">The target orbit, open, has no point in the direction of the state.</exception>
        protected override Vector3 Execute(StateVector stateVector)
        {
            var normal = TargetOrbit.SpecificAngularMomentum().NormalizeOrZero();
            var eccentricity = TargetOrbit.EccentricityVector();
            var direction = DirectionInTargetPlane(stateVector.Position, normal);
            double parameter = stateVector.Position.Magnitude() * (1.0 + eccentricity.Dot(direction));
            if (!(parameter > 0.0))
            {
                throw new ArgumentException("Apsidal alignment requires orbits intersection");
            }

            return normal.Cross(eccentricity + direction) * System.Math.Sqrt(TargetOrbit.Observer.GM / parameter) - stateVector.Velocity;
        }

        // The distance d = |r| (1 + e · q̂) − p to the target orbit, zero on it (its focal equation), and its rate
        private (double Distance, double Rate) DistanceToTarget(StateVector stateVector)
        {
            var momentum = TargetOrbit.SpecificAngularMomentum();
            var normal = momentum.NormalizeOrZero();
            var eccentricity = TargetOrbit.EccentricityVector();
            var position = stateVector.Position;
            var velocity = stateVector.Velocity;
            double radius = position.Magnitude();
            var direction = DirectionInTargetPlane(position, normal);

            // The rate of q̂: its angular rate in the target plane, about the normal
            double inPlane = position.Dot(direction);
            var transverse = normal.Cross(direction);
            double angularRate = inPlane > 0.0 ? velocity.Dot(transverse) / inPlane : 0.0;

            double cosine = 1.0 + eccentricity.Dot(direction);
            return (radius * cosine - momentum.Dot(momentum) / TargetOrbit.Observer.GM,
                position.Dot(velocity) / radius * cosine + radius * eccentricity.Dot(transverse) * angularRate);
        }

        // The direction of a position projected on the target plane
        private static Vector3 DirectionInTargetPlane(Vector3 position, Vector3 normal) =>
            (position - normal * position.Dot(normal)).NormalizeOrZero();
    }
}
