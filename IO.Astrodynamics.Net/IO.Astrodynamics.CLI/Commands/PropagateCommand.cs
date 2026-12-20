using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Cocona;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.CLI.Cli;
using IO.Astrodynamics.CLI.Commands.Parameters;
using IO.Astrodynamics.Cosmographia;
using IO.Astrodynamics.Mission;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.CLI.Commands;

[CliHelp.HideCatchAllArgument]
public class PropagateCommand
{
    [Command("propagate", Description = "Propagates a spacecraft about its centre and writes its kernels and a Cosmographia scenario")]
    public int Propagate(
        [Argument("name", Description = "Name of the spacecraft")]
        string name,
        [Option("output", ValueName = "directory", Description = "Directory of the kernels and the Cosmographia scenario written")]
        string output,
        [Option("naif-id", ValueName = "id", Description = "NAIF identifier of the spacecraft, from -2147483 to -1, one per spacecraft whose outputs are loaded together; one SPICE gives to another name, built in or by the loaded kernels, is refused")]
        string naifId,
        OrbitOptions orbit,
        KernelOptions kernels,
        EarthOrientationOptions earthOrientation,
        PropagationWindowOptions window,
        VerboseOptions verbose,
        [Option("format", ValueName = CliOutput.FormatValues, Description = FormatDescriptions.Propagation)]
        string format = null,
        [Option("integrator", ValueName = "rk78|vv", Description = "Integrator: rk78, RK7(8) at 1e-9 (default), or vv, Velocity-Verlet at 1 s")]
        string integrator = null,
        [Option("drag", Description = "Atmospheric drag, about the Earth or Mars")]
        bool drag = false,
        [Option("srp", Description = "Solar radiation pressure")]
        bool srp = false,
        [Option("atmosphere", ValueName = "nrlmsise00|standard", Description = "Atmosphere of the Earth for --drag: nrlmsise00, NRLMSISE-00 at nominal space weather (default), or standard, the U.S. Standard Atmosphere 1976; Mars takes its standard atmosphere")]
        string atmosphere = null,
        [Option("degree", ValueName = "degree", Description = "Degree of the geopotential of the Earth (EGM2008), 10 by default, 100 at most")]
        string degree = null,
        [Option("mass", ValueName = "mass", Description = "Mass of the spacecraft, kg")]
        string mass = "100",
        [Option("area", ValueName = "area", Description = "Cross-sectional area of the spacecraft, m2")]
        string area = "1",
        [Option("cd", ValueName = "coefficient", Description = "Drag coefficient (2.2 by default)")]
        string cd = null,
        [Option("body", ValueName = "body", Description = "A celestial body whose gravity acts as a third body, in addition to the centre: a NAIF identifier or a name SPICE knows; repeatable")]
        string[] body = null,
        [Argument(CliValues.Unexpected, Description = "Nothing: a value with spaces is quoted, everything but the objects is an option")]
        string[] unexpected = null)
    {
        return CliContext.Execute(verbose.Verbose, () =>
        {
            CliValues.NoMore(unexpected);
            var outputFormat = CliOutput.Format(format);
            var settings = PropagationSettings.Read(integrator, drag, atmosphere, degree, mass, area, cd);
            var spacecraftId = SpacecraftId(naifId);
            try
            {
                // The name of the spacecraft names its kernels and their files: checked before anything runs, as the export
                // checks it (a portable file name, #799(a), decision 74 of #668; the mission Mission<name> and the scenario
                // Scenario<name> pass when it passes) and as its frame kernel checks it
                Kernels.PortableFileNames.Check(name, $"the spacecraft '{name}'");
                Kernels.TextKernelNames.Check("FRAME_" + (name ?? string.Empty).ToUpperInvariant() + "_FRAME", $"the spacecraft '{name}'");
            }
            catch (InvalidOperationException e)
            {
                throw new CliInputException($"name: {e.Message}", e);
            }

            CliOrbit.Kind(orbit);
            var propagationWindow = CliValues.Window(window.Begin, window.End);
            var step = CliValues.Step(window.Step, "--step");
            // The grid of the kernels is checked before the propagation, which the export would otherwise refuse after it
            if ((double)propagationWindow.Length.Ticks / step.Ticks + 2.0 > Array.MaxLength)
            {
                throw new CliInputException(
                    $"--step: the step of the kernels gives more epochs over the window than an array holds; '{window.Step}' was given.");
            }

            if (string.IsNullOrWhiteSpace(output))
            {
                throw new CliInputException("--output: a directory is required.");
            }

            CliEarthOrientation.Set(earthOrientation.Eop);
            CliKernels.Load(kernels.Kernels);
            CheckIdentity(spacecraftId, name);
            // The centre without models: its geopotential and atmosphere are the fallbacks of the options (implementer
            // choice 16 of decision 100), and a TLE starts from its SGP4 state at the window start on its own Earth (#675),
            // which the options fill
            var initialOrbit = CliOrbit.Read(orbit, id => Helpers.CreateCelestialBody(id, orbit.Center, "--center"));
            var surfaceWarning = InitialPositionCheck(initialOrbit, propagationWindow.StartDate);
            var centerId = initialOrbit is Tle ? PlanetsAndMoons.Earth.NaifId : initialOrbit.Observer.NaifId;
            settings.CheckCenter(centerId);

            var bodyIds = (body ?? []).Select(x => CliValues.Object(x, "--body")).ToArray();
            if (bodyIds.Contains(centerId))
            {
                throw new CliInputException($"--body: {centerId} is the centre of the orbit, which acts already; give the other bodies only.");
            }

            var bodies = bodyIds.Select((x, i) => Helpers.CreateCelestialBody(x, body[i], "--body")).ToList();

            var clock = new Clock($"clock{name}", 65536);
            var spacecraft = new Spacecraft(spacecraftId, name, settings.Mass, initialOrbit, settings.Mass, clock, settings.Area, settings.DragCoefficient);

            var scenario = new Scenario($"Scenario{name}", new Mission.Mission($"Mission{name}"), propagationWindow);
            scenario.AddSpacecraft(spacecraft);
            scenario.AddCelestialItem((CelestialBody)spacecraft.InitialOrbitalParameters.Observer);
            bodies.ForEach(scenario.AddCelestialItem);

            if (surfaceWarning != null)
            {
                CliContext.Error.WriteLine($"Warning: {surfaceWarning}");
            }

            if (verbose.Verbose)
            {
                CliContext.Progress.WriteLine("Propagation in progress.");
            }

            scenario.Simulate(new PropagationOptions
            {
                Integrator = settings.Integrator,
                Geopotential = centerId == PlanetsAndMoons.Earth.NaifId ? Helpers.EarthGeopotential(settings.Degree) : null,
                Atmosphere = centerId switch
                {
                    _ when centerId == PlanetsAndMoons.Earth.NaifId => settings.Atmosphere,
                    _ when centerId == PlanetsAndMoons.Mars.NaifId => new MarsStandardAtmosphere(),
                    _ => null
                },
                AtmosphericDrag = drag,
                SolarRadiationPressure = srp
            });

            var directory = new DirectoryInfo(output);
            new CosmographiaExporter().ExportAsync(scenario, directory, step).GetAwaiter().GetResult();

            var record = Record(spacecraft, scenario, directory, propagationWindow, step);
            CliOutput.WriteRecord(CliContext.Out, outputFormat, CliOutput.Propagation, record, CliOutput.PropagationText(record));
        });
    }

