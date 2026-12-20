using System.Diagnostics;
using System.IO.Pipes;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.CLI.Cli;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.CLI.Tests;

/// <summary>
/// The rows of <c>ephemeris</c> and <c>orientation</c> (#1043, decided by S. Guillet, 2026-12-20): counted from the window
/// and the step before any kernel is read, refused above <c>--max-rows</c> (1000000 by default, <c>none</c> no limit), and
/// written as they are read, each row bit for bit the one of the library's read of the whole window.
/// </summary>
public class RowLimitTests
{
    private const string NewLine = "\n";

    // A path that does not exist: a command that passes the count fails on its kernels, exit code 3, without any read
    private const string NoKernels = "Data/no-such-kernels";

    private static string[] Ephemeris(string kernels, string begin, string end, string step, params string[] options) =>
        ["ephemeris", "301", "399", "-K", kernels, "--begin", begin, "--end", end, "--step", step, .. options];

    private static string[] Orientation(string kernels, string begin, string end, string step, params string[] options) =>
        ["orientation", "399", "-K", kernels, "--begin", begin, "--end", end, "--step", step, .. options];

    // One million seconds from 2023-01-01T00:00:00 TDB: 1000001 rows at 1 s
    private const string Begin = "2023-01-01T00:00:00 TDB";
    private const string EndOfAMillionSeconds = "2023-01-12T13:46:40 TDB";
    private const string EndOfAMillionRows = "2023-01-12T13:46:39 TDB";

    private static string Refusal(long count, string begin, string end, string step, long limit) =>
        $"Error: --step: {count} rows from {begin} to {end} at {step} s, above the limit of {limit}: give a larger step or --max-rows <n> or --max-rows none.{Environment.NewLine}";

    public static TheoryData<string, string, string> Windows => new()
    {
        // A grid that ends on the end, and one that does not
        { "2023-01-01T00:00:00 TDB", "2023-01-02T00:00:00 TDB", "60s" },
        { "2023-01-01T00:00:00 TDB", "2023-01-02T00:00:00 TDB", "7s" },
        { "2023-01-01T00:00:00 TDB", "2023-01-01T00:00:01 TDB", "00:00:00.0000003" },
        // A window of zero length, and a step longer than the window
        { "2023-01-01T00:00:00 TDB", "2023-01-01T00:00:00 TDB", "1s" },
        { "2023-01-01T00:00:00 TDB", "2023-01-01T00:00:10 TDB", "1d" },
        // A UTC window across the leap second of 2016-12-31, sampled in the UTC calendar: ending on the grid, after it, and
        // inside the leap second
        { "2016-12-31T23:59:00Z", "2017-01-01T00:01:00Z", "1s" },
        { "2016-12-31T23:59:00Z", "2017-01-01T00:01:00Z", "0.3s" },
        { "2016-12-31T23:00:00Z", "2017-01-01T01:00:00Z", "1h" },
        { "2016-12-31T23:59:59Z", "2016-12-31T23:59:60.5Z", "0.25s" },
        { "2016-12-31T23:59:59.75Z", "2017-01-01T00:00:00Z", "0.25s" },
        // Ends of two scales: a TDB start and a UTC end, a UTC start and a TDB end
        { "2016-12-31T23:59:00 TDB", "2017-01-01T00:01:00Z", "1s" },
        { "2016-12-31T23:59:00Z", "2017-01-01T00:01:00 TDB", "1.7s" },
        // A TT and a TAI window
        { "2024-01-01T00:00:00 TT", "2024-01-03T00:00:00 TT", "13s" },
        { "2024-01-01T00:00:00 TAI", "2024-01-01T00:10:00 TAI", "00:00:00.0010000" }
    };

    /// <summary>The count is the number of points of <see cref="Window.Sample"/>, the epochs the commands read.</summary>
    [Theory]
    [MemberData(nameof(Windows))]
    public void TheCount_IsTheNumberOfPointsTheCommandsRead(string begin, string end, string step)
    {
        var window = new Window(Helpers.ConvertDateTimeInput(begin), Helpers.ConvertDateTimeInput(end));
        var span = CliValues.Step(step, "--step");
        Assert.Equal(window.Sample(span).LongCount(), CliRows.Count(window, span));
    }

