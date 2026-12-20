// Copyright 2023. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Cosmographia.Model;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Cosmographia;

public class CosmographiaExporter
{
    private readonly Dictionary<Spacecraft, double[]> _spacecraftColors = new Dictionary<Spacecraft, double[]>();
    private readonly Dictionary<Instrument, double[]> _instrumentColors = new Dictionary<Instrument, double[]>();

    /// <summary>
    /// The directory under which the export writes its kernels before it copies them to the output directory; the system
    /// temporary directory when null. Tests set it to measure the check of its kernel paths (#673).
    /// </summary>
    internal DirectoryInfo ScratchRoot { get; init; }

    // A new directory under ScratchRoot, or under the system temporary directory
    private DirectoryInfo CreateScratchDirectory() => ScratchRoot == null
        ? Directory.CreateTempSubdirectory()
        : Directory.CreateDirectory(Path.Combine(ScratchRoot.FullName, Path.GetRandomFileName()));

    /// <summary>
    /// Exports the simulated scenario to <c>&lt;outputDirectory&gt;/&lt;Mission&gt;_&lt;Scenario&gt;</c>, which it replaces:
    /// its kernels under <c>Spacecrafts</c>, <c>Sites</c> and <c>Stars</c>, and the Cosmographia catalog files. The SPK and
    /// the CK of each spacecraft cover the window of the scenario at <paramref name="step"/>
    /// (<see cref="Spacecraft.WriteEphemeris(FileInfo, Window, TimeSpan)"/>,
    /// <see cref="Spacecraft.WriteOrientation(FileInfo, Window, TimeSpan)"/>; #955, C10, decided by S. Guillet, 2026-12-11:
    /// before 12.0.0 they were written at the output step of the simulation).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The catalog lists the observations of every spacecraft in one <c>observations.json</c>, which holds no item for a
    /// scenario without one (#826: before, each spacecraft rewrote it, and none was written without a spacecraft), and
    /// plots the trajectory of a spacecraft over the period of its initial orbit, or over the window of the scenario for an
    /// orbit without a period a <see cref="TimeSpan"/> holds (#824: before, an open orbit threw).
    /// </para>
    /// <para>
    /// The export checks its names first, then writes its kernels and its catalog into a new scratch directory, and only
    /// then replaces the previous export, so a check or a kernel writer that throws leaves the previous export and the
    /// output directory as they were (#799(b), decision 74 of #668, decided by S. Guillet, 2026-11-23; before, the
    /// previous export was deleted first). The catalog is written there too, after the kernels and before the previous
    /// export is replaced; since #824 no input makes it throw. A failure while the previous export is deleted or the new one copied leaves part
    /// of either. The scratch directory, under the system temporary directory, is deleted in every case; the clock kernel
    /// of each spacecraft is loaded from it while its CK is written and unloaded after (the sequence of
    /// <see cref="Spacecraft.WriteKernels"/>, R14 of #668; its frame kernel too before 11.0.0, which changed no byte of
    /// the CK), so the export leaves the kernels SPICE holds as they were.
    /// </para>
    /// </remarks>
    /// <param name="scenario">The simulated scenario.</param>
    /// <param name="outputDirectory">The directory of the export.</param>
    /// <param name="step">The step of the SPK and the CK of each spacecraft, positive, the one setting of their accuracy
    /// (the table of <see cref="Spacecraft.WriteEphemeris(FileInfo, Window, TimeSpan)"/>).</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="step"/> is zero or negative, or gives more epochs over
    /// the window than an array holds; nothing is deleted or written.</exception>
    /// <exception cref="InvalidOperationException">The scenario has not been simulated. Or a name is not a portable file
    /// name (none of <c>/ \ : * ? " &lt; &gt; |</c> nor a control character, not <c>.</c> or <c>..</c>, no trailing dot or
    /// space, not a reserved device name of Windows such as CON, NUL or COM1): a spacecraft, instrument, site or star name,
    /// or the export directory <c>&lt;Mission&gt;_&lt;Scenario&gt;</c> the mission and scenario names form (#799(a), #822,
    /// decisions 74 and 105 of #668, decided by S. Guillet, 2026-11-23 and 2026-11-25: before, a name holding a '/' was
    /// written into nested directories, and a scenario named <c>/..</c> made the export delete the whole output directory).
    /// Or the export directory <c>&lt;Mission&gt;_&lt;Scenario&gt;</c> exists and is a loaded kernel path, lies inside one or holds
    /// one, or SPICE holds a file of it, from <see cref="SpiceApi.LoadKernels(FileSystemInfo)"/> or a meta-kernel (#799(c),
    /// decisions 102 and 103 of #668, decided by S. Guillet, 2026-11-25: before, the export deleted it under SPICE's load,
    /// whose text kernels stayed in the pool with the old content); unload it first.
    /// Or two spacecraft, two sites or two stars have names of one invariant upper-cased form, which give the same files
    /// (#823, step 8 of #850: before, the last one written won); or two objects define one body or frame name in the frame
    /// kernels of the export (#825: a spacecraft A with an instrument B and a spacecraft A_B, a spacecraft A and a
    /// spacecraft A_FRAME, a site and a spacecraft of one name), or one body code or frame id (#870, step 8b of #850: an
    /// instrument given the frame id or the NAIF id of another spacecraft, a spacecraft whose frame id is the NAIF id of
    /// another, two instruments of two spacecraft given one id), which SPICE would read from whichever kernel it loads
    /// last. Nothing is deleted or written.
    /// Or a kernel writer throws (a kernel variable SPICE cannot read, a spacecraft without a trajectory or attitude
    /// record, a star of fewer than three stored states). Nothing is deleted.</exception>
    /// <exception cref="ArgumentException">A kernel of the export would have a full path longer than the 255 characters
    /// (UTF-8 bytes) of a kernel name SPICE takes, which <see cref="SpiceApi.LoadKernels(FileSystemInfo)"/> could not load: under the output
    /// directory (parameter <c>outputDirectory</c>), or under the new directory of the system temporary directory
    /// (<see cref="Path.GetTempPath"/>) where the export writes its kernels and loads the clock kernel of each
    /// spacecraft before it copies them (no parameter). The longest is usually the CK of a spacecraft,
    /// <c>/&lt;Mission&gt;_&lt;Scenario&gt;/Spacecrafts/&lt;name&gt;/Orientation/&lt;name&gt;.ck</c> after the output
    /// directory, 31 characters plus the mission and scenario names and twice the spacecraft name. Nothing is deleted or
    /// written (#673). A writer whose argument is at fault keeps its <see cref="ArgumentException"/> (the window of a site
    /// shorter than its ephemeris needs, an arc of one state given), nothing deleted either.</exception>
    public async Task ExportAsync(Scenario scenario, DirectoryInfo outputDirectory, TimeSpan step)
    {
        if (!scenario.IsSimulated)
        {
            throw new InvalidOperationException("The scenario has not yet been simulated. Call the Simulate method on the scenario before calling the cosmographia exporter.");
        }

        if (step <= TimeSpan.Zero || (double)scenario.Window.Length.Ticks / step.Ticks + 2.0 > Array.MaxLength)
        {
            throw new ArgumentOutOfRangeException(nameof(step), step,
                "The step of the kernels must be positive, and give no more epochs over the window of the scenario than an array holds.");
        }

        // The names first: a name that leaves its directory would make every path below meaningless (#799(a), #822)
        var exportName = ExportName(scenario);
        CheckNames(scenario, exportName);
        CheckUniqueNames(scenario);
        var missionOutputPath = Path.Combine(outputDirectory.FullName, exportName);
        foreach (var kernel in KernelPaths(scenario))
        {
            Kernels.KernelPath.EnsureLoadable(Path.Combine(missionOutputPath, kernel), nameof(outputDirectory));
        }

        // The previous export is replaced only when SPICE holds none of it (#799(c), decision 103): its deletion under a load
        // would leave SPICE reading the deleted files, and the pool of SPICE is the caller's
        SpiceApi.Instance.ThrowIfDirectoryHeld(new DirectoryInfo(missionOutputPath), "The Cosmographia export");

        // The kernels and the catalog are written under a new scratch directory first, their kernel paths there checked too;
        // the previous export is replaced only once everything is written (#799(b))
        var scratch = CreateScratchDirectory();
        try
        {
            foreach (var kernel in KernelPaths(scenario))
            {
                Kernels.KernelPath.EnsureLoadable(Path.Combine(scratch.FullName, kernel), null);
            }

            ExportRawData(scenario, scratch, step);

            await ExportSpiceKernelsAsync(scenario, scratch);

            await ExportSites(scenario, scratch);

            await ExportSpacecraftsAsync(scenario, scratch);

            await ExportSensors(scenario, scratch);

            await ExportObservations(scenario, scratch);

            await ExportLoader(scenario, scratch);

            var missionOutputDirectory = new DirectoryInfo(missionOutputPath);
            if (missionOutputDirectory.Exists)
            {
                missionOutputDirectory.Delete(true);
            }

            CopyDirectory(scratch, missionOutputDirectory, true);
        }
        finally
        {
            scratch.Delete(true);
        }
    }

