using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Cocona;
using Cocona.Application;
using IO.Astrodynamics.CLI.Cli;
using IO.Astrodynamics.CLI.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IO.Astrodynamics.CLI;

/// <summary>
/// The command-line tool <c>astro</c> (R29 of #668): its objects positional, everything else an option, the data on the
/// standard output, each error on one line of the standard error, exit code 0, 2 for the input, 3 for the kernels, 141
/// with nothing on the standard error when the reader closes the standard output (#1043), and 1 for any other error.
/// </summary>
internal static class Program
{
    private static readonly object RunLock = new();

    /// <summary>The classes of the commands, registered with Cocona and read for the options of each command (#1034).</summary>
    private static readonly Type[] CommandTypes =
    [
        typeof(EphemerisCommand), typeof(OrientationCommand), typeof(GeometryFinderCommand), typeof(OrbitalParametersConverterCommand),
        typeof(FrameConverterCommand), typeof(TimeConverterCommand), typeof(BodyInformationCommand), typeof(PropagateCommand)
    ];

    /// <summary>The options of each command, by its name, read from the Cocona attributes of its parameters (#1034).</summary>
    internal static IReadOnlyDictionary<string, CliOptions> CommandOptions { get; } = CliOptions.Build(CommandTypes);

    // The options of every command, for a command the tool does not know, which Cocona reports
    private static readonly CliOptions AnyCommand = CliOptions.Union([CliOptions.Root, .. CommandOptions.Values]);

    // The standard output reports a reader that closed it, so that a command writing its rows stops (#1043)
    private static int Main(string[] args) => Run(args, CliStandardOutput.Open(), Console.Error);

    /// <summary>
    /// Runs the command of <paramref name="args"/>, its data on <paramref name="output"/> and its errors on
    /// <paramref name="error"/>, and returns its exit code. One run at a time: the commands share SPICE and the writers.
    /// </summary>
    internal static int Run(string[] args, TextWriter output, TextWriter error)
    {
        lock (RunLock)
        {
            var exitCode = Environment.ExitCode;
            Environment.ExitCode = 0;
            // The errors of the run, Cocona's included, written to the caller's error once the run ends: whether Cocona
            // reported an error tells a help from an error that holds --help
            var errors = new StringWriter();
            CliContext.Begin(output, errors, error);
            try
            {
                int code;
                try
                {
                    code = Dispatch(args, output, errors);
                }
                catch (Exception e) when (CliContext.IsOutputClosed(e))
                {
                    // The reader closed the output outside a command (the help, the version): silently, as a command (#1043)
                    code = CliContext.OutputClosed;
                }
                catch (Exception e)
                {
                    errors.WriteLine($"Error: {CliContext.OneLine(e.Message)}");
                    code = CliContext.Failure;
                }

                // The output of a run that wrote outside a command (the help, the version) reaches its reader, and a reader
                // that closed it ends a run that succeeded as it ends a command (#1043)
                if (!CliContext.TryFlush() && code == CliContext.Success)
                {
                    code = CliContext.OutputClosed;
                }

                return code;
            }
            finally
            {
                // The parameters of the run end with it (#994): the process setting never reaches another run
                CliEarthOrientation.Clear();
                Environment.ExitCode = exitCode;
                error.Write(errors.ToString());
            }
        }
    }

    /// <summary>
    /// The exit code of the command of <paramref name="args"/>, run by Cocona, its data on <paramref name="output"/> and its
    /// errors on <paramref name="errors"/>.
    /// </summary>
    private static int Dispatch(string[] args, TextWriter output, StringWriter errors)
    {
        // The Earth orientation parameters are those the command gives, none before it reads its options (#994)
        CliEarthOrientation.Clear();
        string[] normalized;
        try
        {
            normalized = Normalize(args);
        }
        catch (CliInputException e)
        {
            errors.WriteLine($"Error: {e.Message}");
            return CliContext.InputError;
        }

        var builder = CoconaApp.CreateBuilder(normalized, options =>
        {
            options.EnableShellCompletionSupport = false;
            options.TreatPublicMethodsAsCommands = false;
        });
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<ICoconaConsoleProvider>(new WriterConsoleProvider(output, errors));
        builder.Services.AddSingleton<ICoconaApplicationMetadataProvider>(new AstroMetadataProvider());

        var app = builder.Build();
        app.AddCommands(CommandTypes);
        app.Run();

        // No command ran: the help or the version (0; Cocona ends the help of a command with its own code), or an
        // error of the parser (an unknown command or option, a missing argument), which Cocona reports with its own
        // code, 1 or 129
        if (CliContext.ExitCode is { } code)
        {
            return code;
        }

        var help = normalized.TakeWhile(x => x != "--").Any(x => x is "--help" or "-h");
        return Environment.ExitCode == 0 || (help && errors.GetStringBuilder().Length == 0) ? CliContext.Success : CliContext.InputError;
    }

