// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Matrix = IO.Astrodynamics.Math.Matrix;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The reads of an ordered grid (#962): <see cref="PropagationSolution.Sample"/> and the kernel grid of a propagated
/// spacecraft walk the segments and the steps of the solution in order instead of locating each epoch from the end of
/// the solution and by a binary search. Every state, and its covariance in covariance mode, is that of
/// <see cref="PropagationSolution.GetStateVector"/> at its epoch, bit for bit: the reference is the read located from
/// scratch, on both integrators, across impulses and segment boundaries, at the window ends, inside the steps of RK7(8)
/// (its continuous extension, #961, and that of the variational equations, #970), about the Earth (TT seconds) and the
/// Moon (TDB seconds), for windows in TDB and in UTC.
/// </summary>
/// <remarks>
/// The case: a 7 000 km orbit, e = 0.01, i = 0.5 rad, about a point mass from 2024-03-01 12:00 TDB, 1 000 kg dry and
/// 1 000 kg of fuel (Isp 300 s, 10 kg/s); with impulses, an apogee raise to 8 000 km at the first periapsis after 600 s
/// and a perigee raise to 7 200 km at the next apoapsis, so the solution holds three segments. About the Moon, a 2 500 km
/// orbit of the same elements and an apogee raise to 3 000 km.
/// </remarks>
public class OrderedSolutionReadTests
{
    public OrderedSolutionReadTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static readonly Time S = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
    private static int _nextId = -962000;
    private static int NextId() => Interlocked.Decrement(ref _nextId);

    private static readonly CovariancePropagationOptions Propagated = new() { Mode = CovariancePropagationMode.Covariance };

    private static Matrix InitialCovariance() => Matrix.Diagonal(2500.0, 2500.0, 2500.0, 0.01, 0.01, 0.01);

