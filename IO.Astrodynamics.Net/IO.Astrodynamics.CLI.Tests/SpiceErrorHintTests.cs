using IO.Astrodynamics.CLI.Cli;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.CLI.Tests;

/// <summary>
/// #1044 (decided by S. Guillet, 2026-12-20): a command that ends on a state the loaded kernels do not cover,
/// <c>SPICE(SPKINSUFFDATA)</c>, writes SPICE's message first and unchanged, exit code 1, then says that the epoch of that
/// message is TDB, then, for a planet of the command whose state SPICE lacks (the kernels of the tests hold
/// <c>de440s.bsp</c>, the barycentres of the planetary systems and not Mars, 499, nor Jupiter, 599), the barycentre of its
/// system when SPICE reads it in its place. Before, SPICE's message alone.
/// </summary>
public class SpiceErrorHintTests
{
    private const string Begin = "2024-01-01T00:00:00Z";
    private const string End = "2024-01-01T01:00:00Z";

    // SPICE's message of a state of the target relative to the observer at 2024-01-01T00:00:00Z, its epoch in TDB
    private static string Spice(string target, string observer, string what = "state", string year = "2024") =>
        $"Error: Insufficient ephemeris data has been loaded to compute the {what} of {target} relative to {observer} at the ephemeris epoch {year} JAN 01 00:01:09.183.";

    private const string Epoch = " The epoch of SPICE's message is TDB (ephemeris time).";

    private const string MarsHint =
        " The loaded kernels cover MARS BARYCENTER (4): give 4 for the barycentre of the system, or load a satellite SPK of MARS for 499.";

    private const string JupiterHint =
        " The loaded kernels cover JUPITER BARYCENTER (5): give 5 for the barycentre of the system, or load a satellite SPK of JUPITER for 599.";

    private static string Line(string text) => text + Environment.NewLine;

    private static string[] Ephemeris(string target, string observer, string begin = Begin, string end = End, params string[] options) =>
        ["ephemeris", target, observer, "-K", "Data", "--begin", begin, "--end", end, "--step", "1h", .. options];

    private static string[] Search(string command, string observer, string target, params string[] options) =>
        [command, observer, target, "-K", "Data", "--begin", Begin, "--end", "2024-01-02T00:00:00Z", "--step", "1h", .. options];

    /// <summary>
    /// The issue's reproduction: MARS from EARTH. SPICE's message is that of the library's <see cref="SpiceException"/>,
    /// unchanged and first, its short message <c>SPICE(SPKINSUFFDATA)</c>; the barycentre it names is read by the same
    /// command.
    /// </summary>
    [Fact]
    public void Ephemeris_OfAPlanetTheKernelsLack_NamesItsBarycentre()
    {
        using (Configuration.Lock())
        {
            var error = CliRun.Fails(1, Ephemeris("MARS", "EARTH"));
            Assert.Equal(Line(Spice("499 (MARS)", "399 (EARTH)") + Epoch + MarsHint), error);

            SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
            var library = Assert.Throws<SpiceException>(() =>
                SpiceApi.Instance.ReadEphemeris(Time.Parse(Begin), 399, 499, Frames.Frame.ICRF, Aberration.None));
            Assert.Equal(CliSpiceErrors.InsufficientData, library.ShortMessage);
            Assert.StartsWith(CliRun.ErrorLine(library).TrimEnd() + " ", error);

            Assert.NotEmpty(CliRun.Ok(Ephemeris("MARS BARYCENTER", "EARTH")));
            Assert.NotEmpty(CliRun.Ok(Ephemeris("4", "EARTH")));
        }
    }

    /// <summary>The planet as observer: the hint names its barycentre as well.</summary>
    [Fact]
    public void Ephemeris_FromAPlanetTheKernelsLack_NamesItsBarycentre()
    {
        using (Configuration.Lock())
        {
            Assert.Equal(Line(Spice("399 (EARTH)", "499 (MARS)") + Epoch + MarsHint), CliRun.Fails(1, Ephemeris("EARTH", "MARS")));
        }
    }

    /// <summary>
    /// A light-time correction reads the planet from the solar system barycentre, the pair SPICE names: the planet is the
    /// command's, and the hint is given.
    /// </summary>
    [Fact]
    public void Ephemeris_WithLightTime_NamesTheBarycentre()
    {
        using (Configuration.Lock())
        {
            Assert.Equal(Line(Spice("499 (MARS)", "0 (SOLAR SYSTEM BARYCENTER)") + Epoch + MarsHint),
                CliRun.Fails(1, Ephemeris("MARS", "EARTH", options: ["--aberration", "LT"])));
        }
    }

    /// <summary>Two planets the kernels lack: one hint each, the pair of their barycentres read by SPICE.</summary>
    [Fact]
    public void Ephemeris_OfTwoPlanetsTheKernelsLack_NamesBothBarycentres()
    {
        using (Configuration.Lock())
        {
            Assert.Equal(Line(Spice("499 (MARS)", "599 (JUPITER)") + Epoch + MarsHint + JupiterHint),
                CliRun.Fails(1, Ephemeris("MARS", "JUPITER")));
        }
    }

