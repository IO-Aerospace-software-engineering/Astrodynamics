// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Surface;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Surface;

/// <summary>
/// The near point and the intercept toward the centre of the sub-observer points (#996) against CSPICE's
/// <c>nearpt_c</c> and <c>surfpt_c</c> (<c>tools/subpoint_reference/subpoint_tests.c</c>) on the Earth, the Moon (a
/// sphere) and Mars of pck00011: the poles exactly on the polar axis, the equator, 1e-7° from the equator and from the
/// pole, 45° and −60°, at −5 km (inside the ellipsoid), 1 m, 400 km and 35 786 km; and on triaxial ellipsoids against
/// their closed forms.
/// </summary>
[Collection(nameof(SubPointReferenceCollection))]
public class SubPointGeometryTests
{
    // Thresholds, relative to the equatorial radius (and to the distance of the position for the altitude): twice the
    // worst measured on Linux, Windows and macOS arm64 (CI runs 50045322211 and 50049200544, 2026-12-17, the three alike:
    // near point 3.9e-16, altitude 3.7e-16, intercept 3.7e-16)
    private const double NearPointTolerance = 7.8e-16;
    private const double AltitudeTolerance = 7.5e-16;
    private const double InterceptTolerance = 7.5e-16;

    // On the triaxial ellipsoids: the residual of the implicit equation and the sine of the angle between the normal
    // and the line to the position, twice the worst measured on Linux, Windows and macOS arm64 (the same CI runs, alike)
    private const double ResidualTolerance = ResidualMeasured * 2.0;
    private const double NormalTolerance = NormalMeasured * 2.0;
    private const double ResidualMeasured = 1.25e-14;
    private const double NormalMeasured = 9.5e-14;

    private readonly SubPointReferenceKernels _reference;
    private readonly ITestOutputHelper _output;

    public SubPointGeometryTests(SubPointReferenceKernels reference, ITestOutputHelper output)
    {
        _reference = reference;
        _output = output;
    }

    private static int Code(string body) => body switch { "EARTH" => 399, "MOON" => 301, "MARS" => 499, _ => throw new ArgumentException(body) };

    [Fact]
    public void NearPointAndIntercept_AreNearptAndSurfpt()
    {
        double worstNear = 0.0, worstAltitude = 0.0, worstIntercept = 0.0;
        foreach (var body in _reference.Root.GetProperty("geometry").EnumerateArray())
        {
            var radii = new CelestialBody(Code(body.GetProperty("body").GetString())).Radii;
            foreach (var row in body.GetProperty("positions").EnumerateArray())
            {
                var v = row.EnumerateArray().Select(e => e.GetDouble()).ToArray();
                var position = new Vector3(v[0], v[1], v[2]);
                var near = SubPointGeometry.NearPoint(position, radii, out double altitude);
                var intercept = SubPointGeometry.Intercept(position, radii);
                worstNear = System.Math.Max(worstNear, (near - new Vector3(v[3], v[4], v[5])).Magnitude() / radii.X);
                worstAltitude = System.Math.Max(worstAltitude, System.Math.Abs(altitude - v[6]) / System.Math.Max(radii.X, position.Magnitude()));
                worstIntercept = System.Math.Max(worstIntercept, (intercept - new Vector3(v[7], v[8], v[9])).Magnitude() / radii.X);
            }
        }

        _output.WriteLine($"near point {worstNear:E3}, altitude {worstAltitude:E3}, intercept {worstIntercept:E3} (relative)");
        Assert.True(worstNear <= NearPointTolerance, $"near point {worstNear:E3}");
        Assert.True(worstAltitude <= AltitudeTolerance, $"altitude {worstAltitude:E3}");
        Assert.True(worstIntercept <= InterceptTolerance, $"intercept {worstIntercept:E3}");
    }

