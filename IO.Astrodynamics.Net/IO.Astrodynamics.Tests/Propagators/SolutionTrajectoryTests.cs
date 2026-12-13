// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.MonteCarlo;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The solution as the one source of a propagated trajectory (#955, decided by S. Guillet, 2026-12-11): the reads of a
/// propagated spacecraft are its solution at the epoch asked, bit for bit, whatever its integrator (C2, C3), at an impulse
/// the state after it (C6), beyond the ends within the light time the dynamics stepped (C7); a grid is
/// <see cref="PropagationSolution.Sample"/> (C1); a TLE spacecraft reads SGP4 (C4); the tables and the hand attitudes are
/// refused on a propagated spacecraft (C5); the evaluations of a solution do not nest, a spacecraft is not a third body,
/// and the rotation into a spacecraft frame runs after the SPICE lock (C8).
/// </summary>
public class SolutionTrajectoryTests
{
    private readonly ITestOutputHelper _output;

    public SolutionTrajectoryTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    /// <summary>A read stepped 1.3 s beyond an end against the same dynamics converged by 32 sub-steps from that end,
    /// RK7(8) at 1e-9, m, twice the worst over Linux x64, Windows x64 and macOS arm64 (2.212e-8 m past the end, 3.201e-9 m
    /// before the start, on the three; CI run 49034608052 of #964, 2026-12-12). Before
    /// #961 the reference was the longer propagation read there by a shortened step (1.009e-7 m, CI run 48881200296); since
    /// #961 that read is the continuous extension of its step, whose own error (micrometres) the bound would measure.</summary>
    internal const double MarginRk = 4.5e-8;

    /// <summary>The XLT read from the Moon at the end against the state of the margin at the epoch of its light time, the
    /// light-time iteration alone, RK7(8), m: 0 m on the three platforms (CI run 49034608052 of #964), the read the state
    /// of the margin to the bit.</summary>
    internal const double MarginXltRk = 0.0;

    /// <summary>The same in Velocity-Verlet at 1 s, m: 1.097e-3 m on the three platforms alike (past the end and the XLT
    /// read; CI run 48881200296, 2026-12-11), the difference of two Velocity-Verlet integrations whose steps fall differently; twice the
    /// worst, rounded up.</summary>
    internal const double MarginVv = 2.2e-3;

    private static readonly Time Start = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
    private static readonly Window OneHour = new(Start, Start.AddHours(1.0));
    private static int _nextId = -955100;

    private static int NextId() => Interlocked.Decrement(ref _nextId);

    private static CelestialBody Earth() => new(PlanetsAndMoons.Earth, Frame.ICRF, Start);

    private static StateVector Leo(CelestialBody earth, Frame frame = null)
    {
        var orbit = new StateVector(new Vector3(6800000.0, 1000.0, -2000.0), new Vector3(10.0, 6800.0, 3500.0), earth, Start,
            Frame.ICRF);
        return frame == null || frame == Frame.ICRF ? orbit : orbit.ToFrame(frame).ToStateVector();
    }

    private static Spacecraft NewSpacecraft(IO.Astrodynamics.OrbitalParameters.OrbitalParameters orbit)
    {
        int id = NextId();
        return new Spacecraft(id, $"SOL{-id}", 100.0, orbit);
    }

