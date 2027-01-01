using System;
using System.Globalization;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.DataProvider;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;


namespace IO.Astrodynamics.Body;

public partial class CelestialBody : CelestialItem, IOrientable<Frame>
{
    /// <summary>
    /// Gets the polar radius of the celestial body.
    /// </summary>
    public double PolarRadius => IsDeferred ? BodyData.PolarRadius : _polarRadius;

    private readonly double _polarRadius;

    /// <summary>
    /// Gets the equatorial radius of the celestial body.
    /// </summary>
    public double EquatorialRadius => IsDeferred ? BodyData.EquatorialRadius : _equatorialRadius;

    private readonly double _equatorialRadius;

    /// <summary>
    /// Gets the flattening of the celestial body.
    /// </summary>
    public double Flattening => IsDeferred ? BodyData.Flattening : _flattening;

    private readonly double _flattening;

    /// <summary>
    /// Gets the semi-axes of the body's reference ellipsoid along the X, Y and Z axes of its body-fixed frame, in
    /// meters: the <c>BODYnnn_RADII</c> of the kernels, or (equatorial, equatorial, polar) for a body built from its
    /// radii. The occultation searches model the body as this ellipsoid.
    /// </summary>
    public Vector3 Radii => IsDeferred ? BodyData.Radii : _radii;

    private readonly Vector3 _radii;

    // The last GeodeticDatum built, kept while the radii it was built from hold (a deferred body reads its data again
    // after a change of the kernel pool)
    private ReferenceEllipsoid _geodeticDatum;

    private const int EarthNaifId = 399;

    /// <summary>The geodetic datum of a body other than its shape, by its NAIF id: WGS84 for the Earth, null otherwise (#995).</summary>
    internal static ReferenceEllipsoid StandardGeodeticDatum(int naifId) => naifId == EarthNaifId ? ReferenceEllipsoid.Wgs84 : null;

    /// <summary>
    /// The datum of the body's geodetic coordinates, the one a null datum resolves to (<see cref="Planetodetic.Datum"/>,
    /// the <c>datum</c> parameters): <see cref="ReferenceEllipsoid.Wgs84"/> for the Earth (NAIF id 399), the datum of GPS
    /// coordinates, and <see cref="ReferenceEllipsoid.Of"/> of the body, its radii, for every other body (#995, decided by
    /// S. Guillet, 2026-12-17). The shape of the body stays <see cref="EquatorialRadius"/>, <see cref="PolarRadius"/> and
    /// <see cref="Flattening"/>, the radii of <c>BODYnnn_RADII</c>: for the Earth, 0.400 m (equator) to 0.414 m (pole)
    /// inside WGS84; the geodetic coordinates of the Earth on its radii are those of <c>ReferenceEllipsoid.Of(earth)</c>,
    /// given explicitly.
    /// </summary>
    /// <exception cref="InvalidOperationException">A body other than the Earth has no radii (<c>BODYnnn_RADII</c>).</exception>
    public ReferenceEllipsoid GeodeticDatum
    {
        get
        {
            var standard = StandardGeodeticDatum(NaifId);
            if (standard is not null)
            {
                return standard;
            }

            var held = _geodeticDatum;
            if (held is not null && held.EquatorialRadius.Equals(EquatorialRadius) && held.Flattening.Equals(Flattening))
            {
                return held;
            }

            ReferenceEllipsoid datum;
            try
            {
                datum = ReferenceEllipsoid.Of(this);
            }
            catch (ArgumentException e)
            {
                throw new InvalidOperationException($"{Name} ({NaifId}) has no geodetic datum: {e.Message}", e);
            }

            _geodeticDatum = datum;
            return datum;
        }
    }

    /// <summary>
    /// The system of the motion about this body: its inertial axes, its time scale and its gravitational parameter, which go
    /// together (GCRF and TT about the Earth, ICRF and TDB about any other body). <see cref="Frame"/> is another thing, the
    /// frame attached to the body, which turns with it.
    /// </summary>
    public ReferenceSystem ReferenceSystem => _referenceSystem ??= ReferenceSystem.Of(this);

    private ReferenceSystem _referenceSystem;

    /// <summary>
    /// Gets or sets the sphere of influence of the celestial body.
    /// </summary>
    /// <remarks>
    /// +Infinity for a body without a heliocentric orbit: the Sun, a body built from custom parameters, and a body whose
    /// <see cref="CelestialItem.InitialOrbitalParameters"/> is null because the loaded kernels do not chain it to its
    /// system barycenter (#454).
    /// </remarks>
    public double SphereOfInfluence
    {
        get => IsDeferred ? BodyData.SphereOfInfluence : _sphereOfInfluence;
        private set => _sphereOfInfluence = value;
    }

    private double _sphereOfInfluence;

    /// <summary>
    /// Gets the body-fixed frame of the celestial body: the frame its data provider names, or for the Earth (NAIF id 399)
    /// the ITRS of the Earth orientation parameters set by <see cref="Configuration.SetEarthOrientationParameters"/>, read
    /// at each access (#994).
    /// </summary>
    /// <remarks>Inside a propagation and the evaluations of its solution, the Earth's frame is the one of the setting when
    /// its propagator was built, held by the orientation cache active on the thread, so that a run is one Earth frame.</remarks>
    public Frame Frame => NaifId == EarthNaifId && EarthFixedFrameInForce is { } itrs ? itrs : DataFrame;

    // The ITRS of the propagation running or evaluated on this thread, or else of the process setting
    private static ItrsFrame EarthFixedFrameInForce =>
        Frame.ActiveOrientationCache is { } run ? run.EarthFixedFrame : Configuration.Instance.EarthFixedFrame;

    /// <summary>
    /// The body-fixed frame of the body's data, the frame its data provider names (ITRF93 for the Earth with the kernels),
    /// whatever the Earth orientation parameters: the frame of the kernels' sites of the Earth (#994, D).
    /// </summary>
    internal Frame DataFrame => IsDeferred ? BodyData.Frame : _frame;


    private readonly Frame _frame;

    /// <summary>
    /// Gets the J2 coefficient of the celestial body.
    /// </summary>
    public double J2 => IsDeferred ? BodyData.J2 : _j2;

    private readonly double _j2;

    /// <summary>
    /// Gets the J3 coefficient of the celestial body.
    /// </summary>
    public double J3 => IsDeferred ? BodyData.J3 : _j3;

    private readonly double _j3;

    /// <summary>
    /// Gets the J4 coefficient of the celestial body.
    /// </summary>
    public double J4 => IsDeferred ? BodyData.J4 : _j4;

    private readonly double _j4;

    /// <summary>
    /// Gets the atmospheric model given to the celestial body, null when none was given.
    /// </summary>
    /// <remarks>
    /// The atmosphere of the body is this model, or for a body without one the atmosphere the library knows for it
    /// (<see cref="Atmosphere"/>: NRLMSISE-00 at nominal space weather for the Earth, <see cref="MarsStandardAtmosphere"/> for
    /// Mars), wherever the library decides whether a body has one (drag about the central body,
    /// in SSB mode and from a listed non-central body, <see cref="Propagator.Forces.AtmosphericDrag"/>, and the getters
    /// with a full context). The getters of a model-less Earth given a context that holds the altitude but not the
    /// geodetic position and the epoch answer with the U.S. Standard Atmosphere 1976, the base atmosphere (decided by
    /// S. Guillet, 2026-11-14); a null context, which holds no altitude, gives no atmosphere. Another body without a model
    /// has none (#674).
    /// </remarks>
    protected IAtmosphericModel AtmosphericModel { get; }

    /// <summary>
    /// Gets the bond albedo of the celestial body (fraction of incident solar radiation reflected).
    /// Value of 0.0 means not configured. Typical values: Earth ~0.306, Moon ~0.12.
    /// </summary>
    public double Albedo { get; }

    /// <summary>
    /// Gets the effective radiative temperature of the celestial body in Kelvin.
    /// Value of 0.0 means not configured. Typical values: Earth ~254 K, Moon ~270 K.
    /// </summary>
    public double ThermalEffectiveTemperature { get; }

    /// <summary>
    /// Gets the average thermal emissivity of the celestial body (0.0-1.0).
    /// Value of 0.0 means not configured. Typical values: Earth ~0.95, Moon ~0.95.
    /// </summary>
    public double ThermalEmissivity { get; }

    /// <summary>
    /// Gets a value indicating whether the celestial body was given an atmospheric model, not whether it has an
    /// atmosphere: a body without one has the atmosphere the library knows for it (<see cref="Atmosphere"/>).
    /// </summary>
    public bool HasAtmosphericModel => AtmosphericModel != null;

