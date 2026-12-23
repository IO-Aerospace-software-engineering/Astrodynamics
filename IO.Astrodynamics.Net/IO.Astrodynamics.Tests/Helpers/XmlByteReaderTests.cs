// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using IO.Astrodynamics.Helpers;
using Xunit;

namespace IO.Astrodynamics.Tests.Helpers;

/// <summary>
/// <see cref="XmlByteReader"/> against the reader of .NET on the same bytes: the same nodes, or the same refusal at the same
/// line and position.
/// </summary>
public class XmlByteReaderTests
{
    private const string Body = "<a b=\"é\">\r\n  <c>€ 😀 日本</c>\n<d/>\r</a>";
    private static readonly Encoding Latin1 = Encoding.Latin1;

    private static byte[] Bytes(params object[] parts) => parts.SelectMany(p => p switch
    {
        byte[] bytes => bytes,
        string text => new UTF8Encoding(false).GetBytes(text),
        _ => throw new ArgumentException("A part is bytes or a text.", nameof(parts))
    }).ToArray();

    // The four byte orders of a 32-bit character
    private static byte[] Ucs4(string text, params int[] order) => text.EnumerateRunes()
        .SelectMany(r => order.Select(shift => (byte)(r.Value >> (8 * shift)))).ToArray();

    private static string Long(int length) => new('x', length);

    public static TheoryData<string> Cases => new(Documents.Keys);

