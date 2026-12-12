// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Quaternion = IO.Astrodynamics.Math.Quaternion;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// A propagation whose output step did not divide its window ran to its last output, round(L/ΔT)·ΔT, up to ΔT/2 past
/// the window (#626). Its caches ended with the window (the orientation of the central body 120 s after it, the bodies
/// 240 s after it), and a read past their last grid point was held there (the Earth stopped turning) or extrapolated (the
/// bodies). Since 11.0.0 the propagation ends at the window end whatever its step (R11 of #668, choice 6), and the reads
/// past the last grid point of a cache still read the frame at their epoch; since #955 a propagation has no output step. The case of #626: a LEO, r = 6878.137 km,
/// v = (0, 5.3829, 5.3829) km/s in ICRF, EGM2008 10×10, 7.0e8 s TT after J2000.
/// </summary>
public class PropagationPastTheWindowTests
{
    private static readonly TimeSystem.Time Start =
        new TimeSystem.Time(new DateTime(2000, 1, 1, 12, 0, 0), TimeScale.TT).AddSeconds(7.0e8);

    private readonly ITestOutputHelper _output;

    public PropagationPastTheWindowTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static CelestialBody Earth() => new(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start,
        new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10));

    private static Spacecraft NewSpacecraft(CelestialBody earth, int naifId) =>
        new(naifId, "PAST" + -naifId, 1000.0, new StateVector(new Vector3(6878137.0, 0.0, 0.0), new Vector3(0.0, 5382.9, 5382.9), earth, Start,
                Frames.Frame.ICRF), 3000.0,
            new Clock("past" + -naifId, 65536));

    private static double RotationAngle(Quaternion expected, Quaternion actual)
    {
        var difference = expected.Conjugate() * actual;
        return 2.0 * System.Math.Asin(System.Math.Min(1.0, difference.VectorPart.Magnitude() / difference.Magnitude()));
    }

    /// <summary>
    /// A propagation over a window that a step of 600 s or 3 600 s does not divide integrates its window, to its end, the
    /// steps summing to the window, both paths that build the forces (RK7(8) at 1e-12 and Velocity-Verlet at the step),
    /// with the Moon and the Sun. On a85098d its output grid of 600 s ended 180 s before its end, where the Earth was held
    /// 8.75e-3 rad off: its final state was 6.9 mm from that of a propagation of 4 200 s (#626, row 1); from #626 to 11.0.0
    /// it integrated those 4 200 s, 300 s past its window; since #955 a propagation has no output step.
    /// </summary>
    [Theory]
    [InlineData("RK", 3900.0, 600.0)]
    [InlineData("VV", 3900.0, 600.0)]
    [InlineData("RK", 88200.0, 3600.0)]
    public void ToTheWindowEnd_IsThePropagationOfTheWindow(string integrator, double length, double step)
    {
        // Arrange
        var earth = Earth();
        var bodies = new CelestialItem[] { earth, PlanetsAndMoons.MoonBody, Stars.SunBody };
        var spacecraft = NewSpacecraft(earth, integrator == "RK" ? (length < 10000.0 ? -6261 : -6263) : -6265);
        var window = new Window(Start, Start.AddSeconds(length));

        // Act
        var solution = integrator == "RK"
            ? spacecraft.Propagate(window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }, ThirdBodies = bodies, CovariancePropagation = CovariancePropagationOptions.None })
            : spacecraft.Propagate(window, new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(step) }, ThirdBodies = bodies });

        // Assert: the accepted steps sum to the window, the last ending at its end
        var steps = solution.Segments.SelectMany(s => s.Steps).ToArray();
        _output.WriteLine($"MEASURE #626 {integrator} L {length} s, step {step} s: {steps.Length} steps");
        Assert.Equal(PropagationTimeArgument.Tt.SecondsBetween(Start, Start.AddSeconds(length)), steps.Sum(s => s.StepSizeSeconds), 9);
        LabelAssert.Equal(window.EndDate.ToTdb(), solution.Window.EndDate);
    }

    /// <summary>
    /// A read of the orientation cache after its last grid point reads the frame at the epoch: 60, 180 and 600 s after it
    /// the Earth's orientation against CSPICE <c>sxform</c>. On a85098d it was held at the last grid point: 4.4e-3, 1.3e-2
    /// and 4.4e-2 rad off.
    /// </summary>
    [Theory]
    [InlineData(60.0)]
    [InlineData(180.0)]
    [InlineData(600.0)]
    public void OrientationCache_PastItsLastGridPoint_ReadsTheFrame(double pastTheGrid)
    {
        // Arrange: a window of 3 900 s, whose grid of 60 s from 120 s before its start ends at 4 020 s
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var tdbStart = Start.ToTdb();
        var cache = new PropagationFrameOrientationCache(new Window(tdbStart, tdbStart.AddSeconds(3900.0)), earth.Frame,
            TimeSpan.FromSeconds(60.0));
        var epoch = tdbStart.AddSeconds(4020.0 + pastTheGrid);

        // Act
        var cached = cache.GetOrientation(epoch);

        // Assert: the frame read at the epoch, CSPICE's own value
        var spice = SpiceApi.Instance.TransformFrame(epoch, earth.Frame, Frames.Frame.ICRF);
        double angle = RotationAngle(spice.Rotation, cached.Rotation);
        _output.WriteLine($"MEASURE #626 orientation {pastTheGrid} s past the grid: {angle:E3} rad from sxform");
        Assert.True(angle <= 2.3e-16, $"{angle:E3} rad");
        Assert.Equal(spice.AngularVelocity, cached.AngularVelocity);
    }

    /// <summary>
    /// A read of the ephemeris cache after its last grid point, or before its first, reads the body's ephemeris at the
    /// epoch: the Moon from the Earth 1 680 s after the grid (row 2 of #626) and 600 s before it against CSPICE
    /// <c>spkezr</c>. On a85098d the 8-point polynomial of the end points was extrapolated: see the MEASURE line.
    /// </summary>
    [Theory]
    [InlineData(1680.0)]
    [InlineData(-600.0)]
    public void EphemerisCache_OutsideItsGrid_ReadsTheEphemeris(double fromTheGrid)
    {
        // Arrange: a window of 3 900 s, whose grid of 60 s from 240 s before its start ends 240 s after its end
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var tdbStart = Start.ToTdb();
        var cache = new PropagationEphemerisCache(new Window(tdbStart, tdbStart.AddSeconds(3900.0)),
            new (CelestialItem, Aberration)[] { (PlanetsAndMoons.MoonBody, Aberration.None) }, earth,
            TimeSpan.FromSeconds(60.0));
        var epoch = fromTheGrid > 0.0 ? tdbStart.AddSeconds(4140.0 + fromTheGrid) : tdbStart.AddSeconds(-240.0 + fromTheGrid);

        // Act
        var position = cache.GetPosition(PlanetsAndMoons.Moon.NaifId, Aberration.None, epoch);
        var (statePosition, stateVelocity) = cache.GetState(PlanetsAndMoons.Moon.NaifId, Aberration.None, epoch);

        // Assert
        var spice = SpiceApi.Instance.ReadEphemeris(epoch, PlanetsAndMoons.Earth.NaifId, PlanetsAndMoons.Moon.NaifId,
            Frames.Frame.ICRF, Aberration.None);
        double apart = (position - spice.Position).Magnitude();
        _output.WriteLine($"MEASURE #626 Moon {fromTheGrid} s from the grid: {apart:E3} m from spkezr");
        Assert.Equal(spice.Position, position);
        Assert.Equal(spice.Position, statePosition);
        Assert.Equal(spice.Velocity, stateVelocity);
    }
}
