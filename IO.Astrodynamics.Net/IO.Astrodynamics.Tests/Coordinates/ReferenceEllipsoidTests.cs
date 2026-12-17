// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Coordinates;

/// <summary>
/// The geodetic datum (#995): <see cref="ReferenceEllipsoid"/>, <see cref="Planetodetic.Datum"/> and
/// <see cref="CelestialBody.GeodeticDatum"/>. Expected values: CSPICE <c>georec_c</c> and <c>recgeo_c</c> on WGS84 and
/// GRS80 at the poles, the equator, the polar axis and 1e-9 rad from the poles, at 0 m, 400 km and 35 786 km
/// (<c>tools/geodetic_reference/datum_test_ref.c</c>, <c>Data/GeodeticReference/datum_test_reference.txt</c>), and the
/// first-order closed form of the offset between two ellipsoids (<c>tools/geodetic_reference/datum_ref.c</c>: within
/// 7.3e-9 m of the exact difference).
/// </summary>
public class ReferenceEllipsoidTests
{
    private const string ReferenceFile = "Data/GeodeticReference/datum_test_reference.txt";
    private static readonly TimeSystem.Time Epoch = new(2021, 1, 1, 0, 0, 0, TimeScale.TDB);

    // Thresholds against CSPICE, twice the worst measured (Linux, .NET 10, 2026-12-17; to be confirmed on the three
    // platforms of CI): the position 4.1e-16 relative, the angles 3.3e-16 rad, the altitude 4.4e-16 of max(|r|, a)
    // (4.4e-16 measured, 1.5e-8 m at 42164 km)
    private const double PositionRelativeTolerance = 8.3e-16;
    private const double AngleTolerance = 6.7e-16;
    private const double AltitudeRelativeTolerance = 8.9e-16;

    private readonly ITestOutputHelper _output;

    public ReferenceEllipsoidTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static CelestialBody Earth => new(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch);

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    private static ReferenceEllipsoid Named(string name) => name == "WGS84" ? ReferenceEllipsoid.Wgs84 : ReferenceEllipsoid.Grs80;

    [Fact]
    public void Wgs84AndGrs80_AreTheirDefiningConstants()
    {
        Assert.Equal("WGS84", ReferenceEllipsoid.Wgs84.Name);
        Assert.Equal(6378137.0, ReferenceEllipsoid.Wgs84.EquatorialRadius);
        Assert.Equal(1.0 / 298.257223563, ReferenceEllipsoid.Wgs84.Flattening);
        Assert.Equal("GRS80", ReferenceEllipsoid.Grs80.Name);
        Assert.Equal(6378137.0, ReferenceEllipsoid.Grs80.EquatorialRadius);
        Assert.Equal(1.0 / 298.257222101, ReferenceEllipsoid.Grs80.Flattening);
        // c of WGS84, 6356752.3142451793 m (datum_reference.txt), and e² = f (2 − f)
        Assert.Equal(6356752.3142451793, ReferenceEllipsoid.Wgs84.PolarRadius, 1e-8);
        Assert.Equal(-1.048231e-4, ReferenceEllipsoid.Grs80.PolarRadius - ReferenceEllipsoid.Wgs84.PolarRadius, 1e-9);
        double f = ReferenceEllipsoid.Wgs84.Flattening;
        Assert.Equal(f * (2.0 - f), ReferenceEllipsoid.Wgs84.EccentricitySquared);
        Assert.Same(ReferenceEllipsoid.Wgs84, ReferenceEllipsoid.Wgs84);
    }

    [Fact]
    public void Of_IsTheShapeOfTheBody_BitForBit()
    {
        var earth = Earth;
        var shape = ReferenceEllipsoid.Of(earth);
        Assert.Equal(earth.Name, shape.Name);
        Assert.Equal(earth.EquatorialRadius, shape.EquatorialRadius);
        Assert.Equal(earth.Flattening, shape.Flattening);
        // pck00011: a = 6378136.6 m, 1/f = 298.25700617732406 (datum_reference.txt)
        Assert.Equal(6378136.6, shape.EquatorialRadius, 1e-9);
        Assert.Equal(298.25700617732406, 1.0 / shape.Flattening, 1e-9);
        // The Earth's geodetic datum is WGS84 (decided by S. Guillet, 2026-12-17), every other body's its shape
        Assert.Same(ReferenceEllipsoid.Wgs84, earth.GeodeticDatum);
        Assert.NotEqual(shape, earth.GeodeticDatum);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        Assert.Equal(ReferenceEllipsoid.Of(moon), moon.GeodeticDatum);
        Assert.Same(moon.GeodeticDatum, moon.GeodeticDatum);
        Assert.Throws<ArgumentNullException>(() => ReferenceEllipsoid.Of(null));
    }

