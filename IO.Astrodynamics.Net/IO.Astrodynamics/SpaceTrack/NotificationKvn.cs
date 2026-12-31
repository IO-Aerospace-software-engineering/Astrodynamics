// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// The text of a maneuver notification: the keywords of the OPM (<see cref="OpmKvn"/>) and those of the service, in the order of
/// the handbook when written, in any order when read.
/// </summary>
internal static class NotificationKvn
{
    internal const string ClassificationKeyword = Prefix + "CLASSIFICATION";
    internal const string NoradKeyword = Prefix + "NORAD_CAT_ID";
    internal const string PurposeKeyword = Prefix + "MAN_PURPOSE";
    internal const string StatusKeyword = Prefix + "MAN_STATUS";
    internal const string TcaKeyword = Prefix + "TCA";

    private const string Prefix = OpmKvn.UserDefinedElement + "_";
    private const string Releasability = Prefix + "RELEASABILITY";
    private const string Public = "PUBLIC";
    private const string Private = "PRIVATE";
    private const string CreationDate = "CREATION_DATE";
    private const string Originator = "ORIGINATOR";
    private const string ObjectName = "OBJECT_NAME";
    private const string CenterName = "CENTER_NAME";
    private const string Earth = "EARTH";
    private const string TimeSystem = "TIME_SYSTEM";
    private const string Utc = "UTC";
    private const string Ignition = "MAN_EPOCH_IGNITION";
    private const string Duration = "MAN_DURATION";
    private const string DeltaMass = "MAN_DELTA_MASS";
    private const string Frame = "MAN_REF_FRAME";
    private const string ManeuverId = Prefix + "MAN_ID";
    private const string Ephemeris = Prefix + "EPHEM";
    private const string SecondsUnit = "s";
    private const string VelocityUnit = "km/s";
    private const string BelowMilliseconds = "0000";
    private const double KilometersToMeters = 1000.0;
    private static readonly string[] DeltaV = ["MAN_DV_1", "MAN_DV_2", "MAN_DV_3"];

    // The fields of the message, wherever the file has them; every other one belongs to the maneuver it follows
    private static readonly HashSet<string> MessageFields = [Releasability, ClassificationKeyword, NoradKeyword];

    // The place of each keyword of the OPM, its blocks in their order
    private static readonly Dictionary<string, (string Block, int Rank)> OpmFields =
        OpmKvn.Keywords.Select((keyword, rank) => (keyword, rank)).ToDictionary(k => k.keyword.Name, k => (k.keyword.Block, k.rank));

    private static readonly string ManeuverBlock = OpmFields[Ignition].Block;

    // The first keyword of the data of an OPM, after its header and its metadata
    private static readonly int FirstData = OpmFields["EPOCH"].Rank;
    private static readonly int FirstMetadata = OpmFields[ObjectName].Rank;

    /// <summary>Reads a notification.</summary>
    /// <exception cref="ManeuverNotificationException">The text is not one.</exception>
    internal static ManeuverNotification Read(string text)
    {
        try
        {
            return new Reader(text).Read();
        }
        catch (KvnException ex)
        {
            throw new ManeuverNotificationException($"Failed to read the maneuver notification. {ex.Message}", ex.Line, ex);
        }
    }

    // The fields of the message or of a maneuver, each once, with its line
    private sealed class Fields(int line)
    {
        private readonly List<(string Keyword, string Value, int Line)> _fields = [];
        private readonly HashSet<string> _keywords = [];

        internal int Line { get; } = line;

        internal List<string> Comments { get; } = [];

        internal void Add(string keyword, string value, KvnLines lines)
        {
            if (!_keywords.Add(keyword))
            {
                throw lines.Error($"{keyword} is given twice.");
            }

            _fields.Add((keyword, value, lines.Number));
        }

