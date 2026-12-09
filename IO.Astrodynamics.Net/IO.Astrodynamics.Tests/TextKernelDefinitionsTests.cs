// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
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

    /// <summary>
    /// The codes of the kernels the writers write (#873): the frame kernel of a spacecraft its frame with its id
    /// (<c>FRAME_KD9430_FRAME = -9430000</c>, <c>FRAME_-9430000_NAME</c>) and its two bodies with their codes
    /// (<c>NAIF_BODY_NAME</c>, <c>NAIF_BODY_CODE</c>), that of its instrument the frame and the body of the instrument's
    /// id, its instrument kernel the id with its field-of-view frame; the values of the kernels' text.
    /// </summary>
    [Fact]
    public void ReadCodes_TheKernelsOfTheWriters_GivesTheirCodes()
    {
        var epoch = new TimeSystem.Time(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
        var spacecraft = new Spacecraft(-9430, "Kd9430", 1000.0,
            new KeplerianElements(7000e3, 0.01, 0.5, 0.0, 0.0, 0.0, new IO.Astrodynamics.Body.CelestialBody(PlanetsAndMoons.Earth), epoch, Frames.Frame.ICRF));
        var camera = spacecraft.AddCircularInstrument("Cam", 0.2, Vector3.VectorZ, Vector3.VectorX);
        var directory = Directory.CreateTempSubdirectory("text-kernel-codes-");
        try
        {
            var frame = new FileInfo(Path.Combine(directory.FullName, "sc.tf"));
            var instrumentFrame = new FileInfo(Path.Combine(directory.FullName, "cam.tf"));
            var instrumentKernel = new FileInfo(Path.Combine(directory.FullName, "cam.ti"));
            spacecraft.Frame.Write(frame);
            camera.WriteFrame(instrumentFrame);
            camera.WriteKernel(instrumentKernel);

            var codes = TextKernelDefinitions.ReadCodes(File.ReadAllText(frame.FullName));
            Assert.Equal(new[] { ("KD9430_FRAME", -9430000) }, codes.Frames);
            Assert.Equal(new[] { ("KD9430", -9430), ("KD9430_FRAME", -9430000) }, codes.Bodies.Order());
            Assert.Empty(codes.Instruments);

            codes = TextKernelDefinitions.ReadCodes(File.ReadAllText(instrumentFrame.FullName));
            Assert.Equal(new[] { ("KD9430_CAM", -9430001) }, codes.Frames);
            Assert.Equal(new[] { ("KD9430_CAM", -9430001) }, codes.Bodies);
            Assert.Empty(codes.Instruments);

            codes = TextKernelDefinitions.ReadCodes(File.ReadAllText(instrumentKernel.FullName));
            Assert.Empty(codes.Frames);
            Assert.Empty(codes.Bodies);
            Assert.Equal(new (int, string)[] { (-9430001, "KD9430_CAM") }, codes.Instruments);
            Assert.Empty(codes.Clocks);

            // The clock kernel assigns the SCLK variables of 9430, the negative of the NAIF id (#916); the others none
            var clock = new FileInfo(Path.Combine(directory.FullName, "sc.tsc"));
            spacecraft.Clock.Write(clock);
            codes = TextKernelDefinitions.ReadCodes(File.ReadAllText(clock.FullName));
            Assert.Equal(new[] { -9430 }, codes.Clocks);
            Assert.Empty(codes.Frames);
            Assert.Empty(codes.Bodies);
            Assert.Empty(TextKernelDefinitions.ReadCodes(File.ReadAllText(frame.FullName)).Clocks);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>
    /// The syntax of the codes (#873): a frame of both forms one, a body name compressed and upper-cased, the pairs by
    /// position after <c>=</c> and <c>+=</c>, an instrument without a field-of-view frame, a code written as a real
    /// (<c>-7.0</c>, <c>-8D0</c>, <c>-1.5</c>) rounded to the nearest integer as SPICE reads an integer variable
    /// (<see cref="ReadCodes_TheCodesOfARealAndAFileWithANulByte_AsSpiceReadsThem"/>); a code outside an
    /// <see cref="int"/>, a string for a code and a variable keyed by a frame id (a dynamic frame's
    /// <c>FRAME_&lt;id&gt;_PRI_OBSERVER</c>) define nothing.
    /// </summary>
    [Fact]
    public void ReadCodes_TheSyntaxOfATextKernel()
    {
        const string text = "\\begindata\r\nNAIF_BODY_NAME = ( '  my   sat ', 'O''Brien' )\r\nNAIF_BODY_CODE = ( -5,-6 )\r\n" +
                            "NAIF_BODY_NAME += ( 'Real', 'Exponent', 'Half', 'Huge', 'Text' )\nNAIF_BODY_CODE += ( -7.0 -8D0 -1.5 -3000000000 'x' )\n" +
                            "FRAME_my_frame = -5000\nFRAME_-5000_NAME = ' my_frame'\nFRAME_-5000_PRI_OBSERVER = 399\nFRAME_-5000_CLASS = 5\n" +
                            "INS-5001_BORESIGHT = ( 0 0 1 )\nINS-5002_FOV_FRAME = 'my_frame'\n\\begintext\n";

        var codes = TextKernelDefinitions.ReadCodes(text);

        Assert.Equal(new[] { ("MY_FRAME", -5000) }, codes.Frames);
        Assert.Equal(new[] { ("EXPONENT", -8), ("HALF", -2), ("MY SAT", -5), ("O'BRIEN", -6), ("REAL", -7) }, codes.Bodies.Order());
        Assert.Equal(new (int, string)[] { (-5002, "MY_FRAME"), (-5001, null) }, codes.Instruments.Order());
        Assert.Empty(codes.Clocks);
    }

    /// <summary>
    /// The clocks of a text kernel (#916): each spacecraft whose SCLK variables it assigns, keyed by the negative of its
    /// NAIF id (SCLK Required Reading, "The SCLK Kernel File": <c>SCLK_DATA_TYPE_77</c>, <c>SCLK01_COEFFICIENTS_77</c> for
    /// the spacecraft -77), after <c>=</c> or <c>+=</c>; <c>SCLK_KERNEL_ID</c>, of no spacecraft, a variable outside the
    /// data, a suffix outside an <see cref="int"/> and one of a leading zero, which SPICE never writes, define none.
    /// </summary>
    [Fact]
    public void ReadCodes_TheClocksOfATextKernel()
    {
        const string text = "SCLK_DATA_TYPE_5 = ( 1 )\n\\begindata\nSCLK_KERNEL_ID = ( @2000-01-01 )\nSCLK_DATA_TYPE_82 = ( 1 )\n" +
                            "SCLK01_COEFFICIENTS_77 += ( 0 0 1 )\nSCLK_PARTITION_START_77 = ( 0 )\nSCLK01_MODULI_3000000000 = ( 1 )\nSCLK_DATA_TYPE_09455 = ( 1 )\n\\begintext\n";

        Assert.Equal(new[] { -82, -77 }, TextKernelDefinitions.ReadCodes(text).Clocks);
    }

    /// <summary>
    /// The codes of reals and of a file holding a NUL byte against SPICE (#873): a text kernel whose codes are reals
    /// (<c>-873.6</c>, <c>-872.5</c>, <c>871.5</c>, <c>-8.74D2</c>) and whose last byte is NUL, loaded, gives by
    /// <c>bodn2c_c</c> the codes that <see cref="DirectoryTextKernels.Read"/> and <see cref="TextKernelDefinitions.ReadCodes"/>
    /// read from it.
    /// </summary>
    [Fact]
    public void ReadCodes_TheCodesOfARealAndAFileWithANulByte_AsSpiceReadsThem()
    {
        var directory = Directory.CreateTempSubdirectory("read-codes-spice-");
        var file = new FileInfo(Path.Combine(directory.FullName, "reals.tf"));
        File.WriteAllText(file.FullName, "KPL/FK\n\\begindata\nNAIF_BODY_NAME += ( 'TKD873A', 'TKD873B', 'TKD873C', 'TKD873D' )\n" +
                                         "NAIF_BODY_CODE += ( -873.6, -872.5, 871.5, -8.74D2 )\n\\begintext\n\0");
        try
        {
            var read = DirectoryTextKernels.Read(directory, []);
            var bodies = TextKernelDefinitions.ReadCodes(Assert.Single(read).Text).Bodies;

            SpiceApi.Instance.LoadKernels(file);
            try
            {
                foreach (var name in new[] { "TKD873A", "TKD873B", "TKD873C", "TKD873D" })
                {
                    Assert.True(SpiceApi.Instance.TryGetNaifId(name, out int code), name);
                    Assert.Contains((name, code), bodies);
                }
            }
            finally
            {
                SpiceApi.Instance.UnloadKernels(file);
            }

            Assert.Equal(4, bodies.Count);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>
    /// The text kernels a load of a directory reads (#873): every file of the directory and of its subdirectories, a text
    /// kernel with its <c>KPL/</c> header or a <c>\begindata</c> marker, a NUL byte read as any other character, but the
    /// files excepted, the files SPICE reads as binary kernels by their ID word (<c>DAF/</c>, <c>DAS/</c>, <c>NAIF/DAF</c>,
    /// <c>NAIF/DAS</c>), even of text, and the files <see cref="SpiceApi.LoadKernels(FileSystemInfo)"/> does not hand to
    /// SPICE (no <c>KPL/</c> and no <c>\begindata</c>, an empty file); the paths in ordinal order; a missing directory none.
    /// </summary>
    [Fact]
    public void DirectoryTextKernels_ReadsTheTextKernelsOfTheTree()
    {
        var directory = Directory.CreateTempSubdirectory("directory-text-kernels-");
        try
        {
            string Write(string name, string text)
            {
                string path = Path.Combine(directory.FullName, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text);
                return path;
            }

            const string data = "\\begindata\nNAIF_BODY_NAME += 'X'\nNAIF_BODY_CODE += -1\n";
            var kpl = Write("b.tf", "KPL/FK\n" + data);
            var bare = Write(Path.Combine("sub", "deeper", "a.txt"), data);
            var excepted = Write("c.tf", "KPL/FK\n" + data);
            Write("daf.bsp", "DAF/SPK " + data);
            Write("das.bds", "DAS/DSK " + data);
            Write("naifdaf.bc", "NAIF/DAF" + data);
            Write("naifdas.bes", "NAIF/DAS" + data);
            var nul = Write("nul.tf", "KPL/FK\n" + data + "\\begintext\n\0");
            Write("empty.tf", "");
            Write("readme.txt", "NAIF_BODY_NAME += 'Y'\nNAIF_BODY_CODE += -2\n");

            var read = DirectoryTextKernels.Read(directory, [new FileInfo(excepted)]);

            Assert.Equal(new[] { kpl, bare, nul }.Order(StringComparer.Ordinal), read.Select(x => x.Path));
            Assert.All(read, x => Assert.Equal(new[] { ("X", -1) }, TextKernelDefinitions.ReadCodes(x.Text).Bodies));
            Assert.Empty(DirectoryTextKernels.Read(new DirectoryInfo(Path.Combine(directory.FullName, "missing")), []));
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
