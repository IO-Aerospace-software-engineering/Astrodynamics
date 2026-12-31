// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>The checks of the texts of a maneuver notification.</summary>
internal static class NotificationText
{
    // A line holds 254 characters (CCSDS 502.0-B-3, 7.3.2), the longest keyword and its equals sign 32
    private const int MaximumLength = 200;

    /// <summary>A text that a line of the file can hold, trimmed; null for null.</summary>
    /// <exception cref="ArgumentException">The text is blank or too long, or holds a character that is not a printable ASCII one.</exception>
    internal static string? Check(string? text, string parameter, int maximum = MaximumLength)
    {
        if (text == null)
        {
            return null;
        }

        text = text.Trim();
        if (text.Length == 0)
        {
            throw new ArgumentException("The text is blank: null leaves the field out.", parameter);
        }

        if (text.Length > maximum)
        {
            throw new ArgumentException($"The text has {text.Length} characters, and {maximum} at most are allowed.", parameter);
        }

        return text.All(c => c is >= ' ' and <= '~')
            ? text
            : throw new ArgumentException("The text holds a character that is not a printable ASCII one, which the file cannot hold.", parameter);
    }

    /// <summary>A copy of a list, read only.</summary>
    internal static IReadOnlyList<T> Copy<T>(IReadOnlyList<T> values, string parameter)
    {
        ArgumentNullException.ThrowIfNull(values, parameter);
        return Array.AsReadOnly(values.ToArray());
    }
}
