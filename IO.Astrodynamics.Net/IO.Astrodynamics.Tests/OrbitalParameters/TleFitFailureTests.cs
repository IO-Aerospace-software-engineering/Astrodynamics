// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.Text.RegularExpressions;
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
/// position error, the number of iterations that ran and why they stopped (#934: the limit, no improvement, or an
/// iteration's exception; before, <see cref="TleFitOptions.MaxIterations"/> whatever number ran), the error in the
/// invariant culture (<see cref="TleFitFailureCultureTests"/> under fr-FR); a fit that converges returns a TLE of the
/// elements it fits.
/// </summary>
public class TleFitFailureTests
{
    private static readonly TimeSystem.Time Epoch = new(2021, 1, 20, 12, 50, 14, TimeSystem.TimeScale.UTC);

    // Copied by the child process IO.Astrodynamics.Tests.Culture (Program.TleFitIssLines), which TleFitFailureCultureTests
    // compares with this process
    internal static readonly string[] IssLines =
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

    // The message of a fit that produced TLEs without converging (#934): the iterations that ran, out of the maximum unless
    // every one ran, why they stopped, then the best position error with two decimals in the invariant culture, and the
    // message of the iteration that threw, if one did
    private static readonly Regex MeasuredFailure = new(
        @"^TLE conversion using Equinoctial elements failed after (?<ran>\d+)(?: of (?<max>\d+))? iterations?(?<why>[^.]*)\. " +
        @"Best position error: (?<error>\d+\.\d{2})m(?<cause>\. .*)?$", RegexOptions.Singleline);

    private static (int Ran, int? Max, string Why, double Error, string Cause) ReadMeasuredFailure(string message)
    {
        var match = MeasuredFailure.Match(message);
        Assert.True(match.Success, message);
        return (int.Parse(match.Groups["ran"].Value, CultureInfo.InvariantCulture),
            match.Groups["max"].Success ? int.Parse(match.Groups["max"].Value, CultureInfo.InvariantCulture) : null,
            match.Groups["why"].Value,
            double.Parse(match.Groups["error"].Value, CultureInfo.InvariantCulture),
            match.Groups["cause"].Success ? match.Groups["cause"].Value[2..] : null);
    }

    [Fact]
    public void ToTle_ProducesTlesWithoutConverging_ReportsTheLimitAndTheBestPositionError()
    {
        // One iteration writes the osculating elements of the ISS as mean elements, whose SGP4 state lies kilometres off
        // the state (the short-period terms), above the 10 km the fit accepts (asserted below), and stops: no TLE within
        // the tolerance
        var state = new Tle("ISS", IssLines[0], IssLines[1]).ToOsculating();

        var e = Assert.Throws<InvalidOperationException>(() =>
            state.ToTle("ISS", 25544, "98067A", new TleFitOptions { MaxIterations = 1 }));
        _output.WriteLine(e.Message);

        var (ran, max, why, error, cause) = ReadMeasuredFailure(e.Message);
        Assert.Equal(1, ran);
        Assert.StartsWith("TLE conversion using Equinoctial elements failed after 1 iteration, the maximum.", e.Message);
        Assert.Null(max);
        Assert.Equal(", the maximum", why);
        // Measured 11750.66 m on Linux x64
        Assert.True(error >= 1e4, $"best position error {error} m");
        Assert.Null(cause);
        Assert.DoesNotContain("no iteration produced a TLE", e.Message);
        Assert.DoesNotContain("1797693134862315", e.Message);
        Assert.Null(e.InnerException);
    }

