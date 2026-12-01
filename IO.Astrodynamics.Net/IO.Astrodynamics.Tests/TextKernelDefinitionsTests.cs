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
/// The internal <see cref="TextKernelDefinitions"/> (#869, step 8b of #850): the frames, centres, bodies and instruments a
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
    /// <see cref="Spacecraft.WriteKernels"/> compares them with: the frames, their centre, the bodies, the instrument and
    /// its field-of-view frame, upper-cased.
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

            Assert.Equal(new[] { "body KD9430 = -9430", "body KD9430_FRAME = -9430000", "centre of the frame -9430000 = -9430", "frame KD9430_FRAME = -9430000" },
                TextKernelDefinitions.Read(File.ReadAllText(frame.FullName)).Order(System.StringComparer.Ordinal));
            Assert.Equal(new[] { "body KD9430_CAM = -9430001", "centre of the frame -9430001 = -9430", "frame KD9430_CAM = -9430001" },
                TextKernelDefinitions.Read(File.ReadAllText(instrumentFrame.FullName)).Order(System.StringComparer.Ordinal));
            Assert.Equal(new[] { "field-of-view frame of the instrument -9430001 = KD9430_CAM", "instrument -9430001" },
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
    /// compressed, a frame name upper-cased from <c>FRAME_&lt;name&gt;</c> as from <c>FRAME_&lt;id&gt;_NAME</c>.
    /// </summary>
    [Fact]
    public void Read_TheSyntaxOfATextKernel()
    {
        const string text = "KPL/FK\r\nFRAME_IGNORED = -1\r\n\\begindata\r\n" +
                            "NAIF_BODY_NAME = ( 'old' )\r\nNAIF_BODY_CODE = ( -1 )\r\n" +
                            "NAIF_BODY_NAME = ( '  my   sat ', 'O''Brien' )\r\nNAIF_BODY_CODE = ( -5,-6 )\r\n" +
                            "NAIF_BODY_NAME += 'Third'\r\nNAIF_BODY_CODE += -7\r\n" +
                            "FRAME_my_frame = -5000\r\nFRAME_-5000_NAME = 'MY_FRAME'\r\nFRAME_-5000_CLASS = 3\r\nFRAME_-5000_CENTER = -5\r\n" +
                            "TKFRAME_-5000_ANGLES = ( 0.1 0.2, 0.3 )\r\nINS-5001_FOV_FRAME = 'my_frame'\r\nINS-5001_BORESIGHT = ( 0 0 1 )\r\n" +
                            "SCLK_KERNEL_ID = ( @1957-01-01/00:00:00.0 )\r\n" +
                            "\\begintext\r\nFRAME_AFTER = -2\r\n";

        Assert.Equal(new[]
            {
                "body MY SAT = -5", "body O'BRIEN = -6", "body THIRD = -7", "centre of the frame -5000 = -5",
                "field-of-view frame of the instrument -5001 = MY_FRAME", "frame MY_FRAME = -5000", "instrument -5001"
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
                            "NAIF_BODY_NAME = ( 'A', 3, 'C' )\nNAIF_BODY_CODE = ( 'B', -2 )\nINS-9_FOV_FRAME = 4\n";

        Assert.Equal(new[] { "instrument -9" }, TextKernelDefinitions.Read(text));
    }
}
