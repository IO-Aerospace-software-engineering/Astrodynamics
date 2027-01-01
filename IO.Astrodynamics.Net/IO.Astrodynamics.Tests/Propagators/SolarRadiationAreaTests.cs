// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// <see cref="Spacecraft.SolarRadiationArea"/>, the area that receives the radiation when it is not that of the drag, against the
/// closed form: the acceleration of each radiation force is proportional to Cr·A/m, so that an area k times larger is a coefficient k
/// times larger, whatever the drag.
/// </summary>
[Collection(nameof(EarthOrientationCollection))]
public class SolarRadiationAreaTests
{
    private const double Area = 6.4;
    private const double Reflectivity = 1.3;

    // A power of two: Cr·k is exact, so that the two forms differ by the order of the products only
    private const double Ratio = 4.0;

    private static int _nextId = -862000;

    private readonly ITestOutputHelper _output;

    public SolarRadiationAreaTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static Spacecraft NewSpacecraft(StateVector state, double reflectivity, double? solarRadiationArea)
    {
        int id = System.Threading.Interlocked.Decrement(ref _nextId);
        return new Spacecraft(id, $"SRA{-id}", BackwardPropagationReferenceTests.Mass, state, sectionalArea: Area,
            solarRadiationCoefficient: reflectivity, solarRadiationArea: solarRadiationArea);
    }

    // Every force of an area: drag, solar radiation pressure, albedo and thermal radiation of the Earth
    private static PropagationOptions EveryForce => BackwardPropagationReferenceTests.Options("TSD", 1e-11) with
    {
        AlbedoRadiationPressure = true,
        ThermalRadiationPressure = true
    };

    // The orbits of the references, about an Earth that reflects and radiates
    private static StateVector Orbit(string name)
    {
        var (state, _) = BackwardPropagationReferenceTests.Orbit(name);
        var earth = new CelestialBody(PlanetsAndMoons.Earth, albedo: 0.306, thermalEffectiveTemperature: 254.0, thermalEmissivity: 0.95, gravitationalParameter: TestHelpers.EarthKernelGm);
        return new StateVector(state.Position, state.Velocity, earth, state.Epoch, state.Frame);
    }

    private static readonly TimeSystem.Time Epoch = BackwardPropagationReferenceTests.Epoch;

    [Theory]
    [InlineData("LEO420")]
    [InlineData("GEO")]
    public void AnAreaKTimesLarger_IsACoefficientKTimesLarger(string orbit)
    {
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var state = Orbit(orbit);
        var end = Epoch.AddHours(12.0);
        var window = new Window(Epoch, end);

        var position = NewSpacecraft(state, Reflectivity, Ratio * Area).Propagate(window, EveryForce).GetStateVector(end).Position;
        var expected = NewSpacecraft(state, Ratio * Reflectivity, null).Propagate(window, EveryForce).GetStateVector(end).Position;
        var oneArea = NewSpacecraft(state, Reflectivity, null).Propagate(window, EveryForce).GetStateVector(end).Position;

        double difference = (position - expected).Magnitude();
        double effect = (position - oneArea).Magnitude();
        _output.WriteLine(FormattableString.Invariant($"{orbit}: {difference:E2} m, effect of the area {effect:F2} m"));
        Assert.True(effect > 1.0, $"{effect:R}");
        Assert.True(difference < 1e-6 * effect, $"{difference:R}");
    }

    [Fact]
    public void TheVariationalEquations_TakeTheSolarRadiationArea()
    {
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var state = Orbit("LEO420");
        var end = Epoch.AddHours(3.0);
        var window = new Window(Epoch, end);
        var options = EveryForce with
        {
            CovariancePropagation = new CovariancePropagationOptions
            {
                Mode = CovariancePropagationMode.StateTransitionOnly
            }
        };

        var solution = NewSpacecraft(state, Reflectivity, Ratio * Area).Propagate(window, options);
        var expected = NewSpacecraft(state, Ratio * Reflectivity, null).Propagate(window, options);

        // ∂x/∂Cr is that of the other form times k; ∂x/∂Cd and Φ are the same
        double stm = Difference(expected.GetStateTransitionMatrix(end), solution.GetStateTransitionMatrix(end), _ => 1.0);
        double sensitivity = Difference(expected.GetParameterSensitivity(end), solution.GetParameterSensitivity(end), column => column == 1 ? Ratio : 1.0);
        _output.WriteLine(FormattableString.Invariant($"Φ {stm:E2}, Ψ {sensitivity:E2}"));
        Assert.True(stm < 1e-9, $"{stm:R}");
        Assert.True(sensitivity < 1e-9, $"{sensitivity:R}");
    }

