// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.OrbitalParameters;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

/// <summary>
/// The perigee constraint of the equinoctial TLE fit (<c>MeanElementsConverter.ConstrainPerigee</c>, #757): a = P / (1 − e²)
/// and, for a perigee below the minimum, P = a_req (1 − e²), whose 1 − e·e cancelled near e = 1 (#472).
/// </summary>
/// <remarks>
/// The reference, <c>Data/ConicStateReference/perigee_clamp_reference.json</c>, comes from
/// <c>tools/conic_state/perigee_clamp_reference.py</c> (mpmath 1.4.1, 50 digits): a of the double P and e, or P of the
/// double a_req = fl(r_min / (1 − e)) and e, each a double and its rest.
/// </remarks>
public class TleFitPerigeeConstraintTests
{
    private const string ReferenceFile = "Data/ConicStateReference/perigee_clamp_reference.json";
    private static readonly Lazy<IReadOnlyList<ReferenceCase>> Reference = new(Load);

    // Twice the worst over Linux x64, Windows x64 and macOS arm64 (the MEASURE lines of CI run 46931758033, 2026-12-02),
    // rounded up to two digits, the same on the three: P 1.675e-16, a 1.725e-16 (1 − e·e: 2.223e-11)
    private const double RelativeBound = 3.5e-16;

    private readonly ITestOutputHelper _output;

    public TleFitPerigeeConstraintTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private void Measure(string what, double value) => _output.WriteLine($"MEASURE #757 {what}: {value:E3}");

    [Fact]
    public void ConstrainPerigee_IsTheConics()
    {
        // Arrange: e from 0 to 0.9999995 (the clamp of the fit), a perigee at half and at twice the minimum, for the Earth
        // and the Moon
        var cases = Reference.Value;

        // Act
        double worstP = 0.0, worstA = 0.0, worstFormer = 0.0;
        foreach (var c in cases)
        {
            var (p, a) = MeanElementsConverter.ConstrainPerigee(c.P, c.E, c.Minimum);
            double errorP = RelativeError(p, c.ExpectedP);
            double errorA = RelativeError(a, c.ExpectedA);

            // The former products, a / (1 − e·e) and a_req (1 − e·e), beside them
            double former = c.Raised ? c.Minimum / (1.0 - c.E) * (1.0 - c.E * c.E) : c.P / System.Math.Max(1e-12, 1.0 - c.E * c.E);
            double formerError = RelativeError(former, c.Raised ? c.ExpectedP : c.ExpectedA);
            _output.WriteLine(
                $"MEASURE #757 e = {c.E:R}, r_min = {c.Minimum:R}, raised {c.Raised}: P {errorP:E3}, a {errorA:E3} (1 − e·e: {formerError:E3})");
            worstP = System.Math.Max(worstP, errorP);
            worstA = System.Math.Max(worstA, errorA);
            worstFormer = System.Math.Max(worstFormer, formerError);

            // Assert: the orbit is raised exactly when its perigee is below the minimum, to a_req itself, and P is kept
            // otherwise
            if (c.Raised)
            {
                Assert.Equal(c.Minimum / (1.0 - c.E), a);
            }
            else
            {
                Assert.Equal(c.P, p);
            }
        }

        // Assert: within the rounding (1 − e·e: 2.2e-11 relative near e = 1)
        Measure("worst P relative error", worstP);
        Measure("worst a relative error", worstA);
        Measure("worst relative error of the former products", worstFormer);
        Assert.Equal(52, cases.Count);
        Assert.InRange(worstP, 0.0, RelativeBound);
        Assert.InRange(worstA, 0.0, RelativeBound);
    }

    [Fact]
    public void ConstrainPerigee_BelowTheBand_IsTheFormerForm()
    {
        // Arrange: below e = 0.5, 1 − e·e is the more accurate product (#472, choice 1), kept
        foreach (var c in Reference.Value.Where(c => c.E < 0.5))
        {
            // Act
            var (p, a) = MeanElementsConverter.ConstrainPerigee(c.P, c.E, c.Minimum);

            // Assert: bit for bit
            if (c.Raised)
            {
                double required = c.Minimum / (1.0 - c.E);
                Assert.Equal(required * (1.0 - c.E * c.E), p);
                Assert.Equal(required, a);
            }
            else
            {
                Assert.Equal(c.P / System.Math.Max(1e-12, 1.0 - c.E * c.E), a);
            }
        }
    }

    private static double RelativeError(double actual, Exact expected) => System.Math.Abs((actual - expected.High - expected.Low) / expected.High);

    private readonly record struct Exact(double High, double Low);

    private sealed record ReferenceCase(double E, double Minimum, double P, bool Raised, Exact ExpectedP, Exact ExpectedA);

    private static IReadOnlyList<ReferenceCase> Load()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ReferenceFile));
        static Exact Pair(JsonElement e) => new(e[0].GetDouble(), e[1].GetDouble());
        return document.RootElement.GetProperty("cases").EnumerateArray().Select(c => new ReferenceCase(
            c.GetProperty("e").GetDouble(), c.GetProperty("minimum").GetDouble(), c.GetProperty("p").GetDouble(),
            c.GetProperty("raised").GetBoolean(), Pair(c.GetProperty("expectedP")), Pair(c.GetProperty("expectedA")))).ToList();
    }
}
