// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// An Orbit Ephemeris Message (OEM, CCSDS 502.0-B-3, section 5): the trajectory of one object, its states at dates close enough to
/// interpolate between them, in one or several blocks, two of them separated by a maneuver.
/// </summary>
/// <remarks>
/// <see cref="Body.Spacecraft.Spacecraft.ToOem"/> writes the one of a propagated spacecraft. Read in the NDM/XML form (version 3.0)
/// and in the text form (KVN, versions 1.0 to 3.0), written in version 3.0.
/// </remarks>
public sealed class Oem
{
    private static readonly OemReader DefaultReader = new();
    private static readonly OemValidator DefaultValidator = new();

    /// <summary>The version of the messages written.</summary>
    public const string Version = "3.0";

    /// <summary>The version keyword of the message.</summary>
    public const string FormatId = "CCSDS_OEM_VERS";

    /// <summary>Initializes a message.</summary>
    /// <param name="header">Its header.</param>
    /// <param name="segments">Its blocks, one at least, in the order of the message.</param>
    /// <exception cref="ArgumentNullException">A parameter is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="segments"/> is empty.</exception>
    public Oem(CcsdsHeader header, IReadOnlyList<OemSegment> segments)
    {
        Header = header ?? throw new ArgumentNullException(nameof(header));
        ArgumentNullException.ThrowIfNull(segments);
        Segments = Array.AsReadOnly(segments.ToArray());
        if (Segments.Count == 0)
        {
            throw new ArgumentException("An OEM holds one block at least.", nameof(segments));
        }
    }

    /// <summary>The header of the message.</summary>
    public CcsdsHeader Header { get; }

    /// <summary>The blocks of the message.</summary>
    public IReadOnlyList<OemSegment> Segments { get; }

    /// <summary>The name of the object, that of the first block: a message holds one object.</summary>
    public string ObjectName => Segments[0].Metadata.ObjectName;

    /// <summary>The international designator of the object, that of the first block, or <c>UNKNOWN</c>.</summary>
    public string ObjectId => Segments[0].Metadata.ObjectId;

    /// <summary>The state at an epoch, interpolated inside the block that holds it.</summary>
    /// <param name="epoch">The epoch, in any time scale.</param>
    /// <param name="observer">The centre, or null for the one <c>CENTER_NAME</c> names. It is built at each read: a caller of many
    /// reads gives it.</param>
    /// <returns>The state in SI units, as <see cref="OemSegment.GetStateVector"/> of the last block whose useable span holds the
    /// epoch: at the date of a maneuver, which ends a block and starts the next one, the state after it.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="epoch"/> is in the useable span of no block.</exception>
    /// <exception cref="ArgumentException"><paramref name="observer"/> is null and the library does not know <c>CENTER_NAME</c>, or
    /// it is another body.</exception>
    /// <exception cref="InvalidOperationException">The time system, the interpolation or its degree is not one of the library, or the
    /// states of the block are not in order.</exception>
    public StateVector GetStateVector(Time epoch, ILocalizable? observer = null)
    {
        for (int i = Segments.Count - 1; i >= 0; i--)
        {
            if (Segments[i].Covers(epoch))
            {
                return Segments[i].GetStateVector(epoch, observer);
            }
        }

        throw new ArgumentOutOfRangeException(nameof(epoch), epoch, "The epoch is in the useable span of no block of the OEM: " +
            string.Join(", ", Segments.Take(MaximumSpansNamed).Select(s => s.GetUseableWindow()).Select(w => $"[{w.StartDate}, {w.EndDate}]")) +
            (Segments.Count > MaximumSpansNamed ? ", ..." : "") + ".");
    }

    // The spans an exception names, the message being of any number of blocks
    private const int MaximumSpansNamed = 8;

    /// <inheritdoc />
    public override string ToString() => $"OEM[{ObjectName}, {ObjectId}, {Segments.Count} blocks]";