    /// <summary>
    /// What the run wrote (#1037, C6 of the design of the machine output, decided by S. Guillet, 2026-12-20): the
    /// spacecraft, its frame as the frame kernel defines it (<c>&lt;NAME&gt;_FRAME</c>), the window the SPK and the CK cover,
    /// both ends in the scale of <c>--begin</c>, the step, and the absolute paths from the export's own layout
    /// (<see cref="CosmographiaExporter"/>): the export directory <c>&lt;output&gt;/&lt;Mission&gt;_&lt;Scenario&gt;</c>, which
    /// holds one spacecraft and is the path to load, and each file of the spacecraft.
    /// </summary>
    private static PropagationRecord Record(Spacecraft spacecraft, Scenario scenario, DirectoryInfo output, Window window, TimeSpan step)
    {
        var exportDirectory = Path.Combine(output.FullName, CosmographiaExporter.ExportName(scenario));
        string File(string relative) => Path.Combine(exportDirectory, relative);
        return new PropagationRecord(spacecraft.NaifId, spacecraft.Name, spacecraft.Frame.Name.ToUpperInvariant(),
            CliTime.Relabel(window, window.StartDate.Scale), step, output.FullName, exportDirectory,
            File(CosmographiaExporter.EphemerisPath(spacecraft)), File(CosmographiaExporter.OrientationPath(spacecraft)),
            File(CosmographiaExporter.FramePath(spacecraft)), File(CosmographiaExporter.ClockPath(spacecraft)),
            File(CosmographiaExporter.CatalogPath(scenario)));
    }

