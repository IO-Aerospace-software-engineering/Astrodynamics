// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace IO.Astrodynamics.Helpers;

/// <summary>
/// The one way the library reads the XML of a caller (OMM, OPM, CDM, PDS): no document type declaration, no resolver,
/// at most <see cref="MaximumDepth"/> nested elements, no namespace longer than <see cref="MaximumNamespaceLength"/>, and a cost linear in the size of the document, which has no limit.
/// </summary>
/// <remarks>
/// A document is read as characters: on bytes, the reader of .NET takes at most 8192 more at a time and parses an
/// unfinished token (the blanks of a start tag, the digits of a character reference) again from its start, so its cost
/// grows with the square of the length of the token; on a <see cref="TextReader"/> it doubles its buffer.
/// <see cref="XmlByteReader"/> decodes the bytes as it does, and <see cref="UntrustedXmlReader"/> refuses. Nested elements cost the
/// square of their depth, and a namespace its length at each element or attribute, hence the two limits.
/// </remarks>
internal static class UntrustedXml
{
    /// <summary>The deepest element accepted, the root counting 1: a valid NDM/XML message in its container has 7 levels.</summary>
    internal const int MaximumDepth = 64;

    /// <summary>The longest name accepted of the namespace of an element or an attribute, in characters: those of a valid
    /// NDM/XML message have at most 41. A longer one only declared is not refused.</summary>
    internal const int MaximumNamespaceLength = 1000;

    /// <summary>The longest message of an exception or a validation issue kept as it is.</summary>
    internal const int MaximumMessageLength = 2000;

    private const int MaximumQuoteLength = 200;

    /// <summary>The settings of a reader of a caller's document: no document type declaration, no resolver.</summary>
    internal static XmlReaderSettings Settings(bool ignoreWhitespace = false) => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreWhitespace = ignoreWhitespace,
        CloseInput = true
    };

    /// <summary>The tree of a document, as <see cref="XDocument.Parse(string)"/> builds it.</summary>
    /// <exception cref="XmlRefusedException">See <see cref="UntrustedXmlReader.Read"/>.</exception>
    /// <exception cref="XmlException">A malformed document.</exception>
    internal static XDocument Load(TextReader document)
    {
        using var reader = new UntrustedXmlReader(document, Settings(true));
        return XDocument.Load(reader);
    }

    /// <summary>Reads a document to its end, for its refusal before a validation.</summary>
    /// <exception cref="XmlRefusedException">See <see cref="UntrustedXmlReader.Read"/>.</exception>
    /// <exception cref="XmlException">A malformed document.</exception>
    internal static void Scan(TextReader document)
    {
        using var reader = new UntrustedXmlReader(document, Settings());
        while (reader.Read())
        {
        }
    }

    /// <summary>Opens a file at its start.</summary>
    internal static Func<TextReader> File(string path) => () => new XmlByteReader(System.IO.File.OpenRead(path));

    /// <summary>Opens a text at its start; the encoding its XML declaration names, that of no byte, is not read.</summary>
    internal static Func<TextReader> Text(string xml) => () => new StringReader(xml);

    /// <summary>Opens at its start the document a stream holds from its position, read to its end by this call.</summary>
    internal static Func<TextReader> Buffered(Stream stream)
    {
        var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return () => new XmlByteReader(new MemoryStream(buffer.GetBuffer(), 0, (int)buffer.Length, false));
    }

    /// <summary>
    /// A message of at most about <see cref="MaximumMessageLength"/> characters: a longer one has its long quoted parts
    /// (names, namespaces, values) shortened to their ends, then itself. A shorter one is returned as it is.
    /// </summary>
    internal static string Shorten(string message)
    {
        if (message == null || message.Length <= MaximumMessageLength)
        {
            return message!;
        }

        var quotes = message.Split('\'');
        for (int i = 1; i < quotes.Length; i += 2)
        {
            quotes[i] = Ends(quotes[i], MaximumQuoteLength);
        }

        return Ends(string.Join('\'', quotes), MaximumMessageLength);
    }

    /// <summary>
    /// An exception built by .NET from a value of the document, with short messages along its chain: itself when they are short.
    /// </summary>
    internal static Exception Shorten(Exception exception)
    {
        // Those of the reader are short already, their position after the message
        if (exception is XmlException)
        {
            return exception;
        }

        var inner = exception.InnerException == null ? null : Shorten(exception.InnerException);
        if (ReferenceEquals(inner, exception.InnerException) && exception.Message.Length <= MaximumMessageLength)
        {
            return exception;
        }

        var message = Shorten(exception.Message);
        return exception switch
        {
            FormatException => new FormatException(message, inner),
            OverflowException => new OverflowException(message, inner),
            _ => new InvalidOperationException(message, inner)
        };
    }

    private static string Ends(string text, int maximum)
    {
        if (text.Length <= maximum)
        {
            return text;
        }

        // The mark counts in the length; a surrogate pair is not cut
        var mark = string.Create(CultureInfo.InvariantCulture, $"[... {text.Length} characters ...]");
        int start = (maximum - mark.Length) / 2;
        int end = text.Length - start;
        if (char.IsHighSurrogate(text[start - 1]))
        {
            start--;
        }

        if (char.IsLowSurrogate(text[end]))
        {
            end++;
        }

        return string.Concat(text.AsSpan(0, start), mark, text.AsSpan(end));
    }
}