    /// <summary>The count of the issue's reproduction: a year at 1 s, its end on the grid.</summary>
    [Fact]
    public void TheCount_OfAYearAtOneSecond()
    {
        var window = new Window(Time.Parse("2024-01-01T00:00:00Z"), Time.Parse("2025-01-01T00:00:00Z"));
        Assert.Equal(366L * 86400L + 1L, CliRows.Count(window, TimeSpan.FromSeconds(1.0)));
        Assert.Equal(window.Sample(TimeSpan.FromSeconds(1.0)).LongCount(), CliRows.Count(window, TimeSpan.FromSeconds(1.0)));
    }

    /// <summary>A step near the end of the calendar: the points stop at its last tick, as <see cref="Window.Sample"/>.</summary>
    [Fact]
    public void TheCount_StopsAtTheEndOfTheCalendar()
    {
        var window = new Window(new Time(9999, 12, 31, 23, 59, 50, TimeScale.TDB), new Time(9999, 12, 31, 23, 59, 59, TimeScale.TDB));
        Assert.Equal(window.Sample(TimeSpan.FromSeconds(3.0)).LongCount(), CliRows.Count(window, TimeSpan.FromSeconds(3.0)));
        Assert.Equal(4L, CliRows.Count(window, TimeSpan.FromSeconds(3.0)));
    }

    /// <summary>
    /// Above the default limit the command is refused before any kernel is read, exit code 2, with a message that names
    /// the count, the window, the step and <c>--max-rows</c>; one million rows exactly pass the count and reach the kernels.
    /// </summary>
    [Theory]
    [InlineData("ephemeris")]
    [InlineData("orientation")]
    public void TheDefaultLimit_IsAMillionRows(string command)
    {
        using (Configuration.Lock())
        {
            Func<string, string, string, string, string[], string[]> build = command == "ephemeris" ? Ephemeris : Orientation;
            var refusal = Refusal(1000001, "2023-01-01T00:00:00.0000000 TDB", "2023-01-12T13:46:40.0000000 TDB", "1", 1000000);
            Assert.Equal(refusal, CliRun.Fails(2, build(NoKernels, Begin, EndOfAMillionSeconds, "1s", [])));
            Assert.Equal(refusal, CliRun.Fails(2, build("Data", Begin, EndOfAMillionSeconds, "1s", [])));
            foreach (var format in new[] { "text", "csv" })
            {
                Assert.Equal(refusal, CliRun.Fails(2, build(NoKernels, Begin, EndOfAMillionSeconds, "1s", ["--format", format])));
            }

            // One million rows: the count passes, the kernels are read and fail
            Assert.StartsWith("Error: ", CliRun.Fails(3, build(NoKernels, Begin, EndOfAMillionRows, "1s", [])));
            Assert.StartsWith("Error: ", CliRun.Fails(3, build(NoKernels, Begin, EndOfAMillionSeconds, "1s", ["--max-rows", "1000001"])));

            // none removes the limit, in any case
            Assert.StartsWith("Error: ", CliRun.Fails(3, build(NoKernels, Begin, EndOfAMillionSeconds, "1s", ["--max-rows", "none"])));
            Assert.StartsWith("Error: ", CliRun.Fails(3, build(NoKernels, Begin, EndOfAMillionSeconds, "1s", ["--max-rows", " NONE "])));

            // The issue's reproduction
            Assert.Equal(
                Refusal(31622401, "2024-01-01T00:00:00.0000000Z", "2025-01-01T00:00:00.0000000Z", "1", 1000000),
                CliRun.Fails(2, build(NoKernels, "2024-01-01T00:00:00Z", "2025-01-01T00:00:00Z", "1s", ["--format", "csv"])));
        }
    }