    /// <summary>
    /// The name of the export directory, <c>&lt;Mission&gt;_&lt;Scenario&gt;</c>, and of its loader file; internal so that the
    /// CLI names what it wrote from the export's own layout (#1037).
    /// </summary>
    internal static string ExportName(Scenario scenario) => $"{scenario.Mission.Name}_{scenario.Name}";

    /// <summary>The Cosmographia catalog, the loader file, relative to the export directory (#1037).</summary>
    internal static string CatalogPath(Scenario scenario) => $"{ExportName(scenario)}.json";

    /// <summary>
    /// Checks that every name the export makes into a path is a portable file name (internal
    /// <see cref="Kernels.PortableFileNames"/>): the export directory the mission and scenario names form, then each
    /// spacecraft and its instruments, each site and each star.
    /// </summary>
    private static void CheckNames(Scenario scenario, string exportName)
    {
        Kernels.PortableFileNames.Check(exportName,
            $"the export directory '{exportName}' of the mission '{scenario.Mission.Name}' and the scenario '{scenario.Name}'");
        foreach (var spacecraft in scenario.Spacecrafts)
        {
            Kernels.PortableFileNames.Check(spacecraft.Name, $"the spacecraft '{spacecraft.Name}'");
            foreach (var instrument in spacecraft.Instruments)
            {
                Kernels.PortableFileNames.Check(instrument.Name, $"the instrument '{instrument.Name}' of the spacecraft '{spacecraft.Name}'");
            }
        }

        foreach (var site in scenario.Sites)
        {
            Kernels.PortableFileNames.Check(site.Name, $"the site '{site.Name}'");
        }

        foreach (var star in scenario.Stars)
        {
            Kernels.PortableFileNames.Check(star.Name, $"the star '{star.Name}'");
        }
    }

