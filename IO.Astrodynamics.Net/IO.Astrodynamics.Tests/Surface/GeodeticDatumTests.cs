// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Surface;

/// <summary>
/// The datum of the sites and of the geodetic searches (#995). Expected values: the 17 DSN stations of
/// <c>earth_topo_201023.tf</c>, whose comments give their planetodetic coordinates on the WGS84 spheroid, against the station
/// SPK <c>earthstns_itrf93_201023.bsp</c> at 2020-10-23 TDB (<c>tools/geodetic_reference/datum_ref.c</c>: 2.85e-6 m on
/// WGS84, 0.405 m on the PCK ellipsoid); CSPICE <c>gfposc_c</c> GEODETIC ALTITUDE with <c>BODY399_RADII</c> and
/// <c>BODY301_RADII</c> of the kernels and of the datum put in the pool by <c>pdpool_c</c>
/// (<c>tools/geodetic_reference/datum_test_ref.c</c>, <c>Data/GeodeticReference/datum_test_reference.txt</c>).
/// </summary>
public class GeodeticDatumTests
{
    private const string ReferenceFile = "Data/GeodeticReference/datum_test_reference.txt";
    private const string TopocentricKernel = "Data/SolarSystem/earth_topo_201023.tf";
    private static readonly TimeSystem.Time TopoEpoch = new(2020, 10, 23, 0, 0, 0, TimeScale.TDB);

    // Measured on Linux and .NET 10, 2026-12-17, twice the worst rounded up, to be confirmed on the three platforms of CI:
    // a DSN station from its WGS84 coordinates 2.85e-6 m from its SPK position (datum_ref.c: the rounding of the published
    // polar radius); a window end of the library's search against gfposc_c on the same datum 3e-7 s (the Moon from the
    // Earth) and 5e-7 s (LRO from the Moon), the convergence tolerance 1 µs of both
    private const double StationTolerance = 6.0e-6;
    private const double ManagedSearchTolerance = 2.0e-6;

    private readonly ITestOutputHelper _output;

    public GeodeticDatumTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static CelestialBody Earth => new(PlanetsAndMoons.Earth, Frames.Frame.ICRF, TopoEpoch);

    // The stations of the comments of earth_topo_201023.tf: name, longitude, latitude (deg) and altitude (km) on WGS84
    private static IEnumerable<(string Name, double Longitude, double Latitude, double Altitude)> PublishedStations()
    {
        string name = null;
        double? lon = null, lat = null;
        foreach (var raw in File.ReadLines(TopocentricKernel))
        {
            var line = raw.Trim();
            if (line.StartsWith("Topocentric frame ") && line.EndsWith("_TOPO"))
            {
                name = line["Topocentric frame ".Length..^"_TOPO".Length];
            }
            else if (line.StartsWith("Longitude (deg):"))
            {
                lon = double.Parse(line["Longitude (deg):".Length..], CultureInfo.InvariantCulture);
            }
            else if (line.StartsWith("Latitude  (deg):"))
            {
                lat = double.Parse(line["Latitude  (deg):".Length..], CultureInfo.InvariantCulture);
            }
            else if (line.StartsWith("Altitude   (km):") && name != null && lon.HasValue && lat.HasValue)
            {
                yield return (name, lon.Value, lat.Value, double.Parse(line["Altitude   (km):".Length..], CultureInfo.InvariantCulture));
                lon = lat = null;
            }
        }
    }

