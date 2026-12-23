// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Helpers;
using IO.Astrodynamics.Tests.CCSDS.CDM;
using IO.Astrodynamics.Tests.CCSDS.OPM;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS;

/// <summary>
/// The read of a document nobody checked, by the verbs of the three messages: what is refused with the schema check or
/// without it, and what a refusal costs. The bounds are on allocations and on lengths, not on the clock.
/// </summary>
public class UntrustedCcsdsXmlTests
{
    private static readonly CcsdsReadOptions WithoutSchema = new() { ValidateSchema = false };
    private static readonly CcsdsReadOptions WithoutChecks = new() { ValidateSchema = false, ValidateContent = false };

    // A message type: a valid document, its reads, and its exceptions
    private sealed record Message(string Element, string Xml, Func<string, CcsdsReadOptions?, object> Parse,
        Func<string, CcsdsReadOptions?, IEnumerable> ParseAll, Func<string, CcsdsReadOptions?, IEnumerable> LoadAll,
        Func<string, CcsdsReadOptions?, bool> TryParse, Func<string, CcsdsReadOptions?, bool> TryLoad, Func<object, string> Write,
        Type ParseException, Type ValidationException);

    private static readonly Lazy<Dictionary<string, Message>> Messages = new(() =>
    {
        TestKernels.EnsureSolarSystem();
        var omm = File.ReadAllText(NdmDocuments.IssOmmPath);
        var opm = OpmReaderTests.FullOpm().ToXml();
        var cdm = CdmTests.CreateManualEncounterCase().ToCdm(new CdmExportOptions
        {
            CreationDateUtc = new DateTime(2026, 3, 15, 10, 10, 0, DateTimeKind.Utc), Originator = "TEST", MessageId = "UNTRUSTED"
        }).ToXml();
        return new Dictionary<string, Message>
        {
            ["omm"] = new("omm", omm, (x, o) => Omm.Parse(x, o), (x, o) => Omm.ParseAll(x, o), (x, o) => Omm.LoadAll(x, o),
                (x, o) => Omm.TryParse(x, out _, o), (x, o) => Omm.TryLoad(x, out _, o), m => ((Omm)m).ToXml(),
                typeof(OmmParseException), typeof(OmmValidationException)),
            ["opm"] = new("opm", opm, (x, o) => Opm.Parse(x, o), (x, o) => Opm.ParseAll(x, o), (x, o) => Opm.LoadAll(x, o),
                (x, o) => Opm.TryParse(x, out _, o), (x, o) => Opm.TryLoad(x, out _, o), m => ((Opm)m).ToXml(),
                typeof(OpmParseException), typeof(OpmValidationException)),
            ["cdm"] = new("cdm", cdm, (x, o) => Cdm.Parse(x, o), (x, o) => Cdm.ParseAll(x, o), (x, o) => Cdm.LoadAll(x, o),
                (x, o) => Cdm.TryParse(x, out _, o), (x, o) => Cdm.TryLoad(x, out _, o), m => ((Cdm)m).ToXml(),
                typeof(CdmParseException), typeof(CdmValidationException))
        };
    });

    public static TheoryData<string> Types => new("omm", "opm", "cdm");

    public static TheoryData<string, bool> TypesAndModes => new()
    {
        { "omm", true }, { "omm", false }, { "opm", true }, { "opm", false }, { "cdm", true }, { "cdm", false }
    };

    private static string Repeat(string text, int count) => new StringBuilder(text.Length * count).Insert(0, text, count).ToString();

