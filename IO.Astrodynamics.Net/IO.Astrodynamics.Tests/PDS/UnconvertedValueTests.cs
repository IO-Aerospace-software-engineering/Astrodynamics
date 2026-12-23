// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using System.Text;
using IO.Astrodynamics.Pds;
using IO.Astrodynamics.Pds.V4.MissionInformation;
using Xunit;

namespace IO.Astrodynamics.Tests.PDS;

/// <summary>The values for which the schema validation of .NET throws, where it reports any other one (#1060).</summary>
public class UnconvertedValueTests
{
    private const string Instance = "xmlns:i='http://www.w3.org/2001/XMLSchema-instance'";
    private const string Schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='u' xmlns='u' elementFormDefault='qualified'>{0}</xs:schema>";

    private sealed class PdsText(string content) : PdsBase<string>(new PdsConfiguration(("u", Utf8(string.Format(Schema, content)))));

    private static MemoryStream Utf8(string text) => new(Encoding.UTF8.GetBytes(text));

    private static string NilError(string value) =>
        $"The attribute 'nil' has an invalid value '{value}' according to its schema type 'Boolean' - The string '{value}' is not a valid Boolean value.";

    private static string[] ValidateMission(string element, string nil)
    {
        var xml = System.IO.File.ReadAllText("PDS/MissionInformation/test1_VALID.xml");
        var archive = xml.Replace($"<v1:{element} ", $"<v1:{element} {Instance} i:nil='{nil}' ");
        Assert.NotEqual(xml, archive);
        return new PdsMissionInformation().ValidateArchive(Utf8(archive));
    }

    [Theory]
    [InlineData("maybe")]
    [InlineData("TRUE")]
    [InlineData("2")]
    [InlineData("")]
    public void AnXsiNilThatIsNotABooleanIsAnError(string nil)
    {
        Assert.Equal(NilError(nil), Assert.Single(ValidateMission("product_type_name", nil)));
        Assert.Equal(NilError(nil), Assert.Single(ValidateMission("release_number", nil)));

        var surface = System.IO.File.ReadAllText("PDS/SurfaceMissionInformation/test1_VALID.xml");
        int end = surface.IndexOf("request_id", StringComparison.Ordinal) + "request_id".Length;
        Assert.Equal(NilError(nil),
            Assert.Single(new PdsSurfaceMissionInformation().ValidateArchive(Utf8(surface.Insert(end, $" {Instance} i:nil='{nil}'")))));
    }

    // "true" asks for an empty element, which that of the archive is not
    [Theory]
    [InlineData("false", 0)]
    [InlineData("0", 0)]
    [InlineData(" false ", 0)]
    [InlineData("true", 1)]
    [InlineData("1", 1)]
    public void AnXsiNilThatIsABooleanIsValidatedAsBefore(string nil, int errors)
    {
        var messages = ValidateMission("product_type_name", nil);
        Assert.Equal(errors, messages.Length);
        Assert.All(messages, m => Assert.DoesNotContain("Boolean", m));
    }

    // The errors before and after the value are those of the same archive without it
    [Fact]
    public void TheValidationGoesOnAfterAnInvalidXsiNil()
    {
        var pds = new PdsText("<xs:element name='a'><xs:complexType><xs:sequence>" +
                              "<xs:element name='n' type='xs:int' nillable='true' maxOccurs='unbounded'/></xs:sequence></xs:complexType></xs:element>");
        string[] Validate(string nil) => pds.ValidateArchive(Utf8($"<a xmlns='u' {Instance}><n>x</n><n{nil}>1</n><n>y</n><n{nil}/><b/></a>"));

        var without = Validate("");
        Assert.Equal(4, without.Length);
        Assert.Equal([without[0], NilError("no"), without[1], NilError("no"), without[2], without[3]], Validate(" i:nil='no'"));

        var many = pds.ValidateArchive(Utf8($"<a xmlns='u' {Instance}>{string.Concat(Enumerable.Repeat("<n i:nil='no'>1</n>", 1000))}</a>"));
        Assert.Equal(101, many.Length);
        Assert.All(many[..100], m => Assert.Equal(NilError("no"), m));
        Assert.Equal("The validation stopped after 100 errors: the archive may hold more.", many[100]);
    }

