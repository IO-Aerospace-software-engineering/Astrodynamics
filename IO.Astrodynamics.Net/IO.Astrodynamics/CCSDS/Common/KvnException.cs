// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using IO.Astrodynamics.Helpers;

namespace IO.Astrodynamics.Ccsds;

/// <summary>A document in the text form (KVN) the library cannot read, with the line of the document at fault; the
/// message types turn it into their own parse exception.</summary>
internal sealed class KvnException(int line, string message) : Exception(UntrustedXml.Shorten(FormattableString.Invariant($"Line {line}: {message}")))
{
    /// <summary>The line of the document, from 1.</summary>
    internal int Line { get; } = line;

    /// <summary>What is wrong with it, without the line.</summary>
    internal string Reason { get; } = message;
}
