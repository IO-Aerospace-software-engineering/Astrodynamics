using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.DataProvider;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Occultation;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Window = IO.Astrodynamics.TimeSystem.Window;

namespace IO.Astrodynamics.Body;

public abstract class CelestialItem : ILocalizable, IEquatable<CelestialItem>
{
    /// <summary>
    /// The data provider of the item, the global one when it was built. A static object of <see cref="Barycenters"/>,
    /// <see cref="PlanetsAndMoons"/> or <see cref="Stars"/> reads through <see cref="ItemProvider"/> instead: the provider
    /// it read its data from, or the global provider of the time of the read until its data are read.
    /// </summary>
    private protected readonly IDataProvider _dataProvider;

    /// <summary>
    /// The provider the item reads through: <see cref="_dataProvider"/> for an item built by a constructor; for a static
    /// object of <see cref="Barycenters"/>, <see cref="PlanetsAndMoons"/> or <see cref="Stars"/>, the provider it read its
    /// data from, and until it has read them the global provider of the time of the read, so that a read that failed on
    /// one provider is tried again on the provider set since.
    /// </summary>
    private protected IDataProvider ItemProvider =>
        _deferred == null ? _dataProvider : Volatile.Read(ref _resolved)?.Provider ?? Configuration.Instance.DataProvider;

    private protected const int TITLE_WIDTH = 32;
    private protected const int VALUE_WIDTH = 32;

    /// <summary>
    /// Gets the NAIF ID of the celestial item.
    /// </summary>
    public int NaifId { get; }

    /// <summary>
    /// Gets the name of the celestial item.
    /// </summary>
    public string Name { get; }

    private readonly double _mass;
    private readonly double _gm;
    private readonly GravitationalField _gravitationalField;
    private OrbitalParameters.OrbitalParameters _initialOrbitalParameters;

    /// <summary>
    /// Gets the mass of the celestial item.
    /// </summary>
    /// <remarks>
    /// For a static object of <see cref="Barycenters"/>, <see cref="PlanetsAndMoons"/> or <see cref="Stars"/>, read from
    /// the data provider at the first read, as <see cref="GM"/>, <see cref="InitialOrbitalParameters"/> and the
    /// provider-backed members of a <see cref="CelestialBody"/>: a read the provider cannot answer throws its exception
    /// (<see cref="ArgumentException"/> naming <c>naifId</c> for missing information) and is tried again at the next read,
    /// on the provider set at that time; so does a read whose provider gives a GM or, for a body, radii of 0 (SPICE before
    /// <c>LoadKernels</c>), with <see cref="InvalidOperationException"/> naming the missing variable (third round of #668:
    /// before, those zeros were kept for the life of the process); once read, the object keeps the provider it read its
    /// data from. On the <see cref="SpiceDataProvider"/> the data are read again at the first read after each
    /// <see cref="SpiceApi.LoadKernels(FileSystemInfo)"/>, <see cref="SpiceApi.UnloadKernels(FileSystemInfo)"/> or <see cref="SpiceApi.ClearKernels"/>, so
    /// that they follow the kernel pool (a J2, a frame association or an SPK loaded after the first read; before the third
    /// round of #668, the data of the first read were kept for the life of the process); data equal to those held keep the
    /// instances held.
    /// </remarks>
    public double Mass => _deferred == null ? _mass : Resolved.Mass;

    /// <summary>
    /// Gets the standard gravitational parameter (GM) of the celestial item.
    /// </summary>
    /// <remarks>In the seconds of the system of the body (<see cref="CelestialBody.ReferenceSystem"/>), whose
    /// <see cref="ReferenceSystem.GravitationalParameter"/> gives the same value with its scale. The Earth's is that of a
    /// geocentric orbit, 3.986004415e14 m³/s² in TT, not the <c>BODY399_GM</c> of the kernels, which is in TDB, unless another
    /// was given (since 14.0.0); every other body keeps that of its data provider.</remarks>
    public double GM => _deferred == null ? _gm : Resolved.GM;

    /// <summary>
    /// The GM of this body where it is not the centre of the motion: that of the system of the planetary ephemerides, in TDB
    /// seconds (<see cref="ReferenceSystem"/>).
    /// </summary>
    internal double EphemerisGM => _deferred == null ? _ephemerisGm : Resolved.EphemerisGM;

    private readonly double _ephemerisGm;

    /// <summary>
    /// Gets the gravitational field of the celestial item.
    /// </summary>
    protected GravitationalField GravitationalField => _deferred == null ? _gravitationalField : Resolved.GravitationalField;

    /// <summary>The gravitational field of the body, for the description of a force model (CDM export).</summary>
    internal GravitationalField Field => GravitationalField;

    /// <summary>
    /// The geopotential model the body was built with, null for a point mass: a propagation builds its own field from it
    /// (R06 of #668, one field per run over the shared coefficients), so that propagations sharing the body never share a
    /// field.
    /// </summary>
    internal GeopotentialModelParameters GeopotentialModel { get; }

    /// <summary>
    /// The gravitational field a propagation about this item evaluates: a new geopotential field of
    /// <paramref name="parameters"/> (the body's model by default), with the constants and the GM this item gives it,
    /// or the point mass of the item, which holds no buffer, when there is no model (R06 of #668).
    /// </summary>
    /// <param name="parameters">The model, or null for the body's own.</param>
    internal GravitationalField CreatePropagationField(GeopotentialModelParameters parameters = null)
    {
        parameters ??= GeopotentialModel;
        return parameters == null ? GravitationalField : CreateGravitationalField(GM, parameters);
    }

    /// <summary>
    /// Gets or sets the initial orbital parameters of the celestial item.
    /// </summary>
    public OrbitalParameters.OrbitalParameters InitialOrbitalParameters
    {
        get => _deferred == null ? _initialOrbitalParameters : Resolved.InitialOrbitalParameters;
        internal set
        {
            if (_deferred != null)
            {
                throw new InvalidOperationException("The orbit of a static solar system object is read from its data provider.");
            }

            _initialOrbitalParameters = value;
        }
    }

    /// <summary>
    /// The epoch and the frame of the orbit of a static object of <see cref="Barycenters"/>, <see cref="PlanetsAndMoons"/>
    /// or <see cref="Stars"/>, whose provider data are read at the first read of a member that needs them; null for any
    /// other item, whose constructor reads them.
    /// </summary>
    private readonly DeferredData _deferred;

    private sealed record DeferredData(Frame Frame, Time Epoch);

    /// <summary>
    /// The provider data of an item built by the natural-body constructor: the body information, the mass, the GM, the
    /// gravitational field and the orbit about the barycentre of its system.
    /// </summary>
    private protected class ProviderData
    {
        internal IDataProvider Provider { get; init; }
        internal CelestialBodyInfo Information { get; set; }
        internal double Mass { get; set; }
        internal double GM { get; set; }
        internal double EphemerisGM { get; set; }
        internal GravitationalField GravitationalField { get; set; }
        internal OrbitalParameters.OrbitalParameters InitialOrbitalParameters { get; set; }

        /// <summary>
        /// The generation of the kernel pool the data were read at (<see cref="SpiceApi.KernelPoolGeneration"/>) for the
        /// <see cref="SpiceDataProvider"/>, -1 for any other provider, whose data are read once.
        /// </summary>
        internal long Generation;

        /// <summary>Whether the data hold: read from another provider than SPICE, or at the current generation of its pool.</summary>
        internal bool IsCurrent
        {
            get
            {
                long generation = Volatile.Read(ref Generation);
                return generation < 0 || generation == SpiceApi.KernelPoolGeneration;
            }
        }

        /// <summary>
        /// Whether <paramref name="other"/> holds the same values: the information (NaN equal to NaN), the mass, the GM
        /// and the orbit; a <see cref="CelestialBody"/> adds its members.
        /// </summary>
        internal virtual bool HasSameValues(ProviderData other) =>
            Equals(Information, other.Information) && Mass.Equals(other.Mass) && GM.Equals(other.GM)
            && EphemerisGM.Equals(other.EphemerisGM)
            && Equals(InitialOrbitalParameters, other.InitialOrbitalParameters);
    }

    // The provider data of a deferred item, once read; published once, never under a lock (#623)
    private ProviderData _resolved;

    /// <summary>Whether the item is a static object whose provider data are read at first use.</summary>
    private protected bool IsDeferred => _deferred != null;

    /// <summary>
    /// The provider data of a deferred item: read at the first call from the global provider of that time, built exactly
    /// as the natural-body constructor builds them, once the provider gives a GM and, for a body, radii
    /// (<see cref="RequireKernelData"/>); a read that throws caches nothing, so that the next call tries again,
    /// on the global provider of its own time. Once read, the item keeps its provider; on the <see cref="SpiceDataProvider"/>
    /// its data hold for the generation of the kernel pool they were read at (<see cref="SpiceApi.KernelPoolGeneration"/>),
    /// and the first call after a <c>LoadKernels</c>, <c>UnloadKernels</c> or <c>ClearKernels</c> reads them again: data
    /// equal to those held keep the objects held (the frame, the orbit), other data replace them, and a read that throws
    /// (the kernels unloaded) keeps nothing new, so that the next call tries again (third round of #668: before, the data
    /// of the first read were kept for the life of the process, those of a partial load included). The data are published
    /// with a compare-exchange, never under a lock held across the provider call, so that a thread holding the SPICE lock
    /// never waits for another (#623); two threads that read at once may both read, and the first published is kept.
    /// </summary>
    private protected ProviderData Resolved
    {
        get
        {
            var data = Volatile.Read(ref _resolved);
            return data != null && data.IsCurrent ? data : Resolve(data);
        }
    }

    private ProviderData Resolve(ProviderData held)
    {
        // The generation before the reads: a change of the pool during them leaves the data to be read again
        var provider = held?.Provider ?? Configuration.Instance.DataProvider;
        long generation = provider is SpiceDataProvider ? SpiceApi.KernelPoolGeneration : -1;
        var data = ReadProviderData(provider, _deferred.Frame, _deferred.Epoch);
        data.Generation = generation;
        if (held != null && data.HasSameValues(held))
        {
            // The same values: the objects held stay, so that a read gives the instances an earlier one gave
            Volatile.Write(ref held.Generation, generation);
            return Volatile.Read(ref _resolved);
        }

        var published = Interlocked.CompareExchange(ref _resolved, data, held);
        if (published != held)
        {
            return published;
        }

        // Listed by the observer of its orbit, as the natural-body constructor lists its item
        ExtendedInformation = data.Information;
        (data.InitialOrbitalParameters?.Observer as CelestialItem)?.AddSatellite(this);
        return data;
    }

    /// <summary>
    /// Reads the provider data of a deferred item from <paramref name="provider"/>; a <see cref="CelestialBody"/> adds its own.
    /// </summary>
    private protected virtual ProviderData ReadProviderData(IDataProvider provider, Frame frame, in Time epoch) =>
        ReadItemData(new ProviderData { Provider = provider }, frame, epoch);

    /// <summary>
    /// Fills <paramref name="data"/> as the natural-body constructor reads its item: the information of its provider,
    /// the GM and mass, the point-mass field and the orbit about the barycentre of the system.
    /// </summary>
    private protected T ReadItemData<T>(T data, Frame frame, in Time epoch) where T : ProviderData
    {
        var information = data.Provider.GetCelestialBodyInfo(NaifId);
        if (string.IsNullOrEmpty(information.Name))
        {
            throw new InvalidOperationException(
                "Celestial celestialItem name can't be defined, please check if you have loaded associated kernels");
        }

        RequireKernelData(information);
        data.Information = information;
        (data.GM, data.EphemerisGM) = ReferenceSystem.ResolveGravitationalParameter(this, information);
        data.Mass = data.GM / Constants.GravitationalConstant;
        data.GravitationalField = new GravitationalField();
        data.InitialOrbitalParameters = NaifId != 0 && (IsPlanet || IsMoon || IsBarycenter || IsSun)
            ? ReadStateAboutBarycenter(epoch, frame)
            : null;
        return data;
    }

    /// <summary>
    /// Checks that the information a deferred item read holds the data the kernels give each static object, before its
    /// orbit is read: a GM (on SPICE <c>BODYnnn_GM</c>, for the solar system barycentre the sum of <c>BODY1_GM</c> to
    /// <c>BODY10_GM</c>); a <see cref="CelestialBody"/> adds its radii.
    /// </summary>
    /// <exception cref="InvalidOperationException">The provider gives no such datum (a GM or radii of 0, which SPICE answers
    /// for a variable no loaded kernel defines; a GM that is not finite and above 0, the one predicate of the users of a GM,
    /// <see cref="OrbitalParameters.OrbitalParameters.IsGravitationalParameter"/>, so +Infinity too since #940, which
    /// passed before): the message names the variable. Nothing is kept, so that the next read tries again (third round of
    /// #668: before, a read before <c>LoadKernels</c> kept the zeros SPICE answered for the life of the process).</exception>
    private protected virtual void RequireKernelData(CelestialBodyInfo information)
    {
        if (!OrbitalParameters.OrbitalParameters.IsGravitationalParameter(information.GM))
        {
            throw MissingKernelData("GM", NaifId == 0 ? "any of BODY1_GM to BODY10_GM" : $"BODY{NaifId}_GM",
                "a GM kernel such as gm_de440.tpc");
        }
    }

