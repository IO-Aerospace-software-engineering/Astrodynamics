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
/// <see cref="XmlByteReader"/> against the reader of .NET on the same bytes: the same nodes, or a refusal by both.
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

    // UTF-32, by the shift of each byte
    private static byte[] Utf32(string text, params int[] order) => text.EnumerateRunes()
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
        ["utf-16 big endian with a mark"] = Bytes(Encoding.BigEndianUnicode.GetPreamble(), Encoding.BigEndianUnicode.GetBytes(Body)),
        ["utf-16 big endian without a mark"] = Encoding.BigEndianUnicode.GetBytes(Body),
        ["utf-16 big endian declared"] = Bytes(Encoding.BigEndianUnicode.GetPreamble(),
            Encoding.BigEndianUnicode.GetBytes("<?xml version=\"1.0\" encoding=\"utf-16\"?>" + Body)),
        ["utf-32 big endian with a mark"] = Utf32("\uFEFF" + Body, 3, 2, 1, 0),
        ["utf-32 big endian"] = Utf32(Body, 3, 2, 1, 0),
        ["utf-32 with a mark"] = Utf32("\uFEFF" + Body, 0, 1, 2, 3),
        ["utf-32"] = Utf32(Body, 0, 1, 2, 3),
        ["utf-32 declared"] = Utf32("\uFEFF<?xml version=\"1.0\" encoding=\"ucs-4\"?>" + Body, 0, 1, 2, 3),
        ["utf-32 of several buffers, characters above U+FFFF"] = Utf32("\uFEFF<a>" + string.Concat(Enumerable.Repeat("x😀", 9000)) + "</a>", 0, 1, 2, 3),
        ["utf-32 big endian of several buffers"] = Utf32("<a>" + string.Concat(Enumerable.Repeat("😀", 9000)) + "</a>", 3, 2, 1, 0),
        ["utf-8 with a mark, latin-1 declared"] = Bytes("\uFEFF<?xml version=\"1.0\" encoding=\"iso-8859-1\"?>\n<a>b</a>"),
        ["utf-8 with a mark, ascii declared"] = Bytes("\uFEFF<?xml version=\"1.0\" encoding=\"us-ascii\"?><a>b</a>"),
        ["latin-1 declared"] = Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"iso-8859-1\"?><a>é</a>"),
        ["ascii declared, a byte above 127"] = Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"us-ascii\"?><a>é</a>"),
        ["empty"] = [],
        ["one byte"] = [(byte)'<'],
        ["two bytes"] = Bytes("<a"),
        ["a mark alone"] = Bytes("\uFEFF"),
        ["no markup"] = Bytes("abc"),
        ["long text"] = Bytes("<a>", Long(100_000), "é</a>")
    };

    public static TheoryData<string> RefusedCases => new(Refused.Keys);

    private static readonly Dictionary<string, byte[]> Refused = new()
    {
        ["invalid byte after a mark"] = Bytes("\uFEFF<abc>", new byte[] { 0xFF }),
        ["latin-1 not declared"] = Latin1.GetBytes("<a>\n<b>abc é</b></a>"),
        ["latin-1 declared utf-8"] = Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<a>\r\n<b>abc é</b></a>"),
        ["invalid byte in the root name"] = Bytes("<a", new byte[] { 0xFF }, "/>"),
        ["invalid byte first"] = Bytes(new byte[] { 0xFF }, "<a/>"),
        ["invalid byte after an error"] = Bytes("<a><b></a>", new byte[] { 0xFF }),
        ["overlong character"] = Bytes("<abc>\n\n", new byte[] { 0xC0, 0x80 }, "</a>"),
        ["surrogate in utf-8"] = Bytes("<abc>\n\n", new byte[] { 0xED, 0xA0, 0x80 }, "</a>"),
        ["utf-16 declared on utf-8 bytes"] = Bytes("<?xml version=\"1.0\" encoding=\"utf-16\"?>", Body),
        ["unknown encoding"] = Bytes("<?xml version=\"1.0\" encoding=\"no-such\"?>", Body),
        ["malformed declaration"] = Bytes("<?xml version=\"1.0\" encodin=\"utf-8\"?>", Body),
        ["unfinished declaration"] = Bytes("<?xml version=\"1.0\""),
        ["three bytes of utf-16"] = [0xFF, 0xFE, 0x3C],
        ["ebcdic"] = [0x4C, 0x6F, 0xA7, 0x94, 0x93, 0x40],
        ["unpaired surrogate in utf-16"] = Bytes(Encoding.Unicode.GetPreamble(), Encoding.Unicode.GetBytes("<a>"), new byte[] { 0x00, 0xD8 },
            Encoding.Unicode.GetBytes("</a>")),
        ["character above U+10FFFF in utf-32"] = Bytes(Utf32("\uFEFF<a>", 0, 1, 2, 3), new byte[] { 0, 0, 0x11, 0 }, Utf32("</a>", 0, 1, 2, 3)),
        ["invalid byte far away"] = Bytes("<a>", Long(40_000), "€", new byte[] { 0xE2, 0x28 }, "</a>")
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void ReadsTheDocumentOfTheReaderOfDotNet(string name)
    {
        var bytes = Documents[name];
        Assert.Equal(Nodes(() => XmlReader.Create(new MemoryStream(bytes))), Nodes(() => XmlReader.Create(XmlByteReader.Open(new MemoryStream(bytes)))));
    }

    // Refused by both, each with its own message
    [Theory]
    [MemberData(nameof(RefusedCases))]
    public void RefusesWhatTheReaderOfDotNetRefuses(string name)
    {
        var bytes = Refused[name];
        Assert.Throws<XmlException>(() =>
        {
            using var reader = XmlReader.Create(new MemoryStream(bytes));
            while (reader.Read())
            {
            }
        });
        Assert.Throws<XmlException>(() => UntrustedXml.Load(XmlByteReader.Open(new MemoryStream(bytes))));
    }

    // The reader of .NET drops the bytes of an unfinished character at the end
    [Fact]
    public void AFileThatEndsWithinACharacterIsRefused()
    {
        foreach (var bytes in new[]
                 {
                     Bytes("<a/>\n", new byte[] { 0xE2, 0x82 }),
                     Bytes(Encoding.Unicode.GetPreamble(), Encoding.Unicode.GetBytes("<a/>"), new byte[] { 0x20 })
                 })
        {
            Assert.Throws<XmlException>(() => UntrustedXml.Load(XmlByteReader.Open(new MemoryStream(bytes))));
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void ADocumentIsReadFromThePositionOfItsStreamAndFromPieces(string name)
    {
        var bytes = Documents[name];
        var expected = Nodes(() => XmlReader.Create(XmlByteReader.Open(new MemoryStream(bytes))));
        var stream = new MemoryStream(Bytes("<b/>", bytes)) { Position = 4 };
        Assert.Equal(expected, Nodes(() => XmlReader.Create(XmlByteReader.Open(stream))));
        Assert.Equal(expected, Nodes(() => XmlReader.Create(XmlByteReader.Open(new Pieces(bytes)))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheStreamIsClosedUnlessItIsLeftOpen(bool leaveOpen)
    {
        var stream = new MemoryStream(Bytes(Body));
        XmlByteReader.Open(stream, leaveOpen).Dispose();
        Assert.Equal(leaveOpen, stream.CanRead);

        var refused = new MemoryStream(Refused["unknown encoding"]);
        Assert.Throws<XmlException>(() => XmlByteReader.Open(refused, leaveOpen));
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

    // A stream that gives three bytes at most and does not go back, as a network
    private sealed class Pieces(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;

        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, System.Math.Min(count, 3));

        public override int Read(Span<byte> buffer) => base.Read(buffer[..System.Math.Min(buffer.Length, 3)]);
    }
}