    /// <summary>
    /// Checks that no two objects of the scenario write the same files or define one name in the kernels of the export
    /// (#823, #825, step 8 of #850): the spacecraft, the sites and the stars, each kind in its directory, by the invariant
    /// upper-cased form of their names, which a case-insensitive file system and the kernels read as one; then the body
    /// and frame names and codes the frame kernels of the spacecraft, their instruments and the sites define
    /// (<see cref="Kernels.KernelSetNames"/>, #870).
    /// </summary>
    private static void CheckUniqueNames(Scenario scenario)
    {
        CheckUniqueFileNames(scenario.Spacecrafts.Select(x => (x.Name, $"the spacecraft '{x.Name}'")), "Spacecrafts");
        CheckUniqueFileNames(scenario.Sites.Select(x => (x.Name, $"the site '{x.Name}'")), "Sites");
        CheckUniqueFileNames(scenario.Stars.Select(x => (x.Name, $"the star '{x.Name}'")), "Stars");

        var conflict = Kernels.KernelSetNames.FindConflict(scenario.Spacecrafts.SelectMany(Kernels.KernelSetNames.Of)
            .Concat(scenario.Sites.SelectMany(Kernels.KernelSetNames.Of)));
        if (conflict != null)
        {
            throw new InvalidOperationException(
                $"The Cosmographia export cannot write its kernels: {Kernels.KernelSetNames.Describe(conflict.Value.First, conflict.Value.Second)}. To export them, {Kernels.KernelSetNames.Remedy(conflict.Value.First, conflict.Value.Second)}.");
        }
    }

