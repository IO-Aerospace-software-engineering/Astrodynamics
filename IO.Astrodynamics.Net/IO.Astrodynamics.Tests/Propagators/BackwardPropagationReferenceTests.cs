// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// <see cref="Spacecraft.PropagateBackward"/> against GMAT R2026a and Orekit 13.1.9 over 1, 3 and 7 days, and the runs
/// forwards from the same states beside it: four orbits at 2026-03-05 UTC, EGM2008 10×10 with the Moon and the Sun (T),
/// solar radiation pressure (S) and NRLMSISE-00 drag (D). The states of the references are written by
/// <c>tools/backward_reference</c>, whose README holds the distances.
/// </summary>
/// <remarks>
/// The two directions share one bound for each distance, twice the worst of the two measured on Linux, the CI's Validation
/// platform (2026-12-28): the way back is as near the references as the way forwards. With drag Orekit's own density leaves
/// 42 m to 300 m after 7 days in LEO in both directions, where GMAT is within 0.7 m, so its runs with drag are not compared.
/// </remarks>
[Trait("Category", "Validation")]
[Collection(nameof(EarthOrientationCollection))]
public class BackwardPropagationReferenceTests
{
    internal const double Mass = 1000.0;
    internal const double DragCoefficient = 2.2;
    internal static readonly TimeSystem.Time Epoch = TimeSystem.Time.Parse("2026-03-05T00:00:00Z", CultureInfo.InvariantCulture);
    private static readonly int[] Days = [1, 3, 7];

    private readonly ITestOutputHelper _output;

    public BackwardPropagationReferenceTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    [Theory]
    [InlineData("gmat", "LEO420", "T", 0.007, 0.04, 0.086)]
    [InlineData("gmat", "LEO420", "TS", 0.0092, 0.02, 0.062)]
    [InlineData("gmat", "LEO420", "TSD", 0.033, 0.29, 1.4)]
    [InlineData("gmat", "SSO700", "T", 0.025, 0.055, 0.081)]
    [InlineData("gmat", "SSO700", "TS", 0.011, 0.049, 0.057)]
    [InlineData("gmat", "SSO700", "TSD", 0.015, 0.063, 0.17)]
    [InlineData("gmat", "GEO", "T", 0.059, 0.16, 0.31)]
    [InlineData("gmat", "GEO", "TS", 0.059, 0.16, 0.31)]
    [InlineData("gmat", "GEO", "TSD", 0.059, 0.16, 0.31)]
    [InlineData("gmat", "HEO", "T", 0.022, 0.078, 0.23)]
    [InlineData("gmat", "HEO", "TS", 0.025, 0.086, 0.22)]
    [InlineData("gmat", "HEO", "TSD", 0.02, 0.08, 0.22)]
    [InlineData("orekit-sphere", "LEO420", "T", 0.0008, 0.0086, 0.069)]
    [InlineData("orekit-sphere", "LEO420", "TS", 0.0034, 0.026, 0.19)]
    [InlineData("orekit-sphere", "SSO700", "T", 0.0008, 0.0098, 0.069)]
    [InlineData("orekit-sphere", "SSO700", "TS", 0.0008, 0.0098, 0.069)]
    [InlineData("orekit-sphere", "GEO", "T", 0.0002, 0.0008, 0.0028)]
    [InlineData("orekit-sphere", "GEO", "TS", 0.0002, 0.0008, 0.0028)]
    [InlineData("orekit-sphere", "HEO", "T", 0.0012, 0.0048, 0.022)]
    [InlineData("orekit-sphere", "HEO", "TS", 0.0012, 0.0048, 0.021)]
    public void TheWayBack_IsAsNearTheReferenceAsTheWayForwards(string reference, string orbit, string forces, double day1,
        double day3, double day7)
    {
        // Arrange
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var expected = References(reference);
        double[] bounds = [day1, day3, day7];
        var (state, dragArea) = Orbit(orbit);
        var options = Options(forces, 1e-12);

        // Act
        var back = NewSpacecraft(state, dragArea).PropagateBackward(Epoch.AddDays(-7.0), options);
        var forwards = NewSpacecraft(state, dragArea).Propagate(new Window(Epoch, Epoch.AddDays(7.0)), options);

        // Assert
        var failures = new List<string>();
        for (int i = 0; i < Days.Length; i++)
        {
            double before = Distance(back, -Days[i]);
            double after = Distance(forwards, Days[i]);
            _output.WriteLine(FormattableString.Invariant(
                $"{reference} {orbit} {forces} {Days[i]} d: back {before:F4} m, forwards {after:F4} m"));
            if (!(before <= bounds[i]) || !(after <= bounds[i]))
            {
                failures.Add(FormattableString.Invariant($"{Days[i]} d: back {before:F4} m, forwards {after:F4} m, bound {bounds[i]} m"));
            }
        }

        Assert.True(failures.Count == 0, string.Join("; ", failures));
        return;

        double Distance(PropagationSolution solution, int day) =>
            (solution.GetStateVector(Epoch.AddDays(day)).Position - expected[(orbit, forces, day)]).Magnitude();
    }

