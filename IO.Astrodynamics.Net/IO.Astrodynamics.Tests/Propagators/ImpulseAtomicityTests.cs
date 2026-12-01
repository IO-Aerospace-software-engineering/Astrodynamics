// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using Xunit;
using Xunit.Abstractions;
using static IO.Astrodynamics.Tests.Propagators.RunIntegrityFixtures;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// An impulse is executed all or nothing (#807, step 3 of #850, decided by S. Guillet, 2026-11-30): its execution computes
/// every value that can throw (the ΔV and the run values of its maneuver, the fuel against its tank, the burn duration
/// and its windows, the ΔV in ICRF) before it writes anything, then burns, records and chains in a block that throws
/// nothing. An execution that throws leaves the tank, the maneuver (its ΔV and frame, fuel, windows, hold), the
/// executed maneuvers and the gate of the next maneuver as they were.
/// </summary>
/// <remarks>
/// On main f7e789e, an engine of 1e-12 kg/s threw <see cref="OverflowException"/> with 92.64 kg burnt, <c>DeltaV</c> and
/// <c>FuelBurned</c> set and no windows; a tank of 1 kg threw <see cref="InsufficientFuelException"/> with <c>DeltaV</c> and
/// its frame set; a <see cref="PhasingManeuver"/> wrote its hold before its burn.
/// </remarks>
public class ImpulseAtomicityTests
{
    private readonly ITestOutputHelper _output;

    public ImpulseAtomicityTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    private static void AssertUntouched(Spacecraft spacecraft, ImpulseManeuver impulse, Maneuver.Maneuver next, double fuel)
    {
        Assert.Equal(fuel, Fuel(spacecraft));
        Assert.Equal(Vector3.Zero, impulse.DeltaV);
        Assert.Null(impulse.DeltaVFrame);
        Assert.Equal(0.0, impulse.FuelBurned);
        Assert.Null(impulse.ThrustWindow);
        Assert.Null(impulse.ManeuverWindow);
        Assert.Empty(spacecraft.ExecutedManeuvers);
        Assert.Same(impulse, spacecraft.StandbyManeuver);
        if (next != null)
        {
            Assert.Null(next.PropagationGate);
        }

        AssertLeftAsAStoppedRun(spacecraft);
    }

    /// <summary>
    /// A burn longer than a <see cref="TimeSpan"/> holds: <see cref="OverflowException"/>, its type kept (O5), its message
    /// naming the maneuver, the engine, its fuel flow and the duration, the exception of the span as inner exception.
    /// </summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void ABurnLongerThanATimeSpan_ChangesNothing(string kind)
    {
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth, fuelFlow: 1e-12);
        var apogee = ApogeeRaise(earth, engine);
        var nadir = new NadirAttitude(default, TimeSpan.FromSeconds(60.0), earth);
        spacecraft.SetManeuvers(apogee, nadir);

        var exception = Assert.Throws<OverflowException>(() => spacecraft.Propagate(Hours(3.0), RunOptions(kind)));

        _output.WriteLine(exception.Message);
        Assert.IsType<OverflowException>(exception.InnerException);
        Assert.Contains(nameof(ApogeeHeightManeuver), exception.Message);
        Assert.Contains(engine.Name, exception.Message);
        Assert.Contains("1E-12 kg/s", exception.Message);
        AssertUntouched(spacecraft, apogee, nadir, 1000.0);
    }

    /// <summary>
    /// A burn that a <see cref="TimeSpan"/> holds but whose windows leave the calendar (thousands of years before the event,
    /// at 2e-10 kg/s): the <see cref="ArgumentOutOfRangeException"/> of the time arithmetic, its type kept, with the same
    /// message (O5).
    /// </summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void ABurnWhoseWindowsLeaveTheCalendar_ChangesNothing(string kind)
    {
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth, fuelFlow: 2e-10);
        var apogee = ApogeeRaise(earth, engine);
        spacecraft.SetManeuvers(apogee);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => spacecraft.Propagate(Hours(3.0), RunOptions(kind)));

        _output.WriteLine(exception.Message);
        Assert.IsType<ArgumentOutOfRangeException>(exception.InnerException);
        Assert.Contains(nameof(ApogeeHeightManeuver), exception.Message);
        Assert.Contains(engine.Name, exception.Message);
        Assert.Contains("2E-10 kg/s", exception.Message);
        AssertUntouched(spacecraft, apogee, null, 1000.0);
    }

    /// <summary>A tank too small: the exception of the tank's burn, before anything changes (#807's probe: the ΔV and its
    /// frame were set).</summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void ATankTooSmall_ChangesNothing(string kind)
    {
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth, fuel: 1.0);
        var apogee = ApogeeRaise(earth, engine);
        spacecraft.SetManeuvers(apogee);

        var exception = Assert.Throws<InsufficientFuelException>(() => spacecraft.Propagate(Hours(3.0), RunOptions(kind)));

        Assert.Equal(1.0, exception.AvailableMass);
        Assert.Equal($"The tank {engine.FuelTank.Name} holds 1 kg of fuel, the burn needs {exception.RequiredMass} kg.", exception.Message);
        AssertUntouched(spacecraft, apogee, null, 1.0);
    }

    /// <summary>
    /// SSB mode (the integration about the Sun, the impulse about the Earth): a burn longer than a <see cref="TimeSpan"/>
    /// and a tank too small change nothing either.
    /// </summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void InSsbMode_AnExecutionThatThrows_ChangesNothing(string kind)
    {
        var (slow, slowEngine, slowEarth, slowOptions) = NewSsbSpacecraft(null, fuelFlow: 1e-12);
        var slowBurn = ApogeeRaise(slowEarth, slowEngine);
        var nadir = new NadirAttitude(default, TimeSpan.FromSeconds(60.0), slowEarth);
        slow.SetManeuvers(slowBurn, nadir);
        var overflow = Assert.Throws<OverflowException>(() => slow.Propagate(Hours(3.0), slowOptions(kind)));
        Assert.IsType<OverflowException>(overflow.InnerException);
        AssertUntouched(slow, slowBurn, nadir, 1000.0);

        var (small, smallEngine, smallEarth, smallOptions) = NewSsbSpacecraft(null, fuel: 1.0);
        var apogee = ApogeeRaise(smallEarth, smallEngine);
        small.SetManeuvers(apogee);
        Assert.Throws<InsufficientFuelException>(() => small.Propagate(Hours(3.0), smallOptions(kind)));
        AssertUntouched(small, apogee, null, 1.0);
    }

    /// <summary>A <see cref="PhasingManeuver"/> whose burn throws keeps the hold of before the run, 0: its hold is a value
    /// of its execution, written with the rest.</summary>
    [Theory]
    [InlineData("RK")]
    [InlineData("VV")]
    public void APhasingBurnThatThrows_KeepsItsHold(string kind)
    {
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth, fuel: 0.001);
        var phasing = new PhasingManeuver(1.0, 2, engine, Epoch.AddSeconds(600.0), earth);
        spacecraft.SetManeuvers(phasing);

        Assert.Throws<InsufficientFuelException>(() => spacecraft.Propagate(Hours(3.0), RunOptions(kind)));

        Assert.Equal(TimeSpan.Zero, phasing.HoldDuration);
        AssertUntouched(spacecraft, phasing, null, 0.001);
    }
}
