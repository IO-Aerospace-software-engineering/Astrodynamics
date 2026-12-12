// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// The attitude of a propagated spacecraft is its law evaluated on the solution at the epoch read (#955, C9, decided by S.
/// Guillet, 2026-12-11): the read against <c>law.ComputeStateOrientation(solution.GetStateVector(t))</c>, at 0 rad, on the
/// orbits of #592, where the sampled record of 11.x was 1.5e-3 to 2.1e-3 rad off at 60 s outputs and π in roll near the
/// singular direction of a single-vector law; its angular velocity, the central difference of the law over ±0.5 s, against
/// the exact rate of the LVLH frame of a two-body orbit; the frozen timeline, read after the run whatever the maneuvers of
/// the plan become; the coverage of the solution.
/// </summary>
public class ExactAttitudeTests
{
    private readonly ITestOutputHelper _output;

    public ExactAttitudeTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static readonly TimeSystem.Time Start = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);

    private sealed record Case(double A, double E, double I, double Raan, double ArgP, double M, double Duration);

    /// <summary>#592's orbit: nadir passes within 0.5° of −front, where the shortest arc turns its roll fast.</summary>
    private static readonly Case Issue = new(6878137.0, 0.0, 0.5, 0.0, 0.0, 60.0, 1200.0);

    /// <summary>An inclined LEO, one orbit.</summary>
    private static readonly Case Leo = new(6778137.0, 0.001, 51.6, 30.0, 40.0, 10.0, 5600.0);

    /// <summary>A Molniya orbit (e = 0.74), half an orbit from its perigee.</summary>
    private static readonly Case Molniya = new(26600000.0, 0.74, 63.4, 30.0, 270.0, 0.0, 21600.0);

    private static Frames.Frame FrameOf(string name) => name == "ICRF" ? Frames.Frame.ICRF : new Frames.Frame(name);

    private static (Spacecraft Spacecraft, PropagationSolution Solution, Attitude Law) Run(int naifId, Case c, string law,
        string integrator = "RK78", string frame = "ICRF", bool thirdBodies = true)
    {
        var earth = PlanetsAndMoons.EarthBody;
        var d = IO.Astrodynamics.Constants.Deg2Rad;
        var start = new KeplerianElements(c.A, c.E, c.I * d, c.Raan * d, c.ArgP * d, c.M * d, earth, Start, Frames.Frame.ICRF)
            .ToStateVector().ToFrame(FrameOf(frame)).ToStateVector();
        var sc = new Spacecraft(naifId, "EXACT" + (-naifId), 1000.0, start);
        Attitude attitude = law switch
        {
            "Nadir" => new NadirAttitude(Start, TimeSpan.Zero, earth),
            "Prograde" => new ProgradeAttitude(Start, TimeSpan.Zero, earth),
            "Lvlh" => TriadAttitude.CreateLvlh(Start, TimeSpan.Zero, earth),
            "InstrumentTriad" => new TriadAttitude(
                sc.AddCircularInstrument("CAM", 0.1, Vector3.VectorZ, Vector3.VectorX, new Vector3(0.3, 0.5, 0.2)),
                new CelestialAttitudeTarget(earth), new CelestialAttitudeTarget(Stars.SunBody), Start, TimeSpan.Zero, earth),
            _ => throw new ArgumentException(law)
        };
        sc.SetManeuvers(attitude);
        var options = new PropagationOptions
        {
            Integrator = integrator == "VV"
                ? new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) }
                : new RK78IntegratorOptions { RelativeTolerance = 1e-12, AbsoluteTolerance = 1e-12 },
            ThirdBodies = thirdBodies ? [PlanetsAndMoons.MoonBody, Stars.SunBody] : []
        };
        var solution = sc.Propagate(new Window(Start, Start.AddSeconds(c.Duration)), options);
        return (sc, solution, attitude);
    }

    private static double Angle(in Quaternion a, in Quaternion b)
    {
        var q = a.Conjugate() * b;
        return 2.0 * System.Math.Atan2(q.VectorPart.Magnitude(), System.Math.Abs(q.W));
    }

    private static IEnumerable<TimeSystem.Time> Grid(double duration, double step)
    {
        for (double s = 0.0; s <= duration; s += step) yield return Start.AddSeconds(s);
    }

    /// <summary>
    /// The read of the attitude is its law on the solution at the epoch, every 0.25 s and at the former 60 s outputs, on
    /// #592's orbits, both integrators, in ICRF and from ECLIPJ2000: 0 rad, where the record of 11.x interpolated samples
    /// (1.6e-3 rad for the nadir law and 1.5e-3 rad for the instrument TRIAD at 60 s outputs on the LEO, π in roll on #592's
    /// orbit). The rotation alone (<c>GetRotationToICRF</c>, the instruments') is the same.
    /// </summary>
    [Theory]
    [InlineData("Nadir", "RK78", "ICRF", "Leo", -9551)]
    [InlineData("InstrumentTriad", "RK78", "ICRF", "Leo", -9552)]
    [InlineData("Nadir", "RK78", "ICRF", "Issue", -9553)]
    [InlineData("Prograde", "VV", "ICRF", "Leo", -9554)]
    [InlineData("Lvlh", "RK78", "ECLIPJ2000", "Leo", -9555)]
    [InlineData("InstrumentTriad", "VV", "ECLIPJ2000", "Leo", -9556)]
    public void TheRead_IsTheLawOnTheSolution(string law, string integrator, string frame, string orbit, int naifId)
    {
        var c = orbit == "Issue" ? Issue : Leo;
        var (sc, solution, attitude) = Run(naifId, c, law, integrator, frame);
        double worst = 0.0, rotationOnly = 0.0;
        foreach (var t in Grid(c.Duration, 0.25).Concat(Grid(c.Duration, 60.0)))
        {
            var read = sc.Frame.GetStateOrientationToIcrf(t);
            var expected = attitude.ComputeStateOrientation(solution.GetStateVector(t)).Rotation;
            worst = System.Math.Max(worst, Angle(read.Rotation, expected));
            rotationOnly = System.Math.Max(rotationOnly, Angle(sc.Frame.GetRotationToICRF(t), read.Rotation));
            Assert.Equal(sc.Frame, read.ReferenceFrame);
        }

        _output.WriteLine($"MEASURE #955 C9 {law} {integrator} {frame} {orbit}: read - law {worst:E3} rad, rotation alone - read {rotationOnly:E3} rad");
        Assert.Equal(0.0, worst);
        Assert.Equal(0.0, rotationOnly);
    }

    // Twice the worst over Linux, Windows and macOS arm64 (CI run 48950695632, 2026-12-12, the same on the three), rad/s: the central
    // difference of the LVLH law over ±0.5 s against h / r², the exact rate of the LVLH frame of a two-body orbit, its
    // truncation near the perigee of the Molniya orbit, 1.078e-10 rad/s (7.4e-8 of the rate; 3.257e-13 rad/s on the LEO)
    private const double LvlhRate = 2.2e-10;

    /// <summary>
    /// The angular velocity of a read is the central difference of the law over ±0.5 s
    /// (<c>AttitudeTimeline.RateHalfSpanSeconds</c>), one-sided within 0.5 s of an end of its interval: against the rate of
    /// the LVLH frame of a two-body orbit, (r × v) / r², exact for a Keplerian motion (point mass, RK7(8) at 1e-12), on the
    /// LEO and the Molniya orbit, the central part in its interval and the one-sided part at the activation and the end.
    /// </summary>
    [Theory]
    [InlineData("Leo", -9561)]
    [InlineData("Molniya", -9562)]
    public void TheRate_IsTheRateOfTheLaw(string orbit, int naifId)
    {
        var c = orbit == "Leo" ? Leo : Molniya;
        var (sc, solution, _) = Run(naifId, c, "Lvlh", thirdBodies: false);
        double central = 0.0, oneSided = 0.0;
        var epochs = Grid(c.Duration, 7.3).Concat(new[] { Start, Start.AddSeconds(0.2), Start.AddSeconds(c.Duration - 0.2), Start.AddSeconds(c.Duration) });
        foreach (var t in epochs)
        {
            var state = solution.GetStateVector(t);
            double r = state.Position.Magnitude();
            var exact = state.Position.Cross(state.Velocity) / (r * r);
            var read = sc.Frame.GetStateOrientationToIcrf(t);
            // The convention of the frames: ICRF relative to the spacecraft, in the spacecraft frame
            var rate = read.AngularVelocity.Inverse().Rotate(read.Rotation);
            double error = (rate - exact).Magnitude();
            bool nearAnEnd = (t - Start).TotalSeconds < AttitudeTimeline.RateHalfSpanSeconds ||
                             (Start.AddSeconds(c.Duration) - t).TotalSeconds < AttitudeTimeline.RateHalfSpanSeconds;
            if (nearAnEnd) oneSided = System.Math.Max(oneSided, error);
            else central = System.Math.Max(central, error);
        }

        _output.WriteLine($"MEASURE #955 C9 rate LVLH {orbit}: central {central:E3} rad/s, one-sided {oneSided:E3} rad/s");
        Assert.True(central <= LvlhRate, $"central {central:E3} rad/s");
        Assert.True(oneSided <= LvlhRateOneSided, $"one-sided {oneSided:E3} rad/s");
    }

    // Twice the worst over Linux, Windows and macOS arm64 (CI run 48950695632, 2026-12-12, the same on the three), rad/s: the one-sided difference within 0.5 s of an end of the
    // interval of the law, first order in its span: 1.595e-10 rad/s at the perigee of the Molniya orbit, where the angular
    // acceleration of the LVLH frame is zero, 1.444e-10 rad/s on the LEO
    private const double LvlhRateOneSided = 3.2e-10;

    /// <summary>
    /// The timeline is frozen on the solution: a later plan of the law on another spacecraft, whose body axes differ, does
    /// not change the attitude read, nor does the next re-arm restore the centre the law was given (null, inferred by the
    /// run), the axes and the centre of the run being kept. A law of the plan read from several threads gives one attitude.
    /// </summary>
    [Fact]
    public void TheTimeline_IsFrozenOnTheSolution()
    {
        var earth = PlanetsAndMoons.EarthBody;
        var orbit = new KeplerianElements(Leo.A, Leo.E, 0.9, 0.5, 0.7, 0.1, earth, Start, Frames.Frame.ICRF);
        var sc = new Spacecraft(-9571, "EXACT9571", 1000.0, orbit, bodyFront: Vector3.VectorX, bodyRight: Vector3.VectorY.Inverse(), bodyUp: Vector3.VectorZ);
        var law = new NadirAttitude(Start);
        sc.SetManeuvers(law);
        sc.Propagate(new Window(Start, Start.AddSeconds(1200.0)), new PropagationOptions { ThirdBodies = [] });
        var epochs = Grid(1200.0, 13.7).ToArray();
        var before = epochs.Select(t => sc.Frame.GetStateOrientationToIcrf(t)).ToArray();
        // The front +X along nadir
        Assert.All(epochs.Zip(before), pair => Assert.True(
            (Vector3.VectorX.Rotate(pair.Second.Rotation) + sc.GetGeometricStateRelativeTo(pair.First, earth).Position.Normalize()).Magnitude() < 1e-12));

        // The law in the plan of another spacecraft of the default axes, which re-arms the given centre at its run
        var other = new Spacecraft(-9572, "EXACT9572", 1000.0, orbit);
        sc.SetManeuvers();
        other.SetManeuvers(law);
        other.Propagate(new Window(Start, Start.AddSeconds(60.0)), new PropagationOptions { ThirdBodies = [] });
        Assert.Null(law.GivenCenter);

        var after = epochs.Select(t => sc.Frame.GetStateOrientationToIcrf(t)).ToArray();
        var parallel = new StateOrientation[epochs.Length];
        Parallel.For(0, epochs.Length, i => parallel[i] = sc.Frame.GetStateOrientationToIcrf(epochs[i]));
        for (int i = 0; i < epochs.Length; i++)
        {
            Assert.Equal(before[i].Rotation, after[i].Rotation);
            Assert.Equal(before[i].AngularVelocity, after[i].AngularVelocity);
            Assert.Equal(before[i].Rotation, parallel[i].Rotation);
        }
    }

    /// <summary>
    /// The attitude covers the states of the solution (#527): a read outside it throws, the rotation alone too, and the
    /// frame of the spacecraft centred on itself is read within the light time of a corrected read beyond the end, where the
    /// states are stepped (#955, C7), on the law there. Before 12.0.0 the first or last sample of the record was held at
    /// any epoch.
    /// </summary>
    [Fact]
    public void TheAttitude_CoversTheSolution()
    {
        var (sc, solution, attitude) = Run(-9581, Leo with { Duration = 600.0 }, "Nadir");
        var end = Start.AddSeconds(600.0);
        Assert.Throws<InvalidOperationException>(() => sc.Frame.GetStateOrientationToIcrf(end.AddSeconds(1.0)));
        Assert.Throws<InvalidOperationException>(() => sc.Frame.GetStateOrientationToIcrf(Start.AddSeconds(-1.0)));
        Assert.Throws<InvalidOperationException>(() => sc.Frame.GetRotationToICRF(end.AddSeconds(1.0)));

        // Within 1.5 s past the end: the law on the state stepped beyond it
        var past = end.AddSeconds(1.2);
        var read = sc.Frame.OrientationToIcrfWithin(past, 1.5).Rotation;
        var state = sc.GetGeometricStateRelativeTo(past, PlanetsAndMoons.EarthBody, 1.5);
        Assert.Equal(0.0, Angle(read, attitude.ComputeStateOrientation(state).Rotation));
        Assert.NotNull(solution);
    }

    /// <summary>
    /// An attitude activated at the end of the window, or one tick past it within the slack of the end of the chain, which
    /// the run executes: its interval starts at the end of the solution (review of #955 C9: an interval past the end made the
    /// rate of the last half second and the CK read a state outside the solution). The attitude is read up to the end, the
    /// last law in force there, and the CK is written.
    /// </summary>
    [Theory]
    [InlineData(0L, -9591)]
    [InlineData(1L, -9592)]
    public void AnAttitudeActivatedAtTheEnd_IsReadAndWritten(long ticksPastTheEnd, int naifId)
    {
        var earth = PlanetsAndMoons.EarthBody;
        var orbit = new KeplerianElements(Leo.A, Leo.E, 0.9, 0.5, 0.7, 0.1, earth, Start, Frames.Frame.ICRF);
        var sc = new Spacecraft(naifId, "EXACT" + (-naifId), 1000.0, orbit);
        var window = new Window(Start, Start.AddSeconds(600.0));
        var lead = new NadirAttitude(Start, TimeSpan.FromSeconds(60.0), earth);
        var last = new ProgradeAttitude(window.EndDate.Add(TimeSpan.FromTicks(ticksPastTheEnd)), TimeSpan.Zero, earth);
        sc.SetManeuvers(lead, last);
        var solution = sc.Propagate(window, new PropagationOptions { ThirdBodies = [] });
        bool executed = sc.ExecutedManeuvers.Contains(last);
        _output.WriteLine($"MEASURE #955 C9 activation {ticksPastTheEnd} tick past the end: executed {executed}");

        for (int k = 0; k <= 10; k++)
        {
            var t = window.EndDate.AddSeconds(-0.1 * k);
            var read = sc.Frame.GetStateOrientationToIcrf(t);
            Assert.True(double.IsFinite(read.AngularVelocity.Magnitude()));
        }

        var law = executed ? (Attitude)last : lead;
        var atTheEnd = sc.Frame.GetStateOrientationToIcrf(window.EndDate).Rotation;
        Assert.Equal(0.0, Angle(atTheEnd, law.ComputeStateOrientation(solution.GetStateVector(window.EndDate)).Rotation));
        var records = sc.Frame.CkRecords(window, TimeSpan.FromSeconds(60.0));
        Assert.True(records.Zip(records.Skip(1), (a, b) => b.Epoch > a.Epoch).All(x => x), "the CK records are not increasing");
        LabelAssert.Equal(window.EndDate, records[^1].Epoch);
    }
}
