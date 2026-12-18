using IO.Astrodynamics.Body;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Coordinates
{
    /// <summary>
    /// Planetodetic (geodetic) coordinates on an ellipsoid of revolution, their <see cref="Datum"/>: the longitude (rad,
    /// positive east), the latitude of the normal to the ellipsoid through the point (rad) and the height along it (m).
    /// </summary>
    /// <remarks>
    /// Coordinates carry their datum (#995): a null <see cref="Datum"/> means the <see cref="CelestialBody.GeodeticDatum"/>
    /// of the body they are used with, today's meaning, so every call without a datum keeps its results bit for bit; every
    /// <see cref="Planetodetic"/> a public member of the library returns carries the datum it was computed on, never null.
    /// Two coordinates are equal when their three values and their datums are (<see cref="ReferenceEllipsoid.Equals(ReferenceEllipsoid)"/>):
    /// coordinates without a datum and the same values on <see cref="CelestialBody.GeodeticDatum"/> are different values.
    /// </remarks>
    public readonly record struct Planetodetic
    {
        /// <summary>The longitude, rad, positive east.</summary>
        public double Longitude { get; init; }

        /// <summary>The geodetic latitude, rad.</summary>
        public double Latitude { get; init; }

        /// <summary>The height above the ellipsoid of <see cref="Datum"/> along its normal, m: not above the geoid (mean sea
        /// level).</summary>
        public double Altitude { get; init; }

        /// <summary>
        /// The datum of the coordinates; null: the <see cref="CelestialBody.GeodeticDatum"/> of the body they are used with.
        /// </summary>
        public ReferenceEllipsoid Datum { get; init; }

        /// <summary>
        /// The coordinates of a longitude, a geodetic latitude and an altitude (R20 of #668: camelCase parameters, before
        /// 11.0.0 the PascalCase parameters of a positional record).
        /// </summary>
        /// <param name="longitude">The longitude, rad, positive east.</param>
        /// <param name="latitude">The geodetic latitude, rad.</param>
        /// <param name="altitude">The height above the ellipsoid, m.</param>
        /// <param name="datum">The datum of the coordinates; null: the <see cref="CelestialBody.GeodeticDatum"/> of the body
        /// they are used with (#995).</param>
        public Planetodetic(double longitude, double latitude, double altitude, ReferenceEllipsoid datum = null)
        {
            Longitude = longitude;
            Latitude = latitude;
            Altitude = altitude;
            Datum = datum;
        }

        /// <summary>Deconstruct into the longitude, the geodetic latitude and the altitude.</summary>
        /// <param name="longitude">The longitude, rad.</param>
        /// <param name="latitude">The geodetic latitude, rad.</param>
        /// <param name="altitude">The height above the ellipsoid, m.</param>
        public void Deconstruct(out double longitude, out double latitude, out double altitude)
        {
            longitude = Longitude;
            latitude = Latitude;
            altitude = Altitude;
        }

        /// <summary>
        /// Convert to planetocentric coordinates in the body-fixed frame of <paramref name="body"/>, on the ellipsoid of
        /// <see cref="Datum"/>, or of the body's <see cref="CelestialBody.GeodeticDatum"/> when null (its equatorial radius
        /// and flattening): the longitude, the planetocentric latitude and the distance to the centre of the body of the
        /// point itself, at its altitude (R20 of #668: before 11.0.0 the ellipsoid was given as a flattening and a radius).
        /// </summary>
        /// <param name="body">The body of the body-fixed frame.</param>
        /// <returns>The planetocentric longitude and latitude (rad) and radius (m) of the point.</returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="body"/> is null.</exception>
        public Planetocentric ToPlanetocentric(CelestialBody body)
        {
            System.ArgumentNullException.ThrowIfNull(body);
            // Without a datum: the body's geodetic datum, WGS84 for the Earth, its own radii for every other body
            var datum = Datum ?? CelestialBody.StandardGeodeticDatum(body.NaifId);
            return datum is null
                ? ToPlanetocentric(body.Flattening, body.EquatorialRadius)
                : ToPlanetocentric(datum.Flattening, datum.EquatorialRadius);
        }

        /// <summary>
        /// The same point on another datum: its body-fixed position on <see cref="Datum"/> read on
        /// <paramref name="datum"/> (CSPICE <c>georec_c</c> then <c>recgeo_c</c>), carrying <paramref name="datum"/>.
        /// </summary>
        /// <param name="datum">The datum of the result.</param>
        /// <returns>The geodetic coordinates of the same point on <paramref name="datum"/>.</returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="datum"/> is null.</exception>
        /// <exception cref="System.InvalidOperationException"><see cref="Datum"/> is null: the datum of the coordinates
        /// is then that of the body they are used with, which they do not know; state it with
        /// <c>with { Datum = body.GeodeticDatum }</c>.</exception>
        /// <exception cref="System.ArgumentOutOfRangeException">A latitude not finite or outside [−π/2, π/2], a longitude
        /// or an altitude not finite, named by its property.</exception>
        public Planetodetic ToDatum(ReferenceEllipsoid datum)
        {
            System.ArgumentNullException.ThrowIfNull(datum);
            if (Datum is null)
            {
                throw new System.InvalidOperationException(
                    "These coordinates carry no datum: they are on the geodetic datum of the body they are used with. State it with `with { Datum = body.GeodeticDatum }` before ToDatum.");
            }

            ReferenceEllipsoid.CheckCoordinates(this, null);
            return datum.ToPlanetodetic(Datum.ToCartesianCoordinates(this));
        }

        /// <summary>
        /// The same point on the ellipsoid of a radius and a flattening, the shape of a body, for the native layer, which
        /// converts on the body's radii (CSPICE <c>georec_c</c>; #995, choice E, so that it needs no change): these
        /// coordinates when they carry no datum or a datum of that radius and flattening, otherwise their body-fixed
        /// position read on that shape (the round trip within 2.4e-8 m, <c>tools/geodetic_reference/datum_ref.c</c>), with
        /// no datum.
        /// </summary>
        internal Planetodetic OnShape(double equatorialRadius, double flattening)
        {
            if (Datum is null || (Datum.EquatorialRadius.Equals(equatorialRadius) && Datum.Flattening.Equals(flattening)))
            {
                return this with { Datum = null };
            }

            var position = ToPlanetocentric(Datum.Flattening, Datum.EquatorialRadius).ToCartesianCoordinates();
            return Planetocentric.FromBodyFixed(position).ToPlanetodetic(flattening, equatorialRadius);
        }

        /// <summary>
        /// The three values as the record printed them, then the name of <see cref="Datum"/> when it is not null:
        /// <c>Planetodetic { Longitude = 0.1, Latitude = -0.2, Altitude = 1000, Datum = WGS84 }</c>.
        /// </summary>
        /// <returns>The text of the coordinates, in the culture of the thread as before #995.</returns>
        public override string ToString()
        {
            return Datum is null
                ? $"Planetodetic {{ Longitude = {Longitude}, Latitude = {Latitude}, Altitude = {Altitude} }}"
                : $"Planetodetic {{ Longitude = {Longitude}, Latitude = {Latitude}, Altitude = {Altitude}, Datum = {Datum.Name} }}";
        }

        /// <summary>
        /// The position of the point in the body-fixed frame of <paramref name="body"/>, m, on the ellipsoid of
        /// <see cref="Datum"/>, or of the body's <see cref="CelestialBody.GeodeticDatum"/> when null (CSPICE
        /// <c>georec_c</c>): <see cref="ToPlanetocentric(CelestialBody)"/> then
        /// <see cref="Planetocentric.ToCartesianCoordinates()"/>, bit for bit, in one call (R20 of #668).
        /// </summary>
        /// <param name="body">The body of the ellipsoid.</param>
        /// <returns>The body-fixed position, m.</returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="body"/> is null.</exception>
        public Vector3 ToCartesianCoordinates(CelestialBody body)
        {
            return ToPlanetocentric(body).ToCartesianCoordinates();
        }

        /// <summary>
        /// Convert to planetocentric coordinates: the longitude, the planetocentric latitude and the distance to the
        /// centre of the body of the point itself, at its altitude.
        /// </summary>
        /// <param name="flattening">Flattening f = (a − c) / a of the body, below 1; negative for a prolate body.</param>
        /// <param name="equatorialRadius">Equatorial radius a of the body, m.</param>
        /// <returns>The planetocentric longitude and latitude (rad) and radius (m) of the point.</returns>
        /// <remarks>Exact closed form with e² = f (2 − f) of the body; see <see cref="GeodeticCoordinates"/>. Before
        /// #411 the latitude was that of the surface point below and e² that of WGS84 whatever the body, which put
        /// a site 3.4 m off at 1 km of altitude on the Earth and kilometres off on Mars or the Moon.</remarks>
        /// <exception cref="System.ArgumentOutOfRangeException">The radius is not positive or the flattening not below 1.</exception>
        internal Planetocentric ToPlanetocentric(double flattening, double equatorialRadius)
        {
            var position = GeodeticCoordinates.ToBodyFixed(Longitude, Latitude, Altitude, equatorialRadius, flattening);
            double distanceToAxis = System.Math.Sqrt(position.X * position.X + position.Y * position.Y);
            return new Planetocentric(Longitude, System.Math.Atan2(position.Z, distanceToAxis), position.Magnitude());
        }
    }
}