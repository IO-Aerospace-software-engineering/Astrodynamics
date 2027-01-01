// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Linq;
using IO.Astrodynamics.Ccsds;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS.CDM;

/// <summary>The message received that the state of an object comes from, named by the CDM of the encounter.</summary>
public class CdmStateSourceTests
{
    private static readonly DateTime Created = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    public CdmStateSourceTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static readonly CdmExportOptions Options = new() { CreationDateUtc = Created, MessageId = "SUITE_002", Originator = "SUITE" };

    private static Cdm Export(CdmStateSource? ofProtected, CdmStateSource? ofSecondary) => CdmTests.CreateManualEncounterCase()
        .ToCdm(Options with { ProtectedStateSource = ofProtected, SecondaryStateSource = ofSecondary });

    [Fact]
    public void TheSourceOfAMessage_IsWrittenInBothForms()
    {
        var received = Cdm.Parse(CdmKvnTests.Text);
        var source = CdmStateSource.From(received, CdmObjectRole.Object2);
        Assert.Equal(("SUITE", new DateTime(2026, 2, 28, 9, 15, 0)), (source.Originator, source.CreationDateUtc));
        Assert.Empty(source.OdParameters!.Comments);

        var cdm = Export(null, source);
        foreach (var read in new[] { cdm, Cdm.Parse(cdm.ToKvn()), Cdm.Parse(cdm.ToXml()) })
        {
            var (first, second) = (read.Segments[0].Data!, read.Segments[1].Data!);
            Assert.Null(first.OdParameters);
            Assert.DoesNotContain(first.Comments, comment => comment.Contains("received"));

            // The text form has one run of comments before the measurements, read as theirs
            var measured = second.OdParameters!;
            Assert.Equal(["State taken from the message received, 2026-02-28T09:15:00.0000000Z", "Originator of the message received: SUITE",
                "Tracking data copied from the message received, 2026-02-28T09:15:00.0000000Z"], second.Comments.Concat(measured.Comments).TakeLast(3));
            Assert.Equal(received.Segments[1].Data!.OdParameters! with { Comments = measured.Comments }, measured);
        }
    }

    [Fact]
    public void WithoutASource_TheMessageSaysNothingOfIt()
    {
        var cdm = Export(null, null);
        Assert.All(cdm.Segments, segment => Assert.Null(segment.Data!.OdParameters));
        Assert.DoesNotContain("received", cdm.ToKvn());

        // The rest of the message is the same with one
        var text = Export(CdmStateSource.From(Cdm.Parse(CdmKvnTests.Text), CdmObjectRole.Object1), null);
        var data = text.Segments[0].Data! with { Comments = cdm.Segments[0].Data!.Comments, OdParameters = null };
        var stripped = new Cdm(text.Header, text.RelativeMetadataData, [text.Segments[0] with { Data = data }, text.Segments[1]]);
        Assert.Equal(cdm.ToXml(), stripped.ToXml());
        Assert.NotEqual(cdm.ToXml(), text.ToXml());
    }

    [Fact]
    public void ASourceWithoutMeasurementsNorDate_IsNamedAlone()
    {
        foreach (var measured in new[] { null, new CdmOdParameters(), new CdmOdParameters { Comments = ["Nothing measured"] } })
        {
            var data = Export(new CdmStateSource(" OPERATOR ") { OdParameters = measured }, null).Segments[0].Data!;
            Assert.Equal(["State taken from the message received", "Originator of the message received: OPERATOR"], data.Comments.TakeLast(2));
            Assert.Null(data.OdParameters);
        }

        // Measurements typed by hand keep their comments
        var typed = Export(new CdmStateSource("OPERATOR") { OdParameters = new CdmOdParameters { Comments = ["By radar"], WeightedRms = 1.2 } }, null);
        Assert.Equal(["Tracking data copied from the message received", "By radar"], typed.Segments[0].Data!.OdParameters!.Comments);
    }

    [Fact]
    public void ADateInALeapSecond_IsKept()
    {
        var received = Cdm.Parse(CdmKvnTests.Text.Replace("CREATION_DATE = 2026-02-28T09:15:00.000", "CREATION_DATE = 2016-12-31T23:59:60.5"));
        Assert.Contains("State taken from the message received, 2016-12-31T23:59:60.5000000Z",
            Export(CdmStateSource.From(received, CdmObjectRole.Object1), null).Segments[0].Data!.Comments);
    }

    [Fact]
    public void AMessageWithoutOrbitDetermination_GivesNone()
    {
        var received = Cdm.Parse(CdmKvnTests.Text);
        var bare = new Cdm(received.Header, received.RelativeMetadataData, received.Segments.Select(segment => segment with { Data = null }).ToArray());
        Assert.Null(CdmStateSource.From(bare, CdmObjectRole.Object1).OdParameters);
    }

    [Fact]
    public void ASourceWithoutAnOriginator_IsRefused()
    {
        var received = Cdm.Parse(CdmKvnTests.Text);
        Assert.Throws<ArgumentNullException>(() => new CdmStateSource(null!));
        Assert.Throws<ArgumentException>(() => new CdmStateSource(" "));
        Assert.Throws<ArgumentNullException>(() => CdmStateSource.From(null!, CdmObjectRole.Object1));
        Assert.Equal("role", Assert.Throws<ArgumentOutOfRangeException>(() => CdmStateSource.From(received, (CdmObjectRole)7)).ParamName);
        var anonymous = new Cdm(received.Header with { Originator = " " }, received.RelativeMetadataData, received.Segments);
        Assert.Equal("cdm", Assert.Throws<ArgumentException>(() => CdmStateSource.From(anonymous, CdmObjectRole.Object1)).ParamName);
    }
}
