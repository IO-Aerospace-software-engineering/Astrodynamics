// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.IO;
using System.Linq;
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
/// The design probe of #777: <see cref="Astrodynamics.OrbitalParameters.OrbitalParameters.ToPlanetocentric()"/> and
/// <see cref="Astrodynamics.OrbitalParameters.OrbitalParameters.ToPlanetodetic()"/> against CSPICE <c>reclat_c</c> and
/// <c>recgeo_c</c> and the binary128 latitudes of <c>tools/geodetic_reference/reclat_recgeo_edges.c</c>
/// (<c>Data/GeodeticReference/reclat_recgeo_edges.txt</c>), on the pck00011 Earth: the centre, the polar axis with
/// signed zeros, the branch cut of the longitude, and colatitudes from 0.3 rad to 1e-16 rad at 0, 400, 35 786 and
/// 384 400 km. The probe prints the departures of the current path and asserts the expected values of the design (it fails
/// on main by design).
/// </summary>
public class ReclatRecgeoEdgeTests
{
    private const string ReferenceFile = "Data/GeodeticReference/reclat_recgeo_edges.txt";
    private static readonly TimeSystem.Time Epoch = new(2024, 6, 21, 12, 0, 0, TimeScale.TDB);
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

    private static double Value(string text) => text switch
    {
        "nan" => double.NaN,
        _ => double.Parse(text, CultureInfo.InvariantCulture)
    };

    private static Point[] Points() => File.ReadAllLines(ReferenceFile).Select(line =>
    {
        var f = line.Split(' ');
        return new Point(f[0], new Vector3(FromBits(f[1]), FromBits(f[2]), FromBits(f[3])), Value(f[4]), Value(f[5]), Value(f[6]),
            Value(f[7]), Value(f[8]), Value(f[9]), Value(f[10]), Value(f[11]), Value(f[12]));
    }).ToArray();

    private static bool SameLongitude(double expected, double actual) =>
        expected == 0.0 || System.Math.Abs(expected) == System.Math.PI
            ? BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual)
            : System.Math.Abs(expected - actual) <= 4.5e-16;

    [Fact]
    public void ToPlanetocentricAndToPlanetodetic_AreReclatAndRecgeo()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        double worstCentric = 0.0, worstDetic = 0.0, worstAltitude = 0.0;
        int failures = 0;
        foreach (var p in Points())
        {
            var state = new StateVector(p.Position, Vector3.Zero, earth, Epoch, earth.Frame);
            var centric = state.ToPlanetocentric();
            var detic = state.ToPlanetodetic();
            double reference = double.IsNaN(p.ExactPlanetocentricLatitude) ? p.ReclatLatitude : p.ExactPlanetocentricLatitude;
            double centricError = System.Math.Abs(centric.Latitude - p.ReclatLatitude);
            double geodeticReference = double.IsNaN(p.ExactGeodeticLatitude) ? p.RecgeoLatitude : p.ExactGeodeticLatitude;
            double deticError = System.Math.Abs(detic.Latitude - geodeticReference);
            double altitudeError = double.IsNaN(p.ExactAltitude)
                ? System.Math.Abs(detic.Altitude - p.RecgeoAltitude)
                : System.Math.Abs(detic.Altitude - p.ExactAltitude);
            double horizontal = deticError * p.Position.Magnitude();
            // Tolerances of the design: two ulps of π/2 in the latitudes, 4 ε of max(|r|, a) in the altitude
            // The longitude: exactly CSPICE's on the axis and the branch cut, within an ulp elsewhere (reclat_c takes the
            // atan2 of the components divided by the largest, one rounding more)
            bool ok = SameLongitude(p.ReclatLongitude, centric.Longitude) && SameLongitude(p.RecgeoLongitude, detic.Longitude) &&
                      System.Math.Abs(centric.Latitude - reference) <= 4.5e-16 && deticError <= 4.5e-16 &&
                      altitudeError <= 8.9e-16 * System.Math.Max(p.Position.Magnitude(), earth.EquatorialRadius);
            if (!ok) failures++;
            worstCentric = System.Math.Max(worstCentric, double.IsNaN(centricError) ? double.PositiveInfinity : centricError);
            worstDetic = System.Math.Max(worstDetic, double.IsNaN(deticError) ? double.PositiveInfinity : deticError);
            worstAltitude = System.Math.Max(worstAltitude, double.IsNaN(altitudeError) ? double.PositiveInfinity : altitudeError);
            _output.WriteLine(FormattableString.Invariant(
                $"{p.Label,-30} lon {centric.Longitude,10:G4} (reclat {p.ReclatLongitude,10:G4}) geodetic lon {detic.Longitude,10:G4} (recgeo {p.RecgeoLongitude,10:G4}) | planetocentric lat err {centricError,9:E2} | geodetic lat err {deticError,9:E2} rad = {horizontal,9:E2} m | alt err {altitudeError,9:E2} m | dlon {centric.Longitude - p.ReclatLongitude:E2} {detic.Longitude - p.RecgeoLongitude:E2} {(ok ? "" : "<-")}"));
        }

        _output.WriteLine(FormattableString.Invariant(
            $"worst: planetocentric latitude {worstCentric:E2} rad, geodetic latitude {worstDetic:E2} rad, altitude {worstAltitude:E2} m; {failures} points off"));
        Assert.Equal(0, failures);
    }
}
