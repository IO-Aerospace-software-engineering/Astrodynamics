// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Cosmographia;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Cosmographia;

/// <summary>
/// The names and the catalog of <see cref="CosmographiaExporter.ExportAsync"/>, step 8 of #850: two objects whose names
/// give the same files (#823) or define one name in the kernels of the export (#825, #812's rule across the objects of a
/// set) are refused with <see cref="InvalidOperationException"/> before anything is deleted or written; the observations
/// of every spacecraft are listed in one <c>observations.json</c>, written for a scenario without a spacecraft too (#826);
/// the trajectory plot of a spacecraft whose initial orbit has no period spans the window of the scenario (#824). Before,
/// the last object of a name won silently, two definitions of one name made SPICE read whichever kernel it loaded last,
/// the catalog kept the observations of the last spacecraft only (no file without a spacecraft, which the loader
/// requires), and an open initial orbit threw at <see cref="OrbitalParameters.OrbitalParameters.Period"/>.
/// </summary>
public class ExportNamesTests
{
    // The step of the SPK and the CK of the export (#955, C10), the output step the scenario was simulated at before 12.0.0
    private static readonly TimeSpan ExportStep = TimeSpan.FromSeconds(60.0);

    private const string Mission = "Names823";
    private const string ScenarioName = "Export";
    private static readonly TimeSystem.Time Start = TimeSystem.Time.J2000Tdb.AddYears(21);
    private static readonly Window ScenarioWindow = new(Start, Start.AddMinutes(10.0));

    public ExportNamesTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static Scenario NewScenario()
    {
        var scenario = new Scenario(ScenarioName, new Astrodynamics.Mission.Mission(Mission), ScenarioWindow);
        scenario.AddCelestialItem(TestHelpers.EarthAtJ2000);
        return scenario;
    }

    // A spacecraft on a circular LEO, with the instruments named
    private static Spacecraft NewSpacecraft(int naifId, string name, params string[] instruments)
    {
        var spacecraft = new Spacecraft(naifId, name, 1000.0,
            new KeplerianElements(6800000.0, 0.0, 0.5, 0.0, 0.0, 0.0, TestHelpers.EarthAtJ2000, TimeSystem.Time.J2000Tdb.AddYears(21), Frames.Frame.ICRF), 2000.0,
            new Clock($"CLK{-naifId}", 65536));
        foreach (var instrument in instruments)
        {
            spacecraft.AddCircularInstrument(instrument, 0.2, Vector3.VectorZ, Vector3.VectorX);
        }

        return spacecraft;
    }

    private static Site NewSite(int id, string name) => new(id, name, TestHelpers.EarthAtJ2000, new Planetodetic(0.4, -0.6, 120.0));

    private static Star NewStar(int id, string name) =>
        new(id, name, 1E+30, "spec", 2, 0.3792, Equatorial.FromRightAscensionDeclination(1, 1, Start), 0.1, 0.1, 0, 0, 0, 0, Start);

    private static void Simulate(Scenario scenario) =>
        scenario.Simulate(new PropagationOptions { Integrator = RK78IntegratorOptions.Default});

    private static string[] Entries(DirectoryInfo directory) =>
        Directory.EnumerateFileSystemEntries(directory.FullName, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();

    // Runs the export into an output directory that holds a previous export, asserts it throws InvalidOperationException
    // and leaves the output directory and its scratch root as they were, nothing loaded under them; returns the exception
    private static async Task<InvalidOperationException> RefusedAsync(Scenario scenario)
    {
        var root = Directory.CreateTempSubdirectory("export-names-");
        try
        {
            var output = Directory.CreateDirectory(Path.Combine(root.FullName, "output"));
            var previous = Directory.CreateDirectory(Path.Combine(output.FullName, $"{Mission}_{ScenarioName}"));
            File.WriteAllText(Path.Combine(previous.FullName, "marker.txt"), "previous export");
            var before = Entries(output);
            var scratchRoot = Directory.CreateDirectory(Path.Combine(root.FullName, "scratch"));

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => new CosmographiaExporter { ScratchRoot = scratchRoot }.ExportAsync(scenario, output, ExportStep));

            Assert.Equal(before, Entries(output));
            Assert.Equal("previous export", File.ReadAllText(Path.Combine(previous.FullName, "marker.txt")));
            Assert.Empty(scratchRoot.EnumerateFileSystemInfos());
            Assert.DoesNotContain(SpiceApi.Instance.GetLoadedKernels(), x => x.FullName.StartsWith(root.FullName, StringComparison.Ordinal));
            return exception;
        }
        finally
        {
            root.Delete(true);
        }
    }