    /// <summary>
    /// The atmosphere of the body, the one its drag reads: its atmospheric model, or for a body without one the atmosphere the
    /// library knows, by one rule for every body: NRLMSISE-00 at nominal space weather for the Earth (one instance per thread),
    /// <see cref="MarsStandardAtmosphere"/> for Mars, and null for every other body, whose drag needs a model. Read by
    /// <see cref="Propagator.Forces.AtmosphericDrag"/> and the description of a force model (CDM export) (#674), and
    /// reported by <see cref="Propagator.PropagationSolution.Options"/> (public since 11.0.0, R06 of #668, amendment of D4
    /// decided by S. Guillet, 2026-11-19).
    /// </summary>
    /// <remarks>
    /// The two are approximate: NRLMSISE-00 at nominal space weather does not know the activity of the Sun, and the model of Mars
    /// gives a global mean, from 0.3 to 7.5 times the density of the Mars Climate Database by season, latitude and local time.
    /// </remarks>
    public IAtmosphericModel Atmosphere => AtmosphericModel ?? DefaultAtmosphere.Of(NaifId);

    /// <summary>
    /// The model that answers <paramref name="context"/>: the atmospheric model of the body, or for a body without one the
    /// atmosphere the library knows, for the Earth the U.S. Standard Atmosphere 1976 when the context lacks the geodetic
    /// position or the epoch (an Earth always has at least the base atmosphere, decided by S. Guillet, 2026-11-14); null for
    /// a null context, which holds no altitude, and for a body without either.
    /// </summary>
    private IAtmosphericModel AtmosphereFor(IAtmosphericContext context) =>
        AtmosphericModel ?? DefaultAtmosphere.Answering(NaifId, context);

    /// <summary>
    /// Instantiate celestial body from naif object with default parameters (Ecliptic J2000 at J2000 epoch)
    /// </summary>
    /// <param name="naifObject"></param>
    /// <param name="geopotentialModelParameters">The gravity model of the body, or null for a point mass.</param>
    /// <param name="atmosphericModel"></param>
    /// <param name="albedo">The bond albedo (<see cref="Albedo"/>), 0 when not configured.</param>
    /// <param name="thermalEffectiveTemperature">The effective radiative temperature in K (<see cref="ThermalEffectiveTemperature"/>), 0 when not configured.</param>
    /// <param name="thermalEmissivity">The thermal emissivity, 0 to 1 (<see cref="ThermalEmissivity"/>), 0 when not configured.</param>
    /// <param name="gravitationalParameter">The gravitational parameter of the body, in TT or in TDB seconds, converted to the
    /// scale of its system (<see cref="ReferenceSystem"/>): the one <see cref="CelestialItem.GM"/> of the body, in its orbits,
    /// its maneuvers and its gravity field. Null for that of the data provider.</param>
    /// <exception cref="ArgumentException"><paramref name="geopotentialModelParameters"/> is the model of another body, or
    /// <paramref name="gravitationalParameter"/> has no value (<c>default</c>).</exception>
    /// <exception cref="ArgumentException">The data provider holds no information on the identifier (#680), or the
    /// identifier, whose information holds no frame, is a barycentre (0 to 9, a <see cref="Barycenter"/>, #818) or SPICE's
    /// NOTO (398989) or NEW NORCIA (398990), of the form of a site of no body (an object of the kernels,
    /// <see cref="CelestialItem.Create"/>, #760): <c>naifId</c>. Or the identifier is 1000000000 or above, a star's
    /// (<see cref="CelestialItem.IsStar"/>), refused before the data provider is read (<c>naifId</c>, #931).</exception>
    /// <remarks>The GM is the data provider's, kept as given, but that of the Earth of the kernels, which is the TT value of a
    /// geocentric orbit (<see cref="CelestialItem.GM"/>, #1136), and the mass GM / G (#935, decided by S. Guillet, 2026-12-07):
    /// 0 for a body of the kernels without <c>BODYnnn_GM</c> (#672), NaN, an infinity or a negative value from a provider that
    /// gives one (a record added to a <see cref="DataProvider.MemoryDataProvider"/>, a custom provider). Such a GM is refused, a
    /// GM finite and above 0 required, by the users of an orbit about the body: the conversions and the two-body motion of
    /// orbital parameters about it and an impulse given it as <c>maneuverCenter</c> with
    /// <see cref="InvalidOperationException"/> (#863), a propagation about it with <see cref="ArgumentException"/>
    /// (<c>spacecraft</c>), <see cref="IO.Astrodynamics.Maneuver.Lambert.LambertSolver.Solve"/> and
    /// <see cref="IO.Astrodynamics.OrbitalParameters.InitialOrbitDetermination.CreateFromGaussMethod"/> about it (#913). The
    /// other uses take it as it is: the scalar members of orbital parameters about the body keep their IEEE values (#863),
    /// <see cref="CelestialItem.EvaluateGravitationalAcceleration(IO.Astrodynamics.OrbitalParameters.OrbitalParameters)"/> its point mass. A third body of a propagation
    /// is refused when its GM is NaN, ±Infinity or negative, at the start of the run, with <see cref="ArgumentException"/>
    /// naming the parameter that carries the bodies, a GM of 0 accepted (#940).</remarks>
    public CelestialBody(NaifObject naifObject, GeopotentialModelParameters geopotentialModelParameters = null, IAtmosphericModel atmosphericModel = null, double albedo = 0.0,
        double thermalEffectiveTemperature = 0.0, double thermalEmissivity = 0.0, GravitationalParameter? gravitationalParameter = null) : this(naifObject.NaifId,
        geopotentialModelParameters, atmosphericModel, albedo, thermalEffectiveTemperature, thermalEmissivity, gravitationalParameter)
    {
    }

    /// <summary>
    /// Instantiate celestial body from naif id with default parameters (Ecliptic J2000 at J2000 epoch)
    /// </summary>
    /// <param name="naifId"></param>
    /// <param name="geopotentialModelParameters">The gravity model of the body, or null for a point mass.</param>
    /// <param name="atmosphericModel"></param>
    /// <param name="albedo">The bond albedo (<see cref="Albedo"/>), 0 when not configured.</param>
    /// <param name="thermalEffectiveTemperature">The effective radiative temperature in K (<see cref="ThermalEffectiveTemperature"/>), 0 when not configured.</param>
    /// <param name="thermalEmissivity">The thermal emissivity, 0 to 1 (<see cref="ThermalEmissivity"/>), 0 when not configured.</param>
    /// <param name="gravitationalParameter">The gravitational parameter of the body, in TT or in TDB seconds, converted to the
    /// scale of its system (<see cref="ReferenceSystem"/>): the one <see cref="CelestialItem.GM"/> of the body, in its orbits,
    /// its maneuvers and its gravity field. Null for that of the data provider.</param>
    /// <exception cref="ArgumentException"><paramref name="geopotentialModelParameters"/> is the model of another body, or
    /// <paramref name="gravitationalParameter"/> has no value (<c>default</c>).</exception>
    /// <exception cref="ArgumentException">The data provider holds no information on the identifier (#680), or the
    /// identifier, whose information holds no frame, is a barycentre (0 to 9, a <see cref="Barycenter"/>, #818) or SPICE's
    /// NOTO (398989) or NEW NORCIA (398990), of the form of a site of no body (an object of the kernels,
    /// <see cref="CelestialItem.Create"/>, #760): <c>naifId</c>. Or the identifier is 1000000000 or above, a star's
    /// (<see cref="CelestialItem.IsStar"/>), refused before the data provider is read (<c>naifId</c>, #931).</exception>
    /// <remarks>The GM is the data provider's, kept as given, but that of the Earth of the kernels, which is the TT value of a
    /// geocentric orbit (<see cref="CelestialItem.GM"/>, #1136), and the mass GM / G (#935, decided by S. Guillet, 2026-12-07):
    /// 0 for a body of the kernels without <c>BODYnnn_GM</c> (#672), NaN, an infinity or a negative value from a provider that
    /// gives one (a record added to a <see cref="DataProvider.MemoryDataProvider"/>, a custom provider). Such a GM is refused, a
    /// GM finite and above 0 required, by the users of an orbit about the body: the conversions and the two-body motion of
    /// orbital parameters about it and an impulse given it as <c>maneuverCenter</c> with
    /// <see cref="InvalidOperationException"/> (#863), a propagation about it with <see cref="ArgumentException"/>
    /// (<c>spacecraft</c>), <see cref="IO.Astrodynamics.Maneuver.Lambert.LambertSolver.Solve"/> and
    /// <see cref="IO.Astrodynamics.OrbitalParameters.InitialOrbitDetermination.CreateFromGaussMethod"/> about it (#913). The
    /// other uses take it as it is: the scalar members of orbital parameters about the body keep their IEEE values (#863),
    /// <see cref="CelestialItem.EvaluateGravitationalAcceleration(IO.Astrodynamics.OrbitalParameters.OrbitalParameters)"/> its point mass. A third body of a propagation
    /// is refused when its GM is NaN, ±Infinity or negative, at the start of the run, with <see cref="ArgumentException"/>
    /// naming the parameter that carries the bodies, a GM of 0 accepted (#940).</remarks>
    public CelestialBody(int naifId, GeopotentialModelParameters geopotentialModelParameters = null, IAtmosphericModel atmosphericModel = null, double albedo = 0.0,
        double thermalEffectiveTemperature = 0.0, double thermalEmissivity = 0.0, GravitationalParameter? gravitationalParameter = null) : this(naifId, Frame.ECLIPJ2000,
        TimeSystem.Time.J2000Tdb, geopotentialModelParameters, atmosphericModel, albedo, thermalEffectiveTemperature, thermalEmissivity, gravitationalParameter)
    {
    }

