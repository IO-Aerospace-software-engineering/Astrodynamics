// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// The attitude record between the outputs of a propagation against the law it samples (#592), the figures of
/// <c>docs/reference/attitudes.md</c>, "Frames and interpolation": the record is the exact SLERP of the samples of a law, which
/// the type-3 CK computes, and densifying is left to the output step (choice 1 of #537, kept by S. Guillet, 2026-12-04,
/// option D of the design of #592).
/// </summary>
/// <remarks>
/// <para>
/// The reference is the law itself, <see cref="Attitude.ComputeStateOrientation"/> on the state of the solution at the
/// epoch (RK7(8)), and for <see cref="NadirAttitude"/> also its closed form, the angle between the front axis of the record
/// and −r̂ of the solution; both read every 0.25 s over the window. The angles are taken by atan2 (the angle of q₁⁻¹ q₂,
/// the angle between two vectors from their cross and dot products), whose floor is a few ulps, not the 2e-8 rad of an
/// arccosine.
/// </para>
/// <para>
/// <b>Limits.</b> Each figure is pinned within 1 % of the value the documentation states (Linux x64, 2026-12-04). The
/// figures are the interpolation residual of a law on its samples, a geometric quantity of the orbit, the law and the output
/// step: the states differ between Linux, Windows and macOS arm64 by the integration noise, below 1e-8 m on these runs
/// (<see cref="AttitudeRecordTests"/>, <c>PositionAgainstSolution</c>), which moves a residual of 1e-5 rad or more by less
/// than 1e-12 of itself, and the epoch of the worst value is on a fixed grid. The 1 % is the rounding of the documented
/// figures to their printed digits, not a noise allowance. A change that densifies the record (#592's option A) fails
/// these tests, and the documentation changes with them.
/// </para>
/// </remarks>
[Trait("Category", "Validation")]
public class AttitudeBetweenOutputsTests
{
    private readonly ITestOutputHelper _output;

    public AttitudeBetweenOutputsTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static readonly TimeSystem.Time Start = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);

    private sealed record Case(double A, double E, double I, double Raan, double ArgP, double M, double Duration);

    /// <summary>#592's orbit: nadir passes within 0.5° of −front, where the shortest arc turns its roll fast.</summary>
    private static readonly Case Issue = new(6878137.0, 0.0, 0.5, 0.0, 0.0, 60.0, 1200.0);

    /// <summary>An inclined LEO, one orbit.</summary>
    private static readonly Case Leo = new(6778137.0, 0.001, 51.6, 30.0, 40.0, 10.0, 5600.0);

    private static (Spacecraft Spacecraft, PropagationSolution Solution, Attitude Law) Run(int naifId, Case c, string law, double outputStep)
    {
        var earth = PlanetsAndMoons.EarthBody;
        var d = IO.Astrodynamics.Constants.Deg2Rad;
        var orbit = new KeplerianElements(c.A, c.E, c.I * d, c.Raan * d, c.ArgP * d, c.M * d, earth, Start, Frames.Frame.ICRF);
        var sc = new Spacecraft(naifId, "ATTBETWEEN" + (-naifId), 1000.0, orbit);
        Attitude attitude = law switch
        {
            "Nadir" => new NadirAttitude(Start, TimeSpan.Zero, earth),
            "InstrumentTriad" => new TriadAttitude(
                sc.AddCircularInstrument("CAM", 0.1, Vector3.VectorZ, Vector3.VectorX, new Vector3(0.3, 0.5, 0.2)),
                new CelestialAttitudeTarget(earth), new CelestialAttitudeTarget(Stars.SunBody), Start, TimeSpan.Zero, earth),
            _ => throw new ArgumentException(law)
        };
        sc.SetManeuvers(attitude);
        var solution = sc.Propagate(new Window(Start, Start.AddSeconds(c.Duration)), new PropagationOptions { OutputStep = TimeSpan.FromSeconds(outputStep) });
        return (sc, solution, attitude);
    }

    private static double Angle(in Quaternion a, in Quaternion b)
    {
        var q = a.Conjugate() * b;
        return 2.0 * System.Math.Atan2(q.VectorPart.Magnitude(), System.Math.Abs(q.W));
    }

    private static double Angle(in Vector3 a, in Vector3 b) => System.Math.Atan2(a.Cross(b).Magnitude(), a.Dot(b));

    private static Quaternion LawAt(PropagationSolution solution, Attitude law, in TimeSystem.Time t) =>
        law.ComputeStateOrientation(solution.GetStateVector(t)).Rotation;

    private static double FrontFromNadir(PropagationSolution solution, in Quaternion q, in TimeSystem.Time t) =>
        Angle(Spacecraft.Front.Rotate(q), solution.GetStateVector(t).Position.Inverse());

    private static IEnumerable<TimeSystem.Time> Grid(double duration)
    {
        for (double s = 0.0; s <= duration; s += 0.25) yield return Start.AddSeconds(s);
    }

    private static void AssertPinned(double measured, double documented, string what) =>
        Assert.True(System.Math.Abs(measured - documented) <= 0.01 * documented, $"{what}: {measured:E4}, documented {documented:E3}");

    /// <summary>
    /// The residual of the record against the law on the inclined LEO, at 10, 60, 300 and 600 s outputs, the law and, for
    /// the nadir law, the angle of the front axis from nadir (attitudes.md, "Between output epochs").
    /// </summary>
    [Theory]
    [InlineData("Nadir", 10.0, 4.53e-5, 4.10e-5, -5931)]
    [InlineData("Nadir", 60.0, 1.63e-3, 1.48e-3, -5932)]
    [InlineData("Nadir", 300.0, 4.05e-2, 3.48e-2, -5933)]
    [InlineData("Nadir", 600.0, 1.60e-1, 1.27e-1, -5934)]
    [InlineData("InstrumentTriad", 10.0, 4.19e-5, 0.0, -5935)]
    [InlineData("InstrumentTriad", 60.0, 1.51e-3, 0.0, -5936)]
    [InlineData("InstrumentTriad", 300.0, 3.65e-2, 0.0, -5937)]
    public void InclinedLeo_ResidualBetweenOutputs(string law, double outputStep, double documented, double documentedPointing, int naifId)
    {
        var (sc, solution, attitude) = Run(naifId, Leo, law, outputStep);
        double worst = 0.0, worstPointing = 0.0;
        foreach (var t in Grid(Leo.Duration))
        {
            var q = sc.Frame.GetStateOrientationToIcrf(t).Rotation;
            worst = System.Math.Max(worst, Angle(q, LawAt(solution, attitude, t)));
            if (law == "Nadir") worstPointing = System.Math.Max(worstPointing, FrontFromNadir(solution, q, t));
        }

        _output.WriteLine($"MEASURE #592 {law} {outputStep} s: record - law {worst:E3} rad, front - nadir {worstPointing:E3} rad ({worstPointing * IO.Astrodynamics.Constants.Rad2Deg:F3} deg)");
        AssertPinned(worst, documented, "record - law");
        if (law == "Nadir") AssertPinned(worstPointing, documentedPointing, "front - nadir");
    }

    /// <summary>
    /// #592's case: the front axis 1.037° from nadir and the roll π from the law at 60 s outputs, where nadir passes within
    /// 0.5° of −front; the CK the library writes (<c>pxform</c>) carries it, within the agreement of the CK with the record.
    /// </summary>
    [Fact]
    public void NearTheSingularityOfTheShortestArc_TheRecordAndItsCk()
    {
        var (sc, solution, attitude) = Run(-5930, Issue, "Nadir", 60.0);
        double worst = 0.0, worstPointing = 0.0;
        foreach (var t in Grid(Issue.Duration))
        {
            var q = sc.Frame.GetStateOrientationToIcrf(t).Rotation;
            worst = System.Math.Max(worst, Angle(q, LawAt(solution, attitude, t)));
            worstPointing = System.Math.Max(worstPointing, FrontFromNadir(solution, q, t));
        }

        var directory = new DirectoryInfo(Path.Combine("Data", "User", "AttitudeBetweenOutputs"));
        if (directory.Exists) directory.Delete(true);
        using var kernels = sc.WriteKernels(directory);
        var at = Start.AddSeconds(450.0);
        var ck = SpiceApi.Instance.TransformFrame(at, new Frames.Frame(sc.Frame.Name), Frames.Frame.ICRF).Rotation;
        var managed = sc.Frame.GetStateOrientationToIcrf(at).Rotation;
        double ckPointing = FrontFromNadir(solution, ck, at);

        _output.WriteLine($"MEASURE #592 singular case: record - law {worst:E3} rad, front - nadir {worstPointing * IO.Astrodynamics.Constants.Rad2Deg:F4} deg; " +
                          $"at 450 s CK front - nadir {ckPointing * IO.Astrodynamics.Constants.Rad2Deg:F4} deg, CK - record {Angle(ck, managed):E2} rad");
        AssertPinned(worstPointing, 1.037 * IO.Astrodynamics.Constants.Deg2Rad, "front - nadir");
        AssertPinned(worst, System.Math.PI, "record - law");
        AssertPinned(ckPointing, 1.037 * IO.Astrodynamics.Constants.Deg2Rad, "CK front - nadir at 450 s");
        // The CK against the record: the CK's floor, the spacing of the encoded SCLK (2.4e-7 s in 2024) times the rate of
        // the record there, 3.3e-9 rad measured; ManagedAgainstCk (1.3e-9 rad) is that floor at the rates of the grid
        Assert.True(Angle(ck, managed) <= 1.0e-8, $"CK - record {Angle(ck, managed):E3} rad");
    }

    /// <summary>#592's case at shorter output steps: the turn of the roll, about 16 s long, resolved by the samples.</summary>
    [Theory]
    [InlineData(10.0, 1.96e-1, 3.37e-3, -5938)]
    [InlineData(1.0, 2.61e-3, 3.50e-5, -5939)]
    public void NearTheSingularityOfTheShortestArc_ShorterOutputSteps(double outputStep, double documented, double documentedPointing, int naifId)
    {
        var (sc, solution, attitude) = Run(naifId, Issue, "Nadir", outputStep);
        double worst = 0.0, worstPointing = 0.0;
        foreach (var t in Grid(Issue.Duration))
        {
            var q = sc.Frame.GetStateOrientationToIcrf(t).Rotation;
            worst = System.Math.Max(worst, Angle(q, LawAt(solution, attitude, t)));
            worstPointing = System.Math.Max(worstPointing, FrontFromNadir(solution, q, t));
        }

        _output.WriteLine($"MEASURE #592 singular case at {outputStep} s: record - law {worst:E3} rad, front - nadir {worstPointing:E3} rad ({worstPointing * IO.Astrodynamics.Constants.Rad2Deg:F4} deg)");
        AssertPinned(worst, documented, "record - law");
        AssertPinned(worstPointing, documentedPointing, "front - nadir");
    }
}
