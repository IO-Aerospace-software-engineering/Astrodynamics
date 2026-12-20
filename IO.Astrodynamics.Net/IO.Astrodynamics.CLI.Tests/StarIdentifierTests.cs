using System.Globalization;
using IO.Astrodynamics.CLI.Cli;
using IO.Astrodynamics.TimeSystem;
using Xunit.Abstractions;

namespace IO.Astrodynamics.CLI.Tests;

/// <summary>
/// #937: an identifier of 1000000000 and above is a star of the library (1000000000 plus its catalog number, internal
/// <see cref="Body.CelestialItem.FirstStarNaifId"/>), which <c>new CelestialBody(id)</c> and
/// <see cref="Body.CelestialItem.Create"/> refuse since #931 with an <see cref="ArgumentException"/> naming <c>naifId</c>
/// whose message names a library call, <c>new Star(...)</c>, which the tool printed (exit code 2). Every argument the tool
/// builds a celestial body or a celestial item from refuses it with an input error of its own, as #842 does for a
/// barycentre, a Lagrange point and an object of the kernels: the argument and what was given named, the identifier said
/// to be a star's, which the command does not take, no library call named, exit code 2 unchanged.
/// </summary>
public class StarIdentifierTests
{
    private readonly ITestOutputHelper _output;

    private static readonly Time Begin = new(2023, 01, 01, 1, 0, 0, TimeScale.TDB);

    private const string BodyRemedy = "give a body with a frame (a planet, a moon, the Sun).";

    private const string ObjectRemedy = "give a body, a barycentre, a Lagrange point, a site or a spacecraft of the loaded kernels.";

    // The object of sub-point takes no site (#681)
    private const string ProjectedObjectRemedy = "give a body, a barycentre, a Lagrange point or a spacecraft of the loaded kernels.";