    [Fact]
    public void ToTle_AnIterationThrowsAfterATle_ReportsTheIterationsThatRanAndTheCause()
    {
        // A deep-space orbit (SDP4) of a = 200 000 km, e = 0.95, i = 175°, ω = 1 rad: the first trial, its osculating
        // elements written as mean elements, lies thousands of kilometres off the state, and the first correction gives
        // elements SGP4 refuses ("TLE elements suborbital"), so the second iteration throws (measured on Linux x64: 2 of 15,
        // best error 8447512.18 m; every orbit of a = 200 or 250 Mm, e = 0.93 to 0.96, i = 175° or 178° at this ω throws at
        // iteration 2, a correction of thousands of kilometres, not the rounding of a singularity). Before #934 the
        // message said "after 15 iterations"
        var orbit = new KeplerianElements(200_000_000.0, 0.95, 175.0 * IO.Astrodynamics.Constants.Deg2Rad, 0.1, 1.0, 0.3,
            EarthAtEpoch, Epoch, Frames.Frame.TEME);

        var e = Assert.Throws<InvalidOperationException>(() => orbit.ToTle("RETRO175", 12345, "20001A"));
        _output.WriteLine(e.Message);

        var (ran, max, why, error, cause) = ReadMeasuredFailure(e.Message);
        Assert.Equal(15, max);
        // A TLE was measured before the iteration that threw, which ended the fit before the limit
        Assert.InRange(ran, 2, 14);
        Assert.Equal($": iteration {ran} threw", why);
        Assert.True(error >= 1e4, $"best position error {error} m");
        Assert.DoesNotContain("no iteration produced a TLE", e.Message);
        Assert.NotNull(e.InnerException);
        Assert.Equal(e.InnerException.Message, cause);
    }

    [Fact]
    public void ToTle_NoImprovement_ReportsTheIterationsThatRan()
    {
        // A deep-space orbit (SDP4) of a = 100 000 km, e = 0.8, equatorial: the fit stalls tens of kilometres off, and with
        // a limit of 200 the early exit ends it once 50 iterations, after the 50th, have not improved its best error
        // (measured on Linux x64: 57 of 200, best error 16350.34 m; 52 of 54 equatorial orbits of a = 90 to 110 Mm, e = 0.75 to
        // 0.9 and three arguments of perigee take the early exit, after 56 to 69 iterations, the other two converge: a regime
        // of the fit, not the noise of one orbit). Before #934 the message said "after 200 iterations"
        var orbit = new KeplerianElements(100_000_000.0, 0.8, 0.0, 0.1, 0.2, 0.3, EarthAtEpoch, Epoch, Frames.Frame.TEME);

        var e = Assert.Throws<InvalidOperationException>(() =>
            orbit.ToTle("DEEP", 12345, "20001A", new TleFitOptions { MaxIterations = 200 }));
        _output.WriteLine(e.Message);

        var (ran, max, why, error, cause) = ReadMeasuredFailure(e.Message);
        Assert.Equal(200, max);
        // The early exit needs iteration 51 (index 50) and 50 iterations without improvement, and ends before the limit
        Assert.InRange(ran, 51, 199);
        Assert.Equal(": the position error did not improve in the last 50", why);
        Assert.True(error >= 1e4, $"best position error {error} m");
        Assert.Null(cause);
        Assert.Null(e.InnerException);
    }

    [Fact]
    public void FitFailure_TlesWhoseErrorsAreNotFinite_SaysSo()
    {
        // The case no orbit reached in the tests: iterations ran, none threw, none measured a finite position error
        var e = MeanElementsConverter.FitFailure(false, double.MaxValue, 15, 15, MeanElementsConverter.FitStop.IterationLimit, null);
        Assert.Contains("no iteration produced a TLE", e.Message);
        Assert.Contains("none of their position errors was finite", e.Message);
        Assert.Null(e.InnerException);
    }

