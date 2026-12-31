// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// Writes an OEM in the NDM/XML form, its elements in no namespace as the OPM and the OMM; the text form is written from the
/// elements of this one (<see cref="OemKvn"/>).
/// </summary>
internal sealed class OemWriter
{
    private const string SchemaLocation = "https://sanaregistry.org/r/ndmxml_unqualified/ndmxml-4.0.0-master-4.0.xsd";
    private const string PositionUnit = "km";
    private const string VelocityUnit = "km/s";
    private const string AccelerationUnit = "km/s**2";
    private const string DotSuffix = "_DOT";

    // The fixed decimals: a micrometre, a nanometre per second, a picometre per second squared
    private const int PositionDecimals = 9;
    private const int VelocityDecimals = 12;
    private const int AccelerationDecimals = 15;
    private const string CovarianceFormat = "0.0000000e+00";

    // The decimals of a date after its milliseconds, zeros for a whole one
    private const string BelowMilliseconds = "0000";
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    /// <summary>Whether the XML is indented.</summary>
    internal bool IndentOutput { get; init; } = true;

    /// <summary>How the numbers are written.</summary>
    internal CcsdsNumberFormat NumberFormat { get; init; }

    /// <summary>Writes a message to a file, in UTF-8.</summary>
    /// <exception cref="ArgumentException">A date is a local time under a time system other than UTC; nothing is written.</exception>
    internal void WriteToFile(Oem oem, string path, bool wrapInNdm)
    {
        var document = CreateDocument(oem, wrapInNdm);
        using var stream = File.Create(path);
        Write(document, stream);
    }

    /// <summary>Writes a message to a stream, which stays open.</summary>
    /// <exception cref="ArgumentException">A date is a local time under a time system other than UTC; nothing is written.</exception>
    internal void WriteToStream(Oem oem, Stream stream, bool wrapInNdm) => Write(CreateDocument(oem, wrapInNdm), stream);

