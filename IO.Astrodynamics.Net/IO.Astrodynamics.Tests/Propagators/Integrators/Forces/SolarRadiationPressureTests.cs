using System;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using CelestialBody = IO.Astrodynamics.Body.CelestialBody;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators.Integrators.Forces;

public class SolarRadiationPressureTests
{
    private readonly ITestOutputHelper _output;

    public SolarRadiationPressureTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    [Fact]
    public void ComputeAcceleration()
    {
        var earth = new CelestialBody(399, new GeopotentialModelParameters(Path.Combine(Constants.SolarSystemKernelPath.ToString(), "EGM2008_to70_TideFree")));
        Clock clk = new Clock("My clock", 256);
        Spacecraft spc = new Spacecraft(-1001, "MySpacecraft", 100.0, new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF), 10000.0,
            clk);
        SolarRadiationPressure solarRadiationPressure = new SolarRadiationPressure(spc, [earth]);

        StateVector parkingOrbit = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), earth, TimeSystem.Time.J2000Tdb,
            Frames.Frame.ICRF);
        var res = solarRadiationPressure.Apply(parkingOrbit);
        Assert.Equal(new Vector3(-8.456677063948622E-09, 4.237795744348693E-08, 1.8372880484798083E-08), res, TestHelpers.VectorComparer);
    }

    /// <summary>
    /// The acceleration is the cannonball's with the nominal solar luminosity of IAU 2015 Resolution B3, 3.828e26 W:
    /// a = L / (4π c d²) Cr (A/m) ρ̂, written here from the nominal values, at the initial state of R4 (GEO, 2021-03-20
    /// 12:00 TDB, sunlit; no occulting body), so a flux of 1361.17 W/m² at 1 au, IAU 2015 B3's nominal total solar
    /// irradiance of 1361 W/m², not the 1367 W/m² of Orekit's and GMAT's defaults, 0.43 % larger (#969).
    /// </summary>
    /// <remarks>
    /// The bound of 1e-12 is not a record of noise (3.1e-16 on Linux, the rounding of a few operations): it tells the
    /// nominal luminosity from any other constant a library might hold, 4.3e-3 apart for the 1367 W/m² of #969.
    /// </remarks>
    [Fact]
    public void Acceleration_IsTheClosedFormOfTheNominalSolarLuminosity()
    {
        const double luminosity = 3.828e26; // W, IAU 2015 Resolution B3
        const double speedOfLight = 299792458.0; // m/s
        const double astronomicalUnit = 149597870700.0; // m, IAU 2012 Resolution B2
        const double mass = 100.0, area = 10.0, cr = 1.5;
        var epoch = new TimeSystem.Time(2021, 3, 20, 12, 0, 0, TimeScale.TDB);
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, epoch);
        var state = new StateVector(new Vector3(36507910.72789326, 21077844.06044936, 18393.893573089175),
            new Vector3(-1537.638129248968, 2663.266349417397, 2.3241389227228653), earth, epoch, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1969, "SRP969", mass, state, 1000.0, new Clock("srp969", 65536), area, 2.2, null,
            cr);
        var srp = new SolarRadiationPressure(spacecraft, Array.Empty<CelestialBody>());

        var acceleration = srp.Apply(state);

        var sun = new CelestialBody(Stars.Sun).GetEphemeris(epoch, earth, Frames.Frame.ICRF, Aberration.None).Position;
        var rho = state.Position - sun;
        double d = rho.Magnitude();
        var expected = rho / d * (luminosity / (4.0 * System.Math.PI * speedOfLight * d * d) * cr * area / mass);
        double relative = (acceleration - expected).Magnitude() / expected.Magnitude();
        double fluxAtOneAu = acceleration.Magnitude() * mass / (cr * area) * speedOfLight * (d / astronomicalUnit) *
                             (d / astronomicalUnit);
        _output.WriteLine($"MEASURE relative {relative:E3}, flux at 1 au {fluxAtOneAu:R} W/m2");

        Assert.True(relative < 1e-12, $"relative difference {relative:E3}");
        Assert.InRange(fluxAtOneAu, 1360.5, 1361.5);
    }

    [Fact]
    public void ComputeAccelerationWithCr()
    {
        // Cr = 1.8 should scale the SRP by 1.8x compared to Cr = 1.0
        var earth = new CelestialBody(399, new GeopotentialModelParameters(Path.Combine(Constants.SolarSystemKernelPath.ToString(), "EGM2008_to70_TideFree")));
        Clock clk = new Clock("My clock", 256);
        Spacecraft spc = new Spacecraft(-1001, "MySpacecraft", 100.0, new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF), 10000.0,
            clk,
            solarRadiationCoefficient: 1.8);
        SolarRadiationPressure solarRadiationPressure = new SolarRadiationPressure(spc, [earth]);

        StateVector parkingOrbit = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), earth, TimeSystem.Time.J2000Tdb,
            Frames.Frame.ICRF);
        var res = solarRadiationPressure.Apply(parkingOrbit);

        // Expected = base result * 1.8
        var expected = new Vector3(-8.456677063948622E-09 * 1.8, 4.237795744348693E-08 * 1.8, 1.8372880484798083E-08 * 1.8);
        Assert.Equal(expected, res, TestHelpers.VectorComparer);
    }

    [Fact]
    public void ComputeAccelerationWithDynamicMass()
    {
        // Spacecraft with fuel tank — GetTotalMass() = dry mass + fuel = 100 + 50 = 150 kg
        // areaMassRatio = 1.0 / 150 instead of 1.0 / 100
        // So result should be 100/150 = 2/3 of the base result
        var earth = new CelestialBody(399, new GeopotentialModelParameters(Path.Combine(Constants.SolarSystemKernelPath.ToString(), "EGM2008_to70_TideFree")));
        Clock clk = new Clock("My clock", 256);
        Spacecraft spc = new Spacecraft(-1001, "MySpacecraft", 100.0, new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF), 10000.0,
            clk);
        var fuelTank = new FuelTank("tank1", 100.0, 50.0, "model1", "sn001");
        spc.AddFuelTank(fuelTank);

        SolarRadiationPressure solarRadiationPressure = new SolarRadiationPressure(spc, [earth]);

        StateVector parkingOrbit = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), earth, TimeSystem.Time.J2000Tdb,
            Frames.Frame.ICRF);
        var res = solarRadiationPressure.Apply(parkingOrbit);

        // Expected = base result * (100/150)
        double ratio = 100.0 / 150.0;
        var expected = new Vector3(-8.456677063948622E-09 * ratio, 4.237795744348693E-08 * ratio, 1.8372880484798083E-08 * ratio);
        Assert.Equal(expected, res, TestHelpers.VectorComparer);
    }

    [Fact]
    public void ConstructorThrowsOnNullSpacecraft()
    {
        var earth = new CelestialBody(399);
        Assert.Throws<ArgumentNullException>(() => new SolarRadiationPressure(null, [earth]));
    }

    [Fact]
    public void ConstructorThrowsOnNullOccultingBodies()
    {
        var earth = new CelestialBody(399);
        Clock clk = new Clock("My clock", 256);
        Spacecraft spc = new Spacecraft(-1001, "MySpacecraft", 100.0, new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF), 10000.0,
            clk);
        Assert.Throws<ArgumentNullException>(() => new SolarRadiationPressure(spc, null));
    }

    private static readonly TimeSystem.Time SunlitEpoch = new(2021, 3, 20, 12, 0, 0, TimeScale.TDB);

    private static (CelestialBody Earth, Spacecraft Spacecraft, StateVector State) SunlitLeo()
    {
        // Near the March equinox the Sun is close to +X of ICRF: a LEO state on +X is in sunlight.
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, SunlitEpoch);
        var state = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), earth,
            SunlitEpoch, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1001, "MySpacecraft", 100.0, state, 10000.0, new Clock("My clock", 256), 10.0,
            2.2, null, 1.5);
        return (earth, spacecraft, state);
    }

    [Fact]
    public void Apply_SunAmongOccultingBodies_IsIgnored()
    {
        // Arrange (#356: the Sun used to eclipse itself, and the acceleration was exactly zero)
        var (earth, spacecraft, state) = SunlitLeo();
        var withoutSun = new SolarRadiationPressure(spacecraft, [earth]);
        var withSun = new SolarRadiationPressure(spacecraft, [earth, new CelestialBody(Stars.Sun)]);

        // Act
        var expected = withoutSun.Apply(state);
        var actual = withSun.Apply(state);

        // Assert
        Assert.True(expected.Magnitude() > 6e-7, $"SRP {expected.Magnitude():E3} m/s² in sunlight");
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Apply_SunAsOnlyOccultingBody_GivesTheUnshadowedAcceleration()
    {
        // Arrange
        var (_, spacecraft, state) = SunlitLeo();
        var unshadowed = new SolarRadiationPressure(spacecraft, Array.Empty<CelestialBody>());
        var sunOnly = new SolarRadiationPressure(spacecraft, [new CelestialBody(Stars.Sun)]);

        // Act & Assert
        Assert.NotEqual(Vector3.Zero, unshadowed.Apply(state));
        Assert.Equal(unshadowed.Apply(state), sunOnly.Apply(state));
    }

    [Fact]
    public void Propagator_SunInTheBodies_AppliesSolarRadiationPressure()
    {
        // Arrange: the force the propagator builds from Earth, Moon and Sun, and the same force built without the Sun
        var (earth, spacecraft, state) = SunlitLeo();
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, SunlitEpoch);
        var sun = new CelestialBody(Stars.Sun);
        var propagator = new CentralBodyPropagator(new Window(SunlitEpoch, SunlitEpoch.AddHours(1.0)), spacecraft, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10 }, ThirdBodies = new CelestialItem[] { earth, moon, sun }, SolarRadiationPressure = true, CovariancePropagation = CovariancePropagationOptions.None });
        var built = ((Integrator)propagator.Integrator).Forces.OfType<SolarRadiationPressure>().Single();
        var expected = new SolarRadiationPressure(spacecraft, [earth, moon]);

        // Act
        var actual = built.Apply(state);

        // Assert: the propagator's force reads the Sun and the Moon from its ephemeris cache (Lagrange interpolation),
        // the direct one from SPICE, hence a tolerance instead of bit equality
        var reference = expected.Apply(state);
        Assert.True(actual.Magnitude() > 6e-7, $"SRP {actual.Magnitude():E3} m/s² in sunlight");
        Assert.True((actual - reference).Magnitude() < 1e-12 * reference.Magnitude(),
            $"propagator SRP {actual}, direct SRP {reference}");
    }

    [Fact]
    public void Propagation_WithSolarRadiationPressure_DiffersFromWithout()
    {
        // Arrange: 3 h of LEO with Earth, Moon and Sun, A/m = 0.1 m²/kg, Cr = 1.5, so |a| ≈ 6.9e-7 m/s² in sunlight
        static Vector3 FinalPosition(bool includeSolarRadiationPressure)
        {
            var (earth, spacecraft, _) = SunlitLeo();
            var moon = new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, SunlitEpoch);
            var sun = new CelestialBody(Stars.Sun);
            var solution = spacecraft.Propagate(new Window(SunlitEpoch, SunlitEpoch.AddHours(3.0)), new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 }, ThirdBodies = new CelestialItem[] { earth, moon, sun }, SolarRadiationPressure = includeSolarRadiationPressure, CovariancePropagation = CovariancePropagationOptions.None });
            return solution.GetStateVector(solution.Window.EndDate).Position;
        }

        // Act
        double difference = (FinalPosition(true) - FinalPosition(false)).Magnitude();
        _output.WriteLine($"Final position difference with and without SRP: {difference:F3} m");

        // Assert: a t² / 2 is about 40 m over 3 h; eclipses and orbital dynamics change it by a factor of a few, not
        // by orders of magnitude. Before the fix of #356 the two propagations were identical.
        Assert.InRange(difference, 1.0, 1000.0);
    }
}
