// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Tests.Propagators.Integrators.Forces.Partials;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Atmosphere;

/// <summary>
/// The thermosphere of <see cref="MarsStandardAtmosphere"/> (#431): the global-mean thermosphere of Stewart (1987) in the
/// closed form of Mars-GRAM (NASA TM-108509, subroutine THERMOS, and NASA TM-108513, regressions (2.1) to (2.4)), its
/// junction with the isothermal layer and its solar input.
/// </summary>
public class MarsThermosphereTests
{
    private readonly ITestOutputHelper _output;

    public MarsThermosphereTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static double Density(MarsStandardAtmosphere model, double altitude) =>
        model.GetDensity(AtmosphericContext.FromAltitude(altitude));

    private static MarsStandardAtmosphere Model(double f107, double distanceAu) =>
        new(f107, distanceAu * IO.Astrodynamics.Constants.AU);

    // The corners and the centre of the domain of the solar input: F10.7 at 1 AU (sfu), heliocentric distance (AU)
    public static TheoryData<double, double> SolarInputs => new()
    {
        { 0.1, 1.38 }, { 0.1, 1.67 }, { 130.0, 1.52366231 }, { 1000.0, 1.38 }, { 1000.0, 1.67 }
    };

    // The density of the thermosphere by quadrature of the hydrostatic equation of each species from the base, at 40
    // digits, independently of the closed form of THERMOS (tools/mars_thermosphere_reference/hydrostatic.py, mpmath):
    // F10.7 at 1 AU (sfu), heliocentric distance (AU), altitude (m), density (kg/m³)
    public static TheoryData<double, double, double, double> HydrostaticReference => new()
    {
        { 70.0, 1.38, 150e3, 4.122949517385148e-10 },
        { 70.0, 1.38, 200e3, 5.0171748761647268e-12 },
        { 70.0, 1.38, 300e3, 4.5933537642380293e-14 },
        { 70.0, 1.38, 500e3, 1.1894497492855236e-15 },
        { 70.0, 1.38, 1000e3, 1.3747648526206763e-16 },
        { 70.0, 1.52366231, 150e3, 1.9282340826605069e-10 },
        { 70.0, 1.52366231, 200e3, 2.5452241958918184e-12 },
        { 70.0, 1.52366231, 300e3, 3.0997073845104301e-14 },
        { 70.0, 1.52366231, 500e3, 1.0292638261156243e-15 },
        { 70.0, 1.52366231, 1000e3, 1.298138501072269e-16 },
        { 70.0, 1.67, 150e3, 8.9540003107890231e-11 },
        { 70.0, 1.67, 200e3, 1.3570538418319409e-12 },
        { 70.0, 1.67, 300e3, 2.1471964087867909e-14 },
        { 70.0, 1.67, 500e3, 9.13556931708088e-16 },
        { 70.0, 1.67, 1000e3, 1.2392718242683228e-16 },
        { 130.0, 1.38, 150e3, 4.6246431622128729e-10 },
        { 130.0, 1.38, 200e3, 8.7414056027447003e-12 },
        { 130.0, 1.38, 300e3, 8.5739732864667946e-14 },
        { 130.0, 1.38, 500e3, 1.8237739040798893e-15 },
        { 130.0, 1.38, 1000e3, 1.6837790862724529e-16 },
        { 130.0, 1.52366231, 150e3, 2.2746949681235134e-10 },
        { 130.0, 1.52366231, 200e3, 4.2721488208267904e-12 },
        { 130.0, 1.52366231, 300e3, 5.4219833209693514e-14 },
        { 130.0, 1.52366231, 500e3, 1.4228283563021229e-15 },
        { 130.0, 1.52366231, 1000e3, 1.4895165834999777e-16 },
        { 130.0, 1.67, 150e3, 1.0994659140949224e-10 },
        { 130.0, 1.67, 200e3, 2.156467996809285e-12 },
        { 130.0, 1.67, 300e3, 3.5466400067847816e-14 },
        { 130.0, 1.67, 500e3, 1.1761968749523611e-15 },
        { 130.0, 1.67, 1000e3, 1.363278555759676e-16 },
        { 200.0, 1.38, 150e3, 5.0906363209866059e-10 },
        { 200.0, 1.38, 200e3, 1.4398252923745991e-11 },
        { 200.0, 1.38, 300e3, 1.5592982127270658e-13 },
        { 200.0, 1.38, 500e3, 3.179589784205441e-15 },
        { 200.0, 1.38, 1000e3, 2.3525801824092473e-16 },
        { 200.0, 1.52366231, 150e3, 2.637224370565726e-10 },
        { 200.0, 1.52366231, 200e3, 7.017376690626441e-12 },
        { 200.0, 1.52366231, 300e3, 9.294741165846197e-14 },
        { 200.0, 1.52366231, 500e3, 2.1735287527457704e-15 },
        { 200.0, 1.52366231, 1000e3, 1.8959353535549312e-16 },
        { 200.0, 1.67, 150e3, 1.3302737944360316e-10 },
        { 200.0, 1.67, 200e3, 3.4505116392615986e-12 },
        { 200.0, 1.67, 300e3, 5.8107142164951774e-14 },
        { 200.0, 1.67, 500e3, 1.6289167960443492e-15 },
        { 200.0, 1.67, 1000e3, 1.6170944960394137e-16 },
        { 1000.0, 1.38, 150e3, 6.169339441207607e-10 },
        { 1000.0, 1.38, 200e3, 1.0097242044147219e-10 },
        { 1000.0, 1.38, 300e3, 6.5563543690737755e-12 },
        { 1000.0, 1.38, 500e3, 1.6747043698221424e-13 },
        { 1000.0, 1.38, 1000e3, 4.8739219893520501e-15 },
        { 1000.0, 1.52366231, 150e3, 4.4901888527973747e-10 },
        { 1000.0, 1.52366231, 200e3, 6.4497867200865749e-11 },
        { 1000.0, 1.52366231, 300e3, 3.2524385321291345e-12 },
        { 1000.0, 1.52366231, 500e3, 8.3275931616997814e-14 },
        { 1000.0, 1.52366231, 1000e3, 2.6954941640052994e-15 },
        { 1000.0, 1.67, 150e3, 3.0495989033106987e-10 },
        { 1000.0, 1.67, 200e3, 3.8925216546432304e-11 },
        { 1000.0, 1.67, 300e3, 1.5877399621879477e-12 },
        { 1000.0, 1.67, 500e3, 4.5144106339315191e-14 },
        { 1000.0, 1.67, 1000e3, 1.6648192838062921e-15 }
    };