    // Runs the export into a new output directory and returns the path of the export; the caller deletes the root
    private static async Task<string> ExportedAsync(Scenario scenario, DirectoryInfo root)
    {
        var output = Directory.CreateDirectory(Path.Combine(root.FullName, "output"));
        await new CosmographiaExporter().ExportAsync(scenario, output, ExportStep);
        return Path.Combine(output.FullName, $"{Mission}_{ScenarioName}");
    }

    /// <summary>
    /// Two spacecraft, sites or stars whose names have one invariant upper-cased form write the same files (on a
    /// case-insensitive file system; the same name on any) and, but for the stars, define one body in the kernels of the
    /// export: refused before anything is deleted or written (#823). Before, the last one won silently (measured on main
    /// 21d0e648: one set of files, the frame kernel and SPK of the second spacecraft).
    /// </summary>
    [Theory]
    [InlineData("spacecraft", "Twin823", "TWIN823")]
    [InlineData("spacecraft", "SC823", "SC823")]
    [InlineData("site", "site823", "SITE823")]
    [InlineData("star", "star823", "Star823")]
    public async Task Export_TwoObjectsOfOneUpperCasedName_IsRefusedBeforeAnything(string kind, string first, string second)
    {
        var scenario = NewScenario();
        switch (kind)
        {
            case "spacecraft":
                scenario.AddSpacecraft(NewSpacecraft(-8823, first));
                scenario.AddSpacecraft(NewSpacecraft(-8824, second));
                break;
            case "site":
                scenario.AddSite(NewSite(823, first));
                scenario.AddSite(NewSite(824, second));
                break;
            default:
                scenario.AddStar(NewStar(823, first));
                scenario.AddStar(NewStar(824, second));
                break;
        }

        Simulate(scenario);

        var exception = await RefusedAsync(scenario);

        Assert.Contains($"the {kind} '{first}'", exception.Message);
        Assert.Contains($"the {kind} '{second}'", exception.Message);
        Assert.Contains(first.ToUpperInvariant(), exception.Message);
    }

    /// <summary>
    /// Names composed across the objects of the export (#825): the frame and body name <c>A_B</c> of the instrument B of a
    /// spacecraft A and the body name of a spacecraft A_B; the frame name A_FRAME of a spacecraft A and the body name of a
    /// spacecraft A_FRAME; a site and a spacecraft of one name; the frame Q_R_TOPO of a site Q_R and of the instrument
    /// R_TOPO of a spacecraft Q. The kernels of the export would define the name twice, with two codes, and SPICE reads
    /// whichever it loads last: refused before anything is deleted or written, the message naming both objects and the
    /// name.
    /// </summary>
    [Theory]
    [InlineData("instrument", "A825_B825", "the instrument 'B825' of the spacecraft 'A825'", "the spacecraft 'A825_B825'")]
    [InlineData("spacecraft-frame", "A825_FRAME", "the frame of the spacecraft 'A825'", "the spacecraft 'A825_FRAME'")]
    [InlineData("site", "S825", "the spacecraft 'S825'", "the site 'S825'")]
    [InlineData("site-frame", "Q825_R_TOPO", "the instrument 'R_TOPO' of the spacecraft 'Q825'", "the site 'Q825_R'")]
    public async Task Export_OfNamesComposedAcrossItsObjects_IsRefusedBeforeAnything(string kind, string name, string first, string second)
    {
        var scenario = NewScenario();
        switch (kind)
        {
            case "instrument":
                scenario.AddSpacecraft(NewSpacecraft(-8825, "A825", "B825"));
                scenario.AddSpacecraft(NewSpacecraft(-8826, "A825_B825"));
                break;
            case "spacecraft-frame":
                scenario.AddSpacecraft(NewSpacecraft(-8825, "A825"));
                scenario.AddSpacecraft(NewSpacecraft(-8826, "A825_FRAME"));
                break;
            case "site":
                scenario.AddSpacecraft(NewSpacecraft(-8825, "S825"));
                scenario.AddSite(NewSite(825, "S825"));
                break;
            default:
                scenario.AddSpacecraft(NewSpacecraft(-8825, "Q825", "R_TOPO"));
                scenario.AddSite(NewSite(825, "Q825_R"));
                break;
        }

        Simulate(scenario);

        var exception = await RefusedAsync(scenario);

        Assert.Contains(name, exception.Message);
        Assert.Contains(first, exception.Message);
        Assert.Contains(second, exception.Message);
        Assert.Contains("rename one of them", exception.Message);
    }

