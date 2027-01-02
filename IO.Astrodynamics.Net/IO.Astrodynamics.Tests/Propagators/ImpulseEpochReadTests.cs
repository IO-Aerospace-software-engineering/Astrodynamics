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

using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The reads at the epoch of an impulse, in every time scale (#1053): an epoch equal to the base of a segment
/// (<see cref="Time.Equals(Time)"/>) belongs to that segment, so it reads the values after the impulse. The base is a TDB
/// label and the label of the same instant in another scale is rounded to its own tick; before 13.1.0 the seconds between
/// the two, slightly negative about half of the time about the Earth, gave the segment before, the state without the ΔV.
/// </summary>
/// <remarks>
/// The reference of the state after an impulse is the state 1 µs before it plus the ΔV of the record, within the
/// gravity of that µs, GM / r² × 1e-6 s (8.2e-6 m/s in low Earth orbit), against a ΔV of tens of m/s.
/// </remarks>
public class ImpulseEpochReadTests
{
    private static readonly TimeScale[] Scales = [TimeScale.TDB, TimeScale.TT, TimeScale.UTC, TimeScale.TAI, TimeScale.GPS];
    private const int Runs = 8;
    private const double SmallestDeltaV = 2.0;
    private static int _nextId = -1053000;

    public ImpulseEpochReadTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static CelestialBody Center(string name) =>
        new(name == "Earth" ? PlanetsAndMoons.Earth : PlanetsAndMoons.Moon, Frame.ICRF, new Time(2024, 12, 1, 0, 0, 0, TimeScale.TDB));

    private static RK78IntegratorOptions NewIntegrator(string name) =>
        new RK78IntegratorOptions();

    // Three impulses in a chain about a point mass, the anomaly of the start moved from run to run so that the impulses
    // fall anywhere in a tick
    private static (Spacecraft Spacecraft, PropagationSolution Solution) Propagate(CelestialBody center, string integrator,
        Time start, TimeSpan length, int run, CovariancePropagationOptions covariance = null)
    {
        double a = center.NaifId == 399 ? 7000e3 : 1900e3;
        var elements = new KeplerianElements(a, 0.01, 0.9, 0.2, 0.3, 3.0 + 0.03 * run, center, start, Frame.ICRF);
        IO.Astrodynamics.OrbitalParameters.OrbitalParameters orbit = elements;
        if (covariance != null)
        {
            var state = elements.ToStateVector();
            orbit = new StateVector(state.Position, state.Velocity, center, start, Frame.ICRF,
                Matrix.Diagonal(2500.0, 2500.0, 2500.0, 0.01, 0.01, 0.01));
        }

        int id = Interlocked.Decrement(ref _nextId);
        var spacecraft = new Spacecraft(id, "IR" + -id, 500.0, orbit);
        var tank = spacecraft.AddFuelTank(new FuelTank("ft", 400.0, 400.0));
        spacecraft.AddEngine(new Engine("eng", 220.0, 1.0, tank));
        var error = new ManeuverExecutionError { ShutoffSigma = 0.01, PointingSigma = 0.005 };
        spacecraft.SetManeuvers(new ApogeeHeightManeuver(a * 1.03) { ExecutionError = error },
            new PerigeeHeightManeuver(a * 1.005) { ExecutionError = error },
            new ApogeeHeightManeuver(a * 1.04) { ExecutionError = error });
        var solution = spacecraft.Propagate(new Window(start, length), new PropagationOptions
        {
            Integrator = NewIntegrator(integrator),
            AtmosphericDrag = covariance != null,
            CovariancePropagation = covariance ?? CovariancePropagationOptions.None
        });
        return (spacecraft, solution);
    }

    private static Time StartOf(int run) => new Time(2024, 12, 1, 0, 0, 0, TimeScale.UTC).AddSeconds(61.7 * run);

    // Whether the seconds of an epoch from the base of its segment are below zero, the case of #1053
    private static bool FallsBefore(PropagationSolution solution, in Time impulse, in Time epoch) =>
        solution.TimeArgument.SecondsBetween(impulse, epoch) < 0.0;

    // The read at an epoch equal to the impulse against the read at its TDB label: the same one, bit for bit, where the
    // seconds from the base are zero or below; otherwise less than a tick after it, the rate of the quantity over a tick
    private static void AssertAtImpulse(in Vector3 expected, in Vector3 actual, double rate, bool fallsBefore, string what)
    {
        if (fallsBefore)
            Assert.True(expected.X.Equals(actual.X) && expected.Y.Equals(actual.Y) && expected.Z.Equals(actual.Z),
                $"{what}: {actual} instead of {expected}");
        else
            Assert.True((expected - actual).Magnitude() <= rate * PropagationSolution.EpochTick, $"{what}: {actual} instead of {expected}");
    }

    private static void AssertAtImpulse(StateVector expected, StateVector actual, bool fallsBefore, string what)
    {
        // Twice the speed and twice the gravity, for the rounding of the subtraction
        double gravity = ((CelestialBody)expected.Observer).GM / expected.Position.MagnitudeSquared();
        AssertAtImpulse(expected.Position, actual.Position, 2.0 * expected.Velocity.Magnitude(), fallsBefore, what + " position");
        AssertAtImpulse(expected.Velocity, actual.Velocity, 2.0 * gravity, fallsBefore, what + " velocity");
    }

    // The covariances, Φ and Ψ, whose entries move by about 1e-10 of the largest over a tick
    private static void AssertAtImpulse(Matrix expected, Matrix actual, bool fallsBefore, string what)
    {
        if (fallsBefore)
        {
            Assert.True(expected.Equals(actual), $"{what} differs from its read at the TDB epoch");
            return;
        }

        double largest = 0.0, difference = 0.0;
        for (int i = 0; i < expected.Rows; i++)
        for (int j = 0; j < expected.Columns; j++)
        {
            largest = System.Math.Max(largest, System.Math.Abs(expected.Get(i, j)));
            difference = System.Math.Max(difference, System.Math.Abs(expected.Get(i, j) - actual.Get(i, j)));
        }

        Assert.True(difference <= 1e-9 * largest, $"{what}: {difference:E3} off, the largest entry {largest:E3}");
    }

    // The state after the impulse: the one 1 µs before it plus the ΔV
    private static void AssertAfter(PropagationSolution solution, ExecutedManeuver impulse, StateVector actual, string what)
    {
        const double span = 1e-6;
        var before = solution.GetStateVector(impulse.Epoch.AddSeconds(-span));
        double gravity = ((CelestialBody)solution.Observer).GM / before.Position.MagnitudeSquared();
        double jump = (actual.Velocity - before.Velocity - impulse.DeltaV).Magnitude();
        Assert.True(impulse.DeltaV.Magnitude() > SmallestDeltaV);
        Assert.True(jump <= 2.0 * gravity * span, $"{what}: {jump:E3} m/s from the velocity before the impulse plus its ΔV");
    }

    [Theory]
    [InlineData("Earth", "RK78")]
    [InlineData("Moon", "RK78")]
    public void ARead_AtTheEpochOfAnImpulse_IsTheStateAfterIt_InEveryScale(string body, string integrator)
    {
        // Arrange
        var center = Center(body);
        int fallingBefore = 0;
        for (int run = 0; run < Runs; run++)
        {
            var (spacecraft, solution) = Propagate(center, integrator, StartOf(run), TimeSpan.FromHours(8.0), run);
            Assert.Equal(3, solution.Maneuvers.Count);
            foreach (var impulse in solution.Maneuvers)
            {
                // Act
                var expected = solution.GetStateVector(impulse.Epoch);
                var expectedOrientation = spacecraft.Frame.GetStateOrientationToIcrf(impulse.Epoch).Rotation;

                // Assert
                AssertAfter(solution, impulse, expected, "TDB");
                foreach (var scale in Scales)
                {
                    var epoch = impulse.Epoch.ConvertTo(scale);
                    string what = $"{body} {integrator} run {run} {epoch}";
                    Assert.Equal(impulse.Epoch, epoch);
                    bool falls = FallsBefore(solution, impulse.Epoch, epoch);
                    if (falls)
                        fallingBefore++;

                    var state = solution.GetStateVector(epoch);
                    AssertAtImpulse(expected, state, falls, what);
                    Assert.True(state.Epoch.EqualsExact(epoch));
                    var read = spacecraft.GetEphemeris(epoch, center, Frame.ICRF, Aberration.None).ToStateVector();
                    AssertAtImpulse(expected, read, falls, what + " of the spacecraft");
                    Assert.Equal(expectedOrientation, spacecraft.Frame.GetStateOrientationToIcrf(epoch).Rotation);

                    // The attitude above does not jump at an impulse and read the same before #1053; the state does.
                    // A grid that starts on the impulse, and one that reaches it from the segment before
                    var step = TimeSpan.FromSeconds(60.0);
                    AssertAtImpulse(expected, solution.Sample(new Window(epoch, epoch + step), step)[0], falls, what + " first of a grid");
                    AssertAtImpulse(expected, solution.Sample(new Window(epoch - step, epoch + step), step)[1], falls, what + " inside a grid");

                    // The ticks around it keep their side
                    for (int ticks = 1; ticks <= 3; ticks++)
                    {
                        var earlier = epoch - TimeSpan.FromTicks(ticks);
                        if (earlier != impulse.Epoch)
                            Assert.True((solution.GetStateVector(earlier).Velocity - expected.Velocity).Magnitude() > SmallestDeltaV, what);
                        Assert.True((solution.GetStateVector(epoch + TimeSpan.FromTicks(ticks)).Velocity - expected.Velocity).Magnitude() < 1e-5, what);
                    }
                }
            }
        }

        // The runs reach the case about the Earth, whose seconds are below the tick; about the Moon it takes two TDB ticks of
        // one TAI tick (ATdbLabelOnATickSharedInTai_IsReadAfterItsImpulse)
        if (body == "Earth")
            Assert.True(fallingBefore >= Runs, $"{fallingBefore} epochs before the base");
    }

    [Fact]
    public void TheVariationalValues_AtTheEpochOfAnImpulse_AreThoseAfterIt_InEveryScale()
    {
        // Arrange: the covariance jumps by the execution error at each impulse
        var options = new CovariancePropagationOptions
            { Mode = CovariancePropagationMode.Covariance, ConsiderParameters = new ConsiderParameters(0.1) };
        var center = Center("Earth");
        int fallingBefore = 0;
        for (int run = 0; run < 3; run++)
        {
            var (_, solution) = Propagate(center, "RK78", StartOf(run), TimeSpan.FromHours(5.0), run, options);
            Assert.Equal(3, solution.Maneuvers.Count);
            foreach (var impulse in solution.Maneuvers)
            {
                // Act
                var covariance = solution.GetCovariance(impulse.Epoch);
                var extended = solution.GetExtendedCovariance(impulse.Epoch);
                var phi = solution.GetStateTransitionMatrix(impulse.Epoch);
                var psi = solution.GetParameterSensitivity(impulse.Epoch);
                var before = solution.GetCovariance(impulse.Epoch.AddSeconds(-1e-6));

                // Assert: the trace of the velocity block grows by that of the execution error, (σ_s² + 2 σ_p²) ΔV²,
                // the shutoff along the ΔV and the pointing across it
                double jump = 0.0;
                for (int i = 3; i < 6; i++)
                    jump += covariance.Get(i, i) - before.Get(i, i);
                double dv = impulse.DeltaV.Magnitude();
                double expectedJump = (0.01 * 0.01 + 2.0 * 0.005 * 0.005) * dv * dv;
                Assert.True(System.Math.Abs(jump - expectedJump) <= 1e-3 * expectedJump, $"{jump:E6} instead of {expectedJump:E6}");
                foreach (var scale in Scales)
                {
                    var epoch = impulse.Epoch.ConvertTo(scale);
                    bool falls = FallsBefore(solution, impulse.Epoch, epoch);
                    if (falls)
                        fallingBefore++;
                    AssertAtImpulse(covariance, solution.GetCovariance(epoch), falls, $"P at {epoch}");
                    AssertAtImpulse(covariance, solution.GetStateVector(epoch).Covariance!.Value, falls, $"P of the state at {epoch}");
                    AssertAtImpulse(covariance, solution.Sample(new Window(epoch - TimeSpan.FromSeconds(9.0), epoch), TimeSpan.FromSeconds(9.0))[1].Covariance!.Value, falls, $"P of the grid at {epoch}");
                    AssertAtImpulse(extended, solution.GetExtendedCovariance(epoch), falls, $"the extended covariance at {epoch}");
                    AssertAtImpulse(phi, solution.GetStateTransitionMatrix(epoch), falls, $"Φ at {epoch}");
                    AssertAtImpulse(psi, solution.GetParameterSensitivity(epoch), falls, $"Ψ at {epoch}");
                    AssertAtImpulse(covariance, solution.RestartStateAt(epoch).Covariance!.Value, falls, $"P of the restart at {epoch}");
                }
            }
        }

        Assert.True(fallingBefore > 0);
    }

    [Fact]
    public void AReplay_ToTheEpochOfAnImpulse_HoldsTheSegmentItOpens()
    {
        // Arrange: the same spacecraft with and without the covariance
        var options = new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance };
        var center = Center("Earth");
        int fallingBefore = 0;
        for (int run = 0; run < 3; run++)
        {
            var (_, propagated) = Propagate(center, "RK78", StartOf(run), TimeSpan.FromHours(5.0), run, options);
            var state = propagated.GetStateVector(propagated.Window.StartDate);
            var withoutCovariance = PropagateWithDrag(center, run, state.Covariance!.Value, out var participant);
            foreach (var (impulse, index) in withoutCovariance.Maneuvers.Select((m, i) => (m, i)))
            {
                foreach (var scale in Scales)
                {
                    var epoch = impulse.Epoch.ConvertTo(scale);
                    bool falls = FallsBefore(withoutCovariance, impulse.Epoch, epoch);
                    if (falls)
                        fallingBefore++;

                    // Act
                    var replayed = VariationalReplay.Replay(withoutCovariance, participant, options, epoch);

                    // Assert
                    Assert.Equal(index + 2, replayed.Segments.Count);
                    AssertAtImpulse(propagated.GetCovariance(impulse.Epoch), replayed.GetCovariance(epoch), falls, $"P replayed to {epoch}");
                }
            }
        }

        Assert.True(fallingBefore > 0);
    }

    // The run of Propagate in covariance mode, without its variational equations
    private static PropagationSolution PropagateWithDrag(CelestialBody center, int run, Matrix covariance, out Spacecraft spacecraft)
    {
        var elements = new KeplerianElements(7000e3, 0.01, 0.9, 0.2, 0.3, 3.0 + 0.03 * run, center, StartOf(run), Frame.ICRF).ToStateVector();
        int id = Interlocked.Decrement(ref _nextId);
        spacecraft = new Spacecraft(id, "IR" + -id, 500.0,
            new StateVector(elements.Position, elements.Velocity, center, StartOf(run), Frame.ICRF, covariance));
        var tank = spacecraft.AddFuelTank(new FuelTank("ft", 400.0, 400.0));
        spacecraft.AddEngine(new Engine("eng", 220.0, 1.0, tank));
        var error = new ManeuverExecutionError { ShutoffSigma = 0.01, PointingSigma = 0.005 };
        spacecraft.SetManeuvers(new ApogeeHeightManeuver(7210e3) { ExecutionError = error },
            new PerigeeHeightManeuver(7000e3 * 1.005) { ExecutionError = error },
            new ApogeeHeightManeuver(7000e3 * 1.04) { ExecutionError = error });
        return spacecraft.Propagate(new Window(StartOf(run), TimeSpan.FromHours(5.0)),
            new PropagationOptions { AtmosphericDrag = true, CovariancePropagation = CovariancePropagationOptions.None });
    }

    /// <summary>
    /// The first impulse placed around and inside a leap second: every scale that holds the instant reads the state after
    /// it; inside the leap second no UTC label does (LS1 of #616), its UTC label names the second before and reads the
    /// state before the impulse.
    /// </summary>
    /// <remarks>TDB − TT moves by a tick in five minutes at the fastest, so the seconds of every label of one leap second
    /// from their TDB label have one sign: four leap seconds, some below zero.</remarks>
    [Theory]
    [InlineData("RK78", -0.3)]
    [InlineData("RK78", 0.25)]
    [InlineData("RK78", 0.75)]
    [InlineData("RK78", 1.3)]
    public void AnImpulseAroundALeapSecond_IsReadAfterIt_InEveryScaleThatHoldsIt(string integrator, double secondsFromTheLeapSecond)
    {
        // Arrange: 23:59:60 UTC of the eve is 00:00:33 TAI of 2009-01-01, 34 s of 2012-07-01, 35 s of 2015-07-01, 36 s of
        // 2017-01-01
        var center = Center("Earth");
        var length = TimeSpan.FromHours(3.0);
        int fallingBefore = 0;
        foreach (var leapSecond in new[]
                 {
                     new Time(2009, 1, 1, 0, 0, 33, TimeScale.TAI), new Time(2012, 7, 1, 0, 0, 34, TimeScale.TAI),
                     new Time(2015, 7, 1, 0, 0, 35, TimeScale.TAI), new Time(2017, 1, 1, 0, 0, 36, TimeScale.TAI)
                 })
        {
            var target = leapSecond.AddSeconds(secondsFromTheLeapSecond);
            var trialStart = leapSecond.AddSeconds(-3600.0);
            var (_, trial) = Propagate(center, integrator, trialStart, length, 0);
            var start = target - (trial.Maneuvers[0].Epoch.ToTai() - trialStart);
            var (_, solution) = Propagate(center, integrator, start, length, 0);
            var impulse = solution.Maneuvers[0];
            Assert.True(System.Math.Abs((impulse.Epoch - target).TotalSeconds) < 1e-3);
            bool inside = secondsFromTheLeapSecond is > 0.0 and < 1.0;
            Assert.Equal(inside, TimeScaleConversions.IsInLeapSecond(impulse.Epoch));

            // Act
            var expected = solution.GetStateVector(impulse.Epoch);

            // Assert
            AssertAfter(solution, impulse, expected, "TDB");
            foreach (var scale in Scales)
            {
                var epoch = impulse.Epoch.ConvertTo(scale);
                var state = solution.GetStateVector(epoch);
                if (inside && scale == TimeScale.UTC)
                {
                    Assert.NotEqual(impulse.Epoch, epoch);
                    Assert.True((state.Velocity - expected.Velocity).Magnitude() > SmallestDeltaV);
                    continue;
                }

                bool falls = FallsBefore(solution, impulse.Epoch, epoch);
                if (falls)
                    fallingBefore++;
                AssertAtImpulse(expected, state, falls, $"{integrator} {epoch}");
            }
        }

        Assert.True(fallingBefore > 0);
    }

    /// <summary>
    /// An impulse at the end of the window opens a last segment of zero length, or shorter than a tick (#575): the epoch of
    /// the impulse, in every scale, reads the state after it, and so does the end of the window as given where it is that
    /// instant. The end as given can be another instant, one tick from the TDB label of the impulse: it reads its own side
    /// of the impulse, as before #1053.
    /// </summary>
    [Fact]
    public void AnImpulseAtTheEndOfTheWindow_IsReadAfterIt_InEveryScale()
    {
        // Arrange: a window that ends at the date of its impulse, given in TDB (that instant) or in UTC (at most a tick from it)
        var center = Center("Earth");
        int fallingBefore = 0, endsOnTheImpulse = 0;
        for (int run = 0; run < Runs; run++)
        {
            var start = StartOf(run);
            if (run % 2 == 0)
                start = start.ToTdb();
            var length = TimeSpan.FromSeconds(5400.0 + 7.3 * run);
            var end = start + length;
            int id = Interlocked.Decrement(ref _nextId);
            var spacecraft = new Spacecraft(id, "IR" + -id, 500.0,
                new KeplerianElements(7000e3, 0.01, 0.9, 0.2, 0.3, 3.0 + 0.03 * run, center, start, Frame.ICRF));
            var tank = spacecraft.AddFuelTank(new FuelTank("ft", 400.0, 400.0));
            spacecraft.AddEngine(new Engine("eng", 220.0, 1.0, tank));
            spacecraft.SetManeuvers(new DeltaVManeuver(end, new Vector3(0.0, 20.0, 0.0), DeltaVAxes.Rtn));
            var solution = spacecraft.Propagate(new Window(start, length), new PropagationOptions { CovariancePropagation = CovariancePropagationOptions.None });
            var impulse = Assert.Single(solution.Maneuvers);
            Assert.True(solution.Segments[^1].DurationSeconds <= PropagationSolution.EpochTick);

            // Act
            var expected = solution.GetStateVector(impulse.Epoch);

            // Assert
            AssertAfter(solution, impulse, expected, "TDB");
            var epochs = Scales.Select(scale => impulse.Epoch.ConvertTo(scale)).ToList();
            Assert.True(System.Math.Abs((end - impulse.Epoch).Ticks) <= 1);
            if (end == impulse.Epoch)
            {
                endsOnTheImpulse++;
                epochs.Add(end);
            }

            foreach (var epoch in epochs)
            {
                Assert.Equal(impulse.Epoch, epoch);
                bool falls = FallsBefore(solution, impulse.Epoch, epoch);
                if (falls)
                    fallingBefore++;
                AssertAtImpulse(expected, solution.GetStateVector(epoch), falls, $"run {run} {epoch}");
            }
        }

        Assert.True(endsOnTheImpulse > 0 && fallingBefore > 0, $"{endsOnTheImpulse} ends on the impulse, {fallingBefore} reads before the base");
    }

    /// <summary>
    /// About a body other than the Earth the seconds are those between two TDB labels, whole ticks: the base reads before
    /// itself in UTC only where two TDB ticks share a TAI tick (#625) and the conversion back gives the earlier one. A
    /// solution of two segments built on such a tick, the second at rest where the first moves.
    /// </summary>
    [Fact]
    public void ATdbLabelOnATickSharedInTai_IsReadAfterItsImpulse()
    {
        // Arrange: TDB − TT grows in January, by a tick every few minutes; where its rounding steps, two TDB ticks share a TAI
        // tick or the conversion back moves the label
        var origin = new Time(2024, 1, 10, 0, 0, 0, TimeScale.TDB);
        var bases = new List<Time>();
        for (int minute = 0; minute < 60 * 24 * 300 && bases.Count < 3; minute += 5)
        {
            var (low, high) = (origin.AddMinutes(minute), origin.AddMinutes(minute + 5));
            long Offset(in Time t) => t.TaiTicks() - t.DateTime.Ticks;
            if (Offset(low) <= Offset(high))
                continue;

            while ((high - low).Ticks > 1)
            {
                var middle = low + TimeSpan.FromTicks((high - low).Ticks / 2);
                if (Offset(middle) == Offset(low))
                    low = middle;
                else
                    high = middle;
            }

            foreach (var candidate in new[] { low, high })
            {
                if (candidate.ToUtc() == candidate && candidate.ToUtc().ToTdb().DateTime.Ticks < candidate.DateTime.Ticks)
                    bases.Add(candidate);
            }
        }

        Assert.NotEmpty(bases);
        foreach (var impulse in bases)
        {
            var start = impulse.AddSeconds(-10.0);
            var (r, v) = (new Vector3(1.9e6, 0.0, 0.0), new Vector3(0.0, 1600.0, 0.0));
            var solution = new PropagationSolution();
            solution.AddSegment(new PropagationSegment(start, [new AcceptedStep(0.0, 10.0, r - v * 10.0, v, r, v, Vector3.Zero, Vector3.Zero)]));
            solution.AddSegment(new PropagationSegment(impulse, [new AcceptedStep(0.0, 10.0, r, Vector3.Zero, r, Vector3.Zero, Vector3.Zero, Vector3.Zero)]));
            var epoch = impulse.ToUtc();
            Assert.True(FallsBefore(solution, impulse, epoch));

            // Act, Assert: located from scratch, and by the ordered reader, on, after and before the impulse
            Assert.Equal(Vector3.Zero, solution.InterpolateAt(epoch).velocity);
            var reader = solution.ReadInOrder();
            foreach (var (at, velocity) in new[]
                     {
                         (start, v), (epoch, Vector3.Zero), (epoch, Vector3.Zero), (impulse.AddSeconds(5.0), Vector3.Zero),
                         (epoch, Vector3.Zero), (epoch - TimeSpan.FromTicks(2), v), (epoch, Vector3.Zero)
                     })
            {
                Assert.True((reader.InterpolateAt(at).Velocity - velocity).Magnitude() < 1e-9, $"{at}");
            }
        }
    }
}
