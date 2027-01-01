// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.SolarSystemObjects;

namespace IO.Astrodynamics.Physics;

/// <summary>
/// The tide of a solid body: how its gravity field changes when other bodies deform it. Part of a gravity model
/// (<see cref="GeopotentialModelParameters"/>), which says it for every body: <see cref="FromLoveNumber"/> with the number that
/// the publication of the model gives, <see cref="Iers2010"/> for the Earth, or <see cref="None"/>.
/// </summary>
/// <remarks>
/// The hierarchy is closed: a tide is one of the three. A value, immutable: two tides are equal when they are of one kind, with
/// the same number, tide system and bodies. One instance is given to any number of models, on any thread.
/// </remarks>
public abstract class SolidTide : IEquatable<SolidTide>
{
    private protected SolidTide(TideSystem? tideSystem)
    {
        TideSystem = tideSystem;
    }

    /// <summary>No tide: the static field of the coefficients.</summary>
    public static SolidTide None { get; } = new NoTide();

    /// <summary>
    /// The tide of the Earth of the IERS Conventions (2010), sections 6.2 and 6.4 (to be verified by S. Guillet), raised by the
    /// Moon and the Sun: the response of an anelastic Earth of degree 2 to 4, its dependence on the frequency, and the solid Earth
    /// pole tide where the axes of the field know the pole (the Earth orientation parameters of
    /// <see cref="Configuration.SetEarthOrientationParameters"/>). It is accepted in a model of the Earth only, whose tables it
    /// holds.
    /// </summary>
    /// <param name="tideSystem">Whether the coefficients of the model hold the permanent deformation
    /// (<see cref="TideSystem.ZeroTide"/>) or not (<see cref="TideSystem.TideFree"/>), as its publication says (<c>tide_system</c>
    /// of an ICGEM file): the tide then leaves it out or holds it.</param>
    /// <returns>The tide.</returns>
    /// <exception cref="ArgumentException"><paramref name="tideSystem"/> is <see cref="TideSystem.MeanTide"/>, which no gravity
    /// model is given in.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tideSystem"/> is not a tide system.</exception>
    public static SolidTide Iers2010(TideSystem tideSystem) => new IersTide(OfGravityModel(tideSystem));

    /// <summary>
    /// The elastic tide of degree 2 of any body, by its Love number k₂: the change of its gravity field is k₂ times the tidal
    /// potential of <paramref name="bodies"/>, at once (IERS Conventions 2010, equation 6.6 with one real number for the three
    /// orders; to be verified by S. Guillet). The delay of the deformation and the degree 3 are not computed.
    /// </summary>
    /// <param name="loveNumber">The Love number k₂, above 0 and at most 1.5, that of a homogeneous fluid: 0.02405 for the Moon
    /// (GL0660B) and 0.169 for Mars (MRO120F), for instance. The publication of the gravity model gives the one it was determined
    /// with.</param>
    /// <param name="tideSystem"><see cref="TideSystem.TideFree"/>: the coefficients do not hold the permanent part of the tide,
    /// which this tide then adds. A model that holds it is refused, since no publication gives the value to take out.</param>
    /// <param name="bodies">The bodies that raise the tide, whatever the third bodies of the propagation: the Earth and the Sun for
    /// the Moon, the Sun and Phobos for Mars. A propagation needs their ephemeris and their GM.</param>
    /// <returns>The tide.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="loveNumber"/> is not above 0 and at most 1.5, or
    /// <paramref name="tideSystem"/> is not a tide system.</exception>
    /// <exception cref="ArgumentException"><paramref name="tideSystem"/> is not <see cref="TideSystem.TideFree"/>, or
    /// <paramref name="bodies"/> is empty, holds a null, one body twice or a spacecraft.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="bodies"/> is null.</exception>
    public static SolidTide FromLoveNumber(double loveNumber, TideSystem tideSystem, params CelestialItem[] bodies) =>
        new LoveNumberTide(loveNumber, tideSystem, bodies);

    /// <summary>
    /// Gets the tide system of the coefficients of the model, whether they hold the permanent deformation of the body by the tides;
    /// null for <see cref="None"/>.
    /// </summary>
    public TideSystem? TideSystem { get; }

    /// <summary>The bodies that raise the tide.</summary>
    internal abstract IReadOnlyList<CelestialItem> Raisers { get; }

    /// <summary>The calculation of this tide for one field, or null for no tide.</summary>
    internal abstract TideCalculation CreateCalculation();

    /// <summary>Checks that <paramref name="body"/> can have this tide.</summary>
    /// <exception cref="ArgumentException">It cannot, naming <paramref name="paramName"/>.</exception>
    internal abstract void RequireFor(INaifObject body, string paramName);

    /// <summary>Whether <paramref name="other"/> is the same tide.</summary>
    /// <param name="other">The other tide.</param>
    /// <returns>Whether both are of one kind, with the same number, tide system and bodies.</returns>
    public abstract bool Equals(SolidTide other);

    /// <inheritdoc />
    public sealed override bool Equals(object obj) => Equals(obj as SolidTide);

    /// <inheritdoc />
    public abstract override int GetHashCode();

