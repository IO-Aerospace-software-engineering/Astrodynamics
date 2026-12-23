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
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Maneuvers;

/// <summary>
/// Each impulse of the library reaches the target its documentation gives, over a grid of orbits: eccentricities from 0 to 0.8,
/// dense near 0, equatorial, critical, polar and retrograde inclinations, low, medium and geosynchronous orbits of the Earth with
/// EGM2008 to degree 10, the Moon and Mars, both integrators. A selection of the campaign after #1054, in which a maneuver missed its
/// apogee by 93 km in silence. <c>CombinedManeuver</c> and <c>ApsidalAlignmentManeuver</c> have their own classes (#1067, #1066).
/// </summary>
/// <remarks>The references are two-body closed forms written here from the position and velocity at the burn, never a value of
/// the library. The orbits that do not burn are counted: r·v never crosses zero on a circular orbit about a point mass.</remarks>
public class ImpulseManeuverTargetTests
{
    private const string Field = "Data/SolarSystem/EGM2008_to70_TideFree";
    private const double Deg = Astrodynamics.Constants.Deg2Rad;
    private const double TwoPi = 2.0 * System.Math.PI;

    // Twice the worst of the runs of this class
    private const double ApsisRelative = 8.0e-15;
    private const double PlaneRadians = 7.5e-11;
    private const double RendezvousRelative = 3.5e-10;
    private const double DeltaVMetersPerSecond = 1.2e-12;

    private readonly ITestOutputHelper _output;

    public ImpulseManeuverTargetTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static TimeSystem.Time Start => new(new DateTime(2025, 3, 1), TimeScale.TDB);

    private readonly record struct Orbit(string Center, double A, double E, double I, double Node, double Argument, double Anomaly);

    private readonly record struct Burn(Orbit Orbit, double Mu, double Seconds, Vector3 Position, Vector3 Before, Vector3 After);

    private static readonly (string Center, double Radius)[] Regimes =
        [("Earth", 6928137.0), ("Earth", 26560000.0), ("Earth", 42164000.0), ("Moon", 1937400.0), ("Mars", 3796190.0)];

    private static readonly double[] Eccentricities = [0.0, 1e-5, 1e-4, 5e-4, 1e-3, 2e-3, 5e-3, 1e-2, 0.05, 0.2, 0.5, 0.8];

    // Every combination of a regime and an eccentricity, the inclination and the angles turning with it
    private static IEnumerable<Orbit> Orbits()
    {
        double[] inclinations = [0.0, 63.4349, 90.0, 28.5, 150.0, 0.1, 180.0];
        (double Node, double Argument, double Anomaly)[] angles = [(0.0, 0.0, 0.0), (1.0, 1.5, 95.0), (4.0, 3.3, 181.0), (5.5, 5.0, 300.0)];
        int k = 0;
        foreach (var (center, radius) in Regimes)
        foreach (double e in Eccentricities)
        {
            var (node, argument, anomaly) = angles[k % angles.Length];
            yield return new Orbit(center, e > 0.01 ? radius / (1.0 - e) : radius, e, inclinations[k % inclinations.Length] * Deg, node, argument, anomaly * Deg);
            k++;
        }
    }

    private static CelestialBody Center(string name) => name switch
    {
        "Earth" => new CelestialBody(399, Frames.Frame.ICRF, Start, new GeopotentialModelParameters(Field, 10)),
        "Moon" => new CelestialBody(301, Frames.Frame.ICRF, Start),
        _ => new CelestialBody(new NaifObject(499, "MARS"), Frames.Frame.ICRF, Start)
    };

    private static double Period(double mu, double a) => TwoPi * System.Math.Sqrt(a * a * a / mu);

    // The burns of the runs, over 2.2 periods; those that do not burn are left out
    private List<Burn> Run(string integrator, Func<Orbit, CelestialBody, ImpulseManeuver> maneuver)
    {
        var burns = new List<Burn>();
        foreach (var orbit in Orbits())
        {
            var body = Center(orbit.Center);
            double period = Period(body.GM, orbit.A);
            var spacecraft = new Spacecraft(-1069, "Target", 500.0,
                new KeplerianElements(orbit.A, orbit.E, orbit.I, orbit.Node, orbit.Argument, orbit.Anomaly, body, Start, Frames.Frame.ICRF));
            var tank = spacecraft.AddFuelTank(new FuelTank("ft", 1e7, 1e7));
            spacecraft.AddEngine(new Engine("eng", 3200.0, 5000.0, tank));
            spacecraft.SetManeuvers(maneuver(orbit, body));
            var solution = spacecraft.Propagate(new Window(Start, TimeSpan.FromSeconds(2.2 * period)), new PropagationOptions
            {
                Integrator = integrator == "RK78" ? RK78IntegratorOptions.Default : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(System.Math.Ceiling(period / 1200.0)) }
            });
            if (solution.Maneuvers.Count == 0) continue;
            var executed = solution.Maneuvers[0];
            var after = solution.GetStateVector(executed.Epoch);
            burns.Add(new Burn(orbit, body.GM, (executed.Epoch - Start).TotalSeconds, after.Position, after.Velocity - executed.DeltaV, after.Velocity));
        }