    [Fact]
    public void Equality_ComparesTheRadiusAndTheFlattening_NotTheName()
    {
        var copy = new ReferenceEllipsoid("my datum", 6378137.0, 1.0 / 298.257223563);
        Assert.Equal(ReferenceEllipsoid.Wgs84, copy);
        Assert.True(ReferenceEllipsoid.Wgs84 == copy);
        Assert.Equal(ReferenceEllipsoid.Wgs84.GetHashCode(), copy.GetHashCode());
        Assert.NotEqual(ReferenceEllipsoid.Wgs84, ReferenceEllipsoid.Grs80);
        Assert.NotEqual(ReferenceEllipsoid.Wgs84, new ReferenceEllipsoid("WGS84", 6378137.5, 1.0 / 298.257223563));
        Assert.False(ReferenceEllipsoid.Wgs84.Equals(null));
        Assert.False(ReferenceEllipsoid.Wgs84.Equals((object)"WGS84"));
        Assert.Equal("WGS84 (a = 6378137 m, 1/f = 298.257223563)", ReferenceEllipsoid.Wgs84.ToString());
    }

    [Fact]
    public void FromInverseFlattening_TakesAnOblateAProlateAndASphere()
    {
        Assert.Equal(0.0, ReferenceEllipsoid.FromInverseFlattening("sphere", 1.0, double.PositiveInfinity).Flattening);
        Assert.Equal(-0.5, ReferenceEllipsoid.FromInverseFlattening("prolate", 1.0, -2.0).Flattening);
        Assert.Equal(0.5, ReferenceEllipsoid.FromInverseFlattening("oblate", 1.0, 2.0).Flattening);
        foreach (var inverse in new[] { double.NaN, double.NegativeInfinity, 0.0, 0.5, 1.0 })
        {
            var e = Assert.Throws<ArgumentOutOfRangeException>(() => ReferenceEllipsoid.FromInverseFlattening("x", 1.0, inverse));
            Assert.Equal("inverseFlattening", e.ParamName);
        }
    }

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(-1.0, 0.0)]
    [InlineData(double.NaN, 0.0)]
    [InlineData(double.PositiveInfinity, 0.0)]
    public void Constructor_RefusesARadiusNotFiniteAndAboveZero(double radius, double flattening)
    {
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => new ReferenceEllipsoid("x", radius, flattening));
        Assert.Equal("equatorialRadius", e.ParamName);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    [InlineData(double.NaN)]
    [InlineData(double.NegativeInfinity)]
    public void Constructor_RefusesAFlatteningNotFiniteAndBelowOne(double flattening)
    {
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => new ReferenceEllipsoid("x", 1.0, flattening));
        Assert.Equal("flattening", e.ParamName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Constructor_RefusesABlankName(string name)
    {
        var e = Assert.Throws<ArgumentException>(() => new ReferenceEllipsoid(name, 1.0, 0.0));
        Assert.Equal("name", e.ParamName);
    }

    [Fact]
    public void Conversions_AreCspiceOnWgs84AndGrs80_AtTheSingularCoordinates()
    {
        double worstPosition = 0.0, worstAngle = 0.0, worstAltitude = 0.0;
        var lines = File.ReadAllLines(ReferenceFile);
        foreach (var f in lines.Where(l => l.StartsWith("geo ")).Select(l => l.Split(' ')))
        {
            var datum = Named(f[1]);
            var given = new Planetodetic(D(f[2]), D(f[3]), D(f[4]), datum);
            var expected = new Vector3(D(f[5]), D(f[6]), D(f[7]));
            var position = datum.ToCartesianCoordinates(given);
            worstPosition = System.Math.Max(worstPosition, (position - expected).Magnitude() / expected.Magnitude());
            // The same bits through a coordinate without a datum, and through the body of another shape
            Assert.Equal(position, datum.ToCartesianCoordinates(given with { Datum = null }));
            Assert.Equal(position, given.ToCartesianCoordinates(Earth));

            var back = datum.ToPlanetodetic(expected);
            Assert.Same(datum, back.Datum);
            worstAngle = System.Math.Max(worstAngle, System.Math.Abs(back.Latitude - D(f[9])));
            if (System.Math.Abs(D(f[9])) < IO.Astrodynamics.Constants.HalfPi)
            {
                // The longitude is undefined on the axis: recgeo_c's 0 or the longitude of its x and y
                worstAngle = System.Math.Max(worstAngle, System.Math.Abs(SpecialAngle(back.Longitude - D(f[8]))));
            }

            worstAltitude = System.Math.Max(worstAltitude, System.Math.Abs(back.Altitude - D(f[10])) / System.Math.Max(expected.Magnitude(), datum.EquatorialRadius));
        }

        foreach (var f in lines.Where(l => l.StartsWith("pos ")).Select(l => l.Split(' ')))
        {
            var datum = Named(f[1]);
            var back = datum.ToPlanetodetic(new Vector3(D(f[2]), D(f[3]), D(f[4])));
            Assert.Equal(D(f[5]), back.Longitude);
            worstAngle = System.Math.Max(worstAngle, System.Math.Abs(back.Latitude - D(f[6])));
            var position = new Vector3(D(f[2]), D(f[3]), D(f[4]));
            worstAltitude = System.Math.Max(worstAltitude, System.Math.Abs(back.Altitude - D(f[7])) / System.Math.Max(position.Magnitude(), datum.EquatorialRadius));
        }

        _output.WriteLine(FormattableString.Invariant(
            $"against georec_c/recgeo_c: position {worstPosition:E3} relative, angles {worstAngle:E3} rad, altitude {worstAltitude:E3} of max(|r|, a)"));
        Assert.True(worstPosition <= PositionRelativeTolerance, $"position {worstPosition:E3}");
        Assert.True(worstAngle <= AngleTolerance, $"angle {worstAngle:E3}");
        Assert.True(worstAltitude <= AltitudeRelativeTolerance, $"altitude {worstAltitude:E3}");
    }

    private static double SpecialAngle(double angle) => System.Math.IEEERemainder(angle, IO.Astrodynamics.Constants.TwoPi);

    [Theory]
    [InlineData(0.0)]
    [InlineData(30.0)]
    [InlineData(45.0)]
    [InlineData(90.0)]
    [InlineData(-90.0)]
    public void OneTriplet_OnThePckAndOnWgs84_IsTheClosedFormOfTheirOffset(double latitudeDegrees)
    {
        // datum_ref.c: ΔP = ∂P/∂a Δa + ∂P/∂f Δf within 7.3e-9 m; 0.400 m at the equator, 0.414 m at the poles
        var earth = Earth;
        double lon = 0.3, lat = latitudeDegrees * IO.Astrodynamics.Constants.Deg2Rad, h = 400e3;
        var onWgs84 = new Planetodetic(lon, lat, h, ReferenceEllipsoid.Wgs84).ToCartesianCoordinates(earth);
        var onPck = new Planetodetic(lon, lat, h, ReferenceEllipsoid.Of(earth)).ToCartesianCoordinates(earth);
        var wgs = ReferenceEllipsoid.Wgs84;
        double a = wgs.EquatorialRadius, f = wgs.Flattening, da = earth.EquatorialRadius - a, df = earth.Flattening - f;
        double e2 = f * (2 - f), s = System.Math.Sin(lat), c = System.Math.Cos(lat), w = System.Math.Sqrt(1 - e2 * s * s);
        double n = a / w, dn = da / w + a * s * s / (2 * w * w * w) * (2 - 2 * f) * df;
        double dz = dn * (1 - e2) - n * (2 - 2 * f) * df;
        var firstOrder = new Vector3(dn * c * System.Math.Cos(lon), dn * c * System.Math.Sin(lon), dz * s);
        var offset = onPck - onWgs84;
        _output.WriteLine(FormattableString.Invariant($"φ {latitudeDegrees}°: |ΔP| {offset.Magnitude():F6} m, first order {(offset - firstOrder).Magnitude():E2} m"));
        Assert.True((offset - firstOrder).Magnitude() < 1.5e-8);
        Assert.InRange(offset.Magnitude(), 0.3999, 0.4143);
    }

    [Fact]
    public void ComputedCoordinates_CarryTheirDatum_AndKeepTheirValuesBitForBit()
    {
        var earth = Earth;
        var state = new StateVector(new Vector3(4000e3, 3000e3, 4500e3), new Vector3(1.0, 2.0, 3.0), earth, Epoch, earth.Frame);
        var planetocentric = state.ToPlanetocentric();
        // On the shape of the Earth, the values of before #995: the internal form of the body's flattening and radius
        var onBody = state.ToPlanetodetic(ReferenceEllipsoid.Of(earth));
        Assert.Equal(ReferenceEllipsoid.Of(earth), onBody.Datum);
        Assert.Equal(planetocentric.ToPlanetodetic(earth.Flattening, earth.EquatorialRadius), onBody with { Datum = null });
        Assert.Equal(onBody, planetocentric.ToPlanetodetic(earth, ReferenceEllipsoid.Of(earth)));

        // Without a datum, the Earth's geodetic datum, WGS84
        var gps = state.ToPlanetodetic(ReferenceEllipsoid.Wgs84);
        Assert.Same(ReferenceEllipsoid.Wgs84, gps.Datum);
        Assert.Equal(gps, state.ToPlanetodetic());
        Assert.Equal(gps, planetocentric.ToPlanetodetic(earth));
        Assert.Equal(gps, ReferenceEllipsoid.Wgs84.ToPlanetodetic(state.Position));
        Assert.Equal(gps, planetocentric.ToPlanetodetic(earth, ReferenceEllipsoid.Wgs84));
        // The same point: a latitude within 2.24e-9 rad, the altitude about 0.40 m lower above the larger ellipsoid
        Assert.Equal(onBody.Longitude, gps.Longitude);
        Assert.InRange(onBody.Altitude - gps.Altitude, 0.400, 0.415);
        Assert.InRange(System.Math.Abs(onBody.Latitude - gps.Latitude), 0.0, 2.3e-9);
        Assert.NotEqual(onBody, gps);
        // A coordinate without a datum is a different value from the same numbers on the body's datum (O2)
        Assert.NotEqual(new Planetodetic(onBody.Longitude, onBody.Latitude, onBody.Altitude), onBody);
        Assert.Equal(new Planetodetic(onBody.Longitude, onBody.Latitude, onBody.Altitude, ReferenceEllipsoid.Of(earth)), onBody);
    }

    [Fact]
    public void ToDatum_IsTheSamePoint_AndNeedsTheDatumOfTheCoordinates()
    {
        var gps = new Planetodetic(0.3, 0.7, 120.0, ReferenceEllipsoid.Wgs84);
        var earth = Earth;
        var onPck = gps.ToDatum(ReferenceEllipsoid.Of(earth));
        Assert.Equal(ReferenceEllipsoid.Of(earth), onPck.Datum);
        Assert.True((gps.ToCartesianCoordinates(earth) - onPck.ToCartesianCoordinates(earth)).Magnitude() < 3e-8);
        var back = onPck.ToDatum(ReferenceEllipsoid.Wgs84);
        Assert.Equal(gps.Latitude, back.Latitude, 1e-15);
        Assert.Equal(gps.Altitude, back.Altitude, 1e-8);
        // The longitude through the planetocentric step of the conversions, atan2(y, x): within 2 ulps
        Assert.Equal(gps.Longitude, back.Longitude, 15);

        Assert.Throws<InvalidOperationException>(() => new Planetodetic(0.3, 0.7, 120.0).ToDatum(ReferenceEllipsoid.Wgs84));
        Assert.Throws<ArgumentNullException>(() => gps.ToDatum(null));
        Assert.Equal("Latitude", Assert.Throws<ArgumentOutOfRangeException>(() => (gps with { Latitude = 2.0 }).ToDatum(ReferenceEllipsoid.Grs80)).ParamName);
        Assert.Equal("Longitude", Assert.Throws<ArgumentOutOfRangeException>(() => (gps with { Longitude = double.NaN }).ToDatum(ReferenceEllipsoid.Grs80)).ParamName);
        Assert.Equal("Altitude", Assert.Throws<ArgumentOutOfRangeException>(() => (gps with { Altitude = double.PositiveInfinity }).ToDatum(ReferenceEllipsoid.Grs80)).ParamName);
        // Any finite longitude, periodic
        Assert.Equal(System.Math.Sin(gps.Longitude), System.Math.Sin((gps with { Longitude = gps.Longitude + 4 * System.Math.PI }).ToDatum(ReferenceEllipsoid.Grs80).Longitude), 1e-12);
    }

    [Fact]
    public void ToCartesianCoordinates_RefusesCoordinatesOfAnotherDatumOrOutOfRange()
    {
        var gps = new Planetodetic(0.3, 0.7, 120.0, ReferenceEllipsoid.Wgs84);
        Assert.Equal("coordinates", Assert.Throws<ArgumentException>(() => ReferenceEllipsoid.Grs80.ToCartesianCoordinates(gps)).ParamName);
        Assert.Equal(ReferenceEllipsoid.Wgs84.ToCartesianCoordinates(gps),
            new ReferenceEllipsoid("copy", 6378137.0, 1.0 / 298.257223563).ToCartesianCoordinates(gps));
        foreach (var bad in new[] { gps with { Latitude = IO.Astrodynamics.Constants.HalfPi + 1e-12 }, gps with { Latitude = double.NaN }, gps with { Longitude = double.PositiveInfinity }, gps with { Altitude = double.NaN } })
        {
            Assert.Equal("coordinates", Assert.Throws<ArgumentOutOfRangeException>(() => ReferenceEllipsoid.Wgs84.ToCartesianCoordinates(bad)).ParamName);
        }

        Assert.Equal("bodyFixed", Assert.Throws<ArgumentException>(() => ReferenceEllipsoid.Wgs84.ToPlanetodetic(new Vector3(double.NaN, 0.0, 0.0))).ParamName);
    }

    [Fact]
    public void ToString_KeepsTheTextOfBefore_AndNamesTheDatum()
    {
        Assert.Equal(FormattableString.CurrentCulture($"Planetodetic {{ Longitude = {0.1}, Latitude = {-0.2}, Altitude = {1000.0} }}"),
            new Planetodetic(0.1, -0.2, 1000.0).ToString());
        Assert.Equal(FormattableString.CurrentCulture($"Planetodetic {{ Longitude = {0.1}, Latitude = {-0.2}, Altitude = {1000.0}, Datum = WGS84 }}"),
            new Planetodetic(0.1, -0.2, 1000.0, ReferenceEllipsoid.Wgs84).ToString());
    }

    [Fact]
    public void AtmosphericContext_PutsCoordinatesOnTheShape_AndRefusesADatumWithoutTheBody()
    {
        var earth = Earth;
        var gps = new Planetodetic(0.0, 0.0, 400e3, ReferenceEllipsoid.Wgs84);
        Assert.Equal("planetodetic", Assert.Throws<ArgumentException>(() => AtmosphericContext.FromPlanetodetic(gps, Epoch)).ParamName);
        var context = AtmosphericContext.FromPlanetodetic(gps, Epoch, earth);
        // At the equator the WGS84 ellipsoid is 0.4 m outside the PCK's: 0.4 m more above the shape
        Assert.Equal(400e3 + 0.4, context.Altitude, 1e-8);
        Assert.Equal(0.0, context.GeodeticLatitude!.Value, 1e-15);
        // Coordinates without a datum are on the body's geodetic datum, WGS84 for the Earth; on its shape, as the overload
        // without a body
        var plain = new Planetodetic(0.2, 0.3, 400e3);
        Assert.Equal(AtmosphericContext.FromPlanetodetic(plain with { Datum = ReferenceEllipsoid.Wgs84 }, Epoch, earth), AtmosphericContext.FromPlanetodetic(plain, Epoch, earth));
        Assert.Equal(AtmosphericContext.FromPlanetodetic(plain, Epoch),
            AtmosphericContext.FromPlanetodetic(plain with { Datum = ReferenceEllipsoid.Of(earth) }, Epoch, earth));
        Assert.Throws<ArgumentNullException>(() => AtmosphericContext.FromPlanetodetic(plain, Epoch, null));
    }
}
