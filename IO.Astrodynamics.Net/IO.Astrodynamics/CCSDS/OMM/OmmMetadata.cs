// Copyright 2023. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using IO.Astrodynamics.Ccsds;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// Represents the metadata section of an OMM message.
/// </summary>
public class OmmMetadata
{
    /// <summary>
    /// Gets the object name (e.g., "ISS (ZARYA)").
    /// </summary>
    public string ObjectName { get; }

    /// <summary>
    /// Gets the object ID (e.g., international designator "1998-067A").
    /// </summary>
    public string ObjectId { get; }

    /// <summary>
    /// Gets the name of the orbit center (e.g., "EARTH").
    /// </summary>
    public string CenterName { get; }

    /// <summary>
    /// Gets the reference frame for the orbital elements (e.g., "TEME").
    /// </summary>
    public string ReferenceFrame { get; }

    /// <summary>
    /// Gets the reference frame as an enum value (if recognized), parsed from <see cref="ReferenceFrame"/> trimmed and in
    /// any letter case, the text kept as read for the writer (#749).
    /// </summary>
    public CcsdsReferenceFrame? ReferenceFrameEnum { get; }

    /// <summary>
    /// Gets the reference frame epoch (optional, for non-standard epochs).
    /// </summary>
    /// <remarks>
    /// A UTC date read as 23:59:60.f on the eve of a leap second (#616) holds no <see cref="DateTime"/>: this reads the
    /// second before, 23:59:59.f, the UTC label of its instant (<see cref="IO.Astrodynamics.TimeSystem.Time.ToUtc"/>);
    /// the writer writes its instant <c>23:59:60.fffffff</c>.
    /// </remarks>
    public DateTime? ReferenceFrameEpoch { get; }

    /// <summary>The TAI instant of a <see cref="ReferenceFrameEpoch"/> read in a leap second, otherwise null (#616).</summary>
    internal IO.Astrodynamics.TimeSystem.Time? ReferenceFrameEpochLeapSecond { get; init; }

    /// <summary>The reference frame epoch as a date of a message, null for none.</summary>
    internal CcsdsDate? ReferenceFrameEpochDate =>
        ReferenceFrameEpoch is { } epoch ? new CcsdsDate(epoch, ReferenceFrameEpochLeapSecond) : null;

    /// <summary>
    /// Gets the time system used (e.g., "UTC").
    /// </summary>
    public string TimeSystem { get; }

    /// <summary>
    /// Gets the time system as an enum value (if recognized), parsed from <see cref="TimeSystem"/> trimmed and in any
    /// letter case, the text kept as read for the writer (#749).
    /// </summary>
    public CcsdsTimeSystem? TimeSystemEnum { get; }

    /// <summary>
    /// Gets the mean element theory used (e.g., "SGP4").
    /// </summary>
    public string MeanElementTheory { get; }

    /// <summary>
    /// The <c>OBJECT_ID</c> of an object without an international designator, which
    /// <see cref="OrbitalParameters.Tle.ToOmm"/> writes for blank columns 10-17 and <see cref="Omm.ToTle"/> reads back as them, trimmed and in any letter case (#604, decided by
    /// S. Guillet, 2026-11-18; CCSDS's value for an unknown designator, confirmed by S. Guillet, 2026-11-18).
    /// </summary>
    internal const string UnknownObjectId = "UNKNOWN";

