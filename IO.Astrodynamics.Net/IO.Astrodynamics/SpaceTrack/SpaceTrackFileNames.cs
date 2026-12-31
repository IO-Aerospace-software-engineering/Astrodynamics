// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Globalization;
using System.Linq;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// The names of the files that space-track.org takes, as its Spaceflight Safety Handbook asks for them (version 1.7, April 2023):
/// the site reads the satellite, the start and the kind of a trajectory in the name of its file.
/// </summary>
/// <remarks>The fields of a name are separated by underscores, so a text given here keeps its letters without accent, its digits and
/// its hyphens only: <c>ISS (ZARYA)</c> becomes <c>ISSZARYA</c>.</remarks>
public static class SpaceTrackFileNames
{
    /// <summary>
    /// The name of the file of a trajectory (OEM):
    /// <c>MEME_&lt;number&gt;_&lt;name&gt;_&lt;day of the year, hour and minute of the start&gt;_&lt;operational or special&gt;_&lt;note&gt;_unclassified.txt</c>,
    /// such as <c>MEME_99999_TERN_0030812_special_mnvr_unclassified.txt</c>.
    /// </summary>
    /// <param name="noradCatalogId">The catalogue number, from 1 to 999999999: written with 5 digits, or 9 above 99999.</param>
    /// <param name="objectName">The name of the satellite, that of the catalogue preferably.</param>
    /// <param name="start">The first date of the trajectory, in any time scale; its UTC is cut to the minute.</param>
    /// <param name="kind">Whether the satellite will follow this trajectory or it is one under study.</param>
    /// <param name="note">A free text, such as <c>mnvr</c> or <c>nomnvr</c>; empty by default, which leaves two underscores.</param>
    /// <returns>The name of the file.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="noradCatalogId"/> is out of its range, or
    /// <paramref name="kind"/> is not one of the enumeration.</exception>
    /// <exception cref="ArgumentException"><paramref name="objectName"/> holds no letter without accent and no digit.</exception>
    public static string ForEphemeris(int noradCatalogId, string objectName, Time start, SpaceTrackEphemerisKind kind, string? note = null)
    {
        var kindText = kind switch
        {
            SpaceTrackEphemerisKind.Operational => "operational",
            SpaceTrackEphemerisKind.Special => "special",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The value is not one of the enumeration.")
        };
        var date = start.ToUtc().DateTime;
        return string.Create(CultureInfo.InvariantCulture,
            $"MEME_{FormatNumber(noradCatalogId, nameof(noradCatalogId))}_{Field(objectName, nameof(objectName))}_{date.DayOfYear:000}{date:HHmm}_{kindText}_{Keep(note)}_unclassified.txt");
    }

    /// <summary>
    /// The name of the file of a maneuver notification: <c>&lt;account&gt;_&lt;date and time&gt;_&lt;number&gt;&lt;purpose&gt;.opm</c>, the
    /// date and time the year, the day of the year, the hour, the minute and the second, such as
    /// <c>EXAMPLE_2027003081200_99999COLA.opm</c>.
    /// </summary>
    /// <param name="notification">The notification: its originator, its creation date, its catalogue number and the purpose of its
    /// first maneuver, a number or a purpose that a notification read does not give being left out.</param>
    /// <returns>The name of the file.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="notification"/> is null.</exception>
    /// <exception cref="ArgumentException">The originator holds no letter without accent and no digit.</exception>
    public static string ForNotification(ManeuverNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var date = notification.CreationDate.ToUtc().DateTime;
        var number = notification.NoradCatalogId is { } id ? FormatNumber(id, nameof(notification)) : "";
        return string.Create(CultureInfo.InvariantCulture,
            $"{Field(notification.Originator, nameof(notification))}_{date:yyyy}{date.DayOfYear:000}{date:HHmmss}_{number}{notification.Maneuvers[0].Purpose?.ToCode()}.opm");
    }

    /// <summary>A catalogue number as the service writes it: 5 digits, or 9 for a number that 5 do not hold.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The number is not from 1 to 999999999.</exception>
    internal static string FormatNumber(int noradCatalogId, string parameter)
    {
        if (noradCatalogId is < 1 or > 999_999_999)
        {
            throw new ArgumentOutOfRangeException(parameter, noradCatalogId, "A catalogue number is from 1 to 999999999.");
        }

        return noradCatalogId.ToString(noradCatalogId <= 99_999 ? "00000" : "000000000", CultureInfo.InvariantCulture);
    }

    private static string Field(string text, string parameter)
    {
        ArgumentNullException.ThrowIfNull(text, parameter);
        var kept = Keep(text);
        return kept.Any(char.IsAsciiLetterOrDigit)
            ? kept
            : throw new ArgumentException($"'{text}' holds no letter without accent and no digit, which the name of the file is made of.", parameter);
    }

    private static string Keep(string? text) => string.Concat((text ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c == '-'));
}
