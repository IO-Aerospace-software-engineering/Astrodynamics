using Cocona;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.CLI.Cli;
using IO.Astrodynamics.CLI.Commands.Parameters;

namespace IO.Astrodynamics.CLI.Commands;

[CliHelp.HideCatchAllArgument]
public class BodyInformationCommand
{
    [Command("celestial-body-info", Description = "The information of a celestial body: identifier, name, mass, GM, fixed frame, radii, flattening, J2 to J4")]
    public int GetInformations(
        [Argument("body", Description = "Celestial body: " + EphemerisCommand.ObjectDescription)]
        string body,
        KernelOptions kernels,
        EarthOrientationOptions earthOrientation,
        OutputOptions output,
        [Argument(CliValues.Unexpected, Description = "Nothing: a value with spaces is quoted, everything but the objects is an option")]
        string[] unexpected = null)
    {
        return CliContext.Execute(output.Verbose, () =>
        {
            CliValues.NoMore(unexpected);
            var format = CliOutput.Format(output.Format, tabular: false);
            CliEarthOrientation.Set(earthOrientation.Eop);
            CliKernels.Load(kernels.Kernels);
            var celestialBody = Helpers.CreateCelestialBody(CliValues.Object(body, "body"), body, "body");
            EphemerisCommand.Write(format, celestialBody.ToString(), CliOutput.Body(celestialBody));
        });
    }
}