        internal (string Value, int Line)? Take(string keyword)
        {
            int index = _fields.FindIndex(f => f.Keyword == keyword);
            if (index < 0)
            {
                return null;
            }

            var (_, value, at) = _fields[index];
            _fields.RemoveAt(index);
            return value.Length > 0 ? (value, at) : throw new KvnException(at, $"{keyword} has no value.");
        }

        internal (string Value, int Line) Require(string keyword) =>
            Take(keyword) ?? throw new KvnException(Line, $"{keyword} is missing{(Line > 1 ? " from the maneuver that starts here" : "")}.");

        internal NotificationField[] Others() => _fields.Select(f => new NotificationField(f.Keyword, f.Value)).ToArray();
    }

    private sealed class Reader(string text)
    {
        private readonly KvnLines _lines = new(new StringReader(text));

        internal ManeuverNotification Read()
        {
            Fields? message = null;
            var maneuvers = new List<Fields>();
            var comments = new List<string>();
            while (_lines.Read())
            {
                if (_lines.TryReadComment(out var comment))
                {
                    comments.Add(comment);
                    continue;
                }

                var (keyword, value) = _lines.ReadAssignment();
                if (message == null)
                {
                    if (keyword != Opm.FormatId)
                    {
                        throw _lines.Error($"the first keyword is {keyword}, not {Opm.FormatId}.");
                    }

                    message = new Fields(1);
                }

                if (keyword == Ignition)
                {
                    maneuvers.Add(new Fields(_lines.Number));
                }

                CheckKeyword(keyword, maneuvers.Count > 0);
                var block = maneuvers.Count > 0 && !MessageFields.Contains(keyword) ? maneuvers[^1] : message;
                block.Comments.AddRange(comments);
                comments.Clear();
                block.Add(keyword, value, _lines);
            }

            if (message == null || maneuvers.Count == 0)
            {
                throw new KvnException(System.Math.Max(_lines.Number, 1), $"the text holds no {(message == null ? Opm.FormatId : Ignition)}.");
            }

            maneuvers[^1].Comments.AddRange(comments);
            return Message(message, maneuvers);
        }

        private void CheckKeyword(string keyword, bool inManeuver)
        {
            if (keyword.StartsWith(Prefix, StringComparison.Ordinal) && keyword.Length > Prefix.Length || keyword == Opm.FormatId)
            {
                return;
            }

            if (!OpmFields.TryGetValue(keyword, out var field))
            {
                throw _lines.Error($"{keyword} is not a keyword of a maneuver notification.");
            }

            if (field.Block == ManeuverBlock != inManeuver)
            {
                throw _lines.Error(inManeuver
                    ? $"{keyword} is not a field of a maneuver, and comes after {Ignition}."
                    : $"{keyword} is a field of a maneuver, and comes before {Ignition}.");
            }
        }

        private static ManeuverNotification Message(Fields message, List<Fields> maneuvers)
        {
            var version = message.Require(Opm.FormatId).Value;
            var creation = Date(message.Require(CreationDate), CreationDate);
            var originator = message.Require(Originator);
            var name = message.Require(ObjectName);
            var center = message.Require(CenterName);
            if (!string.Equals(center.Value, Earth, StringComparison.OrdinalIgnoreCase))
            {
                throw new KvnException(center.Line, $"{CenterName} is {Earth} in a maneuver notification, not '{center.Value}'.");
            }

            var time = message.Require(TimeSystem);
            if (!CcsdsDates.IsUtcTimeSystem(time.Value))
            {
                throw new KvnException(time.Line, $"{TimeSystem} is {Utc} in a maneuver notification, not '{time.Value}'.");
            }

            var classification = message.Take(ClassificationKeyword)?.Value;
            var isPublic = message.Take(Releasability) is { } shared ? IsPublic(shared) : (bool?)null;
            var norad = message.Take(NoradKeyword) is { } number ? Number(number) : (int?)null;
            var read = maneuvers.Select(Maneuver).ToArray();
            return Build(message.Line, () => new ManeuverNotification(originator.Value, name.Value, creation, read)
            {
                Version = version,
                Classification = classification,
                IsPublic = isPublic,
                NoradCatalogId = norad,
                Comments = message.Comments,
                OtherFields = message.Others()
            });
        }

