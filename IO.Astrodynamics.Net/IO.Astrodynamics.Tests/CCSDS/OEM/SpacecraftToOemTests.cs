// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.CCSDS.OEM;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The trajectory of a propagated spacecraft in an OEM, read back from its text: its states, its blocks between the maneuvers, its
/// covariances and its interpolation against the solution of the propagation.
/// </summary>
public class SpacecraftToOemTests
{
    // The states of the message against the solution at the date written: worst 2.8e-9 m on Linux x64, the 16 digits of the text and
    // the date of a tick in the seconds of a step; twice the worst
    private const double AtAState = 6.0e-9;

    // Between two states 60 s apart in low orbit, Hermite of degree 7: worst 5.8e-5 m, beside the first state, which the
    // propagation holds at its date in TDB, a fraction of a tick from the date written, 1e-6 m elsewhere; twice the worst
    private const double BetweenStates = 1.2e-4;

    private static readonly Time Start = Time.Parse("2024-06-01T00:00:00Z");

    private readonly ITestOutputHelper _output;

    public SpacecraftToOemTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static readonly double[] Sigmas = [50, 200, 50, 0.2, 0.05, 0.05];

    private static StateVector Leo(CelestialItem centre, Frame frame, Time start, bool covariance = false)
    {
        var initial = new KeplerianElements(6778e3, 0.001, 0.9, 0.3, 4.7, 0.2, centre, start, frame).ToStateVector();
        return covariance
            ? new StateVector(initial.Position, initial.Velocity, centre, start, frame, initial.RotateCovarianceFromRtn(Matrix.Diagonal(Sigmas.Select(s => s * s).ToArray())))
            : initial;
    }

    // A satellite with an engine of so great a flow that no burn lasts a tick: maneuvers can be a tick apart
    private static Spacecraft Satellite(StateVector initial, params ImpulseManeuver[] maneuvers)
    {
        var spacecraft = new Spacecraft(-1001, "SAT", 500, initial, cosparId: "2024-001A");
        var tank = spacecraft.AddFuelTank(new FuelTank("Tank", 300, 200));
        spacecraft.AddEngine(new Engine("Engine", 300, 1e12, tank));
        if (maneuvers.Length > 0)
        {
            spacecraft.SetManeuvers(maneuvers);
        }

        return spacecraft;
    }

    private static DeltaVManeuver Burn(double seconds, double along, ManeuverExecutionError? error = null, Time? start = null) =>
        new((start ?? Start).ToTai().AddSeconds(seconds), new Vector3(0, along, 0), DeltaVAxes.Rtn) { ExecutionError = error };

