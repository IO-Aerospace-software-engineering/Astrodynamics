// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.SolarSystemObjects;

namespace IO.Astrodynamics.Physics;

public sealed partial class GeoidModel
{
    /// <summary>
    /// The datum of the undulations of the model, the ellipsoid its header names (ISG <c>ref ellipsoid</c>):
    /// <see cref="ReferenceEllipsoid.Wgs84"/> or <see cref="ReferenceEllipsoid.Grs80"/>. The members that take a bare
    /// longitude and latitude read them on it when given no datum.
    /// </summary>
    public ReferenceEllipsoid Datum { get; }

    /// <summary>
    /// Whether the model holds a value at a point: inside its grid, no <c>nodata</c> corner around it.
    /// </summary>
    /// <param name="longitude">The geodetic longitude on <paramref name="datum"/>, rad, any finite value.</param>
    /// <param name="latitude">The geodetic latitude on <paramref name="datum"/>, rad, in [−π/2, π/2].</param>
    /// <param name="datum">The datum of the coordinates; null: the model's own <see cref="Datum"/>.</param>
    /// <returns>Whether <see cref="GetUndulation"/> returns a value there.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A longitude not finite, a latitude not finite or outside
    /// [−π/2, π/2], named.</exception>
    public bool Covers(double longitude, double latitude, ReferenceEllipsoid datum = null)
    {
        CheckAngles(longitude, latitude);
        return !double.IsNaN(UndulationOn(longitude, latitude, datum));
    }

    /// <summary>
    /// The undulation N of the geoid above a datum at a geodetic longitude and latitude on it, m: the height above the
    /// datum, along its normal, of the geoid point above or below (λ, φ).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Given no datum, the model's own <see cref="Datum"/>: NGA's value for NGA's EGM2008 grid. On another datum D, the
    /// intersection of D's normal at (λ, φ) with the geoid of the model, found from the point P = (λ, φ, 0) of D read on
    /// the model's ellipsoid M, N_M(λ, φ_M(P)) − h_M(P), by fixed-point steps along D's normal to the rounding of the
    /// body-fixed coordinates (about 1e-9 m). On the Earth's PCK ellipsoid (the
    /// <see cref="IO.Astrodynamics.Body.CelestialBody.GeodeticDatum"/> of the Earth today) N is about 0.40 m above its
    /// WGS84 value.
    /// </para>
    /// </remarks>
    /// <param name="longitude">The geodetic longitude on <paramref name="datum"/>, rad, any finite value.</param>
    /// <param name="latitude">The geodetic latitude on <paramref name="datum"/>, rad, in [−π/2, π/2].</param>
    /// <param name="datum">The datum of the coordinates and of the undulation; null: the model's own
    /// <see cref="Datum"/>.</param>
    /// <returns>N, m.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A longitude not finite, a latitude not finite or outside
    /// [−π/2, π/2], named.</exception>
    /// <exception cref="InvalidOperationException">The model holds no value there (<see cref="Covers"/> false): outside
    /// a regional grid, a <c>nodata</c> corner.</exception>
    public double GetUndulation(double longitude, double latitude, ReferenceEllipsoid datum = null)
    {
        CheckAngles(longitude, latitude);
        return Covered(UndulationOn(longitude, latitude, datum), longitude, latitude);
    }

    /// <summary>
    /// The height above the geoid of a point, H = h − N, m: its orthometric height, the altitude above mean sea level of
    /// maps, or its normal height for a quasi-geoid (<see cref="IsQuasiGeoid"/>), a height of the model's
    /// <see cref="HeightDatum"/> for a hybrid model.
    /// </summary>
    /// <remarks>
    /// The point is read on its <see cref="Planetodetic.Datum"/>, or, when null, on the Earth's
    /// <see cref="IO.Astrodynamics.Body.CelestialBody.GeodeticDatum"/> (#995): the PCK ellipsoid today. So
    /// <c>GetHeightAboveGeoid(new Planetodetic(lon, lat, h))</c> reads the point on the PCK ellipsoid and differs by
    /// about 0.40 m from <c>h - GetUndulation(lon, lat)</c>, which reads (lon, lat) on the model's WGS84; give the datum of
    /// the coordinates (<c>new Planetodetic(lon, lat, h, ReferenceEllipsoid.Wgs84)</c>) to agree. The coordinates the
    /// library computes carry their datum. H does not depend on the datum the point is given in: the point is read on the
    /// model's ellipsoid, H = h_M − N_M.
    /// </remarks>
    /// <param name="point">The geodetic coordinates of the point.</param>
    /// <returns>H, m.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A latitude not finite or outside [−π/2, π/2], a longitude or an
    /// altitude not finite, named by its property.</exception>
    /// <exception cref="InvalidOperationException">The model holds no value there; or the point carries no datum and the
    /// Earth's data cannot be read (no kernel loaded).</exception>
    public double GetHeightAboveGeoid(in Planetodetic point)
    {
        ReferenceEllipsoid.CheckCoordinates(point, null);
        var datum = point.Datum ?? PlanetsAndMoons.EarthBody.GeodeticDatum;
        var onModel = datum.Equals(Datum)
            ? point
            : Datum.ToPlanetodetic(datum.ToCartesianCoordinates(point with { Datum = datum }));
        double n = Covered(UndulationOnModelDatum(onModel.Longitude, onModel.Latitude), point.Longitude, point.Latitude);
        return onModel.Altitude - n;
    }

