using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Maneuvers;

/// <summary>
/// The four maneuvers that burn at an apsis, r·v = 0, take the radius of the state (#1054): on a nearly circular orbit
/// perturbed by J2 the osculating apsides move faster than the spacecraft, and r·v crosses zero in the direction of the
/// perigee at the osculating apogee, or the other way round. Before 13.1.0 the radius of the burn was that of the expected
/// apsis: up to 93 km off on the apogee (<see cref="ApogeeHeightManeuver"/>) and 42 km on the perigee
/// (<see cref="PerigeeHeightManeuver"/>) over 768 low Earth orbits, 209 km on the perigee over 311
/// (<see cref="CombinedManeuver"/>) and 105 km along the track at the rendezvous over 24 (<see cref="PhasingManeuver"/>).
/// </summary>
/// <remarks>The references are two-body closed forms written here from the position and velocity at the burn, never a value of
/// the library: the apsis opposite to the burn is 2a − r, a by vis-viva.</remarks>
public class ApsisBurnRadiusTests
{
    private const string Field = "Data/SolarSystem/EGM2008_to70_TideFree";
    private const double Deg = Astrodynamics.Constants.Deg2Rad;
    private const double EarthRadius = 6928137.0;
    private const double MoonRadius = 1937400.0;
    private const double TwoPi = 2.0 * System.Math.PI;

    // The apsis opposite to the burn against its target, relative: twice the worst of the runs of this class, 8.31e-16 on Linux
    // and on Windows (CI run 51396562534)
    private const double ApsisRelative = 1.7e-15;

    // The period of the phasing orbit against its closed form, relative: the library reads
    // the period of the orbit from a TimeSpan, 1e-7 s. Twice the worst, 2.86e-11 on Linux and on Windows (CI run 51396562534)
    private const double PhasingPeriodRelative = 5.8e-11;

    private readonly ITestOutputHelper _output;

    public ApsisBurnRadiusTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static TimeSystem.Time Start => new(new DateTime(2024, 12, 1), TimeScale.UTC);

    // The Earth, or the Moon carrying the coefficients of the Earth's field: a flattened body whose propagation counts TDB
    private static CelestialBody Center(string name) => name == "Earth"
        ? new CelestialBody(399, Frames.Frame.ICRF, Start, new GeopotentialModelParameters(Field, 10))
        : new CelestialBody(301, Frames.Frame.ICRF, Start, new GeopotentialModelParameters(Field, 10, TestHelpers.MoonAtJ2000.GM, 1737400.0));

    private static Spacecraft NewSpacecraft(KeplerianElements orbit)
    {
        var spacecraft = new Spacecraft(-1054, "Apsis1054", 500.0, orbit);
        var tank = spacecraft.AddFuelTank(new FuelTank("ft", 4000.0, 4000.0));
        spacecraft.AddEngine(new Engine("eng", 320.0, 50.0, tank));
        return spacecraft;
    }