    /// <summary>
    /// Instantiate celestial body from naif object with orbital parameters at given frame and epoch
    /// </summary>
    /// <param name="naifObject"></param>
    /// <param name="frame"></param>
    /// <param name="epoch"></param>
    /// <param name="geopotentialModelParameters">The gravity model of the body, or null for a point mass.</param>
    /// <param name="atmosphericModel"></param>
    /// <param name="albedo">The bond albedo (<see cref="Albedo"/>), 0 when not configured.</param>
    /// <param name="thermalEffectiveTemperature">The effective radiative temperature in K (<see cref="ThermalEffectiveTemperature"/>), 0 when not configured.</param>
    /// <param name="thermalEmissivity">The thermal emissivity, 0 to 1 (<see cref="ThermalEmissivity"/>), 0 when not configured.</param>
    /// <param name="gravitationalParameter">The gravitational parameter of the body, in TT or in TDB seconds, converted to the
    /// scale of its system (<see cref="ReferenceSystem"/>): the one <see cref="CelestialItem.GM"/> of the body, in its orbits,
    /// its maneuvers and its gravity field. Null for that of the data provider.</param>
    /// <exception cref="ArgumentException"><paramref name="geopotentialModelParameters"/> is the model of another body, or
    /// <paramref name="gravitationalParameter"/> has no value (<c>default</c>).</exception>
    /// <exception cref="ArgumentException">The data provider holds no information on the identifier (#680), or the
    /// identifier, whose information holds no frame, is a barycentre (0 to 9, a <see cref="Barycenter"/>, #818) or SPICE's
    /// NOTO (398989) or NEW NORCIA (398990), of the form of a site of no body (an object of the kernels,
    /// <see cref="CelestialItem.Create"/>, #760): <c>naifId</c>. Or the identifier is 1000000000 or above, a star's
    /// (<see cref="CelestialItem.IsStar"/>), refused before the data provider is read (<c>naifId</c>, #931).</exception>
    /// <remarks>The GM is the data provider's, kept as given, but that of the Earth of the kernels, which is the TT value of a
    /// geocentric orbit (<see cref="CelestialItem.GM"/>, #1136), and the mass GM / G (#935, decided by S. Guillet, 2026-12-07):
    /// 0 for a body of the kernels without <c>BODYnnn_GM</c> (#672), NaN, an infinity or a negative value from a provider that
    /// gives one (a record added to a <see cref="DataProvider.MemoryDataProvider"/>, a custom provider). Such a GM is refused, a
    /// GM finite and above 0 required, by the users of an orbit about the body: the conversions and the two-body motion of
    /// orbital parameters about it and an impulse given it as <c>maneuverCenter</c> with
    /// <see cref="InvalidOperationException"/> (#863), a propagation about it with <see cref="ArgumentException"/>
    /// (<c>spacecraft</c>), <see cref="IO.Astrodynamics.Maneuver.Lambert.LambertSolver.Solve"/> and
    /// <see cref="IO.Astrodynamics.OrbitalParameters.InitialOrbitDetermination.CreateFromGaussMethod"/> about it (#913). The
    /// other uses take it as it is: the scalar members of orbital parameters about the body keep their IEEE values (#863),
    /// <see cref="CelestialItem.EvaluateGravitationalAcceleration(IO.Astrodynamics.OrbitalParameters.OrbitalParameters)"/> its point mass. A third body of a propagation
    /// is refused when its GM is NaN, ±Infinity or negative, at the start of the run, with <see cref="ArgumentException"/>
    /// naming the parameter that carries the bodies, a GM of 0 accepted (#940).</remarks>
    public CelestialBody(NaifObject naifObject, Frame frame, Time epoch, GeopotentialModelParameters geopotentialModelParameters = null, IAtmosphericModel atmosphericModel = null, double albedo = 0.0,
        double thermalEffectiveTemperature = 0.0, double thermalEmissivity = 0.0, GravitationalParameter? gravitationalParameter = null)
        : this(naifObject.NaifId, frame, epoch, geopotentialModelParameters, atmosphericModel, albedo, thermalEffectiveTemperature, thermalEmissivity, gravitationalParameter)
    {
    }

    /// <summary>
    /// Instantiate celestial body from naif id with orbital parameters at given frame and epoch
    /// </summary>
    /// <param name="naifId"></param>
    /// <param name="frame"></param>
    /// <param name="epoch"></param>
    /// <param name="geopotentialModelParameters">The gravity model of the body, or null for a point mass.</param>
    /// <param name="atmosphericModel"></param>
    /// <param name="albedo">The bond albedo (<see cref="Albedo"/>), 0 when not configured.</param>
    /// <param name="thermalEffectiveTemperature">The effective radiative temperature in K (<see cref="ThermalEffectiveTemperature"/>), 0 when not configured.</param>
    /// <param name="thermalEmissivity">The thermal emissivity, 0 to 1 (<see cref="ThermalEmissivity"/>), 0 when not configured.</param>
    /// <param name="gravitationalParameter">The gravitational parameter of the body, in TT or in TDB seconds, converted to the
    /// scale of its system (<see cref="ReferenceSystem"/>): the one <see cref="CelestialItem.GM"/> of the body, in its orbits,
    /// its maneuvers and its gravity field. Null for that of the data provider.</param>
    /// <exception cref="ArgumentException"><paramref name="geopotentialModelParameters"/> is the model of another body, or
    /// <paramref name="gravitationalParameter"/> has no value (<c>default</c>).</exception>
    /// <exception cref="ArgumentException">The data provider holds no information on the identifier (#680), or the
    /// identifier, whose information holds no frame, is a barycentre (0 to 9, a <see cref="Barycenter"/>, #818) or SPICE's
    /// NOTO (398989) or NEW NORCIA (398990), of the form of a site of no body (an object of the kernels,
    /// <see cref="CelestialItem.Create"/>, #760): <c>naifId</c>. Or the identifier is 1000000000 or above, a star's
    /// (<see cref="CelestialItem.IsStar"/>), refused before the data provider is read (<c>naifId</c>, #931).</exception>
    /// <remarks>The GM is the data provider's, kept as given, but that of the Earth of the kernels, which is the TT value of a
    /// geocentric orbit (<see cref="CelestialItem.GM"/>, #1136), and the mass GM / G (#935, decided by S. Guillet, 2026-12-07):
    /// 0 for a body of the kernels without <c>BODYnnn_GM</c> (#672), NaN, an infinity or a negative value from a provider that
    /// gives one (a record added to a <see cref="DataProvider.MemoryDataProvider"/>, a custom provider). Such a GM is refused, a
    /// GM finite and above 0 required, by the users of an orbit about the body: the conversions and the two-body motion of
    /// orbital parameters about it and an impulse given it as <c>maneuverCenter</c> with
    /// <see cref="InvalidOperationException"/> (#863), a propagation about it with <see cref="ArgumentException"/>
    /// (<c>spacecraft</c>), <see cref="IO.Astrodynamics.Maneuver.Lambert.LambertSolver.Solve"/> and
    /// <see cref="IO.Astrodynamics.OrbitalParameters.InitialOrbitDetermination.CreateFromGaussMethod"/> about it (#913). The
    /// other uses take it as it is: the scalar members of orbital parameters about the body keep their IEEE values (#863),
    /// <see cref="CelestialItem.EvaluateGravitationalAcceleration(IO.Astrodynamics.OrbitalParameters.OrbitalParameters)"/> its point mass. A third body of a propagation
    /// is refused when its GM is NaN, ±Infinity or negative, at the start of the run, with <see cref="ArgumentException"/>
    /// naming the parameter that carries the bodies, a GM of 0 accepted (#940).</remarks>
    public CelestialBody(int naifId, Frame frame, Time epoch, GeopotentialModelParameters geopotentialModelParameters = null, IAtmosphericModel atmosphericModel = null, double albedo = 0.0,
        double thermalEffectiveTemperature = 0.0, double thermalEmissivity = 0.0, GravitationalParameter? gravitationalParameter = null) :
        base(naifId, frame, epoch, geopotentialModelParameters, gravitationalParameter)
    {
        var data = ReadBodyData(new BodyProviderData(), ExtendedInformation, Mass, InitialOrbitalParameters);
        _polarRadius = data.PolarRadius;
        _equatorialRadius = data.EquatorialRadius;
        _radii = data.Radii;
        _flattening = data.Flattening;
        _j2 = data.J2;
        _j3 = data.J3;
        _j4 = data.J4;
        _frame = data.Frame;
        _sphereOfInfluence = data.SphereOfInfluence;

        AtmosphericModel = atmosphericModel;
        Albedo = albedo;
        ThermalEffectiveTemperature = thermalEffectiveTemperature;
        ThermalEmissivity = thermalEmissivity;
        RegisterWithObserver();
    }