    private static PropagationOptions Precise => new() { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 } };

    // The state after a maneuver at the date written, up to half a tick from that of its event in TDB, at which the solution gives
    // the state of the event itself (0.4 mm of motion): the state 0.1 ms later, brought back with the acceleration of gravity. The
    // velocity is that of the event (0.4 µm/s of difference at most)
    private static StateVector AfterManeuver(PropagationSolution solution, Time epoch)
    {
        const double later = 1e-4;
        var state = solution.GetStateVector(epoch + TimeSpan.FromMilliseconds(0.1));
        var maneuver = solution.Maneuvers.MinBy(executed => System.Math.Abs((executed.Epoch - epoch).TotalSeconds))!.Epoch;
        double r = state.Position.Magnitude();
        var gravity = state.Position * (-state.Observer.GM / (r * r * r));
        return new StateVector(state.Position - state.Velocity * later + gravity * (0.5 * later * later), solution.GetStateVector(maneuver).Velocity,
            state.Observer, epoch, state.Frame);
    }

    // The worst distances of the states of a message to the solution, at each of them and between them
    private static (double Position, double Velocity, double Between) Compare(Oem oem, PropagationSolution solution, Func<StateVector, StateVector>? inFrame = null)
    {
        inFrame ??= state => state;
        var (position, velocity, between) = (0.0, 0.0, 0.0);
        for (int b = 0; b < oem.Segments.Count; b++)
        {
            var states = oem.Segments[b].ToStateVectors(solution.Observer);
            for (int i = 0; i < states.Count; i++)
            {
                // The state before the maneuver which ends a block is compared in its own test
                if (i < states.Count - 1 || b == oem.Segments.Count - 1)
                {
                    var expected = inFrame(b > 0 && i == 0 ? AfterManeuver(solution, states[i].Epoch) : solution.GetStateVector(states[i].Epoch));
                    position = System.Math.Max(position, (states[i].Position - expected.Position).Magnitude());
                    velocity = System.Math.Max(velocity, (states[i].Velocity - expected.Velocity).Magnitude());
                }

                if (i > 0)
                {
                    var middle = states[i - 1].Epoch + (states[i].Epoch - states[i - 1].Epoch) / 2;
                    between = System.Math.Max(between, (oem.GetStateVector(middle, solution.Observer).Position - inFrame(solution.GetStateVector(middle)).Position).Magnitude());
                }
            }
        }

        return (position, velocity, between);
    }

    [Fact]
    public void ABlockForEachPartBetweenTwoManeuvers_EachStateThatOfTheSolution()
    {
        // Between two states, 130 s later, and on a state of the grid
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start, new GeopotentialModelParameters(Path.Combine(Constants.SolarSystemKernelPath.FullName, "EGM2008_to70_TideFree"), 10));
        DeltaVManeuver[] burns = [Burn(20000.3712345, 3), Burn(20130.77, 2), Burn(50000.0 - 50000 % 60, -3)];
        var spacecraft = Satellite(Leo(earth, Frame.ICRF, Start), burns);
        var window = new Window(Start, Start.AddDays(1));
        var solution = spacecraft.Propagate(window, Precise with { ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody], AtmosphericDrag = true });
        var oem = Oem.Parse(spacecraft.ToOem(window, TimeSpan.FromSeconds(60)).ToKvn());

        Assert.Equal(("SAT", "2024-001A", "IO.Astrodynamics", 4), (oem.ObjectName, oem.ObjectId, oem.Header.Originator, oem.Segments.Count));
        Assert.Empty(oem.Validate().Issues);
        Assert.All(oem.Segments, s =>
        {
            Assert.Equal(("EARTH", "GCRF", "UTC", "HERMITE", 7), (s.Metadata.CenterName, s.Metadata.ReferenceFrame, s.Metadata.TimeSystem, s.Metadata.Interpolation, s.Metadata.InterpolationDegree));
            Assert.Equal((s.States[0].Epoch, s.States[^1].Epoch), (s.Metadata.StartTime, s.Metadata.StopTime));
            Assert.Null(s.Metadata.UseableStartTime);
            Assert.InRange(s.States.Count, 8, int.MaxValue);
            Assert.Empty(s.Covariances);
        });
        Assert.Equal(Start.DateTime, oem.Segments[0].Metadata.StartTime);
        Assert.Equal(Start.AddDays(1).DateTime, oem.Segments[^1].Metadata.StopTime);

        // The states of the grid, 60 s apart but around the maneuvers
        Assert.Equal(Enumerable.Range(0, 300).Select(i => Start.DateTime.AddSeconds(60 * i)), oem.Segments[0].States.Take(300).Select(s => s.Epoch));

        for (int i = 0; i < burns.Length; i++)
        {
            var (before, after) = (oem.Segments[i].ToStateVectors(earth)[^1], oem.Segments[i + 1].ToStateVectors(earth)[0]);
            Assert.Equal(before.Epoch, after.Epoch);
            Assert.InRange((before.Epoch - burns[i].Epoch).TotalSeconds, -1e-7, 1e-7);
            // The change of velocity, 3 m/s at most, over the half a tick between the date of the event in TDB and the date written
            Assert.InRange((after.Position - before.Position).Magnitude(), 0, 1.6e-7);
            Assert.InRange((after.Velocity - before.Velocity - solution.Maneuvers[i].DeltaV).Magnitude(), 0, 3e-12);
        }

        var (position, velocity, between) = Compare(oem, solution);
        _output.WriteLine($"MEASURE oem-maneuvers position={position:E3} velocity={velocity:E3} between={between:E3}");
        Assert.InRange(position, 0, AtAState);
        // The 16 states between the maneuvers 130 s apart are at dates in TDB, up to half a tick from those written: 50 ns of gravity
        Assert.InRange(velocity, 0, 4.5e-7);
        Assert.InRange(between, 0, BetweenStates);
    }

    // Each frame: the numbers of the message are in it, and the reader brings them back to the ICRF or leaves them in the ITRF
    [Theory]
    [InlineData(CcsdsReferenceFrame.ICRF, "ICRF")]
    [InlineData(CcsdsReferenceFrame.GCRF, "GCRF")]
    [InlineData(CcsdsReferenceFrame.EME2000, "EME2000")]
    [InlineData(CcsdsReferenceFrame.ITRF, "ITRF")]
    [InlineData(CcsdsReferenceFrame.ITRF2000, "ITRF2000")]
    [InlineData(CcsdsReferenceFrame.ITRF2020, "ITRF2020")]
    public void EachFrame_IsTheOneWritten(CcsdsReferenceFrame frame, string name)
    {
        var spacecraft = Satellite(Leo(TestHelpers.EarthAtJ2000, Frame.ICRF, Start), Burn(3333.3333333, 1));
        var window = new Window(Start, Start.AddHours(3));
        var solution = spacecraft.Propagate(window, Precise);
        var oem = Oem.Parse(spacecraft.ToOem(window, TimeSpan.FromSeconds(60), new OemExportOptions { ReferenceFrame = frame, Originator = "ME" }).ToKvn());
        Assert.Equal("ME", oem.Header.Originator);
        Assert.All(oem.Segments, s => Assert.Equal(name, s.Metadata.ReferenceFrame));
        bool fixedToEarth = name.StartsWith("ITRF");
        var (position, velocity, between) = Compare(oem, solution, state => fixedToEarth ? state.ToFrame(Frame.ITRF93).ToStateVector() : state);
        _output.WriteLine($"MEASURE oem-frame-{name} position={position:E3} velocity={velocity:E3} between={between:E3}");
        Assert.InRange(position, 0, AtAState);
        Assert.InRange(velocity, 0, 1e-10);
        Assert.InRange(between, 0, BetweenStates);

        // The bias of the EME2000 (IAU 2006: 23.147 mas), and the turning axes of the ITRF, against the same state in the ICRF
        var written = oem.Segments[0].States[7];
        var icrf = solution.GetStateVector(oem.Segments[0].ToStateVectors()[7].Epoch);
        double angle = new Vector3(written.X, written.Y, written.Z).Angle(icrf.Position) * 180 / System.Math.PI * 3600e3;
        double speed = new Vector3(written.XDot, written.YDot, written.ZDot).Magnitude() * 1e3 - icrf.Velocity.Magnitude();
        switch (name)
        {
            case "EME2000":
                Assert.InRange(angle, 5, 23.147);
                break;
            case "ICRF" or "GCRF":
                Assert.InRange(angle, 0, 1e-3);
                break;
            default:
                Assert.InRange(speed, -500, -100);
                break;
        }
    }

    [Theory]
    [InlineData(CcsdsReferenceFrame.TEME)]
    [InlineData(CcsdsReferenceFrame.ECLIPJ2000)]
    [InlineData((CcsdsReferenceFrame)999)]
    public void AnotherFrame_IsRefused(CcsdsReferenceFrame frame)
    {
        var spacecraft = Satellite(Leo(TestHelpers.EarthAtJ2000, Frame.ICRF, Start));
        var window = new Window(Start, Start.AddHours(1));
        spacecraft.Propagate(window, Precise);
        Assert.Equal("options", Assert.Throws<ArgumentException>(() => spacecraft.ToOem(window, TimeSpan.FromSeconds(60), new OemExportOptions { ReferenceFrame = frame })).ParamName);
    }

    // The trajectory is in the ICRF whatever the inertial frame of the propagation
    [Theory]
    [InlineData("ECLIPJ2000")]
    [InlineData("B1950")]
    public void APropagationInAnotherInertialFrame_IsWrittenInTheOneAsked(string propagation)
    {
        var frame = new Frame(propagation);
        var spacecraft = Satellite(Leo(TestHelpers.EarthAtJ2000, frame, Start, covariance: true), Burn(3333.3333333, 1));
        var window = new Window(Start, Start.AddHours(3));
        var solution = spacecraft.Propagate(window, Precise);
        foreach (var asked in new[] { CcsdsReferenceFrame.ICRF, CcsdsReferenceFrame.EME2000, CcsdsReferenceFrame.ITRF })
        {
            var oem = Oem.Parse(spacecraft.ToOem(window, TimeSpan.FromSeconds(60), new OemExportOptions { ReferenceFrame = asked }).ToKvn());
            var (position, _, between) = Compare(oem, solution, state => state.ToFrame(asked == CcsdsReferenceFrame.ITRF ? Frame.ITRF93 : Frame.ICRF).ToStateVector());
            _output.WriteLine($"MEASURE oem-from-{propagation}-{asked} position={position:E3} between={between:E3}");
            Assert.InRange(position, 0, AtAState);
            Assert.InRange(between, 0, BetweenStates);
            AssertSigmas(oem.Segments[0].Covariances[0], Sigmas, 1e-9);
        }
    }

    // The sigmas (m, m/s) of a covariance of a message
    private static void AssertSigmas(OemCovariance covariance, double[] sigmas, double relative)
    {
        Assert.Equal("RTN", covariance.Matrix.ReferenceFrame);
        var matrix = covariance.Matrix.ToMatrixWithUnitConversion();
        for (int i = 0; i < 6; i++)
        {
            Assert.InRange(System.Math.Sqrt(matrix[i, i]) / sigmas[i] - 1, -relative, relative);
        }
    }

    [Fact]
    public void EachState_HasItsCovarianceInRtn_TheManeuverAddsItsErrorBetweenTwoBlocks()
    {
        var error = new ManeuverExecutionError { ShutoffSigma = 0.01, PointingSigma = 0.005 };
        var initial = Leo(TestHelpers.EarthAtJ2000, Frame.ICRF, Start, covariance: true);
        var window = new Window(Start, Start.AddHours(3));
        var spacecraft = Satellite(initial, Burn(3333.3333333, 5, error), Burn(7200, -5, error));
        var solution = spacecraft.Propagate(window, Precise);
        var oem = Oem.Parse(spacecraft.ToOem(window, TimeSpan.FromSeconds(60)).ToKvn());
        Assert.Equal(3, oem.Segments.Count);
        Assert.Empty(oem.Validate().Issues);
        AssertSigmas(oem.Segments[0].Covariances[0], Sigmas, 1e-12);

        double worst = 0;
        for (int b = 0; b < 3; b++)
        {
            var block = oem.Segments[b];
            Assert.Equal(block.States.Select(s => s.Epoch), block.Covariances.Select(c => c.Epoch));

            // Back in the frame of the states, against the covariance of the solution at the date
            var states = block.ToStateVectors();
            for (int i = 0; i < states.Count - (b < 2 ? 1 : 0); i++)
            {
                worst = System.Math.Max(worst, Relative(states[i].Covariance!.Value, solution.GetCovariance(states[i].Epoch)));
            }
        }

        _output.WriteLine($"MEASURE oem-covariance relative={worst:E3}");
        // Worst 6.4e-10: the 16 digits of the text and the date within a tick
        Assert.InRange(worst, 0, 2e-9);

        // At each maneuver: the error of Gates (JPL TR 32-504) written here, along the ΔV 1 % of it, across it 0.005 rad of it
        for (int b = 0; b < 2; b++)
        {
            var (before, after) = (oem.Segments[b].Covariances[^1].Matrix.ToMatrixWithUnitConversion(), oem.Segments[b + 1].Covariances[0].Matrix.ToMatrixWithUnitConversion());
            double[] expected = [0, 0, 0, 0.025 * 0.025, 0.05 * 0.05, 0.025 * 0.025];
            for (int i = 0; i < 6; i++)
            {
                Assert.Equal(expected[i], after[i, i] - before[i, i], System.Math.Max(1e-9, before[i, i] * 1e-9));
            }
        }

        Assert.All(spacecraft.ToOem(window, TimeSpan.FromSeconds(60), new OemExportOptions { IncludeCovariance = false }).Segments, s => Assert.Empty(s.Covariances));

        // Off in the propagation: nothing to write
        spacecraft.Propagate(window, Precise with { CovariancePropagation = CovariancePropagationOptions.None });
        Assert.All(spacecraft.ToOem(window, TimeSpan.FromSeconds(60)).Segments, s => Assert.Empty(s.Covariances));
    }

    private static double Relative(Matrix value, Matrix expected)
    {
        double worst = 0;
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                worst = System.Math.Max(worst, System.Math.Abs(value[i, j] - expected[i, j]) / System.Math.Sqrt(expected[i, i] * expected[j, j]));
            }
        }

        return worst;
    }

    // Maneuvers within 2 µs are one date for the blocks: the next one starts with the state and the covariance after them all
    [Fact]
    public void ManeuversWithinTwoMicroseconds_AreOneDate()
    {
        var error = new ManeuverExecutionError { ShutoffSigma = 0.01 };
        var spacecraft = Satellite(Leo(TestHelpers.EarthAtJ2000, Frame.ICRF, Start, covariance: true), Burn(3333.3333333, 2, error), Burn(3333.3333348, 5, error));
        var window = new Window(Start, Start.AddHours(2));
        var solution = spacecraft.Propagate(window, Precise);
        Assert.Equal(2, solution.Maneuvers.Count);
        var oem = Oem.Parse(spacecraft.ToOem(window, TimeSpan.FromSeconds(60)).ToKvn());
        Assert.Equal(2, oem.Segments.Count);
        var (before, after) = (oem.Segments[0].ToStateVectors()[^1], oem.Segments[1].ToStateVectors()[0]);
        Assert.Equal(before.Epoch, after.Epoch);
        // 1.5 µs of gravity, 1.3e-5 m/s
        Assert.Equal(7.0, (after.Velocity - before.Velocity).Magnitude(), 2e-5);
        var (p, q) = (oem.Segments[0].Covariances[^1].Matrix.ToMatrixWithUnitConversion(), oem.Segments[1].Covariances[0].Matrix.ToMatrixWithUnitConversion());
        Assert.Equal(0.02 * 0.02 + 0.05 * 0.05, q[4, 4] - p[4, 4], 1e-8);
    }

    [Fact]
    public void AManeuverAtAnEndOfTheWindow_OpensNoBlockOfOneState()
    {
        var spacecraft = Satellite(Leo(TestHelpers.EarthAtJ2000, Frame.ICRF, Start, covariance: true), Burn(3600, 2), Burn(7200, 3));
        var solution = spacecraft.Propagate(new Window(Start, Start.AddHours(3)), Precise);
        var between = Oem.Parse(spacecraft.ToOem(new Window(solution.Maneuvers[0].Epoch, solution.Maneuvers[1].Epoch), TimeSpan.FromSeconds(60)).ToKvn());

        // From the state after the first one to the state before the second one
        var block = Assert.Single(between.Segments);
        var states = block.ToStateVectors();
        Assert.Equal(61, states.Count);
        Assert.Equal(61, block.Covariances.Count);
        Assert.InRange((states[0].Velocity - solution.GetStateVector(solution.Maneuvers[0].Epoch).Velocity).Magnitude(), 0, 1e-5);
        Assert.InRange((states[^1].Velocity + solution.Maneuvers[1].DeltaV - solution.GetStateVector(solution.Maneuvers[1].Epoch).Velocity).Magnitude(), 0, 1e-5);
    }

    // Below the 8 states of the degree 7, a block takes 16 of the solution
    [Theory]
    [InlineData(180, 16)]
    [InlineData(420, 8)]
    public void AShortWindow_HoldsTheStatesOfItsInterpolation(double seconds, int states)
    {
        var spacecraft = Satellite(Leo(TestHelpers.EarthAtJ2000, Frame.ICRF, Start));
        var solution = spacecraft.Propagate(new Window(Start, Start.AddHours(1)), Precise);
        var oem = Oem.Parse(spacecraft.ToOem(new Window(Start.AddSeconds(60), Start.AddSeconds(60 + seconds)), TimeSpan.FromSeconds(60)).ToKvn());
        Assert.Equal(states, Assert.Single(oem.Segments).States.Count);
        var (position, _, between) = Compare(oem, solution);
        _output.WriteLine($"MEASURE oem-short-{seconds} position={position:E3} between={between:E3}");
        Assert.InRange(position, 0, AtAState);
        Assert.InRange(between, 0, BetweenStates);
    }

    // A state every second across the leap second of 2016-12-31: one of them is inside it, and time does not jump
    [Fact]
    public void ALeapSecond_IsASecondOfTheMessage()
    {
        var start = Time.Parse("2016-12-31T23:59:30Z");
        var spacecraft = Satellite(Leo(TestHelpers.EarthAtJ2000, Frame.ICRF, start), Burn(30.25, 5, start: start));
        var window = new Window(start, start.ToTai().AddSeconds(60).ToUtc());
        var solution = spacecraft.Propagate(window, Precise);
        var text = spacecraft.ToOem(window, TimeSpan.FromSeconds(1)).ToKvn();
        Assert.Contains("\n2016-12-31T23:59:60.0000000 ", text);
        Assert.Equal(2, text.Split("\n2016-12-31T23:59:60.2500000 ").Length - 1);
        Assert.Contains("STOP_TIME            = 2016-12-31T23:59:60.2500000", text);
        var oem = Oem.Parse(text);
        Assert.Equal(2, oem.Segments.Count);
        Assert.Equal(60.0, (oem.Segments[1].ToStateVectors()[^1].Epoch - oem.Segments[0].ToStateVectors()[0].Epoch).TotalSeconds, 6);
        var (position, _, between) = Compare(oem, solution);
        _output.WriteLine($"MEASURE oem-leap position={position:E3} between={between:E3}");
        Assert.InRange(position, 0, AtAState);
        Assert.InRange(between, 0, BetweenStates);
    }

    // The states of a table are written as they are, without a covariance, a block for each window
    [Fact]
    public void TheStatesGiven_AreWrittenToo()
    {
        var source = Satellite(Leo(TestHelpers.EarthAtJ2000, Frame.ICRF, Start, covariance: true));
        var solution = source.Propagate(new Window(Start, Start.AddHours(1)), Precise);
        var spacecraft = new Spacecraft(-1002, "TABLE", 500, Leo(TestHelpers.EarthAtJ2000, Frame.ICRF, Start));
        spacecraft.AddPropagatedStates(solution.Sample(new Window(Start, Start.AddHours(1)), TimeSpan.FromSeconds(60)).ToArray());
        var oem = Oem.Parse(spacecraft.ToOem(new Window(Start, Start.AddHours(1)), TimeSpan.FromSeconds(60)).ToKvn());
        Assert.Equal("UNKNOWN", oem.ObjectId);
        var block = Assert.Single(oem.Segments);
        Assert.Empty(block.Covariances);
        Assert.Equal(61, block.States.Count);
        // The states of the table have epochs in UTC, whose tick is the date written
        var written = Compare(oem, solution);
        _output.WriteLine($"MEASURE oem-other-1 position={written.Position:E3} between={written.Between:E3}");
        Assert.InRange(written.Position, 0, AtAState);
    }

    [Fact]
    public void ATle_IsWrittenOnceItIsPropagated()
    {
        var tle = new Tle("ISS", "1 25544U 98067A   24153.51782528  .00020137  00000-0  35889-3 0  9992", "2 25544  51.6398  47.8839 0005637  29.8232  78.0913 15.50112340456128");
        var spacecraft = new Spacecraft(-1003, "ISS", 420000, tle, cosparId: "1998-067A");
        var start = tle.Epoch.ToUtc();
        var window = new Window(start, start.AddHours(1));
        Assert.Throws<InvalidOperationException>(() => spacecraft.ToOem(window, TimeSpan.FromSeconds(60)));
        var solution = spacecraft.Propagate(window, Precise);
        var oem = Oem.Parse(spacecraft.ToOem(window, TimeSpan.FromSeconds(60)).ToKvn());
        Assert.Equal(("GCRF", "EARTH"), (oem.Segments[0].Metadata.ReferenceFrame, oem.Segments[0].Metadata.CenterName));
        var written = Compare(oem, solution);
        _output.WriteLine($"MEASURE oem-other-2 position={written.Position:E3} between={written.Between:E3}");
        Assert.InRange(written.Position, 0, AtAState);
    }

    [Fact]
    public void ATrajectoryAboutAnotherBody_NamesItsCentre()
    {
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        var initial = new KeplerianElements(2000e3, 0.01, 1.2, 0.3, 4.7, 0.2, moon, Start, Frame.ICRF).ToStateVector();
        var spacecraft = Satellite(initial);
        var window = new Window(Start, Start.AddHours(2));
        var solution = spacecraft.Propagate(window, Precise);
        var oem = Oem.Parse(spacecraft.ToOem(window, TimeSpan.FromSeconds(60)).ToKvn());
        Assert.Equal(("ICRF", "MOON"), (oem.Segments[0].Metadata.ReferenceFrame, oem.Segments[0].Metadata.CenterName));
        var written = Compare(oem, solution);
        _output.WriteLine($"MEASURE oem-other-3 position={written.Position:E3} between={written.Between:E3}");
        Assert.InRange(written.Position, 0, AtAState);
        foreach (var (asked, reason) in new[] { (CcsdsReferenceFrame.ITRF, "the ITRF is the frame of the Earth"), (CcsdsReferenceFrame.GCRF, "the GCRF is centred on the Earth") })
        {
            var refusal = Assert.Throws<ArgumentException>(() => spacecraft.ToOem(window, TimeSpan.FromSeconds(60), new OemExportOptions { ReferenceFrame = asked }));
            Assert.Equal("options", refusal.ParamName);
            Assert.Contains(reason, refusal.Message);
        }
    }

    [Fact]
    public void WhatHasNoTrajectoryThere_IsRefused()
    {
        var spacecraft = Satellite(Leo(TestHelpers.EarthAtJ2000, Frame.ICRF, Start));
        var window = new Window(Start, Start.AddHours(1));
        var step = TimeSpan.FromSeconds(60);
        Assert.Throws<InvalidOperationException>(() => spacecraft.ToOem(window, step));
        spacecraft.Propagate(window, Precise);
        Assert.Equal("step", Assert.Throws<ArgumentOutOfRangeException>(() => spacecraft.ToOem(window, TimeSpan.Zero)).ParamName);
        Assert.Equal("window", Assert.Throws<ArgumentOutOfRangeException>(() => spacecraft.ToOem(new Window(Start, Start.AddHours(2)), step)).ParamName);
        Assert.Equal("window", Assert.Throws<ArgumentException>(() => spacecraft.ToOem(new Window(Start, Start), step)).ParamName);
    }
}

