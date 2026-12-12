// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// The spacecraft, settings and atmospheric hooks of the tests of the integrity of a run (step 3 of #850: the run guard of
/// #793, the attitudes a stopped or thrown run did not reach of #794, the impulse executed all or nothing of #807).
/// </summary>
/// <remarks>
/// The hooks are atmospheric models given as <see cref="PropagationOptions.Atmosphere"/> with drag on, read by the force
/// model at the epochs the integration reaches: they hold a run at an epoch until released (<see cref="HoldingAtmosphere"/>),
/// cancel its token (<see cref="StoppingAtmosphere"/>) or throw (<see cref="ThrowingAtmosphere"/>) there. Each reads the
/// U.S. Standard Atmosphere 1976, so a run with one is bit for bit a run with another that never acts.
/// </remarks>
internal static class RunIntegrityFixtures
{
    internal static readonly TimeSystem.Time Epoch = new(2021, 1, 1, 12, 0, 0, TimeScale.TDB);
    // The step of the grids the runs are compared on (PropagationSolution.Sample, the output step of 11.x), of the SPK
    // their spacecraft write and of the samples of a TlePropagator
    internal static readonly TimeSpan Output = TimeSpan.FromSeconds(60.0);

    // The states of a solution every Output over its window, bit for bit those of an equal run
    internal static IReadOnlyList<StateVector> Grid(PropagationSolution solution) => solution.Sample(solution.Window, Output);

    // How long a test waits for a hook before it fails, never reached when the code is right
    internal static readonly TimeSpan HookTimeout = TimeSpan.FromMinutes(2.0);

    private static int _nextId = -850300;
    internal static int NextId() => Interlocked.Decrement(ref _nextId);

    internal static Window Hours(double hours) => new(Epoch, Epoch.AddHours(hours));

    // An Earth of its own, without an atmospheric model, so that the option fills it
    internal static CelestialBody NewEarth() => new(PlanetsAndMoons.Earth);

