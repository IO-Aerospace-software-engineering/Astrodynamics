using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cocona;
using Cocona.Command;

namespace IO.Astrodynamics.CLI.Cli;

/// <summary>
/// An option of a command, read from the Cocona attributes the command carries (#1034): its long name, its short names, a
/// flag (a <see cref="bool"/>, which takes no value) or an option that takes one, repeatable or not (an array).
/// </summary>
internal sealed record CliOption(string Name, IReadOnlyList<char> ShortNames, bool IsFlag, bool IsRepeatable)
{
    /// <summary>The option as it is typed in its long form, <c>--name</c>.</summary>
    internal string LongForm => "--" + Name;
}

/// <summary>One occurrence of an option on the command line: the option, as it was typed, and its value (null for a flag).</summary>
internal readonly record struct CliOptionOccurrence(CliOption Option, string Typed, string Value);

/// <summary>
/// The options a command takes (#1034), built by reflection from its Cocona attributes: the <c>[Option]</c> parameters of
/// its method and the <c>[Option]</c> properties of its <see cref="ICommandParameterSet"/> parameters, and the
/// <c>--help</c> Cocona adds; the root takes <c>--help</c> and <c>--version</c>.
/// </summary>
internal sealed class CliOptions
{
    private static readonly CliOption Help = new("help", ['h'], true, false);
    private static readonly CliOption Version = new("version", [], true, false);

    private readonly Dictionary<string, CliOption> _byName;
    private readonly Dictionary<char, CliOption> _byShortName;

    private CliOptions(string command, IReadOnlyList<CliOption> options)
    {
        Command = command;
        Options = options;
        _byName = options.GroupBy(x => x.Name, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.First(), StringComparer.Ordinal);
        _byShortName = options.SelectMany(x => x.ShortNames.Select(c => (c, x))).GroupBy(x => x.c).ToDictionary(x => x.Key, x => x.First().x);
    }

    /// <summary>The command, null for the root of the tool.</summary>
    internal string Command { get; }

    /// <summary>The options, in the order of the command's parameters, <c>--help</c> last.</summary>
    internal IReadOnlyList<CliOption> Options { get; }

    /// <summary>The options of the root of the tool: <c>--help</c> and <c>--version</c>.</summary>
    internal static CliOptions Root { get; } = new(null, [Help, Version]);

    /// <summary>The options of every table of <paramref name="tables"/>, the first of each name, for no command.</summary>
    internal static CliOptions Union(IEnumerable<CliOptions> tables) =>
        new(null, tables.SelectMany(x => x.Options).DistinctBy(x => x.Name).ToArray());

    /// <summary>The option of a long name (without its dashes), or null.</summary>
    internal CliOption Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>The option of a short name, or null.</summary>
    internal CliOption Find(char shortName) => _byShortName.GetValueOrDefault(shortName);

    /// <summary>The options of each command of <paramref name="commandTypes"/>, by the name of the command.</summary>
    internal static IReadOnlyDictionary<string, CliOptions> Build(IEnumerable<Type> commandTypes)
    {
        var commands = new Dictionary<string, CliOptions>(StringComparer.Ordinal);
        foreach (var method in commandTypes.SelectMany(x => x.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)))
        {
            var command = method.GetCustomAttribute<CommandAttribute>();
            if (command == null)
            {
                continue;
            }

            var name = command.Name ?? CoconaCommandProvider.ToCommandCase(method.Name);
            commands.Add(name, new CliOptions(name, [.. method.GetParameters().SelectMany(OptionsOf), Help]));
        }

        return commands;
    }

    // The options of a parameter: none for an argument or a service, those of its properties for a parameter set, the
    // parameter itself otherwise (Cocona takes a parameter without attribute as an option)
    private static IEnumerable<CliOption> OptionsOf(ParameterInfo parameter)
    {
        if (parameter.IsDefined(typeof(ArgumentAttribute)) || parameter.IsDefined(typeof(FromServiceAttribute)) || parameter.IsDefined(typeof(IgnoreAttribute)))
        {
            return [];
        }

        if (typeof(ICommandParameterSet).IsAssignableFrom(parameter.ParameterType))
        {
            return parameter.ParameterType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(x => x.IsDefined(typeof(OptionAttribute)))
                .Select(x => Create(x.Name, x.PropertyType, x.GetCustomAttribute<OptionAttribute>()));
        }

        return [Create(parameter.Name, parameter.ParameterType, parameter.GetCustomAttribute<OptionAttribute>())];
    }

    private static CliOption Create(string member, Type type, OptionAttribute attribute)
    {
        var flag = type == typeof(bool) || type == typeof(bool?);
        var repeatable = type.IsArray || (type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type));
        return new CliOption(attribute?.Name ?? CoconaCommandProvider.ToCommandCase(member), attribute?.ShortNames ?? [], flag, repeatable);
    }

    /// <summary>
    /// The input error of an option the command does not take, named as typed (<paramref name="typed"/>), with the closest
    /// options when one is near.
    /// </summary>
    internal CliInputException Unknown(string typed)
    {
        var suggestions = Suggest(typed);
        var near = suggestions.Count == 0 ? "." : $"; did you mean {string.Join(" or ", suggestions.Select(x => $"'{x}'"))}?";
        var command = Command == null ? string.Empty : $" for {Command}";
        var help = Command == null ? "astro --help" : $"astro {Command} --help";
        return new CliInputException($"Unknown option '{typed}'{command}{near} See '{help}'.");
    }

    /// <summary>
    /// The options near <paramref name="typed"/>, as they are typed: the short names of a single letter in either case
    /// (<c>-k</c>, <c>-K</c>); the one long name the text after the dashes begins (<c>--form</c>, <c>--format</c>;
    /// <c>-begin</c>, <c>--begin</c>); for a long option, else, the long names at the smallest edit distance, at most 2
    /// and less than the length of its name (<c>--begn</c>, <c>--begin</c>). Short flags bundled behind one minus sign
    /// (<c>-tx</c>) are not compared with the long names by their distance.
    /// </summary>
    internal IReadOnlyList<string> Suggest(string typed)
    {
        var text = typed.TrimStart('-');
        if (text.Length == 0)
        {
            return [];
        }

        if (text.Length == 1)
        {
            return Options.SelectMany(x => x.ShortNames).Where(x => char.ToUpperInvariant(x) == char.ToUpperInvariant(text[0]))
                .Select(x => $"-{x}").Distinct().ToArray();
        }

        var prefixed = Options.Where(x => x.Name.StartsWith(text, StringComparison.Ordinal)).ToArray();
        if (prefixed.Length == 1)
        {
            return [prefixed[0].LongForm];
        }

        if (!typed.StartsWith("--", StringComparison.Ordinal))
        {
            return [];
        }

        var distances = Options.Select(x => (Option: x, Distance: EditDistance(text, x.Name)))
            .Where(x => x.Distance <= 2 && x.Distance < text.Length).ToArray();
        if (distances.Length == 0)
        {
            return [];
        }

        var closest = distances.Min(x => x.Distance);
        return distances.Where(x => x.Distance == closest).Select(x => x.Option.LongForm).ToArray();
    }

    /// <summary>
    /// The optimal string alignment distance of two texts: the insertions, deletions, substitutions and transpositions of
    /// two adjacent characters that turn one into the other, each substring edited once.
    /// </summary>
    internal static int EditDistance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++)
        {
            d[i, 0] = i;
        }

        for (int j = 0; j <= b.Length; j++)
        {
            d[0, j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            for (int j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = System.Math.Min(System.Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    d[i, j] = System.Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            }
        }

        return d[a.Length, b.Length];
    }
}