    #region Read and write

    // The one verb set of the CCSDS messages over the internal reader and validator
    private static readonly CcsdsMessageIO<Oem, OemValidationResult> Format = new("OEM",
        DefaultValidator.ValidateSchema, DefaultValidator.ValidateSchemaFromXml, DefaultReader.Read, ContentValidator,
        result => result.IsValid, (message, result) => new OemValidationException(message, result),
        (message, inner) => new OemParseException(message, inner), OemKvn.ToXml, hasFixedDecimals: true);

    // The content check of an OEM, which has none of the validator switches of the read options
    private static Func<Oem, OemValidationResult> ContentValidator(CcsdsReadOptions options)
    {
        if (options.ValidatePhysicalConstraints == false || options.ValidateTleRequirements == false || options.WarnOnMissingOptionalFields == false)
            throw new ArgumentException("An OEM's content check has no physical-constraint, TLE or optional-field switch: none can be turned off for it.", nameof(options));

        return DefaultValidator.Validate;
    }

    /// <summary>
    /// Reads the one OEM of a file: in XML, a standalone <c>oem</c> or an <c>ndm</c> that holds one, or in the text form (KVN),
    /// told by what the file holds. The lines of its refusals are those of the file.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="options">The checks, every one by default (<see cref="CcsdsReadOptions.Default"/>): the NDM/XML 4.0.0
    /// schema in the form of the document, then the content.</param>
    /// <returns>The OEM.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="OemValidationException">The schema or the content check fails.</exception>
    /// <exception cref="OemParseException">The document cannot be read: no OEM, several (<see cref="LoadAll"/> reads them), or a
    /// keyword whose value the data model refuses, naming the keyword and its value.</exception>
    public static Oem Load(string path, CcsdsReadOptions? options = null) => Format.Load(path, options, false)[0];

    /// <summary>
    /// Reads every OEM of a file, in document order, as <see cref="Load"/> reads one: the schema checked once for the
    /// document, the content of each message.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="options">The checks, every one by default.</param>
    /// <returns>The messages; a document that holds none throws.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="OemValidationException">The schema or the content check of a message fails.</exception>
    /// <exception cref="OemParseException">The document holds no OEM or one that cannot be read.</exception>
    public static IReadOnlyList<Oem> LoadAll(string path, CcsdsReadOptions? options = null) => Format.Load(path, options, true);

    /// <summary>
    /// Reads the one OEM of a text, in XML or in the text form (KVN), as <see cref="Load"/> reads a file.
    /// </summary>
    /// <param name="xml">The text, XML or KVN.</param>
    /// <param name="options">The checks, every one by default.</param>
    /// <returns>The OEM.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="xml"/> is null.</exception>
    /// <exception cref="OemValidationException">The schema or the content check fails.</exception>
    /// <exception cref="OemParseException">The text is blank or cannot be read, or holds no OEM or several
    /// (<see cref="ParseAll(string, CcsdsReadOptions)"/> reads them).</exception>
    public static Oem Parse(string xml, CcsdsReadOptions? options = null) => Format.Parse(xml, options, false)[0];

    /// <summary>
    /// Reads the one OEM of a reader, read to its end, as <see cref="Parse(string, CcsdsReadOptions)"/>.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <param name="options">The checks, every one by default.</param>
    /// <returns>The OEM.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    /// <exception cref="OemValidationException">The schema or the content check fails.</exception>
    /// <exception cref="OemParseException">The text cannot be read, or holds no OEM or several.</exception>
    public static Oem Parse(TextReader reader, CcsdsReadOptions? options = null) => Format.Parse(reader, options, false)[0];

