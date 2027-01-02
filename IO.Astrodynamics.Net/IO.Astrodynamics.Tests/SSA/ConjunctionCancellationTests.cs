// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The conjunction analysis stopped by its token, whatever it is computing (the rule of <c>CancellationTests</c> for a propagation): the
/// states of the search, the replay of the variational equations, the propagations of the non-linearity index and of the burns, the
/// probability. The exception carries the token of the caller, and a token that is not cancelled changes no bit.
/// </summary>
/// <remarks>
/// The stop is placed by what the analysis calls: the air of the propagations (<see cref="StoppingAtmosphere"/>), whose density each force
/// evaluation of a replay or of a burn reads, and an object that gives its states (<see cref="StoppingObject"/>). Both count
/// what is still read after it.
/// </remarks>
public class ConjunctionCancellationTests : IClassFixture<ConjunctionCovarianceCase>
{
    // One step of the integrator at most: its 13 stages, each with the finite differences of the drag, and what its end reads
    private const int ReadsOfAStep = 13 * 10;

    private static readonly Window Screening = new(ConjunctionCovarianceCase.Tca.AddHours(-3.0), ConjunctionCovarianceCase.Tca.AddHours(1.0));

    private static readonly AvoidanceSearchOptions Grid = new()
    {
        LeadTimes = [TimeSpan.FromHours(1.0), TimeSpan.FromHours(2.0)], DeltaVMagnitudesMetersPerSecond = [0.1], MaxReturnedOptions = 100
    };

    private readonly ConjunctionCovarianceCase _case;
    private readonly ITestOutputHelper _output;

    public ConjunctionCancellationTests(ConjunctionCovarianceCase @case, ITestOutputHelper output)
    {
        _case = @case;
        _output = output;
    }