    /// <summary>
    /// The arguments as Cocona reads them: each option joined to its value (<c>--value=-5deg</c>, <c>--kernels=path</c>),
    /// then <c>--</c> and the positional arguments, so that an argument that starts with a minus sign and a digit or a dot
    /// (<c>-1000</c>, <c>-0.5</c>) is read as a value, never as an option (R29 of #668: Cocona read <c>-1000</c> as the
    /// options <c>-1</c>, <c>-0</c>, ...). The first positional argument, the command, stays first. An option the command
    /// does not take, an option given last without its value (#1034) and a single-valued option given more than once
    /// (#1033) are input errors (<see cref="CliInputException"/>).
    /// </summary>
    internal static string[] Normalize(IReadOnlyList<string> args)
    {
        var line = Parse(args);
        if (line.Positionals.Count == 0)
        {
            return line.Arguments.ToArray();
        }

        return [line.Positionals[0], .. line.Arguments, "--", .. line.Positionals.Skip(1)];
    }

    /// <summary>
    /// The command line read against the options of its command (#1034): each option the command takes, as Cocona reads
    /// it and as it was given, and the positional arguments. The command is the first argument, or, after options, the
    /// first argument that names a command. A flag (a <see cref="bool"/> option) takes no value, every other option the
    /// next argument, a short one written in its long form (<c>-K path</c>, <c>--kernels=path</c>), and the short flags
    /// bundled behind one minus sign (<c>-tj</c>) read as each of them. An option the command does not take is an input
    /// error naming it as typed, with the closest options, and so is an option that takes one value given more than
    /// once, whatever its values (#1033); for a command the tool does not know every option of the tool is read, the
    /// others joined to their value and one given last without its value passed as it is, so that Cocona reports the
    /// command. A line whose arguments are all options and their values names no command: it is read against the options
    /// of the root, as a line of options alone.
    /// </summary>
    internal static CommandLine Parse(IReadOnlyList<string> args)
    {
        var (table, lenient) = OptionsOf(args);
        var line = Read(args, table, lenient);
        if (lenient && line.Positionals.Count == 0)
        {
            // No command once the values of the options are read (astro --begn 2024-01-01): the options of the root, so that
            // an option is named as typed (#1034), not joined to its value
            line = Read(args, CliOptions.Root, false);
        }

        if (!lenient)
        {
            RefuseRepeatedValues(line);
        }

        return line;
    }

    private static CommandLine Read(IReadOnlyList<string> args, CliOptions table, bool lenient)
    {
        var arguments = new List<string>();
        var occurrences = new List<CliOptionOccurrence>();
        var positionals = new List<string>();
        for (int i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg == "--")
            {
                positionals.AddRange(args.Skip(i + 1));
                break;
            }

            if (!IsOption(arg))
            {
                positionals.Add(arg);
                continue;
            }

            if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                var equal = arg.IndexOf('=');
                var typed = equal < 0 ? arg : arg[..equal];
                var option = table.Find(typed[2..]) ?? (lenient ? new CliOption(typed[2..], [], false, false) : throw table.Unknown(typed));
                if (equal >= 0)
                {
                    occurrences.Add(new CliOptionOccurrence(option, typed, arg[(equal + 1)..]));
                    arguments.Add(arg);
                }
                else if (option.IsFlag)
                {
                    occurrences.Add(new CliOptionOccurrence(option, arg, null));
                    arguments.Add(arg);
                }
                else if (lenient && i + 1 == args.Count)
                {
                    // Given last without its value for a command the tool does not know: left to Cocona, which reports the command
                    arguments.Add(arg);
                }
                else
                {
                    var value = ValueOf(args, ref i);
                    occurrences.Add(new CliOptionOccurrence(option, arg, value));
                    arguments.Add($"{option.LongForm}={value}");
                }

                continue;
            }

