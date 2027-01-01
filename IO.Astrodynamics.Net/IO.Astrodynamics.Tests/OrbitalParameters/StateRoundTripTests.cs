// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

/// <summary>
/// The perigee radius of a <see cref="StateVector"/> and the round trip state → <c>ToKeplerianElements()</c> →
/// <c>ToStateVector()</c> near e = 1 (#758): the semi-major axis of a state, −μ/(2ξ), cancels as e → 1, and the perigee
/// radius a (1 − e) and the semi-latus rectum (a (1 − e))(1 + e) of the elements carried its rounding into the state.
/// </summary>
/// <remarks>
/// The reference, <c>Data/ConicStateReference/state_round_trip_reference.json</c>, comes from
/// <c>tools/conic_state/state_round_trip_reference.py</c> (mpmath 1.4.1, 50 digits): the conic state of q, e and ν
/// rounded to doubles, the input of each case, and of that double state exactly p = |r × v|²/μ, e, q = p/(1 + e) and
/// a = −μ/(2ξ), each a double and its rest. The reference of the round trip is the input state itself.
/// </remarks>
public class StateRoundTripTests
{
    private const string ReferenceFile = "Data/ConicStateReference/state_round_trip_reference.json";
    private static readonly TimeSystem.Time Epoch = new(new DateTime(2026, 1, 20, 6, 0, 0), TimeScale.TT);
    private static readonly Lazy<RoundTripReference> Reference = new(Load);

    // Twice the worst over Linux x64, Windows x64 and macOS arm64 (the MEASURE lines of CI run 46934221519, 2026-12-02),
    // rounded up to two digits: q cos φ 1.240e-15 (the controls, the three alike; 7.4e-10 at e = 0.999999 before), the
    // round trips 4.237e-15 of |r| (the controls, Windows x64; 2.565e-15 on macOS arm64, 1.491e-15 on Linux x64) and
    // 1.256e-15 of |v| (near e = 1, Windows x64 and macOS arm64) times min(1, |1 + e cos ν|)
    private const double PerigeeRadiusBound = 2.5e-15;
    private const double PositionBound = 8.5e-15;
    private const double VelocityBound = 2.6e-15;

    private readonly ITestOutputHelper _output;
    private readonly CelestialBody _earth;

