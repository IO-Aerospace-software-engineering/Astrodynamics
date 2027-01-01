using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.OrbitalParameters
{
    /// <summary>
    /// Represents the equinoctial elements of an orbit, which are a set of parameters that define the shape and orientation of an orbit.
    /// </summary>
    public class EquinoctialElements : OrbitalParameters, IEquatable<EquinoctialElements>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="EquinoctialElements"/> class.
        /// </summary>
        /// <param name="p">The semiparameter.</param>
        /// <param name="f">The equinoctial parameter f.</param>
        /// <param name="g">The equinoctial parameter g.</param>
        /// <param name="h">The equinoctial parameter h.</param>
        /// <param name="k">The equinoctial parameter k.</param>
        /// <param name="l0">The true longitude.</param>
        /// <param name="observer">The observer.</param>
        /// <param name="epoch">The epoch.</param>
        /// <param name="frame">The reference frame.</param>
        /// <param name="perigeeRadius">The perigee radius, only for a parabola of a non-finite P (|e − 1| &lt; 1e-6), whose
        /// state needs it; a finite P gives q = P / (1 + e) (#477), and a perigee radius given with it throws (#668,
        /// R23: before 11.0.0 it was stored unchecked, so that <see cref="OrbitalParameters.PerigeeRadius"/> returned it
        /// whatever P).</param>
        /// <param name="elementsType">The type of orbital elements (osculating or mean). Defaults to osculating.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="p"/> is not finite and above 0, which no conic
        /// has (p = h²/μ), a non-finite P being accepted only for a parabola (|e − 1| &lt; 1e-6), whose state then needs
        /// <paramref name="perigeeRadius"/> (#481); or <paramref name="perigeeRadius"/> is given and not finite and above 0
        /// (#481).</exception>
        /// <exception cref="ArgumentException"><paramref name="f"/>, <paramref name="g"/>, <paramref name="h"/>,
        /// <paramref name="k"/> or <paramref name="l0"/> is not finite, or √(F² + G²) overflows (#726); or
        /// <paramref name="perigeeRadius"/> is given with a finite <paramref name="p"/> (#668, R23). The exception names
        /// the parameter.</exception>
        public EquinoctialElements(double p, double f, double g, double h, double k, double l0, ILocalizable observer, Time epoch, Frame frame,
            double? perigeeRadius = null, OrbitalElementsType elementsType = OrbitalElementsType.Osculating)
            : this(p, f, g, h, k, l0, observer, epoch, frame, perigeeRadius, elementsType, false)
        {
        }

        /// <summary>
        /// Osculating elements in the inertial axes of their centre: those of the ICRF, named GCRF about the Earth and ICRF about
        /// any other body (<see cref="ReferenceSystem.InertialFrameName"/>).
        /// </summary>
        /// <param name="p">The semi-latus rectum, m.</param>
        /// <param name="f">F = e cos(ω + Ω).</param>
        /// <param name="g">G = e sin(ω + Ω).</param>
        /// <param name="h">H = tan(i/2) cos Ω.</param>
        /// <param name="k">K = tan(i/2) sin Ω.</param>
        /// <param name="l0">The true longitude at the epoch, rad.</param>
        /// <param name="observer">The centre of motion.</param>
        /// <param name="epoch">The epoch.</param>
        /// <remarks>The elements that the constructor with a frame gives for <see cref="Frame.ICRF"/>, with its checks; mean
        /// elements are those of a theory, which has its frame, and are built with it. Before 14.0.0 the frame was required
        /// (#1105).</remarks>
        public EquinoctialElements(double p, double f, double g, double h, double k, double l0, ILocalizable observer, Time epoch)
            : this(p, f, g, h, k, l0, observer, epoch, Frame.ICRF)
        {
        }

        /// <summary>
        /// The elements with the perigee radius the library has already computed for them, held as given whatever P (the
        /// library's own conversions, bit for bit; #668, R23 made it internal).
        /// </summary>
        /// <param name="p">The semiparameter.</param>
        /// <param name="f">The equinoctial parameter f.</param>
        /// <param name="g">The equinoctial parameter g.</param>
        /// <param name="h">The equinoctial parameter h.</param>
        /// <param name="k">The equinoctial parameter k.</param>
        /// <param name="l0">The true longitude.</param>
        /// <param name="observer">The observer.</param>
        /// <param name="epoch">The epoch.</param>
        /// <param name="frame">The reference frame.</param>
        /// <param name="perigeeRadius">The perigee radius of the same conic, or null.</param>
        /// <param name="elementsType">The type of orbital elements.</param>
        /// <param name="computedPerigeeRadius">True when <paramref name="perigeeRadius"/> is the library's own, accepted
        /// with a finite P.</param>
        internal EquinoctialElements(double p, double f, double g, double h, double k, double l0, ILocalizable observer, Time epoch, Frame frame,
            double? perigeeRadius, OrbitalElementsType elementsType, bool computedPerigeeRadius) : base(observer, epoch, frame, elementsType)
        {
            // No conic has a non-finite element (#726), nor p ≤ 0 or q ≤ 0 (#481); SPICE CONICS rejects rp ≤ 0 and EQNCPV
            // a ≤ 0. The checks compute nothing that valid elements use
            RequireFinite(f, nameof(f));
            RequireFinite(g, nameof(g));
            RequireFinite(h, nameof(h));
            RequireFinite(k, nameof(k));
            RequireFinite(l0, nameof(l0));

            // e is the expression of Eccentricity()
            double e = System.Math.Sqrt(f * f + g * g);
            if (!double.IsFinite(e))
            {
                throw new ArgumentException($"The eccentricity √(F² + G²) of F = {f:R} and G = {g:R} is not finite.", nameof(f));
            }

            bool parabolic = System.Math.Abs(e - 1.0) < 1E-06;
            if (double.IsFinite(p) ? !(p > 0.0) : !parabolic)
            {
                throw new ArgumentOutOfRangeException(nameof(p), p,
                    "The semi-latus rectum P must be finite and above 0 (a non-finite P only for a parabola, |e − 1| < 1e-6, given its perigee radius).");
            }

            if (perigeeRadius is { } q && !(double.IsFinite(q) && q > 0.0))
            {
                throw new ArgumentOutOfRangeException(nameof(perigeeRadius), q, "The perigee radius must be finite and above 0.");
            }

            // A finite P fixes q = P / (1 + e): a perigee radius beside it is one value too many (#668, R23)
            if (perigeeRadius.HasValue && double.IsFinite(p) && !computedPerigeeRadius)
            {
                throw new ArgumentException(
                    $"A perigee radius is given only for a parabola of a non-finite P; P = {p:R} m fixes q = P / (1 + e).",
                    nameof(perigeeRadius));
            }

            P = p;
            F = f;
            G = g;
            H = h;
            K = k;
            L0 = l0;

            // A parabola of the band |e − 1| < 1e-6 given a finite P and no perigee radius has q = P / (1 + e), exactly P / 2
            // at e = 1: derived here, so that every path reads the same q from the first call (#477; before, the
            // Keplerian paths threw on a fresh instance, and after PerigeeRadius() read the h²/μ/(1 + e) of the state,
            // 2 ulp away)
            _perigeeRadius = perigeeRadius ?? (parabolic && double.IsFinite(p) ? p / (1.0 + e) : null);
            _bandPerigeeRadius = parabolic ? _perigeeRadius : null;
        }

        /// <summary>
        /// Gets the semiparameter.
        /// </summary>
        public double P { get; }

        /// <summary>
        /// Gets the equinoctial parameter f.
        /// </summary>
        public double F { get; }

        /// <summary>
        /// Gets the equinoctial parameter g.
        /// </summary>
        public double G { get; }

        /// <summary>
        /// Gets the equinoctial parameter h.
        /// </summary>
        public double H { get; }

        /// <summary>
        /// Gets the equinoctial parameter k.
        /// </summary>
        public double K { get; }

        /// <summary>
        /// Gets the true longitude.
        /// </summary>
        public double L0 { get; }

        // Within 1e-6 of e = 1 the perigee radius given or derived at construction: the state of the band comes from it
        // (#459), and a = +Infinity does not fix it, so it is a value of the set for its equality and hash code (#475)
        private readonly double? _bandPerigeeRadius;

        /// <summary>
        /// Converts the current instance to equinoctial elements.
        /// </summary>
        /// <returns>The current instance of <see cref="EquinoctialElements"/>.</returns>
        public override EquinoctialElements ToEquinoctial()
        {
            return this;
        }

        /// <summary>
        /// Calculates the semi-major axis: P / (1 − F² − G²), +Infinity for e = 1 exactly.
        /// </summary>
        /// <returns>The semi-major axis.</returns>
        /// <remarks>Within 1e-6 of e = 1 it is the conic's since 11.0.0 (#459; +Infinity before): P / (1 − F² − G²), or
        /// q / (1 − e) for a non-finite P given its perigee radius q.</remarks>
        public override double SemiMajorAxis()
        {
            if (_semiMajorAxis.HasValue)
            {
                return _semiMajorAxis.Value;
            }

            if (Eccentricity() == 1.0)
            {
                _semiMajorAxis = double.PositiveInfinity;
            }
            else if (double.IsFinite(P))
            {
                // ±∞ when 1 − F² − G² rounds to a zero while e does not round to 1: the parabola's +Infinity
                double a = P / (1 - F * F - G * G);
                _semiMajorAxis = double.IsFinite(a) ? a : double.PositiveInfinity;
            }
            else
            {
                // A non-finite P is accepted in the parabolic band only (#481): the conic of its perigee radius, when given
                _semiMajorAxis = _perigeeRadius is { } q ? q / (1.0 - Eccentricity()) : double.PositiveInfinity;
            }

            return _semiMajorAxis.Value;
        }

        /// <summary>
        /// Calculates the eccentricity.
        /// </summary>
        /// <returns>The eccentricity.</returns>
        public override double Eccentricity()
        {
            _eccentricity ??= System.Math.Sqrt(F * F + G * G);
            return _eccentricity.Value;
        }

        /// <summary>
        /// Calculates the inclination.
        /// </summary>
        /// <returns>The inclination.</returns>
        public override double Inclination()
        {
            _inclination ??= 2 * System.Math.Atan(System.Math.Sqrt(H * H + K * K));
            return _inclination.Value;
        }

        /// <summary>
        /// The right ascension of the ascending node, atan2(K, H); 0 for an equatorial orbit (H = K = 0, either sign),
        /// whose node is undefined, as for <see cref="StateVector"/> (#452).
        /// </summary>
        /// <returns>The ascending node.</returns>
        public override double AscendingNode()
        {
            _ascendingNode ??= IsExactlyEquatorial() ? 0.0 : System.Math.Atan2(K, H);
            return _ascendingNode.Value;
        }

        /// <summary>
        /// The argument of periapsis, atan2(GH − FK, FH + GK); ϖ − Ω in [0, 2π] when H = K = 0 or F = G = 0, with ϖ
        /// the longitude of periapsis and ϖ = Ω for a circular orbit, so ω = 0, and when e·tan(i/2) is below the
        /// smallest normal double, where the products of atan2 underflow (#452).
        /// </summary>
        /// <returns>The argument of periapsis.</returns>
        public override double ArgumentOfPeriapsis()
        {
            if (_periapsisArgument is null)
            {
                double y = G * H - F * K;
                double x = F * H + G * K;

                // Regular elements keep the expression they always had, bit for bit: normalizing it would change them.
                // Its arguments are both zero when F = G = 0 or H = K = 0, and lose their precision, or vanish, when
                // e·tan(i/2) is below the smallest normal double: (FH + GK)² + (GH − FK)² = e² tan²(i/2) (#452)
                _periapsisArgument = System.Math.Abs(x) + System.Math.Abs(y) < SmallestNormal
                    ? WithinOneTurn(LongitudeOfPeriapsis() - AscendingNode())
                    : System.Math.Atan2(y, x);
            }

            return _periapsisArgument.Value;
        }

        /// <summary>
        /// Calculates the mean anomaly: that of the true anomaly, <see cref="OrbitalParameters.MeanAnomaly(double)"/>,
        /// Barker's within 1e-6 of e = 1 (#478).
        /// </summary>
        /// <returns>The mean anomaly.</returns>
        public override double MeanAnomaly()
        {
            _meanAnomaly ??= MeanAnomaly(TrueAnomaly());
            return _meanAnomaly.Value;
        }

        /// <summary>
        /// The true anomaly, L0 − atan2(G, F); L0 − ϖ in [0, 2π] when H = K = 0 or F = G = 0: the argument of latitude
        /// for a circular orbit, the true longitude for a circular equatorial one (#452).
        /// </summary>
        /// <returns>The true anomaly.</returns>
        public override double TrueAnomaly()
        {
            // Regular elements keep the expression they always had, bit for bit: normalizing it would change their mean
            // anomaly (#452)
            _trueAnomaly ??= HasUndefinedAngles()
                ? WithinOneTurn(TrueLongitudeWithinOneTurn() - LongitudeOfPeriapsis())
                : L0 - System.Math.Atan2(G, F);
            return _trueAnomaly.Value;
        }

        /// <summary>
        /// The state vector of the elements, computed from them directly, without the Keplerian angles, so that it
        /// stays defined for a circular or an equatorial orbit (#452).
        /// </summary>
        /// <remarks>
        /// <para>
        /// With s² = 1 + H² + K², the unit vectors of the equinoctial frame are f̂ = (1 − K² + H², 2HK, −2K) / s²
        /// and ĝ = (2HK, 1 + K² − H², 2H) / s²: the first two columns of Q in the GMAT Mathematical Specification
        /// R2026a, §3.1.4, Eqs 3.44 to 3.47, with the retrograde factor j = 1 (GMAT's p is <see cref="K"/> and its q
        /// is <see cref="H"/>). With the true longitude L = <see cref="L0"/> (Walker, Ireland and Owens, "A set of
        /// modified equinoctial orbit elements", Celestial Mechanics 36, 1985; confirmed by S. Guillet, 2026-10-27):
        /// r = p / (1 + F cos L + G sin L), r = r (cos L f̂ + sin L ĝ),
        /// v = √(μ/p) (−(G + sin L) f̂ + (F + cos L) ĝ).
        /// </para>
        /// <para>
        /// p is <see cref="P"/> when it is finite. A parabolic orbit usually has no finite P (∞ × 0 from Keplerian
        /// elements, ±∞ from a state vector); p is then q (1 + e), with q the perigee radius given to the constructor:
        /// the conic of the eccentricity of the elements with its periapsis at q, as SPICE CONICS, 2q when e = 1.
        /// </para>
        /// <para>
        /// The state is in the frame of the elements, at their epoch, relative to their observer. The only singular
        /// orbit is the retrograde equatorial one (i = π), where H and K grow without bound; in doubles they stay
        /// finite (tan(π/2) = 1.6e16) and the state with them, H and K being scaled beyond 1e150, where their squares
        /// would overflow.
        /// </para>
        /// </remarks>
        /// <returns>The state vector at the epoch of the elements.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the elements are mean elements, as by <see cref="OrbitalParameters.ToStateVector()"/>, and when
        /// P is not finite unless the orbit is parabolic and its perigee radius is given.
        /// </exception>
        /// <exception cref="InvalidOperationException">The GM of the observer is not finite and above 0: a Lagrange point or a
        /// site has none, nor a body read from kernels that hold no <c>BODYnnn_GM</c> (#863, decided by S. Guillet,
        /// 2026-12-05; before, a state of zero velocity).</exception>
        public override StateVector ToStateVector()
        {
            ThrowIfMeanElements();

            if (_stateVector is null)
            {
                // The velocity √(μ/p) (#863: a velocity of zero about an observer of GM 0 before)
                double gm = ObserverGravitationalParameter(Observer, "the elements", "the state of the elements");
                double p = SemiLatusRectumOfTheElements();

                // Beyond 1e150 (i within 2e-150 rad of π), H² + K² would overflow: H, K and 1 are then scaled by the
                // same power of two, which is exact. Below, the scale is 1 and changes no bit
                double largest = System.Math.Max(System.Math.Abs(H), System.Math.Abs(K));
                double scale = largest > 1e150 ? System.Math.ScaleB(1.0, -System.Math.ILogB(largest)) : 1.0;
                double hs = H * scale;
                double ks = K * scale;
                double one = scale * scale;
                double h2 = hs * hs;
                double k2 = ks * ks;
                double hk = hs * ks;
                double s2 = one + h2 + k2;
                var f = new Vector3((one - k2 + h2) / s2, 2.0 * hk / s2, -2.0 * ks * scale / s2);
                var g = new Vector3(2.0 * hk / s2, (one + k2 - h2) / s2, 2.0 * hs * scale / s2);
                double cosL = System.Math.Cos(L0);
                double sinL = System.Math.Sin(L0);
                double r = p / (1.0 + F * cosL + G * sinL);
                double rf = r * cosL;
                double rg = r * sinL;
                double sqrtMuOverP = System.Math.Sqrt(gm / p);
                double vf = -sqrtMuOverP * (G + sinL);
                double vg = sqrtMuOverP * (F + cosL);
                _stateVector = new StateVector(
                    new Vector3(rf * f.X + rg * g.X, rf * f.Y + rg * g.Y, rf * f.Z + rg * g.Z),
                    new Vector3(vf * f.X + vg * g.X, vf * f.Y + vg * g.Y, vf * f.Z + vg * g.Z), Observer, Epoch, Frame);
            }

            return _stateVector;
        }

        /// <summary>
        /// p of <see cref="ToStateVector()"/>: <see cref="P"/> when it is finite, q (1 + e) for a parabolic orbit
        /// whose perigee radius q is given. Not <see cref="OrbitalParameters.PerigeeRadius"/>, which computes the
        /// semi-latus rectum from the state of a parabolic orbit without a perigee radius, and so from this method.
        /// </summary>
        private double SemiLatusRectumOfTheElements()
        {
            if (double.IsFinite(P))
            {
                return P;
            }

            if (IsParabolic() && _perigeeRadius.HasValue)
            {
                // The conic of the eccentricity of the elements, |e − 1| < 1e-6, with its periapsis at the perigee
                // radius, as SPICE CONICS: 2q would put it at 2q / (1 + e), up to 5e-7 of q away (#452)
                return _perigeeRadius.Value * (1.0 + Eccentricity());
            }

            throw new InvalidOperationException("The semi-latus rectum P is not finite and no perigee radius was given: " +
                                                "the state of these equinoctial elements is undefined.");
        }

        /// <exception cref="ArgumentException">The value is not finite (#726).</exception>
        private static void RequireFinite(double value, string name)
        {
            if (!double.IsFinite(value))
            {
                throw new ArgumentException($"The element {name} must be finite: {value:R}.", name);
            }
        }

        // The smallest normal double: below it, the products of the argument of periapsis lose their precision
        private const double SmallestNormal = 2.2250738585072014e-308;

        // H = K = 0 exactly, either sign of zero (−0.0 == 0.0): the node is undefined
        private bool IsExactlyEquatorial() => H == 0.0 && K == 0.0;

        // F = G = 0 exactly, either sign of zero; not IsCircular(), which means e < 1e-3
        private bool IsExactlyCircular() => F == 0.0 && G == 0.0;

        private bool HasUndefinedAngles() => IsExactlyEquatorial() || IsExactlyCircular();

        // ϖ, the longitude of periapsis: Ω for a circular orbit, so that ω = 0 and ν is the argument of latitude
        private double LongitudeOfPeriapsis() => IsExactlyCircular() ? AscendingNode() : System.Math.Atan2(G, F);

        // L0 within one turn of zero. Beyond, it is reduced through its sine and cosine, whose argument reduction is
        // exact: a remainder by the double 2π lost 2.4e-16 rad per turn, 3.9e-7 rad at 1e10 rad (#452; NormalizeAngle
        // removes the turns with 2π in two doubles since #471)
        private double TrueLongitudeWithinOneTurn() => System.Math.Abs(L0) <= Constants.TwoPi
            ? L0
            : System.Math.Atan2(System.Math.Sin(L0), System.Math.Cos(L0));

        // An angle of at most a few turns in [0, 2π), +0.0 for a zero of either sign, which a TLE would print as -0.0000
        // (#452, #471)
        private static double WithinOneTurn(double angle) => SpecialFunctions.NormalizeAngle(angle);

        /// <summary>
        /// Converts the current instance to Keplerian elements.
        /// </summary>
        /// <returns>A new instance of <see cref="KeplerianElements"/>.</returns>
        public override KeplerianElements ToKeplerianElements()
        {
            return new KeplerianElements(SemiMajorAxis(), Eccentricity(), Inclination(), AscendingNode(), ArgumentOfPeriapsis(), MeanAnomaly(), Observer, Epoch, Frame,
                null, null, _perigeeRadius, ElementsType);
        }

        #region Operators

        public bool Equals(EquinoctialElements other)
        {
            if (ReferenceEquals(null, other)) return false;
            if (ReferenceEquals(this, other)) return true;
            return GetType() == other.GetType() && P.Equals(other.P) && F.Equals(other.F) && G.Equals(other.G) && H.Equals(other.H) &&
                   K.Equals(other.K) && L0.Equals(other.L0) && Nullable.Equals(_bandPerigeeRadius, other._bandPerigeeRadius) &&
                   HasSameReference(other);
        }

        public override bool Equals(object obj)
        {
            if (ReferenceEquals(null, obj)) return false;
            if (ReferenceEquals(this, obj)) return true;
            if (obj.GetType() != this.GetType()) return false;
            return Equals((EquinoctialElements)obj);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(base.GetHashCode(), P, F, G, H, K, L0, _bandPerigeeRadius);
        }

        public static bool operator ==(EquinoctialElements left, EquinoctialElements right)
        {
            return Equals(left, right);
        }

        public static bool operator !=(EquinoctialElements left, EquinoctialElements right)
        {
            return !Equals(left, right);
        }

        /// <summary>The epoch, the six elements and the frame, each after its title (<c>K</c> without its colon before 13.1.0, #1039).</summary>
        public override string ToString()
        {
            return $"Epoch : {Epoch.ToString()} P : {P} F : {F} G : {G} H : {H} K : {K} L0 : {L0} Frame : {ReferenceSystem.FrameNameOf(Observer, Frame)}";
        }

        #endregion
    }
}