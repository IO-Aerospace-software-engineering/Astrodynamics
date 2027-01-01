using Cocona;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.CLI.Cli;
using IO.Astrodynamics.CLI.Commands.Parameters;

namespace IO.Astrodynamics.CLI.Commands;

[CliHelp.HideCatchAllArgument]
public class OrbitalParametersConverterCommand
{
    [Command("orbital-parameters-converter", Description = "Converts an orbit to a state vector, Keplerian or equinoctial elements, at an epoch and in a frame")]
    public int Converter(
        [Option("as", ValueName = "state|keplerian|equinoctial", Description = "Kind of the orbit written: state, keplerian or equinoctial")]
        string @as,
        OrbitOptions orbit,
        KernelOptions kernels,
        TimeScaleOptions timeScale,
        VerboseOptions verbose,
        [Option("format", ValueName = CliOutput.FormatValues, Description = FormatDescriptions.Record)]
        string format = null,
        [Option("target-epoch", ValueName = "epoch", Description = "Epoch of the orbit written, by the two-body motion (SGP4 for a TLE): the epoch of the orbit given by default")]
        string targetEpoch = null,
        [Option("target-frame", ValueName = "frame", Description = "Frame of the orbit written: ICRF (or GCRF, the same axes) or a frame of the library or of the loaded kernels")]
        string targetFrame = "ICRF",
        [Argument(CliValues.Unexpected, Description = "Nothing: a value with spaces is quoted, everything but the objects is an option")]
        string[] unexpected = null)
    {
        return CliContext.Execute(verbose.Verbose, () =>
        {
            CliValues.NoMore(unexpected);
            var outputFormat = CliOutput.Format(format);
            var kind = CliValues.Choice(@as, "--as", "state", "keplerian", "equinoctial");
            CliOrbit.Kind(orbit);
            var outputEpoch = targetEpoch == null ? (TimeSystem.Time?)null : CliValues.Epoch(targetEpoch, "--target-epoch");

            CliKernels.Load(kernels.Kernels);
            var outputFrame = CliValues.Frame(targetFrame, "--target-frame");
            // Every orbit but a TLE is moved and converted through its elements about its centre, which need its GM (#863)
            var input = CliOrbit.Read(orbit, id => Helpers.RequireGravitationalParameter(Helpers.CreateCelestialBody(id, orbit.Center, "--center"),
                orbit.Center, "the conversion of the orbit (its two-body motion and its elements)", "--center",
                "Give a --center with a GM, or load a GM kernel such as gm_de440.tpc."));

            // At the epoch and in the frame asked, then of the kind asked, labelled in the scale of the epoch written
            var epoch = outputEpoch ?? input.Epoch;
            var converted = input.AtEpoch(epoch).ToFrame(outputFrame);
            converted = CliTime.Relabel(converted, CliValues.TimeScale(timeScale.TimeScale, epoch.Scale));
            OrbitalParameters.OrbitalParameters result = kind switch
            {
                "keplerian" => converted.ToKeplerianElements(),
                "equinoctial" => converted.ToEquinoctial(),
                _ => converted.ToStateVector()
            };

            CliOutput.WriteRecord(CliContext.Out, outputFormat, CliOutput.Orbit(kind), result);
        });
    }
}