    [Theory]
    [MemberData(nameof(HydrostaticReference))]
    public void Thermosphere_MatchesTheHydrostaticQuadrature(double f107, double distanceAu, double altitude,
        double expected)
    {
        // Arrange
        var model = Model(f107, distanceAu);

        // Act: the thermosphere itself, at altitudes some of which lie in the transition at perihelion
        double density = model.Thermosphere.Evaluate(altitude).Density;

        // Assert: the closed form against the quadrature, within 2.0e-15 on Linux (2026-12-04), the rounding of the
        // exponentials; 1e-14 leaves the other platforms' rounding of Exp and Log a margin of 5
        double relative = System.Math.Abs(density / expected - 1.0);
        _output.WriteLine($"F10.7 {f107}, R {distanceAu} AU, {altitude / 1000.0} km: ρ {density:E6}, relative {relative:E2}");
        Assert.True(relative < 1e-14, $"{relative:E2}");
    }

    [Theory]
    [MemberData(nameof(SolarInputs))]
    public void Parameters_AreTheRegressionsOfTm108513(double f107, double distanceAu)
    {
        // Arrange: the regressions (2.1) to (2.4) on the flux at Mars, F10.7 / R², and on R
        double flux = f107 / (distanceAu * distanceAu);

        // Act
        var thermosphere = Model(f107, distanceAu).Thermosphere;

        // Assert
        Assert.Equal(156.3 + 0.9427 * flux, thermosphere.ExosphericTemperature, 12);
        Assert.Equal(113.7 + 0.5791 * flux, thermosphere.BaseTemperature, 12);
        Assert.Equal((197.94 - 49.058 * distanceAu) * 1e3, thermosphere.BaseAltitude, 9);
        Assert.Equal((8.38 + 0.09725 * flux) * 1e3, thermosphere.Scale, 9);
    }

