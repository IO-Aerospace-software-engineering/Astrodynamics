// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// A probe of the root search of a shadow contact (#445) reads the switching function it bisects alone (#956): the value
/// the evaluation of every function gives at that index, bit for bit, so the steps and the outputs are those of the
/// evaluation of every function.
/// </summary>
public class SwitchingFunctionProbeTests
{
    private static readonly TimeSystem.Time Start = new(2021, 3, 20, 12, 0, 0, TimeScale.TDB);

    private readonly ITestOutputHelper _output;

    public SwitchingFunctionProbeTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    /// <summary>
    /// Each function of the solar radiation pressure alone equals the value of the evaluation of all of them, bit for
    /// bit, over the positions of a LEO and of the far side of the Moon (sunlit, penumbra, umbra, both occulting bodies),
    /// with and without an ephemeris cache.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachFunction_IsTheValueOfTheEvaluationOfAll(bool ephemerisCache)
    {
        // Arrange
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start);
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, Start);
        var spacecraft = new Spacecraft(-9581, "PROBE_SRP", 100.0,
            new StateVector(new Vector3(6778137.0, 0.0, 0.0), new Vector3(0.0, 7700.0, 0.0), earth, Start,
                Frames.Frame.ICRF), sectionalArea: 10.0, solarRadiationCoefficient: 1.5);
        var srp = new SolarRadiationPressure(spacecraft, new CelestialBody[] { earth, moon, Stars.SunBody });
        if (ephemerisCache)
        {
            srp.EphemerisCache = new PropagationEphemerisCache(new Window(Start, Start.AddDays(2.0)),
                new (CelestialItem, Aberration)[] { (Stars.SunBody, Aberration.None), (moon, Aberration.None) }, earth,
                Frames.Frame.ICRF, TimeSpan.FromSeconds(60.0));
        }

        Assert.Equal(4, srp.SwitchingFunctionCount);
        var values = new double[srp.SwitchingFunctionCount];
        var state = new StateVector(Vector3.Zero, Vector3.Zero, earth, Start, Frames.Frame.ICRF);
        int checkedValues = 0;
        int signChanges = 0;

        // Act and assert
        for (int k = 0; k < 400; k++)
        {
            var epoch = Start.AddSeconds(k * 397.3);
            var sun = Stars.SunBody.GetEphemeris(epoch, earth, Frames.Frame.ICRF, Aberration.None).Position;
            var moonPosition = moon.GetEphemeris(epoch, earth, Frames.Frame.ICRF, Aberration.None).Position;
            double angle = k * 0.0157;
            var position = k % 4 == 3
                // Beyond the Moon, on the axis of its shadow, across its penumbra and umbra
                ? moonPosition + (moonPosition - sun).Normalize() * (2.0e6 + 1.0e5 * (k % 7)) +
                  new Vector3(0.0, 0.0, 2.0e5 * System.Math.Sin(angle * 9.0))
                : new Vector3(6778137.0 * System.Math.Cos(angle), 6778137.0 * System.Math.Sin(angle) * 0.6,
                    6778137.0 * System.Math.Sin(angle) * 0.8);
            Integrator.UpdateStateVector(state, position, Vector3.Zero, epoch);
            srp.EvaluateSwitchingFunctions(state, values);
            for (int i = 0; i < values.Length; i++)
            {
                double alone = srp.EvaluateSwitchingFunction(state, i);
                Assert.Equal(BitConverter.DoubleToInt64Bits(values[i]), BitConverter.DoubleToInt64Bits(alone));
                checkedValues++;
            }

            signChanges += values.Count(v => v <= 0.0);
        }

        _output.WriteLine($"{checkedValues} values bit for bit, {signChanges} at or below zero");
        Assert.True(signChanges > 0);
    }

    /// <summary>
    /// The default of <see cref="ForceBase.EvaluateSwitchingFunction"/>, for a force that only evaluates all its functions,
    /// gives the value at the index.
    /// </summary>
    [Fact]
    public void Default_IsTheValueAtTheIndexOfTheEvaluationOfAll()
    {
        // Arrange
        var force = new ThreeFunctions();
        var state = new StateVector(new Vector3(1.0, 2.0, 3.0), Vector3.Zero, Stars.SunBody, Start, Frames.Frame.ICRF);

        // Act and assert
        Assert.Equal(1.0, force.EvaluateSwitchingFunction(state, 0));
        Assert.Equal(-2.0, force.EvaluateSwitchingFunction(state, 1));
        Assert.Equal(3.0, force.EvaluateSwitchingFunction(state, 2));
    }

    /// <summary>
    /// A propagation through two passages of the Earth's shadow (eight contacts) gives the steps and the states every 60 s, bit for bit,
    /// of the same propagation whose probes evaluate every function and take the bisected one, as before #956, both
    /// integrators holding the same forces but that force of the probes.
    /// </summary>
    [Fact]
    public void Propagation_IsThatOfProbesThatEvaluateEveryFunction()
    {
        // Arrange and act
        var (solution, _) = PropagateLeo(-9582, (spacecraft, occulting) => new SolarRadiationPressure(spacecraft, occulting));
        var (reference, probes) = PropagateLeo(-9583,
            (spacecraft, occulting) => new EveryFunctionProbes(spacecraft, occulting));

        // Assert
        _output.WriteLine($"{solution.Segments.Sum(s => s.Steps.Count)} steps, {probes.Count} probes of the reference");
        Assert.True(probes.Count > 0);
        Assert.Equal(reference.Segments.Count, solution.Segments.Count);
        for (int s = 0; s < solution.Segments.Count; s++)
        {
            var steps = solution.Segments[s].Steps;
            var referenceSteps = reference.Segments[s].Steps;
            Assert.Equal(referenceSteps.Count, steps.Count);
            for (int k = 0; k < steps.Count; k++)
            {
                AssertBits(referenceSteps[k].CumulativeTime, steps[k].CumulativeTime);
                AssertBits(referenceSteps[k].StepSizeSeconds, steps[k].StepSizeSeconds);
                AssertBits(referenceSteps[k].EndPosition, steps[k].EndPosition);
                AssertBits(referenceSteps[k].EndVelocity, steps[k].EndVelocity);
            }
        }

        var grid = solution.Sample(solution.Window, TimeSpan.FromSeconds(60.0));
        var referenceGrid = reference.Sample(reference.Window, TimeSpan.FromSeconds(60.0));
        Assert.Equal(referenceGrid.Count, grid.Count);
        for (int i = 0; i < grid.Count; i++)
        {
            Assert.True(referenceGrid[i].Epoch.EqualsExact(grid[i].Epoch));
            AssertBits(referenceGrid[i].Position, grid[i].Position);
            AssertBits(referenceGrid[i].Velocity, grid[i].Velocity);
        }
    }

    // The LEO of ShadowContactStepBoundaryTests (400 km, 51.6°, EGM2008 10×10, the Moon, NRLMSISE-00, A/m 0.1 m²/kg, Cr
    // 1.5) over 3 h, its forces given to an RK7(8) at 1e-11, the solar radiation pressure from srp
    private static (PropagationSolution Solution, EveryFunctionProbes Probes) PropagateLeo(int naifId,
        Func<Spacecraft, CelestialBody[], SolarRadiationPressure> srp)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start, GeopotentialModelParameters.Egm2008(10),
            new Nrlmsise00Model(SpaceWeather.Nominal));
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, Start);
        var orbit = new StateVector(new Vector3(6778137.0, 0.0, 0.0), new Vector3(0.0, 4751.0, 5993.0), earth, Start,
            Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(naifId, "PROBE" + -naifId, 100.0, orbit, sectionalArea: 10.0, dragCoefficient: 2.2,
            solarRadiationCoefficient: 1.5);
        var integrator = new RK78Integrator(1e-11, 1e-11, 60.0, 1e-3, 300.0);
        var solarRadiation = srp(spacecraft, new[] { earth, moon });
        integrator.AddForce(new GravitationalAcceleration(earth));
        integrator.AddForce(new ThirdBodyPerturbation(moon, earth));
        integrator.AddForce(new AtmosphericDrag(spacecraft, earth));
        integrator.AddForce(solarRadiation);
        var solution = new CentralBodyPropagator(new Window(Start, Start.AddHours(3.0)), spacecraft, integrator).Propagate();
        return (solution, solarRadiation as EveryFunctionProbes);
    }

    private static void AssertBits(double expected, double actual) =>
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));

    private static void AssertBits(in Vector3 expected, in Vector3 actual)
    {
        AssertBits(expected.X, actual.X);
        AssertBits(expected.Y, actual.Y);
        AssertBits(expected.Z, actual.Z);
    }

    // The probes before #956: every function evaluated, the one bisected taken
    private sealed class EveryFunctionProbes : SolarRadiationPressure
    {
        internal EveryFunctionProbes(Spacecraft spacecraft, CelestialBody[] occultingBodies)
            : base(spacecraft, occultingBodies)
        {
        }

        internal int Count { get; private set; }

        internal override double EvaluateSwitchingFunction(StateVector stateVector, int index)
        {
            Count++;
            Span<double> values = stackalloc double[SwitchingFunctionCount];
            EvaluateSwitchingFunctions(stateVector, values);
            return values[index];
        }
    }

    // A force of three switching functions, 1, -2 and 3, without an evaluation of one alone
    private sealed class ThreeFunctions : ForceBase
    {
        public override Vector3 Apply(StateVector stateVector) => Vector3.Zero;

        internal override int SwitchingFunctionCount => 3;

        internal override void EvaluateSwitchingFunctions(StateVector stateVector, Span<double> values)
        {
            values[0] = 1.0;
            values[1] = -2.0;
            values[2] = 3.0;
        }
    }
}
