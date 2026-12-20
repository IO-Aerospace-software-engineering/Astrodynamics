using System;
using System.Collections.Generic;
using System.Linq;
using Cocona.Command;
using Cocona.Help;
using Cocona.Help.DocumentModel;

namespace IO.Astrodynamics.CLI.Cli;

/// <summary>The help of the tool as Cocona writes it, with what is not part of the grammar removed.</summary>
internal static class CliHelp
{
    /// <summary>
    /// Hides the catch-all argument of the stray positional arguments (<see cref="CliValues.Unexpected"/>, which
    /// <see cref="CliValues.NoMore"/> refuses) from the help of every command (#1042): Cocona 2.2.0 writes an array argument
    /// at the end of the usage line as <c>unexpected0 ... unexpectedN</c> and lists it under <c>Arguments</c>, as an argument
    /// to pass, and its <c>[Hidden]</c> hides options and commands only.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class HideCatchAllArgumentAttribute : TransformHelpAttribute
    {
        public override void TransformHelp(HelpMessage helpMessage, CommandDescriptor command)
        {
            var hidden = command.Arguments.Where(x => x.Name == CliValues.Unexpected).ToArray();
            if (hidden.Length == 0)
            {
                return;
            }

            Hide(helpMessage.Children.OfType<HelpSection>(), hidden);

            // A section of arguments left without any (a command whose only argument is the catch-all,
            // orbital-parameters-converter): Cocona does not render an empty list
            helpMessage.Children.RemoveAll(x => x is HelpSection { Id: HelpSectionId.Arguments } section && !HasItems(section));
        }

        // Removes the catch-all from the usage lines and the lists of arguments of the sections
        private static void Hide(IEnumerable<HelpSection> sections, CommandArgumentDescriptor[] hidden)
        {
            foreach (var section in sections)
            {
                for (int i = 0; i < section.Children.Count; i++)
                {
                    switch (section.Children[i])
                    {
                        case HelpUsage usage:
                            section.Children[i] = new HelpUsage(hidden.Aggregate(usage.Content,
                                (text, x) => text.Replace($" {x.Name}0 ... {x.Name}N", string.Empty, StringComparison.Ordinal)));
                            break;
                        case HelpLabelDescriptionList list:
                            list.Items.RemoveAll(item => hidden.Any(x => item.Label == $"{x.Order}: {x.Name}"));
                            break;
                    }
                }

                Hide(section.Children.OfType<HelpSection>(), hidden);
            }
        }

        private static bool HasItems(HelpSection section) =>
            section.Children.Any(x => x is HelpLabelDescriptionList { Items.Count: > 0 } || (x is HelpSection inner && HasItems(inner)));
    }
}