    /// <summary>
    /// Instantiate celestial body from custom parameters
    /// </summary>
    /// <param name="naifId"></param>
    /// <param name="name"></param>
    /// <param name="mass">The mass in kg, finite and not negative; its GM is the mass times the gravitational constant.</param>
    /// <param name="polarRadius"></param>
    /// <param name="equatorialRadius"></param>
    /// <param name="initialOrbitalParameters"></param>
    /// <param name="albedo">The bond albedo (<see cref="Albedo"/>), 0 when not configured.</param>
    /// <param name="thermalEffectiveTemperature">The effective radiative temperature in K (<see cref="ThermalEffectiveTemperature"/>), 0 when not configured.</param>
    /// <param name="thermalEmissivity">The thermal emissivity, 0 to 1 (<see cref="ThermalEmissivity"/>), 0 when not configured.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mass"/> is NaN, an infinity or negative, before anything
    /// is built or read (#929); a mass of 0 is accepted, its GM of 0 refused where a GM is needed.</exception>
    protected CelestialBody(int naifId, string name, double mass, double polarRadius = 0.0, double equatorialRadius = 0.0,
        OrbitalParameters.OrbitalParameters initialOrbitalParameters = null, double albedo = 0.0,
        double thermalEffectiveTemperature = 0.0, double thermalEmissivity = 0.0) : base(naifId, name, mass, initialOrbitalParameters)
    {
        _polarRadius = polarRadius;
        _equatorialRadius = equatorialRadius;
        _radii = new Vector3(equatorialRadius, equatorialRadius, polarRadius);
        _flattening = (equatorialRadius - polarRadius) / equatorialRadius;
        if (double.IsNaN(_flattening))
        {
            _flattening = 0.0;
        }

        SphereOfInfluence = double.PositiveInfinity;
        Albedo = albedo;
        ThermalEffectiveTemperature = thermalEffectiveTemperature;
        ThermalEmissivity = thermalEmissivity;
        RegisterWithObserver();
    }

    /// <summary>
    /// A static object of <see cref="PlanetsAndMoons"/> or <see cref="Stars"/>: its identifiers and name without any read
    /// of the data provider, at J2000 TDB in ECLIPJ2000, without geopotential or atmospheric model; its provider data
    /// (information, GM, radii, J2 to J4, frame, orbit and sphere of influence) are read at the first read of a member
    /// that needs them, retried on failure (see <see cref="CelestialItem.Mass"/>).
    /// </summary>
    internal static CelestialBody CreateDeferred(NaifObject naifObject) => CreateDeferred(naifObject, Frame.ECLIPJ2000, TimeSystem.Time.J2000Tdb);

    /// <summary>
    /// A body whose provider data are read at the first read of a member that needs them, as a static object's, its orbit
    /// about the barycentre of its system at <paramref name="epoch"/> in <paramref name="frame"/>: the Earth of a TLE,
    /// which reads no kernel when it is built (R21 of #668).
    /// </summary>
    internal static CelestialBody CreateDeferred(NaifObject naifObject, Frame frame, Time epoch) =>
        new(naifObject, frame, epoch, deferred: true);

    // The constructor of CreateDeferred: the parameter deferred tells it apart from the public constructors
    private CelestialBody(NaifObject naifObject, Frame frame, Time epoch, bool deferred) : base(naifObject, frame, epoch)
    {
        _ = deferred;
    }

    /// <summary>The provider data of a body: those of its item, its radii, J2 to J4, frame and sphere of influence.</summary>
    private sealed class BodyProviderData : ProviderData
    {
        internal double PolarRadius { get; set; }
        internal double EquatorialRadius { get; set; }
        internal Vector3 Radii { get; set; }
        internal double Flattening { get; set; }
        internal double J2 { get; set; }
        internal double J3 { get; set; }
        internal double J4 { get; set; }
        internal Frame Frame { get; set; }
        internal double SphereOfInfluence { get; set; }

        // The radii, J2 to J4 and the frame are those of the information; the sphere of influence also reads the mass and
        // the orbit of the main body
        internal override bool HasSameValues(ProviderData other) =>
            base.HasSameValues(other) && SphereOfInfluence.Equals(((BodyProviderData)other).SphereOfInfluence);
    }

    private BodyProviderData BodyData => (BodyProviderData)Resolved;

    /// <summary>The data of a static body: those of its item and its radii (<c>BODYnnn_RADII</c> on SPICE).</summary>
    private protected override void RequireKernelData(CelestialBodyInfo information)
    {
        base.RequireKernelData(information);
        if (!(information.Radii.X > 0.0 && information.Radii.Y > 0.0 && information.Radii.Z > 0.0))
        {
            throw MissingKernelData("radii", $"BODY{NaifId}_RADII", "a PCK such as pck00011.tpc");
        }
    }

    private protected override ProviderData ReadProviderData(IDataProvider provider, Frame frame, in Time epoch)
    {
        var data = ReadItemData(new BodyProviderData { Provider = provider }, frame, epoch);
        return ReadBodyData(data, data.Information, data.Mass, data.InitialOrbitalParameters);
    }

    /// <summary>
    /// Fills the members of a body from its <paramref name="information"/>, as the natural-body constructor reads them,
    /// and its sphere of influence from its <paramref name="mass"/> and <paramref name="orbit"/>.
    /// </summary>
    private BodyProviderData ReadBodyData(BodyProviderData data, CelestialBodyInfo information, double mass,
        OrbitalParameters.OrbitalParameters orbit)
    {
        data.PolarRadius = information.Radii.Z;
        data.EquatorialRadius = information.Radii.X;
        data.Radii = information.Radii;
        double flattening = (data.EquatorialRadius - data.PolarRadius) / data.EquatorialRadius;
        data.Flattening = double.IsNaN(flattening) ? 0.0 : flattening;
        data.J2 = information.J2;
        data.J3 = information.J3;
        data.J4 = information.J4;
        data.Frame = string.IsNullOrEmpty(information.FrameName)
            ? throw MissingFrame(information)
            : new Frame(information.FrameName);
        data.SphereOfInfluence = ReadSphereOfInfluence(information, mass, orbit);
        return data;
    }

    /// <summary>
    /// The error of an identifier whose information holds no frame: for a barycentre (0 to 9, #818) and for NOTO and NEW
    /// NORCIA (<see cref="SpiceApi.IsKernelObjectId"/>, #760), which are no body, an <see cref="ArgumentException"/> naming
    /// <c>naifId</c>, the rule of #680 for an identifier that is not a body's, its message the object to build instead; for
    /// any other body (Kerberos, Styx) the frame the kernels lack. Checked after the information is read,
    /// so that an identifier the provider does not know keeps the provider's error and NOTO builds as a body when the
    /// kernels give it a frame (<c>OBJECT_398989_FRAME</c>). Before 11.0.0 the barycentres, NOTO and NEW NORCIA threw the
    /// <see cref="InvalidOperationException"/> of a missing frame, which pointed to kernels.
    /// </summary>
    private Exception MissingFrame(CelestialBodyInfo information)
    {
        if (IsBarycenter)
        {
            return new ArgumentException(
                $"The NAIF identifier {NaifId} ({information.Name}) is a barycenter, not a celestial body, and has no frame: build it with new Barycenter({NaifId}) or CelestialItem.Create({NaifId}).",
                "naifId");
        }

        if (SpiceApi.IsKernelObjectId(NaifId))
        {
            return new ArgumentException(
                $"The NAIF identifier {NaifId} ({information.Name}) is not a celestial body: it has the form of a site of {NaifId / 1000}, a body SPICE does not name, and the kernels give it no frame. Build it with CelestialItem.Create({NaifId}), or read it by its identifier with SpiceApi.ReadEphemeris.",
                "naifId");
        }

        return new InvalidOperationException("Celestial celestialItem frame can't be defined, please check if you have loaded associated kernels");
    }

    // The sphere of influence of a body of the given mass and orbit about the barycentre of its system: +Infinity without
    // an orbit and for the Sun
    private double ReadSphereOfInfluence(CelestialBodyInfo information, double mass, OrbitalParameters.OrbitalParameters orbit)
    {
        if (orbit == null || IsSun)
        {
            return double.PositiveInfinity;
        }

        var mainBody = new CelestialBody(information.CenterOfMotionId, Frame.ECLIPJ2000, orbit.Epoch);
        var a = this.GetEphemeris(orbit.Epoch, mainBody, Frame.ECLIPJ2000, Aberration.None).SemiMajorAxis();
        return SphereOfInluence(a, mass, mainBody.Mass);
    }

    private static double SphereOfInluence(double a, double minorMass, double majorMass)
    {
        return a * System.Math.Pow(minorMass / majorMass, 2.0 / 5.0);
    }