    /// <summary>
    /// Codes composed across the objects of the export (#870, step 8b of #850): an instrument given the frame id of another
    /// spacecraft (NaifId × 1000), or its NAIF id; a spacecraft whose frame id is the NAIF id of another; two instruments
    /// of two spacecraft given one id. The kernels of the export would define the code twice, with two names, and SPICE
    /// reads the name, and for a frame its class and centre, from whichever it loads last: refused before anything is
    /// deleted or written, the message naming both objects and the code. Before, exported.
    /// </summary>
    [Theory]
    [InlineData("instrument-frame-id", "frame id -8871000", "the instrument 'CAM' of the spacecraft 'A870'", "the frame of the spacecraft 'B870'")]
    [InlineData("instrument-naif-id", "body code -8871", "the instrument 'CAM' of the spacecraft 'A870'", "the spacecraft 'B870'")]
    [InlineData("spacecraft-frame-id", "body code -88000", "the frame of the spacecraft 'A870'", "the spacecraft 'B870'")]
    [InlineData("instrument-instrument", "frame id -8872999", "the instrument 'CAM' of the spacecraft 'A870'", "the instrument 'EYE' of the spacecraft 'B870'")]
    public async Task Export_OfCodesComposedAcrossItsObjects_IsRefusedBeforeAnything(string kind, string code, string first, string second)
    {
        var scenario = NewScenario();
        switch (kind)
        {
            case "instrument-frame-id":
                scenario.AddSpacecraft(WithInstrument(NewSpacecraft(-8870, "A870"), "CAM", -8871000));
                scenario.AddSpacecraft(NewSpacecraft(-8871, "B870"));
                break;
            case "instrument-naif-id":
                scenario.AddSpacecraft(WithInstrument(NewSpacecraft(-8870, "A870"), "CAM", -8871));
                scenario.AddSpacecraft(NewSpacecraft(-8871, "B870"));
                break;
            case "spacecraft-frame-id":
                scenario.AddSpacecraft(NewSpacecraft(-88, "A870"));
                scenario.AddSpacecraft(NewSpacecraft(-88000, "B870"));
                break;
            default:
                scenario.AddSpacecraft(WithInstrument(NewSpacecraft(-8870, "A870"), "CAM", -8872999));
                scenario.AddSpacecraft(WithInstrument(NewSpacecraft(-8871, "B870"), "EYE", -8872999));
                break;
        }

        Simulate(scenario);

        var exception = await RefusedAsync(scenario);

        Assert.Contains(code, exception.Message);
        Assert.Contains(first, exception.Message);
        Assert.Contains(second, exception.Message);
        Assert.Contains("give one of them another id", exception.Message);
    }

    private static Spacecraft WithInstrument(Spacecraft spacecraft, string name, int id)
    {
        spacecraft.AddCircularInstrument(name, 0.2, Vector3.VectorZ, Vector3.VectorX, naifId: id);
        return spacecraft;
    }