    public StateRoundTripTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
        _earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Epoch, gravitationalParameter: TestHelpers.EarthKernelGm);
        Assert.Equal(Reference.Value.Mu, _earth.GM);
    }

    private void Measure(string what, double value) => _output.WriteLine($"MEASURE #758 {what}: {value:E3}");

    private StateVector State(ReferenceCase c) =>
        new(new Vector3(c.R[0], c.R[1], c.R[2]), new Vector3(c.V[0], c.V[1], c.V[2]), _earth, Epoch, Frames.Frame.ICRF);

    // The groups of the cases by the eccentricity of the double state: the near-parabolic band of IsParabolic, near e = 1
    // outside it (0.99 to 1.01), and the controls
    private static string EccentricityGroup(ReferenceCase c) =>
        System.Math.Abs(c.E.High - 1.0) < 1e-6 ? "the band" : System.Math.Abs(c.E.High - 1.0) <= 0.01 ? "near e = 1" : "the controls";


    [Fact]
    public void PerigeeRadius_OfAState_IsTheConics()
    {
        // Arrange: e from 0.1 to 3, inside and outside the band of the products 0.5 ≤ e ≤ 2 and the near-parabolic band
        var cases = Reference.Value.Cases;

        // Act: PerigeeRadius() of the state against h²/(μ (1 + e)) at 50 digits. h = r × v carries the rounding of r and v
        // divided by cos φ, φ the flight-path angle, cos φ = (1 + e cos ν) / √(1 + 2e cos ν + e²), small where r and v are
        // nearly parallel (near the apoapsis of an ellipse near e = 1, near the asymptote of an open orbit): the error is
        // measured times cos φ, the rounding of the computation
        var worst = new Dictionary<string, double>();
        foreach (var c in cases)
        {
            var state = State(c);
            double error = System.Math.Abs((state.PerigeeRadius() - c.Q.High - c.Q.Low) / c.Q.High);
            double cosine = System.Math.Abs(1.0 + c.E0 * System.Math.Cos(c.Nu)) /
                            System.Math.Sqrt(1.0 + 2.0 * c.E0 * System.Math.Cos(c.Nu) + c.E0 * c.E0);
            _output.WriteLine($"MEASURE #758 q0 = {c.Q0:R}, e0 = {c.E0:R}, ν = {c.Nu:R}: q relative error {error:E3}, cos φ {cosine:E3}");
            string group = EccentricityGroup(c);
            worst[group] = System.Math.Max(worst.GetValueOrDefault(group), error * cosine);
        }

        // Assert: within the rounding of q in every group (before: 7.4e-10 at e = 0.999999, the energy's cancellation)
        foreach (var (group, error) in worst)
        {
            Measure($"worst q relative error cos φ, {group}", error);
        }

        Assert.Equal(272, cases.Count);
        Assert.Equal(3, worst.Count);
        Assert.All(worst.Values, error => Assert.InRange(error, 0.0, PerigeeRadiusBound));
    }

    [Fact]
    public void RoundTrip_ThroughTheElements_IsTheState()
    {
        // Arrange
        var cases = Reference.Value.Cases;

        // Act: state → ToKeplerianElements() → ToStateVector(), through AtEpoch at its own epoch and through the
        // equinoctial elements (ToStateVector, their Keplerian elements, those of the Keplerian elements), against the input.
        // The state of the elements carries the rounding of e and ν divided by 1 + e cos ν, which is small near the
        // apoapsis of an ellipse and the asymptote of an open orbit (ConicStateTests' "near"): the error is measured
        // times min(1, |1 + e cos ν|), the rounding of the conversion
        var worst = new Dictionary<string, (double Position, double Velocity)>();
        foreach (var c in cases)
        {
            var state = State(c);
            var elements = state.ToKeplerianElements();
            var back = elements.ToStateVector();
            var moved = state.AtEpoch(Epoch).ToStateVector();
            var equinoctial = state.ToEquinoctial();
            StateVector[] states = [back, moved, equinoctial.ToStateVector(), equinoctial.ToKeplerianElements().ToStateVector(), elements.ToEquinoctial().ToStateVector()];
            double conditioning = System.Math.Min(1.0, System.Math.Abs(1.0 + c.E0 * System.Math.Cos(c.Nu)));
            double position = states.Max(s => RelativeError(s.Position, state.Position));
            double velocity = states.Max(s => RelativeError(s.Velocity, state.Velocity));
            _output.WriteLine(
                $"MEASURE #758 q0 = {c.Q0:R}, e0 = {c.E0:R}, ν = {c.Nu:R}: |Δr|/|r| {position:E3}, |Δv|/|v| {velocity:E3}, |1 + e cos ν| {conditioning:E3}");
            string group = EccentricityGroup(c);
            var current = worst.GetValueOrDefault(group);
            worst[group] = (System.Math.Max(current.Position, position * conditioning), System.Math.Max(current.Velocity, velocity * conditioning));

            // The elements carry the perigee radius of the state, h²/(μ (1 + e)), and P = q (1 + e) agrees with it
            Assert.Equal(state.PerigeeRadius(), elements.PerigeeRadius());
            Assert.Equal(state.PerigeeRadius(), equinoctial.PerigeeRadius());
            if (c.E.High is >= 0.5 and <= 2.0)
            {
                Assert.Equal(state.PerigeeRadius() * (1.0 + state.Eccentricity()), equinoctial.P);
            }
        }

        // Assert: the state comes back to its rounding (before: 7e-10 of |r| at e = 0.999999)
        foreach (var (group, (position, velocity)) in worst)
        {
            Measure($"worst |Δr|/|r| min(1, |1 + e cos ν|) of the round trip, {group}", position);
            Measure($"worst |Δv|/|v| min(1, |1 + e cos ν|) of the round trip, {group}", velocity);
        }

        Assert.Equal(3, worst.Count);
        Assert.All(worst.Values, w => Assert.InRange(w.Position, 0.0, PositionBound));
        Assert.All(worst.Values, w => Assert.InRange(w.Velocity, 0.0, VelocityBound));
    }

    private static double RelativeError(Vector3 actual, Vector3 expected) => (actual - expected).Magnitude() / expected.Magnitude();

    private readonly record struct Exact(double High, double Low);

    private sealed record ReferenceCase(double Q0, double E0, double Nu, double[] R, double[] V, Exact P, Exact E, Exact Q, Exact A);

    private sealed record RoundTripReference(double Mu, IReadOnlyList<ReferenceCase> Cases);

    private static RoundTripReference Load()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ReferenceFile));
        var root = document.RootElement;
        static Exact Pair(JsonElement e) => new(e[0].GetDouble(), e[1].GetDouble());
        var cases = root.GetProperty("cases").EnumerateArray().Select(c => new ReferenceCase(
            c.GetProperty("q0").GetDouble(), c.GetProperty("e0").GetDouble(), c.GetProperty("nu").GetDouble(),
            c.GetProperty("r").EnumerateArray().Select(x => x.GetDouble()).ToArray(),
            c.GetProperty("v").EnumerateArray().Select(x => x.GetDouble()).ToArray(), Pair(c.GetProperty("p")),
            Pair(c.GetProperty("e")), Pair(c.GetProperty("q")), Pair(c.GetProperty("a")))).ToList();
        return new RoundTripReference(root.GetProperty("mu").GetDouble(), cases);
    }
}