    [Fact]
    public void Thermosphere_AgainstTheMarsGramSample()
    {
        // Arrange: record 200 of the sample output of the Mars-GRAM 2021 user guide (NASA/TM-20210023957), 399.9 km
        // above the reference ellipsoid, 81.7° N, local time 11.8 h: its exospheric temperature 175.2 K, the temperature
        // 136.5 K and the height 118.445 km of the base and the radius of the ellipsoid 3376.6 km, all printed; the scale
        // of the temperature profile, not printed, by the regression (2.4) at the printed F10.7 at Mars, 30.9, times the
        // latitude factor 1.14 − 0.18 cos φ of Mars-GRAM 3.4 (TM-108513, subroutine Thermpar)
        double scale = (8.38 + 0.09725 * 30.9) * 1e3 * (1.14 - 0.18 * System.Math.Cos(81.7 * IO.Astrodynamics.Constants.Deg2Rad));
        var thermosphere = new MarsThermosphere(175.2, 136.5, 118.445e3, scale, 3376.6e3);
        const double altitude = 399.9e3;

        // Act
        double density = thermosphere.Evaluate(altitude).Density;
        double oxygen = thermosphere.NumberDensity(5, altitude);
        double helium = thermosphere.NumberDensity(6, altitude);
        double hydrogen = thermosphere.NumberDensity(8, altitude);

        // Assert: Mars-GRAM 2021 is a modified Stewart-type model (latitude and local-time terms, its own base
        // composition), so this is not a reference of the closed form but a check of its structure: against Mars-GRAM's
        // average density 2.6253e-15 kg/m³, O 2.6558e10, He 2.2448e11, H 1.8910e11 m⁻³, the closed form gives the ratios
        // 0.822, 0.764, 0.840 and 0.860, measured (2026-12-04, also by an independent mpmath transcription), kept within
        // 0.01; a change of the closed form that moves one of them by more is a change of the model
        _output.WriteLine($"ρ {density / 2.6253e-15:F4}, O {oxygen / 2.6558e10:F4}, He {helium / 2.2448e11:F4}, " +
                          $"H {hydrogen / 1.8910e11:F4}");
        Assert.Equal(0.822, density / 2.6253e-15, 0.01);
        Assert.Equal(0.764, oxygen / 2.6558e10, 0.01);
        Assert.Equal(0.840, helium / 2.2448e11, 0.01);
        Assert.Equal(0.860, hydrogen / 1.8910e11, 0.01);
    }

    [Theory]
    [MemberData(nameof(SolarInputs))]
    public void BelowTheBase_TheModelDoesNotDependOnTheSolarInput(double f107, double distanceAu)
    {
        // Arrange
        var model = Model(f107, distanceAu);
        var reference = new MarsStandardAtmosphere();
        double top = System.Math.Min(model.ThermosphereBase, reference.ThermosphereBase);

        // Act and assert: every 100 m from −1 km to the lower of the two bases, the same doubles
        for (double altitude = -1000.0; altitude < top; altitude += 100.0)
        {
            var context = AtmosphericContext.FromAltitude(altitude);
            Assert.Equal(reference.GetDensity(context), model.GetDensity(context));
            Assert.Equal(reference.GetPressure(context), model.GetPressure(context));
            Assert.Equal(reference.GetTemperature(context), model.GetTemperature(context));
        }
    }

    [Theory]
    [MemberData(nameof(SolarInputs))]
    public void AboveTheTransition_TheModelIsTheThermosphere(double f107, double distanceAu)
    {
        // Arrange
        var model = Model(f107, distanceAu);
        double end = model.ThermosphereBase + MarsStandardAtmosphere.ThermosphereTransitionWidth;

        // Act and assert: the density, the pressure (kPa) and the temperature (°C) of the thermosphere, the same doubles
        foreach (double altitude in new[] { end, end + 1.0, 200e3, 400e3, 1000e3, 1e7 })
        {
            var expected = model.Thermosphere.Evaluate(altitude);
            var atmosphere = model.GetAtmosphere(AtmosphericContext.FromAltitude(altitude));
            Assert.Equal(expected.Density, atmosphere.Density);
            Assert.Equal(expected.Pressure * 1e-3, atmosphere.Pressure);
            Assert.Equal(expected.Temperature - IO.Astrodynamics.Constants.ZeroCelsiusInKelvin, atmosphere.Temperature);
        }
    }