    /// <summary>
    /// The geodetic coordinates on a datum of a point given by its longitude and latitude on that datum and its height
    /// above the geoid (the altitude of a map): h = H + N on the datum, to build a <c>Site</c> from an altitude above mean
    /// sea level.
    /// </summary>
    /// <param name="longitude">The geodetic longitude on <paramref name="datum"/>, rad, any finite value.</param>
    /// <param name="latitude">The geodetic latitude on <paramref name="datum"/>, rad, in [−π/2, π/2].</param>
    /// <param name="heightAboveGeoid">The height above the geoid H, m.</param>
    /// <param name="datum">The datum of the coordinates and of the result; null: the model's own <see cref="Datum"/>.</param>
    /// <returns>The longitude and latitude given, the altitude H + N above the datum, carrying the datum. Read back by
    /// <see cref="GetHeightAboveGeoid"/>, H comes back within H (1 − cos Δ), Δ the angle between the normals of the datum
    /// and of the model's ellipsoid: below 1e-9 m between WGS84, GRS80 and the Earth's PCK ellipsoid.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A longitude not finite, a latitude not finite or outside
    /// [−π/2, π/2], a height not finite, named.</exception>
    /// <exception cref="InvalidOperationException">The model holds no value there.</exception>
    public Planetodetic ToPlanetodetic(double longitude, double latitude, double heightAboveGeoid,
        ReferenceEllipsoid datum = null)
    {
        CheckAngles(longitude, latitude);
        if (!double.IsFinite(heightAboveGeoid))
        {
            throw new ArgumentOutOfRangeException(nameof(heightAboveGeoid), heightAboveGeoid, "The height above the geoid must be finite.");
        }

        double n = Covered(UndulationOn(longitude, latitude, datum), longitude, latitude);
        return new Planetodetic(longitude, latitude, heightAboveGeoid + n, datum ?? Datum);
    }

    // N above a datum (null: the model's) at coordinates on it, NaN where the model holds no value: on another datum D, the
    // height t along D's normal at P = (λ, φ, 0) where the point P + t n lies on the geoid, h_M(P + t n) = N_M at its
    // coordinates on the model's ellipsoid M, from the closed form t0 = N_M(λ, φ_M(P)) − h_M(P) by fixed-point steps
    // (a contraction of about Δ ε + Δ²/2, Δ the angle between the normals and ε the slope of the geoid: 2 steps from WGS84
    // to the PCK ellipsoid, 3 from WGS84 to a sphere, where t0 alone is |N_D| Δ ε, up to about 2 cm, off)
    private double UndulationOn(double longitude, double latitude, ReferenceEllipsoid datum)
    {
        if (datum is null || datum.Equals(Datum))
        {
            return UndulationOnModelDatum(longitude, latitude);
        }

        var p = datum.ToCartesianCoordinates(new Planetodetic(longitude, latitude, 0.0, datum));
        double cosLatitude = System.Math.Cos(latitude);
        var normal = new Math.Vector3(cosLatitude * System.Math.Cos(longitude), cosLatitude * System.Math.Sin(longitude),
            System.Math.Sin(latitude));
        var onModel = Datum.ToPlanetodetic(p);
        double t = UndulationOnModelDatum(onModel.Longitude, onModel.Latitude) - onModel.Altitude;
        for (int step = 0; step < MaximumDatumSteps && !double.IsNaN(t); step++)
        {
            var point = Datum.ToPlanetodetic(p + normal * t);
            double residual = point.Altitude - UndulationOnModelDatum(point.Longitude, point.Latitude);
            t -= residual;
            if (System.Math.Abs(residual) <= DatumStepTolerance)
            {
                break;
            }
        }

        return t;
    }

    // A residual below the rounding of a body-fixed coordinate of the Earth (an ulp of 6.4e6 m is 9.3e-10 m) ends the steps
    private const double DatumStepTolerance = 1e-9;
    private const int MaximumDatumSteps = 8;

    private double Covered(double undulation, double longitude, double latitude)
    {
        if (double.IsNaN(undulation))
        {
            throw new InvalidOperationException(
                $"The geoid model {Name} holds no value at longitude {longitude} rad, latitude {latitude} rad: outside its grid, or next to a nodata knot.");
        }

        return undulation;
    }
}
