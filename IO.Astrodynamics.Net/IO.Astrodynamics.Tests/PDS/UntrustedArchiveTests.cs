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

    [Fact]
    public void TheMessagesAreBounded()
    {
        var name = Repeat("a", 100_000);
        Assert.All(Validate(Inside($"<{name}/>")), m => Assert.InRange(m.Length, 1, 2000));
        Assert.InRange(Assert.Throws<XmlException>(() => Validate($"<a></{name}>")).Message.Length, 1, 2100);
    }
}