    private static readonly Dictionary<string, byte[]> Documents = new()
    {
        ["utf-8"] = Bytes(Body),
        ["utf-8 with a mark"] = Bytes("\uFEFF", Body),
        ["utf-8 with two marks"] = Bytes("\uFEFF\uFEFF", Body),
        ["utf-8 declared"] = Bytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n", Body),
        ["utf-8 with a mark, declared"] = Bytes("\uFEFF<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>", Body),
        ["declaration without an encoding"] = Bytes("<?xml version='1.0'?>", Body),
        ["declaration of blanks"] = Bytes("<?xml\r\n\tversion='1.0'", new string(' ', 9000), "encoding='utf-8'?>", Body),
        ["processing instruction first"] = Bytes("<?xml-stylesheet href='a'?>", Body),
        ["comment first"] = Bytes("<!--é-->", Body),
        ["blanks first"] = Bytes("  \n", Body),
        ["blank before the declaration"] = Bytes(" <?xml version='1.0'?>", Body),
        ["utf-16 with a mark"] = Bytes(Encoding.Unicode.GetPreamble(), Encoding.Unicode.GetBytes(Body)),
        ["utf-16 without a mark"] = Encoding.Unicode.GetBytes(Body),
        ["utf-16 declared"] = Bytes(Encoding.Unicode.GetPreamble(),
            Encoding.Unicode.GetBytes("<?xml version=\"1.0\" encoding=\"utf-16\"?>" + Body)),
        ["utf-16 declared without a mark"] = Encoding.Unicode.GetBytes("<?xml version=\"1.0\" encoding=\"utf-16\"?>" + Body),
        ["utf-16 of an odd length"] = Bytes(Encoding.Unicode.GetPreamble(), Encoding.Unicode.GetBytes("<a/>"), new byte[] { 0x20 }),
        ["utf-16 big endian with a mark"] = Bytes(Encoding.BigEndianUnicode.GetPreamble(), Encoding.BigEndianUnicode.GetBytes(Body)),
        ["utf-16 big endian without a mark"] = Encoding.BigEndianUnicode.GetBytes(Body),
        ["utf-16 big endian declared"] = Bytes(Encoding.BigEndianUnicode.GetPreamble(),
            Encoding.BigEndianUnicode.GetBytes("<?xml version=\"1.0\" encoding=\"utf-16\"?>" + Body)),
        ["ucs-4 1234 with a mark"] = Ucs4("\uFEFF" + Body, 3, 2, 1, 0),
        ["ucs-4 1234"] = Ucs4(Body, 3, 2, 1, 0),
        ["ucs-4 4321 with a mark"] = Ucs4("\uFEFF" + Body, 0, 1, 2, 3),
        ["ucs-4 4321"] = Ucs4(Body, 0, 1, 2, 3),
        ["ucs-4 2143 with a mark"] = Ucs4("\uFEFF" + Body, 2, 3, 0, 1),
        ["ucs-4 2143"] = Ucs4(Body, 2, 3, 0, 1),
        ["ucs-4 3412 with a mark"] = Ucs4("\uFEFF" + Body, 1, 0, 3, 2),
        ["ucs-4 3412"] = Ucs4(Body, 1, 0, 3, 2),
        ["ucs-4 declared"] = Ucs4("\uFEFF<?xml version=\"1.0\" encoding=\"ucs-4\"?>" + Body, 0, 1, 2, 3),
        ["ucs-4 of several buffers, characters above U+FFFF"] = Ucs4("\uFEFF<a>" + string.Concat(Enumerable.Repeat("x😀", 9000)) + "</a>", 0, 1, 2, 3),
        ["ucs-4 1234 of several buffers"] = Ucs4("<a>" + string.Concat(Enumerable.Repeat("😀", 9000)) + "</a>", 3, 2, 1, 0),
        ["utf-8 with a mark, latin-1 declared"] = Bytes("\uFEFF<?xml version=\"1.0\" encoding=\"iso-8859-1\"?>\n<a>b</a>"),
        ["utf-8 with a mark, ascii declared"] = Bytes("\uFEFF<?xml version=\"1.0\" encoding=\"us-ascii\"?><a>b</a>"),
        ["invalid byte after a mark"] = Bytes("\uFEFF<abc>", new byte[] { 0xFF }),
        ["latin-1 declared"] = Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"iso-8859-1\"?><a>é</a>"),
        ["latin-1 not declared"] = Latin1.GetBytes("<a>\n<b>abc é</b></a>"),
        ["latin-1 declared utf-8"] = Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<a>\r\n<b>abc é</b></a>"),
        ["ascii declared, a byte above 127"] = Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"us-ascii\"?><a>é</a>"),
        ["utf-16 declared on utf-8 bytes"] = Bytes("<?xml version=\"1.0\" encoding=\"utf-16\"?>", Body),
        ["unknown encoding"] = Bytes("<?xml version=\"1.0\" encoding=\"no-such\"?>", Body),
        ["malformed declaration"] = Bytes("<?xml version=\"1.0\" encodin=\"utf-8\"?>", Body),
        ["unfinished declaration"] = Bytes("<?xml version=\"1.0\""),
        ["empty"] = [],
        ["one byte"] = [(byte)'<'],
        ["two bytes"] = Bytes("<a"),
        ["a mark alone"] = Bytes("\uFEFF"),
        ["three bytes of utf-16"] = [0xFF, 0xFE, 0x3C],
        ["no markup"] = Bytes("abc"),
        ["invalid byte in the root name"] = Bytes("<a", new byte[] { 0xFF }, "/>"),
        ["invalid byte first"] = Bytes(new byte[] { 0xFF }, "<a/>"),
        ["invalid byte after an error"] = Bytes("<a><b></a>", new byte[] { 0xFF }),
        ["truncated character at the end"] = Bytes("<a/>\n", new byte[] { 0xE2, 0x82 }),
        ["overlong character"] = Bytes("<abc>\n\n", new byte[] { 0xC0, 0x80 }, "</a>"),
        ["surrogate in utf-8"] = Bytes("<abc>\n\n", new byte[] { 0xED, 0xA0, 0x80 }, "</a>"),
        ["long text"] = Bytes("<a>", Long(100_000), "é</a>")
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void ReadsTheDocumentOfTheReaderOfDotNet(string name)
    {
        var bytes = Documents[name];
        Assert.Equal(Nodes(() => XmlReader.Create(new MemoryStream(bytes))), Nodes(() => XmlReader.Create(new XmlByteReader(new MemoryStream(bytes)))));
    }

    // Refused by both, each with its own message
    [Fact]
    public void RefusesWhatTheReaderOfDotNetRefuses()
    {
        byte[][] documents =
        [
            Bytes(Encoding.Unicode.GetPreamble(), Encoding.Unicode.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>" + Body)),
            [0x4C, 0x6F, 0xA7, 0x94, 0x93, 0x40], // EBCDIC
            Bytes(Encoding.Unicode.GetPreamble(), Encoding.Unicode.GetBytes("<a>"), new byte[] { 0x00, 0xD8 }, Encoding.Unicode.GetBytes("</a>"))
        ];
        foreach (var bytes in documents)
        {
            Assert.Throws<XmlException>(() => ReadWithDotNet(bytes));
            Assert.Throws<XmlException>(() => UntrustedXml.Load(new XmlByteReader(new MemoryStream(bytes))));
        }

        static void ReadWithDotNet(byte[] bytes)
        {
            using var reader = XmlReader.Create(new MemoryStream(bytes));
            while (reader.Read())
            {
            }
        }
    }

    // In the four byte orders, with a declaration or without it, whatever the pieces the stream gives
    [Fact]
    public void AnUcs4DocumentIsReadInPieces()
    {
        foreach (var order in new int[][] { [3, 2, 1, 0], [0, 1, 2, 3], [2, 3, 0, 1], [1, 0, 3, 2] })
        {
            foreach (var declaration in new[] { "", "<?xml version=\"1.0\" encoding=\"ucs-4\"?>" })
            {
                var text = declaration + Body;
                using var reader = new XmlByteReader(new Pieces(Ucs4("\uFEFF" + text, order)));
                Assert.Equal(text, reader.ReadToEnd());

                var invalid = Ucs4("\uFEFF" + declaration + "<a>\n<b>", order).Concat(order.Select(s => (byte)(0x110000 >> (8 * s)))).ToArray();
                var exception = Assert.Throws<XmlException>(() => new XmlByteReader(new MemoryStream(invalid)).ReadToEnd());
                Assert.Equal((2, 4), (exception.LineNumber, exception.LinePosition));
            }
        }
    }

    // A character of three bytes cut by the first buffer, of 64 bytes, and by the next ones
    [Theory]
    [InlineData(30)]
    [InlineData(6000)]
    [InlineData(20_000)]
    public void AnInvalidByteAfterCharactersOfSeveralBytesIsAtItsPosition(int length)
    {
        foreach (var start in new[] { "<omm>", "<omm>a", "<omm>ab" })
        {
            var bytes = Bytes(start, new string('€', length), new byte[] { 0xFF });
            var exception = Assert.Throws<XmlException>(() => new XmlByteReader(new MemoryStream(bytes)).ReadToEnd());
            Assert.Equal((1, start.Length + length + 1), (exception.LineNumber, exception.LinePosition));
        }
    }

    // Around the size of the buffer of this reader and of the first ones of .NET, on one line and on several, with a
    // character of three bytes before the invalid one so that a buffer cuts it
    [Theory]
    [InlineData(4090)]
    [InlineData(8185)]
    [InlineData(16376)]
    [InlineData(32760)]
    public void AnInvalidByteIsAtItsLineAndPosition(int start)
    {
        for (int length = start; length < start + 12; length++)
        {
            foreach (var line in new[] { "", "\n", "\r", "\r\n" })
            {
                var bytes = Bytes("<a>", Long(length - 10), line, "xy€", new byte[] { 0xE2, 0x28 }, "</a>");
                var exception = Assert.Throws<XmlException>(() => new XmlByteReader(new MemoryStream(bytes)).ReadToEnd());
                Assert.Equal((line.Length == 0 ? 1 : 2, line.Length == 0 ? length - 10 + 3 + 3 + 1 : 4),
                    (exception.LineNumber, exception.LinePosition));
                Assert.StartsWith("Invalid character in the given encoding.", exception.Message);
            }
        }
    }

    [Fact]
    public void AStreamOfSmallPiecesFillsTheBufferAsked()
    {
        var text = "<a>" + Long(40_000) + "é</a>";
        using var reader = new XmlByteReader(new Pieces(Bytes(text)));
        Assert.Equal('<', (char)reader.Peek());
        Assert.Equal('<', (char)reader.Read());
        var buffer = new char[text.Length + 10];
        Assert.Equal(30_000, reader.Read(buffer, 0, 30_000));
        Assert.Equal(text.Length - 30_001, reader.Read(buffer, 30_000, buffer.Length - 30_000));
        Assert.Equal(text[1..], new string(buffer, 0, text.Length - 1));
        Assert.Equal(-1, reader.Peek());
        Assert.Equal(-1, reader.Read());
        Assert.Equal(0, reader.Read(buffer, 0, 1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheStreamIsClosedUnlessItIsLeftOpen(bool leaveOpen)
    {
        var stream = new MemoryStream(Bytes(Body));
        new XmlByteReader(stream, leaveOpen).Dispose();
        Assert.Equal(leaveOpen, stream.CanRead);

        var refused = new MemoryStream(Documents["unknown encoding"]);
        Assert.Throws<XmlException>(() => new UntrustedXmlReader(new XmlByteReader(refused, leaveOpen), UntrustedXml.Settings()));
        Assert.Equal(leaveOpen, refused.CanRead);
    }

    private static List<string> Nodes(Func<XmlReader> open)
    {
        var nodes = new List<string>();
        try
        {
            using var reader = open();
            while (reader.Read())
            {
                var position = (IXmlLineInfo)reader;
                // The declaration is read from characters, whatever encoding it names
                nodes.Add($"{reader.NodeType} {reader.Name} {reader.Value} {position.LineNumber}:{position.LinePosition}");
                while (reader.MoveToNextAttribute())
                {
                    nodes.Add($"{reader.Name}={reader.Value}");
                }
            }
        }
        catch (XmlException ex)
        {
            nodes.Add(ex.Message);
        }

        return nodes;
    }

    // A stream that gives three bytes at most, as a network may
    private sealed class Pieces(byte[] bytes) : MemoryStream(bytes)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, System.Math.Min(count, 3));

        public override int Read(Span<byte> buffer) => base.Read(buffer[..System.Math.Min(buffer.Length, 3)]);
    }
}