        return burns;
    }

    private static double SemiMajorAxis(double mu, in Vector3 r, in Vector3 v) => 1.0 / (2.0 / r.Magnitude() - v.Dot(v) / mu);

    private static double Angle(in Vector3 a, in Vector3 b) => System.Math.Atan2(a.Cross(b).Magnitude(), a.Dot(b));

    private static Vector3 Normal(double inclination, double node) => new(System.Math.Sin(node) * System.Math.Sin(inclination),
        -System.Math.Cos(node) * System.Math.Sin(inclination), System.Math.Cos(inclination));

    private double Report(string name, IEnumerable<(Burn Burn, double Miss)> misses)
    {
        var worst = misses.MaxBy(m => double.IsNaN(m.Miss) ? double.PositiveInfinity : m.Miss);
        _output.WriteLine($"MEASURE targets {name}: worst {worst.Miss:E2} at {worst.Burn.Orbit}");
        return worst.Miss;
    }

    /// <summary>The apsis opposite to the burn, 2a − r with a by vis-viva, is the target, above or below, and the plane is kept.</summary>
    [Theory]
    [InlineData("RK78", true, 1.3)]
    [InlineData("RK78", true, 1.0001)]
    [InlineData("RK78", false, 1.0001)]
    [InlineData("RK78", false, 0.8)]
    [InlineData("VV", true, 1.01)]
    [InlineData("VV", false, 0.99)]
    public void ApsisHeight_IsTheTarget(string integrator, bool apogee, double factor)
    {
        double Target(Orbit o) => o.A * (apogee ? 1.0 + o.E : 1.0 - o.E) * factor;

        var burns = Run(integrator, (o, _) => apogee ? new ApogeeHeightManeuver(Target(o)) : new PerigeeHeightManeuver(Target(o)));

        Assert.True(burns.Count >= 58, $"{burns.Count} of 60 burns");
        double apsis = Report($"{(apogee ? "apogee" : "perigee")} ×{factor} {integrator}", burns.Select(b =>
            (b, System.Math.Abs((2.0 * SemiMajorAxis(b.Mu, b.Position, b.After) - b.Position.Magnitude()) / Target(b.Orbit) - 1.0))));
        double plane = Report("plane", burns.Select(b => (b, Angle(b.Position.Cross(b.Before), b.Position.Cross(b.After)))));
        Assert.True(apsis <= ApsisRelative, $"apsis {apsis:E3}");
        Assert.True(plane <= PlaneRadians, $"plane {plane:E3} rad");
    }

    /// <summary>
    /// The plane after the burn is the target plane, and the size of the orbit is unchanged. Velocity-Verlet burns after the
    /// node, at the end of its step: the position keeps off the target plane by the sine of the angle flown since, times that of
    /// the relative inclination, which bounds the angle of the planes.
    /// </summary>
    [Theory]
    [InlineData("RK78", 1e-3, 0.0)]
    [InlineData("RK78", 5.0, 3.0)]
    [InlineData("RK78", 40.0, 30.0)]
    [InlineData("VV", 5.0, 3.0)]
    public void PlaneAlignment_IsTheTargetPlane(string integrator, double inclinationChange, double nodeChange)
    {
        (double I, double Node) Target(Orbit o) => (o.I > 2.0 ? o.I - inclinationChange * Deg : o.I + inclinationChange * Deg, o.Node + nodeChange * Deg);

        var burns = Run(integrator, (o, b) =>
        {
            var (i, node) = Target(o);
            return new PlaneAlignmentManeuver(new KeplerianElements(o.A, o.E, i, node, o.Argument, 0.0, b, Start, Frames.Frame.ICRF));
        });

        Assert.Equal(60, burns.Count);
        double plane = Report($"plane {inclinationChange}° {nodeChange}° {integrator}", burns.Select(b =>
        {
            var (i, node) = Target(b.Orbit);
            var normal = Normal(i, node);
            // The angle of the position to the target plane: no plane that holds the position is nearer
            double unreachable = System.Math.Abs(System.Math.Asin(b.Position.Dot(normal) / b.Position.Magnitude()));
            return (b, System.Math.Abs(Angle(b.Position.Cross(b.After), normal) - (integrator == "RK78" ? 0.0 : unreachable)));
        }));
        double size = Report("size", burns.Select(b => (b, System.Math.Abs(SemiMajorAxis(b.Mu, b.Position, b.After) / SemiMajorAxis(b.Mu, b.Position, b.Before) - 1.0))));
        Assert.True(plane <= (integrator == "RK78" ? PlaneRadians : 7.5e-7), $"plane {plane:E3} rad");
        Assert.True(size <= ApsisRelative, $"size {size:E3}");
    }

    // The two-body motion from a state, by Kepler's equation in the change of eccentric anomaly
    private static Vector3 Kepler(double mu, in Vector3 r, in Vector3 v, double seconds)
    {
        double a = SemiMajorAxis(mu, r, v);
        double n = System.Math.Sqrt(mu / (a * a * a));
        double r0 = r.Magnitude();
        double s = r.Dot(v) / System.Math.Sqrt(mu * a);
        double c = 1.0 - r0 / a;
        double mean = n * seconds;
        double x = mean;
        for (int k = 0; k < 60; k++)
        {
            x -= (x - c * System.Math.Sin(x) + s * (1.0 - System.Math.Cos(x)) - mean) / (1.0 - c * System.Math.Cos(x) + s * System.Math.Sin(x));
        }

        return r * (1.0 - a / r0 * (1.0 - System.Math.Cos(x))) + v * (seconds + (System.Math.Sin(x) - x) / n);
    }

    /// <summary>
    /// The phasing toward a true longitude: a virtual target on the orbit at the burn, that longitude ahead, is where the
    /// spacecraft is after N revolutions of its new orbit, both in two-body motion. Not checked on the retrograde equatorial
    /// orbits (i = 180°), where the node a true longitude is counted from is undefined.
    /// </summary>
    [Theory]
    [InlineData(0.1, 2)]
    [InlineData(1.0, 3)]
    [InlineData(5.9, 2)]
    public void Phasing_MeetsItsTarget(double ahead, int revolutions)
    {
        double Longitude(Orbit o) => o.Node + o.Argument + ahead;

        var burns = Run("RK78", (o, _) => new PhasingManeuver(Longitude(o), (uint)revolutions));

        Assert.True(burns.Count >= 58, $"{burns.Count} of 60 burns");
        // The node of an orbit at i = 180° is undefined, and the true longitude with it: these orbits are left out
        var defined = burns.Where(b => b.Orbit.I < 3.14).ToList();
        Assert.True(defined.Count >= 50, $"{defined.Count} orbits checked");
        double distance = Report($"phasing {ahead} N = {revolutions}, {defined.Count} orbits", defined.Select(b =>
        {
            // The longitude of the burn, Ω + the argument of latitude
            var h = b.Position.Cross(b.Before);
            var w = h * (1.0 / h.Magnitude());
            // On the equator itself the node is the x axis
            var node = new Vector3(-h.Y, h.X, 0.0);
            node = node.Magnitude() > 0.0 ? node * (1.0 / node.Magnitude()) : new Vector3(1.0, 0.0, 0.0);
            double longitude = System.Math.Atan2(node.Y, node.X) + System.Math.Atan2(b.Position.Dot(w.Cross(node)), b.Position.Dot(node));
            double turn = Longitude(b.Orbit) - longitude;
            // The conic of the state in the direction of the target
            var u = b.Position * (1.0 / b.Position.Magnitude());
            var direction = u * System.Math.Cos(turn) + w.Cross(u) * System.Math.Sin(turn);
            var e = b.Before.Cross(h) * (1.0 / b.Mu) - u;
            double p = h.Dot(h) / b.Mu;
            var position = direction * (p / (1.0 + e.Dot(direction)));
            var velocity = w.Cross(e + direction) * System.Math.Sqrt(b.Mu / p);
            double flight = revolutions * Period(b.Mu, SemiMajorAxis(b.Mu, b.Position, b.After)) % Period(b.Mu, SemiMajorAxis(b.Mu, b.Position, b.Before));
            return (b, (Kepler(b.Mu, position, velocity, flight) - b.Position).Magnitude() / b.Position.Magnitude());
        }));
        Assert.True(distance <= RendezvousRelative, $"rendezvous {distance:E3}");
    }

    /// <summary>
    /// The burn of a date gives its components on the radial, transverse and normal axes of the state, at its date with RK7(8)
    /// and within the step after it with Velocity-Verlet.
    /// </summary>
    [Theory]
    [InlineData("RK78", 0.3)]
    [InlineData("RK78", 0.9)]
    [InlineData("VV", 0.3)]
    public void DatedDeltaV_IsGivenAtItsDate(string integrator, double fraction)
    {
        double Date(Orbit o) => System.Math.Round(fraction * Period(Center(o.Center).GM, o.A));

        var burns = Run(integrator, (o, _) => new DeltaVManeuver(Start.AddSeconds(Date(o)), new Vector3(3.0, -20.0, 2.0), DeltaVAxes.Rtn));

        Assert.Equal(60, burns.Count);
        double error = Report($"dated ΔV {integrator}", burns.Select(b =>
        {
            var h = b.Position.Cross(b.Before);
            var u = b.Position * (1.0 / b.Position.Magnitude());
            var w = h * (1.0 / h.Magnitude());
            return (b, (b.After - b.Before - (u * 3.0 + w.Cross(u) * -20.0 + w * 2.0)).Magnitude());
        }));
        Assert.True(error <= DeltaVMetersPerSecond, $"ΔV {error:E3} m/s");
        Assert.All(burns, b => Assert.InRange(b.Seconds - Date(b.Orbit), -1.5e-7,
            integrator == "RK78" ? 1.5e-7 : System.Math.Ceiling(Period(b.Mu, b.Orbit.A) / 1200.0) + 1.5e-7));
    }
}