    private static string WithFile(string xml, Func<string, string> use)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, xml);
            return use(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The exception of every read of a document, the same whatever the entry point
    private static Exception Refusal(Message message, string xml, CcsdsReadOptions? options)
    {
        var refusal = Record.Exception(() => message.Parse(xml, options));
        Assert.NotNull(refusal);
        Assert.Equal(refusal.GetType(), Record.Exception(() => message.ParseAll(xml, options))?.GetType());
        Assert.False(message.TryParse(xml, options));
        WithFile(xml, path =>
        {
            Assert.Equal(refusal.GetType(), Record.Exception(() => message.LoadAll(path, options))?.GetType());
            Assert.False(message.TryLoad(path, options));
            return path;
        });
        return refusal;
    }

    private static IEnumerable<Exception> Chain(Exception? exception)
    {
        for (; exception != null; exception = exception.InnerException)
        {
            yield return exception;
        }
    }

    private static List<string> Issues(Exception exception) => exception switch
    {
        OmmValidationException omm => omm.ValidationResult.Issues.Select(i => $"{i.Severity} {i.Message}").ToList(),
        OpmValidationException opm => opm.ValidationResult.Issues.Select(i => $"{i.Severity} {i.Message}").ToList(),
        CdmValidationException cdm => cdm.ValidationResult.Issues.Select(i => $"{i.Severity} {i.Message}").ToList(),
        _ => []
    };

    [Theory]
    [MemberData(nameof(TypesAndModes))]
    public void ADocumentTypeDeclarationIsAParseException(string type, bool schema)
    {
        var message = Messages.Value[type];
        var body = message.Xml[message.Xml.IndexOf("<ndm", StringComparison.Ordinal)..];
        foreach (var declaration in new[] { "<!DOCTYPE ndm>", "<!DOCTYPE ndm [<!ENTITY a 'b'>]>", "<!DOCTYPE ndm SYSTEM 'no-such.dtd'>" })
        {
            var refusal = Refusal(message, declaration + body, schema ? null : WithoutChecks);
            Assert.IsType(message.ParseException, refusal);
            Assert.Contains("document type declaration", refusal.Message);
            Assert.IsType<XmlRefusedException>(refusal.InnerException);
        }
    }

    // No element of the NDM/XML schemas is nillable, so the validation refuses the attribute and converts no value (#1060)
    [Theory]
    [MemberData(nameof(Types))]
    public void AnXsiNilIsAnErrorOfTheSchemaWhateverItsValue(string type)
    {
        var message = Messages.Value[type];
        string WithNil(string nil) => new Regex("OBJECT_NAME(?=>)").Replace(message.Xml,
            $"OBJECT_NAME xmlns:i='http://www.w3.org/2001/XMLSchema-instance' i:nil='{nil}'", 1);

        var expected = Issues(Refusal(message, WithNil("false"), null));
        Assert.Contains("nillable", Assert.Single(expected));
        var refusal = Refusal(message, WithNil("maybe"), null);
        Assert.IsType(message.ValidationException, refusal);
        Assert.Equal(expected, Issues(refusal));
        Assert.Equal(message.Write(message.Parse(message.Xml, WithoutSchema)), message.Write(message.Parse(WithNil("maybe"), WithoutSchema)));
    }

    [Theory]
    [MemberData(nameof(TypesAndModes))]
    public void ElementsNestedTooDeepAreAParseException(string type, bool schema)
    {
        var message = Messages.Value[type];
        var options = schema ? null : WithoutChecks;
        var nested = Repeat("<a>", 20_000) + Repeat("</a>", 20_000);
        foreach (var xml in new[] { nested, Repeat("<a>", 20_000), $"<ndm>{nested}</ndm>", Inside(message, nested) })
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.IsType(message.ParseException, Record.Exception(() => message.Parse(xml, options)));
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 2_000_000);

            var refusal = Refusal(message, xml, options);
            Assert.IsType(message.ParseException, refusal);
            Assert.Contains("nests more than 64 elements", refusal.Message);
        }
    }

    // At the limit, the elements are what they were: a schema error, or nothing without the schema
    [Theory]
    [MemberData(nameof(Types))]
    public void ElementsNestedToTheLimitAreRead(string type)
    {
        var message = Messages.Value[type];
        int depth = UntrustedXml.MaximumDepth - 2;
        var xml = Inside(message, Repeat("<a>", depth) + Repeat("</a>", depth));
        Assert.NotNull(message.Parse(xml, WithoutSchema));
        Assert.IsType(message.ValidationException, Record.Exception(() => message.Parse(xml, null)));
    }

    // The deepest valid document of the three types is far from the limit
    [Theory]
    [MemberData(nameof(Types))]
    public void AValidDocumentIsFarFromTheLimit(string type)
    {
        int depth = 0;
        using var reader = XmlReader.Create(new StringReader(Messages.Value[type].Xml));
        while (reader.Read())
        {
            depth = System.Math.Max(depth, reader.Depth + (reader.NodeType == XmlNodeType.Element ? 1 : 0));
        }

        Assert.InRange(depth, 5, 7);
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void AMalformedDocumentKeepsItsExceptions(string type)
    {
        var message = Messages.Value[type];
        var refusal = Refusal(message, message.Xml[..^10], null);
        Assert.IsType(message.ValidationException, refusal);
        Assert.StartsWith("Error XML parsing error: ", Assert.Single(Issues(refusal)));

        refusal = Refusal(message, message.Xml[..^10], WithoutSchema);
        Assert.IsType(message.ParseException, refusal);
        Assert.Equal($"Failed to parse {type.ToUpperInvariant()} XML.", refusal.Message);
        Assert.IsType<XmlException>(refusal.InnerException);
    }

    // Two errors per empty message: 100 of them, and the line that says so
    [Theory]
    [MemberData(nameof(Types))]
    public void TheSchemaValidationStopsAfterAHundredIssues(string type)
    {
        var message = Messages.Value[type];
        var xml = $"<ndm>{Repeat($"<{type}/>", 50_000)}</ndm>";
        long before = GC.GetAllocatedBytesForCurrentThread();
        var refusal = Record.Exception(() => message.ParseAll(xml, null));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 2_000_000);

        Assert.IsType(message.ValidationException, refusal);
        var issues = Issues(refusal!);
        Assert.Equal(SchemaIssueLimit.MaximumIssues + 1, issues.Count);
        Assert.Equal("Error The schema validation stopped after 100 issues: the document may hold more.", issues[^1]);
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void ADocumentOfFewErrorsKeepsThemAll(string type)
    {
        var message = Messages.Value[type];
        var refusal = Record.Exception(() => message.ParseAll($"<ndm>{Repeat($"<{type}/>", 33)}</ndm>", null));
        var issues = Issues(refusal!);
        Assert.InRange(issues.Count, 33, 99);
        Assert.DoesNotContain(issues, i => i.Contains("stopped"));
    }

    // The cost of a namespace is its length for each element and attribute that uses it, with the schema check or without it
    [Theory]
    [MemberData(nameof(TypesAndModes))]
    public void ALongNamespaceInUseIsAParseException(string type, bool schema)
    {
        var message = Messages.Value[type];
        var options = schema ? null : WithoutChecks;
        int root = message.Xml.IndexOf('>', message.Xml.IndexOf("<ndm", StringComparison.Ordinal));
        var declared = message.Xml.Insert(root, $" xmlns:x='{Repeat("n", 50_000)}'");
        foreach (var body in new[]
                 {
                     $"<{type} {string.Concat(Enumerable.Range(0, 4000).Select(i => $"x:a{i}='' "))}/>",
                     Repeat("<b x:a=''/>", 4000),
                     Repeat("<x:a/><b/>", 4000)
                 })
        {
            var xml = declared.Insert(declared.LastIndexOf("</", StringComparison.Ordinal), body);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.IsType(message.ParseException, Record.Exception(() => message.ParseAll(xml, options)));
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 5_000_000);
            Assert.Contains("namespace whose name is longer than 1000 characters", Refusal(message, xml, options).Message);
        }
    }

    // A long name quoted by every error counts in the length of their messages, which stops the validation
    [Fact]
    public void ALongNameIsNotRepeated()
    {
        var omm = Messages.Value["omm"];
        var name = Repeat("n", 100_000);
        var xml = $"<ndm>{Repeat($"<omm xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:type='{name}'/>", 10)}</ndm>";
        var issues = Issues(Record.Exception(() => omm.ParseAll(xml, null))!);
        Assert.InRange(issues.Count, 2, 6);
        Assert.Contains("stopped after", issues[^1]);
        Assert.All(issues, i => Assert.InRange(i.Length, 1, 2100));
    }

    // The declaration of a file is read first, by a reader of its own
    [Theory]
    [MemberData(nameof(TypesAndModes))]
    public void TheMessagesOfALongDeclarationAreBounded(string type, bool schema)
    {
        var message = Messages.Value[type];
        foreach (var declaration in new[] { $"<?xml version='1.0' encoding='{Repeat("a", 100_000)}'?>", $"<?xml version='2{Repeat("0", 100_000)}'?>" })
        {
            WithFile(declaration + "<a/>", path =>
            {
                var refusal = Record.Exception(() => message.LoadAll(path, schema ? null : WithoutChecks));
                Assert.IsAssignableFrom<CcsdsFormatException>(refusal);
                Assert.All(Chain(refusal), e => Assert.InRange(e.Message.Length, 1, 2200));
                return path;
            });
        }
    }

    // A failure of the medium is not an issue of the document
    [Fact]
    public void AReadThatFailsIsNotAValidationIssue()
    {
        Assert.Throws<IOException>(() => NdmXmlSchemaCheck.Run(() => new FailingReader(), "omm", _ => null, false, "Failure",
            (_, message, _) => Assert.Fail(message)));
    }

    private sealed class FailingReader : TextReader
    {
        public override int Read(char[] buffer, int index, int count) => throw new IOException("The medium failed.");
    }

    // The CDM exception lists its errors, up to a length no ordinary list reaches
    [Fact]
    public void TheListOfTheCdmExceptionIsBounded()
    {
        var cdm = Messages.Value["cdm"];
        var few = Record.Exception(() => cdm.ParseAll($"<ndm>{Repeat("<cdm/>", 50_000)}</ndm>", null));
        Assert.DoesNotContain("more error(s)", few!.Message);
        Assert.Equal(102, few.Message.Split('\n').Length);

        var many = Record.Exception(() => cdm.ParseAll($"<ndm>{Repeat($"<{Repeat("n", 900)}/><cdm {Repeat("a", 900)}=''/>", 200)}</ndm>", null));
        Assert.IsType<CdmValidationException>(many);
        Assert.InRange(many.Message.Length, 1, 23_000);
    }

    // Whatever the text a message quotes, the messages of the exception, of its inner exceptions and of its issues are bounded
    [Theory]
    [MemberData(nameof(TypesAndModes))]
    public void TheMessagesAreBounded(string type, bool schema)
    {
        var message = Messages.Value[type];
        var options = schema ? null : WithoutSchema;
        foreach (var unit in new[] { "a", "9", "'", "' ", "é" })
        {
            var text = Repeat(unit, 20_000 / unit.Length);
            var documents = new List<string> { Inside(message, $"&{text};"), Inside(message, $"</{text}>") };
            documents.AddRange(Leaves(message.Xml).Select(leaf => leaf.Before + text + leaf.After));
            if (unit is "a" or "é")
            {
                documents.AddRange([$"<{text}/>", $"<{text}>", $"<ndm><{text}/></ndm>", Inside(message, $"<{text}/>"), $"<a xmlns='{text}'/>"]);
            }

            foreach (var xml in documents)
            {
                var refusal = Record.Exception(() => message.Parse(xml, options));
                Assert.True(refusal is null or CcsdsFormatException, $"{refusal}");
                Assert.All(Chain(refusal), e => Assert.InRange(e.Message.Length, 0, refusal!.GetType() == message.ValidationException ? 23_000 : 2100));
                Assert.All(Chain(refusal).SelectMany(Issues), i => Assert.InRange(i.Length, 1, 2100));
            }
        }
    }

    // The text of each element that holds one, the first time its name appears
    private static IEnumerable<(string Before, string After)> Leaves(string xml)
    {
        var names = new HashSet<string>();
        for (int close = xml.IndexOf("</", StringComparison.Ordinal); close >= 0; close = xml.IndexOf("</", close + 2, StringComparison.Ordinal))
        {
            int open = xml.LastIndexOf('>', close) + 1;
            var name = xml[(close + 2)..xml.IndexOf('>', close)];
            if (open < close && xml.LastIndexOf('<', open) is var start && xml[start + 1] != '/' && names.Add(name))
            {
                yield return (xml[..open], xml[close..]);
            }
        }
    }

    // The warnings of the content validators quote the metadata
    [Fact]
    public void TheWarningsOfALongKeywordAreBounded()
    {
        var text = Repeat("T", 100_000);
        var omm = Messages.Value["omm"].Xml;
        foreach (var keyword in new[] { "REF_FRAME", "OBJECT_ID", "TIME_SYSTEM", "MEAN_ELEMENT_THEORY" })
        {
            int start = omm.IndexOf($"<{keyword}>", StringComparison.Ordinal) + keyword.Length + 2;
            var read = Omm.Parse(omm[..start] + text + omm[omm.IndexOf("</", start, StringComparison.Ordinal)..], WithoutChecks);
            Assert.Contains(read.Validate().Issues, i => i.Message.Contains("100000 characters"));
            Assert.All(read.Validate().Issues, i => Assert.InRange(i.Message.Length, 1, 2000));
        }
    }

    // The longest ordinary message, the elements the schema expects, is kept whole
    [Fact]
    public void TheElementsExpectedAreListedInFull()
    {
        var cdm = Messages.Value["cdm"];
        int longest = 0;
        for (int at = cdm.Xml.IndexOf("</", StringComparison.Ordinal); at >= 0; at = cdm.Xml.IndexOf("</", at + 2, StringComparison.Ordinal))
        {
            var refusal = Record.Exception(() => cdm.Parse(cdm.Xml.Insert(cdm.Xml.IndexOf('>', at) + 1, "<ndm:bogus/>"), null));
            if (refusal is CdmValidationException)
            {
                var issues = Issues(refusal);
                Assert.DoesNotContain(issues, i => i.Contains(" characters ..."));
                longest = System.Math.Max(longest, issues.Max(i => i.Length));
            }
        }

        Assert.InRange(longest, 300, UntrustedXml.MaximumMessageLength - 200);
    }

    // The XML declaration names the encoding of bytes: that of a text is not read
    [Theory]
    [InlineData("utf-16")]
    [InlineData("iso-8859-1")]
    [InlineData("no-such-encoding")]
    public void TheEncodingATextDeclaresIsNotRead(string encoding)
    {
        foreach (var message in Messages.Value.Values)
        {
            var xml = $"<?xml version=\"1.0\" encoding=\"{encoding}\"?>" + message.Xml[message.Xml.IndexOf("<ndm", StringComparison.Ordinal)..];
            Assert.Equal(message.Write(message.Parse(message.Xml, null)), message.Write(message.Parse(xml, null)));
        }
    }

    // The same message from each encoding of its bytes
    [Theory]
    [MemberData(nameof(Types))]
    public void AFileIsReadInItsEncoding(string type)
    {
        var message = Messages.Value[type];
        var body = message.Xml[message.Xml.IndexOf("<ndm", StringComparison.Ordinal)..];
        var expected = message.Write(message.Parse(message.Xml, null));
        foreach (var encoding in new[] { new UTF8Encoding(false), new UTF8Encoding(true), Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32, Encoding.Latin1 })
        {
            foreach (var options in new[] { null, WithoutSchema })
            {
                var path = Path.GetTempFileName();
                try
                {
                    File.WriteAllText(path, $"<?xml version=\"1.0\" encoding=\"{encoding.WebName}\"?>{body}", encoding);
                    Assert.Equal(expected, message.Write(Assert.Single(message.LoadAll(path, options).Cast<object>())));
                }
                finally
                {
                    File.Delete(path);
                }
            }
        }
    }

    // No limit on the number of messages: the cost of a catalogue is that of its messages
    [Fact]
    public void ACatalogueOfThousandsOfMessagesIsRead()
    {
        var omm = Messages.Value["omm"].Xml;
        int start = omm.IndexOf("<omm", StringComparison.Ordinal);
        var one = omm[start..(omm.IndexOf("</omm>", StringComparison.Ordinal) + 6)];
        const string catalogId = "<NORAD_CAT_ID>25544<";
        Assert.Contains(catalogId, one);

        long Cost(int count)
        {
            var xml = "<ndm>" + string.Concat(Enumerable.Range(0, count).Select(i => one.Replace(catalogId, $"<NORAD_CAT_ID>{10_000 + i}<"))) + "</ndm>";
            long before = GC.GetAllocatedBytesForCurrentThread();
            var messages = Omm.ParseAll(xml);
            long cost = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(count, messages.Count);
            Assert.Equal(10_000 + count - 1, messages[^1].Data.TleParameters!.NoradCatalogId);
            return cost / count;
        }

        Cost(1);
        Assert.InRange(Cost(5000), 0, 1.1 * Cost(500));
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void TheReadersAndTheFileValidationRefuseTheSame(string type)
    {
        const string xml = "<!DOCTYPE a><a/>";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        Action<Stream> read = type switch
        {
            "omm" => s => new OmmReader().ReadFromStream(s),
            "opm" => s => new OpmReader().ReadFromStream(s),
            _ => s => new CdmReader().ReadFromStream(s)
        };
        Assert.IsType(Messages.Value[type].ParseException, Record.Exception(() => read(stream)));
        stream.Position = 0;
        Action<Stream> validate = type switch
        {
            "omm" => s => new OmmValidator().ValidateSchema(s),
            "opm" => s => new OpmValidator().ValidateSchema(s),
            _ => s => new CdmValidator().ValidateSchema(s)
        };
        Assert.Throws<XmlRefusedException>(() => validate(stream));
    }

    // The document with a first child <z> of its <ndm> that holds the content, from the third level on
    private static string Inside(Message message, string content)
    {
        int root = message.Xml.IndexOf("<ndm", StringComparison.Ordinal);
        return message.Xml.Insert(message.Xml.IndexOf('>', root) + 1, $"<z>{content}</z>");
    }
}