    /// <summary>
    /// Reads every OEM of a text, in XML or in the text form (KVN), as <see cref="LoadAll"/> reads a file.
    /// </summary>
    /// <param name="xml">The text, XML or KVN.</param>
    /// <param name="options">The checks, every one by default.</param>
    /// <returns>The messages, in document order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="xml"/> is null.</exception>
    /// <exception cref="OemValidationException">The schema or the content check of a message fails.</exception>
    /// <exception cref="OemParseException">The text is blank or cannot be read, or holds no OEM.</exception>
    public static IReadOnlyList<Oem> ParseAll(string xml, CcsdsReadOptions? options = null) => Format.Parse(xml, options, true);

    /// <summary>
    /// Reads every OEM of a reader, read to its end, as <see cref="ParseAll(string, CcsdsReadOptions)"/>.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <param name="options">The checks, every one by default.</param>
    /// <returns>The messages, in document order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    /// <exception cref="OemValidationException">The schema or the content check of a message fails.</exception>
    /// <exception cref="OemParseException">The text cannot be read, or holds no OEM.</exception>
    public static IReadOnlyList<Oem> ParseAll(TextReader reader, CcsdsReadOptions? options = null) => Format.Parse(reader, options, true);

    /// <summary>
    /// <see cref="Load"/> without an exception for a file that does not exist or that the checks or the reader refuse.
    /// </summary>
    /// <param name="path">The path of the file, or null.</param>
    /// <param name="result">The OEM, or null.</param>
    /// <param name="options">The checks, every one by default.</param>
    /// <returns>Whether the file exists and holds one OEM that passes the checks; an error reading an existing file
    /// throws, as <see cref="Load"/> does. Use <see cref="Load"/> for the reason of a refusal.</returns>
    public static bool TryLoad(string? path, [NotNullWhen(true)] out Oem? result, CcsdsReadOptions? options = null) => Format.TryLoad(path, options, out result);

    /// <summary>
    /// <see cref="Parse(string, CcsdsReadOptions)"/> without an exception for a text that the checks or the reader refuse.
    /// </summary>
    /// <param name="xml">The text, XML or KVN, or null.</param>
    /// <param name="result">The OEM, or null.</param>
    /// <param name="options">The checks, every one by default.</param>
    /// <returns>Whether the text holds one OEM that passes the checks.</returns>
    public static bool TryParse(string? xml, [NotNullWhen(true)] out Oem? result, CcsdsReadOptions? options = null) => Format.TryParse(xml, options, out result);

    /// <summary>
    /// Writes the OEM to a file, replacing it: in XML, in UTF-8, or in the text form (KVN), in ASCII, as
    /// <see cref="CcsdsWriteOptions.Format"/> says.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="options">The output, by default validated, wrapped in an <c>ndm</c> and indented
    /// (<see cref="CcsdsWriteOptions.Default"/>).</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or blank, or a date of the message is a local time
    /// under a <c>TIME_SYSTEM</c> other than UTC; nothing is written.</exception>
    /// <exception cref="OemValidationException">The content check fails; nothing is written.</exception>
    /// <exception cref="InvalidOperationException">The text form is asked and cannot hold a value of the message
    /// (<see cref="ToKvn"/>); nothing is written.</exception>
    public void Save(string path, CcsdsWriteOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("The path is empty or blank.", nameof(path));
        options ??= CcsdsWriteOptions.Default;
        Format.CheckBeforeWrite(this, options);
        if (Format.WritesKvn(options))
        {
            // The text first: a value it cannot hold leaves the file as it was
            File.WriteAllText(path, OemKvn.Write(OemWriter.CreateMessage(this, options.NumberFormat), options.NumberFormat), Encoding.ASCII);
            return;
        }

        new OemWriter { IndentOutput = options.Indent, NumberFormat = options.NumberFormat }.WriteToFile(this, path, options.WrapInNdmContainer);
    }

