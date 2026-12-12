// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Mission;

/// <summary>
/// <see cref="Scenario.Simulate"/> refuses a fixed step whose segment the run of a spacecraft could not store (fixed-mode
/// RK7(8) since #768, Velocity-Verlet since #864) before anything runs (#923): the refusal came from the constructor of
/// the spacecraft's <see cref="CentralBodyPropagator"/>, which the simulation reached after it had set
/// <see cref="Scenario.IsSimulated"/> false and propagated its stars again. It now checks every spacecraft next to the
/// mass check of #813, after its window and third-body checks and before its token, with the exception of that run, an
/// <see cref="ArgumentException"/> naming <c>options</c>, counting the doubles per step of the variational equations the
/// run would enable. The expected exception is the one the spacecraft's own run throws
/// (<see cref="Spacecraft.Propagate(Window, PropagationOptions, CancellationToken)"/>, which refuses in its propagator's
/// constructor before anything changes), and the step counts are those of the documented rule (⌈duration / step⌉ above
/// <see cref="Array.MaxLength"/>, or above it over the doubles per step).
/// </summary>
public class ScenarioStorableStepTests
{
    private static readonly TimeSystem.Time Start = new(2024, 6, 21, 12, 0, 0, TimeScale.TDB);
    private static readonly Window OneDay = new(Start, Start.AddDays(1.0));
    private static readonly Window TenMinutes = new(Start, Start.AddSeconds(600.0));
    private static int _nextId = -923000;
    private readonly ITestOutputHelper _output;

    public ScenarioStorableStepTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    // A point-mass LEO about the Earth, with a covariance at the start of the window when asked
    private static Spacecraft NewSpacecraft(bool covariance = false, double mass = 500.0)
    {
        int id = Interlocked.Decrement(ref _nextId);
        var position = new Vector3(6800000.0, 0.0, 0.0);
        var velocity = new Vector3(0.0, 7700.0, 1000.0);
        var orbit = covariance
            ? new StateVector(position, velocity, PlanetsAndMoons.EarthBody, Start, Frames.Frame.ICRF,
                Matrix.Diagonal(100.0, 100.0, 100.0, 1e-4, 1e-4, 1e-4))
            : new StateVector(position, velocity, PlanetsAndMoons.EarthBody, Start, Frames.Frame.ICRF);
        return new Spacecraft(id, $"SSS{-id}", mass, orbit, 3000.0, new Clock($"sss{-id}", 65536));
    }

    private static Star NewStar(string name) =>
        new(923, name, 1e30, "spec", 2, 0.3792, Equatorial.FromRightAscensionDeclination(1.0, 1.0, Start), 0.1, 0.1, 0,
            0, 0, 0, Start);

    private static Scenario NewScenario(string name, Window window) =>
        new(name, new IO.Astrodynamics.Mission.Mission(name), window);