    [Theory]
    [MemberData(nameof(SolarInputs))]
    public void Density_IsPositiveFiniteAndDecreasing_ToTenThousandKilometres(double f107, double distanceAu)
    {
        // Arrange: every 10 m from 100 km to 10 000 km, through the base and the transition (#431: the layer is 1.4 to 10
        // times the thermosphere at the base, and falls below it in the transition for extreme solar inputs)
        var model = Model(f107, distanceAu);

        // Act and assert
        double previous = double.PositiveInfinity;
        for (int k = 10_000; k <= 1_000_000; k++)
        {
            double altitude = 10.0 * k;
            var atmosphere = model.GetAtmosphere(AtmosphericContext.FromAltitude(altitude));
            Assert.True(double.IsFinite(atmosphere.Density) && atmosphere.Density > 0.0,
                $"{altitude} m: density {atmosphere.Density}");
            Assert.True(atmosphere.Pressure > 0.0 && atmosphere.Temperature + IO.Astrodynamics.Constants.ZeroCelsiusInKelvin > 0.0,
                $"{altitude} m: pressure {atmosphere.Pressure}, temperature {atmosphere.Temperature}");
            Assert.True(atmosphere.Density < previous, $"{altitude} m: {atmosphere.Density} after {previous}");
            previous = atmosphere.Density;
        }

        // At great altitude the light gases keep a positive, finite limit, without overflow
        foreach (double altitude in new[] { 1e12, 1e300 })
        {
            double density = Density(model, altitude);
            Assert.True(double.IsFinite(density) && density > 0.0, $"{altitude} m: {density}");
        }
    }

    [Theory]
    [MemberData(nameof(SolarInputs))]
    public void Derivative_InTheTransitionAndTheThermosphere_MatchesRidders(double f107, double distanceAu)
    {
        // Arrange
        var model = Model(f107, distanceAu);
        var derivative = (IAltitudeDensityDerivative)model;
        double baseAltitude = model.ThermosphereBase;

        foreach (double altitude in new[] { baseAltitude + 100.0, baseAltitude + 10e3, baseAltitude + 19.9e3, 200e3, 600e3 })
        {
            // Act
            double actual = derivative.GetDensityAltitudeDerivative(altitude);

            // Assert: Ridders' steps from 10 m, within the branch of the altitude; measured 6.1e-11 at most against a
            // reference error of 3.6e-11 at most (Linux, 2026-12-04), so the bound is the one of the other Mars branches
            // (StandardAtmosphereDerivativeTests), 1e-10, Ridders' own error dominating
            var (expected, error) = RiddersDerivative.Derivative(h => Density(model, h), altitude, 10.0);
            double relative = System.Math.Abs(actual - expected) / System.Math.Abs(expected);
            _output.WriteLine($"{altitude / 1000.0} km: dρ/dh {actual:E6}, relative {relative:E2}, reference " +
                              $"{System.Math.Abs(error / expected):E2}");
            Assert.True(System.Math.Abs(error / expected) < 1e-10, $"reference {error / expected:E2}");
            Assert.True(relative < 1e-10, $"{altitude} m: {relative:E2}");
        }
    }

    [Theory]
    [MemberData(nameof(SolarInputs))]
    public void Derivative_IsC1AtTheEndsOfTheTransition(double f107, double distanceAu)
    {
        // Arrange: the base of the thermosphere and the end of the transition, where the branch changes (#433, #431)
        var model = Model(f107, distanceAu);
        var derivative = (IAltitudeDensityDerivative)model;
        double Second(double h, double step) => (derivative.GetDensityAltitudeDerivative(h + step) -
                                                 derivative.GetDensityAltitudeDerivative(h - step)) / (2.0 * step);

        foreach (double end in new[]
                 {
                     model.ThermosphereBase, model.ThermosphereBase + MarsStandardAtmosphere.ThermosphereTransitionWidth
                 })
        {
            // Act: dρ/dh at the last double below the end and at the end; d²ρ/dh² by central differences over 2 mm
            // centred 2 mm below and 2 mm above the end
            double below = derivative.GetDensityAltitudeDerivative(System.Math.BitDecrement(end));
            double at = derivative.GetDensityAltitudeDerivative(end);
            double secondBelow = Second(end - 2e-3, 1e-3);
            double secondAbove = Second(end + 2e-3, 1e-3);

            // Assert: d²ρ/dh² agrees within 8.8e-6 at most (Linux, 2026-12-04), the change of d²ρ/dh² over the 4 mm
            // between the two differences; bound 2e-5
            _output.WriteLine($"{end / 1000.0} km: dρ/dh {below:E9} / {at:E9}, d²ρ/dh² {secondBelow:E6} / {secondAbove:E6}");
            Assert.True(System.Math.Abs(at / below - 1.0) < 1e-12, $"{end} m: {at / below - 1.0:E2}");
            Assert.True(System.Math.Abs(secondAbove / secondBelow - 1.0) < 2e-5, $"{end} m: {secondAbove / secondBelow - 1.0:E2}");
        }
    }