    /// <summary>
    /// Whether <paramref name="objectId"/> is <see cref="UnknownObjectId"/>, trimmed and in any letter case: the rule by
    /// which <see cref="Omm.ToTle"/> reads it as blank columns and the validator does not report it as a malformed
    /// designator (#604, #764).
    /// </summary>
    internal static bool IsUnknownObjectId(string objectId) =>
        objectId != null && string.Equals(objectId.Trim(), UnknownObjectId, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether <paramref name="year"/>, the launch year of an <c>OBJECT_ID</c> (YYYY-NNNP), lies within 1957 to 2056, the
    /// years the two-digit year of a TLE designator (columns 10-11) holds and <see cref="OrbitalParameters.Tle.ToOmm"/> reads
    /// back (57 to 99 are 1957 to 1999, 00 to 56 are 2000 to 2056: the pivot of SGP4's <c>getelm_c</c>, <c>FRSTYR</c> 1957,
    /// the range of the TLE epoch, #880): the one range of <see cref="Omm.ToTle"/> and of the validator (#917, decided by
    /// S. Guillet, 2026-12-07; before, the conversion took 1957 to 2099 and wrote 2057 to 2099 a century off, and the
    /// validator took 1957 to 2100).
    /// </summary>
    internal static bool IsLaunchYearInTleRange(int year) =>
        year is >= OrbitalParameters.Tle.FirstEpochYear and <= OrbitalParameters.Tle.LastEpochYear;

    /// <summary>
    /// Reads <paramref name="objectId"/>, trimmed as <see cref="IsUnknownObjectId"/> trims it, as an international designator
    /// YYYY-NNNP: four ASCII digits of the launch year, a hyphen, three ASCII digits of the launch number and one to three
    /// capital letters A-Z of the piece, nothing else (no sign, blank or other digit inside, no lower-case or other letter);
    /// the one syntax of <see cref="Omm.ToTle"/> and of the validator (#938, #939). The launch year is not checked here:
    /// <see cref="IsStandardInternationalDesignator"/> adds the range of <see cref="IsLaunchYearInTleRange"/>.
    /// </summary>
    /// <param name="objectId">The <c>OBJECT_ID</c>.</param>
    /// <param name="launchYear">The launch year, 0 when the syntax does not hold.</param>
    /// <param name="launchNumberAndPiece">The three digits of the launch number and the piece (NNNP), null when the syntax
    /// does not hold.</param>
    /// <returns>Whether <paramref name="objectId"/> is YYYY-NNNP.</returns>
    internal static bool TryReadInternationalDesignator(string objectId, out int launchYear, out string launchNumberAndPiece)
    {
        launchYear = 0;
        launchNumberAndPiece = null;
        var id = objectId?.Trim();
        // YYYY-NNN then one to three letters: 9 to 11 characters
        if (id is not { Length: >= 9 and <= 11 } || id[4] != '-')
            return false;

        for (var i = 0; i < 8; i++)
        {
            if (i != 4 && !char.IsAsciiDigit(id[i]))
                return false;
        }

        for (var i = 8; i < id.Length; i++)
        {
            if (!char.IsAsciiLetterUpper(id[i]))
                return false;
        }

        launchYear = int.Parse(id.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture);
        launchNumberAndPiece = id.Substring(5);
        return true;
    }

    /// <summary>
    /// Whether <paramref name="objectId"/> is a standard international designator, YYYY-NNNP of
    /// <see cref="TryReadInternationalDesignator"/> whose launch year lies within 1957 to 2056
    /// (<see cref="IsLaunchYearInTleRange"/>): the designators the validator takes without its information message, each one
    /// <see cref="Omm.ToTle"/> writes as its TLE form YYNNNP (#917, #939).
    /// </summary>
    internal static bool IsStandardInternationalDesignator(string objectId) =>
        TryReadInternationalDesignator(objectId, out var launchYear, out _) && IsLaunchYearInTleRange(launchYear);

    // The three other spellings of a designator that Omm.ToTle writes (#938, decided by S. Guillet, 2026-12-08): YYYYNNNP,
    // YY-NNNP and YYYY-NNN-P, ASCII digits and capital letters A-Z only, \z so that no final newline matches
    private static readonly Regex OtherDesignatorSpellings = new(
        @"^(?:(?<year>[0-9]{4})(?<rest>[0-9]{3}[A-Z]{1,3})|(?<yy>[0-9]{2})-(?<rest>[0-9]{3}[A-Z]{1,3})|" +
        @"(?<year>[0-9]{4})-(?<number>[0-9]{3})-(?<piece>[A-Z]{1,3}))\z", RegexOptions.CultureInvariant);

    /// <summary>
    /// Reads <paramref name="objectId"/>, trimmed, as one of the three other spellings of an international designator that
    /// <see cref="Omm.ToTle"/> writes, as it wrote them before #938: YYYYNNNP without the hyphen (<c>1998067A</c>), YY-NNNP
    /// (<c>98-067A</c>) and YYYY-NNN-P (<c>1998-067-A</c>), ASCII digits and one to three capital letters A-Z, a four-digit
    /// launch year within 1957 to 2056 (<see cref="IsLaunchYearInTleRange"/>); each one designator only (#938, decided by
    /// S. Guillet, 2026-12-08). They are not the CCSDS form: the validator reports them with its information message.
    /// </summary>
    /// <param name="objectId">The <c>OBJECT_ID</c>.</param>
    /// <param name="designator">The designator in TLE form, YYNNNP (<c>98067A</c>), null when the spelling does not hold.</param>
    /// <returns>Whether <paramref name="objectId"/> is one of the three spellings.</returns>
    internal static bool TryReadOtherDesignatorSpelling(string objectId, out string designator)
    {
        designator = null;
        var id = objectId?.Trim();
        if (string.IsNullOrEmpty(id))
            return false;

        var match = OtherDesignatorSpellings.Match(id);
        if (!match.Success)
            return false;

        if (match.Groups["yy"].Success)
        {
            designator = match.Groups["yy"].Value + match.Groups["rest"].Value;
            return true;
        }

        var year = match.Groups["year"].Value;
        if (!IsLaunchYearInTleRange(int.Parse(year, NumberStyles.None, CultureInfo.InvariantCulture)))
            return false;

        designator = year.Substring(2) + (match.Groups["rest"].Success
            ? match.Groups["rest"].Value
            : match.Groups["number"].Value + match.Groups["piece"].Value);
        return true;
    }

    /// <summary>
    /// Gets the mean element theory as an enum value (if recognized), parsed from <see cref="MeanElementTheory"/> trimmed
    /// and in any letter case, the text kept as read for the writer (#749).
    /// </summary>
    public MeanElementTheory? MeanElementTheoryEnum { get; }

    /// <summary>
    /// Gets optional comments associated with the metadata.
    /// </summary>
    public IReadOnlyList<string> Comments { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="OmmMetadata"/> class.
    /// </summary>
    /// <param name="objectName">The object name.</param>
    /// <param name="objectId">The object ID (international designator).</param>
    /// <param name="centerName">The orbit center name.</param>
    /// <param name="referenceFrame">The reference frame.</param>
    /// <param name="timeSystem">The time system.</param>
    /// <param name="meanElementTheory">The mean element theory.</param>
    /// <param name="referenceFrameEpoch">Optional reference frame epoch.</param>
    /// <param name="comments">Optional comments.</param>
    public OmmMetadata(
        string objectName,
        string objectId,
        string centerName,
        string referenceFrame,
        string timeSystem,
        string meanElementTheory,
        DateTime? referenceFrameEpoch = null,
        IReadOnlyList<string> comments = null)
    {
        if (string.IsNullOrWhiteSpace(objectName))
            throw new ArgumentException("Object name is required.", nameof(objectName));
        if (string.IsNullOrWhiteSpace(objectId))
            throw new ArgumentException("Object ID is required.", nameof(objectId));
        if (string.IsNullOrWhiteSpace(centerName))
            throw new ArgumentException("Center name is required.", nameof(centerName));
        if (string.IsNullOrWhiteSpace(referenceFrame))
            throw new ArgumentException("Reference frame is required.", nameof(referenceFrame));
        if (string.IsNullOrWhiteSpace(timeSystem))
            throw new ArgumentException("Time system is required.", nameof(timeSystem));
        if (string.IsNullOrWhiteSpace(meanElementTheory))
            throw new ArgumentException("Mean element theory is required.", nameof(meanElementTheory));

        ObjectName = objectName;
        ObjectId = objectId;
        CenterName = centerName;
        ReferenceFrame = referenceFrame;
        ReferenceFrameEnum = TryParseReferenceFrame(referenceFrame);
        ReferenceFrameEpoch = referenceFrameEpoch;
        TimeSystem = timeSystem;
        TimeSystemEnum = TryParseTimeSystem(timeSystem);
        MeanElementTheory = meanElementTheory;
        MeanElementTheoryEnum = TryParseMeanElementTheory(meanElementTheory);
        Comments = comments ?? Array.Empty<string>();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="OmmMetadata"/> class using enum values.
    /// </summary>
    /// <param name="objectName">The object name.</param>
    /// <param name="objectId">The object ID (international designator).</param>
    /// <param name="centerName">The orbit center name.</param>
    /// <param name="referenceFrame">The reference frame enum.</param>
    /// <param name="timeSystem">The time system enum.</param>
    /// <param name="meanElementTheory">The mean element theory enum.</param>
    /// <param name="referenceFrameEpoch">Optional reference frame epoch.</param>
    /// <param name="comments">Optional comments.</param>
    public OmmMetadata(
        string objectName,
        string objectId,
        string centerName,
        CcsdsReferenceFrame referenceFrame,
        CcsdsTimeSystem timeSystem,
        MeanElementTheory meanElementTheory,
        DateTime? referenceFrameEpoch = null,
        IReadOnlyList<string> comments = null)
    {
        if (string.IsNullOrWhiteSpace(objectName))
            throw new ArgumentException("Object name is required.", nameof(objectName));
        if (string.IsNullOrWhiteSpace(objectId))
            throw new ArgumentException("Object ID is required.", nameof(objectId));
        if (string.IsNullOrWhiteSpace(centerName))
            throw new ArgumentException("Center name is required.", nameof(centerName));

        ObjectName = objectName;
        ObjectId = objectId;
        CenterName = centerName;
        ReferenceFrame = GetEnumDescription(referenceFrame);
        ReferenceFrameEnum = referenceFrame;
        ReferenceFrameEpoch = referenceFrameEpoch;
        TimeSystem = GetEnumDescription(timeSystem);
        TimeSystemEnum = timeSystem;
        MeanElementTheory = GetEnumDescription(meanElementTheory);
        MeanElementTheoryEnum = meanElementTheory;
        Comments = comments ?? Array.Empty<string>();
    }

    /// <summary>
    /// Creates an OmmMetadata for a standard SGP4/TEME configuration.
    /// </summary>
    public static OmmMetadata CreateForSgp4(
        string objectName,
        string objectId,
        IReadOnlyList<string> comments = null)
    {
        return new OmmMetadata(
            objectName,
            objectId,
            "EARTH",
            CcsdsReferenceFrame.TEME,
            CcsdsTimeSystem.UTC,
            Ccsds.MeanElementTheory.SGP4,
            comments: comments);
    }

    // The value trimmed, in any letter case: #679's rule for the keyword values of the metadata (#749)
    private static CcsdsReferenceFrame? TryParseReferenceFrame(string value)
    {
        foreach (CcsdsReferenceFrame frame in Enum.GetValues<CcsdsReferenceFrame>())
        {
            if (GetEnumDescription(frame).Equals(value.Trim(), StringComparison.OrdinalIgnoreCase))
                return frame;
        }
        return null;
    }

    // The value trimmed, in any letter case: #679's rule for the keyword values of the metadata (#749)
    private static CcsdsTimeSystem? TryParseTimeSystem(string value)
    {
        foreach (CcsdsTimeSystem ts in Enum.GetValues<CcsdsTimeSystem>())
        {
            if (GetEnumDescription(ts).Equals(value.Trim(), StringComparison.OrdinalIgnoreCase))
                return ts;
        }
        return null;
    }

    // The value trimmed, in any letter case: #679's rule for the keyword values of the metadata (#749)
    private static MeanElementTheory? TryParseMeanElementTheory(string value)
    {
        foreach (MeanElementTheory theory in Enum.GetValues<MeanElementTheory>())
        {
            if (GetEnumDescription(theory).Equals(value.Trim(), StringComparison.OrdinalIgnoreCase))
                return theory;
        }
        return null;
    }

    private static string GetEnumDescription<T>(T value) where T : Enum
    {
        var field = value.GetType().GetField(value.ToString());
        var attribute = field?.GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), false)
            as System.ComponentModel.DescriptionAttribute[];
        return attribute?.Length > 0 ? attribute[0].Description : value.ToString();
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return $"OmmMetadata[{ObjectName}, {ObjectId}, {ReferenceFrame}, {TimeSystem}, {MeanElementTheory}]";
    }
}
