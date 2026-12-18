// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Propagator.Forces;
using Xunit;

namespace IO.Astrodynamics.Tests.Propagators.Integrators.Forces.Partials;

/// <summary>
/// The allocations of the partials of the radiation pressures with the ephemeris cache, the tests of
/// <see cref="RadiationPressurePartialsTests"/> and <see cref="ShadowFunctionPartialsTests"/> that count the bytes their
/// thread allocates (<c>GC.GetAllocatedBytesForCurrentThread</c>). The class runs alone, after the test classes that run in
/// parallel (<see cref="RadiationPressureAllocationCollection"/>; #1015): SRP reads the angular size of the Sun from the
/// static <c>Stars.SunBody</c>, whose data hold for the generation of the kernel pool they were read at, and each
/// <c>LoadKernels</c> or <c>UnloadKernels</c> of another class raises that generation, so the next call reads the data of
/// the Sun again once, 2864 B on this thread. The generation, 5170 to 46371 when these tests ran in three parallel runs of
/// the project (Linux x64, Release, 2026-12-18), changed once between the warm-up and the measured call of the SRP
/// partials in the CI of #1010 (build-dotnet on Linux, 2864 B); raised between the two calls, it gives 2864 B (3040 B at
/// the first such read of the process), and 0 B for the thermal pressure, which reads no static body. The tests and their
/// assertions are unchanged.
/// </summary>
[Collection(nameof(RadiationPressureAllocationCollection))]
public class RadiationPressureAllocationTests : IClassFixture<PartialsTestCases>
{
    private readonly PartialsTestCases _cases;

    public RadiationPressureAllocationTests(PartialsTestCases cases)
    {
        _cases = cases;
    }

    [Fact]
    public void AnalyticPartials_WithTheEphemerisCache_AllocateNothing()
    {
        // Arrange
        var state = PartialsTestCases.State(PartialsTestCases.Leo400, _cases.Earth);
        var spacecraft = PartialsTestCases.Spacecraft(state);
        var context = ForceEvaluationContext.FromSpacecraft(spacecraft);
        var cache = PartialsTestCases.Cache(_cases.Earth, _cases.Sun, _cases.Moon);
        ForceBase[] forces =
        {
            new SolarRadiationPressure(spacecraft, new[] { _cases.Earth, _cases.Moon }) { EphemerisCache = cache },
            new ThermalRadiationPressure(spacecraft, _cases.Earth) { EphemerisCache = cache }
        };
        var dadr = new double[9];
        var dadv = new double[9];

        foreach (var force in forces)
        {
            force.AccumulateStatePartials(state, context, dadr, dadv);

            // Act
            long before = GC.GetAllocatedBytesForCurrentThread();
            force.AccumulateStatePartials(state, context, dadr, dadv);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            // Assert
            Assert.Equal(0, allocated);
        }
    }

    [Theory]
    [InlineData(PartialsTestCases.Leo400)]
    [InlineData(PartialsTestCases.Geo)]
    public void Penumbra_WithTheEphemerisCache_AllocateNothing(string orbit)
    {
        // Arrange
        var state = PenumbraStates.At(_cases, orbit, PenumbraStates.AngleOfShadowFraction(_cases, orbit, 0.5));
        var spacecraft = PartialsTestCases.Spacecraft(state);
        var context = ForceEvaluationContext.FromSpacecraft(spacecraft);
        var force = new SolarRadiationPressure(spacecraft, new[] { _cases.Earth, _cases.Moon })
        {
            EphemerisCache = PartialsTestCases.Cache(_cases.Earth, _cases.Sun, _cases.Moon)
        };
        var dadr = new double[9];
        var dadv = new double[9];
        force.AccumulateStatePartials(state, context, dadr, dadv);

        // Act
        long before = GC.GetAllocatedBytesForCurrentThread();
        force.AccumulateStatePartials(state, context, dadr, dadv);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.Equal(0, allocated);
    }
}

/// <summary>
/// The collection of <see cref="RadiationPressureAllocationTests"/>, run alone after the test classes that run in parallel:
/// no other class loads or unloads a kernel between the warm-up and the measured call, so that the counts of allocated
/// bytes hold the partials only (#1015).
/// </summary>
[CollectionDefinition(nameof(RadiationPressureAllocationCollection), DisableParallelization = true)]
public class RadiationPressureAllocationCollection;
