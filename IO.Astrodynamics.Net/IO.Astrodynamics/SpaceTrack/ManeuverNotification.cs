// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// A maneuver notification for space-track.org: the maneuvers of a satellite that its operator plans, confirms or cancels, in the
/// layout of the Spaceflight Safety Handbook of the 18th and 19th Space Defense Squadrons (version 1.7, April 2023, pages 30 to 36).
/// </summary>
/// <remarks>
/// <para>
/// The file borrows the keywords of the OPM in the text form, but it is not an OPM of the standard: it may hold no state, and the
/// fields of the service follow each maneuver. <see cref="Ccsds.Opm"/> refuses it and this type reads it; an OPM of the standard is
/// read by <see cref="Ccsds.Opm"/>.
/// </para>
/// <para>
/// A notification built here holds neither state, mass nor covariance: the trajectory sent with it has them
/// (<see cref="Body.Spacecraft.Spacecraft.ToOem"/>). Those of a file read are kept in <see cref="OtherFields"/>.
/// </para>
/// <para>The library follows the handbook; no file it wrote was sent to the service yet.</para>
/// </remarks>
public sealed partial class ManeuverNotification
{
    /// <summary>The classification of every file the site takes.</summary>
    public const string Unclassified = "UNCLASSIFIED";

    private readonly string? _classification = Unclassified;
    private readonly IReadOnlyList<string> _comments = [];
    private readonly IReadOnlyList<NotificationField> _otherFields = [];

    /// <summary>Initializes a notification.</summary>
    /// <param name="originator">The name of the account of the organization on space-track.org, <c>ORIGINATOR</c>.</param>
    /// <param name="objectName">The name of the satellite, <c>OBJECT_NAME</c>.</param>
    /// <param name="noradCatalogId">Its catalogue number, from 1 to 999999999, <c>USER_DEFINED_NORAD_CAT_ID</c>.</param>
    /// <param name="creationDate">The date of the file, in any time scale, kept to the millisecond.</param>
    /// <param name="maneuvers">The maneuvers, one at least, in the order of the file.</param>
    /// <exception cref="ArgumentNullException">A text or the list is null.</exception>
    /// <exception cref="ArgumentException">A text is blank or too long, or holds a character that is not a printable ASCII one; or
    /// <paramref name="maneuvers"/> is empty or holds null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="noradCatalogId"/> is out of its range.</exception>
    public ManeuverNotification(string originator, string objectName, int noradCatalogId, Time creationDate, IReadOnlyList<NotifiedManeuver> maneuvers)
        : this(originator, objectName, creationDate, maneuvers)
    {
        _ = SpaceTrackFileNames.FormatNumber(noradCatalogId, nameof(noradCatalogId));
        NoradCatalogId = noradCatalogId;
    }

    /// <summary>The notification of a file, whose catalogue number may be missing.</summary>
    internal ManeuverNotification(string originator, string objectName, Time creationDate, IReadOnlyList<NotifiedManeuver> maneuvers)
    {
        ArgumentNullException.ThrowIfNull(originator);
        ArgumentNullException.ThrowIfNull(objectName);
        Originator = NotificationText.Check(originator, nameof(originator))!;
        ObjectName = NotificationText.Check(objectName, nameof(objectName))!;
        CreationDate = NotifiedManeuver.ToMillisecond(creationDate);
        Maneuvers = NotificationText.Copy(maneuvers, nameof(maneuvers));
        if (Maneuvers.Count == 0 || Maneuvers.Contains(null!))
        {
            throw new ArgumentException("A notification holds one maneuver at least, and no null.", nameof(maneuvers));
        }
    }

    /// <summary>The version of the format, <c>CCSDS_OPM_VERS</c>: <c>2.0</c>, that of the handbook, or that of the file read.</summary>
    public string Version { get; internal init; } = "2.0";

    /// <summary>The date of the file in UTC, <c>CREATION_DATE</c>.</summary>
    public Time CreationDate { get; }

    /// <summary>The account of the organization on space-track.org, <c>ORIGINATOR</c>.</summary>
    public string Originator { get; }

    /// <summary>
    /// Whether the service may share the notification with the other operators, <c>USER_DEFINED_RELEASABILITY</c>: <c>PUBLIC</c> or, by
    /// default, <c>PRIVATE</c>. Null leaves the field out, which the service takes as private.
    /// </summary>
    public bool? IsPublic { get; init; } = false;

    /// <summary>The classification, <c>USER_DEFINED_CLASSIFICATION</c>: <see cref="Unclassified"/>, or the text of the file read,
    /// null when it has none.</summary>
    public string? Classification
    {
        get => _classification;
        internal init => _classification = value;
    }

    /// <summary>The name of the satellite, <c>OBJECT_NAME</c>.</summary>
    public string ObjectName { get; }

    /// <summary>The catalogue number of the satellite, <c>USER_DEFINED_NORAD_CAT_ID</c>, written with 5 or 9 digits; null for a file
    /// that has none, which the handbook does not allow.</summary>
    public int? NoradCatalogId { get; internal init; }

    /// <summary>The maneuvers, one at least.</summary>
    public IReadOnlyList<NotifiedManeuver> Maneuvers { get; }

    /// <summary>The comments of the head of the file.</summary>
    /// <exception cref="ArgumentNullException">The list is null.</exception>
    public IReadOnlyList<string> Comments
    {
        get => _comments;
        init => _comments = NotificationText.Copy(value, nameof(Comments));
    }

    /// <summary>The fields before the maneuvers without a property here, those of a file only: its optional state, mass and
    /// covariance for instance.</summary>
    public IReadOnlyList<NotificationField> OtherFields
    {
        get => _otherFields;
        internal init => _otherFields = NotificationText.Copy(value, nameof(OtherFields));
    }