    /// <summary>
    /// Compute celestialItem radius from geocentric latitude
    /// </summary>
    /// <param name="latitude">Geocentric latitude</param>
    /// <returns></returns>
    public double RadiusFromPlanetocentricLatitude(double latitude)
    {
        double r2 = EquatorialRadius * EquatorialRadius;
        double s2 = System.Math.Sin(latitude) * System.Math.Sin(latitude);
        double f2 = (1 - Flattening) * (1 - Flattening);
        return System.Math.Sqrt(r2 / (1 + (1 / f2 - 1) * s2));
    }


    /// <summary>
    /// Get orientation relative to reference frame
    /// </summary>
    /// <param name="referenceFrame"></param>
    /// <param name="epoch"></param>
    /// <returns></returns>
    public StateOrientation GetOrientation(Frame referenceFrame, in Time epoch)
    {
        return referenceFrame.ToFrame(Frame, epoch);
    }

    /// <summary>
    /// The sidereal rotation period of the body at <paramref name="epoch"/>: 2π / |ω|, ω the angular velocity of its frame
    /// relative to ICRF, to the nearest tick (100 ns), ties to even (#637, decided by S. Guillet, 2026-11-17; truncated to
    /// the tick below before 11.0.0).
    /// </summary>
    public TimeSpan SiderealRotationPeriod(Time epoch)
    {
        return Time.SecondsToSpan(SideralRotationSeconds(epoch));
    }

    /// <summary>
    /// The sidereal rotation period of the body at <paramref name="epoch"/> in seconds, 2π / |ω|, before its rounding to a
    /// tick: the value <see cref="SiderealRotationPeriod"/> rounds, and whose half (exact in binary) the launch windows add
    /// before they round their offset (#637).
    /// </summary>
    internal double SideralRotationSeconds(Time epoch)
    {
        return Constants.TwoPi / GetOrientation(Frame.ICRF, epoch).AngularVelocity.Magnitude();
    }

    public double AngularVelocity(Time epoch)
    {
        var siderealRotationPeriod = SiderealRotationPeriod(epoch);
        return (2.0 * Constants.PI) / siderealRotationPeriod.TotalSeconds;
    }

    /// <summary>
    /// Computes the Keplerian elements for a geosynchronous orbit at the specified longitude and latitude.
    /// The latitude parameter defines the orbital inclination — for non-zero latitude, the satellite follows
    /// an inclined geosynchronous orbit tracing a figure-eight ground track. The specified (longitude, latitude)
    /// is the sub-satellite point only at the given epoch.
    /// The period of the orbit is the sidereal rotation period of the body frame at the epoch,
    /// <see cref="SiderealRotationPeriod"/>, which depends on the orientation data loaded (for the Earth, the binary PCK
    /// of ITRF93); <see cref="GeosynchronousOrbit(double, double, Time, TimeSpan)"/> takes a declared period instead.
    /// </summary>
    /// <param name="longitude">Planetocentric longitude in radians, in range [-π, π].</param>
    /// <param name="latitude">Planetocentric latitude in radians, in range [-π/2, π/2]. Defines the orbital inclination.</param>
    /// <param name="epoch">The epoch at which to compute the orbit.</param>
    /// <returns>Keplerian elements for the geosynchronous orbit.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when longitude or latitude is out of range.</exception>
    public KeplerianElements GeosynchronousOrbit(double longitude, double latitude, Time epoch)
    {
        CheckGeosynchronousPoint(longitude, latitude);
        return GeosynchronousOrbitOfPeriod(longitude, latitude, epoch, SiderealRotationPeriod(epoch));
    }

    /// <summary>
    /// Computes the Keplerian elements for a geosynchronous orbit of a declared period at the specified longitude and
    /// latitude: the circular orbit of radius a = (GM T² / 4π²)^(1/3), GM the body's, whose position at the epoch is
    /// the point (longitude, latitude, a) of the body frame and whose velocity, of magnitude √(GM / a), is normal to the
    /// rotation axis of the body frame and to the position. As for
    /// <see cref="GeosynchronousOrbit(double, double, Time)"/>, the latitude defines the inclination, the point is the
    /// sub-satellite point at the epoch only, the elements are in ICRF, and the argument of periapsis is the argument
    /// of latitude, with a mean anomaly of 0.
    /// </summary>
    /// <param name="longitude">Planetocentric longitude in radians, in range [-π, π].</param>
    /// <param name="latitude">Planetocentric latitude in radians, in range [-π/2, π/2]. Defines the orbital inclination.</param>
    /// <param name="epoch">The epoch at which to compute the orbit.</param>
    /// <param name="siderealRotationPeriod">The period of the orbit, a sidereal rotation period of the body given by the
    /// caller (for instance a constant such as 86164.0998101 s for the Earth), so that the radius does not depend on the
    /// orientation data at the epoch. It is used at the resolution of <see cref="TimeSpan"/>, 100 ns.</param>
    /// <returns>Keplerian elements for the geosynchronous orbit.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when longitude or latitude is out of range, or when the
    /// period is not positive.</exception>
    public KeplerianElements GeosynchronousOrbit(double longitude, double latitude, Time epoch, TimeSpan siderealRotationPeriod)
    {
        CheckGeosynchronousPoint(longitude, latitude);
        if (siderealRotationPeriod <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(siderealRotationPeriod), siderealRotationPeriod, "The sidereal rotation period must be positive.");

        return GeosynchronousOrbitOfPeriod(longitude, latitude, epoch, siderealRotationPeriod);
    }

    private static void CheckGeosynchronousPoint(double longitude, double latitude)
    {
        if (longitude < -Constants.PI || longitude > Constants.PI)
            throw new ArgumentOutOfRangeException(nameof(longitude), longitude, "Longitude must be in range [-π, π] radians.");
        if (latitude < -Constants.HalfPi || latitude > Constants.HalfPi)
            throw new ArgumentOutOfRangeException(nameof(latitude), latitude, "Latitude must be in range [-π/2, π/2] radians.");
    }

    private KeplerianElements GeosynchronousOrbitOfPeriod(double longitude, double latitude, Time epoch, TimeSpan siderealRotationPeriod)
    {
        var sideralRotation2 = System.Math.Pow(siderealRotationPeriod.TotalSeconds, 2);
        var radius = System.Math.Cbrt((GM * sideralRotation2) / (4 * Constants.PI * Constants.PI));
        var bodyfFixedCoordinates = new Planetocentric(longitude, latitude, radius).ToCartesianCoordinates();
        var toIcrf = Frame.ToFrame(Frame.ICRF, epoch).Rotation;
        var icrfPos = bodyfFixedCoordinates.Rotate(toIcrf);
        var icrfRot = Vector3.VectorZ.Rotate(toIcrf);
        var inertialVelocity = icrfRot.Cross(icrfPos).NormalizeOrZero() * System.Math.Sqrt(GM / radius);
        var sv = new StateVector(icrfPos, inertialVelocity, this, epoch, Frame.ICRF);
        return new KeplerianElements(radius, 0.0, sv.Inclination(), sv.AscendingNode(), sv.ArgumentOfPeriapsis() + sv.MeanAnomaly(), 0.0, this, epoch, sv.Frame);
    }

    /// <summary>
    /// Calculate the true solar day for a given epoch.
    /// </summary>
    /// <param name="epoch">The epoch for which to calculate the true solar day.</param>
    /// <returns>The duration of the true solar day.</returns>
    /// <remarks>
    /// This method only works with planets.
    /// It throws an <see cref="InvalidOperationException"/> if the current celestial body is not a planet.
    /// It calculates the sideral rotation period and uses it to determine the angle of rotation between two points in the celestial body
    /// 's ephemeris.
    /// Finally, it returns the sideral rotation period plus the time it takes to rotate toward the sun using the angular velocity of
    /// the celestial body at the given epoch, each to the nearest tick (#637; truncated to the tick below before 11.0.0).
    /// </remarks>
    public TimeSpan TrueSolarDay(Time epoch)
    {
        if (!this.IsPlanet)
        {
            throw new InvalidOperationException("At this time, the computation of true solar day works only with planets");
        }

        CelestialBody sun = Stars.SunBody;
        var sideralRotation = SiderealRotationPeriod(epoch);
        var eph0 = this.GetEphemeris(epoch, sun, Frame.ECLIPJ2000, Aberration.LT).Position;
        var eph1 = this.GetEphemeris(epoch + sideralRotation, sun, Frame.ECLIPJ2000, Aberration.LT).Position;
        var angle = eph0.Angle(eph1);
        return sideralRotation + Time.SecondsToSpan(angle / GetOrientation(Frame.ICRF, epoch).AngularVelocity.Magnitude());
    }