    /// <summary><c>--max-rows n</c> writes a window of n rows and refuses one of n + 1, in each format.</summary>
    [Theory]
    [InlineData("ephemeris", null)]
    [InlineData("ephemeris", "text")]
    [InlineData("ephemeris", "csv")]
    [InlineData("orientation", null)]
    [InlineData("orientation", "text")]
    [InlineData("orientation", "csv")]
    public void MaxRows_AcceptsExactlyItsCount(string command, string? format)
    {
        using (Configuration.Lock())
        {
            Func<string, string, string, string, string[], string[]> build = command == "ephemeris" ? Ephemeris : Orientation;
            string[] formatOption = format == null ? [] : ["--format", format];
            var header = format == "csv" ? 1 : 0;

            var three = CliRun.Ok(build("Data", "2023-01-01T00:00:00 TDB", "2023-01-01T00:02:00 TDB", "1min", ["--max-rows", "3", .. formatOption]));
            Assert.Equal(3 + header, three.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length);
            Assert.Equal(CliRun.Ok(build("Data", "2023-01-01T00:00:00 TDB", "2023-01-01T00:02:00 TDB", "1min", formatOption)), three);
            Assert.Equal(three, CliRun.Ok(build("Data", "2023-01-01T00:00:00 TDB", "2023-01-01T00:02:00 TDB", "1min", ["--max-rows", "none", .. formatOption])));

            Assert.Equal(
                Refusal(4, "2023-01-01T00:00:00.0000000 TDB", "2023-01-01T00:03:00.0000000 TDB", "60", 3),
                CliRun.Fails(2, build("Data", "2023-01-01T00:00:00 TDB", "2023-01-01T00:03:00 TDB", "1min", ["--max-rows", "3", .. formatOption])));

            // A UTC window across a leap second: 121 rows at 1 s in the UTC calendar
            Assert.Equal(
                Refusal(121, "2016-12-31T23:59:00.0000000Z", "2017-01-01T00:01:00.0000000Z", "1", 120),
                CliRun.Fails(2, build(NoKernels, "2016-12-31T23:59:00Z", "2017-01-01T00:01:00Z", "1s", ["--max-rows", "120", .. formatOption])));
            Assert.StartsWith("Error: ", CliRun.Fails(3, build(NoKernels, "2016-12-31T23:59:00Z", "2017-01-01T00:01:00Z", "1s", ["--max-rows", "121", .. formatOption])));
        }
    }

    /// <summary>A <c>--max-rows</c> that is neither a positive integer nor none is an input error naming it.</summary>
    [Theory]
    [InlineData("0", "the limit must be above zero, '0' was given.")]
    [InlineData("000", "the limit must be above zero, '000' was given.")]
    [InlineData("-1", "the limit must be above zero, '-1' was given.")]
    [InlineData("-1000000", "the limit must be above zero, '-1000000' was given.")]
    [InlineData("abc", "'abc' is not a number of rows: a positive integer, written without separator, or none to remove the limit.")]
    [InlineData("1.5", "'1.5' is not a number of rows: a positive integer, written without separator, or none to remove the limit.")]
    [InlineData("1e6", "'1e6' is not a number of rows: a positive integer, written without separator, or none to remove the limit.")]
    [InlineData("1,000", "'1,000' is not a number of rows: a positive integer, written without separator, or none to remove the limit.")]
    [InlineData("nones", "'nones' is not a number of rows: a positive integer, written without separator, or none to remove the limit.")]
    [InlineData(" ", "a positive integer or none is required.")]
    public void AnInvalidMaxRows_IsAnInputError(string value, string message)
    {
        using (Configuration.Lock())
        {
            foreach (var build in new Func<string, string, string, string, string[], string[]>[] { Ephemeris, Orientation })
            {
                Assert.Equal($"Error: --max-rows: {message}{Environment.NewLine}",
                    CliRun.Fails(2, build(NoKernels, Begin, "2023-01-01T00:01:00 TDB", "1s", ["--max-rows", value])));
            }
        }
    }

    /// <summary>An integer beyond the range of a long is a limit no window reaches.</summary>
    [Fact]
    public void AHugeMaxRows_IsNoLimit()
    {
        Assert.Equal(long.MaxValue, CliRows.Maximum("99999999999999999999999"));
        Assert.Equal(7L, CliRows.Maximum("+007"));
        Assert.Null(CliRows.Maximum("None"));
    }

