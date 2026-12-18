// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// The local solar time of #1000 on the Earth (design PR #1009, approved by S. Guillet, 2026-12-17): the true solar time
/// against CSPICE <c>et2lst_c</c>'s arithmetic without its rounding to the second (the LT+S Sun in ITRF93, M1 of the
/// design: the correction whose seconds equal <c>et2lst_c</c>'s at every one of 36 000 samples), the mean solar time
/// against UT1 = UTC plus the longitude, the local time of the nodes against CSPICE (the node in ITRF93, the mean by Aoki
/// et al. 1982's mean Sun in the IAU 1976 mean equator of date), all from <c>tools/local_solar_time_reference</c>
/// (<c>lst_ref table</c>, <c>lst_ref nodes</c>, <c>lst_ref tle</c>), and the sun-synchronous orbits from the local time of
/// a node by their round trip and their closed form.
/// </summary>
public class LocalSolarTimeTests
{
    // Thresholds: twice the worst value over Linux, Windows and macOS arm64 of the MEASURE lines (CI logs; the same figures on
    // the three platforms in CI run 50047126216, 2026-12-17). A time of day is
    // rounded to the nearest tick, so a reference read at its sub-second value is within half a tick (5e-8 s) of it at best
    // (4.9e-8 s measured); the UTC of the mean is itself rounded to a tick (9.2e-8 s measured)
    private const double TrueThresholdSeconds = 1e-7;
    private const double MeanThresholdSeconds = 2e-7;
    private const double NodeTrueThresholdSeconds = 1e-6; // the harness prints the microsecond (5.0e-7 s measured)
    // The mean node of the harness is on the IAU 1976 mean equator of date, the library's on IAU 2006 (with the frame
    // bias): a tilt of the equator moves the node of a plane by the tilt times cot i, so the difference is divided by
    // max(1, |cot i|)
    private const double NodeMeanThresholdSeconds = 0.015; // 7.1e-3 s measured
    private const double RoundTripThresholdSeconds = 1e-7; // the tick of a TimeSpan (0 measured)
    // Landsat 8: the harness takes TEME as the true equator and equinox of date (the equation of the equinoxes, up to 1.2 s,
    // for the true value); 3.4e-2 s (mean) and 0.33 s (true) measured
    private const double LandsatMeanThresholdSeconds = 0.07;
    private const double LandsatTrueThresholdSeconds = 0.66;

    private static readonly string ReferenceDirectory = Path.Combine("Data", "LocalSolarTimeReference");

    private readonly ITestOutputHelper _output;

    public LocalSolarTimeTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    private static CelestialBody Earth => TestHelpers.Earth;

    // The difference of two times of day, in (−12 h, 12 h]
    internal static double DayDifference(TimeSpan actual, double expectedSeconds)
    {
        double d = actual.TotalSeconds - expectedSeconds;
        d -= 86400.0 * System.Math.Round(d / 86400.0);
        return d;
    }

    // Lines "BODY ET LON TRUE MEAN UTC FRACTION" of lst_ref table: the mean at the UTC instant UTC + FRACTION seconds past J2000
    // UTC, SPICE's conversion of the ET (deltet_c), since the TDB − TT series of Time (0.001658 sin(g + 0.0167 sin g)) and
    // deltet_c's differ by about 1e-6 s
    internal static IEnumerable<(string Body, double Et, double Longitude, double True, double Mean, double Utc, double Fraction)> Table() =>
        File.ReadLines(Path.Combine(ReferenceDirectory, "local_solar_times.txt"))
            .Select(line => line.Split(' '))
            .Select(f => (f[0], Number(f[1]), Number(f[2]), Number(f[3]), Number(f[4]), Number(f[5]), Number(f[6])));

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    internal static void AssertTimeOfDay(TimeSpan t)
    {
        Assert.InRange(t.Ticks, 0L, TimeSpan.TicksPerDay - 1);
    }

