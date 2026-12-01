// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System.IO;
using System.Linq;
using IO.Astrodynamics.Kernels;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Spacecraft = IO.Astrodynamics.Body.Spacecraft.Spacecraft;

namespace IO.Astrodynamics.Tests;

/// <summary>
/// The internal <see cref="TextKernelDefinitions"/> (#869, step 8b of #850): the frames, relative frames, bodies and instruments a
/// frame or instrument kernel defines, read from its assignments in SPICE's text kernel syntax (Kernel Required Reading,
/// "Text Kernel Specifications"). The references are the kernels the library's writers write, read back to the
/// definitions of <see cref="KernelSetNames"/>, and hand-written kernels of the syntax's forms.
/// </summary>
public class TextKernelDefinitionsTests
{
    public TextKernelDefinitionsTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    /// <summary>
    /// The frame kernel of a spacecraft and those of its instrument, as the writers write them, define what
    /// <see cref="Spacecraft.WriteKernels"/> compares them with, by name: the frames, the frame a TK frame is relative to,
    /// the bodies, the instrument's field-of-view frame, upper-cased.
    /// </summary>
    [Fact]
    public void Read_TheKernelsOfTheWriters_GivesTheirDefinitions()
    {
        var epoch = new TimeSystem.Time(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
        var spacecraft = new Spacecraft(-9430, "Kd9430", 1000.0,
            new KeplerianElements(7000e3, 0.01, 0.5, 0.0, 0.0, 0.0, new IO.Astrodynamics.Body.CelestialBody(PlanetsAndMoons.Earth), epoch, Frames.Frame.ICRF));
        var camera = spacecraft.AddCircularInstrument("Cam", 0.2, Vector3.VectorZ, Vector3.VectorX);
        var directory = Directory.CreateTempSubdirectory("text-kernel-definitions-");
        try
        {
            var frame = new FileInfo(Path.Combine(directory.FullName, "sc.tf"));
            var instrumentFrame = new FileInfo(Path.Combine(directory.FullName, "cam.tf"));
            var instrumentKernel = new FileInfo(Path.Combine(directory.FullName, "cam.ti"));
            spacecraft.Frame.Write(frame);
            camera.WriteFrame(instrumentFrame);
            camera.WriteKernel(instrumentKernel);

            Assert.Equal(new[] { "the body KD9430", "the body KD9430_FRAME", "the frame KD9430_FRAME" },
                TextKernelDefinitions.Read(File.ReadAllText(frame.FullName)).Order(System.StringComparer.Ordinal));
            Assert.Equal(new[] { "the body KD9430_CAM", "the frame KD9430_CAM", "the frame KD9430_CAM relative to KD9430_FRAME" },
                TextKernelDefinitions.Read(File.ReadAllText(instrumentFrame.FullName)).Order(System.StringComparer.Ordinal));
            Assert.Equal(new[] { "an instrument of field-of-view frame KD9430_CAM" },
                TextKernelDefinitions.Read(File.ReadAllText(instrumentKernel.FullName)).Order(System.StringComparer.Ordinal));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>
    /// The syntax: the data sections only, <c>=</c> replacing and <c>+=</c> appending, lists in parentheses separated by
    /// blanks or commas, quoted strings with <c>''</c> for a quote, CR/LF lines, body names trimmed and their blanks
    /// compressed, a frame name upper-cased from <c>FRAME_&lt;name&gt;</c> as from <c>FRAME_&lt;id&gt;_NAME</c>, the frame of
    /// a <c>TKFRAME_&lt;id|name&gt;_RELATIVE</c> by its name when the kernel names its id, by its key otherwise.
    /// </summary>
    [Fact]
    public void Read_TheSyntaxOfATextKernel()
    {
        const string text = "KPL/FK\r\nFRAME_IGNORED = -1\r\n\\begindata\r\n" +
                            "NAIF_BODY_NAME = ( 'old' )\r\nNAIF_BODY_CODE = ( -1 )\r\n" +
                            "NAIF_BODY_NAME = ( '  my   sat ', 'O''Brien' )\r\nNAIF_BODY_CODE = ( -5,-6 )\r\n" +
                            "NAIF_BODY_NAME += 'Third'\r\nNAIF_BODY_CODE += -7\r\n" +
                            "FRAME_my_frame = -5000\r\nFRAME_-5000_NAME = 'MY_FRAME'\r\nFRAME_-5000_CLASS = 3\r\nFRAME_-5000_CENTER = -5\r\n" +
                            "TKFRAME_-5000_ANGLES = ( 0.1 0.2, 0.3 )\r\nTKFRAME_-5000_RELATIVE = 'j2000'\r\nTKFRAME_OTHER_RELATIVE = 'x'\r\nTKFRAME_-77_RELATIVE = 'Y'\r\nINS-5001_FOV_FRAME = 'my_frame'\r\nINS-5001_BORESIGHT = ( 0 0 1 )\r\n" +
                            "SCLK_KERNEL_ID = ( @1957-01-01/00:00:00.0 )\r\n" +
                            "\\begintext\r\nFRAME_AFTER = -2\r\n";

        Assert.Equal(new[]
            {
                "an instrument of field-of-view frame MY_FRAME", "the body MY SAT", "the body O'BRIEN", "the body THIRD",
                "the frame -77 relative to Y", "the frame MY_FRAME", "the frame MY_FRAME relative to J2000", "the frame OTHER relative to X"
            },
            TextKernelDefinitions.Read(text).Order(System.StringComparer.Ordinal));
    }

    /// <summary>
    /// A text that is not a kernel, a kernel of no frame, body or instrument, a data section that stops being assignments
    /// and a string without its closing quote define nothing past the last value read whole.
    /// </summary>
    [Theory]
    [InlineData("Notes, no kernel.")]
    [InlineData("KPL/FK\n\\begindata\n\\begintext\n")]
    [InlineData("KPL/FK\n\\begindata\nSCLK01_N_FIELDS_5 = ( 2 )\n\\begintext\n")]
    [InlineData("KPL/FK\n\\begindata\nNOT AN ASSIGNMENT\nFRAME_-5_NAME = 'X'\n")]
    [InlineData("KPL/FK\n\\begindata\nFRAME_-5_NAME = 'UNTERMINATED")]
    public void Read_DefinesNothingWithoutAssignments(string text)
    {
        Assert.Empty(TextKernelDefinitions.Read(text));
    }

    /// <summary>
    /// A value of the wrong kind (a number for a name, a string or a real for a code), and the codes and names left
    /// without their pair, define nothing.
    /// </summary>
    [Fact]
    public void Read_ValuesOfTheWrongKind_DefineNothing()
    {
        const string text = "\\begindata\nFRAME_-5_NAME = 5\nFRAME_-5_CENTER = 'X'\nFRAME_-6_CENTER = 1.5\nFRAME_X = 'Y'\nFRAME_ = -3\n" +
                            "NAIF_BODY_NAME = ( 'A', 3, 'C' )\nNAIF_BODY_CODE = ( 'B', -2 )\nINS-9_FOV_FRAME = 4\nTKFRAME_-5_RELATIVE = 3\n";

        Assert.Equal(new[] { "an instrument of no field-of-view frame" }, TextKernelDefinitions.Read(text));
    }
}
