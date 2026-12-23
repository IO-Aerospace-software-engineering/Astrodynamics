// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using IO.Astrodynamics.Pds.V4.MissionInformation;
using Xunit;

namespace IO.Astrodynamics.Tests.PDS;

/// <summary>The read of a PDS archive nobody checked: the refusals and the bounds of the CCSDS messages.</summary>
public class UntrustedArchiveTests
{
    private const string Valid = "PDS/MissionInformation/test1_VALID.xml";

    private static string Xml => System.IO.File.ReadAllText(Valid);

    private static string Repeat(string text, int count) => new StringBuilder(text.Length * count).Insert(0, text, count).ToString();

    // Before the end of the root
    private static string Inside(string content) => Xml.Insert(Xml.LastIndexOf("</", StringComparison.Ordinal), content);

    private static string[] Validate(string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return new PdsMissionInformation().ValidateArchive(stream);
    }

    private static Exception LoadError(string xml)
    {
        var file = new FileInfo(Path.GetTempFileName());
        try
        {
            System.IO.File.WriteAllText(file.FullName, xml);
            return Xunit.Record.Exception(() => new PdsMissionInformation().LoadArchive(file));
        }
        finally
        {
            file.Delete();
        }
    }

    [Fact]
    public void ADocumentTypeDeclarationIsRefused()
    {
        var xml = "<!DOCTYPE a [<!ENTITY b 'c'>]>" + Xml[Xml.IndexOf("<v1:Mission", StringComparison.Ordinal)..];
        Assert.Contains("DTD", Assert.ThrowsAny<XmlException>(() => Validate(xml)).Message);
        Assert.Contains("DTD", Assert.IsAssignableFrom<XmlException>(LoadError(xml)).Message);
    }

    [Fact]
    public void ElementsNestedTooDeepAreRefused()
    {
        var xml = Inside(Repeat("<a>", 20_000) + Repeat("</a>", 20_000));
        Assert.Contains("nests more than 64 elements", Assert.ThrowsAny<XmlException>(() => Validate(xml)).Message);
        Assert.Contains("nests more than 64 elements", Assert.IsAssignableFrom<XmlException>(LoadError(xml)).Message);
        Assert.Null(LoadError(Inside(Repeat("<a>", 63) + Repeat("</a>", 63))));
    }

    [Fact]
    public void AMalformedArchiveKeepsItsExceptions()
    {
        var xml = Xml[..^8];
        Assert.IsType<XmlException>(Xunit.Record.Exception(() => Validate(xml)));
        Assert.IsType<XmlException>(Assert.IsType<InvalidOperationException>(LoadError(xml)).InnerException);
        Assert.IsType<ArgumentException>(LoadError("<a/>"));
        Assert.Throws<ArgumentNullException>(() => new PdsMissionInformation().ValidateArchive((Stream)null));
    }

    // A root of no schema has one error; the errors of a known root are one per attribute the schema does not know
    [Fact]
    public void TheValidationStopsAfterAHundredErrors()
    {
        int end = Xml.IndexOf('>', Xml.IndexOf("<v1:Mission", StringComparison.Ordinal));
        string WithAttributes(int count) => Xml.Insert(end, string.Concat(Enumerable.Range(0, count).Select(i => $" a{i}=''")));

        Assert.Equal(99, Validate(WithAttributes(99)).Length);
        var errors = Validate(WithAttributes(5000));
        Assert.Equal(101, errors.Length);
        Assert.Equal("The validation stopped after 100 errors: the archive may hold more.", errors[^1]);
    }

    // The file was read again from its start under a reader that had taken its first 4096 bytes
    [Fact]
    public void AnArchiveIsReadWhereverItsRootStarts()
    {
        Assert.Null(LoadError($"<!--{Repeat("c", 10_000)}-->{Xml}"));
    }