    [Fact]
    public void DsnStations_FromTheirWgs84Coordinates_AreAtTheirSpkPositions()
    {
        var earth = Earth;
        var stations = PublishedStations().ToArray();
        Assert.Equal(17, stations.Length);
        double worstWgs84 = 0.0, bestPck = double.MaxValue, worstPck = 0.0;
        foreach (var (name, longitude, latitude, altitude) in stations)
        {
            int id = int.Parse(name["DSS-".Length..], CultureInfo.InvariantCulture);
            var kernelSite = new Site(id, name, earth);
            var expected = kernelSite.GetEphemeris(TopoEpoch, earth, earth.Frame, Aberration.None).Position;
            var gps = new Site(900 + id, name + "-WGS84", earth,
                new Planetodetic(longitude * IO.Astrodynamics.Constants.Deg2Rad, latitude * IO.Astrodynamics.Constants.Deg2Rad, altitude * 1000.0, ReferenceEllipsoid.Wgs84));
            var onPck = new Site(950 - id, name + "-PCK", earth,
                new Planetodetic(longitude * IO.Astrodynamics.Constants.Deg2Rad, latitude * IO.Astrodynamics.Constants.Deg2Rad, altitude * 1000.0, ReferenceEllipsoid.Of(earth)));
            // Coordinates without a datum are on the Earth's geodetic datum, WGS84: GPS coordinates need none
            var plain = new Site(1000 + id, name + "-PLAIN", earth,
                new Planetodetic(longitude * IO.Astrodynamics.Constants.Deg2Rad, latitude * IO.Astrodynamics.Constants.Deg2Rad, altitude * 1000.0));
            double dWgs84 = (gps.GetEphemeris(TopoEpoch, earth, earth.Frame, Aberration.None).Position - expected).Magnitude();
            double dPck = (onPck.GetEphemeris(TopoEpoch, earth, earth.Frame, Aberration.None).Position - expected).Magnitude();
            worstWgs84 = System.Math.Max(worstWgs84, dWgs84);
            bestPck = System.Math.Min(bestPck, dPck);
            worstPck = System.Math.Max(worstPck, dPck);
            // The site carries the datum it was given; the frame depends on the longitude and latitude alone
            Assert.Same(ReferenceEllipsoid.Wgs84, gps.Planetodetic.Datum);
            Assert.Equal(ReferenceEllipsoid.Of(earth), onPck.Planetodetic.Datum);
            Assert.Same(ReferenceEllipsoid.Wgs84, plain.Planetodetic.Datum);
            Assert.Equal(gps.GetEphemeris(TopoEpoch, earth, earth.Frame, Aberration.None).Position, plain.GetEphemeris(TopoEpoch, earth, earth.Frame, Aberration.None).Position);
            Assert.Equal(gps.Frame.GetStateOrientationToIcrf(TopoEpoch).Rotation, onPck.Frame.GetStateOrientationToIcrf(TopoEpoch).Rotation);
        }

        _output.WriteLine(FormattableString.Invariant($"MEASURE #995 DSN stations from their WGS84 coordinates: {worstWgs84:E3} m; on the PCK ellipsoid {bestPck:F4} to {worstPck:F4} m"));
        Assert.True(worstWgs84 <= StationTolerance, $"WGS84 {worstWgs84:E3} m");
        Assert.InRange(bestPck, 0.404, 0.407);
        Assert.InRange(worstPck, 0.404, 0.407);
    }

    [Fact]
    public void KernelSite_GivesItsCoordinatesOnTheDatumAsked_AtTheSamePosition()
    {
        var earth = Earth;
        var onBody = new Site(GroundStations.Dss13, earth);
        var gps = new Site(GroundStations.Dss13, earth, ReferenceEllipsoid.Wgs84);
        var onShape = new Site(GroundStations.Dss13, earth, ReferenceEllipsoid.Of(earth));
        var viaCoordinates = new Site(13, "DSS-13", earth, new Planetodetic(double.NaN, double.NaN, double.NaN, ReferenceEllipsoid.Grs80));
        Assert.Same(earth.GeodeticDatum, onBody.Planetodetic.Datum);
        Assert.Same(ReferenceEllipsoid.Wgs84, onBody.Planetodetic.Datum);
        Assert.Equal(gps.Planetodetic, onBody.Planetodetic);
        Assert.Equal(ReferenceEllipsoid.Of(earth), onShape.Planetodetic.Datum);
        Assert.Same(ReferenceEllipsoid.Grs80, viaCoordinates.Planetodetic.Datum);
        Assert.True(viaCoordinates.IsSpiceBacked);
        Assert.Equal(onShape.GetEphemeris(TopoEpoch, earth, earth.Frame, Aberration.None).Position,
            gps.GetEphemeris(TopoEpoch, earth, earth.Frame, Aberration.None).Position);
        // One point read on two datums: the latitude 2.11e-9 rad apart at DSS-13 (datum_ref.c), the altitude about 0.405 m
        Assert.InRange(onShape.Planetodetic.Latitude - gps.Planetodetic.Latitude, 2.0e-9, 2.2e-9);
        Assert.InRange(onShape.Planetodetic.Altitude - gps.Planetodetic.Altitude, 0.404, 0.407);
        Assert.Equal(gps.Planetodetic, onShape.Planetodetic.ToDatum(ReferenceEllipsoid.Wgs84) with { }, new PlanetodeticComparer(1e-15, 2e-8));
    }