    // Where the validation of .NET converts no such value, an archive has the errors it had
    [Fact]
    public void AnXsiNilTheSchemaDoesNotReadIsNoError()
    {
        const string any = "<xs:element name='a'><xs:complexType><xs:sequence><xs:any processContents='{0}'/></xs:sequence></xs:complexType></xs:element>" +
                           "<xs:element name='n' type='xs:int' nillable='true'/><xs:element name='m' type='xs:int'/>";
        string[] Validate(string process, string content) =>
            new PdsText(string.Format(any, process)).ValidateArchive(Utf8($"<a xmlns='u' {Instance}>{content}</a>"));

        Assert.Empty(Validate("skip", "<n i:nil='no'>1</n>"));
        Assert.Empty(Validate("lax", "<other i:nil='no'>1</other>"));
        Assert.Equal(NilError("no"), Assert.Single(Validate("lax", "<n i:nil='no'>1</n>")));
        Assert.Equal(NilError("no"), Assert.Single(Validate("strict", "<n xmlns:x='http://www.w3.org/2001/XMLSchema' i:type='x:int' i:nil='no'>1</n>")));
        Assert.Equal(Validate("lax", "<m i:nil='false'>1</m>"), Validate("lax", "<m i:nil='no'>1</m>"));
        Assert.Single(Validate("lax", "<m i:nil='no'>1</m>"));
        Assert.DoesNotContain(Validate("lax", "<n nil='no'>1</n>"), m => m.Contains("Boolean"));
    }

    // Once .NET converts one, the archive is invalid and each of them is reported, those it does not convert included
    [Fact]
    public void EveryInvalidXsiNilIsReportedWithOneThatNetReads()
    {
        var pds = new PdsText("<xs:element name='a'><xs:complexType><xs:sequence><xs:element name='n' type='xs:int' nillable='true'/>" +
                              "<xs:any processContents='skip'/></xs:sequence></xs:complexType></xs:element>");
        string[] Validate(string content) => pds.ValidateArchive(Utf8($"<a xmlns='u' {Instance}>{content}<s i:nil='yes'/></a>"));

        Assert.Empty(Validate("<n>1</n>"));
        Assert.Equal([NilError("no"), NilError("yes")], Validate("<n i:nil='no'>1</n>"));
    }

    // The element is nillable by its global declaration, which .NET does not give for a reference, a substitution or an xsi:type
    // it refuses: it reads the value all the same
    [Theory]
    [InlineData("<r i:nil='no'>1</r>", 0)]
    [InlineData("<r i:type='zz' i:nil='no'>1</r>", 1)]
    [InlineData("<h i:nil='no'/>", 1)]
    [InlineData("<s i:nil='no'>1</s>", 0)]
    [InlineData("<l><r i:type='zz' i:nil='no'>1</r></l>", 0)]
    [InlineData("<t i:nil='no' d='9999-12-31T23:59:59.99999999999999'/>", 1)]
    public void AnInvalidXsiNilIsReportedWhereverNetReadsIt(string element, int others)
    {
        var pds = new PdsText("<xs:element name='r' type='xs:int' nillable='true'/>" +
                              "<xs:element name='h' type='xs:int' nillable='true' abstract='true'/>" +
                              "<xs:element name='s' type='xs:int' nillable='true' substitutionGroup='h'/>" +
                              "<xs:element name='t' nillable='true'><xs:complexType><xs:attribute name='d' type='xs:dateTime'/></xs:complexType></xs:element>" +
                              "<xs:element name='l'><xs:complexType><xs:sequence><xs:any processContents='lax'/></xs:sequence></xs:complexType></xs:element>" +
                              "<xs:element name='a'><xs:complexType><xs:choice><xs:element ref='r'/><xs:element ref='h'/><xs:element ref='t'/><xs:element ref='l'/>" +
                              "</xs:choice></xs:complexType></xs:element>");
        var errors = pds.ValidateArchive(Utf8($"<a xmlns='u' {Instance}>{element}</a>"));
        Assert.Equal(NilError("no"), errors[0]);
        Assert.Equal(others, errors.Length - 1);
    }

