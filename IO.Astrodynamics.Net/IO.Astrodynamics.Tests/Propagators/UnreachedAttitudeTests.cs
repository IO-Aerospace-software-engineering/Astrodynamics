// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Threading;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Events;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using static IO.Astrodynamics.Tests.Propagators.RunIntegrityFixtures;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// An attitude counts as executed once the integration has reached its activation (#794, decision 44 of #668, step 3 of
/// #850, decided by S. Guillet, 2026-11-30): a run that ends without a solution after its re-arm, stopped by its token or
/// thrown (O2 (a), which extends decision 44 and C2 of lot L4 to thrown runs), withdraws every attitude it scheduled
/// whose activation lies past the epoch it reached: out of <see cref="Spacecraft.ExecutedManeuvers"/>, back in standby,
/// without the windows of the run, the gate it raised on the next maneuver lowered again. An attitude reached before the
/// end stays executed. The reached epoch, in seconds of the time argument, is the end of the last step the integrator of
/// the library accepted, the event being handled, the base of the segment for an integrator outside the library, and the
/// end of the propagation once the segment loop has ended; an activation within <see cref="PropagationSolution.EpochTick"/>
/// past it counts, the slack of the end of the chain.
/// </summary>
/// <remarks>
/// On main f7e789e both integrators listed a <c>NadirAttitude</c> at +3600 s after a stop near +300 s, with its windows
/// set and the gate of the apogee raise after it raised to the end of its hold; and after the impulse, two attitudes
/// past a stop at +7200 s.
/// </remarks>
public class UnreachedAttitudeTests
{
    public UnreachedAttitudeTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static NadirAttitude Nadir(CelestialBody earth, double minimumSeconds) =>
        new(Epoch.AddSeconds(minimumSeconds), TimeSpan.FromSeconds(60.0), earth);

    // An attitude withdrawn: in standby, not listed, without windows
    private static void AssertWithdrawn(Spacecraft spacecraft, Attitude attitude)
    {
        Assert.DoesNotContain(attitude, spacecraft.ExecutedManeuvers);
        Assert.Same(attitude, spacecraft.StandbyManeuver);
        Assert.Null(attitude.ThrustWindow);
        Assert.Null(attitude.ManeuverWindow);
    }

    // A maneuver whose gate no maneuver of the run raised: its minimum epoch the one it was given
    private static void AssertGateNotRaised(Maneuver.Maneuver maneuver)
    {
        Assert.Null(maneuver.PropagationGate);
        Assert.True(maneuver.MinEpoch.EqualsExact(maneuver.GivenMinEpoch));
    }

    private static void AssertExecuted(Attitude attitude, double activationSeconds, Maneuver.Maneuver next)
    {
        Assert.True(attitude.ThrustWindow!.Value.StartDate.EqualsExact(Epoch.AddSeconds(activationSeconds)));
        Assert.True(attitude.ManeuverWindow!.Value.EndDate.EqualsExact(Epoch.AddSeconds(activationSeconds + 60.0)));
        if (next != null)
        {
            Assert.True(next.PropagationGate!.Value.EqualsExact(attitude.ManeuverWindow.Value.EndDate));
        }
    }

    #region A stop by the token

    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void ALeadingAttitudePastTheStop_IsWithdrawn(string kind)
    {
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth);
        var nadir = Nadir(earth, 3600.0);
        var apogee = ApogeeRaise(earth, engine);
        spacecraft.SetManeuvers(nadir, apogee);
        using var source = new CancellationTokenSource();

        Assert.Throws<OperationCanceledException>(() => spacecraft.Propagate(Hours(2.0),
            RunOptions(kind, StoppingAtmosphere(source, Epoch.AddSeconds(300.0))), source.Token));

