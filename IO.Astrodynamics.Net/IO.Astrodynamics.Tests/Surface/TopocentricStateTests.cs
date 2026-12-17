// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Surface;

/// <summary>
/// The topocentric states of a site and the range rate of its horizontal coordinates (#997): East-North-Up and
/// North-East-Down against SPICE, and against the state in the site frame, permuted.
/// </summary>
/// <remarks>
/// References of <c>tools/topocentric_reference</c> (spiceypy, CSPICE N0067), the Moon and LRO at 2023-12-20 00:00, 06:00
/// and 12:00 TDB with NONE, LT, LT+S, CN+S, XLT and XCN+S: for DSS-13, a site of the kernels, the state turned to ITRF93 and
/// projected on the East-North-Up basis of the station's WGS84 coordinates (independent of the frame kernel), and the range
/// rate of <c>spkezr_c</c>'s state in DSS-13_TOPO; for sites given by their coordinates on the ellipsoid of pck00011 (the
/// equator, both poles, G at −117°, 34°, 1000 m), the state of <c>spkcpo_c</c> projected on the analytic East-North-Up basis,
/// and the range, azimuth, elevation and range rate of <c>azlcpo_c</c>, an independent range rate (r · v / |r| of
/// <c>spkcpo_c</c>'s state at the poles, where <c>azlcpo_c</c> defines no north).
/// </remarks>
public class TopocentricStateTests
{
    // Thresholds: twice the worst over Linux x64, Windows x64 and macOS arm64, rounded up at the second significant digit
    // (#997, the MEASURE lines of the CI logs). DSS-13 (CI run 50045422244, 2026-12-17): 1.467e-13 rad (the three),
    // 1.378e-13 relative (Linux, Windows; macOS 1.377e-13), 4.759e-10 m/s (macOS; Linux and Windows 4.732e-10), the Moon
    // with a light-time correction, which the library corrects on its reference-body path as spkaps (#491; LRO, read by
    // spkezr_c, within 3.8e-16 rad). The sites from coordinates on WGS84, the Earth's geodetic datum since #995 (decided by
    // S. Guillet, 2026-12-17; the references of tools/topocentric_reference --datum wgs84), measured on Linux x64:
    // 1.114e-13 rad, 6.549e-12 relative, 1.214e-7 m/s, against azlcpo_c 1.110e-13 rad and 1.432e-14 relative in range (on
    // the ellipsoid of pck00011 before: 9.633e-14 rad, 6.554e-12, 1.214e-7 m/s, 9.301e-14 rad and 1.025e-14, the three)
    private const double KernelPositionAngle = 3.0e-13;
    private const double KernelVelocityRelative = 2.8e-13;
    private const double KernelRangeRate = 9.6e-10;
    private const double CoordinatePositionAngle = 2.3e-13;
    private const double CoordinateVelocityRelative = 1.4e-11;
    private const double CoordinateRangeRate = 2.5e-7;
    private const double CoordinateHorizontalAngle = 2.3e-13;
    private const double CoordinateRangeRelative = 2.9e-14;

    private readonly ITestOutputHelper _output;
    private readonly JsonElement _reference;
    private readonly CelestialBody _earth;
    private readonly CelestialBody _moon;
    private readonly Spacecraft _lro;

