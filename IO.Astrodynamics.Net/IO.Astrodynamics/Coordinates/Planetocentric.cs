using Vector3 = IO.Astrodynamics.Math.Vector3;

using IO.Astrodynamics.Body;

namespace IO.Astrodynamics.Coordinates
{
    /// <summary>
    /// Planetocentric coordinates: the longitude (rad, positive east), the planetocentric latitude (rad) and the distance to
    /// the centre of the body (m).
    /// </summary>
    public readonly record struct Planetocentric
    {
        /// <summary>The longitude, rad, positive east.</summary>
        public double Longitude { get; init; }

        /// <summary>The planetocentric latitude, rad.</summary>
        public double Latitude { get; init; }

        /// <summary>The distance to the centre of the body, m.</summary>
        public double Radius { get; init; }

        /// <summary>
        /// The coordinates of a longitude, a planetocentric latitude and a radius (R20 of #668: camelCase parameters, before
        /// 11.0.0 the PascalCase parameters of a positional record).
        /// </summary>
        /// <param name="longitude">The longitude, rad, positive east.</param>
        /// <param name="latitude">The planetocentric latitude, rad.</param>
        /// <param name="radius">The distance to the centre of the body, m.</param>
        public Planetocentric(double longitude, double latitude, double radius)
        {
            Longitude = longitude;
            Latitude = latitude;
            Radius = radius;
        }

        /// <summary>
        /// The planetocentric coordinates of a Cartesian position in the frame of the angles, CSPICE <c>reclat_c</c>'s
        /// (#777): the latitude atan2(z/m, √((x/m)² + (y/m)²)) of the components divided by the largest of their
        /// magnitudes m, <c>reclat_c</c>'s arithmetic (its latitude bit for bit on glibc), within an ulp of the exact one
        /// from the poles to the equator and free of overflow and underflow; the longitude atan2(y, x), 0 on the polar axis
        /// whatever the signs of the zeros of x and y, within 2 ulps of <c>reclat_c</c>'s atan2(y/m, x/m) where that does
        /// not round onto the axis; the radius <see cref="Vector3.Magnitude"/>; (0, 0, 0) at the origin. A component that
        /// is not finite takes the undivided atan2(z, √(x² + y²)), where <c>reclat_c</c> gives NaN: a single infinite
        /// component, the others zero, gives the angles of its axis, and a NaN component a NaN latitude and radius.
        /// </summary>
        /// <remarks>The one conversion of the planetocentric coordinates of a position, read by
        /// <see cref="OrbitalParameters.OrbitalParameters.ToPlanetocentric()"/>, the sub-observer points of
        /// <see cref="CelestialItem"/> and <see cref="Surface.Site"/>, and the coordinates of a site from the kernels. Before
        /// #777 each took the latitude asin(z / r), up to 1.8e-8 rad off within about 1.8e-8 rad of the polar axis, where
        /// z / r rounds to 1, NaN at the origin, and the longitude ±π on the axis with a negative-zero x.</remarks>
        /// <param name="position">The position, m.</param>
        /// <returns>The longitude and planetocentric latitude (rad) and the radius (m) of the position.</returns>
        internal static Planetocentric FromBodyFixed(in Vector3 position)
        {
            double x = position.X, y = position.Y, z = position.Z;
            double radius = position.Magnitude();
            if (radius == 0.0)
            {
                return new Planetocentric(0.0, 0.0, 0.0);
            }

            double largest = System.Math.Max(System.Math.Abs(x), System.Math.Max(System.Math.Abs(y), System.Math.Abs(z)));
            double latitude;
            if (double.IsFinite(largest))
            {
                double sx = x / largest, sy = y / largest, sz = z / largest;
                latitude = System.Math.Atan2(sz, System.Math.Sqrt(sx * sx + sy * sy));
            }
            else
            {
                latitude = System.Math.Atan2(z, System.Math.Sqrt(x * x + y * y));
            }

            double longitude = x == 0.0 && y == 0.0 ? 0.0 : System.Math.Atan2(y, x);
            return new Planetocentric(longitude, latitude, radius);
        }

        /// <summary>Deconstruct into the longitude, the planetocentric latitude and the radius.</summary>
        /// <param name="longitude">The longitude, rad.</param>
        /// <param name="latitude">The planetocentric latitude, rad.</param>
        /// <param name="radius">The distance to the centre of the body, m.</param>
        public void Deconstruct(out double longitude, out double latitude, out double radius)
        {
            longitude = Longitude;
            latitude = Latitude;
            radius = Radius;
        }

        /// <summary>
        /// Convert to planetodetic (geodetic) coordinates on <paramref name="datum"/>, or on the
        /// <see cref="CelestialBody.GeodeticDatum"/> of <paramref name="body"/> when null, exactly at any altitude (CSPICE
        /// <c>recgeo_c</c>; R20 of #668: before 11.0.0 the ellipsoid was given as a flattening and a radius, in the order
        /// opposite to that of <c>RadiusFromPlanetocentricLatitude(equatorialRadius, flattening)</c>). The result carries the
        /// datum it was computed on (#995); without a datum its values are those of before, bit for bit.
        /// </summary>
        /// <param name="body">The body of the body-fixed frame of these coordinates.</param>
        /// <param name="datum">The datum of the result; null: <see cref="CelestialBody.GeodeticDatum"/> of
        /// <paramref name="body"/>.</param>
        /// <returns>The geodetic longitude and latitude (rad) and altitude (m) of the point on the datum.</returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="body"/> is null.</exception>
        public Planetodetic ToPlanetodetic(CelestialBody body, ReferenceEllipsoid datum = null)
        {
            System.ArgumentNullException.ThrowIfNull(body);
            if (datum is not null)
            {
                return ToPlanetodetic(datum.Flattening, datum.EquatorialRadius) with { Datum = datum };
            }

            // The body's geodetic datum: WGS84 for the Earth, its own radii for every other body
            var standard = CelestialBody.StandardGeodeticDatum(body.NaifId);
            var coordinates = standard is null
                ? ToPlanetodetic(body.Flattening, body.EquatorialRadius)
                : ToPlanetodetic(standard.Flattening, standard.EquatorialRadius);
            return coordinates with { Datum = body.GeodeticDatum };
        }

        /// <summary>
        /// The radius of the ellipsoid of <paramref name="body"/> at the planetocentric latitude of these coordinates:
        /// <see cref="CelestialBody.RadiusFromPlanetocentricLatitude(double)"/> of <see cref="Latitude"/> (R20 of #668).
        /// </summary>
        /// <param name="body">The body of the ellipsoid.</param>
        /// <returns>The distance from the centre to the surface of the ellipsoid along the latitude, m.</returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="body"/> is null.</exception>
        public double RadiusFromPlanetocentricLatitude(CelestialBody body)
        {
            System.ArgumentNullException.ThrowIfNull(body);
            return body.RadiusFromPlanetocentricLatitude(Latitude);
        }

        /// <summary>
        /// Convert to planetodetic (geodetic) coordinates on the ellipsoid of revolution of the body, exactly at any
        /// altitude: the latitude of the normal to the ellipsoid through the point and the height along it.
        /// </summary>
        /// <param name="flattening">Flattening f = (a − c) / a of the body, below 1; negative for a prolate body.</param>
        /// <param name="equatorialRadius">Equatorial radius a of the body, m.</param>
        /// <returns>The geodetic longitude and latitude (rad) and altitude (m) of the point.</returns>
        /// <remarks>Closed form of Vermeille (2002) with the changes of Karney (2011); see
        /// <see cref="GeodeticCoordinates"/>. Before #411 the latitude came from the relation of the surface,
        /// tan φ = tan φc / (1 − f)², which put the altitude up to 5 km off in LEO.</remarks>
        /// <exception cref="System.ArgumentOutOfRangeException">The radius is not positive or the flattening not below 1.</exception>
        internal Planetodetic ToPlanetodetic(double flattening, double equatorialRadius)
        {
            // The longitude is the same in both systems: kept as given, also on the axis
            return GeodeticCoordinates.FromBodyFixed(ToCartesianCoordinates(), equatorialRadius, flattening) with
            {
                Longitude = Longitude
            };
        }

        /// <summary>
        /// Compute radius to ellipsoid from planetocentric latitude
        /// </summary>
        /// <param name="equatorialRadius"></param>
        /// <param name="flattening"></param>
        /// <returns></returns>
        internal double RadiusFromPlanetocentricLatitude(double equatorialRadius, double flattening)
        {
            return RadiusFromPlanetocentricLatitude(Latitude, equatorialRadius, flattening);
        }

        /// <summary>
        /// Compute radius to ellipsoid from planetocentric latitude
        /// </summary>
        /// <param name="latitude"></param>
        /// <param name="equatorialRadius"></param>
        /// <param name="flattening"></param>
        /// <returns></returns>
        internal static double RadiusFromPlanetocentricLatitude(double latitude, double equatorialRadius, double flattening)
        {
            double r2 = equatorialRadius * equatorialRadius;
            double s2 = System.Math.Sin(latitude) * System.Math.Sin(latitude);
            double f2 = (1 - flattening) * (1 - flattening);
            return System.Math.Sqrt(r2 / (1 + (1 / f2 - 1) * s2));
        }

        /// <summary>
        /// Convert to cartesian coordinates: (r cos φc cos λ, r cos φc sin λ, r sin φc) in the frame of the angles.
        /// </summary>
        /// <returns>The position, m.</returns>
        public Vector3 ToCartesianCoordinates()
        {
            var x = Radius * System.Math.Cos(Longitude) * System.Math.Cos(Latitude);
            var y = Radius * System.Math.Sin(Longitude) * System.Math.Cos(Latitude);
            var z = Radius * System.Math.Sin(Latitude);
            return new Vector3(x, y, z);
        }
    }
}