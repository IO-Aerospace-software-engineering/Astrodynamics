// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// A maneuver of a <see cref="ManeuverNotification"/>, in SI units.
/// </summary>
/// <remarks>
/// The values are those the file holds: the dates and the duration to the millisecond, the change of velocity to the micrometre
/// per second, so a notification written and read again has the same ones.
/// </remarks>
public sealed record NotifiedManeuver
{
    /// <summary>The most characters of <see cref="Id"/>.</summary>
    public const int MaximumIdLength = 30;

    internal const string RtnFrame = "RTN";

    private const double MicrometresPerMeter = 1e6;
    private readonly string? _id;
    private readonly string? _ephemerisFileName;
    private readonly Time? _tca;
    private readonly ManeuverStatus? _status;
    private readonly IReadOnlyList<string> _comments = [];
    private readonly IReadOnlyList<NotificationField> _otherFields = [];

    /// <summary>Initializes a maneuver to announce.</summary>
    /// <param name="ignition">The start of the thrust, <c>MAN_EPOCH_IGNITION</c>, in any time scale; for a maneuver executed by a
    /// propagation, the start of its <see cref="Propagator.ExecutedManeuver.ThrustWindow"/>.</param>
    /// <param name="duration">The duration of the thrust, zero for an impulse.</param>
    /// <param name="deltaV">The change of velocity in m/s along the radial, transverse and normal axes of the orbit at the burn
    /// (<see cref="OrbitalParameters.StateVector.ToRtn"/>).</param>
    /// <param name="purpose">Why it is made; for <see cref="ManeuverPurpose.CollisionAvoidance"/>, <see cref="Tca"/> is wanted
    /// too.</param>
    /// <param name="status">Where it stands.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> is negative, a component of
    /// <paramref name="deltaV"/> is not finite, or <paramref name="purpose"/> or <paramref name="status"/> is not one of its
    /// enumeration.</exception>
    public NotifiedManeuver(Time ignition, TimeSpan duration, Vector3 deltaV, ManeuverPurpose purpose, ManeuverStatus status)
        : this(ignition, duration, deltaV, RtnFrame, purpose, status)
    {
    }

    /// <summary>The maneuver of a file, whose purpose and status may be missing.</summary>
    internal NotifiedManeuver(Time ignition, TimeSpan duration, Vector3 deltaV, string referenceFrame, ManeuverPurpose? purpose, ManeuverStatus? status)
    {
        if (duration < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "The duration of a maneuver is zero or more.");
        }

        CcsdsValues.RequireFinite(deltaV, nameof(deltaV));
        _ = purpose?.ToCode();
        Ignition = ToMillisecond(ignition);
        Duration = TimeSpan.FromMilliseconds((long)System.Math.Round(duration.Ticks / (double)TimeSpan.TicksPerMillisecond));
        DeltaV = new Vector3(Round(deltaV.X), Round(deltaV.Y), Round(deltaV.Z));
        ReferenceFrame = referenceFrame;
        Purpose = purpose;
        Status = status;
    }

    /// <summary>The start of the thrust in UTC, <c>MAN_EPOCH_IGNITION</c>; in TAI inside a leap second, which no UTC label
    /// holds.</summary>
    public Time Ignition { get; }

    /// <summary>The duration of the thrust, <c>MAN_DURATION</c>.</summary>
    public TimeSpan Duration { get; }

    /// <summary>The change of velocity in m/s along the axes of <see cref="ReferenceFrame"/>, <c>MAN_DV_1</c> to
    /// <c>MAN_DV_3</c>.</summary>
    public Vector3 DeltaV { get; }

    /// <summary>The axes of <see cref="DeltaV"/>, <c>MAN_REF_FRAME</c>: <c>RTN</c> for a maneuver built here, the text of the file
    /// for one read.</summary>
    public string ReferenceFrame { get; }

    /// <summary>Why it is made, <c>USER_DEFINED_MAN_PURPOSE</c>; null for a file that does not say.</summary>
    public ManeuverPurpose? Purpose { get; }

    /// <summary>Where it stands, <c>USER_DEFINED_MAN_STATUS</c>; null for a file that does not say. The notification that confirms or
    /// cancels a maneuver holds the same one with another status.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of the enumeration.</exception>
    public ManeuverStatus? Status
    {
        get => _status;
        init
        {
            _ = value?.ToCode();
            _status = value;
        }
    }

    /// <summary>
    /// The identifier of the maneuver, <c>USER_DEFINED_MAN_ID</c>, of <see cref="MaximumIdLength"/> characters at most, null for none:
    /// the same one in the notification that confirms or cancels it.
    /// </summary>
    /// <exception cref="ArgumentException">The text is blank or too long, or holds a character that is not a printable ASCII one.</exception>
    public string? Id
    {
        get => _id;
        init => _id = NotificationText.Check(value, nameof(Id), MaximumIdLength);
    }

    /// <summary>The name of the file of the trajectory that holds the maneuver, <c>USER_DEFINED_EPHEM</c>
    /// (<see cref="SpaceTrackFileNames.ForEphemeris"/>), null for none.</summary>
    /// <exception cref="ArgumentException">The text is blank or too long, or holds a character that is not a printable ASCII one.</exception>
    public string? EphemerisFileName
    {
        get => _ephemerisFileName;
        init => _ephemerisFileName = NotificationText.Check(value, nameof(EphemerisFileName));
    }

    /// <summary>The date of the encounter avoided, <c>USER_DEFINED_TCA</c>, given for a
    /// <see cref="ManeuverPurpose.CollisionAvoidance"/>; null otherwise.</summary>
    public Time? Tca
    {
        get => _tca;
        init => _tca = value is { } tca ? ToMillisecond(tca) : null;
    }

    /// <summary>The comments of the maneuver.</summary>
    /// <exception cref="ArgumentNullException">The list is null.</exception>
    public IReadOnlyList<string> Comments
    {
        get => _comments;
        init => _comments = NotificationText.Copy(value, nameof(Comments));
    }

    /// <summary>The fields of the maneuver without a property here, those of a file only: its mass change for instance.</summary>
    public IReadOnlyList<NotificationField> OtherFields
    {
        get => _otherFields;
        internal init => _otherFields = NotificationText.Copy(value, nameof(OtherFields));
    }

    /// <summary>The instant of the file: the nearest millisecond, in UTC or, inside a leap second, in TAI.</summary>
    internal static Time ToMillisecond(in Time instant)
    {
        var tai = instant.ToTai().DateTime;
        long over = tai.Ticks % TimeSpan.TicksPerMillisecond;
        var rounded = tai.AddTicks(over < TimeSpan.TicksPerMillisecond / 2 ? -over : TimeSpan.TicksPerMillisecond - over);
        return CcsdsDate.FromInstant(new Time(rounded, TimeScale.TAI)).ToUtcTime();
    }

    private static double Round(double metersPerSecond) => System.Math.Round(metersPerSecond * MicrometresPerMeter) / MicrometresPerMeter;
}