    /// <summary>The text of a message.</summary>
    /// <exception cref="ArgumentException">A date is a local time under a time system other than UTC.</exception>
    internal string WriteToString(Oem oem, bool wrapInNdm)
    {
        using var stream = new MemoryStream();
        Write(CreateDocument(oem, wrapInNdm), stream);
        return Utf8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    private static readonly UTF8Encoding Utf8 = new(false);

    private void Write(XDocument document, Stream stream)
    {
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Indent = IndentOutput, Encoding = Utf8 });
        document.Save(writer);
    }

    private XDocument CreateDocument(Oem oem, bool wrapInNdm)
    {
        var message = CreateMessage(oem, NumberFormat);
        var root = wrapInNdm ? new XElement("ndm") : message;
        root.Add(new XAttribute(XNamespace.Xmlns + "xsi", Xsi), new XAttribute(Xsi + "noNamespaceSchemaLocation", SchemaLocation));
        if (wrapInNdm)
        {
            root.Add(message);
        }

        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    /// <summary>The <c>oem</c> element of a message.</summary>
    /// <param name="oem">The message.</param>
    /// <param name="format">How its numbers are written.</param>
    /// <exception cref="ArgumentException">A date is a local time under a time system other than UTC.</exception>
    internal static XElement CreateMessage(Oem oem, CcsdsNumberFormat format) => new("oem", new XAttribute("id", Oem.FormatId), new XAttribute("version", Oem.Version),
        CreateHeader(oem.Header, format), new XElement("body", oem.Segments.Select(segment => CreateSegment(segment, format))));

    private static XElement CreateHeader(CcsdsHeader header, CcsdsNumberFormat format) => new("header", Comments(header.Comments),
        Optional("CLASSIFICATION", header.Classification),
        new XElement("CREATION_DATE", CreationDate(header, format)),
        new XElement("ORIGINATOR", header.Originator),
        Optional("MESSAGE_ID", header.MessageId));

    private static XElement CreateSegment(OemSegment segment, CcsdsNumberFormat format)
    {
        var metadata = segment.Metadata;
        XElement? Date(string keyword, CcsdsDate? date) => date is { } d ? new XElement(keyword, Format(d, metadata, keyword, format)) : null;
        return new XElement(nameof(segment),
            new XElement(nameof(metadata), Comments(metadata.Comments),
                new XElement("OBJECT_NAME", metadata.ObjectName),
                new XElement("OBJECT_ID", metadata.ObjectId),
                new XElement("CENTER_NAME", metadata.CenterName),
                new XElement("REF_FRAME", metadata.ReferenceFrame),
                Date("REF_FRAME_EPOCH", metadata.ReferenceFrameEpochDate),
                new XElement("TIME_SYSTEM", metadata.TimeSystem),
                Date("START_TIME", metadata.StartDate),
                Date("USEABLE_START_TIME", metadata.UseableStartDate),
                Date("USEABLE_STOP_TIME", metadata.UseableStopDate),
                Date("STOP_TIME", metadata.StopDate),
                Optional("INTERPOLATION", metadata.Interpolation),
                metadata.InterpolationDegree is { } degree ? new XElement("INTERPOLATION_DEGREE", degree) : null),
            new XElement("data", Comments(segment.Comments),
                segment.States.Select(state => CreateState(state, metadata, format)),
                segment.Covariances.Select(covariance => CreateCovariance(covariance, metadata, format))));
    }

    private static XElement CreateState(OemStateVector state, OemMetadata metadata, CcsdsNumberFormat format) => new("stateVector",
        new XElement("EPOCH", Format(state.EpochDate, metadata, "EPOCH", format)),
        Real("X", state.X, PositionUnit, format), Real("Y", state.Y, PositionUnit, format), Real("Z", state.Z, PositionUnit, format),
        Real("X_DOT", state.XDot, VelocityUnit, format), Real("Y_DOT", state.YDot, VelocityUnit, format), Real("Z_DOT", state.ZDot, VelocityUnit, format),
        state.Acceleration is { } a
            ? new[] { Real("X_DDOT", a.X, AccelerationUnit, format), Real("Y_DDOT", a.Y, AccelerationUnit, format), Real("Z_DDOT", a.Z, AccelerationUnit, format) }
            : null);

    private static XElement CreateCovariance(OemCovariance covariance, OemMetadata metadata, CcsdsNumberFormat format) => new("covarianceMatrix",
        Comments(covariance.Matrix.Comments),
        new XElement("EPOCH", Format(covariance.EpochDate, metadata, "EPOCH", format)),
        Optional("COV_REF_FRAME", covariance.Matrix.ReferenceFrame),
        CovarianceMatrix.TermKeywords.Zip(covariance.Matrix.ToLowerTriangularArray(), (term, value) => Real(term.Keyword, value, UnitOf(term.Keyword), format)));

    // CX_X in km**2, CX_DOT_X in km**2/s, CX_DOT_X_DOT in km**2/s**2: a second for each rate
    private static string UnitOf(string term) => term.Split(DotSuffix).Length switch
    {
        1 => "km**2",
        2 => "km**2/s",
        _ => "km**2/s**2"
    };

    private static XElement Real(string keyword, double value, string unit, CcsdsNumberFormat format) => new(keyword, new XAttribute("units", unit),
        format == CcsdsNumberFormat.Exact ? CcsdsValues.Format(value) : unit switch
        {
            PositionUnit => CcsdsValues.FormatFixed(value, PositionDecimals),
            VelocityUnit => CcsdsValues.FormatFixed(value, VelocityDecimals),
            AccelerationUnit => CcsdsValues.FormatFixed(value, AccelerationDecimals),
            _ => value.ToString(CovarianceFormat, CultureInfo.InvariantCulture)
        });

    private static XElement? Optional(string keyword, string? value) => string.IsNullOrEmpty(value) ? null : new XElement(keyword, value);

    private static IEnumerable<XElement> Comments(IReadOnlyList<string> comments) => comments.Select(comment => new XElement("COMMENT", comment));

    private static string Format(CcsdsDate date, OemMetadata metadata, string keyword, CcsdsNumberFormat format) =>
        Shorten(date.Format(reading => CcsdsDates.InTimeSystem(reading, metadata.TimeSystemEnum, metadata.TimeSystem, keyword, "oem")), format);

    // The date of a state is never moved: only the zeros after its milliseconds are left out
    private static string Shorten(string date, CcsdsNumberFormat format) =>
        format == CcsdsNumberFormat.FixedDecimals && date.EndsWith(BelowMilliseconds, StringComparison.Ordinal) ? date[..^BelowMilliseconds.Length] : date;

    private static string CreationDate(CcsdsHeader header, CcsdsNumberFormat format)
    {
        var date = header.CreationDateDate.Format(CcsdsDates.ToUtc);
        return format == CcsdsNumberFormat.FixedDecimals ? date[..^BelowMilliseconds.Length] : date;
    }
}
