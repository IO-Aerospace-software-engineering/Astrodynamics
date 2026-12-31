// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Helpers;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// A text that is not a maneuver notification the library can read, with the line at fault.
/// </summary>
public sealed class ManeuverNotificationException : CcsdsFormatException
{
    /// <summary>Initializes the exception of a line.</summary>
    /// <param name="message">What is wrong.</param>
    /// <param name="line">The line, from 1.</param>
    /// <param name="innerException">The cause, or null.</param>
    public ManeuverNotificationException(string message, int line, Exception? innerException = null)
        : base(UntrustedXml.Shorten(message), innerException)
    {
        Line = line;
    }

    /// <summary>The line at fault, from 1; the last one for a field that the text does not hold.</summary>
    public int Line { get; }
}
