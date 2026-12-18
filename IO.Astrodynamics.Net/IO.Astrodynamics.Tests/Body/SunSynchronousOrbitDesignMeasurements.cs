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
/// Measurements of the design of #1008 (the two present <c>SunSynchronousOrbit</c> overloads), not a test of a feature:
/// over the 96 epochs of the design of #1000 (the 1st and 15th of each month of 2021 and 2025, 00:00 TDB), the present
/// <see cref="CelestialBody.SunSynchronousOrbit(double, double, Time)"/> and
/// <see cref="CelestialBody.SunSynchronousOrbit(double, Time, int)"/> against the orbit option (a) would rebuild them
/// on, the overloads of #1000 with a true LTDN of 06:00, the satellite at the descending node and ω = 270° from the node
/// on the equator of date. Each <c>NODES</c> line gives the ET, the right ascension of the ascending node and the
/// inclination in ICRF, which <c>tools/local_solar_time_reference</c> (<c>lst_ref nodes</c>) reads to compute the local
/// times with CSPICE alone. Removed at the implementation.
/// </summary>
public class SunSynchronousOrbitDesignMeasurements
{
    private const double A = 7080636.3;
    private const double E = 0.0001724;
    private const int OrbitsPerDay = 14;
    private static readonly TimeSpan Dawn = TimeSpan.FromHours(6.0);
    private const double Omega = IO.Astrodynamics.Constants.PI + IO.Astrodynamics.Constants.HalfPi;

    private readonly ITestOutputHelper _output;

