using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Tests.Propagators;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Maneuvers;

/// <summary>
/// The phasing toward a target orbit: N periods of the phasing orbit are the time the target takes on its own orbit to come
/// back to the direction of the burn, whatever its size, shape and inclination, the equatorial ones included. Before 13.1.1
/// the time was that of the spacecraft's orbit and the speed before the burn that of the target's, which holds only for a target
/// on the orbit of the spacecraft.
/// </summary>
/// <remarks>The reference is <see cref="KeplerClosedForm"/>, Kepler's equation written in the tests.</remarks>
public class PhasingRendezvousTests
{
    private const double Deg = Astrodynamics.Constants.Deg2Rad;

    // Twice the worst of the runs of this class. The time holds the 100 ns tick of Period(), 1.5e-12 of these periods, which
    // ten turns and the perigee of a target of e = 0.5 make 2.9e-10 of the radius; the propagation at 1e-12 comes back
    // within 1.1e-11 of the radius, and its target is off by the same tick
    private const double AcrossRelative = 5.8e-10;
    private const double TimeRelative = 3.2e-12;
    private const double BackRelative = 2.2e-11;
    private const double TargetRadians = 8.7e-11;

    private readonly ITestOutputHelper _output;

    public PhasingRendezvousTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static TimeSystem.Time Start => new(new DateTime(2025, 3, 1), TimeScale.TDB);

    private static KeplerClosedForm Conic(StateVector state) => new(state.Observer.GM, state.Position, state.Velocity, 0.0);

    // The time from the burn to the rendezvous, from the passages of the target through the direction of the burn: the N-th
    // for a target ahead, the one after it for a target behind, which passes there first after its way to the burn
    private static double Rendezvous(KeplerClosedForm target, double ahead, uint revolutions)
    {
        double first = target.TimeOfTrue(0.0, 0.0);
        return ahead > 0.0 ? first + (revolutions - 1) * target.T : first + revolutions * target.T;
    }

    /// <summary>
    /// The burn at the perigee of the spacecraft: N periods of the orbit after it end when the target, at its other size and
    /// eccentricity, passes the direction of the burn, its perigee here, and at the passage documented.
    /// </summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(51.6)]
    [InlineData(98.0)]
    [InlineData(180.0)]
    public void TheTarget_IsAtTheDirectionOfTheBurn(double inclination)
    {
        var earth = TestHelpers.EarthAtJ2000;
        double worst = 0.0, worstTime = 0.0;
        foreach (double e in new[] { 0.0, 1e-3, 0.1, 0.5 })
        foreach (double targetE in new[] { 1e-4, 0.05, 0.5 })
        foreach (double size in new[] { 1.0, 1.001, 0.97, 1.3 })
        foreach (double anomaly in new[] { 1e-9, 5.0, 60.0, 175.0, 185.0, 300.0, 355.0 })
        foreach (uint revolutions in new[] { 3u, 10u })
        {
            var state = new KeplerianElements(2.0e7, e, inclination * Deg, 1.0, 0.4, 0.0, earth, Start, Frames.Frame.ICRF).ToStateVector();
            var targetOrbit = new KeplerianElements(2.0e7 * size, targetE, inclination * Deg, 1.0, 0.4, anomaly * Deg, earth, Start, Frames.Frame.ICRF);
            var target = Conic(targetOrbit.ToStateVector());
            double ahead = System.Math.IEEERemainder(anomaly * Deg, 2.0 * System.Math.PI);
            var maneuver = new PhasingManeuver(targetOrbit, revolutions);

            var after = new KeplerClosedForm(earth.GM, state.Position, state.Velocity + maneuver.ComputeDeltaV(state), 0.0);
            double time = revolutions * after.T;

            // An angle at the perigee of the target, not a fraction of its anomaly: a nanoradian ahead is ahead
            double expected = Rendezvous(target, ahead, revolutions);
            worstTime = System.Math.Max(worstTime, System.Math.Abs(time / expected - 1.0));
            var arrival = target.StateAt(time).Position;
            var u = state.Position.Normalize();
            worst = System.Math.Max(worst, (arrival - u * arrival.Dot(u)).Magnitude() / arrival.Magnitude());
            Assert.True(arrival.Dot(u) > 0.0, "the target is at the opposite of the burn");
            Assert.InRange(state.Position.Dot(state.Velocity + maneuver.ComputeDeltaV(state)) / (state.Position.Magnitude() * state.Velocity.Magnitude()), -1e-15, 1e-15);
        }

        _output.WriteLine($"MEASURE phasing i = {inclination}: across the direction of the burn {worst:E2} of the radius, time {worstTime:E2} relative");
        Assert.True(worst <= AcrossRelative, $"across {worst:E3}");
        Assert.True(worstTime <= TimeRelative, $"time {worstTime:E3}");
    }