    // An empty element that takes its default value ends the scope of its prefixes, with an invalid xsi:nil in the archive or not
    [Theory]
    [InlineData("urn:good", "urn:bad", "p:ok", 0)]
    [InlineData("urn:bad", "urn:good", "p:ok", 1)]
    [InlineData("urn:good", "urn:bad", "q:ok", 1)]
    public void ThePrefixesOfAnEmptyElementOfADefaultValueEndWithIt(string outer, string inner, string value, int errors)
    {
        var pds = new PdsText("<xs:element name='a'><xs:complexType><xs:sequence><xs:element name='n' type='xs:int' nillable='true'/>" +
                              "<xs:element name='d' type='xs:string' default='x'/><xs:element name='q'><xs:simpleType><xs:restriction base='xs:QName'>" +
                              "<xs:enumeration value='g:ok' xmlns:g='urn:good'/></xs:restriction></xs:simpleType></xs:element></xs:sequence></xs:complexType></xs:element>");
        string[] Validate(string nil) => pds.ValidateArchive(Utf8(
            $"<a xmlns='u' xmlns:p='{outer}' {Instance}><n i:nil='{nil}'>1</n><d xmlns:p='{inner}' xmlns:q='urn:good'/><q>{value}</q></a>"));

        var without = Validate("false");
        Assert.Equal(errors, without.Length);
        Assert.Equal([NilError("no"), .. without], Validate("no"));
    }

    // The one other value found, in a schema of the caller only: a second that rounds to the year 10000
    [Theory]
    [InlineData("<d>{0}</d>")]
    [InlineData("<e d='{0}'/>")]
    public void AValueNetDoesNotConvertIsTheLastError(string element)
    {
        var pds = new PdsText("<xs:element name='a'><xs:complexType><xs:choice maxOccurs='unbounded'><xs:element name='n' type='xs:int'/>" +
                              "<xs:element name='d' type='xs:dateTime'/><xs:element name='e'><xs:complexType><xs:attribute name='d' type='xs:dateTime'/>" +
                              "</xs:complexType></xs:element></xs:choice></xs:complexType></xs:element>");
        string[] Validate(string date) => pds.ValidateArchive(Utf8($"<a xmlns='u'>\n<n>x</n>\n{string.Format(element, date)}</a>"));

        Assert.Single(Validate("9999-12-31T23:59:59"));
        var errors = Validate("9999-12-31T23:59:59.99999999999999");
        Assert.Equal(2, errors.Length);
        Assert.Contains("datatype", errors[0]);
        Assert.StartsWith("The validation stopped at line 3, position ", errors[1]);
    }

    // The read of an archive keeps the exception of any value it cannot convert
    [Fact]
    public void LoadArchiveThrowsTheExceptionOfAValueItCannotRead()
    {
        var xml = System.IO.File.ReadAllText("PDS/MissionInformation/test1_VALID.xml");
        var file = new FileInfo(Path.GetTempFileName());
        try
        {
            foreach (var invalid in new[]
                     {
                         xml.Replace(">10</v1:release_number>", ">ten</v1:release_number>"),
                         xml.Replace("<v1:release_number ", $"<v1:release_number {Instance} i:nil='maybe' ")
                     })
            {
                System.IO.File.WriteAllText(file.FullName, invalid);
                Assert.IsType<FormatException>(
                    Assert.Throws<InvalidOperationException>(() => new PdsMissionInformation().LoadArchive(file)).InnerException);
            }
        }
        finally
        {
            file.Delete();
        }
    }
}