    /// <summary>
    /// The keywords that the handbook wants and this notification has not, empty for a complete one: those missing from a file read,
    /// and the date of the encounter (<see cref="NotifiedManeuver.Tca"/>) of a collision avoidance.
    /// </summary>
    /// <returns>The keywords, each once.</returns>
    public IReadOnlyList<string> GetMissingFields()
    {
        var missing = new List<string>();
        if (Classification == null)
        {
            missing.Add(NotificationKvn.ClassificationKeyword);
        }

        if (NoradCatalogId == null)
        {
            missing.Add(NotificationKvn.NoradKeyword);
        }

        if (Maneuvers.Any(m => m.Purpose == null))
        {
            missing.Add(NotificationKvn.PurposeKeyword);
        }

        if (Maneuvers.Any(m => m is { Purpose: ManeuverPurpose.CollisionAvoidance, Tca: null }))
        {
            missing.Add(NotificationKvn.TcaKeyword);
        }

        if (Maneuvers.Any(m => m.Status == null))
        {
            missing.Add(NotificationKvn.StatusKeyword);
        }

        return missing.AsReadOnly();
    }

    /// <summary>Whether a text is a maneuver notification rather than an OPM of the standard: it has the version keyword of the OPM
    /// and a purpose or a status of the service.</summary>
    /// <param name="text">The text of a file, or null.</param>
    /// <returns>True for a text to give to <see cref="Parse"/>; it may still be refused.</returns>
    public static bool IsNotification(string? text) => text != null && VersionLine().IsMatch(text) && ServiceLine().IsMatch(text);

    [GeneratedRegex(@"^\uFEFF?[ \t]*CCSDS_OPM_VERS[ \t]*=", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex VersionLine();

    [GeneratedRegex(@"^[ \t]*USER_DEFINED_MAN_(PURPOSE|STATUS)[ \t]*=", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ServiceLine();

    /// <summary>Reads the notification of a file.</summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The notification; <see cref="GetMissingFields"/> says what the handbook wants and it has not.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="ManeuverNotificationException">The file is not a notification.</exception>
    public static ManeuverNotification Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Parse(File.ReadAllText(path));
    }

    /// <summary>Reads the notification of a text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The notification; <see cref="GetMissingFields"/> says what the handbook wants and it has not.</returns>
    /// <remarks>
    /// The fields are read in any order, those of a maneuver from its <c>MAN_EPOCH_IGNITION</c> on. A keyword that is neither one of
    /// the OPM nor <c>USER_DEFINED_</c>, a field given twice, a unit other than that of the field and a value that is not
    /// one of its field are refused. The fields without a property are in <see cref="OtherFields"/> and
    /// <see cref="NotifiedManeuver.OtherFields"/>, their values not checked.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="ManeuverNotificationException">The text is not a notification.</exception>
    public static ManeuverNotification Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return NotificationKvn.Read(text);
    }

    /// <summary><see cref="Load"/> without an exception for a file that does not exist or is not a notification.</summary>
    /// <param name="path">The path of the file, or null.</param>
    /// <param name="result">The notification, or null.</param>
    /// <returns>Whether the file holds one; an error reading an existing file throws.</returns>
    public static bool TryLoad(string? path, [NotNullWhen(true)] out ManeuverNotification? result)
    {
        result = null;
        return File.Exists(path) && TryParse(File.ReadAllText(path), out result);
    }

    /// <summary><see cref="Parse"/> without an exception for a text that is not a notification.</summary>
    /// <param name="text">The text, or null.</param>
    /// <param name="result">The notification, or null.</param>
    /// <returns>Whether the text holds one.</returns>
    public static bool TryParse(string? text, [NotNullWhen(true)] out ManeuverNotification? result)
    {
        result = null;
        if (text == null)
        {
            return false;
        }

        try
        {
            result = Parse(text);
            return true;
        }
        catch (ManeuverNotificationException)
        {
            return false;
        }
    }

    /// <summary>
    /// The text of the file: the dates and the durations to the millisecond, the changes of velocity in km/s with nine decimals,
    /// printable ASCII characters only.
    /// </summary>
    /// <param name="allowMissingFields">Whether a notification that lacks fields the handbook wants (<see cref="GetMissingFields"/>)
    /// is written all the same; false by default.</param>
    /// <returns>The text, its lines ended by a line feed.</returns>
    /// <exception cref="InvalidOperationException">Fields are missing, which the exception names; or a comment holds a character that
    /// is not a printable ASCII one.</exception>
    public string ToKvn(bool allowMissingFields = false)
    {
        var missing = GetMissingFields();
        return missing.Count == 0 || allowMissingFields
            ? NotificationKvn.Write(this)
            : throw new InvalidOperationException($"The notification lacks fields that space-track.org wants: {string.Join(", ", missing)}.");
    }

    /// <summary>Writes the file, replacing it: the text of <see cref="ToKvn"/>, in ASCII.</summary>
    /// <param name="path">The path of the file; <see cref="SpaceTrackFileNames.ForNotification"/> gives its name.</param>
    /// <param name="allowMissingFields">As <see cref="ToKvn"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="InvalidOperationException">As <see cref="ToKvn"/>; nothing is written.</exception>
    public void Save(string path, bool allowMissingFields = false)
    {
        ArgumentNullException.ThrowIfNull(path);
        var text = ToKvn(allowMissingFields);
        File.WriteAllText(path, text, Encoding.ASCII);
    }

    /// <inheritdoc />
    public override string ToString() => $"Maneuver notification[{ObjectName}, {NoradCatalogId}, {Maneuvers.Count} maneuvers]";
}