        private static NotifiedManeuver Maneuver(Fields maneuver)
        {
            var ignition = Date(maneuver.Require(Ignition), Ignition);
            var duration = Real(maneuver.Require(Duration), Duration, SecondsUnit);
            var frame = maneuver.Require(Frame).Value;
            var dv = DeltaV.Select(keyword => Real(maneuver.Require(keyword), keyword, VelocityUnit) * KilometersToMeters).ToArray();
            var purpose = maneuver.Take(PurposeKeyword) is { } purposeCode ? Purpose(purposeCode) : (ManeuverPurpose?)null;
            var status = maneuver.Take(StatusKeyword) is { } statusCode ? Status(statusCode) : (ManeuverStatus?)null;
            var tca = maneuver.Take(TcaKeyword) is { } encounter ? Date(encounter, TcaKeyword) : (Time?)null;
            return Build(maneuver.Line, () => new NotifiedManeuver(ignition, Time.SecondsToSpan(duration), new Vector3(dv[0], dv[1], dv[2]), frame, purpose, status)
            {
                Id = maneuver.Take(ManeuverId)?.Value,
                EphemerisFileName = maneuver.Take(Ephemeris)?.Value,
                Tca = tca,
                Comments = maneuver.Comments,
                OtherFields = maneuver.Others()
            });
        }

        // A value that the type refuses (a negative duration, a text too long) is one of the text
        private static T Build<T>(int line, Func<T> build)
        {
            try
            {
                return build();
            }
            catch (Exception ex) when (ex is ArgumentException or OverflowException)
            {
                throw new KvnException(line, ex.Message);
            }
        }

        private static Time Date((string Value, int Line) field, string keyword) =>
            CcsdsEpochParser.TryParse(field.Value, true, out var date, out bool secondSixty)
                ? date.ToUtcTime()
                : throw new KvnException(field.Line, CcsdsEpochParser.RefusalMessage(field.Value, keyword, secondSixty, true));

        private static double Real((string Value, int Line) field, string keyword, string unit)
        {
            var (value, line) = field;
            if (value.EndsWith(']'))
            {
                int open = value.LastIndexOf('[');
                if (open < 0 || !string.Equals(value[(open + 1)..^1].Trim(), unit, StringComparison.OrdinalIgnoreCase))
                {
                    throw new KvnException(line, $"the unit of {keyword} is [{unit}]: '{value}'.");
                }

                value = value[..open].TrimEnd();
            }

            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number * KilometersToMeters)
                ? number
                : throw new KvnException(line, $"the value of {keyword} is not a finite number: '{field.Value}'.");
        }

        private static int Number((string Value, int Line) field) =>
            int.TryParse(field.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number is >= 1 and <= 999_999_999
                ? number
                : throw new KvnException(field.Line, $"{NoradKeyword} is a number of 5 or 9 digits, not '{field.Value}'.");

        private static bool IsPublic((string Value, int Line) field) =>
            string.Equals(field.Value, Public, StringComparison.OrdinalIgnoreCase) ||
            (string.Equals(field.Value, Private, StringComparison.OrdinalIgnoreCase)
                ? false
                : throw new KvnException(field.Line, $"{Releasability} is {Public} or {Private}, not '{field.Value}'."));

        private static ManeuverPurpose Purpose((string Value, int Line) field) => SpaceTrackCodes.TryParsePurpose(field.Value, out var purpose)
            ? purpose
            : throw new KvnException(field.Line, $"{PurposeKeyword} is one of {string.Join(", ", SpaceTrackCodes.PurposeCodes)}, not '{field.Value}'.");

        private static ManeuverStatus Status((string Value, int Line) field) => SpaceTrackCodes.TryParseStatus(field.Value, out var status)
            ? status
            : throw new KvnException(field.Line, $"{StatusKeyword} is one of {string.Join(", ", SpaceTrackCodes.StatusCodes)}, not '{field.Value}'.");
    }

