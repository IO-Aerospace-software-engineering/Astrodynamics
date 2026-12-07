// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.OrbitalParameters;
using Xunit;
using Xunit.Abstractions;
using CelestialBody = IO.Astrodynamics.Body.CelestialBody;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

/// <summary>
/// The failure of the fit of <see cref="OrbitalParameters.ToTle"/> (#912): when no iteration produced a TLE, the
/// <see cref="InvalidOperationException"/> says so and why, with the exception of the iteration that ended the fit as
/// inner exception, and prints no best position error (before, "Best position error: 1797693134862315…m", the
/// <see cref="double.MaxValue"/> of no TLE, and no cause); a fit that produced TLEs but did not converge reports its best
/// position error as before; a fit that converges returns a TLE of the elements it fits.
/// </summary>
public class TleFitFailureTests
{
    private static readonly TimeSystem.Time Epoch = new(2021, 1, 20, 12, 50, 14, TimeSystem.TimeScale.UTC);

    private static readonly string[] IssLines =
    [
        "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
        "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703"
    ];

    private readonly ITestOutputHelper _output;

    public TleFitFailureTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static CelestialBody EarthAtEpoch => new(399, Frames.Frame.ECLIPJ2000, Epoch);

    // An osculating orbit of a = 1800 km about the Earth: its mean motion √(μ/a³) is 113.7 rev/day, which the mean motion
    // field of a TLE, NN.NNNNNNNN, cannot hold (#880), so the first iteration, which writes these elements as a TLE, throws
    private static KeplerianElements SubSurfaceOrbit() =>
        new(1_800_000.0, 0.001, 0.9, 0.1, 0.2, 0.3, EarthAtEpoch, Epoch, Frames.Frame.TEME);

    [Fact]
    public void ToTle_NoIterationProducesATle_SaysSoAndCarriesTheCause()
    {
        var orbit = SubSurfaceOrbit();
        // The rule of #880: the mean motion of the first trial, 86400 / 2π · √(μ/a³), rounds to 100 rev/day or more
        var revolutionsPerDay = System.Math.Sqrt(orbit.Observer.GM / System.Math.Pow(1_800_000.0, 3)) * 86400.0 / IO.Astrodynamics.Constants.TwoPi;
        Assert.True(revolutionsPerDay >= 100.0);

        var e = Assert.Throws<InvalidOperationException>(() => orbit.ToTle("SUB", 12345, "20001A"));
        _output.WriteLine(e.Message);

        Assert.Contains("no iteration produced a TLE", e.Message);
        Assert.Contains("iteration 1 of 15 failed", e.Message);
        Assert.DoesNotContain("Best position error", e.Message);
        Assert.DoesNotContain("1797693134862315", e.Message);
        var inner = Assert.IsType<ArgumentException>(e.InnerException);
        Assert.Contains("mean motion", inner.Message);
        Assert.Contains("99.99999999 rev/day", inner.Message);
        Assert.Null(inner.ParamName);
        Assert.Contains(inner.Message, e.Message);
        Assert.DoesNotContain("orbitalParams", e.Message);
    }

    [Fact]
    public void ToTle_SpiceRefusesTheFirstTrial_CarriesSpiceError()
    {
        // An orbit below the surface of a mean motion the TLE field holds: a = 4000 km, √(μ/a³) 34.3 rev/day; reading its
        // first trial TLE, SPICE refuses it (getelm_c's bounds on the mean motion, 0 to 20 rev/day), and a TLE SPICE cannot
        // read throws InvalidOperationException with SPICE's message (#454, #711)
        var orbit = new KeplerianElements(4_000_000.0, 0.001, 0.9, 0.1, 0.2, 0.3, EarthAtEpoch, Epoch, Frames.Frame.TEME);

        var e = Assert.Throws<InvalidOperationException>(() => orbit.ToTle("SUB", 12345, "20001A"));
        _output.WriteLine(e.Message);

        Assert.Contains("no iteration produced a TLE", e.Message);
        Assert.Contains("iteration 1 of 15 failed", e.Message);
        Assert.DoesNotContain("Best position error", e.Message);
        var inner = Assert.IsAssignableFrom<InvalidOperationException>(e.InnerException);
        Assert.Contains("mean motion", inner.Message);
        Assert.Contains(inner.Message, e.Message);
    }