    /// <summary>
    /// The Keplerian elements, in ICRF, of a sun-synchronous orbit whose node <paramref name="node"/> has the local time
    /// <paramref name="localTimeOfNode"/>, the satellite at that node at the epoch (#1000).
    /// </summary>
    /// <param name="semiMajorAxis">The semi-major axis, m.</param>
    /// <param name="eccentricity">The eccentricity.</param>
    /// <param name="epoch">The epoch of the elements, at which the satellite is at the node.</param>
    /// <param name="localTimeOfNode">The local time of the node, in [0, 24 h): the LTAN or the LTDN of the orbit.</param>
    /// <param name="node">The node whose local time is given and where the satellite is at the epoch.</param>
    /// <param name="kind">The Sun of the local time: <see cref="SolarTimeKind.True"/> (the default) the node placed on the
    /// equator of the body-fixed frame at the longitude of that true solar time; <see cref="SolarTimeKind.Mean"/>, about
    /// the Earth only, on the mean equator and equinox of date at the right ascension of that mean local time (the mean
    /// Sun of Aoki et al. 1982), as <see cref="OrbitalParameters.OrbitalParameters.Ltan"/> reads them back.</param>
    /// <param name="argumentOfPeriapsis">The argument of periapsis from the node on the equator of the body, rad: π/2 by
    /// default, the frozen-orbit value of sun-synchronous designs.</param>
    /// <returns>The elements in ICRF at the epoch, the satellite at the node (argument of latitude 0 for the ascending
    /// node, π for the descending one).</returns>
    /// <remarks>
    /// The inclination is the sun-synchronous one, cos i = 2 a^3.5 (1 − e²)² n / (3 √GM (−J2) R²), n the mean motion of
    /// the body about the Sun, taken against the equator of date of the body, about whose pole J2 acts, then rotated to
    /// ICRF: the inclination in ICRF differs. A dawn-dusk orbit, the satellite at its descending node at the epoch with
    /// ν = 270°, is <c>SunSynchronousOrbit(a, e, epoch, TimeSpan.FromHours(6), OrbitalNode.Descending,
    /// argumentOfPeriapsis: 3 * Constants.PI / 2)</c> (the overloads without a local time of 12.1.0 and before, removed by
    /// #1008, gave a node at 06:00 or 18:00 depending on the half of the year).
    /// <see cref="OrbitalParameters.OrbitalParameters.Ltan"/> and <see cref="OrbitalParameters.OrbitalParameters.Ltdn"/>
    /// of the elements of a kind give back <paramref name="localTimeOfNode"/> to the rounding.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="eccentricity"/> is not finite or outside [0, 1),
    /// <paramref name="localTimeOfNode"/> is outside [0, 24 h),
    /// <paramref name="node"/> or <paramref name="kind"/> is not a member of its enumeration,
    /// <paramref name="argumentOfPeriapsis"/> is not finite, or <paramref name="semiMajorAxis"/> has no sun-synchronous
    /// inclination (|cos i| &gt; 1: above about 12 350 km for the Earth).</exception>
    /// <exception cref="ArgumentException">The perigee is below the equatorial radius, or <see cref="SolarTimeKind.Mean"/>
    /// about a body other than the Earth.</exception>
    /// <exception cref="InvalidOperationException">The body is the Sun, has no J2, or the pole of its body-fixed frame is
    /// 90° or more from the angular momentum of its heliocentric orbit, where the Sun moves retrograde on its equator (the
    /// IAU frames of SPICE give every planet its north pole on the north side of the invariable plane, so none of them);
    /// or the data of the epoch are missing (the provider's exception).</exception>
    public KeplerianElements SunSynchronousOrbit(double semiMajorAxis, double eccentricity, in Time epoch, TimeSpan localTimeOfNode,
        OrbitalNode node = OrbitalNode.Ascending, SolarTimeKind kind = SolarTimeKind.True, double argumentOfPeriapsis = Constants.HalfPi)
    {
        if (localTimeOfNode < TimeSpan.Zero || localTimeOfNode >= TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(localTimeOfNode), localTimeOfNode, "The local time of the node must be in [0, 24 h).");
        if (!(eccentricity >= 0.0 && eccentricity < 1.0))
            throw new ArgumentOutOfRangeException(nameof(eccentricity), eccentricity, "The eccentricity must be finite and in [0, 1).");
        if (!Enum.IsDefined(node))
            throw new ArgumentOutOfRangeException(nameof(node), node, "The node is not a member of OrbitalNode.");
        if (!double.IsFinite(argumentOfPeriapsis))
            throw new ArgumentOutOfRangeException(nameof(argumentOfPeriapsis), argumentOfPeriapsis, "The argument of periapsis must be finite.");
        SolarTimes.Check(this, kind);
        if (semiMajorAxis * (1 - eccentricity) < EquatorialRadius)
            throw new ArgumentException("Orbit perigee is lower than equatorial radius", nameof(semiMajorAxis));
        if (!double.IsFinite(J2) || J2 == 0.0)
            throw new InvalidOperationException($"{Name} ({NaifId}) has no J2, which a sun-synchronous orbit needs (BODY{NaifId}_J2).");

        var heliocentric = GetEphemeris(epoch, Stars.SunBody, Frame.ICRF, Aberration.LT);
        var toIcrf = Frame.ToFrame(Frame.ICRF, epoch).Rotation;
        var pole = Vector3.VectorZ.Rotate(toIcrf);
        if (pole.Dot(heliocentric.Position.Cross(heliocentric.Velocity)) <= 0.0)
            throw new InvalidOperationException(
                $"The pole of {Name} ({NaifId}) is 90° or more from the angular momentum of its orbit about the Sun: the Sun moves retrograde on its equator, and no sun-synchronous orbit is built.");

        double cosInclination = 2.0 * System.Math.Pow(semiMajorAxis, 3.5) * System.Math.Pow(1 - eccentricity * eccentricity, 2) * heliocentric.MeanMotion()
                                / (3.0 * System.Math.Sqrt(GM) * -J2 * EquatorialRadius * EquatorialRadius);
        if (!(System.Math.Abs(cosInclination) <= 1.0))
            throw new ArgumentOutOfRangeException(nameof(semiMajorAxis), semiMajorAxis,
                $"No sun-synchronous inclination exists for this semi-major axis and eccentricity about {Name}: cos i = {cosInclination:R}.");
        double inclination = System.Math.Acos(cosInclination);

        // The ascending node on the equator of date, in the body-fixed frame (true) or the mean equator and equinox of date
        double ascendingHourAngle = SolarTimes.HourAngle(node == OrbitalNode.Ascending ? localTimeOfNode : SolarTimes.Opposite(localTimeOfNode));
        double nodeAngle;
        Math.Quaternion? toIcrfOfEquator = null;
        Math.Matrix meanOfDateToIcrf = default;
        if (kind == SolarTimeKind.Mean)
        {
            nodeAngle = SolarTimes.MeanSunRightAscension(epoch) + ascendingHourAngle - Constants.PI;
            meanOfDateToIcrf = SolarTimes.IcrfToMeanOfDate(epoch).Transpose();
        }
        else
        {
            nodeAngle = SolarTimes.SunLongitude(this, epoch) + ascendingHourAngle - Constants.PI;
            toIcrfOfEquator = toIcrf;
        }

        var nodeDirection = new Vector3(System.Math.Cos(nodeAngle), System.Math.Sin(nodeAngle), 0.0);
        var inPlane = Vector3.VectorZ.Cross(nodeDirection);
        var angularMomentum = System.Math.Cos(inclination) * Vector3.VectorZ - System.Math.Sin(inclination) * inPlane;
        double argumentOfLatitude = node == OrbitalNode.Ascending ? 0.0 : Constants.PI;
        var position = System.Math.Cos(argumentOfLatitude) * nodeDirection + System.Math.Sin(argumentOfLatitude) * angularMomentum.Cross(nodeDirection);

        Vector3 ToIcrf(Vector3 v) => toIcrfOfEquator.HasValue ? v.Rotate(toIcrfOfEquator.Value) : meanOfDateToIcrf * v;
        var h = ToIcrf(angularMomentum);
        var r = ToIcrf(position);

        // The elements of the plane in ICRF: its node, inclination and the argument of latitude of the satellite there
        var icrfNode = Vector3.VectorZ.Cross(h);
        double icrfInclination = System.Math.Acos(System.Math.Clamp(h.Z / h.Magnitude(), -1.0, 1.0));
        double icrfAscendingNode = Math.SpecialFunctions.NormalizeAngle(System.Math.Atan2(icrfNode.Y, icrfNode.X));
        double icrfArgumentOfLatitude = System.Math.Atan2(r.Dot(h.Cross(icrfNode).Normalize()), r.Dot(icrfNode.Normalize()));
        double trueAnomaly = argumentOfLatitude - argumentOfPeriapsis;

        return KeplerianElements.FromTrueAnomaly(semiMajorAxis, eccentricity, icrfInclination, icrfAscendingNode,
            Math.SpecialFunctions.NormalizeAngle(icrfArgumentOfLatitude - trueAnomaly), Math.SpecialFunctions.NormalizeAngle(trueAnomaly), this, epoch, Frame.ICRF);
    }

