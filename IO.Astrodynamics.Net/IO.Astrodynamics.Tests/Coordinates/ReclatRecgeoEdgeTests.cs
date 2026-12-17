// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Coordinates;

/// <summary>
/// The planetocentric and geodetic coordinates of a position are CSPICE <c>reclat_c</c>'s and <c>recgeo_c</c>'s (#777):
/// <see cref="Astrodynamics.OrbitalParameters.OrbitalParameters.ToPlanetocentric()"/>,
/// <see cref="Astrodynamics.OrbitalParameters.OrbitalParameters.ToPlanetodetic()"/>, the sub-observer points of
/// <see cref="CelestialItem"/> and <see cref="Site"/>, and the coordinates of a site from the kernels. Expected values:
/// <c>reclat_c</c>, <c>recgeo_c</c> and the exact latitudes and altitude in binary128 of
/// <c>tools/geodetic_reference/reclat_recgeo_edges.c</c> (<c>Data/GeodeticReference/reclat_recgeo_edges.txt</c>) on the
/// pck00011 Earth: the centre, the polar axis with signed zeros, the branch cut of the longitude, components whose squares
/// overflow or underflow, and colatitudes from 0.3 rad to 1e-16 rad at 0, 400, 35 786 and 384 400 km; <c>recgeo_c</c> of
/// DSS-13 at J2000 (<c>tools/geodetic_reference/dss13_topo.c</c>); and <c>reclat_c</c>'s closed form. Before #777 the
/// latitude was asin(z / r): up to 1.8e-8 rad off within about 1.8e-8 rad of the polar axis (1.0e-8 on these points), NaN
/// at the centre, and the longitude ±π on the axis with a negative-zero x.
/// </summary>
public class ReclatRecgeoEdgeTests
{
    private const string ReferenceFile = "Data/GeodeticReference/reclat_recgeo_edges.txt";
    private static readonly TimeSystem.Time Epoch = new(2024, 6, 21, 12, 0, 0, TimeScale.TDB);

    // Thresholds, twice the worst measured on Linux, Windows and macOS arm64 (CI run 47336810512, 2026-12-04; the three
    // alike), never below two ulps of π/2: the planetocentric and
    // geodetic latitudes 2.2e-16 rad from the exact ones (one ulp; DSS-13 2.2e-16 rad from recgeo_c); the altitude
    // 3.5e-16 of max(|r|, a) (DSS-13 6.8e-10 m, 1.1e-16 of a); the longitude 5.6e-17 rad from reclat_c's off the axis
    // (its atan2 of the components divided by the largest, one rounding more; up to 2 ulps, 4.4e-16 rad, over 3M random
    // positions, so the longitude tolerance is two ulps of π)
    private const double LatitudeTolerance = 4.5e-16;
    private const double AltitudeTolerance = 7.1e-16;
    private const double LongitudeTolerance = 4.5e-16;

    private readonly ITestOutputHelper _output;

    public ReclatRecgeoEdgeTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private sealed record Point(string Label, Vector3 Position, double ReclatRadius, double ReclatLongitude, double ReclatLatitude,
        double RecgeoLongitude, double RecgeoLatitude, double RecgeoAltitude, double ExactPlanetocentricLatitude,
        double ExactGeodeticLatitude, double ExactAltitude);

    private static double FromBits(string hex) => BitConverter.Int64BitsToDouble(long.Parse(hex, NumberStyles.HexNumber));

    private static double Value(string text) => text == "nan" ? double.NaN : double.Parse(text, CultureInfo.InvariantCulture);

    private static Point[] Points() => File.ReadAllLines(ReferenceFile).Select(line =>
    {
        var f = line.Split(' ');
        return new Point(f[0], new Vector3(FromBits(f[1]), FromBits(f[2]), FromBits(f[3])), Value(f[4]), Value(f[5]), Value(f[6]),
            Value(f[7]), Value(f[8]), Value(f[9]), Value(f[10]), Value(f[11]), Value(f[12]));
    }).ToArray();

