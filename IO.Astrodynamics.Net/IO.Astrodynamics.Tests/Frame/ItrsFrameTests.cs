using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.DataProvider;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using TimeSystem_Time = IO.Astrodynamics.TimeSystem.Time;

namespace IO.Astrodynamics.Tests.Frame;

/// <summary>
/// The ITRS of the IAU chain with the polar motion of the IERS (#340), the IERS conventional rotation (#993): against SOFA
/// (Data/SofaReference/itrs_sweep.json of <c>tools/sofa_reference/itrs_ref.c</c>: the route of iauC2t06a, IAU 2006/2000A,
/// with dX, dY and the EOP of the frozen finals2000A excerpts, the sub-daily terms of the IERS routines added) and against
/// SPICE's ITRF93 of <c>earth_latest_high_prec.bpc</c>.
/// </summary>
public class ItrsFrameTests
{
    private const string ReferencePath = "Data/SofaReference/itrs_sweep.json";
    private const double EarthRotationRate = 2.0 * System.Math.PI * 1.00273781191135448 / 86400.0;

    private static readonly Lazy<IersEarthOrientationParameters> Recent =
        new(() => IersEarthOrientationParameters.Load(IersEarthOrientationParametersTests.RecentExcerpt));

    private readonly ITestOutputHelper _output;

    public ItrsFrameTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static readonly Lazy<IersEarthOrientationParameters> Leap =
        new(() => IersEarthOrientationParameters.Load(IersEarthOrientationParametersTests.LeapExcerpt));

    private sealed record SweepEpoch(string File, TimeSystem_Time Utc, Matrix Cirs, Matrix Tirs, Matrix Itrs)
    {
        internal IersEarthOrientationParameters Eop => File == "finals2000A_2016-12_2017-01.all" ? Leap.Value : Recent.Value;
    }