    /// <summary>A target a rounding ahead of the burn or behind it is met after N turns: no jump of a turn between them.</summary>
    [Fact]
    public void ATargetAtTheBurn_IsMetAfterItsNTurns()
    {
        var earth = TestHelpers.EarthAtJ2000;
        var state = new KeplerianElements(2.0e7, 0.1, 0.9, 1.0, 0.4, 0.0, earth, Start, Frames.Frame.ICRF).ToStateVector();
        foreach (double anomaly in new[] { -1e-12, 0.0, 1e-12 })
        {
            var target = new KeplerianElements(2.0e7, 0.1, 0.9, 1.0, 0.4, anomaly, earth, Start, Frames.Frame.ICRF);

            Assert.InRange(new PhasingManeuver(target, 3).ComputeDeltaV(state).Magnitude(), 0.0, 1e-8);
        }
    }

    /// <summary>
    /// In a propagation with RK7(8) about a point mass, the target given hours before the burn: at the end of the N revolutions
    /// the spacecraft is back at the point of the burn and the target in its direction.
    /// </summary>
    [Theory]
    [InlineData(0.01, 1.002, 40.0, 0.0)]
    [InlineData(0.01, 0.998, -40.0, 63.4)]
    [InlineData(0.3, 1.05, 100.0, 98.0)]
    [InlineData(0.01, 1.002, 40.0, 180.0)]
    public void APropagation_MeetsTheTarget(double e, double size, double anomaly, double inclination)
    {
        var earth = TestHelpers.EarthAtJ2000;
        const double a = 2.0e7;
        const uint revolutions = 4;
        var targetOrbit = new KeplerianElements(a * size, 0.05, inclination * Deg, 1.0, 1.4, anomaly * Deg, earth, Start, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1070, "Phasing", 500.0, new KeplerianElements(a, e, inclination * Deg, 1.0, 0.4, 1.0, earth, Start, Frames.Frame.ICRF));
        var tank = spacecraft.AddFuelTank(new FuelTank("ft", 1e5, 1e5));
        spacecraft.AddEngine(new Engine("eng", 3200.0, 500.0, tank));
        spacecraft.SetManeuvers(new PhasingManeuver(targetOrbit, revolutions));

        var solution = spacecraft.Propagate(new Window(Start, TimeSpan.FromDays(2.0)),
            new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 } });

        var burn = Assert.Single(solution.Maneuvers);
        var after = solution.GetStateVector(burn.Epoch);
        double period = new KeplerClosedForm(earth.GM, after.Position, after.Velocity, 0.0).T;
        double elapsed = PropagationTimeArgument.Tt.SecondsBetween(Start, burn.Epoch) + revolutions * period;
        var target = Conic(targetOrbit.ToStateVector()).StateAt(elapsed).Position;
        var spacecraftThen = solution.InterpolateAtElapsed(elapsed).position;
        double back = (spacecraftThen - after.Position).Magnitude() / after.Position.Magnitude();
        double angle = target.Cross(after.Position).Magnitude() / (target.Magnitude() * after.Position.Magnitude());
        _output.WriteLine($"MEASURE phasing propagated e = {e} i = {inclination}: ΔV {burn.DeltaV.Magnitude():F3} m/s, back {back:E2}, target {angle:E2} rad");
        Assert.True(target.Dot(after.Position) > 0.0);
        Assert.True(back <= BackRelative, $"back {back:E3}");
        Assert.True(angle <= TargetRadians, $"target {angle:E3} rad");
    }

    /// <summary>A target on an open orbit never comes back to the direction of the burn.</summary>
    [Fact]
    public void AnOpenTarget_Throws()
    {
        var earth = TestHelpers.EarthAtJ2000;
        var state = new KeplerianElements(2.0e7, 0.1, 0.9, 1.0, 0.4, 0.0, earth, Start, Frames.Frame.ICRF).ToStateVector();
        var target = new KeplerianElements(-2.0e7, 1.5, 0.9, 1.0, 0.4, 0.1, earth, Start, Frames.Frame.ICRF);

        var error = Assert.Throws<InvalidOperationException>(() => new PhasingManeuver(target, 3).ComputeDeltaV(state));

        Assert.Contains("closed", error.Message);
    }

    /// <summary>
    /// A parabola, whose eccentricity read from the state rounds to either side of 1, and an ellipse whose period no
    /// <see cref="TimeSpan"/> holds are refused alike.
    /// </summary>
    [Theory]
    [InlineData(1.0, 0.1)]
    [InlineData(1.0, 1.0)]
    [InlineData(1.0, 2.0)]
    [InlineData(1.0 - 1e-9, 0.1)]
    [InlineData(1.0 + 1e-9, 0.1)]
    public void AParabolicTarget_Throws(double eccentricity, double meanAnomaly)
    {
        var earth = TestHelpers.EarthAtJ2000;
        var state = new KeplerianElements(2.0e7, 0.1, 0.9, 1.0, 0.4, 0.0, earth, Start, Frames.Frame.ICRF).ToStateVector();
        var target = KeplerianElements.Parabolic(1.8e7, 0.9, 1.0, 0.4, meanAnomaly, earth, Start, Frames.Frame.ICRF, eccentricity);

        var error = Assert.Throws<InvalidOperationException>(() => new PhasingManeuver(target, 3).ComputeDeltaV(state));

        Assert.Contains("closed", error.Message);
    }
}
