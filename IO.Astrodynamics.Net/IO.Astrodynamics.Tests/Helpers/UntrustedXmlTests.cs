// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using IO.Astrodynamics.Helpers;
using Xunit;

namespace IO.Astrodynamics.Tests.Helpers;

public class UntrustedXmlTests
{
    private static string Nested(int depth) =>
        string.Concat(Enumerable.Repeat("<a>", depth)) + string.Concat(Enumerable.Repeat("</a>", depth));

    [Fact]
    public void TheDeepestDocumentIsLoaded()
    {
        var document = UntrustedXml.Load(new StringReader(Nested(UntrustedXml.MaximumDepth)));
        Assert.Equal(UntrustedXml.MaximumDepth, document.Descendants().Count());
    }

    [Fact]
    public void ADeeperDocumentIsRefusedAtItsElement()
    {
        var exception = Assert.Throws<XmlRefusedException>(() => UntrustedXml.Load(new StringReader("\n" + Nested(UntrustedXml.MaximumDepth + 1))));
        Assert.Equal((2, UntrustedXml.MaximumDepth * 3 + 2), (exception.LineNumber, exception.LinePosition));
        Assert.Contains("64", exception.Message);
    }

    [Theory]
    [InlineData("<!DOCTYPE a><a/>")]
    [InlineData("<!DOCTYPE a [<!ENTITY b 'c'>]><a>&b;</a>")]
    [InlineData("<!DOCTYPE a SYSTEM 'file:///no-such-file.dtd'><a/>")]
    [InlineData("<!--c--><!DOCTYPE a PUBLIC 'p' 'http://localhost:1/a.dtd'><a/>")]
    public void ADocumentTypeDeclarationIsRefused(string xml)
    {
        Assert.Contains("DTD", Assert.Throws<XmlRefusedException>(() => UntrustedXml.Load(new StringReader(xml))).Message);
    }

    // Without a position too, as a document type declaration
    [Theory]
    [InlineData("")]
    [InlineData("<a>")]
    [InlineData("<a><!DOCTYPE a></a>")]
    [InlineData("<a>&b;</a>")]
    public void AMalformedDocumentIsNotARefusedOne(string xml)
    {
        Assert.IsType<XmlException>(Record.Exception(() => UntrustedXml.Load(new StringReader(xml))));
    }

    [Fact]
    public void AShortMessageIsKept()
    {
        var message = "The 'a' " + new string('b', UntrustedXml.MaximumMessageLength - 8);
        Assert.Same(message, UntrustedXml.Shorten(message));
        Assert.Null(UntrustedXml.Shorten((string)null));
    }

    [Fact]
    public void ALongQuoteIsShortenedToItsEnds()
    {
        var shortened = UntrustedXml.Shorten($"The element '{"start" + new string('b', 100_000) + "end"}' of 'c' is invalid.");
        Assert.InRange(shortened.Length, 200, 240);
        Assert.StartsWith("The element 'startbbb", shortened);
        Assert.Contains("[... 100008 characters ...]", shortened);
        Assert.EndsWith("bbbend' of 'c' is invalid.", shortened);
    }

    // Of any text, quotes and surrogate pairs included, whatever its length
    [Fact]
    public void AMessageStaysBounded()
    {
        foreach (var unit in new[] { "a", "'", "' ", "a'", "😀", "'😀" })
        {
            foreach (int count in new[] { 2001, 2002, 2003, 50_000 })
            {
                var shortened = UntrustedXml.Shorten(string.Concat(Enumerable.Repeat(unit, count)));
                Assert.InRange(shortened.Length, 1, UntrustedXml.MaximumMessageLength);
                new UTF8Encoding(false, true).GetBytes(shortened);
            }
        }
    }

    [Fact]
    public void TheMessageOfALongNameKeepsItsPositionOnce()
    {
        var xml = "<a>\n</" + new string('b', 100_000) + ">";
        var exception = Assert.Throws<XmlException>(() => UntrustedXml.Load(new StringReader(xml)));
        Assert.InRange(exception.Message.Length, 100, 500);
        Assert.Equal((2, 3), (exception.LineNumber, exception.LinePosition));
        Assert.EndsWith(" Line 2, position 3.", exception.Message);
        Assert.Equal(1, exception.Message.Split("Line 2, position 3").Length - 1);
        Assert.Null(exception.InnerException);
    }

