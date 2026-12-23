using System;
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
/// <see cref="CombinedManeuver"/> gives its inclination and its perigee wherever the latitude of its burn allows that
/// inclination (#1067). Its precondition accepts an apogee up to 25.8° from the node; before 13.1.1 the node was kept, and a
/// change of 5° missed the inclination by up to 0.97° and the perigee by up to 3.1 km, 870 km on a transfer orbit.
/// </summary>
/// <remarks>The references are written here from the position and velocity after the burn: the inclination is that of r × v,
/// the apsis opposite to the burn 2a − r, a by vis-viva, and the closest inclination a latitude φ allows |φ| or π − |φ|.</remarks>
public class CombinedInclinationTests
{
    private const string Field = "Data/SolarSystem/EGM2008_to70_TideFree";
    private const double Deg = Astrodynamics.Constants.Deg2Rad;
    private const double Radius = 6928137.0;

    // Relative on the opposite apsis and radians on the inclination: twice the worst of the runs of this class, 1.67e-15
    // and 4.44e-16
    private const double ApsisRelative = 3.4e-15;
    private const double InclinationRadians = 9.0e-16;

    private readonly ITestOutputHelper _output;

    public CombinedInclinationTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static TimeSystem.Time Start => new(new DateTime(2025, 3, 1), TimeScale.TDB);

    // From r × v by atan2, which keeps the small angles acos loses
    private static double Inclination(in Vector3 position, in Vector3 velocity)
    {
        var h = position.Cross(velocity);
        return System.Math.Atan2(System.Math.Sqrt(h.X * h.X + h.Y * h.Y), h.Z);
    }

    private static double OppositeApsis(double mu, in Vector3 position, in Vector3 velocity)
    {
        double r = position.Magnitude();
        return 2.0 / (2.0 / r - velocity.Dot(velocity) / mu) - r;
    }

    private static double Latitude(in Vector3 position) =>
        System.Math.Atan2(position.Z, System.Math.Sqrt(position.X * position.X + position.Y * position.Y));

    // The inclination nearest to the target among those of the planes that hold the position
    private static double Reachable(double target, in Vector3 position)
    {
        double latitude = System.Math.Abs(Latitude(position));
        return System.Math.Clamp(target, latitude, System.Math.PI - latitude);
    }

    // A horizontal state at an argument of latitude, whose node, ascending or descending, the velocity gives
    private static StateVector Horizontal(CelestialBody body, double inclination, double node, double argument, double speed)
    {
        double ci = System.Math.Cos(inclination), si = System.Math.Sin(inclination), cn = System.Math.Cos(node), sn = System.Math.Sin(node);
        double cu = System.Math.Cos(argument), su = System.Math.Sin(argument);
        return new StateVector(new Vector3(cn * cu - sn * su * ci, sn * cu + cn * su * ci, su * si) * Radius,
            new Vector3(-cn * su - sn * cu * ci, -sn * su + cn * cu * ci, cu * si) * speed, body, Start, Frames.Frame.ICRF);
    }

