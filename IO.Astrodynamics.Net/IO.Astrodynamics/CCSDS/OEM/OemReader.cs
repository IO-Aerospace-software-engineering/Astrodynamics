// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using IO.Astrodynamics.Math;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// Reads the OEMs of a document in the NDM/XML form, alone or in an <c>ndm</c>; a document in the text form comes here through its
/// XML form (<see cref="OemKvn"/>). What the model refuses throws <see cref="OemParseException"/> with the keyword and its value.
/// </summary>
internal sealed class OemReader
{
    /// <summary>The one OEM of a document (<paramref name="all"/> false) or every OEM of it.</summary>
    /// <exception cref="OemParseException">The document holds no OEM, several where one is asked, or one that cannot be read.</exception>
    internal IReadOnlyList<Oem> Read(XDocument document, bool all)
    {
        var root = document.Root ?? throw new OemParseException("XML document has no root element.");
        IReadOnlyList<XElement> messages = all
            ? CcsdsMessageLocator.FindAll(root, "oem")
            : CcsdsMessageLocator.FindSingle(root, "oem", message => new OemParseException(message)) is { } message ? [message] : [];
        return messages.Count > 0
            ? messages.Select(ReadMessage).ToArray()
            : throw new OemParseException("Could not find OEM element in document.");
    }

    private static Oem ReadMessage(XElement message)
    {
        var header = ReadHeader(Block(message, "header"));
        var segments = Elements(Block(message, "body"), "segment").Select(ReadSegment).ToArray();
        return Construct(() => new Oem(header, segments), "body");
    }

    private static CcsdsHeader ReadHeader(XElement header)
    {
        var creationDate = Date(Required(header, "CREATION_DATE"), "CREATION_DATE", true);
        var originator = Required(header, "ORIGINATOR");
        return Construct(() => new CcsdsHeader(creationDate.Reading, originator, Comments(header))
        {
            CreationDateLeapSecond = creationDate.LeapSecond,
            Classification = Optional(header, "CLASSIFICATION"),
            MessageId = Optional(header, "MESSAGE_ID")
        }, "header", new CcsdsKeyword("originator", "ORIGINATOR", originator));
    }

    private static OemSegment ReadSegment(XElement segment)
    {
        var metadata = ReadMetadata(Block(segment, "metadata"));
        bool utc = CcsdsDates.IsUtcTimeSystem(metadata.TimeSystem);
        var data = Block(segment, "data");
        var states = Elements(data, "stateVector").Select(element => ReadState(element, utc)).ToArray();
        var covariances = Elements(data, "covarianceMatrix").Select(element => ReadCovariance(element, utc)).ToArray();
        return Construct(() => new OemSegment(metadata, states, covariances, Comments(data)), "data");
    }

    private static OemMetadata ReadMetadata(XElement metadata)
    {
        var objectName = Required(metadata, "OBJECT_NAME");
        var objectId = Required(metadata, "OBJECT_ID");
        var centerName = Required(metadata, "CENTER_NAME");
        var referenceFrame = Required(metadata, "REF_FRAME");
        var timeSystem = Required(metadata, "TIME_SYSTEM");
        bool utc = CcsdsDates.IsUtcTimeSystem(timeSystem);
        CcsdsDate? OptionalDate(string keyword) => Optional(metadata, keyword) is { } text ? Date(text, keyword, utc) : null;
        var degree = Optional(metadata, "INTERPOLATION_DEGREE");
        int degreeValue = 0;
        if (degree != null && !int.TryParse(degree, NumberStyles.Integer, CultureInfo.InvariantCulture, out degreeValue))
        {
            throw new OemParseException($"INTERPOLATION_DEGREE '{degree}' is not an integer of 1 or more.");
        }

        return Construct(() => new OemMetadata(objectName, objectId, centerName, referenceFrame, timeSystem,
                Date(Required(metadata, "START_TIME"), "START_TIME", utc), Date(Required(metadata, "STOP_TIME"), "STOP_TIME", utc),
                OptionalDate("USEABLE_START_TIME"), OptionalDate("USEABLE_STOP_TIME"), Optional(metadata, "INTERPOLATION"),
                degree == null ? null : degreeValue, OptionalDate("REF_FRAME_EPOCH"), Comments(metadata)), "metadata",
            new CcsdsKeyword("objectName", "OBJECT_NAME", objectName),
            new CcsdsKeyword("objectId", "OBJECT_ID", objectId),
            new CcsdsKeyword("centerName", "CENTER_NAME", centerName),
            new CcsdsKeyword("referenceFrame", "REF_FRAME", referenceFrame),
            new CcsdsKeyword("timeSystem", "TIME_SYSTEM", timeSystem),
            new CcsdsKeyword("interpolationDegree", "INTERPOLATION_DEGREE", degree!));
    }

