// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.SpaceTrack;
using IO.Astrodynamics.Tests.CCSDS.CDM;
using Xunit;

namespace IO.Astrodynamics.Tests.SpaceTrack;

/// <summary>What a CDM says in its comments, in the spellings of space-track.org and of NASA, and the limits of its observations.</summary>
public class CdmNotesTests
{
    public CdmNotesTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static CdmNotes Notes(string comments, Func<string, string>? change = null)
    {
        var text = CdmKvnTests.Text.Replace("COMMENT Object 1\n", comments.Length == 0 ? "" : $"COMMENT {comments.Replace("\n", "\nCOMMENT ")}\n");
        return CdmNotes.Read(Cdm.Parse(change?.Invoke(text) ?? text));
    }

    [Theory]
    [InlineData("Exclusion Volume Radius=5.000000 [m]", 5.0, RadiusSource.Service, true)]
    [InlineData("Exclusion Volume Radius: 3 (m)", null, null, false)]
    [InlineData("EXCLUSION VOLUME RADIUS 1.0 m", 1.0, RadiusSource.Service, true)]
    [InlineData("EXCLUSION_VOLUME_RADIUS = 3 [m]", 3.0, RadiusSource.Service, true)]
    [InlineData("OPERATOR_HARD_BODY_RADIUS = 2.5 [m]", 2.5, RadiusSource.Operator, false)]
    [InlineData("Exclusion Volume Radius : 2.25 [m]", 2.25, RadiusSource.Service, false)]
    [InlineData("Exclusion Volume Radius = 5.0 [m]\nOperator Hard Body Radius = 7.5 [m]", 7.5, RadiusSource.Operator, false)]
    [InlineData("Exclusion Volume Radius = 5.0 [m]\nOperator Hard Body Radius = 5.0 [m]", 5.0, RadiusSource.Operator, false)]
    [InlineData("Exclusion Volume Radius = 5.0 [m]\nOperator Hard Body Radius = 0.00 [m]", 5.0, RadiusSource.Service, true)]
    [InlineData("Exclusion Volume Radius = 0.0 [m]", null, null, false)]
    [InlineData("Exclusion Volume Radius = 5.0 [km]", null, null, false)]
    [InlineData("Exclusion Volume Radius = 5,0,1", null, null, false)]
    [InlineData("Exclusion Volume Radius = NaN", null, null, false)]
    [InlineData("Exclusion Volume Radius", null, null, false)]
    [InlineData("HBRX = 4.5", null, null, false)]
    [InlineData("The HBR = 4.5", null, null, false)]
    [InlineData("HBR = -4.5", null, null, false)]
    public void TheRadius_IsThatOfTheOperatorThenThatOfTheService(string comments, double? expected, RadiusSource? source, bool usual)
    {
        var notes = Notes(comments);
        Assert.Equal((expected, source, usual), (notes.Object1.HardBodyRadiusMeters, notes.Object1.HardBodyRadiusSource, notes.Object1.IsUsualServiceRadius));
        Assert.Equal(comments.Split('\n')[0], notes.Object1.Comments[0]);
        Assert.Null(notes.Object2.HardBodyRadiusMeters);
        Assert.Null(notes.CombinedHardBodyRadiusMeters);
    }

    // The radius of the disc of the area, by hand: √(400/π) = 11.2838 m
    [Theory]
    [InlineData("AREA_PC = 400 [m**2]", 11.283791670955125)]
    [InlineData("AREA_PC = 3.0 [m**2]", 0.9772050238058398)]
    [InlineData("AREA_PC = 78.53981633974483 [m**2]", null)]
    [InlineData("AREA_PC = 78.5 [m**2]", null)]
    [InlineData("AREA_PC = 28.27 [m**2]", null)]
    [InlineData("AREA_PC = 3.14 [m**2]", null)]
    [InlineData("AREA_PC = 0 [m**2]", null)]
    [InlineData("", null)]
    public void TheAreaOfTheObject_GivesARadius_UnlessItIsAUsualOne(string area, double? expected)
    {
        var notes = Notes("Exclusion Volume Radius = 5.0 [m]", text => text.Replace("AREA_PC = 5.2 [m**2]\n", area.Length == 0 ? "" : area + "\n"));
        Assert.Equal(expected.HasValue, notes.Object1.CollisionAreaRadiusMeters.HasValue);
        Assert.Equal(expected ?? 0.0, notes.Object1.CollisionAreaRadiusMeters ?? 0.0, 1e-12);

        // It takes the place of no radius that is said
        Assert.Equal((5.0, RadiusSource.Service), (notes.Object1.HardBodyRadiusMeters, notes.Object1.HardBodyRadiusSource));
    }