    /// <summary>The window searches write windows, not one row per step: they take no <c>--max-rows</c>.</summary>
    [Fact]
    public void TheWindowSearches_TakeNoMaxRows()
    {
        using (Configuration.Lock())
        {
            var error = CliRun.Fails(2, "find-windows-from-distance-constraint", "EARTH", "MOON", "-K", "Data", "--begin", "0", "--end", "86400",
                "--step", "1h", "--relation", ">", "--value", "1", "--max-rows", "5");
            Assert.Equal(
                $"Error: Unknown option '--max-rows' for find-windows-from-distance-constraint. See 'astro find-windows-from-distance-constraint --help'.{Environment.NewLine}",
                error);
        }
    }

    public static TheoryData<string, string, string, string, string> Reads => new()
    {
        // Over more than two batches of reads
        { "301", "399", "ICRF", "NONE", "2023-01-01T06:56:39.5 TDB" },
        { "301", "399", "TEME", "LT", "2023-01-01T06:56:39.5 TDB" },
        // Over a part of one
        { "301", "399", "TEME", "LT", "2023-01-01T00:41:39.5 TDB" },
        { "301", "399", "ITRF93", "LT+S", "2023-01-01T00:41:39.5 TDB" },
        { "301", "399", "ITRF93", "CN", "2023-01-01T00:41:39.5 TDB" },
        { "399", "10", "ECLIPJ2000", "CN+S", "2023-01-01T00:41:39.5 TDB" },
        { "10", "301", "IAU_MOON", "XLT", "2023-01-01T00:41:39.5 TDB" },
        { "301", "399013", "ITRF93", "LT", "2023-01-01T00:41:39.5 TDB" },
        { "301", "399013", "TEME", "XCN+S", "2023-01-01T00:41:39.5 TDB" }
    };

    /// <summary>
    /// The rows written as they are read are bit for bit those of the library's read of the whole window (the read of the
    /// command before #1043), in csv and in text, within a batch of reads and over several: SPICE's frames and the managed TEME,
    /// light time in a frame whose centre is not the observer, a site observer.
    /// </summary>
    [Theory]
    [MemberData(nameof(Reads))]
    public void TheRowsWritten_AreTheLibrarysWindowRead(string target, string observer, string frame, string aberration, string end)
    {
        using (Configuration.Lock())
        {
            const string begin = "2023-01-01T00:00:00 TDB";
            var csv = CliRun.Ok(["ephemeris", target, observer, "-K", "Data", "--begin", begin, "--end", end, "--step", "1s", "--frame", frame,
                "--aberration", aberration, "--format", "csv"]);
            var text = CliRun.Ok(["ephemeris", target, observer, "-K", "Data", "--begin", begin, "--end", end, "--step", "1s", "--frame", frame,
                "--aberration", aberration]);

            var window = new Window(Helpers.ConvertDateTimeInput(begin), Helpers.ConvertDateTimeInput(end));
            var targetObject = Helpers.CreateLocalizable(CliValues.Object(target, "target"), target, "target", window.StartDate);
            var observerObject = Helpers.CreateLocalizable(CliValues.Object(observer, "observer"), observer, "observer", window.StartDate);
            var states = targetObject.GetEphemeris(window, observerObject, CliValues.Frame(frame, "--frame"), TimeSpan.FromSeconds(1.0),
                CliValues.Enumeration<Aberration>(aberration, "--aberration")).ToArray();
            Assert.Equal(window.Length.TotalSeconds > 3600.0 ? 25000 : 2500, states.Length);

            var expectedCsv = new StringWriter();
            CliOutput.WriteRows(expectedCsv, OutputFormat.Csv, CliOutput.State, states);
            Assert.Equal(expectedCsv.ToString(), csv);
            var expectedText = new StringWriter();
            CliOutput.WriteRows(expectedText, OutputFormat.Text, CliOutput.State, states);
            Assert.Equal(expectedText.ToString(), text);
        }
    }

