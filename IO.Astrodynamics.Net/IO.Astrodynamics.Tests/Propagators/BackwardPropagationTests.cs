// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.Tests.Propagators.Variational;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using static IO.Astrodynamics.Tests.Propagators.RunIntegrityFixtures;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// <see cref="Spacecraft.PropagateBackward"/>: the state, the matrices and the covariance found against the closed form of
/// the two-body problem and against runs forwards, the solution read as any other, the spacecraft left as it was, and what
/// is refused. GMAT and Orekit: <see cref="BackwardPropagationReferenceTests"/>.
/// </summary>
public class BackwardPropagationTests
{
    private readonly ITestOutputHelper _output;

    public BackwardPropagationTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static readonly Vector3 LeoPosition = new(6700000.0, 300000.0, -200000.0);
    private static readonly Vector3 LeoVelocity = new(-200.0, 5000.0, 6000.0);

    private static StateVector Leo(TimeSystem.Time epoch, Matrix? covariance = null, CelestialItem center = null) =>
        new(LeoPosition, LeoVelocity, center ?? new CelestialBody(PlanetsAndMoons.Earth), epoch, Frames.Frame.ICRF, covariance);

    private static Spacecraft Craft(IO.Astrodynamics.OrbitalParameters.OrbitalParameters orbit, double mass = 1000.0)
    {
        int id = NextId();
        return new Spacecraft(id, $"BW{-id}", mass, orbit, sectionalArea: 10.0, dragCoefficient: 2.2,
            solarRadiationCoefficient: 1.3);
    }

    private static PropagationOptions Tight(double tolerance = 1e-12) => new()
    {
        Integrator = new RK78IntegratorOptions { AbsoluteTolerance = tolerance, RelativeTolerance = tolerance }
    };

    // Every force of an Earth orbit
    private static PropagationOptions EveryForce(double tolerance = 1e-12) => Tight(tolerance) with
    {
        Geopotential = GeopotentialModelParameters.Egm2008(8).WithoutTides(),
        ThirdBodies = [new CelestialBody(PlanetsAndMoons.Moon), new CelestialBody(Stars.Sun)],
        AtmosphericDrag = true, SolarRadiationPressure = true
    };

    // A measured error within its bound, written to the log for the records of the other platforms
    private void AssertWithin(double error, double bound, string what)
    {
        _output.WriteLine(FormattableString.Invariant($"{what}: {error:E2} (bound {bound:E1})"));
        Assert.InRange(error, 0.0, bound);
    }

    private static double Distance(StateVector a, StateVector b) => (a.Position - b.Position).Magnitude();

    private static void AssertSameBits(StateVector expected, StateVector actual)
    {
        Assert.Equal(expected.Position, actual.Position);
        Assert.Equal(expected.Velocity, actual.Velocity);
    }

    private static Matrix DiagonalCovariance() => Matrix.Diagonal(400.0, 900.0, 100.0, 4e-4, 1e-4, 9e-4);

    // --- The dynamics --------------------------------------------------------------------------------------------------

    /// <summary>
    /// The two-body motion back in time against its closed form in universal variables at a negative time, with its state
    /// transition matrix: at the start, inside steps and on their ends.
    /// </summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(1234.567)]
    [InlineData(7200.0)]
    [InlineData(20000.25)]
    [InlineData(21599.9)]
    public void TheTwoBodyMotion_IsItsClosedForm(double afterStart)
    {
        // Arrange
        var state = Leo(Epoch);
        var start = Epoch.AddHours(-6.0);
        var options = Tight() with
        {
            CovariancePropagation = new CovariancePropagationOptions { Mode = CovariancePropagationMode.StateTransitionOnly }
        };
        var epoch = start.AddSeconds(afterStart);
        double seconds = PropagationTimeArgument.Tt.SecondsBetween(Epoch, epoch);
        var (expected, expectedPhi) = KeplerianStm.Propagate(state.Observer.GM, LeoPosition, LeoVelocity, seconds);

        // Act
        var solution = Craft(state).PropagateBackward(start, options);
        var actual = solution.GetStateVector(epoch);
        var phi = solution.GetStateTransitionMatrix(epoch);

        // Assert
        AssertWithin((actual.Position - new Vector3(expected[0], expected[1], expected[2])).Magnitude(), 2e-4, "position, m");
        AssertWithin((actual.Velocity - new Vector3(expected[3], expected[4], expected[5])).Magnitude(), 2e-7, "velocity, m/s");
        var values = Enumerable.Range(0, 36).Select(i => phi[i / 6, i % 6]).ToArray();
        AssertWithin(StmMeasures.WorstBlockError(values, expectedPhi), 2e-11, "Φ");
    }