    [Fact]
    public void TheRadiusOfTheTwoTogether_IsNotThatOfAnObject()
    {
        foreach (var place in new[] { "A comment of the encounter", "A comment of the header" })
        {
            var notes = CdmNotes.Read(Cdm.Parse(CdmKvnTests.Text.Replace(place, "HBR = 4.5 [m]")));
            Assert.Equal(4.5, notes.CombinedHardBodyRadiusMeters);
            Assert.Contains("HBR = 4.5 [m]", notes.Comments);
            Assert.Null(notes.Object1.HardBodyRadiusMeters);
            Assert.Null(notes.Object2.HardBodyRadiusMeters);
        }
    }

    [Fact]
    public void TheRadiusOfTheTwoTogether_JustBeforeTheFirstObject_IsNotItsOwn()
    {
        // The place where NASA writes it, with the radius of each object after
        var notes = Notes("HBR = 4.5 [m]\nEXCLUSION_VOLUME_RADIUS = 5 [m]");
        Assert.Equal(4.5, notes.CombinedHardBodyRadiusMeters);
        Assert.Equal((5.0, RadiusSource.Service), (notes.Object1.HardBodyRadiusMeters, notes.Object1.HardBodyRadiusSource));
        Assert.Null(notes.Object2.HardBodyRadiusMeters);

        Assert.Equal(2.25, Notes("Hard Body Radius : 2.25 [m]").CombinedHardBodyRadiusMeters);

        // One for each object: of whom is not known
        var each = Notes("HBR = 4.5 [m]", text => text.Replace("COMMENT Object 2\n", "COMMENT HBR = 1.5 [m]\n"));
        Assert.Contains("HBR = 1.5 [m]", each.Object2.Comments);
        Assert.Null(each.CombinedHardBodyRadiusMeters);
        Assert.Null(each.Object1.HardBodyRadiusMeters);
        Assert.Null(each.Object2.HardBodyRadiusMeters);
    }

    [Fact]
    public void TheEffectOfTheAir_IsRead()
    {
        var object1 = Notes("DCP Density Forecast Uncertainty = 2.5E-01\nDCP Sensitivity Vector RTN Pos = -7.5E+02 3.5E+05 -1.25E+02 [m]\nDCP Sensitivity Vector RTN Vel = -2.25E+02, 2.5E-01, 3.5E-01 [m/s]").Object1;
        Assert.Equal(0.25, object1.DensityForecastUncertainty);
        Assert.Equal(new Vector3(-750, 350000, -125), object1.DensitySensitivityPosition);
        Assert.Equal(new Vector3(-225, 0.25, 0.35), object1.DensitySensitivityVelocity);

        // The unit of the alerts of the service
        Assert.Equal(new Vector3(-1.5, 0.25, 0.5), Notes("DCP Sensitivity Vector RTN Vel = -1.5E+00 2.5E-01  5.0E-01  [m/sec]").Object1.DensitySensitivityVelocity);

        var none = Notes("DCP Sensitivity Vector RTN Pos = 1.0 2.0 [m]\nDCP Density Forecast Uncertainty = ?").Object1;
        Assert.Null(none.DensityForecastUncertainty);
        Assert.Null(none.DensitySensitivityPosition);
        Assert.Null(none.DensitySensitivityVelocity);
    }

    // The encounter is 1.5 day after the last observation, over 5.5 days of observations
    [Theory]
    [InlineData("ACTUAL_OD_SPAN = 5.5", "ACTUAL_OD_SPAN = 5.5", TrackingIssues.None)]
    [InlineData("ACTUAL_OD_SPAN = 5.5", "ACTUAL_OD_SPAN = 1.51", TrackingIssues.None)]
    [InlineData("ACTUAL_OD_SPAN = 5.5", "ACTUAL_OD_SPAN = 1.49", TrackingIssues.LastObservationTooOld)]
    [InlineData("RESIDUALS_ACCEPTED = 97.8", "RESIDUALS_ACCEPTED = 80.0", TrackingIssues.None)]
    [InlineData("RESIDUALS_ACCEPTED = 97.8", "RESIDUALS_ACCEPTED = 79.9", TrackingIssues.FewResidualsAccepted)]
    [InlineData("WEIGHTED_RMS = 0.864", "WEIGHTED_RMS = 1.5", TrackingIssues.None)]
    [InlineData("WEIGHTED_RMS = 0.864", "WEIGHTED_RMS = 1.51", TrackingIssues.HighWeightedRms)]
    public void TheLimitsOfTheObservations_AreThoseOfNasa(string line, string by, TrackingIssues expected)
    {
        var notes = Notes("", text => text.Replace(line, by));
        Assert.Equal(expected, notes.Object1.TrackingIssues);
        Assert.Equal(expected, notes.Object2.TrackingIssues);
    }