    private static PropagationOptions Options(string integrator) => new()
    {
        Integrator = integrator == "RK78" ? RK78IntegratorOptions.Default : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(5.0) }
    };

    // The apsis opposite to a burn at an apsis: 2a − r, a from vis-viva
    private static double OppositeApsis(double mu, in Vector3 position, in Vector3 velocity)
    {
        double r = position.Magnitude();
        return 2.0 / (2.0 / r - velocity.Dot(velocity) / mu) - r;
    }

    // Whether the state is at the perigee of its orbit: r < a
    private static bool AtPerigee(double mu, in Vector3 position, in Vector3 velocity) =>
        position.Magnitude() < OppositeApsis(mu, position, velocity);

    private static Vector3 VelocityBefore(ExecutedManeuver burn, StateVector after) => after.Velocity - burn.DeltaV;

    private static ImpulseManeuver Maneuver(string kind, double radius, double inclination) => kind switch
    {
        "apogee" => new ApogeeHeightManeuver(radius),
        "perigee" => new PerigeeHeightManeuver(radius),
        _ => new CombinedManeuver(radius, inclination)
    };

    /// <summary>
    /// The apsis opposite to the burn is at the target radius, whichever osculating apsis the burn is at, above the burn or
    /// below it. <paramref name="expectedApsis"/> says whether the run burns at the apsis the maneuver waits for: false for the
    /// runs that missed their target before 13.1.0.
    /// </summary>
    [Theory]
    [InlineData("apogee", "Earth", "RK78", 1e-4, 51.6, 10.0, 0.5, 200e3, false)]
    [InlineData("apogee", "Earth", "VV", 1e-4, 51.6, 10.0, 0.5, 200e3, false)]
    [InlineData("apogee", "Earth", "RK78", 1e-3, 98.0, 200.0, 0.5, 200e3, false)]
    [InlineData("apogee", "Earth", "VV", 1e-3, 98.0, 200.0, 0.5, 200e3, false)]
    [InlineData("apogee", "Earth", "RK78", 1e-3, 51.6, 10.0, 0.5, 200e3, true)]
    [InlineData("apogee", "Earth", "RK78", 5e-3, 98.0, 90.0, 0.5, 200e3, true)]
    [InlineData("apogee", "Moon", "RK78", 1e-3, 98.0, 200.0, 0.5, 100e3, false)]
    [InlineData("apogee", "Moon", "VV", 1e-3, 98.0, 200.0, 0.5, 100e3, false)]
    [InlineData("perigee", "Earth", "RK78", 1e-4, 51.6, 90.0, 0.5, -200e3, false)]
    [InlineData("perigee", "Earth", "VV", 1e-4, 51.6, 90.0, 0.5, -200e3, false)]
    [InlineData("perigee", "Earth", "RK78", 1e-3, 98.0, 200.0, 0.5, 100e3, false)]
    [InlineData("perigee", "Earth", "RK78", 5e-3, 98.0, 90.0, 0.5, -200e3, true)]
    [InlineData("combined", "Earth", "RK78", 1e-4, 98.0, 10.0, 0.1, -200e3, false)]
    [InlineData("combined", "Earth", "VV", 1e-4, 98.0, 10.0, 0.1, -200e3, false)]
    [InlineData("combined", "Earth", "RK78", 1e-3, 51.6, 10.0, 0.1, 200e3, false)]
    [InlineData("combined", "Earth", "RK78", 5e-3, 98.0, 200.0, 0.1, -200e3, true)]
    public void TheOppositeApsis_IsTheTarget(string kind, string center, string integrator, double e, double inclination,
        double meanAnomaly, double periapsisArgument, double offset, bool expectedApsis)
    {
        // Arrange
        var body = Center(center);
        double a = center == "Earth" ? EarthRadius : MoonRadius;
        var orbit = new KeplerianElements(a, e, inclination * Deg, 1.0, periapsisArgument, meanAnomaly * Deg, body, Start, Frames.Frame.ICRF);
        var spacecraft = NewSpacecraft(orbit);
        spacecraft.SetManeuvers(Maneuver(kind, a + offset, (inclination - 0.5) * Deg));

        // Act
        var solution = spacecraft.Propagate(new Window(Start, TimeSpan.FromHours(4.0)), Options(integrator));

        // Assert
        var burn = Assert.Single(solution.Maneuvers);
        var after = solution.GetStateVector(burn.Epoch);
        bool atPerigee = AtPerigee(body.GM, after.Position, VelocityBefore(burn, after));
        Assert.Equal(expectedApsis, atPerigee == (kind == "apogee"));
        double relative = System.Math.Abs(OppositeApsis(body.GM, after.Position, after.Velocity) - (a + offset)) / (a + offset);
        _output.WriteLine($"MEASURE #1054 opposite apsis {kind} {center} {integrator} e = {e} i = {inclination}: relative {relative:E2}, ΔV {burn.DeltaV.Magnitude():F3} m/s");
        Assert.True(relative <= ApsisRelative, $"opposite apsis relative {relative:E3}");
    }

    /// <summary>
    /// After the burn of a phasing maneuver the period is T₂ = T₁ − t(Δθ) / N, t(Δθ) the time from the burn to the target's
    /// true longitude along the current orbit, by Kepler's equation from the true anomaly of the burn, 0 or π.
    /// </summary>
    [Theory]
    [InlineData("Earth", "RK78", 1e-4, 51.6, 200.0, false)]
    [InlineData("Earth", "VV", 1e-4, 51.6, 200.0, false)]
    [InlineData("Earth", "RK78", 1e-3, 98.0, 200.0, false)]
    [InlineData("Earth", "RK78", 5e-3, 98.0, 10.0, true)]
    [InlineData("Moon", "RK78", 1e-3, 98.0, 200.0, false)]
    public void ThePhasingOrbit_HasTheClosedFormPeriod(string center, string integrator, double e, double inclination, double meanAnomaly,
        bool atPerigeeExpected)
    {
        // Arrange
        const double targetLongitude = 3.0;
        const uint revolutions = 2;
        var body = Center(center);
        double a = center == "Earth" ? EarthRadius : MoonRadius;
        var orbit = new KeplerianElements(a, e, inclination * Deg, 1.0, 0.5, meanAnomaly * Deg, body, Start, Frames.Frame.ICRF);
        var spacecraft = NewSpacecraft(orbit);
        spacecraft.SetManeuvers(new PhasingManeuver(targetLongitude, revolutions));

        // Act
        var solution = spacecraft.Propagate(new Window(Start, TimeSpan.FromHours(4.0)), Options(integrator));

        // Assert
        var burn = Assert.Single(solution.Maneuvers);
        var after = solution.GetStateVector(burn.Epoch);
        var before = VelocityBefore(burn, after);
        Assert.Equal(atPerigeeExpected, AtPerigee(body.GM, after.Position, before));
        double expected = PhasingPeriod(body.GM, after.Position, before, targetLongitude, revolutions);
        double relative = System.Math.Abs(PeriodOf(body.GM, after.Position, after.Velocity) - expected) / expected;
        _output.WriteLine($"MEASURE #1054 phasing period {center} {integrator} e = {e} i = {inclination}: relative {relative:E2}, ΔV {burn.DeltaV.Magnitude():F3} m/s");
        Assert.True(relative <= PhasingPeriodRelative, $"phasing period relative {relative:E3}");
    }

    private static double PeriodOf(double mu, in Vector3 position, in Vector3 velocity)
    {
        double a = 1.0 / (2.0 / position.Magnitude() - velocity.Dot(velocity) / mu);
        return TwoPi * System.Math.Sqrt(a * a * a / mu);
    }

    // T₁ − t / N, t the time from the burn at an apsis to the true longitude of the target, within half a turn of the burn
    private static double PhasingPeriod(double mu, in Vector3 position, in Vector3 velocity, double targetLongitude, uint revolutions)
    {
        double r = position.Magnitude();
        double a = 1.0 / (2.0 / r - velocity.Dot(velocity) / mu);
        double e = System.Math.Abs(1.0 - r / a);
        double period = PeriodOf(mu, position, velocity);

        // The true longitude of the burn: its node, and its angle from the node along the motion
        var h = position.Cross(velocity).Normalize();
        var node = new Vector3(-h.Y, h.X, 0.0).Normalize();
        double longitude = System.Math.Atan2(node.Y, node.X) + System.Math.Atan2(position.Dot(h.Cross(node)), position.Dot(node));
        double phase = System.Math.IEEERemainder(targetLongitude - longitude, TwoPi);

        double burnAnomaly = r < a ? 0.0 : System.Math.PI;
        double time = (MeanOfTrue(burnAnomaly + phase, e) - MeanOfTrue(burnAnomaly, e)) / TwoPi * period;
        return period - time / revolutions;
    }

    // The mean anomaly of a true anomaly, continuous over the turns: E = ν − 2 atan(β sin ν / (1 + β cos ν)), M = E − e sin E
    private static double MeanOfTrue(double trueAnomaly, double e)
    {
        double beta = e / (1.0 + System.Math.Sqrt(1.0 - e * e));
        double anomaly = trueAnomaly - 2.0 * System.Math.Atan2(beta * System.Math.Sin(trueAnomaly), 1.0 + beta * System.Math.Cos(trueAnomaly));
        return anomaly - e * System.Math.Sin(anomaly);
    }

    /// <summary>
    /// A chain on one nearly circular orbit perturbed by J2, an apogee raise then the perigee raise that circularizes: each
    /// burn puts the apsis opposite to it at its target, the state read after each burn.
    /// </summary>
    [Theory]
    [InlineData("RK78")]
    [InlineData("VV")]
    public void AChain_ReachesEachTarget(string integrator)
    {
        // Arrange
        var earth = Center("Earth");
        var orbit = new KeplerianElements(EarthRadius, 1e-3, 98.0 * Deg, 1.0, 0.5, 200.0 * Deg, earth, Start, Frames.Frame.ICRF);
        var spacecraft = NewSpacecraft(orbit);
        double[] targets = [EarthRadius + 200e3, EarthRadius + 190e3, EarthRadius + 400e3];
        spacecraft.SetManeuvers(new ApogeeHeightManeuver(targets[0]), new PerigeeHeightManeuver(targets[1]), new ApogeeHeightManeuver(targets[2]));

        // Act
        var solution = spacecraft.Propagate(new Window(Start, TimeSpan.FromHours(8.0)), Options(integrator));

        // Assert
        Assert.Equal(3, solution.Maneuvers.Count);
        for (int i = 0; i < targets.Length; i++)
        {
            var after = solution.GetStateVector(solution.Maneuvers[i].Epoch);
            double relative = System.Math.Abs(OppositeApsis(earth.GM, after.Position, after.Velocity) - targets[i]) / targets[i];
            _output.WriteLine($"MEASURE #1054 chain {integrator} burn {i + 1}: relative {relative:E2}");
            Assert.True(relative <= ApsisRelative, $"burn {i + 1}: opposite apsis relative {relative:E3}");
        }
    }

    /// <summary>
    /// A target on the other side of the burn is reached too, but as the other apsis: an apogee asked below the radius of the
    /// burn becomes the perigee and the burn stays the apogee, and a perigee asked above it becomes the apogee. The velocity
    /// stays along the motion, the state taken as an apsis whether it is the perigee or the apogee of its orbit.
    /// </summary>
    [Theory]
    [InlineData("apogee", 0.99, 1.01)]
    [InlineData("apogee", 0.99, 0.98)]
    [InlineData("apogee", 1.01, 1.02)]
    [InlineData("apogee", 1.01, 0.98)]
    [InlineData("perigee", 0.99, 1.01)]
    [InlineData("perigee", 0.99, 0.98)]
    [InlineData("perigee", 1.01, 1.02)]
    [InlineData("perigee", 1.01, 0.98)]
    [InlineData("combined", 0.99, 1.01)]
    [InlineData("combined", 0.99, 0.98)]
    [InlineData("combined", 1.01, 1.02)]
    [InlineData("combined", 1.01, 0.98)]
    public void AStateAtEitherApsis_IsBurntAtItsOwnRadius(string kind, double speedRatio, double targetRatio)
    {
        // Arrange: on the line of nodes, r·v = 0, at the apogee below the circular speed and at the perigee above it
        var earth = TestHelpers.EarthAtJ2000;
        const double inclination = 0.9;
        const double newInclination = 0.95;
        const double r = 7000000.0;
        double speed = speedRatio * System.Math.Sqrt(earth.GM / r);
        var state = new StateVector(new Vector3(r, 0.0, 0.0),
            new Vector3(0.0, speed * System.Math.Cos(inclination), speed * System.Math.Sin(inclination)), earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        double target = targetRatio * r;

        // Act
        var velocity = state.Velocity + Maneuver(kind, target, newInclination).ComputeDeltaV(state);

        // Assert: the vis-viva speed of the ellipse whose apsides are the burn and the target, horizontal, in the plane asked
        double after = System.Math.Sqrt(earth.GM * (2.0 / r - 2.0 / (r + target)));
        double plane = kind == "combined" ? newInclination : inclination;
        var expected = new Vector3(0.0, after * System.Math.Cos(plane), after * System.Math.Sin(plane));
        double relative = (velocity - expected).Magnitude() / after;
        _output.WriteLine($"MEASURE #1054 state at an apsis {kind} {speedRatio} {targetRatio}: relative {relative:E2}");
        Assert.True(relative <= ApsisRelative, $"velocity relative {relative:E3}");
    }

    /// <summary>
    /// A little past r·v = 0, where Velocity-Verlet fires, the burn keeps the flight-path angle: the velocity after it is
    /// along the one before it, at the vis-viva speed of the ellipse whose apsides are the burn and the target, for the
    /// combined maneuver without a plane change as for the two others, and turned about the line of nodes with one.
    /// </summary>
    [Theory]
    [InlineData("apogee", 1e-3)]
    [InlineData("perigee", 1e-3)]
    [InlineData("perigee", -1e-3)]
    [InlineData("combined", 1e-3)]
    [InlineData("combined", -1e-3)]
    [InlineData("combined plane", 1e-3)]
    public void ABurnPastTheApsis_KeepsTheFlightPathAngle(string kind, double flightPathAngle)
    {
        // Arrange: on the line of nodes, below the circular speed
        var earth = TestHelpers.EarthAtJ2000;
        const double inclination = 0.9;
        const double r = 7000000.0;
        const double target = 7200000.0;
        double newInclination = kind == "combined plane" ? 0.95 : inclination;
        double speed = 0.99 * System.Math.Sqrt(earth.GM / r);
        Vector3 Velocity(double magnitude, double plane) => new Vector3(System.Math.Sin(flightPathAngle),
            System.Math.Cos(flightPathAngle) * System.Math.Cos(plane), System.Math.Cos(flightPathAngle) * System.Math.Sin(plane)) * magnitude;
        var state = new StateVector(new Vector3(r, 0.0, 0.0), Velocity(speed, inclination), earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);

        // Act
        var velocity = state.Velocity + Maneuver(kind, target, newInclination).ComputeDeltaV(state);

        // Assert
        double after = System.Math.Sqrt(earth.GM * (2.0 / r - 2.0 / (r + target)));
        double relative = (velocity - Velocity(after, newInclination)).Magnitude() / after;
        _output.WriteLine($"MEASURE #1054 past the apsis {kind} {flightPathAngle}: relative {relative:E2}");
        Assert.True(relative <= ApsisRelative, $"velocity relative {relative:E3}");
    }

    /// <summary>
    /// A preview at the apogee of an eccentric orbit, for a target most of a turn ahead in one revolution, asks a phasing orbit
    /// shorter than the radius of the burn: no such orbit exists, and the maneuver says so.
    /// </summary>
    [Fact]
    public void APhasingBurn_WithoutAPhasingOrbit_Throws()
    {
        var earth = TestHelpers.EarthAtJ2000;
        const double a = 24400000.0;
        const double e = 0.73;
        const double r = a * (1.0 + e);
        var state = new StateVector(new Vector3(r, 0.0, 0.0), new Vector3(0.0, System.Math.Sqrt(earth.GM * (2.0 / r - 1.0 / a)), 0.0), earth,
            TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        double target = state.TrueLongitude() + 170.0 * Deg;

        var exception = Assert.Throws<InvalidOperationException>(() => new PhasingManeuver(target, 1).ComputeDeltaV(state));

        // Five revolutions leave a period long enough
        Assert.Contains("phasing orbit", exception.Message);
        Assert.True(double.IsFinite(new PhasingManeuver(target, 5).ComputeDeltaV(state).Magnitude()));
    }

    /// <summary>
    /// The phasing maneuver at the perigee and at the apogee of one eccentric orbit: the phase is counted from the burn, so
    /// the time to the target is that of Kepler's equation from the true anomaly of the burn.
    /// </summary>
    [Theory]
    [InlineData(0.9, 0.5)]
    [InlineData(0.9, -0.5)]
    [InlineData(1.1, 0.5)]
    [InlineData(1.1, -0.5)]
    [InlineData(1.0, 0.5)]
    public void APhasingBurn_CountsThePhaseFromItsApsis(double speedRatio, double phase)
    {
        // Arrange
        var earth = TestHelpers.EarthAtJ2000;
        const double r = 9000000.0;
        const double inclination = 0.9;
        double speed = speedRatio * System.Math.Sqrt(earth.GM / r);
        var state = new StateVector(new Vector3(r, 0.0, 0.0),
            new Vector3(0.0, speed * System.Math.Cos(inclination), speed * System.Math.Sin(inclination)), earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);

        // Act
        var velocity = state.Velocity + new PhasingManeuver(phase, 3).ComputeDeltaV(state);

        // Assert
        double expected = PhasingPeriod(earth.GM, state.Position, state.Velocity, phase, 3);
        double relative = System.Math.Abs(PeriodOf(earth.GM, state.Position, velocity) - expected) / expected;
        _output.WriteLine($"MEASURE #1054 phasing at an apsis {speedRatio} {phase}: relative {relative:E2}");
        Assert.True(relative <= PhasingPeriodRelative, $"phasing period relative {relative:E3}");
    }
}