    /// <summary>
    /// At any argument of latitude the burn gives the target inclination, or the closest the latitude allows, the target
    /// apsis, no radial velocity, and stays on the side, northbound or southbound, of the velocity.
    /// </summary>
    [Theory]
    [InlineData(51.6)]
    [InlineData(28.5)]
    [InlineData(90.0)]
    [InlineData(150.0)]
    [InlineData(0.0)]
    [InlineData(180.0)]
    public void AnyLatitude_GivesTheClosestInclination(double inclination)
    {
        var earth = TestHelpers.EarthAtJ2000;
        double worstApsis = 0.0, worstInclination = 0.0;
        foreach (double argument in new[] { 0.0, 10.0, 25.0, 90.0, 155.0, 180.0, 200.0, 270.0, 335.0 })
        foreach (double target in new[] { 0.0, 1.0, 28.5, 51.6, 90.0, 98.0, 150.0, 180.0 })
        foreach (double apsis in new[] { Radius - 200e3, Radius + 500e3 })
        {
            var state = Horizontal(earth, inclination * Deg, 1.0, argument * Deg, 7500.0);

            var velocity = state.Velocity + new CombinedManeuver(apsis, target * Deg).ComputeDeltaV(state);

            worstApsis = System.Math.Max(worstApsis, System.Math.Abs(OppositeApsis(earth.GM, state.Position, velocity) / apsis - 1.0));
            double error = System.Math.Abs(Inclination(state.Position, velocity) - Reachable(target * Deg, state.Position));
            // At the bound of the latitude the inclination is the square root of the rounding of its cosine
            double latitude = System.Math.Abs(Latitude(state.Position));
            bool atTheBound = System.Math.Min(System.Math.Abs(target * Deg - latitude), System.Math.Abs(System.Math.PI - latitude - target * Deg)) < 1e-9;
            if (atTheBound) Assert.True(error <= 5e-8, $"at the bound: u = {argument}, target {target}: {error:E3} rad");
            else worstInclination = System.Math.Max(worstInclination, error);
            Assert.InRange(System.Math.Abs(state.Position.Dot(velocity)) / (Radius * velocity.Magnitude()), 0.0, 1e-15);
            if (System.Math.Abs(state.Velocity.Z) > 1.0 && System.Math.Abs(velocity.Z) > 1.0)
            {
                Assert.Equal(System.Math.Sign(state.Velocity.Z), System.Math.Sign(velocity.Z));
            }
        }

        _output.WriteLine($"MEASURE #1067 i = {inclination}: apsis {worstApsis:E2} relative, inclination {worstInclination:E2} rad");
        Assert.True(worstApsis <= ApsisRelative, $"apsis {worstApsis:E3}");
        Assert.True(worstInclination <= InclinationRadians, $"inclination {worstInclination:E3} rad");
    }

    /// <summary>
    /// Over a pole every plane is polar: an inclination of 90° is given, any other is out of reach and the burn keeps the plane.
    /// </summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(-1.0)]
    public void OverAPole_ThePlaneIsKept(double side)
    {
        var earth = TestHelpers.EarthAtJ2000;
        var state = new StateVector(new Vector3(0.0, 0.0, side * Radius), new Vector3(4500.0, 6000.0, 0.0), earth, Start, Frames.Frame.ICRF);

        var velocity = state.Velocity + new CombinedManeuver(Radius + 100e3, 0.5).ComputeDeltaV(state);

        Assert.InRange(System.Math.Abs(velocity.X / velocity.Y - 0.75), 0.0, 1e-15);
        Assert.InRange(System.Math.Abs(OppositeApsis(earth.GM, state.Position, velocity) / (Radius + 100e3) - 1.0), 0.0, ApsisRelative);
    }

    /// <summary>
    /// Near a pole the perigee is the target, and a polar orbit asked to stay polar turns by no more than its inclination: the
    /// delta-V is that of the perigee alone, the difference of two vis-viva speeds.
    /// </summary>
    [Theory]
    [InlineData(90.0, 90.0)]
    [InlineData(90.0, 270.0)]
    [InlineData(90.0, 269.9999999)]
    [InlineData(90.0, 269.99999)]
    [InlineData(90.0, 269.999)]
    [InlineData(89.9999, 269.99999)]
    [InlineData(89.9999, 200.0)]
    public void NearAPole_TheInclinationKeptTurnsNothing(double inclination, double periapsisArgument)
    {
        var earth = TestHelpers.EarthAtJ2000;
        const double a = 7.0e6, e = 0.01, apsis = 6.9e6;
        var state = new KeplerianElements(a, e, inclination * Deg, 1.0, periapsisArgument * Deg, System.Math.PI, earth, Start, Frames.Frame.ICRF).ToStateVector();
        double apogee = a * (1.0 + e);

        var deltaV = new CombinedManeuver(apsis, inclination * Deg).ComputeDeltaV(state);

        double expected = System.Math.Abs(System.Math.Sqrt(2.0 * earth.GM * apsis / (apogee * (apogee + apsis))) - System.Math.Sqrt(earth.GM * (2.0 / apogee - 1.0 / a)));
        double miss = System.Math.Abs(OppositeApsis(earth.GM, state.Position, state.Velocity + deltaV) / apsis - 1.0);
        _output.WriteLine($"MEASURE #1067 near a pole i = {inclination} ω = {periapsisArgument}: ΔV {deltaV.Magnitude() - expected:E2} m/s from the closed form, apsis {miss:E2}");
        // The heading of a burn at the highest latitude of the orbit is the square root of the rounding of its cosine
        Assert.InRange(deltaV.Magnitude() - expected, -1e-3, 1e-3);
        Assert.True(miss <= ApsisRelative, $"apsis {miss:E3}");
    }