    /// <summary>
    /// The Keplerian elements, in ICRF, of a phased sun-synchronous orbit of <paramref name="nbOrbitPerDay"/> orbits per
    /// <see cref="TrueSolarDay"/> whose node <paramref name="node"/> has the local time <paramref name="localTimeOfNode"/>,
    /// the satellite at that node at the epoch (#1000): the semi-major axis a = ∛(GM (T / nbOrbitPerDay)² / 4π²), T the
    /// <see cref="TrueSolarDay"/> of the epoch, then
    /// <see cref="SunSynchronousOrbit(double, double, in Time, TimeSpan, OrbitalNode, SolarTimeKind, double)"/>.
    /// </summary>
    /// <param name="eccentricity">The eccentricity.</param>
    /// <param name="epoch">The epoch of the elements, at which the satellite is at the node.</param>
    /// <param name="nbOrbitPerDay">The number of orbits per true solar day, 1 or more.</param>
    /// <param name="localTimeOfNode">The local time of the node, in [0, 24 h).</param>
    /// <param name="node">The node whose local time is given and where the satellite is at the epoch.</param>
    /// <param name="kind">The Sun of the local time.</param>
    /// <param name="argumentOfPeriapsis">The argument of periapsis from the node on the equator of the body, rad, π/2 by
    /// default.</param>
    /// <returns>The elements in ICRF at the epoch, the satellite at the node.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="nbOrbitPerDay"/> is below 1, or as
    /// <see cref="SunSynchronousOrbit(double, double, in Time, TimeSpan, OrbitalNode, SolarTimeKind, double)"/>.</exception>
    /// <exception cref="ArgumentException">As
    /// <see cref="SunSynchronousOrbit(double, double, in Time, TimeSpan, OrbitalNode, SolarTimeKind, double)"/>.</exception>
    /// <exception cref="InvalidOperationException">The body is not a planet (<see cref="TrueSolarDay"/>), or as
    /// <see cref="SunSynchronousOrbit(double, double, in Time, TimeSpan, OrbitalNode, SolarTimeKind, double)"/>.</exception>
    public KeplerianElements SunSynchronousOrbit(double eccentricity, in Time epoch, int nbOrbitPerDay, TimeSpan localTimeOfNode,
        OrbitalNode node = OrbitalNode.Ascending, SolarTimeKind kind = SolarTimeKind.True, double argumentOfPeriapsis = Constants.HalfPi)
    {
        if (nbOrbitPerDay < 1)
            throw new ArgumentOutOfRangeException(nameof(nbOrbitPerDay), nbOrbitPerDay, "The number of orbits per day must be 1 or more.");
        var trueSolarDay = TrueSolarDay(epoch);
        double t = trueSolarDay.TotalSeconds / nbOrbitPerDay;
        double a = System.Math.Cbrt(((t * t) * GM) / (4 * Constants.PI * Constants.PI));
        return SunSynchronousOrbit(a, eccentricity, epoch, localTimeOfNode, node, kind, argumentOfPeriapsis);
    }

    /// <summary>
    /// The local solar time at a planetocentric east longitude of the body at an epoch (#1000), a time of day in [0, 24 h).
    /// </summary>
    /// <param name="longitude">The planetocentric east longitude, rad, in the body-fixed frame (<see cref="Frame"/>); a
    /// geodetic longitude is the same angle. Any finite longitude, reduced modulo 2π.</param>
    /// <param name="epoch">The epoch.</param>
    /// <param name="kind">The Sun of the local time: <see cref="SolarTimeKind.True"/> (the default) CSPICE <c>et2lst_c</c>'s,
    /// (λ − λ☉ + π) with λ☉ the planetocentric longitude of the Sun seen from the centre of the body with LT+S;
    /// <see cref="SolarTimeKind.Mean"/>, the Earth only, UT1 from midnight plus the longitude.</param>
    /// <returns>A time of day in [0, 24 h), to the nearest tick, CSPICE <c>et2lst_c</c>'s without its rounding to the
    /// second. About a body other than the Earth it is a clock reading in local hours, 1/24 of the body's true solar day,
    /// not an SI duration: adding it to a <see cref="Time"/> has no meaning.</returns>
    /// <remarks>The mean kind reads UT1 − UTC from the Earth orientation parameters of the process
    /// (<see cref="Configuration.SetEarthOrientationParameters"/>, which also make the ITRS the body-fixed frame of the
    /// Earth). Without them it takes UT1 = UTC, within 0.9 s, while the true kind reads the real rotation of ITRF93, so the
    /// two kinds can then differ by up to 0.9 s beyond the equation of time.</remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="longitude"/> is not finite, or <paramref name="kind"/>
    /// is not a member of <see cref="SolarTimeKind"/>.</exception>
    /// <exception cref="ArgumentException"><see cref="SolarTimeKind.Mean"/> on a body other than the Earth.</exception>
    /// <exception cref="InvalidOperationException">The body is the Sun, or the data of the epoch are missing (the provider's
    /// exception).</exception>
    public TimeSpan LocalSolarTime(double longitude, in Time epoch, SolarTimeKind kind = SolarTimeKind.True)
    {
        if (!double.IsFinite(longitude))
            throw new ArgumentOutOfRangeException(nameof(longitude), longitude, "The longitude must be finite.");
        SolarTimes.Check(this, kind);
        return kind == SolarTimeKind.Mean ? SolarTimes.MeanAtLongitude(longitude, epoch) : SolarTimes.True(this, longitude, epoch);
    }


    /// <summary>
    /// Get temperature at given altitude (simple API for backward compatibility).
    /// </summary>
    /// <param name="altitude">Altitude in meters.</param>
    /// <returns>Temperature in Celsius.</returns>
    /// <remarks>
    /// The value of <see cref="GetAirTemperature(IAtmosphericContext)"/> for an altitude-only context: the configured model
    /// (NRLMSISE-00 throws without the geodetic position and the epoch), for an Earth without one the U.S. Standard
    /// Atmosphere 1976 (<see cref="EarthStandardAtmosphere"/>), which is not the NRLMSISE-00 its drag uses, for a Mars
    /// without one <see cref="MarsStandardAtmosphere"/>, that of its drag.
    /// </remarks>
    public double GetAirTemperature(double altitude)
    {
        return GetAirTemperature(AtmosphericContext.FromAltitude(altitude));
    }

    /// <summary>
    /// Get temperature with full atmospheric context.
    /// </summary>
    /// <param name="context">Atmospheric context with altitude, position, and time.</param>
    /// <returns>Temperature in Celsius; NaN without an atmosphere (see <see cref="GetAtmosphere(AtmosphericContext)"/>).</returns>
    public double GetAirTemperature(IAtmosphericContext context)
    {
        return AtmosphereFor(context)?.GetTemperature(context) ?? double.NaN;
    }

    /// <summary>
    /// Get air pressure at given altitude (simple API for backward compatibility).
    /// </summary>
    /// <param name="altitude">Altitude in meters.</param>
    /// <returns>Pressure in kPa.</returns>
    /// <remarks>
    /// The value of <see cref="GetAirPressure(IAtmosphericContext)"/> for an altitude-only context: the configured model
    /// (NRLMSISE-00 throws without the geodetic position and the epoch), for an Earth without one the U.S. Standard
    /// Atmosphere 1976 (<see cref="EarthStandardAtmosphere"/>), which is not the NRLMSISE-00 its drag uses, for a Mars
    /// without one <see cref="MarsStandardAtmosphere"/>, that of its drag.
    /// </remarks>
    public double GetAirPressure(double altitude)
    {
        return GetAirPressure(AtmosphericContext.FromAltitude(altitude));
    }

    /// <summary>
    /// Get air pressure with full atmospheric context.
    /// </summary>
    /// <param name="context">Atmospheric context with altitude, position, and time.</param>
    /// <returns>Pressure in kPa; 0 without an atmosphere (see <see cref="GetAtmosphere(AtmosphericContext)"/>).</returns>
    public double GetAirPressure(IAtmosphericContext context)
    {
        return AtmosphereFor(context)?.GetPressure(context) ?? 0.0;
    }

    /// <summary>
    /// Get air density at given altitude (simple API for backward compatibility).
    /// </summary>
    /// <param name="altitude">Altitude in meters.</param>
    /// <returns>Density in kg/m³.</returns>
    /// <remarks>
    /// The value of <see cref="GetAirDensity(IAtmosphericContext)"/> for an altitude-only context: the configured model
    /// (NRLMSISE-00 throws without the geodetic position and the epoch), for an Earth without one the U.S. Standard
    /// Atmosphere 1976 (<see cref="EarthStandardAtmosphere"/>), which is not the NRLMSISE-00 its drag uses, for a Mars
    /// without one <see cref="MarsStandardAtmosphere"/>, that of its drag.
    /// </remarks>
    public double GetAirDensity(double altitude)
    {
        return GetAirDensity(AtmosphericContext.FromAltitude(altitude));
    }

    /// <summary>
    /// Get air density with full atmospheric context.
    /// </summary>
    /// <param name="context">Atmospheric context with altitude, position, and time.</param>
    /// <returns>Density in kg/m³; 0 without an atmosphere (see <see cref="GetAtmosphere(AtmosphericContext)"/>).</returns>
    public double GetAirDensity(IAtmosphericContext context)
    {
        return AtmosphereFor(context)?.GetDensity(context) ?? 0.0;
    }