    internal static IntegratorOptions Integrator(string kind) => kind == "RK"
        ? RK78IntegratorOptions.Default
        : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10.0) };

    internal static PropagationOptions RunOptions(string kind, IAtmosphericModel atmosphere = null) => new()
    {
        Integrator = Integrator(kind),
        AtmosphericDrag = true,
        Atmosphere = atmosphere ?? new HoldingAtmosphere(null),
        CovariancePropagation = CovariancePropagationOptions.None
    };

    /// <summary>
    /// A spacecraft at perigee at the start (6700 km, 8000 m/s, period 1.7 h), with a tank of <paramref name="fuel"/> kg
    /// of 1000 kg and an engine of <paramref name="fuelFlow"/> kg/s; no plan.
    /// </summary>
    internal static (Spacecraft Spacecraft, Engine Engine) NewSpacecraft(CelestialBody earth, double fuel = 1000.0,
        double fuelFlow = 10.0, Matrix? covariance = null)
    {
        int id = NextId();
        var state = new StateVector(new Vector3(6700000.0, 0.0, 0.0), new Vector3(0.0, 8000.0, 0.0), earth, Epoch,
            Frames.Frame.ICRF, covariance);
        var spacecraft = new Spacecraft(id, $"RI{-id}", 100.0, state, 10000.0, new Clock($"riclk{-id}", 65536), 10.0, 2.2);
        var tank = new FuelTank($"ft{-id}", 1000.0, fuel, "model", "sn");
        spacecraft.AddFuelTank(tank);
        var engine = new Engine($"eng{-id}", 300.0, fuelFlow, tank, "model", "sn");
        spacecraft.AddEngine(engine);
        return (spacecraft, engine);
    }

    /// <summary>
    /// SSB mode: the spacecraft of <see cref="NewSpacecraft"/> about the solar system barycentre, at the same place about
    /// an Earth whose atmosphere is <paramref name="atmosphere"/>, listed as a third body so that its atmosphere gives the
    /// drag and the maneuvers take it as their centre; and the settings of a run of it.
    /// </summary>
    internal static (Spacecraft Spacecraft, Engine Engine, CelestialBody Earth, Func<string, PropagationOptions> Options)
        NewSsbSpacecraft(IAtmosphericModel atmosphere, double fuel = 1000.0, double fuelFlow = 10.0)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, atmosphericModel: atmosphere ?? new HoldingAtmosphere(null));
        var ssb = Barycenters.SolarSystemBarycenter;
        var earthState = earth.GetGeometricStateRelativeTo(Epoch, ssb);
        var state = new StateVector(earthState.Position + new Vector3(6700000.0, 0.0, 0.0),
            earthState.Velocity + new Vector3(0.0, 8000.0, 0.0), ssb, Epoch, Frames.Frame.ICRF);
        int id = NextId();
        var spacecraft = new Spacecraft(id, $"RI{-id}", 100.0, state, 10000.0, new Clock($"riclk{-id}", 65536), 10.0, 2.2);
        var tank = new FuelTank($"ft{-id}", 1000.0, fuel, "model", "sn");
        spacecraft.AddFuelTank(tank);
        var engine = new Engine($"eng{-id}", 300.0, fuelFlow, tank, "model", "sn");
        spacecraft.AddEngine(engine);
        PropagationOptions Options(string kind) => new()
        {
            Integrator = Integrator(kind),
            ThirdBodies = [earth],
            AtmosphericDrag = true,
            CovariancePropagation = CovariancePropagationOptions.None
        };

        return (spacecraft, engine, earth, Options);
    }

    /// <summary>An apogee raise to 9000 km at the first perigee after 600 s, about 1.7 h after the start (13:42 TDB).</summary>
    internal static ApogeeHeightManeuver ApogeeRaise(CelestialBody earth, Engine engine) =>
        new(9000000.0, engine, Epoch.AddSeconds(600.0), TimeSpan.Zero, earth);

    internal static double Fuel(Spacecraft spacecraft) => spacecraft.FuelTanks.Sum(tank => tank.Quantity);

    internal static void AssertSameStates(IReadOnlyList<StateVector> expected, IReadOnlyList<StateVector> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.True(expected[i].Epoch.EqualsExact(actual[i].Epoch), $"epoch {i}");
            Assert.Equal(expected[i].Position, actual[i].Position);
            Assert.Equal(expected[i].Velocity, actual[i].Velocity);
        }
    }

    // What C2 of lot L4 of #668 leaves after a stopped run, and step 3 of #850 after a thrown one, the maneuvers aside
    internal static void AssertLeftAsAStoppedRun(Spacecraft spacecraft)
    {
        Assert.Empty(spacecraft.PropagatedStates);
        Assert.Empty(((SpacecraftFrame)spacecraft.Frame).AttitudeNodes());
        Assert.False(spacecraft.IsPropagated);
        Assert.Null(spacecraft.LastPropagation);
        Assert.Null(spacecraft.LastForceModel);
    }

    /// <summary>
    /// The U.S. Standard Atmosphere 1976, which acts once, at the first density read at or after
    /// <paramref name="threshold"/> (never when null): it runs <see cref="OnHold"/> on the thread of the run when set, and
    /// otherwise signals <see cref="Reached"/> and holds the run until <see cref="Release"/> is set.
    /// </summary>
    internal sealed class HoldingAtmosphere(TimeSystem.Time? threshold) : IAtmosphericModel
    {
        private readonly EarthStandardAtmosphere _standard = new();
        private int _acted;

        internal ManualResetEventSlim Reached { get; } = new(false);
        internal ManualResetEventSlim Release { get; } = new(false);
        internal Action OnHold { get; init; }

        private void Read(IAtmosphericContext context)
        {
            if (threshold is not { } at || context.Epoch is not { } epoch || epoch < at ||
                Interlocked.Exchange(ref _acted, 1) != 0)
            {
                return;
            }

            if (OnHold != null)
            {
                OnHold();
                return;
            }

            Reached.Set();
            if (!Release.Wait(HookTimeout))
            {
                throw new TimeoutException("The held run was never released.");
            }
        }

        // Waits until the run holds, or fails
        internal void WaitHeld()
        {
            Assert.True(Reached.Wait(HookTimeout), "The run never reached its hold.");
        }

        public IO.Astrodynamics.Atmosphere.Atmosphere GetAtmosphere(IAtmosphericContext context)
        {
            Read(context);
            return _standard.GetAtmosphere(context);
        }

        public double GetTemperature(IAtmosphericContext context) => _standard.GetTemperature(context);

        public double GetPressure(IAtmosphericContext context) => _standard.GetPressure(context);

        public double GetDensity(IAtmosphericContext context)
        {
            Read(context);
            return _standard.GetDensity(context);
        }
    }

    /// <summary>The U.S. Standard Atmosphere 1976, which cancels <paramref name="source"/> at the first density read at or after
    /// <paramref name="threshold"/>.</summary>
    internal static HoldingAtmosphere StoppingAtmosphere(CancellationTokenSource source, TimeSystem.Time threshold) =>
        new(threshold) { OnHold = source.Cancel };

    /// <summary>The U.S. Standard Atmosphere 1976, which throws <see cref="ForcedFailure"/> at the first density read at or
    /// after <paramref name="threshold"/>.</summary>
    internal static HoldingAtmosphere ThrowingAtmosphere(TimeSystem.Time threshold) =>
        new(threshold) { OnHold = () => throw new ForcedFailure() };

    /// <summary>The failure a hook forces, which no code of the library throws.</summary>
    internal sealed class ForcedFailure() : Exception("A failure forced by the test.");
}