    /// <summary>
    /// On a triaxial ellipsoid (radii 3, 2 and 1 km, the axes in every order), the near point lies on the ellipsoid, its
    /// normal is along the line to the position (the conditions that define it) and no point of a dense sample of the
    /// ellipsoid is nearer; on an axis it is the vertex.
    /// </summary>
    [Theory]
    [InlineData(3000.0, 2000.0, 1000.0)]
    [InlineData(1000.0, 3000.0, 2000.0)]
    [InlineData(2000.0, 1000.0, 3000.0)]
    public void NearPoint_OfATriaxialEllipsoid_SatisfiesItsDefinition(double a, double b, double c)
    {
        var radii = new Vector3(a, b, c);
        var random = new Random(996);
        double worstResidual = 0.0, worstNormal = 0.0;
        for (int i = 0; i < 500; i++)
        {
            var direction = new Vector3(random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1);
            var position = direction * (500.0 + random.NextDouble() * 8000.0);
            var near = SubPointGeometry.NearPoint(position, radii, out double altitude);

            double onEllipsoid = near.X * near.X / (a * a) + near.Y * near.Y / (b * b) + near.Z * near.Z / (c * c) - 1.0;
            worstResidual = System.Math.Max(worstResidual, System.Math.Abs(onEllipsoid));
            var normal = new Vector3(near.X / (a * a), near.Y / (b * b), near.Z / (c * c));
            var line = position - near;
            if (line.Magnitude() > 1e-6)
            {
                worstNormal = System.Math.Max(worstNormal, normal.Normalize().Cross(line.Normalize()).Magnitude());
            }

            Assert.Equal(line.Magnitude(), System.Math.Abs(altitude), 1e-9);
            double nearest = double.MaxValue;
            for (int u = 0; u < 90; u++)
            {
                for (int v = 0; v <= 45; v++)
                {
                    double lon = u * System.Math.PI / 45.0, lat = v * System.Math.PI / 45.0 - System.Math.PI / 2.0;
                    var sample = new Vector3(a * System.Math.Cos(lat) * System.Math.Cos(lon), b * System.Math.Cos(lat) * System.Math.Sin(lon), c * System.Math.Sin(lat));
                    nearest = System.Math.Min(nearest, (sample - position).Magnitude());
                }
            }

            Assert.True(line.Magnitude() <= nearest + 1e-9, $"{position}: {line.Magnitude()} > {nearest}");
        }

        _output.WriteLine($"residual {worstResidual:E3}, sine of the normal to the line {worstNormal:E3}");
        Assert.True(worstResidual <= ResidualTolerance, $"residual {worstResidual:E3}");
        Assert.True(worstNormal <= NormalTolerance, $"normal {worstNormal:E3}");
        var vertex = SubPointGeometry.NearPoint(new Vector3(0.0, 0.0, 5000.0), radii, out double h);
        Assert.Equal(new Vector3(0.0, 0.0, c), vertex);
        Assert.Equal(5000.0 - c, h);
    }

    /// <summary>
    /// The degenerate positions of Eberly's method on the triaxial ellipsoid of radii 3, 2 and 1 km and on the prolate
    /// spheroid of radii 3, 1 and 1 km: on each coordinate plane, inside the evolute of the plane z = 0 (the point leaves
    /// the plane) and inside its section's bounds but outside its evolute, inside the evolute of a principal section of the spheroid, and on the surface (the residual exactly 0
    /// in doubles, the point itself). Each near point lies on the ellipsoid with its normal along the line to the
    /// position, and no point of a dense sample is nearer.
    /// </summary>
    [Theory]
    [InlineData(3000.0, 2000.0, 1000.0, 0.0, 1500.0, 1500.0)]
    [InlineData(3000.0, 2000.0, 1000.0, 2500.0, 0.0, 1500.0)]
    [InlineData(3000.0, 2000.0, 1000.0, 100.0, 100.0, 0.0)]
    [InlineData(3000.0, 2000.0, 1000.0, -100.0, 100.0, -0.0)]
    [InlineData(3000.0, 2000.0, 1000.0, 5000.0, 4000.0, 0.0)]
    [InlineData(3000.0, 2000.0, 1000.0, 2400.0, 900.0, 0.0)]
    [InlineData(3000.0, 1000.0, 1000.0, 100.0, 0.0, 0.0)]
    [InlineData(3000.0, 1000.0, 1000.0, 5000.0, 0.0, 0.0)]
    [InlineData(3000.0, 2000.0, 1000.0, 2789.328597365477, 736.248878291636, 0.7853980826519387)]
    [InlineData(3000.0, 2000.0, 1000.0, 2999.9998519559354, 0.0, 0.31415926019126655)]
    public void NearPoint_OfADegeneratePosition_SatisfiesItsDefinition(double a, double b, double c, double x, double y, double z)
    {
        var radii = new Vector3(a, b, c);
        var position = new Vector3(x, y, z);
        var near = SubPointGeometry.NearPoint(position, radii, out double altitude);

        double onEllipsoid = near.X * near.X / (a * a) + near.Y * near.Y / (b * b) + near.Z * near.Z / (c * c) - 1.0;
        Assert.True(System.Math.Abs(onEllipsoid) <= ResidualTolerance, $"residual {onEllipsoid:E3}");
        var line = position - near;
        Assert.Equal(line.Magnitude(), System.Math.Abs(altitude), 1e-9);
        if (line.Magnitude() > 1e-6)
        {
            var normal = new Vector3(near.X / (a * a), near.Y / (b * b), near.Z / (c * c));
            Assert.True(normal.Normalize().Cross(line.Normalize()).Magnitude() <= NormalTolerance, $"{near}");
        }
        else
        {
            Assert.Equal(position, near);
        }

        double nearest = double.MaxValue;
        for (int u = 0; u < 360; u++)
        {
            for (int v = 0; v <= 180; v++)
            {
                double lon = u * System.Math.PI / 180.0, lat = v * System.Math.PI / 180.0 - System.Math.PI / 2.0;
                var sample = new Vector3(a * System.Math.Cos(lat) * System.Math.Cos(lon), b * System.Math.Cos(lat) * System.Math.Sin(lon), c * System.Math.Sin(lat));
                nearest = System.Math.Min(nearest, (sample - position).Magnitude());
            }
        }

        Assert.True(line.Magnitude() <= nearest + 1e-9, $"{line.Magnitude()} > {nearest}");
    }

    /// <summary>The centre has no intercept: <c>subpnt_c</c> refuses an observer at the centre too.</summary>
    [Fact]
    public void Intercept_OfTheCentre_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => SubPointGeometry.Intercept(Vector3.Zero, new Vector3(3.0, 2.0, 1.0)));
    }
}