    // Two objects of one kind whose names have one invariant upper-cased form write the same files under the directory
    // of their kind: the same name on any file system, two names that differ in case on a case-insensitive one
    private static void CheckUniqueFileNames(IEnumerable<(string Name, string Owner)> objects, string directory)
    {
        var named = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, owner) in objects)
        {
            string upper = name.ToUpperInvariant();
            if (!named.TryAdd(upper, owner))
            {
                throw new InvalidOperationException(
                    $"The Cosmographia export cannot write {named[upper]} and {owner}: their names have one upper-cased form, {upper}, and give the same files under {directory}, the last one written winning. Give each object its own name.");
            }
        }
    }

    private async Task ExportSites(Scenario scenario, DirectoryInfo outputDirectory)
    {
        var sitesByBody = scenario.Sites.GroupBy(x => x.CelestialBody);
        foreach (var siteByBody in sitesByBody)
        {
            SiteRootObject siteJson = new SiteRootObject();
            siteJson.name = $"{scenario.Mission.Name}_{scenario.Name}";
            var bodyName = CatalogBodyName(siteByBody.Key.Name);
            siteJson.version = "1.0";
            siteJson.items = new SiteItem[1];
            siteJson.items[0] = new SiteItem();
            siteJson.items[0].name = $"{bodyName} surface sites";
            siteJson.items[0].body = bodyName;
            siteJson.items[0].type = "FeatureLabels";
            siteJson.items[0].features = new SiteFeature[siteByBody.Count()];
            int idx = 0;
            foreach (var site in siteByBody)
            {
                siteJson.items[0].features[idx] = new SiteFeature();
                siteJson.items[0].features[idx].name = site.Name;
                siteJson.items[0].features[idx].code = "AA";
                siteJson.items[0].features[idx].origin = string.Empty;
                siteJson.items[0].features[idx].diameter = 1000.0;
                siteJson.items[0].features[idx].longitude = site.Planetodetic.Longitude * Constants.Rad2Deg;
                siteJson.items[0].features[idx].latitude = site.Planetodetic.Latitude * Constants.Rad2Deg;
                siteJson.items[0].features[idx].link = String.Empty;
                idx++;
            }

            await using var fileStream = File.Create(Path.Combine(outputDirectory.FullName, $"{bodyName.ToLowerInvariant()}-features.json"));
            await JsonSerializer.SerializeAsync(fileStream, siteJson, CosmographiaJsonContext.Default.SiteRootObject);
        }
    }

    private async Task ExportLoader(Scenario scenario, DirectoryInfo outputDirectory)
    {
        var siteFiles = outputDirectory.GetFiles("*-features.json", SearchOption.TopDirectoryOnly);
        LoadRootObject loaderJson = new LoadRootObject();
        loaderJson.name = $"{scenario.Mission.Name}_{scenario.Name}";
        loaderJson.version = "1.0";
        List<string> files = new List<string>()
        {
            Path.Combine("spice.json"),
            Path.Combine("spacecrafts.json"),
            Path.Combine("sensors.json"),
            Path.Combine("observations.json")
        };
        files.AddRange(siteFiles.Select(x => Path.GetRelativePath(outputDirectory.FullName, x.FullName)));
        loaderJson.require = files.ToArray();

        await using var fileStream = File.Create(Path.Combine(outputDirectory.FullName, CatalogPath(scenario)));
        await JsonSerializer.SerializeAsync(fileStream, loaderJson, CosmographiaJsonContext.Default.LoadRootObject);
    }

    private async Task ExportObservations(Scenario scenario, DirectoryInfo outputDirectory)
    {
        ObservationRootObject observationJson = new ObservationRootObject();
        observationJson.name = $"{scenario.Mission.Name}_{scenario.Name}";
        observationJson.version = "1.0";

        // One item per instrument of every spacecraft that ran an InstrumentPointingToAttitude, written once after the loop,
        // an empty list without any: the loader requires the file (#826; before, each spacecraft rewrote it, and none was
        // written without a spacecraft)
        var items = new List<ObservationItems>();
        foreach (var spacecraft in scenario.Spacecrafts)
        {
            var maneuvers = spacecraft.ExecutedManeuvers.OfType<InstrumentPointingToAttitude>().ToArray();
            foreach (var maneuverByInstrument in maneuvers.GroupBy(x => x.Instrument))
            {
                var item = new ObservationItems();
                items.Add(item);
                item.obsClass = "observation";
                item.name = $"{spacecraft.Name.ToUpperInvariant()}_{maneuverByInstrument.Key.Name.ToUpperInvariant()}_OBSERVATIONS";
                item.startTime = scenario.Window.StartDate.ToString();
                item.endTime = scenario.Window.EndDate.ToString();
                item.center = CatalogBodyName(spacecraft.InitialOrbitalParameters.Observer.Name);
                item.trajectoryFrame = new ObservationTrajectoryFrame();
                item.trajectoryFrame.type = "BodyFixed";
                item.trajectoryFrame.body = CatalogBodyName(spacecraft.InitialOrbitalParameters.Observer.Name);

                item.bodyFrame = new ObservationBodyFrame();
                item.bodyFrame.type = "BodyFixed";
                item.bodyFrame.body = CatalogBodyName(spacecraft.InitialOrbitalParameters.Observer.Name);

                item.geometry = new ObservationGeometry();
                item.geometry.type = "Observations";
                item.geometry.sensor = $"{spacecraft.Name.ToUpperInvariant()}_{maneuverByInstrument.Key.Name.ToUpperInvariant()}";
                item.geometry.footprintColor = _instrumentColors[maneuverByInstrument.Key];
                item.geometry.footprintOpacity = 0.4;
                item.geometry.showResWithColor = false;
                item.geometry.sideDivisions = 125;
                item.geometry.alongTrackDivisions = 500;
                item.geometry.shadowVolumeScaleFactor = 1.75;
                item.geometry.fillInObservations = false;

                item.geometry.groups = new ObservationGroup[maneuverByInstrument.Count()];
                int groupIdx = 0;
                foreach (var maneuver in maneuverByInstrument)
                {
                    item.geometry.groups[groupIdx] = new ObservationGroup();
                    if (maneuver.ManeuverWindow != null)
                    {
                        item.geometry.groups[groupIdx].startTime = maneuver.ManeuverWindow.Value.StartDate.ToString();
                        item.geometry.groups[groupIdx].endTime = maneuver.ManeuverWindow.Value.EndDate.ToString();
                    }

                    item.geometry.groups[groupIdx].obsRate = 0;
                    groupIdx++;
                }
            }
        }

        observationJson.items = items.ToArray();
        await using var fileStream = File.Create(Path.Combine(outputDirectory.FullName, "observations.json"));
        await JsonSerializer.SerializeAsync(fileStream, observationJson, CosmographiaJsonContext.Default.ObservationRootObject);
    }

    private async Task ExportSensors(Scenario scenario, DirectoryInfo outputDirectory)
    {
        SensorRootObject sensorJson = new SensorRootObject();
        sensorJson.name = $"{scenario.Mission.Name}_{scenario.Name}";
        sensorJson.version = "1.0";
        sensorJson.items = new SensorItem[scenario.Spacecrafts.Sum(x => x.Instruments.Count)];
        int idx = 0;
        foreach (var spacecraft in scenario.Spacecrafts)
        {
            var spcColor = GetSpacecraftColor(spacecraft);

            foreach (var instrument in spacecraft.Instruments)
            {
                sensorJson.items[idx] = new SensorItem();
                sensorJson.items[idx].center = spacecraft.Name.ToUpperInvariant();
                sensorJson.items[idx].name = $"{spacecraft.Name.ToUpperInvariant()}_{instrument.Name.ToUpperInvariant()}";
                sensorJson.items[idx].startTime = scenario.Window.StartDate.ToString();
                sensorJson.items[idx].endTime = scenario.Window.EndDate.ToString();
                sensorJson.items[idx].parent = spacecraft.Name.ToUpperInvariant();
                sensorJson.items[idx].sensorClass = "sensor";

                sensorJson.items[idx].geometry = new SensorGeometry();
                sensorJson.items[idx].geometry.type = "Spice";
                sensorJson.items[idx].geometry.instrName = $"{spacecraft.Name.ToUpperInvariant()}_{instrument.Name.ToUpperInvariant()}";
                sensorJson.items[idx].geometry.target = CatalogBodyName(spacecraft.InitialOrbitalParameters.Observer.Name);
                sensorJson.items[idx].geometry.range = 100000;
                sensorJson.items[idx].geometry.rangeTracking = true;

                _instrumentColors[instrument] = new[]
                {
                    spcColor[0] * (1.0 + (idx + 1) * 0.1), spcColor[1] * (1.0 + (idx + 1) * 0.1), spcColor[2] * (1.0 + (idx + 1) * 0.1)
                };
                sensorJson.items[idx].geometry.frustumColor = _instrumentColors[instrument];
                sensorJson.items[idx].geometry.frustumBaseLineWidth = 3;
                sensorJson.items[idx].geometry.frustumOpacity = 0.2;
                sensorJson.items[idx].geometry.gridOpacity = 1;
                sensorJson.items[idx].geometry.footprintOpacity = 0.8;
                sensorJson.items[idx].geometry.sideDivisions = 300;
                sensorJson.items[idx].geometry.onlyVisibleDuringObs = false;
                idx++;
            }
        }

        await using var fileStream = File.Create(Path.Combine(outputDirectory.FullName, "sensors.json"));
        await JsonSerializer.SerializeAsync(fileStream, sensorJson, CosmographiaJsonContext.Default.SensorRootObject);
    }

    private async Task ExportSpacecraftsAsync(Scenario scenario, DirectoryInfo outputDirectory)
    {
        SpacecraftRootObject spacecraftJson = new SpacecraftRootObject();
        spacecraftJson.name = $"{scenario.Mission.Name}_{scenario.Name}";
        spacecraftJson.version = "1.0";
        spacecraftJson.items = new SpacecraftItem[scenario.Spacecrafts.Count];
        int idx = 0;
        foreach (var spacecraft in scenario.Spacecrafts)
        {
            spacecraftJson.items[idx] = new SpacecraftItem();
            spacecraftJson.items[idx].name = spacecraft.Name.ToUpperInvariant();
            spacecraftJson.items[idx].center = CatalogBodyName(spacecraft.InitialOrbitalParameters.Observer.Name);
            spacecraftJson.items[idx].spacecraftClass = "spacecraft";
            spacecraftJson.items[idx].startTime = scenario.Window.StartDate.ToString();
            spacecraftJson.items[idx].endTime = scenario.Window.EndDate.ToString();

            spacecraftJson.items[idx].trajectory = new SpacecraftTrajectory();
            spacecraftJson.items[idx].trajectory.center = spacecraftJson.items[idx].center;
            spacecraftJson.items[idx].trajectory.target = spacecraft.Name.ToUpperInvariant();
            spacecraftJson.items[idx].trajectory.type = "Spice";

            spacecraftJson.items[idx].bodyFrame = new SpacecraftBodyFrame();
            spacecraftJson.items[idx].bodyFrame.name = spacecraft.Frame.Name.ToUpperInvariant();
            spacecraftJson.items[idx].bodyFrame.type = "Spice";

            spacecraftJson.items[idx].geometry = new SpacecraftGeometry();
            spacecraftJson.items[idx].geometry.type = "Globe";
            spacecraftJson.items[idx].geometry.radii = new[] { 0.02, 0.02, 0.02 };

            spacecraftJson.items[idx].label = new SpacecraftLabel();

            spacecraftJson.items[idx].label.showText = true;

            spacecraftJson.items[idx].label.color = GetSpacecraftColor(spacecraft);
            spacecraftJson.items[idx].trajectoryPlot = new SpacecraftTrajectoryPlot();
            spacecraftJson.items[idx].trajectoryPlot.color = spacecraftJson.items[idx].label.color;
            double plotDays = TrajectoryPlotDuration(spacecraft.InitialOrbitalParameters, scenario.Window).TotalDays;
            spacecraftJson.items[idx].trajectoryPlot.duration = string.Create(CultureInfo.InvariantCulture, $"{plotDays} d");
            spacecraftJson.items[idx].trajectoryPlot.fade = 1;
            spacecraftJson.items[idx].trajectoryPlot.lead = string.Create(CultureInfo.InvariantCulture, $"{plotDays * 0.1} d");
            spacecraftJson.items[idx].trajectoryPlot.visible = true;
            spacecraftJson.items[idx].trajectoryPlot.lineWidth = 3;

            idx++;
        }

        await using var fileStream = File.Create(Path.Combine(outputDirectory.FullName, "spacecrafts.json"));
        await JsonSerializer.SerializeAsync(fileStream, spacecraftJson, CosmographiaJsonContext.Default.SpacecraftRootObject);
    }

    /// <summary>
    /// The span of the trajectory plot of a spacecraft (#824, step 8 of #850): the period of its initial orbit, as before,
    /// when it is an ellipse whose period a <see cref="TimeSpan"/> holds; otherwise, an open orbit (a parabola or a
    /// hyperbola, which has no period) or an ellipse whose period a <see cref="TimeSpan"/> cannot hold (the near-parabolic band, for instance), the window of the
    /// scenario, the span of its trajectory in the export. Before, the export threw at the period.
    /// </summary>
    internal static TimeSpan TrajectoryPlotDuration(OrbitalParameters.OrbitalParameters initialOrbit, Window window)
    {
        double a = initialOrbit.SemiMajorAxis();
        if (double.IsFinite(a) && a > 0.0)
        {
            try
            {
                return initialOrbit.Period();
            }
            catch (OverflowException)
            {
                // A period of 29 227 years or more (#455): the window instead
            }
        }

        return window.Length;
    }

    /// <summary>
    /// The name of a body in the catalog, from its SPICE name: its first letter upper-cased and the others lower-cased, in
    /// the invariant culture (<c>JUPITER</c> gives <c>Jupiter</c>, whatever the culture of the thread: under tr-TR the
    /// current culture gave <c>Jupıter</c>, #798, decision 101 of #668, decided by S. Guillet, 2026-11-25).
    /// </summary>
    internal static string CatalogBodyName(string spiceName) =>
        char.ToUpperInvariant(spiceName[0]) + spiceName.Substring(1).ToLowerInvariant();

    private double[] GetSpacecraftColor(Spacecraft spacecraft)
    {
        _spacecraftColors.TryGetValue(spacecraft, out double[] color);

        if (color == null)
        {
            Random rnd = new Random();
            color = new[]
            {
                rnd.NextDouble() * 1.3, rnd.NextDouble() * 1.3, rnd.NextDouble() * 1.3
            };
            _spacecraftColors[spacecraft] = color;
        }

        return color;
    }

    private async Task ExportSpiceKernelsAsync(Scenario scenario, DirectoryInfo outputDirectory)
    {
        var files = outputDirectory.GetFiles("*.*", SearchOption.AllDirectories);
        SpiceRootObject spiceJson = new SpiceRootObject();
        spiceJson.version = "1.0";
        spiceJson.name = $"{scenario.Mission.Name}_{scenario.Name}";
        spiceJson.spiceKernels = files.Select(x => Path.GetRelativePath(outputDirectory.FullName, x.FullName)).ToArray();
        await using var fileStream = File.Create(Path.Combine(outputDirectory.FullName, "spice.json"));
        await JsonSerializer.SerializeAsync(fileStream, spiceJson, CosmographiaJsonContext.Default.SpiceRootObject);
    }

    // The kernels of the export, relative to <Mission>_<Scenario>: the layout ExportRawData writes; those of a spacecraft
    // internal, read by the CLI to name the files it wrote (#1037)
    internal static string ClockPath(Spacecraft spacecraft) => Path.Combine("Spacecrafts", spacecraft.Name, "Clocks", $"{spacecraft.Name}.tsc");
    internal static string FramePath(Spacecraft spacecraft) => Path.Combine("Spacecrafts", spacecraft.Name, "Frames", $"{spacecraft.Name}.tf");
    internal static string OrientationPath(Spacecraft spacecraft) => Path.Combine("Spacecrafts", spacecraft.Name, "Orientation", $"{spacecraft.Name}.ck");
    internal static string EphemerisPath(Spacecraft spacecraft) => Path.Combine("Spacecrafts", spacecraft.Name, "Ephemeris", $"{spacecraft.Name}.spk");
    private static string InstrumentFramePath(Spacecraft spacecraft, Instrument instrument) => Path.Combine("Spacecrafts", spacecraft.Name, "Instruments", $"{instrument.Name}.tf");
    private static string InstrumentKernelPath(Spacecraft spacecraft, Instrument instrument) => Path.Combine("Spacecrafts", spacecraft.Name, "Instruments", $"{instrument.Name}.ti");
    private static string SiteFramePath(Site site) => Path.Combine("Sites", site.Name, $"{site.Name}.tf");
    private static string SiteEphemerisPath(Site site) => Path.Combine("Sites", site.Name, $"{site.Name}.spk");
    private static string StarEphemerisPath(Star star) => Path.Combine("Stars", $"{star.Name}.spk");

    /// <summary>Every kernel of the export, relative to <c>&lt;Mission&gt;_&lt;Scenario&gt;</c>.</summary>
    private static IEnumerable<string> KernelPaths(Scenario scenario)
    {
        foreach (var spacecraft in scenario.Spacecrafts)
        {
            yield return ClockPath(spacecraft);
            yield return FramePath(spacecraft);
            yield return OrientationPath(spacecraft);
            yield return EphemerisPath(spacecraft);
            foreach (var instrument in spacecraft.Instruments)
            {
                yield return InstrumentFramePath(spacecraft, instrument);
                yield return InstrumentKernelPath(spacecraft, instrument);
            }
        }

        foreach (var site in scenario.Sites)
        {
            yield return SiteFramePath(site);
            yield return SiteEphemerisPath(site);
        }

        foreach (var star in scenario.Stars)
        {
            yield return StarEphemerisPath(star);
        }
    }

    // Writes the kernels under kernelsTemp, whose kernel paths ExportAsync checked; the clock kernel of each spacecraft is
    // loaded while its CK is written, and unloaded after, whether the writing succeeded
    private static void ExportRawData(Scenario scenario, DirectoryInfo kernelsTemp, TimeSpan step)
    {
        FileInfo Kernel(string relativePath) => new(Path.Combine(kernelsTemp.FullName, relativePath));
        var spacecraftFolder = kernelsTemp.CreateSubdirectory("Spacecrafts");
        var sitesFolder = kernelsTemp.CreateSubdirectory("Sites");
        kernelsTemp.CreateSubdirectory("Stars");
        foreach (var spacecraft in scenario.Spacecrafts)
        {
            var spacecraftOutputDirectory = spacecraftFolder.CreateSubdirectory(spacecraft.Name);
            spacecraftOutputDirectory.CreateSubdirectory("Clocks");
            spacecraftOutputDirectory.CreateSubdirectory("Ephemeris");
            spacecraftOutputDirectory.CreateSubdirectory("Frames");
            spacecraftOutputDirectory.CreateSubdirectory("Instruments");
            spacecraftOutputDirectory.CreateSubdirectory("Orientation");

            // The sequence of Spacecraft.WriteKernels in the layout of the export (R14 of #668): the content first, as the
            // writers would refuse it, then the files, the clock kernel loaded while the CK is written and unloaded after
            var orientation = spacecraft.Frame.CkRecords(scenario.Window, step);
            var ephemeris = spacecraft.EphemerisKernelBytes(scenario.Window, step, asState: false);
            spacecraft.WriteKernelSet(new SpacecraftKernels(Kernel(ClockPath(spacecraft)), Kernel(FramePath(spacecraft)),
                Kernel(EphemerisPath(spacecraft)), Kernel(OrientationPath(spacecraft)),
                spacecraft.Instruments.Select(x => new InstrumentKernelFiles(x, Kernel(InstrumentFramePath(spacecraft, x)),
                    Kernel(InstrumentKernelPath(spacecraft, x)))).ToArray(), []), ephemeris, orientation);
        }

        foreach (var site in scenario.Sites)
        {
            sitesFolder.CreateSubdirectory(site.Name);
            site.WriteFrame(Kernel(SiteFramePath(site)));
            site.WriteEphemeris(scenario.Window, Kernel(SiteEphemerisPath(site)));
        }

        foreach (var star in scenario.Stars)
        {
            star.WriteEphemeris(Kernel(StarEphemerisPath(star)));
        }
    }

    static void CopyDirectory(DirectoryInfo sourceDir, DirectoryInfo destinationDir, bool recursive = false)
    {
        // Check if the source directory exists
        if (!sourceDir.Exists)
            throw new DirectoryNotFoundException($"Source directory not found: {sourceDir.FullName}");

        // Cache directories before we start copying
        DirectoryInfo[] dirs = sourceDir.GetDirectories();

        // Create the destination directory
        destinationDir.Create();

        // Get the files in the source directory and copy to the destination directory
        foreach (FileInfo file in sourceDir.GetFiles())
        {
            string targetFilePath = Path.Combine(destinationDir.FullName, file.Name);
            file.CopyTo(targetFilePath);
        }

        // If recursive and copying subdirectories, recursively call this method
        if (recursive)
        {
            foreach (DirectoryInfo subDir in dirs)
            {
                var newDestinationDir = new DirectoryInfo(Path.Combine(destinationDir.FullName, subDir.Name));
                CopyDirectory(subDir, newDestinationDir, true);
            }
        }
    }
}