    /// <summary>The text of a notification.</summary>
    /// <exception cref="InvalidOperationException">A comment holds a character that is not a printable ASCII one.</exception>
    internal static string Write(ManeuverNotification notification)
    {
        var writer = new KvnWriter(0);
        void Field(string keyword, string? value)
        {
            if (value != null)
            {
                writer.Line($"{keyword} = {value}");
            }
        }

        void Others(IEnumerable<NotificationField> fields)
        {
            foreach (var field in fields)
            {
                Field(field.Keyword, field.Value);
            }
        }

        // The fields without a property, at the place of their keyword in an OPM, those of the service without a place last
        var others = notification.OtherFields.Select(field => (Field: field, Rank: OpmFields.TryGetValue(field.Keyword, out var known) ? known.Rank : int.MaxValue))
            .OrderBy(o => o.Rank).ToArray();
        IEnumerable<NotificationField> Between(int first, int end) => others.Where(o => o.Rank >= first && o.Rank < end).Select(o => o.Field);

        Field(Opm.FormatId, notification.Version);
        foreach (var comment in notification.Comments)
        {
            writer.Comment(comment);
        }

        Field(CreationDate, Format(notification.CreationDate));
        Field(Originator, notification.Originator);
        Others(Between(0, FirstMetadata));
        Field(Releasability, notification.IsPublic is { } isPublic ? isPublic ? Public : Private : null);
        Field(ClassificationKeyword, notification.Classification);
        writer.Blank();
        Field(ObjectName, notification.ObjectName);
        Others(Between(OpmFields[ObjectName].Rank, OpmFields[CenterName].Rank));
        Field(NoradKeyword, notification.NoradCatalogId is { } id ? SpaceTrackFileNames.FormatNumber(id, nameof(notification)) : null);
        Field(CenterName, Earth);
        Others(Between(OpmFields[CenterName].Rank, FirstData));
        Field(TimeSystem, Utc);
        var data = Between(FirstData, int.MaxValue).Concat(others.Where(o => o.Rank == int.MaxValue).Select(o => o.Field)).ToArray();
        if (data.Length > 0)
        {
            writer.Blank();
            Others(data);
        }

        foreach (var maneuver in notification.Maneuvers)
        {
            writer.Blank();
            foreach (var comment in maneuver.Comments)
            {
                writer.Comment(comment);
            }

            Field(Ignition, Format(maneuver.Ignition));
            Field(Duration, string.Create(CultureInfo.InvariantCulture, $"{maneuver.Duration.TotalSeconds:F3} [{SecondsUnit}]"));
            Others(maneuver.OtherFields.Where(field => field.Keyword == DeltaMass));
            Field(Frame, maneuver.ReferenceFrame);
            Field(DeltaV[0], Velocity(maneuver.DeltaV.X));
            Field(DeltaV[1], Velocity(maneuver.DeltaV.Y));
            Field(DeltaV[2], Velocity(maneuver.DeltaV.Z));
            Field(ManeuverId, maneuver.Id);
            Field(Ephemeris, maneuver.EphemerisFileName);
            Field(PurposeKeyword, maneuver.Purpose?.ToCode());
            Field(TcaKeyword, maneuver.Tca is { } tca ? Format(tca) : null);
            Field(StatusKeyword, maneuver.Status?.ToCode());
            Others(maneuver.OtherFields.Where(field => field.Keyword != DeltaMass));
        }

        return writer.ToString();
    }

    // The dates are whole milliseconds
    private static string Format(in Time date) => CcsdsDate.FromInstant(date).Format(CcsdsDates.ToUtc)[..^BelowMilliseconds.Length];

    private static string Velocity(double metersPerSecond) => $"{CcsdsValues.FormatFixed(metersPerSecond / KilometersToMeters, 9)} [{VelocityUnit}]";
}
