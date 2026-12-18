using System;
using IO.Astrodynamics.Frames;

namespace IO.Astrodynamics.CLI.Cli;

/// <summary>
/// The Earth orientation parameters of a command (#994): the IERS <c>finals2000A</c> file of <c>--eop</c>, or else that of
/// the environment variable <c>ASTRO_EOP</c>, as the kernels are given by <c>-K</c> and <c>ASTRO_KERNELS</c>
/// (<see cref="CliKernels"/>). Read by <see cref="IersEarthOrientationParameters.Load"/> and set as the parameters of the
/// process (<see cref="Configuration.SetEarthOrientationParameters"/>): the body-fixed frame of the Earth is then the ITRS
/// of the file; without a file it is SPICE's ITRF93, as before. A frame named on the command line (<c>--frame ITRF93</c>)
/// stays the frame of that name.
/// </summary>
internal static class CliEarthOrientation
{
    /// <summary>The environment variable of the Earth orientation parameters, the default of <c>--eop</c>.</summary>
    internal const string EnvironmentVariable = "ASTRO_EOP";

    /// <summary>
    /// The file of the command and the source that gives it, <c>--eop</c> or <see cref="EnvironmentVariable"/>, or a null
    /// path when neither gives one (a blank value gives none).
    /// </summary>
    internal static (string Path, string Source) File(string option)
    {
        if (!string.IsNullOrWhiteSpace(option))
        {
            return (option.Trim(), "--eop");
        }

        var environment = Environment.GetEnvironmentVariable(EnvironmentVariable);
        return string.IsNullOrWhiteSpace(environment) ? (null, null) : (environment.Trim(), EnvironmentVariable);
    }

    /// <summary>
    /// Sets the Earth orientation parameters of the process to those of the file of the command, or clears them when no
    /// file is given; <see cref="CliInputException"/> (exit code 2) for a file that does not exist and for one that does
    /// not hold a series of the format, naming its source and the file.
    /// </summary>
    internal static void Set(string option)
    {
        var (path, source) = File(option);
        if (path == null)
        {
            Clear();
            return;
        }

        if (!System.IO.File.Exists(path))
        {
            throw new CliInputException($"{source}: the Earth orientation parameters file {path} does not exist.");
        }

        IersEarthOrientationParameters parameters;
        try
        {
            parameters = IersEarthOrientationParameters.Load(path);
        }
        catch (FormatException e)
        {
            throw new CliInputException($"{source}: {path} is not an IERS finals2000A file of Earth orientation parameters: {e.Message}", e);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            // A file that exists but cannot be read (a directory, no permission, locked): an input error too
            throw new CliInputException($"{source}: the Earth orientation parameters file {path} cannot be read: {e.Message}", e);
        }

        Configuration.Instance.SetEarthOrientationParameters(parameters);
    }

    /// <summary>
    /// Clears the Earth orientation parameters of the process, back to SPICE's ITRF93: at the start and at the end of each
    /// run (<see cref="Program.Run"/>), so that the file of one run never reaches another run of the process.
    /// </summary>
    internal static void Clear() => Configuration.Instance.SetEarthOrientationParameters(null);
}
