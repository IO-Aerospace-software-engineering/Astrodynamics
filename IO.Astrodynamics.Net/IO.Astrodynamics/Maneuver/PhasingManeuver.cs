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
    /// The target is at the true anomaly Δθ ahead of the spacecraft at the burn, Δθ = λ_target − λ_sc, the difference of
    /// their true longitudes (Ω + ω + ν) at the epoch of the burn. With t(Δθ) the time from the perigee to Δθ along the
    /// current orbit by Kepler's equation (negative for a target behind, Δθ beyond π), the phasing orbit has the period
    /// T₂ = T₁ − t(Δθ) / N and the semi-major axis a₂ = (√μ T₂ / 2π)^(2/3); the delta-V at the perigee is
    /// h₂ / r_p − h_target / r_p, h₂ the angular momentum of the phasing orbit and h_target that of the target's orbit.
    /// A burn at the osculating apogee of a nearly circular orbit perturbed by J2 takes the radius of the state for r_p and
    /// counts t(Δθ) from the apogee (#1054).
    /// The hold of the maneuver is set to 0.9 N T₂ when a run executes it: the last run's value, 0 before and after the
    /// re-arm of the next run (decision 51 of #668, decided by S. Guillet, 2026-11-23: before 11.0.0 a constructor took a
    /// hold that the burn replaced, and the computed one was left for good, #784).
    /// </para>
    /// <para>
    /// The target is either a target orbit, whose true longitude at the epoch of the burn and angular momentum the
    /// maneuver reads, or a true longitude, that of a virtual target on the spacecraft's current orbit, whose angular
    /// momentum is the spacecraft's (#588).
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
        /// true longitude at the epoch of the burn and angular momentum set the phasing orbit.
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
            // The target: the target orbit, or a virtual target on the current orbit at the given true longitude (#588)
            double targetTrueLongitude = TargetOrbit?.TrueLongitude(stateVector.Epoch) ?? TargetTrueLongitude;
            double deltaTrueAnomaly = targetTrueLongitude - stateVector.TrueLongitude();
            if (deltaTrueAnomaly < 0.0)
            {
                deltaTrueAnomaly += Constants.TwoPi;
            }

            double u = stateVector.Observer.GM;

            // The burn is at an apsis, r·v = 0: the perigee, or the osculating apogee on a nearly circular orbit perturbed by
            // J2 (#1054, the rule of ApogeeHeightManeuver). From the apogee, where the speed is below the circular one, the
            // orbit is r = p / (1 − e cos Δθ), the conic of eccentricity −e
            double radius = stateVector.Position.Magnitude();
            double eccentricity = radius * stateVector.Velocity.Dot(stateVector.Velocity) < u ? -stateVector.Eccentricity() : stateVector.Eccentricity();
            double t2 = PhasingPeriod(stateVector.Period().TotalSeconds, deltaTrueAnomaly, eccentricity, RevolutionNumber);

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

            double dv = h2 / radius - (TargetOrbit ?? stateVector).SpecificAngularMomentum().Magnitude() / radius;

            return (stateVector.Velocity.NormalizeOrZero() * dv, Time.SecondsToSpan(t2 * RevolutionNumber * 0.9));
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