    private Spacecraft Propagated(int naifId, StateVector start, IAtmosphericModel atmosphere = null)
    {
        var spacecraft = ConjunctionCovarianceCase.NewSpacecraft(naifId, start);
        spacecraft.Propagate(ConjunctionCovarianceCase.PropagationWindow, new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 },
            AtmosphericDrag = atmosphere != null, Atmosphere = atmosphere, CovariancePropagation = CovariancePropagationOptions.None
        });
        return spacecraft;
    }

    private static StateVector Bare(StateVector state) => new(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame);

    private static void AssertSame(EncounterCase expected, EncounterCase actual)
    {
        LabelAssert.Equal(expected.Tca, actual.Tca);
        Assert.Equal(expected.MissDistanceMeters, actual.MissDistanceMeters);
        Assert.NotNull(expected.ProbabilityOfCollision);
        Assert.Equal(expected.ProbabilityOfCollision, actual.ProbabilityOfCollision);
        Assert.Equal(expected.EncounterState.QualityFlags, actual.EncounterState.QualityFlags);
    }

    [Fact]
    public void TheToken_IsTheLastParameter_OptionalAndCancellable_OfTheMethodsThatCompute()
    {
        var methods = new[] { typeof(ConjunctionAssessment), typeof(CollisionProbability) }
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)).ToList();

        Assert.Equal(12, methods.Count);
        foreach (var method in methods.Where(method => method.Name != nameof(CollisionProbability.Foster2D)))
        {
            var last = method.GetParameters()[^1];
            Assert.Equal((typeof(CancellationToken), "cancellationToken", true), (last.ParameterType, last.Name, last.IsOptional));
        }
    }

    [Fact]
    public void ATokenAlreadyCancelled_StopsEveryMethod_AndOneThatIsNotChangesNothing()
    {
        // Arrange
        var (first, second) = (Propagated(-9600, _case.ProtectedStart), Propagated(-9601, _case.SecondaryStart));
        var (trajectory1, trajectory2) = (first.LastPropagation, second.LastPropagation);
        using var live = new CancellationTokenSource();
        var encounter = ConjunctionAssessment.Analyze(first, second, Screening);
        var (state1, state2) = (encounter.ProtectedState, encounter.SecondaryState);

        var encounters = new Func<CancellationToken, IReadOnlyList<EncounterCase>>[]
        {
            token => ConjunctionAssessment.Screen(first, [second], Screening, null, token),
            token => [ConjunctionAssessment.Analyze(first, second, Screening, null, token)],
            token => [ConjunctionAssessment.Analyze(first, trajectory1, second, trajectory2, Screening, null, token)],
            token => ConjunctionAssessment.AnalyzeAll(first, second, Screening, null, token),
            token => ConjunctionAssessment.AnalyzeAll(first, trajectory1, second, trajectory2, Screening, null, token),
            token => ConjunctionAssessment.EvaluateAvoidance(encounter, Grid, token).Options.Select(option => option.PostManeuverEncounter).ToList()
        };
        var probabilities = new Func<CancellationToken, double?>[]
        {
            token => CollisionProbability.Of(state1, state2, 10.0, token),
            token => CollisionProbability.FrisbeeMax(state1, Bare(state2), 10.0, token),
            token => CollisionProbability.ScaledMax(state1, state2, 10.0, 1000.0, token),
            token => CollisionProbability.ScaledMax(encounter, 1000.0, token),
            token => CollisionProbability.WithRadius(encounter, 10.0, token)
        };

        // Act, Assert: the same bits with a token that is not cancelled
        foreach (var compute in encounters)
        {
            var (without, with) = (compute(CancellationToken.None), compute(live.Token));
            Assert.NotEmpty(without);
            Assert.Equal(without.Count, with.Count);
            Assert.All(without.Zip(with), pair => AssertSame(pair.First, pair.Second));
        }

        foreach (var compute in probabilities)
        {
            Assert.True(compute(CancellationToken.None) > 0.0);
            Assert.Equal(compute(CancellationToken.None), compute(live.Token));
        }

        live.Cancel();
        Assert.All(encounters, compute => Assert.Equal(live.Token, Assert.Throws<OperationCanceledException>(() => compute(live.Token)).CancellationToken));
        Assert.All(probabilities, compute => Assert.Equal(live.Token, Assert.Throws<OperationCanceledException>(() => compute(live.Token)).CancellationToken));

        // The spacecraft are as they were: an analysis of them still gives the same encounter
        AssertSame(encounter, ConjunctionAssessment.Analyze(first, second, Screening));
    }

    /// <summary>
    /// Stopped in the air of the replay of the variational equations, of the propagations of the non-linearity index and of those of the burns, at
    /// every tenth of what they read.
    /// </summary>
    [Theory]
    [InlineData(false, -9610)]
    [InlineData(true, -9620)]
    public void InAPropagation_TheAnalysisStopsWithinAStep(bool burns, int naifId)
    {
        // Arrange
        var air = new StoppingAtmosphere();
        var (first, second) = (Propagated(naifId, _case.ProtectedStart, air), Propagated(naifId - 1, _case.SecondaryStart));
        var encounter = ConjunctionAssessment.Analyze(first, second, Screening);
        void Compute(CancellationToken token)
        {
            if (burns)
            {
                ConjunctionAssessment.EvaluateAvoidance(encounter, Grid, token);
            }
            else
            {
                ConjunctionAssessment.Analyze(first, second, Screening, null, token);
            }
        }

        int reads = air.Count(() => Compute(CancellationToken.None));
        Assert.True(reads > 20 * ReadsOfAStep, $"{reads} reads");

        // Act
        int most = 0;
        for (int i = 0; i < 10; i++)
        {
            using var source = new CancellationTokenSource();
            air.StopAt(reads * i / 10 + 1, source);
            var stopped = Assert.Throws<OperationCanceledException>(() => Compute(source.Token));

            // Assert
            Assert.Equal(source.Token, stopped.CancellationToken);
            most = System.Math.Max(most, air.ReadsAfterTheStop);
        }

        _output.WriteLine($"{reads} reads of the air, at most {most} after a stop");
        Assert.InRange(most, 0, ReadsOfAStep);

        // The force model of the two is free and whole again
        AssertSame(encounter, ConjunctionAssessment.Analyze(first, second, Screening));
    }

    /// <summary>
    /// Stopped while the states of an object are read, at every tenth of them, the last one included: what follows it stops.
    /// </summary>
    [Fact]
    public void InTheSearch_TheAnalysisStopsAtTheNextState()
    {
        // Arrange
        var first = Propagated(-9630, _case.ProtectedStart);
        var second = new StoppingObject(-9631, _case.SecondaryStart);
        int reads = second.Count(() => ConjunctionAssessment.Analyze(first, second, Screening));
        Assert.True(reads > 50, $"{reads} reads");

        foreach (int at in Enumerable.Range(0, 10).Select(i => reads * i / 10 + 1).Append(reads))
        {
            // Act
            using var source = new CancellationTokenSource();
            second.StopAt(at, source);
            var stopped = Assert.Throws<OperationCanceledException>(() => ConjunctionAssessment.Analyze(first, second, Screening, null, source.Token));

            // Assert
            Assert.Equal(source.Token, stopped.CancellationToken);
            Assert.Equal(0, second.ReadsAfterTheStop);
        }
    }

    /// <summary>
    /// Stopped in the probability itself, on two objects of NASA that stay together, where it takes the longest: the greatest with one
    /// uncertainty and the greatest with reduced ones.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InAProbability_TheSearchStops(bool single)
    {
        // Arrange
        var row = NasaEncounter.Read("encounters.csv").Single(encounter => encounter.Id == "000048901_conj_000048903_20211219_182317_20211217_232706");
        var cdm = Cdm.Parse(row.Message());
        var (state1, state2) = (cdm.ToStateVector(CdmObjectRole.Object1), cdm.ToStateVector(CdmObjectRole.Object2));
        double? Compute(CancellationToken token) => single
            ? CollisionProbability.FrisbeeMax(state1, Bare(state2), row["HBR_m"], token)
            : CollisionProbability.ScaledMax(state1, state2, row["HBR_m"], 1000.0, token);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.NotNull(Compute(CancellationToken.None));
        var whole = clock.Elapsed;

        // Act: at a tenth of it, from a thread of its own, which the other tests do not hold
        using var source = new CancellationTokenSource();
        var stop = new Thread(() =>
        {
            Thread.Sleep(whole / 10.0);
            source.Cancel();
        });
        clock.Restart();
        stop.Start();
        var stopped = Assert.Throws<OperationCanceledException>(() => Compute(source.Token));
        stop.Join();

        // Assert
        _output.WriteLine($"{whole.TotalMilliseconds:F0} ms, stopped at {clock.ElapsedMilliseconds} ms");
        Assert.Equal(source.Token, stopped.CancellationToken);
    }

    // What counts its reads, and cancels a token at one of them
    private sealed class Counter
    {
        private CancellationTokenSource _source;
        private int _reads;
        private int _stop;

        internal int ReadsAfterTheStop => System.Math.Max(0, _reads - _stop);

        internal void StopAt(int read, CancellationTokenSource source) => (_reads, _stop, _source) = (0, read, source);

        internal int Count(Action action)
        {
            (_reads, _source) = (0, null);
            action();
            return _reads;
        }

        internal void Read()
        {
            if (++_reads == _stop)
            {
                _source?.Cancel();
            }
        }
    }

    private sealed class StoppingAtmosphere : IAtmosphericModel
    {
        private readonly EarthStandardAtmosphere _standard = new();
        private readonly Counter _counter = new();

        internal int ReadsAfterTheStop => _counter.ReadsAfterTheStop;

        internal void StopAt(int read, CancellationTokenSource source) => _counter.StopAt(read, source);

        internal int Count(Action action) => _counter.Count(action);

        public IO.Astrodynamics.Atmosphere.Atmosphere GetAtmosphere(IAtmosphericContext context) => _standard.GetAtmosphere(context);

        public double GetTemperature(IAtmosphericContext context) => _standard.GetTemperature(context);

        public double GetPressure(IAtmosphericContext context) => _standard.GetPressure(context);

        public double GetDensity(IAtmosphericContext context)
        {
            _counter.Read();
            return _standard.GetDensity(context);
        }
    }

    // An object on a two-body orbit, outside the library
    private sealed class StoppingObject(int naifId, StateVector start) : ILocalizable
    {
        private readonly Counter _counter = new();

        internal int ReadsAfterTheStop => _counter.ReadsAfterTheStop;

        internal void StopAt(int read, CancellationTokenSource source) => _counter.StopAt(read, source);

        internal int Count(Action action) => _counter.Count(action);

        public int NaifId => naifId;

        public string Name => "STOPPING";

        public IO.Astrodynamics.OrbitalParameters.OrbitalParameters InitialOrbitalParameters => start;

        public bool IsSpiceBacked => false;

        public double GM => 0.0;

        public double Mass => 0.0;

        private StateVector Read(in TimeSystem.Time epoch)
        {
            _counter.Read();
            return Bare(start).ToStateVector(epoch);
        }

        public IEnumerable<StateVector> GetEphemeris(in Window searchWindow, ILocalizable observer, Frames.Frame frame, in TimeSpan stepSize,
            Aberration aberration = Aberration.None) => throw new NotSupportedException();

        public StateVector GetGeometricStateRelativeTo(in TimeSystem.Time epoch, CelestialItem referenceBody) => Read(epoch);

        public StateVector GetEphemeris(in TimeSystem.Time epoch, ILocalizable observer, Frames.Frame frame, Aberration aberration = Aberration.None) => Read(epoch);

        public double AngularSeparation(in TimeSystem.Time epoch, ILocalizable target1, ILocalizable target2, Aberration aberration = Aberration.None) =>
            throw new NotSupportedException();

        public IEnumerable<ILocalizable> GetCentersOfMotion() => [start.Observer];
    }
}