    public TopocentricStateTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
        TestKernels.EnsureLro();
        _reference = JsonDocument.Parse(File.ReadAllText("Data/TopocentricReference/topocentric_reference.json")).RootElement;
        _earth = new CelestialBody(PlanetsAndMoons.Earth);
        _moon = new CelestialBody(PlanetsAndMoons.Moon);
        _lro = new Spacecraft(-85, "LRO", epoch: new TimeSystem.Time(2023, 12, 20, 0, 0, 0, TimeScale.TDB));
    }

    private ILocalizable Target(string name) => name switch
    {
        "MOON" => _moon,
        "LRO" => _lro,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null)
    };

    private static Aberration ParseAberration(string text) => Enum.GetValues<Aberration>().Single(a => a.GetDescription() == text);

    private static double[] Values(JsonElement row, string name) => row.GetProperty(name).EnumerateArray().Select(e => e.GetDouble()).ToArray();

    private static double Angle(in Vector3 a, in Vector3 b) => System.Math.Atan2(a.Cross(b).Magnitude(), a.Dot(b));

    [Fact]
    public void KernelSiteAgainstSpice()
    {
        var site = new Site(13, "DSS-13", _earth);
        double worstAngle = 0.0, worstVelocity = 0.0, worstRangeRate = 0.0;
        foreach (var row in _reference.GetProperty("kernelSite").EnumerateArray())
        {
            var epoch = TimeSystem.Time.CreateTdb(row.GetProperty("et").GetDouble());
            var aberration = ParseAberration(row.GetProperty("aberration").GetString());
            var state = site.GetTopocentricState(epoch, Target(row.GetProperty("target").GetString()), aberration);
            var enu = Values(row, "enu");
            var expectedPosition = new Vector3(enu[0], enu[1], enu[2]);
            var expectedVelocity = new Vector3(enu[3], enu[4], enu[5]);
            worstAngle = System.Math.Max(worstAngle, Angle(state.Position, expectedPosition));
            worstVelocity = System.Math.Max(worstVelocity, (state.Velocity - expectedVelocity).Magnitude() / expectedVelocity.Magnitude());
            worstRangeRate = System.Math.Max(worstRangeRate, System.Math.Abs(state.RangeRate - row.GetProperty("rangeRate").GetDouble()));
        }

        _output.WriteLine($"MEASURE #997 DSS-13 East-North-Up against SPICE: position {worstAngle:E3} rad, velocity {worstVelocity:E3} relative, " +
                          $"range rate {worstRangeRate:E3} m/s");
        Assert.True(worstAngle <= KernelPositionAngle, $"{worstAngle:E3} rad");
        Assert.True(worstVelocity <= KernelVelocityRelative, $"{worstVelocity:E3}");
        Assert.True(worstRangeRate <= KernelRangeRate, $"{worstRangeRate:E3} m/s");
    }

    [Fact]
    public void CoordinateSitesAgainstSpice()
    {
        var sites = new Dictionary<string, Site>();
        double worstAngle = 0.0, worstVelocity = 0.0, worstRangeRate = 0.0, worstHorizontal = 0.0, worstRange = 0.0;
        foreach (var row in _reference.GetProperty("coordinateSites").EnumerateArray())
        {
            string name = row.GetProperty("site").GetString();
            if (!sites.TryGetValue(name, out var site))
            {
                site = new Site(900 + sites.Count, "T997_" + sites.Count, _earth, new Planetodetic(row.GetProperty("longitude").GetDouble(),
                    row.GetProperty("latitude").GetDouble(), row.GetProperty("altitude").GetDouble()));
                sites[name] = site;
            }

            var epoch = TimeSystem.Time.CreateTdb(row.GetProperty("et").GetDouble());
            var aberration = ParseAberration(row.GetProperty("aberration").GetString());
            var target = Target(row.GetProperty("target").GetString());
            var state = site.GetTopocentricState(epoch, target, aberration);
            var enu = Values(row, "enu");
            var expectedPosition = new Vector3(enu[0], enu[1], enu[2]);
            var expectedVelocity = new Vector3(enu[3], enu[4], enu[5]);
            worstAngle = System.Math.Max(worstAngle, Angle(state.Position, expectedPosition));
            worstVelocity = System.Math.Max(worstVelocity, (state.Velocity - expectedVelocity).Magnitude() / expectedVelocity.Magnitude());
            worstRangeRate = System.Math.Max(worstRangeRate, System.Math.Abs(state.RangeRate - row.GetProperty("rangeRate").GetDouble()));

            if (row.TryGetProperty("azimuth", out var azimuth))
            {
                // azlcpo_c: the azimuth clockwise from the north, the elevation above the plane normal to the geodetic normal
                var horizontal = site.GetHorizontalCoordinates(epoch, target, aberration);
                double elevation = row.GetProperty("elevation").GetDouble();
                var expected = Direction(azimuth.GetDouble(), elevation);
                worstHorizontal = System.Math.Max(worstHorizontal, Angle(Direction(horizontal.Azimuth, horizontal.Elevation), expected));
                double range = row.GetProperty("range").GetDouble();
                worstRange = System.Math.Max(worstRange, System.Math.Abs(horizontal.Range - range) / range);
                Assert.Equal(state.RangeRate, horizontal.RangeRate);
            }
        }

        _output.WriteLine($"MEASURE #997 sites from coordinates East-North-Up against SPICE: position {worstAngle:E3} rad, velocity " +
                          $"{worstVelocity:E3} relative, range rate {worstRangeRate:E3} m/s; horizontal against azlcpo: direction " +
                          $"{worstHorizontal:E3} rad, range {worstRange:E3} relative");
        Assert.True(worstAngle <= CoordinatePositionAngle, $"{worstAngle:E3} rad");
        Assert.True(worstVelocity <= CoordinateVelocityRelative, $"{worstVelocity:E3}");
        Assert.True(worstRangeRate <= CoordinateRangeRate, $"{worstRangeRate:E3} m/s");
        Assert.True(worstHorizontal <= CoordinateHorizontalAngle, $"{worstHorizontal:E3} rad");
        Assert.True(worstRange <= CoordinateRangeRelative, $"{worstRange:E3}");
    }

    // The unit vector of an azimuth (from the north toward the east) and an elevation, on East-North-Up axes
    private static Vector3 Direction(double azimuth, double elevation) =>
        new(System.Math.Cos(elevation) * System.Math.Sin(azimuth), System.Math.Cos(elevation) * System.Math.Cos(azimuth), System.Math.Sin(elevation));

    public static IEnumerable<object[]> Permutations()
    {
        foreach (var site in new[] { "DSS-13", "equator", "north pole", "south pole" })
        foreach (var target in new[] { "MOON", "LRO" })
        foreach (var aberration in new[] { Aberration.None, Aberration.LT, Aberration.LtS, Aberration.CnS, Aberration.XLT, Aberration.XcnS })
        {
            yield return [site, target, aberration];
        }
    }

    private Site BuildSite(string name) => name switch
    {
        "DSS-13" => new Site(13, "DSS-13", _earth),
        "equator" => new Site(971, "T997_EQUATOR", _earth, new Planetodetic(0.3, 0.0, 0.0)),
        "north pole" => new Site(972, "T997_NORTH", _earth, new Planetodetic(2.1, IO.Astrodynamics.Constants.HalfPi, 50.0)),
        "south pole" => new Site(973, "T997_SOUTH", _earth, new Planetodetic(-1.0, -IO.Astrodynamics.Constants.HalfPi, 2800.0)),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null)
    };

    [Theory]
    [MemberData(nameof(Permutations))]
    public void AxesArePermutationsOfTheSiteFrame(string siteName, string targetName, Aberration aberration)
    {
        var site = BuildSite(siteName);
        var target = Target(targetName);
        var epoch = new TimeSystem.Time(2023, 12, 20, 3, 0, 0, TimeScale.TDB);
        var siteState = target.GetEphemeris(epoch, site, site.Frame, aberration);
        var (p, v) = (siteState.Position, siteState.Velocity);

        var nwu = site.GetTopocentricState(epoch, target, aberration, TopocentricAxes.NorthWestUp);
        var enu = site.GetTopocentricState(epoch, target, aberration, TopocentricAxes.EastNorthUp);
        var ned = site.GetTopocentricState(epoch, target, aberration, TopocentricAxes.NorthEastDown);
        var horizontal = site.GetHorizontalCoordinates(epoch, target, aberration);

        Assert.Equal(TopocentricAxes.NorthWestUp, nwu.Axes);
        Assert.Equal(TopocentricAxes.EastNorthUp, enu.Axes);
        Assert.Equal(TopocentricAxes.NorthEastDown, ned.Axes);
        Assert.Equal(p, nwu.Position);
        Assert.Equal(v, nwu.Velocity);
        Assert.Equal(new Vector3(-p.Y, p.X, p.Z), enu.Position);
        Assert.Equal(new Vector3(-v.Y, v.X, v.Z), enu.Velocity);
        Assert.Equal(new Vector3(p.X, -p.Y, -p.Z), ned.Position);
        Assert.Equal(new Vector3(v.X, -v.Y, -v.Z), ned.Velocity);
        foreach (var state in new[] { nwu, enu, ned })
        {
            LabelAssert.Equal(epoch, state.Epoch);
            // The range and range rate of every axes those of the horizontal coordinates, bit for bit, and those of the
            // components of the axes themselves
            Assert.Equal(horizontal.Range, state.Range);
            Assert.Equal(horizontal.RangeRate, state.RangeRate);
            Assert.Equal(state.Position.Magnitude(), state.Range);
            Assert.Equal(state.Position.Dot(state.Velocity) / state.Range, state.RangeRate);
        }

        // The azimuth, the elevation and the range of the horizontal coordinates: the expressions before #997, bit for bit
        double azimuth = -System.Math.Atan2(p.Y, p.X);
        if (azimuth < 0)
        {
            azimuth += IO.Astrodynamics.Constants.TwoPi;
        }

        Assert.Equal(azimuth, horizontal.Azimuth);
        Assert.Equal(System.Math.Asin(p.Z / p.Magnitude()), horizontal.Elevation);
        Assert.Equal(p.Magnitude(), horizontal.Range);
        LabelAssert.Equal(epoch, horizontal.Epoch);
        Assert.True(double.IsFinite(horizontal.RangeRate));
    }

    [Fact]
    public void DefaultsAreEastNorthUpWithoutCorrection()
    {
        var site = BuildSite("equator");
        var epoch = new TimeSystem.Time(2023, 12, 20, 3, 0, 0, TimeScale.TDB);
        var state = site.GetTopocentricState(epoch, _moon);
        var explicitState = site.GetTopocentricState(epoch, _moon, Aberration.None, TopocentricAxes.EastNorthUp);
        Assert.Equal(TopocentricAxes.EastNorthUp, state.Axes);
        Assert.Equal(explicitState.Position, state.Position);
        Assert.Equal(explicitState.Velocity, state.Velocity);
    }

    [Fact]
    public void ATargetAtTheSiteHasNoRangeRate()
    {
        var site = BuildSite("equator");
        var epoch = new TimeSystem.Time(2023, 12, 20, 3, 0, 0, TimeScale.TDB);
        var state = site.GetTopocentricState(epoch, site);
        Assert.Equal(0.0, state.Range);
        Assert.True(double.IsNaN(state.RangeRate));
        var horizontal = site.GetHorizontalCoordinates(epoch, site, Aberration.None);
        Assert.Equal(0.0, horizontal.Range);
        Assert.Equal(0.0, horizontal.Azimuth);
        Assert.True(double.IsNaN(horizontal.Elevation));
        Assert.True(double.IsNaN(horizontal.RangeRate));
    }

    [Fact]
    public void Arguments()
    {
        var site = BuildSite("equator");
        var epoch = new TimeSystem.Time(2023, 12, 20, 3, 0, 0, TimeScale.TDB);
        Assert.Equal("target", Assert.Throws<ArgumentNullException>(() => site.GetTopocentricState(epoch, null)).ParamName);
        Assert.Equal("axes", Assert.Throws<ArgumentOutOfRangeException>(() => site.GetTopocentricState(epoch, _moon, Aberration.None, (TopocentricAxes)3)).ParamName);
        // The constructor's own guard, which GetTopocentricState's check of the axes keeps off the public path
        Assert.Equal("axes", Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TopocentricState(epoch, (TopocentricAxes)(-1), new Vector3(1.0, 2.0, 3.0), Vector3.Zero)).ParamName);
    }

    [Fact]
    public void ValueSemantics()
    {
        var site = BuildSite("equator");
        var epoch = new TimeSystem.Time(2023, 12, 20, 3, 0, 0, TimeScale.TDB);
        var a = site.GetTopocentricState(epoch, _moon);
        var b = site.GetTopocentricState(epoch, _moon);
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, site.GetTopocentricState(epoch, _moon, Aberration.None, TopocentricAxes.NorthEastDown));
        Assert.Contains("RangeRate", a.ToString());
    }
}