    // The largest difference of a column, relative to its largest term
    private static double Difference(Matrix expected, Matrix actual, Func<int, double> scale) =>
        Enumerable.Range(0, expected.Columns).Max(j =>
            Enumerable.Range(0, 6).Max(i => System.Math.Abs(scale(j) * expected.Get(i, j) - actual.Get(i, j))) /
            Enumerable.Range(0, 6).Max(i => System.Math.Abs(scale(j) * expected.Get(i, j))));

    [Fact]
    public void WithoutASolarRadiationArea_TheSectionalAreaServesBoth()
    {
        var state = Orbit("LEO420");

        Assert.Equal(Area, NewSpacecraft(state, Reflectivity, null).SolarRadiationArea);
        var two = NewSpacecraft(state, Reflectivity, 20.0);
        Assert.Equal((Area, 20.0), (two.SectionalArea, two.SolarRadiationArea));
    }
}

/// <summary>
/// An object that shows the Sun three times the area that it shows the air, against GMAT R2026a and Orekit 13.1.9: the orbits, the
/// forces (TSD) and the days of <see cref="BackwardPropagationReferenceTests"/>, in both directions. The states are written by
/// <c>tools/backward_reference</c> (<c>areas</c>), whose README holds the distances.
/// </summary>
/// <remarks>
/// The bounds against GMAT are those of the same runs with one area, those against Orekit twice the distance measured. With one area in the place of two, the state is 26 m to 2.9 km away
/// after seven days. Orekit's own density leaves metres where there is drag: its geostationary orbit only.
/// </remarks>
[Trait("Category", "Validation")]
[Collection(nameof(EarthOrientationCollection))]
public class SolarRadiationAreaReferenceTests
{
    private const double Ratio = 3.0;
    private static readonly int[] Days = [1, 3, 7];

    private readonly ITestOutputHelper _output;

    public SolarRadiationAreaReferenceTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    [Theory]
    [InlineData("areas-gmat", "LEO420", -862501, 0.033, 0.29, 1.4)]
    [InlineData("areas-gmat", "SSO700", -862502, 0.015, 0.063, 0.17)]
    [InlineData("areas-gmat", "GEO", -862503, 0.059, 0.16, 0.31)]
    [InlineData("areas-gmat", "HEO", -862504, 0.02, 0.08, 0.22)]
    [InlineData("areas-orekit", "GEO", -862505, 0.0002, 0.0008, 0.005)]
    public void TwoAreas_AreAsNearTheReferenceAsOne(string reference, string orbit, int id, double day1, double day3, double day7)
    {
        // Arrange
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var expected = BackwardPropagationReferenceTests.References(reference);
        var epoch = BackwardPropagationReferenceTests.Epoch;
        double[] bounds = [day1, day3, day7];
        var (state, dragArea) = BackwardPropagationReferenceTests.Orbit(orbit);
        double area = dragArea * BackwardPropagationReferenceTests.Mass / BackwardPropagationReferenceTests.DragCoefficient;
        var options = BackwardPropagationReferenceTests.Options("TSD", 1e-12);

        // Act
        var back = NewSpacecraft(0).PropagateBackward(epoch.AddDays(-7.0), options);
        var forwards = NewSpacecraft(1).Propagate(new Window(epoch, epoch.AddDays(7.0)), options);

        // Assert
        var failures = new List<string>();
        for (int i = 0; i < Days.Length; i++)
        {
            double before = Distance(back, -Days[i]), after = Distance(forwards, Days[i]);
            var line = FormattableString.Invariant($"{reference} {orbit} {Days[i]} d: back {before:F4} m, forwards {after:F4} m, bound {bounds[i]} m");
            _output.WriteLine(line);
            if (!(before <= bounds[i]) || !(after <= bounds[i]))
            {
                failures.Add(line);
            }
        }

        Assert.True(failures.Count == 0, string.Join("; ", failures));
        return;

        Spacecraft NewSpacecraft(int way) => new(id - 10 * way, $"SRR{-id + 10 * way}", BackwardPropagationReferenceTests.Mass, state,
            sectionalArea: area, dragCoefficient: BackwardPropagationReferenceTests.DragCoefficient, solarRadiationCoefficient: 1.3,
            solarRadiationArea: Ratio * area);

        double Distance(PropagationSolution solution, int day) =>
            (solution.GetStateVector(epoch.AddDays(day)).Position - expected[(orbit, "TSD", day)]).Magnitude();
    }
}
