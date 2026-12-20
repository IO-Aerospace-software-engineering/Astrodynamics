using Cocona;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.CLI.Cli;
using IO.Astrodynamics.CLI.Commands.Parameters;

namespace IO.Astrodynamics.CLI.Commands;

[CliHelp.HideCatchAllArgument]
public class BodyInformationCommand
{
    [Command("celestial-body-info", Description = "The information of a celestial body: identifier, name, type, mass, GM, fixed frame, radii, flattening, J2 to J4")]
    public int GetInformations(
        [Argument("body", Description = "Celestial body: " + EphemerisCommand.ObjectDescription)]
        string body,
        KernelOptions kernels,
        EarthOrientationOptions earthOrientation,
        VerboseOptions verbose,
        [Option("format", ValueName = CliOutput.FormatValues, Description = FormatDescriptions.Record)]
        string format = null,
        [Argument(CliValues.Unexpected, Description = "Nothing: a value with spaces is quoted, everything but the objects is an option")]
        string[] unexpected = null)
    {
        return CliContext.Execute(verbose.Verbose, () =>
        {
            CliValues.NoMore(unexpected);
            var outputFormat = CliOutput.Format(format);
            CliEarthOrientation.Set(earthOrientation.Eop);
            CliKernels.Load(kernels.Kernels);
            var celestialBody = Helpers.CreateCelestialBody(CliValues.Object(body, "body"), body, "body");
            // The text is the library's, whose titles carry the units (#1039 decision 2); csv and json its fields and its type (#1038)
            CliOutput.WriteRecord(CliContext.Out, outputFormat, CliOutput.Body, celestialBody, celestialBody.ToString());
        });
    }
}
