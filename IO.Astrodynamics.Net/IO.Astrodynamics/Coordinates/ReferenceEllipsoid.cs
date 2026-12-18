using System;
using System.Globalization;
using IO.Astrodynamics.Body;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Coordinates;

/// <summary>
/// A reference ellipsoid of revolution: the datum of geodetic coordinates, its equatorial radius a and its flattening
/// f = (a − c) / a (#995). The shape of a body stays its radii (<see cref="CelestialBody.EquatorialRadius"/>,
/// <see cref="CelestialBody.Flattening"/>); geodetic coordinates follow their datum, <see cref="Planetodetic.Datum"/>.
/// </summary>
/// <remarks>
/// <para>
/// Two ellipsoids are equal when their equatorial radii and flattenings are equal; the name is a label, compared by
/// neither <see cref="Equals(ReferenceEllipsoid)"/> nor <see cref="GetHashCode"/>.
/// </para>
/// <para>
/// <see cref="Wgs84"/> (GPS, the DSN topocentric frames) and <see cref="Grs80"/> (ITRF, maps, station catalogues) are
/// 1.2e-4 m apart at most; the ellipsoid of <c>pck00011.tpc</c> for the Earth, <c>ReferenceEllipsoid.Of(earth)</c>, is
/// 0.400 m (equator) to 0.414 m (pole) inside WGS84 for one geodetic triplet (<c>tools/geodetic_reference/datum_ref.c</c>).
/// </para>
/// </remarks>
public sealed record ReferenceEllipsoid
{
    /// <summary>
    /// The World Geodetic System 1984: a = 6378137 m, 1/f = 298.257223563 (NIMA TR8350.2, 3rd edition, Amendment 1, 2000,
    /// table 3.1; confirmed by S. Guillet, 2026-12-18), the datum of GPS coordinates.
    /// </summary>
    public static ReferenceEllipsoid Wgs84 { get; } = FromInverseFlattening("WGS84", 6378137.0, 298.257223563);

    /// <summary>
    /// The Geodetic Reference System 1980: a = 6378137 m, 1/f = 298.257222101 (H. Moritz, "Geodetic Reference System
    /// 1980", Bulletin Géodésique 54, 1980; IERS Conventions 2010, table 1.2; confirmed by S. Guillet, 2026-12-18), the datum of
    /// ITRF coordinates.
    /// </summary>
    public static ReferenceEllipsoid Grs80 { get; } = FromInverseFlattening("GRS80", 6378137.0, 298.257222101);