    [Fact]
    public void TrueLocalSolarTime_IsEt2lstArithmetic()
    {
        double worst = 0.0;
        int count = 0;
        foreach (var row in Table().Where(r => r.Body == "EARTH"))
        {
            var lst = Earth.LocalSolarTime(row.Longitude, TimeSystem.Time.Create(row.Et, TimeScale.TDB));
            AssertTimeOfDay(lst);
            worst = System.Math.Max(worst, System.Math.Abs(DayDifference(lst, row.True)));
            count++;
        }

        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"MEASURE true local solar time, Earth, {count} points: {worst:E3} s"));
        Assert.Equal(168, count);
        Assert.True(worst <= TrueThresholdSeconds, $"{worst:E3} s");
    }

    [Fact]
    public void MeanLocalSolarTime_IsUt1PlusLongitude()
    {
        double worst = 0.0;
        foreach (var row in Table().Where(r => r.Body == "EARTH"))
        {
            var utc = TimeSystem.Time.Create(row.Utc, TimeScale.UTC).AddSeconds(row.Fraction);
            var lst = Earth.LocalSolarTime(row.Longitude, utc, SolarTimeKind.Mean);
            AssertTimeOfDay(lst);
            worst = System.Math.Max(worst, System.Math.Abs(DayDifference(lst, row.Mean)));
        }

        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"MEASURE mean local solar time, Earth (UT1 = UTC): {worst:E3} s"));
        Assert.True(worst <= MeanThresholdSeconds, $"{worst:E3} s");
    }

    [Fact]
    public void LongitudeIsPeriodic()
    {
        var epoch = new TimeSystem.Time(2021, 6, 1, 3, 0, 0, TimeScale.TDB);
        foreach (var kind in new[] { SolarTimeKind.True, SolarTimeKind.Mean })
        {
            var reference = Earth.LocalSolarTime(1.0, epoch, kind);
            Assert.True(System.Math.Abs(DayDifference(Earth.LocalSolarTime(1.0 + 4.0 * IO.Astrodynamics.Constants.TwoPi, epoch, kind), reference.TotalSeconds)) < 1e-6);
            Assert.True(System.Math.Abs(DayDifference(Earth.LocalSolarTime(1.0 - IO.Astrodynamics.Constants.TwoPi, epoch, kind), reference.TotalSeconds)) < 1e-6);
            // ±π is one meridian
            Assert.True(System.Math.Abs(DayDifference(Earth.LocalSolarTime(-IO.Astrodynamics.Constants.PI, epoch, kind),
                Earth.LocalSolarTime(IO.Astrodynamics.Constants.PI, epoch, kind).TotalSeconds)) < 1e-6);
        }
    }

    [Fact]
    public void SiteLocalSolarTime_IsTheBodysAtItsLongitude()
    {
        var epoch = new TimeSystem.Time(2024, 2, 29, 17, 5, 0, TimeScale.UTC);
        var fromCoordinates = new Site(13, "LST_SITE", Earth, new Planetodetic(-2.1, 0.6, 120.0));
        var fromKernels = new Site(GroundStations.Dss13, Earth);
        foreach (var site in new[] { fromCoordinates, fromKernels })
        foreach (var kind in new[] { SolarTimeKind.True, SolarTimeKind.Mean })
        {
            Assert.Equal(Earth.LocalSolarTime(site.Planetodetic.Longitude, epoch, kind), site.LocalSolarTime(epoch, kind));
        }

        Assert.Equal(Earth.LocalSolarTime(fromCoordinates.Planetodetic.Longitude, epoch), fromCoordinates.LocalSolarTime(epoch));
    }

    [Fact]
    public void MeanMinusTrue_IsTheEquationOfTime()
    {
        // The published equation of time: about −14.2 min in mid-February, +16.4 min at the start of November
        var february = new TimeSystem.Time(2025, 2, 12, 12, 0, 0, TimeScale.UTC);
        var november = new TimeSystem.Time(2025, 11, 3, 12, 0, 0, TimeScale.UTC);
        double eotFebruary = DayDifference(Earth.LocalSolarTime(0.0, february), Earth.LocalSolarTime(0.0, february, SolarTimeKind.Mean).TotalSeconds);
        double eotNovember = DayDifference(Earth.LocalSolarTime(0.0, november), Earth.LocalSolarTime(0.0, november, SolarTimeKind.Mean).TotalSeconds);
        Assert.InRange(eotFebruary, -14.5 * 60.0, -14.0 * 60.0);
        Assert.InRange(eotNovember, 16.3 * 60.0, 16.6 * 60.0);
    }

    internal static IEnumerable<(double Et, double Raan, double Inclination, double TrueLtan, double MeanLtan)> Nodes() =>
        File.ReadLines(Path.Combine(ReferenceDirectory, "node_local_times.txt"))
            .Select(line => line.Split(' ').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray())
            .Select(f => (f[0], f[1], f[2], f[3], f[4]));

    [Fact]
    public void LocalTimeOfNodes_MatchSpice()
    {
        double worstTrue = 0.0, worstMean = 0.0;
        int count = 0;
        foreach (var n in Nodes())
        {
            var epoch = TimeSystem.Time.Create(n.Et, TimeScale.TDB);
            var orbit = new KeplerianElements(7000000.0, 0.0, n.Inclination, n.Raan, 0.0, 0.0, Earth, epoch, Frames.Frame.ICRF);
            foreach (var kind in new[] { SolarTimeKind.True, SolarTimeKind.Mean })
            {
                var ltan = orbit.Ltan(kind);
                var ltdn = orbit.Ltdn(kind);
                AssertTimeOfDay(ltan);
                AssertTimeOfDay(ltdn);
                Assert.Equal(TimeSpan.FromHours(12), TimeSpan.FromTicks((ltdn - ltan + TimeSpan.FromDays(1)).Ticks % TimeSpan.TicksPerDay));
            }

            worstTrue = System.Math.Max(worstTrue, System.Math.Abs(DayDifference(orbit.Ltan(), n.TrueLtan)));
            double amplification = System.Math.Max(1.0, System.Math.Abs(1.0 / System.Math.Tan(n.Inclination)));
            worstMean = System.Math.Max(worstMean, System.Math.Abs(DayDifference(orbit.Ltan(SolarTimeKind.Mean), n.MeanLtan)) / amplification);
            count++;
        }

        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"MEASURE LTAN, {count} planes: true {worstTrue:E3} s, mean {worstMean:E3} s / max(1, |cot i|)"));
        Assert.Equal(36, count);
        Assert.True(worstTrue <= NodeTrueThresholdSeconds, $"{worstTrue:E3} s");
        Assert.True(worstMean <= NodeMeanThresholdSeconds, $"{worstMean:E3} s");
    }

    [Fact]
    public void LocalTimeOfNode_OfAStateInAnotherFrame_IsTheSame()
    {
        // The plane of the inertial state, whatever the frame the parameters are given in
        var epoch = new TimeSystem.Time(2022, 8, 10, 6, 0, 0, TimeScale.TDB);
        var orbit = new KeplerianElements(7100000.0, 0.001, 1.71, 2.3, 0.4, 1.1, Earth, epoch, Frames.Frame.ICRF);
        var inEcliptic = orbit.ToStateVector().ToFrame(Frames.Frame.ECLIPJ2000);
        var inItrf = orbit.ToStateVector().ToFrame(Earth.Frame);
        foreach (var kind in new[] { SolarTimeKind.True, SolarTimeKind.Mean })
        {
            Assert.True(System.Math.Abs(DayDifference(inEcliptic.Ltan(kind), orbit.Ltan(kind).TotalSeconds)) < 1e-6);
            Assert.True(System.Math.Abs(DayDifference(inItrf.Ltan(kind), orbit.Ltan(kind).TotalSeconds)) < 1e-6);
        }
    }

    [Fact]
    public void Landsat8_LocalTimeOfDescendingNode()
    {
        // CelesTrak's TLE of Landsat 8 (39084) of 2026-12-16, read by SGP4 at 2026-05-01T00:00 UTC, inside the coverage of the
        // Earth's binary PCK of the tests. References: lst_ref tle "2026-05-01 00:00:00 UTC" (CSPICE's SGP4; TEME taken as the
        // true equator and equinox of date for the true value, within the equation of the equinoxes, 1.2 s). The mission's mean
        // LTDN is specified 10:00 ± 15 min (USGS, Landsat 8 Data Users Handbook, confirmed by S. Guillet, 2026-12-18).
        var tle = Tle.Load(Path.Combine(ReferenceDirectory, "landsat8_2026-12-16.tle"));
        var state = tle.ToOsculating(new TimeSystem.Time(2026, 5, 1, 0, 0, 0, TimeScale.UTC));
        var mean = state.Ltdn(SolarTimeKind.Mean);
        var truth = state.Ltdn();
        double meanDifference = DayDifference(mean, 36755.178704);
        double trueDifference = DayDifference(truth, 36926.552799);
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"MEASURE Landsat 8 LTDN at 2026-05-01: mean {mean} ({meanDifference:E3} s), true {truth} ({trueDifference:E3} s)"));
        Assert.True(System.Math.Abs(meanDifference) <= LandsatMeanThresholdSeconds, $"{meanDifference:E3} s");
        Assert.True(System.Math.Abs(trueDifference) <= LandsatTrueThresholdSeconds, $"{trueDifference:E3} s");
        Assert.InRange(mean, TimeSpan.FromHours(10) - TimeSpan.FromMinutes(15), TimeSpan.FromHours(10) + TimeSpan.FromMinutes(15));
    }

    public static IEnumerable<object[]> RoundTripCases()
    {
        foreach (var kind in new[] { SolarTimeKind.True, SolarTimeKind.Mean })
        foreach (var node in new[] { OrbitalNode.Ascending, OrbitalNode.Descending })
        foreach (double hours in new[] { 0.0, 6.0, 10.5, 13.5, 22.5 })
            yield return [kind, node, hours];
    }

    [Theory]
    [MemberData(nameof(RoundTripCases))]
    public void SunSynchronousOrbit_FromLocalTimeOfNode_RoundTrips(SolarTimeKind kind, OrbitalNode node, double hours)
    {
        var localTime = TimeSpan.FromHours(hours);
        double worst = 0.0;
        foreach (var epoch in new[] { new TimeSystem.Time(2021, 3, 20, 9, 0, 0, TimeScale.TDB), new TimeSystem.Time(2025, 9, 1, 0, 0, 0, TimeScale.UTC) })
        {
            var orbit = Earth.SunSynchronousOrbit(7080636.3, 0.0012, epoch, localTime, node, kind);
            LabelAssert.Equal(epoch, orbit.Epoch);
            Assert.Equal(Frames.Frame.ICRF, orbit.Frame);
            var read = node == OrbitalNode.Ascending ? orbit.Ltan(kind) : orbit.Ltdn(kind);
            worst = System.Math.Max(worst, System.Math.Abs(DayDifference(read, localTime.TotalSeconds)));

            // The satellite at the node of the equator of the kind (the body-fixed frame, or the mean equator of date),
            // crossing it in the direction of the node
            var (position, velocity) = OnEquatorOfKind(orbit, kind, epoch);
            Assert.True(System.Math.Abs(position.Z) < 1e-9 * position.Magnitude(), $"{position.Z} m");
            Assert.Equal(node == OrbitalNode.Ascending ? 1 : -1, System.Math.Sign(velocity.Z));
        }

        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"MEASURE round trip {kind} {node} {hours} h: {worst:E3} s"));
        Assert.True(worst <= RoundTripThresholdSeconds, $"{worst:E3} s");
    }

    // The inertial position and velocity in the axes of the equator of a kind: ITRF93's (true), the mean equator and equinox
    // of date (mean)
    private static (Vector3 Position, Vector3 Velocity) OnEquatorOfKind(KeplerianElements orbit, SolarTimeKind kind, TimeSystem.Time epoch)
    {
        var sv = orbit.ToStateVector().ToFrame(Frames.Frame.ICRF);
        if (kind == SolarTimeKind.Mean)
        {
            var m = SolarTimes.IcrfToMeanOfDate(epoch);
            return (m * sv.Position, m * sv.Velocity);
        }

        var q = Frames.Frame.ICRF.ToFrame(Earth.Frame, epoch).Rotation;
        return (sv.Position.Rotate(q), sv.Velocity.Rotate(q));
    }

    [Theory]
    [InlineData(SolarTimeKind.True)]
    [InlineData(SolarTimeKind.Mean)]
    public void SunSynchronousOrbit_InclinationAgainstTheEquatorOfDate_IsTheClosedForm(SolarTimeKind kind)
    {
        // cos i = 2 a^3.5 (1 − e²)² n / (3 √GM (−J2) R²), n the mean motion of the Earth about the Sun, i against the pole of
        // ITRF93 at the epoch (the overloads removed by #1008 took it against ICRF)
        var epoch = new TimeSystem.Time(2021, 11, 22, 0, 0, 0, TimeScale.TDB);
        double a = 7080636.3, e = 0.0012;
        var orbit = Earth.SunSynchronousOrbit(a, e, epoch, TimeSpan.FromHours(10.5), OrbitalNode.Descending, kind);
        double n = Earth.GetEphemeris(epoch, Stars.SunBody, Frames.Frame.ICRF, Aberration.LT).MeanMotion();
        double expected = System.Math.Acos(2.0 * System.Math.Pow(a, 3.5) * System.Math.Pow(1 - e * e, 2) * n
                                           / (3.0 * System.Math.Sqrt(Earth.GM) * -Earth.J2 * Earth.EquatorialRadius * Earth.EquatorialRadius));
        var (position, velocity) = OnEquatorOfKind(orbit, kind, epoch);
        var h = position.Cross(velocity);
        double inclination = System.Math.Acos(h.Z / h.Magnitude());
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"MEASURE inclination {kind}: {inclination - expected:E3} rad against the equator of the kind; ICRF {orbit.Inclination() - expected:E3} rad"));
        Assert.True(System.Math.Abs(inclination - expected) < 1e-12, $"{inclination - expected:E3}");
        Assert.Equal(a, orbit.SemiMajorAxis());
        Assert.Equal(e, orbit.Eccentricity(), 15);
        // The satellite at the descending node (u = π)
        Assert.Equal(-1, System.Math.Sign(velocity.Z));
    }

    [Fact]
    public void SunSynchronousOrbit_ArgumentOfPeriapsis_IsFromTheNodeOfTheEquatorOfDate()
    {
        var epoch = new TimeSystem.Time(2023, 4, 4, 0, 0, 0, TimeScale.TDB);
        foreach (double omega in new[] { 0.0, IO.Astrodynamics.Constants.HalfPi, 4.0 })
        {
            var orbit = Earth.SunSynchronousOrbit(7000000.0, 0.01, epoch, TimeSpan.FromHours(18), argumentOfPeriapsis: omega);
            // At the ascending node the true anomaly is −ω
            Assert.Equal(SpecialFunctions.NormalizeAngle(-omega), orbit.TrueAnomaly(), 9);
            // The periapsis vector's argument of latitude on the equator of date is ω
            var p = orbit.PerigeeVector().Rotate(Frames.Frame.ICRF.ToFrame(Earth.Frame, epoch).Rotation);
            var sv = orbit.ToStateVector().ToFrame(Frames.Frame.ICRF);
            var h = sv.Position.Cross(sv.Velocity).Rotate(Frames.Frame.ICRF.ToFrame(Earth.Frame, epoch).Rotation);
            var nodeDirection = Vector3.VectorZ.Cross(h).Normalize();
            double u = System.Math.Atan2(p.Dot(h.Cross(nodeDirection).Normalize()), p.Dot(nodeDirection));
            Assert.Equal(0.0, SpecialFunctions.NormalizeAngle(u - omega + 1e-3) - 1e-3, 9);
        }
    }

    [Fact]
    public void PhasedSunSynchronousOrbit_SemiMajorAxis_IsNbOrbitPerDayPerTrueSolarDay()
    {
        // a = ∛(GM (T / n)² / 4π²), T the true solar day of the epoch
        var epoch = new TimeSystem.Time(2021, 11, 22, 0, 0, 0, TimeScale.TDB);
        double t = Earth.TrueSolarDay(epoch).TotalSeconds / 14;
        double expected = System.Math.Cbrt(t * t * Earth.GM / (4 * IO.Astrodynamics.Constants.PI * IO.Astrodynamics.Constants.PI));
        foreach (var kind in new[] { SolarTimeKind.True, SolarTimeKind.Mean })
        {
            var phased = Earth.SunSynchronousOrbit(0.0001724, epoch, 14, TimeSpan.FromHours(22.5), OrbitalNode.Ascending, kind);
            Assert.Equal(expected, phased.SemiMajorAxis());
            Assert.True(System.Math.Abs(DayDifference(phased.Ltan(kind), TimeSpan.FromHours(22.5).TotalSeconds)) <= RoundTripThresholdSeconds);
        }
    }

    [Fact]
    public void SunSynchronousOrbit_DawnDuskMigration_IsAtTheDescendingNodeAt0600AllYear()
    {
        // The migration line of the overloads removed by #1008 (decided by S. Guillet, 2026-12-18): a true LTDN of 06:00 the
        // whole year, on both sides of the equinoxes where the removed overloads flipped to 18:00, the satellite at its
        // descending node with ν = 270° (ω = 3π/2 from the node on the equator of date), the sun-synchronous inclination on
        // the equator of date, and the phased overload at the semi-major axis of 14 orbits per true solar day. The local
        // time against CSPICE: lst_ref nodes gives 06:00:00.000000 for the 96 orbits of the design (PR #1025)
        const double omega = IO.Astrodynamics.Constants.PI + IO.Astrodynamics.Constants.HalfPi;
        foreach (var (month, day) in new[] { (1, 1), (3, 15), (4, 1), (9, 15), (10, 1), (11, 22) })
        {
            var epoch = new TimeSystem.Time(2021, month, day, TimeScale.TDB);
            double n = Earth.GetEphemeris(epoch, Stars.SunBody, Frames.Frame.ICRF, Aberration.LT).MeanMotion();
            foreach (var orbit in new[]
                     {
                         Earth.SunSynchronousOrbit(7080636.3, 0.0001724, epoch, TimeSpan.FromHours(6), OrbitalNode.Descending, argumentOfPeriapsis: omega),
                         Earth.SunSynchronousOrbit(0.0001724, epoch, 14, TimeSpan.FromHours(6), OrbitalNode.Descending, argumentOfPeriapsis: omega)
                     })
            {
                Assert.True(System.Math.Abs(DayDifference(orbit.Ltdn(), 6 * 3600.0)) <= RoundTripThresholdSeconds);
                Assert.Equal(270.0, orbit.TrueAnomaly() * IO.Astrodynamics.Constants.Rad2Deg, 9);
                var (position, velocity) = OnEquatorOfKind(orbit, SolarTimeKind.True, epoch);
                Assert.True(System.Math.Abs(position.Z) < 1e-9 * position.Magnitude(), $"{position.Z} m");
                Assert.Equal(-1, System.Math.Sign(velocity.Z));
                double a = orbit.SemiMajorAxis(), e = orbit.Eccentricity();
                double expected = System.Math.Acos(2.0 * System.Math.Pow(a, 3.5) * System.Math.Pow(1 - e * e, 2) * n
                                                   / (3.0 * System.Math.Sqrt(Earth.GM) * -Earth.J2 * Earth.EquatorialRadius * Earth.EquatorialRadius));
                var h = position.Cross(velocity);
                Assert.True(System.Math.Abs(System.Math.Acos(h.Z / h.Magnitude()) - expected) < 1e-12);
            }
        }
    }

    [Fact]
    public void Exceptions()
    {
        var epoch = new TimeSystem.Time(2021, 1, 1, TimeScale.TDB);
        Assert.Equal("longitude", Assert.Throws<ArgumentOutOfRangeException>(() => Earth.LocalSolarTime(double.NaN, epoch)).ParamName);
        Assert.Equal("longitude", Assert.Throws<ArgumentOutOfRangeException>(() => Earth.LocalSolarTime(double.PositiveInfinity, epoch)).ParamName);
        Assert.Equal("kind", Assert.Throws<ArgumentOutOfRangeException>(() => Earth.LocalSolarTime(0.0, epoch, (SolarTimeKind)7)).ParamName);
        Assert.Throws<InvalidOperationException>(() => Stars.SunBody.LocalSolarTime(0.0, epoch));

        var orbit = new KeplerianElements(7000000.0, 0.0, 1.0, 1.0, 0.0, 0.0, Earth, epoch, Frames.Frame.ICRF);
        Assert.Equal("kind", Assert.Throws<ArgumentOutOfRangeException>(() => orbit.Ltan((SolarTimeKind)(-1))).ParamName);
        var aboutBarycenter = new KeplerianElements(7000000.0, 0.0, 1.0, 1.0, 0.0, 0.0, Barycenters.EarthBarycenter, epoch, Frames.Frame.ICRF);
        Assert.Throws<InvalidOperationException>(() => aboutBarycenter.Ltan());
        var mean = new KeplerianElements(7000000.0, 0.0, 1.0, 1.0, 0.0, 0.0, Earth, epoch, Frames.Frame.ICRF, OrbitalElementsType.Mean);
        Assert.Throws<InvalidOperationException>(() => mean.Ltdn());
        // A plane on the equator of date (its inertial angular momentum along the pole of ITRF93 at the epoch) holds no node
        var pole = Vector3.VectorZ.Rotate(Earth.Frame.ToFrame(Frames.Frame.ICRF, epoch).Rotation);
        var radial = pole.Cross(Vector3.VectorX).Normalize();
        var equatorial = new StateVector(7000000.0 * radial, 7500.0 * pole.Cross(radial), Earth, epoch, Frames.Frame.ICRF);
        Assert.Throws<InvalidOperationException>(() => equatorial.Ltan());

        Assert.Equal("localTimeOfNode", Assert.Throws<ArgumentOutOfRangeException>(() =>
            Earth.SunSynchronousOrbit(7000000.0, 0.0, epoch, TimeSpan.FromDays(1))).ParamName);
        Assert.Equal("localTimeOfNode", Assert.Throws<ArgumentOutOfRangeException>(() =>
            Earth.SunSynchronousOrbit(7000000.0, 0.0, epoch, TimeSpan.FromTicks(-1))).ParamName);
        Assert.Equal("eccentricity", Assert.Throws<ArgumentOutOfRangeException>(() =>
            Earth.SunSynchronousOrbit(7000000.0, double.NaN, epoch, TimeSpan.Zero)).ParamName);
        Assert.Equal("eccentricity", Assert.Throws<ArgumentOutOfRangeException>(() =>
            Earth.SunSynchronousOrbit(7000000.0, -0.1, epoch, TimeSpan.Zero)).ParamName);
        Assert.Equal("eccentricity", Assert.Throws<ArgumentOutOfRangeException>(() =>
            Earth.SunSynchronousOrbit(7000000.0, 1.0, epoch, TimeSpan.Zero)).ParamName);
        Assert.Equal("node", Assert.Throws<ArgumentOutOfRangeException>(() =>
            Earth.SunSynchronousOrbit(7000000.0, 0.0, epoch, TimeSpan.Zero, (OrbitalNode)2)).ParamName);
        Assert.Equal("kind", Assert.Throws<ArgumentOutOfRangeException>(() =>
            Earth.SunSynchronousOrbit(7000000.0, 0.0, epoch, TimeSpan.Zero, kind: (SolarTimeKind)2)).ParamName);
        Assert.Equal("argumentOfPeriapsis", Assert.Throws<ArgumentOutOfRangeException>(() =>
            Earth.SunSynchronousOrbit(7000000.0, 0.0, epoch, TimeSpan.Zero, argumentOfPeriapsis: double.NaN)).ParamName);
        Assert.Equal("semiMajorAxis", Assert.Throws<ArgumentOutOfRangeException>(() =>
            Earth.SunSynchronousOrbit(13000000.0, 0.0, epoch, TimeSpan.Zero)).ParamName);
        Assert.Throws<ArgumentException>(() => Earth.SunSynchronousOrbit(6500000.0, 0.1, epoch, TimeSpan.Zero));
        Assert.Equal("nbOrbitPerDay", Assert.Throws<ArgumentOutOfRangeException>(() =>
            Earth.SunSynchronousOrbit(0.0, epoch, 0, TimeSpan.Zero)).ParamName);
        // The Moon has no J2 in the kernels
        Assert.Throws<InvalidOperationException>(() => PlanetsAndMoons.MoonBody.SunSynchronousOrbit(2000000.0, 0.0, epoch, TimeSpan.Zero));
        Assert.Throws<InvalidOperationException>(() => Stars.SunBody.SunSynchronousOrbit(1e9, 0.0, epoch, TimeSpan.Zero));
    }

    [Fact]
    public void TimeOfDay_RoundsToATickBelow24Hours()
    {
        Assert.Equal(TimeSpan.Zero, SolarTimes.TimeOfDay(IO.Astrodynamics.Constants.TwoPi - 1e-15));
        Assert.Equal(TimeSpan.Zero, SolarTimes.TimeOfDay(0.0));
        Assert.Equal(TimeSpan.FromHours(12), SolarTimes.TimeOfDay(IO.Astrodynamics.Constants.PI));
        Assert.Equal(TimeSpan.FromHours(6), SolarTimes.Opposite(TimeSpan.FromHours(18)));
        Assert.Equal(TimeSpan.FromHours(18), SolarTimes.Opposite(TimeSpan.FromHours(6)));
        Assert.Equal(TimeSpan.FromHours(12) - TimeSpan.FromTicks(1), SolarTimes.Opposite(TimeSpan.FromDays(1) - TimeSpan.FromTicks(1)));
    }
}
