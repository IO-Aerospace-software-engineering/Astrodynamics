// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.Tests.Propagators.Variational;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Matrix = IO.Astrodynamics.Math.Matrix;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The fuel of an avoidance option against the fuel on board at its burn (#801 part 2, decisions 116 to 118 of #668,
/// decided by S. Guillet, 2026-11-28): <see cref="AvoidanceOption.FuelAvailableKilograms"/>, an option whose cost exceeds
/// it ranked after every feasible one, its trial spacecraft never lighter than its mass without fuel, on every avoidance
/// path. The expected values are the closed form of Tsiolkovsky, m0 (1 − exp(−Δv / (Isp g0))), and the masses of the
/// spacecraft, never a run.
/// </summary>
public class AvoidanceFuelTests
{
    private static readonly TimeSystem.Time Start = new(2024, 3, 1, 0, 0, 0, TimeScale.TDB);
    private static readonly TimeSystem.Time Tca = Start.AddHours(2.0);
    private static readonly Window PropagationWindow = new(Start, Start.AddHours(3.0));
    private static readonly TimeSpan LeadTime = TimeSpan.FromMinutes(10.0);

    private static readonly CovariancePropagationOptions PropagatedCovariance = new() { Mode = CovariancePropagationMode.Covariance };

    private static int _nextId = -880100;

    private readonly CelestialBody _earth;