            var shortOptions = arg.Skip(1).Select(table.Find).ToArray();
            if (arg.Length == 2 && shortOptions[0] is { IsFlag: false } valued && !(lenient && i + 1 == args.Count))
            {
                var value = ValueOf(args, ref i);
                occurrences.Add(new CliOptionOccurrence(valued, arg, value));
                arguments.Add($"{valued.LongForm}={value}");
            }
            else if (shortOptions.All(x => x is { IsFlag: true }))
            {
                // Each flag of a bundle given alone (-th as -t -h), so that a bundle that holds -h is the help, as -h alone
                var flags = shortOptions.Select((x, k) => new CliOptionOccurrence(x, $"-{arg[k + 1]}", null)).ToArray();
                occurrences.AddRange(flags);
                arguments.AddRange(flags.Select(x => x.Typed));
            }
            else if (lenient)
            {
                arguments.Add(arg);
            }
            else
            {
                throw table.Unknown(arg);
            }
        }

        return new CommandLine(table, arguments, occurrences, positionals);
    }

    // A single-valued option given more than once is an input error naming it and its values, even when they are equal
    // (#1033, decided by S. Guillet, 2026-12-20: Cocona kept the last value silently); a flag given again loses nothing,
    // unless one of its occurrences gives a value (--to-utc=false), which Cocona honours, the last winning: it is then a
    // value given more than once, a bare occurrence read as true; the arrays (--kernels, --orbit, --body) are repeatable
    private static void RefuseRepeatedValues(CommandLine line)
    {
        foreach (var (option, occurrences) in line.OccurrencesByOption())
        {
            if (occurrences.Count > 1 && !option.IsRepeatable && (!option.IsFlag || occurrences.Any(x => x.Value != null)))
            {
                var times = occurrences.Count == 2 ? "twice" : $"{occurrences.Count} times";
                var values = string.Join(", ", occurrences.Select(x => x.Value ?? "true"));
                throw new CliInputException($"{option.LongForm} is given {times} ({values}): give it once.");
            }
        }
    }

    // The value of the option at index i, the next argument, i moved onto it: an option given last without its value is an
    // input error (it would take the "--" that precedes the positional arguments)
    private static string ValueOf(IReadOnlyList<string> args, ref int i)
    {
        if (i + 1 == args.Count)
        {
            throw new CliInputException($"{args[i]} requires a value.");
        }

        return args[++i];
    }

    // The options of the command of the arguments: the first argument, or the first that names a command after options;
    // the root's when there is no positional argument; every option of the tool, read leniently, for a command the tool
    // does not know
    private static (CliOptions Table, bool Lenient) OptionsOf(IReadOnlyList<string> args)
    {
        if (args.Count > 0 && args[0] != "--" && !IsOption(args[0]))
        {
            return CommandOptions.TryGetValue(args[0], out var options) ? (options, false) : (AnyCommand, true);
        }

        var before = args.TakeWhile(x => x != "--").ToArray();
        foreach (var arg in before)
        {
            if (CommandOptions.TryGetValue(arg, out var options))
            {
                return (options, false);
            }
        }

        return before.Any(x => !IsOption(x)) ? (AnyCommand, true) : (CliOptions.Root, false);
    }

    /// <summary>
    /// A command line read against the options of its command: the options as Cocona reads them, each occurrence of an
    /// option as it was given, and the positional arguments, the command first.
    /// </summary>
    internal sealed record CommandLine(CliOptions Options, IReadOnlyList<string> Arguments, IReadOnlyList<CliOptionOccurrence> Occurrences,
        IReadOnlyList<string> Positionals)
    {
        /// <summary>The occurrences of each option given, in the order of the command line.</summary>
        internal IReadOnlyDictionary<CliOption, IReadOnlyList<CliOptionOccurrence>> OccurrencesByOption() =>
            Occurrences.GroupBy(x => x.Option).ToDictionary(x => x.Key, x => (IReadOnlyList<CliOptionOccurrence>)x.ToArray());
    }

    // An option starts with a minus sign, not followed by a digit or a dot (a negative number)
    private static bool IsOption(string arg) =>
        arg.Length > 1 && arg[0] == '-' && !char.IsDigit(arg[1]) && arg[1] != '.';

    private sealed class WriterConsoleProvider(TextWriter output, TextWriter error) : ICoconaConsoleProvider
    {
        public TextWriter Output { get; } = output;
        public TextWriter Error { get; } = error;
    }

    /// <summary>The name of the tool in its help, <c>astro</c>, whatever the host process (<c>dotnet</c> in a clone).</summary>
    private sealed class AstroMetadataProvider : ICoconaApplicationMetadataProvider
    {
        public string GetExecutableName() => "astro";

        public string GetProductName() => "astro";

        public string GetVersion() => typeof(Program).Assembly.GetName().Version?.ToString(3) ?? string.Empty;

        public string GetDescription() =>
            typeof(Program).Assembly.GetCustomAttribute<AssemblyDescriptionAttribute>()?.Description ?? string.Empty;
    }
}