    /// <summary>
    /// The state found, propagated forwards with the same settings, comes back to the state given: every force about the
    /// Earth, the Moon with the Earth and the Sun, Mars alone and the solar system barycentre (TDB seconds), an inertial
    /// frame that is not ICRF. The bounds are at least twice the worst of Linux, Windows and macOS arm64 (2026-12-28), but those
    /// of "earth", "ecliptic" and the barycentre, whose value at one start is a draw. With an adaptive step and every
    /// force, over 60 starts 1 mm apart (2027-01-01): "earth" median 0.8 mm, worst 3.2 mm (3.1 mm with the GM of the
    /// kernels, 13.10.0), 3.5 mm at this start on Windows; "ecliptic" median 1.8 mm, worst 3.9 mm; about twice the worst.
    /// The error of the barycentre is the rounding of a heliocentric state. Over 60
    /// starts 1 mm apart it goes up to 92 mm (median 24 mm), up to 112 mm for a run forwards then back, and it grows as
    /// the tolerance tightens (medians 12, 24 and 89 mm at 1e-11, 1e-12 and 1e-13): about twice the worst of these.
    /// </summary>
    [Theory]
    [InlineData("earth", 7e-3)]
    [InlineData("tides and relativity", 7e-3)]
    [InlineData("moon", 3e-4)]
    [InlineData("mars", 1e-4)]
    [InlineData("ssb", 0.2)]
    [InlineData("ecliptic", 8e-3)]
    [InlineData("fixed step", 3e-3)]
    public void TheStateFound_PropagatedForwards_ComesBackToTheState(string name, double bound)
    {
        // Arrange
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        var (state, options) = name switch
        {
            "earth" => (Leo(Epoch), EveryForce()),
            "tides and relativity" => (Leo(Epoch), EveryForce() with
            {
                Geopotential = GeopotentialModelParameters.Egm2008(8), RelativisticCorrection = true
            }),
            "moon" => (new StateVector(new Vector3(1900000.0, 0.0, 0.0), new Vector3(0.0, 1000.0, 1200.0), moon, Epoch,
                Frames.Frame.ICRF), Tight() with { ThirdBodies = [earth], SolarRadiationPressure = true }),
            "mars" => (new StateVector(new Vector3(3800000.0, 0.0, 0.0), new Vector3(0.0, 2000.0, 2700.0),
                new CelestialBody(PlanetsAndMoons.Mars), Epoch, Frames.Frame.ICRF),
                Tight()),
            "ssb" => (Leo(Epoch).RelativeTo(Barycenters.SolarSystemBarycenter, Aberration.None).ToStateVector(),
                Tight() with { ThirdBodies = [earth, moon] }),
            "ecliptic" => (Leo(Epoch).ToFrame(Frames.Frame.ECLIPJ2000).ToStateVector(), EveryForce()),
            _ => (Leo(Epoch), EveryForce() with
            {
                Integrator = new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(20.0) }
            })
        };
        var start = Epoch.AddHours(-6.0);

        // Act
        var solution = Craft(state).PropagateBackward(start, options);
        var found = solution.GetStateVector(start);
        var again = Craft(found).Propagate(new Window(start, Epoch), options).GetStateVector(Epoch);

