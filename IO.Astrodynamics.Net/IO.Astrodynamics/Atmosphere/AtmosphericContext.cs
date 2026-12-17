// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Atmosphere;

/// <summary>
/// Standard implementation of atmospheric context.
/// </summary>
public record AtmosphericContext : IAtmosphericContext
{
    /// <summary>
    /// Altitude above reference surface in meters.
    /// </summary>
    public required double Altitude { get; init; }

    /// <summary>
    /// Geodetic latitude in radians, if available.
    /// </summary>
    public double? GeodeticLatitude { get; init; }

    /// <summary>
    /// Geodetic longitude in radians, if available.
    /// </summary>
    public double? GeodeticLongitude { get; init; }

    /// <summary>
    /// Epoch time, if available.
    /// </summary>
    public Time? Epoch { get; init; }

    /// <summary>
    /// Creates a simple context with only altitude (for simple atmospheric models).
    /// </summary>
    /// <param name="altitude">Altitude in meters.</param>
    /// <returns>Atmospheric context with altitude only.</returns>
    public static AtmosphericContext FromAltitude(double altitude) => new()
    {
        Altitude = altitude
    };

    /// <summary>
    /// Creates a full context with position and time (for complex atmospheric models): the altitude, the geodetic latitude
    /// and the longitude of <paramref name="planetodetic"/>. It replaces <c>FromPlanetodetic(altitude, geodeticLatitude,
    /// geodeticLongitude, epoch)</c> of 10.x, whose three doubles ran in the order opposite to that of
    /// <see cref="Planetodetic"/> (R20 of #668).
    /// </summary>
    /// <param name="planetodetic">The geodetic coordinates of the point on the shape of the body: longitude and latitude
    /// in radians, altitude in meters above the body's radii; without a <see cref="Planetodetic.Datum"/>.</param>
    /// <param name="epoch">Epoch time.</param>
    /// <returns>Atmospheric context with full data.</returns>
    /// <remarks>The altitude of an atmosphere is the height above the shape of the body, its radii, which this overload
    /// cannot check without the body: coordinates that carry a datum, every <see cref="Planetodetic"/> the library returns
    /// among them, are refused rather than read 0.40 m off on WGS84 (#995, O5); give them with the body,
    /// <see cref="FromPlanetodetic(Planetodetic, Time, Body.CelestialBody)"/>.</remarks>
    /// <exception cref="System.ArgumentException"><paramref name="planetodetic"/> carries a datum.</exception>
    public static AtmosphericContext FromPlanetodetic(Planetodetic planetodetic, Time epoch)
    {
        if (planetodetic.Datum is not null)
        {
            throw new System.ArgumentException(
                $"The coordinates are on {planetodetic.Datum.Name}, and the altitude of an atmosphere is above the shape of the body: give the body, FromPlanetodetic(planetodetic, epoch, body), which puts them on its radii.",
                nameof(planetodetic));
        }

        return FromShapeCoordinates(planetodetic, epoch);
    }

    /// <summary>
    /// Creates a full context with position and time from geodetic coordinates of <paramref name="body"/> on any datum:
    /// the coordinates are put on the shape of the body, its radii (<see cref="Body.CelestialBody.EquatorialRadius"/>,
    /// <see cref="Body.CelestialBody.Flattening"/>), the surface the altitude of its atmosphere is measured from (#995),
    /// coordinates without a datum on its <see cref="Body.CelestialBody.GeodeticDatum"/>.
    /// </summary>
    /// <param name="planetodetic">The geodetic coordinates of the point, on their <see cref="Planetodetic.Datum"/>.</param>
    /// <param name="epoch">Epoch time.</param>
    /// <param name="body">The body of the atmosphere.</param>
    /// <returns>Atmospheric context with full data, its altitude above the body's radii.</returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="body"/> is null.</exception>
    /// <exception cref="System.InvalidOperationException"><paramref name="body"/> has no radii.</exception>
    public static AtmosphericContext FromPlanetodetic(Planetodetic planetodetic, Time epoch, Body.CelestialBody body)
    {
        System.ArgumentNullException.ThrowIfNull(body);
        if (!(body.EquatorialRadius > 0.0))
        {
            throw new System.InvalidOperationException($"{body.Name} ({body.NaifId}) has no radii, above which the altitude of an atmosphere is measured.");
        }

        var onDatum = planetodetic with { Datum = planetodetic.Datum ?? body.GeodeticDatum };
        return FromShapeCoordinates(onDatum.OnShape(body.EquatorialRadius, body.Flattening), epoch);
    }

    private static AtmosphericContext FromShapeCoordinates(Planetodetic planetodetic, Time epoch) => new()
    {
        Altitude = planetodetic.Altitude,
        GeodeticLatitude = planetodetic.Latitude,
        GeodeticLongitude = planetodetic.Longitude,
        Epoch = epoch
    };
}
