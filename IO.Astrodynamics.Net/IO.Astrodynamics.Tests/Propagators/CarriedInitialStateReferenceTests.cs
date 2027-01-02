// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using static IO.Astrodynamics.Tests.Propagators.BackwardPropagationReferenceTests;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// <see cref="PropagationOptions.CarryInitialState"/> against GMAT R2026a and Orekit 13.1.9: one solution over 7 days on
/// each side of the date of the state, with a burn 12 hours before that date, the state given being that of the object
/// without the burn. The states of the references are written by <c>tools/backward_reference</c>, whose README holds the
/// distances: the past before the burn is that of the runs without it (<c>gmat.txt</c>, <c>orekit-sphere.txt</c>).
/// </summary>
/// <remarks>The bounds are twice the distances measured on Linux, the CI's Validation platform (2026-12-28).</remarks>
[Trait("Category", "Validation")]
[Collection(nameof(EarthOrientationCollection))]
public class CarriedInitialStateReferenceTests
{
    private static readonly int[] Days = [-7, -3, -1, 0, 1, 3, 7];
    private static readonly Vector3 DeltaV = new(0.3, -0.2, 0.1);

    private readonly ITestOutputHelper _output;

    public CarriedInitialStateReferenceTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    [Theory]
    [InlineData("gmat", "LEO420", "T", 0.021, 0.057, 0.06)]
    [InlineData("gmat", "LEO420", "TS", 0.031, 0.075, 0.11)]
    [InlineData("gmat", "LEO420", "TSD", 0.088, 0.43, 1.6)]
    [InlineData("gmat", "SSO700", "T", 0.0096, 0.023, 0.081)]
    [InlineData("gmat", "SSO700", "TS", 0.0078, 0.016, 0.073)]
    [InlineData("gmat", "SSO700", "TSD", 0.0046, 0.04, 0.16)]
    [InlineData("gmat", "GEO", "TSD", 0.061, 0.17, 0.32)]
    [InlineData("gmat", "HEO", "TSD", 0.043, 0.091, 0.23)]
    [InlineData("orekit", "LEO420", "T", 0.012, 0.041, 0.14)]
    [InlineData("orekit", "LEO420", "TS", 0.015, 0.063, 0.26)]
    [InlineData("orekit", "SSO700", "T", 0.022, 0.058, 0.097)]
    [InlineData("orekit", "SSO700", "TS", 0.022, 0.057, 0.097)]
    [InlineData("orekit", "GEO", "TS", 0.002, 0.0026, 0.0068)]
    [InlineData("orekit", "HEO", "TS", 0.0064, 0.018, 0.031)]
    public void OneSolution_HoldsThePastAndTheFutureOfTheReference(string reference, string orbit, string forces,
        double oneDayBound, double threeDaysBound, double weekBound)
    {
        // Arrange
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var past = References(reference == "gmat" ? "gmat" : "orekit-sphere");
        var future = Burned(reference);
        var spacecraft = NewSpacecraft(orbit, 0.0);
        spacecraft.SetManeuvers(Burn());

        // Act
        var solution = spacecraft.Propagate(new Window(Epoch.AddDays(-7.0), Epoch.AddDays(7.0)), Carried(forces, 1e-12));

        // Assert
        var distances = Days.Select(day =>
            (solution.GetStateVector(Epoch.AddDays(day)).Position - (day < 0 ? past : future)[(orbit, forces, day)]).Magnitude()).ToArray();
        _output.WriteLine(FormattableString.Invariant(
            $"{reference} {orbit} {forces}: {string.Join(", ", Days.Zip(distances, (d, m) => FormattableString.Invariant($"{d:+0;-0;0} d {m:F4} m")))}"));
        Assert.All(Days.Zip(distances), pair => Assert.InRange(pair.Second, 0.0, System.Math.Abs(pair.First) switch
        {
            <= 1 => oneDayBound,
            3 => threeDaysBound,
            _ => weekBound
        }));
    }

    /// <summary>
    /// The state at its own date after the burn 12 hours before it, at the tolerance the API takes, 1e-10: within the
    /// error of a day of propagation, whatever the length of the window before the burn.
    /// </summary>
    [Theory]
    [InlineData("LEO420", 0.06)]
    [InlineData("SSO700", 0.11)]
    [InlineData("GEO", 0.0043)]
    [InlineData("HEO", 0.0071)]
    public void AtTheToleranceOfTheApi_TheDateOfTheState_StaysWithinCentimetres(string orbit, double bound)
    {
        // Arrange
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var expected = Burned("gmat")[(orbit, "TSD", 0)];
        var spacecraft = NewSpacecraft(orbit, 0.0);
        spacecraft.SetManeuvers(Burn());

        // Act
        var solution = spacecraft.Propagate(new Window(Epoch.AddDays(-7.0), Epoch.AddDays(1.0)), Carried("TSD", 1e-10));

        // Assert
        double distance = (solution.GetStateVector(Epoch).Position - expected).Magnitude();
        _output.WriteLine(FormattableString.Invariant($"{orbit}: {distance:F4} m"));
        Assert.InRange(distance, 0.0, bound);
    }

