// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The metadata of a block of an OEM (CCSDS 502.0-B-3, table 5-3): the object, the centre, the frame and the time system of its
/// states, its time span and how to interpolate them.
/// </summary>
public sealed class OemMetadata
{
    /// <summary>Initializes the metadata of a block from the texts of the message.</summary>
    /// <param name="objectName">The name of the object (<c>OBJECT_NAME</c>).</param>
    /// <param name="objectId">Its international designator, or <c>UNKNOWN</c> (<c>OBJECT_ID</c>).</param>
    /// <param name="centerName">The centre of the states (<c>CENTER_NAME</c>).</param>
    /// <param name="referenceFrame">Their frame (<c>REF_FRAME</c>), by its CCSDS name: <c>GCRF</c> or <c>ICRF</c> for values in
    /// <see cref="Frames.Frame.ICRF"/>, whose <see cref="Frames.Frame.Name"/>, <c>J2000</c>, is <c>EME2000</c> in a message (#1104).</param>
    /// <param name="timeSystem">The time system of every date of the block (<c>TIME_SYSTEM</c>).</param>
    /// <param name="startTime">The start of the time span of the block (<c>START_TIME</c>).</param>
    /// <param name="stopTime">Its end (<c>STOP_TIME</c>).</param>
    /// <param name="useableStartTime">The start of the part of it to use (<c>USEABLE_START_TIME</c>), or null for all.</param>
    /// <param name="useableStopTime">Its end (<c>USEABLE_STOP_TIME</c>), or null.</param>
    /// <param name="interpolation">The recommended interpolation (<c>INTERPOLATION</c>), or null.</param>
    /// <param name="interpolationDegree">Its degree (<c>INTERPOLATION_DEGREE</c>), or null.</param>
    /// <param name="referenceFrameEpoch">The date of the frame when it needs one (<c>REF_FRAME_EPOCH</c>), or null.</param>
    /// <param name="comments">The comments, or null.</param>
    /// <exception cref="ArgumentException">One of the five first texts is empty or blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="interpolationDegree"/> is below 1.</exception>
    public OemMetadata(string objectName, string objectId, string centerName, string referenceFrame, string timeSystem,
        DateTime startTime, DateTime stopTime, DateTime? useableStartTime = null, DateTime? useableStopTime = null,
        string? interpolation = null, int? interpolationDegree = null, DateTime? referenceFrameEpoch = null,
        IReadOnlyList<string>? comments = null)
        : this(objectName, objectId, centerName, referenceFrame, timeSystem, CcsdsDate.FromReading(startTime),
            CcsdsDate.FromReading(stopTime), CcsdsDate.FromReading(useableStartTime), CcsdsDate.FromReading(useableStopTime),
            interpolation, interpolationDegree, CcsdsDate.FromReading(referenceFrameEpoch), comments)
    {
    }

    internal OemMetadata(string objectName, string objectId, string centerName, string referenceFrame, string timeSystem,
        CcsdsDate startTime, CcsdsDate stopTime, CcsdsDate? useableStartTime, CcsdsDate? useableStopTime,
        string? interpolation, int? interpolationDegree, CcsdsDate? referenceFrameEpoch, IReadOnlyList<string>? comments)
    {
        ObjectName = Required(objectName, nameof(objectName));
        ObjectId = Required(objectId, nameof(objectId));
        CenterName = Required(centerName, nameof(centerName));
        ReferenceFrame = Required(referenceFrame, nameof(referenceFrame));
        TimeSystem = Required(timeSystem, nameof(timeSystem));
        if (interpolationDegree < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(interpolationDegree), interpolationDegree, "The degree of an interpolation is 1 or more.");
        }