    /// <summary>The exception of a static object whose provider gives no <paramref name="datum"/>.</summary>
    private protected InvalidOperationException MissingKernelData(string datum, string variables, string kernel) =>
        new($"The data provider gives no {datum} for {Name} ({NaifId}), a static object of Barycenters, PlanetsAndMoons or " +
            $"Stars: on SPICE, no loaded kernel defines {variables} ({kernel}). Its data are not kept: the next read tries " +
            "again, on the provider set at that time.");

    /// <summary>
    /// The satellites orbiting the celestial item, held weakly, by instance (#676).
    /// </summary>
    private readonly WeakSatellites _satellites = new();

    /// <summary>
    /// Whether the item is listed by an observer of any kind (the natural-body constructor), or by a
    /// <see cref="CelestialBody"/> observer only (the constructor of custom parameters).
    /// </summary>
    private readonly bool _listedByAnyObserver;

    /// <summary>
    /// Gets a read-only collection of satellites orbiting the celestial item: the instances whose initial orbital
    /// parameters have it as observer, by reference, whose constructor completed (#676).
    /// </summary>
    /// <remarks>
    /// A live view: the collection holds its items weakly, so that an item referenced nowhere else leaves it when it is
    /// collected, and is safe across threads, constructions about one body on several threads included. Two items of one
    /// NAIF id are both listed. The order of the enumeration is not specified; <see cref="IReadOnlyCollection{T}.Count"/>
    /// enumerates. Before 11.0.0 it held its items strongly in a set compared by NAIF id, without a lock, and listed an
    /// item whose constructor then threw.
    /// </remarks>
    public IReadOnlyCollection<CelestialItem> Satellites => _satellites;

    /// <summary>
    /// The information the data provider gave on a natural body (private protected since 11.0.0, R04 of #668: protected,
    /// of the interop struct <c>IO.Astrodynamics.DTO.CelestialBody</c>, before).
    /// </summary>
    /// <remarks>
    /// Null for a static object of <see cref="Barycenters"/>, <see cref="PlanetsAndMoons"/> or <see cref="Stars"/> until
    /// its provider data are read, at the first read of a member that needs them.
    /// </remarks>
    private protected CelestialBodyInfo ExtendedInformation;

    /// <summary>
    /// Gets a value indicating whether the celestial item is a spacecraft.
    /// </summary>
    public bool IsSpacecraft => NaifId < 0;

    /// <summary>
    /// Gets a value indicating whether the celestial item is a barycenter.
    /// </summary>
    public bool IsBarycenter => NaifId is >= 0 and < 10;

    /// <summary>
    /// Gets a value indicating whether the celestial item is the Sun.
    /// </summary>
    public bool IsSun => NaifId == 10;

    /// <summary>
    /// Gets a value indicating whether the celestial item is a planet.
    /// </summary>
    public bool IsPlanet => NaifId is > 100 and < 1000 && (NaifId % 100) == 99;

    /// <summary>
    /// Gets a value indicating whether the celestial item is a moon.
    /// </summary>
    public bool IsMoon => (NaifId is > 100 and < 1000 && (NaifId % 100) != 99) && !IsLagrangePoint;

    /// <summary>
    /// Gets a value indicating whether the celestial item is an asteroid: an identifier from 1001 to 999999999 that is
    /// not a site's (its body's identifier times 1000 plus its own, a planet or a moon SPICE names, as
    /// <see cref="Surface.Site.NaifId"/> builds it: 399013 is DSS-13 on the Earth). Before 11.0.0 a site identifier was an
    /// asteroid, about the Sun (#651). An identifier of the form of a site whose body SPICE does not name is still one:
    /// SPICE's NOTO (398989) and NEW NORCIA (398990), 398 being no body (<see cref="SpiceApi.IsSiteOfNamedBody"/>).
    /// </summary>
    /// <remarks>For an identifier of the form of a site, reads the name of its body in SPICE under the shared lock.</remarks>
    public bool IsAsteroid => this.NaifId is > 1000 and < FirstStarNaifId && !SpiceApi.IsSiteOfNamedBody(NaifId);

    /// <summary>
    /// Gets a value indicating whether the celestial item is a star: an identifier of 1000000000 and above, that of a
    /// <see cref="Star"/> (1000000000 plus its catalog number), so that the star of catalog number 0 is one (#931, decided
    /// by S. Guillet, 2026-12-07: before, above 1000000000, and 1000000000 was neither a star nor an asteroid).
    /// </summary>
    public bool IsStar => this.NaifId >= FirstStarNaifId;

    /// <summary>
    /// The first identifier of the stars of the library, 1000000000 (<see cref="IsStar"/>), the end of the asteroids
    /// (<see cref="IsAsteroid"/>) and of the identifiers of the natural bodies, which the natural-body constructors, the
    /// native record of <see cref="SpiceApi.GetCelestialBodyInfo"/> and <c>CelestialBody::IsAsteroid</c> of the native
    /// layer stop below (#931).
    /// </summary>
    internal const int FirstStarNaifId = 1000000000;

    /// <summary>
    /// Gets a value indicating whether the celestial item is a Lagrange point.
    /// </summary>
    public bool IsLagrangePoint => this.NaifId is 391 or 392 or 393 or 394 or 395;

    /// <summary>
    /// Gets a value indicating whether this object's ephemeris is backed by SPICE kernels.
    /// Planets, moons, barycenters, Sun, and asteroids are always SPICE-backed.
    /// Spacecraft and stars are not by default (overridable).
    /// </summary>
    public virtual bool IsSpiceBacked => !IsSpacecraft && !IsStar;

    /// <summary>
    /// Gets the barycenter of motion identifier: for a natural body the barycentre of its system (0 for the Sun, a
    /// barycentre or an asteroid); for a <see cref="LagrangePoint"/> 3 for L1 and L2, 0 for L3, L4 and L5 (#914); for
    /// an item built from custom parameters (a <see cref="Spacecraft.Spacecraft"/>, a custom <see cref="CelestialBody"/>)
    /// the barycentre of the observer of its initial orbital parameters, the observer
    /// itself when it is a barycentre, 0 without an initial orbit, set again by
    /// <see cref="Spacecraft.Spacecraft.SetInitialOrbitalParameters"/> (#747: before, 0 whatever the orbit).
    /// </summary>
    public int BarycenterOfMotionId { get; protected set; }

    /// <summary>
    /// Gets the center of motion identifier: for a natural body the body it orbits (10 for a planet, its planet for a
    /// moon); for a <see cref="LagrangePoint"/> the Earth barycentre, 3, for L1 and L2, the Sun, 10, for L3, L4 and L5
    /// (#914); for an item built from custom parameters the observer of its initial orbital parameters, 0 without an
    /// initial orbit, set again by <see cref="Spacecraft.Spacecraft.SetInitialOrbitalParameters"/> (#747: before, 0
    /// whatever the orbit).
    /// </summary>
    public int CenterOfMotionId { get; protected set; }

    /// <summary>
    /// Instantiate celestial item from naif id with orbital parameters at given frame and epoch
    /// </summary>
    /// <param name="naifId">Naif identifier</param>
    /// <param name="frame">Initial orbital parameters frame</param>
    /// <param name="epoch">Epoch</param>
    /// <param name="geopotentialModelParameters">The gravity model of the body, or null for a point mass.</param>
    /// <param name="gravitationalParameter">The gravitational parameter of the body, in either scale, or null for that of the
    /// data provider.</param>
    /// <exception cref="ArgumentException"><paramref name="geopotentialModelParameters"/> is the model of another body, or
    /// <paramref name="gravitationalParameter"/> has no value.</exception>
    /// <exception cref="ArgumentException"><paramref name="naifId"/> is 1000000000 or above, the identifier of a star
    /// (<see cref="IsStar"/>), which the natural-body constructors refuse whatever the data provider holds: build a
    /// <see cref="Star"/> from its catalog. Checked before the data provider is read (#931, decided by S. Guillet, 2026-12-07: before, an identifier of
    /// that range a kernel names was read, its record about the Sun and the solar system barycentre, and the constructor
    /// threw <see cref="ArgumentException"/> "Invalid Naif Id" naming no parameter; one no kernel names threw the
    /// provider's <see cref="ArgumentException"/>, naming <c>naifId</c>).</exception>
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
    protected CelestialItem(int naifId, Frame frame, in Time epoch, GeopotentialModelParameters geopotentialModelParameters = null,
        GravitationalParameter? gravitationalParameter = null)
    {
        ThrowIfStarId(naifId);
        _dataProvider = Configuration.Instance.DataProvider;
        _listedByAnyObserver = true;
        ExtendedInformation = _dataProvider.GetCelestialBodyInfo(naifId);

        NaifId = naifId;
        Name = string.IsNullOrEmpty(ExtendedInformation.Name)
            ? throw new InvalidOperationException(
                "Celestial celestialItem name can't be defined, please check if you have loaded associated kernels")
            : ExtendedInformation.Name;

        // One GM per body, in the scale of its system, and in TDB where the body is not the centre
        (_gm, _ephemerisGm) = gravitationalParameter is { } given
            ? ReferenceSystem.ResolveGravitationalParameter(this, given.Required(nameof(gravitationalParameter)))
            : ReferenceSystem.ResolveGravitationalParameter(this, ExtendedInformation);
        _mass = _gm / Constants.GravitationalConstant;
        RequireOwnModel(geopotentialModelParameters, nameof(geopotentialModelParameters));
        _gravitationalField = CreateGravitationalField(_gm, geopotentialModelParameters);
        GeopotentialModel = geopotentialModelParameters;

        BarycenterOfMotionId = FindBarycenterOfMotionId(this);
        CenterOfMotionId = FindCenterOfMotionId(this);

        if (NaifId == 0) return;
        if (IsPlanet || IsMoon || IsBarycenter || IsSun)
            InitialOrbitalParameters = ReadStateAboutBarycenter(epoch, frame);
    }

    /// <summary>
    /// Refuses the identifier of a star (<see cref="FirstStarNaifId"/> and above) where a natural body is read from the
    /// data provider or SPICE, naming <c>naifId</c> (#931): the natural-body constructors,
    /// <see cref="SpiceApi.GetCelestialBodyInfo"/> and <see cref="DataProvider.MemoryDataProvider.GetCelestialBodyInfo"/>.
    /// </summary>
    internal static void ThrowIfStarId(int naifId)
    {
        if (naifId >= FirstStarNaifId)
        {
            throw new ArgumentException(
                $"The NAIF identifier {naifId} is that of a star of the library (1000000000 plus its catalog number), not of a natural body the data provider describes: build it with new Star(...) from its catalog.",
                nameof(naifId));
        }
    }

    /// <summary>
    /// A static object of <see cref="Barycenters"/>, <see cref="PlanetsAndMoons"/> or <see cref="Stars"/>: its identifiers
    /// and the name of its <paramref name="knownObject"/>, without any read of the data provider, whose data (information,
    /// GM, orbit about the barycentre at <paramref name="epoch"/> in <paramref name="frame"/>) are read at the first read
    /// of a member that needs them (<see cref="Resolved"/>), with the point-mass field.
    /// </summary>
    /// <remarks>
    /// Before, the static classes built their objects with the natural-body constructor, which read the provider in their
    /// type initializer: a missing datum threw a <see cref="TypeInitializationException"/> that the runtime keeps for the
    /// life of the process, so that every later use failed, even once the data existed.
    /// </remarks>
    private protected CelestialItem(NaifObject knownObject, Frame frame, in Time epoch)
    {
        _dataProvider = Configuration.Instance.DataProvider;
        _listedByAnyObserver = true;
        _deferred = new DeferredData(frame, epoch);
        NaifId = knownObject.NaifId;
        Name = knownObject.Name;
        BarycenterOfMotionId = FindBarycenterOfMotionId(this);
        CenterOfMotionId = FindCenterOfMotionId(this);
    }

