// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

/// <summary>
/// The angles of a <see cref="StateVector"/> and of <see cref="KeplerianElements"/> brought into [0, 2π) without the bias
/// of the double 2π (#471): Ω, ω and ν of a state in (π, 2π) came back 2.4e-16 rad low on average, every angle given
/// negative to the elements too, and an angle in [−6.9e-16, 0) was fl(2π), 360 in degrees, which the OMM refused.
/// </summary>
/// <remarks>
/// The reference, <c>Data/StateAnglesReference/state_angles_reference.json</c>, comes from
/// <c>tools/normalize_angle/state_angles_reference.py</c> (mpmath 1.4.1): the exact node, argument of periapsis and true
/// anomaly of 600 double states (the HEO of #471 at e = 0.7277 and an orbit at e = 0.99), at 60 digits, each a double and
/// its rest.
/// </remarks>
public class StateAngleReferenceTests
{
    private const string ReferenceFile = "Data/StateAnglesReference/state_angles_reference.json";
    private static readonly TimeSystem.Time Epoch = new(new DateTime(2026, 1, 20, 6, 0, 0), TimeScale.TDB);
    private static readonly string[] AngleNames = ["node", "argument of periapsis", "true anomaly"];

    // The mean error of each angle over the states where it lies in [π, 4) and in [4, 2π), measured on Linux x64
    // (MEASURE lines). Before #471, the turn of the double 2π added: −2.5e-16 to −3.4e-16 rad in [π, 4), where the sum was
    // exact and every angle 2.449e-16 low, −3.5e-17 to −1.5e-16 in [4, 2π) (the issue: −2.25e-16 to −2.66e-16 over its
    // states). After it, the nearest double of each sum: +1.05e-16 to +1.91e-16 in [π, 4), where the doubles of an atan2
    // angle in [−π, −2.28] are as far apart as those of the sum and the nearest one lies 1.99e-16 above (no double is
    // nearer; the issue's figure), and −1.4e-18 to +2.4e-17 in [4, 2π). The bounds: in [π, 4) a positive mean below 2δ;
    // in [4, 2π) twice the worst over Linux x64, Windows x64 and macOS arm64 (MEASURE lines of the CI)
    private const double LowRangeMeanBound = 4.9e-16;
    private const double MeanBound = 4.8e-17;

    // The worst error of an angle, 7.2e-16 rad, twice over the three platforms (MEASURE lines of the CI)
    private const double WorstBound = 1.5e-15;

    private readonly ITestOutputHelper _output;
    private readonly CelestialBody _earth;

    public StateAngleReferenceTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
        _earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch, gravitationalParameter: TestHelpers.EarthKernelGm);
    }

    [Theory]
    [InlineData("HEO")]
    [InlineData("e0.99")]
    public void StateAngles_InTheSecondHalfTurn_AreNotBiased(string orbit)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ReferenceFile));
        Assert.Equal(document.RootElement.GetProperty("mu").GetDouble(), _earth.GM);

        // Per angle, the errors where it lies in [π, 4) (the sum of a turn exact before #471, so exactly 2.449e-16 low) and
        // in [4, 2π) (the sum rounded)
        var errors = new List<double>[3, 2];
        for (int k = 0; k < 3; k++)
        for (int range = 0; range < 2; range++)
            errors[k, range] = [];
        double worst = 0.0;
        foreach (var c in document.RootElement.GetProperty("cases").EnumerateArray()
                     .Where(c => c.GetProperty("orbit").GetString() == orbit))
        {
            var p = c.GetProperty("position").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            var v = c.GetProperty("velocity").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            var state = new StateVector(new Vector3(p[0], p[1], p[2]), new Vector3(v[0], v[1], v[2]), _earth, Epoch,
                Frames.Frame.ICRF);
            double[] actual = [state.AscendingNode(), state.ArgumentOfPeriapsis(), state.TrueAnomaly()];
            var expected = c.GetProperty("angles").EnumerateArray().ToArray();
            for (int k = 0; k < 3; k++)
            {
                double value = expected[k][0].GetDouble(), rest = expected[k][1].GetDouble();
                Assert.InRange(actual[k], 0.0, IO.Astrodynamics.Constants.TwoPi);
                Assert.True(actual[k] < IO.Astrodynamics.Constants.TwoPi);
                double error = actual[k] - value - rest;
                worst = System.Math.Max(worst, System.Math.Abs(error));
                if (value >= IO.Astrodynamics.Constants.PI) errors[k, value < 4.0 ? 0 : 1].Add(error);
            }
        }

        for (int k = 0; k < 3; k++)
        for (int range = 0; range < 2; range++)
        {
            string name = $"{AngleNames[k]} in {(range == 0 ? "[π, 4)" : "[4, 2π)")}";
            double mean = errors[k, range].Average();
            _output.WriteLine($"MEASURE #471 {orbit} {name}: mean error {mean:E3} rad over {errors[k, range].Count} states");
            Assert.True(errors[k, range].Count > 20);
            if (range == 0)
                Assert.True(mean > 0.0 && mean <= LowRangeMeanBound, $"{name}: mean error {mean:E3} rad");
            else
                Assert.True(System.Math.Abs(mean) <= MeanBound, $"{name}: mean error {mean:E3} rad");
        }

        _output.WriteLine($"MEASURE #471 {orbit} worst angle error {worst:E3} rad");
        Assert.True(worst <= WorstBound, $"worst error {worst:E3} rad");
    }

    // An angle given negative is stored as the nearest double of its value plus 2π (the reference of
    // NormalizeAngleReferenceTests), and one in [−6.9e-16, 0) as 0, below 360° in degrees: the OMM takes it (#471)
    [Fact]
    public void Elements_GivenNegativeAngles_StoreTheirNearestValueInATurn()
    {
        var ke = new KeplerianElements(7000000.0, 0.1, 1.0, -2.433466192466092, -0.9269237310413209, -1e-17, _earth,
            Epoch, Frames.Frame.ICRF);
        Assert.Equal(3.8497191147134946, ke.AscendingNode());
        Assert.Equal(5.356261576138266, ke.ArgumentOfPeriapsis());
        Assert.Equal(0.0, ke.MeanAnomaly());

        var tiny = new KeplerianElements(7000000.0, 0.1, 1.0, -1e-17, -1e-17, -1e-17, _earth, Epoch, Frames.Frame.ICRF);
        Assert.Equal(0.0, tiny.AscendingNode());
        Assert.Equal(0.0, tiny.ArgumentOfPeriapsis());
        Assert.Equal(0.0, tiny.MeanAnomaly());
        Assert.Equal(0.0, tiny.TrueAnomaly());
        var mean = MeanElements.CreateWithMeanMotion(new DateTime(2026, 1, 20), 15.0, 0.1, 1.0 * IO.Astrodynamics.Constants.Rad2Deg,
            tiny.AscendingNode() * IO.Astrodynamics.Constants.Rad2Deg, tiny.ArgumentOfPeriapsis() * IO.Astrodynamics.Constants.Rad2Deg,
            tiny.MeanAnomaly() * IO.Astrodynamics.Constants.Rad2Deg);
        Assert.Equal(0.0, mean.RightAscensionOfAscendingNode);
    }
}
