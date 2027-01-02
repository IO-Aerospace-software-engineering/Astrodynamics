using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.OrbitalParameters
{
    /// <summary>
    /// Represents a state vector in orbital mechanics, including position and velocity.
    /// </summary>
    /// <remarks>
    /// This class extends `OrbitalParameters` and implements `IEquatable&#60;StateVector&#62;`.
    /// The orbital elements of a state in a rotating frame (an Earth-fixed or body-fixed frame) are those of the same state in
    /// ICRF: its velocity is relative to that frame, on whose axes no conic describes the motion (#1131).
    /// </remarks>
    public class StateVector : OrbitalParameters, IEquatable<StateVector>
    {
        private StateVector _inverse;

        /// <summary>
        /// Inclination, rad, below which (or within which of π) the orbit is equatorial: i is set to 0 (or π), Ω to 0,
        /// and ω is measured from the x axis.
        /// </summary>
        /// <remarks>
        /// The rule of SPICE OSCELT, measured on <see cref="SpiceApi.ConvertStateVectorToConicOrbitalElement(StateVector)"/>:
        /// the switch is at sin i = 1e-10 for orbits from 6 800 to 100 000 km, any speed and eccentricity (#368).
        /// Confirmed by S. Guillet on the OSCELT source, 2026-10-31.
        /// </remarks>
        internal const double EquatorialTolerance = 1e-10;

        protected override void ResetCache()
        {
            base.ResetCache();
            _inverse = null;
            _inertial = null;
        }

        // The state on inertial axes the orbital elements are those of (#1131): this state in an inertial frame
        private StateVector _inertial;
        private StateVector Inertial => _inertial ??= OnInertialAxes();

        // Whether the frame rotates relative to the ICRF, so that the velocity is not the inertial one of the conic (#1131)
        private bool IsInRotatingFrame => !ReferenceEquals(Inertial, this);

        // A vector of the inertial state, turned on the axes of the rotating frame of this state
        private Vector3 OnOwnAxes(in Vector3 inertialVector) =>
            inertialVector.Rotate(Frame.ToFrame(Inertial.Frame, Epoch).Rotation.Conjugate());

        private protected override (Vector3 Position, Vector3 Velocity) ConicState() =>
            (Position, IsInRotatingFrame ? OnOwnAxes(Inertial.Velocity) : Velocity);

        /// <summary>
        /// For 0.5 ≤ e ≤ 2 the perigee radius of a state is h²/(μ (1 + e)), as within 1e-6 of e = 1 (#758): its
        /// semi-major axis, −μ/(2ξ), cancels as e → 1, and a (1 − e) carried that rounding into the perigee radius, and
        /// through <see cref="OrbitalParameters.ToKeplerianElements()"/> into the state of the elements.
        /// </summary>
        private protected override bool PerigeeRadiusFromTheAngularMomentum() =>
            Eccentricity() is >= ConicProductsLowestEccentricity and <= ConicProductsHighestEccentricity;

        /// <summary>
        /// Gets the position vector.
        /// </summary>
        public Vector3 Position { get; private set; }

        /// <summary>
        /// Gets the velocity vector.
        /// </summary>
        public Vector3 Velocity { get; private set; }

        /// <summary>
        /// Gets the 6x6 covariance matrix representing uncertainty in position and velocity.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Optional. When set, represents the 6x6 position-velocity covariance matrix.
        /// Units should be consistent with StateVector: m² for position, m²/s for cross-terms, m²/s² for velocity.
        /// </para>
        /// <para>
        /// The matrix layout is:
        /// <code>
        ///     X       Y       Z       X_DOT   Y_DOT   Z_DOT
        /// X   σ²x
        /// Y   σxy     σ²y
        /// Z   σxz     σyz     σ²z
        /// X'  σxẋ     σyẋ     σzẋ     σ²ẋ
        /// Y'  σxẏ     σyẏ     σzẏ     σẋẏ     σ²ẏ
        /// Z'  σxż     σyż     σzż     σẋż     σẏż     σ²ż
        /// </code>
        /// </para>
        /// <para>
        /// <see cref="OrbitalParameters.ToFrame(Frame)"/> transforms the covariance with the Jacobian of the state
        /// transformation, including the angular velocity term of a rotating frame (ITRF93, TIRS, body-fixed frames).
        /// <see cref="Matrix.TransformCovariance"/> is a pure rotation, valid only between inertial frames.
        /// <see cref="RotateCovarianceToRtn"/> is a pure rotation into RTN, the convention of the conjunction
        /// analysis and of the CDM export.
        /// </para>
        /// <para>
        /// A propagation does not propagate the covariance of its initial state unless asked to
        /// (<see cref="Propagator.Variational.CovariancePropagationOptions"/> with
        /// <see cref="Propagator.Variational.CovariancePropagationMode.Covariance"/>): without it, the covariance stays on
        /// the initial orbital parameters, the propagated states carry none, and no partial derivative is evaluated.
        /// </para>
        /// </remarks>
        /// <value>A copy of the covariance the state holds, which the constructor copied too: a term set on the matrix given
        /// or on the one returned does not reach the state (#722; before 11.0.0 the state shared the caller's array).</value>
        public Matrix? Covariance => Matrix.Copy(_covariance);

        private readonly Matrix? _covariance;

        /// <summary>
        /// The part of <see cref="Covariance"/> that comes from the density of the air, which another object of the same
        /// atmosphere shares; null when it is not known. None is not null: <see cref="AtmosphereError.IsNone"/>.
        /// </summary>
        /// <remarks>
        /// Set by <see cref="WithAtmosphereError"/>, by <see cref="Ccsds.Cdm.ToStateVector"/> when the message gives it, and by a
        /// propagation of the covariance. It goes with the covariance: through <see cref="ToFrame"/>, and lost where the covariance
        /// is, at another date by two-body motion or about another observer.
        /// </remarks>
        public AtmosphereError AtmosphereError { get; }

        /// <summary>
        /// A state in the inertial axes of its centre: those of the ICRF, named GCRF about the Earth and ICRF about any other
        /// body (<see cref="ReferenceSystem.InertialFrameName"/>).
        /// </summary>
        /// <param name="position">The position vector in meters.</param>
        /// <param name="velocity">The velocity vector in meters per second.</param>
        /// <param name="observer">The observer (central body).</param>
        /// <param name="epoch">The epoch time.</param>
        /// <param name="covariance">Optional 6x6 covariance matrix representing state uncertainty (m², m²/s, m²/s²).</param>
        /// <remarks>The state that the constructor with a frame gives for <see cref="Frame.ICRF"/>, bit for bit; before 14.0.0 the
        /// frame was required (#1105).</remarks>
        public StateVector(in Vector3 position, in Vector3 velocity, ILocalizable observer, in Time epoch, Matrix? covariance = null)
            : this(position, velocity, observer, epoch, Frame.ICRF, covariance)
        {
        }

        /// <summary>
        /// A state in the frame given: <see cref="Frame.TEME"/>, the frame of a body, or any other.
        /// </summary>
        /// <param name="position">The position vector in meters.</param>
        /// <param name="velocity">The velocity vector in meters per second.</param>
        /// <param name="observer">The observer (central body).</param>
        /// <param name="epoch">The epoch time.</param>
        /// <param name="frame">The reference frame.</param>
        /// <param name="covariance">Optional 6x6 covariance matrix representing state uncertainty (m², m²/s, m²/s²).</param>
        public StateVector(in Vector3 position, in Vector3 velocity, ILocalizable observer, in Time epoch, Frame frame,
            Matrix? covariance = null) : base(observer, epoch, frame)
        {
            Position = position;
            Velocity = velocity;
            _covariance = Matrix.Copy(covariance);
        }

        // The state with what the density of the air moves of it, which its covariance was checked to hold
        internal StateVector(in Vector3 position, in Vector3 velocity, ILocalizable observer, in Time epoch, Frame frame,
            Matrix? covariance, AtmosphereError atmosphereError) : this(position, velocity, observer, epoch, frame, covariance)
        {
            AtmosphereError = atmosphereError;
        }

        /// <summary>
        /// This state, with the part of its covariance that comes from the density of the air.
        /// </summary>
        /// <param name="error">That part, along the RTN axes of this state; null for a state that says nothing of it.</param>
        /// <returns>The same position, velocity and covariance, with <see cref="AtmosphereError"/>.</returns>
        /// <remarks>
        /// The covariance does not change: it holds that part already. A collision probability counts once what two states share
        /// (<see cref="Ssa.CollisionProbability.Of"/>); nothing else reads it.
        /// </remarks>
        /// <exception cref="InvalidOperationException">The state carries no covariance, or is rectilinear and has no RTN
        /// axes.</exception>
        /// <exception cref="ArgumentException">The covariance cannot hold that part: what it leaves for the other errors is negative,
        /// beyond what the rounding of its terms explains (the bound of <see cref="WithRemediatedCovariance"/>).</exception>
        public StateVector WithAtmosphereError(AtmosphereError error)
        {
            if (error is not null)
            {
                if (_covariance is not { } covariance)
                {
                    throw new InvalidOperationException(
                        "The state vector carries no covariance: the error of the density of the air is a part of one.");
                }

                if (error.RefusalFor(RotateCovarianceToRtn(covariance)) is { } refusal)
                {
                    throw new ArgumentException($"The covariance of the state cannot hold that error: {refusal}.", nameof(error));
                }
            }

            return new StateVector(Position, Velocity, Observer, Epoch, Frame, _covariance, error);
        }

        public override StateVector ToStateVector()
        {
            return this;
        }

        /// <inheritdoc cref="OrbitalParameters.ToFrame(Frame)"/>
        /// <returns>The state vector in <paramref name="frame"/>: this state when it is in that frame (R20 of #668: typed as
        /// a state vector, bit for bit the conversion of <see cref="OrbitalParameters.ToFrame(Frame)"/>).</returns>
        public override StateVector ToFrame(Frame frame)
        {
            return (StateVector)base.ToFrame(frame);
        }

        /// <inheritdoc cref="OrbitalParameters.RelativeTo"/>
        /// <returns>The state vector relative to <paramref name="localizable"/>: this state when it is its observer (R20 of
        /// #668: typed as a state vector, bit for bit the conversion of <see cref="OrbitalParameters.RelativeTo"/>).</returns>
        public override StateVector RelativeTo(ILocalizable localizable, Aberration aberration = Aberration.None)
        {
            return (StateVector)base.RelativeTo(localizable, aberration);
        }

        /// <summary>
        /// The state vector at a given epoch: this state, with its covariance, at the instant of <see cref="OrbitalParameters.Epoch"/>;
        /// the two-body motion of <see cref="OrbitalParameters.AtEpoch"/>, without a covariance, at any other instant.
        /// </summary>
        /// <param name="epoch">The epoch of the state vector.</param>
        /// <returns>The state vector at <paramref name="epoch"/>, tagged as <paramref name="epoch"/> is.</returns>
        /// <remarks>
        /// <para>
        /// At the instant of <see cref="OrbitalParameters.Epoch"/>, in any time scale (the criterion of
        /// <see cref="OrbitalParameters.AtEpoch"/>, which counts no time there), the state is this one, position, velocity
        /// and <see cref="Covariance"/> unchanged, its epoch tagged as <paramref name="epoch"/> is (#551). It is no longer
        /// the round trip through the Keplerian elements of <see cref="OrbitalParameters.AtEpoch"/>, which lost the
        /// covariance and moved the state by the rounding of the conversions.
        /// </para>
        /// <para>
        /// At any other instant the covariance is not carried: moving it to <paramref name="epoch"/> would take the state
        /// transition matrix of the motion, which this conversion does not compute. A covariance at another epoch is the
        /// one of a propagation with <see cref="Propagator.Variational.CovariancePropagationOptions"/>.
        /// </para>
        /// <para>
        /// The motion of a state in a rotating frame (an Earth-fixed or body-fixed frame) is that of its inertial velocity:
        /// the state in ICRF moved to <paramref name="epoch"/>, then given in the frame of this state there (#1129; before
        /// 13.10.0 the velocity relative to the rotating frame was taken for the inertial one, 187 km off after 600 s in
        /// low orbit from an ITRF state).
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the mean anomaly at the epoch or the eccentricity is not finite (#453).
        /// </exception>
        /// <exception cref="InvalidOperationException">At another instant, the GM of the observer is not finite and above 0,
        /// which the two-body motion needs: a Lagrange point or a site has none, nor a body read from kernels that hold no
        /// <c>BODYnnn_GM</c> (#863, decided by S. Guillet, 2026-12-05; before, the eccentricity error of the elements).</exception>
        public override StateVector ToStateVector(Time epoch)
        {
            if (epoch.ToTdb() != Epoch.ToTdb())
            {
                // The two-body motion is that of the inertial velocity (#1129)
                var inertial = OnInertialAxes();
                return ReferenceEquals(inertial, this)
                    ? base.ToStateVector(epoch)
                    : inertial.ToStateVector(epoch).ToFrame(Frame);
            }

            return epoch.EqualsExact(Epoch) ? this : new StateVector(Position, Velocity, Observer, epoch, Frame, Covariance, AtmosphereError);
        }

        /// <summary>
        /// The semi-major axis of the conic, −μ/(2ξ) with ξ the specific orbital energy; +Infinity for e = 1 exactly and
        /// for ξ = 0.
        /// </summary>
        /// <returns>The semi-major axis, m: negative for a hyperbola.</returns>
        /// <remarks>Within 1e-6 of e = 1 (<see cref="OrbitalParameters.IsParabolic"/>) it is the conic's since 11.0.0, about
        /// 1.4e10 km at |e − 1| = 5e-7 (#459, option 1, decided by S. Guillet, 2026-11-17; +Infinity before): ξ cancels
        /// there, so it carries about ε v²/(2|ξ|) of relative rounding, 2e-10 at |e − 1| = 5e-7. The anomalies of the band
        /// stay Barker's.</remarks>
        public override double SemiMajorAxis()
        {
            if (IsInRotatingFrame)
            {
                return Inertial.SemiMajorAxis();
            }

            if (_semiMajorAxis.HasValue)
            {
                return _semiMajorAxis.Value;
            }

            // A parabola has no finite semi-major axis, nor a state of zero energy, whose −μ/(2ξ) is ±∞ by the sign of its
            // zero (e can round off 1 while ξ rounds to 0); every other conic has −μ/(2ξ) (#459)
            double energy = SpecificOrbitalEnergy();
            _semiMajorAxis = Eccentricity() == 1.0 || energy == 0.0 ? double.PositiveInfinity : -(Observer.GM / (2.0 * energy));

            return _semiMajorAxis.Value;
        }

        /// <summary>
        /// Calculates the eccentricity vector.
        /// </summary>
        /// <returns></returns>
        public override double Eccentricity()
        {
            if (IsInRotatingFrame)
            {
                return Inertial.Eccentricity();
            }

            _eccentricity ??= EccentricityVector().Magnitude();
            return _eccentricity.Value;
        }

        /// <summary>
        /// Calculates the inclination.
        /// </summary>
        /// <returns></returns>
        /// <remarks>
        /// A rectilinear state has no orbit plane, so no inclination, ascending node or argument of periapsis, and no
        /// Keplerian or equinoctial elements: before 11.0.0 they were those of an equatorial orbit (i = 0, Ω = 0, ω = π)
        /// (#687). Only r × v = 0 exactly throws; a state close to it is ill-conditioned, its plane the direction of a small
        /// angular momentum. The eccentricity (1) and true anomaly (π) of a moving state off the centre, the limits of every
        /// nearby orbit, are kept.
        /// </remarks>
        /// <exception cref="InvalidOperationException">The state is rectilinear (r × v = 0: a radial motion, a zero velocity,
        /// or the centre), or not finite: it has no orbit plane (#687).</exception>
        public override double Inclination()
        {
            if (IsInRotatingFrame)
            {
                return Inertial.Inclination();
            }

            if (!_inclination.HasValue)
            {
                ThrowIfRectilinear(NoOrbitPlane);

                // atan2 of the two components of h, well conditioned near 0 and π, where acos of h_z / |h| is not
                var h = SpecificAngularMomentum();
                double inclination = System.Math.Atan2(System.Math.Sqrt(h.X * h.X + h.Y * h.Y), h.Z);

                // An orbit within EquatorialTolerance of the equator is equatorial: its node is undefined, so Ω = 0 and
                // ω is measured from the x axis, as SPICE OSCELT does
                if (inclination < EquatorialTolerance)
                {
                    inclination = 0.0;
                }
                else if (System.Math.PI - inclination < EquatorialTolerance)
                {
                    inclination = System.Math.PI;
                }

                _inclination = inclination;
            }

            return _inclination.Value;
        }

        /// <summary>
        /// Calculates the right ascension of the ascending node.
        /// </summary>
        /// <returns></returns>
        /// <exception cref="InvalidOperationException">The state is rectilinear (r × v = 0: a radial motion, a zero velocity,
        /// or the centre), or not finite: it has no orbit plane (#687).</exception>
        public override double AscendingNode()
        {
            if (IsInRotatingFrame)
            {
                return Inertial.AscendingNode();
            }

            if (_ascendingNode.HasValue)
            {
                return _ascendingNode.Value;
            }

            Vector3 n = AscendingNodeVector();

            if (n.Magnitude() == 0.0)
            {
                _ascendingNode = 0.0;
                return _ascendingNode.Value;
            }

            _ascendingNode = SpecialFunctions.NormalizeAngle(System.Math.Atan2(n.Y, n.X));


            return _ascendingNode.Value;
        }

        /// <summary>
        /// The vector to the ascending node, on the axes of <see cref="OrbitalParameters.Frame"/>.
        /// </summary>
        /// <returns>The vector to the node; for a state in a rotating frame, the node on the equator of the ICRF, as
        /// <see cref="AscendingNode"/>, on the axes of that frame (#1131).</returns>
        /// <exception cref="InvalidOperationException">The state is rectilinear or not finite: it has no orbit plane
        /// (#687).</exception>
        public override Vector3 AscendingNodeVector() =>
            IsInRotatingFrame ? OnOwnAxes(Inertial.AscendingNodeVector()) : base.AscendingNodeVector();

        /// <inheritdoc/>
        /// <returns>The elements: those of the state in ICRF, labelled <see cref="Frames.Frame.ICRF"/>, for a state in a
        /// rotating frame (an Earth-fixed or body-fixed frame), where no conic describes the motion (#1131).</returns>
        public override KeplerianElements ToKeplerianElements() =>
            IsInRotatingFrame ? Inertial.ToKeplerianElements() : base.ToKeplerianElements();

        /// <inheritdoc/>
        /// <returns>The elements at <paramref name="epoch"/>: those of the state in ICRF, labelled
        /// <see cref="Frames.Frame.ICRF"/>, for a state in a rotating frame (#1131).</returns>
        public override KeplerianElements ToKeplerianElements(Time epoch) =>
            IsInRotatingFrame ? Inertial.ToKeplerianElements(epoch) : base.ToKeplerianElements(epoch);

        /// <inheritdoc/>
        /// <returns>The elements: those of the state in ICRF, labelled <see cref="Frames.Frame.ICRF"/>, for a state in a
        /// rotating frame (#1131).</returns>
        public override EquinoctialElements ToEquinoctial() =>
            IsInRotatingFrame ? Inertial.ToEquinoctial() : base.ToEquinoctial();

        /// <inheritdoc/>
        /// <returns>The elements at <paramref name="epoch"/>: those of the state in ICRF, labelled
        /// <see cref="Frames.Frame.ICRF"/>, for a state in a rotating frame (#1131); <see cref="ToStateVector(Time)"/>
        /// gives the state in the frame of this one.</returns>
        public override OrbitalParameters AtEpoch(Time epoch) =>
            IsInRotatingFrame ? Inertial.AtEpoch(epoch) : base.AtEpoch(epoch);

        /// <summary>
        /// Calculates the argument of periapsis.
        /// </summary>
        /// <returns></returns>
        /// <exception cref="InvalidOperationException">The state is rectilinear (r × v = 0: a radial motion, a zero velocity,
        /// or the centre), or not finite: it has no orbit plane (#687).</exception>
        public override double ArgumentOfPeriapsis()
        {
            if (IsInRotatingFrame)
            {
                return Inertial.ArgumentOfPeriapsis();
            }

            if (_periapsisArgument.HasValue)
            {
                return _periapsisArgument.Value;
            }

            var n = AscendingNodeVector();
            var e = EccentricityVector();

            if (e == Vector3.Zero)
            {
                return 0.0;
            }

            if (n == Vector3.Zero)
            {
                _periapsisArgument = System.Math.Atan2(e.Y, e.X);
                if (Inclination() > Constants.HalfPi)
                {
                    _periapsisArgument = SpecialFunctions.NormalizeAngle(-_periapsisArgument.Value);
                    return _periapsisArgument!.Value;
                }
            }

            _periapsisArgument = AngleInOrbitPlane(n, e);

            return _periapsisArgument.Value;
        }

        /// <summary>
        /// Calculates the mean anomaly.
        /// </summary>
        /// <returns>Kepler's equation of the eccentric anomaly, in the forms that do not cancel near the periapsis at
        /// e → 1 for 0.5 ≤ e ≤ 2 (#484; before 11.0.0, up to 1.9e-10 of M off at e = 0.999999); Barker's within 1e-6 of
        /// e = 1.</returns>
        /// <exception cref="InvalidOperationException">The state is at the centre (r = 0), where its eccentricity vector is
        /// zero and its anomaly counts from a node it does not have, or not finite (#687).</exception>
        public override double MeanAnomaly()
        {
            if (IsInRotatingFrame)
            {
                return Inertial.MeanAnomaly();
            }

            double ea = EccentricAnomaly(TrueAnomaly());

            // Kepler's equation in the forms that do not cancel near the periapsis at e → 1 (#484)
            if (IsElliptical())
            {
                _meanAnomaly ??= KeplerEquation.EllipticMeanAnomaly(ea, Eccentricity());
            }
            else if (IsParabolic())
            {
                _meanAnomaly ??= ea + System.Math.Pow(ea, 3.0) / 3.0;
            }
            else if (IsHyperbolic())
            {
                _meanAnomaly ??= KeplerEquation.HyperbolicMeanAnomaly(ea, Eccentricity());
            }

            // No conic has a non-finite eccentricity: the state is not finite and has no elements (#687; the message of an
            // empty Nullable before)
            if (!_meanAnomaly.HasValue)
            {
                ThrowIfRectilinear(NoOrbitPlane);
                throw new InvalidOperationException(
                    $"No conic has the eccentricity e = {Eccentricity():R} of this state: its mean anomaly is undefined (#476).");
            }

            return _meanAnomaly!.Value;
        }

        /// <summary>
        /// Calculates the true anomaly.
        /// </summary>
        /// <returns></returns>
        /// <exception cref="InvalidOperationException">The state is at the centre (r = 0), where its eccentricity vector is
        /// zero and its anomaly counts from a node it does not have, or not finite (#687).</exception>
        public override double TrueAnomaly()
        {
            if (IsInRotatingFrame)
            {
                return Inertial.TrueAnomaly();
            }

            if (_trueAnomaly.HasValue)
            {
                return _trueAnomaly.Value;
            }

            var sv = ToStateVector();

            // A circular orbit, inclined or not, counts it from the node (#398): an equatorial orbit has the x axis for node
            // and Ω = 0 (Inclination), so the same formula gives its true longitude
            if (IsCircular())
            {
                _trueAnomaly = CircularTrueAnomaly();
                return _trueAnomaly.Value;
            }

            _trueAnomaly = AngleInOrbitPlane(EccentricityVector(), sv.Position);

            return _trueAnomaly.Value;
        }

        /// <summary>
        /// Calculates the true anomaly for a circular orbit: the argument of latitude u, the angle from the node to the
        /// position, less the argument of periapsis.
        /// </summary>
        /// <remarks>
        /// The argument of latitude is the special case of D. A. Vallado, <i>Fundamentals of Astrodynamics and
        /// Applications</i>, 4th edition, Microcosm Press, 2013, section 2.5, algorithm 9 (RV2COE) for a circular
        /// inclined orbit (confirmed by S. Guillet, 2026-10-17). It holds at every inclination: an equatorial orbit has the x
        /// axis for node (<see cref="OrbitalParameters.AscendingNodeVector"/>). The x axis lies in the orbit plane only
        /// when the orbit is equatorial or its node is on it, so a true longitude counted from it moved a near-circular
        /// orbit inclined by 1e-10 to 1e-3 rad along its orbit, by up to decimetres in GEO (#398).
        /// </remarks>
        /// <returns>The true anomaly in radians.</returns>
        private double CircularTrueAnomaly()
        {
            var sv = ToStateVector();
            var omega = AscendingNodeVector();
            var v = AngleInOrbitPlane(omega, sv.Position);

            return SpecialFunctions.NormalizeAngle(v - ArgumentOfPeriapsis());
        }

        /// <summary>
        /// The unit vector from the observer to the periapsis: the part of the eccentricity vector in the orbit plane,
        /// e − (e · ĥ) ĥ (projected twice), normalized, and the unit node vector, where ω = 0 counts from, when that part
        /// is zero (x̂ for an equatorial orbit) (#686). The raw eccentricity vector of a near-circular state is rounding
        /// noise whose part out of the plane, about ε absolute, made its direction leave the plane.
        /// </summary>
        internal override Vector3 PeriapsisDirection()
        {
            var e = EccentricityVector();
            var hHat = SpecificAngularMomentum().NormalizeOrZero();
            var inPlane = e - hHat * e.Dot(hHat);

            // A second projection removes what the first left out of the plane, about ε |e| absolute, which is not small
            // against the part in the plane when the eccentricity vector is rounding noise (classical Gram-Schmidt twice)
            inPlane -= hHat * inPlane.Dot(hHat);
            double m = inPlane.Magnitude();
            if (m > 0.0)
            {
                return inPlane / m;
            }

            return AscendingNodeVector().NormalizeOrZero();
        }

        /// <summary>
        /// The angle from <paramref name="from"/> to <paramref name="to"/>, in [0, 2π), counted positive about the
        /// angular momentum: atan2(ĥ · (from × to), from · to).
        /// </summary>
        /// <remarks>
        /// Well conditioned at every angle, where the acos of the normalized dot product loses about half the digits
        /// near 0 and π: near an apsis, a node or the reference direction (#368).
        /// </remarks>
        private double AngleInOrbitPlane(in Vector3 from, in Vector3 to)
        {
            var hHat = SpecificAngularMomentum().NormalizeOrZero();
            double angle = System.Math.Atan2(hHat.Dot(from.Cross(to)), from.Dot(to));
            return SpecialFunctions.NormalizeAngle(angle);
        }

        #region Operators

        /// <summary>
        /// Adds two state vectors.
        /// </summary>
        /// <param name="sv1">The first state vector.</param>
        /// <param name="sv2">The second state vector.</param>
        /// <returns>The resulting state vector after addition.</returns>
        /// <exception cref="ArgumentException">Thrown when the state vectors have different frames or epochs.</exception>
        public static StateVector operator +(StateVector sv1, StateVector sv2)
        {
            if (sv1.Epoch != sv2.Epoch || sv1.Frame != sv2.Frame)
            {
                throw new ArgumentException("State vector must have the same frame and the same epoch");
            }

            return new StateVector(sv1.Position + sv2.Position, sv1.Velocity + sv2.Velocity, sv2.Observer, sv1.Epoch, sv2.Frame);
        }

        /// <summary>
        /// Updates the position vector.
        /// </summary>
        /// <param name="position">The new position vector.</param>
        internal void UpdatePosition(in Vector3 position)
        {
            ResetCache();
            Position = position;
        }

        /// <summary>
        /// Updates the velocity vector.
        /// </summary>
        /// <param name="velocity">The new velocity vector.</param>
        internal void UpdateVelocity(in Vector3 velocity)
        {
            ResetCache();
            Velocity = velocity;
        }

        /// <summary>
        /// Converts the state vector to an array.
        /// </summary>
        /// <returns>An array containing the position and velocity components.</returns>
        public double[] ToArray()
        {
            return [Position.X, Position.Y, Position.Z, Velocity.X, Velocity.Y, Velocity.Z];
        }

        /// <summary>
        /// Gets the inverse of the state vector.
        /// </summary>
        /// <returns>The inverse state vector with preserved covariance.</returns>
        public StateVector Inverse()
        {
            if (_inverse is not null)
            {
                return _inverse;
            }

            _inverse ??= new StateVector(Position.Inverse(), Velocity.Inverse(), Observer, Epoch, Frame, Covariance, AtmosphereError?.Opposite());
            return _inverse;
        }


        private const string NoOrbitPlane = "orbit plane, so no inclination, ascending node, argument of periapsis or elements";

        // A rectilinear state (r × v = 0, the condition of RtnProcessNoise) or a non-finite one, which fails the comparisons,
        // has no orbit plane and no RTN frame (#687)
        private void ThrowIfRectilinear(string what)
        {
            double h = Position.Cross(Velocity).Magnitude();
            double r = Position.Magnitude();
            if (!(h > 0.0) || !(r > 0.0))
            {
                throw new InvalidOperationException(
                    $"The state vector (position {Position}, velocity {Velocity}) is rectilinear (r × v = 0) or not finite, and has no {what}.");
            }
        }

        /// <summary>
        /// Computes the 3x3 rotation matrix from the axes of the frame of this state to the RTN (Radial-Transverse-Normal)
        /// frame. R = r_hat, T = (h × r) normalized, N = (r × v) normalized, v the inertial velocity.
        /// </summary>
        /// <returns>A 3x3 rotation matrix whose rows are the R, T, N unit vectors on the axes of <see cref="OrbitalParameters.Frame"/>.</returns>
        /// <remarks>
        /// The RTN frame is that of the inertial velocity whatever the frame of the state: for a state in a rotating frame (an
        /// Earth-fixed or body-fixed frame), r × v is taken in ICRF and turned back on the axes of that frame (#1129; before
        /// 13.10.0 the velocity relative to the rotating frame was used, and a geostationary state in ITRF had no RTN frame).
        /// The frame needs r × v ≠ 0 (CCSDS 508.0-B-1, the RTN frame of the CDM): no rotation represents it for a rectilinear
        /// state. Only r × v = 0 exactly throws; near it the T and N axes are those of a small angular momentum.
        /// </remarks>
        /// <exception cref="InvalidOperationException">The state is rectilinear (r × v = 0: a radial motion, a zero velocity,
        /// or the centre), or not finite: it has no RTN frame (#687; a matrix with zero rows was used before 11.0.0).</exception>
        public Matrix CreateRtnRotation()
        {
            var inertial = OnInertialAxes();
            if (!ReferenceEquals(inertial, this))
            {
                return inertial.CreateRtnRotation() * Matrix.FromQuaternion(Frame.ToFrame(inertial.Frame, Epoch).Rotation);
            }

            ThrowIfRectilinear("RTN frame");
            var r = Position.NormalizeOrZero();
            var h = Position.Cross(Velocity).NormalizeOrZero();
            var t = h.Cross(r).NormalizeOrZero();
            return Matrix.FromRowVectors(r, t, h);
        }

        /// <summary>
        /// Computes the 3x3 rotation matrix from the inertial frame to the TNW axes: T = v / |v| along the
        /// velocity, W = (r × v) / |r × v| normal to the orbit (the N of RTN), N = W × T in the orbit plane, toward the centre
        /// on a circular orbit.
        /// </summary>
        /// <returns>A 3x3 rotation matrix whose rows are the T, N, W unit vectors in inertial coordinates.</returns>
        /// <exception cref="InvalidOperationException">The state is rectilinear (r × v = 0) or not finite: it has no TNW
        /// axes, as it has no RTN frame (<see cref="CreateRtnRotation"/>).</exception>
        internal Matrix CreateTnwRotation()
        {
            ThrowIfRectilinear("TNW axes");
            var t = Velocity.NormalizeOrZero();
            var w = Position.Cross(Velocity).NormalizeOrZero();
            return Matrix.FromRowVectors(t, w.Cross(t).NormalizeOrZero(), w);
        }

        /// <summary>
        /// The rate at which the RTN axes of this inertial state turn about N on its two-body motion, h / |r|² with
        /// h = |r × v|: the rate of the direction of r.
        /// </summary>
        /// <returns>The rate (rad/s), positive.</returns>
        internal double RtnRotationRate() => Position.Cross(Velocity).Magnitude() / Position.Dot(Position);

        /// <summary>
        /// The rate at which the TNW axes of this inertial state turn about W on its two-body motion: the rate of the direction
        /// of v, (v × a) · W / |v|² = GM h / (|r|³ |v|²) with a = −GM r / |r|³ and h = |r × v|.
        /// </summary>
        /// <returns>The rate (rad/s), positive; <see cref="RtnRotationRate"/> on a circular orbit.</returns>
        /// <exception cref="InvalidOperationException">The GM of the observer is not finite and above 0.</exception>
        internal double TnwRotationRate()
        {
            double gm = ObserverGravitationalParameter(Observer, "the state", "the rotation rate of the TNW axes");
            double r = Position.Magnitude();
            return gm * Position.Cross(Velocity).Magnitude() / (r * r * r * Velocity.Dot(Velocity));
        }

        /// <summary>
        /// The state on inertial axes, on which the local axes of the orbit (RTN, TNW) are defined: this state when its frame
        /// does not rotate relative to the ICRF, otherwise (an Earth-fixed frame, a body-fixed frame) this state in ICRF, whose
        /// velocity is the inertial one, as <see cref="Ccsds.Cdm.ToStateVector"/> takes an ITRF state.
        /// </summary>
        /// <returns>This state, or this state in <see cref="Frames.Frame.ICRF"/>.</returns>
        internal StateVector OnInertialAxes() =>
            Propagator.PropagatorBase.IsInertialPropagationFrame(Frame) || SpiceApi.IsTeme(Frame) ||
            Frame.GetStateOrientationToIcrf(Epoch).AngularVelocity == Vector3.Zero ? this : ToFrame(Frames.Frame.ICRF);

        /// <summary>
        /// Rotates a vector from the axes of the frame of this state to its RTN frame (<see cref="CreateRtnRotation"/>).
        /// </summary>
        /// <param name="inertialVector">A vector on the axes of <see cref="OrbitalParameters.Frame"/>, an inertial frame or not.</param>
        /// <returns>The vector expressed in RTN coordinates.</returns>
        /// <remarks>A pure rotation: a velocity relative to a rotating frame stays one, on the RTN axes.</remarks>
        /// <exception cref="InvalidOperationException">The state is rectilinear (r × v = 0: a radial motion, a zero velocity,
        /// or the centre), or not finite: it has no RTN frame (#687; a matrix with zero rows was used before 11.0.0).</exception>
        public Vector3 ToRtn(Vector3 inertialVector)
        {
            var rtn = CreateRtnRotation();
            var rotated = rtn * new[] { inertialVector.X, inertialVector.Y, inertialVector.Z };
            return new Vector3(rotated[0], rotated[1], rotated[2]);
        }

        /// <summary>
        /// Rotates a vector from the RTN frame of this state (<see cref="CreateRtnRotation"/>) to the axes of its frame.
        /// </summary>
        /// <param name="rtnVector">A vector expressed in RTN coordinates.</param>
        /// <returns>The vector on the axes of <see cref="OrbitalParameters.Frame"/>.</returns>
        /// <exception cref="InvalidOperationException">The state is rectilinear (r × v = 0: a radial motion, a zero velocity,
        /// or the centre), or not finite: it has no RTN frame (#687; a matrix with zero rows was used before 11.0.0).</exception>
        public Vector3 FromRtn(Vector3 rtnVector)
        {
            var rtn = CreateRtnRotation();
            var rotated = rtn.Transpose() * new[] { rtnVector.X, rtnVector.Y, rtnVector.Z };
            return new Vector3(rotated[0], rotated[1], rotated[2]);
        }

        /// <summary>
        /// Rotates a 6x6 position-velocity covariance matrix from the frame of this state to RTN.
        /// Uses the block-diagonal rotation: C_RTN = R_6x6 * C_ICRF * R_6x6^T
        /// where R_6x6 = diag(R_3x3, R_3x3).
        /// </summary>
        /// <param name="covarianceIcrf">A 6x6 covariance matrix in the frame of this state, as <see cref="Covariance"/>
        /// (units: m², m²/s, m²/s²).</param>
        /// <returns>The 6x6 covariance matrix in RTN coordinates.</returns>
        /// <remarks>
        /// This is a pure rotation: the rotation rate of the RTN frame is deliberately not applied to the velocity
        /// block. The velocity covariance is the inertial one, expressed along the R, T and N axes. This is the
        /// convention used by the conjunction analysis and by the CDM export, whose covariance is given in RTN at
        /// TCA. It differs from <see cref="OrbitalParameters.ToFrame(Frame)"/>, which applies the full Jacobian of a
        /// rotating frame.
        /// <para>
        /// The covariance of a state in a rotating frame (an Earth-fixed or body-fixed frame) is first taken to ICRF by that
        /// Jacobian, then turned on the RTN axes of the state in ICRF (#1129; before 13.10.0 it was turned as if the frame were
        /// inertial, on the axes of the velocity relative to it).
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidOperationException">The state is rectilinear (r × v = 0: a radial motion, a zero velocity,
        /// or the centre), or not finite: it has no RTN frame (#687; a matrix with zero rows was used before 11.0.0).</exception>
        public Matrix RotateCovarianceToRtn(Matrix covarianceIcrf)
        {
            if (!ReferenceEquals(OnInertialAxes(), this))
            {
                var inertial = new StateVector(Position, Velocity, Observer, Epoch, Frame, covarianceIcrf).OnInertialAxes();
                return inertial.RotateCovarianceToRtn(inertial.Covariance!.Value);
            }

            var rotation = CreateRtnRotation();
            var rot6X6 = Matrix.CreateBlockDiagonal(rotation, rotation);
            return rot6X6 * covarianceIcrf * rot6X6.Transpose();
        }

        /// <summary>
        /// Remediate the covariance of this state when rounding made it indefinite, so that a propagation of the
        /// covariance accepts it: the negative eigenvalues of its correlation matrix C = D^(-1/2) P D^(-1/2), D = diag(P),
        /// set to zero, C' = V max(Λ, 0) Vᵀ, P'_ij = C'_ij √(P_ii P_jj), the covariances of a zero variance set to zero
        /// (eigenvalue clipping, D. T. Hall, M. D. Hejduk, L. C. Johnson, <i>Remediating non-positive definite state
        /// covariances for collision probability estimation</i>, AAS 17-567, 2017; confirmed by S. Guillet, 2026-10-18).
        /// </summary>
        /// <returns>The state to propagate, whether the covariance was remediated, and the smallest eigenvalue of its
        /// correlation matrix.</returns>
        /// <remarks>
        /// <para>
        /// The propagation of the covariance (<see cref="Propagator.Variational.CovariancePropagationOptions"/> with
        /// <see cref="Propagator.Variational.CovariancePropagationMode.Covariance"/>) rejects a covariance that is not
        /// positive semi-definite, and never corrects it; the conjunction analysis remediates it, and raises
        /// <see cref="Ssa.EncounterQualityFlags.CovarianceRemediated"/>. This method is the remediation of the analysis,
        /// the same code and tolerances, for a user who wants to propagate such a covariance explicitly: call it first,
        /// then propagate <see cref="CovarianceRemediation.State"/>.
        /// </para>
        /// <para>
        /// A covariance that the propagation accepts (each asymmetry within 1e-12 of √(P_ii P_jj), the smallest eigenvalue
        /// of C at least −1e-12 of its trace) is returned as it is: the state itself, not remediated. The clipping is made
        /// in the frame of this state, as the analysis and the propagator take the covariance, when the depth of its defect
        /// passes the bound below there, and in the RTN frame of this state, rotated back, when it passes there only; it
        /// depends on the axes: clipped in RTN, the same covariance comes out different (by 4.2e-5 of √(P_ii P_jj) for a
        /// correlation of −1.0001).
        /// <see cref="CovarianceRemediation.SmallestCorrelationEigenvalue"/> says how far from positive semi-definite the
        /// covariance was.
        /// </para>
        /// <para>
        /// The depth of the defect is bounded (#443, decided by S. Guillet, 2026-11-17): the smallest eigenvalue of C must be
        /// at least −1e-3 of its trace in the frame of this state, or in its RTN frame (the frame of the covariances of a
        /// CDM). Rounding every element of a positive semi-definite covariance to 4 significant digits, in the frame it was
        /// rounded in, stays within it (8.34e-4 of the trace at worst, by Weyl's inequality); a correlation of −1.01 in RTN
        /// does not (1.67e-3), nor −10, which was remediated before 11.0.0 by a change of 5.5 times the values.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidOperationException">The state carries no covariance, or one that rounding does not
        /// explain: not 6×6, a value that is not finite, a negative variance, an asymmetry beyond the tolerance, or a defect
        /// deeper than the bound in both frames, its depth in the message (#443).</exception>
        public CovarianceRemediation WithRemediatedCovariance()
        {
            if (!Covariance.HasValue)
                throw new InvalidOperationException("The state vector carries no covariance to remediate.");

            var refusal = Propagator.PropagatorBase.RemediateInitialCovariance(Covariance.Value, this, out var remediated,
                out double smallestEigenvalue);
            if (refusal != null)
                throw new InvalidOperationException(
                    $"The covariance of the state vector cannot be remediated, rounding does not explain it: {refusal}");

            return remediated.HasValue
                ? new CovarianceRemediation(new StateVector(Position, Velocity, Observer, Epoch, Frame, remediated, AtmosphereError),
                    true, smallestEigenvalue)
                : new CovarianceRemediation(this, false, smallestEigenvalue);
        }

        /// <summary>
        /// Rotates a 6x6 position-velocity covariance matrix from the RTN frame defined by this state to the frame of this
        /// state. Inverse of <see cref="RotateCovarianceToRtn"/>: C_ICRF = R_6x6^T * C_RTN * R_6x6, then the Jacobian of
        /// <see cref="ToFrame"/> for a state in a rotating frame (#1129).
        /// </summary>
        /// <param name="covarianceRtn">A 6x6 covariance matrix in RTN coordinates (units: m², m²/s, m²/s²).</param>
        /// <returns>The 6x6 covariance matrix in the frame of this state, which a state of the same frame can carry.</returns>
        /// <exception cref="InvalidOperationException">The state is rectilinear (r × v = 0: a radial motion, a zero velocity,
        /// or the centre), or not finite: it has no RTN frame (#687; a matrix with zero rows was used before 11.0.0).</exception>
        public Matrix RotateCovarianceFromRtn(Matrix covarianceRtn)
        {
            var inertial = OnInertialAxes();
            if (!ReferenceEquals(inertial, this))
            {
                return new StateVector(inertial.Position, inertial.Velocity, Observer, Epoch, inertial.Frame,
                    inertial.RotateCovarianceFromRtn(covarianceRtn)).ToFrame(Frame).Covariance!.Value;
            }

            var rotation = CreateRtnRotation();
            var rot6X6 = Matrix.CreateBlockDiagonal(rotation, rotation);
            return rot6X6.Transpose() * covarianceRtn * rot6X6;
        }

        public bool Equals(StateVector other)
        {
            if (ReferenceEquals(null, other)) return false;
            if (ReferenceEquals(this, other)) return true;
            return GetType() == other.GetType() && Position.Equals(other.Position) && Velocity.Equals(other.Velocity) && HasSameReference(other);
        }

        public override bool Equals(object obj)
        {
            if (ReferenceEquals(null, obj)) return false;
            if (ReferenceEquals(this, obj)) return true;
            if (obj.GetType() != this.GetType()) return false;
            return Equals((StateVector)obj);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(base.GetHashCode(), Position, Velocity);
        }

        public static bool operator ==(StateVector left, StateVector right)
        {
            return Equals(left, right);
        }

        public static bool operator !=(StateVector left, StateVector right)
        {
            return !Equals(left, right);
        }

        public override string ToString()
        {
            return $"Epoch : {Epoch.ToString()} Position : {Position} Velocity : {Velocity} Frame : {ReferenceSystem.FrameNameOf(Observer, Frame)}";
        }

        #endregion
    }
}