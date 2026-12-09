// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

/// <summary>
/// The message of a failed TLE fit in a named culture (#934), in the child process <c>IO.Astrodynamics.Tests.Culture</c>
/// (mode <c>tle-fit</c>), which runs outside the invariant globalization of the repository (<c>Directory.Build.props</c>):
/// this process cannot hold a named culture, and an application that does not set invariant globalization fits in the
/// culture of its thread. The child sets fr-FR on its thread and fits the ISS state in one iteration, which stops at the
/// limit kilometres off; its best position error is written in the invariant culture, where it was written "11750,66m"
/// before #934.
/// </summary>
[Collection(nameof(ColdStartCollection))]
public class TleFitFailureCultureTests
{
    // A child loads the kernels and runs one iteration of the fit: well under 1 s; the limit is for a slow CI machine
    private static readonly TimeSpan ChildTimeout = TimeSpan.FromSeconds(120);
    private readonly ITestOutputHelper _output;

    public TleFitFailureCultureTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    [Fact]
    public void ToTle_UnderFrFr_WritesTheBestPositionErrorInTheInvariantCulture()
    {
        string child = ChildProcess.AssemblyPath("Culture", "IO.Astrodynamics.Tests.Culture.dll");
        Assert.True(File.Exists(child), $"The child process {child} is missing: the build of the test project copies it.");
        var output = Directory.CreateTempSubdirectory("culture934_");
        try
        {
            var result = ChildProcess.Run(child, ChildTimeout,
                Path.Combine(AppContext.BaseDirectory, "Data", "SolarSystem"), "tle-fit", "fr-FR", output.FullName);
            Assert.True(result.HasValue, $"The child did not end within {ChildTimeout.TotalSeconds} s.");
            var (exitCode, standardOutput, error) = result.Value;
            _output.WriteLine(standardOutput);
            Assert.True(exitCode == 0, $"The child exited {exitCode}. Output: {standardOutput} Error: {error}");
            var lines = standardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            // The child runs in fr-FR, whose decimal separator is a comma: the test measures what it should
            Assert.Contains("CULTURE fr-FR", lines[0]);
            Assert.Equal("DECIMAL 1234,50", lines.Single(x => x.StartsWith("DECIMAL ", StringComparison.Ordinal)));

            string message = lines.Single(x => x.StartsWith("TLE-FIT ", StringComparison.Ordinal))["TLE-FIT ".Length..];
            var match = Regex.Match(message,
                @"^TLE conversion using Equinoctial elements failed after 1 iteration, the maximum\. Best position error: (?<error>\d+\.\d{2})m$");
            Assert.True(match.Success, message);
            Assert.True(double.Parse(match.Groups["error"].Value, CultureInfo.InvariantCulture) >= 1e4, message);

            // The same fit in this process, in the invariant culture, of the same TLE (the child's copy of these lines): the
            // same message, character for character (11750.66 m on Linux x64)
            var state = new IO.Astrodynamics.OrbitalParameters.Tle("ISS", TleFitFailureTests.IssLines[0],
                TleFitFailureTests.IssLines[1]).ToOsculating();
            var here = Assert.Throws<InvalidOperationException>(() =>
                state.ToTle("ISS", 25544, "98067A", new IO.Astrodynamics.OrbitalParameters.TleFitOptions { MaxIterations = 1 }));
            Assert.Equal(here.Message, message);
        }
        finally
        {
            output.Delete(true);
        }
    }
}