    public SunSynchronousOrbitDesignMeasurements(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    // The inclination of the orbit plane against the equator of the body-fixed frame at the epoch
    private static double InclinationOfDate(CelestialBody body, KeplerianElements orbit)
    {
        var sv = orbit.ToStateVector();
        var h = sv.Position.Cross(sv.Velocity).Rotate(Frames.Frame.ICRF.ToFrame(body.Frame, orbit.Epoch).Rotation);
        return System.Math.Acos(h.Z / h.Magnitude());
    }

    // The drift of the local time of the node, s of local time per day: the J2 nodal rate about the pole of date
    // (−3/2 n J2 (R/p)² cos i) minus the mean motion of the body about the Sun
    private static double DriftSecondsPerDay(CelestialBody body, KeplerianElements orbit, double sunMeanMotion)
    {
        double a = orbit.SemiMajorAxis(), e = orbit.Eccentricity();
        double p = a * (1 - e * e);
        double n = System.Math.Sqrt(body.GM / (a * a * a));
        double nodeRate = -1.5 * n * body.J2 * System.Math.Pow(body.EquatorialRadius / p, 2) * System.Math.Cos(InclinationOfDate(body, orbit));
        return (nodeRate - sunMeanMotion) * 86400.0 * 86400.0 / IO.Astrodynamics.Constants.TwoPi;
    }

    private static double DayDifference(TimeSpan a, TimeSpan b)
    {
        double d = (a - b).TotalSeconds % 86400.0;
        if (d > 43200.0) d -= 86400.0;
        if (d < -43200.0) d += 86400.0;
        return d;
    }

    [Fact]
    public void PresentAgainstRebuilt()
    {
        var earth = TestHelpers.Earth;
        double maxLtdnMove = 0, minLtdnMoveDawnHalf = double.MaxValue, maxLtdnMoveDawnHalf = 0;
        double maxIcrfInclinationMove = 0, maxPositionMoveDawnHalf = 0, maxVelocityMoveDawnHalf = 0;
        double maxPresentInclinationOfDate = 0, maxRebuiltInclinationOfDate = 0;
        double minPresentDrift = double.MaxValue, maxPresentDrift = double.MinValue, minRebuiltDrift = double.MaxValue, maxRebuiltDrift = double.MinValue;
        int duskHalf = 0;
        foreach (int year in new[] { 2021, 2025 })
        {
            for (int month = 1; month <= 12; month++)
            {
                foreach (int day in new[] { 1, 15 })
                {
                    var epoch = new TimeSystem.Time(year, month, day, TimeScale.TDB);
                    double sunMeanMotion = earth.GetEphemeris(epoch, Stars.SunBody, Frames.Frame.ICRF, Aberration.LT).MeanMotion();
                    foreach (var (name, present, rebuilt) in new[]
                             {
                                 ("a-e", earth.SunSynchronousOrbit(A, E, epoch), earth.SunSynchronousOrbit(A, E, epoch, Dawn, OrbitalNode.Descending, SolarTimeKind.True, Omega)),
                                 ("phased14", earth.SunSynchronousOrbit(E, epoch, OrbitsPerDay),
                                     earth.SunSynchronousOrbit(E, epoch, OrbitsPerDay, Dawn, OrbitalNode.Descending, SolarTimeKind.True, Omega))
                             })
                    {
                        var ps = present.ToStateVector();
                        var rs = rebuilt.ToStateVector();
                        double presentLtdn = DayDifference(present.Ltdn(), Dawn);
                        double rebuiltLtdn = DayDifference(rebuilt.Ltdn(), Dawn);
                        double ltdnMove = System.Math.Abs(DayDifference(rebuilt.Ltdn(), present.Ltdn()));
                        double di = System.Math.Abs(rebuilt.Inclination() - present.Inclination());
                        double dOmega = SpecialFunctions.NormalizeAngle(rebuilt.AscendingNode() - present.AscendingNode() + IO.Astrodynamics.Constants.PI) - IO.Astrodynamics.Constants.PI;
                        double dr = (rs.Position - ps.Position).Magnitude();
                        double dv = (rs.Velocity - ps.Velocity).Magnitude();
                        bool dawnHalf = System.Math.Abs(presentLtdn) < 3600.0;
                        if (dawnHalf)
                        {
                            minLtdnMoveDawnHalf = System.Math.Min(minLtdnMoveDawnHalf, ltdnMove);
                            maxLtdnMoveDawnHalf = System.Math.Max(maxLtdnMoveDawnHalf, ltdnMove);
                            maxPositionMoveDawnHalf = System.Math.Max(maxPositionMoveDawnHalf, dr);
                            maxVelocityMoveDawnHalf = System.Math.Max(maxVelocityMoveDawnHalf, dv);
                        }
                        else
                        {
                            duskHalf++;
                        }

                        maxLtdnMove = System.Math.Max(maxLtdnMove, ltdnMove);
                        maxIcrfInclinationMove = System.Math.Max(maxIcrfInclinationMove, di);
                        maxPresentInclinationOfDate = System.Math.Max(maxPresentInclinationOfDate, System.Math.Abs(InclinationOfDate(earth, present) - InclinationOfDate(earth, rebuilt)));
                        maxRebuiltInclinationOfDate = System.Math.Max(maxRebuiltInclinationOfDate, System.Math.Abs(InclinationOfDate(earth, rebuilt) - rebuilt.Inclination()));
                        double pd = DriftSecondsPerDay(earth, present, sunMeanMotion), rd = DriftSecondsPerDay(earth, rebuilt, sunMeanMotion);
                        minPresentDrift = System.Math.Min(minPresentDrift, pd);
                        maxPresentDrift = System.Math.Max(maxPresentDrift, pd);
                        minRebuiltDrift = System.Math.Min(minRebuiltDrift, rd);
                        maxRebuiltDrift = System.Math.Max(maxRebuiltDrift, rd);
                        _output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"ROW {epoch} {name} presentLtdn-06h={presentLtdn:F3} rebuiltLtdn-06h={rebuiltLtdn:E2} dI={di * IO.Astrodynamics.Constants.Rad2Deg:F4}deg dRaan={dOmega * IO.Astrodynamics.Constants.Rad2Deg:F4}deg dr={dr:F1}m dv={dv:F3}m/s driftPresent={pd:F3}s/d driftRebuilt={rd:E2}s/d"));
                        _output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"NODES {epoch.TimeSpanFromJ2000().TotalSeconds:R} {rebuilt.AscendingNode():R} {rebuilt.Inclination():R} rebuilt-{name}"));
                    }
                }
            }
        }

        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"MEASURE LTDN move, 06:00 half: {minLtdnMoveDawnHalf:F3} s to {maxLtdnMoveDawnHalf:F3} s; all: up to {maxLtdnMove:F3} s; samples in the 18:00 half: {duskHalf} of 96"));
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"MEASURE position move at the epoch, 06:00 half: {maxPositionMoveDawnHalf:F1} m, velocity {maxVelocityMoveDawnHalf:F4} m/s"));
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"MEASURE ICRF inclination move: up to {maxIcrfInclinationMove * IO.Astrodynamics.Constants.Rad2Deg:F4} deg; inclination of date present - rebuilt: up to {maxPresentInclinationOfDate * IO.Astrodynamics.Constants.Rad2Deg:F4} deg; rebuilt of date - ICRF: up to {maxRebuiltInclinationOfDate * IO.Astrodynamics.Constants.Rad2Deg:F4} deg"));
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"MEASURE drift of the local time of the node: present {minPresentDrift:F3} to {maxPresentDrift:F3} s/day, rebuilt {minRebuiltDrift:E2} to {maxRebuiltDrift:E2} s/day"));
    }
}