    // A propagated spacecraft and its solution over three hours (four about the Moon, whose orbit lasts 3.1 h)
    private static (Spacecraft Spacecraft, PropagationSolution Solution) Propagate(string integrator, bool impulses,
        bool covariance, bool aboutTheMoon = false)
    {
        var center = new CelestialBody(aboutTheMoon ? PlanetsAndMoons.Moon : PlanetsAndMoons.Earth, Frames.Frame.ICRF, S);
        double a = aboutTheMoon ? 2500e3 : 7000e3;
        var orbit = new KeplerianElements(a, 0.01, 0.5, 0.0, 0.0, 0.0, center, S, Frames.Frame.ICRF).ToStateVector();
        if (covariance)
            orbit = new StateVector(orbit.Position, orbit.Velocity, center, S, Frames.Frame.ICRF, InitialCovariance());

        int id = NextId();
        var spacecraft = new Spacecraft(id, "OR" + -id, 1000.0, orbit, 3000.0, new Clock("OR" + -id, 65536));
        var tank = new FuelTank("ft" + -id, 1000.0, 1000.0, "m", "sn" + -id);
        spacecraft.AddFuelTank(tank);
        var engine = new Engine("eng" + -id, 300.0, 10.0, tank, "m", "sn" + -id);
        spacecraft.AddEngine(engine);
        if (impulses)
        {
            if (aboutTheMoon)
                spacecraft.SetManeuvers(new ApogeeHeightManeuver(3000e3, engine, S.AddSeconds(600.0), TimeSpan.Zero, center));
            else
                spacecraft.SetManeuvers(new ApogeeHeightManeuver(8000e3, engine, S.AddSeconds(600.0), TimeSpan.Zero, center),
                    new PerigeeHeightManeuver(7200e3, engine, S.AddSeconds(600.0), TimeSpan.Zero, center));
        }

        var solution = spacecraft.Propagate(new Window(S, S.AddHours(aboutTheMoon ? 4.0 : 3.0)), new PropagationOptions
        {
            Integrator = integrator == "VV"
                ? new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10.0) }
                : new RK78IntegratorOptions(),
            ThirdBodies = [center],
            CovariancePropagation = covariance ? Propagated : CovariancePropagationOptions.None
        });
        return (spacecraft, solution);
    }

    private static void AssertBitForBit(in Vector3 expected, in Vector3 actual, string what)
    {
        Assert.True(BitConverter.DoubleToInt64Bits(expected.X) == BitConverter.DoubleToInt64Bits(actual.X) &&
                    BitConverter.DoubleToInt64Bits(expected.Y) == BitConverter.DoubleToInt64Bits(actual.Y) &&
                    BitConverter.DoubleToInt64Bits(expected.Z) == BitConverter.DoubleToInt64Bits(actual.Z),
            $"{what}: {actual} instead of {expected}");
    }

    private static void AssertBitForBit(StateVector expected, StateVector actual, string what)
    {
        Assert.True(expected.Epoch.EqualsExact(actual.Epoch), $"{what}: epoch {actual.Epoch} instead of {expected.Epoch}");
        Assert.Same(expected.Observer, actual.Observer);
        Assert.Same(expected.Frame, actual.Frame);
        AssertBitForBit(expected.Position, actual.Position, what + " position");
        AssertBitForBit(expected.Velocity, actual.Velocity, what + " velocity");
        Assert.Equal(expected.Covariance.HasValue, actual.Covariance.HasValue);
        if (expected.Covariance is { } p)
        {
            var q = actual.Covariance!.Value;
            for (int i = 0; i < 6; i++)
            for (int j = 0; j < 6; j++)
                Assert.True(BitConverter.DoubleToInt64Bits(p[i, j]) == BitConverter.DoubleToInt64Bits(q[i, j]),
                    $"{what} covariance [{i}, {j}]: {q[i, j]} instead of {p[i, j]}");
        }
    }

    // Each state of the sample against GetStateVector at its epoch, read in a fresh solution order: the reference reads
    // first, so the extensions it computes are those the sample reads (a read is a function of the step alone)
    private static void AssertSampleIsGetStateVector(PropagationSolution solution, Window window, TimeSpan step)
    {
        StateVector[] expected;
        try
        {
            expected = window.Sample(step, includeEnd: true).Select(solution.GetStateVector).ToArray();
        }
        catch (ArgumentOutOfRangeException)
        {
            // An end a tick after the solution beyond the rounding of its last step: the sample refuses the window
            Assert.Throws<ArgumentOutOfRangeException>("window", () => solution.Sample(window, step));
            return;
        }

        var sample = solution.Sample(window, step);
        Assert.Equal(expected.Length, sample.Count);
        for (int i = 0; i < expected.Length; i++)
            AssertBitForBit(expected[i], sample[i], $"state {i} at {expected[i].Epoch}");
    }

    // The windows of the grids: the solution's, from each impulse (a segment base) to the end, a UTC window, and a window
    // that ends a tick after the solution
    private static IEnumerable<Window> Windows(PropagationSolution solution)
    {
        var window = solution.Window;
        yield return window;
        foreach (var maneuver in solution.Maneuvers)
            yield return new Window(maneuver.Epoch, window.EndDate);
        yield return new Window(window.StartDate.ToUtc().AddSeconds(123.456), window.EndDate.ToUtc().AddSeconds(-1.0));
        yield return new Window(window.StartDate.AddSeconds(-1e-7), window.EndDate.AddSeconds(1e-7));
    }

    // Grid steps shorter than the steps of the integrators (several reads per step), of the order of them, and much longer
    // (the search gallops over many steps)
    private static readonly TimeSpan[] Steps =
        [TimeSpan.FromSeconds(3.7), TimeSpan.FromSeconds(10.0), TimeSpan.FromSeconds(61.3), TimeSpan.FromMinutes(17.0)];

    [Theory]
    [InlineData("VV", false, false)]
    [InlineData("VV", true, false)]
    [InlineData("RK", false, false)]
    [InlineData("RK", true, false)]
    [InlineData("RK", false, true)]
    [InlineData("RK", true, true)]
    public void Sample_IsGetStateVectorBitForBit_AboutTheEarth(string integrator, bool impulses, bool covariance)
    {
        var (_, solution) = Propagate(integrator, impulses, covariance);
        Assert.Equal(impulses ? 3 : 1, solution.Segments.Count);
        Assert.Equal(covariance, solution.GetStateVector(solution.Window.StartDate.AddSeconds(5.0)).Covariance.HasValue);
        foreach (var window in Windows(solution))
        foreach (var step in Steps)
            AssertSampleIsGetStateVector(solution, window, step);
    }

    [Theory]
    [InlineData("VV", true, false)]
    [InlineData("RK", true, false)]
    [InlineData("RK", true, true)]
    public void Sample_IsGetStateVectorBitForBit_AboutTheMoon(string integrator, bool impulses, bool covariance)
    {
        var (_, solution) = Propagate(integrator, impulses, covariance, aboutTheMoon: true);
        Assert.Same(PropagationTimeArgument.Tdb, solution.TimeArgument);
        Assert.Equal(2, solution.Segments.Count);
        foreach (var window in Windows(solution))
        foreach (var step in Steps)
            AssertSampleIsGetStateVector(solution, window, step);
    }

    /// <summary>
    /// A grid whose epochs fall on the segment bases and on the ends of the steps: the epochs the integrators labelled,
    /// read by the walk as by the search (the later segment at an impulse, the stored state at a step end).
    /// </summary>
    [Theory]
    [InlineData("VV")]
    [InlineData("RK")]
    public void TheLabelsOfTheSteps_ReadAsGetStateVector(string integrator)
    {
        var (_, solution) = Propagate(integrator, impulses: true, covariance: false);
        var argument = solution.TimeArgument;
        var epochs = solution.Segments
            .SelectMany(segment => segment.Steps.SelectMany(step => new[]
            {
                argument.EpochAt(segment.BaseEpoch, step.CumulativeTime),
                argument.EpochAt(segment.BaseEpoch, step.CumulativeTime + step.StepSizeSeconds)
            }))
            .ToArray();
        var reader = solution.ReadInOrder();
        foreach (var epoch in epochs)
        {
            var expected = solution.InterpolateAt(epoch);
            var actual = reader.InterpolateAt(epoch);
            AssertBitForBit(expected.position, actual.Position, $"position at {epoch}");
            AssertBitForBit(expected.velocity, actual.Velocity, $"velocity at {epoch}");
        }
    }

    /// <summary>
    /// The reader in any order: an epoch before the segment of the read before is located from scratch, one before the
    /// step of the read before searched from the first step, and an epoch outside the solution clamped as
    /// <see cref="PropagationSolution.InterpolateAt"/> clamps it.
    /// </summary>
    [Theory]
    [InlineData("VV", false)]
    [InlineData("RK", false)]
    [InlineData("RK", true)]
    public void TheReader_InAnyOrder_ReadsAsTheSearch(string integrator, bool covariance)
    {
        var (_, solution) = Propagate(integrator, impulses: true, covariance);
        var window = solution.Window;
        var random = new Random(962);
        var epochs = Enumerable.Range(0, 400)
            .Select(_ => window.StartDate.AddSeconds((random.NextDouble() * 1.02 - 0.01) * window.Length.TotalSeconds))
            .ToArray();
        var reader = solution.ReadInOrder();
        foreach (var epoch in epochs)
        {
            var expected = solution.InterpolateAt(epoch);
            var actual = reader.InterpolateAt(epoch);
            AssertBitForBit(expected.position, actual.Position, $"position at {epoch}");
            AssertBitForBit(expected.velocity, actual.Velocity, $"velocity at {epoch}");
            if (solution.Window.Contains(epoch))
                AssertBitForBit(solution.GetStateVector(epoch), reader.StateVectorAt(epoch), $"state at {epoch}");
        }
    }

    /// <summary>
    /// The kernel grid of a propagated spacecraft (<c>KernelArcs</c>, the SPK of <c>WriteEphemeris</c>): each state of the
    /// grid, and each state filled into a short arc, the solution at its epoch in ICRF, bit for bit; the states before the
    /// impulses, the states of the integrator there (#540), are the impulses' own.
    /// </summary>
    [Theory]
    [InlineData("VV")]
    [InlineData("RK")]
    public void TheKernelGrid_ReadsTheSolution(string integrator)
    {
        var (spacecraft, solution) = Propagate(integrator, impulses: true, covariance: false);
        var impulses = solution.Impulses.Select(impulse => impulse.Epoch).ToArray();
        foreach (var step in Steps)
        {
            var arcs = spacecraft.KernelArcs(solution.Window, step);
            int compared = 0;
            foreach (var state in arcs.SelectMany(arc => arc))
            {
                if (impulses.Any(epoch => epoch.EqualsExact(state.Epoch)))
                    continue;

                var (position, velocity) = solution.InterpolateAt(state.Epoch);
                if (solution.ToIcrfRotation is { } q)
                    (position, velocity) = (position.Rotate(q), velocity.Rotate(q));
                AssertBitForBit(position, state.Position, $"position at {state.Epoch}");
                AssertBitForBit(velocity, state.Velocity, $"velocity at {state.Epoch}");
                compared++;
            }

            Assert.True(compared >= solution.Window.Sample(step, includeEnd: true).Count() - 2 * impulses.Length);
        }
    }

    /// <summary>
    /// The step searched forward from a hint is the step of the binary search, whatever the hint, at the ends of the steps
    /// (the earlier step at a boundary), inside them, before the segment and after it.
    /// </summary>
    [Fact]
    public void TheForwardStepSearch_IsTheBinarySearch()
    {
        var (_, solution) = Propagate("RK", impulses: true, covariance: false);
        foreach (var segment in solution.Segments)
        {
            var steps = segment.Steps;
            var times = new List<double> { -1.0, 0.0, segment.DurationSeconds, segment.DurationSeconds + 1.0 };
            foreach (var step in steps)
            {
                double end = step.CumulativeTime + step.StepSizeSeconds;
                times.Add(step.CumulativeTime);
                times.Add(step.CumulativeTime + 0.37 * step.StepSizeSeconds);
                times.Add(end);
                times.Add(System.Math.BitIncrement(end));
                times.Add(System.Math.BitDecrement(end));
            }

            foreach (double t in times)
            {
                int expected = segment.FindStepIndex(t);
                for (int from = -1; from <= steps.Count + 1; from++)
                    Assert.Equal(expected, segment.FindStepIndex(t, from));
            }
        }
    }
}
