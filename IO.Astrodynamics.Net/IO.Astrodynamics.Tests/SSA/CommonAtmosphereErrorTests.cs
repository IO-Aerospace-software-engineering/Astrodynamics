// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.SpaceTrack;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The error of the density of the air that two objects share (PR #1142): the probability against collisions counted one by one, each
/// with its own air, around the Earth and Mars; what must not change it; the two maxima; the burns that avoid; the CDM written.
/// </summary>
/// <remarks>The published programs of NASA on its real messages are compared in <see cref="NasaEncountersTests"/>.</remarks>
public class CommonAtmosphereErrorTests
{
    private const double Radius = 60.0;
    private const double DensitySigma = 0.2;
    private const double Hours = 4.0;

    private static readonly TimeSystem.Time Tca = new(2021, 3, 20, 18, 0, 0, TimeScale.TDB);

    private readonly ITestOutputHelper _output;

    public CommonAtmosphereErrorTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    private static TimeSystem.Time Start => Tca.AddHours(-Hours);

    private static TimeSystem.Window Window => new(Start, Tca.AddMinutes(20.0));

    private static Matrix Covariance { get; } = Matrix.Diagonal(25.0, 25.0, 25.0, 4e-6, 4e-6, 4e-6);

    private static PropagationOptions Options(bool density, bool covariance = true) => new()
    {
        Integrator = new RK78IntegratorOptions { RelativeTolerance = 1e-10, AbsoluteTolerance = 1e-10 },
        AtmosphericDrag = true,
        CovariancePropagation = covariance
            ? new CovariancePropagationOptions
            {
                Mode = CovariancePropagationMode.Covariance,
                ConsiderParameters = density ? new ConsiderParameters(relativeDensitySigma: DensitySigma) : new ConsiderParameters(0.2 * 2.2)
            }
            : CovariancePropagationOptions.None
    };