    private static readonly Lazy<IReadOnlyList<SweepEpoch>> Sweep = new(() =>
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ReferencePath));
        var epochs = new List<SweepEpoch>();
        foreach (var e in document.RootElement.GetProperty("sweep").EnumerateArray())
        {
            // A row inside a leap second gives its instant by its TAI label, which no UTC label holds (#830)
            var epoch = e.TryGetProperty("tai", out var tai)
                ? new TimeSystem_Time(DateTime.ParseExact(tai.GetString(), "yyyy-MM-dd'T'HH:mm:ss.fffffff", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None), TimeScale.TAI)
                : IersEarthOrientationParametersTests.Utc(e.GetProperty("utc").GetString());
            epochs.Add(new SweepEpoch(e.GetProperty("file").GetString(), epoch,
                ReadMatrix(e.GetProperty("gcrs_to_cirs")), ReadMatrix(e.GetProperty("gcrs_to_tirs")), ReadMatrix(e.GetProperty("gcrs_to_itrs"))));
        }

        return epochs;
    });

    // The worst angle over the sweep between SOFA and the frame of each epoch's file
    private static double Worst(Func<IersEarthOrientationParameters, Frames.Frame> frame, Func<SweepEpoch, Matrix> sofa)
    {
        var frames = new Dictionary<IersEarthOrientationParameters, Frames.Frame>();
        double worst = 0.0;
        foreach (var epoch in Sweep.Value)
        {
            if (!frames.TryGetValue(epoch.Eop, out var f))
            {
                frames[epoch.Eop] = f = frame(epoch.Eop);
            }

            worst = System.Math.Max(worst, Angle(GcrsTo(f, epoch.Utc), sofa(epoch)));
        }

        return worst;
    }

    private static Matrix ReadMatrix(JsonElement element)
    {
        var terms = new double[3, 3];
        int i = 0;
        foreach (var value in element.EnumerateArray())
        {
            terms[i / 3, i % 3] = value.GetDouble();
            i++;
        }

        return new Matrix(terms);
    }

    // The angle of the rotation a · bᵀ, from its skew-symmetric part and its trace (full precision for small angles)
    private static double Angle(Matrix a, Matrix b)
    {
        var r = a.Multiply(b.Transpose());
        double trace = r[0, 0] + r[1, 1] + r[2, 2];
        var axis = new Vector3(r[2, 1] - r[1, 2], r[0, 2] - r[2, 0], r[1, 0] - r[0, 1]);
        return System.Math.Atan2(axis.Magnitude() / 2.0, (trace - 1.0) / 2.0);
    }

    // GCRS -> frame, the transpose of the frame -> ICRF rotation (GCRS and ICRF share their axes)
    private static Matrix GcrsTo(Frames.Frame frame, TimeSystem_Time epoch) =>
        Matrix.FromQuaternion(frame.GetStateOrientationToIcrf(epoch).Rotation).Transpose();

    [Fact]
    public void MatchesTheIersConventionalRotationOfSofa()
    {
        double itrs = Worst(eop => new ItrsFrame(eop), e => e.Itrs);
        double tirs = Worst(eop => new TirsFrame(eop), e => e.Tirs);
        double cirs = Worst(eop => new CirsFrame(eop), e => e.Cirs);
        _output.WriteLine($"against SOFA's IERS conventional rotation: ITRS {itrs:E3} rad, TIRS {tirs:E3} rad, CIRS {cirs:E3} rad");
        // The same model and the same EOP on both sides (#993), so the resolution of the dates in double, as the ERA of
        // Iau2006SofaSweepTests: measured 8.4e-12, 8.4e-12 and 1.1e-14 rad on Linux x64,
        // 2026-12-17 (the ITRS's 8.4e-12 of the IAU 2006/2000B emulation before #993), twice each; the same on
        // Windows x64 and macOS arm64 (CI run 50045887092, 2026-12-17)
        Assert.True(itrs < 1.7e-11, $"ITRS deviates from SOFA by {itrs:E3} rad");
        Assert.True(tirs < 1.7e-11, $"TIRS deviates from SOFA by {tirs:E3} rad");
        Assert.True(cirs < 2.2e-14, $"CIRS deviates from SOFA by {cirs:E3} rad");
    }

    [Fact]
    public void MatchesSpiceItrf93WithinItsTheory()
    {
        var itrs = new ItrsFrame(Recent.Value);
        double worst = 0.0;
        // 2025-01-01 to 2026-02-12, the last datum of the committed bpc (its predictions after)
        var epoch = new TimeSystem_Time(2025, 1, 1, 5, 17, 0, TimeScale.UTC);
        var end = new TimeSystem_Time(2026, 2, 12, TimeScale.UTC);
        while (epoch < end)
        {
            worst = System.Math.Max(worst, Angle(GcrsTo(itrs, epoch), GcrsTo(Frames.Frame.ITRF93, epoch)));
            epoch = epoch.AddHours(31.3);
        }

        _output.WriteLine($"ITRS against SPICE ITRF93: {worst:E3} rad, {worst * 6378137.0:F3} m");
        // The bpc's IAU 1976/1980 theory with nutation corrections, its Chebyshev fit and JPL's EOP: 8.9 mas (4.3e-8 rad)
        // from 2016 to 2026 every 1.31 days in tools/eop_reference/itrf93_conventional (8.7 mas before #993); measured
        // 4.41e-8 rad (9.1 mas, 0.28 m) over this span on Linux, Windows x64 and macOS arm64 alike, 2026-12-17, with the IERS
        // conventional rotation (#993; 4.2e-8 before it, 4.3e-8 before #908); the bound, twice the 4.2e-8 of before, kept:
        // the measurement moved by 5 %, the bound not relaxed
        Assert.True(worst < 8.5e-8, $"ITRS deviates from ITRF93 by {worst:E3} rad");
    }

    [Fact]
    public void ItrsIsTirsTurnedByThePolarMotion()
    {
        var eop = Recent.Value;
        var itrs = new ItrsFrame(eop);
        var tirs = new TirsFrame(eop);
        var epoch = new TimeSystem_Time(2025, 9, 3, 17, 42, 11, TimeScale.UTC);
        var tirsToIcrf = Matrix.FromQuaternion(tirs.GetStateOrientationToIcrf(epoch).Rotation);
        var itrsToIcrf = Matrix.FromQuaternion(itrs.GetStateOrientationToIcrf(epoch).Rotation);
        double sp = Iau2006Model.TioLocator(epoch.ConvertTo(TimeScale.TDB).Centuries());
        var rpom = Iau2006Model.PolarMotionMatrix(eop.GetXp(epoch), eop.GetYp(epoch), sp);

        // ITRS -> TIRS is rpomᵀ: (TIRS -> ICRF)ᵀ (ITRS -> ICRF) = rpomᵀ, to the rounding of the quaternions
        double angle = Angle(tirsToIcrf.Transpose().Multiply(itrsToIcrf), rpom.Transpose());
        // The rounding of the quaternions and matrices: measured 3.2e-16 rad on Linux, 2026-12-04, twice it
        Assert.True(angle < 6.4e-16, $"{angle:E3} rad");
        // The pole moves the frame by its size: about 0.3 arcseconds
        double pole = Angle(tirsToIcrf, itrsToIcrf);
        Assert.InRange(pole, 1e-7, 3e-6);
    }

    [Fact]
    public void WithoutEarthOrientationParametersItIsTirsTurnedByTheTioLocator()
    {
        var epoch = new TimeSystem_Time(2026, 3, 1, 4, 0, 0, TimeScale.UTC);
        var itrs = new ItrsFrame(NullEop.Instance);
        double angle = Angle(GcrsTo(itrs, epoch), GcrsTo(new TirsFrame(), epoch));
        double sp = System.Math.Abs(Iau2006Model.TioLocator(epoch.ConvertTo(TimeScale.TDB).Centuries()));
        // The rounding of the quaternions and matrices: measured 6.3e-17 rad on Linux, 2026-12-04, twice it
        Assert.Equal(sp, angle, 1.3e-16);
    }

    [Fact]
    public void AngularVelocityIsTheEarthRotationInItrsAxes()
    {
        var itrs = new ItrsFrame(Recent.Value);
        var epoch = new TimeSystem_Time(2025, 5, 20, 9, 0, 0, TimeScale.UTC);
        var orientation = itrs.GetStateOrientationToIcrf(epoch);
        Assert.Equal(EarthRotationRate, orientation.AngularVelocity.Magnitude(), 1e-18);

        // A central difference of the rotation over ±1 s: q maps ITRS to ICRF, 2 q⁻¹ dq/dt is the angular velocity of ITRS
        // relative to ICRF in ITRS axes, the opposite of the frame's
        var before = itrs.GetStateOrientationToIcrf(epoch.AddSeconds(-1.0)).Rotation;
        var after = itrs.GetStateOrientationToIcrf(epoch.AddSeconds(1.0)).Rotation;
        if (before.W * after.W + before.VectorPart.Dot(after.VectorPart) < 0.0)
        {
            after = new Quaternion(-after.W, -after.VectorPart);
        }

        var dq = new Quaternion((after.W - before.W) / 2.0, (after.VectorPart - before.VectorPart) / 2.0);
        var omega = (orientation.Rotation.Conjugate() * dq).VectorPart * -2.0;
        var difference = (omega - orientation.AngularVelocity).Magnitude();
        _output.WriteLine($"|ω - central difference| = {difference:E3} rad/s");
        // The rates of the CIP and of the pole, which the frame leaves out, a few 1e-12 rad/s, and the difference's
        // truncation, Ω³ h² / 6 = 6e-14 rad/s: measured 6.4e-12 rad/s on Linux, 2026-12-04, twice it
        Assert.True(difference < 1.3e-11, $"{difference:E3} rad/s");
        // Not the TIRS axis: the pole turns it by its 0.3 arcsecond
        Assert.True(orientation.AngularVelocity.Z > -EarthRotationRate);
        Assert.True(System.Math.Abs(orientation.AngularVelocity.X) > 1e-11);
    }

    [Fact]
    public void AGroundStateMatchesItrf93WithItsVelocity()
    {
        // A point fixed in ITRF93, turned to ICRF by SPICE, then to the ITRS: the same point, at rest to the rotation of the
        // frames, the velocity from the angular velocity of each (#340)
        var itrs = new ItrsFrame(Recent.Value);
        var epoch = new TimeSystem_Time(2025, 8, 8, 8, 8, 8, TimeScale.UTC);
        var ground = new StateVector(new Vector3(4510000.0, 3480000.0, 2860000.0), Vector3.Zero, PlanetsAndMoons.EarthBody, epoch,
            Frames.Frame.ITRF93);
        var inItrs = ground.ToFrame(Frames.Frame.ICRF).ToFrame(itrs);
        double position = (inItrs.Position - ground.Position).Magnitude();
        double velocity = inItrs.Velocity.Magnitude();
        _output.WriteLine($"ground point ITRS - ITRF93: {position:E3} m, velocity {velocity:E3} m/s");
        // The 4.2e-8 rad of the two frames on 6.5e6 m, measured 0.19 m; the angular velocities of the two frames differ by
        // about 2e-12 rad/s, measured 1.4e-5 m/s, on Linux, 2026-12-04: twice each (0.21 m and 1.4e-5 m/s with the IERS
        // conventional rotation, #993, 2026-12-17)
        Assert.True(position < 0.38, $"{position:E3} m");
        Assert.True(velocity < 2.8e-5, $"{velocity:E3} m/s");
    }

    [Fact]
    public void ALightTimeCorrectedReadInItrsMatchesItrf93()
    {
        // The Moon from the Earth with LT: the rotation taken at the epoch of the frame's centre, the Earth (#739)
        var itrs = new ItrsFrame(Recent.Value);
        var epoch = new TimeSystem_Time(2025, 10, 10, 10, 10, 10, TimeScale.UTC);
        var moon = PlanetsAndMoons.MoonBody;
        var earth = PlanetsAndMoons.EarthBody;
        var inItrs = moon.GetEphemeris(epoch, earth, itrs, Aberration.LT);
        var inItrf93 = moon.GetEphemeris(epoch, earth, Frames.Frame.ITRF93, Aberration.LT);
        double difference = (inItrs.Position - inItrf93.Position).Magnitude();
        _output.WriteLine($"Moon with LT, ITRS - ITRF93: {difference:F3} m");
        // The two frames, 4.2e-8 rad at most, at the Moon's distance: measured 5.7 m on Linux, 2026-12-05 (5.9 m before #908; 5.1 m with the IERS conventional rotation, #993),
        // twice it
        Assert.True(difference < 11.4, $"{difference:F3} m");
    }

    [Fact]
    public void AWindowReadInItrsIsTheReadOfEachEpoch()
    {
        var itrs = new ItrsFrame(Recent.Value);
        var start = new TimeSystem_Time(2025, 2, 2, TimeScale.UTC);
        var window = new Window(start, start.AddHours(3.0));
        var moon = PlanetsAndMoons.MoonBody;
        var earth = PlanetsAndMoons.EarthBody;
        var states = moon.GetEphemeris(window, earth, itrs, Aberration.None, TimeSpan.FromHours(1.0)).ToArray();
        Assert.Equal(4, states.Length);
        foreach (var state in states)
        {
            var single = moon.GetEphemeris(state.Epoch, earth, itrs, Aberration.None);
            Assert.Equal(itrs, state.Frame);
            Assert.True((state.Position - single.Position).Magnitude() < 1e-6);
        }
    }

    [Fact]
    public void ACoordinateSearchInItrsIsTheLibrarysAndMatchesItrf93()
    {
        var itrs = new ItrsFrame(Recent.Value);
        var moon = PlanetsAndMoons.MoonBody;
        var earth = PlanetsAndMoons.EarthBody;
        var window = new Window(new TimeSystem_Time(2025, 3, 1, TimeScale.UTC), new TimeSystem_Time(2025, 3, 20, TimeScale.UTC));
        var options = new WindowSearchOptions { Step = TimeSpan.FromHours(1.0) };
        // SPICE does not know the frame: the raw CSPICE search refuses it (R25 of #668)
        Assert.Throws<ArgumentException>(() => SpiceApi.Instance.FindWindowsOnCoordinateConstraint(window, earth.NaifId, moon.NaifId, itrs,
            CoordinateSystem.RaDec, Coordinate.Declination, RelationalOperator.GreaterThan, 0.0, 0.0, Aberration.None, TimeSpan.FromHours(1.0)));

        // The search on the observer takes the library's search in the ITRS, CSPICE's in ITRF93
        var inItrs = earth.FindCoordinateWindows(window, moon, itrs, CoordinateSystem.RaDec, Coordinate.Declination,
            RelationalOperator.GreaterThan, 0.0, options);
        var inItrf93 = earth.FindCoordinateWindows(window, moon, Frames.Frame.ITRF93, CoordinateSystem.RaDec, Coordinate.Declination,
            RelationalOperator.GreaterThan, 0.0, options);
        Assert.Equal(inItrf93.Count, inItrs.Count);
        double worst = 0.0;
        for (int i = 0; i < inItrs.Count; i++)
        {
            foreach (var (a, b) in new[] { (inItrs[i].StartDate, inItrf93[i].StartDate), (inItrs[i].EndDate, inItrf93[i].EndDate) })
            {
                if (a > window.StartDate && a < window.EndDate)
                {
                    worst = System.Math.Max(worst, System.Math.Abs((a - b).TotalSeconds));
                }
            }
        }

        _output.WriteLine($"declination crossings, ITRS - ITRF93: {worst:E3} s");
        // The two frames, 4.2e-8 rad apart at most, move a crossing of the Moon's declination (a few 1e-6 rad/s) by tens of
        // ms: measured 24 ms on Linux, 2026-12-04, twice it
        Assert.True(worst < 0.05, $"{worst:E3} s");
    }

    [Fact]
    public void TransformFrameToItrf93AndAnEphemerisReadInItrs()
    {
        var itrs = new ItrsFrame(Recent.Value);
        var epoch = new TimeSystem_Time(2025, 11, 2, 3, 4, 5, TimeScale.UTC);
        var transform = SpiceApi.Instance.TransformFrame(epoch, itrs, Frames.Frame.ITRF93);
        double angle = 2.0 * System.Math.Atan2(transform.Rotation.VectorPart.Magnitude(), System.Math.Abs(transform.Rotation.W));
        Assert.True(angle < 8.5e-8, $"{angle:E3} rad");

        // The Moon from the Earth read in the ITRS: the ICRF read turned by the frame, routed by its type (#340)
        var moon = PlanetsAndMoons.MoonBody;
        var earth = PlanetsAndMoons.EarthBody;
        var inItrs = moon.GetEphemeris(epoch, earth, itrs, Aberration.None);
        var turned = moon.GetEphemeris(epoch, earth, Frames.Frame.ICRF, Aberration.None).ToFrame(itrs);
        Assert.Equal(itrs, inItrs.Frame);
        Assert.True((inItrs.Position - turned.Position).Magnitude() < 1e-6);
        Assert.True((inItrs.Velocity - turned.Velocity).Magnitude() < 1e-9);
    }

    [Fact]
    public void AFrameNamedItrsIsNotRouted()
    {
        // A name carries no Earth orientation parameters: SPICE does not know ITRS (R25 of #668)
        var epoch = new TimeSystem_Time(2025, 11, 2, TimeScale.UTC);
        var exception = Assert.Throws<ArgumentException>(() =>
            SpiceApi.Instance.TransformFrame(epoch, new Frames.Frame("ITRS"), Frames.Frame.ICRF));
        Assert.Equal("fromFrame", exception.ParamName);
    }

    [Fact]
    public void MemoryDataProviderRoutesTheFrameAndRefusesItsName()
    {
        var provider = new MemoryDataProvider();
        var itrs = new ItrsFrame(Recent.Value);
        var epoch = new TimeSystem_Time(2025, 4, 4, TimeScale.UTC);
        var orientation = provider.FrameTransformationToIcrf(epoch, itrs);
        Assert.Equal(itrs.GetStateOrientationToIcrf(epoch).Rotation, orientation.Rotation);

        var stored = new StateOrientation(Quaternion.Identity, Vector3.Zero, epoch, Frames.Frame.ICRF);
        foreach (var frame in new[] { itrs, new Frames.Frame("ITRS"), new Frames.Frame("itrs") })
        {
            var exception = Assert.Throws<ArgumentException>(() => provider.AddStateOrientationToIcrf(frame, epoch, stored));
            Assert.Equal("frame", exception.ParamName);
        }
    }

    [Fact]
    public void AnOpmOfAStateInItrsNamesTheItrf()
    {
        var itrs = new ItrsFrame(Recent.Value);
        var epoch = new TimeSystem_Time(2025, 6, 1, TimeScale.UTC);
        var state = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), PlanetsAndMoons.EarthBody,
            epoch, itrs);
        var opm = Opm.CreateFromStateVector("SAT", "2025-001A", state);
        // An ITRF name of the CCSDS (#994, choice E: ITRF2000, the SANA spelling confirmed by S. Guillet, 2026-12-18), read back
        // as the Earth's body-fixed frame of the process; ITRS before, which the validators report as not a CCSDS frame
        Assert.Equal("ITRF2000", opm.Metadata.ReferenceFrame);
    }

    [Fact]
    public void ANullProviderThrows()
    {
        Assert.Throws<ArgumentNullException>(() => new ItrsFrame(null));
    }

    [Fact]
    public void AnEpochOutsideTheParametersThrows()
    {
        var itrs = new ItrsFrame(Recent.Value);
        Assert.Throws<InvalidOperationException>(() => itrs.GetStateOrientationToIcrf(new TimeSystem_Time(2024, 12, 31, TimeScale.UTC)));
    }

    [Fact]
    public void TheRotationIsContinuousThroughALeapSecond()
    {
        // Seconds of TAI through 2016-12-31T23:59:60 UTC: each advances the frame by one second of Earth rotation, the
        // leap second removed from UT1 - UTC by the reader and placed by Frames/Ut1 (#830)
        var itrs = new ItrsFrame(IersEarthOrientationParameters.Load(IersEarthOrientationParametersTests.LeapExcerpt));
        var start = new TimeSystem_Time(new DateTime(2017, 1, 1, 0, 0, 33, 250, DateTimeKind.Unspecified), TimeScale.TAI);
        Matrix previous = GcrsTo(itrs, start);
        double worst = 0.0;
        for (int i = 1; i <= 6; i++)
        {
            var current = GcrsTo(itrs, start.AddSeconds(i));
            worst = System.Math.Max(worst, System.Math.Abs(Angle(current, previous) - EarthRotationRate));
            previous = current;
        }

        _output.WriteLine($"step against one second of rotation: {worst:E3} rad");
        // The LOD (1e-8 relative) and the precession over a second: 1e-12 rad; a second of UT1 lost would be 7.3e-5 rad
        Assert.True(worst < 1e-10, $"{worst:E3} rad");
    }
}
