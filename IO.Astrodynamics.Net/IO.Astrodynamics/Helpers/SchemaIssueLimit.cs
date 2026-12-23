// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Xml.Schema;

namespace IO.Astrodynamics.Helpers;

/// <summary>
/// The issues of one schema validation, which stops (<see cref="Stop"/>, thrown by <see cref="Add"/>) once it has reported
/// <see cref="MaximumIssues"/> of them, or a total of <see cref="MaximumCharacters"/> in their messages, each of which .NET
/// writes with the names and the namespaces it quotes in full. Warnings alone stop nothing: the document may be valid.
/// </summary>
/// <param name="report">Receives the severity, the shortened message and the position of an issue.</param>
internal sealed class SchemaIssueLimit(Action<XmlSeverityType, string, string> report)
{
    /// <summary>The number of issues at which a validation stops.</summary>
    internal const int MaximumIssues = 100;

    /// <summary>The number of characters of the messages at which a validation stops.</summary>
    internal const int MaximumCharacters = 200_000;

    private long _characters;
    private bool _hasError;

    /// <summary>The number of issues reported.</summary>
    internal int Count { get; private set; }

    /// <summary>Reports an issue of the validating reader.</summary>
    /// <exception cref="Stop">The limit is reached.</exception>
    internal void Add(ValidationEventArgs issue)
    {
        var message = issue.Message;
        var path = issue.Exception?.LineNumber > 0
            ? $"Line {issue.Exception.LineNumber}, Position {issue.Exception.LinePosition}"
            : "XML";
        Count++;
        _hasError |= issue.Severity == XmlSeverityType.Error;
        _characters += message.Length;
        report(issue.Severity, UntrustedXml.Shorten(message), path);
        if (_hasError && (Count >= MaximumIssues || _characters >= MaximumCharacters))
        {
            throw new Stop();
        }
    }

    /// <summary>The end of a validation that reached its limit.</summary>
    internal sealed class Stop : Exception;
}
