// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Schema;
using IO.Astrodynamics.Pds;
using IO.Astrodynamics.Pds.V4.MissionInformation;
using Xunit;

namespace IO.Astrodynamics.Tests.PDS;

/// <summary>Several validations by one instance, whose schemas are streams read once (#1059).</summary>
public class RepeatedValidationTests
{
    private const string Schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='u' xmlns='u'>{0}</xs:schema>";
    private const string IntegerElement = "<xs:element name='a' type='xs:int'/>";

    private sealed class PdsText(PdsConfiguration configuration) : PdsBase<string>(configuration);

    private static MemoryStream Utf8(string text) => new(Encoding.UTF8.GetBytes(text));

    private static PdsConfiguration Configuration(string content) => new(("u", Utf8(string.Format(Schema, content))));

    // The validation of a new instance of each class, and the archives of its tests
    private static Func<FileInfo, string[]> NewInstance(string directory) => directory == "MissionInformation"
        ? new PdsMissionInformation().ValidateArchive
        : new PdsSurfaceMissionInformation().ValidateArchive;

    private static FileInfo Archive(string directory, bool valid) => new($"PDS/{directory}/test1_{(valid ? "VALID" : "FAIL")}.xml");

    [Theory]
    [InlineData("MissionInformation", 1)]
    [InlineData("SurfaceMissionInformation", 2)]
    public void OneInstanceValidatesSeveralArchives(string directory, int errors)
    {
        var expected = NewInstance(directory)(Archive(directory, false));
        Assert.Equal(errors, expected.Length);

        foreach (var sequence in new[] { new[] { true, true }, [false, true, false], [true, false, true] })
        {
            var validate = NewInstance(directory);
            foreach (bool valid in sequence)
            {
                Assert.Equal(valid ? [] : expected, validate(Archive(directory, valid)));
            }
        }
    }

    [Fact]
    public void AMalformedArchiveLeavesTheInstanceUsable()
    {
        var pds = new PdsMissionInformation();
        Assert.Throws<XmlException>(() => pds.ValidateArchive(Utf8("<a")));
        Assert.Empty(pds.ValidateArchive(Archive("MissionInformation", true)));
        Assert.Throws<XmlException>(() => pds.ValidateArchive(Utf8("<a")));
        Assert.Empty(pds.ValidateArchive(Archive("MissionInformation", true)));
    }

    // The threads start together on instances that have validated nothing, so that they meet at the read of the schemas
    [Theory]
    [InlineData("MissionInformation")]
    [InlineData("SurfaceMissionInformation")]
    public void SeveralThreadsValidateWithOneInstance(string directory)
    {
        const int threads = 8;
        var expected = NewInstance(directory)(Archive(directory, false));
        for (int instance = 0; instance < 10; instance++)
        {
            var validate = NewInstance(directory);
            using var start = new Barrier(threads);
            var results = new string[threads][][];
            var tasks = Enumerable.Range(0, threads).Select(thread => Task.Factory.StartNew(() =>
            {
                start.SignalAndWait();
                results[thread] = Enumerable.Range(0, 5).Select(i => validate(Archive(directory, (thread + i) % 2 == 0))).ToArray();
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            Task.WaitAll(tasks);

            for (int thread = 0; thread < threads; thread++)
            {
                for (int i = 0; i < 5; i++)
                {
                    Assert.Equal((thread + i) % 2 == 0 ? [] : expected, results[thread][i]);
                }
            }
        }
    }

    [Fact]
    public void TwoInstancesShareAConfiguration()
    {
        var configuration = Configuration(IntegerElement);
        Assert.Empty(new PdsText(configuration).ValidateArchive(Utf8("<a xmlns='u'>1</a>")));
        Assert.Single(new PdsText(configuration).ValidateArchive(Utf8("<a xmlns='u'>x</a>")));
        Assert.Single(configuration.Schemas);
    }

    // The error of the schema, where the second validation accused the archive; the types are those of a first validation before
    [Fact]
    public void AFaultySchemaGivesItsErrorAtEachValidation()
    {
        AssertEachCallThrows<XmlSchemaValidationException>(Configuration("<xs:element name='a' type='missing'/>"), "missing");
        AssertEachCallThrows<XmlSchemaException>(Configuration(IntegerElement + IntegerElement), "already been declared");
        AssertEachCallThrows<XmlException>(new PdsConfiguration(("u", Utf8("<xs:schema"))), "Unexpected end of file");
        AssertEachCallThrows<ArgumentNullException>(new PdsConfiguration(("u", null)), "input");
    }

    private static void AssertEachCallThrows<TException>(PdsConfiguration configuration, string message) where TException : Exception
    {
        var pds = new PdsText(configuration);
        for (int i = 0; i < 3; i++)
        {
            Assert.Contains(message, Assert.Throws<TException>(() => pds.ValidateArchive(Utf8("<a xmlns='u'>1</a>"))).Message);
        }
    }
}
