using Cocona;

namespace IO.Astrodynamics.CLI.Commands.Parameters;

/// <summary>The kernels of a command (R29 of #668): <c>-K</c>, after those of <c>ASTRO_KERNELS</c>.</summary>
public sealed class KernelOptions : ICommandParameterSet
{
    [Option("kernels", ['K'], ValueName = "path",
        Description = "A kernel, a meta-kernel or a directory of kernels; repeatable, loaded in order after the paths of the environment variable ASTRO_KERNELS (separated by the path separator of the platform)")]
    [HasDefaultValue]
    public string[] Kernels { get; set; }
}

/// <summary>
/// The Earth orientation parameters of a command that reads the Earth's body-fixed frame (#994): <c>--eop</c>, or the file
/// of <c>ASTRO_EOP</c>; none, SPICE's ITRF93.
/// </summary>
public sealed class EarthOrientationOptions : ICommandParameterSet
{
    [Option("eop", ValueName = "file",
        Description = "An IERS finals2000A file of Earth orientation parameters (finals2000A.all, .data or .daily): the body-fixed frame of the Earth becomes the ITRS of its parameters instead of SPICE's ITRF93; the file of the environment variable ASTRO_EOP by default")]
    [HasDefaultValue]
    public string Eop { get; set; }
}

/// <summary>
/// The descriptions of <c>--format</c>, declared on each command with the noun of what it writes (#1036, choice C1 of the
/// design of the machine output, decided by S. Guillet, 2026-12-20): text, csv and json on every command.
/// </summary>
internal static class FormatDescriptions
{
    private const string Csv = "csv, a header of field names with their unit, then one row per ";

    /// <summary>The <c>--format</c> of <c>ephemeris</c>.</summary>
    internal const string States =
        "Output format: text (default), one line per state with its units; " + Csv + "state; json, an array of states, one object per state";

    /// <summary>The <c>--format</c> of <c>orientation</c>.</summary>
    internal const string Orientations =
        "Output format: text (default), one line per orientation with its units; " + Csv + "orientation; json, an array of orientations, one object per orientation";

    /// <summary>The <c>--format</c> of the window searches, whose text writes a line when no window is found (#1035).</summary>
    internal const string Windows =
        "Output format: text (default), one line per window, or one line that says that none is found; " + Csv +
        "window; json, an array of windows, one object per window, [] when none is found";

    /// <summary>The <c>--format</c> of <c>propagate</c>, which names what it wrote (#1037).</summary>
    internal const string Propagation =
        "Output format: text (default), one line per field of what was written, with its units, then the option that loads it; csv, a header of field names with their unit, then one row; json, one object of the same fields, the paths absolute";

    /// <summary>The <c>--format</c> of <c>time-converter</c> (#1041).</summary>
    internal const string Epoch =
        "Output format: text (default), the epoch in the form of --as; csv, a header of field names, then one row of the scale and every form; json, one object of the same fields, null for a form that cannot state the instant";

    /// <summary>The <c>--format</c> of a command that writes one record.</summary>
    internal const string Record =
        "Output format: text (default), the record with its units; csv, a header of field names with their unit, then one row; json, one object of the same fields";
}

/// <summary>The trace of the errors of a command.</summary>
public sealed class VerboseOptions : ICommandParameterSet
{
    [Option("verbose", Description = "Write the trace of an error after its message")]
    [HasDefaultValue]
    public bool Verbose { get; set; }
}

/// <summary>The scale of the epochs a command writes.</summary>
public sealed class TimeScaleOptions : ICommandParameterSet
{
    [Option("time-scale", ValueName = "tdb|tt|tai|utc|gps",
        Description = "Scale of the epochs written: the scale of the input epoch by default (that of --begin for a window)")]
    [HasDefaultValue]
    public string TimeScale { get; set; }
}

/// <summary>The window and the step of a command.</summary>
public sealed class WindowOptions : ICommandParameterSet
{
    [Option("begin", ValueName = "epoch", Description = "Start of the window: " + EpochOptions.Forms)]
    public string Begin { get; set; }

    [Option("end", ValueName = "epoch", Description = "End of the window, in the same forms")]
    public string End { get; set; }

    [Option("step", ValueName = "step", Description = "Step: [d.]hh:mm:ss[.f], or a number and s, min, h or d (60s, 12h)")]
    public string Step { get; set; }
}

/// <summary>
/// The bound on the rows of a command that writes one row per step of a window (#1043, decided by S. Guillet, 2026-12-20):
/// <c>ephemeris</c> and <c>orientation</c>.
/// </summary>
public sealed class RowLimitOptions : ICommandParameterSet
{
    [Option("max-rows", ValueName = "n|none",
        Description = "Most rows the command writes, counted from the window and the step before any kernel is read: a positive integer, or none for no limit; a window of more rows is refused")]
    [HasDefaultValue]
    public string MaxRows { get; set; } = Cli.CliRows.DefaultMaximumText;
}

/// <summary>The window of a propagation and the step of the kernels it writes, 60 s by default (#955, C10).</summary>
public sealed class PropagationWindowOptions : ICommandParameterSet
{
    [Option("begin", ValueName = "epoch", Description = "Start of the propagation: " + EpochOptions.Forms)]
    public string Begin { get; set; }

    [Option("end", ValueName = "epoch", Description = "End of the propagation, in the same forms")]
    public string End { get; set; }

    [Option("step", ValueName = "step", Description = "Step of the SPK and the CK written: [d.]hh:mm:ss[.f], or a number and s, min, h or d")]
    [HasDefaultValue]
    public string Step { get; set; } = "60s";
}

/// <summary>The epoch of a command.</summary>
public sealed class EpochOptions : ICommandParameterSet
{
    internal const string Forms =
        "an ISO 8601 date or a day of year with an optional time, then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-001T21:00:00 UTC), seconds from J2000 with an optional tag, TDB without one (144521.0 UTC), or a Julian date then a tag (2460310.5 JD UTC); the tags are UTC, TT, TDT, TDB, TAI and GPS, and a date or a Julian date without Z, an offset or a tag is refused";

    [Option("epoch", ValueName = "epoch", Description = "Epoch: " + Forms)]
    public string Epoch { get; set; }
}

/// <summary>The aberration correction of a command.</summary>
public sealed class AberrationOptions : ICommandParameterSet
{
    [Option("aberration", ValueName = "correction",
        Description = "Aberration correction: NONE, LT, LT+S, CN, CN+S, XLT, XLT+S, XCN or XCN+S, in any case")]
    [HasDefaultValue]
    public string Aberration { get; set; } = "NONE";
}