    private sealed class PlanetodeticComparer(double angle, double length) : IEqualityComparer<Planetodetic>
    {
        public bool Equals(Planetodetic x, Planetodetic y) => Equals(x.Datum, y.Datum) && System.Math.Abs(x.Longitude - y.Longitude) <= angle &&
                                                              System.Math.Abs(x.Latitude - y.Latitude) <= angle && System.Math.Abs(x.Altitude - y.Altitude) <= length;

        public int GetHashCode(Planetodetic obj) => 0;
    }

    [Fact]
    public void SiteFromCoordinatesWithoutDatum_IsStampedWithTheBodyDatum_Wgs84ForTheEarth_TheShapeOtherwise()
    {
        var earth = Earth;
        var given = new Planetodetic(0.5, 0.6, 100.0);
        var site = new Site(500, "PLAIN", earth, given);
        Assert.Same(ReferenceEllipsoid.Wgs84, earth.GeodeticDatum);
        Assert.Equal(given with { Datum = ReferenceEllipsoid.Wgs84 }, site.Planetodetic);
        var expected = given.ToPlanetocentric(ReferenceEllipsoid.Wgs84.Flattening, ReferenceEllipsoid.Wgs84.EquatorialRadius).ToCartesianCoordinates();
        Assert.Equal(expected, site.Planetodetic.ToCartesianCoordinates(earth));
        Assert.Equal(expected, given.ToCartesianCoordinates(earth));
        Assert.Equal(expected, site.GetEphemeris(TopoEpoch, earth, earth.Frame, Aberration.None).Position);
        // The body's radii, the results of before #995, given explicitly: 0.40 to 0.41 m from WGS84
        var onShape = new Site(501, "SHAPE", earth, given with { Datum = ReferenceEllipsoid.Of(earth) });
        var before = given.ToPlanetocentric(earth.Flattening, earth.EquatorialRadius).ToCartesianCoordinates();
        Assert.Equal(before, onShape.GetEphemeris(TopoEpoch, earth, earth.Frame, Aberration.None).Position);
        Assert.InRange((expected - before).Magnitude(), 0.400, 0.414);
        // Another body keeps its shape, bit for bit
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        Assert.Equal(ReferenceEllipsoid.Of(moon), moon.GeodeticDatum);
        var lunar = new Site(502, "LUNAR", moon, given);
        Assert.Equal(given.ToPlanetocentric(moon.Flattening, moon.EquatorialRadius).ToCartesianCoordinates(),
            lunar.GetEphemeris(TopoEpoch, moon, moon.Frame, Aberration.None).Position);
    }

    [Fact]
    public void ComputedCoordinatesWithoutDatum_AreOnTheBodyDatum_Wgs84ForTheEarth_TheShapeOtherwise()
    {
        var earth = Earth;
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        foreach (var (body, datum) in new[] { (earth, ReferenceEllipsoid.Wgs84), (moon, ReferenceEllipsoid.Of(moon)) })
        {
            var state = new IO.Astrodynamics.OrbitalParameters.StateVector(new Vector3(4.0e6, 3.0e6, 5.0e6), new Vector3(0.0, 1.0, 0.0), body, TopoEpoch, body.Frame);
            Assert.Equal(state.ToPlanetodetic(datum), state.ToPlanetodetic());
            var planetocentric = state.ToPlanetocentric();
            Assert.Equal(planetocentric.ToPlanetodetic(body, datum), planetocentric.ToPlanetodetic(body));
            var given = new Planetodetic(0.3, -0.4, 250.0);
            Assert.Equal(given.ToCartesianCoordinates(body), (given with { Datum = datum }).ToCartesianCoordinates(body));
        }

        // On the Earth's shape, the values of before #995, about 0.40 m higher above the smaller ellipsoid
        var earthState = new IO.Astrodynamics.OrbitalParameters.StateVector(new Vector3(6.4e6, 1.0e5, 2.0e5), new Vector3(0.0, 1.0, 0.0), earth, TopoEpoch, earth.Frame);
        Assert.InRange(earthState.ToPlanetodetic(ReferenceEllipsoid.Of(earth)).Altitude - earthState.ToPlanetodetic().Altitude, 0.400, 0.414);
    }