    /// <summary>
    /// Writes the OEM to a stream, as <see cref="Save(string, CcsdsWriteOptions)"/>; the stream stays open.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="options">The output, by default validated, wrapped in an <c>ndm</c> and indented.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="ArgumentException">A date of the message is a local time under a <c>TIME_SYSTEM</c> other than UTC;
    /// nothing is written.</exception>
    /// <exception cref="OemValidationException">The content check fails; nothing is written.</exception>
    /// <exception cref="InvalidOperationException">The text form is asked and cannot hold a value of the message
    /// (<see cref="ToKvn"/>); nothing is written.</exception>
    public void Save(Stream stream, CcsdsWriteOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= CcsdsWriteOptions.Default;
        Format.CheckBeforeWrite(this, options);
        if (Format.WritesKvn(options))
        {
            stream.Write(Encoding.ASCII.GetBytes(OemKvn.Write(OemWriter.CreateMessage(this, options.NumberFormat), options.NumberFormat)));
            return;
        }

        new OemWriter { IndentOutput = options.Indent, NumberFormat = options.NumberFormat }.WriteToStream(this, stream, options.WrapInNdmContainer);
    }

    /// <summary>
    /// The OEM as an XML text, as <see cref="Save(string, CcsdsWriteOptions)"/> writes it.
    /// </summary>
    /// <param name="options">The output, by default validated, wrapped in an <c>ndm</c> and indented.</param>
    /// <returns>The XML text.</returns>
    /// <exception cref="OemValidationException">The content check fails.</exception>
    /// <exception cref="ArgumentException">A date of the message is a <see cref="DateTime"/> of kind <see cref="DateTimeKind.Local"/>
    /// under a <c>TIME_SYSTEM</c> other than UTC, which cannot state a local time.</exception>
    public string ToXml(CcsdsWriteOptions? options = null)
    {
        options ??= CcsdsWriteOptions.Default;
        Format.CheckBeforeWrite(this, options);
        return new OemWriter { IndentOutput = options.Indent, NumberFormat = options.NumberFormat }.WriteToString(this, options.WrapInNdmContainer);
    }

    /// <summary>
    /// The OEM in the text form (KVN) of CCSDS 502.0-B-3, as <see cref="Save(string, CcsdsWriteOptions)"/> writes it with
    /// <see cref="CcsdsFormat.Kvn"/>: the keywords in the order of the standard, a line per state, real values of at most
    /// 16 digits, lines of at most 254 printable ASCII characters.
    /// </summary>
    /// <param name="options">Whether the content is validated first, true by default, and
    /// how the numbers are written (<see cref="CcsdsWriteOptions.NumberFormat"/>); the other options are of the XML form.</param>
    /// <returns>The text, its lines ended by a line feed.</returns>
    /// <remarks>A value that needs 17 digits is rounded to 16, half a unit of the 16th: the XML form keeps every
    /// bit. A comment longer than a line is written on several ones.</remarks>
    /// <exception cref="OemValidationException">The content check fails.</exception>
    /// <exception cref="InvalidOperationException">The text form cannot hold a value of the message, which the exception names:
    /// a character that is not a printable ASCII one, a text longer than a line, an empty mandatory text.</exception>
    /// <exception cref="ArgumentException">A date of the message is a <see cref="DateTime"/> of kind <see cref="DateTimeKind.Local"/>
    /// under a <c>TIME_SYSTEM</c> other than UTC, which cannot state a local time.</exception>
    public string ToKvn(CcsdsWriteOptions? options = null)
    {
        options ??= CcsdsWriteOptions.Default;
        Format.CheckBeforeWrite(this, options);
        return OemKvn.Write(OemWriter.CreateMessage(this, options.NumberFormat), options.NumberFormat);
    }

    /// <summary>
    /// Validates the content of this OEM: required values, ranges, consistency.
    /// </summary>
    /// <returns>The errors, warnings and notes.</returns>
    public OemValidationResult Validate() => DefaultValidator.Validate(this);

    /// <summary>
    /// Whether <see cref="Validate"/> reports no error.
    /// </summary>
    /// <returns>True when the content holds no error.</returns>
    public bool IsValid() => Validate().IsValid;

    #endregion
}
