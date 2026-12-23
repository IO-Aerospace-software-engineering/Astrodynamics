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
/// <see cref="ApsidalAlignmentManeuver"/> burns where the spacecraft itself reaches the target orbit (#1066). Before 13.1.1 it
/// searched the intersection of the osculating orbit with the target orbit, which a nearly circular orbit perturbed by J2
/// loses and finds again: 26 of 144 runs threw, and with Velocity-Verlet the eccentricity vector times a was up to 37 km off.
/// </summary>
/// <remarks>The references are two-body closed forms written here from the position and velocity at the burn, never a value of
/// the library.</remarks>
public class ApsidalAlignmentReachTests
{
    private const string Field = "Data/SolarSystem/EGM2008_to70_TideFree";
    private const double Deg = Astrodynamics.Constants.Deg2Rad;
    private const double EarthRadius = 6928137.0;
    private const double MoonRadius = 1937400.0;
    private const double TwoPi = 2.0 * System.Math.PI;

    private readonly ITestOutputHelper _output;

    public ApsidalAlignmentReachTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static TimeSystem.Time Start => new(new DateTime(2025, 3, 1), TimeScale.TDB);

    private static CelestialBody Center(string name) => name switch
    {
        "Earth" => new CelestialBody(399, Frames.Frame.ICRF, Start, new GeopotentialModelParameters(Field, 10)),
        // The Moon carrying the coefficients of the Earth's field: a flattened body whose propagation counts TDB
        "FlatMoon" => new CelestialBody(301, Frames.Frame.ICRF, Start, new GeopotentialModelParameters(Field, 10, TestHelpers.MoonAtJ2000.GM, 1737400.0)),
        _ => new CelestialBody(301, Frames.Frame.ICRF, Start)
    };

    private static double Radius(string center) => center == "Earth" ? EarthRadius : MoonRadius;

    private static PropagationSolution Run(IO.Astrodynamics.OrbitalParameters.OrbitalParameters orbit, ImpulseManeuver maneuver, string integrator, double hours, out Spacecraft spacecraft,
        double step = 5.0)
    {
        spacecraft = new Spacecraft(-1066, "Reach1066", 500.0, orbit);
        var tank = spacecraft.AddFuelTank(new FuelTank("ft", 1e6, 1e6));
        spacecraft.AddEngine(new Engine("eng", 3200.0, 500.0, tank));
        spacecraft.SetManeuvers(maneuver);
        return spacecraft.Propagate(new Window(Start, TimeSpan.FromHours(hours)), Options(integrator, step));
    }

