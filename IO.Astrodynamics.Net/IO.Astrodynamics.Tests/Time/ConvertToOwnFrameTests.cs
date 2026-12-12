// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Matrix = IO.Astrodynamics.Math.Matrix;

namespace IO.Astrodynamics.Tests.Time;

/// <summary>
/// A conversion of a <see cref="TimeSystem.Time"/> to its own frame is the identity (#510). Through TAI, a TDB time
/// came back a tick away at 2 of the 935 041 TT instants every 0.05 day from 1972 to 2100 (2024-05-09T12:00 and
/// 2078-02-02T18:00 TDB) and at 2 of 2 000 000 random ticks of that span: the start of a propagation moved by a tick,
/// and a covariance given at the start was rejected as given at another epoch. Since the conversions round TDB − TT to
/// the nearest tick (#625), it comes back a tick away at 1 of the 935 041 instants, 2032-12-20T20:24 TDB (found by an
/// exact replica of the two conversions, which finds the two instants above under truncation).
/// </summary>
public class ConvertToOwnFrameTests
{
    public ConvertToOwnFrameTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    public static TheoryData<long> TicksThatMovedThroughTai => new()
    {
        new DateTime(2024, 5, 9, 12, 0, 0).Ticks,
        new DateTime(2078, 2, 2, 18, 0, 0).Ticks,
        new DateTime(2032, 12, 20, 20, 24, 0).Ticks,
        650637292165637068L,
        626854470396592948L
    };

    [Theory]
    [MemberData(nameof(TicksThatMovedThroughTai))]
    public void ToTdb_OfATdbTime_IsTheTime(long ticks)
    {
        // Arrange
        var tdb = new TimeSystem.Time(new DateTime(ticks), TimeScale.TDB);

        // Act
        var converted = tdb.ToTdb();

        // Assert
        Assert.Equal(ticks, converted.DateTime.Ticks);
        LabelAssert.Equal(tdb, converted);
    }

    [Theory]
    [MemberData(nameof(TicksThatMovedThroughTai))]
    public void ConvertTo_TheOwnFrame_IsTheTime_InEveryFrame(long ticks)
    {
        foreach (var frame in new TimeScale[]
                 {
                     TimeScale.TDB, TimeScale.TT, TimeScale.TAI, TimeScale.UTC, TimeScale.GPS
                 })
        {
            var time = new TimeSystem.Time(new DateTime(ticks), frame);
            LabelAssert.Equal(time, time.ConvertTo(frame));
        }
    }

    [Fact]
    public void ConvertTo_AnotherFrame_StillGoesThroughTai()
    {
        // The TDB time of the instant of the rounding, to TT and back to TDB: the series at two arguments rounded on
        // either side of a half tick, a tick away
        var tdb = new TimeSystem.Time(new DateTime(2032, 12, 20, 20, 24, 0), TimeScale.TDB);
        Assert.Equal(1, tdb.ToTT().ToTdb().DateTime.Ticks - tdb.DateTime.Ticks);
    }

    [Fact]
    public void CovariancePropagation_FromATdbEpochThatMovedThroughTai_StartsThere()
    {
        // Arrange: a LEO with its covariance at 2024-05-09T12:00 TDB, the start of the window
        var epoch = new TimeSystem.Time(new DateTime(2024, 5, 9, 12, 0, 0), TimeScale.TDB);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var state = new KeplerianElements(6778137.0, 0.0005, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.3, 0.2, 1.0,
            earth, epoch, Frames.Frame.ICRF).ToStateVector();
        var covarianceTerms = new double[6, 6];
        for (int i = 0; i < 3; i++)
        {
            covarianceTerms[i, i] = 100.0;
            covarianceTerms[i + 3, i + 3] = 1e-4;
        }
        var covariance = new Matrix(covarianceTerms);

        var spacecraft = new Spacecraft(-5100, "CONVERT5100", 100.0, new StateVector(state.Position, state.Velocity, earth, epoch, Frames.Frame.ICRF, covariance), 1000.0,
            new Clock("convert5100", 65536));

        // Act: before #510 the propagator rejected the covariance, given at the epoch it had moved by a tick
        var propagator = new CentralBodyPropagator(new Window(epoch, epoch.AddHours(1.0)), spacecraft, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, OutputStep = TimeSpan.FromSeconds(60.0), ThirdBodies = new CelestialItem[] { earth }, CovariancePropagation = new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance } });
        var solution = propagator.Propagate();

        // Assert: the propagation starts at the epoch of the state, from the state itself, with its covariance
        LabelAssert.Equal(epoch, propagator.Window.StartDate);
        LabelAssert.Equal(epoch, solution.Segments[0].BaseEpoch);
        Assert.Equal(state.Position, solution.RecordGridStates()[0].Position);
        Assert.Equal(state.Velocity, solution.RecordGridStates()[0].Velocity);
        Assert.Equal(100.0, solution.GetCovariance(epoch).Get(0, 0));
    }
}
