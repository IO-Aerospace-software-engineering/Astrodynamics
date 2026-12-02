// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Maneuver;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Maneuvers;

/// <summary>
/// The time to the phase of a <see cref="PhasingManeuver"/>, t1 / (2π) (E − e sin E), and the period of its phasing orbit,
/// t2 = t1 − t / N (#756): E − e sin E cancels near the periapsis at e → 1 (#484), which the library's one form of
/// Kepler's equation, (1 − e) E + e (E − sin E) for 0.5 ≤ e &lt; 1, does not.
/// </summary>
/// <remarks>
/// The reference, <c>Data/KeplerEquationReference/phasing_time_reference.json</c>, comes from
/// <c>tools/kepler_equation/phasing_time_reference.py</c> (mpmath 1.4.1, 50 digits): t and t2 of the double period, phase
/// and eccentricity, each a double and its rest. The inputs are doubles, so the reference is exact for them and measures
/// the computation alone.
/// </remarks>
public class PhasingTimeTests
{
    private const string ReferenceFile = "Data/KeplerEquationReference/phasing_time_reference.json";
    private static readonly Lazy<IReadOnlyList<ReferenceCase>> Reference = new(Load);

    // Twice the worst over Linux x64, Windows x64 and macOS arm64 (the MEASURE lines of CI run 46931758033, 2026-12-02),
    // rounded up to two digits, the same on the three: t 4.772e-16 relative near e = 1 (E − e sin E: 1.081e-10); t2
    // 1.022 ulp of t1 (E − e sin E: 0.674)
    private const double TimeBound = 9.6e-16;
    private const double PeriodUlps = 2.1;

    private readonly ITestOutputHelper _output;

    public PhasingTimeTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private void Measure(string what, double value) => _output.WriteLine($"MEASURE #756 {what}: {value:E3}");

    // The groups: below the band of the rewritten form (e < 0.5, E − e sin E kept bit for bit), inside it up to 0.99, and
    // near e = 1 (0.999 to 0.999999), where E − e sin E cancelled
    private static string Group(ReferenceCase c) => c.E < 0.5 ? "below e = 0.5" : c.E <= 0.99 ? "0.5 ≤ e ≤ 0.99" : "near e = 1";

    [Fact]
    public void TimeToPhase_IsKeplersEquation()
    {
        // Arrange: e from 0.1 to 0.999999, phases from 1e-6 rad to 2π − 1e-3, periods of 5400 s and 86164 s
        var cases = Reference.Value.Where(c => c.N == 1).ToList();

        // Act: t against its 50-digit value, and the former E − e sin E beside it
        var worst = new Dictionary<string, (double Time, double Former)>();
        foreach (var c in cases)
        {
            double t = PhasingManeuver.TimeToPhase(c.T1, c.Phase, c.E);
            double anomaly = IO.Astrodynamics.OrbitalParameters.OrbitalParameters.EllipticAnomaly(c.Phase, c.E);
            double former = c.T1 / IO.Astrodynamics.Constants.TwoPi * (anomaly - c.E * System.Math.Sin(anomaly));
            double error = RelativeError(t, c.T);
            double formerError = RelativeError(former, c.T);
            _output.WriteLine($"MEASURE #756 e = {c.E:R}, Δθ = {c.Phase:R}, t1 = {c.T1:R}: t relative error {error:E3} (E − e sin E: {formerError:E3})");
            var current = worst.GetValueOrDefault(Group(c));
            worst[Group(c)] = (System.Math.Max(current.Time, error), System.Math.Max(current.Former, formerError));
        }

        // Assert: within the rounding of t (E − e sin E: 1e-10 relative near e = 1)
        foreach (var (group, (time, former)) in worst)
        {
            Measure($"worst t relative error, {group}", time);
            Measure($"worst t relative error of E − e sin E, {group}", former);
        }

        Assert.Equal(198, cases.Count);
        Assert.Equal(3, worst.Count);
        Assert.All(worst.Values, w => Assert.InRange(w.Time, 0.0, TimeBound));
    }

    [Fact]
    public void TimeToPhase_BelowTheBand_IsTheFormerForm()
    {
        // Arrange: below e = 0.5, E − e sin E is the more accurate form (#484), kept
        foreach (var c in Reference.Value.Where(c => c.E < 0.5))
        {
            double anomaly = IO.Astrodynamics.OrbitalParameters.OrbitalParameters.EllipticAnomaly(c.Phase, c.E);

            // Act and Assert: bit for bit
            Assert.Equal(c.T1 / IO.Astrodynamics.Constants.TwoPi * (anomaly - c.E * System.Math.Sin(anomaly)), PhasingManeuver.TimeToPhase(c.T1, c.Phase, c.E));
        }
    }

    [Fact]
    public void PhasingPeriod_IsWithinItsRounding()
    {
        // Arrange: N = 1 and 3
        var cases = Reference.Value;

        // Act: t2 = t1 − t / N against its 50-digit value, in ulps of t1 (#755's unit), from which the Δv and the hold of
        // the maneuver follow, and the former E − e sin E beside it
        double worst = 0.0, worstFormer = 0.0;
        foreach (var c in cases)
        {
            double t2 = PhasingManeuver.PhasingPeriod(c.T1, c.Phase, c.E, (uint)c.N);
            double anomaly = IO.Astrodynamics.OrbitalParameters.OrbitalParameters.EllipticAnomaly(c.Phase, c.E);
            double former = c.T1 - c.T1 / IO.Astrodynamics.Constants.TwoPi * (anomaly - c.E * System.Math.Sin(anomaly)) / (uint)c.N;
            double ulp = System.Math.BitIncrement(c.T1) - c.T1;
            worst = System.Math.Max(worst, System.Math.Abs(t2 - c.T2.High - c.T2.Low) / ulp);
            worstFormer = System.Math.Max(worstFormer, System.Math.Abs(former - c.T2.High - c.T2.Low) / ulp);
        }

        // Assert: t2 within its rounding with either form (#755: within about 2 ulp of t1), so the Δv and the hold do not
        // move beyond it
        Measure("worst t2 error in ulps of t1", worst);
        Measure("worst t2 error of E − e sin E in ulps of t1", worstFormer);
        Assert.Equal(396, cases.Count);
        Assert.InRange(worst, 0.0, PeriodUlps);
    }

    private static double RelativeError(double actual, Exact expected) => System.Math.Abs((actual - expected.High - expected.Low) / expected.High);

    private readonly record struct Exact(double High, double Low);

    private sealed record ReferenceCase(double E, double Phase, double T1, int N, Exact T, Exact T2);

    private static IReadOnlyList<ReferenceCase> Load()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ReferenceFile));
        static Exact Pair(JsonElement e) => new(e[0].GetDouble(), e[1].GetDouble());
        return document.RootElement.GetProperty("cases").EnumerateArray().Select(c => new ReferenceCase(
            c.GetProperty("e").GetDouble(), c.GetProperty("phase").GetDouble(), c.GetProperty("t1").GetDouble(),
            c.GetProperty("n").GetInt32(), Pair(c.GetProperty("t")), Pair(c.GetProperty("t2")))).ToList();
    }
}