    private static PropagationOptions Options(string integrator, double step) => new()
    {
        Integrator = integrator == "RK78" ? RK78IntegratorOptions.Default : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(step) }
    };

    // The perifocal axes of an orbit in its frame
    private static (Vector3 P, Vector3 Q, Vector3 W) Perifocal(double i, double node, double argument)
    {
        double ci = System.Math.Cos(i), si = System.Math.Sin(i), cn = System.Math.Cos(node), sn = System.Math.Sin(node);
        double cw = System.Math.Cos(argument), sw = System.Math.Sin(argument);
        return (new Vector3(cn * cw - sn * sw * ci, sn * cw + cn * sw * ci, sw * si),
            new Vector3(-cn * sw - sn * cw * ci, -sn * sw + cn * cw * ci, cw * si),
            new Vector3(sn * si, -cn * si, ci));
    }

    private static Vector3 EccentricityVector(double mu, in Vector3 r, in Vector3 v) =>
        v.Cross(r.Cross(v)) * (1.0 / mu) - r * (1.0 / r.Magnitude());

    private static double SemiMajorAxis(double mu, in Vector3 r, in Vector3 v) => 1.0 / (2.0 / r.Magnitude() - v.Dot(v) / mu);

    // The bounds of the errors after the burn, relative to a: twice the worst of the runs of this class in the CI logs of Linux and
    // Windows; the eccentricity vector is that of a state up to 0.11° out of the target plane, J2 having turned the orbit
    private const double SizeRelative = 2.7e-13;
    private const double ReachRelative = 1.6e-15;
    private const double EccentricityBound = 8.5e-9;

    /// <summary>
    /// On nearly circular orbits perturbed by J2 no run stops, the orbit after the burn has the eccentricity vector of the
    /// target in its plane, and its size with RK7(8); Velocity-Verlet burns at the end of its step, off the target
    /// orbit by the distance flown since, which is the error of the size.
    /// </summary>
    [Theory]
    [InlineData("Earth", "RK78")]
    [InlineData("Earth", "VV")]
    [InlineData("FlatMoon", "RK78")]
    [InlineData("FlatMoon", "VV")]
    public void NearlyCircularOrbits_TakeTheTargetApsides(string center, string integrator)
    {
        var body = Center(center);
        double a = Radius(center);
        double mu = body.GM;
        int executed = 0;
        double worstSize = 0.0, worstReach = 0.0, worstVector = 0.0;
        foreach (double e in new[] { 1e-4, 1e-3 })
        foreach (double targetE in new[] { 1e-3, 2e-3 })
        foreach (double inclination in new[] { 51.6, 98.0 })
        foreach (double anomaly in new[] { 0.0, 200.0 })
        {
            double i = inclination * Deg;
            var orbit = new KeplerianElements(a, e, i, 1.0, 0.5, anomaly * Deg, body, Start, Frames.Frame.ICRF);
            var target = new KeplerianElements(a, targetE, i, 1.0, 1.5, 0.0, body, Start, Frames.Frame.ICRF);

            var solution = Run(orbit, new ApsidalAlignmentManeuver(target), integrator, 4.0, out _);

            if (solution.Maneuvers.Count == 0) continue;
            executed++;
            var after = solution.GetStateVector(solution.Maneuvers[0].Epoch);
            var (p, _, w) = Perifocal(i, 1.0, 1.5);
            var error = EccentricityVector(mu, after.Position, after.Velocity) - p * targetE;
            worstVector = System.Math.Max(worstVector, (error - w * error.Dot(w)).Magnitude());

            // The distance to the target orbit at the burn, the error the size may have
            var inPlane = after.Position - w * after.Position.Dot(w);
            double radius = a * (1.0 - targetE * targetE) / (1.0 + targetE * p.Dot(inPlane) / inPlane.Magnitude());
            double reach = (after.Position.Magnitude() - radius) / radius;
            double size = SemiMajorAxis(mu, after.Position, after.Velocity) / a - 1.0;
            worstReach = System.Math.Max(worstReach, System.Math.Abs(size - reach));
            worstSize = System.Math.Max(worstSize, System.Math.Abs(size));
            if (integrator == "RK78") Assert.True(System.Math.Abs(size) <= SizeRelative, $"e = {e}, target {targetE}, i = {inclination}, M = {anomaly}: size {size:E3}");
        }

        _output.WriteLine($"MEASURE #1066 {center} {integrator}: {executed} of 16 burns, size {worstSize:E2}, size less reach {worstReach:E2}, eccentricity vector {worstVector:E2}");
        Assert.True(executed >= 14, $"{executed} of 16 burns");
        Assert.True(worstVector <= EccentricityBound, $"eccentricity vector {worstVector:E3}");
        Assert.True(worstReach <= ReachRelative, $"size less reach {worstReach:E3}");
    }

    // The true anomalies where a coplanar orbit (p1, e1, periapsis on x) crosses the target (p2, e2, periapsis at w):
    // p2 (1 + e1 cos θ) = p1 (1 + e2 cos(θ − w)), A cos θ + B sin θ = C
    private static double[] Crossings(double p1, double e1, double p2, double e2, double w)
    {
        double x = p2 * e1 - p1 * e2 * System.Math.Cos(w);
        double y = -p1 * e2 * System.Math.Sin(w);
        double half = System.Math.Acos((p1 - p2) / System.Math.Sqrt(x * x + y * y));
        double middle = System.Math.Atan2(y, x);
        return [middle - half, middle + half];
    }

    // The seconds from the anomaly nu0 to the next pass at nu1, by Kepler's equation
    private static double Flight(double mu, double a, double e, double nu0, double nu1)
    {
        double Mean(double nu)
        {
            double anomaly = 2.0 * System.Math.Atan2(System.Math.Sqrt(1.0 - e) * System.Math.Sin(nu / 2.0), System.Math.Sqrt(1.0 + e) * System.Math.Cos(nu / 2.0));
            return anomaly - e * System.Math.Sin(anomaly);
        }

        double turn = Mean(nu1) - Mean(nu0);
        turn -= TwoPi * System.Math.Floor(turn / TwoPi);
        return turn * System.Math.Sqrt(a * a * a / mu);
    }

    // The burn is on the tick grid, and RK7(8) at 1e-9 is off the two-body orbit by about 1e-5 s here
    private const double BurnSeconds = 1.0e-4;

    /// <summary>
    /// In two-body motion the burn is at the first intersection of the two orbits after the start, crossed from inside or from
    /// outside, whatever the eccentricities, the plane and the frame, and its delta-V the difference of the two
    /// orbital velocities there.
    /// </summary>
    [Theory]
    [InlineData("RK78", 0.1, 0.12, 1.02, 60.0, 0.9, 10.0, false)]
    [InlineData("RK78", 0.1, 0.12, 1.02, 60.0, 0.9, 200.0, false)]
    [InlineData("RK78", 0.333333, 0.5, 1.2, 30.0, 0.0, 0.0, false)]
    [InlineData("RK78", 0.333333, 0.5, 1.2, 30.0, 0.0, 160.0, false)]
    [InlineData("RK78", 0.3, 0.0, 1.0, 0.0, 1.5707963267948966, 20.0, false)] // a circular target
    [InlineData("RK78", 0.0, 0.3, 1.0, 40.0, 2.6, 20.0, false)] // a circular orbit, retrograde
    [InlineData("RK78", 0.7, 0.6, 0.9, 170.0, 1.1, 100.0, true)]
    [InlineData("VV", 0.1, 0.12, 1.02, 60.0, 0.9, 10.0, false)]
    [InlineData("VV", 0.1, 0.12, 1.02, 60.0, 0.9, 200.0, true)]
    public void TwoBodyMotion_BurnsAtTheFirstIntersection(string integrator, double e, double targetE, double size, double turn, double inclination,
        double anomaly, bool ecliptic)
    {
        var body = Center("Moon");
        double mu = body.GM;
        double a = MoonRadius / (1.0 - e);
        double targetA = a * size;
        var frame = ecliptic ? Frames.Frame.ECLIPJ2000 : Frames.Frame.ICRF;
        var orbit = new KeplerianElements(a, e, inclination, 1.0, 0.5, 0.0, body, Start, frame).ToStateVector(anomaly * Deg);
        orbit = new StateVector(orbit.Position, orbit.Velocity, body, Start, frame);
        var target = new KeplerianElements(targetA, targetE, inclination, 1.0, 0.5 + turn * Deg, 0.0, body, Start, frame);
        double flight = Crossings(a * (1.0 - e * e), e, targetA * (1.0 - targetE * targetE), targetE, turn * Deg)
            .Min(nu => Flight(mu, a, e, anomaly * Deg, nu));

        var solution = Run(orbit, new ApsidalAlignmentManeuver(target), integrator, 1.1 * TwoPi * System.Math.Sqrt(a * a * a / mu) / 3600.0, out _, 1.0);

        var burn = Assert.Single(solution.Maneuvers);
        double seconds = (burn.Epoch - Start).TotalSeconds;
        var after = solution.GetStateVector(burn.Epoch);
        var (p, q, _) = Perifocal(inclination, 1.0, 0.5 + turn * Deg);
        double theta = System.Math.Atan2(after.Position.Dot(q), after.Position.Dot(p));
        double speed = System.Math.Sqrt(mu / (targetA * (1.0 - targetE * targetE)));
        var expected = p * (-speed * System.Math.Sin(theta)) + q * (speed * (targetE + System.Math.Cos(theta)));
        double velocity = (after.Velocity - expected).Magnitude();
        _output.WriteLine($"MEASURE #1066 two-body {integrator} e = {e} target {targetE} from {anomaly}°: burn {seconds - flight:E2} s from the intersection, velocity {velocity:E2} m/s");
        if (integrator == "RK78")
        {
            Assert.InRange(seconds - flight, -BurnSeconds, BurnSeconds);
            Assert.True(velocity <= 1e-6, $"velocity {velocity:E3} m/s");
        }
        else
        {
            // The end of the step of 1 s that holds the crossing
            Assert.InRange(seconds - flight, -0.01, 1.01);
        }
    }

    /// <summary>
    /// Orbits that touch at their periapsis without crossing: the burn is there. Where the target is inside by more than the
    /// tolerance, 1e-8 of the radius, the maneuver is not executed and the run goes to its end.
    /// </summary>
    [Theory]
    [InlineData("RK78", 0.0, true)]
    [InlineData("VV", 0.0, true)]
    [InlineData("RK78", 1.0, false)]
    [InlineData("VV", 1.0, false)]
    [InlineData("RK78", 1000.0, false)]
    [InlineData("VV", 1000.0, false)]
    public void TangentOrbits_BurnWhereTheyTouch(string integrator, double gap, bool burns)
    {
        var body = Center("Moon");
        double mu = body.GM;
        const double e = 0.1;
        const double targetE = 0.02;
        double a = MoonRadius / (1.0 - e);
        double targetA = (MoonRadius - gap) / (1.0 - targetE);
        var orbit = new KeplerianElements(a, e, 0.9, 1.0, 0.5, 200.0 * Deg, body, Start, Frames.Frame.ICRF);
        var target = new KeplerianElements(targetA, targetE, 0.9, 1.0, 0.5, 0.0, body, Start, Frames.Frame.ICRF);
        double period = TwoPi * System.Math.Sqrt(a * a * a / mu);

        // The error of Velocity-Verlet on the radius grows as the square of its step: 1 cm of the tolerance of 2 cm at 0.2 s
        var solution = Run(orbit, new ApsidalAlignmentManeuver(target), integrator, 1.2 * period / 3600.0, out var spacecraft, 0.2);

        Assert.Equal(burns ? 1 : 0, solution.Maneuvers.Count);
        if (!burns)
        {
            Assert.Empty(spacecraft.ExecutedManeuvers);
            return;
        }

        double seconds = (solution.Maneuvers[0].Epoch - Start).TotalSeconds;
        double expected = System.Math.Sqrt(mu * (1.0 + targetE) / MoonRadius) - System.Math.Sqrt(mu * (1.0 + e) / MoonRadius);
        _output.WriteLine($"MEASURE #1066 tangent {integrator}: {seconds - period * 160.0 / 360.0:E2} s from the periapsis, ΔV {solution.Maneuvers[0].DeltaV.Magnitude() + expected:E2} m/s from the closed form");
        Assert.InRange(seconds - period * 160.0 / 360.0, -0.5, 0.5);
        Assert.InRange(solution.Maneuvers[0].DeltaV.Magnitude() + expected, -0.05, 0.05);
    }

    /// <summary>
    /// Two crossings a step apart or less, where the orbit dips under the target by a few metres at its periapsis, are not
    /// lost: the steps of RK7(8) there are of minutes.
    /// </summary>
    [Theory]
    [InlineData(0.5)]
    [InlineData(20.0)]
    [InlineData(2000.0)]
    public void TwoCrossingsInOneStep_AreFound(double depth)
    {
        var body = Center("Moon");
        double mu = body.GM;
        const double e = 0.1;
        const double targetE = 0.02;
        double a = MoonRadius / (1.0 - e);
        double targetA = (MoonRadius + depth) / (1.0 - targetE);
        var orbit = new KeplerianElements(a, e, 0.9, 1.0, 0.5, 200.0 * Deg, body, Start, Frames.Frame.ICRF);
        var target = new KeplerianElements(targetA, targetE, 0.9, 1.0, 0.5, 0.0, body, Start, Frames.Frame.ICRF);
        double period = TwoPi * System.Math.Sqrt(a * a * a / mu);
        double[] flights = Crossings(a * (1.0 - e * e), e, targetA * (1.0 - targetE * targetE), targetE, 0.0)
            .Select(nu => Flight(mu, a, e, 0.0, nu)).Select(t => t > period / 2.0 ? t - period : t).Order().ToArray();

        var solution = Run(orbit, new ApsidalAlignmentManeuver(target), "RK78", 1.2 * period / 3600.0, out _);

        double seconds = (Assert.Single(solution.Maneuvers).Epoch - Start).TotalSeconds - period * 160.0 / 360.0;
        _output.WriteLine($"MEASURE #1066 depth {depth} m: burn at {seconds:F4} s, crossings at {flights[0]:F4} and {flights[1]:F4} s");
        Assert.True(flights.Min(t => System.Math.Abs(seconds - t)) <= 0.05, $"burn at {seconds:F4} s, crossings at {flights[0]:F4} and {flights[1]:F4} s");
    }

    /// <summary>
    /// A spacecraft that starts on the target orbit burns there, at the start with RK7(8) and at the end of the first step with
    /// Velocity-Verlet, whatever side the rounding puts it on and wherever the first step ends: 60 starts on an intersection of
    /// two orbits, e up to 0.7, drawn from a fixed seed.
    /// </summary>
    [Theory]
    [InlineData("RK78")]
    [InlineData("VV")]
    public void AStartOnTheTargetOrbit_BurnsThere(string integrator)
    {
        var body = Center("Moon");
        double mu = body.GM;
        var random = new Random(1066);
        for (int k = 0; k < 60; k++)
        {
            double e = 0.7 * random.NextDouble(), targetE = 0.7 * random.NextDouble(), turn = TwoPi * random.NextDouble();
            double anomaly = TwoPi * random.NextDouble();
            double p = MoonRadius * (1.0 + e);
            // The target passes through the start: p₂ / (1 + e₂ cos(θ − w)) = p / (1 + e cos θ)
            double targetP = p * (1.0 + targetE * System.Math.Cos(anomaly - turn)) / (1.0 + e * System.Math.Cos(anomaly));
            double a = p / (1.0 - e * e);
            var state = new KeplerianElements(a, e, 0.9, 1.0, 0.5, 0.0, body, Start, Frames.Frame.ICRF).ToStateVector(anomaly);
            var orbit = new StateVector(state.Position, state.Velocity, body, Start, Frames.Frame.ICRF);
            var target = new KeplerianElements(targetP / (1.0 - targetE * targetE), targetE, 0.9, 1.0, 0.5 + turn, 0.0, body, Start, Frames.Frame.ICRF);
            double step = TwoPi * System.Math.Sqrt(a * a * a / mu) / 1000.0;

            var solution = Run(orbit, new ApsidalAlignmentManeuver(target), integrator, 200.0 * step / 3600.0, out _, step);

            double seconds = (Assert.Single(solution.Maneuvers).Epoch - Start).TotalSeconds;
            Assert.True(seconds <= (integrator == "RK78" ? 1e-3 : 1.001 * step), $"start {k}: burn at {seconds:F4} s, step {step:F3} s");
        }
    }

    /// <summary>
    /// A target orbit never reached does not hold memory for the rest of the window at each closest approach: the segments
    /// of Velocity-Verlet keep the steps they accepted (#1066).
    /// </summary>
    [Fact]
    public void ATargetNeverReached_KeepsNoMoreThanItsSteps()
    {
        var body = Center("Moon");
        var orbit = new KeplerianElements(MoonRadius, 1e-3, 0.9, 1.0, 0.5, 0.0, body, Start, Frames.Frame.ICRF);
        var target = new KeplerianElements(MoonRadius + 5e5, 0.0, 0.9, 1.0, 0.5, 0.0, body, Start, Frames.Frame.ICRF);

        var solution = Run(orbit, new ApsidalAlignmentManeuver(target), "VV", 24.0, out _);

        Assert.Empty(solution.Maneuvers);
        Assert.True(solution.Segments.Count > 5, $"{solution.Segments.Count} segments");
        Assert.All(solution.Segments.SkipLast(1), segment => Assert.Equal(segment.Steps.Count, segment.StepCapacity));
    }

    /// <summary>
    /// In SSB mode, the spacecraft orbiting the Sun near the Earth, the maneuver given the Earth as its centre: the target orbit
    /// is reached and taken about the Earth.
    /// </summary>
    [Fact]
    public void SolarSystemBarycenterMode_ReachesTheTargetAboutTheCenter()
    {
        var earth = TestHelpers.EarthAtJ2000;
        double mu = earth.GM;
        var orbit = new KeplerianElements(EarthRadius / 0.9, 0.1, 0.9, 1.0, 0.5, 0.0, earth, Start, Frames.Frame.ICRF).ToStateVector();
        var target = new KeplerianElements(EarthRadius / 0.9 * 1.02, 0.12, 0.9, 1.0, 1.5, 0.0, earth, Start, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1066, "Reach1066", 500.0, orbit.RelativeTo(TestHelpers.Sun, Aberration.None));
        var tank = spacecraft.AddFuelTank(new FuelTank("ft", 1e6, 1e6));
        spacecraft.AddEngine(new Engine("eng", 3200.0, 500.0, tank));
        spacecraft.SetManeuvers(new ApsidalAlignmentManeuver(target));

        var solution = spacecraft.Propagate(new Window(Start, TimeSpan.FromHours(2.0)), new PropagationOptions { ThirdBodies = [earth] });

        var after = solution.GetStateVector(Assert.Single(solution.Maneuvers).Epoch).RelativeTo(earth, Aberration.None).ToStateVector();
        var (p, _, _) = Perifocal(0.9, 1.0, 1.5);
        double vector = (EccentricityVector(mu, after.Position, after.Velocity) - p * 0.12).Magnitude();
        double size = System.Math.Abs(SemiMajorAxis(mu, after.Position, after.Velocity) / (EarthRadius / 0.9 * 1.02) - 1.0);
        _output.WriteLine($"MEASURE #1066 SSB mode: size {size:E2}, eccentricity vector {vector:E2}");
        // The tide of the Sun turns the orbit by some 1e-7 rad; the eccentricity vector is off by its square
        Assert.True(size <= 1e-7, $"size {size:E3}");
        Assert.True(vector <= 1e-7, $"eccentricity vector {vector:E3}");
    }

    /// <summary>A second run of the same maneuver finds the same burn: the search of the first is cleared by the re-arm.</summary>
    [Theory]
    [InlineData("RK78")]
    [InlineData("VV")]
    public void ASecondRun_IsTheFirst(string integrator)
    {
        var body = Center("Earth");
        var orbit = new KeplerianElements(EarthRadius, 1e-3, 0.9, 1.0, 0.5, 0.0, body, Start, Frames.Frame.ICRF);
        var target = new KeplerianElements(EarthRadius, 2e-3, 0.9, 1.0, 1.5, 0.0, body, Start, Frames.Frame.ICRF);
        var first = Run(orbit, new ApsidalAlignmentManeuver(target), integrator, 4.0, out var spacecraft);

        var second = spacecraft.Propagate(new Window(Start, TimeSpan.FromHours(4.0)), Options(integrator, 5.0));

        LabelAssert.Equal(Assert.Single(first.Maneuvers).Epoch, Assert.Single(second.Maneuvers).Epoch);
        Assert.Equal(first.Maneuvers[0].DeltaV, second.Maneuvers[0].DeltaV);
    }
}