    /// <summary>
    /// The NAIF identifier of <c>--naif-id</c>, required (decided by S. Guillet, 2026-12-20: no default identifier, every
    /// run wrote -1000 before #1031): an integer in the library's range of a spacecraft, from
    /// <see cref="Spacecraft.MinimumNaifId"/> to -1 (its frame id, NaifId × 1000, an int; #676), or
    /// <see cref="CliInputException"/>.
    /// </summary>
    internal static int SpacecraftId(string text)
    {
        if (text == null ||
            !int.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var id) ||
            id < Spacecraft.MinimumNaifId || id > -1)
        {
            throw new CliInputException(
                $"--naif-id: the NAIF identifier of a spacecraft is an integer from {Spacecraft.MinimumNaifId} to -1; '{text}' was given.");
        }

        return id;
    }

    /// <summary>
    /// Refuses, once the kernels are loaded, a spacecraft that the loaded kernels would confuse with another object
    /// (#1031): its name mapped to another identifier (<see cref="SpiceApi.TryGetNaifId"/>, <c>bodn2c_c</c>: SPICE's
    /// built-in names and those of the loaded kernels, in any case, blanks ignored), or its identifier given to another
    /// spacecraft, whose frame kernel, written by the library, defines the frame of id NaifId × 1000 under another name
    /// than <c>&lt;NAME&gt;_FRAME</c> (<see cref="SpiceApi.KernelFrameNameOf"/>, <c>frmnam_c</c>), or its identifier given
    /// a name by SPICE otherwise (<see cref="SpiceApi.SpiceNamesId"/>, <c>bodc2n_c</c>: a built-in spacecraft such as
    /// GEOTAIL, -1, or CASSINI, -82, or a name of the loaded kernels), unless its own name is mapped to it. Two outputs of
    /// one identifier loaded together map both names to it, and SPICE reads the SPK loaded last under both (#1031); a
    /// built-in name of the identifier would read the spacecraft written. The same name with the same identifier, a
    /// spacecraft written again to another directory with its earlier output loaded, passes (in place, the export refuses
    /// to replace a directory SPICE holds). An output not loaded is not seen.
    /// </summary>
    internal static void CheckIdentity(int naifId, string name)
    {
        var spiceName = name.Trim().ToUpperInvariant();
        var nameKnown = SpiceApi.Instance.TryGetNaifId(spiceName, out var namedId);
        if (nameKnown && namedId != naifId)
        {
            // The identifier of the name is suggested only for an earlier output, whose frame kernel the loaded kernels
            // define, the frame NaifId × 1000 named <NAME>_FRAME; a name SPICE gives otherwise (built in, such as EARTH or
            // CASSINI, or by a kernel of another origin) names an object the user did not write
            var remedy = IsEarlierOutput(namedId, spiceName)
                ? $"give --naif-id {namedId.ToString(CultureInfo.InvariantCulture)} to write that spacecraft again to another --output, or another name"
                : "give the spacecraft another name";
            throw new CliInputException(
                $"name: SPICE gives the name '{spiceName}' to the NAIF identifier {namedId.ToString(CultureInfo.InvariantCulture)}, " +
                $"not {naifId.ToString(CultureInfo.InvariantCulture)}: the kernels written would give it to both; {remedy}.");
        }

        var frameName = SpiceApi.KernelFrameNameOf(naifId * 1000);
        var ownFrameName = spiceName + "_FRAME";
        if (frameName != null && !string.Equals(frameName.Trim(), ownFrameName, StringComparison.OrdinalIgnoreCase))
        {
            throw new CliInputException(
                $"--naif-id: the loaded kernels give the NAIF identifier {naifId.ToString(CultureInfo.InvariantCulture)} to another spacecraft " +
                $"(its frame {(naifId * 1000).ToString(CultureInfo.InvariantCulture)} is {frameName}, not {ownFrameName}), and two outputs of one " +
                $"identifier cannot be loaded together; give another --naif-id, {FreeSpacecraftId(naifId).ToString(CultureInfo.InvariantCulture)} for instance.");
        }

        // The name is not mapped to the identifier (were it, the check above passed it to another identifier): an
        // identifier SPICE names otherwise, built in or by a kernel, would read the spacecraft written under that name
        if (!nameKnown && SpiceApi.SpiceNamesId(naifId))
        {
            throw new CliInputException(
                $"--naif-id: SPICE already gives the NAIF identifier {naifId.ToString(CultureInfo.InvariantCulture)} a name, built in or by the loaded kernels, " +
                $"not '{spiceName}': the kernels written would give it to both; give another --naif-id, " +
                $"{FreeSpacecraftId(naifId).ToString(CultureInfo.InvariantCulture)} for instance.");
        }
    }

    /// <summary>
    /// Whether the loaded kernels define the frame of the spacecraft <paramref name="naifId"/> (NaifId × 1000) under the
    /// name <c>&lt;NAME&gt;_FRAME</c> of <paramref name="spiceName"/>: the frame kernel of a spacecraft the library wrote, an
    /// earlier output.
    /// </summary>
    private static bool IsEarlierOutput(int naifId, string spiceName) =>
        naifId is >= Spacecraft.MinimumNaifId and <= -1 &&
        string.Equals(SpiceApi.KernelFrameNameOf(naifId * 1000)?.Trim(), spiceName + "_FRAME", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The nearest identifier of a spacecraft after <paramref name="naifId"/>, downwards then upwards, whose frame
    /// (NaifId × 1000) the loaded kernels do not define and to which SPICE gives no name: the suggestion of
    /// <see cref="CheckIdentity"/>.
    /// </summary>
    private static int FreeSpacecraftId(int naifId)
    {
        for (var id = naifId - 1; id >= Spacecraft.MinimumNaifId; id--)
        {
            if (IsFree(id)) return id;
        }

        for (var id = naifId + 1; id <= -1; id++)
        {
            if (IsFree(id)) return id;
        }

        return naifId;

        static bool IsFree(int id) => !SpiceApi.KernelDefinesFrame(id * 1000) && !SpiceApi.SpiceNamesId(id);
    }

    /// <summary>
    /// The start of the propagation against the surface of its centre (#1032, decided by S. Guillet, 2026-12-20): an
    /// initial position, the position the propagation starts from at the start of the window, whose distance from the
    /// centre is below its polar radius, the smallest of its radii (no frame read), is refused under <c>--orbit</c>,
    /// before the integrator runs; a start above it whose osculating periapsis is below it, a reentry, is legal, and its
    /// warning is returned, null otherwise.
    /// </summary>
    /// <remarks>
    /// A bare length is in metres, so that <c>7000</c> meant as kilometres started 7 km from the centre of the Earth:
    /// RK7(8) failed at its first step with a message on its tolerances (exit code 1), and Velocity-Verlet wrote states
    /// of 1e34 m (exit code 0). The position is the state the propagator starts from at <paramref name="start"/>, which
    /// <c>--begin</c> sets whatever <c>--epoch</c> says: the initial orbit in the frame of the propagation
    /// (<see cref="PropagatorBase.InertialInitialOrbit"/>, a TLE's SGP4 state at the start), a state vector given at
    /// the start as it is and any other orbit through its two-body motion to the start, as
    /// <see cref="CentralBodyPropagator"/> takes it. The periapsis is that of the osculating initial orbit, which its
    /// two-body motion keeps, a TLE's that of its SGP4 state at the start. A centre without radii (0, no
    /// <c>BODYnnn_RADII</c>), or without a GM finite and above 0, which the propagation refuses with its own error, is not
    /// checked.
    /// </remarks>
    private static string InitialPositionCheck(OrbitalParameters.OrbitalParameters initialOrbit, Time start)
    {
        if (initialOrbit.Observer is not CelestialBody center || !OrbitalParameters.OrbitalParameters.IsGravitationalParameter(center.GM))
        {
            return null;
        }

        var radius = System.Math.Min(center.Radii.X, System.Math.Min(center.Radii.Y, center.Radii.Z));
        if (!(radius > 0.0))
        {
            return null;
        }

        var inertial = PropagatorBase.InertialInitialOrbit(initialOrbit, start);
        var state = inertial is StateVector given && given.Epoch.ToTdb() == start.ToTdb() ? given : inertial.AtEpoch(start).ToStateVector();
        var distance = state.Position.Magnitude();
        if (distance < radius)
        {
            var units = initialOrbit is Tle ? string.Empty : "; a bare number is in metres and radians, write 7000km and 51.6deg for km and degrees";
            throw new CliInputException(
                $"--orbit: the initial position is {Metres(distance)} m from the centre of {center.Name}, below its polar radius of {Metres(radius)} m{units}.");
        }

        var periapsis = (initialOrbit is Tle ? state : initialOrbit).PerigeeRadius();
        return periapsis < radius
            ? $"--orbit: the periapsis of the initial orbit is {Metres(periapsis)} m from the centre of {center.Name}, below its polar radius of {Metres(radius)} m; the trajectory can reach the surface, and the propagation runs through it."
            : null;
    }

    // A distance in the messages of the check: invariant culture, to the millimetre
    private static string Metres(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>The settings of a propagation of the command, read before the kernels are loaded.</summary>
    internal sealed record PropagationSettings(
        IntegratorOptions Integrator,
        ushort Degree,
        bool Drag,
        string AtmosphereName,
        double Mass,
        double Area,
        double DragCoefficient)
    {
        /// <summary>
        /// The integrator without --integrator: RK7(8) at 1e-9, the library's default (choice 12 of #668: Velocity-Verlet at
        /// 1 s before 11.0.0).
        /// </summary>
        internal const string DefaultIntegrator = "rk78";

        /// <summary>
        /// The atmosphere of the Earth without --atmosphere: NRLMSISE-00 at nominal space weather, the library's for an Earth
        /// without a model (#674; the U.S. Standard Atmosphere 1976 before 11.0.0).
        /// </summary>
        internal const string DefaultAtmosphere = "nrlmsise00";

        /// <summary>The drag coefficient without --cd: 2.2, the library's (0.3 before 11.0.0).</summary>
        internal const double DefaultDragCoefficient = 2.2;

        /// <summary>
        /// The atmosphere of the Earth the settings name: none for NRLMSISE-00, so that the Earth takes the library's,
        /// NRLMSISE-00 at nominal space weather (#674), or the U.S. Standard Atmosphere 1976.
        /// </summary>
        internal IAtmosphericModel Atmosphere => AtmosphereName == "standard" ? new EarthStandardAtmosphere() : null;

        internal static PropagationSettings Read(string integrator, bool drag, string atmosphere, string degree, string mass, string area, string cd)
        {
            var integratorName = CliValues.Choice(integrator, "--integrator", "rk78", "vv") ?? DefaultIntegrator;
            var atmosphereName = CliValues.Choice(atmosphere, "--atmosphere", "nrlmsise00", "standard");
            if (atmosphereName != null && !drag)
            {
                // Implementer choice 17 of decision 100: the atmosphere is read by the drag only
                throw new CliInputException("--atmosphere: an atmosphere is read by the drag only; give --drag.");
            }

            var degreeValue = Helpers.EarthGeopotentialDefaultDegree;
            if (degree != null)
            {
                if (!ushort.TryParse(degree.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out degreeValue) ||
                    degreeValue > Helpers.EarthGeopotentialMaximumDegree)
                {
                    throw new CliInputException(
                        $"--degree: the degree of the Earth geopotential is an integer from 0 to {Helpers.EarthGeopotentialMaximumDegree}, the degree of the embedded EGM2008 model; '{degree}' was given.");
                }
            }

            var massValue = CliValues.Quantity(mass, Dimension.Mass, "--mass");
            var areaValue = CliValues.Quantity(area, Dimension.Area, "--area");
            var cdValue = cd == null ? DefaultDragCoefficient : CliValues.Quantity(cd, Dimension.None, "--cd");
            if (massValue <= 0.0)
            {
                throw new CliInputException($"--mass: the mass is above 0 kg, '{mass}' was given.");
            }

            if (areaValue <= 0.0)
            {
                throw new CliInputException($"--area: the area is above 0 m2, '{area}' was given.");
            }

            if (cdValue < 0.0)
            {
                throw new CliInputException($"--cd: the drag coefficient is 0 or above, '{cd}' was given.");
            }
            return new PropagationSettings(
                integratorName == "rk78" ? RK78IntegratorOptions.Default : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) },
                degreeValue, drag, atmosphereName ?? DefaultAtmosphere, massValue, areaValue, cdValue)
            {
                AtmosphereExplicit = atmosphereName != null
            };
        }

        /// <summary>
        /// The centre allows the settings: the drag about the Earth or Mars only, --atmosphere about the Earth only (R29 of
        /// #668, choice 3: Mars keeps its standard atmosphere).
        /// </summary>
        internal void CheckCenter(int centerId)
        {
            if (Drag && centerId != PlanetsAndMoons.Earth.NaifId && centerId != PlanetsAndMoons.Mars.NaifId)
            {
                throw new CliInputException($"--drag: the command has an atmosphere for the Earth and Mars only, the centre is {centerId}.");
            }

            if (AtmosphereExplicit && centerId != PlanetsAndMoons.Earth.NaifId)
            {
                throw new CliInputException($"--atmosphere: the atmosphere chosen is the Earth's, the centre is {centerId}.");
            }
        }

        /// <summary>Whether --atmosphere was given.</summary>
        internal bool AtmosphereExplicit { get; init; }
    }
}