    [Fact]
    public void ToTle_ZeroIterations_SaysThatNoneRan()
    {
        var state = new Tle("ISS", IssLines[0], IssLines[1]).ToOsculating();

        var e = Assert.Throws<InvalidOperationException>(() =>
            state.ToTle("ISS", 25544, "98067A", new TleFitOptions { MaxIterations = 0 }));
        _output.WriteLine(e.Message);

        Assert.Contains("no iteration produced a TLE", e.Message);
        Assert.Contains("maximum number of iterations is 0", e.Message);
        Assert.DoesNotContain("Best position error", e.Message);
        Assert.Null(e.InnerException);
    }

    [Fact]
    public void ToTle_ProducesTlesWithoutConverging_ReportsTheBestPositionError()
    {
        // One iteration writes the osculating elements of the ISS as mean elements, whose SGP4 state lies kilometres off
        // the state (the short-period terms), above the 10 km the fit accepts (asserted below), and stops: no TLE within
        // the tolerance
        var state = new Tle("ISS", IssLines[0], IssLines[1]).ToOsculating();

        var e = Assert.Throws<InvalidOperationException>(() =>
            state.ToTle("ISS", 25544, "98067A", new TleFitOptions { MaxIterations = 1 }));
        _output.WriteLine(e.Message);

        Assert.Contains("failed after 1 iterations. Best position error: ", e.Message);
        // Measured 11750.66 m on Linux x64
        var error = double.Parse(e.Message[(e.Message.LastIndexOf(": ", StringComparison.Ordinal) + 2)..^1],
            System.Globalization.CultureInfo.CurrentCulture);
        Assert.True(error >= 1e4, $"best position error {error} m");
        Assert.DoesNotContain("no iteration produced a TLE", e.Message);
        Assert.DoesNotContain("1797693134862315", e.Message);
        Assert.Null(e.InnerException);
    }

    [Fact]
    public void FitFailure_TlesWhoseErrorsAreNotFinite_SaysSo()
    {
        // The case no orbit reached in the tests: iterations ran, none threw, none measured a finite position error
        var e = MeanElementsConverter.FitFailure(false, double.MaxValue, 15, null, -1);
        Assert.Contains("no iteration produced a TLE", e.Message);
        Assert.Contains("none of their position errors was finite", e.Message);
        Assert.Null(e.InnerException);
    }

    [Fact]
    public void FitFailure_AnIterationThrowsAfterATle_KeepsTheBestErrorAndTheCause()
    {
        var cause = new ArgumentException("cause");
        var e = MeanElementsConverter.FitFailure(true, 12345.678, 15, cause, 7);
        Assert.Equal(
            $"TLE conversion using Equinoctial elements failed after 15 iterations. Best position error: {12345.678:F2}m",
            e.Message);
        Assert.Same(cause, e.InnerException);
    }

    [Fact]
    public void ToTle_TheIssState_FitsTheElementsOfItsTleToTheirLastDigit()
    {
        // A fit that converges still returns its TLE: fitted to the SGP4 state of the ISS TLE at its epoch, it gives back
        // the mean elements of that TLE, each within one unit of the last digit of its field (1e-4 deg, 1e-7, 1e-8 rev/day; 1.5 units, the rounding
        // of the decimal difference)
        var tle = new Tle("ISS", IssLines[0], IssLines[1]);
        var state = tle.ToOsculating();

        var fitted = state.ToTle("ISS", 25544, "98067A");
        _output.WriteLine(fitted.Line1 + "\n" + fitted.Line2);

        // The units of the fields of line 2; the eccentricity field, a decimal point assumed, read as an integer of 1e-7
        foreach (var (start, length, unit) in new[] { (8, 8, 1e-4), (17, 8, 1e-4), (26, 7, 1.0), (34, 8, 1e-4), (43, 8, 1e-4), (52, 11, 1e-8) })
        {
            var expected = double.Parse(tle.Line2.Substring(start, length), System.Globalization.CultureInfo.InvariantCulture);
            var actual = double.Parse(fitted.Line2.Substring(start, length), System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(System.Math.Abs(actual - expected) <= 1.5 * unit,
                $"columns {start + 1}-{start + length}: {actual} against {expected}");
        }
    }
}
