// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.SpaceTrack;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.SpaceTrack;

using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>The names of the files of space-track.org (handbook version 1.7, pages 26 and 36).</summary>
public class SpaceTrackFileNamesTests
{
    private static readonly Time Start = new(2027, 1, 3, 8, 12, 59, 0, 0, TimeScale.UTC);

    // The first is the form of the example of the handbook, its values changed
    [Theory]
    [InlineData(25544, "ISS", SpaceTrackEphemerisKind.Operational, "nomnvr", "MEME_25544_ISS_0030812_operational_nomnvr_unclassified.txt")]
    [InlineData(5, "SAT 1_(B)", SpaceTrackEphemerisKind.Special, null, "MEME_00005_SAT1B_0030812_special__unclassified.txt")]
    [InlineData(100000, "A-1", SpaceTrackEphemerisKind.Special, "option 2", "MEME_000100000_A-1_0030812_special_option2_unclassified.txt")]
    public void ForEphemeris_GivesTheNameOfTheHandbook(int number, string name, SpaceTrackEphemerisKind kind, string? note, string expected)
    {
        Assert.Equal(expected, SpaceTrackFileNames.ForEphemeris(number, name, Start, kind, note));
        Assert.Equal(expected, SpaceTrackFileNames.ForEphemeris(number, name, Start.ToTdb(), kind, note));
    }

    [Fact]
    public void ForEphemeris_RefusesWhatNoNameHolds()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SpaceTrackFileNames.ForEphemeris(0, "A", Start, SpaceTrackEphemerisKind.Special));
        Assert.Throws<ArgumentOutOfRangeException>(() => SpaceTrackFileNames.ForEphemeris(1, "A", Start, (SpaceTrackEphemerisKind)9));
        Assert.Throws<ArgumentNullException>(() => SpaceTrackFileNames.ForEphemeris(1, null!, Start, SpaceTrackEphemerisKind.Special));
        Assert.Throws<ArgumentException>(() => SpaceTrackFileNames.ForEphemeris(1, " _ ", Start, SpaceTrackEphemerisKind.Special));
    }

    [Fact]
    public void ForNotification_NamesTheAccountTheFileAndTheManeuver()
    {
        var maneuver = new NotifiedManeuver(Start, TimeSpan.Zero, Vector3.Zero, ManeuverPurpose.StationKeeping, ManeuverStatus.Predicted);
        Assert.Equal("EXAMPLE_2027003081259_99999SK.opm", SpaceTrackFileNames.ForNotification(new ManeuverNotification("EXAMPLE", "TERN", 99999, Start, [maneuver])));
        Assert.Throws<ArgumentNullException>(() => SpaceTrackFileNames.ForNotification(null!));
    }
}