    /// <summary>
    /// Seven days back, then seven days forwards from the state found, come back to the first state, with every force and
    /// at the tolerance the documentation advises, 1e-11: 0.52 m to 0.87 m in LEO, 2 cm in GEO, 4 cm in HEO (2026-12-28), the
    /// bounds twice that, where the design asks 10 m.
    /// </summary>
    [Theory]
    [InlineData("LEO420", 2.0)]
    [InlineData("SSO700", 2.0)]
    [InlineData("GEO", 0.05)]
    [InlineData("HEO", 0.09)]
    public void SevenDaysBackThenForwards_ComeBackToTheState(string orbit, double bound)
    {
        // Arrange
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var (state, dragArea) = Orbit(orbit);
        var options = Options("TSD", 1e-11);
        var start = Epoch.AddDays(-7.0);

        // Act
        var found = NewSpacecraft(state, dragArea).PropagateBackward(start, options).GetStateVector(start);
        var again = NewSpacecraft(found, dragArea).Propagate(new Window(start, Epoch), options).GetStateVector(Epoch);

        // Assert
        double distance = (again.Position - state.Position).Magnitude();
        _output.WriteLine(FormattableString.Invariant($"{orbit}: {distance:F4} m"));
        Assert.InRange(distance, 0.0, bound);
    }

    private static int _nextId = -861000;

    private static Spacecraft NewSpacecraft(StateVector state, double dragArea)
    {
        int id = System.Threading.Interlocked.Decrement(ref _nextId);
        return new Spacecraft(id, $"BR{-id}", Mass, state, sectionalArea: dragArea * Mass / DragCoefficient,
            dragCoefficient: DragCoefficient, solarRadiationCoefficient: 1.3);
    }

    internal static PropagationOptions Options(string forces, double tolerance) => new()
    {
        Integrator = new RK78IntegratorOptions { AbsoluteTolerance = tolerance, RelativeTolerance = tolerance },
        Geopotential = GeopotentialModelParameters.Egm2008(10).WithoutTides(),
        ThirdBodies = [new CelestialBody(PlanetsAndMoons.Moon), new CelestialBody(Stars.Sun)],
        SolarRadiationPressure = forces.Contains('S'),
        AtmosphericDrag = forces.Contains('D')
    };

    // The state of an orbit and its Cd·A/m, m²/kg
    internal static (StateVector State, double DragArea) Orbit(string name)
    {
        var fields = Lines("orbits").Single(line => line[0] == name);
        var values = fields.Skip(1).Select(Number).ToArray();
        var state = new StateVector(new Vector3(values[1], values[2], values[3]), new Vector3(values[4], values[5], values[6]),
            new CelestialBody(PlanetsAndMoons.Earth, gravitationalParameter: TestHelpers.EarthKernelGm), Epoch, Frames.Frame.ICRF);
        return (state, values[0]);
    }

    internal static Dictionary<(string Orbit, string Forces, int Day), Vector3> References(string name) =>
        Lines(name).ToDictionary(f => (f[0], f[1], int.Parse(f[2], CultureInfo.InvariantCulture)),
            f => new Vector3(Number(f[3]), Number(f[4]), Number(f[5])));

    internal static IEnumerable<string[]> Lines(string name) =>
        File.ReadLines(Path.Combine("Data", "BackwardReference", $"{name}.txt")).Where(line => line.Length > 0 && line[0] != '#')
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    internal static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);
}