    public StarIdentifierTests(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>
    /// Every argument that builds a celestial body (the body of <c>celestial-body-info</c>, <c>orientation</c> and
    /// <c>sub-point</c>, <c>--body</c> and <c>--center</c> of <c>propagate</c>, <c>--center</c> of
    /// <c>orbital-parameters-converter</c>) or a celestial item (the objects of <c>ephemeris</c> and
    /// <c>angular-separation</c>, the object of <c>sub-point</c>) refuses the identifier of a star, at the first one and
    /// at <c>int.MaxValue</c>, with the input error of the tool, exit code 2 as before, the library's message no longer
    /// printed; nothing is written.
    /// </summary>
    [Theory]
    [InlineData(1000000000)]
    [InlineData(1000000001)]
    [InlineData(int.MaxValue)]
    public void EveryArgumentThatBuildsABodyOrAnItem_RefusesAStarIdentifier(int id)
    {
        using (Configuration.Lock())
        {
            var given = id.ToString(CultureInfo.InvariantCulture);

            // The library's refusal, which the tool printed before: ArgumentException naming naifId, exit code 2
            var fromLibrary = Assert.Throws<ArgumentException>(() => new Body.CelestialBody(id));
            Assert.Equal(2, CliRun.ExitCodeOf(fromLibrary));
            Assert.Contains("new Star(...)", fromLibrary.Message);
            Assert.Equal("naifId", Assert.Throws<ArgumentException>(() => Body.CelestialItem.Create(id)).ParamName);

            AssertRefusedEverywhere(given, given);
        }
    }

    /// <summary>
    /// A name a loaded kernel gives to the identifier of a star (<c>NAIF_BODY_NAME</c>, <c>NAIF_BODY_CODE</c>, a code no
    /// kernel of <c>Data</c> names) is read as that identifier (<c>bodn2c_c</c>) and refused the same way, the message
    /// naming the name and the identifier as #842 names a barycentre given by its name.
    /// </summary>
    [Fact]
    public void AStarIdentifierGivenByName_IsRefusedUnderItsNameAndIdentifier()
    {
        using (Configuration.Lock())
        {
            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var directory = Directory.CreateTempSubdirectory("cli937tk-");
            var nameKernel = new FileInfo(Path.Combine(directory.FullName, "star937.tk"));
            File.WriteAllText(nameKernel.FullName, "KPL/FK\n\\begindata\nNAIF_BODY_NAME += 'STAR937'\nNAIF_BODY_CODE += 1000000937\n\\begintext\n");
            SpiceApi.Instance.LoadKernels(nameKernel);
            try
            {
                Assert.True(SpiceApi.Instance.TryGetNaifId("STAR937", out var id));
                Assert.Equal(1000000937, id);
                AssertRefusedEverywhere("STAR937", "'STAR937' (1000000937)");
                // Trimmed, any case, as every object argument
                Assert.StartsWith("Error: body: 'star937' (1000000937) is the identifier of a star", CliRun.Fails(2, "celestial-body-info", " star937 ", "-K", "Data"));
            }
            finally
            {
                SpiceApi.Instance.UnloadKernels(nameKernel);
                directory.Delete(true);
            }
        }
    }

    /// <summary>
    /// The last identifier below the stars, 999999999, an asteroid's that SPICE does not name, keeps the library's error,
    /// "has no name in SPICE", exit code 2, on every argument that builds a body (the body of <c>celestial-body-info</c>,
    /// <c>--center</c>, under <c>--center</c> since #943, <c>--body</c>) and on the objects of <c>ephemeris</c> and
    /// <c>sub-point</c>.
    /// </summary>
    [Fact]
    public void TheLastIdentifierBelowTheStars_KeepsTheLibrarysError()
    {
        using (Configuration.Lock())
        {
            CliRun.Ok("celestial-body-info", "399", "-K", "Data");
            var fromBody = Assert.Throws<ArgumentException>(() => new Body.CelestialBody(999999999));
            Assert.Contains("has no name in SPICE", fromBody.Message);
            Assert.Equal(CliRun.ErrorLine(fromBody), CliRun.Fails(2, "celestial-body-info", "999999999", "-K", "Data"));
            // The centre of an orbit, its ArgumentException reported under --center (#943: under --orbit before 11.4.0)
            var underCenter = $"Error: --center: {CliContext.OneLine(fromBody.Message)}{Environment.NewLine}";
            Assert.Equal(underCenter, CliRun.Fails(2, "orbital-parameters-converter", "-K", "Data", "--from", "state",
                "--orbit", "6800000.0 0.0 0.0 0.0 7656.2 0.0", "--center", "999999999", "--epoch", "0.0", "--frame", "ICRF", "--as", "keplerian"));
            var output = Path.Combine(Path.GetTempPath(), $"cli937-{Guid.NewGuid():N}");
            Assert.Equal(underCenter, CliRun.Fails(2, "propagate", "P937", "-K", "Data", "--output", output, "--naif-id", PropagateTests.NaifId, "--from", "state",
                "--orbit", "6800000.0 0.0 0.0 0.0 7656.2 0.0", "--center", "999999999", "--epoch", "0.0", "--frame", "ICRF", "--begin", "0.0", "--end", "60.0"));
            Assert.Equal(CliRun.ErrorLine(fromBody), CliRun.Fails(2, PropagateTests.Propagate("P937", output, "state", "6800000.0 0.0 0.0 0.0 7656.2 0.0",
                "ICRF", "0.0", "60.0", "--body", "999999999")));
            Assert.False(Directory.Exists(output));

            var fromItem = Assert.Throws<ArgumentException>(() => Body.CelestialItem.Create(999999999));
            Assert.Equal(CliRun.ErrorLine(fromItem), CliRun.Fails(2, "ephemeris", "999999999", "399", "-K", "Data", "--begin", Begin.ToString(),
                "--end", Begin.AddSeconds(60.0).ToString(), "--step", "1min"));
            Assert.Equal(CliRun.ErrorLine(fromItem), CliRun.Fails(2, "sub-point", "999999999", "399", "-K", "Data", "--epoch", Begin.ToString()));
        }
    }

    /// <summary>
    /// The window searches build no body or item from their objects: they pass a star's identifier to the raw searches of
    /// <see cref="SpiceApi"/> as any identifier, so a distance search reaches SPICE, which has no ephemeris of it, and
    /// fails with SPICE's error, exit code 1, not with the refusal of the tool (#937); an ellipsoid of the occultation search
    /// and the target of the illumination search, whose information the search reads, are refused by the tool (#942).
    /// </summary>
    [Fact]
    public void TheWindowSearches_PassAStarIdentifierToSpice()
    {
        using (Configuration.Lock())
        {
            var error = CliRun.Fails(1, "find-windows-from-distance-constraint", "399", "1000000000", "--relation", ">", "--value", "1", "-K", "Data",
                "--begin", Begin.ToString(), "--end", Begin.AddSeconds(3600.0).ToString(), "--step", "1min");
            Assert.Contains("Insufficient ephemeris data", error);
            Assert.DoesNotContain("is the identifier of a star", error);
        }
    }

    // The refusal of every argument, by what was given (an identifier or a name) and what the message names
    private void AssertRefusedEverywhere(string given, string named)
    {
        var begin = Begin.ToString();
        var end = Begin.AddSeconds(60.0).ToString();
        var output = Path.Combine(Path.GetTempPath(), $"cli937-{Guid.NewGuid():N}");
        (string Argument, string Remedy, string[] Args)[] cases =
        [
            ("body", BodyRemedy, ["celestial-body-info", given, "-K", "Data"]),
            ("object", BodyRemedy, ["orientation", given, "-K", "Data", "--begin", begin, "--end", end, "--step", "1min"]),
            ("body", BodyRemedy, ["sub-point", "301", given, "-K", "Data", "--epoch", begin]),
            ("object", ProjectedObjectRemedy, ["sub-point", given, "399", "-K", "Data", "--epoch", begin]),
            ("target", ObjectRemedy, ["ephemeris", given, "399", "-K", "Data", "--begin", begin, "--end", end, "--step", "1min"]),
            ("observer", ObjectRemedy, ["ephemeris", "301", given, "-K", "Data", "--begin", begin, "--end", end, "--step", "1min", "--as", "keplerian"]),
            ("observer", ObjectRemedy, ["angular-separation", given, "399", "301", "-K", "Data", "--epoch", begin]),
            ("first", ObjectRemedy, ["angular-separation", "399", given, "301", "-K", "Data", "--epoch", begin]),
            ("second", ObjectRemedy, ["angular-separation", "399", "301", given, "-K", "Data", "--epoch", begin]),
            ("--body", BodyRemedy, PropagateTests.Propagate("P937", output, "state", "6800000.0 0.0 0.0 0.0 7656.2 0.0", "ICRF", "0.0", "60.0", "--body", given)),
            ("--center", BodyRemedy, ["orbital-parameters-converter", "-K", "Data", "--from", "state", "--orbit", "6800000.0 0.0 0.0 0.0 7656.2 0.0",
                "--center", given, "--epoch", "0.0", "--frame", "ICRF", "--as", "keplerian"]),
            ("--center", BodyRemedy, ["propagate", "P937", "-K", "Data", "--output", output, "--naif-id", PropagateTests.NaifId, "--from", "state", "--orbit", "6800000.0 0.0 0.0 0.0 7656.2 0.0",
                "--center", given, "--epoch", "0.0", "--frame", "ICRF", "--begin", "0.0", "--end", "60.0"])
        ];

        foreach (var (argument, remedy, args) in cases)
        {
            var error = CliRun.Fails(2, args);
            _output.WriteLine($"{args[0]}: {error.TrimEnd()}");
            Assert.Equal(
                $"Error: {argument}: {named} is the identifier of a star (1000000000 and above: 1000000000 plus its catalog number), which the command does not take; {remedy}{Environment.NewLine}",
                error);
            Assert.DoesNotContain("new Star", error);
            Assert.DoesNotContain("CelestialItem", error);
            Assert.DoesNotContain("naifId", error);
        }

        Assert.False(Directory.Exists(output));
    }
}