        // Assert
        // About the barycentre the run is about the Sun, as forwards, so the state comes back about it
        AssertWithin(Distance(state, again.RelativeTo(state.Observer, Aberration.None).ToStateVector()), bound, name);
        Assert.Equal(solution.Frame, found.Frame);
        Assert.Equal(solution.Observer.NaifId, found.Observer.NaifId);
    }

    /// <summary>The drag takes energy forwards, so the orbit was higher before: a sign the wrong way would show.</summary>
    [Fact]
    public void TheDrag_MadeTheOrbitHigherBefore()
    {
        var state = Leo(Epoch);
        var start = Epoch.AddHours(-6.0);
        var without = Tight();
        var with = without with { AtmosphericDrag = true };

        double before = Craft(state).PropagateBackward(start, with).GetStateVector(start).SemiMajorAxis();
        double unchanged = Craft(state).PropagateBackward(start, without).GetStateVector(start).SemiMajorAxis();
        double after = Craft(state).Propagate(new Window(Epoch, Epoch.AddHours(6.0)), with)
            .GetStateVector(Epoch.AddHours(6.0)).SemiMajorAxis();

        Assert.InRange(unchanged - state.SemiMajorAxis(), -1e-3, 1e-3);
        Assert.True(before > state.SemiMajorAxis() + 10.0, $"{before - state.SemiMajorAxis()} m");
        Assert.True(after < state.SemiMajorAxis() - 10.0, $"{after - state.SemiMajorAxis()} m");
    }

    /// <summary>A TLE and its state in TEME go back from the epoch of the TLE, in ICRF, as the runs forwards.</summary>
    [Fact]
    public void ATle_GoesBackFromItsEpoch_InIcrf()
    {
        // Arrange
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
        var start = tle.Epoch.AddHours(-3.0);
        var expected = tle.ToStateVector().ToFrame(Frames.Frame.ICRF).ToStateVector();

        // Act
        var fromTle = Craft(tle).PropagateBackward(start, Tight());
        var fromState = Craft(tle.ToStateVector()).PropagateBackward(start, Tight());

        // Assert
        Assert.Equal(Frames.Frame.ICRF, fromTle.Frame);
        Assert.InRange(Distance(expected, fromTle.GetStateVector(tle.Epoch)), 0.0, 1e-6);
        AssertSameBits(fromState.GetStateVector(start), fromTle.GetStateVector(start));
    }

    // --- The reads ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// The solution is over [start, epoch of the state] in the order of time, and gives the state itself, to the bit, at
    /// its epoch in any scale.
    /// </summary>
    [Theory]
    [InlineData(TimeScale.TDB)]
    [InlineData(TimeScale.TT)]
    [InlineData(TimeScale.UTC)]
    [InlineData(TimeScale.TAI)]
    public void TheSolution_EndsWithTheStateItself_InTheOrderOfTime(TimeScale scale)
    {
        // Arrange
        var epoch = new TimeSystem.Time(2021, 1, 1, 12, 0, 0, scale).AddSeconds(0.1234567);
        var start = epoch.AddHours(-5.0);
        var state = Leo(epoch);

        // Act
        var solution = Craft(state).PropagateBackward(start, EveryForce(1e-9));

        // Assert
        foreach (var other in new[] { TimeScale.TDB, TimeScale.TT, TimeScale.UTC, TimeScale.TAI })
        {
            AssertSameBits(state, solution.GetStateVector(epoch.ConvertTo(other)));
            // The start to the tick of the conversion
            Assert.InRange(Distance(solution.GetStateVector(start), solution.GetStateVector(start.ConvertTo(other))), 0.0, 1.6e-3);
        }

        Assert.Equal(start, solution.Window.StartDate);
        Assert.Equal(epoch, solution.Window.EndDate);
        var steps = Assert.Single(solution.Segments).Steps;
        Assert.True(steps.Count > 10);
        Assert.Equal(0.0, steps[0].CumulativeTime);
        for (int i = 1; i < steps.Count; i++)
        {
            Assert.True(steps[i - 1].StepSizeSeconds > 0.0);
            Assert.Equal(steps[i].CumulativeTime, steps[i - 1].CumulativeTime + steps[i - 1].StepSizeSeconds, 6);
            Assert.Equal(steps[i - 1].EndPosition, steps[i].StartPosition);
        }

        Assert.Equal(state.Position, steps[^1].EndPosition);
        Assert.Throws<ArgumentOutOfRangeException>(() => solution.GetStateVector(epoch.AddSeconds(1.0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => solution.GetStateVector(start.AddSeconds(-1.0)));
    }

    /// <summary>
    /// A read inside a step is as accurate as the steps, continuous at their ends, and <see cref="PropagationSolution.Sample"/>
    /// gives the same states; the reference a run at 1e-13.
    /// </summary>
    [Fact]
    public void AReadInsideAStep_IsTheTrajectory()
    {
        // Arrange
        var state = Leo(Epoch);
        var start = Epoch.AddHours(-3.0);
        var solution = Craft(state).PropagateBackward(start, EveryForce(1e-11));
        var reference = Craft(state).PropagateBackward(start, EveryForce(1e-13));

        // Act and assert
        var samples = solution.Sample(solution.Window, TimeSpan.FromSeconds(37.0));
        AssertWithin(samples.Max(sample => Distance(sample, reference.GetStateVector(sample.Epoch))), 3e-4, "reads, m");
        foreach (var sample in samples)
        {
            AssertSameBits(sample, solution.GetStateVector(sample.Epoch));
        }

        AssertSameBits(state, samples[^1]);
        foreach (var step in solution.Segments[0].Steps.Skip(1))
        {
            var at = PropagationTimeArgument.Tt.EpochAt(solution.Segments[0].BaseEpoch, step.CumulativeTime);
            var before = solution.GetStateVector(at.AddSeconds(-1e-3));
            var after = solution.GetStateVector(at.AddSeconds(1e-3));
            Assert.InRange((after.Position - before.Position - step.StartVelocity * 2e-3).Magnitude(), 0.0, 1e-5);
        }
    }

    /// <summary>The shadow of the Earth is crossed at its contacts: the steps placed otherwise give the same states.</summary>
    [Fact]
    public void TheShadow_IsCrossedAtItsContacts()
    {
        var state = Leo(Epoch);
        var start = Epoch.AddHours(-12.0);
        PropagationOptions Options(double tolerance, double step) => new()
        {
            Integrator = new RK78IntegratorOptions
            {
                AbsoluteTolerance = tolerance, RelativeTolerance = tolerance, InitialStep = TimeSpan.FromSeconds(step)
            },
            SolarRadiationPressure = true
        };

        var reference = Craft(state).PropagateBackward(start, Options(1e-13, 20.0)).GetStateVector(start);
        foreach (double step in new[] { 30.0, 47.0, 60.0 })
        {
            AssertWithin(Distance(reference, Craft(state).PropagateBackward(start, Options(1e-11, step)).GetStateVector(start)),
                5e-3, FormattableString.Invariant($"first step {step} s, m"));
        }
    }

    [Fact]
    public async Task ConcurrentReads_AreThoseOfOneThread()
    {
        var covariance = DiagonalCovariance();
        var state = Leo(Epoch, covariance);
        var start = Epoch.AddHours(-3.0);
        var alone = Craft(state).PropagateBackward(start, EveryForce(1e-9));
        var shared = Craft(state).PropagateBackward(start, EveryForce(1e-9));
        var epochs = Enumerable.Range(0, 200).Select(i => start.AddSeconds(i * 53.7)).ToArray();
        var expected = epochs.Select(alone.GetStateVector).ToArray();

        var reads = Enumerable.Range(0, 4).Select(k => Task.Run(() =>
            epochs.Select((_, i) => shared.GetStateVector(epochs[(i * 7 + k * 50) % epochs.Length])).ToArray())).ToArray();
        var results = await Task.WhenAll(reads);

        for (int k = 0; k < results.Length; k++)
        {
            for (int i = 0; i < epochs.Length; i++)
            {
                var one = expected[(i * 7 + k * 50) % epochs.Length];
                AssertSameBits(one, results[k][i]);
                Assert.Equal(one.Covariance, results[k][i].Covariance);
            }
        }
    }

    // --- The covariance -----------------------------------------------------------------------------------------------

    /// <summary>
    /// By default the covariance of the state goes back with it: Φ P Φᵀ with the closed form of Φ at the start and inside a
    /// step, the covariance given at the epoch of the state, where Φ is the identity.
    /// </summary>
    [Fact]
    public void TheCovariance_GoesBackWithTheState()
    {
        // Arrange
        var given = DiagonalCovariance();
        var state = Leo(Epoch, given);
        var start = Epoch.AddHours(-6.0);

        // Act
        var solution = Craft(state).PropagateBackward(start, Tight());

        // Assert
        Assert.Equal(CovariancePropagationMode.Covariance, solution.CovariancePropagation.Mode);
        foreach (double after in new[] { 0.0, 4321.0 })
        {
            var epoch = start.AddSeconds(after);
            var (_, phi) = KeplerianStm.Propagate(state.Observer.GM, LeoPosition, LeoVelocity,
                PropagationTimeArgument.Tt.SecondsBetween(Epoch, epoch));
            var closed = new Matrix(6, 6, phi);
            var expected = closed.Multiply(given).Multiply(closed.Transpose());
            AssertCovariance(expected, solution.GetStateVector(epoch).Covariance.Value, 5e-10);
            AssertCovariance(expected, solution.GetCovariance(epoch), 5e-10);
        }

        AssertCovariance(given, solution.GetCovariance(Epoch), 1e-15);
        AssertCovariance(given, solution.GetStateVector(Epoch).Covariance.Value, 1e-15);
        var identity = solution.GetStateTransitionMatrix(Epoch);
        for (int i = 0; i < 36; i++)
        {
            Assert.Equal(i / 6 == i % 6 ? 1.0 : 0.0, identity[i / 6, i % 6]);
        }
    }

    /// <summary>A covariance carried back then forwards, with every force, is the covariance given.</summary>
    [Fact]
    public void TheCovarianceFound_PropagatedForwards_ComesBack()
    {
        var given = DiagonalCovariance();
        var start = Epoch.AddHours(-12.0);
        var found = Craft(Leo(Epoch, given)).PropagateBackward(start, EveryForce()).GetStateVector(start);
        var again = Craft(found).Propagate(new Window(start, Epoch), EveryForce()).GetStateVector(Epoch);

        AssertCovariance(given, again.Covariance.Value, 1.2e-6);
    }

    /// <summary>
    /// Φ and Ψ of a run back with every force against central differences of whole runs back, at the start and inside a step,
    /// the changes large enough (100 m, 0.1 m/s, 0.1 of Cd) that the noise of NRLMSISE-00 does not limit the differences;
    /// a consider parameter adds Ψ σ² Ψᵀ to the covariance.
    /// </summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(3333.3)]
    public void PhiAndPsi_AreTheDerivativesOfTheWayBack(double after)
    {
        // Arrange
        var start = Epoch.AddHours(-6.0);
        var at = start.AddSeconds(after);
        var options = EveryForce(1e-13) with { CovariancePropagation = CovariancePropagationOptions.None };
        var variational = EveryForce(1e-12) with
        {
            CovariancePropagation = new CovariancePropagationOptions
            {
                Mode = CovariancePropagationMode.Covariance, ConsiderParameters = new ConsiderParameters(0.1),
                GeopotentialPartialsDegree = 8
            }
        };
        double[] x = [LeoPosition.X, LeoPosition.Y, LeoPosition.Z, LeoVelocity.X, LeoVelocity.Y, LeoVelocity.Z];

        double[] Run(int parameter, double change)
        {
            var moved = (double[])x.Clone();
            if (parameter < 6) moved[parameter] += change;
            int id = NextId();
            var state = new StateVector(new Vector3(moved[0], moved[1], moved[2]), new Vector3(moved[3], moved[4], moved[5]),
                new CelestialBody(PlanetsAndMoons.Earth), Epoch, Frames.Frame.ICRF);
            var result = new Spacecraft(id, $"BW{-id}", 1000.0, state, sectionalArea: 10.0,
                    dragCoefficient: parameter == 6 ? 2.2 + change : 2.2, solarRadiationCoefficient: 1.3)
                .PropagateBackward(start, options).GetStateVector(at);
            return [result.Position.X, result.Position.Y, result.Position.Z, result.Velocity.X, result.Velocity.Y, result.Velocity.Z];
        }

        // Act
        var given = DiagonalCovariance();
        var solution = Craft(Leo(Epoch, given)).PropagateBackward(start, variational);
        var phi = solution.GetStateTransitionMatrix(at);
        var psi = solution.GetParameterSensitivity(at);

        // Assert
        for (int column = 0; column < 7; column++)
        {
            double step = column < 3 ? 100.0 : 0.1;
            var plus = Run(column, step);
            var minus = Run(column, -step);
            double[] derivative = plus.Select((value, i) => (value - minus[i]) / (2.0 * step)).ToArray();
            double[] actual = Enumerable.Range(0, 6).Select(i => column < 6 ? phi[i, column] : psi[i, 0]).ToArray();
            for (int block = 0; block < 6; block += 3)
            {
                double size = Norm(derivative, block);
                double error = Norm(derivative.Zip(actual, (a, b) => a - b).ToArray(), block);
                AssertWithin(error / size, 3e-6, $"column {column}, block {block}");
            }
        }

        var consider = new double[36];
        for (int i = 0; i < 36; i++) consider[i] = psi[i / 6, 0] * psi[i % 6, 0] * 0.01;
        var expected = phi.Multiply(given).Multiply(phi.Transpose()).Add(new Matrix(6, 6, consider));
        AssertCovariance(expected, solution.GetCovariance(at), 1e-14);
        return;

        static double Norm(double[] values, int from) => System.Math.Sqrt(
            values[from] * values[from] + values[from + 1] * values[from + 1] + values[from + 2] * values[from + 2]);
    }

    /// <summary>Without a covariance there is none, and the settings are those of the run.</summary>
    [Fact]
    public void WithoutACovariance_ThereIsNone_AndTheOptionsAreThoseOfTheRun()
    {
        var start = Epoch.AddHours(-1.0);
        var solution = Craft(Leo(Epoch)).PropagateBackward(start);

        Assert.Equal(CovariancePropagationMode.None, solution.CovariancePropagation.Mode);
        Assert.Null(solution.GetStateVector(start).Covariance);
        Assert.Throws<InvalidOperationException>(() => solution.GetCovariance(start));
        Assert.Equal(RK78IntegratorOptions.Default, solution.Options.Integrator);
        Assert.False(solution.Options.AtmosphericDrag);
        Assert.Empty(solution.Maneuvers);
        Assert.True(solution.IsBackward);
    }

    // The worst term, in units of the standard deviations it couples
    private void AssertCovariance(Matrix expected, Matrix actual, double tolerance)
    {
        double worst = 0.0;
        for (int i = 0; i < 36; i++)
        {
            double scale = System.Math.Sqrt(expected[i / 6, i / 6] * expected[i % 6, i % 6]);
            worst = System.Math.Max(worst, System.Math.Abs(actual[i / 6, i % 6] - expected[i / 6, i % 6]) / scale);
        }

        AssertWithin(worst, tolerance, "covariance");
    }

    // --- The spacecraft -----------------------------------------------------------------------------------------------

    /// <summary>
    /// The way back leaves the spacecraft as it was, its trajectory and its burnt fuel included, and takes the mass of the
    /// start of a run, the tanks full: that of a spacecraft whose plan never ran.
    /// </summary>
    [Fact]
    public void TheSpacecraft_DoesNotChange_AndItsTanksAreFull()
    {
        // Arrange
        var earth = NewEarth();
        var (spacecraft, engine) = NewSpacecraft(earth);
        var (never, _) = NewSpacecraft(earth);
        spacecraft.SetManeuvers(ApogeeRaise(earth, engine));
        var forwards = spacecraft.Propagate(Hours(3.0), RunOptions("RK"));
        spacecraft.SetManeuvers();
        double fuel = Fuel(spacecraft);
        var executed = spacecraft.ExecutedManeuvers;
        var before = spacecraft.GetEphemeris(Epoch.AddHours(2.5), earth, Frames.Frame.ICRF).ToStateVector();
        Assert.Single(executed);
        Assert.True(fuel < 1000.0);

        // Act
        var back = spacecraft.PropagateBackward(Epoch.AddHours(-3.0), RunOptions("RK"));

        // Assert
        Assert.Equal(fuel, Fuel(spacecraft));
        Assert.Same(executed, spacecraft.ExecutedManeuvers);
        Assert.Same(forwards, spacecraft.LastPropagation);
        Assert.True(spacecraft.IsPropagated);
        AssertSameBits(before, spacecraft.GetEphemeris(Epoch.AddHours(2.5), earth, Frames.Frame.ICRF).ToStateVector());
        AssertSameStates(Grid(never.PropagateBackward(Epoch.AddHours(-3.0), RunOptions("RK"))), Grid(back));
        Assert.False(never.IsPropagated);
        Assert.Null(never.LastPropagation);
    }

    /// <summary>A run forwards after a way back, on the same spacecraft or not, is bit for bit the run without it.</summary>
    [Fact]
    public void ARunForwards_IsTheSameAfterAWayBack()
    {
        var one = Craft(Leo(Epoch, DiagonalCovariance()));
        var other = Craft(Leo(Epoch, DiagonalCovariance()));
        one.PropagateBackward(Epoch.AddHours(-2.0), EveryForce(1e-9));

        AssertSameStates(Grid(other.Propagate(Hours(2.0), EveryForce(1e-9))), Grid(one.Propagate(Hours(2.0), EveryForce(1e-9))));
    }

    [Fact]
    public void ACancelledRun_CarriesItsToken_AndTheSpacecraftCanRunAgain()
    {
        // Arrange
        using var already = new CancellationTokenSource();
        already.Cancel();
        using var during = new CancellationTokenSource();
        var (spacecraft, _) = NewSpacecraft(NewEarth());
        var clean = RunOptions("RK");
        // Read at or after a date before the way back: at its first density
        var stopping = RunOptions("RK", StoppingAtmosphere(during, Epoch.AddHours(-10.0)));

        // Act and assert
        Assert.Equal(already.Token, Assert.Throws<OperationCanceledException>(() =>
            spacecraft.PropagateBackward(Epoch.AddHours(-5.0), clean, already.Token)).CancellationToken);
        Assert.Equal(during.Token, Assert.Throws<OperationCanceledException>(() =>
            spacecraft.PropagateBackward(Epoch.AddHours(-5.0), stopping, during.Token)).CancellationToken);
        Assert.Throws<ForcedFailure>(() => spacecraft.PropagateBackward(Epoch.AddHours(-5.0),
            RunOptions("RK", ThrowingAtmosphere(Epoch.AddHours(-10.0)))));
        Assert.False(spacecraft.IsPropagated);
        Assert.NotNull(spacecraft.PropagateBackward(Epoch.AddHours(-1.0), clean));
    }

    /// <summary>One run at a time per spacecraft (#793), the way back included.</summary>
    [Fact]
    public async Task ASecondRunOnTheSpacecraft_IsRefusedDuringAWayBack()
    {
        var (spacecraft, _) = NewSpacecraft(NewEarth());
        var held = new HoldingAtmosphere(Epoch.AddHours(-10.0));
        var run = Task.Run(() => spacecraft.PropagateBackward(Epoch.AddHours(-1.0), RunOptions("RK", held)));
        held.WaitHeld();
        try
        {
            Assert.Throws<InvalidOperationException>(() => spacecraft.PropagateBackward(Epoch.AddHours(-1.0), RunOptions("RK")));
            Assert.Throws<InvalidOperationException>(() => spacecraft.Propagate(Hours(1.0), RunOptions("RK")));
            Assert.Throws<InvalidOperationException>(() => spacecraft.SetManeuvers());
        }
        finally
        {
            held.Release.Set();
        }

        Assert.NotNull(await run);
        Assert.NotNull(spacecraft.Propagate(Hours(1.0), RunOptions("RK")));
    }

    // --- What is refused ----------------------------------------------------------------------------------------------

    [Fact]
    public void AStartAtTheEpochOrAfterIt_IsRefused()
    {
        var spacecraft = Craft(Leo(Epoch));
        foreach (var start in new[] { Epoch, Epoch.ToUtc(), Epoch.AddHours(1.0) })
        {
            Assert.Equal("start", Assert.Throws<ArgumentException>(() => spacecraft.PropagateBackward(start)).ParamName);
        }

        // One tick before is a run
        AssertSameBits(Leo(Epoch), spacecraft.PropagateBackward(Epoch.Add(TimeSpan.FromTicks(-1))).GetStateVector(Epoch));
    }

    [Fact]
    public void APlan_IsRefused_AttitudesIncluded()
    {
        var earth = NewEarth();
        var (burning, engine) = NewSpacecraft(earth);
        burning.SetManeuvers(ApogeeRaise(earth, engine));
        var (turning, _) = NewSpacecraft(earth);
        turning.SetManeuvers(new ProgradeAttitude(Epoch, TimeSpan.FromMinutes(1.0), earth));

        foreach (var spacecraft in new[] { burning, turning })
        {
            var exception = Assert.Throws<InvalidOperationException>(() => spacecraft.PropagateBackward(Epoch.AddHours(-1.0)));
            Assert.Contains("plan of maneuvers", exception.Message);
        }
    }

    [Fact]
    public void TheOtherIntegrator_IsRefused() =>
        Assert.Throws<NotSupportedException>(() => Craft(Leo(Epoch)).PropagateBackward(Epoch.AddHours(-1.0),
            new PropagationOptions { Integrator = new VVIntegratorOptions() }));

    [Fact]
    public void AProcessNoise_IsRefused()
    {
        var options = new PropagationOptions
        {
            CovariancePropagation = new CovariancePropagationOptions
            {
                Mode = CovariancePropagationMode.Covariance, ProcessNoise = new RtnProcessNoise(1e-12, 1e-11, 1e-12)
            }
        };

        var exception = Assert.Throws<ArgumentException>(() =>
            Craft(Leo(Epoch, DiagonalCovariance())).PropagateBackward(Epoch.AddHours(-1.0), options));

        Assert.Equal("options", exception.ParamName);
        Assert.Contains("process noise", exception.Message);
    }

    /// <summary>What a run forwards refuses, the way back refuses.</summary>
    [Fact]
    public void WhatARunForwardsRefuses_IsRefused()
    {
        var start = Epoch.AddHours(-1.0);
        var mean = new KeplerianElements(7000000.0, 0.01, 1.0, 0.0, 0.0, 0.0, new CelestialBody(PlanetsAndMoons.Earth), Epoch,
            Frames.Frame.ICRF, OrbitalElementsType.Mean);
        var rotating = Leo(Epoch).ToFrame(new CelestialBody(PlanetsAndMoons.Earth).Frame).ToStateVector();
        var fixedStep = new PropagationOptions { Integrator = new RK78IntegratorOptions { FixedStep = TimeSpan.FromTicks(1) } };
        var indefinite = Matrix.Diagonal(1.0, 1.0, 1.0, 1.0, 1.0, -1.0);

        Assert.Throws<ArgumentException>(() => Craft(mean).PropagateBackward(start));
        Assert.Throws<ArgumentException>(() => Craft(rotating).PropagateBackward(start));
        Assert.Equal("options", Assert.Throws<ArgumentException>(() =>
            Craft(Leo(Epoch)).PropagateBackward(start, fixedStep)).ParamName);
        Assert.Throws<InvalidOperationException>(() => Craft(Leo(Epoch, indefinite)).PropagateBackward(start));
        Assert.Throws<InvalidOperationException>(() => Craft(Leo(Epoch), mass: 0.0)
            .PropagateBackward(start, new PropagationOptions { AtmosphericDrag = true }));
        Assert.NotNull(Craft(Leo(Epoch), mass: 0.0).PropagateBackward(start));
        Assert.Equal("options", Assert.Throws<ArgumentException>(() => Craft(Leo(Epoch))
            .PropagateBackward(start, new PropagationOptions { ThirdBodies = [Craft(Leo(Epoch))] })).ParamName);
    }

    /// <summary>The conjunction analysis searches forwards: a trajectory carried back is refused, for either object.</summary>
    [Fact]
    public void TheConjunctionAnalysis_RefusesAWayBack()
    {
        // Arrange
        var one = Craft(Leo(Epoch));
        var two = Craft(Leo(Epoch));
        var start = Epoch.AddHours(-2.0);
        var window = new Window(start, Epoch);
        var back = one.PropagateBackward(start);
        var otherBack = two.PropagateBackward(start);
        var forwards = Craft(back.GetStateVector(start));
        var trajectory = forwards.Propagate(window);

        // Act and assert
        Assert.Equal("protectedTrajectory", Assert.Throws<ArgumentException>(() =>
            ConjunctionAssessment.Analyze(one, back, two, otherBack, window)).ParamName);
        Assert.Equal("secondaryTrajectory", Assert.Throws<ArgumentException>(() =>
            ConjunctionAssessment.AnalyzeAll(forwards, trajectory, two, otherBack, window)).ParamName);
    }
}