    private static TideSystem OfGravityModel(TideSystem tideSystem) => tideSystem switch
    {
        Physics.TideSystem.TideFree or Physics.TideSystem.ZeroTide => tideSystem,
        Physics.TideSystem.MeanTide => throw new ArgumentException(
            "A gravity model is tide free or zero tide: the mean tide system holds the potential of the bodies that raise the tide " +
            "themselves, which a propagation computes apart.", nameof(tideSystem)),
        _ => throw new ArgumentOutOfRangeException(nameof(tideSystem), tideSystem, "The tide system is not one of the enumeration.")
    };

    private sealed class NoTide() : SolidTide(null)
    {
        internal override IReadOnlyList<CelestialItem> Raisers => [];

        internal override TideCalculation CreateCalculation() => null;

        internal override void RequireFor(INaifObject body, string paramName)
        {
        }

        public override bool Equals(SolidTide other) => other is NoTide;

        public override int GetHashCode() => 0;

        public override string ToString() => "without tide";
    }

    private sealed class IersTide(TideSystem tideSystem) : SolidTide(tideSystem)
    {
        internal override IReadOnlyList<CelestialItem> Raisers { get; } = [PlanetsAndMoons.MoonBody, Stars.SunBody];

        internal override TideCalculation CreateCalculation() => new SolidEarthTide(TideSystem.GetValueOrDefault());

        internal override void RequireFor(INaifObject body, string paramName)
        {
            if (body.NaifId != PlanetsAndMoons.Earth.NaifId)
            {
                throw new ArgumentException(
                    $"The tide of the IERS Conventions is that of the Earth, and the model is that of {body.Name} ({body.NaifId}): " +
                    "give the Love number of the body (SolidTide.FromLoveNumber), or SolidTide.None.", paramName);
            }
        }

        public override bool Equals(SolidTide other) => other is IersTide && other.TideSystem == TideSystem;

        public override int GetHashCode() => HashCode.Combine(1, TideSystem);

        public override string ToString() => $"with the tide of the IERS Conventions 2010 ({TideSystem})";
    }

    private sealed class LoveNumberTide : SolidTide
    {
        // The k2 of a homogeneous fluid body, the largest there is
        private const double FluidLoveNumber = 1.5;

        private readonly double _loveNumber;

        internal LoveNumberTide(double loveNumber, TideSystem tideSystem, CelestialItem[] bodies) : base(OfGravityModel(tideSystem))
        {
            if (!(loveNumber > 0.0 && loveNumber <= FluidLoveNumber))
            {
                throw new ArgumentOutOfRangeException(nameof(loveNumber), loveNumber,
                    "A Love number k2 is above 0 and at most 1.5, that of a homogeneous fluid: for a body without tide, give SolidTide.None.");
            }

            if (tideSystem != Physics.TideSystem.TideFree)
            {
                throw new ArgumentException(
                    "A Love number is given to a tide-free model: a zero-tide model holds the permanent part of the tide, whose value to " +
                    "take out no publication gives.", nameof(tideSystem));
            }

            ArgumentNullException.ThrowIfNull(bodies);
            if (bodies.Length == 0 || bodies.Any(body => body is null))
            {
                throw new ArgumentException(
                    "A tide is raised by other bodies: give one or more, none of them null, or SolidTide.None for a model without tide.",
                    nameof(bodies));
            }

            if (bodies.OfType<Spacecraft>().FirstOrDefault() is { } spacecraft)
            {
                throw new ArgumentException($"{spacecraft.Name} ({spacecraft.NaifId}) is a spacecraft, which raises no tide.", nameof(bodies));
            }

            if (bodies.DistinctBy(body => body.NaifId).Count() != bodies.Length)
            {
                throw new ArgumentException("A body is given twice, and would raise its tide twice.", nameof(bodies));
            }

            // In one order, so that equal tides give the same doubles
            _loveNumber = loveNumber;
            Raisers = bodies.OrderBy(body => body.NaifId).ToArray();
        }

        internal override IReadOnlyList<CelestialItem> Raisers { get; }

        internal override TideCalculation CreateCalculation() => new LoveNumberTideCalculation(_loveNumber);

        internal override void RequireFor(INaifObject body, string paramName)
        {
            // The barycentre of its own system lies inside a planet, or near it
            var itself = Raisers.FirstOrDefault(raiser => raiser.NaifId == body.NaifId || (raiser.NaifId is > 0 and < 10 && body.NaifId == raiser.NaifId * 100 + 99));
            if (itself is not null)
            {
                throw new ArgumentException(
                    $"The tide of {body.Name} ({body.NaifId}) is raised by other bodies, not by {itself.Name} ({itself.NaifId}).", paramName);
            }
        }

        public override bool Equals(SolidTide other) =>
            ReferenceEquals(this, other) ||
            (other is LoveNumberTide tide && tide._loveNumber.Equals(_loveNumber) && tide.Raisers.Count == Raisers.Count &&
             tide.Raisers.Zip(Raisers).All(pair => ReferenceEquals(pair.First, pair.Second) ||
                                                   (pair.First.NaifId == pair.Second.NaifId && pair.First.EphemerisGM.Equals(pair.Second.EphemerisGM))));

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_loveNumber);
            foreach (var raiser in Raisers)
            {
                hash.Add(raiser.NaifId);
            }

            return hash.ToHashCode();
        }

        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"with the tide of Love number {_loveNumber:R} raised by {string.Join(", ", Raisers.Select(raiser => raiser.NaifId))}");
    }
}