        ReferenceFrameEnum = CcsdsFrameNames.Parse(referenceFrame);
        TimeSystemEnum = CcsdsTimeSystemMapping.Parse(timeSystem);
        StartDate = startTime;
        StopDate = stopTime;
        UseableStartDate = useableStartTime;
        UseableStopDate = useableStopTime;
        Interpolation = interpolation;
        InterpolationEnum = interpolation == null ? null : ParseInterpolation(interpolation);
        InterpolationDegree = interpolationDegree;
        ReferenceFrameEpochDate = referenceFrameEpoch;
        Comments = comments ?? Array.Empty<string>();
    }

    /// <summary>The name of the object.</summary>
    public string ObjectName { get; }

    /// <summary>The international designator of the object, or <c>UNKNOWN</c>.</summary>
    public string ObjectId { get; }

    /// <summary>The centre of the states.</summary>
    public string CenterName { get; }

    /// <summary>The frame of the states, as the message gives it.</summary>
    public string ReferenceFrame { get; }

    /// <summary>The frame of the states, <see cref="CcsdsReferenceFrame.EME2000"/> for <c>J2000</c> too (#1104), null for a name
    /// outside <see cref="CcsdsReferenceFrame"/>.</summary>
    public CcsdsReferenceFrame? ReferenceFrameEnum { get; }

    /// <summary>The date of the frame, or null.</summary>
    public DateTime? ReferenceFrameEpoch => ReferenceFrameEpochDate?.Reading;

    /// <summary>The time system of the dates of the block, as the message gives it.</summary>
    public string TimeSystem { get; }

    /// <summary>The time system, null for a name outside <see cref="CcsdsTimeSystem"/>.</summary>
    public CcsdsTimeSystem? TimeSystemEnum { get; }

    /// <summary>The start of the time span of the block, in its time system.</summary>
    public DateTime StartTime => StartDate.Reading;

    /// <summary>The end of the time span of the block, in its time system.</summary>
    public DateTime StopTime => StopDate.Reading;

    /// <summary>The start of the part of the time span to use, or null for its start: the states before it only serve the
    /// interpolation.</summary>
    public DateTime? UseableStartTime => UseableStartDate?.Reading;

    /// <summary>The end of the part of the time span to use, or null for its end.</summary>
    public DateTime? UseableStopTime => UseableStopDate?.Reading;

    /// <summary>The recommended interpolation, as the message gives it, or null.</summary>
    public string? Interpolation { get; }

    /// <summary>The recommended interpolation, null without one or for a name outside <see cref="OemInterpolation"/>.</summary>
    public OemInterpolation? InterpolationEnum { get; }

    /// <summary>The degree of the recommended interpolation, or null.</summary>
    public int? InterpolationDegree { get; }

    /// <summary>The comments of the metadata.</summary>
    public IReadOnlyList<string> Comments { get; }

    // The dates with their instant inside a leap second
    internal CcsdsDate StartDate { get; }
    internal CcsdsDate StopDate { get; }
    internal CcsdsDate? UseableStartDate { get; }
    internal CcsdsDate? UseableStopDate { get; }
    internal CcsdsDate? ReferenceFrameEpochDate { get; }

    /// <summary>The dates of the metadata.</summary>
    internal IEnumerable<CcsdsDate> Dates =>
        new[] { StartDate, StopDate, UseableStartDate, UseableStopDate, ReferenceFrameEpochDate }.OfType<CcsdsDate>();

    /// <inheritdoc />
    public override string ToString() => $"OemMetadata[{ObjectName}, {ObjectId}, {ReferenceFrame}, {TimeSystem}]";

    private static string Required(string value, string parameter) => string.IsNullOrWhiteSpace(value)
        ? throw new ArgumentException("A value is required.", parameter)
        : value;

    // The value trimmed, in any letter case: the rule of the keyword values of the metadata (#679, #749)
    private static OemInterpolation? ParseInterpolation(string value)
    {
        foreach (var interpolation in Enum.GetValues<OemInterpolation>())
        {
            if (interpolation.ToString().Equals(value.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return interpolation;
            }
        }

        return null;
    }
}