    [Theory]
    [InlineData("ROCKET BODY", 1.9, 2.1)]
    [InlineData("DEBRIS", 4.9, 5.1)]
    [InlineData("UNKNOWN", 4.9, 5.1)]
    public void TheWeightedResidual_HasTheLimitOfItsType(string type, double below, double above)
    {
        TrackingIssues Of(double rms) => Notes("", text => text.Replace("OBJECT_TYPE = PAYLOAD", $"OBJECT_TYPE = {type}")
            .Replace("WEIGHTED_RMS = 0.864", FormattableString.Invariant($"WEIGHTED_RMS = {rms}"))).Object1.TrackingIssues;
        Assert.Equal(TrackingIssues.None, Of(below));
        Assert.Equal(TrackingIssues.HighWeightedRms, Of(above));
    }

    [Fact]
    public void ACdmWithoutObservations_PassesNoLimit()
    {
        var notes = Notes("", text => System.Text.RegularExpressions.Regex.Replace(text, @"(TIME_LASTOB_|ACTUAL_OD|RESIDUALS|WEIGHTED)[^\n]*\n", ""));
        Assert.Equal(TrackingIssues.None, notes.Object1.TrackingIssues);
        Assert.Null(notes.Object1.LastObservationAge);
        Assert.Throws<ArgumentNullException>(() => CdmNotes.Read(null!));
    }

    // NASA/SP-20205011318 revision 2, volume 2, appendix P: a payload, a rocket body, a debris; another type has the loosest
    [Theory]
    [InlineData("PAYLOAD", 1.5)]
    [InlineData("ROCKET BODY", 2.0)]
    [InlineData("DEBRIS", 5.0)]
    [InlineData("UNKNOWN", 5.0)]
    [InlineData("OTHER", 5.0)]
    [InlineData(null, 5.0)]
    public void TheLimits_AreGiven(string? type, double expected)
    {
        const string line = "OBJECT_TYPE = PAYLOAD\n";
        TrackingIssues Of(double rms) => Notes("", text => text.Replace(line, type == null ? "" : $"OBJECT_TYPE = {type}\n")
            .Replace("WEIGHTED_RMS = 0.864", FormattableString.Invariant($"WEIGHTED_RMS = {rms:R}"))).Object2.TrackingIssues;
        Assert.Equal(expected, Notes("", text => text.Replace(line, type == null ? "" : $"OBJECT_TYPE = {type}\n")).Object2.MaximumWeightedRms);
        Assert.Equal(TrackingIssues.None, Of(expected));
        Assert.Equal(TrackingIssues.HighWeightedRms, Of(System.Math.BitIncrement(expected)));
        Assert.Equal(80.0, CdmObjectNotes.MinimumResidualsAcceptedPercent);
    }

    [Fact]
    public void TheAgeOfTheLastObservation_IsFromTheEndOfItsInterval_OrItsStart()
    {
        // 2026-03-01T12:00:00.25 less 2026-02-28 and 2026-02-27
        var age = new TimeSpan(1, 12, 0, 0, 250);
        Assert.Equal(age, Notes("").Object1.LastObservationAge);
        Assert.Equal(age + TimeSpan.FromDays(1), Notes("", text => text.Replace("TIME_LASTOB_END = 2026-02-28T00:00:00\n", "")).Object1.LastObservationAge);

        // An observation after the encounter: a negative age, no limit passed
        var after = Notes("", text => text.Replace("TIME_LASTOB_END = 2026-02-28T00:00:00", "TIME_LASTOB_END = 2026-03-02T12:00:00.25")).Object1;
        Assert.Equal((TimeSpan.FromDays(-1), TrackingIssues.None), (after.LastObservationAge, after.TrackingIssues));
    }
}