    /// <summary>
    /// Air density at a geodetic position and an epoch: the value of <see cref="GetAirDensity(IAtmosphericContext)"/>
    /// for the same context, without allocating when the model supports it (NRLMSISE-00): the context is full, so a
    /// model-less Earth gives NRLMSISE-00 at nominal space weather, the density of its drag.
    /// </summary>
    /// <param name="altitude">Altitude, in m.</param>
    /// <param name="geodeticLatitude">Geodetic latitude, in rad.</param>
    /// <param name="geodeticLongitude">Geodetic longitude, in rad.</param>
    /// <param name="epoch">Epoch.</param>
    /// <returns>Density in kg/m³; 0 without an atmospheric model.</returns>
    internal double GetAirDensity(double altitude, double geodeticLatitude, double geodeticLongitude, in Time epoch)
    {
        if (Atmosphere is IGeodeticDensityModel model)
        {
            return model.GetDensity(altitude, geodeticLatitude, geodeticLongitude, epoch);
        }

        return GetAirDensity(AtmosphericContext.FromPlanetodetic(new Coordinates.Planetodetic(geodeticLongitude, geodeticLatitude, altitude), epoch));
    }

    /// <summary>
    /// The density of <paramref name="model"/> at a geodetic position and an epoch, as
    /// <see cref="GetAirDensity(double, double, double, in Time)"/> reads the atmosphere of a body: the atmosphere of a
    /// propagation's options in place of the body's (R06 of #668).
    /// </summary>
    internal static double AirDensity(IAtmosphericModel model, double altitude, double geodeticLatitude,
        double geodeticLongitude, in Time epoch)
    {
        return model is IGeodeticDensityModel geodetic
            ? geodetic.GetDensity(altitude, geodeticLatitude, geodeticLongitude, epoch)
            : model.GetDensity(AtmosphericContext.FromPlanetodetic(
                new Coordinates.Planetodetic(geodeticLongitude, geodeticLatitude, altitude), epoch));
    }

    /// <summary>
    /// Get complete atmospheric data at given altitude (simple API).
    /// </summary>
    /// <param name="altitude">Altitude in meters.</param>
    /// <returns>Atmosphere record with temperature, pressure, and density.</returns>
    /// <remarks>
    /// The value of <see cref="GetAtmosphere(AtmosphericContext)"/> for an altitude-only context: the configured model, for
    /// an Earth without one the U.S. Standard Atmosphere 1976. With the geodetic position and the epoch, a model-less Earth
    /// gives the NRLMSISE-00 of its drag through <see cref="GetAtmosphere(AtmosphericContext)"/>.
    /// </remarks>
    public Atmosphere.Atmosphere GetAtmosphere(double altitude)
    {
        return GetAtmosphere(AtmosphericContext.FromAltitude(altitude));
    }

    /// <summary>
    /// Get complete atmospheric data with full atmospheric context.
    /// </summary>
    /// <param name="context">Atmospheric context with altitude, and optionally position and time.</param>
    /// <returns>Atmosphere record with temperature, pressure, density, and optional model-specific details.</returns>
    /// <remarks>
    /// The configured atmospheric model of the body answers, for every body. An Earth without one answers with
    /// NRLMSISE-00 at nominal space weather when the context holds the geodetic position and the epoch, the model its
    /// drag uses, with its molecular densities in <see cref="Atmosphere.Atmosphere.Details"/> (#674); without them, with the
    /// U.S. Standard Atmosphere 1976 (<see cref="EarthStandardAtmosphere"/>, −5 to 1000 km, continued above), its base
    /// atmosphere, which needs the altitude only (decided by S. Guillet, 2026-11-14). A Mars without one answers with
    /// <see cref="MarsStandardAtmosphere"/>, which needs the altitude only. A null context, which holds no
    /// altitude, and any other body without a model give the temperature NaN and the pressure and density 0, as
    /// <see cref="GetAirTemperature(IAtmosphericContext)"/>, <see cref="GetAirPressure(IAtmosphericContext)"/> and
    /// <see cref="GetAirDensity(IAtmosphericContext)"/> give.
    /// </remarks>
    public Atmosphere.Atmosphere GetAtmosphere(AtmosphericContext context)
    {
        var model = AtmosphereFor(context);
        if (model == null)
        {
            return new Atmosphere.Atmosphere
            {
                Temperature = double.NaN,
                Pressure = 0.0,
                Density = 0.0
            };
        }

        return model.GetAtmosphere(context);
    }

    /// <inheritdoc />
    internal override string ModelDifference(CelestialItem other)
    {
        var difference = base.ModelDifference(other);
        if (difference != null || other is not CelestialBody body || ReferenceEquals(this, other))
        {
            return difference;
        }

        if (Radii != body.Radii)
        {
            return "radii";
        }

        return AtmosphericModelComparer.AreEquivalent(AtmosphericModel, body.AtmosphericModel)
            ? null
            : "atmospheric model";
    }

    /// <summary>
    /// The type of the body, the one classification of <see cref="ToString"/> and of the command-line tool (#1038): planet,
    /// moon, asteroid, barycenter, star (the Sun included), Lagrange point, a site of a body SPICE names (body × 1000 +
    /// site, as #651 classifies it), or unknown for an identifier no category holds (#746), tested in that order.
    /// </summary>
    internal CelestialBodyType BodyType
    {
        get
        {
            if (IsPlanet) return CelestialBodyType.Planet;
            if (IsMoon) return CelestialBodyType.Moon;
            if (IsAsteroid) return CelestialBodyType.Asteroid;
            if (IsBarycenter) return CelestialBodyType.Barycenter;
            if (IsStar || IsSun) return CelestialBodyType.Star;
            if (IsLagrangePoint) return CelestialBodyType.LagrangePoint;
            // A site of a body SPICE names, body × 1000 + site, as #651 classifies it (#746: an empty type before)
            if (SpiceApi.IsSiteOfNamedBody(NaifId)) return CelestialBodyType.Site;
            // An identifier no category holds, as a body built from custom parameters may have (#746)
            return CelestialBodyType.Unknown;
        }
    }

    /// <summary>
    /// The type of the body, the lines of <see cref="CelestialItem.ToString"/>, then its fixed frame, radii (m),
    /// flattening and J2 to J4, every number in the shortest form that parses back to its property in the invariant
    /// culture (#681: the radii were printed to 7 significant digits, the equatorial radius of the Earth 0.4 m off).
    /// </summary>
    /// <remarks>
    /// The type is Planet, Moon, Asteroid, Barycenter, Star, Lagrange point, Site for a site of a body SPICE names (body ×
    /// 1000 + site, as #651 classifies it), or Unknown for an identifier no category holds (#746: both printed an empty
    /// type before). A body built from custom parameters, which has no body-fixed frame, prints an empty fixed frame (#746:
    /// <see cref="NullReferenceException"/> before).
    /// </remarks>
    public override string ToString()
    {
        var bodyType = BodyType switch
        {
            CelestialBodyType.Planet => "Planet",
            CelestialBodyType.Moon => "Moon",
            CelestialBodyType.Asteroid => "Asteroid",
            CelestialBodyType.Barycenter => "Barycenter",
            CelestialBodyType.Star => "Star",
            CelestialBodyType.LagrangePoint => "Lagrange point",
            CelestialBodyType.Site => "Site",
            _ => "Unknown"
        };

        // A body built from custom parameters has no body-fixed frame: an empty field (#746: NullReferenceException before)
        return $"{"Type :",TITLE_WIDTH} {bodyType,-VALUE_WIDTH}{Environment.NewLine}" +
               base.ToString() +
               $"{"Fixed frame :",TITLE_WIDTH} {Frame?.Name,-VALUE_WIDTH}{Environment.NewLine}" +
               $"{"Equatorial radius (m) :",TITLE_WIDTH} {EquatorialRadius.ToString(CultureInfo.InvariantCulture),-VALUE_WIDTH}{Environment.NewLine}" +
               $"{"Polar radius (m) :",TITLE_WIDTH} {PolarRadius.ToString(CultureInfo.InvariantCulture),-VALUE_WIDTH}{Environment.NewLine}" +
               $"{"Flattening :",TITLE_WIDTH} {Flattening.ToString(CultureInfo.InvariantCulture),-VALUE_WIDTH}{Environment.NewLine}" +
               $"{"J2 :",TITLE_WIDTH} {J2.ToString(CultureInfo.InvariantCulture),-VALUE_WIDTH}{Environment.NewLine}" +
               $"{"J3 :",TITLE_WIDTH} {J3.ToString(CultureInfo.InvariantCulture),-VALUE_WIDTH}{Environment.NewLine}" +
               $"{"J4 :",TITLE_WIDTH} {J4.ToString(CultureInfo.InvariantCulture),-VALUE_WIDTH}{Environment.NewLine}";
    }
}