    // The integrator of a case: a step whose segment of a day no array can hold whatever the variational equations (one
    // tick for Velocity-Verlet, 8.64e11 steps; 1e-5 s for the fixed-step RK7(8), 8.64e9 steps), or 1e-3 s for the
    // fixed-step RK7(8), 8.64e7 steps, which an array holds without the variational equations (Array.MaxLength,
    // 2 147 483 591) and not with them (Array.MaxLength / 36 = 59 652 321)
    private static IntegratorOptions Integrator(string kind) => kind switch
    {
        "VV" => new VVIntegratorOptions { Step = TimeSpan.FromTicks(1) },
        "FixedRk78" => new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(1e-5) },
        "FixedRk78Variational" => new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(1e-3) },
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    // The exception of the spacecraft's own run with these options, which its propagator's constructor throws before
    // anything changes
    private static Exception RunException(Spacecraft spacecraft, Window window, PropagationOptions options) =>
        Record.Exception(() => spacecraft.Propagate(window, options));

    private static void AssertNothingRan(Scenario scenario, Star star, params Spacecraft[] spacecrafts)
    {
        Assert.False(star.IsPropagated);
        Assert.False(scenario.IsSimulated);
        foreach (var spacecraft in spacecrafts)
        {
            Assert.False(spacecraft.IsPropagated);
            Assert.Null(spacecraft.LastPropagation);
        }
    }

    /// <summary>
    /// A scenario of a star and a spacecraft given a step whose segment no array can hold is refused before anything
    /// runs, its star not propagated, with the exception of the spacecraft's run (type, parameter <c>options</c> and
    /// message): Velocity-Verlet and the fixed-step RK7(8), with and without a covariance at the start of the window
    /// (propagated under Auto by RK7(8) only, the run's message then counting its 36 doubles per step).
    /// </summary>
    [Theory]
    [InlineData("VV", false, "The step of 1E-07 s divides the segment of ", null)]
    [InlineData("VV", true, "The step of 1E-07 s divides the segment of ", null)]
    [InlineData("FixedRk78", false, "The fixed step of 1E-05 s divides the segment of ",
        "at most 2147483591 steps of a segment can be stored. ")]
    [InlineData("FixedRk78", true, "The fixed step of 1E-05 s divides the segment of ",
        "at most 59652321 steps of a segment can be stored with the variational equations (36 doubles per step). ")]
    [InlineData("FixedRk78Variational", true, "The fixed step of 0.001 s divides the segment of ",
        "at most 59652321 steps of a segment can be stored with the variational equations (36 doubles per step). ")]
    public void AStepThatCannotBeStored_IsRefusedBeforeTheStars(string kind, bool covariance, string rule,
        string capacity)
    {
        // Arrange
        var scenario = NewScenario($"sss923{kind}{covariance}", OneDay);
        var star = NewStar($"SSS923{kind}{covariance}");
        scenario.AddStar(star);
        var spacecraft = NewSpacecraft(covariance);
        scenario.AddSpacecraft(spacecraft);
        var options = new PropagationOptions { Integrator = Integrator(kind) };

        // Act
        var exception = Record.Exception(() => scenario.Simulate(options));

        // Assert: the rule over the TT seconds of the day about the Earth, nothing run, the exception of the run
        var refused = Assert.IsType<ArgumentException>(exception);
        _output.WriteLine(refused.Message);
        Assert.Equal("options", refused.ParamName);
        Assert.StartsWith(rule, refused.Message);
        if (capacity != null)
        {
            Assert.Contains(capacity, refused.Message);
        }

        AssertNothingRan(scenario, star, spacecraft);
        var run = Assert.IsType<ArgumentException>(RunException(spacecraft, OneDay, options));
        Assert.Equal(run.Message, refused.Message);
        Assert.False(spacecraft.IsPropagated);
    }

    /// <summary>
    /// The doubles per step counted are those of the variational equations the run enables, 6 (6 + p) for the parameters
    /// of its forces (Cd with drag, Cr with solar radiation pressure), under Auto and with an explicit mode: the message of
    /// the refusal is the run's, which names them, for every combination.
    /// </summary>
    [Theory]
    [InlineData(false, false, null, 36)]
    [InlineData(true, false, null, 42)]
    [InlineData(false, true, null, 42)]
    [InlineData(true, true, null, 48)]
    [InlineData(true, true, CovariancePropagationMode.Covariance, 48)]
    [InlineData(true, false, CovariancePropagationMode.StateTransitionOnly, 42)]
    public void TheDoublesPerStep_AreThoseOfTheRun(bool drag, bool solarRadiationPressure,
        CovariancePropagationMode? mode, int doubles)
    {
        // Arrange
        var scenario = NewScenario($"sss923d{drag}{solarRadiationPressure}{mode}", OneDay);
        var star = NewStar($"SSS923D{drag}{solarRadiationPressure}{mode}");
        scenario.AddStar(star);
        var spacecraft = NewSpacecraft(covariance: true);
        scenario.AddSpacecraft(spacecraft);
        var options = new PropagationOptions
        {
            Integrator = Integrator("FixedRk78Variational"),
            AtmosphericDrag = drag,
            SolarRadiationPressure = solarRadiationPressure,
            CovariancePropagation = mode.HasValue ? new CovariancePropagationOptions { Mode = mode.Value } : null
        };

        // Act
        var exception = Record.Exception(() => scenario.Simulate(options));

        // Assert
        var refused = Assert.IsType<ArgumentException>(exception);
        Assert.Equal("options", refused.ParamName);
        Assert.Contains($"at most {Array.MaxLength / doubles} steps of a segment can be stored with the variational " +
                        $"equations ({doubles} doubles per step)", refused.Message);
        AssertNothingRan(scenario, star, spacecraft);
        Assert.Equal(Assert.IsType<ArgumentException>(RunException(spacecraft, OneDay, options)).Message,
            refused.Message);
    }

    /// <summary>
    /// Where the parameters of the forces decide: a fixed step of 15 709 ticks divides the day into about 5.5e7 steps, which
    /// an array holds at the 36 doubles of the variational equations without parameters (Array.MaxLength / 36 =
    /// 59 652 321) and not at the 42 of one parameter (51 130 561) or the 48 of two (44 739 241), the limits of the rule
    /// Array.MaxLength / (6 (6 + p)). The scenario refuses it before anything runs, and so do the constructor of the run's
    /// propagator and the run itself, before anything changes; without a parameter the check and the constructor accept it
    /// (it is not run).
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TheParametersOfTheForces_DecideTheRefusal(bool drag, bool solarRadiationPressure)
    {
        // Arrange
        var scenario = NewScenario($"sss923p{drag}{solarRadiationPressure}", OneDay);
        var star = NewStar($"SSS923P{drag}{solarRadiationPressure}");
        scenario.AddStar(star);
        var spacecraft = NewSpacecraft(covariance: true);
        scenario.AddSpacecraft(spacecraft);
        var options = new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { FixedStep = TimeSpan.FromTicks(15709) },
            AtmosphericDrag = drag,
            SolarRadiationPressure = solarRadiationPressure
        };
        int parameters = (drag ? 1 : 0) + (solarRadiationPressure ? 1 : 0);
        long limit = Array.MaxLength / (6 * (6 + parameters));
        double steps = System.Math.Ceiling(86400.0 / 1.5709e-3);
        Assert.InRange(steps, Array.MaxLength / 48 + 1.0, Array.MaxLength / 36);

        if (parameters == 0)
        {
            Assert.Null(Record.Exception(() => CentralBodyPropagator.RequireStorableSteps(OneDay, spacecraft, options)));
            Assert.Null(Record.Exception(() => new CentralBodyPropagator(OneDay, spacecraft, options)));
            return;
        }

        // Act
        var exception = Record.Exception(() => scenario.Simulate(options));
        var constructor = Record.Exception(() => new CentralBodyPropagator(OneDay, spacecraft, options));
        var run = RunException(spacecraft, OneDay, options);

        // Assert
        var expected = $"at most {limit} steps of a segment can be stored with the variational equations " +
                       $"({6 * (6 + parameters)} doubles per step)";
        foreach (var refusal in new[] { exception, constructor, run })
        {
            var refused = Assert.IsType<ArgumentException>(refusal);
            Assert.Equal("options", refused.ParamName);
            Assert.Contains(expected, refused.Message);
        }

        AssertNothingRan(scenario, star, spacecraft);
    }

    /// <summary>
    /// A step an array holds without the variational equations is accepted by the check where the run enables none: no
    /// covariance, a covariance turned off, a covariance at another epoch than the start under Auto, the adaptive RK7(8),
    /// whose steps the check does not count, and an initial state outside an inertial frame, which the run refuses for its
    /// frame; the propagator of the run accepts the others too (they are not run: 8.64e7 steps).
    /// </summary>
    [Theory]
    [InlineData("NoCovariance")]
    [InlineData("None")]
    [InlineData("AnotherEpoch")]
    [InlineData("Adaptive")]
    [InlineData("NonInertial")]
    public void AStepStorableWithoutTheVariationalEquations_IsAccepted_WhereTheRunEnablesNone(string kind)
    {
        // Arrange
        var spacecraft = kind switch
        {
            "None" => NewSpacecraft(covariance: true),
            "AnotherEpoch" => new Spacecraft(Interlocked.Decrement(ref _nextId), "SSS923EPOCH", 500.0,
                new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7700.0, 1000.0),
                    PlanetsAndMoons.EarthBody, Start.AddSeconds(-60.0), Frames.Frame.ICRF,
                    Matrix.Diagonal(100.0, 100.0, 100.0, 1e-4, 1e-4, 1e-4)), 3000.0,
                new Clock("sss923epoch", 65536)),
            "NonInertial" => new Spacecraft(Interlocked.Decrement(ref _nextId), "SSS923ITRF", 500.0,
                new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7700.0, 1000.0),
                    PlanetsAndMoons.EarthBody, Start, Frames.Frame.ITRF93,
                    Matrix.Diagonal(100.0, 100.0, 100.0, 1e-4, 1e-4, 1e-4)), 3000.0,
                new Clock("sss923itrf", 65536)),
            _ => NewSpacecraft(covariance: kind == "Adaptive")
        };
        var options = new PropagationOptions
        {
            Integrator = kind == "Adaptive" ? RK78IntegratorOptions.Default : Integrator("FixedRk78Variational"),
            CovariancePropagation = kind == "None" ? CovariancePropagationOptions.None : null
        };

        // Act
        var check = Record.Exception(() => CentralBodyPropagator.RequireStorableSteps(OneDay, spacecraft, options));
        var constructor = Record.Exception(() => new CentralBodyPropagator(OneDay, spacecraft, options));

        // Assert: the check counts no variational equations; a spacecraft outside an inertial frame, which has no state
        // to read a covariance from, is left to its run's own refusal (ArgumentException naming spacecraft)
        Assert.Null(check);
        if (kind == "NonInertial")
        {
            Assert.Equal("spacecraft", Assert.IsType<ArgumentException>(constructor).ParamName);
        }
        else
        {
            Assert.Null(constructor);
        }

        Assert.False(spacecraft.IsPropagated);
    }

    /// <summary>
    /// The check comes before the mass check of #813, spacecraft by spacecraft in the order of their runs, as each run's
    /// propagator refuses the step in its constructor before its run checks the mass: a spacecraft of mass 0 with drag
    /// and a step no array can hold is refused for its step; a spacecraft of mass 0 whose run stores its steps (no
    /// covariance) before a spacecraft whose run cannot (a covariance) is refused for its mass, and after it the other for
    /// its step. Nothing runs in each case.
    /// </summary>
    [Theory]
    [InlineData("Same")]
    [InlineData("MassFirst")]
    [InlineData("StepFirst")]
    public void TheCheck_FollowsTheOrderOfTheRuns_AgainstTheMassCheck(string order)
    {
        // Arrange
        var scenario = NewScenario($"sss923m{order}", OneDay);
        var star = NewStar($"SSS923M{order}");
        scenario.AddStar(star);
        var empty = NewSpacecraft(covariance: order == "Same", mass: 0.0);
        var covariant = NewSpacecraft(covariance: true);
        Spacecraft[] spacecrafts = order switch
        {
            "Same" => [empty],
            "MassFirst" => [empty, covariant],
            _ => [covariant, empty]
        };
        foreach (var spacecraft in spacecrafts)
        {
            scenario.AddSpacecraft(spacecraft);
        }

        var options = new PropagationOptions { Integrator = Integrator("FixedRk78Variational"), AtmosphericDrag = true };

        // Act
        var exception = Record.Exception(() => scenario.Simulate(options));

        // Assert: the exception of the first run that would throw
        _output.WriteLine(exception?.Message);
        AssertNothingRan(scenario, star, spacecrafts);
        var first = order == "MassFirst" ? empty : spacecrafts[0];
        var run = RunException(first, OneDay, options);
        Assert.NotNull(run);
        Assert.Equal(run.GetType(), exception!.GetType());
        Assert.Equal(run.Message, exception.Message);
        if (order == "MassFirst")
        {
            Assert.IsType<InvalidOperationException>(exception);
            Assert.Contains(empty.Name, exception.Message);
        }
        else
        {
            Assert.Equal("options", Assert.IsType<ArgumentException>(exception).ParamName);
        }
    }

    /// <summary>
    /// The check comes before the token: a token already cancelled with a step no array can hold gives the refusal of the
    /// step, and nothing runs, as the run of the spacecraft gives it before its token.
    /// </summary>
    [Fact]
    public void TheCheck_ComesBeforeTheToken()
    {
        // Arrange
        var scenario = NewScenario("sss923token", OneDay);
        var star = NewStar("SSS923TOKEN");
        scenario.AddStar(star);
        var spacecraft = NewSpacecraft();
        scenario.AddSpacecraft(spacecraft);
        var options = new PropagationOptions { Integrator = Integrator("VV") };
        using var source = new CancellationTokenSource();
        source.Cancel();

        // Act
        var exception = Record.Exception(() => scenario.Simulate(options, source.Token));

        // Assert
        Assert.Equal("options", Assert.IsType<ArgumentException>(exception).ParamName);
        AssertNothingRan(scenario, star, spacecraft);
        Assert.IsType<ArgumentException>(Record.Exception(() => spacecraft.Propagate(OneDay, options, source.Token)));
    }

    /// <summary>
    /// A scenario simulated once and refused for its step keeps its simulation: <see cref="Scenario.IsSimulated"/> stays
    /// true and the solution of its spacecraft is that of the first simulation (#955), where the refusal set it false
    /// before.
    /// </summary>
    [Fact]
    public void ARefusedSimulation_LeavesTheFormerOneAsItWas()
    {
        // Arrange
        var scenario = NewScenario("sss923again", OneDay);
        var star = NewStar("SSS923AGAIN");
        scenario.AddStar(star);
        var spacecraft = NewSpacecraft();
        scenario.AddSpacecraft(spacecraft);
        scenario.Simulate(new PropagationOptions());
        var first = spacecraft.LastPropagation;
        Assert.NotNull(first);
        Assert.True(scenario.IsSimulated);

        // Act
        var exception = Record.Exception(() =>
            scenario.Simulate(new PropagationOptions { Integrator = Integrator("FixedRk78") }));

        // Assert
        Assert.Equal("options", Assert.IsType<ArgumentException>(exception).ParamName);
        Assert.True(scenario.IsSimulated);
        Assert.True(star.IsPropagated);
        Assert.True(spacecraft.IsPropagated);
        Assert.Same(first, spacecraft.LastPropagation);
    }

    /// <summary>
    /// A valid scenario is unchanged: each spacecraft's solution is bit for bit that of its own run with the same options,
    /// read every 60 s over the window (<see cref="PropagationSolution.Sample"/>, #955), under Velocity-Verlet, the fixed-step and the adaptive RK7(8), with and without a propagated covariance.
    /// </summary>
    [Theory]
    [InlineData("VV", false)]
    [InlineData("FixedRk78", false)]
    [InlineData("FixedRk78", true)]
    [InlineData("Adaptive", true)]
    public void AValidScenario_IsUnchanged(string kind, bool covariance)
    {
        // Arrange
        var scenario = NewScenario($"sss923v{kind}{covariance}", TenMinutes);
        var star = NewStar($"SSS923V{kind}{covariance}");
        scenario.AddStar(star);
        var spacecraft = NewSpacecraft(covariance);
        var twin = NewSpacecraft(covariance);
        scenario.AddSpacecraft(spacecraft);
        var options = new PropagationOptions
        {
            Integrator = kind switch
            {
                "VV" => new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10.0) },
                "FixedRk78" => new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(10.0) },
                _ => RK78IntegratorOptions.Default
            }
        };

        // Act
        var summary = scenario.Simulate(options);
        var solution = twin.Propagate(TenMinutes, options);

        // Assert
        Assert.NotNull(summary);
        Assert.True(scenario.IsSimulated);
        Assert.True(star.IsPropagated);
        Assert.Equal(covariance && kind != "VV", solution.CovariancePropagation.IsActive);
        var states = spacecraft.LastPropagation.Sample(TenMinutes, TimeSpan.FromSeconds(60.0));
        var expected = solution.Sample(TenMinutes, TimeSpan.FromSeconds(60.0));
        Assert.Equal(11, states.Count);
        Assert.Equal(expected.Count, states.Count);
        for (int i = 0; i < states.Count; i++)
        {
            Assert.True(expected[i].Epoch.EqualsExact(states[i].Epoch));
            Assert.Equal(expected[i].Position, states[i].Position);
            Assert.Equal(expected[i].Velocity, states[i].Velocity);
        }
    }
}