    // The pattern of PDS, 10\.\S+/\S+, tried each slash against the rest of the value: 10 s for 80 kB
    [Fact]
    public void ALongDoiIsValidatedAtTheCostOfItsLength()
    {
        string[] Validated(string doi) => Validate("<External_Reference xmlns='http://pds.nasa.gov/pds4/pds/v1'>" +
                                                   $"<doi>{doi}</doi><reference_text>a</reference_text></External_Reference>");
        Assert.All(new[] { "10.1000/182", "10./a/b", "10.a//", "10.//a" }, doi => Assert.Empty(Validated(doi)));
        Assert.All(new[] { "10./a", "10.a/", "10.a b/c", "11.a/b", "10.ab" }, doi => Assert.NotEmpty(Validated(doi)));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.NotEmpty(Validated("10." + Repeat("/", 500_000) + " "));
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 30); // 0.1 s measured, about 6 min with the pattern of PDS, extrapolated
    }

    [Fact]
    public void ALongNamespaceInUseIsRefused()
    {
        var xml = Inside($"<x:a xmlns:x='{Repeat("n", 1001)}'/>");
        Assert.Contains("longer than 1000", Assert.ThrowsAny<XmlException>(() => Validate(xml)).Message);
        Assert.Contains("longer than 1000", Assert.IsAssignableFrom<XmlException>(LoadError(xml)).Message);
    }

    // The serializer and the validation quote a value .NET cannot convert
    [Fact]
    public void TheMessagesOfAValueAreBounded()
    {
        var text = Repeat("t", 100_000);
        foreach (var xml in new[]
                 {
                     Xml.Replace(">10</v1:release_number>", $">{text}</v1:release_number>"),
                     Xml.Replace("<v1:release_number", $"<v1:release_number xmlns:i='http://www.w3.org/2001/XMLSchema-instance' i:nil='{text}'"),
                     Xml.Insert(Xml.IndexOf('>'), $" xmlns:i='http://www.w3.org/2001/XMLSchema-instance' i:type='{text}'")
                 })
        {
            Assert.NotEqual(Xml, xml);
            var error = LoadError(xml);
            Assert.IsType<InvalidOperationException>(error);
            for (; error != null; error = error.InnerException)
            {
                Assert.InRange(error.Message.Length, 1, 2100);
            }

            var messages = System.Array.Empty<string>();
            var thrown = Xunit.Record.Exception(() => { messages = Validate(xml); });
            Assert.True(thrown is null or FormatException);
            Assert.All(messages.Append(thrown?.Message ?? ""), m => Assert.InRange(m.Length, 0, 2100));
        }
    }

    public sealed class Binary
    {
        public byte[] Base64 { get; set; }

        [System.Xml.Serialization.XmlElement(DataType = "hexBinary")]
        public byte[] Hex { get; set; }
    }

    private sealed class PdsBinary() : IO.Astrodynamics.Pds.PdsBase<Binary>(new IO.Astrodynamics.Pds.PdsConfiguration());

    // An archive type of the caller, with binary members
    [Fact]
    public void AnArchiveWithBinaryMembersIsRead()
    {
        var pds = new PdsBinary();
        var archive = new Binary { Base64 = Enumerable.Range(0, 5000).Select(i => (byte)i).ToArray(), Hex = [1, 2, 255] };
        var file = new FileInfo(Path.GetTempFileName());
        try
        {
            System.IO.File.WriteAllText(file.FullName, pds.GenerateArchive(archive));
            var read = pds.LoadArchive(file);
            Assert.Equal(archive.Base64, read.Base64);
            Assert.Equal(archive.Hex, read.Hex);
        }
        finally
        {
            file.Delete();
        }
    }

    [Fact]
    public void TheMessagesAreBounded()
    {
        var name = Repeat("a", 100_000);
        Assert.All(Validate(Inside($"<{name}/>")), m => Assert.InRange(m.Length, 1, 2000));
        Assert.InRange(Assert.Throws<XmlException>(() => Validate($"<a></{name}>")).Message.Length, 1, 2100);
    }
}