    [Fact]
    public void DefaultConstructor_TheDefaultSolarInput()
    {
        // Act
        var model = new MarsStandardAtmosphere();

        // Assert: F10.7 130 at 1 AU, Mars at its semi-major axis (NSSDC), so the base of the thermosphere at 123.19 km
        Assert.Equal(130.0, model.F107);
        Assert.Equal(1.52366231 * IO.Astrodynamics.Constants.AU, model.HeliocentricDistance);
        Assert.Equal((197.94 - 49.058 * 1.52366231) * 1e3, model.ThermosphereBase, 9);
    }

    [Theory]
    [InlineData(double.NaN, 1.5, "f107")]
    [InlineData(double.PositiveInfinity, 1.5, "f107")]
    [InlineData(0.0, 1.5, "f107")]
    [InlineData(-1.0, 1.5, "f107")]
    [InlineData(1000.0000001, 1.5, "f107")]
    [InlineData(130.0, double.NaN, "heliocentricDistance")]
    [InlineData(130.0, double.PositiveInfinity, "heliocentricDistance")]
    [InlineData(130.0, 1.3799, "heliocentricDistance")]
    [InlineData(130.0, 1.6701, "heliocentricDistance")]
    [InlineData(130.0, -1.5, "heliocentricDistance")]
    public void Constructor_RefusesASolarInputOutsideItsDomain(double f107, double distanceAu, string parameter)
    {
        // Act and assert
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => Model(f107, distanceAu));
        Assert.Equal(parameter, exception.ParamName);
    }

    [Fact]
    public void Constructor_AcceptsTheBoundsOfItsDomain()
    {
        // Act and assert
        Assert.Equal(1000.0, Model(1000.0, 1.38).F107);
        Assert.Equal(1.67 * IO.Astrodynamics.Constants.AU, Model(1e-300, 1.67).HeliocentricDistance);
    }

    [Fact]
    public void Comparer_ComparesTheSolarInput()
    {
        // Assert: two models of one solar input are equivalent, of another solar input not (#431)
        Assert.True(AtmosphericModelComparer.AreEquivalent(new MarsStandardAtmosphere(), Model(130.0, 1.52366231)));
        Assert.False(AtmosphericModelComparer.AreEquivalent(new MarsStandardAtmosphere(), Model(150.0, 1.52366231)));
        Assert.False(AtmosphericModelComparer.AreEquivalent(new MarsStandardAtmosphere(), Model(130.0, 1.5)));
    }

    [Fact]
    public void TwoMarsBodiesOfDifferentSolarInputs_AreDifferentModels()
    {
        // Arrange
        TestKernels.EnsureSolarSystem();
        var mars = new IO.Astrodynamics.Body.CelestialBody(IO.Astrodynamics.SolarSystemObjects.PlanetsAndMoons.Mars, atmosphericModel: new MarsStandardAtmosphere());
        var same = new IO.Astrodynamics.Body.CelestialBody(IO.Astrodynamics.SolarSystemObjects.PlanetsAndMoons.Mars, atmosphericModel: Model(130.0, 1.52366231));
        var other = new IO.Astrodynamics.Body.CelestialBody(IO.Astrodynamics.SolarSystemObjects.PlanetsAndMoons.Mars, atmosphericModel: Model(70.0, 1.52366231));
        var window = new TimeSystem.Window(new TimeSystem.Time(2021, 1, 1, TimeSystem.TimeScale.TDB),
            new TimeSystem.Time(2021, 1, 2, TimeSystem.TimeScale.TDB));
        var scenario = new IO.Astrodynamics.Mission.Scenario("marsthermosolar", new IO.Astrodynamics.Mission.Mission("marsthermosolar"), window);
        scenario.AddCelestialItem(mars);

        // Act and assert: the rule of #674 for two bodies of one NAIF identifier
        Assert.Null(mars.ModelDifference(same));
        Assert.Equal("atmospheric model", mars.ModelDifference(other));
        scenario.AddCelestialItem(same);
        Assert.Throws<ArgumentException>(() => scenario.AddCelestialItem(other));
    }
}
