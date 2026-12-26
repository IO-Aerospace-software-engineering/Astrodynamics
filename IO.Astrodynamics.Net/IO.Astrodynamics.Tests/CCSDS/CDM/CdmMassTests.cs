// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Matrix = IO.Astrodynamics.Math.Matrix;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.CCSDS.CDM;

/// <summary>
/// The mass a CDM gives is that at the encounter (#1100): the burns of the plan placed after it have not been done there.
/// The expected masses are Tsiolkovsky's closed form, m0 exp(−Δv / (Isp g0)).
/// </summary>
public class CdmMassTests
{
    private const double Mass = 1000.0;
    private const double Isp = 220.0;
    private static readonly TimeSystem.Time Start = new(2026, 3, 1, 0, 0, 0, TimeScale.TDB);
    private static readonly TimeSystem.Time Tca = Start.AddHours(2.0);
    private static readonly Window Window = new(Start, Start.AddHours(3.0));
    private static readonly CovariancePropagationOptions Propagated = new() { Mode = CovariancePropagationMode.Covariance };
    private static int _nextId = -881100;
    private readonly CelestialBody _earth;

    public CdmMassTests()
    {
        TestKernels.EnsureSolarSystem();
        _earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start);
    }

    private static double After(double deltaV) => Mass * System.Math.Exp(-deltaV / (Isp * IO.Astrodynamics.Constants.StandardGravity));

    private Spacecraft Craft(StateVector state)
    {
        var craft = new Spacecraft(Interlocked.Decrement(ref _nextId), "CdmMass", 900.0, state, sectionalArea: 4.0, dragCoefficient: 2.1, solarRadiationCoefficient: 1.3);
        var tank = craft.AddFuelTank(new FuelTank("tank", 100.0, 100.0));
        craft.AddEngine(new Engine("engine", Isp, 1.0, tank));
        return craft;
    }

    private static DeltaVManeuver Burn(TimeSystem.Time epoch, double deltaV) => new(epoch, new Vector3(0.0, deltaV, 0.0), DeltaVAxes.Rtn);

    [Theory]
    [InlineData("rk78")]
    [InlineData("rk78-covariance")]
    [InlineData("velocity-verlet")]
    public void ToCdm_Mass_IsThatAtTheEncounter_NotAtTheEndOfThePropagation(string path)
    {
        // Arrange: the protected object burns 1 m/s an hour before the encounter and 2 m/s 30 min after it, the other
        // object 1 m/s 30 min after it
        var options = new PropagationOptions
        {
            Integrator = path == "velocity-verlet" ? new VVIntegratorOptions { Step = TimeSpan.FromSeconds(5.0) } : RK78IntegratorOptions.Default,
            CovariancePropagation = path == "rk78-covariance" ? Propagated : CovariancePropagationOptions.None
        };
        var covariance = Matrix.Diagonal(2500.0, 2500.0, 2500.0, 0.01, 0.01, 0.01);
        var orbit = new KeplerianElements(6978137.0, 0.001, 0.9, 0.4, 1.1, 0.3, _earth, Start, Frames.Frame.ICRF).ToStateVector();
        var first = Craft(new StateVector(orbit.Position, orbit.Velocity, _earth, Start, Frames.Frame.ICRF, covariance));
        first.SetManeuvers(Burn(Tca.AddHours(-1.0), 1.0), Burn(Tca.AddMinutes(30.0), 2.0));
        first.Propagate(Window, options);

        // The other one head-on, 100 m above at the encounter, brought back to the start on its two-body orbit
        var met = first.GetEphemeris(Tca, _earth, Frames.Frame.ICRF, Aberration.None).ToStateVector();
        var back = new StateVector(met.Position + met.Position.Normalize() * 100.0, met.Velocity * -1.0, _earth, met.Epoch, Frames.Frame.ICRF)
            .AtEpoch(Start).ToStateVector();
        var second = Craft(new StateVector(back.Position, back.Velocity, _earth, Start, Frames.Frame.ICRF, covariance));
        second.SetManeuvers(Burn(Tca.AddMinutes(30.0), 1.0));
        second.Propagate(Window, options);

        // Act
        var encounter = ConjunctionAssessment.Analyze(first, second, new Window(Tca.AddMinutes(-10.0), Tca.AddMinutes(10.0)),
            new ConjunctionAnalysisOptions { CovariancePropagation = options.CovariancePropagation });
        var cdm = encounter.ToCdm(new CdmExportOptions { AllowStaleCovariance = true });

        // Assert: one burn done by then for the first, none for the second, whatever their masses at the end
        Assert.InRange((encounter.Tca - Tca).Duration().TotalSeconds, 0.0, 1.0);
        Assert.Equal(After(3.0), first.GetTotalMass(), 1e-9);
        Assert.Equal(After(1.0), second.GetTotalMass(), 1e-9);
        double[] expected = [After(1.0), Mass];
        for (int k = 0; k < 2; k++)
        {
            var parameters = cdm.Segments[k].Data!.AdditionalParameters!;
            Assert.Equal(expected[k], parameters.MassKilograms!.Value, 1e-9);
            Assert.Equal(2.1 * 4.0 / expected[k], parameters.CdAreaOverMass!.Value, 1e-14);
            Assert.Equal(1.3 * 4.0 / expected[k], parameters.CrAreaOverMass!.Value, 1e-14);
        }
    }
}