    /// <summary>
    /// The SPICE window read by identifiers, which reads the centre of a managed frame in batches (#971), gives the same
    /// states as the rows: light time in TEME from the Sun.
    /// </summary>
    [Fact]
    public void TheRowsWritten_AreSpicesBatchedWindowRead()
    {
        using (Configuration.Lock())
        {
            const int observer = 10;
            const string begin = "2023-01-01T00:00:00 TDB";
            const string end = "2023-01-01T00:20:00 TDB";
            var csv = CliRun.Ok(["ephemeris", "301", observer.ToString(), "-K", "Data", "--begin", begin, "--end", end, "--step", "1s", "--frame", "TEME",
                "--aberration", "LT", "--format", "csv"]);
            var window = new Window(Helpers.ConvertDateTimeInput(begin), Helpers.ConvertDateTimeInput(end));
            var states = SpiceApi.Instance.ReadEphemeris(window, observer, 301, Frame.TEME, Aberration.LT, TimeSpan.FromSeconds(1.0)).ToArray();
            var expected = new StringWriter();
            CliOutput.WriteRows(expected, OutputFormat.Csv, CliOutput.State, states);
            Assert.Equal(expected.ToString(), csv);
        }
    }

    /// <summary>The orientations written as they are read are those of the library's reads, over more than one batch.</summary>
    [Fact]
    public void TheOrientationsWritten_AreTheLibrarysReads()
    {
        using (Configuration.Lock())
        {
            var csv = CliRun.Ok(Orientation("Data", "2023-01-01T00:00:00 TDB", "2023-01-01T06:56:39 TDB", "1s", ["--format", "csv", "--frame", "ECLIPJ2000"]));
            var window = new Window(Helpers.ConvertDateTimeInput("2023-01-01T00:00:00 TDB"), Helpers.ConvertDateTimeInput("2023-01-01T06:56:39 TDB"));
            var earth = new CelestialBody(399);
            var orientations = window.Sample(TimeSpan.FromSeconds(1.0)).Select(x => earth.GetOrientation(new Frame("ECLIPJ2000"), x)).ToArray();
            Assert.Equal(25000, orientations.Length);
            Assert.True(orientations.Length > 2 * CliRows.BatchSize);
            var expected = new StringWriter();
            CliOutput.WriteRows(expected, OutputFormat.Csv, CliOutput.Orientation, orientations);
            Assert.Equal(expected.ToString(), csv);
        }
    }

    /// <summary>
    /// A read that fails ends the command with exit code 1 after the rows read before it, which are written: the PCK of
    /// the Earth of Data/SolarSystem ends on 2023-05-12 (before #1043, no row was written). A read that fails at the first
    /// epoch writes nothing, the csv header included (<c>BarycentreTests</c>).
    /// </summary>
    [Fact]
    public void AFailedRead_EndsTheCommandAfterTheRowsBeforeIt()
    {
        using (Configuration.Lock())
        {
            var result = CliRun.Run(Orientation("Data", "2023-05-11T00:00:00 TDB", "2023-05-14T00:00:00 TDB", "5s", ["--format", "csv"]));
            Assert.Equal(1, result.ExitCode);
            Assert.Equal(
                "Error: SPICE gives no transformation from ITRF93 to J2000 at 2023-05-12T00:01:10.0000000 TDB: PCK data required to compute the orientation of the body-fixed frame ITRF93 for epoch 2023 MAY 12 00:01:10.000 TDB were not found. If these data were to be provided by a binary PCK file, then it is possible that the PCK file does not have coverage for the specified body-fixed frame at the time of interest. If the data were to be provided by a text PCK file, then possibly the file does not contain data for the specified body-fixed frame. In either case it is possible that a required PCK file was not loaded at all." +
                Environment.NewLine, result.Error);
            var rows = result.Out.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal("epoch,frame,qw,qx,qy,qz,wx_rad_s,wy_rad_s,wz_rad_s", rows[0]);
            Assert.True(rows.Length > CliRows.BatchSize + 1, $"{rows.Length} rows");

            // Every epoch before the one that failed, the batch that failed included
            var failed = Time.Parse("2023-05-12T00:01:10 TDB");
            var expected = new Window(Time.Parse("2023-05-11T00:00:00 TDB"), failed).Sample(TimeSpan.FromSeconds(5.0)).Where(x => x < failed).ToArray();
            Assert.Equal(expected.Length, rows.Length - 1);
            Assert.Equal(expected[^1].ToString(), rows[^1].Split(',')[0]);
        }
    }

