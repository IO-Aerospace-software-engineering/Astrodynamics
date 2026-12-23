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
    /// A phasing maneuver: an impulse along the velocity at the perigee that changes the period so that, after
    /// <see cref="RevolutionNumber"/> revolutions of the phasing orbit, the spacecraft is back at the perigee together
    /// with its target.
    /// </summary>
    /// <remarks>
    /// <para>
    /// N periods of the phasing orbit last the time the target takes, on its own orbit, to come back to the direction of the
    /// burn: N T₂ = N T_target − t(Δθ), with Δθ in (−π, π] the angle of the target ahead of that direction at the burn,
    /// t(Δθ) the time it takes from there to Δθ by Kepler's equation (negative for a target behind) and T_target its period.
    /// A target ahead comes back after N − 1 turns and the rest of one, a target behind after its way to the burn and N
    /// turns. The phasing orbit has the semi-major axis a₂ = (√μ T₂ / 2π)^(2/3), and the delta-V at the perigee is
    /// h₂ / r_p − h / r_p, h₂ the angular momentum of the phasing orbit and h that of the spacecraft before the burn.
    /// A burn at the osculating apogee of a nearly circular orbit perturbed by J2 takes the radius of the state for r_p
    /// (#1054). The motion of the target from the epoch of its orbit, and of both during the N revolutions, is the two-body
    /// one: perturbations move the rendezvous, and a target orbit given at the epoch of the burn brings the median miss
    /// down, not every miss. It is a first estimate (decided by S. Guillet, 2026-12-23): a precise rendezvous under J2 is a
    /// <see cref="DeltaVManeuver"/> corrected by the caller on propagations.
    /// The hold of the maneuver is set to 0.9 N T₂ when a run executes it: the last run's value, 0 before and after the
    /// re-arm of the next run (decision 51 of #668, decided by S. Guillet, 2026-11-23: before 11.0.0 a constructor took a
    /// hold that the burn replaced, and the computed one was left for good, #784).
    /// </para>
    /// <para>
    /// The target is either a target orbit, whose state at the epoch of the burn the maneuver reads, any inclination and
    /// eccentricity below 1, or a true longitude, that of a virtual target on the spacecraft's current orbit (#588): Δθ is
    /// then the difference of the true longitudes (Ω + ω + ν) and T_target the period of the spacecraft.
    /// </para>
    /// </remarks>
    public class PhasingManeuver : ImpulseManeuver
    {
        /// <summary>
        /// The true longitude of the target given to the true-longitude constructor, in radians: that of a virtual target
        /// on the spacecraft's current orbit at the epoch of the burn. NaN for a maneuver built on a target orbit.
        /// </summary>
        public double TargetTrueLongitude { get; } = double.NaN;

        /// <summary>
        /// The number N of revolutions of the phasing orbit after which the spacecraft meets its target at the perigee.
        /// </summary>
        public uint RevolutionNumber { get; }

        /// <summary>
        /// A phasing maneuver toward a target orbit: the target is the object of <paramref name="targetOrbit"/>, whose
        /// two-body motion to the direction of the burn sets the phasing orbit.
        /// </summary>
        /// <param name="targetOrbit">The orbit of the target, about the maneuver centre and in the frame the spacecraft
        /// is propagated in; its observer is the maneuver centre.</param>
        /// <param name="revolutionNumber">The number N of revolutions of the phasing orbit.</param>
        /// <param name="engine">The engine; null for the only engine of the spacecraft, which the run infers.</param>
        /// <param name="minEpoch">The earliest epoch of the burn; default(Time) for none.</param>
        /// <exception cref="ArgumentNullException"><paramref name="targetOrbit"/> is null.</exception>
        /// <exception cref="ArgumentException">The observer of <paramref name="targetOrbit"/> is not a celestial
        /// item.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="revolutionNumber"/> is 0 (#810).</exception>
        /// <remarks>
        /// Takes no hold (decision 51 of #668): the run sets it. The frame of the target is checked by
        /// <see cref="Spacecraft.SetManeuvers"/> and by the propagation (decision 65 of #668; the constructor checked it
        /// against the spacecraft of the engine before lot L5b).
        /// </remarks>
        public PhasingManeuver(OrbitalParameters.OrbitalParameters targetOrbit, uint revolutionNumber, Engine engine = null, Time minEpoch = default) :
            base(targetOrbit, engine, minEpoch, TimeSpan.Zero)
        {
            RevolutionNumber = RequireRevolutions(revolutionNumber);
        }

        /// <summary>
        /// A phasing maneuver toward a phase on the spacecraft's current orbit (#588): the target is a virtual object on
        /// the orbit of the spacecraft at the burn, at the true longitude <paramref name="trueLongitude"/> at the epoch of
        /// the burn, so that Δθ = λ − λ_sc(burn), and its angular momentum is the spacecraft's.
        /// </summary>
        /// <param name="trueLongitude">The true longitude λ = Ω + ω + ν of the virtual target at the epoch of the burn, in
        /// radians, relative to the maneuver centre in the frame of the spacecraft's state, the inertial frame of its
        /// initial orbital parameters. λ − λ_sc(burn) is the phase of the target ahead of the spacecraft along its
        /// orbit, taken modulo 2π: beyond π the target is behind. The burn is at the perigee, where λ_sc(burn) is the
        /// longitude of the perigee Ω + ω; on a nearly circular orbit perturbed by J2 it can be at the osculating apogee,
        /// where λ_sc(burn) is Ω + ω + π (#1054).</param>
        /// <param name="revolutionNumber">The number N of revolutions of the phasing orbit.</param>
        /// <param name="engine">The engine; null for the only engine of the spacecraft, which the run infers.</param>
        /// <param name="minEpoch">The earliest epoch of the burn; default(Time) for none.</param>
        /// <param name="maneuverCenter">The centre of the maneuver, the body the true longitudes are measured about; null
        /// for the centre the run infers, the observer of the initial orbit (required in SSB mode).</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="trueLongitude"/> is not finite, or
        /// <paramref name="revolutionNumber"/> is 0 (#810).</exception>
        public PhasingManeuver(double trueLongitude, uint revolutionNumber, Engine engine = null, Time minEpoch = default,
            CelestialItem maneuverCenter = null) : base(engine, minEpoch, TimeSpan.Zero, maneuverCenter)
        {
            if (!double.IsFinite(trueLongitude))
            {
                throw new ArgumentOutOfRangeException(nameof(trueLongitude), trueLongitude,
                    "The true longitude of the target must be a finite number of radians.");
            }

            TargetTrueLongitude = trueLongitude;
            RevolutionNumber = RequireRevolutions(revolutionNumber);
        }

        // The phasing orbit takes T₂ = T₁ − t(Δθ) / N, so N is at least 1 (#810, step 10 of #850): before, 0 was accepted
        // and the burn threw ArgumentException naming seconds inside the run, from the hold 0.9 N T₂ of an infinite T₂
        private static uint RequireRevolutions(uint revolutionNumber)
        {
            if (revolutionNumber == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(revolutionNumber), revolutionNumber,
                    "The number of revolutions of the phasing orbit must be 1 or more.");
            }

            return revolutionNumber;
        }

        /// <summary>
        /// Fires at perigee: r·v = 0, transitioning from negative to positive. On a nearly circular perturbed orbit, that
        /// crossing can be at the osculating apogee (#1054).
        /// </summary>
        public override double ComputeEventValue(StateVector localState) => localState.Position.Dot(localState.Velocity);
        public override CrossingDirection EventCrossingDirection => CrossingDirection.NegativeToPositive;

        /// <inheritdoc />
        /// <remarks>Pure (decision 50 of #668, decided by S. Guillet, 2026-11-23): the hold is set by the run only.</remarks>
        protected override Vector3 Execute(StateVector stateVector) => DeltaVAt(stateVector).DeltaV;

        /// <inheritdoc />
        /// <remarks>The hold of the maneuver 0.9 N T₂, written with the rest of the execution (#807): an execution that
        /// throws keeps the hold of before it.</remarks>
        internal override RunExecution PrepareInRun(StateVector localState)
        {
            var (deltaV, hold) = DeltaVAt(localState);
            return new RunExecution(deltaV, CheckHold(hold), () => HoldDuration = hold);
        }

        /// <summary>
        /// Clears the hold the last run set, back to 0 (decision 51 of #668, decided by S. Guillet, 2026-11-23), with what
        /// every maneuver clears.
        /// </summary>
        internal override void Reset()
        {
            HoldDuration = TimeSpan.Zero;
            base.Reset();
        }

        // The delta-V and the hold 0.9 N T₂: the pure core of the execution (decision 50 of #668)
        private (Vector3 DeltaV, TimeSpan Hold) DeltaVAt(StateVector stateVector)
        {
            double u = stateVector.Observer.GM;
            double radius = stateVector.Position.Magnitude();
            double t2 = TargetOrbit != null ? PeriodToTargetOrbit(stateVector) : PeriodToTrueLongitude(stateVector, radius);

            double a2 = System.Math.Pow((System.Math.Sqrt(u) * t2 / Constants.TwoPi), 2.0 / 3.0);

            // The other apsis of the phasing orbit
            double other = 2 * a2 - radius;
            if (!(other > 0.0))
            {
                throw new InvalidOperationException(
                    $"No phasing orbit of {RevolutionNumber} revolutions reaches the target from a radius of {radius:R} m: its semi-major axis would be {a2:R} m. " +
                    "Use more revolutions.");
            }

            double h2 = System.Math.Sqrt(2 * u) * System.Math.Sqrt(other * radius / (other + radius));

            double dv = h2 / radius - stateVector.SpecificAngularMomentum().Magnitude() / radius;

            return (stateVector.Velocity.NormalizeOrZero() * dv, Time.SecondsToSpan(t2 * RevolutionNumber * 0.9));
        }

        // The period of the phasing orbit toward a virtual target on the current orbit at the given true longitude (#588)
        private double PeriodToTrueLongitude(StateVector stateVector, double radius)
        {
            double deltaTrueAnomaly = TargetTrueLongitude - stateVector.TrueLongitude();
            if (deltaTrueAnomaly < 0.0)
            {
                deltaTrueAnomaly += Constants.TwoPi;
            }

            // The burn is at an apsis, r·v = 0: the perigee, or the osculating apogee on a nearly circular orbit perturbed by
            // J2 (#1054, the rule of ApogeeHeightManeuver). From the apogee, where the speed is below the circular one, the
            // orbit is r = p / (1 − e cos Δθ), the conic of eccentricity −e
            double eccentricity = radius * stateVector.Velocity.Dot(stateVector.Velocity) < stateVector.Observer.GM
                ? -stateVector.Eccentricity()
                : stateVector.Eccentricity();
            return PhasingPeriod(stateVector.Period().TotalSeconds, deltaTrueAnomaly, eccentricity, RevolutionNumber);
        }

        // The period of the phasing orbit toward the target orbit: 1/N of the time the target takes on its own orbit to come
        // back to the direction of the burn, N − 1 turns after its first passage there when it is ahead, N when it is behind.
        // By vectors about the target's angular momentum: no node, no periapsis of a circular orbit, any inclination
        private double PeriodToTargetOrbit(StateVector stateVector)
        {
            var target = TargetOrbit.ToStateVector(stateVector.Epoch);
            var normal = target.SpecificAngularMomentum().NormalizeOrZero();
            var eccentricityVector = target.EccentricityVector();
            double e = eccentricityVector.Magnitude();
            // A parabola rounds to an eccentricity on either side of 1: its period is then not finite, or longer than a span holds
            double semiMajorAxis = target.SemiMajorAxis();
            double span = RevolutionNumber * Constants.TwoPi * System.Math.Sqrt(semiMajorAxis / stateVector.Observer.GM) * semiMajorAxis;
            if (!(e < 1.0) || !(span <= LongestSpanSeconds))
            {
                throw new InvalidOperationException(
                    $"The target orbit of a {nameof(PhasingManeuver)} must be closed, and {RevolutionNumber} of its periods at most {LongestSpanSeconds:R} s: its eccentricity is {e:R} and its semi-major axis {semiMajorAxis:R} m, so the target does not come back to the direction of the burn.");
            }

            var burn = stateVector.Position;
            double ahead = AngleAbout(normal, burn, target.Position);
            double burnAnomaly = e > 0.0 ? AngleAbout(normal, eccentricityVector, burn) : 0.0;
            double turns = (ContinuousMeanAnomaly(burnAnomaly + ahead, e) - ContinuousMeanAnomaly(burnAnomaly, e)) / Constants.TwoPi;
            double period = target.Period().TotalSeconds;
            return period - turns * period / RevolutionNumber;
        }

        // Half of the longest TimeSpan, about 14 600 years: the periods and the hold are spans
        private const double LongestSpanSeconds = 4.6e11;

        // The angle from a to b about the unit vector axis, in (−π, π], of their projections on the plane normal to it
        private static double AngleAbout(in Vector3 axis, in Vector3 a, in Vector3 b) =>
            System.Math.Atan2(axis.Dot(a.Cross(b)), a.Dot(b) - axis.Dot(a) * axis.Dot(b));

        // The mean anomaly of a true anomaly of any number of turns, continuous in it, so that a target a rounding ahead or
        // behind the burn is never a whole turn away
        private static double ContinuousMeanAnomaly(double trueAnomaly, double e)
        {
            double whole = System.Math.Round(trueAnomaly / Constants.TwoPi) * Constants.TwoPi;
            return whole + KeplerEquation.EllipticMeanAnomaly(OrbitalParameters.OrbitalParameters.EllipticAnomaly(trueAnomaly - whole, e), e);
        }

        /// <summary>
        /// The time from the periapsis to the true anomaly <paramref name="phase"/> on an ellipse of period
        /// <paramref name="period"/> and eccentricity <paramref name="e"/>, t1 / (2π) (E − e sin E), E the eccentric
        /// anomaly of the phase in (−π, π). With −<paramref name="e"/>, the time from the apoapsis, the phase counted from
        /// it (#1054).
        /// </summary>
        /// <remarks>Kepler's equation by the library's one form, <see cref="KeplerEquation.EllipticMeanAnomaly"/> (#756):
        /// (1 − e) E + e (E − sin E) for 0.5 ≤ e &lt; 1, where E − e sin E cancelled near the periapsis at e → 1 (#484:
        /// 1.9e-10 of M at e = 0.999999); below e = 0.5, E − e sin E as before, bit for bit.</remarks>
        internal static double TimeToPhase(double period, double phase, double e) =>
            period / Constants.TwoPi * KeplerEquation.EllipticMeanAnomaly(OrbitalParameters.OrbitalParameters.EllipticAnomaly(phase, e), e);

        /// <summary>
        /// The period t2 = t1 − t / N of the phasing orbit of <paramref name="revolutions"/> revolutions, t the
        /// <see cref="TimeToPhase"/> of the phase on the orbit of period t1 = <paramref name="period"/>.
        /// </summary>
        internal static double PhasingPeriod(double period, double phase, double e, uint revolutions) =>
            period - TimeToPhase(period, phase, e) / revolutions;
    }
}