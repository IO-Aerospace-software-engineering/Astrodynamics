// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// A propagation across 0 h UTC, where the values of a <see cref="SpaceWeatherTable"/>, and the density, change at once: against the
/// same day in two propagations cut there, each at the fixed space weather of its day, which see no step.
/// </summary>
public class SpaceWeatherTablePropagationTests
{
    private static readonly DateOnly First = new(2024, 5, 9);
    private static readonly TimeSystem.Time Start = TimeSystem.Time.Parse("2024-05-10T12:00:00Z");
    private static readonly TimeSystem.Time Midnight = TimeSystem.Time.Parse("2024-05-11T00:00:00Z");
    private static readonly TimeSystem.Time End = TimeSystem.Time.Parse("2024-05-11T12:00:00Z");

    private readonly ITestOutputHelper _output;

    public SpaceWeatherTablePropagationTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    // A storm that starts on the second day: Ap 5 then 270, F10.7 160 then 230
    private static SpaceWeatherTable Storm() => new([
        new SpaceWeatherDay(First, 160.0, 5.0), new SpaceWeatherDay(First.AddDays(1), 230.0, 5.0), new SpaceWeatherDay(First.AddDays(2), 230.0, 270.0)
    ]);

    [Theory]
    [InlineData("RK78", 0.01)]
    [InlineData("RK78 covariance", 0.01)]
    [InlineData("VV", 1.5)] // its step of 5 s across midnight takes the mean of the two accelerations
    public void AcrossMidnight_AsTwoPropagationsCutThere(string kind, double bound)
    {
        var table = Storm();
        var initial = new KeplerianElements(6778e3, 0.001, 0.9, 0.3, 0.2, 0.1, new CelestialBody(399, gravitationalParameter: TestHelpers.EarthKernelGm), Start, Frames.Frame.ICRF).ToStateVector();

        var whole = Propagate(initial, End, new Nrlmsise00Model(table), kind);
        var state = Propagate(initial, Midnight, new Nrlmsise00Model(table.GetSpaceWeather(Start)), kind).GetStateVector(Midnight);
        var reference = Propagate(new StateVector(state.Position, state.Velocity, state.Observer, Midnight, state.Frame), End,
            new Nrlmsise00Model(table.GetSpaceWeather(Midnight)), kind);

        var difference = (whole.GetStateVector(End).Position - reference.GetStateVector(End).Position).Magnitude();
        var quiet = Propagate(initial, End, new Nrlmsise00Model(table.GetSpaceWeather(Start)), kind);
        var storm = (quiet.GetStateVector(End).Position - reference.GetStateVector(End).Position).Magnitude();
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{kind}: {difference:E3} m from the cut propagations, the storm {storm:F1} m; {Steps(whole)} steps, {Steps(quiet)} without the storm"));

        Assert.True(storm > 100.0, $"the storm moves the orbit by {storm} m only");
        Assert.True(difference <= bound, $"{difference} m");
        Assert.True(Steps(whole) <= 1.05 * Steps(quiet), $"{Steps(whole)} steps against {Steps(quiet)}");
    }

    private static int Steps(PropagationSolution solution) => solution.Segments.Sum(segment => segment.Steps.Count);

    private static PropagationSolution Propagate(StateVector initial, TimeSystem.Time end, IAtmosphericModel atmosphere, string kind)
    {
        bool covariance = kind.EndsWith("covariance", StringComparison.Ordinal);
        var state = covariance
            ? new StateVector(initial.Position, initial.Velocity, initial.Observer, initial.Epoch, initial.Frame, Matrix.Diagonal([100.0, 100.0, 100.0, 1e-4, 1e-4, 1e-4]))
            : initial;
        var spacecraft = new Spacecraft(-7411, "MIDNIGHT", 1000.0, state, sectionalArea: 10.0);
        return spacecraft.Propagate(new Window(state.Epoch, end), new PropagationOptions
        {
            Integrator = kind == "VV"
                ? new VVIntegratorOptions { Step = TimeSpan.FromSeconds(5) }
                : new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 },
            AtmosphericDrag = true,
            Atmosphere = atmosphere,
            CovariancePropagation = covariance
                ? new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance, IncludeInStepControl = true }
                : CovariancePropagationOptions.None
        });
    }
}
