// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.IO;
using System.Text;
using System.Xml;

namespace IO.Astrodynamics.Helpers;

/// <summary>
/// The characters of an XML document given as bytes: UTF-16 or UTF-32 by its first bytes, the encoding its declaration names,
/// or UTF-8. An invalid byte of these Unicode encodings is an <see cref="XmlException"/>.
/// </summary>
internal sealed class XmlByteReader : StreamReader
{
    // An encoding is named in the first bytes of a document; the reader of .NET parses a declaration again at each refill
    private const int MaximumDeclarationLength = 65536;

    private XmlByteReader(Stream stream, Encoding encoding, bool leaveOpen) : base(stream, encoding, false, 16384, leaveOpen)
    {
    }

    /// <summary>Opens the document a stream holds from its position.</summary>
    /// <exception cref="XmlException">A malformed declaration, or one that names an encoding .NET does not know or that is
    /// not that of the document. The stream is closed unless it is left open.</exception>
    internal static XmlByteReader Open(Stream stream, bool leaveOpen = false)
    {
        try
        {
            var document = stream;
            if (!stream.CanSeek)
            {
                document = new MemoryStream();
                stream.CopyTo(document);
                document.Position = 0;
            }

            long start = document.Position;
            var head = new byte[4];
            head = head[..document.ReadAtLeast(head, head.Length, false)];
            var (mark, encoding) = Unicode(head);
            document.Position = start + mark;
            if (encoding == null)
            {
                encoding = Declared(document);
                document.Position = start + mark;
            }

            if (document != stream && !leaveOpen)
            {
                stream.Dispose();
            }

            return new XmlByteReader(document, encoding, leaveOpen);
        }
        catch when (!leaveOpen)
        {
            stream.Dispose();
            throw;
        }
    }

    // The length of the byte order mark, and the encoding of the mark or of a first '<', null for one byte a character
    private static (int Mark, Encoding? Encoding) Unicode(ReadOnlySpan<byte> head) => head switch
    {
        [0xFF, 0xFE, 0, 0] => (4, new UTF32Encoding(false, false, true)),
        [0, 0, 0xFE, 0xFF] => (4, new UTF32Encoding(true, false, true)),
        [(byte)'<', 0, 0, 0] => (0, new UTF32Encoding(false, false, true)),
        [0, 0, 0, (byte)'<'] => (0, new UTF32Encoding(true, false, true)),
        [0xFF, 0xFE, ..] => (2, new UnicodeEncoding(false, false, true)),
        [0xFE, 0xFF, ..] => (2, new UnicodeEncoding(true, false, true)),
        [(byte)'<', 0, ..] => (0, new UnicodeEncoding(false, false, true)),
        [0, (byte)'<', ..] => (0, new UnicodeEncoding(true, false, true)),
        [0xEF, 0xBB, 0xBF, ..] => (3, null),
        _ => (0, null)
    };

    // The encoding the reader of .NET takes from the declaration; it refuses an invalid byte of UTF-8 alone
    private static Encoding Declared(Stream document)
    {
        var head = new byte[System.Math.Min(MaximumDeclarationLength, document.Length - document.Position)];
        head = head[..document.ReadAtLeast(head, head.Length, false)];
        var utf8 = new UTF8Encoding(false, true);
        if (!head.AsSpan().StartsWith("<?xml"u8))
        {
            return utf8;
        }

        using var reader = new XmlTextReader(new MemoryStream(head));
        reader.DtdProcessing = DtdProcessing.Prohibit;
        reader.XmlResolver = null;
        try
        {
            reader.Read();
        }
        catch (XmlException ex) when (ex.Message.Length > UntrustedXml.MaximumMessageLength)
        {
            throw UntrustedXmlReader.Shorten(ex);
        }

        return reader.Encoding is null or UTF8Encoding ? utf8 : reader.Encoding;
    }

    /// <inheritdoc/>
    public override int Read(char[] buffer, int index, int count)
    {
        try
        {
            return base.Read(buffer, index, count);
        }
        catch (DecoderFallbackException ex)
        {
            throw new XmlException("Invalid character in the given encoding.", ex);
        }
    }
}
