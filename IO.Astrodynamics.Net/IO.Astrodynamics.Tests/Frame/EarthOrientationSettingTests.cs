// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using IO.Astrodynamics.Physics;
using TimeSystem_Time = IO.Astrodynamics.TimeSystem.Time;

namespace IO.Astrodynamics.Tests.Frame;

/// <summary>
/// The Earth orientation parameters of the process (#994, design PR #1007, decided by S. Guillet, 2026-12-17): the
/// body-fixed frame of every Earth is the ITRS of the setting, read at each access, checked against SOFA's IERS
/// conventional rotation (Data/SofaReference/itrs_sweep.json of <c>tools/sofa_reference/itrs_ref.c</c>, on the committed
/// EOP excerpts), the geopotential against the closed form of J2 about SOFA's pole, and without the setting SPICE's
/// ITRF93 as before.
/// </summary>
[Collection(nameof(EarthOrientationCollection))]
public class EarthOrientationSettingTests
{
    private const string ReferencePath = "Data/SofaReference/itrs_sweep.json";
    private const string RecentFile = "finals2000A_2025-01_end.all";

    private readonly ITestOutputHelper _output;

    public EarthOrientationSettingTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private sealed record SweepEpoch(string File, TimeSystem_Time Epoch, Matrix GcrsToItrs)
    {
        internal IersEarthOrientationParameters Eop => File == RecentFile ? EarthOrientation.From2025.Value : EarthOrientation.Around2017.Value;
    }

