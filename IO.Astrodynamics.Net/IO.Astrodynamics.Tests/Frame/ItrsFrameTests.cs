using System;
using System.Collections.Generic;
using System.IO;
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
/// The ITRS of the IAU chain with the polar motion of the IERS (#340): against SOFA (Data/SofaReference/itrs_sweep.json of
/// <c>tools/sofa_reference/itrs_ref.c</c>, iauC2tcio with the interpolated EOP of the committed finals2000A excerpt) and
/// against SPICE's ITRF93 of <c>earth_latest_high_prec.bpc</c>.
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

    private sealed record SweepEpoch(TimeSystem_Time Utc, Matrix Sofa2000A);

    private static readonly Lazy<IReadOnlyList<SweepEpoch>> Sweep = new(() =>
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ReferencePath));
        var epochs = new List<SweepEpoch>();
        foreach (var e in document.RootElement.GetProperty("sweep").EnumerateArray())
        {
            epochs.Add(new SweepEpoch(IersEarthOrientationParametersTests.Utc(e.GetProperty("utc").GetString()),
                ReadMatrix(e.GetProperty("gcrs_to_itrs_2000a"))));
        }

        return epochs;
    });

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
    public void MatchesSofaIau2006Of2000A()
    {
        var itrs = new ItrsFrame(Recent.Value);
        double worst = 0.0;
        foreach (var epoch in Sweep.Value)
        {
            worst = System.Math.Max(worst, Angle(GcrsTo(itrs, epoch.Utc), epoch.Sofa2000A));
        }

        _output.WriteLine($"ITRS against SOFA 2006/2000A (no dX/dY): {worst:E3} rad");
        // The IAU 2000B nutation of the chain against 2000A, the tolerance of Iau2006SofaSweepTests' GCRS -> TIRS, the
        // pole the same on both sides
        Assert.True(worst < 5e-9, $"ITRS deviates from SOFA by {worst:E3} rad");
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
        // The bpc's IAU 1976/1980 theory with nutation corrections, its Chebyshev fit and JPL's EOP: 8.7 mas (4.2e-8 rad)
        // from 2016 to 2026 in tools/eop_reference; measured 4.3e-8 rad (0.27 m) over this span on Linux, 2026-12-04, twice it
        Assert.True(worst < 8.6e-8, $"ITRS deviates from ITRF93 by {worst:E3} rad");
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
        Assert.True(angle < 1e-15, $"{angle:E3} rad");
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
        Assert.Equal(sp, angle, 1e-15);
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
    public void ARoundTripThroughItrsIsTheIdentity()
    {
        var itrs = new ItrsFrame(Recent.Value);
        var epoch = new TimeSystem_Time(2026, 7, 14, 11, 11, 11, TimeScale.UTC);
        var there = Frames.Frame.ICRF.ToFrame(itrs, epoch);
        var back = itrs.ToFrame(Frames.Frame.ICRF, epoch);
        var identity = Matrix.FromQuaternion(there.Rotation).Multiply(Matrix.FromQuaternion(back.Rotation));
        Assert.True(Angle(identity, Matrix.Identity(3)) < 1e-15);
    }

    [Fact]
    public void TransformFrameToItrf93AndAnEphemerisReadInItrs()
    {
        var itrs = new ItrsFrame(Recent.Value);
        var epoch = new TimeSystem_Time(2025, 11, 2, 3, 4, 5, TimeScale.UTC);
        var transform = SpiceApi.Instance.TransformFrame(epoch, itrs, Frames.Frame.ITRF93);
        double angle = 2.0 * System.Math.Atan2(transform.Rotation.VectorPart.Magnitude(), System.Math.Abs(transform.Rotation.W));
        Assert.True(angle < 8.6e-8, $"{angle:E3} rad");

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
    public void AnOpmOfAStateInItrsNamesTheFrame()
    {
        var itrs = new ItrsFrame(Recent.Value);
        var epoch = new TimeSystem_Time(2025, 6, 1, TimeScale.UTC);
        var state = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), PlanetsAndMoons.EarthBody,
            epoch, itrs);
        var opm = Opm.CreateFromStateVector("SAT", "2025-001A", state);
        Assert.Equal("ITRS", opm.Metadata.ReferenceFrame);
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