    private static PropagationOptions Options(string integrator) => new()
    {
        Integrator = integrator == "VV"
            ? new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) }
            : new RK78IntegratorOptions(),
        CovariancePropagation = CovariancePropagationOptions.None
    };

    // Epochs at, around and between the former outputs (every 60 s), the ends included
    private static readonly double[] Offsets = [0.0, 0.25, 59.9, 60.0, 437.123, 1800.0, 2999.5, 3599.75, 3600.0];

    /// <summary>
    /// The read of a propagated spacecraft from its central body is its solution, bit for bit, at the former outputs and
    /// between them, both integrators (C2, C3: a Velocity-Verlet solution is kept), in the frame of the propagation rotated
    /// by the constant rotation of the run (here ECLIPJ2000).
    /// </summary>
    [Theory]
    [InlineData("RK78", false)]
    [InlineData("RK78", true)]
    [InlineData("VV", false)]
    [InlineData("VV", true)]
    public void Read_IsTheSolution_BitForBit(string integrator, bool eclipticFrame)
    {
        var earth = Earth();
        var frame = eclipticFrame ? Frame.ECLIPJ2000 : Frame.ICRF;
        var spacecraft = NewSpacecraft(Leo(earth, frame));
        var solution = spacecraft.Propagate(OneHour, Options(integrator));
        Assert.Same(solution, spacecraft.LastPropagation);
        Assert.True(spacecraft.IsPropagated);
        var rotation = eclipticFrame ? Frame.ECLIPJ2000.ToFrame(Frame.ICRF, Start).Rotation : (IO.Astrodynamics.Math.Quaternion?)null;

        foreach (double offset in Offsets)
        {
            var epoch = Start.AddSeconds(offset);
            var expected = solution.GetStateVector(epoch);
            var expectedPosition = rotation is { } q ? expected.Position.Rotate(q) : expected.Position;
            var expectedVelocity = rotation is { } r ? expected.Velocity.Rotate(r) : expected.Velocity;
            var read = spacecraft.GetEphemeris(epoch, earth, Frame.ICRF, Aberration.None);
            Assert.Equal(expectedPosition, read.Position);
            Assert.Equal(expectedVelocity, read.Velocity);
            Assert.Null(read.Covariance);
            var geometric = spacecraft.GetGeometricStateRelativeTo(epoch, earth);
            Assert.Equal(expectedPosition, geometric.Position);
            Assert.Equal(expectedVelocity, geometric.Velocity);
        }

        // Outside the solution, without a margin: the read of decision 81 of #668
        Assert.Throws<InvalidOperationException>(() => spacecraft.GetGeometricStateRelativeTo(Start.AddSeconds(-1.0), earth));
        Assert.Throws<InvalidOperationException>(() => spacecraft.GetGeometricStateRelativeTo(Start.AddSeconds(3601.0), earth));
    }

    /// <summary>
    /// In SSB mode the solution is about the Sun: the read from the Sun is the solution, bit for bit, the read from the
    /// Earth chained through the data provider.
    /// </summary>
    [Fact]
    public void Read_InSsbMode_IsTheSolution()
    {
        var sun = new CelestialBody(Stars.Sun, Frame.ICRF, Start);
        var earth = Earth();
        var earthFromSsb = earth.GetGeometricStateRelativeTo(Start, Barycenters.SolarSystemBarycenter);
        var leo = Leo(earth);
        var heliocentric = new StateVector(earthFromSsb.Position + leo.Position, earthFromSsb.Velocity + leo.Velocity,
            Barycenters.SolarSystemBarycenter, Start, Frame.ICRF);
        var spacecraft = NewSpacecraft(heliocentric);
        var solution = spacecraft.Propagate(OneHour, Options("RK78") with { ThirdBodies = [earth] });
        Assert.Equal(10, solution.Observer.NaifId);
        foreach (double offset in Offsets)
        {
            var epoch = Start.AddSeconds(offset);
            var expected = solution.GetStateVector(epoch);
            var read = spacecraft.GetEphemeris(epoch, sun, Frame.ICRF, Aberration.None);
            Assert.Equal(expected.Position, read.Position);
            Assert.Equal(expected.Velocity, read.Velocity);
        }
    }

    /// <summary>
    /// At an impulse a read gives the state after it, the solution's later segment (C6, #540), just before it the state
    /// before it, both integrators.
    /// </summary>
    [Theory]
    [InlineData("RK78")]
    [InlineData("VV")]
    public void Read_AtAnImpulse_IsTheStateAfterIt(string integrator)
    {
        var earth = Earth();
        var spacecraft = NewSpacecraft(Leo(earth));
        var tank = new FuelTank("ft", 1000.0, 1000.0, "model", "sn");
        spacecraft.AddFuelTank(tank);
        var engine = new Engine("eng", 300.0, 10.0, tank, "model", "sn");
        spacecraft.AddEngine(engine);
        var burn = new ApogeeHeightManeuver(8000000.0, engine, Start.AddSeconds(600.0), maneuverCenter: earth);
        spacecraft.SetManeuvers(burn);
        var solution = spacecraft.Propagate(new Window(Start, Start.AddHours(2.0)), Options(integrator));
        var impulse = Assert.Single(solution.Maneuvers).Epoch;
        var after = solution.GetStateVector(impulse);
        var read = spacecraft.GetEphemeris(impulse, earth, Frame.ICRF, Aberration.None);
        Assert.Equal(after.Position, read.Position);
        Assert.Equal(after.Velocity, read.Velocity);
        var justBefore = impulse.AddSeconds(-1e-3);
        Assert.Equal(solution.GetStateVector(justBefore).Velocity, spacecraft.GetEphemeris(justBefore, earth, Frame.ICRF, Aberration.None).Velocity);
        Assert.True((read.Velocity - spacecraft.GetEphemeris(justBefore, earth, Frame.ICRF, Aberration.None).Velocity).Magnitude() > 1.0);
    }

    /// <summary>
    /// <see cref="PropagationSolution.Sample"/> (C1): the epochs of <c>window.Sample(step, includeEnd: true)</c>, in the scale
    /// of the window's start, each state <see cref="PropagationSolution.GetStateVector"/> at its epoch, its covariance in
    /// covariance mode; a step of zero or less, or a window that leaves the solution, throws
    /// <see cref="ArgumentOutOfRangeException"/> naming it.
    /// </summary>
    [Fact]
    public void Sample_IsGetStateVectorOnTheGridOfTheWindow()
    {
        var earth = Earth();
        var solution = NewSpacecraft(Leo(earth)).Propagate(OneHour, Options("RK78"));

        // A UTC window inside the solution, a step that does not divide it: the end appended, the labels UTC
        var utc = new Window(Start.ToUtc().AddSeconds(10.0), Start.ToUtc().AddSeconds(1000.0));
        var step = TimeSpan.FromSeconds(70.0);
        var samples = solution.Sample(utc, step);
        var epochs = utc.Sample(step, includeEnd: true).ToArray();
        Assert.Equal(epochs.Length, samples.Count);
        for (int i = 0; i < epochs.Length; i++)
        {
            LabelAssert.Equal(epochs[i], samples[i].Epoch);
            var expected = solution.GetStateVector(epochs[i]);
            Assert.Equal(expected.Position, samples[i].Position);
            Assert.Equal(expected.Velocity, samples[i].Velocity);
            Assert.Same(solution.Observer, samples[i].Observer);
            Assert.Equal(solution.Frame, samples[i].Frame);
        }

        LabelAssert.Equal(utc.EndDate, samples[^1].Epoch);

        // The whole solution, every 60 s: 61 states, the ends those of the window
        var whole = solution.Sample(solution.Window, TimeSpan.FromSeconds(60.0));
        Assert.Equal(61, whole.Count);
        Assert.Equal(solution.GetStateVector(solution.Window.EndDate).Position, whole[^1].Position);

        // The errors
        var stepError = Assert.Throws<ArgumentOutOfRangeException>(() => solution.Sample(utc, TimeSpan.Zero));
        Assert.Equal("step", stepError.ParamName);
        Assert.Equal("step", Assert.Throws<ArgumentOutOfRangeException>(() => solution.Sample(utc, TimeSpan.FromSeconds(-1.0))).ParamName);
        Assert.Equal("window", Assert.Throws<ArgumentOutOfRangeException>(() =>
            solution.Sample(new Window(Start.AddSeconds(-1.0), Start.AddSeconds(10.0)), step)).ParamName);
        Assert.Equal("window", Assert.Throws<ArgumentOutOfRangeException>(() =>
            solution.Sample(new Window(Start.AddSeconds(3000.0), Start.AddSeconds(3601.0)), step)).ParamName);
    }

    /// <summary>
    /// In covariance mode each sampled state carries the covariance of <see cref="PropagationSolution.GetCovariance"/>, and
    /// the read of the spacecraft carries none (C2).
    /// </summary>
    [Fact]
    public void Sample_InCovarianceMode_CarriesTheCovariance_TheSpacecraftReadNone()
    {
        var earth = Earth();
        var leo = Leo(earth);
        var orbit = new StateVector(leo.Position, leo.Velocity, earth, Start, Frame.ICRF,
            IO.Astrodynamics.Math.Matrix.Diagonal(100.0, 100.0, 100.0, 1e-2, 1e-2, 1e-2));
        var spacecraft = NewSpacecraft(orbit);
        var solution = spacecraft.Propagate(OneHour, new PropagationOptions());
        Assert.True(solution.CovariancePropagation.IsActive);
        foreach (var sample in solution.Sample(new Window(Start.AddSeconds(30.0), Start.AddSeconds(900.0)), TimeSpan.FromSeconds(290.0)))
        {
            Assert.Equal(solution.GetCovariance(sample.Epoch), sample.Covariance!.Value);
            Assert.Null(spacecraft.GetEphemeris(sample.Epoch, earth, Frame.ICRF, Aberration.None).Covariance);
        }
    }

    /// <summary>
    /// Beyond the ends, within the light time of a corrected read, the dynamics are stepped (C7): past the end against a
    /// longer propagation of the same spacecraft, before the start against the solution of a propagation that started
    /// earlier; the differences are those of two integrations, not of an extrapolated polynomial. Past the margin the read
    /// throws.
    /// </summary>
    [Theory]
    [InlineData("RK78")]
    [InlineData("VV")]
    public void Margin_SteppedBeyondBothEnds(string integrator)
    {
        var earth = Earth();
        var options = Options(integrator);
        var reference = NewSpacecraft(Leo(earth)).Propagate(new Window(Start, Start.AddHours(1.0).AddSeconds(60.0)), options);
        var spacecraft = NewSpacecraft(Leo(earth));
        var solution = spacecraft.Propagate(OneHour, options);

        // Past the end, 1.3 s within a margin of 2 s; before the start, a propagation from the state at +600 s of the
        // reference, read 1.3 s before it
        var past = OneHour.EndDate.AddSeconds(1.3);
        var stepped = solution.StateWithin(past, 2.0)!.Value;
        var later = Start.AddSeconds(600.0);
        var lateStart = NewSpacecraft(reference.GetStateVector(later)).Propagate(new Window(later, OneHour.EndDate), options);
        var before = later.AddSeconds(-1.3);
        var backward = lateStart.StateWithin(before, 2.0)!.Value;

        // RK7(8): against the same dynamics converged by 32 sub-steps from that end (#961: a read of the longer propagation
        // is the extension of its step, whose own error the bound would measure); Velocity-Verlet: against the longer
        // propagation, the difference of two Velocity-Verlet integrations
        Vector3 expectedPast, expectedBefore;
        if (integrator == "VV")
        {
            expectedPast = reference.GetStateVector(past).Position;
            expectedBefore = reference.GetStateVector(before).Position;
        }
        else
        {
            expectedPast = ConvergedBeyond(solution, forward: true, past);
            expectedBefore = ConvergedBeyond(lateStart, forward: false, before);
        }

        double endDifference = (stepped.Position - expectedPast).Magnitude();
        double startDifference = (backward.Position - expectedBefore).Magnitude();
        _output.WriteLine($"MEASURE #955 C7 {integrator}: past the end {endDifference:E3} m, before the start {startDifference:E3} m");

        // The difference of two integrations (the former Lagrange extrapolation was 1.02e3 m 1.28 s past a dense window)
        double bound = integrator == "VV" ? MarginVv : MarginRk;
        Assert.InRange(endDifference, 0.0, bound);
        Assert.InRange(startDifference, 0.0, bound);

        // Outside the margin: none, and the read of the spacecraft throws
        Assert.Null(solution.StateWithin(OneHour.EndDate.AddSeconds(2.5), 2.0));
        Assert.Throws<InvalidOperationException>(() => spacecraft.GetGeometricStateRelativeTo(past, earth));

        // The public read of the margin: a transmission read from the Moon at the end of the window reads the spacecraft
        // up to its light time past the end
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frame.ICRF, Start);
        var transmitted = spacecraft.GetEphemeris(OneHour.EndDate, moon, Frame.ICRF, Aberration.XLT);
        double xltDifference;
        if (integrator == "VV")
        {
            var transmittedReference = NewSpacecraft(Leo(earth));
            transmittedReference.Propagate(new Window(Start, Start.AddHours(1.0).AddSeconds(60.0)), options);
            xltDifference = (transmitted.Position - transmittedReference
                .GetEphemeris(OneHour.EndDate, moon, Frame.ICRF, Aberration.XLT).Position).Magnitude();
        }
        else
        {
            // The state of the margin at the epoch the transmission reaches the spacecraft, less the Moon at the end, both
            // from the solar system barycentre (the Earth moves 38 km in the 1.28 s of the light time); XLT is one
            // iteration, its light time that of the geometric range at the end
            var moonFromEarth = moon.GetGeometricStateRelativeTo(OneHour.EndDate, earth);
            double lightTime = (spacecraft.GetGeometricStateRelativeTo(OneHour.EndDate, earth).Position -
                                moonFromEarth.Position).Magnitude() / IO.Astrodynamics.Constants.SpeedOfLight;
            var arrival = OneHour.EndDate.AddSeconds(lightTime);
            var target = spacecraft.GetGeometricStateRelativeTo(arrival, earth, 2.0);
            var ssb = Barycenters.SolarSystemBarycenter;
            var earthMotion = earth.GetGeometricStateRelativeTo(arrival, ssb).Position -
                              earth.GetGeometricStateRelativeTo(OneHour.EndDate, ssb).Position;
            xltDifference = (transmitted.Position - (target.Position + earthMotion - moonFromEarth.Position)).Magnitude();
        }

        _output.WriteLine($"MEASURE #955 C7 {integrator}: XLT read from the Moon at the end {xltDifference:E3} m");
        Assert.InRange(xltDifference, 0.0, integrator == "VV" ? MarginVv : MarginXltRk);
    }

    // The solution of the dynamics of an RK7(8) solution beyond its end (forward) or before its start, to `epoch`, in 32
    // sub-steps from the end of its last accepted step or the start of its first
    private static Vector3 ConvergedBeyond(PropagationSolution solution, bool forward, Time epoch)
    {
        var segment = forward ? solution.Segments[^1] : solution.Segments[0];
        var step = forward ? segment.Steps[^1] : segment.Steps[0];
        var dynamics = solution.Dynamics;
        double t = forward ? step.CumulativeTime + step.StepSizeSeconds : step.CumulativeTime;
        double seconds = solution.TimeArgument.SecondsBetween(segment.BaseEpoch, epoch) - t;
        var stepper = new RK78Stepper(dynamics.Forces) { TimeArgument = dynamics.TimeArgument, Context = segment.Context };
        stepper.Reset(dynamics.Observer, dynamics.Frame, dynamics.Epoch);
        var position = forward ? step.EndPosition : step.StartPosition;
        var velocity = forward ? step.EndVelocity : step.StartVelocity;
        double dt = seconds / 32.0;
        lock (dynamics.SyncRoot)
        using (Frame.UseOrientationCache(dynamics.OrientationCacheFrame, dynamics.OrientationCache))
        {
            for (int i = 0; i < 32; i++)
            {
                stepper.Step(position, velocity, segment.BaseEpoch, t, dt, out var p, out var v, out _, out _);
                position = p;
                velocity = v;
                t += dt;
            }
        }

        return position;
    }

    /// <summary>
    /// A TLE spacecraft reads SGP4 (C4): <see cref="TlePropagator"/> re-arms it and stores nothing, a numerical
    /// propagation's solution dropped.
    /// </summary>
    [Fact]
    public void TleSpacecraft_ReadsSgp4_TlePropagatorStoresNothing()
    {
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
        var start = tle.Epoch;
        var window = new Window(start, start.AddHours(1.0));
        int id = NextId();
        var spacecraft = new Spacecraft(id, $"TLE{-id}", 100.0, tle);
        spacecraft.Propagate(window);
        Assert.NotNull(spacecraft.LastPropagation);

        var solution = new TlePropagator(window, spacecraft, TimeSpan.FromSeconds(60.0)).Propagate();
        Assert.Null(spacecraft.LastPropagation);
        Assert.False(spacecraft.IsPropagated);
        Assert.Null(spacecraft.TrajectoryCoverage);
        var earth = (CelestialItem)tle.Observer;
        foreach (double offset in new[] { 0.0, 30.0, 1234.5, 3600.0, 7200.0 })
        {
            var epoch = start.AddSeconds(offset);
            var sgp4 = tle.ToStateVector(epoch).ToFrame(Frame.ICRF).ToStateVector();
            var read = spacecraft.GetEphemeris(epoch, earth, Frame.ICRF, Aberration.None);
            Assert.True((read.Position - sgp4.Position).Magnitude() < 1e-6, $"{offset} s");
        }

        // The solution of the run is its own: TEME about the TLE's Earth, its window that of the samples
        Assert.Equal(Frame.TEME, solution.Frame);
        LabelAssert.Equal(window.EndDate.ToTdb(), solution.Window.EndDate);
    }

    /// <summary>
    /// The tables and the hand attitudes are for a spacecraft without a solution (C5): refused on a propagated spacecraft,
    /// accepted before, dropped by the propagation's re-arm.
    /// </summary>
    [Fact]
    public void TablesAndHandAttitudes_RefusedOnAPropagatedSpacecraft()
    {
        var earth = Earth();
        var spacecraft = NewSpacecraft(Leo(earth));
        var states = Enumerable.Range(0, 10).Select(i => Leo(earth).AtEpoch(Start.AddSeconds(60.0 * i)).ToStateVector()).ToArray();
        spacecraft.AddPropagatedStates(states);
        var identity = new StateOrientation(IO.Astrodynamics.Math.Quaternion.Identity, Vector3.Zero, Start, spacecraft.Frame);
        spacecraft.Frame.AddStateOrientationToIcrf(identity);
        LabelAssert.Equal(new Window(Start, Start.AddSeconds(540.0)), spacecraft.TrajectoryCoverage);

        spacecraft.Propagate(OneHour, Options("RK78"));
        LabelAssert.Equal(OneHour, spacecraft.TrajectoryCoverage);
        Assert.Throws<InvalidOperationException>(() => spacecraft.AddPropagatedStates(states));
        Assert.Throws<InvalidOperationException>(() => spacecraft.Frame.AddStateOrientationToIcrf(identity));
        Assert.Throws<InvalidOperationException>(() => spacecraft.Frame.ClearStateOrientations());
        // The trajectory is still the solution
        LabelAssert.Equal(OneHour, spacecraft.TrajectoryCoverage);
    }

    // A force that reads the spacecraft it is evaluated for: during the run the spacecraft has no solution, its two-body
    // orbit; after it, its solution, whose evaluation would run this force again
    private sealed class SelfReadingForce : ForceBase
    {
        private readonly CelestialBody _earth;

        internal SelfReadingForce(CelestialBody earth)
        {
            _earth = earth;
        }

        internal Spacecraft Target { get; set; }

        public override Vector3 Apply(StateVector stateVector)
        {
            _ = Target?.GetGeometricStateRelativeTo(stateVector.Epoch, _earth);
            return Vector3.Zero;
        }
    }

    /// <summary>
    /// The evaluation of a solution whose forces read a propagated spacecraft throws <see cref="InvalidOperationException"/>
    /// naming it (C8): a force that reads its own spacecraft would recurse without end, a stack overflow that ends the
    /// process.
    /// </summary>
    [Fact]
    public void AForceThatReadsItsSpacecraft_ThrowsAtTheEvaluation()
    {
        var earth = Earth();
        var spacecraft = NewSpacecraft(Leo(earth));
        var selfReading = new SelfReadingForce(earth);
        var integrator = new RK78Integrator();
        integrator.AddForce(new GravitationalAcceleration(earth));
        integrator.AddForce(selfReading);
        selfReading.Target = spacecraft;
        var solution = new CentralBodyPropagator(OneHour, spacecraft, integrator).Propagate();

        var inside = Start.AddSeconds(437.123);
        var error = Assert.Throws<InvalidOperationException>(() => spacecraft.GetGeometricStateRelativeTo(inside, earth));
        Assert.Contains(spacecraft.Name, error.Message);
        Assert.Throws<InvalidOperationException>(() => solution.GetStateVector(inside));

        // At the start no force runs: the stored state
        Assert.Equal(solution.GetStateVector(Start).Position, spacecraft.GetGeometricStateRelativeTo(Start, earth).Position);
    }

    /// <summary>
    /// A spacecraft is not a third body (C8): <see cref="PropagationOptions.ThirdBodies"/>, the bodies of a scenario, a
    /// Monte Carlo campaign and the third-body forces of an integrator refuse it with <see cref="ArgumentException"/> naming
    /// the parameter, before anything runs.
    /// </summary>
    [Fact]
    public void ASpacecraftThirdBody_IsRefused()
    {
        var earth = Earth();
        var other = NewSpacecraft(Leo(earth));
        var spacecraft = NewSpacecraft(Leo(earth));
        var options = Options("RK78") with { ThirdBodies = [other] };
        Assert.Equal("options", Assert.Throws<ArgumentException>(() => spacecraft.Propagate(OneHour, options)).ParamName);
        Assert.Equal("options", Assert.Throws<ArgumentException>(() => new CentralBodyPropagator(OneHour, spacecraft, options)).ParamName);
        Assert.False(spacecraft.IsPropagated);

        var integrator = new RK78Integrator();
        integrator.AddForce(new GravitationalAcceleration(earth));
        integrator.AddForce(new ThirdBodyPerturbation(other, earth));
        Assert.Equal("integrator", Assert.Throws<ArgumentException>(() => new CentralBodyPropagator(OneHour, spacecraft, integrator)).ParamName);

        var scenario = new Scenario("SC955", new IO.Astrodynamics.Mission.Mission("SC955"), OneHour);
        scenario.AddSpacecraft(spacecraft);
        scenario.AddCelestialItem(other);
        Assert.Equal("options", Assert.Throws<ArgumentException>(() => scenario.Simulate(Options("RK78"))).ParamName);
        Assert.False(scenario.IsSimulated);

        var template = NewSpacecraft(new StateVector(Leo(earth).Position, Leo(earth).Velocity, earth, Start, Frame.ICRF,
            IO.Astrodynamics.Math.Matrix.Diagonal(100.0, 100.0, 100.0, 1e-2, 1e-2, 1e-2)));
        Assert.Equal("config", Assert.Throws<ArgumentException>(() => MonteCarloPropagator.Propagate(new MonteCarloConfiguration
        {
            RunCount = 2, Seed = 955, TemplateSpacecraft = template, Window = OneHour, StatisticsStep = TimeSpan.FromSeconds(60.0),
            Propagation = options
        })).ParamName);
    }

    /// <summary>
    /// The lock order (C8): an ephemeris read in the frame of a propagated spacecraft with light time reads the spacecraft,
    /// the centre of its frame, whose solution takes the lock of its propagator; the rotation runs after the SPICE lock, so
    /// it never waits on that lock while another thread evaluates the solution with forces that read SPICE (the steps past
    /// the caches of the margin, C7). Before #955 the rotation ran under the SPICE lock.
    /// </summary>
    [Fact]
    public void AReadInTheSpacecraftFrame_ConcurrentWithAnEvaluation_DoesNotDeadlock()
    {
        var earth = Earth();
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frame.ICRF, Start);
        var spacecraft = NewSpacecraft(Leo(earth));
        var solution = spacecraft.Propagate(OneHour, Options("RK78") with { ThirdBodies = [moon] });
        // Two dedicated threads, the 3 s counted once both run, each loop at least once (a busy thread pool started them
        // after 3 s)
        using var stop = new CancellationTokenSource();
        using var started = new CountdownEvent(2);
        var reads = Task.Factory.StartNew(() =>
        {
            int count = 0;
            started.Signal();
            do
            {
                _ = SpiceApi.Instance.ReadEphemeris(Start.AddSeconds(100.0 + count % 3000), 399, 301, spacecraft.Frame, Aberration.LT);
                count++;
            } while (!stop.IsCancellationRequested);

            return count;
        }, TaskCreationOptions.LongRunning);
        var evaluations = Task.Factory.StartNew(() =>
        {
            int count = 0;
            started.Signal();
            do
            {
                // Past the end of the window, outside the caches: the forces read the Moon through SPICE
                _ = solution.StateWithin(OneHour.EndDate.AddSeconds(0.5 + 1e-3 * (count % 100)), 1.0);
                count++;
            } while (!stop.IsCancellationRequested);

            return count;
        }, TaskCreationOptions.LongRunning);
        Assert.True(started.Wait(TimeSpan.FromSeconds(120.0)), "the threads did not start");
        stop.CancelAfter(TimeSpan.FromSeconds(3.0));

        Assert.True(Task.WaitAll([reads, evaluations], TimeSpan.FromSeconds(120.0)), "deadlock");
        _output.WriteLine($"MEASURE #955 C8: {reads.Result} reads in the spacecraft frame, {evaluations.Result} evaluations");
        Assert.True(reads.Result > 0 && evaluations.Result > 0);
    }
}