    /// <summary>
    /// <c>angular-separation</c>: the planet as one of the two objects, and as the observer, whose pair SPICE names with
    /// the Sun.
    /// </summary>
    [Fact]
    public void AngularSeparation_WithAPlanetTheKernelsLack_NamesItsBarycentre()
    {
        using (Configuration.Lock())
        {
            Assert.Equal(Line(Spice("499 (MARS)", "399 (EARTH)") + Epoch + MarsHint),
                CliRun.Fails(1, "angular-separation", "EARTH", "MARS", "SUN", "-K", "Data", "--epoch", Begin));
            Assert.Equal(Line(Spice("10 (SUN)", "499 (MARS)") + Epoch + MarsHint),
                CliRun.Fails(1, "angular-separation", "MARS", "SUN", "EARTH", "-K", "Data", "--epoch", Begin));
        }
    }

    /// <summary>
    /// <c>sub-point</c>: the object projected takes a barycentre, the body does not (a celestial body, refused as a
    /// barycentre with exit code 2): no hint for the body.
    /// </summary>
    [Fact]
    public void SubPoint_NamesTheBarycentreOfTheObjectOnly()
    {
        using (Configuration.Lock())
        {
            Assert.Equal(Line(Spice("499 (MARS)", "399 (EARTH)") + Epoch + MarsHint),
                CliRun.Fails(1, "sub-point", "MARS", "EARTH", "-K", "Data", "--epoch", Begin));
            Assert.Equal(Line(Spice("399 (EARTH)", "499 (MARS)") + Epoch),
                CliRun.Fails(1, "sub-point", "EARTH", "MARS", "-K", "Data", "--epoch", Begin));
        }
    }

    /// <summary>The window searches: the planet as target and as observer of the distance and coordinate searches.</summary>
    [Fact]
    public void WindowSearches_WithAPlanetTheKernelsLack_NameItsBarycentre()
    {
        using (Configuration.Lock())
        {
            Assert.Equal(Line(Spice("499 (MARS)", "399 (EARTH)") + Epoch + MarsHint),
                CliRun.Fails(1, Search("find-windows-from-distance-constraint", "EARTH", "MARS", "--relation", ">", "--value", "1")));
            Assert.Equal(Line(Spice("399 (EARTH)", "499 (MARS)") + Epoch + MarsHint),
                CliRun.Fails(1, Search("find-windows-from-distance-constraint", "MARS", "EARTH", "--relation", ">", "--value", "1")));
            Assert.Equal(Line(Spice("499 (MARS)", "399 (EARTH)") + Epoch + MarsHint),
                CliRun.Fails(1, Search("find-windows-from-coordinate-constraint", "EARTH", "MARS", "--system", "RECTANGULAR", "--coordinate", "Z",
                    "--relation", ">", "--value", "0")));
        }
    }

    /// <summary>
    /// The occultation search: a front body given as a point takes a barycentre, an ellipsoid does not (its radii are a
    /// body's, refused for a barycentre with exit code 2): no hint for the ellipsoid.
    /// </summary>
    [Fact]
    public void OccultationSearch_NamesTheBarycentreOfAPointOnly()
    {
        using (Configuration.Lock())
        {
            string[] Occultation(string frontShape) => Search("find-windows-from-occultation-constraint", "EARTH", "SUN", "MARS", "--target-shape",
                "ellipsoid", "--front-shape", frontShape, "--occultation", "any");
            Assert.Equal(Line(Spice("499 (MARS)", "399 (EARTH)", "position") + Epoch + MarsHint), CliRun.Fails(1, Occultation("point")));
            Assert.Equal(Line(Spice("499 (MARS)", "399 (EARTH)", "position") + Epoch), CliRun.Fails(1, Occultation("ellipsoid")));
        }
    }

    /// <summary>
    /// No hint where the barycentre does not answer: a planet past the coverage of de440s (2200), whose barycentre is not
    /// covered either; a planet given with its own barycentre as observer; an object that is not a planet (L3, 393, which
    /// the kernels of the tests hold no SPK of). The scale of the epoch is said whatever the object.
    /// </summary>
    [Fact]
    public void NoHint_WhereNoBarycentreAnswers()
    {
        using (Configuration.Lock())
        {
            Assert.Equal(Line(Spice("499 (MARS)", "399 (EARTH)", year: "2200") + Epoch),
                CliRun.Fails(1, Ephemeris("MARS", "EARTH", "2200-01-01T00:00:00Z", "2200-01-01T01:00:00Z")));
            Assert.Equal(Line(Spice("499 (MARS)", "4 (MARS BARYCENTER)") + Epoch), CliRun.Fails(1, Ephemeris("MARS", "MARS BARYCENTER")));
            Assert.Equal(Line(Spice("393", "399 (EARTH)") + Epoch), CliRun.Fails(1, Ephemeris("393", "EARTH")));
        }
    }

    /// <summary>A planet is a NAIF identifier k99, k from 1 to 9.</summary>
    [Theory]
    [InlineData(199, true)]
    [InlineData(499, true)]
    [InlineData(999, true)]
    [InlineData(99, false)]
    [InlineData(4, false)]
    [InlineData(301, false)]
    [InlineData(1099, false)]
    [InlineData(-499, false)]
    public void IsPlanet(int naifId, bool expected) => Assert.Equal(expected, CliSpiceErrors.IsPlanet(naifId));
}
