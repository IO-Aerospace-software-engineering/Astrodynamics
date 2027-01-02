using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Events;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Maneuver
{
    /// <summary>
    /// An impulse at apogee that changes the inclination and moves the perigee, up or down, to a target radius from the
    /// centre of the maneuver centre.
    /// </summary>
    public class CombinedManeuver : ImpulseManeuver
    {
        /// <summary>
        /// The perigee radius after the burn, in m from the centre of the maneuver centre (not an altitude).
        /// <c>TargetPerigeeHeight</c> before 11.0.0 (decision 68 of #668, in lot L5b, decided by S. Guillet, 2026-11-23).
        /// </summary>
        public double TargetPerigeeRadius { get; }

        /// <summary>
        /// The inclination after the burn, in radians, in [0, π].
        /// </summary>
        public double TargetInclination { get; }

        /// <summary>
        /// Creates the maneuver.
        /// </summary>
        /// <param name="perigeeRadius">The perigee radius after the burn, in m from the centre of the maneuver centre, not
        /// an altitude: for an altitude h, its equatorial radius + h.</param>
        /// <param name="inclination">The inclination after the burn, in radians, in [0, π].</param>
        /// <param name="engine">The engine; null for the only engine of the spacecraft, which the run infers.</param>
        /// <param name="minEpoch">Earliest epoch when the maneuver can execute; default(Time) for none.</param>
        /// <param name="holdDuration">Duration to hold after the maneuver; zero by default.</param>
        /// <param name="maneuverCenter">The body the orbit is about; null for the centre the run infers, the observer of
        /// the initial orbit (required in SSB mode).</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="perigeeRadius"/> is not finite or not above 0, or
        /// <paramref name="inclination"/> is not finite or outside [0, π] (decision 68 of #668, decided by S. Guillet,
        /// 2026-11-23: before 11.0.0 an inclination above π threw <see cref="ArgumentException"/> at the burn and a negative
        /// one was executed); or <paramref name="holdDuration"/> is negative.</exception>
        public CombinedManeuver(double perigeeRadius, double inclination, Engine engine = null, Time minEpoch = default,
            TimeSpan holdDuration = default, CelestialItem maneuverCenter = null) : base(engine, minEpoch, holdDuration, maneuverCenter)
        {
            TargetPerigeeRadius = ApogeeHeightManeuver.CheckRadius(perigeeRadius, nameof(perigeeRadius), "perigee");
            if (!(inclination >= 0.0 && inclination <= System.Math.PI))
            {
                throw new ArgumentOutOfRangeException(nameof(inclination), inclination, "The target inclination must be finite and in [0, π] rad.");
            }

            TargetInclination = inclination;
        }

        /// <summary>
        /// Fires at apogee: r·v = 0, transitioning from positive to negative. On a nearly circular perturbed orbit, that
        /// crossing can be at the osculating perigee (#1054).
        /// </summary>
        public override double ComputeEventValue(StateVector localState) => localState.Position.Dot(localState.Velocity);
        public override CrossingDirection EventCrossingDirection => CrossingDirection.PositiveToNegative;

        /// <summary>
        /// The sine of the inclination below which an orbit has no node to wait for: 0.006°, the burn at most at that
        /// latitude. An equatorial orbit leaves the equator of the frame by about as much in a few revolutions of a low
        /// Earth orbit, the equator of date being inclined on it.
        /// </summary>
        private const double EquatorialThreshold = 1e-4;

        // The cosine of the latitude below which the burn is over a pole, to the rounding of its position
        private const double PoleThreshold = 1e-9;

        // The sine of the angle between the position and the velocity below which a state is rectilinear, to its rounding
        private const double RectilinearThreshold = 1e-12;

        /// <summary>
        /// Apogee must be nearly aligned with a node, ascending or descending (dot product > 0.9), except on an orbit within
        /// 1e-4 rad of the equator of the propagation frame, prograde or retrograde, which every point is a node of: before
        /// 13.2.0 the maneuver burned there only for an apogee near the x axis of the frame or near the node the perturbations
        /// gave the orbit (#1067).
        /// </summary>
        /// <exception cref="InvalidOperationException">The state is rectilinear, or its orbit open.</exception>
        public override bool CheckPreconditions(StateVector state)
        {
            var normal = OrbitNormal(state);
            // Read first: an open orbit has no apogee, in the equator either
            var apogee = state.ApogeeVector().NormalizeOrZero();
            return normal.X * normal.X + normal.Y * normal.Y <= EquatorialThreshold * EquatorialThreshold ||
                   System.Math.Abs(apogee.Dot(state.AscendingNodeVector().NormalizeOrZero())) > 0.9;
        }

        /// <inheritdoc />
        /// <remarks>
        /// <para>
        /// The speed of the orbit whose apsides are the radius of the state, an apsis of its orbit since r·v = 0, and
        /// <see cref="TargetPerigeeRadius"/> (#1054), the velocity turned about the radius to <see cref="TargetInclination"/>
        /// and its flight-path angle kept, as <see cref="ApogeeHeightManeuver"/> and <see cref="PerigeeHeightManeuver"/> keep
        /// the direction of the velocity: an integrator outside the library can fire at the end of a step, a little past r·v = 0, and a burn that
        /// also cancelled that angle would cost up to v sin γ more.
        /// </para>
        /// <para>
        /// Turning the velocity about the radius gives the inclination and the perigee wherever the latitude φ of the burn
        /// allows that inclination, |φ| ≤ i ≤ π − |φ|; the node then moves, by asin(tan φ / tan i₁) − asin(tan φ / tan i₂) for a
        /// northbound burn and by the opposite for a southbound one, zero for a burn at the node. Beyond, the burn is made due east or west, to the closest inclination, |φ| or π − |φ|. Before 13.2.0 the
        /// node was kept, and the inclination and the perigee missed away from it (#1067).
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidOperationException">The state is rectilinear: it has no plane to turn.</exception>
        protected override Vector3 Execute(StateVector stateVector)
        {
            var momentum = OrbitNormal(stateVector);
            double radius = stateVector.Position.Magnitude();
            var radial = stateVector.Position.NormalizeOrZero();
            double speed = System.Math.Sqrt(2.0 * stateVector.Observer.GM * TargetPerigeeRadius / (radius * (radius + TargetPerigeeRadius)));
            double sine = stateVector.Position.Dot(stateVector.Velocity) / (radius * stateVector.Velocity.Magnitude());
            var normal = TargetNormal(radial, momentum);
            return (normal.Cross(radial) * System.Math.Sqrt(1.0 - sine * sine) + radial * sine) * speed - stateVector.Velocity;
        }

        // The unit normal of the orbit; a state whose r × v is zero to the rounding of its components has none
        private static Vector3 OrbitNormal(StateVector state)
        {
            var momentum = state.SpecificAngularMomentum();
            if (!(momentum.Magnitude() > RectilinearThreshold * state.Position.Magnitude() * state.Velocity.Magnitude()))
            {
                throw new InvalidOperationException(
                    $"The state of a {nameof(CombinedManeuver)} is rectilinear (r × v = 0): it has no orbital plane to turn.");
            }

            return momentum.NormalizeOrZero();
        }

        // The normal of the plane that holds the radius and has the target inclination, or the closest one the latitude
        // allows, on the side of the node, ascending or descending, the momentum of the state gives
        private Vector3 TargetNormal(Vector3 radial, Vector3 momentum)
        {
            double sineLatitude = radial.Z;
            double cosineLatitude = System.Math.Sqrt(radial.X * radial.X + radial.Y * radial.Y);
            if (cosineLatitude < PoleThreshold)
            {
                // Over a pole every plane is polar
                return momentum.NormalizeOrZero();
            }

            // The normals of the planes that hold the radius: due east, and due north at its latitude
            var east = new Vector3(-sineLatitude * radial.X / cosineLatitude, -sineLatitude * radial.Y / cosineLatitude, cosineLatitude);
            var north = new Vector3(radial.Y / cosineLatitude, -radial.X / cosineLatitude, 0.0);

            // cos i = cos φ cos ψ, ψ the angle of the heading from due east
            // cos²φ − cos²i, from the sines where they are the accurate ones, below 45° of latitude, from the cosines above
            double sineInclination = System.Math.Sin(TargetInclination);
            double cosineInclination = System.Math.Cos(TargetInclination);
            double northward = cosineLatitude < System.Math.Abs(sineLatitude)
                ? (cosineLatitude - System.Math.Abs(cosineInclination)) * (cosineLatitude + System.Math.Abs(cosineInclination))
                : (sineInclination - sineLatitude) * (sineInclination + sineLatitude);
            if (northward <= 0.0)
            {
                return TargetInclination <= Constants.HalfPi ? east : east * -1.0;
            }

            double sineHeading = System.Math.Sqrt(northward) / cosineLatitude;
            return east * (cosineInclination / cosineLatitude) +
                   north * (momentum.Dot(north) < 0.0 ? -sineHeading : sineHeading);
        }
    }
}