    /// <summary>
    /// A body name and a frame name are two name spaces of SPICE: a spacecraft X_TOPO (its body X_TOPO, its frame
    /// X_TOPO_FRAME) and a site X (its body X, its frame X_TOPO) define no name twice, and are exported.
    /// </summary>
    [Fact]
    public async Task Export_OfABodyNameThatIsAFrameNameOfAnother_IsWritten()
    {
        var scenario = NewScenario();
        scenario.AddSpacecraft(NewSpacecraft(-8827, "X827_TOPO"));
        scenario.AddSite(NewSite(827, "X827"));
        Simulate(scenario);
        var root = Directory.CreateTempSubdirectory("export-names-");
        try
        {
            var export = await ExportedAsync(scenario, root);

            Assert.True(File.Exists(Path.Combine(export, "Spacecrafts", "X827_TOPO", "Frames", "X827_TOPO.tf")));
            Assert.True(File.Exists(Path.Combine(export, "Sites", "X827", "X827.tf")));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// The observations of every spacecraft are listed in one <c>observations.json</c> (#826): two spacecraft that each run
    /// an <see cref="InstrumentPointingToAttitude"/> give two items. Before, each spacecraft rewrote the file, and the last
    /// one's alone was kept.
    /// </summary>
    [Fact]
    public async Task Export_ListsTheObservationsOfEverySpacecraft()
    {
        var scenario = NewScenario();
        var earth = TestHelpers.EarthAtJ2000;
        foreach (var (id, name) in new[] { (-8828, "OBS828"), (-8829, "OBS829") })
        {
            var spacecraft = NewSpacecraft(id, name, "CAM");
            spacecraft.SetManeuvers(new InstrumentPointingToAttitude(spacecraft.Instruments.Single(), new CelestialAttitudeTarget(earth),
                Start.AddMinutes(1.0), TimeSpan.FromMinutes(2.0)));
            scenario.AddSpacecraft(spacecraft);
        }

        Simulate(scenario);
        var root = Directory.CreateTempSubdirectory("export-names-");
        try
        {
            var export = await ExportedAsync(scenario, root);

            using var observations = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(export, "observations.json")));
            var names = observations.RootElement.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToArray();
            Assert.Equal(["OBS828_CAM_OBSERVATIONS", "OBS829_CAM_OBSERVATIONS"], names.Order(StringComparer.Ordinal).ToArray());
            foreach (var item in observations.RootElement.GetProperty("items").EnumerateArray())
            {
                var group = Assert.Single(item.GetProperty("geometry").GetProperty("groups").EnumerateArray());
                Assert.Equal(Start.AddMinutes(1.0).ToString(), group.GetProperty("startTime").GetString());
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// A scenario without a spacecraft writes the <c>observations.json</c> its loader requires, with no item (#826). Before,
    /// no file was written, and Cosmographia was pointed at a missing file.
    /// </summary>
    [Fact]
    public async Task Export_WithoutSpacecraft_WritesTheObservationsFileTheLoaderRequires()
    {
        var scenario = NewScenario();
        scenario.AddSite(NewSite(830, "SITE830"));
        Simulate(scenario);
        var root = Directory.CreateTempSubdirectory("export-names-");
        try
        {
            var export = await ExportedAsync(scenario, root);

            using var loader = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(export, $"{Mission}_{ScenarioName}.json")));
            Assert.Contains("observations.json", loader.RootElement.GetProperty("require").EnumerateArray().Select(x => x.GetString()));
            using var observations = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(export, "observations.json")));
            Assert.Equal(0, observations.RootElement.GetProperty("items").GetArrayLength());
            Assert.Equal($"{Mission}_{ScenarioName}", observations.RootElement.GetProperty("name").GetString());
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// The trajectory plot of a spacecraft whose initial orbit has no period a <see cref="TimeSpan"/> holds spans the window
    /// of the scenario, its lead a tenth of it (#824): a hyperbola, a parabola of the band (a = +Infinity) and an ellipse
    /// of the band whose period overflows a <see cref="TimeSpan"/>; an ellipse keeps its period, as before. Before, the
    /// export threw at <see cref="OrbitalParameters.OrbitalParameters.Period"/> for the open orbits and the overflow.
    /// </summary>
    [Theory]
    [InlineData("hyperbola")]
    [InlineData("parabola")]
    [InlineData("band-ellipse")]
    [InlineData("ellipse")]
    public async Task Export_TrajectoryPlot_IsThePeriodOfAnEllipse_OtherwiseTheWindow(string orbit)
    {
        var earth = TestHelpers.EarthAtJ2000;
        Astrodynamics.OrbitalParameters.OrbitalParameters initial = orbit switch
        {
            "hyperbola" => new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 12000.0, 0.0), earth, TimeSystem.Time.J2000Tdb.AddYears(21), Frames.Frame.ICRF),
            "parabola" => KeplerianElements.Parabolic(6800000.0, 0.5, 0.0, 0.0, 0.0, earth, TimeSystem.Time.J2000Tdb.AddYears(21), Frames.Frame.ICRF),
            "band-ellipse" => KeplerianElements.Parabolic(6800000.0, 0.5, 0.0, 0.0, 0.0, earth, TimeSystem.Time.J2000Tdb.AddYears(21), Frames.Frame.ICRF, 1.0 - 1e-7),
            _ => new KeplerianElements(6800000.0, 0.0, 0.5, 0.0, 0.0, 0.0, earth, TimeSystem.Time.J2000Tdb.AddYears(21), Frames.Frame.ICRF)
        };
        var scenario = NewScenario();
        scenario.AddSpacecraft(new Spacecraft(-8831, "PLOT831", 1000.0, initial, 2000.0, new Clock("CLK8831", 65536)));
        Simulate(scenario);
        double days = orbit == "ellipse" ? initial.Period().TotalDays : ScenarioWindow.Length.TotalDays;
        if (orbit == "band-ellipse")
        {
            Assert.Throws<OverflowException>(() => initial.Period());
        }
        else if (orbit != "ellipse")
        {
            Assert.Throws<InvalidOperationException>(() => initial.Period());
        }

        var root = Directory.CreateTempSubdirectory("export-names-");
        try
        {
            var export = await ExportedAsync(scenario, root);

            using var spacecrafts = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(export, "spacecrafts.json")));
            var plot = spacecrafts.RootElement.GetProperty("items")[0].GetProperty("trajectoryPlot");
            Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"{days} d"), plot.GetProperty("duration").GetString());
            Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"{days * 0.1} d"), plot.GetProperty("lead").GetString());
        }
        finally
        {
            root.Delete(true);
        }
    }
}