    /// <summary>
    /// A reference ellipsoid of a name, an equatorial radius and a flattening.
    /// </summary>
    /// <param name="name">The name of the ellipsoid, a label.</param>
    /// <param name="equatorialRadius">The equatorial radius a, m, finite and above 0.</param>
    /// <param name="flattening">The flattening f = (a − c) / a, finite and below 1; 0 for a sphere, negative for a
    /// prolate body.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null or blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="equatorialRadius"/> is not finite and above 0, or
    /// <paramref name="flattening"/> not finite and below 1.</exception>
    public ReferenceEllipsoid(string name, double equatorialRadius, double flattening)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("The name of a reference ellipsoid cannot be null or blank.", nameof(name));
        }

        if (!(double.IsFinite(equatorialRadius) && equatorialRadius > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(equatorialRadius), equatorialRadius,
                "The equatorial radius must be finite and above 0.");
        }

        if (!(double.IsFinite(flattening) && flattening < 1.0))
        {
            throw new ArgumentOutOfRangeException(nameof(flattening), flattening, "The flattening must be finite and below 1.");
        }

        Name = name;
        EquatorialRadius = equatorialRadius;
        Flattening = flattening;
    }

    /// <summary>
    /// A reference ellipsoid of a name, an equatorial radius and an inverse flattening 1/f, the form geodetic standards
    /// give: f = 1 / <paramref name="inverseFlattening"/>.
    /// </summary>
    /// <param name="name">The name of the ellipsoid, a label.</param>
    /// <param name="equatorialRadius">The equatorial radius a, m, finite and above 0.</param>
    /// <param name="inverseFlattening">The inverse flattening 1/f: finite and above 1 for an oblate body, negative for a
    /// prolate one, or +Infinity for a sphere.</param>
    /// <returns>The ellipsoid.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null or blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="equatorialRadius"/> is not finite and above 0, or
    /// <paramref name="inverseFlattening"/> is NaN, −Infinity or in [0, 1].</exception>
    public static ReferenceEllipsoid FromInverseFlattening(string name, double equatorialRadius, double inverseFlattening)
    {
        if (double.IsPositiveInfinity(inverseFlattening))
        {
            return new ReferenceEllipsoid(name, equatorialRadius, 0.0);
        }

        if (!(double.IsFinite(inverseFlattening) && (inverseFlattening > 1.0 || inverseFlattening < 0.0)))
        {
            throw new ArgumentOutOfRangeException(nameof(inverseFlattening), inverseFlattening,
                "The inverse flattening must be finite and above 1 (oblate), negative (prolate), or +Infinity (a sphere).");
        }

        return new ReferenceEllipsoid(name, equatorialRadius, 1.0 / inverseFlattening);
    }

    /// <summary>
    /// The shape of <paramref name="body"/> as a reference ellipsoid: its equatorial radius and
    /// <see cref="CelestialBody.Flattening"/>, the doubles the conversions on the body have always taken, named as the body.
    /// It is <see cref="CelestialBody.GeodeticDatum"/> of every body today.
    /// </summary>
    /// <param name="body">The body.</param>
    /// <returns>The ellipsoid of the body's radii.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="body"/> has no radii (an equatorial radius not finite and above
    /// 0), or a flattening not finite and below 1.</exception>
    public static ReferenceEllipsoid Of(CelestialBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        double equatorialRadius = body.EquatorialRadius;
        double flattening = body.Flattening;
        if (!(double.IsFinite(equatorialRadius) && equatorialRadius > 0.0) || !(double.IsFinite(flattening) && flattening < 1.0))
        {
            throw new ArgumentException(
                $"{body.Name} ({body.NaifId}) has no ellipsoid: its equatorial radius is {equatorialRadius.ToString(CultureInfo.InvariantCulture)} m and its flattening {flattening.ToString(CultureInfo.InvariantCulture)} (BODY{body.NaifId}_RADII).",
                nameof(body));
        }

        return new ReferenceEllipsoid(body.Name, equatorialRadius, flattening);
    }

    /// <summary>The name of the ellipsoid, a label.</summary>
    public string Name { get; }

    /// <summary>The equatorial radius a, m.</summary>
    public double EquatorialRadius { get; }

    /// <summary>The flattening f = (a − c) / a.</summary>
    public double Flattening { get; }

    /// <summary>The polar radius c = a (1 − f), m.</summary>
    public double PolarRadius => EquatorialRadius * (1.0 - Flattening);

    /// <summary>The square of the first eccentricity, e² = f (2 − f).</summary>
    public double EccentricitySquared => Flattening * (2.0 - Flattening);

    /// <summary>
    /// The body-fixed position, m, of geodetic coordinates on this ellipsoid (CSPICE <c>georec_c</c>): the route of
    /// <see cref="Planetodetic.ToCartesianCoordinates(CelestialBody)"/>, bit for bit.
    /// </summary>
    /// <param name="coordinates">The coordinates: their <see cref="Planetodetic.Datum"/> this ellipsoid or null (taken on
    /// this one).</param>
    /// <returns>The body-fixed position, m.</returns>
    /// <exception cref="ArgumentException">The coordinates carry another datum.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A latitude not finite or outside [−π/2, π/2], a longitude or an
    /// altitude not finite.</exception>
    public Vector3 ToCartesianCoordinates(in Planetodetic coordinates)
    {
        CheckCoordinates(coordinates, nameof(coordinates));
        if (coordinates.Datum is not null && !Equals(coordinates.Datum))
        {
            throw new ArgumentException(
                $"The coordinates are on {coordinates.Datum.Name}, not on {Name}: convert them with Planetodetic.ToDatum first.",
                nameof(coordinates));
        }

        return coordinates.ToPlanetocentric(Flattening, EquatorialRadius).ToCartesianCoordinates();
    }

    /// <summary>
    /// The geodetic coordinates on this ellipsoid of a body-fixed position (CSPICE <c>recgeo_c</c>), carrying this
    /// ellipsoid as their <see cref="Planetodetic.Datum"/>: the route of
    /// <see cref="OrbitalParameters.OrbitalParameters.ToPlanetodetic(ReferenceEllipsoid)"/>, bit for bit.
    /// </summary>
    /// <param name="bodyFixed">The position in the body-fixed frame, m.</param>
    /// <returns>The geodetic longitude and latitude (rad) and altitude (m) of the position on this ellipsoid.</returns>
    /// <exception cref="ArgumentException">A component of <paramref name="bodyFixed"/> is not finite.</exception>
    public Planetodetic ToPlanetodetic(in Vector3 bodyFixed)
    {
        if (!(double.IsFinite(bodyFixed.X) && double.IsFinite(bodyFixed.Y) && double.IsFinite(bodyFixed.Z)))
        {
            throw new ArgumentException("The position must be finite.", nameof(bodyFixed));
        }

        return Planetocentric.FromBodyFixed(bodyFixed).ToPlanetodetic(Flattening, EquatorialRadius) with { Datum = this };
    }

    /// <summary>Whether <paramref name="other"/> has the same equatorial radius and flattening; the name is not compared.</summary>
    /// <param name="other">The other ellipsoid.</param>
    /// <returns>True when both are equal.</returns>
    public bool Equals(ReferenceEllipsoid other)
    {
        return other is not null && EquatorialRadius.Equals(other.EquatorialRadius) && Flattening.Equals(other.Flattening);
    }

    /// <summary>The hash of the equatorial radius and the flattening.</summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => HashCode.Combine(EquatorialRadius, Flattening);

    /// <summary>The name, the equatorial radius and the inverse flattening, in the invariant culture.</summary>
    /// <returns>For instance <c>WGS84 (a = 6378137 m, 1/f = 298.257223563)</c>.</returns>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Name} (a = {EquatorialRadius:R} m, 1/f = {1.0 / Flattening:R})");

    // R11 of #668 for the angles of the new members: a latitude in [−π/2, π/2], any finite longitude (periodic), a finite
    // altitude; the exception names the parameter, or the property of the coordinates for an instance (null)
    internal static void CheckCoordinates(in Planetodetic coordinates, string parameterName)
    {
        if (!(double.IsFinite(coordinates.Latitude) && System.Math.Abs(coordinates.Latitude) <= Constants.HalfPi))
        {
            throw new ArgumentOutOfRangeException(parameterName ?? nameof(Planetodetic.Latitude), coordinates.Latitude,
                "The latitude must be finite and in [−π/2, π/2].");
        }

        if (!double.IsFinite(coordinates.Longitude))
        {
            throw new ArgumentOutOfRangeException(parameterName ?? nameof(Planetodetic.Longitude), coordinates.Longitude, "The longitude must be finite.");
        }

        if (!double.IsFinite(coordinates.Altitude))
        {
            throw new ArgumentOutOfRangeException(parameterName ?? nameof(Planetodetic.Altitude), coordinates.Altitude, "The altitude must be finite.");
        }
    }
}