    private static IReadOnlyList<Window> Reference(string kind, string label) =>
        File.ReadLines(ReferenceFile).Select(l => l.Split(' ')).Where(f => f[0] == kind && f[1] == label)
            .Select(f => new Window(TimeSystem.Time.CreateTdb(double.Parse(f[2], CultureInfo.InvariantCulture)),
                TimeSystem.Time.CreateTdb(double.Parse(f[3], CultureInfo.InvariantCulture)))).ToArray();

    private double Worst(IReadOnlyList<Window> expected, IReadOnlyList<Window> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        double worst = 0.0;
        for (int i = 0; i < expected.Count; i++)
        {
            worst = System.Math.Max(worst, System.Math.Abs((actual[i].StartDate - expected[i].StartDate).TotalSeconds));
            worst = System.Math.Max(worst, System.Math.Abs((actual[i].EndDate - expected[i].EndDate).TotalSeconds));
        }

        return worst;
    }

    [Fact]
    public void ManagedGeodeticSearch_IsGfposcOnTheDatumAsked()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        var window = new Window(TimeSystem.Time.CreateTdb(662731200.0), TimeSystem.Time.CreateTdb(667828800.0));
        var options = new WindowSearchOptions { Step = TimeSpan.FromHours(6.0) };
        // The default about the Earth is WGS84, its geodetic datum, the library's search; the shape CSPICE's gfposc_c
        var byDefault = earth.FindCoordinateWindows(window, moon, earth.Frame, CoordinateSystem.Geodetic, Coordinate.Altitude, RelationalOperator.GreaterThan, 3.8e8, options);
        var onWgs84 = earth.FindCoordinateWindows(window, moon, earth.Frame, CoordinateSystem.Geodetic, Coordinate.Altitude, RelationalOperator.GreaterThan, 3.8e8,
            options with { Datum = ReferenceEllipsoid.Wgs84 });
        var onBody = earth.FindCoordinateWindows(window, moon, earth.Frame, CoordinateSystem.Geodetic, Coordinate.Altitude, RelationalOperator.GreaterThan, 3.8e8,
            options with { Datum = ReferenceEllipsoid.Of(earth) });
        LabelAssert.Equal(onWgs84, byDefault);
        double pck = Worst(Reference("alt", "pck"), onBody);
        double wgs84 = Worst(Reference("alt", "wgs84"), onWgs84);
        // The two datums move the crossings by about 10 ms: the search tells them apart
        double apart = Worst(Reference("alt", "pck"), onWgs84);
        _output.WriteLine(FormattableString.Invariant($"MEASURE #995 geodetic search against gfposc_c: PCK {pck:E3} s, WGS84 {wgs84:E3} s; WGS84 against the PCK windows {apart:E3} s"));
        Assert.True(pck <= ManagedSearchTolerance, $"PCK {pck:E3} s");
        Assert.True(wgs84 <= ManagedSearchTolerance, $"WGS84 {wgs84:E3} s");
        Assert.True(apart > 1000 * ManagedSearchTolerance, $"apart {apart:E3} s");
    }

    [Fact]
    public void GeodeticSearchWithADatum_ReadsThePositionInTheSearchFrame_FromAnyObserver()
    {
        // As gfposc_c given the WGS84 radii: the position of the target from the observer in the search frame, read on the
        // datum; a frame other than the body's (IAU_EARTH, 9 ms from ITRF93 on these crossings) and a site observer
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        var window = new Window(TimeSystem.Time.CreateTdb(662731200.0), TimeSystem.Time.CreateTdb(667828800.0));
        var options = new WindowSearchOptions { Step = TimeSpan.FromHours(6.0), Datum = ReferenceEllipsoid.Wgs84 };
        var iauEarth = new Frames.Frame("IAU_EARTH");
        var inIau = earth.FindCoordinateWindows(window, moon, iauEarth, CoordinateSystem.Geodetic, Coordinate.Altitude, RelationalOperator.GreaterThan, 3.8e8, options);
        var dss13 = new Site(GroundStations.Dss13, earth);
        var fromSite = dss13.FindCoordinateWindows(window, moon, earth.Frame, CoordinateSystem.Geodetic, Coordinate.Altitude, RelationalOperator.GreaterThan, 3.8e8, options);
        double iau = Worst(Reference("alt", "iau-wgs84"), inIau);
        double site = Worst(Reference("alt", "dss13-wgs84"), fromSite);
        _output.WriteLine(FormattableString.Invariant($"MEASURE #995 geodetic search with a datum against gfposc_c: IAU_EARTH {iau:E3} s, from DSS-13 {site:E3} s"));
        Assert.True(iau <= ManagedSearchTolerance, $"IAU_EARTH {iau:E3} s");
        Assert.True(site <= ManagedSearchTolerance, $"DSS-13 {site:E3} s");
        Assert.True(Worst(Reference("alt", "wgs84"), inIau) > 1000 * ManagedSearchTolerance);
    }

    [Fact]
    public void BodyWithoutRadii_HasNoDatum()
    {
        var body = new RadiiLessBody();
        Assert.Equal("body", Assert.Throws<ArgumentException>(() => ReferenceEllipsoid.Of(body)).ParamName);
        Assert.IsType<ArgumentException>(Assert.Throws<InvalidOperationException>(() => body.GeodeticDatum).InnerException);
        Assert.Throws<InvalidOperationException>(() => IO.Astrodynamics.Atmosphere.AtmosphericContext.FromPlanetodetic(new Planetodetic(0.0, 0.0, 1.0, ReferenceEllipsoid.Wgs84), TopoEpoch, body));
    }

    private sealed class RadiiLessBody() : CelestialBody(2000995, "IOA_995_NO_RADII", 1.0e20);

    [Fact]
    public void CspiceGeodeticSearch_RunsOnTheShapeDatum_AndTheLibrarySearchOnAnother()
    {
        TestKernels.EnsureLro();
        var window = new Window(TimeSystem.Time.CreateTdb(755870700.0), TimeSystem.Time.CreateTdb(755957100.0));
        var lro = new Spacecraft(-85, "LRO", epoch: window.StartDate);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        Assert.Equal("MOON_ME", moon.Frame.Name);
        var options = new WindowSearchOptions { Step = TimeSpan.FromMinutes(10.0) };
        var cspice = moon.FindCoordinateWindows(window, lro, moon.Frame, CoordinateSystem.Geodetic, Coordinate.Altitude, RelationalOperator.GreaterThan, 1.0e5, options);
        var shape = moon.FindCoordinateWindows(window, lro, moon.Frame, CoordinateSystem.Geodetic, Coordinate.Altitude, RelationalOperator.GreaterThan, 1.0e5,
            options with { Datum = ReferenceEllipsoid.Of(moon) });
        var sphere = new ReferenceEllipsoid("sphere 1738.4 km", 1738.4e3, 0.0);
        var managed = moon.FindCoordinateWindows(window, lro, moon.Frame, CoordinateSystem.Geodetic, Coordinate.Altitude, RelationalOperator.GreaterThan, 1.0e5,
            options with { Datum = sphere });
        // The datum of the shape keeps CSPICE's search, bit for bit; it rejects a convergence tolerance, which the library's takes
        LabelAssert.Equal(cspice, shape);
        Assert.Throws<ArgumentException>(() => moon.FindCoordinateWindows(window, lro, moon.Frame, CoordinateSystem.Geodetic, Coordinate.Altitude,
            RelationalOperator.GreaterThan, 1.0e5, options with { Datum = ReferenceEllipsoid.Of(moon), ConvergenceTolerance = TimeSpan.FromTicks(5) }));
        Assert.NotEmpty(moon.FindCoordinateWindows(window, lro, moon.Frame, CoordinateSystem.Geodetic, Coordinate.Altitude,
            RelationalOperator.GreaterThan, 1.0e5, options with { Datum = sphere, ConvergenceTolerance = TimeSpan.FromTicks(5) }));
        double onShape = Worst(Reference("lro", "moon"), cspice);
        double onSphere = Worst(Reference("lro", "sphere1738.4"), managed);
        _output.WriteLine(FormattableString.Invariant($"MEASURE #995 LRO geodetic search: CSPICE {onShape:E3} s, the library's search on another datum {onSphere:E3} s"));
        Assert.True(onShape <= 1.0e-6, $"CSPICE {onShape:E3} s");
        Assert.True(onSphere <= ManagedSearchTolerance, $"sphere {onSphere:E3} s");
    }

    [Fact]
    public void Datum_IsRefusedByEverySearchButTheGeodeticCoordinates()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        var site = new Site(GroundStations.Dss13, earth);
        var window = new Window(TimeSystem.Time.CreateTdb(662731200.0), TimeSystem.Time.CreateTdb(662817600.0));
        var options = new WindowSearchOptions { Step = TimeSpan.FromHours(1.0), Datum = ReferenceEllipsoid.Wgs84 };
        void Refused(Action search) => Assert.Equal("options", Assert.Throws<ArgumentException>(search).ParamName);
        foreach (var system in new[] { CoordinateSystem.Rectangular, CoordinateSystem.RaDec, CoordinateSystem.Planetographic })
        {
            var coordinate = system == CoordinateSystem.Rectangular ? Coordinate.Z : system == CoordinateSystem.RaDec ? Coordinate.Declination : Coordinate.Latitude;
            Refused(() => earth.FindCoordinateWindows(window, moon, earth.Frame, system, coordinate, RelationalOperator.GreaterThan, 0.0, options));
        }

        Refused(() => earth.FindDistanceWindows(window, moon, RelationalOperator.GreaterThan, 3.8e8, options));
        Refused(() => site.FindHorizontalWindows(window, moon, HorizontalCoordinate.Elevation, RelationalOperator.GreaterThan, 0.0, options));
        Refused(() => site.FindIlluminationWindows(window, IlluminationAngle.Incidence, RelationalOperator.LessThan, 1.0, Stars.SunBody, options));
        Refused(() => GeometryFinder.FindWindows(window, _ => 1.0, RelationalOperator.GreaterThan, 0.0, options));
        Refused(() => GeometryFinder.FindWindows(window, _ => true, RelationalOperator.Equal, true, options));
    }

    [Fact]
    public void RawIlluminationSearch_PutsTheSiteOfAnotherDatumOnTheBodyRadii()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var window = new Window(TimeSystem.Time.CreateTdb(662731200.0), TimeSystem.Time.CreateTdb(662990400.0));
        var gps = new Planetodetic(-116.8 * IO.Astrodynamics.Constants.Deg2Rad, 35.2 * IO.Astrodynamics.Constants.Deg2Rad, 1000.0, ReferenceEllipsoid.Wgs84);
        var onShape = gps.OnShape(earth.EquatorialRadius, earth.Flattening);
        Assert.Null(onShape.Datum);
        Assert.True((gps.ToCartesianCoordinates(earth) - (onShape with { Datum = ReferenceEllipsoid.Of(earth) }).ToCartesianCoordinates(earth)).Magnitude() < 3e-8);
        IReadOnlyList<Window> Search(Planetodetic p) => SpiceApi.Instance.FindWindowsOnIlluminationConstraint(window, 301, 399, earth.Frame, p,
            IlluminationAngle.Incidence, RelationalOperator.LessThan, IO.Astrodynamics.Constants.HalfPi, 0.0, Aberration.None, TimeSpan.FromHours(1.0), 10);
        var withDatum = Search(gps);
        LabelAssert.Equal(Search(onShape with { Datum = ReferenceEllipsoid.Of(earth) }), withDatum);
        // Coordinates without a datum are on the Earth's geodetic datum, WGS84
        LabelAssert.Equal(withDatum, Search(gps with { Datum = null }));
        // The same values read on the body's radii are another point, 0.40 m lower: not the same search
        Assert.NotEqual(Search(gps with { Datum = ReferenceEllipsoid.Of(earth) }).Select(w => w.EndDate.TaiTicks()), withDatum.Select(w => w.EndDate.TaiTicks()));
        // Coordinates of the shape's datum go through as given
        Assert.Equal(new Planetodetic(0.1, 0.2, 3.0), new Planetodetic(0.1, 0.2, 3.0, ReferenceEllipsoid.Of(earth)).OnShape(earth.EquatorialRadius, earth.Flattening));
    }
}