    private static readonly Lazy<IReadOnlyList<SweepEpoch>> Sweep = new(() =>
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ReferencePath));
        var epochs = new List<SweepEpoch>();
        foreach (var e in document.RootElement.GetProperty("sweep").EnumerateArray())
        {
            // The rows inside a leap second (a TAI label only) are ItrsFrameTests'; the setting reads the same frame
            if (e.TryGetProperty("tai", out _)) continue;
            var terms = new double[3, 3];
            int i = 0;
            foreach (var value in e.GetProperty("gcrs_to_itrs").EnumerateArray())
            {
                terms[i / 3, i % 3] = value.GetDouble();
                i++;
            }

            epochs.Add(new SweepEpoch(e.GetProperty("file").GetString(), IersEarthOrientationParametersTests.Utc(e.GetProperty("utc").GetString()),
                new Matrix(terms)));
        }

        return epochs;
    });

    // The angle of the rotation a · bᵀ, from its skew-symmetric part and its trace (full precision for small angles)
    private static double Angle(Matrix a, Matrix b)
    {
        var r = a.Multiply(b.Transpose());
        double trace = r[0, 0] + r[1, 1] + r[2, 2];
        var axis = new Vector3(r[2, 1] - r[1, 2], r[0, 2] - r[2, 0], r[1, 0] - r[0, 1]);
        return System.Math.Atan2(axis.Magnitude() / 2.0, (trace - 1.0) / 2.0);
    }

    [Fact]
    public void WithoutTheSetting_TheEarthKeepsTheFrameOfItsData()
    {
        Assert.Null(Configuration.Instance.EarthOrientationParameters);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        Assert.Same(earth.DataFrame, earth.Frame);
        Assert.Equal(Frames.Frame.ITRF93, earth.Frame);
        Assert.IsNotType<ItrsFrame>(PlanetsAndMoons.EarthBody.Frame);
    }

    [Fact]
    public void NullEop_IsRefused_AndNullClears()
    {
        var error = Assert.Throws<ArgumentException>(() => Configuration.Instance.SetEarthOrientationParameters(NullEop.Instance));
        Assert.Equal("earthOrientationParameters", error.ParamName);
        Assert.Null(Configuration.Instance.EarthOrientationParameters);

        var eop = EarthOrientation.From2025.Value;
        using (EarthOrientation.Set(eop))
        {
            Assert.Same(eop, Configuration.Instance.EarthOrientationParameters);
            var frame = Configuration.Instance.EarthFixedFrame;
            Assert.NotNull(frame);

            // The same parameters again keep the one frame instance, which the caches of the propagations match by reference
            Configuration.Instance.SetEarthOrientationParameters(eop);
            Assert.Same(frame, Configuration.Instance.EarthFixedFrame);

            // Other parameters give another instance
            Configuration.Instance.SetEarthOrientationParameters(EarthOrientation.Around2017.Value);
            Assert.NotSame(frame, Configuration.Instance.EarthFixedFrame);
        }

        Assert.Null(Configuration.Instance.EarthOrientationParameters);
        Assert.Null(Configuration.Instance.EarthFixedFrame);
    }

    [Fact]
    public void EveryEarth_ReadsTheSettingAtEachAccess()
    {
        var builtBefore = new CelestialBody(PlanetsAndMoons.Earth);
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        var moonFrame = moon.Frame;
        var dataFrame = builtBefore.DataFrame;

        using (EarthOrientation.Set(EarthOrientation.From2025.Value))
        {
            var itrs = Configuration.Instance.EarthFixedFrame;
            Assert.IsType<ItrsFrame>(itrs);
            Assert.Equal("ITRS", itrs.Name);

            // A body built before the setting, one built after, the static Earth, the Earth of a TLE and of its states
            Assert.Same(itrs, builtBefore.Frame);
            Assert.Same(itrs, new CelestialBody(399).Frame);
            Assert.Same(itrs, PlanetsAndMoons.EarthBody.Frame);
            var observer = Assert.IsType<CelestialBody>(tle.ToStateVector().Observer);
            Assert.Same(itrs, observer.Frame);

            // The data frame and the other bodies are unchanged
            Assert.Same(dataFrame, builtBefore.DataFrame);
            Assert.Same(moonFrame, moon.Frame);
        }

        Assert.Same(dataFrame, builtBefore.Frame);
    }

    [Fact]
    public void TheEarthFrame_IsTheIersConventionalRotationOfSofa()
    {
        double worst = 0.0;
        foreach (var group in Sweep.Value.GroupBy(e => e.File))
        {
            using var _ = EarthOrientation.Set(group.First().Eop);
            var earth = new CelestialBody(PlanetsAndMoons.Earth);
            foreach (var epoch in group)
            {
                var gcrsToFrame = Matrix.FromQuaternion(earth.Frame.GetStateOrientationToIcrf(epoch.Epoch).Rotation).Transpose();
                worst = System.Math.Max(worst, Angle(gcrsToFrame, epoch.GcrsToItrs));
            }
        }

        _output.WriteLine($"MEASURE #994 earth.Frame against SOFA's IERS conventional rotation, {Sweep.Value.Count} epochs: {worst:E3} rad");
        // The frame of ItrsFrameTests through the setting: its threshold, 1.7e-11 rad (twice 8.4e-12 rad measured on Linux
        // x64, Windows x64 and macOS arm64, CI run 50045887092 of #993)
        Assert.True(worst < 1.7e-11, $"{worst:E3} rad");
    }

    [Fact]
    public void GeodeticCoordinates_AreThoseOfTheSofaRotation()
    {
        // A LEO position in ICRF at each epoch of the sweep; its longitude, geocentric latitude and radius in the Earth's
        // frame against those of SOFA's GCRS -> ITRS matrix times the position
        var r = new Vector3(5442162.5926801835, -4068949.8468206248, 1345685.1447751518);
        double worstAngle = 0.0;
        foreach (var group in Sweep.Value.GroupBy(e => e.File))
        {
            using var _ = EarthOrientation.Set(group.First().Eop);
            var earth = new CelestialBody(PlanetsAndMoons.Earth);
            foreach (var epoch in group)
            {
                var state = new StateVector(r, new Vector3(0.0, 7000.0, 1000.0), earth, epoch.Epoch, Frames.Frame.ICRF);
                var fixedPosition = state.ToFrame(earth.Frame).Position;
                var sofa = epoch.GcrsToItrs * r;
                // The angle from the cross product, full precision for small angles (an arccosine resolves 1e-8 rad)
                worstAngle = System.Math.Max(worstAngle, System.Math.Atan2(fixedPosition.Cross(sofa).Magnitude(), fixedPosition.Dot(sofa)));

                var geocentric = state.ToPlanetocentric();
                double longitude = System.Math.Atan2(sofa.Y, sofa.X);
                double difference = System.Math.Abs(SpecialFunctions.NormalizeAngle(geocentric.Longitude - longitude + System.Math.PI) - System.Math.PI);
                worstAngle = System.Math.Max(worstAngle, difference);
            }
        }

        _output.WriteLine($"MEASURE #994 Earth-fixed position and longitude against SOFA's rotation: {worstAngle:E3} rad");
        // The rotation of the sweep, plus the rounding of the position: 8.441e-12 rad on Linux x64, Windows x64 and macOS
        // arm64 (CI run 50106474510, 2026-12-17), twice it
        Assert.True(worstAngle < 1.7e-11, $"{worstAngle:E3} rad");
    }

    // A field of J2 alone (C20 of EGM2008), its harmonics with the kernel GM so that they scale by 1
    private static GeopotentialModelParameters J2Only(double gm)
    {
        const string coefficients =
            "    2    0   -0.484165143790815D-03    0.000000000000000D+00    0.0D+00    0.0D+00\n" +
            "    2    1    0.000000000000000D+00    0.000000000000000D+00    0.0D+00    0.0D+00\n" +
            "    2    2    0.000000000000000D+00    0.000000000000000D+00    0.0D+00    0.0D+00\n";
        return new GeopotentialModelParameters(new MemoryStream(Encoding.ASCII.GetBytes(coefficients)), 2, PlanetsAndMoons.Earth,
            Frames.Frame.ITRF93, new GravitationalParameter(gm, TimeScale.TT), 6378136.3, SolidTide.None);
    }

    [Fact]
    public void TheGeopotential_TurnsWithTheItrs()
    {
        // The closed form of J2 about SOFA's pole (the third row of GCRS -> ITRS): a = −μ r/r³ − 3/2 J2 μ R²/r⁵ ((1 − 5 z²/r²) r + 2 z p)
        double c20 = -0.484165143790815e-03;
        double j2 = -System.Math.Sqrt(5.0) * c20;
        const double re = 6378136.3;
        var r = new Vector3(5442162.5926801835, -4068949.8468206248, 1345685.1447751518);
        double worst = 0.0;
        foreach (var group in Sweep.Value.GroupBy(e => e.File))
        {
            using var _ = EarthOrientation.Set(group.First().Eop);
            var probe = new CelestialBody(PlanetsAndMoons.Earth);
            var earth = new CelestialBody(PlanetsAndMoons.Earth, geopotentialModelParameters: J2Only(probe.GM));
            double mu = earth.GM;
            foreach (var epoch in group)
            {
                var a = earth.EvaluateGravitationalAcceleration(new StateVector(r, Vector3.Zero, earth, epoch.Epoch, Frames.Frame.ICRF));
                var p = new Vector3(epoch.GcrsToItrs[2, 0], epoch.GcrsToItrs[2, 1], epoch.GcrsToItrs[2, 2]);
                double rr = r.Magnitude();
                double z = r.Dot(p);
                double k = -1.5 * j2 * mu * re * re / System.Math.Pow(rr, 5);
                var expected = r * (-mu / (rr * rr * rr)) + (r * (1.0 - 5.0 * z * z / (rr * rr)) + p * (2.0 * z)) * k;
                worst = System.Math.Max(worst, (a - expected).Magnitude() / expected.Magnitude());
            }
        }

        _output.WriteLine($"MEASURE #994 J2 acceleration in the Earth's frame against its closed form about SOFA's pole: {worst:E3} relative");
        // The rounding of the sum (a few ulps of the central term) and the pole within 1.7e-11 rad times J2: 1.030e-15 at
        // worst over Linux x64, Windows x64 and macOS arm64 (CI run 50106474510, 2026-12-17), twice it
        Assert.True(worst < 2.1e-15, $"{worst:E3}");
    }

    private static readonly TimeSystem_Time LeoEpoch = new(2025, 6, 1, 0, 0, 0, TimeScale.TDB);
    private static int _nextId = -994100;

    private static Spacecraft Leo(CelestialItem centre, TimeSystem_Time epoch)
    {
        int id = System.Threading.Interlocked.Decrement(ref _nextId);
        var earth = centre as CelestialBody ?? PlanetsAndMoons.EarthBody;
        double r0 = 6778137.0;
        double v0 = System.Math.Sqrt(TestHelpers.EarthKernelGm.Value / r0); // the same state about the Earth and in SSB mode
        var geocentric = new StateVector(new Vector3(r0, 0.0, 0.0), new Vector3(0.0, v0 * System.Math.Cos(0.9), v0 * System.Math.Sin(0.9)),
            earth, epoch, Frames.Frame.ICRF);
        var initial = centre is CelestialBody ? geocentric : geocentric.RelativeTo(centre, Aberration.None).ToStateVector();
        return new Spacecraft(id, $"EOP{-id}", 100.0, initial, sectionalArea: 10.0, dragCoefficient: 2.2);
    }

    private static Vector3 RunLeo(bool rk78, bool ssb, TimeSystem_Time epoch, bool drag, int degree)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, epoch,
            degree > 1 ? GeopotentialModelParameters.Egm2008(degree) : null, new Nrlmsise00Model(SpaceWeather.Nominal));
        var spacecraft = Leo(ssb ? Barycenters.SolarSystemBarycenter : earth, epoch);
        var window = new Window(epoch, TimeSpan.FromHours(3.0));
        var solution = spacecraft.Propagate(window, new PropagationOptions
        {
            Integrator = rk78 ? RK78IntegratorOptions.Default : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(5.0) },
            ThirdBodies = ssb ? [earth, Stars.SunBody] : [earth, PlanetsAndMoons.MoonBody, Stars.SunBody],
            AtmosphericDrag = drag,
            CovariancePropagation = CovariancePropagationOptions.None
        });
        var end = solution.GetStateVector(window.EndDate);
        return ssb ? end.RelativeTo(earth, Aberration.None).ToStateVector().Position : end.Position;
    }

    public static TheoryData<bool, bool> Paths() => new() { { true, false }, { false, false }, { true, true }, { false, true } };

    [Theory]
    [MemberData(nameof(Paths))]
    public void APropagation_ReadsTheItrs_ByAFewCentimetres(bool rk78, bool ssb)
    {
        // A LEO of 3 h with drag (NRLMSISE-00), and EGM2008 10x10 about the Earth: the Earth's orientation enters the drag
        // (co-rotation, geodetic altitude) and the field; with the setting it is the ITRS, 27 cm at most from ITRF93 on
        // the ground (frames.md), so the trajectory moves by centimetres; without it, ITRF93 as before
        var without = RunLeo(rk78, ssb, LeoEpoch, drag: true, degree: ssb ? 0 : 10);
        Vector3 with;
        using (EarthOrientation.Set(EarthOrientation.From2025.Value))
        {
            with = RunLeo(rk78, ssb, LeoEpoch, drag: true, degree: ssb ? 0 : 10);
        }

        var again = RunLeo(rk78, ssb, LeoEpoch, drag: true, degree: ssb ? 0 : 10);
        double moved = (with - without).Magnitude();
        _output.WriteLine($"MEASURE #994 {(rk78 ? "RK7(8)" : "Velocity-Verlet")} {(ssb ? "SSB mode, listed Earth with drag" : "about the Earth, EGM2008 10x10 and drag")}, 3 h: ITRS against ITRF93 {moved:E3} m");
        Assert.Equal(without, again);
        Assert.True(moved > 0.0, "the setting changed nothing");
        // The ITRS turns the field and the atmosphere by 8.7 mas at most: millimetres over 3 h, measured on Linux x64
        // (2026-12-17) 2.4e-3 m (RK7(8)) and 6.0e-3 m (Velocity-Verlet) about the Earth, 5.9e-3 m and 8.2e-4 m in SSB mode;
        // the worst of Linux x64, Windows x64 and macOS arm64 (CI run 50106474510, 2026-12-17) 6.361e-3 m (RK7(8) in SSB mode on macOS): twice it
        Assert.True(moved < 1.3e-2, $"{moved:E3} m");
    }

    [Fact]
    public void TheCost_OfTheEarthFrame_IsReportedOnEveryPlatform()
    {
        // The cost of the ITRS where a propagation pays it, logged on the three platforms of the CI (Release), no threshold:
        // the 1441 points of the orientation grid of a day (60 s), one evaluation of the chain a point, against SPICE's
        // batched read of ITRF93; and the build of a LEO day's propagator (EGM2008 10x10, NRLMSISE-00), which reads that grid
        static double Best(int runs, Action action)
        {
            double best = double.MaxValue;
            for (int k = 0; k < runs; k++)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                action();
                best = System.Math.Min(best, watch.Elapsed.TotalMilliseconds);
            }

            return best;
        }

        var epochs = Enumerable.Range(0, 1441).Select(i => LeoEpoch.AddSeconds(60.0 * i)).ToArray();
        var rotations = new Quaternion[epochs.Length];
        var rates = new Vector3[epochs.Length];
        var itrs = new ItrsFrame(EarthOrientation.From2025.Value);
        double spice = Best(7, () => Assert.True(SpiceApi.Instance.TryReadOrientationPoints(epochs, Frames.Frame.ITRF93, rotations, rates)));
        double managed = Best(7, () =>
        {
            foreach (var epoch in epochs) itrs.GetStateOrientationToIcrf(epoch);
        });

        double Build()
        {
            var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, LeoEpoch, GeopotentialModelParameters.Egm2008(10),
                new Nrlmsise00Model(SpaceWeather.Nominal));
            var spacecraft = Leo(earth, LeoEpoch);
            var options = new PropagationOptions
            {
                ThirdBodies = [earth, PlanetsAndMoons.MoonBody, Stars.SunBody],
                AtmosphericDrag = true,
                CovariancePropagation = CovariancePropagationOptions.None
            };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            _ = new CentralBodyPropagator(new Window(LeoEpoch, TimeSpan.FromDays(1.0)), spacecraft, options);
            return watch.Elapsed.TotalMilliseconds;
        }

        Build();
        double buildWithout = Enumerable.Range(0, 5).Min(_ => Build());
        double buildWith;
        using (EarthOrientation.Set(EarthOrientation.From2025.Value))
        {
            Build();
            buildWith = Enumerable.Range(0, 5).Min(_ => Build());
        }

        _output.WriteLine($"MEASURE #994 cost: grid of 1441 points, ITRS {1000.0 * managed / epochs.Length:F2} us a point, SPICE ITRF93 batched {1000.0 * spice / epochs.Length:F2} us a point; " +
                          $"LEO day propagator build (EGM2008 10x10, NRLMSISE-00), ITRF93 {buildWithout:F1} ms, ITRS {buildWith:F1} ms");
        Assert.All(rotations, q => Assert.Equal(1.0, q.Magnitude(), 12));
    }

    [Fact]
    public void OutsideTheParameters_OnlyAPropagationThatReadsTheOrientationThrows()
    {
        // 2024-03-01: before the first day of the excerpt (2025-01-01); a point mass without drag reads no orientation (#595)
        var epoch = new TimeSystem_Time(2024, 3, 1, 0, 0, 0, TimeScale.TDB);
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var pointMass = RunLeo(true, false, epoch, drag: false, degree: 0);
        Assert.True(pointMass.Magnitude() > 6.0e6);
        Assert.Throws<InvalidOperationException>(() => RunLeo(true, false, epoch, drag: true, degree: 0));
    }

    private static (CentralBodyPropagator Propagator, Window Window) LeoPropagator(bool rk78)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, LeoEpoch, GeopotentialModelParameters.Egm2008(10),
            new Nrlmsise00Model(SpaceWeather.Nominal));
        var window = new Window(LeoEpoch, TimeSpan.FromHours(1.0));
        return (new CentralBodyPropagator(window, Leo(earth, LeoEpoch), new PropagationOptions
        {
            Integrator = rk78 ? RK78IntegratorOptions.Default : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(5.0) },
            ThirdBodies = [earth, PlanetsAndMoons.MoonBody, Stars.SunBody],
            AtmosphericDrag = true,
            CovariancePropagation = CovariancePropagationOptions.None
        }), window);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APropagation_IsOneEarthFrame_TheSettingOfItsBuild(bool rk78)
    {
        StateVector[] Reads(PropagationSolution solution, Window window) =>
            window.Sample(TimeSpan.FromSeconds(1234.5), includeEnd: true).Select(t => solution.GetStateVector(t)).ToArray();

        // Twins built under the setting: the first run and read under it; the second run and read after it is cleared,
        // and the solution of the first read again after the clear on epochs no earlier read extended (the continuous
        // extension of RK7(8) computed at those reads evaluates the forces of the run): the same states, bit for bit, the
        // orientation cache of the run serving its frame (before, the run keyed it on the central body's frame read again,
        // ITRF93 after the clear, and computed the ITRS of its forces outside the cache, 1.8e-10 m off in 20 min)
        StateVector[] expected;
        PropagationSolution first;
        CentralBodyPropagator second;
        Window window;
        using (EarthOrientation.Set(EarthOrientation.From2025.Value))
        {
            var (p1, w) = LeoPropagator(rk78);
            window = w;
            (second, _) = LeoPropagator(rk78);
            first = p1.Propagate();
            expected = Reads(first, window);
        }

        Assert.Equal(expected, Reads(second.Propagate(), window));
        var shifted = new Window(window.StartDate.AddSeconds(17.0), window.EndDate);
        var lateFirst = Reads(first, shifted);
        Assert.Equal(lateFirst, Reads(second.Propagate(), shifted));

        // Twins built without the setting, the second run under it: ITRF93, as the first
        var (q1, _) = LeoPropagator(rk78);
        var (q2, _) = LeoPropagator(rk78);
        var itrf93 = Reads(q1.Propagate(), window);
        using (EarthOrientation.Set(EarthOrientation.From2025.Value))
        {
            Assert.Equal(itrf93, Reads(q2.Propagate(), window));
        }

        Assert.NotEqual(expected[^1].Position, itrf93[^1].Position);
    }
}