    private static void AssertSameBits(double expected, double actual) =>
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));

    // Exactly CSPICE's on the polar axis, at the centre and on the branch cut (sign included), within an ulp elsewhere
    private static void AssertLongitude(double expected, double actual, string label)
    {
        if (expected == 0.0 || System.Math.Abs(expected) == System.Math.PI)
        {
            Assert.True(BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual),
                $"{label}: longitude {actual:R}, CSPICE {expected:R}");
        }
        else
        {
            Assert.True(System.Math.Abs(expected - actual) <= LongitudeTolerance, $"{label}: longitude {actual:R}, CSPICE {expected:R}");
        }
    }

    // The conversion of #777 written out: reclat_c's latitude, that of the components divided by the largest (NAIF,
    // reclat.f; bit for bit reclat_c's on glibc), the correctly rounded longitude atan2(y, x), 0 on the axis, (0, 0, 0) at
    // the origin
    private static (double Longitude, double Latitude) Reclat(Vector3 p)
    {
        double big = System.Math.Max(System.Math.Abs(p.X), System.Math.Max(System.Math.Abs(p.Y), System.Math.Abs(p.Z)));
        if (big == 0.0)
        {
            return (0.0, 0.0);
        }

        double x = p.X / big, y = p.Y / big, z = p.Z / big;
        return (p.X == 0.0 && p.Y == 0.0 ? 0.0 : System.Math.Atan2(p.Y, p.X), System.Math.Atan2(z, System.Math.Sqrt(x * x + y * y)));
    }

    [Fact]
    public void ToPlanetocentricAndToPlanetodetic_AreReclatAndRecgeo()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        double worstCentric = 0.0, worstDetic = 0.0, worstAltitude = 0.0, worstLongitude = 0.0;
        foreach (var p in Points())
        {
            var state = new StateVector(p.Position, Vector3.Zero, earth, Epoch, earth.Frame);
            var centric = state.ToPlanetocentric();
            var detic = state.ToPlanetodetic(IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(earth));

            // R20's one call, the two calls bit for bit
            var twoCalls = centric.ToPlanetodetic(earth, IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(earth));
            AssertSameBits(twoCalls.Longitude, detic.Longitude);
            AssertSameBits(twoCalls.Latitude, detic.Latitude);
            AssertSameBits(twoCalls.Altitude, detic.Altitude);

            AssertLongitude(p.ReclatLongitude, centric.Longitude, p.Label);
            AssertLongitude(p.RecgeoLongitude, detic.Longitude, p.Label);
            AssertSameBits(p.Position.Magnitude(), centric.Radius);
            if (p.ReclatLongitude != 0.0 && System.Math.Abs(p.ReclatLongitude) != System.Math.PI)
            {
                worstLongitude = System.Math.Max(worstLongitude, System.Math.Abs(centric.Longitude - p.ReclatLongitude));
            }

            double centricReference = double.IsNaN(p.ExactPlanetocentricLatitude) ? p.ReclatLatitude : p.ExactPlanetocentricLatitude;
            double centricError = System.Math.Abs(centric.Latitude - centricReference);
            Assert.True(centricError <= LatitudeTolerance, $"{p.Label}: planetocentric latitude {centric.Latitude:R}, exact {centricReference:R}");
            worstCentric = System.Math.Max(worstCentric, centricError);

            // The geodetic step squares the components over the equatorial radius (GeodeticCoordinates.FromBodyFixed): the
            // positions whose squares overflow (beyond 1e154 m) or underflow (within 1e-150 m of the centre) are the
            // planetocentric step's cases only
            if (p.Label.StartsWith("scale-", StringComparison.Ordinal))
            {
                continue;
            }

            // Against the binary128 foot point outside the evolute, recgeo_c inside it (the centre and the tiny positions)
            bool exact = !double.IsNaN(p.ExactGeodeticLatitude);
            double deticError = System.Math.Abs(detic.Latitude - (exact ? p.ExactGeodeticLatitude : p.RecgeoLatitude));
            double altitudeError = System.Math.Abs(detic.Altitude - (exact ? p.ExactAltitude : p.RecgeoAltitude)) /
                                   System.Math.Max(p.Position.Magnitude(), earth.EquatorialRadius);
            Assert.True(deticError <= LatitudeTolerance, $"{p.Label}: geodetic latitude {detic.Latitude:R}, error {deticError:E2}");
            Assert.True(altitudeError <= AltitudeTolerance, $"{p.Label}: altitude {detic.Altitude:R}, error {altitudeError:E2}");
            worstDetic = System.Math.Max(worstDetic, deticError);
            worstAltitude = System.Math.Max(worstAltitude, altitudeError);
        }

        _output.WriteLine(FormattableString.Invariant(
            $"{Points().Length} points: planetocentric latitude {worstCentric:E2} rad, geodetic latitude {worstDetic:E2} rad, altitude {worstAltitude:E2} of max(|r|, a), longitude {worstLongitude:E2} rad from reclat_c off the axis"));
    }

    [Fact]
    public void TheDegeneratePositions_AreCspicesExactly()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        double b = earth.EquatorialRadius * (1.0 - earth.Flattening);
        foreach (var centre in new[] { new Vector3(0.0, 0.0, 0.0), new Vector3(-0.0, -0.0, -0.0) })
        {
            var state = new StateVector(centre, Vector3.Zero, earth, Epoch, earth.Frame);
            var centric = state.ToPlanetocentric();
            AssertSameBits(0.0, centric.Longitude);
            AssertSameBits(0.0, centric.Latitude);
            AssertSameBits(0.0, centric.Radius);
            var detic = state.ToPlanetodetic(IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(earth));
            AssertSameBits(0.0, detic.Longitude);
            AssertSameBits(System.Math.PI / 2.0, detic.Latitude);
            Assert.Equal(-b, detic.Altitude, 6);
        }

        foreach (var (x, y) in new[] { (-0.0, 0.0), (0.0, -0.0), (-0.0, -0.0) })
        {
            foreach (double z in new[] { b, -b, 42164e3 })
            {
                var centric = new StateVector(new Vector3(x, y, z), Vector3.Zero, earth, Epoch, earth.Frame).ToPlanetocentric();
                AssertSameBits(0.0, centric.Longitude);
                AssertSameBits(System.Math.Sign(z) * System.Math.PI / 2.0, centric.Latitude);
            }
        }
    }

    [Fact]
    public void SubObserverPointOfAPosition_IsToPlanetocentric()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        foreach (var p in Points())
        {
            var expected = new StateVector(p.Position, Vector3.Zero, earth, Epoch, earth.Frame).ToPlanetocentric();
            var actual = earth.SubObserverPoint(p.Position, Epoch, Aberration.None);
            AssertSameBits(expected.Longitude, actual.Longitude);
            AssertSameBits(expected.Latitude, actual.Latitude);
            AssertSameBits(expected.Radius, actual.Radius);
        }
    }

    [Fact]
    public void SubObserverPointOfABody_IsReclatOfItsRead()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        var site = new Site(13, "DSS-13", earth, IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(earth));
        foreach (var aberration in new[] { Aberration.None, Aberration.LT })
        {
            var moonPosition = moon.GetEphemeris(Epoch, earth, earth.Frame, aberration).Position;
            var moonPoint = moon.SubObserverPoint(earth, Epoch, aberration);
            var (moonLongitude, moonLatitude) = Reclat(moonPosition);
            AssertSameBits(moonLongitude, moonPoint.Longitude);
            AssertSameBits(moonLatitude, moonPoint.Latitude);
            AssertSameBits(moonPosition.Magnitude(), moonPoint.Radius);

            var sitePosition = site.GetEphemeris(Epoch, earth, earth.Frame, aberration).Position;
            var sitePoint = site.SubObserverPoint(earth, Epoch, aberration);
            var (siteLongitude, siteLatitude) = Reclat(sitePosition);
            AssertSameBits(siteLongitude, sitePoint.Longitude);
            AssertSameBits(siteLatitude, sitePoint.Latitude);
            AssertSameBits(sitePosition.Magnitude(), sitePoint.Radius);
        }
    }

    [Fact]
    public void KernelSite_Planetodetic_IsRecgeoOfItsJ2000Position()
    {
        // recgeo_c of the kernel station at J2000 TDB on the ellipsoid of pck00011 (tools/geodetic_reference/dss13_topo.c)
        var site = new Site(13, "DSS-13", new CelestialBody(PlanetsAndMoons.Earth), IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(new CelestialBody(PlanetsAndMoons.Earth)));
        double longitude = -116.79445837193671 * Astrodynamics.Constants.Deg2Rad;
        double latitude = 35.247164496550241 * Astrodynamics.Constants.Deg2Rad;
        _output.WriteLine(FormattableString.Invariant(
            $"DSS-13 against recgeo_c: longitude {site.Planetodetic.Longitude - longitude:E2} rad, latitude {site.Planetodetic.Latitude - latitude:E2} rad, altitude {site.Planetodetic.Altitude - 1070.8505951920122:E2} m"));
        Assert.True(System.Math.Abs(site.Planetodetic.Longitude - longitude) <= LongitudeTolerance);
        Assert.True(System.Math.Abs(site.Planetodetic.Latitude - latitude) <= LatitudeTolerance);
        // Twice the 6.8e-10 m measured on Linux and Windows (2.8e-11 m on macOS arm64; CI run 47336810512)
        Assert.True(System.Math.Abs(site.Planetodetic.Altitude - 1070.8505951920122) <= 1.4e-9);
    }

    [Fact]
    public void NonFiniteComponents_TakeTheUndividedArithmetic()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var alongX = earth.SubObserverPoint(new Vector3(double.PositiveInfinity, 0.0, 0.0), Epoch, Aberration.None);
        AssertSameBits(0.0, alongX.Longitude);
        AssertSameBits(0.0, alongX.Latitude);
        Assert.Equal(double.PositiveInfinity, alongX.Radius);

        var alongZ = earth.SubObserverPoint(new Vector3(0.0, 0.0, double.NegativeInfinity), Epoch, Aberration.None);
        AssertSameBits(0.0, alongZ.Longitude);
        AssertSameBits(-System.Math.PI / 2.0, alongZ.Latitude);

        var notANumber = earth.SubObserverPoint(new Vector3(double.NaN, 0.0, 1.0), Epoch, Aberration.None);
        Assert.True(double.IsNaN(notANumber.Latitude));
        Assert.True(double.IsNaN(notANumber.Radius));
    }
}
