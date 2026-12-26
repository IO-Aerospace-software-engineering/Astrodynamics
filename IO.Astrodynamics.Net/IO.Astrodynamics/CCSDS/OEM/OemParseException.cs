// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Helpers;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// Exception thrown when parsing an OEM document fails.
/// </summary>
public class OemParseException : CcsdsFormatException
{
    /// <summary>
    /// Gets the line number where the parse error occurred (if available).
    /// </summary>
    public int? LineNumber { get; }

    /// <summary>
    /// Gets the column number where the parse error occurred (if available).
    /// </summary>
    public int? LinePosition { get; }

    /// <summary>
    /// Gets the element path where the parse error occurred (if available).
    /// </summary>
    public string ElementPath { get; }

    /// <summary>
    /// Creates a new OemParseException with the specified message.
    /// </summary>
    /// <param name="message">The exception message.</param>
    public OemParseException(string message)
        : base(UntrustedXml.Shorten(message))
    {
    }

    /// <summary>
    /// Creates a new OemParseException with the specified message and inner exception.
    /// </summary>
    /// <param name="message">The exception message.</param>
    /// <param name="innerException">The inner exception.</param>
    public OemParseException(string message, Exception innerException)
        : base(UntrustedXml.Shorten(message), innerException)
    {
    }

    /// <summary>
    /// Creates a new OemParseException with location information.
    /// </summary>
    /// <param name="message">The exception message.</param>
    /// <param name="lineNumber">The line number where the error occurred.</param>
    /// <param name="linePosition">The column number where the error occurred.</param>
    /// <param name="elementPath">The element path where the error occurred.</param>
    public OemParseException(string message, int? lineNumber, int? linePosition, string elementPath = null)
        : base(FormatMessage(UntrustedXml.Shorten(message), lineNumber, linePosition, elementPath))
    {
        LineNumber = lineNumber;
        LinePosition = linePosition;
        ElementPath = elementPath;
    }

    /// <summary>
    /// Creates a new OemParseException with location information and inner exception.
    /// </summary>
    /// <param name="message">The exception message.</param>
    /// <param name="lineNumber">The line number where the error occurred.</param>
    /// <param name="linePosition">The column number where the error occurred.</param>
    /// <param name="elementPath">The element path where the error occurred.</param>
    /// <param name="innerException">The inner exception.</param>
    public OemParseException(string message, int? lineNumber, int? linePosition, string elementPath, Exception innerException)
        : base(FormatMessage(UntrustedXml.Shorten(message), lineNumber, linePosition, elementPath), innerException)
    {
        LineNumber = lineNumber;
        LinePosition = linePosition;
        ElementPath = elementPath;
    }

    private static string FormatMessage(string message, int? lineNumber, int? linePosition, string elementPath)
    {
        var parts = new System.Collections.Generic.List<string> { message };

        if (lineNumber.HasValue || linePosition.HasValue)
        {
            var location = $"at line {lineNumber?.ToString() ?? "?"}, column {linePosition?.ToString() ?? "?"}";
            parts.Add(location);
        }

        if (!string.IsNullOrEmpty(elementPath))
        {
            parts.Add($"element: {elementPath}");
        }

        return string.Join(" ", parts);
    }
}