    /// <summary>The batches give every row, the rows read before a failure, then its exception.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(CliRows.BatchSize)]
    [InlineData(CliRows.BatchSize + 1)]
    [InlineData(3 * CliRows.BatchSize)]
    public void Batches_GiveEveryRow_ThenTheFailure(int count)
    {
        Assert.Equal(Enumerable.Range(0, count), CliRows.InBatches(Enumerable.Range(0, count)));

        var read = new List<int>();
        var failure = Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var row in CliRows.InBatches(Enumerable.Range(0, count + 1).Select(i => i < count ? i : throw new InvalidOperationException("read"))))
            {
                read.Add(row);
            }
        });
        Assert.Equal("read", failure.Message);
        Assert.Equal(Enumerable.Range(0, count), read);
    }

    /// <summary>
    /// A reader that closes the output (<c>| head</c>) stops the command within a batch, silently, exit code 141 (128 +
    /// SIGPIPE, decided by S. Guillet, 2026-12-20), with <c>--verbose</c> too: a window of ten million rows at 0.1 s, which
    /// would take minutes, ends at once.
    /// </summary>
    [Theory]
    [InlineData("ephemeris", "csv", false)]
    [InlineData("ephemeris", "text", false)]
    [InlineData("orientation", "csv", false)]
    [InlineData("ephemeris", "csv", true)]
    [InlineData("orientation", "text", true)]
    [InlineData("ephemeris", "json", false)]
    [InlineData("orientation", "json", true)]
    public async Task AClosedOutput_StopsTheCommand_Silently(string command, string format, bool verbose)
    {
        using (await Configuration.LockAsync())
        {
            using var server = new AnonymousPipeServerStream(PipeDirection.Out);
            var client = new AnonymousPipeClientStream(PipeDirection.In, server.ClientSafePipeHandle);
            var lines = new List<string>();
            var reader = Task.Run(() =>
            {
                // head -n 3
                using var text = new StreamReader(client);
                for (int i = 0; i < 3; i++)
                {
                    lines.Add(text.ReadLine()!);
                }
            });

            var output = CliStandardOutput.Writer(server);
            var error = new StringWriter();
            Func<string, string, string, string, string[], string[]> build = command == "ephemeris" ? Ephemeris : Orientation;
            var watch = Stopwatch.StartNew();
            string[] options = verbose ? ["--format", format, "--max-rows", "none", "--verbose"] : ["--format", format, "--max-rows", "none"];
            var code = Program.Run(build("Data", "2023-01-01T00:00:00 TDB", "2023-01-12T13:46:39.9 TDB", "0.1s", options), output, error);
            watch.Stop();
            await reader;

            Assert.Equal(141, code);
            Assert.Equal(string.Empty, error.ToString());
            Assert.Equal(3, lines.Count);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), $"{watch.Elapsed}");
        }
    }

    /// <summary>
    /// The buffered writer of a pipe delivers the whole output once the run ends: the rows of a command, an error after
    /// rows, and the help, which no command writes.
    /// </summary>
    [Fact]
    public async Task APipe_ReceivesTheWholeOutput()
    {
        using (await Configuration.LockAsync())
        {
            string[][] runs =
            [
                Ephemeris("Data", "2023-01-01T00:00:00 TDB", "2023-01-01T01:00:00 TDB", "1s", ["--format", "csv"]),
                Orientation("Data", "2023-05-11T23:00:00 TDB", "2023-05-14T00:00:00 TDB", "5s", ["--format", "csv"]),
                ["ephemeris", "--help"]
            ];
            foreach (var args in runs)
            {
                var expected = CliRun.Run(args);
                using var server = new AnonymousPipeServerStream(PipeDirection.Out);
                using var client = new AnonymousPipeClientStream(PipeDirection.In, server.ClientSafePipeHandle);
                var reader = Task.Run(() => new StreamReader(client).ReadToEnd());
                var error = new StringWriter();
                var code = Program.Run(args, CliStandardOutput.Writer(server), error);
                server.Dispose();
                Assert.Equal(expected.ExitCode, code);
                Assert.Equal(expected.Error, error.ToString());
                Assert.Equal(expected.Out, await reader);
                Assert.True(expected.Out.Length > 1000, expected.Out);
            }
        }
    }

    /// <summary>A pipe its reader closed before the run: every write fails, as on a pipe without a reader (EPIPE).</summary>
    private sealed class ClosedPipe : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("Broken pipe");

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    public static TheoryData<string[]> RunsThatWrite()
    {
        string[][] runs =
        [
            Ephemeris("Data", "2023-01-01T00:00:00 TDB", "2023-01-01T01:00:00 TDB", "60s", "--format", "csv"),
            Ephemeris("Data", "2023-01-01T00:00:00 TDB", "2023-01-01T01:00:00 TDB", "60s", "--verbose"),
            Orientation("Data", "2023-01-01T00:00:00 TDB", "2023-01-01T01:00:00 TDB", "60s", "--format", "csv"),
            // A window search, a command that writes one record and one that converts
            [
                "find-windows-from-distance-constraint", "399", "301", "-K", "Data", "--relation", ">", "--value", "400000000",
                "--begin", "2024-03-01T00:00:00 TDB", "--end", "2024-03-21T00:00:00 TDB", "--step", "10d", "--verbose"
            ],
            ["celestial-body-info", "399", "-K", "Data", "--format", "json"],
            ["time-converter", "2024-01-01T00:00:00Z", "-t", "-d"],
            // The help and the version, which no command writes
            ["--help"],
            ["ephemeris", "--help"],
            ["--version"]
        ];
        var data = new TheoryData<string[]>();
        foreach (var run in runs)
        {
            data.Add(run);
        }

        return data;
    }

    /// <summary>
    /// Every run that writes on an output its reader closed ends silently with exit code 141 (decided by S. Guillet,
    /// 2026-12-20), a command, a window search, the help and the version alike.
    /// </summary>
    [Theory]
    [MemberData(nameof(RunsThatWrite))]
    public void AnOutputClosedBeforeTheRun_EndsItSilently(string[] args)
    {
        using (Configuration.Lock())
        {
            var expected = CliRun.Run(args);
            Assert.Equal(0, expected.ExitCode);
            Assert.NotEqual(string.Empty, expected.Out);

            var error = new StringWriter();
            var code = Program.Run(args, CliStandardOutput.Writer(new ClosedPipe()), error);
            Assert.Equal(141, code);
            Assert.Equal(string.Empty, error.ToString());
        }
    }

    /// <summary>
    /// A run that writes nothing on its output keeps its exit code and its message when its reader closed it: an argument
    /// the command cannot read, kernels it cannot load.
    /// </summary>
    [Fact]
    public void AnOutputClosedBeforeTheRun_KeepsTheErrorOfARunThatWritesNothing()
    {
        using (Configuration.Lock())
        {
            foreach (var (args, exitCode) in new[]
                     {
                         (Ephemeris("Data", "2023-01-01T00:00:00 TDB", "2023-01-01T01:00:00 TDB", "0s"), 2),
                         (Ephemeris(NoKernels, "2023-01-01T00:00:00 TDB", "2023-01-01T01:00:00 TDB", "60s"), 3)
                     })
            {
                var expected = CliRun.Run(args);
                Assert.Equal(exitCode, expected.ExitCode);
                Assert.Equal(string.Empty, expected.Out);

                var error = new StringWriter();
                var code = Program.Run(args, CliStandardOutput.Writer(new ClosedPipe()), error);
                Assert.Equal(exitCode, code);
                Assert.Equal(expected.Error, error.ToString());
            }
        }
    }
}