    private static CelestialBody Body(string name) => name == "Mars"
        ? new CelestialBody(PlanetsAndMoons.Mars, Frames.Frame.ICRF, Tca, atmosphericModel: new MarsStandardAtmosphere())
        : new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Tca, atmosphericModel: new EarthStandardAtmosphere());

    private static Spacecraft Satellite(int id, StateVector state, double density = 1.0, DeltaVManeuver burn = null, Engine engine = null)
    {
        var spacecraft = new Spacecraft(id, $"AIR{-id}", 100.0, state, sectionalArea: id == -1001 ? 1.0 : 1.4, dragCoefficient: 2.2 * density,
            hardBodyRadius: 0.5 * Radius);
        var tank = spacecraft.AddFuelTank(new FuelTank("Tank", 50.0, 20.0));
        spacecraft.AddEngine(new Engine("Engine", 300.0, 0.5, tank));
        if (burn != null)
        {
            spacecraft.SetManeuvers(burn);
        }

        return spacecraft;
    }

    // Two satellites known four hours before they meet, their tracks at an angle, a miss of `along` along the track of the first:
    // their states at the encounter are chosen, then carried back with the drag
    private static (StateVector First, StateVector Second) Pair(string body, double altitude, double angle, double along)
    {
        var planet = Body(body);
        var first = new KeplerianElements(planet.EquatorialRadius + altitude, 0.0005, 0.9, 0.35, 0.26, 0.4, planet, Tca, Frames.Frame.ICRF)
            .ToStateVector();
        var turned = first.ToRtn(first.Velocity).Rotate(new Quaternion(Vector3.VectorX, angle));
        var second = new StateVector(first.Position + first.FromRtn(new Vector3(8.0, along, 0.0)), first.FromRtn(turned), planet, Tca,
            Frames.Frame.ICRF);
        return (AtStart(-1001, first), AtStart(-1002, second));
    }

    private static StateVector AtStart(int id, StateVector atTca)
    {
        var start = Satellite(id, atTca).PropagateBackward(Start, Options(false, false)).GetStateVector(Start);
        return new StateVector(start.Position, start.Velocity, start.Observer, Start, start.Frame, start.RotateCovarianceFromRtn(Covariance));
    }

    private static EncounterCase Analyze(StateVector first, StateVector second, bool density, bool swapped = false)
    {
        var satellites = new[] { Satellite(-1001, first), Satellite(-1002, second) };
        var solutions = satellites.Select(satellite => satellite.Propagate(Window, Options(density))).ToArray();
        int one = swapped ? 1 : 0;
        return ConjunctionAssessment.Analyze(satellites[one], solutions[one], satellites[1 - one], solutions[1 - one],
            new TimeSystem.Window(Tca.AddMinutes(-20.0), Tca.AddMinutes(20.0)));
    }

    /// <summary>
    /// Each sample is a pair of whole propagations with the drag: two states drawn in their covariances, and one density for the two. The collisions are
    /// counted on the straight relative motion at the encounter, of a few tenths of a second.
    /// </summary>
    [Theory]
    [InlineData("Earth", 350e3, 2.4)]
    [InlineData("Earth", 350e3, 0.9)]
    [InlineData("Mars", 150e3, 2.0)]
    public void TheProbability_IsThatOfTheCollisionsCounted(string body, double altitude, double angle)
    {
        // Arrange
        const int samples = 4000;
        var (first, second) = Pair(body, altitude, angle, 20.0);

        // Act
        var shared = Analyze(first, second, true).EncounterState;
        var apart = Analyze(first, second, false).EncounterState;
        double probability = Probability(first, second, true);
        double independent = Probability(first, second, false);
        var hits = new bool[samples];
        Parallel.For(0, samples, i =>
        {
            var random = new Random(unchecked(7919 * i + 17));
            double density = 1.0 + DensitySigma * Normal(random);
            var one = Drawn(-1001, first, density, random);
            var two = Drawn(-1002, second, density, random);
            var position = two.Position - one.Position;
            var velocity = two.Velocity - one.Velocity;
            hits[i] = position.Cross(velocity).Magnitude() / velocity.Magnitude() < Radius;
        });
        double counted = hits.Count(hit => hit) / (double)samples;
        double sigma = System.Math.Sqrt(counted * (1.0 - counted) / samples);

        // Assert
        _output.WriteLine($"{body}, {angle} rad: counted {counted:F4} ± {sigma:F4}, shared {probability:F4}, independent {independent:F4}");
        Assert.Equal(CommonAtmosphereError.Counted, shared.CommonAtmosphereError);
        Assert.Equal(CommonAtmosphereError.NotKnown, apart.CommonAtmosphereError);
        Assert.InRange(System.Math.Abs(probability - counted), 0.0, 3.0 * sigma);
        Assert.True(System.Math.Abs(independent - counted) > 5.0 * sigma);
    }

    private static double Probability(StateVector first, StateVector second, bool density) =>
        Analyze(first, second, density).CollisionRisk.ProbabilityOfCollision!.Value;

    private static StateVector Drawn(int id, StateVector state, double density, Random random)
    {
        var position = new Vector3(5.0 * Normal(random), 5.0 * Normal(random), 5.0 * Normal(random));
        var velocity = new Vector3(2e-3 * Normal(random), 2e-3 * Normal(random), 2e-3 * Normal(random));
        var drawn = new StateVector(state.Position + state.FromRtn(position), state.Velocity + state.FromRtn(velocity), state.Observer,
            state.Epoch, state.Frame);
        return Satellite(id, drawn, density).Propagate(new TimeSystem.Window(Start, Tca), Options(false, false)).GetStateVector(Tca);
    }

    private static double Normal(Random random) =>
        System.Math.Sqrt(-2.0 * System.Math.Log(1.0 - random.NextDouble())) * System.Math.Cos(2.0 * System.Math.PI * random.NextDouble());

    [Fact]
    public void TheProbability_IsThatOfThePairSwapped_AndOfTheStatesAtTheEncounter()
    {
        var (first, second) = Pair("Earth", 350e3, 2.4, 20.0);
        var encounter = Analyze(first, second, true);
        var swapped = Analyze(first, second, true, true);
        double expected = encounter.CollisionRisk.ProbabilityOfCollision!.Value;
        Assert.Equal(expected, swapped.CollisionRisk.ProbabilityOfCollision!.Value, 1e-9 * expected);

        // The states that a propagation gives carry what it says of the air; in another frame too
        var satellites = new[] { Satellite(-1001, first), Satellite(-1002, second) };
        var states = satellites.Select(satellite => satellite.Propagate(Window, Options(true)).GetStateVector(encounter.Tca)).ToArray();
        double of = CollisionProbability.Of(states[0], states[1], Radius)!.Value;
        Assert.Equal(expected, of, 1e-6 * expected);
        double itrf = CollisionProbability.Of((StateVector)states[0].ToFrame(Frames.Frame.ITRF93), (StateVector)states[1].ToFrame(Frames.Frame.ITRF93), Radius)!.Value;
        Assert.Equal(of, itrf, 1e-6 * expected);
        _output.WriteLine($"{expected:R}, {of:R}, {itrf:R}");
    }

    [Fact]
    public void AnObjectPropagated_AndAnotherReadInAnAlert_ShareTheSameAir()
    {
        // The second object known at the encounter only, as an alert gives it: its state, its covariance and its error of the air
        var (first, second) = Pair("Earth", 350e3, 2.4, 20.0);
        var encounter = Analyze(first, second, true);
        var alert = Satellite(-1002, second).Propagate(Window, Options(true)).GetStateVector(encounter.Tca);
        var protectedSpacecraft = Satellite(-1001, first);
        protectedSpacecraft.Propagate(Window, Options(true));
        var mixed = ConjunctionAssessment.Analyze(protectedSpacecraft, TrackedObject.FromState(alert, "ALERT", 0.5 * Radius, -1002),
            new TimeSystem.Window(Tca.AddMinutes(-5.0), Tca.AddMinutes(5.0)));
        double expected = encounter.CollisionRisk.ProbabilityOfCollision!.Value;
        _output.WriteLine($"{expected:E6}, {mixed.CollisionRisk.ProbabilityOfCollision:E6}");
        Assert.Equal(CommonAtmosphereError.Counted, mixed.EncounterState.CommonAtmosphereError);
        Assert.Equal(expected, mixed.CollisionRisk.ProbabilityOfCollision!.Value, 1e-3 * expected);
    }

    [Fact]
    public void TheAnalysis_ThatPropagatesTheCovarianceItself_TakesTheDensityOfItsOptions()
    {
        var (first, second) = Pair("Earth", 350e3, 2.4, 20.0);
        double expected = Analyze(first, second, true).CollisionRisk.ProbabilityOfCollision!.Value;
        var satellites = new[] { Satellite(-1001, first), Satellite(-1002, second) };
        foreach (var satellite in satellites)
        {
            satellite.Propagate(Window, Options(false, false));
        }

        var encounter = ConjunctionAssessment.Analyze(satellites[0], satellites[1], new TimeSystem.Window(Tca.AddMinutes(-20.0), Tca.AddMinutes(20.0)),
            new ConjunctionAnalysisOptions { CovariancePropagation = Options(true).CovariancePropagation });
        Assert.Equal(CommonAtmosphereError.Counted, encounter.EncounterState.CommonAtmosphereError);
        Assert.Equal(expected, encounter.CollisionRisk.ProbabilityOfCollision!.Value, 1e-9 * expected);
    }

    [Fact]
    public void TheMaxima_AreNotBelowTheProbability()
    {
        var (first, second) = Pair("Earth", 350e3, 2.4, 20.0);
        foreach (double along in new[] { 0.0, 150.0, 600.0 })
        {
            (first, second) = Pair("Earth", 350e3, 2.4, along);
            var encounter = Analyze(first, second, true);
            double probability = encounter.CollisionRisk.ProbabilityOfCollision!.Value;
            double scaled = CollisionProbability.ScaledMax(encounter)!.Value;

            // The states of the encounter, the second without its covariance nor what the air does to it
            var states = new[] { Satellite(-1001, first), Satellite(-1002, second) }
                .Select(satellite => satellite.Propagate(Window, Options(true)).GetStateVector(encounter.Tca)).ToArray();
            var unknown = new StateVector(states[1].Position, states[1].Velocity, states[1].Observer, states[1].Epoch, states[1].Frame);
            double single = CollisionProbability.FrisbeeMax(states[0], unknown, Radius)!.Value;
            _output.WriteLine($"{along} m: {probability:E4}, scaled {scaled:E4}, one unknown {single:E4}");
            Assert.True(scaled >= probability * (1.0 - 1e-9));
            Assert.True(single >= probability * (1.0 - 1e-9));
        }
    }

    [Fact]
    public void ABurnThatAvoids_IsJudgedWithTheAirThatTheTwoShare()
    {
        // Arrange
        var (first, second) = Pair("Earth", 350e3, 2.4, 20.0);
        var satellites = new[] { Satellite(-1001, first), Satellite(-1002, second) };
        foreach (var satellite in satellites)
        {
            satellite.Propagate(Window, Options(true));
        }

        var encounter = ConjunctionAssessment.Analyze(satellites[0], satellites[1], Window);

        // Act
        var study = ConjunctionAssessment.EvaluateAvoidance(encounter, new AvoidanceSearchOptions
        {
            LeadTimes = [TimeSpan.FromHours(2.0)], DeltaVMagnitudesMetersPerSecond = [0.02, 0.05]
        });

        // Assert: the burn in the plan of the satellite gives the same probability
        Assert.NotEmpty(study.Options);
        foreach (var option in study.Options.Take(4))
        {
            var burn = new DeltaVManeuver(option.BurnEpoch, option.DeltaVInertial, DeltaVAxes.Icrf);
            var burning = Satellite(-1001, first, 1.0, burn);
            burning.Propagate(Window, Options(true));
            // The two meet at each half orbit: the same meeting
            var planned = ConjunctionAssessment.AnalyzeAll(burning, satellites[1], Window)
                .MinBy(meeting => (meeting.Tca - option.PostManeuverEncounter.Tca).Duration());
            double expected = planned.CollisionRisk.ProbabilityOfCollision!.Value;
            double actual = option.PostManeuverEncounter.CollisionRisk.ProbabilityOfCollision!.Value;
            _output.WriteLine($"{option.DeltaVInertial}: {actual:E6} for {expected:E6}");
            Assert.Equal(CommonAtmosphereError.Counted, option.PostManeuverEncounter.EncounterState.CommonAtmosphereError);
            Assert.Equal(expected, actual, 1e-3 * expected);
        }
    }

    [Theory]
    [InlineData(CcsdsFormat.Xml)]
    [InlineData(CcsdsFormat.Kvn)]
    public void ACdmWritten_SaysTheErrorOfTheAir_AndGivesTheSameProbability(CcsdsFormat format)
    {
        // Arrange
        var (first, second) = Pair("Earth", 350e3, 2.4, 20.0);
        var encounter = Analyze(first, second, true);
        double probability = encounter.CollisionRisk.ProbabilityOfCollision!.Value;

        // Act
        var written = encounter.ToCdm(new CdmExportOptions { Originator = "IO" });
        var cdm = Cdm.Parse(format == CcsdsFormat.Kvn ? written.ToKvn() : written.ToXml());

        // Assert
        Assert.Contains(cdm.RelativeMetadataData.Comments, comment => comment.Contains("counts once the error of the density"));
        foreach (var (role, covariance) in new[]
                 {
                     (CdmObjectRole.Object1, encounter.EncounterState.ProtectedCovariance),
                     (CdmObjectRole.Object2, encounter.EncounterState.SecondaryCovariance)
                 })
        {
            var read = cdm.ToStateVector(role).AtmosphereError;
            Assert.Equal(covariance.AtmosphereError.RelativeDensityError, read.RelativeDensityError);
            Assert.Equal(covariance.AtmosphereError.PositionSensitivityRtn, read.PositionSensitivityRtn);
            Assert.Equal(covariance.AtmosphereError.VelocitySensitivityRtn, read.VelocitySensitivityRtn);
            var notes = CdmNotes.Read(cdm);
            Assert.Contains((role == CdmObjectRole.Object1 ? notes.Object1 : notes.Object2).Comments, comment => comment.Contains("relative density of the air sigma 0.2"));
        }

        var again = cdm.ToEncounter(Radius);
        Assert.Equal(CommonAtmosphereError.Counted, again.EncounterState.CommonAtmosphereError);
        Assert.Equal(probability, again.CollisionRisk.ProbabilityOfCollision!.Value, 1e-6 * probability);
    }

    [Fact]
    public void ACdmWritten_WithoutTheErrorOfTheAir_SaysNothingOfIt()
    {
        var (first, second) = Pair("Earth", 350e3, 2.4, 20.0);
        var kvn = Analyze(first, second, false).ToCdm(new CdmExportOptions { Originator = "IO" }).ToKvn();
        Assert.DoesNotContain("DCP", kvn);
        Assert.DoesNotContain("density of the air", kvn);
    }

    /// <summary>A message that contradicts itself on the density of the air is read without it, and says why.</summary>
    [Theory]
    [InlineData("DCP Density Forecast Uncertainty", null, "not the three")]
    [InlineData("DCP Sensitivity Vector RTN Pos", null, "not the three")]
    [InlineData("DCP Sensitivity Vector RTN Vel", null, "not the three")]
    [InlineData("DCP Density Forecast Uncertainty", "-0.2", "negative uncertainty")]
    [InlineData("DCP Density Forecast Uncertainty", "0.25", "more than its covariance holds")]
    [InlineData("DCP Density Forecast Uncertainty", "0.0", null)]
    public void AnAlertThatContradictsItself_IsReadWithoutTheErrorOfTheAir(string keyword, string value, string reason)
    {
        // Arrange
        var (first, second) = Pair("Earth", 350e3, 2.4, 20.0);
        var lines = Analyze(first, second, true).ToCdm(new CdmExportOptions { Originator = "IO" }).ToKvn().Split('\n').ToList();
        int line = lines.FindIndex(text => text.Contains(keyword));
        lines.RemoveAt(line);
        if (value != null)
        {
            lines.Insert(line, $"COMMENT {keyword} = {value}");
        }

        // Act
        var cdm = Cdm.Parse(string.Join('\n', lines));

        // Assert
        var notes = CdmNotes.Read(cdm);
        var state = cdm.ToStateVector(CdmObjectRole.Object1);
        Assert.NotNull(state.Covariance);
        Assert.Null(notes.Object2.AtmosphereErrorRefusal);
        Assert.NotNull(cdm.ToStateVector(CdmObjectRole.Object2).AtmosphereError);
        if (reason == null)
        {
            Assert.Null(notes.Object1.AtmosphereErrorRefusal);
            Assert.True(state.AtmosphereError.IsNone);
        }
        else
        {
            Assert.Contains(reason, notes.Object1.AtmosphereErrorRefusal);
            Assert.Null(state.AtmosphereError);
        }

        Assert.Equal(reason == null ? CommonAtmosphereError.None : CommonAtmosphereError.NotKnown, cdm.ToEncounter(Radius).EncounterState.CommonAtmosphereError);
    }

    /// <summary>What is not known, or known to be nothing, or of two airs, changes no digit.</summary>
    [Fact]
    public void WithoutAnErrorThatTheTwoShare_TheProbabilityIsThatOfIndependentErrors()
    {
        var earth = Body("Earth");
        var error = new AtmosphereError(earth, 0.1, new Vector3(1.0, 20.0, 0.5), new Vector3(0.01, 0.001, 0.0));
        var (first, second) = Pair("Earth", 350e3, 2.4, 20.0);
        var states = new[] { first, second }.Select((state, i) => At(-1001 - i, state)).ToArray();
        double expected = CollisionProbability.Of(states[0], states[1], Radius)!.Value;
        double foster = CollisionProbability.Foster2D(states[0], states[1], Radius)!.Value;
        var none = new AtmosphereError(earth, 0.0, Vector3.Zero, Vector3.Zero);
        var ofMars = new AtmosphereError(Body("Mars"), 0.1, error.PositionSensitivityRtn, error.VelocitySensitivityRtn);
        foreach (var (one, two) in new[] { (error, null), (null, error), (error, none), (none, error), (error, ofMars) })
        {
            var known = new[] { With(states[0], one), With(states[1], two) };
            Assert.Equal(expected, CollisionProbability.Of(known[0], known[1], Radius)!.Value);
            Assert.Equal(foster, CollisionProbability.Foster2D(known[0], known[1], Radius)!.Value);
        }

        Assert.NotEqual(expected, CollisionProbability.Of(With(states[0], error), With(states[1], error), Radius)!.Value);

        static StateVector With(StateVector state, AtmosphereError error) => error == null ? state : state.WithAtmosphereError(error);

        static StateVector At(int id, StateVector state) => Satellite(id, state).Propagate(Window, Options(false)).GetStateVector(Tca);
    }

    [Fact]
    public void AnErrorGreaterThanTheCovariance_IsRefused()
    {
        var (first, _) = Pair("Earth", 350e3, 2.4, 20.0);
        var error = new AtmosphereError(Body("Earth"), 0.1, new Vector3(0.0, 1000.0, 0.0), Vector3.Zero);
        var exception = Assert.Throws<ArgumentException>(() => first.WithAtmosphereError(error));
        _output.WriteLine(exception.Message);
    }
}