    // The state about the barycenter of the body's system; null when the loaded kernels do not chain the body to it (Mars
    // to Pluto and their moons with de440s alone), and the sphere of influence of a CelestialBody is then +Infinity, as
    // for a body built from custom parameters. Before #454 the native read returned an undefined state there; a read
    // that needs the body's position still throws. A provider without information on the barycentre, which SPICE always
    // names (0 to 9), throws ArgumentException for its identifier (MemoryDataProvider, #680): the identifier is the
    // library's, not the caller's, and the barycentre's information is missing data, so the body builds without an orbit
    // as when the barycentre's state is missing, and as the same body built on SPICE
    private OrbitalParameters.OrbitalParameters ReadStateAboutBarycenter(in Time epoch, Frame frame)
    {
        Barycenter barycenter;
        try
        {
            barycenter = new Barycenter(BarycenterOfMotionId, epoch);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }

        try
        {
            return GetEphemeris(epoch, barycenter, frame, Aberration.None);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Constructor of an item built from custom parameters
    /// </summary>
    /// <param name="naifId"></param>
    /// <param name="name"></param>
    /// <param name="mass">The mass in kg, finite and not negative; its GM is the mass times
    /// <see cref="Constants.GravitationalConstant"/>. A mass of 0 is accepted: its GM of 0 is refused where a GM is
    /// needed (the conversions of orbital parameters about the item, #863, and the solvers, #913).</param>
    /// <param name="initialOrbitalParameters"></param>
    /// <param name="geopotentialModelParameters"></param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null or empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mass"/> is NaN, an infinity or negative, before
    /// anything is built or read (#929, decided by S. Guillet, 2026-12-07; before, NaN and +Infinity were accepted, a NaN or
    /// infinite GM with them, and a negative mass threw <see cref="ArgumentException"/> naming no parameter).</exception>
    protected CelestialItem(int naifId, string name, double mass, OrbitalParameters.OrbitalParameters initialOrbitalParameters,
        GeopotentialModelParameters geopotentialModelParameters = null)
    {
        if (string.IsNullOrEmpty(name))
        {
            throw new ArgumentException("CelestialItem must have a name");
        }

        // #929: a mass that is not finite gave a GM that is not finite, accepted until a conversion or a solver refused it
        if (!double.IsFinite(mass) || mass < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(mass), mass, "The mass of a celestial item must be finite and not negative (kg).");
        }

        _dataProvider = Configuration.Instance.DataProvider;

        NaifId = naifId;
        Name = name;
        _mass = mass;
        _gm = mass * Constants.GravitationalConstant;
        _ephemerisGm = ReferenceSystem.ToEphemeris(this, _gm);
        InitialOrbitalParameters = initialOrbitalParameters;
        RequireOwnModel(geopotentialModelParameters, nameof(geopotentialModelParameters));
        _gravitationalField = CreateGravitationalField(_gm, geopotentialModelParameters);
        GeopotentialModel = geopotentialModelParameters;
        // #747: about the observer of the initial orbit, as the natural-body constructors give it (before, 0 and 0)
        SetCustomCenterOfMotion(initialOrbitalParameters);
    }

    /// <summary>
    /// Sets the centre and the barycentre of motion of an item built from custom parameters from its initial orbital
    /// parameters (#747): at construction, and again whenever its initial orbit is replaced
    /// (<see cref="Spacecraft.Spacecraft.SetInitialOrbitalParameters"/>).
    /// </summary>
    private protected void SetCustomCenterOfMotion(OrbitalParameters.OrbitalParameters initialOrbitalParameters)
    {
        CenterOfMotionId = CustomCenterOfMotionId(initialOrbitalParameters);
        BarycenterOfMotionId = CustomBarycenterOfMotionId(initialOrbitalParameters);
    }

    /// <summary>
    /// The centre of motion of an item built from custom parameters: the observer of its initial orbital parameters, 0
    /// without them (#747).
    /// </summary>
    private static int CustomCenterOfMotionId(OrbitalParameters.OrbitalParameters initialOrbitalParameters) =>
        initialOrbitalParameters?.Observer?.NaifId ?? 0;

    /// <summary>
    /// The barycentre of motion of an item built from custom parameters: the barycentre of the observer of its initial
    /// orbital parameters, the observer itself when it is a barycentre, that of the body of a site, 0 without them (#747).
    /// </summary>
    private static int CustomBarycenterOfMotionId(OrbitalParameters.OrbitalParameters initialOrbitalParameters) =>
        initialOrbitalParameters?.Observer switch
        {
            null => 0,
            CelestialItem { IsBarycenter: true } barycenter => barycenter.NaifId,
            CelestialItem item => item.BarycenterOfMotionId,
            Surface.Site site => site.CelestialBody.BarycenterOfMotionId,
            _ => 0
        };

    /// <summary>
    /// Refuses a gravity model of another body: its coefficients, its radius and its axes describe that body only.
    /// </summary>
    /// <param name="parameters">The model, or null.</param>
    /// <param name="paramName">The name of the argument or of the options it was given as.</param>
    /// <exception cref="ArgumentException">The model is that of another body.</exception>
    internal void RequireOwnModel(GeopotentialModelParameters parameters, string paramName)
    {
        if (parameters != null && parameters.BodyNaifId != NaifId)
        {
            throw new ArgumentException(
                $"The gravity model {parameters.Description} is that of {parameters.BodyName} ({parameters.BodyNaifId}), not of " +
                $"{Name} ({NaifId}): a model gives the field of its own body only.", paramName);
        }
    }

    // Whether a gravity model is in the axes that the data provider gives this body: its field is then computed in the body-fixed
    // frame of the body, which the application may have set more precisely (CelestialBody.Frame)
    private bool IsOwnFrame(Frame frame) =>
        frame is null || string.Equals(frame.Name, (_deferred == null ? ExtendedInformation : Resolved.Information)?.FrameName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The gravitational field of this body: the point mass, or the geopotential of <paramref name="parameters"/>, a model of
    /// this body (<see cref="RequireOwnModel"/>), its harmonics with the constants and the axes of the model, the central term
    /// with <paramref name="gm"/>, the one GM of the body (decisions D2 and D3 of #444).
    /// </summary>
    internal GravitationalField CreateGravitationalField(double gm, GeopotentialModelParameters parameters)
    {
        if (parameters == null)
        {
            return new GravitationalField();
        }

        // The coefficients of the parameters, read once and shared by every body built from them (#674); the GM of the model
        // in the seconds of the system of the body
        return new GeopotentialGravitationalField(parameters.ModelReader, parameters.GeopotentialDegree,
            parameters.GravitationalParameter.In(ReferenceSystem.TimeArgumentOf(this).Scale).Value, parameters.ReferenceRadius, gm,
            parameters.ModelName, IsOwnFrame(parameters.Frame) ? null : parameters.Frame, parameters.Tide);
    }

    /// <summary>
    /// The celestial item of a NAIF identifier, read from the data provider: a <see cref="Barycenter"/> below 10; a
    /// <see cref="LagrangePoint"/> for 391 to 395, with its state at J2000 TDB about the Earth barycentre as its
    /// <c>InitialOrbitalParameters</c>, null when the data provider lacks that state (#862, decided by S. Guillet,
    /// 2026-12-05: before, <see cref="InvalidOperationException"/> naming J2000, which no read by identifier needs), as a
    /// planet the kernels do not chain to its barycentre; for an identifier of the form of a site whose body
    /// SPICE does not name, SPICE's NOTO (398989) and NEW NORCIA (398990), the object of the kernels read by its identifier
    /// that <see cref="SpiceApi.ReadEphemeris(Time, int, int, Frame, Aberration)"/> builds as its observer (#760: before, a
    /// <see cref="CelestialBody"/>, which threw <see cref="InvalidOperationException"/> for want of a frame), and the
    /// <see cref="CelestialBody"/> of that frame when a loaded kernel gives one of them a frame (<c>OBJECT_398989_FRAME</c>),
    /// as before; otherwise a
    /// <see cref="CelestialBody"/>, of the ecliptic J2000 at J2000 TDB.
    /// </summary>
    /// <param name="naifId">The NAIF identifier.</param>
    /// <exception cref="ArgumentException">The data provider holds no information on <paramref name="naifId"/>
    /// (<c>naifId</c>, #680), or <paramref name="naifId"/> is 1000000000 or above, the identifier of a star
    /// (<see cref="IsStar"/>), refused before any read (<c>naifId</c>, #931).</exception>
    /// <exception cref="InvalidOperationException">The data provider lacks the frame of a body.</exception>
    /// <remarks>The GM of a natural body is the data provider's, kept as given, but that of the Earth of the kernels, which is the
    /// TT value of a geocentric orbit (<see cref="GM"/>, #1136), and the mass GM / G (#935, decided by S. Guillet, 2026-12-07):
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
    public static CelestialItem Create(int naifId)
    {
        ThrowIfStarId(naifId);
        if (naifId < 10)
        {
            return new Barycenter(naifId);
        }

        if (LagrangePoints.L1.NaifId <= naifId && naifId <= LagrangePoints.L5.NaifId)
        {
            return LagrangePoint.FromProvider(new NaifObject(naifId, $"L{naifId - 390}"));
        }

        // NOTO and NEW NORCIA: no body, the object the reads by identifiers build (#760), unless a kernel gives them a frame
        // (OBJECT_398989_FRAME), which makes them a body as for the constructor
        if (SpiceApi.IsKernelObjectId(naifId) &&
            string.IsNullOrEmpty(Configuration.Instance.DataProvider.GetCelestialBodyInfo(naifId).FrameName))
        {
            return SpiceApi.CreateKernelObject(naifId);
        }

        return new CelestialBody(naifId);
    }

    /// <summary>
    /// Lists the item by the observer of its initial orbital parameters: any observer for the natural-body constructor, a
    /// <see cref="CelestialBody"/> only for the constructor of custom parameters. The last statement of each constructor
    /// of a derived class that does not chain to another one, after every check, so that a constructor that throws lists
    /// nothing (#676).
    /// </summary>
    private protected void RegisterWithObserver()
    {
        var observer = _listedByAnyObserver
            ? InitialOrbitalParameters?.Observer as CelestialItem
            : InitialOrbitalParameters?.Observer as CelestialBody;
        observer?.AddSatellite(this);
    }

    internal void AddSatellite(CelestialItem celestialItem)
    {
        _satellites.Add(celestialItem);
    }

    internal void RemoveSatellite(CelestialItem celestialItem)
    {
        _satellites.Remove(celestialItem);
    }

    /// <summary>
    /// The geometric state of this item seen from <paramref name="observer"/> in ICRF at <paramref name="epoch"/>: the read
    /// of <see cref="GetEphemeris(in Time, ILocalizable, Frame, Aberration)"/> with <see cref="Frame.ICRF"/> and
    /// <see cref="Aberration.None"/>, bit for bit, the defaults of the propagation and of the attitude targets (R20 of #668).
    /// </summary>
    /// <param name="epoch">The epoch of the state.</param>
    /// <param name="observer">The origin of the state.</param>
    /// <returns>The state vector of this item relative to <paramref name="observer"/>, in ICRF, without correction.</returns>
    public StateVector GetEphemeris(in Time epoch, ILocalizable observer)
    {
        return GetEphemeris(epoch, observer, Frame.ICRF, Aberration.None);
    }

    /// <summary>
    /// The geometric states of this item seen from <paramref name="observer"/> in ICRF every <paramref name="stepSize"/> over
    /// <paramref name="searchWindow"/>: the read of
    /// <see cref="GetEphemeris(in Window, ILocalizable, Frame, in TimeSpan, Aberration)"/> with <see cref="Frame.ICRF"/>
    /// and <see cref="Aberration.None"/>, bit for bit (R20 of #668).
    /// </summary>
    /// <param name="searchWindow">The window of the states.</param>
    /// <param name="observer">The origin of the states.</param>
    /// <param name="stepSize">The step between two states, from the start of the window.</param>
    /// <returns>The state vectors of this item relative to <paramref name="observer"/>, in ICRF, without correction.</returns>
    public IEnumerable<StateVector> GetEphemeris(in Window searchWindow, ILocalizable observer, in TimeSpan stepSize)
    {
        return GetEphemeris(searchWindow, observer, Frame.ICRF, stepSize, Aberration.None);
    }

    /// <summary>
    /// Get ephemeris
    /// </summary>
    /// <remarks>
    /// The states every <paramref name="stepSize"/> from the start of the window, placed in its calendar
    /// (<c>StartDate + i · stepSize</c>), up to its end: the points of <see cref="Window.Sample"/>. Across a leap second the window's <see cref="Window.Length"/> counts
    /// one second more than its calendar: the end bounds the samples, so that none lies past it (#682; before 11.0.0 the
    /// last state of such a window could lie one second past its end).
    /// </remarks>
    /// <param name="searchWindow"></param>
    /// <param name="observer"></param>
    /// <param name="frame"></param>
    /// <param name="aberration">The aberration correction of the read; <see cref="Aberration.None"/>, geometric, by default (the default aberration of the readers, #1012).</param>
    /// <param name="stepSize">The step between two states, positive.</param>
    /// <returns></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stepSize"/> is zero or negative (R11 of #668: before
    /// 11.0.0 a zero step asked a list of int.MaxValue states and a negative one threw the list's exception).</exception>
    public IEnumerable<StateVector> GetEphemeris(in Window searchWindow, ILocalizable observer, Frame frame, in TimeSpan stepSize,
        Aberration aberration = Aberration.None)
    {
        RequirePositiveEphemerisStep(stepSize);
        var ephemeris = new List<StateVector>();
        foreach (var epoch in searchWindow.Sample(stepSize))
        {
            ephemeris.Add(GetEphemeris(epoch, observer, frame, aberration));
        }

        return ephemeris;
    }

    /// <summary>
    /// <paramref name="stepSize"/>, the step of a window read of <c>GetEphemeris</c>, when it is positive (R11 of #668).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The step is zero or negative.</exception>
    internal static TimeSpan RequirePositiveEphemerisStep(in TimeSpan stepSize)
    {
        if (stepSize <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(stepSize), stepSize,
                "The step of an ephemeris read must be positive.");
        }

        return stepSize;
    }

    /// <summary>
    /// GetEphemeris. For SPICE-backed observer/target pairs, uses SPICE directly.
    /// For non-SPICE observers (Spacecraft, Site), uses reference-body approach, where the nine aberration corrections are
    /// applied as CSPICE's <c>spkaps</c> applies them (<see cref="CorrectFromAberrationCB(IO.Astrodynamics.Body.ILocalizable, IO.Astrodynamics.TimeSystem.Time, IO.Astrodynamics.Body.ILocalizable, IO.Astrodynamics.Aberration, IO.Astrodynamics.OrbitalParameters.StateVector, IO.Astrodynamics.OrbitalParameters.StateVector, IO.Astrodynamics.Body.CelestialItem)"/>, #491), and the state is rotated
    /// to a non-inertial <paramref name="frame"/> at the epoch of its centre, as <c>spkezr_c</c> rotates it
    /// (<see cref="ApparentStateFromReferenceBody"/>; before 11.0.0 at <paramref name="epoch"/>, 620 m off for the Moon seen
    /// from DSS-13 in ITRF93 with LT and 1.48 km in MOON_ME, #593).
    /// </summary>
    public virtual StateVector GetEphemeris(in Time epoch, ILocalizable observer, Frame frame, Aberration aberration = Aberration.None)
    {
        // For SPICE-backed CelestialItem observers, use SPICE directly (handles aberration natively).
        // Sites are not CelestialItems and handle their own SPICE delegation in Site.GetEphemeris.
        if (observer is CelestialItem && observer.IsSpiceBacked)
        {
            return ItemProvider.GetEphemeris(epoch, this, observer, frame, aberration);
        }

        // Reference-body approach for non-SPICE observers
        return ApparentStateFromReferenceBody(this, epoch, observer, frame, aberration, GetReferenceBodyFor(observer));
    }

    /// <summary>
    /// Whether <see cref="GetEphemeris(in Time, ILocalizable, Frame, Aberration)"/> of this item from
    /// <paramref name="observer"/> is SPICE's read of one epoch, <c>spkezr_c</c> of the two identifiers, so that a read of
    /// many epochs through the native window proxy gives the same doubles (#956, the ephemeris cache of a propagation):
    /// the method is <see cref="CelestialItem"/>'s own, not an override (<see cref="Star"/>, <see cref="TrackedObject"/>,
    /// <see cref="Spacecraft.Spacecraft"/>, any subclass outside the library), the item is not a Lagrange point, the
    /// observer is a <see cref="CelestialItem"/> backed by SPICE, and the item reads through the
    /// <see cref="SpiceDataProvider"/> itself, a deferred static object only once it has read its data (the provider it
    /// keeps; before, the global provider of each read). The frame is left to the read
    /// (<see cref="SpiceApi.ManagedReadFrame"/>).
    /// </summary>
    internal bool ReadsEphemerisFromSpice(ILocalizable observer)
    {
        if (IsLagrangePoint || this is LagrangePoint || !GetEphemerisIsCelestialItems(GetType()))
            return false;

        if (observer is not CelestialItem { IsSpiceBacked: true })
            return false;

        var provider = _deferred == null ? _dataProvider : Volatile.Read(ref _resolved)?.Provider;
        return provider != null && provider.GetType() == typeof(SpiceDataProvider);
    }

    // Whether the GetEphemeris of one epoch of an item of the type is CelestialItem's own, once per type (#956)
    private static bool GetEphemerisIsCelestialItems(Type type) =>
        EphemerisReadDeclaredByCelestialItem.GetOrAdd(type, static t =>
            t.GetMethod(nameof(GetEphemeris), BindingFlags.Public | BindingFlags.Instance, null,
                new[] { typeof(Time).MakeByRefType(), typeof(ILocalizable), typeof(Frame), typeof(Aberration) }, null)
                ?.DeclaringType == typeof(CelestialItem));

    private static readonly ConcurrentDictionary<Type, bool> EphemerisReadDeclaredByCelestialItem = new();

    /// <summary>
    /// The state of <paramref name="target"/> relative to <paramref name="observer"/> in <paramref name="frame"/> at
    /// <paramref name="epoch"/>, on the reference-body path: both read relative to <paramref name="referenceBody"/> in ICRF
    /// (<see cref="ILocalizable.GetGeometricStateRelativeTo"/>), corrected as CSPICE corrects them
    /// (<see cref="CorrectFromAberrationCB(IO.Astrodynamics.Body.ILocalizable, IO.Astrodynamics.TimeSystem.Time, IO.Astrodynamics.Body.ILocalizable, IO.Astrodynamics.Aberration, IO.Astrodynamics.OrbitalParameters.StateVector, IO.Astrodynamics.OrbitalParameters.StateVector, IO.Astrodynamics.Body.CelestialItem)"/>, #491), and rotated to the frame as <c>spkezr_c</c> rotates them
    /// (<see cref="ToApparentFrame"/>, #593). The helper of every target whose geometric state relative to the reference
    /// body is known at any epoch: a body or a spacecraft seen by a site or a managed spacecraft, a site given by its
    /// coordinates seen by any observer (#489).
    /// </summary>
    internal static StateVector ApparentStateFromReferenceBody(ILocalizable target, in Time epoch, ILocalizable observer, Frame frame,
        Aberration aberration, CelestialItem referenceBody)
    {
        var targetCB = target.GetGeometricStateRelativeTo(epoch, referenceBody);
        var observerCB = observer.GetGeometricStateRelativeTo(epoch, referenceBody);
        var relative = new StateVector(
            targetCB.Position - observerCB.Position,
            targetCB.Velocity - observerCB.Velocity,
            observer, epoch, Frame.ICRF);

        if (aberration == Aberration.None)
        {
            return relative.ToFrame(frame).ToStateVector();
        }

        var corrected = CorrectFromAberrationCB(target, epoch, observer, aberration, relative, observerCB, referenceBody,
            out double lightTime, out double lightTimeRate);
        return ToApparentFrame(corrected, frame, target, observer, aberration, lightTime, lightTimeRate, observerCB, referenceBody);
    }

    /// <summary>
    /// A light-time corrected state, in ICRF at the epoch of the observation, in <paramref name="frame"/> as
    /// <c>spkezr_c</c> gives it (N0067, its header, "Non-inertial frames"; #593): an inertial frame, or a frame centred on
    /// the observer, at the epoch; any other at t ∓ lt_c, the epoch of its centre (<see cref="SpiceApi.NonInertialFrameCenter"/>),
    /// lt_c the light time from the observer to that centre by the method of <paramref name="aberration"/> (that of the
    /// target when the centre is the target; the stellar aberration does not enter it), − for reception, + for
    /// transmission; and the derivative of the rotation scaled by 1 ∓ dlt_c/dt, as CSPICE's <c>zzcorsxf</c> scales it. The
    /// rotation is read at the 100 ns of a <see cref="Time"/> and carried to the exact epoch by the frame's angular velocity.
    /// </summary>
    private static StateVector ToApparentFrame(StateVector corrected, Frame frame, ILocalizable target, ILocalizable observer,
        Aberration aberration, double lightTime, double lightTimeRate, StateVector observerCB, CelestialItem referenceBody)
    {
        if (frame == Frame.ICRF)
        {
            return corrected;
        }

        int? center = SpiceApi.NonInertialFrameCenter(frame);
        if (center == null || center == observer.NaifId)
        {
            return corrected.ToFrame(frame).ToStateVector();
        }

        double sign = LightTimeIterations(aberration).Sign;
        double centerLightTime = lightTime;
        double centerLightTimeRate = lightTimeRate;
        if (center != target.NaifId)
        {
            // The light time to the centre: the method of the correction, without its stellar aberration
            var centerRead = FrameCenterRead(frame, center.Value, referenceBody);
            var centerCB = centerRead(corrected.Epoch, 0.0);
            var centerRelative = new StateVector(centerCB.Position - observerCB.Position, centerCB.Velocity - observerCB.Velocity,
                observer, corrected.Epoch, Frame.ICRF);
            CorrectFromAberrationCB(centerRead, corrected.Epoch, observer, LightTimeOnly(aberration), centerRelative, observerCB,
                referenceBody, out centerLightTime, out centerLightTimeRate);
        }

        return RotatedAtTheCenterEpoch(corrected, frame, frame, observer, sign, centerLightTime, centerLightTimeRate);
    }

    /// <summary>
    /// A light-time corrected state, in ICRF at the epoch of the observation, rotated to <paramref name="orientationFrame"/>
    /// at t + <paramref name="sign"/>·lt_c, the epoch of the frame's centre, read at the 100 ns of a <see cref="Time"/> and
    /// carried to the exact epoch by the frame's angular velocity, the derivative of the rotation scaled by
    /// 1 + <paramref name="sign"/>·dlt_c, as CSPICE's <c>zzcorsxf</c> scales it (#593), labelled with
    /// <paramref name="label"/>.
    /// </summary>
    private static StateVector RotatedAtTheCenterEpoch(StateVector corrected, Frame orientationFrame, Frame label, ILocalizable observer, double sign,
        double centerLightTime, double centerLightTimeRate)
    {
        var epoch = corrected.Epoch;
        double shift = sign * centerLightTime;
        var centerEpoch = ApparentPositionReader.Shift(epoch, shift);
        double residual = (epoch.ToTdb().TimeSpanFromJ2000().TotalSeconds + shift) - centerEpoch.ToTdb().TimeSpanFromJ2000().TotalSeconds;
        // The frame of a propagated spacecraft centred on itself read within the light time outside its solution (#955, C9)
        var orientation = Frame.ICRF.ToFrameWithin(orientationFrame, centerEpoch, System.Math.Abs(shift));
        // The angular velocity of the frame relative to ICRF, in the frame, as OrbitalParameters.ToFrame forms it
        var angularVelocity = orientation.AngularVelocity.Rotate(orientation.Rotation);
        var position = corrected.Position.Rotate(orientation.Rotation);
        position -= angularVelocity.Cross(position) * residual;
        var velocity = corrected.Velocity.Rotate(orientation.Rotation) - angularVelocity.Cross(position) * (1.0 + sign * centerLightTimeRate);
        return new StateVector(position, velocity, observer, epoch, label);
    }

    /// <summary>
    /// A state that CSPICE read in J2000 with a light-time correction (<paramref name="corrected"/>, relative to
    /// <paramref name="observer"/>, labelled ICRF at the epoch of the observation), in a frame that only the library holds
    /// (<see cref="SpiceApi.ManagedReadFrame"/>: TEME, CIRS, TIRS, an <see cref="Frames.ItrsFrame"/>, the frame of a site built from coordinates or of a
    /// managed spacecraft with an attitude) as <c>spkezr_c</c> rotates a non-inertial frame (#739): at t ∓ lt_c,
    /// lt_c the light time from the observer to the frame's centre (<see cref="SpiceApi.NonInertialFrameCenter"/>) by the
    /// light-time method of <paramref name="aberration"/>, the derivative of the rotation scaled by 1 ∓ dlt_c/dt, the rule
    /// of the reference-body path (<see cref="ToApparentFrame"/>, #593). The centre's light time is that of <c>spkltc</c>,
    /// both read from the solar system barycenter as CSPICE reads them: the observer from SPICE by its identifier, the
    /// centre as the object of the frame when it is the frame's site or spacecraft, from SPICE by its identifier
    /// otherwise (the Earth of TEME, CIRS, TIRS and the ITRS). Null for <see cref="Aberration.None"/>, a frame without a centre and a
    /// frame centred on the observer, which the caller rotates at the epoch.
    /// </summary>
    /// <remarks>Called under the lock of the SPICE calls, which is re-entrant; it reads no static class whose type
    /// initializer reads SPICE (the static objects read their data at their first use, #668).</remarks>
    /// <param name="corrected">The state of the target relative to <paramref name="observer"/>, in ICRF.</param>
    /// <param name="managed">The frame that gives the orientation (<see cref="SpiceApi.ManagedReadFrame"/>).</param>
    /// <param name="frame">The frame the caller gave, the label of the state.</param>
    /// <param name="observer">The observer, read by SPICE by its identifier.</param>
    /// <param name="aberration">The correction of the read.</param>
    internal static StateVector ToManagedFrameAtTheCenterEpoch(StateVector corrected, Frame managed, Frame frame, ILocalizable observer,
        Aberration aberration)
    {
        if (CenterEpochCenter(frame, observer, aberration) is not { } center)
        {
            return null;
        }

        var epoch = corrected.Epoch;
        var ssb = Barycenters.SolarSystemBarycenter;
        var observerSsb = SpiceApi.Instance.ReadEphemerisRaw(epoch, ssb, observer.NaifId, Frame.ICRF, Aberration.None);
        var centerRead = CenterEpochRead(frame, center, ssb);
        return AtTheCenterEpoch(corrected, managed, frame, observer, aberration, observerSsb, centerRead(epoch, 0.0), centerRead);
    }

    /// <summary>
    /// The centre of <paramref name="frame"/> whose epoch a read with <paramref name="aberration"/> from
    /// <paramref name="observer"/> rotates at (<see cref="ToManagedFrameAtTheCenterEpoch"/>), or null where the read is
    /// rotated at its epoch: <see cref="Aberration.None"/>, a frame without a centre, a frame centred on the observer.
    /// </summary>
    internal static int? CenterEpochCenter(Frame frame, ILocalizable observer, Aberration aberration)
    {
        if (aberration == Aberration.None)
        {
            return null;
        }

        int? center = SpiceApi.NonInertialFrameCenter(frame);
        return center == null || center == observer.NaifId ? null : center;
    }

    /// <summary>
    /// The object that gives the centre of <paramref name="frame"/>, <paramref name="center"/>, at the epoch of a read
    /// (<see cref="ToManagedFrameAtTheCenterEpoch"/>): the frame's site or spacecraft when it is that centre, null for a centre
    /// SPICE reads by its identifier (the Earth of TEME, CIRS, TIRS and the ITRS).
    /// </summary>
    internal static ILocalizable CenterEpochObject(Frame frame, int center) => frame switch
    {
        SiteFrame { Site: var site } when site.NaifId == center => site,
        Spacecraft.SpacecraftFrame { Spacecraft: var spacecraft } when spacecraft.NaifId == center => spacecraft,
        _ => null
    };

    // The read of the centre of a frame from the solar system barycenter at a corrected epoch, given the shift that reached it
    private static Func<Time, double, StateVector> CenterEpochRead(Frame frame, int centerId, CelestialItem ssb)
    {
        var centerObject = CenterEpochObject(frame, centerId);
        return centerObject != null
            ? (t, shift) => ApparentPositionReader.StateAtCorrectedEpoch(centerObject, t, ssb, shift)
            : (t, _) => SpiceApi.Instance.ReadEphemerisRaw(t, ssb, centerId, Frame.ICRF, Aberration.None);
    }

    /// <summary>
    /// <see cref="ToManagedFrameAtTheCenterEpoch"/> of the observer and the centre already read from the solar system
    /// barycenter at the epoch of the read, <paramref name="observerSsb"/> and <paramref name="centerSsb"/>, the centre read
    /// at its corrected epochs by <paramref name="centerRead"/>: the same arithmetic, so that a window read gives them from
    /// its batched reads (#971).
    /// </summary>
    internal static StateVector AtTheCenterEpoch(StateVector corrected, Frame managed, Frame frame, ILocalizable observer,
        Aberration aberration, StateVector observerSsb, StateVector centerSsb, Func<Time, double, StateVector> centerRead)
    {
        var epoch = corrected.Epoch;
        var ssb = Barycenters.SolarSystemBarycenter;
        var centerRelative = new StateVector(centerSsb.Position - observerSsb.Position, centerSsb.Velocity - observerSsb.Velocity, observer, epoch,
            Frame.ICRF);
        CorrectFromAberrationCB(centerRead, epoch, observer, LightTimeOnly(aberration), centerRelative, observerSsb, ssb, out double centerLightTime,
            out double centerLightTimeRate);
        return RotatedAtTheCenterEpoch(corrected, managed, frame, observer, LightTimeIterations(aberration).Sign, centerLightTime, centerLightTimeRate);
    }

    /// <summary>
    /// The first epoch at which <see cref="AtTheCenterEpoch"/> reads the centre after the epoch of the read: t ∓ lt₀, lt₀
    /// the geometric light time |centre − observer| / c, as the iteration of <c>spkltc</c> forms it, so that a window read
    /// reads the centre there in one batch (#971).
    /// </summary>
    internal static Time FirstCenterEpoch(in Time epoch, in Vector3 observerSsbPosition, in Vector3 centerSsbPosition, Aberration aberration)
    {
        double lightTime = (centerSsbPosition - observerSsbPosition).Magnitude() / Constants.SpeedOfLight;
        return ApparentPositionReader.Shift(epoch, LightTimeIterations(aberration).Sign * lightTime);
    }

    /// <summary>
    /// The position of <paramref name="target"/> as a point of known state sees it, <paramref name="observerState"/>
    /// (relative to its <see cref="OrbitalParameters.OrbitalParameters.Observer"/>, in an inertial frame), in that frame:
    /// the target at t ∓ lt from the point at t, lt the light time of <c>spkltc</c>, and for "+S" the stellar aberration
    /// of <c>stelab</c> (<c>stlabx</c> for transmission) from the point's velocity relative to the solar system
    /// barycenter, as CSPICE's <c>spkcvo_c</c> corrects it (#549); a <see cref="Star"/> without light time, its "+S"
    /// corrections the stellar aberration alone, as <see cref="Star.GetEphemeris"/> reads it (review of #549: the star was
    /// read at t − lt, decades to millennia, its proper motion moved over that time, 9.2″ for 0.1″/yr at 20 pc, and
    /// beyond the range of a <see cref="Time"/> at 2000 pc). The position only: its velocity would need the point's
    /// acceleration. Read relative to the observer of the state when it is a <see cref="CelestialItem"/> (the target
    /// itself included), else relative to that observer's reference body (<see cref="GetReferenceBodyFor"/>).
    /// </summary>
    /// <param name="target">The target.</param>
    /// <param name="observerState">The state of the observing point.</param>
    /// <param name="aberration">The correction.</param>
    internal static Vector3 ApparentPositionFromState(ILocalizable target, StateVector observerState, Aberration aberration)
    {
        var epoch = observerState.Epoch;
        var icrf = observerState.Frame == Frame.ICRF ? observerState : observerState.ToFrame(Frame.ICRF).ToStateVector();
        CelestialItem referenceBody;
        StateVector observerCB;
        if (observerState.Observer is CelestialItem center)
        {
            referenceBody = center;
            observerCB = icrf;
        }
        else
        {
            referenceBody = GetReferenceBodyFor(observerState.Observer);
            var origin = observerState.Observer.GetGeometricStateRelativeTo(epoch, referenceBody);
            observerCB = new StateVector(origin.Position + icrf.Position, origin.Velocity + icrf.Velocity, referenceBody, epoch, Frame.ICRF);
        }

        var targetCB = target.GetGeometricStateRelativeTo(epoch, referenceBody);
        var relative = new StateVector(targetCB.Position - observerCB.Position, targetCB.Velocity - observerCB.Velocity,
            observerState.Observer, epoch, Frame.ICRF);
        // A star's catalog position is the direction of the light at the barycenter: no light time, as Star.GetEphemeris
        var lightTime = target is Star ? Aberration.None : LightTimeOnly(aberration);
        var position = CorrectFromAberrationCB(target, epoch, observerState.Observer, lightTime, relative, observerCB,
            referenceBody).Position;
        if (aberration is Aberration.LtS or Aberration.CnS or Aberration.XltS or Aberration.XcnS)
        {
            var observerSsbVelocity = referenceBody.NaifId == 0
                ? observerCB.Velocity
                : observerCB.Velocity + referenceBody.GetGeometricStateFromICRF(epoch).ToStateVector().Velocity;
            bool transmission = LightTimeIterations(aberration).Sign > 0.0;
            position = ApparentPositionReader.StellarAberration(position, transmission ? observerSsbVelocity.Inverse() : observerSsbVelocity);
        }

        return observerState.Frame == Frame.ICRF ? position : position.Rotate(Frame.ICRF.ToFrame(observerState.Frame, epoch).Rotation);
    }

    /// <summary>
    /// The geometric state of the centre of <paramref name="frame"/>, <paramref name="centerId"/>, relative to
    /// <paramref name="referenceBody"/> in ICRF at any epoch, as the reference-body path reads it: the reference body
    /// itself; the site of a <see cref="SiteFrame"/> or the spacecraft of a <see cref="Spacecraft.SpacecraftFrame"/> whose
    /// object is that centre, a site built from coordinates and a managed spacecraft included (review of #593: before, their
    /// identifiers reached <see cref="SpiceApi.CreateKernelSite"/> and <see cref="Create"/>, which threw); a site of the
    /// kernels of a body SPICE names (<see cref="SpiceApi.IsSiteOfNamedBody"/>; an identifier of that form whose body SPICE
    /// does not name, NOTO or NEW NORCIA, read from SPICE by its identifier, #750); the barycenter, Lagrange point or body of
    /// <see cref="Create"/> for a
    /// positive identifier; any other object, a spacecraft whose frame is given by name, read from SPICE by its identifier,
    /// which throws <see cref="InvalidOperationException"/> where SPICE has no state of it, as <c>spkezr_c</c> does.
    /// </summary>
    private static Func<Time, double, StateVector> FrameCenterRead(Frame frame, int centerId, CelestialItem referenceBody)
    {
        ILocalizable center = centerId == referenceBody.NaifId
            ? referenceBody
            : frame switch
            {
                SiteFrame { Site: var site } when site.NaifId == centerId => site,
                Spacecraft.SpacecraftFrame { Spacecraft: var spacecraft } when spacecraft.NaifId == centerId => spacecraft,
                _ when SpiceApi.IsSiteOfNamedBody(centerId) => SpiceApi.Instance.CreateKernelSite(centerId),
                // An identifier of the form of a site whose body SPICE does not name, NOTO or NEW NORCIA: read from SPICE
                // by its identifier below (#750: before, the site of a body 398, which threw)
                _ when SpiceApi.IsSiteId(centerId) => null,
                _ when centerId > 0 => Create(centerId),
                _ => null
            };
        if (center != null)
        {
            return (t, shift) => ApparentPositionReader.StateAtCorrectedEpoch(center, t, referenceBody, shift);
        }

        return (t, _) =>
        {
            var fromSsb = SpiceApi.Instance.ReadEphemeris(t, Barycenters.SolarSystemBarycenter.NaifId, centerId, Frame.ICRF, Aberration.None);
            if (referenceBody.NaifId == Barycenters.SolarSystemBarycenter.NaifId)
            {
                return new StateVector(fromSsb.Position, fromSsb.Velocity, referenceBody, t, Frame.ICRF);
            }

            var reference = referenceBody.GetGeometricStateFromICRF(t).ToStateVector();
            return new StateVector(fromSsb.Position - reference.Position, fromSsb.Velocity - reference.Velocity, referenceBody, t, Frame.ICRF);
        };
    }

    /// <summary>The light-time part of a correction: LT, CN, XLT or XCN for their "+S" forms.</summary>
    private static Aberration LightTimeOnly(Aberration aberration) => aberration switch
    {
        Aberration.LtS => Aberration.LT,
        Aberration.CnS => Aberration.CN,
        Aberration.XltS => Aberration.XLT,
        Aberration.XcnS => Aberration.XCN,
        _ => aberration
    };

    /// <summary>The iterations of <c>spkltc</c> for a correction and the sign of its shift of the epoch (− reception, +
    /// transmission); none for <see cref="Aberration.None"/>.</summary>
    private static (int Iterations, double Sign) LightTimeIterations(Aberration aberration) => aberration switch
    {
        Aberration.None => (0, 0.0),
        Aberration.LT or Aberration.LtS => (1, -1.0),
        Aberration.CN or Aberration.CnS => (ConvergedLightTimeIterations, -1.0),
        Aberration.XLT or Aberration.XltS => (1, 1.0),
        Aberration.XCN or Aberration.XcnS => (ConvergedLightTimeIterations, 1.0),
        _ => throw new ArgumentOutOfRangeException(nameof(aberration))
    };

    /// <summary>
    /// Computes the geometric state of this object relative to a reference body in ICRF.
    /// Base implementation uses SPICE directly. Subclasses override for efficiency.
    /// </summary>
    public virtual StateVector GetGeometricStateRelativeTo(in Time epoch, CelestialItem referenceBody)
    {
        if (NaifId == referenceBody.NaifId)
            return new StateVector(Vector3.Zero, Vector3.Zero, referenceBody, epoch, Frame.ICRF);
        return ItemProvider.GetEphemeris(epoch, this, referenceBody, Frame.ICRF, Aberration.None);
    }

    /// <summary>
    /// Determines the best reference body for computing ephemeris relative to an observer.
    /// </summary>
    internal static CelestialItem GetReferenceBodyFor(ILocalizable observer)
    {
        return observer switch
        {
            // A kernel-backed spacecraft is read from the SSB, as CSPICE reads it, whatever the centre of its initial
            // orbital parameters (the Earth by default since #620)
            Spacecraft.Spacecraft { IsSpiceBacked: true } => Barycenters.SolarSystemBarycenter,
            Spacecraft.Spacecraft sc => sc.InitialOrbitalParameters?.Observer as CelestialItem
                                        ?? Barycenters.SolarSystemBarycenter,
            Surface.Site site => site.CelestialBody,
            // A catalogue object, the observer of its initial orbit, as a spacecraft without a trajectory (R19 of #668)
            TrackedObject tracked => tracked.ReferenceBody,
            _ => Barycenters.SolarSystemBarycenter
        };
    }

    // SPKLTC's iterations for the converged Newtonian light time and its convergence threshold relative to the epoch; the
    // half-step of SPKACS's central difference of the observer's velocity (TDELTA, 1 s)
    private const int ConvergedLightTimeIterations = 5;
    private const double LightTimeConvergence = 1e-17;
    private const long AccelerationHalfStepTicks = TimeSpan.TicksPerSecond;

    /// <summary>
    /// The state of <paramref name="target"/> relative to <paramref name="observer"/> corrected as CSPICE corrects it
    /// (<c>spkaps</c>, N0067, read from its source; #491), on the reference-body path: the states are read relative to
    /// <paramref name="referenceBody"/>, plus that body's motion during the light time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Light time, as <c>spkltc</c>: from the geometric distance, one iteration for LT and XLT, up to five until the light
    /// time changes by less than 1e-17 of the epoch for CN and XCN; the target is read at t − lt (t + lt for the
    /// transmission cases), its position carried by its velocity from the 100 ns of a <see cref="Time"/> to the exact
    /// epoch. The velocity carries the rate of the light time: (1 ∓ dlt/dt)·v_target − v_observer, both from the solar
    /// system barycenter, with dlt/dt = û·(v_target − v_observer) / (c ± û·v_target).
    /// </para>
    /// <para>
    /// Stellar aberration of the four "+S" corrections, as <c>stelab</c> (<c>stlabx</c> for transmission) and
    /// <c>zzstelab</c>: the light-time corrected position rotated by asin(|û × v/c|) about û × v, v the observer's velocity
    /// from the solar system barycenter (−v for transmission), and the rate of that correction on the velocity, from the
    /// light-time corrected velocity and the observer's acceleration, the central difference of its velocity over ±1 s
    /// (<c>spkacs</c>).
    /// </para>
    /// <para>
    /// The state is in ICRF at the epoch; the caller rotates it to the output frame at the epoch of the frame's centre
    /// (<see cref="ApparentStateFromReferenceBody"/>, #593).
    /// </para>
    /// </remarks>
    /// <param name="target">The target.</param>
    /// <param name="epoch">The epoch of the observation.</param>
    /// <param name="observer">The observer.</param>
    /// <param name="aberration">The correction; <see cref="Aberration.None"/> returns <paramref name="relativeState"/>.</param>
    /// <param name="relativeState">The geometric state of the target relative to the observer at the epoch, in ICRF.</param>
    /// <param name="observerCB">The geometric state of the observer relative to the reference body at the epoch, in ICRF.</param>
    /// <param name="referenceBody">The reference body.</param>
    internal static StateVector CorrectFromAberrationCB(
        ILocalizable target, Time epoch, ILocalizable observer, Aberration aberration,
        StateVector relativeState, StateVector observerCB, CelestialItem referenceBody) =>
        CorrectFromAberrationCB(target, epoch, observer, aberration, relativeState, observerCB, referenceBody, out _, out _);

    /// <summary>
    /// <see cref="CorrectFromAberrationCB(ILocalizable, Time, ILocalizable, Aberration, StateVector, StateVector, CelestialItem)"/>,
    /// with the light time of the correction and its rate dlt/dt (<c>spkltc</c>'s <c>lt</c> and <c>dlt</c>; 0 for
    /// <see cref="Aberration.None"/>), which set the epoch of a non-inertial output frame centred on the target (#593).
    /// </summary>
    internal static StateVector CorrectFromAberrationCB(
        ILocalizable target, Time epoch, ILocalizable observer, Aberration aberration,
        StateVector relativeState, StateVector observerCB, CelestialItem referenceBody, out double lightTimeOut, out double lightTimeRateOut) =>
        CorrectFromAberrationCB((t, shift) => ApparentPositionReader.StateAtCorrectedEpoch(target, t, referenceBody, shift), epoch, observer, aberration, relativeState, observerCB,
            referenceBody, out lightTimeOut, out lightTimeRateOut);

    /// <summary>
    /// <see cref="CorrectFromAberrationCB(ILocalizable, Time, ILocalizable, Aberration, StateVector, StateVector, CelestialItem, out double, out double)"/>
    /// with the target given by its geometric state relative to <paramref name="referenceBody"/> in ICRF at any epoch,
    /// <paramref name="targetRelativeToReference"/> (given the corrected epoch and the light-time shift that reached it, #527): the centre of a frame that no object of the library holds is read by
    /// its NAIF identifier (<see cref="FrameCenterRead"/>).
    /// </summary>
    private static StateVector CorrectFromAberrationCB(
        Func<Time, double, StateVector> targetRelativeToReference, Time epoch, ILocalizable observer, Aberration aberration,
        StateVector relativeState, StateVector observerCB, CelestialItem referenceBody, out double lightTimeOut, out double lightTimeRateOut)
    {
        (int iterations, double sign) = LightTimeIterations(aberration);
        lightTimeOut = 0.0;
        lightTimeRateOut = 0.0;
        if (iterations == 0)
        {
            return relativeState;
        }

        bool inertialReference = referenceBody.NaifId == 0;
        var referenceAtEpoch = inertialReference ? null : referenceBody.GetGeometricStateFromICRF(epoch).ToStateVector();
        // The epochs as CSPICE sees them, TDB seconds in double: the corrected epoch is et ∓ lt in double, as spkltc forms
        // it, and a state read at the 100 ns of a Time is carried there by its velocity (the double of a 2024 epoch
        // resolves 1.2e-7 s, 3.6 mm at the 30 km/s of the Earth)
        double epochSeconds = epoch.ToTdb().TimeSpanFromJ2000().TotalSeconds;

        var position = relativeState.Position;
        double lightTime = position.Magnitude() / Constants.SpeedOfLight;
        Vector3 targetVelocity = Vector3.Zero; // the target's velocity relative to the reference body at the corrected epoch
        Vector3 referenceVelocityChange = Vector3.Zero; // the reference body's velocity there minus at the epoch
        for (int i = 0; i < iterations; i++)
        {
            double shift = sign * lightTime;
            var corrected = ApparentPositionReader.Shift(epoch, shift);
            double residual = (epochSeconds + shift) - corrected.ToTdb().TimeSpanFromJ2000().TotalSeconds;
            // A propagated spacecraft is read up to the light time outside its trajectory (#527; its dynamics stepped beyond the solution, #955)
            var targetState = targetRelativeToReference(corrected, shift);
            targetVelocity = targetState.Velocity;
            position = targetState.Position + targetState.Velocity * residual - observerCB.Position;
            if (!inertialReference)
            {
                var reference = referenceBody.GetGeometricStateFromICRF(corrected).ToStateVector();
                position += reference.Position + reference.Velocity * residual - referenceAtEpoch.Position;
                referenceVelocityChange = reference.Velocity - referenceAtEpoch.Velocity;
            }

            double previous = lightTime;
            lightTime = position.Magnitude() / Constants.SpeedOfLight;
            if (System.Math.Abs(lightTime - previous) <= LightTimeConvergence * System.Math.Max(1.0, System.Math.Abs(epochSeconds + shift)))
            {
                break;
            }
        }

        // The velocities from the solar system barycenter: the target's at the corrected epoch, the observer's at the epoch;
        // their difference is formed relative to the reference body first, to keep its digits
        var referenceVelocity = inertialReference ? Vector3.Zero : referenceAtEpoch.Velocity;
        var targetSsbVelocity = targetVelocity + referenceVelocityChange + referenceVelocity;
        var observerSsbVelocity = observerCB.Velocity + referenceVelocity;
        var geometricVelocity = targetVelocity + referenceVelocityChange - observerCB.Velocity;

        // spkltc: the rate of the light time, and the velocity it scales
        double distance = position.Magnitude();
        double lightTimeRate = 0.0;
        if (distance > 0.0)
        {
            var direction = position / distance;
            lightTimeRate = direction.Dot(geometricVelocity) / (Constants.SpeedOfLight - sign * direction.Dot(targetSsbVelocity));
        }

        var velocity = geometricVelocity + targetSsbVelocity * (sign * lightTimeRate);
        lightTimeOut = lightTime;
        lightTimeRateOut = lightTimeRate;

        if (aberration is Aberration.LtS or Aberration.CnS or Aberration.XltS or Aberration.XcnS)
        {
            (position, velocity) = ApplyStellarAberration(position, velocity, observerSsbVelocity, observer, epoch, referenceBody, sign > 0.0);
        }

        return new StateVector(position, velocity, observer, epoch, Frame.ICRF);
    }

    /// <summary>
    /// The stellar aberration of the "+S" corrections, as <c>stelab</c> (<c>stlabx</c> for transmission) and
    /// <c>zzstelab</c>: <paramref name="position"/> rotated by asin(|û × v/c|) about û × v, v the observer's velocity from
    /// the solar system barycenter (−v for transmission), and the rate of that correction added to
    /// <paramref name="velocity"/>, from the observer's acceleration, the central difference of its velocity over ±1 s
    /// (<c>spkacs</c>).
    /// </summary>
    internal static (Vector3 Position, Vector3 Velocity) ApplyStellarAberration(in Vector3 position, in Vector3 velocity,
        in Vector3 observerSsbVelocity, ILocalizable observer, in Time epoch, CelestialItem referenceBody, bool transmission)
    {
        // The observer's acceleration from the solar system barycenter, spkacs's central difference over ±1 s
        var acceleration = (ObserverSsbVelocity(observer, epoch.AddTicks(AccelerationHalfStepTicks), referenceBody)
                            - ObserverSsbVelocity(observer, epoch.AddTicks(-AccelerationHalfStepTicks), referenceBody)) * 0.5;
        var observerVelocity = transmission ? observerSsbVelocity.Inverse() : observerSsbVelocity;
        var observerAcceleration = transmission ? acceleration.Inverse() : acceleration;
        var aberrated = ApparentPositionReader.StellarAberration(position, observerVelocity);
        return (aberrated, velocity + StellarAberrationRate(position, velocity, observerVelocity, observerAcceleration));
    }

    /// <summary>The velocity of an observer from the solar system barycenter, in ICRF, through its reference body.</summary>
    private static Vector3 ObserverSsbVelocity(ILocalizable observer, in Time epoch, CelestialItem referenceBody)
    {
        var velocity = observer.GetGeometricStateRelativeTo(epoch, referenceBody).Velocity;
        return referenceBody.NaifId == 0 ? velocity : velocity + referenceBody.GetGeometricStateFromICRF(epoch).ToStateVector().Velocity;
    }

    /// <summary>
    /// The time derivative of the stellar aberration correction of <c>stelab</c>, as <c>zzstelab</c> gives it. The rotation
    /// of p = r·û by asin(s) about û × w, w = v/c and s = |û × w|, is r·[(√(1 − s²) − û·w)·û + w], so the correction is
    /// C = r·[(√(1 − s²) − 1 − û·w)·û + w], smooth where s = 0, and its derivative follows from ṙ = û·ṗ,
    /// dû/dt = (ṗ − ṙ·û)/r and dw/dt = a/c.
    /// </summary>
    /// <param name="position">The light-time corrected position p.</param>
    /// <param name="velocity">Its light-time corrected rate ṗ.</param>
    /// <param name="observerVelocity">The observer's velocity from the solar system barycenter (its opposite for
    /// transmission).</param>
    /// <param name="observerAcceleration">Its acceleration (its opposite for transmission).</param>
    internal static Vector3 StellarAberrationRate(in Vector3 position, in Vector3 velocity, in Vector3 observerVelocity, in Vector3 observerAcceleration)
    {
        double r = position.Magnitude();
        if (r == 0.0)
        {
            return Vector3.Zero;
        }

        var u = position / r;
        var w = observerVelocity / Constants.SpeedOfLight;
        var wDot = observerAcceleration / Constants.SpeedOfLight;
        double rDot = u.Dot(velocity);
        var uDot = (velocity - u * rDot) / r;
        double uw = u.Dot(w);
        double uwDot = uDot.Dot(w) + u.Dot(wDot);
        double s2 = w.Dot(w) - uw * uw;
        double s2Dot = 2.0 * (w.Dot(wDot) - uw * uwDot);
        double k = System.Math.Sqrt(1.0 - s2);
        double kDot = -s2Dot / (2.0 * k);
        double a = k - 1.0 - uw;
        return (u * a + w) * rDot + (u * (kDot - uwDot) + uDot * a + wDot) * r;
    }

    /// <summary>
    /// Get geometric state from SSB in ICRF. Direct SPICE call, no caching.
    /// </summary>
    /// <param name="date"></param>
    /// <returns></returns>
    internal virtual OrbitalParameters.OrbitalParameters GetGeometricStateFromICRF(in Time date)
    {
        return ItemProvider.GetEphemeris(date, this, Barycenters.SolarSystemBarycenter, Frame.ICRF, Aberration.None);
    }

    /// <summary>
    /// Return the angular size of a celestialItem relative to the distance
    /// </summary>
    /// <param name="distance"></param>
    /// <returns></returns>
    public double AngularSize(double distance)
    {
        return (this is CelestialBody body)
            ? 2.0 * System.Math.Asin((body.EquatorialRadius * 2.0) / (distance * 2.0))
            : 0.0;
    }

    /// <summary>
    /// Compute the angular separation between two localizable objects
    /// </summary>
    /// <param name="epoch"></param>
    /// <param name="target1"></param>
    /// <param name="target2"></param>
    /// <param name="aberration">The aberration correction of the read; <see cref="Aberration.None"/>, geometric, by default (the default aberration of the readers, #1012).</param>
    /// <returns></returns>
    public double AngularSeparation(in Time epoch, ILocalizable target1, ILocalizable target2, Aberration aberration = Aberration.None)
    {
        var target1Position = target1.GetEphemeris(epoch, this, Frame.ICRF, aberration).Position;
        var target2Position = target2.GetEphemeris(epoch, this, Frame.ICRF, aberration).Position;
        return target1Position.Angle(target2Position);
    }

    /// <summary>
    /// Compute the angular separation between two localizable objects
    /// </summary>
    /// <param name="epoch"></param>
    /// <param name="target1"></param>
    /// <param name="fromPosition"></param>
    /// <param name="aberration">The aberration correction of the read; <see cref="Aberration.None"/>, geometric, by default (the default aberration of the readers, #1012).</param>
    /// <returns></returns>
    public double AngularSeparation(in Time epoch, ILocalizable target1, OrbitalParameters.OrbitalParameters fromPosition, Aberration aberration = Aberration.None)
    {
        var target1Position = target1.GetEphemeris(epoch, fromPosition.Observer, fromPosition.Frame, aberration).Position -
                              fromPosition.ToStateVector().Position;
        var target2Position = this.GetEphemeris(epoch, fromPosition.Observer, fromPosition.Frame, aberration).Position -
                              fromPosition.ToStateVector().Position;
        return target1Position.NormalizeOrZero().Angle(target2Position.NormalizeOrZero());
    }


    /// <summary>
    /// Get all centers of motion from Solar system barycenter to the celestialItem
    /// </summary>
    /// <returns></returns>
    public IEnumerable<ILocalizable> GetCentersOfMotion()
    {
        List<ILocalizable> celestialBodies = new List<ILocalizable>();

        if (InitialOrbitalParameters?.Observer == null) return celestialBodies;
        celestialBodies.Add(InitialOrbitalParameters.Observer);
        celestialBodies.AddRange(InitialOrbitalParameters.Observer.GetCentersOfMotion());

        return celestialBodies;
    }

    /// <summary>
    /// The planetocentric coordinates of this item seen from <paramref name="target"/> in the body-fixed frame of the
    /// target: the longitude and latitude of the sub-observer point (the point of the target's surface below this item
    /// along the line to its centre) and the distance to that centre, CSPICE <c>reclat_c</c> of the position this item
    /// reads from the target (<see cref="Planetocentric"/>, #777: (0, 0, 0) at the centre, the longitude 0 on the polar
    /// axis).
    /// </summary>
    /// <param name="target">The body below the observer, whose frame the coordinates take.</param>
    /// <param name="epoch">The epoch of the read.</param>
    /// <param name="aberration">The aberration correction of the read.</param>
    /// <returns>The longitude and planetocentric latitude (rad) and the distance to the target's centre (m).</returns>
    /// <remarks>
    /// <para>
    /// The coordinates of the observer, those of SPICE's <c>INTERCEPT/ELLIPSOID</c> point; for the geodetic point a map
    /// draws, <c>NEAR POINT/ELLIPSOID</c>, and the point itself, use the extension
    /// <see cref="SurfacePoints.SubObserverPoint(ILocalizable, CelestialBody, in Time, SubPointMethod, Aberration, Coordinates.ReferenceEllipsoid)"/>
    /// (#996). With a correction the read is this item seen from the target, at the light time from its centre, not
    /// <c>subpnt_c</c>'s target at the light time of the surface point: 0.18 to 1.3 km apart on the ground
    /// (<c>tools/subpoint_reference</c>); without correction the same point.
    /// </para>
    /// <para>Before #777 the latitude was asin(z / r): up to 1.8e-8 rad off within about 1.8e-8 rad of the polar
    /// axis, NaN at the centre, and the longitude ±π on the axis with a negative-zero x.</para>
    /// </remarks>
    public Planetocentric SubObserverPoint(CelestialBody target, in Time epoch, Aberration aberration)
    {
        var position = GetEphemeris(epoch, target, target.Frame, aberration).Position;

        return Planetocentric.FromBodyFixed(position);
    }

    /// <summary>
    /// The planetocentric coordinates of a position given in a body-fixed frame, CSPICE <c>reclat_c</c>'s
    /// (<see cref="Planetocentric"/>, #777: (0, 0, 0) at the origin, the longitude 0 on the polar axis). The epoch and the
    /// correction are not read.
    /// </summary>
    /// <param name="position">The position in the body-fixed frame, m.</param>
    /// <param name="epoch">Not read.</param>
    /// <param name="aberration">Not read.</param>
    /// <returns>The longitude and planetocentric latitude (rad) and the radius (m) of the position.</returns>
    /// <remarks>Before #777 the latitude was asin(z / r): up to 1.8e-8 rad off within about 1.8e-8 rad of the polar
    /// axis, NaN at the origin, and the longitude ±π on the axis with a negative-zero x.</remarks>
    public Planetocentric SubObserverPoint(in Vector3 position, in Time epoch, Aberration aberration)
    {
        return Planetocentric.FromBodyFixed(position);
    }

    /// <summary>
    /// Know if the celestialItem is occulted by another celestialItem, as seen from a position.
    /// </summary>
    /// <remarks>
    /// The geometry of the occultation searches (<see cref="WindowSearches.FindOccultationWindows"/>):
    /// a <see cref="CelestialBody"/> is the ellipsoid of its radii oriented by its own frame, any other item a point. The
    /// positions are those of the bodies relative to the observer of <paramref name="from"/>, with the aberration
    /// correction, minus the position of <paramref name="from"/>; each frame is read at the epoch minus the light time
    /// from the position when the correction has one; an ellipsoid against a point is read at the light time, from the
    /// position, of the point where the ray of the point meets it, the stellar aberration of the "+S" corrections
    /// ignored for both, as the search reads them (#828); the light time of the point is taken from the observer of
    /// <paramref name="from"/>, so the state changes at the contacts of the search for a position at that observer only
    /// (26 to 43 ms from them for DSS-13 given as a state about the Earth). Before #277 the bodies were spheres of their
    /// equatorial radius, in front of each other by the distance of their centers.
    /// </remarks>
    /// <param name="by">The occulting item.</param>
    /// <param name="from">The position of the observer.</param>
    /// <param name="aberration">The aberration correction.</param>
    /// <returns>The type of occultation of this item by <paramref name="by"/>; <see cref="OccultationType.None"/> when
    /// their discs do not overlap or this item is in front, or when both are points.</returns>
    /// <exception cref="InvalidOperationException">The position is inside one of the bodies.</exception>
    public OccultationType? IsOcculted(CelestialItem by, OrbitalParameters.OrbitalParameters from, Aberration aberration = Aberration.LT)
    {
        ArgumentNullException.ThrowIfNull(by);
        ArgumentNullException.ThrowIfNull(from);
        var backModel = new OccultationBodyModel(this, OccultationShape(this), null);
        var frontModel = new OccultationBodyModel(by, OccultationShape(by), null);
        if (backModel.IsPoint && frontModel.IsPoint)
        {
            return OccultationType.None;
        }

        var observer = from.ToStateVector().ToFrame(Frame.ICRF).ToStateVector().Position;
        var back = OccultationBodyAt(backModel, from, observer, aberration);
        var front = OccultationBodyAt(frontModel, from, observer, aberration);
        var reader = new ApparentPositionReader(from.Observer, aberration, false, true);
        if (reader.CorrectsLightTime && back.IsPoint != front.IsPoint)
        {
            // The ellipsoid at the light time of the point where the ray of the point meets it, as the search (#828); both
            // bodies read by the same reader, which ignores the stellar aberration of the "+S" corrections as the search
            // does, so the ray and the ellipsoid, from the light time of its center on, share one convention
            var epoch = from.Epoch;
            var observerState = reader.Observer(epoch);
            StateVector reference = null;
            back = ReadBody(backModel);
            front = ReadBody(frontModel);

            OccultationBody ReadBody(OccultationBodyModel model)
            {
                var position = reader.Position(model.Item, epoch, observerState, ref reference, out var orientationEpoch);
                return model.ToBody(position - observer, orientationEpoch);
            }

            Func<double, (Vector3 Position, Time OrientationEpoch)> ReadAt(OccultationBodyModel model) => lightTime =>
            {
                var position = reader.PositionAtLightTime(model.Item, epoch, observerState, ref reference, lightTime, out var orientationEpoch);
                return (position - observer, orientationEpoch);
            };

            if (back.IsPoint)
            {
                front = SurfaceLightTime.Converge(frontModel, front, back.Center, reader.SurfaceIterations, SurfacePointRule.Limb, ReadAt(frontModel)).Body;
            }
            else
            {
                back = SurfaceLightTime.Converge(backModel, back, front.Center, reader.SurfaceIterations, SurfacePointRule.Limb, ReadAt(backModel)).Body;
            }
        }

        return OccultationGeometry.Evaluate(front, back, OccultationGeometry.SphereIsFront(front, back),
            OccultationMargin.Overlap | OccultationMargin.BackInside | OccultationMargin.FrontInside, true).Type;
    }

    private static ShapeType OccultationShape(CelestialItem item)
    {
        return item is CelestialBody body && body.Radii.X > 0.0 && body.Radii.Y > 0.0 && body.Radii.Z > 0.0 ? ShapeType.Ellipsoid : ShapeType.Point;
    }

    private static OccultationBody OccultationBodyAt(OccultationBodyModel model, OrbitalParameters.OrbitalParameters from, in Vector3 observer,
        Aberration aberration)
    {
        var position = model.Item.GetEphemeris(from.Epoch, from.Observer, Frame.ICRF, aberration).Position - observer;
        double lightTime = aberration switch
        {
            Aberration.None => 0.0,
            Aberration.XLT or Aberration.XltS or Aberration.XCN or Aberration.XcnS => position.Magnitude() / Constants.SpeedOfLight,
            _ => -position.Magnitude() / Constants.SpeedOfLight
        };
        return model.ToBody(position, ApparentPositionReader.Shift(from.Epoch, lightTime));
    }

    /// <summary>
    /// Know if the celestialItem is occulted by another celestialItem
    /// </summary>
    /// <param name="angularSeparation"></param>
    /// <param name="backSize"></param>
    /// <param name="bySize"></param>
    /// <returns></returns>
    public static OccultationType IsOcculted(double angularSeparation, double backSize, double bySize)
    {
        OccultationType occul = OccultationType.None;
        if (angularSeparation < (backSize + bySize) * 0.5)
        {
            occul = OccultationType.Partial;
            if (angularSeparation <= System.Math.Abs(bySize - backSize) * 0.5)
            {
                occul = OccultationType.Full;
                if (bySize < backSize)
                {
                    occul = OccultationType.Annular;
                }
            }
        }

        return occul;
    }

    /// <summary>
    /// Compute the shadow fraction caused by an occluding body: the fraction of the disc of the light source covered by
    /// the disc of the occluding body. Returns a value in [0, 1], guaranteed for finite inputs, where 0 = full
    /// illumination and 1 = total eclipse.
    /// </summary>
    /// <remarks>
    /// The regime comes from the angles: 0 when the discs do not overlap, 1 when the occluding disc covers the source
    /// disc, the ratio of their areas in an annular eclipse. In the penumbra the covered area is the sum of the two
    /// circular segments cut by the common chord, without cancellation near the contacts (#434), within a few 1e-16 of
    /// the exact fraction of the given angles; see <see cref="DiscOverlap"/> for the formulas and their references.
    /// Before #434 the closed form of the two-circle area lost its precision near the contacts (up to 1e-4 in LEO) and
    /// could return values outside [0, 1].
    /// </remarks>
    /// <param name="angularSeparation">Angular separation between the light source and occluding body as seen from the observer (radians)</param>
    /// <param name="backSize">Angular diameter of the background body (light source) as seen from the observer (radians)</param>
    /// <param name="bySize">Angular diameter of the occluding body as seen from the observer (radians)</param>
    /// <returns>Shadow fraction in [0, 1]</returns>
    public static double ShadowFraction(double angularSeparation, double backSize, double bySize)
    {
        double rSun = backSize * 0.5;  // angular radius of light source
        double rOcc = bySize * 0.5;    // angular radius of occluding body
        double d = angularSeparation;  // angular separation between centers

        return DiscOverlap.Regime(rSun, rOcc, d) switch
        {
            ShadowRegime.None => 0.0,
            ShadowRegime.Total => 1.0,
            ShadowRegime.Annular => (rOcc * rOcc) / (rSun * rSun),
            _ => new DiscOverlap(rSun, rOcc, d).Fraction
        };
    }

    /// <summary>
    /// Compute the shadow fraction caused by an occluding body on this celestial item as seen from a given position.
    /// Returns a value in [0, 1], guaranteed for finite inputs, where 0 = full illumination and 1 = total eclipse (see
    /// <see cref="ShadowFraction(double, double, double)"/>).
    /// </summary>
    /// <param name="by">The occluding body</param>
    /// <param name="from">The observer's orbital parameters</param>
    /// <param name="aberration">Aberration correction</param>
    /// <returns>Shadow fraction in [0, 1]</returns>
    public double ShadowFraction(CelestialItem by, OrbitalParameters.OrbitalParameters from, Aberration aberration = Aberration.LT)
    {
        double backSize = AngularSize((GetEphemeris(from.Epoch, from.Observer, from.Frame, aberration).Position - from.ToStateVector().Position).Magnitude());
        double bySize = by.AngularSize((by.GetEphemeris(from.Epoch, from.Observer, from.Frame, aberration).Position - from.ToStateVector().Position).Magnitude());
        var angularSeparation = this.AngularSeparation(from.Epoch, by, from, aberration);
        return ShadowFraction(angularSeparation, backSize, bySize);
    }

    /// <summary>
    /// Evaluate gravitational acceleration at given position
    /// </summary>
    /// <param name="orbitalParameters"></param>
    /// <returns></returns>
    public Vector3 EvaluateGravitationalAcceleration(OrbitalParameters.OrbitalParameters orbitalParameters)
    {
        return EvaluateGravitationalAcceleration(orbitalParameters, GravitationalField);
    }

    /// <summary>
    /// The gravitational acceleration of <paramref name="field"/>, a field of this item (the field of a propagation,
    /// <see cref="CreatePropagationField"/>), at the state relative to this item.
    /// </summary>
    internal Vector3 EvaluateGravitationalAcceleration(OrbitalParameters.OrbitalParameters orbitalParameters,
        GravitationalField field)
    {
        return field.ComputeGravitationalAcceleration(RelativeToThis(orbitalParameters));
    }

    /// <summary>
    /// Adds the analytic ∂a/∂r of <see cref="EvaluateGravitationalAcceleration(OrbitalParameters.OrbitalParameters)"/> to <paramref name="dadr"/>, if the
    /// gravitational field of this item has them.
    /// </summary>
    /// <param name="orbitalParameters">The state, relative to any observer: the partials do not depend on it, since
    /// changing the observer is a translation.</param>
    /// <param name="dadr">3×3 row-major block the partials are added to, in 1/s².</param>
    /// <param name="partialsDegree">For a geopotential, the highest degree of the partials of its harmonics, or null for
    /// the degree of the field (<see cref="GeopotentialGravitationalField.PartialsDegree"/>); ignored otherwise.</param>
    /// <returns>Whether the partials were added; when false, <paramref name="dadr"/> is untouched.</returns>
    internal bool TryAccumulateGravitationalPositionPartials(OrbitalParameters.OrbitalParameters orbitalParameters,
        Span<double> dadr, int? partialsDegree = null)
    {
        return TryAccumulateGravitationalPositionPartials(orbitalParameters, dadr, partialsDegree, GravitationalField);
    }

    /// <summary>
    /// The analytic ∂a/∂r of <paramref name="field"/>, a field of this item (the field of a propagation), as
    /// <see cref="TryAccumulateGravitationalPositionPartials(OrbitalParameters.OrbitalParameters, Span{double}, int?)"/>.
    /// </summary>
    internal bool TryAccumulateGravitationalPositionPartials(OrbitalParameters.OrbitalParameters orbitalParameters,
        Span<double> dadr, int? partialsDegree, GravitationalField field)
    {
        return field.TryAccumulatePositionPartials(RelativeToThis(orbitalParameters), dadr, partialsDegree);
    }

    /// <summary>
    /// Checks that the gravitational partials can be computed at <paramref name="partialsDegree"/>, so that a
    /// propagation fails before it starts rather than at its first partials.
    /// </summary>
    /// <param name="partialsDegree">The requested degree of the partials of the harmonics, or null for the degree of
    /// the field.</param>
    /// <exception cref="NotSupportedException">The geopotential partials would be above
    /// <see cref="GeopotentialGravitationalField.MaxPartialsDegree"/>.</exception>
    internal void ValidateGravitationalPartialsDegree(int? partialsDegree)
    {
        if (GravitationalField is GeopotentialGravitationalField geopotential)
        {
            geopotential.PartialsDegree(partialsDegree);
        }
    }

    private StateVector RelativeToThis(OrbitalParameters.OrbitalParameters orbitalParameters)
    {
        if (orbitalParameters.Observer as CelestialItem != this)
        {
            return orbitalParameters.RelativeTo(this, Aberration.None).ToStateVector();
        }

        // A field reads the GM, the frame and the radius of the observer of its state: those of this body, where the state is
        // about another object of the same identifier
        var state = orbitalParameters.ToStateVector();
        return ReferenceEquals(state.Observer, this) ? state : new StateVector(state.Position, state.Velocity, this, state.Epoch, state.Frame);
    }

    /// <summary>
    /// Write ephemeris. Must be overridden by subclasses that store state vectors (Spacecraft, Star).
    /// </summary>
    /// <param name="outputFile"></param>
    public virtual void WriteEphemeris(FileInfo outputFile)
    {
        throw new NotSupportedException(
            $"WriteEphemeris is not supported for {GetType().Name} '{Name}'. " +
            "CelestialBody ephemeris comes from SPICE kernels; only Spacecraft and Star support WriteEphemeris.");
    }

    /// <summary>
    /// Find barycenter of motion identifier
    /// </summary>
    /// <param name="celestialItem"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    internal static int FindBarycenterOfMotionId(CelestialItem celestialItem)
    {
        if (celestialItem.IsSun || celestialItem.IsBarycenter || celestialItem.IsAsteroid)
        {
            return 0;
        }

        if (celestialItem.IsPlanet || celestialItem.IsMoon)
        {
            return (int)(celestialItem.NaifId / 100);
        }

        // A site identifier of a body SPICE names: the barycentre of its body (#651)
        if (SpiceApi.IsSiteOfNamedBody(celestialItem.NaifId))
        {
            return SiteBarycenterId(celestialItem.NaifId);
        }

        if (celestialItem.IsLagrangePoint)
        {
            if (celestialItem.NaifId is 391 or 392)
            {
                return (int)(celestialItem.NaifId / 100);
            }

            return 0;
        }

        throw new ArgumentException("Invalid Naif Id : " + celestialItem.NaifId);
    }

    /// <summary>The body of a site identifier (<see cref="SpiceApi.IsSiteOfNamedBody"/>): its identifier divided by 1000 (#651).</summary>
    internal static int SiteBodyId(int siteId) => siteId / 1000;

    /// <summary>The barycentre of the body of a site identifier (<see cref="SpiceApi.IsSiteOfNamedBody"/>), that of a planet or a
    /// moon: its identifier divided by 100000 (#651).</summary>
    internal static int SiteBarycenterId(int siteId) => siteId / 100000;

    /// <summary>
    /// Find center of motion identifier
    /// </summary>
    /// <param name="celestialItem"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    internal static int FindCenterOfMotionId(CelestialItem celestialItem)
    {
        if (celestialItem.IsBarycenter)
        {
            return 0;
        }

        if (celestialItem.IsSun || celestialItem.IsPlanet || celestialItem.IsAsteroid)
        {
            return 10;
        }

        if (celestialItem.IsMoon)
        {
            return celestialItem.NaifId - (celestialItem.NaifId % 100) + 99;
        }

        // A site identifier of a body SPICE names: its body (#651)
        if (SpiceApi.IsSiteOfNamedBody(celestialItem.NaifId))
        {
            return SiteBodyId(celestialItem.NaifId);
        }

        if (celestialItem.IsLagrangePoint)
        {
            if (celestialItem.NaifId is 391 or 392)
            {
                return (int)(celestialItem.NaifId / 100);
            }

            return 10;
        }

        throw new ArgumentException("Invalid Naif Id : " + celestialItem.NaifId);
    }


    #region FindWindows

    /// <summary>
    /// Whether CSPICE runs a search of this item, the target, seen from <paramref name="observer"/>: both from the kernels,
    /// one of them a spacecraft (the routing of the searches on the observer, R15 of #668, lot L6).
    /// </summary>
    internal bool SearchesOnSpice(ILocalizable observer) =>
        IsSpiceBacked && observer is CelestialItem item && item.IsSpiceBacked && (IsSpacecraft || item.IsSpacecraft);

    #endregion

    /// <summary>
    /// The coordinate of <paramref name="target"/> seen from <paramref name="observer"/> in <paramref name="frame"/> at an
    /// epoch, the quantity of the managed coordinate searches (the planetographic sense of the longitude read once, at
    /// <paramref name="start"/>); null for a coordinate system it does not know.
    /// </summary>
    internal static Func<Time, double> CoordinateQuantity(ILocalizable target, ILocalizable observer, Frame frame, CoordinateSystem coordinateSystem,
        Coordinate coordinate, Aberration aberration, Time start, ReferenceEllipsoid datum = null)
    {
        Func<Time, double> evaluateCoordinates = null;
        switch (coordinateSystem)
        {
            case CoordinateSystem.Rectangular:
                evaluateCoordinates = date =>
                {
                    var stateVector = target.GetEphemeris(date, observer, frame, aberration);
                    return coordinate switch
                    {
                        Coordinate.X => stateVector.Position.X,
                        Coordinate.Y => stateVector.Position.Y,
                        Coordinate.Z => stateVector.Position.Z,
                        _ => throw new ArgumentOutOfRangeException()
                    };
                };
                break;
            case CoordinateSystem.RaDec:
                evaluateCoordinates = date =>
                {
                    var stateVector = target.GetEphemeris(date, observer, frame, aberration);
                    // The angles in the search frame, as gfposc, not rotated to ICRF as ToEquatorial (#680)
                    var equatorial = Equatorial.FromPositionInFrame(stateVector.Position, stateVector.Epoch);
                    return coordinate switch
                    {
                        Coordinate.Declination => equatorial.Declination,
                        Coordinate.RightAscension => equatorial.RightAscension,
                        Coordinate.Range => equatorial.Distance,
                        _ => throw new ArgumentOutOfRangeException()
                    };
                };
                break;
            case CoordinateSystem.Geodetic:
                evaluateCoordinates = date =>
                {
                    var stateVector = target.GetEphemeris(date, observer, frame, aberration);
                    // Without a datum, on the observer body's ellipsoid in its body-fixed frame, as before #995; with one, the
                    // position in the search frame read on the datum, as gfposc_c reads it on the radii it is given (#995)
                    var geodetic = datum is null ? stateVector.ToPlanetodetic() : datum.ToPlanetodetic(stateVector.Position);
                    return coordinate switch
                    {
                        Coordinate.Latitude => geodetic.Latitude,
                        Coordinate.Longitude => geodetic.Longitude,
                        Coordinate.Altitude => geodetic.Altitude,
                        _ => throw new ArgumentOutOfRangeException()
                    };
                };
                break;
            case CoordinateSystem.Planetographic:
                // CSPICE's PLANETOGRAPHIC (#682): the sense of the longitude of the observer's body read once, at the start
                bool positiveWest = observer is CelestialBody observerBody &&
                                    GeodeticCoordinates.IsPlanetographicLongitudePositiveWest(observerBody, start);
                evaluateCoordinates = date =>
                    GeodeticCoordinates.PlanetographicCoordinate(target.GetEphemeris(date, observer, frame, aberration), coordinate, positiveWest);
                break;
        }

        return evaluateCoordinates;
    }

    #region Operators

    /// <summary>
    /// The identifier, name, mass (kg) and GM (m^3/s^2) of the item, one "title : value" line each, every number in the
    /// shortest form that parses back to its property in the invariant culture (#681: the mass and GM were printed to 7
    /// significant digits, GM under "m^3.s^2").
    /// </summary>
    public override string ToString()
    {
        return $"{"Identifier :",TITLE_WIDTH} {NaifId,-VALUE_WIDTH}{Environment.NewLine}" +
               $"{"Name :",TITLE_WIDTH} {Name,-VALUE_WIDTH}{Environment.NewLine}" +
               $"{"Mass (kg) :",TITLE_WIDTH} {Mass.ToString(CultureInfo.InvariantCulture),-VALUE_WIDTH}{Environment.NewLine}" +
               $"{"GM (m^3/s^2) :",TITLE_WIDTH} {GM.ToString(CultureInfo.InvariantCulture),-VALUE_WIDTH}{Environment.NewLine}";
    }

    /// <summary>
    /// What differs between the models of this body and of <paramref name="other"/>, a body of the same NAIF identifier,
    /// for the message of a rejected pair; null when they give the same forces: the same GM, the same gravitational field
    /// (<see cref="GravitationalField.HasSameModel"/>) and, for two <see cref="CelestialBody"/>, the same radii and the same
    /// atmospheric model (#674). Albedo and thermal properties are not compared: the forces of a propagation built from
    /// its bodies do not read them.
    /// </summary>
    internal virtual string ModelDifference(CelestialItem other)
    {
        if (ReferenceEquals(this, other))
        {
            return null;
        }

        if (!GM.Equals(other.GM))
        {
            return string.Create(CultureInfo.InvariantCulture, $"GM ({GM:R} and {other.GM:R} m³/s²)");
        }

        if (!GravitationalField.HasSameModel(other.GravitationalField, this))
        {
            return "gravitational field";
        }

        return (this is CelestialBody) == (other is CelestialBody) ? null : "kind of body";
    }

    /// <summary>
    /// Rejects listed bodies of one NAIF identifier whose models differ, before any of them is dropped as a duplicate: the
    /// bodies of the central body's identifier against <paramref name="centralBody"/>, the others against the first of
    /// their identifier (#674). A propagation takes one model per body.
    /// </summary>
    /// <param name="centralBody">The central body of the propagation, the observer of the orbit or the Sun.</param>
    /// <param name="bodies">The listed bodies.</param>
    /// <param name="paramName">The name of the list, for the exception.</param>
    /// <exception cref="ArgumentException">Two bodies of one NAIF identifier have different models.</exception>
    internal static void RequireOneModelPerBody(CelestialItem centralBody, IReadOnlyList<CelestialItem> bodies,
        string paramName)
    {
        foreach (var group in bodies.Where(b => b != null).GroupBy(b => b.NaifId))
        {
            bool central = centralBody != null && group.Key == centralBody.NaifId;
            var reference = central ? centralBody : group.First();
            foreach (var body in group)
            {
                var difference = reference.ModelDifference(body);
                if (difference == null)
                {
                    continue;
                }

                throw new ArgumentException(central
                    ? $"The listed body {body.Name} (NAIF {body.NaifId}) has another {difference} than {reference.Name}, " +
                      "the central body of the orbit: a propagation takes the models of its central body. List the " +
                      "observer of the orbit itself, or build the orbit on the listed body."
                    : $"The listed bodies {reference.Name} and {body.Name} (NAIF {body.NaifId}) differ by their " +
                      $"{difference}: a propagation takes one model per body. List one of them.", paramName);
            }
        }
    }

    public bool Equals(CelestialItem other)
    {
        if (ReferenceEquals(null, other)) return false;
        if (ReferenceEquals(this, other)) return true;
        return NaifId == other.NaifId;
    }

    public override bool Equals(object obj)
    {
        if (ReferenceEquals(null, obj)) return false;
        if (ReferenceEquals(this, obj)) return true;
        if (obj.GetType() != this.GetType()) return false;
        return Equals((CelestialItem)obj);
    }

    public override int GetHashCode()
    {
        return NaifId;
    }

    public static bool operator ==(CelestialItem left, CelestialItem right)
    {
        return Equals(left, right);
    }

    public static bool operator !=(CelestialItem left, CelestialItem right)
    {
        return !Equals(left, right);
    }

    #endregion
}