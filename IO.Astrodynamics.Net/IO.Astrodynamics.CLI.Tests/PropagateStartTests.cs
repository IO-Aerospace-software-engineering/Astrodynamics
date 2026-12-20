using System.Globalization;
using System.Text.RegularExpressions;

namespace IO.Astrodynamics.CLI.Tests;

/// <summary>
/// The initial orbit of <c>propagate</c> against the surface of its centre (#1032, decided by S. Guillet, 2026-12-20): an
/// initial position below the polar radius of the centre is refused under <c>--orbit</c> with exit code 2, before the
/// integrator runs; a start above it whose periapsis is below it, a reentry, runs, exit code 0, with a warning on the
/// standard error and the standard output unchanged.
/// </summary>
public class PropagateStartTests
{
    // The polar radius of the Earth in the kernels of the tests (BODY399_RADII of the PCK, 6356.7519 km), the smallest of its radii
    private const string EarthPolarRadius = "6356751.9";

    private const string BareUnits = "; a bare number is in metres and radians, write 7000km and 51.6deg for km and degrees.";

    private static string Inside(string distance) =>
        $"Error: --orbit: the initial position is {distance} m from the centre of EARTH, below its polar radius of {EarthPolarRadius} m{BareUnits}{Environment.NewLine}";

    /// <summary>
    /// The three runs of the issue: a semi-major axis of 7000 without a unit, meant as km, is 7000 m. With RK7(8) the run
    /// ended with the integrator's "100 consecutive rejections" (exit code 1), with Velocity-Verlet it wrote states of
    /// 1e34 m (exit code 0), and 6000 km, inside the Earth, ran without a word (exit code 0). Each is now refused before
    /// the integrator runs, nothing written.
    /// </summary>
    [Theory]
    [InlineData("7000 0 1.7 0 0 0", "7000", "rk78")]
    [InlineData("7000 0 1.7 0 0 0", "7000", "vv")]
    [InlineData("6000km 0 1.7 0 0 0", "6000000", "rk78")]
    public async Task KeplerianStartInsideTheEarth_IsRefused(string values, string distance, string integrator)
    {
        var root = Directory.CreateTempSubdirectory("propagate-1032-");
        try
        {
            var output = Path.Combine(root.FullName, "out");
            using (await Configuration.LockAsync())
            {
                var error = CliRun.Fails(2, PropagateTests.Propagate("K1032", output, "keplerian", values, "ICRF", "0.0", "7200.0", "--integrator", integrator));
                Assert.Equal(Inside(distance), error);
            }

            Assert.False(Directory.Exists(output));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>A state vector inside the Earth, in km and km/s, is refused as the elements are.</summary>
    [Fact]
    public async Task StateStartInsideTheEarth_IsRefused()
    {
        var root = Directory.CreateTempSubdirectory("propagate-1032-");
        try
        {
            var output = Path.Combine(root.FullName, "out");
            using (await Configuration.LockAsync())
            {
                var error = CliRun.Fails(2, PropagateTests.Propagate("S1032", output, "state", "3000km 4000km 0 0 7.5km/s 0", "ICRF", "0.0", "600.0"));
                Assert.Equal(Inside("5000000"), error);
            }

            Assert.False(Directory.Exists(output));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// An ellipse that starts at its apoapsis, 10400 km, with its periapsis at 5600 km: a reentry, which runs and writes
    /// its kernels, exit code 0, the standard output that of any run, and one warning line on the standard error.
    /// </summary>
    [Fact]
    public async Task EllipseWithItsPeriapsisInsideTheEarth_RunsWithAWarning()
    {
        var root = Directory.CreateTempSubdirectory("propagate-1032-");
        try
        {
            var output = Path.Combine(root.FullName, "out");
            using (await Configuration.LockAsync())
            {
                var result = CliRun.Run(PropagateTests.Propagate("E1032", output, "keplerian", "8000km 0.3 51.6deg 0 0 180deg", "ICRF", "0.0", "600.0"));
                Assert.True(result.ExitCode == 0, $"exit {result.ExitCode}: {result.Error}");
                Assert.StartsWith(PropagateTests.Written(output), result.Out);
                Assert.Equal(
                    $"Warning: --orbit: the periapsis of the initial orbit is 5600000 m from the centre of EARTH, below its polar radius of {EarthPolarRadius} m; the trajectory can reach the surface, and the propagation runs through it.{Environment.NewLine}",
                    result.Error);
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// A hyperbola that starts at 6800 km moving inwards (-6 km/s radially, 10 km/s across), its periapsis below the
    /// surface: a reentry, which runs with the warning. The periapsis written is the closed form h²/(μ (1 + e)) of the
    /// state with the GM of the kernels, 5170.9 km.
    /// </summary>
    [Fact]
    public async Task HyperbolaWithItsPeriapsisInsideTheEarth_RunsWithAWarning()
    {
        var root = Directory.CreateTempSubdirectory("propagate-1032-");
        try
        {
            var output = Path.Combine(root.FullName, "out");
            using (await Configuration.LockAsync())
            {
                var result = CliRun.Run(PropagateTests.Propagate("H1032", output, "state", "6800km 0 0 -6km/s 10km/s 0", "ICRF", "0.0", "600.0"));
                Assert.True(result.ExitCode == 0, $"exit {result.ExitCode}: {result.Error}");
                Assert.StartsWith(PropagateTests.Written(output), result.Out);

                var match = Regex.Match(result.Error,
                    $"^Warning: --orbit: the periapsis of the initial orbit is ([0-9.]+) m from the centre of EARTH, below its polar radius of {Regex.Escape(EarthPolarRadius)} m; the trajectory can reach the surface, and the propagation runs through it\\.{Regex.Escape(Environment.NewLine)}$");
                Assert.True(match.Success, result.Error);

                // The closed form: h = r v_t, the energy v²/2 - μ/r, e = √(1 + 2 E h² / μ²), q = h² / (μ (1 + e))
                var mu = new Body.CelestialBody(399).GM;
                const double r = 6800000.0, vr = -6000.0, vt = 10000.0;
                var h = r * vt;
                var energy = (vr * vr + vt * vt) / 2.0 - mu / r;
                var e = System.Math.Sqrt(1.0 + 2.0 * energy * h * h / (mu * mu));
                Assert.True(e > 1.0);
                var q = h * h / (mu * (1.0 + e));
                Assert.Equal(q, double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), 3);
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    // Half the period of the ellipse of 8000 km about the Earth, π √(a³/μ), with BODY399_GM of gm_de431.tpc, the kernel
    // of the tests: the time from its apoapsis to its periapsis, and back
    private static string HalfPeriodOfTheEllipse()
    {
        const double mu = 3.9860043543609598E+14, a = 8.0e6;
        return (System.Math.PI * System.Math.Sqrt(a * a * a / mu)).ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The position checked is the one the propagation starts from at <c>--begin</c>, not that of the orbit at
    /// <c>--epoch</c>: the ellipse given at its apoapsis, 10400 km, at the epoch, with the window starting half a period
    /// later, starts at its periapsis, 5600 km from the centre, inside the Earth, and is refused (before, it ran with the
    /// warning only). The distance is the closed form a (1 - e) to the rounding of the start to its tick.
    /// </summary>
    [Fact]
    public async Task StartInsideTheEarthAtTheBeginOfTheWindow_IsRefused()
    {
        var root = Directory.CreateTempSubdirectory("propagate-1032-");
        try
        {
            var output = Path.Combine(root.FullName, "out");
            var begin = HalfPeriodOfTheEllipse();
            using (await Configuration.LockAsync())
            {
                var error = CliRun.Fails(2, PropagateTests.Propagate("B1032", output, "keplerian", "8000km 0.3 51.6deg 0 0 180deg", "ICRF", begin, "7200.0",
                    "--integrator", "vv"));
                var match = Regex.Match(error,
                    $"^Error: --orbit: the initial position is ([0-9.]+) m from the centre of EARTH, below its polar radius of {Regex.Escape(EarthPolarRadius)} m{Regex.Escape(BareUnits)}{Regex.Escape(Environment.NewLine)}$");
                Assert.True(match.Success, error);
                Assert.Equal(5600000.0, double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), 3);
            }

            Assert.False(Directory.Exists(output));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// The converse: the ellipse given at its periapsis, 5600 km, inside the Earth, at the epoch, with the window starting
    /// half a period later at its apoapsis, 10400 km, is a reentry that starts above the surface: it runs, exit code 0,
    /// with the warning of its periapsis (before, refused with exit code 2).
    /// </summary>
    [Fact]
    public async Task StartAboveTheEarthAtTheBeginOfTheWindow_RunsWithAWarning()
    {
        var root = Directory.CreateTempSubdirectory("propagate-1032-");
        try
        {
            var output = Path.Combine(root.FullName, "out");
            var begin = HalfPeriodOfTheEllipse();
            var end = (double.Parse(begin, CultureInfo.InvariantCulture) + 600.0).ToString("R", CultureInfo.InvariantCulture);
            using (await Configuration.LockAsync())
            {
                var result = CliRun.Run(PropagateTests.Propagate("A1032", output, "keplerian", "8000km 0.3 51.6deg 0 0 0", "ICRF", begin, end));
                Assert.True(result.ExitCode == 0, $"exit {result.ExitCode}: {result.Error}");
                Assert.StartsWith(PropagateTests.Written(output), result.Out);
                Assert.Equal(
                    $"Warning: --orbit: the periapsis of the initial orbit is 5600000 m from the centre of EARTH, below its polar radius of {EarthPolarRadius} m; the trajectory can reach the surface, and the propagation runs through it.{Environment.NewLine}",
                    result.Error);
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// A warning does not change the exit code of the run: a fall from rest 7000 km from the centre, its periapsis 0 m, is
    /// a start above the surface, which runs with the warning, and RK7(8) then fails near the centre, where the gravity of
    /// a point mass diverges, with exit code 1, the warning before the error on the standard error.
    /// </summary>
    [Fact]
    public async Task ReentryThatTheIntegratorCannotFollow_WarnsThenFails()
    {
        var root = Directory.CreateTempSubdirectory("propagate-1032-");
        try
        {
            var output = Path.Combine(root.FullName, "out");
            using (await Configuration.LockAsync())
            {
                var result = CliRun.Run(PropagateTests.Propagate("F1032", output, "state", "7000km 0 0 0 0 0", "ICRF", "0.0", "3600.0"));
                Assert.Equal(1, result.ExitCode);
                Assert.Equal(string.Empty, result.Out);
                var lines = result.Error.Split(Environment.NewLine);
                Assert.Equal(3, lines.Length);
                Assert.Equal(
                    $"Warning: --orbit: the periapsis of the initial orbit is 0 m from the centre of EARTH, below its polar radius of {EarthPolarRadius} m; the trajectory can reach the surface, and the propagation runs through it.",
                    lines[0]);
                Assert.StartsWith("Error: RK78 adaptive step failed: 100 consecutive rejections at t=", lines[1]);
                Assert.Equal(string.Empty, lines[2]);
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>A low Earth orbit given with its units runs with nothing on the standard error.</summary>
    [Fact]
    public async Task LowEarthOrbit_RunsWithoutWarning()
    {
        var root = Directory.CreateTempSubdirectory("propagate-1032-");
        try
        {
            var output = Path.Combine(root.FullName, "out");
            using (await Configuration.LockAsync())
            {
                Assert.StartsWith(PropagateTests.Written(output),
                    CliRun.Ok(PropagateTests.Propagate("L1032", output, "keplerian", "6800km 0.001 51.6deg 0 0 0", "ICRF", "0.0", "600.0")));
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// The converter, which shares <c>--orbit</c>, refuses nothing new: the orbit of 7000 m, the first run of the issue,
    /// is converted, exit code 0.
    /// </summary>
    [Fact]
    public void ConverterOfAnOrbitInsideTheEarth_IsUnchanged()
    {
        using (Configuration.Lock())
        {
            var res = CliRun.Ok("orbital-parameters-converter", "-K", "Data", "--from", "keplerian", "--orbit", "7000 0 1.7 0 0 0", "--center", "399",
                "--epoch", "0.0", "--frame", "ICRF", "--as", "state");
            Assert.NotEqual(string.Empty, res);
        }
    }
}
