// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// Measurements of the design of #1000 (local solar time, LTAN/LTDN, sun-synchronous orbits from the local time of the
/// node), not a test of the feature: the present <see cref="CelestialBody.SunSynchronousOrbit(double, double, Time)"/>
/// and <see cref="CelestialBody.SunSynchronousOrbit(double, Time, int)"/> are sampled over 2021 and 2025, and the
/// local time of their node computed by the prototype of the design (the Sun of <c>et2lst_c</c>, LT+S, and the node,
/// in the body-fixed frame of the body), with public members only. Each line also gives the ET, the right ascension of
/// the node and the inclination in ICRF, which <c>tools/local_solar_time_reference</c> (<c>lst_ref nodes</c>) reads to
/// compute the same local times with CSPICE alone. Removed or turned into the tests of the feature at the
/// implementation.
/// </summary>
public class LocalSolarTimeDesignMeasurements
{
    private readonly ITestOutputHelper _output;

    public LocalSolarTimeDesignMeasurements(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    // The prototype: local true solar time at the planetocentric east longitude, in seconds of [0, 86400)
    private static double TrueLocalSolarSeconds(CelestialBody body, double longitude, TimeSystem.Time epoch)
    {
        var sun = Stars.SunBody.GetEphemeris(epoch, body, body.Frame, Aberration.LtS).Position;
        double sunLongitude = System.Math.Atan2(sun.Y, sun.X);
        double angle = SpecialFunctions.NormalizeAngle(longitude - sunLongitude + IO.Astrodynamics.Constants.PI);
        return angle * 86400.0 / IO.Astrodynamics.Constants.TwoPi;
    }

    // The planetocentric longitude of the ascending node of the orbit plane, in the body-fixed frame at the epoch
    private static double NodeLongitude(CelestialBody body, KeplerianElements orbit)
    {
        var sv = orbit.ToStateVector();
        var h = sv.Position.Cross(sv.Velocity);
        var hb = h.Rotate(Frames.Frame.ICRF.ToFrame(body.Frame, orbit.Epoch).Rotation);
        var node = Vector3.VectorZ.Cross(hb);
        return System.Math.Atan2(node.Y, node.X);
    }

    [Fact]
    public void PresentSunSynchronousOrbits()
    {
        var earth = TestHelpers.Earth;
        double minTrue = double.MaxValue, maxTrue = double.MinValue;
        foreach (int year in new[] { 2021, 2025 })
        {
            for (int month = 1; month <= 12; month++)
            {
                foreach (int day in new[] { 1, 15 })
                {
                    var epoch = new TimeSystem.Time(year, month, day, TimeScale.TDB);
                    foreach (var (name, orbit) in new[]
                             {
                                 ("a-e", earth.SunSynchronousOrbit(7080636.3, 0.0001724, epoch)),
                                 ("phased14", earth.SunSynchronousOrbit(0.0001724, epoch, 14))
                             })
                    {
                        double ltan = TrueLocalSolarSeconds(earth, NodeLongitude(earth, orbit), epoch);
                        double ltdn = (ltan + 43200.0) % 86400.0;
                        minTrue = System.Math.Min(minTrue, ltdn);
                        maxTrue = System.Math.Max(maxTrue, ltdn);
                        _output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"NODES {epoch.TimeSpanFromJ2000().TotalSeconds:R} {orbit.AscendingNode():R} {orbit.Inclination():R} {name} trueLtdn={ltdn:F6}"));
                    }
                }
            }
        }

        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"MEASURE true LTDN of the present overloads: {minTrue:F3} s to {maxTrue:F3} s"));
    }

    [Theory]
    [InlineData("2000-01-01T12:00:00 TDB", 0.0, 42939.066359236)]
    [InlineData("2021-01-01T00:00:00 TDB", 90.0, 21324.585288493)]
    [InlineData("2026-03-20T06:30:00 TDB", -90.0, 1280.635660951)]
    public void PrototypeAgainstSpice(string epoch, double longitudeDeg, double spiceSeconds)
    {
        var earth = TestHelpers.Earth;
        double seconds = TrueLocalSolarSeconds(earth, longitudeDeg * IO.Astrodynamics.Constants.Deg2Rad, TimeSystem.Time.Parse(epoch));
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"MEASURE prototype - SPICE: {seconds - spiceSeconds:E3} s"));
    }
}