    /// <summary>
    /// The covariance given at the date of the state, carried back to the burn and forwards from it, and the probability of
    /// the encounter 6 hours after that date, with an object known at the same date, against Orekit's state transition
    /// matrices and its Patera (2005).
    /// </summary>
    [Theory]
    [InlineData("LEO420", 4.7e-8, 4.5e-3, 1.2e-6)]
    [InlineData("SSO700", 1.0e-8, 1.6e-3, 3.6e-7)]
    [InlineData("GEO", 6.1e-11, 1.2e-5, 1.4e-8)]
    [InlineData("HEO", 2.5e-10, 4.2e-4, 1.4e-7)]
    public void TheCovarianceAndTheRiskAfterTheBurn_AreOrekits(string orbit, double covarianceBound, double missBound, double riskBound)
    {
        // Arrange
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var date = Epoch.AddHours(6.0);
        var window = new Window(Epoch.AddDays(-1.0), Epoch.AddDays(1.0));
        var expectedCovariance = Row("covariance", orbit);
        var expectedRisk = Row("risk", orbit);
        var second = Row("second", orbit);
        var (first, other) = (NewSpacecraft(orbit, 50.0), NewSpacecraft(orbit, 100.0, second));
        first.SetManeuvers(Burn());
        var options = Carried("T", 1e-12);

        // Act
        var solution = first.Propagate(window, options);
        var encounter = ConjunctionAssessment.AnalyzeAll(first, solution, other, other.Propagate(window, options), window)
            .MinBy(e => (e.Tca - date).Duration());

        // Assert
        var covariance = solution.GetCovariance(date);
        double worst = 0.0;
        for (int i = 0, k = 0; i < 6; i++)
        {
            for (int j = 0; j <= i; j++, k++)
            {
                worst = System.Math.Max(worst, System.Math.Abs(covariance[i, j] - expectedCovariance[k])
                    / System.Math.Sqrt(expectedCovariance[Diagonal(i)] * expectedCovariance[Diagonal(j)]));
            }
        }

        double miss = encounter!.MissDistanceMeters - expectedRisk[0];
        double risk = CollisionProbability.Foster2D(encounter.ProtectedState, encounter.SecondaryState,
            encounter.CollisionRisk.CombinedHardBodyRadiusMeters)!.Value / expectedRisk[1] - 1.0;
        _output.WriteLine(FormattableString.Invariant(
            $"{orbit}: covariance {worst:E2}, date {(encounter.Tca - date).TotalSeconds:E2} s, miss {miss:E2} m, risk {risk:E2}"));
        Assert.InRange((encounter.Tca - date).TotalSeconds, -1e-3, 1e-3);
        Assert.InRange(worst, 0.0, covarianceBound);
        Assert.InRange(System.Math.Abs(miss), 0.0, missBound);
        Assert.InRange(System.Math.Abs(risk), 0.0, riskBound);

        // Patera's method is 2D as Foster's: what the gravity bends between the two is 8.5e-6 at most on these fast encounters
        Assert.InRange(encounter.ProbabilityOfCollision!.Value / expectedRisk[1], 1.0 - 1.7e-5, 1.0 + 1.7e-5);
        return;

        static int Diagonal(int i) => i * (i + 1) / 2 + i;
    }

    private static int _nextId = -862000;

    private static DeltaVManeuver Burn() => new(Epoch.AddHours(-12.0), DeltaV, DeltaVAxes.Icrf);

    private static PropagationOptions Carried(string forces, double tolerance) => BackwardPropagationReferenceTests.Options(forces, tolerance) with { CarryInitialState = true };

    // The object of an orbit, or another one of its Cd·A/m, with the covariance of JoinedReference.java: sigma in m on each axis of
    // the position, and sigma / 5000 in m/s on each axis of the velocity
    private static Spacecraft NewSpacecraft(string orbit, double sigma, double[] state = null)
    {
        int id = System.Threading.Interlocked.Decrement(ref _nextId);
        var (given, dragArea) = Orbit(orbit);
        var (position, velocity) = state == null
            ? (given.Position, given.Velocity)
            : (new Vector3(state[0], state[1], state[2]), new Vector3(state[3], state[4], state[5]));
        double[] variances = [.. Enumerable.Range(0, 6).Select(i => System.Math.Pow(i < 3 ? sigma : sigma / 5000.0, 2.0))];
        var initial = new StateVector(position, velocity, given.Observer, Epoch, given.Frame, sigma > 0.0 ? Matrix.Diagonal(variances) : null);
        var spacecraft = new Spacecraft(id, $"CR{-id}", Mass - 100.0, initial, sectionalArea: dragArea * Mass / DragCoefficient,
            dragCoefficient: DragCoefficient, solarRadiationCoefficient: 1.3, hardBodyRadius: 10.0);
        var tank = new FuelTank($"tank{-id}", 100.0, 100.0);
        spacecraft.AddFuelTank(tank);
        spacecraft.AddEngine(new Engine($"engine{-id}", 300.0, 1.0, tank));
        return spacecraft;
    }

    // The states after the burn
    private static Dictionary<(string Orbit, string Forces, int Day), Vector3> Burned(string reference) => reference == "gmat"
        ? References("burn-gmat")
        : Lines("burn-orekit").Where(f => f[0] == "state").ToDictionary(f => (f[1], f[2], (int)Number(f[3])),
            f => new Vector3(Number(f[4]), Number(f[5]), Number(f[6])));

    private static double[] Row(string kind, string orbit) =>
        [.. Lines("burn-orekit").Single(f => f[0] == kind && f[1] == orbit).Skip(4).Select(Number)];
}