    /// <summary>A rectilinear state, which has no plane, is refused by the preview and by the precondition.</summary>
    [Theory]
    [InlineData(4000.0)]
    [InlineData(-4000.0)]
    [InlineData(0.0)]
    public void ARectilinearState_IsRefused(double speed)
    {
        var state = new StateVector(new Vector3(6.6e6, 0.0, 0.0), new Vector3(speed, 0.0, 0.0), TestHelpers.EarthAtJ2000, Start, Frames.Frame.ICRF);
        var maneuver = new CombinedManeuver(6.6e6, 0.5);

        Assert.Throws<InvalidOperationException>(() => maneuver.ComputeDeltaV(state));
        Assert.Throws<InvalidOperationException>(() => maneuver.CheckPreconditions(state));
    }

    /// <summary>Along any direction, where r × v rounds to a small vector and not to zero, it is refused too.</summary>
    [Fact]
    public void ARectilinearStateInAnyDirection_IsRefused()
    {
        var random = new Random(1067);
        var maneuver = new CombinedManeuver(6.6e6, 0.5);
        for (int i = 0; i < 1000; i++)
        {
            var direction = new Vector3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5).Normalize();
            var state = new StateVector(direction * 7e6, direction * (8000.0 * random.NextDouble() - 4000.0), TestHelpers.EarthAtJ2000, Start,
                Frames.Frame.ICRF);

            Assert.Throws<InvalidOperationException>(() => maneuver.ComputeDeltaV(state));
            Assert.Throws<InvalidOperationException>(() => maneuver.CheckPreconditions(state));
        }
    }

    /// <summary>An open orbit has no apogee, in the equator of the frame as out of it.</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(2000.0)]
    public void AnOpenOrbit_HasNoApogeeToCheck(double northward)
    {
        var state = new StateVector(new Vector3(7e6, 0.0, 0.0), new Vector3(100.0, 12000.0, northward), TestHelpers.EarthAtJ2000, Start, Frames.Frame.ICRF);

        Assert.Throws<InvalidOperationException>(() => new CombinedManeuver(6.6e6, 0.5).CheckPreconditions(state));
    }

    /// <summary>A circular orbit in the equator, which has no apogee direction, still fires.</summary>
    [Fact]
    public void ACircularEquatorialOrbit_PassesThePrecondition()
    {
        var earth = TestHelpers.EarthAtJ2000;
        var state = new StateVector(new Vector3(7e6, 0.0, 0.0), new Vector3(0.0, System.Math.Sqrt(earth.GM / 7e6), 0.0), earth, Start, Frames.Frame.ICRF);

        Assert.True(new CombinedManeuver(6.6e6, 0.5).CheckPreconditions(state));
    }

    /// <summary>
    /// An orbit in the equator gets its node at the burn: ascending there when it is exactly in the equator or moves north,
    /// descending when it moves south.
    /// </summary>
    [Theory]
    [InlineData(0.0, 1.0)]
    [InlineData(0.01, 1.0)]
    [InlineData(-0.01, -1.0)]
    public void AnEquatorialOrbit_GetsItsNodeAtTheBurn(double northward, double side)
    {
        var state = new StateVector(new Vector3(0.6 * Radius, 0.8 * Radius, 0.0), new Vector3(-6000.0, 4500.0, northward), TestHelpers.EarthAtJ2000, Start,
            Frames.Frame.ICRF);

        var velocity = state.Velocity + new CombinedManeuver(Radius + 100e3, 5.0 * Deg).ComputeDeltaV(state);

        Assert.Equal(side, System.Math.Sign(velocity.Z));
        Assert.InRange(Inclination(state.Position, velocity) - 5.0 * Deg, -InclinationRadians, InclinationRadians);
    }

    private static CelestialBody Center(string name) => name == "Earth"
        ? new CelestialBody(399, Frames.Frame.ICRF, Start, new GeopotentialModelParameters(Field, 10))
        : new CelestialBody(301, Frames.Frame.ICRF, Start, new GeopotentialModelParameters(Field, 10, TestHelpers.MoonAtJ2000.GM, 1737400.0));

    /// <summary>
    /// In a propagation perturbed by J2, the orbit after the burn has the target inclination or the closest one, and, with a
    /// step end as well as at the apsis, the target perigee when the state is horizontal.
    /// </summary>
    [Theory]
    [InlineData("Earth", "RK78", 1e-3, 51.6, 0.4, 51.1, false)]
    [InlineData("Earth", "RK78", 1e-3, 51.6, 0.4, 56.6, false)]
    [InlineData("Earth", "RK78", 5e-3, 98.0, 0.35, 93.0, false)]
    [InlineData("Earth", "RK78", 5e-3, 98.0, 3.5, 98.5, true)]
    [InlineData("Earth", "RK78", 0.7, 28.5, 0.3, 0.0, false)] // out of reach
    [InlineData("Earth", "RK78", 1e-3, 0.0, 0.3, 5.0, false)] // equatorial, its apogee at 1.3 rad from the x axis: no burn before 13.1.1
    [InlineData("Earth", "RK78", 0.1, 180.0, 2.0, 170.0, false)]
    [InlineData("Moon", "RK78", 0.01, 90.0, 0.4, 85.0, false)]
    [InlineData("Earth", "VV", 1e-3, 51.6, 0.4, 51.1, false)]
    [InlineData("Earth", "VV", 5e-3, 98.0, 3.5, 98.5, true)]
    [InlineData("Earth", "VV", 1e-3, 0.0, 0.3, 5.0, false)]
    [InlineData("Moon", "VV", 0.01, 90.0, 0.4, 85.0, false)]
    public void APropagation_GivesTheInclination(string center, string integrator, double e, double inclination, double periapsisArgument, double target,
        bool ecliptic)
    {
        var body = Center(center);
        double perigee = center == "Earth" ? Radius : 1937400.0;
        var frame = ecliptic ? Frames.Frame.ECLIPJ2000 : Frames.Frame.ICRF;
        double a = perigee / (1.0 - e);
        var orbit = new KeplerianElements(a, e, inclination * Deg, 1.0, periapsisArgument, 0.0, body, Start, frame);
        var spacecraft = new Spacecraft(-1067, "Combined1067", 500.0, orbit);
        var tank = spacecraft.AddFuelTank(new FuelTank("ft", 1e5, 1e5));
        spacecraft.AddEngine(new Engine("eng", 3200.0, 500.0, tank));
        spacecraft.SetManeuvers(new CombinedManeuver(perigee + 100e3, target * Deg));
        double period = 2.0 * System.Math.PI * System.Math.Sqrt(a * a * a / body.GM);

        var solution = spacecraft.Propagate(new Window(Start, TimeSpan.FromSeconds(1.2 * period)), new PropagationOptions
        {
            Integrator = integrator == "RK78" ? RK78IntegratorOptions.Default : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(5.0) }
        });

        var after = solution.GetStateVector(Assert.Single(solution.Maneuvers).Epoch);
        double error = System.Math.Abs(Inclination(after.Position, after.Velocity) - Reachable(target * Deg, after.Position));
        double sine = System.Math.Abs(after.Position.Dot(after.Velocity)) / (after.Position.Magnitude() * after.Velocity.Magnitude());
        double apsis = System.Math.Abs(OppositeApsis(body.GM, after.Position, after.Velocity) / (perigee + 100e3) - 1.0);
        _output.WriteLine($"MEASURE #1067 {center} {integrator} e = {e} i = {inclination} to {target}: inclination {error:E2} rad, apsis {apsis:E2} relative, sin γ {sine:E2}, latitude {Latitude(after.Position) / Deg:F2}°");
        Assert.True(error <= InclinationRadians, $"inclination {error:E3} rad");
        Assert.True(apsis <= ApsisRelative, $"apsis {apsis:E3}");
        Assert.InRange(sine, 0.0, integrator == "RK78" ? 1e-9 : 1e-2);
    }

    /// <summary>In SSB mode, the spacecraft orbiting the Sun near the Earth, the maneuver given the Earth as its centre.</summary>
    [Fact]
    public void SolarSystemBarycenterMode_GivesTheInclinationAboutTheCenter()
    {
        var earth = TestHelpers.EarthAtJ2000;
        var orbit = new KeplerianElements(Radius / 0.9, 0.1, 0.9, 1.0, 0.4, 0.0, earth, Start, Frames.Frame.ICRF).ToStateVector();
        var spacecraft = new Spacecraft(-1067, "Combined1067", 500.0, orbit.RelativeTo(TestHelpers.Sun, Aberration.None));
        var tank = spacecraft.AddFuelTank(new FuelTank("ft", 1e5, 1e5));
        spacecraft.AddEngine(new Engine("eng", 3200.0, 500.0, tank));
        spacecraft.SetManeuvers(new CombinedManeuver(Radius + 100e3, 0.8, maneuverCenter: earth));

        var solution = spacecraft.Propagate(new Window(Start, TimeSpan.FromHours(2.0)), new PropagationOptions { ThirdBodies = [earth] });

        var after = solution.GetStateVector(Assert.Single(solution.Maneuvers).Epoch).RelativeTo(earth, Aberration.None).ToStateVector();
        double inclination = System.Math.Abs(Inclination(after.Position, after.Velocity) - 0.8);
        double apsis = System.Math.Abs(OppositeApsis(earth.GM, after.Position, after.Velocity) / (Radius + 100e3) - 1.0);
        _output.WriteLine($"MEASURE #1067 SSB mode: inclination {inclination:E2} rad, apsis {apsis:E2} relative");
        // The heliocentric state holds 1.5e-5 m and 4e-12 m/s, the ephemeris time the Earth is read at 1e-7 s, 3 mm of its motion
        Assert.True(inclination <= 1e-8, $"inclination {inclination:E3} rad");
        Assert.True(apsis <= 1e-8, $"apsis {apsis:E3}");
    }

    /// <summary>
    /// The precondition: within 25.84° of a node, or an orbit within 1e-4 of the equator, prograde or retrograde.
    /// </summary>
    [Theory]
    [InlineData(28.5, 0.0, true)]
    [InlineData(28.5, 25.5, true)]
    [InlineData(28.5, 26.2, false)]
    [InlineData(28.5, 90.0, false)]
    [InlineData(28.5, 180.0, true)]
    [InlineData(0.0, 90.0, true)]
    [InlineData(180.0, 90.0, true)]
    [InlineData(0.005, 90.0, true)]
    [InlineData(0.006, 90.0, false)]
    [InlineData(179.995, 90.0, true)]
    public void ThePrecondition_AcceptsANodeOrAnEquatorialOrbit(double inclination, double periapsisArgument, bool accepted)
    {
        var orbit = new KeplerianElements(1.2 * Radius, 0.1, inclination * Deg, 1.0, periapsisArgument * Deg, System.Math.PI, TestHelpers.EarthAtJ2000, Start,
            Frames.Frame.ICRF);

        Assert.Equal(accepted, new CombinedManeuver(Radius, 0.5).CheckPreconditions(orbit.ToStateVector()));
    }
}
