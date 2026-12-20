using System.Collections.Generic;
using System.Linq;
using Cocona;
using IO.Astrodynamics.CLI.Cli;
using IO.Astrodynamics.CLI.Commands.Parameters;
using IO.Astrodynamics.OrbitalParameters;

namespace IO.Astrodynamics.CLI.Commands;

[CliHelp.HideCatchAllArgument]
public class OrientationCommand
{
    [Command("orientation", Description = "The orientations of a celestial body or a spacecraft relative to a frame over a window: the rotation from the frame and the angular velocity")]
    public int Orientation(
        [Argument("object", Description = "Celestial body, or spacecraft read from its CK: " + EphemerisCommand.ObjectDescription)]
        string @object,
        KernelOptions kernels,
        EarthOrientationOptions earthOrientation,
        WindowOptions window,
        RowLimitOptions rows,
        TimeScaleOptions timeScale,
        OutputOptions output,
        [Option("frame", ValueName = "frame", Description = "Reference frame: ICRF (written J2000) or a frame of the library or of the loaded kernels")]
        string frame = "ICRF",
        [Argument(CliValues.Unexpected, Description = "Nothing: a value with spaces is quoted, everything but the objects is an option")]
        string[] unexpected = null)
    {
        return CliContext.Execute(output.Verbose, () =>
        {
            CliValues.NoMore(unexpected);
            var format = CliOutput.Format(output.Format, tabular: true);
            var searchWindow = CliValues.Window(window.Begin, window.End);
            var step = CliValues.Step(window.Step, "--step");
            var maximumRows = CliRows.Maximum(rows.MaxRows);
            var scale = CliValues.TimeScale(timeScale.TimeScale, searchWindow.StartDate.Scale);

            // The rows counted before the Earth orientation parameters and the kernels are read (#1043)
            CliRows.Require(searchWindow, step, maximumRows);
            CliEarthOrientation.Set(earthOrientation.Eop);

            CliKernels.Load(kernels.Kernels);
            var objectId = CliValues.Object(@object, "object");
            var referenceFrame = CliValues.Frame(frame, "--frame");
            var orientationAt = Helpers.CreateOrientationReader(objectId, @object, referenceFrame);

            // The epochs of the reads: start + i·step within the window, in the scale of its start (#563), the points of
            // Window.Sample (decision 9 of #668), the rows written as they are read, in batches (#1043)
            var orientations = CliRows.InBatches(searchWindow.Sample(step).Select(epoch => CliTime.Relabel(orientationAt(epoch), scale)));

            if (format == OutputFormat.Csv)
            {
                CliOutput.WriteCsv(CliContext.Out, CliOutput.OrientationHeader, orientations.Select(CliOutput.Orientation));
                return;
            }

            foreach (var orientation in orientations)
            {
                CliContext.Out.WriteLine(CliOutput.OrientationText(orientation));
            }
        });
    }
}