        AssertLeftAsAStoppedRun(spacecraft);
        Assert.Empty(spacecraft.ExecutedManeuvers);
        AssertWithdrawn(spacecraft, nadir);
        AssertGateNotRaised(apogee);
        Assert.Equal(1000.0, Fuel(spacecraft));
    }

    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void ALeadingAttitudeReachedBeforeTheStop_StaysExecuted(string kind)
    {
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth);
        var nadir = Nadir(earth, 120.0);
        var apogee = ApogeeRaise(earth, engine);
        spacecraft.SetManeuvers(nadir, apogee);
        using var source = new CancellationTokenSource();

        Assert.Throws<OperationCanceledException>(() => spacecraft.Propagate(Hours(2.0),
            RunOptions(kind, StoppingAtmosphere(source, Epoch.AddSeconds(1500.0))), source.Token));

        AssertLeftAsAStoppedRun(spacecraft);
        Assert.Same(nadir, Assert.Single(spacecraft.ExecutedManeuvers));
        Assert.Same(apogee, spacecraft.StandbyManeuver);
        AssertExecuted(nadir, 120.0, apogee);
    }

    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void AttitudesChainedAfterAnImpulse_PastTheStop_AreWithdrawn(string kind)
    {
        // The impulse fires near +6140 s, the stop at +7200 s
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth);
        var apogee = ApogeeRaise(earth, engine);
        var nadir = Nadir(earth, 9000.0);
        var prograde = new ProgradeAttitude(Epoch.AddSeconds(9500.0), TimeSpan.FromSeconds(60.0), earth);
        spacecraft.SetManeuvers(apogee, nadir, prograde);
        using var source = new CancellationTokenSource();

        Assert.Throws<OperationCanceledException>(() => spacecraft.Propagate(Hours(3.0),
            RunOptions(kind, StoppingAtmosphere(source, Epoch.AddSeconds(7200.0))), source.Token));

        AssertLeftAsAStoppedRun(spacecraft);
        Assert.Same(apogee, Assert.Single(spacecraft.ExecutedManeuvers));
        Assert.NotNull(apogee.ManeuverWindow);
        Assert.True(Fuel(spacecraft) < 1000.0);
        AssertWithdrawn(spacecraft, nadir);
        AssertGateNotRaised(prograde);
        Assert.Null(prograde.ThrustWindow);

        // The gate the impulse raised on the attitude after it stays: the impulse was executed
        Assert.True(nadir.PropagationGate!.Value.EqualsExact(apogee.ManeuverWindow!.Value.EndDate));
    }

    /// <summary>
    /// The stop at +9050 s, after the first attitude's activation and 1450 s before the second's: the end of the step that
    /// RK7(8) accepts last lies between them (an attitude inside that step counts as reached), as long as its steps after
    /// the apogee raise stay below 1450 s (at the first draft, a stop at +9300 s and a second attitude at +9500 s, the step
    /// accepted last spanned the second activation, which the rule counts as reached).
    /// </summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void OfTwoChainedAttitudes_TheOneReachedStays_TheOtherIsWithdrawn(string kind)
    {
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth);
        var apogee = ApogeeRaise(earth, engine);
        var nadir = Nadir(earth, 9000.0);
        var prograde = new ProgradeAttitude(Epoch.AddSeconds(10500.0), TimeSpan.FromSeconds(60.0), earth);
        spacecraft.SetManeuvers(apogee, nadir, prograde);
        using var source = new CancellationTokenSource();

        Assert.Throws<OperationCanceledException>(() => spacecraft.Propagate(Hours(3.0),
            RunOptions(kind, StoppingAtmosphere(source, Epoch.AddSeconds(9050.0))), source.Token));

        Assert.Equal(new Maneuver.Maneuver[] { apogee, nadir }, spacecraft.ExecutedManeuvers);
        AssertExecuted(nadir, 9000.0, prograde);
        Assert.Same(prograde, spacecraft.StandbyManeuver);
        Assert.Null(prograde.ThrustWindow);
        Assert.Null(prograde.ManeuverWindow);
    }

    /// <summary>
    /// An integrator outside the library reads no token: the propagator stops it between its segments, so the run reached
    /// the base of the segment it did not start, the event of the impulse; the attitude chained after the impulse, which
    /// activates at the end of its maneuver window, is withdrawn.
    /// </summary>
    [Fact]
    public void AnIntegratorOutsideTheLibrary_StoppedBetweenItsSegments_ReachedTheEventOnly()
    {
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth);
        var apogee = ApogeeRaise(earth, engine);
        var nadir = new NadirAttitude(default, TimeSpan.FromSeconds(60.0), earth);
        spacecraft.SetManeuvers(apogee, nadir);
        using var source = new CancellationTokenSource();
        var integrator = new OuterIntegrator(earth, afterEvent: source.Cancel);
        var propagator = new CentralBodyPropagator(Hours(3.0), spacecraft, integrator, Output);

        Assert.Throws<OperationCanceledException>(() => propagator.Propagate(source.Token));

        Assert.Same(apogee, Assert.Single(spacecraft.ExecutedManeuvers));
        AssertWithdrawn(spacecraft, nadir);
    }

    /// <summary>
    /// SSB mode (the integration about the Sun, in TDB seconds, the maneuvers about the Earth): a leading attitude past the
    /// stop is withdrawn, and so are the attitudes chained after an impulse past it, the impulse kept.
    /// </summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void InSsbMode_TheAttitudesPastTheStopAreWithdrawn(string kind)
    {
        // A leading attitude at +3600 s, the stop near +300 s
        using (var source = new CancellationTokenSource())
        {
            var (spacecraft, engine, earth, options) = NewSsbSpacecraft(StoppingAtmosphere(source, Epoch.AddSeconds(300.0)));
            var nadir = Nadir(earth, 3600.0);
            var apogee = ApogeeRaise(earth, engine);
            spacecraft.SetManeuvers(nadir, apogee);

            Assert.Throws<OperationCanceledException>(() => spacecraft.Propagate(Hours(2.0), options(kind), source.Token));

            AssertLeftAsAStoppedRun(spacecraft);
            Assert.Empty(spacecraft.ExecutedManeuvers);
            AssertWithdrawn(spacecraft, nadir);
            AssertGateNotRaised(apogee);
        }

        // Attitudes chained after the impulse, the stop at +7200 s after it
        using (var source = new CancellationTokenSource())
        {
            var (spacecraft, engine, earth, options) = NewSsbSpacecraft(StoppingAtmosphere(source, Epoch.AddSeconds(7200.0)));
            var apogee = ApogeeRaise(earth, engine);
            var nadir = Nadir(earth, 9000.0);
            var prograde = new ProgradeAttitude(Epoch.AddSeconds(9500.0), TimeSpan.FromSeconds(60.0), earth);
            spacecraft.SetManeuvers(apogee, nadir, prograde);

            Assert.Throws<OperationCanceledException>(() => spacecraft.Propagate(Hours(3.0), options(kind), source.Token));

            Assert.Same(apogee, Assert.Single(spacecraft.ExecutedManeuvers));
            Assert.True(Fuel(spacecraft) < 1000.0);
            AssertWithdrawn(spacecraft, nadir);
            AssertGateNotRaised(prograde);
            Assert.True(nadir.PropagationGate!.Value.EqualsExact(apogee.ManeuverWindow!.Value.EndDate));
        }
    }

    #endregion

    #region A thrown run (O2: the same rule)

    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void ARunThrownInsideASegment_WithdrawsTheAttitudePastIt_AndLeavesTheSpacecraftAsAStop(string kind)
    {
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth);
        spacecraft.Propagate(Hours(2.0), RunOptions(kind));
        var nadir = Nadir(earth, 3600.0);
        var apogee = ApogeeRaise(earth, engine);
        spacecraft.SetManeuvers(nadir, apogee);

        Assert.Throws<ForcedFailure>(() => spacecraft.Propagate(Hours(2.0), RunOptions(kind, ThrowingAtmosphere(Epoch.AddSeconds(300.0)))));

        AssertLeftAsAStoppedRun(spacecraft);
        Assert.Empty(spacecraft.ExecutedManeuvers);
        AssertWithdrawn(spacecraft, nadir);
        AssertGateNotRaised(apogee);
    }

    /// <summary>
    /// An impulse that throws at its event (a tank too small): the run reached the event, so the attitude before the
    /// impulse, whose hold gates it, stays executed; the impulse changes nothing (#807).
    /// </summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void ARunThrownAtTheEvent_KeepsTheAttitudeBeforeIt(string kind)
    {
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth, fuel: 1.0);
        var nadir = Nadir(earth, 120.0);
        var apogee = ApogeeRaise(earth, engine);
        spacecraft.SetManeuvers(nadir, apogee);

        Assert.Throws<InsufficientFuelException>(() => spacecraft.Propagate(Hours(3.0), RunOptions(kind)));

        AssertLeftAsAStoppedRun(spacecraft);
        Assert.Same(nadir, Assert.Single(spacecraft.ExecutedManeuvers));
        Assert.Same(apogee, spacecraft.StandbyManeuver);
        AssertExecuted(nadir, 120.0, apogee);
        Assert.Equal(1.0, Fuel(spacecraft));
    }

    /// <summary>
    /// An integrator outside the library that throws as its first segment starts: the run reached the start of the window,
    /// so a leading attitude activated there, at 0 s, stays executed (an activation at the reached epoch counts), and the
    /// next one is withdrawn.
    /// </summary>
    [Fact]
    public void AnAttitudeActivatedAtTheReachedEpoch_StaysExecuted()
    {
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth);
        var first = new NadirAttitude(default, TimeSpan.FromSeconds(60.0), earth);
        var second = Nadir(earth, 600.0);
        var apogee = ApogeeRaise(earth, engine);
        spacecraft.SetManeuvers(first, second, apogee);
        var integrator = new OuterIntegrator(earth, beforeFirstSegment: () => throw new ForcedFailure());
        var propagator = new CentralBodyPropagator(Hours(3.0), spacecraft, integrator, Output);

        Assert.Throws<ForcedFailure>(() => propagator.Propagate());

        Assert.Same(first, Assert.Single(spacecraft.ExecutedManeuvers));
        AssertExecuted(first, 0.0, second);
        AssertWithdrawn(spacecraft, second);
        AssertGateNotRaised(apogee);
    }

    /// <summary>
    /// A run that throws after its segment loop (here in the RK7(8) evaluation of its outputs, which reads the forces from
    /// the start of the window again) reached the end of the propagation: every attitude it scheduled stays executed, one
    /// activated at the window end included, within the slack of the chain's end.
    /// </summary>
    [Fact]
    public void ARunThrownAfterItsSegmentLoop_KeepsEveryAttitude_OneAtTheWindowEndIncluded()
    {
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth);
        var apogee = ApogeeRaise(earth, engine);
        var window = Hours(3.0);
        var last = new NadirAttitude(window.EndDate, TimeSpan.FromSeconds(60.0), earth);
        spacecraft.SetManeuvers(apogee, last);

        Assert.Throws<ForcedFailure>(() => spacecraft.Propagate(window, RunOptions("RK", new BackwardsThrowingAtmosphere())));

        AssertLeftAsAStoppedRun(spacecraft);
        Assert.Equal(new Maneuver.Maneuver[] { apogee, last }, spacecraft.ExecutedManeuvers);
        Assert.Null(spacecraft.StandbyManeuver);
        Assert.True(last.ThrustWindow!.Value.StartDate.EqualsExact(window.EndDate));
    }

    // The U.S. Standard Atmosphere 1976, which throws once the epochs it is read at go back by more than 10 min: the
    // evaluation of the outputs of an RK7(8) solution, after the segment loop
    private sealed class BackwardsThrowingAtmosphere : IAtmosphericModel
    {
        private readonly EarthStandardAtmosphere _standard = new();
        private TimeSystem.Time? _latest;

        private void Read(IAtmosphericContext context)
        {
            if (context.Epoch is not { } epoch) return;
            if (_latest is { } latest && (latest - epoch).TotalMinutes > 10.0)
            {
                throw new ForcedFailure();
            }

            if (_latest is null || epoch > _latest.Value) _latest = epoch;
        }

        public IO.Astrodynamics.Atmosphere.Atmosphere GetAtmosphere(IAtmosphericContext context)
        {
            Read(context);
            return _standard.GetAtmosphere(context);
        }

        public double GetTemperature(IAtmosphericContext context) => _standard.GetTemperature(context);

        public double GetPressure(IAtmosphericContext context) => _standard.GetPressure(context);

        public double GetDensity(IAtmosphericContext context)
        {
            Read(context);
            return _standard.GetDensity(context);
        }
    }

    #endregion

    /// <summary>
    /// An integrator outside the library, over a Velocity-Verlet at 10 s of the central gravity, which reads no token: it
    /// runs <paramref name="beforeFirstSegment"/> as its first segment starts, and <paramref name="afterEvent"/> once a
    /// segment returns an event.
    /// </summary>
    private sealed class OuterIntegrator(CelestialItem earth, Action beforeFirstSegment = null, Action afterEvent = null)
        : IIntegrator
    {
        private readonly VVIntegrator _inner = NewInner(earth);
        private bool _started;

        private static VVIntegrator NewInner(CelestialItem earth)
        {
            var inner = new VVIntegrator(TimeSpan.FromSeconds(10.0));
            inner.AddForce(new GravitationalAcceleration(earth));
            return inner;
        }

        public void Initialize(StateVector initialState) => _inner.Initialize(initialState);

        public IntegrationResult IntegrateSegment(Vector3 startPosition, Vector3 startVelocity, TimeSystem.Time baseEpoch,
            double durationSeconds, IReadOnlyList<IEventDetector> eventDetectors = null)
        {
            if (!_started)
            {
                _started = true;
                beforeFirstSegment?.Invoke();
            }

            var result = _inner.IntegrateSegment(startPosition, startVelocity, baseEpoch, durationSeconds, eventDetectors);
            if (result.Event.HasValue)
            {
                afterEvent?.Invoke();
            }

            return result;
        }
    }
}