    private static readonly (string Parameter, string Keyword)[] StateKeywords =
        [("x", "X"), ("y", "Y"), ("z", "Z"), ("xDot", "X_DOT"), ("yDot", "Y_DOT"), ("zDot", "Z_DOT")];

    private static OemStateVector ReadState(XElement state, bool utc)
    {
        var epoch = Date(Required(state, "EPOCH"), "EPOCH", utc);
        var texts = Array.ConvertAll(StateKeywords, keyword => Required(state, keyword.Keyword));
        var values = new double[texts.Length];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = Real(texts[i], StateKeywords[i].Keyword);
        }

        // The three components of the acceleration, or none
        var (x, y, z) = (Optional(state, "X_DDOT"), Optional(state, "Y_DDOT"), Optional(state, "Z_DDOT"));
        Vector3? acceleration = (x, y, z) switch
        {
            (null, null, null) => null,
            ({ } ax, { } ay, { } az) => new Vector3(Real(ax, "X_DDOT"), Real(ay, "Y_DDOT"), Real(az, "Z_DDOT")),
            _ => throw new OemParseException($"The state of {epoch.Reading:O} gives X_DDOT, Y_DDOT and Z_DDOT in part: the three or none.")
        };

        return Construct(() => new OemStateVector(epoch, values[0], values[1], values[2], values[3], values[4], values[5], acceleration), "stateVector",
            [.. StateKeywords.Select((keyword, i) => new CcsdsKeyword(keyword.Parameter, keyword.Keyword, texts[i])),
                new CcsdsKeyword("acceleration", "X_DDOT, Y_DDOT, Z_DDOT", $"{x} {y} {z}")]);
    }

    private static OemCovariance ReadCovariance(XElement covariance, bool utc)
    {
        var epoch = Date(Required(covariance, "EPOCH"), "EPOCH", utc);
        var keywords = CovarianceMatrix.TermKeywords;
        var texts = Array.ConvertAll(keywords, keyword => Required(covariance, keyword.Keyword));
        var terms = new double[texts.Length];
        for (int i = 0; i < terms.Length; i++)
        {
            terms[i] = Real(texts[i], keywords[i].Keyword);
        }

        return Construct(() => new OemCovariance(epoch, CovarianceMatrix.FromTerms(terms, Optional(covariance, "COV_REF_FRAME"), Comments(covariance))),
            "covarianceMatrix", keywords.Select((keyword, i) => new CcsdsKeyword(keyword.Parameter, keyword.Keyword, texts[i])).ToArray());
    }

    private static T Construct<T>(Func<T> construct, string block, params CcsdsKeyword[] keywords) =>
        CcsdsValues.Construct(construct, block, (message, inner) => new OemParseException(message, inner), keywords);

    // The one block of a name
    private static XElement Block(XElement parent, string name) =>
        CcsdsElements.AtMostOne(parent, name, "OEM", message => new OemParseException(message)) ?? throw Missing(parent, name);

    private static IEnumerable<XElement> Elements(XElement parent, string name) =>
        parent.Elements().Where(element => element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static string? Optional(XElement parent, string name) => Elements(parent, name).FirstOrDefault()?.Value;

    private static string Required(XElement parent, string name) => Optional(parent, name) ?? throw Missing(parent, name);

    private static OemParseException Missing(XElement parent, string name) =>
        new($"Required element '{name}' not found in '{parent.Name.LocalName}'.");

    private static IReadOnlyList<string> Comments(XElement parent) => Elements(parent, "COMMENT").Select(element => element.Value).ToList();

    private static CcsdsDate Date(string value, string keyword, bool utc) =>
        CcsdsEpochParser.TryParse(value, utc, out var date, out bool secondSixty)
            ? date
            : throw new OemParseException(CcsdsEpochParser.RefusalMessage(value, keyword, secondSixty, utc));

    private static double Real(string value, string keyword)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double result))
        {
            throw new OemParseException($"Failed to parse numeric value '{value}' for field '{keyword}'.");
        }

        return double.IsFinite(result)
            ? result
            : throw new OemParseException($"Failed to parse numeric value '{value}' for field '{keyword}': not a finite number.");
    }
}