    [Fact]
    public void FitFailure_EachStop_GivesTheIterationsThatRanAndWhy()
    {
        var limit = MeanElementsConverter.FitFailure(true, 12345.678, 15, 15, MeanElementsConverter.FitStop.IterationLimit, null);
        Assert.Equal("TLE conversion using Equinoctial elements failed after 15 iterations, the maximum. Best position error: 12345.68m",
            limit.Message);
        Assert.Null(limit.InnerException);

        var noImprovement = MeanElementsConverter.FitFailure(true, 12345.678, 200, 73, MeanElementsConverter.FitStop.NoImprovement, null);
        Assert.Equal("TLE conversion using Equinoctial elements failed after 73 of 200 iterations: the position error did not " +
                     "improve in the last 50. Best position error: 12345.68m", noImprovement.Message);
        Assert.Null(noImprovement.InnerException);

        var cause = new ArgumentException("cause");
        var thrown = MeanElementsConverter.FitFailure(true, 12345.678, 15, 7, MeanElementsConverter.FitStop.IterationFailed, cause);
        Assert.Equal("TLE conversion using Equinoctial elements failed after 7 of 15 iterations: iteration 7 threw. " +
                     "Best position error: 12345.68m. cause", thrown.Message);
        Assert.Same(cause, thrown.InnerException);

        // A best error of more than three digits, without group separators
        var large = MeanElementsConverter.FitFailure(true, 1.5e9, 15, 15, MeanElementsConverter.FitStop.IterationLimit, null);
        Assert.EndsWith("Best position error: 1500000000.00m", large.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToTle_TheIssState_FitsTheElementsOfItsTleToTheirLastDigit(bool kernelGm)
    {
        // A fit that converges still returns its TLE: fitted to the SGP4 state of the ISS TLE at its epoch, it gives back
        // the mean elements of that TLE, each within one unit of the last digit of its field (1e-4 deg, 1e-7, 1e-8 rev/day; 1.5 units, the rounding
        // of the decimal difference). The argument of periapsis and the mean anomaly only by their sum: at e = 4.93e-5 one unit
        // moved from one to the other moves the state by 2 e a 1.7e-6 rad = 1.2 mm, and the fit stops at the best of its trials,
        // whose fields hold 1e-4 deg: 3 units at most, 2.9 mm, over 39 values of the GM within 2e-8 of each other (2027-01-01).
        // Whatever the GM of the centre given: the fit compares the two states with that one (before 14.0.0 with two, 0.11 m and
        // 100 units between the GM of the kernels and that of a geocentric orbit)
        var tle = new Tle("ISS", IssLines[0], IssLines[1]);
        var osculating = tle.ToOsculating().ToStateVector();
        var state = new StateVector(osculating.Position, osculating.Velocity,
            kernelGm ? new CelestialBody(399, gravitationalParameter: TestHelpers.EarthKernelGm) : osculating.Observer, osculating.Epoch, osculating.Frame);

        var fitted = state.ToTle("ISS", 25544, "98067A");
        double error = (fitted.ToStateVector().Position - state.Position).Magnitude();
        _output.WriteLine(fitted.Line1 + "\n" + fitted.Line2 + $"\n{error:E3} m");
        Assert.True(error <= 5.0e-3, $"{error:E3} m");

        // The units of the fields of line 2; the eccentricity field, a decimal point assumed, read as an integer of 1e-7
        static double Field(Tle set, int start, int length) => double.Parse(set.Line2.Substring(start, length), System.Globalization.CultureInfo.InvariantCulture);
        foreach (var (start, length, unit) in new[] { (8, 8, 1e-4), (17, 8, 1e-4), (26, 7, 1.0), (52, 11, 1e-8) })
        {
            double expected = Field(tle, start, length), actual = Field(fitted, start, length);
            Assert.True(System.Math.Abs(actual - expected) <= 1.5 * unit,
                $"columns {start + 1}-{start + length}: {actual} against {expected}");
        }

        double periapsis = Field(fitted, 34, 8) - Field(tle, 34, 8), anomaly = Field(fitted, 43, 8) - Field(tle, 43, 8);
        Assert.True(System.Math.Abs(periapsis + anomaly) <= 1.5e-4, $"ω + M: {periapsis + anomaly}");
        Assert.True(System.Math.Abs(periapsis) <= 3.5e-4, $"ω: {periapsis}");
    }
}