/// <summary>The ITRF of an OEM with the Earth orientation parameters set: the ITRS of the process, in both ways.</summary>
[Collection(nameof(EarthOrientationCollection))]
public class SpacecraftToOemItrsTests
{
    public SpacecraftToOemItrsTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    [Fact]
    public void TheItrf_IsTheItrsOfTheProcess()
    {
        var start = Time.Parse("2026-03-01T00:00:00Z");
        var spacecraft = new Spacecraft(-1004, "SAT", 500, new KeplerianElements(6778e3, 0.001, 0.9, 0.3, 4.7, 0.2, TestHelpers.EarthAtJ2000, start, Frame.ICRF).ToStateVector());
        var window = new Window(start, start.AddHours(1));
        var solution = spacecraft.Propagate(window, new PropagationOptions());
        using (EarthOrientation.Set(EarthOrientation.From2025.Value))
        {
            var oem = Oem.Parse(spacecraft.ToOem(window, TimeSpan.FromSeconds(60), new OemExportOptions { ReferenceFrame = CcsdsReferenceFrame.ITRF }).ToKvn());
            var itrs = new Frames.ItrsFrame(EarthOrientation.From2025.Value);
            Assert.All(oem.Segments[0].ToStateVectors(), state =>
                Assert.InRange((state.Position - solution.GetStateVector(state.Epoch).ToFrame(itrs).ToStateVector().Position).Magnitude(), 0, 6e-9));
        }
    }
}
