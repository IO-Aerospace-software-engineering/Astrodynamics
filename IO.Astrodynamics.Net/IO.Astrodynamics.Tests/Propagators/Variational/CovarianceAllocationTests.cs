// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Tests.Propagators.Integrators.Forces.Partials;
using Xunit;
using Xunit.Abstractions;
using Matrix = IO.Astrodynamics.Math.Matrix;

namespace IO.Astrodynamics.Tests.Propagators.Variational;

/// <summary>
/// The allocations of a propagation without activation and of an output state with its covariance, the two tests of
/// <see cref="CovariancePropagationApiTests"/> that count the bytes their thread allocates
/// (<c>GC.GetAllocatedBytesForCurrentThread</c>). The class runs alone, after the test classes that run in parallel
/// (<see cref="CovarianceAllocationCollection"/>; #778, #791): each <c>LoadKernels</c> or <c>UnloadKernels</c> of
/// another class raises the generation of the kernel pool, and a static body read on this thread then reads its data
/// again once, 2784 B that the measurement counted. Beside the classes that load kernels (<c>KernelRegistryTests</c>,
/// <c>KernelLoadingTests</c>, <c>SpiceApiTest</c>, <c>SiteTests</c>, <c>KernelBackedSpacecraftTests</c>,
/// <c>KernelWindowSearchTests</c>) the test of a propagation failed in 6 of 12 runs on 40d07d9 (Linux x64, Release,
/// 2026-11-29), each time by a multiple of 2784 B (2784, 8352, 13920), and once in the CI of #840 (−2784 B over 1 h,
/// build-dotnet on Linux): the least of three runs absorbs one such read, not one per run. The tests and their
/// assertions are unchanged.
/// </summary>
[Collection(nameof(CovarianceAllocationCollection))]
public class CovarianceAllocationTests : IClassFixture<PartialsTestCases>
{
    private readonly PartialsTestCases _cases;
    private readonly ITestOutputHelper _output;

    public CovarianceAllocationTests(PartialsTestCases cases, ITestOutputHelper output)
    {
        _cases = cases;
        _output = output;
    }

    private static TimeSystem.Time Start => CovariancePropagationApiTests.Start;

    private static TimeSystem.Window Window => CovariancePropagationApiTests.Window;

    private static TimeSpan Step => CovariancePropagationApiTests.Step;

    private static CovariancePropagationOptions Full => CovariancePropagationApiTests.Full;

    private StateVector Leo => CovariancePropagationApiTests.LeoOf(_cases);

    private CelestialItem[] Bodies => CovariancePropagationApiTests.BodiesOf(_cases);

    private CentralBodyPropagator Propagator(Spacecraft spacecraft, bool rk78, TimeSystem.Window window) =>
        CovariancePropagationApiTests.Propagator(_cases, spacecraft, rk78, window);

    private Spacecraft Spacecraft(int naifId = -1961) => CovariancePropagationApiTests.Spacecraft(_cases, naifId);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutActivation_AnInitialCovarianceAllocatesNothingPerStep(bool rk78)
    {
        // Arrange: a warm-up, then two window lengths, with and without P0
        Propagator(Spacecraft(-2141), rk78, Window).Propagate();
        Propagator(PartialsTestCases.Spacecraft(Leo), rk78, Window).Propagate();

        // Act: the least of three runs, since a shared cache (frame orientations, ephemerides) may be filled once by
        // whichever propagation first reads an epoch, a test of another class included
        long Allocated(Func<Spacecraft> spacecraft, TimeSystem.Window window)
        {
            long least = long.MaxValue;
            for (int run = 0; run < 3; run++)
            {
                var propagator = Propagator(spacecraft(), rk78, window);
                long before = GC.GetAllocatedBytesForCurrentThread();
                propagator.Propagate();
                least = System.Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            return least;
        }

        var longWindow = new TimeSystem.Window(Start, Start.AddHours(3.0));
        long shortDifference = Allocated(() => Spacecraft(-2142), Window) -
                               Allocated(() => PartialsTestCases.Spacecraft(Leo), Window);
        long longDifference = Allocated(() => Spacecraft(-2143), longWindow) -
                              Allocated(() => PartialsTestCases.Spacecraft(Leo), longWindow);
        _output.WriteLine($"{(rk78 ? "RK7(8)" : "VV")}: P0 adds {shortDifference} B over 1 h, {longDifference} B over 3 h");

        // Assert: what P0 adds does not grow with the number of steps
        Assert.Equal(shortDifference, longDifference);
    }

    [Fact]
    public void Covariance_AnOutputStateAllocatesItsResultsOnly()
    {
        // Arrange: a state inside a step, and the same evaluations without the covariance, warmed up
        var solution = Spacecraft().Propagate(Window, new PropagationOptions { Integrator = RK78IntegratorOptions.Default, OutputStep = Step, ThirdBodies = Bodies, AtmosphericDrag = true, SolarRadiationPressure = true, CovariancePropagation = Full });
        var epoch = Start.AddSeconds(1234.5);
        solution.StateAndCovarianceAt(epoch);
        solution.InterpolateAt(epoch);
        var y = new double[48];
        var q = new double[21];
        solution.EvaluateVariational(epoch, y, q);

        // Act: the least of three calls, the steady state. A static body read on this thread after another class's
        // LoadKernels or UnloadKernels reads its data again once (third round of #668), which a single call counts:
        // 3272 B more for StateAndCovarianceAt on Linux (CI run 43748944804, 2026-11-15)
        long Allocated(Action action)
        {
            long least = long.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                action();
                least = System.Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            return least;
        }

        long withCovariance = Allocated(() => solution.StateAndCovarianceAt(epoch));
        long stateOnly = Allocated(() => solution.InterpolateAt(epoch));
        long variational = Allocated(() => solution.EvaluateVariational(epoch, y, q));
        var leo = Leo;
        Allocated(() => _ = new StateVector(leo.Position, leo.Velocity, leo.Observer, epoch, leo.Frame,
            new Matrix(6, 6, new double[36])));
        long results = Allocated(() =>
            _ = new StateVector(leo.Position, leo.Velocity, leo.Observer, epoch, leo.Frame,
                new Matrix(6, 6, new double[36])));
        _output.WriteLine($"State and covariance {withCovariance} B; state alone {stateOnly} B; Y and Q {variational} B; " +
                          $"the state vector, its 36 values and its matrix {results} B");

        // Assert: the evaluation adds nothing to what the shortened step and its results allocate
        Assert.Equal(stateOnly + results, withCovariance);
        Assert.Equal(stateOnly, variational);
    }
}

/// <summary>
/// The collection of <see cref="CovarianceAllocationTests"/>, run alone after the test classes that run in parallel, so
/// that its counts of allocated bytes hold its own propagations only (#778, #791).
/// </summary>
[CollectionDefinition(nameof(CovarianceAllocationCollection), DisableParallelization = true)]
public class CovarianceAllocationCollection;