    public AvoidanceFuelTests()
    {
        TestKernels.EnsureSolarSystem();
        _earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start);
    }

    // The paths of the avoidance: the two-body orbit (not propagated), the force model of a Velocity-Verlet or RK7(8)
    // propagation with the covariance held in RTN, and the RK7(8) propagation with the covariance propagated
    public const string TwoBody = "two-body";
    public const string VelocityVerlet = "velocity-verlet";
    public const string Rk78 = "rk78";
    public const string Rk78Covariance = "rk78-covariance";

    [Theory]
    [InlineData(TwoBody)]
    [InlineData(VelocityVerlet)]
    [InlineData(Rk78)]
    [InlineData(Rk78Covariance)]
    public void EvaluateAvoidance_AnOptionBeyondTheFuelOnBoard_IsInfeasible_RankedLast_ItsTrialNeverBelowTheDryMass(string path)
    {
        // Arrange: 120 kg dry, a tank of 0.01 kg, an engine of 220 s, which allows 0.1798 m/s: 0.05 m/s is feasible,
        // 0.25 m/s is not
        var craft = NewProtected(120.0, 0.01, 220.0);
        var study = Evaluate(craft, path, new[] { 0.05, 0.25 }, out var encounter);

        // Assert: twelve options, the fuel on board at the burn the tank's 0.01 kg exactly (no plan burn), the cost the
        // closed form at the mass at the burn
        Assert.Equal(12, study.Options.Count);
        double massAtBurn = 120.0 + 0.01;
        foreach (var option in study.Options)
        {
            double magnitude = option.DeltaVInertial.Magnitude();
            Assert.Equal(0.01, option.FuelAvailableKilograms);
            Assert.Equal(Tsiolkovsky(massAtBurn, magnitude, 220.0), option.FuelCostEstimateKilograms, 1e-17);
        }

        // Every feasible option before every infeasible one: the six of 0.05 m/s first (on the two-body path the six of
        // 0.25 m/s met the Pc threshold and came first before #801 part 2)
        var feasible = study.Options.Take(6).ToArray();
        var infeasible = study.Options.Skip(6).ToArray();
        Assert.All(feasible, o => Assert.Equal(0.05, o.DeltaVInertial.Magnitude(), 1e-12));
        Assert.All(feasible, o => Assert.True(o.FuelCostEstimateKilograms <= o.FuelAvailableKilograms));
        Assert.All(feasible, o => Assert.True(o.RankingScore < 2e9, $"{o.RankingScore}"));
        Assert.All(infeasible, o => Assert.Equal(0.25, o.DeltaVInertial.Magnitude(), 1e-12));
        Assert.All(infeasible, o => Assert.True(o.FuelCostEstimateKilograms > o.FuelAvailableKilograms));
        Assert.All(infeasible, o => Assert.True(o.RankingScore >= 2e9, $"{o.RankingScore}"));

        // A feasible option keeps its mass, the mass at the burn less its fuel (120.0072 kg); an infeasible one spends the
        // fuel on board only: its trial is the dry mass exactly (119.99609442582809 kg before #801 part 2 on the propagated
        // paths), and so are the MASS of its CDM and its area-over-mass terms; on every path, the two-body one included
        // (#838: its trial took the dry mass whatever the fuel, 120 kg for both magnitudes)
        AssertTrialMass(feasible, o => craft.GetTotalMass() - o.FuelCostEstimateKilograms, craft);
        Assert.All(feasible, o => Assert.True(o.PostManeuverEncounter.ProtectedSpacecraft.GetTotalMass() > 120.0));
        AssertTrialMass(infeasible, _ => 120.0, craft);
        Assert.Equal(path == TwoBody ? TrajectorySource.TwoBody : TrajectorySource.Propagated, study.Options[0].Trajectory);
        Assert.Equal(path == Rk78Covariance ? CovarianceSource.Propagated : CovarianceSource.InitialStateHeldInRtn,
            encounter.EncounterState.ProtectedCovariance.Source);
    }

    [Theory]
    [InlineData(TwoBody, 500.0, 33.3, 0.0, 0.0)]
    [InlineData(VelocityVerlet, 500.0, 33.3, 0.0, 0.0)]
    [InlineData(Rk78, 500.0, 33.3, 0.0, 0.0)]
    [InlineData(Rk78Covariance, 500.0, 33.3, 0.0, 0.0)]
    [InlineData(TwoBody, 500.0, 33.3, 30.0, 10.0)]
    [InlineData(VelocityVerlet, 500.0, 33.3, 30.0, 10.0)]
    [InlineData(Rk78, 500.0, 33.3, 30.0, 10.0)]
    [InlineData(Rk78Covariance, 500.0, 33.3, 30.0, 10.0)]
    public void EvaluateAvoidance_AnInfeasibleOption_ItsTrialIsTheMassWithoutFuel_PayloadsAndChildIncluded(string path,
        double dry, double fuel, double payload, double child)
    {
        // Arrange: an engine of 0.3 s, so that 0.25 m/s needs more than the tank; 533.3 − 33.3 is 499.99999999999994 in
        // binary, so a trial mass written as the total mass less the fuel would fall an ulp below the dry mass
        var craft = NewProtected(dry, fuel, 0.3);
        if (payload > 0.0)
        {
            craft.AddPayload(new Payload("payload" + -craft.NaifId, payload));
        }

        if (child > 0.0)
        {
            craft.SetChild(new Spacecraft(Interlocked.Decrement(ref _nextId), "child", child, craft.InitialOrbitalParameters));
        }

        // Act
        var study = Evaluate(craft, path, new[] { 0.05, 0.25 }, out _);

        // Assert: the infeasible options last, their trial the dry mass, the payloads and the child, exactly; the
        // feasible ones the mass at the burn less their fuel
        Assert.Equal(12, study.Options.Count);
        double nonFuelMass = dry + payload + child;
        double massAtBurn = craft.GetTotalMass();
        Assert.All(study.Options.Take(6), o =>
            Assert.Equal(Tsiolkovsky(massAtBurn, 0.05, 0.3), o.FuelCostEstimateKilograms, 1e-12));
        AssertTrialMass(study.Options.Take(6), o => massAtBurn - o.FuelCostEstimateKilograms, craft);
        Assert.All(study.Options.Skip(6), o =>
        {
            Assert.Equal(Tsiolkovsky(massAtBurn, 0.25, 0.3), o.FuelCostEstimateKilograms, 1e-12);
            Assert.Equal(fuel, o.FuelAvailableKilograms);
            Assert.True(o.FuelCostEstimateKilograms > o.FuelAvailableKilograms);
        });
        AssertTrialMass(study.Options.Skip(6), _ => nonFuelMass, craft);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EvaluateAvoidance_TwoBody_ADryOnlySpacecraft_KeepsItsDryMass(bool withEngine)
    {
        // Arrange: no fuel and no payload, without an engine (no tank) or with an engine on an empty tank; the trial took
        // the dry mass before #838 and takes max(total − cost, mass without fuel), the dry mass again
        var craft = withEngine
            ? NewProtected(120.0, 0.0, 220.0)
            : new Spacecraft(Interlocked.Decrement(ref _nextId), "AvoidanceFuelDryOnly", 120.0, ProtectedStart());

        // Act
        var study = Evaluate(craft, TwoBody, new[] { 0.05, 0.25 }, out _);

        // Assert: the dry mass exactly in the trial and in its CDM, for both magnitudes; with an engine every option
        // infeasible (no fuel on board), without one a cost of 0
        Assert.Equal(12, study.Options.Count);
        Assert.All(study.Options, o =>
        {
            Assert.Equal(TrajectorySource.TwoBody, o.Trajectory);
            Assert.Equal(0.0, o.FuelAvailableKilograms);
            Assert.Equal(withEngine, o.FuelCostEstimateKilograms > 0.0);
        });
        AssertTrialMass(study.Options, _ => 120.0, craft);
    }

    [Theory]
    [InlineData(VelocityVerlet, true)]
    [InlineData(Rk78, true)]
    [InlineData(Rk78Covariance, true)]
    [InlineData(VelocityVerlet, false)]
    [InlineData(Rk78, false)]
    [InlineData(Rk78Covariance, false)]
    public void EvaluateAvoidance_APlanBurnBeforeTheBurn_ReducesTheFuelOnBoard_OneAfterItDoesNot(string path, bool before)
    {
        // Arrange: the spacecraft of the first test with a plan burn of 0.02 m/s 15 min after the start, before the burns
        // of the options (1 h 50 min), or 2 h 30 min after the start, after them; 0.17 m/s is within the full tank
        // (0.009456 kg) but not within the tank less the plan burn (0.008888 kg)
        var craft = NewProtected(120.0, 0.01, 220.0);
        var planEpoch = before ? Start.AddMinutes(15.0) : Start.AddHours(2.5);
        craft.SetManeuvers(new FixedImpulse(_earth, Start, planEpoch,
            craft.InitialOrbitalParameters.ToStateVector().Velocity.Normalize() * 0.02, craft.Engines.Single()));

        // Act
        var study = Evaluate(craft, path, new[] { 0.05, 0.17 }, out _);

        // Assert: the plan burn executed, its fuel the closed form
        double planBurn = Tsiolkovsky(120.01, 0.02, 220.0);
        Assert.Equal(0.01 - planBurn, craft.GetRemainingFuel(), 1e-15);
        Assert.Equal(12, study.Options.Count);
        double expectedFuel = before ? 0.01 - planBurn : 0.01;
        double massAtBurn = 120.0 + expectedFuel;
        foreach (var option in study.Options)
        {
            Assert.Equal(expectedFuel, option.FuelAvailableKilograms, 1e-13);
            Assert.Equal(Tsiolkovsky(massAtBurn, option.DeltaVInertial.Magnitude(), 220.0), option.FuelCostEstimateKilograms, 1e-15);
        }

        if (before)
        {
            // No plan burn after the burns: the fuel on board is the tank's quantity to the last bit, and 0.17 m/s is
            // beyond it: ranked after the six of 0.05 m/s, its trial the dry mass
            Assert.All(study.Options, o => Assert.Equal(craft.GetRemainingFuel(), o.FuelAvailableKilograms));
            Assert.All(study.Options.Take(6), o => Assert.True(o.FuelCostEstimateKilograms <= o.FuelAvailableKilograms));
            Assert.All(study.Options.Skip(6), o =>
            {
                Assert.Equal(0.17, o.DeltaVInertial.Magnitude(), 1e-12);
                Assert.True(o.FuelCostEstimateKilograms > o.FuelAvailableKilograms);
                Assert.True(o.RankingScore >= 2e9, $"{o.RankingScore}");
                Assert.Equal(120.0, o.PostManeuverEncounter.ProtectedSpacecraft.GetTotalMass());
            });
        }
        else
        {
            // The later plan burn spends no fuel of the options: every option feasible, its trial the mass at the burn
            // less its fuel
            Assert.All(study.Options, o =>
            {
                Assert.True(o.FuelCostEstimateKilograms <= o.FuelAvailableKilograms);
                Assert.True(o.RankingScore < 2e9, $"{o.RankingScore}");
                Assert.Equal(massAtBurn - o.FuelCostEstimateKilograms, o.PostManeuverEncounter.ProtectedSpacecraft.GetTotalMass(),
                    1e-12);
            });
        }
    }

    [Theory]
    [InlineData(TwoBody)]
    [InlineData(VelocityVerlet)]
    public void EvaluateAvoidance_WithoutAnEngine_TheFuelIsNotEstimated_NoOptionIsInfeasible(string path)
    {
        // Arrange: a spacecraft with a tank and no engine (decision 117 of #668)
        var craft = new Spacecraft(Interlocked.Decrement(ref _nextId), "AvoidanceFuelNoEngine", 120.0, ProtectedStart());
        craft.AddFuelTank(new FuelTank("tank" + -craft.NaifId, 1.0, 0.01));

        // Act
        var study = Evaluate(craft, path, new[] { 0.05, 0.25 }, out _);

        // Assert: a cost of 0, the fuel on board the tank, every option feasible, its trial the mass at the burn on both
        // paths (the two-body trial took the dry mass, 120 kg, before #838)
        Assert.Equal(12, study.Options.Count);
        Assert.All(study.Options, o =>
        {
            Assert.Equal(0.0, o.FuelCostEstimateKilograms);
            Assert.Equal(0.01, o.FuelAvailableKilograms);
            Assert.True(o.RankingScore < 2e9, $"{o.RankingScore}");
        });
        AssertTrialMass(study.Options, _ => craft.GetTotalMass(), craft);
    }

    // The trial spacecraft of each option has the expected mass exactly, and its CDM writes that mass and the
    // area-over-mass terms of it, the exporter's expressions on the coefficients and the area of the spacecraft
    private static void AssertTrialMass(System.Collections.Generic.IEnumerable<AvoidanceOption> options,
        Func<AvoidanceOption, double> expectedMass, Spacecraft craft)
    {
        var export = new CdmExportOptions { AllowStaleCovariance = true };
        Assert.All(options, o =>
        {
            double mass = expectedMass(o);
            Assert.Equal(mass, o.PostManeuverEncounter.ProtectedSpacecraft.GetTotalMass());
            var parameters = o.PostManeuverEncounter.ToCdm(export).Segments[0].Data!.AdditionalParameters!;
            Assert.Equal(mass, parameters.MassKilograms);
            Assert.Equal(craft.DragCoefficient * craft.SectionalArea / mass, parameters.CdAreaOverMass);
            Assert.Equal(craft.SolarRadiationCoefficient * craft.SectionalArea / mass, parameters.CrAreaOverMass);
        });
    }

    private static double Tsiolkovsky(double initialMass, double deltaV, double isp) =>
        initialMass * (1.0 - System.Math.Exp(-deltaV / (isp * IO.Astrodynamics.Constants.StandardGravity)));

    private StateVector ProtectedStart()
    {
        var start = new KeplerianElements(6778137.0, 0.001, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.4, 1.1, 0.3, _earth, Start, Frames.Frame.ICRF)
            .ToStateVector();
        return new StateVector(start.Position, start.Velocity, _earth, Start, Frames.Frame.ICRF, Covariance());
    }

    private static Matrix Covariance() => Matrix.Diagonal(2500.0, 2500.0, 2500.0, 0.01, 0.01, 0.01);

    private Spacecraft NewProtected(double dry, double fuel, double isp)
    {
        var craft = new Spacecraft(Interlocked.Decrement(ref _nextId), "AvoidanceFuel", dry, ProtectedStart());
        var tank = craft.AddFuelTank(new FuelTank("tank" + -craft.NaifId, System.Math.Max(fuel, 1.0), fuel));
        craft.AddEngine(new Engine("engine" + -craft.NaifId, isp, 0.1, tank));
        return craft;
    }

    // The protected spacecraft propagated on the path, a secondary head-on 150 m off at its state 2 h after the start,
    // the encounter analyzed and its avoidance evaluated at a lead time of 10 min
    private AvoidanceStudy Evaluate(Spacecraft craft, string path, double[] magnitudes, out EncounterCase encounter)
    {
        var bodies = new CelestialItem[] { _earth };
        if (path != TwoBody)
        {
            craft.Propagate(PropagationWindow, new PropagationOptions
            {
                Integrator = path == VelocityVerlet ? new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10.0) } : RK78IntegratorOptions.Default,
                OutputStep = TimeSpan.FromSeconds(60.0),
                ThirdBodies = bodies,
                CovariancePropagation = path == Rk78Covariance ? PropagatedCovariance : CovariancePropagationOptions.None
            });
        }

        var atTca = craft.GetEphemeris(Tca, _earth, Frames.Frame.ICRF, Aberration.None);
        var secondary = new Spacecraft(Interlocked.Decrement(ref _nextId), "AvoidanceFuelSecondary", 50.0,
            new StateVector(atTca.Position + atTca.Position.Normalize() * 150.0, atTca.Velocity * -1.0, _earth, atTca.Epoch,
                Frames.Frame.ICRF, Covariance()));
        if (path != TwoBody)
        {
            secondary.Propagate(PropagationWindow, new PropagationOptions
            {
                Integrator = RK78IntegratorOptions.Default, OutputStep = TimeSpan.FromSeconds(60.0), ThirdBodies = bodies,
                CovariancePropagation = CovariancePropagationOptions.None
            });
        }

        encounter = ConjunctionAssessment.Analyze(craft, secondary, PropagationWindow,
            path == Rk78Covariance
                ? new ConjunctionAnalysisOptions { CovariancePropagation = PropagatedCovariance }
                : new ConjunctionAnalysisOptions { CovariancePropagation = CovariancePropagationOptions.None });
        return ConjunctionAssessment.EvaluateAvoidance(encounter, new AvoidanceSearchOptions
        {
            LeadTimes = new[] { LeadTime },
            DeltaVMagnitudesMetersPerSecond = magnitudes,
            MaxReturnedOptions = 24
        });
    }
}
