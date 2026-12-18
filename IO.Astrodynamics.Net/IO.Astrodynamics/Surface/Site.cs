﻿using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.DataProvider;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Occultation;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Surface
{
    public class Site : ILocalizable, IEquatable<Site>
    {
        private readonly IDataProvider _dataProvider;
        private readonly bool _isFromKernel = false;

        public int Id { get; }
        public int NaifId { get; }
        public string Name { get; }
        public CelestialBody CelestialBody { get; }

        /// <summary>
        /// The planetodetic coordinates of the site: longitude and latitude in rad, altitude in m above the ellipsoid of
        /// their <see cref="Planetodetic.Datum"/> (#995): the datum the coordinates were given on, or the body's
        /// <see cref="CelestialBody.GeodeticDatum"/> when they carried none, resolved when the site is built (null only for a
        /// body without radii, whose site fails at its first conversion as before). For a site from the kernels, those of its
        /// position at J2000 TDB on the datum given to its constructor (the body's by default), which a search of
        /// <see cref="FindIlluminationWindows"/> and <see cref="FindDayWindows"/> by CSPICE took as the
        /// site before #654 (#488), and whose geodetic normal the illumination angles take (#654). The frame of a site from the kernels is
        /// not built from them when a loaded kernel defines the frame of its id (<see cref="SiteFrame"/>, #690).
        /// They are coordinates in the frame of the body's data for a site from the kernels (ITRF93 for the Earth with the
        /// kernels, whatever the Earth orientation parameters), and in the body's <see cref="Body.CelestialBody.Frame"/> for a
        /// site from coordinates, the ITRS when <see cref="Configuration.SetEarthOrientationParameters"/> set parameters
        /// (#994): the same coordinates in the two frames are about 27 cm apart at most.
        /// </summary>
        public Planetodetic Planetodetic { get; }

        public OrbitalParameters.OrbitalParameters InitialOrbitalParameters { get; }

        /// <summary>
        /// The topocentric frame of the site, named <c>&lt;NAME&gt;_TOPO</c>, the name upper-cased in the invariant culture
        /// whatever the culture of the thread (#798, decision 101 of #668, decided by S. Guillet, 2026-11-25: before, tr-TR or
        /// az named the frame of a site "dss_i" <c>DSS_İ_TOPO</c>).
        /// </summary>
        public SiteFrame Frame { get; }
        public double GM { get; } = 0.0;
        public double Mass { get; } = 0.0;
        public bool IsSpiceBacked => _isFromKernel;

        /// <summary>
        /// The body-fixed frame of the site's <see cref="Planetodetic"/> coordinates, in which the site is fixed: for a site from
        /// the kernels the frame of its body's data (<see cref="Body.CelestialBody.DataFrame"/>, ITRF93 for the Earth with the
        /// kernels, the frame of the DSN stations' states and topocentric frames), whatever the Earth orientation parameters;
        /// for a site from coordinates the body's <see cref="Body.CelestialBody.Frame"/>, the ITRS when they are set (#994, D,
        /// decided by S. Guillet, 2026-12-17). Without the setting both are the body's frame.
        /// </summary>
        internal Frame BodyFixedFrame => _isFromKernel ? CelestialBody.DataFrame : CelestialBody.Frame;

        /// <summary>
        /// Initializes a new instance of the <see cref="Site"/> class with default planetodetic coordinates.
        /// </summary>
        /// <param name="userId">The unique identifier for the site.</param>
        /// <param name="name">The name of the site.</param>
        /// <param name="celestialItem">The celestial body associated with the site.</param>
        /// <param name="datum">The datum of its <see cref="Planetodetic"/>; null: the body's
        /// <see cref="CelestialBody.GeodeticDatum"/> (#995). Its position is that of the kernels whatever the datum.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="celestialItem"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="userId"/> is less than or equal to zero.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> is null or empty.</exception>
        public Site(int userId, string name, CelestialBody celestialItem, ReferenceEllipsoid datum = null) : this(userId, name, celestialItem,
            new Planetodetic(double.NaN, double.NaN, double.NaN, datum))
        {
        }

        /// <summary>
        /// Initializes a site from the kernels from its entry of a catalogue, <see cref="GroundStations"/> for instance:
        /// <c>new Site(GroundStations.Dss13, earth)</c>, the site 13 of the Earth, named <c>DSS-13</c> (R02 of #668).
        /// </summary>
        /// <param name="station">The NAIF identifier of the site, its body's times 1000 plus its own (399013 for DSS-13), and its
        /// SPICE name.</param>
        /// <param name="celestialItem">The body of the site, whose NAIF identifier times 1000 the station's holds.</param>
        /// <param name="datum">The datum of its <see cref="Planetodetic"/>; null: the body's
        /// <see cref="CelestialBody.GeodeticDatum"/> (#995). Its position is that of the kernels whatever the datum.</param>
        /// <remarks>
        /// The constructor of <paramref name="station"/>'s user identifier (its NAIF identifier minus 1000 times the body's)
        /// and name, which reads the site's position from the kernels. NOTO (398989) and NEW NORCIA (398990) are not sites of
        /// a body in this numbering (no body 398): read them as objects of the kernels by their identifiers, or build that
        /// object with <see cref="CelestialItem.Create"/> (#760).
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="celestialItem"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the identifier of <paramref name="station"/> is not that of a site
        /// of <paramref name="celestialItem"/> (from its identifier times 1000 plus 1 to plus 999), or its name is null or
        /// empty.</exception>
        public Site(NaifObject station, CelestialBody celestialItem, ReferenceEllipsoid datum = null) : this(SiteId(station, celestialItem), station.Name, celestialItem, datum)
        {
        }

        // The user identifier of a catalogue site on its body, checked before any read
        private static int SiteId(NaifObject station, CelestialBody celestialItem)
        {
            if (celestialItem == null) throw new ArgumentNullException(nameof(celestialItem));
            long id = station.NaifId - 1000L * celestialItem.NaifId;
            if (id is < 1 or > 999)
            {
                throw new ArgumentException(
                    $"{station.Name} ({station.NaifId}) is not a site of {celestialItem.Name} ({celestialItem.NaifId}): a site of it has an identifier from " +
                    $"{1000L * celestialItem.NaifId + 1} to {1000L * celestialItem.NaifId + 999}.", nameof(station));
            }

            if (string.IsNullOrEmpty(station.Name)) throw new ArgumentException("The name of the station cannot be null or empty.", nameof(station));
            return (int)id;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="Site"/> class.
        /// </summary>
        /// <param name="userId">The unique identifier for the site.</param>
        /// <param name="name">The name of the site.</param>
        /// <param name="celestialItem">The celestial body associated with the site.</param>
        /// <param name="planetodetic">The planetodetic coordinates of the site, on their <see cref="Planetodetic.Datum"/>:
        /// <c>new Planetodetic(longitude, latitude, altitude, ReferenceEllipsoid.Wgs84)</c> for GPS coordinates; null, the
        /// body's <see cref="CelestialBody.GeodeticDatum"/> (#995). NaN coordinates make a site from the kernels, its
        /// <see cref="Planetodetic"/> on their datum.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="celestialItem"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="userId"/> is less than or equal to zero.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> is null or empty.</exception>
        public Site(int userId, string name, CelestialBody celestialItem, Planetodetic planetodetic)
        {
            if (celestialItem == null) throw new ArgumentNullException(nameof(celestialItem));
            if (userId <= 0) throw new ArgumentOutOfRangeException(nameof(userId));
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("Value cannot be null or empty.", nameof(name));
            _dataProvider = Configuration.Instance.DataProvider;
            Name = name;
            CelestialBody = celestialItem;
            Id = userId;
            NaifId = celestialItem.NaifId * 1000 + userId;

            if (double.IsNaN(planetodetic.Latitude))
            {
                _isFromKernel = true;
                // The frame of the body's data, which the station's SPK is given in, whatever the Earth orientation parameters (#994, D)
                InitialOrbitalParameters = GetEphemeris(Time.J2000Tdb, celestialItem, celestialItem.DataFrame, Aberration.None);
                Planetodetic = GetPlanetocentricCoordinates().ToPlanetodetic(CelestialBody, planetodetic.Datum);
            }
            else
            {
                // The coordinates carry their datum, the body's when given none (#995); a body without radii keeps none,
                // and fails at its first conversion as before
                Planetodetic = planetodetic.Datum is null && celestialItem.EquatorialRadius > 0.0
                    ? planetodetic with { Datum = celestialItem.GeodeticDatum }
                    : planetodetic;
                // The position in the body's own frame, which needs no rotation and so reads no orientation of the body at
                // J2000 (an Earth orientation file need not cover 2000, #994)
                InitialOrbitalParameters = GetEphemeris(Time.J2000Tdb, CelestialBody, CelestialBody.Frame, Aberration.None);
            }

            Frame = new SiteFrame(name.ToUpperInvariant() + "_TOPO", this);
        }

        /// <summary>
        /// Return known center of motions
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
        /// The planetocentric coordinates of the site's position at J2000 in its body's frame (<see cref="Planetocentric"/>,
        /// CSPICE <c>reclat_c</c>), whose geodetic coordinates are the <see cref="Planetodetic"/> of a site from the kernels.
        /// </summary>
        private Planetocentric GetPlanetocentricCoordinates()
        {
            var position = InitialOrbitalParameters.ToStateVector().Position;

            return Planetocentric.FromBodyFixed(position);
        }

        /// <summary>
        /// The local solar time of the site at an epoch (#1000): the
        /// <see cref="CelestialBody.LocalSolarTime(double, in Time, SolarTimeKind)"/> of its body at the longitude of its
        /// <see cref="Planetodetic"/> coordinates (the geodetic longitude is the planetocentric one).
        /// </summary>
        /// <param name="epoch">The epoch.</param>
        /// <param name="kind">The Sun of the local time: <see cref="SolarTimeKind.True"/> (the default), CSPICE
        /// <c>et2lst_c</c>'s; <see cref="SolarTimeKind.Mean"/>, a site of the Earth only, UT1 from midnight plus the
        /// longitude.</param>
        /// <returns>A time of day in [0, 24 h), to the nearest tick; on a body other than the Earth a clock reading in local
        /// hours, 1/24 of the body's true solar day.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a member of
        /// <see cref="SolarTimeKind"/>.</exception>
        /// <exception cref="ArgumentException"><see cref="SolarTimeKind.Mean"/> on a body other than the Earth.</exception>
        /// <exception cref="InvalidOperationException">The site is on the Sun, or the data of the epoch are missing (the
        /// provider's exception).</exception>
        public TimeSpan LocalSolarTime(in Time epoch, SolarTimeKind kind = SolarTimeKind.True)
        {
            return CelestialBody.LocalSolarTime(Planetodetic.Longitude, epoch, kind);
        }

        /// <summary>
        /// The horizontal coordinates of <paramref name="target"/> seen from the site at <paramref name="epoch"/>, corrected by
        /// <paramref name="aberration"/>: from the state read in the site frame (<see cref="Frame"/>, X north, Y west, Z
        /// zenith), the azimuth −atan2(y, x) in [0, 2π), from the north toward the east, the elevation asin(z / r), the
        /// range r and the range rate r · v / r (#997), positive when the target recedes.
        /// </summary>
        /// <param name="epoch">The epoch.</param>
        /// <param name="target">The target.</param>
        /// <param name="aberration">The aberration correction of the state read; <see cref="Aberration.None"/>, geometric, by default (the default aberration of the readers, #1012).</param>
        /// <returns>The azimuth and the elevation (rad), the range (m) and the range rate (m/s).</returns>
        /// <remarks>
        /// The range rate is the component along the line of sight of the velocity read, the same in any frame (a rotating
        /// frame adds ω × r, normal to r): with a light-time correction, the rate of the apparent range, as SPICE's velocity
        /// of an apparent state is the rate of its apparent position. Before #997 the velocity read was dropped and the
        /// coordinates had no range rate; the azimuth, the elevation and the range are unchanged, bit for bit. The range
        /// and the range rate are those of <see cref="GetTopocentricState"/> for the same read, bit for bit. At a range
        /// of 0 the elevation and the range rate are NaN and the azimuth 0.
        /// </remarks>
        public Horizontal GetHorizontalCoordinates(in Time epoch, ILocalizable target, Aberration aberration = Aberration.None)
        {
            var state = target.GetEphemeris(epoch, this, Frame, aberration);
            var position = state.Position;

            var az = -System.Math.Atan2(position.Y, position.X);
            if (az < 0)
            {
                az += Constants.TwoPi;
            }

            var range = position.Magnitude();
            var el = System.Math.Asin(position.Z / range);

            return new Horizontal(az, el, range, TopocentricState.RangeRateOf(position, state.Velocity, range), epoch);
        }

        /// <summary>
        /// The state of <paramref name="target"/> seen from the site at <paramref name="epoch"/>, corrected by
        /// <paramref name="aberration"/>, on the topocentric <paramref name="axes"/>: East-North-Up by default,
        /// North-East-Down, or the site frame's North-West-Up (#997).
        /// </summary>
        /// <param name="epoch">The epoch.</param>
        /// <param name="target">The target.</param>
        /// <param name="aberration">The aberration correction of the state read, none by default.</param>
        /// <param name="axes">The axes of the state, East-North-Up by default.</param>
        /// <returns>The position (m) and the velocity (m/s) of the target relative to the site on the axes, with its range
        /// and range rate.</returns>
        /// <remarks>
        /// The read of <c>target.GetEphemeris(epoch, site, site.Frame, aberration)</c>, its components permuted and negated,
        /// nothing rounded: East-North-Up (−y, x, z), North-East-Down (x, −y, −z) of the site frame's (x north, y west, z
        /// zenith). The velocity is relative to the site frame, which turns with the body, as SPICE's state in a topocentric
        /// frame. The zenith and the north are those of the site frame: for a site from coordinates the geodetic normal at
        /// <see cref="Planetodetic"/> on its datum (<see cref="Coordinates.Planetodetic.Datum"/>, #995) and the north of its
        /// longitude, at a pole too; for a site of the kernels the frame the
        /// loaded kernels define for it (<c>DSS-13_TOPO</c>), or the frame of its J2000 coordinates when none does
        /// (<see cref="SiteFrame"/>).
        /// </remarks>
        /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="axes"/> is not a value of <see cref="TopocentricAxes"/>.</exception>
        public TopocentricState GetTopocentricState(in Time epoch, ILocalizable target, Aberration aberration = Aberration.None,
            TopocentricAxes axes = TopocentricAxes.EastNorthUp)
        {
            ArgumentNullException.ThrowIfNull(target);
            if (!Enum.IsDefined(axes)) throw new ArgumentOutOfRangeException(nameof(axes), axes, "Unknown topocentric axes.");
            var state = target.GetEphemeris(epoch, this, Frame, aberration);
            return new TopocentricState(epoch, axes, state.Position, state.Velocity);
        }

        /// <summary>
        /// The geometric state of the site seen from <paramref name="observer"/> in ICRF at <paramref name="epoch"/>: the read
        /// of <see cref="GetEphemeris(in Time, ILocalizable, Frame, Aberration)"/> with <see cref="Frames.Frame.ICRF"/> and
        /// <see cref="Aberration.None"/>, bit for bit (R20 of #668).
        /// </summary>
        /// <param name="epoch">The epoch of the state.</param>
        /// <param name="observer">The origin of the state.</param>
        /// <returns>The state vector of the site relative to <paramref name="observer"/>, in ICRF, without correction.</returns>
        public StateVector GetEphemeris(in Time epoch, ILocalizable observer)
        {
            return GetEphemeris(epoch, observer, Frames.Frame.ICRF, Aberration.None);
        }

        /// <summary>
        /// The geometric states of the site seen from <paramref name="observer"/> in ICRF every <paramref name="stepSize"/>
        /// over <paramref name="searchWindow"/>: the read of
        /// <see cref="GetEphemeris(in Window, ILocalizable, Frame, in TimeSpan, Aberration)"/> with <see cref="Frames.Frame.ICRF"/>
        /// and <see cref="Aberration.None"/>, bit for bit (R20 of #668).
        /// </summary>
        /// <param name="searchWindow">The window of the states.</param>
        /// <param name="observer">The origin of the states.</param>
        /// <param name="stepSize">The step between two states, from the start of the window.</param>
        /// <returns>The state vectors of the site relative to <paramref name="observer"/>, in ICRF, without correction.</returns>
        public IEnumerable<StateVector> GetEphemeris(in Window searchWindow, ILocalizable observer, in TimeSpan stepSize)
        {
            return GetEphemeris(searchWindow, observer, Frames.Frame.ICRF, stepSize, Aberration.None);
        }

        /// <summary>
        /// Get site ephemeris
        /// </summary>
        /// <param name="searchWindow"></param>
        /// <param name="observer"></param>
        /// <param name="frame"></param>
        /// <param name="aberration">The aberration correction of the read; <see cref="Aberration.None"/>, geometric, by default (the default aberration of the readers, #1012).</param>
        /// <param name="stepSize">The step between two states, positive: the points of <see cref="Window.Sample"/>, from the
        /// start up to the end.</param>
        /// <returns></returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="stepSize"/> is zero or negative (R11 of #668: before
        /// 11.0.0 a zero step read without end).</exception>
        public IEnumerable<StateVector> GetEphemeris(in Window searchWindow, ILocalizable observer, Frame frame, in TimeSpan stepSize,
            Aberration aberration = Aberration.None)
        {
            CelestialItem.RequirePositiveEphemerisStep(stepSize);
            var ephemeris = new List<StateVector>();
            foreach (var epoch in searchWindow.Sample(stepSize))
            {
                ephemeris.Add(GetEphemeris(epoch, observer, frame, aberration));
            }

            return ephemeris;
        }

        /// <summary>
        /// Computes the geometric state relative to a reference body.
        /// Kernel sites use SPICE; custom sites use body-fixed→ICRF + chain.
        /// </summary>
        public StateVector GetGeometricStateRelativeTo(in Time epoch, CelestialItem referenceBody)
        {
            if (_isFromKernel)
            {
                return _dataProvider.GetEphemeris(epoch, this, referenceBody, Frames.Frame.ICRF, Aberration.None);
            }

            // Custom site: body-fixed → ICRF
            var siteOnBody = new StateVector(
                Planetodetic.ToCartesianCoordinates(CelestialBody),
                Vector3.Zero, CelestialBody, epoch, CelestialBody.Frame)
                .ToFrame(Frames.Frame.ICRF).ToStateVector();

            if (referenceBody.NaifId == CelestialBody.NaifId)
                return siteOnBody;

            var bodyFromRef = CelestialBody.GetGeometricStateRelativeTo(epoch, referenceBody);
            return new StateVector(
                bodyFromRef.Position + siteOnBody.Position,
                bodyFromRef.Velocity + siteOnBody.Velocity,
                referenceBody, epoch, Frames.Frame.ICRF);
        }

        /// <summary>
        /// The state of the site seen from <paramref name="observer"/> in <paramref name="frame"/>, corrected by
        /// <paramref name="aberration"/>: a site of the kernels seen from a body, a barycenter or a spacecraft of the
        /// kernels, by SPICE (<c>spkezr_c</c>); otherwise relative to the site's body, as CSPICE's <c>spkcpt_c</c> corrects
        /// a site given by its coordinates (the site itself at t ∓ lt, the light time of <c>spkltc</c>, the stellar
        /// aberration of <c>stelab</c> and <c>stlabx</c>, a non-inertial frame at the epoch of its centre;
        /// <see cref="CelestialItem.ApparentStateFromReferenceBody"/>).
        /// </summary>
        /// <remarks>
        /// A site given by its coordinates seen from an observer of the kernels with a correction other than
        /// <see cref="Aberration.None"/> is corrected as <c>spkcpt_c</c> corrects it, the observer its own body included
        /// (#489). Before 11.0.0 the correction was that of the observer seen from the site's body
        /// (<see cref="OrbitalParameters.OrbitalParameters.RelativeTo"/>), the site never moved back in time: 82.7 km
        /// from <c>spkcpt_c</c> seen from the Moon with LT, about 15000 km from the Sun, and the geometric state seen from
        /// its own body (640 m with LT). Without correction, the geometric state is unchanged, bit for bit.
        /// </remarks>
        public StateVector GetEphemeris(in Time epoch, ILocalizable observer, Frame frame, Aberration aberration = Aberration.None)
        {
            // For SPICE-backed CelestialItem observers (planets, moons, barycenters, kernel-backed spacecraft)
            if (observer is CelestialItem && observer.IsSpiceBacked)
            {
                if (_isFromKernel)
                {
                    return _dataProvider.GetEphemeris(epoch, this, observer, frame, aberration);
                }

                if (aberration == Aberration.None)
                {
                    // Custom site, geometric: body-fixed computation with RelativeTo for observer change
                    var siteInFrame = new StateVector(
                        Planetodetic.ToCartesianCoordinates(CelestialBody),
                        Vector3.Zero, CelestialBody, epoch, CelestialBody.Frame).ToFrame(frame).ToStateVector();
                    return siteInFrame.RelativeTo(observer, Aberration.None);
                }
            }

            // Reference-body approach: non-SPICE observers (Spacecraft, other Sites), and a custom site corrected for any
            // observer (#489)
            return CelestialItem.ApparentStateFromReferenceBody(this, epoch, observer, frame, aberration, CelestialBody);
        }

        /// <summary>
        /// Compute angular separation from site
        /// </summary>
        /// <param name="epoch"></param>
        /// <param name="target1"></param>
        /// <param name="target2"></param>
        /// <param name="aberration">The aberration correction of the read; <see cref="Aberration.None"/>, geometric, by default (the default aberration of the readers, #1012).</param>
        /// <returns></returns>
        public double AngularSeparation(in Time epoch, ILocalizable target1, ILocalizable target2, Aberration aberration = Aberration.None)
        {
            var target1Position = target1.GetEphemeris(epoch, this, Frames.Frame.ICRF, aberration).Position;
            var target2Position = target2.GetEphemeris(epoch, this, Frames.Frame.ICRF, aberration).Position;
            return target1Position.Angle(target2Position);
        }


        /// <summary>
        /// Whether CSPICE runs a search of this site, the target, seen from <paramref name="observer"/>: the site and the
        /// observer from the kernels, the observer a spacecraft (the routing of the searches on the observer, R15 of #668,
        /// lot L6).
        /// </summary>
        internal bool SearchesOnSpice(ILocalizable observer) =>
            IsSpiceBacked && observer is CelestialItem item && item.IsSpiceBacked && item.IsSpacecraft;

        /// <summary>
        /// The windows where the illumination angle of <paramref name="source"/> at the site satisfies the relation: the
        /// incidence, the angle between the direction of the source and the normal to the ellipsoid of the body at
        /// <see cref="Planetodetic"/> (R15 of #668, lot L6, decided by S. Guillet, 2026-11-19), the geodetic normal, zenith of
        /// the site's frame: the library's search (<see cref="GeometryFinder"/>) on <see cref="IlluminationIncidence"/>,
        /// whatever the site (#654, D9 of #850, decided by S. Guillet, 2026-12-02).
        /// </summary>
        /// <remarks>
        /// Before #654 a site from the kernels went to CSPICE's <c>gfilum_c</c>, which takes the normal of <c>surfnm_c</c>
        /// at the point, documented for a point on the ellipsoid: above it that normal is tilted from the geodetic normal by
        /// atan(k tan φ) − φ, k = (N (1 − e²) + h) / ((1 − e²) (N + h)), 0.110″ at DSS-13 (1070.85 m), about 0.1″ per km at
        /// mid-latitudes, 0 at the equator, and the windows of a site from the kernels were up to 34.0 ms (DSS-13) and 1.6 s
        /// (100 km, 60°) from those of the same site built from its coordinates.
        /// <see cref="SpiceApi.FindWindowsOnIlluminationConstraint"/> keeps <c>gfilum_c</c>.
        /// The emission and phase angles are angles at the point towards an observer, which this search does not take: they
        /// throw (#682). With an observer, search them with <see cref="SpiceApi.FindWindowsOnIlluminationConstraint"/>
        /// (objects of the kernels) or with <see cref="GeometryFinder.FindWindows(Window, Func{Time, double}, RelationalOperator, double, WindowSearchOptions)"/>
        /// on <see cref="IlluminationEmission"/> or <see cref="IlluminationPhase"/>.
        /// </remarks>
        /// <param name="window">The search window.</param>
        /// <param name="angle">The angle: <see cref="IlluminationAngle.Incidence"/>.</param>
        /// <param name="relationalOperator">The relation.</param>
        /// <param name="value">The angle, rad; ignored by the extremes.</param>
        /// <param name="source">The source of the illumination, the Sun for the day.</param>
        /// <param name="options">The step (required), the aberration, the convergence tolerance and the adjustment value.</param>
        /// <returns>The windows, in time order, labelled in the scale of the search window's start (<see cref="Body.WindowSearches"/>).</returns>
        /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="angle"/> is <see cref="IlluminationAngle.Emission"/> or
        /// <see cref="IlluminationAngle.Phase"/>; the step is not given, an adjustment value is given with a relation other
        /// than an absolute extreme (<c>options</c>).</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="angle"/> is none of the values of
        /// <see cref="IlluminationAngle"/>; with a comparison operator, <paramref name="value"/> is outside [0, π], or NaN: the
        /// angles are in radians (R11 of #668).</exception>
        /// <exception cref="InvalidOperationException">The source or the orientation of the body cannot be read at an epoch
        /// of the search (<see cref="Exceptions.SpiceException"/> with SPICE's message on the kernels).</exception>
        public IReadOnlyList<Window> FindIlluminationWindows(in Window window, IlluminationAngle angle, RelationalOperator relationalOperator, double value,
            ILocalizable source, WindowSearchOptions options = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (angle is IlluminationAngle.Emission or IlluminationAngle.Phase)
            {
                throw new ArgumentException(
                    $"The {angle} angle of {Name} is measured towards an observer, which this search does not take (it would be the site itself, where the angle is undefined). Search it with SpiceApi.FindWindowsOnIlluminationConstraint and the observer's NAIF id, or with GeometryFinder.FindWindows on IlluminationEmission or IlluminationPhase with an observer.",
                    nameof(angle));
            }

            if (angle != IlluminationAngle.Incidence)
            {
                throw new ArgumentOutOfRangeException(nameof(angle), angle, null);
            }

            GeometryFinder.CheckIlluminationThreshold(relationalOperator, value);
            options ??= WindowSearchOptions.Default;
            WindowSearchSettings.RejectDatum(options, "the illumination search (the normal of a site is that of its own coordinates)");
            WindowSearchSettings.CheckAdjustValue(options, relationalOperator);
            var step = WindowSearchSettings.RequireStep(options.Step, nameof(WindowSearchOptions));
            var aberration = options.Aberration ?? Aberration.None;
            // The library's search of the incidence from the geodetic normal, whatever the site (#654: gfilum_c searched a
            // site of the kernels before, with the normal of surfnm_c at its point, tilted from it above the ellipsoid)
            return WindowSearchSettings.InScaleOf(GeometryFinder.Find(window, date => IlluminationIncidence(date, source, aberration), relationalOperator,
                value, options.AdjustValue ?? 0.0, step, GeometryFinder.ToleranceOf(options.ConvergenceTolerance)), window);
        }

        /// <summary>
        /// The windows where a horizontal coordinate of <paramref name="target"/> seen from the site, in its topocentric
        /// frame, satisfies the relation, as <see cref="GetHorizontalCoordinates"/> gives it (R15 of #668, lot L6, choice
        /// 3, decided by S. Guillet, 2026-11-19): the elevation is the declination in <see cref="Frame"/>, the range its
        /// range, and the azimuth, −atan2(y, x) in [0, 2π), 2π minus the right ascension, its relation mirrored (a
        /// threshold of 0, the north, the right ascension 0 with the same relation). The library searches
        /// (<see cref="GeometryFinder"/>), whatever the target: the coordinate search of
        /// <see cref="WindowSearches.FindCoordinateWindows"/> with the site as observer.
        /// </summary>
        /// <param name="window">The search window.</param>
        /// <param name="target">The target.</param>
        /// <param name="coordinate">The horizontal coordinate.</param>
        /// <param name="relationalOperator">The relation.</param>
        /// <param name="value">The value, rad or m; ignored by the extremes.</param>
        /// <param name="options">The step (required), the aberration, the convergence tolerance and the adjustment value.</param>
        /// <returns>The windows, in time order, labelled in the scale of the search window's start (<see cref="Body.WindowSearches"/>).</returns>
        /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">With a comparison operator, an azimuth outside [0, 2π] or an
        /// elevation outside [−π/2, π/2], or NaN: the angles are in radians (R11 of #668).</exception>
        /// <exception cref="ArgumentException">The step is not given, or an adjustment value is given with a relation other
        /// than an absolute extreme (<c>options</c>).</exception>
        public IReadOnlyList<Window> FindHorizontalWindows(in Window window, ILocalizable target, HorizontalCoordinate coordinate,
            RelationalOperator relationalOperator, double value, WindowSearchOptions options = null)
        {
            WindowSearchSettings.RejectDatum(options, "the horizontal search");
            bool extreme = GeometryFinder.IsExtremeOperator(relationalOperator);
            switch (coordinate)
            {
                case HorizontalCoordinate.Elevation:
                    if (!extreme) GeometryFinder.CheckAngle(value, -Constants.HalfPi, Constants.HalfPi, "[−π/2, π/2]", "elevation threshold", nameof(value));
                    return this.FindCoordinateWindows(window, target, Frame, CoordinateSystem.RaDec, Coordinate.Declination, relationalOperator, value, options);
                case HorizontalCoordinate.Range:
                    return this.FindCoordinateWindows(window, target, Frame, CoordinateSystem.RaDec, Coordinate.Range, relationalOperator, value, options);
                case HorizontalCoordinate.Azimuth:
                    if (!extreme) GeometryFinder.CheckAngle(value, 0.0, Constants.TwoPi, "[0, 2π]", "azimuth threshold", nameof(value));
                    // az = 2π − ra for ra > 0, az = 0 for ra = 0: a relation to 0 is the same relation of ra to 0
                    bool north = !extreme && value == 0.0;
                    return this.FindCoordinateWindows(window, target, Frame, CoordinateSystem.RaDec, Coordinate.RightAscension,
                        north ? relationalOperator : Mirrored(relationalOperator), north ? 0.0 : Constants.TwoPi - value, options);
                default:
                    throw new ArgumentOutOfRangeException(nameof(coordinate), coordinate, null);
            }
        }

        // The relation of the right ascension to 2π minus a value, of the azimuth to the value
        private static RelationalOperator Mirrored(RelationalOperator relationalOperator) => relationalOperator switch
        {
            RelationalOperator.GreaterThan => RelationalOperator.LessThan,
            RelationalOperator.LessThan => RelationalOperator.GreaterThan,
            RelationalOperator.GreaterThanOrEqual => RelationalOperator.LessThanOrEqual,
            RelationalOperator.LessThanOrEqual => RelationalOperator.GreaterThanOrEqual,
            RelationalOperator.AbsoluteMin => RelationalOperator.AbsoluteMax,
            RelationalOperator.AbsoluteMax => RelationalOperator.AbsoluteMin,
            RelationalOperator.LocalMin => RelationalOperator.LocalMax,
            RelationalOperator.LocalMax => RelationalOperator.LocalMin,
            _ => relationalOperator
        };

        /// <summary>
        /// The emission angle at the site: the angle between the direction of <paramref name="observer"/> and the normal to
        /// the ellipsoid of the body at <see cref="Planetodetic"/>, the geodetic normal (#654). CSPICE's <c>gfilum_c</c>, at a
        /// point above the ellipsoid, takes the normal of <c>surfnm_c</c> there, tilted from it (0.110″ at DSS-13).
        /// </summary>
        /// <param name="epoch">The epoch.</param>
        /// <param name="observer">The observer.</param>
        /// <param name="aberration">The aberration correction of the direction; <see cref="Aberration.None"/>, geometric, by default (the default aberration of the readers, #1012).</param>
        /// <returns>The emission angle, rad.</returns>
        /// <remarks>
        /// For a site from coordinates the normal is the Z axis of <see cref="Frame"/>. A site from the kernels whose frame
        /// kernel is loaded has the kernel frame (#690), whose zenith departs from that normal (7.8e-8 rad for DSS-13): the
        /// angle keeps the normal at <see cref="Planetodetic"/>, so that it agrees with the illumination searches.
        /// </remarks>
        public double IlluminationEmission(Time epoch, ILocalizable observer, Aberration aberration = Aberration.None)
        {
            return observer.GetEphemeris(epoch, this, Frames.Frame.ICRF, aberration).Position.Angle(EllipsoidNormalInIcrf(epoch));
        }

        /// <summary>
        /// The incidence angle at the site: the angle between the direction of <paramref name="illuminationSource"/> and the
        /// normal to the ellipsoid of the body at <see cref="Planetodetic"/>, the geodetic normal, the quantity of
        /// <see cref="FindIlluminationWindows"/> and <see cref="FindDayWindows"/> for every site (#654).
        /// </summary>
        /// <param name="epoch">The epoch.</param>
        /// <param name="illuminationSource">The source of illumination.</param>
        /// <param name="aberration">The aberration correction of the direction; <see cref="Aberration.None"/>, geometric, by default (the default aberration of the readers, #1012).</param>
        /// <returns>The incidence angle, rad.</returns>
        /// <remarks>As <see cref="IlluminationEmission"/>: the normal at <see cref="Planetodetic"/>, the Z axis of
        /// <see cref="Frame"/> for a site from coordinates (#690).</remarks>
        public double IlluminationIncidence(Time epoch, ILocalizable illuminationSource, Aberration aberration = Aberration.None)
        {
            var illuminationPosition = illuminationSource.GetEphemeris(epoch, this, Frames.Frame.ICRF, aberration).Position;
            return EllipsoidNormalInIcrf(epoch).Angle(illuminationPosition);
        }

        // The normal to the ellipsoid of the body at the planetodetic coordinates of the site, fixed in the frame of the body,
        // in ICRF at the epoch
        private Vector3 EllipsoidNormalInIcrf(in Time date)
        {
            double cosLatitude = System.Math.Cos(Planetodetic.Latitude);
            var normal = new Vector3(cosLatitude * System.Math.Cos(Planetodetic.Longitude), cosLatitude * System.Math.Sin(Planetodetic.Longitude),
                System.Math.Sin(Planetodetic.Latitude));
            return normal.Rotate(BodyFixedFrame.ToFrame(Frames.Frame.ICRF, date).Rotation);
        }

        /// <summary>
        /// Get illumination phase angle
        /// </summary>
        /// <param name="epoch"></param>
        /// <param name="illuminationSource"></param>
        /// <param name="observer"></param>
        /// <param name="aberration">The aberration correction of the read; <see cref="Aberration.None"/>, geometric, by default (the default aberration of the readers, #1012).</param>
        /// <returns></returns>
        public double IlluminationPhase(Time epoch, ILocalizable illuminationSource, ILocalizable observer, Aberration aberration = Aberration.None)
        {
            var illuminationPosition = illuminationSource.GetEphemeris(epoch, this, Frames.Frame.ICRF, aberration).Position;
            return observer.GetEphemeris(epoch, this, Frames.Frame.ICRF, aberration).Position.Angle(illuminationPosition);
        }

        /// <summary>
        /// The planetocentric coordinates of the site seen from <paramref name="target"/> in the body-fixed frame of the
        /// target: the longitude and latitude of the sub-site point and the distance to the target's centre, CSPICE
        /// <c>reclat_c</c> of the position the site reads from the target (<see cref="Planetocentric"/>, #777: (0, 0, 0) at
        /// the centre, the longitude 0 on the polar axis).
        /// </summary>
        /// <param name="target">The body below the site, whose frame the coordinates take.</param>
        /// <param name="epoch">The epoch of the read.</param>
        /// <param name="aberration">The aberration correction of the read.</param>
        /// <returns>The longitude and planetocentric latitude (rad) and the distance to the target's centre (m).</returns>
        /// <remarks>
        /// <para>
        /// The coordinates of the site, those of SPICE's <c>INTERCEPT/ELLIPSOID</c> point; for the geodetic point,
        /// <c>NEAR POINT/ELLIPSOID</c>, and the point itself, use the extension
        /// <see cref="Body.SurfacePoints.SubObserverPoint(ILocalizable, CelestialBody, in Time, Body.SubPointMethod, Aberration, Coordinates.ReferenceEllipsoid)"/>
        /// (#996). With a correction the read is the site seen from the target, at the light time from its centre, not
        /// <c>subpnt_c</c>'s; without correction the same point.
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
        /// Writes the frame kernel of the topocentric frame of the site (<see cref="SiteFrame.Write"/>): the frame of
        /// <see cref="Planetodetic"/>, or for a site from the kernels whose frame id the loaded kernels define, that kernel
        /// frame under its kernel name (#690). Synchronous since 11.0.0, <c>WriteFrameAsync</c> before (decision 78 of #668,
        /// decided by S. Guillet, 2026-11-23).
        /// A file it replaces is unloaded first, under every name SPICE holds it by (a meta-kernel's included), and the new file is left unloaded, as the SPK and CK writers do (#799(c), decision 103 of #668, decided by S. Guillet, 2026-11-25).
        /// </summary>
        /// <param name="outputFile">The frame kernel to write.</param>
        /// <exception cref="InvalidOperationException">See <see cref="SiteFrame.Write"/>; nothing is written.</exception>
        /// <exception cref="Exceptions.SpiceException">The file it replaces is loaded and its unload fails (SPICE's error): the
        /// file is kept as it was and nothing is written (#799(c), decision 103 of #668).</exception>
        public void WriteFrame(FileInfo outputFile)
        {
            Frame.Write(outputFile);
        }

        /// <summary>
        /// Writes the states of the site relative to its body, in the body's frame, every minute of the window, as an SPK
        /// through the native writer (<see cref="SpiceApi.WriteEphemeris"/>).
        /// </summary>
        /// <remarks>The SPK is in the frame of the body's data, a frame SPICE knows (ITRF93 for the Earth with the kernels;
        /// #994, G, decided by S. Guillet, 2026-12-17): for a site from coordinates of an Earth whose frame is the ITRS of the
        /// Earth orientation parameters, the constant position in the ITRS is written as it is under the name ITRF93, so that
        /// SPICE reads the site within the rotation between the two frames, about 27 cm at most. A site from the kernels is
        /// read in the frame of the body's data whatever the setting. Without the setting the file is the same as
        /// before, byte for byte.</remarks>
        /// <param name="window">The window, sampled every minute from its start.</param>
        /// <param name="outputFile">The SPK to write; a file it replaces that <see cref="SpiceApi.LoadKernels(FileSystemInfo)"/> loaded is
        /// unloaded first, and the new one is left unloaded (#706).</param>
        /// <exception cref="ArgumentException">The window gives fewer than three states (shorter than two minutes): the
        /// native writer writes three or more. The exception names <c>stateVectors</c>, the parameter of
        /// <see cref="SpiceApi.WriteEphemeris"/> (#706: before, a C++ exception crossed P/Invoke and ended the process). See
        /// <see cref="SpiceApi.WriteEphemeris"/> for the others.</exception>
        public void WriteEphemeris(Window window, FileInfo outputFile)
        {
            var dataFrame = CelestialBody.DataFrame;
            var ephemeris = GetEphemeris(window, CelestialBody, BodyFixedFrame, TimeSpan.FromMinutes(1.0), Aberration.None);
            // A frame SPICE knows (#994, G): the states of a site from coordinates in the ITRS, written as they are under the
            // name of the frame of the body's data (ITRF93), the rotation between the two (27 cm at most) not applied
            SpiceApi.Instance.WriteEphemeris(outputFile, NaifId, ephemeris
                .Select(x => x.Frame == dataFrame
                    ? x
                    : new StateVector(x.Position, x.Velocity, x.Observer, x.Epoch, dataFrame))
                .ToArray());
        }

        /// <summary>
        /// The windows where the Sun's incidence at the site is below 90° plus the twilight angle, with light time and
        /// stellar aberration, sampled every minute: <see cref="FindIlluminationWindows"/>, its windows labelled in the scale
        /// of the search window's start (R15 of #668, lot L6; TDB on the path of <c>gfilum_c</c> before).
        /// </summary>
        /// <remarks>The library's search (<see cref="GeometryFinder"/>) whatever the site (#654; <c>gfilum_c</c> for a site
        /// of the kernels before, 4.1 to 4.8 ms off at DSS-13), so the day is the Sun above −twilight in elevation
        /// (<see cref="FindHorizontalWindows"/>): the same condition for a site from coordinates, within the tilt of the
        /// zenith of a kernel frame for a site from the kernels (7.8e-8 rad for DSS-13_TOPO, #690); a day or a night shorter
        /// than the minute (the Sun grazing the twilight angle) is found as an extreme of the incidence between two samples
        /// (#678).</remarks>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="twilight"/> is outside [−π/2, π/2], or NaN: the angles are in radians (R11 of #668, lot L6).</exception>
        /// <exception cref="InvalidOperationException">The Sun or the orientation of the body cannot be read at an epoch of
        /// the search (<see cref="Exceptions.SpiceException"/> with SPICE's message on the kernels: a body or an epoch without
        /// ephemeris data, an epoch outside the coverage of the frame data).</exception>
        public IReadOnlyList<Window> FindDayWindows(in Window searchWindow, double twilight)
        {
            GeometryFinder.CheckAngle(twilight, -Constants.HalfPi, Constants.HalfPi, "[−π/2, π/2]", "twilight", nameof(twilight));
            return FindIlluminationWindows(searchWindow, IlluminationAngle.Incidence, RelationalOperator.LessThan, Constants.HalfPi + twilight, Stars.SunBody,
                new WindowSearchOptions { Step = TimeSpan.FromMinutes(1.0), Aberration = Aberration.LtS });
        }

        #region operators

        public bool Equals(Site other)
        {
            if (ReferenceEquals(null, other)) return false;
            if (ReferenceEquals(this, other)) return true;
            return NaifId == other.NaifId;
        }

        public override bool Equals(object obj)
        {
            if (ReferenceEquals(null, obj)) return false;
            if (ReferenceEquals(this, obj)) return true;
            return obj.GetType() == this.GetType() && Equals((Site)obj);
        }


        public override int GetHashCode()
        {
            return NaifId;
        }

        public static bool operator ==(Site left, Site right)
        {
            return Equals(left, right);
        }

        public static bool operator !=(Site left, Site right)
        {
            return !Equals(left, right);
        }

        #endregion
    }
}