    // A token longer than the buffer of the reader is parsed again from its start at each refill, so the number of the
    // refills must grow with the logarithm of its length: 4096 or 8192 bytes at a time on a stream, all it can hold on these
    // characters, whatever pieces the stream gives. The text of an element or an attribute is not such a
    // token, and streams.
    [Theory]
    [InlineData("<a>&#", "0", "65;</a>")]
    [InlineData("<a", " ", "/>")]
    [InlineData("<", "a", "/>")]
    public void TheRefillsOfALongTokenGrowWithTheLogarithmOfItsLength(string start, string unit, string end)
    {
        int Refills(int length)
        {
            var bytes = Encoding.UTF8.GetBytes(start + string.Concat(Enumerable.Repeat(unit, length)) + end);
            var counter = new Counter(XmlByteReader.Open(new MemoryStream(bytes)));
            UntrustedXml.Load(counter);
            return counter.Reads;
        }

        int refills = Refills(500_000);
        Assert.InRange(refills, 1, 20);
        Assert.InRange(Refills(4_000_000), refills, refills + 5);
    }

    // The base class adds the nodes one by one, at the square of their number: 15 GB allocated for 1.6 MB of sections
    [Fact]
    public void AStringOfManySectionsIsReadAtTheCostOfItsLength()
    {
        const int count = 100_000;
        var xml = "<a>" + string.Concat(Enumerable.Repeat("<![CDATA[b]]>", count)) + "<c/></a>";
        using var reader = new UntrustedXmlReader(new StringReader(xml), UntrustedXml.Settings());
        reader.MoveToContent();
        long before = GC.GetAllocatedBytesForCurrentThread();
#pragma warning disable CS0618 // The serializer reads each text through it
        Assert.Equal(new string('b', count), reader.ReadString());
#pragma warning restore CS0618
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 20_000_000);
        Assert.Equal("c", reader.Name);
    }

    [Theory]
    [InlineData("<a/>")]
    [InlineData("<a></a>")]
    [InlineData("<a>b<!---->c</a>")]
    [InlineData("<a> b<![CDATA[c]]> \n<d/>e</a>")]
    [InlineData("<a><d/>e</a>")]
    [InlineData("<a b='c'>d</a>")]
    public void AStringIsThatOfDotNet(string xml)
    {
        static string Read(XmlReader reader)
        {
#pragma warning disable CS0618
            var before = reader.ReadString();
            reader.MoveToContent();
            reader.MoveToFirstAttribute();
            return $"{before}|{reader.ReadString()}|{reader.NodeType}|{reader.Name}|{reader.ReadString()}|{reader.NodeType}";
#pragma warning restore CS0618
        }

        using var expected = XmlReader.Create(new StringReader(xml), UntrustedXml.Settings());
        using var actual = new UntrustedXmlReader(new StringReader(xml), UntrustedXml.Settings());
        Assert.Equal(Read(expected), Read(actual));
    }

    // In use by an element or an attribute; one only declared costs its length once
    [Fact]
    public void ALongNamespaceInUseIsRefused()
    {
        var limit = new string('n', UntrustedXml.MaximumNamespaceLength);
        foreach (var body in new[] { "<x:b/>", "<b x:c=''/>", "<b d='' x:c=''/>" })
        {
            Assert.NotNull(UntrustedXml.Load(new StringReader($"<a xmlns:x='{limit}'>{body}</a>")));
            var refusal = Assert.Throws<XmlRefusedException>(() => UntrustedXml.Load(new StringReader($"<a xmlns:x='{limit}n'>\n{body}</a>")));
            Assert.StartsWith("The document uses a namespace whose name is longer than 1000 characters, which is not accepted.", refusal.Message);
            Assert.Equal((2, 2), (refusal.LineNumber, refusal.LinePosition));
        }

        Assert.NotNull(UntrustedXml.Load(new StringReader($"<a xmlns:x='{limit}n'><b/></a>")));
    }

    // The reader of .NET reads the first characters when it is created, before anyone holds the reader to dispose
    [Fact]
    public void AFileRefusedAtItsFirstCharacterIsClosed()
    {
        foreach (var bytes in new[] { new byte[] { 0x80, 0x3C }, Encoding.UTF8.GetBytes("<?xml version='1.0' encoding='no-such'?><a/>") })
        {
            var stream = new MemoryStream(bytes);
            Assert.Throws<XmlException>(() => new UntrustedXmlReader(XmlByteReader.Open(stream), UntrustedXml.Settings()));
            Assert.False(stream.CanRead);
        }
    }

    [Fact]
    public void AnExceptionIsShortenedAlongItsChain()
    {
        var text = new string('a', 5000);
        var kept = new InvalidOperationException("a", new FormatException("b", new XmlException(text)));
        Assert.Same(kept, UntrustedXml.Shorten(kept));

        var shortened = UntrustedXml.Shorten(new InvalidOperationException("a", new OverflowException("b", new FormatException(text))));
        Assert.Equal("a", Assert.IsType<InvalidOperationException>(shortened).Message);
        Assert.Equal("b", Assert.IsType<OverflowException>(shortened.InnerException).Message);
        Assert.InRange(Assert.IsType<FormatException>(shortened.InnerException!.InnerException).Message.Length, 1000, 2000);
    }

    // The reader is that of .NET, member by member
    [Fact]
    public void TheReaderIsThatOfDotNet()
    {
        const string xml = "<a xmlns:p='u' b='1' p:c='2&amp;3'>\n<p:d/>text</a>";
        static string State(XmlReader r) => string.Join('|', r.NodeType, r.Name, r.LocalName, r.NamespaceURI, r.Prefix, r.Value, r.Depth,
            r.BaseURI, r.XmlSpace, r.XmlLang, r.CanReadBinaryContent, r.IsEmptyElement, r.AttributeCount, r.EOF, r.ReadState, ((IXmlLineInfo)r).HasLineInfo(),
            ((IXmlLineInfo)r).LineNumber, ((IXmlLineInfo)r).LinePosition);
        using var expected = XmlReader.Create(new StringReader(xml), UntrustedXml.Settings());
        using var actual = new UntrustedXmlReader(new StringReader(xml), UntrustedXml.Settings());
        Assert.False(actual.Settings!.IgnoreWhitespace);
        Assert.Equal(DtdProcessing.Prohibit, actual.Settings.DtdProcessing);
        Assert.NotNull(actual.NameTable);
        Assert.Equal(State(expected), State(actual));

        Func<XmlReader, object>[] calls =
        [
            r => r.Read(), r => r.GetAttribute("b"), r => r.GetAttribute("c", "u"), r => r.GetAttribute(1), r => r.LookupNamespace("p"),
            r => r.MoveToAttribute("b"), r => r.MoveToAttribute("c", "u"), r => r.ReadAttributeValue(), r => r.MoveToFirstAttribute(),
            r => r.MoveToNextAttribute(), r => r.MoveToElement(), r => r.Read(), r => r.Read(), r => r.Read(), r => r.Read(), r => r.Read()
        ];
        foreach (var call in calls)
        {
            Assert.Equal(call(expected), call(actual));
            Assert.Equal(State(expected), State(actual));
        }

        Assert.Throws<InvalidOperationException>(actual.ResolveEntity);
    }

    [Fact]
    public void AStreamIsReadFromItsPosition()
    {
        var stream = new MemoryStream("abc<d/>"u8.ToArray()) { Position = 3 };
        var open = UntrustedXml.Buffered(stream);
        Assert.Equal("<d/>", open().ReadToEnd());
        Assert.Equal("<d/>", open().ReadToEnd());
    }

    private sealed class Counter(TextReader reader) : TextReader
    {
        internal int Reads { get; private set; }

        public override int Read(char[] buffer, int index, int count)
        {
            Reads++;
            return reader.Read(buffer, index, count);
        }

        public override int Read(Span<char> buffer)
        {
            Reads++;
            return reader.Read(buffer);
        }
    }
}
